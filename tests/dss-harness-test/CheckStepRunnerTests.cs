using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Anchors;
using DssHarness.Core.Ci;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Json;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Pages;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.Schemas;
using DssHarness.Core.Testing.Affected;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// The checks that run no legs as steps: anchor checks held to the rows or files a step names, CI read and waited for,
/// each answering what its type's schema says, red where its check found red with the code its check gives, and a wait
/// that found nothing to end on asking.
/// </summary>
public sealed class CheckStepRunnerTests : IDisposable
{
    /// <summary>What holds the records these rows read, as a refusal of a count one holds would name it.</summary>
    private static readonly ClosureCounts Held = new("The record a row reads", "the row's judgement");

    /// <summary>
    /// The record <paramref name="node"/> holds, read as every reader of a closing record reads it
    /// (<see cref="ClassClosureRecord.Read"/>), each count of it read.
    /// </summary>
    /// <param name="node">The record's entry.</param>
    private static ClassClosureRecord Recorded(JsonNode? node)
    {
        var (record, unread) = ClassClosureRecord.Read(node, JsonPlace.Root, Held);

        Assert.Null(unread);
        return Assert.IsType<ClassClosureRecord>(record);
    }

    private readonly List<TempDirectory> _made = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly WorkflowDefinition Flow = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
        name: flow
        steps:
          - name: orient
            type: orient
        """);

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (var made in _made)
        {
            made.Dispose();
        }
    }

    /// <summary>
    /// An anchor balance measures from its base in its tree and answers what failed it - each anchor counted as created
    /// where it counts more opened than closed, and each problem that stops a registry being trusted - as lines the check
    /// prints, red with the check's code; held to rows, only their anchors and the problems at their lines count, with
    /// every problem of a registry as a whole; rows an expression yielded empty name nothing, and nothing fails.
    /// </summary>
    [Fact]
    public async Task AnAnchorBalance_AnswersWhatFailedIt_HeldToItsRows()
    {
        var (harness, repository) = await RepositoryAsync();
        var balance = Substitute.For<IAnchorBalanceService>();
        balance.CheckAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(Balance());
        var runner = new AnchorBalanceStepRunner(harness.ContextLoader, harness.Platform, balance);
        var step = new WorkflowStep { Name = "balance", Type = "anchor-balance", Base = "origin/main" };

        var whole = await runner.RunAsync(Run(step, repository.Path), Token);
        var heldToTheirs = await runner.RunAsync(Run(step with { Rows = new FlowList(["A-ONE", "A-TWO"], null) }, repository.Path), Token);
        var heldToTheBroken = await runner.RunAsync(Run(step with { Rows = new FlowList([], "fold.rows") }, repository.Path, read: new Dictionary<string, FlowValue> { ["rows"] = FlowValue.Of(new JsonArray("A-FOUR")) }), Token);
        var heldToNothing = await runner.RunAsync(Run(step with { Rows = new FlowList([], "fold.rows") }, repository.Path, read: new Dictionary<string, FlowValue> { ["rows"] = FlowValue.Of(new JsonArray()) }), Token);

        await balance.Received(4).CheckAsync(repository.Path, "origin/main", Arg.Any<CancellationToken>());
        Assert.Equal((true, true, AnchorExit.Findings), (whole.Passed, whole.Red, whole.Exit));
        Assert.Equal(
            (false, "+ A-TWO   does x | + A-THREE   does y | anchors/pending.md:7   row A-FOUR cannot be read | anchors/pending.md:0   the registry has no header"),
            Findings(whole));
        Assert.Equal((false, "anchors/pending.md:0   the registry has no header"), Findings(heldToTheirs));
        Assert.Equal((false, "anchors/pending.md:7   row A-FOUR cannot be read | anchors/pending.md:0   the registry has no header"), Findings(heldToTheBroken));
        Assert.True(heldToTheirs.Red);

        balance.CheckAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(Balance(registryWide: AnchorFindingSeverity.Note));
        var passed = await runner.RunAsync(Run(step with { Rows = new FlowList([], "fold.rows") }, repository.Path, read: new Dictionary<string, FlowValue> { ["rows"] = FlowValue.Of(new JsonArray()) }), Token);

        Assert.Equal((true, false, HarnessExit.Success, null), (passed.Passed, passed.Red, passed.Exit, passed.Error));
        Assert.Equal((true, ""), Findings(passed));
        Assert.False(heldToNothing.Output!["passed"]!.GetValue<bool>());
        Assert.Empty(JsonSchemaSubset.Problems(JsonNode.Parse(WorkflowStepTypes.Find("anchor-balance")!.Output!)!, whole.Output));
    }

    /// <summary>
    /// An anchor balance that says <c>letWaiting</c> lets through an anchor opened that says what is in its way and what would
    /// lift it, and still fails one that does not; one that does not say so counts both, as check-anchor-balance does. Red
    /// where the step counts what it is told to let through, or lets it through untold (AnchorBalanceStepRunner).
    /// </summary>
    [Fact]
    public async Task AnAnchorBalanceThatLetsWaiting_CountsOnlyWhatSaysNothingInItsWay()
    {
        var (harness, repository) = await RepositoryAsync();
        var balance = Substitute.For<IAnchorBalanceService>();
        var waiting = new AnchorOpening("A-WAITS", "does x", Disclosed: false) { SaysWhatIsInTheWay = true };
        var report = Balance() with { Closed = [], Opened = [waiting], Findings = [] };
        balance.CheckAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(report);
        var runner = new AnchorBalanceStepRunner(harness.ContextLoader, harness.Platform, balance);
        var step = new WorkflowStep { Name = "balance", Type = "anchor-balance", Rows = new FlowList(["A-WAITS", "A-BARE"], null) };

        Assert.Equal((false, "+ A-WAITS   does x"), Findings(await runner.RunAsync(Run(step, repository.Path), Token)));
        Assert.Equal((true, ""), Findings(await runner.RunAsync(Run(step with { LetWaiting = true }, repository.Path), Token)));

        balance.CheckAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(report with { Opened = [waiting, new AnchorOpening("A-BARE", "does y", Disclosed: false)] });
        Assert.Equal((false, "+ A-BARE   does y"), Findings(await runner.RunAsync(Run(step with { LetWaiting = true }, repository.Path), Token)));
    }

    /// <summary>
    /// An anchor citations check judges its subject - the files on disk where it names none - and answers each citation
    /// that resolves to no row as the check prints it; held to paths, only those in the files named count, each named as a
    /// citation names its file whatever its separators.
    /// </summary>
    [Fact]
    public async Task AnAnchorCitationsCheck_JudgesItsSubject_HeldToItsPaths()
    {
        var (harness, repository) = await RepositoryAsync();
        var citations = Substitute.For<IAnchorCitationService>();
        var report = new AnchorCitationReport(
            AnchorCitationSubject.CurrentTree,
            "the working tree",
            ["src"],
            3,
            5,
            9,
            [new AnchorCitation("A-ONE", "src/a.cs", 4), new AnchorCitation("A-TW", "docs/b.md", 2) { Cut = true, Written = "A-TW-" }]);
        citations.CheckAsync(Arg.Any<string>(), Arg.Any<AnchorCitationSubject>(), Arg.Any<CancellationToken>()).Returns(report);
        var runner = new AnchorCitationsStepRunner(harness.ContextLoader, harness.Platform, citations);
        var step = new WorkflowStep { Name = "cites", Type = "anchor-citations" };

        var whole = await runner.RunAsync(Run(step, repository.Path), Token);
        var held = await runner.RunAsync(Run(step with { Subject = "currentCommit", AnchorPaths = new FlowList(["./docs\\b.md"], null) }, repository.Path), Token);
        var elsewhere = await runner.RunAsync(Run(step with { AnchorPaths = new FlowList(["src/other.cs"], null) }, repository.Path), Token);

        await citations.Received(2).CheckAsync(repository.Path, AnchorCitationSubject.CurrentTree, Arg.Any<CancellationToken>());
        await citations.Received(1).CheckAsync(repository.Path, AnchorCitationSubject.CurrentCommit, Arg.Any<CancellationToken>());
        Assert.Equal("""{"passed":false,"findings":["src/a.cs:4: A-ONE","docs/b.md:2: A-TW- (cut at the end of the line)"]}""", whole.Output!.ToJsonString());
        Assert.Equal((true, AnchorExit.Findings, "2 citation(s) of the working tree resolve to no row"), (whole.Red, whole.Exit, whole.Error));
        Assert.Equal("""{"passed":false,"findings":["docs/b.md:2: A-TW- (cut at the end of the line)"]}""", held.Output!.ToJsonString());
        Assert.Equal((false, HarnessExit.Success), (elsewhere.Red, elsewhere.Exit));
        Assert.Empty(JsonSchemaSubset.Problems(JsonNode.Parse(WorkflowStepTypes.Find("anchor-citations")!.Output!)!, whole.Output));
    }

    /// <summary>
    /// A CI read reads its branch's newest runs as check-ci-legs does, each read given the step's time limit where it says
    /// one - gh's own five minutes where it does not - and answers each leg as check-ci-legs --json gives it: red where a
    /// leg is red (1) or the matrix never ran (2), passed where every leg is green - and not while one is still to end (21).
    /// </summary>
    [Fact]
    public async Task ACiRead_AnswersItsLegs_RedWhereOneIsOrNoneRan()
    {
        var (harness, repository) = await RepositoryAsync();
        var legs = Substitute.For<ICiLegsService>();
        var run = new CiRun(1, "abc", "work", "now", "failure", []);
        var red = new CiLegOutcome("linux", "unit (linux)", false, ["the Test step failed"], false, false, [], 10, 60, "job name");
        var green = red with { Leg = "mac", Job = "unit (mac)", Success = true, State = CiCheckState.Green, Errors = [] };
        legs.CheckAsync(Arg.Any<string>(), Arg.Any<CiLegsRequest>(), Arg.Any<CancellationToken>()).Returns(
            new CiLegsReport("work", [new CiRunReport(run, "Pipeline", true, [], [red, green])]),
            new CiLegsReport("work", [new CiRunReport(run, "Pipeline", false, ["gate=failure"], [])]),
            new CiLegsReport("work", [new CiRunReport(run, "Pipeline", true, [], [green])]),
            new CiLegsReport("work", [new CiRunReport(run, "Pipeline", true, [], [green, green with { Leg = "win", State = CiCheckState.Pending }])]));
        var runner = new CiReadStepRunner(harness.ContextLoader, harness.Platform, legs);
        var step = new WorkflowStep { Name = "ci", Type = "ci-read", Branch = "release", Limit = 3, TimeoutMinutes = 7 };

        var redLeg = await runner.RunAsync(Run(step, repository.Path), Token);
        var noMatrix = await runner.RunAsync(Run(step, repository.Path), Token);
        var allGreen = await runner.RunAsync(Run(step with { TimeoutMinutes = null }, repository.Path), Token);

        var oneToEnd = await runner.RunAsync(Run(step with { Branch = "other" }, repository.Path), Token);

        Assert.Equal((true, HarnessExit.Incomplete, false), (oneToEnd.Red, oneToEnd.Exit, oneToEnd.Output!["passed"]!.GetValue<bool>()));
        await legs.Received(2).CheckAsync(
            repository.Path,
            Arg.Is<CiLegsRequest>(request => request.Branch == "release" && request.Limit == 3 && request.Runs.Count == 0 && request.ReadTimeLimit == TimeSpan.FromMinutes(7)),
            Arg.Any<CancellationToken>());
        await legs.Received(1).CheckAsync(repository.Path, Arg.Is<CiLegsRequest>(request => request.ReadTimeLimit == null), Arg.Any<CancellationToken>());
        Assert.Equal((true, CiExit.LegRed), (redLeg.Red, redLeg.Exit));
        Assert.Equal(["linux"], redLeg.Output!["red"]!.AsArray().Select(leg => leg!["leg"]!.GetValue<string>()));
        Assert.Equal(["linux", "mac"], redLeg.Output!["legs"]!.AsArray().Select(leg => leg!["leg"]!.GetValue<string>()));
        Assert.Equal((true, CiExit.MatrixDidNotRun, false), (noMatrix.Red, noMatrix.Exit, noMatrix.Output!["matrixRan"]!.GetValue<bool>()));
        Assert.Equal((false, HarnessExit.Success, true), (allGreen.Red, allGreen.Exit, allGreen.Output!["passed"]!.GetValue<bool>()));
        Assert.Empty(JsonSchemaSubset.Problems(JsonNode.Parse(WorkflowStepTypes.Find("ci-read")!.Output!)!, redLeg.Output));
    }

    /// <summary>
    /// A wait for checks waits for its commit - the one the run last pushed where it names none - with the step's keys,
    /// each read given the step's time limit - gh's own five minutes where it says none; one that names no commit in a run
    /// that pushed none is refused (13) and reads nothing. None found, some still running, or one unsettled asks; all green passes; and accepted, it reads once more,
    /// waiting for nothing, and is done with the checks as they are - none, some still running, all green by then - its
    /// passed true only where they are green.
    /// </summary>
    [Fact]
    public async Task ACiWait_WaitsForItsCommit_AndAsksWhereItCannotEnd()
    {
        var (harness, repository) = await RepositoryAsync();
        var checks = Substitute.For<ICiChecksService>();
        var green = new CiCheck("build", CiCheckState.Green, "success", "https://ci/build", null, null, null);
        var running = new CiCheck("deploy", CiCheckState.Pending, null, "https://ci/deploy", null, null, null);
        var cancelled = new CiCheck("e2e", CiCheckState.Unsettled, "cancelled", "https://ci/e2e", null, null, null);
        var failed = new CiCheck("license", CiCheckState.Red, "failure", "https://ci/license", null, null, "no header");
        checks.WaitAsync(Arg.Any<string>(), Arg.Any<CiChecksRequest>(), Arg.Any<CancellationToken>()).Returns(
            new CiChecksReading("pushed", CiChecksFound.Green, [green], []),
            new CiChecksReading("named", CiChecksFound.None, [], []),
            new CiChecksReading("named", CiChecksFound.Pending, [green, running], []),
            new CiChecksReading("named", CiChecksFound.Unsettled, [green, cancelled], []),
            new CiChecksReading("named", CiChecksFound.None, [], []),
            new CiChecksReading("named", CiChecksFound.Pending, [green, running], []),
            new CiChecksReading("named", CiChecksFound.Green, [green], []),
            new CiChecksReading("named", CiChecksFound.Red, [failed], [new CiRedCheck(failed, null, null, null, null, false, null, null)]));
        var runner = Runner(harness, checks);
        var step = new WorkflowStep { Name = "wait", Type = "ci-wait", AppearSeconds = 60, WaitMinutes = 20, PollSeconds = 15, Ignore = ["lint"], TimeoutMinutes = 30 };

        var unnamed = await runner.RunAsync(Run(step, repository.Path).ByKey(), Token);
        var passed = await runner.RunAsync(Run(step, repository.Path, read: new Dictionary<string, FlowValue> { ["commit"] = FlowValue.Of("pushed") }), Token);
        var none = await runner.RunAsync(Run(step with { Commit = "named" }, repository.Path), Token);
        var pending = await runner.RunAsync(Run(step with { Commit = "named" }, repository.Path), Token);
        var unsettled = await runner.RunAsync(Run(step with { Commit = "named" }, repository.Path), Token);
        FlowAnswerGiven[] accept = [new FlowAnswerGiven("q1", "accept")];
        var acceptedNone = await runner.RunAsync(Run(step with { Commit = "named" }, repository.Path, answers: accept), Token);
        var acceptedPending = await runner.RunAsync(Run(step with { Commit = "named" }, repository.Path, answers: accept), Token);
        var acceptedGreen = await runner.RunAsync(Run(step with { Commit = "named" }, repository.Path, answers: accept), Token);
        var acceptedRed = await runner.RunAsync(Run(step with { Commit = "named" }, repository.Path, answers: accept), Token);

        Assert.Equal((false, HarnessExit.Refused), (unnamed.Passed, unnamed.Exit));
        Assert.Equal("'wait' names no commit, and the run has pushed none whose checks it could wait for. Nothing was read.", unnamed.Error);
        await checks.Received(1).WaitAsync(
            repository.Path,
            Arg.Is<CiChecksRequest>(request => request.Commit == "pushed"
                && request.Appear == TimeSpan.FromSeconds(60)
                && request.Wait == TimeSpan.FromMinutes(20)
                && request.Poll == TimeSpan.FromSeconds(15)
                && request.Ignore.SequenceEqual(new[] { "lint" })
                && request.ReadTimeLimit == TimeSpan.FromMinutes(30)
                && !request.Once),
            Arg.Any<CancellationToken>());
        Assert.Equal(
            """{"passed":true,"commit":"pushed","checks":[{"name":"build","state":"green","conclusion":"success","url":"https://ci/build"}],"red":[],"pending":[],"unsettled":[]}""",
            passed.Output!.ToJsonString());
        Assert.Equal(("none", "no check appeared on named within 60 s"), (none.Checks, none.ChecksDetail));
        var noneYet = Substitute.For<ICiChecksService>();
        noneYet.WaitAsync(Arg.Any<string>(), Arg.Any<CiChecksRequest>(), Arg.Any<CancellationToken>()).Returns(new CiChecksReading("named", CiChecksFound.None, [], []));
        Assert.Equal("no check appeared on named within 60 s", (await Runner(harness, noneYet).RunAsync(Run(step with { Commit = "named", AppearSeconds = 600, WaitMinutes = 1 }, repository.Path), Token)).ChecksDetail);
        _ = await Runner(harness, noneYet).RunAsync(Run(step with { Commit = "named", TimeoutMinutes = null }, repository.Path), Token);
        await noneYet.Received(1).WaitAsync(repository.Path, Arg.Is<CiChecksRequest>(request => request.ReadTimeLimit == null), Arg.Any<CancellationToken>());
        Assert.Equal(("pending", "1 check(s) (deploy) still running on named after 1200 s"), (pending.Checks, pending.ChecksDetail));
        Assert.Equal(("unsettled", "1 check(s) (e2e) on named ended neither green nor red"), (unsettled.Checks, unsettled.ChecksDetail));
        Assert.All([acceptedNone, acceptedPending, acceptedGreen], accepted => Assert.Equal((true, HarnessExit.Success, null), (accepted.Passed, accepted.Exit, accepted.Checks)));
        Assert.Equal("""{"passed":false,"commit":"named","checks":[],"red":[],"pending":[],"unsettled":[]}""", acceptedNone.Output!.ToJsonString());
        Assert.Equal(
            """{"passed":false,"commit":"named","checks":[{"name":"build","state":"green","conclusion":"success","url":"https://ci/build"},{"name":"deploy","state":"pending","conclusion":null,"url":"https://ci/deploy"}],"red":[],"pending":["deploy"],"unsettled":[]}""",
            acceptedPending.Output!.ToJsonString());
        Assert.True(acceptedGreen.Output!["passed"]!.GetValue<bool>());
        Assert.Equal((true, true, CiExit.LegRed, "1 check(s) (license) red on named"), (acceptedRed.Passed, acceptedRed.Red, acceptedRed.Exit, acceptedRed.Error));
        await checks.Received(8).WaitAsync(Arg.Any<string>(), Arg.Any<CiChecksRequest>(), Arg.Any<CancellationToken>());
        await checks.Received(4).WaitAsync(
            repository.Path,
            Arg.Is<CiChecksRequest>(request => request.Commit == "named" && request.Once),
            Arg.Any<CancellationToken>());
        Assert.Empty(JsonSchemaSubset.Problems(JsonNode.Parse(WorkflowStepTypes.Find("ci-wait")!.Output!)!, passed.Output));
    }

    /// <summary>
    /// A red check ends the wait red (1): each answered with where it failed, and of a job its whole log kept in the step's
    /// directory, named for the job and its id - two jobs of one name keep one each - with how many lines it holds and the
    /// page where it failed, a log of one page given whole, each line by its number, both masked by the repository's runner
    /// secrets, each attempt's logs its own; what could not be read of it said in unread; a red status, no job, with its
    /// text and no log.
    /// </summary>
    [Fact]
    public async Task ARedCheck_IsAnsweredWithWhereItFailed_ItsLogKeptMasked()
    {
        var (harness, repository) = await RepositoryAsync();
        repository.WriteFile(Path.Combine(".harness-config", "runner", ".secrets", "ci.env"), "TOKEN=hush-123\n");
        var layout = OrchestratorLayout.Of((await harness.ContextLoader.LoadAsync(repository.Path, Token)).Layout, "r1");
        var stale = Path.Combine(layout.InstanceDirectory("wait", null), OrchestratorLayout.StepLogsDirectoryName, "gone.log");
        Directory.CreateDirectory(Path.GetDirectoryName(stale)!);
        File.WriteAllText(stale, "from the attempt before\n");
        var log = string.Join("\n", Enumerable.Range(1, 60).Select(line => $"line {line}")) + "\nerror: token hush-123 refused\n";
        var job = new CiCheck("test (linux / x64)", CiCheckState.Red, "failure", "https://ci/test", 7, 70, null);
        var status = new CiCheck("license", CiCheckState.Red, "error", "https://ci/license", null, null, "no header");
        var twin = new CiCheck("test (linux / x64)", CiCheckState.Red, "failure", "https://ci/test-docs", 8, 80, null);
        var checks = Substitute.For<ICiChecksService>();
        checks.WaitAsync(Arg.Any<string>(), Arg.Any<CiChecksRequest>(), Arg.Any<CancellationToken>()).Returns(
            new CiChecksReading(
                "c1",
                CiChecksFound.Red,
                [job, status, twin],
                [
                    new CiRedCheck(job, "test (linux / x64)", "Pipeline", "Test", "linux", true, log, null),
                    new CiRedCheck(status, null, null, null, null, false, null, null),
                    new CiRedCheck(twin, "test (linux / x64)", null, null, null, false, "docs log\n", "Its run was not read: HTTP 502"),
                ]));

        var result = await Runner(harness, checks).RunAsync(Run(new WorkflowStep { Name = "wait", Type = "ci-wait", Commit = "c1" }, repository.Path), Token);

        Assert.Equal((true, true, CiExit.LegRed), (result.Passed, result.Red, result.Exit));
        Assert.Equal("3 check(s) (test (linux / x64), license, test (linux / x64)) red on c1", result.Error);
        var red = result.Output!["red"]!.AsArray();
        var kept = Path.Combine(layout.InstanceDirectory("wait", null), OrchestratorLayout.StepLogsDirectoryName, "test (linux - x64).70.log");
        var twinKept = Path.Combine(layout.InstanceDirectory("wait", null), OrchestratorLayout.StepLogsDirectoryName, "test (linux - x64).80.log");
        Assert.Equal(kept, red[0]!["log"]!.GetValue<string>());
        Assert.Equal(log.Replace("hush-123", ActionValues.Mask, StringComparison.Ordinal), File.ReadAllText(kept));
        Assert.Equal(
            Enumerable.Range(1, 60).Select(line => $"{line}\tline {line}").Append($"61\terror: token {ActionValues.Mask} refused").ToArray(),
            red[0]!["failing"]!.AsArray().Select(line => line!.GetValue<string>()).ToArray());
        Assert.Equal(61L, red[0]!["lines"]!.GetValue<long>());
        Assert.Equal(("Pipeline", "Test", "linux", true), (red[0]!["workflow"]!.GetValue<string>(), red[0]!["step"]!.GetValue<string>(), red[0]!["leg"]!.GetValue<string>(), red[0]!["overran"]!.GetValue<bool>()));
        Assert.Equal(("license", "error", "no header"), (red[1]!["name"]!.GetValue<string>(), red[1]!["conclusion"]!.GetValue<string>(), red[1]!["description"]!.GetValue<string>()));
        Assert.Null(red[1]!["log"]);
        Assert.Null(red[1]!["lines"]);
        Assert.Empty(red[1]!["failing"]!.AsArray());
        Assert.Null(red[0]!["unread"]);
        Assert.Equal((twinKept, "docs log\n", "Its run was not read: HTTP 502"), (red[2]!["log"]!.GetValue<string>(), File.ReadAllText(twinKept), red[2]!["unread"]!.GetValue<string>()));
        Assert.False(File.Exists(stale));
        Assert.Empty(JsonSchemaSubset.Problems(JsonNode.Parse(WorkflowStepTypes.Find("ci-wait")!.Output!)!, result.Output));
    }

    /// <summary>
    /// A red job's log is given by reference - kept whole, its lines counted - with the page of it where the job failed
    /// first: the page holding the last line GitHub marks an error, though three thousand lines of clean-up follow it, each
    /// line by its number - never the log's last lines alone, which would be the clean-up's and none of the failure.
    /// </summary>
    [Fact]
    public async Task ARedCheck_GivesItsLogByReference()
    {
        var (harness, repository) = await RepositoryAsync();
        var layout = OrchestratorLayout.Of((await harness.ContextLoader.LoadAsync(repository.Path, Token)).Layout, "r1");
        var log = string.Join(
            "\n",
            Enumerable.Range(1, 3000).Select(line => $"compiling unit {line}")
                .Append("error CS1002: ; expected")
                .Append($"{CiWaitStepRunner.ErrorMark}Process completed with exit code 1.")
                .Concat(Enumerable.Range(1, 3000).Select(line => $"Post job cleanup {line}"))) + "\n";
        var job = new CiCheck("build", CiCheckState.Red, "failure", "https://ci/build", 7, 70, null);
        var checks = Substitute.For<ICiChecksService>();
        checks.WaitAsync(Arg.Any<string>(), Arg.Any<CiChecksRequest>(), Arg.Any<CancellationToken>()).Returns(
            new CiChecksReading("c1", CiChecksFound.Red, [job], [new CiRedCheck(job, "build", "Pipeline", "Build", null, false, log, null)]));

        var result = await Runner(harness, checks).RunAsync(Run(new WorkflowStep { Name = "wait", Type = "ci-wait", Commit = "c1" }, repository.Path), Token);

        var red = Assert.Single(result.Output!["red"]!.AsArray())!;
        var kept = Path.Combine(layout.InstanceDirectory("wait", null), OrchestratorLayout.StepLogsDirectoryName, "build.70.log");
        var failing = red["failing"]!.AsArray().Select(line => line!.GetValue<string>()).ToArray();

        Assert.Equal(kept, red["log"]!.GetValue<string>());
        Assert.Equal(log, File.ReadAllText(kept));
        Assert.Equal(6002L, red["lines"]!.GetValue<long>());
        Assert.Contains("3001\terror CS1002: ; expected", failing);
        Assert.Contains($"3002\t{CiWaitStepRunner.ErrorMark}Process completed with exit code 1.", failing);
        Assert.DoesNotContain("6002\tPost job cleanup 3000", failing);

        // The page the kept log's pages hold there, as the one owner of a text's pages lays them: more than one page, and
        // not the last.
        var pages = await TextPages.LayAsync(harness.FileSystem, kept, "log", "the log", CiWaitStepRunner.LogPage, numbered: true, Token);
        var holding = Enumerable.Range(1, pages.Marks.Count).Last(page => pages.Marks[page - 1].FirstLine <= 3002);
        var page = await TextPages.PageAsync(harness.FileSystem, pages, holding, numbered: true, note: null, Token);

        Assert.True(holding < pages.Marks.Count, $"page {holding} of {pages.Marks.Count}");
        Assert.Equal(page.Entries.Select(entry => entry.Text).ToArray(), failing);

        // The digest holds no error a tool's form read, so the page goes whole beside it, and the lines no parser held -
        // each on the page, numbered - are said there alone: every line reaches a model once.
        var digest = red["digest"]!.AsObject();

        Assert.DoesNotContain(digest["items"]?.AsArray() ?? [], row => row!["kind"]!.GetValue<string>() == ResultDigest.ItemIds.UnparsedKind);
        Assert.False(digest.ContainsKey("leftOut"));
        Assert.Empty(JsonSchemaSubset.Problems(JsonNode.Parse(WorkflowStepTypes.Find("ci-wait")!.Output!)!, result.Output));
    }

    /// <summary>
    /// A red job is digested from its annotations, read from the forge as data, and its kept log in the forms GitHub
    /// writes it: the byte order mark, the timestamps and the group markers taken off, every line numbered as the kept
    /// file numbers it. A problem matcher's line - under the forge's marker in the log, an annotation with its place on the
    /// forge - is one finding, first, named by its path in the repository; a workflow command's annotation takes its
    /// line of the log; and a line the forge marked that no form read - the runner's own sentence that the step failed -
    /// is said among the lines no parser held, never as the first error. The raw page goes, the typed errors standing and
    /// the line no parser held said in the digest alone.
    /// </summary>
    [Fact]
    public async Task ARedJob_IsDigestedFromItsAnnotationsAndItsLog_EachFindingOnce_NumberedAsTheKeptLog()
    {
        var (harness, repository) = await RepositoryAsync();
        var layout = OrchestratorLayout.Of((await harness.ContextLoader.LoadAsync(repository.Path, Token)).Layout, "r1");
        var log = "\uFEFF" + string.Join(
            "\n",
            "2026-11-23T00:39:53.9245022Z ##[group]Run dotnet build",
            "2026-11-23T00:39:53.9300000Z \u001b[36;1mdotnet build\u001b[0m",
            "2026-11-23T00:39:54.1000000Z ##[endgroup]",
            "2026-11-23T00:40:00.0000000Z   Determining projects to restore...",
            "2026-11-23T00:40:01.0000000Z ##[error]/home/runner/work/app/app/src/Program.cs(12,35): error CS0103: The name 'x' does not exist in the current context [/home/runner/work/app/app/src/App.csproj]",
            "2026-11-23T00:40:01.5000000Z ##[error]Missing semicolon",
            "2026-11-23T00:40:02.0000000Z ##[error]Process completed with exit code 1.") + "\n";
        var job = new CiCheck("build", CiCheckState.Red, "failure", "https://ci/build", 7, 70, null) { CheckRunId = 70, Annotations = 3, Repository = "app" };
        CiAnnotation[] annotations =
        [
            new("src/Program.cs", 12, 12, 35, 35, "failure", null, "The name 'x' does not exist in the current context", null),
            new("src/app.ts", 4, 4, null, null, "failure", "Lint", "Missing semicolon", null),
            new(null, null, null, null, null, "failure", null, "Process completed with exit code 1.", null),
        ];
        var checks = Substitute.For<ICiChecksService>();
        checks.WaitAsync(Arg.Any<string>(), Arg.Any<CiChecksRequest>(), Arg.Any<CancellationToken>()).Returns(
            new CiChecksReading("c1", CiChecksFound.Red, [job], [new CiRedCheck(job, "build", "Pipeline", "Build", null, false, log, null) { Annotations = annotations }]));

        var result = await Runner(harness, checks).RunAsync(Run(new WorkflowStep { Name = "wait", Type = "ci-wait", Commit = "c1" }, repository.Path), Token);

        var red = Assert.Single(result.Output!["red"]!.AsArray())!;
        var digest = red["digest"]!.AsObject();
        var kept = File.ReadAllLines(Path.Combine(layout.InstanceDirectory("wait", null), OrchestratorLayout.StepLogsDirectoryName, "build.70.log"));

        // Two errors, each once: the matcher's line read by its own form and by the forge is one finding, and so is the
        // workflow command's; the runner's sentence is no error of a tool's. A count of none is no member of it.
        Assert.Equal(2, digest["errors"]!.GetValue<int>());
        Assert.False(digest.ContainsKey("warnings"));

        var first = digest["first"]!.AsObject();

        Assert.Equal(
            ("msbuild", "CS0103", "src/Program.cs", 12, 35, "The name 'x' does not exist in the current context"),
            (first["tool"]!.GetValue<string>(), first["code"]!.GetValue<string>(), first["file"]!.GetValue<string>(), first["line"]!.GetValue<int>(), first["column"]!.GetValue<int>(), first["message"]!.GetValue<string>()));
        Assert.Equal([5, 5], first["log"]!.AsArray().Select(line => line!.GetValue<int>()));
        Assert.StartsWith("2026-11-23T00:40:01.0000000Z ##[error]/home/runner/work/app/app/src/Program.cs(12,35): error CS0103", kept[4], StringComparison.Ordinal);

        Assert.Equal("d1", first["item"]!.GetValue<string>());
        Assert.Equal(
            ["d2 error github-actions src/app.ts(4): Lint: Missing semicolon", "u1 unparsed Process completed with exit code 1."],
            digest["items"]!.AsArray().Select(row => $"{row!["id"]!.GetValue<string>()} {row["kind"]!.GetValue<string>()} {row["said"]!.GetValue<string>()}"));
        Assert.Equal([6, 6], digest["items"]![0]!["log"]!.AsArray().Select(line => line!.GetValue<int>()));

        // The engine's own reading of the red check is the typed digest, whatever the entry hands its reader.
        Assert.StartsWith("msbuild CS0103 src/Program.cs(12,35)", Assert.Single(result.RedDigests)!.FirstSaid(), StringComparison.Ordinal);

        // The typed errors stand, and the line no parser held is said in the digest alone - never the raw page, nor the line
        // again beside it.
        Assert.Empty(red["failing"]!.AsArray());
        Assert.Empty(JsonSchemaSubset.Problems(JsonNode.Parse(WorkflowStepTypes.Find("ci-wait")!.Output!)!, result.Output));
    }

    /// <summary>
    /// A red job whose log costs a model less than its digest's root is handed the whole log alone - every line in failing,
    /// numbered as its pages number it, and no digest - while its first error stays the engine's. Red where the job's lines
    /// go unnumbered, or its log is not weighed (CiWaitStepRunner's WholeLog.OfText). Its error is cc's: a job's log names no
    /// toolchain, so which of gcc and clang printed it is not known (PhaseParsers.ForCi).
    /// </summary>
    [Fact]
    public async Task ARedJobOfAShortLog_IsHandedItsWholeLogAlone_EveryLineByItsNumber()
    {
        var (harness, repository) = await RepositoryAsync();
        string[] lines = ["2026-11-23T00:40:01.0000000Z a.c:1:2: error: x undeclared", "2026-11-23T00:40:02.0000000Z make: *** [all] Error 1"];
        var job = new CiCheck("build", CiCheckState.Red, "failure", "https://ci/build", 7, 70, null) { CheckRunId = 70, Repository = "app" };
        var checks = Substitute.For<ICiChecksService>();
        checks.WaitAsync(Arg.Any<string>(), Arg.Any<CiChecksRequest>(), Arg.Any<CancellationToken>()).Returns(
            new CiChecksReading("c1", CiChecksFound.Red, [job], [new CiRedCheck(job, "build", "Pipeline", "Build", null, false, string.Join('\n', lines) + "\n", null)]));

        var result = await Runner(harness, checks).RunAsync(Run(new WorkflowStep { Name = "wait", Type = "ci-wait", Commit = "c1" }, repository.Path), Token);

        var red = Assert.Single(result.Output!["red"]!.AsArray())!;

        Assert.Equal([TextPages.Numbered(1, lines[0]), TextPages.Numbered(2, lines[1])], red["failing"]!.AsArray().Select(line => line!.GetValue<string>()));
        Assert.Null(red["digest"]);
        Assert.Equal("cc a.c(1,2): x undeclared", Assert.Single(result.RedDigests)!.FirstSaid());

        // What a conversation whose policy keeps it from the log is told of it is kept by the entry's id, which the entry says
        // nowhere: the page with the root, as an entry with no log to read gives them, and the digest whole.
        Assert.Null(red["read"]);

        var directory = OrchestratorLayout.Of(new HarnessLayout(repository.Path, repository.Path), "r1").InstanceDirectory("wait", null);
        var place = LegRedEntry.KeptBeside(directory, LegRedEntry.IdOf(red.AsObject(), "wait")!);
        var logless = LegRedEntry.ReadLogless(harness.FileSystem, place)!;

        Assert.Equal([TextPages.Numbered(1, lines[0]), TextPages.Numbered(2, lines[1])], logless.Lines);
        Assert.Equal("a.c", logless.Digest!["first"]!["file"]!.GetValue<string>());
        Assert.Equal("cc a.c(1,2): x undeclared", DigestKept.Read(harness.FileSystem, place)!.FirstSaid());
    }

    /// <summary>
    /// A red check no workflow run made has no log, and is its annotations alone: one with a place a diagnostic, one with
    /// none a sentence said among the lines no parser held. Its digest is kept whole in the step's directory beside the id
    /// its entry carries, so what the root's row leaves to its item - the annotation's details - is read there; two checks of
    /// one name each keep their own, and an attempt after it keeps none of its. Red where the digest is kept nowhere, or by
    /// the check's name alone (CiWaitStepRunner).
    /// </summary>
    [Fact]
    public async Task ARedCheckWithNoLog_IsDigestedFromItsAnnotationsAlone()
    {
        var (harness, repository) = await RepositoryAsync();
        var app = new CiCheck("coverage", CiCheckState.Red, "failure", "https://checks/coverage", null, null, null) { CheckRunId = 90, Annotations = 2 };
        var checks = Substitute.For<ICiChecksService>();
        checks.WaitAsync(Arg.Any<string>(), Arg.Any<CiChecksRequest>(), Arg.Any<CancellationToken>()).Returns(
            new CiChecksReading("c1", CiChecksFound.Red, [app], [new CiRedCheck(app, null, null, null, null, false, null, null)
            {
                Annotations = [new("src/Rates.cs", 30, 41, null, null, "warning", null, "These lines are not covered", "11 lines"), new(null, null, null, null, null, "failure", null, "Coverage fell below 80%", null)],
            }]));

        var result = await Runner(harness, checks).RunAsync(Run(new WorkflowStep { Name = "wait", Type = "ci-wait", Commit = "c1" }, repository.Path), Token);

        var entry = Assert.Single(result.Output!["red"]!.AsArray())!;
        var digest = entry["digest"]!.AsObject();
        var directory = OrchestratorLayout.Of(new HarnessLayout(repository.Path, repository.Path), "r1").InstanceDirectory("wait", null);
        var id = entry["read"]!.GetValue<string>();

        Assert.Equal(KeptResults.EntryId("wait", "coverage\nhttps://checks/coverage"), id);
        Assert.Contains("11 lines", DigestKept.Read(harness.FileSystem, LegRedEntry.KeptBeside(directory, id))!.Item("d1")!.ToJsonString(), StringComparison.Ordinal);

        Assert.Equal(1, digest["warnings"]!.GetValue<int>());
        Assert.False(digest.ContainsKey("errors"));
        Assert.False(digest.ContainsKey("first"));
        Assert.Equal([("d1", "warning"), ("u1", "unparsed")], digest["items"]!.AsArray().Select(row => (row!["id"]!.GetValue<string>(), row["kind"]!.GetValue<string>())));
        Assert.Contains("src/Rates.cs", digest["items"]![0]!["said"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal("Coverage fell below 80%", digest["items"]![1]!["said"]!.GetValue<string>());
        Assert.Empty(JsonSchemaSubset.Problems(JsonNode.Parse(WorkflowStepTypes.Find("ci-wait")!.Output!)!, result.Output));

        // The next attempt finds two other checks red, of one name.
        CiRedCheck Other(string url, string message)
            => new(app with { Url = url }, null, null, null, null, false, null, null) { Annotations = [new("src/Rates.cs", 1, 1, null, null, "failure", null, message, null)] };

        checks.WaitAsync(Arg.Any<string>(), Arg.Any<CiChecksRequest>(), Arg.Any<CancellationToken>()).Returns(
            new CiChecksReading("c1", CiChecksFound.Red, [app], [Other("https://checks/1", "one"), Other("https://checks/2", "two")]));

        var next = await Runner(harness, checks).RunAsync(Run(new WorkflowStep { Name = "wait", Type = "ci-wait", Commit = "c1" }, repository.Path), Token);

        Assert.Equal(
            ["one", "two"],
            next.Output!["red"]!.AsArray().Select(red => DigestKept.Read(harness.FileSystem, LegRedEntry.KeptBeside(directory, red!["read"]!.GetValue<string>()))!.Item("d1")!["message"]!.GetValue<string>()));
        Assert.Null(DigestKept.Read(harness.FileSystem, LegRedEntry.KeptBeside(directory, id)));
    }

    /// <summary>
    /// Rows or paths given as an expression the engine handed nothing for are its own fault (70) - never read as naming
    /// nothing, which would judge nothing and pass.
    /// </summary>
    [Fact]
    public async Task AnExpressionTheEngineHandedNothingFor_IsItsOwnFault()
    {
        var (harness, repository) = await RepositoryAsync();
        var balance = Substitute.For<IAnchorBalanceService>();
        balance.CheckAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(Balance());
        var citations = Substitute.For<IAnchorCitationService>();
        citations.CheckAsync(Arg.Any<string>(), Arg.Any<AnchorCitationSubject>(), Arg.Any<CancellationToken>())
            .Returns(new AnchorCitationReport(AnchorCitationSubject.CurrentTree, "the tree", ["src"], 1, 0, 0, []));
        var rows = new WorkflowStep { Name = "balance", Type = "anchor-balance", Rows = new FlowList([], "fold.rows") };
        var paths = new WorkflowStep { Name = "cites", Type = "anchor-citations", AnchorPaths = new FlowList([], "fold.paths") };

        var unread = await Assert.ThrowsAsync<HarnessException>(
            () => new AnchorBalanceStepRunner(harness.ContextLoader, harness.Platform, balance).RunAsync(Run(rows, repository.Path), Token));
        var notNames = await Assert.ThrowsAsync<HarnessException>(
            () => new AnchorCitationsStepRunner(harness.ContextLoader, harness.Platform, citations).RunAsync(
                Run(paths, repository.Path, read: new Dictionary<string, FlowValue> { ["paths"] = FlowValue.Of(new JsonArray(1, 2)) }),
                Token));

        Assert.Equal((HarnessExit.InternalError, "'balance' was handed no names its rows read where it started"), (unread.ExitCode, unread.Message));
        Assert.Equal((HarnessExit.InternalError, "'cites' was handed no names its paths read where it started"), (notNames.ExitCode, notNames.Message));
    }

    /// <summary>
    /// A record a builder's answer gives whose cells pinned do not read as a count - a stored answer changed by hand, for
    /// the schema at the door holds every count by the same rule - is a problem of that answer, in the words the check's
    /// own run refuses it in, so the builder is sent back for it at the answer, never let through as though the check
    /// could not judge now; and the check's own run refuses it, naming its judgement as what is not made of it - every
    /// count of the record that does not read, each its own sentence in the record's order, never the first alone, so none
    /// is found only by a run after it, and none of a class whose count reads. Red where the answer's judgement swallows
    /// the count's refusal, the refusal names another making, or the run names only the first count.
    /// </summary>
    [Fact]
    public async Task ARecordWhoseCellsPinnedDoNotRead_IsAProblemOfTheAnswer_AndTheChecksOwnRunRefusesIt()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("builder");
        var entry = Entry("c-rate", home: "src/Home.cs", sites: [], searches: [], neighbours: [], tests: [], axes: [], claim: "The rate holds over every form");
        entry["universe"]!["cellsPinned"] = -1;
        var counted = Entry("c-span", home: "src/Span.cs", sites: [], searches: [], neighbours: [], tests: [], axes: [], claim: "The span holds over every form");
        var worded = Entry("c-mode", home: "src/Mode.cs", sites: [], searches: [], neighbours: [], tests: [], axes: [], claim: "The mode holds over every form");
        worded["universe"]!["cellsPinned"] = "many";
        var judging = new ClassClosureStepRunner(
            kit.Harness.ContextLoader,
            kit.Harness.Platform,
            kit.Harness.OrchestrationStore,
            kit.Harness.FileSystem,
            Substitute.For<DssHarness.Core.Orchestration.IAgentService>(),
            Substitute.For<DssHarness.Core.Codebase.ICodebaseGraphService>(),
            kit.Harness.GitClient,
            new DssHarness.Core.Mutations.ArmListingReader(SyncKit.Service(kit.Harness), kit.Harness.FileSystem, kit.Harness.Platform), new TestIsolation());
        var run = Run(
            new WorkflowStep { Name = "class-closure", Type = "class-closure", In = "item-agent", Base = "HEAD" },
            kit.Main,
            read: new Dictionary<string, FlowValue>
            {
                ["classes"] = FlowValue.Of(new JsonArray(
                    Class("c-rate", home: "src/Home.cs", symbol: "Home"),
                    Class("c-span", home: "src/Span.cs", symbol: "Home"),
                    Class("c-mode", home: "src/Mode.cs", symbol: "Home"))),
                ["record"] = FlowValue.Of(new JsonArray(entry, counted, worded)),
            },
            worksIn: "builder",
            instance: "rounds#1.items[0].class-closure",
            run: OrchestrationKit.Orchestrator);
        const string Negative = "What 'rounds#1.items[0].class-closure' reads as its record counts -1 at '$[0].universe.cellsPinned', no whole number of none or more, and a record is never guessed at: the judgement of 'rounds#1.items[0].class-closure' is not made of it.";
        const string Worded = "What 'rounds#1.items[0].class-closure' reads as its record counts \"many\" at '$[2].universe.cellsPinned', no whole number of none or more, and a record is never guessed at: the judgement of 'rounds#1.items[0].class-closure' is not made of it.";

        Assert.Equal([Negative, Worded], await judging.AnswerProblemsAsync(run, Token));

        var refused = await Assert.ThrowsAsync<HarnessException>(() => judging.RunAsync(run, Token));

        Assert.Equal((HarnessExit.Refused, $"{Negative} {Worded}"), (refused.ExitCode, refused.Message));
    }

    /// <summary>What an anchor check answered: whether it passed, and each finding's line, joined by " | ".</summary>
    /// <summary>
    /// The <c>class-closure</c> check judges the builder's record against the classes the plan declares, the item's
    /// stored streams and the agent's worktree, with no model: a search cited that no call of the streams made, a
    /// neighbour measured by no measure call, a deleted site that still declares its symbol, a site that reads its home
    /// where the agent changed nothing, a pin that names a test the worktree does not declare, a claim that names no
    /// axis, and a class with no entry at all - each a problem the fold waits behind, exit 1. A record that holds all of
    /// it passes, its touches stated. The builder's answer judged at the answer itself, before the check runs, meets the
    /// very same problems, by the one judgement both make.
    /// </summary>
    [Fact]
    public async Task TheClassClosureCheck_JudgesTheRecordAgainstTheClassesTheStreamsAndTheTree()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("builder");
        var layout = kit.Layout;

        // The home still declares its symbol in the worktree (text, for the run made no graph), and the pin's one test
        // is named there too - the second is not.
        Directory.CreateDirectory(Path.Combine(worktree, "src"));
        File.WriteAllText(Path.Combine(worktree, "src", "Home.cs"), "class Home { public int Plan() => 1; } // tests: PlanTest, OtherTest\n");
        File.WriteAllText(Path.Combine(worktree, "src", "Old.cs"), "class Old { public void Site() { } }\n");

        // One search made as a call of the stored stream, its input holding its query; one measurement by the measure
        // tool; and a search and a measurement the record cites that no call made.
        WriteStream(
            kit.Harness,
            layout,
            "builder",
            [
                new DssHarness.Core.Agents.ToolCallStarted("call-1", "graph", DssHarness.Core.Agents.AgentToolRunner.Harness),
                new DssHarness.Core.Agents.ToolCallFinished("call-1", Ok: true, TimeSpan.Zero, """{"query":"turnover:","operation":"find"}""", "found 3"),
                new DssHarness.Core.Agents.ToolCallStarted("call-2", "measure", DssHarness.Core.Agents.AgentToolRunner.Harness),
                new DssHarness.Core.Agents.ToolCallFinished("call-2", Ok: true, TimeSpan.Zero, """{"leg":"windows","cell":"turnover:x"}""", "passed"),
            ]);
        WriteMeasure(layout, "builder", "impl-1", "call-2", "turnover:x", Measured("passed"));

        var sync = SyncKit.Service(kit.Harness);
        var agents = Substitute.For<DssHarness.Core.Orchestration.IAgentService>();
        agents.FoldAsync(Arg.Any<DssHarness.Core.Orchestration.FoldAgentRequest>(), Arg.Any<CancellationToken>())
            .Returns(DssHarness.Core.Application.UseCaseResult<DssHarness.Core.Orchestration.AgentVerbFacts>.From(
                new CommandOutcome(HarnessExit.Success, "dry run") { Facts = new DssHarness.Core.Orchestration.AgentVerbFacts(0, "dry run", false, null, null, [], [], []) { Planned = new DssHarness.Core.Orchestration.AgentPlanned([], [], [], [], null) { Written = ["src/Home.cs"] } } }));
        var graphs = Substitute.For<DssHarness.Core.Codebase.ICodebaseGraphService>();
        var judging = new ClassClosureStepRunner(
            kit.Harness.ContextLoader,
            kit.Harness.Platform,
            kit.Harness.OrchestrationStore,
            kit.Harness.FileSystem,
            agents,
            graphs,
            kit.Harness.GitClient,
            new DssHarness.Core.Mutations.ArmListingReader(sync, kit.Harness.FileSystem, kit.Harness.Platform), new TestIsolation());
        var wrong = Run(
            new WorkflowStep { Name = "class-closure", Type = "class-closure", In = "item-agent", Base = "HEAD" },
            kit.Main,
            read: new Dictionary<string, FlowValue>
            {
                ["classes"] = FlowValue.Of(new JsonArray(Class("c-rate", home: "src/Home.cs", symbol: "Home", site: "src/Old.cs"))),
                ["record"] = FlowValue.Of(new JsonArray(
                    Entry(
                        "c-rate",
                        home: "src/Home.cs",
                        sites: [("src/Old.cs", "Old", "deleted"), ("src/MadeUp.cs", "Made", "reads-home")],
                        searches: [("the turnover", "turnover:", "call-1"), ("the references", "Home", "call-9")],
                        neighbours: [("turnover:x", "call-2", "passed", "")],
                        tests: ["PlanTest", "NopeTest"],
                        axes: ["formats"],
                        claim: "The rate holds over every form"))),
            },
            worksIn: "builder",
            instance: "rounds#1.items[0].class-closure",
            run: OrchestrationKit.Orchestrator);

        var result = await judging.RunAsync(wrong, Token);
        IReadOnlyList<string> expected =
        [
            "class 'c-rate': the site 'src/Old.cs' is deleted, but whether it still declares 'Old' cannot be told: the run holds no codebase graph of its worktree, and its text holds 'Old'",
            "class 'c-rate': the site 'src/MadeUp.cs' reads its home, but the agent changed nothing at it",
            "class 'c-rate': the search for 'the references' cites the call 'call-9', which is not a tool call of this item's stored streams",
            "class 'c-rate': the test 'NopeTest' of the pin is told by no run of the tree as it is, and neither the codebase graph nor a file read holds its name: write it whole, as the leg's reports or list_tests give it, and run it once with measure on the tree as it is",
            "class 'c-rate': the claim does not name the axis 'formats'",
        ];

        Assert.False(result.Output!["passed"]!.GetValue<bool>());
        Assert.Equal(ClassClosureExit.Findings, result.Exit);
        Assert.Equal(expected, [.. result.Output["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())]);

        // The builder's answer, judged at the answer itself, meets the very problems the check would, but the pin's test nothing
        // told yet: it waits on the run's own tests.
        Assert.Equal(expected.Where(problem => !problem.Contains("of the pin", StringComparison.Ordinal)), await judging.AnswerProblemsAsync(wrong, Token));
        Assert.Empty(result.Output["hotspots"]!.AsArray());
        Assert.Equal("src/Home.cs", result.Output["touches"]!.AsArray()[0]!["path"]!.GetValue<string>());

        // The record complete - every planned site accounted for, the searches made, the pin declared, the claim naming
        // the universe - passes, its touches stated and nothing hot.
        var passing = await new ClassClosureStepRunner(
            kit.Harness.ContextLoader,
            kit.Harness.Platform,
            kit.Harness.OrchestrationStore,
            kit.Harness.FileSystem,
            agents,
            graphs,
            kit.Harness.GitClient,
            new DssHarness.Core.Mutations.ArmListingReader(sync, kit.Harness.FileSystem, kit.Harness.Platform), new TestIsolation()).RunAsync(
            Run(
                new WorkflowStep { Name = "class-closure", Type = "class-closure", In = "item-agent", Base = "HEAD" },
                kit.Main,
                read: new Dictionary<string, FlowValue>
                {
                    ["classes"] = FlowValue.Of(new JsonArray(Class("c-rate", home: "src/Home.cs", symbol: "Home", site: "src/Old.cs"))),
                    ["record"] = FlowValue.Of(new JsonArray(
                        Entry(
                            "c-rate",
                            home: "src/Home.cs",
                            sites: [("src/Old.cs", "Old", "deleted"), ("src/Home.cs", "Home", "home")],
                            searches: [("the turnover", "turnover:", "call-1")],
                            neighbours: [("turnover:x", "call-2", "passed", "")],
                            tests: ["PlanTest"],
                            axes: ["formats"],
                            claim: "The rate holds over all formats"))),
                },
                worksIn: "builder",
                instance: "rounds#1.items[0].class-closure",
                run: OrchestrationKit.Orchestrator),
            Token);

        // The file of the site deleted above still holds its symbol in the worktree, so the complete record still fails on it,
        // and on it alone - the deleted file's text has to go for the record to pass; here it does.
        Assert.False(passing.Output!["passed"]!.GetValue<bool>());
        Assert.Equal(ClassClosureExit.Findings, passing.Exit);
        Assert.Equal(
            ["class 'c-rate': the site 'src/Old.cs' is deleted, but whether it still declares 'Old' cannot be told: the run holds no codebase graph of its worktree, and its text holds 'Old'"],
            [.. passing.Output["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())]);

        File.Delete(Path.Combine(worktree, "src", "Old.cs"));

        var passed = await new ClassClosureStepRunner(
            kit.Harness.ContextLoader,
            kit.Harness.Platform,
            kit.Harness.OrchestrationStore,
            kit.Harness.FileSystem,
            agents,
            graphs,
            kit.Harness.GitClient,
            new DssHarness.Core.Mutations.ArmListingReader(sync, kit.Harness.FileSystem, kit.Harness.Platform), new TestIsolation()).RunAsync(
            Run(
                new WorkflowStep { Name = "class-closure", Type = "class-closure", In = "item-agent", Base = "HEAD" },
                kit.Main,
                read: new Dictionary<string, FlowValue>
                {
                    ["classes"] = FlowValue.Of(new JsonArray(Class("c-rate", home: "src/Home.cs", symbol: "Home", site: "src/Old.cs"))),
                    ["record"] = FlowValue.Of(new JsonArray(
                        Entry(
                            "c-rate",
                            home: "src/Home.cs",
                            sites: [("src/Old.cs", "Old", "deleted"), ("src/Home.cs", "Home", "home")],
                            searches: [("the turnover", "turnover:", "call-1")],
                            neighbours: [("turnover:x", "call-2", "passed", "")],
                            tests: ["PlanTest"],
                            axes: ["formats"],
                            claim: "The rate holds over all formats"))),
                },
                worksIn: "builder",
                instance: "rounds#1.items[0].class-closure",
                run: OrchestrationKit.Orchestrator),
            Token);

        Assert.True(passed.Output!["passed"]!.GetValue<bool>());
        Assert.True(passed.Passed);
        Assert.Equal(HarnessExit.Success, passed.Exit);
    }

    /// <summary>
    /// The home's touches are counted since the base, the item's own commits left out - the fold ledger attributes them
    /// to instances of one item, so the commit the instance that does the item's work again made is its own as much as
    /// the first one's - so a rework of the item's own class after its first send-back is never a second hand, and
    /// another item's commit is. Where the record carries no home audit and the home was touched by other work, the
    /// check fails as a home audit (exit 2), its repair <c>home-audit</c> and not a closing of the record - which the
    /// builder's answer, judged at the answer itself, is not held to: the audit is asked for the run's history of the home,
    /// the check's own moment's.
    /// </summary>
    [Fact]
    public async Task TheClassClosureCheck_CountsAHomeSTouches_LeavingOutTheItemsOwnCommits()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await HomedAgentAsync(kit);
        var layout = kit.Layout;
        var baseCommit = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;

        // Another item's commit touches the home; the item's own fold, committed, touches it again.
        Directory.CreateDirectory(Path.Combine(kit.Main, "src"));
        File.WriteAllText(Path.Combine(kit.Main, "src", "Home.cs"), "one\n");
        await kit.Harness.CommitAllAsync(kit.Main, "another item", Token);
        var other = await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token);
        File.WriteAllText(Path.Combine(kit.Main, "src", "Home.cs"), "two\n");
        await kit.Harness.CommitAllAsync(kit.Main, "the item's own", Token);
        var own = await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token);

        kit.Harness.OrchestrationStore.UpdateFolds(layout, _ => new FlowFoldChange(
            Folds: [new FlowFoldEntry("f1", "rounds#1.items[0].fold", 1, "fold", "builder", FlowFoldEntry.Intended, DateTimeOffset.UtcNow, [new FlowFoldPath("src/Home.cs", "written", null)], [])],
            Commits: [new FlowCommitEntry("c1", "rounds#1.items[0].checkpoint", 1, FlowCommitEntry.Committed, null, [new FlowCommitPath("src/Home.cs", null)], ["f1"], DateTimeOffset.UtcNow, DateTimeOffset.UtcNow) { Sha = own }]));

        var sync = SyncKit.Service(kit.Harness);
        var agents = Substitute.For<DssHarness.Core.Orchestration.IAgentService>();
        agents.FoldAsync(Arg.Any<DssHarness.Core.Orchestration.FoldAgentRequest>(), Arg.Any<CancellationToken>())
            .Returns(DssHarness.Core.Application.UseCaseResult<DssHarness.Core.Orchestration.AgentVerbFacts>.From(
                new CommandOutcome(HarnessExit.Success, "dry run") { Facts = new DssHarness.Core.Orchestration.AgentVerbFacts(0, "dry run", false, null, null, [], [], []) { Planned = new DssHarness.Core.Orchestration.AgentPlanned([], [], [], [], null) } }));
        var graphs = Substitute.For<DssHarness.Core.Codebase.ICodebaseGraphService>();

        var result = await ClosureAsync(kit, agents, graphs, baseCommit);

        Assert.False(result.Output!["passed"]!.GetValue<bool>());
        Assert.Equal(ClassClosureExit.HomeAudit, result.Exit);
        Assert.Equal(
            ["class 'c-rate': home touched once in this run by other work"],
            [.. result.Output["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())]);
        Assert.Empty(await AnsweredAsync(kit, agents, graphs, baseCommit));
        var touch = result.Output["touches"]!.AsArray().Single();
        Assert.Equal(("src/Home.cs", 1, 2), (touch!["path"]!.GetValue<string>(), touch["byOthers"]!.GetValue<int>(), touch["all"]!.GetValue<int>()));

        // The record that carries its home audit passes: the audit is what the touches asked for.
        var audited = await ClosureAsync(kit, agents, graphs, baseCommit, homeAudit: true);

        Assert.True(audited.Output!["passed"]!.GetValue<bool>());

        // The item's work done again by the instance that carries it: its fold, committed, touches the home once more.
        File.WriteAllText(Path.Combine(kit.Main, "src", "Home.cs"), "three\n");
        await kit.Harness.CommitAllAsync(kit.Main, "the item's own, done again", Token);
        var again = await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token);
        kit.Harness.OrchestrationStore.UpdateFolds(layout, _ => new FlowFoldChange(
            Folds: [new FlowFoldEntry("f2", "rounds#1.items+2[0].fold", 1, "fold", "builder", FlowFoldEntry.Intended, DateTimeOffset.UtcNow, [new FlowFoldPath("src/Home.cs", "written", null)], [])],
            Commits: [new FlowCommitEntry("c2", "rounds#1.items+2[0].checkpoint", 1, FlowCommitEntry.Committed, null, [new FlowCommitPath("src/Home.cs", null)], ["f2"], DateTimeOffset.UtcNow, DateTimeOffset.UtcNow) { Sha = again }]));

        // The group is opened again: its first item does the first one's work again, so that one's commit is its own. Its
        // other may be doing the second's again, and what may be another item's work counts as other work.
        var opened = new FlowStepRecord("rounds#1.items+2", "rounds.items", Group: true, nameof(FlowInstanceState.Running), 1, 2, [], [], InPlaceOf: "rounds#1.items");
        kit.Harness.OrchestrationStore.WriteFlow(
            layout,
            new FlowFile(
                2,
                OrchestrationKit.Orchestrator,
                "flow",
                "digest",
                new Dictionary<string, string>(),
                nameof(FlowRunStatus.Running),
                new FlowBudgetRecord(0, 0, 0),
                0,
                [
                    ItemSteps.Group("rounds#1.items[0]", "one"),
                    ItemSteps.Group("rounds#1.items[1]", "two"),
                    ItemSteps.Working("rounds#1.items[1].implement", "a2") with { StartedAt = DateTimeOffset.UtcNow },
                    opened,
                    ItemSteps.Group("rounds#1.items+2[0]", "one", carriesOn: "rounds#1.items[0]"),
                    ItemSteps.Group("rounds#1.items+2[1]", "three"),
                ],
                [],
                DateTimeOffset.UtcNow));

        async Task<int> ByOthersAsync(string item)
            => (await ClosureAsync(kit, agents, graphs, baseCommit, homeAudit: true, instance: $"{item}.class-closure")).Output!["touches"]!.AsArray().Single()!["byOthers"]!.GetValue<int>();

        Assert.Equal((1, 1, 3, 3), (
            await ByOthersAsync("rounds#1.items[0]"),
            await ByOthersAsync("rounds#1.items+2[0]"),
            await ByOthersAsync("rounds#1.items[1]"),
            await ByOthersAsync("rounds#1.items+2[1]")));

        kit.Harness.OrchestrationStore.UpdateFolds(layout, ledger => new FlowFoldChange(Folds: [ledger.Folds[0] with { Instance = "rounds#1.items[1].fold" }, ledger.Folds[1]]));

        Assert.Equal((2, 2, 2, 3), (
            await ByOthersAsync("rounds#1.items[0]"),
            await ByOthersAsync("rounds#1.items+2[0]"),
            await ByOthersAsync("rounds#1.items[1]"),
            await ByOthersAsync("rounds#1.items+2[1]")));

        // Outside every forEach a step is an item of itself: a fold no forEach holds is another step's work, never the
        // check's own, so every commit is other work's.
        kit.Harness.OrchestrationStore.UpdateFolds(layout, ledger => new FlowFoldChange(Folds: [ledger.Folds[0] with { Instance = "notes-fold" }, ledger.Folds[1] with { Instance = "notes-fold" }]));

        var outside = await ClosureAsync(kit, agents, graphs, baseCommit, instance: "class-closure");
        var counted = outside.Output!["touches"]!.AsArray().Single();

        Assert.Equal(("src/Home.cs", 3, 3), (counted!["path"]!.GetValue<string>(), counted["byOthers"]!.GetValue<int>(), counted["all"]!.GetValue<int>()));

        return;

        async Task<FlowStepResult> ClosureAsync(OrchestrationKit kit, DssHarness.Core.Orchestration.IAgentService agents, DssHarness.Core.Codebase.ICodebaseGraphService graphs, string from, bool homeAudit = false, string instance = "rounds#1.items[0].class-closure")
        {
            await WriteStreamAsync();
            return await Judging(kit, agents, graphs).RunAsync(ClosureRun(kit, from, homeAudit, instance), Token);
        }

        // The same record, judged at the builder's answer rather than by the check's own run.
        async Task<IReadOnlyList<string>> AnsweredAsync(OrchestrationKit kit, DssHarness.Core.Orchestration.IAgentService agents, DssHarness.Core.Codebase.ICodebaseGraphService graphs, string from)
        {
            await WriteStreamAsync();
            return await Judging(kit, agents, graphs).AnswerProblemsAsync(ClosureRun(kit, from, homeAudit: false, "rounds#1.items[0].class-closure"), Token);
        }

        ClassClosureStepRunner Judging(OrchestrationKit kit, DssHarness.Core.Orchestration.IAgentService agents, DssHarness.Core.Codebase.ICodebaseGraphService graphs)
            => new(
                kit.Harness.ContextLoader,
                kit.Harness.Platform,
                kit.Harness.OrchestrationStore,
                kit.Harness.FileSystem,
                agents,
                graphs,
                kit.Harness.GitClient,
                new DssHarness.Core.Mutations.ArmListingReader(sync, kit.Harness.FileSystem, kit.Harness.Platform), new TestIsolation());

        FlowStepRun ClosureRun(OrchestrationKit kit, string from, bool homeAudit, string instance)
        {
            var entry = Entry("c-rate", home: "src/Home.cs", sites: [("src/Home.cs", "Home", "home")], searches: [("the data", "query", "call-1")], neighbours: [], tests: [], axes: ["formats"], claim: "The rate holds over all formats");
            var record = new JsonArray(entry);

            if (homeAudit)
            {
                entry["homeAudit"] = new JsonObject { ["consolidated"] = new JsonArray("the rate"), ["invariants"] = new JsonArray("one place"), ["structural"] = new JsonArray("Home holds it") };
            }

            return Run(
                new WorkflowStep { Name = "class-closure", Type = "class-closure", In = "item-agent", Base = from },
                kit.Main,
                read: new Dictionary<string, FlowValue>
                {
                    ["classes"] = FlowValue.Of(new JsonArray(Class("c-rate", home: "src/Home.cs", symbol: "Home"))),
                    ["record"] = FlowValue.Of(record),
                },
                worksIn: "builder",
                instance: instance,
                run: OrchestrationKit.Orchestrator);
        }

        async Task WriteStreamAsync()
        {
            Directory.CreateDirectory(layout.AgentStepDirectory("builder", "impl-1"));
            await File.WriteAllTextAsync(
                Path.Combine(layout.AgentStepDirectory("builder", "impl-1"), DssHarness.Core.Agents.StoredStream.FileName),
                string.Join("\n",
                    System.Text.Json.JsonSerializer.SerializeToNode(new DssHarness.Core.Agents.ToolCallStarted("call-1", "graph", DssHarness.Core.Agents.AgentToolRunner.Harness), typeof(DssHarness.Core.Agents.AgentEvent), DssHarness.Core.FileSystem.JsonStateFile.LineOptions)!.ToJsonString(DssHarness.Core.FileSystem.JsonStateFile.LineOptions),
                    System.Text.Json.JsonSerializer.SerializeToNode(new DssHarness.Core.Agents.ToolCallFinished("call-1", Ok: true, TimeSpan.Zero, """{"query":"query"}""", "found"), typeof(DssHarness.Core.Agents.AgentEvent), DssHarness.Core.FileSystem.JsonStateFile.LineOptions)!.ToJsonString(DssHarness.Core.FileSystem.JsonStateFile.LineOptions)) + "\n");
        }
    }

    /// <summary>
    /// The check reads the calls of every client's stored stream as that client writes them, by the one reading of a
    /// stream's calls: a turn that started two calls before either was answered is paired by the calls' ids, never by the
    /// order the answers came in; a call Claude Code made of the engine's tool server, stored as
    /// <c>mcp__dssharness__measure</c>, is the runtime's <c>measure</c>; and a query is looked for in what the model wrote,
    /// never in the input's JSON text, where a backslash is escaped and Claude Code escapes <c>&lt;</c> and <c>&amp;</c>.
    /// The dry weighing it reads is asked as a run's.
    /// </summary>
    [Fact]
    public async Task TheClassClosureCheck_ReadsEveryClientsCalls_ByTheirIds_AsTheRuntimeNamesThem_AsTheModelWroteThem()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await HomedAgentAsync(kit);

        // As Claude Code stores a call's input: the model's JSON written again, every character its encoder escapes escaped.
        var asked = System.Text.Json.Nodes.JsonNode.Parse("""{"pattern":"class\\s+Rate","glob":"IReadOnlyList<string> && more"}""")!.ToJsonString();
        Assert.Contains("\\u003C", asked, StringComparison.Ordinal);

        WriteStream(
            kit.Harness,
            kit.Layout,
            "builder",
            [
                new DssHarness.Core.Agents.ToolCallStarted("toolu_1", "Grep", DssHarness.Core.Agents.AgentToolRunner.ClaudeCode),
                new DssHarness.Core.Agents.ToolCallStarted("toolu_2", "mcp__dssharness__measure", DssHarness.Core.Agents.AgentToolRunner.Harness),
                new DssHarness.Core.Agents.ToolCallFinished("toolu_1", Ok: true, TimeSpan.Zero, asked, "src/Rate.cs"),
                new DssHarness.Core.Agents.ToolCallFinished("toolu_2", Ok: true, TimeSpan.Zero, """{"leg":"windows","cell":"rate:x"}""", "passed"),
            ]);
        WriteMeasure(kit.Layout, "builder", "impl-1", "toolu_2", "rate:x", Measured("passed"));

        var agents = Weighing("src/Home.cs");
        var result = await Closure(kit, agents).RunAsync(
            ClosureRun(
                kit,
                Class("c-rate", home: "src/Home.cs", symbol: "Home"),
                Entry(
                    "c-rate",
                    home: "src/Home.cs",
                    sites: [("src/Home.cs", "Home", "home")],
                    searches: [("the rate's declarations", "class\\s+Rate", "toolu_1"), ("the rate's readers", "IReadOnlyList<string> && more", "toolu_1")],
                    neighbours: [("rate:x", "toolu_2", "passed", "")],
                    tests: [],
                    axes: ["formats"],
                    claim: "The rate holds over all formats")),
            Token);

        Assert.Empty(result.Output!["problems"]!.AsArray());
        Assert.True(result.Passed);
        Assert.Equal(HarnessExit.Success, result.Exit);
        _ = await agents.Received(1).FoldAsync(Arg.Is<DssHarness.Core.Orchestration.FoldAgentRequest>(request => request.ByRun && !request.Apply), Arg.Any<CancellationToken>());

        // A call cited for a measurement that is no measure call is refused; what a search says it asked is the call's own to say.
        var wrong = await Closure(kit, agents).RunAsync(
            ClosureRun(
                kit,
                Class("c-rate", home: "src/Home.cs", symbol: "Home"),
                Entry(
                    "c-rate",
                    home: "src/Home.cs",
                    sites: [("src/Home.cs", "Home", "home")],
                    searches: [("the rate's writers", "class Rate", "toolu_1")],
                    neighbours: [("rate:x", "toolu_1", "passed", "")],
                    tests: [],
                    axes: ["formats"],
                    claim: "The rate holds over all formats")),
            Token);

        Assert.Equal(
            [
                "class 'c-rate': the neighbour 'rate:x' is measured by the call 'toolu_1', which is not a measure call of this item's stored streams",
            ],
            [.. wrong.Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())]);
    }

    /// <summary>
    /// A site that reads its home is among the paths the agent changed where the run's ledger says one of the agent's
    /// earlier folds changed it, though the fold no longer writes it - the main tree holds it as the agent does once it is
    /// folded, so a rework of the review loop that changes another file leaves the site the agent's work all the same; a
    /// fold of another agent's is no change of this one's.
    /// </summary>
    [Fact]
    public async Task ASiteTheAgentFoldedEarlier_IsAmongThePathsItChanged()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await HomedAgentAsync(kit);

        kit.Harness.OrchestrationStore.UpdateFolds(kit.Layout, _ => new FlowFoldChange(
            Folds:
            [
                new FlowFoldEntry("f1", "rounds#1.items[0].fold", 1, "fold", "builder", "applied", DateTimeOffset.UtcNow, [new FlowFoldPath("src/A.cs", "written", null, new string('a', 64), Changed: true)], [], DateTimeOffset.UtcNow),
                new FlowFoldEntry("f2", "rounds#1.items[1].fold", 1, "fold", "other", "applied", DateTimeOffset.UtcNow, [new FlowFoldPath("src/C.cs", "written", null, new string('c', 64), Changed: true)], [], DateTimeOffset.UtcNow),
            ]));

        var result = await Closure(kit, Weighing("src/B.cs")).RunAsync(
            ClosureRun(
                kit,
                Class("c-rate", home: "src/Home.cs", symbol: "Home"),
                Entry(
                    "c-rate",
                    home: "src/Home.cs",
                    sites: [("src/A.cs", "Read", "reads-home"), ("src/B.cs", "Read", "reads-home"), ("src/C.cs", "Read", "reads-home")],
                    searches: [],
                    neighbours: [],
                    tests: [],
                    axes: ["formats"],
                    claim: "The rate holds over all formats")),
            Token);

        Assert.Equal(
            ["class 'c-rate': the site 'src/C.cs' reads its home, but the agent changed nothing at it"],
            [.. result.Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())]);
    }

    /// <summary>
    /// What the check cannot weigh it never reads as nothing: where the fold's own dry weighing - asked as a run's - throws,
    /// or answers with no plan - an agent it cannot fold - the step fails with the weighing's own code and words, and no
    /// site that reads its home passes unchecked.
    /// </summary>
    [Fact]
    public async Task TheClassClosureCheck_FailsWithTheWeighingsOwnWords_WhereTheFoldCannotBeWeighed()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("builder");
        var run = ClosureRun(
            kit,
            Class("c-rate", home: "src/Home.cs", symbol: "Home"),
            Entry("c-rate", home: "src/Home.cs", sites: [("src/A.cs", "Read", "reads-home")], searches: [], neighbours: [], tests: [], axes: ["formats"], claim: "The rate holds over all formats"));

        var throwing = Substitute.For<DssHarness.Core.Orchestration.IAgentService>();
        throwing.FoldAsync(Arg.Any<DssHarness.Core.Orchestration.FoldAgentRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<DssHarness.Core.Application.UseCaseResult<DssHarness.Core.Orchestration.AgentVerbFacts>>(DssHarness.Core.Git.GitFailure.Of("git could not read the worktree.")));

        var thrown = await Closure(kit, throwing).RunAsync(run, Token);

        Assert.Equal((false, HarnessExit.FileFailed, "the paths agent 'builder' changed could not be weighed: git could not read the worktree."), (thrown.Passed, thrown.Exit, thrown.Error));
        Assert.Null(thrown.Output);

        // The weighing is the fold's dry run, asked as a run's: no closure.json is asked of it.
        _ = await throwing.Received(1).FoldAsync(Arg.Is<DssHarness.Core.Orchestration.FoldAgentRequest>(request => !request.Apply && request.ByRun), Arg.Any<CancellationToken>());

        var unweighed = Substitute.For<DssHarness.Core.Orchestration.IAgentService>();
        unweighed.FoldAsync(Arg.Any<DssHarness.Core.Orchestration.FoldAgentRequest>(), Arg.Any<CancellationToken>())
            .Returns(DssHarness.Core.Application.UseCaseResult<DssHarness.Core.Orchestration.AgentVerbFacts>.From(
                new CommandOutcome(HarnessExit.Refused, "agent 'builder' cannot be folded: its HEAD was moved by hand.")));

        var refused = await Closure(kit, unweighed).RunAsync(run, Token);

        Assert.Equal((false, HarnessExit.Refused, "the paths agent 'builder' changed could not be weighed: agent 'builder' cannot be folded: its HEAD was moved by hand."), (refused.Passed, refused.Exit, refused.Error));
    }

    /// <summary>
    /// A class's arm is judged against the registry the agent's worktree holds, where an arm the work adds stands before
    /// the fold merges it into the main tree's: an arm the work added and that mutates the home passes; a class that says
    /// why it has nothing to mutate passes, as the record's schema allows; an arm the registry holds none of, an arm that
    /// mutates another file, and an arm that names neither an id nor a reason are each refused.
    /// </summary>
    [Fact]
    public async Task AClassesArm_IsJudgedAgainstTheRegistryItsWorktreeHolds_OrItsReasonForNone()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        kit.Harness.WriteConfig(kit.Main, AgentArmRegistryTests.Config);
        OrchestrationKit.Write(kit.Main, AgentArmRegistryTests.Registry, AgentArmRegistryTests.Text(AgentArmRegistryTests.Arm("alpha")));
        AgentArmRegistryTests.WriteTexts(kit.Main, "alpha");
        await kit.Harness.CommitAllAsync(kit.Main, "an arm registry", Token);
        var worktree = await HomedAgentAsync(kit);

        // The work adds the arm of its class's home; the main tree's registry holds alpha alone.
        OrchestrationKit.Write(worktree, AgentArmRegistryTests.Registry, AgentArmRegistryTests.Text(AgentArmRegistryTests.Arm("alpha"), AgentArmRegistryTests.Arm("rate")));
        AgentArmRegistryTests.WriteTexts(worktree, "rate");
        OrchestrationKit.Write(worktree, "src/rate.cpp", "class Home { };\n");

        JsonObject Armed(string id, JsonObject arm)
        {
            var entry = Entry(id, home: "src/rate.cpp", sites: [("src/rate.cpp", "Rate", "home")], searches: [], neighbours: [], tests: [], axes: ["formats"], claim: "The rate holds over all formats");
            entry["arm"] = arm;
            return entry;
        }

        var result = await Closure(kit, Weighing("src/rate.cpp")).RunAsync(
            Run(
                new WorkflowStep { Name = "class-closure", Type = "class-closure", In = "item-agent", Base = "HEAD" },
                kit.Main,
                read: new Dictionary<string, FlowValue>
                {
                    ["classes"] = FlowValue.Of(new JsonArray()),
                    ["record"] = FlowValue.Of(new JsonArray(
                        Armed("N1", new JsonObject { ["id"] = "rate", ["site"] = "src/rate.cpp" }),
                        Armed("N2", new JsonObject { ["why"] = "the class decides a name, and a name has nothing to mutate" }),
                        Armed("N3", new JsonObject { ["id"] = "ghost", ["site"] = "src/rate.cpp" }),
                        Armed("N4", new JsonObject { ["id"] = "alpha", ["site"] = "src/alpha.cpp" }),
                        Armed("N5", new JsonObject { ["why"] = " " }))),
                },
                worksIn: "builder",
                instance: "rounds#1.items[0].class-closure",
                run: OrchestrationKit.Orchestrator),
            Token);

        Assert.Equal(
            [
                "class 'N3': the arm 'ghost' is not an arm of the registry its worktree holds",
                "class 'N4': the arm 'alpha' mutates 'src/alpha.cpp', not the home 'src/rate.cpp'",
                "class 'N5': arms nothing and says not why, but this repository declares an arms registry",
            ],
            [.. result.Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())]);
    }

    /// <summary>
    /// Every way a site names its whole file <c>src/Old.cs</c> but by the handle the graph gives it: no symbol, its own path in
    /// either separator, with a leading <c>./</c>, and its file node's id.
    /// </summary>
    private static readonly string[] Whole = ["", "src/Old.cs", "./src/Old.cs", "src\\Old.cs", "file:src/Old.cs"];

    /// <summary>
    /// A class-closure step's view of the run's codebase graph is synced where it starts, as a reason step's is, so what
    /// the worktree still declares is read from the tree as the work left it, never from a view synced before the
    /// builder's last edits: a site whose declaration the work took out - its name left in a comment, which text alone
    /// would still find - is deleted, by the view. The view's read is let go as the judging ends: no hold of the process
    /// stays named among the graph's. Red where the step keeps its read past its end. The tree holds the project that compiles
    /// its C#, built by the build tool's double (<see cref="MsbuildDouble"/>), so the graph is sure of the file: of one no
    /// project compiles it is not, and the comment would be found. Red where the graph's silence is read of a whole file the
    /// site names by its path in any spelling, its node's id or its handle, or of a symbol that holds no name - a separator
    /// alone, a file's line, which the graph would read as the declaration standing at that line now - or where an indexer or
    /// a generic type's member is told gone for its parameters or its type arguments.
    /// </summary>
    [Fact]
    public async Task AClassClosureStepsView_IsSyncedWhereItStarts_AndDeclarationsAreReadFromIt()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        using var msbuild = new MsbuildDouble();
        var kit = await OrchestrationKit.PrepareAsync(temp, processes: inner => new BuildToolDoubled(inner, msbuild));
        OrchestrationKit.Write(kit.Main, "src/Rates.csproj", new MsbuildProject().Text);
        File.AppendAllText(Path.Combine(kit.Main, ".gitignore"), "bin/\nobj/\n");
        OrchestrationKit.Write(kit.Main, "src/Old.cs", "namespace Rates;\n\npublic class Old\n{\n    public int Rate() => 1;\n}\n");
        await kit.Harness.CommitAllAsync(kit.Main, "the site", Token);
        var worktree = await HomedAgentAsync(kit);
        await kit.Harness.CodebaseGraph.SyncAsync(FlowGraphSyncs.RequestOf(await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token), new FlowRunPlace(kit.Main, OrchestrationKit.Orchestrator, null, Flow), "test"), Token);

        var runners = new FlowStepRunners([Closure(kit, Weighing("src/Old.cs"), kit.Harness.CodebaseGraph)], kit.Harness.GraphSyncs);
        var run = ClosureRun(
            kit,
            Class("c-rate", home: "src/Home.cs", symbol: "Home"),
            Entry("c-rate", home: "src/Home.cs", sites: [("src/Old.cs", "Old", "deleted")], searches: [], neighbours: [], tests: [], axes: ["formats"], claim: "The rate holds over all formats"));

        // An earlier step synced the agent's view, which holds the class the work has not taken out yet.
        await kit.Harness.GraphSyncs.AtStartAsync(run, Token);
        var before = await runners.RunAsync(run, Token);

        Assert.Equal(
            ["class 'c-rate': the site 'src/Old.cs' is deleted, but it still declares 'Old'"],
            [.. before.Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())]);

        // The work takes the class out; the view, synced again where the next check starts, declares it no longer - read
        // as it was synced before, it would.
        OrchestrationKit.Write(
            worktree,
            "src/Old.cs",
            "namespace Rates;\n\n// Old moved to Home.\npublic class Other\n{\n    public int Rate(string format) => 1;\n\n    public int this[int at] => at;\n}\n\npublic class Box<T>\n{\n    public void Put(T item) {}\n}\n");

        var after = await runners.RunAsync(run, Token);

        Assert.Empty(after.Output!["problems"]!.AsArray());
        Assert.True(after.Passed);

        // A graph that is sure of the file holds the symbol however the record writes it: with the parameters of an overload
        // the work took out, too - which the overload's own id names alone - an indexer with its parameters, and a member of a
        // generic type with its type arguments or none. And its silence of the home's name is no word of a whole file that
        // stands, however the site names the whole file; nor of a symbol that holds no name - a file's line among them, which
        // is asked of no declaration that stands at it now (line 12 opens Box).
        string rate;
        string handle;

        using (var view = await kit.Harness.CodebaseGraph.ReadOnlyAsync(kit.Layout, "builder", null, Token))
        {
            var queries = new DssHarness.Core.Codebase.CodebaseGraphQueries(view!);
            rate = Assert.Single(queries.DeclarationsOf("src/Old.cs")!.Named("Other.Rate")).Id;
            handle = queries.Card(DssHarness.Core.Codebase.CodeGraphIds.FileId("src/Old.cs")).Handle;

            Assert.Null(queries.DeclarationsUntold("src/Old.cs"));
            Assert.Equal("Box`1", Assert.Single(queries.DeclarationsOf("src/Old.cs")!.Named("src/Old.cs:12")).Name);
        }

        Assert.EndsWith("Rate(string)", rate, StringComparison.Ordinal);

        var gone = rate.Replace("(string)", "(int)", StringComparison.Ordinal);
        var spelt = await runners.RunAsync(
            ClosureRun(
                kit,
                Class("c-rate", home: "src/Home.cs", symbol: "Home"),
                Entry(
                    "c-rate",
                    home: "src/Home.cs",
                    sites:
                    [
                        .. new[] { "Other::Rate", "Other.Rate(int)", " Rate ", rate, gone, "Other.Turnover(int)", "Other.this[int]", "Box<T>.Put", "Box.Put" }
                            .Concat(Whole)
                            .Append(handle)
                            .Concat(["::", "src/Old.cs:12"])
                            .Select(symbol => ("src/Old.cs", symbol, "deleted")),
                    ],
                    searches: [],
                    neighbours: [],
                    tests: [],
                    axes: ["formats"],
                    claim: "The rate holds over all formats")),
            Token);

        Assert.Equal(
            [
                .. new[] { "Other::Rate", "Other.Rate(int)", " Rate ", rate, "Other.this[int]", "Box<T>.Put", "Box.Put" }.Select(symbol => $"class 'c-rate': the site 'src/Old.cs' is deleted, but it still declares '{symbol}'"),
                .. Whole.Append(handle).Select(_ => "class 'c-rate': the site 'src/Old.cs' is deleted, but whether it still declares 'Home' cannot be told: the file still stands, and the record names no symbol of it"),
                "class 'c-rate': the site 'src/Old.cs' is deleted, but whether it still declares '::' cannot be told: the file still stands, and the symbol is no name a source writes",
                "class 'c-rate': the site 'src/Old.cs' is deleted, but whether it still declares 'src/Old.cs:12' cannot be told: the file still stands, and the symbol is a file's line, which says where a declaration stood and never what stands there now",
            ],
            [.. spelt.Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())]);
        Assert.Empty(Directory.EnumerateFiles(kit.Layout.GraphSyncsDirectory));
    }

    /// <summary>
    /// A site's symbol is read by the one owner of a key path's form, as the queries and the context pack read a name: a
    /// site that is a data key whose own name holds a dot - the ASP.NET Core template's logging level, its name quoted in
    /// brackets in the file - and marked deleted is still declared where the file holds the key, and said so, written by
    /// its whole path, by the quoted place alone, or with single quotes; and a class's member is still found written with
    /// its scopes, as it was. Read by a suffix after a dot alone, the key written by its quoted place or with single quotes
    /// was found by nothing: a quoted place ends with a bracket, and the file's text holds none. The C# file is one no project
    /// compiles, whose references the graph binds to nothing, so it is not sure of it - and holds its declarations all the
    /// same. Red where what it holds of a file it is not sure of is passed over for the file's text, which writes no member
    /// with its scopes: a declaration still there was told deleted. And one whose extract no longer reads when the check
    /// opens the view - damaged on disk after the step's sync - which the graph holds read and declaring nothing, is synced
    /// once more and judged from the graph, so a member and a quoted key, each written with its scopes, are still declared.
    /// Red where the graph's silence of it is taken for a deletion, or its text, which holds no scopes, is asked in its place.
    /// And a symbol its language writes with its own separators or its parameters, or .NET's configuration by a colon or a
    /// double underscore, is read as every written name is: red where the check compares it by a reading of its own.
    /// </summary>
    [Fact]
    public async Task ADeletedSitesSymbol_IsReadByTheOneOwnerOfAKeyPathsForm()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, "config/appsettings.json", "{\n  \"Logging\": {\n    \"LogLevel\": {\n      \"Microsoft.AspNetCore\": \"Warning\"\n    }\n  }\n}\n");
        OrchestrationKit.Write(kit.Main, "src/Old.cs", "namespace Rates;\n\npublic class Old\n{\n    public int Rate() => 1;\n}\n");
        OrchestrationKit.Write(kit.Main, "docs/rates.md", "# Old rates\n\nEach as it was.\n");
        OrchestrationKit.Write(kit.Main, "src/canvas.cxx", "namespace shapes\n{\nclass Canvas\n{\npublic:\n    int plot(int at) { return at; }\n\n    int operator[](int at) { return at; }\n};\n}\n");
        await kit.Harness.CommitAllAsync(kit.Main, "the sites", Token);
        await HomedAgentAsync(kit);
        await kit.Harness.CodebaseGraph.SyncAsync(FlowGraphSyncs.RequestOf(await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token), new FlowRunPlace(kit.Main, OrchestrationKit.Orchestrator, null, Flow), "test"), Token);

        var runners = new FlowStepRunners([Closure(kit, Weighing("config/appsettings.json", "src/Old.cs", "docs/rates.md", "src/canvas.cxx"), kit.Harness.CodebaseGraph)], kit.Harness.GraphSyncs);

        (string Path, string Symbol, bool Damaged)[] sites =
        [
            ("config/appsettings.json", "Logging.LogLevel[\"Microsoft.AspNetCore\"]", false),
            ("config/appsettings.json", "[\"Microsoft.AspNetCore\"]", false),
            ("config/appsettings.json", "Logging.LogLevel['Microsoft.AspNetCore']", false),
            ("config/appsettings.json", "Logging:LogLevel:Microsoft.AspNetCore", false),
            ("config/appsettings.json", "Logging__LogLevel__Microsoft.AspNetCore", false),
            ("src/Old.cs", "Old.Rate", false),
            ("src/Old.cs", "\\Rates\\Old", false),
            ("src/canvas.cxx", "Canvas::plot", false),
            ("src/canvas.cxx", "Canvas::plot(int)", false),
            ("src/canvas.cxx", "Canvas::operator [](int)", false),
            ("docs/rates.md", "Old rates", true),
            ("src/Old.cs", "Old.Rate", true),
            ("config/appsettings.json", "Logging.LogLevel[\"Microsoft.AspNetCore\"]", true),
        ];

        foreach (var (path, symbol, damaged) in sites)
        {
            var run = ClosureRun(
                kit,
                Class("c-rate", home: "src/Home.cs", symbol: "Home"),
                Entry("c-rate", home: "src/Home.cs", sites: [(path, symbol, "deleted")], searches: [], neighbours: [], tests: [], axes: ["formats"], claim: "The rate holds over all formats"));

            await kit.Harness.GraphSyncs.AtStartAsync(run, Token);

            if (damaged)
            {
                // The view's extract of the file, the base's where the worktree holds the file as the main tree does.
                var held = kit.Harness.OrchestrationStore.ReadGraphView(kit.Layout, "builder")!.Files.GetValueOrDefault(path)
                    ?? kit.Harness.OrchestrationStore.ReadGraphManifest(kit.Layout)!.Files[path];

                Assert.NotNull(held.Extract);
                File.WriteAllText(kit.Layout.GraphExtractFile(held.Extract), "{");
            }

            var result = await runners.RunAsync(run, Token);

            Assert.Equal(
                [$"class 'c-rate': the site '{path}' is deleted, but it still declares '{symbol}'"],
                [.. result.Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())]);
        }

        // One the graph is not sure of holds the name where no declaration of it is: in a comment, which the text cannot tell
        // from a declaration the graph did not see.
        OrchestrationKit.Write(kit.Worktree("builder"), "src/Old.cs", "namespace Rates;\n\n// Rate moved to Home.\npublic class Old\n{\n}\n");

        var commented = await runners.RunAsync(
            ClosureRun(
                kit,
                Class("c-rate", home: "src/Home.cs", symbol: "Home"),
                Entry("c-rate", home: "src/Home.cs", sites: [("src/Old.cs", "Old.Rate", "deleted"), ("src/Old.cs", "Old.Turnover", "deleted")], searches: [], neighbours: [], tests: [], axes: ["formats"], claim: "The rate holds over all formats")),
            Token);

        Assert.Equal(
            ["class 'c-rate': the site 'src/Old.cs' is deleted, but whether it still declares 'Old.Rate' cannot be told: the codebase graph is not sure of the file (the graph cannot bind part of it), and its text holds 'Rate'"],
            [.. commented.Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())]);
    }

    /// <summary>
    /// A site names a configuration entry by its key path and a literal by its text as the source writes it, in its quotes or
    /// as a number: an entry that stands is still declared, and a literal is told by its file's text whatever the graph
    /// answers, for no declaration the graph holds is a literal's - one its text still holds untold, saying so. Once the work
    /// takes them out, each passes. Red where a literal is asked of the graph's declarations, whose silence passed it while it
    /// stood; and where a literal in either quote that holds a colon and digits, or a key path whose last place is digits
    /// (<c>Servers:0</c>), is read as a file's line, which stayed untold once it was gone.
    /// </summary>
    [Fact]
    public async Task ADeletedEntryOrLiteral_IsNamedByItsKeyPathOrItsText_AndPassesOnlyOnceGone()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        const string Settings = "config/appsettings.json";
        OrchestrationKit.Write(kit.Main, Settings, "{\n  \"Payments\": {\n    \"TimeoutSeconds\": 30,\n    \"Currency\": \"EUR\"\n  },\n  \"Servers\": [\n    { \"Host\": \"localhost:5432\" }\n  ]\n}\n");
        await kit.Harness.CommitAllAsync(kit.Main, "the sites", Token);
        var worktree = await HomedAgentAsync(kit);
        await kit.Harness.CodebaseGraph.SyncAsync(FlowGraphSyncs.RequestOf(await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token), new FlowRunPlace(kit.Main, OrchestrationKit.Orchestrator, null, Flow), "test"), Token);

        var runners = new FlowStepRunners([Closure(kit, Weighing(Settings), kit.Harness.CodebaseGraph)], kit.Harness.GraphSyncs);
        var run = ClosureRun(
            kit,
            Class("c-rate", home: "src/Home.cs", symbol: "Home"),
            Entry("c-rate", home: "src/Home.cs", sites: [(Settings, "Payments:TimeoutSeconds", "deleted"), (Settings, "\"EUR\"", "deleted"), (Settings, "30", "deleted"), (Settings, "\"localhost:5432\"", "deleted"), (Settings, "'localhost:5432'", "deleted"), (Settings, "Servers:0", "deleted")], searches: [], neighbours: [], tests: [], axes: ["formats"], claim: "The rate holds over all formats"));

        await kit.Harness.GraphSyncs.AtStartAsync(run, Token);

        // The graph answers what the file declares: a literal is told by its text all the same.
        using (var view = await kit.Harness.CodebaseGraph.ReadOnlyAsync(kit.Layout, "builder", null, Token))
        {
            Assert.Null(new DssHarness.Core.Codebase.CodebaseGraphQueries(view!).DeclarationsUntold(Settings));
        }

        const string Literal = "no declaration the codebase graph holds is a literal";
        var before = await runners.RunAsync(run, Token);

        Assert.Equal(
            [
                $"class 'c-rate': the site '{Settings}' is deleted, but it still declares 'Payments:TimeoutSeconds'",
                $"class 'c-rate': the site '{Settings}' is deleted, but whether it still declares '\"EUR\"' cannot be told: {Literal}, and its text holds 'EUR'",
                $"class 'c-rate': the site '{Settings}' is deleted, but whether it still declares '30' cannot be told: {Literal}, and its text holds '30'",
                $"class 'c-rate': the site '{Settings}' is deleted, but whether it still declares '\"localhost:5432\"' cannot be told: {Literal}, and its text holds 'localhost:5432'",
                $"class 'c-rate': the site '{Settings}' is deleted, but whether it still declares ''localhost:5432'' cannot be told: {Literal}, and its text holds 'localhost:5432'",
                $"class 'c-rate': the site '{Settings}' is deleted, but it still declares 'Servers:0'",
            ],
            [.. before.Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())]);

        OrchestrationKit.Write(worktree, Settings, "{\n  \"Payments\": {\n    \"Currency\": \"USD\"\n  }\n}\n");

        var after = await runners.RunAsync(run, Token);

        Assert.Empty(after.Output!["problems"]!.AsArray());
        Assert.True(after.Passed);
    }

    /// <summary>
    /// On the graph's road, a deleted key path whose last place is digits (<c>Servers:0</c>) in a file the view does not answer
    /// of - one no implementation reads - is read as the part before its colon says, never every reading of it: no file, so a key
    /// path, untold while the file's text holds it and passing once it is gone. Red where the graph's search reads the symbol
    /// again without what the check found of its parts: it holds no name, and the check failed.
    /// </summary>
    [Fact]
    public async Task ADeletedKeyPathInAFileTheViewDoesNotAnswer_IsReadAsTheCheckFoundIt_UntoldWhileHeld()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        const string Servers = "config/servers.txt";
        OrchestrationKit.Write(kit.Main, Servers, "Servers__0=db1\n");
        await kit.Harness.CommitAllAsync(kit.Main, "the sites", Token);
        var worktree = await HomedAgentAsync(kit);
        await kit.Harness.CodebaseGraph.SyncAsync(FlowGraphSyncs.RequestOf(await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token), new FlowRunPlace(kit.Main, OrchestrationKit.Orchestrator, null, Flow), "test"), Token);

        var runners = new FlowStepRunners([Closure(kit, Weighing(Servers), kit.Harness.CodebaseGraph)], kit.Harness.GraphSyncs);
        var run = ClosureRun(
            kit,
            Class("c-rate", home: "src/Home.cs", symbol: "Home"),
            Entry("c-rate", home: "src/Home.cs", sites: [(Servers, "Servers:0", "deleted")], searches: [], neighbours: [], tests: [], axes: ["formats"], claim: "The rate holds over all formats"));

        await kit.Harness.GraphSyncs.AtStartAsync(run, Token);

        // The view holds the file, but does not answer what it declares.
        using (var view = await kit.Harness.CodebaseGraph.ReadOnlyAsync(kit.Layout, "builder", null, Token))
        {
            Assert.NotNull(new DssHarness.Core.Codebase.CodebaseGraphQueries(view!).DeclarationsUntold(Servers));
        }

        var problems = (await runners.RunAsync(run, Token)).Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>()).ToList();

        Assert.Equal(
            [$"class 'c-rate': the site '{Servers}' is deleted, but whether it still declares 'Servers:0' cannot be told: the codebase graph lists the file only, and its text holds 'Servers__0'"],
            problems);

        File.Delete(Path.Combine(worktree, "config", "servers.txt"));

        var after = await runners.RunAsync(run, Token);

        Assert.Empty(after.Output!["problems"]!.AsArray());
        Assert.True(after.Passed);
    }

    /// <summary>
    /// A key path whose first key begins with a digit is a key path, never a number: with no graph, one its file's text still
    /// holds is untold, and passes once gone. Red where a symbol that begins with a digit is read as a number whole, whose
    /// text the file never held, so it passed while the key stood.
    /// </summary>
    [Fact]
    public async Task ADeletedKeyPathThatBeginsWithADigit_IsAKeyPath_NeverANumber()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        const string Settings = "config/appsettings.json";
        OrchestrationKit.Write(kit.Main, Settings, "{\n  \"2FA\": {\n    \"Enabled\": true\n  }\n}\n");
        await kit.Harness.CommitAllAsync(kit.Main, "the sites", Token);
        var worktree = await HomedAgentAsync(kit);
        var run = ClosureRun(
            kit,
            Class("c-rate", home: "src/Home.cs", symbol: "Home"),
            Entry("c-rate", home: "src/Home.cs", sites: [(Settings, "2FA:Enabled", "deleted")], searches: [], neighbours: [], tests: [], axes: ["formats"], claim: "The rate holds over all formats"));

        async Task<IReadOnlyList<string>> ProblemsOf()
            => [.. (await Closure(kit, Weighing(Settings)).RunAsync(run, Token)).Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())];

        Assert.Equal(
            [$"class 'c-rate': the site '{Settings}' is deleted, but whether it still declares '2FA:Enabled' cannot be told: the run holds no codebase graph of its worktree, and its text holds 'Enabled'"],
            await ProblemsOf());

        OrchestrationKit.Write(worktree, Settings, "{\n  \"Other\": true\n}\n");

        Assert.Empty(await ProblemsOf());
    }

    /// <summary>
    /// What a deleted site's symbol names is read in one place, literal first (<see cref="ClassClosureRules.SiteSymbolOf"/>):
    /// the whole file; a literal, in either quote or a number, a colon and digits in it among them; a file's line; what holds
    /// no name; and a name. A <c>path:line</c> is a file's line only where its path is a file (CodebaseGraphQueries.FilePart): a
    /// separator parts it - a file the view no longer holds, moved or deleted, among them - or it names the site's own file - its
    /// path in either separator or its file's name - or a file the graph's view holds; and else a key path, or, with no view to
    /// say whether a file of its name is there, one that may be either. Red where a quoted value that holds a colon and digits is
    /// read as a file's line, or a key path whose last place is digits is (<c>Servers:0</c>, <c>AllowedHosts:1</c>), or a line of
    /// a file the view does not hold is read as a key path, and passes as gone.
    /// </summary>
    /// <param name="symbol">The site's symbol, as a record writes it.</param>
    /// <param name="viewed">Whether a view of the graph is there, holding <c>src/Old.cs</c>.</param>
    /// <param name="kind">What it names.</param>
    [Theory]
    [InlineData(" ", true, "file")]
    [InlineData("\"localhost:5432\"", false, "literal")]
    [InlineData("'localhost:5432'", true, "literal")]
    [InlineData("30", true, "literal")]
    [InlineData("::", true, "no name")]
    [InlineData("config/appsettings.json:3", false, "line")]
    [InlineData("config\\appsettings.json:3", false, "line")]
    [InlineData("appsettings.json:3", false, "line")]
    [InlineData("src/Old.cs:14", true, "line")]
    [InlineData("src/Gone.cs:14", true, "line")]
    [InlineData("src/Gone.cs:14", false, "line")]
    [InlineData("Payments:TimeoutSeconds", true, "name")]
    [InlineData("Servers:0", true, "name")]
    [InlineData("Serilog:WriteTo:0", true, "name")]
    [InlineData("AllowedHosts:1", true, "name")]
    [InlineData("Servers:0", false, "line or key path")]
    [InlineData("2FA:Enabled", false, "name")]
    [InlineData("2FA__Enabled", false, "name")]
    public void ASiteSymbol_IsReadInOnePlace_LiteralFirst(string symbol, bool viewed, string kind)
    {
        var read = ClassClosureRules.SiteSymbolOf("config/appsettings.json", symbol, StringComparison.Ordinal, viewed ? file => file == "src/Old.cs" : null);

        Assert.Equal(kind, read switch
        {
            ClassClosureSiteSymbol.WholeFile => "file",
            ClassClosureSiteSymbol.Literal => "literal",
            ClassClosureSiteSymbol.Nameless { Why: var why } when why.StartsWith("the symbol is a file's line", StringComparison.Ordinal) => "line",
            ClassClosureSiteSymbol.Nameless { Why: var why } when why.StartsWith("the symbol may be", StringComparison.Ordinal) => "line or key path",
            ClassClosureSiteSymbol.Nameless => "no name",
            ClassClosureSiteSymbol.Name => "name",
            _ => "none",
        });
    }

    /// <summary>
    /// Where the graph does not answer what a deleted site's file declares, no silence of its text is taken for a deletion
    /// the text cannot tell: of a C# file another program held as the graph was synced, held unreadable, and of a file of a language no
    /// implementation reads, the text is asked for what a source writes of the symbol - its last name, for a member is
    /// written with no scope beside it - and one that holds it is a problem of its own, saying why it cannot be told; one
    /// that holds it nowhere passes. A file whose extract no longer reads, and whose view could not be synced again, is such
    /// a problem whatever its text holds - a tree reached through a link once the check began among it, which that sync reads
    /// nothing of, saying so - and one whose extract that sync did not bring back. That is of a file the worktree holds otherwise
    /// than the base: one it holds alike is answered from the base's lookups, so what it declares is still there and what it does
    /// not is gone, though its extract no longer reads. So are such a problem, with a graph and with
    /// none, a symbol that holds no name a source writes - a file's line, however its file is written, among them - and a whole
    /// file that still stands, its site naming no symbol or naming the file by its path in any spelling, its node's id or its
    /// handle; and a file the view does not hold whose text holds the name, and an agent with no worktree to read. A path written in another case names the
    /// file the view holds where the machine does not tell case apart. Red where the text
    /// is asked for the symbol as the record writes it: 'Old.Rate' is written nowhere, and was told deleted.
    /// </summary>
    [Fact]
    public async Task ADeletedSiteTheGraphDoesNotAnswer_IsAProblemSayingWhy_WhereItsTextHoldsTheSymbolsName()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var used = new HeldFromTheGraph("Old.cs", "Money.cs");
        using var msbuild = new MsbuildDouble();
        var kit = await OrchestrationKit.PrepareAsync(temp, processes: inner => new BuildToolDoubled(inner, msbuild), files: used.Over);
        OrchestrationKit.Write(kit.Main, "src/Old.cs", "namespace Rates;\n\npublic class Old\n{\n    public int Rate() => 1;\n}\n");
        OrchestrationKit.Write(kit.Main, "src/rates.sql", "CREATE TABLE OldRates (Rate int);\n");
        OrchestrationKit.Write(kit.Main, "docs/rates.md", "# Old rates\n\nEach as it was.\n");
        OrchestrationKit.Write(kit.Main, "docs/terms.md", "# Old terms\n\nEach as it was.\n");
        OrchestrationKit.Write(kit.Main, "Dockerfile", "FROM scratch\n");
        await kit.Harness.CommitAllAsync(kit.Main, "the sites", Token);
        var changed = await HomedAgentAsync(kit);

        // A file the worktree holds otherwise than the base: the view is linked from its extract, where one it holds as the base
        // does is answered from the base's lookups, its extract asked of nothing.
        OrchestrationKit.Write(changed, "docs/rates.md", "# Old rates\n\nEach as it was, said again.\n");

        using (used.Hold())
        {
            await kit.Harness.CodebaseGraph.SyncAsync(FlowGraphSyncs.RequestOf(await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token), new FlowRunPlace(kit.Main, OrchestrationKit.Orchestrator, null, Flow), "test"), Token);
        }

        // The real graph, but for the sync the check itself asks, which fails: the one at the step's start is the kit's own.
        var unsynced = Substitute.For<DssHarness.Core.Codebase.ICodebaseGraphService>();
        unsynced.ReadOnlyAsync(Arg.Any<OrchestratorLayout>(), Arg.Any<string?>(), Arg.Any<DssHarness.Core.Codebase.GraphAgentsWork?>(), Arg.Any<CancellationToken>())
            .Returns(call => kit.Harness.CodebaseGraph.ReadOnlyAsync(call.ArgAt<OrchestratorLayout>(0), call.ArgAt<string?>(1), call.ArgAt<DssHarness.Core.Codebase.GraphAgentsWork?>(2), call.ArgAt<CancellationToken>(3)));
        unsynced.SyncAsync(Arg.Any<DssHarness.Core.Codebase.CodebaseGraphSync>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<DssHarness.Core.Codebase.CodebaseGraphSynced>(DssHarness.Core.Git.GitFailure.Of("git could not list the tree.")));
        var agents = Weighing("src/Old.cs", "src/rates.sql", "docs/rates.md");

        // The view's entry of a file, the base's where the worktree holds the file as the main tree does.
        DssHarness.Core.Codebase.CodeGraphFileEntry EntryOf(string path)
            => kit.Harness.OrchestrationStore.ReadGraphView(kit.Layout, "builder")!.Files.GetValueOrDefault(path) ?? kit.Harness.OrchestrationStore.ReadGraphManifest(kit.Layout)!.Files[path];

        async Task<IReadOnlyList<string>> ProblemsOf(DssHarness.Core.Codebase.ICodebaseGraphService? graphs, string path, string symbol, bool damaged = false, string home = "Home", Action? late = null, DssHarness.Core.FileSystem.IFileSystem? fileSystem = null)
        {
            var entry = Entry("c-rate", home: "src/Home.cs", sites: [(path, symbol, "deleted")], searches: [], neighbours: [], tests: [], axes: ["formats"], claim: "The rate holds over all formats");
            entry["home"]!["symbol"] = home;
            var run = ClosureRun(kit, Class("c-rate", home: "src/Home.cs", symbol: home), entry);

            using (used.Hold())
            {
                await kit.Harness.GraphSyncs.AtStartAsync(run, Token);
            }

            if (damaged)
            {
                File.WriteAllText(kit.Layout.GraphExtractFile(EntryOf(path).Extract!), "{");
            }

            late?.Invoke();

            var result = await Closure(kit, agents, graphs, fileSystem).RunAsync(run, Token);
            return [.. result.Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())];
        }

        string Untold(string path, string symbol, string why) => $"class 'c-rate': the site '{path}' is deleted, but whether it still declares '{symbol}' cannot be told: {why}";

        var graph = kit.Harness.CodebaseGraph;

        var unread = await ProblemsOf(graph, "src/Old.cs", "Old.Rate");
        var entry = EntryOf("src/Old.cs");

        Assert.Equal(DssHarness.Core.Codebase.CodeFileStates.Unreadable, entry.State);
        Assert.Contains(HeldFromTheGraph.Why, entry.Why!, StringComparison.Ordinal);
        Assert.Equal([Untold("src/Old.cs", "Old.Rate", $"the codebase graph holds the file unreadable ({entry.Why!.TrimEnd().TrimEnd('.')}), and its text holds 'Rate'")], unread);
        Assert.Empty(await ProblemsOf(graph, "src/Old.cs", "Old.Turnover"));
        Assert.Equal([Untold("src/rates.sql", "dbo.OldRates", "the codebase graph lists the file only, and its text holds 'OldRates'")], await ProblemsOf(graph, "src/rates.sql", "dbo.OldRates"));
        Assert.Equal(
            [Untold("docs/rates.md", "Older rates", "the codebase graph no longer holds the file's extract, and could not be synced again: git could not list the tree")],
            await ProblemsOf(unsynced, "docs/rates.md", "Older rates", damaged: true));

        // A file the view holds as the base does is answered from the base's lookups, whatever became of its extract.
        Assert.Equal(["class 'c-rate': the site 'docs/terms.md' is deleted, but it still declares 'Old terms'"], await ProblemsOf(unsynced, "docs/terms.md", "Old terms", damaged: true));
        Assert.Empty(await ProblemsOf(unsynced, "docs/terms.md", "Older terms", damaged: true));

        // A link put at the tree's own name once the check began, as its view is read: the sync again reads nothing of the
        // tree and says why, naming the link, and the check goes on to judge.
        var linked = false;
        var linking = Substitute.For<DssHarness.Core.Codebase.ICodebaseGraphService>();
        linking.ReadOnlyAsync(Arg.Any<OrchestratorLayout>(), Arg.Any<string?>(), Arg.Any<DssHarness.Core.Codebase.GraphAgentsWork?>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                linked = true;
                return kit.Harness.CodebaseGraph.ReadOnlyAsync(call.ArgAt<OrchestratorLayout>(0), call.ArgAt<string?>(1), call.ArgAt<DssHarness.Core.Codebase.GraphAgentsWork?>(2), call.ArgAt<CancellationToken>(3));
            });
        linking.SyncAsync(Arg.Any<DssHarness.Core.Codebase.CodebaseGraphSync>(), Arg.Any<CancellationToken>())
            .Returns(call => kit.Harness.CodebaseGraph.SyncAsync(call.ArgAt<DssHarness.Core.Codebase.CodebaseGraphSync>(0), call.ArgAt<CancellationToken>(1)));
        var tree = kit.Record("builder").WorktreePath(new HarnessLayout(kit.Main, kit.Main))!;
        var seen = new LinkOnceArmed(kit.Harness.FileSystem, tree, () => linked);

        Assert.Equal(
            [
                Untold(
                    "docs/rates.md",
                    "Older rates",
                    "the codebase graph no longer holds the file's extract, and could not be synced again: No step works in or reads the worktree of agent "
                        + $"'builder' of '{OrchestrationKit.Orchestrator}', '{tree}': it is a link to '{tree}{LinkOnceArmed.EndSuffix}', and a worktree is never reached through one"),
            ],
            await ProblemsOf(linking, "docs/rates.md", "Older rates", damaged: true, fileSystem: seen));
        _ = await linking.DidNotReceive().SyncAsync(Arg.Any<DssHarness.Core.Codebase.CodebaseGraphSync>(), Arg.Any<CancellationToken>());

        // No graph at all: the text alone, and a symbol that leaves it nothing to be asked for.
        const string NoGraph = "the run holds no codebase graph of its worktree";

        Assert.Equal([Untold("src/Old.cs", "Old::Rate", $"{NoGraph}, and its text holds 'Rate'")], await ProblemsOf(graphs: null, "src/Old.cs", "Old::Rate"));
        // A symbol that holds no name is untold while its file stands, on every road: a file's line however its file is
        // written among them.
        const string NoName = "the file still stands, and the symbol is no name a source writes";
        const string ALine = "the file still stands, and the symbol is a file's line, which says where a declaration stood and never what stands there now";

        foreach (var graphs in new[] { null, graph })
        {
            Assert.Equal([Untold("src/Old.cs", "::", NoName)], await ProblemsOf(graphs, "src/Old.cs", "::"));
            Assert.Equal([Untold("src/Old.cs", "src/Old.cs:14", ALine)], await ProblemsOf(graphs, "src/Old.cs", "src/Old.cs:14"));
            Assert.Equal([Untold("Dockerfile", "Dockerfile:14", ALine)], await ProblemsOf(graphs, "Dockerfile", "Dockerfile:14"));
            Assert.Empty(await ProblemsOf(graphs, "src/gone.cs", "::"));
        }

        // A site that names no symbol, or names its file by its path in any spelling, its node's id or its handle, is the whole
        // file: one that stands is never told deleted by a home's name it never held, with a graph or with none.
        string handle;

        using (var view = await graph.ReadOnlyAsync(kit.Layout, "builder", null, Token))
        {
            handle = new DssHarness.Core.Codebase.CodebaseGraphQueries(view!).Card(DssHarness.Core.Codebase.CodeGraphIds.FileId("src/rates.sql")).Handle;
        }

        foreach (var (graphs, symbol) in new[] { "", "src/rates.sql", "./src/rates.sql", "src\\rates.sql", "file:src/rates.sql" }
            .SelectMany(spelt => new (DssHarness.Core.Codebase.ICodebaseGraphService? Graphs, string Symbol)[] { (graph, spelt), (null, spelt) })
            .Append((graph, handle)))
        {
            Assert.Equal([Untold("src/rates.sql", "Home", "the file still stands, and the record names no symbol of it")], await ProblemsOf(graphs, "src/rates.sql", symbol));
        }

        Assert.Empty(await ProblemsOf(graph, "src/gone.sql", ""));
        Assert.Empty(await ProblemsOf(graph, "src/gone.sql", "file:src/gone.sql"));
        Assert.Equal(
            ["class 'c-rate': the site 'src/rates.sql' is deleted, but whether it still declares the class cannot be told: the file still stands, and the record names no symbol of it"],
            await ProblemsOf(graph, "src/rates.sql", "", home: ""));

        // An extract the sync made again did not bring back, though it worked.
        var unmended = Substitute.For<DssHarness.Core.Codebase.ICodebaseGraphService>();
        unmended.ReadOnlyAsync(Arg.Any<OrchestratorLayout>(), Arg.Any<string?>(), Arg.Any<DssHarness.Core.Codebase.GraphAgentsWork?>(), Arg.Any<CancellationToken>())
            .Returns(call => kit.Harness.CodebaseGraph.ReadOnlyAsync(call.ArgAt<OrchestratorLayout>(0), call.ArgAt<string?>(1), call.ArgAt<DssHarness.Core.Codebase.GraphAgentsWork?>(2), call.ArgAt<CancellationToken>(3)));

        Assert.Equal(
            [Untold("docs/rates.md", "Older rates", "the codebase graph no longer holds the file's extract, though it was synced again")],
            await ProblemsOf(unmended, "docs/rates.md", "Older rates", damaged: true));

        // A file written after the sync, which the view does not hold.
        var worktree = kit.Worktree("builder");

        Assert.Equal(
            [Untold("src/late.sql", "dbo.Late", "the codebase graph does not hold the file, and its text holds 'Late'")],
            await ProblemsOf(graph, "src/late.sql", "dbo.Late", late: () => OrchestrationKit.Write(worktree, "src/late.sql", "CREATE TABLE Late (Rate int);\n")));

        // The path in another case, where the machine does not tell case apart, is the file the view holds.
        if (kit.Harness.Platform.PathComparison == StringComparison.OrdinalIgnoreCase)
        {
            Assert.Equal([Untold("SRC/Rates.sql", "dbo.OldRates", "the codebase graph lists the file only, and its text holds 'OldRates'")], await ProblemsOf(graph, "SRC/Rates.sql", "dbo.OldRates"));
        }

        // An agent whose worktree no record names: nothing was looked at, so nothing is told gone.
        var nobody = ClosureRun(
            kit,
            Class("c-rate", home: "src/Home.cs", symbol: "Home"),
            Entry("c-rate", home: "src/Home.cs", sites: [("src/Old.cs", "Old", "deleted")], searches: [], neighbours: [], tests: [], axes: ["formats"], claim: "The rate holds over all formats")) with { WorksIn = "nobody" };

        Assert.Equal(
            [Untold("src/Old.cs", "Old", "its agent has no worktree to read")],
            [.. (await Closure(kit, agents).RunAsync(nobody, Token)).Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())]);
        Assert.Empty(typeof(ClassClosureDeclares).GetConstructors());
    }

    /// <summary>
    /// A deleted site's name is looked for in its file's text as its source writes it, with no graph at all and where the graph
    /// does not answer what the file declares: an operator with white space or none before its sign, an indexer, a setter, a
    /// name with its parameters, one that holds a double underscore beside its scope - each still there untold, and each truly
    /// gone told gone, C++'s <c>operator[]</c> among them. Where the graph holds the file's declarations, the same spellings
    /// name them, a setter written without its <c>=</c> among them: red where the graph's own <c>current=</c> alone names it;
    /// and what the graph says of a file and whether it stands is asked once a path, however many of its sites the record
    /// names: red where it is asked again for each site. Red where the text is asked for the name as the graph spells it, or a name is told gone by its form alone.
    /// </summary>
    [Fact]
    public async Task ADeletedSitesName_IsLookedForAsItsSourceWritesIt_WithAGraphAndWithNone()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var used = new HeldFromTheGraph("Old.cs", "Money.cs");
        using var msbuild = new MsbuildDouble();
        var kit = await OrchestrationKit.PrepareAsync(temp, processes: inner => new BuildToolDoubled(inner, msbuild), files: used.Over);
        using var held = used.Hold();
        OrchestrationKit.Write(kit.Main, "src/vec.h", "struct Vec\n{\n    double x;\n};\n");
        OrchestrationKit.Write(kit.Main, "src/Money.cs", "namespace Rates;\n\npublic class Money\n{\n    public const int RATE__LIMIT = 3;\n\n    public static Money operator+(Money a, Money b) => a;\n\n    public int this[int at] => at;\n\n    public int Rate(int days) => days;\n}\n");
        OrchestrationKit.Write(kit.Main, "src/Plain.cs", "namespace Rates;\n\npublic class Plain\n{\n}\n");
        OrchestrationKit.Write(kit.Main, "lib/box.dart", "class Box {\n  @override\n  bool operator ==(Object other) => false;\n\n  set current(int value) {}\n}\n");
        OrchestrationKit.Write(kit.Main, "app/foo.py", "class Foo:\n    def __validate(self):\n        return True\n");
        OrchestrationKit.Write(kit.Main, "db/orders.sql", "CREATE TABLE stg_stripe__payments (id int);\n");
        await kit.Harness.CommitAllAsync(kit.Main, "the sites", Token);
        var worktree = await HomedAgentAsync(kit);

        await kit.Harness.CodebaseGraph.SyncAsync(FlowGraphSyncs.RequestOf(await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token), new FlowRunPlace(kit.Main, OrchestrationKit.Orchestrator, null, Flow), "test"), Token);

        // Each site, with what of it the text holds where the text is asked, as the text writes it; null where it is gone.
        (string Path, string Symbol, string? Held)[] sites =
        [
            ("src/vec.h", "Vec::operator[]", null),
            ("src/Money.cs", "Money.operator +", "operator+"),
            ("src/Money.cs", "Money.operator -", null),
            ("src/Money.cs", "Money.this[]", "this["),
            ("src/Money.cs", "Money.Rate(int)", "Rate"),
            ("src/Money.cs", "Money.RATE__LIMIT", "RATE__LIMIT"),
            ("src/Plain.cs", "Plain.this[]", null),
            ("lib/box.dart", "Box.operator==", "operator =="),
            ("lib/box.dart", "Box.current=", "current"),
            ("lib/box.dart", "Box.current", "current"),
            ("lib/box.dart", "Box.lid", null),
            ("lib/box.dart", "Box.seal", null),
            ("app/foo.py", "Foo.__validate", "__validate"),
            ("db/orders.sql", "dbo.stg_stripe__payments", "stg_stripe__payments"),
            ("db/orders.sql", "dbo.stg_stripe__refunds", null),
        ];

        var agents = Weighing("src/Money.cs");
        var run = ClosureRun(
            kit,
            Class("c-rate", home: "src/Home.cs", symbol: "Home"),
            Entry("c-rate", home: "src/Home.cs", sites: [.. sites.Select(site => (site.Path, site.Symbol, "deleted"))], searches: [], neighbours: [], tests: [], axes: ["formats"], claim: "The rate holds over all formats"));

        async Task<IReadOnlyList<string>> ProblemsOf(DssHarness.Core.Codebase.ICodebaseGraphService? graphs, DssHarness.Core.FileSystem.IFileSystem? fileSystem = null)
            => [.. (await new FlowStepRunners([Closure(kit, agents, graphs, fileSystem ?? used.Read)], kit.Harness.GraphSyncs).RunAsync(run, Token)).Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())];

        string Untold(string path, string symbol, string why, string held) => $"class 'c-rate': the site '{path}' is deleted, but whether it still declares '{symbol}' cannot be told: {why}, and its text holds '{held}'";

        Assert.Equal(
            [.. sites.Where(site => site.Held is not null).Select(site => Untold(site.Path, site.Symbol, "the run holds no codebase graph of its worktree", site.Held!))],
            await ProblemsOf(graphs: null));

        await kit.Harness.GraphSyncs.AtStartAsync(run, Token);

        string money;
        bool boxTold;

        using (var view = await kit.Harness.CodebaseGraph.ReadOnlyAsync(kit.Layout, "builder", null, Token))
        {
            var queries = new DssHarness.Core.Codebase.CodebaseGraphQueries(view!);
            money = queries.DeclarationsUntoldSaid("src/Money.cs")!;
            boxTold = queries.DeclarationsUntoldSaid("lib/box.dart") is null;
        }

        Assert.StartsWith("the codebase graph holds the file unreadable (", money, StringComparison.Ordinal);

        // What the graph says of a file, and whether it stands, is asked once a path, however many sites the record names in it -
        // two of them gone from a file that stands, which only that look tells from a file gone whole. On a machine with no Dart SDK the
        // graph is not sure of what the file does not declare, so its text is asked too, looked at once more before it is read.
        var box = new SiteReads(used.Read, Path.Combine(worktree, "lib/box.dart"));

        Assert.Equal(
            [
                .. sites.Where(site => site.Held is not null).Select(site => site.Path switch
                {
                    "src/Money.cs" => Untold(site.Path, site.Symbol, money, site.Held!),
                    "db/orders.sql" => Untold(site.Path, site.Symbol, "the codebase graph lists the file only", site.Held!),
                    _ => $"class 'c-rate': the site '{site.Path}' is deleted, but it still declares '{site.Symbol}'",
                }),
            ],
            await ProblemsOf(kit.Harness.CodebaseGraph, box));
        Assert.Equal(boxTold ? 1 : 2, box.Looks);
    }

    /// <summary>
    /// A deleted site's file is read by the one rule of how the graph reads a file's bytes, so a text neither reads is untold
    /// with why, whatever another reading of it would make of its bytes: UTF-16 with no mark, a file in no encoding the graph
    /// reads, a Git LFS pointer. A test the pin names is found in the bytes of such a file as they stand; one they do not hold
    /// is untold, naming each such file with why, for they may write it as another encoding does - as the wide file does here. Red where the text is
    /// decoded with what it cannot read replaced: it holds no name, and each was told deleted.
    /// </summary>
    [Fact]
    public async Task ADeletedSiteWhoseTextDoesNotRead_IsUntoldWithWhy()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);

        (string Path, string Symbol, byte[] Bytes)[] sites =
        [
            ("db/wide.sql", "dbo.OldRates", System.Text.Encoding.Unicode.GetBytes("CREATE TABLE OldRates (Rate int); -- WideTest\n")),
            ("db/latin.sql", "Gr\u00f6\u00dfe", System.Text.Encoding.Latin1.GetBytes("CREATE TABLE Gr\u00f6\u00dfe (Rate int); -- LatinTest\n")),
            ("db/kept.sql", "dbo.OldRates", "version https://git-lfs.github.com/spec/v1\noid sha256:4d7a214614ab2935c943f9e0ff69d22eadbb8f32b1258daaa5e2ca24d17e2393\nsize 12345\n"u8.ToArray()),
        ];

        Directory.CreateDirectory(Path.Combine(kit.Main, "db"));

        foreach (var (path, _, bytes) in sites)
        {
            File.WriteAllBytes(Path.Combine(kit.Main, path), bytes);
        }

        await kit.Harness.CommitAllAsync(kit.Main, "the sites", Token);
        await HomedAgentAsync(kit);
        await kit.Harness.CodebaseGraph.SyncAsync(FlowGraphSyncs.RequestOf(await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token), new FlowRunPlace(kit.Main, OrchestrationKit.Orchestrator, null, Flow), "test"), Token);

        var run = ClosureRun(
            kit,
            Class("c-rate", home: "src/Home.cs", symbol: "Home"),
            Entry("c-rate", home: "src/Home.cs", sites: [.. sites.Select(site => (site.Path, site.Symbol, "deleted"))], searches: [], neighbours: [], tests: ["LatinTest", "WideTest"], axes: ["formats"], claim: "The rate holds over all formats"));

        foreach (var graphs in new[] { null, kit.Harness.CodebaseGraph })
        {
            var result = await new FlowStepRunners([Closure(kit, Weighing("db/wide.sql"), graphs)], kit.Harness.GraphSyncs).RunAsync(run, Token);
            using var view = graphs is null ? null : await kit.Harness.CodebaseGraph.ReadOnlyAsync(kit.Layout, "builder", null, Token);
            var queries = view is null ? null : new DssHarness.Core.Codebase.CodebaseGraphQueries(view);

            Assert.Equal(
                [
                    .. sites.Select(site =>
                    {
                        using var decoded = DssHarness.Core.Codebase.CodeFileText.Decode(site.Bytes);
                        Assert.NotNull(decoded.Why);
                        return $"class 'c-rate': the site '{site.Path}' is deleted, but whether it still declares '{site.Symbol}' cannot be told: "
                            + $"{(queries is null ? "the run holds no codebase graph of its worktree" : queries.DeclarationsUntoldSaid(site.Path))}, and its text was not read: {decoded.Why}";
                    }),
                    "class 'c-rate': whether the test 'WideTest' of the pin is declared in the worktree cannot be told: no run of the tree as it is told it, no file read writes it, and "
                        + string.Join("; ", sites.Select(site =>
                        {
                            using var decoded = DssHarness.Core.Codebase.CodeFileText.Decode(site.Bytes);
                            return $"the text of '{site.Path}' was not read: {decoded.Why}";
                        })),
                ],
                [.. result.Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())]);
        }
    }

    /// <summary>
    /// A judgement reads a file's text once, however many of the record's sites were deleted from it and however many tests a
    /// pin names; and where the system would not give it, the judgement at the builder's answer says nothing, for the check's
    /// own run says it.
    /// </summary>
    [Fact]
    public async Task AJudgement_ReadsADeletedSitesFileOnce_AndOneItCannotReadIsTheChecksOwnRunsToSay()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await HomedAgentAsync(kit);
        OrchestrationKit.Write(worktree, "db/orders.sql", "CREATE TABLE Orders (Rate int); -- OrdersTest, RatesTest\n");

        var run = ClosureRun(
            kit,
            Class("c-rate", home: "src/Home.cs", symbol: "Home"),
            Entry("c-rate", home: "src/Home.cs", sites: [.. new[] { "Refunds", "Payments", "Returns" }.Select(symbol => ("db/orders.sql", symbol, "deleted"))], searches: [], neighbours: [], tests: ["OrdersTest", "RatesTest"], axes: ["formats"], claim: "The rate holds over all formats"));
        var reads = new SiteReads(kit.Harness.FileSystem, Path.Combine(worktree, "db/orders.sql"));

        Assert.Empty((await Closure(kit, Weighing("db/orders.sql"), fileSystem: reads).RunAsync(run, Token)).Output!["problems"]!.AsArray());
        Assert.Equal(1, reads.Reads);

        reads.Denied = true;

        Assert.Empty(await Closure(kit, Weighing("db/orders.sql"), fileSystem: reads).AnswerProblemsAsync(run, Token));
        Assert.Equal(2, reads.Reads);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Closure(kit, Weighing("db/orders.sql"), fileSystem: reads).RunAsync(run, Token));
    }

    /// <summary>
    /// A test a pin names is found in a file whose text, or whose bytes where they are no text the graph reads, write its name
    /// across the end of one part the file is read in and the start of the next: the name is carried from part to part, so it
    /// is declared. Red where what a part ended with of the name is forgotten as the next is read: the test was said not declared.
    /// </summary>
    [Fact]
    public async Task APinsTest_IsFoundWhereverItsNameStands_AcrossThePartsItsFileIsReadIn()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await HomedAgentAsync(kit);

        // The name begins two characters before a part's end: the file is read 64 KiB at a time.
        var lead = new string('x', (64 * 1024) - 2);
        Directory.CreateDirectory(Path.Combine(worktree, "db"));
        File.WriteAllText(Path.Combine(worktree, "db", "orders.sql"), $"--{lead[2..]}RatesTest\n");
        File.WriteAllBytes(Path.Combine(worktree, "db", "latin.sql"), System.Text.Encoding.Latin1.GetBytes($"-- Gr\u00f6\u00dfe{lead[9..]}LatinTest\n"));

        var run = ClosureRun(
            kit,
            Class("c-rate", home: "src/Home.cs", symbol: "Home"),
            Entry("c-rate", home: "src/Home.cs", sites: [("db/orders.sql", "Orders", "reads-home"), ("db/latin.sql", "Latin", "reads-home")], searches: [], neighbours: [], tests: ["RatesTest", "LatinTest"], axes: ["formats"], claim: "The rate holds over all formats"));

        Assert.Empty((await Closure(kit, Weighing("db/orders.sql", "db/latin.sql")).RunAsync(run, Token)).Output!["problems"]!.AsArray());
    }

    /// <summary>
    /// A deleted site's name is looked for in its file's text as the file's language compares its names: <c>dbo.oldrates</c> is
    /// still held by <c>CREATE TABLE OldRates</c>, and PHP's method <c>payments.refund</c> by <c>function Refund</c>, each untold,
    /// quoting the text as it writes it; a C# name in another case is none of the file's, so its deletion passes. Red where the
    /// text is searched as written whatever its language: both deletions passed while the names still stood.
    /// </summary>
    [Fact]
    public async Task ADeletedSitesName_IsLookedForAsItsFilesLanguageComparesNames()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await HomedAgentAsync(kit);
        OrchestrationKit.Write(worktree, "db/rates.sql", "CREATE TABLE OldRates (Rate int);\n");
        OrchestrationKit.Write(worktree, "src/Payments.php", "<?php\nclass Payments\n{\n    public function Refund() {}\n}\n");
        OrchestrationKit.Write(worktree, "src/Old.cs", "public class Old {}\n");

        var run = ClosureRun(
            kit,
            Class("c-rate", home: "src/Home.cs", symbol: "Home"),
            Entry("c-rate", home: "src/Home.cs", sites: [("db/rates.sql", "dbo.oldrates", "deleted"), ("src/Payments.php", "payments.refund", "deleted"), ("src/Old.cs", "old", "deleted")], searches: [], neighbours: [], tests: [], axes: ["formats"], claim: "The rate holds over all formats"));

        Assert.Equal(
            [
                "class 'c-rate': the site 'db/rates.sql' is deleted, but whether it still declares 'dbo.oldrates' cannot be told: the run holds no codebase graph of its worktree, and its text holds 'OldRates'",
                "class 'c-rate': the site 'src/Payments.php' is deleted, but whether it still declares 'payments.refund' cannot be told: the run holds no codebase graph of its worktree, and its text holds 'Refund'",
            ],
            [.. (await Closure(kit, Weighing("db/rates.sql", "src/Payments.php", "src/Old.cs")).RunAsync(run, Token)).Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())]);
    }

    /// <summary>
    /// A deleted MSBuild property of a <c>.props</c> is looked for in its text as MSBuild reads a property's name, in any case:
    /// <c>OldFlag</c> is still held by <c>&lt;oldflag&gt;</c>, untold, quoting the text as it writes it; a <c>.config</c>'s key,
    /// which the XML reading compares as written, is none of the file's in another case, so its deletion passes. Red where a
    /// <c>.props</c> is searched as written - the deletion passed while MSBuild still read the property - or a <c>.config</c> in
    /// any case.
    /// </summary>
    [Fact]
    public async Task ADeletedPropertyOfAProps_IsLookedForInAnyCase_AndAConfigsKeyAsWritten()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await HomedAgentAsync(kit);
        OrchestrationKit.Write(worktree, "Directory.Build.props", "<Project>\n  <PropertyGroup>\n    <oldflag>true</oldflag>\n  </PropertyGroup>\n</Project>\n");
        OrchestrationKit.Write(worktree, "src/app.config", "<configuration>\n  <appSettings>\n    <add key=\"timeout\" value=\"5\" />\n  </appSettings>\n</configuration>\n");

        var run = ClosureRun(
            kit,
            Class("c-rate", home: "src/Home.cs", symbol: "Home"),
            Entry("c-rate", home: "src/Home.cs", sites: [("Directory.Build.props", "OldFlag", "deleted"), ("src/app.config", "Timeout", "deleted")], searches: [], neighbours: [], tests: [], axes: ["formats"], claim: "The rate holds over all formats"));

        Assert.Equal(
            ["class 'c-rate': the site 'Directory.Build.props' is deleted, but whether it still declares 'OldFlag' cannot be told: the run holds no codebase graph of its worktree, and its text holds 'oldflag'"],
            [.. (await Closure(kit, Weighing("Directory.Build.props", "src/app.config")).RunAsync(run, Token)).Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())]);
    }

    /// <summary>
    /// A deleted site's file its name says no language of - no extension (<c>bin/rates</c>), or one that says none
    /// (<c>tools/rates.local</c>) - is searched as the language its <c>#!</c> line says runs it: PowerShell's names in any case,
    /// so <c>GetRate</c> is still held by <c>function getrate</c> in each, untold, quoting the text as it writes it; a file
    /// whose first line says nothing of what runs it is searched as written, and its deletion passes. Red where such a file is
    /// searched by its name alone: both deletions passed while the names still stood.
    /// </summary>
    [Fact]
    public async Task ADeletedSitesFileItsNameSaysNoLanguageOf_IsSearchedAsItsFirstLineSaysRunsIt()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await HomedAgentAsync(kit);
        OrchestrationKit.Write(worktree, "bin/rates", "#!/usr/bin/env pwsh\nfunction getrate { 1 }\n");
        OrchestrationKit.Write(worktree, "tools/rates.local", "#!/usr/bin/env pwsh\nfunction GETRATE { 1 }\n");
        OrchestrationKit.Write(worktree, "notes/rates", "say getrate\n");

        var run = ClosureRun(
            kit,
            Class("c-rate", home: "src/Home.cs", symbol: "Home"),
            Entry("c-rate", home: "src/Home.cs", sites: [("bin/rates", "GetRate", "deleted"), ("tools/rates.local", "GetRate", "deleted"), ("notes/rates", "GetRate", "deleted")], searches: [], neighbours: [], tests: [], axes: ["formats"], claim: "The rate holds over all formats"));

        Assert.Equal(
            [
                "class 'c-rate': the site 'bin/rates' is deleted, but whether it still declares 'GetRate' cannot be told: the run holds no codebase graph of its worktree, and its text holds 'getrate'",
                "class 'c-rate': the site 'tools/rates.local' is deleted, but whether it still declares 'GetRate' cannot be told: the run holds no codebase graph of its worktree, and its text holds 'GETRATE'",
            ],
            [.. (await Closure(kit, Weighing("bin/rates", "tools/rates.local", "notes/rates")).RunAsync(run, Token)).Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())]);

        // Once the files are gone, the deletions pass.
        File.Delete(Path.Combine(worktree, "bin", "rates"));
        File.Delete(Path.Combine(worktree, "tools", "rates.local"));

        Assert.Empty((await Closure(kit, Weighing("bin/rates", "tools/rates.local", "notes/rates")).RunAsync(run, Token)).Output!["problems"]!.AsArray());
    }

    /// <summary>
    /// A deleted site's file found to have changed while it was read - a block of its text read again from the file no longer
    /// decoding as its reading through found it - is untold, saying so, as the graph holds such a file: nothing is made of what
    /// was read, and the check's run goes on; and a test of the pin no other file writes cannot be told undeclared, naming the
    /// file and why. Red where the change is raised as a file failure, ending the step, or the test is said undeclared.
    /// </summary>
    [Fact]
    public async Task ADeletedSitesFileThatChangedWhileItWasRead_IsUntold_SayingSo()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await HomedAgentAsync(kit);
        var file = Path.Combine(worktree, "db", "orders.sql");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);

        // More text than the blocks a text keeps from its reading through, so a search reads a block from the file again.
        File.WriteAllText(file, string.Concat(Enumerable.Repeat(new string(' ', 1023) + "\n", 3 * 1024)) + "CREATE TABLE OldRates (Rate int);\n");

        var run = ClosureRun(
            kit,
            Class("c-rate", home: "src/Home.cs", symbol: "Home"),
            Entry("c-rate", home: "src/Home.cs", sites: [("db/orders.sql", "dbo.OldRates", "deleted")], searches: [], neighbours: [], tests: ["RatesTest"], axes: ["formats"], claim: "The rate holds over all formats"));
        var changed = new ChangedOnceRead(kit.Harness.FileSystem, file);

        Assert.Equal(
            [
                "class 'c-rate': the site 'db/orders.sql' is deleted, but whether it still declares 'dbo.OldRates' cannot be told: the run holds no codebase graph of its worktree, and its text was not read: it changed while it was read",
                "class 'c-rate': whether the test 'RatesTest' of the pin is declared in the worktree cannot be told: no run of the tree as it is told it, no file read writes it, and the text of 'db/orders.sql' was not read: it changed while it was read",
            ],
            [.. (await Closure(kit, Weighing("db/orders.sql"), fileSystem: changed).RunAsync(run, Token)).Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())]);
        Assert.True(changed.Opens > 1, "the file was never read again past its reading through");
    }

    /// <summary>The real file system, but for one file, which reads as a short stream once it has been opened once: a file cut after it was first read.</summary>
    private sealed class ChangedOnceRead(DssHarness.Core.FileSystem.IFileSystem inner, string file) : PassThroughFileSystem(inner)
    {
        /// <summary>How many times the file was opened.</summary>
        public int Opens { get; private set; }

        public override Stream OpenRead(string path)
        {
            if (Path.GetFullPath(path) != Path.GetFullPath(file))
            {
                return base.OpenRead(path);
            }

            return ++Opens == 1 ? base.OpenRead(path) : new MemoryStream("CREATE"u8.ToArray());
        }

        /// <summary>The short stream stands where the file does: it is the file as it was cut.</summary>
        public override string FinalPathOf(Stream opened)
        {
            if (opened is not MemoryStream)
            {
                return base.FinalPathOf(opened);
            }

            using var stands = base.OpenRead(file);
            return base.FinalPathOf(stands);
        }
    }

    /// <summary>
    /// A whole-file site's answer is its file's presence alone, so a look at the file that failed is the check's own run's to
    /// say - raised as it came, a file failure - never read as a file that stands, which would send the builder to delete a
    /// file that may be gone; at the builder's answer it is no problem of the record. Red where the look's failure is taken
    /// for a file there.
    /// </summary>
    [Fact]
    public async Task AWholeFileSiteWhoseLookFails_RaisesTheFailure_NeverAFileThatStands()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("builder");
        OrchestrationKit.Write(worktree, "db/orders.sql", "CREATE TABLE Orders (Rate int);\n");

        var run = ClosureRun(
            kit,
            Class("c-rate", home: "src/Home.cs", symbol: "Home"),
            Entry("c-rate", home: "src/Home.cs", sites: [("db/orders.sql", "", "deleted")], searches: [], neighbours: [], tests: [], axes: ["formats"], claim: "The rate holds over all formats"));
        var reads = new SiteReads(kit.Harness.FileSystem, Path.Combine(worktree, "db/orders.sql")) { Unlooked = true };

        Assert.Equal("the file could not be looked at", (await Assert.ThrowsAsync<IOException>(() => Closure(kit, Weighing("db/orders.sql"), fileSystem: reads).RunAsync(run, Token))).Message);
        Assert.Empty(await Closure(kit, Weighing("db/orders.sql"), fileSystem: reads).AnswerProblemsAsync(run, Token));
    }

    /// <summary>The real file system, counting the looks at and the reads of one file, and refusing them where it is denied.</summary>
    private sealed class SiteReads(DssHarness.Core.FileSystem.IFileSystem inner, string file) : PassThroughFileSystem(inner)
    {
        public int Reads { get; private set; }

        public bool Denied { get; set; }

        /// <summary>Whether a look at the file fails, as one at a place the system will not let this process look into does.</summary>
        public bool Unlooked { get; set; }

        /// <summary>How many times whether the file is there was looked at, through the directories held on its way.</summary>
        public int Looks { get; private set; }

        /// <summary>How many times the file was asked of in any way - looked at, its kind or its standing asked, or read.</summary>
        public int Asked { get; private set; }

        public override bool FileExists(string path)
        {
            if (Path.GetFullPath(path) == Path.GetFullPath(file))
            {
                Asked++;

                if (Unlooked)
                {
                    return false;
                }
            }

            return base.FileExists(path);
        }

        public override DssHarness.Core.FileSystem.HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
        {
            if (asked is not null && Path.GetFullPath(asked) == Path.GetFullPath(file))
            {
                Looks++;
                Asked++;

                if (Unlooked)
                {
                    throw new IOException("the file could not be looked at");
                }
            }

            return base.Hold(anchor, directory, make, asked);
        }

        public override DssHarness.Core.FileSystem.PathKind KindOf(string path)
        {
            if (Path.GetFullPath(path) != Path.GetFullPath(file))
            {
                return base.KindOf(path);
            }

            Asked++;
            return Unlooked ? throw new IOException("the file could not be looked at") : base.KindOf(path);
        }

        public override DssHarness.Core.FileSystem.PathKind KindOf(string path, bool linkKind)
        {
            Asked += Path.GetFullPath(path) == Path.GetFullPath(file) ? 1 : 0;
            return base.KindOf(path, linkKind);
        }

        public override DssHarness.Core.FileSystem.FileStanding? StandingOf(string path)
        {
            Asked += Path.GetFullPath(path) == Path.GetFullPath(file) ? 1 : 0;
            return base.StandingOf(path);
        }

        public override Stream OpenRead(string path)
        {
            if (Path.GetFullPath(path) == Path.GetFullPath(file))
            {
                Reads++;
                Asked++;

                if (Denied)
                {
                    throw new UnauthorizedAccessException("denied");
                }
            }

            return base.OpenRead(path);
        }
    }

    /// <summary>
    /// A planned class with no entry in the record is told that, and with it what the tree says of its planned home and sites - the home gone, a site planned deleted that stands, one that was to read its home and
    /// was not changed -, so one answer puts all of it right; a site the plan says no end of is not judged, nor one outside the tree looked at. Red where they are told only once an entry is there.
    /// </summary>
    [Fact]
    public void APlannedClassWithNoEntry_IsToldWhatTheTreeSaysOfItToo()
    {
        var planned = new PlannedClass("c-rate", "The rate", "src/Home.cs", "Home", [("src/Old.cs", "Rate", "deleted"), ("src/Gone.cs", "Rate", "deleted"), ("src/Reads.cs", "Rate", "reads-home"), ("src/Open.cs", "Rate", null), ("../out.cs", "Rate", "deleted")], []);
        var asked = new List<string>();
        var proof = RunProof(changed: [], calls: [], declares: (path, symbol) =>
        {
            asked.Add(path);
            return path == "src/Old.cs" ? ClassClosureDeclares.Still : ClassClosureDeclares.No;
        });

        Assert.Equal(
            [
                "class 'c-rate' has no entry in the record",
                "class 'c-rate': the planned home 'Home' in 'src/Home.cs' is not there: name the home as the tree declares it (home) and why it moved (homeMoved)",
                "class 'c-rate': the site 'src/Old.cs' is deleted, but it still declares 'Rate'",
                "class 'c-rate': the site 'src/Reads.cs' reads its home, but the agent changed nothing at it",
                "class 'c-rate': the site '../out.cs' climbs out of the tree with '..': a site is a file of the tree, named by its path from the repository's root, and nothing of it was read",
            ],
            ClassClosureRules.Judge([planned], [], proof).Problems);
        Assert.Equal(["src/Home.cs", "src/Old.cs", "src/Gone.cs"], asked);
        Assert.Equal([("src/Old.cs", "Rate"), ("src/Gone.cs", "Rate"), ("src/Home.cs", "Home")], ClassClosureRules.DeclarationsAsked(ClassClosureRules.Unrecorded([planned], []), proof));
    }

    /// <summary>
    /// A site is a file of the tree, so one whose path is empty or blank is refused at the record's door - a problem that says
    /// so - and never asked of a file system, which would look at the tree's root and find no file there: red where such a
    /// deleted site passes as gone, or a changed one is held to what the agent changed.
    /// </summary>
    [Fact]
    public void ASiteThatNamesNoPath_IsRefusedAtTheRecordsDoor_NeverAskedOfAFile()
    {
        var planned = Class("c-rate", home: "src/Home.cs", symbol: "Home");
        var record = Entry("c-rate", home: "src/Home.cs", sites: [("", "Rate", "deleted"), ("  ", "", "deleted"), ("", "Rate", "reads-home")], searches: [], neighbours: [], tests: [], axes: ["formats"], claim: "The rate holds over all formats");
        var asked = new List<string>();
        var proof = RunProof(changed: [], calls: [], declares: (path, symbol) =>
        {
            asked.Add(path);
            return path == "src/Home.cs" ? ClassClosureDeclares.Still : ClassClosureDeclares.No;
        });

        var judged = ClassClosureRules.Judge([PlannedClass.In(planned)!], [Recorded(record)], proof);

        Assert.Equal(
            Enumerable.Repeat("class 'c-rate': a site names no path: a site is a file of the tree, named by its path from the repository's root", 3),
            judged.Problems.Where(problem => problem.Contains("site", StringComparison.Ordinal)));
        Assert.Equal(["src/Home.cs"], asked);
    }

    /// <summary>
    /// A site or a home is a file of the tree, so a path a record names outside it - one that climbs out with '..', whichever
    /// slash parts it, or one absolute on some platform, a drive's - is refused at the record's door, saying how it leaves the
    /// tree, and never asked of a file system: red where such a deleted site is asked whether it still declares its symbol, or
    /// a home outside the tree passes.
    /// </summary>
    [Fact]
    public void APathOutsideTheTree_IsRefusedAtTheRecordsDoor_NeverAskedOfAFile()
    {
        var planned = Class("c-rate", home: "C:/other/Home.cs", symbol: "Home");
        var record = Entry("c-rate", home: "C:/other/Home.cs", sites: [("../../other/secret.env", "TOKEN", "deleted"), ("src\\..\\..\\other.cs", "Rate", "deleted"), ("D:\\keys\\token.txt", "", "deleted"), ("src/Old.cs", "Rate", "deleted")], searches: [], neighbours: [], tests: [], axes: ["formats"], claim: "The rate holds over all formats");
        var asked = new List<string>();
        var proof = RunProof(changed: [], calls: [], declares: (path, symbol) =>
        {
            asked.Add(path);
            return ClassClosureDeclares.No;
        });

        var judged = ClassClosureRules.Judge([PlannedClass.In(planned)!], [Recorded(record)], proof);

        Assert.Equal(
            [
                "class 'c-rate': the home 'C:/other/Home.cs' is absolute: a home is a file of the tree, named by its path from the repository's root, and nothing of it was read",
                "class 'c-rate': the site '../../other/secret.env' climbs out of the tree with '..': a site is a file of the tree, named by its path from the repository's root, and nothing of it was read",
                "class 'c-rate': the site 'src/../../other.cs' climbs out of the tree with '..': a site is a file of the tree, named by its path from the repository's root, and nothing of it was read",
                "class 'c-rate': the site 'D:/keys/token.txt' is absolute: a site is a file of the tree, named by its path from the repository's root, and nothing of it was read",
            ],
            judged.Problems);
        Assert.Equal(["src/Old.cs"], asked);
        Assert.Equal([("src/Old.cs", "Rate")], ClassClosureRules.DeclarationsAsked([Recorded(record)], proof));
    }

    /// <summary>
    /// A deleted site whose path climbs out of the agent's worktree is refused at the record's door, and the check never looks
    /// at the file it would name or reads it, whatever symbol it names: red where whether that file stands, or whether its text
    /// holds the symbol, is asked - which would tell the agent what lies outside its tree.
    /// </summary>
    [Fact]
    public async Task ADeletedSiteOutsideTheWorktree_IsRefused_AndNothingOfItIsReadOrLookedAt()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("builder");

        var run = ClosureRun(
            kit,
            Class("c-rate", home: "src/Home.cs", symbol: "Home"),
            Entry("c-rate", home: "src/Home.cs", sites: [("../../other/secret.env", "TOKEN", "deleted")], searches: [], neighbours: [], tests: ["RatesTest"], axes: ["formats"], claim: "The rate holds over all formats"));
        var reads = new SiteReads(kit.Harness.FileSystem, Path.Combine(worktree, "../../other/secret.env"));

        Assert.Equal(
            ["class 'c-rate': the site '../../other/secret.env' climbs out of the tree with '..': a site is a file of the tree, named by its path from the repository's root, and nothing of it was read"],
            [.. (await Closure(kit, Weighing(), fileSystem: reads).RunAsync(run, Token)).Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>()).Where(problem => problem.Contains("site", StringComparison.Ordinal))]);
        Assert.Equal(0, reads.Asked);
    }

    /// <summary>
    /// A record's path is held to the place tables an agent's value is (AgentValuePlaces), never to a rule of its own: a deleted
    /// site reached through a link the worktree holds out of it is refused at the record's door, saying where it leads, and
    /// nothing of it is looked at or read, by the check's questions or its search for a pin's tests: red where only a path's
    /// text is judged, and the file beyond the link is asked whether it holds the symbol.
    /// </summary>
    [Fact]
    public async Task ADeletedSiteThroughALinkOutOfTheWorktree_IsRefused_AndNothingOfItIsReadOrLookedAt()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var outside = new TempDirectory();
        _made.Add(outside);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("builder");
        outside.WriteFile("x.env", "TOKEN=1\n");
        Directory.CreateDirectory(Path.Combine(worktree, "vendor"));
        TestLinks.DirectoryLink(Path.Combine(worktree, "vendor", "shared"), outside.Path);

        var run = ClosureRun(
            kit,
            Class("c-rate", home: "src/Home.cs", symbol: "Home"),
            Entry("c-rate", home: "src/Home.cs", sites: [("vendor/shared/x.env", "TOKEN", "deleted")], searches: [], neighbours: [], tests: ["RatesTest"], axes: ["formats"], claim: "The rate holds over all formats"));
        var reads = new SiteReads(kit.Harness.FileSystem, Path.Combine(worktree, "vendor", "shared", "x.env"));
        var leads = Path.Combine(kit.Harness.FileSystem.ResolveLinks(outside.Path), "x.env");

        Assert.Equal(
            [$"class 'c-rate': the site 'vendor/shared/x.env' is no place the agent's own file tools may read ('{Path.Combine(worktree, "vendor", "shared", "x.env")}' leads to '{leads}', outside the roots of this agent: {worktree}): a site is a file of the tree, named by its path from the repository's root, and nothing of it was read"],
            [.. (await Closure(kit, Weighing(), fileSystem: reads).RunAsync(run, Token)).Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>()).Where(problem => problem.Contains("site", StringComparison.Ordinal))]);
        Assert.Equal(0, reads.Asked);
    }

    /// <summary>
    /// A record's path a read of the agent's policy refuses - a <c>Read</c> restriction of <c>agentPolicy.restrictions</c> - is
    /// refused at the record's door in the policy's own words, and nothing of it is read, nor looked at but once by the policy
    /// itself, which follows the path's links to decide it: red where the check tells the agent whether a file its own tools may
    /// not read still holds a value, or a home there passes.
    /// </summary>
    [Fact]
    public async Task ARecordsPathTheAgentsPolicyDeniesARead_IsRefused_AndNothingOfItIsReadOrLookedAt()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("builder");
        var config = Path.Combine(kit.Main, ".harness-config", "config.json");
        File.WriteAllText(config, File.ReadAllText(config).Replace("\"worktrees\":", "\"agentPolicy\": { \"restrictions\": [\"Read(secrets/**)\"] },\n  \"worktrees\":", StringComparison.Ordinal));
        OrchestrationKit.Write(worktree, "secrets/prod.env", "KEY=\"rate-key-1\"\n");

        var run = ClosureRun(
            kit,
            Class("c-rate", home: "secrets/Home.cs", symbol: "Home"),
            Entry("c-rate", home: "secrets/Home.cs", sites: [("secrets/prod.env", "\"rate-key-1\"", "deleted")], searches: [], neighbours: [], tests: ["RatesTest"], axes: ["formats"], claim: "The rate holds over all formats"));
        var reads = new SiteReads(kit.Harness.FileSystem, Path.Combine(worktree, "secrets", "prod.env"));

        Assert.Equal(
            [
                $"class 'c-rate': the home 'secrets/Home.cs' is no place the agent's own file tools may read ('{Path.Combine(worktree, "secrets", "Home.cs")}' is denied by Read(secrets/**), a restriction of agentPolicy.restrictions): a home is a file of the tree, named by its path from the repository's root, and nothing of it was read",
                $"class 'c-rate': the site 'secrets/prod.env' is no place the agent's own file tools may read ('{Path.Combine(worktree, "secrets", "prod.env")}' is denied by Read(secrets/**), a restriction of agentPolicy.restrictions): a site is a file of the tree, named by its path from the repository's root, and nothing of it was read",
            ],
            [.. (await Closure(kit, Weighing(), fileSystem: reads).RunAsync(run, Token)).Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>()).Where(problem => problem.Contains("secrets/", StringComparison.Ordinal))]);
        Assert.Equal((0, 0, 1), (reads.Reads, reads.Looks, reads.Asked));
    }

    /// <summary>
    /// A path the agent changed that its own file tools may not read is never read, nor looked at but once by the policy itself,
    /// which follows its links to decide it, and is named where a pin's test
    /// no file read writes would otherwise be said undeclared: it may write it, so the test is untold, with why. Red where the
    /// path is passed over in silence: the test was said not declared, though a file the agent changed was never read.
    /// </summary>
    [Fact]
    public async Task APathTheAgentChangedThatItMayNotRead_LeavesATestNoFileWritesUntold_NeverReadItself()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await HomedAgentAsync(kit);
        var config = Path.Combine(kit.Main, ".harness-config", "config.json");
        File.WriteAllText(config, File.ReadAllText(config).Replace("\"worktrees\":", "\"agentPolicy\": { \"restrictions\": [\"Read(secrets/**)\"] },\n  \"worktrees\":", StringComparison.Ordinal));
        OrchestrationKit.Write(worktree, "docs/page.md", "nothing\n");
        OrchestrationKit.Write(worktree, "secrets/RatesTest.cs", "class RatesTest { }\n");

        var run = ClosureRun(
            kit,
            Class("c-rate", home: "src/Home.cs", symbol: "Home"),
            Entry("c-rate", home: "src/Home.cs", sites: [], searches: [], neighbours: [], tests: ["RatesTest"], axes: ["formats"], claim: "The rate holds over all formats"));
        var file = Path.Combine(worktree, "secrets", "RatesTest.cs");
        var reads = new SiteReads(kit.Harness.FileSystem, file);

        Assert.Equal(
            [$"class 'c-rate': whether the test 'RatesTest' of the pin is declared in the worktree cannot be told: no run of the tree as it is told it, no file read writes it, and the text of 'secrets/RatesTest.cs' was not read: it is no place the agent's own file tools may read ('{file}' is denied by Read(secrets/**), a restriction of agentPolicy.restrictions)"],
            [.. (await Closure(kit, Weighing("docs/page.md", "secrets/RatesTest.cs"), fileSystem: reads).RunAsync(run, Token)).Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())]);
        Assert.Equal((0, 0, 1), (reads.Reads, reads.Looks, reads.Asked));
    }

    /// <summary>
    /// A record's site judged readable is read only as the agent's own file tools open a file (AgentValueReach.OpenRead): where
    /// the open file stands decided again by the same place tables, so a link out of the worktree put on its way after the
    /// judgement - as the file is opened - reaches nothing: the site is untold, saying where its file was opened - or, where
    /// nothing stands beyond the link and the open finds nothing, where the link leads, as its place decided again then says -
    /// nothing of it read, nor opened again; and a test of the pin no other file writes cannot be told undeclared, the file named once with
    /// why, with the first such test, and that test with the next. Red where the check reads a site by its path after the
    /// judgement, and tells the agent what the file beyond the link holds; where an open that found nothing beyond it is said
    /// of the tree, or fails the check; or where a test is said undeclared though a file its name was sought in was not read.
    /// </summary>
    /// <param name="beyond">Whether a file stands where the link leads.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADeletedSiteALinkOutIsPutOnTheWayOf_AfterItsJudgement_IsReadAsNothing(bool beyond)
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var outside = new TempDirectory();
        _made.Add(outside);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("builder");
        OrchestrationKit.Write(worktree, "vendor/shared/x.env", "OTHER=1\n");

        var run = ClosureRun(
            kit,
            Class("c-rate", home: "src/Home.cs", symbol: "Home"),
            Entry("c-rate", home: "src/Home.cs", sites: [("vendor/shared/x.env", "TOKEN", "deleted")], searches: [], neighbours: [], tests: ["RatesTest", "RatesFormatsTest"], axes: ["formats"], claim: "The rate holds over all formats"));
        var file = Path.Combine(worktree, "vendor/shared/x.env");
        var linked = new LinkedOutWhenOpened(kit.Harness.FileSystem, file, Path.Combine(worktree, "vendor", "shared"), outside.Path);
        var refused = $"'{Path.GetFullPath(file)}' leads to '{Path.Combine(kit.Harness.FileSystem.ResolveLinks(outside.Path), "x.env")}', outside the roots of this agent: {worktree}";

        if (beyond)
        {
            outside.WriteFile("x.env", "TOKEN=1\n");
            using var probe = kit.Harness.FileSystem.OpenRead(Path.Combine(outside.Path, "x.env"));
            var opened = kit.Harness.FileSystem.FinalPathOf(probe);
            refused = $"'{file}' was opened as '{opened}', where a link put on its way after it was decided leads; nothing was read: '{opened}' is where the open file stands, outside the roots of this agent: {worktree}";
        }

        Assert.Equal(
            [
                $"class 'c-rate': the site 'vendor/shared/x.env' is deleted, but whether it still declares 'TOKEN' cannot be told: the run holds no codebase graph of its worktree, and its text was not read: {refused}",
                $"class 'c-rate': whether the test 'RatesTest' of the pin is declared in the worktree cannot be told: no run of the tree as it is told it, no file read writes it, and the text of 'vendor/shared/x.env' was not read: {refused}",
                "class 'c-rate': whether the test 'RatesFormatsTest' of the pin is declared in the worktree cannot be told: no run of the tree as it is told it, no file read writes it, and the files whose text was not read are named with the test 'RatesTest' of class 'c-rate'",
            ],
            [.. (await Closure(kit, Weighing(), fileSystem: linked).RunAsync(run, Token)).Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>()).Where(problem => problem.Contains("vendor/shared", StringComparison.Ordinal) || problem.Contains("of the pin", StringComparison.Ordinal))]);
        Assert.Equal(1, linked.Opens);
    }

    /// <summary>
    /// A link in the worktree that leads to a directory of it, or to nothing, holds no file: a home at one is not there, a site that
    /// reads its home, a deleted site and a path the agent changed at one write no name and leave nothing untold, and the check judges the rest - the deletion
    /// passes, and a pin's test no file writes is not declared. Red where such a link is taken for a file that stands: its open
    /// failed the whole check, and the check made at the builder's answer said no problem at all.
    /// </summary>
    /// <param name="leads">What the link leads to: a directory that is there, or nothing.</param>
    [Theory]
    [InlineData("docs/v2")]
    [InlineData("docs/gone")]
    public async Task ALinkThatLeadsToNoFile_HoldsNone_AndTheRestIsJudged(string leads)
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await HomedAgentAsync(kit);
        OrchestrationKit.Write(worktree, "docs/v2/page.md", "RatesTest\n");
        Directory.CreateDirectory(Path.Combine(worktree, "docs", "gone"));

        foreach (var name in new[] { "home", "kept", "old", "whole", "changed" })
        {
            TestLinks.DirectoryLink(Path.Combine(worktree, "docs", name), Path.Combine(worktree, leads.Replace('/', Path.DirectorySeparatorChar)));
        }

        Directory.Delete(Path.Combine(worktree, "docs", "gone"));

        var run = ClosureRun(
            kit,
            Class("c-rate", home: "docs/home", symbol: "Home"),
            Entry("c-rate", home: "docs/home", sites: [("docs/kept", "Kept", "reads-home"), ("docs/old", "Old", "deleted"), ("docs/whole", "", "deleted")], searches: [], neighbours: [], tests: ["RatesTest"], axes: ["formats"], claim: "The rate holds over all formats"));
        IReadOnlyList<string> expected =
        [
            "class 'c-rate': the planned home 'Home' in 'docs/home' is not there: name the home as the tree declares it (home) and why it moved (homeMoved)",
            "class 'c-rate': the test 'RatesTest' of the pin is told by no run of the tree as it is, and neither the codebase graph nor a file read holds its name: write it whole, as the leg's reports or list_tests give it, and run it once with measure on the tree as it is",
        ];

        Assert.Equal(expected, [.. (await Closure(kit, Weighing("docs/kept", "docs/changed")).RunAsync(run, Token)).Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())]);

        // At the answer the test waits on the run's own tests, which may tell it yet.
        Assert.Equal(expected[0], Assert.Single(await Closure(kit, Weighing("docs/kept", "docs/changed")).AnswerProblemsAsync(run, Token)));
    }

    /// <summary>
    /// Whether a deleted whole-file site's file stands is looked at only where the same place tables decide its place again as
    /// it is looked at, and then through the directories held from the tree's root (AgentValueReach.Standing): a link out of the
    /// worktree put on its way after the judgement - as its path is resolved the first, the second, the third or the fourth time,
    /// for the judgement and for the look, or as another file is read before the whole file's presence is asked - tells nothing of whether a file stands where it leads: the site is untold, saying where the link
    /// leads, alike whether a file stands there or none does; and a pin's test sought in it is untold for it, the file never
    /// read. Red where the check looks at a site by its path after the judgement, or by a place it decided before the reads: the
    /// file beyond the link is said to stand, and one gone beyond it passes the site as deleted, or the test is said undeclared.
    /// </summary>
    /// <param name="beyond">Whether a file stands where the link leads.</param>
    /// <param name="resolves">The time the file's path is resolved at which the link is put; 0 where it is put as the home is opened.</param>
    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    [InlineData(false, 2)]
    [InlineData(true, 3)]
    [InlineData(false, 3)]
    [InlineData(true, 4)]
    [InlineData(false, 4)]
    public async Task ADeletedWholeFileALinkOutIsPutOnTheWayOf_AfterItsJudgement_IsUntold_WhateverStandsBeyondIt(bool beyond, int resolves)
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var outside = new TempDirectory();
        _made.Add(outside);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("builder");

        if (beyond)
        {
            outside.WriteFile("x.env", "TOKEN=1\n");
        }

        OrchestrationKit.Write(worktree, "vendor/shared/x.env", "OTHER=1\n");
        OrchestrationKit.Write(worktree, "src/Home.cs", "class Home\n{\n}\n");

        var run = ClosureRun(
            kit,
            Class("c-rate", home: "src/Home.cs", symbol: "Home"),
            Entry("c-rate", home: "src/Home.cs", sites: [("vendor/shared/x.env", "", "deleted")], searches: [], neighbours: [], tests: ["RatesTest"], axes: ["formats"], claim: "The rate holds over all formats"));
        var file = Path.Combine(worktree, "vendor/shared/x.env");
        var leads = Path.Combine(kit.Harness.FileSystem.ResolveLinks(outside.Path), "x.env");
        var linked = new LinkedOutWhenLooked(kit.Harness.FileSystem, file, resolves, Path.Combine(worktree, "src/Home.cs"), Path.Combine(worktree, "vendor", "shared"), outside.Path);

        var refused = $"'{Path.GetFullPath(file)}' leads to '{leads}', outside the roots of this agent: {worktree}";

        Assert.Equal(
            [
                $"class 'c-rate': the site 'vendor/shared/x.env' is deleted, but whether it still declares 'Home' cannot be told: whether the file stands was not looked at: {refused}",
                $"class 'c-rate': whether the test 'RatesTest' of the pin is declared in the worktree cannot be told: no run of the tree as it is told it, no file read writes it, and the text of 'vendor/shared/x.env' was not read: {refused}",
            ],
            [.. (await Closure(kit, Weighing(), fileSystem: linked).RunAsync(run, Token)).Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>()).Where(problem => problem.Contains("vendor/shared", StringComparison.Ordinal))]);
        Assert.True(linked.Linked);
    }

    /// <summary>
    /// What an open that failed met is told by the file looked at again: a site deleted as it is opened, or whose place a
    /// directory took, holds no name - its text no longer there, and a test of the pin no file writes not declared - and one the
    /// open did not find, though it stands, changed while it was read: the site and the test are untold, saying so. Red where a
    /// file gone, or a directory in its place, fails the check, or where one that stands is said to be gone and the test undeclared.
    /// </summary>
    /// <param name="met">What the first open meets.</param>
    [Theory]
    [InlineData("deleted")]
    [InlineData("directory")]
    [InlineData("missed")]
    public async Task ADeletedSitesFile_NotOpenedAsItWasLookedAt_IsToldByTheLookMadeAgain(string met)
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("builder");
        OrchestrationKit.Write(worktree, "vendor/shared/x.env", "OTHER=1\n");

        var run = ClosureRun(
            kit,
            Class("c-rate", home: "src/Home.cs", symbol: "Home"),
            Entry("c-rate", home: "src/Home.cs", sites: [("vendor/shared/x.env", "TOKEN", "deleted")], searches: [], neighbours: [], tests: ["RatesTest"], axes: ["formats"], claim: "The rate holds over all formats"));
        var opened = new MetWhenOpened(kit.Harness.FileSystem, Path.Combine(worktree, "vendor/shared/x.env"), met);
        var why = met == "missed" ? "it changed while it was read" : "it is no longer there";

        Assert.Equal(
            [
                $"class 'c-rate': the site 'vendor/shared/x.env' is deleted, but whether it still declares 'TOKEN' cannot be told: the run holds no codebase graph of its worktree, and its text was not read: {why}",
                met == "missed"
                    ? $"class 'c-rate': whether the test 'RatesTest' of the pin is declared in the worktree cannot be told: no run of the tree as it is told it, no file read writes it, and the text of 'vendor/shared/x.env' was not read: {why}"
                    : "class 'c-rate': the test 'RatesTest' of the pin is told by no run of the tree as it is, and neither the codebase graph nor a file read holds its name: write it whole, as the leg's reports or list_tests give it, and run it once with measure on the tree as it is",
            ],
            [.. (await Closure(kit, Weighing(), fileSystem: opened).RunAsync(run, Token)).Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>()).Where(problem => problem.Contains("vendor/shared", StringComparison.Ordinal) || problem.Contains("of the pin", StringComparison.Ordinal))]);
        Assert.Equal(1, opened.Opens);
    }

    /// <summary>The real file system, but that one file, first opened, is deleted, a directory put in its place, or not found though it stands; which counts its opens.</summary>
    private sealed class MetWhenOpened(DssHarness.Core.FileSystem.IFileSystem inner, string file, string met) : PassThroughFileSystem(inner)
    {
        public int Opens { get; private set; }

        public override Stream OpenRead(string path)
        {
            if (Path.GetFullPath(path) == Path.GetFullPath(file) && Opens++ == 0)
            {
                if (met == "missed")
                {
                    throw new FileNotFoundException("not there for a moment", path);
                }

                File.Delete(file);

                if (met == "directory")
                {
                    Directory.CreateDirectory(file);
                }
            }

            return base.OpenRead(path);
        }
    }

    /// <summary>
    /// A link put on a file's way as it is judged, that leads to a place in the tree the agent may read, is the file there, or
    /// none: the site is answered by that file's text, and where nothing stands there the deletion passes. Red where such a link
    /// leaves the site untold, or where the file it took the place of answers.
    /// </summary>
    /// <param name="beyond">Whether a file stands where the link leads.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADeletedSiteALinkInTheTreeIsPutOnTheWayOf_IsTheFileItLeadsTo_OrNone(bool beyond)
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("builder");
        OrchestrationKit.Write(worktree, "vendor/shared/x.env", "OTHER=1\n");
        OrchestrationKit.Write(worktree, beyond ? "vendor/other/x.env" : "vendor/other/y.env", "TOKEN=1\n");

        var run = ClosureRun(
            kit,
            Class("c-rate", home: "src/Home.cs", symbol: "Home"),
            Entry("c-rate", home: "src/Home.cs", sites: [("vendor/shared/x.env", "TOKEN", "deleted")], searches: [], neighbours: [], tests: ["RatesTest"], axes: ["formats"], claim: "The rate holds over all formats"));
        var linked = new LinkedOutWhenLooked(kit.Harness.FileSystem, Path.Combine(worktree, "vendor/shared/x.env"), resolves: 1, Path.Combine(worktree, "src/Home.cs"), Path.Combine(worktree, "vendor", "shared"), Path.Combine(worktree, "vendor", "other"));

        const string Undeclared = "class 'c-rate': the test 'RatesTest' of the pin is told by no run of the tree as it is, and neither the codebase graph nor a file read holds its name: write it whole, as the leg's reports or list_tests give it, and run it once with measure on the tree as it is";
        const string Held = "class 'c-rate': the site 'vendor/shared/x.env' is deleted, but whether it still declares 'TOKEN' cannot be told: the run holds no codebase graph of its worktree, and its text holds 'TOKEN'";
        List<string> expected = beyond ? [Held, Undeclared] : [Undeclared];

        Assert.Equal(
            expected,
            [.. (await Closure(kit, Weighing(), fileSystem: linked).RunAsync(run, Token)).Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>()).Where(problem => problem.Contains("vendor/shared", StringComparison.Ordinal) || problem.Contains("of the pin", StringComparison.Ordinal))]);
        Assert.True(linked.Linked);
    }

    /// <summary>
    /// A deleted site only its file's presence answers - a whole file, or a symbol that is one of its lines - is looked at as the
    /// judgement asks it: a file written again while another was read still stands, and is said to. Red where it is looked at
    /// before the texts are read, and that look kept: the file that stands passes as deleted.
    /// </summary>
    /// <param name="symbol">The site's symbol.</param>
    /// <param name="said">What the site is asked for, and why it cannot be told.</param>
    [Theory]
    [InlineData("", "'Home' cannot be told: the file still stands, and the record names no symbol of it")]
    [InlineData("src/Old.cs:12", "'src/Old.cs:12' cannot be told: the file still stands, and the symbol is a file's line, which says where a declaration stood and never what stands there now")]
    public async Task ADeletedSiteWrittenAgainWhileAnotherFileIsRead_StillStands(string symbol, string said)
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await kit.CreateAgentAsync("builder");
        OrchestrationKit.Write(worktree, "src/Home.cs", "class Home\n{\n}\n");

        var run = ClosureRun(
            kit,
            Class("c-rate", home: "src/Home.cs", symbol: "Home"),
            Entry("c-rate", home: "src/Home.cs", sites: [("src/Old.cs", symbol, "deleted")], searches: [], neighbours: [], tests: ["RatesTest"], axes: ["formats"], claim: "The rate holds over all formats"));
        var files = new WrittenWhenOpened(kit.Harness.FileSystem, Path.Combine(worktree, "src/Home.cs"), Path.Combine(worktree, "src/Old.cs"));

        Assert.Equal(
            [$"class 'c-rate': the site 'src/Old.cs' is deleted, but whether it still declares {said}"],
            [.. (await Closure(kit, Weighing(), fileSystem: files).RunAsync(run, Token)).Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>()).Where(problem => problem.Contains("src/Old.cs", StringComparison.Ordinal))]);
        Assert.True(File.Exists(Path.Combine(worktree, "src/Old.cs")));
    }

    /// <summary>The real file system, which writes one file as another is opened.</summary>
    private sealed class WrittenWhenOpened(DssHarness.Core.FileSystem.IFileSystem inner, string opened, string written) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path)
        {
            if (Path.GetFullPath(path) == Path.GetFullPath(opened))
            {
                File.WriteAllText(written, "class Old\n{\n}\n");
            }

            return base.OpenRead(path);
        }
    }

    /// <summary>
    /// The real file system, which puts a link out of the tree in place of the directory one file stands in once that file's
    /// path is resolved the <paramref name="resolves"/>th time - as it is judged, or as it is decided again to be looked at - or,
    /// where that is 0, as another file is opened.
    /// </summary>
    private sealed class LinkedOutWhenLooked(DssHarness.Core.FileSystem.IFileSystem inner, string file, int resolves, string other, string directory, string outside) : PassThroughFileSystem(inner)
    {
        private int _resolved;

        public bool Linked { get; private set; }

        public override Stream OpenRead(string path)
        {
            if (resolves == 0 && !Linked && Path.GetFullPath(path) == Path.GetFullPath(other))
            {
                PutLink();
            }

            return base.OpenRead(path);
        }

        private void PutLink()
        {
            Linked = true;
            Directory.Move(directory, directory + ".held");
            TestLinks.DirectoryLink(directory, outside);
        }

        public override string ResolveLinks(string path)
        {
            var resolved = base.ResolveLinks(path);

            if (Path.GetFullPath(path) == Path.GetFullPath(file) && ++_resolved == resolves)
            {
                PutLink();
            }

            return resolved;
        }
    }

    /// <summary>
    /// The real file system, which puts a link out of the tree in place of the directory one file stands in as that file is
    /// first opened - after its path was judged - and counts the file's opens.
    /// </summary>
    private sealed class LinkedOutWhenOpened(DssHarness.Core.FileSystem.IFileSystem inner, string file, string directory, string outside) : PassThroughFileSystem(inner)
    {
        public int Opens { get; private set; }

        public override Stream OpenRead(string path)
        {
            if (Path.GetFullPath(path) == Path.GetFullPath(file) && Opens++ == 0)
            {
                Directory.Move(directory, directory + ".held");
                TestLinks.DirectoryLink(directory, outside);
            }

            return base.OpenRead(path);
        }
    }

    /// <summary>
    /// A record of many classes is judged in steps that grow with it and the plan together: the plan's classes, the record's, the
    /// registry's arms, the listed arms, the measure calls and the paths touched each read a set number of times, and looked up by
    /// name from then on. Red where an entry looks through every planned class, arm, call or path, or a planned class through
    /// every entry: the steps grow with the one times the other.
    /// </summary>
    [Fact]
    public void AJudgementOfManyClasses_TakesStepsLinearInTheRecordAndThePlan()
        => LinearWork.Holds(
            size =>
            {
                static string Named(string what, int at) => $"{what}-{at:D6}";
                static string Home(int at) => $"src/{Named("Home", at)}.cs";

                var each = Enumerable.Range(0, size).ToList();
                var planned = DssHarness.Core.Work.Looked<PlannedClass>([.. each.Select(at => PlannedClass.In(Class(Named("c", at), home: Home(at), symbol: "Home"))!)]);
                var record = DssHarness.Core.Work.Looked<ClassClosureRecord>(
                [
                    .. each.Select(at => Recorded(Entry(Named("c", at), home: Home(at), sites: [], searches: [], neighbours: [("cell", Named("call", at), "passed", "")], tests: [], axes: ["formats"], claim: "The rate holds over all formats")) with { ArmId = Named("arm", at) }),
                ]);
                var measures = each.ToDictionary(at => Named("call", at), at => new ClassClosureMeasure("measure.json", new ClassClosureMeasured("leg", [Named("Test", at)], "cell", "passed", DateTime.UnixEpoch.AddSeconds(at))));
                var proof = RunProof(changed: [], calls: [], measures: new LookedMap<ClassClosureMeasure>(measures)) with
                {
                    Arms = DssHarness.Core.Work.Looked<(string Id, string Site)>([.. each.Select(at => (Named("ARM", at), Home(at)))]),
                    ListedArms = DssHarness.Core.Work.Looked<string>([.. each.Select(at => Named("arm", at))]),
                    TouchesByOthers = new LookedMap<int>(each.ToDictionary(Home, _ => 0)),
                    TouchesAll = new LookedMap<int>(each.ToDictionary(Home, _ => 1)),
                };

                return () =>
                {
                    var judged = ClassClosureRules.Judge(planned, record, proof);

                    Assert.Empty(judged.Problems);
                    Assert.Equal(size, judged.Touches.Count(touch => touch.All == 1));
                };
            },
            100);

    /// <summary>
    /// A class of many axes is judged in steps that grow with its axes and its claim together: the claim is read once for every
    /// axis, each found by its whole word. Red where each axis is sought by a reading of the claim of its own.
    /// </summary>
    [Fact]
    public void AClaim_IsAskedForEveryAxisAtOnce_InStepsLinearInItAndThem()
        => LinearWork.Holds(
            size =>
            {
                List<string> axes = [.. Enumerable.Range(0, size).Select(at => $"axis_{at:D6}")];
                var record = Recorded(Entry("c-rate", home: "src/Home.cs", sites: [], searches: [], neighbours: [], tests: [], axes: ["formats", .. axes, "missing"], claim: $"The rate holds over formats, {string.Join(", ", axes)}"));
                var proof = RunProof(changed: [], calls: []);

                return () => Assert.Equal(["class 'c-rate': the claim does not name the axis 'missing'"], ClassClosureRules.Judge([PlannedClass.In(Class("c-rate", home: "src/Home.cs", symbol: "Home"))!], [record], proof).Problems);
            },
            100);

    /// <summary>
    /// Many searches that cite one call are judged in steps that grow with them, the classes' names and the call together: the
    /// call's texts are read once for every name of every class, and what they hold is said once a class. Red where each search
    /// reads the call's texts, or each name is sought in them alone: the searches, or the names, times the call.
    /// </summary>
    [Fact]
    public void SearchesThatCiteOneCall_AreAskedOfItsInputAtOnce_InStepsLinearInItAndThem()
        => LinearWork.Holds(
            size =>
            {
                List<string> names = [.. Enumerable.Range(0, size).Select(at => $"Name{at:D6}")];
                var call = new DssHarness.Core.Agents.AgentStreamCall(
                    "look",
                    "graph",
                    new JsonObject { ["symbols"] = new JsonArray([.. names.Select(name => (JsonNode?)$"ask Other{name}")]) },
                    "src/a.cs:1: nothing of the class",
                    Ok: true,
                    Ran: true);
                List<ClassClosureRecord> record =
                [
                    .. new[] { "c-rate", "c-other" }.Select(id => Recorded(Entry(id, home: "src/Home.cs", sites: [.. names.Select(name => ("src/Home.cs", name, "home"))], searches: [.. names.Select(name => ("the data", name, "look"))], neighbours: [], tests: [], axes: ["formats"], claim: "The rate holds over all formats"))),
                ];
                var proof = RunProof(changed: [], calls: [call]);

                return () => Assert.Equal(
                    2,
                    ClassClosureRules.Judge([], record, proof).Problems.Count(problem => problem.Contains("none of the searches it cites is of the class: the call 'look' neither looked for 'Home', 'Name000000'", StringComparison.Ordinal)));
            },
            100);

    /// <summary>
    /// A class's searches are of the class where one of them asked for a name of it - its home's, a site's, planned or
    /// recorded, whole and as the thing it looked for, never a part of a longer text - or found a place in a file of the class,
    /// whatever it was asked by; a name met in an answer tells nothing. Where each found something and none is, the class
    /// was not searched; where one asked otherwise and found nothing, or was read in part, that cannot be told, and is said
    /// beside the record, never refused. Red where a search of another class passes, where a name inside a longer text counts, or
    /// where a search that found nothing is refused.
    /// </summary>
    /// <param name="asked">What the call's pattern was.</param>
    /// <param name="answer">What it answered.</param>
    /// <param name="problem">What is wrong with the record; null where nothing is.</param>
    /// <param name="untold">What could not be told; null where nothing is said.</param>
    [Theory]
    [InlineData("HomeOf", "src/a.cs:1: class HomeOf", "class 'c-rate': none of the searches it cites is of the class: call 7 neither looked for 'Home' or 'Old' by that name alone nor found a place in its files - cite the search that looked for the class's sites", null)]
    [InlineData("Old", "none", null, null)]
    [InlineData(" Old ", "src/a.cs:1: Old()", null, null)]
    [InlineData("\\bOld\\(", "none", null, "class 'c-rate': whether its searches looked for it could not be told: call 7 neither looked for 'Home' or 'Old' by that name alone nor found a place in its files, and one that asked in other words, found nothing or was read in part may have looked for it all the same")]
    [InlineData("the Old one", "src/a.cs:1: the Old one", "class 'c-rate': none of the searches it cites is of the class: call 7 neither looked for 'Home' or 'Old' by that name alone nor found a place in its files - cite the search that looked for the class's sites", null)]
    [InlineData("turnover", "src/a.cs:1: Home.Rate(turnover)", "class 'c-rate': none of the searches it cites is of the class: call 7 neither looked for 'Home' or 'Old' by that name alone nor found a place in its files - cite the search that looked for the class's sites", null)]
    [InlineData("EUR", "Rates.Old, a method (src/Old.cs:12-20)", null, null)]
    [InlineData("EUR", "lib/src/Old.cs:12: EUR", "class 'c-rate': none of the searches it cites is of the class: call 7 neither looked for 'Home' or 'Old' by that name alone nor found a place in its files - cite the search that looked for the class's sites", null)]
    [InlineData("EUR", "src/a.cs:12: EUR, as src/Old.cs: does", "class 'c-rate': none of the searches it cites is of the class: call 7 neither looked for 'Home' or 'Old' by that name alone nor found a place in its files - cite the search that looked for the class's sites", null)]
    [InlineData("EUR", "src/Old.cs:12: if (currency == \"EUR\")", null, null)]
    [InlineData("EUR", "src/Older.cs:12: if (currency == \"EUR\")", "class 'c-rate': none of the searches it cites is of the class: call 7 neither looked for 'Home' or 'Old' by that name alone nor found a place in its files - cite the search that looked for the class's sites", null)]
    [InlineData("turnover", "none", null, "class 'c-rate': whether its searches looked for it could not be told: call 7 neither looked for 'Home' or 'Old' by that name alone nor found a place in its files, and one that asked in other words, found nothing or was read in part may have looked for it all the same")]
    [InlineData("turnover", "call 7\npage 1 of 2 · 90 results · ask again with page: 2 for the next\nsrc/a.cs:1: turnover", null, "class 'c-rate': whether its searches looked for it could not be told: call 7 neither looked for 'Home' or 'Old' by that name alone nor found a place in its files, and one that asked in other words, found nothing or was read in part may have looked for it all the same")]
    public void ASearch_IsOfTheClassItIsCitedFor_WhereItLookedForANameOfItOrFoundAPlaceInItsFiles(string asked, string answer, string? problem, string? untold)
    {
        var entry = Entry("c-rate", home: "src/Home.cs", sites: [], searches: [], neighbours: [], tests: [], axes: ["formats"], claim: "The rate holds over all formats");
        entry["searches"] = new JsonArray(Cited(7, "search_files"));
        var proof = RunProof(changed: [], calls: [new("toolu_1", "search_files", new JsonObject { ["pattern"] = asked }, answer, Ok: true, Ran: true)]) with
        {
            Numbered = [new(7, "toolu_1", "s", "search_files", "{}", "found")],
        };
        var judged = ClassClosureRules.Judge([PlannedClass.In(Class("c-rate", home: "src/Home.cs", symbol: "Home", site: "src/Old.cs"))!], [Recorded(entry)], proof);

        Assert.Equal([.. new[] { problem }.OfType<string>()], judged.Problems.Where(said => !said.Contains("has no after", StringComparison.Ordinal)));
        Assert.Equal([.. new[] { untold }.OfType<string>()], judged.Untold);
    }

    /// <summary>
    /// A home whose name any source holds is looked for as every other: asked by it, alone or with its scope, a search is of
    /// the class though it found nothing; met in an answer, or asked as a kind, the word says nothing of it. Red where the
    /// word met passes, or the word asked does not.
    /// </summary>
    [Theory]
    [InlineData("pattern", "rate", "src/a.cs:1: For each rate", false)]
    [InlineData("kind", "For", "src/a.cs:1: rate", false)]
    [InlineData("pattern", "For", "none", true)]
    [InlineData("symbol", "Rates.For", "none", true)]
    [InlineData("pattern", "rate", "src/Rates.cs:9: public static decimal For(string currency)", true)]
    public void AHomeNamedByAWordAnySourceHolds_IsLookedForByThatNameAlone(string member, string asked, string answer, bool found)
    {
        var entry = Entry("c-rate", home: "src/Rates.cs", sites: [], searches: [], neighbours: [], tests: [], axes: ["formats"], claim: "The rate holds over all formats");
        entry["home"]!["symbol"] = "Rates.For";
        entry["searches"] = new JsonArray(Cited(7, "search_files"));
        var proof = RunProof(changed: [], calls: [new("toolu_1", "search_files", new JsonObject { [member] = asked }, answer, Ok: true, Ran: true)]) with
        {
            Numbered = [new(7, "toolu_1", "s", "search_files", "{}", "found")],
        };

        Assert.Equal(
            found ? [] : ["class 'c-rate': none of the searches it cites is of the class: call 7 neither looked for 'For' by that name alone nor found a place in its files - cite the search that looked for the class's sites"],
            ClassClosureRules.Judge([PlannedClass.In(Class("c-rate", home: "src/Rates.cs", symbol: "Rates.For"))!], [Recorded(entry)], proof).Problems);
    }

    /// <summary>
    /// A record cites a search by the number of its call alone, and a cell by its leg and its tests, whose newest run the check
    /// finds itself and which must have passed; a number
    /// that names no call, or a call of another kind, is refused by its number - and not where the door of the answer says it.
    /// A workflow of 0.7.2 has its agents write each citation as text, which reads as it did, a number written there too. Red
    /// where any of them reads otherwise.
    /// </summary>
    [Fact]
    public void ARecord_CitesItsCallsByTheirNumbersAlone_AndOneOfAnEarlierReleaseByTheirIds()
    {
        JsonObject Of(JsonArray searches, JsonArray neighbours)
        {
            var entry = Entry("c-rate", home: "src/Home.cs", sites: [], searches: [], neighbours: [], tests: [], axes: ["formats"], claim: "The rate holds over all formats");
            entry["searches"] = searches;
            entry["neighbours"] = neighbours;
            return entry;
        }

        static JsonObject Neighbour(string test, string cell = "every cell") => new() { ["cell"] = cell, ["leg"] = "windows", ["tests"] = new JsonArray(test), ["direction"] = "the same", ["form"] = "the same source" };
        static ClassClosureMeasure Made(string cell, string result, int minute) => new("m.json", new ClassClosureMeasured("windows", [cell], cell, result, new DateTime(2026, 12, 22, 1, minute, 0, DateTimeKind.Utc)) { Reported = Named(result, cell) });

        var proof = RunProof(
            changed: [],
            calls: [new("look", "graph", new JsonObject { ["query"] = "Home" }, "src/Home.cs:1", Ok: true, Ran: true), new("built", "build_leg", new JsonObject(), "{}", Ok: true, Ran: true)],
            measures: new Dictionary<string, ClassClosureMeasure>
            {
                ["red"] = Made("rate:a", "failed", 1),
                ["green"] = Made("rate:a", "passed", 2),
                ["still"] = Made("rate:b", "failed", 3),
                ["none"] = Made("rate:c", "unmeasured", 4),
            }) with
        {
            Numbered = [new(1, "look", "s", "graph", "{}", ""), new(2, "built", "s", "build_leg", "{}", ""), new(3, "red", "s", "measure", "{}", ""), new(4, "green", "s", "measure", "{}", ""), new(5, "still", "s", "measure", "{}", ""), new(6, "none", "s", "measure", "{}", "")],
        };

        Assert.Empty(ClassClosureRules.Judge([], [Recorded(Of([Cited(1, "graph")], [Neighbour("rate:a"), Neighbour("rate:a", "another")]))], proof).Problems);

        var wrong = Recorded(Of([Cited(1, "graph"), Cited(2, ""), Cited(9, "")], [Neighbour("rate:none"), Neighbour("rate:b"), Neighbour("rate:c")]));

        Assert.Equal(
            [
                "class 'c-rate': a search cites call 2, a call of build_leg, which searches nothing",
                "class 'c-rate': a search cites call 9, which is not a tool call of this item's stored streams",
                "class 'c-rate': the neighbour 'every cell' is not shown: nothing ran 'rate:none', by that whole name, on the leg 'windows' in the tree as it is - call 5, the newest there, ran the tests 'rate:b': where those show it, name them under tests; else run them once",
                "class 'c-rate': the neighbour 'every cell' is not shown: call 5, the newest to run 'rate:b' on the leg 'windows', answered 'failed'",
                "class 'c-rate': the neighbour 'every cell' is not shown: nothing ran 'rate:c', by that whole name, on the leg 'windows' in the tree as it is - call 5, the newest there, ran the tests 'rate:b': where those show it, name them under tests; else run them once",
            ],
            ClassClosureRules.Judge([], [wrong], proof).Problems);
        Assert.Equal(3, ClassClosureRules.Judge([], [wrong], proof with { NumbersSaid = true }).Problems.Count);

        // A cell nothing measured says why, and counts unmeasured.
        var unmeasured = Recorded(Of([Cited(1, "graph")], [new JsonObject { ["cell"] = "rate:d", ["direction"] = "", ["form"] = "", ["reference"] = "a tool", ["reason"] = "no declared leg" }]));

        Assert.Empty(ClassClosureRules.Judge([], [unmeasured], proof).Problems);
        Assert.Equal((0, 1), (unmeasured.NeighboursMeasured, unmeasured.NeighboursUnmeasured));

        // As a workflow of 0.7.2 has it cited: by the id, by the number written as text, by the words of the answer.
        foreach (var call in new[] { "look", "1", "call 1" })
        {
            Assert.Empty(ClassClosureRules.Judge([], [Recorded(Entry("c-rate", home: "src/Home.cs", sites: [], searches: [("the rate", "rate", call)], neighbours: [("rate:a", "4", "passed", "")], tests: [], axes: ["formats"], claim: "The rate holds over all formats"))], proof).Problems);
        }
    }

    /// <summary>
    /// A record leaves to the plan what is as planned: its class's invariant, its home and each site it does not name are taken
    /// from the plan, a site the builder named otherwise standing as it said it, and a further site of a file taking none of that
    /// file's planned ones away. A class the plan lacks is recorded whole, or refused. Red where a planned site is
    /// left out of what is judged, or the builder's own word for one is overwritten.
    /// </summary>
    [Fact]
    public void ARecord_LeavesToThePlanWhatIsAsPlanned_AndIsJudgedWhole()
    {
        var planned = Class("c-rate", home: "src/Home.cs", symbol: "Home");
        planned["sites"] = new JsonArray(
            Site("src/Home.cs", "Home", "home"), Site("src/Old.cs", "Old", "deleted"), Site("src/Two.cs", "One", "reads-home"), Site("src/Two.cs", "Other", "reads-home"), Site("src/Three.cs", "Here", "deleted"));
        var answered = new JsonArray(
            new JsonObject { ["class"] = "c-rate", ["sites"] = new JsonArray(After("src\\Two.cs", "One", "only-one"), After("src/Three.cs", "There", "deleted"), After("src/New.cs", "Found", "deleted")) },
            new JsonObject { ["class"] = "N1" },
            7);
        var before = answered.ToJsonString();
        var completed = ClassClosureRules.Completed(new JsonArray(planned), answered, StringComparison.Ordinal);

        Assert.Equal(before, answered.ToJsonString());
        Assert.Equal(("the rate is decided in one place", "src/Home.cs", "Home"), (completed[0]!["invariant"]!.GetValue<string>(), completed[0]!["home"]!["path"]!.GetValue<string>(), completed[0]!["home"]!["symbol"]!.GetValue<string>()));
        Assert.Equal(
            ["src\\Two.cs One only-one", "src/Three.cs There deleted", "src/New.cs Found deleted", "src/Home.cs Home home", "src/Old.cs Old deleted", "src/Two.cs Other reads-home", "src/Three.cs Here deleted"],
            completed[0]!["sites"]!.AsArray().Select(site => $"{site!["path"]} {site["symbol"]} {site["after"]}"));

        // A home the work moved: the planned one is not taken as it was, and what became of it is asked.
        var moving = new JsonArray(new JsonObject { ["class"] = "c-rate", ["home"] = new JsonObject { ["path"] = "src/Home.cs", ["symbol"] = "Rates" }, ["homeMoved"] = new JsonObject { ["why"] = "it reads better there" } });
        var elsewhere = ClassClosureRules.Completed(new JsonArray(planned.DeepClone()), moving, StringComparison.Ordinal)[0]!;

        Assert.DoesNotContain(elsewhere["sites"]!.AsArray(), site => site!["symbol"]!.GetValue<string>() == "Home");
        Assert.Contains(
            "class 'c-rate': the site 'src/Home.cs' 'Home' has no after in the record",
            ClassClosureRules.Judge([PlannedClass.In(planned)!], [Recorded(elsewhere)], RunProof(changed: ["src/Two.cs"], calls: [])).Problems);

        // Not completed, a planned site is asked for by its path and its symbol, whatever else of its file the record names.
        var alone = Entry("c-rate", home: "src/Home.cs", sites: [("src/Home.cs", "Home", "home"), ("src/Old.cs", "Old", "deleted"), ("src/Two.cs", "One", "reads-home"), ("src/Three.cs", "There", "deleted")], searches: [], neighbours: [], tests: [], axes: ["formats"], claim: "The rate holds over all formats");

        Assert.Equal(
            ["class 'c-rate': the site 'src/Two.cs' 'Other' has no after in the record", "class 'c-rate': the site 'src/Three.cs' 'Here' has no after in the record"],
            ClassClosureRules.Judge([PlannedClass.In(planned)!], [Recorded(alone)], RunProof(changed: ["src/Two.cs"], calls: [])).Problems);
        Assert.Equal(["{\"class\":\"N1\"}", "7"], [completed[1]!.ToJsonString(), completed[2]!.ToJsonString()]);
        Assert.Contains(
            "class 'N1' is none of the plan's, and its record names no home: a class the plan lacked is recorded whole, its invariant, its home and its sites",
            ClassClosureRules.Judge([], [Recorded(completed[1]!)], RunProof(changed: [], calls: [])).Problems);

        static JsonObject Site(string path, string symbol, string then) => new() { ["path"] = path, ["symbol"] = symbol, ["decides"] = "the rate", ["then"] = then };
        static JsonObject After(string path, string symbol, string after) => new() { ["path"] = path, ["symbol"] = symbol, ["before"] = "", ["after"] = after };
    }

    /// <summary>
    /// A record written by hand is held to the form it always had: its class whole, its arm with its site, its searches and
    /// measurements as they were made; a run's form, which leaves to a plan what no hand has, is refused there.
    /// </summary>
    [Fact]
    public void ARecordWrittenByHand_KeepsItsForm()
    {
        var schema = ClassClosureRules.RecordSchema()!;
        var entry = Entry("c-rate", home: "src/Home.cs", sites: [("src/Home.cs", "Home", "home")], searches: [("the rate", "rate", "rg rate")], neighbours: [("rate:x", "dotnet test", "passed", "")], tests: ["Rate"], axes: ["formats"], claim: "The rate holds over all formats");
        entry["arm"] = new JsonObject { ["id"] = "rate", ["site"] = "src/Home.cs" };

        Assert.Empty(JsonSchemaSubset.Problems(schema, new JsonArray(entry.DeepClone())));

        entry.Remove("sites");
        entry["searches"] = new JsonArray(1);

        Assert.Equal(["$[0]", "$[0].searches[0]"], JsonSchemaSubset.PlacedProblems(schema, new JsonArray(entry)).Select(problem => problem.At.Path()));
    }

    /// <summary>A citation as the output kept holds it.</summary>
    private static JsonObject Cited(int call, string tool) => new() { ["call"] = call, ["tool"] = tool, ["asked"] = "{}", ["found"] = "" };

    /// <summary>Of two planned classes that share an id, the first holds the record to its home. Red where the last does.</summary>
    [Fact]
    public void TwoPlannedClassesOfOneId_HoldTheRecordToTheFirst()
    {
        var record = Recorded(Entry("c-rate", home: "src/Home.cs", sites: [], searches: [], neighbours: [], tests: [], axes: ["formats"], claim: "The rate holds over all formats"));

        Assert.Empty(ClassClosureRules.Judge(
            [PlannedClass.In(Class("c-rate", home: "src/Home.cs", symbol: "Home"))!, PlannedClass.In(Class("c-rate", home: "src/Rate.cs", symbol: "Home"))!],
            [record],
            RunProof(changed: [], calls: [])).Problems);
    }

    /// <summary>A table whose walk is counted, a step each entry it gives; a name looked up in it is none.</summary>
    private sealed class LookedMap<T>(Dictionary<string, T> held) : IReadOnlyDictionary<string, T>
    {
        public T this[string key] => held[key];

        public IEnumerable<string> Keys => held.Keys;

        public IEnumerable<T> Values => held.Values;

        public int Count => held.Count;

        public bool ContainsKey(string key) => held.ContainsKey(key);

        public bool TryGetValue(string key, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out T value) => held.TryGetValue(key, out value);

        public IEnumerator<KeyValuePair<string, T>> GetEnumerator()
        {
            foreach (var entry in held)
            {
                DssHarness.Core.Work.Step();
                yield return entry;
            }
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>
    /// A planned class holds the record to the plan: the record's universe holds every axis the plan's universe says
    /// applies - a further one by its own name - and the claim names each, while an axis the plan says does not apply is
    /// asked of neither; a home other than the planned one is refused unless the record says why it moved; and a deleted
    /// site that names no symbol of its own is judged, and named, by its home's.
    /// </summary>
    [Fact]
    public void APlannedClass_HoldsTheRecordToItsAxesAndItsHome()
    {
        var planned = Class("c-rate", home: "src/Home.cs", symbol: "Home");
        planned["universe"] = Universes.Of(("formats", ["a", "b"]), ("directions", ["in", "out"]), ("region", ["eu", "us"]));
        var moved = Entry("c-rate", home: "src/Rate.cs", sites: [("src/Old.cs", "", "deleted")], searches: [], neighbours: [], tests: [], axes: ["formats"], claim: "The rate holds over all formats");
        var proof = RunProof(changed: [], calls: [], declares: (path, symbol) => path is "src/Old.cs" or "src/Rate.cs" && symbol == "Home" ? ClassClosureDeclares.Still : ClassClosureDeclares.No);

        var judged = ClassClosureRules.Judge([PlannedClass.In(planned)!], [Recorded(moved)], proof);

        Assert.Equal(
            [
                "class 'c-rate': the home is 'Home' in 'src/Rate.cs', not the planned 'Home' in 'src/Home.cs', and the record says not why it moved (homeMoved)",
                "class 'c-rate': the site 'src/Old.cs' is deleted, but it still declares 'Home'",
                "class 'c-rate': the universe leaves out the planned axis 'directions'",
                "class 'c-rate': the universe leaves out the planned axis 'region'",
                "class 'c-rate': the claim does not name the axis 'directions'",
                "class 'c-rate': the claim does not name the axis 'region'",
            ],
            judged.Problems);

        moved["homeMoved"] = new JsonObject { ["why"] = "the rate is decided where the rates are read" };
        moved["universe"]!["axes"]!.AsArray().Add(new JsonObject { ["name"] = "directions", ["values"] = new JsonArray("in", "out") });
        moved["universe"]!["axes"]!.AsArray().Add(new JsonObject { ["name"] = "region", ["values"] = new JsonArray("eu", "us") });
        moved["claim"] = "The rate holds over all formats, both directions and every region";

        Assert.Equal(
            ["class 'c-rate': the site 'src/Old.cs' is deleted, but it still declares 'Home'"],
            ClassClosureRules.Judge([PlannedClass.In(planned)!], [Recorded(moved)], proof).Problems);
    }

    /// <summary>
    /// The claim names an axis by its whole word, never by a longer word that holds it: <c>forms</c> is no word of
    /// "platforms", so a claim over every target "on both platforms" leaves the planned axis of forms unnamed, and a claim
    /// that names forms - beside a word of punctuation, as a sentence writes it - names it. The plan's further axes are
    /// held so too: <c>region</c> is no word of "regions".
    /// </summary>
    [Fact]
    public void TheClaim_NamesAnAxisByItsWholeWord_NeverByALongerWordThatHoldsIt()
    {
        var planned = Class("c-rate", home: "src/Home.cs", symbol: "Home");
        planned["universe"] = Universes.Of(("targets", ["linux", "windows"]), ("forms", ["declare", "define"]), ("region", ["eu", "us"]));
        var record = Entry("c-rate", home: "src/Home.cs", sites: [], searches: [], neighbours: [], tests: [], axes: ["targets", "forms", "region"], claim: "The rate holds over all targets and their regions, on both platforms");
        var proof = RunProof(changed: [], calls: []);

        Assert.Equal(
            ["class 'c-rate': the claim does not name the axis 'forms'", "class 'c-rate': the claim does not name the axis 'region'"],
            ClassClosureRules.Judge([PlannedClass.In(planned)!], [Recorded(record)], proof).Problems);

        record["claim"] = "The rate holds over all targets, both forms (declare, define) and every region: on both platforms";

        Assert.Empty(ClassClosureRules.Judge([PlannedClass.In(planned)!], [Recorded(record)], proof).Problems);
    }

    /// <summary>
    /// A class's paths are read as the plan check that took them reads them - either separator - and compared as this
    /// machine compares paths, so a path the plan check took is never another file here for its spelling: a plan that
    /// writes the home and the site with backslashes and in another case than git does names the record's home and site
    /// where the machine does not tell case apart, and a record that copies the plan's spelling names the paths git gives
    /// the work - the paths the agent changed, the arm's site and the home's touches. Compared by their every character, a
    /// machine that tells case apart, the separators still read as one and the spellings in another case name other files.
    /// </summary>
    [Fact]
    public void AClassesPaths_AreReadAsThePlanCheckReadsThem_AndComparedAsThisMachineComparesPaths()
    {
        var planned = PlannedClass.In(Class("c-rate", home: "src\\rates\\home.cs", symbol: "Home", site: "src\\rates\\old.cs"))!;
        var gits = Record("src/Rates/Home.cs", "src/Rates/Old.cs");
        var plans = Record("src\\rates\\home.cs", "src\\rates\\old.cs");

        // A machine that does not tell case apart: each spelling is the one file, and the home's touches by other work ask
        // its audit whichever spelling the record keeps.
        foreach (var record in new[] { gits, plans })
        {
            var judged = ClassClosureRules.Judge([planned], [record], Proof(StringComparison.OrdinalIgnoreCase));

            Assert.Empty(judged.Problems);
            Assert.Equal(["class 'c-rate': home touched twice in this run by other work"], judged.Audits);
            Assert.Equal([new ClassClosureTouch("c-rate", record.HomePath, 2, 3)], judged.Touches);
        }

        Assert.Equal(("src/rates/home.cs", "src/rates/old.cs"), (plans.HomePath, plans.Sites.Single().Path));

        // A machine that tells case apart: git's spelling is not the plan's, and the plan's is not the paths git gave the
        // work, whose touches it then has none of.
        var byCase = ClassClosureRules.Judge([planned], [gits], Proof(StringComparison.Ordinal));

        Assert.Equal(
            [
                "class 'c-rate': the home is 'Home' in 'src/Rates/Home.cs', not the planned 'Home' in 'src/rates/home.cs', and the record says not why it moved (homeMoved)",
                "class 'c-rate': the site 'src/rates/old.cs' 'Old' has no after in the record",
            ],
            byCase.Problems);

        var copied = ClassClosureRules.Judge([planned], [plans], Proof(StringComparison.Ordinal));

        Assert.Equal(
            [
                "class 'c-rate': the site 'src/rates/old.cs' reads its home, but the agent changed nothing at it",
                "class 'c-rate': the arm 'rate' mutates 'src/Rates/Home.cs', not the home 'src/rates/home.cs'",
            ],
            copied.Problems);
        Assert.Empty(copied.Audits);
        Assert.Equal([new ClassClosureTouch("c-rate", "src/rates/home.cs", 0, 0)], copied.Touches);

        static ClassClosureRecord Record(string home, string site)
        {
            var entry = Entry("c-rate", home, sites: [(site, "Old", "reads-home")], searches: [], neighbours: [], tests: [], axes: ["formats"], claim: "The rate holds over all formats");
            entry["arm"] = new JsonObject { ["id"] = "rate" };

            return Recorded(entry);
        }

        // The paths git gives the work: what the agent changed, the registry's arm and the home's touches, each spelt as git
        // spells the files.
        static ClassClosureProof Proof(StringComparison comparison)
            => new(
                Changed: ["src/Rates/Old.cs"],
                Calls: new Dictionary<string, DssHarness.Core.Agents.AgentStreamCall>(),
                Measures: new Dictionary<string, ClassClosureMeasure>(),
                Declares: null,
                TestDeclared: null,
                Arms: [("rate", "src/Rates/Home.cs")],
                TouchesByOthers: new Dictionary<string, int> { ["src/Rates/Home.cs"] = 2 },
                TouchesAll: new Dictionary<string, int> { ["src/Rates/Home.cs"] = 3 },
                TouchesRequired: 1,
                HotspotAt: 5,
                ReopenedTwice: null,
                comparison);
    }

    /// <summary>
    /// A run's proof reads none of what it read as given: no change at a site that reads its home is a problem, and a call
    /// its streams do not hold is not made, the streams holding none at all. A manual lane's proof reads them as given, its
    /// command lines - but a search cites a call, a measurement names one, and its record names a class: an empty record
    /// closes no row.
    /// </summary>
    [Fact]
    public void ARunsProof_ReadsNothingAsGiven_AndAHandMadeAgentsRecordStillCitesItsCalls_AndNamesAClass()
    {
        var entry = Recorded(Entry(
            "c-rate",
            home: "src/Home.cs",
            sites: [("src/A.cs", "Read", "reads-home")],
            searches: [("the rate", "rate", "made-up"), ("the readers", "readers", "")],
            neighbours: [("rate:x", "made-up", "passed", ""), ("rate:y", "", "passed", "")],
            tests: [],
            axes: ["formats"],
            claim: "The rate holds over all formats"));

        Assert.Equal(
            [
                "class 'c-rate': the site 'src/A.cs' reads its home, but the agent changed nothing at it",
                "class 'c-rate': the search for 'the rate' cites the call 'made-up', which is not a tool call of this item's stored streams",
                "class 'c-rate': the search for 'the readers' cites no call: a search that was not made does not count",
                "class 'c-rate': the neighbour 'rate:x' is measured by the call 'made-up', which is not a measure call of this item's stored streams",
                "class 'c-rate': the neighbour 'rate:y' is measured by no call",
            ],
            ClassClosureRules.Judge([], [entry], RunProof(changed: [], calls: [])).Problems);

        var manual = ClassClosureProof.Manual(arms: null, StringComparison.Ordinal);

        Assert.True(manual.ByHand);
        Assert.Equal(
            [
                "class 'c-rate': the search for 'the readers' cites no call: a search that was not made does not count",
                "class 'c-rate': the neighbour 'rate:y' is measured by no call",
            ],
            ClassClosureRules.Judge([], [entry], manual).Problems);
        Assert.Equal(
            ["the record names no class: a row closes by the record of each class it closes, and an empty one closes none"],
            ClassClosureRules.Judge([], [], manual).Problems);

        // A run whose item decides no class and whose builder found none answers an empty record, and it passes.
        Assert.True(ClassClosureRules.Judge([], [], RunProof(changed: [], calls: [])).Passed);
    }

    /// <summary>
    /// A record whose count of cells pinned did not read (<see cref="ClassClosureRecord.Read"/>, its
    /// <see cref="ClassClosureRecord.CellsPinned"/> null) is never judged: the judgement refuses it before anything else,
    /// whatever proof it is judged by, rather than judging it as if it counted none - the rule held where the judgement is
    /// made, not left to each caller to keep. Red where the judgement takes it.
    /// </summary>
    [Fact]
    public void ARecordWhoseCellsPinnedDidNotRead_IsRefusedByTheJudgement_NeverJudgedAsCountingNone()
    {
        var (read, unread) = ClassClosureRecord.Read(
            JsonNode.Parse("""{"class":"c-rate","claim":"the rate holds","universe":{"axes":[],"cellsPinned":-1,"cellsArmed":0}}"""),
            JsonPlace.Root,
            Held);

        // The premise: the record is read, its count left as none of its own.
        Assert.NotNull(unread);
        var uncounted = Assert.IsType<ClassClosureRecord>(read);
        Assert.Null(uncounted.CellsPinned);

        foreach (var proof in new[] { RunProof(changed: [], calls: []), ClassClosureProof.Manual(arms: null, StringComparison.Ordinal) })
        {
            var refused = Assert.Throws<ArgumentException>(() => ClassClosureRules.Judge([], [uncounted], proof));

            Assert.Equal("The record of class 'c-rate' holds its cells pinned as no count, and a record whose count does not read is never judged. (Parameter 'record')", refused.Message);
        }
    }

    /// <summary>
    /// The arms a check is given beside the record, as 0.7.2's workflow gives them, are the arms its record names, each class's own, and
    /// no other: an arm the record names that the list leaves out would never be swept, and one listed that no class arms
    /// would be swept for nothing the record claims - both named in one problem. An arm is one id however its case is
    /// written, as the registry keeps them; the order is the answer's own; and a record that arms nothing lists nothing.
    /// </summary>
    [Fact]
    public void TheArmsTheAnswerListsForTheItemsSweep_AreTheArmsItsRecordNames()
    {
        ClassClosureRecord Armed(string id, string? arm)
        {
            var entry = Entry(id, home: "src/Home.cs", sites: [("src/Home.cs", "Home", "home")], searches: [], neighbours: [], tests: [], axes: ["formats"], claim: "The rate holds over all formats");

            if (arm is not null)
            {
                entry["arm"] = new JsonObject { ["id"] = arm };
            }

            return Recorded(entry);
        }

        IReadOnlyList<ClassClosureRecord> record = [Armed("c-rate", "RATE-1"), Armed("c-tax", "TAX-1"), Armed("c-none", null)];

        IReadOnlyList<string> Problems(IReadOnlyList<ClassClosureRecord> judged, IReadOnlyList<string>? listed)
            => ClassClosureRules.Judge([], judged, ClassClosureProof.Manual(arms: null, StringComparison.Ordinal) with { ListedArms = listed }).Problems;

        Assert.Empty(Problems(record, ["TAX-1", "RATE-1"]));
        Assert.Empty(Problems(record, ["rate-1", "Tax-1", "RATE-1"]));
        Assert.Empty(Problems([Armed("c-none", null)], []));
        Assert.Empty(Problems(record, null));
        Assert.Equal(
            ["the arms the answer lists for the item's own sweep are not those its record names: 'TAX-1' armed by the record and not listed; 'FEE-1', 'OLD-2' listed and armed by no class of the record - list each arm the record names, and no other"],
            Problems(record, ["RATE-1", "FEE-1", "OLD-2"]));
        Assert.Equal(
            ["the arms the answer lists for the item's own sweep are not those its record names: 'RATE-1', 'TAX-1' armed by the record and not listed - list each arm the record names, and no other"],
            Problems(record, []));
        Assert.Equal(
            ["the arms the answer lists for the item's own sweep are not those its record names: 'RATE-1' listed and armed by no class of the record - list each arm the record names, and no other"],
            Problems([Armed("c-none", null)], ["RATE-1"]));
    }

    /// <summary>
    /// A neighbour measured by a call is held to what the call's own record says it measured, never to the closing record's
    /// word for it: a call whose record cannot be read is refused, naming where the record is; a call given another
    /// cell shows this one too where its tests ran it, for the cell is the builder's own label; and a call that answered otherwise than the closing record says - failed or
    /// unmeasured where it says passed, or passed where it says a failure was fixed - is refused, naming both. A neighbour
    /// whose call answered its result passes, failed-fixed standing on a call that answered failed:
    /// the measurement showed the failure, and the fix is the item's, shown by a later call of the cell that passed. A
    /// manual lane, whose measurements no stream holds, reads them as given.
    /// </summary>
    [Fact]
    public void ANeighbour_IsHeldToWhatItsMeasureCallsOwnRecordSaysItMeasured()
    {
        var written = new DateTime(2026, 11, 18, 9, 0, 0, DateTimeKind.Utc);
        var entry = Recorded(Entry(
            "c-rate",
            home: "src/Home.cs",
            sites: [("src/Home.cs", "Home", "home")],
            searches: [],
            neighbours:
            [
                ("rate:a", "m-unread", "passed", ""),
                ("rate:b", "m-other", "passed", ""),
                ("rate:c", "m-failed", "passed", ""),
                ("rate:d", "m-unmeasured", "passed", ""),
                ("rate:e", "m-passed-e", "failed-fixed", ""),
                ("rate:f", "m-passed-f", "passed", ""),
                ("rate:g", "m-failed-g", "failed-fixed", ""),
            ],
            tests: [],
            axes: ["formats"],
            claim: "The rate holds over all formats"));
        var unread = Path.Combine("steps", "impl-1", "measures", "m-unread", "measure.json");
        var measures = new Dictionary<string, ClassClosureMeasure>(StringComparer.Ordinal)
        {
            ["m-unread"] = new(unread, null),
            ["m-other"] = new("m-other.json", On("rate:z", "passed", written)),
            ["m-failed"] = new("m-failed.json", On("rate:c", "failed", written)),
            ["m-unmeasured"] = new("m-unmeasured.json", On("rate:d", "unmeasured", written)),
            ["m-passed-e"] = new("m-passed-e.json", On("rate:e", "passed", written)),
            ["m-passed-f"] = new("m-passed-f.json", On("rate:f", "passed", written)),
            ["m-failed-g"] = new("m-failed-g.json", On("rate:g", "failed", written)),
            ["m-passed-g"] = new("m-passed-g.json", On("rate:g", "passed", written.AddMinutes(1))),
        };

        Assert.Equal(
            [
                $"class 'c-rate': the neighbour 'rate:a' is measured by the call 'm-unread', whose record '{unread}' cannot be read",
                "class 'c-rate': the neighbour 'rate:c' is 'passed' in the record, but the call 'm-failed' that measured it answered 'failed'",
                "class 'c-rate': the neighbour 'rate:d' is 'passed' in the record, but the call 'm-unmeasured' that measured it answered 'unmeasured'",
                "class 'c-rate': the neighbour 'rate:e' is 'failed-fixed' in the record, but the call 'm-passed-e' that measured it answered 'passed'",
            ],
            ClassClosureRules.Judge([], [entry], RunProof(changed: [], calls: [], measures: measures)).Problems);

        // A manual lane's measurements are its command lines, read as given.
        Assert.Empty(ClassClosureRules.Judge([], [entry], ClassClosureProof.Manual(arms: null, StringComparison.Ordinal)).Problems);

        // Each measurement as the tool's records name the calls of these: the leg 'windows', the tests 'Rate' and 'Shape'.
        static ClassClosureMeasured On(string cell, string result, DateTime at) => new("windows", ["Rate", "Shape"], cell, result, at);
    }

    /// <summary>
    /// A cell is shown by the newest run of its tests on its leg, which the check finds itself: whatever cell the run was given,
    /// for as many cells as its tests show, by a call that named the test, the unit that holds it, or no test - every test of the
    /// leg - and where the record names no tests, by the pin's. A run on another leg, of another unit or a test beside it shows
    /// nothing, and a later run that failed takes a pass back. Red where a green run is refused for the words it was named by,
    /// which sent a builder to run the same green tests twelve times more (L36).
    /// </summary>
    /// <param name="came">How each name came out, joined by '|': <c>+</c> passed, <c>-</c> skipped, <c>!</c> red.</param>
    /// <param name="pinned">The name the pin gives.</param>
    /// <param name="unshown">What the refusal says; null where the cell is shown.</param>
    [Theory]
    [InlineData("+Ns.RateTests.Holds|+Ns.RateTests", "Ns.RateTests.Holds", null)]
    [InlineData("+Ns.RateTests.Holds|-Ns.RateTests.Rounds|+Ns.RateTests", "Ns.RateTests", null)]
    [InlineData("+suite::rate", "suite::rate", null)]
    [InlineData("+tests/test_rate.py::test_holds[1]|+tests.test_rate.test_holds[1]", "tests/test_rate.py::test_holds[1]", null)]
    [InlineData("+src/rate.test.ts|+rate holds over all formats", "src/rate.test.ts", null)]
    [InlineData("+rate|!rate.slow", "rate", null)]
    [InlineData("+rate.slow|-rate", "rate", "the call 'run' skipped 'rate' on the leg 'windows', and what did not run shows nothing: name a test that runs there, or name the cell unmeasured, with the reason")]
    [InlineData("+rate.slow|!rate", "rate", "the call 'run', the newest to run 'rate' on the leg 'windows', answered 'failed'")]
    [InlineData("+vector: resizing|-vector", "vector", "the call 'run' skipped 'vector'")]
    [InlineData("-Ns.RateTests.Holds|-Ns.RateTests", "Ns.RateTests", "the call 'run' skipped 'Ns.RateTests'")]
    [InlineData("+Ns.RateTests.Holds|+Ns.RateTests", "RateTests.Holds", "nothing ran 'RateTests.Holds', by that whole name, on the leg 'windows' in the tree as it is")]
    [InlineData("+Ns.RateTests.Holds|+Ns.RateTests", "Holds", "nothing ran 'Holds', by that whole name,")]
    [InlineData("+Billing.RateTests.Holds", "Shipping.RateTests.Holds", "nothing ran 'Shipping.RateTests.Holds', by that whole name,")]
    [InlineData("+Ns.RateTests.Rounds|+Ns.RateTests", "Ns.RateTests.Holds", "nothing ran 'Ns.RateTests.Holds', by that whole name,")]
    public void ACell_IsShownByTheNewestRunOfItsTests_WhateverTheRunWasNamed(string came, string pinned, string? unshown)
    {
        var at = new DateTime(2026, 12, 22, 7, 0, 0, DateTimeKind.Utc);
        var entry = Entry("c-rate", home: "src/Home.cs", sites: [], searches: [], neighbours: [], tests: [pinned], axes: ["formats"], claim: "The rate holds over all formats");
        entry["neighbours"] = new JsonArray([.. new[] { "json", "xml", "the opposite direction" }.Select(cell => (JsonNode)new JsonObject { ["cell"] = cell, ["leg"] = "windows", ["direction"] = "the same", ["form"] = "the same source" })]);
        var names = came.Split('|').ToDictionary(name => name[1..], name => name[0] switch { '+' => AgainOutcomes.Passed, '-' => AgainOutcomes.Skipped, _ => AgainOutcomes.Red });
        var green = Run("windows", "passed", at);
        var problems = Judged(("run", green));

        if (unshown is null)
        {
            Assert.Empty(problems);
            Assert.All(Judged(("run", green), ("red", Run("windows", "failed", at.AddMinutes(1)))), problem => Assert.EndsWith($"is not shown: the call 'red', the newest to run '{pinned}' on the leg 'windows', answered 'failed'", problem, StringComparison.Ordinal));
            Assert.Empty(Judged(("red", Run("windows", "failed", at.AddMinutes(-1))), ("run", green), ("none", Run("windows", "unmeasured", at.AddMinutes(1)))));

            // A build that failed failed every test of the leg, and one the reports do not tell of shows nothing.
            Assert.All(Judged(("run", green), ("broken", Broken(at.AddMinutes(1)))), problem => Assert.EndsWith("the call 'broken', the newest to run '" + pinned + "' on the leg 'windows', answered 'failed'", problem, StringComparison.Ordinal));
            Assert.Empty(Judged(("run", green), ("broken", Broken(at.AddMinutes(-1)))));
            Assert.All(
                Judged(("untold", new("m.json", green.Measured! with { Reported = ClassClosureReported.NotTold("its tests write no report") }))),
                problem => Assert.EndsWith($"is not shown: whether the call 'untold' ran '{pinned}' on the leg 'windows' cannot be told, for its tests write no report - a report of each test would tell; without one, name the cell unmeasured, with the reason", problem, StringComparison.Ordinal));
        }
        else
        {
            Assert.Equal(3, problems.Count);
            Assert.All(problems, problem => Assert.Contains(unshown, problem, StringComparison.Ordinal));
        }

        Assert.All(Judged(("elsewhere", Run("linux", "passed", at))), problem => Assert.EndsWith("on the leg 'windows' in the tree as it is - run them there once, for every cell they show", problem, StringComparison.Ordinal));

        ClassClosureMeasure Broken(DateTime written) => new("m.json", new ClassClosureMeasured("windows", ["a unit"], "a cell", "failed", written) { Reported = new(new Dictionary<string, string>(), null, AllRed: true, Failed: true) });

        ClassClosureMeasure Run(string leg, string result, DateTime written) => new("m.json", new ClassClosureMeasured(leg, ["a unit"], "words of the run's own", result, written)
        {
            Reported = result == "unmeasured" ? Named(result) : result == "failed" ? Named(result, [.. names.Keys]) : new(names, ["a unit"]),
        });

        IReadOnlyList<string> Judged(params (string Id, ClassClosureMeasure Run)[] runs)
            => ClassClosureRules.Judge([], [Recorded((JsonObject)entry.DeepClone())], RunProof(changed: [], calls: [], measures: runs.ToDictionary(run => run.Id, run => run.Run))).Problems;
    }

    /// <summary>What a run of <paramref name="names"/> alone, that came to <paramref name="result"/>, reports.</summary>
    private static ClassClosureReported Named(string result, params string[] names)
        => new((result == "unmeasured" ? [] : names).ToDictionary(name => name, _ => result == "failed" ? AgainOutcomes.Red : AgainOutcomes.Passed), result == "unmeasured" ? [] : names, Failed: result == "failed");

    /// <summary>
    /// A run that failed and does not say what is red takes back a pass before it of what it may have run - a unit both ran, or
    /// any where either ran every one - as one that cannot be told, and none of a unit it never ran, nor a pass after it. Red
    /// where an older pass stands beside it.
    /// </summary>
    /// <param name="passed">The units of the run that passed; empty for every one.</param>
    /// <param name="failed">The units of the one that failed; empty for every one.</param>
    /// <param name="after">Whether it ran after the pass.</param>
    /// <param name="shown">Whether the cell is shown.</param>
    [Theory]
    [InlineData("Rate", "Rate", true, false)]
    [InlineData("Rate", "", true, false)]
    [InlineData("", "Shape", true, false)]
    [InlineData("Rate", "Shape", true, true)]
    [InlineData("Rate", "Rate", false, true)]
    public void AFailedRunThatDoesNotSayWhatIsRed_TakesBackAPassOfWhatItMayHaveRun(string passed, string failed, bool after, bool shown)
    {
        var at = new DateTime(2026, 12, 22, 7, 0, 0, DateTimeKind.Utc);
        var entry = Entry("c-rate", home: "src/Home.cs", sites: [], searches: [], neighbours: [], tests: ["Rate.Holds"], axes: ["formats"], claim: "The rate holds over all formats");
        entry["neighbours"] = new JsonArray(new JsonObject { ["cell"] = "json", ["leg"] = "windows", ["direction"] = "the same", ["form"] = "the same source" });
        var measures = new Dictionary<string, ClassClosureMeasure>
        {
            ["green"] = new("m.json", new("windows", ["x"], "a", "passed", at) { Reported = new(new Dictionary<string, string> { ["Rate.Holds"] = AgainOutcomes.Passed }, Units(passed)) }),
            ["crash"] = new("m.json", new("windows", ["x"], "b", "unmeasured", at.AddMinutes(after ? 1 : -1)) { Reported = new(new Dictionary<string, string>(), Units(failed), Failed: true, Untold: "its process crashed") }),
        };

        Assert.Equal(
            shown ? [] : ["class 'c-rate': the neighbour 'json' is not shown: whether 'Rate.Holds' passes on the leg 'windows' cannot be told, for the call 'crash' failed after the run that passed it, and its process crashed: run it there once more"],
            ClassClosureRules.Judge([], [Recorded(entry)], RunProof(changed: [], calls: [], measures: measures)).Problems);

        static IReadOnlyList<string>? Units(string units) => units.Length == 0 ? null : [units];
    }

    /// <summary>Many runs of many units, each with a name of its own and one after it that does not say what is red, are read in steps linear in them.</summary>
    [Fact]
    public void ManyRunsOfManyUnits_AreReadInStepsLinearInThem()
        => LinearWork.Holds(
            size =>
            {
                List<string> units = [.. Enumerable.Range(0, size).Select(at => $"U{at:D6}")];
                var measures = units.Select((unit, at) => (Id: unit, Ran: new ClassClosureMeasured("l", [unit], "c", "passed", DateTime.UnixEpoch.AddSeconds(at)) { Reported = Named("passed", unit) }))
                    .Append(("whole", new ClassClosureMeasured("l", [], "c", "passed", DateTime.UnixEpoch) { Reported = Named("passed", [.. units.Select(unit => $"{unit}.T")]) with { Units = null } }))
                    .Append(("crash", new ClassClosureMeasured("l", [], "c", "failed", DateTime.UnixEpoch.AddDays(1)) { Reported = new(new Dictionary<string, string>(), units, Failed: true, Untold: "it crashed") }))
                    .ToList();

                return () =>
                {
                    var runs = new ClassClosureRuns(null, measures);
                    Assert.All(units, unit => Assert.Equal((ClassClosureTold.Untold, ClassClosureTold.Untold), (runs.Read("l", unit).Told, runs.Read("l", $"{unit}.T").Told)));
                };
            },
            100);

    /// <summary>
    /// How each name came out is read as its runner gives it: from the report the runner wrote, a test by its report's name, and
    /// a unit or a listed name by the runner's own rule of its listing, so a cell names either and is found exactly. Red where a
    /// unit of a runner whose reports name tests otherwise - a file, a node id - is not found, or a name that begins another's
    /// stands for it.
    /// </summary>
    /// <param name="runner">The strategy's type's name.</param>
    /// <param name="report">The stored report.</param>
    /// <param name="unit">A unit, as the runner lists it.</param>
    /// <param name="listed">The name the unit's test is listed by; null where the runner lists none.</param>
    /// <param name="test">The test, as its report names it.</param>
    /// <param name="came">How it came out.</param>
    [Theory]
    [InlineData("PytestShards", "pytest/whole-junit.xml", "tests/test_cart.py::test_value[1]", "tests.test_cart.test_value[1]", "tests.test_cart.test_value[1]", AgainOutcomes.Passed)]
    [InlineData("PytestShards", "pytest/whole-junit.xml", "tests/test_cart.py::test_skips", "tests.test_cart.test_skips", "tests.test_cart.test_skips", AgainOutcomes.Skipped)]
    [InlineData("PytestShards", "pytest/whole-junit.xml", "tests/test_cart.py::test_fails", "tests.test_cart.test_fails", "tests.test_cart.test_fails", AgainOutcomes.Red)]
    [InlineData("GoogleTestShards", "googletest/report.xml", "Math.Adds", "Math.Adds", "Math.Adds", AgainOutcomes.Passed)]
    [InlineData("GoogleTestShards", "googletest/report.xml", "Math.Skips", "Math.Skips", "Math.Skips", AgainOutcomes.Skipped)]
    [InlineData("GoogleTestShards", "googletest/report.xml", "Math.Fails", "Math.Fails", "Math.Fails", AgainOutcomes.Red)]
    [InlineData("CtestShards", "ctest/results.xml", "a b (c) [d].*+?^$|", "a b (c) [d].*+?^$|", "a b (c) [d].*+?^$|", AgainOutcomes.Passed)]
    [InlineData("CtestShards", "ctest/results.xml", "off", "off", "off", AgainOutcomes.Skipped)]
    [InlineData("CtestShards", "ctest/results.xml", "fails", "fails", "fails", AgainOutcomes.Red)]
    [InlineData("JestShards", "jest/report.json", "b.test.js", null, "b.test.js › waits", AgainOutcomes.Skipped)]
    [InlineData("XunitShards", "xunit-v3/T.trx", "Alpha.Plainer", "Alpha.Plainer.One", "Alpha.Plainer.One", AgainOutcomes.Passed)]
    public void EachName_IsFoundAsItsRunnerGivesIt_FromTheReportItWrote(string runner, string report, string unit, string? listed, string test, string came)
    {
        var strategy = DssHarness.Core.Testing.Shards.TestShardStrategies.All.Single(one => one.GetType().Name == runner);
        var listing = new DssHarness.Core.Testing.Shards.TestListing([new DssHarness.Core.Testing.Shards.TestUnit(unit, listed is null ? [] : [new DssHarness.Core.Testing.Shards.ListedTest(listed, listed)])]);
        var names = new NamesCame(strategy, DssHarness.Core.Testing.Shards.ShardedTests.UnitsOf(listing), filtered: false, parts: new HashSet<string>());
        var alone = new NamesCame(strategy, unitOf: null, filtered: false, parts: new HashSet<string>());
        var tests = new List<KeyValuePair<string, bool>>();
        var red = new List<DssHarness.Core.Testing.LegRedTest>();
        var problem = DssHarness.Core.Results.ResultFiles.ReadTests(
            () => File.OpenRead(Path.Combine(Prose.RepositoryRoot(), "tests", "dss-harness-test", "fixtures", "shards", report)),
            read =>
            {
                // A source named from where the tests start, as the harness names it.
                var one = read.Source is { } source ? read with { Source = source.Split('/', '\\')[^1] } : read;
                names.Tell(one);
                alone.Tell(one);

                if (!one.Loaded)
                {
                    tests.Add(new(one.Full, one.Ran || one.Red));
                }

                if (one.Red)
                {
                    red.Add(DssHarness.Core.Testing.LegRedTest.Of(one));
                }
            });

        Assert.Null(problem);

        var ran = Read(names, chosen: true);

        Assert.Equal((came, came), (ran.Came.GetValueOrDefault(unit), ran.Came.GetValueOrDefault(test)));
        Assert.Equal([unit], ran.Units!);

        // Every test of the leg run with nothing listed: each name its report gives, and no part of one.
        var unlisted = Read(alone, chosen: false);

        Assert.Equal((came, null), (unlisted.Came.GetValueOrDefault(test), unlisted.Units));
        Assert.DoesNotContain(test.Split('.')[^1], unlisted.Came.Keys.Except(tests.Select(name => name.Key)));

        ClassClosureReported Read(NamesCame told, bool chosen)
            => ClassClosureReported.Of(
                LedgerDocument.Read(Ledger(new LegEntry
                {
                    Leg = "leg",
                    Verdict = red.Count > 0 ? LegVerdict.Failed : LegVerdict.Passed,
                    Red = red.Count > 0 ? new DssHarness.Core.Testing.LegRed(red) : null,
                    Reported = DssHarness.Core.Testing.LegReported.Of(tests, null).With(NamesCame.Together([told], whole: !chosen)),
                    Affected = chosen ? new AffectedLeg("leg", 1, [new AffectedUnit(unit, "changes", [], [], [])], [], Whole: false) : null,
                }))!.Legs!.Single(),
                measured: true);
    }

    /// <summary>A tree a run stood on, whose files nothing here looks at.</summary>
    private static readonly LegTreeStand Stood = new("h", new Dictionary<string, string>(), new Dictionary<string, LegTreeLeft>());

    /// <summary>
    /// A green run of the run's own test step shows a cell as a measure call does, so a builder that measured nothing needs no run
    /// after a green gate; a red one refuses it, a test its reports name skipped was not run, and a run of a tree edited since is
    /// named as too old and shows nothing, red or green. At the answer, before the run's own tests, what nothing ran waits on them,
    /// while a failure of the tree as it is and a leg nobody declares are said at once. Red where the step's runs are not read,
    /// where an old run speaks, or where a cell is refused that the gate is about to run.
    /// </summary>
    [Fact]
    public void ACell_IsShownByAGreenRunOfTheTreeAsItIs_TheRunsOwnTestsAmongThem_AndWaitsOnThem()
    {
        var at = new DateTime(2026, 12, 22, 7, 0, 0, DateTimeKind.Utc);
        var entry = Entry("c-rate", home: "src/Home.cs", sites: [], searches: [], neighbours: [], tests: ["Ns.RateTests.Holds"], axes: ["formats"], claim: "The rate holds over all formats");
        entry["neighbours"] = new JsonArray(new JsonObject { ["cell"] = "json", ["leg"] = "windows", ["direction"] = "the same", ["form"] = "the same source" });
        const string Said = "class 'c-rate': the neighbour 'json' ";
        const string Failed = Said + "is not shown: the run's own test step, the newest to run 'Ns.RateTests.Holds' on the leg 'windows', answered 'failed'";
        const string Nothing = Said + "is not shown: nothing ran 'Ns.RateTests.Holds', by that whole name, on the leg 'windows' in the tree as it is - ";

        var green = Step("passed", at);

        Assert.Empty(Judged([green]));
        Assert.Equal([Failed], Judged([green, Step("failed", at.AddMinutes(1))]));
        Assert.Empty(Judged([Step("failed", at.AddMinutes(-1)), green]));
        Assert.Equal([$"{Nothing}the run's own test step, the newest there, ran the tests 'Ns.RateTests': where those show it, name them under tests; else run them once"], Judged([green with { Reported = Named("passed", "Ns.RateTests.Rounds") }]));
        Assert.Equal([$"{Nothing}run them there once, for every cell they show"], Judged([]));

        // Edited since: too old, saying what changed, a red one as much as a green one; a run of the tree as it is speaks over both.
        var old = green.On(Stood, new LegTreeMoved("src/Home.cs", 1));

        Assert.Equal([$"{Said}is not shown: the run's own test step, the newest to run 'Ns.RateTests.Holds' on the leg 'windows', is too old, for it ran before 'src/Home.cs' was changed; run it there once more"], Judged([old]));
        Assert.EndsWith("is too old, for it ran before 'src/A.cs' and 2 other file(s) were changed; run it there once more", Assert.Single(Judged([green.On(Stood, new LegTreeMoved("src/A.cs", 3))])), StringComparison.Ordinal);
        Assert.EndsWith("is too old, for the tree it ran on can no longer be compared with the one that is there; run it there once more", Assert.Single(Judged([green.On(Stood, moved: null)])), StringComparison.Ordinal);
        Assert.Empty(Judged([green, Step("failed", at.AddMinutes(1)).On(Stood, new LegTreeMoved("src/Home.cs", 1))]));
        Assert.Equal([Failed], Judged([old with { Written = at.AddMinutes(2) }, Step("failed", at.AddMinutes(1))]));
        Assert.Equal(green, green.On(Stood, new LegTreeMoved(null, 0)));

        // One HEAD moved under is of no one tree, and is no earlier release's, which kept nothing.
        var split = green.On(Stood with { Untold = "HEAD moved while it ran" }, moved: null);

        Assert.EndsWith("is too old, for it ran on no one tree: HEAD moved while it ran; run it there once more", Assert.Single(Judged([split])), StringComparison.Ordinal);
        Assert.Equal((false, true), (split.TreeUnkept, green.On(stood: null, moved: null).TreeUnkept));

        // At the answer the run's own tests are still to come.
        Assert.Empty(Judged([], toCome: true));
        Assert.Empty(Judged([old], toCome: true));
        Assert.Equal([Failed], Judged([Step("failed", at)], toCome: true));
        Assert.Equal([$"{Said}names 'windows', no leg this run's configuration declares: a cell on another reference is named unmeasured, with the reason"], Judged([green], toCome: true, legs: ["linux"]));

        ClassClosureMeasured Step(string result, DateTime written) => new("windows", ["Ns.RateTests"], string.Empty, result, written) { By = "the run's own test step", Reported = Named(result, "Ns.RateTests.Holds") };

        IReadOnlyList<string> Judged(IReadOnlyList<ClassClosureMeasured> runs, bool toCome = false, string[]? legs = null)
            => ClassClosureRules.Judge([], [Recorded((JsonObject)entry.DeepClone())], RunProof(changed: [], calls: [], measures: new Dictionary<string, ClassClosureMeasure>()) with
            {
                StepRuns = [.. runs.Select((run, index) => ($"step{index}", run))],
                TestsToCome = toCome,
                Legs = legs ?? ["windows"],
            }).Problems;
    }

    /// <summary>
    /// The check tells a run of the tree as it is by what its files hold: the test step's green run, whose ledger and tree stand
    /// in its own directory, shows the cell; a file edited since, or a new one, makes it too old, named; put back, or the edit
    /// committed and undone in the commit after, it shows it again, and so does it where the run itself left a file behind. A
    /// measure call's run is held to the same. Red where the tree is told by a clock or by its commit's name alone.
    /// </summary>
    [Fact]
    public async Task ARunIsOfTheTreeAsItIs_WhereTheFilesHoldWhatTheyHeld_WhateverWasDoneBetween()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("builder");
        var tree = kit.Worktree("builder");
        var git = kit.Harness.GitClient;
        var home = Path.Combine(tree, "home.txt");
        await File.WriteAllTextAsync(home, "one\n", Token);
        var before = (await LegTreeStand.OfAsync(git, tree, Token))!;
        await File.WriteAllTextAsync(Path.Combine(tree, "left.txt"), "the run's\n", Token);
        var after = (await LegTreeStand.OfAsync(git, tree, Token))!;
        var step = kit.Layout.AgentStepDirectory("builder", "verify-1");
        await LegTreeStand.KeepAsync(kit.Harness.FileSystem, git, tree, step, before, after, Token);
        var kept = LegTreeStand.Read(kit.Harness.FileSystem, step)!;

        Assert.Equal((null, 0), await Since());

        await File.WriteAllTextAsync(home, "two\n", Token);
        await File.WriteAllTextAsync(Path.Combine(tree, "new.txt"), "new\n", Token);
        Assert.Equal(("home.txt", 2), await Since());

        File.Delete(Path.Combine(tree, "new.txt"));
        await kit.Harness.CommitAllAsync(tree, "edited", Token);
        Assert.Equal(("home.txt", 1), await Since());

        await File.WriteAllTextAsync(home, "one\n", Token);
        Assert.Equal((null, 0), await Since());

        await kit.Harness.CommitAllAsync(tree, "put back", Token);
        Assert.Equal((null, 0), await Since());

        // What the run left is no edit, and neither is taking it away: the tree is as the run found it.
        File.Delete(Path.Combine(tree, "left.txt"));
        Assert.Equal((null, 0), await Since());
        await File.WriteAllTextAsync(Path.Combine(tree, "left.txt"), "another's\n", Token);
        Assert.Equal(("left.txt", 1), await Since());

        // One HEAD moved under keeps that it is of no one tree, and why: it is no run that kept nothing.
        await LegTreeStand.KeepAsync(kit.Harness.FileSystem, git, tree, step, before with { Head = new string('1', 40) }, after, Token);
        var split = LegTreeStand.Read(kit.Harness.FileSystem, step)!;
        Assert.Equal("HEAD moved while it ran", split.Untold);
        Assert.Equal([null], await LegTreeStand.MovedSinceAsync(git, tree, await LegTreeStand.OfAsync(git, tree, Token), [(split, default)], Token));

        // One that kept nothing, and one of a commit that is no longer there, cannot be told.
        Assert.Equal([null, null], await LegTreeStand.MovedSinceAsync(git, tree, await LegTreeStand.OfAsync(git, tree, Token), [(null, default), (kept with { Head = new string('1', 40) }, default)], Token));

        async Task<(string? First, int Count)?> Since()
            => Assert.Single(await LegTreeStand.MovedSinceAsync(git, tree, await LegTreeStand.OfAsync(git, tree, Token), [(kept, default)], Token)) is { } moved ? (moved.First, moved.Count) : null;
    }

    /// <summary>
    /// What one run left excuses no edit for another: a file is as a run held it only where runs alone brought it from there to
    /// what it is, each finding it as the one before left it. A file a run put back to what HEAD holds, or removed, is left by
    /// it too. Red where a run of an edited tree counts for the leavings of a later one.
    /// </summary>
    [Fact]
    public async Task WhatARunLeft_ExcusesAnEditForNoOther_ButAlongTheRunsThemselves()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("builder");
        var tree = kit.Worktree("builder");
        var git = kit.Harness.GitClient;
        var at = new DateTime(2026, 12, 22, 7, 0, 0, DateTimeKind.Utc);
        var runs = new List<(LegTreeStand?, DateTime)>();

        // Two runs in a row format the file: the first held what both made of it. Then it is edited, and a third formats it.
        await RunAsync("a.txt", "one\n", "one.\n");
        await RunAsync("a.txt", null, "one..\n");
        Assert.Equal([0, 0], await CountsAsync());
        await RunAsync("a.txt", "two\n", "two.\n");
        Assert.Equal([1, 1, 0], await CountsAsync());

        // One that takes a new file away, and one that puts the edited one back to what HEAD holds, each left it so.
        await RunAsync("new.txt", "new\n", null);
        Assert.Equal([1, 1, 0, 0], await CountsAsync());
        await RunAsync("b.txt", "edited\n", "two\n");
        Assert.Equal([1, 1, 0, 0, 0], await CountsAsync());

        async Task RunAsync(string file, string? edited, string? left)
        {
            var path = Path.Combine(tree, file);

            if (edited is not null)
            {
                await File.WriteAllTextAsync(path, edited, Token);
            }

            var records = temp.Combine($"run{runs.Count}");
            var before = (await LegTreeStand.OfAsync(git, tree, Token))!;

            if (left is null)
            {
                File.Delete(path);
            }
            else
            {
                await File.WriteAllTextAsync(path, left, Token);
            }

            await LegTreeStand.KeepAsync(kit.Harness.FileSystem, git, tree, records, before, (await LegTreeStand.OfAsync(git, tree, Token))!, Token);
            runs.Add((LegTreeStand.Read(kit.Harness.FileSystem, records), at.AddMinutes(runs.Count)));
        }

        async Task<IEnumerable<int?>> CountsAsync() => (await LegTreeStand.MovedSinceAsync(git, tree, await LegTreeStand.OfAsync(git, tree, Token), runs, Token)).Select(moved => moved?.Count);
    }

    /// <summary>Many runs over a tree of many changed files are compared in steps linear in both. Red where each run looks at every file changed.</summary>
    [Fact]
    public void ManyRuns_AreComparedWithTheTree_InStepsLinearInThemAndItsFiles()
        => LinearWork.Holds(
            size =>
            {
                var git = Substitute.For<DssHarness.Core.Git.IGitClient>();
                git.ListEntriesAtAsync(default!, default!, default!, default).ReturnsForAnyArgs(new Dictionary<string, DssHarness.Core.Git.GitEntry>());
                var now = new LegTreeStand("h", Enumerable.Range(0, size).ToDictionary(at => $"f{at:D6}", _ => "now"), new Dictionary<string, LegTreeLeft>());
                var stand = new LegTreeStand("h", new Dictionary<string, string> { ["f000000"] = "now", ["f000001"] = "then" }, new Dictionary<string, LegTreeLeft>());
                List<(LegTreeStand?, DateTime)> stands = [.. Enumerable.Range(0, size).Select(at => ((LegTreeStand?)stand, new DateTime(2026, 1, 1).AddMinutes(at)))];

                return () => Assert.All(LegTreeStand.MovedSinceAsync(git, "t", now, stands, Token).GetAwaiter().GetResult(), moved => Assert.Equal(new LegTreeMoved("f000001", size - 1), moved));
            },
            100);

    /// <summary>
    /// A measure call shows a cell by what its run's reports name, read from the ledger beside its record as a test step's is: a
    /// unit that passed shows no test it skipped or never held, and none where its run kept no reports. Red where the call's
    /// answer alone shows what it did not run.
    /// </summary>
    [Fact]
    public void AMeasureCall_ShowsWhatItsReportsName_AndNothingElse()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var harness = new HarnessFactory();
        var records = DssHarness.Core.Agents.AgentMeasureSupport.RecordsOf(temp.Path, "m1");
        Directory.CreateDirectory(records);
        File.WriteAllText(
            DssHarness.Core.Agents.AgentMeasureSupport.RecordFileOf(temp.Path, "m1"),
            """{"leg":"linux","tests":["Ns.RateTests"],"cell":"json","result":"passed"}""");

        Assert.Equal("it kept no ledger", Read().Untold);

        File.WriteAllText(
            Path.Combine(records, OrchestratorLayout.StepLedgerFileName),
            Ledger(new LegEntry
            {
                Leg = "linux",
                Verdict = LegVerdict.Passed,
                Asked = [new LegAgainTest("Ns.RateTests", "Ns.RateTests", AgainOutcomes.Passed)],
                Reported = new DssHarness.Core.Testing.LegReported(["Ns.RateTests.Holds", "Ns.RateTests.Rounds"], skipped: ["Ns.RateTests.Holds"]),
            }));

        var read = Read();

        Assert.Equal(
            [("Ns.RateTests", "passed"), ("Ns.RateTests.Holds", "skipped"), ("Ns.RateTests.Rounds", "passed")],
            read.Came.OrderBy(name => name.Key, StringComparer.Ordinal).Select(name => (name.Key, name.Value)));
        Assert.Equal((false, null), (read.Failed, read.Untold));

        // One that failed without saying what is red measured nothing, and shows nothing passed; what it says is red stands.
        File.WriteAllText(
            DssHarness.Core.Agents.AgentMeasureSupport.RecordFileOf(temp.Path, "m1"),
            """{"leg":"linux","tests":["Ns.RateTests"],"cell":"json","result":"unmeasured"}""");
        File.WriteAllText(
            Path.Combine(records, OrchestratorLayout.StepLedgerFileName),
            Ledger(new LegEntry
            {
                Leg = "linux",
                Verdict = LegVerdict.Failed,
                Red = new DssHarness.Core.Testing.LegRed([new DssHarness.Core.Testing.LegRedTest("Ns.RateTests.Fits")], "its process crashed"),
                Asked = [new LegAgainTest("Ns.RateTests", "Ns.RateTests", AgainOutcomes.Passed)],
                Reported = new DssHarness.Core.Testing.LegReported(["Ns.RateTests.Fits", "Ns.RateTests.Holds"], "its process crashed"),
            }));

        var crashed = Read();

        Assert.Equal(new KeyValuePair<string, string>("Ns.RateTests.Fits", "red"), Assert.Single(crashed.Came));
        Assert.Equal((true, "its process crashed"), (crashed.Failed, crashed.Untold));

        ClassClosureReported Read() => ClassClosureMeasure.Of(harness.FileSystem, temp.Path, "m1").Measured!.Reported;
    }

    /// <summary>
    /// A home the tree does not declare is refused, the planned one the builder left out as much as one it named: the harness
    /// writes no home nobody made. Red where a class closes at a symbol that is not there.
    /// </summary>
    [Fact]
    public void AHomeThatIsNotThere_IsRefused_ThePlannedOneToo()
    {
        var planned = PlannedClass.In(Class("c-rate", home: "src/Home.cs", symbol: "Home"))!;
        var entry = Entry("c-rate", home: "src/Home.cs", sites: [("src/Home.cs", "Home", "home")], searches: [], neighbours: [], tests: [], axes: ["formats"], claim: "The rate holds over all formats");
        var moved = (JsonObject)entry.DeepClone();
        moved["home"]!["symbol"] = "Rates";
        moved["homeMoved"] = new JsonObject { ["why"] = "it reads better there" };

        Assert.Equal(["class 'c-rate': the planned home 'Home' in 'src/Home.cs' is not there: name the home as the tree declares it (home) and why it moved (homeMoved), and under sites what became of 'Home' in 'src/Home.cs' - deleted, where nothing of that name is left there"], Judged(entry, ClassClosureDeclares.No));
        Assert.Equal(["class 'c-rate': the home 'Rates' in 'src/Home.cs' is not there: name the home as the tree declares it"], Judged(moved, ClassClosureDeclares.No));
        Assert.Empty(Judged(entry, ClassClosureDeclares.Still));
        Assert.Empty(Judged(entry, ClassClosureDeclares.NotTold("the text holds it")));

        IReadOnlyList<string> Judged(JsonObject record, ClassClosureDeclares home)
            => ClassClosureRules.Judge([planned], [Recorded(record)], RunProof(changed: ["src/Home.cs"], calls: [], declares: (_, _) => home)).Problems;
    }

    /// <summary>
    /// A home the work renamed, of a record that leaves it to the plan, is told whole at once: the home, why it moved and what became of
    /// the planned one; the answer that does what that one problem says closes the class. Red where the site is asked only once the
    /// home is named, for the agent then answers twice.
    /// </summary>
    [Fact]
    public void AHomeTheWorkRenamed_IsAskedForWhole_AtOnce()
    {
        var planned = Class("c-rate", home: "src/Home.cs", symbol: "Home");
        planned["sites"] = new JsonArray(new JsonObject { ["path"] = "src/Home.cs", ["symbol"] = "Home", ["decides"] = "the rate", ["then"] = "home" });
        var first = Entry("c-rate", home: "src/Home.cs", sites: [], searches: [], neighbours: [], tests: [], axes: ["formats"], claim: "The rate holds over all formats");
        first.Remove("home");
        first.Remove("sites");

        var told = Assert.Single(Judged(first));

        Assert.All(["(home)", "(homeMoved)", "under sites", "deleted"], word => Assert.Contains(word, told, StringComparison.Ordinal));

        var second = (JsonObject)first.DeepClone();
        second["home"] = new JsonObject { ["path"] = "src/Home.cs", ["symbol"] = "Rates" };
        second["homeMoved"] = new JsonObject { ["why"] = "the item renames it" };
        second["sites"] = new JsonArray(new JsonObject { ["path"] = "src/Home.cs", ["symbol"] = "Home", ["before"] = "the rate", ["after"] = "deleted" });

        Assert.Empty(Judged(second));

        // Its arm is held to no home that is gone, for it may mutate the new one; and to one that is there.
        var armed = (JsonObject)first.DeepClone();
        armed["arm"] = new JsonObject { ["id"] = "A7" };
        Assert.Equal([told], Judged(armed));

        armed["home"] = second["home"]!.DeepClone();
        armed["homeMoved"] = second["homeMoved"]!.DeepClone();
        armed["sites"] = second["sites"]!.DeepClone();
        Assert.Equal(["class 'c-rate': the arm 'A7' mutates 'src/New.cs', not the home 'src/Home.cs'"], Judged(armed));

        // One whose sites say it already is asked for the home alone.
        second.Remove("home");
        Assert.DoesNotContain("under sites", Assert.Single(Judged(second)), StringComparison.Ordinal);

        IReadOnlyList<string> Judged(JsonObject answered)
            => ClassClosureRules.Judge(
                [PlannedClass.In(planned)!],
                [Recorded(ClassClosureRules.Completed(new JsonArray(planned.DeepClone()), new JsonArray(answered.DeepClone()), StringComparison.Ordinal)[0]!)],
                RunProof(changed: ["src/Home.cs"], calls: [], declares: (_, symbol) => symbol == "Rates" ? ClassClosureDeclares.Still : ClassClosureDeclares.No) with { Arms = [("A7", "src/New.cs")] }).Problems;
    }

    /// <summary>
    /// A cell of several tests says at once every one of them that does not show it - one that failed, one that was skipped, one whose
    /// run is too old, one nothing ran - and one on a leg that is none says that alone, for no test of it runs. Red where the first alone is
    /// said, for each next one then costs an answer of its own.
    /// </summary>
    [Fact]
    public void ACell_SaysEveryTestThatDoesNotShowIt_AtOnce()
    {
        var at = new DateTime(2026, 12, 22, 1, 0, 0, DateTimeKind.Utc);
        var ran = new ClassClosureMeasured("windows", ["red", "skipped"], "every cell", "failed", at.AddMinutes(1)) { Reported = Named("failed", "red") with { Came = new Dictionary<string, string> { ["red"] = AgainOutcomes.Red, ["skipped"] = AgainOutcomes.Skipped }, Units = ["red", "skipped"] } };
        var before = new ClassClosureMeasured("windows", ["old", "older"], "every cell", "passed", at) { Reported = Named("passed", "old", "older"), Old = "it ran before 'src/Home.cs' was changed" };
        var proof = RunProof(changed: [], calls: [], measures: new Dictionary<string, ClassClosureMeasure> { ["ran"] = new("m.json", ran), ["before"] = new("m.json", before) }) with { Legs = ["windows"] };
        var entry = Entry("c-rate", home: "src/Home.cs", sites: [], searches: [], neighbours: [], tests: [], axes: ["formats"], claim: "The rate holds over all formats");

        entry["neighbours"] = new JsonArray(Cell("windows", "red", "skipped", "old", "older", "none"), Cell("windows"), Cell("solaris"));

        Assert.Collection(
            ClassClosureRules.Judge([], [Recorded(entry)], proof).Problems,
            problem => Assert.EndsWith("the newest to run 'red' on the leg 'windows', answered 'failed'", problem, StringComparison.Ordinal),
            problem => Assert.Contains("skipped 'skipped' on the leg 'windows'", problem, StringComparison.Ordinal),
            problem => Assert.Contains("the newest to run 'old' and 'older' on the leg 'windows', is too old", problem, StringComparison.Ordinal),
            problem => Assert.Contains("nothing ran 'none', by that whole name, on the leg 'windows'", problem, StringComparison.Ordinal),
            problem => Assert.EndsWith("names no tests that show it, and its class pins none", problem, StringComparison.Ordinal),
            problem => Assert.Contains("names 'solaris', no leg this run's configuration declares", problem, StringComparison.Ordinal));

        static JsonObject Cell(string leg, params string[] tests)
            => new() { ["cell"] = "every cell", ["leg"] = leg, ["tests"] = new JsonArray([.. tests.Select(test => (JsonNode)test)]), ["direction"] = "the same", ["form"] = "the same source" };
    }

    /// <summary>
    /// The class-closure check takes the run's own test steps of the agent for runs of its cells, from the ledger and the tree
    /// each step keeps: the tests a green leg chose and those its reports named show a cell nobody measured, and an edit of the
    /// worktree made after them takes it back. At the answer the same cell waits on the tests to come. Red where the check
    /// asks a run of a builder whose gate was green, or lets one made before the edit stand.
    /// </summary>
    [Fact]
    public async Task TheClassClosureCheck_TakesTheRunsOwnGreenTests_OfTheTreeAsItIs()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        const string leg = "windows";
        kit.Harness.WriteConfig(kit.Main, new HarnessConfig { Worktrees = OrchestrationKit.Settings, BuildConfigs = { ["debug"] = new BuildConfiguration() }, Legs = { [leg] = new LegConfig { Os = "windows", Processor = "x86_64", Config = "debug" } } });
        await kit.Harness.CommitAllAsync(kit.Main, "a leg", Token);
        await HomedAgentAsync(kit);
        var tree = kit.Worktree("builder");
        var entry = Measuring();
        entry["neighbours"] = new JsonArray([.. new[] { "Ns.RateTests.Holds", "Ns.ShapeTests" }.Select(test => (JsonNode)new JsonObject { ["cell"] = test, ["leg"] = leg, ["tests"] = new JsonArray(test), ["direction"] = "the same", ["form"] = "the same source" })]);
        var run = ClosureRun(kit, Class("c-rate", home: "src/Home.cs", symbol: "Home"), entry);
        var judging = Closure(kit, Weighing("src/Home.cs"));

        Assert.Equal(2, await Problems());
        Assert.Empty(await judging.AnswerProblemsAsync(run, Token));

        var step = kit.Layout.AgentStepDirectory("builder", "verify-1");
        var stood = (await LegTreeStand.OfAsync(kit.Harness.GitClient, tree, Token))!;
        await LegTreeStand.KeepAsync(kit.Harness.FileSystem, kit.Harness.GitClient, tree, step, stood, stood, Token);
        var ledger = Path.Combine(step, OrchestratorLayout.StepLedgerFileName);
        var reported = new DssHarness.Core.Testing.LegReported(["Ns.RateTests.Holds", "Ns.ShapeTests.Fits"]) { Listed = [new("Ns.ShapeTests", AgainOutcomes.Passed)] };
        await KeptAsync(reported);

        Assert.Equal(0, await Problems());

        // The same green step whose reports name neither, or do not say, shows neither.
        await KeptAsync(new DssHarness.Core.Testing.LegReported(reported.Tests, skipped: reported.Tests) { Listed = [new("Ns.ShapeTests", AgainOutcomes.Skipped)] });
        Assert.Equal(2, await Problems());
        await KeptAsync(reported with { Unknown = "a report could not be read" });
        Assert.Equal(2, await Problems());
        await KeptAsync(reported);
        Assert.Equal(0, await Problems());

        // What a build of the agent's own left of the tree since is no edit of it.
        WriteStream(
            kit.Harness,
            kit.Layout,
            "builder",
            [
                new DssHarness.Core.Agents.ToolCallStarted("b1", "build_leg", DssHarness.Core.Agents.AgentToolRunner.Harness),
                new DssHarness.Core.Agents.ToolCallFinished("b1", Ok: true, TimeSpan.Zero, """{"legs":["windows"]}""", "passed"),
            ]);
        var before = (await LegTreeStand.OfAsync(kit.Harness.GitClient, tree, Token))!;
        await File.WriteAllTextAsync(Path.Combine(tree, "made.txt"), "made by the build\n", Token);
        Assert.Equal(2, await Problems());
        await LegTreeStand.KeepAsync(
            kit.Harness.FileSystem,
            kit.Harness.GitClient,
            tree,
            DssHarness.Core.Agents.AgentLegCalls.RecordsOf(kit.Layout.AgentStepDirectory("builder", "impl-1"), "build_leg", "b1"),
            before,
            await LegTreeStand.OfAsync(kit.Harness.GitClient, tree, Token),
            Token);
        Assert.Equal(0, await Problems());

        await File.WriteAllTextAsync(Path.Combine(tree, "edited.txt"), "after the gate\n", Token);

        Assert.Equal(2, await Problems());
        Assert.Empty(await judging.AnswerProblemsAsync(run, Token));

        async Task<int> Problems() => (await judging.RunAsync(run, Token)).Output!["problems"]!.AsArray().Count;

        Task KeptAsync(DssHarness.Core.Testing.LegReported said)
            => File.WriteAllTextAsync(ledger, Ledger(new LegEntry { Leg = leg, Verdict = LegVerdict.Passed, Affected = new AffectedLeg(leg, 3, [new AffectedUnit("Ns.ShapeTests", "changes", [], [], [])], [], Whole: false), Reported = said }), Token);
    }

    /// <summary>
    /// A pin names a test by the whole name its leg gives - its report's or its listing's, passed, red or skipped alike - though no
    /// source writes that name; one written in part is refused with the whole names that end so, and one nothing told says what to
    /// write. At the answer each waits on the run's own tests. Red where a name the messages ask for is refused as undeclared.
    /// </summary>
    [Fact]
    public async Task APinsTest_IsThereWhereARunToldIt_ByEachRunnersWholeName()
    {
        // Jest and Node, a unit of jest's, Playwright, pytest's node id and its dotted name with a dot in its values, Catch2 and
        // doctest by JUnit, GoogleTest with values, Boost.Test by JUnit, Pest, and a nested class of .NET.
        string[] passed =
        [
            "src/a.test.ts \u203a rate rounds", "[web] \u203a a.spec.ts \u203a menu > opens", "tests.test_rate.test_value[1.5]", "units.exe.global.rate",
            "units.exe.global.Scenario: sells", "shop.cart.holds", "Tests.RateTest.it costs 1.5", "Ns.Outer+Inner.Holds",
        ];
        const string skipped = "test/rate.test.js \u203a json > rounds";
        const string red = "Inst/Rate.Holds/0";
        string[] listed = ["src/a.test.ts", "tests/test_rate.py::test_value[1.5]"];

        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await HomedAgentAsync(kit);
        var tree = kit.Worktree("builder");
        string[] names = [.. passed, skipped, red, .. listed];
        var run = Pinned([.. names, "json > rounds", "gone"]);

        Assert.Equal([.. names.Append("json > rounds").Append("gone").Select(name => Refused(name, null))], await ProblemsAsync());
        Assert.Empty(await Closure(kit, Weighing("src/Home.cs")).AnswerProblemsAsync(run, Token));

        var step = kit.Layout.AgentStepDirectory("builder", "verify-1");
        var stood = (await LegTreeStand.OfAsync(kit.Harness.GitClient, tree, Token))!;
        await LegTreeStand.KeepAsync(kit.Harness.FileSystem, kit.Harness.GitClient, tree, step, stood, stood, Token);
        await File.WriteAllTextAsync(
            Path.Combine(step, OrchestratorLayout.StepLedgerFileName),
            Ledger(new LegEntry
            {
                Leg = "windows",
                Verdict = LegVerdict.Failed,
                Red = new DssHarness.Core.Testing.LegRed([new DssHarness.Core.Testing.LegRedTest(red)]),
                Reported = new DssHarness.Core.Testing.LegReported([.. passed, skipped, red], skipped: [skipped]) { Listed = [.. listed.Select(name => new DssHarness.Core.Testing.LegListedCame(name, AgainOutcomes.Passed))] },
            }),
            Token);

        Assert.Equal([Refused("json > rounds", skipped), Refused("gone", null)], await ProblemsAsync());

        // Told of a tree edited since, nothing is there by it.
        await File.WriteAllTextAsync(Path.Combine(tree, "edited.txt"), "after the run\n", Token);
        Assert.Equal(
            [
                .. names.Select(name => Said(name, "the run's own test step, the newest to tell it, on the leg 'windows', is too old, for it ran before 'edited.txt' was changed: run it there once more")),
                Refused("json > rounds", null),
                Refused("gone", null),
            ],
            await ProblemsAsync());

        FlowStepRun Pinned(string[] tests) => ClosureRun(
            kit,
            Class("c-rate", home: "src/Home.cs", symbol: "Home"),
            Entry("c-rate", home: "src/Home.cs", sites: [("src/Home.cs", "Home", "home")], searches: [], neighbours: [], tests: tests, axes: ["formats"], claim: "The rate holds over all formats"));

        async Task<IReadOnlyList<string>> ProblemsAsync()
            => [.. (await Closure(kit, Weighing("src/Home.cs")).RunAsync(run, Token)).Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>()).Where(problem => problem.Contains("of the pin", StringComparison.Ordinal))];

        static string Refused(string name, string? whole)
            => Said(name, whole is null ? "write it whole, as the leg's reports or list_tests give it, and run it once with measure on the tree as it is" : $"the newest runs ran '{whole}', which ends so: write the one you mean, whole");

        static string Said(string name, string todo)
            => $"class 'c-rate': the test '{name}' of the pin is told by no run of the tree as it is, and neither the codebase graph nor a file read holds its name: {todo}";
    }

    /// <summary>
    /// What to do of a pin's test no run of the tree as it is told is said by what the runs say, on whatever leg: one a run of a
    /// tree edited since told, skipped too, is run once more, the newest such run named; one whose leg's run does not say which
    /// tests it ran is named as its source writes it, however whole it is written; any other is written whole and run once. Red
    /// where an agent is told to write the name it wrote.
    /// </summary>
    [Fact]
    public void APinsTestNoRunTold_IsRefusedWithWhatItsRunsLeaveToDo()
    {
        const string name = "tests/test_rate.py::test_value[1.5]";
        var told = new ClassClosureMeasured("linux", [], "a", "passed", DateTime.UnixEpoch) { Reported = Named("passed", name) with { Units = null }, Old = "it ran before 'src/A.py' was changed" };
        var skipped = told with
        {
            Leg = "macos",
            Written = DateTime.UnixEpoch.AddMinutes(1),
            Reported = new(new Dictionary<string, string> { [name] = AgainOutcomes.Skipped }, null),
            Old = "it ran before 'src/B.py' was changed",
        };
        var untold = new ClassClosureMeasured("windows", [], "a", "passed", DateTime.UnixEpoch.AddMinutes(2)) { Reported = ClassClosureReported.NotTold("its tests write no report") };
        var other = untold with { Reported = Named("passed", "tests/test_rate.py::test_other") with { Units = null } };

        const string once = "write it whole, as the leg's reports or list_tests give it, and run it once with measure on the tree as it is";

        Assert.Equal(once, Todo());
        Assert.Equal(once, Todo(("other", other)));
        Assert.Equal("the call 'told', the newest to tell it, on the leg 'linux', is too old, for it ran before 'src/A.py' was changed: run it there once more", Todo(("told", told), ("untold", untold)));
        Assert.Equal("the call 'skipped', the newest to tell it, on the leg 'macos', is too old, for it ran before 'src/B.py' was changed: run it there once more", Todo(("skipped", skipped), ("told", told)));
        Assert.Equal("whether the call 'untold' ran it on the leg 'windows' cannot be told, for its tests write no report: write the test's name as its source writes it", Todo(("untold", untold), ("other", other with { Leg = "linux" })));

        static string Todo(params (string Id, ClassClosureMeasured Ran)[] runs)
        {
            const string refused = $"class 'c-rate': the test '{name}' of the pin is told by no run of the tree as it is, and neither the codebase graph nor a file read holds its name: ";
            var entry = Entry("c-rate", home: "src/Home.cs", sites: [], searches: [], neighbours: [], tests: [name], axes: ["formats"], claim: "The rate holds over all formats");
            var proof = RunProof(changed: [], calls: [], measures: runs.ToDictionary(run => run.Id, run => new ClassClosureMeasure("m.json", run.Ran))) with { TestDeclared = _ => false };
            var problem = Assert.Single(ClassClosureRules.Judge([], [Recorded(entry)], proof).Problems);

            Assert.StartsWith(refused, problem, StringComparison.Ordinal);
            return problem[refused.Length..];
        }
    }

    /// <summary>The ledger that keeps <paramref name="entry"/>, by the ledger's own writer.</summary>
    internal static string Ledger(LegEntry entry) => LedgerReport.From([entry], durationWarningFactor: 0).ToJson(cancelled: false, unfinished: []);

    /// <summary>
    /// A name written in part is refused with each whole name the newest run there gave that ends so - where a part of a name
    /// begins, never within a word - and none of them is taken, one alone among them no more. Red where an agent is told only to
    /// run again what ran, or where the only one that fits is taken.
    /// </summary>
    /// <param name="ran">The names the run gave, by a <c>|</c>.</param>
    /// <param name="written">What the cell names.</param>
    /// <param name="said">What the refusal says the run ran.</param>
    [Theory]
    [InlineData("example.com/rate.TestRate|example.com/tax.TestRate|example.com/tax.MyTestRate", "TestRate", "ran 'example.com/rate.TestRate' and 'example.com/tax.TestRate', which end so: name under tests the one you mean, whole")]
    [InlineData("rates::bin/rates.tests::holds|x", "tests::holds", "ran 'rates::bin/rates.tests::holds', which ends so: name under tests the one you mean, whole")]
    [InlineData("src/a.test.ts \u203a rounds|src/b.test.ts \u203a rounds", "rounds", "ran 'src/a.test.ts \u203a rounds' and 'src/b.test.ts \u203a rounds', which end so: name under tests the one you mean, whole")]
    [InlineData("example.com/tax.MyTestRate", "TestRate", "ran every test of the leg: where those show it, name them under tests; else run them once")]
    public void ANameWrittenInPart_IsRefused_WithTheWholeNamesThatEndSo(string ran, string written, string said)
    {
        var entry = Entry("c-rate", home: "src/Home.cs", sites: [], searches: [], neighbours: [], tests: [written], axes: ["formats"], claim: "The rate holds over all formats");
        entry["neighbours"] = new JsonArray(new JsonObject { ["cell"] = "json", ["leg"] = "windows", ["direction"] = "the same", ["form"] = "the same source" });
        var measures = new Dictionary<string, ClassClosureMeasure> { ["run"] = new("m.json", new("windows", [], "a", "passed", DateTime.UnixEpoch) { Reported = Named("passed", ran.Split('|')) with { Units = null } }) };

        Assert.Equal(
            [$"class 'c-rate': the neighbour 'json' is not shown: nothing ran '{written}', by that whole name, on the leg 'windows' in the tree as it is - the call 'run', the newest there, {said}"],
            ClassClosureRules.Judge([], [Recorded(entry)], RunProof(changed: [], calls: [], measures: measures)).Problems);
    }

    /// <summary>The names that end as one written in part does are found in steps linear in the names a run gave. Red where each is asked of every name.</summary>
    [Fact]
    public void TheNamesThatEndSo_AreFoundInStepsLinearInTheNames()
        => LinearWork.Holds(
            size =>
            {
                string[] names = [.. Enumerable.Range(0, size).Select(at => $"Ns.T{at:D6}")];
                var measures = new[] { ("run", new ClassClosureMeasured("l", [], "c", "passed", DateTime.UnixEpoch) { Reported = Named("passed", names) with { Units = null } }) };

                return () =>
                {
                    var runs = new ClassClosureRuns(null, measures);
                    Assert.All(names, name => Assert.Equal([name], runs.EndingSo("l", name[3..])));
                };
            },
            100);

    /// <summary>
    /// A run under a filter as written is a run of some tests of the leg: green, it takes back no red of the whole leg, and shows
    /// what its reports name. Red where it stands for every test.
    /// </summary>
    [Fact]
    public void ARunUnderAFilterAsWritten_IsNoRunOfTheWholeLeg()
    {
        var whole = new ClassClosureMeasured("l", [], "c", "failed", DateTime.UnixEpoch) { Reported = Named("failed", "Ns.T.Holds") with { Units = null } };
        var filtered = new ClassClosureMeasured("l", [], "c", "passed", DateTime.UnixEpoch.AddMinutes(1)) { Reported = Named("passed", "Ns.T.Rounds") with { Units = null, Filtered = true } };

        var runs = new ClassClosureRuns(null, [("whole", whole), ("filtered", filtered)]);

        Assert.False(runs.Shows("l", []));
        Assert.True(runs.Shows("l", ["Ns.T.Rounds"]));
        Assert.Equal((false, "the tests its filter chose"), (filtered.Whole, filtered.TestsSaid));
        Assert.True(new ClassClosureRuns(null, [("whole", whole), ("filtered", filtered with { Reported = filtered.Reported with { Filtered = false } })]).Shows("l", []));
    }

    /// <summary>
    /// The check reads what each measure call of the agent's stored streams measured from the call's own record, in the
    /// directory of the step whose stream holds it - whatever the call answered, so a failed cell's call, which its stream
    /// holds as one that did not succeed, is a measure call too - and never from the stream's text of the answer: a record
    /// the call's own step does not hold is not read from another step's, a call whose stream says passed is held to the
    /// failure its record keeps, and a record that does not say the leg and tests its call ran cannot be read, for what
    /// it measured cannot be told - one an earlier release's measure left, of a variant and a filter, read as no
    /// measurement, saying why. A neighbour whose call measured its cell and answered its result passes, a
    /// failure fixed among them where the cell was measured again after it and passed.
    /// </summary>
    [Fact]
    public async Task TheClassClosureCheck_ReadsWhatEachMeasureCallMeasured_FromItsOwnRecord_InTheStepWhoseStreamHoldsIt()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await HomedAgentAsync(kit);
        var failed = new DateTime(2026, 11, 18, 9, 0, 0, DateTimeKind.Utc);

        // The implementation's step measured x, passed; the rework's measured y and failed - its call answered as one that
        // did not succeed - and measured it again after its fix, passing; it measured z, its stream's text saying passed
        // where its record keeps a failure, and measured another cell than the one the record names. The record of the
        // implementation's second call is kept only in the rework's step, whose stream does not hold it; the record of the
        // rework's last call names no tests, so what it measured cannot be held to the cell.
        WriteStream(kit.Harness, kit.Layout, "builder", MeasureCalls(("toolu_1", true), ("toolu_3", true)), step: "impl-1");
        WriteStream(kit.Harness, kit.Layout, "builder", MeasureCalls(("toolu_2", false), ("toolu_4", true), ("toolu_5", true), ("toolu_6", true), ("toolu_8", true)), step: "rework-1");
        WriteMeasure(kit.Layout, "builder", "impl-1", "toolu_1", "rate:x", Measured("passed"));
        WriteMeasure(kit.Layout, "builder", "rework-1", "toolu_2", "rate:y", Measured("failed"), written: failed);
        WriteMeasure(kit.Layout, "builder", "rework-1", "toolu_3", "rate:w", Measured("passed"));
        WriteMeasure(kit.Layout, "builder", "rework-1", "toolu_4", "rate:z", Measured("failed"), tests: ["Rate-z"]);
        WriteMeasure(kit.Layout, "builder", "rework-1", "toolu_5", "rate:other", Measured("passed"));
        WriteMeasure(kit.Layout, "builder", "rework-1", "toolu_6", "rate:y", Measured("passed"), written: failed.AddMinutes(1));
        var testless = DssHarness.Core.Agents.AgentMeasureSupport.RecordFileOf(kit.Layout.AgentStepDirectory("builder", "rework-1"), "toolu_8");
        Directory.CreateDirectory(Path.GetDirectoryName(testless)!);
        File.WriteAllText(testless, """{"leg":"windows","cell":"rate:t","result":"passed"}""" + "\n");

        var judged = await Closure(kit, Weighing("src/Home.cs")).RunAsync(
            ClosureRun(
                kit,
                Class("c-rate", home: "src/Home.cs", symbol: "Home"),
                Measuring(("rate:x", "toolu_1", "passed"), ("rate:y", "toolu_2", "failed-fixed"), ("rate:w", "toolu_3", "passed"), ("rate:z", "toolu_4", "passed"), ("rate:v", "toolu_5", "passed"), ("rate:t", "toolu_8", "passed"))),
            Token);

        Assert.Equal(
            [
                $"class 'c-rate': the neighbour 'rate:w' is measured by the call 'toolu_3', whose record '{DssHarness.Core.Agents.AgentMeasureSupport.RecordFileOf(kit.Layout.AgentStepDirectory("builder", "impl-1"), "toolu_3")}' cannot be read",
                "class 'c-rate': the neighbour 'rate:z' is 'passed' in the record, but the call 'toolu_4' that measured it answered 'failed'",
                $"class 'c-rate': the neighbour 'rate:t' is measured by the call 'toolu_8', whose record '{testless}' cannot be read",
            ],
            [.. judged.Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())]);
        Assert.Equal((false, true, ClassClosureExit.Findings), (judged.Output["passed"]!.GetValue<bool>(), judged.Red, judged.Exit));

        // The neighbours whose calls measured their cells and answered their results pass, a fix claimed of the failure a
        // measurement showed among them, the cell measured again after it and passing.
        var passed = await Closure(kit, Weighing("src/Home.cs")).RunAsync(
            ClosureRun(kit, Class("c-rate", home: "src/Home.cs", symbol: "Home"), Measuring(("rate:x", "toolu_1", "passed"), ("rate:y", "toolu_2", "failed-fixed"))),
            Token);

        Assert.Empty(passed.Output!["problems"]!.AsArray());
        Assert.Equal((true, false, HarnessExit.Success), (passed.Output["passed"]!.GetValue<bool>(), passed.Red, passed.Exit));
    }

    /// <summary>
    /// A neighbour the record says failed and was fixed stands on the call that measured the failure, and the fix is shown
    /// only by the same measurement made again: of the measure calls of the item's stored streams - in any of its steps -
    /// that ran the same leg and the same tests, in any order, whichever cell they were given, their records written after
    /// the failing call's, the newest to measure anything answered passed. Without one - none at all, a pass of other tests or on another leg under the cell's name, or one whose record was
    /// written before the failing call's - or where the newest answered failed - failing again, or fixed and broken again -
    /// the fix is the builder's word alone, and the neighbour is refused. A call answered unmeasured measured nothing of the
    /// cell and is never the newest word: a failure it follows still stands against the fix, and a fix it follows stands,
    /// as does a failure measured again and then fixed.
    /// </summary>
    [Fact]
    public async Task AFailedFixedNeighbour_StandsOnlyWhereTheNewestLaterCallOfItsMeasurementPassed()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await HomedAgentAsync(kit);
        var failed = new DateTime(2026, 11, 18, 9, 0, 0, DateTimeKind.Utc);

        // The implementation measured each cell failing at once, on the leg 'windows' with the test 'Rate' and one of
        // its own.
        // The rework measured a passing a minute later, never b again, c's tests under another cell's name, d failing again, and e passing
        // - but a minute before its failure was measured; f passing with other tests and g on another leg, each under the
        // cell's name, and h passing with the same tests named in another order; i passing and, a minute on, failing again; j failing again and then
        // passing; k passing and then unmeasured; l passing, failing again and then unmeasured.
        string[] cells = ["a", "b", "c", "d", "e", "f", "g", "h", "i", "j", "k", "l"];
        WriteStream(kit.Harness, kit.Layout, "builder", MeasureCalls([.. cells.Select(cell => ($"fail-{cell}", false))]), step: "impl-1");
        WriteStream(
            kit.Harness,
            kit.Layout,
            "builder",
            MeasureCalls(
                ("again-a", true),
                ("again-c", true),
                ("again-d", false),
                ("again-e", true),
                ("again-f", true),
                ("again-g", true),
                ("again-h", true),
                ("again-i", true),
                ("broken-i", false),
                ("again-j", false),
                ("fixed-j", true),
                ("again-k", true),
                ("skipped-k", false),
                ("again-l", true),
                ("broken-l", false),
                ("skipped-l", false)),
            step: "rework-1");

        foreach (var cell in cells)
        {
            WriteMeasure(kit.Layout, "builder", "impl-1", $"fail-{cell}", $"rate:{cell}", Measured("failed"), written: failed, tests: ["Rate", $"Shape-{cell}"]);
        }

        WriteMeasure(kit.Layout, "builder", "rework-1", "again-a", "rate:a", Measured("passed"), written: failed.AddMinutes(1), tests: ["Rate", "Shape-a"]);
        WriteMeasure(kit.Layout, "builder", "rework-1", "again-c", "rate:other", Measured("passed"), written: failed.AddMinutes(1), tests: ["Rate", "Shape-c"]);
        WriteMeasure(kit.Layout, "builder", "rework-1", "again-d", "rate:d", Measured("failed"), written: failed.AddMinutes(1), tests: ["Rate", "Shape-d"]);
        WriteMeasure(kit.Layout, "builder", "rework-1", "again-e", "rate:e", Measured("passed"), written: failed.AddMinutes(-1), tests: ["Rate", "Shape-e"]);
        WriteMeasure(kit.Layout, "builder", "rework-1", "again-f", "rate:f", Measured("passed"), written: failed.AddMinutes(1), tests: ["Rate"]);
        WriteMeasure(kit.Layout, "builder", "rework-1", "again-g", "rate:g", Measured("passed"), written: failed.AddMinutes(1), leg: "linux", tests: ["Rate", "Shape-g"]);
        WriteMeasure(kit.Layout, "builder", "rework-1", "again-h", "rate:h", Measured("passed"), written: failed.AddMinutes(1), tests: ["Shape-h", "Rate"]);
        WriteMeasure(kit.Layout, "builder", "rework-1", "again-i", "rate:i", Measured("passed"), written: failed.AddMinutes(1), tests: ["Rate", "Shape-i"]);
        WriteMeasure(kit.Layout, "builder", "rework-1", "broken-i", "rate:i", Measured("failed"), written: failed.AddMinutes(2), tests: ["Rate", "Shape-i"]);
        WriteMeasure(kit.Layout, "builder", "rework-1", "again-j", "rate:j", Measured("failed"), written: failed.AddMinutes(1), tests: ["Rate", "Shape-j"]);
        WriteMeasure(kit.Layout, "builder", "rework-1", "fixed-j", "rate:j", Measured("passed"), written: failed.AddMinutes(2), tests: ["Rate", "Shape-j"]);
        WriteMeasure(kit.Layout, "builder", "rework-1", "again-k", "rate:k", Measured("passed"), written: failed.AddMinutes(1), tests: ["Rate", "Shape-k"]);
        WriteMeasure(kit.Layout, "builder", "rework-1", "skipped-k", "rate:k", Measured("unmeasured"), written: failed.AddMinutes(2), tests: ["Rate", "Shape-k"]);
        WriteMeasure(kit.Layout, "builder", "rework-1", "again-l", "rate:l", Measured("passed"), written: failed.AddMinutes(1), tests: ["Rate", "Shape-l"]);
        WriteMeasure(kit.Layout, "builder", "rework-1", "broken-l", "rate:l", Measured("failed"), written: failed.AddMinutes(2), tests: ["Rate", "Shape-l"]);
        WriteMeasure(kit.Layout, "builder", "rework-1", "skipped-l", "rate:l", Measured("unmeasured"), written: failed.AddMinutes(3), tests: ["Rate", "Shape-l"]);

        var judged = await Closure(kit, Weighing("src/Home.cs")).RunAsync(
            ClosureRun(kit, Class("c-rate", home: "src/Home.cs", symbol: "Home"), Measuring([.. cells.Select(cell => ($"rate:{cell}", $"fail-{cell}", "failed-fixed"))])),
            Token);

        Assert.Equal(
            [
                "class 'c-rate': the neighbour 'rate:b' is 'failed-fixed', and no measure call of this item's stored streams measured it passing - on the leg 'windows', the tests 'Rate', 'Shape-b' - after the call 'fail-b' answered 'failed'",
                "class 'c-rate': the neighbour 'rate:d' is 'failed-fixed', but the call 'again-d', the newest to measure it after the call 'fail-d', answered 'failed'",
                "class 'c-rate': the neighbour 'rate:e' is 'failed-fixed', and no measure call of this item's stored streams measured it passing - on the leg 'windows', the tests 'Rate', 'Shape-e' - after the call 'fail-e' answered 'failed'",
                "class 'c-rate': the neighbour 'rate:f' is 'failed-fixed', and no measure call of this item's stored streams measured it passing - on the leg 'windows', the tests 'Rate', 'Shape-f' - after the call 'fail-f' answered 'failed'",
                "class 'c-rate': the neighbour 'rate:g' is 'failed-fixed', and no measure call of this item's stored streams measured it passing - on the leg 'windows', the tests 'Rate', 'Shape-g' - after the call 'fail-g' answered 'failed'",
                "class 'c-rate': the neighbour 'rate:i' is 'failed-fixed', but the call 'broken-i', the newest to measure it after the call 'fail-i', answered 'failed'",
                "class 'c-rate': the neighbour 'rate:l' is 'failed-fixed', but the call 'broken-l', the newest to measure it after the call 'fail-l', answered 'failed'",
            ],
            [.. judged.Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())]);
        Assert.Equal((false, true, ClassClosureExit.Findings), (judged.Output["passed"]!.GetValue<bool>(), judged.Red, judged.Exit));

        // The fixes the newest later call of the same measurement shows passing close their neighbours on their own: one
        // passing once, one failing again before it passed, one an unmeasured call followed, and one whose tests were named
        // in another order.
        var fixedOnes = await Closure(kit, Weighing("src/Home.cs")).RunAsync(
            ClosureRun(kit, Class("c-rate", home: "src/Home.cs", symbol: "Home"), Measuring(("rate:a", "fail-a", "failed-fixed"), ("rate:c", "fail-c", "failed-fixed"), ("rate:h", "fail-h", "failed-fixed"), ("rate:j", "fail-j", "failed-fixed"), ("rate:k", "fail-k", "failed-fixed"))),
            Token);

        Assert.Empty(fixedOnes.Output!["problems"]!.AsArray());
        Assert.Equal((true, false, HarnessExit.Success), (fixedOnes.Output["passed"]!.GetValue<bool>(), fixedOnes.Red, fixedOnes.Exit));
    }

    /// <summary>
    /// A neighbour the record says passed stands on the call it cites only while that measurement's newest word is a pass:
    /// a later call of the same tests on the same leg that answered failed - the cell broken after it was measured -
    /// refuses it, naming that call, and so does a failure whose record was written at the same moment as a later pass's,
    /// for the pass never speaks for it, and so does a failure only a call answered unmeasured follows, for that call
    /// measured nothing. A later failure of other tests under the cell's name, a later failure measured passing again after
    /// it, and a later call answered unmeasured alone leave it standing.
    /// </summary>
    [Fact]
    public async Task APassedNeighbour_StandsOnlyWhereNoLaterCallOfItsMeasurementFailedLast()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await HomedAgentAsync(kit);
        var passed = new DateTime(2026, 11, 18, 9, 0, 0, DateTimeKind.Utc);

        // The implementation measured each cell passing at once. The rework measured p failing a minute later; q failing
        // and then passing; r failing with other tests; s unmeasured; t failing and passing, both a minute later; and u
        // failing and then unmeasured.
        string[] cells = ["p", "q", "r", "s", "t", "u"];
        WriteStream(kit.Harness, kit.Layout, "builder", MeasureCalls([.. cells.Select(cell => ($"pass-{cell}", true))]), step: "impl-1");
        WriteStream(
            kit.Harness,
            kit.Layout,
            "builder",
            MeasureCalls(("broken-p", false), ("broken-q", false), ("again-q", true), ("other-r", false), ("skipped-s", false), ("broken-t", false), ("again-t", true), ("broken-u", false), ("skipped-u", false)),
            step: "rework-1");

        foreach (var cell in cells)
        {
            WriteMeasure(kit.Layout, "builder", "impl-1", $"pass-{cell}", $"rate:{cell}", Measured("passed"), written: passed, tests: ["Rate", $"Shape-{cell}"]);
        }

        WriteMeasure(kit.Layout, "builder", "rework-1", "broken-p", "rate:p", Measured("failed"), written: passed.AddMinutes(1), tests: ["Rate", "Shape-p"]);
        WriteMeasure(kit.Layout, "builder", "rework-1", "broken-q", "rate:q", Measured("failed"), written: passed.AddMinutes(1), tests: ["Rate", "Shape-q"]);
        WriteMeasure(kit.Layout, "builder", "rework-1", "again-q", "rate:q", Measured("passed"), written: passed.AddMinutes(2), tests: ["Rate", "Shape-q"]);
        WriteMeasure(kit.Layout, "builder", "rework-1", "other-r", "rate:r", Measured("failed"), written: passed.AddMinutes(1), tests: ["Smoke"]);
        WriteMeasure(kit.Layout, "builder", "rework-1", "skipped-s", "rate:s", Measured("unmeasured"), written: passed.AddMinutes(1), tests: ["Rate", "Shape-s"]);
        WriteMeasure(kit.Layout, "builder", "rework-1", "broken-t", "rate:t", Measured("failed"), written: passed.AddMinutes(1), tests: ["Rate", "Shape-t"]);
        WriteMeasure(kit.Layout, "builder", "rework-1", "again-t", "rate:t", Measured("passed"), written: passed.AddMinutes(1), tests: ["Rate", "Shape-t"]);
        WriteMeasure(kit.Layout, "builder", "rework-1", "broken-u", "rate:u", Measured("failed"), written: passed.AddMinutes(1), tests: ["Rate", "Shape-u"]);
        WriteMeasure(kit.Layout, "builder", "rework-1", "skipped-u", "rate:u", Measured("unmeasured"), written: passed.AddMinutes(2), tests: ["Rate", "Shape-u"]);

        var judged = await Closure(kit, Weighing("src/Home.cs")).RunAsync(
            ClosureRun(kit, Class("c-rate", home: "src/Home.cs", symbol: "Home"), Measuring([.. cells.Select(cell => ($"rate:{cell}", $"pass-{cell}", "passed"))])),
            Token);

        Assert.Equal(
            [
                "class 'c-rate': the neighbour 'rate:p' is 'passed' in the record, but the call 'broken-p', the newest to measure it after the call 'pass-p', answered 'failed'",
                "class 'c-rate': the neighbour 'rate:t' is 'passed' in the record, but the call 'broken-t', the newest to measure it after the call 'pass-t', answered 'failed'",
                "class 'c-rate': the neighbour 'rate:u' is 'passed' in the record, but the call 'broken-u', the newest to measure it after the call 'pass-u', answered 'failed'",
            ],
            [.. judged.Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())]);
        Assert.Equal((false, true, ClassClosureExit.Findings), (judged.Output["passed"]!.GetValue<bool>(), judged.Red, judged.Exit));

        // The passes no later failure of their own measurement had the last word on close their neighbours on their own.
        var standing = await Closure(kit, Weighing("src/Home.cs")).RunAsync(
            ClosureRun(kit, Class("c-rate", home: "src/Home.cs", symbol: "Home"), Measuring(("rate:q", "pass-q", "passed"), ("rate:r", "pass-r", "passed"), ("rate:s", "pass-s", "passed"))),
            Token);

        Assert.Empty(standing.Output!["problems"]!.AsArray());
        Assert.Equal((true, false, HarnessExit.Success), (standing.Output["passed"]!.GetValue<bool>(), standing.Red, standing.Exit));
    }

    /// <summary>
    /// A search is made by a call whose tool ran, however its program exited: rg exits 1 finding nothing, a
    /// call that did not succeed and the very evidence a class of one site rests on, so a search citing it stands. A call
    /// that never ran - refused, or its input unread - searched nothing, and a search citing it is refused as one; so is a
    /// call that did not succeed in a stream written before its client said whether it ran, read by whether it went through.
    /// </summary>
    [Fact]
    public async Task ASearch_IsMadeByACallThatRan_HoweverItsProgramExited()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await HomedAgentAsync(kit);

        WriteStream(
            kit.Harness,
            kit.Layout,
            "builder",
            [
                new DssHarness.Core.Agents.ToolCallStarted("toolu_7", DssHarness.Core.Agents.AgentProgramCalls.ToolName, DssHarness.Core.Agents.AgentToolRunner.Harness),
                new DssHarness.Core.Agents.ToolCallFinished("toolu_7", Ok: false, TimeSpan.Zero, """{"program":"rg","args":["-n","RateOf","src"]}""", "exit 1, after 0.1 s; it printed nothing", Ran: true),
                new DssHarness.Core.Agents.ToolCallStarted("toolu_8", "Grep", DssHarness.Core.Agents.AgentToolRunner.ClaudeCode),
                new DssHarness.Core.Agents.ToolCallFinished("toolu_8", Ok: false, TimeSpan.Zero, """{"pattern":"RateOf"}""", "denied by the policy", Ran: false),
                new DssHarness.Core.Agents.ToolCallStarted("toolu_9", DssHarness.Core.Agents.AgentProgramCalls.ToolName, DssHarness.Core.Agents.AgentToolRunner.Harness),
                new DssHarness.Core.Agents.ToolCallFinished("toolu_9", Ok: false, TimeSpan.Zero, """{"program":"rg","args":["RateOf"]}""", "exit 1"),
            ]);

        var judged = await Closure(kit, Weighing("src/Home.cs")).RunAsync(
            ClosureRun(kit, Class("c-rate", home: "src/Home.cs", symbol: "Home"), Searching(("the callers", "RateOf", "toolu_7"), ("the readers", "RateOf", "toolu_8"), ("the writers", "RateOf", "toolu_9"))),
            Token);

        Assert.Equal(
            [
                "class 'c-rate': the search for 'the readers' cites the call 'toolu_8', which never ran: a call refused, or whose input did not read, searched nothing",
                "class 'c-rate': the search for 'the writers' cites the call 'toolu_9', which never ran: a call refused, or whose input did not read, searched nothing",
            ],
            [.. judged.Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())]);

        // The search that found nothing closes the class on its own.
        var found = await Closure(kit, Weighing("src/Home.cs")).RunAsync(
            ClosureRun(kit, Class("c-rate", home: "src/Home.cs", symbol: "Home"), Searching(("the callers", "RateOf", "toolu_7"))),
            Token);

        Assert.Empty(found.Output!["problems"]!.AsArray());
        Assert.Equal((true, false, HarnessExit.Success), (found.Output["passed"]!.GetValue<bool>(), found.Red, found.Exit));

        static JsonObject Searching(params (string Data, string Query, string Call)[] searches)
            => Entry(
                "c-rate",
                home: "src/Home.cs",
                sites: [("src/Home.cs", "Home", "home")],
                searches: searches,
                neighbours: [],
                tests: [],
                axes: ["formats"],
                claim: "The rate holds over all formats");
    }

    /// <summary>
    /// The events of a stored stream of measure calls, as the tool runtime's own calls record them: each started and
    /// finished under its id, finished as having gone through or not as given.
    /// </summary>
    private static IReadOnlyList<DssHarness.Core.Agents.AgentEvent> MeasureCalls(params (string Id, bool Ok)[] calls)
        => [.. calls.SelectMany(call => new DssHarness.Core.Agents.AgentEvent[]
        {
            new DssHarness.Core.Agents.ToolCallStarted(call.Id, DssHarness.Core.Agents.AgentMeasureSupport.ToolName, DssHarness.Core.Agents.AgentToolRunner.Harness),
            new DssHarness.Core.Agents.ToolCallFinished(call.Id, call.Ok, TimeSpan.Zero, """{"leg":"windows","tests":["Rate","Shape"],"cell":"rate"}""", "passed"),
        })];

    /// <summary>One entry of the closing record for the class 'c-rate' whose neighbours are <paramref name="neighbours"/>, each measured by the call it names.</summary>
    private static JsonObject Measuring(params (string Cell, string MeasuredBy, string Result)[] neighbours)
        => Entry(
            "c-rate",
            home: "src/Home.cs",
            sites: [("src/Home.cs", "Home", "home")],
            searches: [],
            neighbours: [.. neighbours.Select(neighbour => (neighbour.Cell, neighbour.MeasuredBy, neighbour.Result, string.Empty))],
            tests: [],
            axes: ["formats"],
            claim: "The rate holds over all formats");

    /// <summary>The builder agent, made with the home its record names in its tree: one that is not there closes nothing.</summary>
    internal static async Task<string> HomedAgentAsync(OrchestrationKit kit)
    {
        var worktree = await kit.CreateAgentAsync("builder");
        var home = Path.Combine(worktree, "src", "Home.cs");

        Directory.CreateDirectory(Path.GetDirectoryName(home)!);
        await File.WriteAllTextAsync(home, "class Home { }\n", Token);

        return worktree;
    }

    /// <summary>
    /// A run's proof: the paths the agent changed, the calls its streams hold and what each measure call of them measured
    /// (none, where none are given), what its worktree declares, no arms registry, a home audit asked of one touch by others
    /// and a hotspot at five, its paths compared by their every character.
    /// </summary>
    private static ClassClosureProof RunProof(
        IReadOnlyList<string> changed,
        IReadOnlyList<DssHarness.Core.Agents.AgentStreamCall> calls,
        Func<string, string, ClassClosureDeclares>? declares = null,
        IReadOnlyDictionary<string, ClassClosureMeasure>? measures = null,
        IReadOnlySet<string>? reopenedTwice = null)
        => new(
            changed,
            calls.ToDictionary(call => call.Id, StringComparer.Ordinal),
            measures ?? new Dictionary<string, ClassClosureMeasure>(),
            declares,
            TestDeclared: null,
            Arms: null,
            new Dictionary<string, int>(),
            new Dictionary<string, int>(),
            TouchesRequired: WorkflowStepTypes.DefaultTouches,
            HotspotAt: WorkflowStepTypes.DefaultHotspot,
            ReopenedTwice: reopenedTwice,
            StringComparison.Ordinal);

    /// <summary>An agent service whose fold's dry weighing plans to write <paramref name="written"/>, and nothing else.</summary>
    internal static DssHarness.Core.Orchestration.IAgentService Weighing(params string[] written)
    {
        var agents = Substitute.For<DssHarness.Core.Orchestration.IAgentService>();
        agents.FoldAsync(Arg.Any<DssHarness.Core.Orchestration.FoldAgentRequest>(), Arg.Any<CancellationToken>())
            .Returns(DssHarness.Core.Application.UseCaseResult<DssHarness.Core.Orchestration.AgentVerbFacts>.From(
                new CommandOutcome(HarnessExit.Success, "dry run")
                {
                    Facts = new DssHarness.Core.Orchestration.AgentVerbFacts(0, "dry run", false, null, null, [], [], []) { Planned = new DssHarness.Core.Orchestration.AgentPlanned([], [], [], [], null) { Written = written } },
                }));

        return agents;
    }

    /// <summary>
    /// The <c>route-findings</c> step routes the review's findings by their class: every introduced finding goes back
    /// as itself, the reopened findings of one class go back as one send-back - the class by its own member, the rounds
    /// that reopened it and all its findings, graded by the worst of them - and a class reopened a second time goes to
    /// <c>homeAudit</c> instead, for the next action is the home audit. The item's ledger keeps, in its agent's
    /// directory, the routings that reopened each class, so a later round knows what the rounds before it reopened, and
    /// a round that reopens nothing moves nothing.
    /// </summary>
    [Fact]
    public async Task TheRouteFindingsStep_SendsAClassBackOnce_RaisesAHomeAuditOnTheSecondReopening_AndKeepsItsLedger()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("builder");

        var first = await Route(kit).RunAsync(RouteRun(kit, "rounds#1.items[0].fix#1.route",
            Routed(text: "the report ships without its frame", severity: "high"),
            Routed(text: "the rate is decided again in the report", severity: "medium", @class: "reopened", reopens: "c-rate"),
            Routed(text: "the rate is decided again in the summary", severity: "low", @class: "reopened", reopens: "c-rate")), Token);

        Assert.True(first.Passed);
        var rework = first.Output!["rework"]!.AsArray();
        Assert.Equal(2, rework.Count);
        Assert.Equal("introduced", rework[0]!["class"]!.GetValue<string>());
        Assert.Equal("the report ships without its frame", rework[0]!["text"]!.GetValue<string>());

        // A send-back names its class by a member of its own, never a finding's class, which says introduced or reopened.
        var sendBack = rework[1]!.AsObject();
        Assert.Equal(["reopenedClass", "rounds", "severity", "findings"], sendBack.Select(member => member.Key));
        Assert.Equal(("c-rate", 1, "medium"), (sendBack["reopenedClass"]!.GetValue<string>(), sendBack["rounds"]!.GetValue<int>(), sendBack["severity"]!.GetValue<string>()));
        Assert.Equal(["the rate is decided again in the report", "the rate is decided again in the summary"], sendBack["findings"]!.AsArray().Select(finding => finding!["text"]!.GetValue<string>()));
        Assert.Empty(first.Output["homeAudit"]!.AsArray());
        Assert.Equal("""[{"class":"c-rate","rounds":1}]""", first.Output["reopened"]!.ToJsonString());

        Assert.Equal(
            new FlowClosureLedgerFile(1, "builder", [new FlowClosureReopens("c-rate", ["rounds#1.items[0].fix#1.route"])]).Classes.Select(entry => (entry.Class, string.Join(",", entry.By))),
            kit.Harness.OrchestrationStore.ReadClosureLedger(kit.Layout, "builder")!.Classes.Select(entry => (entry.Class, string.Join(",", entry.By))));

        // The next round reopening the same class: the send-back is a home audit now, the count kept by the ledger.
        var second = await Route(kit).RunAsync(RouteRun(kit, "rounds#1.items[0].fix#2.route", Routed(text: "once more", @class: "reopened", reopens: "c-rate")), Token);

        Assert.Empty(second.Output!["rework"]!.AsArray());
        var audit = Assert.Single(second.Output["homeAudit"]!.AsArray());
        Assert.Equal(("c-rate", 2, "medium"), (audit!["reopenedClass"]!.GetValue<string>(), audit["rounds"]!.GetValue<int>(), audit["severity"]!.GetValue<string>()));
        Assert.Equal(["rounds#1.items[0].fix#1.route", "rounds#1.items[0].fix#2.route"], kit.Harness.OrchestrationStore.ReadClosureLedger(kit.Layout, "builder")!.Classes.Single().By);

        // A round that reopens nothing leaves the ledger where it was and routes nothing.
        var third = await Route(kit).RunAsync(RouteRun(kit, "rounds#1.items[0].fix#3.route"), Token);

        Assert.Empty(third.Output!["rework"]!.AsArray());
        Assert.Empty(third.Output["homeAudit"]!.AsArray());
        Assert.Equal("""[{"class":"c-rate","rounds":2}]""", third.Output["reopened"]!.ToJsonString());
        Assert.Equal(2, kit.Harness.OrchestrationStore.ReadClosureLedger(kit.Layout, "builder")!.Classes.Single().Reopens);
    }

    /// <summary>
    /// Each test a finding names is the item's, whatever the finding is routed to and whatever its aspect: the route answers
    /// every one, each once in the order named, as named by a check, for the engine to keep under the item - so a finding
    /// sent back, one that goes to a home audit and one of another aspect all have theirs run - and a routing whose findings
    /// name none answers none.
    /// </summary>
    [Fact]
    public async Task TheTestsTheFindingsName_AreAnsweredForTheItem_AsACheckNamedThem_WhereverEachIsRouted()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("builder");

        var routed = await Route(kit).RunAsync(RouteRun(kit, "rounds#1.items[0].fix#1.route",
            Routed(text: "the frame is not pinned", tests: ["FrameTests", "ReportTests"]),
            Routed(text: "the rate is decided again", @class: "reopened", reopens: "c-rate", tests: ["RateTests", "FrameTests"]),
            Routed(text: "nothing to run")), Token);

        Assert.True(routed.Passed);
        Assert.Equal(
            [new AffectedNamed("FrameTests", AffectedNamers.Review), new AffectedNamed("ReportTests", AffectedNamers.Review), new AffectedNamed("RateTests", AffectedNamers.Review)],
            routed.Named);

        var none = await Route(kit).RunAsync(RouteRun(kit, "rounds#1.items[0].fix#2.route", Routed(text: "nothing to run")), Token);

        Assert.Empty(none.Named);
    }

    /// <summary>
    /// A finding's tests that are no list, or hold what is no unit - no text, or nothing but spaces, which a runner would
    /// read as no filter at all - cannot be routed: the step fails naming each, as a reviewer's answer is held to it.
    /// </summary>
    [Fact]
    public async Task AFindingsTestsThatAreNoUnits_FailTheRoute_NamingEach()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("builder");

        var wrong = Routed();
        wrong["tests"] = "FrameTests";
        var refused = await Route(kit).RunAsync(RouteRun(kit, "rounds#1.items[0].fix#1.route", Routed(tests: ["FrameTests", " "]), wrong, Routed(tests: ["FrameTests"])), Token);

        Assert.Equal(HarnessExit.ConfigInvalid, refused.Exit);
        Assert.Equal(
            "'rounds#1.items[0].fix#1.route' cannot route the review's findings: "
            + "[0].tests: holds what is no test unit: each is one unit's or one test's name, exactly as a leg's runner lists it; "
            + "[1].tests: holds what is no test unit: each is one unit's or one test's name, exactly as a leg's runner lists it. "
            + "Nothing was routed and the item's ledger was not changed",
            refused.Error);
        Assert.Empty(refused.Named);
    }

    /// <summary>
    /// A routing run again - the same instance, after a crash between the ledger's write and the step's own record, a stop
    /// or a resume - counts its round once: its class is still reopened once, sent back once and never to a home audit,
    /// and the ledger is left as the first run wrote it.
    /// </summary>
    [Fact]
    public async Task ARoutingRunAgain_CountsItsRoundOnce()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("builder");
        var reopening = Routed(text: "the rate is decided again in the report", @class: "reopened", reopens: "c-rate");

        await Route(kit).RunAsync(RouteRun(kit, "rounds#1.items[0].fix#1.route", reopening), Token);
        var written = File.ReadAllText(kit.Layout.ClosureLedgerFile("builder"));

        var again = await Route(kit).RunAsync(RouteRun(kit, "rounds#1.items[0].fix#1.route", (JsonObject)reopening.DeepClone()), Token);

        Assert.True(again.Passed);
        var sendBack = Assert.Single(again.Output!["rework"]!.AsArray());
        Assert.Equal(("c-rate", 1), (sendBack!["reopenedClass"]!.GetValue<string>(), sendBack["rounds"]!.GetValue<int>()));
        Assert.Empty(again.Output["homeAudit"]!.AsArray());
        Assert.Equal(written, File.ReadAllText(kit.Layout.ClosureLedgerFile("builder")));
    }

    /// <summary>
    /// Findings the route cannot route fail the step with every problem at once, nothing routed and the ledger untouched:
    /// a finding that is no object, one whose class is no text, a reopened one that names no class or one the item does not have -
    /// its classes' or its record's, compared exactly, case and all - and a severity off the scale, which would otherwise
    /// be graded as anything.
    /// </summary>
    [Fact]
    public async Task FindingsTheRouteCannotRoute_FailTheStep_NamingEach()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("builder");

        var bare = new JsonObject { ["aspect"] = "correctness", ["path"] = "src/one/one.cs:1", ["text"] = "wrong", ["severity"] = "high", ["production"] = true, ["class"] = 7 };
        var refused = await Route(kit).RunAsync(
            RouteRun(
                kit,
                "rounds#1.items[0].fix#1.route",
                [bare, Routed(@class: "reopened", reopens: ""), Routed(@class: "reopened", reopens: "C-RATE"), Routed(severity: "High"), Routed(@class: "reopened", reopens: "N1")],
                extra: JsonValue.Create("a line")),
            Token);

        Assert.Equal(HarnessExit.ConfigInvalid, refused.Exit);
        Assert.Equal(
            "'rounds#1.items[0].fix#1.route' cannot route the review's findings: "
            + "[0].class: 'none' is no class of a finding: every finding is introduced or reopened; "
            + "[1].reopens: names no class: a reopened finding names the class it reopens, exactly, and the item's are 'c-rate', 'N1'; "
            + "[2].reopens: 'C-RATE' is no class of the item: the item's are 'c-rate', 'N1'; name one exactly, or name none where the change made the defect; "
            + "[3].severity: 'High' is not on the scale a finding is graded on: critical, high, medium, low, nit; "
            + "[5]: is no finding: a finding is an object. Nothing was routed and the item's ledger was not changed",
            refused.Error);
        Assert.Null(kit.Harness.OrchestrationStore.ReadClosureLedger(kit.Layout, "builder"));
    }

    /// <summary>
    /// A finding that says no class is told by what it reopens: one that names a class of the item is another instance of it,
    /// one that names none a defect the change made; one that says its class, as 0.7.2's schema has it, is read by that. Red
    /// where a finding that names a class is sent back as itself.
    /// </summary>
    [Theory]
    [InlineData("""{"text":"x"}""", "introduced")]
    [InlineData("""{"reopens":""}""", "introduced")]
    [InlineData("""{"reopens":"c-rate"}""", "reopened")]
    [InlineData("""{"class":"introduced","reopens":"c-rate"}""", "introduced")]
    [InlineData("""{"class":7}""", null)]
    public void AFindingsClass_IsToldByWhatItReopens(string finding, string? expected)
        => Assert.Equal(expected, FindingRoutes.ClassOf(JsonNode.Parse(finding)!.AsObject()));

    /// <summary>What a route's findings read beside its reviewers' answers, where they read nothing else.</summary>
    private static readonly IReadOnlyDictionary<string, FlowExpression.PathRead> NothingKnown = new Dictionary<string, FlowExpression.PathRead>();

    /// <summary>
    /// What the route refuses, a reviewer whose answer it routes is held to at its own answer: its findings, by their path
    /// in its output, so the gate asks it again; findings the route would take hold.
    /// </summary>
    [Fact]
    public void AReviewersFindings_AreHeldToWhatTheRouteTakes()
    {
        var holds = FindingRoutes.HeldTo("review.findings", new Dictionary<string, int> { ["review.findings"] = 0 }, NothingKnown, ["c-rate"]);

        Assert.Equal(
            ["findings[0].reopens: 'c-Rate' is no class of the item: the item's are 'c-rate'; name one exactly, or name none where the change made the defect"],
            holds(new JsonObject { ["findings"] = new JsonArray(Routed(@class: "reopened", reopens: "c-Rate"), Routed()) }));
        Assert.Empty(holds(new JsonObject { ["findings"] = new JsonArray(Routed(@class: "reopened", reopens: "c-rate"), Routed()) }));

        // Findings the route reads past an index are found there, and what stands around them is judged by nothing.
        var past = FindingRoutes.HeldTo("review.passes[0].findings", new Dictionary<string, int> { ["review.passes[0].findings"] = 0 }, NothingKnown, ["c-rate"]);

        Assert.Equal(
            ["passes[0].findings[0].reopens: 'c-Rate' is no class of the item: the item's are 'c-rate'; name one exactly, or name none where the change made the defect"],
            past(new JsonObject { ["passes"] = new JsonArray(new JsonObject { ["findings"] = new JsonArray(Routed(@class: "reopened", reopens: "c-Rate")) }) }));
        Assert.Empty(past(new JsonObject { ["passes"] = new JsonArray(new JsonObject { ["findings"] = new JsonArray(Routed()) }) }));
    }

    /// <summary>
    /// The class-closure check asks a home audit of a class the item's ledger says the reviews reopened a second time -
    /// the audit the route asked for, made by the one mechanism the check owns - and the record that carries one passes.
    /// </summary>
    [Fact]
    public async Task TheClassClosureCheck_RequiresAHomeAuditOfAClassTheLedgerReopenedTwice()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await HomedAgentAsync(kit);
        kit.Harness.OrchestrationStore.WriteClosureLedger(kit.Layout, "builder", new FlowClosureLedgerFile(1, "builder", [new FlowClosureReopens("c-rate", ["rounds#1.items[0].fix#1.route", "rounds#1.items[0].fix#2.route"])]));

        var entry = Entry("c-rate", home: "src/Home.cs", sites: [], searches: [], neighbours: [], tests: [], axes: ["formats"], claim: "The rate holds over all formats");

        var refused = await Closure(kit, Weighing()).RunAsync(ClosureRun(kit, Class("c-rate", home: "src/Home.cs", symbol: "Home"), entry), Token);

        Assert.Equal(
            ["class 'c-rate' reopened twice"],
            [.. refused.Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())]);
        Assert.Equal(ClassClosureExit.HomeAudit, refused.Exit);

        entry["homeAudit"] = new JsonObject { ["consolidated"] = new JsonArray("the rate"), ["invariants"] = new JsonArray("one place"), ["structural"] = new JsonArray("Home holds it") };

        var audited = await Closure(kit, Weighing()).RunAsync(ClosureRun(kit, Class("c-rate", home: "src/Home.cs", symbol: "Home"), (JsonObject)entry.DeepClone()), Token);

        Assert.True(audited.Output!["passed"]!.GetValue<bool>());
    }

    /// <summary>
    /// The check reads the ledger's class ids as the route wrote them, exactly, on every machine: a class id is no path,
    /// so a class 'C-RATE' the ledger holds reopened twice is not the planned 'c-rate', whether or not this machine's file
    /// system folds case - the same records ask the same audit everywhere.
    /// </summary>
    [Fact]
    public async Task TheClassClosureCheck_ReadsTheLedgersClassIds_Exactly_OnEveryMachine()
    {
        var temp = new TempDirectory();
        _made.Add(temp);
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await HomedAgentAsync(kit);
        kit.Harness.OrchestrationStore.WriteClosureLedger(kit.Layout, "builder", new FlowClosureLedgerFile(1, "builder", [new FlowClosureReopens("C-RATE", ["rounds#1.items[0].fix#1.route", "rounds#1.items[0].fix#2.route"])]));

        var entry = Entry("c-rate", home: "src/Home.cs", sites: [], searches: [], neighbours: [], tests: [], axes: ["formats"], claim: "The rate holds over all formats");

        var judged = await Closure(kit, Weighing()).RunAsync(ClosureRun(kit, Class("c-rate", home: "src/Home.cs", symbol: "Home"), entry), Token);

        Assert.Empty(judged.Output!["problems"]!.AsArray());
        Assert.True(judged.Output["passed"]!.GetValue<bool>());
    }

    /// <summary>The class-closure runner over the kit's own services, the agent service and the graph given.</summary>
    internal static ClassClosureStepRunner Closure(OrchestrationKit kit, DssHarness.Core.Orchestration.IAgentService agents, DssHarness.Core.Codebase.ICodebaseGraphService? graphs = null, DssHarness.Core.FileSystem.IFileSystem? fileSystem = null)
        => new(
            kit.Harness.ContextLoader,
            kit.Harness.Platform,
            kit.Harness.OrchestrationStore,
            fileSystem ?? kit.Harness.FileSystem,
            agents,
            graphs ?? Substitute.For<DssHarness.Core.Codebase.ICodebaseGraphService>(),
            kit.Harness.GitClient,
            new DssHarness.Core.Mutations.ArmListingReader(SyncKit.Service(kit.Harness), kit.Harness.FileSystem, kit.Harness.Platform), new TestIsolation());

    /// <summary>A class-closure step of the kit's run, working in the agent 'builder', judging <paramref name="record"/> against the one class <paramref name="planned"/>.</summary>
    internal static FlowStepRun ClosureRun(OrchestrationKit kit, JsonObject planned, params JsonObject[] record)
        => Run(
            new WorkflowStep { Name = "class-closure", Type = "class-closure", In = "item-agent", Base = "HEAD" },
            kit.Main,
            read: new Dictionary<string, FlowValue>
            {
                ["classes"] = FlowValue.Of(new JsonArray(planned)),
                ["record"] = FlowValue.Of(new JsonArray([.. record])),
            },
            worksIn: "builder",
            instance: "rounds#1.items[0].class-closure",
            run: OrchestrationKit.Orchestrator);

    /// <summary>A route-findings step of the kit's run, working in the agent 'builder', routing the findings given.</summary>
    private static RouteFindingsStepRunner Route(OrchestrationKit kit)
        => new(kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.OrchestrationStore);

    /// <summary>A route-findings run of the kit's as <paramref name="instance"/>, routing <paramref name="findings"/> over the planned class 'c-rate'.</summary>
    private static FlowStepRun RouteRun(OrchestrationKit kit, string instance, params JsonObject[] findings)
        => RouteRun(kit, instance, findings, extra: null);

    /// <summary>
    /// A route-findings run of the kit's as <paramref name="instance"/>, routing <paramref name="findings"/> and
    /// <paramref name="extra"/> after them, over the planned class 'c-rate' and the class 'N1' its builder's record added.
    /// </summary>
    private static FlowStepRun RouteRun(OrchestrationKit kit, string instance, JsonObject[] findings, JsonNode? extra)
        => Run(
            new WorkflowStep { Name = "route", Type = "route-findings", In = "item-agent", Findings = "review.findings", Classes = "input.item.classes", Record = "implement.latest.closure" },
            kit.Main,
            read: new Dictionary<string, FlowValue>
            {
                ["findings"] = FlowValue.Of(new JsonArray([.. findings, .. extra is null ? Array.Empty<JsonNode>() : [extra]])),
                ["classes"] = FlowValue.Of(new JsonArray(Class("c-rate", home: "src/Home.cs", symbol: "Home"))),
                ["record"] = FlowValue.Of(new JsonArray(Entry("N1", home: "src/Other.cs", sites: [], searches: [], neighbours: [], tests: [], axes: ["formats"], claim: "it holds"))),
            },
            worksIn: "builder",
            instance: instance,
            run: OrchestrationKit.Orchestrator);

    /// <summary>One finding of a review, as the review's schema holds it: classed introduced or reopened, the reopened naming its class.</summary>
    private static JsonObject Routed(string text = "wrong", string severity = "medium", string @class = "introduced", string reopens = "", string[]? tests = null)
        => new()
        {
            ["aspect"] = "closure",
            ["path"] = "src/one/one.cs:1",
            ["text"] = text,
            ["severity"] = severity,
            ["production"] = true,
            ["class"] = @class,
            ["reopens"] = reopens,
            ["tests"] = new JsonArray([.. (tests ?? []).Select(unit => (JsonNode?)unit)]),
        };

    /// <summary>One planned class of the item's plan, as the plan's own check reads it.</summary>
    internal static JsonObject Class(string id, string home, string symbol, string? site = null)
    {
        var sites = new JsonArray();

        if (site is { })
        {
            sites.Add(new JsonObject { ["path"] = site, ["symbol"] = "Old", ["decides"] = "the same", ["then"] = "deleted" });
        }

        return new JsonObject
        {
            ["id"] = id,
            ["invariant"] = "the rate is decided in one place",
            ["home"] = new JsonObject { ["path"] = home, ["symbol"] = symbol, ["exists"] = true },
            ["sites"] = sites,
            ["searches"] = new JsonArray(new JsonObject { ["data"] = "the turnover", ["via"] = "graph", ["query"] = "turnover:", ["hits"] = 3 }),
            ["universe"] = Universes.Of(("formats", ["a", "b"])),
            ["action"] = "fix-at-home",
            ["notCovered"] = "none",
        };
    }

    /// <summary>One entry of the builder's closing record, as the implement schema holds it.</summary>
    internal static JsonObject Entry(
        string id,
        string home,
        (string Path, string Symbol, string After)[] sites,
        (string Data, string Query, string Call)[] searches,
        (string Cell, string MeasuredBy, string Result, string Reason)[] neighbours,
        string[] tests,
        string[] axes,
        string claim)
    {
        var entry = new JsonObject
        {
            ["class"] = id,
            ["invariant"] = "the rate is decided in one place",
            ["home"] = new JsonObject { ["path"] = home, ["symbol"] = "Home" },
            ["sites"] = new JsonArray(sites.Select(site => (JsonNode?)new JsonObject { ["path"] = site.Path, ["symbol"] = site.Symbol, ["before"] = "each file", ["after"] = site.After }).ToArray()),
            ["searches"] = new JsonArray(searches.Select(search => (JsonNode?)new JsonObject { ["data"] = search.Data, ["via"] = "graph", ["query"] = search.Query, ["call"] = search.Call }).ToArray()),
            ["universe"] = new JsonObject
            {
                ["axes"] = new JsonArray(axes.Select(axis => (JsonNode?)new JsonObject { ["name"] = axis, ["values"] = new JsonArray("a") }).ToArray()),
                ["cellsPinned"] = 1,
                ["cellsArmed"] = 0,
            },
            ["pin"] = new JsonObject { ["tests"] = new JsonArray(tests.Select(test => (JsonNode?)test).ToArray()), ["tableDriven"] = true, ["over"] = "the universe" },
            ["arm"] = new JsonObject { ["why"] = "the repository keeps no arms" },
            ["neighbours"] = new JsonArray(neighbours.Select(neighbour => (JsonNode?)new JsonObject
            {
                ["cell"] = neighbour.Cell,
                ["direction"] = "the same",
                ["form"] = "the same source",
                ["reference"] = "the leg",
                ["measuredBy"] = neighbour.MeasuredBy,
                ["result"] = neighbour.Result,
                ["reason"] = neighbour.Reason,
            }).ToArray()),
            ["claim"] = claim,
        };

        return entry;
    }

    /// <summary>Writes the stored stream of the agent's step <paramref name="step"/> under its own directory, one event a line.</summary>
    private static void WriteStream(HarnessFactory harness, OrchestratorLayout layout, string agent, IReadOnlyList<DssHarness.Core.Agents.AgentEvent> events, string step = "impl-1")
    {
        Directory.CreateDirectory(layout.AgentStepDirectory(agent, step));

        var lines = events.Select(@event => System.Text.Json.JsonSerializer.SerializeToNode(@event, typeof(DssHarness.Core.Agents.AgentEvent), DssHarness.Core.FileSystem.JsonStateFile.LineOptions)!.ToJsonString(DssHarness.Core.FileSystem.JsonStateFile.LineOptions));

        File.WriteAllLines(Path.Combine(layout.AgentStepDirectory(agent, step), DssHarness.Core.Agents.StoredStream.FileName), lines);
    }

    /// <summary>
    /// Keeps what the measure call <paramref name="id"/> of the agent's step <paramref name="step"/> answered as the tool
    /// runtime keeps it: the call said back with its answer (<see cref="DssHarness.Core.Agents.AgentMeasureSupport.Said"/>)
    /// in the call's own record (<see cref="DssHarness.Core.Agents.AgentMeasureSupport.RecordFileOf"/>), dated
    /// <paramref name="written"/> where it is given - when the runtime answered the call - and now where it is not. The
    /// call ran the leg 'windows' with the tests 'Rate' and 'Shape' unless it names its own.
    /// </summary>
    private static void WriteMeasure(
        OrchestratorLayout layout,
        string agent,
        string step,
        string id,
        string cell,
        DssHarness.Core.Agents.AgentMeasureAnswer answer,
        DateTime? written = null,
        string leg = "windows",
        string[]? tests = null)
    {
        var directory = layout.AgentStepDirectory(agent, step);
        var call = new DssHarness.Core.Agents.AgentMeasureCall(id, leg, tests ?? ["Rate", "Shape"], cell, DssHarness.Core.Agents.AgentMeasureSupport.RecordsOf(directory, id));
        var record = DssHarness.Core.Agents.AgentMeasureSupport.RecordFileOf(directory, id);

        Directory.CreateDirectory(call.Records);
        File.WriteAllText(record, DssHarness.Core.Agents.AgentMeasureSupport.Said(call, answer).ToJsonString() + "\n");

        if (written is { } dated)
        {
            File.SetLastWriteTimeUtc(record, dated);
        }
    }

    /// <summary>What a measure call answers that showed <paramref name="result"/>: passed, failed or unmeasured.</summary>
    private static DssHarness.Core.Agents.AgentMeasureAnswer Measured(string result)
        => result switch
        {
            "passed" => new(Measured: true, Passed: true, "passed", null, null),
            "failed" => new(Measured: true, Passed: false, "failed", "the tests failed", null),
            _ => new(Measured: false, Passed: false, string.Empty, null, "the leg was skipped"),
        };

    private static (bool Passed, string Findings) Findings(FlowStepResult result)
        => (result.Output!["passed"]!.GetValue<bool>(), string.Join(" | ", result.Output!["findings"]!.AsArray().Select(line => line!.GetValue<string>())));

    private static CiWaitStepRunner Runner(HarnessFactory harness, ICiChecksService checks)
        => new(harness.ContextLoader, harness.Platform, harness.FileSystem, new ActionValuesReader(harness.FileSystem, harness.Output), checks);

    /// <summary>
    /// A balance that opened A-TWO and A-THREE, closed A-ONE, and holds a problem at row A-FOUR's line and one of the
    /// registry as a whole - a fatal one, or a note, as <paramref name="registryWide"/> says.
    /// </summary>
    private static AnchorBalanceReport Balance(AnchorFindingSeverity registryWide = AnchorFindingSeverity.Fatal)
        => new(
            "origin/main",
            "c0",
            "c0",
            [],
            2,
            3,
            [new AnchorClosing("A-ONE", Bookkeeping: false)],
            [],
            [new AnchorOpening("A-TWO", "does x", Disclosed: false), new AnchorOpening("A-THREE", "does y", Disclosed: false)],
            [],
            [],
            [
                new AnchorFinding("anchors/pending.md", 7, AnchorFindingSeverity.Fatal, "row A-FOUR cannot be read") { RowId = "A-FOUR" },
                new AnchorFinding("anchors/pending.md", 0, registryWide, "the registry has no header"),
            ]);

    private static FlowStepRun Run(WorkflowStep step, string repository, IReadOnlyDictionary<string, FlowValue>? read = null, IReadOnlyList<FlowAnswerGiven>? answers = null, string? worksIn = null, string? instance = null, string run = "r1")
        => new(step, instance ?? step.Name, 1, FlowValue.Missing, null, null, answers ?? [], new NoEvents(), Place: new FlowRunPlace(repository, run, null, Flow), Read: read, WorksIn: worksIn) { Held = SpeltRun.HeldOf(new FlowRunPlace(repository, run, null, Flow)) };

    /// <summary>A repository with the harness initialised, committed, on branch 'work'.</summary>
    private async Task<(HarnessFactory Harness, TempDirectory Repository)> RepositoryAsync()
    {
        var harness = new HarnessFactory();
        var repository = new TempDirectory();
        _made.Add(repository);

        repository.WriteFile("file.txt", "content\n");
        await harness.InitializeHarnessAsync(repository.Path, Token, new HarnessConfig());
        await harness.CommitAllAsync(repository.Path, "initial", Token);
        await harness.RunGitAsync(repository.Path, ["checkout", "--quiet", "-b", "work"], Token);

        return (harness, repository);
    }

    /// <summary>A step's events, which no check that runs no legs says.</summary>
    private sealed class NoEvents : IFlowRunEvents
    {
        public void LegPlaced(string leg, bool inACopy) => throw new InvalidOperationException("a check places no leg");

        public void EveryLegPlaced() => throw new InvalidOperationException("a check places no leg");

        public void LegCopyMade(string leg) => throw new InvalidOperationException("a check places no leg");

        public void LegEnded(string leg) => throw new InvalidOperationException("a check places no leg");

        public void Used(FlowTurnSpend turn) => throw new InvalidOperationException("a check spends nothing");

        public void Held(IReadOnlyList<string> on, IReadOnlyList<DssHarness.Core.Execution.QueueAhead> ahead) => throw new InvalidOperationException("a check places no leg");

        public void HandoffTaken() => throw new InvalidOperationException("a check takes no handoff");

        public void PlanToldTaken() => throw new InvalidOperationException("a check is told no plan update in a prompt");
    }

    /// <summary>Has each file of <paramref name="names"/> read by nobody while it is held, as one another program holds: a graph synced then holds it unreadable, whatever reads its language.</summary>
    private sealed class HeldFromTheGraph(params string[] names)
    {
        /// <summary>What a read of one of them fails with.</summary>
        public const string Why = "it is used by another process";

        private bool _held;

        /// <summary>The files as whoever is not the graph reads them, held or not.</summary>
        public DssHarness.Core.FileSystem.IFileSystem Read { get; private set; } = null!;

        /// <summary>The files as they are read through it.</summary>
        public DssHarness.Core.FileSystem.IFileSystem Over(DssHarness.Core.FileSystem.IFileSystem inner)
        {
            Read = inner;
            var (files, watch) = CodebaseGraphServiceTests.Watched.Over(inner);
            watch.Before = (method, arguments) =>
            {
                if (_held && method == nameof(DssHarness.Core.FileSystem.IFileSystem.OpenRead) && arguments?[0] is string path && names.Contains(Path.GetFileName(path), StringComparer.Ordinal))
                {
                    throw new IOException(Why);
                }
            };
            return files;
        }

        /// <summary>Holds them until the answer is disposed.</summary>
        public IDisposable Hold()
        {
            _held = true;
            return new Letting(this);
        }

        private sealed class Letting(HeldFromTheGraph held) : IDisposable
        {
            public void Dispose() => held._held = false;
        }
    }

    /// <summary>The factory's runner with the C# build tool answered by <paramref name="dotnet"/>: every other program is the real one's.</summary>
    internal sealed class BuildToolDoubled(IProcessRunner inner, MsbuildDouble dotnet) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default) => Of(request.FileName).RunAsync(request, cancellationToken);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => Of(command).Locate(command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Of(command).Locate(command, startsIn);

        private IProcessRunner Of(string program) => program == DssHarness.Core.Codebase.Languages.CSharpProjects.Dotnet ? dotnet : inner;
    }
}
