using System.Text.Json.Nodes;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// Holds each set a run keeps of its instances (<see cref="FlowRunKept"/>) to the look over every instance it answers in the
/// place of: the look is written here as plainly as it was in the engine, and the two must give the same instances in the
/// same order. Every engine a row makes through the kit is held so (<see cref="TestAdvice.Looks"/>) at the cost of what each
/// change says: at each turn of its schedule, what may be taken back of each plan update put since the turn before and of each
/// update that added an iteration or round made, said or taken back since (<see cref="Turned"/>); as each pass gives its place
/// to what it frees, each set's hold of each instance a change said since the pass before (<see cref="Freed"/>); and once, as
/// the engine is done with, the run read whole (<see cref="End"/>) - every set in its order, what nothing a change says turns,
/// and the askings of held steps. Where a look at a change sees otherwise than the run keeps, the run is read whole then, so
/// what fails says what a whole read says. The row that changes instances at random holds every set at every change.
/// </summary>
internal sealed class KeptLooks
{
    /// <summary>The sets a run keeps by how each instance stands, each with the look over every instance it stands for, held first, in their order.</summary>
    private static readonly Kept[] Standing =
    [
        new(nameof(FlowRunKept.Running), kept => kept.Running, one => one is { State: FlowInstanceState.Running, Step.IsGroup: false }),
        new(nameof(FlowRunKept.Open), kept => kept.Open, one => one is { State: FlowInstanceState.Running, Step.IsGroup: true }),
        new(nameof(FlowRunKept.NotStarted), kept => kept.NotStarted, one => one.State is FlowInstanceState.NotStarted),
        new(nameof(FlowRunKept.Stopped), kept => kept.Stopped, one => one.State is FlowInstanceState.Stopped),
        new(nameof(FlowRunKept.PassingBy), kept => kept.PassingBy, one => FlowInstance.StandsAsAnEnding(one.State) && one.Handlers.Any(held => held.State == "passed")),
        new(nameof(FlowRunKept.RecoveredDone), kept => kept.RecoveredDone, one => one is { State: FlowInstanceState.Done, Place.IsRecovery: true, RaisedBy: not null }),
        new(
            nameof(FlowRunKept.LeftAtRest),
            kept => kept.LeftAtRest,
            one => one is { State: FlowInstanceState.NotRun, NotRunCause: FlowNotRunCause.RunEnded }
                or { State: FlowInstanceState.NotRun, NotRunCause: FlowNotRunCause.DependencyFailed, Step.On: null }),
        new(nameof(FlowRunKept.AdmissionOwed), kept => kept.AdmissionOwed, one => one.AdmissionOwed),
        new(nameof(FlowRunKept.OwingIssues), kept => kept.OwingIssues, one => one.IssuesOwed.Count > 0),
        new(nameof(FlowRunKept.Undrawn), kept => kept.Undrawn, one => one is { State: FlowInstanceState.NotStarted, Step.IsGroup: false, DrawnIn: 0 }),
        new(nameof(FlowRunKept.Questioned), kept => kept.Questioned, one => one.WaitingQuestion is not null),
        new(nameof(FlowRunKept.Asking), kept => kept.Asking, one => one is { State: FlowInstanceState.Paused, WaitingQuestion: not null }),
        new(nameof(FlowRunKept.Lingering), kept => kept.Lingering, one => one.Lingering.Count > 0),
    ];

    /// <summary>The sets a run keeps of the failures something took and of the triages, held after the updates each loop is owed by, in their order.</summary>
    private static readonly Kept[] Fixing =
    [
        new(nameof(FlowRunKept.Handled), kept => kept.Handled, one => one is { State: FlowInstanceState.Failed, HandledBy: not null }),
        new(nameof(FlowRunKept.Triages), kept => kept.Triages, one => one is { Step.Raised: WorkflowStep.RaisedByPreExisting, Issue: not null }),
    ];

    /// <summary>The ids of the instances a change said since the last pass gave its place to what it frees.</summary>
    private readonly HashSet<string> _said = new(StringComparer.Ordinal);

    /// <summary>The ids of the instances made, said or taken back since the turn before.</summary>
    private readonly HashSet<string> _turned = new(StringComparer.Ordinal);

    /// <summary>The run's plan updates as the turn before read them; null before the first turn.</summary>
    private FlowUpdatesFile? _updates;

    /// <summary>The run as its schedule reads it, from the first turn on; null before it.</summary>
    private FlowCoordinator.ScheduleView? _run;

    /// <summary>Whether a pass gave its place to what it frees: every set is held whole once the engine is done with, as it was at each such turn.</summary>
    private bool _freed;

    /// <summary>Told of what a change of the run says changed (<see cref="NothingUnsaid"/>): looked at as the turns after it come.</summary>
    /// <param name="ids">The ids of the steps the change says were taken out, made or changed.</param>
    public void Said(IEnumerable<string> ids)
    {
        foreach (var id in ids)
        {
            _ = _said.Add(id);
            _ = _turned.Add(id);
        }
    }

    /// <summary>
    /// At each turn of the schedule, before its rules are held (<see cref="NothingOutOfTurn"/>): what the engine keeps as the
    /// updates it may take back, held for each update put since the turn before and each that added what a change said or the
    /// turn took back since - at the cost of those, never of every update the run took.
    /// </summary>
    /// <param name="turn">What the schedule did.</param>
    /// <param name="run">The run, as that left it.</param>
    public void Turned(FlowTurn turn, FlowCoordinator.ScheduleView run)
    {
        _run = run;

        if (turn is { Kind: FlowTurnKind.TookBack, Instance: { } taken })
        {
            _ = _turned.Add(taken.Id);
        }

        var updates = run.UpdatesFile;
        IEnumerable<FlowUpdateEntry> put = _updates is null ? updates.Updates : ReferenceEquals(updates, _updates) ? [] : updates.PutSince(_updates);

        foreach (var entry in put.Concat(_turned.SelectMany(run.Adding)))
        {
            // One look in the engine's own set, never a walk of it.
            if (MayBeTakenBack(entry, run) != run.AddedNotMade.Contains(entry.Id))
            {
                Whole(() => HoldTheTakeBack(run), $"whether update {entry.Id} may be taken back");
            }
        }

        _updates = updates;
        _turned.Clear();
    }

    /// <summary>
    /// As a pass gives its place to what it frees, after the schedule's rules are held (<see cref="NothingOutOfTurn"/>): each
    /// instance a change said since the pass before, held in or out of each set the run keeps by how it stands, and in the
    /// sets of its own keys - its place, its scope, what raised it, its issue - at the cost of those instances.
    /// </summary>
    /// <param name="run">The run, as the pass left it.</param>
    public void Freed(FlowCoordinator.ScheduleView run)
    {
        _freed = true;

        foreach (var id in _said)
        {
            if (run.InstanceOf(id) is { } one && Differs(one, run.Kept) is { } what)
            {
                Whole(() => Hold(run), $"what it keeps of '{one.Spelling}' as {what}");
            }
        }

        _said.Clear();
    }

    /// <summary>
    /// Holds the engine whole, once, as it is done with: the updates it may take back, what the askings of held steps keep,
    /// and - where a pass gave its place to what it frees - every set it keeps (<see cref="Hold(FlowCoordinator.ScheduleView)"/>),
    /// with what no change says: a set's order, what ended done within a scope, the counts of what a bound or a redirect
    /// waits for, the agents it holds open, the fixes that wait, what is upstream of each commit. Nothing where no turn was.
    /// </summary>
    public void End()
    {
        if (_run is not { } run)
        {
            return;
        }

        _ = DssHarness.Core.Work.Uncounted(() =>
        {
            HoldTheTakeBack(run);
            HoldTheAskings(run);

            if (_freed)
            {
                Hold(run);
            }

            return true;
        });
    }

    /// <summary>
    /// Reads the run whole, as every turn once did, where a look at a change saw <paramref name="what"/> otherwise than the run
    /// keeps it: what that read fails over is what the row is told; and where it fails over nothing, that the look saw so.
    /// </summary>
    private static void Whole(Action whole, string what)
    {
        whole();
        Assert.Fail($"{what} differed from a look at what it stands for, and the run read whole holds it as kept");
    }

    /// <summary>
    /// The first set <paramref name="kept"/> holds <paramref name="one"/> in otherwise than a look at it says: of those kept by
    /// how it stands, in or out - whether it names another's issue among them; of those of its own keys, in - its place, its
    /// scope and name, the update owed or that raised it, what raised it (and, in or out, the triages that stop it and the visits at work that fix for it), the
    /// redirect that left it, its issue - and, of when it began or ended, where it has one. Null where it holds it as the
    /// look says.
    /// </summary>
    private static string? Differs(FlowInstance one, FlowRunKept kept)
    {
        foreach (var (what, of, holds) in Standing.Concat(Fixing))
        {
            if (of(kept).Holds(one) != holds(one))
            {
                return what;
            }
        }

        foreach (var failure in Enum.GetValues<FlowFailure>())
        {
            if (kept.Failed(failure).Holds(one) != (one.Failure == failure))
            {
                return $"{nameof(kept.Failed)} {failure}";
            }
        }

        if (StartedOnce(one) && !kept.Started.Holds(one.StartedAt!.Value, one))
        {
            return nameof(kept.Started);
        }

        if (Pushes(one) && one.FinishedAt is { } pushed && !kept.Pushed.Holds(pushed, one))
        {
            return nameof(kept.Pushed);
        }

        if (kept.Names(one) != Names(one))
        {
            return nameof(kept.Names);
        }

        List<(string What, bool Held, bool Holds)> own =
        [
            .. one.OwedIterationBy.Select(update => ($"{nameof(kept.OwedBy)} {update}", kept.OwedBy(update).Holds(one), true)),
            .. one.Step.IsGroup ? [($"{nameof(kept.GroupsAt)} {one.Place.Path}", kept.GroupsAt(one.Place).Holds(one), true)] : Array.Empty<(string, bool, bool)>(),
            .. one.DeclaredScope is { } scope
                ? [
                    ($"{nameof(kept.VisitsOf)} {one.Place.Path}", kept.VisitsOf(one.Place).Holds(one), true),
                    ($"{nameof(kept.VisitsOf)} {one.Place.Path} in {ItemOf(one) ?? "no item"}", kept.VisitsOf(one.Place, ItemOf(one)).Holds(one), true),
                    ($"{nameof(kept.GoingOn)} {one.Place.Path}", kept.GoingOn(one.Place).Holds(one), GoesOn(one)),
                    ($"{nameof(kept.VisitsIn)} {one.HeldAs}", kept.VisitsIn(scope, one.HeldAs).Holds(one), true),
                ]
                : Array.Empty<(string, bool, bool)>(),
            .. one.RaisedByUpdate is { } update ? [($"{nameof(kept.RaisedByUpdate)} {update}", kept.RaisedByUpdate(update).Holds(one), true)] : Array.Empty<(string, bool, bool)>(),
            .. one.RaisedBy is { } raiser
                ? [
                    ($"{nameof(kept.RaisedFor)} {raiser.Id} {one.RaisedByAttempt}", kept.RaisedFor(raiser, one.RaisedByAttempt).Holds(one), true),
                    ($"{nameof(kept.RaisedBy)} {raiser.Id}", kept.RaisedBy(raiser).Holds(one), true),
                    ($"{nameof(kept.Stopping)} {raiser.Id}", kept.Stopping(raiser).Holds(one), Stops(one)),
                    ($"{nameof(kept.FixingFor)} {raiser.Id}", kept.FixingFor(raiser).Holds(one), Fixes(one)),
                ]
                : Array.Empty<(string, bool, bool)>(),
            .. one.RaisedBy?.Issue is { } fixedIssue
                ? [
                    ($"{nameof(kept.FixingIssue)} {fixedIssue.Title}", kept.FixingIssue(fixedIssue.Key()).Holds(one), Fixes(one)),
                    ($"{nameof(kept.FixedIssue)} {fixedIssue.Title}", kept.FixedIssue(fixedIssue).Holds(one.EndedIn, one), Fixed(one)),
                    ($"{nameof(kept.FixedIssueMade)} {fixedIssue.Title}", kept.FixedIssueMade(fixedIssue).Holds(one), Fixed(one)),
                ]
                : Array.Empty<(string, bool, bool)>(),
            .. one.LeftBy is { } left ? [($"{nameof(kept.LeftBy)} {left}", kept.LeftBy(left).Holds(one), true)] : Array.Empty<(string, bool, bool)>(),
            .. one.Issue is { } issue
                ? [
                    ($"{nameof(kept.OfIssue)} {issue.Title}", kept.OfIssue(issue).Holds(one), true),
                    ($"{nameof(kept.HoldingIssue)} {issue.Title}", kept.HoldingIssue(issue).Holds(one), HoldsItsIssue(one)),
                    .. one.RaisedBy is { } raisedBy
                        ? [($"{nameof(kept.HoldingIssue)} {issue.Title} of {raisedBy.Id}", kept.HoldingIssue(issue, raisedBy).Holds(one), HoldsItsIssue(one))]
                        : Array.Empty<(string, bool, bool)>(),
                ]
                : Array.Empty<(string, bool, bool)>(),
        ];

        return own.FirstOrDefault(set => set.Held != set.Holds).What;
    }

    /// <summary>
    /// Asserts what the engine of <paramref name="run"/> keeps of its instances, what it finds upstream of each commit, which
    /// agents it holds open by their names, which triages wait for a fix, the order of the next answer it records, and where
    /// the names its triages give lead and each issue's fix stands, as it keeps them.
    /// </summary>
    /// <param name="run">The run, as its schedule reads it.</param>
    public static void Hold(FlowCoordinator.ScheduleView run)
    {
        Hold(run.Kept, run.Created);

        foreach (var (what, kept, read) in run.NamedChainsBeside())
        {
            Must.Hold(string.Equals(kept, read, StringComparison.Ordinal), $"the engine keeps {what} as {kept}, and a reading of the run as it stands finds {read}");
        }

        foreach (var agent in run.Created.Select(one => one.Made).OfType<string>().Distinct(StringComparer.Ordinal))
        {
            var open = run.AgentsOpen.Any(holder => string.Equals(holder.Made, agent, StringComparison.Ordinal));
            Must.Hold(run.IsOpen(agent) == open, $"the engine keeps the agent {agent} {(run.IsOpen(agent) ? "open" : "closed")}, and a look over the steps that hold agents open finds it {(open ? "open" : "closed")}");
        }

        foreach (var one in run.Created)
        {
            var waits = run.FixesWaiting.Contains(one);
            Must.Hold(run.WaitsToBeFixed(one) == waits, $"the engine keeps {one.Id} {(waits ? "out of" : "among")} the fixes that wait, and their list {(waits ? "holds" : "does not hold")} it");
            Must.Hold(!waits || one.State == FlowInstanceState.Done, $"the fix {one.Id} sent waits, and {one.Id} stands {one.State}");
            Must.Hold(!waits || !run.WaitsForNothing(one), $"the fix {one.Id} sent waits, and its queue is neither to be asked nor kept on a visit at work and what tells that it fixes the issue");
        }

        var answers = run.Questions.Sum(asked => asked.Given.Count) + 1;
        Must.Hold(run.NextAnswerOrder == answers, $"the engine gives the next answer the order {run.NextAnswerOrder}, and the run's questions hold {answers - 1} answers");

        foreach (var commit in run.Created.Where(one => one.Step.Type == "commit"))
        {
            // What an item or an iteration is has the place of its loop, no step of its own.
            Same($"what is upstream of {commit.Id}", run.UpstreamOf(commit), run.Created.Where(one => one.DeclaredScope is not null && one != commit && run.IsUpstream(one, commit)));
        }
    }

    /// <summary>Every scope around <paramref name="visit"/>, its own first: each its done visits are asked within.</summary>
    /// <param name="visit">A visit a scope declares.</param>
    private static IEnumerable<Scope> ScopesAround(FlowInstance visit)
    {
        for (var around = visit.DeclaredScope; around is not null; around = around.Parent)
        {
            yield return around;
        }
    }

    /// <summary>
    /// The visits of <paramref name="place"/> in <paramref name="scope"/> or in a scope within it: down the groups declared
    /// between the two, the visits of each group in the scopes found so far, then the scopes those visits hold - its own
    /// block and its items or iterations.
    /// </summary>
    /// <param name="placedIn">Every visit the run made, by the scope it stands in and its declared step.</param>
    /// <param name="scope">The scope looked in.</param>
    /// <param name="place">The declared step.</param>
    private static IEnumerable<FlowInstance> DownTheGroups(ILookup<(Scope Scope, FlowScope.Placed Place), FlowInstance> placedIn, Scope scope, FlowScope.Placed place)
    {
        var down = new Stack<FlowScope.Placed>();

        for (var at = place; at is not null && !ReferenceEquals(at, scope.Place); at = at.Parent)
        {
            down.Push(at);
        }

        IReadOnlyList<Scope> within = [scope];
        IReadOnlyList<FlowInstance> visits = [];

        while (down.TryPop(out var next))
        {
            visits = [.. within.SelectMany(around => placedIn[(around, next)])];
            within = [.. visits.SelectMany(one => one.OwnScope is { } block ? [block, .. one.Children] : one.Children)];
        }

        return visits;
    }

    /// <summary>
    /// Asserts which plan updates the engine of <paramref name="run"/> keeps as those it may take back: every update done whose
    /// added iteration or round stands and is not one of the run's instances, however it came to be so - put, made, taken back
    /// by a redraw, or read as the session began (<see cref="MayBeTakenBack"/>). Each update is held so at each turn it or what
    /// it added changed (<see cref="Turned"/>), for a redraw takes an instance back as a session begins and its first pass may
    /// make it again before anything else is looked at; and every update once, as the engine is done with.
    /// </summary>
    /// <param name="run">The run, as its schedule reads it.</param>
    public static void HoldTheTakeBack(FlowCoordinator.ScheduleView run)
    {
        var addedNotMade = run.Updates
            .Where(entry => MayBeTakenBack(entry, run))
            .Select(entry => entry.Id)
            .Order(StringComparer.Ordinal)
            .ToList();
        var kept = run.AddedNotMade.Order(StringComparer.Ordinal).ToList();

        Must.Hold(
            kept.SequenceEqual(addedNotMade, StringComparer.Ordinal),
            $"the engine keeps {string.Join(", ", kept)} as the updates whose added iteration or round is not made, and a look over every update finds {string.Join(", ", addedNotMade)}");
    }

    /// <summary>Whether <paramref name="entry"/> is one the run may take back: done, and the iteration or round it added stands and is none of the run's instances.</summary>
    private static bool MayBeTakenBack(FlowUpdateEntry entry, FlowCoordinator.ScheduleView run)
        => entry is { State: FlowUpdateStates.Done, StandingIteration: { } added } && !run.HoldsInstance(added);

    /// <summary>
    /// Asserts that what the askings of held steps keep in <paramref name="run"/> is of what stands: each loop it keeps the
    /// question of, and the group instance of each scope it keeps what was decided or asked of, one of the run's instances -
    /// never one taken back, though one drawn again under its id stands. Asked once, as the engine is done with: nothing it
    /// keeps is ever let go, and nothing taken back is ever made again as itself, so one kept of an instance taken back is
    /// kept of it then - the hold of why the run lets nothing of them go as it takes instances back: only place-holders a stop
    /// drew NotRun are taken back, and none of those was ever asked.
    /// </summary>
    /// <param name="run">The run, as its schedule reads it.</param>
    public static void HoldTheAskings(FlowCoordinator.ScheduleView run)
    {
        var (scopes, loops) = run.Asked;

        foreach (var loop in loops)
        {
            Must.Hold(run.Stands(loop), $"the question of loop {loop.Spelling} is kept, and the run took it back");
        }

        foreach (var scope in scopes)
        {
            Must.Hold(
                scope.Parent is null || (scope.OwnGroupInstance ?? scope.GroupInstance) is { } group && run.Stands(group),
                $"what scope {scope.Id} decided or asks is kept, and the run took back the group instance it is of");
        }
    }

    /// <summary>
    /// Asserts, as the run looked for read-only agents that are over and let go of each it found, that a look at every agent it holds
    /// finds none left: each step that made some asked anew of what keeps them, each agent's every visit read. At most
    /// <see cref="MostMakersHeld"/> steps that hold any are gone over so, for a run of very many is held by what it counts.
    /// </summary>
    /// <param name="run">The run.</param>
    public static void HoldTheAgents(FlowCoordinator.ScheduleView run)
        => _ = Core.Work.Uncounted(() =>
        {
            foreach (var (maker, agents) in run.Kept.OwnAgents.Where(own => own.Agents.Count > 0).Take(MostMakersHeld))
            {
                if (run.KeepsTheAgentsOf(maker))
                {
                    continue;
                }

                foreach (var visits in agents.GroupBy(made => made.Made!, StringComparer.Ordinal))
                {
                    Must.Hold(
                        visits.Any(made => GoesOn(made) || run.GoesOnInItsNextVisit(made)),
                        $"the read-only agent {visits.Key} of {maker.Path} is over, and the run looked for such agents and let it be");
                }
            }

            return true;
        });

    /// <summary>How many steps that hold agents each look goes over.</summary>
    private const int MostMakersHeld = 40;

    /// <summary>Asserts that what <paramref name="kept"/> answers is what a look over <paramref name="made"/> finds.</summary>
    /// <param name="kept">What the run keeps.</param>
    /// <param name="made">Every instance of the run, in the order it made them.</param>
    public static void Hold(FlowRunKept kept, IReadOnlyCollection<FlowInstance> made)
    {
        foreach (var (what, of, holds) in Standing)
        {
            Same(what, of(kept), made.Where(holds));
        }

        foreach (var update in made.SelectMany(one => one.OwedIterationBy).Distinct(StringComparer.Ordinal))
        {
            Same($"{nameof(kept.OwedBy)} {update}", kept.OwedBy(update), made.Where(one => one.OwedIterationBy.Contains(update, StringComparer.Ordinal)));
        }

        foreach (var (what, of, holds) in Fixing)
        {
            Same(what, of(kept), made.Where(holds));
        }

        Same(nameof(kept.Started), kept.Started.Oldest, made.Where(StartedOnce).OrderBy(one => one.StartedAt));
        Same(nameof(kept.Pushed), kept.Pushed.Oldest, made.Where(Pushes).OrderBy(one => one.FinishedAt));

        // A triage that names another is kept under the instance its answer spells, and a step's stopping triages with it:
        // each set held to a look over every instance, an instance no look finds kept under nothing.
        var namers = made.Where(Names)
            .Where(one => NamedSpelling(one) is { Length: > 0 })
            .ToLookup(one => NamedSpelling(one)!, StringComparer.Ordinal);
        var stopping = made.Where(Stops).ToLookup(one => one.RaisedBy!, ReferenceEqualityComparer.Instance);

        foreach (var one in made)
        {
            Must.Hold(kept.Names(one) == Names(one), $"the engine keeps {one.Id} {(kept.Names(one) ? "among" : "out of")} the triages that name another, and a look over every instance finds it {(Names(one) ? "among" : "out of")} them");
            Same($"{nameof(kept.NamersOf)} {one.Id}", kept.NamersOf(one.Id), namers[one.Spelling]);
            Same($"{nameof(kept.Stopping)} {one.Id}", kept.Stopping(one), stopping[one]);
        }

        foreach (var failure in Enum.GetValues<FlowFailure>())
        {
            Same($"{nameof(kept.Failed)} {failure}", kept.Failed(failure), made.Where(one => one.Failure == failure));
            Ended($"{nameof(kept.FailedByEnd)} {failure}", kept.FailedByEnd(failure), made.Where(one => one.Failure == failure));
        }

        Ended(nameof(kept.HandledByEnd), kept.HandledByEnd, made.Where(one => one is { State: FlowInstanceState.Failed, HandledBy: not null }));

        foreach (var visits in made.Where(one => one.DeclaredScope is not null).GroupBy(one => one.Place))
        {
            Same($"{nameof(kept.VisitsOf)} {visits.Key.Path}", kept.VisitsOf(visits.Key), visits);
            Same($"{nameof(kept.GoingOn)} {visits.Key.Path}", kept.GoingOn(visits.Key), visits.Where(GoesOn));
        }

        foreach (var visits in made.Where(one => one.DeclaredScope is not null).GroupBy(one => (one.Place, Item: ItemOf(one))))
        {
            Same($"{nameof(kept.VisitsOf)} {visits.Key.Place.Path} in {visits.Key.Item ?? "no item"}", kept.VisitsOf(visits.Key.Place, visits.Key.Item), visits);
        }

        foreach (var groups in made.Where(one => one.Step.IsGroup).GroupBy(one => one.Place))
        {
            // An item or an iteration of a loop is an instance of the loop's group, with no scope to stand in.
            Same($"{nameof(kept.GroupsAt)} {groups.Key.Path}", kept.GroupsAt(groups.Key), groups);
        }

        foreach (var visits in made.Where(one => one.DeclaredScope is not null).GroupBy(one => (Scope: one.DeclaredScope!, one.HeldAs)))
        {
            Same($"{nameof(kept.VisitsIn)} {visits.Key.HeldAs}", kept.VisitsIn(visits.Key.Scope, visits.Key.HeldAs), visits);
        }

        Same(
            nameof(kept.OwnAgents),
            kept.OwnAgents.SelectMany(own => own.Agents).OrderBy(one => one.MadeAt),
            made.Where(one => one is { Made: { } agent, Step.Type: "reason" } && !kept.IsDeleted(agent)));

        foreach (var owned in made.Where(one => one is { Made: not null, Step.Type: "reason" }).GroupBy(one => one.Made!, StringComparer.Ordinal))
        {
            Same($"{nameof(kept.OwnVisitsOf)} {owned.Key}", kept.OwnVisitsOf(owned.Key), owned);
            Same($"{nameof(kept.OwnVisitsGoingOn)} {owned.Key}", kept.OwnVisitsGoingOn(owned.Key), owned.Where(GoesOn));
        }

        foreach (var done in made.GroupBy(one => one.Step, ReferenceEqualityComparer.Instance))
        {
            Same(
                $"{nameof(kept.DoneMade)} {((WorkflowStep)done.Key!).Name}",
                kept.DoneMade((WorkflowStep)done.Key!),
                done.Where(one => one is { State: FlowInstanceState.Done, FinishedAt: not null }));
        }

        // What ended done within each scope, looked for as the engine once looked: those standing in the scope, and down the
        // groups declared between the scope and the step, each scope's visits of each group in turn, the scopes each of them
        // holds next.
        var doneAt = made.Where(one => one is { State: FlowInstanceState.Done, FinishedAt: not null, DeclaredScope: not null }).ToList();
        var placedIn = made.Where(one => one.DeclaredScope is not null).ToLookup(one => (Scope: one.DeclaredScope!, one.Place));

        foreach (var (scope, place) in doneAt.SelectMany(one => ScopesAround(one).Select(around => (around, one.Place))).Distinct())
        {
            Same(
                $"{nameof(kept.DoneWithin)} {place.Path} in '{scope.Id}'",
                kept.DoneWithin(scope, place),
                placedIn[(scope, place)].Union(DownTheGroups(placedIn, scope, place)).Where(one => one is { State: FlowInstanceState.Done, FinishedAt: not null }).OrderBy(one => (one.FinishedAt, one.MadeAt)).Reverse());
        }

        // What a handler's bound counts, walked as the engine once walked it: each visit at the place an ending raised -
        // resolved or still as its record names it - declared in the loop's scope or any inside it, read once up each
        // visit's scopes, for every scope and place a visit is bound in.
        var walked = new Dictionary<(Scope Loop, FlowScope.Placed Place), int>();

        // A handler's visit an issue stopped counts with the one that went on with it, which its ending raised after it; one the engine
        // answered itself, no agent asked, counts for none.
        var answers = made.Where(one => one is { Step.On: not null, RaisedBy: not null }).ToLookup(one => (Source: one.RaisedBy!, one.RaisedByAttempt, one.Step.Name));

        foreach (var one in made.Where(one => (one.RaisedBy is not null || one.RaisedByRecord is not null) && one is { DeclaredScope: not null, AnsweredFor: null })
            .Where(one => one is not { Step.On: not null, RaisedBy: { } source, State: FlowInstanceState.Done }
                || (one.RaisedByAttempt == source.Attempt && one.EndedIn < source.EndedIn)
                || !answers[(source, one.RaisedByAttempt, one.Step.Name)].Any(later => later.MadeAt > one.MadeAt)))
        {
            for (var at = one.DeclaredScope; at is not null; at = at.World)
            {
                walked[(at, one.Place)] = walked.GetValueOrDefault((at, one.Place)) + 1;
            }
        }

        foreach (var (loop, place) in made.Where(one => one.BoundIn is not null).Select(one => (Loop: one.BoundIn!, one.Place)).Distinct())
        {
            var counted = kept.RaisedIn(loop, place);
            var found = walked.GetValueOrDefault((loop, place));
            Must.Hold(counted == found, $"the run keeps {counted} visits raised at {place.Path} in the scope '{loop.Id}' its bound counts in, and a walk of the instances finds {found}");
        }

        var raised = made.Where(one => one.RaisedBy is not null).ToLookup(one => one.RaisedBy!);
        var left = made.Where(one => one.LeftBy is not null).ToLookup(one => one.LeftBy!);
        var ofIssue = made.Where(one => one.Issue is not null).ToLookup(one => one.Issue!.Key());
        var holding = made.Where(HoldsItsIssue).ToList();

        foreach (var raisedBy in made.Where(one => one.RaisedByUpdate is not null).GroupBy(one => one.RaisedByUpdate!, StringComparer.Ordinal))
        {
            Same($"{nameof(kept.RaisedByUpdate)} {raisedBy.Key}", kept.RaisedByUpdate(raisedBy.Key), raisedBy);
        }

        foreach (var raisedFor in made.Where(one => one.RaisedBy is not null).GroupBy(one => (Source: one.RaisedBy!, Attempt: one.RaisedByAttempt)))
        {
            Same($"{nameof(kept.RaisedFor)} {raisedFor.Key.Source.Id} {raisedFor.Key.Attempt}", kept.RaisedFor(raisedFor.Key.Source, raisedFor.Key.Attempt), raisedFor);
        }

        foreach (var one in made)
        {
            Same($"{nameof(kept.RaisedBy)} {one.Id}", kept.RaisedBy(one), raised[one]);
            Same($"{nameof(kept.FixingFor)} {one.Id}", kept.FixingFor(one), raised[one].Where(Fixes));
            Same($"{nameof(kept.LeftBy)} {one.Id}", kept.LeftBy(one.Id), left[one.Id]);

            // What the redirect that sends a step back waits for, walked as the engine once walked it: each take-in the step
            // raised that has not ended.
            var takingIn = raised[one].Count(other => other.Step.RaisedBySendBack && !FlowCoordinator.Ended(other));
            var keptTakingIn = kept.TakingIn(one);
            Must.Hold(keptTakingIn == takingIn, $"the run keeps {keptTakingIn} take-ins of {one.Id} not ended, and a walk of what it raised finds {takingIn}");

            if (one.Issue is { } issue)
            {
                Same($"{nameof(kept.OfIssue)} {issue.Title}", kept.OfIssue(issue), ofIssue[issue.Key()]);
                Same($"{nameof(kept.OfReport)} {one.Id}", kept.OfReport(one), ofIssue[issue.Key()].Where(other => other.Step.Name == one.Step.Name && ReferenceEquals(other.RaisedBy, one.RaisedBy)));
                Same($"{nameof(kept.HoldingIssue)} {issue.Title}", kept.HoldingIssue(issue), holding.Where(other => other.Issue!.Key() == issue.Key()));
                Same($"{nameof(kept.FixingIssue)} {issue.Title}", kept.FixingIssue(issue.Key()), made.Where(other => Fixes(other) && other.RaisedBy?.Issue?.Key() == issue.Key()));

                var mended = made.Where(other => Fixed(other) && other.RaisedBy?.Issue?.Key() == issue.Key()).ToList();
                Same($"{nameof(kept.FixedIssue)} {issue.Title}", kept.FixedIssue(issue).Oldest, mended.OrderBy(other => other.EndedIn).ThenBy(other => other.MadeAt));
                Same($"{nameof(kept.FixedIssueMade)} {issue.Title}", kept.FixedIssueMade(issue), mended);

                if (one.RaisedBy is { } raiser)
                {
                    Same(
                        $"{nameof(kept.HoldingIssue)} {issue.Title} of {raiser.Id}",
                        kept.HoldingIssue(issue, raiser),
                        holding.Where(other => other.Issue!.Key() == issue.Key() && ReferenceEquals(other.RaisedBy, raiser)));
                }
            }
        }
    }

    /// <summary>Whether <paramref name="one"/> is a step that began: what the run keeps by when each began.</summary>
    private static bool StartedOnce(FlowInstance one) => !one.Step.IsGroup && one.StartedAt is not null;

    /// <summary>Whether <paramref name="one"/> is a push done that says the commit it pushed: what the run keeps by when each ended.</summary>
    private static bool Pushes(FlowInstance one) => one is { Step.Type: "push", State: FlowInstanceState.Done } && TextOf(one, "sha") is not null;

    /// <summary>Whether <paramref name="one"/> is a triage done that named another's issue, joining or repeating it: what the run keeps by where each ended.</summary>
    private static bool Names(FlowInstance one)
        => one is { State: FlowInstanceState.Done, Step.Raised: WorkflowStep.RaisedByPreExisting, Issue: not null } && TextOf(one, "course") is "join" or "duplicate";

    /// <summary>The spelling of the instance whose issue <paramref name="one"/>, a triage, names: what its answer joins or repeats.</summary>
    private static string? NamedSpelling(FlowInstance one) => TextOf(one, TextOf(one, "course") == "join" ? "joins" : "duplicates");

    /// <summary>Whether <paramref name="one"/> is a triage whose issue stops the step that raised it: what the run keeps by that step.</summary>
    private static bool Stops(FlowInstance one) => one is { Step.Raised: WorkflowStep.RaisedByPreExisting, Issue.Blocks: true, RaisedBy: not null }
        && one.Output?["decidedFor"] is null && !FlowCoordinator.WaitIsCut(one) && !one.ItsWaitIsLetGo;

    /// <summary>Whether <paramref name="one"/> is a visit of a recovery at work: what the run keeps whole, and by what raised it.</summary>
    private static bool Fixes(FlowInstance one) => one.Place.IsRecovery && FlowInstance.IsAtWork(one.State, one.EndedFor, one.WaitingQuestion);

    /// <summary>Whether <paramref name="one"/> is a visit of a recovery that ended done: what the run keeps by the issue of what raised it.</summary>
    private static bool Fixed(FlowInstance one) => one is { State: FlowInstanceState.Done, Place.IsRecovery: true } && (one.RaisedBy is not { } source || !FlowCoordinator.IsHandedBack(source));

    /// <summary>The id of the nearest item of a <c>forEach</c> <paramref name="one"/> stands in, read up its scopes as they stand; null where it stands in none.</summary>
    private static string? ItemOf(FlowInstance one)
    {
        for (var scope = one.DeclaredScope; scope is not null; scope = scope.Parent)
        {
            if (scope.LoopOf is { Step.ForEach: not null })
            {
                return scope.Id;
            }
        }

        return null;
    }

    /// <summary>Whether <paramref name="one"/>, a visit, goes on: it ended neither done nor skipped, or an older issue stops it still.</summary>
    private static bool GoesOn(FlowInstance one) => one.State is not (FlowInstanceState.Done or FlowInstanceState.Skipped) || one.StoppedByAnIssue;

    /// <summary>Whether <paramref name="one"/> holds its issue: it holds one, and was left or ended done.</summary>
    private static bool HoldsItsIssue(FlowInstance one) => one.Issue is not null && (one.Left || one.State is FlowInstanceState.Done);

    /// <summary>Asserts that a kept set holds the instances the look finds, each once and in its order.</summary>
    private static void Same(string what, IEnumerable<FlowInstance> kept, IEnumerable<FlowInstance> found)
    {
        var (held, looked) = (kept.ToList(), found.ToList());
        Must.Hold(
            held.SequenceEqual(looked, ReferenceEqualityComparer.Instance),
            $"what the run keeps as {what} is {string.Join(", ", held.Select(one => one.Id))}, and a look over every instance finds {string.Join(", ", looked.Select(one => one.Id))}");
    }

    /// <summary>
    /// Asserts that an order of when failures ended holds the instances the look finds, sorted as the run once sorted them at
    /// each session's end - by when each ended, one that has not last, the order the run made them kept among equals - each
    /// with its spelling as the run spells it.
    /// </summary>
    private static void Ended(string what, FlowEndedOrder.Taken kept, IEnumerable<FlowInstance> found)
    {
        Same(what, kept, found.OrderBy(one => one.FinishedAt ?? DateTimeOffset.MaxValue));
        var (spelt, spelling) = (kept.Spellings.ToList(), kept.Select(one => one.Spelling).ToList());
        Must.Hold(
            spelt.SequenceEqual(spelling, StringComparer.Ordinal),
            $"what the run keeps as {what} is spelt {string.Join(", ", spelt)}, and its instances spell {string.Join(", ", spelling)}");
    }

    /// <summary>What an instance's output says under <paramref name="key"/>, where it says it as text.</summary>
    private static string? TextOf(FlowInstance one, string key)
        => one.Output is JsonObject said && said[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    /// <summary>A set the run keeps by how each instance stands.</summary>
    /// <param name="What">Its name, as a failure says it.</param>
    /// <param name="Of">The set, of what the run keeps.</param>
    /// <param name="Holds">Whether an instance is one it holds, looked at alone.</param>
    private readonly record struct Kept(string What, Func<FlowRunKept, FlowMadeOrder> Of, Func<FlowInstance, bool> Holds);
}
