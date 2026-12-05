using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Application.Legs;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;

namespace DssHarness.Tests;

public sealed partial class LegStepRunnerTests
{
    /// <summary>
    /// The leg tools an agent is given (<see cref="FlowLegTools"/>): each where its row of the registry gives it to the
    /// ground, as the runtime offers it - none to a ground that does not run - and none where the repository declares no
    /// leg; else measure and build_leg, and run_runner with the runners declared, by name. A
    /// build_leg call runs as a build step does - the agent's tree, the legs it names, keep_going, the run's priority, each
    /// leg's isolation, under the step's process scope - its ledger kept in the call's records, and is answered with the
    /// step's output: each red leg's entry by its one owner, its log named only where the agent may read it and its last
    /// lines beside the digest where it may not, with the isolation it ran under and the run's own summary. What its legs
    /// hold of the main tree is the call's own hold, handed on to their run as it is - none where the call gives none - and
    /// so is a run_runner call's and a measure call's.
    /// </summary>
    [Fact]
    public async Task TheLegTools_AreGivenToAnAgentThatRuns_AndABuildRunsAsABuildStep_ItsLogNamedOnlyWhereTheAgentReadsIt()
    {
        var (harness, repository) = await RepositoryAsync(Writing(Config(localCopy: false)));
        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);
        var log = repository.Combine("native.build.log");
        File.WriteAllText(log, "error CS0103: a name is not found\nboom\n");
        var legs = new FakeLegs
        {
            Answer = Result(
                [new LegEntry { Leg = "native", Verdict = LegVerdict.Failed, TailPhase = "build", Detail = "the build failed", LogTail = ["boom"], Logs = [new PhaseLogFile("build", log)] }],
                HarnessExit.CommandFailed,
                "a leg failed"),
        };
        var step = repository.Combine("step");
        var at = new FlowLegToolsGround(context, repository.Path, LocalCopy: false, Ground(repository.Path), step, "'implement'", "reason", RedLogs: false) { Priority = 7 };
        var tools = Tools(harness, legs, new TestIsolation());

        Assert.Null(tools.Of(at with { Ground = Ground(repository.Path, [AgentCapability.Read, AgentCapability.Write]) }));
        Assert.Null(tools.Of(at with { Context = context with { Config = new HarnessConfig() } }));

        // Each leg tool is built exactly where the runtime offers it, on every ground - every set of capabilities, and the
        // run's reporter's: one rule, its row of the registry.
        var offer = new AgentToolOffer { Measure = true, BuildLeg = true, Runners = ["probe", "writer"] };
        var grounds = Enumerable.Range(0, 1 << AgentPolicyGround.EveryCapability.Count)
            .Select(set => Ground(repository.Path, [.. AgentPolicyGround.EveryCapability.Where((_, index) => (set & (1 << index)) != 0)]))
            .Append(Ground(repository.Path) with { ReporterRoot = repository.Path });

        foreach (var ground in grounds)
        {
            var built = tools.Of(at with { Ground = ground });
            var offered = AgentTools.Offered(ground, offer).Select(tool => tool.Name).ToList();

            Assert.Equal(
                (offered.Contains(AgentMeasureSupport.ToolName), offered.Contains(AgentLegCalls.BuildToolName), offered.Contains(AgentLegCalls.RunRunnerToolName)),
                (built?.Measure is not null, built?.Build is not null, built?.RunRunner is not null));
        }

        var given = tools.Of(at)!;

        Assert.NotNull(given.Measure);
        Assert.Equal(["probe", "writer"], given.Runners);

        var records = Path.Combine(step, "builds", "call-1");
        var unread = await given.Build!(new AgentBuildCall("call-1", ["native"], KeepGoing: true, records), Token);
        var asked = Assert.IsType<BuildLegsRequest>(Assert.Single(legs.Asked));

        Assert.Equal((repository.Path, "native", true, false, false, 7), (asked.Directory, Assert.Single(asked.LegNames!), asked.KeepGoing, asked.LocalCopy, asked.InPlace, asked.Priority));
        Assert.Null(asked.TreeHold);
        Assert.NotNull(asked.Isolation);
        Assert.NotNull(legs.Scope);
        Assert.True(File.Exists(Path.Combine(records, OrchestratorLayout.StepLedgerFileName)));
        Assert.Equal((false, null), (unread.Passed, unread.Refusal));
        Assert.Equal("a leg failed", unread.Output!["summary"]!.GetValue<string>());
        Assert.NotNull(unread.Output["isolation"]);

        var red = Assert.Single(unread.Output["red"]!.AsArray())!;

        Assert.Equal(("native", "build", "the build failed", null), (red["leg"]!.GetValue<string>(), red["phase"]!.GetValue<string>(), red["detail"]!.GetValue<string>(), red["log"]?.GetValue<string>()));
        Assert.Contains("boom", red["tail"]!.AsArray().Select(line => line!.GetValue<string>()));

        // What the call's legs hold of the main tree is the call's to hand, and its legs' to take as their run orders it.
        Func<CancellationToken, Task<IDisposable?>> hold = _ => Task.FromResult<IDisposable?>(null);
        var read = await given.Build!(new AgentBuildCall("call-2", ["native"], KeepGoing: false, Path.Combine(step, "builds", "call-2")) { Reads = path => path == log, HoldTree = hold }, Token);

        Assert.Equal(log, read.Output!["red"]![0]!["log"]!.GetValue<string>());
        Assert.False(Assert.IsType<BuildLegsRequest>(legs.Asked[^1]).KeepGoing);
        Assert.Same(hold, Assert.IsType<BuildLegsRequest>(legs.Asked[^1]).TreeHold);
    }

    /// <summary>
    /// A run_runner call runs a runner the configuration declares, by its name in any case, as a run step does: on the legs
    /// it names - the runner's own where it names none - with the inputs it gives, held to what an agent's call may give,
    /// in a local copy for an agent that only reads. Whether it writes the tree is the runner service's to say, by the
    /// declaration the legs run with: the call hands it the agent's rule - a writer let in the agent's tree itself where the
    /// agent writes it unnarrowed, refused where it writes no file, where its step narrows what it writes and where it has no
    /// tree of its own - and what follows a writer's writes of the tree, the call's own, which the service runs where the run
    /// writes the tree. A runner not declared is refused at the door, nothing run.
    /// </summary>
    [Fact]
    public async Task ARunnerCall_RunsADeclaredRunnerAsARunStep_AndOneThatWritesTheTree_OnlyWhereTheAgentWritesItUnnarrowed()
    {
        var (harness, repository) = await RepositoryAsync(Writing(Config(localCopy: false)));
        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);
        var legs = new FakeLegs();
        var step = repository.Combine("step");
        var at = new FlowLegToolsGround(context, repository.Path, LocalCopy: false, Ground(repository.Path), step, "'implement'", "reason", RedLogs: false);
        var tools = Tools(harness, legs, new TestIsolation());
        var given = tools.Of(at)!;
        string Records(string id) => Path.Combine(step, "runner-runs", id);

        var probe = await given.RunRunner!(new AgentRunnerCall("c1", "probe", [], new Dictionary<string, string> { ["size"] = "3" }, Records("c1")), Token);
        var asked = Assert.IsType<RunnerLegsRequest>(legs.Asked[^1]);

        Assert.Equal((true, null), (probe.Passed, probe.Refusal));
        Assert.Null(asked.TreeWritten);
        Assert.Equal(("probe", null, false, false, "3", InputsGivenBy.Agent), (asked.Runner, asked.LegNames, asked.InPlace, asked.LocalCopy, asked.Inputs["size"], asked.InputsGivenBy));
        Assert.True(File.Exists(Path.Combine(Records("c1"), OrchestratorLayout.StepLedgerFileName)));

        Func<CancellationToken, Task<IDisposable?>> hold = _ => Task.FromResult<IDisposable?>(null);

        _ = await tools.Of(at with { LocalCopy = true })!.RunRunner!(new AgentRunnerCall("c2", "probe", ["native"], new Dictionary<string, string>(), Records("c2")) { HoldTree = hold }, Token);

        Assert.Equal((true, "native"), (Assert.IsType<RunnerLegsRequest>(legs.Asked[^1]).LocalCopy, Assert.Single(legs.Asked[^1].LegNames!)));
        Assert.Null(asked.TreeHold);
        Assert.Same(hold, Assert.IsType<RunnerLegsRequest>(legs.Asked[^1]).TreeHold);

        // What follows a writer's writes of the tree is the call's own, handed to the service, which runs it where the run
        // writes the tree; the runner named as declared.
        Func<Task> written = () => Task.CompletedTask;
        var writingLegs = new FakeLegs { Answer = Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Passed }], HarnessExit.Success, "passed") };
        var wrote = await Tools(harness, writingLegs, new TestIsolation()).Of(at)!.RunRunner!(new AgentRunnerCall("c3", "WRITER", [], new Dictionary<string, string>(), Records("c3")) { TreeWritten = written }, Token);
        var writing = Assert.IsType<RunnerLegsRequest>(Assert.Single(writingLegs.Asked));

        Assert.True(wrote.Passed);
        Assert.Same(written, writing.TreeWritten);
        Assert.Equal(("writer", false, false, (string?)null), (writing.Runner, writing.InPlace, writing.LocalCopy, writing.WritesTheTree!("the runner 'writer'")));

        // The agent's rule, as the service asks it of each that writes - the runner, or a run check of it.
        var writes = "the runner 'writer' writes the tree (writesTree)";
        (FlowLegToolsGround Ground, string Why)[] refusals =
        [
            (at with { Ground = Ground(repository.Path, [AgentCapability.Read, AgentCapability.Run]) }, $"{writes}, and this agent writes no file. Nothing was run."),
            (at with { Ground = Ground(repository.Path, writes: ["src/**", "docs/**"]) }, $"{writes}, and this step writes src/**, docs/** alone, which a runner's writes cannot be held to. Nothing was run."),
            (at with { LocalCopy = true }, $"{writes}, and this agent has no tree of its own to write: it reads the main checkout. Nothing was run."),
        ];

        foreach (var (ground, why) in refusals)
        {
            _ = await tools.Of(ground)!.RunRunner!(new AgentRunnerCall("c4", "writer", [], new Dictionary<string, string>(), Records("c4")), Token);

            Assert.Equal(why, Assert.IsType<RunnerLegsRequest>(legs.Asked[^1]).WritesTheTree!("the runner 'writer'"));
        }

        Assert.Equal(
            "the run check 'writer' of the runner 'probe' writes the tree (writesTree), and this agent writes no file. Nothing was run.",
            Assert.IsType<RunnerLegsRequest>(legs.Asked[^3]).WritesTheTree!("the run check 'writer' of the runner 'probe'"));

        var count = legs.Asked.Count;
        var absent = await given.RunRunner!(new AgentRunnerCall("c5", "absent", [], new Dictionary<string, string>(), Records("c5")), Token);

        Assert.Equal((false, DeclaredName.NotDeclared("absent", "predefinedRunners", context.Config.PredefinedRunners.Keys)), (absent.Passed, absent.Refusal));
        Assert.Null(absent.Output);
        Assert.Equal(count, legs.Asked.Count);
    }

    /// <summary>
    /// A measure call tests the leg it names with its filter, as a test step does, and answers a red leg measured and failed
    /// with its entry as a leg step hands it - the phase, the detail, the lines it printed - and its detail alone beside it;
    /// a leg the repository does not declare and a variant the leg does not build are unmeasured, nothing run. Where
    /// agentPolicy.isolation is required and this machine has none, every leg tool runs nothing and says why, naming the
    /// call and its step.
    /// </summary>
    [Fact]
    public async Task AMeasureCall_AnswersARedLegWithItsEntry_AndUnderRequiredWithNoIsolation_EveryLegToolRunsNothing()
    {
        var (harness, repository) = await RepositoryAsync(Writing(Config(localCopy: false)));
        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);
        var legs = new FakeLegs
        {
            Answer = Result(
                [new LegEntry { Leg = "native", Verdict = LegVerdict.Failed, TailPhase = "test", Detail = "a test failed", LogTail = ["boom"] }],
                HarnessExit.CommandFailed,
                "a leg failed"),
        };
        var step = repository.Combine("step");
        var at = new FlowLegToolsGround(context, repository.Path, LocalCopy: true, Ground(repository.Path), step, "'implement'", "reason", RedLogs: false) { Priority = 3 };
        var given = Tools(harness, legs, new TestIsolation()).Of(at)!;
        string Records(string id) => Path.Combine(step, "measures", id);

        Func<CancellationToken, Task<IDisposable?>> hold = _ => Task.FromResult<IDisposable?>(null);
        var measured = await given.Measure!(new AgentMeasureCall("m1", "native", "debug", "Shape", "the cell", Records("m1")) { HoldTree = hold }, Token);
        var asked = Assert.IsType<TestLegsRequest>(Assert.Single(legs.Asked));

        Assert.Same(hold, asked.TreeHold);

        Assert.Equal((true, false, "failed", "a test failed", null), (measured.Measured, measured.Passed, measured.Verdict, measured.Detail, measured.Reason));
        Assert.Equal(("native", "test", "a test failed"), (measured.Red!["leg"]!.GetValue<string>(), measured.Red["phase"]!.GetValue<string>(), measured.Red["detail"]!.GetValue<string>()));
        Assert.Contains("boom", measured.Red["tail"]!.AsArray().Select(line => line!.GetValue<string>()));
        Assert.Equal(("Shape", true, 3), (Assert.Single(asked.Filters), asked.LocalCopy, asked.Priority));

        var undeclared = await given.Measure!(new AgentMeasureCall("m2", "absent", "debug", string.Empty, "the cell", Records("m2")), Token);
        var unbuilt = await given.Measure!(new AgentMeasureCall("m3", "native", "release", string.Empty, "the cell", Records("m3")), Token);

        Assert.Equal((false, "no leg 'absent' is declared: the run's legs are native"), (undeclared.Measured, undeclared.Reason));
        Assert.Equal((false, "the leg 'native' builds the configuration 'debug'"), (unbuilt.Measured, unbuilt.Reason));
        Assert.Single(legs.Asked);

        var none = TestIsolation.UnavailableToExecutions("bubblewrap is not here", "install it");
        var refusing = Tools(harness, legs, none).Of(at with { LocalCopy = false })!;
        var why = "is refused: agentPolicy.isolation is \"required\" and bubblewrap is not here, so nothing the agents wrote is built, tested or run here; install it. Nothing was run.";

        var unmeasured = await refusing.Measure!(new AgentMeasureCall("m4", "native", "debug", string.Empty, "the cell", Records("m4")), Token);
        var unbuiltLegs = await refusing.Build!(new AgentBuildCall("b1", ["native"], KeepGoing: false, Path.Combine(step, "builds", "b1")), Token);
        var unran = await refusing.RunRunner!(new AgentRunnerCall("r1", "writer", [], new Dictionary<string, string>(), Path.Combine(step, "runner-runs", "r1")), Token);

        Assert.Equal((false, $"the measure call 'm4' of 'implement' {why}"), (unmeasured.Measured, unmeasured.Reason));
        Assert.Equal($"the build_leg call 'b1' of 'implement' {why}", unbuiltLegs.Refusal);
        Assert.Equal($"the run_runner call 'r1' of 'implement' {why}", unran.Refusal);
        Assert.Single(legs.Asked);
    }

    /// <summary>
    /// A measure call naming its leg in another case than the configuration declares it is the declared leg's, resolved
    /// once at the door: the test service is asked for the leg by its declared name and its line found by it, so the cell
    /// is measured - never answered unmeasured after a whole run - and a refusal names the leg as declared.
    /// </summary>
    [Fact]
    public async Task AMeasureCall_NamingItsLegInAnotherCase_MeasuresTheDeclaredLeg()
    {
        var (harness, repository) = await RepositoryAsync(Writing(Config(localCopy: false)));
        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);
        var legs = new FakeLegs();
        var step = repository.Combine("step");
        var at = new FlowLegToolsGround(context, repository.Path, LocalCopy: false, Ground(repository.Path), step, "'implement'", "reason", RedLogs: false);
        var given = Tools(harness, legs, new TestIsolation()).Of(at)!;

        var measured = await given.Measure!(new AgentMeasureCall("m1", "NATIVE", "debug", string.Empty, "the cell", Path.Combine(step, "measures", "m1")), Token);

        Assert.Equal((true, true, "passed", (string?)null), (measured.Measured, measured.Passed, measured.Result, measured.Reason));
        Assert.Equal(["native"], Assert.IsType<TestLegsRequest>(Assert.Single(legs.Asked)).LegNames);

        var unbuilt = await given.Measure!(new AgentMeasureCall("m2", "Native", "release", string.Empty, "the cell", Path.Combine(step, "measures", "m2")), Token);

        Assert.Equal((false, "the leg 'native' builds the configuration 'debug'"), (unbuilt.Measured, unbuilt.Reason));
        Assert.Single(legs.Asked);
    }

    /// <summary><paramref name="config"/> with a runner that writes the tree beside its own, <c>writer</c>.</summary>
    private static HarnessConfig Writing(HarnessConfig config)
    {
        config.PredefinedRunners["writer"] = new RunnerConfig { WritesTree = true, Phases = [new RunnerPhase { Name = "write", Command = ["dotnet", "--version"] }] };

        return config;
    }

    /// <summary>An agent's ground over <paramref name="tree"/>, with <paramref name="capabilities"/> - every one where none is given - and <paramref name="writes"/> narrowing its writes.</summary>
    private static AgentPolicyGround Ground(string tree, IReadOnlyList<AgentCapability>? capabilities = null, IReadOnlyList<string>? writes = null)
        => PolicyGrounds.Of(tree, [tree], [tree], [], [], [], capabilities, writes: writes);

    /// <summary>The leg tools over <paramref name="legs"/>, held inside <paramref name="isolation"/>.</summary>
    private static FlowLegTools Tools(HarnessFactory harness, FakeLegs legs, TestIsolation isolation)
        => new(harness.FileSystem, harness.Output, harness.ChildSessions, isolation, legs, legs, legs);
}
