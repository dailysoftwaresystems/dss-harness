using System.Globalization;
using System.Text;
using DssHarness.Core.Application;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Worktrees;

/// <summary>Creating, listing and removing development worktrees.</summary>
public interface IWorktreeService : IUseCase
{
    /// <summary>Creates a worktree, generating its name when <paramref name="useRandomName"/> is set.</summary>
    /// <exception cref="HarnessException">
    /// The repository is not initialised, or git could not be reached.
    /// </exception>
    Task<WorktreeOutcome> CreateAsync(
        string startDirectory,
        string? name,
        bool useRandomName,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates the worktree at <paramref name="address"/>: a plain one, or an orchestrator's agent's, below the
    /// directory named for its orchestrator. Each name is held to worktrees.maxNameLength where the repository sets it,
    /// and the whole path to the path budget, as create-worktree holds a plain one.
    /// </summary>
    /// <param name="startDirectory">A directory in the repository.</param>
    /// <param name="address">The worktree's address.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <param name="commit">The commit an orchestrator's agent's is made at; the main checkout's HEAD where null, as every plain one is.</param>
    /// <exception cref="HarnessException">As for <see cref="CreateAsync"/>.</exception>
    Task<WorktreeOutcome> CreateAtAsync(
        string startDirectory,
        WorktreeAddress address,
        CancellationToken cancellationToken = default,
        string? commit = null);

    /// <summary>
    /// Removes a worktree, everything under it and git's record of it. Unless
    /// <paramref name="force"/> is set, it is refused and left untouched when deleting it would lose
    /// uncommitted changes, edits status cannot see, commits on no branch, tag, remote-tracking ref,
    /// newest stash or other worktree's HEAD, or a submodule repository's unpushed commits or stash;
    /// when it is locked or was moved by hand; and when git does not see it as a worktree of this
    /// repository. Ignored files, and ignored directories with everything in them, are deleted
    /// unchecked, except the evidence roots the configuration declares: one of those holding
    /// anything is refused unless <paramref name="deleteEvidence"/> is set, because a worktree's
    /// measurements are ignored precisely because they are not source, and losing them is silent.
    /// <paramref name="discardUncommitted"/> waives the uncommitted changes alone, which are then
    /// deleted with the worktree and counted in the outcome; every other check still runs. Once
    /// every check has passed, a worktree something holds part of is refused too, on Windows,
    /// where its removal would stop part way on it.
    /// <paramref name="force"/> skips every check, and that look, and overrides a lock.
    /// The mutation workers kept in the worktree go first, and those kept in each host's copy of it: one a sweep still
    /// running holds keeps the worktree, nothing of it removed, unless <paramref name="force"/> deletes it with that
    /// worker in it, as far as either can be removed.
    /// A link at the worktree's name is no worktree, wherever it leads: it is refused, saying where, and
    /// <paramref name="force"/> removes the link alone, so nothing it leads to - another worktree's work - is ever looked
    /// through, given to git or removed. A link at the directory an orchestrator's agent's is in is refused, forced or not:
    /// only the worktrees root itself may be one.
    /// </summary>
    /// <remarks>
    /// <paramref name="name"/> is an address: a plain worktree's name, or <c>orchestrator/agent</c>. A plain address with
    /// no .git of its own that holds worktrees below it - the directory named for an orchestrator, holding its agents' -
    /// is refused even with <paramref name="force"/>, since deleting it would delete each of them; one whose worktrees
    /// git cannot list is not deleted either. A worktree's own submodules and nested repositories never count.
    /// An agent's repository of its own is weighed the same way but for its commits - those made in it that no ref of the
    /// main checkout's reaches - and has no lock or record of git's; once its checks pass, git's status and its commits are
    /// looked at once more, a change or a commit come since refusing it with nothing removed, and it is deleted as a
    /// directory, its own git directory last. The records of the commit a worktree stood on (<see cref="WorktreeKeepalive"/>)
    /// are forgotten once its directory is gone.
    /// <para>
    /// A checked removal of one of git's linked worktrees is reversible until its files are gone: once every check has
    /// passed, git's status and the lock are looked at once more, then everything in it but its .git file is deleted
    /// (<see cref="IFileSystem.EmptyDirectory"/>, which reaches a path past 260 characters), and only then is git asked to
    /// remove it, with its record the one thing left for git to clear. Stopped part way, it is still a worktree git knows,
    /// its .git file and git's record of it there.
    /// </para>
    /// <para>
    /// The worktree of an orchestrator's live agent - one whose record names it at this address and is neither closed nor
    /// deleted - is refused unless <paramref name="force"/> is set, naming delete-agent, which deletes it with the agent:
    /// deleted here, the agent would be left naming a worktree that is gone. delete-agent itself asks with
    /// <paramref name="asItsAgent"/>.
    /// </para>
    /// </remarks>
    /// <param name="startDirectory">A directory in the repository.</param>
    /// <param name="name">The worktree's address.</param>
    /// <param name="force">Whether every check is skipped.</param>
    /// <param name="deleteEvidence">Whether the evidence roots it holds are deleted with it.</param>
    /// <param name="discardUncommitted">Whether its uncommitted changes are deleted with it.</param>
    /// <param name="asItsAgent">Whether delete-agent asks, deleting the worktree as part of deleting its agent.</param>
    /// <param name="taking">
    /// What the caller decides once every check of the deletion has passed and right before its first write - delete-agent's
    /// sweep of what its orchestrator's steps left running, so a deletion refused by its checks ends nothing; null where nothing
    /// is. It runs once at most: before the first removal of a tree that is there, before git's record of one gone already is
    /// cleared, and, where git holds no record of it either, before the commit it stood on is forgotten and its host copies
    /// removed - even where the deletion then answers that no worktree goes by the name. A copy a run or a sweep takes in
    /// the tree between the check and the removal still keeps the tree, after it ran: the deletion is then refused with what
    /// it ended already ended.
    /// </param>
    /// <param name="records">
    /// What the deletion this is one tree's part of reads once for all its trees - the copies hosts keep, and git's records of
    /// its worktrees, asked of a tree gone already; null where this tree is all it deletes.
    /// </param>
    /// <param name="within">
    /// The run of the caller's that holds the worktree already, as delete-agent's does, whose hold is not in the way of the
    /// deletion's own (<see cref="LockRequest.Within"/>); null where the caller holds nothing. Once every check has passed the
    /// deletion takes the worktree's run lock as the removal it is (<see cref="RunLock.RemovalCommand"/>) where no run holds it;
    /// not forced, a run at work in it, or a sweep of it, refuses it (<see cref="HarnessExit.Refused"/>), named, with nothing
    /// removed; forced, it goes on without the lock, saying which run held it or why that could not be told.
    /// </param>
    /// <param name="cancellationToken">Stops the deletion before its point of no return.</param>
    /// <exception cref="HarnessException">
    /// As for <see cref="CreateAsync"/>, or the path resolved outside the worktrees directory.
    /// </exception>
    Task<WorktreeOutcome> DeleteAsync(
        string startDirectory,
        string name,
        bool force,
        bool deleteEvidence,
        bool discardUncommitted = false,
        bool asItsAgent = false,
        Action? taking = null,
        RemovalRecords? records = null,
        RunId? within = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Makes a copy of <paramref name="commit"/> at <paramref name="path"/> to work on beside the main checkout at
    /// <paramref name="mainCheckoutRoot"/>, one no fold of the main tree moves: a repository of its own that borrows the main
    /// checkout's objects, made as an agent's is by their one owner (<see cref="AgentRepositories"/>) - so what runs in it writes
    /// its git directory as in an agent's tree, and git writes no record of it in the main checkout's, which work run there may have
    /// written - outside the worktrees root, nobody's to keep. A copy an earlier attempt left at the same path - a stop, a pause or a crash
    /// before it was taken away - is taken away first, as <see cref="RemoveCopyAsync"/> takes one, so making it again
    /// never meets what is there. What was made is looked for, never taken on git's word.
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout, whose objects the copy borrows.</param>
    /// <param name="path">Where the copy goes.</param>
    /// <param name="commit">The commit it is a copy of.</param>
    /// <param name="cancellationToken">Stops the making; what was made of it is taken back.</param>
    Task<WorktreeOutcome> CreateCopyAsync(string mainCheckoutRoot, string path, string commit, CancellationToken cancellationToken = default);

    /// <summary>
    /// Moves the copy at <paramref name="path"/> a <see cref="CreateCopyAsync"/> made to stand detached on
    /// <paramref name="commit"/> in place - what git tracks checked out as the commit holds it, whatever the copy held,
    /// what git ignores, its builds' outputs among it, left where it is - so builds run in it after stay incremental. Its git directory
    /// is put back as its making laid it, refs, tags, configuration and hooks among it, so nothing what ran in the copy left there meets what runs in it
    /// next (<see cref="AgentRepositories.PutBackAsync"/>). One that stands on the commit already is put back so too, its files left as they are for its caller to put back, and
    /// nothing is written in the main checkout but for its submodules. What
    /// git does not track and does not ignore is left too, for its caller to put back. Where git cannot move it, nothing is
    /// made in its place: it says why, and its caller makes it again. A link at its place is no copy, and nothing is checked
    /// out through it.
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout, whose objects the copy borrows.</param>
    /// <param name="path">The copy's directory.</param>
    /// <param name="commit">The commit it is to stand on, one the main checkout holds.</param>
    /// <param name="cancellationToken">Stops git; a copy moved part way is moved again, or made again, by its next use.</param>
    Task<WorktreeOutcome> MoveCopyAsync(string mainCheckoutRoot, string path, string commit, CancellationToken cancellationToken = default);

    /// <summary>
    /// Takes away the copy at <paramref name="path"/> a <see cref="CreateCopyAsync"/> made, whatever it holds: its
    /// directory, and what keeps its commit alive in the main checkout; one an earlier version made, a linked worktree of git's, with git's record of it,
    /// forced, the record cleared where git cannot remove it. Looked for after, and never interrupted, for
    /// a copy taken away part way is one the next making meets. What could not be taken away is said, with how to finish. A
    /// link at its place is removed as itself before anything else is, and nothing it leads to.
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout, whose objects the copy borrows.</param>
    /// <param name="path">The copy's directory.</param>
    Task<WorktreeOutcome> RemoveCopyAsync(string mainCheckoutRoot, string path);

    /// <summary>
    /// Takes away, as <see cref="RemoveCopyAsync"/> takes one, every copy inside the run's directory
    /// <paramref name="directory"/>, there still or gone: what a run that was cut off before it took its copies away left, so deleting the run
    /// leaves no commit kept alive for a copy that is gone, and - of the copies an earlier version made, which git records strictly inside it - no record
    /// of git's naming a directory that is gone. Never interrupted. Each copy that could not be taken
    /// away is said, one line each; none where every one was, or there was none - and a list git could not give is said,
    /// every copy left. A worktree git lists that no reader can tell, which may be inside, is said by name and remedy, one
    /// line each, and left (<see cref="GitWorktreeList.Unplaced"/>): every other copy inside is still taken away. A copy
    /// whose taking away a place the walk could not see past stopped part way is said as every copy left is, every other
    /// copy still taken away, and the first such place answered beside the lines (<see cref="CopiesLeft.Untold"/>).
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout, whose objects the copies borrow.</param>
    /// <param name="directory">The directory the copies were made in.</param>
    /// <exception cref="UntoldPathException">
    /// Where <paramref name="directory"/> itself leads cannot be told past a place the harness cannot look into: nothing is
    /// looked for or removed, and the command ends 13 naming the place.
    /// </exception>
    Task<CopiesLeft> RemoveCopiesUnderAsync(string mainCheckoutRoot, string directory);

    /// <summary>
    /// The copies <see cref="CreateCopyAsync"/> made that stand in the run's directory <paramref name="directory"/>, each told by the mark this tool
    /// wrote in it: never a worktree or a clone of somebody's own there.
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout, whose objects the copies borrow.</param>
    /// <param name="directory">The directory the copies were made in.</param>
    /// <exception cref="IOException">The directory, or a mark, could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read one.</exception>
    IReadOnlyList<string> CopiesUnder(string mainCheckoutRoot, string directory);

    /// <summary>
    /// Asks each host holding a copy of a tree that was at <paramref name="directory"/>, or inside it, to remove it, once
    /// that tree is taken away here (<see cref="RemoveCopyAsync"/>, <see cref="RemoveCopiesUnderAsync"/>): what the legs run
    /// in a run's own copies left where they ran (<see cref="IHostCopyRemover.RemoveUnderAsync"/>). Never under the main
    /// tree's lock, for a host may be long in answering. Each copy is said on a line - removed, or why it stays, still
    /// recorded, for <c>clean --gone-copies</c> to remove, those an interruption left not asked about counted on one - and
    /// none where no host holds one.
    /// </summary>
    /// <param name="context">The repository, whose hosts are asked.</param>
    /// <param name="directory">The directory the trees were at, or in.</param>
    /// <param name="records">What the deletion this is part of has read already, for it and every tree it deletes.</param>
    /// <param name="cancellationToken">Stops the asking; a copy not yet asked about stays recorded.</param>
    Task<IReadOnlyList<string>> RemoveCopiesOnHostsAsync(HarnessContext context, string directory, RemovalRecords records, CancellationToken cancellationToken = default);

    /// <summary>
    /// The copy a <see cref="CreateCopyAsync"/> made at <paramref name="path"/>, with the commit it stands on - none where its making was cut before its files were
    /// all there - or git's record of the linked worktree there, as an earlier version made its copies; null where nothing is there,
    /// where it is no copy, and where a link stands there, whatever it leads to. Nothing is
    /// written: a copy kept between uses is asked whether it is still the one it was made as before it is used again.
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout, whose objects the copy borrows.</param>
    /// <param name="path">Where the copy is, or was.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    /// <exception cref="HarnessException">
    /// git could not say where the copy stands; or, of a linked worktree there, its list could not be read, or names it in a way no reader can tell
    /// (<see cref="WorktreeInspector.ListedAsync"/>; <see cref="GitFailure.Exit"/>).
    /// </exception>
    Task<GitWorktree?> FindCopyAsync(string mainCheckoutRoot, string path, CancellationToken cancellationToken = default);

    /// <summary>Lists existing worktrees with the commit each was made from.</summary>
    /// <exception cref="HarnessException">
    /// The repository is not initialised, or git's list could not be read or names a worktree no reader can tell
    /// (<see cref="GitWorktreeList.EachPlaced"/>), or the worktrees root or git's records could not be read. One directory below
    /// the root that could not be told is said with why, and the rest listed.
    /// </exception>
    Task<IReadOnlyList<WorktreeListing>> ListAsync(
        string startDirectory,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// What removing the copies kept in the worktree at <paramref name="path"/> - the mutation workers its sweeps made,
    /// the copies of it its legs work in, and the copies hosts keep that lie in it - would leave, each line in its family's
    /// own words and with what it is to
    /// the removal - a copy a run or a sweep holds, what the removal cannot take as it stands, or what is only said -
    /// asked only to measure: nothing is removed, written or reclaimed. Where none of them keeps the worktree, the run that
    /// holds the worktree itself, or a sweep of it that has made no worker yet, is a line as well. What its deletion asks
    /// before it removes anything, asked by a dry run of the deletion, and by one whose removal stopped, for who holds them.
    /// The families are asked in the removal's own order, and where it ends - a family that could not be looked for, or a place
    /// a look cannot see past, a line of its own (<see cref="KeptCopyLine.PastSeeing"/>), never raised - is that removal's own
    /// end (<see cref="KeptCopiesAsked.Stop"/>); a family it would not reach then is asked all the same, for who holds its copies
    /// alone (<see cref="KeptCopiesAsked.Past"/>), as a holder it names is one all the same.
    /// </summary>
    /// <param name="name">The worktree's address, for the command that removes what was left.</param>
    /// <param name="layout">The repository, whose run lock says whether a run holds a leg copy, or the worktree.</param>
    /// <param name="path">The worktree's directory.</param>
    /// <param name="within">The run of the caller's that holds the worktree already, whose hold is none (<see cref="DeleteAsync"/>); null where it holds nothing.</param>
    /// <param name="cancellationToken">Stops the asking between copies.</param>
    Task<KeptCopiesAsked> CopiesHeldAsync(string name, HarnessLayout layout, string path, RunId? within = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// What would stop <see cref="DeleteAsync"/>, not forced, of worktree <paramref name="name"/> now, before anything of it
    /// goes: each check of a deletion asked as the deletion asks it, by the same code and in the same order - of a worktree
    /// that is there, and of one gone already, whose record git may still keep, alike - and nothing taken, written or removed.
    /// Answers in the words, the code and the cause of the check that would refuse or fail the deletion, or nothing where every
    /// one passes. What a dry run of a deletion asks of its removal; who holds a copy kept in the worktree beside what refuses
    /// it is <see cref="CopiesHeldAsync"/>'s to say. Of the copies hosts keep, those that lie in the worktree are asked here as
    /// every copy kept in it is, by the measure of their removal; those kept elsewhere, which a deletion deals with after its
    /// checks, are not.
    /// </summary>
    /// <param name="startDirectory">A directory in the repository.</param>
    /// <param name="name">The worktree's address.</param>
    /// <param name="deleteEvidence">Whether the deletion would take the evidence roots it holds with it.</param>
    /// <param name="discardUncommitted">Whether the deletion would take its uncommitted changes with it.</param>
    /// <param name="asItsAgent">Whether delete-agent asks, of the worktree of the agent it deletes.</param>
    /// <param name="cancellationToken">Stops the asking.</param>
    /// <returns>What the deletion would end with; <see langword="null"/> where every check of it passes.</returns>
    /// <exception cref="HarnessException">As for <see cref="DeleteAsync"/>.</exception>
    Task<CommandOutcome?> MeasureDeletionAsync(
        string startDirectory,
        string name,
        bool deleteEvidence,
        bool discardUncommitted,
        bool asItsAgent,
        CancellationToken cancellationToken = default);
}

/// <summary>One existing worktree.</summary>
/// <param name="Name">
/// The worktree's address: its directory's name under the worktrees root, or, for an orchestrator's agent,
/// <c>orchestrator/agent</c>.
/// </param>
/// <param name="BaseCommit">
/// The commit it was made from, or <see langword="null"/> when none was recorded — a worktree made
/// before the record existed, or one whose record could not be written. Reported so the tree a
/// worktree began from can be reproduced from git rather than from the moment it happened to be
/// made: the worktree's own
/// HEAD moves with every commit in it and stops answering that question after the first one.
/// </param>
public sealed record WorktreeListing(string Name, string? BaseCommit)
{
    /// <summary>What <see cref="Kind"/> holds for one of git's linked worktrees, which git records in the main checkout.</summary>
    public const string WorktreeKind = "worktree";

    /// <summary>What <see cref="Kind"/> holds for an agent's repository, a repository of its own that git records nowhere.</summary>
    public const string RepositoryKind = "repository";

    /// <summary>Where it is, links resolved, as git records it and as a sync records the tree a host's copy is of.</summary>
    public string Path { get; init; } = string.Empty;

    /// <summary>What kind of tree it is: <see cref="WorktreeKind"/> or <see cref="RepositoryKind"/>.</summary>
    public string Kind { get; init; } = WorktreeKind;

    /// <summary>The line <c>list-worktree</c> prints for this worktree.</summary>
    public override string ToString()
        => BaseCommit is null ? Name : $"{Name}  base {ReportText.Commit(BaseCommit)}";
}

/// <summary>What <see cref="IWorktreeService.RemoveCopiesUnderAsync"/> left of the copies inside a directory.</summary>
/// <param name="Lines">Each copy that could not be taken away, or could not be looked for, one line each; none where every one was, or there was none.</param>
/// <param name="Untold">
/// The place the first copy's taking away stopped part way at, which the walk could not see past
/// (<see cref="CommandOutcome.Untold"/>), for its caller to say beside what it did through the owner its rule names
/// (<see cref="KnownCauses.AfterWhole"/>, where its own work was whole first); null where none was met.
/// </param>
public sealed record CopiesLeft(IReadOnlyList<string> Lines, UntoldPathException? Untold);

/// <summary>
/// What a worktree command did. The name is returned as its own value rather than
/// packed into a message, so a caller never has to parse it back out.
/// </summary>
/// <param name="Outcome">Exit code, and the message to report.</param>
/// <param name="Name">The worktree acted on. Empty when the command failed.</param>
/// <param name="Path">Its full path. Empty when the command failed.</param>
public sealed record WorktreeOutcome(CommandOutcome Outcome, string Name, string Path)
{
    /// <summary>Whether the command succeeded.</summary>
    public bool Succeeded => Outcome.Succeeded;

    /// <summary>
    /// The commit a worktree just created was made from, as read from it - recorded under <c>refs/harness/worktree-base/</c>
    /// or not: <see langword="null"/> when it could not be read, and for anything but a creation.
    /// </summary>
    public string? BaseCommit { get; init; }

    /// <summary>What the removal of a copy freed, added up as each file went; null for anything else.</summary>
    public long? FreedBytes { get; init; }

    /// <summary>What is said of each submodule the commit of an agent's worktree records: that it was placed, or that it is empty there, why, and what brings it. Empty where it records none, and for anything but a creation.</summary>
    public IReadOnlyList<string> Submodules { get; init; } = [];

    /// <summary>
    /// Whether a deletion found nothing of the worktree anywhere - no directory, no record of git's, no copy a host keeps of
    /// it - and so had nothing to remove (<see cref="NothingOf"/>): refused to whoever asked to delete a worktree by that
    /// name, which is not there, and read as nothing left by a caller removing whatever may be left of one, as deleting an
    /// agent does (<see cref="Orchestration.AgentService.StoppedBy"/>). False for every other answer.
    /// </summary>
    public bool NothingLeft { get; private init; }

    /// <summary>
    /// Each copy of the worktree on a host, or in one there, that the host itself answered a sweep or a run there holds
    /// (<see cref="HostCopyRemoval.Held"/>), whatever else stopped the deletion: whoever asks who holds the worktree is told of
    /// it, as no lock of this machine's names it. Empty where none did, and for anything but a deletion.
    /// </summary>
    public IReadOnlyList<HostHeldCopy> HeldOnHosts { get; init; } = [];

    /// <summary>
    /// Each ref of the main checkout that keeps the commit the worktree stood on alive and that a deletion, the worktree gone,
    /// could not have git remove (<see cref="WorktreeKeepalive.ForgetAsync"/>), with why: warned of here, and what is left of an
    /// agent's tree to the deletion of that agent. Empty where each went, and for anything but a deletion.
    /// </summary>
    public IReadOnlyList<(string Ref, string Why)> Unforgotten { get; init; } = [];

    /// <summary>
    /// What giving back the holds of a deletion met once the deletion was done - a claim left, by its own holds of the worktree,
    /// by the locks of the copies hosts kept of it once each was dealt with (<see cref="HostCopyRemoval.ClaimLeft"/>), or by both,
    /// raised together - which its outcome says after its own words, in that failure's code: the worktree is gone all the same, so
    /// whoever composes the deletion into work of its own goes on with that work and says this beside it, as the deletion of an
    /// agent does (<see cref="Orchestration.AgentService.StoppedBy"/>). Null where nothing was met, where the deletion was not
    /// done, whose own end it was said beside, and for anything but a deletion.
    /// </summary>
    public Exception? MetOnceDone { get; init; }

    /// <summary>A failure carrying no worktree.</summary>
    public static WorktreeOutcome Failed(CommandOutcome outcome)
        => new(outcome, string.Empty, string.Empty);

    /// <summary>
    /// A deletion that found nothing of the worktree anywhere (<see cref="NothingLeft"/>): refused as <paramref name="message"/>
    /// says, carrying no worktree.
    /// </summary>
    /// <param name="message">What the refusal says: no worktree by that name is here, in git's record, or kept on a host.</param>
    public static WorktreeOutcome NothingOf(string message)
        => Failed(CommandOutcome.Refused(message)) with { NothingLeft = true };
}

/// <inheritdoc cref="IWorktreeService"/>
public sealed class WorktreeService(
    IHarnessContextLoader contextLoader,
    IGitClient gitClient,
    IFileSystem fileSystem,
    IPathBudget pathBudget,
    IHostPlatform platform,
    IHarnessOutput output,
    IHostCopyRemover hostCopies,
    LocalSyncTransport local,
    RunLock runLock,
    IProcessContext processContext) : IWorktreeService
{
    /// <summary>The command a deletion reports under, and the one spelling of its name.</summary>
    public const string DeleteCommand = "delete-worktree";

    /// <summary>The command a creation reports under, and the one spelling of its name.</summary>
    public const string CreateCommand = "create-worktree";

    /// <summary>The command a listing reports under, and the one spelling of its name.</summary>
    public const string ListCommand = "list-worktree";

    /// <summary>
    /// What a worktree's .git file, and an agent's repository's own git directory, are called: what its removal leaves for
    /// last, so one stopped part way is still a worktree, or a repository, until its files are gone.
    /// </summary>
    private const string GitDirectoryName = ".git";

    private readonly IHarnessContextLoader _contextLoader = contextLoader;
    private readonly IGitClient _gitClient = gitClient;
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IPathBudget _pathBudget = pathBudget;
    private readonly IHostPlatform _platform = platform;
    private readonly IHarnessOutput _output = output;
    private readonly IHostCopyRemover _hostCopies = hostCopies;

    /// <summary>
    /// This machine's own transport, which removes the copies kept in a worktree here: its mutation workers, the copies of
    /// it its legs work in, and the copies hosts keep that lie in it.
    /// </summary>
    private readonly LocalSyncTransport _local = local;

    /// <summary>
    /// The run lock of the repositories this machine holds, which says whether a run still holds a leg's copy kept in a
    /// worktree being deleted.
    /// </summary>
    private readonly RunLock _runLock = runLock;

    /// <summary>The process's current directory, read per call: what "this command's own directory" means here.</summary>
    private readonly IProcessContext _processContext = processContext;

    /// <summary>
    /// The clock a deletion past its point of no return is timed on as it goes on to its end, told every
    /// <see cref="Waits.SaidEvery"/>; tests give one of their own.
    /// </summary>
    internal TimeProvider Clock { get; init; } = TimeProvider.System;

    public async Task<WorktreeOutcome> CreateAsync(
        string startDirectory,
        string? name,
        bool useRandomName,
        CancellationToken cancellationToken = default)
    {
        // Argument shape is checked before the repository is inspected. The reverse
        // order makes these checks unreachable in an uninitialised repository, reporting
        // a usage mistake as a missing prerequisite. Only the length waits for the
        // configuration, because only the length is configured.
        if (useRandomName && !string.IsNullOrWhiteSpace(name))
        {
            return Usage("Give a name or --random, not both.");
        }

        if (!useRandomName)
        {
            // An agent's worktree is made with its records by create-agent, never on its own: one made here would be an
            // agent no orchestrator knows.
            if (WorktreeAddress.TryParse(name, out var address, out _) && address!.IsNested)
            {
                return Usage($"'{name}' names an orchestrator's agent, whose worktree create-agent makes with its records; create-worktree makes a plain one.");
            }

            if (!WorktreeName.ValidateFormat(name).TryGetName(out _, out var formatError))
            {
                return Usage(formatError);
            }
        }

        var context = await _contextLoader.LoadAsync(startDirectory, cancellationToken).ConfigureAwait(false);
        var layout = context.Layout;
        var settings = context.Config.Worktrees;

        string worktreeName;

        if (useRandomName)
        {
            var length = settings.MaxNameLength is { } most ? Math.Min(WorktreeName.RandomLength, most) : WorktreeName.RandomLength;
            string? generated;

            try
            {
                generated = WorktreeName.Generate(length, TakenNames(layout, settings.Root));
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex))
            {
                return WorktreeOutcome.Failed(CommandOutcome.Failed(ex.ExitCode, ex.Message));
            }

            if (generated is null)
            {
                // The caller's arguments were fine; no name of that length is left, which is a refusal rather than a
                // usage error.
                return WorktreeOutcome.Failed(CommandOutcome.Refused(
                    $"Every name of {length} characters is taken by a worktree or an orchestrator, so no random name is left; "
                    + "give a name, or raise worktrees.maxNameLength."));
            }

            worktreeName = generated;
        }
        else
        {
            if (!WorktreeName.Validate(name, settings.MaxNameLength).TryGetName(out var accepted, out var lengthError))
            {
                return Usage(lengthError);
            }

            worktreeName = accepted;
        }

        // Plain worktrees and orchestrators share the names under the root: an orchestrator's agents' worktrees are made
        // in the directory named for it there. Any directory of that name among the orchestrators' takes it, record or
        // not: one a deletion stopped part way through is still an orchestrator's.
        if (IsOrchestrators(layout, worktreeName))
        {
            return WorktreeOutcome.Failed(CommandOutcome.Refused(
                $"'{worktreeName}' is an orchestrator's name, and its agents' worktrees are made under "
                + $"'{ReportText.Printable(WorktreeAddress.Plain(worktreeName).PathUnder(layout.WorktreesDirectoryUnder(settings.Root)))}'; choose another name."));
        }

        return await CreateAtCoreAsync(context, WorktreeAddress.Plain(worktreeName), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// What <paramref name="work"/> - the making or the removing of the tree at <paramref name="path"/> - answers, the
    /// engine session's knowledge of where a tree there is dropped however it ends (<see cref="SessionTrees.Forget"/>): a tree
    /// made, made again or gone is found anew by the next asking. Every making and removing of a tree passes through here.
    /// </summary>
    private async Task<WorktreeOutcome> ForgettingAsync(string path, Func<Task<WorktreeOutcome>> work)
    {
        try
        {
            return await work().ConfigureAwait(false);
        }
        finally
        {
            SessionTrees.Forget(path);

            if (!_fileSystem.StandsAtNameOrUnlooked(path))
            {
                _gitClient.TakenAway(path);
            }
        }
    }

    public async Task<WorktreeOutcome> CreateAtAsync(
        string startDirectory,
        WorktreeAddress address,
        CancellationToken cancellationToken = default,
        string? commit = null)
    {
        ArgumentNullException.ThrowIfNull(address);

        var context = await _contextLoader.LoadAsync(startDirectory, cancellationToken).ConfigureAwait(false);

        foreach (var segment in address.Segments)
        {
            if (!WorktreeName.Validate(segment, context.Config.Worktrees.MaxNameLength).TryGetName(out _, out var error))
            {
                return Usage(error);
            }
        }

        return await CreateAtCoreAsync(context, address, cancellationToken, commit).ConfigureAwait(false);
    }

    /// <summary>Creates the worktree at <paramref name="address"/>, whose names were checked already.</summary>
    private async Task<WorktreeOutcome> CreateAtCoreAsync(
        HarnessContext context,
        WorktreeAddress address,
        CancellationToken cancellationToken,
        string? commit = null)
    {
        var path = address.PathUnder(context.Layout.WorktreesDirectoryUnder(context.Config.Worktrees.Root));
        AgentRepositoryProof? proved = null;
        var made = await ForgettingAsync(path, () => MakeAtAsync(context, address, proof => proved = proof, commit, cancellationToken)).ConfigureAwait(false);

        // What was known of a tree there before is forgotten; what the making proved of the one that is there now is kept.
        if (proved is not null)
        {
            SessionTrees.OfSession()?.KeepMade(path, proved);
        }

        return made;
    }

    /// <summary>Makes the worktree at <paramref name="address"/> (<see cref="CreateAtCoreAsync"/>), telling <paramref name="proves"/> what the making of an agent's repository proved of it.</summary>
    private async Task<WorktreeOutcome> MakeAtAsync(
        HarnessContext context,
        WorktreeAddress address,
        Action<AgentRepositoryProof?> proves,
        string? commit,
        CancellationToken cancellationToken)
    {
        var layout = context.Layout;
        var settings = context.Config.Worktrees;
        var worktreesDirectory = layout.WorktreesDirectoryUnder(settings.Root);
        var worktreeName = address.Name;
        var path = address.PathUnder(worktreesDirectory);

        if (!GitCeilings.Sayable(worktreesDirectory))
        {
            _output.Warn(CreateCommand, $"'{ReportText.Printable(worktreesDirectory)}' holds '{Path.PathSeparator}', so git cannot be told to look for no repository above it: should this worktree lose its .git, a git you run in it finds the main checkout. The harness asks git before each start of its own there, and starts nothing that would.");
        }

        // A link at the directory named for its orchestrator is asked first: what stands at the tree's name is then looked at
        // through it, and would be said there already where what the link leads to holds that name. One made through a link
        // would be another name's, which no deletion of this one reaches. A link at the tree's own name is refused below, as a
        // directory or a link standing there is.
        if (WorktreeInspector.LinkOnTheWayToldTo(_fileSystem, address, path) is { Above: true, Path: var above })
        {
            return Refused(
                $"A worktree named '{worktreeName}' cannot be made: '{ReportText.Printable(above)}' is {WorktreeInspector.SaidLink(_fileSystem, above)}, and no worktree is made through a link. "
                + "Remove the link, or name the orchestrator otherwise.");
        }

        // What stands at the name is asked, not where it leads: a link there, one that leads to nothing too, is in the way, and
        // git would make the worktree through it.
        var standing = _fileSystem.KindAtName(path);

        if (standing == PathKind.Link && !_fileSystem.IsDirectoryOrRaise(path))
        {
            return WorktreeOutcome.Failed(CommandOutcome.Refused(
                $"A worktree named '{worktreeName}' cannot be made: '{ReportText.Printable(path)}' is a link that leads to no directory. Remove the link, or choose another name."));
        }

        if (standing is PathKind.Directory or PathKind.Link)
        {
            return WorktreeOutcome.Failed(
                CommandOutcome.Refused($"A worktree named '{worktreeName}' already exists."));
        }

        // An agent's worktree sits in the directory named for its orchestrator, which is no worktree of its own: one
        // made inside a worktree would be taken for part of it, by git there and by every tool that asks git.
        var parent = Path.GetDirectoryName(path)!;

        if (address.IsNested
            && WorktreeInspector.HoldsOwnGit(_fileSystem, parent))
        {
            return WorktreeOutcome.Failed(CommandOutcome.Refused(
                $"'{ReportText.Printable(parent)}' is a worktree, and an orchestrator's agents' worktrees cannot be made inside one; delete it, or name the orchestrator otherwise."));
        }

        // What the worktree holds below it - the deeper of the files the repository tracks at the main checkout's HEAD,
        // where every worktree is made but one asked at a commit, and the build a leg of this machine makes in it - reckoned by the one owner a
        // run's start check asks too, so a run that passed its start never fails here on a worktree it needs. Where no
        // limit holds a path, nothing is listed for one.
        //
        // That commit is read once, for the room its files take and for the making of an agent's tree at it, with
        // what else that making asks of the checkout: the tree is made at the very commit whose files were counted.
        TreePathLengths files;
        var reserves = PathReserves.None;
        string? head = null;
        var repositories = new AgentRepositories(_gitClient, _fileSystem);
        AgentRepositorySource? source = null;

        try
        {
            if (_pathBudget.Bounds(settings.PathLimit))
            {
                source = address.IsNested ? await repositories.SourceAsync(layout.MainCheckoutRoot, commit, cancellationToken).ConfigureAwait(false) : null;
                head = source?.Head ?? await _gitClient.ResolveCommitAsync(layout.MainCheckoutRoot, commit ?? "HEAD", cancellationToken).ConfigureAwait(false);
                reserves = await PathReserves.ReadAsync(context, _gitClient, _fileSystem, _platform, line => _output.Warn(CreateCommand, line), cancellationToken).ConfigureAwait(false);
            }

            files = head is not null
                ? await WorktreeRoom.ForFilesAsync(_gitClient, _fileSystem, layout.MainCheckoutRoot, head, cancellationToken, agents: address.IsNested).ConfigureAwait(false)
                : TreePathLengths.None;
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return Failed(ex, ex.Message);
        }

        if (WorktreeRoom.TooLong(_pathBudget, context.Config, _platform.PlatformKey, path, files.Longest, reserves) is { } tooLong)
        {
            return WorktreeOutcome.Failed(CommandOutcome.Refused(tooLong) with { Cause = OutcomeCause.PathTooLong });
        }

        // An agent's tree borrows the main checkout's objects, which no limit of the repository's own lengthens the path of.
        if (address.IsNested && WorktreeRoom.TooLongForGit(_platform.PlatformKey, layout.MainCheckoutRoot, [path], files.Submodule) is { } unfollowed)
        {
            return WorktreeOutcome.Failed(CommandOutcome.Refused(unfollowed));
        }

        _fileSystem.CreateDirectory(parent);

        string? baseCommit;
        IReadOnlyList<string> submodules = [];

        if (address.IsNested)
        {
            // An orchestrator's agent's worktree is a repository of its own (AgentRepositories), never one of git's linked
            // worktrees, which share the main checkout's refs and objects with whatever runs in them. Its making keeps the
            // commit it is made at alive first, and takes back whatever it made where it fails.
            var made = await repositories
                .MakeAsync(layout.MainCheckoutRoot, address, path, cancellationToken, source, commit)
                .ConfigureAwait(false);

            if (made.Failure is { } failure)
            {
                return WorktreeOutcome.Failed(failure);
            }

            baseCommit = made.BaseCommit;
            submodules = made.Submodules ?? [];
            proves(made.Proved);
        }
        else
        {
            // Worktrees are always created from the main checkout, so running this from
            // inside a worktree adds a sibling rather than nesting one.
            string[] arguments = settings.Detach
                ? ["worktree", "add", "--detach", path]
                : ["worktree", "add", path];

            var result = await _gitClient
                .RunAsync(layout.MainCheckoutRoot, arguments, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            if (!result.Succeeded)
            {
                return WorktreeOutcome.Failed(GitFailure.Answer($"git refused to create the worktree: {result.FailureSentence}", met: result));
            }

            // git's exit code is not taken as proof the tree exists. A hook, a filter
            // driver or a scanner can remove it between git's success and this line, and
            // reporting a path that is not there sends the user somewhere unrelated.
            if (!_fileSystem.IsDirectoryOrRaise(path))
            {
                return WorktreeOutcome.Failed(GitFailure.Answer($"git reported success but '{path}' does not exist."));
            }

            baseCommit = await RecordBaseCommitAsync(layout, worktreeName, path, cancellationToken)
                .ConfigureAwait(false);
        }

        var details = baseCommit is null ? new List<string> { path } : [path, $"base {ReportText.Commit(baseCommit)}"];
        details.AddRange(submodules);

        return new WorktreeOutcome(
            CommandOutcome.Ok($"created worktree '{worktreeName}'", details),
            worktreeName,
            path)
        {
            BaseCommit = baseCommit,
            Submodules = submodules,
        };
    }

    /// <summary>
    /// Records the commit a worktree was made from (<see cref="WorktreeKeepalive"/>), and returns it.
    /// </summary>
    /// <remarks>
    /// A worktree's HEAD moves as work is committed in it, so after the first commit nothing says
    /// what tree it started from any more, and it can only be reproduced from the moment it
    /// happened to be made. For a linked worktree a failure to record is reported and not fatal: the
    /// worktree exists, its own HEAD keeps its commit alive, and refusing here would leave one behind
    /// that the caller was not told about.
    /// </remarks>
    private async Task<string?> RecordBaseCommitAsync(
        HarnessLayout layout,
        string worktreeName,
        string path,
        CancellationToken cancellationToken)
    {
        var head = await _gitClient
            .RunAsync(path, ["rev-parse", "HEAD"], cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (!head.Succeeded)
        {
            _output.Detail(CreateCommand, $"could not read the new worktree's commit: {head.FailureMessage}");
            return null;
        }

        var commit = head.StandardOutput.Trim();

        if (commit.Length == 0)
        {
            return null;
        }

        // The commit is what the worktree was made from whether or not the record took: said, and still returned.
        if (await WorktreeKeepalive.WriteBaseAsync(_gitClient, layout.MainCheckoutRoot, worktreeName, commit, cancellationToken).ConfigureAwait(false) is { } failure)
        {
            _output.Detail(CreateCommand, $"could not record the base commit: {failure}");
        }

        return commit;
    }

    /// <summary>
    /// Removes the records of the commit a worktree that no longer exists stood on (<see cref="WorktreeKeepalive.ForgetAsync"/>),
    /// warning of each that could not be, which are what is returned.
    /// </summary>
    private async Task<IReadOnlyList<(string Ref, string Why)>> ForgetBaseCommitAsync(
        HarnessLayout layout,
        string worktreeName,
        CancellationToken cancellationToken)
    {
        var unforgotten = await WorktreeKeepalive.ForgetAsync(_gitClient, _fileSystem, layout.MainCheckoutRoot, worktreeName, cancellationToken).ConfigureAwait(false);

        foreach (var (reference, why) in unforgotten)
        {
            // Said rather than swallowed. The deletion itself succeeded, so this is not a failure of
            // the command; what is left is a stale record that will answer for the next worktree of
            // this name, and nobody would otherwise know to remove it.
            _output.Warn(
                DeleteCommand,
                $"'{worktreeName}' was deleted, and the commit it stood on is still recorded at "
                + $"'{reference}': {ReportText.Sentence(why)} Remove it with "
                + $"'git update-ref -d {reference}', or the next worktree of this name "
                + "inherits it.");
        }

        return unforgotten;
    }

    public async Task<WorktreeOutcome> DeleteAsync(
        string startDirectory,
        string name,
        bool force,
        bool deleteEvidence,
        bool discardUncommitted = false,
        bool asItsAgent = false,
        Action? taking = null,
        RemovalRecords? records = null,
        RunId? within = null,
        CancellationToken cancellationToken = default)
        => (await DeletionAsync(startDirectory, name, force, deleteEvidence, discardUncommitted, asItsAgent, taking, records, within, measureOnly: false, cancellationToken).ConfigureAwait(false))!;

    public async Task<CommandOutcome?> MeasureDeletionAsync(
        string startDirectory,
        string name,
        bool deleteEvidence,
        bool discardUncommitted,
        bool asItsAgent,
        CancellationToken cancellationToken = default)
        => (await DeletionAsync(startDirectory, name, force: false, deleteEvidence, discardUncommitted, asItsAgent, taking: null, records: null, within: null, measureOnly: true, cancellationToken).ConfigureAwait(false))?.Outcome;

    /// <summary>
    /// The deletion of worktree <paramref name="name"/> (<see cref="DeleteAsync"/>), or, asked only to measure, its checks
    /// alone (<see cref="MeasureDeletionAsync"/>): what would refuse it, or nothing where every one passes. Always an end where
    /// it is the deletion.
    /// </summary>
    private async Task<WorktreeOutcome?> DeletionAsync(
        string startDirectory,
        string name,
        bool force,
        bool deleteEvidence,
        bool discardUncommitted,
        bool asItsAgent,
        Action? taking,
        RemovalRecords? records,
        RunId? within,
        bool measureOnly,
        CancellationToken cancellationToken)
    {
        records ??= new RemovalRecords();

        // Only the shape is checked, not the length: a worktree created under a longer
        // limit must stay deletable after the limit is lowered.
        if (!WorktreeAddress.TryParse(name, out var address, out var error))
        {
            return Usage(error);
        }

        var worktreeName = address!.Name;
        var context = await _contextLoader.LoadAsync(startDirectory, cancellationToken).ConfigureAwait(false);
        var layout = context.Layout;
        var settings = context.Config.Worktrees;
        var worktreesDirectory = layout.WorktreesDirectoryUnder(settings.Root);
        var path = address.PathUnder(worktreesDirectory);

        // Guards the one recursive delete this command performs, and comes before anything is
        // touched, so this refusal can never follow a deletion.
        if (!PathContainment.IsStrictlyInside(worktreesDirectory, path, _platform.PathComparison))
        {
            throw new HarnessException(
                HarnessExit.Refused,
                $"Refusing to delete '{path}': it is not inside '{worktreesDirectory}'.");
        }

        // A live agent's worktree is deleted with the agent, by delete-agent, which keeps its evidence, its transcripts and
        // its records: deleted here, the agent would be left naming a worktree that is gone. Asked before anything else, so
        // nothing of it is ever looked through or removed for want of that one command.
        if (address.IsNested && !force && !asItsAgent && RefuseALiveAgentsWorktree(layout, address, path) is { } agents)
        {
            return agents;
        }

        // What stands at each name of the address is asked before anything is looked through, asked of git or removed: what is
        // reached through a link is no worktree of this name, and every look and removal below would go through it, git's own
        // among them, which deletes the worktree a link leads to with all of its work. The root above them may be a link.
        try
        {
            switch (WorktreeInspector.LinkOnTheWayToldTo(_fileSystem, address, path))
            {
                case { Above: true, Path: var above }:
                    return Refused(
                        $"Worktree '{worktreeName}' was not deleted, --force or not: '{ReportText.Printable(above)}', the directory it would be in, is {WorktreeInspector.SaidLink(_fileSystem, above)}, "
                        + "and nothing reached through a link is deleted as the worktree of its name. Nothing was removed; "
                        + $"'{ToolPackage.Command} {DeleteCommand} {Path.GetFileName(above)} --force' removes that link alone.");
                case { Above: false }:
                    return force
                        ? RemoveLinkAtItsName(worktreeName, path, taking, cancellationToken)
                        : RefuseALink(worktreeName, path);
            }
        }
        catch (HarnessException ex) when (HarnessExit.Failed(ex.ExitCode))
        {
            return Failed(ex.ExitCode, $"{ReportText.Sentence(ex.Message)} Nothing was deleted.");
        }

        var inspector = new WorktreeInspector(_gitClient, _fileSystem, _platform, _output);

        // A directory holding worktrees below it - an orchestrator's, holding its agents' - is never deleted as one,
        // --force or not: deleting it would delete each of them, with everything they hold and git's records left
        // naming directories that are gone. Only a plain address with no .git of its own can be one - an agent's
        // worktree holds none, and a worktree's submodules and nested repositories, a husk's included, are its own
        // contents, which the checks below weigh: below it count the worktrees git records, and, in the directory named
        // for an orchestrator, every one holding a .git of its own. Where that cannot be told, nothing is deleted.
        if (!address.IsNested && _fileSystem.IsDirectoryOrUnlooked(path))
        {
            WorktreesBelow below;

            try
            {
                below = WorktreeInspector.HoldsOwnGit(_fileSystem, path)
                    ? WorktreesBelow.None
                    : await inspector.FindWorktreesBelowAsync(layout.MainCheckoutRoot, worktreesDirectory, path, IsOrchestrators(layout, worktreeName), cancellationToken).ConfigureAwait(false);
            }
            catch (HarnessException ex) when (HarnessExit.Failed(ex.ExitCode))
            {
                return Failed(ex.ExitCode, $"{ReportText.Sentence(ex.Message)} Nothing was deleted: whether '{ReportText.Printable(path)}' holds worktrees below it could not be told.");
            }

            if (below.Worktrees.Count > 0)
            {
                return Refused(
                    $"'{ReportText.Printable(path)}' is not deleted, --force or not: it holds worktrees below it - {Names.All(below.Worktrees)} - and deleting it would "
                    + $"delete each of them. Delete each on its own, with '{ToolPackage.Command} {DeleteCommand} <address>' or, for an orchestrator's agent, delete-agent."
                    + (below.Moved.Count > 0 ? $" And {below.SaidMoved(layout.MainCheckoutRoot)}." : string.Empty)
                    + (below.Unrecorded.Count > 0 ? $" And {WorktreeInspector.SaidUnrecorded(below.Unrecorded)}." : string.Empty));
            }

            if (below.Moved.Count > 0)
            {
                return Refused(
                    $"'{ReportText.Printable(path)}' is not deleted, --force or not: {below.SaidMoved(layout.MainCheckoutRoot)}. Deleting the directory would delete each with it."
                    + (below.Unrecorded.Count > 0 ? $" And {WorktreeInspector.SaidUnrecorded(below.Unrecorded)}." : string.Empty));
            }

            if (below.Unrecorded.Count > 0)
            {
                return Refused(
                    $"'{ReportText.Printable(path)}' is not deleted, --force or not: {WorktreeInspector.SaidUnrecorded(below.Unrecorded)}, "
                    + "and deleting the directory would delete each with it.");
            }
        }

        if (!_fileSystem.IsDirectoryOrUnlooked(path))
        {
            // Something else there - a file - is no worktree gone already, and nothing
            // says whose it is: said for what it is before git is asked anything, and never cleared round.
            if (RefuseNoDirectory(worktreeName, path) is { } taken)
            {
                return taken;
            }

            // Gone already - deleted by hand, or by a deletion before - and so no tree the session knows, nor one any record names.
            SessionTrees.Forget(path);

            if (!measureOnly)
            {
                _gitClient.TakenAway(path);
            }

            var (record, unclearable) = await RecordToClearAsync(layout, worktreeName, path, force, inspector, records, cancellationToken)
                .ConfigureAwait(false);

            if (unclearable is not null)
            {
                return unclearable;
            }

            // Every check of clearing it has passed: all that is asked where it is only measured.
            if (measureOnly)
            {
                return null;
            }

            var cleared = record is null
                ? null
                : await ClearRecordAsync(layout, worktreeName, path, record, force, taking, records, cancellationToken).ConfigureAwait(false);

            if (cleared is { Succeeded: false })
            {
                return cleared;
            }

            // Where git held no record of it either, the clearing took nothing, so what the caller decides comes here, right
            // before this deletion's first write - the commit it stood on forgotten, its host copies removed - once at most.
            if (cleared is null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                taking?.Invoke();
            }

            // Nothing of the worktree is left for its keepalive to keep - an agent's repository deleted by hand leaves no
            // record of git's at all - so the commit it stood on is forgotten either way.
            var unforgotten = await ForgetBaseCommitAsync(layout, worktreeName, CancellationToken.None).ConfigureAwait(false);

            // Nothing here, and nothing in git's record any more: deleted already, cleared just now, or never made. Copies
            // of it on hosts that could not be asked to remove them when it was deleted can still be there, and dealing
            // with them is what deleting it again is for. Its mutation workers went with it: they were kept in it.
            return (await AndItsHostCopiesAsync(context, address, path, treeConfig: null, cleared, records, cancellationToken).ConfigureAwait(false)) with { Unforgotten = unforgotten };
        }

        // What a deletion that was cut off left is finished as it began: its checks passed then, and git tells nothing of what is
        // left. By the tool's own note of that very directory alone, no link on the way to it, as the look above says.
        bool begun;

        try
        {
            begun = new AgentRepositories(_gitClient, _fileSystem).DeletionBegan(layout.MainCheckoutRoot, address, path);
        }
        catch (HarnessException ex) when (HarnessExit.Failed(ex.ExitCode))
        {
            return Failed(ex.ExitCode, $"{ReportText.Sentence(ex.Message)} Nothing was deleted.");
        }

        // Before git is asked anything, because it is about files git was never told about. Asked
        // afterwards, a git that cannot answer reports "unchecked" and this refusal — the one with
        // the --delete-evidence remedy attached — is never the one the reader sees.
        if (!force && !begun && !deleteEvidence && DescribeEvidence(path, settings.EvidenceRoots) is { } holdsEvidence)
        {
            return Refused(
                $"Worktree '{worktreeName}' was not deleted, because {holdsEvidence}. "
                + "Copy what you need out first, or pass --delete-evidence to delete it with the worktree "
                + "(--force does too, and skips every other check as well).");
        }

        WorktreeIdentity identity;

        try
        {
            identity = begun
                ? new WorktreeIdentity(WorktreeMembership.BeingDeleted, null)
                : await inspector.IdentifyAsync(layout.MainCheckoutRoot, address, path, cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException ex) when (HarnessExit.Failed(ex.ExitCode) && force)
        {
            // Forced, the deletion does not wait on git's answer; only finding git's record does.
            identity = new WorktreeIdentity(WorktreeMembership.NotAWorktree, null);
        }
        catch (HarnessException ex) when (HarnessExit.Failed(ex.ExitCode))
        {
            return Unchecked(worktreeName, ex.ExitCode, ex.Message);
        }

        // The copies kept in it are asked about before anything of it is looked through for what another program holds:
        // a mutation worker a sweep still running holds, or a leg copy a run does, is said as that, with what holds it,
        // never as files held. Asked about before any goes, so a deletion refused for one has removed nothing, a copy no
        // run or sweep holds included. One only held is waited for, so it ends the deletion only where none of the checks
        // below, which waiting does not change, refuses it. Where none keeps it, the worktree's own run lock is asked, as the
        // take of it below asks it: a run at work in the worktree itself, or a sweep of it that has made no worker yet - by
        // the one rule its measure asks it by too (OwnLockAsked).
        WorktreeOutcome? kept = null;

        // The copies hosts keep in it that the measure's walk found: no work of the worktree's, left out of its checks.
        IReadOnlyList<string> hostCopies = [];

        if (!force)
        {
            var measured = Raising(await RemoveCopiesAsync(worktreeName, layout, path, within: null, measureOnly: true, cancellationToken).ConfigureAwait(false));

            hostCopies = measured.HostCopies;

            kept = Kept(worktreeName, measured, "Nothing was removed") ?? RefusedWhereHeld(worktreeName, OwnLockAsked(layout, path, within, measured));
        }

        if (kept is { Outcome.Cause: var cause } && (begun || !cause.IsWaited()))
        {
            return kept;
        }

        IReadOnlyList<WorktreeChange> discarded = [];

        // Whether git counts the worktree as holding submodules, whose files a checkout of its index alone never puts back.
        var holdsSubmodules = false;

        if (!force && !begun)
        {
            switch (identity.Membership)
            {
                case WorktreeMembership.NotAWorktree:
                    return BesideKept(await RefuseNotAWorktreeAsync(layout, worktreeName, path, inspector, cancellationToken).ConfigureAwait(false));

                case WorktreeMembership.OfAnotherRepository:
                    return BesideKept(Refused(
                        $"'{worktreeName}' is not a worktree of this repository: '{ReportText.Printable(path)}' belongs to another repository, whose history would be deleted with it. "
                        + "Move it elsewhere, or pass --force to delete it anyway."));
            }

            WorktreeFindings findings;

            try
            {
                findings = await inspector
                    .FindAsync(layout.MainCheckoutRoot, path, identity, hostCopies, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (HarnessException ex) when (HarnessExit.Failed(ex.ExitCode))
            {
                return BesideKept(Unchecked(worktreeName, ex.ExitCode, ex.Message));
            }

            holdsSubmodules = findings.HoldsSubmodules;

            // Waived, the uncommitted changes are left out of what is weighed, and nothing else is:
            // every other finding still refuses, and a refusal never names what was to be discarded.
            if (discardUncommitted)
            {
                discarded = findings.Changes;
                findings = findings with { Changes = [] };
            }

            if (findings.StopsDeletion)
            {
                return BesideKept(Refused(Describe(worktreeName, path, layout, findings)));
            }

            // Nothing but the run or the sweep that holds the worktree, or a copy kept in it, is in the way, so it is all that
            // is waited for; what holds the worktree's files meanwhile is that run as well, and is asked once it has ended.
            if (kept is not null)
            {
                return kept;
            }
        }

        // On Windows, the removal stops at the first entry another program holds, with some of the worktree's files
        // already gone. So each entry is opened first as the removal will open it, and a worktree anything holds is
        // refused whole, with nothing removed. Forced, nothing is asked: the removal goes as far as it can, and says
        // what it left - and so does one that is finished, which waits for each holder as it comes to it.
        if (!force && !begun)
        {
            IReadOnlyList<HeldEntry> held;

            try
            {
                held = _fileSystem.FindHeld(path, cancellationToken);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return Unchecked(worktreeName, KnownCauses.UnplacedCode(ex), $"'{ReportText.Printable(path)}' could not be looked through for what another program holds in it: {ReportText.Sentence(ex.Message)}");
            }

            if (held.Count > 0)
            {
                // Another program's hold on its files is waited out, as a run's on a copy is: nothing of the request changes it.
                return WorktreeOutcome.Failed(CommandOutcome.Refused(DescribeHeld(worktreeName, held)) with { Cause = OutcomeCause.FilesHeld });
            }
        }

        // Every check of the deletion has passed: all that is asked where it is only measured.
        if (measureOnly)
        {
            return null;
        }

        // Read while the worktree is still there: its branch may declare a host the configuration
        // this command runs in does not, and its copy there is reached through it.
        var treeConfig = await OwnConfigurationAsync(layout, path, cancellationToken).ConfigureAwait(false);

        // The worktree's own run lock, as the removal of it and of everything kept in it, before anything goes: a run that took
        // it since it was asked for refuses the deletion with nothing removed, and none starts in it until it has gone.
        var own = RunId.New();
        var (handles, refusal, over, lockMet) = await TakenAsync(layout, worktreeName, path, own, within, force, cancellationToken).ConfigureAwait(false);

        // The worktree's hold, and each the removal takes as it goes - the worktree's own place in the record of the places of
        // hosts' copies - given up once the worktree has gone or the deletion has ended, read when it ends.
        var holding = new List<RunLockHandle>(handles);

        var removing = new TreeRemoval(layout, worktreeName, path, identity, discarded, holdsSubmodules, inspector);

        // What letting the lock file go met where a run held the worktree - a claim left at its place - goes out by the one way
        // out of work done under a lock (RunLockHandle.WhileHeldAsync), as what giving the lock up meets does: said beside
        // whatever the deletion answered, its refusal or, forced, the deletion done over that run, in that failure's own code
        // where it was done (KnownCauses.MetOnTheWayOut), never 0 with it unsaid; and raised beside whatever it raised - an
        // interruption, a place that could not be told - never lost to it.
        return await RunLockHandle.WhileHeldAsync(
            holding,
            () => refusal is not null ? Task.FromResult(refusal) : RemovedAsync(context, address, removing, treeConfig, own, holding, over, force, taking, records, cancellationToken),
            (ended, met) => ended with
            {
                Outcome = KnownCauses.MetOnTheWayOut(ended.Outcome, met),
                MetOnceDone = ended.MetOnceDone is { } before ? KnownCauses.Together([before, met]) : ended.Succeeded ? met : null,
            },
            lockMet).ConfigureAwait(false);

        // A refusal waiting does not change, said with every line of the copy a run or a sweep holds beside it; who holds it is
        // asked apart (CopiesHeldAsync), and only measured, so are its lines.
        WorktreeOutcome BesideKept(WorktreeOutcome refused)
            => kept is null || measureOnly
                ? refused
                : refused with { Outcome = refused.Outcome with { Details = [.. refused.Outcome.Details ?? [], .. kept.Outcome.Details ?? []] } };
    }

    /// <summary>
    /// The measure of removing the copies kept in a worktree, as the deletion's own check reads it: a place the look could not
    /// see past ends it raised, as their removal raises it, for whoever deletes the worktree to say naming it.
    /// </summary>
    /// <param name="measured">What the measure found.</param>
    private static WorkersGone Raising(WorkersGone measured)
    {
        if (measured.Place is { } place)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(place);
        }

        return measured;
    }

    /// <summary>
    /// What keeps the worktree, of what became of the copies kept in it - one a sweep or a run holds, one that could
    /// not be removed or told, or a family that could not be looked for - or null: the one that ends the deletion by the
    /// one ranking of them (<see cref="WorkersGone.End"/>), which the message, the cause and the code all read, so a held copy
    /// beside a family a full disk kept from being looked for is never said as a wait in 16. Each is said as what it is, in the
    /// words a host's copy kept says it in (<see cref="KeptCopyLine.Keeping"/>): only one a run still holds ends by waiting, and
    /// that one says so to a caller that can wait (<see cref="OutcomeCause.LockHeld"/>) only where nothing beside it keeps the
    /// worktree that waiting does not change, by the one rule of it (<see cref="WorkersGone.Waits"/>) - one held beside a copy
    /// that cannot be removed or told is waited for and put right alike, never a wait alone. Either way every line of what
    /// became of the copies is said with it - one held beside the failure that ranks first, the workers that went before it - as
    /// the asking and the removal alike say them. Where what holds a place in it held the removal of its host copies off - the
    /// deletion's own take says so (<paramref name="taken"/>), or where nothing is taken the measure
    /// (<see cref="WorkersRemoval.HeldOff"/>) - the worktree is kept forced too, and no force is offered: a force never takes
    /// another's hold. Where who holds a place in it could not be told (<see cref="TreeTaken.Untaken"/>,
    /// <see cref="WorkersRemoval.PlacesUntold"/>), a force is offered as the way past it, saying that a sync writing there could
    /// not be ruled out.
    /// </summary>
    /// <param name="worktreeName">The worktree's address.</param>
    /// <param name="gone">What became of the copies kept in it.</param>
    /// <param name="nothing">What is said of what was removed.</param>
    /// <param name="taken">What the deletion's hold of the worktree came to; the default where none was asked.</param>
    private static WorktreeOutcome? Kept(string worktreeName, WorkersGone gone, string nothing, TreeTaken taken = default)
    {
        var unruled = taken.Untaken is not null || gone.Removal.PlacesUntold ? ", though a sync writing there could not be ruled out" : string.Empty;
        var ends = gone.Kept is { } left
            ? CommandOutcome.Failed(
                gone.ExitCode!.Value,
                $"Worktree '{worktreeName}' was not deleted: {KeptCopyLine.Keeping(left)}. "
                    + (gone.Waits ? "Wait for it to end"
                        : left.Verdict == LegVerdict.RefusedLocked ? "Wait for it to end, and put right what else keeps it, said above"
                        : "Put that right and try again")
                    + (taken.Holder is not null || gone.Removal.HeldOff
                        ? $"; --force does not delete it either, as what holds a place in it holds the removal of its host copies off. {nothing}."
                        : $", or pass --force to delete the worktree with that copy in it{unruled}. {nothing}."),
                gone.Lines) with
            {
                Cause = gone.Waits ? OutcomeCause.LockHeld : OutcomeCause.None,
            }
            : gone.FailureEnds && gone.Failure is { } failure
                ? CommandOutcome.Failed(
                    gone.ExitCode!.Value,
                    $"The copies kept in worktree '{worktreeName}' could not be removed: {ReportText.Sentence(failure.Message)} Nothing of the worktree "
                    + $"was removed: put that right and try again, or pass --force to delete the worktree with them in it{unruled}.",
                    gone.Lines)
                : null;

        return ends is null ? null : WorktreeOutcome.Failed(ends);
    }

    /// <summary>
    /// What the deletion of the worktree at <paramref name="path"/> asks of its run lock, and takes: the worktree whole with
    /// everything kept inside it, as the removal of a host's copy does of that copy (<see cref="RunLock.RemovalCommand"/>),
    /// in the one spelling of a tree of this machine taken whole (<see cref="RunLock.LocalTreesWhole"/>).
    /// </summary>
    /// <param name="path">The worktree's directory.</param>
    /// <param name="own">The run of the deletion's that takes it.</param>
    /// <param name="within">The run of the caller's that holds it already, or null.</param>
    private LockRequest OwnTree(string path, RunId own, RunId? within)
        => _runLock.LocalTreesWhole(RunLock.RemovalCommand, own, path)[0] with { Within = within };

    /// <summary>
    /// Which run holds the worktree at <paramref name="path"/>, or something kept in it, as its deletion asks it
    /// (<see cref="OwnTree"/>), as the lock's refusal says it; or why that cannot be told; or neither, where none does. Only read.
    /// What cannot be told is the lock's one rule of it (<see cref="RunLock.AskHolder(HarnessLayout, LockRequest)"/>) - a tree an entry names whose way
    /// cannot be walked, above all (<see cref="TreeHeld.Failed"/>) - said in its own code and words, a place carried on the
    /// refusal it comes to, in the one wording of what the reading of who holds met (<see cref="HeldFailure.Worded"/>), so a
    /// place it and that reading both met is said alike and named once; a stop or a defect is raised.
    /// </summary>
    private (string? Said, HarnessException? Untold) HolderOf(HarnessLayout layout, string path, RunId? within)
    {
        var asked = _runLock.AskHolder(layout, () => OwnTree(path, RunId.New(), within));

        return asked.Untold is { } failed ? (null, UntoldOf(failed)) : (asked.Said, null);
    }

    /// <summary>
    /// Why who holds the worktree cannot be told, as its deletion says it: a lock file that does not read in the lock's own
    /// refusal (<see cref="RunLock.Unread"/>), and anything else that reading met in the one wording of it
    /// (<see cref="HeldFailure.Worded"/>).
    /// </summary>
    /// <param name="failed">What reading who holds it met.</param>
    private static HarnessException UntoldOf(Exception failed)
        => failed is HarnessException unread && KnownCauses.Answerable(unread) && RunLock.Unread(unread) ? unread : HeldFailure.Worded(failed);

    /// <summary>
    /// What the worktree's own run lock answers its deletion, asked only where the worktree is there - a tree gone already holds
    /// nothing to hold, and its deletion takes no lock of it (<see cref="DeleteAsync"/>) - and none of the copies kept in it keeps
    /// it (<see cref="WorkersGone.KeepsTheWorktree"/>), as the measure of their removal says them: whoever holds such a copy is the
    /// holder the deletion names, never said twice. The one rule of when the lock is asked and what it answered, which the
    /// deletion maps to its refusal (<see cref="RefusedWhereHeld"/>) and its measure to its line (<see cref="CopiesHeldAsync"/>),
    /// so a dry run and its --apply - a deletion's of an agent whose tree is gone, which takes no hold, among them - never ask it
    /// apart. Neither holder nor reason where it was not asked.
    /// </summary>
    private (string? Said, HarnessException? Untold) OwnLockAsked(HarnessLayout layout, string path, RunId? within, WorkersGone measured)
        => measured.KeepsTheWorktree || !_fileSystem.IsDirectoryOrUnlooked(path) ? (null, null) : HolderOf(layout, path, within);

    /// <summary>
    /// The refusal of a worktree's deletion by what its own run lock answered (<see cref="OwnLockAsked"/>): a run or a sweep holds
    /// it, which ends by waiting and says so to a caller that can (<see cref="OutcomeCause.LockHeld"/>); or whether one does
    /// cannot be told, in the code of what kept it from being - a place its way could not be seen past carried on, by the one
    /// owner of a stop part way (<see cref="KnownCauses.PartWay(Exception, int)"/>), as the measure of the removal keeps it
    /// (<see cref="KeptCopiesEnd.Of"/>), so a dry run and its --apply end alike. Null where none holds it.
    /// </summary>
    private static WorktreeOutcome? RefusedWhereHeld(string worktreeName, (string? Said, HarnessException? Untold) holder) => holder switch
    {
        ({ } said, _) => WorktreeOutcome.Failed(CommandOutcome.Refused(
            $"Worktree '{worktreeName}' was not deleted: {said} Wait for it to end, or pass --force to delete the worktree under it. Nothing was removed.",
            [HeldLine(said)]) with
        {
            Cause = OutcomeCause.LockHeld,
        }),
        (_, { } unread) => WorktreeOutcome.Failed(KnownCauses.PartWay(unread, unread.ExitCode).Outcome(
            $"Worktree '{worktreeName}' was not deleted: whether a run is at work in it cannot be told. {ReportText.Sentence(unread.Message)} "
            + "Put that right and try again, or pass --force to delete it all the same. Nothing was removed.")),
        _ => null,
    };

    /// <summary>The line a deletion says of the run that holds the worktree, or of the sweep of it that does, as the lock's refusal says it.</summary>
    private static string HeldLine(string said) => $"a run or a sweep is at work in the worktree: {said.TrimEnd('.')}";

    /// <summary>
    /// Takes the worktree's own run lock for its deletion (<see cref="OwnTree"/>), or says what ends it there with nothing
    /// removed: a run holds it, or the lock could not be taken. Two go on without it. A lock file there was no room to write
    /// (<see cref="FileHolds.NoRoom"/>) is no reason to keep what frees the disk: who holds the worktree is read then, by the lock's own
    /// asking of it (<see cref="RunLock.AskHolder(HarnessLayout, LockRequest)"/>), writing nothing, as a clean asks (<see cref="RunLock.HeldBy"/>) - held, it is refused as ever; by nobody, it goes on, warned that it did so
    /// unheld and why. And forced, nothing the lock says ends it: what it answered is a line of the deletion
    /// (<c>Over</c>), as a leg copy a run holds is. Either way what letting the lock file go met beside the run that holds the
    /// worktree - a claim left at its place (<see cref="LockAttempts.Met"/>) - is handed back (<c>Met</c>), for the deletion to
    /// say beside whatever it comes to, its refusal or the deletion done over that run.
    /// </summary>
    private async Task<(IReadOnlyList<RunLockHandle> Handles, WorktreeOutcome? Refused, IReadOnlyList<string> Over, Exception? Met)> TakenAsync(
        HarnessLayout layout,
        string worktreeName,
        string path,
        RunId own,
        RunId? within,
        bool force,
        CancellationToken cancellationToken)
    {
        (string? Said, HarnessException? Untold) holder;
        Exception? met = null;

        try
        {
            // The lock, or on a disk with no room to record it who holds the worktree, by the lock's one rule of that.
            var asked = await _runLock.TakenOrAskedAsync(
                layout,
                OwnTree(path, own, within),
                said => $"worktree '{worktreeName}' is deleted without its run lock, which no run holds and the disk has no room to record: {said} "
                    + "A run that starts in it meanwhile is not held off.",
                cancellationToken).ConfigureAwait(false);

            if (asked.Handle is { } handle)
            {
                return ([handle], null, [], null);
            }

            if (asked.Unrecorded is not null)
            {
                return ([], null, [], null);
            }

            holder = asked.Untold is { } untold ? (null, UntoldOf(untold)) : (asked.HeldBy, null);
            met = asked.Met;
        }
        catch (HarnessException unwritten) when (KnownCauses.Answerable(unwritten))
        {
            // The take failed, not the telling of who holds the worktree: said as its own, forced or not.
            var untaken = $"its run lock could not be taken: {ReportText.Sentence(unwritten.Message)}";

            return force
                ? ([], null, [untaken.TrimEnd('.')], null)
                : ([], Failed(
                    unwritten.ExitCode,
                    $"Worktree '{worktreeName}' was not deleted: {untaken} Put that right and try again, or pass --force to delete it all the same. Nothing was removed."), [], null);
        }
        catch (UntoldPathException place) when (force)
        {
            holder = (null, KnownCauses.Refusal(place));
        }

        if (force)
        {
            return ([], null, [holder.Said is { } held ? HeldLine(held) : $"whether a run is at work in the worktree could not be told: {holder.Untold!.Message.TrimEnd('.')}"], met);
        }

        return ([], RefusedWhereHeld(worktreeName, holder)!, [], met);
    }

    /// <summary>
    /// The removal of a worktree every check of its deletion has passed, and the copies kept in it, done under the worktree's
    /// own run lock (<see cref="TakenAsync"/>): the copies first, then the worktree, then what is kept of it elsewhere - the
    /// commit it stood on, and its copies on hosts.
    /// </summary>
    /// <param name="context">The repository.</param>
    /// <param name="address">The worktree's address.</param>
    /// <param name="removing">The worktree, and what its checks found.</param>
    /// <param name="treeConfig">Its own configuration, read while it was there, or null.</param>
    /// <param name="own">The run its lock is held by, whose hold keeps no copy kept in it.</param>
    /// <param name="holding">Where each hold the removal takes as it goes is added, given up with the worktree's own.</param>
    /// <param name="over">What its lock answered a forced deletion: said whatever the deletion comes to, and that --force deleted it all the same only where it did.</param>
    /// <param name="force">Whether every check was skipped.</param>
    /// <param name="taking">What the caller decides right before the first removal, or null.</param>
    /// <param name="records">What the deletion of many trees reads once.</param>
    /// <param name="cancellationToken">Stops it before its point of no return.</param>
    private async Task<WorktreeOutcome> RemovedAsync(
        HarnessContext context,
        WorktreeAddress address,
        TreeRemoval removing,
        HarnessConfig? treeConfig,
        RunId own,
        ICollection<RunLockHandle> holding,
        IReadOnlyList<string> over,
        bool force,
        Action? taking,
        RemovalRecords records,
        CancellationToken cancellationToken)
    {
        var (layout, worktreeName, path, identity, discarded, _, inspector) = removing;

        // What the caller decides once every check has passed comes now, right before the first removal.
        taking?.Invoke();

        // The copies kept in it go first, each as a copy is removed, by its marker and its claim: one still in use - a
        // sweep still running holds a worker, a run a leg copy - says the tree is, and keeps it; forced, the worktree goes
        // with what of it can be removed, that copy's files among them, and what is left is said.
        // The worktree's place is taken once, before any copy kept in it is looked for: nothing is made in it from then on, and
        // whether anything holds the removal off is that take's alone to say, whatever the look for the copies then meets.
        var taken = await _local.TreeHeldAsync(path, own, holding, cancellationToken).ConfigureAwait(false);
        var workers = await RemoveCopiesAsync(worktreeName, layout, path, own, measureOnly: false, cancellationToken, (own, taken)).ConfigureAwait(false);

        // A place the walk could not see past ended their removal once something had gone: the deletion ends on it, forced
        // or not, as it does where nothing had, and says which went first.
        if (workers.Removal.Untold is { } place)
        {
            var ended = KnownCauses.PartWay(place.Raised(), HarnessExit.Refused);

            return WorktreeOutcome.Failed(ended.Outcome(
                $"Worktree '{worktreeName}' was not deleted: the removal of the copies kept in it stopped part way. {ReportText.Sentence(ended.Why)} Nothing "
                + $"else of the worktree was removed: once that is put right, run '{ToolPackage.Command} {DeleteCommand} {worktreeName}' again to delete it.",
                [.. over, .. workers.Lines]));
        }

        // The last moment an interruption can stop this cleanly: the worktree itself is whole. One that came as its
        // copies went, or just after, is said with those that went - a copy gone is gone whoever is told, and nothing
        // else would ever say so - where one that found none to say is the command's own. From here the deletion goes
        // on after an interruption, which is reported at once; it can still be left partly done, and --force then
        // finishes it.
        if (workers.Interrupted || cancellationToken.IsCancellationRequested)
        {
            return workers.Lines.Count == 0
                ? throw new OperationCanceledException(cancellationToken)
                : WorktreeOutcome.Failed(CommandOutcome.Failed(
                    HarnessExit.Cancelled,
                    $"Deleting worktree '{worktreeName}' was interrupted as the copies kept in it were being removed. Nothing else of the "
                    + $"worktree was removed: run '{ToolPackage.Command} {DeleteCommand} {worktreeName}' again to delete it.",
                    [.. over, .. workers.Lines]));
        }

        // A sweep or a run that took one between the asking and the removal keeps the worktree as well, and so does one
        // that could not be removed: the others are gone by then, which what is said of it says. What holds a place in it
        // that held its removal off keeps it forced too, whatever else was met: a force never takes another's hold.
        if ((!force || taken.Holder is not null) && Kept(worktreeName, workers, "Nothing of the worktree was removed", taken) is { } late)
        {
            return late with { Outcome = late.Outcome with { Details = [.. over, .. late.Outcome.Details ?? []] } };
        }

        // Its place could not be taken, and nothing keeps it: it goes unheld, said, copies or none.
        if (taken.Untaken is { } unheld)
        {
            _runLock.SayUnheld(
                RunLock.RemovalCommand,
                $"'{path}' goes without its hold in the record of the places of hosts' copies, which could not be taken: {ReportText.Sentence(unheld.Message)} "
                + "Whether a sync is writing in it could not be ruled out, and one that writes there meanwhile is not held off.");
        }

        WorktreeOutcome outcome;

        // Past its point of no return: an interruption from here on is said, and the deletion goes on to its end, told
        // while it lasts, since a deletion stopped part way is a worktree nobody can check again. Only a second
        // interruption, the hard stop, ends it - the process with it.
        using (WarnIfInterrupted(worktreeName, cancellationToken))
        {
            outcome = await FinishedAsync(
                    worktreeName,
                    () => ForgettingAsync(
                        path,
                        () => identity.Membership is WorktreeMembership.AgentRepository or WorktreeMembership.BeingDeleted
                            ? RemoveRepositoryAsync(removing with { HostCopies = workers.HostCopies }, checksRan: !force)
                            : force
                            ? RemoveForcedAsync(layout.MainCheckoutRoot, worktreeName, path, identity.AdministrativeDirectory, inspector, $"run '{ToolPackage.Command} {DeleteCommand} {worktreeName} --force'")
                            : RemoveCheckedAsync(removing with { HostCopies = workers.HostCopies })))
                .ConfigureAwait(false);
        }

        // What became of its workers is said whichever way the worktree's own removal ended: they went before it, and
        // an outcome naming none of them would leave nobody knowing those copies are gone. One left in it went with it
        // where the worktree is gone, and is said so; where it is not, it is still there.
        WorktreeOutcome WithWorkers(WorktreeOutcome said)
        {
            IReadOnlyList<string> lines = said.Succeeded
                ? [.. over.Select(line => $"{line}; --force deletes it all the same"), .. workers.WentWithIt]
                : [.. over, .. workers.Lines];

            return lines.Count == 0 ? said : said with { Outcome = said.Outcome with { Details = [.. said.Outcome.Details ?? [], .. lines] } };
        }

        if (!outcome.Succeeded)
        {
            return WithWorkers(outcome);
        }

        if (discarded.Count > 0)
        {
            outcome = outcome with
            {
                Outcome = outcome.Outcome with
                {
                    Details = [.. outcome.Outcome.Details ?? [], $"discarded {ReportText.Counted(discarded.Count, "uncommitted change")}: {Names.All([.. discarded.Select(change => change.Shown)])}"],
                },
            };
        }

        // A worker left in it went with it - by --force, which chose to, or as a directory nothing says the harness made,
        // which goes as everything else in the worktree does: said, and never what fails the deletion asked for.
        outcome = WithWorkers(outcome);

        // Only once the worktree is really gone. Forgetting it earlier would lose the record of a
        // worktree a failed removal left in place. Not cancelled: the removal is past its point of
        // no return, and a record left behind would answer for a later worktree of the same name.
        var forgotten = await ForgetBaseCommitAsync(layout, worktreeName, CancellationToken.None).ConfigureAwait(false);
        return (await AndItsHostCopiesAsync(context, address, path, treeConfig, outcome, records, cancellationToken).ConfigureAwait(false)) with { Unforgotten = forgotten };
    }

    /// <summary>What removing the copies kept in a worktree did, as its deletion says it.</summary>
    /// <param name="Told">
    /// What was removed, and each copy left, with why, each line with what it is to the removal: said where the worktree
    /// is still there.
    /// </param>
    /// <param name="WentWithIt">
    /// The same, said once the worktree is gone: each copy left in it - held, not removed, nobody's the harness made,
    /// or not looked for at all - went with it.
    /// </param>
    /// <param name="Removal">
    /// What became of those that were looked for: none (<see cref="WorkersRemoval.None"/>) where none could be, which
    /// <paramref name="Failure"/> then says - so what became of them is never unsaid.
    /// </param>
    /// <param name="Failure">What kept them, or a family of them, from being looked for at all, or <see langword="null"/>.</param>
    private sealed record WorkersGone(IReadOnlyList<KeptCopyLine> Told, IReadOnlyList<string> WentWithIt, WorkersRemoval Removal, Exception? Failure)
    {
        /// <summary>
        /// The place the look at a family of the copies could not see past, met while they were only measured: it ends the measure
        /// naming that place, whatever else it met, as it ends their removal, which raises it. <see langword="null"/> otherwise.
        /// </summary>
        public UntoldPathException? Place { get; init; }

        /// <summary>
        /// What a family asked past where the measure ends says (<see cref="Told"/> holds what the removal meets): measured for
        /// who holds its copies alone, which the removal never reaches. Empty where nothing was asked past it.
        /// </summary>
        public IReadOnlyList<KeptCopyLine> Past { get; init; } = [];

        /// <summary>
        /// The copies hosts keep in the worktree that the walk of their family found (<see cref="LocalSyncTransport.HostCopiesIn"/>,
        /// <see cref="WorkersRemoval.Found"/>), each that would go or went and each left: no work of the worktree's, so its checks and their second look leave each
        /// out of what would be lost (<see cref="WorktreeInspector.FindAsync"/>). Empty where that family was not looked for.
        /// </summary>
        public IReadOnlyList<string> HostCopies { get; init; } = [];

        /// <summary>The lines of <see cref="Told"/>, as the deletion says them.</summary>
        public IReadOnlyList<string> Lines => [.. Told.Select(told => told.Line)];

        /// <summary>
        /// Whether the measure ends before the next family: one could not be looked for, a place stopped the look, their
        /// removal met a place once something had gone, or it was stopped - so no family after a stop is looked for.
        /// </summary>
        public bool EndsTheAsking => Failure is not null || Removal.Untold is not null || Place is not null || Removal.Interrupted;

        /// <summary>
        /// Where removing them ends, as the dry run of a deletion foretells it: a place the look could not see past naming it
        /// (13), else what ends the deletion (<see cref="ExitCode"/>); <see langword="null"/> where none is left that asking
        /// again would remove.
        /// </summary>
        public KeptCopiesEnd? Ends => Place is { } place ? KeptCopiesEnd.At(place) : ExitCode is { } code ? KeptCopiesEnd.Coded(code) : null;

        /// <summary>
        /// Where removing them ends where no waiting changes it, by the one rule of whether the copies kept in a worktree wait or
        /// stop (<see cref="KeptCopiesAsked.StopOf"/>) over what ends the deletion (<see cref="Ends"/>): delete-worktree reads it
        /// (<see cref="Waits"/>), and so does who holds them (<see cref="CopiesHeldAsync"/>, through <see cref="KeptCopiesAsked.Of"/>),
        /// and through that a deletion's dry run and its stopped --apply.
        /// </summary>
        public KeptCopiesEnd? Stop => KeptCopiesAsked.StopOf(Told, Ends);

        /// <summary>
        /// Whether what keeps the worktree ends by waiting: a copy a run or a sweep holds keeps it (<see cref="Kept"/>), and
        /// nothing that waiting does not change stops the removal beside it (<see cref="Stop"/>).
        /// </summary>
        public bool Waits => Kept is { Verdict: LegVerdict.RefusedLocked } && Stop is null;

        /// <summary>
        /// What measuring a family says where the look at it met <paramref name="place"/>, which it could not see past: a line
        /// that says so (<see cref="KeptCopyLine.PastSeeing"/>), carrying the place, and nothing else of that family.
        /// </summary>
        /// <param name="place">The place.</param>
        public static WorkersGone PastSeeing(UntoldPathException place)
            => new([KeptCopyLine.PastSeeing(place)], [], WorkersRemoval.None, Failure: null) { Place = place };

        /// <summary>
        /// The copy that keeps the worktree, or <see langword="null"/> where none does, or where the failure that kept a family
        /// of them from being looked for ranks first (<see cref="End"/>).
        /// </summary>
        public WorkerLeft? Kept => End.KeptAt is { } at && at < Removal.Left.Count ? Removal.Left[at] : null;

        /// <summary>Whether the failure that kept a family of the copies from being looked for is what ends the deletion (<see cref="End"/>).</summary>
        public bool FailureEnds => Failure is not null && End.KeptAt == Removal.Left.Count;

        /// <summary>
        /// Whether something kept in the worktree keeps it, so that its deletion names that and asks its own run lock nothing: a
        /// copy that keeps it (<see cref="Kept"/>), the failure that kept a family of them from being looked for
        /// (<see cref="FailureEnds"/>), or a place the look could not see past (<see cref="Place"/>).
        /// </summary>
        public bool KeepsTheWorktree => Place is not null || Kept is not null || FailureEnds;

        /// <summary>Whether the removal was stopped before every copy had been dealt with.</summary>
        public bool Interrupted => Removal.Interrupted;

        /// <summary>
        /// The exit code what ends the deletion leaves it with (<see cref="End"/>): the code the copy that keeps it carries -
        /// refused where a sweep or a run holds one, which ends by waiting, and where one could not be removed or told, the
        /// code of what left it so, a file the system would not let go or a marker the disk would not give
        /// <see cref="HarnessExit.FileFailed"/> - or, where the failure that kept a family of them from being looked for ranks
        /// first, the code of what kept them from it (<see cref="KnownCauses.CodeOfWhatStopped(Exception)"/>: a file's
        /// <see cref="HarnessExit.FileFailed"/>, git's <see cref="GitFailure.Exit"/>, a refusal's own) - but a
        /// stop's, a copy a stop left part way (130, or the stopped verdict's 21), which the removal ends in as the stopped
        /// verdict's code (<see cref="HarnessExit.Incomplete"/>, <see cref="Verdicts.OfARemoval"/>): 21 for a stop on a host or
        /// part way, while a deletion that was itself interrupted ends 130, said by its own word
        /// (<see cref="WorkersRemoval.ExitCode"/>); or <see langword="null"/> where none is left that asking again would remove.
        /// </summary>
        public int? ExitCode => End.ExitCode;

        /// <summary>
        /// What ends the deletion, by the one ranking of a removal that leaves copies (<see cref="WorkersRemoval.EndBeside"/>):
        /// each copy left by its verdict and code, then the failure that kept a family of them from being looked for - a
        /// file failure or a refusal, each named: a place the listing could not look in
        /// (<see cref="WorktreeInspector.CouldNotBeLookedIn"/>) - in the code of what kept them (<see cref="KnownCauses.CodeOfWhatStopped(Exception)"/>),
        /// weighed by the one map of the code copies were left with (<see cref="Verdicts.OfACopyLeft"/>), as a copy left so
        /// is: so a full disk (file-failed, 16) ends it before a copy a run holds (refused-locked, 13), one held before a
        /// failure of git's (failed, 20), and a family the listing could not look in (file-failed, 16) before a worker left
        /// for a refusal (failed, 13); poisoned only for a defect's code. The message, the cause and the code all read it.
        /// </summary>
        private RemovalEnd End
            => Removal.EndBeside(Failure is { } failure
                ? [(Verdicts.OfACopyLeft(KnownCauses.CodeOfWhatStopped(failure)), KnownCauses.CodeOfWhatStopped(failure))]
                : []);
    }

    /// <summary>
    /// What removing the copies kept in the worktree at <paramref name="path"/> - the mutation workers its sweeps made,
    /// the copies of it its legs work in, and the copies hosts keep that lie in it - would leave, each line in its family's
    /// own words and with what it is to
    /// the removal - a copy a run or a sweep holds, what the removal cannot take as it stands, or what is only said -
    /// asked only to measure: nothing is removed, written or reclaimed. What its deletion asks before it removes anything,
    /// asked by a dry run of the deletion, and by one whose removal stopped, for who holds them. The measure of their removal
    /// says them (<see cref="RemoveCopiesAsync"/>), and where that removal ends: the one owner of the families' order and of
    /// what ends the asking. A family it would not reach is asked all the same, for who holds its copies alone.
    /// </summary>
    /// <param name="name">The worktree's address, for the command that removes what was left.</param>
    /// <param name="layout">The repository, whose run lock says whether a run holds a leg copy.</param>
    /// <param name="path">The worktree's directory.</param>
    /// <param name="within">The run of the caller's that holds the worktree already, whose hold is none (<see cref="DeleteAsync"/>); null where it holds nothing.</param>
    /// <param name="cancellationToken">Stops the asking between copies.</param>
    public async Task<KeptCopiesAsked> CopiesHeldAsync(string name, HarnessLayout layout, string path, RunId? within = null, CancellationToken cancellationToken = default)
    {
        // Nothing is kept where no directory is - a tree gone, a file or a dead link at its place, which its removal refuses for what
        // it is before it asks for any copy (RefuseNoDirectory): looked in, it would end the dry run in the code of that look.
        if (!_fileSystem.MayBeADirectory(path))
        {
            return KeptCopiesAsked.None;
        }

        var measured = await RemoveCopiesAsync(name, layout, path, within, measureOnly: true, cancellationToken).ConfigureAwait(false);
        var told = measured.Told;

        // The worktree's own lock as its deletion asks it (OwnLockAsked), each answer a line: none where what is kept keeps it.
        // One that does not read, or whose reading met anything else that keeps who holds from being told - a tree an entry
        // names whose way cannot be walked - is why its line is said, in the words the one reader of who holds says it in
        // (HolderOf), so whoever says it says it once.
        return OwnLockAsked(layout, path, within, measured) switch
        {
            ({ } said, _) => KeptCopiesAsked.Of([.. told, KeptCopyLine.Held(path, HeldLine(said), new LockAsked(layout, OwnTree(path, RunId.New(), within)))], measured.Past, measured.Ends),
            (_, { } unread) => KeptCopiesAsked.Of(
                [.. told, KeptCopyLine.Stopping($"whether a run is at work in the worktree cannot be told: {unread.Message.TrimEnd('.')}", unread.ExitCode, unread.Message.TrimEnd('.'))],
                measured.Past,
                KeptCopiesEnd.Of(unread)),
            _ => KeptCopiesAsked.Of(told, measured.Past, measured.Ends),
        };
    }

    /// <summary>
    /// Removes the copies kept in the worktree at <paramref name="path"/> - the mutation workers its sweeps made, and the
    /// copies of it its legs work in, each of whichever variant, and the copies hosts keep that lie in it - and says what it
    /// did: what was removed, and each left,
    /// with why. Asked only to measure, it removes none, and says each that would be left - and where the removal ends: a place
    /// a look cannot see past is then a line of its own that ends it naming the place (<see cref="WorkersGone.Place"/>), where
    /// the removal raises it; and a family the removal would not reach is asked all the same, for who holds its copies alone
    /// (<see cref="WorkersGone.Past"/>). A removal has taken the worktree's own place in the record of the places of hosts'
    /// copies before any family is asked (<see cref="RemovedAsync"/>): held off - a sync writes into a copy in it,
    /// or another removal holds one - no copy of any family is removed, and what holds it off is on the answer
    /// (<see cref="WorkersRemoval.HeldOff"/>) whatever the look for the host copies then meets, so a force never goes past it.
    /// The one owner of the families' order and of what ends the asking, for the removal and for every measure of it.
    /// </summary>
    /// <param name="name">The worktree's address, for the command that removes what was left.</param>
    /// <param name="layout">The repository, whose run lock says whether a run holds a leg copy.</param>
    /// <param name="path">The worktree's directory.</param>
    /// <param name="within">
    /// The run asking within the worktree's hold, whose hold keeps none of them: the deletion's own where it holds the worktree,
    /// or the caller's that holds it already (<see cref="DeleteAsync"/>); null where none does.
    /// </param>
    /// <param name="measureOnly">Whether to say what would be left, and remove nothing.</param>
    /// <param name="cancellationToken">Stops the removal between copies.</param>
    /// <param name="holding">
    /// The deletion's run and what its hold of the worktree came to, for the worktree's own place in the record of the places of hosts'
    /// copies, held from before any copy kept in it is looked for until the worktree has gone (<see cref="LocalSyncTransport.TreeHeldAsync"/>);
    /// null where it is only measured.
    /// </param>
    private async Task<WorkersGone> RemoveCopiesAsync(
        string name,
        HarnessLayout layout,
        string path,
        RunId? within,
        bool measureOnly,
        CancellationToken cancellationToken,
        (RunId Run, TreeTaken Took)? holding = null)
    {
        // The workers first: a sweep's are asked about as they always were, through the transport - which on a host
        // serving a removal is that host's own. The leg copies never leave this machine, so they are asked of the local
        // slot directly, by the run lock that holds them - a sweep in one holding it whole - and each goes whole, with
        // whatever it keeps: so the workers asked about here are the worktree's own, and a leg copy that cannot be looked
        // for is said as the leg copies.
        // Then the copies hosts keep that lie in the worktree - in a slot too, under a name no family there claims - which a
        // host's repositoryPath may name: a run
        // another machine sent works in one holding it in its own lock alone, which is asked as each goes, before the worktree
        // takes it with everything else it holds.
        // Held off, only the host copies are asked, which are left with what holds them: no copy of any family goes.
        Task<WorkersGone> HostCopiesFamily(bool measuring) => RemoveHostCopiesAsync(name, path, holding, measuring, cancellationToken);

        Func<bool, Task<WorkersGone>>[] families = holding is { Took.Holder: not null }
            ? [HostCopiesFamily]
            :
            [
                measuring => RemoveWorkersAsync(name, path, measuring, cancellationToken),
                measuring => RemoveLegCopiesAsync(name, layout, path, within, measuring, cancellationToken),
                HostCopiesFamily,
            ];

        WorkersGone? gone = null;

        for (var at = 0; at < families.Length; at++)
        {
            WorkersGone family;

            try
            {
                family = await FamilyAsync(families[at], measureOnly).ConfigureAwait(false);
            }
            catch (UntoldPathException untold) when (!measureOnly && gone is { Removal.Removed.Count: > 0 })
            {
                // Met before any copy of this family went, once one of a family before it had: kept beside those that went, as
                // a family's own removal keeps one met after the first of them (WorkersRemoval.Untold).
                return gone with { Removal = gone.Removal with { Untold = UntoldPlace.Of(untold) } };
            }

            // The families' removals as one (WorkersRemoval.And): which copy keeps the worktree, and the code it keeps it in,
            // decided across all of them by the one owner of it inside one removal (WorkersRemoval.Kept, ExitCode) - the kind
            // the verdict ranks first, the highest code among those - never by which family was asked first; and stopped
            // where any was. The copy that keeps it says which family's it is (WorkerLeft.Copy).
            gone = gone is null
                ? family
                : new WorkersGone(
                    [.. gone.Told, .. family.Told],
                    [.. gone.WentWithIt, .. family.WentWithIt],
                    gone.Removal.And(family.Removal),
                    family.Failure) with
                {
                    Place = family.Place,
                    HostCopies = [.. gone.HostCopies, .. family.HostCopies],
                };

            if (family.EndsTheAsking)
            {
                // Measured only, each family the removal would not reach is asked all the same, for who holds its copies alone.
                if (measureOnly)
                {
                    var past = new List<KeptCopyLine>();
                    var found = new List<string>(gone.HostCopies);

                    foreach (var rest in families[(at + 1)..])
                    {
                        var asked = await FamilyAsync(rest, measuring: true).ConfigureAwait(false);

                        past.AddRange(asked.Told);
                        found.AddRange(asked.HostCopies);
                    }

                    return gone with { Past = past, HostCopies = found };
                }

                return gone;
            }
        }

        return gone!;

        // One family asked: measured only, a place the look at it could not see past is a line of it that carries the place,
        // never raised; asked to go, it is raised as it came, for the removal to end on.
        static async Task<WorkersGone> FamilyAsync(Func<bool, Task<WorkersGone>> family, bool measuring)
        {
            try
            {
                return await family(measuring).ConfigureAwait(false);
            }
            catch (UntoldPathException place) when (measuring)
            {
                return WorkersGone.PastSeeing(place);
            }
        }
    }

    /// <summary>
    /// Removes the copies of the worktree at <paramref name="path"/> its legs work in, kept in it, and says what it did: what
    /// was removed, and each left, with why. Asked only to measure, it removes none, and says each that would be left.
    /// </summary>
    /// <param name="name">The worktree's address, for the command that removes what was left.</param>
    /// <param name="layout">The repository, whose run lock says whether a run holds a leg copy.</param>
    /// <param name="path">The worktree's directory.</param>
    /// <param name="within">
    /// The run asking within the worktree's hold, whose hold keeps none of them: the deletion's own where it holds the worktree,
    /// or the caller's that holds it already (<see cref="DeleteAsync"/>); null where none does.
    /// </param>
    /// <param name="measureOnly">Whether to say what would be left, and remove nothing.</param>
    /// <param name="cancellationToken">Stops the removal between copies.</param>
    private async Task<WorkersGone> RemoveLegCopiesAsync(string name, HarnessLayout layout, string path, RunId? within, bool measureOnly, CancellationToken cancellationToken)
    {
        WorkersRemoval copies;

        try
        {
            copies = await _local.RemoveInSlotAsync(path, HarnessLayout.LegsDirectoryName, LegCopies.Claims(_runLock, layout, DeleteCommand, within), measureOnly, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex))
        {
            return Unlooked("leg copies", ex, again: null);
        }

        // A leg copy a run holds is held by the lock, which is asked for its holder as its removal asks it.
        return Told(copies, LegCopies.Member, name, measureOnly, copy => new LockAsked(layout, LegCopies.Whole(copy.Path, DeleteCommand) with { Within = within }), cancellationToken);
    }

    /// <summary>
    /// Removes the copies hosts keep that lie in the worktree at <paramref name="path"/> - in a slot too, under a name no family
    /// there claims - a host's
    /// repositoryPath may name a directory in it, and a run another machine sent works in its copy there, holding it in the
    /// copy's own lock alone - each as a host removes one (<see cref="LocalSyncTransport.RemoveHostCopiesInTreeAsync(string, bool, CancellationToken)"/>), and
    /// says what it did: what was removed, and each left, with why. Asked only to measure, it removes none, and says each that
    /// would be left.
    /// </summary>
    /// <param name="name">The worktree's address, for the command that removes what was left.</param>
    /// <param name="path">The worktree's directory.</param>
    /// <param name="holding">The deletion's run and what its hold of the worktree's own place came to, held until it has gone; null where none was asked.</param>
    /// <param name="measureOnly">Whether to say what would be left, and remove nothing.</param>
    /// <param name="cancellationToken">Stops the removal between copies.</param>
    private async Task<WorkersGone> RemoveHostCopiesAsync(string name, string path, (RunId Run, TreeTaken Took)? holding, bool measureOnly, CancellationToken cancellationToken)
    {
        WorkersRemoval copies;

        try
        {
            // Removed, the worktree's place is held by the deletion's own run until the worktree has gone (the caller gives the
            // holds up).
            copies = holding is { } hold && !measureOnly
                ? await _local.RemoveHostCopiesInTreeAsync(path, hold.Run, hold.Took, cancellationToken).ConfigureAwait(false)
                : await _local.RemoveHostCopiesInTreeAsync(path, measureOnly, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex))
        {
            return Unlooked("host copies", ex, again: $"'{ToolPackage.Command} {DeleteCommand} {name}'");
        }

        // A host copy a run holds is held by the copy's own lock, which no lock of the repository's names: its line names the run.
        // Every copy the walk found - to go, gone or left - is no work of the worktree's (WorkersGone.HostCopies).
        return Told(copies, HostCopies.Member, name, measureOnly, asked: null, cancellationToken) with { HostCopies = copies.Found };
    }

    /// <summary>
    /// What a deletion says of what removing one family of the copies kept in the worktree did - what was removed, and each
    /// left, with why, in the family's own words (<see cref="KeptCopyLine.Left"/>): the one wording of it, for every family.
    /// </summary>
    /// <param name="removal">What the removal did, or would do.</param>
    /// <param name="member">What a line calls one copy of the family (<see cref="KeptCopyLine.Called"/>).</param>
    /// <param name="name">The worktree's address, for the command that removes what was left.</param>
    /// <param name="measureOnly">Whether it was asked only to measure: an interruption then is the command's own, raised.</param>
    /// <param name="asked">
    /// What a lock is asked for the holder of a copy left, and which lock, where the repository's lock holds the family's
    /// copies; null where a claim does, or where each copy left says it (<see cref="WorkerLeft.Asked"/>), as a host copy does.
    /// </param>
    /// <param name="cancellationToken">The stop an interruption is raised for.</param>
    private static WorkersGone Told(WorkersRemoval removal, string member, string name, bool measureOnly, Func<WorkerLeft, LockAsked>? asked, CancellationToken cancellationToken)
    {
        // Asked only to measure, nothing went: an interruption then has nothing to say first, and is the command's own.
        if (measureOnly && removal.Interrupted)
        {
            throw new OperationCanceledException(cancellationToken);
        }

        var again = $"'{ToolPackage.Command} {DeleteCommand} {name}'";
        IReadOnlyList<KeptCopyLine> went = !measureOnly && removal.Removed.Count > 0
            ? [KeptCopyLine.Said($"removed {ReportText.Counted(removal.Removed.Count, member)} kept in it, {DiskSpace.Size(removal.Bytes)}: "
                + string.Join(", ", removal.Removed.Select(copy => $"'{copy.Path}'")))]
            : [];
        var left = removal.Left.Select(copy => KeptCopyLine.Left(copy, again, asked?.Invoke(copy))).ToList();

        return new WorkersGone(
            [.. went, .. left.Select(copy => copy.Told)],
            [.. went.Select(line => line.Line), .. left.Select(copy => copy.WentWithIt)],
            removal,
            Failure: null);
    }

    /// <summary>What a deletion says of a family of the copies kept in the worktree that could not be looked for, over <paramref name="met"/>.</summary>
    /// <param name="members">What the family's copies are called, in the plural.</param>
    /// <param name="met">What kept them from being looked for.</param>
    /// <param name="again">The command that removes them once that is put right, where the line names it.</param>
    private static WorkersGone Unlooked(string members, Exception met, string? again)
        => new(
            [KeptCopyLine.Unlooked($"the {members} kept in it could not be removed: {met.Message.TrimEnd('.')}{(again is null ? string.Empty : $"; {again} removes them once that is put right")}", met)],
            [$"the {members} kept in it could not be looked for, and went with it: {met.Message.TrimEnd('.')}"],
            WorkersRemoval.None,
            met);

    /// <summary>
    /// Removes the mutation workers kept in the worktree at <paramref name="path"/> - each a copy of it a sweep made, of
    /// whichever variant - and says what it did: what was removed, and each left, with why. Asked only to measure, it
    /// removes none, and says each that would be left.
    /// </summary>
    /// <param name="name">The worktree's address, for the command that removes what was left.</param>
    /// <param name="path">The worktree's directory.</param>
    /// <param name="measureOnly">Whether to say what would be left, and remove nothing.</param>
    /// <param name="cancellationToken">Stops the removal between workers.</param>
    private async Task<WorkersGone> RemoveWorkersAsync(string name, string path, bool measureOnly, CancellationToken cancellationToken)
    {
        WorkersRemoval removal;

        try
        {
            removal = await _local.RemoveWorkersInTreeAsync(path, measureOnly, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex))
        {
            return Unlooked("mutation workers", ex, again: $"'{ToolPackage.Command} {DeleteCommand} {name}'");
        }

        // A worker a sweep holds is held by that sweep's claim, which names its holder on the line.
        return Told(removal, Mutations.MutationWorkers.Member, name, measureOnly, asked: null, cancellationToken);
    }

    public async Task<IReadOnlyList<WorktreeListing>> ListAsync(
        string startDirectory,
        CancellationToken cancellationToken = default)
    {
        var context = await _contextLoader.LoadAsync(startDirectory, cancellationToken).ConfigureAwait(false);
        var worktreesDirectory = context.Layout.WorktreesDirectoryUnder(context.Config.Worktrees.Root);

        // A root that could not be looked at is listed, and raises what kept it: never taken for one that holds none.
        if (!_fileSystem.IsDirectoryOrUnlooked(worktreesDirectory))
        {
            return [];
        }

        // Only what git records as a worktree is one. Every directory under the root was counted, so
        // a data directory a script keeps there read as a sixth worktree beside git's five, and
        // a listing that disagrees with git's own record is one nobody can act on. Read from git's
        // record rather than guessed from a directory's contents, and matched by resolved path, the
        // way git lists them: if the record cannot be read, the command fails rather than listing
        // directories nobody checked. Where an isolated agent's work writes the main checkout's git directory, no git lists them
        // and the places alone are read from its records, which is all a listing takes of them and nothing is deleted on.
        var main = context.Layout.MainCheckoutRoot;
        var worktrees = await _gitClient.GetMainWorktreeAsync(main, main, cancellationToken).ConfigureAwait(false) is var (_, listing)
            ? listing
            : throw GitFailure.Of($"Could not list the worktrees: '{ReportText.Printable(main)}' is no git repository's tree.");
        var registered = worktrees.EachPlaced()
            .Where(worktree => !worktree.IsMain)
            .ToList();

        var names = new List<(string Name, string Path, string Kind)>();
        var inspector = new WorktreeInspector(_gitClient, _fileSystem, _platform, _output);
        var repositories = new AgentRepositories(_gitClient, _fileSystem);

        foreach (var directory in Directories(worktreesDirectory, "the worktrees root"))
        {
            var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(directory));

            if (string.IsNullOrEmpty(name) || await TakeListedAsync(directory, name, orchestrator: null).ConfigureAwait(false))
            {
                continue;
            }

            // A directory that is no worktree may be an orchestrator's, holding its agents' worktrees, each listed by
            // both names; one holding none is said to be no worktree, as any other directory there is. One that cannot
            // be looked in is said too, and listed as nothing: what it holds is never guessed at.
            var agents = 0;
            IReadOnlyList<string> children;

            try
            {
                children = Directories(directory, $"'{name}' under the worktrees root");
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex))
            {
                _output.Warn(ListCommand, $"{ex.Message.TrimEnd('.')}, so no worktree below it is listed.");
                continue;
            }

            foreach (var child in children)
            {
                var agent = Path.GetFileName(Path.TrimEndingDirectorySeparator(child));

                if (!string.IsNullOrEmpty(agent) && await TakeListedAsync(child, agent, orchestrator: name).ConfigureAwait(false))
                {
                    agents++;
                }
            }

            if (agents == 0)
            {
                _output.Detail(
                    ListCommand,
                    $"'{name}' is under the worktrees root and is not a worktree git records, so it is not listed");
            }
        }

        // Whether the directory is a worktree git records, or an agent's repository, listed under its address; one holding
        // a .git entry that is neither is said, and taken as dealt with, since it is nobody's orchestrator. So is one that
        // cannot be told - it cannot be looked in, its .git or the configuration there does not read, or what its .git or
        // git's record of it names cannot be looked at, or leads where nothing can tell: said with why, nothing below it
        // listed, and the rest listed, for one directory is never the end of every other's listing. What git fails at, and
        // git's own records unread, are no directory's and end it.
        async Task<bool> TakeListedAsync(string directory, string name, string? orchestrator)
        {
            var address = orchestrator is null ? WorktreeAddress.Plain(name) : WorktreeAddress.Nested(orchestrator, name);
            string? recorded;

            try
            {
                var resolved = Followed(directory);

                if (inspector.RecordAt(registered, resolved) is not null)
                {
                    names.Add((address.Name, resolved, WorktreeListing.WorktreeKind));
                    return true;
                }

                if (SaidBeingDeleted())
                {
                    return true;
                }

                if (!WorktreeInspector.HoldsOwnGit(_fileSystem, directory))
                {
                    return false;
                }

                if (await repositories.IsAtAsync(context.Layout.MainCheckoutRoot, address, directory, cancellationToken).ConfigureAwait(false))
                {
                    names.Add((address.Name, resolved, WorktreeListing.RepositoryKind));
                    return true;
                }

                // Begun as git was asked, which is why it is none any more.
                if (SaidBeingDeleted())
                {
                    return true;
                }

                recorded = await inspector.MovedFromAsync(context.Layout.MainCheckoutRoot, directory, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (KnownCauses.UnplacedOrPlace(ex) && IsThatDirectorys(ex))
            {
                return SaidUntold(address, ex);
            }

            bool SaidBeingDeleted()
            {
                if (!repositories.DeletionBegan(context.Layout.MainCheckoutRoot, address, directory))
                {
                    return false;
                }

                _output.Warn(
                    ListCommand,
                    $"'{address.Name}' is not listed: its deletion has begun and is not finished. Where no command is at it, '{ToolPackage.Command} {DeleteCommand} {address.Name}' finishes it.");
                return true;
            }

            if (recorded is not null)
            {
                // Said without being asked, and never as a directory to delete: a worktree whose checkout was moved by hand
                // is still one, its work all in it, and git's record of it names where it was.
                _output.Warn(
                    ListCommand,
                    $"'{address.Name}' is not listed: {WorktreeInspector.SaidMoved(context.Layout.MainCheckoutRoot, directory, recorded)}.");
                return true;
            }

            if (worktrees.FromRecords && WorktreeInspector.HoldsOwnGitOrUnlooked(_fileSystem, directory))
            {
                // A record the work took away tells of no worktree gone: nothing is said to be deleted on it.
                _output.Warn(
                    ListCommand,
                    $"'{address.Name}' holds a .git entry, and no record here names it as a worktree. It is not listed: while an isolated agent's work runs in this "
                    + "repository, which it may write, whether it is one cannot be told. Leave it, and list them again once no work runs here.");
                return true;
            }

            if (WorktreeInspector.HoldsOwnGitOrUnlooked(_fileSystem, directory))
            {
                // Said without being asked. A directory holding a .git entry that git no longer
                // records is what a removal leaves when git's record went and a file in use did not,
                // and its name stays taken: dropped from the listing silently, it looks free.
                _output.Warn(
                    ListCommand,
                    $"'{address.Name}' holds a .git entry, and git records no worktree there: {WorktreeInspector.UnrecordedWhy}. "
                    + "It is not listed, and no worktree can be made at its path until it is gone; look inside for "
                    + $"anything wanted, then delete '{directory}'.");
                return true;
            }

            return false;
        }

        // Whether what kept a directory from being told is its own: a place a look could not see past, or a failure its look
        // or its reader marks as the directory's (HarnessException.OneDirectorys) where it met it - never by the code, nor by
        // a failure being one of a file's, which git failing shares: its output that can no longer be read among them.
        static bool IsThatDirectorys(Exception met)
            => KnownCauses.Meaning(met).Untold is not null || met is HarnessException { OneDirectorys: true };

        // The directory's links followed, which is its own look: one that fails is the directory's.
        string Followed(string directory)
        {
            try
            {
                return _fileSystem.ResolveLinks(directory);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                throw KnownCauses.OfADirectory(ex, why => $"'{directory}' could not be followed: {why}");
            }
        }

        // A directory that cannot be told, said as one not listed - nor what is below it, where it may be an orchestrator's.
        bool SaidUntold(WorktreeAddress address, Exception why)
        {
            _output.Warn(
                ListCommand,
                $"'{address.Name}' is not listed{(address.IsNested ? string.Empty : ", nor any worktree below it")}: {ReportText.Sentence(KnownCauses.Meaning(why).Message)}");
            return true;
        }

        var listed = names.OrderBy(worktree => worktree.Name, StringComparer.Ordinal).ToList();
        var bases = await WorktreeKeepalive.ReadBasesAsync(_gitClient, context.Layout.MainCheckoutRoot, [.. listed.Select(worktree => worktree.Name)], cancellationToken).ConfigureAwait(false);

        return [.. listed.Select((worktree, at) => new WorktreeListing(worktree.Name, bases[at]) { Path = worktree.Path, Kind = worktree.Kind })];
    }

    /// <summary>The directories directly in <paramref name="directory"/>; one that cannot be looked in raises, named as <paramref name="what"/>.</summary>
    /// <exception cref="HarnessException">It could not be looked in (<see cref="HarnessExit.FileFailed"/>).</exception>
    private IReadOnlyList<string> Directories(string directory, string what)
    {
        try
        {
            return [.. _fileSystem.EnumerateDirectories(directory)];
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.UnplacedInOtherWords(ex, why => $"{what}, '{ReportText.Printable(directory)}', could not be looked in: {why.TrimEnd('.')}");
        }
    }

    /// <summary>Whether <paramref name="name"/> is an orchestrator's: a directory of that name is kept among the orchestrators'.</summary>
    /// <exception cref="HarnessException">It could not be looked at (<see cref="HarnessExit.FileFailed"/>): never read as an orchestrator's name, nor as none's.</exception>
    private bool IsOrchestrators(HarnessLayout layout, string name)
    {
        var directory = Orchestration.OrchestratorLayout.Of(layout, name).Directory;

        try
        {
            return _fileSystem.IsDirectoryOrRaise(directory);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.UnplacedInOtherWords(ex, why => $"Whether '{name}' is an orchestrator's name could not be told: '{ReportText.Printable(directory)}' could not be looked at: {why}");
        }
    }

    /// <summary>
    /// The refusal of an address that is a live agent's worktree, or that may be; <see langword="null"/> where it is no
    /// live agent's. Live is as the agent's own record says it, read by the one reader of orchestrators' records
    /// (<see cref="Orchestration.OrchestrationStore"/>): an agent of the orchestrator the address names, of the name it
    /// names, neither closed nor deleted (<see cref="Orchestration.AgentStates.Live"/>), working in a worktree of its own
    /// whose path is this one - under the worktrees root its record names, whatever the configuration says now. A
    /// closed agent's worktree is not refused, since its removal is what delete-agent's own remedies name; nor is a
    /// directory at the address of an agent made under another root. A record that cannot be read refuses as well: whether
    /// the worktree is a live agent's cannot be told, and "cannot tell" never reads as "it is not".
    /// </summary>
    /// <param name="layout">The repository.</param>
    /// <param name="address">The address, an agent's: <c>orchestrator/agent</c>.</param>
    /// <param name="path">The worktree's directory at that address.</param>
    private WorktreeOutcome? RefuseALiveAgentsWorktree(HarnessLayout layout, WorktreeAddress address, string path)
    {
        var (orchestrator, agent) = (address.Segments[0], address.Segments[1]);
        Orchestration.AgentRecord? record;

        try
        {
            record = new Orchestration.OrchestrationStore(_fileSystem, _output).ReadAgent(Orchestration.OrchestratorLayout.Of(layout, orchestrator), agent);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return Refused(
                $"Whether worktree '{address.Name}' is the worktree of a live agent of orchestrator '{orchestrator}' cannot be told: {ReportText.Sentence(ex.Message)} "
                + $"Nothing was deleted: a live agent's worktree is deleted with the agent, by {Orchestration.OrchestrationReports.DeleteAgentLine(orchestrator, agent, string.Empty)}; "
                + "put its record right, or pass --force to delete the worktree anyway.");
        }

        return record is { State: Orchestration.AgentStates.Live } && record.WorktreePath(layout) is { } at && PathsEqual(at, path)
            ? Refused(
                $"Worktree '{address.Name}' is the worktree of agent '{agent}' of orchestrator '{orchestrator}', which is live, and is deleted with the agent: "
                + $"{Orchestration.OrchestrationReports.DeleteAgentLine(orchestrator, agent, string.Empty)} says what deleting it keeps and removes, and with --apply "
                + "deletes it, its evidence and transcripts kept. Nothing was deleted; --force deletes the worktree anyway, leaving the agent's record naming a "
                + "worktree that is gone.")
            : null;
    }

    /// <summary>
    /// The refusal for a directory under the root that is not a worktree git can find, which names the way back only
    /// where there is one: <c>git worktree repair</c> rebuilds a lost .git file or a moved worktree from git's record,
    /// and has nothing to rebuild from once the record is gone too - which is what a removal that stopped part way
    /// leaves, git having deleted both first.
    /// </summary>
    private async Task<WorktreeOutcome> RefuseNotAWorktreeAsync(
        HarnessLayout layout,
        string name,
        string path,
        WorktreeInspector inspector,
        CancellationToken cancellationToken)
    {
        string? record;

        try
        {
            record = await inspector.RecordDirectoryAsync(layout.MainCheckoutRoot, path, cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException ex) when (HarnessExit.Failed(ex.ExitCode))
        {
            return Unchecked(name, ex.ExitCode, ex.Message);
        }

        if (record is not null)
        {
            return Refused(
                $"'{ReportText.Printable(path)}' is not a worktree git can find, so what it holds cannot be checked, though git still records a worktree there. "
                + $"Run 'git -C {ReportText.Printable(layout.MainCheckoutRoot)} worktree repair', which rebuilds its .git file from that record, as after it was moved or its .git file was lost; "
                + "or pass --force to delete it anyway.");
        }

        string? moved;

        try
        {
            moved = await inspector.MovedFromAsync(layout.MainCheckoutRoot, path, cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException ex) when (HarnessExit.Failed(ex.ExitCode))
        {
            return Unchecked(name, ex.ExitCode, ex.Message);
        }

        if (moved is not null)
        {
            return Refused(
                $"{WorktreeInspector.SaidMoved(layout.MainCheckoutRoot, path, moved)}, after which its work is checked as any worktree's is; "
                + "or pass --force to delete it anyway.");
        }

        var what = WorktreeInspector.HoldsOwnGit(_fileSystem, path)
            ? "its .git names no worktree git records"
            : "it holds no .git of its own, and git records no worktree there";

        return Refused(
            $"'{ReportText.Printable(path)}' is not a worktree, so what it holds cannot be checked: {what}. That is what a removal that stopped part way leaves, "
            + "and what a directory made there by hand looks like, and git worktree repair has no record to rebuild it from. "
            + $"Look at what it holds, and once nothing in it is needed, run '{ToolPackage.Command} {DeleteCommand} {name} --force' to delete it.");
    }

    private static WorktreeOutcome Usage(string message)
        => WorktreeOutcome.Failed(CommandOutcome.Usage(message));

    private static WorktreeOutcome Refused(string message)
        => WorktreeOutcome.Failed(CommandOutcome.Refused(message));

    private static WorktreeOutcome Failed(string message)
        => Failed(GitFailure.Exit, message);

    /// <summary>A deletion failed in <paramref name="exitCode"/>: the code of what failed - git's failing, or a file's (<see cref="HarnessExit.Failed"/>).</summary>
    private static WorktreeOutcome Failed(int exitCode, string message)
        => WorktreeOutcome.Failed(CommandOutcome.Failed(exitCode, message));

    /// <summary>What <paramref name="ended"/> ended, in its code and <paramref name="message"/>, with whether git did not answer it.</summary>
    private static WorktreeOutcome Failed(HarnessException ended, string message)
        => WorktreeOutcome.Failed(CommandOutcome.Failed(ended.ExitCode, message) with { GitFailed = ended is { GitFailed: true, GitNotAsked: false }, GitHeldBy = LaunchHold.Of(ended) });

    /// <summary>
    /// A removal <paramref name="stop"/> stopped part way, said by <paramref name="said"/> from why it stopped: a file
    /// failure fails it in its own code (<see cref="HarnessExit.FileFailed"/>), and a place the walk could not see past ends
    /// it refused, naming the place - either way with what is left and how to finish it said, through the one owner of a
    /// stop part way (<see cref="KnownCauses.PartWay(Exception)"/>).
    /// The place is carried on the outcome (<see cref="CommandOutcome.Untold"/>) by the one maker of such an outcome
    /// (<see cref="KnownCauses.PartWayOf.Outcome"/>), for every caller that composes the removal into work of its own to hand
    /// to its owner.
    /// </summary>
    private static WorktreeOutcome StoppedPartWay(Exception stop, Func<string, string> said)
    {
        var partWay = KnownCauses.PartWay(stop);

        return WorktreeOutcome.Failed(partWay.Outcome(said(partWay.Why)));
    }

    /// <summary>
    /// The failure of a removal that left <paramref name="directory"/>, gone once it is whole: said by
    /// <paramref name="there"/> where one is still there, and by <paramref name="untold"/>, given why, where it could not be
    /// looked at - in that failure's own code, never said to be there nor taken for gone; null where none is. The one answer
    /// of every removal to whether what it removed is gone.
    /// </summary>
    private WorktreeOutcome? Left(string directory, Func<WorktreeOutcome> there, Func<string, string> untold)
    {
        try
        {
            // What stands at the name, as the removal itself asks it: a link left there, wherever it leads, is not gone.
            return WorktreeInspector.StandsAt(_fileSystem, directory) ? there() : null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return Failed(KnownCauses.UnplacedCode(ex), untold(ReportText.Sentence(ex.Message)));
        }
    }

    private static WorktreeOutcome Removed(string name, string path)
        => new(CommandOutcome.Ok($"removed worktree '{name}'", [path]), name, path);

    /// <summary>
    /// The failure for a worktree that could not be checked, without --force. Nothing was deleted,
    /// and --force is not offered as the way forward, because it would destroy exactly what could
    /// not be seen.
    /// </summary>
    /// <summary>A deletion that could not check what worktree <paramref name="name"/> holds, in the code of what stopped the check (<paramref name="exitCode"/>).</summary>
    private static WorktreeOutcome Unchecked(string name, int exitCode, string reason)
        => Failed(
            exitCode,
            $"{reason} Nothing was deleted: what worktree '{name}' holds could not be checked. "
            + "Fix the cause and try again; --force would delete it unchecked.");

    /// <summary>
    /// Once past the point of no return, says the moment an interruption arrives that the deletion goes on to its end,
    /// and what a second interruption, which ends it at once, would leave to finish.
    /// </summary>
    private CancellationTokenRegistration WarnIfInterrupted(string name, CancellationToken cancellationToken)
        => cancellationToken.Register(() => _output.Warn(
            DeleteCommand,
            $"Deleting worktree '{name}' is past its point of no return and goes on to its end; a second interruption ends it "
            + $"at once and may leave it half done - if it does, run '{ToolPackage.Command} {DeleteCommand} {name} --force' to finish it."));

    /// <summary>
    /// The deletion of worktree <paramref name="name"/> past its point of no return, run to its end whatever interrupts the
    /// command - the work is given no token that an interruption cancels - and told every <see cref="Waits.SaidEvery"/>
    /// while it lasts, so a removal of a large tree is seen going on rather than hung.
    /// </summary>
    /// <param name="name">The worktree's address.</param>
    /// <param name="removal">The removal.</param>
    private async Task<WorktreeOutcome> FinishedAsync(string name, Func<Task<WorktreeOutcome>> removal)
    {
        var ended = await Waits.ForAsync(
                _ => removal(),
                new WaitWatch($"deleting worktree '{name}' to end", told => _output.Info(DeleteCommand, told.Line()), Bound: null, Clock),
                CancellationToken.None)
            .ConfigureAwait(false);

        // Neither the user's bound nor a token can end it, so it ends with the removal's own answer.
        return ended.Value!;
    }

    /// <summary>
    /// What is said, after what a removal that failed or was stopped left, of the directory junctions it had removed from
    /// the worktree first: each went as a link, and neither a checkout nor anything else of git's puts one back. Nothing
    /// where none was removed.
    /// </summary>
    /// <param name="unlinked">The junctions removed, in the order they were.</param>
    private static string Unlinked(IReadOnlyList<string> unlinked)
        => unlinked.Count == 0
            ? string.Empty
            : $" Its {ReportText.Counted(unlinked.Count, "directory junction")} had been removed first, as links: {Names.All(unlinked)}.";

    /// <summary>What a removal works from once its checks have passed, or once --force skipped them.</summary>
    /// <param name="Layout">The repository.</param>
    /// <param name="Name">The worktree's address.</param>
    /// <param name="Path">Its directory.</param>
    /// <param name="Identity">What git made of it: one of its linked worktrees, with the git directory that holds its record, or an agent's repository.</param>
    /// <param name="Discarded">The uncommitted changes being discarded, which the second look lets through by their paths.</param>
    /// <param name="HoldsSubmodules">Whether git counts it as holding submodules, whose files a checkout of its index never puts back.</param>
    /// <param name="Inspector">Asks git.</param>
    private sealed record TreeRemoval(
        HarnessLayout Layout,
        string Name,
        string Path,
        WorktreeIdentity Identity,
        IReadOnlyList<WorktreeChange> Discarded,
        bool HoldsSubmodules,
        WorktreeInspector Inspector)
    {
        /// <summary>
        /// The copies hosts keep in it that the removal of them found (<see cref="WorkersGone.HostCopies"/>) - one it took over
        /// among them, which goes with the worktree - left out of the second look as its checks left them out: no work of its.
        /// </summary>
        public IReadOnlyList<string> HostCopies { get; init; } = [];
    }

    /// <summary>
    /// The look a checked removal takes just before any file of the worktree goes (<see cref="WorktreeInspector.LookAgainAsync"/>):
    /// what came since the checks that would be lost - a change, beyond those being discarded, told by its path as git's
    /// status gives it, never by how a line names it; a lock, for one of git's linked worktrees; a commit made in it, for an
    /// agent's repository of its own - refuses the removal with nothing of the worktree removed, as does a git that cannot
    /// answer. Null where nothing came since.
    /// </summary>
    /// <param name="removal">The worktree, and what its checks let through.</param>
    private async Task<WorktreeOutcome?> RefusedSinceTheChecksAsync(TreeRemoval removal)
    {
        WorktreeFindings late;

        try
        {
            late = await removal.Inspector.LookAgainAsync(removal.Layout.MainCheckoutRoot, removal.Path, removal.Identity, removal.HostCopies, CancellationToken.None).ConfigureAwait(false);
        }
        catch (HarnessException ex) when (HarnessExit.Failed(ex.ExitCode))
        {
            return Failed(
                ex.ExitCode,
                $"{ex.Message} Nothing of worktree '{removal.Name}' was removed: whether anything changed in it since it was checked could not be told. "
                + "Fix the cause and try again; --force would delete it unchecked.");
        }

        // What was being discarded was weighed and counted already: only what came since stops it.
        late = late with
        {
            Changes = [.. late.Changes.Where(change => !removal.Discarded.Any(discarded => string.Equals(discarded.Path, change.Path, StringComparison.Ordinal)))],
        };

        return late.StopsDeletion
            ? Refused($"{Describe(removal.Name, removal.Path, removal.Layout, late)} It changed since it was checked, and nothing of it was removed.")
            : null;
    }

    /// <summary>
    /// Removes an agent's repository: its directory and everything in it, its own git directory and the objects only it
    /// holds among them, which no record of git's in the main checkout names. Where its checks ran, git is asked once more
    /// what changed in it and what was committed in it since (<see cref="RefusedSinceTheChecksAsync"/>) - a file an agent
    /// still running wrote meanwhile refuses it, nothing removed - as a linked worktree's removal asks. git has no removal
    /// of its own for one, so the directory is deleted - everything in it but its own git directory first, then the rest,
    /// so its commits go last; its read-only object files with
    /// it, a link or junction in it as the link it is, never what it leads to, however far past 260 characters a path in it
    /// runs - and then looked for. No interruption stops it part way: it is past its point of no return. Its mirror is held alone first, once every git of the tool's has let go of it: one that wrote the tree since that
    /// last look - a commit it was waited for to make - has it looked at once more. Held, and before anything goes, that it began is noted where no work writes
    /// (<see cref="IGitClient.DeletionBegins"/>), so one cut off is finished by the next deletion, asking git nothing, and one that ends in the wait leaves the tree as it was, noted nowhere. A file another program
    /// holds is then waited for (<see cref="FileHolds.RemoveTreeAsync"/>).
    /// </summary>
    /// <param name="removal">The repository, and what its checks let through.</param>
    /// <param name="checksRan">Whether every check passed before it began, which makes finishing it with --force safe.</param>
    private async Task<WorktreeOutcome> RemoveRepositoryAsync(TreeRemoval removal, bool checksRan)
    {
        var (name, path) = (removal.Name, removal.Path);
        var begun = removal.Identity.Membership == WorktreeMembership.BeingDeleted;
        var noted = begun;
        var stop = FileHolds.StopOf(CancellationToken.None);
        IDisposable? held = null;

        try
        {
            bool written;

            do
            {
                long? writes = null;

                if (checksRan && !begun)
                {
                    writes = await _gitClient.MirrorWritesAsync(path, stop).ConfigureAwait(false);

                    if (await RefusedSinceTheChecksAsync(removal).ConfigureAwait(false) is { } refused)
                    {
                        return refused;
                    }
                }

                (written, held) = await _gitClient.HoldMirrorAsync(path, writes, stop).ConfigureAwait(false);
            }
            while (written);

            noted = begun || _gitClient.DeletionBegins(path, removal.Layout.MainCheckoutRoot, name);
        }
        catch (Exception ex) when (KnownCauses.Unplaced(ex))
        {
            held?.Dispose();

            return Failed(
                KnownCauses.UnplacedCode(ex),
                $"Worktree '{name}', an agent's repository, was not deleted: {ReportText.Sentence(ex.Message)} Nothing {(begun ? "more " : string.Empty)}of it was removed.");
        }

        using var alone = held;

        var finish = noted
            ? $"That its deletion began is noted, so run '{ToolPackage.Command} {DeleteCommand} {name}' again to finish it"
            : $"{(checksRan ? "Every check passed before removal began, so run" : "Run")} '{ToolPackage.Command} {DeleteCommand} {name} --force' to finish deleting it";
        var files = true;

        try
        {
            await FileHolds.RemoveTreeAsync(
                path,
                () =>
                {
                    _fileSystem.EmptyDirectory(path, [GitDirectoryName]);
                    files = false;
                    _fileSystem.DeleteDirectory(path);
                },
                Waits.Told,
                Clock,
                CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
        {
            return StoppedPartWay(ex, why =>
                $"Worktree '{name}', an agent's repository, was not deleted whole: {ReportText.Sentence(why)} "
                + (files && removal.Identity.Membership == WorktreeMembership.AgentRepository
                    ? "Some of its files may already be gone, and its own git directory, every commit made in it with it, is still there. "
                    : "Its files are gone, and part of its own git directory may be. ")
                + $"Close whatever holds its files open, then {char.ToLowerInvariant(finish[0])}{finish[1..]}.");
        }

        return Left(
                path,
                () => Failed($"Worktree '{name}', an agent's repository, was deleted, but '{ReportText.Printable(path)}' still exists. {finish}."),
                why => $"Worktree '{name}', an agent's repository, was deleted, but whether '{ReportText.Printable(path)}' still exists could not be told: {why} {finish}.")
            ?? Removed(name, path);
    }

    /// <summary>
    /// Removes a worktree whose checks passed, every step reversible until its files are gone. git's own removal deletes
    /// the worktree's .git file and git's record of it as soon as anything, and then stops at the first file it cannot
    /// delete - one another program holds, or, on Windows, one past 260 characters - leaving a directory no check can run
    /// on again. So the removal is the harness's, in this order: the look git's removal took before it deleted anything,
    /// taken again here (<see cref="RefusedSinceTheChecksAsync"/>) - a file changed or added since the checks, beyond the
    /// changes being discarded, or a lock - refuses with nothing of the worktree removed; each directory junction goes as
    /// the link it is; then everything in it but its .git file, through the file system's own deletion, which reaches any
    /// path, however long; and only then is git asked to remove the worktree, with its record the one thing left for it to
    /// clear, forced once, since the files it would weigh are gone - a lock still stops it. Failing anywhere before git
    /// clears the record, it is still a worktree git knows, its .git file and record there, and what is said of it says
    /// so, the junctions that went before naming among it. No interruption stops it part way: it is past its point of no
    /// return.
    /// </summary>
    /// <param name="removal">The worktree, one of git's linked worktrees, and what its checks let through.</param>
    private async Task<WorktreeOutcome> RemoveCheckedAsync(TreeRemoval removal)
    {
        var (layout, name, path) = (removal.Layout, removal.Name, removal.Path);
        var administrativeDirectory = removal.Identity.AdministrativeDirectory!;

        // Nothing puts a junction back, so each failure after they went names them.
        IReadOnlyList<string> unlinked = [];

        return await RemoveAsync().ConfigureAwait(false);

        async Task<WorktreeOutcome> RemoveAsync()
        {
            if (await RefusedSinceTheChecksAsync(removal).ConfigureAwait(false) is { } refused)
            {
                return refused;
            }

            // Each junction goes first, as the link it is, never what it leads to: one that cannot be removed, or a volume
            // mounted in the worktree, stops the deletion here, before any file of it has gone. Not interrupted part way:
            // the links go together.
            try
            {
                unlinked = _fileSystem.RemoveJunctions(path);
            }
            catch (JunctionRemovalException ex)
            {
                var before = ex.Removed.Count == 0
                    ? "Nothing of it was removed"
                    : $"Only the {ReportText.Counted(ex.Removed.Count, "junction")} before it were removed, as links, and what each led to is untouched: {Names.All(ex.Removed)}";

                // A junction the system would not remove, or a volume mounted there that is never unmounted here: a file
                // failure the harness met, in its own code - as the walk's own stop at a mount on Linux and macOS is.
                var what = ex.IsMount ? "mounted volume" : "junction";

                return Failed(
                    KnownCauses.UnplacedCode(ex),
                    $"Worktree '{name}' was not deleted: {(ex.IsMount ? "the directory" : "its directory junction")} {ReportText.Sentence(ex.Message)} {before}; git was not run. "
                    + $"Deal with that {what}, then run '{ToolPackage.Command} {DeleteCommand} {name}' again.");
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return Failed(
                    KnownCauses.UnplacedCode(ex),
                    $"Worktree '{name}' was not deleted: '{ReportText.Printable(path)}' could not be looked through for its directory junctions, "
                    + $"which go first, as links: {ReportText.Sentence(ex.Message)} Nothing of it was removed; git was not run.");
            }

            try
            {
                _fileSystem.EmptyDirectory(path, [GitDirectoryName], CancellationToken.None);
            }
            catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
            {
                return StoppedPartWay(ex, why =>
                    $"Worktree '{name}' was not deleted whole: {why.TrimEnd('.')}; git was not run. "
                    + DescribeWhatRemains(name, path, administrativeDirectory, checksRan: true, filesBegun: true, removal.HoldsSubmodules)
                    + Unlinked(unlinked));
            }

            // Its files are gone; git is left its record to clear, and the .git file naming it, which goes with the directory.
            var gitRemoval = await _gitClient
                .RunAsync(layout.MainCheckoutRoot, GitsRemoval(path, "--force"), cancellationToken: CancellationToken.None)
                .ConfigureAwait(false);

            if (!gitRemoval.Succeeded)
            {
                return Failed(
                    $"git could not remove worktree '{name}': {gitRemoval.FailureSentence} "
                    + DescribeWhatRemains(name, path, administrativeDirectory, checksRan: true, filesBegun: true, removal.HoldsSubmodules)
                    + Unlinked(unlinked));
            }

            if (Left(
                path,
                () => Failed(
                    $"git reported worktree '{name}' removed, but '{path}' still exists. "
                    + DescribeWhatRemains(name, path, administrativeDirectory, checksRan: true, filesBegun: true, removal.HoldsSubmodules)
                    + Unlinked(unlinked)),
                why => $"git reported worktree '{name}' removed, but whether '{path}' still exists could not be told: {why} "
                    + $"{FinishingWith(name, checksRan: true)}{Unlinked(unlinked)}") is { } left)
            {
                return left;
            }

            var verified = Verified(name, path, administrativeDirectory, gitFailure: null);

            return unlinked.Count == 0 || !verified.Succeeded
                ? verified
                : verified with
                {
                    Outcome = verified.Outcome with
                    {
                        Details = [.. verified.Outcome.Details ?? [], $"removed {ReportText.Counted(unlinked.Count, "directory junction")} first, as links, never what they lead to: {Names.All(unlinked)}"],
                    },
                };
        }
    }

    /// <summary>
    /// What a removal that failed, or was stopped, left behind, and how to finish - as it is found, never as it was meant
    /// to go. Where the harness began deleting the worktree's files itself (<paramref name="filesBegun"/>), its .git file
    /// and git's record of it were left for last, and while both are there it is still a worktree: one whose files are
    /// gone, or may be, is said with the checkout that puts back what its index holds - and, where it holds submodules,
    /// whose directories and .git files a checkout never makes again, the submodule update that does - beside the --force
    /// that finishes it. Where git deleted it (a forced removal), git deletes the .git file and the record even when it
    /// fails on a file under it, and can delete files before failing at all, so a removal once started is never reported
    /// as having deleted nothing. Finishing with --force is only called safe where the checks ran, since a forced removal
    /// never made any. Where its directory, its record or its .git could not be looked at, that is said with why, and none of
    /// them is said to be there or gone.
    /// </summary>
    /// <param name="name">The worktree's address.</param>
    /// <param name="path">Its directory.</param>
    /// <param name="administrativeDirectory">Its record's directory, where git named one.</param>
    /// <param name="checksRan">Whether every check passed before removal began.</param>
    /// <param name="filesBegun">Whether the harness had begun deleting its files, before git was asked to clear its record.</param>
    /// <param name="holdsSubmodules">Whether git counts it as holding submodules.</param>
    private string DescribeWhatRemains(string name, string path, string? administrativeDirectory, bool checksRan, bool filesBegun, bool holdsSubmodules = false)
    {
        var (finish, safe) = (Finish(name), Safe(checksRan));
        var directory = _fileSystem.IsDirectory(path, out var unlooked);

        if (LookedFiles.MayBeThere(unlooked))
        {
            return Untold(path, unlooked);
        }

        var record = administrativeDirectory is not null && _fileSystem.IsDirectory(administrativeDirectory, out unlooked);

        if (LookedFiles.MayBeThere(unlooked))
        {
            return Untold(administrativeDirectory!, unlooked);
        }

        Exception? gitUnlooked = null;
        var gitFile = directory && WorktreeInspector.HoldsOwnGit(_fileSystem, path, out gitUnlooked);

        if (gitUnlooked is not null)
        {
            return Untold(Path.Combine(path, GitDirectoryName), gitUnlooked);
        }

        var gone = new List<string>();

        if (!directory)
        {
            gone.Add("its directory");
        }
        else
        {
            if (filesBegun && HoldsNothingBut(path, GitDirectoryName))
            {
                gone.Add("its files");
            }

            if (!gitFile)
            {
                gone.Add("its .git file");
            }
        }

        if (administrativeDirectory is not null && !record)
        {
            gone.Add("git's record of it");
        }

        // The .git file and the record both there: still a worktree, whose files git can put back - those its index holds by a
        // checkout, and its submodules' by their update, since a checkout never makes a submodule's directory or .git again.
        var stillAWorktree = filesBegun && gitFile && record
            ? $", and its .git file and git's record of it are still there, so it is still a worktree: 'git -C {ReportText.Printable(path)} checkout -- .' "
                + "puts back the files its index holds"
                + (holdsSubmodules ? $", and 'git -C {ReportText.Printable(path)} submodule update --init --recursive' those of its submodules" : string.Empty)
            : string.Empty;

        if (gone.Count > 0)
        {
            var listed = ReportText.Listed(gone, "and");

            return $"It stopped part way: {listed} {(gone is ["its files"] || gone.Count > 1 ? "are" : "is")} already gone{stillAWorktree}. {FinishingWith(name, checksRan)}";
        }

        if (stillAWorktree.Length > 0)
        {
            return $"Some of its files may already be gone{stillAWorktree}. Close whatever holds its files open; {char.ToLowerInvariant(safe[0])}{safe[1..]} {finish} "
                + "to finish deleting it.";
        }

        // Stopped before any file of it went, as the last look was asked: what the deletion removed is its copies alone.
        if (checksRan && !filesBegun && directory && gitFile && (administrativeDirectory is null || record))
        {
            return $"No file of it was removed: run '{ToolPackage.Command} {DeleteCommand} {name}' again to delete it.";
        }

        var remaining = administrativeDirectory is null
            ? "Its directory and its .git file are"
            : "Its directory, its .git file and git's record of it are";

        return $"{remaining} still there, but git may already have deleted some files, which would now stop a checked delete as changes. "
            + $"Close whatever holds its files open, look at what is left with 'git -C {ReportText.Printable(path)} status', then run {finish} to finish deleting it.";

        string Untold(string place, Exception why)
            => $"What is left of it could not be told: '{ReportText.Printable(place)}' could not be looked at: {ReportText.Sentence(why.Message)} {FinishingWith(name, checksRan)}";
    }

    /// <summary>What finishes the deletion of worktree <paramref name="name"/>, said to be safe only where its checks ran.</summary>
    private static string FinishingWith(string name, bool checksRan) => $"{Safe(checksRan)} {Finish(name)} to finish deleting it.";

    /// <summary>The forced deletion that finishes one of worktree <paramref name="name"/>, as a sentence quotes it.</summary>
    private static string Finish(string name) => $"'{ToolPackage.Command} {DeleteCommand} {name} --force'";

    /// <summary>What a sentence that names the forced deletion begins with: that it is safe, only where the checks ran.</summary>
    private static string Safe(bool checksRan) => checksRan ? "Every check passed before removal began, so run" : "Run";

    /// <summary>
    /// Whether <paramref name="directory"/> holds no entry but the one named <paramref name="kept"/>; false where it holds
    /// another, or cannot be looked in - what cannot be seen is never said to be gone.
    /// </summary>
    private bool HoldsNothingBut(string directory, string kept)
    {
        try
        {
            return _fileSystem.EnumerateDirectories(directory).Concat(_fileSystem.EnumerateFiles(directory, recursive: false))
                .All(entry => string.Equals(Path.GetFileName(Path.TrimEndingDirectorySeparator(entry)), kept, StringComparison.Ordinal));
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return false;
        }
    }

    /// <summary>
    /// Removes a worktree without checking it: its directory, and git's record of it, even when it
    /// is locked, its .git file is gone, or it belongs to another repository.
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout, whose worktree it is.</param>
    /// <param name="name">What the worktree is called where its removal is said.</param>
    /// <param name="path">Its directory.</param>
    /// <param name="administrativeDirectory">Its record's directory, where git or its records named one; null where git's records are to be asked after.</param>
    /// <param name="inspector">Asks git's records for its record.</param>
    /// <param name="finish">What finishes a removal that could not delete its directory, said after closing what holds it.</param>
    private async Task<WorktreeOutcome> RemoveForcedAsync(
        string mainCheckoutRoot,
        string name,
        string path,
        string? administrativeDirectory,
        WorktreeInspector inspector,
        string finish)
    {
        // Asked right before git is: it deletes the worktree a link leads to, never the link.
        if (UnlinkedAt(path, finish) is { } kept)
        {
            return kept;
        }

        // Forced twice, git removes a locked worktree as well.
        var removal = await _gitClient
            .RunAsync(mainCheckoutRoot, GitsRemoval(path, "--force", "--force"), cancellationToken: CancellationToken.None)
            .ConfigureAwait(false);

        // git leaves the directory when it cannot treat it as a worktree at all, and can report
        // success while leaving part of it behind, so what remains is deleted here: nothing where nothing is left.
        try
        {
            _fileSystem.DeleteDirectory(path);
        }
        catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
        {
            return StoppedPartWay(ex, why =>
                $"Could not finish deleting '{path}'; part of it may already be gone: {ReportText.Sentence(why)} "
                + $"Close whatever is using it, then {finish}.");
        }

        if (Left(
            path,
            () => Failed(removal.Succeeded
                ? $"'{path}' still exists after it was deleted."
                : $"'{path}' still exists after removal: {removal.FailureSentence}"),
            why => $"Whether '{path}' still exists after it was deleted could not be told: {why} Once it can be looked at, {finish}.") is { } left)
        {
            return left;
        }

        string? clearingFailure = null;

        if (!removal.Succeeded)
        {
            // With the directory gone, git clears the record it could not remove before, locked
            // or not. Its answer is not taken on trust: the record is looked for below.
            var clearing = await _gitClient
                .RunAsync(mainCheckoutRoot, GitsRemoval(path, "--force", "--force"), cancellationToken: CancellationToken.None)
                .ConfigureAwait(false);

            clearingFailure = clearing.Succeeded ? null : clearing.FailureMessage;
        }

        return administrativeDirectory is null
            ? await VerifiedByRecordsAsync(mainCheckoutRoot, name, path, clearingFailure, inspector).ConfigureAwait(false)
            : Verified(name, path, administrativeDirectory, clearingFailure);
    }

    public Task<WorktreeOutcome> CreateCopyAsync(string mainCheckoutRoot, string path, string commit, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mainCheckoutRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(commit);

        return ForgettingAsync(path, () => MakeCopyAsync(mainCheckoutRoot, path, commit, cancellationToken));
    }

    /// <summary>Makes the copy <see cref="CreateCopyAsync"/> is asked for.</summary>
    private async Task<WorktreeOutcome> MakeCopyAsync(string mainCheckoutRoot, string path, string commit, CancellationToken cancellationToken)
    {
        if (StoppedByALinkAbove(mainCheckoutRoot, path, $"The copy of commit {ReportText.Commit(commit)} at '{ReportText.Printable(path)}' was not made") is { } refused)
        {
            return refused;
        }

        // What an earlier attempt left there is taken away first: a repository is made where nothing is.
        if (_fileSystem.StandsAtNameOrUnlooked(path))
        {
            var left = await RemoveCopyAsync(mainCheckoutRoot, path).ConfigureAwait(false);

            // One an earlier version made whose directory is gone and whose record git would not clear, as in a main checkout whose git directory the
            // work wrote, stands in nothing's way: the run's deletion clears it.
            if (!left.Succeeded && _fileSystem.StandsAtNameOrUnlooked(path))
            {
                // A place the walk could not see past that stopped the taking away part way ends the making refused,
                // naming it, through the one owner of a stop part way, and goes on with the answer for its caller.
                var stopped = KnownCauses.PartWay(left.Outcome, KnownCauses.CodeOfWhatStopped(left.Outcome));

                return WorktreeOutcome.Failed(stopped.Outcome(
                    $"The copy of commit {ReportText.Commit(commit)} at '{ReportText.Printable(path)}' was not made: the copy an earlier attempt left there "
                    + $"could not be taken away: {ReportText.Sentence(left.Outcome.Message)} Nothing was made."));
            }
        }

        AgentRepositoryMade made;

        try
        {
            // A commit the repository does not hold is what was asked for, and the same however often it is asked: refused.
            if (await _gitClient.ResolveCommitAsync(mainCheckoutRoot, commit, cancellationToken).ConfigureAwait(false) is not { } whole)
            {
                return Refused($"'{ReportText.Printable(commit)}' names no commit of the repository, so no copy of it was made at '{ReportText.Printable(path)}'.");
            }

            if (await UnfollowedAsync(mainCheckoutRoot, path, whole, cancellationToken).ConfigureAwait(false) is { } unfollowed)
            {
                return Refused($"The copy of commit {ReportText.Commit(commit)} at '{ReportText.Printable(path)}' was not made: {unfollowed}");
            }

            made = await new AgentRepositories(_gitClient, _fileSystem).MakeAsync(mainCheckoutRoot, CopyAddress(mainCheckoutRoot, path), path, cancellationToken, commit: whole).ConfigureAwait(false);
        }
        catch (HarnessException ex) when (HarnessExit.Failed(ex.ExitCode))
        {
            return Failed(ex, $"The copy of commit {ReportText.Commit(commit)} at '{ReportText.Printable(path)}' was not made: {ReportText.Sentence(ex.Message)}");
        }

        // A stop that cut the making is the caller's, once what was made is taken back.
        cancellationToken.ThrowIfCancellationRequested();

        return made.Failure is { } failure
            ? WorktreeOutcome.Failed(failure)
            : new WorktreeOutcome(CommandOutcome.Ok($"made a copy of commit {ReportText.Commit(commit)}", [path]), Path.GetFileName(Path.TrimEndingDirectorySeparator(path)), path) { BaseCommit = made.BaseCommit };
    }

    /// <summary>Why git could not follow what the copy at <paramref name="path"/> would borrow at <paramref name="commit"/> (<see cref="WorktreeRoom.TooLongForGit"/>); null where it can, and on every system but Windows, where nothing is listed for it.</summary>
    private async Task<string?> UnfollowedAsync(string mainCheckoutRoot, string path, string commit, CancellationToken cancellationToken)
        => _platform.Current != PlatformId.Windows
            ? null
            : WorktreeRoom.TooLongForGit(
                _platform.PlatformKey,
                mainCheckoutRoot,
                [path],
                (await WorktreeRoom.ForFilesAsync(_gitClient, _fileSystem, mainCheckoutRoot, commit, cancellationToken).ConfigureAwait(false)).Submodule);

    /// <summary>The address of the copy at <paramref name="path"/> (<see cref="WorktreeAddress.OfCopy"/>).</summary>
    private WorktreeAddress CopyAddress(string mainCheckoutRoot, string path)
        => WorktreeAddress.OfCopy(new HarnessLayout(mainCheckoutRoot, mainCheckoutRoot).OrchestratorsDirectory, path, _platform.PathComparison);

    public Task<WorktreeOutcome> MoveCopyAsync(string mainCheckoutRoot, string path, string commit, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mainCheckoutRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(commit);

        return ForgettingAsync(path, () => MovedCopyAsync(mainCheckoutRoot, path, commit, cancellationToken));
    }

    /// <summary>Moves the copy <see cref="MoveCopyAsync"/> is asked to move.</summary>
    private async Task<WorktreeOutcome> MovedCopyAsync(string mainCheckoutRoot, string path, string commit, CancellationToken cancellationToken)
    {
        // git would check the commit out over the work of whatever tree a link leads to.
        if (StoppedByALinkAbove(mainCheckoutRoot, path, $"The copy at '{ReportText.Printable(path)}' was not moved to commit {ReportText.Commit(commit)}") is { } refused)
        {
            return refused;
        }

        if (WorktreeInspector.IsLinkAt(_fileSystem, path))
        {
            return Failed($"git was not asked to move the copy at '{ReportText.Printable(path)}' to commit {ReportText.Commit(commit)}: a link stands there, and nothing it leads to is the copy's.");
        }

        // The commit it goes to is kept alive first, as its making keeps the one it is made at: the copy borrows it, and holds no
        // ref the main checkout's gc reads.
        var address = CopyAddress(mainCheckoutRoot, path);

        if (await _gitClient.ResolveCommitAsync(mainCheckoutRoot, commit, cancellationToken).ConfigureAwait(false) is not { } whole)
        {
            return Refused($"'{ReportText.Printable(commit)}' names no commit of the repository, so the copy at '{ReportText.Printable(path)}' was not moved to it.");
        }

        commit = whole;

        if (await UnfollowedAsync(mainCheckoutRoot, path, commit, cancellationToken).ConfigureAwait(false) is { } unfollowed)
        {
            return Refused($"The copy at '{ReportText.Printable(path)}' was not moved to commit {ReportText.Commit(commit)}: {unfollowed}");
        }

        var kept = await WorktreeKeepalive.ReadBaseAsync(_gitClient, mainCheckoutRoot, address.Name, cancellationToken).ConfigureAwait(false);

        if (kept != commit
            && await WorktreeKeepalive.WriteBaseAsync(_gitClient, mainCheckoutRoot, address.Name, commit, cancellationToken).ConfigureAwait(false) is { } unkept)
        {
            return Failed($"The copy at '{ReportText.Printable(path)}' was not moved to commit {ReportText.Commit(commit)}, which could not be kept alive in the main checkout as '{WorktreeKeepalive.BaseRef(address.Name)}': {ReportText.Sentence(unkept)}");
        }

        // Its submodules move with it, as an agent's tree's do; what a build left in one stays, as in the copy.
        var modules = new AgentSubmodules(_gitClient, _fileSystem);
        var head = await _gitClient.ResolveCommitAsync(path, "HEAD", cancellationToken).ConfigureAwait(false);
        var stands = head == commit && kept == commit;

        // Where its files come from: the commit its HEAD names, but one made in the copy, which goes with its objects, is as the one the tool last brought it to.
        var from = (head is null || head == kept || await _gitClient.ResolveCommitAsync(mainCheckoutRoot, head, cancellationToken).ConfigureAwait(false) is not null ? head : kept) ?? commit;
        var listed = await modules.TakeOutAsync(mainCheckoutRoot, path, from, commit, cancellationToken).ConfigureAwait(false);

        // What ran in it may have left a tag, a branch or a setting, which would make a test of the next view answer otherwise than in a new tree.
        try
        {
            await modules.PutBackAsync(path, listed, cancellationToken).ConfigureAwait(false);

            if (await new AgentRepositories(_gitClient, _fileSystem).PutBackAsync(mainCheckoutRoot, address, path, commit, cancellationToken).ConfigureAwait(false) is { } unlaid)
            {
                return Failed($"The copy at '{ReportText.Printable(path)}' was not moved to commit {ReportText.Commit(commit)}: {unlaid.TrimEnd('.')}.");
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
        {
            return StoppedPartWay(ex, why => $"The git directory of the copy at '{ReportText.Printable(path)}' could not be put back: {ReportText.Sentence(why)}");
        }

        SessionTrees.Forget(path);

        // Its index is made anew of what its files hold. One that stands at the commit already then has its HEAD alone written, so no file its caller is to put back, or to leave, is.
        var moved = await _gitClient.RunAsync(path, AgentRepositories.IndexOf(from), cancellationToken: cancellationToken).ConfigureAwait(false);

        if (moved.Succeeded)
        {
            moved = await _gitClient.RunAsync(path, stands ? ["update-ref", "--no-deref", "HEAD", commit] : ["checkout", "--detach", "--force", commit], cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        if (moved.Succeeded && await modules.PlaceMovedAsync(address.Name, mainCheckoutRoot, path, commit, listed, discards: false, cancellationToken, copy: true).ConfigureAwait(false) is { Failure: { } unplaced })
        {
            return WorktreeOutcome.Failed(GitFailure.Answer($"The copy at '{ReportText.Printable(path)}' was moved to commit {ReportText.Commit(commit)}, and {ReportText.Sentence(unplaced)}"));
        }

        return moved.Succeeded
            ? new WorktreeOutcome(CommandOutcome.Ok($"moved the copy to commit {ReportText.Commit(commit)}", [path]), Path.GetFileName(Path.TrimEndingDirectorySeparator(path)), path) { BaseCommit = commit }
            : Failed($"git could not move the copy at '{ReportText.Printable(path)}' to commit {ReportText.Commit(commit)}: {moved.FailureMessage.TrimEnd('.')}.");
    }

    public Task<WorktreeOutcome> RemoveCopyAsync(string mainCheckoutRoot, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mainCheckoutRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        // Never interrupted, as a worktree's forced removal is not: a copy taken away part way is one the next making meets.
        return ForgettingAsync(path, async () =>
        {
            if (StoppedByALinkAbove(mainCheckoutRoot, path, $"The copy at '{ReportText.Printable(path)}' was not taken away") is { } refused)
            {
                return refused;
            }

            // A copy an earlier version made is one of git's linked worktrees, told by its .git file.
            return _fileSystem.KindOf(Path.Combine(path, GitDirectoryName)) == PathKind.File && !WorktreeInspector.IsLinkAt(_fileSystem, path)
                ? await RemoveLinkedCopyAsync(mainCheckoutRoot, path).ConfigureAwait(false)
                : await RemoveOwnCopyAsync(mainCheckoutRoot, path).ConfigureAwait(false);
        });
    }

    /// <summary>Takes away a copy that is a repository of its own, or what is left of one: its directory, through no link, then what keeps its commit alive.</summary>
    private async Task<WorktreeOutcome> RemoveOwnCopyAsync(string mainCheckoutRoot, string path)
    {
        var finish = $"make the copy again, which takes it away first, or delete '{ReportText.Printable(path)}'";

        if (UnlinkedAt(path, finish) is { } kept)
        {
            return kept;
        }

        var repositories = new AgentRepositories(_gitClient, _fileSystem);
        var freed = new HeldFreed();

        try
        {
            // Nothing is noted of a copy: none is ever asked of git before it is taken away, so one cut off is taken away by the next as any is.
            await repositories.TreeGoneAsync(mainCheckoutRoot, address: null, path, begins: _ => { }, Clock, freed).ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
        {
            return StoppedPartWay(ex, why =>
                $"Could not finish deleting '{path}'; part of it may already be gone: {ReportText.Sentence(why)} "
                + $"Close whatever is using it, then {finish}.");
        }

        if (Left(
            path,
            () => Failed($"'{path}' still exists after it was deleted."),
            why => $"Whether '{path}' still exists after it was deleted could not be told: {why} Once it can be looked at, {finish}.") is { } left)
        {
            return left;
        }

        // The copy is gone: a ref that could not be removed keeps a commit from being pruned and stands in nothing's way.
        foreach (var (reference, why) in await WorktreeKeepalive.ForgetAsync(_gitClient, _fileSystem, mainCheckoutRoot, CopyAddress(mainCheckoutRoot, path).Name, CancellationToken.None).ConfigureAwait(false))
        {
            _output.Warn(DeleteCommand, $"the copy '{ReportText.Printable(path)}' is taken away, but {Unforgotten(reference, why)}");
        }

        return new WorktreeOutcome(CommandOutcome.Ok($"took away the copy '{ReportText.Printable(path)}'"), Path.GetFileName(Path.TrimEndingDirectorySeparator(path)), path) { FreedBytes = freed.Bytes };
    }

    /// <summary>What is said of a ref that kept a copy's commit alive and could not be removed.</summary>
    private static string Unforgotten(string reference, string why)
        => $"'{ReportText.Printable(reference)}', which kept its commit alive, could not be removed: {why.TrimEnd('.')}; remove it with 'git update-ref -d'";

    /// <summary>Takes away a copy an earlier version made, a linked worktree of git's: its directory and git's record of it, there or gone.</summary>
    private async Task<WorktreeOutcome> RemoveLinkedCopyAsync(string mainCheckoutRoot, string path)
    {
        var inspector = new WorktreeInspector(_gitClient, _fileSystem, _platform, _output);
        var finish = $"make the copy again, which takes it away first, or delete '{ReportText.Printable(path)}' and run 'git worktree prune'";

        // A link goes before git's record is looked for, which would be that of the worktree it leads to.
        return UnlinkedAt(path, finish) ?? await RemoveForcedAsync(
                mainCheckoutRoot,
                Path.GetFileName(Path.TrimEndingDirectorySeparator(path)),
                path,
                await CopyRecordAsync(inspector, mainCheckoutRoot, path).ConfigureAwait(false),
                inspector,
                finish)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// The directory git keeps its record of the copy at <paramref name="path"/> in, read from git's records before the copy
    /// is taken away (<see cref="WorktreeInspector.RecordDirectoryAsync"/>), so whether git cleared it is asked of that
    /// directory alone - a worktree git lists that no reader can tell never keeping a copy taken away from being said so;
    /// null where no record names the copy, or whether one does could not be told, and the records are asked again after.
    /// </summary>
    private static async Task<string?> CopyRecordAsync(WorktreeInspector inspector, string mainCheckoutRoot, string path)
    {
        try
        {
            return await inspector.RecordDirectoryAsync(mainCheckoutRoot, path, CancellationToken.None).ConfigureAwait(false);
        }
        catch (HarnessException ex) when (HarnessExit.Failed(ex.ExitCode))
        {
            return null;
        }
    }

    public Task<GitWorktree?> FindCopyAsync(string mainCheckoutRoot, string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mainCheckoutRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        return StoppedByALinkAbove(mainCheckoutRoot, path, string.Empty) is not null || WorktreeInspector.IsLinkAt(_fileSystem, path) ? Task.FromResult<GitWorktree?>(null)
            : _fileSystem.KindOf(Path.Combine(path, GitDirectoryName)) switch
            {
                PathKind.Directory => new AgentRepositories(_gitClient, _fileSystem).CopyAtAsync(mainCheckoutRoot, CopyAddress(mainCheckoutRoot, path), path, cancellationToken),
                PathKind.File => new WorktreeInspector(_gitClient, _fileSystem, _platform, _output).ListedAsync(mainCheckoutRoot, path, cancellationToken),
                _ => Task.FromResult<GitWorktree?>(null),
            };
    }

    /// <summary>Where a copy git records that no reader can tell sits against a directory, weighed under every reading of it.</summary>
    private enum UnplacedCopy
    {
        /// <summary>Outside it under every reading: no copy there.</summary>
        Outside,

        /// <summary>Inside it under every reading.</summary>
        Inside,

        /// <summary>Its readings part, or none can be told.</summary>
        Untold,
    }

    /// <summary>
    /// Where the copy git records as <paramref name="spelled"/>, which no reader can tell, sits against
    /// <paramref name="directory"/>, weighed under every reading of it (<see cref="PlatformPaths.Readings"/>).
    /// </summary>
    private UnplacedCopy Weighed(string directory, string spelled)
    {
        if (PlatformPaths.Readings(spelled, OperatingSystem.IsWindows(), directory: true) is not { Count: > 0 } readings)
        {
            return UnplacedCopy.Untold;
        }

        var inside = readings.Count(reading => PathContainment.IsStrictlyInside(directory, reading, _platform.PathComparison));

        return inside == 0 ? UnplacedCopy.Outside : inside == readings.Count ? UnplacedCopy.Inside : UnplacedCopy.Untold;
    }

    public IReadOnlyList<string> CopiesUnder(string mainCheckoutRoot, string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mainCheckoutRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        return new AgentRepositories(_gitClient, _fileSystem).CopiesIn(mainCheckoutRoot, directory, path => CopyAddress(mainCheckoutRoot, path));
    }

    public async Task<CopiesLeft> RemoveCopiesUnderAsync(string mainCheckoutRoot, string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mainCheckoutRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        var inspector = new WorktreeInspector(_gitClient, _fileSystem, _platform, _output);
        var left = new List<string>();
        var listed = new GitWorktreeList(mainCheckoutRoot, [], []);
        var resolved = directory;

        try
        {
            resolved = inspector.ResolveLinks(directory);
            listed = await _gitClient.ListWorktreesAsync(mainCheckoutRoot, CancellationToken.None).ConfigureAwait(false);
        }
        catch (HarnessException ex) when (HarnessExit.Failed(ex.ExitCode))
        {
            // git's list could not be read, and what stopped it is named: it names the copies an earlier version made alone, and every other is
            // told without it. Where the directory leads past a
            // place the harness cannot look into is raised, naming the place - never then looked in by its spelling.
            left.Add($"the copies an earlier version made inside '{ReportText.Printable(directory)}', which git records, could not be looked for, and any is left: {ex.Message.TrimEnd('.')}");
        }

        // A worktree git lists that no reader can tell is weighed under every reading of it (PlatformPaths.Readings): one inside
        // under each, or of which the readings part or none can be told, is said, by name and remedy, and left - never
        // trimmed into another place, and never keeping the rest from being taken away; one outside under each is no copy here.
        foreach (var untold in listed.Unplaced)
        {
            var weighed = Weighed(resolved, untold.Spelled);

            if (weighed == UnplacedCopy.Outside)
            {
                continue;
            }

            var copy = $"the copy git records as '{ReportText.Printable(untold.Spelled)}'";
            var inside = $"inside '{ReportText.Printable(directory)}'";

            left.Add($"{(weighed == UnplacedCopy.Inside ? $"{copy} is {inside}" : $"whether {copy} is {inside} cannot be told")}, and it is left: {untold.Said(mainCheckoutRoot).TrimEnd('.')}");
        }

        // A copy whose taking away a place the walk could not see past stopped part way is said as every copy left is, and
        // the first such place goes back beside the lines, never in their stead: every other copy is still taken away.
        UntoldPathException? untoldPlace = null;

        // Those an earlier version made, by git's records of them, whose directories may be gone; then those that are repositories
        // of their own and stand there still.
        foreach (var copy in listed.Placed.Where(worktree => !worktree.IsMain && PathContainment.IsStrictlyInside(resolved, worktree.Path, _platform.PathComparison)))
        {
            Say(copy.Path, StoppedByALinkAbove(mainCheckoutRoot, copy.Path, $"The copy at '{ReportText.Printable(copy.Path)}' was not taken away")
                ?? await ForgettingAsync(copy.Path, () => RemoveLinkedCopyAsync(mainCheckoutRoot, copy.Path)).ConfigureAwait(false));
        }

        IReadOnlyList<string>? standing = null;
        var stays = new HashSet<string>(StringComparer.Ordinal);

        try
        {
            standing = CopiesUnder(mainCheckoutRoot, directory);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            left.Add($"the copies inside '{ReportText.Printable(directory)}' could not be looked for, and any is left: {ex.Message.TrimEnd('.')}");
        }

        foreach (var copy in standing ?? [])
        {
            var removed = await RemoveCopyAsync(mainCheckoutRoot, copy).ConfigureAwait(false);
            Say(copy, removed);

            if (!removed.Succeeded)
            {
                _ = stays.Add(CopyAddress(mainCheckoutRoot, copy).Name);
            }
        }

        // What kept alive the commits of those gone with the directory already: found by the run's name, for nothing else is left of them. One that stands still keeps its own.
        if (standing is not null && WorktreeAddress.CopiesOf(new HarnessLayout(mainCheckoutRoot, mainCheckoutRoot).OrchestratorsDirectory, directory, _platform.PathComparison) is { } copies)
        {
            var kept = await _gitClient.RunAsync(mainCheckoutRoot, ["for-each-ref", "--format=%(refname)", $"{WorktreeKeepalive.BasePrefix}{copies}*"], cancellationToken: CancellationToken.None).ConfigureAwait(false);

            if (!kept.Succeeded)
            {
                left.Add($"what keeps alive the commits of the copies that were in '{ReportText.Printable(directory)}' could not be looked for, and any is left: {kept.FailureMessage.TrimEnd('.')}");
            }

            foreach (var name in kept.Succeeded ? kept.OutputLines.Select(line => line.Trim()[WorktreeKeepalive.BasePrefix.Length..]).Where(name => !stays.Contains(name)) : [])
            {
                left.AddRange((await WorktreeKeepalive.ForgetAsync(_gitClient, _fileSystem, mainCheckoutRoot, name, CancellationToken.None).ConfigureAwait(false)).Select(one => $"the copy '{name}' is gone, but {Unforgotten(one.Ref, one.Why)}"));
            }
        }

        return new CopiesLeft(left, untoldPlace);

        void Say(string copy, WorktreeOutcome removed)
        {
            if (!removed.Succeeded)
            {
                left.Add($"the copy '{ReportText.Printable(copy)}' is left: {removed.Outcome.Message.TrimEnd('.')}");
                untoldPlace ??= removed.Outcome.Untold;
            }
        }
    }

    public async Task<IReadOnlyList<string>> RemoveCopiesOnHostsAsync(HarnessContext context, string directory, RemovalRecords records, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        try
        {
            var removal = await _hostCopies.RemoveUnderAsync(context, directory, records, cancellationToken).ConfigureAwait(false);

            return
            [
                .. removal.Lines,
                .. removal.NotAsked > 0
                    ? new[] { $"the interruption came before {ReportText.Counted(removal.NotAsked, "copy")} on hosts could be asked about, still recorded: '{ToolPackage.Command} {Runs.CleanService.CommandName} {Runs.CleanService.GoneCopiesOption}' removes what is left" }
                    : [],
                .. removal.ClaimLeft is { } claim ? new[] { claim.Message } : [],
            ];
        }
        catch (Exception ex) when (KnownCauses.Answerable(ex) || KnownCauses.FileFailure(ex))
        {
            return [$"whether a host holds a copy of a tree that was in '{ReportText.Printable(directory)}' could not be told, and any is left: {ReportText.Sentence(HarnessException.CauseOf(ex))}"];
        }
    }

    /// <summary>
    /// What stops any work on the copy at <paramref name="path"/> where a link stands on the way to it below the orchestrators'
    /// directory, which itself may be one: what is reached through it is another run's, or whatever else it leads to. A way
    /// that could not be looked along stops it too, in that failure's code. Null where neither is so.
    /// </summary>
    /// <param name="mainCheckoutRoot">The main checkout.</param>
    /// <param name="path">The copy's place.</param>
    /// <param name="what">What was not done, as a sentence without its stop.</param>
    private WorktreeOutcome? StoppedByALinkAbove(string mainCheckoutRoot, string path, string what)
    {
        var root = new HarnessLayout(mainCheckoutRoot, mainCheckoutRoot).OrchestratorsDirectory;

        if (!PathContainment.IsStrictlyInside(root, path, _platform.PathComparison))
        {
            return null;
        }

        try
        {
            return UnfollowedFiles.LinkOnTheWay(_fileSystem, root, path, itself: false) is { } link
                ? Refused(
                    $"{what}: '{ReportText.Printable(link)}', on the way to it, is {WorktreeInspector.SaidLink(_fileSystem, link)}, and no copy is made, moved or taken away through a link. "
                    + "Nothing was changed; remove the link, then run again.")
                : null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return Failed(KnownCauses.UnplacedCode(ex), $"{what}: whether a link stands on the way to it could not be told: {ReportText.Sentence(ex.Message)} Nothing was changed.");
        }
    }

    /// <summary>
    /// Removes the link at the name <paramref name="path"/> itself, where one stands there, and nothing it leads to: null
    /// where none stands there any more, else what kept it. Nothing but a link is ever removed here.
    /// </summary>
    /// <param name="path">The worktree's or the copy's place.</param>
    /// <param name="finish">What finishes the removal once what kept it is put right.</param>
    private WorktreeOutcome? UnlinkedAt(string path, string finish)
    {
        try
        {
            if (_fileSystem.KindAtName(path) != PathKind.Link)
            {
                return null;
            }

            // As a file is deleted, which passes over a directory come there since: that would go with all it holds.
            _fileSystem.DeleteFile(path);
        }
        catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
        {
            return StoppedPartWay(ex, why =>
                $"Whether a link stands at '{ReportText.Printable(path)}' could not be told, or it could not be removed: {ReportText.Sentence(why)} "
                + $"Nothing else was removed. Once that is put right, {finish}.");
        }

        return Left(
            path,
            () => Failed($"The link at '{ReportText.Printable(path)}' was removed, and something stands there again. Nothing else was removed. Deal with it, then {finish}."),
            why => $"The link at '{ReportText.Printable(path)}' was removed, but whether anything stands there still could not be told: {why} Nothing else was removed. Once it can be looked at, {finish}.");
    }

    /// <summary>
    /// The forced deletion of a worktree at whose name a link stands: the link goes as itself, and nothing else does - not
    /// what it leads to, nor what git or a host keeps under the worktree's name, which deleting it again deals with, now that
    /// nothing is there.
    /// </summary>
    /// <param name="name">The worktree's address.</param>
    /// <param name="path">Its path, at which the link stands.</param>
    /// <param name="taking">What the caller decides right before the deletion's first write (<see cref="IWorktreeService.DeleteAsync"/>).</param>
    /// <param name="cancellationToken">Stops the deletion before it removes the link.</param>
    private WorktreeOutcome RemoveLinkAtItsName(string name, string path, Action? taking, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        taking?.Invoke();

        var kept = UnlinkedAt(path, $"run '{ToolPackage.Command} {DeleteCommand} {name} --force' again");
        SessionTrees.Forget(path);

        return kept ?? new WorktreeOutcome(
            CommandOutcome.Ok(
                $"removed the link at '{ReportText.Printable(path)}', where worktree '{name}' would be, and nothing it led to",
                [$"what git or a host may still keep of a worktree '{name}' is left: '{ToolPackage.Command} {DeleteCommand} {name}' deals with it"]),
            name,
            path);
    }

    /// <summary>
    /// The refusal of the deletion of a worktree at whose name a link stands, saying where it leads: what is there belongs to
    /// another name - another worktree's, with its work, where it leads to one.
    /// </summary>
    /// <param name="name">The worktree's address.</param>
    /// <param name="path">Its path, at which the link stands.</param>
    /// <exception cref="UntoldPathException">Where the link leads cannot be told past a place: nothing was removed, and the command ends 13 naming the place.</exception>
    private WorktreeOutcome RefuseALink(string name, string path)
        => Refused(
            $"Worktree '{name}' was not deleted: '{ReportText.Printable(path)}' is {WorktreeInspector.SaidLink(_fileSystem, path)}, and nothing a link leads to is deleted as the worktree of its name. "
            + $"Nothing was removed; '{ToolPackage.Command} {DeleteCommand} {name} --force' removes the link alone.");

    /// <summary>
    /// The refusal of a deletion at whose worktree's path something is that is no directory - a file, or a link come there
    /// since it was asked - or <see langword="null"/> where nothing is: no worktree is there, and what is was put there by no harness, so it
    /// is never removed, --force or not, nor passed over as a worktree gone already.
    /// </summary>
    /// <param name="name">The worktree's address.</param>
    /// <param name="path">Its path, at which no directory is.</param>
    private WorktreeOutcome? RefuseNoDirectory(string name, string path)
    {
        PathKind kind;

        try
        {
            kind = _fileSystem.KindOf(path);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // A path the system takes nothing by holds nothing, for any process.
            return KnownCauses.TheAskersPath(ex)
                ? null
                : Unchecked(name, KnownCauses.UnplacedCode(ex), $"whether anything is at '{ReportText.Printable(path)}' could not be told: {ReportText.Sentence(ex.Message)}");
        }

        return kind == PathKind.None
            ? null
            : Refused(
                $"Worktree '{name}' was not deleted, --force or not: '{ReportText.Printable(path)}' is {(kind == PathKind.Link ? "a link" : "a file")}, "
                + "where the worktree would be, and it is nothing the harness made. Nothing was written or removed: move it away, then delete the worktree again.");
    }

    /// <summary>
    /// git's record of a worktree whose directory is already gone, as an interrupted delete or a directory removed by hand
    /// leaves it, every check of clearing it passed - or what refuses or fails the clearing: a lock, commits nothing else
    /// reaches, submodules' work in its git directory, or a git that cannot tell. Found among git's records themselves, never
    /// in git's whole list, so another worktree's fault keeps it from nothing (<see cref="WorktreeInspector.RecordDirectoryAsync"/>).
    /// Nothing is written: asked alike by the deletion, right before it clears, and by its measure.
    /// </summary>
    /// <returns>The directory the record is kept in, <see langword="null"/> where git holds none; and what stopped it, null where nothing does.</returns>
    private async Task<(string? Record, WorktreeOutcome? Stopped)> RecordToClearAsync(
        HarnessLayout layout,
        string name,
        string path,
        bool force,
        WorktreeInspector inspector,
        RemovalRecords records,
        CancellationToken cancellationToken)
    {
        string? record;
        WorktreeFindings? findings = null;

        try
        {
            // With no directory to ask in, git's records are the only place it can be found.
            record = await inspector.RecordDirectoryAmongAsync(layout.MainCheckoutRoot, path, records, cancellationToken).ConfigureAwait(false);

            if (record is not null && !force)
            {
                findings = await inspector.FindForRecordAsync(layout.MainCheckoutRoot, record, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (HarnessException ex) when (HarnessExit.Failed(ex.ExitCode))
        {
            return (null, force
                ? Failed(ex.ExitCode, $"{ex.Message} Nothing was deleted: git's record of worktree '{name}' could not be looked up.")
                : Unchecked(name, ex.ExitCode, ex.Message));
        }

        return findings is { StopsDeletion: true }
            ? (null, Refused(Describe(name, path, layout, findings)))
            : (record, null);
    }

    /// <summary>
    /// Clears git's record of a worktree whose directory is already gone, every check of it passed
    /// (<see cref="RecordToClearAsync"/>), and confirms it cleared by the directory it was kept in. The record alone keeps the
    /// name from ever being created again, and its git directory can still hold the only copy of some work. What the caller
    /// decides at the deletion (<see cref="IWorktreeService.DeleteAsync"/>'s taking) comes right before it clears.
    /// </summary>
    private async Task<WorktreeOutcome> ClearRecordAsync(
        HarnessLayout layout,
        string name,
        string path,
        string record,
        bool force,
        Action? taking,
        RemovalRecords records,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        taking?.Invoke();

        // git writes its records here, whatever it answers: what was read of them is asked for no other tree.
        records.GitWritten();

        // Past its point of no return as a deletion is: an interruption is said, and the clearing goes on to its end.
        using var interruption = WarnIfInterrupted(name, cancellationToken);

        return await FinishedAsync(name, async () =>
            {
                string[] arguments = force
                    ? GitsRemoval(path, "--force", "--force")
                    : GitsRemoval(path);

                var removal = await _gitClient
                    .RunAsync(layout.MainCheckoutRoot, arguments, cancellationToken: CancellationToken.None)
                    .ConfigureAwait(false);

                return removal.Succeeded
                    ? Verified(name, path, record, gitFailure: null)
                    : Failed($"git could not clear its record of worktree '{name}', whose directory is gone: {removal.FailureSentence}");
            })
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Asks each host holding a copy of the worktree at <paramref name="address"/> to remove it, as the last part of
    /// deleting it, and adds what they did to <paramref name="deleted"/>.
    /// </summary>
    /// <param name="context">The repository.</param>
    /// <param name="address">The worktree, whose copies are kept under its <see cref="WorktreeAddress.CopyName"/>.</param>
    /// <param name="path">The worktree's directory, whose copies these are.</param>
    /// <param name="treeConfig">The configuration it ran on, read before it was deleted, where it could be.</param>
    /// <param name="deleted">What deleting it here did, or <see langword="null"/> when it was gone already.</param>
    /// <param name="records">What the deletion has read already of the copies hosts keep.</param>
    /// <param name="cancellationToken">Stops the asking; a copy not yet asked about stays recorded.</param>
    /// <remarks>
    /// The worktree stays deleted whatever the hosts answer. A copy not dealt with - its host cannot be asked, a run
    /// holds it, or removing it failed - stays recorded, and the command fails, naming it, so that whoever deleted
    /// the worktree learns there is still something of it on a host; deleting the worktree again asks once more.
    /// </remarks>
    private async Task<WorktreeOutcome> AndItsHostCopiesAsync(
        HarnessContext context,
        WorktreeAddress address,
        string path,
        HarnessConfig? treeConfig,
        WorktreeOutcome? deleted,
        RemovalRecords records,
        CancellationToken cancellationToken)
    {
        var name = address.Name;
        var done = deleted is null ? $"Worktree '{name}' is gone already" : $"Worktree '{name}' was deleted";
        var again = $"'{ToolPackage.Command} {DeleteCommand} {name}'";
        IReadOnlyList<string> before = [.. deleted?.Outcome.Details ?? []];
        HostCopyRemoval? removal = null;

        try
        {
            removal = await _hostCopies.RemoveAsync(context, address.CopyName, path, treeConfig, records, cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            // With no record to read there is no telling whether a worktree of this name ever had a copy on a
            // host, so one that is gone already is not said to have been deleted: it may never have existed.
            return Deleted(CommandOutcome.Failed(
                ex.ExitCode,
                deleted is null
                    ? $"No worktree named '{name}' is here or in git's record, and whether a host holds a copy of one cannot be told: {ReportText.Sentence(ex.Message)}"
                    : $"{done}, and none of its copies on hosts was removed: {ReportText.Sentence(ex.Message)}",
                before));
        }

        if (removal.Lines.Count == 0 && !removal.Interrupted)
        {
            // Gone already with no record of git's and no copy of its own on any host: nothing of it is left anywhere, a
            // meaning of its own (NothingLeft) that a caller removing what may be left of one reads as removed.
            return deleted ?? WorktreeOutcome.NothingOf(removal.LeftFor is [var other, ..]
                ? $"No worktree named '{name}' is here or in git's record. The copies kept under that name on hosts are the "
                    + $"worktree's at '{other}', which still exists, so they were left for it."
                : $"No worktree named '{name}'.");
        }

        IReadOnlyList<string> details = [.. before, .. removal.Lines];

        // Named last beside what ends the deletion otherwise, and said as its end where every copy was dealt with. Weighed as a
        // copy left with its code would be where copies are left (HostCopyRemoval.ExitCode); an interruption keeps its own code.
        IReadOnlyList<string> andTheClaim = removal.ClaimLeft is { } claim ? [.. details, claim.Message] : details;

        return Deleted(removal switch
        {
            { Interrupted: true } => CommandOutcome.Failed(
                HarnessExit.Cancelled,
                $"{done}, and the interruption came before every host holding a copy of it had been asked to remove it: "
                + $"run {again} to ask the rest.",
                andTheClaim),
            { Unfinished.Count: > 0 } => CommandOutcome.Failed(
                removal.ExitCode,
                $"{done}, and {removal.Unfinished.Count} of its copies on hosts are not yet dealt with: run {again} once "
                + "what keeps each is gone.",
                andTheClaim) with
            {
                // Copies a run or a sweep holds, and nothing else, are waited for: asked again once each has ended, it goes
                // through.
                Cause = removal.ClaimLeft is null && removal.Unfinished.All(copy => copy.Verdict == LegVerdict.RefusedLocked) ? OutcomeCause.LockHeld : OutcomeCause.None,
            },
            { ClaimLeft: { } left } => CommandOutcome.Failed(
                left.ExitCode,
                $"{done}, and each copy of it left on a host is dealt with, but giving back their locks met this: {ReportText.Sentence(left.Message)}",
                details),
            _ when deleted is null => CommandOutcome.Ok($"{done}; each copy of it left on a host is dealt with.", details),
            _ => deleted.Outcome with { Details = details },
        });

        WorktreeOutcome Deleted(CommandOutcome outcome) => new(outcome, name, deleted?.Path ?? string.Empty)
        {
            HeldOnHosts = removal?.Held ?? [],

            // Every copy dealt with, the deletion is done: what giving back their locks met stopped nothing of it.
            MetOnceDone = removal is { Interrupted: false, Unfinished.Count: 0 } ? removal.ClaimLeft : null,
        };
    }

    /// <summary>Confirms git's record is gone, by the administrative directory the record lives in.</summary>
    private WorktreeOutcome Verified(string name, string path, string administrativeDirectory, string? gitFailure)
        => Left(administrativeDirectory, () => StillRegistered(name, path, gitFailure), why => RegistrationUntold(name, why)) ?? Removed(name, path);

    /// <summary>What is said of a deleted worktree whose record could not be looked for, as <paramref name="why"/> says: never that git still has it, nor that it is gone.</summary>
    private static string RegistrationUntold(string name, string why)
        => $"Worktree '{name}' is deleted, but whether git still has it registered could not be confirmed: {why}";

    /// <summary>
    /// Confirms git's record is gone by looking for it among git's records (<see cref="WorktreeInspector.RecordDirectoryAsync"/>).
    /// Used only where neither git nor its records named the record's directory beforehand.
    /// </summary>
    private async Task<WorktreeOutcome> VerifiedByRecordsAsync(
        string mainCheckoutRoot,
        string name,
        string path,
        string? gitFailure,
        WorktreeInspector inspector)
    {
        string? remaining;

        try
        {
            remaining = await inspector.RecordDirectoryAsync(mainCheckoutRoot, path, CancellationToken.None).ConfigureAwait(false);
        }
        catch (HarnessException ex) when (HarnessExit.Failed(ex.ExitCode))
        {
            return Failed(ex.ExitCode, RegistrationUntold(name, ReportText.Sentence(ex.Message)));
        }

        return remaining is not null
            ? StillRegistered(name, path, gitFailure)
            : Removed(name, path);
    }

    /// <summary>
    /// git's removal of the worktree at <paramref name="path"/>, written with <c>/</c> as git records it: where the
    /// directory it is in is gone too - an orchestrator's, with the copies its runs left - some gits resolve no path there,
    /// and know the worktree by its text alone, in which a <c>\</c> of Windows is no <c>/</c>.
    /// </summary>
    private static string[] GitsRemoval(string path, params ReadOnlySpan<string> forced)
        => ["worktree", "remove", .. forced, PathContainment.Forward(path)];

    private static WorktreeOutcome StillRegistered(string name, string path, string? gitFailure)
        => Failed(gitFailure is null
            ? $"Worktree '{name}' is deleted, but git still has it registered, which keeps the name from being used again; "
                + $"run 'git worktree remove --force --force {ReportText.Printable(PathContainment.Forward(path))}' to clear it."
            : $"Worktree '{name}' is deleted, but git still has it registered, which keeps the name from being used again, "
                + $"and could not clear it: {gitFailure}");

    /// <summary>
    /// The command that deletes the agent whose worktree <paramref name="name"/> is, where that agent only reads: its changes
    /// go with it, and are never folded. Null for any other, and where its record cannot be read.
    /// </summary>
    private string? ReadingAgentsLine(HarnessLayout layout, string name)
    {
        if (name.Split('/') is not [var orchestrator, var agent])
        {
            return null;
        }

        try
        {
            return new Orchestration.OrchestrationStore(_fileSystem, _output).ReadAgent(Orchestration.OrchestratorLayout.Of(layout, orchestrator), agent) is { Reads: true }
                ? Orchestration.OrchestrationReports.DeleteAgentLine(orchestrator, agent)
                : null;
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return null;
        }
    }

    /// <summary>The one-line refusal naming everything that stopped the deletion, each with its remedy.</summary>
    private string Describe(string name, string path, HarnessLayout layout, WorktreeFindings findings)
    {
        var mainCheckoutRoot = layout.MainCheckoutRoot;
        var reasons = new List<string>();

        // An agent's repository is deleted with its own store: a branch or a stash made in it goes with it, so what keeps its
        // work is the main tree, by a fold, or a fetch into the main checkout.
        if (findings.Changes.Count > 0)
        {
            reasons.Add(
                $"it has {ReportText.Counted(findings.Changes.Count, "uncommitted change")} that would be lost: {Names.All([.. findings.Changes.Select(change => change.Shown)])} "
                + (findings.OwnRepository && ReadingAgentsLine(layout, name) is { } deletes
                    ? $"(copy out what is wanted of them; {deletes} deletes them with the agent, whose work no fold takes)"
                    : findings.OwnRepository
                    ? "(fold-agent brings them into the main tree, or pass --discard-uncommitted to delete them with the worktree)"
                    : "(commit them to a branch, run 'git stash -u', or pass --discard-uncommitted to delete them with the worktree)"));
        }

        var offHead = findings.OffHead;

        if (findings.Commits - offHead is > 0 and var atHead && findings.Head is { } head)
        {
            var shortHead = ReportText.Commit(head);

            reasons.Add(findings.OwnRepository
                ? $"{ReportText.Counted(atHead, "commit")} up to {shortHead} were made in its own repository, and no ref of the main checkout's reaches them "
                    + $"(run 'git -C {ReportText.Printable(mainCheckoutRoot)} fetch {ReportText.Printable(path)} HEAD' and branch FETCH_HEAD there, or push them)"
                : $"{ReportText.Counted(findings.Commits, "commit")} up to {shortHead} are on no branch, tag, remote-tracking ref, newest stash or other worktree's HEAD "
                    + $"(run 'git branch <name> {shortHead}', or push them)");
        }

        if (offHead > 0)
        {
            var there = ReportText.Printable(path);

            reasons.Add(
                $"{ReportText.Counted(offHead, "commit")} its HEAD does not reach were made in its own repository, and no ref of the main checkout's reaches them "
                + $"(run 'git -C {there} log --all --reflog --not --alternate-refs' to see them, then 'git -C {there} branch <name> <commit>' and "
                + $"'git -C {ReportText.Printable(mainCheckoutRoot)} fetch {there} <name>:<name>' for each to keep)");
        }

        foreach (var submodule in findings.Submodules)
        {
            var held = (submodule.Commits > 0, submodule.HasStash) switch
            {
                (true, true) => $"{ReportText.Counted(submodule.Commits, "commit")} no remote-tracking ref or tag contains, and a stash",
                (true, false) => $"{ReportText.Counted(submodule.Commits, "commit")} no remote-tracking ref or tag contains",
                _ => "a stash",
            };

            reasons.Add(
                $"submodule '{ReportText.Printable(submodule.Path)}' holds {held}, in a repository deleted with the worktree "
                + "(push them, or keep them elsewhere)");
        }

        if (findings.LockReason is { } reason)
        {
            var because = reason.Length == 0 ? string.Empty : $": {ReportText.Printable(reason)}";
            reasons.Add($"it is locked{because} (run 'git worktree unlock {ReportText.Printable(path)}')");
        }

        if (findings.MovedFrom is { } recorded)
        {
            var repair = $"run 'git -C {ReportText.Printable(mainCheckoutRoot)} worktree repair {ReportText.Printable(path)}' to point the record here";

            reasons.Add(recorded.Length == 0
                ? $"git's record of it names no directory ({repair})"
                : $"git's record of it names '{ReportText.Printable(recorded)}', as after moving it by hand ({repair})");
        }

        return $"Worktree '{name}' was not deleted, because {ReportText.Apart(reasons)}; fix that, or pass --force to delete it anyway.";
    }

    /// <summary>
    /// Why a worktree something holds part of was refused before anything of it was removed: what is held, why that
    /// would stop the removal part way, and what to do. Run from inside the worktree, this command holds it itself, which
    /// nothing another program closes lets go, so that is said, with running it from outside.
    /// </summary>
    private string DescribeHeld(string name, IReadOnlyList<HeldEntry> held)
    {
        var again = $"'{ToolPackage.Command} {DeleteCommand} {name}'";
        var own = CurrentDirectory.OrNone(() => _processContext.CurrentDirectory) is { } here && held.Any(entry => PathsEqual(entry.Path, here));
        var remedy = !own ? $"Close what holds it, then run {again} again."
            : held.Count == 1 ? $"It is this command's own current directory: run {again} again from outside the worktree."
            : $"One is this command's own current directory: close what holds the rest, then run {again} again from outside the worktree.";

        return $"Worktree '{name}' was not deleted, and nothing of it was removed: something holds "
            + $"{Names.All([.. held.Select(entry => $"'{ReportText.Printable(entry.Path)}'")])} - a process whose current directory is in "
            + "the worktree, a program with a file of it open, or a program running from it. Windows would not let what "
            + "is held be deleted, so the removal would stop part way, with some of the worktree's files "
            + $"already gone. {remedy} "
            + $"Windows said: {string.Join(" ", held.Select(entry => entry.Reason).Distinct(StringComparer.Ordinal))}";
    }

    /// <summary>
    /// Describes the declared evidence roots that hold anything, or <see langword="null"/> when none
    /// does. Phrased to follow "because", like every other reason a deletion gives.
    /// </summary>
    /// <remarks>
    /// Found as <see cref="WorktreeEvidence"/> finds them, the one reading delete-agent keeps them by. A root that cannot
    /// be read counts as holding something: an unreadable directory is not an empty one, and every measurement here is
    /// biased toward keeping work rather than losing it. A root that is, or is reached through, a link holds nothing the
    /// removal would take, and is not counted.
    /// </remarks>
    private string? DescribeEvidence(string worktreePath, IReadOnlyList<string> evidenceRoots)
    {
        var found = WorktreeEvidence.Find(_fileSystem, _platform.PathComparison, worktreePath, evidenceRoots);

        // Files anywhere beneath a root, not only directly in it: a measurement written into a subdirectory is still the
        // only copy of it.
        List<string> occupied =
        [
            .. found.Files.Keys,
            .. found.Unreadable.Select(root => $"{root.Root} (which could not be read: {root.Why})"),
        ];

        if (occupied.Count == 0)
        {
            return null;
        }

        return occupied.Count == 1
            ? $"1 declared evidence directory holds measurements that only exist there: {Names.All(occupied)}"
            : $"{occupied.Count} declared evidence directories hold measurements that only exist there: {Names.All(occupied)}";
    }

    /// <summary>
    /// Every name a worktree or an orchestrator already uses: each directory under the worktrees root, and each kept among
    /// the orchestrators', compared as this machine's file system compares names - so a random name is drawn from outside
    /// them (<see cref="WorktreeName.Generate(int, IReadOnlySet{string})"/>), never tried against them a set number of times.
    /// </summary>
    /// <exception cref="HarnessException">Either directory could not be listed (<see cref="HarnessExit.FileFailed"/>).</exception>
    private HashSet<string> TakenNames(HarnessLayout layout, string root)
    {
        var taken = new HashSet<string>(StringComparer.FromComparison(_platform.PathComparison));

        foreach (var directory in new[] { layout.WorktreesDirectoryUnder(root), layout.OrchestratorsDirectory })
        {
            try
            {
                if (!_fileSystem.IsDirectoryOrUnlooked(directory))
                {
                    continue;
                }

                foreach (var entry in _fileSystem.EnumerateDirectories(directory))
                {
                    taken.Add(Path.GetFileName(Path.TrimEndingDirectorySeparator(entry)));
                }
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                throw KnownCauses.UnplacedInOtherWords(ex, why => $"'{ReportText.Printable(directory)}' could not be listed for the names already taken, so no random name was drawn: {why}");
            }
        }

        return taken;
    }

    /// <summary>
    /// The configuration the worktree at <paramref name="path"/> runs on, or <see langword="null"/> where it cannot be
    /// read, or is another repository's.
    /// </summary>
    /// <remarks>
    /// Read only to reach the hosts that hold its copies, so one that cannot be read deletes nothing less: its copies
    /// are reached through the configuration the command runs in, and a host only it declared is said to be declared
    /// by none. A directory another repository holds, which --force deletes all the same, runs on that repository's
    /// configuration, and nothing of this one's is reached through it.
    /// </remarks>
    private async Task<HarnessConfig?> OwnConfigurationAsync(HarnessLayout layout, string path, CancellationToken cancellationToken)
    {
        try
        {
            var own = await _contextLoader.LoadAsync(path, cancellationToken).ConfigureAwait(false);

            return PathsEqual(own.Layout.MainCheckoutRoot, layout.MainCheckoutRoot) ? own.Config : null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex) || ex is ConfigException)
        {
            return null;
        }
    }

    private bool PathsEqual(string left, string right) => PathContainment.AreSame(left, right, _platform.PathComparison);
}
