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
/// <item>One triage's issue is fixed once, and by a workaround once.</item>
/// <item>A step its issue stopped, as its triage found too, runs again once that is fixed.</item>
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

    /// <summary>How often the run was looked at.</summary>
    private int _now;

    /// <summary>What a triage answered.</summary>
    private sealed record Said(string Title, bool Stops, string Course, string? Names, bool Urgent);

    /// <summary>How a triage stands: its state, and what its record says became of its issue.</summary>
    private sealed record Stood(FlowInstanceState State, string? Course, bool Workaround)
    {
        /// <summary>Whether a person's decision stands on it that has nothing fixed by its solution.</summary>
        public bool Decided => State == FlowInstanceState.Done && (Course is "ignore" or "plan" || Workaround);

        /// <summary>Whether it ended without saying what becomes of its issue, or its fix was given up.</summary>
        public bool Undecided => State is FlowInstanceState.Failed or FlowInstanceState.Skipped or FlowInstanceState.NotRun or FlowInstanceState.Stopped;
    }

    /// <summary>Keeps what the kit answers for the triage <paramref name="who"/>.</summary>
    public void Answers(string who, FlowPreExistingReport issue, string course, string? names, bool urgent) => _said[who] = new(issue.Title, issue.Blocks, course, names, urgent);

    /// <summary>Looks at the run: how each triage stands, and what is asked.</summary>
    public void See(FlowCoordinator run)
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
    }

    /// <summary>What holds while the run waits for a person alone.</summary>
    public void AtAPause(FlowCoordinator run)
    {
        var open = run.OpenQuestions.Where(asked => asked.Kind == FlowQuestions.OlderIssue).Select(asked => (asked.Id, Of: run.Instances.Values.Single(step => step.Id == asked.Instance))).ToList();

        foreach (var (id, of) in open)
        {
            var one = OneIssue(_said[of.Spelling].Title, _now);
            Hold(open.Count(other => one.Contains(_said[other.Of.Spelling].Title)) == 1, $"a person is asked of one issue twice at once: {id}, of {of.Spelling}, beside another");

            var fix = FixesOf(run, one).FirstOrDefault(visit => visit.State == FlowInstanceState.Running || (visit.State == FlowInstanceState.Done && visit.EndedIn > of.ReportedIn));
            Hold(fix is null, $"a person is asked by {id} of what {of.Spelling} found, which {fix?.Spelling}, for {fix?.RaisedBy?.Spelling}, fixes or fixed");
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
            var again = triages.Any(other => other.MadeAt > triage.MadeAt && other.RaisedBy == triage.RaisedBy && other.ReportedIn == triage.ReportedIn && other.Issue!.Title == triage.Issue!.Title);
            var givenUp = here.Concat(Joined(run, one)).Any(other => _stood[other.Spelling][^1].How.State == FlowInstanceState.Skipped);

            if (!again && said.Urgent && said.Course is not ("unproven" or "next"))
            {
                Hold(fixes.Count > 0 || givenUp, $"the issue of {triage.Spelling}, which stops a step or is critical, was neither fixed nor given up by a person");
            }

            if (!again && said.Course is "fix" or "ask")
            {
                Hold(
                    fixes.Count > 0 || givenUp || here.Any(other => _stood[other.Spelling].Any(stood => stood.How.Decided || (stood.How.State == FlowInstanceState.Paused && stood.How.Course == "ask"))),
                    $"{triage.Spelling} answered {said.Course}, and its issue was neither fixed, asked of a person, nor decided");
            }

            // A step whose own triage found nothing in its way, or put it off, was told to go on: what others have fixed since is not what it waits for.
            // Nor does one whose own fix a person gave up.
            if (!again && triage.State == FlowInstanceState.Done && said is { Stops: true, Course: not ("unproven" or "next") } && (said.Urgent || said.Course == "fix") && triage.RaisedBy is { } reporter && fixes.Count > 0)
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

        Hold(run.OpenQuestions.Count == 0, "the run is done with a question open");
    }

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

    /// <summary>The titles that are one issue with <paramref name="title"/> by the repeats that had ended at <paramref name="at"/>, of triages that decided, or may still.</summary>
    private HashSet<string> OneIssue(string title, int at)
    {
        var one = new HashSet<string>(StringComparer.Ordinal) { title };

        for (var grown = true; grown;)
        {
            grown = false;

            foreach (var (who, said) in _said)
            {
                if (said is { Course: "duplicate", Names: { } names }
                    && How(who, at) is { State: FlowInstanceState.Done }
                    && How(names, at) is { Undecided: false }
                    && _said.TryGetValue(names, out var named)
                    && (one.Contains(said.Title) != one.Contains(named.Title)))
                {
                    _ = one.Add(said.Title);
                    _ = one.Add(named.Title);
                    grown = true;
                }
            }
        }

        return one;
    }

    private Stood? How(string who, int at) => _stood.TryGetValue(who, out var kept) ? kept.LastOrDefault(stood => stood.At <= at).How : null;

    /// <summary>The visits of the recovery that build a solution of the issue <paramref name="one"/> names: for its own triages, and for those a triage of it joined.</summary>
    private IEnumerable<FlowInstance> FixesOf(FlowCoordinator run, HashSet<string> one)
    {
        var joined = Joined(run, one).Select(triage => triage.Spelling).ToHashSet(StringComparer.Ordinal);

        return run.Instances.Values.Where(IsAFix).Where(visit => !ByAWorkaround(run, visit)
            && ((_said.TryGetValue(visit.RaisedBy!.Spelling, out var said) && one.Contains(said.Title)) || joined.Contains(visit.RaisedBy!.Spelling)));
    }

    /// <summary>The triages the issue <paramref name="one"/> names shares its cause with: each a triage of it joined, and all of the issue of that one.</summary>
    private IEnumerable<FlowInstance> Joined(FlowCoordinator run, HashSet<string> one)
    {
        var causes = _said.Where(said => said.Value is { Course: "join", Names: not null } && one.Contains(said.Value.Title) && How(said.Key, _now) is { State: FlowInstanceState.Done } && _said.ContainsKey(said.Value.Names))
            .SelectMany(said => OneIssue(_said[said.Value.Names!].Title, _now))
            .ToHashSet(StringComparer.Ordinal);

        return TriagesOf(run).Where(triage => _said.TryGetValue(triage.Spelling, out var said) && causes.Contains(said.Title));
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
