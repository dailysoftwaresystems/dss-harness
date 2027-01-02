using System.Runtime.ExceptionServices;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Worktrees;

/// <summary>What git makes of a directory under the worktrees directory.</summary>
internal enum WorktreeMembership
{
    /// <summary>A worktree of this repository, rooted at the directory.</summary>
    OfThisRepository,

    /// <summary>Not the root of any work tree git can find, such as a worktree whose .git file is gone.</summary>
    NotAWorktree,

    /// <summary>The root of a work tree of another repository, such as a clone.</summary>
    OfAnotherRepository,

    /// <summary>
    /// An agent's repository of this repository's main checkout, at the address it sits at (<see cref="AgentRepositories.IsAtAsync"/>):
    /// a repository of its own, borrowing the main checkout's objects, that git records no worktree for.
    /// </summary>
    AgentRepository,

    /// <summary>
    /// What is left of an agent's repository whose deletion began, every check of it passed, and was cut off (<see cref="AgentRepositories.DeletionBegan"/>): git tells nothing of it, and all there is to do with it is to
    /// finish that deletion.
    /// </summary>
    BeingDeleted,
}

/// <summary>Which repository a directory belongs to, and where git keeps its record of it.</summary>
/// <param name="Membership">What git makes of the directory.</param>
/// <param name="AdministrativeDirectory">
/// The worktree's own git directory, when it is a worktree of this repository: git's record of the worktree lasts exactly as
/// long as this directory does. For an agent's repository, its own git directory, which goes with it.
/// </param>
internal sealed record WorktreeIdentity(WorktreeMembership Membership, string? AdministrativeDirectory);

/// <summary>A submodule repository, deleted with the worktree, that holds work found nowhere else.</summary>
/// <param name="Path">
/// Where the submodule is checked out below the worktree's root, or, for one no longer checked out,
/// its name among the worktree's submodule repositories.
/// </param>
/// <param name="Commits">Commits on its HEAD or branches that no remote-tracking ref or tag contains.</param>
/// <param name="HasStash">Whether its repository holds a stash.</param>
internal sealed record SubmoduleLoss(string Path, int Commits, bool HasStash);

/// <summary>What is below a directory under the worktrees root that is no worktree itself.</summary>
/// <param name="Worktrees">The address of each worktree git records below it.</param>
/// <param name="Unrecorded">
/// In an orchestrator's directory, each directory directly in it holding a .git entry of its own that git records no
/// worktree at, as this machine spells it: a person's to look in and delete.
/// </param>
/// <param name="Moved">
/// Each directory directly in it that is a worktree git records at another place holding none now, as after the checkout
/// was moved by hand, with that place (<see cref="WorktreeInspector.MovedFromAsync"/>): its work is still in it, and git's
/// repair points the record back at it.
/// </param>
internal sealed record WorktreesBelow(IReadOnlyList<string> Worktrees, IReadOnlyList<string> Unrecorded, IReadOnlyList<(string Path, string Recorded)> Moved)
{
    /// <summary>Nothing below: no worktree, nothing unrecorded, nothing moved.</summary>
    public static WorktreesBelow None { get; } = new([], [], []);

    /// <summary>What is said of the moved ones, each with the repair that points git's record back at it.</summary>
    /// <param name="mainCheckoutRoot">The main checkout, whose git the repair runs in.</param>
    public string SaidMoved(string mainCheckoutRoot)
        => string.Join("; ", Moved.Select(moved => WorktreeInspector.SaidMoved(mainCheckoutRoot, moved.Path, moved.Recorded)));
}

/// <summary>
/// One uncommitted change found in a worktree: the path it is at, as git spells it, and how a line names it. The two looks a
/// checked removal takes - the checks, and the one just before its files go - compare by the path alone, so a change named
/// with why it was never looked into is the same change the second look's status gives by its path.
/// </summary>
/// <param name="Path">
/// The path relative to the worktree, as git's quoting writes it (<see cref="Git.GitName.Quoted"/>): what the second look's
/// status gives for the same change.
/// </param>
/// <param name="Shown">How a refusal, or the count of the changes discarded, names it: the path, with why where there is one.</param>
internal sealed record WorktreeChange(string Path, string Shown)
{
    /// <summary>A change named by its path alone.</summary>
    /// <param name="path">The path, as git's quoting writes it.</param>
    public static WorktreeChange At(string path) => new(path, path);
}

/// <summary>Everything that stops a worktree being deleted without --force, found before anything is touched.</summary>
/// <param name="Changes">The uncommitted changes, including edits status cannot see.</param>
/// <param name="Commits">
/// Commits that no branch, tag, remote-tracking ref, the newest stash, or other worktree's HEAD contains.
/// </param>
/// <param name="Head">The worktree's HEAD commit, or <see langword="null"/> when it has none.</param>
/// <param name="Submodules">Submodule repositories that hold work found nowhere else.</param>
/// <param name="LockReason">Why the worktree is locked, or <see langword="null"/> when it is not.</param>
/// <param name="HoldsSubmodules">Whether git counts the worktree as holding submodules, which plain removal refuses.</param>
/// <param name="MovedFrom">
/// The directory git's record of the worktree names when it is not this one, as after moving the
/// worktree by hand; empty when the record names none; <see langword="null"/> when it names this one.
/// </param>
internal sealed record WorktreeFindings(
    IReadOnlyList<WorktreeChange> Changes,
    int Commits,
    string? Head,
    IReadOnlyList<SubmoduleLoss> Submodules,
    string? LockReason,
    bool HoldsSubmodules,
    string? MovedFrom = null)
{
    /// <summary>
    /// Whether the worktree is an agent's repository of its own, whose <see cref="Commits"/> are those made in it that no
    /// ref of the main checkout's reaches: deleting it deletes its store, where they alone are.
    /// </summary>
    public bool OwnRepository { get; init; }

    /// <summary>How many of an agent's repository's <see cref="Commits"/> its <see cref="Head"/> does not reach: on a branch or a tag of its own, or left by it (<see cref="LeftCommits"/>).</summary>
    public int OffHead { get; init; }

    /// <summary>Whether anything was found that deleting without --force must not override.</summary>
    public bool StopsDeletion
        => Changes.Count > 0 || Commits > 0 || Submodules.Count > 0 || LockReason is not null || MovedFrom is not null;
}

/// <summary>
/// Finds what deleting a worktree would lose, by asking git. Every question that fails throws
/// <see cref="HarnessException"/> - with <see cref="GitFailure.Exit"/> where git failed, and with
/// <see cref="HarnessExit.FileFailed"/> where a file of git's records or the tree could not be read
/// (<see cref="KnownCauses.UnplacedInOtherWords"/>) - because a question that could not be answered is not a worktree with
/// nothing to lose. Who asks takes either alike (<see cref="HarnessExit.Failed"/>), keeping its code.
/// </summary>
internal sealed class WorktreeInspector(IGitClient gitClient, IFileSystem fileSystem, IHostPlatform platform, IHarnessOutput output)
{
    /// <summary>
    /// The first wait before a deletion of a temporary file is tried again: what holds a file it has just seen appear - a
    /// scanner - lets go within moments, and the waits double from here while it holds.
    /// </summary>
    private static readonly TimeSpan CleanupFirstWait = TimeSpan.FromMilliseconds(20);

    private readonly IGitClient _gitClient = gitClient;
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IHostPlatform _platform = platform;
    private readonly IHarnessOutput _output = output;

    /// <summary>The clock a retry of a temporary file's deletion waits on.</summary>
    private readonly TimeProvider _clock = TimeProvider.System;

    /// <summary>
    /// Whether <paramref name="directory"/> holds a <c>.git</c> of its own - a worktree's file, a repository's directory, or a
    /// link wherever it leads (<see cref="LookedFiles.KindAtName"/>) - rather than being answered for by whatever repository
    /// encloses it. Every asker whose answer decides alone asks it so, and a look that failed is raised as a directory that
    /// could not be looked in, never taken for either answer: one for which yes passes the directory by, or says it is a
    /// worktree, as one for which no lists or deletes what is below it.
    /// </summary>
    /// <param name="fileSystem">Looks.</param>
    /// <param name="directory">The directory.</param>
    /// <exception cref="HarnessException">It could not be told (<see cref="HarnessExit.FileFailed"/>), the directory named (<see cref="CouldNotBeLookedIn"/>).</exception>
    public static bool HoldsOwnGit(IFileSystem fileSystem, string directory)
        => HoldsOwnGit(fileSystem, directory, out var unlooked)
            || (unlooked is null ? false : throw CouldNotBeLookedIn(directory, unlooked));

    /// <summary>
    /// Whether <paramref name="directory"/> holds a <c>.git</c> of its own (<see cref="HoldsOwnGit(IFileSystem, string)"/>), or
    /// could not be told: for an asker that reads the <c>.git</c> next, which raises what kept the look, or to whom a
    /// <c>.git</c> that could not be looked at is still there.
    /// </summary>
    /// <param name="fileSystem">Looks.</param>
    /// <param name="directory">The directory.</param>
    public static bool HoldsOwnGitOrUnlooked(IFileSystem fileSystem, string directory)
        => HoldsOwnGit(fileSystem, directory, out var unlooked) || unlooked is not null;

    /// <summary>
    /// Whether <paramref name="directory"/> holds a <c>.git</c> of its own (<see cref="HoldsOwnGit(IFileSystem, string)"/>),
    /// for an asker that says a look that failed in words of its own: where none is said to be, <paramref name="unlooked"/> is
    /// the file failure that kept the look, or <see langword="null"/> where the file system looked and found none.
    /// </summary>
    /// <param name="fileSystem">Looks.</param>
    /// <param name="directory">The directory.</param>
    /// <param name="unlooked">The file failure that kept the look; null where it looked.</param>
    public static bool HoldsOwnGit(IFileSystem fileSystem, string directory, out Exception? unlooked)
    {
        unlooked = null;

        try
        {
            return fileSystem.KindAtName(Path.Combine(directory, GitFile.Name)) != PathKind.None;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            unlooked = ex;
            return false;
        }
    }

    /// <summary>What git makes of <paramref name="path"/>, which sits at <paramref name="address"/>, compared with the main checkout's repository.</summary>
    public async Task<WorktreeIdentity> IdentifyAsync(
        string mainCheckoutRoot,
        WorktreeAddress address,
        string path,
        CancellationToken cancellationToken)
    {
        // Before git is asked anything, which may read a repository still in one half gone.
        if (new AgentRepositories(_gitClient, _fileSystem).DeletionBegan(mainCheckoutRoot, address, path))
        {
            return new WorktreeIdentity(WorktreeMembership.BeingDeleted, null);
        }

        var main = await MainGitDirectoryAsync(mainCheckoutRoot, cancellationToken).ConfigureAwait(false);
        var here = await SessionTrees.LocationAsync(path, _fileSystem, () => _gitClient.GetLocationAsync(path, cancellationToken)).ConfigureAwait(false);

        // A directory that is not the root of a work tree, such as a worktree whose .git file is
        // gone, is answered for by whatever repository encloses it, and that answer says nothing
        // about the files in the directory.
        if (here is null || here.Prefix.Length != 0)
        {
            return new WorktreeIdentity(WorktreeMembership.NotAWorktree, null);
        }

        // A linked worktree's git directory sits in the worktrees directory of its repository's
        // git directory. Both paths come from git, resolved the same way, so no link in the path
        // the harness spelled can make them differ.
        var parent = Path.GetDirectoryName(here.GitDirectory);
        var grandparent = parent is null ? null : Path.GetDirectoryName(parent);

        var ofThisRepository = grandparent is not null
            && string.Equals(Path.GetFileName(parent), "worktrees", StringComparison.Ordinal)
            && string.Equals(grandparent, main, _platform.PathComparison);

        if (ofThisRepository)
        {
            return new WorktreeIdentity(WorktreeMembership.OfThisRepository, here.GitDirectory);
        }

        // A repository of its own is told apart before it is taken for another repository's: an agent's borrows the main
        // checkout's objects and carries its mark, and its git directory is the .git in it.
        return await new AgentRepositories(_gitClient, _fileSystem).IsAtAsync(mainCheckoutRoot, address, path, cancellationToken).ConfigureAwait(false)
            ? new WorktreeIdentity(WorktreeMembership.AgentRepository, here.GitDirectory)
            : new WorktreeIdentity(WorktreeMembership.OfAnotherRepository, null);
    }

    /// <summary>
    /// Everything that stops deleting the worktree at <paramref name="path"/> without --force: one of git's linked worktrees,
    /// or an agent's repository of its own, as <paramref name="identity"/> says.
    /// </summary>
    /// <remarks>
    /// An agent's repository is weighed as a linked worktree is - its changes, the edits status cannot see, the work in its
    /// submodules' repositories - but for its commits, which are those no ref of the main checkout's reaches: deleting it
    /// deletes its own store, where they alone are. It has no lock and no record that could name another directory.
    /// <para>
    /// The copies hosts keep in it that its deletion's removal of them found (<paramref name="hostCopies"/>) are no work of
    /// the worktree's: git's status is asked with each left out (<see cref="IGitClient.GetStatusAsync(string, IReadOnlyList{string}, CancellationToken)"/>),
    /// as the copies kept in its slots are, which are ignored - the removal deals with them, and with each it takes over.
    /// </para>
    /// </remarks>
    /// <param name="mainCheckoutRoot">The main checkout.</param>
    /// <param name="path">The worktree.</param>
    /// <param name="identity">What git made of it.</param>
    /// <param name="hostCopies">The copies hosts keep in it, as the walk of its removal found them.</param>
    /// <param name="cancellationToken">Stops the questions.</param>
    public async Task<WorktreeFindings> FindAsync(
        string mainCheckoutRoot,
        string path,
        WorktreeIdentity identity,
        IReadOnlyList<string> hostCopies,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identity);

        var administrativeDirectory = identity.AdministrativeDirectory!;
        var ownRepository = identity.Membership == WorktreeMembership.AgentRepository;


        // A repository of its own is told its HEAD with its status, for its commits are counted from HEAD as it is when they
        // are; a linked worktree's are counted from the commit read here, which is asked for as late as it can be.
        var (status, atStatus) = ownRepository
            ? await _gitClient.GetStatusAtHeadAsync(path, hostCopies, cancellationToken).ConfigureAwait(false)
            : new GitStatusAtHead(await _gitClient.GetStatusAsync(path, hostCopies, cancellationToken).ConfigureAwait(false), Head: null);
        var index = await _gitClient.ListIndexAsync(path, cancellationToken).ConfigureAwait(false);

        List<WorktreeChange> changes = [.. status.Select(entry => WorktreeChange.At(entry.Path.Quoted))];
        changes.AddRange((await FindHiddenEditsAsync(path, index, cancellationToken).ConfigureAwait(false)).Select(WorktreeChange.At));

        var head = ownRepository ? atStatus : await _gitClient.ResolveCommitAsync(path, "HEAD", cancellationToken).ConfigureAwait(false);
        var (commits, offHead) = ownRepository ? await CountOwnCommitsAsync(mainCheckoutRoot, path, head, cancellationToken).ConfigureAwait(false)
            : head is null ? (0, 0)
            : (await CountUnreferencedCommitsAsync(path, mainCheckoutRoot, head, administrativeDirectory, cancellationToken).ConfigureAwait(false), 0);

        var found = new SubmoduleFind(_platform.PathComparison);
        var populated = await CollectCheckedOutSubmodulesAsync(mainCheckoutRoot, path, administrativeDirectory, index, found, changes, cancellationToken)
            .ConfigureAwait(false);
        await CollectModuleRepositoriesAsync(mainCheckoutRoot, Path.Combine(administrativeDirectory, "modules"), string.Empty, found, cancellationToken)
            .ConfigureAwait(false);

        // git's own rule for a worktree holding submodules: a modules directory in its git
        // directory, or a populated submodule in its index.
        var holdsSubmodules = populated
            || _fileSystem.IsDirectoryOrUnlooked(Path.Combine(administrativeDirectory, "modules"));

        // git removes, and lists, the directory its record names. When that is not this one, as
        // after moving the worktree by hand, git's removal would fail once every check had passed.
        var recorded = ownRepository ? null : ReadRecordedWorktree(administrativeDirectory);
        var movedFrom = ownRepository || (recorded is not null && OnePlace(recorded, path)) ? null : recorded ?? string.Empty;

        return new WorktreeFindings(
            changes,
            commits,
            head,
            await FindSubmoduleLossesAsync(
                found.Repositories,
                cancellationToken,
                administrativeDirectory,
                ownRepository ? await MainGitDirectoryAsync(mainCheckoutRoot, cancellationToken).ConfigureAwait(false) : null).ConfigureAwait(false),
            ownRepository ? null : ReadLockReason(administrativeDirectory),
            holdsSubmodules,
            movedFrom)
        {
            OwnRepository = ownRepository,
            OffHead = offHead,
        };
    }

    /// <summary>
    /// What has come since its checks to stop deleting the worktree at <paramref name="path"/>, asked once more just before
    /// its files are deleted: each path git's status lists, and, for one of git's linked worktrees, its lock - the look
    /// git's own removal took before it deleted anything, which a removal that deletes the files itself, before git clears
    /// its record, takes here instead - or, for an agent's repository of its own, which has no lock, the commits made in it
    /// that no ref of the main checkout's reaches, which its own store takes with it.
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout.</param>
    /// <param name="path">The worktree: one of git's linked worktrees of this repository, or an agent's repository.</param>
    /// <param name="identity">What git made of it: a linked worktree's git directory holds its lock.</param>
    /// <param name="hostCopies">The copies hosts keep in it, as the walk of its removal found them, left out as <see cref="FindAsync"/> leaves them.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    /// <returns>Its changes, and its lock or its commits, spelt as <see cref="FindAsync"/> spells them; nothing else is asked again.</returns>
    /// <exception cref="HarnessException">git could not answer (<see cref="GitFailure.Exit"/>).</exception>
    public async Task<WorktreeFindings> LookAgainAsync(string mainCheckoutRoot, string path, WorktreeIdentity identity, IReadOnlyList<string> hostCopies, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identity);

        if (identity.Membership != WorktreeMembership.AgentRepository)
        {
            var listed = await _gitClient.GetStatusAsync(path, hostCopies, cancellationToken).ConfigureAwait(false);

            return new WorktreeFindings(Changes(listed), 0, null, [], ReadLockReason(identity.AdministrativeDirectory!), HoldsSubmodules: false);
        }

        var (status, head) = await _gitClient.GetStatusAtHeadAsync(path, hostCopies, cancellationToken).ConfigureAwait(false);
        var (commits, offHead) = await CountOwnCommitsAsync(mainCheckoutRoot, path, head, cancellationToken).ConfigureAwait(false);

        return new WorktreeFindings(Changes(status), commits, head, [], LockReason: null, HoldsSubmodules: false) { OwnRepository = true, OffHead = offHead };

        static List<WorktreeChange> Changes(IReadOnlyList<GitStatusEntry> entries) => [.. entries.Select(entry => WorktreeChange.At(entry.Path.Quoted))];
    }

    /// <summary>
    /// The commits made in an agent's repository of its own that no ref of the main checkout's reaches, which deleting it
    /// deletes with its own store: those its HEAD and its refs reach and none of its alternates' refs does, whatever HEAD is -
    /// on a branch with no commit yet among them - and those HEAD was moved off and left standing nowhere else
    /// (<see cref="LeftCommits"/>). Told with how many of them HEAD does not reach, asked only where there are any; git counts none in
    /// a repository that stands as it was made (<see cref="KeptHead"/>).
    /// </summary>
    private async Task<(int Commits, int OffHead)> CountOwnCommitsAsync(string mainCheckoutRoot, string path, string? head, CancellationToken cancellationToken)
    {
        IReadOnlyList<string>? kept = null;
        async Task<IReadOnlyList<string>> KeptAsync() => kept ??= await RefCommits.OfAsync(_gitClient, mainCheckoutRoot, cancellationToken).ConfigureAwait(false);

        // Those left are looked for first: one made since is reached by HEAD, and is among those counted after. The other way
        // round it could be in neither.
        var left = (await new LeftCommits(_gitClient, _fileSystem).FindAsync(mainCheckoutRoot, path, head, KeptAsync, cancellationToken).ConfigureAwait(false)).Count;

        // One that stands as it was made has none for git to walk to.
        if (await KeptHead.StandsAsync(_gitClient, _fileSystem, mainCheckoutRoot, path, head, cancellationToken).ConfigureAwait(false))
        {
            return (left, left);
        }

        var reached = await _gitClient.CountCommitsAsync(path, ["--all", "--not", "--alternate-refs"], cancellationToken).ConfigureAwait(false);

        if (reached > 0)
        {
            reached = await _gitClient.CountCommitsAsync(path, ["--all"], cancellationToken, await KeptAsync().ConfigureAwait(false)).ConfigureAwait(false);
        }

        // One made since the status told HEAD is not reached by the commit it told, and is counted as off it.
        var offHead = reached == 0 || head is null
            ? reached
            : Math.Max(0, reached - await _gitClient.CountCommitsAsync(path, [head], cancellationToken, await KeptAsync().ConfigureAwait(false)).ConfigureAwait(false));

        return (reached + left, offHead + left);
    }

    /// <summary>
    /// The entry of git's own list for the worktree at <paramref name="path"/> - the commit and the branch it stands on among
    /// it - or <see langword="null"/> when git records none there. The list names each worktree by the path it resolved, so
    /// the path is resolved the same way first. Another worktree in it that no reader can tell keeps this one from nothing:
    /// it is this one only where git's records themselves keep one at <paramref name="path"/> (<see cref="RecordDirectoryAsync"/>).
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout, whose list is read.</param>
    /// <param name="path">Where the worktree is, or was.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    /// <exception cref="HarnessException">
    /// git's list could not be read, or it names the worktree at <paramref name="path"/> in a way no reader can tell
    /// (<see cref="GitWorktreeList.EachPlaced"/>; <see cref="GitFailure.Exit"/>); or whether one no reader can tell is
    /// this one could not be told from git's records (<see cref="RecordDirectoryAsync"/>).
    /// </exception>
    public async Task<GitWorktree?> ListedAsync(string mainCheckoutRoot, string path, CancellationToken cancellationToken)
    {
        var resolved = ResolveLinks(path);
        var worktrees = await _gitClient.ListWorktreesAsync(mainCheckoutRoot, cancellationToken).ConfigureAwait(false);

        if (RecordAt(worktrees.Placed, resolved) is { } listed)
        {
            return listed;
        }

        return worktrees.Unplaced.Count > 0 && (await ReadRecordsAsync(mainCheckoutRoot, cancellationToken).ConfigureAwait(false)).Of(resolved) is not null
            ? RecordAt(worktrees.EachPlaced(), resolved)
            : null;
    }

    /// <summary>
    /// The directory git keeps its record of the worktree at <paramref name="path"/> in, or <see langword="null"/> where no
    /// record names it: read from git's records themselves, each naming its worktree whole or from its own directory, never
    /// from git's list. The one way git's record of one worktree is looked for - a tree's that is gone, to clear it, and
    /// after, to see it cleared - and another worktree's fault keeps it from nothing: a record that cannot be read, whose
    /// worktree's way cannot be followed, or whose place no reader can tell is passed by, and is what the question fails
    /// with only where no record names the path and that one could be the record of it (<see cref="GitWorktreeRecords.Untold"/>).
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout, whose git directory holds the records.</param>
    /// <param name="path">Where the worktree is, or was.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    /// <exception cref="HarnessException">
    /// git could not answer (<see cref="GitFailure.Exit"/>), or git's records - the directory of them, or one that
    /// could be the record of the path - could not be read (<see cref="HarnessExit.FileFailed"/>).
    /// </exception>
    /// <exception cref="UntoldPathException">
    /// Where <paramref name="path"/>, or a record that could be the record of it, leads cannot be told past a place the walk
    /// could not see past.
    /// </exception>
    public Task<string?> RecordDirectoryAsync(string mainCheckoutRoot, string path, CancellationToken cancellationToken)
        => RecordDirectoryAmongAsync(mainCheckoutRoot, path, new RemovalRecords(), cancellationToken);

    /// <summary>
    /// <see cref="RecordDirectoryAsync"/> of one of the trees a deletion removes, among the
    /// records that deletion read once for all of them.
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout, whose git directory holds the records.</param>
    /// <param name="path">Where the worktree is, or was.</param>
    /// <param name="records">What the deletion has read already.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    /// <exception cref="HarnessException">As where the records are read for one tree.</exception>
    /// <exception cref="UntoldPathException">As where the records are read for one tree.</exception>
    public async Task<string?> RecordDirectoryAmongAsync(string mainCheckoutRoot, string path, RemovalRecords records, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(records);

        var resolved = ResolveLinks(path);

        return (await records.GitOfAsync(() => ReadRecordsAsync(mainCheckoutRoot, cancellationToken)).ConfigureAwait(false)).Of(resolved);
    }

    /// <summary>
    /// Where git's record of the worktree in <paramref name="directory"/> says it is, where that is another place holding no
    /// worktree now - as after the checkout, or the worktrees in it, were moved by hand - or <see langword="null"/> where the
    /// directory is no such worktree. The empty text is a record that names no place. <c>git worktree repair</c> run on the
    /// directory points that record, and the directory's .git file, back at each other; until then git may not open the
    /// worktree at all, and its work is all still in it.
    /// </summary>
    /// <remarks>
    /// Read as git's own repair reads it: the directory's .git is a file naming a record in a worktrees directory; where
    /// that record is gone, as it is once the checkout itself moved, the record of the same name in this checkout's git
    /// directory is the one meant, and where it is there it must be that one. A record whose worktree is still where the
    /// record says is another worktree's, and is never taken for this one.
    /// </remarks>
    /// <param name="mainCheckoutRoot">The main checkout, whose git directory holds the records.</param>
    /// <param name="directory">A directory holding a .git entry of its own that git lists no worktree at.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    /// <exception cref="HarnessException">git could not answer (<see cref="GitFailure.Exit"/>), or git's records could not be read (<see cref="HarnessExit.FileFailed"/>).</exception>
    /// <exception cref="UntoldPathException">Where the record, or the place it names, leads cannot be told past a place the walk could not see past.</exception>
    public async Task<string?> MovedFromAsync(string mainCheckoutRoot, string directory, CancellationToken cancellationToken)
        => await NamedRecordAsync(directory, cancellationToken).ConfigureAwait(false) is { } named
            ? await MovedFromRecordAsync(mainCheckoutRoot, directory, named, cancellationToken).ConfigureAwait(false)
            : null;

    /// <summary>
    /// <see cref="MovedFromAsync"/> of a directory whose .git file is read already. A look at git's own record of it that fails
    /// is the record's, and so is one that cannot read it; one at a place the directory's .git file or that record names - its
    /// links followed among it - is the directory's own (<see cref="HarnessException.OneDirectorys"/>), naming the place looked at.
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout, whose git directory holds the records.</param>
    /// <param name="directory">The directory.</param>
    /// <param name="named">The record its .git file names (<see cref="NamedRecordAsync"/>).</param>
    /// <param name="cancellationToken">Stops the question.</param>
    /// <exception cref="HarnessException">
    /// git could not answer (<see cref="GitFailure.Exit"/>), git's records could not be read, or a place named could
    /// not be looked at (<see cref="HarnessExit.FileFailed"/>).
    /// </exception>
    /// <exception cref="UntoldPathException">Where the record, or the place it names, leads cannot be told past a place the walk could not see past.</exception>
    private async Task<string?> MovedFromRecordAsync(string mainCheckoutRoot, string directory, string named, CancellationToken cancellationToken)
    {
        var parent = Path.GetDirectoryName(named);
        var id = Path.GetFileName(named);

        if (parent is null || id.Length == 0 || !string.Equals(Path.GetFileName(parent), "worktrees", _platform.PathComparison))
        {
            return null;
        }

        var record = Path.Combine(await MainGitDirectoryAsync(mainCheckoutRoot, cancellationToken).ConfigureAwait(false), "worktrees", id);

        try
        {
            if (!_fileSystem.IsDirectoryOrRaise(record))
            {
                return null;
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.UnplacedInOtherWords(ex, why => $"Could not read git's worktree record '{record}': {why}");
        }

        if (Looked(named, () => _fileSystem.IsDirectoryOrRaise(named) && !PathContainment.LeadToOnePlace(_fileSystem, named, record, _platform.PathComparison)))
        {
            return null;
        }

        // Reading git's record is git's, and ends whoever asked where it fails; following the place it names is the
        // directory's own, a place that leads round to itself or bears a name the system takes for none among it.
        if (SpeltWorktree(record) is not { } spelt)
        {
            return string.Empty;
        }

        var recorded = Looked(spelt, () => _fileSystem.ResolveLinks(spelt));

        // Whether the place the record names holds its worktree still.
        var dotGit = Path.Combine(recorded, GitFile.Name);

        return Looked(recorded, () => PathContainment.LeadToOnePlace(_fileSystem, recorded, directory, _platform.PathComparison)) || Looked(dotGit, () => _fileSystem.IsFileOrRaise(dotGit))
            ? null
            : recorded;

        static T Looked<T>(string place, Func<T> look)
        {
            try
            {
                return look();
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                throw KnownCauses.OfADirectory(ex, why => $"'{ReportText.Printable(place)}' could not be looked at: {why}");
            }
        }
    }

    /// <summary>
    /// The full path of the record the .git file in <paramref name="directory"/> names, or null where its .git is no such
    /// file (<see cref="GitFile.NamedAsync"/>).
    /// </summary>
    /// <param name="directory">The directory.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="HarnessException">The file could not be read (<see cref="HarnessExit.FileFailed"/>).</exception>
    public async Task<string?> NamedRecordAsync(string directory, CancellationToken cancellationToken)
    {
        try
        {
            return await GitFile.NamedAsync(_fileSystem, directory, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.OfADirectory(ex, why => $"Could not read '{Path.Combine(directory, GitFile.Name)}': {why}");
        }
    }

    /// <summary>
    /// Whether what stands at the name <paramref name="path"/> is what a tree, a copy or a record of git's kept there leaves
    /// where it is not gone: a directory, or a link, wherever it leads; a file there is somebody's, and none of them. The one
    /// test of whether a removal left what it removed, for a removal and for a deletion that says what it left alike.
    /// </summary>
    /// <param name="fileSystem">Looks at the name.</param>
    /// <param name="path">Where it was kept.</param>
    internal static bool StandsAt(IFileSystem fileSystem, string path) => fileSystem.KindAtName(path) is PathKind.Directory or PathKind.Link;

    /// <summary>
    /// Whether a link stands at the name <paramref name="path"/> itself, wherever it leads: no worktree and no copy of that
    /// name, for git asked of it answers of, and changes or deletes, the worktree it leads to.
    /// </summary>
    /// <param name="fileSystem">Looks at the name.</param>
    /// <param name="path">A worktree's place, a copy's, or the directory one is in.</param>
    /// <exception cref="HarnessException">What stands there could not be told, in that failure's code (<see cref="KnownCauses.UnplacedCode"/>).</exception>
    internal static bool IsLinkAt(IFileSystem fileSystem, string path)
    {
        try
        {
            return fileSystem.KindAtName(path) == PathKind.Link;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.UnplacedInOtherWords(ex, why => $"What stands at '{ReportText.Printable(path)}' could not be told: {why}");
        }
    }

    /// <summary>
    /// The link that stands on the way to the worktree of <paramref name="address"/> at <paramref name="path"/>: one at the
    /// directory named for its orchestrator, above it, where the address is an agent's - asked first - or one at the tree's
    /// own name; null where none does. What is reached through either is another name's, another orchestrator's agent's
    /// among it: no worktree of this address is made, deleted, worked in or read through it. Only the worktrees root, above
    /// them, may be a link. A look that fails is raised as it came, for each reader to say in its own words. The one rule of
    /// create-worktree, delete-worktree, every verb on an agent (<see cref="Orchestration.AgentWorktrees.StandingAsync"/>) and
    /// every step of a run (<see cref="Orchestration.AgentWorktrees.WorkedIn"/>).
    /// </summary>
    /// <param name="fileSystem">Looks at the names.</param>
    /// <param name="address">The worktree's address.</param>
    /// <param name="path">Where it is.</param>
    /// <exception cref="IOException">What stands at a name could not be asked.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not ask.</exception>
    internal static LinkOnTheWay? LinkOnTheWayTo(IFileSystem fileSystem, WorktreeAddress address, string path)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(address);

        if (address.IsNested && Path.GetDirectoryName(path) is { } above && fileSystem.KindAtName(above) == PathKind.Link)
        {
            return new(above, Above: true);
        }

        return fileSystem.KindAtName(path) == PathKind.Link ? new(path, Above: false) : null;
    }

    /// <summary>
    /// The link that stands on the way to the worktree of <paramref name="address"/> at <paramref name="path"/>
    /// (<see cref="LinkOnTheWayTo"/>), for a command on the worktree: a look that fails raised in that failure's code, saying
    /// what could not be told.
    /// </summary>
    /// <param name="fileSystem">Looks at the names.</param>
    /// <param name="address">The worktree's address.</param>
    /// <param name="path">Where it is.</param>
    /// <exception cref="HarnessException">What stands on the way could not be told, in that failure's code (<see cref="KnownCauses.UnplacedCode"/>).</exception>
    internal static LinkOnTheWay? LinkOnTheWayToldTo(IFileSystem fileSystem, WorktreeAddress address, string path)
    {
        try
        {
            return LinkOnTheWayTo(fileSystem, address, path);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.UnplacedInOtherWords(ex, why => $"What stands on the way to '{ReportText.Printable(path)}' could not be told: {why}");
        }
    }

    /// <summary>The link at <paramref name="path"/> as a refusal says it: where it leads, or that it could not be followed, and why.</summary>
    /// <param name="fileSystem">Follows it.</param>
    /// <param name="path">The link.</param>
    /// <exception cref="UntoldPathException">Where it leads cannot be told past a place: the command ends 13 naming the place.</exception>
    internal static string SaidLink(IFileSystem fileSystem, string path)
    {
        try
        {
            return $"a link to '{ReportText.Printable(fileSystem.ResolveLinks(path))}'";
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return $"a link that could not be followed ({ex.Message.TrimEnd('.')})";
        }
    }

    /// <summary>
    /// What is said of the worktree at <paramref name="directory"/> that git records at <paramref name="recorded"/>, elsewhere:
    /// that it is one, with its work in it, and the one command that points git's record back at it - never that it is a
    /// person's to delete.
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout, whose git the repair runs in.</param>
    /// <param name="directory">The worktree, where it is now.</param>
    /// <param name="recorded">Where git's record says it is; empty where the record names no place.</param>
    public static string SaidMoved(string mainCheckoutRoot, string directory, string recorded)
        => $"'{ReportText.Printable(directory)}' is a worktree git records "
            + (recorded.Length == 0 ? "with no place named" : $"at '{ReportText.Printable(recorded)}', as after the checkout or its worktrees were moved by hand")
            + $", and git cannot be relied on to open it until that record points here; everything in it is still there. Run 'git -C {ReportText.Printable(mainCheckoutRoot)} worktree repair {ReportText.Printable(directory)}', "
            + "which points git's record and its .git file back at each other";

    /// <summary>
    /// What is below <paramref name="path"/>, which is not a worktree itself: the address of each worktree git records
    /// strictly inside it and of each agent's repository directly in it, and - in the directory named for an orchestrator -
    /// each other directory directly in it holding a .git entry of its own that git records no worktree at, since an
    /// orchestrator's directory holds its agents' worktrees and nothing else.
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout, whose list is read.</param>
    /// <param name="worktreesDirectory">The worktrees root, which the addresses are relative to.</param>
    /// <param name="path">A directory directly under the root, named as a plain worktree is.</param>
    /// <param name="orchestrators">Whether <paramref name="path"/> is the directory named for an orchestrator.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    /// <exception cref="HarnessException">
    /// git could not list its worktrees or lists one no reader can tell (<see cref="GitWorktreeList.EachPlaced"/>), or the
    /// directory could not be looked in (<see cref="HarnessExit.FileFailed"/>): never read as no worktree below it.
    /// </exception>
    public async Task<WorktreesBelow> FindWorktreesBelowAsync(
        string mainCheckoutRoot,
        string worktreesDirectory,
        string path,
        bool orchestrators,
        CancellationToken cancellationToken)
    {
        var found = new SortedSet<string>(StringComparer.Ordinal);
        var resolved = ResolveLinks(path);
        IReadOnlyList<string> holdingGit;

        // Every directory directly in it holding a .git of its own is looked at, whatever the directory is named: an agent's
        // repository is a worktree below it, which git records nowhere. One whose .git could not be looked at is asked below
        // too, where the read of it raises what kept the look, or the look does.
        try
        {
            holdingGit = [.. _fileSystem.EnumerateDirectories(path).Select(Path.TrimEndingDirectorySeparator).Where(child => HoldsOwnGitOrUnlooked(_fileSystem, child)).Order(StringComparer.Ordinal)];
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw CouldNotBeLookedIn(path, ex);
        }

        // A list git could not give is not an empty one, nor one naming a worktree no reader can tell, which may be below:
        // raised, never read as no worktree below.
        var listed = (await _gitClient.ListWorktreesAsync(mainCheckoutRoot, cancellationToken).ConfigureAwait(false)).EachPlaced();

        foreach (var worktree in listed)
        {
            if (!worktree.IsMain && PathContainment.IsStrictlyInside(resolved, worktree.Path, _platform.PathComparison))
            {
                found.Add(AddressOf(ResolveLinks(worktreesDirectory), worktree.Path));
            }
        }

        var unrecorded = new List<string>();
        var moved = new List<(string Path, string Recorded)>();
        var repositories = new AgentRepositories(_gitClient, _fileSystem);

        foreach (var child in holdingGit.Where(child => RecordAt(listed, ResolveLinks(child)) is null))
        {
            var address = WorktreeAddress.Nested(Path.GetFileName(Path.TrimEndingDirectorySeparator(path)), Path.GetFileName(child));

            // One whose deletion is not finished is one still, which its own deletion finishes.
            if (repositories.DeletionBegan(mainCheckoutRoot, address, child) || await repositories.IsAtAsync(mainCheckoutRoot, address, child, cancellationToken).ConfigureAwait(false))
            {
                found.Add(address.Name);
            }
            else if (await MovedFromAsync(mainCheckoutRoot, child, cancellationToken).ConfigureAwait(false) is { } recorded)
            {
                // A worktree git records elsewhere is one, whatever directory it is in: never a person's to delete.
                moved.Add((child, recorded));
            }
            else if (orchestrators && HoldsOwnGit(_fileSystem, child))
            {
                // Each git does not record is told apart, whatever its name: nothing here can say what it holds, so it is a
                // person's to look in and delete - what a removal left, or one somebody made there.
                // One a deletion took away while it was asked about holds no .git of its own any more, and is none.
                unrecorded.Add(child);
            }
        }

        return new WorktreesBelow([.. found], unrecorded, moved);

        string AddressOf(string root, string tree)
            => WorktreeAddress.OfTree(root, tree, _platform.PathComparison)?.Name
                ?? PathContainment.Forward(Path.GetRelativePath(root, tree));
    }

    /// <summary>
    /// What is raised where <paramref name="directory"/>, which worktrees and what was left beside them are kept in,
    /// cannot be looked in: a file failure in its own code (<see cref="KnownCauses.OfADirectory"/>,
    /// <see cref="HarnessExit.FileFailed"/>), that directory's own, so that whoever asked never reads it as a directory holding nothing.
    /// </summary>
    /// <param name="directory">The directory.</param>
    /// <param name="why">What the disk raised.</param>
    public static HarnessException CouldNotBeLookedIn(string directory, Exception why)
    {
        ArgumentNullException.ThrowIfNull(why);
        return KnownCauses.OfADirectory(why, said => $"'{directory}' could not be looked in: {said.TrimEnd('.')}");
    }

    /// <summary>
    /// Why a directory under the worktrees root holding a .git entry of its own that git records no worktree at is there,
    /// as every line that meets one says it: told by what it holds, never by its name.
    /// </summary>
    public const string UnrecordedWhy =
        "what a removal leaves when git's record goes and something in the directory could not, or one somebody made there";

    /// <summary>
    /// What is said of <paramref name="directories"/>, each holding a .git entry of its own that git records no worktree
    /// at, wherever a command that would not go on past them meets them: what they are, and that they are a person's to
    /// look in and delete, since nothing here can tell what they hold.
    /// </summary>
    /// <param name="directories">The directories, as this machine spells them.</param>
    public static string SaidUnrecorded(IReadOnlyList<string> directories)
    {
        ArgumentNullException.ThrowIfNull(directories);

        return $"git records no worktree at {Names.All([.. directories.Select(directory => $"'{directory}'")])}, though "
            + (directories.Count == 1 ? "it holds" : "each holds")
            + $" a .git entry of its own - {UnrecordedWhy}. Look inside {(directories.Count == 1 ? "it" : "each")} for anything wanted, then delete it";
    }

    /// <summary>The worktree among <paramref name="worktrees"/> recorded at <paramref name="resolvedPath"/>, never the main one.</summary>
    /// <param name="worktrees">git's list.</param>
    /// <param name="resolvedPath">A path with its links resolved, as git lists one.</param>
    public GitWorktree? RecordAt(IEnumerable<GitWorktree> worktrees, string resolvedPath)
        => worktrees.FirstOrDefault(worktree => !worktree.IsMain && PathsEqual(worktree.Path, resolvedPath));

    /// <summary>
    /// Everything that stops clearing git's record of a worktree whose directory is already gone:
    /// commits only its HEAD names, work in the submodule repositories its git directory still holds,
    /// and a lock. Removing the record deletes those repositories, and git checks none of them.
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout, whose record it is.</param>
    /// <param name="administrativeDirectory">The record's own directory (<see cref="RecordDirectoryAsync"/>), which each of these is read from.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    /// <exception cref="HarnessException">
    /// git could not answer, or the record's HEAD names a commit git does not find (<see cref="GitFailure.Exit"/>); or
    /// a file of the record could not be read (<see cref="HarnessExit.FileFailed"/>).
    /// </exception>
    public async Task<WorktreeFindings> FindForRecordAsync(
        string mainCheckoutRoot,
        string administrativeDirectory,
        CancellationToken cancellationToken)
    {
        var head = await RecordedHeadAsync(mainCheckoutRoot, administrativeDirectory, cancellationToken).ConfigureAwait(false);
        var commits = head is null
            ? 0
            : await CountUnreferencedCommitsAsync(mainCheckoutRoot, mainCheckoutRoot, head, administrativeDirectory, cancellationToken).ConfigureAwait(false);

        var found = new SubmoduleFind(_platform.PathComparison);
        await CollectModuleRepositoriesAsync(mainCheckoutRoot, Path.Combine(administrativeDirectory, "modules"), string.Empty, found, cancellationToken)
            .ConfigureAwait(false);

        return new WorktreeFindings(
            [],
            commits,
            head,
            await FindSubmoduleLossesAsync(found.Repositories, cancellationToken).ConfigureAwait(false),
            ReadLockReason(administrativeDirectory),
            HoldsSubmodules: false);
    }

    /// <summary>
    /// The commit the record in <paramref name="administrativeDirectory"/> has its worktree stand on, named to git by the
    /// record rather than by a path, or <see langword="null"/> where its HEAD is a branch with no commit yet, or there is none.
    /// A HEAD that names a commit itself which git does not find is a failure, never a worktree with nothing to lose.
    /// </summary>
    private async Task<string?> RecordedHeadAsync(string mainCheckoutRoot, string administrativeDirectory, CancellationToken cancellationToken)
    {
        if (await _gitClient.ResolveCommitAsync(mainCheckoutRoot, HeadOf(administrativeDirectory), cancellationToken).ConfigureAwait(false) is { } commit)
        {
            return commit;
        }

        var file = Path.Combine(administrativeDirectory, "HEAD");

        try
        {
            return RecordText(administrativeDirectory, file)?.Trim() is not { } named || named.StartsWith("ref:", StringComparison.Ordinal)
                ? null
                : throw GitFailure.Of(
                    $"git finds no commit by what '{file}' says its worktree stands on, '{ReportText.Printable(named)}', so what clearing that record would delete cannot be checked.");
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.UnplacedInOtherWords(ex, why => $"Could not read what commit the worktree stands on, from '{file}': {why}");
        }
    }

    /// <summary>How git names the HEAD of the worktree whose record <paramref name="record"/> is, from any other work tree of the repository.</summary>
    private static string HeadOf(string record) => $"worktrees/{Path.GetFileName(record)}/HEAD";

    /// <summary>
    /// <paramref name="path"/> with every link along it followed, the form git reports worktree
    /// paths in, so the two compare equal even when the worktrees directory is reached through a link.
    /// </summary>
    /// <exception cref="HarnessException">
    /// The links could not be followed - they lead round in a cycle, or the system would not read one - a file failure the
    /// harness met in its own place, in that failure's code (<see cref="KnownCauses.UnplacedCode"/>: <see cref="HarnessExit.FileFailed"/>).
    /// </exception>
    /// <exception cref="UntoldPathException">
    /// Where the path leads cannot be told past a place the walk could not see past: raised as it is, for that is the harness
    /// unable to look, never what was asked about failing.
    /// </exception>
    public string ResolveLinks(string path)
    {
        try
        {
            return _fileSystem.ResolveLinks(path);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.UnplacedInOtherWords(ex, why => $"Could not follow the links in the worktree's path: {why}");
        }
    }

    /// <summary>The main checkout's git directory, as git names it: asked once in an engine's session, which keeps it (<see cref="SessionTrees.LocationAsync"/>).</summary>
    private async Task<string> MainGitDirectoryAsync(string mainCheckoutRoot, CancellationToken cancellationToken)
    {
        var main = await SessionTrees.LocationAsync(mainCheckoutRoot, _fileSystem, () => _gitClient.GetLocationAsync(mainCheckoutRoot, cancellationToken)).ConfigureAwait(false);

        return main?.GitDirectory ?? throw GitFailure.Of(
            $"git no longer finds a repository at '{mainCheckoutRoot}'.");
    }

    /// <summary>
    /// The submodules of the checkout at <paramref name="root"/>, down to the last, whose repositories <paramref name="gitDirectory"/>
    /// keeps: found by the one look a worktree's deletion takes, for whoever asks more of each than that does.
    /// </summary>
    /// <param name="root">The checkout: a repository's main one, or a worktree.</param>
    /// <param name="gitDirectory">Its own git directory, as git names it.</param>
    /// <param name="cancellationToken">Stops the questions.</param>
    /// <exception cref="HarnessException">git could not be asked, or a directory could not be looked in.</exception>
    public async Task<SubmodulesFound> SubmodulesAsync(string root, string gitDirectory, CancellationToken cancellationToken)
    {
        var changes = new List<WorktreeChange>();
        var found = new SubmoduleFind(_platform.PathComparison);
        var index = await _gitClient.ListIndexAsync(root, cancellationToken).ConfigureAwait(false);

        _ = await CollectCheckedOutSubmodulesAsync(root, root, gitDirectory, index, found, changes, cancellationToken).ConfigureAwait(false);
        await CollectModuleRepositoriesAsync(root, Path.Combine(gitDirectory, "modules"), string.Empty, found, cancellationToken).ConfigureAwait(false);

        return new SubmodulesFound([.. changes.Select(change => change.Shown)], found.WorkTrees, [.. found.Repositories.Select(repository => (repository.Shown, repository.GitDirectory))]);
    }

    /// <summary>
    /// How many commits reachable from <paramref name="head"/> nothing else names: no branch, tag,
    /// remote-tracking ref, the newest stash, or the HEAD of another worktree, the main checkout's
    /// included. Deleting a worktree deletes its HEAD, which may be all that names them.
    /// </summary>
    private async Task<int> CountUnreferencedCommitsAsync(
        string directory,
        string mainCheckoutRoot,
        string head,
        string administrativeDirectory,
        CancellationToken cancellationToken)
    {
        var stash = await _gitClient.ResolveCommitAsync(directory, "refs/stash", cancellationToken).ConfigureAwait(false);

        // Not --all: it includes the HEAD of this worktree too.
        List<string> revisions = [head, "--not", "--branches", "--tags", "--remotes"];
        revisions.AddRange(await OtherWorktreeHeadsAsync(directory, mainCheckoutRoot, administrativeDirectory, cancellationToken).ConfigureAwait(false));

        if (stash is not null)
        {
            revisions.Add(stash);
        }

        return await _gitClient.CountCommitsAsync(directory, revisions, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The HEAD commit of every worktree but this one, the main checkout's included, each named by its
    /// record rather than its path. A worktree moved by hand is still listed at its old path, where
    /// matching by path would take this worktree's own HEAD for another's. An unborn HEAD names no commit.
    /// </summary>
    private async Task<IReadOnlyList<string>> OtherWorktreeHeadsAsync(
        string directory,
        string mainCheckoutRoot,
        string administrativeDirectory,
        CancellationToken cancellationToken)
    {
        var heads = new List<string>();

        if (await _gitClient.ResolveCommitAsync(directory, "main-worktree/HEAD", cancellationToken).ConfigureAwait(false) is { } mainHead)
        {
            heads.Add(mainHead);
        }

        foreach (var record in EnumerateRecords(await MainGitDirectoryAsync(mainCheckoutRoot, cancellationToken).ConfigureAwait(false)))
        {
            if (PathsEqual(record, administrativeDirectory))
            {
                continue;
            }

            if (await _gitClient.ResolveCommitAsync(directory, HeadOf(record), cancellationToken).ConfigureAwait(false)
                is { } head)
            {
                heads.Add(head);
            }
        }

        return [.. heads.Distinct(StringComparer.Ordinal)];
    }

    /// <summary>
    /// Files marked assume-unchanged or skip-worktree whose content on disk differs from the index.
    /// Status never compares a marked file, so an edit to one is invisible to it; a copy of the index
    /// with the marks cleared lets status compare them, and the real index is never touched. Compared is each whose name
    /// holds anything (<see cref="LookedFiles.KindAtName"/>): a link put in the file's place is an edit of it wherever it
    /// leads, to nothing or to a directory, as a directory there is.
    /// </summary>
    private async Task<IReadOnlyList<string>> FindHiddenEditsAsync(
        string root,
        IReadOnlyList<GitIndexEntry> index,
        CancellationToken cancellationToken)
    {
        // A marked file absent from disk, as a sparse checkout leaves a skip-worktree file, holds
        // nothing to lose, and unmarked in the copy it would read as deleted.
        var present = index
            .Where(entry => entry.Stage == 0 && !entry.IsSubmodule && (entry.IsAssumedUnchanged || entry.IsSkipWorktree))
            .Where(entry => _fileSystem.KindAtName(Path.Combine(root, entry.Path)) != PathKind.None)
            .ToList();

        if (present.Count == 0)
        {
            return [];
        }

        var indexFile = await _gitClient.GetIndexFileAsync(root, cancellationToken).ConfigureAwait(false);
        string copy;

        // Copied through its directory held, a pipe the work put there refused (GitDirectoryFiles), never waited on: a tree the
        // tool keeps, which an agent's work may have written, so a .git that is a link is refused, never followed.
        try
        {
            using var held = GitDirectoryFiles.Held(_fileSystem, root, indexFile, workWrites: _ => true);
            using var read = held.OpenRead(Path.GetFileName(indexFile));
            copy = _fileSystem.CopyToTemporaryFile(read);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.UnplacedInOtherWords(ex, why => $"Could not copy the index '{indexFile}' to compare the files it marks: {why}");
        }

        try
        {
            return await _gitClient.FindEditedFilesAsync(
                root,
                copy,
                [.. present.Where(entry => entry.IsAssumedUnchanged).Select(entry => entry.Path)],
                [.. present.Where(entry => entry.IsSkipWorktree).Select(entry => entry.Path)],
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await DeleteTemporaryCopyAsync(copy).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Adds the repository of every submodule checked out under <paramref name="root"/>, nested ones
    /// included, and reports whether any is checked out there. A submodule whose .git is a directory in the
    /// work tree keeps its repository there rather than among the worktree's modules.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The status of the tree a submodule is checked out in tells it by its commit alone
    /// (<see cref="GitOwnSettings.SubmoduleCommits"/>), so each one's own changes are asked of it here, by its own
    /// git - which runs its own configuration, a clean filter among it - only where its repository is one git keeps
    /// among the modules of <paramref name="gitDirectory"/>, or of one so kept, which git's own submodule commands write
    /// and no isolated agent does. One whose repository is anywhere else - a directory of its work tree, or where a .git
    /// file there points, either written by whatever writes the tree - is named a change never looked into, and so is each
    /// in one such, whose modules are written by the same: deleting it is never taken for losing nothing. What submodules
    /// each one has in turn is read from its index by the git of <paramref name="root"/> (<see cref="NestedRepository"/>).
    /// </para>
    /// <para>
    /// No git is run in one never looked into, nor handed a file of its: where its repository is, is read from its own
    /// <c>.git</c> by the tool, and git is asked where only of one whose <c>.git</c> names a repository that is among the
    /// modules where its links lead, never by what it says alone (<see cref="IsAmong"/>);
    /// what submodules it has is read from a copy of its index the tool read, never through a link and never waiting on what
    /// is no regular file (<see cref="NestedRepositoryFiles.ListIndexAsync"/>); and its modules, commits and stash are never
    /// asked about. Whatever writes the tree can put a pipe in the place of any file of it, which git waits on for ever.
    /// </para>
    /// <para>
    /// Nor is one looked into whose repository is of another work tree, as a copy of a submodule's directory has that
    /// submodule's: asked there, git tells the changes of the other and none of the copy's, so it is named as one never
    /// looked into too. Which work tree git tells of there is asked of it as where its repository is, and so runs nothing.
    /// </para>
    /// <para>
    /// Walked on a stack of its own, never a recursion, so submodules nested however deep are each reached, and each work
    /// tree once (<see cref="SubmoduleFind.FirstTree"/>): one a link leads back into - a submodule's directory that is a
    /// link to one above it - is reached again as the directory it already walked, and the walk goes on past it.
    /// </para>
    /// </remarks>
    private async Task<bool> CollectCheckedOutSubmodulesAsync(
        string mainCheckoutRoot,
        string root,
        string gitDirectory,
        IReadOnlyList<GitIndexEntry> index,
        SubmoduleFind found,
        List<WorktreeChange> changes,
        CancellationToken cancellationToken)
    {
        var populated = false;
        var frames = new Stack<CheckedOutFrame>();
        var nestedFiles = new NestedRepositoryFiles(_gitClient, _fileSystem, root, why => _output.Detail(WorktreeService.DeleteCommand, why));

        if (found.FirstTree( ResolveLinks(root)))
        {
            frames.Push(new CheckedOutFrame(Submodules(index), root, Path.Combine(gitDirectory, "modules"), string.Empty));
        }

        try
        {
            while (frames.TryPeek(out var frame))
            {
                if (!frame.Entries.MoveNext())
                {
                    frames.Pop().Entries.Dispose();
                    continue;
                }

                var entry = frame.Entries.Current;
                var directory = Path.Combine(frame.Root, entry.Path);

                // One that could not be looked at is read next, and is said as a submodule whose repository could not be told.
                if (!HoldsOwnGitOrUnlooked(_fileSystem, directory))
                {
                    // Nor does git's status tell of files put where a submodule it knows is not checked out.
                    if (HoldsAnything(directory))
                    {
                        changes.Add(new WorktreeChange(frame.Shown + entry.Name.Quoted, $"{frame.Shown}{entry.Path} (a submodule that is not checked out, with files in its place)"));
                    }

                    continue;
                }

                // Only the tree asked about says whether it holds a checked-out submodule: a nested one's is its parent's.
                populated |= frames.Count == 1;
                var shown = frame.Shown + entry.Path;

                // Spelt as status spells the change, so the change it named is this one, and the second look finds it so.
                var at = frame.Shown + entry.Name.Quoted;

                // Where its repository is, as its own .git names it, read by the tool before git is run anywhere it names: git is
                // asked where only of one that names a repository among its superproject's modules, as anywhere else it would
                // open what whoever wrote the tree put there - a pipe in the place of a file it reads, which it waits on for ever.
                var named = await NamedGitDirectoryAsync(directory, cancellationToken).ConfigureAwait(false);
                var location = frame.Modules is { } modules && named is not null && IsAmong(modules, named)
                    ? await _gitClient.GetLocationAsync(directory, cancellationToken).ConfigureAwait(false)
                        ?? throw GitFailure.Of(
                            $"git does not see the submodule checked out at '{directory}' as a repository.")
                    : null;
                var trusted = location is not null && frame.Modules is { } held && PathContainment.IsStrictlyInside(held, location.GitDirectory, _platform.PathComparison)
                    ? location.GitDirectory
                    : null;

                // Nor is git run in what it holds: its modules, and its commits and stash, are those of a repository never
                // looked into.
                if (trusted is not null)
                {
                    found.Add(shown, trusted);
                    await CollectModuleRepositoriesAsync(mainCheckoutRoot, Path.Combine(trusted, "modules"), shown + "/", found, cancellationToken)
                        .ConfigureAwait(false);
                }

                var unseen = trusted is null ? "is not among its superproject's modules"
                    : !await IsItsWorkTreeAsync(directory, cancellationToken).ConfigureAwait(false) ? "is of another work tree"
                    : null;

                if (unseen is null)
                {
                    found.WorkTrees.Add((shown, directory));
                }

                if (unseen is not null)
                {
                    changes.RemoveAll(change => string.Equals(change.Path, at, StringComparison.Ordinal));
                    changes.Add(new WorktreeChange(at, $"{shown} (a submodule whose repository {unseen}, so its work tree is never looked into)"));
                }
                else if (!changes.Exists(change => string.Equals(change.Path, at, StringComparison.Ordinal))
                    && (await _gitClient.GetStatusAsync(directory, cancellationToken).ConfigureAwait(false)).Count > 0)
                {
                    changes.Add(new WorktreeChange(at, shown));
                }

                // A work tree reached again - a link leading back into one already walked - is passed over: its
                // submodules were reached the first time. One whose .git cannot be read names no index to read them from.
                if ((trusted ?? named) is { } itsGitDirectory && found.FirstTree(ResolveLinks(directory)))
                {
                    var repository = new NestedRepository(directory, itsGitDirectory);
                    var nested = trusted is not null
                        ? await _gitClient.ListIndexAsync(root, cancellationToken, repository).ConfigureAwait(false)
                        : await IndexOfUnseenAsync(nestedFiles, repository, cancellationToken).ConfigureAwait(false);
                    frames.Push(new CheckedOutFrame(Submodules(nested), directory, trusted is not null ? Path.Combine(trusted, "modules") : null, shown + "/"));
                }
            }
        }
        finally
        {
            while (frames.TryPop(out var unfinished))
            {
                unfinished.Entries.Dispose();
            }
        }

        return populated;

        static IEnumerator<GitIndexEntry> Submodules(IReadOnlyList<GitIndexEntry> entries)
            => entries.Where(entry => entry.IsSubmodule && entry.Stage == 0).GetEnumerator();
    }

    /// <summary>Whether <paramref name="directory"/> is a folder, reached by no link at its name, that holds anything.</summary>
    /// <exception cref="HarnessException">It could not be looked in.</exception>
    private bool HoldsAnything(string directory)
    {
        try
        {
            return _fileSystem.KindAtName(directory) == PathKind.Directory
                && (_fileSystem.EnumerateDirectories(directory).Any() || _fileSystem.EnumerateFiles(directory, recursive: false).Any());
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw CouldNotBeLookedIn(directory, ex);
        }
    }

    /// <summary>
    /// The git directory the <c>.git</c> of <paramref name="directory"/> names, read as git reads it - a file whole, by the
    /// one reading (<see cref="GitFile.Followed"/>), and otherwise the <c>.git</c> itself - by the tool, through no link and never waiting on what is no regular file,
    /// from the directory as its links lead, as git reads it from there; <see langword="null"/> where it cannot be read.
    /// </summary>
    /// <param name="directory">A directory that holds a <c>.git</c> of its own.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    private async Task<string?> NamedGitDirectoryAsync(string directory, CancellationToken cancellationToken)
    {
        var real = ResolveLinks(directory);

        try
        {
            return await GitFile.NamedAsync(_fileSystem, real, cancellationToken).ConfigureAwait(false) ?? Path.Combine(real, GitFile.Name);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    /// <summary>
    /// Whether <paramref name="named"/>, a git directory a <c>.git</c> names, is among the repositories
    /// <paramref name="modules"/> keeps, each by where its links lead and never by what it says alone: a root reached
    /// through a link is the same place spelled either way, and a link among the modules that leads out of them is not among
    /// them though it says so - git would be asked once over a repository of the work tree's own, and read its configuration.
    /// </summary>
    /// <param name="modules">A modules directory, as git names it.</param>
    /// <param name="named">The git directory.</param>
    private bool IsAmong(string modules, string named)
    {
        try
        {
            return PathContainment.IsStrictlyInside(_fileSystem.ResolveLinks(modules), _fileSystem.ResolveLinks(named), _platform.PathComparison);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // Not among them: links that lead round to themselves reach no repository of theirs - but where either leads
            // past a place the walk could not see past - a link that could not be read or followed among them - is never read
            // so, and is raised, naming the place.
            return false;
        }
    }

    /// <summary>
    /// What the index of <paramref name="repository"/>, one never looked into, lists, read from a copy the tool made of it
    /// (<see cref="NestedRepositoryFiles.ListIndexAsync"/>): nothing where there is none git can be handed.
    /// </summary>
    /// <param name="files">Hands git the copy.</param>
    /// <param name="repository">The repository.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <exception cref="HarnessException">The copy could not be made (<see cref="HarnessExit.FileFailed"/>).</exception>
    private static async Task<IReadOnlyList<GitIndexEntry>> IndexOfUnseenAsync(NestedRepositoryFiles files, NestedRepository repository, CancellationToken cancellationToken)
    {
        try
        {
            return await files.ListIndexAsync(repository, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.UnplacedInOtherWords(ex, why => $"Could not read which submodules the repository at '{repository.WorkTree}' holds: {why}");
        }
    }

    /// <summary>
    /// Whether <paramref name="directory"/>, which holds a <c>.git</c> of its own, is the work tree that git tells of there:
    /// not where the repository it leads to names another, nor where git tells of none (<see cref="IGitClient.GetWorkTreeTopAsync"/>).
    /// Any other failure of git's - a place no reader can tell among them - is refused in its own words, never said as a
    /// work tree of another.
    /// </summary>
    private async Task<bool> IsItsWorkTreeAsync(string directory, CancellationToken cancellationToken)
        => await _gitClient.GetWorkTreeTopAsync(directory, cancellationToken).ConfigureAwait(false) is { } told
            && OnePlace(told, directory);

    /// <summary>
    /// Whether two directories of this system are one, by the one rule (<see cref="PathContainment.LeadToOnePlace"/>), a walk
    /// that fails refused in the worktree's words (<see cref="ResolveLinks"/>).
    /// </summary>
    private bool OnePlace(string left, string right)
    {
        try
        {
            return PathContainment.LeadToOnePlace(_fileSystem, left, right, _platform.PathComparison);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.UnplacedInOtherWords(ex, why => $"Could not follow the links in the worktree's path: {why}");
        }
    }

    /// <summary>
    /// Adds every repository under a modules directory, nested submodules' included, checked out or
    /// not: a submodule deinitialised in the worktree keeps its repository there, with its work. A
    /// submodule's name can hold slashes, so a directory that is not a repository is part of a name.
    /// </summary>
    /// <remarks>
    /// Walked on a stack of its own, never a recursion, each directory once (<see cref="SubmoduleFind.FirstModules"/>), by
    /// where its links lead: a directory that is a link to one above it - a modules directory leading back into itself -
    /// is reached again as the directory it already walked, and the walk ends there rather than going round it until a
    /// path is too long to name.
    /// </remarks>
    private async Task CollectModuleRepositoriesAsync(
        string mainCheckoutRoot,
        string modules,
        string shownPrefix,
        SubmoduleFind found,
        CancellationToken cancellationToken)
    {
        var frames = new Stack<ModulesFrame>();

        Enter(modules, shownPrefix);

        try
        {
            while (frames.TryPeek(out var frame))
            {
                if (!frame.Directories.MoveNext())
                {
                    frames.Pop().Directories.Dispose();
                    continue;
                }

                var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(frame.Directories.Current));
                var shown = frame.Shown + Path.GetFileName(full);

                if (await _gitClient.ResolveGitDirectoryAsync(mainCheckoutRoot, full, cancellationToken).ConfigureAwait(false)
                    is { } gitDirectory)
                {
                    found.Add(shown, gitDirectory);
                    Enter(Path.Combine(gitDirectory, "modules"), shown + "/");
                }
                else if (_fileSystem.IsFileOrUnlooked(Path.Combine(full, "HEAD"))
                    || _fileSystem.IsDirectoryOrUnlooked(Path.Combine(full, "objects"))
                    || _fileSystem.IsDirectoryOrUnlooked(Path.Combine(full, "refs")))
                {
                    // A repository git cannot read, such as one whose HEAD a crash emptied, still holds
                    // its branches on disk. Taken for part of a submodule's name, it would be walked
                    // through, and deleted without a word.
                    throw GitFailure.Of(
                        $"git does not read '{full}' as a repository, though it looks like a submodule's, so the work it may hold cannot be checked.");
                }
                else
                {
                    Enter(full, shown + "/");
                }
            }
        }
        finally
        {
            while (frames.TryPop(out var unfinished))
            {
                unfinished.Directories.Dispose();
            }
        }

        // Pushes the directory's frame where it is there and not walked already, its subdirectories listed now.
        void Enter(string directory, string shown)
        {
            List<string> directories;

            try
            {
                if (!_fileSystem.IsDirectoryOrUnlooked(directory) || !found.FirstModules(ResolveLinks(directory)))
                {
                    return;
                }

                directories = [.. _fileSystem.EnumerateDirectories(directory)];
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                throw KnownCauses.UnplacedInOtherWords(ex, why => $"Could not look for submodule repositories in '{directory}': {why}");
            }

            frames.Push(new ModulesFrame(directories.GetEnumerator(), shown));
        }
    }

    /// <summary>A work tree being walked for its checked-out submodules: what is left of its index, and where it is.</summary>
    /// <param name="Entries">Its submodules' index entries, read so far.</param>
    /// <param name="Root">The work tree.</param>
    /// <param name="Modules">
    /// The directory among whose repositories a submodule's is looked into; <see langword="null"/> where its own is not.
    /// </param>
    /// <param name="Shown">What a submodule's path in it is named after.</param>
    private sealed record CheckedOutFrame(IEnumerator<GitIndexEntry> Entries, string Root, string? Modules, string Shown);

    /// <summary>A modules directory being walked: what is left of its subdirectories, and what each is named after.</summary>
    /// <param name="Directories">Its subdirectories, read so far.</param>
    /// <param name="Shown">What a subdirectory's name is put after.</param>
    private sealed record ModulesFrame(IEnumerator<string> Directories, string Shown);

    /// <summary>
    /// What a look for the submodule repositories a deletion would delete has found, and where it has been: each
    /// repository once, by its git directory, and each directory walked once, by where its links lead - so a walk never
    /// goes round a link that leads back into what it walked.
    /// </summary>
    /// <param name="comparison">How this machine's file system compares paths.</param>
    private sealed class SubmoduleFind(StringComparison comparison)
    {
        private readonly HashSet<string> _gitDirectories = new(StringComparer.FromComparison(comparison));

        /// <summary>Every repository found, in the order it was found.</summary>
        public List<SubmoduleRepository> Repositories { get; } = [];

        /// <summary>Every submodule's checkout looked into, by how it is named and where it is.</summary>
        public List<(string Shown, string Directory)> WorkTrees { get; } = [];

        /// <summary>The work trees walked for checked-out submodules, by where their links lead.</summary>
        private readonly HashSet<string> _trees = new(StringComparer.FromComparison(comparison));

        /// <summary>The modules directories walked, by where their links lead.</summary>
        private readonly HashSet<string> _modules = new(StringComparer.FromComparison(comparison));

        /// <summary>Whether the work tree <paramref name="directory"/> is walked for the first time, which it is now marked as.</summary>
        /// <param name="directory">The work tree, its links followed.</param>
        public bool FirstTree(string directory) => _trees.Add(Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)));

        /// <summary>Whether the modules directory <paramref name="directory"/> is walked for the first time, which it is now marked as.</summary>
        /// <param name="directory">The directory, its links followed.</param>
        public bool FirstModules(string directory) => _modules.Add(Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)));

        /// <summary>Adds a repository unless it was already found another way.</summary>
        public void Add(string shown, string gitDirectory)
        {
            if (_gitDirectories.Add(Path.TrimEndingDirectorySeparator(Path.GetFullPath(gitDirectory))))
            {
                Repositories.Add(new SubmoduleRepository(shown, gitDirectory));
            }
        }
    }

    /// <summary>
    /// The repositories holding commits on their HEAD or branches that no remote-tracking ref or tag
    /// contains, or a stash. Only that much exists anywhere else once the worktree's git directory is
    /// deleted. Tags count as kept, since they usually come from upstream, so commits held only by a
    /// tag made inside the submodule are deleted with it, without a refusal. Nor does what the main checkout's repository of
    /// the same submodule reaches, where <paramref name="lenders"/> is given: an agent's borrows that one's objects.
    /// </summary>
    /// <param name="repositories">The repositories.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <param name="borrowers">The git directory each is in, where it borrows of <paramref name="lenders"/>.</param>
    /// <param name="lenders">The main checkout's git directory, which holds each lender where the other holds the borrower; null where none borrows.</param>
    private async Task<IReadOnlyList<SubmoduleLoss>> FindSubmoduleLossesAsync(
        IReadOnlyList<SubmoduleRepository> repositories,
        CancellationToken cancellationToken,
        string? borrowers = null,
        string? lenders = null)
    {
        var losses = new List<SubmoduleLoss>();

        foreach (var repository in repositories)
        {
            // Asked of the repository alone, since one no longer checked out has no work tree. What a repository it borrows
            // its objects from reaches is kept there: an agent's submodule borrows the main checkout's.
            string[] asked = ["HEAD", "--branches", "--not", "--remotes", "--tags"];
            var commits = await _gitClient
                .CountRepositoryCommitsAsync(repository.GitDirectory, lenders is null ? asked : [.. asked, "--alternate-refs"], cancellationToken)
                .ConfigureAwait(false);

            // As of an agent's own repository: what git finds no ref of is asked of the main checkout's repository of it.
            if (commits > 0 && lenders is not null
                && Path.Combine(lenders, Path.GetRelativePath(borrowers!, repository.GitDirectory)) is var lender && _fileSystem.IsDirectoryOrUnlooked(Path.Combine(lender, "objects")))
            {
                var kept = await RefCommits.OfRepositoryAsync(_gitClient, lender, cancellationToken).ConfigureAwait(false);
                commits = await _gitClient.CountRepositoryCommitsAsync(repository.GitDirectory, asked, cancellationToken, kept).ConfigureAwait(false);
            }

            var hasStash = await _gitClient.HasStashAsync(repository.GitDirectory, cancellationToken).ConfigureAwait(false);

            if (commits > 0 || hasStash)
            {
                losses.Add(new SubmoduleLoss(repository.Shown, commits, hasStash));
            }
        }

        return losses;
    }

    /// <summary>
    /// git's records of its worktrees, each read once and found by the path it names - as it is spelt there, and where that
    /// leads, every link followed. One that cannot be read or followed is kept as that, for the question of a path no record
    /// names (<see cref="GitWorktreeRecords.Of"/>).
    /// </summary>
    private async Task<GitWorktreeRecords> ReadRecordsAsync(string mainCheckoutRoot, CancellationToken cancellationToken)
    {
        var records = new GitWorktreeRecords(_platform.PathComparison);

        foreach (var record in EnumerateRecords(await MainGitDirectoryAsync(mainCheckoutRoot, cancellationToken).ConfigureAwait(false)))
        {
            string? spelt = null;

            try
            {
                spelt = SpeltWorktree(record);

                if (spelt is null)
                {
                    continue;
                }

                var recorded = Placed(spelt, mainCheckoutRoot);

                records.Add(recorded, record);
                records.Add(ResolveLinks(recorded), record);
            }
            catch (Exception ex) when (KnownCauses.Answerable(ex) || ex is UntoldPathException)
            {
                records.Untold(record, spelt, ex);
            }
        }

        return records;
    }

    /// <summary>
    /// The directory a record names as it is spelt there (<see cref="SpeltWorktree"/>), made whole by the one reading of a
    /// directory, as git's list is (<see cref="PlatformPaths.TryMadeWhole"/>).
    /// </summary>
    /// <exception cref="HarnessException">No reader can tell it, said as the list's entry for it is (<see cref="UnplacedWorktree.Said"/>).</exception>
    private static string Placed(string spelt, string mainCheckoutRoot)
        => PlatformPaths.TryMadeWhole(spelt, OperatingSystem.IsWindows(), directory: true, out var whole, out var why)
            ? whole
            : throw GitFailure.Of(new UnplacedWorktree(spelt, why).Said(mainCheckoutRoot));

    /// <summary>The directories holding git's worktree records, one for each linked worktree.</summary>
    private List<string> EnumerateRecords(string mainGitDirectory)
    {
        var records = Path.Combine(mainGitDirectory, "worktrees");

        try
        {
            return _fileSystem.IsDirectoryOrUnlooked(records)
                ? [.. _fileSystem.EnumerateDirectories(records).Select(record => Path.TrimEndingDirectorySeparator(Path.GetFullPath(record)))]
                : [];
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.UnplacedInOtherWords(ex, why => $"Could not read git's worktree records in '{records}': {why}");
        }
    }

    /// <summary>
    /// The worktree directory git's record in <paramref name="administrativeDirectory"/> names, or
    /// <see langword="null"/> when the record names none.
    /// </summary>
    /// <remarks>
    /// Resolved, because every path this is compared with comes from git resolved. A record written relative to its own
    /// directory, as git 2.48 and later can, otherwise leads back through the link a worktrees directory may be reached by,
    /// and a healthy worktree would read as one moved by hand.
    /// </remarks>
    private string? ReadRecordedWorktree(string administrativeDirectory)
        => SpeltWorktree(administrativeDirectory) is { } spelt ? ResolveLinks(spelt) : null;

    /// <summary>
    /// The worktree directory git's record in <paramref name="administrativeDirectory"/> names, whole and no link of it
    /// followed, or <see langword="null"/> when the record names none.
    /// </summary>
    private string? SpeltWorktree(string administrativeDirectory)
    {
        var gitdirFile = Path.Combine(administrativeDirectory, "gitdir");

        try
        {
            if (RecordText(administrativeDirectory, gitdirFile) is not { } record)
            {
                return null;
            }

            // The record holds the path of the worktree's .git file: absolute, or relative to the
            // record's own directory when worktree.useRelativePaths is set.
            var dotGit = Path.GetFullPath(Path.Combine(administrativeDirectory, record.Trim()));

            return Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(dotGit));
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.UnplacedInOtherWords(ex, why => $"Could not read git's worktree record '{gitdirFile}': {why}");
        }
        catch (ArgumentException ex)
        {
            // A record that names no path the system takes is git's record unread, never a file failure of the harness's.
            throw GitFailure.Of($"Could not read git's worktree record '{gitdirFile}': {ReportText.Sentence(ex.Message)}");
        }
    }

    /// <summary>
    /// The text of one of git's records of a worktree in <paramref name="administrativeDirectory"/>, or null where none is
    /// there: read relative to that directory, held from git's directory of every worktree's records with no link on the
    /// way (<see cref="UnfollowedFiles"/>) - a worktree's own records are a place its agent's work writes, and a link
    /// put there would have this read, outside every isolation, print what a hidden place holds.
    /// </summary>
    private string? RecordText(string administrativeDirectory, string file)
    {
        if (!_fileSystem.IsFileOrUnlooked(file))
        {
            return null;
        }

        using var reader = new StreamReader(UnfollowedFiles.OpenRead(_fileSystem, Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(administrativeDirectory))!, file));

        return reader.ReadToEnd();
    }

    /// <summary>Why the worktree is locked, or <see langword="null"/> when it is not.</summary>
    private string? ReadLockReason(string administrativeDirectory)
    {
        // git records a lock as a file in the worktree's git directory, holding the reason given.
        var lockFile = Path.Combine(administrativeDirectory, "locked");

        try
        {
            return RecordText(administrativeDirectory, lockFile)?.Trim();
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.UnplacedInOtherWords(ex, why => $"Could not read whether the worktree is locked, from '{lockFile}': {why}");
        }
    }

    /// <summary>
    /// Deletes the temporary copy of the index, and the lock file a git killed while writing it leaves
    /// beside it. A scanner can hold a file it has just seen appear: a deletion another program's hold refuses is tried
    /// again for as long as the hold lasts - until the stop of the work the inspection is made for (<see cref="FileHolds.OnceFreeAsync"/>) -
    /// told by the file's name while it waits; any other
    /// refusal is tried again only while it is new. What still cannot be deleted is reported under --verbose, and never
    /// fails the command or replaces the answer the copy was made for.
    /// </summary>
    private async Task DeleteTemporaryCopyAsync(string copy)
    {
        foreach (var file in new[] { copy, copy + ".lock" })
        {
            // A holder is waited for until the stop of the work the inspection is made for, and no further: what the
            // inspection came to stands, the copy said left behind.
            var ended = await FileHolds.OnceFreeAsync<bool>(
                    $"the temporary index copy '{ReportText.Printable(file)}' to be deleted",
                    () =>
                    {
                        try
                        {
                            _fileSystem.DeleteFile(file);
                            return new RetryTry<bool>.Done(true);
                        }
                        catch (IOException ex) when (FileHolds.HeldElsewhere(ex))
                        {
                            return FileHolds.Held<bool>(ex.Message);
                        }
                        catch (Exception ex) when (KnownCauses.FileFailure(ex))
                        {
                            return new RetryTry<bool>.Failed(ex.Message.TrimEnd('.'), ex.Message);
                        }
                    },
                    told => _output.Detail(WorktreeService.DeleteCommand, told.Line()),
                    CleanupFirstWait,
                    _clock,
                    CancellationToken.None)
                .ConfigureAwait(false);

            if (ended.Kind != RetryEndKind.Done)
            {
                var why = ended.Kind == RetryEndKind.Cancelled ? $"the stop came as it waited - {ended.Failure ?? "another program holding it"}" : ended.Failure;
                _output.Detail(WorktreeService.DeleteCommand, $"Could not delete the temporary index copy '{file}': {why}");
            }
        }
    }

    private bool PathsEqual(string left, string right) => PathContainment.AreSame(left, right, _platform.PathComparison);

    /// <summary>A submodule repository the worktree's deletion would delete.</summary>
    /// <param name="Shown">How the submodule is named in a refusal.</param>
    /// <param name="GitDirectory">Its git directory, as git reports it.</param>
    private sealed record SubmoduleRepository(string Shown, string GitDirectory);
}

/// <summary>The submodules of a checkout, down to the last (<see cref="WorktreeInspector.SubmodulesAsync"/>).</summary>
/// <param name="Changes">Each with work not committed, or that could not be looked into, as a refusal names it.</param>
/// <param name="WorkTrees">Each checkout looked into, by how the submodule is named and where it is.</param>
/// <param name="Repositories">Each repository, checked out or not, by how the submodule is named and its git directory.</param>
internal sealed record SubmodulesFound(
    IReadOnlyList<string> Changes,
    IReadOnlyList<(string Shown, string Directory)> WorkTrees,
    IReadOnlyList<(string Shown, string GitDirectory)> Repositories);

/// <summary>A link on the way to a worktree (<see cref="WorktreeInspector.LinkOnTheWayTo"/>).</summary>
/// <param name="Path">Where the link stands.</param>
/// <param name="Above">Whether it stands at the directory named for the orchestrator above the tree, rather than at the tree's own name.</param>
internal sealed record LinkOnTheWay(string Path, bool Above);
