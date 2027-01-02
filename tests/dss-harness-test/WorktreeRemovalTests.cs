using System.ComponentModel;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;
using DssHarness.Core.Worktrees;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// How delete-worktree removes a worktree once it has decided to: through a linked worktrees
/// directory, and when a delete, an interruption or git's record-keeping goes wrong part way.
/// </summary>
public sealed class WorktreeRemovalTests
{
    private static readonly WorktreeSettings Relaxed = new() { PathBudgetReserve = 5, PathBudgetMargin = 2 };

    /// <summary>ERROR_SHARING_VIOLATION, which Windows answers an entry another program holds with.</summary>
    private const int SharingViolation = 32;

    /// <summary>What a double says Windows said of each entry it holds.</summary>
    private const string HeldReason = "The process cannot access the file because it is being used by another process.";

    /// <summary>What a double says stopped it looking through a worktree.</summary>
    private const string UnreadableReason = "Access to the path 'locked' is denied.";

    [Fact]
    public async Task AWorktreeReachedThroughALinkedWorktreesDirectory_IsDeletedWithoutForce()
    {
        // git reports the worktree's paths with the link resolved, so a check comparing them with
        // the path the harness spelled would refuse every clean worktree here.
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var worktrees = Path.GetDirectoryName(HarnessFactory.WorktreePath(temp.Path, "linked"))!;
        harness.FileSystem.DeleteDirectory(worktrees);
        TestLinks.DirectoryLink(worktrees, elsewhere.Path);

        var created = await harness.WorktreeService.CreateAsync(temp.Path, "linked", useRandomName: false, cancellationToken);
        Assert.True(created.Succeeded, created.Outcome.Message);

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "linked", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        Assert.False(Directory.Exists(Path.Combine(elsewhere.Path, "linked")));
        Assert.Single((await harness.GitClient.ListWorktreesAsync(temp.Path, cancellationToken)).Placed);
    }

    [Fact]
    public async Task AFallbackDeleteThatCannotFinish_FailsWithWhatToDoNext()
    {
        // A file another program holds open is no defect in the tool, and part of the worktree may
        // already be gone, which the message has to say.
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "held");

        // Without its .git file git cannot remove the worktree, which leaves the directory to the fallback.
        File.Delete(Path.Combine(path, ".git"));
        var service = Service(harness, harness.GitClient, new UndeletableFileSystem(harness.FileSystem));

        var outcome = await service.DeleteAsync(temp.Path, "held", force: true, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.FileFailed, outcome.Outcome.ExitCode);
        Assert.StartsWith("Could not finish deleting '", outcome.Outcome.Message, StringComparison.Ordinal);
        Assert.Contains("; part of it may already be gone: ", outcome.Outcome.Message, StringComparison.Ordinal);
        Assert.Contains("delete-worktree held --force", outcome.Outcome.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnInterruptionAfterTheChecks_DeletesNothing()
    {
        // Every check completes, and the interruption arrives just after them: removal must not start.
        using var temp = new TempDirectory();
        using var interruption = new CancellationTokenSource();
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "stopped");
        var git = new InterceptingGitClient(harness.GitClient) { IgnoreCancellation = true, BeforeEveryCall = interruption.Cancel };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Service(harness, git).DeleteAsync(temp.Path, "stopped", force: false, deleteEvidence: false, cancellationToken: interruption.Token));

        Assert.True(Directory.Exists(path));
        Assert.DoesNotContain(git.Runs, run => run.Arguments is ["worktree", "remove", ..]);
        Assert.Equal(2, (await harness.GitClient.ListWorktreesAsync(temp.Path, TestContext.Current.CancellationToken)).Placed.Count);
    }

    [Fact]
    public async Task AnInterruptionDuringRemoval_DoesNotStopIt()
    {
        // git stopped halfway would leave the files and git's record partly gone.
        using var temp = new TempDirectory();
        using var interruption = new CancellationTokenSource();
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "finished");
        var git = new InterceptingGitClient(harness.GitClient)
        {
            BeforeRun = arguments =>
            {
                if (arguments is ["worktree", "remove", ..])
                {
                    interruption.Cancel();
                }
            },
        };

        var outcome = await Service(harness, git).DeleteAsync(temp.Path, "finished", force: false, deleteEvidence: false, cancellationToken: interruption.Token);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        Assert.False(Directory.Exists(path));
        Assert.Single(git.Runs, run => run.Arguments is ["worktree", "remove", ..]);
    }

    [Fact]
    public async Task UncommittedChangesBeingDiscarded_AreRemovedPastGitsOwnCheck_ForcedOnce()
    {
        // git's check would refuse the very changes being discarded. Forced once, git still keeps a lock.
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "discarded");
        File.WriteAllText(Path.Combine(path, "notes.txt"), "never committed");
        var git = new InterceptingGitClient(harness.GitClient);

        var outcome = await Service(harness, git).DeleteAsync(
            temp.Path, "discarded", force: false, deleteEvidence: false, discardUncommitted: true, cancellationToken: cancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        Assert.False(Directory.Exists(path));
        var removal = Assert.Single(git.Runs, run => run.Arguments is ["worktree", "remove", ..]);
        Assert.True(removal.Arguments is ["worktree", "remove", "--force", var removed] && PathAssert.AreSame(path, removed), string.Join(' ', removal.Arguments));
    }

    /// <summary>
    /// A file added once every check has passed, beyond the changes being discarded, is caught by the look taken again
    /// just before anything is removed - the check git's own removal used to make - and refuses the deletion with nothing
    /// of the worktree removed; the change being discarded is not named again.
    /// </summary>
    [Fact]
    public async Task AFileAddedAfterTheChecks_RefusesTheRemoval_WithNothingRemoved()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "late");
        File.WriteAllText(Path.Combine(path, "notes.txt"), "never committed");
        var git = new InterceptingGitClient(harness.GitClient);

        // Asked what holds the worktree - the last thing before its removal begins - a file arrives.
        var fileSystem = new HoldsAnswered(harness.FileSystem, directory =>
        {
            File.WriteAllText(Path.Combine(directory, "arrived.txt"), "written after the checks");
            return [];
        });

        var outcome = await Service(harness, git, fileSystem).DeleteAsync(
            temp.Path, "late", force: false, deleteEvidence: false, discardUncommitted: true, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, outcome.Outcome.ExitCode);
        Assert.Equal(
            "Worktree 'late' was not deleted, because it has 1 uncommitted change(s) that would be lost: arrived.txt (commit them to a branch, run "
            + "'git stash -u', or pass --discard-uncommitted to delete them with the worktree); fix that, or pass --force to delete it anyway. "
            + "It changed since it was checked, and nothing of it was removed.",
            outcome.Outcome.Message);
        Assert.DoesNotContain(git.Runs, run => run.Arguments is ["worktree", "remove", ..]);
        Assert.True(File.Exists(Path.Combine(path, "notes.txt")));
        Assert.True(File.Exists(Path.Combine(path, "README.md")));
        Assert.True(File.Exists(Path.Combine(path, ".git")));
    }

    /// <summary>
    /// A lock taken once every check has passed is caught by the same look, and refuses the deletion with nothing of the
    /// worktree removed, as git's own removal, forced once, would have refused it.
    /// </summary>
    [Fact]
    public async Task ALockTakenAfterTheChecks_RefusesTheRemoval_WithNothingRemoved()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "locked");
        var git = new InterceptingGitClient(harness.GitClient);
        var fileSystem = new HoldsAnswered(harness.FileSystem, _ =>
        {
            harness.RunGitAsync(temp.Path, ["worktree", "lock", "--reason", "on a USB disk", path], cancellationToken).GetAwaiter().GetResult();
            return [];
        });

        var outcome = await Service(harness, git, fileSystem).DeleteAsync(temp.Path, "locked", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, outcome.Outcome.ExitCode);
        Assert.EndsWith("It changed since it was checked, and nothing of it was removed.", outcome.Outcome.Message, StringComparison.Ordinal);
        Assert.Contains("on a USB disk", outcome.Outcome.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(git.Runs, run => run.Arguments is ["worktree", "remove", ..]);
        Assert.True(File.Exists(Path.Combine(path, "README.md")));
    }

    [Fact]
    public async Task AFailureReportedWhileClearingTheRecord_IsCheckedAgainstTheRecordItself()
    {
        // With the directory gone, git clears the record; what decides the outcome is whether the
        // record is gone, not what git's exit code said.
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "cleared");
        File.Delete(Path.Combine(path, ".git"));
        var removals = 0;
        var git = new InterceptingGitClient(harness.GitClient)
        {
            AfterRun = (arguments, result) => arguments is ["worktree", "remove", ..] && ++removals == 2
                ? new GitCommandResult(1, string.Empty, "error: reported failure after clearing the record")
                : result,
        };

        var outcome = await Service(harness, git).DeleteAsync(temp.Path, "cleared", force: true, deleteEvidence: false, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        Assert.Equal(2, removals);
        Assert.False(Directory.Exists(path));
    }

    [Fact]
    public async Task ARecordThatSurvivesTheDeletion_IsReported()
    {
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "kept");
        File.Delete(Path.Combine(path, ".git"));
        var removals = 0;
        var git = new InterceptingGitClient(harness.GitClient)
        {
            InsteadOfRun = arguments => arguments is ["worktree", "remove", ..] && ++removals == 2
                ? new GitCommandResult(1, string.Empty, "error: could not clear the record")
                : null,
        };

        var outcome = await Service(harness, git).DeleteAsync(temp.Path, "kept", force: true, deleteEvidence: false, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.FileFailed, outcome.Outcome.ExitCode);
        Assert.Contains("git still has it registered", outcome.Outcome.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(path));
    }

    [Fact]
    public async Task ARecordLeftThroughALinkedWorktreesDirectory_IsCleared_SoTheNameCanBeUsedAgain()
    {
        // git lists the record by the link's target; matched against the path as spelled, it
        // would never be found, and the name would stay unusable.
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await LinkWorktreesDirectoryAsync(harness, temp, elsewhere);
        var path = await CreateAsync(harness, temp, "linked");
        harness.FileSystem.DeleteDirectory(path);

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "linked", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        Assert.Single((await harness.GitClient.ListWorktreesAsync(temp.Path, cancellationToken)).Placed);

        var recreated = await harness.WorktreeService.CreateAsync(temp.Path, "linked", useRandomName: false, cancellationToken);
        Assert.True(recreated.Succeeded, recreated.Outcome.Message);
    }

    [Fact]
    public async Task AForcedDeleteThroughALinkedWorktreesDirectory_ReportsARecordThatSurvives_WithGitsReason()
    {
        // With the .git file gone, git cannot name the record's directory, so the record is looked
        // for among git's records, whose own names it by the link's target.
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var harness = await PrepareAsync(temp);
        await LinkWorktreesDirectoryAsync(harness, temp, elsewhere);
        var path = await CreateAsync(harness, temp, "linked");
        File.Delete(Path.Combine(path, ".git"));
        var removals = 0;
        var git = new InterceptingGitClient(harness.GitClient)
        {
            InsteadOfRun = arguments => arguments is ["worktree", "remove", ..] && ++removals == 2
                ? new GitCommandResult(1, string.Empty, "error: could not clear the record")
                : null,
        };

        var outcome = await Service(harness, git).DeleteAsync(temp.Path, "linked", force: true, deleteEvidence: false, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.FileFailed, outcome.Outcome.ExitCode);
        Assert.Contains("git still has it registered", outcome.Outcome.Message, StringComparison.Ordinal);
        Assert.Contains("error: could not clear the record", outcome.Outcome.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACheckedRemovalGitAbandonsPartWay_SaysWhatIsGone_AndForceFinishesIt()
    {
        // git deletes the .git file and its record before failing on a file it cannot delete, and
        // after that no check can run again.
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "partial");
        var gitDirectory = await GitDirectoryAsync(harness, path);
        var git = new InterceptingGitClient(harness.GitClient)
        {
            InsteadOfRun = arguments =>
            {
                if (arguments is not ["worktree", "remove", ..])
                {
                    return null;
                }

                File.Delete(Path.Combine(path, ".git"));
                harness.FileSystem.DeleteDirectory(gitDirectory);
                return new GitCommandResult(255, string.Empty, "error: failed to delete 'build.log': Permission denied");
            },
        };

        var failed = await Service(harness, git).DeleteAsync(temp.Path, "partial", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.FileFailed, failed.Outcome.ExitCode);
        Assert.StartsWith("git could not remove worktree 'partial': error: failed to delete 'build.log'", failed.Outcome.Message, StringComparison.Ordinal);
        Assert.Contains("its .git file and git's record of it are already gone", failed.Outcome.Message, StringComparison.Ordinal);

        // Here the checks did run, so finishing with --force is safe, and says so.
        Assert.Contains("Every check passed before removal began", failed.Outcome.Message, StringComparison.Ordinal);
        Assert.Contains("delete-worktree partial --force", failed.Outcome.Message, StringComparison.Ordinal);

        var forced = await harness.WorktreeService.DeleteAsync(temp.Path, "partial", force: true, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(forced.Succeeded, forced.Outcome.Message);
        Assert.False(Directory.Exists(path));
    }

    /// <summary>
    /// On Windows, a worktree holding directory junctions is deleted whole, and nothing a junction leads to goes with
    /// it. git for Windows leaves every junction, and every directory above one, while reporting the worktree removed
    /// with its .git file and its record already gone: a junction in an ignored directory and one at the top, leading
    /// out of the worktree, both used to leave it part way.
    /// </summary>
    [Fact]
    public async Task AWorktreeHoldingJunctions_IsDeletedWhole_AndNothingTheyLeadToGoes()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has directory junctions, which git leaves.");

        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await IgnoreAsync(harness, temp, "build/");
        var path = await CreateAsync(harness, temp, "joined");
        var canary = outside.WriteFile("canary.txt", "kept");
        Directory.CreateDirectory(Path.Combine(path, "build"));
        TestLinks.DirectoryLink(Path.Combine(path, "build", "out"), outside.Path);
        TestLinks.DirectoryLink(Path.Combine(path, "linkdir"), outside.Path);

        var outcome = await harness.WorktreeService.DeleteAsync(
            temp.Path, "joined", force: false, deleteEvidence: false, discardUncommitted: true, cancellationToken: cancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        Assert.False(Directory.Exists(path));
        Assert.Single((await harness.GitClient.ListWorktreesAsync(temp.Path, cancellationToken)).Placed);
        Assert.True(File.Exists(canary), "Deleting the worktree deleted what a junction in it led to.");
        Assert.Contains(outcome.Outcome.Details ?? [], detail => detail.StartsWith("removed 2 directory junction(s) first, as links", StringComparison.Ordinal));
    }

    /// <summary>
    /// A junction that cannot be removed stops the deletion before git is run, where git would have left the worktree
    /// part way: its .git file and git's record of it stay, and the failure names the junction, what Windows said, and
    /// the junctions removed before it.
    /// </summary>
    [Fact]
    public async Task AJunctionThatCannotBeRemoved_StopsTheDelete_BeforeGitRemovesAnything()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "stuck");
        var gitDirectory = await GitDirectoryAsync(harness, path);
        var git = new InterceptingGitClient(harness.GitClient);
        var fileSystem = new JunctionsAnswered(
            harness.FileSystem,
            directory => throw new JunctionRemovalException(Path.Combine(directory, "b"), "Access is denied.", [Path.Combine(directory, "a")]));

        var outcome = await Service(harness, git, fileSystem).DeleteAsync(temp.Path, "stuck", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.FileFailed, outcome.Outcome.ExitCode);
        Assert.Equal(
            $"Worktree 'stuck' was not deleted: its directory junction '{Path.Combine(path, "b")}' could not be removed as a link: Access is denied. "
            + $"Only the 1 junction(s) before it were removed, as links, and what each led to is untouched: {Path.Combine(path, "a")}; git was not run. "
            + $"Deal with that junction, then run '{ToolPackage.Command} delete-worktree stuck' again.",
            outcome.Outcome.Message);
        Assert.DoesNotContain(git.Runs, run => run.Arguments is ["worktree", "remove", ..]);
        Assert.True(File.Exists(Path.Combine(path, ".git")));
        Assert.True(Directory.Exists(gitDirectory));
    }

    /// <summary>
    /// A volume mounted on a directory of the worktree stops the deletion before git is run, said as the mounted volume it
    /// is - never gone into, never unmounted here - and never as a junction that could not be removed as a link, which
    /// would send the person to a link that is not there: exit 16, the worktree's .git file and git's record of it kept.
    /// </summary>
    [Fact]
    public async Task AVolumeMountedInTheWorktree_StopsTheDelete_SaidAsTheMountedVolumeItIs()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "mounted");
        var gitDirectory = await GitDirectoryAsync(harness, path);
        var git = new InterceptingGitClient(harness.GitClient);
        var fileSystem = new JunctionsAnswered(harness.FileSystem, directory => throw JunctionRemovalException.Mounted(Path.Combine(directory, "disk"), []));

        var outcome = await Service(harness, git, fileSystem).DeleteAsync(temp.Path, "mounted", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.FileFailed, outcome.Outcome.ExitCode);
        Assert.Equal(
            $"Worktree 'mounted' was not deleted: the directory '{Path.Combine(path, "disk")}' is never gone into: a mounted volume is there, and it is "
            + "never unmounted here. Nothing of it was removed; git was not run. "
            + $"Deal with that mounted volume, then run '{ToolPackage.Command} delete-worktree mounted' again.",
            outcome.Outcome.Message);
        Assert.DoesNotContain(git.Runs, run => run.Arguments is ["worktree", "remove", ..]);
        Assert.True(File.Exists(Path.Combine(path, ".git")));
        Assert.True(Directory.Exists(gitDirectory));
    }

    /// <summary>
    /// Junctions are removed only once every check has passed, what another program holds included, and before any file
    /// of the worktree goes or git is asked to clear its record; a worktree a check refuses keeps every junction it holds.
    /// </summary>
    [Fact]
    public async Task JunctionsAreRemovedOnceEveryCheckHasPassed_AndBeforeGit()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "ordered");
        var events = new List<string>();
        var git = new InterceptingGitClient(harness.GitClient)
        {
            BeforeRun = arguments =>
            {
                if (arguments is ["worktree", "remove", ..])
                {
                    events.Add("git removes");
                }
            },
        };
        var fileSystem = new JunctionsAnswered(harness.FileSystem, _ => { events.Add("junctions"); return []; }, () => events.Add("holds"), () => events.Add("files"));
        File.WriteAllText(Path.Combine(path, "notes.txt"), "never committed");

        var refused = await Service(harness, git, fileSystem).DeleteAsync(temp.Path, "ordered", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, refused.Outcome.ExitCode);
        Assert.Empty(events);

        File.Delete(Path.Combine(path, "notes.txt"));
        var deleted = await Service(harness, git, fileSystem).DeleteAsync(temp.Path, "ordered", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(deleted.Succeeded, deleted.Outcome.Message);
        Assert.Equal(["holds", "junctions", "files", "git removes"], events);
    }

    /// <summary>
    /// git reporting the worktree removed while its directory is still there - as git for Windows does around a
    /// junction - says what is already gone and how to finish, where it used to say only that the directory remained.
    /// </summary>
    [Fact]
    public async Task GitReportingTheWorktreeRemoved_WhileItsDirectoryRemains_SaysWhatIsGoneAndHowToFinish()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "left");
        var gitDirectory = await GitDirectoryAsync(harness, path);
        var git = new InterceptingGitClient(harness.GitClient)
        {
            InsteadOfRun = arguments =>
            {
                if (arguments is not ["worktree", "remove", ..])
                {
                    return null;
                }

                File.Delete(Path.Combine(path, ".git"));
                harness.FileSystem.DeleteDirectory(gitDirectory);
                return new GitCommandResult(0, string.Empty, string.Empty);
            },
        };

        var failed = await Service(harness, git).DeleteAsync(temp.Path, "left", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.FileFailed, failed.Outcome.ExitCode);
        Assert.Equal(
            $"git reported worktree 'left' removed, but '{path}' still exists. It stopped part way: its files, its .git file and git's record of it "
            + $"are already gone. Every check passed before removal began, so run '{ToolPackage.Command} delete-worktree left --force' to finish deleting it.",
            failed.Outcome.Message);

        var forced = await harness.WorktreeService.DeleteAsync(temp.Path, "left", force: true, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(forced.Succeeded, forced.Outcome.Message);
        Assert.False(Directory.Exists(path));
    }

    /// <summary>
    /// What a removal left that could not be looked at once it was over - the worktree's directory, or git's record of it,
    /// checked or forced, and where git failed to clear the record - is said so with why, and with what finishes it, in the
    /// failed look's own code (16) where nothing else failed: never said to be there, still a worktree or still registered,
    /// nor taken for gone and the deletion passed.
    /// </summary>
    /// <param name="left">What could not be looked at: the directory, the record, or, where git failed first, the record or the worktree's .git.</param>
    /// <param name="force">Whether the deletion was forced.</param>
    [Theory]
    [InlineData("directory", false)]
    [InlineData("directory", true)]
    [InlineData("record", false)]
    [InlineData("record", true)]
    [InlineData("git failed", false)]
    [InlineData("git failed, its .git", false)]
    public async Task WhatARemovalLeft_ThatCannotBeLookedAt_IsSaidSo_NeverToBeThereNorGone(string left, bool force)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "left");
        var gitDirectory = await GitDirectoryAsync(harness, path);
        var asked = false;
        var gitFailed = left.StartsWith("git failed", StringComparison.Ordinal);
        var git = new InterceptingGitClient(harness.GitClient)
        {
            InsteadOfRun = arguments =>
            {
                asked |= arguments is ["worktree", "remove", ..];

                return asked && gitFailed && arguments is ["worktree", "remove", ..] ? new GitCommandResult(1, string.Empty, "fatal: not now") : null;
            },
        };
        var unlooked = left switch { "directory" => path, "git failed, its .git" => Path.Combine(path, ".git"), _ => gitDirectory };
        var files = new UnlookedAt(harness.FileSystem, unlooked, () => asked && (gitFailed || !Directory.Exists(unlooked)));

        var failed = await Service(harness, git, files).DeleteAsync(temp.Path, "left", force, deleteEvidence: false, cancellationToken: cancellationToken);

        var finish = $"run '{ToolPackage.Command} delete-worktree left --force'";
        Assert.Equal(HarnessExit.FileFailed, failed.Outcome.ExitCode);
        Assert.Equal(
            (left, force) switch
            {
                ("directory", false) => $"git reported worktree 'left' removed, but whether '{path}' still exists could not be told: {UnlookedAt.Why}. "
                    + $"Every check passed before removal began, so {finish} to finish deleting it.",
                ("directory", true) => $"Whether '{path}' still exists after it was deleted could not be told: {UnlookedAt.Why}. Once it can be looked at, {finish}.",
                ("record", _) => $"Worktree 'left' is deleted, but whether git still has it registered could not be confirmed: {UnlookedAt.Why}.",
                _ => $"git could not remove worktree 'left': fatal: not now. What is left of it could not be told: '{unlooked}' could not be looked at: {UnlookedAt.Why}. "
                    + $"Every check passed before removal began, so {finish} to finish deleting it.",
            },
            failed.Outcome.Message);
    }

    /// <summary>
    /// A copy git reported made whose directory could not be looked at is no copy made, nor one that does not exist: whether
    /// it is there could not be told, in the failed look's own code (16).
    /// </summary>
    [Fact]
    public async Task ACopyMadeThatCannotBeLookedAt_FailsSayingWhy_NeverMadeNorSaidNotToExist()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = Path.Combine(temp.Path, "copies", "made");

        var made = await Service(harness, harness.GitClient, new UnlookedAt(harness.FileSystem, path, () => Directory.Exists(path)))
            .CreateCopyAsync(temp.Path, path, "HEAD", cancellationToken);

        Assert.Equal(HarnessExit.FileFailed, made.Outcome.ExitCode);
        Assert.StartsWith($"The copy could not be made at '{path}': {UnlookedAt.Why}.", made.Outcome.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// On Windows, a worktree with a file another program holds open is refused whole before anything of it is
    /// removed, where the removal would have stopped part way with some of its files gone; once the file is closed, it
    /// deletes.
    /// </summary>
    [Fact]
    public async Task AnIgnoredFileHeldOpen_RefusesACheckedRemovalWhole_AndOnceClosedItDeletes()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses to delete a file another program holds open.");

        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await IgnoreAsync(harness, temp, "*.log");
        var path = await CreateAsync(harness, temp, "held");
        var gitDirectory = await GitDirectoryAsync(harness, path);
        var held = Path.Combine(path, "build.log");
        File.WriteAllText(held, "held open by a build server");
        var git = new InterceptingGitClient(harness.GitClient);

        WorktreeOutcome refused;

        using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            refused = await Service(harness, git).DeleteAsync(temp.Path, "held", force: false, deleteEvidence: false, cancellationToken: cancellationToken);
        }

        Assert.Equal(HarnessExit.Refused, refused.Outcome.ExitCode);
        Assert.StartsWith("Worktree 'held' was not deleted, and nothing of it was removed: something holds '", refused.Outcome.Message, StringComparison.Ordinal);
        Assert.Contains("build.log'", refused.Outcome.Message, StringComparison.Ordinal);
        Assert.EndsWith($"Windows said: {new Win32Exception(SharingViolation).Message}", refused.Outcome.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(git.Runs, run => run.Arguments is ["worktree", "remove", ..]);
        Assert.True(File.Exists(held));
        Assert.True(File.Exists(Path.Combine(path, ".git")));
        Assert.True(Directory.Exists(gitDirectory));

        var deleted = await harness.WorktreeService.DeleteAsync(temp.Path, "held", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(deleted.Succeeded, deleted.Outcome.Message);
        Assert.False(Directory.Exists(path));
    }

    /// <summary>
    /// On Windows, a watcher on a directory in the worktree, as an editor or a language server keeps, holds nothing
    /// git's removal cannot go through, and is no reason to refuse it.
    /// </summary>
    [Fact]
    public async Task AWatcherOnADirectoryInIt_DoesNotStopACheckedRemoval()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses to delete what another program holds.");

        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await IgnoreAsync(harness, temp, "scratch/");
        var path = await CreateAsync(harness, temp, "watched");
        var scratch = Path.Combine(path, "scratch");
        Directory.CreateDirectory(scratch);
        File.WriteAllText(Path.Combine(scratch, "notes.txt"), "watched by an editor");

        WorktreeOutcome outcome;

        using (new FileSystemWatcher(scratch) { EnableRaisingEvents = true })
        {
            outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "watched", force: false, deleteEvidence: false, cancellationToken: cancellationToken);
        }

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        Assert.False(Directory.Exists(path));
    }

    /// <summary>
    /// A worktree another program holds part of is refused whole, once every check has passed and before git is
    /// asked to remove anything: its directory, its .git file and git's record of it all stay, and the refusal names
    /// what is held and says what Windows said.
    /// </summary>
    [Fact]
    public async Task AWorktreeAnotherProgramHolds_IsRefusedWhole_BeforeGitRemovesAnything()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "held");
        var gitDirectory = await GitDirectoryAsync(harness, path);
        var git = new InterceptingGitClient(harness.GitClient);
        var fileSystem = new HoldsAnswered(harness.FileSystem, FourHeld);

        var outcome = await Service(harness, git, fileSystem).DeleteAsync(temp.Path, "held", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        var asked = Assert.Single(fileSystem.AskedAbout);

        Assert.Equal(HarnessExit.Refused, outcome.Outcome.ExitCode);
        Assert.Equal(
            $"Worktree 'held' was not deleted, and nothing of it was removed: something holds '{Path.Combine(asked, "a")}', "
            + $"'{Path.Combine(asked, "b")}', '{Path.Combine(asked, "c")}', '{Path.Combine(asked, "d")}' - a process whose current directory is in the "
            + "worktree, a program with a file of it open, or a program running from it. Windows would not let what is held be "
            + "deleted, so the removal would stop part way, with some of the worktree's files already gone. Close what holds "
            + $"it, then run '{ToolPackage.Command} delete-worktree held' again. Windows said: {HeldReason}",
            outcome.Outcome.Message);
        PathAssert.Same(path, asked);
        Assert.DoesNotContain(git.Runs, run => run.Arguments is ["worktree", "remove", ..]);
        Assert.True(File.Exists(Path.Combine(path, ".git")));
        Assert.True(Directory.Exists(gitDirectory));
        Assert.Equal(2, (await harness.GitClient.ListWorktreesAsync(temp.Path, cancellationToken)).Placed.Count);
    }

    /// <summary>
    /// Where what holds the worktree is this command's own current directory, as when it runs inside the worktree, the
    /// refusal says so and says to run it from outside, which nothing another program closes would let go; and where
    /// something else holds part of it too, that that is to be closed as well. The directory is read through the
    /// process's own one reader of it, so the one said here is the one the refusal names - not whatever directory the
    /// test runner happens to be in.
    /// </summary>
    [Fact]
    public async Task AWorktreeThisCommandRunsIn_IsRefused_SayingToRunItFromOutside()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "inside");
        harness.ProcessContext.Fixed = Path.Combine(temp.Path, "typed-from");
        var here = new HeldEntry(harness.ProcessContext.CurrentDirectory, HeldReason);

        // Where this command's own directory cannot be read, none of what is held is said to be it, and the refusal stands.
        harness.ProcessContext.Unreadable = true;
        var unread = await Service(harness, harness.GitClient, new HoldsAnswered(harness.FileSystem, _ => [here]))
            .DeleteAsync(temp.Path, "inside", force: false, deleteEvidence: false, cancellationToken: cancellationToken);
        harness.ProcessContext.Unreadable = false;

        Assert.Equal(HarnessExit.Refused, unread.Outcome.ExitCode);
        Assert.Contains(
            $"already gone. Close what holds it, then run '{ToolPackage.Command} delete-worktree inside' again. Windows said: ",
            unread.Outcome.Message,
            StringComparison.Ordinal);

        var alone = await Service(harness, harness.GitClient, new HoldsAnswered(harness.FileSystem, _ => [here]))
            .DeleteAsync(temp.Path, "inside", force: false, deleteEvidence: false, cancellationToken: cancellationToken);
        var withOthers = await Service(harness, harness.GitClient, new HoldsAnswered(harness.FileSystem, directory => [.. FourHeld(directory), here]))
            .DeleteAsync(temp.Path, "inside", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, alone.Outcome.ExitCode);
        Assert.Contains(
            $"already gone. It is this command's own current directory: run '{ToolPackage.Command} delete-worktree inside' again from outside the worktree. Windows said: ",
            alone.Outcome.Message,
            StringComparison.Ordinal);
        Assert.Equal(HarnessExit.Refused, withOthers.Outcome.ExitCode);
        Assert.Contains(
            $"already gone. One is this command's own current directory: close what holds the rest, then run '{ToolPackage.Command} delete-worktree inside' "
            + "again from outside the worktree. Windows said: ",
            withOthers.Outcome.Message,
            StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(path, ".git")));
    }

    /// <summary>
    /// An interruption while the worktree is looked through for what holds it stops the deletion before anything is
    /// removed, as one during the checks does: git is never asked to remove it.
    /// </summary>
    [Fact]
    public async Task AnInterruptionWhileLookingForWhatHoldsIt_DeletesNothing()
    {
        using var temp = new TempDirectory();
        using var interruption = new CancellationTokenSource();
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "looking");
        var git = new InterceptingGitClient(harness.GitClient);
        var fileSystem = new HoldsAnswered(harness.FileSystem, _ =>
        {
            interruption.Cancel();
            return [];
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Service(harness, git, fileSystem).DeleteAsync(temp.Path, "looking", force: false, deleteEvidence: false, cancellationToken: interruption.Token));

        // The looking itself was given the interruption, so a long walk stops between one entry and the next.
        Assert.Equal(interruption.Token, fileSystem.LastToken);
        Assert.DoesNotContain(git.Runs, run => run.Arguments is ["worktree", "remove", ..]);
        Assert.True(File.Exists(Path.Combine(path, ".git")));
    }

    /// <summary>
    /// A worktree that cannot be looked through for what another program holds is not deleted: nothing was removed,
    /// and what stopped the looking is said.
    /// </summary>
    [Fact]
    public async Task AWorktreeThatCannotBeLookedThrough_IsNotDeleted_AndSaysWhy()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "unread");
        var git = new InterceptingGitClient(harness.GitClient);
        var fileSystem = new HoldsAnswered(harness.FileSystem, _ => throw new UnauthorizedAccessException(UnreadableReason));

        var outcome = await Service(harness, git, fileSystem).DeleteAsync(temp.Path, "unread", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.FileFailed, outcome.Outcome.ExitCode);
        Assert.StartsWith(
            $"'{Assert.Single(fileSystem.AskedAbout)}' could not be looked through for what another program holds in it: {UnreadableReason} "
            + "Nothing was deleted",
            outcome.Outcome.Message,
            StringComparison.Ordinal);
        Assert.DoesNotContain(git.Runs, run => run.Arguments is ["worktree", "remove", ..]);
        Assert.True(Directory.Exists(path));
    }

    /// <summary>Forced, nothing is asked about what holds the worktree: the removal goes ahead, as far as it can.</summary>
    [Fact]
    public async Task AForcedDelete_NeverAsksWhatHoldsTheWorktree()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "forced");
        var fileSystem = new HoldsAnswered(harness.FileSystem, FourHeld);

        var outcome = await Service(harness, harness.GitClient, fileSystem).DeleteAsync(temp.Path, "forced", force: true, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        Assert.False(Directory.Exists(path));
        Assert.Empty(fileSystem.AskedAbout);
    }

    /// <summary>
    /// On Windows, forced, a file another program holds open still leaves the removal part way, saying so, and
    /// forcing again once it is closed finishes it.
    /// </summary>
    [Fact]
    public async Task AnIgnoredFileHeldOpen_LeavesAForcedRemovalPartWay_AndForceFinishesIt()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses to delete a file another program holds open.");

        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await IgnoreAsync(harness, temp, "*.log");
        var path = await CreateAsync(harness, temp, "held");
        var held = Path.Combine(path, "build.log");
        File.WriteAllText(held, "held open by a build server");

        WorktreeOutcome failed;

        using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            failed = await harness.WorktreeService.DeleteAsync(temp.Path, "held", force: true, deleteEvidence: false, cancellationToken: cancellationToken);
        }

        Assert.Equal(HarnessExit.FileFailed, failed.Outcome.ExitCode);
        Assert.StartsWith("Could not finish deleting '", failed.Outcome.Message, StringComparison.Ordinal);
        Assert.Contains("delete-worktree held --force", failed.Outcome.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(path, ".git")));

        var forced = await harness.WorktreeService.DeleteAsync(temp.Path, "held", force: true, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(forced.Succeeded, forced.Outcome.Message);
        Assert.False(Directory.Exists(path));
    }

    [Fact]
    public async Task AnInterruptionDuringRemoval_SaysAtOnceThatTheDeletionGoesOnToItsEnd()
    {
        using var temp = new TempDirectory();
        using var interruption = new CancellationTokenSource();
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "noticed");
        string? warnedBeforeGitRan = null;
        var git = new InterceptingGitClient(harness.GitClient)
        {
            BeforeRun = arguments =>
            {
                if (arguments is ["worktree", "remove", ..])
                {
                    interruption.Cancel();
                    warnedBeforeGitRan = harness.StandardError.ToString();
                }
            },
        };

        var outcome = await Service(harness, git).DeleteAsync(temp.Path, "noticed", force: false, deleteEvidence: false, cancellationToken: interruption.Token);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        Assert.False(Directory.Exists(path));
        Assert.Contains(
            "delete-worktree: WARN - Deleting worktree 'noticed' is past its point of no return and goes on to its end; a second interruption ends it "
                + "at once and may leave it half done",
            warnedBeforeGitRan,
            StringComparison.Ordinal);
        Assert.Contains("delete-worktree noticed --force", warnedBeforeGitRan, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AForcedDeleteThatCannotLookUpARecord_SaysNothingWasDeleted_WithoutOfferingForce()
    {
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "lookup");
        harness.FileSystem.DeleteDirectory(path);
        var records = await RecordsAsync(harness, temp);

        var outcome = await Service(harness, harness.GitClient, new UnlistedRecords(harness.FileSystem, records))
            .DeleteAsync(temp.Path, "lookup", force: true, deleteEvidence: false, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.FileFailed, outcome.Outcome.ExitCode);
        Assert.Equal(
            $"Could not read git's worktree records in '{records}': {UnlistedRecords.Why} Nothing was deleted: git's record of worktree 'lookup' could not be looked up.",
            outcome.Outcome.Message);
        Assert.DoesNotContain("--force", outcome.Outcome.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RecordsThatCannotBeReadAfterTheDeletion_SayTheWorktreeIsAlreadyDeleted()
    {
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "unlisted");

        // Another's record keeps the directory of them there, which git takes away with the last of them.
        await CreateAsync(harness, temp, "other");

        // Without its .git file, git cannot name the record's directory, so git's records are asked, and cannot be read once
        // the directory is gone.
        File.Delete(Path.Combine(path, ".git"));
        var records = await RecordsAsync(harness, temp);

        var outcome = await Service(harness, harness.GitClient, new UnlistedRecords(harness.FileSystem, records, () => !Directory.Exists(path)))
            .DeleteAsync(temp.Path, "unlisted", force: true, deleteEvidence: false, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.FileFailed, outcome.Outcome.ExitCode);
        Assert.Equal(
            $"Worktree 'unlisted' is deleted, but whether git still has it registered could not be confirmed: Could not read git's worktree records in '{records}': {UnlistedRecords.Why}",
            outcome.Outcome.Message);
        Assert.False(Directory.Exists(path));
    }

    /// <summary>
    /// git's record of a worktree gone already is found, weighed and cleared by itself, whatever git's whole list holds: beside
    /// a worktree that list names in a way no reader can tell, a locked one is refused for its lock, and once unlocked it is
    /// deleted, its record gone and the name free again. Red where the record is looked for in the list, or its clearing
    /// confirmed there (WorktreeService.RecordToClearAsync, ClearRecordAsync).
    /// </summary>
    [Fact]
    public async Task AWorktreeGoneAlready_IsCleared_BesideOneNoReaderCanTell()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        ListingAlso? listing = null;
        var harness = new HarnessFactory(processes: inner => listing = new ListingAlso(inner));
        await harness.InitializeHarnessAsync(temp.Path, token, new HarnessConfig { Worktrees = Relaxed });
        var path = await CreateAsync(harness, temp, "gone");
        var record = (await harness.GitClient.GetLocationAsync(path, token))!.GitDirectory;
        await harness.RunGitAsync(temp.Path, ["worktree", "lock", "--reason", "on a USB disk", path], token);
        harness.FileSystem.DeleteDirectory(path);
        listing!.Also = $"worktree elsewhere\nHEAD {new string('a', 40)}\ndetached\n\n";

        var locked = await harness.WorktreeService.DeleteAsync(temp.Path, "gone", force: false, deleteEvidence: false, cancellationToken: token);

        Assert.Equal(HarnessExit.Refused, locked.Outcome.ExitCode);
        Assert.Contains("it is locked: on a USB disk", locked.Outcome.Message, StringComparison.Ordinal);

        await harness.RunGitAsync(temp.Path, ["worktree", "unlock", path], token);
        var cleared = await harness.WorktreeService.DeleteAsync(temp.Path, "gone", force: false, deleteEvidence: false, cancellationToken: token);

        Assert.True(cleared.Succeeded, cleared.Outcome.Message);
        Assert.False(Directory.Exists(record));
    }

    /// <summary>
    /// A record whose HEAD names a commit git does not find is never cleared as one with nothing to lose: what clearing it would
    /// delete cannot be checked, which fails the deletion, the record kept. Red where such a HEAD reads as a branch with no
    /// commit yet (WorktreeInspector.RecordedHeadAsync).
    /// </summary>
    [Fact]
    public async Task AWorktreeGoneAlready_WhoseHeadNamesNoCommitGitFinds_IsNotCleared()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "gone");
        var record = (await harness.GitClient.GetLocationAsync(path, token))!.GitDirectory;
        var missing = new string('b', 40);
        harness.FileSystem.DeleteDirectory(path);
        await File.WriteAllTextAsync(Path.Combine(record, "HEAD"), missing + "\n", token);

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "gone", force: false, deleteEvidence: false, cancellationToken: token);

        Assert.Equal(HarnessExit.FileFailed, outcome.Outcome.ExitCode);
        Assert.StartsWith(
            $"git finds no commit by what '{Path.Combine(Path.GetFullPath(record), "HEAD")}' says its worktree stands on, '{missing}', so what clearing that record would delete cannot be checked. Nothing was deleted",
            outcome.Outcome.Message,
            StringComparison.Ordinal);
        Assert.True(Directory.Exists(record));
    }

    /// <summary>The directory git keeps the records of the repository's worktrees in, whole.</summary>
    private static async Task<string> RecordsAsync(HarnessFactory harness, TempDirectory temp)
        => Path.Combine((await harness.GitClient.GetLocationAsync(temp.Path, TestContext.Current.CancellationToken))!.GitDirectory, "worktrees");

    /// <summary>The real file system, save that git's records of its worktrees cannot be listed: each time, or each time <paramref name="when"/> says.</summary>
    private sealed class UnlistedRecords(IFileSystem inner, string records, Func<bool>? when = null) : PassThroughFileSystem(inner)
    {
        /// <summary>Why they cannot be.</summary>
        public const string Why = "The disk would not give the listing.";

        public override IEnumerable<string> EnumerateDirectories(string path)
            => Path.GetFullPath(path) == Path.GetFullPath(records) && (when?.Invoke() ?? true) ? throw new IOException(Why) : base.EnumerateDirectories(path);
    }

    /// <summary>
    /// A directory with no .git of its own may hold worktrees below it, which git's list names: where git cannot give
    /// it, nothing is deleted, --force or not, since deleting the directory could delete them.
    /// </summary>
    [Fact]
    public async Task AListingThatFailsBeforeTheDeletion_OfADirectoryWithNoGit_DeletesNothing()
    {
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "unlisted");
        File.Delete(Path.Combine(path, ".git"));
        var git = new InterceptingGitClient(harness.GitClient)
        {
            ListWorktreesFailure = DssHarness.Core.Git.GitFailure.Of("Could not list the worktrees: simulated failure."),
        };

        var outcome = await Service(harness, git).DeleteAsync(temp.Path, "unlisted", force: true, deleteEvidence: false, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.FileFailed, outcome.Outcome.ExitCode);
        Assert.StartsWith("Could not list the worktrees: simulated failure. Nothing was deleted: whether", outcome.Outcome.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("--force", outcome.Outcome.Message, StringComparison.Ordinal);
        Assert.True(Directory.Exists(path));
    }

    [Fact]
    public async Task ForcingALockedWorktreeWhoseGitFileIsGone_RemovesTheDirectoryAndTheRecord()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "stuck");
        await harness.RunGitAsync(temp.Path, ["worktree", "lock", "--reason", "on a USB disk", path], cancellationToken);
        File.Delete(Path.Combine(path, ".git"));

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "stuck", force: true, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        Assert.False(Directory.Exists(path));
        Assert.Single((await harness.GitClient.ListWorktreesAsync(temp.Path, cancellationToken)).Placed);
    }

    /// <summary>
    /// git failing to clear its record once the worktree's files are gone leaves a worktree git still knows - its .git
    /// file and git's record of it there - and says so, with the checkout that puts its files back and the --force that
    /// finishes it; and that checkout does put them back, so a checked delete then goes through.
    /// </summary>
    [Fact]
    public async Task GitFailingOnceTheFilesAreGone_LeavesAWorktreeGitStillKnows_WhoseFilesACheckoutPutsBack()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "remains");
        var gitDirectory = await GitDirectoryAsync(harness, path);
        var git = new InterceptingGitClient(harness.GitClient)
        {
            InsteadOfRun = arguments => arguments is ["worktree", "remove", ..]
                ? new GitCommandResult(255, string.Empty, "error: could not lock the worktree's record")
                : null,
        };

        var failed = await Service(harness, git).DeleteAsync(temp.Path, "remains", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.FileFailed, failed.Outcome.ExitCode);
        Assert.Equal(
            "git could not remove worktree 'remains': error: could not lock the worktree's record. It stopped part way: its files are already gone, "
            + $"and its .git file and git's record of it are still there, so it is still a worktree: 'git -C {path} checkout -- .' puts back the files "
            + $"its index holds. Every check passed before removal began, so run '{ToolPackage.Command} delete-worktree remains --force' to finish deleting it.",
            failed.Outcome.Message);
        Assert.Equal([".git"], Directory.EnumerateFileSystemEntries(path).Select(Path.GetFileName));
        Assert.True(Directory.Exists(gitDirectory));

        await harness.RunGitAsync(path, ["checkout", "--", "."], cancellationToken);

        Assert.True(File.Exists(Path.Combine(path, "README.md")));

        var deleted = await harness.WorktreeService.DeleteAsync(temp.Path, "remains", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(deleted.Succeeded, deleted.Outcome.Message);
        Assert.False(Directory.Exists(path));
    }

    /// <summary>
    /// A file the harness cannot delete - another program's, or one Windows will not let go of - stops the removal with
    /// git never run: the worktree's .git file and git's record of it stay, the failure says what Windows said, that some
    /// files may be gone, that it is still a worktree, the checkout that puts them back and the --force that finishes it.
    /// </summary>
    [Fact]
    public async Task AFileThatCannotBeDeleted_StopsTheRemovalBeforeGit_LeavingAWorktreeGitStillKnows()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "stuck");
        var gitDirectory = await GitDirectoryAsync(harness, path);
        var git = new InterceptingGitClient(harness.GitClient);
        var fileSystem = new EmptiedPartWay(harness.FileSystem, "README.md", HeldReason);

        // A change being discarded, which the emptying stops before reaching: some files gone, others not.
        File.WriteAllText(Path.Combine(path, "notes.txt"), "never committed");

        var failed = await Service(harness, git, fileSystem).DeleteAsync(
            temp.Path, "stuck", force: false, deleteEvidence: false, discardUncommitted: true, cancellationToken: cancellationToken);

        // A file another program holds is a file failure the harness met, said in its own code, never the wrapped command's.
        Assert.Equal(HarnessExit.FileFailed, failed.Outcome.ExitCode);
        Assert.Equal(
            $"Worktree 'stuck' was not deleted whole: {HeldReason.TrimEnd('.')}; git was not run. Some of its files may already be gone, and its .git "
            + $"file and git's record of it are still there, so it is still a worktree: 'git -C {path} checkout -- .' puts back the files its index "
            + $"holds. Close whatever holds its files open; every check passed before removal began, so run '{ToolPackage.Command} delete-worktree "
            + "stuck --force' to finish deleting it.",
            failed.Outcome.Message);
        Assert.DoesNotContain(git.Runs, run => run.Arguments is ["worktree", "remove", ..]);
        Assert.False(File.Exists(Path.Combine(path, "README.md")));
        Assert.True(File.Exists(Path.Combine(path, "notes.txt")));
        Assert.True(File.Exists(Path.Combine(path, ".git")));
        Assert.True(Directory.Exists(gitDirectory));
        Assert.Equal([".git"], fileSystem.Kept);

        await harness.RunGitAsync(path, ["checkout", "--", "."], cancellationToken);

        Assert.True(File.Exists(Path.Combine(path, "README.md")));
    }

    /// <summary>
    /// A place the walk cannot see past met as the removal empties the worktree stops it as a file failure does, git never
    /// run, and ends 13 naming the place - never as nothing done - with what is left and the --force that finishes it said.
    /// </summary>
    [Fact]
    public async Task AnUntoldPlaceMetAsTheWorktreeIsEmptied_EndsRefusedNamingIt_WithTheForceThatFinishesIt()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "stuck");
        var git = new InterceptingGitClient(harness.GitClient);
        var fileSystem = new UntoldOn(harness.FileSystem, nameof(IFileSystem.EmptyDirectory), path);

        var failed = await Service(harness, git, fileSystem).DeleteAsync(
            temp.Path, "stuck", force: false, deleteEvidence: false, discardUncommitted: true, cancellationToken: cancellationToken);

        Assert.Equal(HarnessExit.Refused, failed.Outcome.ExitCode);
        Assert.StartsWith(
            $"Worktree 'stuck' was not deleted whole: {KnownCauses.Refusal(Assert.Single(fileSystem.Raised)).Message.TrimEnd('.')}; git was not run. ",
            failed.Outcome.Message,
            StringComparison.Ordinal);
        Assert.EndsWith($"run '{ToolPackage.Command} delete-worktree stuck --force' to finish deleting it.", failed.Outcome.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(git.Runs, run => run.Arguments is ["worktree", "remove", ..]);
        Assert.True(File.Exists(Path.Combine(path, ".git")));
    }

    /// <summary>
    /// A copy inside a directory whose taking away a place the walk cannot see past stops part way is said as every copy left
    /// is, the place carried beside the lines for the caller to say - never only inside a line - and every other copy inside
    /// is still taken away.
    /// </summary>
    [Fact]
    public async Task ACopyWhoseTakingAwayAnUntoldPlaceStops_IsSaidLeft_ThePlaceCarriedBesideTheLines_TheRestTakenAway()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var below = Path.Combine(temp.Path, "run");
        var stuck = Path.Combine(below, "stuck");
        var other = Path.Combine(below, "other");
        await harness.RunGitAsync(temp.Path, ["worktree", "add", "--detach", stuck], cancellationToken);
        await harness.RunGitAsync(temp.Path, ["worktree", "add", "--detach", other], cancellationToken);
        var fileSystem = new UntoldOn(harness.FileSystem, nameof(IFileSystem.DeleteDirectory), stuck);

        var copies = await Service(harness, GitLeaving(harness, "stuck"), fileSystem).RemoveCopiesUnderAsync(temp.Path, below);

        var raised = Assert.Single(fileSystem.Raised);
        Assert.Same(raised, copies.Untold);
        var line = Assert.Single(copies.Lines);
        Assert.StartsWith("the copy '", line, StringComparison.Ordinal);
        Assert.Contains(KnownCauses.Refusal(raised).Message.TrimEnd('.'), line, StringComparison.Ordinal);
        Assert.True(Directory.Exists(stuck));
        Assert.False(Directory.Exists(other));
    }

    /// <summary>
    /// Of two copies inside a directory, the first whose taking away a place the walk cannot see past stops part way and the
    /// next one a plain file failure leaves, the first place goes back beside the lines - never lost to the later failure,
    /// which carries none - and both copies are said left. Whichever copy is taken away first meets the place.
    /// </summary>
    [Fact]
    public async Task ThePlaceTheFirstCopysTakingAwayMet_GoesBackBesideTheLines_ThoughALaterCopyIsLeftByAFileFailure()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var below = Path.Combine(temp.Path, "run");
        await harness.RunGitAsync(temp.Path, ["worktree", "add", "--detach", Path.Combine(below, "one")], cancellationToken);
        await harness.RunGitAsync(temp.Path, ["worktree", "add", "--detach", Path.Combine(below, "two")], cancellationToken);
        var fileSystem = new UntoldFirstThenHeld(harness.FileSystem, below);
        var git = new InterceptingGitClient(harness.GitClient)
        {
            InsteadOfRun = arguments => arguments is ["worktree", "remove", .., var removed]
                ? new GitCommandResult(1, string.Empty, $"fatal: '{removed}' could not be removed")
                : null,
        };

        var copies = await Service(harness, git, fileSystem).RemoveCopiesUnderAsync(temp.Path, below);

        Assert.Same(Assert.Single(fileSystem.Raised), copies.Untold);
        Assert.Equal(2, copies.Lines.Count);
        Assert.All(copies.Lines, line => Assert.StartsWith("the copy '", line, StringComparison.Ordinal));
    }

    /// <summary>
    /// The real file system, save that deleting a directory inside <paramref name="below"/> raises: for the first directory
    /// asked, that where it leads cannot be told past the place above it (<see cref="UntoldPathException"/>); for any other,
    /// that it is held open (<see cref="IOException"/>) - whichever order the copies are taken away in.
    /// </summary>
    private sealed class UntoldFirstThenHeld(IFileSystem inner, string below) : PassThroughFileSystem(inner)
    {
        private readonly string _below = Path.TrimEndingDirectorySeparator(Path.GetFullPath(below));
        private string? _first;

        /// <summary>Each place raised, in order.</summary>
        public List<UntoldPathException> Raised { get; } = [];

        public override void DeleteDirectory(string path)
        {
            var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

            if (PathContainment.IsStrictlyInside(_below, full, StringComparison.OrdinalIgnoreCase))
            {
                _first ??= full;

                if (string.Equals(_first, full, StringComparison.Ordinal))
                {
                    var untold = new UntoldPathException(path, _below, UntoldPast.Why);
                    Raised.Add(untold);
                    throw untold;
                }

                throw new IOException("The process cannot access the file because it is being used by another process.");
            }

            base.DeleteDirectory(path);
        }
    }

    /// <summary>
    /// A copy of what names no commit of the repository is refused (13), the same however often it is asked; one git does
    /// not make of a commit that is there is git's not answering (16), marked so, for whoever tries again.
    /// </summary>
    [Fact]
    public async Task ACopyOfWhatNamesNoCommit_IsRefused_AndOneGitDoesNotMake_IsGitsNotAnswering()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = Path.Combine(temp.Path, "copies", "one");
        var none = new string('1', 40);

        var refused = await harness.WorktreeService.CreateCopyAsync(temp.Path, path, none, cancellationToken);

        Assert.Equal(
            (HarnessExit.Refused, false, $"'{none}' names no commit of the repository, so no copy of it was made at '{path}'."),
            (refused.Outcome.ExitCode, refused.Outcome.GitFailed, refused.Outcome.Message));

        // A file where git keeps the refs that keep a copy's commit alive: it can write none.
        temp.WriteFile(".git/refs/harness", "in the way");
        var unmade = await harness.WorktreeService.CreateCopyAsync(temp.Path, path, "HEAD", cancellationToken);

        Assert.Equal((HarnessExit.FileFailed, true), (unmade.Outcome.ExitCode, unmade.Outcome.GitFailed));
        Assert.True(KnownCauses.RefusalOf(unmade.Outcome, "said otherwise").GitFailed);
    }

    /// <summary>
    /// A copy made where an earlier attempt left one, whose taking away a place the walk cannot see past stops part way, is
    /// refused (13) naming the place, the place carried on - never a failure (20) that a run reads as its own step failing.
    /// </summary>
    [Fact]
    public async Task ACopyMadeOverALeftoverWhoseTakingAwayAnUntoldPlaceStops_IsRefusedNamingIt_CarryingThePlace()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = Path.Combine(temp.Path, "copies", "left");
        await harness.RunGitAsync(temp.Path, ["worktree", "add", "--detach", path], cancellationToken);
        var fileSystem = new UntoldOn(harness.FileSystem, nameof(IFileSystem.DeleteDirectory), path);

        var made = await Service(harness, GitLeaving(harness, "left"), fileSystem).CreateCopyAsync(temp.Path, path, "HEAD", cancellationToken);

        var raised = Assert.Single(fileSystem.Raised);
        Assert.Equal(HarnessExit.Refused, made.Outcome.ExitCode);
        Assert.Same(raised, made.Outcome.Untold);
        Assert.StartsWith("The copy of commit ", made.Outcome.Message, StringComparison.Ordinal);
        Assert.Contains(
            $"was not made: the copy an earlier attempt left there could not be taken away: Could not finish deleting '{path}'; part of it may already be gone: "
            + KnownCauses.Refusal(raised).Message,
            made.Outcome.Message,
            StringComparison.Ordinal);
        Assert.True(Directory.Exists(path));
    }

    /// <summary>
    /// The real git client, save that its removal of a worktree named <paramref name="named"/> fails and leaves its directory,
    /// as git leaves one it cannot treat as a worktree, for the harness to delete itself.
    /// </summary>
    private static InterceptingGitClient GitLeaving(HarnessFactory harness, string named)
        => new(harness.GitClient)
        {
            InsteadOfRun = arguments => arguments is ["worktree", "remove", .., var removed]
                && string.Equals(Path.GetFileName(Path.TrimEndingDirectorySeparator(removed)), named, StringComparison.Ordinal)
                    ? new GitCommandResult(1, string.Empty, $"fatal: '{removed}' could not be removed")
                    : null,
        };

    /// <summary>
    /// On Windows, a worktree holding a path past 260 characters - a build's, deep in an ignored directory - is deleted
    /// whole by a checked delete, where git's own removal used to stop at that path with its .git file and its record
    /// already gone ("Filename too long").
    /// </summary>
    [Fact]
    public async Task AWorktreeHoldingAPathPast260Characters_IsDeletedWhole()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows limits a path to 260 characters where nothing asks for more.");

        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await IgnoreAsync(harness, temp, "build/");
        var path = await CreateAsync(harness, temp, "deep");
        var deep = Path.Combine(path, "build");

        while (deep.Length <= 300)
        {
            deep = Path.Combine(deep, "a-directory-a-build-makes-deep-in-its-tree");
        }

        Directory.CreateDirectory(deep);
        var file = Path.Combine(deep, "an-object-file-past-the-limit.obj");
        File.WriteAllText(file, "made by a build");
        Assert.True(file.Length > 260, $"'{file}' is only {file.Length} characters.");

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "deep", force: false, deleteEvidence: false, cancellationToken: cancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        Assert.False(Directory.Exists(path));
        Assert.Single((await harness.GitClient.ListWorktreesAsync(temp.Path, cancellationToken)).Placed);
    }

    [Fact]
    public async Task ARemovalStillRunningAsItIsInterrupted_GoesOnToItsEnd()
    {
        // Past its point of no return a deletion stopped part way would be a worktree nobody can check again: git is given
        // no token the interruption cancels, and the deletion ends whole.
        using var temp = new TempDirectory();
        using var interruption = new CancellationTokenSource();
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "hung");
        var stopped = false;
        var git = new InterceptingGitClient(harness.GitClient)
        {
            BeforeRun = arguments =>
            {
                if (arguments is ["worktree", "remove", ..])
                {
                    interruption.Cancel();
                }
            },
            RunInstead = async (arguments, token) =>
            {
                if (arguments is not ["worktree", "remove", ..])
                {
                    return null;
                }

                // A git still at work well past the interruption, which nothing stops.
                stopped = token.CanBeCanceled;
                await Task.Delay(TimeSpan.FromSeconds(1), CancellationToken.None);

                return null;
            },
        };
        var service = new WorktreeService(harness.ContextLoader, git, harness.FileSystem, harness.PathBudget, harness.Platform, harness.Output, harness.HostCopies, harness.LocalTransport, harness.RunLock, harness.ProcessContext);

        var outcome = await service.DeleteAsync(temp.Path, "hung", force: false, deleteEvidence: false, cancellationToken: interruption.Token);

        Assert.False(stopped, "git was given a token the interruption could cancel.");
        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        Assert.False(Directory.Exists(path));
        Assert.Contains("delete-worktree hung --force", harness.StandardError.ToString(), StringComparison.Ordinal);
        Assert.Single((await harness.GitClient.ListWorktreesAsync(temp.Path, TestContext.Current.CancellationToken)).Placed);
    }

    [Fact]
    public async Task ALinkLoopInTheWorktreesPath_FailsWithAClearReason()
    {
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);
        var worktrees = Path.GetDirectoryName(HarnessFactory.WorktreePath(temp.Path, "any"))!;
        var loop = Path.Combine(Path.GetDirectoryName(worktrees)!, "loop");
        harness.FileSystem.DeleteDirectory(worktrees);

        // Each link leads to the other. A junction is made to a directory that exists, so the loop
        // is closed only once both links are there.
        Directory.CreateDirectory(loop);
        TestLinks.DirectoryLink(worktrees, loop);
        Directory.Delete(loop);
        TestLinks.DirectoryLink(loop, worktrees);

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "looped", force: false, deleteEvidence: false, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.FileFailed, outcome.Outcome.ExitCode);
        Assert.StartsWith("Could not follow the links in the worktree's path", outcome.Outcome.Message, StringComparison.Ordinal);
        Assert.Contains("Nothing was deleted", outcome.Outcome.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnInterruptedForcedRemoval_GoesOnToItsEnd()
    {
        // A forced deletion is past its point of no return as it begins, and an interruption meeting it is said, the
        // deletion going on to its end - never claiming any check passed, since a forced one made none.
        using var temp = new TempDirectory();
        using var interruption = new CancellationTokenSource();
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "forced");

        // Without its .git file git leaves the directory, so the stop finds part of it gone.
        File.Delete(Path.Combine(path, ".git"));
        var git = new InterceptingGitClient(harness.GitClient)
        {
            BeforeRun = arguments =>
            {
                if (arguments is ["worktree", "remove", ..])
                {
                    interruption.Cancel();
                }
            },
            RunInstead = async (arguments, token) =>
            {
                if (arguments is not ["worktree", "remove", ..])
                {
                    return null;
                }

                await Task.Delay(TimeSpan.FromSeconds(1), CancellationToken.None);
                return null;
            },
        };
        var service = new WorktreeService(harness.ContextLoader, git, harness.FileSystem, harness.PathBudget, harness.Platform, harness.Output, harness.HostCopies, harness.LocalTransport, harness.RunLock, harness.ProcessContext);

        var outcome = await service.DeleteAsync(temp.Path, "forced", force: true, deleteEvidence: false, cancellationToken: interruption.Token);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        Assert.False(Directory.Exists(path));
        Assert.DoesNotContain("Every check passed", harness.StandardError.ToString(), StringComparison.Ordinal);
        Assert.Contains("delete-worktree forced --force", harness.StandardError.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AStopWhileTheRecordIsVerified_ReportsTheDeletionAsDone()
    {
        // Verification deletes nothing. Stopping it would report a deletion that finished as one
        // left half done, and the rerun it advises would answer that there is no such worktree.
        using var temp = new TempDirectory();
        using var interruption = new CancellationTokenSource();
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "verified");

        // Without its .git file git cannot name the record's directory, so git's records are asked.
        File.Delete(Path.Combine(path, ".git"));
        var removals = 0;
        var git = new InterceptingGitClient(harness.GitClient)
        {
            AfterRun = (arguments, result) =>
            {
                if (arguments is ["worktree", "remove", ..] && ++removals == 2)
                {
                    // The interruption arrives once the record is cleared, just before verification.
                    interruption.Cancel();
                }

                return result;
            },
        };
        var service = new WorktreeService(harness.ContextLoader, git, harness.FileSystem, harness.PathBudget, harness.Platform, harness.Output, harness.HostCopies, harness.LocalTransport, harness.RunLock, harness.ProcessContext);

        var outcome = await service.DeleteAsync(temp.Path, "verified", force: true, deleteEvidence: false, cancellationToken: interruption.Token);

        // The warning proves the interruption was delivered, so verification ran with it already arrived rather than
        // before it.
        Assert.Contains("is past its point of no return and goes on to its end", harness.StandardError.ToString(), StringComparison.Ordinal);
        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        Assert.False(Directory.Exists(path));
        Assert.Single((await harness.GitClient.ListWorktreesAsync(temp.Path, TestContext.Current.CancellationToken)).Placed);
    }

    /// <summary>
    /// A worktree holding a submodule whose repository is in its work tree, put in its index at a commit its superproject
    /// does not record, is deleted with --discard-uncommitted: that change is waived by its path, as git's status gives it,
    /// so the look just before its files go - which status spells by the path alone - finds nothing new, where it used to
    /// refuse every time, saying it changed since it was checked, with the flag that was given named as the remedy.
    /// </summary>
    [Fact]
    public async Task AnInTreeSubmoduleBeingDiscarded_IsToldByItsPath_SoTheSecondLookLetsItThrough()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "insub");
        var sub = Directory.CreateDirectory(Path.Combine(path, "sub")).FullName;
        await harness.InitializeGitRepositoryAsync(sub, cancellationToken);
        File.WriteAllText(Path.Combine(sub, "f.txt"), "f\n");
        await harness.CommitAllAsync(sub, "inside", cancellationToken);

        // Tagged, so its repository holds no commit found nowhere else: the change is all that would be lost.
        await harness.RunGitAsync(sub, ["tag", "kept"], cancellationToken);
        var commit = (await harness.RunGitAsync(sub, ["rev-parse", "HEAD"], cancellationToken)).StandardOutput.Trim();
        await harness.RunGitAsync(path, ["update-index", "--add", "--cacheinfo", $"160000,{commit},sub"], cancellationToken);

        var outcome = await harness.WorktreeService.DeleteAsync(
            temp.Path, "insub", force: false, deleteEvidence: false, discardUncommitted: true, cancellationToken: cancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        Assert.Equal(
            [
                path,
                "discarded 1 uncommitted change(s): sub (a submodule whose repository is not among its superproject's modules, so its work "
                    + "tree is never looked into)",
            ],
            outcome.Outcome.Details);
        Assert.False(Directory.Exists(path));
        Assert.Single((await harness.GitClient.ListWorktreesAsync(temp.Path, cancellationToken)).Placed);
    }

    /// <summary>
    /// A checked removal interrupted as its files go, once its directory junctions went as links, goes on to its end -
    /// the emptying given no token the interruption cancels - and says those junctions were removed first, as links:
    /// nothing puts a junction back, so a reader told only that the worktree went would never learn the link to a shared
    /// cache is gone.
    /// </summary>
    [Fact]
    public async Task ARemovalInterruptedAsItsFilesGo_GoesOnToItsEnd_AndSaysTheJunctionsThatWentBeforeIt()
    {
        using var temp = new TempDirectory();
        using var interruption = new CancellationTokenSource();
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "joined");
        var cache = Path.Combine(path, "node_modules");
        var fileSystem = new InterruptedAsItEmpties(harness.FileSystem, interruption, [cache]);
        var service = new WorktreeService(harness.ContextLoader, harness.GitClient, fileSystem, harness.PathBudget, harness.Platform, harness.Output, harness.HostCopies, harness.Local(fileSystem), harness.RunLock, harness.ProcessContext);

        var outcome = await service.DeleteAsync(temp.Path, "joined", force: false, deleteEvidence: false, cancellationToken: interruption.Token);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        Assert.Equal([false], fileSystem.Cancellable);
        Assert.False(Directory.Exists(path));
        Assert.Contains($"removed 1 directory junction(s) first, as links, never what they lead to: {cache}", outcome.Outcome.Details ?? []);
    }

    /// <summary>
    /// The real file system, except that removing the junctions under a directory answers <paramref name="junctions"/>, as
    /// though each went as a link, and that emptying a directory is interrupted as it begins, as Ctrl+C meeting the
    /// deletion between two entries is - noting whether the token it was given is one an interruption could cancel.
    /// </summary>
    private sealed class InterruptedAsItEmpties(IFileSystem inner, CancellationTokenSource interruption, IReadOnlyList<string> junctions) : PassThroughFileSystem(inner)
    {
        private readonly List<bool> _cancellable = [];

        /// <summary>Whether each emptying was given a token that can be cancelled, in order.</summary>
        public IReadOnlyList<bool> Cancellable => _cancellable;

        public override IReadOnlyList<string> RemoveJunctions(string path) => junctions;

        public override void EmptyDirectory(string path, IReadOnlyCollection<string> keeping, CancellationToken cancellationToken = default)
        {
            interruption.Cancel();
            _cancellable.Add(cancellationToken.CanBeCanceled);
            base.EmptyDirectory(path, keeping, cancellationToken);
        }
    }

    /// <summary>
    /// The real file system, except that what another program holds is answered by <paramref name="answer"/>, and
    /// each directory asked about is recorded.
    /// </summary>
    private sealed class HoldsAnswered(IFileSystem inner, Func<string, IReadOnlyList<HeldEntry>> answer) : PassThroughFileSystem(inner)
    {
        private readonly List<string> _askedAbout = [];

        /// <summary>Each directory it was asked about, in order.</summary>
        public IReadOnlyList<string> AskedAbout => _askedAbout;

        /// <summary>The interruption the last asking was given.</summary>
        public CancellationToken LastToken { get; private set; }

        public override IReadOnlyList<HeldEntry> FindHeld(string path, CancellationToken cancellationToken = default)
        {
            _askedAbout.Add(path);
            LastToken = cancellationToken;
            return answer(path);
        }
    }

    /// <summary>
    /// The real file system, except that emptying a directory deletes the one file <paramref name="deleted"/> in it and
    /// then fails with <paramref name="reason"/>, as one stopped by a file another program holds does; what it was asked
    /// to keep is recorded.
    /// </summary>
    private sealed class EmptiedPartWay(IFileSystem inner, string deleted, string reason) : PassThroughFileSystem(inner)
    {
        /// <summary>What the last emptying was asked to keep.</summary>
        public IReadOnlyList<string> Kept { get; private set; } = [];

        public override void EmptyDirectory(string path, IReadOnlyCollection<string> keeping, CancellationToken cancellationToken = default)
        {
            Kept = [.. keeping];
            File.Delete(Path.Combine(path, deleted));
            throw new IOException(reason);
        }
    }

    /// <summary>
    /// The real file system, except that removing the junctions under a directory is answered by
    /// <paramref name="removeJunctions"/>, and each look for what another program holds is reported to
    /// <paramref name="lookingForHolds"/> before it is answered as the real one answers.
    /// </summary>
    private sealed class JunctionsAnswered(
        IFileSystem inner,
        Func<string, IReadOnlyList<string>> removeJunctions,
        Action? lookingForHolds = null,
        Action? emptying = null) : PassThroughFileSystem(inner)
    {
        public override IReadOnlyList<string> RemoveJunctions(string path) => removeJunctions(path);

        public override void EmptyDirectory(string path, IReadOnlyCollection<string> keeping, CancellationToken cancellationToken = default)
        {
            emptying?.Invoke();
            base.EmptyDirectory(path, keeping, cancellationToken);
        }

        public override IReadOnlyList<HeldEntry> FindHeld(string path, CancellationToken cancellationToken = default)
        {
            lookingForHolds?.Invoke();
            return base.FindHeld(path, cancellationToken);
        }
    }

    /// <summary>Four entries of <paramref name="directory"/>, each held as Windows says one is.</summary>
    private static IReadOnlyList<HeldEntry> FourHeld(string directory)
        => [.. new[] { "a", "b", "c", "d" }.Select(name => new HeldEntry(Path.Combine(directory, name), HeldReason))];

    /// <summary>Makes the main checkout ignore <paramref name="pattern"/>, committed, so a worktree made from it does too.</summary>
    private static async Task IgnoreAsync(HarnessFactory harness, TempDirectory temp, string pattern)
    {
        File.AppendAllText(temp.Combine(".gitignore"), $"\n{pattern}\n");
        await harness.CommitAllAsync(temp.Path, $"ignore {pattern}", TestContext.Current.CancellationToken);
    }

    /// <summary>The git directory of the worktree at <paramref name="path"/>, which is git's record of it, as the tool spells every place git answers: the system's own way.</summary>
    private static async Task<string> GitDirectoryAsync(HarnessFactory harness, string path)
        => Path.GetFullPath((await harness.RunGitAsync(path, ["rev-parse", "--absolute-git-dir"], TestContext.Current.CancellationToken)).StandardOutput.Trim());

    /// <summary>Replaces the worktrees directory of <paramref name="temp"/> with a link to <paramref name="target"/>.</summary>
    private static async Task LinkWorktreesDirectoryAsync(HarnessFactory harness, TempDirectory temp, TempDirectory target)
    {
        var worktrees = Path.GetDirectoryName(HarnessFactory.WorktreePath(temp.Path, "any"))!;
        harness.FileSystem.DeleteDirectory(worktrees);
        TestLinks.DirectoryLink(worktrees, target.Path);
    }

    /// <summary>
    /// What a removal leaves of a plain worktree - no .git of its own - holding a submodule's .git is deleted with --force:
    /// a worktree's submodules are its own contents, never worktrees below it.
    /// </summary>
    [Fact]
    public async Task AHuskHoldingASubmodulesGit_IsDeletedWithForce()
    {
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "plain");
        Directory.CreateDirectory(Path.Combine(path, "vendor"));
        File.WriteAllText(Path.Combine(path, "vendor", ".git"), "gitdir: ../.git/modules/vendor\n");
        File.Delete(Path.Combine(path, ".git"));

        var outcome = await harness.WorktreeService.DeleteAsync(temp.Path, "plain", force: true, deleteEvidence: false, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        Assert.False(Directory.Exists(path));
    }

    /// <summary>A directory under the worktrees root that cannot be looked in is said, and the worktrees git records are still listed.</summary>
    [Fact]
    public async Task ADirectoryUnderTheRootThatCannotBeLookedIn_IsSaid_AndTheRestListed()
    {
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);
        await CreateAsync(harness, temp, "real");
        var odd = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(HarnessFactory.WorktreePath(temp.Path, "real"))!, "odd")).FullName;
        var service = Service(harness, harness.GitClient, new UnlistableFileSystem(harness.FileSystem, odd));

        var listed = await service.ListAsync(temp.Path, TestContext.Current.CancellationToken);

        Assert.Equal("real", Assert.Single(listed).Name);
        Assert.Contains($"'odd' under the worktrees root, '{odd}', could not be looked in", harness.StandardError.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A directory under the worktrees root that is closed whole - whether it holds a .git of its own cannot be looked at
    /// either - is said once with its name and why, nothing below it listed, and the rest listed; and so is a closed
    /// directory below an orchestrator's, the orchestrator's other worktrees listed. The root closed still ends the command.
    /// Red where the failed look ends the listing, and where it is read as a .git that is there.
    /// </summary>
    [Fact]
    public async Task ADirectoryThatCannotBeToldToHoldAGit_IsSaid_AndTheRestListed()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await CreateAsync(harness, temp, "real");
        Assert.True((await harness.WorktreeService.CreateAtAsync(temp.Path, WorktreeAddress.Nested("o1", "api"), token)).Succeeded);
        var root = Path.GetDirectoryName(HarnessFactory.WorktreePath(temp.Path, "real"))!;
        var odd = Directory.CreateDirectory(Path.Combine(root, "odd")).FullName;
        var below = Directory.CreateDirectory(Path.Combine(root, "o1", "x")).FullName;
        var closed = new UnlookedAt(
            new UnlookedAt(new UnlistableFileSystem(harness.FileSystem, odd), Path.Combine(odd, ".git")),
            Path.Combine(below, ".git"));

        var listed = await Service(harness, harness.GitClient, closed).ListAsync(temp.Path, token);

        Assert.Equal(["o1/api", "real"], listed.Select(worktree => worktree.Name));
        Assert.Equal(
            [
                $"list-worktree: WARN - 'o1/x' is not listed: '{below}' could not be looked in: {UnlookedAt.Why}.",
                $"list-worktree: WARN - 'odd' is not listed, nor any worktree below it: '{odd}' could not be looked in: {UnlookedAt.Why}.",
            ],
            harness.StandardError.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r')).Order(StringComparer.Ordinal));

        var ended = await Assert.ThrowsAsync<HarnessException>(
            () => Service(harness, harness.GitClient, new UnlistableFileSystem(harness.FileSystem, root)).ListAsync(temp.Path, token));

        Assert.Equal(HarnessExit.FileFailed, ended.ExitCode);
        Assert.StartsWith($"the worktrees root, '{root}', could not be looked in: ", ended.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A directory under the worktrees root that is itself a link past a place that cannot be looked in is said once with its
    /// name and the place, and the rest listed; and so is one below an orchestrator's. Red where only a look that failed is
    /// that directory's own, and the place ends the listing.
    /// </summary>
    [Fact]
    public async Task ADirectoryWhoseOwnLinkLeadsPastAPlace_IsSaid_AndTheRestListed()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await CreateAsync(harness, temp, "real");
        Assert.True((await harness.WorktreeService.CreateAtAsync(temp.Path, WorktreeAddress.Nested("o1", "api"), token)).Succeeded);
        var root = Path.GetDirectoryName(HarnessFactory.WorktreePath(temp.Path, "real"))!;
        var odd = Directory.CreateDirectory(Path.Combine(root, "odd")).FullName;
        var below = Directory.CreateDirectory(Path.Combine(root, "o1", "x")).FullName;
        var past = new LinkToUntold(harness.FileSystem, odd, temp.Combine("closed"));
        var both = new LinkToUntold(past, below, temp.Combine("shut"));

        var listed = await Service(harness, harness.GitClient, both).ListAsync(temp.Path, token);

        Assert.Equal(["o1/api", "real"], listed.Select(worktree => worktree.Name));
        Assert.Equal(
            [
                $"list-worktree: WARN - 'o1/x' is not listed: {ReportText.Sentence(KnownCauses.Refusal(both.Raised(below)).Message)}",
                $"list-worktree: WARN - 'odd' is not listed, nor any worktree below it: {ReportText.Sentence(KnownCauses.Refusal(past.Raised(odd)).Message)}",
            ],
            harness.StandardError.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r')).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A directory whose own <c>.git</c> holds a configuration none git reads is said with its name, the file and why, and the
    /// rest listed, its orchestrator's others among them: it is that directory's alone, though it ends in the code git failing
    /// does - and git failing at a directory still ends the listing in that code, and one whose output can no longer be read
    /// ends it as itself. Red where the code tells the two, and where a failure being a file's takes it for the directory's.
    /// </summary>
    [Fact]
    public async Task ADirectoryWhoseConfigurationDoesNotRead_IsSaid_AndTheRestListed_WhereGitFailingEndsTheListing()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await CreateAsync(harness, temp, "real");
        Assert.True((await harness.WorktreeService.CreateAtAsync(temp.Path, WorktreeAddress.Nested("o1", "api"), token)).Succeeded);
        var below = Path.Combine(Path.GetDirectoryName(HarnessFactory.WorktreePath(temp.Path, "real"))!, "o1", "x");
        var configuration = Path.Combine(below, ".git", "config");
        Directory.CreateDirectory(Path.GetDirectoryName(configuration)!);
        await File.WriteAllTextAsync(configuration, "[harness]\n\tagent = \"o1/x\n", token);

        var listed = await harness.WorktreeService.ListAsync(temp.Path, token);

        Assert.Equal(["o1/api", "real"], listed.Select(worktree => worktree.Name));
        Assert.Equal(
            [$"list-worktree: WARN - 'o1/x' is not listed: The configuration of the repository at '{below}' could not be read: '{configuration}' is none git reads: a value's quote is not closed on its line."],
            harness.StandardError.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r')));

        // Read, the mark is this checkout's, and what the directory borrows is git's to say, which fails.
        var main = (await harness.GitClient.GetMainWorktreeAsync(temp.Path, token))!.Path.Replace("\\", "\\\\", StringComparison.Ordinal);
        await File.WriteAllTextAsync(configuration, $"[harness]\n\tmainCheckout = \"{main}\"\n\tagent = \"o1/x\"\n", token);
        var failing = new InterceptingGitClient(harness.GitClient)
        {
            InsteadOfRunIn = (_, arguments) => arguments.Contains("count-objects", StringComparer.Ordinal) ? new GitCommandResult(128, string.Empty, "fatal: no answer") : null,
        };

        var ended = await Assert.ThrowsAsync<HarnessException>(() => Service(harness, failing, harness.FileSystem).ListAsync(temp.Path, token));

        Assert.Equal((HarnessExit.FileFailed, false), (ended.ExitCode, ended.OneDirectorys));
        Assert.StartsWith("Which objects the repository at '", ended.Message, StringComparison.Ordinal);

        // A git whose output can no longer be read is git failing too, though a file's failure: it ends the listing as itself.
        var unread = new ChildOutputUnreadException("git", new IOException("The pipe has been ended."), uncontained: null);
        var unreadable = new InterceptingGitClient(harness.GitClient)
        {
            InsteadOfRunIn = (_, arguments) => arguments.Contains("count-objects", StringComparer.Ordinal) ? throw unread : null,
        };

        Assert.Same(unread, await Assert.ThrowsAsync<ChildOutputUnreadException>(() => Service(harness, unreadable, harness.FileSystem).ListAsync(temp.Path, token)));
    }

    /// <summary>
    /// A file where a worktree gone by hand would be is no worktree and is never cleared round: deleting the worktree is
    /// refused (13) for what stands there, --force or not, git's record of the worktree and the file as they were. Red where
    /// --force passes it over (WorktreeService.RefuseNoDirectory).
    /// </summary>
    /// <param name="force">Whether the deletion is forced.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatStandsAtAGoneWorktreesPathAndIsNoDirectory_RefusesItsDeletion_ForcedOrNot(bool force)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var path = await CreateAsync(harness, temp, "gone");
        var record = (await harness.GitClient.GetLocationAsync(path, token))!.GitDirectory;
        harness.FileSystem.DeleteDirectory(path);
        File.WriteAllText(path, "nobody's\n");

        var refused = await harness.WorktreeService.DeleteAsync(temp.Path, "gone", force, deleteEvidence: false, cancellationToken: token);

        Assert.Equal(
            (HarnessExit.Refused, $"Worktree 'gone' was not deleted, --force or not: '{path}' is a file, where the worktree would be, "
                + "and it is nothing the harness made. Nothing was written or removed: move it away, then delete the worktree again."),
            (refused.Outcome.ExitCode, refused.Outcome.Message));
        Assert.Equal(("nobody's\n", true), (File.ReadAllText(path), Directory.Exists(record)));
    }

    /// <summary>
    /// A link at a worktree's name is never the worktree it leads to: deleting that name is refused (13), saying where it
    /// leads, and forced removes the link alone - the other worktree's uncommitted work, its files and git's record of it
    /// all as they were; one that leads to nothing the same, git's own record of the name left. A junction and a symbolic link
    /// alike on Windows. Red where git is given the link's path, which deletes the other worktree
    /// (WorktreeService.DeletionAsync).
    /// </summary>
    /// <param name="force">Whether the deletion is forced.</param>
    /// <param name="symbolic">Whether the link is a symbolic one on Windows too, where it is a junction else.</param>
    /// <param name="dead">Whether what it leads to is gone.</param>
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    public async Task ALinkAtAWorktreesName_IsRefused_AndForcedGoesAlone_WhatItLeadsToAsItWas(bool force, bool symbolic, bool dead)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var (other, record) = await WithWorkAsync(harness, temp);
        var gone = await CreateAsync(harness, temp, "wt");
        var goneRecord = await GitDirectoryAsync(harness, gone);
        harness.FileSystem.DeleteDirectory(gone);
        var target = dead ? Directory.CreateDirectory(temp.Combine("led-to")).FullName : other;
        Link(gone, target, symbolic);

        if (dead)
        {
            Directory.Delete(target);
        }

        var leads = harness.FileSystem.ResolveLinks(gone);

        var deleted = await harness.WorktreeService.DeleteAsync(temp.Path, "wt", force, deleteEvidence: false, cancellationToken: token);

        Assert.Equal(
            force
                ? (HarnessExit.Success, $"removed the link at '{gone}', where worktree 'wt' would be, and nothing it led to")
                : (HarnessExit.Refused, $"Worktree 'wt' was not deleted: '{gone}' is a link to '{leads}', and nothing a link leads to is deleted as the worktree of its name. "
                    + $"Nothing was removed; '{ToolPackage.Command} delete-worktree wt --force' removes the link alone."),
            (deleted.Outcome.ExitCode, deleted.Outcome.Message));
        Assert.Equal(
            force ? [$"what git or a host may still keep of a worktree 'wt' is left: '{ToolPackage.Command} delete-worktree wt' deals with it"] : Array.Empty<string>(),
            deleted.Outcome.Details ?? []);
        Assert.Equal(force ? PathKind.None : PathKind.Link, harness.FileSystem.KindAtName(gone));
        Assert.Equal(("a week of work\n", true, true), (File.ReadAllText(Path.Combine(other, "work.txt")), Directory.Exists(record), Directory.Exists(goneRecord)));
        Assert.True(File.Exists(Path.Combine(other, ".git")), "the other worktree is git's still");

        if (!force)
        {
            TestLinks.RemoveDirectoryLink(gone);
        }
    }

    /// <summary>
    /// A link at the directory of an orchestrator's agents' worktrees makes none of what it leads to theirs: deleting one
    /// through it is refused (13), forced or not, naming the link and where it leads, as is making one, and the link alone goes
    /// as the name given is its own - the other orchestrator's agent's uncommitted work, its files and git's record of it as
    /// they were - by the one rule of which link stands on a worktree's way, which the architecture names. Red where the last
    /// name alone is asked (WorktreeInspector.LinkOnTheWayTo). Making one by a name the link's end holds names the link too,
    /// never says that one already exists, as the link is asked before what stands at the name, which is looked at through it
    /// (red where the name is asked first, WorktreeService's MakeAtAsync).
    /// </summary>
    /// <param name="force">Whether the deletion is forced.</param>
    /// <param name="symbolic">Whether the link is a symbolic one on Windows too, where it is a junction else.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ALinkAboveAWorktreesName_RefusesItsDeletion_ForcedOrNot_WhatItLeadsToAsItWas(bool force, bool symbolic)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var root = Path.GetDirectoryName(HarnessFactory.WorktreePath(temp.Path, "o1"))!;
        var group = Path.Combine(root, "o1");
        var (other, record) = await WithWorkAsync(harness, temp, Path.Combine(root, "o2", "a7"));
        Link(group, Path.GetDirectoryName(other)!, symbolic);
        var leads = harness.FileSystem.ResolveLinks(group);

        var deleted = await harness.WorktreeService.DeleteAsync(temp.Path, "o1/a7", force, deleteEvidence: false, cancellationToken: token);

        Assert.Equal(
            (HarnessExit.Refused, $"Worktree 'o1/a7' was not deleted, --force or not: '{group}', the directory it would be in, is a link to '{leads}', and nothing reached through a link is "
                + $"deleted as the worktree of its name. Nothing was removed; '{ToolPackage.Command} delete-worktree o1 --force' removes that link alone."),
            (deleted.Outcome.ExitCode, deleted.Outcome.Message));
        AssertAsItWas();

        var made = await harness.WorktreeService.CreateAtAsync(temp.Path, WorktreeAddress.Nested("o1", "a8"), token);

        Assert.Equal(
            (HarnessExit.Refused, $"A worktree named 'o1/a8' cannot be made: '{group}' is a link to '{leads}', and no worktree is made through a link. Remove the link, or name the orchestrator otherwise."),
            (made.Outcome.ExitCode, made.Outcome.Message));

        var over = await harness.WorktreeService.CreateAtAsync(temp.Path, WorktreeAddress.Nested("o1", "a7"), token);

        Assert.Equal(
            (HarnessExit.Refused, $"A worktree named 'o1/a7' cannot be made: '{group}' is a link to '{leads}', and no worktree is made through a link. Remove the link, or name the orchestrator otherwise."),
            (over.Outcome.ExitCode, over.Outcome.Message));
        AssertAsItWas();

        var unlinked = await harness.WorktreeService.DeleteAsync(temp.Path, "o1", force: true, deleteEvidence: false, cancellationToken: token);

        Assert.True(unlinked.Succeeded, unlinked.Outcome.Message);
        Assert.Equal(PathKind.None, harness.FileSystem.KindAtName(group));
        AssertAsItWas();
        Assert.Contains(
            Prose.Words(
                "Every name of the address is asked, by the one rule of which link stands on a worktree's way, above it or at its name "
                + $"(`{nameof(WorktreeInspector)}.{nameof(WorktreeInspector.LinkOnTheWayTo)}`), which create-worktree, delete-worktree, every verb on an agent "
                + "(`AgentWorktrees.StandingAsync`) and every step of a run (`AgentWorktrees.WorkedIn`) read:"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);

        void AssertAsItWas() => Assert.Equal(
            ("a week of work\n", true, true),
            (File.ReadAllText(Path.Combine(other, "work.txt")), File.Exists(Path.Combine(other, ".git")), Directory.Exists(record)));
    }

    /// <summary>
    /// A link on the way to a copy's place, below the orchestrators' directory, makes nothing it leads to a copy: git's record
    /// there is none, and moving, making and taking away each change nothing, naming the link and where it leads - the
    /// worktree behind it with its uncommitted work as it was. Red where the last name alone is asked
    /// (WorktreeService.StoppedByALinkAbove).
    /// </summary>
    /// <param name="symbolic">Whether the link is a symbolic one on Windows too, where it is a junction else.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALinkAboveACopysPlace_RefusesEveryWorkOnIt_WhatItLeadsToAsItWas(bool symbolic)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var root = new HarnessLayout(temp.Path, temp.Path).OrchestratorsDirectory;
        var (other, record) = await WithWorkAsync(harness, temp, Path.Combine(root, "o2", "temp", "rerun"));
        var head = await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", token) ?? throw new InvalidOperationException("the repository has no commit");
        var link = Path.Combine(root, "o1");
        var copy = Path.Combine(link, "temp", "rerun");
        Link(link, Path.Combine(root, "o2"), symbolic);
        var why = $"'{link}', on the way to it, is a link to '{harness.FileSystem.ResolveLinks(link)}', and no copy is made, moved or taken away through a link. Nothing was changed; remove the link, then run again.";

        var moved = await harness.WorktreeService.MoveCopyAsync(temp.Path, copy, head, token);
        var made = await harness.WorktreeService.CreateCopyAsync(temp.Path, copy, head, token);
        var removed = await harness.WorktreeService.RemoveCopyAsync(temp.Path, copy);

        Assert.Null(await harness.WorktreeService.FindCopyAsync(temp.Path, copy, token));
        Assert.Equal(
            [
                (HarnessExit.Refused, $"The copy at '{copy}' was not moved to commit {ReportText.Commit(head)}: {why}"),
                (HarnessExit.Refused, $"The copy of commit {ReportText.Commit(head)} at '{copy}' was not made: {why}"),
                (HarnessExit.Refused, $"The copy at '{copy}' was not taken away: {why}"),
            ],
            new[] { moved, made, removed }.Select(outcome => (outcome.Outcome.ExitCode, outcome.Outcome.Message)));
        Assert.Equal(
            ("a week of work\n", true, true),
            (File.ReadAllText(Path.Combine(other, "work.txt")), File.Exists(Path.Combine(other, ".git")), Directory.Exists(record)));
        TestLinks.RemoveDirectoryLink(link);
    }

    /// <summary>
    /// A link at the place of a copy of a commit is no copy, whatever worktree it leads to: git's record there is none, nothing
    /// is checked out through it, and making the copy, or taking it away, removes the link as itself - the worktree it led to
    /// with its uncommitted work as it was each time. Red where git is given the link's path (WorktreeService.UnlinkedAt,
    /// MovedCopyAsync, FindCopyAsync).
    /// </summary>
    /// <param name="symbolic">Whether the link is a symbolic one on Windows too, where it is a junction else.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALinkAtACopysPlace_IsNoCopy_AndGoesAsItself_WhatItLeadsToAsItWas(bool symbolic)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var (other, record) = await WithWorkAsync(harness, temp);
        var head = await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", token) ?? throw new InvalidOperationException("the repository has no commit");
        var copy = temp.Combine("copies", "made");
        Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
        Link(copy, other, symbolic);

        Assert.Null(await harness.WorktreeService.FindCopyAsync(temp.Path, copy, token));

        var moved = await harness.WorktreeService.MoveCopyAsync(temp.Path, copy, head, token);

        Assert.Equal(
            $"git was not asked to move the copy at '{copy}' to commit {ReportText.Commit(head)}: a link stands there, and nothing it leads to is the copy's.",
            moved.Outcome.Message);
        Assert.Equal((false, PathKind.Link), (moved.Succeeded, harness.FileSystem.KindAtName(copy)));
        AssertAsItWas();

        var made = await harness.WorktreeService.CreateCopyAsync(temp.Path, copy, head, token);

        Assert.True(made.Succeeded, made.Outcome.Message);
        Assert.Equal((PathKind.Directory, false), (harness.FileSystem.KindAtName(copy), File.Exists(Path.Combine(copy, "work.txt"))));
        AssertAsItWas();

        Assert.True((await harness.WorktreeService.RemoveCopyAsync(temp.Path, copy)).Succeeded);
        Link(copy, other, symbolic);

        var removed = await harness.WorktreeService.RemoveCopyAsync(temp.Path, copy);

        Assert.True(removed.Succeeded, removed.Outcome.Message);
        Assert.Equal(PathKind.None, harness.FileSystem.KindAtName(copy));
        AssertAsItWas();

        void AssertAsItWas() => Assert.Equal(
            ("a week of work\n", true, true),
            (File.ReadAllText(Path.Combine(other, "work.txt")), File.Exists(Path.Combine(other, ".git")), Directory.Exists(record)));
    }

    /// <summary>One of git's linked worktrees, at <paramref name="at"/> or named 'other', with a file git was never told of, and the directory git keeps its record of it in.</summary>
    private static async Task<(string Path, string Record)> WithWorkAsync(HarnessFactory harness, TempDirectory temp, string? at = null)
    {
        if (at is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(at)!);
            await harness.RunGitAsync(temp.Path, ["worktree", "add", "--quiet", "--detach", at], TestContext.Current.CancellationToken);
        }

        var other = at ?? await CreateAsync(harness, temp, "other");
        File.WriteAllText(Path.Combine(other, "work.txt"), "a week of work\n");

        return (other, await GitDirectoryAsync(harness, other));
    }

    /// <summary>Makes a link to a directory: a symbolic one, or a junction on Windows.</summary>
    private static void Link(string link, string target, bool symbolic)
    {
        if (symbolic)
        {
            TestLinks.OrSkip(() => Directory.CreateSymbolicLink(link, target));
        }
        else
        {
            TestLinks.DirectoryLink(link, target);
        }
    }

    /// <summary>
    /// A deletion that left copies on hosts is one to wait out only where each of them is held and nothing else is left: beside
    /// one that cannot be told, or a claim giving the locks back left, waiting ends nothing, so its cause is none - a holder
    /// still said to hold a copy. Red where one held copy decides for all, or the claim left is passed over
    /// (WorktreeService.AndItsHostCopiesAsync).
    /// </summary>
    /// <param name="beside">What is left beside a copy a sweep holds.</param>
    /// <param name="cause">What the deletion is typed as refused for.</param>
    [Theory]
    [InlineData("another held", OutcomeCause.LockHeld)]
    [InlineData("one untold", OutcomeCause.None)]
    [InlineData("a claim", OutcomeCause.None)]
    public async Task ADeletionThatLeftCopiesOnHosts_IsAWait_OnlyWhereEachIsHeldAndNothingElseIsLeft(string beside, OutcomeCause cause)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await CreateAsync(harness, temp, "kept");
        CopyLeft[] left = [CopyLeft.Held, .. beside == "another held" ? [CopyLeft.Held] : beside == "one untold" ? [CopyLeft.Untold] : Array.Empty<CopyLeft>()];
        var copies = Substitute.For<IHostCopyRemover>();
        _ = copies
            .RemoveAsync(Arg.Any<HarnessContext>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<HarnessConfig?>(), Arg.Any<RemovalRecords>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new HostCopyRemoval([.. left.Select((_, index) => $"ssh h{index}: its copy stays")], left, Interrupted: false, [])
            {
                ClaimLeft = beside == "a claim" ? new HarnessException(HarnessExit.Refused, "A claim was left.") : null,
            }));

        var deleted = await harness.Worktrees(harness.FileSystem, hostCopies: copies).DeleteAsync(temp.Path, "kept", force: false, deleteEvidence: false, cancellationToken: token);

        Assert.Equal((HarnessExit.Refused, cause), (deleted.Outcome.ExitCode, deleted.Outcome.Cause));
    }

    internal static WorktreeService Service(HarnessFactory harness, IGitClient git, IFileSystem? fileSystem = null)
        => new(harness.ContextLoader, git, fileSystem ?? harness.FileSystem, harness.PathBudget, harness.Platform, harness.Output, harness.HostCopies, harness.Local(fileSystem ?? harness.FileSystem), harness.RunLock, harness.ProcessContext);

    private static async Task<HarnessFactory> PrepareAsync(TempDirectory temp)
    {
        var harness = new HarnessFactory();

        await harness.InitializeHarnessAsync(
            temp.Path,
            TestContext.Current.CancellationToken,
            new HarnessConfig { Worktrees = Relaxed });

        return harness;
    }

    private static async Task<string> CreateAsync(HarnessFactory harness, TempDirectory temp, string name)
    {
        var outcome = await harness.WorktreeService.CreateAsync(
            temp.Path, name, useRandomName: false, TestContext.Current.CancellationToken);

        Assert.True(outcome.Succeeded, outcome.Outcome.Message);
        return HarnessFactory.WorktreePath(temp.Path, name);
    }

}

/// <summary>The real file system, except that a directory cannot be deleted, as while another program holds a file in it open.</summary>
internal sealed class UndeletableFileSystem(IFileSystem inner) : PassThroughFileSystem(inner)
{
    public override void DeleteDirectory(string path)
        => throw new IOException("The process cannot access the file because it is being used by another process.");
}

/// <summary>
/// The real git client, with hooks a test uses to interrupt a command at a chosen moment, to change
/// what git answers, and to see what git was asked and whether that call could still be cancelled.
/// </summary>
internal sealed class InterceptingGitClient(IGitClient inner) : IGitClient
{
    /// <summary>Itself, so what a test hooks sees every git.</summary>
    public IGitClient FetchingNothing => this;

    private readonly List<(string[] Arguments, bool Cancellable)> _runs = [];
    private readonly List<(string[] Arguments, IReadOnlyDictionary<string, string>? Values)> _remoteRuns = [];

    /// <summary>Runs at the start of every call.</summary>
    public Action? BeforeEveryCall { get; init; }

    /// <summary>What each question of whether git goes by a file's own execute bit is answered, whatever this machine keeps; git's own answer where null.</summary>
    public bool? Trusts { get; init; }

    /// <summary>Runs before each status question that lists untracked files one by one, with the directory it asks about.</summary>
    public Action<string>? BeforeReadStatus { get; init; }

    /// <summary>Runs before each question of what a work tree changes since a commit, with the directory and the commit.</summary>
    public Action<string, string>? BeforeListChangedSince { get; init; }

    /// <summary>Told the repository whose commits no ref reaches are asked for, before git is.</summary>
    public Action<string>? BeforeListBeyondEveryRef { get; init; }

    /// <summary>Runs before each question of what git would store for a tree's files, with the paths asked for.</summary>
    public Action<IReadOnlyList<string>>? BeforeListStagedIds { get; init; }

    /// <summary>Runs before each question of which paths git ignores, with the paths asked about.</summary>
    public Action<IReadOnlyList<string>>? BeforeFindIgnored { get; init; }

    /// <summary>Runs before each listing of a whole index, with the directory it asks about and the repository in it whose index it is.</summary>
    public Action<string, NestedRepository?>? BeforeListIndex { get; init; }

    /// <summary>Runs before each question of where a repository's index is, with the directory it asks about.</summary>
    public Action<string>? BeforeGetIndexFile { get; init; }

    /// <summary>
    /// Runs before each question asked of a repository by a directory of it or its git directory - whether it is one, where
    /// it is, its root, its status, what a reference names, its commits or its stash - with that directory.
    /// </summary>
    public Action<string>? BeforeAskingOf { get; init; }

    /// <summary>Runs before each read of blobs' bytes, with the objects asked for.</summary>
    public Action<IReadOnlyList<string>>? BeforeReadBlobs { get; init; }

    /// <summary>What a read of blobs' bytes answers instead, given the objects asked for and what git read; null keeps git's answer.</summary>
    public Func<IReadOnlyList<string>, IReadOnlyList<byte[]?>, IReadOnlyList<byte[]?>?>? AfterReadBlobs { get; init; }

    /// <summary>What a read of blobs' sizes answers instead, given the objects asked for and what git read.</summary>
    public Func<IReadOnlyList<string>, IReadOnlyList<long?>, IReadOnlyList<long?>>? AfterReadBlobSizes { get; init; }

    /// <summary>Asked before each blob is written to a file of its own, with the blob: a failure to raise instead, or <see langword="null"/> to write it.</summary>
    public Func<string, HarnessException?>? UnpackFailure { get; init; }

    /// <summary>Runs before each arbitrary git command, with its arguments.</summary>
    public Action<IReadOnlyList<string>>? BeforeRun { get; init; }

    /// <summary>An answer to give instead of running a command, or <see langword="null"/> to run it.</summary>
    public Func<IReadOnlyList<string>, GitCommandResult?>? InsteadOfRun { get; init; }

    /// <summary>
    /// Asked before each arbitrary git command with the directory it runs in and its arguments, before
    /// <see cref="InsteadOfRun"/>: an answer to give instead of running it, or <see langword="null"/> to go on.
    /// </summary>
    public Func<string, IReadOnlyList<string>, GitCommandResult?>? InsteadOfRunIn { get; init; }

    /// <summary>What git answers where it started in a directory taken away before it could read it.</summary>
    public const string LostItsDirectory = "fatal: Unable to read current working directory: No such file or directory";

    /// <summary>
    /// The real git client, save that the first command naming <paramref name="asked"/> run in <paramref name="tree"/> finds
    /// it taken away, as a deletion running meanwhile takes it: the tree is deleted, and then git is asked in it - which the
    /// process runner cannot start in a directory that is gone - or, where <paramref name="started"/>, git answers as one
    /// that started in it and could not read it (<see cref="LostItsDirectory"/>).
    /// </summary>
    /// <param name="inner">The real client.</param>
    /// <param name="fileSystem">Deletes the tree.</param>
    /// <param name="tree">The tree taken away.</param>
    /// <param name="asked">An argument of the command it is taken away at: <c>config</c> as its mark is read, <c>count-objects</c> as what it borrows is.</param>
    /// <param name="started">Whether git had started in it when it went.</param>
    public static InterceptingGitClient TakingAway(IGitClient inner, IFileSystem fileSystem, string tree, string asked, bool started)
        => new(inner)
        {
            InsteadOfRunIn = (directory, arguments) =>
            {
                if (!arguments.Contains(asked, StringComparer.Ordinal)
                    || !string.Equals(Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(tree).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)
                    || !Directory.Exists(tree))
                {
                    return null;
                }

                fileSystem.DeleteDirectory(tree);
                return started ? new GitCommandResult(128, string.Empty, LostItsDirectory) : null;
            },
        };

    /// <summary>Replaces the result of each arbitrary git command once it has run.</summary>
    public Func<IReadOnlyList<string>, GitCommandResult, GitCommandResult>? AfterRun { get; init; }

    /// <summary>Whether calls reach git with their cancellation taken away.</summary>
    public bool IgnoreCancellation { get; init; }

    /// <summary>A failure a worktree listing throws instead of asking git: every listing, one given with the main worktree among them, or each <see cref="ListWorktreesFailsWhen"/> picks.</summary>
    public HarnessException? ListWorktreesFailure { get; init; }

    /// <summary>Whether a listing throws <see cref="ListWorktreesFailure"/>, asked at each; every one does where it is not given.</summary>
    public Func<bool>? ListWorktreesFailsWhen { get; init; }

    /// <summary>Replaces what git said decides each path, once it has said it, given the directory asked in.</summary>
    public Func<string, IReadOnlyList<IgnoreDecision>, IReadOnlyList<IgnoreDecision>>? AfterExplainIgnored { get; init; }

    /// <summary>A failure moving HEAD and the index throws instead of asking git, as a git stopped part way would.</summary>
    public HarnessException? ResetFailure { get; init; }

    /// <summary>A failure asking what a commit holds at paths throws instead of asking git, as a git that cannot look would.</summary>
    public HarnessException? ListEntriesFailure { get; init; }

    /// <summary>A failure asking where two histories part throws instead of asking git, as a git that cannot look would.</summary>
    public HarnessException? MergeBaseFailure { get; init; }

    /// <summary>Runs before each checkout of paths at a commit, with the paths it asks git to write.</summary>
    public Action<IReadOnlyList<string>>? BeforeCheckOut { get; init; }

    /// <summary>Runs as each checkout of paths at a commit has ended, told the paths it wrote.</summary>
    public Action<IReadOnlyList<string>>? AfterCheckOut { get; init; }

    /// <summary>
    /// A path a checkout of paths cannot write: asked for it among others, git writes the others, then fails naming it, as
    /// one that cannot remove a file another program holds open does.
    /// </summary>
    public string? CheckOutStopsAt { get; set; }

    /// <summary>Runs before each listing of the names two commits hold differently, with the two commits.</summary>
    public Action<string, string>? BeforeListChangedBetween { get; init; }

    /// <summary>Whether resolving a reference, given the directory and the reference, fails as a git that cannot look would.</summary>
    public Func<string, string, bool>? ResolveCommitFails { get; init; }

    /// <summary>
    /// A failure reading bytes as a checkout of a path writes them throws instead of asking git, given the path and the
    /// bytes: a filter that fails on them, for one; null asks git.
    /// </summary>
    public Func<string, byte[], HarnessException?>? CheckOutFailure { get; init; }

    /// <summary>
    /// A failure checking a blob out to a file as a checkout of a path writes it throws instead of asking git, given the
    /// path and the blob: a filter that fails on it, for one; null asks git.
    /// </summary>
    public Func<string, string, HarnessException?>? CheckedOutFailure { get; init; }

    public Task<int> CountRepositoryCommitsAsync(
        string gitDirectory,
        IReadOnlyList<string> revisions,
        CancellationToken cancellationToken = default,
        IReadOnlyList<string>? kept = null)
        => Call(() => inner.CountRepositoryCommitsAsync(Asking(gitDirectory), revisions, Token(cancellationToken), kept));

    public Task<int> CountCommittedHereAsync(
        string gitDirectory,
        IReadOnlyList<string> revisions,
        CancellationToken cancellationToken = default,
        IReadOnlyList<string>? kept = null)
        => Call(() => inner.CountCommittedHereAsync(Asking(gitDirectory), revisions, Token(cancellationToken), kept));

    public Task<IReadOnlyList<GitTouch>> CountTouchesAsync(
        string directory,
        string? from,
        string to,
        IReadOnlyList<string> paths,
        StringComparison comparison,
        CancellationToken cancellationToken = default)
        => Call(() => inner.CountTouchesAsync(directory, from, to, paths, comparison, Token(cancellationToken)));

    public Task<bool> HasStashAsync(string gitDirectory, CancellationToken cancellationToken = default)
        => Call(() => inner.HasStashAsync(Asking(gitDirectory), Token(cancellationToken)));

    /// <summary>Every arbitrary git command, and whether its call could still be cancelled.</summary>
    public IReadOnlyList<(string[] Arguments, bool Cancellable)> Runs
    {
        get
        {
            lock (_runs)
            {
                return [.. _runs];
            }
        }
    }

    public bool IsInstalled() => inner.IsInstalled();

    /// <summary><paramref name="directory"/>, told to <see cref="BeforeAskingOf"/> first.</summary>
    private string Asking(string directory)
    {
        BeforeAskingOf?.Invoke(directory);

        return directory;
    }

    public Task<bool> IsRepositoryAsync(string directory, CancellationToken cancellationToken = default)
        => Call(() => inner.IsRepositoryAsync(Asking(directory), Token(cancellationToken)));

    public Task<string?> GetRepositoryRootAsync(string directory, CancellationToken cancellationToken = default)
        => Call(() => inner.GetRepositoryRootAsync(Asking(directory), Token(cancellationToken)));

    public Task<(string Root, string Prefix)?> GetRepositoryRootAndPrefixAsync(string directory, CancellationToken cancellationToken = default)
        => Call(() => inner.GetRepositoryRootAndPrefixAsync(Asking(directory), Token(cancellationToken)));

    /// <summary>A failure asking for the top of the work tree at a directory throws instead of asking git, given the directory; null asks git.</summary>
    public Func<string, HarnessException?>? WorkTreeTopFailure { get; init; }

    public Task<string?> GetWorkTreeTopAsync(string directory, CancellationToken cancellationToken = default)
        => WorkTreeTopFailure?.Invoke(directory) is { } failure
            ? Task.FromException<string?>(failure)
            : Call(() => inner.GetWorkTreeTopAsync(Asking(directory), Token(cancellationToken)));

    public Task<GitWorktree?> GetMainWorktreeAsync(string directory, CancellationToken cancellationToken = default)
        => Call(() => inner.GetMainWorktreeAsync(directory, Token(cancellationToken)));

    public Task<(GitWorktree Main, GitWorktreeList Listed)?> GetMainWorktreeAsync(string directory, string top, CancellationToken cancellationToken = default)
        => ListWorktreesFailure is { } failure && (ListWorktreesFailsWhen?.Invoke() ?? true)
            ? Task.FromException<(GitWorktree Main, GitWorktreeList Listed)?>(failure)
            : Call(() => inner.GetMainWorktreeAsync(directory, top, Token(cancellationToken)));

    public Task<bool> IsDirtyAsync(string directory, CancellationToken cancellationToken = default)
        => Call(() => inner.IsDirtyAsync(Asking(directory), Token(cancellationToken)));

    public Task<IReadOnlyList<GitStatusEntry>> GetStatusAsync(string directory, CancellationToken cancellationToken = default)
        => Call(() => inner.GetStatusAsync(Asking(directory), Token(cancellationToken)));

    public Task<IReadOnlyList<GitStatusEntry>> GetStatusAsync(string directory, IReadOnlyList<string> leftOut, CancellationToken cancellationToken = default)
        => Call(() => inner.GetStatusAsync(Asking(directory), leftOut, Token(cancellationToken)));

    public Task<bool> IgnoresCaseAsync(string directory, CancellationToken cancellationToken = default)
        => Call(() => inner.IgnoresCaseAsync(directory, Token(cancellationToken)));

    public Task<IReadOnlySet<string>> IndexedInAnotherCaseAsync(string directory, IReadOnlyCollection<string> untracked, CancellationToken cancellationToken = default)
        => Call(() => inner.IndexedInAnotherCaseAsync(directory, untracked, Token(cancellationToken)));

    public Task<IReadOnlyList<GitStatusEntry>> ReadStatusAsync(string directory, CancellationToken cancellationToken = default)
        => Call(() =>
        {
            BeforeReadStatus?.Invoke(directory);
            return inner.ReadStatusAsync(Asking(directory), Token(cancellationToken));
        });

    public Task<IReadOnlyList<GitStatusEntry>> ReadStatusAsync(string directory, IReadOnlyList<string> leftOut, CancellationToken cancellationToken = default)
        => Call(() =>
        {
            BeforeReadStatus?.Invoke(directory);
            return inner.ReadStatusAsync(Asking(directory), leftOut, Token(cancellationToken));
        });

    public Task<IReadOnlySet<string>> ListChangedSinceAsync(string directory, string commit, CancellationToken cancellationToken = default)
        => Call(() =>
        {
            BeforeListChangedSince?.Invoke(directory, commit);
            return inner.ListChangedSinceAsync(directory, commit, Token(cancellationToken));
        });

    public Task<IReadOnlyList<GitName>> ListNamesChangedSinceAsync(string directory, string commit, CancellationToken cancellationToken = default)
        => Call(() => inner.ListNamesChangedSinceAsync(directory, commit, Token(cancellationToken)));

    public Task<IReadOnlyList<GitName>> ListMarkedNamesChangedAsync(string directory, CancellationToken cancellationToken = default)
        => Call(() => inner.ListMarkedNamesChangedAsync(directory, Token(cancellationToken)));

    public Task<IReadOnlyList<GitName>> ListNamesChangedBetweenAsync(string directory, string from, string to, CancellationToken cancellationToken = default)
        => Call(() =>
        {
            BeforeListChangedBetween?.Invoke(from, to);
            return inner.ListNamesChangedBetweenAsync(directory, from, to, Token(cancellationToken));
        });

    public Task<IReadOnlyDictionary<string, GitHeld>> HeldAtAsync(string directory, string commit, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
        => Call(() => inner.HeldAtAsync(directory, commit, paths, Token(cancellationToken)));

    public Task<IReadOnlyDictionary<string, GitEntry>> ListEntriesAtAsync(string directory, string commit, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
        => ListEntriesFailure is { } failure
            ? Task.FromException<IReadOnlyDictionary<string, GitEntry>>(failure)
            : Call(() => inner.ListEntriesAtAsync(directory, commit, paths, Token(cancellationToken)));

    public Task<GitPathHistory> ListHeldInHistoryAsync(string directory, string tip, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
        => Call(() => inner.ListHeldInHistoryAsync(directory, tip, paths, Token(cancellationToken)));

    public Task<IReadOnlyList<GitCommitParents>> ListBeyondEveryRefAsync(string directory, IReadOnlyList<string> tips, IReadOnlyList<string> kept, CancellationToken cancellationToken = default)
        => Call(() =>
        {
            BeforeListBeyondEveryRef?.Invoke(directory);
            return inner.ListBeyondEveryRefAsync(directory, tips, kept, Token(cancellationToken));
        });

    public Task<IReadOnlyList<IReadOnlyList<GitFilePatch>>> ListFilePatchesAsync(string directory, IReadOnlyList<(string Commit, string? Before)> changes, CancellationToken cancellationToken = default)
        => Call(() => inner.ListFilePatchesAsync(directory, changes, Token(cancellationToken)));

    public Task<IReadOnlySet<string>> ListPatchesAsync(string directory, string tip, IReadOnlyList<string> leftOut, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
        => Call(() => inner.ListPatchesAsync(directory, tip, leftOut, paths, Token(cancellationToken)));

    public Task<IReadOnlyList<GitRename>> ListRenamesAsync(string directory, string tip, string path, CancellationToken cancellationToken = default)
        => Call(() => inner.ListRenamesAsync(directory, tip, path, Token(cancellationToken)));

    public Task<IReadOnlyList<string>> ListStagedIdsAsync(string directory, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
    {
        BeforeListStagedIds?.Invoke(paths);
        return Call(() => inner.ListStagedIdsAsync(directory, paths, Token(cancellationToken)));
    }

    public Task<IReadOnlyList<byte[]>> ReadStagedAsync(string directory, string path, IReadOnlyList<GitContent> contents, CancellationToken cancellationToken = default)
        => Call(() => inner.ReadStagedAsync(directory, path, contents, Token(cancellationToken)));

    public Task<byte[]> ReadCheckedOutAsync(string directory, string path, byte[] staged, CancellationToken cancellationToken = default)
        => CheckOutFailure?.Invoke(path, staged) is { } failure
            ? Task.FromException<byte[]>(failure)
            : Call(() => inner.ReadCheckedOutAsync(directory, path, staged, Token(cancellationToken)));

    public Task<GitTextMerge> MergeAsync(string directory, string path, IReadOnlyList<GitContent> versions, GitMergeNames names, CancellationToken cancellationToken = default, Func<CharacterSet?>? said = null)
        => Call(() => inner.MergeAsync(directory, path, versions, names, Token(cancellationToken), said));

    public Task<T> CheckedOutAsync<T>(string directory, string path, string blob, bool executable, Func<string, Task<T>> use, CancellationToken cancellationToken = default)
        => CheckedOutFailure?.Invoke(path, blob) is { } failure
            ? Task.FromException<T>(failure)
            : Call(() => inner.CheckedOutAsync(directory, path, blob, executable, use, Token(cancellationToken)));

    public Task<T> CheckedOutTogetherAsync<T>(
        string directory,
        IReadOnlyList<(string Path, string Blob)> files,
        Func<string, IReadOnlyDictionary<string, string>, Task<T>> use,
        CancellationToken cancellationToken = default)
        => files.Select(file => CheckedOutFailure?.Invoke(file.Path, file.Blob)).FirstOrDefault(met => met is not null) is { } failure
            ? Task.FromException<T>(failure)
            : Call(() => inner.CheckedOutTogetherAsync(directory, files, use, Token(cancellationToken)));

    public Task<T> UnpackedAsync<T>(string directory, string blob, Func<string, Task<T>> use, CancellationToken cancellationToken = default)
        => UnpackFailure?.Invoke(blob) is { } failure
            ? Task.FromException<T>(failure)
            : Call(() => inner.UnpackedAsync(directory, blob, use, Token(cancellationToken)));

    public async Task<IReadOnlyList<byte[]?>> ReadBlobsAsync(string directory, IReadOnlyList<string> objects, CancellationToken cancellationToken = default)
    {
        BeforeReadBlobs?.Invoke(objects);
        var read = await Call(() => inner.ReadBlobsAsync(directory, objects, Token(cancellationToken)));

        return AfterReadBlobs?.Invoke(objects, read) ?? read;
    }

    public async Task<IReadOnlyList<long?>> ReadBlobSizesAsync(string directory, IReadOnlyList<string> objects, CancellationToken cancellationToken = default)
    {
        var read = await Call(() => inner.ReadBlobSizesAsync(directory, objects, Token(cancellationToken)));
        return AfterReadBlobSizes?.Invoke(objects, read) ?? read;
    }

    public Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> ReadAttributesAsync(
        string directory,
        IReadOnlyList<string> attributes,
        IReadOnlyList<string> paths,
        string? unread = null,
        CancellationToken cancellationToken = default)
        => Call(() => inner.ReadAttributesAsync(directory, attributes, paths, unread, Token(cancellationToken)));

    public Task<GitWorktreeList> ListWorktreesAsync(string directory, CancellationToken cancellationToken = default)
        => ListWorktreesFailure is { } failure && (ListWorktreesFailsWhen?.Invoke() ?? true)
            ? Task.FromException<GitWorktreeList>(failure)
            : Call(() => inner.ListWorktreesAsync(directory, Token(cancellationToken)));

    /// <summary>A failure asking where a directory is to git throws instead of asking it, given the directory; null asks git.</summary>
    public Func<string, HarnessException?>? LocationFailure { get; init; }

    public Task<GitLocation?> GetLocationAsync(string directory, CancellationToken cancellationToken = default)
        => Call(() => (LocationFailure?.Invoke(directory) ?? CopyFailure?.Invoke(nameof(GetLocationAsync))) is { } failure
            ? Task.FromException<GitLocation?>(failure)
            : inner.GetLocationAsync(Asking(directory), Token(cancellationToken)));

    public Task<IReadOnlyList<GitIndexEntry>> ListIndexAsync(string directory, CancellationToken cancellationToken = default, NestedRepository? nested = null)
    {
        BeforeListIndex?.Invoke(directory, nested);

        return Call(() => inner.ListIndexAsync(directory, Token(cancellationToken), nested));
    }

    public Task<IReadOnlyList<GitIndexEntry>> ListIndexAsync(string directory, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
        => Call(() => inner.ListIndexAsync(directory, paths, Token(cancellationToken)));

    public Task<bool> TrustsExecutableAsync(string directory, CancellationToken cancellationToken = default)
        => Trusts is { } trusts ? Task.FromResult(trusts) : Call(() => inner.TrustsExecutableAsync(directory, Token(cancellationToken)));

    public Task<RecordedExecutable?> RecordedExecutableAsync(string directory, IReadOnlyList<GitIndexEntry> own, IReadOnlyCollection<string> nested, CancellationToken cancellationToken = default)
        => Call(() => inner.RecordedExecutableAsync(directory, own, nested, Token(cancellationToken)));

    public Task IndexExactlyAsync(string directory, IReadOnlyCollection<string> paths, IReadOnlySet<string> executable, CancellationToken cancellationToken = default, IReadOnlyDictionary<string, string>? submodules = null)
    {
        BeforeEveryCall?.Invoke();
        return inner.IndexExactlyAsync(directory, paths, executable, Token(cancellationToken), submodules);
    }

    public async Task CheckOutAtAsync(string directory, string commit, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
    {
        BeforeEveryCall?.Invoke();
        BeforeCheckOut?.Invoke(paths);

        if (CheckOutStopsAt is { } held && paths.Contains(held, StringComparer.Ordinal))
        {
            await inner.CheckOutAtAsync(directory, commit, [.. paths.Where(path => path != held)], Token(cancellationToken)).ConfigureAwait(false);

            throw DssHarness.Core.Git.GitFailure.Of($"git could not write what {commit} holds into '{directory}': error: unable to unlink old '{held}': Invalid argument");
        }

        await inner.CheckOutAtAsync(directory, commit, paths, Token(cancellationToken)).ConfigureAwait(false);
        AfterCheckOut?.Invoke(paths);
    }

    public Task<IReadOnlySet<string>> ListHeldAsAtAsync(string directory, string commit, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
        => Call(() => inner.ListHeldAsAtAsync(directory, commit, paths, Token(cancellationToken)));

    public Task ResetToAsync(string directory, string commit, CancellationToken cancellationToken = default)
    {
        BeforeEveryCall?.Invoke();
        return ResetFailure is { } failure ? Task.FromException(failure) : inner.ResetToAsync(directory, commit, Token(cancellationToken));
    }

    public Task<string> GetIndexFileAsync(string directory, CancellationToken cancellationToken = default)
    {
        BeforeGetIndexFile?.Invoke(directory);

        return Call(() => inner.GetIndexFileAsync(directory, Token(cancellationToken)));
    }

    public Task<string> GetGitFileAsync(string directory, string name, CancellationToken cancellationToken = default)
        => Call(() => inner.GetGitFileAsync(directory, name, Token(cancellationToken)));

    public Task<IReadOnlyList<string>> FindEditedFilesAsync(
        string directory,
        string indexCopy,
        IReadOnlyList<string> assumedUnchanged,
        IReadOnlyList<string> skipWorktree,
        CancellationToken cancellationToken = default)
        => Call(() => inner.FindEditedFilesAsync(directory, indexCopy, assumedUnchanged, skipWorktree, Token(cancellationToken)));

    public Task<string?> ResolveGitDirectoryAsync(string directory, string path, CancellationToken cancellationToken = default)
        => Call(() => inner.ResolveGitDirectoryAsync(Asking(directory), path, Token(cancellationToken)));

    public Task<int> CountCommitsAsync(
        string directory,
        IReadOnlyList<string> revisions,
        CancellationToken cancellationToken = default,
        IReadOnlyList<string>? kept = null)
        => Call(() => inner.CountCommitsAsync(Asking(directory), revisions, Token(cancellationToken), kept));

    /// <summary>A failure asking whether git ignores a path throws instead of asking git, as a git that cannot read the tree would.</summary>
    public HarnessException? IsIgnoredFailure { get; init; }

    public Task<bool> IsIgnoredAsync(string directory, string path, CancellationToken cancellationToken = default, bool asTheIndexHolds = false)
        => IsIgnoredFailure is { } failure ? throw failure : Call(() => inner.IsIgnoredAsync(directory, path, Token(cancellationToken), asTheIndexHolds));

    public Task<IReadOnlyList<IgnoreDecision>> ExplainIgnoredAsync(
        string directory,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default)
        => Call(async () =>
        {
            var decisions = await inner.ExplainIgnoredAsync(directory, paths, Token(cancellationToken));

            return AfterExplainIgnored is { } replace ? replace(directory, decisions) : decisions;
        });

    public Task<IReadOnlySet<string>> FindIgnoredAsync(string directory, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
    {
        BeforeFindIgnored?.Invoke(paths);
        return Call(() => inner.FindIgnoredAsync(directory, paths, Token(cancellationToken)));
    }

    public Task<string?> ResolveCommitAsync(string directory, string reference, CancellationToken cancellationToken = default)
        => Call(() => ResolveCommitFails?.Invoke(directory, reference) == true
            ? Task.FromException<string?>(DssHarness.Core.Git.GitFailure.Of($"git could not resolve '{reference}': fatal: unable to read index"))
            : inner.ResolveCommitAsync(Asking(directory), reference, Token(cancellationToken)));

    public Task<IReadOnlyList<string>> ParentsOfAsync(string directory, string commit, CancellationToken cancellationToken = default)
        => Call(() => inner.ParentsOfAsync(directory, commit, Token(cancellationToken)));

    public Task<IReadOnlyList<GitRef>> ListRefsAsync(string directory, CancellationToken cancellationToken = default)
        => Call(() => inner.ListRefsAsync(directory, Token(cancellationToken)));

    public Task<IReadOnlyList<string>> ListCommitsStartingAsync(string directory, string prefix, CancellationToken cancellationToken = default)
        => Call(() => inner.ListCommitsStartingAsync(directory, prefix, Token(cancellationToken)));

    public Task<string?> MergeBaseAsync(string directory, string first, IReadOnlyList<string> others, CancellationToken cancellationToken = default)
        => Call(() => MergeBaseFailure is { } failure
            ? Task.FromException<string?>(failure)
            : inner.MergeBaseAsync(directory, first, others, Token(cancellationToken)));

    public Task<IReadOnlyList<string>> ListMergeHeadsAsync(string directory, CancellationToken cancellationToken = default)
        => Call(() => inner.ListMergeHeadsAsync(directory, Token(cancellationToken)));

    public Task<(string? Branch, IReadOnlyList<string> MergeHeads)> GetBranchAndMergeHeadsAsync(string directory, CancellationToken cancellationToken = default)
        => Call(() => inner.GetBranchAndMergeHeadsAsync(directory, Token(cancellationToken)));

    public Task<string?> GetBranchAsync(string directory, CancellationToken cancellationToken = default)
        => Call(() => inner.GetBranchAsync(directory, Token(cancellationToken)));

    public Task<bool?> IsShallowAsync(string directory, CancellationToken cancellationToken = default)
        => Call(() => inner.IsShallowAsync(directory, Token(cancellationToken)));

    public Task<GitHistoryWanted> DescribeHistoryAsync(string directory, bool whole, CancellationToken cancellationToken = default, bool ofASubmodule = false)
        => Call(() => inner.DescribeHistoryAsync(directory, whole, Token(cancellationToken), ofASubmodule));

    /// <summary>What each pack made left out, in the order they were made.</summary>
    public List<string?> Packed { get; } = [];

    /// <summary>What every pack of history raises instead of being made, as git's failure to pack; <see langword="null"/> packs.</summary>
    public HarnessException? PackFailure { get; init; }

    public Task<GitHistoryPack> PackHistoryAsync(string directory, GitHistoryWanted wanted, string? leftOut, string into, CancellationToken cancellationToken = default, IReadOnlyList<string>? tagsHeld = null)
    {
        Packed.Add(leftOut);
        return PackFailure is { } failure
            ? Task.FromException<GitHistoryPack>(failure)
            : Call(() => inner.PackHistoryAsync(directory, wanted, leftOut, into, Token(cancellationToken), tagsHeld));
    }

    /// <summary>
    /// What a question of a copy's repository raises instead of asking git, as git failing there, given the question's name -
    /// where it is (<see cref="GetLocationAsync"/>), its history read (<see cref="ReadHistoryAsync"/>) or a piece of it kept
    /// (<see cref="ReceiveHistoryAsync"/>); <see langword="null"/> asks git.
    /// </summary>
    public Func<string, HarnessException?>? CopyFailure { get; init; }

    public Task<GitHistoryWanted> DescribeHistoryAsync(string directory, string? commit, bool whole, CancellationToken cancellationToken = default)
        => Call(() => inner.DescribeHistoryAsync(directory, commit, whole, Token(cancellationToken)));

    public Task<GitHistoryHeld?> ReadOwnHistoryAsync(string directory, GitHistoryWanted? wanted, CancellationToken cancellationToken = default, bool ours = false)
        => Call(() => (LocationFailure?.Invoke(directory) ?? CopyFailure?.Invoke(nameof(GetLocationAsync)) ?? CopyFailure?.Invoke(nameof(ReadHistoryAsync))) is { } failure
            ? Task.FromException<GitHistoryHeld?>(failure)
            : inner.ReadOwnHistoryAsync(Asking(directory), wanted, Token(cancellationToken), ours));

    public Task<GitHistoryHeld> ReadHistoryAsync(string directory, GitHistoryWanted? wanted, CancellationToken cancellationToken = default, bool ours = false)
        => Call(() => CopyFailure?.Invoke(nameof(ReadHistoryAsync)) is { } failure
            ? Task.FromException<GitHistoryHeld>(failure)
            : inner.ReadHistoryAsync(directory, wanted, Token(cancellationToken), ours));

    public Task ReceiveHistoryAsync(string directory, string pack, long offset, byte[] piece, CancellationToken cancellationToken = default, string? within = null)
    {
        BeforeEveryCall?.Invoke();
        return CopyFailure?.Invoke(nameof(ReceiveHistoryAsync)) is { } failure
            ? Task.FromException(failure)
            : inner.ReceiveHistoryAsync(directory, pack, offset, piece, Token(cancellationToken), within);
    }

    public Task<PiecesHeld> HeldHistoryAsync(string directory, string pack, long bytes, int pieceBytes, CancellationToken cancellationToken = default, string? within = null)
        => Call(() => inner.HeldHistoryAsync(directory, pack, bytes, pieceBytes, Token(cancellationToken), within));

    public Task<GitHeadMoved> TakeHistoryAsync(string directory, GitHistoryTaken taken, CancellationToken cancellationToken = default, string? within = null, bool ours = false)
        => Call(() => inner.TakeHistoryAsync(directory, taken, Token(cancellationToken), within, ours));

    public Task<string?> ReadFileAtCommitAsync(
        string directory,
        string commit,
        string relativePath,
        CancellationToken cancellationToken = default)
        => Call(() => inner.ReadFileAtCommitAsync(directory, commit, relativePath, Token(cancellationToken)));

    public Task<IReadOnlyDictionary<string, string?>> ReadFilesAtCommitAsync(
        string directory,
        string commit,
        IReadOnlyList<string> relativePaths,
        CancellationToken cancellationToken = default)
        => Call(() => inner.ReadFilesAtCommitAsync(directory, commit, relativePaths, Token(cancellationToken)));

    public Task<IReadOnlyList<GitName>> ListFilesAtCommitAsync(
        string directory,
        string commit,
        CancellationToken cancellationToken = default)
        => Call(() => inner.ListFilesAtCommitAsync(directory, commit, Token(cancellationToken)));

    public Task<GitCheckOutSize> SizeOfCheckOutAsync(
        string directory,
        string commit,
        CancellationToken cancellationToken = default)
        => Call(() => inner.SizeOfCheckOutAsync(directory, commit, Token(cancellationToken)));

    public Task<IReadOnlyList<GitTreeFile>> ListFilesUnderAtCommitAsync(
        string directory,
        string commit,
        string path,
        CancellationToken cancellationToken = default)
        => Call(() => inner.ListFilesUnderAtCommitAsync(directory, commit, path, Token(cancellationToken)));

    public Task ReadBlobsAtCommitAsync(
        string directory,
        string commit,
        IReadOnlyList<string> paths,
        Func<string, Stream, CancellationToken, Task> each,
        CancellationToken cancellationToken = default)
    {
        BeforeEveryCall?.Invoke();
        return inner.ReadBlobsAtCommitAsync(directory, commit, paths, each, Token(cancellationToken));
    }

    public Task LogAsync(
        string directory,
        string? from,
        string to,
        IReadOnlyList<string> paths,
        Func<GitCommitEntry, CancellationToken, Task> each,
        CancellationToken cancellationToken = default,
        Func<GitName, bool>? takes = null,
        bool anyCase = false)
    {
        BeforeEveryCall?.Invoke();
        return inner.LogAsync(directory, from, to, paths, each, Token(cancellationToken), takes, anyCase);
    }

    public Task<GitCommitEntry> ReadCommitAsync(string directory, string commit, CancellationToken cancellationToken = default)
        => Call(() => inner.ReadCommitAsync(directory, commit, Token(cancellationToken)));

    public Task<string> EmptyTreeAsync(string directory, CancellationToken cancellationToken = default)
        => Call(() => inner.EmptyTreeAsync(directory, Token(cancellationToken)));

    public Task<IReadOnlyList<GitChange>> ListChangesAsync(
        string directory,
        string from,
        string? to,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default,
        bool anyCase = false)
        => Call(() => inner.ListChangesAsync(directory, from, to, paths, Token(cancellationToken), anyCase));

    public Task DiffAsync(
        string directory,
        string from,
        string? to,
        IReadOnlyList<string> paths,
        Func<GitName, bool> shows,
        Func<string, CancellationToken, ValueTask> line,
        CancellationToken cancellationToken = default,
        Func<string, Func<CharacterSet?>?>? charsetOf = null,
        bool anyCase = false)
    {
        BeforeEveryCall?.Invoke();
        return inner.DiffAsync(directory, from, to, paths, shows, line, Token(cancellationToken), charsetOf, anyCase);
    }

    public Task DiffContentsAsync(string directory, IReadOnlyList<GitContentPair> pairs, Func<string, CancellationToken, ValueTask> line, CancellationToken cancellationToken = default, Func<string, Func<CharacterSet?>?>? charsetOf = null)
    {
        BeforeEveryCall?.Invoke();
        return inner.DiffContentsAsync(directory, pairs, line, Token(cancellationToken), charsetOf);
    }

    public Task BlameAsync(
        string directory,
        string commit,
        string path,
        long? start,
        long? end,
        Func<GitBlameLine, CancellationToken, Task> each,
        CancellationToken cancellationToken = default,
        Func<CharacterSet?>? said = null)
    {
        BeforeEveryCall?.Invoke();
        return inner.BlameAsync(directory, commit, path, start, end, each, Token(cancellationToken), said);
    }

    public Task<IReadOnlyList<GitName>> ListDirectoriesAtCommitAsync(
        string directory,
        string commit,
        CancellationToken cancellationToken = default)
        => Call(() => inner.ListDirectoriesAtCommitAsync(directory, commit, Token(cancellationToken)));

    public Task<IReadOnlyList<GitName>> ListNamesAsync(
        string directory,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken = default,
        NestedRepository? nested = null)
        => Call(() => inner.ListNamesAsync(directory, arguments, Token(cancellationToken), nested));

    public Task<IReadOnlyList<GitWorkingFile>> ListWorkingFilesAsync(string directory, CancellationToken cancellationToken = default)
        => Call(() => inner.ListWorkingFilesAsync(directory, Token(cancellationToken)));

    public Task<IReadOnlyList<GitWorkingFile>> ListWorkingFilesAsync(string directory, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
        => Call(() => inner.ListWorkingFilesAsync(directory, paths, Token(cancellationToken)));

    public Task<IReadOnlyList<string?>> HashWorkingFilesAsync(string directory, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
        => Call(() => inner.HashWorkingFilesAsync(directory, paths, Token(cancellationToken)));

    /// <summary>
    /// An answer to give once the call's own token is in hand, or <see langword="null"/> to run the
    /// command: a stand-in for a git that hangs until it is stopped.
    /// </summary>
    public Func<IReadOnlyList<string>, CancellationToken, Task<GitCommandResult?>>? RunInstead { get; init; }

    public Task<GitCommandResult> RunWithinAsync(
        string directory,
        IReadOnlyList<string> arguments,
        TimeSpan limit,
        CancellationToken cancellationToken = default)
    {
        BeforeEveryCall?.Invoke();
        return inner.RunWithinAsync(directory, arguments, limit, cancellationToken);
    }

    public Task<GitCommandResult> RunWithHooksAsync(
        string directory,
        IReadOnlyList<string> arguments,
        TimeSpan limit,
        ProcessIsolation? isolation,
        IReadOnlyDictionary<string, string>? values,
        CancellationToken cancellationToken = default,
        Action? started = null)
    {
        BeforeEveryCall?.Invoke();
        return inner.RunWithHooksAsync(directory, arguments, limit, isolation, values, cancellationToken, started);
    }

    /// <summary>Every git command that reached a remote, with the values set in its environment, in order.</summary>
    public IReadOnlyList<(string[] Arguments, IReadOnlyDictionary<string, string>? Values)> RemoteRuns
    {
        get
        {
            lock (_remoteRuns)
            {
                return [.. _remoteRuns];
            }
        }
    }

    /// <summary>Answers a command that reaches a remote instead of git, given its arguments; null asks git.</summary>
    public Func<IReadOnlyList<string>, GitCommandResult?>? InsteadOfRemote { get; init; }

    public Task<GitCommandResult> RunRemoteAsync(
        string directory,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string>? values,
        string? standardInput,
        CancellationToken cancellationToken = default)
    {
        BeforeEveryCall?.Invoke();

        lock (_remoteRuns)
        {
            _remoteRuns.Add(([.. arguments], values));
        }

        return InsteadOfRemote?.Invoke(arguments) is { } answer
            ? Task.FromResult(answer)
            : inner.RunRemoteAsync(directory, arguments, values, standardInput, cancellationToken);
    }

    public Task<GitCredential?> CredentialAsync(string directory, string url, CancellationToken cancellationToken = default)
    {
        BeforeEveryCall?.Invoke();
        return inner.CredentialAsync(directory, url, cancellationToken);
    }

    public Task<GitCommandResult> RunAsync(
        string directory,
        IReadOnlyList<string> arguments,
        bool echoOutput = false,
        CancellationToken cancellationToken = default)
        => InterceptedAsync(directory, arguments, cancellationToken, () => inner.RunAsync(directory, arguments, echoOutput, Token(cancellationToken)));

    public Task<GitCommandResult> MakeRepositoryAsync(string directory, IReadOnlyList<string> arguments, CancellationToken cancellationToken = default)
        => InterceptedAsync(directory, arguments, cancellationToken, () => inner.MakeRepositoryAsync(directory, arguments, Token(cancellationToken)));

    public void Laid(string tree, string lender) => inner.Laid(tree, lender);

    public void TakenAway(string tree) => inner.TakenAway(tree);

    public bool DeletionBegins(string tree, string mainCheckoutRoot, string address) => inner.DeletionBegins(tree, mainCheckoutRoot, address);

    public bool DeletionBegan(string tree, string mainCheckoutRoot, string address) => inner.DeletionBegan(tree, mainCheckoutRoot, address);

    /// <summary>Runs before the mirror of a tree is held alone for its removal.</summary>
    public Func<string, Task>? BeforeMirrorHeld { get; init; }

    public Task<long> MirrorWritesAsync(string tree, CancellationToken cancellationToken) => inner.MirrorWritesAsync(tree, cancellationToken);

    public async Task<(bool Written, IDisposable? Hold)> HoldMirrorAsync(string tree, long? writes, CancellationToken cancellationToken)
    {
        await (BeforeMirrorHeld?.Invoke(tree) ?? Task.CompletedTask);

        return await inner.HoldMirrorAsync(tree, writes, cancellationToken);
    }

    public Task<GitCommandResult> RunInRepositoryAsync(string gitDirectory, IReadOnlyList<string> arguments, CancellationToken cancellationToken = default)
        => InterceptedAsync(gitDirectory, arguments, cancellationToken, () => inner.RunInRepositoryAsync(gitDirectory, arguments, Token(cancellationToken)));

    /// <summary>A command of git's own words, recorded and answered as the test says, else by <paramref name="asked"/>.</summary>
    private async Task<GitCommandResult> InterceptedAsync(string directory, IReadOnlyList<string> arguments, CancellationToken cancellationToken, Func<Task<GitCommandResult>> asked)
    {
        BeforeEveryCall?.Invoke();
        BeforeRun?.Invoke(arguments);

        lock (_runs)
        {
            _runs.Add(([.. arguments], cancellationToken.CanBeCanceled));
        }

        if ((InsteadOfRunIn?.Invoke(directory, arguments) ?? InsteadOfRun?.Invoke(arguments)) is { } answer)
        {
            return answer;
        }

        if (RunInstead is not null && await RunInstead(arguments, cancellationToken) is { } scripted)
        {
            return scripted;
        }

        var result = await asked();
        return AfterRun is null ? result : AfterRun(arguments, result);
    }

    private CancellationToken Token(CancellationToken cancellationToken)
        => IgnoreCancellation ? CancellationToken.None : cancellationToken;

    private Task<T> Call<T>(Func<Task<T>> call)
    {
        BeforeEveryCall?.Invoke();
        return call();
    }
}

/// <summary>The real file system, except that one directory cannot be listed, as one this user may not read.</summary>
internal sealed class UnlistableFileSystem(IFileSystem inner, string unlistable) : PassThroughFileSystem(inner)
{
    public override IEnumerable<string> EnumerateDirectories(string path)
        => string.Equals(Path.GetFullPath(path), Path.GetFullPath(unlistable), StringComparison.OrdinalIgnoreCase)
            ? throw new UnauthorizedAccessException($"Access to the path '{path}' is denied.")
            : base.EnumerateDirectories(path);
}
