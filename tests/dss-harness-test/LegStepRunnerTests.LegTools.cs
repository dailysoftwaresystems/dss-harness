using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Application.Legs;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.Runs;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Tests;

public sealed partial class LegStepRunnerTests
{
    /// <summary>
    /// The leg tools an agent is given (<see cref="FlowLegTools"/>): each where its row of the registry gives it to the
    /// ground, as the runtime offers it - none to a ground that does not run - and none where the repository declares no
    /// leg; else measure, list_tests and build_leg, and run_runner with the runners declared, by name. A
    /// build_leg call runs as a build step does - the agent's tree, the legs it names, keep_going, the run's priority, each
    /// leg's isolation, under the step's process scope - its ledger kept in the call's records, and is answered with the
    /// step's output: each red leg's entry by its one owner, its log named by what the call's LogNamed names it by and its
    /// last lines beside the digest where that names it by nothing, with the isolation it ran under and the run's own summary. What its legs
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
        var at = new FlowLegToolsGround(context, repository.Path, LocalCopy: false, Ground(repository.Path), step, repository.Combine(CommittedHarness.DirectoryName), "'implement'", "reason", RedLogs: false) { Priority = 7 };
        var tools = Tools(harness, legs, new TestIsolation());

        Assert.Null(await tools.OfAsync(at with { Ground = Ground(repository.Path, [AgentCapability.Read, AgentCapability.Write]) }, Token));

        // Where the repository declares no leg there is nothing to build on, and a program to run all the same.
        var legless = (await tools.OfAsync(at with { Context = context with { Config = new HarnessConfig() } }, Token))!;
        Assert.Equal((null, null, null, null), (legless.Measure, legless.ListTests, legless.Build, legless.RunRunner));
        Assert.NotNull(legless.Programs);

        // Each leg tool is built exactly where the runtime offers it, on every ground - every set of capabilities, and the
        // run's reporter's: one rule, its row of the registry.
        var offer = new AgentToolOffer { Measure = true, ListTests = true, BuildLeg = true, Runners = ["probe", "writer"], Programs = true };
        var grounds = Enumerable.Range(0, 1 << AgentPolicyGround.EveryCapability.Count)
            .Select(set => Ground(repository.Path, [.. AgentPolicyGround.EveryCapability.Where((_, index) => (set & (1 << index)) != 0)]))
            .Append(Ground(repository.Path) with { ReporterRoot = repository.Path });

        // On a machine with an isolation, which holds the program of an agent that writes nothing.
        var isolating = Tools(harness, legs, TestIsolation.Under(new PassThroughMechanism()));

        foreach (var ground in grounds)
        {
            var built = await isolating.OfAsync(at with { Ground = ground }, Token);
            var offered = AgentTools.Offered(ground, offer).Select(tool => tool.Name).ToList();

            Assert.Equal(
                (offered.Contains(AgentMeasureSupport.ToolName), offered.Contains(AgentLegCalls.ListTestsToolName), offered.Contains(AgentLegCalls.BuildToolName), offered.Contains(AgentLegCalls.RunRunnerToolName), offered.Contains(AgentProgramCalls.ToolName)),
                (built?.Measure is not null, built?.ListTests is not null, built?.Build is not null, built?.RunRunner is not null, built?.Programs is not null));
        }

        // A program: with no isolation on this machine, one that writes named paths of its own worktree is given the tool, told by
        // the record of its start, and one that writes nothing of its tree is not, whose every call would be refused.
        var bare = Tools(harness, legs, TestIsolation.UnavailableToExecutions("this machine has none", "install one"));
        var narrowed = Ground(repository.Path) with { Writes = ["a.txt"] };

        foreach (var (standing, inCopy, gives) in new (AgentPolicyGround, bool, (bool, bool)?)[]
        {
            (Ground(repository.Path), false, (true, false)),
            (narrowed with { StepStart = new AgentStepStart(repository.Path, []) }, false, (false, true)),
            (narrowed, false, null),
            (Ground(repository.Path, [AgentCapability.Read, AgentCapability.Run]), true, null),
        })
        {
            var programs = (await bare.OfAsync(at with { Ground = standing, LocalCopy = inCopy }, Token))!.Programs;
            Assert.Equal(gives, programs is null ? null : (programs.WritesTree, programs.WritesNamed));
        }

        // With an isolation such a step's program writes its scratch alone of that tree.
        var held = TestIsolation.Under(new PassThroughMechanism());
        using (await (await Tools(harness, legs, held).OfAsync(at with { Ground = narrowed with { StepStart = new AgentStepStart(repository.Path, []) } }, Token))!.Programs!.Isolate(null, Token))
        {
            Assert.Equal([AgentScratch.Of(repository.Path)], Assert.Single(held.Executions).WritableRoots);
        }

        // One that only reads works in a tree of its own that nothing is folded of: its programs write there as ever.
        var reader = Ground(repository.Path, [AgentCapability.Read, AgentCapability.Run]);
        Assert.True((await bare.OfAsync(at with { Ground = reader, Scratch = true }, Token))!.Programs!.WritesTree);

        var given = (await tools.OfAsync(at, Token))!;

        Assert.NotNull(given.Measure);
        Assert.NotNull(given.ListTests);
        Assert.Equal(["probe", "writer"], given.Runners);

        // The legs the repository declares, in the order its configuration declares them: what the leg tools' schemas take.
        var twoLegs = new HarnessConfig { Legs = { ["zeta"] = context.Config.Legs["native"], ["alpha"] = context.Config.Legs["native"] } };

        Assert.Equal(["native"], given.Legs);
        Assert.Equal(["zeta", "alpha"], (await tools.OfAsync(at with { Context = context with { Config = twoLegs } }, Token))!.Legs);

        var records = Path.Combine(step, "builds", "call-1");
        var unread = await given.Build!(new AgentBuildCall("call-1", ["native"], KeepGoing: true, records), Token);
        var asked = Assert.IsType<BuildLegsRequest>(Assert.Single(legs.Asked));

        Assert.Equal((repository.Path, "native", true, false, false, 7), (asked.Directory, Assert.Single(asked.LegNames!), asked.KeepGoing, asked.LocalCopy, asked.InPlace, asked.Priority));
        Assert.Null(asked.TreeHold);
        Assert.NotNull(asked.Isolation);
        Assert.NotNull(legs.Scope);
        Assert.True(File.Exists(Path.Combine(records, OrchestratorLayout.StepLedgerFileName)));
        Assert.Equal((false, null), (unread.Passed, unread.Refusal));

        // In an agent's worktree a build keeps what it left of the tree, as a measure does, so it is never taken for an edit.
        Assert.False(File.Exists(LegTreeStand.FileIn(records)));
        var left = Path.Combine(step, "builds", "call-0");
        _ = await (await tools.OfAsync(at with { RedLogs = true }, Token))!.Build!(new AgentBuildCall("call-0", ["native"], KeepGoing: true, left), Token);
        Assert.NotNull(LegTreeStand.Read(harness.FileSystem, left));
        legs.Asked.RemoveAt(legs.Asked.Count - 1);
        Assert.Equal("a leg failed", unread.Output!["summary"]!.GetValue<string>());
        Assert.NotNull(unread.Output["isolation"]);

        var red = Assert.Single(unread.Output["red"]!.AsArray())!;

        Assert.Equal(("native", "build", "the build failed", null), (red["leg"]!.GetValue<string>(), red["phase"]!.GetValue<string>(), red["detail"]!.GetValue<string>(), red["log"]?.GetValue<string>()));
        Assert.Contains("boom", red["tail"]!.AsArray().Select(line => line!.GetValue<string>()));

        // What the call's legs hold of the main tree is the call's to hand, and its legs' to take as their run orders it.
        Func<CancellationToken, Task<IDisposable?>> hold = _ => Task.FromResult<IDisposable?>(null);
        var read = await given.Build!(new AgentBuildCall("call-2", ["native"], KeepGoing: false, Path.Combine(step, "builds", "call-2")) { LogNamed = path => path == log ? "handed-x" : null, HoldTree = hold }, Token);

        // The answer names the log by the call's namer's own value - a path, an id - never by one of its own.
        Assert.Equal("handed-x", read.Output!["red"]![0]!["log"]!.GetValue<string>());
        Assert.False(Assert.IsType<BuildLegsRequest>(legs.Asked[^1]).KeepGoing);
        Assert.Same(hold, Assert.IsType<BuildLegsRequest>(legs.Asked[^1]).TreeHold);

        // Where the agent works in a worktree of its own, each red leg's log is kept among the call's records, and the namer
        // is asked about that copy - under the call's logs/ - never the leg's own log, which goes with the worktree.
        var keeping = (await tools.OfAsync(at with { RedLogs = true }, Token))!;
        var copied = Path.Combine(step, "builds", "call-3");
        var copy = PhaseLogs.OfLeg(Path.Combine(copied, OrchestratorLayout.StepLogsDirectoryName), "native", "build");
        var kept = await keeping.Build!(new AgentBuildCall("call-3", ["native"], KeepGoing: false, copied) { LogNamed = path => path == copy ? "handed-copy" : path == log ? "handed-x" : null }, Token);

        Assert.Equal("handed-copy", kept.Output!["red"]![0]!["log"]!.GetValue<string>());
        Assert.Equal(File.ReadAllText(log), File.ReadAllText(copy));
    }

    /// <summary>
    /// Every leg tool's red entry - measure's, list_tests', build_leg's and run_runner's - hands the digest's root and says
    /// the id read_result reads an item of it by: the one the call keeps the digest whole under, so an item the root says in
    /// one row is read back whole by that id. Red where a tool hands its entry no reading (FlowLegTools' LogsFor), or the
    /// log's one owner drops it (FlowStepLegs.RedLogOf).
    /// </summary>
    [Fact]
    public async Task EveryLegToolsRedEntry_SaysTheIdItsItemsAreReadBy_ItsDigestKeptWhole()
    {
        var (harness, repository) = await RepositoryAsync(Writing(Config(localCopy: false)));
        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);

        // A log that costs more than the root, so the root goes.
        var log = repository.WriteFile("native.build.log", string.Concat(Enumerable.Repeat("a line the build printed\n", 400)) + "error CS0103: x\n");
        var digest = ResultDigest.Of([new Diagnostic("csc", "error", "CS0103", "x", "src/Store.cs", 1, 1, Log: (401, 401)), new Diagnostic("csc", "error", "CS0246", "y", "src/Other.cs", 2, 2)], [], []);
        var legs = new FakeLegs
        {
            Answer = Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Failed, TailPhase = "build", Detail = "the build failed", Logs = [new PhaseLogFile("build", log)], Digest = digest }], HarnessExit.CommandFailed, "a leg failed"),
        };
        var step = repository.Combine("step");
        var at = new FlowLegToolsGround(context, repository.Path, LocalCopy: false, Ground(repository.Path), step, repository.Combine(CommittedHarness.DirectoryName), "'implement'", "reason", RedLogs: false);
        var given = (await Tools(harness, legs, new TestIsolation()).OfAsync(at, Token))!;
        string Records(string id) => Path.Combine(step, "calls", id);
        string? Named(string path) => path;
        string? Kept(string? path, ResultDigest whole) => KeptResults.HandDigest(harness.FileSystem, step, path, whole);

        var measured = await given.Measure!(new AgentMeasureCall("m1", "native", [], "the cell", Records("m1")) { LogNamed = Named, DigestRead = Kept }, Token);
        var listed = await given.ListTests!(new AgentListTestsCall("l1", "native", Records("l1")) { LogNamed = Named, DigestRead = Kept }, Token);
        var built = await given.Build!(new AgentBuildCall("b1", ["native"], KeepGoing: false, Records("b1")) { LogNamed = Named, DigestRead = Kept }, Token);
        var ran = await given.RunRunner!(new AgentRunnerCall("r1", "probe", [], ActionKit.ByAnAgent(new Dictionary<string, string>()), Records("r1")) { LogNamed = Named, DigestRead = Kept }, Token);

        foreach (var (tool, red) in new[] { ("measure", measured.Red), ("list_tests", listed.Red), ("build_leg", built.Output!["red"]![0]), ("run_runner", ran.Output!["red"]![0]) })
        {
            Assert.Equal((tool, "d1", log, KeptResults.HandedId(step, log)), (tool, red!["digest"]!["first"]!["item"]!.GetValue<string>(), red["log"]!.GetValue<string>(), red["read"]?.GetValue<string>()));
        }

        var (from, kept) = KeptResults.Of(harness.FileSystem, step).DigestOf(KeptResults.HandedId(step, log))!.Value;

        Assert.Equal((log, digest.Item("d2")!.ToJsonString()), (from, kept.Item("d2")!.ToJsonString()));
    }

    /// <summary>
    /// Every leg tool's answer says how long its leg was held back by its machine and for what, read from the run's own
    /// record, and says why where that record does not read - so what the call took is not taken for what its build and its
    /// tests did. Red where a tool's answer leaves it out (FlowLegTools.WaitedIn).
    /// </summary>
    [Fact]
    public async Task EveryLegToolsAnswer_SaysHowLongItsLegWaitedToBeLetStart()
    {
        var (harness, repository) = await RepositoryAsync(Writing(Config(localCopy: false)));
        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);
        var run = repository.Combine("run");
        var clock = new ManualClock();
        Directory.CreateDirectory(run);

        using (var log = new RunLog(harness.FileSystem, harness.Output, clock, "test", watch: null))
        {
            log.Began(RunId.New(), run);
            log.Admitting("native", "native", new AdmissionTold(AdmissionStage.Memory));
            clock.Advance(TimeSpan.FromSeconds(49));
            log.Admitting("native", "native", new AdmissionTold(AdmissionStage.Taken));
        }

        var legs = new FakeLegs { Answer = Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Passed }], HarnessExit.Success, "passed") with { RunDirectory = run } };
        var step = repository.Combine("step");
        var at = new FlowLegToolsGround(context, repository.Path, LocalCopy: false, Ground(repository.Path), step, repository.Combine(CommittedHarness.DirectoryName), "'implement'", "reason", RedLogs: false);
        var given = (await Tools(harness, legs, new TestIsolation()).OfAsync(at, Token))!;

        foreach (var (tool, said) in await AnswersAsync("told"))
        {
            Assert.Equal((tool, """[{"leg":"native","for":"memory","seconds":49}]""", false), (tool, said["waited"]?.ToJsonString(), said.ContainsKey("waitedUntold")));
        }

        File.WriteAllText(RunLog.FileOf(run), "no line of a record\n");

        foreach (var (tool, said) in await AnswersAsync("untold"))
        {
            Assert.False(said.ContainsKey("waited"), tool);
            Assert.Contains("the run's own record, does not read", (string?)said["waitedUntold"], StringComparison.Ordinal);
        }

        async Task<IReadOnlyList<(string Tool, JsonObject Said)>> AnswersAsync(string calls)
        {
            string Records(string tool) => Path.Combine(step, calls, tool);
            var measure = new AgentMeasureCall("m", "native", [], "the cell", Records("m"));
            var list = new AgentListTestsCall("l", "native", Records("l"));

            return
            [
                ("measure", AgentMeasureSupport.Said(measure, await given.Measure!(measure, Token))),
                ("list_tests", AgentLegCalls.ListedSaid(list, await given.ListTests!(list, Token))),
                ("build_leg", (await given.Build!(new AgentBuildCall("b", ["native"], KeepGoing: false, Records("b")), Token)).Output!),
                ("run_runner", (await given.RunRunner!(new AgentRunnerCall("r", "probe", [], ActionKit.ByAnAgent(new Dictionary<string, string>()), Records("r")), Token)).Output!),
            ];
        }
    }

    /// <summary>
    /// Every leg tool's answer says who mends what ended its leg where no change of the code does - by the leg's line, by the whole run's end and by a refusal raised before a leg ran - and says nothing
    /// of a red leg, which the code mends, nor of a call that asked for what there is not. A problem shown by such calls alone rests on a refusal, read of the calls' own records; one that cites any other
    /// call does not. Red where a tool leaves it out, or a refusal is read as a finding of the code.
    /// </summary>
    [Theory]
    [InlineData("leg", LegVerdict.FileFailed, HarnessExit.FileFailed, "person")]
    [InlineData("leg", LegVerdict.NotAdmitted, LegExit.NotAdmitted, "time")]
    [InlineData("leg", LegVerdict.Failed, HarnessExit.CommandFailed, null)]
    [InlineData("ended", LegVerdict.Passed, HarnessExit.Refused, "person")]
    [InlineData("raised", LegVerdict.Passed, HarnessExit.ConfigInvalid, "person")]
    [InlineData("raised", LegVerdict.Passed, HarnessExit.UsageError, null)]
    public async Task EveryLegToolsAnswer_SaysWhoMendsARefusal_AndAProblemShownByItAloneRestsOnIt(string where, LegVerdict verdict, int exit, string? mend)
    {
        var (harness, repository) = await RepositoryAsync(Writing(Config(localCopy: false)));
        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);
        var refusal = new HarnessException(exit, "the tool refused");
        var legs = new FakeLegs
        {
            Answer = Result([new LegEntry { Leg = "native", Verdict = verdict, Detail = "why" }], exit, "the run ended") with { Stopped = where == "ended", EndedBy = where == "ended" ? refusal : null },
            Answering = where == "raised" ? _ => throw refusal : null,
        };
        var steps = repository.Combine("steps");
        var step = Path.Combine(steps, "one");
        var at = new FlowLegToolsGround(context, repository.Path, LocalCopy: false, Ground(repository.Path), step, repository.Combine(CommittedHarness.DirectoryName), "'implement'", "reason", RedLogs: false);
        var given = (await Tools(harness, legs, new TestIsolation()).OfAsync(at, Token))!;

        string Records(string tool) => AgentLegCalls.RecordsOf(step, tool, "c");
        var measure = new AgentMeasureCall("c", "native", [], "the cell", Records(AgentMeasureSupport.ToolName));
        var list = new AgentListTestsCall("c", "native", Records(AgentLegCalls.ListTestsToolName));
        var build = new AgentBuildCall("c", ["native"], KeepGoing: false, Records(AgentLegCalls.BuildToolName));
        var run = new AgentRunnerCall("c", "probe", [], ActionKit.ByAnAgent(new Dictionary<string, string>()), Records(AgentLegCalls.RunRunnerToolName));

        (string Tool, string Records, JsonObject Said)[] answers =
        [
            (AgentMeasureSupport.ToolName, measure.Records, AgentMeasureSupport.Said(measure, await given.Measure!(measure, Token))),
            (AgentLegCalls.ListTestsToolName, list.Records, AgentLegCalls.ListedSaid(list, await given.ListTests!(list, Token))),
            (AgentLegCalls.BuildToolName, build.Records, AgentLegCalls.Said([], await given.Build!(build, Token), build.Records)),
            (AgentLegCalls.RunRunnerToolName, run.Records, AgentLegCalls.Said([], await given.RunRunner!(run, Token), run.Records)),
        ];

        foreach (var (tool, records, said) in answers)
        {
            Assert.Equal((tool, mend), (tool, (string?)said["mend"]));
            Assert.Equal((tool, where == "raised" && mend is not null ? HarnessLayout.ConfigFileRelative : null), (tool, (string?)said["file"]));

            Directory.CreateDirectory(records);
            File.WriteAllText(Path.Combine(records, tool == AgentMeasureSupport.ToolName ? AgentMeasureSupport.RecordFileName : AgentLegCalls.CallFileName), said.ToJsonString());
        }

        AgentCitedCall? Calls(int number) => number switch
        {
            >= 1 and <= 4 => new AgentCitedCall(number, "c", "one", answers[number - 1].Tool, "{}", "refused"),
            5 => new AgentCitedCall(5, "s", "one", AgentTools.ViewFile, "{}", "12 lines"),
            _ => null,
        };
        bool Rests(string evidence) => ReportedReds.RestsOnARefusal(harness.FileSystem, JsonNode.Parse(evidence), Calls, steps);

        Assert.Equal(mend is not null, Rests("""[{"call":1},{"call":2},{"call":3},{"call":4},"the build ends at once"]"""));
        Assert.False(Rests("""[{"call":3},{"call":5}]"""));
        Assert.False(Rests("""["the build ends at once"]"""));
    }

    /// <summary>
    /// A measure's and a build_leg's answer name where the leg builds and what its project declares the build to make: from the
    /// agent's tree's root where that is in it - a leg's copy too - else as the leg's machine spells it; nothing of a leg that
    /// builds nothing. Red where an agent is left to look for what it built.
    /// </summary>
    [Fact]
    public async Task AMeasuresAndABuildsAnswer_NameWhereTheLegBuilds_AndWhatItMakes()
    {
        var (harness, repository) = await RepositoryAsync(Writing(Config(localCopy: false)));
        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);
        var directory = repository.Combine(".legs", "native", "build", "x");
        WorkedBuild? build = null;
        var legs = new FakeLegs
        {
            Answering = _ => Result(
                [new LegEntry { Leg = "native", Verdict = LegVerdict.Passed, Tree = new WorkedTree(repository.Path) { Build = build } }],
                HarnessExit.Success,
                "passed"),
        };
        var step = repository.Combine("step");
        var at = new FlowLegToolsGround(context, repository.Path, LocalCopy: false, Ground(repository.Path), step, repository.Combine(CommittedHarness.DirectoryName), "'implement'", "reason", RedLogs: false);
        var given = (await Tools(harness, legs, new TestIsolation()).OfAsync(at, Token))!;

        foreach (var (at2, said) in new (WorkedBuild?, string?)[]
        {
            (new WorkedBuild(directory, [Path.Combine(directory, "bin/app")]), """[{"leg":"native","directory":".legs/native/build/x","outputs":[".legs/native/build/x/bin/app"]}]"""),
            (new WorkedBuild("~/copy/build/x", []), """[{"leg":"native","directory":"~/copy/build/x"}]"""),
            (null, null),
        })
        {
            build = at2;
            var call = new AgentMeasureCall("m", "native", [], "the cell", Path.Combine(step, "m"));
            var built = await given.Build!(new AgentBuildCall("b", ["native"], KeepGoing: false, Path.Combine(step, "b")), Token);

            Assert.Equal(
                (said, said),
                (AgentMeasureSupport.Said(call, await given.Measure!(call, Token))["built"]?.ToJsonString(), built.Output!["built"]?.ToJsonString()));
        }
    }

    /// <summary>Every leg tool's call tells where its legs stand as its progress, where someone is shown it. Red where a call's legs are run with no watch of it.</summary>
    [Fact]
    public async Task EveryLegToolsCall_TellsWhereItsLegsStand_AsItsProgress()
    {
        using var seen = new SemaphoreSlim(0);
        var (harness, repository) = await RepositoryAsync(Writing(Config(localCopy: false)));
        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);
        var legs = new FakeLegs
        {
            WhileItRuns = watch =>
            {
                watch.Placed([new LegPlace("native", InACopy: false)]);
                Assert.True(seen.Wait(TestBound.Hang.Span, Token));
            },
        };
        var step = repository.Combine("step");
        var at = new FlowLegToolsGround(context, repository.Path, LocalCopy: false, Ground(repository.Path), step, repository.Combine(CommittedHarness.DirectoryName), "'implement'", "reason", RedLogs: false);
        var given = (await Tools(harness, legs, new TestIsolation()).OfAsync(at, Token))!;
        string Records(string tool) => Path.Combine(step, tool);

        foreach (var call in new Func<Task>[]
        {
            () => given.Measure!(new AgentMeasureCall("m", "native", [], "the cell", Records("m")), Token),
            () => given.ListTests!(new AgentListTestsCall("l", "native", Records("l")), Token),
            () => given.Build!(new AgentBuildCall("b", ["native"], KeepGoing: false, Records("b")), Token),
            () => given.RunRunner!(new AgentRunnerCall("r", "probe", [], ActionKit.ByAnAgent(new Dictionary<string, string>()), Records("r")), Token),
        })
        {
            var progress = new CallProgress("c", "measure", mask: null, TimeProvider.System, (state, _) =>
            {
                if (state.Said() == "ended: 0 of 1 leg; native begins")
                {
                    seen.Release();
                }

                return Task.CompletedTask;
            });

            using (progress.Enter())
            {
                await call();
            }

            await progress.EndAsync();
        }

        Assert.Equal((4, 0), (legs.Asked.Count, seen.CurrentCount));
    }

    /// <summary>
    /// A leg tool whose legs ran is told that it ran and how they ended, and that its answer is lost and why, naming no path,
    /// whichever write made once they had ended fails: the ledger whole, where every leg passed, and the digest a red leg's
    /// entry hands, kept in the conversation's results. Red where either goes to the one answer of every tool's fault, in the
    /// system's words, which name the file's path (FlowLegTools' EndedAsync and Recorded).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALegToolWhoseRecordFailsOnceItsLegsEnded_IsToldItRan_AndHowTheyEnded_NeverByAPath(bool ledger)
    {
        var (harness, repository) = await RepositoryAsync(Writing(Config(localCopy: false)));
        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);
        var step = repository.Combine("step");
        var log = repository.WriteFile("native.build.log", string.Concat(Enumerable.Repeat("a line the build printed\n", 400)) + "error CS0103: x\n");
        var digest = ResultDigest.Of([new Diagnostic("csc", "error", "CS0103", "x", "src/Store.cs", 1, 1, Log: (401, 401))], [], []);
        var legs = new FakeLegs
        {
            Answering = asked => !ledger
                ? Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Failed, TailPhase = "build", Detail = "the build failed", Logs = [new PhaseLogFile("build", log)], Digest = digest }], HarnessExit.CommandFailed, "a leg failed")
                : Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Passed, Listed = asked is TestLegsRequest { ListTests: true } ? [] : null }], HarnessExit.Success, "passed"),
        };
        var files = new Denying(harness.FileSystem, path => ledger
            ? Path.GetFileName(path) == OrchestratorLayout.StepLedgerFileName
            : path.StartsWith(Path.Combine(step, AgentCallRecords.ToolResultsDirectoryName), StringComparison.Ordinal));
        var ground = Ground(repository.Path);
        var at = new FlowLegToolsGround(context, repository.Path, LocalCopy: false, ground, step, repository.Combine(CommittedHarness.DirectoryName), "'implement'", "reason", RedLogs: false);
        using var fetch = new DssHarness.Core.Web.HarnessFetch(new RunningToolDouble("1.2.3"), WebNamesDouble.AllPublic, new WebEndpoint(_ => WebEndpoint.Page("page", "text/plain")));
        var host = new AgentToolHost(files, harness.Platform, harness.GitClient, new DssHarness.Core.Execution.PhaseRunner(harness.ProcessRunner, files, harness.Output), harness.ChildSessions, fetch, new RunningToolDouble("1.2.3"), TimeProvider.System);
        using var runtime = host.Open(
            AgentRuns.Of(step, repository.Path, ground: ground) with { Legs = await Tools(harness, legs, new TestIsolation(), files).OfAsync(at, Token) },
            new RecordedEvents(),
            native: null);
        var how = ledger ? "did what it was asked" : "did not do what it was asked";

        foreach (var (tool, input) in new[]
        {
            (AgentMeasureSupport.ToolName, """{"leg": "native", "cell": "the cell"}"""),
            (AgentLegCalls.ListTestsToolName, """{"leg": "native"}"""),
            (AgentLegCalls.BuildToolName, """{"legs": ["native"]}"""),
            (AgentLegCalls.RunRunnerToolName, """{"runner": "probe"}"""),
        })
        {
            var told = await runtime.RunAsync(new AgentToolCallRequest(tool, tool, input), Token);

            Assert.Equal((false, true, $"{tool} ran and {how}, and its answer is lost: the system denied keeping the call's record"), (told.Ok, told.Ran, told.Text));
        }

        Assert.Equal(4, legs.Asked.Count);
    }

    /// <summary>
    /// A leg tool whose red leg's log does not read as its answer weighs it against the root is answered with the root and the
    /// leg's last lines, as where no log is here, the log named all the same: a read that fails is no write of the call's
    /// record, so the call is never told its answer is lost. Red where the read's failure is taken for the record's
    /// (FlowLegTools.Recorded), or ends the entry's making (ResultDigest.Handed).
    /// </summary>
    [Fact]
    public async Task ALegToolWhoseRedLogDoesNotRead_IsAnsweredWithTheRootAndTheLastLines_ItsRecordKept()
    {
        var (harness, repository) = await RepositoryAsync(Writing(Config(localCopy: false)));
        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);

        // A log that costs less than the root, so its lines are read to weigh it.
        var log = repository.WriteFile("native.build.log", "error CS0103: x\n");
        var digest = ResultDigest.Of([new Diagnostic("csc", "error", "CS0103", "x", "src/Store.cs", 1, 1, Log: (1, 1))], [], []);
        var legs = new FakeLegs
        {
            Answer = Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Failed, TailPhase = "build", Detail = "the build failed", Logs = [new PhaseLogFile("build", log)], LogTail = ["error CS0103: x"], Digest = digest }], HarnessExit.CommandFailed, "a leg failed"),
        };
        var step = repository.Combine("step");
        var files = new Denying(harness.FileSystem, _ => false, unread: path => path == log);
        var at = new FlowLegToolsGround(context, repository.Path, LocalCopy: false, Ground(repository.Path), step, repository.Combine(CommittedHarness.DirectoryName), "'implement'", "reason", RedLogs: false);
        var given = (await Tools(harness, legs, new TestIsolation(), files).OfAsync(at, Token))!;
        string Records(string id) => Path.Combine(step, "calls", id);
        string? Named(string path) => path;
        string? Kept(string? path, ResultDigest whole) => KeptResults.HandDigest(harness.FileSystem, step, path, whole);

        var measured = await given.Measure!(new AgentMeasureCall("m1", "native", [], "the cell", Records("m1")) { LogNamed = Named, DigestRead = Kept }, Token);
        var listed = await given.ListTests!(new AgentListTestsCall("l1", "native", Records("l1")) { LogNamed = Named, DigestRead = Kept }, Token);
        var built = await given.Build!(new AgentBuildCall("b1", ["native"], KeepGoing: false, Records("b1")) { LogNamed = Named, DigestRead = Kept }, Token);
        var ran = await given.RunRunner!(new AgentRunnerCall("r1", "probe", [], ActionKit.ByAnAgent(new Dictionary<string, string>()), Records("r1")) { LogNamed = Named, DigestRead = Kept }, Token);
        var root = ResultDigest.Handed(digest, ["error CS0103: x"], PhaseParsers.AsRead, log: null).Digest!.ToJsonString();

        foreach (var (tool, red) in new[] { ("measure", measured.Red), ("list_tests", listed.Red), ("build_leg", built.Output!["red"]![0]), ("run_runner", ran.Output!["red"]![0]) })
        {
            Assert.Equal(
                (tool, """["error CS0103: x"]""", root, log, KeptResults.HandedId(step, log)),
                (tool, red!["tail"]!.ToJsonString(), red["digest"]!.ToJsonString(), red["log"]!.GetValue<string>(), red["read"]?.GetValue<string>()));
        }

        Assert.Equal(4, legs.Asked.Count);
    }

    /// <summary>
    /// A file system that denies every whole write of a file <paramref name="denied"/> takes, and every read of one
    /// <paramref name="unread"/> takes, in the system's words, which name it.
    /// </summary>
    private sealed class Denying(IFileSystem inner, Func<string, bool> denied, Func<string, bool>? unread = null) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path)
            => unread?.Invoke(path) is true ? throw new UnauthorizedAccessException($"Access to the path '{path}' is denied.") : base.OpenRead(path);

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (denied(path))
            {
                throw new UnauthorizedAccessException($"Access to the path '{path}' is denied.");
            }

            base.WriteAtomic(path, write, cancellationToken);
        }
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
        var at = new FlowLegToolsGround(context, repository.Path, LocalCopy: false, Ground(repository.Path), step, repository.Combine(CommittedHarness.DirectoryName), "'implement'", "reason", RedLogs: false);
        var tools = Tools(harness, legs, new TestIsolation());
        var given = (await tools.OfAsync(at, Token))!;
        string Records(string id) => Path.Combine(step, "runner-runs", id);

        var inputs = ActionKit.ByAnAgent(new Dictionary<string, string> { ["size"] = "3" });
        var probe = await given.RunRunner!(new AgentRunnerCall("c1", "probe", [], inputs, Records("c1")), Token);
        var asked = Assert.IsType<RunnerLegsRequest>(legs.Asked[^1]);

        Assert.Equal((true, null), (probe.Passed, probe.Refusal));
        Assert.Null(asked.TreeWritten);
        Assert.Equal(("probe", null, false, false), (asked.Runner, asked.LegNames, asked.InPlace, asked.LocalCopy));
        Assert.Same(inputs, asked.Inputs);
        Assert.True(File.Exists(Path.Combine(Records("c1"), OrchestratorLayout.StepLedgerFileName)));

        Func<CancellationToken, Task<IDisposable?>> hold = _ => Task.FromResult<IDisposable?>(null);

        _ = await (await tools.OfAsync(at with { LocalCopy = true }, Token))!.RunRunner!(new AgentRunnerCall("c2", "probe", ["native"], ActionKit.ByAnAgent(new Dictionary<string, string>()), Records("c2")) { HoldTree = hold }, Token);

        Assert.Equal((true, "native"), (Assert.IsType<RunnerLegsRequest>(legs.Asked[^1]).LocalCopy, Assert.Single(legs.Asked[^1].LegNames!)));
        Assert.Null(asked.TreeHold);
        Assert.Same(hold, Assert.IsType<RunnerLegsRequest>(legs.Asked[^1]).TreeHold);

        // What follows a writer's writes of the tree is the call's own, handed to the service, which runs it where the run
        // writes the tree; the runner named as declared.
        Func<Task> written = () => Task.CompletedTask;
        var writingLegs = new FakeLegs { Answer = Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Passed }], HarnessExit.Success, "passed") };
        var wrote = await (await Tools(harness, writingLegs, new TestIsolation()).OfAsync(at, Token))!.RunRunner!(new AgentRunnerCall("c3", "WRITER", [], ActionKit.ByAnAgent(new Dictionary<string, string>()), Records("c3")) { TreeWritten = written }, Token);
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
            _ = await (await tools.OfAsync(ground, Token))!.RunRunner!(new AgentRunnerCall("c4", "writer", [], ActionKit.ByAnAgent(new Dictionary<string, string>()), Records("c4")), Token);

            Assert.Equal(why, Assert.IsType<RunnerLegsRequest>(legs.Asked[^1]).WritesTheTree!("the runner 'writer'"));
        }

        Assert.Equal(
            "the run check 'writer' of the runner 'probe' writes the tree (writesTree), and this agent writes no file. Nothing was run.",
            Assert.IsType<RunnerLegsRequest>(legs.Asked[^3]).WritesTheTree!("the run check 'writer' of the runner 'probe'"));

        var count = legs.Asked.Count;
        var absent = await given.RunRunner!(new AgentRunnerCall("c5", "absent", [], ActionKit.ByAnAgent(new Dictionary<string, string>()), Records("c5")), Token);

        Assert.Equal((false, DeclaredName.NotDeclared("absent", "predefinedRunners", context.Config.PredefinedRunners.Keys)), (absent.Passed, absent.Refusal));
        Assert.Null(absent.Output);
        Assert.Equal(count, legs.Asked.Count);
    }

    /// <summary>
    /// A measure call tests the leg it names with the tests it names given as tests named to run, never as a filter, as a
    /// test step does, and answers a red leg measured and failed with its entry as a leg step hands it - the phase, the
    /// detail, the lines it printed - and its detail alone beside it; a leg the repository does not declare and a test
    /// named by nothing are unmeasured, nothing run. Where
    /// agentPolicy.isolation is required and this machine has none, every leg tool runs nothing and says why, naming the
    /// call and its step.
    /// </summary>
    [Fact]
    public async Task AMeasureCall_AnswersARedLegWithItsEntry_AndUnderRequiredWithNoIsolation_EveryLegToolRunsNothing()
    {
        var (harness, repository) = await RepositoryAsync(Writing(Config(localCopy: false)));
        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);
        var log = repository.Combine("native.test.log");
        File.WriteAllText(log, "boom\n");
        var legs = new FakeLegs
        {
            Answer = Result(
                [new LegEntry { Leg = "native", Verdict = LegVerdict.Failed, TailPhase = "test", Detail = "a test failed", LogTail = ["boom"], Logs = [new PhaseLogFile("test", log)] }],
                HarnessExit.CommandFailed,
                "a leg failed"),
        };
        var step = repository.Combine("step");
        var at = new FlowLegToolsGround(context, repository.Path, LocalCopy: true, Ground(repository.Path), step, repository.Combine(CommittedHarness.DirectoryName), "'implement'", "reason", RedLogs: false) { Priority = 3 };
        var given = (await Tools(harness, legs, new TestIsolation()).OfAsync(at, Token))!;
        string Records(string id) => Path.Combine(step, "measures", id);

        Func<CancellationToken, Task<IDisposable?>> hold = _ => Task.FromResult<IDisposable?>(null);
        var measured = await given.Measure!(new AgentMeasureCall("m1", "native", ["Shape"], "the cell", Records("m1")) { HoldTree = hold, LogNamed = path => path == log ? "handed-x" : null }, Token);
        var asked = Assert.IsType<TestLegsRequest>(Assert.Single(legs.Asked));

        Assert.Same(hold, asked.TreeHold);

        Assert.Equal((true, false, "failed", "a test failed", null), (measured.Measured, measured.Passed, measured.Verdict, measured.Detail, measured.Reason));
        Assert.Equal(("native", "test", "a test failed"), (measured.Red!["leg"]!.GetValue<string>(), measured.Red["phase"]!.GetValue<string>(), measured.Red["detail"]!.GetValue<string>()));
        Assert.Contains("boom", measured.Red["tail"]!.AsArray().Select(line => line!.GetValue<string>()));
        Assert.Equal("handed-x", measured.Red["log"]!.GetValue<string>());
        Assert.Equal(["Shape"], asked.Tests!.Tests);
        Assert.Equal((0, true, 3), (asked.Filters.Count, asked.LocalCopy, asked.Priority));

        var undeclared = await given.Measure!(new AgentMeasureCall("m2", "absent", [], "the cell", Records("m2")), Token);
        var blank = await given.Measure!(new AgentMeasureCall("m3", "native", ["Shape", " "], "the cell", Records("m3")), Token);

        Assert.Equal((false, "no leg 'absent' is declared: the run's legs are native"), (undeclared.Measured, undeclared.Reason));
        Assert.Equal((false, "the tests the call names cannot be run: it names a test by nothing"), (blank.Measured, blank.Reason));
        Assert.Single(legs.Asked);

        var none = TestIsolation.UnavailableToExecutions("bubblewrap is not here", "install it");
        var refusing = (await Tools(harness, legs, none).OfAsync(at with { LocalCopy = false }, Token))!;
        var why = "is refused: agentPolicy.isolation is \"required\" and bubblewrap is not here, so nothing the agents wrote is built, tested or run here; install it. Nothing was run.";

        var unmeasured = await refusing.Measure!(new AgentMeasureCall("m4", "native", [], "the cell", Records("m4")), Token);
        var unbuiltLegs = await refusing.Build!(new AgentBuildCall("b1", ["native"], KeepGoing: false, Path.Combine(step, "builds", "b1")), Token);
        var unran = await refusing.RunRunner!(new AgentRunnerCall("r1", "writer", [], ActionKit.ByAnAgent(new Dictionary<string, string>()), Path.Combine(step, "runner-runs", "r1")), Token);

        Assert.Equal((false, $"the measure call 'm4' of 'implement' {why}"), (unmeasured.Measured, unmeasured.Reason));
        Assert.Equal($"the build_leg call 'b1' of 'implement' {why}", unbuiltLegs.Refusal);
        Assert.Equal($"the run_runner call 'r1' of 'implement' {why}", unran.Refusal);
        Assert.Single(legs.Asked);
    }

    /// <summary>
    /// A measure call naming its leg in another case than the configuration declares it is the declared leg's, resolved
    /// once at the door: the test service is asked for the leg by its declared name and its line found by it, so the cell
    /// is measured - never answered unmeasured after a whole run - and a refusal names the leg as declared: a name its
    /// listing does not hold measures nothing of the cell, answered unmeasured, each such name said once, as its detail in
    /// the one wording of why named tests ran none, and its reason saying where the names are listed, whatever the leg's
    /// verdict, with what the leg showed.
    /// </summary>
    [Fact]
    public async Task AMeasureCall_NamingItsLegInAnotherCase_MeasuresTheDeclaredLeg()
    {
        var (harness, repository) = await RepositoryAsync(Writing(Config(localCopy: false)));
        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);
        var absent = new DssHarness.Core.Testing.Affected.AffectedLeg("native", 2, [], [], false) { Asked = true, Absent = ["Shop.Gone", "Shop.Lost"] };
        var legs = new FakeLegs
        {
            Answering = request => request is TestLegsRequest { Tests: not null }
                ? Result([new LegEntry { Leg = "native", Verdict = LegVerdict.SkippedNotSelected, Detail = "ran none of its tests", Affected = absent }], HarnessExit.Success, "skipped")
                : null,
        };
        var step = repository.Combine("step");
        var at = new FlowLegToolsGround(context, repository.Path, LocalCopy: false, Ground(repository.Path), step, repository.Combine(CommittedHarness.DirectoryName), "'implement'", "reason", RedLogs: false);
        var given = (await Tools(harness, legs, new TestIsolation()).OfAsync(at, Token))!;

        var measured = await given.Measure!(new AgentMeasureCall("m1", "NATIVE", [], "the cell", Path.Combine(step, "measures", "m1")), Token);

        Assert.Equal((true, true, "passed", (string?)null), (measured.Measured, measured.Passed, measured.Result, measured.Reason));
        Assert.Equal(["native"], Assert.IsType<TestLegsRequest>(Assert.Single(legs.Asked)).LegNames);

        var unlisted = await given.Measure!(new AgentMeasureCall("m2", "Native", ["Shop.CartTests", "Shop.Gone", "Shop.Lost"], "the cell", Path.Combine(step, "measures", "m2")), Token);

        Assert.Equal(
            (false, "skipped-not-selected", "ran none of its tests: its 2 unit(s) hold no unit and no test named 'Shop.Gone', 'Shop.Lost', and a name is taken only as its listing names it", "the leg 'native' ran none of the tests named, as its detail says, so nothing of the cell was measured: list_tests gives each name as the leg's listing names it, and says each its runner runs none of"),
            (unlisted.Measured, unlisted.Verdict, unlisted.Detail, unlisted.Reason));
        Assert.Equal("ran none of its tests", unlisted.Unpassed!["detail"]!.GetValue<string>());
        Assert.Equal(["Shop.CartTests", "Shop.Gone", "Shop.Lost"], Assert.IsType<TestLegsRequest>(legs.Asked[1]).Tests!.Tests);
        Assert.Equal(2, legs.Asked.Count);
    }

    /// <summary>
    /// A measure call that names tests judges the cell by how each name came out itself, as the run's reports say (the leg's
    /// line's asked): a leg that passed with each name passed is measured and passed; one whose reports say a name was
    /// skipped, or name it not at all, or whose line says nothing of each, measured nothing, each such name said; a name
    /// whose tests the leg's listing says its runner runs none of ran nothing, whatever the verdict; a red leg is measured and
    /// failed where a name came out red, or where it failed at its build, before any test ran; a red leg whose reports name
    /// none of the names red - a name passed while another test failed, a name skipped, a name no report names while which
    /// tests are red is not known, or a line that says nothing of each - measured nothing, each said, its red entry given;
    /// a leg that failed having chosen none of the tests named - its listing failed, or a name is not in it - measured
    /// nothing, its red entry given; and a call naming no test is measured by the leg's verdict alone.
    /// </summary>
    [Fact]
    public async Task AMeasureCall_IsMeasuredOnlyWhereEachTestItNamesRan()
    {
        var (harness, repository) = await RepositoryAsync(Writing(Config(localCopy: false)));
        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);
        var chose = new AffectedLeg("native", 2, [new AffectedUnit("Shop.CartTests", AffectedSources.Asked, ["Shop.CartTests.Adds", "Shop.CartTests.Waits"], [], [])], [], false) { Asked = true };
        var off = new AffectedLeg("native", 2, [], [], false) { Asked = true, Off = ["Shop.CartTests.Waits"] };
        var unlisted = new AffectedLeg("native", 0, [], [], false) { Asked = true };
        var absent = new AffectedLeg("native", 2, [], [], false) { Asked = true, Absent = ["Shop.Gone"] };
        const string Unlisting = "a runner could not list its tests to find those it was asked to run: test.list exited 3";
        LegEntry Passed(IReadOnlyList<LegAgainTest>? asked) => new() { Leg = "native", Verdict = LegVerdict.Passed, Affected = chose, Asked = asked };
        LegEntry Red(DssHarness.Core.Testing.LegRed? red, IReadOnlyList<LegAgainTest>? asked)
            => new() { Leg = "native", Verdict = LegVerdict.Failed, TailPhase = red is null ? "build" : "test", Detail = "a phase failed", Affected = chose, Red = red, Asked = asked };
        var adds = new DssHarness.Core.Testing.LegRed([new DssHarness.Core.Testing.LegRedTest("Shop.CartTests.Adds", "Shop.CartTests")]);
        var waits = new DssHarness.Core.Testing.LegRed([new DssHarness.Core.Testing.LegRedTest("Shop.CartTests.Waits", "Shop.CartTests")]);
        var answers = new Queue<LegRunResult>(
        [
            Result([Passed([new("Shop.CartTests.Adds", "Shop.CartTests", AgainOutcomes.Passed), new("Shop.CartTests", "Shop.CartTests", AgainOutcomes.Passed)])], HarnessExit.Success, "passed"),
            Result([Passed([new("Shop.CartTests.Adds", "Shop.CartTests", AgainOutcomes.Passed), new("Shop.CartTests.Waits", "Shop.CartTests", AgainOutcomes.Skipped)])], HarnessExit.Success, "passed"),
            Result([Passed([new("Shop.CartTests.Adds", "Shop.CartTests", AgainOutcomes.Unreported), new("Shop.CartTests.Waits", "Shop.CartTests", AgainOutcomes.Skipped)])], HarnessExit.Success, "passed"),
            Result([Passed(null)], HarnessExit.Success, "passed"),
            Result([new LegEntry { Leg = "native", Verdict = LegVerdict.SkippedNotSelected, Detail = "ran none of its tests", Affected = off }], HarnessExit.Success, "skipped"),
            Result([Red(adds, [new("Shop.CartTests.Adds", "Shop.CartTests", AgainOutcomes.Red), new("Shop.CartTests.Waits", "Shop.CartTests", AgainOutcomes.Skipped)])], HarnessExit.CommandFailed, "a leg failed"),
            Result([Red(null, null)], HarnessExit.CommandFailed, "a leg failed"),
            Result([Red(waits, [new("Shop.CartTests.Adds", "Shop.CartTests", AgainOutcomes.Passed)])], HarnessExit.CommandFailed, "a leg failed"),
            Result([Red(adds, [new("Shop.CartTests.Waits", "Shop.CartTests", AgainOutcomes.Skipped)])], HarnessExit.CommandFailed, "a leg failed"),
            Result([Red(new([], DssHarness.Core.Testing.LegRed.NoReport), [new("Shop.CartTests.Adds", "Shop.CartTests", AgainOutcomes.Unreported)])], HarnessExit.CommandFailed, "a leg failed"),
            Result([Red(adds, null)], HarnessExit.CommandFailed, "a leg failed"),
            Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Failed, Detail = Unlisting, Affected = unlisted }], HarnessExit.CommandFailed, "a leg failed"),
            Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Failed, Detail = "ran none of its tests", Affected = absent }], HarnessExit.CommandFailed, "a leg failed"),
            Result([Passed(null)], HarnessExit.Success, "passed"),
        ]);
        var legs = new FakeLegs { Answering = _ => answers.Dequeue() };
        var step = repository.Combine("step");
        var at = new FlowLegToolsGround(context, repository.Path, LocalCopy: false, Ground(repository.Path), step, repository.Combine(CommittedHarness.DirectoryName), "'implement'", "reason", RedLogs: false);
        var given = (await Tools(harness, legs, new TestIsolation()).OfAsync(at, Token))!;

        async Task<(bool Measured, bool Passed, string? Reason)> MeasureAsync(string id, params string[] tests)
        {
            var answer = await given.Measure!(new AgentMeasureCall(id, "native", tests, "the cell", Path.Combine(step, "measures", id)), Token);

            return (answer.Measured, answer.Passed, answer.Reason);
        }

        Assert.Equal((true, true, (string?)null), await MeasureAsync("m1", "Shop.CartTests.Adds", "Shop.CartTests"));
        Assert.Equal(
            (false, false, "the leg 'native' passed, but its reports say 'Shop.CartTests.Waits' did not run - each was skipped or disabled, or left for a run that asks for it: nothing of the cell was measured"),
            await MeasureAsync("m2", "Shop.CartTests.Adds", "Shop.CartTests.Waits"));
        Assert.Equal(
            (false, false, "the leg 'native' passed, but its reports say 'Shop.CartTests.Waits' did not run - each was skipped or disabled, or left for a run that asks for it; no report of its run names 'Shop.CartTests.Adds', so whether each ran is not known: nothing of the cell was measured"),
            await MeasureAsync("m3", "Shop.CartTests.Adds", "Shop.CartTests.Waits"));
        Assert.Equal(
            (false, false, "the leg 'native' passed, and its line says nothing of how each test named came out - its run was of a release that does not say it - so whether they ran, and so whether the cell was measured, is not known"),
            await MeasureAsync("m4", "Shop.CartTests.Adds"));
        var offAnswer = await given.Measure!(new AgentMeasureCall("m5", "native", ["Shop.CartTests.Adds", "Shop.CartTests.Waits"], "the cell", Path.Combine(step, "measures", "m5")), Token);

        Assert.Equal(
            (false, false, "ran none of its tests: its listing says its runner runs none of the tests of 'Shop.CartTests.Waits': each is skipped or disabled, or runs only where that is asked for", "the leg 'native' ran none of the tests named, as its detail says, so nothing of the cell was measured: list_tests gives each name as the leg's listing names it, and says each its runner runs none of"),
            (offAnswer.Measured, offAnswer.Passed, offAnswer.Detail, offAnswer.Reason));
        Assert.Equal((true, false, (string?)null), await MeasureAsync("m6", "Shop.CartTests.Adds", "Shop.CartTests.Waits"));
        Assert.Equal((true, false, (string?)null), await MeasureAsync("m6b", "Shop.CartTests.Adds"));

        var passedBeside = await given.Measure!(new AgentMeasureCall("m6c", "native", ["Shop.CartTests.Adds"], "the cell", Path.Combine(step, "measures", "m6c")), Token);

        Assert.Equal(
            (false, false, "failed", "the leg 'native' failed, but its reports name none of the tests named red: its reports say 'Shop.CartTests.Adds' passed; they name 'Shop.CartTests.Waits' red: nothing of the cell was measured"),
            (passedBeside.Measured, passedBeside.Passed, passedBeside.Verdict, passedBeside.Reason));
        Assert.Equal(("a phase failed", (JsonObject?)null), (passedBeside.Red!["detail"]!.GetValue<string>(), passedBeside.Unpassed));
        Assert.Equal(
            (false, false, "the leg 'native' failed, but its reports name none of the tests named red: its reports say 'Shop.CartTests.Waits' did not run - each was skipped or disabled, or left for a run that asks for it; they name 'Shop.CartTests.Adds' red: nothing of the cell was measured"),
            await MeasureAsync("m6d", "Shop.CartTests.Waits"));
        Assert.Equal(
            (false, false, $"the leg 'native' failed, but its reports name none of the tests named red: no report of its run names 'Shop.CartTests.Adds', so whether each ran is not known; {DssHarness.Core.Testing.LegRed.NoReport}: nothing of the cell was measured"),
            await MeasureAsync("m6e", "Shop.CartTests.Adds"));
        Assert.Equal(
            (false, false, "the leg 'native' failed, and its line says nothing of how each test named came out - its run was of a release that does not say it - so whether they ran, and so whether the cell was measured, is not known"),
            await MeasureAsync("m6f", "Shop.CartTests.Adds"));

        var unlistedAnswer = await given.Measure!(new AgentMeasureCall("m7", "native", ["Shop.CartTests.Adds"], "the cell", Path.Combine(step, "measures", "m7")), Token);

        Assert.Equal(
            (false, false, "failed", $"the leg 'native' came to failed and ran none of the tests named, so nothing of the cell was measured: {Unlisting}"),
            (unlistedAnswer.Measured, unlistedAnswer.Passed, unlistedAnswer.Verdict, unlistedAnswer.Reason));
        Assert.Equal((Unlisting, (JsonObject?)null), (unlistedAnswer.Red!["detail"]!.GetValue<string>(), unlistedAnswer.Unpassed));

        var absentAnswer = await given.Measure!(new AgentMeasureCall("m8", "native", ["Shop.Gone"], "the cell", Path.Combine(step, "measures", "m8")), Token);

        Assert.Equal(
            (false, "ran none of its tests: its 2 unit(s) hold no unit and no test named 'Shop.Gone', and a name is taken only as its listing names it", "the leg 'native' ran none of the tests named, as its detail says, so nothing of the cell was measured: list_tests gives each name as the leg's listing names it, and says each its runner runs none of"),
            (absentAnswer.Measured, absentAnswer.Detail, absentAnswer.Reason));
        Assert.Equal(("ran none of its tests", (JsonObject?)null), (absentAnswer.Red!["detail"]!.GetValue<string>(), absentAnswer.Unpassed));
        Assert.Equal((true, true, (string?)null), await MeasureAsync("m9"));
        Assert.Empty(answers);
    }

    /// <summary>
    /// A list_tests call asks the test service for its leg's listing, by the leg's declared name, as a measure call runs it -
    /// the agent's tree or its local copy, the run's priority, the call's hold of the main tree, no filter - and answers each
    /// unit the leg's line carries with the names its tests are listed by. A leg that listed nothing is answered why: a red
    /// leg with its entry as a leg step hands it, any other verdict with what it showed; a leg not declared is refused before
    /// anything runs, and a run that left the leg no line is answered with the run's own words.
    /// </summary>
    [Fact]
    public async Task AListTestsCall_AsksTheLegsListingOnItsOwnBuild_AndAnswersWhyWhereItListsNone()
    {
        var (harness, repository) = await RepositoryAsync(Writing(Config(localCopy: false)));
        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);
        LegListedUnit[] units = [new("Shop.CartTests", ["Shop.CartTests.Adds"]), new("Shop.BoxTests", [])];
        var log = repository.Combine("native.build.log");
        File.WriteAllText(log, "boom\n");
        var answers = new Queue<LegRunResult>(
        [
            Result([new LegEntry { Leg = "native", Verdict = LegVerdict.SkippedNotSelected, Detail = "it was asked for its listing", Listed = units }], HarnessExit.Success, "listed"),
            Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Failed, TailPhase = "build", Detail = "the build failed", LogTail = ["boom"], Logs = [new PhaseLogFile("build", log)] }], HarnessExit.CommandFailed, "a leg failed"),
            Result([new LegEntry { Leg = "native", Verdict = LegVerdict.SkippedNotSelected, Detail = "nothing was selected" }], HarnessExit.Success, "skipped"),
            Result([], HarnessExit.UsageError, "Leg 'native' is asked to list its tests, so nothing was run") with { Stopped = true },
        ]);
        var legs = new FakeLegs { Answering = _ => answers.Dequeue() };
        var step = repository.Combine("step");
        var at = new FlowLegToolsGround(context, repository.Path, LocalCopy: true, Ground(repository.Path), step, repository.Combine(CommittedHarness.DirectoryName), "'implement'", "reason", RedLogs: false) { Priority = 5 };
        var given = (await Tools(harness, legs, new TestIsolation()).OfAsync(at, Token))!;
        string Records(string id) => Path.Combine(step, "listings", id);

        Func<CancellationToken, Task<IDisposable?>> hold = _ => Task.FromResult<IDisposable?>(null);
        var listed = await given.ListTests!(new AgentListTestsCall("l1", "NATIVE", Records("l1")) { HoldTree = hold }, Token);
        var asked = Assert.IsType<TestLegsRequest>(Assert.Single(legs.Asked));

        Assert.Equal((true, "native", true, 5), (asked.ListTests, Assert.Single(asked.LegNames!), asked.LocalCopy, asked.Priority));
        Assert.Empty(asked.Filters);
        Assert.Same(hold, asked.TreeHold);
        Assert.Equal((units, (string?)null, "skipped-not-selected", "it was asked for its listing"), (listed.Units, listed.Reason, listed.Verdict, listed.Detail));
        Assert.Equal(("/runs/r", (JsonObject?)null, (JsonObject?)null), (listed.RunDirectory, listed.Red, listed.Unpassed));

        var red = await given.ListTests!(new AgentListTestsCall("l2", "native", Records("l2")) { LogNamed = path => path == log ? "handed-x" : null }, Token);

        Assert.Equal(((IReadOnlyList<LegListedUnit>?)null, "the leg 'native' came to failed, so nothing listed its tests: the build failed"), (red.Units, red.Reason));
        Assert.Equal(("native", "build", "the build failed", "handed-x"), (red.Red!["leg"]!.GetValue<string>(), red.Red["phase"]!.GetValue<string>(), red.Red["detail"]!.GetValue<string>(), red.Red["log"]!.GetValue<string>()));
        Assert.Null(red.Unpassed);

        var none = await given.ListTests!(new AgentListTestsCall("l3", "native", Records("l3")), Token);

        Assert.Equal(((IReadOnlyList<LegListedUnit>?)null, "the leg 'native' came to skipped-not-selected, and listed none of its tests: nothing was selected"), (none.Units, none.Reason));
        Assert.Equal(("skipped-not-selected", true, (JsonObject?)null), (none.Verdict, none.Unpassed is not null, none.Red));

        var stopped = await given.ListTests!(new AgentListTestsCall("l4", "native", Records("l4")), Token);

        Assert.Equal(((IReadOnlyList<LegListedUnit>?)null, "Leg 'native' is asked to list its tests, so nothing was run", string.Empty), (stopped.Units, stopped.Reason, stopped.Verdict));

        var undeclared = await given.ListTests!(new AgentListTestsCall("l5", "absent", Records("l5")), Token);

        Assert.Equal(((IReadOnlyList<LegListedUnit>?)null, "no leg 'absent' is declared: the run's legs are native"), (undeclared.Units, undeclared.Reason));
        Assert.Equal(4, legs.Asked.Count);
    }

    /// <summary>
    /// A leg's tests are listed once for a tree in a run: a second call on a tree that holds the same - another agent's, by
    /// other tools of the run, or one that asks at the same moment - is answered the first's listing with nothing built, and
    /// says so; a tree with a file changed is listed on its own build, and one changed while its leg ran is kept for no call.
    /// Red where the second builds again, or a changed tree is answered of the unchanged.
    /// </summary>
    [Fact]
    public async Task ATreeTheRunListedAlready_IsAnsweredFromThatListing_AndNothingIsBuilt()
    {
        using var run = new TempDirectory();
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);
        LegListedUnit[] units = [new("Shop.CartTests", ["Shop.CartTests.Adds"])];
        Action? meanwhile = null;
        var legs = new FakeLegs
        {
            Answer = Result([new LegEntry { Leg = "native", Verdict = LegVerdict.SkippedNotSelected, Listed = units }], HarnessExit.Success, "listed"),
            WhileItRuns = _ => meanwhile?.Invoke(),
        };
        var at = new FlowLegToolsGround(context, repository.Path, LocalCopy: false, Ground(repository.Path), run.Combine("step"), run.Combine(CommittedHarness.DirectoryName), "'plan'", "reason", RedLogs: false) { Listings = run.Combine("listed") };
        var tools = Tools(harness, legs, new TestIsolation());
        var one = (await tools.OfAsync(at, Token))!;
        var other = (await tools.OfAsync(at with { StepDirectory = run.Combine("other"), Who = "'audit'" }, Token))!;

        var both = await Task.WhenAll(List(one, "l1"), List(other, "l2"));

        Assert.All(both, listed => Assert.Equal(["Shop.CartTests.Adds"], Assert.Single(listed.Units!).Tests));
        _ = Assert.Single(legs.Asked);
        Assert.Contains("nothing was built: this run listed the leg on a tree that held the same already, what git ignores not compared, in '/runs/r'", both.Select(listed => listed.Detail));

        // A later process of the run reads it from the run's own place.
        var later = (await Tools(harness, legs, new TestIsolation()).OfAsync(at, Token))!;
        Assert.NotNull((await List(later, "l3")).Units);
        _ = Assert.Single(legs.Asked);

        repository.WriteFile("added.txt", "one\n");
        meanwhile = () => repository.WriteFile("added.txt", "two\n");
        _ = await List(one, "l4");
        meanwhile = null;
        Assert.Equal(2, legs.Asked.Count);

        repository.WriteFile("added.txt", "one\n");
        _ = await List(one, "l5");
        Assert.Equal(3, legs.Asked.Count);
        _ = await List(one, "l6");
        Assert.Equal(3, legs.Asked.Count);

        Task<AgentTestListing> List(AgentLegs given, string id) => given.ListTests!(new AgentListTestsCall(id, "native", run.Combine("calls", id)), Token);
    }

    /// <summary>
    /// Every leg tool reads the agent's tree's .harness-config as its HEAD holds it: while the working copy there differs
    /// from HEAD - its configuration changed, an action file added - a measure call is answered unmeasured, and a list_tests,
    /// a build_leg and a run_runner call refused, each naming every file to commit or revert, nothing run; the tool's own state there,
    /// which no commit holds, named never. Committed, each runs - its run reading config.json as the commit the tree's HEAD
    /// named as a leg tool's call began, before its check (CommittedHarness), holds it, so the tree's file written after the
    /// check, a runner taken out, is never what the run reads.
    /// </summary>
    [Fact]
    public async Task EveryLegTool_OverATreeWhoseHarnessConfigDiffersFromHead_RunsNothing_NamingEachFile_AndRunsOnceCommitted()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);
        var legs = new FakeLegs();
        var step = repository.Combine("step");
        var at = new FlowLegToolsGround(context, repository.Path, LocalCopy: false, Ground(repository.Path), step, repository.Combine(CommittedHarness.DirectoryName), "'implement'", "reason", RedLogs: false);
        var given = (await Tools(harness, legs, new TestIsolation()).OfAsync(at, Token))!;
        string Records(string id) => Path.Combine(step, "calls", id);

        File.AppendAllText(repository.Combine(HarnessLayout.DirectoryName, HarnessLayout.ConfigFileName), "\n");
        repository.WriteFile(Path.Combine(HarnessLayout.DirectoryName, "runner", "actions", "planted", "planted.yml"), "name: planted\n");
        repository.WriteFile(Path.Combine(HarnessLayout.DirectoryName, HarnessLayout.MutationRecordDirectoryName, "record.json"), "{}\n");

        var measured = await given.Measure!(new AgentMeasureCall("m1", "native", [], "the cell", Records("m1")), Token);
        var listed = await given.ListTests!(new AgentListTestsCall("l1", "native", Records("l1")), Token);
        var built = await given.Build!(new AgentBuildCall("b1", ["native"], KeepGoing: false, Records("b1")), Token);
        var ran = await given.RunRunner!(new AgentRunnerCall("r1", "probe", [], ActionKit.ByAnAgent(new Dictionary<string, string>()), Records("r1")), Token);
        const string Differs = "reads .harness-config as the tree's HEAD holds it, and the tree's working copy differs from HEAD in "
            + "'.harness-config/config.json', '.harness-config/runner/actions/planted/planted.yml': commit or revert them. Nothing was run.";

        Assert.Equal((false, $"the measure call 'm1' of 'implement' {Differs}"), (measured.Measured, measured.Reason));
        Assert.Equal(((IReadOnlyList<LegListedUnit>?)null, $"the list_tests call 'l1' of 'implement' {Differs}"), (listed.Units, listed.Reason));
        Assert.Equal((false, $"the build_leg call 'b1' of 'implement' {Differs}"), (built.Passed, built.Refusal));
        Assert.Equal((false, $"the run_runner call 'r1' of 'implement' {Differs}"), (ran.Passed, ran.Refusal));
        Assert.Empty(legs.Asked);

        await harness.CommitAllAsync(repository.Path, "harness", Token);

        Assert.True((await given.Measure!(new AgentMeasureCall("m2", "native", [], "the cell", Records("m2")), Token)).Measured);
        _ = await given.ListTests!(new AgentListTestsCall("l2", "native", Records("l2")), Token);
        Assert.True((await given.Build!(new AgentBuildCall("b2", ["native"], KeepGoing: false, Records("b2")), Token)).Passed);
        Assert.True((await given.RunRunner!(new AgentRunnerCall("r2", "probe", [], ActionKit.ByAnAgent(new Dictionary<string, string>()), Records("r2")), Token)).Passed);
        Assert.Equal([typeof(TestLegsRequest), typeof(TestLegsRequest), typeof(BuildLegsRequest), typeof(RunnerLegsRequest)], legs.Asked.Select(request => request.GetType()));
        Assert.True(Assert.IsType<TestLegsRequest>(legs.Asked[1]).ListTests);

        var configFile = repository.Combine(HarnessLayout.DirectoryName, HarnessLayout.ConfigFileName);
        var store = new JsonConfigStore(harness.FileSystem);
        var written = store.Load(configFile);
        written.PredefinedRunners.Remove("probe");
        store.Save(configFile, written);

        foreach (var request in legs.Asked)
        {
            Assert.Contains("probe", Assert.IsAssignableFrom<LegWorkRequest>(request).Committed!.Config.PredefinedRunners.Keys);
        }

        Assert.DoesNotContain("probe", store.Load(configFile).PredefinedRunners.Keys);
    }

    /// <summary>
    /// A run_runner call's run reads the tree's .harness-config as the commit the tree's HEAD named as a leg tool's call
    /// began, before its check (CommittedHarness), holds it, as its copy in the run's own place holds it - and the copy of
    /// the call's own in its records, which its steps start at - never the working tree and never into it: what the tree is
    /// written after the
    /// check - its action, a file beside it, its configuration, as another agent's write of the main tree can be - is never
    /// what runs. Red where the call hands no commit (FlowLegTools.CheckedAsync) or the commit is read from the tree
    /// (CommittedHarness.MaterializeAsync).
    /// </summary>
    [Fact]
    public async Task ARunnerCallsRun_ReadsEachActionAsTheCommitItsCheckJudgedHoldsIt_NeverTheWorkingTree()
    {
        var config = Writing(Config(localCopy: false));
        config.PredefinedRunners["bench"] = new RunnerConfig { Action = "bench/bench.yml" };
        var (harness, repository) = await RepositoryAsync(config);

        WriteBench(repository.Path, "integer");
        var beside = Path.Combine(new HarnessLayout(repository.Path, repository.Path).RunnerActionsDirectory, "bench", "tool.txt");
        File.WriteAllText(beside, "committed\n");
        await harness.CommitAllAsync(repository.Path, "bench", Token);

        var head = await harness.GitClient.ResolveCommitAsync(repository.Path, "HEAD", Token);
        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);
        var legs = new FakeLegs();
        var step = repository.Combine("step");
        var at = new FlowLegToolsGround(context, repository.Path, LocalCopy: false, Ground(repository.Path), step, repository.Combine(CommittedHarness.DirectoryName), "'implement'", "reason", RedLogs: false);
        var given = (await Tools(harness, legs, new TestIsolation()).OfAsync(at, Token))!;

        var ran = await given.RunRunner!(new AgentRunnerCall("r1", "bench", [], ActionKit.ByAnAgent(new Dictionary<string, string>()), Path.Combine(step, "calls", "r1")), Token);
        var asked = Assert.IsType<RunnerLegsRequest>(Assert.Single(legs.Asked));

        // Written after the check: the action, the file beside it, and the configuration.
        WriteBench(repository.Path, "name");
        File.WriteAllText(beside, "written since\n");
        var configFile = repository.Combine(HarnessLayout.DirectoryName, HarnessLayout.ConfigFileName);
        var store = new JsonConfigStore(harness.FileSystem);
        var changed = store.Load(configFile);
        changed.PredefinedRunners.Remove("bench");
        store.Save(configFile, changed);

        var committed = asked.Committed!;
        var read = await new ActionFileParser(harness.FileSystem, harness.Output, harness.Platform).LoadAsync(ActionsAt.Commit(committed), "bench/bench.yml", Token);

        Assert.True(ran.Passed, ran.Refusal);
        Assert.Equal(
            (repository.Path, head, Path.Combine(repository.Combine(CommittedHarness.DirectoryName), await CommittedHarnessTests.AddressAsync(harness, repository.Path, head!, config.Worktrees.Root))),
            (committed.Tree, committed.Commit, committed.Root));
        Assert.Equal(
            "committed\n",
            File.ReadAllText(Path.Combine(step, "calls", "r1", CommittedHarness.DirectoryName, HarnessLayout.DirectoryName, "runner", "actions", "bench", "tool.txt")));
        Assert.Equal((InputKind?)InputKind.Integer, read.Inputs.Single(input => input.Name == "size").Kind);
        Assert.Equal("committed\n", File.ReadAllText(Path.Combine(committed.ActionsDirectory, "bench", "tool.txt")));
        Assert.Contains("bench", committed.Config.PredefinedRunners.Keys);
        Assert.Contains("bench", store.Load(Path.Combine(committed.Root, HarnessLayout.DirectoryName, HarnessLayout.ConfigFileName)).PredefinedRunners.Keys);
        Assert.Equal("written since\n", File.ReadAllText(beside));
    }

    /// <summary>
    /// run_runner's schema types each runner's inputs as the commit the tree the agent works in names at its HEAD declares
    /// them - as its copy in the run's own place holds it, as a call's run reads it - never the main checkout's, and never a
    /// file of the tree no commit holds: a runner that commit declares no longer is refused in the words its run would be.
    /// Red where the offer reads the tree's actions or the main checkout's runners (FlowLegTools.GivableInputsAsync). Each
    /// that declares a kind, the action's and then each step's own, of the steps a call's run runs - a manual
    /// step's left out. A runner of phases has none. One whose action the tree does not hold, or holds as the parser refuses
    /// it, has none either, and is refused with the parser's own words, naming the commit's file - never its
    /// copy - that runner alone: the step's other leg tools and runners are offered as ever. Red where a refusal names the
    /// copy (CommittedHarness.Named).
    /// </summary>
    [Fact]
    public async Task ARunnersInputs_AreReadFromTheAgentsTree_EachKindedOneOfTheStepsACallRuns()
    {
        HarnessConfig Declaring(params string[] late)
        {
            var declaring = Writing(Config(localCopy: false));
            declaring.PredefinedRunners["bench"] = new RunnerConfig { Action = "bench/bench.yml" };
            declaring.PredefinedRunners["absent"] = new RunnerConfig { Action = "absent/absent.yml" };
            declaring.PredefinedRunners["broken"] = new RunnerConfig { Action = "broken/broken.yml" };

            foreach (var name in late)
            {
                declaring.PredefinedRunners[name] = new RunnerConfig { Action = "bench/bench.yml" };
            }

            return declaring;
        }

        var (harness, repository) = await RepositoryAsync(Declaring("late"));
        var (_, agent) = await RepositoryAsync(Declaring());
        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);
        var tree = agent.Path;
        var treeActions = new HarnessLayout(tree, tree).RunnerActionsDirectory;

        WriteBench(repository.Path, "name");
        WriteBench(tree, "integer");
        Directory.CreateDirectory(Path.Combine(treeActions, "broken"));
        const string Broken = "name: broken\nsteps:\n  - name: run\n    run:\n      - [tools/x]\nunknown: 1\n";

        File.WriteAllText(Path.Combine(treeActions, "broken", "broken.yml"), Broken);
        await harness.CommitAllAsync(tree, "agent", Token);

        // Written since the commit, and so never offered.
        Directory.CreateDirectory(Path.Combine(treeActions, "absent"));
        File.WriteAllText(Path.Combine(treeActions, "absent", "absent.yml"), "name: absent\ninputs:\n  size:\n    kind: integer\nsteps:\n  - name: run\n    run:\n      - [tools/x]\n");

        var head = await harness.GitClient.ResolveCommitAsync(tree, "HEAD", Token);
        var step = repository.Combine("step");
        var at = new FlowLegToolsGround(context, tree, LocalCopy: false, Ground(tree), step, repository.Combine(CommittedHarness.DirectoryName), "'implement'", "reason", RedLogs: false);
        var given = (await Tools(harness, new FakeLegs(), new TestIsolation()).OfAsync(at, Token))!;
        var parser = new ActionFileParser(harness.FileSystem, harness.Output, harness.Platform);

        Assert.Equal(["bench"], given.RunnerInputs.Keys);
        Assert.Equal([("size", InputKind.Integer), ("mode", InputKind.Choice)], given.RunnerInputs["bench"].Select(input => (input.Name, input.Kind!.Value)));
        Assert.Equal(
            [
                ("absent", $"'{head}:.harness-config/runner/actions/absent/absent.yml' does not exist."),
                ("broken", Assert.Throws<HarnessException>(() => parser.Parse($"{head}:.harness-config/runner/actions/broken/broken.yml", Broken)).Message),
                ("late", Assert.Throws<HarnessException>(() => RunnerSelection.Resolve(Declaring(), "late")).Message),
            ],
            given.RunnersRefused.OrderBy(each => each.Key, StringComparer.Ordinal).Select(each => (each.Key, each.Value)));
        Assert.Equal((true, true, true), (given.Measure is not null, given.Build is not null, given.RunRunner is not null));
    }

    /// <summary>
    /// Where the commit the agent's tree's HEAD names cannot be written out into the run's own place to read its runners
    /// from, no runner's inputs are offered: every runner with an action is refused, saying so in the one wording of a
    /// commit that could not be written out, as the offer's - the step's other leg tools offered as ever - and what was
    /// written of its copy is removed. Red where a failure to write it out ends the step (FlowLegTools.GivableInputsAsync),
    /// is worded apart from a call's (CommittedHarness.WrittenOutAsync), or leaves the copy's part
    /// (CommittedHarness.WriteOnceAsync).
    /// </summary>
    [Fact]
    public async Task WhereTheCommitCannotBeWrittenOut_EveryRunnerWithAnAction_IsRefusedSayingSo()
    {
        var config = Writing(Config(localCopy: false));
        config.PredefinedRunners["bench"] = new RunnerConfig { Action = "bench/bench.yml" };
        var (harness, repository) = await RepositoryAsync(config);

        WriteBench(repository.Path, "integer");
        await harness.CommitAllAsync(repository.Path, "bench", Token);

        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);
        var step = repository.Combine("step");
        var copies = repository.Combine(CommittedHarness.DirectoryName);
        var at = new FlowLegToolsGround(context, repository.Path, LocalCopy: false, Ground(repository.Path), step, copies, "'implement'", "reason", RedLogs: false);
        var given = (await Tools(harness, new FakeLegs(), new TestIsolation(), new UnwritableCopies(harness.FileSystem, copies)).OfAsync(at, Token))!;
        var (name, why) = Assert.Single(given.RunnersRefused);
        var head = (await harness.GitClient.ResolveCommitAsync(repository.Path, "HEAD", Token))!;

        Assert.Empty(given.RunnerInputs);
        Assert.Equal("bench", name);
        Assert.Equal(
            $"the run_runner offer of 'implement' reads .harness-config as the commit {head} the tree's HEAD named as the leg tools were given holds it, "
                + "which could not be written out for it: The disk is full. Nothing was run.",
            why);
        Assert.Empty(Directory.GetFileSystemEntries(copies));
        Assert.Equal((true, true, true), (given.Measure is not null, given.Build is not null, given.RunRunner is not null));
    }

    /// <summary>
    /// Where the copy of the commit the offer writes out comes second - another of the same commit moved in first - and its
    /// part cannot be removed, the runners are offered from the copy that came first, and the part left is said as the
    /// command's warning: where it is, what it was a part of, why it stays, and that it is never read. Red where what a
    /// write-out of the leg tools left is said nowhere (FlowLegTools.Left).
    /// </summary>
    [Fact]
    public async Task WhereTheOffersCopyComesSecond_AndItsPartCannotBeRemoved_TheRunnersAreOffered_ThePartLeftSaid()
    {
        var config = Writing(Config(localCopy: false));
        config.PredefinedRunners["bench"] = new RunnerConfig { Action = "bench/bench.yml" };
        var (harness, repository) = await RepositoryAsync(config);

        WriteBench(repository.Path, "integer");
        await harness.CommitAllAsync(repository.Path, "bench", Token);

        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);
        var step = repository.Combine("step");
        var copies = repository.Combine(CommittedHarness.DirectoryName);
        var head = (await HarnessConfigAtHead.HeadAsync(harness.GitClient, repository.Path, HeadTaken.AsTheToolsWereGiven, Token))!;
        var files = new SecondPartHeld(harness.FileSystem, copies, async () => await CommittedHarness.MaterializeAsync(
            harness.GitClient, harness.FileSystem, harness.FilePermissions, head, context.Config.Worktrees.Root, copies, CommittedHarness.Build, _ => { }, Token));
        var at = new FlowLegToolsGround(context, repository.Path, LocalCopy: false, Ground(repository.Path), step, copies, "'implement'", "reason", RedLogs: false);
        var given = (await Tools(harness, new FakeLegs(), new TestIsolation(), files).OfAsync(at, Token))!;
        var root = Assert.Single(Directory.GetDirectories(copies), each => !each.Contains(CommittedHarness.PartMark, StringComparison.Ordinal));

        Assert.Empty(given.RunnersRefused);
        Assert.Equal(["bench"], given.RunnerInputs.Keys);
        Assert.Equal(
            [$"reason: WARN - '{files.Part}', the temporary copy made for '{root}', could not be removed: it is held; it is never read, and goes with its place"],
            harness.StandardError.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).Where(line => line.Contains(CommittedHarness.PartMark, StringComparison.Ordinal)));
    }

    /// <summary>
    /// Where a call's copy of the commit its run reads comes second - another of the same commit moved in first - and its
    /// part cannot be removed, the call runs over the copy that came first, and the part left is said as the command's
    /// warning: where it is, what it was a part of, why it stays, and that it is never read. No runner is configured, so the
    /// offer writes no copy and the call's own write-out is the one that meets the held part. Red where what a call's
    /// write-out of the commit left is said nowhere (FlowLegTools.CheckedAsync).
    /// </summary>
    [Fact]
    public async Task WhereACallsCopyComesSecond_AndItsPartCannotBeRemoved_TheCallRuns_ThePartLeftSaid()
    {
        var config = Config(localCopy: false);
        config.PredefinedRunners.Clear();
        var (harness, repository) = await RepositoryAsync(config);

        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);
        var step = repository.Combine("step");
        var copies = repository.Combine(CommittedHarness.DirectoryName);
        var head = (await HarnessConfigAtHead.HeadAsync(harness.GitClient, repository.Path, HeadTaken.AsTheCallBegan, Token))!;
        var files = new SecondPartHeld(harness.FileSystem, copies, async () => await CommittedHarness.MaterializeAsync(
            harness.GitClient, harness.FileSystem, harness.FilePermissions, head, context.Config.Worktrees.Root, copies, CommittedHarness.Build, _ => { }, Token));
        var legs = new FakeLegs();
        var at = new FlowLegToolsGround(context, repository.Path, LocalCopy: false, Ground(repository.Path), step, copies, "'implement'", "reason", RedLogs: false);
        var given = (await Tools(harness, legs, new TestIsolation(), files).OfAsync(at, Token))!;

        Assert.False(Directory.Exists(copies));

        var built = await given.Build!(new AgentBuildCall("call-1", ["native"], KeepGoing: false, Path.Combine(step, "builds", "call-1")), Token);
        var root = Assert.Single(Directory.GetDirectories(copies), each => !each.Contains(CommittedHarness.PartMark, StringComparison.Ordinal));

        Assert.Equal((true, null), (built.Passed, built.Refusal));
        Assert.NotNull(Assert.IsType<BuildLegsRequest>(Assert.Single(legs.Asked)).Committed);
        Assert.Equal(
            [$"reason: WARN - '{files.Part}', the temporary copy made for '{root}', could not be removed: it is held; it is never read, and goes with its place"],
            harness.StandardError.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).Where(line => line.Contains(CommittedHarness.PartMark, StringComparison.Ordinal)));
    }

    /// <summary>
    /// A commit whose config.json the one reader refuses - its fix in the working tree not yet committed, say - is a refusal,
    /// never a defect: at the offer every runner with an action is refused with it, the step's other leg tools offered as
    /// ever; and a call over that commit runs nothing, refused with it - each naming the commit's file, the commit as it was
    /// taken, and that only the configuration it holds is run by. Red where the reader's refusal escapes as a
    /// ConfigException (HarnessConfigAtHead.ConfigOf).
    /// </summary>
    [Fact]
    public async Task ACommitWhoseConfigurationTheReaderRefuses_IsARefusal_AtTheOfferAndOfACall()
    {
        var config = Writing(Config(localCopy: false));
        config.PredefinedRunners["bench"] = new RunnerConfig { Action = "bench/bench.yml" };
        var (harness, repository) = await RepositoryAsync(config);

        WriteBench(repository.Path, "integer");
        await harness.CommitAllAsync(repository.Path, "bench", Token);

        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);

        // Committed as no reader reads it - its legs a number - the working copy the same, so a call's check passes.
        const string Refusing = """{"legs": 5}""";
        File.WriteAllText(repository.Combine(HarnessLayout.DirectoryName, HarnessLayout.ConfigFileName), Refusing);
        await harness.CommitAllAsync(repository.Path, "refused", Token);

        var head = (await harness.GitClient.ResolveCommitAsync(repository.Path, "HEAD", Token))!;
        var read = ReportText.Sentence(Assert.Throws<ConfigException>(() => JsonConfigStore.Parse(Refusing, $"{head}:.harness-config/config.json")).Message);
        var step = repository.Combine("step");
        var legs = new FakeLegs();
        var at = new FlowLegToolsGround(context, repository.Path, LocalCopy: false, Ground(repository.Path), step, repository.Combine(CommittedHarness.DirectoryName), "'implement'", "reason", RedLogs: false);
        var given = (await Tools(harness, legs, new TestIsolation()).OfAsync(at, Token))!;
        var ran = await given.RunRunner!(new AgentRunnerCall("r1", "bench", [], ActionKit.ByAnAgent(new Dictionary<string, string>()), Path.Combine(step, "calls", "r1")), Token);
        var measured = await given.Measure!(new AgentMeasureCall("m1", "native", [], "the cell", Path.Combine(step, "calls", "m1")), Token);
        string Refused(string taken) => $"{read} That is the configuration of the commit {head} the tree's HEAD named {taken}, and only the configuration that commit holds is run by: commit the fix.";

        Assert.Equal([("bench", Refused("as the leg tools were given"))], given.RunnersRefused.Select(each => (each.Key, each.Value)));
        Assert.Empty(given.RunnerInputs);
        Assert.Equal((true, true, true), (given.Measure is not null, given.Build is not null, given.RunRunner is not null));
        Assert.Equal((false, Refused("as the call began, before its check")), (ran.Passed, ran.Refusal));
        Assert.Equal((false, Refused("as the call began, before its check")), (measured.Measured, measured.Reason));
        Assert.Empty(legs.Asked);
    }

    /// <summary>
    /// A runner's inputs are offered only where its action's lines, judged on their words as a run of it here fills them
    /// as the offer is made, run no value as code: this machine's .env making a line's program word python, or the
    /// runner's env handing its program code, leaves the runner's inputs out; a step another system runs is filled by
    /// that machine's .env, never this one's, and offered; the .env making the word a plain program, offered; and where
    /// this machine's runner values cannot be read - a line of its .env that defines nothing - no runner's inputs, and
    /// every runner with an action refused with the one reason the values could not be read. Red where the offer reads
    /// each file alone (ActionFileParser.Load given ActionLineValues, from FlowLegTools.GivableInputsAsync), and where
    /// unreadable values refuse no runner (GivableInputsAsync's refusal of each).
    /// </summary>
    [Fact]
    public async Task ARunnersInputs_AreOfferedOnlyWhereItsLinesAsThisMachineFillsThem_RunNoValueAsCode()
    {
        var config = Config(localCopy: false);
        config.PredefinedRunners["py"] = new RunnerConfig { Action = "py/py.yml" };
        config.PredefinedRunners["elsewhere"] = new RunnerConfig { Action = "elsewhere/elsewhere.yml" };
        config.PredefinedRunners["plain"] = new RunnerConfig { Action = "plain/plain.yml" };
        config.PredefinedRunners["handed"] = new RunnerConfig
        {
            Action = "plain/plain.yml",
            Env = new EnvironmentVariables { ["GIT_SSH_COMMAND"] = "ssh -i key" },
        };
        var (harness, repository) = await RepositoryAsync(config);
        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);
        var other = harness.Platform.PlatformKey == "windows" ? "linux" : "windows";

        WriteScripted(repository.Path, "py", "'{PY}'", runOn: null);
        WriteScripted(repository.Path, "elsewhere", "'{PY}'", runOn: other);
        WriteScripted(repository.Path, "plain", "tools/bench", runOn: null);
        await harness.CommitAllAsync(repository.Path, "scripted", Token);

        var env = new HarnessLayout(repository.Path, repository.Path).RunnerEnvDirectory;
        var at = new FlowLegToolsGround(context, repository.Path, LocalCopy: false, Ground(repository.Path), repository.Combine("step"), repository.Combine(CommittedHarness.DirectoryName), "'implement'", "reason", RedLogs: false);

        async Task<IReadOnlyList<string>> OfferedAsync() => [.. (await Tools(harness, new FakeLegs(), new TestIsolation()).OfAsync(at, Token))!.RunnerInputs.Keys.Order(StringComparer.Ordinal)];

        Directory.CreateDirectory(env);
        File.WriteAllText(Path.Combine(env, "a.env"), "PY=python\n");
        var python = await OfferedAsync();

        File.WriteAllText(Path.Combine(env, "a.env"), "PY=tools/bench\n");
        var plain = await OfferedAsync();

        File.WriteAllText(Path.Combine(env, "a.env"), "PY\n");
        var unreadable = (await Tools(harness, new FakeLegs(), new TestIsolation()).OfAsync(at, Token))!;

        Assert.Equal(["elsewhere", "plain"], python);
        Assert.Equal(["elsewhere", "plain", "py"], plain);
        Assert.Empty(unreadable.RunnerInputs);
        Assert.Equal(["elsewhere", "handed", "plain", "py"], unreadable.RunnersRefused.Keys.Order(StringComparer.Ordinal));
        Assert.Single(unreadable.RunnersRefused.Values.Distinct(StringComparer.Ordinal), why => why.Length > 0);
    }

    /// <summary>
    /// Writes an action named <paramref name="name"/> into the tree at <paramref name="root"/>: one step - run on
    /// <paramref name="runOn"/> alone where given - running <paramref name="program"/> with its path input script.
    /// </summary>
    private static void WriteScripted(string root, string name, string program, string? runOn)
    {
        var file = Path.Combine(new HarnessLayout(root, root).RunnerActionsDirectory, name, $"{name}.yml");

        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, $$"""
            name: {{name}}
            inputs:
              script:
                kind: path
            steps:
              - name: run
            {{(runOn is null ? string.Empty : $"    runOn: [{runOn}]\n")}}    run:
                  - [{{program}}, '{script}']
            """.ReplaceLineEndings("\n"));
    }

    /// <summary>Writes bench's action into the tree at <paramref name="root"/>, its input size of <paramref name="kind"/>.</summary>
    private static void WriteBench(string root, string kind)
    {
        var file = Path.Combine(new HarnessLayout(root, root).RunnerActionsDirectory, "bench", "bench.yml");

        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, $$"""
            name: bench
            inputs:
              size:
                kind: {{kind}}
              note:
                description: free text
            steps:
              - name: run
                run:
                  - [tools/bench, '{size}', '{note}']
              - name: deep
                manual: true
                successPattern: '^done'
                inputs:
                  depth:
                    kind: integer
                run:
                  - [tools/bench, '{depth}']
              - name: own
                inputs:
                  mode:
                    kind: choice
                    values: [quick, full]
                run:
                  - [tools/bench, '--mode={mode}']
            """.ReplaceLineEndings("\n"));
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

    /// <summary>The leg tools over <paramref name="legs"/>, held inside <paramref name="isolation"/>, writing by <paramref name="files"/> - the harness's own where none is given.</summary>
    private static FlowLegTools Tools(HarnessFactory harness, FakeLegs legs, TestIsolation isolation, IFileSystem? files = null)
        => new(files ?? harness.FileSystem, harness.Output, harness.ChildSessions, isolation, legs, legs, legs, new ActionFileParser(harness.FileSystem, harness.Output, harness.Platform), new ActionValuesReader(harness.FileSystem, harness.Output), harness.GitClient, harness.FilePermissions);

    /// <summary>
    /// The harness's own file system, but that <paramref name="during"/> runs whole as the first file under
    /// <paramref name="copies"/> is about to be written - another write-out of the same commit, its move first - and that a
    /// part of a copy there cannot be removed, as a holder keeps one (<see cref="Part"/>).
    /// </summary>
    private sealed class SecondPartHeld(IFileSystem inner, string copies, Func<Task> during) : PassThroughFileSystem(inner)
    {
        private bool _ran;

        /// <summary>The part whose removal was refused, once one was.</summary>
        public string? Part { get; private set; }

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (!_ran && path.StartsWith(copies, StringComparison.Ordinal))
            {
                _ran = true;
                Task.Run(during).GetAwaiter().GetResult();
            }

            base.WriteAtomic(path, write, cancellationToken);
        }

        public override void DeleteDirectory(string path)
        {
            if (path.StartsWith(copies, StringComparison.Ordinal) && path.Contains(CommittedHarness.PartMark, StringComparison.Ordinal))
            {
                Part = path;

                throw new IOException("it is held");
            }

            base.DeleteDirectory(path);
        }
    }

    /// <summary>The harness's own file system, but that no file is written under <paramref name="copies"/>: the disk is full there.</summary>
    private sealed class UnwritableCopies(IFileSystem inner, string copies) : PassThroughFileSystem(inner)
    {
        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (path.StartsWith(copies, StringComparison.Ordinal))
            {
                throw new IOException("The disk is full.");
            }

            base.WriteAtomic(path, write, cancellationToken);
        }
    }
}
