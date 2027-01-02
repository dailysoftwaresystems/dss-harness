using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Application;
using DssHarness.Core.Application.Legs;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Legs;
using DssHarness.Core.Mutations;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.Runs;
using DssHarness.Core.Schemas;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Testing.Shards;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// The leg steps - build, test, run and check-mutations - each a thin adapter over its command's use case:
/// where each leg works told to the engine as the leg service says it, each leg's verdict read on its own, the red legs
/// answered alone with the phase that did not pass, a leg run something else ended ending the step with its own code,
/// and the ledger - with each red leg's failing log, in an agent's worktree - kept in the step's directory.
/// </summary>
public sealed partial class LegStepRunnerTests : IDisposable
{
    /// <summary>Every directory a test made, removed once it ends.</summary>
    private readonly List<TempDirectory> _made = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (var made in _made)
        {
            made.Dispose();
        }
    }

    private static readonly WorkflowDefinition Flow = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
        name: flow
        steps:
          - name: orient
            type: orient
        """);

    /// <summary>A repository with the harness initialised by <paramref name="config"/>, committed, on branch 'work'.</summary>
    private async Task<(HarnessFactory Harness, TempDirectory Repository)> RepositoryAsync(HarnessConfig config)
    {
        var harness = new HarnessFactory();
        var repository = new TempDirectory();
        _made.Add(repository);

        repository.WriteFile("file.txt", "content\n");
        await harness.InitializeHarnessAsync(repository.Path, Token, config);
        await harness.CommitAllAsync(repository.Path, "initial", Token);
        await harness.RunGitAsync(repository.Path, ["checkout", "--quiet", "-b", "work"], Token);

        return (harness, repository);
    }

    /// <summary>
    /// One leg this machine runs - in a copy of its own where <paramref name="localCopy"/>, under no limit on its paths -
    /// a runner whose one phase passes, and the <paramref name="workflow"/> declared, where one is named.
    /// </summary>
    private static HarnessConfig Config(bool localCopy, string? workflow = null, string? isolation = null, string? restriction = null)
    {
        var platform = new HostPlatform();

        return new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Legs = { ["native"] = new LegConfig { Os = platform.PlatformKey, Processor = platform.Processor, Config = "debug", LocalCopy = localCopy } },
            PredefinedRunners =
            {
                ["probe"] = new RunnerConfig { Phases = [new RunnerPhase { Name = "look", Command = ["dotnet", "--version"] }] },
            },
            Workflows = workflow is null ? null : [workflow],
            Worktrees = new WorktreeSettings { PathLimit = 100_000 },
            AgentPolicy = isolation is null && restriction is null ? null : new AgentPolicyConfig { Isolation = isolation, Restrictions = restriction is null ? [] : [restriction] },

            // The models the advisor a workflow names runs on, as init writes them, where a run of one is started.
            Defaults = new HarnessDefaults { AgentTier = workflow is null ? null : TestAdvice.AgentTier },
            Providers = workflow is null ? [] : TestAdvice.Providers,
            TierConfig = workflow is null ? new(StringComparer.OrdinalIgnoreCase) : TestAdvice.TierConfig,
        };
    }

    private static FlowStepRun Run(WorkflowStep step, string repository, IFlowRunEvents? events = null, string? worksIn = null, IReadOnlyDictionary<string, FlowValue>? read = null, string? instance = null)
        => new(step, instance ?? step.Name, 1, FlowValue.Missing, null, null, [], events ?? new Said(), Place: new FlowRunPlace(repository, "r1", null, Flow), Read: read, WorksIn: worksIn) { Held = SpeltRun.HeldOf(new FlowRunPlace(repository, "r1", null, Flow)) };

    /// <summary>Every event a step's runner said, in the words a test reads them in.</summary>
    private sealed class Said : IFlowRunEvents
    {
        private readonly List<string> _said = [];

        /// <summary>What was said, in order.</summary>
        public IReadOnlyList<string> Events
        {
            get
            {
                lock (_said)
                {
                    return [.. _said];
                }
            }
        }

        public void LegPlaced(string leg, bool inACopy) => Add($"placed {leg} in {(inACopy ? "a copy" : "the tree")}");

        public void EveryLegPlaced() => Add("every leg placed");

        public void LegCopyMade(string leg) => Add($"copy of {leg} made");

        public void LegEnded(string leg) => Add($"{leg} ended");

        public void Used(FlowTurnSpend turn) => Add("used");

        public void Held(IReadOnlyList<string> on, IReadOnlyList<QueueAhead> ahead)
            => Add(on.Count == 0 ? "a leg runs" : $"held on {string.Join(", ", on)}{(ahead.Count == 0 ? string.Empty : $", behind {string.Join(", ", ahead.Select(standing => $"{QueueReports.NameOf(standing.Class)}: {string.Join(", ", standing.Tenants)}"))}")}");

        public void HandoffTaken() => Add("handoff taken");

        public void PlanToldTaken() => Add("plan told taken");

        private void Add(string said)
        {
            lock (_said)
            {
                _said.Add(said);
            }
        }
    }

    /// <summary>The run 'r1' of the repository, standing as every run a flow syncs a graph for does: its record there.</summary>
    private static async Task<OrchestratorLayout> LayoutAsync(HarnessFactory harness, TempDirectory repository)
    {
        var layout = OrchestratorLayout.Of((await harness.ContextLoader.LoadAsync(repository.Path, Token)).Layout, "r1");

        if (!File.Exists(layout.RecordFile))
        {
            harness.RunStands(layout);
        }

        return layout;
    }

    /// <summary>
    /// A leg step whose own question got no answer - git's, asked for the repository, or for what its legs work on, and the
    /// start of git the system had no room for - ends unmeasured (3), to be run again, in the machine's words: never 20,
    /// which a workflow reads as red tests and hands an agent to mend. That nothing began is a
    /// reasoning step's to say, never this one's. A git that failed for the copy its legs were to run on, refused by the copy's owner, is read alike.
    /// Red where any of them ends the step in its own code.
    /// </summary>
    [Theory]
    [InlineData("repository", true)]
    [InlineData("room", true)]
    [InlineData("legs", false)]
    [InlineData("copy", false)]
    public async Task ALegStepWhoseOwnQuestionHadNoAnswer_EndsUnmeasured_NeverRed(string asked, bool first)
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var silent = DssHarness.Core.Git.GitFailure.Of("Could not inspect the repository: fatal: Unable to create 'index.lock': File exists.");
        Exception raised = asked switch
        {
            "room" => NoRoom.For("git"),
            "copy" => new HarnessException(HarnessExit.Refused, "The copy cannot be made until git answers there.", silent),
            _ => silent,
        };
        var loader = Substitute.For<IHarnessContextLoader>();
        loader.LoadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(call => first ? Task.FromException<HarnessContext>(raised) : harness.ContextLoader.LoadAsync(call.Arg<string>(), call.Arg<CancellationToken>()));
        var ran = 0;
        var legs = Substitute.For<IBuildLegs>();
        legs.RunAsync(Arg.Any<BuildLegsRequest>(), Arg.Any<RunId>(), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            ran++;
            return Task.FromException<LegRunResult>(raised);
        });
        var runner = new BuildStepRunner(loader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs);

        var ending = await Assert.ThrowsAsync<HarnessException>(() => runner.RunAsync(Run(new WorkflowStep { Name = "checks", Type = "build" }, repository.Path, new Said()), Token));
        var result = FlowStepResult.Raised(ending);

        Assert.Equal((false, LegExit.InputsMoved, true, false), (result.Passed, result.Exit, result.NotAnswered, result.NothingBegan));
        Assert.Equal($"{raised.Message} It says nothing of the work.", result.Error);
        Assert.Equal(first ? 0 : 1, ran);

        var (step, waits) = await RunOfOneStep.EndsAsync("name: flow\nsteps:\n  - name: checks\n    type: build\n", runner, repository.Path, "r1");
        Assert.Equal((FlowInstanceState.Failed, LegExit.InputsMoved, $"after 4 attempts: {result.Error}"), (step.State, step.Exit, step.Error));
        Assert.Equal([10, 30, 60], waits);
    }

    /// <summary>
    /// A step whose leg's own copy would hold a path too long for this machine fails no run: its person is asked, told what the refusal says, and the step runs again once they answer. Any other
    /// refusal ends the step as it did.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALegsCopyTooDeepForTheMachine_IsAskedOf_AndAnyOtherRefusalEndsTheStep(bool deep)
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var legs = Substitute.For<IBuildLegs>();
        legs.RunAsync(Arg.Any<BuildLegsRequest>(), Arg.Any<RunId>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<LegRunResult>(new HarnessException(HarnessExit.Refused, "Its build needs paths of 270 characters. Nothing was run.") { PathTooLong = deep }));
        var runner = new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs);
        var run = Run(new WorkflowStep { Name = "checks", Type = "build" }, repository.Path);

        if (!deep)
        {
            Assert.Equal(HarnessExit.Refused, (await Assert.ThrowsAsync<HarnessException>(() => runner.RunAsync(run, Token))).ExitCode);
            return;
        }

        var asked = (await runner.RunAsync(run, Token)).Asked;

        Assert.NotNull(asked);
        Assert.Equal((FlowQuestions.PathTooLong, "retry, abort"), (asked.Kind, string.Join(", ", asked.Options)));
        Assert.StartsWith("'checks': a leg's copy of its tree cannot be made, for a path in it would be too long for its machine. Its build needs paths of 270 characters. Nothing was run. Put it right by ", asked.Problem, StringComparison.Ordinal);
        Assert.Contains("; or have the leg work in the tree itself, as --in-place does for a command, by its localCopy, or defaults.localCopy, false. Then answer retry", asked.Problem, StringComparison.Ordinal);
    }

    /// <summary>
    /// A sweep that ran nothing for no worker of it can be made within the machine's path limit asks its person, told which path; one with no room on the disk is run again as before, and one red as well ends red. Red where it
    /// ends as any skipped leg does, its retries spent on what no time frees.
    /// </summary>
    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    public async Task ASweepNoWorkerOfWhichFitsTheMachine_IsAskedOf(bool deep, bool red, bool asks)
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        IReadOnlyList<LegEntry> lines =
        [
            new LegEntry { Leg = "native", Verdict = LegVerdict.SkippedUnavailable, Detail = "worker 1 needs paths of 300 characters", PathTooLong = deep },
            .. red ? new[] { new LegEntry { Leg = "other", Verdict = LegVerdict.Survived } } : [],
        ];
        var legs = new FakeLegs { Answer = Result(lines, HarnessExit.Incomplete, "incomplete") };
        var runner = new SweepStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.WorktreeService, harness.GraphSyncs);

        var result = await runner.RunAsync(Run(new WorkflowStep { Name = "arms", Type = "check-mutations" }, repository.Path, instance: "arms"), Token);

        Assert.Equal(asks ? FlowQuestions.PathTooLong : null, result.Asked?.Kind);
        Assert.Equal(lines.Count, result.Legs.Count);

        if (asks)
        {
            Assert.StartsWith("'arms': no mutation worker of leg 'native' can be made, for a path in it would be too long for its machine. Worker 1 needs paths of 300 characters. Put it right by ", result.Asked!.Problem, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// A leg step stopped by a git this tool would not run where it was asked - for its repository, or for what its legs work
    /// on - ends at its first attempt, in the refusal's own words and code (16): the rule that refused it refuses it again,
    /// and four attempts over a minute and a half told nothing the first did not. Red where the refusal is read as a git
    /// that did not answer, which is run again.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALegStepWhoseGitThisToolWouldNotRun_EndsAtItsFirstAttempt_InTheRefusalsWords(bool first)
    {
        const string Said = "Could not list the worktrees: 'git worktree list' is refused in '/w/own', in a repository whose git directory the work writes.";
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var refused = DssHarness.Core.Git.GitFailure.Of(Said, met: new DssHarness.Core.Git.GitCommandResult(128, string.Empty, "refused", TimedOut: false) { NotAsked = true });
        var loader = Substitute.For<IHarnessContextLoader>();
        loader.LoadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(call => first ? Task.FromException<HarnessContext>(refused) : harness.ContextLoader.LoadAsync(call.Arg<string>(), call.Arg<CancellationToken>()));
        var legs = Substitute.For<IBuildLegs>();
        legs.RunAsync(Arg.Any<BuildLegsRequest>(), Arg.Any<RunId>(), Arg.Any<CancellationToken>()).Returns(Task.FromException<LegRunResult>(refused));
        var runner = new BuildStepRunner(loader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs);

        var (step, waits) = await RunOfOneStep.EndsAsync("name: flow\nsteps:\n  - name: checks\n    type: build\n", runner, repository.Path, "r1");

        Assert.Equal((FlowInstanceState.Failed, HarnessExit.FileFailed, Said), (step.State, step.Exit, step.Error));
        Assert.Empty(waits);
    }

    /// <summary>
    /// What a leg told stands whatever the machine does not answer after it: a step whose leg was red ends red (20), its
    /// ledger kept, though git finds no room to start as the tree its legs left is read, though the proof's own run finds
    /// none, and though git does not answer as the copy the legs ran on is taken away - never unmeasured, which would run
    /// the red away, nor said as none of it having run. Red where the step's end is read from what came after its legs.
    /// </summary>
    [Theory]
    [InlineData("stand")]
    [InlineData("proof")]
    [InlineData("copy")]
    public async Task WhatTheMachineDoesNotAnswer_OnceALegToldItsRed_NeverTakesTheRedAway(string after)
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var (layout, _) = await AgentAsync(harness, repository);
        var legs = new FakeLegs
        {
            Answer = Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Failed, Red = new DssHarness.Core.Testing.LegRed([new DssHarness.Core.Testing.LegRedTest("Shop.RateTests.Holds")]) }], HarnessExit.CommandFailed, "red"),
            Answering = asked => after == "proof" && asked is TestLegsRequest { Again: not null } ? throw NoRoom.For("git") : null,
        };
        var git = Substitute.For<DssHarness.Core.Git.IGitClient>();
        git.ResolveCommitAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ => legs.Asked.Count > 0 && after == "stand" ? Task.FromException<string?>(NoRoom.For("git")) : Task.FromResult<string?>(null));
        var worktrees = Substitute.For<DssHarness.Core.Worktrees.IWorktreeService>();
        worktrees.CreateCopyAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => harness.WorktreeService.CreateCopyAsync(call.ArgAt<string>(0), call.ArgAt<string>(1), call.ArgAt<string>(2), call.ArgAt<CancellationToken>(3)));
        worktrees.RemoveCopyAsync(Arg.Any<string>(), Arg.Any<string>())
            .Returns(Task.FromException<DssHarness.Core.Worktrees.WorktreeOutcome>(DssHarness.Core.Git.GitFailure.Of("git could not list its worktrees")));
        LegStepRunner runner = after == "copy"
            ? new SweepStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), worktrees, harness.GraphSyncs)
            : new TestStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs, harness.ItemAffected, legs, harness.RedProof, git: git);
        var run = after == "copy"
            ? Run(new WorkflowStep { Name = "arms", Type = "check-mutations", Base = await harness.GitClient.ResolveCommitAsync(repository.Path, "HEAD", Token) }, repository.Path, instance: "arms")
            : Run(new WorkflowStep { Name = "verify", Type = "test", In = "make" }, repository.Path, worksIn: "a1", instance: "verify");

        var result = await runner.RunAsync(run, Token);

        Assert.Equal((false, HarnessExit.CommandFailed), (result.Passed, result.Exit));
        Assert.Equal([new FlowLeg("native", LegVerdict.Failed)], result.Legs);
        Assert.True(File.Exists(Path.Combine(layout.InstanceDirectory(harness.FileSystem, run.Instance, run.WorksIn), OrchestratorLayout.StepLedgerFileName)));

        if (after == "copy")
        {
            Assert.Equal("git could not list its worktrees", result.Output!["copy"]!["left"]!.GetValue<string>());
        }
        else
        {
            Assert.Equal(FlowProofVerdicts.Untold, Assert.Single(Assert.Single(result.Proof!.Legs).Tests).Verdict);
        }

        if (after == "proof")
        {
            Assert.EndsWith("; nothing of it ran: 'git' could not be started: no process is left", result.Proof!.Runs[0].Why, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A build whose project declares no outputs, with no leg red, whose filling in git does not answer ends the step
    /// unmeasured, saying why, its legs and its ledger kept: it runs again, and no person is asked for what the run was about
    /// to write. Red where the step ends by its legs' verdict and what git did not answer is said nowhere.
    /// </summary>
    [Fact]
    public async Task BuildOutputsGitDoesNotLetTheRunFillIn_EndTheStepUnmeasured_ItsLegsKept()
    {
        var config = Config(localCopy: false);
        config.Projects.Add(new ProjectConfig { Name = "app", Type = "cmake", Path = "." });
        var (harness, repository) = await RepositoryAsync(config);
        var legs = new FakeLegs
        {
            Answer = Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Unwitnessed, Lacks = DssHarness.Core.Execution.BuildLacks.Undeclared }], LegExit.Unwitnessed, "unwitnessed"),
        };
        var reader = Substitute.For<IBuildOutputsReader>();
        reader.ReadAsync(Arg.Any<BuildOutputsAsk>(), Arg.Any<CancellationToken>()).Returns(new BuildOutputsProposal([], "the-model"));
        var git = Substitute.For<DssHarness.Core.Git.IGitClient>();
        git.ResolveCommitAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromException<string?>(DssHarness.Core.Git.GitFailure.Of("git could not say where HEAD is")));
        var fill = new BuildOutputsFill(reader, harness.ConfigStore, git, harness.GitPublisher, harness.FileSystem, new TestIsolation(), new FoldLedger(harness.OrchestrationStore, harness.FileSystem, TimeProvider.System));
        var runner = new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs, fill);

        var result = await runner.RunAsync(Run(new WorkflowStep { Name = "checks", Type = "build" }, repository.Path), Token);

        Assert.Equal((false, LegExit.InputsMoved, "git could not say where HEAD is. It says nothing of the work."), (result.Passed, result.Exit, result.Error));
        Assert.Equal([("native", LegVerdict.Unwitnessed)], result.Legs.Select(leg => (leg.Leg, leg.Verdict)));
        Assert.True(File.Exists(Path.Combine((await LayoutAsync(harness, repository)).InstanceDirectory("checks", agent: null), OrchestratorLayout.StepLedgerFileName)));

        // In a run: tried again as every step git did not answer for, and never ended by its leg's verdict (12) for a person.
        var (step, waits) = await RunOfOneStep.EndsAsync("name: flow\nsteps:\n  - name: checks\n    type: build\n", runner, repository.Path, "r1");
        Assert.Equal((FlowInstanceState.Failed, LegExit.InputsMoved, "after 4 attempts: git could not say where HEAD is. It says nothing of the work."), (step.State, step.Exit, step.Error));
        Assert.Equal([10, 30, 60], waits);
        Assert.Equal("""[{"leg":"native","verdict":"unwitnessed"}]""", step.Output!["verdicts"]!.ToJsonString());
    }

    /// <summary>
    /// A copy for a sweep's legs that git did not make, which its owner answers rather than raises, ends the step unmeasured
    /// too: the answer carries that it was git's not answering. Red where the mark is lost on the way.
    /// </summary>
    [Fact]
    public async Task ACopyGitDidNotMake_AnsweredByItsOwner_EndsTheStepUnmeasured()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var worktrees = Substitute.For<DssHarness.Core.Worktrees.IWorktreeService>();
        worktrees.CreateCopyAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(DssHarness.Core.Worktrees.WorktreeOutcome.Failed(DssHarness.Core.Git.GitFailure.Answer("git could not make the copy: index.lock is there")));
        var legs = new FakeLegs();
        var runner = new SweepStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), worktrees, harness.GraphSyncs);
        var step = new WorkflowStep { Name = "arms", Type = "check-mutations", Base = await harness.GitClient.ResolveCommitAsync(repository.Path, "HEAD", Token) };

        var result = await runner.RunAsync(Run(step, repository.Path, instance: "arms"), Token);

        Assert.Equal((false, LegExit.InputsMoved, true), (result.Passed, result.Exit, result.NotAnswered));
        Assert.Contains("git could not make the copy: index.lock is there", result.Error, StringComparison.Ordinal);
        Assert.Empty(legs.Asked);

        var (ended, waits) = await RunOfOneStep.EndsAsync($"name: flow\nsteps:\n  - name: arms\n    type: check-mutations\n    base: {step.Base}\n", runner, repository.Path, "r1");
        Assert.Equal((FlowInstanceState.Failed, LegExit.InputsMoved, $"after 4 attempts: {result.Error}"), (ended.State, ended.Exit, ended.Error));
        Assert.Equal([10, 30, 60], waits);
    }

    /// <summary>
    /// A leg step tells the engine where each leg works as its use case's leg service says it - each leg placed, in a copy
    /// or in the tree, then that every leg is placed; each copy made; each leg ended - in that order, and answers each
    /// leg's verdict, no red leg and where the run's records are. The ledger, as --json gives it, is kept in the step's
    /// directory; a step on the main tree keeps no log.
    /// </summary>
    [Fact]
    public async Task ALegStep_TellsTheEngineWhereEachLegWorks_AndKeepsTheLedger()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var legs = new FakeLegs
        {
            Answer = Result(
                [
                    new LegEntry
                    {
                        Leg = "native",
                        Verdict = LegVerdict.Passed,
                        Duration = TimeSpan.FromSeconds(90),
                        Phases = [new PhaseRecord("configure", TimeSpan.FromSeconds(20), false), new PhaseRecord("build", TimeSpan.FromSeconds(65), false)],
                        Admission = new AdmissionFact(true, 42.5),
                        Digest = ResultDigest.Of(
                            [
                                new Diagnostic("msbuild", "warning", "CS0168", "unused", "src/a.cs", 1),
                                new Diagnostic("msbuild", "warning", "CS0168", "unused", "src/b.cs", 2),
                                new Diagnostic("msbuild", "warning", "CS0219", "assigned", "src/c.cs", 3),
                            ],
                            [],
                            ["a line no parser read"]),
                    },
                    new LegEntry { Leg = "here", Verdict = LegVerdict.Passed },
                ],
                HarnessExit.Success,
                "passed"),
            WhileItRuns = watch =>
            {
                watch.Placed([new LegPlace("native", InACopy: true), new LegPlace("here", InACopy: false)]);
                watch.CopyMade("native");
                watch.Ended(new LegEntry { Leg = "here", Verdict = LegVerdict.Passed });
                watch.Admitting("native", "native", new AdmissionTold(AdmissionStage.Queue, new QueueAhead(DispatchClassName.Heavy, ["local/src/other"])));
                watch.Admitting("native", "native", new AdmissionTold(AdmissionStage.Memory));
                watch.Admitting("native", "native", new AdmissionTold(AdmissionStage.Taken));
                watch.Admitting("native", "native", new AdmissionTold(AdmissionStage.Ended));
                watch.Ended(new LegEntry { Leg = "native", Verdict = LegVerdict.Passed });
            },
        };
        var said = new Said();
        var runner = new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs);

        var result = await runner.RunAsync(Run(new WorkflowStep { Name = "checks", Type = "build" }, repository.Path, said), Token);

        Assert.True(result.Passed, result.Error);
        Assert.Equal(HarnessExit.Success, result.Exit);
        Assert.Equal([new FlowLeg("native", LegVerdict.Passed), new FlowLeg("here", LegVerdict.Passed)], result.Legs);

        // The machine held the step once every leg still to run waited at it - each cause as it began, the queue's with
        // who stands ahead - and let it go on as its leg started.
        Assert.Equal(
            [
                "placed native in a copy", "placed here in the tree", "every leg placed", "copy of native made", "here ended",
                $"held on {FlowWaits.MachineQueue}, behind heavy: local/src/other", $"held on {FlowWaits.MachineMemory}", "a leg runs", "native ended",
            ],
            said.Events);

        // What each leg did is the attempt's: its time, how long its machine held it, each phase and its digest's counts.
        Assert.Equal(
            JsonSerializer.Serialize<IReadOnlyList<FlowStepLeg>>(
            [
                new FlowStepLeg("native", "passed", 90, 42.5, [new FlowStepPhase("configure", 20), new FlowStepPhase("build", 65)], 0, 3, 0, 1),
                new FlowStepLeg("here", "passed"),
            ]),
            JsonSerializer.Serialize(result.Attempt!.Legs));
        Assert.Equal(
            """{"passed":true,"exitCode":0,"verdicts":[{"leg":"native","verdict":"passed"},{"leg":"here","verdict":"passed"}],"red":[],"runDirectory":"/runs/r","isolation":{"mode":"required","none":"the test asked none"}}""",
            result.Output!.ToJsonString());

        var step = (await LayoutAsync(harness, repository)).InstanceDirectory("checks", agent: null);
        var ledger = JsonNode.Parse(File.ReadAllText(Path.Combine(step, OrchestratorLayout.StepLedgerFileName)))!;
        Assert.Equal(["native", "here"], ledger["legs"]!.AsArray().Select(leg => leg!["leg"]!.GetValue<string>()));
        Assert.False(Directory.Exists(Path.Combine(step, OrchestratorLayout.StepLogsDirectoryName)));
    }

    /// <summary>
    /// A leg step runs its legs under a process scope of its own - what they start bound is apart from the engine's
    /// terminal, and recorded while it runs - whose records are kept in the step's own directory, a run's step's and an
    /// agent's alike, so the next command over the run ends what a killed engine left.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALegStep_RunsItsLegsUnderAProcessScope_RecordingInItsOwnDirectory(bool inAnAgent)
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var layout = inAnAgent ? (await AgentAsync(harness, repository)).Layout : await LayoutAsync(harness, repository);
        var legs = new FakeLegs();
        var runner = new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs);
        var step = new WorkflowStep { Name = "checks", Type = "build", In = inAnAgent ? "make" : null };

        var result = await runner.RunAsync(Run(step, repository.Path, worksIn: inAnAgent ? "a1" : null), Token);

        Assert.True(result.Passed, result.Error);

        var record = Assert.IsType<ProcessScope>(legs.Scope).Record();
        var file = OrchestratorLayout.ChildFile(layout.InstanceDirectory("checks", inAnAgent ? "a1" : null), Environment.ProcessId);

        record.Placed(Environment.ProcessId, started: null, TestHost.AssemblyProgram, group: true);

        Assert.True(File.Exists(file), $"the scope's record is not at '{file}'");
        Assert.True(JsonNode.DeepEquals(JsonValue.Create(true), JsonNode.Parse(File.ReadAllText(file))!["group"]), File.ReadAllText(file));

        record.Ended();

        Assert.False(File.Exists(file));
    }

    /// <summary>
    /// A step in an agent's worktree runs its legs there and keeps, whole, the log of each red leg's phase that did not
    /// pass as it is on this machine - a leg's this machine ran, and a host's its run brought back - inside the agent's
    /// directory: not a green leg's, not a phase that passed, not a host's whose log could not be brought back. On the
    /// main tree the same legs leave the ledger alone.
    /// </summary>
    [Fact]
    public async Task InAnAgentsWorktree_EachRedLegsFailingLog_IsKept()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var (layout, worktree) = await AgentAsync(harness, repository);

        var logs = repository.Combine("logs");
        Directory.CreateDirectory(logs);
        string Log(string name, string text)
        {
            var file = Path.Combine(logs, name);
            File.WriteAllText(file, text);
            return file;
        }

        var legs = new FakeLegs
        {
            Answer = Result(
                [
                    new LegEntry
                    {
                        Leg = "native",
                        Verdict = LegVerdict.Failed,
                        TailPhase = "test",
                        LogTail = ["boom"],
                        Logs = [new PhaseLogFile("build", Log("native.build", "built\n")), new PhaseLogFile("test", Log("native.test", "a test failed\nboom\n"))],
                    },
                    new LegEntry { Leg = "green", Verdict = LegVerdict.Passed, Logs = [new PhaseLogFile("test", Log("green.test", "ok\n"))] },
                    new LegEntry { Leg = "far", Verdict = LegVerdict.Failed, TailPhase = "test", HostRunId = RunId.New(), Logs = [new PhaseLogFile("test", Log("far.test", "on the host\n"))] },
                    new LegEntry
                    {
                        Leg = "brought",
                        Verdict = LegVerdict.Failed,
                        TailPhase = "test",
                        HostRunId = RunId.New(),
                        Logs = [new PhaseLogFile("test", "~/copies/app/.harness-config/runs/r/brought/test.log")],
                        LogBroughtBack = Log("brought.test", "a test failed there\n"),
                    },
                ],
                HarnessExit.CommandFailed,
                "a leg failed"),
        };
        var runner = new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs);
        var step = new WorkflowStep { Name = "checks", Type = "build", In = "make" };

        var result = await runner.RunAsync(Run(step, repository.Path, worksIn: "a1"), Token);

        Assert.Equal(worktree, legs.Asked.Single().Directory);
        Assert.Equal(["native", "far", "brought"], result.Output!["red"]!.AsArray().Select(red => red!["leg"]!.GetValue<string>()));
        var kept = Path.Combine(layout.InstanceDirectory("checks", "a1"), OrchestratorLayout.StepLogsDirectoryName);
        Assert.Equal(["brought.test.log", "native.test.log"], Directory.EnumerateFiles(kept).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal("a test failed\nboom\n", File.ReadAllText(Path.Combine(kept, "native.test.log")));
        Assert.Equal("a test failed there\n", File.ReadAllText(Path.Combine(kept, "brought.test.log")));
        Assert.True(File.Exists(Path.Combine(layout.InstanceDirectory("checks", "a1"), OrchestratorLayout.StepLedgerFileName)));

        // Each red entry names the log its digest's ranges number, one read away: the copy the step kept - a host's
        // brought back among them - and none for a host's whose log could not be brought back.
        Assert.Equal(
            [Path.Combine(kept, "native.test.log"), null, Path.Combine(kept, "brought.test.log")],
            result.Output!["red"]!.AsArray().Select(red => red!["log"]?.GetValue<string>()));

        var onMain = await runner.RunAsync(Run(step with { Name = "main-checks", In = null }, repository.Path), Token);

        Assert.Equal(repository.Path, legs.Asked[^1].Directory);
        Assert.Equal(HarnessExit.CommandFailed, onMain.Exit);
        Assert.True(File.Exists(Path.Combine(layout.InstanceDirectory("main-checks", null), OrchestratorLayout.StepLedgerFileName)));
        Assert.False(Directory.Exists(Path.Combine(layout.InstanceDirectory("main-checks", null), OrchestratorLayout.StepLogsDirectoryName)));

        // On the main tree, where no copy is kept, the log its run's records hold.
        Assert.Equal(Path.Combine(logs, "native.test"), onMain.Output!["red"]![0]!["log"]!.GetValue<string>());
    }

    /// <summary>
    /// Where the run keeps a graph of the tree a leg step's legs ran in, each red leg's digest is joined to the declarations
    /// the graph holds at its places in the tree, checked first by the files they name: the first error's symbol is the
    /// member enclosing its line - its kind, its qualified name and its handle in the view - the failure's row says its
    /// place in the tree, a frame of its stack in the tree is kept with its declaration in the ledger the step keeps, a
    /// frame outside the tree as printed. A
    /// run that keeps no graph says none, and the step makes none for it.
    /// </summary>
    [Fact]
    public async Task ARedLegsDigest_IsJoinedToTheDeclarationsOfTheRunsGraph_WhereTheRunKeepsOne()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        repository.WriteFile(
            "src/Store.cs",
            "namespace App;\n\npublic sealed class Store\n{\n    public int Load(string name)\n    {\n        var found = 0;\n        return found + x;\n    }\n}\n");
        await harness.CommitAllAsync(repository.Path, "the store", Token);

        var digest = ResultDigest.Of(
            [new Diagnostic("csc", "error", "CS0103", "The name 'x' does not exist in the current context", "src/Store.cs", 8, 24)],
            [
                new TestFailure(
                    "xunit",
                    "App.Tests.StoreTests.Loads",
                    Exception: new ExceptionRecord(
                        "System.InvalidOperationException",
                        "no record",
                        [
                            new StackFrame("at App.Store.Load(String name) in src/Store.cs:line 7", "src/Store.cs", 7, Symbol: "App.Store.Load", InTree: true),
                            new StackFrame("at System.Linq.Enumerable.First()", Symbol: "System.Linq.Enumerable.First"),
                        ],
                        [])),
            ],
            []);
        // A leg in the tree itself, which built the file as the tree holds it.
        var built = new WorkedTree(repository.Path) { Built = new Dictionary<string, FileContent> { ["src/Store.cs"] = FileContent.Of(File.ReadAllBytes(repository.Combine("src/Store.cs"))) } };
        var legs = new FakeLegs
        {
            Answer = Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Failed, TailPhase = "build", Digest = digest, Tree = built }], HarnessExit.CommandFailed, "a leg failed"),
        };
        var runner = new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs);
        var layout = await LayoutAsync(harness, repository);

        var ungraphed = await runner.RunAsync(Run(new WorkflowStep { Name = "plain", Type = "build" }, repository.Path), Token);

        Assert.Null(ungraphed.Output!["red"]![0]!["digest"]!["first"]!["symbol"]);
        Assert.False(File.Exists(layout.GraphManifestFile));

        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);
        await harness.CodebaseGraph.SyncAsync(FlowGraphSyncs.RequestOf(context, new FlowRunPlace(repository.Path, "r1", null, Flow), "test"), Token);
        using var read = (await harness.CodebaseGraph.ReadOnlyAsync(layout, null, null, Token))!;
        var view = new DssHarness.Core.Codebase.CodebaseGraphQueries(read);
        var load = view.AtLine("src/Store.cs", 8)!;
        var said = $"member App.Store.Load {load.Handle}";

        var graphed = await runner.RunAsync(Run(new WorkflowStep { Name = "graphed", Type = "build" }, repository.Path), Token);

        // The graph's own answer at the place, named as the join names it: a member, its qualified name, its handle.
        Assert.Equal(("member", "App.Store.Load"), (load.Kind, load.Qualified));
        var entry = graphed.Output!["red"]![0]!;
        Assert.Equal(said, entry["digest"]!["first"]!["symbol"]!.GetValue<string>());

        // What the step says it answers holds the symbol too. Red where its output's schema leaves the member out.
        Assert.Empty(JsonSchemaSubset.Problems(JsonNode.Parse(WorkflowStepTypes.Find("build")!.Output!)!, graphed.Output));
        Assert.Equal(("f1", "src/Store.cs:7"), (entry["digest"]!["items"]![0]!["id"]!.GetValue<string>(), entry["digest"]!["items"]![0]!["at"]!.GetValue<string>()));

        var ledger = JsonNode.Parse(File.ReadAllText(Path.Combine(layout.InstanceDirectory("graphed", null), OrchestratorLayout.StepLedgerFileName)))!;
        var kept = ledger["legs"]![0]!["digest"]!;
        Assert.Equal(said, kept["diagnostics"]![0]!["symbol"]!.GetValue<string>());
        Assert.Equal($"App.Store.Load [{said}]", kept["failures"]![0]!["exception"]!["stack"]![0]!["symbol"]!.GetValue<string>());
    }

    /// <summary>
    /// A red leg's place is joined to a declaration only where its file holds what the leg built: the step lets its tree go
    /// once its legs' copies are made, so a fold may write a file while they work, and the graph reads the tree as it is
    /// when it is asked. A file written after the copy was made - a method put at the top of its class, so the line the
    /// build named is another declaration's now - says no declaration at its places, never the new code's, in the entry a
    /// model reads and the ledger the step keeps alike; a file the tree holds as the copy was made of it is joined. The
    /// graph's answer the places are joined from is let go once they are: nothing of the graph stays held after the step.
    /// Red where the step, or the declarations' answer, keeps the check's read past the joining.
    /// </summary>
    [Fact]
    public async Task APlaceWhoseFileWasWrittenAfterItsLegsCopyWasMade_IsJoinedToNoDeclaration()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: true));
        const string Store = "namespace App;\n\npublic sealed class Store\n{\n    public int Load(string name)\n    {\n        var found = 0;\n        return found + x;\n    }\n}\n";
        const string Other = "namespace App;\n\npublic sealed class Other\n{\n    public int Run()\n    {\n        return y;\n    }\n}\n";
        repository.WriteFile("src/Store.cs", Store);
        repository.WriteFile("src/Other.cs", Other);
        await harness.CommitAllAsync(repository.Path, "the store", Token);

        var layout = await LayoutAsync(harness, repository);
        var context = await harness.ContextLoader.LoadAsync(repository.Path, Token);
        await harness.CodebaseGraph.SyncAsync(FlowGraphSyncs.RequestOf(context, new FlowRunPlace(repository.Path, "r1", null, Flow), "test"), Token);
        var read = (await harness.CodebaseGraph.ReadOnlyAsync(layout, null, null, Token))!;
        var run = new DssHarness.Core.Codebase.CodebaseGraphQueries(read).AtLine("src/Other.cs", 7)!;
        read.Dispose();

        // The copy was made of the tree as it was read: both files as committed.
        var line = new LegEntry
        {
            Leg = "native",
            Verdict = LegVerdict.Failed,
            TailPhase = "build",
            Tree = new WorkedTree(repository.Combine(".legs", "native"))
            {
                CopyOf = repository.Path,
                Built = new Dictionary<string, FileContent>
                {
                    ["src/Store.cs"] = FileContent.Of(System.Text.Encoding.UTF8.GetBytes(Store)),
                    ["src/Other.cs"] = FileContent.Of(System.Text.Encoding.UTF8.GetBytes(Other)),
                },
            },
            Digest = ResultDigest.Of(
                [
                    new Diagnostic("csc", "error", "CS0103", "The name 'x' does not exist in the current context", "src/Store.cs", 8, 24),
                    new Diagnostic("csc", "error", "CS0103", "The name 'y' does not exist in the current context", "src/Other.cs", 7, 16),
                ],
                [],
                []),
        };
        var legs = new FakeLegs
        {
            Answer = Result([line], HarnessExit.CommandFailed, "a leg failed"),
            WhileItRuns = watch =>
            {
                watch.Placed([new LegPlace("native", InACopy: true)]);
                watch.CopyMade("native");

                // A fold lands while the leg works in its copy: its line 8 is the new method's now.
                repository.WriteFile("src/Store.cs", Store.Replace("{\n    public int Load", "{\n    public void Validate()\n    {\n        Check();\n    }\n\n    public int Load", StringComparison.Ordinal));
                watch.Ended(line);
            },
        };
        var runner = new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs);

        var result = await runner.RunAsync(Run(new WorkflowStep { Name = "graphed", Type = "build" }, repository.Path), Token);

        // The written file's place names nothing; the other is joined to the declaration the graph holds at it.
        var entry = result.Output!["red"]![0]!["digest"]!;
        Assert.Null(entry["first"]!["symbol"]);
        Assert.Equal(
            [null, $"member App.Other.Run {run.Handle}"],
            JsonNode.Parse(File.ReadAllText(Path.Combine(layout.InstanceDirectory("graphed", null), OrchestratorLayout.StepLedgerFileName)))!["legs"]![0]!["digest"]!["diagnostics"]!
                .AsArray()
                .Select(diagnostic => diagnostic!["symbol"]?.GetValue<string>()));
        Assert.Empty(Directory.EnumerateFiles(layout.GraphSyncsDirectory));
    }

    /// <summary>
    /// A file written while the graph is asked may have been read as written: a place is joined only where its file holds
    /// what the leg built both as the graph is asked and once it has answered, so a file written in between says no
    /// declaration at its places, whatever the graph answered of it, and a file that held still is joined. What the graph
    /// answered - holding it while every place is asked - is let go once, as the places are joined. Red where the step keeps
    /// the graph's answer past its joining.
    /// </summary>
    [Fact]
    public async Task AFileWrittenWhileTheGraphIsAsked_IsJoinedToNoDeclaration()
    {
        using var tree = new TempDirectory();
        var harness = new HarnessFactory();
        var store = tree.WriteFile("src/Store.cs", "class Store {}\n");
        var other = tree.WriteFile("src/Other.cs", "class Other {}\n");
        var line = new LegEntry
        {
            Leg = "native",
            Verdict = LegVerdict.Failed,
            TailPhase = "build",
            Tree = new WorkedTree(tree.Path)
            {
                Built = new Dictionary<string, FileContent>
                {
                    ["src/Store.cs"] = FileContent.Of(File.ReadAllBytes(store)),
                    ["src/Other.cs"] = FileContent.Of(File.ReadAllBytes(other)),
                },
            },
            Digest = ResultDigest.Of([new Diagnostic("csc", "error", "CS0103", "x", "src/Store.cs", 1, 1), new Diagnostic("csc", "error", "CS0103", "y", "src/Other.cs", 1, 1)], [], []),
        };
        IReadOnlyList<string>? asked = null;
        var holding = new Holding();
        var request = new FlowStepLegsRequest(new HarnessConfig(), tree.Path, tree.Path, tree.Combine("step"), tree.Combine("step"), RedLogs: false, "'checks'", "build")
        {
            Declarations = (files, _) =>
            {
                asked = files;

                // A fold writes the file while the graph reads it.
                File.WriteAllText(store, "class Validate {}\nclass Store {}\n");
                return Task.FromResult<GraphDeclarations?>(new GraphDeclarations((file, _) => new EnclosingDeclaration("type", file, "h1"), holding));
            },
        };

        var ran = await new FlowStepLegs(harness.FileSystem, harness.Output, harness.ChildSessions, new TestIsolation())
            .RunAsync(request, watch: null, (_, _) => Task.FromResult(Result([line], HarnessExit.CommandFailed, "a leg failed")), Token);

        // Both were asked, each holding what the leg built as the graph was asked; only the one that held still is joined.
        Assert.Equal(["src/Store.cs", "src/Other.cs"], asked);
        Assert.Equal([null, "type src/Other.cs h1"], ran.Result!.Report.Lines.Single().Digest!.Diagnostics.Select(diagnostic => diagnostic.Symbol));
        Assert.Equal(1, holding.Disposed);
    }

    /// <summary>
    /// A tree whose own configuration has a leg inside an isolation leave out a test that the same leg of the main checkout's runs is refused before any leg starts, naming
    /// the test and the leg, however the leg comes by it: by the list itself, by another system's, as the leg's own test section is taken out, or as it is moved to another
    /// project. One that leaves out what the main checkout's does runs, and so does a new leg of a project that leaves it out there. Red where a run's own work may take
    /// its red test out of what is run.
    /// </summary>
    /// <param name="project">The project the tree's leg builds.</param>
    /// <param name="list">What that project leaves out in the tree.</param>
    /// <param name="leg">The tree's leg.</param>
    /// <param name="os">Its system.</param>
    /// <param name="left">What is refused; null where the legs run.</param>
    [Theory]
    [InlineData("listed", "*.ContainerTests", "plain", "windows", null)]
    [InlineData("listed", "*.ContainerTests", "new", "windows", null)]
    [InlineData("listed", "*.RedTests", "plain", "windows", "*.RedTests")]
    [InlineData("listed", "*.ContainerTests", "plain", "linux", "*.ContainerTests")]
    [InlineData("listed", "*.ContainerTests", "own", "windows", "*.ContainerTests")]
    [InlineData("listed", "*.ContainerTests", "elsewhere", "windows", "*.ContainerTests")]
    [InlineData("unknown", "*.ContainerTests", "new", "windows", "*.ContainerTests")]
    public async Task ATreesOwnListOfTestsThatNeedAnIsolation_LeavesOutNoMoreThanTheMainCheckouts(string project, string list, string leg, string os, string? left)
    {
        using var tree = new TempDirectory();
        var harness = new HarnessFactory();
        tree.WriteFile(
            HarnessLayout.ConfigFileRelative,
            $$"""
            {
              "projects": [ { "name": "{{project}}", "type": "cmake", "test": { "all": { "runner": "ctest", "successPattern": "ok", "excludeArg": "-LE", "excludeJoin": "|", "ownIsolation": ["{{list}}"] } } } ],
              "buildConfigs": { "debug": { "cmakeBuildType": "Debug" } },
              "legs": { "{{leg}}": { "os": "{{os}}", "processor": "x86_64", "config": "debug", "project": "{{project}}" } }
            }
            """);
        LegConfig Leg(string builds, string on, TestConfig? test = null) => new() { Os = on, Processor = "x86_64", Config = "debug", Project = builds, Test = test };
        var main = new HarnessConfig
        {
            Projects =
            [
                new ProjectConfig { Name = "listed", Type = "cmake", Test = new TestConfig { All = new TestInvocation(), Windows = new TestInvocation { OwnIsolation = ["*.ContainerTests"] } } },
                new ProjectConfig { Name = "other", Type = "cmake", Test = new TestConfig { All = new TestInvocation() } },
            ],
            Legs = new()
            {
                ["plain"] = Leg("listed", os),
                ["own"] = Leg("listed", os, new TestConfig { All = new TestInvocation() }),
                ["elsewhere"] = Leg("other", os),
            },
        };
        var request = new FlowStepLegsRequest(main, tree.Path, tree.Path, tree.Combine("step"), tree.Combine("step"), RedLogs: false, "'checks'", "test");
        var started = false;

        var ran = await new FlowStepLegs(harness.FileSystem, harness.Output, harness.ChildSessions, new TestIsolation(), configs: new JsonConfigStore(harness.FileSystem)).RunAsync(
            request,
            watch: null,
            (_, _) =>
            {
                started = true;
                return Task.FromResult(Result([], HarnessExit.Success, "passed"));
            },
            Token);

        Assert.True(started == (left is null) && (ran.Refusal is null) == (left is null), ran.Refusal);
        Assert.Equal(left is not null, ran.Refusal?.Contains($"leave out '{left}' (leg '{leg}') (ownIsolation), and the main checkout's does not", StringComparison.Ordinal) ?? false);
    }

    /// <summary>A tree whose configuration cannot be read has no leg started: whether it leaves out more than the main checkout's is not known, and its failure is the one its legs would meet.</summary>
    [Fact]
    public async Task ATreeWhoseConfigurationCannotBeRead_StartsNoLeg()
    {
        using var tree = new TempDirectory();
        var harness = new HarnessFactory();
        tree.WriteFile(HarnessLayout.ConfigFileRelative, "{ \"legs\": ");
        var started = false;

        await Assert.ThrowsAsync<ConfigException>(() => new FlowStepLegs(harness.FileSystem, harness.Output, harness.ChildSessions, new TestIsolation(), configs: new JsonConfigStore(harness.FileSystem)).RunAsync(
            new FlowStepLegsRequest(new HarnessConfig(), tree.Path, tree.Path, tree.Combine("step"), tree.Combine("step"), RedLogs: false, "'checks'", "test"),
            watch: null,
            (_, _) =>
            {
                started = true;
                return Task.FromResult(Result([], HarnessExit.Success, "passed"));
            },
            Token));

        Assert.False(started);
    }

    /// <summary>What an answer of the graph holds, counting each time it is let go.</summary>
    private sealed class Holding : IDisposable
    {
        public int Disposed { get; private set; }

        public void Dispose() => Disposed++;
    }

    /// <summary>
    /// A red leg's entry handed to a reader that keeps digests carries in read the id its items are read by whatever the
    /// log is: the log's, where the reader is named the log, and the digest's own, no log handed, where its policy keeps it
    /// from the log - never the log's id then, which would read the log it may not open. Red where the read is dropped
    /// with the log, or the denied log is handed for it (FlowStepLegs.RedLogOf, LegRedEntry.Entry).
    /// </summary>
    [Fact]
    public async Task ARedEntrysRead_IsTheLogsWhereItIsNamed_AndTheDigestsOwnWhereThePolicyKeepsItFromTheLog()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        // A log that costs more than the root, so the root goes beside its name, never the log alone.
        var log = temp.WriteFile("run/native/build.log", string.Concat(Enumerable.Repeat("a line the build printed\n", 400)) + "error CS0103: x\n");
        var digest = ResultDigest.Of([new Diagnostic("csc", "error", "CS0103", "x", "src/Store.cs", 1, 1, Log: (401, 401))], [], []);
        var red = new LegEntry { Leg = "native", Verdict = LegVerdict.Failed, TailPhase = "build", Logs = [new PhaseLogFile("build", log)], Digest = digest };
        var legs = new FlowStepLegs(harness.FileSystem, harness.Output, harness.ChildSessions, new TestIsolation());
        var request = new FlowStepLegsRequest(new HarnessConfig(), temp.Path, temp.Path, temp.Combine("step"), temp.Combine("step"), RedLogs: false, "'checks'", "build");
        var ran = await legs.RunAsync(request, watch: null, (_, _) => Task.FromResult(Result([red], HarnessExit.CommandFailed, "a leg failed")), Token);
        var handed = new List<string?>();
        JsonObject EntryOf(Func<string, string?> named)
            => LegStepRunner.Output(ran.Result!, arms: false, (line, phase) => legs.RedLogOf(line, phase, request, named, (at, whole) =>
            {
                handed.Add(at);
                return $"handed-{handed.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
            }))["red"]![0]!.AsObject();

        var opened = EntryOf(at => at);
        var denied = EntryOf(_ => null);
        var kept = EntryOf(_ => "handed-3");

        Assert.Equal([log, null, log], handed);
        Assert.Equal(("handed-1", log), (opened["read"]!.GetValue<string>(), opened["log"]!.GetValue<string>()));
        Assert.Equal("handed-2", denied["read"]!.GetValue<string>());
        Assert.Null(denied["log"]);

        // A log named by the id itself takes an item by it: the id is said once. Red where the entry says it again as read.
        Assert.Equal("handed-3", kept["log"]!.GetValue<string>());
        Assert.NotNull(kept["digest"]);
        Assert.False(kept.ContainsKey("read"));
    }

    /// <summary>
    /// A red leg's log is weighed as it stands on this machine: its size first, its lines read only where the root costs
    /// more than its bytes - a short one's once, handed alone, each line as the file holds it however it ends, and a long
    /// one's never, not a byte of it, though it is opened where the root goes alone, to know the lines the root points to can
    /// be read. Red where the lines are read before the size is told, or given other than as the file's lines (WholeLog.Of).
    /// </summary>
    [Fact]
    public void ARedLegsLog_IsWeighedByItsSize_ItsLinesReadOnlyWhereTheRootCostsMore()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var shortLog = temp.WriteFile("short/build.log", "one\r\nerror CS0103: x\rthree\n");
        var longLog = temp.WriteFile("long/build.log", string.Concat(Enumerable.Repeat("a line the build printed\n", 400)) + "error CS0103: x\n");
        var disk = new ReadsCounted(harness.FileSystem);
        var legs = new FlowStepLegs(disk, harness.Output, harness.ChildSessions, new TestIsolation());
        var request = new FlowStepLegsRequest(new HarnessConfig(), temp.Path, temp.Path, temp.Combine("step"), temp.Combine("step"), RedLogs: false, "'checks'", "build");
        JsonObject EntryOf(string log, int line)
        {
            var digest = ResultDigest.Of([new Diagnostic("csc", "error", "CS0103", "x", "src/Store.cs", 1, 1, Log: (line, line))], [], []);
            var red = new LegEntry { Leg = "native", Verdict = LegVerdict.Failed, TailPhase = "build", Logs = [new PhaseLogFile("build", log)], Digest = digest };

            return LegStepRunner.Output(Result([red], HarnessExit.CommandFailed, "a leg failed"), arms: false, (entry, phase) => legs.RedLogOf(entry, phase, request, named => named))["red"]![0]!.AsObject();
        }

        var alone = EntryOf(shortLog, 2);

        Assert.Equal(["one", "error CS0103: x", "three"], alone["tail"]!.AsArray().Select(line => line!.GetValue<string>()));
        Assert.Null(alone["digest"]);
        Assert.Equal([(shortLog, new FileInfo(shortLog).Length)], disk.Read);

        var root = EntryOf(longLog, 401);

        Assert.Empty(root["tail"]!.AsArray());
        Assert.Equal("d1", root["digest"]!["first"]!["item"]!.GetValue<string>());
        Assert.Equal([(shortLog, new FileInfo(shortLog).Length), (longLog, 0L)], disk.Read);
        Assert.Null(WholeLog.Of(disk, null));
        Assert.Null(WholeLog.Of(disk, temp.Combine("none.log")));
    }

    /// <summary>
    /// A red leg's log that is there and does not open - this user may not read it - is named in its entry all the same,
    /// whenever that is found: as a short one's lines are read to weigh it, or as a long one is opened where the root would go
    /// alone; and the entry hands the root with the leg's last lines beside it, as where no log is here - one rule of a log
    /// that does not read. Red where a log that does not open is named by nothing (WholeLog.Of), or the root goes alone
    /// beside it (ResultDigest.Handed).
    /// </summary>
    [Fact]
    public void ARedLegsLogThatDoesNotOpen_IsNamedAllTheSame_TheRootBesideTheLastLines_WheneverThatIsFound()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var shortLog = temp.WriteFile("short/build.log", "error CS0103: x\n");
        var longLog = temp.WriteFile("long/build.log", string.Concat(Enumerable.Repeat("a line the build printed\n", 400)) + "error CS0103: x\n");
        var request = new FlowStepLegsRequest(new HarnessConfig(), temp.Path, temp.Path, temp.Combine("step"), temp.Combine("step"), RedLogs: false, "'checks'", "build");

        foreach (var (log, line) in new[] { (shortLog, 1), (longLog, 401) })
        {
            var legs = new FlowStepLegs(new Held(harness.FileSystem, log, denied: true), harness.Output, harness.ChildSessions, new TestIsolation());
            var digest = ResultDigest.Of([new Diagnostic("csc", "error", "CS0103", "x", "src/Store.cs", 1, 1, Log: (line, line))], [], []);
            var red = new LegEntry { Leg = "native", Verdict = LegVerdict.Failed, TailPhase = "build", Logs = [new PhaseLogFile("build", log)], LogTail = ["error CS0103: x"], Digest = digest };
            var entry = LegStepRunner.Output(Result([red], HarnessExit.CommandFailed, "a leg failed"), arms: false, (given, phase) => legs.RedLogOf(given, phase, request, named => named))["red"]![0]!.AsObject();

            Assert.Equal(
                (log, """["error CS0103: x"]""", ResultDigest.Handed(digest, ["error CS0103: x"], PhaseParsers.AsRead, log: null).Digest!.ToJsonString()),
                (entry["log"]!.GetValue<string>(), entry["tail"]!.ToJsonString(), entry["digest"]!.ToJsonString()));
        }
    }

    /// <summary>
    /// A link standing where a red leg's log is named is no log a run wrote, so none to weigh: its target is never handed a
    /// model. Red where the link is followed (WholeLog.Of).
    /// </summary>
    [Fact]
    public void ALinkWhereARedLegsLogIsNamed_IsNoLogToWeigh()
    {
        using var temp = new TempDirectory();
        var log = temp.WriteFile("build.log", "error CS0103: x\n");
        var link = temp.Combine("link.log");
        TestLinks.OrSkip(() => File.CreateSymbolicLink(link, log));
        var disk = new HarnessFactory().FileSystem;

        Assert.Equal(new FileInfo(log).Length, WholeLog.Of(disk, log)!.Bytes);
        Assert.Null(WholeLog.Of(disk, link));
    }

    /// <summary>A file system that says each file opened to read, and how many of its bytes were read.</summary>
    private sealed class ReadsCounted(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        /// <summary>Each opening of a file to read, in order, with the bytes read through it.</summary>
        public List<(string Path, long Bytes)> Read { get; } = [];

        public override Stream OpenRead(string path)
        {
            var at = Read.Count;
            Read.Add((path, 0));

            return new Counted(base.OpenRead(path), bytes => Read[at] = (path, Read[at].Bytes + bytes));
        }

        /// <summary>A stream read through, each read's bytes told to <paramref name="read"/>.</summary>
        private sealed class Counted(Stream inner, Action<long> read) : Stream
        {
            public override bool CanRead => inner.CanRead;

            public override bool CanSeek => inner.CanSeek;

            public override bool CanWrite => false;

            public override long Length => inner.Length;

            public override long Position
            {
                get => inner.Position;
                set => inner.Position = value;
            }

            public override int Read(byte[] buffer, int offset, int count) => Told(inner.Read(buffer, offset, count));

            public override int Read(Span<byte> buffer) => Told(inner.Read(buffer));

            public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

            public override void Flush() => inner.Flush();

            public override void SetLength(long value) => throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    inner.Dispose();
                }

                base.Dispose(disposing);
            }

            private int Told(int bytes)
            {
                read(bytes);
                return bytes;
            }
        }
    }

    /// <summary>
    /// Of a red leg whose tests ran in shards, a step keeps the log of each that did not pass - one process of a shard's -
    /// and the entry names each such shard beside the leg's own phase, tail and log, with its verdict, why, every unit it
    /// did not report, every test it reported and was not dealt, and its own log. A shard whose process never started has
    /// none; no other leg's entry has the key.
    /// </summary>
    [Fact]
    public async Task EachShardThatDidNotPass_IsInTheRedEntry_WithItsOwnLogKept()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        PhaseLogFile Log(string phase) => new(phase, temp.WriteFile($"run/linux/{phase}.log", $"{phase} said\n"));
        var shards = new LegShards(
            4,
            null,
            8,
            [
                new LegShard(1, 4, 2, 2, 1, "passed"),
                new LegShard(2, 4, 2, 2, 1, "failed", "test.s2of4.2 exited 1", Phase: "test.s2of4.2"),
                new LegShard(
                    3,
                    4,
                    2,
                    2,
                    1,
                    "failed",
                    "test.s3of4 exited 139; it did not report 1",
                    ["Parsing"],
                    "test.s3of4",
                    Undealt: [new UndealtTest("Numbers.Late"), new UndealtTest("Numbers.Round", "s1of4")]),
                new LegShard(4, 4, 2, 2, 0, "not-admitted", "no slot"),
            ],
            "94631fb7167375ad");
        var red = new LegEntry
        {
            Leg = "linux",
            Verdict = LegVerdict.Failed,
            TailPhase = "test.s2of4.2",
            LogTail = ["boom"],
            Logs = [Log("test.s1of4"), Log("test.s2of4"), Log("test.s2of4.2"), Log("test.s3of4")],
            Shards = shards,
        };
        var legs = new FlowStepLegs(harness.FileSystem, harness.Output, harness.ChildSessions, new TestIsolation());
        var request = new FlowStepLegsRequest(new HarnessConfig(), temp.Path, temp.Path, temp.Combine("step"), temp.Combine("step"), RedLogs: true, "'checks'", "test");
        var kept = temp.Combine("step", OrchestratorLayout.StepLogsDirectoryName);

        var ran = await legs.RunAsync(
            request,
            watch: null,
            (_, _) => Task.FromResult(Result([red, red with { Leg = "whole", Shards = null, TailPhase = null }], HarnessExit.CommandFailed, "a leg failed")),
            Token);
        var entries = LegStepRunner.Output(ran.Result!, arms: false, (line, phase) => legs.RedLogOf(line, phase, request, log => log))["red"]!.AsArray();

        Assert.Equal(
            ["linux.test.s2of4.2.log", "linux.test.s3of4.log"],
            Directory.EnumerateFiles(kept).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal("test.s3of4 said\n", File.ReadAllText(Path.Combine(kept, "linux.test.s3of4.log")));
        Assert.Equal(Path.Combine(kept, "linux.test.s2of4.2.log"), entries[0]!["log"]!.GetValue<string>());
        Assert.Equal(
            [
                ("s2of4", "failed", "test.s2of4.2 exited 1", "", "", Path.Combine(kept, "linux.test.s2of4.2.log")),
                (
                    "s3of4",
                    "failed",
                    "test.s3of4 exited 139; it did not report 1",
                    "Parsing",
                    "Numbers.Late (never listed),Numbers.Round (dealt to s1of4)",
                    Path.Combine(kept, "linux.test.s3of4.log")),
                ("s4of4", "not-admitted", "no slot", "", "", null),
            ],
            entries[0]!["shards"]!.AsArray().Select(shard => (
                shard!["shard"]!.GetValue<string>(),
                shard["verdict"]!.GetValue<string>(),
                shard["detail"]!.GetValue<string>(),
                string.Join(',', shard["unreported"]!.AsArray().Select(unit => unit!.GetValue<string>())),
                string.Join(',', shard["undealt"]!.AsArray().Select(test => test!.GetValue<string>())),
                shard["log"]?.GetValue<string>())));
        Assert.False(entries[1]!.AsObject().ContainsKey("shards"));
        Assert.False(entries[0]!.AsObject().ContainsKey("whole"));
    }

    /// <summary>
    /// Of a red leg whose shards each passed and were not shown to run what its whole command does, the entry says so: what
    /// the command came to, every test either side ran that the other did not, and its log, kept as each red phase's is. One
    /// whose shards were shown to has nothing of it, whatever else the leg is red for. Both hold to the step's output schema.
    /// </summary>
    [Fact]
    public async Task AWholeCommandItsShardsWereNotShownToRun_IsInTheRedEntry_WithItsLogKept()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var log = new PhaseLogFile("test.whole", temp.WriteFile("run/linux/test.whole.log", "whole said\n"));
        var held = new LegShards(2, null, 2, [new LegShard(1, 2, 1, 1, 1, "passed"), new LegShard(2, 2, 1, 1, 1, "passed")], "94631fb7167375ad", Whole: new LegWhole(2, 1, "passed"));
        var red = new LegEntry
        {
            Leg = "linux",
            Verdict = LegVerdict.Failed,
            Detail = "they differ",
            TailPhase = "test.whole",
            LogTail = ["boom"],
            Logs = [log],
            Shards = held with { Whole = new LegWhole(3, 1, "failed", "they differ", ["Late"], ["Early", "Other"], "test.whole") },
        };
        var legs = new FlowStepLegs(harness.FileSystem, harness.Output, harness.ChildSessions, new TestIsolation());
        var request = new FlowStepLegsRequest(new HarnessConfig(), temp.Path, temp.Path, temp.Combine("step"), temp.Combine("step"), RedLogs: true, "'checks'", "test");

        var ran = await legs.RunAsync(
            request,
            watch: null,
            (_, _) => Task.FromResult(Result([red, red with { Leg = "held", Shards = held, TailPhase = null }], HarnessExit.CommandFailed, "a leg failed")),
            Token);
        var output = LegStepRunner.Output(ran.Result!, arms: false, (line, phase) => legs.RedLogOf(line, phase, request, log => log));
        var kept = Path.Combine(temp.Combine("step", OrchestratorLayout.StepLogsDirectoryName), "linux.test.whole.log");
        var whole = output["red"]![0]!["whole"]!;

        Assert.Equal("whole said\n", File.ReadAllText(kept));
        Assert.Equal(("failed", "they differ", kept), (whole["verdict"]!.GetValue<string>(), whole["detail"]!.GetValue<string>(), whole["log"]!.GetValue<string>()));
        Assert.Equal(["Late"], whole["missed"]!.AsArray().Select(test => test!.GetValue<string>()));
        Assert.Equal(["Early", "Other"], whole["added"]!.AsArray().Select(test => test!.GetValue<string>()));
        Assert.Empty(output["red"]![0]!["shards"]!.AsArray());
        Assert.False(output["red"]![1]!.AsObject().ContainsKey("whole"));

        Assert.Empty(JsonSchemaSubset.Problems(JsonNode.Parse(WorkflowStepTypes.Find("test")!.Output!)!, output));
    }

    /// <summary>
    /// A red leg a host ran is as reachable as one this machine ran: its digest holds a ctest failure read from the
    /// console, which says no more than the test's status, and the assertion the test printed - typed by no parser - is in
    /// the log its run brought back to this machine, which the entry names as its log; at the line range its first failure
    /// gives, one read away, so no raw line goes beside the digest.
    /// </summary>
    [Fact]
    public void ARedLegAHostRan_NamesTheLogItsRunBroughtBack_TheAssertionOneReadAway()
    {
        using var records = new TempDirectory();
        var harness = new HarnessFactory();
        const string Assertion = "check.c:9: expected 2 records, found 3";
        var log = records.WriteFile(
            "folds/test.log",
            $"Test project /home/u/copies/app/build\n    Start 3: folds_duplicates\n3/3 Test #3: folds_duplicates .................***Failed    0.01 sec\n{Assertion}\n\n67% tests passed, 1 tests failed out of 3\n");
        var line = new LegEntry
        {
            Leg = "folds",
            Verdict = LegVerdict.Failed,
            Detail = "1 test failed",
            TailPhase = "test",
            LogTail = ["3/3 Test #3: folds_duplicates .................***Failed    0.01 sec", Assertion, string.Empty, "67% tests passed, 1 tests failed out of 3"],
            HostRunId = RunId.New(),
            Records = "~/copies/app/.harness-config/runs/r/folds",
            Logs = [new PhaseLogFile("test", "~/copies/app/.harness-config/runs/r/folds/test.log")],
            LogBroughtBack = log,
            Digest = ResultDigest.Of([], [new TestFailure("ctest", "folds_duplicates", Log: (3, 4))], []),
        };
        var legs = new FlowStepLegs(harness.FileSystem, harness.Output, harness.ChildSessions, new TestIsolation());
        var request = new FlowStepLegsRequest(new HarnessConfig(), records.Path, records.Path, records.Path, records.Path, RedLogs: false, "'checks'", "build");

        var red = LegStepRunner.Output(Result([line], HarnessExit.CommandFailed, "a leg failed"), arms: false, (ran, phase) => legs.RedLogOf(ran, phase, request, log => log))["red"]!.AsArray().Single()!;

        Assert.Equal(log, red["log"]!.GetValue<string>());
        Assert.Empty(red["tail"]!.AsArray());

        var range = red["digest"]!["first"]!["log"]!.AsArray().Select(number => number!.GetValue<int>()).ToList();

        Assert.Equal(
            ["3/3 Test #3: folds_duplicates .................***Failed    0.01 sec", Assertion],
            File.ReadAllLines(red["log"]!.GetValue<string>())[(range[0] - 1)..range[1]]);
    }

    /// <summary>
    /// A red leg a host ran whose log could not be brought back has no log on this machine to read: the entry names none,
    /// and its digest - a ctest failure that says no more than the test's status - goes with the phase's last lines whole
    /// beside it, so the assertion the test printed, which no parser typed, is in what a model is handed, once.
    /// </summary>
    [Fact]
    public void ARedLegAHostRanWhoseLogWasNotBroughtBack_HandsItsLastLinesBesideTheDigest()
    {
        using var records = new TempDirectory();
        var harness = new HarnessFactory();
        const string Assertion = "check.c:9: expected 2 records, found 3";
        IReadOnlyList<string> tail = ["3/3 Test #3: folds_duplicates .................***Failed    0.01 sec", Assertion, string.Empty, "67% tests passed, 1 tests failed out of 3"];
        var line = new LegEntry
        {
            Leg = "folds",
            Verdict = LegVerdict.Failed,
            Detail = "1 test failed",
            TailPhase = "test",
            LogTail = tail,
            HostRunId = RunId.New(),
            Records = "~/copies/app/.harness-config/runs/r/folds",
            Logs = [new PhaseLogFile("test", "~/copies/app/.harness-config/runs/r/folds/test.log")],
            Digest = ResultDigest.Of([], [new TestFailure("ctest", "folds_duplicates", Log: (3, 4))], []),
        };
        var legs = new FlowStepLegs(harness.FileSystem, harness.Output, harness.ChildSessions, new TestIsolation());
        var request = new FlowStepLegsRequest(new HarnessConfig(), records.Path, records.Path, records.Path, records.Path, RedLogs: false, "'checks'", "build");

        var red = LegStepRunner.Output(Result([line], HarnessExit.CommandFailed, "a leg failed"), arms: false, (ran, phase) => legs.RedLogOf(ran, phase, request, log => log))["red"]!.AsArray().Single()!;

        Assert.Null(red["log"]);
        Assert.Equal(tail, red["tail"]!.AsArray().Select(said => said!.GetValue<string>()));
        Assert.Equal("folds_duplicates", red["digest"]!["first"]!["id"]!.GetValue<string>());
    }

    /// <summary>
    /// A leg step keeps its ledger as its legs' run goes - naming the run and its records as the run begins, and every
    /// line so far as each leg ends - so a crash while the legs work leaves the step where their run stands: the account a
    /// resume reads holds each leg that had ended, its phases among it, and closes where the run's own records last moved;
    /// before any leg ended, where the ledger was written. The run's end writes the ledger whole over it.
    /// </summary>
    [Fact]
    public async Task ALegStepsLedger_IsKeptAsItsLegsRun_SoACrashIsReadWhereTheirWorkStopped()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var layout = await LayoutAsync(harness, repository);

        // Made as the run claims it, before anything of the run is told.
        var records = Directory.CreateDirectory(repository.Combine("legs-run")).FullName;
        var moved = new DateTime(2030, 1, 2, 9, 30, 0, DateTimeKind.Utc);
        var linux = new LegEntry
        {
            Leg = "linux",
            Verdict = LegVerdict.Failed,
            Duration = TimeSpan.FromSeconds(90),
            Phases = [new PhaseRecord("configure", TimeSpan.FromSeconds(12), false), new PhaseRecord("build", TimeSpan.FromSeconds(78), false)],
            TailPhase = "build",
            Digest = ResultDigest.Of([new Diagnostic("gcc", "error", null, "x undeclared", "src/a.c", 3)], [], []),
        };
        var step = new WorkflowStep { Name = "checks", Type = "build" };
        var run = Run(step, repository.Path);
        var ledger = Path.Combine(layout.InstanceDirectory("checks", agent: null), OrchestratorLayout.StepLedgerFileName);
        FlowCutAttempt? begun = null;
        DateTime? begunWritten = null;
        FlowCutAttempt? midway = null;
        var legs = new FakeLegs
        {
            Answer = Result([linux, new LegEntry { Leg = "windows", Verdict = LegVerdict.Passed }], HarnessExit.CommandFailed, "a leg failed"),
            WhileItRuns = told =>
            {
                // The run's own record, which every run of legs keeps in front of its caller's watch.
                using var watch = new RunLog(harness.FileSystem, harness.Output, new ManualClock(DateTimeOffset.UnixEpoch), "build", told);

                watch.Began(RunId.New(), records);
                begun = LegStepRunner.CutAccountOf(harness.FileSystem, layout, run);
                begunWritten = File.GetLastWriteTimeUtc(ledger);

                watch.Placed([new LegPlace("linux", InACopy: false), new LegPlace("windows", InACopy: false)]);
                watch.Ended(linux);

                // The other leg works on: its log is written after the first leg's line was kept.
                var working = Path.Combine(records, "windows", "build.log");
                Directory.CreateDirectory(Path.GetDirectoryName(working)!);
                File.WriteAllText(working, "compiling\n");
                File.SetLastWriteTimeUtc(working, moved);
                midway = LegStepRunner.CutAccountOf(harness.FileSystem, layout, run);
                Assert.Empty(LedgerDocument.Read(File.ReadAllText(ledger))!.Legs!);
            },
        };
        var runner = new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs);

        var result = await runner.RunAsync(run, Token);

        Assert.Equal(HarnessExit.CommandFailed, result.Exit);

        // As the legs' run began: no leg had ended, and nothing of the run had moved since the ledger named it.
        Assert.Null(begun!.Account.Legs);
        Assert.Empty(begun.Turns);
        Assert.Equal(new DateTimeOffset(begunWritten!.Value, TimeSpan.Zero), begun.EndedAt);

        // While the second leg worked, by the run's own record: the first leg's line whole, its phases and its digest's counts, and the attempt
        // closed where the second leg's log last moved.
        Assert.Equal(1, midway!.Account.N);
        Assert.Equal([new FlowStepLeg("linux", "failed", 90.0, null, [new FlowStepPhase("configure", 12.0), new FlowStepPhase("build", 78.0)], 1, 0, 0, 0)], midway.Account.Legs);
        Assert.Equal(new DateTimeOffset(moved), midway.EndedAt);

        // The run's end writes it whole: every leg's line, and the run's own verdict.
        var whole = LedgerDocument.Read(File.ReadAllText(ledger))!;

        Assert.Equal(["linux", "windows"], whole.Legs!.Select(leg => leg.Leg));
        Assert.Equal("failed", whole.Verdict);
    }

    /// <summary>
    /// A ledger that names an attempt before is no account of the cut one, whenever it was written, and the record of the run
    /// it names is not looked at; one that names the cut attempt is its account.
    /// </summary>
    [Fact]
    public async Task ALedgerThatNamesAnotherAttempt_IsNoAccountOfTheCutOne()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var layout = await LayoutAsync(harness, repository);
        var ledger = Path.Combine(layout.InstanceDirectory("checks", agent: null), OrchestratorLayout.StepLedgerFileName);
        var records = Directory.CreateDirectory(repository.Combine("legs-run")).FullName;
        var run = Run(new WorkflowStep { Name = "checks", Type = "build" }, repository.Path);

        Directory.CreateDirectory(Path.GetDirectoryName(ledger)!);
        Named(2);
        Assert.Null(LegStepRunner.CutAccountOf(new Unlooked(harness.FileSystem, RunLog.FileOf(records)), layout, run));

        Named(1);
        var own = LegStepRunner.CutAccountOf(harness.FileSystem, layout, run)!;
        Assert.Equal(1, own.Account.N);

        void Named(int attempt)
            => File.WriteAllText(ledger, LedgerReport.From([], durationWarningFactor: 0).ToJson(HarnessExit.Incomplete, "its legs were still running", records, run: RunId.New(), attempt: attempt) + "\n");
    }

    /// <summary>A file system through which <paramref name="file"/> is never to be opened.</summary>
    private sealed class Unlooked(IFileSystem inner, string file) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path)
        {
            Assert.NotEqual(file, path);
            return base.OpenRead(path);
        }
    }

    /// <summary>
    /// A run's record with a line that does not read is no account of the cut attempt, as a ledger is none: nothing of it is
    /// taken as far as it goes, and the resume goes on.
    /// </summary>
    [Fact]
    public async Task ARunsRecordThatDoesNotRead_IsNoAccountOfTheCutAttempt()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var layout = await LayoutAsync(harness, repository);
        var directory = layout.InstanceDirectory("checks", agent: null);
        var records = Directory.CreateDirectory(repository.Combine("legs-run")).FullName;
        var run = Run(new WorkflowStep { Name = "checks", Type = "build" }, repository.Path);

        Directory.CreateDirectory(directory);
        File.WriteAllText(
            Path.Combine(directory, OrchestratorLayout.StepLedgerFileName),
            LedgerReport.From([], durationWarningFactor: 0).ToJson(HarnessExit.Incomplete, "its legs were still running", records, run: RunId.New(), attempt: 1) + "\n");

        using (var log = new RunLog(harness.FileSystem, harness.Output, new ManualClock(DateTimeOffset.UnixEpoch), "build", watch: null))
        {
            log.Began(RunId.New(), records);
            log.Ended(new LegEntry { Leg = "linux", Verdict = LegVerdict.Passed });
        }

        Assert.Equal(["linux"], LegStepRunner.CutAccountOf(harness.FileSystem, layout, run)!.Account.Legs!.Select(leg => leg.Leg));

        File.AppendAllText(RunLog.FileOf(records), "{\"kind\":\"nothing\"}\n");

        Assert.Null(LegStepRunner.CutAccountOf(harness.FileSystem, layout, run));
    }

    /// <summary>
    /// A ledger whose line holds no digest's shape is no account of a cut attempt: a digest that says it left out what its
    /// counts and what it holds do not make is refused by the digest's own reader, so nothing of the attempt is read from
    /// it - its counts are never taken as they stand - and the engine closes the attempt as it closes one that kept no
    /// record of its own.
    /// </summary>
    [Fact]
    public async Task ALedgerWhoseDigestDoesNotRead_IsNoAccountOfTheCutAttempt()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var layout = await LayoutAsync(harness, repository);
        var directory = layout.InstanceDirectory("checks", agent: null);
        var report = LedgerReport.From(
            [new LegEntry { Leg = "linux", Verdict = LegVerdict.Failed, Digest = ResultDigest.Of([new Diagnostic("gcc", "error", null, "x undeclared")], [], []) }],
            durationWarningFactor: 0);
        var document = JsonNode.Parse(report.ToJson(cancelled: false, unfinished: [], attempt: 1))!;

        // Said to have left out five diagnostics: what only a release up to 0.7.2 wrote.
        document["legs"]![0]!["digest"]!["leftOut"] = new JsonObject { ["diagnostics"] = 5 };
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, OrchestratorLayout.StepLedgerFileName), document.ToJsonString() + "\n");

        Assert.Null(LegStepRunner.CutAccountOf(harness.FileSystem, layout, Run(new WorkflowStep { Name = "checks", Type = "build" }, repository.Path)));
    }

    /// <summary>
    /// A ledger whose line says a choice of its tests that cannot be is an account of the cut attempt all the same, that
    /// leg read as one the harness failed: never dropped, so the attempt is never closed as one that kept no record.
    /// </summary>
    [Fact]
    public async Task ALedgerWhoseLineSaysAChoiceThatCannotBe_IsAnAccount_ThatLegPoisoned()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var layout = await LayoutAsync(harness, repository);
        var directory = layout.InstanceDirectory("checks", agent: null);
        var unit = new DssHarness.Core.Testing.Affected.AffectedUnit("Shop.CartTests", DssHarness.Core.Testing.Affected.AffectedSources.Named, [], [], []);
        var report = LedgerReport.From(
            [new LegEntry { Leg = "linux", Verdict = LegVerdict.Passed, Affected = new("linux", 1, [unit, unit], [], false) }],
            durationWarningFactor: 0);

        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, OrchestratorLayout.StepLedgerFileName), report.ToJson(cancelled: false, unfinished: [], attempt: 1) + "\n");

        var cut = LegStepRunner.CutAccountOf(harness.FileSystem, layout, Run(new WorkflowStep { Name = "checks", Type = "test" }, repository.Path));

        Assert.Equal(["linux poisoned"], cut!.Account.Legs!.Select(leg => $"{leg.Leg} {leg.Verdict}"));
    }

    /// <summary>
    /// The logs a step keeps are its last attempt's alone, each found and kept as its phase's log is named - a runner's
    /// step whose name holds a character a path cannot carry among them - and an attempt whose legs all passed keeps none,
    /// whatever the attempt before it kept. When each of its lines was written is kept with a log that has it, and a log that
    /// has none is kept all the same.
    /// </summary>
    [Fact]
    public async Task TheKeptLogs_AreTheLastAttemptsAlone_NamedAsTheirPhasesLogsAre()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var (layout, _) = await AgentAsync(harness, repository);
        var file = repository.Combine("native.step (2-2).log");
        File.WriteAllText(file, "the second line failed\n");

        using (var stamps = File.Create(PhaseLogs.ClockOf(file)))
        {
            PhaseClock.Write(stamps, end: 23, made: TimeSpan.FromTicks(4242));
        }

        var unstamped = repository.Combine("native.step (1-2).log");
        File.WriteAllText(unstamped, "the first line failed\n");
        var red = new FakeLegs
        {
            Answer = Result(
                [new LegEntry { Leg = "native", Verdict = LegVerdict.Failed, TailPhase = "step (2/2)", LogTail = ["the second line failed"], Logs = [new PhaseLogFile("step (2-2)", file)] },
                    new LegEntry { Leg = "other", Verdict = LegVerdict.Failed, TailPhase = "step (1/2)", LogTail = ["the first line failed"], Logs = [new PhaseLogFile("step (1-2)", unstamped)] }],
                HarnessExit.CommandFailed,
                "a leg failed"),
        };
        var step = new WorkflowStep { Name = "shape", Type = "build", In = "make" };
        var kept = Path.Combine(layout.InstanceDirectory("shape", "a1"), OrchestratorLayout.StepLogsDirectoryName);

        var failed = await new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, red, new TestIsolation(), harness.GraphSyncs)
            .RunAsync(Run(step, repository.Path, worksIn: "a1"), Token);

        Assert.Equal("step (2/2)", failed.Output!["red"]![0]!["phase"]!.GetValue<string>());
        Assert.Equal(["native.step (2-2).clock", "native.step (2-2).log", "other.step (1-2).log"], Directory.EnumerateFiles(kept).Select(Path.GetFileName).Order(StringComparer.Ordinal));

        using (var clock = PhaseClock.Open(harness.FileSystem, PhaseLogs.ClockOf(Path.Combine(kept, "native.step (2-2).log")), TimeProvider.System))
        {
            Assert.Equal(4242, clock.StampOf(0)?.Ticks);
        }

        Assert.Equal("the second line failed\n", File.ReadAllText(Path.Combine(kept, "native.step (2-2).log")));

        var passed = await new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, new FakeLegs(), new TestIsolation(), harness.GraphSyncs)
            .RunAsync(Run(step, repository.Path, worksIn: "a1"), Token);

        Assert.True(passed.Passed, passed.Error);
        Assert.False(Directory.Exists(kept));
    }

    /// <summary>
    /// A workflow's run step, run by the tool's own registrations as run-orchestrator runs it: its leg works in a copy of
    /// its own and the step's record says the tree was let go once the copy was made; its output answers the leg's verdict
    /// and the isolation its leg's work was held to, and its ledger is kept beside it. Isolation is not its subject, so
    /// its legs are asked none (<see cref="TestIsolation"/>) - which no configuration can ask of a leg step, and so no CLI
    /// a test starts - and nothing of the account's is written: no record of what a launch's work writes, no lock of a
    /// place.
    /// </summary>
    [Fact]
    public async Task ARunOfAWorkflow_RunsItsLegStep_AndRecordsTheTreeLetGo()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: true, workflow: "flow"));
        TestAdvice.WriteWorkflow(repository, "flow", """
            name: flow
            steps:
              - name: probe
                type: run
                runner: probe
            """);
        var said = new StringWriter();
        var told = new StringWriter();
        var host = new DssHarnessHost((asked, operation) => TestRegistrations.Of(asked, operation, output: _ => new Core.Output.ConsoleHarnessOutput(said, told, verbose: false))
            .Replace(ServiceDescriptor.Singleton<IAgentIsolation>(new TestIsolation()))
            .BuildServiceProvider());
        var session = host.Begin(new SessionOptions { Command = FlowService.RunCommand, Directory = repository.Path, Prompting = false, BeginsRun = true });
        CommandCompletion run;

        await using (session)
        {
            run = await session.RunAsync((scope, token) => scope.Use<IFlowService>().RunAsync(scope.Directory, "flow", run: "r1", inputs: null, json: false, cancellationToken: token), Token);
        }

        Assert.True(run.ExitCode == HarnessExit.Success, $"{run.ExitCode}: {said}{told}");

        var step = (await LayoutAsync(harness, repository)).InstanceDirectory("probe", agent: null);
        var record = JsonNode.Parse(File.ReadAllText(Path.Combine(step, OrchestratorLayout.StepRecordFileName)))!;
        var output = JsonNode.Parse(File.ReadAllText(Path.Combine(step, OrchestratorLayout.StepOutputFileName)))!;
        var ledger = JsonNode.Parse(File.ReadAllText(Path.Combine(step, OrchestratorLayout.StepLedgerFileName)))!;

        Assert.Equal("Done", record["state"]!.GetValue<string>());
        Assert.True(record["copied"]!.GetValue<bool>());
        Assert.Equal("""[{"leg":"native","verdict":"passed"}]""", output["verdicts"]!.ToJsonString());
        Assert.Equal($$"""{"mode":"required","none":"{{TestIsolation.NotAsked}}"}""", output["isolation"]!.ToJsonString());
        Assert.Equal("passed", ledger["legs"]![0]!["verdict"]!.GetValue<string>());
    }

    /// <summary>
    /// Where this machine has no isolation, a leg step under required runs no leg - refused 14, why, then the remedy - and
    /// under preferred runs them, answering the isolation it ran under. Each leg's own is asked of the tree it works in, its
    /// records written, and a sweep's of the workers it makes beside them.
    /// </summary>
    [Fact]
    public async Task WithNoIsolation_ALegStepIsRefusedUnderRequired_AndRunsSayingItUnderPreferred()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var legs = new FakeLegs();
        var none = TestIsolation.UnavailableToExecutions("bubblewrap is not here", "install it");
        var step = new WorkflowStep { Name = "checks", Type = "build" };

        var refused = await new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, none, harness.GraphSyncs)
            .RunAsync(Run(step, repository.Path), Token);

        Assert.Equal(
            (false, HarnessExit.ToolMissing, "'checks' is refused: agentPolicy.isolation is \"required\" and bubblewrap is not here, so nothing the agents wrote is built, tested or run here; install it. Nothing was run."),
            (refused.Passed, refused.Exit, refused.Error));
        Assert.Empty(legs.Asked);
        Assert.Equal(IsolatedExecution.Legs, Assert.Single(none.Executions).Kind);
        Assert.Equal([repository.Path], none.Executions[0].WritableRoots);

        var (preferring, preferred) = await RepositoryAsync(Config(localCopy: false, isolation: "preferred"));
        var ran = await new BuildStepRunner(preferring.ContextLoader, preferring.Platform, preferring.OrchestrationStore, preferring.FileSystem, preferring.Output, preferring.ChildSessions, legs, none, preferring.GraphSyncs)
            .RunAsync(Run(step, preferred.Path), Token);

        Assert.True(ran.Passed, ran.Error);
        Assert.Equal("""{"mode":"preferred","none":"bubblewrap is not here"}""", ran.Output!["isolation"]!.ToJsonString());

        var sweeping = new TestIsolation();
        _ = await new SweepStepRunner(preferring.ContextLoader, preferring.Platform, preferring.OrchestrationStore, preferring.FileSystem, preferring.Output, preferring.ChildSessions, legs, sweeping, preferring.WorktreeService, preferring.GraphSyncs)
            .RunAsync(Run(new WorkflowStep { Name = "arms", Type = "check-mutations" }, preferred.Path), Token);
        var copy = Path.Combine(preferred.Path, HarnessLayout.LegsDirectoryName, "a-copy");
        var actionBuild = Path.Combine(copy, HarnessLayout.ActionBuildRelative("probe", "r9", "native"));
        _ = await legs.Asked[^1].Isolation!.ForLegAsync(copy, [], [], Token);
        _ = await legs.Asked[^2].Isolation!.ForLegAsync(copy, [], [], Token);

        Assert.Equal([copy, Path.Combine(copy, HarnessLayout.MutationsDirectoryName)], sweeping.Executions[^1].WritableRoots);
        Assert.Equal([preferred.Path, copy], sweeping.Executions[^1].Trees.Skip(sweeping.Executions[^1].Trees.Count - 2));
        Assert.Equal([copy], none.Executions[^1].WritableRoots);

        // What the leg's work says it writes in the tree's configuration directory - an action's build directory for the
        // run - is written beside the tree, and beside a sweep's workers.
        _ = await legs.Asked[^1].Isolation!.ForLegAsync(copy, [actionBuild], [], Token);
        _ = await legs.Asked[^2].Isolation!.ForLegAsync(copy, [actionBuild], [], Token);

        Assert.Equal([copy, Path.Combine(copy, HarnessLayout.MutationsDirectoryName), actionBuild], sweeping.Executions[^1].WritableRoots);
        Assert.Equal([copy, actionBuild], none.Executions[^1].WritableRoots);
    }

    /// <summary>
    /// A step whose in names an agent the run made none for is the engine's fault (70), and one whose agent has no live
    /// record naming a worktree - none, or deleted - is refused (13): neither runs a leg.
    /// </summary>
    [Fact]
    public async Task AStepWorkingInNoWorktree_RunsNothing()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var legs = new FakeLegs();
        var runner = new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs);
        var step = new WorkflowStep { Name = "checks", Type = "build", In = "make" };

        var unmade = await runner.RunAsync(Run(step, repository.Path).ByKey(), Token);

        Assert.Equal(HarnessExit.InternalError, unmade.Exit);
        Assert.Equal("'checks' works in the agent 'make' makes, and the run has made none for it", unmade.Error);

        var none = await runner.RunAsync(Run(step, repository.Path, worksIn: "a7").ByKey(), Token);

        Assert.Equal(HarnessExit.Refused, none.Exit);
        Assert.Equal("'checks' works in agent 'a7' of 'r1', which has no worktree for its legs to run in. Nothing was run.", none.Error);
        Assert.Empty(legs.Asked);
    }

    /// <summary>
    /// A leg step whose agent's worktree is reached through a link - one put at the tree's own name during the run - works in
    /// it in no way: the step ends refused (13), naming the link and where it leads, no leg asked, and what the link leads
    /// to as it was (<see cref="AgentWorktrees.WorkedIn"/>). Red where the step finds its tree past the link.
    /// </summary>
    [Fact]
    public async Task ALegStepInAnAgentsWorktreeReachedThroughALink_EndsRefused_NoLegAsked()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        using var elsewhere = new TempDirectory();
        var (_, worktree) = await AgentAsync(harness, repository);
        var target = elsewhere.Combine("tree");
        Directory.Move(worktree, target);
        var work = Path.Combine(target, "work.txt");
        File.WriteAllText(work, "a week of work\n");
        TestLinks.DirectoryLink(worktree, target);
        var legs = new FakeLegs();
        var runner = new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs);
        var step = new WorkflowStep { Name = "checks", Type = "build", In = "make" };

        var raised = await Assert.ThrowsAsync<HarnessException>(() => runner.RunAsync(Run(step, repository.Path, worksIn: "a1"), Token));
        var ended = FlowStepResult.Raised(raised);

        Assert.Equal(
            (HarnessExit.Refused,
                $"No step works in or reads the worktree of agent 'a1' of 'r1', '{worktree}': it is a link to '{harness.FileSystem.ResolveLinks(worktree)}', "
                + "and a worktree is never reached through one. Nothing was run in it."),
            (ended.Exit, ended.Error));
        Assert.Empty(legs.Asked);
        Assert.Equal("a week of work\n", File.ReadAllText(work));
        TestLinks.RemoveDirectoryLink(worktree);
    }

    /// <summary>
    /// A run step hands its runner its inputs as the step's, each whose template read what an agent produced named so - as
    /// the run's definition says of the step it runs, a used workflow's step by its path among the flow - and the others the
    /// person's own: what read a reasoning step's output, or a used workflow's input filled from one, is an agent's; what
    /// read the run's input, a param or the run's name is not. A step no definition the run holds declares names every
    /// input, for nothing says what it read.
    /// </summary>
    [Fact]
    public async Task ARunStep_HandsItsRunnerWhichOfItsInputsAnAgentProduced_AsItsDefinitionReadsThem()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var legs = new FakeLegs();
        var runner = new RunStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs);
        var definition = WorkflowResolver.Resolve(
            WorkflowFileParser.Parse("workflows/flow/flow.yml", """
                name: flow
                inputs:
                  - name: area
                params:
                  - name: depth
                    default: '2'
                steps:
                  - name: plan
                    type: reason
                    agent: planner
                    prompt: prompts/plan.md
                    outputs: schemas/plan.json
                  - name: probe
                    type: run
                    runner: probe
                    inputs:
                      area: '{input.area}'
                      depth: 'at {param.depth} for {run.name}'
                      size: '{plan.size}'
                      either: '{input.area ?? plan.size}'
                  - name: part
                    use: ./part/part.yml
                    with:
                      planned: plan.size
                      named: "'fixed'"
                """),
            "flow",
            path => path == "flow/part/part.yml"
                ? "name: part\ninputs:\n  - name: planned\n    kind: value\n  - name: named\n    kind: value\nsteps:\n  - name: shape\n    type: run\n    runner: probe\n    inputs:\n      planned: '{input.planned}'\n      named: '{input.named}'\n"
                : null).Definition;

        WorkflowStep Filled(string name, params (string Key, string Value)[] inputs)
            => new() { Name = name, Type = "run", Runner = "probe", Inputs = inputs.ToDictionary(input => input.Key, input => input.Value, StringComparer.Ordinal) };

        var run = Run(Filled("probe", ("area", "src"), ("depth", "at 2 for r1"), ("size", "3"), ("either", "src")), repository.Path) with { Place = new FlowRunPlace(repository.Path, "r1", null, definition) };
        var used = Run(Filled("shape", ("planned", "3"), ("named", "fixed")), repository.Path, instance: "part.shape") with { Place = run.Place };
        var undeclared = Run(Filled("loose", ("area", "src")), repository.Path) with { Place = run.Place };

        foreach (var step in new[] { run, used, undeclared })
        {
            Assert.True((await runner.RunAsync(step, Token)).Passed);
        }

        Assert.Equal(
            ["Step: size, either", "Step: planned", "Step: area"],
            legs.Asked.Cast<RunnerLegsRequest>().Select(asked => $"{asked.Inputs.By}: {string.Join(", ", asked.Inputs.AgentMade)}"));
    }

    /// <summary>
    /// A run step whose values an agent produced hands its runner the place tables an agent's own <c>run_runner</c> call is
    /// held to (AgentValuePlaces, on AgentStepGround.OfAgentValues), in the tree its legs run in - inside the tree is not
    /// enough: a protected path written, a read <c>agentPolicy.restrictions</c> refuses and a credential slot are refused in
    /// the policy's own words, a plain file read or written is not; a step none of whose values an agent produced gives none
    /// to judge.
    /// </summary>
    [Fact]
    public async Task ARunStepsAgentMadeValues_AreHeldToThePlaceTablesAnAgentsCallIs_InTheTreeItsLegsRunIn()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false, restriction: "Read(private/**)"));
        var legs = new FakeLegs();
        var runner = new RunStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs);

        foreach (var step in new WorkflowStep[]
        {
            new() { Name = "made", Type = "run", Runner = "probe", Inputs = new Dictionary<string, string> { ["report"] = "out/report.json" } },
            new() { Name = "plain", Type = "run", Runner = "probe" },
        })
        {
            Assert.True((await runner.RunAsync(Run(step, repository.Path), Token)).Passed);
        }

        var (made, plain) = (legs.Asked.Cast<RunnerLegsRequest>().First(), legs.Asked.Cast<RunnerLegsRequest>().Last());
        Func<string, PathAccess, string?> places = made.Inputs.PlaceRefusal;

        Assert.Equal(
            [
                $"'{Path.Combine(repository.Path, "package.json")}' is denied by Write(package.json), a protected path: one this tool guards besides those Claude Code does, refused on every client",
                null,
                $"'{Path.Combine(repository.Path, "private", "plan.md")}' is denied by Read(private/**), a restriction of agentPolicy.restrictions",
                $"'{Path.Combine(repository.Path, ".harness-config", "runner", ".secrets", "key")}' is a credential slot of this tool: no file tool of an agent reads or writes one",
                null,
            ],
            new[]
            {
                places("package.json", PathAccess.Write),
                places("package.json", PathAccess.Read),
                places("private/plan.md", PathAccess.Read),
                places(".harness-config/runner/.secrets/key", PathAccess.Read),
                places("out/report.json", PathAccess.Write),
            });
        Assert.Equal(["report"], made.Inputs.AgentMade);
        Assert.Empty(plain.Inputs.AgentMade);
    }

    /// <summary>
    /// Each leg step asks its command's use case what its keys say, in the tree it works in: the legs it names, or none
    /// for every leg; whether a build, a test or a run that builds keeps going past the units its builds fail; a test's
    /// filter, exclusions, labels and skipBuild; a run's runner, inputs and - for a run that writes the tree, by its runner
    /// or a run check's - in place; a sweep's arms, or none for every arm, and pending.
    /// </summary>
    [Fact]
    public async Task EachLegStep_AsksItsUseCase_WhatItsKeysSay()
    {
        var config = Config(localCopy: false);
        config.PredefinedRunners["tidy"] = new RunnerConfig { WritesTree = true, Phases = [new RunnerPhase { Name = "fix", Command = ["dotnet", "--version"] }] };
        var (harness, repository) = await RepositoryAsync(config);
        var legs = new FakeLegs();
        IFlowStepTypeRunner[] runners =
        [
            new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs),
            new TestStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs, harness.ItemAffected, legs, harness.RedProof),
            new RunStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs),
            new SweepStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.WorktreeService, harness.GraphSyncs),
        ];
        WorkflowStep[] steps =
        [
            new() { Name = "build", Type = "build" },
            new() { Name = "test", Type = "test", Legs = ["native"], Filter = new FlowList(["fast", "smoke"], Expression: null), Exclude = ["slow"], Labels = ["unit"], SkipBuild = true },
            new() { Name = "run", Type = "run", Runner = "probe", Inputs = new Dictionary<string, string> { ["target"] = "all" }, KeepGoing = true },
            new() { Name = "tidy", Type = "run", Runner = "TIDY" },
            new() { Name = "build past", Type = "build", KeepGoing = true },
            new() { Name = "test past", Type = "test", KeepGoing = true },
            new() { Name = "split", Type = "test", Shards = 4 },
            new() { Name = "one", Type = "test", Shards = 1 },
            new() { Name = "sweep", Type = "check-mutations" },
            new() { Name = "pending", Type = "check-mutations", Arms = new FlowList(["A-ONE"], Expression: null), Pending = true },
        ];

        foreach (var step in steps)
        {
            var result = await runners.Single(runner => runner.Type == step.Type).RunAsync(Run(step, repository.Path) with { Processes = 3 }, Token);
            Assert.True(result.Passed, result.Error);
        }

        // The processes a step took are its shards' alone: a step that is not split says no count of them.
        Assert.Collection(
            legs.Asked,
            asked => Assert.Equal(new BuildLegsRequest { Directory = repository.Path, Watch = asked.Watch, WaitsForLocks = true, Isolation = asked.Isolation }, asked),
            asked => Assert.Equivalent(
                new TestLegsRequest { Directory = repository.Path, LegNames = ["native"], Filters = ["fast", "smoke"], Excludes = ["slow"], Labels = ["unit"], SkipBuild = true, Watch = asked.Watch, WaitsForLocks = true, Isolation = asked.Isolation },
                asked,
                strict: true),
            asked => Assert.Equivalent(
                new RunnerLegsRequest { Directory = repository.Path, Runner = "probe", Inputs = ActionKit.GivenBy(InputsGivenBy.Step, new Dictionary<string, string> { ["target"] = "all" }, "target"), KeepGoing = true, Watch = asked.Watch, WaitsForLocks = true, Isolation = asked.Isolation },
                (RunnerLegsRequest)asked with { WritesTheTree = null },
                strict: true),
            asked => Assert.Equivalent(new RunnerLegsRequest { Directory = repository.Path, Runner = "TIDY", Inputs = ActionKit.GivenBy(InputsGivenBy.Step, new Dictionary<string, string>()), Watch = asked.Watch, WaitsForLocks = true, Isolation = asked.Isolation }, (RunnerLegsRequest)asked with { WritesTheTree = null }, strict: true),
            asked => Assert.Equal(new BuildLegsRequest { Directory = repository.Path, KeepGoing = true, Watch = asked.Watch, WaitsForLocks = true, Isolation = asked.Isolation }, asked),
            asked => Assert.Equivalent(new TestLegsRequest { Directory = repository.Path, KeepGoing = true, Watch = asked.Watch, WaitsForLocks = true, Isolation = asked.Isolation }, asked, strict: true),
            asked => Assert.Equivalent(new TestLegsRequest { Directory = repository.Path, Split = new ShardSplit(4), ShardsAtOnce = 3, Watch = asked.Watch, WaitsForLocks = true, Isolation = asked.Isolation }, asked, strict: true),
            asked => Assert.Equivalent(new TestLegsRequest { Directory = repository.Path, Watch = asked.Watch, WaitsForLocks = true, Isolation = asked.Isolation }, asked, strict: true),
            asked => Assert.Equal(new MutationLegsRequest { Directory = repository.Path, Watch = asked.Watch, WaitsForLocks = true, Isolation = asked.Isolation }, asked),
            asked => Assert.Equivalent(new MutationLegsRequest { Directory = repository.Path, ArmNames = ["A-ONE"], Pending = true, Watch = asked.Watch, WaitsForLocks = true, Isolation = asked.Isolation }, asked, strict: true));
        Assert.All(legs.Asked, asked => Assert.NotNull(asked.Watch));
        Assert.All(legs.Asked, asked => Assert.NotNull(asked.Isolation));

        // Whether a run step's runner writes the tree is the runner service's to say, by the declaration its legs run with;
        // the step's rule is what it asks: a writer the run read as one - whose claim holds write on the tree - is let, in the
        // tree itself; one the run read as writing nothing, whose claim holds none, is refused.
        var (probe, tidy) = (legs.Asked.OfType<RunnerLegsRequest>().First(), legs.Asked.OfType<RunnerLegsRequest>().Last());

        Assert.Null(tidy.WritesTheTree!("the runner 'TIDY'"));
        Assert.Equal(
            "the runner 'probe' writes the tree (writesTree) as the tree its legs run in declares it, and the run read it as one that "
                + "does not, so 'run' holds no write on the tree. Nothing was run.",
            probe.WritesTheTree!("the runner 'probe'"));
    }

    /// <summary>
    /// Every leg step asks its legs at its run's priority, as the run's workflow declares it - a build's, a test's, a
    /// run's and a sweep's alike - so every unit of the run is charged against its tenant's share by the one priority;
    /// a workflow that declares none asks at 1, and a step inside a use that governs itself asks at the priority the
    /// used workflow declares.
    /// </summary>
    [Fact]
    public async Task EachLegStep_AsksItsLegsAtItsRunsPriority()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var legs = new FakeLegs();
        IFlowStepTypeRunner[] runners =
        [
            new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs),
            new TestStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs, harness.ItemAffected, legs, harness.RedProof),
            new RunStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs),
            new SweepStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.WorktreeService, harness.GraphSyncs),
        ];
        var urgent = new FlowRunPlace(repository.Path, "r1", null, Flow with { Priority = 3 });
        var governing = new WorkflowStep
        {
            Name = "items",
            Steps = [.. runners.Select(StepOf)],
            Use = new FlowUse("./pipeline/pipeline.yml", "flow/pipeline", "fingerprint", [], [], [], null, [], new FlowUseOwn(Priority: 7)),
        };
        var governed = new FlowRunPlace(repository.Path, "r1", null, Flow with { Priority = 3, Steps = [governing] });

        foreach (var runner in runners)
        {
            var step = StepOf(runner);
            var declared = await runner.RunAsync(Run(step, repository.Path, instance: $"{runner.Type}-urgent") with { Place = urgent }, Token);
            var undeclared = await runner.RunAsync(Run(step, repository.Path, instance: $"{runner.Type}-plain"), Token);
            var used = await runner.RunAsync(Run(step, repository.Path, instance: $"{runner.Type}-used") with { Place = governed, Declared = governed.Definition.PlaceOf($"items.{runner.Type}") }, Token);

            Assert.True(declared.Passed, declared.Error);
            Assert.True(undeclared.Passed, undeclared.Error);
            Assert.True(used.Passed, used.Error);
        }

        Assert.Equal(
            [("build", 3), ("build", 1), ("build", 7), ("test", 3), ("test", 1), ("test", 7), ("run", 3), ("run", 1), ("run", 7), ("check-mutations", 3), ("check-mutations", 1), ("check-mutations", 7)],
            legs.Asked.Select(asked => (asked switch { BuildLegsRequest => "build", TestLegsRequest => "test", RunnerLegsRequest => "run", _ => "check-mutations" }, asked.Priority)));

        static WorkflowStep StepOf(IFlowStepTypeRunner runner) => new() { Name = runner.Type, Type = runner.Type, Runner = runner.Type == "run" ? "probe" : null };
    }

    /// <summary>
    /// A test step that says <c>shards: auto</c> splits its legs' tests into as many shards as the processes it counts
    /// against: the run's, or those of the use that governs it; into one where nothing says how many, and never past the most.
    /// </summary>
    [Theory]
    [InlineData(null, null, null)]
    [InlineData(6, null, 6)]
    [InlineData(6, 3, 3)]
    [InlineData(100, null, ShardDealer.Most)]
    public async Task ATestStepOfAutomaticShards_SplitsIntoAsManyAsItMayRunAtOnce(int? run, int? use, int? shards)
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var legs = new FakeLegs();
        var runner = new TestStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs, harness.ItemAffected, legs, harness.RedProof);
        var step = new WorkflowStep { Name = "suite", Type = "test", ShardsAuto = true };
        var items = new WorkflowStep
        {
            Name = "items",
            Steps = [step],
            Use = new FlowUse("./pipeline/pipeline.yml", "flow/pipeline", "fingerprint", [], [], [], null, [], new FlowUseOwn(MaxParallelProcesses: use)),
        };
        var place = new FlowRunPlace(repository.Path, "r1", null, Flow with { MaxParallelProcesses = run, Steps = [items] });

        var result = await runner.RunAsync(Run(step, repository.Path) with { Place = place, Declared = place.Definition.PlaceOf("items.suite") }, Token);

        Assert.True(result.Passed, result.Error);
        Assert.Equal(shards is { } count ? new ShardSplit(count) : null, Assert.IsType<TestLegsRequest>(Assert.Single(legs.Asked)).Split);
    }

    /// <summary>
    /// A sweep that names a commit in <c>base</c> runs on a copy of that commit - made and taken away under the main
    /// tree's lock, so other items' folds never move the bytes under it - and <c>item</c> is the newest commit the
    /// run's ledger attributes to the item the step is one of. Its arms it takes from what the engine read where it
    /// started, pending as it says, and an item whose ledger holds no commit is refused, nothing swept.
    /// </summary>
    [Fact]
    public async Task ASweepThatNamesACommit_RunsItsArmsPendingOnACopyOfIt_TakenAwayAfter()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        OrchestrationKit.Write(repository.Path, "src/rate.cs", "the rate\n");
        await harness.CommitAllAsync(repository.Path, "the item's fold", Token);
        var commit = (await harness.GitClient.ResolveCommitAsync(repository.Path, "HEAD", Token))!;
        var layout = OrchestratorLayout.Of(new HarnessLayout(repository.Path, repository.Path), "r1");

        harness.OrchestrationStore.UpdateFolds(
            layout,
            _ => new FlowFoldChange(
                Folds: [new FlowFoldEntry("f1", "rounds#1.items[0].fold", 1, "fold", "a1", FlowFoldEntry.Intended, DateTimeOffset.UtcNow, [new FlowFoldPath("src/rate.cs", "written", null)], [])],
                Commits: [new FlowCommitEntry("c1", "rounds#1.items[0].checkpoint", 1, FlowCommitEntry.Committed, null, [new FlowCommitPath("src/rate.cs", null)], ["f1"], DateTimeOffset.UtcNow, DateTimeOffset.UtcNow) { Sha = commit }]));

        string? copy = null;
        string? swept = null;
        FakeLegs? made = null;
        FakeLegs legs = new()
        {
            WhileItRuns = _ =>
            {
                copy = made!.Asked[^1].Directory;
                swept = File.ReadAllText(Path.Combine(copy!, "src", "rate.cs"));
            },
        };
        made = legs;
        var runner = new SweepStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.WorktreeService, harness.GraphSyncs);

        var byItem = await runner.RunAsync(
            Run(
                new WorkflowStep { Name = "item-arms", Type = "check-mutations", Base = SweepStepRunner.ItemBase, Pending = true, Arms = new FlowList([], Expression: "implement.latest.arms") },
                repository.Path,
                read: new Dictionary<string, FlowValue> { ["arms"] = FlowValue.Of(new JsonArray("A-ONE")) },
                instance: "rounds#1.items[0].item-arms"),
            Token);

        Assert.True(byItem.Passed, byItem.Error);
        PathAssert.Same(Path.Combine(layout.TempDirectory, SweepStepRunner.CopyPrefix + OrchestratorLayout.StepDirectoryName("rounds#1.items[0].item-arms")), copy!);
        Assert.Equal("the rate\n", swept);
        Assert.False(Directory.Exists(copy), $"{copy} was left behind");
        Assert.Empty(CopiesIn(repository.Path));
        Assert.Equal(new JsonObject { ["path"] = copy, ["left"] = null }.ToJsonString(), byItem.Output!["copy"]!.ToJsonString());
        Assert.Equivalent(
            new MutationLegsRequest { Directory = copy!, ArmNames = ["A-ONE"], Pending = true, Watch = legs.Asked[0].Watch, WaitsForLocks = true, Isolation = legs.Asked[0].Isolation },
            legs.Asked[0],
            strict: true);

        // A base naming a commit outright sweeps a copy of that commit.
        legs.Asked.Clear();
        _ = await runner.RunAsync(
            Run(new WorkflowStep { Name = "sweep", Type = "check-mutations", Base = commit }, repository.Path, instance: "rounds#1.items[0].item-arms"),
            Token);

        Assert.NotEqual(repository.Path, legs.Asked[0].Directory);

        // An item whose ledger holds no commit is refused, nothing swept - the run's records and the step naming their
        // instances by keys, the refusal by their spellings. The ledger is written from nothing: no change of one takes
        // back a commit made.
        var ids = new FlowInstanceTree(keyed: true);
        var spelt = harness.OrchestrationStore.ReadFolds(layout)!;
        File.Delete(layout.FoldsFile);
        harness.OrchestrationStore.UpdateFolds(
            layout,
            _ => new FlowFoldChange(
                Folds: [.. spelt.Folds.Select(fold => fold with { Instance = ids.Named("rounds#1.items[0].fold") })],
                Commits: [.. spelt.Commits.Select(taken => taken with { Instance = ids.Named("rounds#1.items[0].checkpoint") })]));
        var none = await runner.RunAsync(
            Run(new WorkflowStep { Name = "sweep", Type = "check-mutations", Base = SweepStepRunner.ItemBase }, repository.Path, instance: "rounds#2.items[0].item-arms").ByKey(ids),
            Token);

        Assert.False(none.Passed);
        Assert.Equal(HarnessExit.Refused, none.Exit);
        Assert.Equal("'rounds#2.items[0].item-arms' sweeps the arms of the item's own newest commit, and the run's ledger holds no commit of item 'rounds#2.items[0]' that was made. Nothing was swept.", none.Error);
        Assert.Single(legs.Asked);

        // A base that names nothing as the step starts - a template whose value was blank - is refused, never read as no
        // base and swept on the main tree.
        var blank = await runner.RunAsync(
            Run(new WorkflowStep { Name = "sweep", Type = "check-mutations", Base = " " }, repository.Path, instance: "rounds#1.items[0].item-arms").ByKey(),
            Token);

        Assert.False(blank.Passed);
        Assert.Equal(HarnessExit.Refused, blank.Exit);
        Assert.Equal("'rounds#1.items[0].item-arms' sweeps a copy of the commit its base names, and its base named none as it started: it was blank. Nothing was swept.", blank.Error);
        Assert.Single(legs.Asked);
    }

    /// <summary>
    /// The item's own newest commit is the newest the ledger holds as made: of two commits of the item the later one -
    /// a rearm's refold, never the first checkpoint - whatever another item committed after it, and never a set still
    /// staged or one git refused, which names no commit. So it is of the instance that does the item's work again, its
    /// group opened anew: the commit that instance's fold made is the item's newest, swept by either instance; and one
    /// that may be doing another's again takes the newest of all it may be, which holds its own.
    /// </summary>
    [Fact]
    public async Task ASweepOfTheItemsOwnCommit_TakesItsNewestMadeCommit_NoOtherItemsAndNoneUnmade()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var layout = OrchestratorLayout.Of(new HarnessLayout(repository.Path, repository.Path), "r1");
        var shas = new List<string>();

        foreach (var text in new[] { "first\n", "refold\n", "another item\n", "again\n" })
        {
            OrchestrationKit.Write(repository.Path, "src/rate.cs", text);
            await harness.CommitAllAsync(repository.Path, text.Trim(), Token);
            shas.Add((await harness.GitClient.ResolveCommitAsync(repository.Path, "HEAD", Token))!);
        }

        var at = DateTimeOffset.UtcNow;
        harness.OrchestrationStore.UpdateFolds(
            layout,
            _ => new FlowFoldChange(
                Folds:
                [
                    new FlowFoldEntry("f1", "rounds#1.items[0].fold", 1, "fold", "a1", FlowFoldEntry.Intended, at, [new FlowFoldPath("src/rate.cs", "written", null)], []),
                    new FlowFoldEntry("f2", "rounds#1.items[0].rearm#1.rearm-fold", 1, "fold", "a1", FlowFoldEntry.Intended, at, [new FlowFoldPath("src/rate.cs", "written", null)], []),
                    new FlowFoldEntry("f3", "rounds#1.items[1].fold", 1, "fold", "a2", FlowFoldEntry.Intended, at, [new FlowFoldPath("src/rate.cs", "written", null)], []),
                    new FlowFoldEntry("f4", "rounds#1.items[0].fix#1.revise.refold", 1, "fold", "a1", FlowFoldEntry.Intended, at, [new FlowFoldPath("src/rate.cs", "written", null)], []),
                    new FlowFoldEntry("f5", "rounds#1.items[0].fix#2.revise.refold", 1, "fold", "a1", FlowFoldEntry.Intended, at, [new FlowFoldPath("src/rate.cs", "written", null)], []),
                ],
                Commits:
                [
                    new FlowCommitEntry("c1", "rounds#1.items[0].checkpoint", 1, FlowCommitEntry.Committed, null, [new FlowCommitPath("src/rate.cs", null)], ["f1"], at, at) { Sha = shas[0] },
                    new FlowCommitEntry("c2", "rounds#1.items[0].rearm#1.rearm-checkpoint", 1, FlowCommitEntry.Committed, null, [new FlowCommitPath("src/rate.cs", null)], ["f2"], at, at) { Sha = shas[1] },
                    new FlowCommitEntry("c3", "rounds#1.items[1].checkpoint", 1, FlowCommitEntry.Committed, null, [new FlowCommitPath("src/rate.cs", null)], ["f3"], at, at) { Sha = shas[2] },
                    new FlowCommitEntry("c4", "rounds#1.items[0].fix#1.revise.recheckpoint", 1, FlowCommitEntry.Unstaged, null, [new FlowCommitPath("src/rate.cs", null)], ["f4"], at, at),
                    new FlowCommitEntry("c5", "rounds#1.items[0].fix#2.revise.recheckpoint", 1, FlowCommitEntry.Staged, null, [new FlowCommitPath("src/rate.cs", null)], ["f5"], at),
                ]));

        // The group is opened again: its first item does the first one's work again, and the other may be doing the second's.
        harness.OrchestrationStore.WriteFlow(
            layout,
            new FlowFile(
                2,
                "r1",
                "flow",
                "digest",
                new Dictionary<string, string>(),
                nameof(FlowRunStatus.Running),
                new FlowBudgetRecord(0, 0, 0),
                0,
                [
                    ItemSteps.Group("rounds#1.items[0]", "one"),
                    ItemSteps.Group("rounds#1.items[1]", "two"),
                    ItemSteps.Working("rounds#1.items[1].implement", "a2") with { StartedAt = at },
                    new FlowStepRecord("rounds#1.items+2", "rounds.items", Group: true, nameof(FlowInstanceState.Running), 1, 2, [], [], InPlaceOf: "rounds#1.items"),
                    ItemSteps.Group("rounds#1.items+2[0]", "one", carriesOn: "rounds#1.items[0]"),
                    ItemSteps.Group("rounds#1.items+2[1]", "three"),
                ],
                [],
                at));

        string? swept = null;
        FakeLegs? made = null;
        var legs = new FakeLegs { WhileItRuns = _ => swept = File.ReadAllText(Path.Combine(made!.Asked[^1].Directory, "src", "rate.cs")) };
        made = legs;
        var runner = new SweepStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.WorktreeService, harness.GraphSyncs);

        async Task<string?> SweptAsync(string item)
        {
            var result = await runner.RunAsync(Run(new WorkflowStep { Name = "item-arms", Type = "check-mutations", Base = SweepStepRunner.ItemBase }, repository.Path, instance: $"{item}.rearm#1.item-arms"), Token);

            Assert.True(result.Passed, result.Error);
            return swept;
        }

        Assert.Equal("refold\n", await SweptAsync("rounds#1.items[0]"));
        Assert.Equal("refold\n", await SweptAsync("rounds#1.items+2[0]"));
        Assert.Equal("another item\n", await SweptAsync("rounds#1.items+2[1]"));

        // The instance that carries the item does its work again: its fold, committed, is the item's newest, whichever of
        // the item's instances sweeps.
        harness.OrchestrationStore.UpdateFolds(
            layout,
            _ => new FlowFoldChange(
                Folds: [new FlowFoldEntry("f6", "rounds#1.items+2[0].fold", 1, "fold", "a1", FlowFoldEntry.Intended, at, [new FlowFoldPath("src/rate.cs", "written", null)], [])],
                Commits: [new FlowCommitEntry("c6", "rounds#1.items+2[0].checkpoint", 1, FlowCommitEntry.Committed, null, [new FlowCommitPath("src/rate.cs", null)], ["f6"], at, at) { Sha = shas[3] }]));

        Assert.Equal("again\n", await SweptAsync("rounds#1.items+2[0]"));
        Assert.Equal("again\n", await SweptAsync("rounds#1.items[0]"));
        Assert.Equal("another item\n", await SweptAsync("rounds#1.items+2[1]"));
    }

    /// <summary>
    /// A copy an earlier attempt of the same sweep left at its path - its directory with git's record of it, a stop, a
    /// pause or a crash before it was taken away - is taken away before the copy is made again, and the sweep runs; and
    /// one a stop of the step cut off is taken away all the same, the stop's cancellation never reaching the removal:
    /// nothing is left, of the directory or of git's record.
    /// </summary>
    [Fact]
    public async Task ASweepsCopy_IsTakenAwayAfterAStop_AndOneAnEarlierAttemptLeft_IsTakenAwayFirst()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var commit = (await harness.GitClient.ResolveCommitAsync(repository.Path, "HEAD", Token))!;
        var layout = OrchestratorLayout.Of(new HarnessLayout(repository.Path, repository.Path), "r1");
        var path = layout.SweepCopy("rounds#1.items[0].item-arms");
        var step = new WorkflowStep { Name = "item-arms", Type = "check-mutations", Base = commit };

        // A copy an earlier attempt made and never took away, with what its sweep wrote in it.
        Assert.True((await harness.WorktreeService.CreateCopyAsync(repository.Path, path, commit, Token)).Succeeded);
        File.WriteAllText(Path.Combine(path, "left.txt"), "written by the attempt a crash ended\n");

        var legs = new FakeLegs();
        var runner = new SweepStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.WorktreeService, harness.GraphSyncs);
        var again = await runner.RunAsync(Run(step, repository.Path, instance: "rounds#1.items[0].item-arms"), Token);

        Assert.True(again.Passed, again.Error);
        PathAssert.Same(path, legs.Asked.Single().Directory);
        Assert.False(Directory.Exists(path), $"{path} was left behind");
        Assert.Empty(CopiesIn(repository.Path));

        // A stop while the legs run: the step is cancelled, and its copy goes all the same.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var stopped = new FakeLegs
        {
            WhileItRuns = _ =>
            {
                stop.Cancel();
                throw new OperationCanceledException(stop.Token);
            },
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new SweepStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, stopped, new TestIsolation(), harness.WorktreeService, harness.GraphSyncs)
            .RunAsync(Run(step, repository.Path, instance: "rounds#1.items[0].item-arms"), stop.Token));

        Assert.Single(stopped.Asked);
        Assert.False(Directory.Exists(path), $"{path} was left behind by the stop");
        Assert.Empty(CopiesIn(repository.Path));
    }

    /// <summary>A git that does not end as it makes a sweep's copy, which holds the main tree's lock meanwhile, is told with the copy's place, and ends with the step's stop. Red where the sweep makes its copy and says nothing.</summary>
    [Fact]
    public async Task AGitThatDoesNotEndMakingASweepsCopy_IsTold()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var commit = (await harness.GitClient.ResolveCommitAsync(repository.Path, "HEAD", Token))!;
        var step = new WorkflowStep { Name = "item-arms", Type = "check-mutations", Base = commit };
        var worktrees = NSubstitute.Substitute.For<DssHarness.Core.Worktrees.IWorktreeService>();
        _ = NSubstitute.SubstituteExtensions.Returns(
            worktrees.CreateCopyAsync(NSubstitute.Arg.Any<string>(), NSubstitute.Arg.Any<string>(), NSubstitute.Arg.Any<string>(), NSubstitute.Arg.Any<CancellationToken>()),
            call => NeverAsync(call.ArgAt<CancellationToken>(3)));
        var clock = new TimerClock();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var runner = new SweepStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, new FakeLegs(), new TestIsolation(), worktrees, harness.GraphSyncs, clock: clock);

        var sweeping = runner.RunAsync(Run(step, repository.Path, instance: "rounds#1.items[0].item-arms"), stop.Token);

        await TestWaits.UntilAsync(() => clock.Waiting > 0, Token, sweeping);
        clock.Advance(Core.Waiting.Waits.SaidEvery);
        await TestWaits.UntilAsync(() => clock.Waiting > 0, Token, sweeping);
        await stop.CancelAsync();
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sweeping);

        Assert.Contains("has waited 5m00s for git to make the copy '", harness.StandardOutput.ToString() + harness.StandardError, StringComparison.Ordinal);

        static async Task<DssHarness.Core.Worktrees.WorktreeOutcome> NeverAsync(CancellationToken stop)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, stop);
            throw new InvalidOperationException("it ended");
        }
    }

    /// <summary>
    /// What a sweep's legs left of its copy on hosts goes once the copy here is gone, asked by the copy's place; each copy
    /// there is said.
    /// </summary>
    [Fact]
    public async Task WhatASweepsCopyLeftOnHosts_GoesOnceTheCopyIsGone()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var commit = (await harness.GitClient.ResolveCommitAsync(repository.Path, "HEAD", Token))!;
        var step = new WorkflowStep { Name = "item-arms", Type = "check-mutations", Base = commit };
        var worktrees = NSubstitute.Substitute.For<DssHarness.Core.Worktrees.IWorktreeService>();
        var asked = new List<(string Directory, bool Stands)>();
        _ = NSubstitute.SubstituteExtensions.Returns(
            worktrees.CreateCopyAsync(NSubstitute.Arg.Any<string>(), NSubstitute.Arg.Any<string>(), NSubstitute.Arg.Any<string>(), NSubstitute.Arg.Any<CancellationToken>()),
            call => harness.WorktreeService.CreateCopyAsync(call.ArgAt<string>(0), call.ArgAt<string>(1), call.ArgAt<string>(2), call.ArgAt<CancellationToken>(3)));
        _ = NSubstitute.SubstituteExtensions.Returns(
            worktrees.RemoveCopyAsync(NSubstitute.Arg.Any<string>(), NSubstitute.Arg.Any<string>()),
            call => harness.WorktreeService.RemoveCopyAsync(call.ArgAt<string>(0), call.ArgAt<string>(1)));
        _ = NSubstitute.SubstituteExtensions.Returns(
            worktrees.RemoveCopiesOnHostsAsync(NSubstitute.Arg.Any<HarnessContext>(), NSubstitute.Arg.Any<string>(), NSubstitute.Arg.Any<Core.Worktrees.RemovalRecords>(), NSubstitute.Arg.Any<CancellationToken>()),
            call =>
            {
                asked.Add((call.ArgAt<string>(1), Directory.Exists(call.ArgAt<string>(1))));
                return Task.FromResult<IReadOnlyList<string>>(["ssh pi: removed its copy"]);
            });
        var legs = new FakeLegs();
        var runner = new SweepStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), worktrees, harness.GraphSyncs);

        var swept = await runner.RunAsync(Run(step, repository.Path, instance: "rounds#1.items[0].item-arms"), Token);

        Assert.True(swept.Passed, swept.Error);
        Assert.Equal([(legs.Asked.Single().Directory, false)], asked);
    }

    /// <summary>
    /// A copy an earlier release left of a sweep of a run it began - under the step's dotted instance id, a stop, a pause or
    /// a crash before it was taken away - is where the sweep's attempt runs now: taken away first, made again there, and
    /// taken away after, nothing left of it or of git's record, and nothing made under the step's key beside it.
    /// </summary>
    [Fact]
    public async Task ACopyAnEarlierReleaseLeftOfASweep_IsTakenAwayAndMadeAgainWhereItWas()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var commit = (await harness.GitClient.ResolveCommitAsync(repository.Path, "HEAD", Token))!;
        var layout = OrchestratorLayout.Of(new HarnessLayout(repository.Path, repository.Path), "r1");
        var dotted = Path.Combine(layout.TempDirectory, SweepStepRunner.CopyPrefix + FlowInstanceId.DirectoryOf("rounds#1.items[0].item-arms"));
        var keyed = Path.Combine(layout.TempDirectory, SweepStepRunner.CopyPrefix + OrchestratorLayout.StepDirectoryName("rounds#1.items[0].item-arms"));

        Assert.True((await harness.WorktreeService.CreateCopyAsync(repository.Path, dotted, commit, Token)).Succeeded);
        File.WriteAllText(Path.Combine(dotted, "left.txt"), "written by the attempt a crash ended\n");

        bool? leftThere = null;
        FakeLegs? made = null;
        FakeLegs legs = new() { WhileItRuns = _ => leftThere = File.Exists(Path.Combine(made!.Asked[^1].Directory, "left.txt")) };
        made = legs;
        var runner = new SweepStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.WorktreeService, harness.GraphSyncs);
        var swept = await runner.RunAsync(Run(new WorkflowStep { Name = "item-arms", Type = "check-mutations", Base = commit }, repository.Path, instance: "rounds#1.items[0].item-arms"), Token);

        Assert.True(swept.Passed, swept.Error);
        PathAssert.Same(dotted, legs.Asked.Single().Directory);
        Assert.False(leftThere, "the earlier copy was swept as it was left");
        Assert.False(Directory.Exists(dotted), $"{dotted} was left behind");
        Assert.False(Directory.Exists(keyed), $"{keyed} was made beside it");
        Assert.Empty(CopiesIn(repository.Path));
    }

    /// <summary>
    /// A sweep's copy whose taking away fails otherwise than at a place the walk cannot see past, the legs having broken, is
    /// raised beside what broke them - neither hiding the other - never in its stead.
    /// </summary>
    [Fact]
    public async Task ASweepsCopyWhoseTakingAwayFails_AfterTheLegsBroke_IsRaisedBesideWhatBrokeThem()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var commit = (await harness.GitClient.ResolveCommitAsync(repository.Path, "HEAD", Token))!;
        var step = new WorkflowStep { Name = "item-arms", Type = "check-mutations", Base = commit };
        var failed = new HarnessException(HarnessExit.CommandFailed, "the copy could not be taken away");
        var broke = new InvalidOperationException("the legs broke");
        var worktrees = NSubstitute.Substitute.For<DssHarness.Core.Worktrees.IWorktreeService>();
        _ = NSubstitute.SubstituteExtensions.Returns(
            worktrees.CreateCopyAsync(NSubstitute.Arg.Any<string>(), NSubstitute.Arg.Any<string>(), NSubstitute.Arg.Any<string>(), NSubstitute.Arg.Any<CancellationToken>()),
            call => harness.WorktreeService.CreateCopyAsync(call.ArgAt<string>(0), call.ArgAt<string>(1), call.ArgAt<string>(2), call.ArgAt<CancellationToken>(3)));
        _ = NSubstitute.SubstituteExtensions.Returns(
            worktrees.RemoveCopyAsync(NSubstitute.Arg.Any<string>(), NSubstitute.Arg.Any<string>()),
            Task.FromException<DssHarness.Core.Worktrees.WorktreeOutcome>(failed));
        var legs = new FakeLegs { WhileItRuns = _ => throw broke };
        var runner = new SweepStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), worktrees, harness.GraphSyncs);

        var both = await Assert.ThrowsAsync<AggregateException>(() => runner.RunAsync(Run(step, repository.Path, instance: "rounds#1.items[0].item-arms"), Token));

        Assert.Equal<Exception>([broke, failed], both.InnerExceptions);
    }

    /// <summary>
    /// A sweep's copy whose taking away a place the walk cannot see past stops part way raises the place once the legs are
    /// done, in the removal's own code and words, the place carried on - never said as a copy left in the step's output while
    /// the run goes on, nor the bare place with what the removal said of it lost - and, where the legs ended otherwise, the
    /// removal's refusal is raised beside what ended them, neither hiding the other.
    /// </summary>
    [Fact]
    public async Task ASweepsCopyWhoseTakingAwayAnUntoldPlaceStops_RaisesThePlace_BesideWhatEndedTheLegs()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var commit = (await harness.GitClient.ResolveCommitAsync(repository.Path, "HEAD", Token))!;
        var step = new WorkflowStep { Name = "item-arms", Type = "check-mutations", Base = commit };
        var untold = new UntoldPathException("sweep-copy", repository.Path, "this user may not look into");
        var worktrees = NSubstitute.Substitute.For<DssHarness.Core.Worktrees.IWorktreeService>();
        _ = NSubstitute.SubstituteExtensions.Returns(
            worktrees.CreateCopyAsync(NSubstitute.Arg.Any<string>(), NSubstitute.Arg.Any<string>(), NSubstitute.Arg.Any<string>(), NSubstitute.Arg.Any<CancellationToken>()),
            call => harness.WorktreeService.CreateCopyAsync(call.ArgAt<string>(0), call.ArgAt<string>(1), call.ArgAt<string>(2), call.ArgAt<CancellationToken>(3)));
        _ = NSubstitute.SubstituteExtensions.Returns(
            worktrees.RemoveCopyAsync(NSubstitute.Arg.Any<string>(), NSubstitute.Arg.Any<string>()),
            Task.FromResult(DssHarness.Core.Worktrees.WorktreeOutcome.Failed(KnownCauses.PartWay(untold, HarnessExit.Incomplete).Outcome("stopped part way"))));
        SweepStepRunner Runner(FakeLegs legs) => new(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), worktrees, harness.GraphSyncs);

        var raised = await Assert.ThrowsAsync<HarnessException>(() => Runner(new FakeLegs()).RunAsync(Run(step, repository.Path, instance: "rounds#1.items[0].item-arms"), Token));

        Assert.Equal((HarnessExit.Refused, "stopped part way"), (raised.ExitCode, raised.Message));
        Assert.Same(untold, raised.Untold);

        // Legs a stop ended: the stop and the place are raised together, the interruption's code kept.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var stopped = new FakeLegs
        {
            WhileItRuns = _ =>
            {
                stop.Cancel();
                throw new OperationCanceledException(stop.Token);
            },
        };

        var beside = await Assert.ThrowsAsync<HarnessException>(() => Runner(stopped).RunAsync(Run(step, repository.Path, instance: "rounds#1.items[0].item-arms"), stop.Token));

        Assert.Equal(HarnessExit.Cancelled, beside.ExitCode);
        var both = Assert.IsType<AggregateException>(beside.InnerException);
        var ending = Assert.IsAssignableFrom<OperationCanceledException>(both.InnerExceptions[0]);
        var removal = Assert.IsType<HarnessException>(both.InnerExceptions[1]);
        Assert.Equal("stopped part way", removal.Message);
        Assert.Equal(KnownCauses.BesideFailure(ending, removal).Message, beside.Message);
        Assert.Same(untold, beside.Untold);
        Assert.Single(stopped.Asked);
    }

    /// <summary>
    /// A stop that meets the main tree's lock held - a side-task's write or command - as a sweep's legs end ends the step's
    /// wait for it: the step ends with the stop, and its copy is left, never taken away part way, for the next attempt's
    /// making, which takes it away first, or for the run's deletion. Red where the wait takes no stop: it is then seen to
    /// wait, the lock is let go, and the copy is taken away.
    /// </summary>
    [Fact]
    public async Task ASweepStoppedWhileTheTreesLockIsHeld_EndsWithTheStop_ItsCopyLeft()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var commit = (await harness.GitClient.ResolveCommitAsync(repository.Path, "HEAD", Token))!;
        var layout = OrchestratorLayout.Of(new HarnessLayout(repository.Path, repository.Path), "r1");
        var path = layout.SweepCopy("rounds#1.items[0].item-arms");
        var step = new WorkflowStep { Name = "item-arms", Type = "check-mutations", Base = commit };
        var tree = MainTreeWriteLock.NameFor(repository.Path);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        MachineWideHold? sideTask = null;
        var stopped = new FakeLegs
        {
            WhileItRuns = _ =>
            {
                sideTask = MachineWideMutex.TryHold(tree, "a test as a side-task");
                stop.Cancel();
                throw new OperationCanceledException(stop.Token);
            },
        };

        // A take whose stop ends its wait never begins to wait; one that does is let go of, so nothing waits for ever.
        var waits = MachineWideHold.WaitBegins(tree);
        var running = new SweepStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, stopped, new TestIsolation(), harness.WorktreeService, harness.GraphSyncs)
            .RunAsync(Run(step, repository.Path, instance: "rounds#1.items[0].item-arms"), stop.Token);

        await Task.WhenAny(running, waits);
        Assert.NotNull(sideTask);
        sideTask.Dispose();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        Assert.True(Directory.Exists(path), $"{path} was taken away though the stop ended the wait for the main tree's lock");
        Assert.Single(CopiesIn(repository.Path));
    }

    /// <summary>
    /// A sweep whose arms expression yielded none - the item's record arms nothing - sweeps nothing and is done, saying
    /// so: no copy is made and no leg is asked, for an empty list is never every arm. A sweep that names no arms at all
    /// still sweeps every arm.
    /// </summary>
    [Fact]
    public async Task ASweepWhoseArmsYieldedNone_SweepsNothing_AndIsDone()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var legs = new FakeLegs();
        var runner = new SweepStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.WorktreeService, harness.GraphSyncs);

        var none = await runner.RunAsync(
            Run(
                new WorkflowStep { Name = "item-arms", Type = "check-mutations", Base = SweepStepRunner.ItemBase, Pending = true, Arms = new FlowList([], Expression: "implement.latest.arms") },
                repository.Path,
                read: new Dictionary<string, FlowValue> { ["arms"] = FlowValue.Of(new JsonArray()) },
                instance: "rounds#1.items[0].item-arms"),
            Token);

        Assert.Equal((true, HarnessExit.Success), (none.Passed, none.Exit));
        Assert.Equal(
            """{"passed":true,"exitCode":0,"verdicts":[],"red":[],"runDirectory":null,"swept":"no arm: its arms 'implement.latest.arms' yielded none, so nothing was swept"}""",
            none.Output!.ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        Assert.Empty(legs.Asked);
        Assert.Empty(CopiesIn(repository.Path));

        var every = await runner.RunAsync(Run(new WorkflowStep { Name = "sweep", Type = "check-mutations" }, repository.Path), Token);

        Assert.True(every.Passed, every.Error);
        Assert.Null(Assert.IsType<MutationLegsRequest>(Assert.Single(legs.Asked)).ArmNames);
    }

    /// <summary>The trees git works in that stand inside <paramref name="repository"/>, each by its git directory, or the file that names it.</summary>
    private static IReadOnlyList<string> CopiesIn(string repository)
        => [.. Directory.EnumerateFileSystemEntries(repository, ".git", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }).Where(entry => Path.GetDirectoryName(entry) != repository)];

    /// <summary>
    /// A leg run something other than its legs ended - refused part way, or stopped - ends the step with the run's own
    /// code and line, whatever its reached legs say, and the output it reached is kept with it, passed false.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task ALegRunSomethingElseEnded_EndsTheStepWithItsOwnCode(bool stopped, bool cancelled)
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var legs = new FakeLegs
        {
            Answer = Result(
                [
                    new LegEntry { Leg = "native", Verdict = LegVerdict.Passed },
                    new LegEntry { Leg = "red", Verdict = LegVerdict.Failed, TailPhase = "build", Digest = ResultDigest.Of([new Diagnostic("gcc", "error", null, "x undeclared", "a.c", 3)], [], []) },
                ],
                HarnessExit.ConfigInvalid,
                "the configuration changed under the run") with
            {
                Stopped = stopped,
                Cancelled = cancelled,
                Cause = OutcomeCause.None,
            },
        };
        var runner = new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs);

        var result = await runner.RunAsync(Run(new WorkflowStep { Name = "build", Type = "build" }, repository.Path), Token);

        Assert.False(result.Passed);
        Assert.Equal(HarnessExit.ConfigInvalid, result.Exit);
        Assert.Equal("the configuration changed under the run", result.Error);
        Assert.Empty(result.Legs);
        Assert.False(result.Output!["passed"]!.GetValue<bool>());
        Assert.Equal(HarnessExit.ConfigInvalid, result.Output!["exitCode"]!.GetValue<int>());

        // What its red leg's phase printed is digested for the attempt all the same.
        Assert.Equal("gcc a.c(3): x undeclared", Assert.Single(result.RedDigests)!.FirstSaid());

        // The entry carries the id its root's items are read by from its making on, though no log of it is here, as the step
        // says it answers. Red where the step gives it none (LegStepRunner's RedLogOf), or its output's schema holds none.
        var entry = result.Output!["red"]![0]!;

        Assert.Null(entry["log"]);
        Assert.Equal(DssHarness.Core.Agents.Runtime.KeptResults.EntryId("build", "red"), entry["read"]!.GetValue<string>());
        Assert.Empty(JsonSchemaSubset.Problems(JsonNode.Parse(WorkflowStepTypes.Find("build")!.Output!)!, result.Output));
    }

    /// <summary>
    /// A red leg handed its whole short log alone, with no digest beside it, for the log costs a model less, is digested for
    /// the engine still: the step answers each red entry's typed digest in their order - none for a leg nothing was read of -
    /// so its attempt's first error is the one the build printed. Red where the first error is read from what the entry
    /// hands its reader (LegStepRunner.Answered, FlowStepAttempt.FirstErrorOf).
    /// </summary>
    [Fact]
    public async Task ARedLegHandedItsWholeLogAlone_IsDigestedForItsAttempt()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var log = repository.Combine("red.build.log");
        File.WriteAllText(log, "a.c:3: error: x undeclared\n");
        var digest = ResultDigest.Of([new Diagnostic("gcc", "error", null, "x undeclared", "a.c", 3) { Log = (1, 1) }], [], []);
        var legs = new FakeLegs
        {
            Answer = Result(
                [
                    new LegEntry { Leg = "unread", Verdict = LegVerdict.Failed, TailPhase = "build", LogTail = ["boom"] },
                    new LegEntry { Leg = "red", Verdict = LegVerdict.Failed, TailPhase = "build", Logs = [new PhaseLogFile("build", log)], Digest = digest },
                ],
                HarnessExit.CommandFailed,
                "a leg failed"),
        };
        var runner = new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs);

        var result = await runner.RunAsync(Run(new WorkflowStep { Name = "build", Type = "build" }, repository.Path), Token);
        var red = result.Output!["red"]![1]!;

        Assert.Null(red["digest"]);
        Assert.Equal(["a.c:3: error: x undeclared"], red["tail"]!.AsArray().Select(line => line!.GetValue<string>()));
        Assert.Equal<ResultDigest?>([null, digest], result.RedDigests);

        var first = FlowStepAttempt.FirstErrorOf(result.RedDigests)!;

        Assert.Equal(("d1", "a.c", 3, "x undeclared"), (first["item"]!.GetValue<string>(), first["file"]!.GetValue<string>(), first["line"]!.GetValue<int>(), first["message"]!.GetValue<string>()));
    }

    /// <summary>
    /// A leg run its legs stopped - none could run, another run owns a leg's records - is read by its legs' verdicts, as
    /// any other is: the step says each leg and the worst of them, not the run's own code. One refused part way, or
    /// stopped with a leg it placed left with no line, ends the step with the run's own code and no leg.
    /// </summary>
    [Theory]
    [InlineData("none could run", LegVerdict.SkippedUnavailable, LegsExit.Unavailable, "", true)]
    [InlineData("its records are another run's", LegVerdict.LogHeld, LegExit.LogHeld, "", true)]
    [InlineData("refused part way", LegVerdict.Passed, HarnessExit.Refused, "native", false)]
    [InlineData("a placed leg left with no line", LegVerdict.Passed, HarnessExit.CommandFailed, "native other", false)]
    public async Task ALegRunItsLegsStopped_IsReadByTheirVerdicts(string why, LegVerdict verdict, int exit, string placed, bool readByLegs)
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var legs = new FakeLegs
        {
            Answer = Result([new LegEntry { Leg = "native", Verdict = verdict }], exit, why) with { Stopped = true },
            WhileItRuns = watch =>
            {
                if (placed.Length > 0)
                {
                    watch.Placed([.. placed.Split(' ').Select(leg => new LegPlace(leg, InACopy: false))]);
                }
            },
        };
        var runner = new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs);

        var result = await runner.RunAsync(Run(new WorkflowStep { Name = "build", Type = "build" }, repository.Path), Token);

        Assert.False(result.Passed);

        if (readByLegs)
        {
            Assert.Equal([new FlowLeg("native", verdict)], result.Legs);
            Assert.Equal(FlowLegVerdicts.CodeOf(verdict), result.Exit);
        }
        else
        {
            Assert.Empty(result.Legs);
            Assert.Equal((exit, why), (result.Exit, result.Error));
        }
    }

    /// <summary>
    /// A leg run a raised end ended - its stop, raised beside a place the walk could not see past on the way out, what the
    /// stop left carried in it - is handed on as that end was raised: the step ends in the run's own code and words, and
    /// what the stop left and the place are read off the end, so an end that replaces the step's answer - a stop's drain -
    /// says both, never dropped with the run's words. Red where the run's end is taken for its words alone
    /// (LegRunResult.EndedBy, LegStepRunner).
    /// </summary>
    [Fact]
    public async Task ALegRunARaisedEndEnded_IsHandedOnAsRaised_WhatItsStopLeftAndThePlaceReadOffIt()
    {
        const string Left = "'c.part-1', the temporary copy made for 'c', could not be removed: it is held";
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var untold = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();
        var raised = Assert.IsType<HarnessException>(KnownCauses.Beside(new StoppedLeavingException(Left, stop.Token, new OperationCanceledException(stop.Token)), untold));
        var legs = new FakeLegs
        {
            Answer = Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Passed }], raised.ExitCode, raised.Message) with { Cancelled = true, Stopped = true, EndedBy = raised },
        };
        var runner = new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs);

        var result = await runner.RunAsync(Run(new WorkflowStep { Name = "build", Type = "build" }, repository.Path), Token);

        Assert.Equal((false, HarnessExit.Cancelled, raised.Message), (result.Passed, result.Exit, result.Error));
        Assert.Empty(result.Legs);
        Assert.Equal(
            $"the step was stopped. Then, met beside it: {Left}. Then, met beside it: {KnownCauses.Refusal(untold).Message}",
            result.EndedByTheStop("the step was stopped"));
    }

    /// <summary>
    /// A leg run ended by a file every run decides by that the disk would not give - 16, once each of its legs had its line
    /// - ends the step as what ended the run, in its code and words: never read by the legs' verdicts, which say nothing of
    /// it. Red where the run's own code is asked alone, as 16 is no refusal's: the step is read stopped, its cause dropped.
    /// </summary>
    [Fact]
    public async Task ALegRunAFileEveryRunDecidesByEnded_EndsTheStepSo_ThoughEachLegHasItsLine()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var raised = KnownCauses.InAFileEveryRunDecidesBy(new IOException("access is denied."), why => $"The run lock could not be read: {why}");
        var legs = new FakeLegs
        {
            Answer = Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Stopped }], raised.ExitCode, raised.Message) with { Stopped = true, EndedBy = raised },
        };
        var runner = new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs);

        var result = await runner.RunAsync(Run(new WorkflowStep { Name = "build", Type = "build" }, repository.Path), Token);

        Assert.Equal((false, HarnessExit.FileFailed, raised.Message), (result.Passed, result.Exit, result.Error));
        Assert.Empty(result.Legs);
    }

    /// <summary>
    /// What a leg step answers: each leg's own verdict; red holding the red legs alone - a leg that failed, with the phase
    /// that did not pass, the ledger's line and, in tail, what it printed that its digest does not say, and the units its build failed as the ledger's
    /// --json says them - and not one incomplete or passed; of a sweep,
    /// each arm that is not as its registry says, naming it, and a leg that failed outside every arm with no arm; passed
    /// only where every leg passed; and no run directory where the run made none.
    /// </summary>
    [Fact]
    public void TheOutput_HoldsEachLegsVerdict_AndTheRedLegsAlone()
    {
        LegEntry[] entries =
        [
            new()
            {
                Leg = "broken",
                Verdict = LegVerdict.Failed,
                Detail = "build failed",
                TailPhase = "build",
                LogTail = ["error: x"],
                FailedUnits = new FailedUnits("ninja", [new FailedUnit("src/a.c", "CMakeFiles/app.dir/a.c.o")], null, KeptGoing: true, StopsAtFirst: true, 2, 3),
            },
            new() { Leg = "moved", Verdict = LegVerdict.InputsMoved, Detail = "a file moved" },
            new() { Leg = "fine", Verdict = LegVerdict.Passed },
            new()
            {
                Leg = "swept",
                Verdict = LegVerdict.Survived,
                Detail = "1 survived",
                Arms =
                [
                    new ArmEntry { Arm = "A-ONE", Verdict = LegVerdict.Survived, Detail = "no test failed" },
                    new ArmEntry { Arm = "A-TWO", Verdict = LegVerdict.Passed },
                ],
            },
            new()
            {
                Leg = "both",
                Verdict = LegVerdict.Failed,
                Detail = "the clean build failed",
                TailPhase = "build",
                Arms = [new ArmEntry { Arm = "A-THREE", Verdict = LegVerdict.Survived, Detail = "no test failed" }],
            },
        ];

        var legs = LegStepRunner.Output(Result(entries[..3], HarnessExit.CommandFailed, "a leg failed"), arms: false);

        Assert.Equal(
            """{"passed":false,"exitCode":20,"verdicts":[{"leg":"broken","verdict":"failed"},{"leg":"moved","verdict":"inputs-moved"},{"leg":"fine","verdict":"passed"}],"red":[{"leg":"broken","verdict":"failed","phase":"build","detail":"build failed","tail":["error: x"],"digest":null,"log":null,"failedUnits":{"tool":"ninja","count":1,"units":[{"source":"src/a.c","step":"CMakeFiles/app.dir/a.c.o"}],"keptGoing":true,"stopsAtFirst":true,"stepsRun":2,"stepsPlanned":3,"said":"1 unit(s) failed to build; ninja went on past them and ran 2 of the 3 steps it had to run: the one it did not run needs one that failed"}}],"runDirectory":"/runs/r"}""",
            legs.ToJsonString());

        var sweep = LegStepRunner.Output(Result([entries[0], entries[3], entries[4]], LegExit.Survived, "an arm survived") with { RunDirectory = null }, arms: true);

        // A sweep's leg red by an arm says the arm alone; one that also failed outside every arm says both.
        Assert.Equal(
            """[{"leg":"broken","verdict":"failed","phase":"build","detail":"build failed","tail":["error: x"],"digest":null,"log":null,"arm":null},{"leg":"swept","verdict":"survived","phase":null,"detail":"no test failed","tail":[],"digest":null,"log":null,"arm":"A-ONE"},"""
                + """{"leg":"both","verdict":"survived","phase":null,"detail":"no test failed","tail":[],"digest":null,"log":null,"arm":"A-THREE"},{"leg":"both","verdict":"failed","phase":"build","detail":"the clean build failed","tail":[],"digest":null,"log":null,"arm":null}]""",
            sweep["red"]!.ToJsonString());
        Assert.Null(sweep["runDirectory"]);

        Assert.True(LegStepRunner.Output(Result([entries[2]], HarnessExit.Success, "passed"), arms: false)["passed"]!.GetValue<bool>());
        Assert.False(LegStepRunner.Output(Result([], HarnessExit.Success, "nothing"), arms: false)["passed"]!.GetValue<bool>());
        // Each holds to its type's schema, as the run's records validate it.
        Assert.Empty(JsonSchemaSubset.Problems(JsonNode.Parse(WorkflowStepTypes.Find("build")!.Output!)!, legs));
        Assert.Empty(JsonSchemaSubset.Problems(JsonNode.Parse(WorkflowStepTypes.Find("check-mutations")!.Output!)!, sweep));
    }

    /// <summary>
    /// A red entry that hands a digest's root names, in read, the id its reader reads the log and the digest's items by,
    /// the digest given the reader's keeper the one whose root it hands; an entry whose reader keeps none, or that hands no
    /// root - the whole log alone, costing less - has no read. Red where the entry gives no read (LegRedEntry.Entry), or
    /// keeps a digest it does not hand.
    /// </summary>
    [Fact]
    public void ARedEntryHandingARoot_NamesTheIdItsItemsAreReadBy()
    {
        var digest = ResultDigest.Of([new Diagnostic("msbuild", "error", "CS1", "one", "a.cs", 1)], [], []);
        var ran = Result([new LegEntry { Leg = "x", Verdict = LegVerdict.Failed, Detail = "build failed", TailPhase = "build", LogTail = ["error"], Digest = digest }], HarnessExit.CommandFailed, "a leg failed");
        List<ResultDigest> kept = [];
        var red = RedLog.Of("logs/x.build.log", ResultDigestRecordTests.LongLog)! with { Read = given => { kept.Add(given); return "handed-abc"; } };

        Assert.Equal("handed-abc", LegStepRunner.Output(ran, arms: false, (_, _) => red)["red"]![0]!["read"]!.GetValue<string>());
        Assert.Same(digest, Assert.Single(kept));

        Assert.False(LegStepRunner.Output(ran, arms: false, (_, _) => red with { Read = null })["red"]![0]!.AsObject().ContainsKey("read"));
        Assert.False(LegStepRunner.Output(ran, arms: false, (_, _) => RedLog.Of("logs/x.build.log", new WholeLog(5, () => ["error"], static () => { }))! with { Read = red.Read })["red"]![0]!.AsObject().ContainsKey("read"));
        Assert.Single(kept);

        // A log is named and weighed, or neither: one its reader may not open, and one that is not here, is no log.
        Assert.Null(RedLog.Of(null, ResultDigestRecordTests.LongLog));
        Assert.Null(RedLog.Of("logs/x.build.log", null));
        Assert.Equal((null, null), (RedLog.None.Named, RedLog.None.Whole));
    }

    /// <summary>
    /// A red entry whose leg holds a digest renders it for a model - its root: the first error said whole with its stack
    /// rendered to its frames in the tree, and a short row for every item, each by its id - and every line reaches a model
    /// once: the digest holds an error and the phase's log is one read away, so its rows say the lines no parser held and
    /// the tail is empty, never repeating them.
    /// </summary>
    [Fact]
    public void ARedEntryHoldingADigest_RendersItForAModel_EachLineOnce()
    {
        const string Log = "logs/broken.build.log";

        var digest = ResultDigest.Of(
            [
                new Diagnostic(
                    "msbuild",
                    "error",
                    "CS0103",
                    "The name 'x' does not exist in the current context",
                    "src/Program.cs",
                    12,
                    35,
                    Project: "src/App.csproj",
                    Stack:
                    [
                        new StackFrame("   at App.Program.Main() in src/Program.cs:line 5", "src/Program.cs", 5, Symbol: "App.Program.Main", InTree: true),
                        new StackFrame("   at System.Lazy.SetValue()", Module: "System.Private.CoreLib"),
                        new StackFrame("   at System.Lazy.CreateValue()", Module: "System.Private.CoreLib"),
                        new StackFrame("   at System.Lazy.Create()", Module: "System.Private.CoreLib"),
                        new StackFrame("   at App.Program.Run() in src/Program.cs:line 20", "src/Program.cs", 20, Symbol: "App.Program.Run", InTree: true),
                    ]),
                new Diagnostic("msbuild", "error", "CS0103", "The name 'x' does not exist in the current context", "src/Program.cs", 12, 35, Project: "src/App.iOS.csproj"),
                new Diagnostic("msbuild", "error", "CS1002", "; expected", "src/Other.cs", 40, 1),
            ],
            [],
            ["a stray line nobody parsed"]);

        var legs = LegStepRunner.Output(
            Result([new LegEntry { Leg = "broken", Verdict = LegVerdict.Failed, Detail = "build failed", TailPhase = "build", LogTail = ["error: x"], Digest = digest }], HarnessExit.CommandFailed, "a leg failed"),
            arms: false,
            (_, _) => RedLog.Of(Log, ResultDigestRecordTests.LongLog));

        var red = legs["red"]!.AsArray().Single()!.AsObject();

        Assert.Equal(Log, red["log"]!.GetValue<string>());

        Assert.Empty(red["tail"]!.AsArray());

        var model = red["digest"]!.AsObject();

        Assert.Equal(
            [
                "d2 error msbuild CS1002 src/Other.cs(40,1): ; expected",
                "u1 unparsed a stray line nobody parsed",
            ],
            model["items"]!.AsArray().Select(row => $"{row!["id"]!.GetValue<string>()} {row["kind"]!.GetValue<string>()} {row["said"]!.GetValue<string>()}"));
        Assert.False(model.ContainsKey("leftOut"));
        Assert.Equal(2, model["errors"]!.GetValue<int>());

        var first = red["digest"]!["first"]!.AsObject();

        Assert.Equal("The name 'x' does not exist in the current context", first["message"]!.GetValue<string>());
        Assert.Equal((2, "d1"), (first["count"]!.GetValue<int>(), first["item"]!.GetValue<string>()));

        // The stack as a model reads it: every frame in the tree, the crossing frame on each side, and the run between left out.
        Assert.Equal(
            [
                "at App.Program.Main() in src/Program.cs:line 5",
                "at System.Lazy.SetValue()",
                "... 1 frames in System.Private.CoreLib",
                "at System.Lazy.Create()",
                "at App.Program.Run() in src/Program.cs:line 20",
            ],
            first["stack"]!.AsArray().Select(line => line!.GetValue<string>()));

        // The rows say every item, so a model is handed no count by code or by file beside them.
        Assert.Equal(["errors", "first", "items"], model.Select(member => member.Key).Order(StringComparer.Ordinal));

        Assert.Empty(JsonSchemaSubset.Problems(JsonNode.Parse(WorkflowStepTypes.Find("build")!.Output!)!, legs));
    }

    /// <summary>
    /// A work item's test step with a red leg proves it before it answers, through its own legs: its red test run again in
    /// its tree on the build its run made, asked by name. It holds its tree all the while - it never says every leg is
    /// placed, and the proof's runs say nothing of where they work - keeps the proof in its directory, and says each red
    /// test's verdict under its red entry and the count of each, as its output's schema declares.
    /// </summary>
    [Fact]
    public async Task AWorkItemsTestStep_ProvesItsRedLeg_HoldingItsTree_AndSaysEachVerdict()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var (layout, worktree) = await AgentAsync(harness, repository);
        var red = Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Failed, Red = new DssHarness.Core.Testing.LegRed([new DssHarness.Core.Testing.LegRedTest("Shop.RateTests.Holds", "Shop.RateTests")]) }], HarnessExit.CommandFailed, "red");
        var legs = new FakeLegs { Answer = red, WhileItRuns = watch => watch.Placed([new LegPlace("native", InACopy: true)]) };
        var said = new Said();
        var runner = new TestStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs, harness.ItemAffected, legs, harness.RedProof);
        const string Instance = "rounds#1.items[0].verify";

        var result = await runner.RunAsync(Run(new WorkflowStep { Name = "verify", Type = "test", In = "make" }, repository.Path, said, worksIn: "a1", instance: Instance), Token);

        Assert.Equal(["placed native in a copy"], said.Events);

        var again = Assert.IsType<TestLegsRequest>(legs.Asked[1]);
        Assert.Equal((worktree, true), (again.Directory, again.SkipBuild));
        Assert.Equal(["native"], again.LegNames!);
        Assert.Equal(["Shop.RateTests.Holds"], again.Again!("native")!.Tests.Select(test => test.Name));
        Assert.Null(Assert.IsType<TestLegsRequest>(legs.Asked[0]).Again);

        var proof = result.Proof!;
        var test = Assert.Single(Assert.Single(proof.Legs).Tests);
        Assert.Equal(("Shop.RateTests.Holds", "Shop.RateTests", FlowProofVerdicts.Untold), (test.Test, test.Unit, test.Verdict));
        Assert.True(File.Exists(Path.Combine(layout.InstanceDirectory(Instance, "a1"), OrchestratorLayout.ProofFileName)));

        var output = result.Output!.AsObject();
        Assert.Equal(FlowProofVerdicts.Untold, output["red"]![0]!["tests"]![0]!["verdict"]!.GetValue<string>());
        Assert.Equal(1, output["proof"]![FlowProofVerdicts.Untold]!.GetValue<int>());
        Assert.Empty(JsonSchemaSubset.Problems(JsonNode.Parse(WorkflowStepTypes.Find("test")!.Output!)!, output));
    }

    /// <summary>
    /// A work item's test step run under a filter, whose red leg's one red test is the leg itself, runs it again under that
    /// filter, as its run ran it: the proof is given the filter the step's run was given, never the leg whole. Red where the
    /// proof is given none, and the leg's other tests run again beside it.
    /// </summary>
    [Fact]
    public async Task AFilteredTestStepsLegThatIsItsOneRedTest_RunsAgainUnderTheStepsFilter()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        _ = await AgentAsync(harness, repository);
        var red = Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Failed, Red = new DssHarness.Core.Testing.LegRed([], "a hook threw") }], HarnessExit.CommandFailed, "red");
        var legs = new FakeLegs { Answer = red, WhileItRuns = watch => watch.Placed([new LegPlace("native", InACopy: true)]) };
        var runner = new TestStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs, harness.ItemAffected, legs, harness.RedProof);
        var step = new WorkflowStep { Name = "verify", Type = "test", In = "make", Filter = new FlowList(["fast", "smoke"], Expression: null) };

        _ = await runner.RunAsync(Run(step, repository.Path, new Said(), worksIn: "a1", instance: "rounds#1.items[0].verify"), Token);

        var again = Assert.IsType<TestLegsRequest>(legs.Asked[1]).Again!("native")!;
        Assert.Empty(again.Tests);
        Assert.Null(again.Ran);
        Assert.Equal(["fast", "smoke"], again.Filters);
    }

    /// <summary>
    /// A test step of no work item - the gate - proves its red leg too, in the tree it ran in: its red test run again there
    /// on the build its run made, asked by name, each red entry saying its verdict and the output counting it; and it holds
    /// its tree all the while, never saying every leg is placed.
    /// </summary>
    [Fact]
    public async Task ATestStepOfNoWorkItem_ProvesItsRedLegInItsOwnTree_AndHoldsIt()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var legs = new FakeLegs
        {
            Answer = Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Failed, Red = new DssHarness.Core.Testing.LegRed([new DssHarness.Core.Testing.LegRedTest("Shop.RateTests.Holds")]) }], HarnessExit.CommandFailed, "red"),
            WhileItRuns = watch => watch.Placed([new LegPlace("native", InACopy: false)]),
        };
        var said = new Said();
        var runner = new TestStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs, harness.ItemAffected, legs, harness.RedProof);

        var result = await runner.RunAsync(Run(new WorkflowStep { Name = "gate", Type = "test" }, repository.Path, said, instance: "rounds#1.gate"), Token);

        Assert.Equal(["placed native in the tree"], said.Events);

        var again = Assert.IsType<TestLegsRequest>(legs.Asked[1]);
        Assert.Equal((repository.Path, true), (again.Directory, again.SkipBuild));
        Assert.Equal(["Shop.RateTests.Holds"], again.Again!("native")!.Tests.Select(test => test.Name));

        var test = Assert.Single(Assert.Single(result.Proof!.Legs).Tests);
        Assert.Equal((FlowProofVerdicts.Untold, "run again in the same tree it was unreported: no report read whole names it"), (test.Verdict, test.Why));
        Assert.Null(result.Proof.Item);

        var output = result.Output!.AsObject();
        Assert.Equal("could not be told: run again in the same tree it was unreported: no report read whole names it", output["red"]![0]!["tests"]![0]!["said"]!.GetValue<string>());
        Assert.Equal(1, output["proof"]![FlowProofVerdicts.Untold]!.GetValue<int>());
        Assert.Empty(JsonSchemaSubset.Problems(JsonNode.Parse(WorkflowStepTypes.Find("test")!.Output!)!, output));
    }

    /// <summary>
    /// A stop while a red leg is proved cuts the step's attempt, as a stop while its legs run does: the step ends cancelled,
    /// saying so, with no proof to hold or fail a leg by.
    /// </summary>
    [Fact]
    public async Task AStopWhileARedLegIsProved_CutsTheAttempt()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        _ = await AgentAsync(harness, repository);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var red = Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Failed, Red = new DssHarness.Core.Testing.LegRed([new DssHarness.Core.Testing.LegRedTest("Shop.RateTests.Holds")]) }], HarnessExit.CommandFailed, "red");
        var legs = new FakeLegs
        {
            Answer = red,
            Answering = asked =>
            {
                if (asked is TestLegsRequest { Again: not null })
                {
                    stop.Cancel();
                }

                return null;
            },
        };
        var runner = new TestStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs, harness.ItemAffected, legs, harness.RedProof);

        var result = await runner.RunAsync(Run(new WorkflowStep { Name = "verify", Type = "test", In = "make" }, repository.Path, worksIn: "a1", instance: "rounds#1.items[0].verify"), stop.Token);

        Assert.Equal((false, HarnessExit.Cancelled, LegStepRunner.StoppedWhileProving), (result.Passed, result.Exit, result.Error));
        Assert.Null(result.Proof);
        Assert.Equal(2, legs.Asked.Count);
    }

    /// <summary>
    /// A test step in an agent's worktree keeps, beside its ledger, what the tree held as its legs ran and what they left there,
    /// and takes away what an attempt before kept where git can say nothing; one in the main tree keeps none. Red where a green
    /// run says nothing of the tree it was of, or its own file reads as an edit.
    /// </summary>
    [Fact]
    public async Task ATestStepInAWorktree_KeepsWhatTheTreeHeldAsItsLegsRan()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var (layout, worktree) = await AgentAsync(harness, repository);
        await File.WriteAllTextAsync(Path.Combine(worktree, "edited.txt"), "edited\n", Token);
        var legs = new FakeLegs
        {
            Answer = Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Passed }], HarnessExit.Success, "passed"),
            Answering = _ =>
            {
                File.WriteAllText(Path.Combine(worktree, "made.txt"), "made\n");
                return null;
            },
        };
        var runner = new TestStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs, harness.ItemAffected, legs, harness.RedProof, git: harness.GitClient);

        Assert.True((await runner.RunAsync(Run(new WorkflowStep { Name = "verify", Type = "test", In = "make" }, repository.Path, worksIn: "a1", instance: "verify"), Token)).Passed);
        Assert.True((await runner.RunAsync(Run(new WorkflowStep { Name = "gate", Type = "test" }, repository.Path, instance: "gate"), Token)).Passed);

        var kept = LegTreeStand.Read(harness.FileSystem, layout.InstanceDirectory(harness.FileSystem, "verify", "a1"))!;

        Assert.Equal(await harness.GitClient.ResolveCommitAsync(worktree, "HEAD", Token), kept.Head);
        Assert.Contains("edited.txt", kept.Files.Keys);
        Assert.Equal(["made.txt"], kept.Left.Keys);
        Assert.Null(LegTreeStand.Read(harness.FileSystem, layout.InstanceDirectory(harness.FileSystem, "gate", null)));
    }

    /// <summary>
    /// A stop while a red leg is proved whose run again left something on its way out cuts the attempt saying what it left
    /// after the step's own words, and carries it on as every step's stop does, for the step's end to say - never dropped
    /// with the stop. Red where the proof's stop answers in its own words alone (LegStepRunner's proof catch).
    /// </summary>
    [Fact]
    public async Task AStopWhileARedLegIsProved_ThatLeftSomething_SaysWhatItLeft()
    {
        const string Left = "'native.part-1', the temporary copy made for 'native', could not be removed: it is held";
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        _ = await AgentAsync(harness, repository);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var red = Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Failed, Red = new DssHarness.Core.Testing.LegRed([new DssHarness.Core.Testing.LegRedTest("Shop.RateTests.Holds")]) }], HarnessExit.CommandFailed, "red");
        var legs = new FakeLegs
        {
            Answer = red,
            Answering = asked =>
            {
                if (asked is TestLegsRequest { Again: not null })
                {
                    stop.Cancel();
                    throw new StoppedLeavingException(Left, stop.Token);
                }

                return null;
            },
        };
        var runner = new TestStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs, harness.ItemAffected, legs, harness.RedProof);

        var result = await runner.RunAsync(Run(new WorkflowStep { Name = "verify", Type = "test", In = "make" }, repository.Path, worksIn: "a1", instance: "rounds#1.items[0].verify"), stop.Token);

        Assert.Equal(
            (false, HarnessExit.Cancelled, $"{LegStepRunner.StoppedWhileProving}. Then, met beside it: {Left}.", Left),
            (result.Passed, result.Exit, result.Error, result.StopLeft));
        Assert.Null(result.Proof);
    }

    /// <summary>Makes agent a1 of the run as its create-agent step does, and answers the run's layout and the agent's worktree.</summary>
    private static async Task<(OrchestratorLayout Layout, string Worktree)> AgentAsync(HarnessFactory harness, TempDirectory repository)
    {
        var layout = await LayoutAsync(harness, repository);
        harness.FileSystem.CreateDirectory(layout.Directory);
        harness.OrchestrationStore.WriteOrchestrator(layout, new OrchestratorRecord { Kind = OrchestratorRecord.KindName, Name = "r1", Model = "flow-engine", Parallel = 2, CreatedAt = DateTimeOffset.UnixEpoch });
        var made = await new CreateAgentRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.AgentService)
            .RunAsync(Run(new WorkflowStep { Name = "make", Type = "create-agent", Agent = "worker.md" }, repository.Path) with { Made = new FlowMadeAgent("a1", "model-one") }, Token);
        Assert.True(made.Passed, made.Error);

        return (layout, harness.OrchestrationStore.ReadAgent(layout, "a1")!.WorktreePath((await harness.ContextLoader.LoadAsync(repository.Path, Token)).Layout)!);
    }

    /// <summary>
    /// A leg step of the main checkout whose leg lacks its project's outputs, with no leg red, answers what the run did about
    /// it - here a question, for the build left no list and no model was found to ask - with its legs and their output kept.
    /// Beside a red leg, or in an agent's worktree, it ends as its legs did.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task ALegWhoseProjectDeclaresNoOutputs_IsPutToTheRun_UnlessALegIsRed_OrTheTreeIsAnAgents(bool red, bool inAnAgent)
    {
        var config = Config(localCopy: false);
        config.Projects.Add(new ProjectConfig { Name = "app", Type = "cmake", Path = "." });
        var (harness, repository) = await RepositoryAsync(config);
        _ = inAnAgent ? (await AgentAsync(harness, repository)).Layout : await LayoutAsync(harness, repository);
        var legs = new FakeLegs
        {
            Answer = Result(
                [
                    new LegEntry { Leg = "native", Verdict = LegVerdict.Unwitnessed, Lacks = BuildLacks.Undeclared },
                    .. red ? [new LegEntry { Leg = "other", Verdict = LegVerdict.Failed }] : Array.Empty<LegEntry>(),
                ],
                LegExit.Unwitnessed,
                "unwitnessed"),
        };
        var fill = new BuildOutputsFill(new NoModel(), harness.ConfigStore, harness.GitClient, harness.GitPublisher, harness.FileSystem, new TestIsolation(), new FoldLedger(harness.OrchestrationStore, harness.FileSystem, TimeProvider.System));
        var runner = new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs, fill);

        var result = await runner.RunAsync(Run(new WorkflowStep { Name = "checks", Type = "build", In = inAnAgent ? "make" : null }, repository.Path, worksIn: inAnAgent ? "a1" : null), Token);

        Assert.Equal(!red && !inAnAgent ? FlowQuestions.BuildOutputs : null, result.Asked?.Kind);
        Assert.Equal(BuildLacks.Undeclared, result.Legs[0].Lacks);
        Assert.NotNull(result.Output);
    }

    /// <summary>A model nobody could ask.</summary>
    private sealed class NoModel : IBuildOutputsReader
    {
        public Task<BuildOutputsProposal> ReadAsync(BuildOutputsAsk ask, CancellationToken cancellationToken) => Task.FromResult(new BuildOutputsProposal([], NotObtained: "there is none"));
    }

    private static LegRunResult Result(IReadOnlyList<LegEntry> entries, int exit, string message)
        => new("build", RunId.New(), "/runs/r", LedgerReport.From(entries, 0), exit, message, Cancelled: false, Unfinished: [], Details: []);

    /// <summary>
    /// A work item's test step whose units are its item's changes' asks, before any of its legs runs, with the units named
    /// for the item and its name as its affected fills it; keeps the ask whole in its directory; gives its legs the ask and
    /// no filter; and answers what each leg chose as its line kept it, under the item - a leg that kept no choice owes one
    /// - with each named unit every leg's runner lists nothing for, where every leg chose.
    /// </summary>
    [Fact]
    public async Task AWorkItemsTestStep_AsksBeforeItsLegsRun_KeepsTheAsk_AndAnswersWhatEachLegChose()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        AffectedNamed[] named = [new("Plan.1", AffectedNamers.Plan), new("Gone.1", AffectedNamers.Plan)];
        var ask = AffectedAsk.NoGraph("items[0]", "a", named, "the run graphs no codebase");
        var native = new AffectedLeg("native", 2, [], [], Whole: true) { WholeBecause = "the run graphs no codebase", Unlisted = ["Gone.1"] };
        var wsl = new AffectedLeg("wsl", 2, [], [], Whole: true) { WholeBecause = "the run graphs no codebase", Unlisted = ["Gone.1"] };
        var oneChose = new FakeLegs { Answer = Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Passed, Affected = native }, new LegEntry { Leg = "wsl", Verdict = LegVerdict.Passed }], HarnessExit.Success, "passed") };
        var bothChose = new FakeLegs { Answer = Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Passed, Affected = native }, new LegEntry { Leg = "wsl", Verdict = LegVerdict.Passed, Affected = wsl }], HarnessExit.Success, "passed") };
        var given = new GivenAsk(ask);
        var step = new WorkflowStep { Name = "verify", Type = "test", FilterFrom = WorkflowStep.FilterFromBoth, Affected = "a" };

        var result = await TestRunner(harness, oneChose, given).RunAsync(Run(step, repository.Path, instance: "items[0].verify") with { Named = named }, Token);

        Assert.True(result.Passed, result.Error);
        Assert.Equal([("items[0].verify", (string?)null, "a")], given.Asked.Select(asked => (asked.Instance, asked.WorksIn, asked.Name)));
        Assert.Equal(named, given.Asked.Single().Named);

        var request = Assert.IsType<TestLegsRequest>(Assert.Single(oneChose.Asked));

        Assert.Empty(request.Filters);

        // The ask as it was asked, the step's filter as a person wrote it beside it: none here.
        var handed = request.Affected!;

        Assert.Equal((ask.Item, ask.Name), (handed.Item, handed.Name));
        Assert.Same(ask.Named, handed.Named);
        Assert.Same(ask.Answer, handed.Answer);
        Assert.Empty(handed.Filters);
        Assert.Null(request.Together);

        var kept = File.ReadAllText(Path.Combine((await LayoutAsync(harness, repository)).InstanceDirectory("items[0].verify", agent: null), OrchestratorLayout.AffectedAskFileName));

        Assert.Equal(ask.Carried(), JsonSerializer.Deserialize<AffectedAsk>(kept, JsonStateFile.Options)!.Carried());

        var affected = result.Affected!;

        Assert.Equal(("items[0]", "items[0]", "a"), (affected.Key, affected.Item, affected.Name));
        Assert.Empty(affected.Units);
        Assert.Equal(named, affected.Named);
        Assert.Equal([("native", true, "the run graphs no codebase")], affected.Legs!.Select(leg => (leg.Leg, leg.Whole, leg.WholeBecause)));
        Assert.Empty(affected.Nowhere);

        var every = await TestRunner(harness, bothChose, new GivenAsk(ask)).RunAsync(Run(step, repository.Path, instance: "items[0].verify") with { Named = named }, Token);

        Assert.Equal(["native", "wsl"], every.Affected!.Legs!.Select(leg => leg.Leg));
        Assert.Equal(["Gone.1"], every.Affected.Nowhere);
    }

    /// <summary>
    /// A work item's test step keeps, under its item, how each unit each leg ran came out - a red unit with each red test of
    /// it and what the step's proof made of it, a unit beside it passed, a leg run whole as one - and nothing of a leg that
    /// chose nothing: what the gate reads as the item's own result; what each leg's reports said of each test, once for its
    /// run, which the gate judges a test of a unit that passed by; and each red test no unit a leg ran holds, once for its
    /// run, which every result of that run reads as red.
    /// </summary>
    [Fact]
    public async Task AWorkItemsTestStep_KeepsHowEachUnitItRanCameOut_EachRedTestWithItsVerdict()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        const string Item = "rounds#1.items[0]";
        var ask = AffectedAsk.NoGraph(Item, "a", [], "the run graphs no codebase");
        var native = new AffectedLeg("native", 2, [new AffectedUnit("Shop.RateTests", AffectedSources.Changes, [], [], []), new AffectedUnit("Shop.PriceTests", AffectedSources.Changes, [], [], [])], [], Whole: false);
        var wsl = new AffectedLeg("wsl", 2, [], [], Whole: true) { WholeBecause = "the run graphs no codebase" };
        var macos = new AffectedLeg("macos", 2, [new AffectedUnit("Shop.RateTests", AffectedSources.Changes, [], [], [])], [], Whole: false);
        var legs = new FakeLegs
        {
            Answer = Result(
                [
                    new LegEntry { Leg = "native", Verdict = LegVerdict.Failed, Affected = native, Red = new DssHarness.Core.Testing.LegRed([new DssHarness.Core.Testing.LegRedTest("Shop.RateTests.Holds", "Shop.RateTests")]), Reported = new DssHarness.Core.Testing.LegReported(["Shop.PriceTests.Holds", "Shop.PriceTests.Skips", "Shop.RateTests.Holds"], skipped: ["Shop.PriceTests.Skips"]) },
                    new LegEntry { Leg = "wsl", Verdict = LegVerdict.Passed, Affected = wsl },
                    new LegEntry { Leg = "macos", Verdict = LegVerdict.Failed, Affected = macos, Red = new DssHarness.Core.Testing.LegRed([new DssHarness.Core.Testing.LegRedTest("Shop.TaxTests.Holds", "Shop.TaxTests")]) },
                ],
                HarnessExit.CommandFailed,
                "red"),
        };
        var step = new WorkflowStep { Name = "verify", Type = "test", FilterFrom = WorkflowStep.FilterFromChanges, Affected = "a" };

        var result = await TestRunner(harness, legs, new GivenAsk(ask)).RunAsync(Run(step, repository.Path, instance: $"{Item}.verify"), Token);

        // The item's own run asks each leg to keep how each test came out, which its reports said beneath.
        Assert.True(Assert.IsType<TestLegsRequest>(legs.Asked[0]).EachTest);
        Assert.Equal(
            [
                ("native", (string?)"Shop.RateTests", AgainOutcomes.Red, "Shop.RateTests.Holds:untold"),
                ("native", "Shop.PriceTests", AgainOutcomes.Passed, string.Empty),
                ("wsl", null, AgainOutcomes.Passed, string.Empty),
                ("macos", "Shop.RateTests", AgainOutcomes.Unreported, string.Empty),
            ],
            result.Affected!.Ran.Select(ran => (ran.Leg, ran.Unit, ran.Came, string.Join(",", ran.Red.Select(red => $"{red.Test}:{red.Verdict}")))));
        Assert.All(result.Affected.Ran, ran => Assert.Equal($"{Item}.verify", ran.By));

        // What each leg's reports said of each test is kept once for its run, beside its results: a leg that kept none, nothing.
        Assert.Equal(
            [("native", "Shop.PriceTests.Holds,Shop.PriceTests.Skips,Shop.RateTests.Holds", "Shop.PriceTests.Skips")],
            result.Affected.Reported.Select(said => (said.Leg, string.Join(",", said.Reported.Tests), string.Join(",", said.Reported.Skipped))));

        // A red test no unit the leg ran holds is kept once for its run, beside its results, never in a unit's; a leg whose
        // every red test is held in a unit it ran, or that ran whole, keeps none.
        Assert.Equal([("macos", "Shop.TaxTests.Holds")], result.Affected.Unplaced.Select(unplaced => (unplaced.Leg, string.Join(",", unplaced.Red.Select(red => red.Test)))));
    }

    /// <summary>
    /// A work item's test step given its filter as a person wrote it, as written, keeps how each leg came out under it as one
    /// result of the leg under that filter, with each test its run named red - never a result keyed by the filter's text,
    /// which names no unit, for which units the filter ran is not known - and what each leg's run's reports said of each
    /// test beside it, in the one shape every run's are kept in; a leg whose line kept none, nothing.
    /// </summary>
    [Fact]
    public async Task AWorkItemsTestStepGivenAPersonsFilter_KeepsOneResultOfEachLegUnderIt_NeverOneKeyedByItsText()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        const string Item = "rounds#1.items[0]";
        var legs = new FakeLegs
        {
            Answer = Result(
                [
                    new LegEntry { Leg = "native", Verdict = LegVerdict.Failed, Red = new DssHarness.Core.Testing.LegRed([new DssHarness.Core.Testing.LegRedTest("Shop.RateTests.Holds", "Shop.RateTests")]), Reported = new DssHarness.Core.Testing.LegReported(["Shop.RateTests.Holds"]) },
                    new LegEntry { Leg = "wsl", Verdict = LegVerdict.Passed },
                ],
                HarnessExit.CommandFailed,
                "red"),
        };
        var step = new WorkflowStep { Name = "verify", Type = "test", Filter = new FlowList(["Shop.*"], Expression: null), Affected = "a" };

        var result = await TestRunner(harness, legs, new GivenAsk(null)).RunAsync(Run(step, repository.Path, instance: $"{Item}.verify") with { KeptUnder = "a" }, Token);

        Assert.Equal(["Shop.*"], Assert.IsType<TestLegsRequest>(legs.Asked[0]).Filters);
        Assert.Equal(
            [("native", (string?)null, true, AgainOutcomes.Red, "Shop.RateTests.Holds"), ("wsl", null, true, AgainOutcomes.Passed, string.Empty)],
            result.Affected!.Ran.Select(ran => (ran.Leg, ran.Unit, ran.Filtered, ran.Came, string.Join(",", ran.Red.Select(red => red.Test)))));

        // No leg listed what it was given, so the entry keeps no leg's listing; what its reports said is kept beside its one
        // result, as every run's is.
        Assert.Null(result.Affected.Legs);
        Assert.Equal([("native", "Shop.RateTests.Holds")], result.Affected.Reported.Select(said => (said.Leg, string.Join(",", said.Reported.Tests))));
    }

    /// <summary>
    /// A work item's own test step given neither names nor a filter runs its legs whole, and asks each to keep how each test
    /// came out all the same, whatever it chose of them: it keeps one result of each leg run whole and, beside it, what each
    /// leg's reports said of each test, which the gate judges a test of that leg by - never "not known" for a run whose reports
    /// said it - and each leg it ran as that leg's whole choice, as it was given no filter, so the gate reads it as having
    /// selected every test of the leg. The same step of no work item, whose results nothing keeps, asks none of it.
    /// </summary>
    [Fact]
    public async Task AWorkItemsTestStepRunningItsLegsWhole_AsksEachToKeepHowEachTestCameOut_AndKeepsWhatTheirReportsSaid()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        const string Item = "rounds#1.items[0]";
        var legs = new FakeLegs
        {
            Answer = Result(
                [new LegEntry { Leg = "native", Verdict = LegVerdict.Passed, Reported = new DssHarness.Core.Testing.LegReported(["Shop.RateTests.Holds", "Shop.RateTests.Skips"], skipped: ["Shop.RateTests.Skips"]) }],
                HarnessExit.Success,
                "passed"),
        };
        var step = new WorkflowStep { Name = "verify", Type = "test", Affected = "a" };

        var result = await TestRunner(harness, legs, new GivenAsk(null)).RunAsync(Run(step, repository.Path, instance: $"{Item}.verify") with { KeptUnder = "a" }, Token);

        Assert.True(result.Passed, result.Error);

        var request = Assert.IsType<TestLegsRequest>(Assert.Single(legs.Asked));

        // Nothing chose among its tests, and it is asked all the same.
        Assert.True(request.EachTest);
        Assert.Empty(request.Filters);
        Assert.Null(request.Together);
        Assert.Null(request.Affected);
        Assert.Equal([("native", (string?)null, AgainOutcomes.Passed)], result.Affected!.Ran.Select(ran => (ran.Leg, ran.Unit, ran.Came)));
        Assert.Equal(
            [("native", "Shop.RateTests.Holds,Shop.RateTests.Skips", "Shop.RateTests.Skips")],
            result.Affected.Reported.Select(said => (said.Leg, string.Join(",", said.Reported.Tests), string.Join(",", said.Reported.Skipped))));

        // Each leg it ran is kept as that leg's whole choice, for it was given no filter: so the gate reads the item as having
        // selected every test of it, judged by how each came out here.
        Assert.Equal(
            [("native", true, (string?)TestStepRunner.GivenNoFilter, false, 0)],
            result.Affected.Legs!.Select(leg => (leg.Leg, leg.Whole, leg.WholeBecause, leg.ByItems, leg.Units.Count)));

        // One whose units are its item's changes', given none - its filterWhen read false - keeps the same under its item,
        // whose choice it owes, handed it by the engine (FlowStepRun.KeptUnder), whatever key it fills.
        var changes = await TestRunner(harness, legs, new GivenAsk(null)).RunAsync(Run(step with { Affected = null }, repository.Path, instance: $"{Item}.verify") with { KeptUnder = "items[0]" }, Token);

        Assert.True(Assert.IsType<TestLegsRequest>(legs.Asked[^1]).EachTest);
        Assert.Equal("items[0]", changes.Affected!.Key);
        Assert.Equal(
            [("native", true, (string?)TestStepRunner.GivenNoFilter)],
            changes.Affected.Legs!.Select(leg => (leg.Leg, leg.Whole, leg.WholeBecause)));
        Assert.Equal([("native", (string?)null, AgainOutcomes.Passed)], changes.Affected.Ran.Select(ran => (ran.Leg, ran.Unit, ran.Came)));

        // A step of no work item keeps no result of its own, so it asks no leg to keep how each test came out.
        var unowned = await TestRunner(harness, legs, new GivenAsk(null)).RunAsync(Run(step, repository.Path), Token);

        Assert.True(unowned.Passed, unowned.Error);
        Assert.False(Assert.IsType<TestLegsRequest>(legs.Asked[^1]).EachTest);
        Assert.Null(unowned.Affected);
    }

    /// <summary>
    /// A work item's test step whose filter read that which tests it reads is not known runs each leg whole for it, saying why, and is the item's own run all the same: it asks each
    /// leg to keep how each test came out, and keeps one result of each leg run whole under the key it filled, which the
    /// gate reads as the item's own result - never nothing, as a step that runs the run's work items together keeps - and
    /// each leg as that leg's whole choice, for what the run's work items kept, so the gate reads it as having selected every
    /// test of the leg.
    /// </summary>
    [Fact]
    public async Task AWorkItemsTestStepRunWholeForWhatItsFilterReadAsNotKnown_KeepsItsResultUnderItsKey_AsTheItemsOwnRun()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        const string Item = "rounds#1.items[0]";
        var legs = new FakeLegs
        {
            Answer = Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Passed }], HarnessExit.Success, "passed"),
        };
        var step = new WorkflowStep { Name = "verify", Type = "test", FilterFrom = WorkflowStep.FilterFromNamed, Affected = "a" };
        var whole = FlowAffectedTestsFile.WholeFor(["it may hold what no one knows"]);

        var result = await TestRunner(harness, legs, new GivenAsk(null)).RunAsync(Run(step, repository.Path, instance: $"{Item}.verify") with { Together = whole, KeptUnder = "a" }, Token);

        Assert.True(result.Passed, result.Error);

        var request = Assert.IsType<TestLegsRequest>(Assert.Single(legs.Asked));

        Assert.Equal(
            "its filter read that it may hold what no one knows",
            request.Together!("native").WholeBecause);
        Assert.Empty(request.Filters);
        Assert.True(request.EachTest);
        Assert.Equal("a", result.Affected!.Key);
        Assert.Equal(
            [("native", true, request.Together!("native").WholeBecause, true, 0)],
            result.Affected.Legs!.Select(leg => (leg.Leg, leg.Whole, leg.WholeBecause, leg.ByItems, leg.Units.Count)));
        Assert.Equal([("native", (string?)null, AgainOutcomes.Passed)], result.Affected.Ran.Select(ran => (ran.Leg, ran.Unit, ran.Came)));
    }

    /// <summary>
    /// What a step's answer keeps in the run's record of affected tests - which its attempt's own entry says is kept nowhere
    /// where its runner never answers - is told by its run alone, by the rule its runner keeps it by: a work item's test step
    /// whose units are its item's changes', its choice; one the engine kept what it is given of under a key - its filter's
    /// units, or under its item every leg it runs whole where its filterWhen read false - how they came out; a route-findings
    /// step, whatever its check names; and nothing for a test step of no work item, one the engine kept nothing under its
    /// key for, whatever key it fills - of no work item, or whose units are its item's changes' run whole for units of no
    /// known giver - one that runs what the work items kept, or a step of another type.
    /// </summary>
    [Theory]
    [InlineData("test", WorkflowStep.FilterFromChanges, "a", "rounds#1.items[0].verify", null, "what it chose of its work item's tests")]
    [InlineData("test", WorkflowStep.FilterFromBoth, "a", "rounds#1.items[0].verify", null, "what it chose of its work item's tests")]
    [InlineData("test", WorkflowStep.FilterFromChanges, "a", "verify", null, null)]
    [InlineData("test", WorkflowStep.FilterFromNamed, "a", "rounds#1.items[0].verify", "a", "how the units it was given came out")]
    [InlineData("test", null, "a", "rounds#1.items[0].verify", "a", "how the units it was given came out")]
    [InlineData("test", WorkflowStep.FilterFromNamed, "a", "rounds#1.items[0].verify", null, null)]
    [InlineData("test", WorkflowStep.FilterFromNamed, "a", "verify", null, null)]
    [InlineData("test", WorkflowStep.FilterFromNamed, null, "rounds#1.items[0].verify", null, null)]
    [InlineData("test", WorkflowStep.FilterFromNamed, null, "rounds#1.items[0].verify", "rounds#1.items[0]", "how the units it was given came out")]
    [InlineData("test", WorkflowStep.FilterFromItems, null, "rounds#1.items[0].verify", null, null)]
    [InlineData("route-findings", null, null, "rounds#1.items[0].verify", null, "whatever its check names")]
    [InlineData("build", null, "a", "rounds#1.items[0].verify", null, null)]
    public void WhatAStepsAnswerKeeps_IsToldByItsRun_AsItsRunnerKeepsIt(string type, string? from, string? key, string instance, string? keptUnder, string? keeps)
    {
        var step = new WorkflowStep { Name = "verify", Type = type, FilterFrom = from, Affected = key };

        Assert.Equal(keeps, (Run(step, "repository", instance: instance) with { KeptUnder = keptUnder }).AnswerKeeps);
    }

    /// <summary>
    /// What a test step's answer keeps, as the engine tells it, is what its runner keeps: a work item's choice where the
    /// runner asks its item's changes - asked of an ask that answers any step, so a step the runner asked that the engine
    /// tells keeps nothing, or the other way, is red - how the units it was given came out where it keeps them under a key,
    /// and nothing else.
    /// </summary>
    [Theory]
    [InlineData(WorkflowStep.FilterFromChanges, "a", "rounds#1.items[0].verify", null)]
    [InlineData(WorkflowStep.FilterFromBoth, "a", "rounds#1.items[0].verify", null)]
    [InlineData(WorkflowStep.FilterFromChanges, "a", "verify", null)]
    [InlineData(WorkflowStep.FilterFromBoth, null, "verify", null)]
    [InlineData(WorkflowStep.FilterFromNamed, "a", "rounds#1.items[0].verify", "a")]
    [InlineData(null, "a", "rounds#1.items[0].verify", "a")]
    [InlineData(WorkflowStep.FilterFromNamed, "a", "rounds#1.items[0].verify", null)]
    [InlineData(WorkflowStep.FilterFromNamed, "a", "verify", null)]
    [InlineData(WorkflowStep.FilterFromNamed, null, "rounds#1.items[0].verify", null)]
    [InlineData(WorkflowStep.FilterFromNamed, null, "rounds#1.items[0].verify", "rounds#1.items[0]")]
    [InlineData(WorkflowStep.FilterFromItems, null, "rounds#1.items[0].verify", null)]
    public async Task WhatATestStepsAnswerKeeps_IsWhatItsRunnerKeeps(string? from, string? key, string instance, string? keptUnder)
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var step = new WorkflowStep { Name = "verify", Type = "test", FilterFrom = from, Affected = key };
        var run = Run(step, repository.Path, instance: instance) with { KeptUnder = keptUnder };

        var result = await TestRunner(harness, new FakeLegs(), new GivenAsk(new AffectedAsk("rounds#1.items[0]", "a", [], AffectedAnswer.None))).RunAsync(run, Token);
        var kept = result.Affected is not { } affected ? null : affected.Item is not null ? FlowStepRun.ChoiceKept : FlowStepRun.OutcomeKept;

        Assert.Equal(run.AnswerKeeps, kept);
    }

    /// <summary>
    /// A work item's test step given names and its filter as a person wrote it beside them - each leg listing both - keeps
    /// each leg's listing as its line kept it, in the shape a work item's choice is kept in, and how each unit it held came
    /// out, with each red test no unit it ran holds kept once for the leg's run: so the gate judges a test only the filter
    /// could have selected from that listing, never as not known, and a test the run named red as red whichever unit is read.
    /// </summary>
    [Fact]
    public async Task AWorkItemsTestStepGivenNamesBesideAPersonsFilter_KeepsEachLegsListingAsAChoiceIsKept()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        const string Item = "rounds#1.items[0]";
        var native = new AffectedLeg("native", 3, [new AffectedUnit("Plan.Tests", AffectedSources.Named, [], [], []), new AffectedUnit("Shop.RateTests", AffectedSources.Filter, [], [], [])], [], Whole: false) { Filters = ["Shop.*"] };
        var legs = new FakeLegs
        {
            Answer = Result(
                [
                    new LegEntry { Leg = "native", Verdict = LegVerdict.Failed, Affected = native, Red = new DssHarness.Core.Testing.LegRed([new DssHarness.Core.Testing.LegRedTest("Shop.RateTests.Holds", "Shop.RateTests"), new DssHarness.Core.Testing.LegRedTest("Other.Tests.Holds", "Other.Tests")]) },
                    new LegEntry { Leg = "wsl", Verdict = LegVerdict.Failed },
                ],
                HarnessExit.CommandFailed,
                "red"),
        };
        var step = new WorkflowStep { Name = "verify", Type = "test", Filter = new FlowList(["Shop.*"], Expression: null), Affected = "a" };

        var result = await TestRunner(harness, legs, new GivenAsk(null)).RunAsync(Run(step, repository.Path, instance: $"{Item}.verify") with { Names = ["Plan.1"], KeptUnder = "a" }, Token);

        // The leg whose build failed listed nothing: it keeps no listing, and the leg that listed keeps its own as its line kept it.
        Assert.Equal([native], result.Affected!.Legs);

        // A red test of a unit the leg did not run is in no unit's result: which of its units its red tests are of is not
        // known, so the unit holding none is unreported, and the test is kept once for the leg's run.
        Assert.Equal(
            [("native", (string?)"Plan.Tests", false, AgainOutcomes.Unreported, string.Empty), ("native", "Shop.RateTests", false, AgainOutcomes.Red, "Shop.RateTests.Holds")],
            result.Affected.Ran.Select(ran => (ran.Leg, ran.Unit, ran.Filtered, ran.Came, string.Join(",", ran.Red.Select(red => red.Test)))));
        Assert.Equal([("native", "Other.Tests.Holds")], result.Affected.Unplaced.Select(unplaced => (unplaced.Leg, string.Join(",", unplaced.Red.Select(red => red.Test)))));
    }

    /// <summary>
    /// A work item's test step whose ask selects nothing - its changes reach no test, and no unit is
    /// named for it - ends skipped before any leg is asked, saying why with its noTests, keeps the ask, and answers its
    /// item's choice with no leg owing one; a step of no work item has nothing to ask of, runs every test of its legs, and
    /// its output says why.
    /// </summary>
    [Fact]
    public async Task AWorkItemsTestStepWhoseAskSelectsNothing_EndsSkipped_AndOneOfNoItemRunsEveryTest()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var legs = new FakeLegs();
        var step = new WorkflowStep { Name = "verify", Type = "test", FilterFrom = WorkflowStep.FilterFromChanges, NoTests = "its change is to the docs alone" };

        var skipped = await TestRunner(harness, legs, new GivenAsk(new AffectedAsk("items[0]", "a", [], AffectedAnswer.None))).RunAsync(Run(step, repository.Path, instance: "items[0].verify"), Token);

        Assert.Equal(
            ("the changes reach no test, and no unit is named for them: its change is to the docs alone", true, HarnessExit.Success),
            (skipped.Skipped, skipped.Passed, skipped.Exit));
        Assert.Empty(legs.Asked);
        Assert.Equal("items[0]", skipped.Affected!.Item);
        Assert.Null(skipped.Affected.Legs);
        Assert.True(File.Exists(Path.Combine((await LayoutAsync(harness, repository)).InstanceDirectory("items[0].verify", agent: null), OrchestratorLayout.AffectedAskFileName)));

        var unasked = await TestRunner(harness, legs, new GivenAsk(null)).RunAsync(Run(step, repository.Path), Token);

        Assert.True(unasked.Passed, unasked.Error);
        Assert.Null(unasked.Affected);
        Assert.Null(unasked.Skipped);
        Assert.Equal(TestStepRunner.NotAsked, unasked.Output![TestStepRunner.NotAskedKey]!.GetValue<string>());

        var request = Assert.IsType<TestLegsRequest>(Assert.Single(legs.Asked));

        Assert.Empty(request.Filters);
        Assert.Null(request.Affected);
    }

    /// <summary>
    /// A remedy's test step that is there to mend a leg's build runs though its changes choose no test: that leg is built, and the output says it was seen to
    /// build - and of a test it is there to mend, whether it ran and passed. Red where such a step is skipped, or where a leg that passed says so of a test its reports do not name.
    /// </summary>
    [Fact]
    public async Task ARemedysTestStep_BuildsTheLegWhoseBuildItMends_AndSaysWhetherWhatItMendsRanAndPassed()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var legs = new FakeLegs { Answer = Result([new LegEntry { Leg = "native", Verdict = LegVerdict.SkippedNotSelected }], HarnessExit.Success, "skipped") };
        var step = new WorkflowStep { Name = "verify", Type = "test", FilterFrom = WorkflowStep.FilterFromBoth };
        var asked = new GivenAsk(new AffectedAsk("items[0]", "a", [], AffectedAnswer.None));

        var built = await TestRunner(harness, legs, asked).RunAsync(Run(step, repository.Path, instance: "items[0].verify") with { ToMend = [new("native", null, null, Build: true)] }, Token);

        Assert.Null(built.Skipped);
        Assert.Equal(["native"], Assert.IsType<TestLegsRequest>(Assert.Single(legs.Asked)).Affected!.Builds);
        Assert.Equal("""[{"leg":"native","test":null,"came":"passed"}]""", built.Output![FlowOlderFailure.Mended]!.ToJsonString());

        legs = new FakeLegs { Answer = Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Passed, Reported = new DssHarness.Core.Testing.LegReported(["Cart.Adds"]) }], HarnessExit.Success, "passed") };
        var ran = await TestRunner(harness, legs, new GivenAsk(null)).RunAsync(Run(step, repository.Path) with { ToMend = [new("native", "Cart.Adds", "Cart"), new("native", "Cart.Rounds", "Cart")] }, Token);

        Assert.Equal("""[{"leg":"native","test":"Cart.Adds","came":"passed"},{"leg":"native","test":"Cart.Rounds","came":"notRun"}]""", ran.Output![FlowOlderFailure.Mended]!.ToJsonString());
    }

    /// <summary>
    /// The test step of a remedy that is there to mend a leg whose run failed and named no test runs that leg whole, though its changes or its item choose nothing there, and what
    /// it is given on another leg stays as it was. The failure is gone only where the leg's tests ran: never where it was built and ran none.
    /// </summary>
    /// <param name="chosen">What chooses the step's tests.</param>
    [Theory]
    [InlineData("changes")]
    [InlineData("names")]
    [InlineData("filter")]
    [InlineData("items")]
    public async Task ARemedysTestStep_RunsTheLegWholeWhoseRunNamedNoTest_AndABuildAloneMendsNothingThere(string chosen)
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var step = new WorkflowStep { Name = "verify", Type = "test" };
        step = chosen switch
        {
            "changes" => step with { FilterFrom = WorkflowStep.FilterFromChanges },
            "filter" => step with { Filter = new FlowList(["Smoke*"], Expression: null) },
            _ => step,
        };
        var run = Run(step, repository.Path, instance: "items[0].verify") with
        {
            ToMend = [new("native", null, null)],
            Names = chosen == "names" ? ["Plan.1"] : [],
            Together = chosen == "items" ? FlowAffectedTestsFile.Together([]) : null,
        };
        var asked = new GivenAsk(chosen == "changes" ? new AffectedAsk("items[0]", "a", [], AffectedAnswer.None) : null);

        foreach (var (verdict, came) in new[] { (LegVerdict.Passed, "passed"), (LegVerdict.SkippedNotSelected, "notRun") })
        {
            var legs = new FakeLegs { Answer = Result([new LegEntry { Leg = "native", Verdict = verdict }], HarnessExit.Success, "it ended") };
            var ended = await TestRunner(harness, legs, asked).RunAsync(run, Token);
            var request = Assert.IsType<TestLegsRequest>(Assert.Single(legs.Asked));

            Assert.Null(ended.Skipped);
            Assert.Empty(request.Filters);
            Assert.Equal($$"""[{"leg":"native","test":null,"came":"{{came}}"}]""", ended.Output![FlowOlderFailure.Mended]!.ToJsonString());

            if (chosen == "changes")
            {
                Assert.Equal("mended: its run as a whole is what failed, naming no test, and this work is there to mend it", AffectedTests.WholeBy(request.AskOn("native")!)!.Said);
                Assert.Null(AffectedTests.WholeBy(request.AskOn("other")!));
            }
            else
            {
                var (own, other) = (request.Together!("native"), request.Together("other"));

                Assert.Equal((true, null), (own.Whole, own.Problem()));
                Assert.Null(own.Line("native")!.Problem());
                Assert.Equal((false, chosen == "items"), (other.Whole, other.RunsNothing));
                Assert.Equal(chosen == "names" ? ["Plan.1"] : [], other.Named);
                Assert.Equal(chosen == "filter" ? ["Smoke*"] : [], other.Filters);
            }
        }
    }

    /// <summary>
    /// The test step of a remedy whose <c>legs</c> leave out the leg that showed the red runs that leg too, for what it is there to mend there alone, and the leg's line says why. What
    /// its own legs are given stays as it was, and its item's record holds no choice of the other. Red where the step runs the legs it names: the test is never seen.
    /// </summary>
    /// <param name="chosen">What chooses the step's own tests.</param>
    [Theory]
    [InlineData("changes")]
    [InlineData("names")]
    [InlineData("filter")]
    [InlineData("items")]
    [InlineData("nothing")]
    public async Task ARemedysTestStepThatNamesOtherLegs_RunsTheLegThatShowedTheRed_ForThatAlone(string chosen)
    {
        var config = Config(localCopy: false);
        config.Legs["other"] = config.Legs["native"];
        config.Legs["third"] = config.Legs["native"];
        var (harness, repository) = await RepositoryAsync(config);
        var step = new WorkflowStep { Name = "verify", Type = "test", Legs = ["native"], SkipBuild = true };
        step = chosen switch
        {
            "changes" => step with { FilterFrom = WorkflowStep.FilterFromChanges },
            "filter" => step with { Filter = new FlowList(["Smoke*"], Expression: null) },
            _ => step,
        };
        var run = Run(step, repository.Path, instance: "items[0].verify") with
        {
            ToMend = [new("other", "Cart.Adds", "Cart"), new("third", null, null, Build: true), new("gone", "Cart.Adds", "Cart")],
            Names = chosen == "names" ? ["Plan.1"] : [],
            Together = chosen == "items" ? FlowAffectedTestsFile.Together([new FlowAffectedTests("kept", ["Kept.1"], "named", default)]) : null,
        };
        var ask = new AffectedAsk("items[0]", "a", [new AffectedNamed("Cart", AffectedNamers.Plan)], AffectedAnswer.None);
        var native = new AffectedLeg("native", 1, [], [], Whole: false) { Unlisted = ["Cart"] };
        var other = new AffectedLeg("other", 1, [], [], Whole: false);
        var legs = new FakeLegs
        {
            Answer = Result(
                [
                    new LegEntry { Leg = "native", Verdict = LegVerdict.Passed, Affected = native },
                    new LegEntry { Leg = "other", Verdict = LegVerdict.Passed, Affected = other, Reported = new DssHarness.Core.Testing.LegReported(["Cart.Adds"]) },
                    new LegEntry { Leg = "third", Verdict = LegVerdict.SkippedNotSelected },
                ],
                HarnessExit.Success,
                "passed"),
        };

        var ended = await TestRunner(harness, legs, new GivenAsk(chosen == "changes" ? ask : null)).RunAsync(run, Token);

        var request = Assert.IsType<TestLegsRequest>(Assert.Single(legs.Asked));
        Assert.Equal(["native", "other", "third"], request.LegNames!);
        Assert.False(request.SkipBuild);
        Assert.Empty(request.Filters);

        // The leg that showed the red: that test alone, and why.
        var beside = request.AskOn("other")!;
        Assert.Equal((null, null), (beside.Problem(), request.TogetherOn("other")));
        Assert.Equal(["Cart"], beside.Named.Select(one => one.Unit));
        Assert.Empty(beside.Filters);
        Assert.Null(AffectedTests.WholeBy(beside));
        Assert.EndsWith(
            "; its step names other legs, and this one ran only for what this work is there to mend there: the test 'Cart.Adds'",
            new AffectedLeg("other", 1, [], beside.Answer.Doubts, Whole: false).Describe());

        // The one whose build failed: that build, and no test.
        Assert.Equal(["third"], request.AskOn("third")!.Builds);
        Assert.True(request.AskOn("third")!.SelectsNothing);

        // The step's own leg: what it was given before.
        Assert.Equal(chosen == "changes" ? "items[0]" : null, request.AskOn("native")?.Item);
        IReadOnlyList<string> named = chosen switch { "names" => ["Plan.1"], "items" => ["Kept.1"], _ => [] };
        IReadOnlyList<string> filters = chosen == "filter" ? ["Smoke*"] : [];
        Assert.Equal(named, request.TogetherOn("native")?.Named ?? []);
        Assert.Equal(filters, request.TogetherOn("native")?.Filters ?? []);

        Assert.Equal(
            """[{"leg":"other","test":"Cart.Adds","came":"passed"},{"leg":"third","test":null,"came":"passed"},{"leg":"gone","test":"Cart.Adds","came":"notRun"}]""",
            ended.Output![FlowOlderFailure.Mended]!.ToJsonString());

        if (chosen == "changes")
        {
            Assert.Equal(["native"], ended.Affected!.Legs!.Select(leg => leg.Leg));
            Assert.Empty(ended.Affected.Nowhere);
        }
    }

    /// <summary>
    /// A leg nothing is kept for is never built, so one whose build a remedy is there to mend runs all the same: a build nobody made is never seen to pass.
    /// </summary>
    [Fact]
    public async Task ARemedysTestStep_RunsTheLegWhoseBuildItMends_WhereNothingIsKeptForIt()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var legs = new FakeLegs();
        var step = new WorkflowStep { Name = "verify", Type = "test" };

        _ = await TestRunner(harness, legs, new GivenAsk(null)).RunAsync(Run(step, repository.Path) with { Together = FlowAffectedTestsFile.Together([]), ToMend = [new("native", null, null, Build: true)] }, Token);

        var request = Assert.IsType<TestLegsRequest>(Assert.Single(legs.Asked));

        Assert.Equal((false, true), (request.Together!("native").RunsNothing, request.Together("other").RunsNothing));
    }

    /// <summary>
    /// A test step that runs what the run's work items kept runs the red test a remedy is there to mend beside it, by its unit, on the leg that showed it alone: also where no item
    /// kept it, or anything, there. Red where the step is handed what the items kept and no more: the test does not run.
    /// </summary>
    /// <param name="kept">Whether the items kept something.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARemedysTestStep_OfTheRunsWorkItems_RunsTheTestItMendsBesideWhatTheyKept(bool kept)
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var legs = new FakeLegs();
        var step = new WorkflowStep { Name = "gate", Type = "test", FilterFrom = WorkflowStep.FilterFromItems };
        var together = FlowAffectedTestsFile.Together(kept ? [new FlowAffectedTests("kept", ["Named.1"], "named", default)] : []);

        _ = await TestRunner(harness, legs, new GivenAsk(null)).RunAsync(Run(step, repository.Path) with { Together = together, ToMend = [new("native", "Cart.Adds", "Cart")] }, Token);

        var request = Assert.IsType<TestLegsRequest>(Assert.Single(legs.Asked));

        Assert.Equal(kept ? ["Named.1", "Cart"] : ["Cart"], request.Together!("native").Named);
        Assert.Equal(kept ? ["Named.1"] : [], request.Together("other").Named);
    }

    /// <summary>
    /// A work item's test step whose changes the graph reaches no test of is not skipped where a leg of it is to be asked
    /// first - one no shard strategy serves, which runs whole, saying so - and is where every leg's runner can choose; a
    /// change a unit chosen was chosen for, by the program it runs, is not kept as one that reaches no test.
    /// </summary>
    [Theory]
    [InlineData("cargo", false)]
    [InlineData("pytest", true)]
    public async Task AWorkItemsTestStepWhoseChangesReachNoTest_IsSkippedOnlyWhereEachLegsRunnerCanChoose(string runner, bool skipped)
    {
        var config = Config(localCopy: false);
        var leg = config.Legs["native"];
        config.Legs["native"] = new LegConfig { Os = leg.Os, Processor = leg.Processor, Config = leg.Config, Test = new TestConfig { All = new TestInvocation { Runner = runner, SuccessPattern = "passed" } } };
        var (harness, repository) = await RepositoryAsync(config);
        var change = new DssHarness.Core.Testing.Affected.AffectedChange("src/lib.rs");
        var notes = new DssHarness.Core.Testing.Affected.AffectedChange("notes.rs");
        var native = new AffectedLeg("native", 1, [new AffectedUnit("clamp", AffectedSources.Changes, [], [change], [new AffectedStep("x", "x", "changed")])], [], Whole: false);
        var legs = new FakeLegs { Answer = Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Passed, Affected = native }], HarnessExit.Success, "passed") };
        var step = new WorkflowStep { Name = "verify", Type = "test", FilterFrom = WorkflowStep.FilterFromChanges };
        var ask = new AffectedAsk("items[0]", "a", [], AffectedAnswer.None with { Changes = [change, notes], Untested = [new AffectedUntested(change, []), new AffectedUntested(notes, [])] });

        var result = await TestRunner(harness, legs, new GivenAsk(ask)).RunAsync(Run(step, repository.Path, instance: "items[0].verify"), Token);

        Assert.Equal(skipped, result.Skipped is not null);
        Assert.Equal(skipped ? 0 : 1, legs.Asked.Count);
        Assert.Equal<DssHarness.Core.Testing.Affected.AffectedChange>(skipped ? [change, notes] : [notes], result.Affected!.Untested.Select(untested => untested.Change));
    }

    /// <summary>
    /// A step that runs the run's work items together asks nothing of any item: it gives its legs what the record kept,
    /// leg by leg, and no filter.
    /// </summary>
    [Fact]
    public async Task ATestStepOfTheRunsWorkItemsTogether_GivesEachLegWhatTheRecordKeptOnIt()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var legs = new FakeLegs();
        var given = new GivenAsk(null);
        var step = new WorkflowStep { Name = "gate", Type = "test", FilterFrom = WorkflowStep.FilterFromItems };
        var together = FlowAffectedTestsFile.Together([new FlowAffectedTests("kept", ["Named.1"], "named", default)]);

        var result = await TestRunner(harness, legs, given).RunAsync(Run(step, repository.Path) with { Together = together }, Token);

        Assert.True(result.Passed, result.Error);
        Assert.Empty(given.Asked);
        Assert.Null(result.Affected);

        var request = Assert.IsType<TestLegsRequest>(Assert.Single(legs.Asked));

        Assert.Empty(request.Filters);
        Assert.Equal(["Named.1"], request.Together!("native").Named);
        Assert.Empty(request.Together("native").Units);

        // A step of the run's work items together is no item's own run: no leg is asked to keep how each test came out.
        Assert.False(request.EachTest);
    }

    /// <summary>
    /// The names a test step's filter expression read under filterFrom named - an agent's - are given each leg by name, to be
    /// found in its listing as the gate finds them, and never as its runner's filter; a filter a person wrote out as a list
    /// is given its runner as written, and never looked up; and one an expression read back from the run's record beside
    /// names is given each leg with them, listed under as written, never as a name and never beside them as the legs' filter.
    /// </summary>
    [Fact]
    public async Task ATestStepsNamesAreFoundInEachLegsListing_AndAPersonsFilterIsGivenAsWritten()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var legs = new FakeLegs();
        var step = new WorkflowStep { Name = "verify", Type = "test" };

        var result = await TestRunner(harness, legs, new GivenAsk(null)).RunAsync(Run(step, repository.Path) with { Names = ["Plan.1", "Built.2"] }, Token);

        Assert.True(result.Passed, result.Error);

        var request = Assert.IsType<TestLegsRequest>(Assert.Single(legs.Asked));
        var given = request.Together!("native");

        Assert.Empty(request.Filters);
        Assert.Equal((true, 0, 0), (given.Step, given.Units.Count, given.Filters.Count));
        Assert.Equal(["Plan.1", "Built.2"], given.Named);

        var written = await TestRunner(harness, legs, new GivenAsk(null)).RunAsync(Run(step with { Filter = new FlowList(["Smoke*"], Expression: null) }, repository.Path), Token);

        Assert.True(written.Passed, written.Error);

        var asWritten = Assert.IsType<TestLegsRequest>(legs.Asked[^1]);

        Assert.Equal(["Smoke*"], asWritten.Filters);
        Assert.Null(asWritten.Together);

        var both = await TestRunner(harness, legs, new GivenAsk(null)).RunAsync(
            Run(step with { Filter = new FlowList(["Smoke*"], Expression: null) }, repository.Path) with { Names = ["Plan.1"] },
            Token);

        Assert.True(both.Passed, both.Error);

        var beside = Assert.IsType<TestLegsRequest>(legs.Asked[^1]);
        var together = beside.Together!("native");

        Assert.Empty(beside.Filters);
        Assert.Equal((true, 0), (together.Step, together.Units.Count));
        Assert.Equal(["Plan.1"], together.Named);
        Assert.Equal(["Smoke*"], together.Filters);
    }

    /// <summary>
    /// Under filterFrom both, a filter a person wrote out as a list is carried by the work item's ask to each leg's runner as
    /// written, to list what it selects beside what the changes choose - never given beside the ask as the legs' filter,
    /// which the test service refuses, and never named for the item.
    /// </summary>
    [Fact]
    public async Task UnderBoth_APersonsFilter_IsCarriedByTheAsk_NeverGivenBesideIt()
    {
        var (harness, repository) = await RepositoryAsync(Config(localCopy: false));
        var legs = new FakeLegs();
        var step = new WorkflowStep { Name = "verify", Type = "test", FilterFrom = WorkflowStep.FilterFromBoth, Filter = new FlowList(["Smoke*"], Expression: null) };
        var ask = new AffectedAsk("items[0]", "a", [], AffectedAnswer.None);

        var result = await TestRunner(harness, legs, new GivenAsk(ask)).RunAsync(Run(step, repository.Path, instance: "items[0].verify"), Token);

        Assert.True(result.Passed, result.Error);
        Assert.Null(result.Skipped);

        var request = Assert.IsType<TestLegsRequest>(Assert.Single(legs.Asked));

        Assert.Empty(request.Filters);
        Assert.Equal(["Smoke*"], request.Affected!.Filters);
        Assert.Empty(request.Affected.Named);
        Assert.Equal(["Smoke*"], result.Affected!.Filters);
    }

    /// <summary>The test step's runner over <paramref name="legs"/>, asking an item's changes of <paramref name="asks"/>.</summary>
    private static TestStepRunner TestRunner(HarnessFactory harness, FakeLegs legs, IItemAffected asks)
        => new(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs, asks, legs, harness.RedProof);

    /// <summary>An item's ask as a test gives it, the same for every step, keeping what each step asked it with.</summary>
    private sealed class GivenAsk(AffectedAsk? ask) : IItemAffected
    {
        /// <summary>What each step asked with, in order.</summary>
        public List<(string Instance, string? WorksIn, string Name, IReadOnlyList<AffectedNamed> Named)> Asked { get; } = [];

        public Task<AffectedAsk?> AskAsync(FlowRunPlace place, HarnessContext context, string instance, FlowItems items, string? worksIn, string name, IReadOnlyList<AffectedNamed> named, CancellationToken cancellationToken)
        {
            Asked.Add((instance, worksIn, name, named));
            return Task.FromResult(ask);
        }
    }

    /// <summary>Every leg use case at once: keeps each request it is asked, and answers each with what the test gives it.</summary>
    private sealed class FakeLegs : IBuildLegs, ITestLegs, IRunnerLegs, IMutationLegs
    {
        /// <summary>Each request asked, in order.</summary>
        public List<LegCommandRequest> Asked { get; } = [];

        /// <summary>What every run answers.</summary>
        public LegRunResult Answer { get; init; } = Result([new LegEntry { Leg = "native", Verdict = LegVerdict.Passed }], HarnessExit.Success, "passed");

        /// <summary>What a run answers by what it was asked, where it says; <see cref="Answer"/> where it says null.</summary>
        public Func<LegCommandRequest, LegRunResult?>? Answering { get; init; }

        /// <summary>What the leg service says to the request's watch while the run goes.</summary>
        public Action<ILegRunWatch>? WhileItRuns { get; init; }

        /// <summary>The process scope the last run ran under; null where it ran under none.</summary>
        public ProcessScope? Scope { get; private set; }

        public Task<LegRunResult> RunAsync(BuildLegsRequest request, RunId run, CancellationToken cancellationToken = default) => Answered(request);

        public Task<LegRunResult> RunAsync(TestLegsRequest request, RunId run, CancellationToken cancellationToken = default) => Answered(request);

        public Task<LegRunResult> RunAsync(RunnerLegsRequest request, RunId run, CancellationToken cancellationToken = default) => Answered(request);

        public Task<LegRunResult> RunAsync(MutationLegsRequest request, RunId run, CancellationToken cancellationToken = default) => Answered(request);

        public Task<UseCaseResult<ArmListing>> ListAsync(MutationLegsRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("a step never lists arms");

        public Task<LegRunResult> CheckBeforeAdmissionAsync(RunnerLegsRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("a step never checks a run's legs alone: only a WSL distribution is asked to");

        private Task<LegRunResult> Answered(LegCommandRequest request)
        {
            Asked.Add(request);
            Scope = ProcessScope.Current;
            WhileItRuns?.Invoke(request.Watch!);
            return Task.FromResult(Answering?.Invoke(request) ?? Answer);
        }
    }
}
