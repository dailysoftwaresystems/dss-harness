using System.Runtime.Versioning;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;
using DssHarness.Core.Worktrees;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Tests;

/// <summary>
/// The deletion of an agent's repository past its point of no return: that it began is noted where no work writes, so one cut off is finished by the next, though git reads nothing of what is left;
/// it waits for whoever has a file of the tree open, another git of the tool's above all; and whoever lists the trees passes it over.
/// </summary>
public sealed class AgentDeletionBegunTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A deletion cut off in the tree's own git directory, whose HEAD is gone, is finished by the same command again, never forced. Red where the next asks git what the directory is: 13, for ever.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADeletionCutOffInTheGitDirectory_IsFinishedByTheNext(bool byItsAgent)
    {
        using var temp = new TempDirectory();
        using var kept = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var git = Git(kit, kept);
        var worktree = await CreatedAsync(kit, git);

        await CutOffAsync(kit, git, worktree);

        Assert.False(File.Exists(Path.Combine(worktree, ".git", "HEAD")));
        Assert.Single(Directory.GetFiles(kept.Combine(MadeTrees.DirectoryName)));

        var finished = byItsAgent
            ? await Agents(kit, git, kit.Harness.FileSystem).DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token)
            : (await kit.Harness.Worktrees(kit.Harness.FileSystem, git).DeleteAsync(kit.Main, "o1/ag", force: false, deleteEvidence: false, cancellationToken: Token)).Outcome;

        Assert.True(finished.Succeeded, finished.Message);
        Assert.False(Directory.Exists(worktree));
        Assert.Empty(Directory.GetFiles(kept.Combine(MadeTrees.DirectoryName)));
    }

    /// <summary>
    /// The note lets by the very directory whose deletion began, and no other: one put at its place since is weighed as any is, and nothing of it goes. Red where the note is read by the place alone.
    /// </summary>
    [Fact]
    public async Task AnotherDirectoryAtThePlace_IsWeighedAsAny()
    {
        using var temp = new TempDirectory();
        using var kept = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var git = Git(kit, kept);
        var worktree = await CreatedAsync(kit, git);
        await CutOffAsync(kit, git, worktree);

        // Moved, never deleted: a file system may give what is made next the number of what went.
        Directory.Move(worktree, temp.Combine("aside"));
        Directory.CreateDirectory(Path.Combine(worktree, ".git"));
        var work = Path.Combine(worktree, "work.txt");
        await File.WriteAllTextAsync(work, "mine", Token);

        var refused = (await kit.Harness.Worktrees(kit.Harness.FileSystem, git).DeleteAsync(kit.Main, "o1/ag", force: false, deleteEvidence: false, cancellationToken: Token)).Outcome;

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal("mine", await File.ReadAllTextAsync(work, Token));
    }

    /// <summary>
    /// What a loss of power leaves in the middle of a deletion - files of the git directory gone, others the length they had with nothing written in them, the lock of an index never let go - is finished by the next, unforced.
    /// Red where any of it is read.
    /// </summary>
    [Fact]
    public async Task WhatALossOfPowerLeavesOfADeletion_IsFinishedByTheNext()
    {
        using var temp = new TempDirectory();
        using var kept = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var git = Git(kit, kept);
        var worktree = await CreatedAsync(kit, git);
        await CutOffAsync(kit, git, worktree);

        foreach (var name in new[] { "config", "index", "HEAD" })
        {
            await File.WriteAllBytesAsync(Path.Combine(worktree, ".git", name), new byte[64], Token);
        }

        await File.WriteAllTextAsync(Path.Combine(worktree, ".git", "index.lock"), string.Empty, Token);

        var finished = (await kit.Harness.Worktrees(kit.Harness.FileSystem, git).DeleteAsync(kit.Main, "o1/ag", force: false, deleteEvidence: false, asItsAgent: true, cancellationToken: Token)).Outcome;

        Assert.True(finished.Succeeded, finished.Message);
        Assert.False(Directory.Exists(worktree));
        Assert.Empty(Directory.GetFiles(kept.Combine(MadeTrees.DirectoryName)));
    }

    /// <summary>
    /// The note is on the disk before anything of the tree goes, and the tree's going is before the note goes: a loss of power between leaves the note wherever anything of the tree is left, on whichever volumes the two
    /// are. Red where either is left to its volume.
    /// </summary>
    [Fact]
    public async Task TheNoteIsOnTheDiskBeforeTheTreeGoes_AndTheTreesGoingBeforeTheNoteGoes()
    {
        using var temp = new TempDirectory();
        using var kept = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await CreatedAsync(kit, Git(kit, kept));
        var record = Assert.Single(Directory.GetFiles(kept.Combine(MadeTrees.DirectoryName)));
        var seen = new List<string>();
        var files = new Told(kit.Harness.FileSystem, seen, record);

        var deleted = (await kit.Harness.Worktrees(files, Git(kit, kept, files, new ToldNative(seen))).DeleteAsync(kit.Main, "o1/ag", force: false, deleteEvidence: false, asItsAgent: true, cancellationToken: Token)).Outcome;

        Assert.True(deleted.Succeeded, deleted.Message);
        Assert.Equal([$"on the disk: {MadeTrees.DirectoryName}", "the tree goes", $"on the disk: {Path.GetFileName(Path.GetDirectoryName(worktree))}", "the note goes"], seen);
    }

    /// <summary>
    /// A note not known to be on the disk stands nowhere, and nothing of the tree goes. Red where the note is left in its place.
    /// </summary>
    [Fact]
    public void ANoteThatDoesNotReachTheDisk_IsTakenBack()
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var tree = temp.Combine("tree");
        Directory.CreateDirectory(tree);
        var made = new MadeTrees(files, temp.Combine("made"), new Unsynced());
        made.Add(tree, "lender");

        var raised = Assert.Throws<HarnessException>(() => made.DeletionBegins(tree, temp.Path, "o1/ag"));

        Assert.Equal(HarnessExit.FileFailed, raised.ExitCode);
        Assert.False(made.DeletionBegan(tree, temp.Path, "o1/ag"));
        Assert.Equal("lender", made.LenderOf(tree));
    }

    /// <summary>
    /// Nothing is noted of a directory its volume does not tell from another, and a note never lets by one that is not told: its next deletion, unforced, would take away unchecked whatever was put at its place. Red where
    /// an identity nothing gives is noted as one.
    /// </summary>
    [Fact]
    public void ADirectoryNothingTellsFromAnother_IsNotedNowhere()
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var tree = temp.Combine("tree");
        Directory.CreateDirectory(tree);
        var untold = new MadeTrees(files, temp.Combine("made"), new Untold());
        untold.Add(tree, "lender");

        Assert.False(untold.DeletionBegins(tree, temp.Path, "o1/ag"));
        Assert.False(untold.DeletionBegan(tree, temp.Path, "o1/ag"));

        var told = new MadeTrees(files, temp.Combine("made"));
        Assert.True(told.DeletionBegins(tree, temp.Path, "o1/ag"));
        Assert.True(told.DeletionBegan(tree, temp.Path, "o1/ag"));
        Assert.False(untold.DeletionBegan(tree, temp.Path, "o1/ag"));
    }

    /// <summary>
    /// Whether a deletion began is refused where its record cannot be looked at, and says to run it outside an isolation that is not this tool's where that is what closed the record's folder; where the tree is what could not be
    /// looked at, it names the tree and says nothing of that folder. Red where the record's refusal leaves out what to do, or the tree's names the record.
    /// </summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void ADeletionThatCannotBeLookedAt_SaysWhichPlace_AndToRunOutsideAnothersIsolation(bool ofTheRecord, bool anothers)
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var tree = Directory.CreateDirectory(temp.Combine("tree")).FullName;
        var records = temp.Combine("made");
        var made = new MadeTrees(files, records);
        made.Add(tree, "lender");
        Assert.True(made.DeletionBegins(tree, temp.Path, "o1/ag"));

        var refused = Assert.Throws<HarnessException>(() => new MadeTrees(new Closed(files, ofTheRecord ? records : tree), records, inAnothers: () => anothers).DeletionBegan(tree, temp.Path, "o1/ag"));

        Assert.StartsWith($"Whether the deletion of the tree at '{tree}' has begun could not be told, for {(ofTheRecord ? "its record '" : "the tree could not be looked at: ")}", refused.Message, StringComparison.Ordinal);
        Assert.Equal(
            ofTheRecord && anothers,
            refused.Message.EndsWith("This process runs inside an isolation that is not this tool's, which closes the account's folder to it: run it outside that isolation.", StringComparison.Ordinal));
    }

    /// <summary>
    /// A deletion waits for another git of the tool's over the tree's mirror, nothing of the tree gone and nothing noted meanwhile. Red where the deletion takes no lock: the tree goes under that git.
    /// </summary>
    [Fact]
    public async Task ADeletion_WaitsForAGitOverTheMirror_NotedNowhereMeanwhile()
    {
        using var temp = new TempDirectory();
        using var kept = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var git = Git(kit, kept);
        var worktree = await CreatedAsync(kit, git);
        var main = (await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token)).Layout.MainCheckoutRoot;
        IDisposable? other = null;
        var waits = new TaskCompletionSource();

        // As another process's git takes it, just before the deletion does.
        var asking = new InterceptingGitClient(git)
        {
            BeforeMirrorHeld = async tree => other = (await Git(kit, kept).HoldMirrorAsync(tree, writes: null, Token)).Hold,
        };
        using var telling = Waits.TellingTo(wait =>
        {
            if (wait.Line().Contains("another git of the tool's to let go of the mirror", StringComparison.Ordinal))
            {
                _ = waits.TrySetResult();
            }
        });
        var deleting = Task.Run(() => kit.Harness.Worktrees(kit.Harness.FileSystem, asking).DeleteAsync(kit.Main, "o1/ag", force: true, deleteEvidence: false, asItsAgent: true, cancellationToken: Token), Token);

        await Task.WhenAny(waits.Task, deleting);
        Assert.NotNull(other);

        using (other)
        {
            Assert.False(deleting.IsCompleted);
            Assert.False(git.DeletionBegan(worktree, main, "o1/ag"));
            Assert.True(File.Exists(Path.Combine(worktree, ".git", "HEAD")));
        }

        var deleted = (await deleting).Outcome;

        Assert.True(deleted.Succeeded, deleted.Message);
        Assert.False(Directory.Exists(worktree));
    }

    /// <summary>
    /// A wait for the mirror that ends without it leaves the tree as it was: whole, noted nowhere, listed, and its next deletion asks every check. Red where the note is written before the wait.
    /// </summary>
    [Fact]
    public async Task AWaitForTheMirrorThatEnds_LeavesTheTreeAsItWas()
    {
        using var temp = new TempDirectory();
        using var kept = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var git = Git(kit, kept);
        var worktree = await CreatedAsync(kit, git);
        var main = (await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token)).Layout.MainCheckoutRoot;
        var asking = new InterceptingGitClient(git) { BeforeMirrorHeld = _ => throw new IOException("the lock could not be taken") };

        var ended = (await kit.Harness.Worktrees(kit.Harness.FileSystem, asking).DeleteAsync(kit.Main, "o1/ag", force: false, deleteEvidence: false, asItsAgent: true, cancellationToken: Token)).Outcome;

        Assert.False(ended.Succeeded);
        Assert.Contains("'o1/ag', an agent's repository, was not deleted: the lock could not be taken. Nothing of it was removed.", ended.Message, StringComparison.Ordinal);
        Assert.False(git.DeletionBegan(worktree, main, "o1/ag"));
        Assert.Contains("o1/ag", (await kit.Harness.Worktrees(kit.Harness.FileSystem, git).ListAsync(kit.Main, Token)).Select(listed => listed.Name));
    }

    /// <summary>
    /// A git the deletion waited for that made a commit in the tree has it looked at again: the deletion is refused for that commit, nothing gone. So with a git that met the tree below a pinned main checkout, over that one's mirror. Red where the last look is not taken again after the wait, or where the tree's own lock does not count that git.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACommitMadeInTheWaitForTheMirror_RefusesTheDeletion(bool belowAPin)
    {
        using var temp = new TempDirectory();
        using var kept = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var git = Git(kit, kept);
        var worktree = await CreatedAsync(kit, git);
        var main = (await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token)).Layout.MainCheckoutRoot;
        var holds = 0;
        var asking = new InterceptingGitClient(git)
        {
            BeforeMirrorHeld = async tree =>
            {
                if (++holds == 1)
                {
                    var committed = await Git(kit, kept, pinned: belowAPin ? main : null).RunAsync(tree, ["-c", "user.name=a", "-c", "user.email=a@example.com", "commit", "--quiet", "--allow-empty", "-m", "late"], cancellationToken: Token);
                    Assert.True(committed.Succeeded, committed.FailureMessage);
                }
            },
        };

        var refused = (await kit.Harness.Worktrees(kit.Harness.FileSystem, asking).DeleteAsync(kit.Main, "o1/ag", force: false, deleteEvidence: false, asItsAgent: true, cancellationToken: Token)).Outcome;

        Assert.Equal((HarnessExit.Refused, 1), (refused.ExitCode, holds));
        Assert.Contains("It changed since it was checked, and nothing of it was removed.", refused.Message, StringComparison.Ordinal);
        Assert.False(git.DeletionBegan(worktree, main, "o1/ag"));
        Assert.True(File.Exists(Path.Combine(worktree, ".git", "HEAD")));
    }

    /// <summary>
    /// Beside a deletion under way, a listing passes the tree over, saying so, and a command started in it is refused, its git directory still whole. Red where either takes the tree for one that stands.
    /// </summary>
    [Fact]
    public async Task BesideADeletionUnderWay_TheTreeIsListedNowhere_AndNothingIsRunFromIt()
    {
        using var temp = new TempDirectory();
        using var kept = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var git = Git(kit, kept);
        var worktree = await CreatedAsync(kit, git);
        var main = (await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token)).Layout.MainCheckoutRoot;
        Assert.Equal(main, (await new RepositoryLocator(git, kit.Harness.FileSystem).LocateAsync(worktree, Token))?.MainCheckoutRoot);
        Assert.True(git.DeletionBegins(worktree, main, "o1/ag"));

        Assert.DoesNotContain("o1/ag", (await kit.Harness.Worktrees(kit.Harness.FileSystem, git).ListAsync(kit.Main, Token)).Select(listed => listed.Name));
        Assert.Contains("'o1/ag' is not listed: its deletion has begun and is not finished. ", kit.Harness.StandardError.ToString(), StringComparison.Ordinal);
        Assert.Empty(await new AgentRepositories(git, kit.Harness.FileSystem).ListUnderAsync(main, Path.GetDirectoryName(kit.Worktrees)!, Token));

        var refused = await Assert.ThrowsAsync<HarnessException>(() => new RepositoryLocator(git, kit.Harness.FileSystem).LocateAsync(worktree, Token));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains("whose deletion has begun and is not finished, so nothing is run from here. ", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The tool's record of one tree that cannot be read ends no listing: that tree is said, and the others are listed. Red where that failure is raised as the listing's own.
    /// </summary>
    [Fact]
    public async Task ARecordOfOneTreeThatCannotBeRead_IsSaid_AndTheOthersAreListed()
    {
        using var temp = new TempDirectory();
        using var kept = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var git = Git(kit, kept);
        _ = await CreatedAsync(kit, git);
        var unread = Assert.Single(Directory.GetFiles(kept.Combine(MadeTrees.DirectoryName)));
        _ = await CreatedAsync(kit, git, "ag2");

        var listed = await kit.Harness.Worktrees(kit.Harness.FileSystem, Git(kit, kept, new Unreadable(kit.Harness.FileSystem, unread))).ListAsync(kit.Main, Token);

        Assert.Equal(["o1/ag2"], listed.Select(one => one.Name));
        Assert.Contains("'o1/ag' is not listed: ", kit.Harness.StandardError.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// An agent's repository that could not be made, whose taking back is cut off in its git directory, is said with the command that finishes it, and that command does, unforced. Red where the taking back is not noted.
    /// </summary>
    [Fact]
    public async Task ATakingBackCutOff_IsFinishedByTheDeletionItNames()
    {
        using var temp = new TempDirectory();
        using var kept = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var git = Git(kit, kept);
        var main = (await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token)).Layout.MainCheckoutRoot;
        var worktree = kit.Worktree("ag");
        Directory.CreateDirectory(Path.GetDirectoryName(worktree)!);
        var failing = new InterceptingGitClient(git)
        {
            AfterRun = (arguments, result) => arguments is ["checkout", ..] ? new GitCommandResult(1, string.Empty, "error: the checkout was stopped") : result,
        };

        // Held in the git directory, a name's last use the removal waits for or is denied by; here, a refusal no wait mends.
        var made = await new AgentRepositories(failing, new HeldThrough(kit.Harness.FileSystem, new KeepsHead())).MakeAsync(main, WorktreeAddress.Nested("o1", "ag"), worktree, Token);

        Assert.EndsWith("the disk did not answer; 'dssharness delete-worktree o1/ag' finishes it.", made.Failure!.Message, StringComparison.Ordinal);

        var finished = (await kit.Harness.Worktrees(kit.Harness.FileSystem, git).DeleteAsync(kit.Main, "o1/ag", force: false, deleteEvidence: false, asItsAgent: true, cancellationToken: Token)).Outcome;

        Assert.True(finished.Succeeded, finished.Message);
        Assert.False(Directory.Exists(worktree));
    }

    /// <summary>
    /// A listing whose question of a tree was under way as the tree's deletion began passes the tree over, whatever that question then failed by. Red where the failure ends the listing.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AListingUnderWayAsADeletionBegins_PassesTheTreeOver(bool denied)
    {
        using var temp = new TempDirectory();
        using var kept = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var git = Git(kit, kept);
        var worktree = await CreatedAsync(kit, git);
        var main = (await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token)).Layout.MainCheckoutRoot;
        var begun = false;
        var asking = new InterceptingGitClient(git)
        {
            BeforeRun = arguments =>
            {
                if (arguments.Contains("count-objects"))
                {
                    begun = git.DeletionBegins(worktree, main, "o1/ag");
                    throw denied ? new UnauthorizedAccessException("denied") : GitFailure.Of("fatal: not a git repository");
                }
            },
        };

        var listed = await kit.Harness.Worktrees(kit.Harness.FileSystem, asking).ListAsync(kit.Main, Token);

        Assert.True(begun);
        Assert.Empty(listed);
        Assert.Contains("'o1/ag' is not listed: its deletion has begun and is not finished. ", kit.Harness.StandardError.ToString(), StringComparison.Ordinal);
        Assert.Empty(await new AgentRepositories(asking, kit.Harness.FileSystem).ListUnderAsync(main, Path.GetDirectoryName(kit.Worktrees)!, Token));
    }

    /// <summary>
    /// A file of the git directory another program deletes while a third has it open, which Windows denies every open of in the words of a missing right until it is let go, is waited for. Red where that denial ends the
    /// deletion.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task AFileAnotherProgramIsDeleting_IsWaitedFor()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "a file being deleted keeps its name on Windows alone");

        using var temp = new TempDirectory();
        using var kept = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var git = Git(kit, kept);
        var worktree = await CreatedAsync(kit, git);
        var held = Path.Combine(worktree, ".git", "zz-held");
        await File.WriteAllTextAsync(held, "going", Token);
        var tried = new TaskCompletionSource();
        var files = new Tried(kit.Harness.FileSystem, tried);
        Task<WorktreeOutcome> deleting;

        await using (var opened = new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            await new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.DeleteOnClose).DisposeAsync();
            Assert.True(FileHolds.BeingDeleted(held));

            deleting = Task.Run(() => kit.Harness.Worktrees(files, git).DeleteAsync(kit.Main, "o1/ag", force: false, deleteEvidence: false, asItsAgent: true, cancellationToken: Token), Token);

            // Tried on and on, past the try that meets the same as the one before.
            await Task.WhenAny(tried.Task, deleting);
            Assert.False(deleting.IsCompleted, deleting.IsCompleted ? (await deleting).Outcome.Message : string.Empty);
            Assert.True(FileHolds.BeingDeleted(held));
        }

        var deleted = (await deleting).Outcome;

        Assert.True(deleted.Succeeded, deleted.Message);
        Assert.False(Directory.Exists(worktree));
    }

    /// <summary>Deletes agent "ag" on a file system that stops for good in its git directory, HEAD gone.</summary>
    private static async Task CutOffAsync(OrchestrationKit kit, IGitClient git, string worktree)
    {
        var stopped = await Agents(kit, git, new Stops(kit.Harness.FileSystem, worktree)).DeleteAsync(kit.Main, "o1", "ag", new FoldAllowances(), apply: true, discardUncommitted: false, Token);

        Assert.Equal(HarnessExit.Incomplete, stopped.ExitCode);
        Assert.Contains("That its deletion began is noted, so run 'dssharness delete-worktree o1/ag' again to finish it", stopped.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<string> CreatedAsync(OrchestrationKit kit, IGitClient git, string agent = "ag")
    {
        var created = await Agents(kit, git, kit.Harness.FileSystem).CreateAsync(kit.Main, "o1", agent, "model-b", empty: false, session: null, Token);
        Assert.True(created.Succeeded, created.Message);

        return kit.Worktree(agent);
    }

    private static AgentService Agents(OrchestrationKit kit, IGitClient git, IFileSystem files) => kit.Harness.Agents(files, kit.Harness.AnchorRegistryService, git);

    /// <summary>A git client that keeps the account's records in <paramref name="kept"/>, read through <paramref name="records"/>.</summary>
    private static GitClient Git(OrchestrationKit kit, TempDirectory kept, IFileSystem? records = null, IHeldNative? native = null, string? pinned = null)
    {
        var pins = new GitDirectoryPins(new GitWorkRecords(records ?? kit.Harness.FileSystem, kit.Harness.Identity, kept.Combine(GitWorkRecords.FileName)) { Native = native });

        if (pinned is not null)
        {
            pins.Pin(pinned, Path.Combine(pinned, ".git"), Path.Combine(pinned, ".git"));
        }

        return new(kit.Harness.ProcessRunner, kit.Harness.Output, kit.Harness.Windows, localVariables: kit.Harness.LocalVariables, pins: pins);
    }

    /// <summary>Says what is asked to be on the disk.</summary>
    private sealed class ToldNative(List<string> seen) : PassThroughNative
    {
        public override void EntriesSynced(string directory)
        {
            base.EntriesSynced(directory);
            seen.Add($"on the disk: {Path.GetFileName(Path.TrimEndingDirectorySeparator(directory))}");
        }
    }

    /// <summary>A system that puts no directory's entries on the disk.</summary>
    private sealed class Unsynced : PassThroughNative
    {
        public override void EntriesSynced(string directory) => throw new IOException("the disk did not answer");
    }

    /// <summary>Says when the tree begins to go, and when its record goes.</summary>
    private sealed class Told(IFileSystem inner, List<string> seen, string record) : PassThroughFileSystem(inner)
    {
        public override void EmptyDirectory(string path, IReadOnlyCollection<string> keeping, CancellationToken cancellationToken = default)
        {
            seen.Add("the tree goes");
            base.EmptyDirectory(path, keeping, cancellationToken);
        }

        public override void DeleteFile(string path)
        {
            if (string.Equals(path, record, StringComparison.OrdinalIgnoreCase))
            {
                seen.Add("the note goes");
            }

            base.DeleteFile(path);
        }
    }

    /// <summary>A system that tells no directory from another, as a volume that keeps no identities.</summary>
    private sealed class Untold : PassThroughNative
    {
        public override byte[]? EntryIdentityOf(SafeFileHandle parent, string name, WalkedPath path) => null;
    }

    /// <summary>A system that answers no removal of a git directory's HEAD.</summary>
    private sealed class KeepsHead : PassThroughNative
    {
        public override void Remove(SafeFileHandle parent, string name, bool directory, string path)
        {
            if (name == "HEAD")
            {
                throw new IOException("the disk did not answer");
            }

            base.Remove(parent, name, directory, path);
        }
    }

    /// <summary>A file system that denies every look at a place and below it.</summary>
    private sealed class Closed(IFileSystem inner, string at) : PassThroughFileSystem(inner)
    {
        public override PathKind KindOf(string path) => base.KindOf(Looked(path));

        private string Looked(string path) => path.StartsWith(at, StringComparison.Ordinal) ? throw new UnauthorizedAccessException("denied") : path;
    }

    /// <summary>A file system that denies the reading of one file.</summary>
    private sealed class Unreadable(IFileSystem inner, string file) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path) => string.Equals(path, file, StringComparison.OrdinalIgnoreCase) ? throw new UnauthorizedAccessException("denied") : base.OpenRead(path);
    }

    /// <summary>A file system that ends the removal of the tree at its git directory, part of it gone.</summary>
    private sealed class Stops(IFileSystem inner, string tree) : PassThroughFileSystem(inner)
    {
        public override void DeleteDirectory(string path)
        {
            if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(tree), StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(Path.Combine(path, ".git", "HEAD"));
                throw new IOException("the disk did not answer");
            }

            base.DeleteDirectory(path);
        }
    }

    /// <summary>Says when a tree's removal is tried a fifth time.</summary>
    private sealed class Tried(IFileSystem inner, TaskCompletionSource again) : PassThroughFileSystem(inner)
    {
        private int _tries;

        public override void EmptyDirectory(string path, IReadOnlyCollection<string> keeping, CancellationToken cancellationToken = default)
        {
            if (++_tries == 5)
            {
                _ = again.TrySetResult();
            }

            base.EmptyDirectory(path, keeping, cancellationToken);
        }
    }
}
