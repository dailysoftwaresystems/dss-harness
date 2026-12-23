using System.Text.Json.Nodes;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// The texts of what a run checked: which steps are checks - by their type, or an
/// independent reason step, never by name - every check that ended with where it ran and its verdict, each leg's for a
/// step that runs legs; what did not check, with why, and the checks not run yet; and each red result not seen green
/// since - none where there is none.
/// </summary>
public sealed class FlowChecksTests
{
    private static readonly DateTimeOffset At = new(2026, 10, 25, 12, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// A check is a step of a type the Checks column marks - a validate-plan among them, which never fails - or a reason
    /// step marked independent, whatever either is named; a fold, a graph's sync and a reason step that goes on are not.
    /// </summary>
    [Fact]
    public void AChecksStep_IsOneOfACheckingTypeOrAnIndependentReasonStep_WhateverItsName()
    {
        Assert.Equal(
            ["build", "test", "run", "check-mutations", "shard-form", "validate-plan", "anchor-balance", "anchor-citations", "class-closure", "ci-read", "ci-wait"],
            WorkflowStepTypes.All.Where(type => type.Checks).Select(type => type.Type));
        Assert.True(FlowChecks.IsCheck(new WorkflowStep { Name = "anything", Type = "run" }));
        Assert.True(FlowChecks.IsCheck(new WorkflowStep { Name = "plan", Type = "validate-plan" }));
        Assert.True(FlowChecks.IsCheck(new WorkflowStep { Name = "look", Type = "reason", Independent = true }));
        Assert.False(FlowChecks.IsCheck(new WorkflowStep { Name = "review", Type = "reason" }));
        Assert.False(FlowChecks.IsCheck(new WorkflowStep { Name = "gate", Type = "fold" }));
        Assert.False(FlowChecks.IsCheck(new WorkflowStep { Name = "graph", Type = "graphify-codebase" }));
        Assert.False(FlowChecks.IsCheck(new WorkflowStep { Name = "group" }));
        Assert.Equal(FlowChecks.Independent, FlowChecks.KindOf(new WorkflowStep { Name = "look", Type = "reason", Independent = true }));

        // A check that holds nothing where it runs is one CI runs, as what ran says of it.
        Assert.Equal(["ci-read", "ci-wait"], WorkflowStepTypes.All.Where(type => type.Checks && type.ClaimsOf.Count == 0).Select(type => type.Type));
        Assert.Equal("test", FlowChecks.KindOf(new WorkflowStep { Name = "gate", Type = "test" }));
    }

    /// <summary>
    /// What ran is every check that ended, in the order they ended, a line each: where it ran - the main tree, an agent's
    /// worktree, CI - and its verdict, each leg's for a step that runs legs, a failure with its code and why, and what
    /// became of it; a check skipped, never reached or not ended yet is not among them.
    /// </summary>
    [Fact]
    public void WhatRan_IsEveryCheckThatEnded_AVerdictALine()
    {
        FlowCheck[] checks =
        [
            Check("gate", "test", FlowInstanceState.Done, Legs(passed: false, ("win", "passed"), ("linux", "failed")), at: 2),
            Check("plan", "validate-plan", FlowInstanceState.Done, Output("""{"ok":true,"problems":[],"items":[]}"""), at: 1),
            Check("review", FlowChecks.Independent, FlowInstanceState.Done, null, at: 3, worksIn: "a1"),
            Check("ci", "ci-wait", FlowInstanceState.Failed, null, at: 4, exit: 1, why: "1 check red", passedOver: true),
            Check("lint", "run", FlowInstanceState.Failed, null, at: 5, exit: 20, handledBy: "fix"),
            Check("skipped", "test", FlowInstanceState.Skipped, null, at: 6, why: "its when read false"),
            Check("later", "build", FlowInstanceState.NotStarted, null, at: null),
        ];

        Assert.Equal(
            string.Join("\n",
                "plan (validate-plan) in the main tree: passed",
                "gate (test) in the main tree: red - win passed, linux failed",
                "review (independent) in a1's worktree: done",
                "ci (ci-wait) on CI: failed (1): 1 check red; passed over",
                "lint (run) in the main tree: failed (20); handled by fix"),
            FlowChecks.Ran(Ids, checks));
        Assert.Equal(FlowChecks.None, FlowChecks.Ran(Ids, []));
    }

    /// <summary>
    /// What did not check is each check skipped or never reached, with why, then the checks not run yet by their steps'
    /// names; a check whose failure was passed over is among it only where the text says so - a commit's - and a check
    /// that ran, or is running, is not.
    /// </summary>
    [Fact]
    public void WhatDidNotCheck_IsEachSkippedOrNeverReached_AndWhatIsStillToCome()
    {
        FlowCheck[] checks =
        [
            Check("gate", "test", FlowInstanceState.Done, Legs(passed: true, ("win", "passed")), at: 1),
            Check("audit", FlowChecks.Independent, FlowInstanceState.Skipped, null, at: 2, why: "its when read false"),
            Check("ci", "ci-wait", FlowInstanceState.NotRun, null, at: 3, why: "the run stopped before it"),
            Check("lint", "run", FlowInstanceState.Failed, null, at: 4, exit: 20, why: "no runner", passedOver: true),
            Check("running", "build", FlowInstanceState.Running, null, at: null),
        ];

        Assert.Equal(
            string.Join("\n",
                "audit (independent) in the main tree: skipped - its when read false",
                "ci (ci-wait) on CI: not run - the run stopped before it",
                "mutations (check-mutations)"),
            FlowChecks.NotRun(Ids, checks, ["mutations (check-mutations)"], passedOver: false));
        Assert.Contains("lint (run) in the main tree: failed and passed over - no runner", FlowChecks.NotRun(Ids, checks, [], passedOver: true), StringComparison.Ordinal);
        Assert.Equal(FlowChecks.None, FlowChecks.NotRun(Ids, [checks[0]], [], passedOver: true));
    }

    /// <summary>
    /// What is red is each red result a check ended with - each red leg with its phase, each red check of CI, an anchor
    /// check's findings and a plan's problems counted, a failure that says no more as its verdict - until a later visit of
    /// the same step of the same work item ends green; another work item's green, or a later red, clears nothing.
    /// </summary>
    [Fact]
    public void WhatIsRed_IsEachRedResult_NotSeenGreenSince()
    {
        FlowCheck[] checks =
        [
            Check("items[0].gate", "test", FlowInstanceState.Failed, Legs(passed: false, ("win", "failed")), at: 1, exit: 1, red: [("win", "failed", "test")]),
            Check("items[1].gate", "test", FlowInstanceState.Done, Legs(passed: true, ("win", "passed")), at: 2),
            Check("ci", "ci-wait", FlowInstanceState.Done, Output("""{"passed":false,"red":[{"name":"build (linux)","conclusion":"failure"}]}"""), at: 3),
            Check("anchors", "anchor-balance", FlowInstanceState.Done, Output("""{"passed":false,"findings":["one","two"]}"""), at: 4),
            Check("plan", "validate-plan", FlowInstanceState.Done, Output("""{"ok":false,"problems":["no item"],"items":[]}"""), at: 5),
            Check("lint", "run", FlowInstanceState.Failed, null, at: 6, exit: 20, why: "no runner"),
            Check("fix#1.check", "build", FlowInstanceState.Failed, null, at: 7, exit: 1),
            Check("fix#2.check", "build", FlowInstanceState.Done, Legs(passed: true, ("win", "passed")), at: 8),
            Check("audit", FlowChecks.Independent, FlowInstanceState.Failed, null, at: 9, exit: 20),
            Check("audit+2", FlowChecks.Independent, FlowInstanceState.Done, null, at: 10),
        ];

        Assert.Equal(
            string.Join("\n",
                "items[0].gate (test) in the main tree: win failed at test",
                "ci (ci-wait) on CI: build (linux) failure",
                "anchors (anchor-balance) in the main tree: 2 finding(s)",
                "plan (validate-plan) in the main tree: 1 problem(s)",
                "lint (run) in the main tree: failed (20): no runner"),
            FlowChecks.Red(Ids, checks));

        // A red seen after the green is red again.
        Assert.Contains("fix#3.check (build)", FlowChecks.Red(Ids, [.. checks, Check("fix#3.check", "build", FlowInstanceState.Failed, null, at: 11, exit: 1)]), StringComparison.Ordinal);
        Assert.Equal(FlowChecks.None, FlowChecks.Red(Ids, [checks[1]]));
        Assert.Equal(
            "lint (run) in the main tree: failed (20): no runner\naudit+3 (independent) in the main tree: failed (20)",
            FlowChecks.Red(Ids, [checks[5], checks[8], checks[9], Check("audit+3", FlowChecks.Independent, FlowInstanceState.Failed, null, at: 11, exit: 20)]));
    }

    /// <summary>
    /// What is red is read in one walk back from the last check that ended, however many ended red and however many visits
    /// one step made: 10, 1,000 and 100,000 steps each red once, and one step's as many red visits, which a last green one
    /// clears. Red where each red check looks for a green through every one that ended after it.
    /// </summary>
    [Fact]
    public void WhatIsRed_IsRead_InWorkLinearInTheChecks()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var ids = new FlowInstanceTree(keyed: true);
                var gate = ids.Member(null, "gate", 1);
                FlowCheck[] steps = [.. Enumerable.Range(1, size).Select(at => Check(ids.Member(null, DeepFlow.Name("s", at), 1), "run", FlowInstanceState.Failed, null, at: at, exit: 1))];
                FlowCheck[] visits = [.. Enumerable.Range(1, size).Select(at => Check(ids.OfVisit(gate, at), "run", at == size ? FlowInstanceState.Done : FlowInstanceState.Failed, null, at: at))];

                return () =>
                {
                    Assert.Equal(size, FlowChecks.Red(ids, steps).Split('\n').Length);
                    Assert.Equal(FlowChecks.None, FlowChecks.Red(ids, visits));
                };
            },
            "what is red of many checks");

    /// <summary>
    /// A red check of a visit of the recovery is cleared only by a later green of the same step checking the same - a
    /// visit for the same failure or issue - never by the green of a visit for another, whose step's id differs from it
    /// only by the visit.
    /// </summary>
    [Fact]
    public void ARedCheckOfARecoveryVisit_IsClearedOnlyByAGreenOfAVisitForTheSameThing()
    {
        FlowCheck[] checks =
        [
            Check("recover.check", "validate-plan", FlowInstanceState.Done, Output("""{"ok":false,"problems":["no cause"],"items":[]}"""), at: 1) with { Work = "first" },
            Check("recover+2.check", "validate-plan", FlowInstanceState.Done, Output("""{"ok":true,"problems":[],"items":[]}"""), at: 2) with { Work = "second" },
        ];

        Assert.Equal("recover.check (validate-plan) in the main tree: 1 problem(s)", FlowChecks.Red(Ids, checks));
        Assert.Equal(
            FlowChecks.None,
            FlowChecks.Red(Ids, [.. checks, Check("recover+3.check", "validate-plan", FlowInstanceState.Done, Output("""{"ok":true,"problems":[],"items":[]}"""), at: 3) with { Work = "first" }]));
    }

    /// <summary>The help and the architecture say a red result stands until a visit checking the same ends green: within the recovery, one for the same failure or issue.</summary>
    [Fact]
    public void TheHelpAndTheArchitecture_SayARedStandsUntilAVisitCheckingTheSameEndsGreen()
    {
        Assert.Contains(
            "{run.red}, each red result not seen green since by a later visit of the same step checking the same - in the recovery, a visit for the same failure or issue - a red leg,",
            Prose.Words(DssHarness.Core.Help.HelpTopics.Render("workflows")),
            StringComparison.Ordinal);
        Assert.Contains(
            $"A red result stands until a later visit or iteration of the same step of the same work item ends green checking the same (`{nameof(FlowCheck)}.{nameof(FlowCheck.Work)}`): within the recovery, a visit for the same failure or issue, so another issue's green never hides it from the visit that is to put it right.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A red leg whose build its own tool failed says what its line said of the units - how many, and how far its tool
    /// got - after its phase; its entry in the step's red names each, and a leg whose entry carries none says nothing more.
    /// </summary>
    [Fact]
    public void ARedLegWhoseBuildFailedUnits_SaysWhatItsLineSaidOfThem()
    {
        var output = Legs(passed: false, ("win", "failed"), ("linux", "failed"));

        output["red"] = new JsonArray(
            new JsonObject
            {
                ["leg"] = "win",
                ["verdict"] = "failed",
                ["phase"] = "build",
                ["failedUnits"] = new JsonObject { ["tool"] = "ninja", ["count"] = 2, ["said"] = "2 unit(s) failed to build; ninja went on past them" },
            },
            new JsonObject { ["leg"] = "linux", ["verdict"] = "failed", ["phase"] = "test", ["failedUnits"] = null });

        Assert.Equal(
            string.Join("\n",
                "gate (build) in the main tree: win failed at build - 2 unit(s) failed to build; ninja went on past them",
                "gate (build) in the main tree: linux failed at test"),
            FlowChecks.Red(Ids, [Check("gate", "build", FlowInstanceState.Done, output, at: 1)]));
    }

    /// <summary>
    /// A red leg whose phase was digested says its first error on the line - what printed it, its code, its place and its
    /// message's first line - so a reader starts there and not at the tail, whatever its entry hands a model: the digest's
    /// root, or the whole short log alone with no digest. A leg nothing was digested of, or whose digest holds no error,
    /// says nothing more. Red where the line is read from what the entry hands (FlowChecks.RedLines).
    /// </summary>
    [Fact]
    public void ARedLegDigested_SaysItsFirstErrorOnTheLine_WhateverItsEntryHands()
    {
        const string Line = "src/Program.cs(12,35): error CS0103: no x";
        var error = ResultDigest.Of([new Diagnostic("msbuild", "error", "CS0103", "no x", "src/Program.cs", 12, 35)], [], []);
        var warning = ResultDigest.Of([new Diagnostic("msbuild", "warning", "CS0168", "unused", "src/Program.cs", 1, 1)], [], []);
        ResultDigest?[] digests = [error, error, warning, null];
        WholeLog?[] logs = [ResultDigestRecordTests.LongLog, WholeLog.OfText(Line, (_, line) => line), ResultDigestRecordTests.LongLog, null];
        string[] legs = ["root", "whole", "warned", "unread"];
        var handed = digests.Select((digest, at) => ResultDigest.Handed(digest, [], PhaseParsers.AsRead, logs[at])).ToList();
        var output = Legs(passed: false, [.. legs.Select(leg => (leg, "failed"))]);

        output["red"] = new JsonArray([.. legs.Select((leg, at) => (JsonNode)new JsonObject
        {
            ["leg"] = leg,
            ["verdict"] = "failed",
            ["phase"] = "build",
            ["tail"] = new JsonArray([.. handed[at].Lines.Select(line => (JsonNode?)line)]),
            ["digest"] = handed[at].Digest,
        })]);

        Assert.NotNull(handed[0].Digest);
        Assert.Equal((null, Line), (handed[1].Digest, Assert.Single(handed[1].Lines)));

        var firsts = new FlowStepMeasure().Running(1, At).Red(1, digests).RedFirsts;

        Assert.Equal(
            string.Join("\n",
                "gate (build) in the main tree: root failed at build - msbuild CS0103 src/Program.cs(12,35): no x",
                "gate (build) in the main tree: whole failed at build - msbuild CS0103 src/Program.cs(12,35): no x",
                "gate (build) in the main tree: warned failed at build",
                "gate (build) in the main tree: unread failed at build"),
            FlowChecks.Red(Ids, [Check("gate", "build", FlowInstanceState.Done, output, at: 1) with { RedFirsts = firsts }]));

        // A conversation's text says the id an entry's items are read by, ending its line; a commit's message says none.
        output["red"]![0]!["read"] = "handed-1";

        Assert.DoesNotContain("handed-1", FlowChecks.Red(Ids, [Check("gate", "build", FlowInstanceState.Done, output, at: 1)]), StringComparison.Ordinal);
        Assert.EndsWith(" - its items, whole: read_result with id 'handed-1'", FlowChecks.Red(Ids, [Check("gate", "build", FlowInstanceState.Done, output, at: 1)], reads: true).Split('\n')[0], StringComparison.Ordinal);
    }

    /// <summary>
    /// A red leg of a run an earlier release kept, whose digest held its first error's line itself, says it on the line as
    /// that release did; a leg whose entry carries no digest says nothing more.
    /// </summary>
    [Fact]
    public void ARedLegAnEarlierReleaseKept_SaysTheFirstErrorItsDigestHeld()
    {
        var output = Legs(passed: false, ("win", "failed"), ("linux", "failed"));

        output["red"] = new JsonArray(
            new JsonObject
            {
                ["leg"] = "win",
                ["verdict"] = "failed",
                ["phase"] = "build",
                ["digest"] = new JsonObject
                {
                    ["errors"] = 2,
                    ["first"] = new JsonObject { ["kind"] = "diagnostic", ["said"] = "msbuild CS0103 src/Program.cs(12,35): The name 'x' does not exist in the current context (printed twice)" },
                },
            },
            new JsonObject { ["leg"] = "linux", ["verdict"] = "failed", ["phase"] = "test", ["digest"] = null });

        Assert.Equal(
            string.Join("\n",
                "gate (build) in the main tree: win failed at build - msbuild CS0103 src/Program.cs(12,35): The name 'x' does not exist in the current context (printed twice)",
                "gate (build) in the main tree: linux failed at test"),
            FlowChecks.Red(Ids, [Check("gate", "build", FlowInstanceState.Done, output, at: 1)]));
    }

    /// <summary>
    /// Each red test a test step's proof judged follows its leg's line, a line each, in the words the proof gives it - whose
    /// it was proved to be - and a leg whose entry names no test says nothing more. A step held by its proof is done and
    /// still red: its red stands in what is known to be red.
    /// </summary>
    [Fact]
    public void EachRedTestAStepProved_FollowsItsLeg_InTheProofsWords()
    {
        var output = Legs(passed: false, ("win", "failed"), ("linux", "failed"));
        const string Before = "red without work item 'one' (rounds#1.items[0])'s own changes too: it was red without them, twice";
        const string Own = "work item 'one' (rounds#1.items[0])'s own: it passed without its changes, twice";

        output["red"] = new JsonArray(
            new JsonObject
            {
                ["leg"] = "win",
                ["verdict"] = "failed",
                ["phase"] = "test",
                ["tests"] = new JsonArray(
                    new JsonObject { ["test"] = "Shop.RateTests.Holds", ["said"] = Before },
                    new JsonObject { ["test"] = "Shop.CartTests.Adds", ["said"] = Own }),
            },
            new JsonObject { ["leg"] = "linux", ["verdict"] = "failed", ["phase"] = "test", ["tests"] = new JsonArray() });

        Assert.Equal(
            string.Join(
                "\n",
                "rounds#1.items[0].verify (test) in a1's worktree: win failed at test",
                $"rounds#1.items[0].verify (test) in a1's worktree: win - Shop.RateTests.Holds: {Before}",
                $"rounds#1.items[0].verify (test) in a1's worktree: win - Shop.CartTests.Adds: {Own}",
                "rounds#1.items[0].verify (test) in a1's worktree: linux failed at test"),
            FlowChecks.Red(Ids, [Check("rounds#1.items[0].verify", "test", FlowInstanceState.Done, output, at: 1, worksIn: "a1")]));
    }

    /// <summary>
    /// A red leg whose run may have failed beyond the red tests it named says why on its line, before each test its proof
    /// judged: its proof held it red whatever they were proved. One whose entry says nothing of it says nothing more.
    /// </summary>
    [Fact]
    public void ARedLegWhoseRunMayHaveFailedBeyondItsRedTests_SaysWhyOnItsLine()
    {
        var output = Legs(passed: false, ("win", "failed"), ("linux", "failed"));
        const string Before = "red without work item 'one' (rounds#1.items[0])'s own changes too: it was red without them, twice";
        const string Beyond = "s1of2 may have failed beyond the tests its reports name red: pytest ended 2, which it ends with where its run was interrupted";

        output["red"] = new JsonArray(
            new JsonObject
            {
                ["leg"] = "win",
                ["verdict"] = "failed",
                ["phase"] = "test",
                ["beyond"] = Beyond,
                ["tests"] = new JsonArray(new JsonObject { ["test"] = "Shop.RateTests.Holds", ["said"] = Before }),
            },
            new JsonObject { ["leg"] = "linux", ["verdict"] = "failed", ["phase"] = "test", ["beyond"] = null, ["tests"] = new JsonArray() });

        Assert.Equal(
            string.Join(
                "\n",
                $"rounds#1.items[0].verify (test) in a1's worktree: win failed at test - {Beyond}",
                $"rounds#1.items[0].verify (test) in a1's worktree: win - Shop.RateTests.Holds: {Before}",
                "rounds#1.items[0].verify (test) in a1's worktree: linux failed at test"),
            FlowChecks.Red(Ids, [Check("rounds#1.items[0].verify", "test", FlowInstanceState.Done, output, at: 1, worksIn: "a1")]));
    }

    /// <summary>The run's instances, as a run an earlier release made spells them: each check here is named by its spelling.</summary>
    private static FlowInstanceTree Ids { get; } = new(keyed: false);

    private static FlowCheck Check(
        string instance,
        string kind,
        FlowInstanceState state,
        JsonNode? output,
        int? at,
        int? exit = null,
        string? why = null,
        bool passedOver = false,
        string? handledBy = null,
        string? worksIn = null,
        (string Leg, string Verdict, string Phase)[]? red = null)
    {
        if (red is not null && output is JsonObject legs)
        {
            legs["red"] = new JsonArray([.. red.Select(entry => (JsonNode)new JsonObject { ["leg"] = entry.Leg, ["verdict"] = entry.Verdict, ["phase"] = entry.Phase })]);
        }

        return new(instance, kind, worksIn, state, output, exit ?? (state == FlowInstanceState.Done ? HarnessExit.Success : null), why, passedOver, handledBy, at is { } minutes ? At.AddMinutes(minutes) : null);
    }

    private static JsonNode Legs(bool passed, params (string Leg, string Verdict)[] verdicts)
        => new JsonObject
        {
            ["passed"] = passed,
            ["exitCode"] = passed ? 0 : 1,
            ["verdicts"] = new JsonArray([.. verdicts.Select(verdict => (JsonNode)new JsonObject { ["leg"] = verdict.Leg, ["verdict"] = verdict.Verdict })]),
            ["red"] = new JsonArray(),
            ["runDirectory"] = null,
        };

    private static JsonNode Output(string json) => JsonNode.Parse(json)!;
}
