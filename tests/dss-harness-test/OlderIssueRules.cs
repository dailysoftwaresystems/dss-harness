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

    /// <summary>How often the run was looked at.</summary>
    private int _now;

    /// <summary>What a triage answered, and the triage it named, with the title of its issue, for that one may be answering still.</summary>
    private sealed record Said(string Title, bool Stops, string Course, string? By, string? Named, bool Urgent);

    /// <summary>How a triage stands: its state, and what its record says became of its issue.</summary>
    private sealed record Stood(FlowInstanceState State, string? Course, bool Workaround)
    {
        /// <summary>Whether a person's decision stands on it that has nothing fixed by its solution.</summary>
        public bool Decided => State == FlowInstanceState.Done && (Course is "ignore" or "plan" || Workaround);

        /// <summary>Whether it ended without saying what becomes of its issue, or its fix was given up.</summary>
        public bool Undecided => State is FlowInstanceState.Failed or FlowInstanceState.Skipped or FlowInstanceState.NotRun or FlowInstanceState.Stopped;
    }

    /// <summary>Keeps what the kit answers for the triage <paramref name="who"/>, which names <paramref name="by"/>, of the issue titled <paramref name="named"/>, where it names one.</summary>
    public void Answers(string who, FlowPreExistingReport issue, string course, string? by, string? named, bool urgent) => _said[who] = new(issue.Title, issue.Blocks, course, by, named, urgent);

    /// <summary>Looks at the run: how each triage stands, and what is asked.</summary>
    /// <param name="run">The run.</param>
    /// <param name="stopping">Whether a stop was asked of its session, which settles nothing more: what a question is withdrawn for is seen to by the session that takes the run up.</param>
    public void See(FlowCoordinator run, bool stopping)
    {
        _now++;

        foreach (var triage in TriagesOf(run))
        {
            var how = new Stood(triage.State, Text(triage, "course"), Text(triage, "course") == "fix" && Text(triage, "chosen") == "workaround");
            var held = _stood.TryGetValue(triage.Spelling, out var kept) ? kept : _stood[triage.Spelling] = [];

            if (held.Count == 0 || held[^1].How != how)
            {
                held.Add((_now, how));
            }
        }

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
    public void AtTheEnd(FlowCoordinator run)
    {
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
            var answeredAt = _stood[triage.Spelling].First(stood => stood.How.State != FlowInstanceState.Running && stood.How.State != FlowInstanceState.NotStarted).At;
            var before = OneIssue(said.Title, answeredAt);
            var toldToGoOn = !said.Urgent && here.Any(other => other != triage && before.Contains(_said[other.Spelling].Title) && How(other.Spelling, answeredAt) is { Decided: true });

            if (!again && !toldToGoOn && triage.State == FlowInstanceState.Done && said is { Stops: true, Course: not ("unproven" or "next") } && (said.Urgent || said.Course == "fix") && triage.RaisedBy is { } reporter && fixes.Count > 0)
            {
                Hold(
                    run.Instances.Values.Any(step => step.Step.Name == reporter.Step.Name && step.MadeAt > reporter.MadeAt) || reporter.AttemptBegan > fixes.Max(visit => visit.EndedIn),
                    $"{reporter.Spelling}, stopped by the issue of {triage.Spelling}, did not run again though {fixes[0].Spelling} fixed it");
            }
        }

        foreach (var by in run.Instances.Values.Where(step => IsAFix(step) && step.State == FlowInstanceState.Done).GroupBy(visit => visit.RaisedBy!))
        {
            var workarounds = by.Count(visit => ByAWorkaround(run, visit));
            Hold(workarounds <= 1 && by.Count() - workarounds <= 1, $"the issue of {by.Key.Spelling} was fixed more than once: {string.Join(", ", by.Select(visit => visit.Spelling))}");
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

        Hold(run.OpenQuestions.Count == 0, "the run is done with a question open");
    }

    /// <summary>Whether the same report of <paramref name="triage"/>'s issue was triaged again since.</summary>
    private static bool TriagedAgain(FlowCoordinator run, FlowInstance triage)
        => TriagesOf(run).Any(other => other.MadeAt > triage.MadeAt && other.RaisedBy == triage.RaisedBy && other.ReportedIn == triage.ReportedIn && other.Issue!.Title == triage.Issue!.Title);

    /// <summary>When the first visit that builds the solution of <paramref name="source"/>'s issue was made, <paramref name="visit"/> among them: until then nothing was built, and what a person decided stands before it.</summary>
    private int BeganAt(FlowCoordinator run, FlowInstance source, FlowInstance visit)
        => run.Instances.Values.Where(step => IsAFix(step) && ReferenceEquals(step.RaisedBy, source) && !ByAWorkaround(run, step)).Select(step => _fixedAt.GetValueOrDefault(step.Spelling, _now)).DefaultIfEmpty(_fixedAt.GetValueOrDefault(visit.Spelling, _now)).Min();

    /// <summary>How the run ended, in words: what another engine that takes it up at every pause ends as too.</summary>
    public static string Outcome(FlowCoordinator run) => Standing(run);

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
                    && How(who, at) is { State: FlowInstanceState.Done or FlowInstanceState.Paused or FlowInstanceState.Skipped }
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

    /// <summary>The visits of the recovery that build a solution of the issue <paramref name="one"/> names: for its own triages, and for those a triage of it joined, as <paramref name="met"/> met it (<see cref="Joined"/>).</summary>
    private IEnumerable<FlowInstance> FixesOf(FlowCoordinator run, HashSet<string> one, FlowInstance? met = null)
    {
        var joined = Joined(run, one, met).Select(triage => triage.Spelling).ToHashSet(StringComparer.Ordinal);

        return run.Instances.Values.Where(IsAFix).Where(visit => !ByAWorkaround(run, visit)
            && ((_said.TryGetValue(visit.RaisedBy!.Spelling, out var said) && one.Contains(said.Title)) || joined.Contains(visit.RaisedBy!.Spelling)));
    }

    /// <summary>The triages the issue <paramref name="one"/> names shares its cause with: each where the joins of a triage of it end, and all of the issue of that one; none for a join triaged again on its own since, nor while the one it joined is triaged still, or asked of a person;
    /// and, for <paramref name="met"/>, one that met the issue again after the fix a join went with, or was given itself, was done, none by that join: what it said of the cause was tried, and the one that met it since says itself what it is.</summary>
    private IEnumerable<FlowInstance> Joined(FlowCoordinator run, HashSet<string> one, FlowInstance? met = null)
    {
        var givenUp = TriagesOf(run).Where(triage => TriagedAgain(run, triage)).Select(triage => triage.Spelling).ToHashSet(StringComparer.Ordinal);
        var causes = _said.Where(said => said.Value is { Course: "join" } && one.Contains(said.Value.Title) && !givenUp.Contains(said.Key) && How(said.Key, _now) is { State: FlowInstanceState.Done })
            .Select(said => (Join: said.Key, Root: EndOfJoins(said.Value.By!)))
            .Where(joined => met is null || !run.Instances.Values.Any(visit => IsAFix(visit) && visit.State == FlowInstanceState.Done && visit.EndedIn < met.ReportedIn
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

    /// <summary>Whether <paramref name="visit"/> was made for the workaround a person chose, as its triage's record says.</summary>
    private static bool ByAWorkaround(FlowCoordinator run, FlowInstance visit)
        => Text(visit.RaisedBy!, "chosen") == "workaround"
            || (Text(visit.RaisedBy!, "workaroundVisit") is { } last && run.Instances.Values.FirstOrDefault(step => step.Id == last) is { } built && visit.MadeAt <= built.MadeAt);

    private static bool IsAFix(FlowInstance step) => step.RaisedBy is { Step.Name: "triage" } && step.Step.IsGroup;

    private static IEnumerable<FlowInstance> TriagesOf(FlowCoordinator run) => run.Instances.Values.Where(step => step.Step.Name == "triage" && step.Issue is not null).OrderBy(step => step.MadeAt);

    private static string? Text(FlowInstance step, string member) => step.Output?[member] is JsonValue value && value.TryGetValue<string>(out var text) && text.Length > 0 ? text : null;

    private void Hold(bool holds, string otherwise) => Assert.True(holds, $"{otherwise} (seed {seed.ToString(CultureInfo.InvariantCulture)}, look {_now.ToString(CultureInfo.InvariantCulture)})");
}
