using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// A commit step whose folds changed files of a submodule: each such submodule gets a commit of its own first, the innermost before the one around it, on the
/// run's branch there, and the tree's own commit records them.
/// </summary>
public sealed partial class CommitStepTests
{
    /// <summary>
    /// Folds in a submodule and in one inside it are committed there, each on a new branch of the run's branch's name and no branch of a person's moved, and the
    /// tree's own commit takes its own file and records the submodule; nothing is owed after. A later fold there is committed on the same branch.
    /// </summary>
    [Fact]
    public async Task FoldsInSubmodules_AreCommittedInEach_OnTheRunsBranchThere_AndTheTreesCommitRecordsThem()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        using var elsewhere = new TempDirectory();
        var (before, deepBefore) = await SubmodulesAsync(kit, elsewhere);
        await kit.GitAsync(kit.Main, "checkout", "-q", "-b", "work");
        await kit.GitAsync(In(kit, "lib"), "checkout", "-q", "-b", "a-persons");
        _ = await FoldedAsync(kit, "fold", ("a.txt", "folded\n"), ("lib/lib.txt", "mended\n"), ("lib/deep/new.txt", "new\n"));

        var ended = await Runner(kit).RunAsync(await RunsAsync(kit, Step(), "fold", branch: "work"), Token);

        Assert.True(ended.Passed, ended.Error);
        var (lib, deep) = (await CommitAtAsync(kit, "lib"), await CommitAtAsync(kit, "lib/deep"));
        Assert.Equal(("dssharness-o1", "dssharness-o1"), (await BranchAsync(kit, "lib"), await BranchAsync(kit, "lib/deep")));
        Assert.Equal((before, deepBefore), (await RevAsync(kit, "lib", "HEAD^"), await RevAsync(kit, "lib/deep", "HEAD^")));
        Assert.Equal(before, await RevAsync(kit, "lib", "a-persons"));
        Assert.Equal(["deep", "lib.txt"], await TookAsync(kit, "lib"));
        Assert.Equal(["new.txt"], await TookAsync(kit, "lib/deep"));
        Assert.Equal(["a.txt", "lib"], await TookAsync(kit, "."));
        Assert.Equal((lib, deep), (await RevAsync(kit, ".", "HEAD:lib"), await RevAsync(kit, "lib", "HEAD:deep")));
        Assert.Empty(await StatusAsync(kit));
        Assert.Equal(
            $$"""[{"path":"lib/deep","sha":"{{deep}}","branch":"dssharness-o1"},{"path":"lib","sha":"{{lib}}","branch":"dssharness-o1"}]""",
            ended.Output!["submodules"]!.ToJsonString());
        Assert.Equal(await HeadAsync(kit), ended.Output["sha"]!.GetValue<string>());
        var file = kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!;
        Assert.Empty(FoldLedger.OwedPaths(file));
        Assert.Equal(await HeadAsync(kit), FoldLedger.NewestCommit(file));

        _ = await FoldedAsync(kit, "again", ("lib/lib.txt", "mended twice\n"));
        // What a submodule update leaves: HEAD detached where the branch stands.
        await kit.GitAsync(In(kit, "lib"), "checkout", "-q", "--detach");
        var second = await Runner(kit).RunAsync(await RunsAsync(kit, Step() with { Name = "commit2" }, "again", branch: "work"), Token);

        Assert.True(second.Passed, second.Error);
        Assert.Equal(("dssharness-o1", lib), (await BranchAsync(kit, "lib"), await RevAsync(kit, "lib", "HEAD^")));
        Assert.Equal(["lib"], await TookAsync(kit, "."));
        Assert.Equal(await CommitAtAsync(kit, "lib"), await RevAsync(kit, ".", "HEAD:lib"));
    }

    /// <summary>
    /// A push sends what the run committed in each submodule to a branch of the run's own on that submodule's remote, the innermost first, before the main
    /// repository's: a branch of that name somebody else has there is left alone and the run's name goes beside it. Pushed again, or after a further commit, it is
    /// the same branch - but where the remote made it its default since, which no run writes. A remote that says none, one another than was approved, and a submodule
    /// nobody approved are pushed nothing.
    /// </summary>
    [Fact]
    public async Task APush_SendsEachSubmodulesCommitsFirst_ToABranchOfTheRunsOwnThere()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        using var elsewhere = new TempDirectory();
        _ = await SubmodulesAsync(kit, elsewhere);
        await kit.Harness.RunGitAsync(elsewhere.Path, ["init", "--quiet", "--bare", "main.git"], Token);
        await kit.GitAsync(kit.Main, "remote", "add", "origin", elsewhere.Combine("main.git"));
        await kit.GitAsync(kit.Main, "checkout", "-q", "-b", "work");
        await kit.GitAsync(elsewhere.Combine("lib"), "branch", "dssharness-o1");
        var persons = await LinesAtAsync(kit, elsewhere.Combine("lib"), "rev-parse", "dssharness-o1");
        _ = await FoldedAsync(kit, "fold", ("lib/lib.txt", "mended\n"), ("lib/deep/new.txt", "new\n"));
        Assert.True((await Runner(kit).RunAsync(await RunsAsync(kit, Step(), "fold", branch: "work"), Token)).Passed);
        var push = new PushStepRunner(kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.OrchestrationStore, kit.Harness.GitClient, kit.Harness.GitPublisher, new TestIsolation(), Ssh(kit));
        var step = await RunsAsync(kit, new() { Name = "push", Type = "push" }, "fold", branch: "work");

        var unasked = await push.RunAsync(step with { Approved = [] }, Token);
        Assert.Equal(
            (HarnessExit.Refused, $"'push' does nothing in submodule 'lib/deep', which is {step.Approved[1].Repository}: no person approved that this run changes it. Nothing of the main repository was pushed, which records what the run committed in submodule 'lib/deep'."),
            (unasked.Exit, unasked.Error));
        Assert.Single(await LinesAtAsync(kit, elsewhere.Combine("deep"), "for-each-ref", "refs/heads"));

        var pushed = await push.RunAsync(step, Token);

        Assert.True(pushed.Passed, pushed.Error);
        var (lib, deep) = (await CommitAtAsync(kit, "lib"), await CommitAtAsync(kit, "lib/deep"));
        Assert.Equal(
            $$"""[{"path":"lib/deep","pushed":true,"remote":"origin","branch":"dssharness-o1","sha":"{{deep}}"},{"path":"lib","pushed":true,"remote":"origin","branch":"dssharness-o1-2","sha":"{{lib}}"}]""",
            pushed.Output!["submodules"]!.ToJsonString());
        Assert.Equal([lib], await LinesAtAsync(kit, elsewhere.Combine("lib"), "rev-parse", "dssharness-o1-2"));
        Assert.Equal([deep], await LinesAtAsync(kit, elsewhere.Combine("deep"), "rev-parse", "dssharness-o1"));
        Assert.Equal(persons, await LinesAtAsync(kit, elsewhere.Combine("lib"), "rev-parse", "dssharness-o1"));
        Assert.Equal([await HeadAsync(kit)], await LinesAtAsync(kit, elsewhere.Combine("main.git"), "rev-parse", "work"));

        var again = await push.RunAsync(step, Token);
        Assert.DoesNotContain("\"pushed\":true", again.Output!.ToJsonString(), StringComparison.Ordinal);

        _ = await FoldedAsync(kit, "again", ("lib/lib.txt", "mended twice\n"));
        Assert.True((await Runner(kit).RunAsync(await RunsAsync(kit, Step() with { Name = "commit2" }, "again", branch: "work"), Token)).Passed);

        // A submodule's remote that takes nothing keeps the main repository from being pushed.
        var hook = Hook(elsewhere.Combine("lib", ".git", "hooks", "pre-receive"));
        var refused = await push.RunAsync(step, Token);
        Assert.Equal((false, HarnessExit.CommandFailed), (refused.Passed, refused.Exit));
        Assert.EndsWith(" Nothing of the main repository was pushed, which records what the run committed in submodule 'lib'.", refused.Error, StringComparison.Ordinal);
        Assert.NotEqual([await HeadAsync(kit)], await LinesAtAsync(kit, elsewhere.Combine("main.git"), "rev-parse", "work"));

        File.Delete(hook);

        // Another address than the one a person approved, and a remote that does not say which branch is its default.
        await kit.GitAsync(In(kit, "lib"), "remote", "set-url", "--push", "origin", "https://me:secret@forge.example/team/other.git");
        Assert.Equal(
            (HarnessExit.Refused, $"'push' does nothing in submodule 'lib', which is forge.example/team/other: a person approved that this run changes it as {step.Approved[0].Repository}. Put that remote back, then resume. Nothing of the main repository was pushed, which records what the run committed in submodule 'lib'."),
            Said(await push.RunAsync(step, Token)));
        await kit.GitAsync(In(kit, "lib"), "config", "--unset", "remote.origin.pushurl");
        var head = Assert.Single(await LinesAtAsync(kit, elsewhere.Combine("lib"), "symbolic-ref", "HEAD"));
        await kit.GitAsync(elsewhere.Combine("lib"), "checkout", "--quiet", "--detach");
        Assert.Equal(
            (HarnessExit.Refused, "'push' pushes nothing of submodule 'lib': its remote 'origin' does not say which branch is its default, which no run writes: name one there, then resume. Nothing of the main repository was pushed, which records what the run committed in submodule 'lib'."),
            Said(await push.RunAsync(step, Token)));

        // One more address since the approval: a push would reach a repository nobody was shown.
        var one = (await LinesAsync(kit, "lib", "remote", "get-url", "origin"))[0];
        await kit.GitAsync(In(kit, "lib"), "remote", "set-url", "--push", "origin", one);
        await kit.GitAsync(In(kit, "lib"), "remote", "set-url", "--add", "--push", "origin", elsewhere.Combine("deep"));
        Assert.Equal(
            (HarnessExit.Refused, "'push' does nothing in submodule 'lib': its remote 'origin' is pushed to 2 addresses at once, and a run writes in one repository alone: leave one of those git remote get-url --push --all origin lists, then resume. Nothing of the main repository was pushed, which records what the run committed in submodule 'lib'."),
            Said(await push.RunAsync(step, Token)));
        await kit.GitAsync(In(kit, "lib"), "config", "--unset-all", "remote.origin.pushurl");

        // The person took the run's branch there for the default one: what the run commits since goes beside it.
        await kit.GitAsync(elsewhere.Combine("lib"), "symbolic-ref", "HEAD", "refs/heads/dssharness-o1-2");
        Assert.True((await push.RunAsync(step, Token)).Passed);
        Assert.Equal([lib], await LinesAtAsync(kit, elsewhere.Combine("lib"), "rev-parse", "dssharness-o1-2"));
        Assert.Equal([await CommitAtAsync(kit, "lib")], await LinesAtAsync(kit, elsewhere.Combine("lib"), "rev-parse", "dssharness-o1-3"));

        // The default branch holds it since: it gets no branch there again.
        await kit.GitAsync(elsewhere.Combine("lib"), "symbolic-ref", "HEAD", head);
        await kit.GitAsync(elsewhere.Combine("lib"), "update-ref", head, "dssharness-o1-3");
        await kit.GitAsync(elsewhere.Combine("lib"), "branch", "--quiet", "-D", "dssharness-o1-2", "dssharness-o1-3");
        Assert.True((await push.RunAsync(step, Token)).Passed);
        Assert.Equal(2, (await LinesAtAsync(kit, elsewhere.Combine("lib"), "for-each-ref", "refs/heads")).Count);

        static (int, string?) Said(FlowStepResult ended) => (ended.Exit, ended.Error);
    }

    /// <summary>
    /// A tree's commit git refuses after the submodule's was made leaves the submodule's commit, its paths owed still; the next attempt makes no second one, and
    /// records the first. So does one that finds the submodule's commit made and its attempt cut off before it was written down.
    /// </summary>
    [Fact]
    public async Task ACommitMadeInASubmodule_IsRecordedByTheNextAttempt_WhereTheTreesOwnWasNotMade()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        using var elsewhere = new TempDirectory();
        var (before, _) = await SubmodulesAsync(kit, elsewhere);
        _ = await FoldedAsync(kit, "fold", ("lib/lib.txt", "mended\n"));
        var hook = Hook(Path.Combine(kit.Main, ".git", "hooks", "pre-commit"));

        var refused = await Runner(kit).RunAsync(await RunsAsync(kit, Step(), "fold"), Token);

        Assert.Equal(HarnessExit.CommandFailed, refused.Exit);
        var made = await CommitAtAsync(kit, "lib");
        Assert.Equal(before, await RevAsync(kit, "lib", "HEAD^"));
        var file = kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!;
        Assert.Equal(["lib/lib.txt"], FoldLedger.OwedPaths(file));
        Assert.Equal(["lib/lib.txt"], await FoldLedger.StandingAsync(kit.Harness.GitClient, kit.Harness.FileSystem, kit.Main, FoldLedger.OwedPaths(file), Token));

        File.Delete(hook);
        var resumed = await Runner(kit).RunAsync(await RunsAsync(kit, Step(), "fold", attempt: 2), Token);

        Assert.True(resumed.Passed, resumed.Error);
        Assert.Equal((made, made), (await CommitAtAsync(kit, "lib"), await RevAsync(kit, ".", "HEAD:lib")));
        Assert.Empty(FoldLedger.OwedPaths(kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)));

        // Cut off between the submodule's commit and its line in the ledger.
        var fold = await FoldedAsync(kit, "later", ("lib/lib.txt", "mended twice\n"));
        var step = Step() with { Name = "commit2" };
        var branch = (await BranchAsync(kit, "lib"))!;
        _ = Ledger(kit).Staging(kit.Layout, "commit2", 1, made, [new("lib/lib.txt", await FileContentHash.OfFileAsync(kit.Harness.FileSystem, In(kit, "lib/lib.txt"), Token))], [fold], ("lib", branch));
        await kit.GitAsync(In(kit, "lib"), "commit", "-q", "-am", "cut off");
        var cut = await CommitAtAsync(kit, "lib");
        var settled = await Runner(kit).RunAsync(await RunsAsync(kit, step, "later", attempt: 2), Token);

        Assert.True(settled.Passed, settled.Error);
        Assert.Equal((cut, cut), (await CommitAtAsync(kit, "lib"), await RevAsync(kit, ".", "HEAD:lib")));
        Assert.Empty(FoldLedger.OwedPaths(kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)));
    }

    /// <summary>
    /// A branch of the run's name in the submodule is a person's, and the run's is numbered beside it, as beside one git could not hold with it. The branch the run is on
    /// in the main repository is never named there, whose readers may be none of that one's.
    /// </summary>
    /// <param name="persons">The branch the submodule has.</param>
    /// <param name="runs">The branch the run commits on there.</param>
    [Theory]
    [InlineData("feature/x", "dssharness-o1")]
    [InlineData("dssharness-o1", "dssharness-o1-2")]
    [InlineData("dssharness-o1/y", "dssharness-o1-2")]
    public async Task ABranchOfThatNameInTheSubmodule_IsLeftAlone(string persons, string runs)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        using var elsewhere = new TempDirectory();
        var (before, _) = await SubmodulesAsync(kit, elsewhere);
        await kit.GitAsync(kit.Main, "checkout", "-q", "-b", "feature/x");
        await kit.GitAsync(In(kit, "lib"), "checkout", "-q", "-b", persons);
        _ = await FoldedAsync(kit, "fold", ("lib/lib.txt", "mended\n"));

        var run = await RunsAsync(kit, Step(), "fold", branch: "feature/x");
        var unasked = await Runner(kit).RunAsync(run with { Approved = [run.Approved[1]] }, Token);
        Assert.Equal(
            (HarnessExit.Refused, $"'commit' does nothing in submodule {run.Approved[0].Said}: no person approved that this run changes it. Nothing was staged in submodule 'lib'."),
            (unasked.Exit, unasked.Error));
        Assert.Equal((persons, before), (await BranchAsync(kit, "lib"), await CommitAtAsync(kit, "lib")));

        var ended = await Runner(kit).RunAsync(run, Token);

        Assert.True(ended.Passed, ended.Error);
        Assert.Equal((runs, before), (await BranchAsync(kit, "lib"), await RevAsync(kit, "lib", persons)));
    }

    /// <summary>A submodule that stands at another commit than the tree records, and one with something staged, is committed in by nobody but the person: the step is refused and stages nothing.</summary>
    [Fact]
    public async Task ASubmoduleAPersonMoved_OrStagedIn_IsLeftToThem()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        using var elsewhere = new TempDirectory();
        var (before, _) = await SubmodulesAsync(kit, elsewhere);
        _ = await FoldedAsync(kit, "fold", ("lib/lib.txt", "mended\n"));
        OrchestrationKit.Write(kit.Main, "lib/theirs.txt", "a person's\n");
        await kit.GitAsync(In(kit, "lib"), "add", "theirs.txt");

        var staged = await Runner(kit).RunAsync(await RunsAsync(kit, Step(), "fold"), Token);
        Assert.Equal((HarnessExit.Refused, before), (staged.Exit, await CommitAtAsync(kit, "lib")));
        Assert.Contains("the index in submodule 'lib' holds ", staged.Error, StringComparison.Ordinal);

        await kit.GitAsync(In(kit, "lib"), "commit", "-q", "-m", "a person's");
        var moved = await Runner(kit).RunAsync(await RunsAsync(kit, Step(), "fold", attempt: 2), Token);
        Assert.Equal(HarnessExit.Refused, moved.Exit);
        Assert.Contains("'commit' commits in submodule 'lib' on the commit the main tree records, ", moved.Error, StringComparison.Ordinal);
        Assert.Equal([" M lib.txt"], await LinesAsync(kit, "lib", "status", "--porcelain"));
    }

    /// <summary>
    /// Each submodule committed in gets a pull request of its own, the innermost first, before the main repository's, whose text says which to merge first and what to
    /// run after a squash; one whose remote is on no forge is named by its branch. What is left for a person names them. Found open, none is opened a second time.
    /// </summary>
    [Fact]
    public async Task APullRequest_IsOpenedInEachSubmoduleFirst_AndTheMainOneSaysTheOrder()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        using var elsewhere = new TempDirectory();
        await PushedAsync(kit, elsewhere);
        var (opened, bodies) = (new List<string>(), new List<string>());
        var publisher = Answers<IGitPublisher>.Over(kit.Harness.GitPublisher, (method, given) => method switch
        {
            nameof(IGitPublisher.FindPullRequestAsync) => Task.FromResult<GitPullRequest?>(opened.IndexOf($"{given[1]}") is var at and >= 0 ? new GitPullRequest(at + 1, $"https://forge.example/pull/{at + 1}") : null),
            nameof(IGitPublisher.OpenPullRequestAsync) => Open((GitPullRequestTarget)given[1]!, (string)given[2]!, (string)given[3]!),
            _ => (object?)null,
        });

        Task<GitPullRequest> Open(GitPullRequestTarget target, string title, string file)
        {
            Assert.Equal("a mend", title);
            opened.Add($"{target}");
            bodies.Add(File.ReadAllText(file));
            return Task.FromResult(new GitPullRequest(opened.Count, $"https://forge.example/pull/{opened.Count}"));
        }

        var runner = new PullRequestStepRunner(
            kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.OrchestrationStore, Forged(kit, elsewhere), publisher, kit.Harness.FileSystem, Ssh(kit));
        var step = await RunsAsync(kit, new() { Name = "pr", Type = "pull-request", Title = "a mend", Body = "body.md", Base = "main" }, "fold", branch: "work", git: Forged(kit, elsewhere));
        step = step with { Read = new Dictionary<string, FlowValue> { ["body"] = FlowValue.Of("What it does.\n") } };

        var unasked = await runner.RunAsync(step with { Approved = [] }, Token);
        Assert.Equal(HarnessExit.Refused, unasked.Exit);
        Assert.EndsWith(": no person approved that this run changes it. The main repository's was not opened.", unasked.Error, StringComparison.Ordinal);
        Assert.Empty(opened);

        var ended = await runner.RunAsync(step, Token);

        Assert.True(ended.Passed, ended.Error);
        Assert.Equal(
            [$"{new GitPullRequestTarget("forge.example/team/lib", await DefaultAsync(kit, "lib"), "dssharness-o1")}", $"{new GitPullRequestTarget("forge.example/team/main", "main", "work")}"],
            opened);
        Assert.Equal(
            "This is a part of a change in a repository that holds this one as a submodule.\n\n"
                + "Merge it before the rest of that change, which records the commit this branch ends at.\n",
            bodies[0]);
        Assert.StartsWith("What it does.\n\n## Submodules\n\nThis change has a part in 2 submodules. Merge them before this pull request, in this order:\n\n"
            + "1. `lib/deep`: the branch `dssharness-o1` on its remote, which has no pull requests\n2. `lib`: https://forge.example/pull/1\n", bodies[1], StringComparison.Ordinal);
        Assert.Contains("`dssharness follow-submodules`", bodies[1], StringComparison.Ordinal);
        Assert.Equal(["dssharness-o1", "dssharness-o1"], ended.Output!["submodules"]!.AsArray().Select(part => (string?)part!["branch"]));

        var again = await runner.RunAsync(step, Token);
        Assert.True(again.Passed, again.Error);
        Assert.Equal((2, false), (opened.Count, again.Output!["created"]!.GetValue<bool>()));

        // One the submodule's default branch holds waits for nobody.
        await kit.GitAsync(elsewhere.Combine("lib"), "update-ref", $"refs/heads/{await DefaultAsync(kit, "lib")}", "dssharness-o1");
        var merged = await runner.RunAsync(step, Token);
        Assert.Equal(["lib/deep"], merged.Output!["submodules"]!.AsArray().Select(part => (string?)part!["path"]));
    }

    /// <summary>
    /// A submodule whose pull request was squashed is recorded at the commit it was merged as, in one commit of its own on the branch checked out, pushed; run again
    /// there is nothing to do, as there is where it was not merged yet or was merged with its commits. The default branch is never written.
    /// </summary>
    [Fact]
    public async Task FollowSubmodules_RecordsTheCommitAPullRequestWasMergedAs_AndPushesTheBranch()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        using var elsewhere = new TempDirectory();
        await PushedAsync(kit, elsewhere);
        var (recorded, head) = (await CommitAtAsync(kit, "lib"), await HeadAsync(kit));
        string? merged = null;
        var asked = new List<string>();
        var publisher = Answers<IGitPublisher>.Over(kit.Harness.GitPublisher, (method, given) =>
        {
            if (method != nameof(IGitPublisher.PullRequestOfAsync))
            {
                return null;
            }

            asked.Add($"{given[1]} {given[2]}");
            return Task.FromResult<GitCommitsPullRequest?>(new("https://forge.example/pull/1", "dssharness-o1", merged is null, merged));
        });
        var service = new FollowSubmodulesService(
            kit.Harness.ContextLoader, kit.Harness.Platform, Forged(kit, elsewhere), publisher, kit.Harness.FileSystem, Ssh(kit), kit.Harness.Output);

        var waits = await service.FollowAsync(kit.Main, Token);
        Assert.Equal(($"nothing to follow: this branch is as it was", head), (waits.Message, await HeadAsync(kit)));
        Assert.Contains($"submodule 'lib' stays at {ReportText.Commit(recorded)}: https://forge.example/pull/1 is not merged yet", waits.Details!);
        Assert.Equal([$"forge.example/team/lib {recorded}"], asked);

        // Squashed on the forge: another commit with the same files.
        var lib = elsewhere.Combine("lib");
        await kit.GitAsync(lib, "merge", "--quiet", "--squash", "dssharness-o1");
        await kit.GitAsync(lib, "commit", "--quiet", "-m", "squashed");
        merged = Assert.Single(await LinesAtAsync(kit, lib, "rev-parse", "HEAD"));

        // The branch the remote says is its default is written by none, though this checkout knows of no default; nor any where the remote says none.
        var remote = elsewhere.Combine("main.git");
        _ = await LinesAtAsync(kit, remote, "symbolic-ref", "HEAD", "refs/heads/work");
        Assert.Equal(
            "this checkout is on 'work', its remote's default branch, which this command never writes: check out the branch its pull request comes from, then run this again. The submodules it is to record stand where they were merged, and nothing was committed.",
            (await Assert.ThrowsAsync<HarnessException>(() => service.FollowAsync(kit.Main, Token))).Message);
        _ = await LinesAtAsync(kit, remote, "symbolic-ref", "HEAD", "refs/heads/none");
        Assert.StartsWith("the remote 'origin' of this checkout does not say which branch is its default, ", (await Assert.ThrowsAsync<HarnessException>(() => service.FollowAsync(kit.Main, Token))).Message, StringComparison.Ordinal);
        _ = await LinesAtAsync(kit, remote, "symbolic-ref", "HEAD", "refs/heads/main");
        Assert.Equal(head, await HeadAsync(kit));

        var followed = await service.FollowAsync(kit.Main, Token);

        Assert.True(followed.Succeeded, OrchestrationKit.Describe(followed));
        Assert.Equal((merged, merged, head), (await CommitAtAsync(kit, "lib"), await RevAsync(kit, ".", "HEAD:lib"), await RevAsync(kit, ".", "HEAD^")));
        Assert.Equal(["lib"], await TookAsync(kit, "."));
        Assert.Equal([await HeadAsync(kit)], await LinesAtAsync(kit, elsewhere.Combine("main.git"), "rev-parse", "work"));
        Assert.StartsWith("Record the merged commit of lib\n", await MessageAsync(kit), StringComparison.Ordinal);

        // A push that was cut off is made by the next.
        _ = await LinesAtAsync(kit, elsewhere.Combine("main.git"), "update-ref", "refs/heads/work", head);
        Assert.StartsWith("this branch records each merged commit, in ", (await service.FollowAsync(kit.Main, Token)).Message, StringComparison.Ordinal);
        Assert.Equal([await HeadAsync(kit)], await LinesAtAsync(kit, elsewhere.Combine("main.git"), "rev-parse", "work"));

        // On the submodule's default branch now, the forge is not asked at all.
        asked.Clear();
        Assert.Equal("nothing to follow: this branch is as it was", (await service.FollowAsync(kit.Main, Token)).Message);
        Assert.Empty(asked);
    }

    /// <summary>
    /// A submodule in a submodule: the inner one's merged commit is recorded on the outer one's branch, and that on the main one's. A push of the outer one that was refused is
    /// made by the next call, which records it; one a person recorded by hand meanwhile is pushed, and no commit is made of a submodule that did not move.
    /// </summary>
    [Fact]
    public async Task FollowSubmodules_GoesOnWhereThePushOfASubmoduleThatHoldsAnotherWasRefused()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        using var elsewhere = new TempDirectory();
        await PushedAsync(kit, elsewhere);
        var (recorded, head) = (await CommitAtAsync(kit, "lib"), await HeadAsync(kit));
        var deep = elsewhere.Combine("deep");
        await kit.GitAsync(deep, "merge", "--quiet", "--squash", "dssharness-o1");
        await kit.GitAsync(deep, "commit", "--quiet", "-m", "squashed");
        var merged = Assert.Single(await LinesAtAsync(kit, deep, "rev-parse", "HEAD"));
        var publisher = Answers<IGitPublisher>.Over(kit.Harness.GitPublisher, (method, given) => method != nameof(IGitPublisher.PullRequestOfAsync) ? null
            : Task.FromResult<GitCommitsPullRequest?>((string)given[1]! == "forge.example/team/deep" ? new("https://forge.example/pull/2", "dssharness-o1", false, merged) : new("https://forge.example/pull/1", "dssharness-o1", true, null)));
        var service = new FollowSubmodulesService(
            kit.Harness.ContextLoader, kit.Harness.Platform, Forged(kit, elsewhere, deep: true), publisher, kit.Harness.FileSystem, Ssh(kit), kit.Harness.Output);
        var hook = Hook(elsewhere.Combine("lib", ".git", "hooks", "pre-receive"));

        var refused = await Assert.ThrowsAsync<HarnessException>(() => service.FollowAsync(kit.Main, Token));
        var made = await CommitAtAsync(kit, "lib");
        Assert.Contains(" was made in submodule 'lib' and not pushed: ", refused.Message, StringComparison.Ordinal);
        Assert.Equal((recorded, merged, head), (await RevAsync(kit, "lib", "HEAD^"), await RevAsync(kit, "lib", "HEAD:deep"), await HeadAsync(kit)));
        File.Delete(hook);

        Assert.StartsWith("this branch records each merged commit, in ", (await service.FollowAsync(kit.Main, Token)).Message, StringComparison.Ordinal);
        Assert.Equal((made, made, head), (await CommitAtAsync(kit, "lib"), await RevAsync(kit, ".", "HEAD:lib"), await RevAsync(kit, ".", "HEAD^")));
        Assert.Equal([made], await LinesAtAsync(kit, elsewhere.Combine("lib"), "rev-parse", "dssharness-o1"));

        // Recorded already, and its push still owed.
        var newest = await HeadAsync(kit);
        await kit.GitAsync(elsewhere.Combine("lib"), "update-ref", "refs/heads/dssharness-o1", recorded);
        Assert.Equal("this branch is as it was, and a commit made before is pushed", (await service.FollowAsync(kit.Main, Token)).Message);
        Assert.Equal((newest, made), (await HeadAsync(kit), Assert.Single(await LinesAtAsync(kit, elsewhere.Combine("lib"), "rev-parse", "dssharness-o1"))));
        Assert.Equal("nothing to follow: this branch is as it was", (await service.FollowAsync(kit.Main, Token)).Message);
    }

    /// <summary>
    /// Part of another fold stops the commit before one is made in any repository, wherever that part lies: a submodule's commit is made first, and would stand alone
    /// where the main tree's is refused. It goes through once the rest is written.
    /// </summary>
    [Theory]
    [InlineData("a.txt", "b.txt", "two\nthe rest\n")]
    [InlineData("lib/lib.txt", "lib/deep/deep.txt", "the rest\n")]
    public async Task PartOfAFold_StopsTheCommit_BeforeAnySubmodulesIsMade(string written, string unwritten, string rest)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        using var elsewhere = new TempDirectory();
        var (lib, deep) = await SubmodulesAsync(kit, elsewhere);
        await kit.GitAsync(kit.Main, "checkout", "-q", "-b", "work");
        _ = await FoldedAsync(kit, "fold", ("a.txt", "folded\n"), ("lib/lib.txt", "mended\n"));
        var (ledger, head) = (Ledger(kit), await HeadAsync(kit));
        var cut = await ledger.IntendAsync(kit.Layout, kit.Main, "other", 1, "fold", "a2", new AgentPlanned([], [], [], [], null) { Written = [written, unwritten] }, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        await OrchestrationKit.WritingAsync(ledger, kit.Layout, kit.Main, cut);
        OrchestrationKit.Write(kit.Main, written, "part of the other\n");

        var refused = await Runner(kit).RunAsync(await RunsAsync(kit, Step(), "fold", branch: "work"), Token);

        Assert.Equal((false, HarnessExit.Refused, OutcomeCause.FoldUnfinished), (refused.Passed, refused.Exit, refused.Cause));
        Assert.StartsWith($"'commit' would commit {written}, where the main tree holds part of fold '{cut}' ", refused.Error, StringComparison.Ordinal);
        Assert.Equal((head, lib, deep), (await HeadAsync(kit), await CommitAtAsync(kit, "lib"), await CommitAtAsync(kit, "lib/deep")));

        OrchestrationKit.Write(kit.Main, unwritten, rest);
        _ = await ledger.SettleInterruptedAsync(kit.Layout, kit.Main, "other", Token);
        var ended = await Runner(kit).RunAsync(await RunsAsync(kit, Step(), "fold", attempt: 2, branch: "work"), Token);
        Assert.True(ended.Passed, ended.Error);
        Assert.NotEqual(lib, await CommitAtAsync(kit, "lib"));
    }

    /// <summary>
    /// A path that names a directory of a submodule names what is beneath it, as one of the main tree's does; and what an agent's base holds of a submodule's file is read
    /// of the submodule, so the change shows what stood before it - neither is found in the main repository.
    /// </summary>
    [Fact]
    public async Task AListOfPaths_AndAnItemsChange_ReadASubmodulesFilesThere()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        using var elsewhere = new TempDirectory();
        _ = await SubmodulesAsync(kit, elsewhere);
        await kit.GitAsync(In(kit, "lib"), "checkout", "-q", "-b", "newer");
        OrchestrationKit.Write(kit.Main, "lib/src/a.txt", "before\n");
        await kit.GitAsync(In(kit, "lib"), "add", "src/a.txt");
        await kit.GitAsync(In(kit, "lib"), "commit", "-q", "-m", "a file");
        await kit.GitAsync(kit.Main, "add", "lib");
        await kit.GitAsync(kit.Main, "commit", "-q", "-m", "the newer one");

        var main = await DssHarness.Core.Repository.TreeDirectories.AtAsync(kit.Harness.GitClient, kit.Main, await HeadAsync(kit), StringComparison.Ordinal, Token);
        var whole = await SubmoduleMends.WithSubmodulesAsync(main, kit.Harness.GitClient, kit.Harness.FileSystem, kit.Main, Token);
        Assert.Equal((false, true, true, true, false), (main.Writing("lib/src"), whole.Writing("lib"), whole.Writing("lib/src"), whole.Writing("lib/deep"), whole.Writing("lib/src/a.txt")));

        var blob = await RevAsync(kit, "lib", "HEAD:src/a.txt");
        using var contents = new OwnContents(kit.Harness.GitClient, kit.Harness.FileSystem, DssHarness.Core.Platform.FilePermissionsFactory.Create(), _ => { }, kit.Main, kit.Layout);
        var own = new AgentOwnPath("lib/src/a.txt", new TwoChangeAncestor.Committed(blob, Executable: false, Link: false), null);
        var side = Assert.IsType<DssHarness.Core.Codebase.CodeFileSide.Bytes>(Assert.Single(await contents.CommittedInSubmodulesAsync([own, own with { Path = "a.txt" }], Token)).Value);
        Assert.Equal("before", File.ReadAllText(side.At).Trim());
    }

    /// <summary>
    /// A submodule fetched over https and pushed over ssh under one host name is shown with the server ssh's own configuration sends the push to, and once that is another than the
    /// one a person approved nothing is committed or pushed there: git's ssh is asked, by the command git's configuration names, and connects to nothing.
    /// </summary>
    [Fact]
    public async Task APushSshTakesElsewhereThanAPersonWasShown_IsNotMade()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        Assert.SkipWhen(kit.Harness.ProcessRunner.Locate("ssh").Found == DssHarness.Core.Hosts.ProgramFound.Nowhere, "ssh is not here to ask.");
        using var elsewhere = new TempDirectory();
        _ = await SubmodulesAsync(kit, elsewhere);
        _ = await FoldedAsync(kit, "fold", ("lib/lib.txt", "mended\n"));
        var settings = elsewhere.Combine("ssh.txt");
        File.WriteAllText(settings, "Host forge.example\n  HostName first.example\n");
        await kit.GitAsync(In(kit, "lib"), "remote", "set-url", "origin", "https://forge.example/team/lib.git");
        await kit.GitAsync(In(kit, "lib"), "remote", "set-url", "--push", "origin", "git@forge.example:team/lib.git");
        await kit.GitAsync(In(kit, "lib"), "config", "core.sshCommand", $"ssh -F '{settings.Replace('\\', '/')}'");

        var run = await RunsAsync(kit, Step(), "fold");
        Assert.Equal("'lib', which is forge.example/team/lib, and your ssh configuration sends its push to first.example", run.Approved[0].Said);

        File.WriteAllText(settings, "Host forge.example\n  HostName second.example\n");
        var before = await CommitAtAsync(kit, "lib");
        const string Refused = "does nothing in submodule 'lib', which is forge.example/team/lib, and your ssh configuration sends its push to second.example: a person approved that this run changes it as "
            + "forge.example/team/lib, and your ssh configuration sends its push to first.example. Have ssh take its push there as it did then, then resume";
        var commit = await Runner(kit).RunAsync(run, Token);
        Assert.Equal((HarnessExit.Refused, $"'commit' {Refused}. Nothing was staged in submodule 'lib'."), (commit.Exit, commit.Error));
        Assert.Equal(before, await CommitAtAsync(kit, "lib"));

        // Another port of the same host may be another server: it is part of what is shown, and an approval without it covers none.
        File.WriteAllText(settings, "Host forge.example\n  HostName first.example\n");
        await kit.GitAsync(In(kit, "lib"), "remote", "set-url", "--push", "origin", "ssh://git@forge.example:2222/team/lib.git");
        commit = await Runner(kit).RunAsync(run, Token);
        Assert.Equal(HarnessExit.Refused, commit.Exit);
        Assert.StartsWith("'commit' does nothing in submodule 'lib', which is forge.example:2222/team/lib, and your ssh configuration sends its push to port 2222 of first.example: a person approved ", commit.Error, StringComparison.Ordinal);
        await kit.GitAsync(In(kit, "lib"), "remote", "set-url", "--push", "origin", "git@forge.example:team/lib.git");

        // The push asks again by itself, whatever the commit found.
        File.WriteAllText(settings, "Host forge.example\n  HostName first.example\n");
        commit = await Runner(kit).RunAsync(run, Token);
        Assert.True(commit.Passed, commit.Error);
        File.WriteAllText(settings, "Host forge.example\n  HostName second.example\n");
        await kit.GitAsync(kit.Main, "remote", "add", "origin", elsewhere.Combine("nowhere.git"));
        var pushed = await new PushStepRunner(kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.OrchestrationStore, kit.Harness.GitClient, kit.Harness.GitPublisher, new TestIsolation(), Ssh(kit))
            .RunAsync(run with { Step = new() { Name = "push", Type = "push" }, Instance = "push" }, Token);
        Assert.Equal(HarnessExit.Refused, pushed.Exit);
        Assert.Contains(Refused, pushed.Error, StringComparison.Ordinal);
    }

    /// <summary>ssh as git calls it in this row's repositories, no variable of this machine's heard.</summary>
    private static SshHostNames Ssh(OrchestrationKit kit)
        => new(kit.Harness.ProcessRunner, kit.Harness.Platform, git: kit.Harness.GitClient, variable: _ => null);

    /// <summary>A run's commits in <c>lib</c> and <c>lib/deep</c> and the main tree's that records them, on <c>work</c> and pushed; the main repository's remote names <c>main</c> its default.</summary>
    private static async Task PushedAsync(OrchestrationKit kit, TempDirectory elsewhere)
    {
        _ = await SubmodulesAsync(kit, elsewhere);
        await kit.Harness.RunGitAsync(elsewhere.Path, ["init", "--quiet", "--bare", "--initial-branch=main", "main.git"], Token);
        await kit.GitAsync(kit.Main, "remote", "add", "origin", elsewhere.Combine("main.git"));
        await kit.GitAsync(kit.Main, "push", "--quiet", "origin", "HEAD:refs/heads/main");
        await kit.GitAsync(kit.Main, "checkout", "-q", "-b", "work");
        _ = await FoldedAsync(kit, "fold", ("lib/lib.txt", "mended\n"), ("lib/deep/new.txt", "new\n"));
        var committed = await Runner(kit).RunAsync(await RunsAsync(kit, Step(), "fold", branch: "work"), Token);
        Assert.True(committed.Passed, committed.Error);
        var pushed = await new PushStepRunner(kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.OrchestrationStore, kit.Harness.GitClient, kit.Harness.GitPublisher, new TestIsolation(), Ssh(kit))
            .RunAsync(await RunsAsync(kit, new() { Name = "push", Type = "push" }, "fold", branch: "work"), Token);
        Assert.True(pushed.Passed, pushed.Error);
    }

    /// <summary><see cref="Run"/>, with <c>lib</c> and <c>lib/deep</c> approved by a person as their remotes name them.</summary>
    private static async Task<FlowStepRun> RunsAsync(OrchestrationKit kit, WorkflowStep step, string folds, int attempt = 1, string? branch = null, IGitClient? git = null)
        => Run(kit, step, folds, attempt, branch) with
        {
            Approved = await SubmoduleBranches.UnapprovedAsync([], git ?? kit.Harness.GitClient, kit.Main, ["lib", "lib/deep"], kit.Harness.Platform, Ssh(kit), Token),
        };

    /// <summary>A hook at <paramref name="at"/> that refuses.</summary>
    private static string Hook(string at)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(at)!);
        File.WriteAllText(at, "#!/bin/sh\necho no >&2\nexit 1\n");

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(at, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return at;
    }

    /// <summary>git, which says of the remotes of the main repository and of <c>lib</c> that they are on a forge, and of <c>lib/deep</c> where <paramref name="deep"/> is said, and does everything else with where they are.</summary>
    private static IGitClient Forged(OrchestrationKit kit, TempDirectory elsewhere, bool deep = false)
        => Answers<IGitClient>.Over(kit.Harness.GitClient, (method, given) => method != nameof(IGitClient.RunAsync) || given[1] is not IReadOnlyList<string> { Count: > 2 } asked || asked[1] != "get-url" ? null
            : string.Equals(Path.GetFullPath((string)given[0]!), Path.GetFullPath(kit.Main), StringComparison.OrdinalIgnoreCase) ? Task.FromResult(new GitCommandResult(0, "https://forge.example/team/main.git\n", string.Empty))
            : string.Equals(Path.GetFullPath((string)given[0]!), Path.GetFullPath(In(kit, "lib")), StringComparison.OrdinalIgnoreCase) ? Task.FromResult(new GitCommandResult(0, "https://forge.example/team/lib.git\n", string.Empty))
            : deep && string.Equals(Path.GetFullPath((string)given[0]!), Path.GetFullPath(In(kit, "lib/deep")), StringComparison.OrdinalIgnoreCase) ? Task.FromResult(new GitCommandResult(0, "https://forge.example/team/deep.git\n", string.Empty))
            : null);

    private static async Task<string> DefaultAsync(OrchestrationKit kit, string at)
        => (await kit.Harness.RunGitAsync(In(kit, at), ["symbolic-ref", "--short", "refs/remotes/origin/HEAD"], Token)).StandardOutput.Trim()["origin/".Length..];

    /// <summary>A service of which some questions are answered here, by the method's name and what it was given, and every other as the one it stands over answers it.</summary>
    public class Answers<T> : System.Reflection.DispatchProxy
        where T : class
    {
        private T _over = null!;
        private Func<string, object?[], object?> _answer = null!;

        /// <summary>One over <paramref name="over"/>; <paramref name="answer"/> gives null for what it leaves to that.</summary>
        internal static T Over(T over, Func<string, object?[], object?> answer)
        {
            var made = Create<T, Answers<T>>();
            var proxy = (Answers<T>)(object)made;
            (proxy._over, proxy._answer) = (over, answer);
            return made;
        }

        /// <inheritdoc/>
        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args)
        {
            ArgumentNullException.ThrowIfNull(targetMethod);

            return _answer(targetMethod.Name, args ?? []) ?? targetMethod.Invoke(_over, System.Reflection.BindingFlags.DoNotWrapExceptions, null, args, null);
        }
    }

    /// <summary>Gives the main tree a submodule <c>lib</c> with another, <c>deep</c>, inside it, each its own file and an author; answers the commit each stands at.</summary>
    private static async Task<(string Lib, string Deep)> SubmodulesAsync(OrchestrationKit kit, TempDirectory elsewhere)
    {
        foreach (var (name, within) in new[] { ("deep", (string?)null), ("lib", "deep") })
        {
            var at = Directory.CreateDirectory(elsewhere.Combine(name)).FullName;
            await kit.Harness.InitializeGitRepositoryAsync(at, Token);
            OrchestrationKit.Write(at, $"{name}.txt", name + "\n");

            if (within is not null)
            {
                await kit.GitAsync(at, "-c", "protocol.file.allow=always", "submodule", "--quiet", "add", elsewhere.Combine(within), within);
            }

            await kit.Harness.CommitAllAsync(at, "its files", Token);
        }

        await kit.GitAsync(kit.Main, "-c", "protocol.file.allow=always", "submodule", "--quiet", "add", elsewhere.Combine("lib"), "lib");
        await kit.GitAsync(kit.Main, "-c", "protocol.file.allow=always", "submodule", "--quiet", "update", "--init", "--recursive");
        await kit.Harness.CommitAllAsync(kit.Main, "the submodules", Token);

        foreach (var submodule in new[] { "lib", "lib/deep" })
        {
            await kit.GitAsync(In(kit, submodule), "config", "user.name", "T");
            await kit.GitAsync(In(kit, submodule), "config", "user.email", "t@test.invalid");
        }

        return (await CommitAtAsync(kit, "lib"), await CommitAtAsync(kit, "lib/deep"));
    }

    private static string In(OrchestrationKit kit, string path) => Path.Combine(kit.Main, path);

    private static Task<string> CommitAtAsync(OrchestrationKit kit, string at) => RevAsync(kit, at, "HEAD");

    private static async Task<string> RevAsync(OrchestrationKit kit, string at, string rev) => (await kit.Harness.RunGitAsync(In(kit, at), ["rev-parse", rev], Token)).StandardOutput.Trim();

    private static Task<string?> BranchAsync(OrchestrationKit kit, string at) => kit.Harness.GitClient.GetBranchAsync(In(kit, at), Token);

    /// <summary>The paths HEAD's commit there took over its parent.</summary>
    private static Task<IReadOnlyList<string>> TookAsync(OrchestrationKit kit, string at) => LinesAsync(kit, at, "diff", "--name-only", "HEAD^", "HEAD");

    private static Task<IReadOnlyList<string>> LinesAsync(OrchestrationKit kit, string at, params string[] arguments) => LinesAtAsync(kit, In(kit, at), arguments);

    /// <summary>What git prints there; a bare repository is named to it, as a machine whose git finds none by itself (safe.bareRepository=explicit) needs.</summary>
    private static async Task<IReadOnlyList<string>> LinesAtAsync(OrchestrationKit kit, string directory, params string[] arguments)
        => [.. (await kit.Harness.RunGitAsync(directory, directory.EndsWith(".git", StringComparison.Ordinal) ? [$"--git-dir={directory}", .. arguments] : arguments, Token)).StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries)];
}
