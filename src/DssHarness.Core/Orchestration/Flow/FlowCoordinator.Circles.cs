using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <content>
/// Fixes that wait for one another, round. A visit of the recovery stands open while a blocking issue stops a step in it, and
/// that issue's fix is made beside it; so where the other fix's visit has a step the first one's issue stops, neither ever ends,
/// and nothing else of the run frees them. It is looked for only where nothing runs at all, for no circle lets itself go: one
/// look at every visit that waits then, never one at each issue reported. A remedy waits for no older failure the engine
/// reported (<see cref="GoOnBesideOlderFailures"/>), so what is left to go round is what agents tell in their own words. Nothing in
/// such a circle moves by itself: the step whose wait closes it fails, and its own <c>onFailure</c> decides, as of any failure: a person is asked, in the workflow the harness ships, and may have it go on without that fix (<see cref="FlowQuestions.GoOn"/>).
/// </content>
public sealed partial class FlowCoordinator
{
    /// <summary>
    /// Whether the wait of <paramref name="triage"/>'s reporter for its issue closed a circle and was cut: that issue stops the
    /// step no more, whatever fixes it since. The step met again by the same issue has it triaged anew. The reporter's record says
    /// it (<see cref="FlowStepRecord.WaitsCut"/>), in the very write that says it failed for it.
    /// </summary>
    /// <param name="triage">A triage.</param>
    internal static bool WaitIsCut(FlowInstance triage) => triage is { ItsWaitIsCut: true, ItsWaitIsLetGo: false };

    /// <summary>
    /// Whether <paramref name="step"/>'s last attempt was failed for a circle of fixes (<see cref="CutTheCircles"/>): the last wait of it that
    /// was cut is of an issue that attempt reported. So it stays while a person is asked of that failure, and where they skipped it over it;
    /// one put back to wait for what else stopped it (<see cref="WaitsForWhatElseStoppedIt"/>) is one no more.
    /// </summary>
    /// <param name="step">A step.</param>
    private bool FailedForACircle(FlowInstance step)
        => step.State != FlowInstanceState.Done && ItsLastAttemptWasCut(step);

    /// <summary>
    /// Whether <paramref name="step"/>, told to run again after a circle failed it, stands where its attempt ended, stopped by what else
    /// that met: it runs again whatever becomes of that - for its fix, or where nothing was built of it as a plain retry
    /// (<see cref="RunTheReporterAgain"/>).
    /// </summary>
    /// <param name="step">A step.</param>
    private bool IsToRunAgain(FlowInstance step)
        => step.State == FlowInstanceState.Done && ItsLastAttemptWasCut(step);

    /// <summary>Whether the last wait of <paramref name="step"/> that was cut is of an issue its last attempt reported.</summary>
    /// <param name="step">A step.</param>
    private bool ItsLastAttemptWasCut(FlowInstance step)
        => step is { WaitsCut: [.., var last] } && _instances.TryGetValue(last, out var triage) && triage.RaisedForTheReportOf(step);

    /// <summary>
    /// <c>retry</c> of a step a circle failed, or the next session's of one whose failure ended the run, where another issue stopped it too, which is fixed since or may yet be: the step is not
    /// run again at once, on the tree it met that issue in. It stands again as its attempt ended, stopped by what is left, and goes on
    /// once the last of those is settled, as any step two issues stop does: once, its tree with what was fixed. Whether it does.
    /// </summary>
    /// <param name="step">A step a person had run again.</param>
    private bool WaitsForWhatElseStoppedIt(FlowInstance step)
    {
        if (!FailedForACircle(step) || (UnsettledOf(step).Count == 0 && FixMadeSince(step) is null))
        {
            return false;
        }

        var was = step.State;
        UndoTheEnding(step, anew: false);
        StandsEnded(step, FlowInstanceState.Done, HarnessExit.Success, null, attemptOver: true);

        // In a group whose failure ended the run it waits for nothing till that is in progress again, which has it wait (TakeUpWhereItStood).
        _ = OweHandlers(step);
        _ = WaitForItsIssues(step);
        Record(FlowChangeKind.Step, step, from: was, to: FlowInstanceState.Done, attempt: step.Attempt);

        // Where all of it is settled already, nothing more turns to have it looked at.
        _ = _stoppedTurned.Add(step);
        return true;
    }

    /// <summary>
    /// Has <paramref name="step"/>, which a circle failed, wait no more for the fixes its last attempt waited for: a person said that it goes on without them. Each of
    /// those triages holds its issue still, and has it fixed after - for this step, whichever of its visits tells it again (<see cref="StayWithoutWhatWasLetGo"/>).
    /// </summary>
    private void LetGoOfTheCircle(FlowInstance step)
    {
        var gone = step.WaitsCut.Select(id => _instances[id]).Where(triage => triage.RaisedForTheReportOf(step) && !triage.ItsWaitIsLetGo).ToList();

        if (gone.Count == 0)
        {
            return;
        }

        LetGoOf(step, gone);

        if (_letGoByAPerson is not null)
        {
            KeepWhatAPersonLetGo(step);
        }
    }

    /// <summary>The triages whose fixes a person let each step go on without (<see cref="LetGoOfTheCircle"/>), by its scope and the name it is held by there, whichever visit of it that was; read once of the records as it is first asked for.</summary>
    private Dictionary<(Scope Scope, string Step), HashSet<FlowInstance>> LetGoByAPerson
    {
        get
        {
            if (_letGoByAPerson is null)
            {
                _letGoByAPerson = [];

                foreach (var step in Work.Each(_created).Where(static made => made is { WaitsLetGo.Count: > 0, WaitsCut.Count: > 0 }))
                {
                    KeepWhatAPersonLetGo(step);
                }
            }

            return _letGoByAPerson;
        }
    }

    private Dictionary<(Scope Scope, string Step), HashSet<FlowInstance>>? _letGoByAPerson;

    /// <summary>Keeps what <paramref name="step"/>'s record says a person let it go on without: a wait that was cut, and let go since.</summary>
    private void KeepWhatAPersonLetGo(FlowInstance step)
    {
        if (step.DeclaredScope is not { } scope || step.WaitsLetGo.Intersect(step.WaitsCut, StringComparer.Ordinal).Select(id => _instances[id]).ToList() is not { Count: > 0 } gone)
        {
            return;
        }

        if (!_letGoByAPerson!.TryGetValue((scope, step.HeldAs), out var held))
        {
            _letGoByAPerson[(scope, step.HeldAs)] = held = new(ReferenceEqualityComparer.Instance);
        }

        held.UnionWith(gone);
    }

    /// <summary>The triages whose fixes <paramref name="step"/> goes on without, a person having let it, while they are still to come.</summary>
    private List<FlowInstance> GoesOnWithout(FlowInstance step)
        => step.DeclaredScope is { } scope && LetGoByAPerson.TryGetValue((scope, step.HeldAs), out var gone)
            ? [.. Work.Each(gone).Where(triage => FateOfItsFix(triage) == IssueFate.BeingFixed).OrderBy(triage => triage.MadeAt)]
            : [];

    /// <summary>What the agent of <paramref name="step"/> is told at its prompt's end of what it goes on without (<see cref="GoesOnWithout"/>), beside whatever solution it is told; null for nothing.</summary>
    private string? WhatItGoesOnWithout(FlowInstance step)
        => GoesOnWithout(step) is { Count: > 0 } without
            ? $"\n\nGo on without waiting for the fix of {string.Join(" and of ", without.Select(triage => $"'{TitleOf(triage)}'"))}: it waits for your work in its turn, so it is made after yours. "
                + "Do what is yours, work around none of it, and say what of your work is left till that fix is made."
            : null;

    /// <summary>Has <paramref name="step"/> wait for the issues of <paramref name="triages"/> no more, which hold them still: said in its record.</summary>
    private void LetGoOf(FlowInstance step, IReadOnlyList<FlowInstance> triages)
    {
        step.WaitsLetGo = [.. step.WaitsLetGo, .. triages.Select(triage => triage.Id)];

        foreach (var triage in triages)
        {
            triage.ItsWaitIsLetGo = true;
            ChainsTurned(triage);
        }
    }

    /// <summary>
    /// Has <paramref name="step"/> stay without the fixes a person let it go on without (<see cref="LetGoOfTheCircle"/>), in this visit of it or in one before, while they are
    /// still to come: a triage of what it told again, in the same words or in others, that names the same fix stops it no more than the first did, or the circle would only
    /// stand again. Once such a fix is done it is as any other: what is told after it is a fix that did not hold.
    /// </summary>
    private void StayWithoutWhatWasLetGo(FlowInstance step)
    {
        if (_kept.Stopping(step) is not { Count: > 0 } stopping || GoesOnWithout(step) is not { Count: > 0 } without)
        {
            return;
        }

        var sources = without.Select(triage => FixSourceOf(triage).Source).ToHashSet(ReferenceEqualityComparer.Instance);

        if (Work.Each(stopping).Where(triage => FixSourceOf(triage).Source is { } source && sources.Contains(source)).ToList() is { Count: > 0 } again)
        {
            LetGoOf(step, again);
        }
    }

    /// <summary>One wait that keeps a visit of the recovery open: a step in it, stopped by the issue a triage holds, whose fix another visit makes, or is to end first.</summary>
    /// <param name="In">The visit it keeps open.</param>
    /// <param name="Step">The step.</param>
    /// <param name="Triage">The triage of the issue that stops it.</param>
    /// <param name="On">The visit it waits for.</param>
    /// <param name="IsItsFix">Whether that visit fixes the issue itself; false where the issue's own fix, not made yet, is to wait for that visit's end.</param>
    private readonly record struct VisitWait(FlowInstance In, FlowInstance Step, FlowInstance Triage, FlowInstance On, bool IsItsFix)
    {
        /// <summary>What it waits for, as the person asked of the circle is told: the visit is called the issue's fix only where it is.</summary>
        public string Said()
            => (IsItsFix, ReferenceEquals(On, In)) switch
            {
                (true, true) => $"whose fix, '{On.Spelling}', it is a step of itself",
                (true, false) => $"whose fix, '{On.Spelling}', waits in its turn for '{In.Spelling}', which it is a step of",
                (false, true) => $"whose fix waits for '{On.Spelling}' to end, which it is a step of itself",
                (false, false) => $"whose fix waits for '{On.Spelling}' to end, which waits in its turn for '{In.Spelling}', which it is a step of",
            };
    }

    /// <summary>
    /// Where nothing runs at all: fails, in each circle of visits that wait for one another's end, the one step whose wait closes
    /// it, so the rest of it goes on once that is decided. Whether any was failed.
    /// </summary>
    private bool CutTheCircles()
    {
        if (GivesNothingNow)
        {
            return false;
        }

        JudgeWhatTurned();

        if (_pendingFixes.ToAsk)
        {
            // A fix that waited is to be asked again: it is given to the recovery first, for no circle stands that its visit undoes.
            return true;
        }

        var circles = CirclesOfVisits();
        var cut = false;

        // What any step in a circle may go on without can be known only since it was asked: another's tests showed since where its own failure stands, or a
        // session has just taken the run up. So each is asked once more, whichever closes the circle, before one fails.
        foreach (var step in circles.Count == 0 ? [] : VisitsThatWait().Values.SelectMany(static waits => waits).Select(static wait => wait.Step).Distinct().ToList())
        {
            var letGo = step.WaitsLetGo.Count;
            cut |= WaitForItsIssues(step) | step.WaitsLetGo.Count > letGo;
        }

        if (cut)
        {
            return true;
        }

        foreach (var closing in circles.GroupBy(wait => wait.Step))
        {
            if (GivesNothingNow)
            {
                break;
            }

            var step = closing.Key;

            if (step.WaitsForIssues is null)
            {
                // The failure of one before it failed its group too, in which nothing waits any more.
                continue;
            }

            // Each issue whose wait is cut is named, for the person asked of this failure lets go of every one of them.
            var waits = Work.Each(closing).DistinctBy(wait => wait.Triage).ToList();
            var why = $"it is stopped {string.Join(", and ", waits.Select(wait => $"by the issue '{TitleOf(wait.Triage)}', {wait.Said()}"))}: {(waits.Count == 1 ? "neither" : "none of them")} would ever end{(WasCutAsBefore(step, waits) ? " - the same as before: nothing changed between" : string.Empty)}";
            var issues = waits.Select(wait => wait.Triage).ToList();

            // Said before the step fails, so the one write that says it failed says which waits it is told to go on without: a
            // process that ends before that write leaves the circle to be found again, and one that ends after it leaves nothing of it,
            // so a person is asked once, wherever it ends.
            step.WaitsCut = [.. step.WaitsCut, .. issues.Select(issue => issue.Id)];

            foreach (var issue in issues)
            {
                issue.ItsWaitIsCut = true;
                ChainsTurned(issue);
            }

            FailAfterItsEnd(step, HarnessExit.Refused, why);
            cut = true;
        }

        return cut;
    }

    /// <summary>
    /// Whether <paramref name="step"/>, or its like of the visit made before the one it is in for the same issue, was failed for these same
    /// <paramref name="waits"/> before, and no work was folded and no fix done since: what a person told to run again came to the same.
    /// </summary>
    /// <param name="step">The step whose wait closes a circle.</param>
    /// <param name="waits">Its waits that do.</param>
    private bool WasCutAsBefore(FlowInstance step, List<VisitWait> waits)
    {
        var before = RecoveryAround(step) is { RaisedBy: { } source } visit
            ? RecoveriesOf(source).Where(other => other.MadeAt < visit.MadeAt).LastOrDefault() is { OwnScope: { } within } ? StepsWithin(within).SelectMany(other => other.WaitsCut) : []
            : [];
        var cut = Work.Each(step.WaitsCut.Concat(before)).Select(id => _instances.GetValueOrDefault(id)).OfType<FlowInstance>().Where(triage => triage.EndedIn > Seen.MovedIn).Select(triage => triage.Issue?.Key()).ToHashSet();
        return waits.TrueForAll(wait => cut.Contains(wait.Triage.Issue?.Key()));
    }

    /// <summary>
    /// The waits that close a circle of visits, each circle walked from the visit of it that is come to first, the visits taken in
    /// the order the run made them: without them nothing of what is left waits round. One walk over the visits a stopped step
    /// keeps open and what each waits for, each of them once.
    /// </summary>
    private List<VisitWait> CirclesOfVisits()
    {
        var waits = VisitsThatWait();
        List<VisitWait> closing = [];

        // Each visit come to: true while the walk is still past it, false once all it waits for was walked.
        var walked = new Dictionary<FlowInstance, bool>(ReferenceEqualityComparer.Instance);
        var open = new Stack<(FlowInstance Visit, int Next)>();

        foreach (var first in Work.Each(waits.Keys).OrderBy(visit => visit.MadeAt))
        {
            if (walked.TryAdd(first, true))
            {
                open.Push((first, 0));
            }

            while (open.TryPop(out var at))
            {
                Work.Step();

                if (!waits.TryGetValue(at.Visit, out var of) || at.Next == of.Count)
                {
                    walked[at.Visit] = false;
                    continue;
                }

                open.Push((at.Visit, at.Next + 1));
                var wait = of[at.Next];

                if (walked.TryAdd(wait.On, true))
                {
                    open.Push((wait.On, 0));
                }
                else if (walked[wait.On])
                {
                    closing.Add(wait);
                }
            }
        }

        return closing;
    }

    /// <summary>
    /// For each visit of the recovery a stopped step keeps open - the one the step is in, and each around that - what it waits
    /// for: the visits that fix, or are to end before a fix of, the issues that stop its steps (<see cref="VisitsToEndFor"/>). None
    /// for an issue whose triage or whose person has still to say what becomes of it.
    /// </summary>
    private Dictionary<FlowInstance, List<VisitWait>> VisitsThatWait()
    {
        var waits = new Dictionary<FlowInstance, List<VisitWait>>(ReferenceEqualityComparer.Instance);
        JudgeWhatTurned();
        var ending = new Dictionary<FlowInstance, List<FixWait>>(ReferenceEqualityComparer.Instance);
        var queued = new Dictionary<FlowInstance, FixWait?>(ReferenceEqualityComparer.Instance);

        foreach (var (step, unsettled) in Work.Each(_unsettled).Where(stopped => stopped.Key.WaitsForIssues is not null && RecoveryAround(stopped.Key) is not null).OrderBy(stopped => stopped.Key.MadeAt))
        {
            foreach (var triage in unsettled)
            {
                if (FixSourceOf(triage).Source is not { } source)
                {
                    continue;
                }

                if (!ending.TryGetValue(source, out var visits))
                {
                    ending[source] = visits = VisitsToEndFor(source, queued);
                }

                foreach (var on in Work.Each(visits))
                {
                    var isItsFix = on.Shared is { } shared && (shared == source.Issue?.Key() || shared == triage.Issue?.Key());

                    for (var visit = RecoveryAround(step); visit is not null; visit = RecoveryAround(visit))
                    {
                        if (!waits.TryGetValue(visit, out var of))
                        {
                            waits[visit] = of = [];
                        }

                        of.Add(new(visit, step, triage, on.Visit, isItsFix));
                    }
                }
            }
        }

        return waits;
    }

    /// <summary>The visits of the recovery that must end before the issue <paramref name="source"/>, a triage, sent to be fixed is: each at work on it, and the one its fix waits for before it has a visit, with the issue both would fix.</summary>
    /// <param name="source">The triage.</param>
    /// <param name="queued">What each queue of fixes that wait waits for, by the one asked for all of it, as this walk has asked it: asked once, however many wait there.</param>
    private List<FixWait> VisitsToEndFor(FlowInstance source, Dictionary<FlowInstance, FixWait?> queued)
    {
        List<FixWait> visits = [.. _kept.FixingFor(source).Where(visit => visit.Left).Select(visit => new FixWait(visit, source.Issue?.Key()))];

        if (_pendingFixes.Holds(source))
        {
            var asked = _pendingFixes.AskedFor(source);

            if (!queued.TryGetValue(asked, out var on))
            {
                queued[asked] = on = FixWaitsFor(asked);
            }

            if (on is { } wait)
            {
                visits.Add(wait);
            }
        }

        return visits;
    }

    /// <summary>Reads of the steps' records which triages' waits were cut (<see cref="WaitIsCut"/>) or let go (<see cref="FlowInstance.WaitsLetGo"/>), before anything asks what stops a step.</summary>
    private void ReadWhichWaitsWereCut()
    {
        foreach (var cut in _created.SelectMany(step => step.WaitsCut).ToList())
        {
            if (_instances.TryGetValue(cut, out var triage))
            {
                triage.ItsWaitIsCut = true;
            }
        }

        foreach (var gone in _created.SelectMany(step => step.WaitsLetGo).ToList())
        {
            if (_instances.TryGetValue(gone, out var triage))
            {
                triage.ItsWaitIsLetGo = true;
            }
        }

        foreach (var step in _created.Where(IsToRunAgain).ToList())
        {
            // Nothing else may say that it is to be looked at, where all that stopped it was settled as the session before ended.
            _ = _stoppedTurned.Add(step);
        }
    }
}
