using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// What a person expects of the older issues a run meets, stated without how the engine decides any of it: it reads what each
/// triage answered as the kit gave it, and of the run only how each instance ended, when, and what was asked and answered.
/// <list type="bullet">
/// <item>The run ends (held by what drives it).</item>
/// <item>An issue that stops a step, or is critical, is fixed by its solution, or a person decided on that fix.</item>
/// <item>What a triage would fix, or ask a person of, is fixed, asked or decided: never lost, though another triage only listed it or put it off.</item>
/// <item>Nobody is asked of one issue twice at once, nor of one a person decided, nor of one that is being fixed, or was.</item>
/// <item>A person who ignored an issue, or had a plan made of it, is not overruled, save where one of it is urgent.</item>
/// <item>A question is withdrawn only for what is so: a fix, a decision, or another question of the same issue.</item>
/// <item>One triage's issue is fixed once, and by a workaround once; and an issue once for all its triages, save where one is urgent, stopped its step or was met again after.</item>
/// <item>A step its issue stopped, as its triage found too, runs again once that is fixed; not where a person had ignored or planned the issue, for it was told to go on.</item>
/// </list>
/// Two titles are one issue once a triage said so.
/// </summary>
internal sealed class OlderIssueRules(int seed)
{
    /// <summary>What each triage answered, by its spelling, as the kit gave it last.</summary>
    private readonly Dictionary<string, Said> _said = new(StringComparer.Ordinal);

    /// <summary>For each triage: how it stood, from when.</summary>
    private readonly Dictionary<string, List<(int At, Stood How)>> _stood = new(StringComparer.Ordinal);

    /// <summary>When each question was first seen open.</summary>
    private readonly Dictionary<string, int> _askedAt = new(StringComparer.Ordinal);

    /// <summary>For each question seen open while a fix of its issue was made or done, the looks it stood so.</summary>
    private readonly Dictionary<string, int> _beside = new(StringComparer.Ordinal);

    /// <summary>The questions seen withdrawn.</summary>
    private readonly HashSet<string> _withdrawn = new(StringComparer.Ordinal);

    /// <summary>When each visit of a fix was first seen.</summary>
    private readonly Dictionary<string, int> _fixedAt = new(StringComparer.Ordinal);

    /// <summary>For each step, the last of its attempts seen to begin.</summary>
    private readonly Dictionary<string, long> _begun = new(StringComparer.Ordinal);

    /// <summary>The most triages one report of an issue may be given: twice what the kit's reports raise.</summary>
    private const int MostAgain = 12;

    /// <summary>The questions seen given a plan.</summary>
    private readonly HashSet<string> _planned = new(StringComparer.Ordinal);

    /// <summary>The handlers seen raised.</summary>
    private readonly HashSet<string> _raised = new(StringComparer.Ordinal);

    /// <summary>The groups seen to have ended done.</summary>
    private readonly HashSet<string> _ended = new(StringComparer.Ordinal);

    /// <summary>The steps seen to have failed for a circle of fixes.</summary>
    private readonly HashSet<string> _cut = new(StringComparer.Ordinal);

    /// <summary>
    /// The steps an issue stopped that was settled with nothing built of it - listed, planned, given up - as the group they are in ended
    /// done: a work item is folded and its agent closed then, so none runs again, though its issue is fixed for another since. One whose
    /// group ended while its issue was open, or its rerun was owed, is none of them. And the handlers one so settled had stopped: the
    /// ending each answers was over then.
    /// </summary>
    private readonly HashSet<string> _overSettled = new(StringComparer.Ordinal);

    /// <summary>What first went on past a step an issue stopped; null while nothing did.</summary>
    private string? _wentPast;

    /// <summary>How often the run was looked at.</summary>
    private int _now;

    /// <summary>What a triage answered, and the triage it named, with the title of its issue, for that one may be answering still.</summary>
    private sealed record Said(string Title, bool Stops, string Course, string? By, string? Named, bool Urgent);

    /// <summary>How a triage stands: its state, what its record says became of its issue, and whether what it answered was refused - a person is asked of that, or gave it up for that -, so it said nothing of its issue.</summary>
    private sealed record Stood(FlowInstanceState State, string? Course, bool Workaround, bool Earlier, bool Refused)
    {
        /// <summary>Whether a person's decision stands on it that has nothing fixed by its solution.</summary>
        public bool Decided => State == FlowInstanceState.Done && (Course is "ignore" or "plan" || Workaround || Earlier);

        /// <summary>Whether it ended without saying what becomes of its issue, or its fix was given up.</summary>
        public bool Undecided => State is FlowInstanceState.Failed or FlowInstanceState.Skipped or FlowInstanceState.NotRun or FlowInstanceState.Stopped;
    }

    /// <summary>Keeps what the kit answers for the triage <paramref name="who"/>, which names <paramref name="by"/>, of the issue titled <paramref name="named"/>, where it names one.</summary>
    public void Answers(string who, FlowPreExistingReport issue, string course, string? by, string? named, bool urgent) => _said[who] = new(issue.Title, issue.Blocks, course, by, named, urgent);

    /// <summary>Looks at the run: how each triage stands, and what is asked.</summary>
    /// <param name="run">The run.</param>
    /// <param name="stopping">Whether its session is to stop, asked to or for a failure that ends the run, and settles nothing more: what a question is withdrawn for is seen to by the session that takes the run up.</param>
    public void See(FlowCoordinator run, bool stopping)
    {
        _now++;
        AsAPersonSaidInstead(run);

        foreach (var triage in TriagesOf(run))
        {
            var how = new Stood(triage.State, Text(triage, "course"), Text(triage, "course") == "fix" && Text(triage, "chosen") == "workaround", Text(triage, "course") == "duplicate" && Text(triage, "duplicates")?.StartsWith("r0/", StringComparison.Ordinal) == true, triage is { State: FlowInstanceState.Paused or FlowInstanceState.Skipped, Error: not null });
            var held = _stood.TryGetValue(triage.Spelling, out var kept) ? kept : _stood[triage.Spelling] = [];

            if (held.Count == 0 || held[^1].How != how)
            {
                held.Add((_now, how));
            }
        }

        foreach (var group in run.Instances.Values.Where(step => step is { Step.IsGroup: true, State: FlowInstanceState.Done, EndedIn: > 0 }))
        {
            _builtAfter.UnionWith(run.Instances.Values.Where(visit => IsAFix(visit) && visit.State == FlowInstanceState.Done && visit.EndedIn > group.EndedIn).Select(visit => (group.Id, visit.Id)));
        }

        // Each triage raised again comes of another issue that ended without what its answer needed: more than there are issues to name is a circle.
        var often = TriagesOf(run).GroupBy(triage => (triage.RaisedBy, triage.ReportedIn, triage.Issue!.Title)).FirstOrDefault(same => same.Count() > MostAgain);
        Hold(often is null, $"'{often?.Key.Title}', which {often?.Key.RaisedBy?.Spelling} met once, is triaged again and again");

        foreach (var asked in run.OpenQuestions)
        {
            if (asked.Kind == FlowQuestions.OlderIssue && _askedAt.TryAdd(asked.Id, _now))
            {
                NotDecidedBefore(run, asked);
            }
        }

        foreach (var visit in run.Instances.Values.Where(IsAFix))
        {
            _ = _fixedAt.TryAdd(visit.Spelling, _now);
        }

        foreach (var asked in run.Questions.Where(asked => asked is { Kind: FlowQuestions.OlderIssue, State: "withdrawn" }).Where(asked => _withdrawn.Add(asked.Id)))
        {
            WithdrawnForWhatIsSo(run, asked);
        }

        // A question goes a pass or two after what it is withdrawn for; one that stands on is asked of what is under repair.
        foreach (var (id, of, fix) in stopping ? [] : AskedBesideAFix(run))
        {
            _beside[id] = _beside.GetValueOrDefault(id) + 1;
            Hold(_beside[id] < 4, $"a person is asked by {id} of what {of} found, which {fix.Spelling}, for {fix.RaisedBy?.Spelling}, fixes or fixed, and goes on being asked");
        }
    }

    /// <summary>
    /// Has each triage that failed, and whose issue a person had fixed by a solution of their own, say that in the place of what its agent answered, if
    /// it answered at all: its issue is to be fixed, and is no more one that shares another's cause. A repeat of an issue whose fix did
    /// not hold is that issue still.
    /// </summary>
    private void AsAPersonSaidInstead(FlowCoordinator run)
    {
        foreach (var asked in run.Questions.Where(asked => asked.Kind == "failure" && asked.Given.LastOrDefault(given => given.ReplacedAt is null) is { Answer: "fix" }))
        {
            if (run.Instances.Values.FirstOrDefault(step => step.Id == asked.Instance) is { Step.Name: "triage", Issue: { } issue, State: FlowInstanceState.Done } triage && _instead.Add(asked.Id))
            {
                var said = _said.GetValueOrDefault(triage.Spelling);
                _said[triage.Spelling] = new(issue.Title, issue.Blocks, "fix", null, said?.Course == "join" ? null : said?.Named, said?.Urgent ?? issue.Blocks);
            }
        }
    }

    /// <summary>The questions of a triage's failure that a person was seen to answer with a solution of their own (<see cref="AsAPersonSaidInstead"/>).</summary>
    private readonly HashSet<string> _instead = new(StringComparer.Ordinal);

    /// <summary>Whether what a question was withdrawn for is so: the issue is sent to be fixed, or decided, or asked of a person by another.</summary>
    private void WithdrawnForWhatIsSo(FlowCoordinator run, FlowQuestion asked)
    {
        var of = run.Instances.Values.Single(step => step.Id == asked.Instance).Spelling;

        if (!_said.TryGetValue(of, out var said))
        {
            return;
        }

        var one = OneIssue(said.Title, _now);
        var here = TriagesOf(run).Where(other => _said.TryGetValue(other.Spelling, out var its) && one.Contains(its.Title)).Concat(Joined(run, one)).Select(other => other.Spelling).Distinct(StringComparer.Ordinal);
        Hold(
            here.Any(other => _stood[other][^1].How is var how && (how.Decided || how.Undecided || (how.State == FlowInstanceState.Done && how.Course == "fix") || (other != of && how is { State: FlowInstanceState.Paused, Course: "ask" }))),
            $"{asked.Id}, which asked a person of what {of} found, was withdrawn though nothing has it fixed, decided or asked: {asked.Withdrawn}");
    }

    /// <summary>Each open question of an older issue a fix of which works, or was done since it was met.</summary>
    private IEnumerable<(string Id, string Of, FlowInstance Fix)> AskedBesideAFix(FlowCoordinator run)
    {
        foreach (var asked in run.OpenQuestions.Where(asked => asked.Kind == FlowQuestions.OlderIssue))
        {
            var of = run.Instances.Values.Single(step => step.Id == asked.Instance);

            if (_said.TryGetValue(of.Spelling, out var said)
                && FixesOf(run, OneIssue(said.Title, _now), of).FirstOrDefault(visit => visit.State == FlowInstanceState.Running || (visit.State == FlowInstanceState.Done && visit.EndedIn > of.ReportedIn)) is { } fix)
            {
                yield return (asked.Id, of.Spelling, fix);
            }
        }
    }

    /// <summary>What holds while the run waits for a person alone.</summary>
    public void AtAPause(FlowCoordinator run)
    {
        var open = run.OpenQuestions.Where(asked => asked.Kind == FlowQuestions.OlderIssue).Select(asked => (asked.Id, Of: run.Instances.Values.Single(step => step.Id == asked.Instance))).ToList();

        foreach (var (id, of) in open)
        {
            var one = OneIssue(_said[of.Spelling].Title, _now);
            Hold(open.Count(other => one.Contains(_said[other.Of.Spelling].Title)) == 1, $"a person is asked of one issue twice at once: {id}, of {of.Spelling}, beside another");
        }

        foreach (var (id, of, fix) in AskedBesideAFix(run))
        {
            Hold(false, $"a person is asked by {id} of what {of} found, which {fix.Spelling}, for {fix.RaisedBy?.Spelling}, fixes or fixed");
        }
    }

    /// <summary>What holds once the run is done.</summary>
    /// <param name="run">The run.</param>
    /// <param name="definition">What it runs.</param>
    public void AtTheEnd(FlowCoordinator run, WorkflowDefinition definition)
    {
        EachHandlerWasRaised(run, definition);

        var triages = TriagesOf(run).ToList();

        foreach (var triage in triages.Where(triage => _said.ContainsKey(triage.Spelling) && triage.State is FlowInstanceState.Done or FlowInstanceState.Skipped))
        {
            var said = _said[triage.Spelling];
            var one = OneIssue(said.Title, _now);
            var fixes = FixesOf(run, one).Where(visit => visit.State == FlowInstanceState.Done && visit.EndedIn > triage.ReportedIn).ToList();
            var here = triages.Where(other => _said.TryGetValue(other.Spelling, out var its) && one.Contains(its.Title)).ToList();

            // A triage of the same report again holds the issue in the place of the one before it.
            var again = TriagedAgain(run, triage);

            // A person who gives a fix up says so of the one triage: another of the issue is triaged again, or fixed.
            var givenUp = triage.State == FlowInstanceState.Skipped;

            Hold(
                again || givenUp || Text(triage, "course") != "join" || triage.Output!["fixedAlone"] is null || run.Instances.Values.Any(visit => IsAFix(visit) && visit.RaisedBy == triage),
                $"{triage.Spelling} says its issue was given a fix of its own, and no visit was made for it");

            Hold(again || givenUp || !said.Urgent || !IsFixedUnread(run, triage), $"the issue of {triage.Spelling}, which stops a step or is critical, counts as fixed, and no visit that was given it was done");

            if (!again && said.Urgent && said.Course is not ("unproven" or "next"))
            {
                Hold(fixes.Count > 0 || givenUp, $"the issue of {triage.Spelling}, which stops a step or is critical, was neither fixed nor given up by a person");
            }

            if (!again && said.Course is "fix" or "ask")
            {
                Hold(
                    fixes.Count > 0 || givenUp || here.Concat(Joined(run, one)).Any(other => _stood[other.Spelling].Any(stood => stood.How.Decided)),
                    $"{triage.Spelling} answered {said.Course}, and its issue was neither fixed, asked of a person, nor decided");
            }

            // A step whose own triage found nothing in its way, or put it off, was told to go on: what others have fixed since is not what it waits for.
            // Nor does one whose own fix a person gave up, nor one whose issue a person had decided on as its triage ended, where
            // nothing made it urgent.
            // As it ended last: an attempt of it that failed before said nothing.
            var stands = _stood[triage.Spelling];
            var answeredAt = stands[Math.Min(stands.FindLastIndex(stood => stood.How.State is FlowInstanceState.Running or FlowInstanceState.NotStarted or FlowInstanceState.Failed or FlowInstanceState.Stopped) + 1, stands.Count - 1)].At;
            var before = OneIssue(said.Title, answeredAt);
            var toldToGoOn = WasDecided(triage) || !said.Urgent && here.Any(other => other != triage && before.Contains(_said[other.Spelling].Title) && How(other.Spelling, answeredAt) is { Decided: true, Workaround: true });

            if (!again && !toldToGoOn && !TakenBack(run, triage) && !_overSettled.Contains(triage.RaisedBy?.Id ?? string.Empty) && triage.State == FlowInstanceState.Done && said is { Stops: true, Course: not ("unproven" or "next") } && (said.Urgent || said.Course == "fix") && !FlowCoordinator.WaitIsCut(triage) && triage.RaisedBy is { RaisedByUpdate: null } reporter && !FailedForACircle(reporter) && fixes.Any(fix => VisitAround(run, reporter) is not { } around || fix.EndedIn < around.EndedIn))
            {
                Hold(
                    run.Instances.Values.Any(step => Named(step) == Named(reporter) && step.MadeAt > reporter.MadeAt) || reporter.AttemptBegan > fixes.Max(visit => visit.EndedIn),
                    $"{reporter.Spelling}, stopped by the issue of {triage.Spelling}, did not run again though {fixes[0].Spelling} fixed it");
            }
        }

        foreach (var by in run.Instances.Values.Where(step => IsAFix(step) && step.State == FlowInstanceState.Done).GroupBy(visit => visit.RaisedBy!))
        {
            var workarounds = by.Count(visit => ByAWorkaround(run, visit));
            Hold(workarounds <= 1 && by.Count() - workarounds <= 1, $"the issue of {by.Key.Spelling} was fixed more than once: {string.Join(", ", by.Select(visit => visit.Spelling))}");

            // What an issue repeats or joins is fixed for it where it cannot wait: then that is its fix, and it is given none beside.
            var beside = run.Instances.Values.FirstOrDefault(visit => IsAFix(visit) && visit.State == FlowInstanceState.Done && !ByAWorkaround(run, visit) && Text(visit.RaisedBy!, "fixedFor") == by.Key.Spelling);
            Hold(beside is null || by.Count() == workarounds, $"the issue of {by.Key.Spelling} was fixed twice: by {string.Join(", ", by.Select(visit => visit.Spelling))}, and by {beside?.Spelling}, for {beside?.RaisedBy?.Spelling}, made for it");
        }

        foreach (var visit in run.Instances.Values.Where(step => IsAFix(step) && !ByAWorkaround(run, step) && _said.ContainsKey(step.RaisedBy!.Spelling)).OrderBy(visit => visit.MadeAt))
        {
            var source = visit.RaisedBy!;
            var sent = BeganAt(run, source, visit);
            var one = OneIssue(_said[source.Spelling].Title, sent);

            if (_said.Any(said => said.Value.Urgent && one.Contains(said.Value.Title)) || run.Questions.Any(asked => asked.Instance == source.Id && asked.Given.Any(given => given.Answer == "fix")))
            {
                continue;
            }

            var decided = _said.Where(said => one.Contains(said.Value.Title)).Select(said => said.Key).FirstOrDefault(other => _stood[other].LastOrDefault(stood => stood.At < sent).How is { State: FlowInstanceState.Done, Course: "ignore" or "plan" });
            Hold(decided is null, $"{visit.Spelling}, for {source.Spelling}, fixes what a person decided on for {decided}, though nothing makes it urgent");

            // A next visit of a fix comes of what a person answered of that very fix.
            var next = run.Instances.Values.Any(other => IsAFix(other) && ReferenceEquals(other.RaisedBy, source) && other.MadeAt < visit.MadeAt);
            var twice = next ? null : run.Instances.Values.FirstOrDefault(other => IsAFix(other) && !ByAWorkaround(run, other) && other.State == FlowInstanceState.Done && visit.State == FlowInstanceState.Done
                && !ReferenceEquals(other.RaisedBy, source) && other.MadeAt < visit.MadeAt && other.EndedIn > source.ReportedIn && _said.TryGetValue(other.RaisedBy!.Spelling, out var its) && one.Contains(its.Title));

            // One that joined an issue whose fix was done already has a fix of its own, to add what that one left; and so has each
            // of the steps an issue stopped, where that step works.
            Hold(twice is null || _said[source.Spelling] is { Course: "join" } or { Stops: true }, $"{visit.Spelling}, for {source.Spelling}, fixes again what {twice?.Spelling}, for {twice?.RaisedBy?.Spelling}, fixed, though nothing makes it urgent");
        }

        OneVisitForTheLate(run);

        // What waited for a handler runs once that is over, however often it was raised again.
        var left = run.Instances.Values.FirstOrDefault(step => step.Step.Name == "close" && step.State == FlowInstanceState.NotRun && (step.DeclaredScope!.OwnGroupInstance ?? step.DeclaredScope.GroupInstance)?.State == FlowInstanceState.Done);
        Hold(left is null, $"{left?.Spelling} was never run, for {left?.NotRunBecause}, though its group ended done");
        Hold(_wentPast is null, _wentPast ?? string.Empty);
        var stuck = run.Instances.Values.FirstOrDefault(step => step.Step.Name == "fixer" && step.Error?.StartsWith("it could not start", StringComparison.Ordinal) == true);
        Hold(stuck is null, $"{stuck?.Spelling} never began: {stuck?.Error}");
        Hold(run.OpenQuestions.Count == 0, "the run is done with a question open");
    }

    /// <summary>
    /// Nothing goes on past a step an issue stopped, looked at as each thing begins or ends: no step that depends on one starts, and
    /// no group one is in ends done, while <see cref="IsOpen"/> says of an issue of it that it may yet be fixed, or while its rerun
    /// is owed. Read of what the triages, their fixes and the redirects say then, by no word of the engine's own rule. Kept, for
    /// the first there is; said at the run's end.
    /// </summary>
    /// <param name="run">The run.</param>
    /// <param name="view">Its schedule, live.</param>
    /// <param name="last">What was done last.</param>
    public void NothingGoesPastAStoppedStep(FlowCoordinator run, FlowCoordinator.ScheduleView view, string last)
    {
        // Circles that share a visit are cut in one pass: the visit of a step cut there stood open for each of them, though it failed with that step since.
        var cutNow = run.Instances.Values.Where(step => !step.Step.IsGroup && FailedForACircle(step) && _cut.Add($"{step.Id} {step.Attempt.ToString(CultureInfo.InvariantCulture)}")).ToHashSet();

        foreach (var step in cutNow)
        {
            _wentPast ??= WaitsRound(run, step, cutNow) ? null : $"{step.Spelling} was failed for a circle of fixes ({step.Error}) that is none, once {last}";
        }

        foreach (var redirect in view.Redirects)
        {
            // A handler's own is over only once no issue stops it; and a step told to go on by what a person decided is never sent back for what is fixed since.
            _wentPast ??= StoppedBy(run, view, redirect.Handler) is { } why ? $"the run is sent to '{redirect.SentBack?.Spelling ?? redirect.Set[0].Declaration.Name}' by {why}, once {last}"
                : redirect.SentBack is { } back && SentBackFor(run, back, redirect.Handler) is { Count: > 0 } stopped && stopped.All(WasDecided)
                    ? $"{back.Spelling} is to run again by {redirect.Handler.Spelling}, though it went on for what a person had decided of each issue that fixed, once {last}" : null;
            _wentPast ??= redirect.SentBack is { } fixedFor && TriagesOf(run).Where(triage => triage.RaisedBy == fixedFor && triage.Issue!.Blocks).GroupBy(triage => triage.Issue!.Title).Select(same => same.Last()).FirstOrDefault(triage => IsFixedUnread(run, triage)) is { } unread
                ? $"{fixedFor.Spelling} is to run again by {redirect.Handler.Spelling}, though no visit was given what {unread.Spelling} found, once {last}" : null;
        }

        // A person is given the plan of a visit that no issue stops, never half of one.
        foreach (var asked in run.Questions.Where(asked => asked.Plan is not null && _planned.Add(asked.Id)))
        {
            var made = run.Instances.Values.Where(step => step.PlansFor == asked.Id).MaxBy(step => step.MadeAt);
            _wentPast ??= made is not { State: FlowInstanceState.Done } ? $"{asked.Id} was given a plan by {made?.Spelling ?? "no step"}, which stands {made?.State}, once {last}"
                : StoppedBy(run, view, made) is { } why ? $"{asked.Id} was given the plan of {why}, once {last}" : null;
        }

        foreach (var step in run.Instances.Values)
        {
            var began = step.State is FlowInstanceState.Running && _begun.GetValueOrDefault(step.Id) < step.AttemptBegan;
            _begun[step.Id] = Math.Max(_begun.GetValueOrDefault(step.Id), step.AttemptBegan);

            if (began && step is { Attempt: 1, IsAlways: false, DeclaredScope: { } scope })
            {
                foreach (var name in step.Step.DependsOn ?? [])
                {
                    // Past what it depends on, and past what that one's failure raised: what depends on a step that ended done starts beside its handlers; nor past a handler that failed, save where one of its own has put that right.
                    var before = scope.Members.GetValueOrDefault(name);
                    _wentPast ??= before is { Step.On: not null, State: not (FlowInstanceState.Done or FlowInstanceState.Skipped), HandledBy: null } ? $"{step.Spelling} began past {before.Spelling}, which stands {before.State}, once {last}" : null;
                    _wentPast ??= new[] { before }.Concat(run.Instances.Values.Where(handler => handler.Step.On is not null && before is { State: not FlowInstanceState.Done } && handler.RaisedBy == before)).Select(waited => StoppedBy(run, view, waited)).FirstOrDefault(why => why is not null) is { } why
                        ? $"{step.Spelling} began past {why}, once {last}" : null;
                }

                // What takes the run's issues waits for more than a step does: for each triage and each fix at work, whoever met the issue, and for each plan a person has made.
                _wentPast ??= step.Step.TakesIssues is true && run.Instances.Values.FirstOrDefault(other => other is { State: FlowInstanceState.NotStarted or FlowInstanceState.Running or FlowInstanceState.Paused } ? other.Step.Name == "triage" || IsAFix(other)
                    : other.Step.Name == "triage" && other.State == FlowInstanceState.Done && Text(other, "course") == "plan" && other.Output!["plan"] is null) is { } open
                        ? $"{step.Spelling} took the run's issues while {open.Spelling} was {(open.State == FlowInstanceState.Done ? "still to be given its plan" : "at work")}, once {last}" : null;
            }

            // Looked at as it is raised: one raised before its source was stopped anew, by what became of its issue since, goes on.
            if (step.Step.On is not null && step.RaisedBy is not null && _raised.Add(step.Id))
            {
                _wentPast ??= StoppedBy(run, view, step.RaisedBy) is { } why ? $"{step.Spelling} was raised by {why}, once {last}" : null;
            }

            if (IsAHandler(step) && step is { State: FlowInstanceState.Done, StoppedByAnIssue: false } && IsSettled(run, view, step))
            {
                // The ending a handler answers is over with it: it is never raised again for that one, though its issue, only listed or put off, is fixed for another since.
                _ = _overSettled.Add(step.Id);
            }

            if (step is { Step.IsGroup: true, State: not FlowInstanceState.Done })
            {
                // One a process cut at a write saw end is open for the next: that end is looked at as it comes.
                _ = _ended.Remove(step.Id);
            }

            if (step is { Step.IsGroup: true, State: FlowInstanceState.Done } && _ended.Add(step.Id))
            {
                foreach (var member in new[] { step.OwnScope, step.ScopeOf }.OfType<Scope>().Concat(step.Children).Where(inside => inside.GroupInstance?.EndedFor is null).SelectMany(inside => inside.Members.Values))
                {
                    _wentPast ??= StoppedBy(run, view, member) is { } why ? $"{step.Spelling} ended done over {why}, once {last}" : null;

                    _ = IsSettled(run, view, member) ? _overSettled.Add(member.Id) : !IsAHandler(member) && _overSettled.Remove(member.Id);
                }
            }
        }
    }

    /// <summary>
    /// From the pass an issue is settled in, no step waits for it: one that waited for it alone is over, or is to run again, and what
    /// depends on it is ready where nothing else holds it. Read of what the triages, their fixes and the redirects say then; kept,
    /// for the first there is, and said at the run's end.
    /// </summary>
    /// <param name="run">The run.</param>
    /// <param name="view">Its schedule, live.</param>
    /// <param name="last">What was done last.</param>
    public void NobodyWaitsForWhatIsSettled(FlowCoordinator run, FlowCoordinator.ScheduleView view, string last)
    {
        // One whose issue is still to be given a triage waits for that, and none waits for a plan a person has made.
        _wentPast ??= run.Instances.Values.FirstOrDefault(step => step.StoppedByAnIssue && !step.IssuesOwed.Any(issue => issue.Blocks) && StoppedBy(run, view, step) is null) is { } waits
            ? $"{waits.Spelling} waits still for {waits.WaitsForIssues}, though every issue that stopped it is settled, once {last}" : null;
    }

    /// <summary>
    /// The agents that hold a seat never pass the run's limit, and one a step works in holds one, save where a deletion closes it or
    /// a take-in brings its tree up to date; and one that is paused says what it waits for.
    /// </summary>
    public void NoMoreSeatsThanTheLimit(FlowCoordinator run, FlowCoordinator.ScheduleView view)
    {
        var seated = view.AgentsOpen.Count(holder => holder.PausedFor is null) + run.Instances.Values.Count(step => step is { Step.Type: "create-agent", State: FlowInstanceState.Running } or { HasASeat: true, State: FlowInstanceState.NotStarted });
        var worked = run.Instances.Values.FirstOrDefault(step => step is { State: FlowInstanceState.Running, Step: { IsGroup: false, Type: not ("delete-agent" or "refresh") }, WorksIn: not null }
            && view.AgentsOpen.Any(holder => holder.PausedFor is not null && holder.Made == step.WorksIn));
        _wentPast ??= seated > view.Limits.MaxOpenAgents ? $"{seated} agents hold a seat, of {view.Limits.MaxOpenAgents} the run has: {string.Join(", ", view.AgentsOpen.Where(holder => holder.PausedFor is null).Concat(run.Instances.Values.Where(step => step is { Step.Type: "create-agent", State: FlowInstanceState.Running or FlowInstanceState.NotStarted })).Select(holder => $"{holder.Spelling} {holder.State}{(holder.HasASeat ? " given one" : string.Empty)}"))}"
            : worked is not null ? $"{worked.Spelling} runs in an agent that is paused" : null;
    }

    /// <summary>The triages of the issues that stopped <paramref name="back"/> which <paramref name="visit"/>, the visit that sends it back, fixed; all of them where it fixed none by any of their names.</summary>
    private List<FlowInstance> SentBackFor(FlowCoordinator run, FlowInstance back, FlowInstance visit)
    {
        var stopped = TriagesOf(run).Where(triage => triage.RaisedBy == back && triage.Issue!.Blocks).ToList();
        var fixedByIt = stopped.Where(triage => _said.TryGetValue(triage.Spelling, out var said) && FixesOf(run, OneIssue(said.Title, _now), triage, workarounds: true).Contains(visit)).ToList();

        return fixedByIt.Count > 0 ? fixedByIt : stopped;
    }

    /// <summary>
    /// Whether <paramref name="triage"/>, which said its issue shares the cause of another's, had no visit done that knew of it: none of its own,
    /// none of the issue itself since it was met, and none that began once its answer, and each that one led on by, had said where they
    /// lead, for the issue they lead to or for another late for it that this one goes with (<see cref="GoesWith"/>). Read of what the triages answered, where each ended in the run, and where each visit's first step began, never of what the
    /// run says a fix fixed.
    /// </summary>
    private bool IsFixedUnread(FlowCoordinator run, FlowInstance triage)
    {
        if (triage.State != FlowInstanceState.Done || Text(triage, "course") != "join" || !_said.TryGetValue(triage.Spelling, out var said) || said.Course != "join" || AgainOf(run, triage) is not null)
        {
            return false;
        }

        var one = OneIssue(said.Title, _now);

        return !run.Instances.Values.Any(visit => IsAFix(visit) && visit.State == FlowInstanceState.Done
            && (visit.RaisedBy == triage
                || (_said.TryGetValue(visit.RaisedBy!.Spelling, out var its) && one.Contains(its.Title) && visit.EndedIn > triage.ReportedIn)
                || (LeadsTo(triage, BeganWith(visit)) is { } root && root == LeadsTo(visit.RaisedBy!, BeganWith(visit)) && (root == visit.RaisedBy || GoesWith(run, triage, visit.RaisedBy!)))));

        // Where the answers given before a point of the run's order lead from one; null where one of them was still to come then.
        FlowInstance? LeadsTo(FlowInstance from, long before)
        {
            var passed = new HashSet<FlowInstance>();

            for (var at = from; passed.Add(at);)
            {
                if (at.EndedIn == 0 || at.EndedIn >= before || !_said.TryGetValue(at.Spelling, out var answered))
                {
                    return null;
                }

                if (answered is not { Course: "join" or "duplicate", By: { } by } || run.Instances.GetValueOrDefault(by) is not { } next)
                {
                    return at;
                }

                at = next;
            }

            return null;
        }
    }

    /// <summary>What nothing may go past of <paramref name="step"/>: itself, with the issue that stops it still; null for none. Those are gone past: one of a visit of the recovery that is over, and one planned beside the hold of an update, whose planning step is over with its plan; nor does one in a group that fails stop what is at work there. Nor does an issue stop it whose wait closed a circle of fixes, and was cut (<see cref="WaitsRound"/>).</summary>
    private string? StoppedBy(FlowCoordinator run, FlowCoordinator.ScheduleView view, FlowInstance? step)
    {
        if (step is not { State: FlowInstanceState.Done, LeftBy: null, RaisedByUpdate: null } || VisitAround(run, step) is { State: FlowInstanceState.Done or FlowInstanceState.Failed or FlowInstanceState.Skipped or FlowInstanceState.NotRun } || (view.HeldPlanner is not null && step.Spelling.StartsWith("planning.", StringComparison.Ordinal)))
        {
            return null;
        }

        // A handler gone past with the ending it answers, once nothing stopped it, waits for nothing that becomes of its issue since.
        if (IsAHandler(step) && _overSettled.Contains(step.Id))
        {
            return null;
        }

        // A handler raised again since for the ending it answers is over: the visit that came after it goes on with it.
        if (step.Step.On is not null && step.RaisedBy is not null && run.Instances.Values.Any(other => other.RaisedBy == step.RaisedBy && other.RaisedByAttempt == step.RaisedByAttempt && other.Step.Name == step.Step.Name && other.MadeAt > step.MadeAt))
        {
            return null;
        }

        // A step whose group fails, for a member's failure it took, waits for no issue: what the group's failure leads to does not wait for that fix, and what is at work in it runs to its end.
        if (run.Instances.Values.Any(member => member is { State: FlowInstanceState.Failed, Failure: FlowFailure.TakenByGroup } && member.Spelling.LastIndexOf('.') is > 0 and var at && step.Spelling.StartsWith(member.Spelling[..(at + 1)], StringComparison.Ordinal)))
        {
            return null;
        }

        // The last triage of each says what became of it, whether its wait was cut among that: one it took the place of says nothing more.
        foreach (var triage in TriagesOf(run).Where(triage => triage.RaisedBy == step && triage.Issue!.Blocks).GroupBy(triage => triage.Issue!.Title).Select(same => same.Last()).Where(triage => !FlowCoordinator.WaitIsCut(triage) && !triage.ItsWaitIsLetGo))
        {
            if (!WasDecided(triage) && IsOpen(run, triage, []))
            {
                return $"{step.Spelling}, which the issue of {triage.Spelling} stops";
            }
        }

        return view.Redirects.Any(redirect => redirect.SentBack == step) ? $"{step.Spelling}, which is to run again" : null;
    }

    /// <summary>Whether <paramref name="step"/> is a handler an ending raised.</summary>
    private static bool IsAHandler(FlowInstance step) => step is { Step.On: not null, RaisedBy: not null };

    /// <summary>The visit of the recovery <paramref name="step"/> is a step of, by where each stands; null for none.</summary>
    private static FlowInstance? VisitAround(FlowCoordinator run, FlowInstance step)
        => run.Instances.Values.Where(visit => visit.Step.Name == FlowScope.Recovery && step.Spelling.StartsWith($"{visit.Spelling}.", StringComparison.Ordinal)).MaxBy(visit => visit.Spelling.Length);

    /// <summary>Whether the last attempt of <paramref name="step"/> was failed for a circle of fixes: what becomes of it is that failure's to say, never the fix of another issue it met.</summary>
    private static bool FailedForACircle(FlowInstance step) => step.Error?.EndsWith(" would ever end", StringComparison.Ordinal) == true;

    /// <summary>
    /// Whether the visit <paramref name="failed"/> is a step of would have waited for itself: from the fixes of the issues whose wait
    /// it gave up, over each visit at work, the open issues that stop its steps, and the fixes of those, back to that visit. Read of
    /// what the triages and their fixes say, by no word of the engine's own walk.
    /// </summary>
    /// <param name="run">The run.</param>
    /// <param name="failed">The step.</param>
    /// <param name="cutNow">The steps failed for a circle since the run was last looked at, it among them: each stood stopped, in a visit at work, as the circles were found.</param>
    private bool WaitsRound(FlowCoordinator run, FlowInstance failed, HashSet<FlowInstance> cutNow)
    {
        var from = VisitAround(run, failed);
        var open = cutNow.Select(step => VisitAround(run, step)).OfType<FlowInstance>().ToHashSet();
        var seen = new HashSet<FlowInstance>();
        var next = new Stack<FlowInstance>(TriagesOf(run).Where(triage => triage.RaisedBy == failed && FlowCoordinator.WaitIsCut(triage)).SelectMany(triage => WaitedFor(run, triage, open)));

        while (from is not null && next.TryPop(out var visit))
        {
            if (visit == from)
            {
                return true;
            }

            if (seen.Add(visit))
            {
                foreach (var triage in TriagesOf(run).Where(triage => triage.Issue!.Blocks && AgainOf(run, triage) is null && !FlowCoordinator.WaitIsCut(triage) && triage.RaisedBy is { LeftBy: null } by && (by.State == FlowInstanceState.Done || cutNow.Contains(by)) && VisitAround(run, by) == visit && IsOpen(run, triage, [])))
                {
                    foreach (var on in WaitedFor(run, triage, open))
                    {
                        next.Push(on);
                    }
                }
            }
        }

        return false;
    }

    /// <summary>The visits at work that are to end before the issue of <paramref name="triage"/> is fixed: those that fix it, by any of its names or by what it joined, and, for a fix sent that has no visit yet, each that mends an issue its own would mend too (<see cref="Mends"/>). One that shares none waits for none: it is made beside the visit it was met in.</summary>
    /// <param name="run">The run.</param>
    /// <param name="triage">The triage.</param>
    /// <param name="open">The visits a step of which was failed for a circle just now: each was at work then, and may have failed with that step since.</param>
    private IEnumerable<FlowInstance> WaitedFor(FlowCoordinator run, FlowInstance triage, HashSet<FlowInstance> open)
    {
        var one = OneIssue(triage.Issue!.Title, _now);
        var causes = one.Concat(Joined(run, one).Select(joined => joined.Issue!.Title)).ToHashSet(StringComparer.Ordinal);
        var triages = TriagesOf(run).Where(other => causes.Contains(other.Issue!.Title)).ToList();

        var atWork = run.Instances.Values.Where(visit => IsAFix(visit) && (open.Contains(visit) || visit.State is FlowInstanceState.Running or FlowInstanceState.Paused)).ToList();
        var toCome = triages.Where(other => other.State == FlowInstanceState.Done && Text(other, "course") == "fix" && !atWork.Any(visit => visit.RaisedBy == other) && IsOpen(run, other, [])).SelectMany(other => Mends(run, other)).ToHashSet(StringComparer.Ordinal);

        return atWork.Where(visit => triages.Contains(visit.RaisedBy!) || Mends(run, visit.RaisedBy!).Overlaps(toCome));
    }

    /// <summary>The titles of the issues a visit of the fix <paramref name="source"/> sent mends: its own, by each of its names, and each that a triage of it joined to that one.</summary>
    private HashSet<string> Mends(FlowCoordinator run, FlowInstance source)
        => _said.Values.Select(said => said.Title).Append(source.Issue!.Title).Distinct(StringComparer.Ordinal)
            .Where(title => OneIssue(title, _now) is var one && (one.Contains(source.Issue.Title) || Joined(run, one).Contains(source)))
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>The triages whose step was seen to go on for what a person had decided of their issue (<see cref="WentOn"/>).</summary>
    private readonly HashSet<string> _wentOn = new(StringComparer.Ordinal);

    /// <summary>
    /// Whether the step that met the issue of <paramref name="triage"/> went on for what a person had decided of it, whatever became of the
    /// issue since: seen as it did (<see cref="WentOn"/>), for a decision overruled before that, while the step waited for another
    /// issue or as it came to stand for this one, told the step nothing.
    /// </summary>
    private bool WasDecided(FlowInstance triage) => _wentOn.Contains(triage.Spelling);

    /// <summary>
    /// Keeps, of each step whose issues stop it no more as a pass ends - each triaged, none that may yet be fixed, and no rerun of it
    /// owed for one that was fixed or on its way (<see cref="OwedARerun"/>), which one that stands decided never owes, though the same issue
    /// was fixed for another since it was met: its step is told to go on, not that a fix was made for it -, those a person
    /// ignored or had a plan made of, by the triage itself or, for one that is not urgent, by the one it repeats: the step goes on
    /// for that. Never asked of a session that is to stop, or that a failure ends: it settles nothing.
    /// </summary>
    /// <param name="run">The run.</param>
    /// <param name="view">Its schedule, live.</param>
    public void WentOn(FlowCoordinator run, FlowCoordinator.ScheduleView view)
    {
        foreach (var met in TriagesOf(run).Where(triage => triage.Issue!.Blocks && triage.RaisedBy is { State: FlowInstanceState.Done, LeftBy: null }).GroupBy(triage => triage.RaisedBy!))
        {
            var last = met.GroupBy(triage => triage.Issue!.Title).Select(same => same.Last()).ToList();

            if (!met.Key.IssuesOwed.Any(issue => issue.Blocks) && last.All(triage => WasDecided(triage) || !IsOpen(run, triage, []))
                && !view.Redirects.Any(redirect => redirect.SentBack == met.Key) && !last.Any(triage => !StandsDecided(run, triage) && OwedARerun(run, triage)))
            {
                _wentOn.UnionWith(last.Where(triage => StandsDecided(run, triage)).Select(triage => triage.Spelling));
            }
        }
    }

    /// <summary>
    /// Whether the step that met the issue of <paramref name="triage"/> is to run again for what was built of it since, its solution or a
    /// workaround: it did not go on for a decision on that issue, and the run had not gone past it as that ended, the group it is in over. Nor
    /// for an issue its own triage could not prove, only listed or put off: the step is told to go on, whatever is built of that issue for another.
    /// </summary>
    private bool OwedARerun(FlowCoordinator run, FlowInstance triage)
        => !WasDecided(triage) && Text(triage, "course") is not ("unproven" or "list" or "next") && triage.RaisedBy is { } step && _said.TryGetValue(triage.Spelling, out var said)
            && FixesOf(run, OneIssue(said.Title, _now), triage, workarounds: true).Any(visit => visit.State == FlowInstanceState.Done && visit.EndedIn > triage.ReportedIn
                && !run.Instances.Values.Any(group => group.Step.IsGroup && step.Spelling.StartsWith($"{group.Spelling}.", StringComparison.Ordinal) && _builtAfter.Contains((group.Id, visit.Id))));

    /// <summary>What was built after a group was over, each as the two were seen: kept, for an update of the plan may put the group in progress again.</summary>
    private readonly HashSet<(string Group, string Visit)> _builtAfter = [];

    /// <summary>Whether a person's word to ignore it, or a plan of it, is what stands now for the issue of <paramref name="triage"/>: its own, or, where that is not urgent, the one it repeats.</summary>
    private static bool StandsDecided(FlowCoordinator run, FlowInstance triage)
    {
        var walked = new HashSet<FlowInstance>();

        for (FlowInstance? at = triage; at is { State: FlowInstanceState.Done } && walked.Add(at);)
        {
            if (Text(at, "course") is "ignore" or "plan")
            {
                return true;
            }

            if (Text(at, "course") != "duplicate" || (at == triage && (FlowBlocker.In(at.Output) || at.Output!["critical"]?.GetValue<bool>() == true)))
            {
                return false;
            }

            if (Text(at, "duplicates")?.StartsWith("r0/", StringComparison.Ordinal) == true)
            {
                return true;
            }

            at = run.Instances.GetValueOrDefault(Text(at, "duplicates") ?? string.Empty);

            while (at is not null && AgainOf(run, at) is { } again)
            {
                at = again;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether the issue of <paramref name="triage"/> may yet be fixed, by what the triages and their fixes say, each followed to the
    /// one it names: it is triaged, or being fixed, or a visit of its fix is still to come; or what it named ended without what it
    /// needs, so it is to be triaged again on its own, or given a fix. One a person has a plan made of is settled from that answer on: no
    /// step waits for the plan, and what takes the run's issues, which does, is asked of that beside this.
    /// </summary>
    private bool IsOpen(FlowCoordinator run, FlowInstance triage, HashSet<FlowInstance> seen)
    {
        if (!seen.Add(triage))
        {
            return false;
        }

        // One triaged again on its own since says nothing more of the issue: the triage that took its place does.
        if (AgainOf(run, triage) is { } again && !seen.Contains(again))
        {
            return IsOpen(run, again, seen);
        }

        if (AtWork(triage))
        {
            return true;
        }

        if (triage.State != FlowInstanceState.Done)
        {
            return false;
        }

        var visits = VisitsOf(triage);

        if (visits.Any(AtWork))
        {
            return true;
        }

        var course = Text(triage, "course");

        if (course == "fix" || (course == "join" && IsFixedAlone(triage)))
        {
            // Its next visit is still to come where its last failed: one that was given up has its triage skipped, never done. One given
            // a workaround before, and to be fixed by its solution since for another, has that visit still to come, whatever the workaround's did.
            var solving = Text(triage, "chosen") == "workaround" ? visits : [.. visits.Where(visit => !ByAWorkaround(run, visit))];
            return solving.Count == 0 || solving[^1].State == FlowInstanceState.Failed;
        }

        if (course is not ("join" or "duplicate"))
        {
            return false;
        }

        var root = triage;
        var chain = new HashSet<FlowInstance>();

        while (chain.Add(root))
        {
            var instead = course == "duplicate" && root != triage && AgainOf(run, root) is { } since && !chain.Contains(since) ? since : null;
            var next = instead ?? (root.State == FlowInstanceState.Done && Text(root, "course") == course && !(course == "join" && IsFixedAlone(root))
                ? run.Instances.GetValueOrDefault(Text(root, course == "join" ? "joins" : "duplicates") ?? string.Empty) : null);

            if (next is null)
            {
                break;
            }

            root = next;
        }

        if (root == triage || IsOpen(run, root, seen))
        {
            return root != triage;
        }

        var urgent = FlowBlocker.In(triage.Output) || triage.Output!["critical"]?.GetValue<bool>() == true;
        var built = VisitsOf(root).Where(visit => visit.State == FlowInstanceState.Done).ToList();

        // A workaround is not enough for one that cannot wait: its solution is built after it.
        if (urgent && built.Count > 0 && built.All(visit => ByAWorkaround(run, visit)))
        {
            return true;
        }

        if (course == "join")
        {
            // It goes with a visit that began after it, and after each it led on by had said where it leads, and has a fix of its own, or is triaged again, where there is none.
            return !built.Any(visit => BeganWith(visit) > LedThereIn(run, triage));
        }

        // One that ended without a word on its issue has whatever named it triaged again, and so has one whose fix did not hold for
        // what was met after it, save a workaround, which a person chose for the issue; one decided on is fixed for one that cannot wait; and one only listed, or not proved, settles nothing
        // for one that was proved.
        return root.State != FlowInstanceState.Done
            || (triage.ReportedIn > 0 && built.Any(visit => visit.EndedIn < triage.ReportedIn && !ByAWorkaround(run, visit)))
            || (urgent && Text(root, "course") is not ("fix" or "join"))
            || (_said.TryGetValue(triage.Spelling, out var said) && said.Course is "fix" or "ask" && Text(root, "course") is "list" or "next" or "unproven");

        // A join that came too late for the visit it named has a fix of its own from where its record says so, whatever visit there is of
        // what it named since: the visit that fix waits for is still to come. That is the run's own word, taken here for where it goes on;
        // whether such a fix was made is judged of the visits at the end (AtTheEnd).
        bool IsFixedAlone(FlowInstance join) => VisitsOf(join).Count > 0 || join.Output!["fixedAlone"] is not null;

        List<FlowInstance> VisitsOf(FlowInstance of) => [.. run.Instances.Values.Where(visit => IsAFix(visit) && visit.RaisedBy == of).OrderBy(visit => visit.MadeAt)];

        static bool AtWork(FlowInstance step)
            => step.State is FlowInstanceState.NotStarted or FlowInstanceState.Running or FlowInstanceState.Paused || (step.State == FlowInstanceState.Stopped && step.EndedFor is null)
                || (step.WaitingQuestion is not null && (step.State != FlowInstanceState.Done || !step.IsRecoveryVisit)) || step.Failure is FlowFailure.Owed || (step.Failure is FlowFailure.EndedRun && step.EndedByQuestion is null)
                || step is { State: FlowInstanceState.NotRun, NotRunCause: FlowNotRunCause.RunEnded };
    }

    /// <summary>
    /// Of the issues whose triages answered that they share the cause of one, each too late for its visit, one visit fixes all: a
    /// second is made only for one that led there - by its own answer, and each that one led on by - once the first's diagnosis had
    /// begun, or while the fix they named was at work still, or while the first's waited for another visit to end, or its own did as the first's began - one a step of which reported it, or that fixed an issue its own visit fixes too (<see cref="ItsFixWaitedFor"/>) -, or that stopped a step of a visit, or where a person was asked of the bound of either. Read of what the triages answered and the visits made alone.
    /// </summary>
    public void OneVisitForTheLate(FlowCoordinator run)
    {
        var firsts = run.Instances.Values.Where(visit => IsAFix(visit) && visit.RaisedBy is not null).GroupBy(visit => visit.RaisedBy!).ToDictionary(by => by.Key, by => by.MinBy(visit => visit.MadeAt)!);
        var late = firsts.Where(first => _said.TryGetValue(first.Key.Spelling, out var said) && said is { Course: "join", By: not null }).Select(first => (Join: first.Key, Visit: first.Value, Led: LeadsTo(first.Key))).ToList();

        foreach (var of in late.Where(each => each.Led.Root is not null).GroupBy(each => each.Led.Root!))
        {
            var visits = run.Instances.Values.Where(visit => IsAFix(visit) && visit.RaisedBy == of.Key).ToList();
            var inOrder = of.OrderBy(each => BeganWith(each.Visit)).ToList();

            foreach (var (first, next) in inOrder.Zip(inOrder.Skip(1)))
            {
                var began = BeganWith(first.Visit);
                Hold(
                    began == long.MaxValue || next.Led.In > began
                        || (next.Join is { Issue.Blocks: true, RaisedBy: { } stopped } && VisitAround(run, stopped) is not null)
                        || visits.Any(visit => BeganWith(visit) < began && (visit.EndedIn == 0 || visit.EndedIn > began))
                        || run.Instances.Values.Any(visit => IsAFix(visit) && !visits.Contains(visit) && visit.EndedIn > next.Led.In && visit.EndedIn < began && ItsFixWaitedFor(run, first.Join, visit))
                        || run.Instances.Values.Any(visit => IsAFix(visit) && !visits.Contains(visit) && BeganWith(visit) < began && visit.EndedIn > began && visit.EndedIn < BeganWith(next.Visit) && ItsFixWaitedFor(run, next.Join, visit))
                        || run.Questions.Any(asked => asked.Instance == first.Join.Id || asked.Instance == next.Join.Id),
                    $"{next.Visit.Spelling} was made for {next.Join.Spelling}, though {first.Visit.Spelling}, for {first.Join.Spelling}, which came too late for the fix of {of.Key.Spelling} as it did, had not begun");
            }
        }

        // The triage that sent the issue the join shares the cause of to fix, null where that one was not sent to fix, and where the last of the answers that lead there ended.
        (FlowInstance? Root, long In) LeadsTo(FlowInstance join)
        {
            var passed = new HashSet<FlowInstance>();
            var (at, led) = (join, 0L);

            while (passed.Add(at) && _said.TryGetValue(at.Spelling, out var said) && said is { Course: "join", By: { } by } && run.Instances.GetValueOrDefault(by) is { } next)
            {
                (at, led) = (next, Math.Max(led, at.EndedIn));
            }

            return (Text(at, "course") == "fix" ? at : null, led);
        }
    }

    /// <summary>
    /// Whether the fix of <paramref name="join"/>, one of its own, waits for <paramref name="visit"/> while that works: a step of that visit reported the issue, or it fixes one that the
    /// fix would too - the issue itself, or one whose triage said that it shares its cause or is it.
    /// </summary>
    private bool ItsFixWaitedFor(FlowCoordinator run, FlowInstance join, FlowInstance visit)
    {
        if (join.RaisedBy is { } reporter && VisitAround(run, reporter) == visit)
        {
            return true;
        }

        var mended = TriagesOf(run).Where(triage => triage == join || GoesWith(run, triage, join) || Answered(triage))
            .Where(triage => _said.ContainsKey(triage.Spelling))
            .SelectMany(triage => OneIssue(_said[triage.Spelling].Title, _now))
            .ToHashSet(StringComparer.Ordinal);

        return _said.TryGetValue(visit.RaisedBy!.Spelling, out var fixes) && mended.Contains(fixes.Title);

        // Whether its own answer, or one it led on by, named the join.
        bool Answered(FlowInstance triage)
        {
            var passed = new HashSet<string>(StringComparer.Ordinal);

            for (var at = triage.Spelling; passed.Add(at) && _said.TryGetValue(at, out var said) && said.By is { } by; at = by)
            {
                if (by == join.Spelling)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    /// What a person reads as left for them of the issues: each whose fix, or whose triage, was given up, once, and none that a
    /// visit has fixed since it was met last, for whichever triage of it, or of one it shares its cause with.
    /// </summary>
    /// <param name="run">The run, done.</param>
    /// <param name="said">The lines.</param>
    public void LeftForAPerson(FlowCoordinator run, IReadOnlyList<string> said)
    {
        var left = new List<string>();
        var told = new HashSet<string>(StringComparer.Ordinal);

        foreach (var triage in TriagesOf(run).Where(triage => triage.State == FlowInstanceState.Skipped).OrderByDescending(triage => triage.ReportedIn).ThenByDescending(triage => triage.MadeAt))
        {
            var one = OneIssue(triage.Issue!.Title, _now);

            if (one.Overlaps(told))
            {
                continue;
            }

            told.UnionWith(one);

            // By what it met: a join of the issue whose own fix was done before this one met it again says no more of its cause.
            if (!FixesOf(run, one, triage).Any(visit => visit.State == FlowInstanceState.Done && visit.EndedIn > triage.ReportedIn))
            {
                left.Add(string.Join(", ", one.Order(StringComparer.Ordinal)));
            }
        }

        var read = said.Select(line => string.Join(", ", OneIssue(run.Instances[line.Split("Its triage is '")[1].TrimEnd('\'')].Issue!.Title, _now).Order(StringComparer.Ordinal)));
        Hold(left.Order(StringComparer.Ordinal).SequenceEqual(read.Order(StringComparer.Ordinal)), $"a person is told that [{string.Join("; ", said)}], and what is there still of what was given up is [{string.Join("; ", left)}]");
    }

    /// <summary>
    /// What a person reads that a workaround or a plan chosen of an older issue leaves them: each that was chosen and stands, unless a
    /// visit that builds a solution of the issue was done since it was met.
    /// </summary>
    /// <param name="run">The run, done.</param>
    /// <param name="said">Every line of what is left for a person.</param>
    public void LeftByAChoice(FlowCoordinator run, IReadOnlyList<string> said)
    {
        foreach (var asked in run.Questions.Where(asked => asked.Kind == FlowQuestions.OlderIssue))
        {
            var chosen = asked.Given.LastOrDefault(given => given.ReplacedAt is null)?.Answer;
            var triage = run.Instances.Values.Single(step => step.Id == asked.Instance);
            var stands = (chosen == "workaround" || (chosen == "plan" && asked.Plan is not null))
                && !FixesOf(run, OneIssue(triage.Issue!.Title, _now), triage).Any(visit => visit.State == FlowInstanceState.Done && visit.EndedIn > triage.ReportedIn);
            var told = said.Where(line => line.StartsWith($"a workaround was chosen for question {asked.Id} ", StringComparison.Ordinal) || line.StartsWith($"the fix plan question {asked.Id} ", StringComparison.Ordinal)).ToList();
            Hold(told.Count == (stands ? 1 : 0), $"'{chosen}' was chosen of {triage.Spelling}, which leaves the issue to a person is {stands}, and they are told [{string.Join("; ", told)}]");
        }
    }

    /// <summary>Whether the same report of <paramref name="triage"/>'s issue was triaged again since.</summary>
    private static bool TriagedAgain(FlowCoordinator run, FlowInstance triage) => AgainOf(run, triage) is not null;

    /// <summary>The first triage of the same report made after <paramref name="triage"/>; null where there is none.</summary>
    private static FlowInstance? AgainOf(FlowCoordinator run, FlowInstance triage)
        => TriagesOf(run).FirstOrDefault(other => other.MadeAt > triage.MadeAt && other.RaisedBy == triage.RaisedBy && other.ReportedIn == triage.ReportedIn && other.Issue!.Title == triage.Issue!.Title);

    /// <summary>When the first visit that builds the solution of <paramref name="source"/>'s issue was made, <paramref name="visit"/> among them: until then nothing was built, and what a person decided stands before it.</summary>
    private int BeganAt(FlowCoordinator run, FlowInstance source, FlowInstance visit)
        => run.Instances.Values.Where(step => IsAFix(step) && ReferenceEquals(step.RaisedBy, source) && !ByAWorkaround(run, step)).Select(step => _fixedAt.GetValueOrDefault(step.Spelling, _now)).DefaultIfEmpty(_fixedAt.GetValueOrDefault(visit.Spelling, _now)).Min();

    /// <summary>How the run ended, in words: what another engine that takes it up at every pause ends as too.</summary>
    public static string Outcome(FlowCoordinator run) => string.Join('\n', Standing(run).Split('\n').Where(line => !line.Contains($" {FlowInstanceState.NotRun}", StringComparison.Ordinal)));

    /// <summary>How each triage, fix and question of the run stands.</summary>
    public static string Standing(FlowCoordinator run)
        => string.Join('\n', [
            .. run.Instances.Values.Where(step => step.Step.Name != "mend").OrderBy(step => step.Spelling, StringComparer.Ordinal).Select(step =>
                $"{step.Spelling} {step.State}{(step.RaisedBy is { } by ? $" for {by.Spelling}" : string.Empty)}{(step.Step.Name == "triage" ? $" '{step.Issue?.Title}': {Text(step, "course")} {Text(step, "chosen")}{Text(step, "duplicates")}{Text(step, "joins")}{(Text(step, "fixedFor") is { } fixedFor ? $" fixed for {fixedFor}" : string.Empty)}" : string.Empty)}{(step.Error is { } error ? $" ({error})" : string.Empty)}"),
            .. run.Questions.Select(asked => $"{asked.Kind} of {asked.AskedBy(run)}: {asked.State} {string.Join(", ", asked.Given.Select(given => given.Answer))}").Order(StringComparer.Ordinal),
        ]);

    /// <summary>Whether a person is asked only of what nobody decided: no triage of the issue stood on a person's decision as this was asked.</summary>
    private void NotDecidedBefore(FlowCoordinator run, FlowQuestion asked)
    {
        var of = run.Instances.Values.Single(step => step.Id == asked.Instance).Spelling;
        var one = OneIssue(_said[of].Title, _now);
        var decided = _stood.Where(kept => kept.Key != of && _said.TryGetValue(kept.Key, out var said) && one.Contains(said.Title)).FirstOrDefault(kept => kept.Value[^1].How.Decided);
        Hold(decided.Key is null, $"a person is asked by {asked.Id} of what {of} found, which they decided on for {decided.Key}");
    }

    /// <summary>The titles that are one issue with <paramref name="title"/> by what the triages that had answered at <paramref name="at"/> said, whatever became of any since.</summary>
    private HashSet<string> OneIssue(string title, int at)
    {
        var one = new HashSet<string>(StringComparer.Ordinal) { title };

        for (var grown = true; grown;)
        {
            grown = false;

            foreach (var (who, said) in _said)
            {
                if (said is { Course: not "join", Named: { } named }
                    && How(who, at) is { State: FlowInstanceState.Done or FlowInstanceState.Paused or FlowInstanceState.Skipped, Refused: false }
                    && (one.Contains(said.Title) != one.Contains(named)))
                {
                    _ = one.Add(said.Title);
                    _ = one.Add(named);
                    grown = true;
                }
            }
        }

        return one;
    }

    private Stood? How(string who, int at) => _stood.TryGetValue(who, out var kept) ? kept.LastOrDefault(stood => stood.At <= at).How : null;

    /// <summary>The visits of the recovery that build a solution of the issue <paramref name="one"/> names: for its own triages, for those a triage of it joined, as <paramref name="met"/> met it (<see cref="Joined"/>), and, where it came too late for the visit
    /// of the one it joined, for another that did too, begun once it led there and told of it (<see cref="GoesWith"/>): one visit is for all of those.</summary>
    private IEnumerable<FlowInstance> FixesOf(FlowCoordinator run, HashSet<string> one, FlowInstance? met = null, bool workarounds = false)
    {
        var joined = Joined(run, one, met).Select(triage => triage.Spelling).ToHashSet(StringComparer.Ordinal);

        var late = TriagesOf(run)
            .Where(triage => (met is null || triage == met) && _said.TryGetValue(triage.Spelling, out var its) && its.Course == "join" && one.Contains(its.Title) && triage.State == FlowInstanceState.Done && !TriagedAgain(run, triage))
            .Select(triage => (Join: triage, Root: RootOfTheJoins(run, triage), In: LedThereIn(run, triage)))
            .ToList();

        return run.Instances.Values.Where(IsAFix).Where(visit => (workarounds || !ByAWorkaround(run, visit))
            && ((_said.TryGetValue(visit.RaisedBy!.Spelling, out var said) && one.Contains(said.Title)) || joined.Contains(visit.RaisedBy!.Spelling)
                || (said?.Course == "join" && RootOfTheJoins(run, visit.RaisedBy!) is var root && late.Exists(join => join.Root == root && join.In < BeganWith(visit) && GoesWith(run, join.Join, visit.RaisedBy!)))));
    }

    /// <summary>The triages the issue <paramref name="one"/> names shares its cause with: each where the joins of a triage of it end, and all of the issue of that one; none for a join triaged again on its own since, nor while the one it joined is triaged still, or asked of a person;
    /// and, for <paramref name="met"/>, one that met the issue again after the fix a join went with, or was given itself, was done, none by that join: what it said of the cause was tried, and the one that met it since says itself what it is. A workaround tries nothing of the cause.</summary>
    private IEnumerable<FlowInstance> Joined(FlowCoordinator run, HashSet<string> one, FlowInstance? met = null)
    {
        var givenUp = TriagesOf(run).Where(triage => TriagedAgain(run, triage)).Select(triage => triage.Spelling).ToHashSet(StringComparer.Ordinal);
        var causes = _said.Where(said => said.Value is { Course: "join" } && one.Contains(said.Value.Title) && !givenUp.Contains(said.Key) && How(said.Key, _now) is { State: FlowInstanceState.Done })
            .Select(said => (Join: said.Key, Root: EndOfJoins(said.Value.By!)))
            .Where(joined => met is null || !run.Instances.Values.Any(visit => IsAFix(visit) && !ByAWorkaround(run, visit) && visit.State == FlowInstanceState.Done && visit.EndedIn < met.ReportedIn
                && (visit.RaisedBy!.Spelling == joined.Join || (visit.RaisedBy.Spelling == joined.Root && visit.EndedIn > run.Instances[joined.Join].EndedIn))))
            .Select(joined => joined.Root)
            .Where(root => How(root, _now) is { } how && (how.State == FlowInstanceState.Done || how.Undecided) && _said.ContainsKey(root))
            .SelectMany(root => OneIssue(_said[root].Title, _now))
            .ToHashSet(StringComparer.Ordinal);

        return TriagesOf(run).Where(triage => _said.TryGetValue(triage.Spelling, out var said) && causes.Contains(said.Title));

        // What a join joined may have joined another, whose cause it is then, though that one was triaged again on its own since -
        // unless that one was given a fix of its own, which is then what the first goes with; what stands between the two is an
        // issue of its own.
        string EndOfJoins(string at)
        {
            while (_said.TryGetValue(at, out var said) && said is { Course: "join", By: { } next } && !run.Instances.Values.Any(visit => IsAFix(visit) && visit.RaisedBy!.Spelling == at))
            {
                at = next;
            }

            return at;
        }
    }

    /// <summary>
    /// Whether the record of the work item the step that reported the issue of <paramref name="triage"/> stood in says that an update
    /// of the plan took that item back (<see cref="FlowInstance.EndedFor"/>): its work is done again, or not, in the item that came in
    /// its place; or a group it stood in failed and was gone on past, for nothing more of such a group runs. Asked of those records alone: that no later visit of the step is found says nothing of it, for that is what is looked for.
    /// </summary>
    private static bool TakenBack(FlowCoordinator run, FlowInstance triage)
        => triage.RaisedBy is { } reporter && run.Instances.Values.Any(item => (item.EndedFor is not null || item is { Step.IsGroup: true, State: FlowInstanceState.Failed }) && (item == reporter || reporter.Spelling.StartsWith($"{item.Spelling}.", StringComparison.Ordinal)));

    /// <summary>
    /// Each ending that stands had each handler that answers it raised, by the steps the definition declares beside it and the visits
    /// the run made: one the step's own record says nothing of is asked of too, for that is how one is lost. Not asked: a handler the
    /// record says was passed by, or left; a step the run went back past; and one of a work item an update took back.
    /// </summary>
    private void EachHandlerWasRaised(FlowCoordinator run, WorkflowDefinition definition)
    {
        var raised = run.Instances.Values.Where(step => step.RaisedBy is not null).Select(step => (step.RaisedBy!.Id, step.Step.Name)).ToHashSet();
        var takenBack = run.Instances.Values.Where(item => item.EndedFor is not null).Select(item => item.Spelling).ToHashSet(StringComparer.Ordinal);

        foreach (var step in run.Instances.Values.Where(step => step is { State: FlowInstanceState.Done or FlowInstanceState.Failed, LeftBy: null, DeclaredScope: not null }))
        {
            foreach (var handler in (step.DeclaredScope!.Group?.Steps ?? definition.Steps).Where(declared => declared.On is { } on && on.Step == step.Step.Name && (on.Outcome == "end" || on.Outcome == (step.State == FlowInstanceState.Done ? "success" : "failure"))))
            {
                var said = step.Handlers.FirstOrDefault(kept => kept.Handler == handler.Name)?.State;
                Hold(
                    said is "passed" or "left" || raised.Contains((step.Id, handler.Name)) || Around(step).Any(takenBack.Contains),
                    $"{step.Spelling} ended {step.State}, and {handler.Name}, which answers that, was never raised by it: its record says {said ?? "nothing"} of it");
            }
        }

        static IEnumerable<string> Around(FlowInstance step)
            => step.Spelling.Select((letter, at) => (letter, at)).Where(dot => dot.letter == '.').Select(dot => step.Spelling[..dot.at]).Append(step.Spelling);
    }

    /// <summary>
    /// Whether every issue that stopped <paramref name="step"/> is settled now with nothing built of it since the step met it, by what
    /// the triages say: each triaged, and none that may yet be fixed or for whose fix the step is still to run again.
    /// </summary>
    private bool IsSettled(FlowCoordinator run, FlowCoordinator.ScheduleView view, FlowInstance step)
        => step.IssuesOwed.Count == 0
            && !view.Redirects.Any(redirect => redirect.SentBack == step)
            && TriagesOf(run).Where(triage => triage.RaisedBy == step && triage.Issue!.Blocks).ToList() is { Count: > 0 } stopped
            && stopped.All(triage => WasDecided(triage) || (!IsOpen(run, triage, []) && _said.TryGetValue(triage.Spelling, out var said)
                && !FixesOf(run, OneIssue(said.Title, _now), triage).Any(visit => visit.State == FlowInstanceState.Done && visit.EndedIn > triage.ReportedIn)));

    /// <summary>The step <paramref name="visit"/> is a visit of, where it stands: its spelling, whichever visit it is.</summary>
    private static string Named(FlowInstance visit) => visit.Spelling.LastIndexOf('+') is > 0 and var at && at > visit.Spelling.LastIndexOf('.') ? visit.Spelling[..at] : visit.Spelling;

    /// <summary>Whether <paramref name="visit"/> was made for the workaround a person chose, as its triage's record says.</summary>
    private static bool ByAWorkaround(FlowCoordinator run, FlowInstance visit)
        => Text(visit.RaisedBy!, "chosen") == "workaround"
            || (Text(visit.RaisedBy!, "workaroundVisit") is { } last && run.Instances.Values.FirstOrDefault(step => step.Id == last) is { } built && visit.MadeAt <= built.MadeAt);

    /// <summary>Where in the run's own order it was known where the join <paramref name="triage"/> leads: as the last ended of it and of those its answer leads on by.</summary>
    private long LedThereIn(FlowCoordinator run, FlowInstance triage)
    {
        var passed = new HashSet<string>(StringComparer.Ordinal);
        var known = triage.EndedIn;

        for (var at = triage.Spelling; passed.Add(at) && _said.TryGetValue(at, out var said) && said is { Course: "join" or "duplicate", By: { } next } && run.Instances.TryGetValue(next, out var named); at = next)
        {
            known = Math.Max(known, named.EndedIn);
        }

        return known;
    }

    /// <summary>
    /// Whether the records say that <paramref name="triage"/>'s issue goes with the fix of <paramref name="other"/>: what a visit of that one is told it mends besides (<c>source.joined</c>) is read
    /// of them, so one they do not lead there was begun with nothing said of the issue, however well its time fits.
    /// </summary>
    private static bool GoesWith(FlowCoordinator run, FlowInstance triage, FlowInstance other)
    {
        var passed = new HashSet<FlowInstance>();

        for (var at = triage; at is not null && passed.Add(at);)
        {
            if (at == other)
            {
                return true;
            }

            at = (Text(at, "joins") ?? Text(at, "duplicates")) is { } next ? run.Instances.GetValueOrDefault(next) : null;
        }

        return false;
    }

    /// <summary>Where the join <paramref name="triage"/> leads by the answers alone: the last triage of them that joined no other.</summary>
    private string RootOfTheJoins(FlowCoordinator run, FlowInstance triage)
    {
        var passed = new HashSet<string>(StringComparer.Ordinal);
        var at = triage.Spelling;

        while (passed.Add(at) && _said.TryGetValue(at, out var said) && said is { Course: "join", By: { } next } && run.Instances.ContainsKey(next))
        {
            at = next;
        }

        return at;
    }

    /// <summary>Where the first step of <paramref name="visit"/> began, in the run's own order; past everything while none did.</summary>
    private static long BeganWith(FlowInstance visit)
        => new[] { visit.OwnScope, visit.ScopeOf }.OfType<Scope>().Concat(visit.Children).SelectMany(inside => inside.Members.Values).Select(step => step.FirstAttemptBegan).Where(began => began > 0).DefaultIfEmpty(long.MaxValue).Min();

    private static bool IsAFix(FlowInstance step) => step.RaisedBy is { Step.Name: "triage" } && step.Step.IsGroup;

    private static IEnumerable<FlowInstance> TriagesOf(FlowCoordinator run) => run.Instances.Values.Where(step => step.Step.Name == "triage" && step.Issue is not null).OrderBy(step => step.MadeAt);

    private static string? Text(FlowInstance step, string member) => step.Output?[member] is JsonValue value && value.TryGetValue<string>(out var text) && text.Length > 0 ? text : null;

    private void Hold(bool holds, string otherwise) => Assert.True(holds, $"{otherwise} (seed {seed.ToString(CultureInfo.InvariantCulture)}, look {_now.ToString(CultureInfo.InvariantCulture)})");
}
