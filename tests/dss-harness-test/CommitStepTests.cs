using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.FileSystem;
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
/// A commit step over a real repository and the run's ledger of its folds: it commits the folds upstream of it and no
/// others, each path held to what its fold left there; with nothing owed it is done and runs no git; it refuses an index
/// that is not empty and a path changed since, staging nothing; a registry two items' folds wrote is taken whole and
/// settled for both; a path git ignores is left out and marked so, and one committed by hand marked taken by HEAD; its
/// message is the template filled or its own; git refusing unstages what it staged; and what an attempt before left
/// staged is settled first.
/// </summary>
public sealed partial class CommitStepTests : AsTheEngineRuns
{
    private static readonly WorkflowDefinition Definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
        name: flow
        steps:
          - name: commit
            type: commit
            message: checkpoint
        """);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A commit runs the repository's commit hooks inside the isolation of the agents' work - its git started by the
    /// mechanism, given the main checkout's ground - and answers it; where this machine has none, required fails it 14
    /// before anything is staged, saying why and the remedy.
    /// </summary>
    [Fact]
    public async Task ACommit_RunsItsHooksInsideTheIsolation_AndIsRefusedBeforeStagingWhereThereIsNone()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        _ = await FoldedAsync(kit, "fold", ("a.txt", "folded\n"));

        var none = TestIsolation.UnavailableToExecutions("bubblewrap is not here", "install it");
        var refused = await Runner(kit, isolation: none).RunAsync(Run(kit, Step(), "fold"), Token);

        Assert.Equal(
            (false, HarnessExit.ToolMissing, "'commit' is refused: agentPolicy.isolation is \"required\" and bubblewrap is not here, so no hook of the repository's runs over the agents' work here; install it. Nothing was staged."),
            (refused.Passed, refused.Exit, refused.Error));
        Assert.Empty((await kit.Harness.RunGitAsync(kit.Main, ["diff", "--cached", "--name-only"], Token)).StandardOutput.Trim());

        var mechanism = new PassThroughMechanism();
        var under = TestIsolation.Under(mechanism);
        var ended = await Runner(kit, isolation: under).RunAsync(Run(kit, Step(), "fold", attempt: 2), Token);

        Assert.True(ended.Passed, ended.Error);
        Assert.Equal(new IsolatedWrite(kit.Main, Directory: true, Writable: true), Assert.Single(Assert.Single(mechanism.Profiles).Writes));
        Assert.Equal((IsolatedExecution.Hooks, kit.Main, false), (Assert.Single(under.Executions).Kind, under.Executions[0].WritableRoots[0], under.Executions[0].ReachesSshAgent));
        Assert.Equal("""{"mode":"required","mechanism":"test","version":"1.0"}""", ended.Output!["isolation"]!.ToJsonString());
    }

    /// <summary>
    /// Under a mechanism in which git makes no commit, as Windows' container, a commit no hook stands for is made by git alone
    /// under required, nothing of it started by the mechanism, and its answer says so; one a hook stands for is refused before
    /// anything is staged, naming the hook. Red where the commit was let inside and ended at git's own lock file.
    /// </summary>
    [Fact]
    public async Task WhereGitMakesNoCommitInside_ACommitWithNoHookIsMadeByGitAlone_AndOneWithAHookIsRefused()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        _ = await FoldedAsync(kit, "fold", ("a.txt", "folded\n"));
        var mechanism = new PassThroughMechanism() { AnchorCost = "git makes no lock file there" };
        var isolation = IsolationOver.Environment(new FixedIsolationPlatform(IsolationAvailability.Of(mechanism)), kit.Harness.GitClient, kit.Harness.FileSystem, new HomedPlatform(home.Path), _ => null);
        var hook = Path.Combine(Directory.CreateDirectory(Path.Combine(kit.Main, ".git", "hooks")).FullName, "pre-commit");
        await File.WriteAllTextAsync(hook, "#!/bin/sh\nexit 1\n", Token);

        var refused = await Runner(kit, isolation: isolation).RunAsync(Run(kit, Step(), "fold"), Token);

        Assert.Equal((false, HarnessExit.ToolMissing), (refused.Passed, refused.Exit));
        Assert.StartsWith($"'commit' is refused: agentPolicy.isolation is \"required\" and git makes no commit inside test's container, where it can make no lock file in a .git that holds a guarded place, and the commit runs the hook '{hook}', which nothing may run outside, so", refused.Error, StringComparison.Ordinal);
        Assert.Empty((await kit.Harness.RunGitAsync(kit.Main, ["diff", "--cached", "--name-only"], Token)).StandardOutput.Trim());

        File.Delete(hook);
        var before = await HeadAsync(kit);
        var ended = await Runner(kit, isolation: isolation).RunAsync(Run(kit, Step(), "fold", attempt: 2), Token);

        Assert.True(ended.Passed, ended.Error);
        Assert.NotEqual(before, await HeadAsync(kit));
        Assert.Empty(mechanism.Commands);
        Assert.Equal("""{"mode":"required","none":"no hook of a commit\u0027s is there, so git alone made the commit, with every hook off: nothing the agents wrote ran"}""", ended.Output!["isolation"]!.ToJsonString());
    }

    /// <summary>
    /// A commit the repository signs with an ssh key reaches the user's SSH agent inside the isolation, and no other; and
    /// what its hooks made in the main checkout's git directory that no git may go on over ends the step failed, the commit
    /// made and named, before any other git of the tool's runs there.
    /// </summary>
    [Fact]
    public async Task ACommitSignedWithAnSshKey_ReachesTheAgent_AndOneWhoseHooksMadeAPointer_EndsFailed()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        _ = await FoldedAsync(kit, "fold", ("a.txt", "folded\n"));
        var made = "'x' was made while it ran";
        var under = TestIsolation.Under(new PassThroughMechanism(), () => made);

        var ended = await Runner(kit, isolation: under).RunAsync(Run(kit, Step(), "fold"), Token);

        Assert.Equal(
            (false, HarnessExit.CommandFailed, $"'commit' made {DssHarness.Core.Output.ReportText.Commit(await HeadAsync(kit))}, and {made}."),
            (ended.Passed, ended.Exit, ended.Error));
        Assert.Equal("""{"isolation":{"mode":"required","mechanism":"test","version":"1.0"}}""", ended.Output!.ToJsonString());

        using var signed = new TempDirectory();
        var signs = await OrchestrationKit.PrepareAsync(signed);
        _ = await FoldedAsync(signs, "fold", ("a.txt", "folded\n"));
        await signs.Harness.RunGitAsync(signs.Main, ["config", "commit.gpgSign", "true"], Token);
        await signs.Harness.RunGitAsync(signs.Main, ["config", "gpg.format", "ssh"], Token);
        var signing = TestIsolation.UnavailableToExecutions("bubblewrap is not here", "install it");
        _ = await Runner(signs, isolation: signing).RunAsync(Run(signs, Step(), "fold"), Token);

        Assert.True(Assert.Single(signing.Executions).ReachesSshAgent);
    }

    /// <summary>
    /// A commit stages the paths the folds upstream of it changed and no sibling's, commits them once with its message
    /// and a sign-off, and marks its staged set committed and each fold path it took; it answers committed, the commit
    /// and the paths.
    /// </summary>
    [Fact]
    public async Task ACommit_TakesTheFoldsUpstreamOfIt_AndNoSiblings()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var mine = await FoldedAsync(kit, "items[0].fold", ("a.txt", "mine\n"), ("new/c.txt", "new\n"));
        var theirs = await FoldedAsync(kit, "items[1].fold", ("b.txt", "theirs\n"));

        var ended = await Runner(kit).RunAsync(Run(kit, Step(), "items[0].fold"), Token);

        Assert.True(ended.Passed, ended.Error);
        var head = await HeadAsync(kit);
        Assert.Equal($$$"""{"committed":true,"sha":"{{{head}}}","paths":["a.txt","new/c.txt"],"ignored":[],"isolation":{"mode":"required","none":"the test asked none"}}""", ended.Output!.ToJsonString());
        Assert.Matches(@"\Acheckpoint\n\nSigned-off-by: ", await MessageAsync(kit));
        Assert.Equal([" M b.txt"], await StatusAsync(kit));

        var ledger = kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!;
        var commit = Assert.Single(ledger.Commits);

        Assert.Equal(("c1", FlowCommitEntry.Committed, head, "commit", 1), (commit.Id, commit.State, commit.Sha, commit.Instance, commit.Attempt));
        Assert.Equal([mine], commit.Folds);
        Assert.All(ledger.Of(mine)!.Paths, path => Assert.Equal("c1", path.Committed));
        Assert.All(ledger.Of(theirs)!.Paths, path => Assert.Null(path.Committed));
        Assert.Equal("checkpoint", File.ReadAllText(kit.Layout.InstanceCommitMessageFile(kit.Harness.FileSystem, "commit")));
    }

    /// <summary>With nothing upstream owed - no fold, or every one committed - the step is done, committed false, and runs no git at all.</summary>
    [Fact]
    public async Task NothingOwed_IsDone_AndRunsNoGit()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        _ = await FoldedAsync(kit, "items[1].fold", ("b.txt", "theirs\n"));
        var git = Substitute.For<IGitClient>();
        var publisher = Substitute.For<IGitPublisher>();

        var ended = await Runner(kit, git, publisher).RunAsync(Run(kit, Step(), "items[0].fold"), Token);

        Assert.True(ended.Passed, ended.Error);
        Assert.Equal("""{"committed":false,"sha":null,"paths":[],"ignored":[]}""", ended.Output!.ToJsonString());
        Assert.Empty(git.ReceivedCalls());
        Assert.Empty(publisher.ReceivedCalls());
        Assert.Empty(kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Commits);
    }

    /// <summary>
    /// A path changed since its fold - edited, or put back - fails the step 13 naming each, the fold that left it and what
    /// to do, and nothing is staged; an index that holds anything is refused the same way, before any path is read.
    /// </summary>
    [Fact]
    public async Task APathChangedSince_OrAnIndexNotEmpty_IsRefused_AndNothingIsStaged()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);

        // A run this build began names its folds' steps by their keys, and a message says each by its spelling.
        var ids = new FlowInstanceTree(keyed: true);
        var fold = ids.Named("items[0].fold");
        _ = await FoldedAsync(kit, fold, ("a.txt", "folded\n"), ("b.txt", "folded\n"));
        OrchestrationKit.Write(kit.Main, "a.txt", "edited by hand\n");
        OrchestrationKit.Write(kit.Main, "b.txt", "two\n");

        var changed = await Runner(kit).RunAsync(Run(kit, Step(), fold) with { Instance = ids.Named("commit"), Held = SpeltRun.HeldAmong(ids) }, Token);

        Assert.Equal(HarnessExit.Refused, changed.Exit);
        Assert.Equal(
            "'a.txt' (folded by 'items[0].fold'), 'b.txt' (folded by 'items[0].fold') have changed since; commit or restore them, then resume. Nothing was staged.",
            changed.Error);
        Assert.Equal([" M a.txt"], await StatusAsync(kit));

        OrchestrationKit.Write(kit.Main, "a.txt", "folded\n");
        OrchestrationKit.Write(kit.Main, "b.txt", "folded\n");
        OrchestrationKit.Write(kit.Main, "mine.txt", "the person's\n");
        await kit.GitAsync(kit.Main, "add", "--", "mine.txt");

        var held = await Runner(kit).RunAsync(Run(kit, Step(), fold) with { Instance = ids.Named("commit"), Held = SpeltRun.HeldAmong(ids) }, Token);

        Assert.Equal(HarnessExit.Refused, held.Exit);
        Assert.Equal("'commit' commits only what the run's folds wrote, and the index holds A  mine.txt: commit or unstage it, then resume. Nothing was staged.", held.Error);
        Assert.Empty(kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Commits);
    }

    /// <summary>
    /// The refusal of paths changed since their folds, more than a line has room for, sends the reader to the file the run's
    /// ledger stands in.
    /// </summary>
    [Fact]
    public async Task MorePathsChangedSinceThanALineNames_AreReadInTheFileTheLedgerStandsIn()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        (string Path, string Text)[] folded = [.. Enumerable.Range(0, (Core.Pages.PageRoom.Line / 100) + 1).Select(n => ($"{new string('p', 100)}{n}.txt", "folded\n"))];
        _ = await FoldedAsync(kit, "items[0].fold", folded);

        foreach (var (path, _) in folded)
        {
            OrchestrationKit.Write(kit.Main, path, "edited by hand\n");
        }

        var changed = await Runner(kit).RunAsync(Run(kit, Step(), "items[0].fold"), Token);

        Assert.Equal(HarnessExit.Refused, changed.Exit);
        Assert.Contains("against the run's folds.jsonl) have changed since; ", changed.Error, StringComparison.Ordinal);
    }

    /// <summary>
    /// A registry two work items' folds both wrote is one file: staged whole as the newer fold left it, by the commit of
    /// either, and marked committed for both - the other item's commit then has nothing left to take.
    /// </summary>
    [Fact]
    public async Task ARegistryTwoItemsFoldsWrote_IsStagedWhole_AndSettledForBoth()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var first = await FoldedAsync(kit, "items[0].fold", ("rows.md", "row one\n"));
        var second = await FoldedAsync(kit, "items[1].fold", ("rows.md", "row one\nrow two\n"));

        var ended = await Runner(kit).RunAsync(Run(kit, Step(), "items[0].fold"), Token);

        Assert.True(ended.Passed, ended.Error);
        Assert.Equal("row one\nrow two\n", (await kit.Harness.RunGitAsync(kit.Main, ["show", "HEAD:rows.md"], Token)).StandardOutput);

        var ledger = kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!;

        Assert.Equal([first, second], ledger.Commits[0].Folds);
        Assert.Equal("c1", ledger.Of(second)!.Paths[0].Committed);
        Assert.Empty(FoldLedger.Uncommitted(ledger, differing: null));

        var other = await Runner(kit).RunAsync(Run(kit, Step() with { Name = "other" }, "items[1].fold"), Token);

        Assert.Equal("""{"committed":false,"sha":null,"paths":[],"ignored":[]}""", other.Output!.ToJsonString());
    }

    /// <summary>
    /// A path git ignores is left out of the commit and marked ignored, and one that already holds as HEAD does -
    /// committed by hand - is marked taken by HEAD; neither holds the run unfinished, and with nothing else owed the step
    /// commits nothing.
    /// </summary>
    [Fact]
    public async Task AnIgnoredPath_AndOneCommittedByHand_AreMarked_AndNotCommittedAgain()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var fold = await FoldedAsync(kit, "fold", ("evidence/run.txt", "measured\n"), ("a.txt", "folded\n"));
        await kit.GitAsync(kit.Main, "commit", "--quiet", "-am", "by hand");
        var head = await HeadAsync(kit);

        var ended = await Runner(kit).RunAsync(Run(kit, Step(), "fold"), Token);

        Assert.Equal("""{"committed":false,"sha":null,"paths":[],"ignored":["evidence/run.txt"]}""", ended.Output!.ToJsonString());
        Assert.Equal(head, await HeadAsync(kit));

        var ledger = kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!;

        Assert.Equal([("evidence/run.txt", null, true), ("a.txt", "c1", (bool?)null)], ledger.Of(fold)!.Paths.Select(path => (path.Path, path.Committed, path.Ignored)));
        Assert.Equal((FlowCommitEntry.Committed, head), (ledger.Commits[0].State, ledger.Commits[0].Sha));
        Assert.Empty(FoldLedger.Uncommitted(ledger, differing: null));
    }

    /// <summary>A deletion a fold made is staged as a removal, and committed.</summary>
    [Fact]
    public async Task ADeletion_IsCommittedAsARemoval()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var ledger = Ledger(kit);
        var id = await ledger.IntendAsync(kit.Layout, kit.Main, "fold", 1, "fold", "a1", new AgentPlanned([], [], [], [], null) { Deleted = ["b.txt"] }, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        File.Delete(Path.Combine(kit.Main, "b.txt"));
        await OrchestrationKit.WrittenAsync(ledger, kit.Layout, kit.Main, id);
        ledger.Settle(kit.Layout, id, HarnessExit.Success);

        var ended = await Runner(kit).RunAsync(Run(kit, Step(), "fold"), Token);

        Assert.True(ended.Passed, ended.Error);
        Assert.Empty(await StatusAsync(kit));
        Assert.DoesNotContain("b.txt", (await kit.Harness.RunGitAsync(kit.Main, ["ls-files"], Token)).StandardOutput, StringComparison.Ordinal);
    }

    /// <summary>
    /// What a fold left in a directory that holds a <c>.git</c> of its own now is no file of the main tree's to commit: refused by
    /// name, and nothing staged.
    /// </summary>
    [Fact]
    public async Task AFoldedPathInARepositoryOfItsOwnNow_IsRefused_AndNothingIsStaged()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var ledger = Ledger(kit);
        var id = await ledger.IntendAsync(kit.Layout, kit.Main, "fold", 1, "fold", "a1", new AgentPlanned([], [], [], [], null) { Deleted = ["docs/x.md"] }, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        File.Delete(Path.Combine(kit.Main, "docs", "x.md"));
        await OrchestrationKit.WrittenAsync(ledger, kit.Layout, kit.Main, id);
        ledger.Settle(kit.Layout, id, HarnessExit.Success);
        Directory.CreateDirectory(Path.Combine(kit.Main, "docs", ".git"));

        var ended = await Runner(kit).RunAsync(Run(kit, Step(), "fold"), Token);

        Assert.Equal((false, HarnessExit.Refused), (ended.Passed, ended.Exit));
        Assert.StartsWith("'commit' commits what its folds left at 'docs/x.md' (in 'docs'), in a directory that holds a .git of its own - ", ended.Error, StringComparison.Ordinal);
        Assert.Contains("docs/x.md", (await kit.Harness.RunGitAsync(kit.Main, ["ls-files"], Token)).StandardOutput, StringComparison.Ordinal);
    }

    /// <summary>
    /// A path a fold deleted that holds a directory now - a repository made there among what one may be, whose own git a
    /// removal staged over it would ask about its work tree - is changed since: refused, and nothing staged.
    /// </summary>
    [Fact]
    public async Task ADeletionWhosePathHoldsADirectoryNow_IsChangedSince_AndNothingIsStaged()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var ledger = Ledger(kit);
        var id = await ledger.IntendAsync(kit.Layout, kit.Main, "fold", 1, "fold", "a1", new AgentPlanned([], [], [], [], null) { Deleted = ["b.txt"] }, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        File.Delete(Path.Combine(kit.Main, "b.txt"));
        await OrchestrationKit.WrittenAsync(ledger, kit.Layout, kit.Main, id);
        ledger.Settle(kit.Layout, id, HarnessExit.Success);
        Directory.CreateDirectory(Path.Combine(kit.Main, "b.txt"));
        File.WriteAllText(Path.Combine(kit.Main, "b.txt", "inside.txt"), "made since\n");

        var ended = await Runner(kit).RunAsync(Run(kit, Step(), "fold"), Token);

        Assert.False(ended.Passed);
        Assert.Equal(HarnessExit.Refused, ended.Exit);
        Assert.Equal("'b.txt' (folded by 'fold') has changed since; commit or restore it, then resume. Nothing was staged.", ended.Error);
        Assert.Contains("b.txt", (await kit.Harness.RunGitAsync(kit.Main, ["ls-files"], Token)).StandardOutput, StringComparison.Ordinal);
    }

    /// <summary>
    /// Where the configuration declares a template, the message is it filled from the step's variables and the defaults,
    /// the step's own message unused; a message that would be none fails the step 12 before anything is staged.
    /// </summary>
    [Fact]
    public async Task TheMessage_IsTheTemplateFilled_AndNoneFailsTheStep12()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        _ = await FoldedAsync(kit, "fold", ("a.txt", "folded\n"));
        Templated(kit.Main);

        var none = await Runner(kit).RunAsync(Run(kit, Step(), "fold"), Token);

        Assert.Equal(HarnessExit.ConfigInvalid, none.Exit);
        Assert.Equal("'commit' gives no value for 'summary', which commit.template requires: add it under the step's variables. Nothing was staged.", none.Error);

        var ended = await Runner(kit).RunAsync(Run(kit, Step() with { Variables = new Dictionary<string, string> { ["Summary"] = "the fold" } }, "fold"), Token);

        Assert.True(ended.Passed, ended.Error);
        Assert.Equal("chore: the fold\n", await MessageAsync(kit));
    }

    /// <summary>
    /// git refusing the commit - a hook that says no - fails the step 20 with git's words, unstages what it staged and marks
    /// the set unstaged, its paths owed still; the next attempt stages them whole and commits.
    /// </summary>
    [Fact]
    public async Task AHookThatRefuses_UnstagesTheSet_AndFailsTheStep20()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var fold = await FoldedAsync(kit, "fold", ("a.txt", "folded\n"));
        var hook = Path.Combine(kit.Main, ".git", "hooks", "pre-commit");
        File.WriteAllText(hook, "#!/bin/sh\necho 'the hook says no' >&2\nexit 1\n");

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hook, File.GetUnixFileMode(hook) | UnixFileMode.UserExecute);
        }

        var refused = await Runner(kit).RunAsync(Run(kit, Step(), "fold"), Token);

        Assert.Equal(HarnessExit.CommandFailed, refused.Exit);
        Assert.Contains("the hook says no", refused.Error, StringComparison.Ordinal);
        Assert.EndsWith("; what it staged was unstaged: fix what git reported, then resume.", refused.Error, StringComparison.Ordinal);
        Assert.Equal([" M a.txt"], await StatusAsync(kit));
        Assert.Equal(FlowCommitEntry.Unstaged, kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Commits[0].State);

        File.Delete(hook);
        var ended = await Runner(kit).RunAsync(Run(kit, Step(), "fold", attempt: 2), Token);

        Assert.True(ended.Passed, ended.Error);
        var ledger = kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!;

        Assert.Equal(("c2", FlowCommitEntry.Committed, 2), (ledger.Commits[1].Id, ledger.Commits[1].State, ledger.Commits[1].Attempt));
        Assert.Equal("c2", ledger.Of(fold)!.Paths[0].Committed);
    }

    /// <summary>
    /// The repository's commit hooks run in the person's own locale, as in their shell: started in a known locale other
    /// than C, the tool's git runs a pre-commit hook that sees exactly that <c>LC_ALL</c> and <c>LANG</c> - never the C
    /// every other git of the tool's runs under - and the commit is made.
    /// </summary>
    [Fact]
    public async Task ACommitsHooks_RunInThePersonsOwnLocale()
    {
        const string Locale = "C.UTF-8";
        const string Language = "en_US.UTF-8";
        using var temp = new TempDirectory();
        using var seen = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        _ = await FoldedAsync(kit, "fold", ("a.txt", "folded\n"));
        var hook = Path.Combine(kit.Main, ".git", "hooks", "pre-commit");
        var said = seen.Combine("locale.txt");
        File.WriteAllText(hook, $"#!/bin/sh\nprintf '%s|%s' \"$LC_ALL\" \"$LANG\" > '{said.Replace('\\', '/')}'\n");

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hook, File.GetUnixFileMode(hook) | UnixFileMode.UserExecute);
        }

        // The person's shell, as the tool inherits it: a locale of its own, whatever the machine running the test has.
        var git = new GitClient(new InTheLocale(kit.Harness.ProcessRunner, Locale, Language), kit.Harness.Output, WindowsDouble.Disks(), localVariables: kit.Harness.LocalVariables);
        var ended = await Runner(kit, git, new GitPublisher(git, new DssHarness.Core.Ci.GhProcess(kit.Harness.ProcessRunner, kit.Harness.LocalVariables))).RunAsync(Run(kit, Step(), "fold"), Token);

        Assert.True(ended.Passed, ended.Error);
        Assert.Equal($"{Locale}|{Language}", File.ReadAllText(said));
        Assert.Equal(FlowCommitEntry.Committed, kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Commits[0].State);
    }

    /// <summary>
    /// A staged set an attempt before left - cut off after its commit was made - is settled as committed where HEAD moved
    /// and holds it, and the step is done with that commit, making none.
    /// </summary>
    [Fact]
    public async Task ASetLeftStaged_IsCommittedWhereHeadMovedAndHoldsIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var fold = await FoldedAsync(kit, "fold", ("a.txt", "folded\n"));
        var before = await HeadAsync(kit);
        var id = Ledger(kit).Staging(kit.Layout, "commit", 1, before, [new FlowCommitPath("a.txt", FileContentHash.Of("folded\n"u8))], [fold]);
        await kit.GitAsync(kit.Main, "commit", "--quiet", "-am", "the commit the crash cut off");
        var made = await HeadAsync(kit);

        var ended = await Runner(kit).RunAsync(Run(kit, Step(), "fold", attempt: 2), Token);

        Assert.Equal($$"""{"committed":true,"sha":"{{made}}","paths":["a.txt"],"ignored":[]}""", ended.Output!.ToJsonString());
        Assert.Equal(made, await HeadAsync(kit));

        var ledger = kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!;

        Assert.Equal((id, FlowCommitEntry.Committed, made), (Assert.Single(ledger.Commits).Id, ledger.Commits[0].State, ledger.Commits[0].Sha));
        Assert.Equal(id, ledger.Of(fold)!.Paths[0].Committed);
    }

    /// <summary>
    /// A staged set an attempt before left with no commit made - HEAD where it was - is unstaged and marked so, and the
    /// attempt stages it again whole and commits it; another instance's set is left as it is.
    /// </summary>
    [Fact]
    public async Task ASetLeftStaged_WithNoCommitMade_IsUnstaged_AndStagedAgainWhole()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var fold = await FoldedAsync(kit, "fold", ("a.txt", "folded\n"));
        var ledger = Ledger(kit);
        var head = await HeadAsync(kit);
        var others = ledger.Staging(kit.Layout, "other", 1, head, [new FlowCommitPath("b.txt", null)], [fold]);
        var left = ledger.Staging(kit.Layout, "commit", 1, head, [new FlowCommitPath("a.txt", FileContentHash.Of("folded\n"u8))], [fold]);
        await kit.GitAsync(kit.Main, "add", "--", "a.txt");

        var ended = await Runner(kit).RunAsync(Run(kit, Step(), "fold", attempt: 2), Token);

        Assert.True(ended.Passed, ended.Error);
        Assert.NotEqual(head, await HeadAsync(kit));

        var file = kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!;

        Assert.Equal(
            [(others, FlowCommitEntry.Staged), (left, FlowCommitEntry.Unstaged), ("c3", FlowCommitEntry.Committed)],
            file.Commits.Select(commit => (commit.Id, commit.State)));
        Assert.Equal("c3", file.Of(fold)!.Paths[0].Committed);
    }

    /// <summary>
    /// A set an attempt before left staged with HEAD where it was and its paths as HEAD holds them - its paths committed
    /// by hand, the attempt cut off before it marked them so - is no commit of the step's: it is unstaged, the paths are
    /// marked taken by HEAD again, and the step committed nothing.
    /// </summary>
    [Fact]
    public async Task ASetLeftStaged_WithHeadUnmovedAndItsPathsAsHeadHoldsThem_IsNoCommitOfTheSteps()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var fold = await FoldedAsync(kit, "fold", ("a.txt", "folded\n"));
        await kit.GitAsync(kit.Main, "commit", "--quiet", "-am", "by hand");
        var head = await HeadAsync(kit);
        var left = Ledger(kit).Staging(kit.Layout, "commit", 1, head, [new FlowCommitPath("a.txt", FileContentHash.Of("folded\n"u8))], [fold]);

        var ended = await Runner(kit).RunAsync(Run(kit, Step(), "fold", attempt: 2), Token);

        Assert.Equal("""{"committed":false,"sha":null,"paths":[],"ignored":[]}""", ended.Output!.ToJsonString());
        Assert.Equal(
            [(left, FlowCommitEntry.Unstaged, (string?)null), ("c2", FlowCommitEntry.Committed, head)],
            kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Commits.Select(commit => (commit.Id, commit.State, commit.Sha)));
    }

    /// <summary>
    /// Settling a set an attempt before left unstages its own paths alone: what else the index holds is the person's, left
    /// staged, and refused as an index that is not empty.
    /// </summary>
    [Fact]
    public async Task SettlingASetLeftStaged_LeavesThePersonsOwnStagedWorkAlone()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var fold = await FoldedAsync(kit, "fold", ("a.txt", "folded\n"));
        var left = Ledger(kit).Staging(kit.Layout, "commit", 1, await HeadAsync(kit), [new FlowCommitPath("a.txt", FileContentHash.Of("folded\n"u8))], [fold]);
        OrchestrationKit.Write(kit.Main, "mine.txt", "the person's\n");
        await kit.GitAsync(kit.Main, "add", "--", "a.txt", "mine.txt");

        var refused = await Runner(kit).RunAsync(Run(kit, Step(), "fold", attempt: 2), Token);

        Assert.Equal(HarnessExit.Refused, refused.Exit);
        Assert.Equal("'commit' commits only what the run's folds wrote, and the index holds A  mine.txt: commit or unstage it, then resume. Nothing was staged.", refused.Error);
        Assert.Equal([" M a.txt", "A  mine.txt"], await StatusAsync(kit));
        Assert.Equal(FlowCommitEntry.Unstaged, kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Commits.Single(commit => commit.Id == left).State);
    }

    /// <summary>
    /// A path a fold wrote that lies below a link now - its directory turned into one - is none the main tree holds,
    /// though the link leads to the very file the fold left: changed since, refused and nothing staged, until HEAD holds
    /// none either. Nothing looks it up through the link, and git is not asked to read it.
    /// </summary>
    [Fact]
    public async Task APathBelowALinkNow_IsChangedSince_UntilHeadHoldsNoneEither_AndNothingLooksThroughTheLink()
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await FoldedAsync(kit, "fold", ("docs/x.md", "folded\n"), ("a.txt", "folded\n"));
        Directory.Delete(Path.Combine(kit.Main, "docs"), recursive: true);
        OrchestrationKit.Write(elsewhere.Path, "x.md", "folded\n");
        TestLinks.OrSkip(() => TestLinks.DirectoryLink(Path.Combine(kit.Main, "docs"), elsewhere.Path));
        var files = new LooksThrough(kit.Harness.FileSystem, Path.Combine(kit.Main, "docs"));
        var read = new List<string>();
        var git = new InterceptingGitClient(kit.Harness.GitClient) { BeforeListStagedIds = read.AddRange };

        var refused = await Runner(kit, git, fileSystem: files).RunAsync(Run(kit, Step(), "fold"), Token);

        Assert.Equal(
            (HarnessExit.Refused, "'docs/x.md' (folded by 'fold') has changed since; commit or restore it, then resume. Nothing was staged."),
            (refused.Exit, refused.Error));

        // Taken out of HEAD by hand, with what git would see through the link left where it is.
        await kit.GitAsync(kit.Main, "rm", "--quiet", "--cached", "--", "docs/x.md");
        await kit.GitAsync(kit.Main, "commit", "--quiet", "-m", "the directory is a link now");
        File.AppendAllText(Path.Combine(kit.Main, ".git", "info", "exclude"), "/docs\n");

        var ended = await Runner(kit, git, fileSystem: files).RunAsync(Run(kit, Step(), "fold"), Token);

        Assert.True(ended.Passed, ended.Error);
        Assert.Equal(["a.txt"], ended.Output!["paths"]!.AsArray().Select(path => path!.GetValue<string>()));
        Assert.DoesNotContain("docs/x.md", read);
        Assert.Empty(files.Looked);
        Assert.Equal("folded\n", OrchestrationKit.Read(elsewhere.Path, "x.md"));
    }

    /// <summary>
    /// A staged set an attempt before left - a fold's deletion, cut off after its commit was made - whose directory is a
    /// link now, to one that holds a file of that name, is settled as committed: below a link the main tree holds no file,
    /// as the set staged, and HEAD holds none, whatever the link leads to. Nothing looks it up through the link.
    /// </summary>
    [Fact]
    public async Task ASetLeftStaged_OfADeletionBelowALinkNow_IsCommitted_AndNothingLooksThroughTheLink()
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var ledger = Ledger(kit);
        var fold = await ledger.IntendAsync(kit.Layout, kit.Main, "fold", 1, "fold", "a1", new AgentPlanned([], [], [], [], null) { Deleted = ["docs/x.md"] }, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        File.Delete(Path.Combine(kit.Main, "docs", "x.md"));
        await OrchestrationKit.WrittenAsync(ledger, kit.Layout, kit.Main, fold);
        ledger.Settle(kit.Layout, fold, HarnessExit.Success);
        var id = ledger.Staging(kit.Layout, "commit", 1, await HeadAsync(kit), [new FlowCommitPath("docs/x.md", null)], [fold]);
        await kit.GitAsync(kit.Main, "commit", "--quiet", "-am", "the commit the crash cut off");
        var made = await HeadAsync(kit);
        Directory.Delete(Path.Combine(kit.Main, "docs"), recursive: true);
        OrchestrationKit.Write(elsewhere.Path, "x.md", "x\n");
        TestLinks.OrSkip(() => TestLinks.DirectoryLink(Path.Combine(kit.Main, "docs"), elsewhere.Path));
        var files = new LooksThrough(kit.Harness.FileSystem, Path.Combine(kit.Main, "docs"));

        var ended = await Runner(kit, fileSystem: files).RunAsync(Run(kit, Step(), "fold", attempt: 2), Token);

        Assert.Equal($$"""{"committed":true,"sha":"{{made}}","paths":["docs/x.md"],"ignored":[]}""", ended.Output!.ToJsonString());

        var file = kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!;

        Assert.Equal((id, FlowCommitEntry.Committed, made), (Assert.Single(file.Commits).Id, file.Commits[0].State, file.Commits[0].Sha));
        Assert.Empty(files.Looked);
        Assert.Equal("x\n", OrchestrationKit.Read(elsewhere.Path, "x.md"));
    }

    /// <summary>
    /// A path committed by hand after a person changed it holds as HEAD does and not what the folds found there: HEAD took
    /// it, as the refusal's remedy says. One whose fold's change was undone - put back as it was - still refuses, and so
    /// does one edited and not committed.
    /// </summary>
    [Fact]
    public async Task APathCommittedByHandAfterAnEdit_IsTakenByHead_AndOneUndoneStillRefuses()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var fold = await FoldedAsync(kit, "fold", ("a.txt", "folded\n"), ("b.txt", "folded\n"));
        OrchestrationKit.Write(kit.Main, "a.txt", "folded, then edited\n");
        await kit.GitAsync(kit.Main, "commit", "--quiet", "-m", "the edit, by hand", "--", "a.txt");
        OrchestrationKit.Write(kit.Main, "b.txt", "two\n");

        var undone = await Runner(kit).RunAsync(Run(kit, Step(), "fold"), Token);

        Assert.Equal(HarnessExit.Refused, undone.Exit);
        Assert.Equal("'b.txt' (folded by 'fold') has changed since; commit or restore it, then resume. Nothing was staged.", undone.Error);
        Assert.DoesNotContain("a.txt", undone.Error, StringComparison.Ordinal);

        OrchestrationKit.Write(kit.Main, "b.txt", "folded\n");
        var head = await HeadAsync(kit);
        var ended = await Runner(kit).RunAsync(Run(kit, Step(), "fold"), Token);

        Assert.Equal($$$"""{"committed":true,"sha":"{{{await HeadAsync(kit)}}}","paths":["b.txt"],"ignored":[],"isolation":{"mode":"required","none":"the test asked none"}}""", ended.Output!.ToJsonString());

        var ledger = kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!;

        Assert.Equal((head, FileContentHash.Of("folded, then edited\n"u8)), (ledger.Commits[0].Sha, ledger.Commits[0].Paths[0].Digest));
        Assert.Equal(["c1", "c2"], ledger.Of(fold)!.Paths.Select(path => path.Committed));
    }

    /// <summary>
    /// Under core.autocrlf, a fold's file HEAD holds with CRLF - committed by hand, git add keeping the carriage returns
    /// the index held - is the tree's byte for byte: taken by HEAD, nothing staged and no commit asked of git, never a
    /// change to stage again that git add finds none in.
    /// </summary>
    [Fact]
    public async Task AFileHeadHoldsWithCarriageReturnsUnderAutocrlf_CommittedByHand_IsTakenByHead()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.GitAsync(kit.Main, "config", "core.autocrlf", "false");
        OrchestrationKit.Write(kit.Main, "a.txt", "one\r\n");
        await kit.GitAsync(kit.Main, "add", "--", "a.txt");
        await kit.GitAsync(kit.Main, "commit", "--quiet", "-m", "a file with carriage returns");
        await kit.GitAsync(kit.Main, "config", "core.autocrlf", "true");
        var fold = await FoldedAsync(kit, "fold", ("a.txt", "folded\r\n"));
        await kit.GitAsync(kit.Main, "commit", "--quiet", "-m", "the fold, by hand", "--", "a.txt");
        var head = await HeadAsync(kit);

        Assert.Equal("folded\r\n", (await kit.Harness.RunGitAsync(kit.Main, ["show", "HEAD:a.txt"], Token)).StandardOutput);

        var ended = await Runner(kit).RunAsync(Run(kit, Step(), "fold"), Token);

        Assert.Equal((true, HarnessExit.Success, null), (ended.Passed, ended.Exit, ended.Error));
        Assert.Equal("""{"committed":false,"sha":null,"paths":[],"ignored":[]}""", ended.Output!.ToJsonString());
        Assert.Equal(head, await HeadAsync(kit));
        Assert.Equal(["c1"], kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Of(fold)!.Paths.Select(path => path.Committed));
    }

    /// <summary>
    /// Run again once it has committed - resumed after the commit, before the engine wrote the step done - the step answers
    /// the commit it made, committed true, and stages nothing: as the first answered it, but for the isolation the first
    /// ran the repository's hooks under, for it runs none.
    /// </summary>
    [Fact]
    public async Task RunAgainOnceItHasCommitted_TheStepAnswersTheCommitItMade()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        _ = await FoldedAsync(kit, "fold", ("a.txt", "folded\n"));

        var first = await Runner(kit).RunAsync(Run(kit, Step(), "fold"), Token);
        var publisher = Substitute.For<IGitPublisher>();
        var again = await Runner(kit, publisher: publisher).RunAsync(Run(kit, Step(), "fold", attempt: 2), Token);

        Assert.True(again.Passed, again.Error);
        Assert.Equal($$"""{"committed":true,"sha":"{{await HeadAsync(kit)}}","paths":["a.txt"],"ignored":[]}""", again.Output!.ToJsonString());
        Assert.Equal($$$"""{"committed":true,"sha":"{{{await HeadAsync(kit)}}}","paths":["a.txt"],"ignored":[],"isolation":{"mode":"required","none":"the test asked none"}}""", first.Output!.ToJsonString());
        Assert.Empty(publisher.ReceivedCalls());
    }

    /// <summary>
    /// A path marked ignored is asked of git again at each commit: where git no longer ignores it, its mark is cleared and
    /// it is committed like any other.
    /// </summary>
    [Fact]
    public async Task AnIgnoredMark_IsClearedWhereGitNoLongerIgnoresThePath()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var fold = await FoldedAsync(kit, "fold", ("evidence/run.txt", "measured\n"), ("a.txt", "folded\n"));
        _ = await Runner(kit).RunAsync(Run(kit, Step(), "fold"), Token);
        var gitignore = Path.Combine(kit.Main, ".gitignore");
        File.WriteAllText(gitignore, File.ReadAllText(gitignore).Replace("/evidence/\n", string.Empty, StringComparison.Ordinal));

        var ended = await Runner(kit).RunAsync(Run(kit, Step(), "fold", attempt: 2), Token);

        Assert.True(ended.Passed, ended.Error);
        Assert.Equal($$$"""{"committed":true,"sha":"{{{await HeadAsync(kit)}}}","paths":["evidence/run.txt"],"ignored":[],"isolation":{"mode":"required","none":"the test asked none"}}""", ended.Output!.ToJsonString());
        Assert.Equal(
            [("evidence/run.txt", "c2", (bool?)null), ("a.txt", "c1", null)],
            kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Of(fold)!.Paths.Select(path => (path.Path, path.Committed, path.Ignored)));
    }

    /// <summary>
    /// The message is filled only where something will be committed: a step that names none, where the configuration
    /// declares no template, is done where each path it owes was committed by hand.
    /// </summary>
    [Fact]
    public async Task WithNothingLeftToStage_NoMessageIsAsked()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        _ = await FoldedAsync(kit, "fold", ("a.txt", "folded\n"));
        await kit.GitAsync(kit.Main, "add", "--", "a.txt");
        await kit.GitAsync(kit.Main, "commit", "--quiet", "-m", "by hand");

        var ended = await Runner(kit).RunAsync(Run(kit, Step() with { Message = null }, "fold"), Token);

        Assert.True(ended.Passed, ended.Error);
        Assert.Equal("""{"committed":false,"sha":null,"paths":[],"ignored":[]}""", ended.Output!.ToJsonString());
    }

    /// <summary>A path git ignores is left out whatever it holds: changed after its fold, it neither refuses the commit nor is staged.</summary>
    [Fact]
    public async Task AnIgnoredPathChangedSince_NeitherRefusesNorIsStaged()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var fold = await FoldedAsync(kit, "fold", ("evidence/run.txt", "measured\n"), ("a.txt", "folded\n"));
        OrchestrationKit.Write(kit.Main, "evidence/run.txt", "measured again\n");

        var ended = await Runner(kit).RunAsync(Run(kit, Step(), "fold"), Token);

        Assert.True(ended.Passed, ended.Error);
        Assert.Equal(["a.txt"], ended.Output!["paths"]!.AsArray().Select(path => path!.GetValue<string>()));
        Assert.True(kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Of(fold)!.Paths[0].Ignored);
    }

    /// <summary>
    /// A staged set an attempt before left where HEAD moved and does not hold it - a person committed something else, and
    /// the set is still in the index - is unstaged and marked so, and staged again whole.
    /// </summary>
    [Fact]
    public async Task ASetLeftStaged_WhereHeadMovedAndDoesNotHoldIt_IsUnstaged_AndStagedAgain()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var fold = await FoldedAsync(kit, "fold", ("a.txt", "folded\n"));
        var left = Ledger(kit).Staging(kit.Layout, "commit", 1, await HeadAsync(kit), [new FlowCommitPath("a.txt", FileContentHash.Of("folded\n"u8))], [fold]);
        OrchestrationKit.Write(kit.Main, "other.txt", "the person's\n");
        await kit.GitAsync(kit.Main, "add", "--", "other.txt");
        await kit.GitAsync(kit.Main, "commit", "--quiet", "-m", "something else", "--", "other.txt");
        await kit.GitAsync(kit.Main, "add", "--", "a.txt");

        var ended = await Runner(kit).RunAsync(Run(kit, Step(), "fold", attempt: 2), Token);

        Assert.True(ended.Passed, ended.Error);

        var ledger = kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!;

        Assert.Equal([(left, FlowCommitEntry.Unstaged), ("c2", FlowCommitEntry.Committed)], ledger.Commits.Select(commit => (commit.Id, commit.State)));
        Assert.Equal("c2", ledger.Of(fold)!.Paths[0].Committed);
        Assert.Empty(await StatusAsync(kit));
    }

    /// <summary>
    /// git refusing to stage - its index locked - fails the step 20, and where it will not unstage either the set stays
    /// staged, said; the next attempt settles it and commits.
    /// </summary>
    [Fact]
    public async Task AStagingGitRefuses_FailsTheStep20_AndTheNextAttemptSettlesIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var fold = await FoldedAsync(kit, "fold", ("a.txt", "folded\n"));
        var locked = Path.Combine(kit.Main, ".git", "index.lock");
        File.WriteAllText(locked, string.Empty);

        var refused = await Runner(kit).RunAsync(Run(kit, Step(), "fold"), Token);

        Assert.Equal(HarnessExit.CommandFailed, refused.Exit);
        Assert.Contains("git could not stage 1 path(s): ", refused.Error, StringComparison.Ordinal);
        Assert.EndsWith("fix what git reported, then resume, which settles it.", refused.Error, StringComparison.Ordinal);
        Assert.Equal(FlowCommitEntry.Staged, kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Commits[0].State);

        File.Delete(locked);
        var ended = await Runner(kit).RunAsync(Run(kit, Step(), "fold", attempt: 2), Token);

        Assert.True(ended.Passed, ended.Error);
        Assert.Equal(
            [FlowCommitEntry.Unstaged, FlowCommitEntry.Committed],
            kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Commits.Select(commit => commit.State));
        Assert.Equal("c2", kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Of(fold)!.Paths[0].Committed);
    }

    /// <summary>
    /// git not answering what the step asks before anything is staged - the branch, the tree's status - ends it unmeasured,
    /// to be run again, nothing staged; and the run after commits. Red where it fails in git's code, which nothing waits for.
    /// </summary>
    [Fact]
    public async Task GitSilentBeforeAnythingIsStaged_EndsTheStepUnmeasured_AndTheNextRunCommits()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        _ = await FoldedAsync(kit, "fold", ("a.txt", "folded\n"));
        var git = new InterceptingGitClient(kit.Harness.GitClient) { ResolveCommitFails = (_, reference) => reference == "HEAD" };

        var silent = FlowStepResult.Raised(await Assert.ThrowsAsync<HarnessException>(() => Runner(kit, git: git).RunAsync(Run(kit, Step(), "fold"), Token)));

        Assert.Equal((false, DssHarness.Core.Execution.LegExit.InputsMoved, true), (silent.Passed, silent.Exit, silent.NotAnswered));
        Assert.Empty(kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Commits);
        Assert.True((await Runner(kit).RunAsync(Run(kit, Step(), "fold", attempt: 2), Token)).Passed);
    }

    /// <summary>
    /// A commit a hook swept more into, whose id git then did not say, is held to its set by the attempt that finds it: that
    /// one fails (20) naming what else went in, once, and the next settles it as the person left it. Red where a commit
    /// found is taken for the step's whatever it holds.
    /// </summary>
    [Fact]
    public async Task ACommitWhoseIdGitDidNotSay_IsHeldToItsSetByTheAttemptThatFindsIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        _ = await FoldedAsync(kit, "fold", ("a.txt", "folded\n"));
        OrchestrationKit.Write(kit.Main, "other.txt", "not the fold's\n");
        var hook = Path.Combine(kit.Main, ".git", "hooks", "pre-commit");
        File.WriteAllText(hook, "#!/bin/sh\ngit add other.txt\n");

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hook, File.GetUnixFileMode(hook) | UnixFileMode.UserExecute);
        }

        var before = await HeadAsync(kit);
        var staged = false;
        var git = new InterceptingGitClient(kit.Harness.GitClient)
        {
            ResolveCommitFails = (_, reference) => reference == "HEAD" && (staged |= kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Commits.Count > 0),
        };

        var publisher = new GitPublisher(git, new DssHarness.Core.Ci.GhProcess(kit.Harness.ProcessRunner, kit.Harness.LocalVariables));
        var said = await Assert.ThrowsAsync<HarnessException>(() => Runner(kit, git: git, publisher: publisher).RunAsync(Run(kit, Step(), "fold"), Token));
        Assert.StartsWith("git made the commit, which stands, and its id could not be read: ", said.Message, StringComparison.Ordinal);

        var made = await HeadAsync(kit);
        File.Delete(hook);
        var found = await Runner(kit).RunAsync(Run(kit, Step(), "fold", attempt: 2), Token);

        Assert.Equal(
            (false, HarnessExit.CommandFailed, $"what 'commit' staged is in {made}, and that is not what its folds left alone: it took 'other.txt' besides. The commit is left as it is: keep it, or undo it with git reset --soft {before}, then resume, which settles it."),
            (found.Passed, found.Exit, found.Error));
        Assert.Equal(["other.txt"], Assert.Single(kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Commits).Strayed!.Besides);

        var kept = await Runner(kit).RunAsync(Run(kit, Step(), "fold", attempt: 3), Token);
        Assert.Equal($$"""{"committed":true,"sha":"{{made}}","paths":["a.txt"],"ignored":[]}""", kept.Output!.ToJsonString());
    }

    /// <summary>
    /// The commit found is held to its own parent: a person's own commit made between the staging and it is no part of it,
    /// so the set committed alone after one settles, and one that took more says that alone, naming an undo that leaves the
    /// person's commit before it - with what was committed after it said to go too. Red where it is compared with the commit
    /// the branch named as the set was staged.
    /// </summary>
    /// <param name="unborn">Whether the branch had no commit as the set was staged.</param>
    /// <param name="more">Whether the commit that took the set took another path too, and another commit was made after it.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ACommitFoundAfterAPersonsOwn_IsHeldToItsOwnParent(bool unborn, bool more)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);

        if (unborn)
        {
            await kit.GitAsync(kit.Main, "checkout", "--quiet", "--orphan", "fresh");
            await kit.GitAsync(kit.Main, "rm", "-r", "--cached", "--quiet", ".");
        }

        _ = await FoldedAsync(kit, "fold", ("a.txt", "folded\n"));
        var died = Substitute.For<IGitPublisher>();
        died.CommitAsync(default!, default!, default, default, default, Token).ReturnsForAnyArgs(Task.FromException<string>(new InvalidOperationException("the process died")));
        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => Runner(kit, publisher: died).RunAsync(Run(kit, Step(), "fold"), Token));
        _ = Assert.Single(kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Commits);

        OrchestrationKit.Write(kit.Main, "person.txt", "a person's\n");
        await kit.GitAsync(kit.Main, "add", "person.txt");
        await kit.GitAsync(kit.Main, "commit", "--quiet", "-m", "a person's own");
        var persons = await HeadAsync(kit);
        OrchestrationKit.Write(kit.Main, "more.txt", "more\n");
        await kit.GitAsync(kit.Main, [.. new[] { "add", "a.txt" }, .. more ? ["more.txt"] : Array.Empty<string>()]);
        await kit.GitAsync(kit.Main, "commit", "--quiet", "-m", "the set");
        var took = await HeadAsync(kit);

        if (more)
        {
            await kit.GitAsync(kit.Main, "commit", "--quiet", "--allow-empty", "-m", "after it");
        }

        var found = await Runner(kit).RunAsync(Run(kit, Step(), "fold", attempt: 2), Token);

        Assert.Equal(
            more
                ? (false, HarnessExit.CommandFailed, $"what 'commit' staged is in {took}, and that is not what its folds left alone: it took 'more.txt' besides. The commit is left as it is: keep it, or undo it, and every commit made after it, with git reset --soft {persons}, then resume, which settles it.")
                : (true, HarnessExit.Success, null),
            (found.Passed, found.Exit, found.Error));
    }

    /// <summary>On a branch with no commit yet the commit is the branch's first, holding the folds' paths and nothing else.</summary>
    [Fact]
    public async Task OnABranchWithNoCommitYet_TheCommitIsItsFirst()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.GitAsync(kit.Main, "checkout", "--quiet", "--orphan", "fresh");
        await kit.GitAsync(kit.Main, "rm", "-r", "--cached", "--quiet", ".");
        _ = await FoldedAsync(kit, "fold", ("a.txt", "folded\n"));

        var ended = await Runner(kit).RunAsync(Run(kit, Step(), "fold"), Token);

        Assert.True(ended.Passed, ended.Error);
        Assert.Equal("a.txt\n", (await kit.Harness.RunGitAsync(kit.Main, ["ls-files"], Token)).StandardOutput);
        Assert.Equal("1\n", (await kit.Harness.RunGitAsync(kit.Main, ["rev-list", "--count", "HEAD"], Token)).StandardOutput);
        Assert.Null(kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Commits[0].Head);
    }

    /// <summary>A commit the engine handed no folds it read is the engine's own fault (70), never read as owing nothing.</summary>
    [Fact]
    public async Task ACommitHandedNoFolds_IsTheEnginesFault()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        _ = await FoldedAsync(kit, "fold", ("a.txt", "folded\n"));

        var fault = await Assert.ThrowsAsync<HarnessException>(() => Runner(kit).RunAsync(Run(kit, Step(), "fold") with { Read = new Dictionary<string, FlowValue>() }, Token));

        Assert.Equal((HarnessExit.InternalError, "'commit' was handed no names its folds read where it started"), (fault.ExitCode, fault.Message));
    }

    /// <summary>A fold upstream whose intent nobody settled leaves what it wrote untold: the step fails 13 naming it, and stages nothing.</summary>
    [Fact]
    public async Task AnUpstreamIntentNobodySettled_IsRefused()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        _ = await Ledger(kit).IntendAsync(kit.Layout, kit.Main, "fold", 1, "fold", "a1", new AgentPlanned([], [], [], [], null) { Written = ["a.txt"] }, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);

        var refused = await Runner(kit).RunAsync(Run(kit, Step(), "fold"), Token);

        Assert.Equal(HarnessExit.Refused, refused.Exit);
        Assert.StartsWith("'commit' commits the folds upstream of it, and 'fold' left a fold's intent nobody settled", refused.Error, StringComparison.Ordinal);
    }

    /// <summary>
    /// A staged set an attempt before left - cut off after its git add, before its git commit - whose paths the tree no
    /// longer holds as it staged them is no commit of the step's, whatever HEAD did since: a person who put the index and
    /// the tree back and took another's commit leaves a HEAD that moved and paths that read clean, and the set is unstaged,
    /// never settled as taken by that commit; the fold's path is owed still, and refused as changed since.
    /// </summary>
    [Fact]
    public async Task ASetLeftStaged_WhoseTreeHoldsNotWhatItStaged_IsNeverSettledByACommitThatMovedHead()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var fold = await FoldedAsync(kit, "fold", ("a.txt", "folded\n"));
        var left = Ledger(kit).Staging(kit.Layout, "commit", 1, await HeadAsync(kit), [new FlowCommitPath("a.txt", FileContentHash.Of("folded\n"u8))], [fold]);
        await kit.GitAsync(kit.Main, "add", "--", "a.txt");

        // The person puts the index and the tree back, then takes another's commit: HEAD moves, and nothing reads changed.
        await kit.GitAsync(kit.Main, "reset", "--quiet", "--hard");
        OrchestrationKit.Write(kit.Main, "other.txt", "another's\n");
        await kit.GitAsync(kit.Main, "add", "--", "other.txt");
        await kit.GitAsync(kit.Main, "commit", "--quiet", "-m", "another's work");
        var foreign = await HeadAsync(kit);

        var ended = await Runner(kit).RunAsync(Run(kit, Step(), "fold", attempt: 2), Token);

        Assert.Equal(
            (false, HarnessExit.Refused, "'a.txt' (folded by 'fold') has changed since; commit or restore it, then resume. Nothing was staged."),
            (ended.Passed, ended.Exit, ended.Error));
        Assert.Equal(foreign, await HeadAsync(kit));

        var ledger = kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!;

        Assert.Equal([(left, FlowCommitEntry.Unstaged, (string?)null)], ledger.Commits.Select(commit => (commit.Id, commit.State, commit.Sha)));
        Assert.Null(ledger.Of(fold)!.Paths[0].Committed);
    }

    /// <summary>
    /// A path git's status does not look at - marked assume-unchanged or skip-worktree - is held to HEAD by what it holds,
    /// never by status's silence: a fold's change of it is no commit made by hand, and since git add would not stage it,
    /// the step is refused naming each, nothing staged and nothing marked taken.
    /// </summary>
    [Fact]
    public async Task APathStatusDoesNotLookAt_IsHeldToHeadByWhatItHolds_AndRefusedForItsMark()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var fold = await FoldedAsync(kit, "fold", ("a.txt", "folded\n"), ("b.txt", "folded\n"));
        await kit.GitAsync(kit.Main, "update-index", "--assume-unchanged", "--", "a.txt");
        await kit.GitAsync(kit.Main, "update-index", "--skip-worktree", "--", "b.txt");
        var head = await HeadAsync(kit);

        var ended = await Runner(kit).RunAsync(Run(kit, Step(), "fold"), Token);

        Assert.Equal(
            (false, HarnessExit.Refused, "'commit' commits what its folds left at 'a.txt' (assume-unchanged), 'b.txt' (skip-worktree), which git add would not stage: clear each mark with git update-index --no-assume-unchanged -- <path>, or --no-skip-worktree, then resume. Nothing was staged."),
            (ended.Passed, ended.Exit, ended.Error));
        Assert.Equal(head, await HeadAsync(kit));

        var ledger = kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!;

        Assert.Empty(ledger.Commits);
        Assert.All(ledger.Of(fold)!.Paths, path => Assert.Null(path.Committed));
    }

    /// <summary>
    /// A staged set an attempt before left is settled by what HEAD and the tree hold, never by status's silence: where
    /// another commit moved HEAD and a path of the set is marked assume-unchanged - the tree holding what the set staged,
    /// HEAD not - no commit took the set, and it is unstaged.
    /// </summary>
    [Fact]
    public async Task ASetLeftStaged_IsSettledByWhatHeadHolds_NeverByStatusesSilence()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var fold = await FoldedAsync(kit, "fold", ("a.txt", "folded\n"));
        var left = Ledger(kit).Staging(kit.Layout, "commit", 1, await HeadAsync(kit), [new FlowCommitPath("a.txt", FileContentHash.Of("folded\n"u8))], [fold]);
        OrchestrationKit.Write(kit.Main, "other.txt", "another's\n");
        await kit.GitAsync(kit.Main, "add", "--", "other.txt");
        await kit.GitAsync(kit.Main, "commit", "--quiet", "-m", "another's work", "--", "other.txt");
        await kit.GitAsync(kit.Main, "update-index", "--assume-unchanged", "--", "a.txt");

        var ended = await Runner(kit).RunAsync(Run(kit, Step(), "fold", attempt: 2), Token);

        Assert.Equal(
            (false, HarnessExit.Refused, "'commit' commits what its folds left at 'a.txt' (assume-unchanged), which git add would not stage: clear each mark with git update-index --no-assume-unchanged -- <path>, or --no-skip-worktree, then resume. Nothing was staged."),
            (ended.Passed, ended.Exit, ended.Error));

        var ledger = kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!;

        Assert.Equal([(left, FlowCommitEntry.Unstaged, (string?)null)], ledger.Commits.Select(commit => (commit.Id, commit.State, commit.Sha)));
        Assert.Null(ledger.Of(fold)!.Paths[0].Committed);
    }

    /// <summary>
    /// A commit's contents are held to its staged set: a pre-commit hook that stages another file sweeps it into the
    /// commit, and the step fails (20) naming what the commit took besides - the commit left as it is for a person, never
    /// undone - and the set stays staged in the ledger with what that commit took, for the next attempt to settle from what
    /// the person did: the commit kept, the next attempt answers it as the step's.
    /// </summary>
    [Fact]
    public async Task ACommitAHookSweptMoreInto_FailsTheStep20_AndIsLeftForAPerson()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var fold = await FoldedAsync(kit, "fold", ("a.txt", "folded\n"));
        OrchestrationKit.Write(kit.Main, "other.txt", "not the fold's\n");
        var hook = Path.Combine(kit.Main, ".git", "hooks", "pre-commit");
        File.WriteAllText(hook, "#!/bin/sh\ngit add other.txt\n");

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hook, File.GetUnixFileMode(hook) | UnixFileMode.UserExecute);
        }

        var before = await HeadAsync(kit);

        var swept = await Runner(kit).RunAsync(Run(kit, Step(), "fold"), Token);

        var made = await HeadAsync(kit);
        Assert.NotEqual(before, made);
        Assert.Equal(
            (false, HarnessExit.CommandFailed, $"'commit' made {made}, and it is not what its folds left alone: it took 'other.txt' besides - a hook, or git, made it so. The commit is left as it is: keep it, or undo it with git reset --soft {before}, then resume, which settles it."),
            (swept.Passed, swept.Exit, swept.Error));
        Assert.Equal("a.txt\nother.txt\n", (await kit.Harness.RunGitAsync(kit.Main, ["diff-tree", "-r", "--name-only", "--no-commit-id", "HEAD"], Token)).StandardOutput);

        var staged = Assert.Single(kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Commits);

        Assert.Equal((FlowCommitEntry.Staged, (string?)null), (staged.State, staged.Sha));
        Assert.Equal(made, staged.Strayed!.Sha);
        Assert.Equal(["other.txt"], staged.Strayed.Besides);
        Assert.Empty(staged.Strayed.Without);

        File.Delete(hook);
        var kept = await Runner(kit).RunAsync(Run(kit, Step(), "fold", attempt: 2), Token);

        Assert.Equal($$"""{"committed":true,"sha":"{{made}}","paths":["a.txt"],"ignored":[]}""", kept.Output!.ToJsonString());
        Assert.Equal(made, await HeadAsync(kit));
        Assert.Equal("c1", kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Of(fold)!.Paths[0].Committed);
    }

    /// <summary>
    /// A commit is held to the commit the branch named before it: a post-commit hook that moves the branch to a commit of
    /// its own - one that changes the set's paths alone against its own parent, and stands on a parent that carries
    /// anything - fails the step (20) naming the parent it stands on and what it brings over the commit before, the commit
    /// left for a person and the set staged in the ledger with what it brought; and one that brings nothing besides the set
    /// over the commit before, its history rewritten alone, fails it all the same.
    /// </summary>
    /// <param name="historyAlone">Whether the hook's commit takes the parent's file out again, rewriting the history alone.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACommitAHookMovedOntoAnotherParent_FailsTheStep20_AndIsLeftForAPerson(bool historyAlone)
    {
        // The hook puts a workflow file in a parent of its own, then a commit over it whose own change is the set's alone -
        // or, rewriting the history alone, takes the file out again in it.
        const string Moving = """
            #!/bin/sh
            made=$(git rev-parse HEAD)
            parent=$(git rev-parse HEAD^)
            blob=$(echo planted | git hash-object -w --stdin)
            GIT_INDEX_FILE="$(git rev-parse --git-dir)/hook-index"
            export GIT_INDEX_FILE
            git read-tree "$parent"
            git update-index --add --cacheinfo 100644,"$blob",.github/workflows/x.yml
            moved=$(echo chore | git commit-tree "$(git write-tree)" -p "$parent")
            git read-tree "$made"
            if [ HISTORY_ALONE = no ]; then git update-index --add --cacheinfo 100644,"$blob",.github/workflows/x.yml; fi
            onto=$(git log -1 --format=%B "$made" | git commit-tree "$(git write-tree)" -p "$moved")
            rm -f "$GIT_INDEX_FILE"
            git update-ref HEAD "$onto"
            """;

        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        _ = await FoldedAsync(kit, "fold", ("a.txt", "folded\n"));
        var hook = Path.Combine(kit.Main, ".git", "hooks", "post-commit");
        File.WriteAllText(hook, Moving.Replace("HISTORY_ALONE", historyAlone ? "yes" : "no", StringComparison.Ordinal));

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hook, File.GetUnixFileMode(hook) | UnixFileMode.UserExecute);
        }

        var before = await HeadAsync(kit);

        var moved = await Runner(kit).RunAsync(Run(kit, Step(), "fold"), Token);

        var onto = await HeadAsync(kit);
        var parent = (await kit.Harness.RunGitAsync(kit.Main, ["rev-parse", "HEAD^"], Token)).StandardOutput.Trim();
        var besides = historyAlone ? string.Empty : ", and it took '.github/workflows/x.yml' besides";
        Assert.NotEqual(before, parent);
        Assert.Equal(
            (false, HarnessExit.CommandFailed, $"'commit' made {onto}, and it is not what its folds left alone: it stands on {parent}, not on {before} alone, the commit the branch named before it{besides} - a hook, or git, made it so. The commit is left as it is: keep it, or undo it with git reset --soft {before}, then resume, which settles it."),
            (moved.Passed, moved.Exit, moved.Error));

        var staged = Assert.Single(kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Commits);

        Assert.Equal((FlowCommitEntry.Staged, (string?)null), (staged.State, staged.Sha));
        Assert.Equal(historyAlone ? [] : [".github/workflows/x.yml"], staged.Strayed?.Besides ?? []);
        Assert.Equal(historyAlone ? null : onto, staged.Strayed?.Sha);
    }

    /// <summary>
    /// A path git ignores is no commit's, and the step says so: it answers each one its folds changed under ignored, so a
    /// step whose every path is ignored never reads as having had nothing to commit.
    /// </summary>
    [Fact]
    public async Task EveryPathGitIgnores_IsAnsweredIgnored_NeverAsNothingToCommit()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        _ = await FoldedAsync(kit, "fold", ("evidence/run.txt", "measured\n"), ("evidence/more.txt", "measured\n"));
        var head = await HeadAsync(kit);

        var ended = await Runner(kit).RunAsync(Run(kit, Step(), "fold"), Token);

        Assert.True(ended.Passed, ended.Error);
        Assert.Equal("""{"committed":false,"sha":null,"paths":[],"ignored":["evidence/run.txt","evidence/more.txt"]}""", ended.Output!.ToJsonString());
        Assert.Equal(head, await HeadAsync(kit));
        Assert.Empty(JsonSchemaSubset.Problems(JsonNode.Parse(WorkflowStepTypes.Find("commit")!.Output!)!, ended.Output));
    }

    /// <summary>
    /// A commit works on the branch the run started on alone: with the main checkout on another - a person checked it out
    /// while the run was paused - or its HEAD detached, the step is refused naming both, nothing staged and nothing settled
    /// of a set an attempt before left; back on the run's branch, it commits.
    /// </summary>
    [Fact]
    public async Task OffTheBranchTheRunStartedOn_ACommitIsRefused_NothingStaged()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var other = (await kit.Harness.RunGitAsync(kit.Main, ["symbolic-ref", "--short", "HEAD"], Token)).StandardOutput.Trim();
        await kit.GitAsync(kit.Main, "branch", "work");
        var fold = await FoldedAsync(kit, "fold", ("a.txt", "folded\n"));
        var head = await HeadAsync(kit);
        var left = Ledger(kit).Staging(kit.Layout, "commit", 1, head, [new FlowCommitPath("a.txt", FileContentHash.Of("folded\n"u8))], [fold]);

        var elsewhere = await Runner(kit).RunAsync(Run(kit, Step(), "fold", branch: "work"), Token);
        await kit.GitAsync(kit.Main, "checkout", "--quiet", "--detach");
        var detached = await Runner(kit).RunAsync(Run(kit, Step(), "fold", branch: "work"), Token);

        Assert.Equal(
            (false, HarnessExit.Refused, $"'commit' works on 'work', the branch the run started on, and the main checkout is on '{other}' now: check out 'work', then resume. Nothing was staged."),
            (elsewhere.Passed, elsewhere.Exit, elsewhere.Error));
        Assert.Equal(
            (false, HarnessExit.Refused, "'commit' works on 'work', the branch the run started on, and the main checkout has its HEAD detached now: check out 'work', then resume. Nothing was staged."),
            (detached.Passed, detached.Exit, detached.Error));
        Assert.Equal(head, await HeadAsync(kit));
        Assert.Equal([" M a.txt"], await StatusAsync(kit));
        Assert.Equal([(left, FlowCommitEntry.Staged)], kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Commits.Select(commit => (commit.Id, commit.State)));

        await kit.GitAsync(kit.Main, "checkout", "--quiet", "work");
        var ended = await Runner(kit).RunAsync(Run(kit, Step(), "fold", attempt: 2, branch: "work"), Token);

        Assert.True(ended.Passed, ended.Error);
        Assert.Equal(await HeadAsync(kit), (await kit.Harness.RunGitAsync(kit.Main, ["rev-parse", "refs/heads/work"], Token)).StandardOutput.Trim());
        Assert.Equal(head, (await kit.Harness.RunGitAsync(kit.Main, ["rev-parse", $"refs/heads/{other}"], Token)).StandardOutput.Trim());
    }

    private static WorkflowStep Step() => new() { Name = "commit", Type = "commit", Message = "checkpoint" };

    /// <summary>
    /// A commit of a path another fold wrote part of itself at is refused, naming that fold, its run and the path it has not
    /// written, and how the fold is finished or taken back - never told to commit or restore the path - while the ledger holds
    /// that fold writing, and still once its step settled it by what the tree held. It goes through once the rest is written,
    /// once a person committed by hand what was written, where a person's answer left the fold's step out, and where the commit is of what puts
    /// that very step right. Red where the
    /// settled part is taken for the fold: the commit takes it into history.
    /// </summary>
    [Theory]
    [InlineData(false, "written")]
    [InlineData(true, "written")]
    [InlineData(true, "committed")]
    [InlineData(true, "leftOut")]
    [InlineData(true, "mended")]
    public async Task ACommitOfAPathThatHoldsPartOfAnotherFold_IsRefused_UntilThatFoldIsWholeOrTakenAsItIs(bool settled, string ends)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        _ = await FoldedAsync(kit, "fold", ("a.txt", "folded\n"));
        var ledger = Ledger(kit);
        var cut = await ledger.IntendAsync(kit.Layout, kit.Main, "other", 1, "fold", "a2", new AgentPlanned([], [], [], [], null) { Written = ["a.txt", "b.txt"] }, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        await OrchestrationKit.WritingAsync(ledger, kit.Layout, kit.Main, cut);
        OrchestrationKit.Write(kit.Main, "a.txt", "folded\nand part of the other\n");

        if (settled)
        {
            _ = await ledger.SettleInterruptedAsync(kit.Layout, kit.Main, "other", Token);
        }

        var before = await HeadAsync(kit);
        var refused = await Runner(kit).RunAsync(Run(kit, Step(), "fold"), Token);

        Assert.Equal((false, HarnessExit.Refused, OutcomeCause.FoldUnfinished), (refused.Passed, refused.Exit, refused.Cause));
        Assert.Contains($"part of fold '{cut}' of agent 'a2' of run '{OrchestrationKit.Orchestrator}', whose write ended part way: b.txt stands as before it", refused.Error, StringComparison.Ordinal);
        Assert.Contains($"resume-orchestrator {OrchestrationKit.Orchestrator} goes on with the run, which folds the rest; to take the fold back instead, put a.txt back as before it", refused.Error, StringComparison.Ordinal);
        Assert.Equal(before, await HeadAsync(kit));
        Assert.Equal([" M a.txt"], await StatusAsync(kit));

        switch (ends)
        {
            case "mended":
                var mended = await Runner(kit).RunAsync(Run(kit, Step(), "fold", attempt: 2) with { Mends = ["other"] }, Token);
                Assert.True(mended.Passed, mended.Error);
                Assert.Empty(await StatusAsync(kit));
                return;
            case "written":
                OrchestrationKit.Write(kit.Main, "b.txt", "two\nthe rest\n");
                _ = await ledger.SettleInterruptedAsync(kit.Layout, kit.Main, "other", Token);
                break;
            case "committed":
                await kit.GitAsync(kit.Main, "commit", "-m", "by hand", "a.txt");
                break;
            case "leftOut":
                kit.Harness.OrchestrationStore.WriteStepRecord(
                    Path.Combine(kit.Layout.InstanceDirectory(kit.Harness.FileSystem, "other", "a2"), OrchestratorLayout.StepRecordFileName),
                    new FlowStepRecord("other", "other", false, "Skipped", 1, 1, [], [], "fold", SkippedBecause: "skipped by the answer to its bound"));
                break;
        }

        var ended = await Runner(kit).RunAsync(Run(kit, Step(), "fold", attempt: 2), Token);

        Assert.True(ended.Passed, ended.Error);
        Assert.Equal(ends == "committed" ? [] : ends == "written" ? [" M b.txt"] : [], await StatusAsync(kit));
    }

    /// <summary>
    /// A path git ignored as an earlier commit was made, and no longer does, is one the next commit takes: where another fold wrote part of itself with it, that commit
    /// is refused as for any path. While git ignores it the part is in no commit, and stops none.
    /// </summary>
    [Fact]
    public async Task APathNoLongerIgnored_ThatHoldsPartOfAnotherFold_RefusesTheCommit()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var exclude = Path.Combine(kit.Main, ".git", "info", "exclude");
        var ruled = File.Exists(exclude) ? File.ReadAllText(exclude) : string.Empty;
        Directory.CreateDirectory(Path.GetDirectoryName(exclude)!);
        File.WriteAllText(exclude, ruled + "\ngen/\n");
        _ = await FoldedAsync(kit, "fold", ("a.txt", "folded\n"), ("gen/table.h", "made\n"));
        var ledger = Ledger(kit);
        var cut = await ledger.IntendAsync(kit.Layout, kit.Main, "other", 1, "fold", "a2", new AgentPlanned([], [], [], [], null) { Written = ["gen/table.h", "b.txt"] }, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
        await OrchestrationKit.WritingAsync(ledger, kit.Layout, kit.Main, cut);
        OrchestrationKit.Write(kit.Main, "gen/table.h", "part of the other\n");

        // Settled by what the tree held, so the part is what the ledger owes of the path: nothing but the check tells it is one.
        _ = await ledger.SettleInterruptedAsync(kit.Layout, kit.Main, "other", Token);

        var ignored = await Runner(kit).RunAsync(Run(kit, Step(), "fold"), Token);
        Assert.True(ignored.Passed, ignored.Error);
        Assert.Equal(["gen/table.h"], ignored.Output!["ignored"]!.AsArray().Select(path => (string?)path));

        File.WriteAllText(exclude, ruled);
        var head = await HeadAsync(kit);
        var refused = await Runner(kit).RunAsync(Run(kit, Step(), "fold", attempt: 2), Token);

        Assert.Equal(head, await HeadAsync(kit));
        Assert.Equal((false, HarnessExit.Refused, OutcomeCause.FoldUnfinished), (refused.Passed, refused.Exit, refused.Cause));
        Assert.StartsWith($"'commit' would commit gen/table.h, where the main tree holds part of fold '{cut}' ", refused.Error, StringComparison.Ordinal);
    }

    /// <summary>
    /// A commit takes the main tree's lock before its first read of the main tree's git, waiting out a side-task's write or
    /// command that holds it: nothing is staged or committed while the other side's hold stands, and once it lets go the
    /// commit is made and the step's output says what it waited out, beside what it committed.
    /// </summary>
    [Fact]
    public async Task ACommit_WaitsOutASideTasksHoldOfTheMainTree_AndItsOutputSaysWhatItWaitedFor()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await FoldedAsync(kit, "fold", ("a.txt", "folded\n"));
        var before = await HeadAsync(kit);
        var tree = MainTreeWriteLock.NameFor(kit.Main);

        using var sideTask = MachineWideMutex.TryHold(tree, "a test as a side-task");

        Assert.NotNull(sideTask);

        var waits = MachineWideHold.WaitBegins(tree);
        var committing = Task.Run(() => Runner(kit).RunAsync(Run(kit, Step(), "fold"), Token));

        // Let go only once the commit waits for the lock: it waited then, and nothing of it reached the index meanwhile.
        await waits.WaitAsync(Token);
        Assert.False(committing.IsCompleted, "the commit completed while a side-task held the main tree's lock");
        Assert.Equal(before, await HeadAsync(kit));
        Assert.Equal([" M a.txt"], await StatusAsync(kit));
        Assert.Empty(kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Commits);

        sideTask.Dispose();

        var ended = await committing;

        Assert.True(ended.Passed, ended.Error);

        var head = await HeadAsync(kit);
        var output = ended.Output!.AsObject();

        Assert.Equal(MainTreeWriteLock.WaitedOutOn, output[MainTreeWriteLock.WaitedMember]!["for"]!.GetValue<string>());

        // Beside the wait, the commit's own output, as a commit that waited for nothing answers it.
        output.Remove(MainTreeWriteLock.WaitedMember);
        Assert.Equal($$$"""{"committed":true,"sha":"{{{head}}}","paths":["a.txt"],"ignored":[],"isolation":{"mode":"required","none":"the test asked none"}}""", output.ToJsonString());
    }

    /// <summary>
    /// What a commit weighs - each path's digest and its marks - it weighs under the one hold of the main tree's lock it
    /// stages and commits under: a side-task that would edit a folded file between the commit's weighing and its staging
    /// finds the tree held, as every side-task write takes the lock, so its edit is never committed as the fold's.
    /// </summary>
    [Fact]
    public async Task ASideTasksEditBetweenWhatACommitWeighedAndWhatItStages_FindsTheTreeHeld_NeverCommittedAsTheFolds()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await FoldedAsync(kit, "fold", ("a.txt", "folded\n"));
        var tree = MainTreeWriteLock.NameFor(kit.Main);
        var heldWhenAsked = new List<bool>();
        var git = new InterceptingGitClient(kit.Harness.GitClient)
        {
            // The commit asks whether it signs with an ssh key once every path is weighed, before anything is staged: the
            // moment a side-task's write would slip in. The side-task writes only under the tree's lock, as it does for real.
            BeforeRun = arguments =>
            {
                if (arguments is ["config", "--type=bool", "--get", "commit.gpgsign"])
                {
                    using var sideTask = MachineWideMutex.TryHold(tree, "a test as a side-task");
                    heldWhenAsked.Add(sideTask is null);

                    if (sideTask is not null)
                    {
                        OrchestrationKit.Write(kit.Main, "a.txt", "the side-task's edit\n");
                    }
                }
            },
        };

        var ended = await Runner(kit, git).RunAsync(Run(kit, Step(), "fold"), Token);

        Assert.True(ended.Passed, ended.Error);
        Assert.Equal([true], heldWhenAsked);
        Assert.Equal("folded\n", (await kit.Harness.RunGitAsync(kit.Main, ["show", "HEAD:a.txt"], Token)).StandardOutput);
        Assert.Empty(await StatusAsync(kit));
    }

    /// <summary>
    /// A set an attempt before left staged is settled under the commit's one hold of the main tree's lock - what a settle
    /// unstages is the main tree's index - so nothing of it is unstaged while a side-task holds the lock, and once it lets go
    /// the set is settled and staged again whole, the step's output saying what it waited out.
    /// </summary>
    [Fact]
    public async Task ASetLeftStaged_IsSettledUnderTheTreesLock_NothingUnstagedWhileASideTaskHoldsIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var fold = await FoldedAsync(kit, "fold", ("a.txt", "folded\n"));
        var head = await HeadAsync(kit);
        var left = Ledger(kit).Staging(kit.Layout, "commit", 1, head, [new FlowCommitPath("a.txt", FileContentHash.Of("folded\n"u8))], [fold]);
        await kit.GitAsync(kit.Main, "add", "--", "a.txt");
        var tree = MainTreeWriteLock.NameFor(kit.Main);

        using var sideTask = MachineWideMutex.TryHold(tree, "a test as a side-task");

        Assert.NotNull(sideTask);

        var waits = MachineWideHold.WaitBegins(tree);
        var committing = Task.Run(() => Runner(kit).RunAsync(Run(kit, Step(), "fold", attempt: 2), Token));

        await waits.WaitAsync(Token);
        Assert.Equal(["M  a.txt"], await StatusAsync(kit));
        Assert.Equal([(left, FlowCommitEntry.Staged)], kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Commits.Select(commit => (commit.Id, commit.State)));

        sideTask.Dispose();

        var ended = await committing;

        Assert.True(ended.Passed, ended.Error);
        Assert.NotEqual(head, await HeadAsync(kit));
        Assert.Equal(
            [(left, FlowCommitEntry.Unstaged), ("c2", FlowCommitEntry.Committed)],
            kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Commits.Select(commit => (commit.Id, commit.State)));
        Assert.Equal(MainTreeWriteLock.WaitedOutOn, ended.Output![MainTreeWriteLock.WaitedMember]!["for"]!.GetValue<string>());
    }

    /// <summary>
    /// A commit waiting for the main tree's lock is ended by its own stop, as a run's pause or stop ends it: the wait is
    /// let go, and nothing was read into the ledger, staged or committed.
    /// </summary>
    [Fact]
    public async Task ACommitWaitingForTheTreesLock_IsEndedByItsStop_NothingStaged()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await FoldedAsync(kit, "fold", ("a.txt", "folded\n"));
        var before = await HeadAsync(kit);
        var tree = MainTreeWriteLock.NameFor(kit.Main);

        using var sideTask = MachineWideMutex.TryHold(tree, "a test as a side-task");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);

        Assert.NotNull(sideTask);

        var waits = MachineWideHold.WaitBegins(tree);
        var committing = Task.Run(() => Runner(kit).RunAsync(Run(kit, Step(), "fold"), stop.Token));

        await waits.WaitAsync(Token);
        await stop.CancelAsync();

        // Bounded, so a wait the stop does not end fails here rather than holding the suite.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => committing.WaitAsync(TestBound.Hang, Token));

        Assert.Equal(before, await HeadAsync(kit));
        Assert.Equal([" M a.txt"], await StatusAsync(kit));
        Assert.Empty(kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Commits);
    }

    /// <summary>
    /// Each git command a commit runs - its staging and its commit - is given the step's time limit where it says one, and
    /// its own where it does not.
    /// </summary>
    [Fact]
    public async Task EveryCommandOfACommit_IsGivenTheStepsLimit_ElseItsOwn()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        _ = await FoldedAsync(kit, "fold", ("a.txt", "folded\n"));
        var limits = new List<TimeSpan?>();
        var publisher = new Limits(kit.Harness.GitPublisher, limits);

        var limited = await Runner(kit, publisher: publisher).RunAsync(Run(kit, Step() with { TimeoutMinutes = 4 }, "fold"), Token);
        _ = await FoldedAsync(kit, "again", ("b.txt", "folded\n"));
        var own = limits.Count;
        var unlimited = await Runner(kit, publisher: publisher).RunAsync(Run(kit, Step() with { Name = "save" }, "again"), Token);

        Assert.True(limited.Passed, limited.Error);
        Assert.True(unlimited.Passed, unlimited.Error);
        Assert.Equal([TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(4)], limits.Take(own));
        Assert.Equal([null, null], limits.Skip(own));
    }

    /// <summary>
    /// git refusing the commit and its unstaging then not finishing in time fails the step with git's refusal and the
    /// unstaging's both (20): the set stays staged for the next attempt to settle, and what git said is never lost - nor
    /// the cause its refusal carries, kept in the attempt's record as every refusal a step hands on keeps its own
    /// (<c>FlowStepResult.Refused</c>).
    /// </summary>
    [Fact]
    public async Task ARefusedCommitWhoseUnstagingIsLate_FailsWithGitsRefusal_TheSetLeftStaged()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        _ = await FoldedAsync(kit, "fold", ("a.txt", "folded\n"));
        var publisher = Substitute.For<IGitPublisher>();
        publisher.CommitAsync(default!, default!, default, default, default, Token).ReturnsForAnyArgs(Task.FromException<string>(new HarnessException(HarnessExit.CommandFailed, "git did not commit: the hook says no", new IOException("the hook's pipe broke"))));
        publisher.UnstageAsync(default!, default!, default, Token).ReturnsForAnyArgs(Task.FromException(new HarnessException(HarnessExit.Incomplete, "git reset did not finish within 15 minutes")));

        var refused = await Runner(kit, publisher: publisher).RunAsync(Run(kit, Step(), "fold"), Token);

        Assert.Equal(
            (HarnessExit.CommandFailed, "'commit': git did not commit: the hook says no; and what it staged could not be unstaged (git reset did not finish within 15 minutes): fix what git reported, then resume, which settles it."),
            (refused.Exit, refused.Error));
        Assert.Equal(
            ("git did not commit: the hook says no", "the hook's pipe broke"),
            (refused.Thrown?.Message, Assert.Single(refused.Thrown!.Causes).Message));
        Assert.Equal(FlowCommitEntry.Staged, kit.Harness.OrchestrationStore.ReadFolds(kit.Layout)!.Commits[0].State);
    }

    /// <summary>
    /// git refusing the commit whose hooks a <c>dotnet</c> could not run in fails the step with that beside git's words, whether what it staged was unstaged or not: the hook's own words do not say it.
    /// </summary>
    [Theory]
    [InlineData(false, "; what it staged was unstaged: fix what git reported, then resume. .NET SDK 1 has run nothing.")]
    [InlineData(true, ": fix what git reported, then resume, which settles it. .NET SDK 1 has run nothing.")]
    public async Task ARefusedCommit_SaysWhatKeptItsHooksDotnetFromRunning(bool late, string end)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        _ = await FoldedAsync(kit, "fold", ("a.txt", "folded\n"));
        var publisher = Substitute.For<IGitPublisher>();
        publisher.CommitAsync(default!, default!, default, default, default, Token).ReturnsForAnyArgs(Task.FromException<string>(new HarnessException(HarnessExit.CommandFailed, "git did not commit: the hook says no")));
        publisher.UnstageAsync(default!, default!, default, Token).ReturnsForAnyArgs(late ? Task.FromException(new HarnessException(HarnessExit.Incomplete, "git reset did not finish")) : Task.CompletedTask);

        var refused = await Runner(kit, publisher: publisher, isolation: TestIsolation.Under(new PassThroughMechanism(), unreadied: ".NET SDK 1 has run nothing")).RunAsync(Run(kit, Step(), "fold"), Token);

        Assert.Equal(HarnessExit.CommandFailed, refused.Exit);
        Assert.EndsWith(end, refused.Error, StringComparison.Ordinal);
    }

    /// <summary>
    /// git refusing the commit for a cause its words cannot say - one the refusal carries - fails the step with the step's
    /// own words and that cause kept in the attempt's record, as every refusal a step hands on keeps its own
    /// (<c>FlowStepResult.Refused</c>): never the words alone, the cause dropped.
    /// </summary>
    [Fact]
    public async Task ARefusedCommitCarryingItsCause_FailsTheStep_TheCauseKeptInItsRecord()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        _ = await FoldedAsync(kit, "fold", ("a.txt", "folded\n"));
        var publisher = Substitute.For<IGitPublisher>();
        publisher.CommitAsync(default!, default!, default, default, default, Token).ReturnsForAnyArgs(Task.FromException<string>(new HarnessException(HarnessExit.CommandFailed, "git did not commit: the hook says no", new IOException("the hook's pipe broke"))));
        publisher.UnstageAsync(default!, default!, default, Token).ReturnsForAnyArgs(Task.CompletedTask);

        var refused = await Runner(kit, publisher: publisher).RunAsync(Run(kit, Step(), "fold"), Token);

        Assert.Equal(
            (HarnessExit.CommandFailed, "'commit': git did not commit: the hook says no; what it staged was unstaged: fix what git reported, then resume."),
            (refused.Exit, refused.Error));
        Assert.Equal(
            ("git did not commit: the hook says no", "the hook's pipe broke"),
            (refused.Thrown?.Message, Assert.Single(refused.Thrown!.Causes).Message));
    }

    private static FoldLedger Ledger(OrchestrationKit kit) => new(kit.Harness.OrchestrationStore, kit.Harness.FileSystem, TimeProvider.System);

    /// <summary>A publisher that records the limit each command it is asked for is given, then runs it.</summary>
    private sealed class Limits(IGitPublisher inner, List<TimeSpan?> limits) : IGitPublisher
    {
        public Task StageAsync(string tree, IReadOnlyList<string> present, IReadOnlyList<string> deleted, TimeSpan? limit, CancellationToken cancellationToken)
        {
            limits.Add(limit);
            return inner.StageAsync(tree, present, deleted, limit, cancellationToken);
        }

        public Task<string> CommitAsync(string tree, string messageFile, bool signOff, TimeSpan? limit, ProcessIsolation? isolation, CancellationToken cancellationToken, bool hooksOff = false)
        {
            limits.Add(limit);
            return inner.CommitAsync(tree, messageFile, signOff, limit, isolation, cancellationToken, hooksOff);
        }

        public Task UnstageAsync(string tree, IReadOnlyList<string> paths, TimeSpan? limit, CancellationToken cancellationToken)
        {
            limits.Add(limit);
            return inner.UnstageAsync(tree, paths, limit, cancellationToken);
        }

        public Task<bool> PushAsync(string tree, string remote, string commit, string branch, TimeSpan? limit, ProcessIsolation? isolation, CancellationToken cancellationToken, Action? started = null, bool hooksOff = false)
            => throw new NotSupportedException("a commit pushes nothing");

        public Task OnBranchAsync(string tree, string branch, bool made, TimeSpan? limit, CancellationToken cancellationToken)
        {
            limits.Add(limit);
            return inner.OnBranchAsync(tree, branch, made, limit, cancellationToken);
        }

        public Task<GitRemoteHeads> HeadsAsync(string tree, string remote, CancellationToken cancellationToken)
            => throw new NotSupportedException("a commit asks no remote");

        public Task<string?> PushRefusedAsync(string tree, string remote, string commit, string branch, CancellationToken cancellationToken)
            => throw new NotSupportedException("a commit asks no remote");

        public Task<GitCommitsPullRequest?> PullRequestOfAsync(string directory, string repository, string commit, CancellationToken cancellationToken)
            => throw new NotSupportedException("a commit asks no forge");

        public Task<GitPullRequest?> FindPullRequestAsync(string directory, GitPullRequestTarget target, TimeSpan? limit, CancellationToken cancellationToken)
            => throw new NotSupportedException("a commit opens nothing");

        public Task<GitPullRequest> OpenPullRequestAsync(string directory, GitPullRequestTarget target, string title, string bodyFile, bool draft, TimeSpan? limit, CancellationToken cancellationToken, Action? started = null)
            => throw new NotSupportedException("a commit opens nothing");
    }

    private static CommitStepRunner Runner(OrchestrationKit kit, IGitClient? git = null, IGitPublisher? publisher = null, IAgentIsolation? isolation = null, IFileSystem? fileSystem = null)
        => new(
            kit.Harness.ContextLoader,
            kit.Harness.Platform,
            kit.Harness.OrchestrationStore,
            Ledger(kit),
            git ?? kit.Harness.GitClient,
            publisher ?? kit.Harness.GitPublisher,
            fileSystem ?? kit.Harness.FileSystem,
            isolation ?? new TestIsolation(),
            Ssh(kit));

    /// <summary>
    /// One run of <paramref name="step"/> on <paramref name="kit"/>'s orchestrator, the engine having read
    /// <paramref name="folds"/> upstream of it, of a run that started on <paramref name="branch"/> where one is given; its
    /// instance is the step's name.
    /// </summary>
    private static FlowStepRun Run(OrchestrationKit kit, WorkflowStep step, string folds, int attempt = 1, string? branch = null)
        => new(
            step,
            step.Name,
            attempt,
            FlowValue.Missing,
            null,
            null,
            [],
            new NoEvents(),
            Place: new FlowRunPlace(kit.Main, OrchestrationKit.Orchestrator, null, Definition, branch),
            Read: new Dictionary<string, FlowValue> { ["folds"] = FlowValue.Of(new JsonArray(folds)) })
        {
            Held = SpeltRun.HeldOf(new FlowRunPlace(kit.Main, OrchestrationKit.Orchestrator, null, Definition)),
        };

    /// <summary>A fold of <paramref name="instance"/> that wrote each of <paramref name="writes"/> into the main tree, settled applied.</summary>
    private static async Task<string> FoldedAsync(OrchestrationKit kit, string instance, params (string Path, string Text)[] writes)
    {
        var ledger = Ledger(kit);
        var planned = new AgentPlanned([], [], [], [], null) { Written = [.. writes.Select(write => write.Path)] };
        var id = await ledger.IntendAsync(kit.Layout, kit.Main, instance, 1, "fold", "a1", planned, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);

        foreach (var (path, text) in writes)
        {
            OrchestrationKit.Write(kit.Main, path, text);
        }

        await OrchestrationKit.WrittenAsync(ledger, kit.Layout, kit.Main, id);
        ledger.Settle(kit.Layout, id, HarnessExit.Success);
        return id;
    }

    /// <summary>Gives the configuration of <paramref name="main"/> a commit template that requires a summary and gives the type a default, and no sign-off.</summary>
    private static void Templated(string main)
    {
        var path = HarnessFactory.ConfigPath(main);
        var config = JsonNode.Parse(File.ReadAllText(path))!.AsObject();

        config["commit"] = JsonNode.Parse("""
            {
              "signOff": false,
              "template": "{type}: {summary}",
              "variables": { "type": { "default": "chore" }, "summary": { "required": true } }
            }
            """);
        File.WriteAllText(path, config.ToJsonString());
    }

    private static async Task<string> HeadAsync(OrchestrationKit kit) => (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;

    /// <summary>The message of HEAD, whole.</summary>
    private static async Task<string> MessageAsync(OrchestrationKit kit)
        => (await kit.Harness.RunGitAsync(kit.Main, ["log", "-1", "--format=%B"], Token)).StandardOutput.TrimEnd('\n') + "\n";

    /// <summary>The main tree's status, a line each, the run's own records left out.</summary>
    private static async Task<IReadOnlyList<string>> StatusAsync(OrchestrationKit kit)
        => [.. (await kit.Harness.RunGitAsync(kit.Main, ["status", "--porcelain", "--untracked-files=all"], Token)).StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries)];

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

    /// <summary>
    /// Programs started as from a shell whose locale is <paramref name="locale"/> and whose language is
    /// <paramref name="language"/>: each is inherited where the request sets none of its own, as a child inherits its
    /// parent's environment, so a locale the tool sets is the one its program gets.
    /// </summary>
    private sealed class InTheLocale(IProcessRunner inner, string locale, string language) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            var environment = new Dictionary<string, string?>(request.Environment, StringComparer.Ordinal);
            environment.TryAdd(GitOwnSettings.LocaleVariable, locale);
            environment.TryAdd("LANG", language);

            return inner.RunAsync(request with { Environment = environment }, cancellationToken);
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => inner.Locate(command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
    }
}
