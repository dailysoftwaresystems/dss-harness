using System.Runtime.Versioning;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;

namespace DssHarness.Tests;

/// <summary>
/// What delete-worktree finds before it deletes anything, against real git: every kind of work a
/// deletion would lose, and the worktrees it must still delete without --force.
/// </summary>
public sealed class WorktreeDeletionTests
{
    private static readonly WorktreeSettings Relaxed = new() { PathBudgetReserve = 5, PathBudgetMargin = 2 };

    [Fact]
    public async Task ALockedWorktree_IsRefusedWithItsReason_AndForcedRemovesItAndItsRecord()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "locked");
        await harness.RunGitAsync(temp.Path, ["worktree", "lock", "--reason", "on a USB disk", path], cancellationToken);

        var refused = await harness.WorktreeService.DeleteAsync(temp.Path, "locked", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, refused.Outcome.ExitCode);
        Assert.Contains("it is locked: on a USB disk", refused.Outcome.Message, StringComparison.Ordinal);
        Assert.Contains("git worktree unlock", refused.Outcome.Message, StringComparison.Ordinal);
        Assert.True(Directory.Exists(path));

        var forced = await harness.WorktreeService.DeleteAsync(temp.Path, "locked", force: true, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(forced.Succeeded, forced.Outcome.Message);
        Assert.False(Directory.Exists(path));
        await AssertNotRegisteredAsync(harness, temp, path);
    }

    /// <summary>
    /// A link put where the lock's reason is read - a worktree's own git directory is a place an isolated agent's
    /// commands write - is never read through: the deletion refuses saying it could not check, what the link leads to
    /// is neither printed nor changed, and nothing is deleted.
    /// </summary>
    [Fact]
    public async Task ALinkWhereTheLocksReasonIsRead_RefusesTheDeletion_NeverReadingWhatItLeadsTo()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "linked");
        await harness.RunGitAsync(temp.Path, ["worktree", "lock", "--reason", "on a USB disk", path], cancellationToken);
        var record = Path.Combine(temp.Path, ".git", "worktrees", "linked");
        var locked = Path.Combine(record, "locked");
        var secret = outside.WriteFile("slot.txt", "a credential slot's own text\n");

        TestLinks.OrSkip(() =>
        {
            File.Delete(locked);
            File.CreateSymbolicLink(locked, secret);
        });

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "linked", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.FileFailed, outcome.Outcome.ExitCode);
        Assert.Equal(
            $"Could not read whether the worktree is locked, from '{locked}': '{locked}' is reached through the link '{locked}', which the tool never follows in a place an isolated process writes."
            + " Nothing was deleted: what worktree 'linked' holds could not be checked. Fix the cause and try again; --force would delete it unchecked.",
            outcome.Outcome.Message);
        Assert.Equal("a credential slot's own text\n", File.ReadAllText(secret));
        Assert.True(Directory.Exists(path));
    }

    /// <summary>
    /// A link put where the worktree's own gitdir record is read is never read through either: the deletion refuses
    /// saying it could not check, what the link leads to is neither printed nor changed, and nothing is deleted.
    /// </summary>
    [Fact]
    public async Task ALinkWhereTheWorktreesGitdirRecordIsRead_RefusesTheDeletion_NeverReadingWhatItLeadsTo()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "linked");
        var record = Path.Combine(temp.Path, ".git", "worktrees", "linked");
        var gitdir = Path.Combine(record, "gitdir");
        var secret = outside.WriteFile("record.txt", "a credential slot's own text\n");

        TestLinks.OrSkip(() =>
        {
            File.Delete(gitdir);
            File.CreateSymbolicLink(gitdir, secret);
        });

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "linked", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.FileFailed, outcome.Outcome.ExitCode);
        Assert.Equal(
            $"Could not read git's worktree record '{gitdir}': '{gitdir}' is reached through the link '{gitdir}', which the tool never follows in a place an isolated process writes."
            + " Nothing was deleted: what worktree 'linked' holds could not be checked. Fix the cause and try again; --force would delete it unchecked.",
            outcome.Outcome.Message);
        Assert.Equal("a credential slot's own text\n", File.ReadAllText(secret));
        Assert.True(Directory.Exists(path));
    }

    [Fact]
    public async Task ACommitOnlyADetachedHeadNames_IsRefused_WithHowToKeepIt()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "detached");
        File.WriteAllText(Path.Combine(path, "work.txt"), "committed here only");
        await harness.CommitAllAsync(path, "work", cancellationToken);
        var head = (await harness.GitClient.ResolveCommitAsync(path, "HEAD", cancellationToken))!;

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "detached", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, outcome.Outcome.ExitCode);
        Assert.Contains($"1 commit(s) up to {head}", outcome.Outcome.Message, StringComparison.Ordinal);
        Assert.Contains($"git branch <name> {head}", outcome.Outcome.Message, StringComparison.Ordinal);
        Assert.True(Directory.Exists(path));
    }

    [Fact]
    public async Task ACommitOnABranch_IsNotRefused_AndTheBranchKeepsIt()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, new WorktreeSettings { PathBudgetReserve = 5, PathBudgetMargin = 2, Detach = false });
        var path = await CreateAsync(harness, temp, "onbranch");
        File.WriteAllText(Path.Combine(path, "work.txt"), "committed on a branch");
        await harness.CommitAllAsync(path, "work", cancellationToken);
        var head = await harness.GitClient.ResolveCommitAsync(path, "HEAD", cancellationToken);

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "onbranch", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        Assert.Equal(head, await harness.GitClient.ResolveCommitAsync(temp.Path, "refs/heads/onbranch", cancellationToken));
    }

    [Fact]
    public async Task ACommitARemoteTrackingRefContains_IsNotRefused()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "pushed");
        File.WriteAllText(Path.Combine(path, "work.txt"), "pushed elsewhere");
        await harness.CommitAllAsync(path, "work", cancellationToken);
        var head = (await harness.GitClient.ResolveCommitAsync(path, "HEAD", cancellationToken))!;
        await harness.RunGitAsync(temp.Path, ["update-ref", "refs/remotes/origin/pushed", head], cancellationToken);

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "pushed", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
    }

    [Theory]
    [InlineData("--assume-unchanged")]
    [InlineData("--skip-worktree")]
    public async Task AnEditStatusCannotSee_IsRefused(string flag)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "hidden");
        await harness.RunGitAsync(path, ["update-index", flag, "README.md"], cancellationToken);
        File.WriteAllText(Path.Combine(path, "README.md"), "edited where status does not look");
        Assert.Empty(await harness.GitClient.GetStatusAsync(path, cancellationToken));

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "hidden", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, outcome.Outcome.ExitCode);
        Assert.Contains("1 uncommitted change(s) that would be lost: README.md", outcome.Outcome.Message, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(path, "README.md")));
    }

    /// <summary>
    /// A link put in the place of a marked file is an edit of it wherever it leads, to nothing or to a directory: compared,
    /// said, and the worktree kept, the link in it as it stood - never taken for a file a sparse checkout left out because
    /// no file is at the link's end. Red where a marked file is asked by what its name leads to.
    /// </summary>
    /// <param name="toNothing">Whether the link leads to nothing; otherwise to a directory.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALinkInAMarkedFilesPlace_IsAnEditWhereverItLeads_AndRefused(bool toNothing)
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "linked");
        var marked = Path.Combine(path, "README.md");
        await harness.RunGitAsync(path, ["update-index", "--skip-worktree", "README.md"], cancellationToken);
        File.Delete(marked);
        TestLinks.OrSkip(() => TestLinks.DirectoryLink(marked, Directory.CreateDirectory(outside.Combine("end")).FullName));

        if (toNothing)
        {
            Directory.Delete(outside.Combine("end"));
        }

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "linked", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, outcome.Outcome.ExitCode);
        Assert.Contains("1 uncommitted change(s) that would be lost: README.md", outcome.Outcome.Message, StringComparison.Ordinal);
        Assert.Equal(PathKind.Link, harness.FileSystem.KindOf(marked));
        Assert.Contains(
            Prose.Words("One is present where anything stands at its name: a link put in its place is an edit wherever it leads, to nothing or to a directory, and is said as any other."),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The temporary copy of the index an inspection compares marked files with, held by another program as it is deleted,
    /// is waited for until the stop of the work the inspection is made for, and no further: one try, the copy left behind,
    /// and the answer the inspection came to standing.
    /// </summary>
    [Fact]
    public async Task ATemporaryIndexCopyHeldAsItIsDeleted_IsWaitedForUntilTheWorksStop()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "hidden");
        await harness.RunGitAsync(path, ["update-index", "--assume-unchanged", "README.md"], cancellationToken);
        File.WriteAllText(Path.Combine(path, "README.md"), "edited where status does not look");

        var files = new CopyDeletionHeld(harness.FileSystem) { Refusals = 2 };
        var inspector = new WorktreeInspector(harness.GitClient, files, harness.Platform, harness.Output);
        var identity = await inspector.IdentifyAsync(temp.Path, WorktreeAddress.Plain("hidden"), path, cancellationToken);
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();
        Task<WorktreeFindings> finding;

        using (FileHolds.StoppedBy(stop.Token))
        {
            finding = inspector.FindAsync(temp.Path, path, identity, [], cancellationToken);
        }

        var found = await finding;

        Assert.Equal(["README.md"], found.Changes.Select(change => change.Path));
        Assert.Equal(1, files.Tries);
        Assert.True(File.Exists(files.Copy), files.Copy);
        File.Delete(files.Copy!);
    }

    /// <summary>The real file system, save that the temporary copy of an index it makes is held by another program the first <see cref="Refusals"/> times it is deleted.</summary>
    private sealed class CopyDeletionHeld(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        /// <summary>How many deletions of the copy are refused yet.</summary>
        public int Refusals { get; set; }

        /// <summary>How many times the copy's deletion was tried.</summary>
        public int Tries { get; private set; }

        /// <summary>The copy; null until one is made.</summary>
        public string? Copy { get; private set; }

        public override string CopyToTemporaryFile(Stream opened) => Copy = base.CopyToTemporaryFile(opened);

        public override void DeleteFile(string path)
        {
            if (Copy is { } copy && string.Equals(path, copy, StringComparison.Ordinal))
            {
                Tries++;

                if (Refusals-- > 0)
                {
                    throw HeldRefusals.Of($"The process cannot access the file '{path}' because it is being used by another process.");
                }
            }

            base.DeleteFile(path);
        }
    }

    [Fact]
    public async Task ASkipWorktreeFileAbsentFromDisk_IsNotAChange()
    {
        // A sparse checkout leaves files it does not want absent, and nothing absent can be lost.
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "sparse");
        await harness.RunGitAsync(path, ["update-index", "--skip-worktree", "README.md"], cancellationToken);
        File.Delete(Path.Combine(path, "README.md"));

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "sparse", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        Assert.False(Directory.Exists(path));
    }

    [Fact]
    public async Task AFreshSubmoduleWithNothingNew_IsDeletedWithoutForce()
    {
        // Refusing every submodule would leave --force, which skips every other check, as the
        // only way to delete such a worktree.
        using var temp = new TempDirectory();
        using var library = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, path) = await PrepareWithSubmoduleAsync(temp, library, "fresh");

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "fresh", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        Assert.False(Directory.Exists(path));
        await AssertNotRegisteredAsync(harness, temp, path);
    }

    [Fact]
    public async Task ASubmoduleCommitNoRemoteTrackingRefContains_IsRefused()
    {
        // The submodule's repository lives in this worktree's git directory, so the commit is
        // deleted with it, even once the superproject records it.
        using var temp = new TempDirectory();
        using var library = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, path) = await PrepareWithSubmoduleAsync(temp, library, "subcommit");
        var submodule = Path.Combine(path, "lib");
        File.WriteAllText(Path.Combine(submodule, "feature.txt"), "only in this worktree");
        await harness.RunGitAsync(submodule, ["add", "feature.txt"], cancellationToken);
        await harness.RunGitAsync(
            submodule,
            ["-c", "user.email=harness@test.invalid", "-c", "user.name=Harness Test", "commit", "--quiet", "-m", "feature"],
            cancellationToken);
        await harness.CommitAllAsync(path, "record the submodule's commit", cancellationToken);

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "subcommit", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, outcome.Outcome.ExitCode);
        Assert.Contains("submodule 'lib' holds 1 commit(s) no remote-tracking ref or tag contains", outcome.Outcome.Message, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(submodule, "feature.txt")));
    }

    [Fact]
    public async Task ADeinitialisedSubmoduleWithAnUnpushedCommit_IsRefused()
    {
        // Deinitialising empties the checkout, and status then reports nothing, but the repository,
        // commit and all, stays in the worktree's git directory and is deleted with it.
        using var temp = new TempDirectory();
        using var library = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, path) = await PrepareWithSubmoduleAsync(temp, library, "deinit");
        await CommitInSubmoduleAsync(harness, Path.Combine(path, "lib"));
        await harness.RunGitAsync(path, ["submodule", "--quiet", "deinit", "--force", "lib"], cancellationToken);

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "deinit", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, outcome.Outcome.ExitCode);
        Assert.Contains("submodule 'lib' holds 1 commit(s)", outcome.Outcome.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADeinitialisedSubmoduleWithNothingUnpushed_IsDeletedWithoutForce()
    {
        using var temp = new TempDirectory();
        using var library = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, path) = await PrepareWithSubmoduleAsync(temp, library, "deinitok");
        await harness.RunGitAsync(path, ["submodule", "--quiet", "deinit", "--force", "lib"], cancellationToken);

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "deinitok", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        Assert.False(Directory.Exists(path));
    }

    [Fact]
    public async Task ARecordWhoseDirectoryIsGone_IsRefused_WhenItsSubmoduleRepositoryHoldsAnUnpushedCommit()
    {
        // Clearing the record deletes its git directory, where the submodule's repository lives,
        // and git's own removal checks nothing once the worktree's directory is gone.
        using var temp = new TempDirectory();
        using var library = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, path) = await PrepareWithSubmoduleAsync(temp, library, "subgone");
        await CommitInSubmoduleAsync(harness, Path.Combine(path, "lib"));
        harness.FileSystem.DeleteDirectory(path);

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "subgone", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, outcome.Outcome.ExitCode);
        Assert.Contains("submodule 'lib' holds 1 commit(s)", outcome.Outcome.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ANestedSubmoduleWithAnUnpushedCommit_IsRefused()
    {
        using var temp = new TempDirectory();
        using var library = new TempDirectory();
        using var inner = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.InitializeGitRepositoryAsync(inner.Path, cancellationToken);
        await harness.InitializeGitRepositoryAsync(library.Path, cancellationToken);
        await AddSubmoduleAsync(harness, library.Path, inner, "inner");
        await harness.CommitAllAsync(library.Path, "add inner", cancellationToken);
        await AddSubmoduleAsync(harness, temp.Path, library, "lib");
        await harness.CommitAllAsync(temp.Path, "add lib", cancellationToken);
        var path = await CreateAsync(harness, temp, "nested");
        await harness.RunGitAsync(
            path,
            ["-c", "protocol.file.allow=always", "submodule", "--quiet", "update", "--init", "--recursive"],
            cancellationToken);
        await CommitInSubmoduleAsync(harness, Path.Combine(path, "lib", "inner"));

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "nested", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, outcome.Outcome.ExitCode);
        Assert.Contains("submodule 'lib/inner' holds 1 commit(s)", outcome.Outcome.Message, StringComparison.Ordinal);

        // What each submodule holds in turn is asked of the worktree's own git, never of the submodule's.
        var listed = new List<(string Directory, NestedRepository? Nested)>();
        var inspector = new WorktreeInspector(
            new InterceptingGitClient(harness.GitClient) { BeforeListIndex = (directory, nested) => listed.Add((directory, nested)) },
            harness.FileSystem,
            harness.Platform,
            harness.Output);
        var identity = await inspector.IdentifyAsync(temp.Path, WorktreeAddress.Plain("nested"), path, cancellationToken);

        await inspector.FindAsync(temp.Path, path, identity, [], cancellationToken);

        Assert.All(listed, one => PathAssert.Same(path, one.Directory));
        Assert.Equal(["lib", "inner"], listed.Select(one => one.Nested).OfType<NestedRepository>().Select(nested => Path.GetFileName(nested.WorkTree)));
        Assert.All(listed.Select(one => one.Nested).OfType<NestedRepository>(), nested => Assert.True(File.Exists(nested.Index), nested.Index));
    }

    [Fact]
    public async Task ASubmoduleHoldingAStash_IsRefused()
    {
        using var temp = new TempDirectory();
        using var library = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, path) = await PrepareWithSubmoduleAsync(temp, library, "substash");
        var submodule = Path.Combine(path, "lib");
        File.WriteAllText(Path.Combine(submodule, "README.md"), "stashed inside the submodule");
        await harness.RunGitAsync(
            submodule,
            ["-c", "user.email=harness@test.invalid", "-c", "user.name=Harness Test", "stash", "--quiet"],
            cancellationToken);

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "substash", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, outcome.Outcome.ExitCode);
        Assert.Contains("submodule 'lib' holds a stash", outcome.Outcome.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnUpstreamTagOnACommitNoRemoteBranchHolds_DoesNotRefuseASubmodule()
    {
        // A release tag whose branch was deleted names a commit only tags reach. Counting tags
        // among what is at risk would refuse every worktree holding the submodule.
        using var temp = new TempDirectory();
        using var library = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.InitializeGitRepositoryAsync(library.Path, cancellationToken);
        await harness.RunGitAsync(library.Path, ["switch", "--quiet", "-c", "release"], cancellationToken);
        await harness.CommitAllAsync(library.Path, "release", cancellationToken);
        await harness.RunGitAsync(library.Path, ["tag", "v1"], cancellationToken);
        await harness.RunGitAsync(library.Path, ["switch", "--quiet", "-"], cancellationToken);
        await harness.RunGitAsync(library.Path, ["branch", "--quiet", "-D", "release"], cancellationToken);
        await AddSubmoduleAsync(harness, temp.Path, library, "lib");
        await harness.CommitAllAsync(temp.Path, "add lib", cancellationToken);
        var path = await CreateAsync(harness, temp, "tagged");
        await harness.RunGitAsync(path, ["-c", "protocol.file.allow=always", "submodule", "--quiet", "update", "--init"], cancellationToken);

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "tagged", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
    }

    [Fact]
    public async Task AFreshWorktreeOfADetachedMainCheckout_IsDeletedWithoutForce()
    {
        // The main checkout's HEAD names the commit, so a worktree created there loses nothing,
        // though no branch, tag or remote-tracking ref contains it.
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.RunGitAsync(temp.Path, ["switch", "--quiet", "--detach"], cancellationToken);
        await harness.CommitAllAsync(temp.Path, "on a detached HEAD", cancellationToken);
        var path = await CreateAsync(harness, temp, "offmain");

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "offmain", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        Assert.False(Directory.Exists(path));
    }

    [Fact]
    public async Task ACommitTheNewestStashContains_IsNotRefused()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "stashed");
        File.WriteAllText(Path.Combine(path, "work.txt"), "committed on a detached HEAD");
        await harness.CommitAllAsync(path, "work", cancellationToken);
        File.WriteAllText(Path.Combine(path, "work.txt"), "then changed and stashed");
        await harness.RunGitAsync(path, ["stash", "--quiet"], cancellationToken);

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "stashed", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        Assert.NotNull(await harness.GitClient.ResolveCommitAsync(temp.Path, "refs/stash", cancellationToken));
    }

    [Theory]
    [InlineData("--assume-unchanged")]
    [InlineData("--skip-worktree")]
    public async Task AnUntouchedMarkedFileStoredWithCrlf_IsNotAChange_UnderAutocrlf(string flag)
    {
        // core.autocrlf=true is the Git for Windows installer's default. A file whose stored copy
        // already has CRLF endings hashes differently on its own, but status leaves such endings alone.
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareWithCrlfFileAsync(temp);
        var path = await CreateAsync(harness, temp, "crlf");
        await harness.RunGitAsync(path, ["update-index", flag, "crlf.txt"], cancellationToken);

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "crlf", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
    }

    [Theory]
    [InlineData("--assume-unchanged")]
    [InlineData("--skip-worktree")]
    public async Task AnEditedMarkedFileStoredWithCrlf_IsRefused_UnderAutocrlf(string flag)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareWithCrlfFileAsync(temp);
        var path = await CreateAsync(harness, temp, "crlf");
        await harness.RunGitAsync(path, ["update-index", flag, "crlf.txt"], cancellationToken);
        File.WriteAllText(Path.Combine(path, "crlf.txt"), "edited\r\nwhere status does not look\r\n");

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "crlf", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, outcome.Outcome.ExitCode);
        Assert.Contains("1 uncommitted change(s) that would be lost: crlf.txt", outcome.Outcome.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UncommittedWorkInASubmodule_IsRefused_ThroughTheStatus()
    {
        using var temp = new TempDirectory();
        using var library = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, path) = await PrepareWithSubmoduleAsync(temp, library, "subdirty");
        File.WriteAllText(Path.Combine(path, "lib", "README.md"), "changed inside the submodule");

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "subdirty", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, outcome.Outcome.ExitCode);
        Assert.Contains("1 uncommitted change(s) that would be lost: lib", outcome.Outcome.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AChangedSubmodule_IsRefused_EvenWhenConfigurationIgnoresIt()
    {
        // This setting hides the change from a plain status, and a worktree holding submodules is
        // removed past git's own check, so only the submodule's own status stands in the way.
        using var temp = new TempDirectory();
        using var library = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, path) = await PrepareWithSubmoduleAsync(temp, library, "subhidden");
        await harness.RunGitAsync(temp.Path, ["config", "submodule.lib.ignore", "all"], cancellationToken);
        File.WriteAllText(Path.Combine(path, "lib", "README.md"), "changed inside the submodule");

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "subhidden", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, outcome.Outcome.ExitCode);
        Assert.Contains("that would be lost: lib", outcome.Outcome.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A repository made in the worktree and put in its index as a submodule's entry - its .git a directory of the work
    /// tree, its configuration naming a clean filter - is never asked about its work tree, so nothing of that
    /// configuration runs, and the deletion is refused for it, named as never looked into.
    /// </summary>
    [Fact]
    public async Task ARepositoryPlantedAsASubmodule_IsNeverLookedInto_AndRefusesTheDeletion()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "planted");
        var marker = outside.Combine("ran.txt");
        await GitClientProtocolTests.PlantFilteredRepositoryAsync(harness, path, "sub", marker, cancellationToken);

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "planted", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.False(File.Exists(marker), "The planted repository's clean filter ran.");
        Assert.Equal(HarnessExit.Refused, outcome.Outcome.ExitCode);
        Assert.Contains(
            "1 uncommitted change(s) that would be lost: sub (a submodule whose repository is not among its superproject's modules, so its work tree is never looked into)",
            outcome.Outcome.Message,
            StringComparison.Ordinal);
        Assert.True(Directory.Exists(path));
    }

    /// <summary>
    /// No more is one planted in such a repository, though that one keeps it among its modules: whatever wrote the first
    /// wrote those.
    /// </summary>
    [Fact]
    public async Task ARepositoryAmongAPlantedOnesModules_IsNeverLookedIntoEither()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "planted");
        var marker = outside.Combine("ran.txt");
        var inner = Path.Combine(path, "sub", "inner");
        var modules = Path.Combine(path, "sub", ".git", "modules");

        await GitClientProtocolTests.PlantFilteredRepositoryAsync(harness, path, "sub", outside.Combine("sub.txt"), cancellationToken);
        await GitClientProtocolTests.PlantFilteredRepositoryAsync(harness, Path.Combine(path, "sub"), "inner", marker, cancellationToken);

        Directory.CreateDirectory(modules);
        Directory.Move(Path.Combine(inner, ".git"), Path.Combine(modules, "inner"));
        await File.WriteAllTextAsync(Path.Combine(inner, ".git"), "gitdir: ../.git/modules/inner\n", cancellationToken);
        Assert.NotEmpty((await harness.RunGitAsync(inner, ["status", "--porcelain"], cancellationToken)).StandardOutput);
        Assert.True(File.Exists(marker), "The planted repository's own status ran no filter.");
        File.Delete(marker);

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "planted", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.False(File.Exists(marker), "The clean filter of the one in it ran.");
        Assert.Equal(HarnessExit.Refused, outcome.Outcome.ExitCode);
        Assert.Contains(
            "sub/inner (a submodule whose repository is not among its superproject's modules, so its work tree is never looked into)",
            outcome.Outcome.Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// What such a repository holds in turn is never read through a link in its index's place: one that leads to what is no
    /// index, or to nothing, has the deletion refused for that repository as any other has, and fails nothing.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APlantedRepositorysIndexThatIsALink_IsNotRead(bool leads)
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "planted");
        var index = Path.Combine(path, "sub", ".git", "index");
        var target = outside.Combine("secret");

        await GitClientProtocolTests.PlantFilteredRepositoryAsync(harness, path, "sub", outside.Combine("ran.txt"), cancellationToken);
        File.Delete(index);

        if (leads)
        {
            File.WriteAllText(target, "no index");
        }

        TestLinks.OrSkip(() => File.CreateSymbolicLink(index, target));

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "planted", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, outcome.Outcome.ExitCode);
        Assert.Contains(
            "1 uncommitted change(s) that would be lost: sub (a submodule whose repository is not among its superproject's modules, so its work tree is never looked into)",
            outcome.Outcome.Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Nor is what such a repository holds read by git from a pipe in its index's place, which git would wait on for ever:
    /// git is handed a copy the tool read, which refuses what is no regular file before it waits, so the deletion is refused
    /// for that repository as for any other, and nothing waits. Windows holds no pipe among a directory's files
    /// (<see cref="APlantedRepositorysIndexThatIsALink_IsNotRead"/>).
    /// </summary>
    [Fact]
    public async Task APlantedRepositorysIndexThatIsAPipe_IsNeverWaitedOn()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows holds no pipe among a directory's files; see the test of an index that is a link.");

        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "planted");
        var index = Path.Combine(path, "sub", ".git", "index");

        await GitClientProtocolTests.PlantFilteredRepositoryAsync(harness, path, "sub", outside.Combine("ran.txt"), stop.Token);
        File.Delete(index);

        using (var made = System.Diagnostics.Process.Start("mkfifo", [index]))
        {
            await made.WaitForExitAsync(stop.Token);
            Assert.Equal(0, made.ExitCode);
        }

        // A git that waits is stopped, and the test fails, rather than holding it for ever.
        stop.CancelAfter(TimeSpan.FromSeconds(60));

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "planted", force: false, deleteEvidence: false, cancellationToken: stop.Token);

        Assert.Equal(HarnessExit.Refused, outcome.Outcome.ExitCode);
        Assert.Contains(
            "1 uncommitted change(s) that would be lost: sub (a submodule whose repository is not among its superproject's modules, so its work tree is never looked into)",
            outcome.Outcome.Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Nor is git run in such a repository, nor handed a file of its, wherever its .git names its repository: where that is,
    /// is read from its .git by the tool, and what it holds from a copy of its index the tool made; whether it is one, where
    /// it is, its status, its commits and its stash are never asked of git, which would open whatever whoever wrote it put
    /// there. The deletion is refused for it, named as never looked into.
    /// </summary>
    [Fact]
    public async Task APlantedRepository_IsNeverAskedOf_NorAreItsFilesHandedToGit()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "planted");
        var sub = Path.Combine(path, "sub");
        var named = Path.Combine(path, "g");

        await GitClientProtocolTests.PlantFilteredRepositoryAsync(harness, path, "sub", outside.Combine("ran.txt"), cancellationToken);
        Directory.Move(Path.Combine(sub, ".git"), named);
        await File.WriteAllTextAsync(Path.Combine(sub, ".git"), "gitdir: ../g\n", cancellationToken);
        Assert.NotEmpty((await harness.RunGitAsync(sub, ["status", "--porcelain"], cancellationToken)).StandardOutput);

        var asked = new List<string>();
        var listed = new List<NestedRepository>();
        var inspector = new WorktreeInspector(
            new InterceptingGitClient(harness.GitClient)
            {
                BeforeAskingOf = asked.Add,
                BeforeListIndex = (_, nested) =>
                {
                    if (nested is not null)
                    {
                        listed.Add(nested);
                    }
                },
            },
            harness.FileSystem,
            harness.Platform,
            harness.Output);
        var identity = await inspector.IdentifyAsync(temp.Path, WorktreeAddress.Plain("planted"), path, cancellationToken);
        var findings = await inspector.FindAsync(temp.Path, path, identity, [], cancellationToken);

        string[] planted = [sub, named, Core.FileSystem.LinkPaths.Resolve(sub), Core.FileSystem.LinkPaths.Resolve(named)];

        Assert.NotEmpty(asked);
        Assert.DoesNotContain(asked, directory => planted.Any(place => Within(place, directory)));
        PathAssert.Same(sub, Assert.Single(listed).WorkTree);
        Assert.False(planted.Any(place => Within(place, listed[0].Index)), listed[0].Index);
        Assert.Contains(findings.Changes, change => change.Path == "sub" && change.Shown.Contains("never looked into", StringComparison.Ordinal));

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "planted", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, outcome.Outcome.ExitCode);
        Assert.Contains(
            "sub (a submodule whose repository is not among its superproject's modules, so its work tree is never looked into)",
            outcome.Outcome.Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Nor by what a .git says alone: a submodule's .git names a place among its superproject's modules, and a link put
    /// there leads to a repository of the work tree's own, whose configuration names a clean filter - which is not among the
    /// modules. Nothing of it is asked of git, not even where it is, as its configuration would be read then; the deletion is
    /// refused for the submodule, named as never looked into. The link is made among the modules, where in a person's tree
    /// only the person writes, standing in for what the work can write in a tree of an agent's own.
    /// </summary>
    [Fact]
    public async Task ARepositoryLinkedFromAmongTheModules_IsNeverLookedInto()
    {
        using var temp = new TempDirectory();
        using var library = new TempDirectory();
        using var outside = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, path) = await PrepareWithSubmoduleAsync(temp, library, "linked");
        var submodule = Path.Combine(path, "lib");
        var marker = outside.Combine("ran.txt");
        var planted = outside.Combine("planted");

        Directory.CreateDirectory(planted);
        await harness.InitializeGitRepositoryAsync(planted, cancellationToken);
        await File.AppendAllTextAsync(Path.Combine(planted, ".git", "config"), $"[filter \"x\"]\n\tclean = \"sh -c 'echo ran >> \\\"{marker.Replace('\\', '/')}\\\"; cat'\"\n", cancellationToken);

        // Where git keeps the submodule's repository is made a link to the planted repository's git directory; its .git still names that place.
        var repository = (await harness.RunGitAsync(submodule, ["rev-parse", "--absolute-git-dir"], cancellationToken)).StandardOutput.Trim();

        Directory.Move(repository, outside.Combine("aside"));
        TestLinks.DirectoryLink(repository, Path.Combine(planted, ".git"));
        Assert.True(File.Exists(Path.Combine(repository, "config")), "The link does not lead to the planted repository.");

        var asked = new List<string>();
        var inspector = new WorktreeInspector(new InterceptingGitClient(harness.GitClient) { BeforeAskingOf = asked.Add }, harness.FileSystem, harness.Platform, harness.Output);
        var identity = await inspector.IdentifyAsync(temp.Path, WorktreeAddress.Plain("linked"), path, cancellationToken);
        var findings = await inspector.FindAsync(temp.Path, path, identity, [], cancellationToken);

        Assert.DoesNotContain(asked, directory => Within(submodule, directory) || Within(planted, directory));
        Assert.Contains(findings.Changes, change => change.Path == "lib" && change.Shown.Contains("never looked into", StringComparison.Ordinal));
        Assert.False(File.Exists(marker), "The planted repository's configuration ran.");

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "linked", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, outcome.Outcome.ExitCode);
        Assert.Contains(
            "lib (a submodule whose repository is not among its superproject's modules, so its work tree is never looked into)",
            outcome.Outcome.Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Where the repository a submodule's .git names leads cannot be told past a place the walk could not see past: raised
    /// as it is, naming the place, never read as a repository not among its superproject's modules.
    /// </summary>
    [Fact]
    public async Task ASubmodulesRepositoryUntoldPastAPlace_IsRaisedAsIt_NeverReadAsNotAmongTheModules()
    {
        using var temp = new TempDirectory();
        using var library = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, path) = await PrepareWithSubmoduleAsync(temp, library, "among");
        var repository = (await harness.RunGitAsync(Path.Combine(path, "lib"), ["rev-parse", "--absolute-git-dir"], cancellationToken)).StandardOutput.Trim();
        var identity = await new WorktreeInspector(harness.GitClient, harness.FileSystem, harness.Platform, harness.Output)
            .IdentifyAsync(temp.Path, WorktreeAddress.Plain("among"), path, cancellationToken);
        var untold = new UntoldPast(harness.FileSystem, repository);

        var raised = await Assert.ThrowsAsync<DssHarness.Core.FileSystem.UntoldPathException>(
            () => new WorktreeInspector(harness.GitClient, untold, harness.Platform, harness.Output).FindAsync(temp.Path, path, identity, [], cancellationToken));

        Assert.Same(Assert.Single(untold.Raised), raised);
        Assert.Equal(untold.Place, raised.Place);
    }

    /// <summary>Whether <paramref name="path"/> is <paramref name="place"/> or below it, whichever way each is spelt.</summary>
    private static bool Within(string place, string path)
        => PathAssert.AreSame(place, path)
            || Path.GetFullPath(path).StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(place)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Where git cannot say the top of a submodule's work tree - it answers a place no reader can tell, or fails - looking
    /// at the worktree is refused in git's own words, never said as a submodule whose repository is of another work tree.
    /// </summary>
    [Fact]
    public async Task ASubmoduleWhoseWorkTreeGitCannotSay_RefusesTheLookInItsOwnWords()
    {
        using var temp = new TempDirectory();
        using var library = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, path) = await PrepareWithSubmoduleAsync(temp, library, "told");
        var lib = Path.Combine(path, "lib");
        const string Said = "git answered 'lib' for the top of the work tree of 'lib', which is no whole path, read from wherever each program reading it starts, so no place of it can be told; run a git that answers it as a whole path.";
        var inspector = new WorktreeInspector(
            new InterceptingGitClient(harness.GitClient) { WorkTreeTopFailure = directory => PathAssert.AreSame(lib, directory) ? new HarnessException(HarnessExit.CommandFailed, Said) : null },
            harness.FileSystem,
            harness.Platform,
            harness.Output);
        var identity = await inspector.IdentifyAsync(temp.Path, WorktreeAddress.Plain("told"), path, cancellationToken);

        Assert.Equal(Said, (await Assert.ThrowsAsync<HarnessException>(() => inspector.FindAsync(temp.Path, path, identity, [], cancellationToken))).Message);
    }

    /// <summary>
    /// A copy of a submodule's directory put in the index as a submodule's entry has that submodule's repository, whose
    /// status is that of the submodule's own work tree and says nothing of the copy's. It is named as never looked into, so
    /// what is changed in it alone refuses the deletion, and the submodule itself, unchanged, is no part of why.
    /// </summary>
    [Fact]
    public async Task ACopyOfASubmodulesDirectory_IsNeverLookedInto_AndRefusesTheDeletion()
    {
        using var temp = new TempDirectory();
        using var library = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, path) = await PrepareWithSubmoduleAsync(temp, library, "copied");
        var copy = Directory.CreateDirectory(Path.Combine(path, "lib2")).FullName;

        foreach (var name in new[] { ".git", "README.md" })
        {
            File.Copy(Path.Combine(path, "lib", name), Path.Combine(copy, name));
        }

        var commit = (await harness.RunGitAsync(Path.Combine(path, "lib"), ["rev-parse", "HEAD"], cancellationToken)).StandardOutput.Trim();

        await harness.RunGitAsync(path, ["update-index", "--add", "--cacheinfo", $"160000,{commit},lib2"], cancellationToken);
        await harness.RunGitAsync(path, ["commit", "--quiet", "-m", "copy lib"], cancellationToken);
        File.WriteAllText(Path.Combine(copy, "README.md"), "changed in the copy alone");
        Assert.Empty((await harness.RunGitAsync(copy, ["status", "--porcelain"], cancellationToken)).StandardOutput);

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "copied", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, outcome.Outcome.ExitCode);
        Assert.Contains(
            "1 uncommitted change(s) that would be lost: lib2 (a submodule whose repository is of another work tree, so its work tree is never looked into)",
            outcome.Outcome.Message,
            StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(copy, "README.md")));
    }

    [Fact]
    public async Task EveryReason_IsReportedTogether_OnOneLine()
    {
        // Forcing past one reason must not unknowingly lose what another one guards.
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "several");
        File.WriteAllText(Path.Combine(path, "work.txt"), "committed here only");
        await harness.CommitAllAsync(path, "work", cancellationToken);
        File.WriteAllText(Path.Combine(path, "notes.txt"), "never committed");
        await harness.RunGitAsync(temp.Path, ["worktree", "lock", path], cancellationToken);

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "several", force: false, deleteEvidence: false, cancellationToken: cancellationToken);
        var message = outcome.Outcome.Message;

        Assert.Equal(HarnessExit.Refused, outcome.Outcome.ExitCode);
        Assert.DoesNotContain('\n', message);
        Assert.Contains("1 uncommitted change(s) that would be lost: notes.txt", message, StringComparison.Ordinal);
        Assert.Contains("1 commit(s) up to", message, StringComparison.Ordinal);
        Assert.Contains("it is locked", message, StringComparison.Ordinal);
        Assert.EndsWith("or pass --force to delete it anyway.", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARecordWhoseDirectoryIsGone_IsCleared_SoTheNameCanBeUsedAgain()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "gone");
        harness.FileSystem.DeleteDirectory(path);

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "gone", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        await AssertNotRegisteredAsync(harness, temp, path);

        var recreated = await harness.WorktreeService.CreateAsync(temp.Path, "gone", useRandomName: false, cancellationToken);
        Assert.True(recreated.Succeeded, recreated.Outcome.Message);
    }

    [Fact]
    public async Task AnotherRepositoryAtTheWorktreePath_IsRefusedAndKept_UntilForced()
    {
        // A clone there has a clean status of its own, and deleting it takes its whole history.
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = HarnessFactory.WorktreePath(temp.Path, "clone");
        await harness.RunGitAsync(temp.Path, ["clone", "--quiet", temp.Path, path], cancellationToken);

        var refused = await harness.WorktreeService.DeleteAsync(temp.Path, "clone", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, refused.Outcome.ExitCode);
        Assert.Contains("'clone' is not a worktree of this repository", refused.Outcome.Message, StringComparison.Ordinal);
        Assert.True(Directory.Exists(Path.Combine(path, ".git")));

        var forced = await harness.WorktreeService.DeleteAsync(temp.Path, "clone", force: true, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(forced.Succeeded, forced.Outcome.Message);
        Assert.False(Directory.Exists(path));
    }

    [Fact]
    public async Task AFileNameHoldingANewline_KeepsTheRefusalOnOneLine()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows does not allow a newline in a file name.");

        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "newline");
        File.WriteAllText(Path.Combine(path, "two\nlines.txt"), "never committed");

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "newline", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, outcome.Outcome.ExitCode);
        Assert.DoesNotContain('\n', outcome.Outcome.Message);
        Assert.Contains("\"two\\nlines.txt\"", outcome.Outcome.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A worktree holding submodules whose removal stops once its files are gone names, beside the checkout that puts back
    /// what its index holds, the submodule update that puts back its submodules' - a checkout never makes a submodule's
    /// directory or its .git file again.
    /// </summary>
    [Fact]
    public async Task ARemovalOfAWorktreeHoldingSubmodules_NamesTheUpdateThatPutsThemBack()
    {
        using var temp = new TempDirectory();
        using var library = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, path) = await PrepareWithSubmoduleAsync(temp, library, "withsub");
        var git = new InterceptingGitClient(harness.GitClient)
        {
            InsteadOfRun = arguments => arguments is ["worktree", "remove", ..]
                ? new GitCommandResult(255, string.Empty, "error: could not lock the worktree's record")
                : null,
        };

        var failed = await new WorktreeService(harness.ContextLoader, git, harness.FileSystem, harness.PathBudget, harness.Platform, harness.Output, harness.HostCopies, harness.LocalTransport, harness.RunLock, harness.ProcessContext).DeleteAsync(temp.Path, "withsub", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.CommandFailed, failed.Outcome.ExitCode);
        Assert.Equal(
            "git could not remove worktree 'withsub': error: could not lock the worktree's record. It stopped part way: its files are already "
            + $"gone, and its .git file and git's record of it are still there, so it is still a worktree: 'git -C {path} checkout -- .' puts back "
            + $"the files its index holds, and 'git -C {path} submodule update --init --recursive' those of its submodules. Every check passed "
            + $"before removal began, so run '{ToolPackage.Command} delete-worktree withsub --force' to finish deleting it.",
            failed.Outcome.Message);
    }

    private static async Task<HarnessFactory> PrepareAsync(TempDirectory temp, WorktreeSettings? settings = null)
    {
        var harness = new HarnessFactory();

        await harness.InitializeHarnessAsync(
            temp.Path,
            TestContext.Current.CancellationToken,
            new HarnessConfig { Worktrees = settings ?? Relaxed });

        return harness;
    }

    private static async Task<string> CreateAsync(HarnessFactory harness, TempDirectory temp, string name)
    {
        var outcome = await harness.WorktreeService.CreateAsync(
            temp.Path, name, useRandomName: false, TestContext.Current.CancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        return HarnessFactory.WorktreePath(temp.Path, name);
    }

    /// <summary>
    /// A repository whose commit records the submodule lib, and a worktree of it with lib
    /// initialised, which puts lib's repository in the worktree's own git directory.
    /// </summary>
    private static async Task<(HarnessFactory Harness, string Path)> PrepareWithSubmoduleAsync(
        TempDirectory temp,
        TempDirectory library,
        string name)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.InitializeGitRepositoryAsync(library.Path, cancellationToken);

        // git refuses a submodule from a local path unless file transport is allowed for the command.
        await harness.RunGitAsync(
            temp.Path,
            ["-c", "protocol.file.allow=always", "submodule", "--quiet", "add", library.Path.Replace('\\', '/'), "lib"],
            cancellationToken);
        await harness.CommitAllAsync(temp.Path, "add lib", cancellationToken);

        var path = await CreateAsync(harness, temp, name);
        await harness.RunGitAsync(
            path,
            ["-c", "protocol.file.allow=always", "submodule", "--quiet", "update", "--init"],
            cancellationToken);

        return (harness, path);
    }

    [Fact]
    public async Task AnUnbornWorktreeBesideIt_DoesNotStopADelete()
    {
        // git lists an unborn HEAD as the null object id. Handed to git as a commit, it failed
        // every check that asked about other worktrees' HEADs.
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var unborn = await CreateAsync(harness, temp, "orphan");
        await harness.RunGitAsync(unborn, ["checkout", "--quiet", "--orphan", "never-committed"], cancellationToken);
        var path = await CreateAsync(harness, temp, "beside");

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "beside", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        Assert.False(Directory.Exists(path));
    }

    [Fact]
    public async Task AnUnbornRecordWhoseDirectoryIsGone_IsCleared()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "unborn");
        await harness.RunGitAsync(path, ["checkout", "--quiet", "--orphan", "never-committed"], cancellationToken);
        harness.FileSystem.DeleteDirectory(path);

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "unborn", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        await AssertNotRegisteredAsync(harness, temp, path);
    }

    [Fact]
    public async Task ASubmoduleRepositoryGitCannotRead_FailsAndDeletesNothing()
    {
        // With its HEAD emptied, as a crash can leave it, git no longer reads the repository, while
        // its branch, with a commit found nowhere else, is still on disk.
        using var temp = new TempDirectory();
        using var library = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, path) = await PrepareWithSubmoduleAsync(temp, library, "corrupt");
        var submodule = Path.Combine(path, "lib");
        await harness.RunGitAsync(submodule, ["switch", "--quiet", "-c", "feature"], cancellationToken);
        await CommitInSubmoduleAsync(harness, submodule);
        var repository = (await harness.RunGitAsync(submodule, ["rev-parse", "--absolute-git-dir"], cancellationToken)).StandardOutput.Trim();
        await harness.RunGitAsync(path, ["submodule", "--quiet", "deinit", "--force", "lib"], cancellationToken);
        File.WriteAllText(Path.Combine(repository, "HEAD"), string.Empty);

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "corrupt", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.CommandFailed, outcome.Outcome.ExitCode);
        Assert.Contains("git does not read", outcome.Outcome.Message, StringComparison.Ordinal);
        Assert.Contains("Nothing was deleted", outcome.Outcome.Message, StringComparison.Ordinal);
        Assert.True(Directory.Exists(path));
        Assert.True(File.Exists(Path.Combine(repository, "refs", "heads", "feature")));
    }

    [Fact]
    public async Task AHiddenEditUnderASplitIndex_IsRefused_AndTheIndexFilesAreUntouched()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "split");
        await harness.RunGitAsync(path, ["update-index", "--split-index"], cancellationToken);
        await harness.RunGitAsync(path, ["update-index", "--assume-unchanged", "README.md"], cancellationToken);
        File.WriteAllText(Path.Combine(path, "README.md"), "edited where status does not look");
        var gitDirectory = (await harness.RunGitAsync(path, ["rev-parse", "--absolute-git-dir"], cancellationToken)).StandardOutput.Trim();
        var before = IndexFiles(gitDirectory);
        Assert.Contains(before.Keys, file => file.StartsWith("sharedindex.", StringComparison.Ordinal));

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "split", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, outcome.Outcome.ExitCode);
        Assert.Contains("that would be lost: README.md", outcome.Outcome.Message, StringComparison.Ordinal);
        Assert.Equal(before, IndexFiles(gitDirectory));
    }

    /// <summary>
    /// The index the tool copies to weigh the edits status cannot see is copied through its directory held
    /// (<see cref="GitDirectoryFiles"/>): one the work made a pipe once git had listed it is refused, said, and never opened -
    /// counted by the witness (<see cref="TestLinks.Witnessed(string)"/>), never a time.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task AnIndexThatIsAPipe_WhenTheToolCopiesIt_IsRefusedUnopened()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), "A pipe is made where the system makes one.");

        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "piped");
        await harness.RunGitAsync(path, ["update-index", "--assume-unchanged", "README.md"], cancellationToken);
        var gitDirectory = (await harness.RunGitAsync(path, ["rev-parse", "--absolute-git-dir"], cancellationToken)).StandardOutput.Trim();
        var index = Path.Combine(gitDirectory, "index");
        TestLinks.Witness? witness = null;
        var inspector = new WorktreeInspector(
            new InterceptingGitClient(harness.GitClient)
            {
                BeforeGetIndexFile = _ =>
                {
                    File.Delete(index);
                    witness = TestLinks.Witnessed(index);
                },
            },
            harness.FileSystem,
            harness.Platform,
            harness.Output);
        var identity = await inspector.IdentifyAsync(temp.Path, WorktreeAddress.Plain("piped"), path, cancellationToken);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => inspector.FindAsync(temp.Path, path, identity, [], cancellationToken));

        Assert.NotNull(witness);
        Assert.Equal(0, witness.Release());
        Assert.Equal($"Could not copy the index '{index}' to compare the files it marks: '{index}' is a pipe, which is no file to read.", refused.Message);
    }

    [Fact]
    public async Task AnEditedFileOutsideASparseIndexCone_IsRefused()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        temp.WriteFile(Path.Combine("outside", "file.txt"), "outside the cone");
        await harness.CommitAllAsync(temp.Path, "a directory outside the cone", cancellationToken);
        var path = await CreateAsync(harness, temp, "cone");
        await harness.RunGitAsync(path, ["sparse-checkout", "init", "--cone", "--sparse-index"], cancellationToken);
        Assert.False(File.Exists(Path.Combine(path, "outside", "file.txt")));
        Directory.CreateDirectory(Path.Combine(path, "outside"));
        File.WriteAllText(Path.Combine(path, "outside", "file.txt"), "edited outside the cone");

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "cone", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, outcome.Outcome.ExitCode);
        Assert.Contains("outside/file.txt", outcome.Outcome.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AWorktreeMovedByHand_IsRefused_AndItsCommitIsStillCounted()
    {
        // git still lists the record at the old path, with this worktree's HEAD. Told apart from the
        // other worktrees by path, that HEAD would pass for another's and hide the commit.
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var original = await CreateAsync(harness, temp, "before");
        File.WriteAllText(Path.Combine(original, "work.txt"), "committed here only");
        await harness.CommitAllAsync(original, "work", cancellationToken);
        var head = (await harness.GitClient.ResolveCommitAsync(original, "HEAD", cancellationToken))!;
        var moved = HarnessFactory.WorktreePath(temp.Path, "after");
        Directory.Move(original, moved);

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "after", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, outcome.Outcome.ExitCode);
        Assert.Contains($"1 commit(s) up to {head}", outcome.Outcome.Message, StringComparison.Ordinal);
        Assert.Contains("as after moving it by hand", outcome.Outcome.Message, StringComparison.Ordinal);
        Assert.Contains(" worktree repair ", outcome.Outcome.Message, StringComparison.Ordinal);
        Assert.True(Directory.Exists(moved));
    }

    [Fact]
    public async Task ALockedWorktree_IsStillRefused_WhenItsUncommittedChangesAreToBeDiscarded()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "locked");
        await harness.RunGitAsync(temp.Path, ["worktree", "lock", "--reason", "on a USB disk", path], cancellationToken);
        var change = Uncommitted(path);

        var outcome = await DiscardingAsync(harness, temp, "locked");

        AssertRefusedWithTheChangeKept(outcome, "it is locked: on a USB disk", change);
    }

    [Fact]
    public async Task ACommitOnlyADetachedHeadNames_IsStillRefused_WhenUncommittedChangesAreToBeDiscarded()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "detached");
        File.WriteAllText(Path.Combine(path, "work.txt"), "committed here only");
        await harness.CommitAllAsync(path, "work", cancellationToken);
        var head = (await harness.GitClient.ResolveCommitAsync(path, "HEAD", cancellationToken))!;
        var change = Uncommitted(path);

        var outcome = await DiscardingAsync(harness, temp, "detached");

        AssertRefusedWithTheChangeKept(outcome, $"1 commit(s) up to {head}", change);
    }

    [Fact]
    public async Task ACommitOnlyAnOlderStashEntryHolds_IsStillRefused_WhenUncommittedChangesAreToBeDiscarded()
    {
        // Only the newest stash keeps a commit. This worktree's stash holds its commit until a stash
        // made in the main checkout comes after it.
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "stashed");
        File.WriteAllText(Path.Combine(path, "work.txt"), "committed on a detached HEAD");
        await harness.CommitAllAsync(path, "work", cancellationToken);
        var head = (await harness.GitClient.ResolveCommitAsync(path, "HEAD", cancellationToken))!;
        File.WriteAllText(Path.Combine(path, "work.txt"), "then changed and stashed");
        await harness.RunGitAsync(path, ["stash", "--quiet"], cancellationToken);
        File.WriteAllText(Path.Combine(temp.Path, "README.md"), "changed and stashed in the main checkout");
        await harness.RunGitAsync(temp.Path, ["stash", "--quiet"], cancellationToken);
        var change = Uncommitted(path);

        var outcome = await DiscardingAsync(harness, temp, "stashed");

        AssertRefusedWithTheChangeKept(outcome, $"1 commit(s) up to {head}", change);
    }

    [Fact]
    public async Task ASubmoduleCommitNoRemoteTrackingRefContains_IsStillRefused_WhenUncommittedChangesAreToBeDiscarded()
    {
        // The superproject reports the submodule's new commit as a change, and discarding that change
        // must not take the commit, which lives in a repository deleted with the worktree.
        using var temp = new TempDirectory();
        using var library = new TempDirectory();
        var (harness, path) = await PrepareWithSubmoduleAsync(temp, library, "subcommit");
        await CommitInSubmoduleAsync(harness, Path.Combine(path, "lib"));
        var change = Uncommitted(path);

        var outcome = await DiscardingAsync(harness, temp, "subcommit");

        AssertRefusedWithTheChangeKept(outcome, "submodule 'lib' holds 1 commit(s) no remote-tracking ref or tag contains", change);
    }

    [Fact]
    public async Task ASubmoduleHoldingAStash_IsStillRefused_WhenUncommittedChangesAreToBeDiscarded()
    {
        using var temp = new TempDirectory();
        using var library = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var (harness, path) = await PrepareWithSubmoduleAsync(temp, library, "substash");
        var submodule = Path.Combine(path, "lib");
        File.WriteAllText(Path.Combine(submodule, "README.md"), "stashed inside the submodule");
        await harness.RunGitAsync(
            submodule,
            ["-c", "user.email=harness@test.invalid", "-c", "user.name=Harness Test", "stash", "--quiet"],
            cancellationToken);
        var change = Uncommitted(path);

        var outcome = await DiscardingAsync(harness, temp, "substash");

        AssertRefusedWithTheChangeKept(outcome, "submodule 'lib' holds a stash", change);
    }

    [Fact]
    public async Task AWorktreeMovedByHand_IsStillRefused_WhenItsUncommittedChangesAreToBeDiscarded()
    {
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);
        var original = await CreateAsync(harness, temp, "before");
        var moved = HarnessFactory.WorktreePath(temp.Path, "after");
        Directory.Move(original, moved);
        var change = Uncommitted(moved);

        var outcome = await DiscardingAsync(harness, temp, "after");

        AssertRefusedWithTheChangeKept(outcome, "as after moving it by hand", change);
    }

    [Fact]
    public async Task AnotherRepositoryAtTheWorktreePath_IsStillRefused_WhenUncommittedChangesAreToBeDiscarded()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = HarnessFactory.WorktreePath(temp.Path, "clone");
        await harness.RunGitAsync(temp.Path, ["clone", "--quiet", temp.Path, path], cancellationToken);
        var change = Uncommitted(path);

        var outcome = await DiscardingAsync(harness, temp, "clone");

        AssertRefusedWithTheChangeKept(outcome, "'clone' is not a worktree of this repository", change);
    }

    /// <summary>Leaves a file git does not know in <paramref name="path"/>, and returns it.</summary>
    private static string Uncommitted(string path)
    {
        var change = Path.Combine(path, "notes.txt");
        File.WriteAllText(change, "never committed");
        return change;
    }

    /// <summary>Deletes worktree <paramref name="name"/> without --force, discarding its uncommitted changes.</summary>
    private static Task<WorktreeOutcome> DiscardingAsync(HarnessFactory harness, TempDirectory temp, string name)
        => harness.WorktreeService.DeleteAsync(
            temp.Path, name, force: false, deleteEvidence: false, discardUncommitted: true, cancellationToken: TestContext.Current.CancellationToken);

    /// <summary>
    /// Asserts a deletion discarding uncommitted changes was refused for <paramref name="reason"/>, leaving
    /// <paramref name="change"/> on disk: the waiver reaches no other check, and a refusal never offers it again.
    /// </summary>
    private static void AssertRefusedWithTheChangeKept(WorktreeOutcome outcome, string reason, string change)
    {
        Assert.Equal(HarnessExit.Refused, outcome.Outcome.ExitCode);
        Assert.Contains(reason, outcome.Outcome.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("uncommitted change", outcome.Outcome.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("--discard-uncommitted", outcome.Outcome.Message, StringComparison.Ordinal);
        Assert.True(File.Exists(change), "The refused delete discarded the uncommitted change.");
    }

    /// <summary>The index and every shared index file in a worktree's git directory, by name, with their bytes.</summary>
    private static Dictionary<string, string> IndexFiles(string gitDirectory)
        => Directory.EnumerateFiles(gitDirectory)
            .Where(file => Path.GetFileName(file) is "index" || Path.GetFileName(file).StartsWith("sharedindex.", StringComparison.Ordinal))
            .ToDictionary(file => Path.GetFileName(file), file => Convert.ToBase64String(File.ReadAllBytes(file)), StringComparer.Ordinal);

    /// <summary>Adds <paramref name="library"/> to <paramref name="superproject"/> as the submodule <paramref name="name"/>.</summary>
    private static Task AddSubmoduleAsync(HarnessFactory harness, string superproject, TempDirectory library, string name)
        => harness.RunGitAsync(
            superproject,
            ["-c", "protocol.file.allow=always", "submodule", "--quiet", "add", library.Path.Replace('\\', '/'), name],
            TestContext.Current.CancellationToken);

    /// <summary>Commits a new file inside a checked-out submodule, where no remote-tracking ref has it.</summary>
    private static async Task CommitInSubmoduleAsync(HarnessFactory harness, string submodule)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        File.WriteAllText(Path.Combine(submodule, "feature.txt"), "only in this worktree");

        await harness.RunGitAsync(submodule, ["add", "feature.txt"], cancellationToken);
        await harness.RunGitAsync(
            submodule,
            ["-c", "user.email=harness@test.invalid", "-c", "user.name=Harness Test", "commit", "--quiet", "-m", "feature"],
            cancellationToken);
    }

    /// <summary>
    /// A repository whose commit stores crlf.txt with CRLF endings as they are, set to
    /// core.autocrlf=true afterwards, as the Git for Windows installer sets it.
    /// </summary>
    private static async Task<HarnessFactory> PrepareWithCrlfFileAsync(TempDirectory temp)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        temp.WriteFile("crlf.txt", "stored\r\nwith crlf\r\n");

        await harness.RunGitAsync(temp.Path, ["-c", "core.autocrlf=false", "add", "crlf.txt"], cancellationToken);
        await harness.RunGitAsync(temp.Path, ["-c", "core.autocrlf=false", "commit", "--quiet", "-m", "crlf"], cancellationToken);
        await harness.RunGitAsync(temp.Path, ["config", "core.autocrlf", "true"], cancellationToken);

        return harness;
    }

    private static async Task AssertNotRegisteredAsync(HarnessFactory harness, TempDirectory temp, string path)
    {
        var worktrees = (await harness.GitClient.ListWorktreesAsync(temp.Path, TestContext.Current.CancellationToken)).Placed;
        Assert.DoesNotContain(worktrees, worktree => PathAssert.AreSame(path, worktree.Path));
    }
}
