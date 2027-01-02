using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Worktrees;

/// <summary>What making an agent's repository did.</summary>
/// <param name="BaseCommit">The commit it was made at, the main checkout's HEAD then; null where it was not made.</param>
/// <param name="Failure">Why it was not made, with what of it could not be taken back; null where it was made.</param>
/// <param name="Proved">What its making proved of it, for the session to keep (<see cref="SessionTrees.KeepMade"/>); null where it was not made, or its own files could not be read back.</param>
/// <param name="Submodules">What is said of each submodule its commit records, placed in it or left empty (<see cref="AgentSubmodules.SaidIn"/>); null where none was looked for.</param>
internal sealed record AgentRepositoryMade(string? BaseCommit, CommandOutcome? Failure, AgentRepositoryProof? Proved = null, IReadOnlyList<string>? Submodules = null);

/// <summary>What the making of an agent's repository asked git of it, once it was checked out.</summary>
/// <param name="Mark">Its mark, whose main checkout lends it its objects.</param>
/// <param name="Location">Where git places it.</param>
/// <param name="Stamp">What its own files held before git was asked (<see cref="SessionTrees.StampOf"/>).</param>
internal sealed record AgentRepositoryProof(AgentRepositoryMark Mark, GitLocation Location, TreeStamp Stamp);

/// <summary>What an agent's repository is made from, as one git told it of the main checkout.</summary>
/// <param name="Head">The commit its HEAD names.</param>
/// <param name="CommonDirectory">Its common directory, as git printed it.</param>
/// <param name="ObjectFormat">The format of its objects' ids.</param>
/// <param name="Shallow">Whether its history is cut short.</param>
/// <param name="Stamp">What the main checkout's own files held before git was asked (<see cref="SessionTrees.StampOf"/>); null where nothing may be kept of it.</param>
internal sealed record AgentRepositorySource(string Head, string CommonDirectory, string ObjectFormat, bool Shallow, TreeStamp? Stamp);

/// <summary>An agent's repository found below the worktrees root.</summary>
/// <param name="Address">The agent's address, <c>orchestrator/agent</c>: where it sits under the root, and what its mark names.</param>
/// <param name="Path">Where it is, as the worktrees root is spelt.</param>
internal sealed record AgentRepositoryFound(WorktreeAddress Address, string Path);

/// <summary>
/// The one owner of an agent's repository, and of the copy of a commit the engine keeps in a run's directory
/// (<see cref="IWorktreeService.CreateCopyAsync"/>), which is made alike: the tree an orchestrator's agent works in is a git repository of its own, at
/// <c>&lt;worktrees.root&gt;/&lt;orchestrator&gt;/&lt;agent&gt;</c>, with its own refs and its own object directory, borrowing the main
/// checkout's objects read-only through its <c>objects/info/alternates</c> and holding no ref but its detached HEAD.
/// </summary>
/// <remarks>
/// <para>
/// A linked worktree shares its repository's refs and objects: whatever writes in one writes the main checkout's branches,
/// tags and object store. A repository of its own shares neither, so nothing done in it - a commit, a ref written, an
/// object stored under an id it does not hash to - reaches the main checkout: the work it holds comes back only as files
/// read from its tree.
/// </para>
/// <para>
/// It is made by <c>git init</c>, its alternates and configuration written, and a checkout of the main checkout's HEAD -
/// never by a clone, which would copy the main checkout's refs into it as remote-tracking refs that dangle once the main
/// checkout's branches move on and its gc prunes, add a remote, and pick the ref format itself. Its configuration includes
/// the main checkout's, so filters, line endings, merge drivers, remotes and identity are the main checkout's, live; its own
/// keys follow the include and outrank it. The commit it stands on is kept alive in the main checkout's store by
/// <see cref="WorktreeKeepalive"/>, written before anything is made, since the repository holds no ref the main checkout's
/// gc reads.
/// </para>
/// </remarks>
/// <param name="gitClient">Asks the main checkout and makes the repository.</param>
/// <param name="fileSystem">Writes the repository's files and takes back one that could not be made.</param>
internal sealed class AgentRepositories(IGitClient gitClient, IFileSystem fileSystem)
{
    /// <summary>The git setting naming where git-lfs keeps a repository's large files, read from its common directory where relative.</summary>
    private const string LargeFileStoreSetting = "lfs.storage";

    /// <summary>The git settings that say whether a checkout is sparse, and whether its patterns are directories, as git spells them in an answer.</summary>
    private static readonly string[] SparseSettings = ["core.sparsecheckout", "core.sparsecheckoutcone"];

    private readonly IGitClient _gitClient = gitClient;
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly AgentSubmodules _submodules = new(gitClient, fileSystem);

    /// <summary>
    /// Whether the directory at <paramref name="path"/>, which sits at <paramref name="address"/> under the worktrees root, is
    /// an agent's repository of the main checkout at <paramref name="mainCheckoutRoot"/>: an agent's address, its <c>.git</c> a
    /// directory whose own configuration carries the mark naming that checkout and that address, and that checkout lending it
    /// its objects. The one rule every command that finds, lists or weighs an agent's tree asks. A directory taken away while
    /// git is asked about it is none (<see cref="UnlessTakenAwayAsync"/>).
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout, as git spells its root.</param>
    /// <param name="address">Where the directory sits under the worktrees root.</param>
    /// <param name="path">The directory.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <exception cref="HarnessException">
    /// git could not be asked (<see cref="GitFailure.Exit"/>) about a directory that still holds its <c>.git</c>, or
    /// about the main checkout: never read as no.
    /// </exception>
    /// <exception cref="ProgramStartException">git could not be started in a directory that still holds its <c>.git</c>.</exception>
    public async Task<bool> IsAtAsync(string mainCheckoutRoot, WorktreeAddress address, string path, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);

        return address.IsNested
            && await IsOneAsync(
                mainCheckoutRoot,
                address,
                path,
                () => AgentRepositoryMark.ObjectsOfAsync(_gitClient, _fileSystem, mainCheckoutRoot, cancellationToken),
                cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Whether the directory at <paramref name="path"/> is what is left of the repository at <paramref name="address"/>, whose deletion began and is not finished (<see cref="IGitClient.DeletionBegan"/>): by the tool's
    /// own note alone, never by anything in the directory.
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout, as git spells its root.</param>
    /// <param name="address">Where the directory sits under the worktrees root.</param>
    /// <param name="path">The directory.</param>
    /// <exception cref="HarnessException">It could not be told.</exception>
    public bool DeletionBegan(string mainCheckoutRoot, WorktreeAddress address, string path)
        => address.IsNested && _gitClient.DeletionBegan(path, mainCheckoutRoot, address.Name);

    /// <summary>
    /// The copy of a commit the engine keeps at <paramref name="path"/> - a repository of its own, made as an agent's is
    /// (<see cref="MakeAsync"/>), its mark naming <paramref name="address"/> (<see cref="WorktreeAddress.OfCopy"/>) - with the commit its
    /// HEAD names; the commit null where it names none, as in one whose making was cut before git had written its files, or git reads no repository there. Null
    /// where none is there: nothing, a linked worktree of git's, as an earlier version made its copies, or a repository of anyone else's.
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout, as git spells its root.</param>
    /// <param name="address">The copy's address.</param>
    /// <param name="path">The directory.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <exception cref="HarnessException">The main checkout could not be asked where it keeps its objects (<see cref="GitFailure.Exit"/>).</exception>
    public async Task<GitWorktree?> CopyAtAsync(string mainCheckoutRoot, WorktreeAddress address, string path, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);

        if (AgentRepositoryMark.OfMet(_fileSystem, path) is not { } mark || !Names(mark, mainCheckoutRoot, address))
        {
            return null;
        }

        var objects = await AgentRepositoryMark.ObjectsOfAsync(_gitClient, _fileSystem, mainCheckoutRoot, cancellationToken).ConfigureAwait(false);

        if (!mark.IsMadeFrom(_fileSystem, path, mainCheckoutRoot, objects))
        {
            return null;
        }

        // Its own word alone: of a copy git takes for no repository any more, git may answer for the one above it, the main checkout.
        string? stands = null;

        try
        {
            stands = await _gitClient.GetLocationAtHeadAsync(path, cancellationToken).ConfigureAwait(false) is ({ Prefix.Length: 0 } location, { } head)
                && PathContainment.AreSame(location.GitDirectory, _fileSystem.ResolveLinks(Path.Combine(path, ".git")), PathCase.Compared) ? head : null;
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex) && ex.Untold is null)
        {
            // One git cannot be asked of stands on no commit: whoever needs it makes it again, whose making says what git says.
        }

        return new GitWorktree(path, stands, null, IsMain: false, IsBare: false);
    }

    /// <summary>
    /// The copies in <paramref name="directory"/> or in a directory of it, where a run keeps them (<see cref="CopyAtAsync"/>), told by the mark each carries and the
    /// place it stands at, through no link.
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout, as git spells its root.</param>
    /// <param name="directory">The directory.</param>
    /// <param name="addressOf">The address a copy at a place has.</param>
    public IReadOnlyList<string> CopiesIn(string mainCheckoutRoot, string directory, Func<string, WorktreeAddress> addressOf)
    {
        ArgumentNullException.ThrowIfNull(addressOf);

        return [.. Below(directory).SelectMany(child => Below(child).Prepend(child))
            .Where(child => AgentRepositoryMark.OfMet(_fileSystem, child) is { } mark && Names(mark, mainCheckoutRoot, addressOf(child)))];

        IEnumerable<string> Below(string place)
            => _fileSystem.KindAtName(place) != PathKind.Directory ? [] : [.. _fileSystem.EnumerateDirectories(place).Select(Path.TrimEndingDirectorySeparator)];
    }

    /// <summary>
    /// The agents' repositories of the main checkout at <paramref name="mainCheckoutRoot"/> below
    /// <paramref name="worktreesDirectory"/>, in the order of their addresses: each directory two below the root, in a
    /// directory that is no tree itself, that <see cref="IsAtAsync"/> takes for one - a directory taken away while git is
    /// asked about it being none (<see cref="UnlessTakenAwayAsync"/>).
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout, as git spells its root.</param>
    /// <param name="worktreesDirectory">The worktrees root, as configured.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <exception cref="HarnessException">
    /// A directory could not be looked in (<see cref="HarnessExit.FileFailed"/>), or git could not be asked (<see cref="GitFailure.Exit"/>) about one that
    /// still holds its <c>.git</c>, or about the main checkout: never read as none there.
    /// </exception>
    /// <exception cref="ProgramStartException">git could not be started in a directory that still holds its <c>.git</c>.</exception>
    public async Task<IReadOnlyList<AgentRepositoryFound>> ListUnderAsync(string mainCheckoutRoot, string worktreesDirectory, CancellationToken cancellationToken)
    {
        // A root that could not be looked at is listed, and raises what kept it: never read as none there.
        if (!_fileSystem.IsDirectoryOrUnlooked(worktreesDirectory))
        {
            return [];
        }

        var candidates = new List<AgentRepositoryFound>();

        foreach (var group in Directories(worktreesDirectory).Where(group => !WorktreeInspector.HoldsOwnGit(_fileSystem, group)))
        {
            foreach (var tree in Directories(group).Where(tree => _fileSystem.IsDirectoryOrUnlooked(Path.Combine(tree, ".git"))))
            {
                candidates.Add(new AgentRepositoryFound(WorktreeAddress.Nested(Path.GetFileName(group), Path.GetFileName(tree)), tree));
            }
        }

        if (candidates.Count == 0)
        {
            return [];
        }

        var objects = await AgentRepositoryMark.ObjectsOfAsync(_gitClient, _fileSystem, mainCheckoutRoot, cancellationToken).ConfigureAwait(false);
        var found = new List<AgentRepositoryFound>();

        foreach (var candidate in candidates)
        {
            // One being deleted is passed over: what is left of it is nobody's to work in or read.
            if (!DeletionBegan(mainCheckoutRoot, candidate.Address, candidate.Path) && await IsOneAsync(mainCheckoutRoot, candidate.Address, candidate.Path, () => Task.FromResult(objects), cancellationToken).ConfigureAwait(false))
            {
                found.Add(candidate);
            }
        }

        return [.. found.OrderBy(repository => repository.Address.Name, StringComparer.Ordinal)];

        IEnumerable<string> Directories(string directory)
        {
            try
            {
                return [.. _fileSystem.EnumerateDirectories(directory).Select(Path.TrimEndingDirectorySeparator)];
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                throw WorktreeInspector.CouldNotBeLookedIn(directory, ex);
            }
        }
    }

    /// <summary>
    /// Whether the directory at <paramref name="path"/> carries the mark naming the main checkout and
    /// <paramref name="address"/>, and borrows the objects <paramref name="objects"/> names - the main checkout's, asked of
    /// it only once the mark is read - the mark read by the tool itself (<see cref="AgentRepositoryMark.Read"/>) and the
    /// borrowing asked of git in the directory unless it is taken away meanwhile (<see cref="UnlessTakenAwayAsync"/>), each
    /// asked once in an engine's session, which keeps the mark of a directory
    /// that borrows the objects of the main checkout it names (<see cref="SessionTrees.LentMarkOf"/>), as the locator does.
    /// </summary>
    private async Task<bool> IsOneAsync(string mainCheckoutRoot, WorktreeAddress address, string path, Func<Task<string>> objects, CancellationToken cancellationToken)
    {
        // Nothing an engine's session holds marks a tree, or makes or deletes one, but the one owner of the making and the
        // deleting of trees, which drops what the session knew of it (SessionTrees.Forget): a mark the session kept is the
        // directory's still, which the session serves only while the directory holds its .git - one taken away meanwhile
        // is none, as it is below.
        var known = SessionTrees.OfSession();

        if (known?.LentMarkOf(path, _fileSystem) is { } kept)
        {
            return Names(kept, mainCheckoutRoot, address);
        }

        var stamp = known is null ? null : SessionTrees.StampOf(path, _fileSystem);

        return await UnlessTakenAwayAsync(mainCheckoutRoot, address, path, AskedAsync).ConfigureAwait(false);

        async Task<bool> AskedAsync()
        {
            // Read by the tool itself through the directory's .git held: one taken away meanwhile holds no mark. An agent's tree is
            // the work's, so a .git that is a link there is refused, never followed.
            if (AgentRepositoryMark.Read(_fileSystem, path, workWrites: _ => true) is not { } mark || !Names(mark, mainCheckoutRoot, address))
            {
                return false;
            }

            // The main checkout's own answer is asked outside the directory: one it cannot give fails the asking, whatever
            // became of the directory.
            var borrowed = await objects().ConfigureAwait(false);

            if (!await AgentRepositoryMark.BorrowsAsync(_gitClient, path, borrowed, cancellationToken).ConfigureAwait(false))
            {
                return false;
            }

            known?.KeepLentMark(path, mark, borrowed, stamp);
            return true;
        }
    }

    /// <summary>
    /// What <paramref name="ask"/> - a question put to git in the directory at <paramref name="path"/> - answers, or no where
    /// the directory is taken away while git is asked: a deletion that runs meanwhile - another command's, a person's, the
    /// engine's own of an agent that only read once its work is over, which runs beside the run's next steps - can take the
    /// directory from under git, which then cannot be started in it or cannot read it, and the failure that brings is the
    /// deletion's, never the asking's. Told as a directory holding no <c>.git</c> of its own once git failed, which is none
    /// as one that held none before git was asked is, or as one whose deletion is noted to have begun (<see cref="DeletionBegan"/>), which has part of it still: a failure in any other directory that still holds its <c>.git</c> is git's,
    /// raised, never read as no. Linux and macOS take a directory a process works in from under it; Windows refuses that
    /// deletion, and takes it only before git starts.
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout.</param>
    /// <param name="address">The directory's address there.</param>
    /// <param name="path">The directory git is asked in.</param>
    /// <param name="ask">The question.</param>
    private async Task<bool> UnlessTakenAwayAsync(string mainCheckoutRoot, WorktreeAddress address, string path, Func<Task<bool>> ask)
    {
        try
        {
            return await ask().ConfigureAwait(false);
        }
        catch (Exception ex) when ((KnownCauses.Answerable(ex) || KnownCauses.FileFailure(ex) || ex is ProgramStartException)
            && (!WorktreeInspector.HoldsOwnGitOrUnlooked(_fileSystem, path) || DeletionBegan(mainCheckoutRoot, address, path)))
        {
            return false;
        }
    }

    /// <summary>Whether <paramref name="mark"/> names the main checkout and <paramref name="address"/>.</summary>
    private bool Names(AgentRepositoryMark mark, string mainCheckoutRoot, WorktreeAddress address)
        => string.Equals(mark.Agent, address.Name, StringComparison.Ordinal)
            && mark.MainCheckout.Length > 0
            && PathContainment.AreSame(mark.MainCheckout, mainCheckoutRoot, PathCase.Compared);

    /// <summary>
    /// What an agent's repository is made from (<see cref="AgentRepositorySource"/>), asked of the main checkout at
    /// <paramref name="mainCheckoutRoot"/> by one git; null where git could not tell all of it - a checkout with no commit
    /// yet among them - which <see cref="MakeAsync"/> then asks piece by piece, to say what could not be read.
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout, as git spells its root.</param>
    /// <param name="commit">The commit it is made at, by its whole id; the main checkout's HEAD where null.</param>
    /// <param name="cancellationToken">Stops git.</param>
    public async Task<AgentRepositorySource?> SourceAsync(string mainCheckoutRoot, string? commit, CancellationToken cancellationToken)
    {
        var stamp = SessionTrees.StampOf(mainCheckoutRoot, _fileSystem);
        var asked = await _gitClient.RunAsync(mainCheckoutRoot, [.. StoreAsked, $"{commit ?? "HEAD"}^{{commit}}"], cancellationToken: cancellationToken).ConfigureAwait(false);

        return asked.Succeeded && asked.OutputLines is [var common, var format, var shallow, var head] && GitObjectId.IsWhole(head)
            ? new AgentRepositorySource(head, common, format, shallow == "true", stamp)
            : null;
    }

    /// <summary>The question of where a repository keeps its objects, in what format, and whether its history is cut short.</summary>
    private static readonly string[] StoreAsked = ["rev-parse", "--path-format=absolute", "--git-common-dir", "--show-object-format", "--is-shallow-repository"];

    /// <summary>
    /// Makes the repository the agent at <paramref name="address"/> works in at <paramref name="path"/>, checked out at
    /// <paramref name="commit"/>, else at the main checkout's HEAD: the commit is kept alive first, and nothing is made where it cannot be; anything that fails after
    /// takes back what was made, the directory and the keepalive, and says what of either could not be.
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout, as git spells its root.</param>
    /// <param name="address">The agent's address, <c>orchestrator/agent</c>.</param>
    /// <param name="path">Where the repository goes, which must not exist; its parent must.</param>
    /// <param name="cancellationToken">
    /// Stops git. Callers pass none once the keepalive could be written: a repository half made is taken back, and
    /// taking it back is never interrupted.
    /// </param>
    /// <param name="from">What it is made from, as the caller asked it a moment before, for the making (<see cref="SourceAsync"/>); null where it asked none, and it is asked here.</param>
    /// <param name="commit">The commit it is made at, by its whole id; the main checkout's HEAD where null.</param>
    /// <exception cref="UntoldPathException">Where the way to the copy leads cannot be told past a place, which is named: never answered as a copy that could not be made.</exception>
    public async Task<AgentRepositoryMade> MakeAsync(string mainCheckoutRoot, WorktreeAddress address, string path, CancellationToken cancellationToken, AgentRepositorySource? from = null, string? commit = null)
    {
        ArgumentNullException.ThrowIfNull(address);

        // What the repository is made from, asked of the main checkout before anything is written: its HEAD, where its objects
        // are, their format, whether its history is cut short, and the settings its included configuration would carry wrong.
        if ((from ?? await SourceAsync(mainCheckoutRoot, commit, cancellationToken).ConfigureAwait(false)) is not { } source)
        {
            if (await _gitClient.ResolveCommitAsync(mainCheckoutRoot, commit ?? "HEAD", cancellationToken).ConfigureAwait(false) is not { } alone)
            {
                return Refused(
                    commit is not null ? $"'{ReportText.Printable(mainCheckoutRoot)}' holds no commit {ReportText.Commit(commit)}, which {Made(address)} is made at. Nothing was created."
                    : $"'{ReportText.Printable(mainCheckoutRoot)}' has no commit yet, and {Made(address)} is made at the "
                    + "main checkout's HEAD; commit something there first. Nothing was created.");
            }

            var stamp = SessionTrees.StampOf(mainCheckoutRoot, _fileSystem);
            var asked = await _gitClient.RunAsync(mainCheckoutRoot, StoreAsked, cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!asked.Succeeded || asked.OutputLines is not [var directory, var ids, var cut])
            {
                return Failed(address, path, $"where the main checkout keeps its objects, and in what format, could not be read: {asked.FailureSentence} Nothing was created.", git: !asked.NotAsked, held: asked.HeldBy);
            }

            source = new AgentRepositorySource(alone, directory, ids, cut == "true", stamp);
        }

        var (head, spelled, format, shallow, _) = source;

        // Its common directory as git printed it, never trimmed, made whole by the one reading of a place git prints: one no
        // reader can tell is refused, never trimmed into another place.
        string common;

        try
        {
            common = GitClient.Placed(spelled, $"for the common directory of '{ReportText.Printable(mainCheckoutRoot)}'", GitPlaceRemedy.Moving("that git directory"));
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return Failed(address, path, $"{ex.Message} Nothing was created.");
        }

        // Where the main checkout keeps its objects is what an engine's session asks once of it (AgentRepositoryMark.ObjectsOfAsync).
        SessionTrees.OfSession()?.KeepObjects(mainCheckoutRoot, Path.Join(common, "objects"), source.Stamp);

        var (read, unread) = await ConfiguredAsync(mainCheckoutRoot, cancellationToken).ConfigureAwait(false);

        if (read is not { } configured)
        {
            return Failed(address, path, $"{unread} Nothing was created.");
        }

        string storage;

        try
        {
            storage = StorageOf(mainCheckoutRoot, common, configured);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return Failed(address, path, $"{ex.Message} Nothing was created.");
        }

        // A place inside the main checkout is reached as the system has it, by handles held from the main checkout's root: a
        // link on the way - one a work over the main checkout made - would have the directory made, and git make the
        // repository, wherever it leads, into the main checkout's git directory among it.
        string? link;

        try
        {
            link = Inside(mainCheckoutRoot, path) ? UnfollowedFiles.LinkOnTheWay(_fileSystem, Path.GetFullPath(mainCheckoutRoot), Path.GetFullPath(path), itself: true) : null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return Failed(address, path, $"the way to it could not be held from the main checkout's root: {ReportText.Sentence(ex.Message)} Nothing was created.", KnownCauses.UnplacedCode(ex), git: false);
        }

        if (link is not null)
        {
            return Refused(
                $"'{ReportText.Printable(link)}', on the way to '{ReportText.Printable(path)}', where {Made(address)} is made, "
                + "is a link, which the making would follow wherever it leads - into the main checkout's git directory, or out of it: "
                + "remove it, or make it a directory. Nothing was created.");
        }

        // The keepalive first, and fatal: the repository holds no ref the main checkout's gc reads, and one made at a commit
        // nothing keeps alive would lose it to the first prune once the main checkout's branch moves on.
        if (await WorktreeKeepalive.WriteBaseAsync(_gitClient, mainCheckoutRoot, address.Name, head, cancellationToken).ConfigureAwait(false) is { } unkept)
        {
            return Failed(
                address,
                path,
                $"the commit it is made at, {ReportText.Commit(head)}, could not be kept alive in the main checkout as '{WorktreeKeepalive.BaseRef(address.Name)}': "
                + $"{ReportText.Sentence(unkept)} Nothing was created.");
        }

        string? failure;
        AgentRepositoryProof? proved = null;
        IReadOnlyList<string>? submodules = null;
        var failed = GitFailure.Exit;
        var git = true;
        LaunchHold? held = null;

        try
        {
            (failure, proved, submodules) = await BuildAsync(mainCheckoutRoot, address, path, head, common, storage, format, shallow, configured, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Stop(ex) || KnownCauses.Answerable(ex) || ex is ProgramStartException)
        {
            // A git that did not start among them: its directory is there and holds no repository yet, which left behind
            // would be refused as no worktree by every making after this one.
            failure = ex.Message;
            failed = KnownCauses.CodeOfWhatStopped(ex);
            git = Unanswered.Is(ex);
            held = LaunchHold.Of(ex);
        }

        return failure is null
            ? new AgentRepositoryMade(head, null, proved, submodules)
            : Failed(address, path, $"{ReportText.Sentence(failure)} {await TakeBackAsync(mainCheckoutRoot, address, path).ConfigureAwait(false)}", failed, git, held);
    }

    /// <summary>
    /// Makes the repository once its commit is kept alive, the submodules its commit records placed in it last
    /// (<see cref="AgentSubmodules"/>); why it could not be, or null where it was made and checked, with
    /// what the check proved of it. A link
    /// made on the way since the look, or any other file failure met, is raised in the code of a file failure
    /// (<see cref="HarnessExit.FileFailed"/>), for the making to end in.
    /// </summary>
    private async Task<(string? Failure, AgentRepositoryProof? Proved, IReadOnlyList<string>? Submodules)> BuildAsync(
        string mainCheckoutRoot,
        WorktreeAddress address,
        string path,
        string head,
        string common,
        string storage,
        string format,
        bool shallow,
        IReadOnlyDictionary<string, string> configured,
        CancellationToken cancellationToken)
    {
        // Its directory inside the main checkout made by handles held from the root, never by its names: a link made on the
        // way since it was looked at is refused, never followed.
        if (Inside(mainCheckoutRoot, path))
        {
            try
            {
                UnfollowedFiles.CreateDirectory(_fileSystem, Path.GetFullPath(mainCheckoutRoot), Path.GetFullPath(path));
            }
            catch (LinkOnTheWayException ex)
            {
                // A link on the way to the harness's own place is a file failure it met there: the making ends in that code, in
                // its own words.
                throw KnownCauses.UnplacedInOtherWords(ex, _ => $"'{ReportText.Printable(ex.Link)}', on the way to it, became a link once it was looked at, which the making never follows");
            }
        }
        else
        {
            _fileSystem.CreateDirectory(path);
        }

        if (await LaidAsync(mainCheckoutRoot, address, path, common, storage, format, shallow, configured, cancellationToken).ConfigureAwait(false) is { } unlaid)
        {
            return (unlaid, null, null);
        }

        var objects = Path.Join(common, "objects");

        // What its own files hold before git is asked anything it answers from them: what the check below finds holds for as
        // long as they hold it.
        var stamp = SessionTrees.StampOf(path, _fileSystem);

        var checkedOut = await _gitClient
            .RunAsync(path, ["checkout", "--quiet", "--detach", head], cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (!checkedOut.Succeeded)
        {
            return (GitFailure.Said($"git could not check out {ReportText.Commit(head)} in it: {checkedOut.FailureMessage}", checkedOut), null, null);
        }

        // git's exit codes are not taken as proof: a hook, a filter or a scanner can take the tree away between git's
        // success and here, and what is reported made must be there, at its commit, borrowing the main checkout's objects.
        if (!_fileSystem.IsDirectoryOrRaise(path))
        {
            return ($"git reported it made, but '{ReportText.Printable(path)}' does not exist", null, null);
        }

        var (location, at) = await _gitClient.GetLocationAtHeadAsync(path, cancellationToken).ConfigureAwait(false);

        if (at != head)
        {
            return ($"it was checked out at {ReportText.Commit(head)}, and its HEAD reads {(at is null ? "no commit" : ReportText.Commit(at))}", null, null);
        }

        if (!await AgentRepositoryMark.BorrowsAsync(_gitClient, path, objects, cancellationToken).ConfigureAwait(false))
        {
            return ($"git does not read the main checkout's objects, '{ReportText.Printable(objects)}', from it", null, null);
        }

        // Its submodules last, and only where its commit names any: the file was checked out a moment ago, and nothing of the
        // work's has run here. A sparse checkout may leave the file out, so git is asked there.
        IReadOnlyList<string>? submodules = null;

        if (_fileSystem.IsFileOrUnlooked(Path.Combine(path, AgentSubmodules.FileName)) || SparseSettings.Any(configured.ContainsKey))
        {
            var listed = await _submodules.ListAsync(mainCheckoutRoot, common, head, cancellationToken).ConfigureAwait(false);

            if (await _submodules.PlaceAsync(address.Name, path, common, listed, discards: false, cancellationToken).ConfigureAwait(false) is { } unplaced)
            {
                return (unplaced, null, null);
            }

            submodules = [.. _submodules.SaidIn(path, listed)];

            // Naming them in its configuration is the tool's own write, which says nothing else of where git places it.
            stamp = stamp is null ? null : SessionTrees.StampOf(path, _fileSystem);
        }

        return (null, stamp is not null && stamp.Borrows(objects) && location is { Prefix.Length: 0 } ? new AgentRepositoryProof(new AgentRepositoryMark(mainCheckoutRoot, address.Name), location, stamp) : null, submodules);
    }

    /// <summary>
    /// Lays out the git directory of the repository at <paramref name="path"/>, whose HEAD names no commit yet: git's own making of it, the main
    /// checkout's objects borrowed, the configuration, and where the history is cut and what a sparse checkout holds as in the main checkout.
    /// Why git could not; null where it is laid.
    /// </summary>
    private async Task<string?> LaidAsync(
        string mainCheckoutRoot,
        WorktreeAddress address,
        string path,
        string common,
        string storage,
        string format,
        bool shallow,
        IReadOnlyDictionary<string, string> configured,
        CancellationToken cancellationToken)
    {
        var gitDirectory = Path.Combine(path, ".git");

        if (await MadeByGitAsync(address, path, format, cancellationToken).ConfigureAwait(false) is { } unmade)
        {
            return unmade;
        }

        var objects = Path.Join(common, "objects");

        // Absolute, the main checkout's object directory made whole: a relative one would follow the tree if it moved.
        _fileSystem.WriteAllTextAtomic(Path.Combine(gitDirectory, "objects", "info", "alternates"), objects + "\n", cancellationToken);
        _fileSystem.WriteAllTextAtomic(Path.Combine(gitDirectory, "config"), Configuration(_fileSystem.ReadAllText(Path.Combine(gitDirectory, "config")), mainCheckoutRoot, address, path, common, storage, configured), cancellationToken);

        // A history cut short in the main checkout is cut short in the same places here, or every walk past the cut would
        // look for parents neither store holds.
        if (shallow)
        {
            _fileSystem.CopyFile(Path.Combine(common, "shallow"), Path.Combine(gitDirectory, "shallow"));
        }

        // The main checkout's sparse patterns, which this repository's own configuration turns on as there (Configuration).
        var sparse = Path.Combine(common, "info", "sparse-checkout");

        if (_fileSystem.IsFileOrUnlooked(sparse))
        {
            _fileSystem.CreateDirectory(Path.Combine(gitDirectory, "info"));
            _fileSystem.CopyFile(sparse, Path.Combine(gitDirectory, "info", "sparse-checkout"));
        }

        _gitClient.Laid(path, common);

        return null;
    }

    /// <summary>
    /// Has git make the repository at <paramref name="path"/>, by <c>git init</c>: in place, or - of a copy, whose place a leg may have run over in this process, where git
    /// over the leg's tree is let make no repository again - beside it, moved in beside what stands (<see cref="RepositoryBeside"/>). Why git could not; null where it did.
    /// </summary>
    private async Task<string?> MadeByGitAsync(WorktreeAddress address, string path, string format, CancellationToken cancellationToken)
    {
        // No template: a template's hooks and files are no part of the repository. The files ref format, which every
        // git reads, whatever the user's configuration asks of a new repository. It runs in the repository it makes, not in
        // the main checkout: a main checkout the tool has pinned - every launch of the same process pins it - would name its
        // own git directory to git, and git would make the repository there, silently, instead of at this path.
        string[] arguments = ["-c", "init.defaultRefFormat=files", "init", "--quiet", "--template=", $"--object-format={format}"];
        GitCommandResult made;

        if (address.IsCopy)
        {
            made = await RepositoryBeside
                .MakeAsync(_gitClient, _fileSystem, within: null, path, arguments, fills: false, cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            made = await _gitClient.MakeRepositoryAsync(path, arguments, cancellationToken).ConfigureAwait(false);
        }

        return made.Succeeded ? null : GitFailure.Said($"git could not make it: {made.FailureMessage}", made);
    }

    /// <summary>
    /// Puts the git directory of the copy at <paramref name="path"/> back as its making lays it, whatever ran in the copy left there - a tag, a
    /// branch, a setting, a hook, an exclusion, a record of a worktree - with where the main checkout's history is cut as it is now. Its index goes too, for the
    /// caller to make anew (<see cref="IndexOf"/>). Kept is what its submodules' repositories are in, which
    /// are placed after (<see cref="AgentSubmodules.PlaceMovedAsync"/>). HEAD names no commit once it is done, nor where it stopped part way, so a copy cut short here is made again.
    /// Why it could not be; null where it was.
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout, whose objects it borrows.</param>
    /// <param name="address">The copy's address.</param>
    /// <param name="path">The copy's root.</param>
    /// <param name="commit">The commit it is to stand on, one the main checkout holds.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <exception cref="IOException">A file of it could not be removed or written.</exception>
    /// <exception cref="HarnessException">Where the main checkout keeps its objects or its large files is no place a reader can tell.</exception>
    public async Task<string?> PutBackAsync(string mainCheckoutRoot, WorktreeAddress address, string path, string commit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);

        if (await SourceAsync(mainCheckoutRoot, commit, cancellationToken).ConfigureAwait(false) is not { } source)
        {
            return "where the main checkout keeps its objects, and in what format, could not be read";
        }

        var common = GitClient.Placed(source.CommonDirectory, $"for the common directory of '{ReportText.Printable(mainCheckoutRoot)}'", GitPlaceRemedy.Moving("that git directory"));
        var (read, unread) = await ConfiguredAsync(mainCheckoutRoot, cancellationToken).ConfigureAwait(false);

        if (read is not { } configured)
        {
            return unread;
        }

        var storage = StorageOf(mainCheckoutRoot, common, configured);
        Empty(_fileSystem, path, Path.Combine(path, ".git"));

        return await LaidAsync(mainCheckoutRoot, address, path, common, storage, source.ObjectFormat, source.Shallow, configured, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The git that makes the index of a copy whose git directory was emptied anew: every file <paramref name="commit"/> holds, each read and told from it by what it
    /// holds. An index a leg wrote says of a file it changed that git need not look at it - by a mark, or by how the file stood - so none of it is ever taken over. No file is
    /// written, so one that is as the commit has it stays as old as it is and builds in the copy stay incremental; HEAD names no commit still.
    /// </summary>
    /// <param name="commit">The commit the copy's files were checked out of.</param>
    internal static string[] IndexOf(string commit) => ["reset", commit, "--", "."];

    /// <summary>
    /// Empties the git directory at <paramref name="gitDirectory"/>, below <paramref name="root"/>, of all but what holds the repositories of its
    /// submodules and the tool's own mirror of it (<see cref="GitMirrors.PlaceName"/>), which this process may hold: HEAD first, so what is left of one cut short stands on no commit; every entry through no link.
    /// </summary>
    internal static void Empty(IFileSystem fileSystem, string root, string gitDirectory)
    {
        UnfollowedFiles.Delete(fileSystem, root, Path.Combine(gitDirectory, "HEAD"));

        foreach (var name in fileSystem.EnumerateNames(gitDirectory).ToList())
        {
            var entry = Path.Combine(gitDirectory, name);
            var kind = fileSystem.KindOf(entry);

            // The mirror the tool's own git runs over is synced from what is laid here before each git, as from any change of the tree's.
            if (kind == PathKind.Directory && name is "modules" or GitMirrors.PlaceName)
            {
                continue;
            }

            if (kind == PathKind.File)
            {
                UnfollowedFiles.Delete(fileSystem, root, entry);
            }
            else
            {
                UnfollowedFiles.DeleteDirectory(fileSystem, root, entry);
            }
        }
    }

    /// <summary>
    /// Has the history of the repository at <paramref name="path"/> cut where the main checkout's is now, beside where it is cut already: a fetch there since it was made
    /// may have cut it at a commit the tree is moved to, past which a walk would look for parents neither store holds. Nothing where the main checkout's history is whole.
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout, whose objects it borrows.</param>
    /// <param name="path">The repository's root.</param>
    /// <param name="cancellationToken">Stops git.</param>
    public async Task CutAsThereAsync(string mainCheckoutRoot, string path, CancellationToken cancellationToken)
    {
        if (_fileSystem.KindOf(Path.Combine(path, ".git")) != PathKind.Directory
            || await SourceAsync(mainCheckoutRoot, null, cancellationToken).ConfigureAwait(false) is not { Shallow: true } source)
        {
            return;
        }

        var common = GitClient.Placed(source.CommonDirectory, $"for the common directory of '{ReportText.Printable(mainCheckoutRoot)}'", GitPlaceRemedy.Moving("that git directory"));
        var own = Path.Combine(path, ".git", "shallow");
        string[] cut = _fileSystem.KindOf(own) == PathKind.File ? await LinesAsync(UnfollowedFiles.OpenRead(_fileSystem, path, own)).ConfigureAwait(false) : [];
        string[] all = [.. cut.Union(Lines(_fileSystem.ReadAllText(Path.Combine(common, "shallow"))), StringComparer.Ordinal)];

        if (all.Length > cut.Length)
        {
            UnfollowedFiles.Write(_fileSystem, path, own, stream => stream.Write(Encoding.ASCII.GetBytes(string.Concat(all.Select(line => line + "\n")))));
        }

        static string[] Lines(string text) => text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        async Task<string[]> LinesAsync(Stream opened)
        {
            using var reader = new StreamReader(opened);
            return Lines(await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false));
        }
    }

    /// <summary>
    /// The main checkout's settings that would be wrong in a repository made from it if they came through its included configuration, by name; or why they could not be read.
    /// </summary>
    private async Task<(IReadOnlyDictionary<string, string>? Configured, string? Unread)> ConfiguredAsync(string mainCheckoutRoot, CancellationToken cancellationToken)
    {
        var settings = await _gitClient
            .RunAsync(mainCheckoutRoot, ["config", "--null", "--get-regexp", @"^(extensions\.partialclone|core\.(worktree|sparsecheckout|sparsecheckoutcone)|lfs\.storage)$"], cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        // git answers 1 where no key matches.
        return !settings.Succeeded && (settings.ExitCode != 1 || settings.TimedOut) ? (null, GitFailure.Said($"the main checkout's configuration could not be read: {settings.FailureSentence}", settings))
            : (settings.Succeeded ? Values(settings.StandardOutput) : new Dictionary<string, string>(StringComparer.Ordinal), null);
    }

    /// <summary>
    /// The main checkout's large-file store, as git-lfs reads it there: its value as git printed it, never trimmed, from
    /// the common directory where relative to git-lfs - rooted with no drive too on Windows, \x or /x, which git-lfs
    /// joins below it (fs/fs.go, New) - made whole by the one reading of a place git prints: one no reader can tell is
    /// refused, never trimmed into another store.
    /// </summary>
    private static string StorageOf(string mainCheckoutRoot, string common, IReadOnlyDictionary<string, string> configured)
        => configured.TryGetValue(LargeFileStoreSetting, out var named)
            ? GitClient.Placed(named, $"for {LargeFileStoreSetting} of '{ReportText.Printable(mainCheckoutRoot)}'", GitPlaceRemedy.Setting(LargeFileStoreSetting), from: common, rootedBelowFrom: true)
            : Path.Join(common, "lfs");

    /// <summary>
    /// The repository's configuration file: the main checkout's included first, then what <c>git init</c> probed of this file
    /// system, then the repository's own keys, each later one outranking what came before.
    /// </summary>
    /// <param name="probed">What <c>git init</c> wrote.</param>
    /// <param name="mainCheckoutRoot">The main checkout.</param>
    /// <param name="address">The agent's address.</param>
    /// <param name="path">The repository's root.</param>
    /// <param name="common">The main checkout's git directory, made whole.</param>
    /// <param name="storage">The main checkout's large-file store, made whole.</param>
    /// <param name="configured">The main checkout's settings that would be wrong here if they came through the include.</param>
    private static string Configuration(string probed, string mainCheckoutRoot, WorktreeAddress address, string path, string common, string storage, IReadOnlyDictionary<string, string> configured)
    {
        var text = new StringBuilder()
            .Append(GitConfigText.Section("include", [("path", Path.Join(common, "config"))]))
            .Append(probed.EndsWith('\n') ? probed : probed + "\n");

        // The logs of its refs, whatever the main checkout's configuration says: its HEAD stands on no branch, so a commit HEAD
        // was moved off is named by its log alone, where a deletion finds it (LeftCommits).
        List<(string, string)> core = [("logAllRefUpdates", "true")];

        // The main checkout's work tree, where its configuration names one, is not this repository's.
        if (configured.ContainsKey("core.worktree"))
        {
            core.Add(("worktree", path));
        }

        // Whether the main checkout is sparse, git keeps in a file of that work tree's own (config.worktree), which no include reads: said
        // here, or the whole repository would be written out for each agent.
        core.AddRange(from name in SparseSettings where configured.ContainsKey(name) select (name["core.".Length..], configured[name]));

        // A partial clone's objects are fetched as they are needed, and this repository needs them too: it lends itself the
        // promisor remote the main checkout names, and the repository format that reads the extension.
        if (configured.TryGetValue("extensions.partialclone", out var promisor))
        {
            core.Add(("repositoryformatversion", "1"));
        }

        text.Append(GitConfigText.Section("core", core));

        // No housekeeping of git's own starts here: an automatic gc or maintenance runs in the background, in a tree a deletion
        // removes, and writes files over commits the main checkout's store holds.
        text.Append(GitConfigText.Section("gc", [("auto", "0")]))
            .Append(GitConfigText.Section("maintenance", [("auto", "false")]))
            .Append(GitConfigText.Section("fetch", [("writeCommitGraph", "false")]));

        // The main checkout's large-file store, which the repository shares.
        text.Append(GitConfigText.Section("lfs", [("storage", storage)]));

        if (promisor is not null)
        {
            text.Append(GitConfigText.Section("extensions", [("partialClone", promisor)]));
        }

        return text.Append(new AgentRepositoryMark(mainCheckoutRoot, address.Name).Section).ToString();
    }

    /// <summary>
    /// Takes back a repository that could not be made whole: its directory, as a deletion takes one, that it began noted (<see cref="TreeGoneAsync"/>), and the keepalive written for it. Never
    /// interrupted. What it says follows the failure: that nothing was created, or what is left and how to remove it.
    /// </summary>
    private async Task<string> TakeBackAsync(string mainCheckoutRoot, WorktreeAddress address, string path)
    {
        var left = new List<string>();
        var finish = false;

        try
        {
            await TreeGoneAsync(mainCheckoutRoot, address, path, noted => finish = noted, TimeProvider.System).ConfigureAwait(false);
        }
        catch (LinkOnTheWayException ex)
        {
            left.Add($"'{ReportText.Printable(path)}' is reached through the link '{ReportText.Printable(ex.Link)}', which the take-back never follows: what is there was left as it stands");
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            left.Add($"'{ReportText.Printable(path)}' could not be removed: {ex.Message.TrimEnd('.')}; "
                + (finish ? $"'{ToolPackage.Command} {WorktreeService.DeleteCommand} {address.Name}' finishes it" : "delete it by hand"));
        }

        foreach (var (reference, why) in await WorktreeKeepalive.ForgetAsync(_gitClient, _fileSystem, mainCheckoutRoot, address.Name, CancellationToken.None).ConfigureAwait(false))
        {
            left.Add($"'{reference}' could not be removed: {why.TrimEnd('.')}; remove it with 'git update-ref -d {reference}'");
        }

        return left.Count == 0
            ? "What was made of it was taken back: nothing was created."
            : $"What was made of it was taken back, but {ReportText.Clauses(left, "and")}.";
    }

    /// <summary>
    /// Removes the tree at <paramref name="path"/>, a repository of its own no check of which is to be kept true, inside the main checkout and through no link (<see cref="DeleteDirectory"/>): once every git of the
    /// tool's in any process has let go of its mirror, none meeting it meanwhile (<see cref="IGitClient.HoldMirrorAsync"/>), and waiting for whatever else holds an entry of it for a moment
    /// (<see cref="FileHolds.RemoveTreeAsync"/>). Only what ends the command at once ends the wait.
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout.</param>
    /// <param name="address">Its address, for that it began to be noted (<see cref="IGitClient.DeletionBegins"/>); none noted where null, or of a copy.</param>
    /// <param name="path">The tree.</param>
    /// <param name="begins">Told, before anything goes, whether it was noted.</param>
    /// <param name="clock">Times the waits.</param>
    /// <param name="freed">Told how many bytes each file that goes frees; null where nobody counts.</param>
    /// <exception cref="LinkOnTheWayException">A link stands on the way; nothing is held, noted or removed.</exception>
    public async Task TreeGoneAsync(string mainCheckoutRoot, WorktreeAddress? address, string path, Action<bool> begins, TimeProvider clock, HeldFreed? freed = null)
    {
        // Through a link, what stands there is another's: the removal refuses it, before anything is held or noted of it.
        if (Inside(mainCheckoutRoot, path) && UnfollowedFiles.LinkOnTheWay(_fileSystem, Path.GetFullPath(mainCheckoutRoot), Path.GetFullPath(path), itself: true) is not null)
        {
            DeleteDirectory(mainCheckoutRoot, path);

            return;
        }

        var (_, hold) = await _gitClient.HoldMirrorAsync(path, writes: null, FileHolds.StopOf(CancellationToken.None)).ConfigureAwait(false);

        using (hold)
        {
            begins(address is { IsNested: true } && Noted(address));
            await FileHolds.RemoveTreeAsync(path, () => DeleteDirectory(mainCheckoutRoot, path, freed), Waits.Told, clock, CancellationToken.None).ConfigureAwait(false);
        }

        // One that cannot be noted goes all the same: nothing was to be made here, and what is left of it is said.
        bool Noted(WorktreeAddress nested)
        {
            try
            {
                return _gitClient.DeletionBegins(path, mainCheckoutRoot, nested.Name);
            }
            catch (Exception unnoted) when (KnownCauses.Unplaced(unnoted))
            {
                return false;
            }
        }
    }

    /// <summary>Deletes the directory a repository was made in, inside the main checkout by handles held from its root, as it was made: a link on the way is never followed.</summary>
    /// <param name="mainCheckoutRoot">The main checkout.</param>
    /// <param name="path">The directory; nothing where none is there.</param>
    /// <param name="freed">Told how many bytes each file that goes frees; null where nobody counts.</param>
    public void DeleteDirectory(string mainCheckoutRoot, string path, HeldFreed? freed = null)
    {
        if (Inside(mainCheckoutRoot, path))
        {
            UnfollowedFiles.DeleteDirectory(_fileSystem, Path.GetFullPath(mainCheckoutRoot), Path.GetFullPath(path), freed);
        }
        else
        {
            _fileSystem.DeleteDirectory(path);
        }

        _gitClient.TakenAway(path);
    }

    /// <summary>What <c>git config --null --get-regexp</c> answered, by key: the last of a key's values, which is the one git reads.</summary>
    private static Dictionary<string, string> Values(string output)
        => output
            .Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(entry => entry.Split('\n', 2))
            .GroupBy(pair => pair[0], StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Last() is [_, var value] ? value : string.Empty, StringComparer.Ordinal);

    /// <summary>What is made, as a sentence names it: the repository an agent works in, or a copy the engine keeps (<see cref="WorktreeAddress.IsCopy"/>).</summary>
    private static string Made(WorktreeAddress address) => address.IsCopy ? "the copy" : $"the repository '{address.Name}' works in";

    private static AgentRepositoryMade Refused(string message) => new(null, CommandOutcome.Refused(message));

    /// <summary>
    /// Whether <paramref name="path"/> is strictly inside the main checkout at <paramref name="mainCheckoutRoot"/>, by the one
    /// rule of whether two paths are one place (<see cref="PathCase.Compared"/>): a path spelt in another letter case
    /// where the system takes one for another is inside, so the way to it is walked and made by handles all the same.
    /// </summary>
    private static bool Inside(string mainCheckoutRoot, string path)
        => PathContainment.IsStrictlyInside(Path.GetFullPath(mainCheckoutRoot), Path.GetFullPath(path), PathCase.Compared);

    /// <summary>
    /// The repository could not be made, in <paramref name="exitCode"/>: git's failing (<see cref="GitFailure.Exit"/>)
    /// where none is given, a file failure of the harness's own in its code (<see cref="KnownCauses.UnplacedCode"/>).
    /// </summary>
    private static AgentRepositoryMade Failed(WorktreeAddress address, string path, string message, int exitCode = GitFailure.Exit, bool git = true, LaunchHold? held = null)
        => new(null, CommandOutcome.Failed(exitCode, $"{(address.IsCopy ? "The copy" : $"The repository '{address.Name}' works in")} could not be made at '{ReportText.Printable(path)}': {message}") with { GitFailed = git, GitHeldBy = held });
}
