using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Tests;

/// <summary>What read-orchestrator-state answers of a run: its plan and its steps digested from their records, and each record as written.</summary>
public sealed class OrchestratorStateServiceTests
{
    private static readonly DateTimeOffset AsOf = At(10, 8);

    private static readonly FlowEngineState Standing = new(FlowEngineState.Running, "process 7", []);

    private static readonly RunId LegsRun = RunId.Parse("20261222-100700-0a1b2c3d");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static DateTimeOffset At(int hour, int minute, int second = 0) => new(2026, 12, 22, hour, minute, second, TimeSpan.Zero);

    /// <summary>
    /// The state says the run, its plan by status, and each step that runs or waits - an agent's by the last message of its
    /// newest attempt, whole, and its call in flight, a machine step's by the newest event of its attempt in words - and none
    /// that ended or has not been reached, and nothing of the run is written.
    /// </summary>
    [Fact]
    public async Task TheState_SaysThePlan_AndEachStepThatRunsOrWaits_AndWritesNothing()
    {
        using var temp = new TempDirectory();
        var kit = await RunAsync(temp);
        var before = Files(kit.Layout.Directory);

        var read = await Service(kit).ReadAsync(kit.Main, OrchestrationKit.Orchestrator, steps: null, all: false, raw: null, from: null, lines: null, json: false, Token);

        Assert.Equal(HarnessExit.Success, read.ExitCode);
        Assert.Equal(
            [
                "run 'o1' (workflow 'flow'): running, for 8m00s (by the clock); its engine (process " + Engine(kit.Harness, stands: true).ProcessId.ToString(CultureInfo.InvariantCulture) + ") is running",
                "plan: 2 step(s) - 1 Running, 1 Done",
                "step implement: running for 6m00s (by the clock), reason, visit 1, attempt 2",
                "  last (3m00s ago, by the clock): The parser keeps each line.",
                "    Now the tests.",
                "  now: view_file for 2m00s (by the clock)",
                "step publish: running for 1m00s (by the clock), push, visit 1, attempt 1",
                "  last (30s ago, by the clock): pushing 3 commits",
                "step review: notstarted, reason, visit 1, attempt 1",
                "  waits for implement",
                $"records: {kit.Layout.Directory} (flow.json, steps.jsonl, workflow-plan.jsonl, workflow.json, events.jsonl)",
            ],
            read.Data);
        Assert.Equal(before, Files(kit.Layout.Directory));
    }

    /// <summary>
    /// What an agent said last, and a record of its step read raw, reach the terminal with no control character of theirs, each
    /// standing as its escape; the document holds them as they were written.
    /// </summary>
    [Fact]
    public async Task AControlCharacterOfAnAgentsWords_IsShownAsItsEscape()
    {
        using var temp = new TempDirectory();
        var kit = await RunAsync(temp);
        await EmitAsync(kit, "implement", new AssistantMessage("Done.\u001b[2J", []) { At = AsOf });
        File.WriteAllText(Path.Combine(StepDirectory(kit, "plan"), OrchestratorLayout.StepNotesFileName), "left: \u001b]52;c;x\u0007");

        var state = await Service(kit).ReadAsync(kit.Main, OrchestrationKit.Orchestrator, steps: null, all: false, raw: null, from: null, lines: null, json: false, Token);
        var notes = await Service(kit).ReadAsync(kit.Main, OrchestrationKit.Orchestrator, ["plan"], all: false, "notes", from: null, lines: null, json: false, Token);
        var document = Raw(await Service(kit).ReadAsync(kit.Main, OrchestrationKit.Orchestrator, ["plan"], all: false, "notes", from: null, lines: null, json: true, Token));

        Assert.Contains(state.Data, line => line.EndsWith("Done.\\u001b[2J", StringComparison.Ordinal));
        Assert.Equal(["left: \\u001b]52;c;x\\u0007"], notes.Data);
        Assert.Equal("left: \u001b]52;c;x\u0007", (string?)document["document"]);
    }

    /// <summary>A step named that has ended is digested as one under way is: how long it ran, what it said last, and which of its output, handoff and notes it keeps, with how long each is.</summary>
    [Fact]
    public async Task AStepNamed_ThatEnded_SaysHowLongItRan_AndWhatItKeeps()
    {
        using var temp = new TempDirectory();
        var kit = await RunAsync(temp);

        var read = await Service(kit).ReadAsync(kit.Main, OrchestrationKit.Orchestrator, ["plan"], all: false, raw: null, from: null, lines: null, json: true, Token);
        var step = Assert.Single(JsonNode.Parse(Assert.Single(read.Data))!["steps"]!.AsArray())!;

        Assert.Equal(
            ["instance", "state", "visit", "attempt", "agent", "directory", "type", "group", "startedAt", "finishedAt", "seconds", "clock", "waitingOn", "waitingSince", "last", "calls", "waited", "legs", "keeps", "untold"],
            step.AsObject().Select(member => member.Key));
        Assert.Equal(("plan", "Done", 60L, "wall"), ((string?)step["instance"], (string?)step["state"], (long)step["seconds"]!, (string?)step["clock"]));
        Assert.Equal(("Planned it.", "stream"), ((string?)step["last"]!["text"], (string?)step["last"]!["from"]));
        Assert.Empty(step["calls"]!.AsArray());
        Assert.Equal([("output", 16L), ("notes", 14L)], step["keeps"]!.AsArray().Select(kept => ((string)kept!["raw"]!, (long)kept["bytes"]!)));
    }

    /// <summary>Every step is said where every one is asked for, and one the run does not hold is a usage error naming it.</summary>
    [Fact]
    public async Task All_SaysEveryStep_AndAStepTheRunDoesNotHold_IsRefusedByName()
    {
        using var temp = new TempDirectory();
        var kit = await RunAsync(temp);
        var service = Service(kit);

        var all = await service.ReadAsync(kit.Main, OrchestrationKit.Orchestrator, [], all: true, raw: null, from: null, lines: null, json: true, Token);
        Assert.Equal(["plan", "implement", "publish", "review", "last"], JsonNode.Parse(all.Data[0])!["steps"]!.AsArray().Select(step => (string?)step!["instance"]));

        var unknown = await service.ReadAsync(kit.Main, OrchestrationKit.Orchestrator, ["nobody", "plan"], all: false, raw: null, from: null, lines: null, json: false, Token);
        Assert.Equal((HarnessExit.UsageError, "--steps names 'nobody', which run 'o1' does not hold"), (unknown.ExitCode, unknown.Message));
    }

    /// <summary>A step whose stream does not read is said untold, with why, and the steps beside it are said all the same.</summary>
    [Fact]
    public async Task AStepWhoseStreamDoesNotRead_IsUntold_AndHidesNoOther()
    {
        using var temp = new TempDirectory();
        var kit = await RunAsync(temp);
        File.AppendAllText(Path.Combine(StepDirectory(kit, "implement"), StoredStream.FileName), "no event\n");

        var read = await Service(kit).ReadAsync(kit.Main, OrchestrationKit.Orchestrator, null, all: false, raw: null, from: null, lines: null, json: true, Token);
        var steps = JsonNode.Parse(read.Data[0])!["steps"]!.AsArray();

        Assert.Equal(HarnessExit.Success, read.ExitCode);
        var untold = Assert.Single(steps[0]!["untold"]!.AsArray())!;
        Assert.Equal(["last", "calls"], untold["of"]!.AsArray().Select(of => (string?)of));
        Assert.Contains("line 8", (string)untold["why"]!, StringComparison.Ordinal);
        Assert.Equal("pushing 3 commits", (string?)steps[1]!["last"]!["text"]);
    }

    /// <summary>A step that runs and has said nothing yet is said to have said nothing, never left without a word.</summary>
    [Fact]
    public async Task AStepThatRuns_AndHasSaidNothing_IsSaidTo()
    {
        using var temp = new TempDirectory();
        var kit = await RunAsync(temp);
        File.Delete(kit.Layout.EventsFile);

        var states = States(kit.Harness, kit.Harness.FileSystem).Of(kit.Layout, kit.Harness.OrchestrationStore.ReadFlow(kit.Layout)!, Standing, FlowStatus.IsRunning, AsOf);

        Assert.Empty(states[0].Untold);
        Assert.Null(states[1].Last);
        Assert.Equal(("last", "it has said nothing yet"), (Assert.Single(states[1].Untold[0].Of), Assert.Single(states[1].Untold).Why));
        Assert.Equal(["  last untold: it has said nothing yet"], OrchestratorStateReports.Doing(states[1], AsOf, "  "));
    }

    /// <summary>
    /// A log read raw gives its lines as written with where to read on from, and a reading from there what was written since
    /// alone; once the log is made again, the reading is refused, never read as the rest of the first.
    /// </summary>
    [Fact]
    public async Task AStreamReadRaw_GoesOnFromItsCursor_AndRefusesAStreamMadeAgain()
    {
        using var temp = new TempDirectory();
        var kit = await RunAsync(temp);
        var service = Service(kit);
        var stream = Path.Combine(StepDirectory(kit, "implement"), StoredStream.FileName);

        var first = await service.ReadAsync(kit.Main, OrchestrationKit.Orchestrator, ["implement"], all: false, "stream", from: null, lines: null, json: false, Token);
        Assert.Equal(File.ReadAllLines(stream), first.Data);

        var next = (string)Raw(await service.ReadAsync(kit.Main, OrchestrationKit.Orchestrator, ["implement"], all: false, "stream", from: null, lines: null, json: true, Token))["next"]!;
        Assert.Equal($"7 line(s) of '{stream}'; '--from {next}' reads on after what was read", first.Message);

        await EmitAsync(kit, "implement", new AssistantMessage("More.", []) { At = AsOf });
        var on = Raw(await service.ReadAsync(kit.Main, OrchestrationKit.Orchestrator, ["implement"], all: false, "stream", next, lines: null, json: true, Token));
        Assert.Equal("More.", (string?)Assert.Single(on["lines"]!.AsArray())!["text"]);

        File.Delete(stream);
        await EmitAsync(kit, "implement", new RunStarted(1) { At = AsOf });
        var again = await Assert.ThrowsAsync<HarnessException>(() => service.ReadAsync(kit.Main, OrchestrationKit.Orchestrator, ["implement"], all: false, "stream", next, lines: null, json: true, Token));
        Assert.Equal(HarnessExit.Refused, again.ExitCode);
    }

    /// <summary>The run's own logs and its status are given as written, and the events of the steps named alone where some are.</summary>
    [Fact]
    public async Task TheRunsOwnRecords_AreGivenAsWritten_AndTheEventsOfTheStepsNamedAlone()
    {
        using var temp = new TempDirectory();
        var kit = await RunAsync(temp);
        var service = Service(kit);

        foreach (var (raw, file) in new[] { ("plan", kit.Layout.WorkflowPlanFile), ("steps", kit.Layout.StepsFile), ("events", kit.Layout.EventsFile) })
        {
            var read = await service.ReadAsync(kit.Main, OrchestrationKit.Orchestrator, null, all: false, raw, from: null, lines: null, json: false, Token);
            Assert.Equal(File.ReadAllLines(file), read.Data);
        }

        var events = await service.ReadAsync(kit.Main, OrchestrationKit.Orchestrator, ["publish"], all: false, "events", from: null, lines: null, json: false, Token);
        Assert.Equal(["pushing 1 commit", "pushing 3 commits"], events.Data.Select(line => (string?)JsonNode.Parse(line)!["detail"]));

        File.WriteAllText(kit.Layout.WorkflowStatusFile, "{\n  \"schema\": 3\n}\n");
        var status = Raw(await service.ReadAsync(kit.Main, OrchestrationKit.Orchestrator, null, all: false, "status", from: null, lines: null, json: true, Token));
        Assert.Equal(("status", null, null, 3), ((string?)status["name"], status["lines"], status["next"], (int)status["document"]!["schema"]!));
    }

    /// <summary>What one step came to is given as it is kept - its output as JSON, its notes as their text - and one it does not keep is refused, saying which it does.</summary>
    [Fact]
    public async Task WhatAStepCameTo_IsGivenAsItIsKept_AndWhatItDoesNotKeep_IsRefused_NamingWhatItDoes()
    {
        using var temp = new TempDirectory();
        var kit = await RunAsync(temp);
        var service = Service(kit);

        var output = Raw(await service.ReadAsync(kit.Main, OrchestrationKit.Orchestrator, ["plan"], all: false, "output", from: null, lines: null, json: true, Token));
        var notes = Raw(await service.ReadAsync(kit.Main, OrchestrationKit.Orchestrator, ["plan"], all: false, "notes", from: null, lines: null, json: true, Token));

        Assert.Equal("yes", (string?)output["document"]!["answer"]);
        Assert.Equal("left: nothing.", (string?)notes["document"]);

        var handoff = await Assert.ThrowsAsync<HarnessException>(() => service.ReadAsync(kit.Main, OrchestrationKit.Orchestrator, ["plan"], all: false, "handoff", from: null, lines: null, json: false, Token));
        Assert.Equal((HarnessExit.Refused, $"step 'plan' keeps no handoff in '{StepDirectory(kit, "plan")}'; it keeps its output and notes"), (handoff.ExitCode, handoff.Message));

        var stream = await Assert.ThrowsAsync<HarnessException>(() => service.ReadAsync(kit.Main, OrchestrationKit.Orchestrator, ["publish"], all: false, "stream", from: null, lines: null, json: false, Token));
        Assert.Equal((HarnessExit.Refused, $"step 'publish' keeps no '{Path.Combine(StepDirectory(kit, "publish"), StoredStream.FileName)}': no agent has begun it"), (stream.ExitCode, stream.Message));
    }

    /// <summary>
    /// The tests a step chose are those its own legs' run chose, a page at a time, as a person reads them and as JSON - never
    /// those the run's record keeps for its work item, which names the last step that kept anything of it, a check that ran no
    /// leg among them. A visit that has not chosen yet says so; one that kept what the run's items chose says whose; a step
    /// that ran no legs, one the changes left nothing to run, one whose ledger is an earlier attempt's and one whose legs' run
    /// was taken away are each refused, saying which.
    /// </summary>
    [Fact]
    public async Task TheTestsAStepChose_AreThoseItsOwnLegsRunChose_NeverAnotherSteps()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var store = kit.Harness.OrchestrationStore;
        var flow = Flow(
        [
            Done("items[0].verify"),
            Step("items[0].again", nameof(FlowInstanceState.Running), "test", At(10, 0)),
            Done("items[0].check"),
            Done("items[0].none") with { State = nameof(FlowInstanceState.Skipped) },
            Done("gate"),
            Done("moved"),
            Done("later") with { Attempt = 2 },
        ]);
        store.WriteFlow(kit.Layout, flow);
        store.WriteAffectedTests(
            kit.Layout,
            new FlowAffectedTestsFile(
                FlowAffectedTestsFile.CurrentSchema,
                flow.Run,
                AsOf,
                [new FlowAffectedTests("items[0]", [], "items[0].check", AsOf) { Item = "items[0]", Name = "cart", Legs = [Chose("native", "CartTests") with { Owed = true }] }]),
            FlowInstanceTree.Of(flow));
        Keep("items[0].verify", 1, [Whole("native"), Whole("wsl")]);
        Keep("items[0].again", 2, [null]);
        Keep("gate", 3, [Chose("native", "CartTests", "OtherTests", AffectedSources.Kept) with { ByItems = true }]);
        Directory.Delete(Keep("moved", 4, [Whole("native")]), recursive: true);
        Keep("later", 5, [Whole("native")]);
        Directory.CreateDirectory(StepDirectory(kit, "items[0].none"));
        JsonStateFile.Write(
            kit.Harness.FileSystem,
            Path.Combine(StepDirectory(kit, "items[0].none"), OrchestratorLayout.AffectedAskFileName),
            new AffectedAsk("items[0]", "cart", [], AffectedAnswer.None),
            Token);
        Directory.CreateDirectory(StepDirectory(kit, "items[0].check"));

        Assert.Equal(["native  ran whole for its changes: its runner could not list its tests"], (await ReadAsync("items[0].verify", 1)).Data);

        var first = Raw(await ReadAsync("items[0].verify", 1, json: true));
        var second = Raw(await ReadAsync("items[0].verify", 1, (string)first["next"]!, json: true));

        Assert.Equal(("native", true), ((string?)Assert.Single(first["lines"]!.AsArray())!["leg"], (bool)first["more"]!));
        Assert.Equal(("wsl", false), ((string?)Assert.Single(second["lines"]!.AsArray())!["leg"], (bool)second["more"]!));

        // It runs, and has not chosen: what the visit before chose is not its.
        Assert.Equal(["native  nothing has been chosen of its tests yet"], (await ReadAsync("items[0].again")).Data);

        Assert.Equal(["native  CartTests: work item 'cart' (items[0]) kept it", "native  OtherTests: a work item of the run kept it"], (await ReadAsync("gate")).Data.Skip(1));

        await IsRefusedAsync("items[0].check", "Step 'items[0].check' tells of no tests it chose: it ran no legs.");
        await IsRefusedAsync("items[0].none", $"Step 'items[0].none' tells of no tests it chose: {AffectedAsk.SelectsNone}.");
        await IsRefusedAsync("moved", $"Step 'moved' tells of no tests it chose: There is no run '{RunOf(4)}' here: ");
        await IsRefusedAsync("later", "Step 'later' tells of no tests it chose: no legs' run of attempt 2 has begun: ");

        async Task IsRefusedAsync(string step, string why)
        {
            var refused = await Assert.ThrowsAsync<HarnessException>(() => ReadAsync(step));

            Assert.Equal(HarnessExit.Refused, refused.ExitCode);
            Assert.StartsWith(why, refused.Message, StringComparison.Ordinal);
        }

        Task<CommandOutcome> ReadAsync(string step, int? lines = null, string? from = null, bool json = false)
            => Service(kit).ReadAsync(kit.Main, OrchestrationKit.Orchestrator, [step], all: false, "affected", from, lines, json, Token);

        // The step's own legs' run, each leg ended as it chose - or running, where it chose nothing yet - and the ledger that names it.
        string Keep(string step, int run, IReadOnlyList<AffectedLeg?> legs)
        {
            var directory = Path.Combine(temp.Path, "legs", RunOf(run).ToString());

            Directory.CreateDirectory(directory);

            using (var log = new RunLog(kit.Harness.FileSystem, kit.Harness.Output, new ManualClock(), "test", watch: null))
            {
                log.Began(RunOf(run), directory);
                log.Placed([.. legs.Select(leg => new LegPlace(leg?.Leg ?? "native", false))]);

                foreach (var leg in legs.OfType<AffectedLeg>())
                {
                    log.Ended(new LegEntry { Leg = leg.Leg, Verdict = LegVerdict.Passed, Affected = leg });
                }
            }

            Directory.CreateDirectory(StepDirectory(kit, step));
            File.WriteAllText(
                Path.Combine(StepDirectory(kit, step), OrchestratorLayout.StepLedgerFileName),
                LedgerReport.From([], 0).ToJson(HarnessExit.Incomplete, "its legs were still running", directory, run: RunOf(run), attempt: 1));

            return directory;
        }

        static RunId RunOf(int run) => RunId.Parse($"20261222-10070{run}-0a1b2c3d");

        static FlowStepRecord Done(string instance) => Step(instance, nameof(FlowInstanceState.Done), "test", At(10, 0), At(10, 1));

        static AffectedLeg Whole(string leg) => new(leg, 0, [], [], true) { WholeBecause = "its runner could not list its tests" };

        static AffectedLeg Chose(string leg, string unit, string? other = null, string source = AffectedSources.Changes)
            => new(leg, 3, other is null ? [Unit(unit, source)] : [Unit(unit, source), Unit(other, source)], [], false);

        static AffectedUnit Unit(string unit, string source) => new(unit, source, [], [], []);
    }

    /// <summary>A command line that asks no one thing is a usage error saying which, before the repository is looked at.</summary>
    [Theory]
    [InlineData("", false, null, "x", "--from and --lines are of a log read raw: give them with --raw plan, steps, events, stream or affected")]
    [InlineData("a", true, null, null, "--all asks for every step and --steps for some: give one of them")]
    [InlineData("", false, "plans", null, "--raw takes 'status', 'plan', 'steps', 'events', 'stream', 'affected', 'output', 'handoff' or 'notes', not 'plans'")]
    [InlineData("", true, "plan", null, "--all asks for the state of every step, and --raw for a record as written: give one of them")]
    [InlineData("", false, "status", "x", "--from and --lines are of a log, and --raw status is read whole")]
    [InlineData("a", false, "plan", null, "--raw plan is the run's own record: --steps names none of it")]
    [InlineData("", false, "output", null, "--raw output is one step's: name that one with --steps")]
    [InlineData("a b", false, "stream", null, "--raw stream is one step's: name that one with --steps")]
    public async Task ACommandLineThatAsksNoOneThing_IsAUsageError(string steps, bool all, string? raw, string? from, string said)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        var read = await Service(harness).ReadAsync(temp.Combine("nowhere"), "o1", steps.Split(' ', StringSplitOptions.RemoveEmptyEntries), all, raw, from, lines: null, json: false, Token);

        Assert.Equal((HarnessExit.UsageError, said), (read.ExitCode, read.Message));
    }

    /// <summary>A run that is not there, and an orchestrator no workflow runs, are refused, each in its own words.</summary>
    [Fact]
    public async Task ARunThatIsNotThere_AndAnOrchestratorMadeByHand_AreRefused()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);

        var none = await Service(kit).ReadAsync(kit.Main, "o2", null, all: false, null, null, lines: null, json: false, Token);
        var byHand = await Service(kit).ReadAsync(kit.Main, OrchestrationKit.Orchestrator, null, all: false, null, null, lines: null, json: false, Token);

        Assert.Equal((HarnessExit.Refused, OrchestrationReports.NoOrchestrator("o2")), (none.ExitCode, none.Message));
        Assert.Equal((HarnessExit.Refused, $"orchestrator 'o1' holds no '{kit.Layout.FlowFile}': no workflow runs it, so it has no state to read"), (byHand.ExitCode, byHand.Message));
    }

    /// <summary>
    /// A step that runs legs is said by the run its ledger names, in the run's own words, and so is a leg tool's call in
    /// flight; a call whose legs' run has not begun, and one whose run is gone, are said untold, with why.
    /// </summary>
    [Fact]
    public async Task TheLegsOfAStep_AndOfACallInFlight_AreSaidByTheRunTheirLedgerNames()
    {
        using var temp = new TempDirectory();
        var kit = await RunAsync(temp);
        var legsRun = Path.Combine(temp.Path, "legs", LegsRun.ToString());
        Directory.CreateDirectory(legsRun);

        using (var log = new RunLog(kit.Harness.FileSystem, kit.Harness.Output, new ManualClock(), "test", watch: null))
        {
            log.Began(LegsRun, legsRun);
            log.End(HarnessExit.Success, "1 leg passed", LegVerdict.Passed);
        }

        var implement = StepDirectory(kit, "implement");

        foreach (var id in new[] { "runs", "begins" })
        {
            CallProgressFile.Write(kit.Harness.FileSystem, implement, new ToolCallProgressed(id, AgentMeasureSupport.ToolName, [new WorkUnderWay("waits for its machine's memory", "win-x64")]) { At = At(10, 7), Seq = 3 }, TestContext.Current.CancellationToken);
        }

        File.WriteAllText(CallProgressFile.Of(implement, "gone"), "no event");
        await EmitAsync(
            kit,
            "implement",
            new ToolCallStarted("runs", AgentMeasureSupport.ToolName, AgentToolRunner.Harness) { At = At(10, 7) },
            new ToolCallStarted("begins", AgentMeasureSupport.ToolName, AgentToolRunner.Harness) { At = At(10, 7) },
            new ToolCallStarted("gone", AgentMeasureSupport.ToolName, AgentToolRunner.Harness) { At = At(10, 7) });
        KeepLedger(AgentLegCalls.RecordsOf(implement, AgentMeasureSupport.ToolName, "runs"), legsRun);
        KeepLedger(AgentLegCalls.RecordsOf(implement, AgentMeasureSupport.ToolName, "gone"), legsRun + "-gone");
        KeepLedger(StepDirectory(kit, "publish"), legsRun);

        var states = States(kit.Harness, kit.Harness.FileSystem).Of(kit.Layout, kit.Harness.OrchestrationStore.ReadFlow(kit.Layout)!, Standing, FlowStatus.IsRunning, AsOf);

        Assert.Equal((LegsRun.ToString(), RunStanding.Ended, HarnessExit.Success), (states[1].Legs!.Run, states[1].Legs!.State, states[1].Legs!.ExitCode));
        Assert.Equal(["c", "runs", "begins", "gone"], states[0].Calls.Select(call => call.Call.Id));
        Assert.Equal((LegsRun.ToString(), null), (states[0].Calls[1].Legs!.Run, states[0].Calls[1].Untold));
        Assert.Equal((null, "its legs' run has not begun, or the call runs none"), (states[0].Calls[2].Legs, states[0].Calls[2].Untold));
        Assert.StartsWith($"There is no run '{LegsRun}-gone' here:", states[0].Calls[3].Untold, StringComparison.Ordinal);
        Assert.Equal((null, null), (states[0].Calls[0].Legs, states[0].Calls[0].Untold));

        // How far each call is, told: in words where no run of its legs says it, and nothing of a file that does not read.
        Assert.Equal([null, "win-x64 waits for its machine's memory", "win-x64 waits for its machine's memory", null], states[0].Calls.Select(call => call.Progress?.Said()));
        var calls = OrchestratorStateReports.Doing(states[0], AsOf, "  ").Where(line => line.StartsWith("  now: measure", StringComparison.Ordinal)).ToList();
        Assert.Equal([false, true, false], calls.Select(line => line.Contains(": win-x64 waits for its machine's memory; its legs untold: ", StringComparison.Ordinal)));
        Assert.DoesNotContain("waits for", calls[0], StringComparison.Ordinal);

        var said = OrchestratorStateReports.Doing(states[1], AsOf, "  ").ToList();
        Assert.Equal(["  last (30s ago, by the clock): pushing 3 commits", .. RunStateReports.Lines(states[1].Legs!, path => path, "  ")], said);

        static void KeepLedger(string records, string runDirectory)
        {
            Directory.CreateDirectory(records);
            File.WriteAllText(
                Path.Combine(records, OrchestratorLayout.StepLedgerFileName),
                LedgerReport.From([], 0).ToJson(HarnessExit.Incomplete, "its legs were still running", runDirectory, run: LegsRun));
        }
    }

    /// <summary>
    /// How long legs of an agent's calls were held back by their machine is told of its step, of calls answered and in flight
    /// alike, by the clock: two that waited side by side for a while count that while once, in all and by what they waited on.
    /// Red where the calls' waits are added up, or where only the calls in flight are read.
    /// </summary>
    [Fact]
    public async Task WhatLegsOfAStepsCallsWaited_IsToldOfTheStep_AMomentOnce()
    {
        using var temp = new TempDirectory();
        var kit = await RunAsync(temp);

        await EmitAsync(
            kit,
            "implement",
            new ToolCallStarted("m", AgentMeasureSupport.ToolName, AgentToolRunner.Harness) { At = At(10, 5) },
            new ToolCallStarted("b", AgentLegCalls.BuildToolName, AgentToolRunner.Harness) { At = At(10, 5, 30) },
            new ToolCallFinished("m", Ok: true, TimeSpan.FromMinutes(2), "{}", "{}") { At = At(10, 7) });
        Waited("m", AgentMeasureSupport.ToolName, "20261222-100500-0a1b2c3d", At(10, 5), (AdmissionStage.Memory, 60));
        Waited("b", AgentLegCalls.BuildToolName, "20261222-100530-0a1b2c3d", At(10, 5, 30), (AdmissionStage.Queue, 60), (AdmissionStage.Memory, 30));

        var state = States(kit.Harness, kit.Harness.FileSystem).Of(kit.Layout, kit.Harness.OrchestrationStore.ReadFlow(kit.Layout)!, Standing, FlowStatus.IsRunning, AsOf)[0];

        Assert.Contains(
            "waited to be let start: legs of 2 call(s), for 2m00s (1m00s in the queue, 1m30s for memory; by the clock)",
            OrchestratorStateReports.Doing(state, AsOf, string.Empty));

        var read = await Service(kit).ReadAsync(kit.Main, OrchestrationKit.Orchestrator, ["implement"], all: false, raw: null, from: null, lines: null, json: true, Token);
        Assert.Equal(
            """{"seconds":120,"clock":"wall","by":[{"for":"queue","seconds":60},{"for":"memory","seconds":90}],"calls":2}""",
            JsonNode.Parse(Assert.Single(read.Data))!["steps"]![0]!["waited"]!.ToJsonString());

        void Waited(string id, string tool, string run, DateTimeOffset began, params (AdmissionStage Stage, int Seconds)[] waits)
        {
            var legs = RunId.Parse(run);
            var directory = Path.Combine(temp.Path, "legs", run);
            var records = AgentLegCalls.RecordsOf(StepDirectory(kit, "implement"), tool, id);
            var clock = new ManualClock(began);
            Directory.CreateDirectory(directory);
            Directory.CreateDirectory(records);
            File.WriteAllText(
                Path.Combine(records, OrchestratorLayout.StepLedgerFileName),
                LedgerReport.From([], 0).ToJson(HarnessExit.Incomplete, "its legs were still running", directory, run: legs));

            using var log = new RunLog(kit.Harness.FileSystem, kit.Harness.Output, clock, "test", watch: null);
            log.Began(legs, directory);

            foreach (var (stage, seconds) in waits)
            {
                log.Admitting("native", "native", new AdmissionTold(stage));
                clock.Advance(TimeSpan.FromSeconds(seconds));
            }

            log.Admitting("native", "native", new AdmissionTold(AdmissionStage.Taken));
        }
    }

    /// <summary>
    /// What an attempt before left in a step's directory is never told as what the current one does: of an agent's step whose
    /// second attempt has begun no launch, neither the first one's last words nor its call in flight; of a leg step, not the
    /// run its ledger names - one that names the first attempt, or, naming none as 0.7.2 wrote it, was written before the
    /// second began - said untold with why; and once the second has its own, it is told.
    /// </summary>
    [Fact]
    public async Task WhatAnAttemptBeforeLeft_IsNeverToldAsWhatTheCurrentOneDoes()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var store = kit.Harness.OrchestrationStore;
        var second = new FlowStepAttempt(2, StartedAt: At(10, 6), Runs: [new FlowStepSpan(At(10, 6))]);
        var legsRun = Path.Combine(temp.Path, "legs", LegsRun.ToString());
        var ledger = Path.Combine(StepDirectory(kit, "test"), OrchestratorLayout.StepLedgerFileName);
        FlowStepRecord[] steps =
        [
            Step("implement", nameof(FlowInstanceState.Running), "reason", At(10, 0)) with { Attempt = 2 },
            Step("failed", nameof(FlowInstanceState.Failed), "reason", At(10, 0), At(10, 6)) with { Attempt = 2, Error = "its record did not read" },
            Step("test", nameof(FlowInstanceState.Running), "test", At(10, 0)) with { Attempt = 2, Measure = new FlowStepMeasure { Attempts = [new FlowStepAttempt(1), second] } },
        ];
        var flow = Flow(steps);

        foreach (var agents in new[] { "implement", "failed" })
        {
            await EmitAsync(
                kit,
                agents,
                new RunStarted(1) { At = At(10, 1) },
                new AssistantMessage("The first attempt's words.", []) { At = At(10, 2) },
                new ToolCallStarted("left", AgentMeasureSupport.ToolName, AgentToolRunner.Harness) { At = At(10, 3) });
        }

        Directory.CreateDirectory(legsRun);
        Directory.CreateDirectory(Path.GetDirectoryName(ledger)!);

        using (var log = new RunLog(kit.Harness.FileSystem, kit.Harness.Output, new ManualClock(), "test", watch: null))
        {
            log.Began(LegsRun, legsRun);
            log.End(HarnessExit.CommandFailed, "1 leg failed", LegVerdict.Failed);
        }

        Kept(attempt: 1, At(10, 7));
        var states = Read();

        Assert.Equal((null, 0, "it has said nothing yet"), (states[0].Last, states[0].Calls.Count, Assert.Single(states[0].Untold).Why));
        Assert.Equal(("its record did not read", FlowStepLast.Record, 0), (states[1].Last!.Text, states[1].Last!.From, states[1].Calls.Count));
        IsAnEarlierOnes(states[2]);

        Kept(attempt: null, At(10, 5));
        IsAnEarlierOnes(Read()[2]);

        // Nor is it told as the second's while the second waits for its room, no run of it begun: whenever it was written.
        var waiting = steps[2] with { State = nameof(FlowInstanceState.NotStarted), StartedAt = null, WaitsOn = [FlowWaits.Claim], Measure = new FlowStepMeasure { Attempts = [new FlowStepAttempt(1)] } };
        Kept(attempt: null, At(10, 7));
        IsAnEarlierOnes(Assert.Single(Read(Flow([waiting]))));

        Assert.Equal(LegsRun.ToString(), Read()[2].Legs!.Run);

        // One that names its attempt is that attempt's, whenever the clock says it was written.
        Kept(attempt: 2, At(10, 5));
        Assert.Equal(LegsRun.ToString(), Read()[2].Legs!.Run);

        IReadOnlyList<FlowStepState> Read(FlowFile? of = null) => States(kit.Harness, kit.Harness.FileSystem).Of(kit.Layout, of ?? flow, Standing, _ => true, AsOf);

        void Kept(int? attempt, DateTimeOffset at)
        {
            File.WriteAllText(ledger, LedgerReport.From([], 0).ToJson(HarnessExit.Incomplete, "its legs were still running", legsRun, run: LegsRun, attempt: attempt));
            File.SetLastWriteTimeUtc(ledger, at.UtcDateTime);
        }

        static void IsAnEarlierOnes(FlowStepState state)
        {
            var untold = Assert.Single(state.Untold);

            Assert.Null(state.Legs);
            Assert.Equal(("legs", "no legs' run of attempt 2 has begun: the ledger kept is an earlier attempt's"), (Assert.Single(untold.Of), untold.Why));
        }
    }

    /// <summary>
    /// A group a pause in order left open, for the resume to go on in, is told with how long it has been open though its
    /// engine has gone: the engine recorded the pause. The same group of a run its record says runs is untold, as its run is.
    /// Red where a group is read as a step at work is (FlowStatus.IsCutOff).
    /// </summary>
    [Theory]
    [InlineData(nameof(FlowRunStatus.Paused), false)]
    [InlineData(nameof(FlowRunStatus.Stopped), false)]
    [InlineData(nameof(FlowRunStatus.Running), true)]
    public async Task AGroupOfARunPausedInOrder_IsNotToldAsCutOff(string status, bool cutOff)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var flow = Flow([Step("rounds", nameof(FlowInstanceState.Running), "group", At(10, 0)) with { Group = true, Type = null }]) with { Status = status };

        var state = Assert.Single(States(kit.Harness, kit.Harness.FileSystem).Of(kit.Layout, flow, new FlowEngineState(FlowEngineState.None, null, []), _ => true, AsOf));

        Assert.Equal((cutOff, cutOff ? null : AsOf - At(10, 0), cutOff ? 1 : 0), (state.CutOff, state.For, state.Untold.Count));
    }

    /// <summary>
    /// A run whose engine has gone without recording how it ended is never told as going on: how long it and each step its
    /// records say runs have run is untold, with why, and no call is in flight, in the state, in its document and in the
    /// facts of the run's status alike; what each said last stands.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARunWhoseEngineHasGone_IsNotToldAsGoingOn(bool recorded)
    {
        using var temp = new TempDirectory();
        var kit = await RunAsync(temp);
        var owner = Engine(kit.Harness, stands: false);

        if (recorded)
        {
            kit.Harness.OrchestrationStore.WriteOwner(kit.Layout, owner);
        }
        else
        {
            File.Delete(kit.Layout.OwnerFile);
        }

        const string Untold = "for how long untold, its engine having ended without recording it";
        var engine = recorded ? $"its engine (process {owner.ProcessId.ToString(CultureInfo.InvariantCulture)}) is gone" : "no engine";
        var read = await Service(kit).ReadAsync(kit.Main, OrchestrationKit.Orchestrator, null, all: false, raw: null, from: null, lines: null, json: false, Token);

        Assert.Equal(
            [
                $"run 'o1' (workflow 'flow'): running, {Untold}; {engine}",
                "plan: 2 step(s) - 1 Running, 1 Done",
                $"step implement: running {Untold}, reason, visit 1, attempt 2",
                "  last (3m00s ago, by the clock): The parser keeps each line.",
                "    Now the tests.",
                $"step publish: running {Untold}, push, visit 1, attempt 1",
                "  last (30s ago, by the clock): pushing 3 commits",
            ],
            read.Data.Take(7));

        var document = JsonNode.Parse(Assert.Single((await Service(kit).ReadAsync(kit.Main, OrchestrationKit.Orchestrator, null, all: false, raw: null, from: null, lines: null, json: true, Token)).Data))!;
        var step = document["steps"]![0]!;

        Assert.Equal((null, null, 0), (document["seconds"], step["seconds"], step["calls"]!.AsArray().Count));
        Assert.Equal(
            [("seconds", "its engine ended without recording how the run did"), ("seconds", "its engine ended without recording how the step did")],
            new[] { document["untold"]!.AsArray(), step["untold"]!.AsArray() }.Select(untold => Assert.Single(untold)!).Select(one => ((string)Assert.Single(one["of"]!.AsArray())!, (string)one["why"]!)));

        var flow = kit.Harness.OrchestrationStore.ReadFlow(kit.Layout)!;
        var gone = new FlowEngineState(recorded ? FlowEngineState.Gone : FlowEngineState.None, "process 7", []);
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", "name: flow\nsteps:\n" + string.Concat(flow.Steps.Select(each => $"  - name: {each.Instance}\n    type: orient\n")));
        var facts = FlowStatus.Facts(flow.PlacedIn(definition), questions: null, updates: null, gone, AsOf, States(kit.Harness, kit.Harness.FileSystem).Of(kit.Layout, flow, gone, FlowStatus.IsRunning, AsOf));

        Assert.Contains($": running, {Untold}; ", facts[0], StringComparison.Ordinal);
        Assert.Equal(
            [
                $"running   implement (reason, attempt 2) {Untold}",
                "            last (3m00s ago, by the clock): The parser keeps each line.",
                "              Now the tests.",
                $"          publish (push, attempt 1) {Untold}",
                "            last (30s ago, by the clock): pushing 3 commits",
            ],
            facts.Skip(1).Take(5));

        // Nothing goes on, so there is no time it may finish by, a step that ended Done to go by or not.
        Assert.Equal(
            "estimate  untold: its engine ended without recording how the run did; 'dssharness resume-orchestrator o1' goes on with it",
            facts.Single(fact => fact.StartsWith("estimate", StringComparison.Ordinal)));
    }

    /// <summary>The run's events are read as often for every step that needs them as for one: once, whatever the steps.</summary>
    [Fact]
    public async Task TheRunsEvents_AreReadOnce_HoweverManyStepsNeedThem()
    {
        using var temp = new TempDirectory();
        var kit = await RunAsync(temp);
        var flow = kit.Harness.OrchestrationStore.ReadFlow(kit.Layout)!;

        int Opens(Func<FlowStepRecord, bool> wanted)
        {
            var counted = new CountingOpens(kit.Harness.FileSystem, kit.Layout.EventsFile);
            _ = States(kit.Harness, counted).Of(kit.Layout, flow, Standing, wanted, AsOf);
            return counted.Opens;
        }

        Assert.Equal(1, Opens(step => step.Instance == "publish"));
        Assert.Equal(1, Opens(_ => true));
        Assert.Equal(0, Opens(step => step.Instance == "implement"));
    }

    /// <summary>The facts of a run's status say under each step that runs what it is doing, in the state's own words.</summary>
    [Fact]
    public void TheStatusFacts_SayUnderEachStepRunning_WhatItIsDoing()
    {
        var step = Step("implement", nameof(FlowInstanceState.Running), "reason", At(10, 2));
        var state = new FlowStepState
        {
            Kept = new FlowRunStepKept(step, "there"),
            For = TimeSpan.FromMinutes(6),
            Last = new FlowStepLast("Now the tests.", At(10, 5), FlowStepLast.Stream),
            Calls = [new FlowStepCall(new AgentOpenCall("c", AgentTools.ViewFile, At(10, 6)), TimeSpan.FromMinutes(2), Legs: null, Untold: null)],
        };
        var definition = WorkflowFileParser.Parse(
            "workflows/flow/flow.yml",
            """
            name: flow
            steps:
              - name: implement
                type: orient
            """);
        var flow = Flow([step]);

        var facts = FlowStatus.Facts(flow.PlacedIn(definition), questions: null, updates: null, Standing, AsOf, [state]);

        Assert.Equal(
            [
                "running   implement (reason, attempt 1) for 6m00s",
                "            last (3m00s ago, by the clock): Now the tests.",
                "            now: view_file for 2m00s (by the clock)",
            ],
            facts.Skip(1).Take(3));
    }

    /// <summary>The run <c>o1</c>: a step planned and done, one an agent works in its second attempt, one the harness pushes in, one that waits, and one not reached.</summary>
    private static async Task<OrchestrationKit> RunAsync(TempDirectory temp)
    {
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var store = kit.Harness.OrchestrationStore;

        store.WriteFlow(kit.Layout, Flow(
        [
            Step("plan", nameof(FlowInstanceState.Done), "reason", At(10, 0), At(10, 1)),
            Step("implement", nameof(FlowInstanceState.Running), "reason", At(10, 2)) with { Attempt = 2 },
            Step("publish", nameof(FlowInstanceState.Running), "push", At(10, 7)),
            Step("review", nameof(FlowInstanceState.NotStarted), "reason") with { WaitsOn = ["implement"] },
            Step("last", nameof(FlowInstanceState.NotStarted), "reason"),
        ]));
        store.WriteOwner(kit.Layout, Engine(kit.Harness, stands: true));
        store.WriteWorkflowPlan(kit.Layout, WorkflowPlan.Begun("o1").Put(
            [
                new WorkflowPlanStep(0, "plan", null, null, nameof(FlowInstanceState.Done), At(10, 0), At(10, 1), 60, new WorkflowInstances(Done: 1)),
                new WorkflowPlanStep(1, "implement", null, null, nameof(FlowInstanceState.Running), At(10, 2), null, 0, new WorkflowInstances(Running: 1)),
            ],
            AsOf));

        using (var events = FlowEventLog.Open(kit.Harness.FileSystem, kit.Layout.EventsFile, ([], null)))
        {
            _ = events.Append(At(10, 2), FlowChangeKind.Step, 1, "implement", "implement", attempt: 2, detail: "began again");
            _ = events.Append(At(10, 7), FlowChangeKind.Step, 1, "publish", "publish", attempt: 1, detail: "pushing 1 commit");
            _ = events.Append(At(10, 7, 30), FlowChangeKind.Step, 1, "publish", "publish", attempt: 1, detail: "pushing 3 commits");
        }

        await EmitAsync(kit, "plan", new RunStarted(1) { At = At(10, 0) }, new AssistantMessage("Planned it.", []) { At = At(10, 1) }, new RunFinished(AgentRunStatus.Completed) { At = At(10, 1) });
        File.WriteAllText(Path.Combine(StepDirectory(kit, "plan"), OrchestratorLayout.StepOutputFileName), """{"answer":"yes"}""");
        File.WriteAllText(Path.Combine(StepDirectory(kit, "plan"), OrchestratorLayout.StepNotesFileName), "left: nothing.");

        await EmitAsync(
            kit,
            "implement",
            new RunStarted(1) { At = At(10, 2) },
            new AssistantMessage("The first attempt's words.", [new AgentToolCall("old", AgentTools.ViewFile)]) { At = At(10, 3) },
            new RunStarted(2) { At = At(10, 4) },
            new AssistantMessage("The parser keeps each line.\nNow the tests.", []) { At = At(10, 5) },
            new AssistantMessage(string.Empty, [new AgentToolCall("c", AgentTools.ViewFile)]) { At = At(10, 6) },
            new ToolCallStarted("c", AgentTools.ViewFile, AgentToolRunner.Harness) { At = At(10, 6) },
            new Notice("a word of the harness's own") { At = At(10, 6) });

        return kit;
    }

    private static FlowFile Flow(IReadOnlyList<FlowStepRecord> steps)
        => new(1, "o1", "flow", "digest", new Dictionary<string, string>(StringComparer.Ordinal), nameof(FlowRunStatus.Running), new FlowBudgetRecord(0, 0, 0), 0, steps, [], At(10, 0));

    private static FlowStepRecord Step(string instance, string state, string type, DateTimeOffset? started = null, DateTimeOffset? finished = null)
        => new(instance, instance, Group: false, state, 1, 1, [], [], type, started, finished);

    private static string StepDirectory(OrchestrationKit kit, string instance) => kit.Layout.InstanceDirectory(kit.Harness.FileSystem, instance, null);

    private static async Task EmitAsync(OrchestrationKit kit, string instance, params AgentEvent[] events)
    {
        using var stream = StoredStream.Open(kit.Harness.FileSystem, StepDirectory(kit, instance), new Masking());

        foreach (var @event in events)
        {
            await stream.EmitAsync(@event);
        }
    }

    private static JsonNode Raw(CommandOutcome read) => JsonNode.Parse(Assert.Single(read.Data))!["raw"]!;

    private static OrchestratorStateService Service(OrchestrationKit kit) => Service(kit.Harness);

    /// <summary>The run's engine as its owner file names it: this process, or one of its id that has gone.</summary>
    private static RunOwner Engine(HarnessFactory harness, bool stands)
        => new(harness.Identity.CurrentMachine, harness.Identity.CurrentId, At(10, 0), stands ? harness.Identity.Current : "an earlier process's start");

    private static FlowStepStates States(HarnessFactory harness, IFileSystem files)
        => new(files, new OrchestrationStore(files, harness.Output, new MachineWideSections(files, harness.Output)), Runs(harness, files));

    private static RunStates Runs(HarnessFactory harness, IFileSystem files)
        => new(files, new LogOwnership(files, harness.Output, harness.Identity), harness.Identity, new ManualClock(AsOf));

    private static OrchestratorStateService Service(HarnessFactory harness)
        => new(harness.ContextLoader, harness.Platform, harness.FileSystem, harness.OrchestrationStore, harness.Identity, States(harness, harness.FileSystem), Runs(harness, harness.FileSystem), harness.Output, new ManualClock(AsOf));

    /// <summary>Every file below <paramref name="directory"/>, with its length and when it was written.</summary>
    private static IReadOnlyList<(string File, long Length, DateTime Written)> Files(string directory)
        => [.. Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(file => new FileInfo(file)).Select(file => (file.FullName, file.Length, file.LastWriteTimeUtc))];

    /// <summary>Counts how often one file is opened to be read.</summary>
    private sealed class CountingOpens(IFileSystem inner, string file) : PassThroughFileSystem(inner)
    {
        public int Opens { get; private set; }

        public override Stream OpenRead(string path)
        {
            Opens += string.Equals(path, file, StringComparison.Ordinal) ? 1 : 0;
            return base.OpenRead(path);
        }
    }
}
