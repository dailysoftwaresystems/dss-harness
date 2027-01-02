using System.Diagnostics;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Application.Legs;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Legs;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Runners;
using DssHarness.Core.Runs;
using DssHarness.Core.Waiting;
using DssHarness.Core.Worktrees;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// The tests an advisor runs (<see cref="AdvisorTests"/>): in a tree it asks for, of the code it reads, waiting for the disk where that has no
/// room, its tree gone as its asking ends, and what it ran said by the harness's own records.
/// </summary>
public sealed class AdvisorTestsTests
{
    private const string Recommends = """{"answer":"more","why":"I ran everything and all of it is green"}""";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// Tests are refused until the tree is asked for; it is a worktree of the commit the advisor reads, holding nothing uncommitted; the answer names the commit; and the
    /// advice's tests are the records', whatever the model says of them. The tree is gone after, and the main checkout as it was.
    /// </summary>
    [Fact]
    public async Task AnAdvisorTestsTheCommitItReads_InATreeItAsksFor_AndTheAdviceSaysWhatTheRecordsDo()
    {
        using var temp = new TempDirectory();
        await using var kit = await Kit.OfAsync(temp);
        OrchestrationKit.Write(kit.Main, "read.txt", "not yet\n");
        var status = (await kit.Git(["status", "--porcelain"])).StandardOutput;
        kit.Legs.Verdict = LegVerdict.Failed;
        var seen = new List<(string? Early, AgentTestTreeAnswer Tree, AgentMeasureAnswer Measured, string Read)>();
        kit.Agents.Works = async (step, token) =>
        {
            var early = (await kit.MeasuredAsync(step, "c0", token)).Reason;
            var tree = await step.Legs!.TestTree!(token);
            var measured = await kit.MeasuredAsync(step, "c1", token);
            seen.Add((early, tree, measured, File.ReadAllText(Path.Combine(kit.Place, "read.txt")).Trim()));
            return new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: Recommends);
        };

        var advice = await kit.AdviseAsync(Token);

        var (refused, given, answered, held) = Assert.Single(seen);
        var code = $"commit {ReportText.Commit(kit.Head)}";
        Assert.Equal("there is no tree to test in yet: ask for it with request_test_tree first", refused);
        Assert.Equal(new AgentTestTreeAnswer(Ready: true, code, Why: null, WaitedSeconds: 0), given);
        Assert.Equal((code, "failed", "committed"), (answered.Code, answered.Result, held));
        var asked = Assert.Single(kit.Legs.Asked);
        Assert.False(asked.LocalCopy);
        Assert.Equal(kit.Place, asked.Directory);

        // The call refused before the tree was asked for is recorded too, and ran nothing.
        var ran = Assert.Single(advice.Tests!);
        Assert.Equal(("windows", "failed", code), (ran.Leg, ran.Result, ran.Code));
        Assert.Equal(["Suite.One"], ran.Tests);
        Assert.False(Directory.Exists(kit.Place));
        Assert.Equal(status, (await kit.Git(["status", "--porcelain"])).StandardOutput);
        Assert.DoesNotContain("advisor-tests", (await kit.Git(["for-each-ref", "refs/harness"])).StandardOutput, StringComparison.Ordinal);

        var prompt = Assert.Single(kit.Agents.Asked).Prompt;
        Assert.Contains($"\n\n## What you may test\n\nLook first at what the run's records and its legs' logs already show. Only where they do not answer, ask for a tree with request_test_tree, ", prompt, StringComparison.Ordinal);
        Assert.Contains($" They test {code}. The run says itself which tests you ran and what each came to.\n\n", prompt, StringComparison.Ordinal);
    }

    /// <summary>Of the tools that run or write, an advisor is given the two that test and the one that asks for their tree, and an agent that only reads none of them.</summary>
    [Fact]
    public async Task AnAdvisorIsGivenNoOtherToolThatRunsOrWrites()
    {
        using var temp = new TempDirectory();
        await using var kit = await Kit.OfAsync(temp);
        _ = await kit.AdviseAsync(Token);
        var legs = Assert.Single(kit.Agents.Asked).Legs!;
        Assert.Equal((null, null, null), (legs.Build, legs.RunRunner, legs.Programs));

        // As the definition init writes gives an advisor: reading alone.
        var ground = kit.Agents.Asked[0].Ground! with { Capabilities = [AgentCapability.Read] };
        var everything = new AgentToolOffer { TestTree = true, Measure = true, ListTests = true, BuildLeg = true, Runners = ["r"], Programs = true, KeptIssues = true, Notes = true };

        string[] Given(DssHarness.Core.Agents.Policy.AgentPolicyGround on)
            => [.. AgentTools.Offered(on, everything).Where(tool => tool.Barrier || tool.Needs is not AgentCapability.Read).Select(tool => tool.Name)];

        // wait_call among them, which runs nothing: it gives the answer of one of the two that goes on past its own.
        Assert.Equal([AgentTools.RequestTestTree, AgentMeasureSupport.ToolName, AgentLegCalls.ListTestsToolName, AgentTools.WaitCall], Given(ground));
        Assert.Equal([AgentTools.RequestTestTree], Given(ground with { TestsAside = false }));
    }

    /// <summary>An advice whose advisor ran nothing says so, in the words a person reads the recommendation in.</summary>
    [Fact]
    public async Task AnAdviceWhoseAdvisorRanNothing_SaysItRanNoTests()
    {
        using var temp = new TempDirectory();
        await using var kit = await Kit.OfAsync(temp);

        var advice = await kit.AdviseAsync(Token);

        Assert.Empty(advice.Tests!);
        Assert.Equal("recommended: 'more', w; it ran no tests", new FlowRecommendation("given", "more", Why: "w") { Tests = advice.Tests }.Said());
        Assert.Equal(
            "recommended: 'more', w; it ran Suite.One on leg 'linux', failed, of commit abc; every test on leg 'mac', unmeasured, of commit abc (no such leg); it read no file of the repository: no room",
            new FlowRecommendation("given", "more", Why: "w")
            {
                Tests = [new("linux", ["Suite.One"], "failed", "commit abc", null, "r"), new("mac", [], "unmeasured", "commit abc", "no such leg.", "r")],
                Reading = "it read no file of the repository: no room.",
            }.Said());
        Assert.Equal("recommended: 'more', w", new FlowRecommendation("given", "more", Why: "w").Said());
    }

    /// <summary>
    /// Where the disk has no room for the tree, the ask waits and looks again: why is told to the question, no other run named, and to the person with who holds it; the time is held
    /// from the advisor's; and the tree is made once there is room. Red where the ask fails, or the wait is counted.
    /// </summary>
    [Fact]
    public async Task WhereTheDiskHasNoRoom_TheAskWaits_SayingWhy_OutsideTheAdvisorsTime()
    {
        using var temp = new TempDirectory();
        await using var kit = await Kit.OfAsync(temp);
        var rooms = kit.RoomsOf(out var disk, out var bytes);
        disk.FreeBytes = bytes + (bytes / 2);
        var context = await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token);
        var anothers = await rooms.ForACopyAsync(context, "anothers-run", "run-orchestrator", temp.Combine("anothers-tree"), kit.Head, "a worktree", _ => { }, Token);
        var said = new List<string?>();
        HeldTime? held = null;
        AgentTestTreeAnswer? tree = null;
        var heldThen = false;
        kit.Agents.Works = async (step, token) =>
        {
            held = step.Limits.Held;
            tree = await step.Legs!.TestTree!(token);
            return new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: Recommends);
        };

        // The advisor's copy to read stands already, so its room is not asked for.
        await kit.Harness.WorktreeService.CreateCopyAsync(kit.Main, kit.Layout.AdvisorCopy(1), kit.Head, Token);

        _ = await kit.AdviseAsync(Token, rooms, why =>
        {
            said.Add(why);

            if (why is not null)
            {
                heldThen = held!.Now;
                anothers.Claim.Dispose();
            }
        });

        Assert.Equal(new AgentTestTreeAnswer(Ready: true, $"commit {ReportText.Commit(kit.Head)}", Why: null, RoomFloorWatch.Every.TotalSeconds), tree);
        Assert.Equal(2, said.Count);
        Assert.StartsWith("the advisor waits to run tests, for room on the disk: the copy the advisor tests in needs ", said[0], StringComparison.Ordinal);
        Assert.DoesNotContain("anothers", said[0], StringComparison.Ordinal);
        Assert.Null(said[1]);
        Assert.Contains("anothers-run", kit.Harness.StandardError.ToString(), StringComparison.Ordinal);
        Assert.True(heldThen);
        Assert.False(held!.Now);
        Assert.Equal(RoomFloorWatch.Every, held.SoFar);
    }

    /// <summary>An answer of the person's ends an advisor that waits for room, and one whose tests run, once its leg has ended: no tree of it is left, and the next has its place.</summary>
    /// <param name="testing">Whether its tests run as it is ended.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAskingThatIsEnded_LeavesNoTree(bool testing)
    {
        using var temp = new TempDirectory();
        await using var kit = await Kit.OfAsync(temp);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var rooms = kit.RoomsOf(out var disk, out var bytes);
        await kit.Harness.WorktreeService.CreateCopyAsync(kit.Main, kit.Layout.AdvisorCopy(1), kit.Head, Token);
        disk.FreeBytes = testing ? bytes : 0;
        var stood = false;
        kit.Legs.WhileItRuns = () =>
        {
            stood = Directory.Exists(kit.Place);
            stop.Cancel();
        };
        kit.Agents.Works = async (step, token) =>
        {
            _ = await step.Legs!.TestTree!(token);
            _ = await step.Legs.Measure!(Measure(step, "c1"), token);
            throw new UnreachableException("the asking was ended before");
        };

        var advice = await kit.AdviseAsync(stop.Token, rooms, why =>
        {
            if (why is not null)
            {
                stop.Cancel();
            }
        });

        Assert.Equal((null, FlowAdvice.AskingEnded), (advice.Answer, advice.NotObtained));
        Assert.Equal(testing, stood);
        Assert.False(Directory.Exists(kit.Place));
        Assert.Equal(kit.Place, AdvisorTests.Place(kit.Layout));
    }

    /// <summary>
    /// A recommendation that is ready waits for no leg that works in the main tree: its tree is left, said, and the next asking takes it over and away. Red where its end
    /// waits for the main tree's lock.
    /// </summary>
    [Fact]
    public async Task AFinishedAdvice_WaitsForNoLegInTheMainTree()
    {
        using var temp = new TempDirectory();
        await using var kit = await Kit.OfAsync(temp);
        MachineWideHold? leg = null;
        kit.Agents.Works = async (step, token) =>
        {
            Assert.True((await step.Legs!.TestTree!(token)).Ready);
            leg = await MainTreeWriteLock.TakeAsync(kit.Main, token);
            return new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: Recommends);
        };

        var advice = await kit.AdviseAsync(Token).WaitAsync(TestBound.Hang, Token);

        Assert.Equal("more", advice.Answer);
        Assert.True(Directory.Exists(kit.Place));
        Assert.Contains("is left: the main tree's lock is held; the run's deletion takes it away", kit.Harness.StandardError.ToString(), StringComparison.Ordinal);

        leg!.Dispose();
        kit.Agents.Works = async (step, token) =>
        {
            Assert.True((await step.Legs!.TestTree!(token)).Ready);
            return new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: Recommends);
        };
        _ = await kit.AdviseAsync(Token, question: "q2");
        Assert.False(Directory.Exists(kit.Place));
    }

    /// <summary>
    /// A commit step's question is about what is in no commit yet: its advisor tests the main checkout as it stands, in the legs' own local copy of it, and is told so. No
    /// worktree is made.
    /// </summary>
    [Fact]
    public async Task ACommitStepsAdvisor_TestsTheMainCheckoutAsItStands_InTheLegsOwnCopy()
    {
        using var temp = new TempDirectory();
        await using var kit = await Kit.OfAsync(temp);
        AgentTestTreeAnswer? tree = null;
        AgentMeasureAnswer? measured = null;
        kit.Agents.Works = async (step, token) =>
        {
            tree = await step.Legs!.TestTree!(token);
            measured = await kit.MeasuredAsync(step, "c1", token);
            return new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: Recommends);
        };

        var advice = await kit.AdviseAsync(Token, commitStep: true);

        var code = $"'{kit.Main}' as it stands, with its changes in no commit";
        Assert.Equal((true, code, code), (tree!.Ready, tree.Code, measured!.Code));
        var asked = Assert.Single(kit.Legs.Asked);
        Assert.True(asked.LocalCopy);
        Assert.Equal(kit.Main, asked.Directory);
        Assert.Equal(code, Assert.Single(advice.Tests!).Code);
        Assert.Null(advice.Reading);
        Assert.False(Directory.Exists(kit.Place));

        // A fold that went through meanwhile changed a file it may have read: the advice says so.
        kit.Agents.Works = (_, _) =>
        {
            OrchestrationKit.Write(kit.Main, "read.txt", "folded\n");
            return Task.FromResult(new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: Recommends));
        };
        var changed = await kit.AdviseAsync(Token, commitStep: true, question: "q2");
        Assert.StartsWith("the main checkout changed while it advised, ", changed.Reading, StringComparison.Ordinal);
        JsonStateFile.Write(kit.Harness.FileSystem, Path.Combine(changed.Directory!, AgentRunner.ResultFileName), new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: Recommends), Token);
        Assert.Equal(changed.Reading, (await kit.AdviseAsync(Token, commitStep: true, question: "q2")).Reading);

        // Its session ended between the answer and the look at the checkout: the advice read back says it all the same.
        kit.Agents.Works = (step, _) =>
        {
            OrchestrationKit.Write(kit.Main, "read.txt", "folded again\n");
            JsonStateFile.Write(kit.Harness.FileSystem, Path.Combine(step.RecordDirectory!, AgentRunner.ResultFileName), new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: Recommends), Token);
            throw new OperationCanceledException("the session ended");
        };
        Assert.Null((await kit.AdviseAsync(Token, commitStep: true, question: "q3")).Answer);
        kit.Agents.Works = null;
        Assert.Equal(changed.Reading, (await kit.AdviseAsync(Token, commitStep: true, question: "q3")).Reading);

        // One whose checkout was looked at and had not changed says nothing of what changes later.
        var same = await kit.AdviseAsync(Token, commitStep: true, question: "q4");
        Assert.Null(same.Reading);
        JsonStateFile.Write(kit.Harness.FileSystem, Path.Combine(same.Directory!, AgentRunner.ResultFileName), new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: Recommends), Token);
        OrchestrationKit.Write(kit.Main, "read.txt", "folded later\n");
        Assert.Null((await kit.AdviseAsync(Token, commitStep: true, question: "q4")).Reading);
    }

    private static AgentMeasureCall Measure(AgentStepRequest step, string id)
        => new(id, "windows", ["Suite.One"], "does it hold", AgentMeasureSupport.RecordsOf(step.RecordDirectory!, id));

    /// <summary>A run whose advisor may test one leg.</summary>
    private sealed class Kit : IAsyncDisposable
    {
        private readonly TempDirectory _temp;
        private readonly OrchestrationKit _kit;

        private Kit(TempDirectory temp, OrchestrationKit kit, AdvisorRunnerTests.Agents agents) => (_temp, _kit, Agents) = (temp, kit, agents);

        public string Main => _kit.Main;

        public HarnessFactory Harness => _kit.Harness;

        public OrchestratorLayout Layout => _kit.Layout;

        public string Place => _kit.Layout.AdvisorTests(1);

        public AdvisorRunnerTests.Agents Agents { get; }

        public LegsAsked Legs { get; } = new();

        public string Head { get; private set; } = string.Empty;

        public static async Task<Kit> OfAsync(TempDirectory temp)
        {
            var (kit, agents) = await AdvisorRunnerTests.ReadyAsync(temp);
            var config = Path.Combine(kit.Main, ".harness-config", "config.json");
            File.WriteAllText(config, File.ReadAllText(config).Replace("\"worktrees\": { \"root\": \".worktrees\" }", "\"legs\": {\"windows\": {\"os\": \"windows\", \"processor\": \"x86_64\", \"config\": \"debug\"}},\n  \"buildConfigs\": {\"debug\": {}},\n  \"worktrees\": { \"root\": \".worktrees\", \"pathLimit\": 480 }", StringComparison.Ordinal));
            OrchestrationKit.Write(kit.Main, "read.txt", "committed\n");
            await kit.Harness.CommitAllAsync(kit.Main, "configured", Token);
            agents.Answer = _ => new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: Recommends);

            return new Kit(temp, kit, agents) { Head = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))! };
        }

        public Task<DssHarness.Core.Git.GitCommandResult> Git(string[] arguments) => Harness.RunGitAsync(Main, arguments, Token);

        /// <summary>The call measured, its record written as the tool runtime writes it.</summary>
        public async Task<AgentMeasureAnswer> MeasuredAsync(AgentStepRequest step, string id, CancellationToken cancellationToken)
        {
            var call = Measure(step, id);
            var answer = await step.Legs!.Measure!(call, cancellationToken);
            OrchestrationKit.Write(call.Records, AgentMeasureSupport.RecordFileName, AgentMeasureSupport.Said(call, answer).ToText());
            return answer;
        }

        public AgentTreeRooms RoomsOf(out ScriptedRoom disk, out long bytes) => CopyRoomKit.Of(_kit, _temp, Head, out disk, out bytes);

        public Task<FlowAdvice> AdviseAsync(CancellationToken cancellationToken, AgentTreeRooms? rooms = null, Action<string?>? waits = null, bool commitStep = false, string question = "q1")
        {
            var call = AdvisorRunnerTests.Call(_kit, agent: null, instance: commitStep ? "save" : "think") with { Waits = waits, QuestionId = question };

            if (commitStep)
            {
                AdvisorRunnerTests.WriteACommitStep(_kit, call);
            }

            var files = Harness.FileSystem;
            var tools = new FlowLegTools(files, Harness.Output, Harness.ChildSessions, new TestIsolation(), Legs, NoLegs.One, NoLegs.One, new ActionFileParser(files, Harness.Output, Harness.Platform), new ActionValuesReader(files, Harness.Output), Harness.GitClient, Harness.FilePermissions);

            return AdvisorRunnerTests.Runner(_kit, Agents, treeRooms: rooms, legTools: tools, clock: new JumpingClock()).AdviseAsync(call, cancellationToken);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    /// <summary>The test service, answering the one leg's line by the verdict the test sets.</summary>
    private sealed class LegsAsked : ITestLegs
    {
        public List<TestLegsRequest> Asked { get; } = [];

        public LegVerdict Verdict { get; set; } = LegVerdict.Passed;

        public Action? WhileItRuns { get; set; }

        public Task<LegRunResult> RunAsync(TestLegsRequest request, RunId run, CancellationToken cancellationToken = default)
        {
            Asked.Add(request);
            WhileItRuns?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();
            var passed = Verdict == LegVerdict.Passed;
            IReadOnlyList<string> named = request.Tests is DssHarness.Core.Testing.Affected.NamedTestsAsk tests ? tests.Tests : [];

            return Task.FromResult(new LegRunResult(
                "test",
                run,
                $"/runs/{run.Value}",
                LedgerReport.From(
                    [
                        new()
                        {
                            Leg = "windows",
                            Verdict = Verdict,
                            Duration = TimeSpan.Zero,
                            Detail = passed ? "the tests passed" : "1 test failed",
                            LogTail = ["the end"],
                            Asked = [.. named.Select(test => new DssHarness.Core.Testing.Affected.LegAgainTest(test, null, passed ? DssHarness.Core.Testing.Affected.AgainOutcomes.Passed : DssHarness.Core.Testing.Affected.AgainOutcomes.Red))],
                        },
                    ],
                    0),
                passed ? 0 : 20,
                "ran",
                false,
                [],
                []));
        }
    }
}
