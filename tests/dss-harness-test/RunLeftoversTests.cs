using System.Text.Json.Nodes;
using DssHarness.Core.Application;
using DssHarness.Core.Execution;
using DssHarness.Core.Hosts;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Space;
using DssHarness.Core.Sync;
using DssHarness.Core.Worktrees;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>The end of a run takes away, asking nobody, what runs that are done left; a run that can be gone on with keeps everything, and is said.</summary>
public sealed class RunLeftoversTests
{
    private const string Ends = """
        name: flow
        steps:
          - name: one
            type: orient
        """;

    private const string Waits = """
        name: flow
        steps:
          - name: ask
            type: pause
            question: go on?
            options: [go]
        """;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// The end of a run takes away the copies it and an earlier run that is done kept, which a cut-off end leaves, and says what it
    /// freed in its document, beside its records and in its state.
    /// </summary>
    [Fact]
    public async Task TheEndOfARun_TakesWhatEarlierDoneRunsLeft_AndSaysIt()
    {
        var (repository, runner) = await FlowServiceTests.RepositoryAsync(Ends);
        using var disposed = repository;
        runner.On("one", FlowStepResult.Ended(passed: true, 0));
        Assert.Equal(0, (await RunAsync(repository, runner, "r0", leftovers: null)).ExitCode);
        var copy = await CopyInAsync(repository, "r0");

        var outcome = await RunAsync(repository, runner, "r1", Leftovers(repository));

        Assert.Equal(0, outcome.ExitCode);
        Assert.False(Directory.Exists(copy));
        var freed = JsonNode.Parse(outcome.Data.Single())!["freed"]!;
        Assert.True(freed["bytes"]!.GetValue<long>() > 0);
        Assert.Equal(copy, Path.GetFullPath(Assert.Single(freed["removed"]!.AsArray())!["path"]!.GetValue<string>()));
        Assert.Empty(freed["left"]!.AsArray());
        Assert.Empty(freed["unfinishedRuns"]!.AsArray());
        var kept = JsonNode.Parse(await File.ReadAllTextAsync(FlowServiceTests.RunOf(repository, "r1").FreedFile, Token))!;
        Assert.Contains("the copy 'advisor' of run 'r0'", Assert.Single(kept["said"]!.AsArray())!.GetValue<string>(), StringComparison.Ordinal);
    }

    /// <summary>A run that waits for its person keeps the copy it goes on with; the end of another says since when it stands, what its builds came to and what gives it up.</summary>
    [Fact]
    public async Task ARunThatIsNotDone_KeepsAll_AndIsSaidAtTheEndOfAnother()
    {
        var (repository, runner) = await FlowServiceTests.RepositoryAsync(Waits);
        using var disposed = repository;
        runner.On("one", FlowStepResult.Ended(passed: true, 0));
        Assert.Equal(FlowExit.Paused, (await RunAsync(repository, runner, "r0", Leftovers(repository))).ExitCode);
        Assert.False(File.Exists(FlowServiceTests.RunOf(repository, "r0").FreedFile));
        var copy = await CopyInAsync(repository, "r0");
        TestAdvice.WriteWorkflow(repository.Tree, FlowServiceTests.Workflow, Ends);

        var freed = JsonNode.Parse((await RunAsync(repository, runner, "r1", Leftovers(repository))).Data.Single())!["freed"]!;

        Assert.True(Directory.Exists(copy));
        Assert.Empty(freed["removed"]!.AsArray());
        var stands = Assert.Single(freed["unfinishedRuns"]!.AsArray())!;
        Assert.Equal(("r0", "Paused", "dssharness delete-orchestrator r0"), (stands["run"]!.GetValue<string>(), stands["status"]!.GetValue<string>(), stands["givesUp"]!.GetValue<string>()));

        // No build is recorded: the copy, which holds files, was not walked to count them.
        Assert.Equal(0, stands["builtBytes"]!.GetValue<long>());
    }

    /// <summary>A copy of the person's own, on a branch, in the folder of a done run too, is none of the run's, and stays.</summary>
    [Fact]
    public async Task AWorktreeOnABranch_InTheFolderOfADoneRun_Stays()
    {
        var (repository, runner) = await FlowServiceTests.RepositoryAsync(Ends);
        using var disposed = repository;
        runner.On("one", FlowStepResult.Ended(passed: true, 0));
        _ = await RunAsync(repository, runner, "r0", leftovers: null);
        var own = Path.Combine(FlowServiceTests.RunOf(repository, "r0").TempDirectory, "own");
        Assert.True((await repository.Harness.GitClient.RunAsync(repository.Path, ["worktree", "add", "-b", "mine", own], cancellationToken: Token)).Succeeded);

        var taken = await Leftovers(repository).TakeAsync(repository.Path, ending: null, Token);

        Assert.Empty(taken.Removals);
        Assert.True(Directory.Exists(own));
    }

    /// <summary>While something works in the main tree nothing waits for it: the copy is left, said, and goes the next time.</summary>
    [Fact]
    public async Task WhileTheMainTreeIsHeld_TheCopyStays_AndGoesTheNextTime()
    {
        var (repository, runner) = await FlowServiceTests.RepositoryAsync(Ends);
        using var disposed = repository;
        runner.On("one", FlowStepResult.Ended(passed: true, 0));
        _ = await RunAsync(repository, runner, "r0", leftovers: null);
        var copy = await CopyInAsync(repository, "r0");
        var leftovers = Leftovers(repository);

        using (await MainTreeWriteLock.TakeAsync(repository.Path, Token))
        {
            var left = Assert.Single((await Task.Run(() => leftovers.TakeAsync(repository.Path, ending: null, Token), Token)).Removals);

            Assert.False(left.Gone);
            Assert.True(Directory.Exists(copy));
        }

        Assert.True(Assert.Single((await leftovers.TakeAsync(repository.Path, ending: null, Token)).Removals).Gone);
        Assert.False(Directory.Exists(copy));
    }

    /// <summary>An interrupt ends it, takes nothing more, and is said.</summary>
    [Fact]
    public async Task AnInterrupt_LeavesTheRest_AndIsSaid()
    {
        var (repository, runner) = await FlowServiceTests.RepositoryAsync(Ends);
        using var disposed = repository;
        runner.On("one", FlowStepResult.Ended(passed: true, 0));
        _ = await RunAsync(repository, runner, "r0", leftovers: null);
        var copy = await CopyInAsync(repository, "r0");

        var taken = await Leftovers(repository).TakeAsync(repository.Path, ending: null, new CancellationToken(canceled: true));

        Assert.True(taken.CutOff);
        Assert.True(Directory.Exists(copy));
        Assert.Contains("the end of the next run takes the rest", Assert.Single(taken.Lines()), StringComparison.Ordinal);
    }

    /// <summary>Each host is asked of the copies it keeps of trees that are gone; one that fails is said, and the others' are taken.</summary>
    [Fact]
    public async Task CopiesHostsKeepOfTreesThatAreGone_Go_AndOneHostThatFailsKeepsNoOther()
    {
        var (repository, _) = await FlowServiceTests.RepositoryAsync(Ends);
        using var disposed = repository;
        var copies = Substitute.For<IHostCopyRemover>();
        copies.HostsHoldingGone(Arg.Any<HarnessContext>()).Returns(["ssh one", "ssh two"]);
        copies.RemoveGoneAsync(Arg.Any<HarnessContext>(), "ssh one", false, Arg.Any<CancellationToken>())
            .Returns(HostCopyRemoval.None with { Removed = [(new HostCopyEntry("w", "ssh one", "~/src/app.worktree-w", "/work/w"), 5000L)] });
        copies.RemoveGoneAsync(Arg.Any<HarnessContext>(), "ssh two", false, Arg.Any<CancellationToken>())
            .Returns<Task<HostCopyRemoval>>(_ => throw new HarnessException(HarnessExit.Refused, "no route to it."));

        var taken = await Leftovers(repository, copies).TakeAsync(repository.Path, ending: null, Token);

        Assert.Equal([("ssh one", true, (string?)null), ("ssh two", false, "no route to it")], taken.Removals.Select(removal => (removal.Host!, removal.Gone, removal.Why)));
        Assert.Equal(5000, taken.FreedBytes);
    }

    /// <summary>Asked for room on one machine, no other is asked: neither a host for this one's disk, nor another host for one's.</summary>
    /// <param name="on">The machine.</param>
    /// <param name="asked">The host asked; null for none.</param>
    [Theory]
    [InlineData(SpaceMachines.Here, null)]
    [InlineData("ssh one", "ssh one")]
    public async Task RoomOnOneMachine_AsksNoOther(string on, string? asked)
    {
        var (repository, runner) = await FlowServiceTests.RepositoryAsync(Ends);
        using var disposed = repository;
        runner.On("one", FlowStepResult.Ended(passed: true, 0));
        _ = await RunAsync(repository, runner, "r0", leftovers: null);
        var copy = await CopyInAsync(repository, "r0");
        var hosts = new List<string>();
        var copies = Substitute.For<IHostCopyRemover>();
        copies.HostsHoldingGone(Arg.Any<HarnessContext>()).Returns(["ssh one", "ssh two"]);
        copies.RemoveGoneAsync(Arg.Any<HarnessContext>(), Arg.Do<string>(hosts.Add), false, Arg.Any<CancellationToken>()).Returns(HostCopyRemoval.None);

        _ = await Leftovers(repository, copies).TakeAsync(repository.Path, ending: null, Token, on);

        Assert.Equal(asked is null ? [] : [asked], hosts);
        Assert.Equal(asked is not null, Directory.Exists(copy));
    }

    private static Task<CommandOutcome> RunAsync(FlowServiceTests.Repository repository, FlowServiceTests.SteppedRunner runner, string run, RunLeftovers? leftovers)
        => FlowServiceTests.Service(repository.Harness, runner, leftovers: leftovers)
            .RunAsync(repository.Path, FlowServiceTests.Workflow, run, inputs: null, json: true, cancellationToken: Token)
            .WaitAsync(TestBound.Hang, Token);

    /// <summary>The copy an advisor of <paramref name="run"/> reads, as it stands where nothing took it away.</summary>
    private static async Task<string> CopyInAsync(FlowServiceTests.Repository repository, string run)
    {
        var place = FlowServiceTests.RunOf(repository, run).AdvisorCopy(1);
        var head = (await repository.Harness.GitClient.RunAsync(repository.Path, ["rev-parse", "HEAD"], cancellationToken: Token)).StandardOutput.Trim();
        var made = await repository.Harness.WorktreeService.CreateCopyAsync(repository.Path, place, head, Token);

        Assert.True(made.Succeeded, made.Outcome.Message);
        return Path.GetFullPath(place);
    }

    private static RunLeftovers Leftovers(FlowServiceTests.Repository repository, IHostCopyRemover? copies = null)
    {
        var (harness, files, git) = (repository.Harness, repository.Harness.FileSystem, repository.Harness.GitClient);

        return new RunLeftovers(
            harness.ContextLoader,
            harness.OrchestrationStore,
            harness.Identity,
            harness.AgentService,
            harness.OrchestrationLog,
            harness.WorktreeService,
            copies ?? harness.HostCopies,
            new UnusedVariants(
                harness.ContextLoader,
                new RepositoryTrees(git, harness.LocalTransport, files, harness.Platform),
                new BuildsSpace(files, harness.RunLock, new RepositoryLoss(git, files, harness.Platform, harness.Output), TimeProvider.System),
                new KeptCopiesSpace(harness.LocalTransport, harness.RunLock, files, new RepositoryLoss(git, files, harness.Platform, harness.Output), harness.Output, harness.Identity),
                new HostVariantRecord(files),
                new HostCopyRecord(files, harness.Platform.PathComparison),
                new SyncedCopiesSpace(harness.LocalTransport, files),
                new HostPlaces(files, harness.Platform),
                files,
                new RecordingInspector(host => new HostReport { Host = host, Reason = "no route to it" }),
                new ScriptedHostCommands((_, _) => throw new InvalidOperationException("no host is asked here")),
                harness.Output,
                TimeProvider.System),
            files,
            harness.Output,
            TimeProvider.System);
    }
}
