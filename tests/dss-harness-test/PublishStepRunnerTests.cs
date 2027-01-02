using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Ci;
using DssHarness.Core.Git;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Schemas;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// The push and pull-request steps over a real repository: a push sends the commit the run recorded, else the one it
/// started on, to the main checkout's branch on the remote - the one the step names, else the one the run's branch goes
/// to - never forced, answering whether the remote's branch moved, and refuses a detached HEAD, a run with no commit and a
/// remote it cannot name; a pull request of that branch is found where
/// one is open and opened where none is, on the repository the remote's address names, against the base the step names
/// or the remote's default, its body written for the forge's tool to read - the forge itself scripted.
/// </summary>
public sealed class PublishStepRunnerTests
{
    private static readonly WorkflowDefinition Definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
        name: flow
        steps:
          - name: push
            type: push
          - name: pr
            type: pull-request
            title: the run's work
            body: body.md
            dependsOn: [push]
        """);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A push runs the repository's push hooks inside the isolation of the agents' work - its git started by the mechanism -
    /// and answers it; where this machine has none, required fails it 14 with nothing pushed, saying why and the remedy.
    /// </summary>
    [Fact]
    public async Task APush_RunsItsHooksInsideTheIsolation_AndIsRefusedWhereThereIsNone()
    {
        using var temp = new TempDirectory();
        using var remote = new TempDirectory();
        var kit = await PushingToAsync(temp, remote);

        var refused = await Push(kit, isolation: TestIsolation.UnavailableToExecutions("bubblewrap is not here", "install it")).RunAsync(await StartedHereAsync(kit, PushStep()), Token);

        Assert.Equal(
            (false, HarnessExit.ToolMissing, "'push' is refused: agentPolicy.isolation is \"required\" and bubblewrap is not here, so no hook of the repository's runs over the agents' work here; install it. Nothing was pushed."),
            (refused.Passed, refused.Exit, refused.Error));
        Assert.Equal(string.Empty, (await kit.Harness.RunGitAsync(remote.Path, ["--git-dir=.", "for-each-ref", "refs/heads/work"], Token)).StandardOutput.Trim());

        var mechanism = new PassThroughMechanism();
        var pushed = await Push(kit, isolation: TestIsolation.Under(mechanism)).RunAsync(await StartedHereAsync(kit, PushStep()), Token);

        Assert.True(pushed.Passed, pushed.Error);
        Assert.Single(mechanism.Profiles);
        Assert.Equal("""{"mode":"required","mechanism":"test","version":"1.0"}""", pushed.Output!["isolation"]!.ToJsonString());
        Assert.Equal(await HeadAsync(kit), (await kit.Harness.RunGitAsync(remote.Path, ["--git-dir=.", "rev-parse", "refs/heads/work"], Token)).StandardOutput.Trim());
    }

    /// <summary>
    /// Under a mechanism git neither commits nor pushes in, as Windows' container, a push no hook stands for is made by git
    /// alone under required, its answer saying so - a commit's hook is none of a push's - and one a pre-push hook stands for is
    /// refused naming it, with nothing pushed.
    /// </summary>
    [Fact]
    public async Task WhereGitPushesNothingInside_APushWithNoHookIsMadeByGitAlone_AndOneWithAHookIsRefused()
    {
        using var temp = new TempDirectory();
        using var remote = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await PushingToAsync(temp, remote);
        var mechanism = new PassThroughMechanism() { AnchorCost = "git makes no lock file there" };
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(mechanism)), kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null);
        var hooks = Directory.CreateDirectory(Path.Combine(kit.Main, ".git", "hooks")).FullName;
        await File.WriteAllTextAsync(Path.Combine(hooks, "pre-commit"), "#!/bin/sh\nexit 1\n", Token);
        await File.WriteAllTextAsync(Path.Combine(hooks, "pre-push"), "#!/bin/sh\nexit 1\n", Token);

        var refused = await Push(kit, isolation: isolation).RunAsync(await StartedHereAsync(kit, PushStep()), Token);

        Assert.Equal((false, HarnessExit.ToolMissing), (refused.Passed, refused.Exit));
        Assert.Contains($" and the push runs the hook '{Path.Combine(hooks, "pre-push")}', which nothing may run outside, so ", refused.Error, StringComparison.Ordinal);
        Assert.Equal(string.Empty, (await kit.Harness.RunGitAsync(remote.Path, ["--git-dir=.", "for-each-ref", "refs/heads/work"], Token)).StandardOutput.Trim());

        File.Delete(Path.Combine(hooks, "pre-push"));
        var pushed = await Push(kit, isolation: isolation).RunAsync(await StartedHereAsync(kit, PushStep()), Token);

        Assert.True(pushed.Passed, pushed.Error);
        Assert.Empty(mechanism.Commands);
        Assert.Equal("""{"mode":"required","none":"no hook of a push\u0027s is there, so git alone made the push, with every hook off: nothing the agents wrote ran"}""", pushed.Output!["isolation"]!.ToJsonString());
        Assert.Equal(await HeadAsync(kit), (await kit.Harness.RunGitAsync(remote.Path, ["--git-dir=.", "rev-parse", "refs/heads/work"], Token)).StandardOutput.Trim());
    }

    /// <summary>
    /// A push to a remote over ssh reaches the user's SSH agent inside the isolation, and one to any other remote none; and
    /// what its hooks made in the tree's git directory that no git may go on over ends the step failed, saying what was
    /// pushed, or that it was there already.
    /// </summary>
    [Fact]
    public async Task APushOverSsh_ReachesTheAgent_AndOneWhoseHooksMadeAPointer_EndsFailed()
    {
        using var temp = new TempDirectory();
        using var remote = new TempDirectory();
        var kit = await PushingToAsync(temp, remote);
        var made = "'x' was made while it ran";
        var local = TestIsolation.Under(new PassThroughMechanism(), () => made);

        var pushed = await Push(kit, isolation: local).RunAsync(await StartedHereAsync(kit, PushStep()), Token);

        Assert.Equal(
            (false, HarnessExit.CommandFailed, $"'push' pushed {await HeadAsync(kit)} to origin's 'work', and {made}."),
            (pushed.Passed, pushed.Exit, pushed.Error));
        Assert.False(Assert.Single(local.Executions).ReachesSshAgent);

        // Run again, the commit is there already, and the step says so.
        var again = await Push(kit, isolation: TestIsolation.Under(new PassThroughMechanism(), () => made)).RunAsync(await StartedHereAsync(kit, PushStep()), Token);

        Assert.Equal($"'push' found {await HeadAsync(kit)} already on origin's 'work', and {made}.", again.Error);

        await kit.Harness.RunGitAsync(kit.Main, ["remote", "add", "far", "git@example.com:team/r.git"], Token);
        var far = TestIsolation.UnavailableToExecutions("bubblewrap is not here", "install it");
        _ = await Push(kit, isolation: far).RunAsync(await StartedHereAsync(kit, PushStep() with { Remote = "far" }), Token);

        Assert.True(Assert.Single(far.Executions).ReachesSshAgent);
    }

    /// <summary>
    /// A push of a run that committed nothing sends the commit it started on to the branch of its name on the remote the
    /// run's branch goes to and answers that it moved it; run again, it pushes what is pushed already and answers that it
    /// did not; a commit the run's commit step recorded after it is a fast-forward the remote's branch moves on by.
    /// </summary>
    [Fact]
    public async Task APush_SendsWhatTheRunStartedOn_ThenWhatItCommitted_AndRunAgainMovesNothing()
    {
        using var temp = new TempDirectory();
        using var remote = new TempDirectory();
        var kit = await PushingToAsync(temp, remote);
        var start = await HeadAsync(kit);

        var first = await Push(kit).RunAsync(Run(kit, PushStep(), start: start), Token);
        var again = await Push(kit).RunAsync(Run(kit, PushStep(), start: start), Token);

        Assert.True(first.Passed, first.Error);
        Assert.Equal($$$"""{"pushed":true,"remote":"origin","branch":"work","sha":"{{{start}}}","isolation":{"mode":"required","none":"the test asked none"}}""", first.Output!.ToJsonString());
        Assert.Equal($$$"""{"pushed":false,"remote":"origin","branch":"work","sha":"{{{start}}}","isolation":{"mode":"required","none":"the test asked none"}}""", again.Output!.ToJsonString());
        Assert.Equal(start, (await kit.Harness.RunGitAsync(remote.Path, ["--git-dir=.", "rev-parse", "refs/heads/work"], Token)).StandardOutput.Trim());
        Assert.Empty(JsonSchemaSubset.Problems(JsonNode.Parse(WorkflowStepTypes.Find("push")!.Output!)!, first.Output));

        await kit.Harness.RunGitAsync(kit.Main, ["commit", "--quiet", "--allow-empty", "-m", "more"], Token);
        var more = await HeadAsync(kit);
        await RecordedAsync(kit, start, more);
        var onward = await Push(kit).RunAsync(Run(kit, PushStep(), start: start), Token);

        Assert.Equal($$$"""{"pushed":true,"remote":"origin","branch":"work","sha":"{{{more}}}","isolation":{"mode":"required","none":"the test asked none"}}""", onward.Output!.ToJsonString());
    }

    /// <summary>
    /// A push sends the commit the run's commit step recorded, never what the branch names by then: a commit made on top of
    /// it since - by a hook, by a build working in the main checkout - and one HEAD moved to that stands elsewhere alike stay
    /// off the remote, and a run that committed nothing pushes the commit it started on, not one made after.
    /// </summary>
    [Fact]
    public async Task APush_SendsTheCommitTheRunRecorded_NeverWhatTheBranchNamesLater()
    {
        using var temp = new TempDirectory();
        using var remote = new TempDirectory();
        var kit = await PushingToAsync(temp, remote);
        var start = await HeadAsync(kit);
        await kit.Harness.RunGitAsync(kit.Main, ["commit", "--quiet", "--allow-empty", "-m", "made after the run started"], Token);

        var unrecorded = await Push(kit).RunAsync(Run(kit, PushStep(), start: start), Token);

        Assert.Equal((true, start), (unrecorded.Passed, unrecorded.Output!["sha"]!.GetValue<string>()));
        Assert.Equal(start, (await kit.Harness.RunGitAsync(remote.Path, ["--git-dir=.", "rev-parse", "refs/heads/work"], Token)).StandardOutput.Trim());

        var committed = await HeadAsync(kit);
        await RecordedAsync(kit, start, committed);
        await kit.Harness.RunGitAsync(kit.Main, ["commit", "--quiet", "--allow-empty", "-m", "a hook's, on top"], Token);
        var onTop = await Push(kit).RunAsync(Run(kit, PushStep(), start: start), Token);
        await kit.Harness.RunGitAsync(kit.Main, ["reset", "--quiet", "--hard", start], Token);
        await kit.Harness.RunGitAsync(kit.Main, ["commit", "--quiet", "--allow-empty", "-m", "a hook's, elsewhere"], Token);
        var elsewhere = await Push(kit).RunAsync(Run(kit, PushStep(), start: start), Token);

        Assert.Equal(
            [(true, true, committed), (true, false, committed)],
            new[] { onTop, elsewhere }.Select(pushed => (pushed.Passed, pushed.Output!["pushed"]!.GetValue<bool>(), pushed.Output["sha"]!.GetValue<string>())));
        Assert.Equal(committed, (await kit.Harness.RunGitAsync(remote.Path, ["--git-dir=.", "rev-parse", "refs/heads/work"], Token)).StandardOutput.Trim());
    }

    /// <summary>
    /// A commit of config.json alone, which a step of the run made after its commit step, is the run's newest and is pushed.
    /// Red where only a commit step's is kept (FoldLedger.OwnAsync).
    /// </summary>
    [Fact]
    public async Task APush_SendsTheCommitOfConfigJson_ThatAStepMadeLast()
    {
        using var temp = new TempDirectory();
        using var remote = new TempDirectory();
        var kit = await PushingToAsync(temp, remote);
        var start = await HeadAsync(kit);
        await kit.Harness.RunGitAsync(kit.Main, ["commit", "--quiet", "--allow-empty", "-m", "the commit step's"], Token);
        var committed = await HeadAsync(kit);
        await RecordedAsync(kit, start, committed);
        await kit.Harness.RunGitAsync(kit.Main, ["commit", "--quiet", "--allow-empty", "-m", "config.json's"], Token);
        var own = await HeadAsync(kit);
        var ledger = new FoldLedger(kit.Harness.OrchestrationStore, kit.Harness.FileSystem, TimeProvider.System);
        await ledger.OwnAsync(kit.Layout, kit.Harness.GitClient, kit.Main, "build", 1, committed, [1], own, Token);
        await ledger.OwnAsync(kit.Layout, kit.Harness.GitClient, kit.Main, "build", 2, committed, [1], own, Token);

        var pushed = await Push(kit).RunAsync(Run(kit, PushStep(), start: start), Token);

        Assert.Equal((true, own), (pushed.Passed, pushed.Output!["sha"]!.GetValue<string>()));
        Assert.Equal([committed, own], kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Commits.Select(commit => commit.Sha));
    }

    /// <summary>
    /// The newest commit is the one git's history holds last, however late another is written down: a commit of config.json
    /// found after another step committed on it, and a set staged before a commit made meanwhile, which HEAD took since. Red
    /// where the order they are written in, or staged in, says it (FoldLedger.OwnAsync, FoldLedger.Committed).
    /// </summary>
    [Fact]
    public async Task APush_SendsTheNewestCommitByGitsHistory_NotTheOneWrittenDownLast()
    {
        using var temp = new TempDirectory();
        using var remote = new TempDirectory();
        var kit = await PushingToAsync(temp, remote);
        var start = await HeadAsync(kit);
        var ledger = new FoldLedger(kit.Harness.OrchestrationStore, kit.Harness.FileSystem, TimeProvider.System);
        var fold = await ledger.IntendAsync(kit.Layout, kit.Main, "fold", 1, "fold", "a1", new AgentPlanned([], [], [], [], null) { Written = ["b.txt"] }, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        var early = ledger.Staging(kit.Layout, "early", 1, start, [new FlowCommitPath("b.txt", null)], [fold]);

        var own = await MadeAsync("config.json's, just before a stop");
        var later = await MadeAsync("another step's, on it");
        await RecordedAsync(kit, own, later);
        await ledger.OwnAsync(kit.Layout, kit.Harness.GitClient, kit.Main, "build", 1, start, [1], own, Token);
        var first = await Push(kit).RunAsync(Run(kit, PushStep(), start: start), Token);

        var last = await MadeAsync("the early set's, by hand");
        ledger.Committed(kit.Layout, early, last);
        var second = await Push(kit).RunAsync(Run(kit, PushStep(), start: start), Token);

        Assert.Equal([(true, later), (true, last)], new[] { first, second }.Select(pushed => (pushed.Passed, pushed.Output!["sha"]!.GetValue<string>())));
        Assert.Equal(
            [("c1", "early", FlowCommitEntry.Unstaged, null), ("c2", "commit", FlowCommitEntry.Committed, later), ("c3", "early", FlowCommitEntry.Committed, last)],
            kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Commits.Select(commit => (commit.Id, commit.Instance, commit.State, commit.Sha)));

        async Task<string> MadeAsync(string message)
        {
            await kit.Harness.RunGitAsync(kit.Main, ["commit", "--quiet", "--allow-empty", "-m", message], Token);
            return await HeadAsync(kit);
        }
    }

    /// <summary>A push goes to the remote the step names, where it names one, not to the one the run's branch goes to.</summary>
    [Fact]
    public async Task APush_GoesToTheRemoteTheStepNames()
    {
        using var temp = new TempDirectory();
        using var remote = new TempDirectory();
        using var other = new TempDirectory();
        var kit = await PushingToAsync(temp, remote);
        await kit.Harness.RunGitAsync(other.Path, ["init", "--bare", "--quiet", "."], Token);
        await kit.Harness.RunGitAsync(kit.Main, ["remote", "add", "mirror", other.Path], Token);

        var pushed = await Push(kit).RunAsync(await StartedHereAsync(kit, PushStep() with { Remote = "mirror" }), Token);

        Assert.Equal("mirror", pushed.Output!["remote"]!.GetValue<string>());
        Assert.Equal(await HeadAsync(kit), (await kit.Harness.RunGitAsync(other.Path, ["--git-dir=.", "rev-parse", "refs/heads/work"], Token)).StandardOutput.Trim());
        Assert.False((await kit.Harness.GitClient.RunAsync(remote.Path, ["--git-dir=.", "rev-parse", "--verify", "--quiet", "refs/heads/work"], cancellationToken: Token)).Succeeded);
    }

    /// <summary>
    /// A push the remote refuses - its branch moved on since - fails the step (20) in git's own words, and the remote's
    /// branch stays where it was: nothing is forced.
    /// </summary>
    [Fact]
    public async Task APushTheRemoteRefuses_FailsTheStep_AndForcesNothing()
    {
        using var temp = new TempDirectory();
        using var remote = new TempDirectory();
        var kit = await PushingToAsync(temp, remote);
        var start = await HeadAsync(kit);
        _ = await Push(kit).RunAsync(Run(kit, PushStep(), start: start), Token);
        await kit.Harness.RunGitAsync(kit.Main, ["checkout", "--quiet", "-b", "theirs"], Token);
        await kit.Harness.RunGitAsync(kit.Main, ["commit", "--quiet", "--allow-empty", "-m", "theirs"], Token);
        await kit.Harness.RunGitAsync(kit.Main, ["push", "--quiet", "--force", "origin", "theirs:refs/heads/work"], Token);
        var theirs = await HeadAsync(kit);
        await kit.Harness.RunGitAsync(kit.Main, ["checkout", "--quiet", "work"], Token);
        await kit.Harness.RunGitAsync(kit.Main, ["commit", "--quiet", "--allow-empty", "-m", "ours"], Token);
        var ours = await HeadAsync(kit);
        await RecordedAsync(kit, start, ours);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => Push(kit).RunAsync(Run(kit, PushStep(), start: start), Token));

        Assert.Equal(HarnessExit.CommandFailed, refused.ExitCode);
        Assert.StartsWith($"git did not push {ours} to origin's 'work': [rejected]", refused.Message, StringComparison.Ordinal);
        Assert.Equal(theirs, (await kit.Harness.RunGitAsync(remote.Path, ["--git-dir=.", "rev-parse", "refs/heads/work"], Token)).StandardOutput.Trim());
    }

    /// <summary>A push git refuses, whose hooks a <c>dotnet</c> could not run in, fails the step with that beside git's words: the hook's own do not say it.</summary>
    [Fact]
    public async Task ARefusedPush_SaysWhatKeptItsHooksDotnetFromRunning()
    {
        using var temp = new TempDirectory();
        using var remote = new TempDirectory();
        var kit = await PushingToAsync(temp, remote);
        var publisher = Substitute.For<IGitPublisher>();
        publisher.PushAsync(default!, default!, default!, default!, default, default, Token).ReturnsForAnyArgs(Task.FromException<bool>(new HarnessException(HarnessExit.CommandFailed, "git did not push: the hook says no")));

        var refused = await Push(kit, publisher, TestIsolation.Under(new PassThroughMechanism(), unreadied: ".NET SDK 1 has run nothing")).RunAsync(await StartedHereAsync(kit, PushStep()), Token);

        Assert.Equal((false, HarnessExit.CommandFailed, "git did not push: the hook says no. .NET SDK 1 has run nothing."), (refused.Passed, refused.Exit, refused.Error));
    }

    /// <summary>
    /// A push git did not answer before its git ran is unmeasured whatever its hooks could not have done, for none ran; one it
    /// did not answer after ends the step in its own words, with what kept the hooks from running beside them.
    /// </summary>
    [Fact]
    public async Task APushGitDidNotAnswer_BeforeItRan_IsUnmeasured_WhateverItsHooksCouldNotDo()
    {
        using var temp = new TempDirectory();
        using var remote = new TempDirectory();
        var kit = await PushingToAsync(temp, remote);
        var publisher = Substitute.For<IGitPublisher>();
        var runs = false;
        publisher.PushAsync(default!, default!, default!, default!, default, default, Token, null).ReturnsForAnyArgs(call =>
        {
            if (runs)
            {
                call.Arg<Action?>()!();
            }

            return Task.FromException<bool>(GitFailure.Of("git gave no answer"));
        });
        var steps = new FlowStepRunners([Push(kit, publisher, TestIsolation.Under(new PassThroughMechanism(), unreadied: ".NET SDK 1 has run nothing"))], kit.Harness.GraphSyncs);
        var step = await StartedHereAsync(kit, PushStep());

        var before = await Assert.ThrowsAsync<HarnessException>(() => steps.RunAsync(step, Token));
        runs = true;
        var after = await steps.RunAsync(step, Token);

        Assert.Equal((DssHarness.Core.Execution.LegExit.InputsMoved, true, "git gave no answer. It says nothing of the work."), (before.ExitCode, before.NotAnswered, before.Message));
        Assert.Equal((false, GitFailure.Exit, "git gave no answer. .NET SDK 1 has run nothing."), (after.Passed, after.Exit, after.Error));
    }

    /// <summary>
    /// The step's own remote is the one pushed to; one the repository does not have, none that is the one the run's
    /// branch goes to, no remote at all, a branch with no commit yet and a detached HEAD are each refused (13), and
    /// nothing is pushed.
    /// </summary>
    [Fact]
    public async Task APushWithNoRemoteItCanName_OrFromADetachedHead_IsRefused_NothingPushed()
    {
        using var temp = new TempDirectory();
        using var remote = new TempDirectory();
        var kit = await PushingToAsync(temp, remote);
        var publisher = Substitute.For<IGitPublisher>();

        var unknown = await Push(kit, publisher).RunAsync(await StartedHereAsync(kit, PushStep() with { Remote = "elsewhere" }), Token);
        await kit.Harness.RunGitAsync(kit.Main, ["remote", "rename", "origin", "one"], Token);
        await kit.Harness.RunGitAsync(kit.Main, ["remote", "add", "two", remote.Path], Token);
        var unnamed = await Push(kit, publisher).RunAsync(await StartedHereAsync(kit, PushStep()), Token);
        await kit.Harness.RunGitAsync(kit.Main, ["remote", "remove", "one"], Token);
        await kit.Harness.RunGitAsync(kit.Main, ["remote", "remove", "two"], Token);
        var none = await Push(kit, publisher).RunAsync((await StartedHereAsync(kit, PushStep())).ByKey(), Token);
        await kit.Harness.RunGitAsync(kit.Main, ["remote", "add", "origin", remote.Path], Token);
        await kit.Harness.RunGitAsync(kit.Main, ["checkout", "--quiet", "--orphan", "fresh"], Token);
        var unborn = await Push(kit, publisher).RunAsync((await StartedHereAsync(kit, PushStep())).ByKey(), Token);
        await kit.Harness.RunGitAsync(kit.Main, ["checkout", "--quiet", "--force", "work"], Token);
        await kit.Harness.RunGitAsync(kit.Main, ["checkout", "--quiet", "--detach"], Token);
        var detached = await Push(kit, publisher).RunAsync((await StartedHereAsync(kit, PushStep())).ByKey(), Token);

        Assert.All([unknown, unnamed, none, unborn, detached], refused => Assert.Equal((false, HarnessExit.Refused), (refused.Passed, refused.Exit)));
        Assert.Equal("'push' pushes the commit the run made on 'fresh', and it has made none there and started on none. Nothing was pushed.", unborn.Error);
        Assert.Equal("'push' pushes to 'elsewhere', which is not a remote of this repository (origin): name one of them, or add it. Nothing was pushed.", unknown.Error);
        Assert.Equal(
            "'push' pushes to the remote the run's branch goes to, and none is that one (the push step names none, the branch tracks none, and none is origin): name one on the step. Nothing was pushed.",
            unnamed.Error);
        Assert.Equal("'push' pushes to the remote the run's branch goes to, and the repository has no remote: name one on the step. Nothing was pushed.", none.Error);
        Assert.Equal("'push' pushes the branch the main checkout is on, and its HEAD is detached: check out the run's branch, then resume. Nothing was pushed.", detached.Error);
        Assert.Empty(publisher.ReceivedCalls());
    }

    /// <summary>
    /// A machine with no room for any one git a push starts - each question it asks first, then the push itself - costs the
    /// step a retry: it ends unmeasured with nothing on the remote, and run again it pushes. From the moment the push runs,
    /// what it did is not known, and the step ends by what was raised, never run again for it.
    /// </summary>
    [Fact]
    public async Task APushTheMachineDidNotAnswer_IsRunAgain_UntilItsGitRuns()
    {
        using var temp = new TempDirectory();
        using var remote = new TempDirectory();
        NoRoomAt machine = null!;
        var kit = await OrchestrationKit.PrepareAsync(temp, processes: inner => machine = new NoRoomAt(inner));
        await kit.Harness.RunGitAsync(kit.Main, ["checkout", "--quiet", "-b", "work"], Token);
        await kit.Harness.RunGitAsync(remote.Path, ["init", "--bare", "--quiet", "."], Token);
        await kit.Harness.RunGitAsync(kit.Main, ["remote", "add", "origin", remote.Path], Token);
        var step = await StartedHereAsync(kit, PushStep());
        var steps = new FlowStepRunners([Push(kit)], kit.Harness.GraphSyncs);

        machine.Fails(0);
        Assert.True((await steps.RunAsync(step, Token)).Output!["pushed"]!.GetValue<bool>());
        var push = machine.Asked.ToList().FindIndex(request => request.Arguments.Contains("push")) + 1;
        Assert.True(push > 1, $"the push was start {push}");

        for (var at = 1; at <= push; at++)
        {
            await kit.Harness.RunGitAsync(remote.Path, ["--git-dir=.", "update-ref", "-d", "refs/heads/work"], Token);
            machine.Fails(at);
            var unmeasured = await Assert.ThrowsAsync<HarnessException>(() => steps.RunAsync(step, Token));

            Assert.Equal((DssHarness.Core.Execution.LegExit.InputsMoved, true, at), (unmeasured.ExitCode, unmeasured.NotAnswered, machine.Asked.Count));
            Assert.Empty((await kit.Harness.RunGitAsync(remote.Path, ["--git-dir=.", "for-each-ref"], Token)).StandardOutput);

            machine.Fails(0);
            Assert.True((await steps.RunAsync(step, Token)).Output!["pushed"]!.GetValue<bool>());
        }

        machine.Fails(push, onceStarted: true);
        Assert.True((await Assert.ThrowsAsync<ProgramStartException>(() => steps.RunAsync(step, Token))).NoRoom);
    }

    /// <summary>
    /// A machine with no room for the forge's tool, as an open pull request is looked for or as one is opened, costs the step
    /// a retry; from the moment the call that opens it runs, the step ends by what was raised.
    /// </summary>
    [Fact]
    public async Task APullRequestTheMachineDidNotAnswer_IsRunAgain_UntilTheCallThatOpensItRuns()
    {
        using var temp = new TempDirectory();
        var kit = await ForgedAsync(temp);
        NoRoomAt machine = null!;
        var steps = new FlowStepRunners([PullRequests(kit, [], null, inner => machine = new NoRoomAt(inner), Exited(0, "[]\n"))], kit.Harness.GraphSyncs);
        var step = Run(kit, PullRequestStep(), body: "the body\n");

        foreach (var at in new[] { 1, 2 })
        {
            machine.Fails(at);
            var unmeasured = await Assert.ThrowsAsync<HarnessException>(() => steps.RunAsync(step, Token));

            Assert.Equal((DssHarness.Core.Execution.LegExit.InputsMoved, true), (unmeasured.ExitCode, unmeasured.NotAnswered));
            Assert.Equal(at == 1 ? ["list"] : ["list", "create"], machine.Asked.Select(request => request.Arguments[1]));
        }

        machine.Fails(2, onceStarted: true);
        Assert.True((await Assert.ThrowsAsync<ProgramStartException>(() => steps.RunAsync(step, Token))).NoRoom);
    }

    /// <summary>A push is given the step's time limit where it says one, and its own where it does not.</summary>
    [Fact]
    public async Task APush_IsGivenTheStepsLimit_ElseItsOwn()
    {
        using var temp = new TempDirectory();
        using var remote = new TempDirectory();
        var kit = await PushingToAsync(temp, remote);
        var publisher = Substitute.For<IGitPublisher>();

        _ = await Push(kit, publisher).RunAsync(await StartedHereAsync(kit, PushStep() with { TimeoutMinutes = 3 }), Token);
        _ = await Push(kit, publisher).RunAsync(await StartedHereAsync(kit, PushStep()), Token);

        var head = await HeadAsync(kit);
        await publisher.Received(1).PushAsync(kit.Main, "origin", head, "work", TimeSpan.FromMinutes(3), null, Arg.Any<CancellationToken>(), Arg.Any<Action?>());
        await publisher.Received(1).PushAsync(kit.Main, "origin", head, "work", null, null, Arg.Any<CancellationToken>(), Arg.Any<Action?>());
    }

    /// <summary>
    /// With none open, a pull request is opened from the run's branch to the remote's default branch on the repository
    /// the remote's address names - its title the step's, its body the text the engine filled, written to the step's
    /// directory for the forge's tool to read - and the step answers its number and address, created; each call of the
    /// forge given the step's limit, else its own, and a draft opened as one; each started in the step's own directory,
    /// never the main checkout, git told to look for no repository above it.
    /// </summary>
    [Fact]
    public async Task APullRequest_IsOpenedWhereNoneIsOpen_OnTheRemotesRepository_AgainstItsDefault()
    {
        using var temp = new TempDirectory();
        var kit = await ForgedAsync(temp);
        var requests = new List<ProcessRequest>();
        var created = Exited(0, "Creating pull request for work into main\n\nhttps://github.com/acme/widgets/pull/42\n");
        var runner = PullRequests(kit, requests, null, Exited(0, "[]\n"), created, Exited(0, "[]\n"), created);

        var opened = await runner.RunAsync(Run(kit, PullRequestStep(), body: "the body\n"), Token);
        _ = await runner.RunAsync(Run(kit, PullRequestStep() with { Draft = true, TimeoutMinutes = 2 }, body: "the body\n"), Token);

        var bodyFile = kit.Layout.InstancePullRequestBodyFile(kit.Harness.FileSystem, "pr");
        Assert.True(opened.Passed, opened.Error);
        Assert.Equal("""{"number":42,"url":"https://github.com/acme/widgets/pull/42","created":true}""", opened.Output!.ToJsonString());
        Assert.Empty(JsonSchemaSubset.Problems(JsonNode.Parse(WorkflowStepTypes.Find("pull-request")!.Output!)!, opened.Output));
        Assert.Equal(
            [
                ["pr", "list", "--state", "open", "--json", "number,url,isCrossRepository", "--repo", "github.com/acme/widgets", "--base", "main", "--head", "work", "--limit", "100"],
                ["pr", "create", "--repo", "github.com/acme/widgets", "--base", "main", "--head", "work", "--title", "the run's work", "--body-file", bodyFile],
                ["pr", "list", "--state", "open", "--json", "number,url,isCrossRepository", "--repo", "github.com/acme/widgets", "--base", "main", "--head", "work", "--limit", "100"],
                ["pr", "create", "--repo", "github.com/acme/widgets", "--base", "main", "--head", "work", "--title", "the run's work", "--body-file", bodyFile, "--draft"],
            ],
            requests.Select(request => request.Arguments.ToArray()));
        Assert.All(requests, request => Assert.Contains(
            PublisherCommands.All,
            command => command.Program == GhProcess.Executable && request.Arguments.Take(command.Leading.Count).SequenceEqual(command.Leading)));
        Assert.Equal([GhProcess.Limit, GhProcess.Limit, TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(2)], requests.Select(request => request.Timeout));
        Assert.All(requests, request => Assert.Equal(
            (Path.GetDirectoryName(bodyFile), Path.GetDirectoryName(Path.GetDirectoryName(bodyFile))),
            (request.WorkingDirectory, request.Environment["GIT_CEILING_DIRECTORIES"])));
        Assert.Equal("the body\n", File.ReadAllText(bodyFile));
    }

    /// <summary>
    /// The pull request a run opens says, below the text its step was given, each test the run's legs did not run for the isolation they ran inside, with those legs: whoever
    /// judges the work there reads that nothing proved them.
    /// </summary>
    [Fact]
    public async Task APullRequest_SaysWhichTestsTheRunDidNotRun_ForTheyNeedAnIsolationOfTheirOwn()
    {
        using var temp = new TempDirectory();
        var kit = await ForgedAsync(temp);
        var leg = new FlowStepLeg("linux", "passed", NotRunIsolated: ["*.ContainerTests"]);
        var tested = new FlowStepRecord("test", "test", false, "Done", 1, 1, [], [], Type: "test", Measure: new FlowStepMeasure(Attempts: [new FlowStepAttempt(1, Outcome: "Done", Legs: [leg])], Totals: new FlowStepTotals()));
        kit.Harness.OrchestrationStore.WriteFlow(
            kit.Layout,
            new FlowFile(FlowState.CurrentSchema, OrchestrationKit.Orchestrator, "flow", "digest", new Dictionary<string, string>(), "Running", new FlowBudgetRecord(0, 0, 0), 0, [tested], [], DateTimeOffset.UnixEpoch));

        var forge = PullRequests(kit, [], null, Exited(0, "[]\n"), Exited(0, "https://github.com/acme/widgets/pull/42\n"), Exited(0, "[]\n"), Exited(0, "https://github.com/acme/widgets/pull/42\n"));
        var opened = await forge.RunAsync(Run(kit, PullRequestStep(), body: "the body\n"), Token);

        Assert.True(opened.Passed, opened.Error);
        Assert.Equal(
            "the body\n\n## Tests that were not run\n\n1 test(s) needed an isolation of its own, and the run worked inside one. Nothing here proves them; a run outside, as CI's is, has to:\n\n- `*.ContainerTests` (`linux`)\n",
            File.ReadAllText(kit.Layout.InstancePullRequestBodyFile(kit.Harness.FileSystem, "pr")));

        // The step's own text takes all a forge takes and more: it is cut, and what was not run is said all the same.
        _ = await forge.RunAsync(Run(kit, PullRequestStep(), body: string.Concat(Enumerable.Repeat("a line of the plan\n", 5000))), Token);
        var said = File.ReadAllText(kit.Layout.InstancePullRequestBodyFile(kit.Harness.FileSystem, "pr"));
        Assert.InRange(said.Length, PullRequestStepRunner.BodyLimit - 200, PullRequestStepRunner.BodyLimit);
        Assert.Contains("a line of the plan\n\nThe rest of this text was left out, for a pull request takes no longer one: the run's own records hold it.\n\n## Tests that were not run\n", said, StringComparison.Ordinal);
    }

    /// <summary>A title longer than a forge takes, or of several lines, opens the pull request all the same: cut at a word on one line, and said whole at the head of its text.</summary>
    [Fact]
    public async Task ALongTitle_IsCutAtAWord_AndSaidWholeInTheText()
    {
        using var temp = new TempDirectory();
        var kit = await ForgedAsync(temp);
        var requests = new List<ProcessRequest>();
        var title = string.Join(' ', Enumerable.Repeat("word", 40)) + "\nand more";

        var opened = await PullRequests(kit, requests, null, Exited(0, "[]\n"), Exited(0, "https://github.com/acme/widgets/pull/42\n")).RunAsync(Run(kit, PullRequestStep() with { Title = title }, body: "the body\n"), Token);

        Assert.True(opened.Passed, opened.Error);
        var given = requests[^1].Arguments;
        Assert.Equal(title.Replace('\n', ' '), given[given.ToList().IndexOf("--title") + 1]);

        title += string.Concat(Enumerable.Repeat(" word", 40));
        _ = await PullRequests(kit, requests, null, Exited(0, "[]\n"), Exited(0, "https://github.com/acme/widgets/pull/42\n")).RunAsync(Run(kit, PullRequestStep() with { Title = title }, body: "the body\n"), Token);
        given = requests[^1].Arguments;
        var cut = given[given.ToList().IndexOf("--title") + 1];
        Assert.InRange(cut.Length, 250, PullRequestStepRunner.TitleLimit);
        Assert.EndsWith("…", cut, StringComparison.Ordinal);
        Assert.StartsWith(cut[..^1] + " ", title.Replace('\n', ' '), StringComparison.Ordinal);
        Assert.Equal($"{title.Replace('\n', ' ')}\n\nthe body\n", File.ReadAllText(kit.Layout.InstancePullRequestBodyFile(kit.Harness.FileSystem, "pr")));
    }

    /// <summary>A text cut inside a block of code has the block closed, so what is said after it is no code; and no character of two halves is parted.</summary>
    [Theory]
    [InlineData("a\n```text\nbbbb\ncccc\n```\nend", "```")]
    [InlineData("a\n~~~~\nbbbb\n```\ncccc\n~~~~\nend", "~~~~")]
    public void ATextCutInABlockOfCode_ClosesIt(string head, string fence)
    {
        var text = head[..head.LastIndexOf("cccc", StringComparison.Ordinal)] + string.Concat(Enumerable.Repeat("code\n", 200));
        var cut = PullRequestStepRunner.Cropped(text, 400);

        Assert.InRange(cut.Length, 300, 400);
        Assert.Contains($"code\n{fence}\n\nThe rest of this text was left out", cut, StringComparison.Ordinal);
        Assert.Equal(text, PullRequestStepRunner.Cropped(text, text.Length));

        foreach (var room in new[] { 400, 401 })
        {
            var halves = PullRequestStepRunner.Cropped(string.Concat(Enumerable.Repeat("\U0001F600", 300)), room);
            Assert.Equal(halves.Count(char.IsHighSurrogate), halves.Count(char.IsLowSurrogate));
        }
    }

    /// <summary>
    /// One already open from the run's branch to its base - the step's own here - is answered as it is, not created, and
    /// nothing is opened or written: its title and body are a person's now.
    /// </summary>
    [Fact]
    public async Task APullRequestAlreadyOpen_IsAnsweredAsItIs_AndNoneIsOpened()
    {
        using var temp = new TempDirectory();
        var kit = await ForgedAsync(temp);
        var requests = new List<ProcessRequest>();
        var runner = PullRequests(kit, requests, null, Exited(0, """[{"number":7,"url":"https://github.com/acme/widgets/pull/7","isCrossRepository":false}]"""));

        var found = await runner.RunAsync(Run(kit, PullRequestStep() with { Base = "release" }, body: "the body\n"), Token);

        Assert.True(found.Passed, found.Error);
        Assert.Equal("""{"number":7,"url":"https://github.com/acme/widgets/pull/7","created":false}""", found.Output!.ToJsonString());
        Assert.Equal(["--base", "release", "--head", "work", "--limit", "100"], Assert.Single(requests).Arguments.TakeLast(6));
        Assert.False(File.Exists(kit.Layout.InstancePullRequestBodyFile(kit.Harness.FileSystem, "pr")));
    }

    /// <summary>
    /// A title blank once filled fails the step (12); HEAD detached, no remote, a remote the push step names that the
    /// repository does not have, a remote whose address names no repository on a forge - a repository on this machine -,
    /// no base it can tell and a base that is the branch itself each refuse it (13); and the forge is never asked.
    /// </summary>
    [Fact]
    public async Task APullRequestItCannotPlace_IsRefused_AndTheForgeIsNeverAsked()
    {
        using var temp = new TempDirectory();
        var kit = await ForgedAsync(temp);
        var requests = new List<ProcessRequest>();
        var runner = PullRequests(kit, requests, null, Exited(0, "[]"));

        var blank = await runner.RunAsync(Run(kit, PullRequestStep() with { Title = "  " }, body: "the body\n").ByKey(), Token);
        var elsewhere = await runner.RunAsync(Run(kit, PullRequestStep(), body: "the body\n", definition: PushingTo("elsewhere")), Token);
        var itself = await runner.RunAsync(Run(kit, PullRequestStep() with { Base = "work" }, body: "the body\n").ByKey(), Token);
        await kit.Harness.RunGitAsync(kit.Main, ["remote", "set-url", "origin", temp.Combine("elsewhere.git")], Token);
        var local = await runner.RunAsync(Run(kit, PullRequestStep(), body: "the body\n"), Token);
        await kit.Harness.RunGitAsync(kit.Main, ["remote", "set-url", "origin", "https://github.com/acme/widgets.git"], Token);
        await kit.Harness.RunGitAsync(kit.Main, ["update-ref", "-d", "refs/remotes/origin/main"], Token);
        var unknown = await runner.RunAsync(Run(kit, PullRequestStep(), body: "the body\n"), Token);
        await kit.Harness.RunGitAsync(kit.Main, ["remote", "remove", "origin"], Token);
        var none = await runner.RunAsync(Run(kit, PullRequestStep() with { Base = "main" }, body: "the body\n"), Token);
        await kit.Harness.RunGitAsync(kit.Main, ["checkout", "--quiet", "--detach"], Token);
        var detached = await runner.RunAsync(Run(kit, PullRequestStep() with { Base = "main" }, body: "the body\n").ByKey(), Token);

        Assert.Equal(
            (false, HarnessExit.ConfigInvalid, "'pr' has a title that is blank once filled, and a pull request takes one: give the step a title, or values that fill it. Nothing was opened."),
            (blank.Passed, blank.Exit, blank.Error));
        Assert.All([elsewhere, itself, local, unknown, none, detached], refused => Assert.Equal((false, HarnessExit.Refused), (refused.Passed, refused.Exit)));
        Assert.Equal(
            "'pr' opens its pull request on a forge, and remote 'origin' names no repository on a forge - its address is a path on this machine, a file:// address or a path on an ssh server, which takes a push and has no pull requests: push to a remote on a forge, or leave the step out of a run whose remote has no pull requests (the shipped flow runs it only where orient.onForge). Nothing was opened.",
            local.Error);
        Assert.Equal(
            "'pr' opens its pull request on the remote the push step names, 'elsewhere', which is not a remote of this repository (origin): name one of them on the push step, or add it. Nothing was opened.",
            elsewhere.Error);
        Assert.Equal("'pr' would open a pull request from 'work' to itself: the run's work is on a branch of its own, and its base is another. Nothing was opened.", itself.Error);
        Assert.Equal(
            "'pr' cannot tell the branch its pull request goes to: it names no base, and remote 'origin' names no default branch here. Name the base on the step, or read the remote's own with git remote set-head origin --auto. Nothing was opened.",
            unknown.Error);
        Assert.Equal("'pr' opens its pull request on the remote the run's branch goes to, and the repository has no remote: name one on the push step. Nothing was opened.", none.Error);
        Assert.Equal("'pr' opens the pull request of the branch the main checkout is on, and its HEAD is detached: check out the run's branch, then resume. Nothing was opened.", detached.Error);
        Assert.Empty(requests);

        var unread = await Assert.ThrowsAsync<HarnessException>(() => runner.RunAsync(Run(kit, PullRequestStep()), Token));
        Assert.Equal((HarnessExit.InternalError, "'pr' was handed no body read where it started"), (unread.ExitCode, unread.Message));
    }

    /// <summary>
    /// A remote reached over ssh by an alias - one account among several - names the repository on the host ssh's
    /// configuration gives the alias; where ssh cannot say, on the host as the address names it, as the forge's tool takes
    /// it then: the tool is always given the repository by name, and reads no remote of the main checkout itself. ssh is
    /// asked in the checkout git's push starts its ssh in. Red where it is asked wherever this process stands
    /// (PullRequestStepRunner, SshHostNames.HostNameAsync).
    /// </summary>
    [Fact]
    public async Task ARemoteOverSsh_NamesTheRepositoryOnTheHostSshDials()
    {
        using var temp = new TempDirectory();
        var kit = await ForgedAsync(temp);
        await kit.Harness.RunGitAsync(kit.Main, ["remote", "set-url", "origin", "git@work-gh:acme/widgets.git"], Token);
        var requests = new List<ProcessRequest>();
        var found = Exited(0, """[{"number":1,"url":"https://github.com/acme/widgets/pull/1","isCrossRepository":false}]""");

        _ = await PullRequests(kit, requests, Exited(0, "hostname github.com\nuser git\n"), found).RunAsync(Run(kit, PullRequestStep(), body: "b"), Token);
        _ = await PullRequests(kit, requests, Exited(255, stderr: "no ssh here"), found).RunAsync(Run(kit, PullRequestStep(), body: "b"), Token);

        Assert.Equal(
            [
                ["-G", "--", "work-gh"],
                ["pr", "list", "--state", "open", "--json", "number,url,isCrossRepository", "--repo", "github.com/acme/widgets", "--base", "main", "--head", "work", "--limit", "100"],
                ["-G", "--", "work-gh"],
                ["pr", "list", "--state", "open", "--json", "number,url,isCrossRepository", "--repo", "work-gh/acme/widgets", "--base", "main", "--head", "work", "--limit", "100"],
            ],
            requests.Select(request => request.Arguments.ToArray()));
        Assert.Equal([kit.Main, kit.Main], requests.Where(request => request.FileName == "ssh").Select(request => request.WorkingDirectory));
    }

    /// <summary>
    /// The forge answering what is no list of pull requests, or opening one without naming its address, fails the step
    /// (20) saying what it answered; and one that did not answer in time is not done (21), whether it opened one not
    /// known.
    /// </summary>
    [Fact]
    public async Task AForgeThatAnswersNothingItCanRead_FailsTheStep()
    {
        using var temp = new TempDirectory();
        var kit = await ForgedAsync(temp);
        var requests = new List<ProcessRequest>();

        var unlisted = await Assert.ThrowsAsync<HarnessException>(
            () => PullRequests(kit, requests, null, Exited(0, "{}")).RunAsync(Run(kit, PullRequestStep(), body: "b"), Token));
        var unaddressed = await Assert.ThrowsAsync<HarnessException>(
            () => PullRequests(kit, requests, null, Exited(0, "[]"), Exited(0, "done\n")).RunAsync(Run(kit, PullRequestStep(), body: "b"), Token));
        var late = await Assert.ThrowsAsync<HarnessException>(
            () => PullRequests(kit, requests, null, Exited(0, "[]"), new ProcessResult(-1, string.Empty, string.Empty, TimeSpan.FromMinutes(5), TimedOut: true)).RunAsync(Run(kit, PullRequestStep(), body: "b"), Token));

        Assert.Equal((HarnessExit.CommandFailed, "gh answered no list of pull requests open from 'work': {}"), (unlisted.ExitCode, unlisted.Message));
        Assert.Equal((HarnessExit.CommandFailed, "gh said it opened a pull request from 'work', and named no address of one: done"), (unaddressed.ExitCode, unaddressed.Message));
        Assert.Equal(HarnessExit.Incomplete, late.ExitCode);
        Assert.Contains("did not answer within 5 minutes, so whether a pull request was opened from 'work' to 'main' is not known.", late.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A pull request open from a fork's branch of the same name is none of the run's: the forge's tool matches a head by
    /// its branch's name in any repository, so every one it lists is read and one from another repository passed over -
    /// the run's own found where it is open, and one opened where only a fork's is.
    /// </summary>
    [Fact]
    public async Task APullRequestFromAForksBranchOfTheSameName_IsNoneOfTheRuns()
    {
        using var temp = new TempDirectory();
        var kit = await ForgedAsync(temp);
        var requests = new List<ProcessRequest>();
        const string Fork = """{"number":9,"url":"https://github.com/acme/widgets/pull/9","isCrossRepository":true}""";
        var created = Exited(0, "https://github.com/acme/widgets/pull/42\n");

        var found = await PullRequests(kit, requests, null, Exited(0, $$"""[{{Fork}},{"number":7,"url":"https://github.com/acme/widgets/pull/7","isCrossRepository":false}]""")).RunAsync(Run(kit, PullRequestStep(), body: "b"), Token);
        var opened = await PullRequests(kit, requests, null, Exited(0, $"[{Fork}]"), created).RunAsync(Run(kit, PullRequestStep(), body: "b"), Token);

        Assert.Equal("""{"number":7,"url":"https://github.com/acme/widgets/pull/7","created":false}""", found.Output!.ToJsonString());
        Assert.Equal("""{"number":42,"url":"https://github.com/acme/widgets/pull/42","created":true}""", opened.Output!.ToJsonString());
        Assert.Equal(["pr", "list", "--state", "open", "--json", "number,url,isCrossRepository", "--repo", "github.com/acme/widgets", "--base", "main", "--head", "work", "--limit", "100"], requests[0].Arguments);
    }

    /// <summary>
    /// A push and a pull request work on the branch the run started on alone: with the main checkout on another - a
    /// person checked it out while the run was paused - each is refused naming both, nothing pushed and the forge never
    /// asked; back on the run's branch, the push sends it.
    /// </summary>
    [Fact]
    public async Task OffTheBranchTheRunStartedOn_APushAndAPullRequestAreRefused()
    {
        using var temp = new TempDirectory();
        using var remote = new TempDirectory();
        var kit = await PushingToAsync(temp, remote);
        await kit.Harness.RunGitAsync(kit.Main, ["checkout", "--quiet", "-b", "main-like"], Token);
        var requests = new List<ProcessRequest>();

        var pushed = await Push(kit).RunAsync(await StartedHereAsync(kit, PushStep(), branch: "work"), Token);
        var opened = await PullRequests(kit, requests, null, Exited(0, "[]")).RunAsync(Run(kit, PullRequestStep() with { Base = "main" }, body: "b", branch: "work"), Token);

        Assert.Equal(
            (false, HarnessExit.Refused, "'push' works on 'work', the branch the run started on, and the main checkout is on 'main-like' now: check out 'work', then resume. Nothing was pushed."),
            (pushed.Passed, pushed.Exit, pushed.Error));
        Assert.Equal(
            (false, HarnessExit.Refused, "'pr' works on 'work', the branch the run started on, and the main checkout is on 'main-like' now: check out 'work', then resume. Nothing was opened."),
            (opened.Passed, opened.Exit, opened.Error));
        Assert.Empty((await kit.Harness.RunGitAsync(remote.Path, ["--git-dir=.", "for-each-ref"], Token)).StandardOutput);
        Assert.Empty(requests);

        await kit.Harness.RunGitAsync(kit.Main, ["checkout", "--quiet", "work"], Token);
        var back = await Push(kit).RunAsync(await StartedHereAsync(kit, PushStep(), branch: "work"), Token);

        Assert.True(back.Passed, back.Error);
        Assert.Equal(await HeadAsync(kit), (await kit.Harness.RunGitAsync(remote.Path, ["--git-dir=.", "rev-parse", "refs/heads/work"], Token)).StandardOutput.Trim());
    }

    private static WorkflowStep PushStep() => new() { Name = "push", Type = "push" };

    private static WorkflowStep PullRequestStep() => new() { Name = "pr", Type = "pull-request", Title = "the run's work", Body = "body.md" };

    private static PushStepRunner Push(OrchestrationKit kit, IGitPublisher? publisher = null, IAgentIsolation? isolation = null)
        => new(kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.OrchestrationStore, kit.Harness.GitClient, publisher ?? kit.Harness.GitPublisher, isolation ?? new TestIsolation(), new SshHostNames(kit.Harness.ProcessRunner, kit.Harness.Platform));

    /// <summary>
    /// A pull-request step whose forge's tool answers each call with the next of <paramref name="answers"/>, the last again
    /// once they run out, and whose ssh answers each with <paramref name="ssh"/> - not here where null.
    /// </summary>
    private static PullRequestStepRunner PullRequests(OrchestrationKit kit, List<ProcessRequest> requests, ProcessResult? ssh, params ProcessResult[] answers)
        => PullRequests(kit, requests, ssh, inner => inner, answers);

    /// <summary>The same, each start asked through <paramref name="through"/>.</summary>
    private static PullRequestStepRunner PullRequests(OrchestrationKit kit, List<ProcessRequest> requests, ProcessResult? ssh, Func<IProcessRunner, IProcessRunner> through, params ProcessResult[] answers)
    {
        var processes = Substitute.For<IProcessRunner>();
        var next = 0;

        processes.Locate(GhProcess.Executable).Returns(HostDoubles.Found(GhProcess.Executable));
        processes.Locate("ssh").Returns(ssh is null ? HostDoubles.Missing("ssh") : HostDoubles.Found("ssh"));
        processes.RunAsync(Arg.Do<ProcessRequest>(requests.Add), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(call.Arg<ProcessRequest>().FileName == "ssh" ? ssh! : answers[Math.Min(next++, answers.Length - 1)]));

        var gh = new GhProcess(through(processes), GitLocalVariables.Fixed([]), _ => null);

        return new PullRequestStepRunner(
            kit.Harness.ContextLoader,
            kit.Harness.Platform,
            kit.Harness.OrchestrationStore,
            kit.Harness.GitClient,
            new GitPublisher(kit.Harness.GitClient, gh),
            kit.Harness.FileSystem,
            new SshHostNames(processes, kit.Harness.Platform));
    }

    /// <summary>The workflow, its push step naming <paramref name="remote"/>.</summary>
    private static WorkflowDefinition PushingTo(string remote) => WorkflowFileParser.Parse("workflows/flow/flow.yml", $"""
        name: flow
        steps:
          - name: push
            type: push
            remote: {remote}
          - name: pr
            type: pull-request
            title: the run's work
            body: body.md
            dependsOn: [push]
        """);

    /// <summary>
    /// One run of <paramref name="step"/> on <paramref name="kit"/>'s orchestrator of <paramref name="definition"/>, else
    /// the workflow above, the engine having read <paramref name="body"/> as its body where given, of a run that started on
    /// <paramref name="branch"/> where one is given, at <paramref name="start"/> where one is given; its instance is the
    /// step's name.
    /// </summary>
    private static FlowStepRun Run(OrchestrationKit kit, WorkflowStep step, string? body = null, WorkflowDefinition? definition = null, string? branch = null, string? start = null)
        => new(
            step,
            step.Name,
            1,
            FlowValue.Missing,
            null,
            null,
            [],
            new NoEvents(),
            Place: new FlowRunPlace(kit.Main, OrchestrationKit.Orchestrator, start, definition ?? Definition, branch),
            Read: body is null ? null : new Dictionary<string, FlowValue> { ["body"] = FlowValue.Of(body) })
        {
            Held = SpeltRun.HeldOf(new FlowRunPlace(kit.Main, OrchestrationKit.Orchestrator, start, definition ?? Definition, branch)),
        };

    /// <summary>One run of <paramref name="step"/> as <see cref="Run"/> makes it, of a run that started at the commit HEAD names now, where it names one.</summary>
    private static async Task<FlowStepRun> StartedHereAsync(OrchestrationKit kit, WorkflowStep step, string? branch = null)
        => Run(kit, step, branch: branch, start: await HeadAsync(kit));

    /// <summary>Records in the run's ledger, as a fold and its commit step do, that the commit <paramref name="sha"/> took a set staged over <paramref name="head"/>.</summary>
    private static async Task RecordedAsync(OrchestrationKit kit, string head, string sha)
    {
        var ledger = new FoldLedger(kit.Harness.OrchestrationStore, kit.Harness.FileSystem, TimeProvider.System);
        var fold = await ledger.IntendAsync(kit.Layout, kit.Main, "fold", 1, "fold", "a1", new AgentPlanned([], [], [], [], null) { Written = ["a.txt"] }, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);

        ledger.Committed(kit.Layout, ledger.Staging(kit.Layout, "commit", 1, head, [new FlowCommitPath("a.txt", null)], [fold]), sha);
    }

    /// <summary>A run's repository on a branch of its own, <c>work</c>.</summary>
    private static async Task<OrchestrationKit> OnWorkAsync(TempDirectory temp)
    {
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.Harness.RunGitAsync(kit.Main, ["checkout", "--quiet", "-b", "work"], Token);
        return kit;
    }

    /// <summary>
    /// A run's repository on <c>work</c>, its <c>origin</c> a bare repository at <paramref name="remote"/>, which a git of the
    /// tool's is asked of by naming it (<c>--git-dir</c>), for it takes no bare repository it finds by looking.
    /// </summary>
    private static async Task<OrchestrationKit> PushingToAsync(TempDirectory temp, TempDirectory remote)
    {
        var kit = await OnWorkAsync(temp);
        await kit.Harness.RunGitAsync(remote.Path, ["init", "--bare", "--quiet", "."], Token);
        await kit.Harness.RunGitAsync(kit.Main, ["remote", "add", "origin", remote.Path], Token);
        return kit;
    }

    /// <summary>A run's repository on <c>work</c>, its <c>origin</c> a repository on a forge whose default branch, read here, is <c>main</c>.</summary>
    private static async Task<OrchestrationKit> ForgedAsync(TempDirectory temp)
    {
        var kit = await OnWorkAsync(temp);
        await kit.Harness.RunGitAsync(kit.Main, ["remote", "add", "origin", "https://github.com/acme/widgets.git"], Token);
        await kit.Harness.RunGitAsync(kit.Main, ["update-ref", "refs/remotes/origin/main", "HEAD"], Token);
        return kit;
    }

    private static async Task<string> HeadAsync(OrchestrationKit kit) => (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;

    private static ProcessResult Exited(int exitCode, string standardOutput = "", string stderr = "")
        => new(exitCode, standardOutput, stderr, TimeSpan.Zero, TimedOut: false);

    private sealed class NoEvents : IFlowRunEvents
    {
        public void LegPlaced(string leg, bool inACopy)
        {
        }

        public void EveryLegPlaced()
        {
        }

        public void LegCopyMade(string leg)
        {
        }

        public void LegEnded(string leg)
        {
        }

        public void Used(FlowTurnSpend turn)
        {
        }

        public void Held(IReadOnlyList<string> on, IReadOnlyList<DssHarness.Core.Execution.QueueAhead> ahead)
        {
        }

        public void HandoffTaken()
        {
        }

        public void PlanToldTaken()
        {
        }
    }
}
