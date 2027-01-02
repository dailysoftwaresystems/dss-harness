using System.Text.Json.Serialization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;

namespace DssHarness.Core.Orchestration;

/// <summary>
/// What folding an agent does, measured: every path its worktree changes and every path it shares with the main tree,
/// each in exactly one list.
/// </summary>
public sealed record FoldPlan
{
    /// <summary>
    /// The paths among <see cref="Handed"/> and <see cref="Merged"/> whose main-tree file git was told not to look at and is
    /// changed all the same: a change taken for a person's, which goes to the agent as a person named the path.
    /// </summary>
    public IReadOnlyList<string> Marked { get; init; } = [];

    /// <summary>The paths refused over such a change, which nobody the fold may take it from named.</summary>
    public IReadOnlyList<string> Withheld { get; init; } = [];

    /// <summary>The agent's own work: written into the main tree.</summary>
    public required IReadOnlyList<string> Written { get; init; }

    /// <summary>The paths it deleted: removed from the main tree.</summary>
    public required IReadOnlyList<string> Deleted { get; init; }

    /// <summary>The paths it shares with the main tree and left as they were: not its work, and never written back.</summary>
    public required IReadOnlyList<string> Inherited { get; init; }

    /// <summary>The paths the main tree already holds as the agent does, absent from both included: nothing to write.</summary>
    public required IReadOnlyList<string> AlreadyIn { get; init; }

    /// <summary>
    /// The paths declared settled by hand where the main tree holds other than what the agent last shared with it - the
    /// reconciliation: what the main tree holds there handed to the agent once everything else is written - each deletion
    /// made, then each file copied - and recorded as shared, so its next fold starts from it.
    /// </summary>
    public required Handable Handed { get; init; }

    /// <summary>
    /// The paths declared settled by hand that a fold never reads or writes - reached through a link, or a directory git
    /// will not look into, in either tree - each with why: left out, and not handed.
    /// </summary>
    public required IReadOnlyList<SettledOut> LeftOut { get; init; }

    /// <summary>
    /// The paths both trees changed whose three-way merge is clean and was asked for: the merged bytes are written into
    /// both trees, and recorded as what they share.
    /// </summary>
    public required IReadOnlyList<MergedPath> Merged { get; init; }

    /// <summary>What the agent's git lists changed in the places no move of work takes (<see cref="TreeFloor"/>), by any spelling of them: left where it is, and said.</summary>
    public IReadOnlyList<string> Floored { get; init; } = [];

    /// <summary>Why the fold cannot be applied, a line for each path; while there is one, nothing is written.</summary>
    public required IReadOnlyList<string> Refusals { get; init; }

    /// <summary>The conflicts of each refused path whose merge conflicts, as a block printed under the refusals.</summary>
    public required IReadOnlyList<string> Shown { get; init; }

    /// <summary>The refused paths whose three-way merge is clean and was not asked for: what naming each to be merged would write.</summary>
    public required IReadOnlyList<string> Mergeable { get; init; }

    /// <summary>
    /// The refused paths whose three-way merge conflicts: the one refusal a merge cannot answer, which no consent lifts and
    /// a person reconciles. Empty where none conflicts.
    /// </summary>
    public required IReadOnlyList<string> Conflicting { get; init; }

    /// <summary>
    /// The other names, differing in case alone, of a file the fold weighs once where names are found in any case, by the name
    /// it is weighed under: what is recorded as shared under that name is recorded under each of these too.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> OtherNames { get; init; } = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

    /// <summary>The paths the agent shares with the main tree: handed to it, or written or removed by an earlier fold.</summary>
    public required IReadOnlySet<string> Seeded { get; init; }

    /// <summary>
    /// What each written path, each merged, each already in the main tree and each handed held in the agent's worktree when
    /// it was measured - the file it was, its digest and whether it could be run, or null where it held no file: what is
    /// written, what a merge or a hand-over is written over or removed, and what both trees are recorded as sharing once a
    /// written path is. A handed path where the agent holds anything else is not in it (<see cref="AgentFold.HoldingAsync"/>).
    /// </summary>
    public required IReadOnlyDictionary<string, FileIdentity?> AgentContent { get; init; }

    /// <summary>
    /// What each written, each merged and each deleted path held in the main tree when it was measured - its digest, or
    /// null where it held no file: what a write replaces and a removal removes, and nothing else.
    /// </summary>
    public required IReadOnlyDictionary<string, string?> MainContent { get; init; }

    /// <summary>
    /// The agent's own change of every path: each the fold weighs but what the agent was handed and left as it was,
    /// whatever the fold does with it - written, removed, merged, already in the main tree, handed back, left out or
    /// refused - with the sides it is told from. What a work item changed is told by this and by no rule of its own
    /// (<see cref="Flow.ItemChanges"/>).
    /// </summary>
    internal IReadOnlyList<AgentOwnPath> Own { get; init; } = [];

    /// <summary>Whether nothing is left to write, merge, delete, hand or refuse: what deleting an agent requires once its fold is in.</summary>
    public bool NothingLeft => Written.Count == 0 && Merged.Count == 0 && Deleted.Count == 0 && Handed.Count == 0 && Refusals.Count == 0;
}

/// <summary>A path declared settled by hand that a fold leaves out, and why.</summary>
/// <param name="Path">The path, as git names it.</param>
/// <param name="Why">What it is that a fold never reads or writes, to stand in brackets.</param>
public sealed record SettledOut(string Path, string Why);

/// <summary>A path a hand-over would write into or remove from a submodule of the agent's worktree, and that submodule.</summary>
/// <param name="Path">The path, as git names it.</param>
/// <param name="Submodule">The submodule's path: the path itself, or the one it lies in.</param>
public sealed record SubmodulePath(string Path, string Submodule);

/// <summary>A path handed to an agent, and the file it was handed.</summary>
/// <param name="Path">The path, as git names it.</param>
/// <param name="Digest">The SHA-256 of the file copied; null for a deletion.</param>
public sealed record HandedPath(string Path, [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Digest);

/// <summary>What applying a fold did.</summary>
/// <param name="Written">The paths it wrote into the main tree, in order.</param>
/// <param name="Deleted">The paths it removed from it, in order.</param>
/// <param name="Merged">The paths it merged, in order: each once both trees hold the merge.</param>
/// <param name="Handed">The paths settled by hand it handed to the agent, in order.</param>
/// <param name="Stopped">
/// What stopped it part way - a file failure, or a place the walk could not see past - for the fold to end through the one
/// owner of a stop part way (<see cref="KnownCauses.PartWay(Exception, int)"/>) beside what it wrote; null where it wrote everything.
/// </param>
public sealed record FoldApplied(IReadOnlyList<string> Written, IReadOnlyList<string> Deleted, IReadOnlyList<string> Merged, IReadOnlyList<HandedPath> Handed, Exception? Stopped);

/// <summary>
/// What moving an agent's base from one commit to another does to its worktree, measured; nothing written. Every path the
/// two commits hold differently is in exactly one list, or refused.
/// </summary>
public sealed record RebasePlan
{
    /// <summary>The paths the agent holds as its base does, which come into its worktree as the new base holds them.</summary>
    public required IReadOnlyList<string> Taken { get; init; }

    /// <summary>The paths it shares with the main tree - handed to it, or folded - which stay as they are: its seed still says what they are.</summary>
    public required IReadOnlyList<string> Kept { get; init; }

    /// <summary>The paths it holds as the new base does already.</summary>
    public required IReadOnlyList<string> AlreadyThere { get; init; }

    /// <summary>The paths it changed that were declared settled by hand: its copy stays, its own change on the new base.</summary>
    public required IReadOnlyList<string> Settled { get; init; }

    /// <summary>
    /// The paths it changed that the main tree committed a change to, whose three-way merge is clean and was asked for:
    /// written into its worktree as its own change on the new base, and recorded nowhere - its fold weighs them.
    /// </summary>
    public required IReadOnlyList<MergedPath> Merged { get; init; }

    /// <summary>Why its base cannot be moved, path by path; empty where it can.</summary>
    public required IReadOnlyList<string> Refusals { get; init; }

    /// <summary>The conflicts of each refused path whose merge conflicts, as a block printed under the refusals.</summary>
    public required IReadOnlyList<string> Shown { get; init; }

    /// <summary>The refused paths whose three-way merge is clean and was not asked for: what naming each to be merged would write.</summary>
    public required IReadOnlyList<string> Mergeable { get; init; }

    /// <summary>
    /// The refused paths whose three-way merge conflicts: the one refusal a merge cannot answer, which no consent lifts and
    /// a person reconciles. Empty where none conflicts.
    /// </summary>
    public required IReadOnlyList<string> Conflicting { get; init; }

    /// <summary>
    /// What git is asked to write first as the new base holds it: every taken path but those in <see cref="WrittenLast"/>,
    /// what was below them among it, which git removes with the directories that leaves empty.
    /// </summary>
    public required IReadOnlyList<string> Written { get; init; }

    /// <summary>
    /// What git is asked to write once <see cref="Written"/> is: each taken path the new base holds as a file or a
    /// submodule's entry where the old base held a directory. Asked for at once with what was below it, git finds that gone
    /// and stops; a submodule's entry written first leaves what was below it in place, hidden from git.
    /// </summary>
    public required IReadOnlyList<string> WrittenLast { get; init; }

    /// <summary>
    /// The old names, among <see cref="Written"/>, of files the new base renamed in case alone whose new names are in
    /// <see cref="WrittenLast"/>: what the first checkout removes that a move run again must know it removed
    /// (<see cref="AgentFold.RemovedByTheMoveAsync"/>).
    /// </summary>
    public required IReadOnlyList<string> RenamedFrom { get; init; }

    /// <summary>
    /// What the agent's worktree held at each taken path when it was measured - the file whole, its digest and its bit, or
    /// null where it held none: what git may write over or remove, and nothing else (<see cref="AgentFold.RequireTakenAsync"/>).
    /// A path where it holds anything else - a directory, a link - is not in it (<see cref="AgentFold.HoldingAsync"/>).
    /// </summary>
    public required IReadOnlyDictionary<string, FileIdentity?> Held { get; init; }

    /// <summary>
    /// Each taken path the new base holds something at, and whether what is written there would remove or hide a directory:
    /// what must find nothing of the agent's in its way (<see cref="AgentFold.RequireRoom"/>).
    /// </summary>
    public required IReadOnlyList<(string Path, bool AsFile)> Room { get; init; }
}

/// <summary>A path whose copy in the agent is the main tree's own at an earlier commit, with that commit.</summary>
/// <param name="Path">The path, as git names it.</param>
/// <param name="Commit">The newest commit of the main tree's history that holds the agent's very bytes there.</param>
public sealed record StaleCopy(string Path, string Commit);

/// <summary>
/// A path the agent changed that a refresh would hand: where its copy is the main tree's own at an earlier commit, that
/// commit; and where both trees hold a file there, what a three-way merge of the two gives.
/// </summary>
/// <param name="Path">The path, as git names it.</param>
/// <param name="StaleAt">The newest commit of the main tree's history that holds its very bytes there; null where none does, or it holds no file.</param>
/// <param name="Merge">What a three-way merge of the agent's copy and the main tree's gives, as a clause; null where none was weighed.</param>
public sealed record RefreshChange(string Path, string? StaleAt, string? Merge);

/// <summary>A merge a refresh writes into the agent's worktree, and what the main tree held there: what the path is recorded as shared at.</summary>
/// <param name="Merge">The merge, and the agent's copy it is written over.</param>
/// <param name="Main">What the main tree held at the path when it was weighed.</param>
/// <param name="OtherNames">The file's other names the agent changed it by, differing in case alone: recorded as the path is.</param>
public sealed record RefreshMerge(MergedPath Merge, FileIdentity Main, IReadOnlyList<string> OtherNames);

/// <summary>
/// What refreshing an agent does, measured; nothing written. Every path under the paths asked for that the main tree holds
/// otherwise than the agent shares it is in exactly one list: handed - a stale copy named with
/// <see cref="RefreshRequest.StaleOption"/> among them - already held as the main tree does, left by name as the agent
/// changed it, merged where both changed it and the merge is taken, or changed by the agent - which refuses the refresh.
/// </summary>
public sealed record RefreshPlan
{
    /// <summary>
    /// What is handed: each file the main tree holds there copied, each deletion made, and what is named and not handed -
    /// directories git will not look into, and links the main tree committed.
    /// </summary>
    public required Handable Handed { get; init; }

    /// <summary>
    /// The paths the agent already holds as the main tree does - the same file, or absent from both: recorded as shared, so
    /// its record says what it holds, and nothing copied.
    /// </summary>
    public required IReadOnlyList<string> Alike { get; init; }

    /// <summary>The paths it changed that were named to be left as it changed them: handed nothing.</summary>
    public required IReadOnlyList<string> Left { get; init; }

    /// <summary>
    /// The paths it changed that nothing named: handing the main tree's over them would undo its work, so the refresh is
    /// refused - each with the commit its copy is the main tree's own at, where it is one, and what a merge of it gives.
    /// </summary>
    public required IReadOnlyList<RefreshChange> Changed { get; init; }

    /// <summary>
    /// The paths both trees changed whose three-way merge is clean and is taken - named with
    /// <see cref="FoldAllowances.MergeOption"/>, or the arm registry, merged by arm unasked where it reads as a registry of
    /// the worktree the refresh leaves: the merge written into the agent's worktree as its change, and the path recorded as
    /// shared at the main tree's bytes, which its copy descends from.
    /// </summary>
    public required IReadOnlyList<RefreshMerge> Merged { get; init; }

    /// <summary>The conflicts of each changed path whose merge conflicts, as a block printed under them.</summary>
    public required IReadOnlyList<string> Shown { get; init; }

    /// <summary>The changed paths whose three-way merge is clean and was not asked for: what naming each to be merged would write.</summary>
    public required IReadOnlyList<string> Mergeable { get; init; }

    /// <summary>The changed paths whose three-way merge conflicts: no consent lifts them, and a person reconciles each.</summary>
    public required IReadOnlyList<string> Conflicting { get; init; }

    /// <summary>The paths named with <see cref="FoldAllowances.MergeOption"/> outside the paths weighed: a misspelling, most likely.</summary>
    public required IReadOnlyList<string> MergeStray { get; init; }

    /// <summary>
    /// The paths named with <see cref="RefreshRequest.StaleOption"/> whose copy is proved the main tree's own at an earlier
    /// commit: handed with the rest, in <see cref="Handed"/>, and listed apart.
    /// </summary>
    public required IReadOnlyList<StaleCopy> Stale { get; init; }

    /// <summary>Why each path named with <see cref="RefreshRequest.StaleOption"/> that is not proved stale is refused, each a sentence.</summary>
    public required IReadOnlyList<string> StaleRefused { get; init; }

    /// <summary>The paths named with <see cref="RefreshRequest.StaleOption"/> that are not under the paths weighed, or never handed: a misspelling, most likely.</summary>
    public required IReadOnlyList<string> StaleStray { get; init; }

    /// <summary>What of the agent's own handing <see cref="Handed"/> would write over or through, which refuses the refresh.</summary>
    public required IReadOnlyList<string> InTheWay { get; init; }

    /// <summary>
    /// Each path handed, or already alike and to be recorded, that is or lies in a submodule the agent's worktree records -
    /// another repository, which a hand-over never writes into or removes from, save the files of one the agent's work names - which refuses the refresh.
    /// </summary>
    public required IReadOnlyList<SubmodulePath> InSubmodules { get; init; }

    /// <summary>
    /// What the agent's worktree held at each path handed, and at each it already holds as the main tree does, when it was
    /// measured - the file whole, its digest and its bit, or null where it held none: what a hand-over may write over or
    /// remove, and nothing else (<see cref="AgentFold.HandAsync"/>); and what is recorded as shared for a path already
    /// alike (<see cref="AgentFold.AlikeAsync"/>). A path where it holds a directory is not in it: alike, it holds no file.
    /// </summary>
    public required IReadOnlyDictionary<string, FileIdentity?> Held { get; init; }
}

/// <summary>What the main tree hands an agent: each file copied, each deletion made, and what it cannot hand.</summary>
/// <param name="Files">The changed files, each copied into the agent's worktree.</param>
/// <param name="Deletions">
/// The paths the main tree deleted, or turned from a file into a directory, each removed from the agent's worktree before
/// any file is copied - what such a directory holds is handed on paths of its own.
/// </param>
/// <param name="Directories">
/// The directories git will not look into - repositories of their own, and submodules - which a fold never moves: named,
/// and not handed.
/// </param>
/// <param name="Links">
/// The symbolic links the main tree committed since the agent's base, which are never handed as the files they lead to:
/// named, and not handed; moving the agent's base brings each in as git holds it. One not committed refuses the hand-over.
/// </param>
public sealed record Handable(IReadOnlyList<string> Files, IReadOnlyList<string> Deletions, IReadOnlyList<string> Directories, IReadOnlyList<string> Links)
{
    /// <summary>A hand-over of nothing.</summary>
    public static Handable None { get; } = new([], [], [], []);

    /// <summary>The volumes mounted in the main checkout, each passed over: nothing on one is handed, whatever names it.</summary>
    public MountsPassed Passed { get; init; } = MountsPassed.None;

    /// <summary>
    /// The paths left out because git was told not to look at them in the main tree - assume-unchanged, skip-worktree - and
    /// their files hold a change all the same: named, and not handed.
    /// </summary>
    public IReadOnlyList<string> Marked { get; init; } = [];

    /// <summary>Where each of them is mounted that a path the hand-over was asked for by name lies on: named, as the path is not handed.</summary>
    public IReadOnlyList<string> OnMounts { get; init; } = [];

    /// <summary>How many paths are handed over: files and deletions.</summary>
    public int Count => Files.Count + Deletions.Count;
}

/// <summary>
/// What an agent shares with the main tree, as one command adds to it: the one recorder of a shared path, whichever
/// command shares it - handed, folded, or found already in. Each file recorded has its bytes kept beside the seed
/// (<see cref="SharedCopies"/>), so the seed and the copies it names are written from one value - by a command that
/// deletes the agent too, which may stop after its fold and leave the agent live, with paths to merge from them.
/// </summary>
/// <remarks>
/// A command writes in one order: the trees, the kept copies - made here, as each path is recorded - the seed, and then
/// the prune of the copies to what that seed names. Stopped anywhere, the seed never names a path the trees do not hold
/// as recorded, and a copy the seed does not name is pruned at the next write.
/// </remarks>
/// <param name="seed">What the agent shared before.</param>
/// <param name="kept">Where the bytes of what it shares are kept.</param>
internal sealed class SharedLedger(SeedRecord seed, SharedCopies kept)
{
    private readonly Dictionary<string, string> _shared = new(seed.Paths, StringComparer.Ordinal);
    private readonly HashSet<string> _executable = (seed.Executable ?? []).ToHashSet(StringComparer.Ordinal);
    private readonly HashSet<string> _absent = (seed.Absent ?? []).ToHashSet(StringComparer.Ordinal);
    private readonly List<(string Path, string Why)> _notKept = [];

    /// <summary>Where the bytes of what the agent shares are kept, pruned to the seed once it is written.</summary>
    public SharedCopies Kept => kept;

    /// <summary>
    /// What is said of the paths recorded whose bytes could not be kept: never a failure of the command that recorded them,
    /// and one line however many there are - which paths, as many as a line names, how many more, and why - since a full
    /// disk would otherwise say it for every file a command records.
    /// </summary>
    public IReadOnlyList<string> NotKept => ReportText.FailedInOneLine(
        _notKept,
        "path",
        (path, why) => $"'{ReportText.Printable(path)}' is recorded as shared, and its bytes were not kept in '{kept.Directory}': {why}",
        (counted, paths, why) => $"{counted} are recorded as shared, and their bytes were not kept in '{kept.Directory}' - {paths}: {why}");

    /// <summary>
    /// Records <paramref name="path"/> as a file both trees hold, and keeps its bytes. Never interrupted: a path the
    /// trees already hold as recorded is recorded.
    /// </summary>
    /// <param name="path">The path, relative to both trees.</param>
    /// <param name="digest">The SHA-256 of the file both hold.</param>
    /// <param name="executable">Whether it can be run, where the platform has such a bit.</param>
    /// <param name="tree">The root of the tree whose copy of it the bytes are kept from, with no link on the way.</param>
    public async Task FileAsync(string path, string digest, bool executable, string tree)
    {
        _shared[path] = digest;
        _absent.Remove(path);

        if (executable)
        {
            _executable.Add(path);
        }
        else
        {
            _executable.Remove(path);
        }

        if (await kept.KeepAsync(digest, tree, Path.Combine(tree, path), CancellationToken.None).ConfigureAwait(false) is { } why)
        {
            _notKept.Add((path, why));
        }
    }

    /// <summary>Records <paramref name="path"/> as absent from both trees.</summary>
    /// <param name="path">The path, relative to both trees.</param>
    public void Absent(string path)
    {
        _shared.Remove(path);
        _executable.Remove(path);
        _absent.Add(path);
    }

    /// <summary>The seed with everything recorded: handed nothing only where it still names nothing.</summary>
    public SeedRecord Build()
        => seed with
        {
            Paths = new Dictionary<string, string>(_shared, StringComparer.Ordinal),
            Empty = seed.Empty && _shared.Count == 0 && _absent.Count == 0,
            Executable = _executable.Count > 0 ? [.. _executable.Order(StringComparer.Ordinal)] : null,
            Absent = _absent.Count > 0 ? [.. _absent.Order(StringComparer.Ordinal)] : null,
        };
}

/// <summary>
/// Measures and applies an agent's fold: what the agent changed, told apart from what it shares with the main tree and
/// from what the main tree did meanwhile, and written into the main tree only where nothing can be lost.
/// </summary>
/// <remarks>
/// An agent's contribution is a measurement, never an assumption: its worktree's status and every path it shares with the
/// main tree, less the shared paths it left as they were. A path it shares - handed to it, or written or removed by an
/// earlier fold - is compared with what both trees held then; any other with the blob at the agent's own base, never the
/// main tree's HEAD, which a sibling's committed fold moves, and as git status compares, so a line-ending conversion is
/// not taken for a change. A copy a host keeps in the agent's worktree is no work of the agent's: every read of what the
/// worktree changes leaves out what lies under each the walk of that family finds (<see cref="AgentChangedAsync"/>), ignored
/// by git or not. A file is its content and, where the platform has one, its execute bit. Every refusal is
/// collected before anything is written, and any one refuses the whole fold: a fold that wrote nine files and refused the
/// tenth would leave a tree nobody can reason about.
/// </remarks>
/// <param name="gitClient">Reads the worktree's status and the blobs to measure against.</param>
/// <param name="fileSystem">Reads both trees, and writes the main one.</param>
/// <param name="permissions">Reads a file's execute bit.</param>
/// <param name="platform">Whether files have an execute bit here, and how paths compare.</param>
/// <param name="local">Finds the copies hosts keep in the agent's worktree (<see cref="LocalSyncTransport.HostCopiesIn"/>).</param>
/// <param name="mended">The submodules whose files the agent may change (<see cref="AgentRecord.Mends"/>), which a fold takes a change of as of any other file; none where null.</param>
internal sealed class AgentFold(IGitClient gitClient, IFileSystem fileSystem, IFilePermissions permissions, IHostPlatform platform, LocalSyncTransport local, IReadOnlyList<string>? mended = null)
{
    /// <summary>What cannot be done with a path the main tree changes that no record can keep, to end a sentence.</summary>
    private const string HandingConsequence = "it cannot be handed to an agent";

    /// <summary>The main tree, as a write that stopped names the tree whose file is not what was measured.</summary>
    private const string MainTreeName = "the main tree";

    /// <summary>The agent's worktree, as such a stop names it.</summary>
    private const string AgentTreeName = "the agent's worktree";

    /// <summary>A directory in the main tree that a fold never reads or writes, as a refusal and a left-out name it.</summary>
    private const string MainDirectory = "a directory in the main tree - a submodule, or a repository of its own";

    /// <summary>A directory in the agent's worktree that a fold never reads or writes, as a refusal and a left-out name it.</summary>
    private const string AgentDirectory = "a directory in the agent's worktree - a submodule, or a repository of its own";

    /// <summary>What writes a merged arm registry into the main tree, as a refusal of the merged text names it.</summary>
    private const string FoldWriter = "the fold";

    /// <summary>What writes one into the agent's worktree on a move of its base.</summary>
    private const string RebaseWriter = "the rebase";

    /// <summary>What writes one into the agent's worktree as a refresh hands it what the main tree moved.</summary>
    private const string RefreshWriter = "the refresh";

    private readonly TreeGit _gitClient = new(gitClient, mended ?? []);
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IFilePermissions _permissions = permissions;
    private readonly IHostPlatform _platform = platform;
    private readonly LocalSyncTransport _local = local;

    /// <summary>Measures folding the agent whose worktree is <paramref name="worktree"/> into <paramref name="main"/>; writes nothing.</summary>
    /// <param name="main">The main checkout's root.</param>
    /// <param name="worktree">The agent's worktree, which must be its own registered worktree.</param>
    /// <param name="baseCommit">The commit its worktree was made from, which its HEAD must still be.</param>
    /// <param name="seed">What it shares with the main tree.</param>
    /// <param name="settled">The paths declared settled by hand: reconciled in the main tree, whose state there the agent is handed.</param>
    /// <param name="policy">How a path both trees changed is resolved, the paths named to be merged among it.</param>
    /// <param name="changes">
    /// Measures what a three-way merge of such a path gives; null where only what the agent changed itself is asked for
    /// (<see cref="FoldPlan.Own"/>), which no merge changes: none is measured, and each such path is refused without one.
    /// </param>
    /// <param name="floor">The paths never moved between trees (<see cref="TreeFloor"/>).</param>
    /// <param name="cancellationToken">Stops the measuring.</param>
    /// <exception cref="HarnessException">git could not answer, or a changed path is not one a record can keep.</exception>
    public async Task<FoldPlan> MeasureAsync(
        string main,
        string worktree,
        string baseCommit,
        SeedRecord seed,
        IReadOnlyCollection<string> settled,
        TwoChangePolicy policy,
        TwoChanges? changes,
        IReadOnlyList<string> floor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(policy);

        var floored = new SortedSet<string>(StringComparer.Ordinal);
        var candidates = await CandidatesAsync(worktree, seed, floor, "what the agent did with it cannot be measured", cancellationToken, floored).ConfigureAwait(false);
        var shared = new Baselines(seed, PathCase.In(_fileSystem, worktree));
        var roots = new Roots(main, _fileSystem.ResolveLinks(main), worktree);

        var inAnyCase = PathCase.In(_fileSystem, main).Equals("a", "A");
        var answers = new MainTreeAnswers(_gitClient, main, baseCommit, inAnyCase, cancellationToken);
        var looks = new List<Look>(candidates.Count);

        // A file the agent renamed in case alone, where its worktree finds a name in any case, is one file at two paths
        // there: each is read only where a tree spells the file so, never as the other.
        var sameFile = OneFileEach(worktree, candidates);
        var spellings = await RenamedInCaseByTheAgentAsync(roots, answers, sameFile, cancellationToken).ConfigureAwait(false);

        // One the main tree renamed, handed to the agent under both names, or both trees renamed alike, is one file in both:
        // weighed once, under the main tree's name for it, or it would be written, removed or merged there twice, the second time over what the first
        // left. Its other names are recorded as it is, and one named settled, or to be merged, is that file.
        var weighedAs = await OneNameEachAsync(main, [.. sameFile.Where(file => inAnyCase && !file.Any(spellings.ContainsKey))], cancellationToken).ConfigureAwait(false);

        foreach (var (path, spelled) in spellings.Where(name => inAnyCase && name.Value.Agent == name.Value.Main && spellings.ContainsKey(name.Value.Agent)))
        {
            weighedAs[path] = spelled.Agent;
        }

        policy = policy.Under(weighedAs);
        var settledPaths = settled.Select(PathPatterns.Normalize).Select(path => weighedAs.GetValueOrDefault(path, path)).ToHashSet(StringComparer.Ordinal);

        foreach (var path in candidates.Where(path => weighedAs.GetValueOrDefault(path, path) == path))
        {
            looks.Add(await LookAsync(path, roots, spellings.GetValueOrDefault(path), cancellationToken).ConfigureAwait(false));
        }

        var (renamedInCase, refusedInCase) = RenamedByTheAgentInCase(roots, spellings, [.. looks.Where(look => spellings.ContainsKey(look.Path) && look.Link is null)]);

        // Every path the agent shares nothing for is weighed against its base: the blob there, found as git spells the path,
        // and in any case where the main tree finds a name in any case - so a file renamed in case alone is weighed against
        // the base's under its old name, as how it came is said below - and whether the main tree moved from it since, asked
        // of git once, compared as git status compares.
        var unseeded = looks.Where(look => look.Link is null && shared.Of(look.Path) is null).ToList();
        var atBase = await answers.BaseAsync([.. unseeded.Select(look => look.Path)]).ConfigureAwait(false);
        var baseBlobs = unseeded.ToDictionary(
            look => look.Path,
            look => atBase.TryGetValue(look.Path, out var based) && based.Entry.IsBlob ? based.Entry.ObjectId : null,
            StringComparer.Ordinal);

        // A submodule of the main tree's is another repository: nothing a fold writes there, or removes, can be committed in
        // the main tree, and the submodule's own commands lose it. Asked of git once, for every path the fold weighs.
        var inSubmodules = await answers.SubmodulesAsync([.. looks.Select(look => look.Path)]).ConfigureAwait(false);
        IReadOnlySet<string> mainMoved = unseeded.Any(look => baseBlobs[look.Path] is not null)
            ? await answers.MovedFromBaseAsync().ConfigureAwait(false)
            : new HashSet<string>(StringComparer.Ordinal);

        // What the agent changed itself, told before anything below decides what becomes of it: a path it conflicts at, one
        // the main tree holds already and one settled by hand are its change as one the fold writes is.
        var linked = await OwnLinkedAsync([.. looks.Where(look => look.Link is not null)], roots, baseCommit, spellings, shared, answers, cancellationToken).ConfigureAwait(false);

        AgentOwnPath Own(Look look)
        {
            var path = look.Path;
            var baseline = shared.Of(path);
            (GitEntry Entry, string Spelling)? based = atBase.TryGetValue(path, out var found) ? found : null;

            if (look.Agent.Kind == Kind.Directory)
            {
                return AgentOwnPath.NotRead(path, $"it is {AgentDirectory}");
            }

            if (spellings.ContainsKey(path))
            {
                return AgentOwnPath.NotRead(path, "the agent renamed it in case alone, and its worktree finds it by either name");
            }

            if (NoSide(based, path, baseCommit) is { } none)
            {
                return AgentOwnPath.NotRead(path, none);
            }

            var before = AncestorOf(baseline, based?.Entry);
            var moved = baseline is { } kept ? look.Main != kept : Since.Of(baseBlobs[path], HoldsAt(main, look), mainMoved.Contains(path)) is not null;

            return new AgentOwnPath(path, before, look.Agent.File)
            {
                MainMoved = moved,
                Main = moved ? look.Main.File : null,
                Untold = before is TwoChangeAncestor.Committed { Link: true } ? $"the agent's base {OrchestrationReports.Base(baseCommit)} holds a symbolic link there" : null,
            };
        }

        List<AgentOwnPath> own =
        [
            .. looks
                .Select(look => look.Link is not null ? linked.GetValueOrDefault(look.Path) : AsShared(shared.Of(look.Path), look.Agent) ? null : Own(look))
                .OfType<AgentOwnPath>(),
        ];

        var written = new List<string>();
        var deleted = new List<string>();
        var agentContent = new Dictionary<string, FileIdentity?>(StringComparer.Ordinal);
        var mainContent = new Dictionary<string, string?>(StringComparer.Ordinal);
        var inherited = new List<string>();
        var alreadyIn = new List<string>();
        var settling = new List<string>();
        var leftOut = new List<SettledOut>();
        var refused = new List<(string Path, string Why)>(refusedInCase);
        var unseen = new HashSet<string>(StringComparer.Ordinal);
        var sinceBase = new List<(Look Look, Since Change)>();
        var twice = new List<(Look Look, string Why, TwoChangeAncestor? Ancestor)>();
        var at = OrchestrationReports.Base(baseCommit);

        foreach (var look in looks)
        {
            var path = look.Path;
            var isSettled = settledPaths.Contains(path);

            // Asked before --settled, which never reaches outside the main tree.
            if (look.Escapes)
            {
                refused.Add((path, $"'{path}' leads out of the main tree, through {look.Link}"));
                continue;
            }

            // What a fold never reads or writes, settled by hand, is left out and not handed: --settled stays the one way out
            // of its refusal.
            if (isSettled && Unread(look) is { } unread)
            {
                leftOut.Add(new SettledOut(path, unread));
                continue;
            }

            if (look.Link is { } link)
            {
                refused.Add((path, $"'{path}' is reached through a symbolic link or junction in {link}, and a fold never reads or writes through one"));
                continue;
            }

            // Whatever git lists of it: the files there are another repository's, or another worktree's, a person's to change. One in
            // a submodule the main tree records is refused below, as that.
            if (look.InRepository is { } repository && !inSubmodules.ContainsKey(path) && (isSettled || !AsShared(shared.Of(path), look.Agent)))
            {
                if (isSettled)
                {
                    leftOut.Add(new SettledOut(path, $"in '{repository}', which holds a .git of its own in the main tree"));
                }
                else
                {
                    refused.Add((path, InRepositoryOfItsOwn(path, repository)));
                }

                continue;
            }

            // Refused once, by its new name.
            if (renamedInCase.Contains(path))
            {
                continue;
            }

            if (look.Agent.Kind == Kind.Directory)
            {
                refused.Add((path, $"'{path}' is {AgentDirectory} - and a fold moves files only"));
                continue;
            }

            var baseline = shared.Of(path);

            // What it shares and still holds as both trees held it is not its work, whatever the main tree did since - but
            // settled by hand, what the main tree did since is the reconciliation, handed below; where the main tree holds it
            // as both did, it is let stand, so the line that ran once runs again.
            if (AsShared(baseline, look.Agent) && (!isSettled || look.Main == baseline))
            {
                inherited.Add(path);
                continue;
            }

            // Anything else of a submodule's is never written, removed or recorded: refused, or left out where settled by hand.
            if (inSubmodules.TryGetValue(path, out var inSubmodule))
            {
                if (isSettled)
                {
                    leftOut.Add(new SettledOut(path, InMainSubmodule(path, inSubmodule.Gitlink)));
                }
                else
                {
                    refused.Add((path, $"'{path}' {(path == inSubmodule.Gitlink ? "is" : $"lies in '{inSubmodule.Gitlink}',")} a submodule of the main tree's "
                        + $"{(inSubmodule.In == Submodule.Committed ? "made by a commit" : "staged by an uncommitted edit")} - a repository of its own, which a fold "
                        + "never writes into or removes from"));
                }

                continue;
            }

            // What the main tree already holds as the agent does is neither written nor refused: writing it changes
            // nothing, and refusing it would refuse every fold run again after one that stopped part way. Settled by hand
            // too, it is recorded, and nothing is copied.
            if (look.Main == look.Agent)
            {
                alreadyIn.Add(path);
                agentContent[path] = look.Agent.File;
                continue;
            }

            if (isSettled)
            {
                // The main tree's copy is handed where it is not what the agent last shared - or, for a path it shares
                // nothing for, its base's: there is the reconciliation. Where it still is, only the agent changed the path,
                // nothing was reconciled, and handing the main tree's would undo the agent's work.
                var reconciled = baseline is { } ancestor
                    ? look.Main != ancestor
                    : Since.Of(baseBlobs[path], HoldsAt(main, look), mainMoved.Contains(path)) is not null;

                if (reconciled)
                {
                    var marked = await UnseenAsync(look).ConfigureAwait(false);

                    if (marked.Length > 0 && policy.ByRun)
                    {
                        refused.Add((path, $"{FoldAllowances.SettledOption} '{path}': the main tree changed it{marked}"));
                    }
                    else
                    {
                        settling.Add(path);
                    }
                }
                else
                {
                    refused.Add((path, NothingReconciled(look, shared: baseline is not null, at)));
                }

                continue;
            }

            if (look.Main.Kind == Kind.Directory)
            {
                refused.Add((path, look.Agent.Kind == Kind.Absent
                    ? $"the agent removed '{path}', which is a directory in the main tree, and a fold removes files only"
                    : $"'{path}' is a directory in the main tree, and the agent holds a file there"));
                continue;
            }

            if (baseline is { } before)
            {
                // A shared path goes in only where the main tree still holds what both trees held: anything else is a change
                // of the main tree's that writing or removing the agent's would lose. Said of when it was last shared - handed
                // to the agent or written by a fold - since the seed records either alike.
                if (look.Main != before)
                {
                    var why = (before.Kind, look.Main.Kind) switch
                    {
                        (Kind.File, Kind.Absent) => $"'{path}' was in both trees when the agent was last handed it or folded, and the main tree no longer holds it",
                        (Kind.Absent, _) => $"'{path}' was absent from both trees when the agent was last handed it or folded, and the main tree holds it now",
                        _ => $"'{path}': the main tree changed it after the agent was last handed it or folded, {Lose(look.Agent.Kind == Kind.Absent, "that change")}",
                    } + await UnseenAsync(look).ConfigureAwait(false);

                    // Two changes of one file, where both trees hold one: what a merge of them gives is measured, from what
                    // both held - the bytes the seed records, where it records a file.
                    if (BothHoldAFile(look))
                    {
                        twice.Add((look, why, before.File is { } held ? new TwoChangeAncestor.Shared(held.Digest, held.Executable) : null));
                    }
                    else
                    {
                        refused.Add((path, why));
                    }

                    continue;
                }
            }
            else if (baseBlobs[path] is null && look.Agent.Kind == Kind.Absent)
            {
                refused.Add((path, $"the agent deleted '{path}', which its base {at} does not hold, so nothing proves removing it from the main tree safe"));
                continue;
            }
            else if (Since.Of(baseBlobs[path], HoldsAt(main, look), mainMoved.Contains(path)) is { } since)
            {
                // What the main tree did there since the agent's base is weighed below, with how it came to.
                sinceBase.Add((look, since));
                continue;
            }

            mainContent[path] = look.Main.File?.Digest;

            if (look.Agent.Kind == Kind.Absent)
            {
                deleted.Add(path);
            }
            else
            {
                written.Add(path);
                agentContent[path] = look.Agent.File;
            }
        }

        // What a refusal adds of a file git was told not to look at in the main tree, which holds a change there all the same.
        async Task<string> UnseenAsync(Look look)
        {
            if (await answers.MarksOfAsync(look.Path).ConfigureAwait(false) is not { } marks)
            {
                return string.Empty;
            }

            unseen.Add(look.Path);

            return Unseen(marks, mergeable: BothHoldAFile(look) && policy.RuleFor(look.Path) is TwoChangeRule.Text or TwoChangeRule.Refused, policy.ByRun);
        }

        // How the main tree came to hold otherwise than the agent's base at a path it shares nothing for - changed it, made it,
        // made a directory of it, or removed it - because the two are reconciled differently: a commit once a sibling's fold
        // was committed, an edit while it is not, and both where a commit moved it and an edit moved it again.
        if (sinceBase.Count > 0)
        {
            // What the base held there is also what a merge is measured from: a link, which is no file to merge, and whether
            // it could be run, never read where the platform keeps no such bit.
            var came = await CameAsync(answers, [.. sinceBase.Select(since => (since.Look.Path, since.Change.Now))]).ConfigureAwait(false);

            foreach (var (look, change) in sinceBase)
            {
                var path = look.Path;
                var entry = came[path].Based;
                var why = change.Said(path, at, came[path], agentRemoved: look.Agent.Kind == Kind.Absent)
                    + await UnseenAsync(look).ConfigureAwait(false);

                switch (change)
                {
                    // Both trees made it: nothing either held says what a merge would start from.
                    case Since.Made:
                        twice.Add((look, why, null));
                        break;
                    case Since.OfABaseFile { BaseBlob: var baseBlob } when BothHoldAFile(look):
                        twice.Add((look, why, new TwoChangeAncestor.Committed(baseBlob, Bit(entry), entry is { IsLink: true })));
                        break;
                    case Since.OfABaseFile:
                        refused.Add((path, why));
                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(sinceBase), change, "Not something the main tree did since the agent's base.");
                }
            }
        }

        // Every path both trees changed is weighed in full before anything is written, asked for or not.
        var weighed = new List<(TwoChangeOffer Offer, string Why, IReadOnlyList<MergeTarget> Into)>();

        foreach (var (look, why, ancestor) in twice.OrderBy(two => two.Look.Path, StringComparer.Ordinal))
        {
            var path = look.Path;

            // A change git was told not to look at goes to the agent only where a person names the path: no step of a run has
            // it merged, and the arm registry, merged unasked, is not merged with one.
            if (changes is null || (unseen.Contains(path) && (policy.ByRun || policy.RuleFor(path) == TwoChangeRule.Arms)))
            {
                refused.Add((path, why));
                continue;
            }

            var offer = await changes.OfferAsync(
                policy,
                new TwoChangeAsk(
                    path,
                    ancestor,

                    // Neither tree's copy is a link, nor reached through one: a fold refuses such a path whole, above.
                    new TwoChangeSide(new GitContent.File(Path.Combine(main, path)), look.Main.File!.Value.Executable, Link: false),
                    new TwoChangeSide(new GitContent.File(Path.Combine(worktree, path)), look.Agent.File!.Value.Executable, Link: false),
                    main),
                cancellationToken).ConfigureAwait(false);

            weighed.Add((offer, why, [new MergeTarget(Path.Combine(main, path), MainTreeName, look.Main.File!.Value, main), new MergeTarget(Path.Combine(worktree, path), AgentTreeName, look.Agent.File!.Value, worktree)]));
        }

        // The arm registry merged by arm is judged as a registry of the main tree as the fold leaves it: what it removes
        // gone, and what it writes and merges there - each read only where the registry cites it.
        if (changes is not null)
        {
            await JudgeAsync(changes, policy, weighed, main, FoldWriter, () => TreeAfter.Copied(_fileSystem, worktree, deleted, written, []), cancellationToken).ConfigureAwait(false);
        }

        // A merge that is clean and was asked for - or the arm registry's, which reads as one - is taken, and any other ends
        // the path's refusal with what a merge of it gives.
        var merged = new List<MergedPath>();
        var shown = new List<string>();
        var mergeableUnasked = new List<string>();
        var conflicting = new List<string>();

        foreach (var (offer, why, into) in weighed)
        {
            var path = offer.Path;

            if (TwoChanges.Taken(policy, offer))
            {
                merged.Add(offer.Into(into));
                mainContent[path] = into[0].Weighed.Digest;
                agentContent[path] = into[1].Weighed;
                continue;
            }

            refused.Add((path, offer.After(why)));

            // The lines of a conflict are the change itself, and a fold's answer is read by agents too.
            shown.AddRange(unseen.Contains(path) && offer.Shown.Count > 0
                ? [$"conflicts of '{path}' are not shown: the main tree's side is a change git was told not to look at. Compare the two trees' copies by hand."]
                : offer.Shown);

            if (offer.IsClean)
            {
                mergeableUnasked.Add(path);
            }
            else if (offer.Conflicts)
            {
                conflicting.Add(path);
            }
        }

        // What the agent's files are written over in the main tree is only what the same fold removes: a file where one of
        // them needs a directory, or files in a directory where one of them stands in its place, the fold does not remove.
        var ways = InTheWay(main, [.. written.Select(path => (path, true))], deleted.ToHashSet(StringComparer.Ordinal));

        // Each file of the main tree's in the way is weighed against the agent's base as any path is (Since.Of) - made where
        // the base holds no file there, changed where it holds one the main tree moved from, and neither where the main tree
        // holds the base's - and said as it came to be.
        var inTheWay = ways.Count > 0
            ? await CameAsync(answers, [.. ways.Select(way => (way.Own, Holds.File))]).ConfigureAwait(false)
            : new Dictionary<string, Came>(StringComparer.Ordinal);
        var movedInTheWay = inTheWay.Values.Any(came => came.Based is { IsBlob: true })
            ? await answers.MovedFromBaseAsync().ConfigureAwait(false)
            : new HashSet<string>(StringComparer.Ordinal);

        Since? SinceInTheWay(string own)
            => Since.Of(inTheWay[own].Based is { IsBlob: true } based ? based.ObjectId : null, Holds.File, movedInTheWay.Contains(own));

        foreach (var way in ways.Where(way => !way.Below).DistinctBy(way => way.Written))
        {
            refused.Add((way.Written, $"'{way.Written}' needs a directory at '{way.Own}', where the main tree holds a file the fold does not remove"
                + (SinceInTheWay(way.Own) is { } since ? $", {since.Short($"since the agent's base {at}", inTheWay[way.Own])}" : string.Empty)));
        }

        foreach (var file in ways.Where(way => way.Below).GroupBy(way => way.Written, StringComparer.Ordinal))
        {
            // The agent's base is named once, by the first file said to have come to be since it, and the rest since then.
            var named = false;
            var listed = new List<string>();

            foreach (var way in file)
            {
                if (SinceInTheWay(way.Own) is not { } since)
                {
                    listed.Add(way.Own);
                    continue;
                }

                var came = inTheWay[way.Own];
                listed.Add($"{way.Own} ({since.Short(named ? "since then" : $"since the agent's base {at}", came)})");
                named |= !came.Ignored;
            }

            refused.Add((file.Key, $"'{file.Key}': the main tree holds a directory there with files the fold does not remove - "
                + $"{Names.All(listed)} - which writing it would remove"));
        }

        // What is settled by hand is sorted as any hand-over sorts what the main tree holds, and is handed over nothing of
        // the agent's own; a directory git will not look into is left out, as one reached through a link is.
        var sorted = await ClassifyAsync(main, settling, uncommitted: null, cancellationToken).ConfigureAwait(false);
        var handed = sorted with { Directories = [], Links = [] };
        leftOut.AddRange(sorted.Directories.Select(directory => new SettledOut(directory, MainDirectory)));

        var inTheWayOfHanding = WaysOfHanding(worktree, handed);

        foreach (var way in inTheWayOfHanding.Where(way => !way.Below).DistinctBy(way => way.Written))
        {
            refused.Add((way.Written, $"{FoldAllowances.SettledOption} '{way.Written}': handing the agent the main tree's copy needs a directory at '{way.Own}', "
                + "where the agent holds a file or a link of its own"));
        }

        foreach (var file in inTheWayOfHanding.Where(way => way.Below).GroupBy(way => way.Written, StringComparer.Ordinal))
        {
            refused.Add((file.Key, $"{FoldAllowances.SettledOption} '{file.Key}': the agent holds a directory there with files of its own - "
                + $"{Names.All([.. file.Select(way => way.Own)])} - which handing it the main tree's copy would remove"));
        }

        // What the agent is handed is written over what it was weighed as, never over what it holds by now: read again here, a
        // file its session saved since it was weighed would be taken for the one reconciled. A file it renamed in case alone is
        // the one weighed under its own spelling, and a directory it holds there is left out, as every weighing leaves it.
        var weighedAt = looks.ToDictionary(look => look.Path, look => look.Agent.File, StringComparer.Ordinal);

        foreach (var path in handed.Deletions.Concat(handed.Files))
        {
            var file = weighedAt[path] ?? (spellings.TryGetValue(path, out var spelled) ? weighedAt.GetValueOrDefault(spelled.Agent) : null);

            if (file is not null || KindIn(worktree, path) != PathKind.Directory)
            {
                agentContent[path] = file;
            }
        }

        foreach (var stray in settledPaths.Where(path => !candidates.Contains(path, StringComparer.Ordinal)).Order(StringComparer.Ordinal))
        {
            refused.Add((stray, $"--settled '{stray}' names no path this fold weighs, so it settles nothing: check its spelling"));
        }

        // A path named to be merged that the fold weighs and has nothing to merge at is let stand, so the command line of a
        // fold that stopped part way runs again; one it does not weigh is the misspelling it most likely is.
        foreach (var stray in policy.NamedAsText().Where(path => !candidates.Contains(path, StringComparer.Ordinal)))
        {
            refused.Add((stray, $"{FoldAllowances.MergeOption} '{stray}' names no path this fold weighs, so it merges nothing: check its spelling"));
        }

        refused.AddRange(policy.NamedNeverMerged());

        var given = handed.Deletions.Concat(handed.Files).Concat(merged.Select(merge => merge.Path)).Where(unseen.Contains).ToHashSet(StringComparer.Ordinal);

        return new FoldPlan
        {
            Floored = [.. floored],
            Written = written,
            Deleted = deleted,
            Inherited = inherited,
            AlreadyIn = alreadyIn,
            Handed = handed,
            LeftOut = [.. leftOut.OrderBy(path => path.Path, StringComparer.Ordinal)],
            Merged = merged,
            Refusals = [.. refused.OrderBy(refusal => refusal.Path, StringComparer.Ordinal).Select(refusal => refusal.Why)],
            Shown = shown,
            Marked = [.. given.Order(StringComparer.Ordinal)],
            Withheld = [.. unseen.Where(path => !given.Contains(path)).Order(StringComparer.Ordinal)],
            Mergeable = mergeableUnasked,
            Conflicting = conflicting,
            Seeded = seed.Weighed.ToHashSet(StringComparer.Ordinal),
            OtherNames = weighedAs
                .Where(name => name.Key != name.Value)
                .GroupBy(name => name.Value, name => name.Key, StringComparer.Ordinal)
                .ToDictionary(names => names.Key, IReadOnlyList<string> (names) => [.. names], StringComparer.Ordinal),
            AgentContent = agentContent,
            MainContent = mainContent,
            Own = own,
        };
    }

    /// <summary>
    /// Whether the agent shares a path, as <paramref name="baseline"/> says, and still holds it as both trees held it: work
    /// it was handed, or folded, and left as it was - never its own, whatever the main tree did there since. The one rule of
    /// what is not its work, which a fold leaves out and <see cref="FoldPlan.Own"/> is told without.
    /// </summary>
    /// <param name="baseline">What both held when the agent was last handed it or folded; null where it shares nothing there.</param>
    /// <param name="agent">What its worktree holds there.</param>
    private static bool AsShared(Side? baseline, Side agent) => baseline is { } kept && agent == kept;

    /// <summary>
    /// Why what the agent's base holds at a path is no side of a change there, to follow the path: it is a submodule's, or a
    /// file spelt otherwise. Null where it is one, and where the base holds no file there - a directory, however it is
    /// spelt, holds none at its own path, each of its files a path of its own.
    /// </summary>
    /// <param name="based">The base's entry, with how it is spelt there; null where it holds none.</param>
    /// <param name="path">The path, as the agent spells it.</param>
    /// <param name="baseCommit">The base.</param>
    private static string? NoSide((GitEntry Entry, string Spelling)? based, string path, string baseCommit)
        => based is not { } held ? null
            : held.Entry.IsSubmodule ? $"the agent's base {OrchestrationReports.Base(baseCommit)} holds a submodule there"
            : held.Entry.IsBlob && held.Spelling != path
                ? $"the agent's base {OrchestrationReports.Base(baseCommit)} holds it as '{held.Spelling}', which the main tree finds by either name"
            : null;

    /// <summary>
    /// What the agent changed itself among <paramref name="looks"/> - paths a link is at, or on the way to, in either tree -
    /// by its path: told from its own worktree, whatever the main tree holds there. A link the agent holds there is its side
    /// as the link, never what it leads to, and a file there is its side as any is; a path its worktree reaches through a
    /// link, or that is not read, has none. One it still holds as both trees held it (<see cref="AsShared"/>) is left out.
    /// </summary>
    /// <param name="looks">What was found at each path.</param>
    /// <param name="roots">Both trees' roots.</param>
    /// <param name="baseCommit">The commit the agent's worktree was made from.</param>
    /// <param name="spellings">How each tree spells a file the agent renamed in case alone, by its paths.</param>
    /// <param name="shared">What the agent shares with the main tree.</param>
    /// <param name="answers">What git answers of the main tree in this measuring.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    private async Task<IReadOnlyDictionary<string, AgentOwnPath>> OwnLinkedAsync(
        IReadOnlyList<Look> looks,
        Roots roots,
        string baseCommit,
        IReadOnlyDictionary<string, Spellings> spellings,
        Baselines shared,
        MainTreeAnswers answers,
        CancellationToken cancellationToken)
    {
        var own = new Dictionary<string, AgentOwnPath>(StringComparer.Ordinal);
        var read = new List<(Look Look, Alone Agent, string Untold)>();

        foreach (var look in looks)
        {
            var untold = $"it is reached through a symbolic link or junction in {look.Link}";

            if (spellings.ContainsKey(look.Path) || await AloneAsync(roots.Agent, look.Path, cancellationToken).ConfigureAwait(false) is not { Side.Kind: not Kind.Directory } agent)
            {
                own[look.Path] = AgentOwnPath.NotRead(look.Path, untold);
            }
            else if (agent.Link is not null || !AsShared(shared.Of(look.Path), agent.Side))
            {
                read.Add((look, agent, untold));
            }
        }

        var unshared = read.Select(one => one.Look.Path).Where(path => shared.Of(path) is null).ToList();
        var atBase = await answers.BaseAsync(unshared).ConfigureAwait(false);
        IReadOnlySet<string> mainMoved = unshared.Count > 0
            ? await answers.MovedFromBaseAsync().ConfigureAwait(false)
            : new HashSet<string>(StringComparer.Ordinal);

        foreach (var (look, agent, untold) in read)
        {
            var path = look.Path;
            var baseline = shared.Of(path);
            (GitEntry Entry, string Spelling)? based = atBase.TryGetValue(path, out var found) ? found : null;

            if (NoSide(based, path, baseCommit) is { } none)
            {
                own[path] = AgentOwnPath.NotRead(path, none);
                continue;
            }

            // A link in the main tree, and what is not read there, is something it holds that nothing is known to share.
            var main = await AloneAsync(roots.Main, path, cancellationToken).ConfigureAwait(false);
            var moved = baseline is { } kept
                ? main is not { Link: null } || main.Side != kept
                : Since.Of(
                    based?.Entry is { IsBlob: true } blob ? blob.ObjectId : null,
                    main is { Link: null, Side.Kind: not Kind.File } ? Holds.Nothing : Holds.File,
                    mainMoved.Contains(path)) is not null;

            own[path] = new AgentOwnPath(path, AncestorOf(baseline, based?.Entry), agent.Side.File) { Link = agent.Link, MainMoved = moved, Untold = untold };
        }

        return own;
    }

    /// <summary>
    /// What the tree at <paramref name="root"/> holds at <paramref name="path"/>, whatever the other tree holds there, a link
    /// as the link and never as what it leads to; null where it is reached through a link above it, or is not read.
    /// </summary>
    /// <param name="root">The tree.</param>
    /// <param name="path">The path, relative to the tree.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    private async Task<Alone?> AloneAsync(string root, string path, CancellationToken cancellationToken)
    {
        var place = Path.Combine(root, path);

        try
        {
            if (UnfollowedFiles.LinkOnTheWay(_fileSystem, root, place, itself: false) is not null)
            {
                return null;
            }

            if (_fileSystem.SymbolicLinkTarget(place) is not { } target)
            {
                return new Alone(await SideAsync(root, place, cancellationToken).ConfigureAwait(false), null);
            }

            // A target that is no UTF-8 was not read as it is.
            return target.Contains('\ufffd', StringComparison.Ordinal) ? null : new Alone(default, target);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    /// <summary>
    /// What both trees held at a path: what <paramref name="baseline"/> says they share there, or where they share nothing
    /// the file <paramref name="based"/> holds; null where neither held a file.
    /// </summary>
    /// <param name="baseline">What both held when the agent was last handed it or folded; null where it shares nothing there.</param>
    /// <param name="based">The agent's base's entry there; null where it holds none.</param>
    private TwoChangeAncestor? AncestorOf(Side? baseline, GitEntry? based)
        => baseline is { } shared ? shared.File is { } held ? new TwoChangeAncestor.Shared(held.Digest, held.Executable) : null
            : based is { IsBlob: true } entry ? new TwoChangeAncestor.Committed(entry.ObjectId, Bit(entry), entry.IsLink)
            : null;

    /// <summary>
    /// Judges the arm registry merged by arm among <paramref name="weighed"/>, where it is, as a registry of
    /// <paramref name="tree"/> as the command leaves it - changed as <paramref name="changed"/> says, with every merge that
    /// would be taken written there, the registry's own among them - and puts the judged offer in its place.
    /// </summary>
    /// <param name="changes">Judges it.</param>
    /// <param name="policy">What decides which merges are taken.</param>
    /// <param name="weighed">Every path both trees changed, with what a merge of it gives.</param>
    /// <param name="tree">The tree the merged registry is written into.</param>
    /// <param name="writer">What writes it, as a refusal names it.</param>
    /// <param name="changed">What the command changes in that tree besides the merges it writes there: they follow, each read only where asked.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    private static async Task JudgeAsync(
        TwoChanges changes,
        TwoChangePolicy policy,
        List<(TwoChangeOffer Offer, string Why, IReadOnlyList<MergeTarget> Into)> weighed,
        string tree,
        string writer,
        Func<IEnumerable<(string Path, Func<CancellationToken, Task<byte[]>>? Read)>> changed,
        CancellationToken cancellationToken)
    {
        if (weighed.FindIndex(one => one.Offer.Registry is not null) is var at && at < 0)
        {
            return;
        }

        // The merges after every other change, as a write makes them: each merged path read as its tree would hold it.
        var merges = weighed.Where(one => TwoChanges.Taken(policy, one.Offer)).Select(one => (one.Offer.Path, (Func<CancellationToken, Task<byte[]>>?)changes.Reader(one.Offer))).ToList();

        weighed[at] = weighed[at] with
        {
            Offer = await changes.JudgedAsync(policy, weighed[at].Offer, tree, writer, [.. changed(), .. merges], cancellationToken).ConfigureAwait(false),
        };
    }

    /// <summary>
    /// Writes a measured fold into <paramref name="main"/>: each deleted path removed, with the directories that leaves
    /// empty up to - never including - the main tree's root, then each written path copied and proved, so a file the agent
    /// turned into a directory, or a directory it turned into a file, makes room for what replaced it; then each merged
    /// path's bytes written into both trees, the main tree's first, once both copies are asked to be what was weighed;
    /// then, last, what the main tree holds at each path settled by hand handed to the agent, as any hand-over hands it.
    /// Never cancelled part way. Only what was measured is written or removed: an agent's file that changed since, or a
    /// main-tree file that did - one about to be written over or removed - stops it there, with what it did so far said.
    /// A place the walk cannot see past met on the way stops it there as well, kept with what it did so far: raised from
    /// here, it would end the command naming the place with none of what is already in the main tree said or recorded.
    /// </summary>
    /// <param name="main">The main checkout's root.</param>
    /// <param name="worktree">The agent's worktree.</param>
    /// <param name="plan">A plan with no refusal.</param>
    /// <param name="wrote">
    /// Told each path the main tree was made to hold otherwise, once it does, with the SHA-256 of what it holds there, or
    /// null where its file was removed; a merged path once both trees hold the merge. Null where nothing is to be told.
    /// </param>
    /// <param name="merging">
    /// Told each path to be merged, before either tree is written, with the SHA-256 of what the merge gives; a file failure it
    /// raises stops the fold there, that merge not made. Null where nothing is to be told.
    /// </param>
    public async Task<FoldApplied> ApplyAsync(string main, string worktree, FoldPlan plan, Action<string, string?>? wrote = null, Action<string, string>? merging = null)
    {
        ArgumentNullException.ThrowIfNull(plan);

        if (plan.Refusals.Count > 0)
        {
            throw new InvalidOperationException("A fold with refusals is never applied.");
        }

        var written = new List<string>();
        var deleted = new List<string>();
        var merged = new List<string>();
        var handed = new List<HandedPath>();

        try
        {
            foreach (var path in plan.Deleted)
            {
                var file = Path.Combine(main, path);
                await RequireMeasuredAsync(file, path, plan.MainContent[path], MainTreeName, "removed").ConfigureAwait(false);
                RequireTheTreesOwn(main, path);
                UnfollowedFiles.Delete(_fileSystem, main, file);
                deleted.Add(path);
                wrote?.Invoke(path, null);
                _fileSystem.RemoveEmptiedDirectories(main, Path.GetDirectoryName(file));
            }

            foreach (var path in plan.Written)
            {
                var destination = Path.Combine(main, path);
                await RequireMeasuredAsync(destination, path, plan.MainContent[path], MainTreeName, "written over").ConfigureAwait(false);
                RequireTheTreesOwn(main, path);
                var copied = await VerifiedFileCopy.CopyUnfollowedAsync(_fileSystem, worktree, Path.Combine(worktree, path), main, destination, HeldBaseline.Of(plan.MainContent[path]), plan.AgentContent[path]?.Digest, CancellationToken.None).ConfigureAwait(false);
                written.Add(path);
                wrote?.Invoke(path, copied.Content);
            }

            foreach (var merge in plan.Merged)
            {
                merging?.Invoke(merge.Path, merge.Digest);

                // The main tree first, and recorded only once both hold it: stopped between the two, a fold run again merges
                // what the main tree then holds with the agent's copy, and comes to the same bytes.
                await WriteMergeAsync(merge).ConfigureAwait(false);
                merged.Add(merge.Path);
                wrote?.Invoke(merge.Path, merge.Digest);
            }

            // Last, what was settled by hand: the main tree's copy handed to the agent as any hand-over hands it, over only
            // what was weighed in the agent's worktree.
            await HandEachAsync(
                main,
                worktree,
                plan.Handed,
                plan.AgentContent,
                (path, digest) =>
                {
                    handed.Add(new HandedPath(path, digest));
                    return Task.CompletedTask;
                },
                CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
        {
            return new FoldApplied(written, deleted, merged, handed, ex);
        }

        return new FoldApplied(written, deleted, merged, handed, null);
    }

    /// <summary>
    /// Writes a merge over every copy it names, in order, each asked first to be what was weighed - its content and its bit:
    /// the merge is of the files that were weighed, and one written over a file changed since would lose what nobody merged.
    /// Every copy is asked before any is written. A copy that holds what the merge gives already is not written again.
    /// Never cancelled part way, and the one way a fold and a move of an agent's base write a merge.
    /// </summary>
    /// <param name="merge">The merge, and the copies it is written over.</param>
    /// <exception cref="IOException">A copy is not what was weighed, or could not be written; what was written before it stays.</exception>
    public async Task WriteMergeAsync(MergedPath merge)
    {
        ArgumentNullException.ThrowIfNull(merge);

        foreach (var into in merge.Into)
        {
            await RequireWeighedAsync(into.File, merge.Path, into.Weighed, into.Tree, "written over").ConfigureAwait(false);

            if (into.Tree == MainTreeName)
            {
                RequireTheTreesOwn(into.Root, merge.Path);
            }
        }

        foreach (var into in merge.Into)
        {
            await WriteMergedAsync(into, merge).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Writes a merged path's bytes to one tree's copy of it, with the bit the merge gave it, unless the file is that
    /// already: a tree that holds what the merge gives is not written again. A merge of text is its blob checked out by
    /// git into a directory of its own and copied from there, required to be what was weighed - so a file of any size
    /// never passes through memory - and a merge by arm the bytes in hand. Written relative to the file's directory held
    /// from the tree's root, so no link put on its way leads the merge elsewhere.
    /// </summary>
    /// <param name="into">One tree's copy of the path.</param>
    /// <param name="merge">The merge.</param>
    /// <exception cref="IOException">The copy could not be written, or git could not check the merge out as it did when it was weighed.</exception>
    private async Task WriteMergedAsync(MergeTarget into, MergedPath merge)
    {
        if (await IdentityAsync(into.Root, into.File, CancellationToken.None).ConfigureAwait(false) == new FileIdentity(merge.Digest, merge.Executable))
        {
            return;
        }

        switch (merge.Merged.Content)
        {
            case GitContent.Bytes bytes:
                await VerifiedFileCopy.WriteUnfollowedAsync(_fileSystem, bytes.Content, into.Root, into.File, HeldBaseline.Of(into.Weighed.Digest), merge.Executable, CancellationToken.None).ConfigureAwait(false);
                break;

            case GitContent.Blob blob:
                try
                {
                    await _gitClient.CheckedOutAsync(
                            merge.Merged.Tree,
                            merge.Path,
                            blob.Id,
                            merge.Executable,
                            file => VerifiedFileCopy.CopyUnfollowedAsync(_fileSystem, Path.GetDirectoryName(file)!, file, into.Root, into.File, HeldBaseline.Of(into.Weighed.Digest), merge.Digest, CancellationToken.None),
                            CancellationToken.None)
                        .ConfigureAwait(false);
                }
                catch (HarnessException ex) when (HarnessExit.Failed(ex.ExitCode))
                {
                    throw new IOException($"'{into.File}' was not written: git could not check the merge of '{merge.Path}' out as it did when it was weighed - {ReportText.Sentence(ex.Message)}", ex);
                }

                break;

            case var other:
                throw new System.Diagnostics.UnreachableException($"A merge is held as a blob or as bytes, and {other.GetType().Name} is neither.");
        }
    }

    /// <summary>
    /// Records in <paramref name="ledger"/> what the agent shares once a fold is applied, as far as it went: each path it
    /// wrote, and each the main tree already held as the agent does, shared as the file both trees now hold, each with the
    /// bit it was measured with - or as absent from both - each it merged as the merged bytes both now hold, with the bit
    /// they were written with, each it removed as absent from both, and each settled path it handed as a hand-over records
    /// it - each under every name of the file (<see cref="FoldPlan.OtherNames"/>). A later fold weighs those paths against that, never against the agent's base: a review that sends the agent
    /// back, and the agent putting a path back as it was, is then its change to fold like any other.
    /// </summary>
    /// <param name="ledger">What the agent shares with the main tree, to add them to.</param>
    /// <param name="plan">The fold measured.</param>
    /// <param name="applied">What applying it did.</param>
    /// <param name="main">The main checkout's root, whose copies - the fold's own writes among them - the shared bytes are kept from.</param>
    /// <param name="worktree">The agent's worktree, whose copies say which files could be run.</param>
    public async Task FoldedAsync(SharedLedger ledger, FoldPlan plan, FoldApplied applied, string main, string worktree)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(applied);

        IEnumerable<string> Names(string path) => plan.OtherNames.GetValueOrDefault(path, []).Prepend(path);

        foreach (var path in applied.Written.Concat(plan.AlreadyIn))
        {
            foreach (var name in Names(path))
            {
                if (plan.AgentContent[path] is { } identity)
                {
                    await ledger.FileAsync(name, identity.Digest, identity.Executable, main).ConfigureAwait(false);
                }
                else
                {
                    ledger.Absent(name);
                }
            }
        }

        foreach (var merge in plan.Merged.Where(merge => applied.Merged.Contains(merge.Path, StringComparer.Ordinal)))
        {
            foreach (var name in Names(merge.Path))
            {
                await ledger.FileAsync(name, merge.Digest, merge.Executable, main).ConfigureAwait(false);
            }
        }

        foreach (var name in applied.Deleted.SelectMany(Names))
        {
            ledger.Absent(name);
        }

        foreach (var handed in applied.Handed)
        {
            foreach (var name in Names(handed.Path))
            {
                await HandedAsync(ledger, worktree, handed with { Path = name }).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// What the worktree holds at every path a fold of it weighs and every one of <paramref name="also"/>: each file's
    /// digest, or null where it holds none. What closing an agent records, and what finishing its deletion compares the
    /// worktree with - never the main tree, which later agents go on changing.
    /// </summary>
    /// <param name="worktree">The agent's worktree, which must be its own registered worktree.</param>
    /// <param name="seed">What it shares with the main tree, where it was ever seeded.</param>
    /// <param name="also">The paths to weigh besides.</param>
    /// <param name="floor">The paths never moved between trees.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="IOException">A path could not be looked at: never read as holding no file.</exception>
    public async Task<Dictionary<string, string?>> HeldAsync(
        string worktree,
        SeedRecord? seed,
        IEnumerable<string> also,
        IReadOnlyList<string> floor,
        CancellationToken cancellationToken)
    {
        var held = new SortedDictionary<string, string?>(StringComparer.Ordinal);
        var weighed = await CandidatesAsync(worktree, seed, floor, "what the agent holds cannot be recorded", cancellationToken).ConfigureAwait(false);

        foreach (var path in weighed.Concat(also.Where(path => !TreeFloor.Covers(floor, path))).Distinct(StringComparer.Ordinal))
        {
            held[path] = await DigestAsync(Path.Combine(worktree, path), cancellationToken).ConfigureAwait(false);
        }

        return new Dictionary<string, string?>(held, StringComparer.Ordinal);
    }

    /// <summary>
    /// The paths the worktree holds now with content its closing did not record: a file whose digest is not the recorded
    /// one, or one where none was recorded. A file gone since is not listed - a removal only deletes, so that is the debris
    /// of one that stopped part way - and nor is a path the main tree ignores, which no fold would write: asked of the main
    /// tree, since a removal that stopped part way can have deleted the worktree's own ignore rules first.
    /// </summary>
    /// <param name="main">The main checkout's root.</param>
    /// <param name="worktree">The agent's worktree, which must be its own registered worktree.</param>
    /// <param name="closing">What closing it recorded.</param>
    /// <param name="seed">What it shared with the main tree, where it was ever seeded.</param>
    /// <param name="floor">The paths never moved between trees.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    public async Task<IReadOnlyList<string>> ChangedSinceAsync(
        string main,
        string worktree,
        AgentClosing closing,
        SeedRecord? seed,
        IReadOnlyList<string> floor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(closing);

        var now = await HeldAsync(worktree, seed, closing.Held.Keys, floor, cancellationToken).ConfigureAwait(false);
        var changed = now
            .Where(pair => pair.Value is not null && (!closing.Held.TryGetValue(pair.Key, out var recorded) || recorded != pair.Value))
            .Select(pair => pair.Key)
            .ToList();

        if (changed.Count == 0)
        {
            return [];
        }

        var ignored = await _gitClient.FindIgnoredAsync(main, changed, cancellationToken).ConfigureAwait(false);
        return [.. changed.Where(path => !ignored.Contains(path))];
    }

    /// <summary>
    /// Every path the work tree at <paramref name="directory"/> changes, off <paramref name="floor"/>, as git names it: an
    /// untracked directory git will not look into - a repository of its own - named as the directory; and none under one of
    /// <paramref name="leftOut"/> (<see cref="IGitClient.ReadStatusAsync(string, IReadOnlyList{string}, CancellationToken)"/>).
    /// Each is one a record can keep: named in UTF-8, and relative to the tree on every platform.
    /// </summary>
    /// <param name="directory">A work tree's root.</param>
    /// <param name="leftOut">Directories in it that are none of its changes, each as this machine spells it.</param>
    /// <param name="floor">The paths never moved between trees.</param>
    /// <param name="consequence">What cannot be done with a path no record can keep, to end a sentence.</param>
    /// <param name="within">Only the paths these cover (<see cref="PathPatterns"/>); every path where null.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    /// <param name="floored">Given each path listed there that <paramref name="floor"/> covers; told to nobody where null.</param>
    /// <exception cref="HarnessException">
    /// git could not read the status, or a path is not named in UTF-8, or is one no record can keep - rooted, or with an
    /// empty, <c>.</c> or <c>..</c> part, on some platform - refused before anything is written.
    /// </exception>
    private async Task<IReadOnlyList<string>> ChangedAsync(
        string directory,
        IReadOnlyList<string> leftOut,
        IReadOnlyList<string> floor,
        string consequence,
        IReadOnlyList<string>? within,
        CancellationToken cancellationToken,
        ISet<string>? floored = null)
    {
        var entries = await _gitClient.ReadStatusAsync(directory, leftOut, cancellationToken).ConfigureAwait(false);
        floored?.UnionWith(entries.SelectMany(entry => entry.Paths).Select(name => name.Text.TrimEnd('/')).Where(path => TreeFloor.Covers(floor, path)));

        return Changed(entries, directory, floor, consequence, within);
    }

    /// <summary>The paths <paramref name="entries"/>, the status of the work tree at <paramref name="directory"/>, change, as <see cref="ChangedAsync"/> names them.</summary>
    private static IReadOnlyList<string> Changed(IReadOnlyList<GitStatusEntry> entries, string directory, IReadOnlyList<string> floor, string consequence, IReadOnlyList<string>? within)
        => [.. Weighed(directory, entries.SelectMany(entry => entry.Paths), floor, within, consequence).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>
    /// Every path the agent's worktree at <paramref name="worktree"/> changes, off <paramref name="floor"/>, as
    /// <see cref="ChangedAsync"/> names them -
    /// less what lies under each copy a host keeps in it, found by the one walk of that family
    /// (<see cref="LocalSyncTransport.HostCopiesIn"/>), ignored by git or not: a copy of another's tree, which its family
    /// removes with the worktree, is no work of the agent's, and nothing of it is ever folded - and with each file changed there that git was told not to look at, which no status lists
    /// (<see cref="TreeGit.ListMarkedChangedAsync"/>): it is the agent's work as any other. The one read of what an agent
    /// changed, for every reader of it.
    /// </summary>
    /// <param name="worktree">The agent's worktree.</param>
    /// <param name="floor">The paths never moved between trees.</param>
    /// <param name="consequence">What cannot be done with a path no record can keep, to end a sentence.</param>
    /// <param name="cancellationToken">Stops the walk and the question.</param>
    /// <param name="floored">Given each path its status lists that <paramref name="floor"/> covers; told to nobody where null.</param>
    /// <exception cref="HarnessException">
    /// A directory of the worktree could not be looked in, or a volume is mounted on one (<see cref="HarnessExit.FileFailed"/>);
    /// or git could not read the status, or a path is not named in UTF-8, or is one no record can keep.
    /// </exception>
    public async Task<IReadOnlyList<string>> AgentChangedAsync(string worktree, IReadOnlyList<string> floor, string consequence, CancellationToken cancellationToken, ISet<string>? floored = null)
    {
        var listed = await ChangedAsync(worktree, _local.HostCopiesIn(worktree, cancellationToken), floor, consequence, within: null, cancellationToken, floored).ConfigureAwait(false);
        var marked = await _gitClient.ListMarkedChangedAsync(worktree, cancellationToken).ConfigureAwait(false);

        return marked.Count == 0 ? listed : [.. listed.Concat(Weighed(worktree, marked, floor, within: null, consequence)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// The paths <paramref name="names"/> name that are weighed - off <paramref name="floor"/>, and under
    /// <paramref name="within"/> where it is given - each one a record can keep: a name that is not UTF-8, or no record can
    /// keep, is refused, never passed over.
    /// </summary>
    /// <param name="directory">The work tree they are in.</param>
    /// <param name="names">The names, as git holds them; a directory's with its trailing slash.</param>
    /// <param name="floor">The paths never moved between trees.</param>
    /// <param name="within">Only the paths these cover; every path where null.</param>
    /// <param name="consequence">What cannot be done with a path no record can keep, to end a sentence.</param>
    private static IEnumerable<string> Weighed(string directory, IEnumerable<GitName> names, IReadOnlyList<string> floor, IReadOnlyList<string>? within, string consequence)
    {
        foreach (var name in names)
        {
            var path = name.Text.TrimEnd('/');

            if (!Covered(path, floor, within))
            {
                continue;
            }

            if (!name.IsUtf8)
            {
                throw name.Unreadable(consequence);
            }

            RequireKeepable(directory, path, consequence);

            yield return path;
        }
    }

    /// <summary>Whether <paramref name="path"/> is weighed: off <paramref name="floor"/>, and under <paramref name="within"/> where it is given.</summary>
    private static bool Covered(string path, IReadOnlyList<string> floor, IReadOnlyList<string>? within)
        => !TreeFloor.Covers(floor, path) && (within is null || PathPatterns.Matches(within, path));

    /// <summary>
    /// Refuses <paramref name="path"/>, which the tree at <paramref name="directory"/> changes, where no record of an agent
    /// can keep it: rooted, or with an empty, <c>.</c> or <c>..</c> part, on some platform.
    /// </summary>
    /// <param name="directory">A work tree's root.</param>
    /// <param name="path">A path it changes, as git names it.</param>
    /// <param name="consequence">What cannot be done with a path no record can keep, to end a sentence.</param>
    private static void RequireKeepable(string directory, string path, string consequence)
    {
        if (OrchestrationRules.RelativePathProblem(path, $"'{ReportText.Printable(directory)}' changes a path that") is { } problem)
        {
            throw new HarnessException(
                HarnessExit.Refused,
                $"{problem}, and no record of an agent can keep a path another platform would read as somewhere else, so {consequence}. "
                + "Rename or remove it first. Nothing was written.");
        }
    }

    /// <summary>
    /// What the main tree's uncommitted state under <paramref name="within"/> - all of it where null - hands an agent, off
    /// the floor and off every copy a host keeps in it (<see cref="MainChangedAsync"/>): each changed file, each deletion, and
    /// each untracked directory git will not look into, named and not handed. Every path is checked before any is copied, so
    /// a hand-over refused is refused before anything is written.
    /// </summary>
    /// <param name="main">The main checkout's root.</param>
    /// <param name="floor">The paths never moved between trees.</param>
    /// <param name="within">Only the paths these cover; every path where null.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    /// <exception cref="HarnessException">
    /// A path is a symbolic link, which is never handed over as the file it leads to, or is one no record can keep
    /// (<see cref="HarnessExit.Refused"/>); or a directory of the main checkout off the floor could not be looked in
    /// (<see cref="MainChangedAsync"/>).
    /// </exception>
    public async Task<Handable> HandableAsync(string main, IReadOnlyList<string> floor, IReadOnlyList<string>? within, CancellationToken cancellationToken)
        => (await UncommittedAsync(main, floor, within, atHead: null, cancellationToken).ConfigureAwait(false))!;

    /// <summary>
    /// <see cref="HandableAsync(string, IReadOnlyList{string}, IReadOnlyList{string}?, CancellationToken)"/> of the whole main tree where its HEAD is
    /// <paramref name="head"/>, told by the status it is weighed by; null where HEAD is another commit, or none, for then what is uncommitted is not all it holds
    /// otherwise.
    /// </summary>
    /// <param name="main">The main checkout's root.</param>
    /// <param name="floor">The paths never moved between trees.</param>
    /// <param name="head">The commit.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    public Task<Handable?> HandableAtAsync(string main, IReadOnlyList<string> floor, string head, CancellationToken cancellationToken) => UncommittedAsync(main, floor, within: null, head, cancellationToken);

    private async Task<Handable?> UncommittedAsync(string main, IReadOnlyList<string> floor, IReadOnlyList<string>? within, string? atHead, CancellationToken cancellationToken)
    {
        var (changed, mounts, head) = await MainChangedAsync(main, floor, within, withHead: atHead is not null, cancellationToken).ConfigureAwait(false);

        if (atHead is not null && head != atHead)
        {
            return null;
        }

        var (handed, marked) = await UnmarkedAsync(main, changed, cancellationToken).ConfigureAwait(false);

        return await ClassifyAsync(main, handed, uncommitted: null, cancellationToken).ConfigureAwait(false) with { Passed = mounts, Marked = marked };
    }

    /// <summary>
    /// The main tree's uncommitted state, as <see cref="ChangedAsync"/> names it off <paramref name="floor"/> and under
    /// <paramref name="within"/> - less what lies under each copy a host keeps in the main checkout off the floor, found by
    /// the one walk of that family (<see cref="LocalSyncTransport.HostCopiesInOff"/>),
    /// ignored by git or not: a copy of another's tree is no work of the main tree's, and nothing of it is ever handed to an
    /// agent, nor named as not handed - and less what lies on a volume mounted there, which that walk passed over: each is
    /// answered, for every other list a hand-over is made from to leave out what lies on one too. The one read of it, for
    /// every hand-over, told with the commit HEAD named as it was read where <paramref name="withHead"/> asks for it.
    /// </summary>
    /// <param name="main">The main checkout's root.</param>
    /// <param name="floor">The paths never moved between trees.</param>
    /// <param name="within">Only the paths these cover; every path where null.</param>
    /// <param name="withHead">Whether HEAD is told too, of the same git; a HEAD nobody asked for is never why the changes are not told.</param>
    /// <param name="cancellationToken">Stops the walk and the question.</param>
    /// <exception cref="HarnessException">
    /// A directory of the main checkout off the floor could not be looked in, which is named - a volume mounted in it is
    /// passed over as a link is (<see cref="LocalSyncTransport.HostCopiesInOff"/>); or as <see cref="ChangedAsync"/> says.
    /// </exception>
    private async Task<(IReadOnlyList<string> Paths, MountsPassed Mounts, string? Head)> MainChangedAsync(string main, IReadOnlyList<string> floor, IReadOnlyList<string>? within, bool withHead, CancellationToken cancellationToken)
    {
        var (claimed, mounts) = _local.HostCopiesInOff(main, floor, cancellationToken);
        IReadOnlyList<string> leftOut = [.. claimed, .. mounts.Mounts.Select(mount => Path.Combine(main, mount))];
        var (entries, head) = withHead
            ? await _gitClient.ReadStatusAtHeadAsync(main, leftOut, cancellationToken).ConfigureAwait(false)
            : new GitStatusAtHead(await _gitClient.ReadStatusAsync(main, leftOut, cancellationToken).ConfigureAwait(false), Head: null);
        var changed = Changed(entries, main, floor, HandingConsequence, within);

        // git leaves out the name as the disk spells it, byte for byte; here goes what it keeps under another spelling of it.
        return ([.. changed.Where(path => mounts.Holding(path) is null)], mounts, head);
    }

    /// <summary>
    /// What the main tree under <paramref name="within"/> - all of it where null - holds differently from what the agent
    /// shares with it, off the floor and off every copy a host keeps in it (<see cref="MainChangedAsync"/>): each path whose main-tree copy is not what the agent's seed records both trees held
    /// when it was last handed it or folded, or, for a path it shares nothing for, not what its base holds, as git status
    /// compares - committed or not. A copy the agent was handed is stale once the main tree moves it, whether the main tree
    /// moved it back to its HEAD or committed it since; one it was never handed is stale once the main tree's copy is not
    /// its base's. Each such file, each such deletion, each untracked directory git will not look into and each link the
    /// main tree committed, named and not handed; one it has not committed refuses it. Nothing below a link is looked at: a
    /// junction, which git looks through, stands for what it sees there (<see cref="Handing"/>). Nothing on a volume mounted in
    /// the main checkout is weighed, handed or named, whichever of these names it - the status, git's changes since the base, or
    /// the seed. Every path is checked before any is copied.
    /// </summary>
    /// <param name="main">The main checkout's root.</param>
    /// <param name="baseCommit">The commit the agent's worktree was made from.</param>
    /// <param name="seed">What the agent shares with the main tree.</param>
    /// <param name="floor">The paths never moved between trees.</param>
    /// <param name="within">
    /// Only the paths these cover, and the other name of one the main tree renamed in case alone, where it finds a name in any
    /// case; every path where null.
    /// </param>
    /// <param name="everyUncommitted">
    /// Whether every path of the main tree's uncommitted state is handed besides, whatever the agent shares: what seeding
    /// again hands, over changes of the agent's own where it is forced to.
    /// </param>
    /// <param name="cancellationToken">Stops the question.</param>
    /// <exception cref="HarnessException">
    /// A path the main tree has not committed is a symbolic link, or one is a path no record can keep
    /// (<see cref="HarnessExit.Refused"/>), or git could not answer, or a directory of the main checkout off the floor could
    /// not be looked in (<see cref="MainChangedAsync"/>).
    /// </exception>
    public async Task<Handable> MovedAsync(
        string main,
        string baseCommit,
        SeedRecord seed,
        IReadOnlyList<string> floor,
        IReadOnlyList<string>? within,
        bool everyUncommitted,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(seed);

        var (uncommitted, mounts, _) = await MainChangedAsync(main, floor, within, withHead: false, cancellationToken).ConfigureAwait(false);
        var sinceNamed = await _gitClient.ListNamesChangedSinceAsync(main, baseCommit, cancellationToken).ConfigureAwait(false);
        var sinceBase = GitName.PathsOf(sinceNamed);

        var candidates = uncommitted
            .Concat(Weighed(main, sinceNamed, floor, within, HandingConsequence))
            .Concat(seed.Weighed.Where(path => Covered(path, floor, within)))
            .Distinct(StringComparer.Ordinal)
            .Where(path => mounts.Holding(path) is null)
            .ToList();

        // Asked for some paths alone, a file renamed in case is asked for by either of its names: handed under one, the other,
        // which the agent's git lists changed with it, would be recorded nowhere and read as the agent's own change.
        if (within is not null && PathCase.In(_fileSystem, main) is var names && names.Equals("a", "A"))
        {
            var asked = candidates.ToHashSet(names);
            var known = candidates.ToHashSet(StringComparer.Ordinal);
            candidates.AddRange(sinceBase.Concat(seed.Weighed)
                .Where(path => asked.Contains(path) && !TreeFloor.Covers(floor, path) && mounts.Holding(path) is null && known.Add(path)));
        }

        // A link is never read as the file it leads to, so it is weighed by what git says of it alone: changed since the
        // agent's base, committed or not.
        var links = candidates.Where(path => Handing(_fileSystem, main, path).Kind == PathKind.Link).ToHashSet(StringComparer.Ordinal);
        var moved = await DiffersAsync(main, baseCommit, seed, [.. candidates.Where(path => !links.Contains(path))], sinceBase, cancellationToken).ConfigureAwait(false);

        var (handed, marked) = await UnmarkedAsync(
            main,
            [.. moved
                .Concat(links)
                .Concat(everyUncommitted ? uncommitted : [])
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)],
            cancellationToken).ConfigureAwait(false);

        return await ClassifyAsync(main, handed, uncommitted.ToHashSet(StringComparer.Ordinal), cancellationToken).ConfigureAwait(false) with { Passed = mounts, Marked = marked };
    }

    /// <summary>
    /// <paramref name="paths"/> less those whose file git was told not to look at in the main tree and is changed all the
    /// same, which are answered apart. Such a change is a person's own, a setting or a secret of their machine kept out of
    /// every commit, and what an agent is handed a model reads: no hand-over takes one along. What the main tree committed
    /// at such a path comes with a move of the agent's base.
    /// </summary>
    /// <param name="main">The main checkout's root.</param>
    /// <param name="paths">The paths a hand-over would take.</param>
    /// <param name="cancellationToken">Stops the question, which is asked only where there is a path.</param>
    private async Task<(IReadOnlyList<string> Paths, IReadOnlyList<string> Marked)> UnmarkedAsync(string main, IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        if (paths.Count == 0)
        {
            return (paths, []);
        }

        var changed = GitName.PathsOf(await _gitClient.ListMarkedChangedAsync(main, cancellationToken).ConfigureAwait(false)).ToHashSet(PathCase.In(_fileSystem, main));

        return ([.. paths.Where(path => !changed.Contains(path))], [.. paths.Where(changed.Contains)]);
    }

    /// <summary>
    /// <paramref name="paths"/> sorted by what the main tree holds at each: a file to copy, a deletion to make, a directory
    /// git will not look into, or a link - refused where the main tree has not committed it, named and not handed where
    /// it has. Any other directory stands where the agent's base or seed holds a file, which the main tree turned into a
    /// directory: that file is a deletion to make, and what the directory holds comes on paths of its own.
    /// <paramref name="uncommitted"/> is the main tree's uncommitted state; every path is in it where null.
    /// </summary>
    private async Task<Handable> ClassifyAsync(string main, IReadOnlyList<string> paths, IReadOnlySet<string>? uncommitted, CancellationToken cancellationToken)
    {
        var files = new List<string>();
        var deletions = new List<string>();
        var directories = new List<string>();
        var links = new List<string>();
        var committedLinks = new List<string>();

        // Each link named once, in the order first met: many paths below one junction stand for it alone.
        var namedLinks = new HashSet<string>(StringComparer.Ordinal);
        var namedCommitted = new HashSet<string>(StringComparer.Ordinal);

        foreach (var path in paths)
        {
            switch (Handing(_fileSystem, main, path))
            {
                case (PathKind.File, _):
                    files.Add(path);
                    break;
                case (PathKind.None, _):
                    deletions.Add(path);
                    break;
                case (PathKind.Directory, _):
                    directories.Add(path);
                    break;
                case (_, var link):
                    var (named, met) = uncommitted is null || uncommitted.Contains(path) ? (links, namedLinks) : (committedLinks, namedCommitted);

                    if (met.Add(link))
                    {
                        named.Add(link);
                    }

                    break;
            }
        }

        // git will not look into a repository of its own - one holding its own .git - nor into a submodule, whose entry may
        // stand for an empty directory nothing has checked out.
        if (directories.Any(directory => _fileSystem.KindOf(Path.Combine(main, directory, ".git")) == PathKind.None))
        {
            var submodules = (await _gitClient.ListIndexAsync(main, cancellationToken).ConfigureAwait(false))
                .Where(entry => entry.IsSubmodule)
                .Select(entry => entry.Path)
                .ToHashSet(StringComparer.Ordinal);
            var turned = directories
                .Where(directory => _fileSystem.KindOf(Path.Combine(main, directory, ".git")) == PathKind.None && !submodules.Contains(directory))
                .ToList();

            directories = [.. directories.Except(turned, StringComparer.Ordinal)];
            deletions = [.. deletions.Concat(turned).Order(StringComparer.Ordinal)];
        }

        return links.Count switch
        {
            0 => new Handable(files, deletions, directories, committedLinks),
            1 => throw new HarnessException(
                HarnessExit.Refused,
                $"'{ReportText.Printable(links[0])}' is a symbolic link, which is never handed to an agent as the file it leads to: commit it, or remove "
                + "it, first. Nothing was handed over."),
            _ => throw new HarnessException(
                HarnessExit.Refused,
                $"{Names.All(links)} are symbolic links, which are never handed to an agent as the files they lead to: commit them, or remove "
                + "them, first. Nothing was handed over."),
        };
    }

    /// <summary>
    /// Measures refreshing the agent whose worktree is <paramref name="worktree"/> under <paramref name="within"/> - all of
    /// it where null; writes nothing. Each path the main tree holds otherwise than the agent shares it
    /// (<see cref="MovedAsync"/>) is, in this order: held by the agent as the main tree holds it already, and so recorded
    /// as shared; changed by the agent (<see cref="EditedAsync"/>) and named in <paramref name="except"/>, left as it is;
    /// changed by the agent, named in <paramref name="stale"/> and proved the main tree's own copy at an earlier commit,
    /// handed; changed by the agent, each tree holding a file there, whose three-way merge is clean and taken, merged into
    /// the worktree; changed by the agent otherwise, which refuses the refresh; or handed. A path named stale that the main tree
    /// did not move is weighed too, where the agent's copy is not the main tree's. What the agent's worktree holds at each
    /// path handed is measured with it, so the hand-over writes over nothing it did not weigh.
    /// </summary>
    /// <remarks>
    /// The proof is git's, asked once for every path a refusal or a <see cref="RefreshRequest.StaleOption"/> names: the
    /// agent's copy as git would store it in its worktree (<see cref="IGitClient.ListStagedIdsAsync"/>), so a copy that
    /// differs from a commit's file only by a line-ending conversion is that commit's file, against the blobs the main
    /// tree's history held at the path (<see cref="IGitClient.ListHeldInHistoryAsync"/>, the whole of it, merges' other
    /// sides included). Bytes that history
    /// holds are the main tree's own there, so handing its copy over them loses nothing the history does not keep.
    /// </remarks>
    /// <param name="main">The main checkout's root.</param>
    /// <param name="worktree">The agent's worktree.</param>
    /// <param name="baseCommit">The commit its worktree was made from.</param>
    /// <param name="seed">What it shares with the main tree.</param>
    /// <param name="floor">The paths never moved between trees.</param>
    /// <param name="within">Only the paths these cover; every path where null.</param>
    /// <param name="except">The paths named to be left as the agent changed them.</param>
    /// <param name="stale">The paths named as stale copies, to be handed the main tree's where the proof holds.</param>
    /// <param name="policy">How a path both trees changed is resolved, the paths named to be merged among it.</param>
    /// <param name="changes">Measures what a three-way merge of such a path gives.</param>
    /// <param name="cancellationToken">Stops the measuring.</param>
    /// <exception cref="HarnessException">A path is one a hand-over refuses (<see cref="MovedAsync"/>), or git could not answer.</exception>
    /// <exception cref="IOException">A path could not be looked at.</exception>
    public async Task<RefreshPlan> MeasureRefreshAsync(
        string main,
        string worktree,
        string baseCommit,
        SeedRecord seed,
        IReadOnlyList<string> floor,
        IReadOnlyList<string>? within,
        IReadOnlySet<string> except,
        IReadOnlySet<string> stale,
        TwoChangePolicy policy,
        TwoChanges changes,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(except);
        ArgumentNullException.ThrowIfNull(stale);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(changes);

        // Every path the main tree holds otherwise than the agent shares it, committed or not, what the agent holds at each,
        // and which of them are alike or its own change. Never over a change of the agent's own - an edit, or a deletion -
        // handed to it or not. One left as it is by name is handed nothing, and is in the way of what is handed like anything
        // else of the agent's.
        var (moved, weighedThere, alike, edited) = await WeighMovedAsync(main, worktree, baseCommit, seed, floor, within, cancellationToken).ConfigureAwait(false);
        var movedPaths = moved.Files.Concat(moved.Deletions).ToHashSet(StringComparer.Ordinal);

        // A stale copy the main tree did not move is weighed too - one put back by hand to an older version, which the
        // agent's fold would otherwise write into the main tree as its change - where it is not the main tree's copy. One
        // that is, is let stand, so a line that ran once runs again; one outside what is weighed names nothing.
        var strays = new List<string>();
        var unmoved = new List<string>();

        foreach (var path in stale.Where(path => !movedPaths.Contains(path)).Order(StringComparer.Ordinal))
        {
            if (!Covered(path, floor, within))
            {
                strays.Add(path);
            }
            else if (moved.Passed.Holding(path) is not null)
            {
                // On a volume mounted in the main checkout, of which nothing is handed: the mount is named among what is not
                // handed (Handable.OnMounts), and the path weighed no further.
            }
            else if (moved.Marked.Contains(path, StringComparer.Ordinal))
            {
                // Changed in the main tree where git was told not to look: named among what is not handed, and weighed no further.
            }
            else if (Handing(_fileSystem, main, path).Kind is not (PathKind.File or PathKind.None))
            {
                // The main tree holds a link or a directory there - never a file to hand, so no copy of the main tree's to
                // prove stale either: named as itself among what is not handed, and weighed no further, as MovedAsync
                // keeps links and directories from its own question.
            }
            else
            {
                unmoved.Add(path);
            }
        }

        var (unmarked, marked) = await UnmarkedAsync(main, unmoved, cancellationToken).ConfigureAwait(false);
        unmoved = [.. unmarked];

        if (unmoved.Count > 0)
        {
            foreach (var (path, held) in await HoldingAsync(worktree, unmoved, cancellationToken).ConfigureAwait(false))
            {
                weighedThere[path] = held;
            }

            var alikeThere = await HeldAlikeAsync(main, worktree, unmoved, weighedThere, cancellationToken).ConfigureAwait(false);
            unmoved.RemoveAll(alikeThere.Contains);
        }

        var proved = await StaleAtAsync(main, worktree, [.. edited.Where(path => !except.Contains(path)), .. unmoved], cancellationToken).ConfigureAwait(false);
        var staleCopies = new List<StaleCopy>();
        var refused = new List<string>();

        foreach (var path in edited.Where(stale.Contains).Concat(unmoved).Order(StringComparer.Ordinal))
        {
            if (proved.TryGetValue(path, out var commit))
            {
                staleCopies.Add(new StaleCopy(path, commit));
            }
            else
            {
                refused.Add(KindIn(worktree, path) == PathKind.File
                    ? $"{RefreshRequest.StaleOption} '{path}': its copy is no file the main tree's history held at that path, so nothing proves it stale. "
                        + $"{RefreshRequest.ExceptOption} leaves it as the agent's change, for its fold to weigh."
                    : $"{RefreshRequest.StaleOption} '{path}': the agent holds no file there, and a deletion is its change. {RefreshRequest.ExceptOption} leaves it.");
            }
        }

        // Handed: what is neither held as the main tree holds it already, nor the agent's change, nor named to be left -
        // and each stale copy proved, the main tree's own at an earlier commit.
        var handing = staleCopies.Select(copy => copy.Path).ToHashSet(StringComparer.Ordinal);
        var unhanded = alike.Concat(edited).Concat(except).Where(path => !handing.Contains(path)).ToHashSet(StringComparer.Ordinal);
        var unmovedHanded = await ClassifyAsync(main, [.. unmoved.Where(handing.Contains)], uncommitted: null, cancellationToken).ConfigureAwait(false);
        var handed = moved with
        {
            // A path asked for by name that lies on a mount is never passed over in silence: the mount is named.
            OnMounts = [.. (within ?? []).Concat(except).Concat(stale).Concat(policy.NamedAsText())
                .Select(moved.Passed.Holding)
                .OfType<string>()
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)],
            Files = [.. moved.Files.Where(path => !unhanded.Contains(path)).Concat(unmovedHanded.Files).Order(StringComparer.Ordinal)],
            Deletions = [.. moved.Deletions.Where(path => !unhanded.Contains(path)).Concat(unmovedHanded.Deletions).Order(StringComparer.Ordinal)],
            Directories = [.. moved.Directories.Concat(unmovedHanded.Directories).Order(StringComparer.Ordinal)],
            Links = [.. moved.Links.Concat(unmovedHanded.Links).Order(StringComparer.Ordinal)],
            Marked = [.. moved.Marked.Concat(marked).Order(StringComparer.Ordinal)],
        };

        // What the agent changed that the main tree moved too, each tree holding a file there, is weighed in full, asked for
        // or not: a clean merge named to be taken - or the arm registry's, judged as a registry of the worktree the refresh
        // leaves, each path it hands read from the main tree - is written; any other is said beside the path it refuses.
        // One file under two names is merged once, whichever name it was asked by; what was asked is still what a stray is told by.
        var weighedAs = await OneNameEachAsync(main, OneFileEach(worktree, edited), cancellationToken).ConfigureAwait(false);
        var asked = policy;
        policy = policy.Under(weighedAs);
        var weighed = await WeighChangedAsync(main, worktree, baseCommit, seed, policy, changes, weighedAs, [.. edited.Where(path => !except.Contains(path) && !handing.Contains(path))], cancellationToken)
            .ConfigureAwait(false);
        var twice = weighed.Select(one => (one.Offer, Why: string.Empty, one.Into)).ToList();

        await JudgeAsync(changes, policy, twice, worktree, RefreshWriter, () => TreeAfter.Copied(_fileSystem, main, handed.Deletions, handed.Files, []), cancellationToken)
            .ConfigureAwait(false);

        var mains = weighed.ToDictionary(one => one.Offer.Path, one => one.Main, StringComparer.Ordinal);
        var merged = new List<RefreshMerge>();
        var gives = new Dictionary<string, string>(StringComparer.Ordinal);
        var shown = new List<string>();
        var mergeable = new List<string>();
        var conflicting = new List<string>();

        foreach (var (offer, _, into) in twice)
        {
            if (TwoChanges.Taken(policy, offer))
            {
                merged.Add(new RefreshMerge(
                    offer.Into(into),
                    mains[offer.Path],
                    [.. edited.Where(path => path != offer.Path && !except.Contains(path) && weighedAs.GetValueOrDefault(path) == offer.Path)]));
                continue;
            }

            if (offer.Gives.Length > 0)
            {
                gives[offer.Path] = offer.Gives;
            }

            shown.AddRange(offer.Shown);

            if (offer.IsClean)
            {
                mergeable.Add(offer.Path);
            }
            else if (offer.Conflicts)
            {
                conflicting.Add(offer.Path);
            }
        }

        var merging = merged.SelectMany(merge => merge.OtherNames.Prepend(merge.Merge.Path)).ToHashSet(StringComparer.Ordinal);

        return new RefreshPlan
        {
            Handed = handed,
            Alike = [.. alike.Order(StringComparer.Ordinal)],
            Left = [.. edited.Where(except.Contains)],
            Changed = [.. edited
                .Where(path => !except.Contains(path) && !handing.Contains(path) && !merging.Contains(path))
                .Select(path => new RefreshChange(path, proved.GetValueOrDefault(path), gives.GetValueOrDefault(path)))],
            Merged = merged,
            Shown = shown,
            Mergeable = mergeable,
            Conflicting = conflicting,

            // A path named to be merged under the paths weighed that has nothing to merge is let stand, so a line that ran
            // once runs again; one outside them names nothing.
            MergeStray = [.. asked.NamedAsText().Where(path => !Covered(path, floor, within))],
            Stale = staleCopies,
            StaleRefused = refused,
            StaleStray = strays,
            InTheWay = InTheWayOfHanding(worktree, handed),
            InSubmodules = await InSubmodulesAsync(
                worktree,
                [.. handed.Deletions, .. handed.Files, .. alike, .. edited.Where(path => !except.Contains(path) && !handing.Contains(path))],
                commit: null,
                cancellationToken).ConfigureAwait(false),
            Held = Among(weighedThere, [.. handed.Deletions, .. handed.Files, .. alike]),
        };
    }

    /// <summary>
    /// What a refresh weighs first: each path the main tree holds otherwise than the agent shares it
    /// (<see cref="MovedAsync"/>) - a copy it was handed goes stale as soon as the main tree moves it, back to its HEAD's
    /// bytes included - what the agent's worktree holds at each, and of them the paths both trees hold alike and those the
    /// agent changed (<see cref="EditedAsync"/>). What it holds is read before anything asks whose each file is, so one its
    /// session writes after that answer is never taken for what was weighed.
    /// </summary>
    /// <param name="main">The main checkout's root.</param>
    /// <param name="worktree">The agent's worktree.</param>
    /// <param name="baseCommit">The commit its worktree was made from.</param>
    /// <param name="seed">What it shares with the main tree.</param>
    /// <param name="floor">The paths never moved between trees.</param>
    /// <param name="within">Only the paths these cover; every path where null.</param>
    /// <param name="cancellationToken">Stops the measuring.</param>
    private async Task<(Handable Moved, Dictionary<string, FileIdentity?> Held, IReadOnlySet<string> Alike, IReadOnlyList<string> Edited)> WeighMovedAsync(
        string main,
        string worktree,
        string baseCommit,
        SeedRecord seed,
        IReadOnlyList<string> floor,
        IReadOnlyList<string>? within,
        CancellationToken cancellationToken)
    {
        var moved = await MovedAsync(main, baseCommit, seed, floor, within, everyUncommitted: false, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<string> paths = [.. moved.Files.Concat(moved.Deletions).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        var held = new Dictionary<string, FileIdentity?>(await HoldingAsync(worktree, paths, cancellationToken).ConfigureAwait(false), StringComparer.Ordinal);
        var alike = await HeldAlikeAsync(main, worktree, paths, held, cancellationToken).ConfigureAwait(false);

        return (moved, held, alike, await EditedAsync(worktree, baseCommit, seed, [.. paths.Where(path => !alike.Contains(path))], cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// The paths a refresh of everything (<see cref="RefreshRequest.All"/>) is refused over until each is named with
    /// <see cref="RefreshRequest.ExceptOption"/>, and the only ones it takes there: told by the refresh's own weighing
    /// (<see cref="WeighMovedAsync"/>), for a command that names the refresh as the way on.
    /// </summary>
    /// <param name="main">The main checkout's root.</param>
    /// <param name="worktree">The agent's worktree.</param>
    /// <param name="baseCommit">The commit its worktree was made from.</param>
    /// <param name="seed">What it shares with the main tree.</param>
    /// <param name="floor">The paths never moved between trees.</param>
    /// <param name="cancellationToken">Stops the measuring.</param>
    public async Task<IReadOnlyList<string>> RefusingARefreshAsync(
        string main,
        string worktree,
        string baseCommit,
        SeedRecord seed,
        IReadOnlyList<string> floor,
        CancellationToken cancellationToken)
        => (await WeighMovedAsync(main, worktree, baseCommit, seed, floor, within: null, cancellationToken).ConfigureAwait(false)).Edited;

    /// <summary>
    /// What a three-way merge of each of <paramref name="paths"/> gives where both trees hold a file there - the main
    /// tree's the side merged into, the agent's the side merged in, from what both last held: the bytes its seed records,
    /// or for a path it shares nothing for, the blob at its base, found as a fold finds it - each with the agent's copy a
    /// merge is written over and what the main tree held. A copy that is a link or reached through one is offered no
    /// merge, and is written over by none.
    /// </summary>
    /// <param name="main">The main checkout's root.</param>
    /// <param name="worktree">The agent's worktree.</param>
    /// <param name="baseCommit">The commit its worktree was made from.</param>
    /// <param name="seed">What it shares with the main tree.</param>
    /// <param name="policy">How a path both trees changed is resolved.</param>
    /// <param name="changes">Measures what a three-way merge gives.</param>
    /// <param name="weighedAs">
    /// The one name each file at two of the paths the agent changed is weighed under (<see cref="OneNameEachAsync"/>), told among
    /// all of them, those left as the agent changed them included.
    /// </param>
    /// <param name="paths">The paths to weigh.</param>
    /// <param name="cancellationToken">Stops the measuring.</param>
    private async Task<List<(TwoChangeOffer Offer, IReadOnlyList<MergeTarget> Into, FileIdentity Main)>> WeighChangedAsync(
        string main,
        string worktree,
        string baseCommit,
        SeedRecord seed,
        TwoChangePolicy policy,
        TwoChanges changes,
        IReadOnlyDictionary<string, string> weighedAs,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken)
    {
        // Paths that differ in case alone, where the agent's worktree finds a name in any case, are one file there, merged
        // once: under the main tree's name for it, the others being no file of the main tree's, whatever its file system finds
        // under them - one left as the agent changed it among them.
        var linked = paths.Where(path => LinkOf(_fileSystem, worktree, path) is not null).ToHashSet(StringComparer.Ordinal);
        var both = paths
            .Where(path => weighedAs.GetValueOrDefault(path, path) == path
                && KindIn(main, path) == PathKind.File
                && (linked.Contains(path) || _fileSystem.KindOf(Path.Combine(worktree, path)) == PathKind.File))
            .ToList();
        var weighed = new List<(TwoChangeOffer Offer, IReadOnlyList<MergeTarget> Into, FileIdentity Main)>();

        if (both.Count == 0)
        {
            return weighed;
        }

        var shared = new Baselines(seed, PathCase.In(_fileSystem, worktree));
        var unseeded = both.Where(path => shared.Of(path) is null).ToList();

        // The base's entry found as a fold finds it - as git spells the path, and in any case where the main tree finds a
        // name in any case - so a file the main tree renamed in case alone is merged from the base's file under its old name.
        var entries = unseeded.Count > 0
            ? await new MainTreeAnswers(_gitClient, main, baseCommit, PathCase.In(_fileSystem, main).Equals("a", "A"), cancellationToken).BaseAsync(unseeded).ConfigureAwait(false)
            : new Dictionary<string, (GitEntry Entry, string Spelling)>(StringComparer.Ordinal);

        foreach (var path in both)
        {
            var ancestor = AncestorOf(shared.Of(path), entries.TryGetValue(path, out var based) ? based.Entry : null);
            var mainFile = Path.Combine(main, path);
            var agentFile = Path.Combine(worktree, path);
            var agentLinked = linked.Contains(path);
            var ours = await IdentityAsync(main, mainFile, cancellationToken).ConfigureAwait(false);
            var theirs = agentLinked ? default : await IdentityAsync(worktree, agentFile, cancellationToken).ConfigureAwait(false);
            var offer = await changes.OfferAsync(
                policy,
                new TwoChangeAsk(
                    path,
                    ancestor,
                    new TwoChangeSide(new GitContent.File(mainFile), ours.Executable, Link: false),
                    new TwoChangeSide(new GitContent.File(agentFile), theirs.Executable, agentLinked),
                    worktree),
                cancellationToken).ConfigureAwait(false);

            weighed.Add((offer, agentLinked ? [] : [new MergeTarget(agentFile, AgentTreeName, theirs, worktree)], ours));
        }

        return weighed;
    }

    /// <summary>
    /// Writes each merge <paramref name="plan"/> takes into the agent's worktree - the copy asked first to be what was
    /// weighed, its content and its bit - and records each path in <paramref name="ledger"/> as it goes, as shared at what
    /// the main tree held, its bytes kept from the main tree's file: the merge is the agent's change over that, for its
    /// fold to write, and what its copy descends from. Never cancelled part way. A place the walk cannot see past met on
    /// the way stops it there as a file failure does, kept with what it merged so far: raised from here, it would end the
    /// command naming the place with none of what was merged recorded.
    /// </summary>
    /// <param name="main">The main checkout's root.</param>
    /// <param name="plan">The refresh measured.</param>
    /// <param name="ledger">What the agent shares with the main tree, to add them to.</param>
    /// <returns>
    /// How many were merged, and what stopped it where it did not merge them all - a file failure, or a place the walk could
    /// not see past - for its caller to end through the one owner of a stop part way (<see cref="KnownCauses.PartWay(Exception, int)"/>)
    /// beside what it merged; null where it merged them all.
    /// </returns>
    public async Task<(int Merged, Exception? Stopped)> MergeRefreshAsync(string main, RefreshPlan plan, SharedLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(ledger);

        var count = 0;

        try
        {
            foreach (var (merge, held, otherNames) in plan.Merged)
            {
                await WriteMergeAsync(merge).ConfigureAwait(false);

                foreach (var path in otherNames.Prepend(merge.Path))
                {
                    await ledger.FileAsync(path, held.Digest, held.Executable, main).ConfigureAwait(false);
                }

                count++;
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
        {
            return (count, ex);
        }

        return (count, null);
    }

    /// <summary>
    /// The newest commit of the main tree's history - the whole of it - that holds, at each of <paramref name="paths"/>
    /// the agent holds a file at, the very bytes the agent's copy is as git would store it. A path the agent holds no file
    /// at, or whose bytes that history does not hold, has none.
    /// </summary>
    private async Task<IReadOnlyDictionary<string, string>> StaleAtAsync(
        string main,
        string worktree,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken)
    {
        var files = paths.Distinct(StringComparer.Ordinal).Where(path => KindIn(worktree, path) == PathKind.File).ToList();
        var at = new Dictionary<string, string>(StringComparer.Ordinal);

        if (files.Count == 0)
        {
            return at;
        }

        var staged = await _gitClient.ListStagedIdsAsync(worktree, files, cancellationToken).ConfigureAwait(false);
        var history = await _gitClient.ListHeldInHistoryAsync(main, "HEAD", files, cancellationToken).ConfigureAwait(false);

        for (var index = 0; index < files.Count; index++)
        {
            if (history.Held.GetValueOrDefault(files[index], []).FirstOrDefault(version => version.Blob == staged[index]) is { } version)
            {
                at[files[index]] = version.Commit;
            }
        }

        return at;
    }

    /// <summary>
    /// Records in <paramref name="ledger"/> each path of <paramref name="plan"/> the agent already holds as the main tree
    /// does, as what it was when it was measured - the file both trees held, its digest and its bit, or absent from both,
    /// where the agent holds no file there, a directory of its own files included - its bytes kept from the agent's copy:
    /// nothing is copied, and its record then says what it holds.
    /// </summary>
    /// <param name="worktree">The agent's worktree.</param>
    /// <param name="plan">The refresh measured.</param>
    /// <param name="ledger">What the agent shares with the main tree, to add them to.</param>
    public async Task AlikeAsync(string worktree, RefreshPlan plan, SharedLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(ledger);

        foreach (var path in plan.Alike)
        {
            if (plan.Held.GetValueOrDefault(path) is { } measured)
            {
                await ledger.FileAsync(path, measured.Digest, measured.Executable, worktree).ConfigureAwait(false);
            }
            else
            {
                ledger.Absent(path);
            }
        }
    }

    /// <summary>
    /// Each of <paramref name="paths"/> that is or lies in a submodule an agent's worktree records - a gitlink at or above
    /// the path, compared as the repository's <c>core.ignorecase</c> says - with that submodule: another repository, which
    /// a hand-over never writes into or removes from, save the files of one the agent's work names (<see cref="TreeGit.Mended"/>), none of which is answered. The gitlinks are those the index of <paramref name="tree"/> holds, or,
    /// for a worktree not made yet, those <paramref name="commit"/> records, which the worktree made from it will. A few git
    /// processes for them all, none where there are none.
    /// </summary>
    /// <param name="tree">The agent's worktree, or the main tree a worktree is to be made from.</param>
    /// <param name="paths">The paths it is to be handed, or recorded as sharing.</param>
    /// <param name="commit">The commit a worktree is to be made from; null for the gitlinks the index of <paramref name="tree"/> holds.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    /// <exception cref="HarnessException">git could not answer.</exception>
    public async Task<IReadOnlyList<SubmodulePath>> InSubmodulesAsync(string tree, IReadOnlyList<string> paths, string? commit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(paths);

        var found = await new Submodules(_gitClient, tree, commit, () => _gitClient.IgnoresCaseAsync(tree, cancellationToken), cancellationToken)
            .OfAsync(paths)
            .ConfigureAwait(false);

        return [.. found.OrderBy(path => path.Key, StringComparer.Ordinal).Select(path => new SubmodulePath(path.Key, path.Value.Gitlink))];
    }

    /// <summary>
    /// What the agent's worktree holds at each of <paramref name="paths"/> - the file it is, its digest and whether it
    /// could be run, or null where it holds no file, as below a link - measured so a hand-over writes over or removes only
    /// what was weighed, the file whole. A path where it holds anything else - a directory, a link - is not in it: a
    /// hand-over meets that as it always has.
    /// </summary>
    /// <param name="worktree">The agent's worktree.</param>
    /// <param name="paths">The paths it is to be handed.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="IOException">A path could not be looked at.</exception>
    public async Task<IReadOnlyDictionary<string, FileIdentity?>> HoldingAsync(string worktree, IEnumerable<string> paths, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(paths);

        var held = new Dictionary<string, FileIdentity?>(StringComparer.Ordinal);

        foreach (var path in paths)
        {
            switch (KindIn(worktree, path))
            {
                case PathKind.File:
                    held[path] = await IdentityAsync(worktree, Path.Combine(worktree, path), cancellationToken).ConfigureAwait(false);
                    break;
                case PathKind.None:
                    held[path] = null;
                    break;
            }
        }

        return held;
    }

    /// <summary>Of <paramref name="held"/>, what was weighed at each of <paramref name="paths"/> (<see cref="HoldingAsync"/>): one it does not name held anything but a file.</summary>
    private static Dictionary<string, FileIdentity?> Among(IReadOnlyDictionary<string, FileIdentity?> held, IEnumerable<string> paths)
        => paths.Where(held.ContainsKey).Distinct(StringComparer.Ordinal).ToDictionary(path => path, path => held[path], StringComparer.Ordinal);

    /// <summary>
    /// Hands the agent what <paramref name="handable"/> names - each deletion made in its worktree, with the directories that
    /// leaves empty, then each file copied from the main tree there and proved, so a file the main tree turned into a
    /// directory, or a directory it turned into a file, makes room for what replaced it - and records in
    /// <paramref name="ledger"/> what it was handed as it goes: a hand-over that stops part way leaves a record of exactly
    /// what was handed, never one that takes a copied file for the agent's own work. Each path <paramref name="held"/>
    /// names is first asked to hold what was measured there: a file the agent's session wrote since is never written over
    /// or removed, and the hand-over stops there. Never cancelled part way. A place the walk cannot see past met on the way
    /// stops it there as a file failure does, kept with what it handed so far: raised from here, it would end the command
    /// naming the place with none of what was handed recorded.
    /// </summary>
    /// <param name="main">The main checkout's root.</param>
    /// <param name="worktree">The agent's worktree.</param>
    /// <param name="handable">What to hand it, as <see cref="HandableAsync"/> gives it.</param>
    /// <param name="ledger">What the agent shares with the main tree, to add them to.</param>
    /// <param name="held">
    /// What the worktree held at each path when it was measured (<see cref="HoldingAsync"/>); null for a worktree just made,
    /// which holds nothing anybody wrote.
    /// </param>
    /// <returns>
    /// How many paths were handed, and what stopped it where it did not hand everything - a file failure, or a place the
    /// walk could not see past - for its caller to end through the one owner of a stop part way
    /// (<see cref="KnownCauses.PartWay(Exception, int)"/>) beside what it handed; null where it handed everything.
    /// </returns>
    public async Task<(int Handed, Exception? Stopped)> HandAsync(
        string main,
        string worktree,
        Handable handable,
        SharedLedger ledger,
        IReadOnlyDictionary<string, FileIdentity?>? held)
    {
        ArgumentNullException.ThrowIfNull(handable);
        ArgumentNullException.ThrowIfNull(ledger);

        var count = 0;

        try
        {
            await HandEachAsync(
                main,
                worktree,
                handable,
                held,
                async (path, digest) =>
                {
                    await HandedAsync(ledger, worktree, new HandedPath(path, digest)).ConfigureAwait(false);
                    count++;
                },
                CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
        {
            return (count, ex);
        }

        return (count, null);
    }

    /// <summary>
    /// The one way anything is handed to an agent: each deletion of <paramref name="handable"/> made in its worktree, with
    /// the directories that leaves empty, then each file copied from the main tree there and proved, each path
    /// <paramref name="held"/> names first asked to hold what was measured there; <paramref name="handed"/> is told of each
    /// as it is done, so what stops part way leaves word of exactly what was handed. Two paths that differ in case alone are
    /// one file where the worktree finds a name in any case, as a file the main tree renamed so is: the second is asked to
    /// hold what the first left there. A file of a temporary's name (<see cref="TemporaryBeside.Is"/>) that is gone from the main
    /// tree since it was listed is passed over, and told of to nobody: the write it was made for has ended.
    /// </summary>
    /// <param name="main">The main checkout's root.</param>
    /// <param name="worktree">The agent's worktree.</param>
    /// <param name="handable">What to hand it.</param>
    /// <param name="held">What the worktree held at each path when it was measured; null where nothing is asked.</param>
    /// <param name="handed">Told of each path handed, with the digest of the file copied, or null for a deletion.</param>
    /// <param name="cancellationToken">Stops it between one path and the next.</param>
    /// <exception cref="IOException">A path is not what was measured, or could not be handed; what was handed before it stays.</exception>
    private async Task HandEachAsync(
        string main,
        string worktree,
        Handable handable,
        IReadOnlyDictionary<string, FileIdentity?>? held,
        Func<string, string?, Task> handed,
        CancellationToken cancellationToken)
    {
        var left = new Dictionary<string, FileIdentity?>(held is null ? StringComparer.Ordinal : PathCase.In(_fileSystem, worktree));

        foreach (var path in handable.Deletions)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var copy = Path.Combine(worktree, path);
            await RequireHeldAsync(worktree, path, left.ContainsKey(path) ? left : held, "removed").ConfigureAwait(false);

            switch (KindIn(worktree, path))
            {
                case PathKind.File or PathKind.Link:
                    UnfollowedFiles.Delete(_fileSystem, worktree, copy);
                    _fileSystem.RemoveEmptiedDirectories(worktree, Path.GetDirectoryName(copy));
                    break;
                case PathKind.Directory:
                    throw new IOException($"'{path}' is a directory in the agent's worktree, where the main tree deleted a file");
            }

            await handed(path, null).ConfigureAwait(false);
            Leaves(path, null);
        }

        foreach (var path in handable.Files)
        {
            var copy = Path.Combine(worktree, path);
            var there = left.ContainsKey(path) ? left : held;
            await RequireHeldAsync(worktree, path, there, "written over").ConfigureAwait(false);
            var over = there is not null && there.TryGetValue(path, out var measured) ? HeldBaseline.Of(measured?.Digest) : HeldBaseline.AsFound;
            FileContent made;

            try
            {
                made = await VerifiedFileCopy.CopyUnfollowedAsync(_fileSystem, main, Path.Combine(main, path), worktree, copy, over, cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                // Asked here, never in the filter, which would lose what the look itself raises.
                if (!TemporaryBeside.Is(path) || KindIn(main, path) != PathKind.None)
                {
                    throw;
                }

                // A write's temporary, listed while the write was under way and put in place, or taken back, since: nothing to hand.
                continue;
            }

            await handed(path, made.Content).ConfigureAwait(false);
            Leaves(path, new FileIdentity(made.Content, IsExecutable(copy)));
        }

        void Leaves(string path, FileIdentity? file)
        {
            if (held is not null)
            {
                left[path] = file;
            }
        }
    }

    /// <summary>
    /// Which of the old names of files renamed in case alone that <paramref name="plan"/> writes first
    /// (<see cref="RebasePlan.RenamedFrom"/>) the agent's git index no longer holds, asked once the git that checks them out
    /// ends - having written them or stopped part way: what the move removed, for its record. None, and nothing asked, where
    /// it removes none.
    /// </summary>
    /// <param name="worktree">The agent's worktree.</param>
    /// <param name="plan">The move measured.</param>
    /// <exception cref="HarnessException">git could not list the index.</exception>
    public async Task<IReadOnlyList<string>> RemovedByTheMoveAsync(string worktree, RebasePlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        if (plan.RenamedFrom.Count == 0)
        {
            return [];
        }

        var indexed = (await _gitClient.ListIndexAsync(worktree, CancellationToken.None).ConfigureAwait(false)).Select(entry => entry.Path).ToHashSet(StringComparer.Ordinal);

        return [.. plan.RenamedFrom.Where(old => !indexed.Contains(old))];
    }

    /// <summary>
    /// Stops a move of the agent's base before git writes anything where a path it takes no longer holds what was measured
    /// there (<see cref="RebasePlan.Held"/>), or something stands now in the way of one (<see cref="RequireRoom"/>): a file
    /// the agent's session wrote since it was measured, and before this asks of it, is never written over or removed. git
    /// asks nothing of what it writes over, so one saved after this asked, and before git reaches its path, is not guarded.
    /// </summary>
    /// <param name="worktree">The agent's worktree.</param>
    /// <param name="plan">The move measured.</param>
    /// <exception cref="IOException">A path is not what was measured, or could not be looked at; nothing was written.</exception>
    public async Task RequireTakenAsync(string worktree, RebasePlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        foreach (var path in plan.Taken)
        {
            await RequireHeldAsync(worktree, path, plan.Held, "replaced with what the new base holds there").ConfigureAwait(false);
        }

        RequireRoom(worktree, plan);
    }

    /// <summary>
    /// Stops a move of the agent's base where anything of the agent's stands now where what comes in needs room - a file in a
    /// directory a file of the new base replaces, which git removes whole, or one where it needs a directory: none did as the
    /// move was measured, or it was refused. Asked before git writes anything, and again before what is written last.
    /// </summary>
    /// <param name="worktree">The agent's worktree.</param>
    /// <param name="plan">The move measured.</param>
    /// <exception cref="IOException">Something is in the way, or a path could not be looked at.</exception>
    public void RequireRoom(string worktree, RebasePlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        if (InTheWay(worktree, plan.Room, plan.Taken.ToHashSet(StringComparer.Ordinal)) is [var way, ..])
        {
            throw new IOException($"'{way.Own}' stands in the way of '{way.Written}' in {AgentTreeName} now, and did not when it was measured, so it was not written over or removed");
        }
    }

    /// <summary>
    /// Stops a write over or a removal of <paramref name="path"/> in the agent's worktree where <paramref name="held"/>
    /// names it and it no longer holds what was measured there - another file, a file where none was, none where one was,
    /// or a bit changed: what a hand-over and a move of its base ask of each path before it is written. Below a link it
    /// holds none, and nothing looks.
    /// </summary>
    /// <param name="worktree">The agent's worktree.</param>
    /// <param name="path">The path, as git names it.</param>
    /// <param name="held">What the worktree held at each path when it was measured; null where nothing is asked.</param>
    /// <param name="what">What would not be done to it, to end the sentence.</param>
    private async Task RequireHeldAsync(string worktree, string path, IReadOnlyDictionary<string, FileIdentity?>? held, string what)
    {
        if (held is null || !held.TryGetValue(path, out var measured))
        {
            return;
        }

        var copy = Path.Combine(worktree, path);

        if (UnfollowedFiles.IsBelowLink(_fileSystem, worktree, path))
        {
            if (measured is not null)
            {
                throw new IOException($"'{path}' is no longer a file in {AgentTreeName}, so it was not {what}");
            }
        }
        else if (measured is { } identity)
        {
            await RequireWeighedAsync(copy, path, identity, AgentTreeName, what).ConfigureAwait(false);
        }
        else
        {
            await RequireMeasuredAsync(copy, path, null, AgentTreeName, what).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Records in <paramref name="ledger"/> a path handed to the agent: absent from both trees, or the file copied, its bytes
    /// kept from the copy just written and proved - what the seed records the agent as holding.
    /// </summary>
    private async Task HandedAsync(SharedLedger ledger, string worktree, HandedPath handed)
    {
        var copy = Path.Combine(worktree, handed.Path);

        if (handed.Digest is { } digest)
        {
            await ledger.FileAsync(handed.Path, digest, IsExecutable(copy), worktree).ConfigureAwait(false);
        }
        else
        {
            ledger.Absent(handed.Path);
        }
    }

    /// <summary>
    /// Measures moving the agent's base from <paramref name="from"/> to <paramref name="to"/>; writes nothing. Each path the
    /// two commits hold differently, as git compares them, is one of: shared with the main tree, which stays as its seed
    /// records it; held as <paramref name="to"/> holds it already, a file the agent made that is the very file
    /// <paramref name="to"/> holds there among them; held as <paramref name="from"/> holds it, which comes in as
    /// <paramref name="to"/> holds it; or changed by the agent - an edit, a deletion, or anything else of its own where its
    /// base held nothing - which is refused, unless declared settled by hand, when its copy stays as its change on the new
    /// base. A file it changed that the main tree committed a change to is two changes of one file: what a three-way merge
    /// of them gives - from what <paramref name="from"/> holds, of what <paramref name="to"/> holds and the agent's file -
    /// is measured and said, and a clean one is taken where <paramref name="policy"/> names it. What comes in never goes
    /// over anything of the agent's: a file or a link where the new base needs a directory, anything in a directory where
    /// it holds a file, and the old name of a file it renamed in case alone, where the worktree finds a name in any case,
    /// refuse the move too - its own, settled, or shared alike - and so does that old name where the worktree no longer
    /// holds it, unless the move being finished removed it (<paramref name="removedByTheMove"/>). What each path it takes
    /// holds is measured with it
    /// (<see cref="RebasePlan.Held"/>), so git writes over nothing that was not weighed.
    /// </summary>
    /// <param name="worktree">The agent's worktree.</param>
    /// <param name="from">The commit its worktree was made from.</param>
    /// <param name="to">The commit its base moves to.</param>
    /// <param name="seed">What it shares with the main tree.</param>
    /// <param name="settled">The paths declared settled by hand.</param>
    /// <param name="policy">What decides how a path both changed is resolved: the paths named to be merged among it.</param>
    /// <param name="changes">Measures what a three-way merge of such a path gives.</param>
    /// <param name="finishing">
    /// Whether this finishes a move its record says stopped part way: a file its base did not hold that git lists as
    /// unchanged since <paramref name="to"/> is then what that move wrote, and is held as <paramref name="to"/> holds it.
    /// Otherwise such a file is the agent's own - unless it is the very file <paramref name="to"/> holds there, read and
    /// compared, which is held as <paramref name="to"/> holds it whether a move is being finished or not.
    /// </param>
    /// <param name="removedByTheMove">
    /// The old names of files renamed in case alone that the move being finished took out of the agent's index, as its
    /// record says (<see cref="AgentRecord.MovingRemoved"/>): missing by its doing, where any other is missing by another's.
    /// </param>
    /// <param name="cancellationToken">Stops the measuring.</param>
    /// <exception cref="HarnessException">git could not answer, or names a path that is not UTF-8.</exception>
    public async Task<RebasePlan> MeasureRebaseAsync(
        string worktree,
        string from,
        string to,
        SeedRecord seed,
        IReadOnlyCollection<string> settled,
        TwoChangePolicy policy,
        TwoChanges changes,
        bool finishing,
        IReadOnlyCollection<string> removedByTheMove,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(seed);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(changes);

        var named = new List<string>();

        foreach (var name in await _gitClient.ListNamesChangedBetweenAsync(worktree, from, to, cancellationToken).ConfigureAwait(false))
        {
            if (!name.IsUtf8)
            {
                throw name.Unreadable("the agent's base cannot be moved");
            }

            named.Add(name.Text);
        }

        IReadOnlyList<string> committed = [.. named.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        var settledPaths = settled.Select(PathPatterns.Normalize).ToHashSet(StringComparer.Ordinal);
        var shared = new Baselines(seed, PathCase.In(_fileSystem, worktree));

        // What git writes over is what was weighed here, before git is asked what the agent changed: a file its session writes
        // after that answer is never taken for what was weighed.
        var weighedThere = await HoldingAsync(worktree, committed.Where(path => shared.Of(path) is null), cancellationToken).ConfigureAwait(false);
        var sinceFrom = await _gitClient.ListChangedSinceAsync(worktree, from, cancellationToken).ConfigureAwait(false);
        var sinceTo = await _gitClient.ListChangedSinceAsync(worktree, to, cancellationToken).ConfigureAwait(false);

        // Everything below a directory git will not look into - a repository of the agent's own, which status names as the
        // directory - is its own; a copy a host keeps there is none of its (AgentChangedAsync).
        var repositories = (await _gitClient.ReadStatusAsync(worktree, _local.HostCopiesIn(worktree, cancellationToken), cancellationToken).ConfigureAwait(false))
            .Where(entry => entry.Index == '?' && entry.Path.Text.EndsWith('/'))
            .Select(entry => entry.Path.Text)
            .ToList();
        var atFrom = await _gitClient.HeldAtAsync(worktree, from, committed, cancellationToken).ConfigureAwait(false);
        var atTo = await _gitClient.HeldAtAsync(worktree, to, committed, cancellationToken).ConfigureAwait(false);

        bool InRepository(string path) => repositories.Any(directory => path.StartsWith(directory, StringComparison.Ordinal));

        // Where the worktree's file system finds a name in any case, a path the new base holds that a path the old base
        // held, and the new base does not, spells in another case is that file renamed: what the worktree holds at the new
        // name is the file at the old one, never a file the agent made, and the new name is written once the old is gone -
        // taken with it, or refused below.
        var renamed = RenamedInCase(worktree, committed, atFrom, atTo);

        // Below a link the worktree holds nothing, and neither this nor git looks a path up there. Where its base held
        // something at the path, the link is what the agent made of it; where it held nothing, nothing is there, and the
        // link is in the way of what is written.
        var linked = committed.Where(path => UnfollowedFiles.IsBelowLink(_fileSystem, worktree, path)).ToHashSet(StringComparer.Ordinal);

        // A submodule of its base that the new base has none of is taken out before git writes anything (AgentSubmodules), so
        // what stands in it is in the way of nothing, and is no file the agent made.
        var takenOut = committed
            .Where(path => atFrom[path].Commit is not null && atTo[path].Commit is null && _fileSystem.KindOf(Path.Combine(worktree, path, GitFile.Name)) == PathKind.File)
            .ToHashSet(StringComparer.Ordinal);

        // A move that stopped before the submodules were brought left the new base's entry of one in the index, by which alone
        // git compares it: one that stands at its base's commit yet is as its base holds it, whatever git lists.
        var notMoved = new HashSet<string>(StringComparer.Ordinal);

        foreach (var path in committed.Where(path => atFrom[path].Commit is not null && atTo[path].Commit is not null && sinceFrom.Contains(path) && sinceTo.Contains(path)))
        {
            var submodule = Path.Combine(worktree, path);

            if (_fileSystem.KindOf(Path.Combine(submodule, GitFile.Name)) == PathKind.File
                && await _gitClient.ResolveCommitAsync(submodule, "HEAD", cancellationToken).ConfigureAwait(false) == atFrom[path].Commit)
            {
                notMoved.Add(path);
            }
        }

        bool InTakenOut(string path) => takenOut.Count > 0 && Leading(path).Any(takenOut.Contains);

        PathKind KindOf(string path) => renamed.ContainsKey(path) || InTakenOut(path) ? PathKind.None
            : linked.Contains(path) ? atFrom[path].IsNothing ? PathKind.None : PathKind.Link
            : _fileSystem.KindOf(Path.Combine(worktree, path));

        // A file the agent made where its base held nothing that is the very file the new base holds there, as git would
        // compare them once its index is the new base's - untracked, staged, or one git ignores: nothing to reconcile.
        var madeAsTo = await _gitClient.ListHeldAsAtAsync(
            worktree,
            to,
            [.. committed.Where(path => atFrom[path].IsNothing && atTo[path].Blob is not null && !InRepository(path) && KindOf(path) is PathKind.File or PathKind.Link)],
            cancellationToken).ConfigureAwait(false);

        // Anything the agent holds where its base held nothing is its own, whatever git makes of it - untracked, staged, or
        // one git ignores, which no status lists - and no diff against a commit says so.
        bool Own(string path) => InRepository(path) || (atFrom[path].IsNothing && KindOf(path) != PathKind.None);

        // Held as the new base holds it, as git compares them. Where its base held nothing, the very file the new base
        // holds, or what a move that stopped part way wrote: any other is two makings of one path, the agent's and the main
        // tree's. Below a link, which git may look through, only where the new base holds nothing.
        bool AsTo(string path)
            => !InRepository(path)
                && (madeAsTo.Contains(path)
                    || (!sinceTo.Contains(path) && (finishing || !atFrom[path].IsNothing) && (atTo[path].IsNothing || !linked.Contains(path))));

        // Held as its base holds it: nothing where it held nothing; a directory where it held one, whose files are weighed
        // path by path, and anything else of the agent's in it below; and otherwise as git compares them, but never below a
        // link, which git may look through.
        bool AsFrom(string path)
            => !InRepository(path) && atFrom[path] switch
            {
                { IsNothing: true } => KindOf(path) == PathKind.None,
                { IsDirectory: true } => KindOf(path) is PathKind.Directory or PathKind.None,
                _ => (!sinceFrom.Contains(path) || notMoved.Contains(path)) && !linked.Contains(path),
            };

        // Written where the agent's worktree may hold a directory, which it would remove or hide: a file, or a submodule's
        // entry its base did not hold.
        bool OverDirectory(string path) => (atTo[path].Blob is not null && !takenOut.Contains(path)) || (atTo[path].Commit is not null && atFrom[path].Commit is null);

        var taken = new List<string>();
        var kept = new List<string>();
        var already = new List<string>();
        var settledHere = new List<string>();
        var refused = new List<(string Path, string Why)>();
        var twice = new List<(string Path, string Why)>();
        var at = OrchestrationReports.Base(from);

        foreach (var path in committed)
        {
            if (shared.Of(path) is not null)
            {
                kept.Add(path);
            }
            else if (AsTo(path))
            {
                already.Add(path);
            }
            else if (AsFrom(path))
            {
                taken.Add(path);
            }
            else if (settledPaths.Contains(path))
            {
                settledHere.Add(path);
            }
            else if (policy.RuleFor(path) == TwoChangeRule.Arms && atFrom[path].IsNothing && !InRepository(path) && KindOf(path) is PathKind.File or PathKind.Link
                && atTo[path].Blob is not null)
            {
                // The arm registry both made is merged by arm from nothing, as no other path both made is.
                twice.Add((path, $"'{path}': the agent made it, and the main tree committed a file there since the agent's base {at}"));
            }
            else if (Own(path))
            {
                refused.Add((path, $"'{path}': the agent made it, and the main tree committed a file there since the agent's base {at}"));
            }
            else if (KindOf(path) == PathKind.None)
            {
                refused.Add((path, $"the agent deleted '{path}', and the main tree committed a change to it since the agent's base {at}"));
            }
            else
            {
                var why = $"'{path}': the agent changed it, and the main tree committed a change to it since the agent's base {at}";

                // Two changes of one file, each holding a file there: what a merge of them gives is measured below - the arm
                // registry's by arm. Anything else the agent holds there - a directory - is refused as it is.
                if (KindOf(path) is PathKind.File or PathKind.Link && atFrom[path].Blob is not null && atTo[path].Blob is not null)
                {
                    twice.Add((path, why));
                }
                else
                {
                    refused.Add((path, why));
                }
            }
        }

        // Every path both changed is weighed in full, asked for or not.
        var weighed = new List<(TwoChangeOffer Offer, string Why, IReadOnlyList<MergeTarget> Into)>();

        if (twice.Count > 0)
        {
            // What each base held there - a link, which is no file to merge, and whether it could be run, never read where
            // the platform keeps no such bit - asked for those paths alone.
            IReadOnlyList<string> asked = [.. twice.Select(two => two.Path)];
            var atFromEntries = await _gitClient.ListEntriesAtAsync(worktree, from, asked, cancellationToken).ConfigureAwait(false);
            var atToEntries = await _gitClient.ListEntriesAtAsync(worktree, to, asked, cancellationToken).ConfigureAwait(false);

            foreach (var (path, why) in twice)
            {
                var file = Path.Combine(worktree, path);
                var oldEntry = atFromEntries.GetValueOrDefault(path);
                var newEntry = atToEntries.GetValueOrDefault(path);

                // The agent's copy is a link, or reached through one - its directory turned into one - and is never read or
                // written through it: what a merge wrote there would land outside its worktree.
                var isLink = KindOf(path) == PathKind.Link;
                var agent = isLink ? default : await IdentityAsync(worktree, file, cancellationToken).ConfigureAwait(false);
                var offer = await changes.OfferAsync(
                    policy,
                    new TwoChangeAsk(
                        path,
                        atFrom[path].Blob is { } held ? new TwoChangeAncestor.Committed(held, Bit(oldEntry), oldEntry is { IsLink: true }) : null,
                        new TwoChangeSide(new GitContent.Blob(atTo[path].Blob!), Bit(newEntry), newEntry is { IsLink: true }),
                        new TwoChangeSide(new GitContent.File(file), agent.Executable, isLink),
                        worktree),
                    cancellationToken).ConfigureAwait(false);

                weighed.Add((offer, why, isLink ? [] : [new MergeTarget(file, AgentTreeName, agent, worktree)]));
            }
        }

        // The arm registry merged by arm is judged as a registry of the agent's worktree as the move leaves it: each path it
        // takes as the new base holds it, and each merge - read only where the registry cites it.
        await JudgeAsync(
            changes,
            policy,
            weighed,
            worktree,
            RebaseWriter,
            () => TreeAfter.Moved(gitClient, worktree, taken.Select(path => (path, atTo[path].Blob)), []),
            cancellationToken).ConfigureAwait(false);

        // A clean merge that was asked for - or the arm registry's, which reads as one - is taken, and any other ends the
        // path's refusal with what a merge of it gives.
        var merged = new List<MergedPath>();
        var shown = new List<string>();
        var mergeable = new List<string>();
        var conflicting = new List<string>();

        foreach (var (offer, why, into) in weighed)
        {
            if (TwoChanges.Taken(policy, offer))
            {
                merged.Add(offer.Into(into));
                continue;
            }

            refused.Add((offer.Path, offer.After(why)));
            shown.AddRange(offer.Shown);

            if (offer.IsClean)
            {
                mergeable.Add(offer.Path);
            }
            else if (offer.Conflicts)
            {
                conflicting.Add(offer.Path);
            }
        }

        // What comes in never goes over anything of the agent's: git writes over a file or a link where a path it writes
        // needs a directory, removes a directory, with all it holds, where it writes a file, and hides all a directory holds
        // where it writes a submodule's entry its base did not hold - a submodule's own checkout it leaves alone. What it
        // writes over that the agent holds as its base did is taken with it; a path refused on its own line already says why.
        var takenPaths = taken.ToHashSet(StringComparer.Ordinal);
        var settledThere = settledHere.ToHashSet(StringComparer.Ordinal);
        var refusedPaths = refused.Select(refusal => refusal.Path).ToHashSet(StringComparer.Ordinal);
        IReadOnlyList<(string Path, bool AsFile)> room = [.. taken.Where(path => !atTo[path].IsNothing).Select(path => (path, OverDirectory(path)))];
        var ways = InTheWay(worktree, room, takenPaths)
            .Where(way => !refusedPaths.Contains(way.Own))
            .ToList();

        foreach (var way in ways.Where(way => !way.Below).DistinctBy(way => way.Own))
        {
            refused.Add((way.Own, settledThere.Contains(way.Own)
                ? $"'{way.Own}' was declared settled, and the main tree committed '{way.Written}' under it since the agent's base {at}, which needs a directory "
                    + "there, so it cannot stay as the agent's change: reconcile it by hand, and run again without --settled for it"
                : shared.Of(way.Own) is not null
                    ? $"'{way.Own}' is shared with the main tree - handed to the agent, or folded - and the main tree committed '{way.Written}' under it since "
                        + $"the agent's base {at}, which needs a directory there: refresh-agent hands it what the main tree holds there first"
                    : $"'{way.Own}': the agent made it, and the main tree committed '{way.Written}' under it since the agent's base {at}, which needs a "
                        + "directory there: move it aside, and run again"));
        }

        foreach (var written in ways.Where(way => way.Below).GroupBy(way => way.Written, StringComparer.Ordinal))
        {
            var below = written.Select(way => way.Own).Distinct(StringComparer.Ordinal).ToList();
            var sharedBelow = below.Where(path => shared.Of(path) is not null).ToList();
            var settledBelow = below.Where(settledThere.Contains).ToList();
            var ownBelow = below.Except(sharedBelow).Except(settledBelow).ToList();
            var file = atTo[written.Key].Blob is not null;
            var there = $"'{written.Key}': the main tree committed {(file ? "a file" : "a submodule's entry")} there since the agent's base {at}";
            var lost = file ? "remove" : "hide from git";

            if (ownBelow.Count > 0)
            {
                refused.Add((written.Key, $"{there}, where the agent's worktree holds a directory with files of its own - {Names.All(ownBelow)} - that writing "
                    + $"it would {lost}: move them aside, and run again"));
            }

            if (sharedBelow.Count > 0)
            {
                refused.Add((written.Key, $"{there}, where the agent shares {Names.All(sharedBelow)} with the main tree, which writing it would {lost}: "
                    + "refresh-agent hands it what the main tree holds there first"));
            }

            if (settledBelow.Count > 0)
            {
                refused.Add((written.Key, $"{there}, and writing it would {lost} {Names.All(settledBelow)}, declared settled: reconcile them by hand, and "
                    + "run again without --settled for them"));
            }
        }

        // A file renamed in case alone comes in only with its old name, which git removes as it writes the new. Where the
        // agent's worktree holds the old name and the agent keeps it - declared settled, shared, or its own change, a shared
        // file it changed among them, which no refresh hands it - writing the new name would write over it, both names
        // being one file there. Where it holds nothing there - unless the move being finished removed it, writing the new
        // name last, as its record says - the two are a rename and a deletion of one file: said in words that put the old
        // name back, deleting the new after only where the agent's session deleted the old, so a removal of the move's the
        // record missed - a move killed between git and its record - costs a refusal, never a file. A shared old name is
        // never taken, so never removed by a move: missing, it is the agent's deletion.
        var renamedOver = renamed.Where(rename => takenPaths.Contains(rename.Key) && !takenPaths.Contains(rename.Value)).ToList();
        var sharedChanged = (await EditedAsync(worktree, from, seed, [.. renamedOver.Select(rename => rename.Value).Where(old => shared.Of(old) is not null)], cancellationToken)
            .ConfigureAwait(false)).ToHashSet(StringComparer.Ordinal);

        foreach (var (path, old) in renamedOver)
        {
            var renaming = $"'{path}': the main tree committed it since the agent's base {at}, renaming '{old}' in case alone";

            if (KindOf(old) != PathKind.None)
            {
                refused.Add((path, $"{renaming}, and the agent's worktree finds both names as one file, so writing it would write over '{old}', "
                    + (settledThere.Contains(old) ? "declared settled: fold it into the main tree first, and run again without --settled for it"
                        : shared.Of(old) is not null && !sharedChanged.Contains(old) ? $"which the agent shares with the main tree: refresh-agent hands it what the main tree holds at '{path}' first"
                        : "which the agent changed: fold it into the main tree first, and run again")));
            }
            else if (!removedByTheMove.Contains(old))
            {
                refused.Add((path, $"{renaming}, which the agent's worktree no longer holds - a rename and a deletion of one file, which a move cannot both keep: "
                    + (shared.Of(old) is not null ? "fold the deletion into the main tree, commit it there, and run again"
                        : $"put it back with git checkout HEAD -- '{old}' in the agent's worktree and run again, and only where the agent's session deleted it, "
                            + $"delete '{path}' once the base has moved")));
            }
        }

        foreach (var stray in settledPaths.Where(path => !settledHere.Contains(path, StringComparer.Ordinal)).Order(StringComparer.Ordinal))
        {
            refused.Add((stray, $"--settled '{stray}' names no path the agent changed that the main tree committed a change to since, so it settles nothing: check its spelling"));
        }

        // A path named to be merged that the two commits hold differently and has nothing to merge at is let stand, so the
        // command line that finishes a stopped move runs whatever that move wrote; one they hold alike is the misspelling it
        // most likely is.
        var differing = committed.ToHashSet(StringComparer.Ordinal);

        foreach (var stray in policy.NamedAsText().Where(path => !differing.Contains(path)))
        {
            refused.Add((stray, $"{FoldAllowances.MergeOption} '{stray}' names no path the agent changed that the main tree committed a change to since, so it merges nothing: check its spelling"));
        }

        refused.AddRange(policy.NamedNeverMerged());

        // A file or a submodule's entry where the old base held a directory is written once what was below it is gone, and
        // a file renamed in case alone once its old name is - taken with it, or refused above: written first, removing the
        // old name would remove it.
        var last = taken.Where(path => (atFrom[path].IsDirectory && atTo[path] is { IsNothing: false, IsDirectory: false }) || renamed.ContainsKey(path)).ToList();

        return new RebasePlan
        {
            Taken = taken,
            Kept = kept,
            AlreadyThere = already,
            Settled = settledHere,
            Merged = merged,
            Refusals = [.. refused.OrderBy(refusal => refusal.Path, StringComparer.Ordinal).Select(refusal => refusal.Why)],
            Shown = shown,
            Mergeable = mergeable,
            Conflicting = conflicting,
            Written = [.. taken.Except(last, StringComparer.Ordinal)],
            WrittenLast = last,
            RenamedFrom = [.. renamed.Where(rename => takenPaths.Contains(rename.Key) && takenPaths.Contains(rename.Value)).Select(rename => rename.Value)],
            Held = Among(weighedThere, taken),
            Room = room,
        };
    }

    /// <summary>
    /// Each path of <paramref name="committed"/> the new base holds that, where <paramref name="worktree"/>'s file system
    /// finds a name in any case, names the same file as a path the old base held and the new base does not: that file
    /// renamed in case alone, each with its old name. Empty where names are told apart by case.
    /// </summary>
    private Dictionary<string, string> RenamedInCase(
        string worktree,
        IReadOnlyList<string> committed,
        IReadOnlyDictionary<string, GitHeld> atFrom,
        IReadOnlyDictionary<string, GitHeld> atTo)
    {
        var names = PathCase.In(_fileSystem, worktree);
        var renamed = new Dictionary<string, string>(StringComparer.Ordinal);

        if (names.Equals("a", "A"))
        {
            var old = committed.Where(path => !atFrom[path].IsNothing && atTo[path].IsNothing).ToLookup(path => path, names);

            foreach (var path in committed.Where(path => atFrom[path].IsNothing && !atTo[path].IsNothing))
            {
                if (old[path].FirstOrDefault(other => other != path) is { } before)
                {
                    renamed[path] = before;
                }
            }
        }

        return renamed;
    }

    /// <summary>
    /// How each tree spells each file among <paramref name="files"/> - paths the fold weighs that differ in case alone, one
    /// file where the agent's worktree finds a name in any case - the agent renamed in case alone: which the agent's git
    /// index spells otherwise than its base does, found in any case. Each tree's spelling is its git index's, where it holds
    /// the file under one spelling - a rename git made in the index alone leaves a directory's name on disk as it was - and
    /// otherwise its file system's. Keyed by each such path; empty where there is none.
    /// </summary>
    /// <param name="roots">Both trees' roots.</param>
    /// <param name="answers">What git answers of the main tree in this measuring.</param>
    /// <param name="files">Each such file's paths.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    private async Task<IReadOnlyDictionary<string, Spellings>> RenamedInCaseByTheAgentAsync(
        Roots roots,
        MainTreeAnswers answers,
        IReadOnlyList<IGrouping<string, string>> files,
        CancellationToken cancellationToken)
    {
        var spellings = new Dictionary<string, Spellings>(StringComparer.Ordinal);

        if (files.Count == 0)
        {
            return spellings;
        }

        var based = await answers.BaseAsync([.. files.SelectMany(file => file)]).ConfigureAwait(false);
        var inAgent = InAnyCase(await _gitClient.ListIndexAsync(roots.Agent, cancellationToken).ConfigureAwait(false));
        var inMain = InAnyCase(await _gitClient.ListIndexAsync(roots.Main, cancellationToken).ConfigureAwait(false));

        foreach (var file in files)
        {
            var agent = Indexed(inAgent, file.Key) ?? PathCase.Spelled(_fileSystem, roots.Agent, file.Key);
            var before = file.Select(path => based.TryGetValue(path, out var entry) ? entry.Spelling : null).FirstOrDefault(spelling => spelling is not null);

            if (agent is not null && before is not null && agent != before)
            {
                var indexed = Indexed(inMain, file.Key);
                var spelled = new Spellings(agent, indexed ?? PathCase.Spelled(_fileSystem, roots.Main, file.Key), indexed);

                foreach (var path in file)
                {
                    spellings[path] = spelled;
                }
            }
        }

        return spellings;
    }

    /// <summary>
    /// The paths among <paramref name="paths"/> that differ in case alone, grouped: each group one file where
    /// <paramref name="worktree"/>'s file system finds a name in any case, and none where it tells names apart by case.
    /// </summary>
    /// <param name="worktree">The agent's worktree.</param>
    /// <param name="paths">The paths.</param>
    private List<IGrouping<string, string>> OneFileEach(string worktree, IReadOnlyList<string> paths)
        => [.. paths.GroupBy(path => path, PathCase.In(_fileSystem, worktree)).Where(file => file.Count() > 1)];

    /// <summary>
    /// The one name each of <paramref name="files"/> is weighed under, by each of its names: the main tree's, as its git index
    /// spells the file, or its file system where the index holds it under no one spelling; and where that is none of its
    /// names, the first of them. The one rule of it, for a fold and a refresh alike.
    /// </summary>
    /// <param name="main">The main checkout's root.</param>
    /// <param name="files">Each file's paths, which differ in case alone (<see cref="OneFileEach"/>).</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    private async Task<Dictionary<string, string>> OneNameEachAsync(string main, IReadOnlyList<IGrouping<string, string>> files, CancellationToken cancellationToken)
    {
        var weighedAs = new Dictionary<string, string>(StringComparer.Ordinal);

        if (files.Count == 0)
        {
            return weighedAs;
        }

        var inMain = InAnyCase(await _gitClient.ListIndexAsync(main, cancellationToken).ConfigureAwait(false));

        foreach (var file in files)
        {
            var spelled = Indexed(inMain, file.Key) ?? PathCase.Spelled(_fileSystem, main, file.Key);
            var name = file.FirstOrDefault(path => path == spelled) ?? file.First();

            foreach (var path in file)
            {
                weighedAs[path] = name;
            }
        }

        return weighedAs;
    }

    /// <summary>A git index's entries, found by path in any case.</summary>
    /// <param name="index">The entries.</param>
    private static ILookup<string, GitIndexEntry> InAnyCase(IReadOnlyList<GitIndexEntry> index) => index.ToLookup(entry => entry.Path, StringComparer.OrdinalIgnoreCase);

    /// <summary>How <paramref name="index"/> spells <paramref name="path"/>, found in any case and at any stage, where it holds it under one spelling; null otherwise.</summary>
    /// <param name="index">A git index's entries, found by path in any case.</param>
    /// <param name="path">The path.</param>
    private static string? Indexed(ILookup<string, GitIndexEntry> index, string path)
        => index[path].Select(entry => entry.Path).Distinct(StringComparer.Ordinal).ToList() is [var one] ? one : null;

    /// <summary>
    /// The files among <paramref name="renamed"/> - each the agent renamed in case alone, its paths none reached through a
    /// link - that the main tree's git index spells otherwise, where each tree holds the file and the main
    /// tree too finds a name in any case: a rename a fold cannot write, since the main tree's git goes on naming the file
    /// as it does. Each such file's paths, and its refusal, once, by the agent's spelling, naming the git mv -f that makes
    /// the rename there - forced, since git finds the new name taken where the repository does not say it ignores case.
    /// </summary>
    /// <param name="roots">Both trees' roots.</param>
    /// <param name="spellings">How each tree spells each such file.</param>
    /// <param name="renamed">What both trees hold at each such path.</param>
    private (IReadOnlySet<string> Paths, IReadOnlyList<(string Path, string Why)> Refusals) RenamedByTheAgentInCase(
        Roots roots,
        IReadOnlyDictionary<string, Spellings> spellings,
        IReadOnlyList<Look> renamed)
    {
        var paths = new HashSet<string>(StringComparer.Ordinal);
        var refusals = new List<(string Path, string Why)>();

        if (renamed.Count == 0 || !PathCase.In(_fileSystem, roots.Main).Equals("a", "A"))
        {
            return (paths, refusals);
        }

        foreach (var file in renamed.GroupBy(look => look.Path, StringComparer.OrdinalIgnoreCase))
        {
            var spelled = spellings[file.Key];

            if (spelled.IndexedInMain is { } named
                && named != spelled.Agent
                && _fileSystem.KindOf(Path.Combine(roots.Agent, spelled.Agent)) == PathKind.File
                && _fileSystem.KindOf(Path.Combine(roots.Main, named)) == PathKind.File)
            {
                paths.UnionWith(file.Select(look => look.Path));
                refusals.Add((spelled.Agent, $"'{spelled.Agent}': the agent renamed '{named}' to it in case alone, which a fold cannot write - the main tree finds a name "
                    + $"in any case, and its git would go on naming the file '{named}': run git mv -f '{named}' '{spelled.Agent}' in the main tree, then fold again"));
            }
        }

        return (paths, refusals);
    }

    /// <summary>
    /// What the agent holds of its own that handing it <paramref name="handable"/> would write over or through - a file or a
    /// link where a file handed needs a directory, and what a directory holds where a file handed stands in its place - each
    /// once; what the hand-over itself deletes is in the way of nothing.
    /// </summary>
    /// <param name="worktree">The agent's worktree.</param>
    /// <param name="handable">What it would be handed.</param>
    /// <exception cref="IOException">A path could not be looked at.</exception>
    public IReadOnlyList<string> InTheWayOfHanding(string worktree, Handable handable)
    {
        ArgumentNullException.ThrowIfNull(handable);

        return [.. WaysOfHanding(worktree, handable).Select(way => way.Own).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }

    /// <summary>What of the agent's own handing it <paramref name="handable"/> would write over or through, each with the path handed it is in the way of.</summary>
    /// <param name="worktree">The agent's worktree.</param>
    /// <param name="handable">What it would be handed.</param>
    /// <exception cref="IOException">A path could not be looked at.</exception>
    private List<InTheWayOf> WaysOfHanding(string worktree, Handable handable)
        => InTheWay(worktree, [.. handable.Files.Select(path => (path, true))], handable.Deletions.ToHashSet(StringComparer.Ordinal));

    /// <summary>
    /// What of the agent's own writing <paramref name="written"/> into its worktree would go over or through, each with the
    /// path written it is in the way of: above it, the first part of its path that is a file or a link where it needs a
    /// directory; below it, where it is written as a file and the worktree holds a directory there, everything that
    /// directory holds - every file, and every link to a directory, which a walk never follows. What
    /// <paramref name="replaced"/> names the same writing replaces, and is in the way of nothing.
    /// </summary>
    /// <param name="worktree">The agent's worktree.</param>
    /// <param name="written">Each path written, and whether it is written as a file.</param>
    /// <param name="replaced">The paths the same writing replaces or removes.</param>
    /// <exception cref="IOException">A path could not be looked at.</exception>
    private List<InTheWayOf> InTheWay(string worktree, IReadOnlyList<(string Path, bool AsFile)> written, IReadOnlySet<string> replaced)
    {
        var found = new List<InTheWayOf>();

        foreach (var (path, asFile) in written)
        {
            var above = PathKind.Directory;

            foreach (var part in Leading(path))
            {
                above = _fileSystem.KindOf(Path.Combine(worktree, part));

                if (above == PathKind.Directory)
                {
                    continue;
                }

                if (above != PathKind.None && !replaced.Contains(part))
                {
                    found.Add(new InTheWayOf(part, path, Below: false));
                }

                break;
            }

            var directory = Path.Combine(worktree, path);

            // Below anything else the worktree holds nothing, and what a link leads to is never looked at.
            if (asFile && above == PathKind.Directory && _fileSystem.KindOf(directory) == PathKind.Directory)
            {
                found.AddRange(_fileSystem.EnumerateFiles(directory, recursive: true)
                    .Concat(_fileSystem.EnumerateDirectoryLinks(directory))
                    .Select(held => $"{path}/{PathContainment.Forward(Path.GetRelativePath(directory, held))}")
                    .Where(held => !replaced.Contains(held))
                    .Order(StringComparer.Ordinal)
                    .Select(held => new InTheWayOf(held, path, Below: true)));
            }
        }

        return found;
    }

    /// <summary>The paths of the directories <paramref name="path"/> lies in, outermost first: <c>a</c> and <c>a/b</c> for <c>a/b/c</c>.</summary>
    private static IEnumerable<string> Leading(string path)
    {
        for (var slash = path.IndexOf('/'); slash > 0; slash = path.IndexOf('/', slash + 1))
        {
            yield return path[..slash];
        }
    }

    /// <summary>
    /// Which of <paramref name="paths"/> the agent changed: its copy is not what it shares with the main tree - a file with
    /// other content or mode, absent where a file was, or a file where none was - or, for a path it shares nothing for,
    /// differs from its base as git status compares, or is a file its base does not hold. Handing the main tree's over any
    /// of these would undo the agent's work unseen. A path its worktree finds only as a file of another case - one the main
    /// tree renamed in case alone, where names are found in any case - is that file: the agent's change only where the file is,
    /// and its deletion where the agent deleted it.
    /// </summary>
    /// <param name="worktree">The agent's worktree.</param>
    /// <param name="baseCommit">The commit it was made from.</param>
    /// <param name="seed">What it shares with the main tree.</param>
    /// <param name="paths">The paths to ask about.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    public Task<IReadOnlyList<string>> EditedAsync(string worktree, string baseCommit, SeedRecord seed, IReadOnlyList<string> paths, CancellationToken cancellationToken)
        => DiffersAsync(worktree, baseCommit, seed, paths, movedSinceBase: null, cancellationToken);

    /// <summary>
    /// Which of <paramref name="paths"/> the tree at <paramref name="tree"/> - the agent's worktree or the main tree - holds
    /// otherwise than the agent shares with the main tree: not what its seed records both trees held - a file with other
    /// content or mode, absent where a file was, or a file where none was - or, for a path it shares nothing for, not what
    /// the agent's base holds, as git status compares, or a file its base does not hold.
    /// </summary>
    /// <param name="tree">The tree to ask about.</param>
    /// <param name="baseCommit">The commit the agent's worktree was made from.</param>
    /// <param name="seed">What the agent shares with the main tree.</param>
    /// <param name="paths">The paths to ask about.</param>
    /// <param name="movedSinceBase">
    /// What git already said the main tree changes since the base, whose own new name for a file is a change of it; null for
    /// the agent's worktree, of which it is asked, and where a name the main tree alone gave a file is no change of the agent's.
    /// </param>
    /// <param name="cancellationToken">Stops the reading.</param>
    private async Task<IReadOnlyList<string>> DiffersAsync(
        string tree,
        string baseCommit,
        SeedRecord seed,
        IReadOnlyList<string> paths,
        IReadOnlySet<string>? movedSinceBase,
        CancellationToken cancellationToken)
    {
        var shared = new Baselines(seed, PathCase.In(_fileSystem, tree));
        var differs = new List<string>();
        var unseeded = new List<(string Path, Side Side)>();

        foreach (var path in paths)
        {
            // A link the tree holds at the path differs, as a change of its own.
            if (await HoldsAsync(tree, path, cancellationToken).ConfigureAwait(false) is not { } side)
            {
                differs.Add(path);
            }
            else if (shared.Of(path) is { } baseline)
            {
                if (side != baseline)
                {
                    differs.Add(path);
                }
            }
            else
            {
                unseeded.Add((path, side));
            }
        }

        if (unseeded.Count > 0)
        {
            var based = await _gitClient.HeldAtAsync(tree, baseCommit, [.. unseeded.Select(entry => entry.Path)], cancellationToken).ConfigureAwait(false);
            var otherwise = movedSinceBase is null
                ? await SpelledOtherwiseAsync(tree, baseCommit, seed, [.. unseeded.Where(entry => based[entry.Path].IsNothing).Select(entry => entry.Path)], cancellationToken)
                    .ConfigureAwait(false)
                : new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
            IReadOnlySet<string> moved = movedSinceBase ?? (otherwise.Count > 0 || unseeded.Any(entry => !based[entry.Path].IsNothing && !based[entry.Path].IsDirectory)
                ? await _gitClient.ListChangedSinceAsync(tree, baseCommit, cancellationToken).ConfigureAwait(false)
                : new HashSet<string>(StringComparer.Ordinal));

            // A file or a submodule its base holds differs where git says the tree moved from it, its deletion included -
            // and below a link, whatever git, which may look through it, says; a directory its base holds, whose files are
            // weighed path by path, differs where a file stands in its place; and a path its base holds nothing at differs
            // where anything is there - but one that is a file shared or held at the base under another case, which differs as
            // that file does, its deletion included, or where git holds it by the new name, the agent having renamed it itself.
            differs.AddRange(unseeded
                .Where(entry => based[entry.Path] switch
                {
                    { IsNothing: true } when otherwise.TryGetValue(entry.Path, out var names) => moved.Contains(entry.Path)
                        || names.All(name => shared.Of(name) is { } baseline ? entry.Side != baseline : moved.Contains(name)),
                    { IsNothing: true } => entry.Side.Kind != Kind.Absent,
                    { IsDirectory: true } => entry.Side.Kind == Kind.File,
                    _ => moved.Contains(entry.Path) || (entry.Side.Kind == Kind.Absent && UnfollowedFiles.IsBelowLink(_fileSystem, tree, entry.Path)),
                })
                .Select(entry => entry.Path));
        }

        return [.. differs.Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// The other names of each of <paramref name="paths"/> that differ from it in case alone, where <paramref name="tree"/>
    /// finds a name in any case: those the agent shares, or where it shares none, those its base holds a file by. A path with
    /// no such name is not in it, and nothing is asked of git where names are told apart by case or every one is shared.
    /// </summary>
    /// <param name="tree">The agent's worktree.</param>
    /// <param name="baseCommit">The commit it was made from.</param>
    /// <param name="seed">What it shares with the main tree.</param>
    /// <param name="paths">Paths it shares nothing for and its base holds nothing at.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    private async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> SpelledOtherwiseAsync(
        string tree,
        string baseCommit,
        SeedRecord seed,
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken)
    {
        var otherwise = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

        if (paths.Count == 0)
        {
            return otherwise;
        }

        var names = PathCase.In(_fileSystem, tree);

        if (!names.Equals("a", "A"))
        {
            return otherwise;
        }

        var shared = seed.Weighed.ToLookup(path => path, names);
        var unshared = new List<string>();

        foreach (var path in paths)
        {
            if (shared.Contains(path))
            {
                otherwise[path] = [.. shared[path]];
            }
            else
            {
                unshared.Add(path);
            }
        }

        if (unshared.Count > 0)
        {
            var based = (await _gitClient.ListFilesAtCommitAsync(tree, baseCommit, cancellationToken).ConfigureAwait(false))
                .Where(name => name.IsUtf8)
                .Select(name => name.Text)
                .ToLookup(path => path, names);

            foreach (var path in unshared.Where(based.Contains))
            {
                otherwise[path] = [.. based[path]];
            }
        }

        return otherwise;
    }

    /// <summary>
    /// Of <paramref name="paths"/>, those that are the agent's own change: each it shares no baseline for, and each it no
    /// longer holds as both trees held it - a copy it was handed and left alone is not its change. One look at each path
    /// it shares; the one owner of that rule, for every reader of the agent's own work (<see cref="OwnWorkAsync"/>,
    /// <see cref="DiscardedAsync"/>).
    /// </summary>
    /// <param name="worktree">The agent's worktree.</param>
    /// <param name="seed">What it shares with the main tree.</param>
    /// <param name="paths">The paths to ask about, in the order answered.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    private async Task<IReadOnlyList<string>> OwnAmongAsync(string worktree, SeedRecord seed, IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        var shared = new Baselines(seed, PathCase.In(_fileSystem, worktree));
        var own = new List<string>();

        foreach (var path in paths)
        {
            Work.Step();

            // A link the agent holds there is its own change.
            if (shared.Of(path) is not { } baseline || await HoldsAsync(worktree, path, cancellationToken).ConfigureAwait(false) != baseline)
            {
                own.Add(path);
            }
        }

        return own;
    }

    /// <summary>
    /// Which of <paramref name="paths"/> the agent already holds as the main tree does - both files and the same file, or
    /// both absent - told of what was weighed there, never of a second reading of it: what is then recorded as shared is what
    /// was compared. A link the agent holds never is that: it is no copy of anything, and is the agent's own change to name.
    /// </summary>
    /// <param name="main">The main checkout's root.</param>
    /// <param name="worktree">The agent's worktree.</param>
    /// <param name="paths">The paths, relative to the tree.</param>
    /// <param name="held">What the worktree held at each when it was weighed (<see cref="HoldingAsync"/>).</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    public async Task<IReadOnlySet<string>> HeldAlikeAsync(
        string main,
        string worktree,
        IEnumerable<string> paths,
        IReadOnlyDictionary<string, FileIdentity?> held,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(held);

        var alike = new HashSet<string>(StringComparer.Ordinal);

        foreach (var path in paths)
        {
            var copy = held.TryGetValue(path, out var file)
                ? new Side(file is null ? Kind.Absent : Kind.File, file)
                : await HoldsAsync(worktree, path, cancellationToken).ConfigureAwait(false);

            if (copy is not null && copy == await HoldsAsync(main, path, cancellationToken).ConfigureAwait(false))
            {
                alike.Add(path);
            }
        }

        return alike;
    }

    /// <summary>
    /// What the tree at <paramref name="root"/> holds at <paramref name="path"/> (<see cref="SideAsync"/>): none below a
    /// link, where nothing is looked at, and null where it holds a link itself, which is neither the file it leads to nor
    /// an absence.
    /// </summary>
    /// <param name="root">The tree.</param>
    /// <param name="path">The path, relative to the tree.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    private async Task<Side?> HoldsAsync(string root, string path, CancellationToken cancellationToken)
        => KindIn(root, path) switch
        {
            PathKind.Link => null,
            PathKind.None => new Side(Kind.Absent, null),
            _ => await SideAsync(root, Path.Combine(root, path), cancellationToken).ConfigureAwait(false),
        };

    /// <summary>
    /// What the tree at <paramref name="root"/> holds at <paramref name="path"/> itself: nothing below a link, where nothing
    /// is looked at, whatever the link leads to.
    /// </summary>
    /// <param name="root">The tree.</param>
    /// <param name="path">The path, relative to the tree.</param>
    internal PathKind KindIn(string root, string path)
        => UnfollowedFiles.IsBelowLink(_fileSystem, root, path) ? PathKind.None : _fileSystem.KindOf(Path.Combine(root, path));

    /// <summary>
    /// What the main tree holds at <paramref name="path"/>, as what it hands an agent is sorted, and the link where it is
    /// one. Below a symbolic link it holds nothing, as git has it, which looks beyond none. A path below a junction is that
    /// junction's, which is a link itself: git looks through one as nothing here does, so what it sees there is neither a
    /// file to hand nor a deletion.
    /// </summary>
    /// <param name="fileSystem">The file system the tree is on.</param>
    /// <param name="main">The main checkout's root.</param>
    /// <param name="path">The path, relative to the tree.</param>
    internal static (PathKind Kind, string Link) Handing(IFileSystem fileSystem, string main, string path)
        => UnfollowedFiles.LinkOnTheWay(fileSystem, main, Path.Combine(main, path), itself: false) is not { } link
                ? (fileSystem.KindOf(Path.Combine(main, path)), path)
            : fileSystem.SymbolicLinkTarget(link) is not null ? (PathKind.None, path)
            : (PathKind.Link, Named(main, link));

    /// <summary>Whether the file at <paramref name="path"/> could be run - its execute bit set - where the platform keeps one (<see cref="IFilePermissions.KeepsExecutable"/>).</summary>
    /// <param name="path">A file.</param>
    public bool IsExecutable(string path) => _permissions.KeepsExecutable && _permissions.IsRecordedExecutable(path);

    /// <summary>
    /// What a move of the base of the agent at <paramref name="worktree"/> would lose of its work in the submodules it may change: every file of one that the new base records at another
    /// commit, changed by the agent and not as that commit holds it. None where it may change none.
    /// </summary>
    /// <param name="worktree">The agent's worktree.</param>
    /// <param name="from">Its base.</param>
    /// <param name="to">The commit its base goes to.</param>
    /// <param name="cancellationToken">Stops git.</param>
    public async Task<IReadOnlyList<string>> MendsAMoveLosesAsync(string worktree, string from, string to, CancellationToken cancellationToken)
    {
        var moving = new HashSet<string>(StringComparer.Ordinal);

        foreach (var submodule in _gitClient.Mended)
        {
            if (await _gitClient.CommitInAsync(worktree, from, submodule, cancellationToken).ConfigureAwait(false) != await _gitClient.CommitInAsync(worktree, to, submodule, cancellationToken).ConfigureAwait(false))
            {
                moving.Add(submodule);
            }
        }

        if (moving.Count == 0)
        {
            return [];
        }

        List<string> changed = [.. (await AgentChangedAsync(worktree, [], "what a move of its base loses cannot be told", cancellationToken).ConfigureAwait(false))
            .Where(path => _gitClient.RepositoryOf(path) is { } submodule && moving.Contains(submodule))];
        var alike = await _gitClient.ListHeldAsAtAsync(worktree, to, [.. changed.Where(path => _fileSystem.KindOf(Path.Combine(worktree, path)) == PathKind.File)], cancellationToken).ConfigureAwait(false);
        var gone = await _gitClient.ListEntriesAtAsync(worktree, to, changed, cancellationToken).ConfigureAwait(false);

        // One the agent took away is lost only where the new commit still holds it.
        return [.. changed.Where(path => !alike.Contains(path) && (gone.ContainsKey(path) || _fileSystem.KindOf(Path.Combine(worktree, path)) != PathKind.None))];
    }

    /// <summary>
    /// Every path a fold of the agent weighs: each its status lists, and each it shares with the main tree, whether its
    /// status lists it or not - one it put back as its base holds leaves its status, and is still its change to fold.
    /// </summary>
    private async Task<IReadOnlyList<string>> CandidatesAsync(string worktree, SeedRecord? seed, IReadOnlyList<string> floor, string consequence, CancellationToken cancellationToken, ISet<string>? floored = null)
        => [.. (await AgentChangedAsync(worktree, floor, consequence, cancellationToken, floored).ConfigureAwait(false))
            .Concat((seed?.Weighed ?? []).Where(path => !TreeFloor.Covers(floor, path)))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)];

    /// <summary>
    /// Every path the worktree holds that a fold of the agent would weigh - each its status lists, and each its seed
    /// record shares with the main tree - less the floor, and less what it shares and still holds as both trees held
    /// them (<see cref="OwnAmongAsync"/>): the paths its work is not yet folded under, as the continuation record lists
    /// them beside the paths its folds wrote (<see cref="Flow.FoldLedger"/>), and what a seed is refused over. What the harness handed it and it left
    /// alone is never its change, whatever its status lists; one it put back as its base holds is. The one rule of what an
    /// agent's change is, asked alike by the fold, the record and the seed: a file git ignores that it was handed and
    /// changed since is its change as any other is.
    /// </summary>
    /// <param name="worktree">The agent's worktree, which must be its own registered worktree.</param>
    /// <param name="seed">What it shares with the main tree, where it was ever seeded.</param>
    /// <param name="floor">The paths never moved between trees.</param>
    /// <param name="consequence">What cannot be done where the worktree cannot be read, as the failure says it.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    public async Task<IReadOnlyList<string>> OwnWorkAsync(string worktree, SeedRecord? seed, IReadOnlyList<string> floor, string consequence, CancellationToken cancellationToken)
    {
        var weighed = await CandidatesAsync(worktree, seed, floor, consequence, cancellationToken).ConfigureAwait(false);
        return seed is null ? weighed : await OwnAmongAsync(worktree, seed, weighed, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Of what <paramref name="handable"/> would write over in the agent's worktree, each path the agent changed or made
    /// (<see cref="EditedAsync"/>) and does not hold as the main tree does already: a file of its own making that git ignores
    /// among them, which no status lists and no fold takes, and which a hand-over would lose all the same.
    /// </summary>
    /// <param name="main">The main checkout's root.</param>
    /// <param name="worktree">The agent's worktree.</param>
    /// <param name="baseCommit">The commit it was made from.</param>
    /// <param name="seed">What it shares with the main tree.</param>
    /// <param name="handable">What is to be handed.</param>
    /// <param name="held">What the worktree held at each of its paths when it was weighed (<see cref="HoldingAsync"/>).</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    public async Task<IReadOnlyList<string>> OwnUnderAsync(
        string main,
        string worktree,
        string baseCommit,
        SeedRecord seed,
        Handable handable,
        IReadOnlyDictionary<string, FileIdentity?> held,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(handable);

        var edited = await EditedAsync(worktree, baseCommit, seed, [.. handable.Deletions, .. handable.Files], cancellationToken).ConfigureAwait(false);
        var alike = await HeldAlikeAsync(main, worktree, edited, held, cancellationToken).ConfigureAwait(false);

        return [.. edited.Where(path => !alike.Contains(path))];
    }

    /// <summary>
    /// What deleting the agent with its work discarded loses, as it is listed: every path its status lists, a copy it was
    /// handed among them, and every change of its own to a path it was handed that its status does not list
    /// (<see cref="OwnAmongAsync"/>). A file git ignores that it was never handed is lost with the worktree and is not among
    /// them: a build's outputs are such files, and would hide the rest.
    /// </summary>
    /// <param name="worktree">The agent's worktree.</param>
    /// <param name="seed">What it shares with the main tree, where it was ever seeded.</param>
    /// <param name="floor">The paths never moved between trees.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    public async Task<IReadOnlyList<string>> DiscardedAsync(string worktree, SeedRecord? seed, IReadOnlyList<string> floor, CancellationToken cancellationToken)
    {
        var listed = await AgentChangedAsync(worktree, floor, "what the agent changed cannot be told", cancellationToken).ConfigureAwait(false);

        if (seed is null)
        {
            return listed;
        }

        var known = listed.ToHashSet(StringComparer.Ordinal);
        var unlisted = await OwnAmongAsync(worktree, seed, [.. seed.Weighed.Where(path => !known.Contains(path) && !TreeFloor.Covers(floor, path))], cancellationToken).ConfigureAwait(false);

        return unlisted.Count == 0 ? listed : [.. listed.Concat(unlisted).Order(StringComparer.Ordinal)];
    }

    /// <summary>Whether a commit's entry is one that can be run, where the platform keeps such a bit (<see cref="IFilePermissions.KeepsExecutable"/>).</summary>
    private bool Bit(GitEntry? entry) => _permissions.KeepsExecutable && entry is { IsExecutable: true };

    /// <summary>
    /// The link <paramref name="path"/> in the tree at <paramref name="root"/> is, or lies below, relative to the tree; null
    /// where it is none and lies below none. What a link leads to is not the path git names, and is never looked at.
    /// </summary>
    /// <param name="fileSystem">The file system the tree is on.</param>
    /// <param name="root">The tree.</param>
    /// <param name="path">The path, relative to the tree.</param>
    internal static string? LinkOf(IFileSystem fileSystem, string root, string path)
        => UnfollowedFiles.LinkOnTheWay(fileSystem, root, Path.Combine(root, path), itself: true) is { } link ? Named(root, link) : null;

    /// <summary>What stands at <paramref name="place"/> as git names it in the tree at <paramref name="root"/>.</summary>
    private static string Named(string root, string place) => PathContainment.Forward(Path.GetRelativePath(root, place));

    /// <summary>Whether both trees hold a file at the path looked at: what a merge of two changes needs of each.</summary>
    private static bool BothHoldAFile(Look look) => look is { Main.Kind: Kind.File, Agent.Kind: Kind.File };

    /// <summary>
    /// What a path that is or lies in a submodule of the main tree's is, to stand in brackets as one a fold never writes:
    /// the submodule's own path is a directory in the main tree, as any directory git will not look into is named.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <param name="gitlink">The submodule's path.</param>
    private static string InMainSubmodule(string path, string gitlink)
        => path == gitlink ? MainDirectory : $"in '{gitlink}', a submodule of the main tree's - a repository of its own";

    /// <summary>Why a fold neither writes nor removes a path that lies in a directory of the main tree's with a <c>.git</c> of its own.</summary>
    /// <param name="path">The path.</param>
    /// <param name="repository">The directory.</param>
    private static string InRepositoryOfItsOwn(string path, string repository)
        => $"'{path}' lies in '{repository}', which holds a .git of its own in the main tree - another repository, or another worktree - and a fold never writes into or removes from one";

    /// <summary>
    /// Stops a write or a removal in the main tree where the path lies in a directory that holds a <c>.git</c> of its own by
    /// now, as it is refused where it is weighed (<see cref="InRepositoryOfItsOwn"/>).
    /// </summary>
    /// <param name="main">The main tree's root.</param>
    /// <param name="path">The path.</param>
    /// <exception cref="IOException">It does.</exception>
    private void RequireTheTreesOwn(string main, string path)
    {
        if (NestedRepository.Above(_fileSystem, main, path, _gitClient.RepositoryOf(path)) is { } repository)
        {
            throw new IOException(InRepositoryOfItsOwn(path, repository));
        }
    }

    /// <summary>
    /// What the path looked at is that a fold never reads or writes - reached through a link, or a directory git will not
    /// look into, in either tree - to stand in brackets; null where it is neither.
    /// </summary>
    private static string? Unread(Look look)
        => look.Link is { } link ? $"reached through a symbolic link or junction in {link}"
            : look.Agent.Kind == Kind.Directory ? AgentDirectory
            : look.Main.Kind == Kind.Directory ? MainDirectory
            : null;

    /// <summary>
    /// Why a path declared settled by hand that only the agent changed is refused: the main tree holds it as the agent last
    /// shared it - or, for a path it shares nothing for, as its base does - so nothing was reconciled there, and what
    /// settling hands would undo the agent's change.
    /// </summary>
    /// <param name="look">What both trees hold at the path.</param>
    /// <param name="shared">Whether the agent shares the path with the main tree.</param>
    /// <param name="at">The agent's base, as a report names it.</param>
    private static string NothingReconciled(Look look, bool shared, string at)
    {
        var absent = look.Main.Kind == Kind.Absent;
        var holds = (absent, shared) switch
        {
            (false, true) => "the main tree holds it as it did when the agent last shared it",
            (true, true) => "the main tree holds no file there, as when the agent last shared it",
            (false, false) => $"the main tree holds it as the agent's base {at} does",
            (true, false) => $"the main tree holds no file there, as the agent's base {at} holds none",
        };

        return $"{FoldAllowances.SettledOption} '{look.Path}': {holds}, so nothing was reconciled there, and "
            + $"{(absent ? "removing the agent's copy" : "handing the agent the main tree's copy")} would undo the agent's change: drop it";
    }

    /// <summary>
    /// What the two trees hold at <paramref name="path"/>, and whether a link lies along it in either; for a file the agent
    /// renamed in case alone, <paramref name="spelled"/> saying how each tree spells it, only what a tree holds by that very
    /// spelling, and otherwise nothing.
    /// </summary>
    private async Task<Look> LookAsync(string path, Roots roots, Spellings? spelled, CancellationToken cancellationToken)
    {
        var comparison = _platform.PathComparison;
        string? inMain;

        try
        {
            // A path git names in the one tree can pass through a link in the other - and, through a junction, in its own -
            // and anything written or read through it would be another file than the one measured.
            inMain = LinkPaths.LeadsElsewhere(_fileSystem, roots.Main, roots.ReachedMain, path, comparison);
        }
        catch (IOException ex)
        {
            // Links that lead round to themselves. A place the walk could not see past - a link it could not read or follow
            // among them - is no IOException: it goes on, raised naming the place, for nothing says where a link there leads.
            return new Look(path, $"a link that cannot be followed ({ex.Message.TrimEnd('.')})", Escapes: false, default, default);
        }

        if (inMain is not null)
        {
            return PathContainment.IsStrictlyInside(roots.ReachedMain, inMain, comparison)
                ? new Look(path, $"the main tree, where it leads to '{inMain}'", Escapes: false, default, default)
                : new Look(path, $"a link in the main tree, to '{inMain}'", Escapes: true, default, default);
        }

        // Named where it stands: what the agent had it lead to is never looked at, not even to say where that is.
        if (LinkOf(_fileSystem, roots.Agent, path) is { } inAgent)
        {
            return new Look(path, $"the agent's worktree, at '{inAgent}'", Escapes: false, default, default);
        }

        async Task<Side> SpelledSideAsync(string root, string? spelling)
            => spelled is not null && spelling != path
                ? new Side(Kind.Absent, null)
                : await SideAsync(root, Path.Combine(root, path), cancellationToken).ConfigureAwait(false);

        return new Look(
            path,
            Link: null,
            Escapes: false,
            await SpelledSideAsync(roots.Agent, spelled?.Agent).ConfigureAwait(false),
            await SpelledSideAsync(roots.Main, spelled?.Main).ConfigureAwait(false))
        {
            InRepository = NestedRepository.Above(_fileSystem, roots.Main, path, _gitClient.RepositoryOf(path)),
        };
    }

    /// <summary>
    /// What the tree at <paramref name="root"/> holds at <paramref name="path"/>, asked so that a path this process cannot
    /// look at raises: read as absent, an agent's file would be taken for its deletion of the main tree's. A directory is a
    /// repository of its own where it holds its own <c>.git</c>, which git will not look into; any other holds no file
    /// there, its own files weighed on paths of their own - so a file turned into a directory is the file's deletion.
    /// </summary>
    private async Task<Side> SideAsync(string root, string path, CancellationToken cancellationToken)
        => _fileSystem.KindOf(path) switch
        {
            PathKind.File => new Side(Kind.File, await IdentityAsync(root, path, cancellationToken).ConfigureAwait(false)),
            PathKind.Directory when _fileSystem.KindOf(Path.Combine(path, ".git")) != PathKind.None => new Side(Kind.Directory, null),
            PathKind.Directory or PathKind.None => new Side(Kind.Absent, null),
            _ => throw new IOException($"'{path}' is a link, and a link is never read as the file it leads to."),
        };

    /// <summary>What the file at <paramref name="path"/> is, read with no link on the way (<see cref="FileIdentity.OfUnfollowedAsync"/>).</summary>
    private Task<FileIdentity> IdentityAsync(string root, string path, CancellationToken cancellationToken)
        => FileIdentity.OfUnfollowedAsync(_fileSystem, root, path, cancellationToken);

    /// <summary>The digest of the file at <paramref name="path"/>, or null where it holds none (<see cref="FileContentHash.OfFileAsync"/>).</summary>
    private Task<string?> DigestAsync(string path, CancellationToken cancellationToken)
        => FileContentHash.OfFileAsync(_fileSystem, path, cancellationToken);

    /// <summary>
    /// Stops a write or a removal where the file at <paramref name="file"/>, in the tree named <paramref name="tree"/>, no
    /// longer holds what was measured - another program wrote it since - so nothing is lost that was never weighed.
    /// </summary>
    /// <param name="file">The file about to be written over or removed.</param>
    /// <param name="path">Its path in the tree, as the stop names it.</param>
    /// <param name="measured">The digest it held when it was measured; null where it held no file.</param>
    /// <param name="tree">The tree it is in, as the stop names it.</param>
    /// <param name="what">What was not done to it, to end the sentence.</param>
    private async Task RequireMeasuredAsync(string file, string path, string? measured, string tree, string what)
    {
        var now = _fileSystem.KindOf(file) switch
        {
            PathKind.File => (await FileContentHash.OfAsync(_fileSystem, file, CancellationToken.None).ConfigureAwait(false)).Content,
            PathKind.None => null,
            _ => throw new IOException($"'{path}' is no longer a file in {tree}, so it was not {what}"),
        };

        if (now != measured)
        {
            throw new IOException($"'{path}' holds other content in {tree} now than when it was measured, so it was not {what}");
        }
    }

    /// <summary>
    /// Stops a write over or a removal of the file at <paramref name="file"/> where it is no longer the file weighed - its
    /// content, or, where the platform keeps one, its bit: a file made runnable since is another file, and writing over or
    /// removing it would take that change away unrecorded.
    /// </summary>
    /// <param name="file">The file about to be written over or removed.</param>
    /// <param name="path">Its path in the tree, as the stop names it.</param>
    /// <param name="weighed">What it was when it was weighed.</param>
    /// <param name="tree">The tree it is in, as the stop names it.</param>
    /// <param name="what">What was not done to it, to end the sentence.</param>
    private async Task RequireWeighedAsync(string file, string path, FileIdentity weighed, string tree, string what)
    {
        await RequireMeasuredAsync(file, path, weighed.Digest, tree, what).ConfigureAwait(false);

        if (IsExecutable(file) != weighed.Executable)
        {
            throw new IOException(weighed.Executable
                ? $"'{path}' can no longer be run in {tree}, which it could when it was measured, so it was not {what}"
                : $"'{path}' can now be run in {tree}, which it could not when it was measured, so it was not {what}");
        }
    }

    /// <summary>What a path is in one tree.</summary>
    private enum Kind
    {
        Absent,
        File,
        Directory,
    }

    /// <summary>What a tree holds at a path, as what the main tree did since the agent's base and how is weighed.</summary>
    internal enum Holds
    {
        /// <summary>Nothing.</summary>
        Nothing,

        /// <summary>A directory: one with no <c>.git</c> of its own, a repository of its own, or a commit's tree.</summary>
        Directory,

        /// <summary>A file, or a link: a commit's blob.</summary>
        File,
    }

    /// <summary>What git's entry holds, of what <see cref="Holds"/> tells apart.</summary>
    /// <param name="entry">A commit's entry at a path, or none.</param>
    internal static Holds HoldsOf(GitEntry? entry) => entry switch
    {
        null => Holds.Nothing,
        { IsBlob: true } => Holds.File,
        _ => Holds.Directory,
    };

    /// <summary>What the main tree holds at the path <paramref name="look"/> looked at.</summary>
    /// <param name="main">The main tree.</param>
    /// <param name="look">What both trees hold at the path.</param>
    private Holds HoldsAt(string main, Look look) => look.Main.Kind switch
    {
        Kind.File => Holds.File,
        Kind.Directory => Holds.Directory,

        // A directory with no .git of its own holds no file at its path, and is a directory all the same.
        Kind.Absent => _fileSystem.KindOf(Path.Combine(main, look.Path)) == PathKind.Directory ? Holds.Directory : Holds.Nothing,
        var kind => throw new ArgumentOutOfRangeException(nameof(look), kind, "Not what a tree holds at a path."),
    };

    /// <summary>
    /// What the main tree did since the agent's base at a path the agent shares nothing for: what it holds there now, and
    /// the words that say it.
    /// </summary>
    internal abstract record Since
    {
        /// <summary>What the main tree holds at the path now.</summary>
        public abstract Holds Now { get; }

        /// <summary>
        /// What the main tree did at a path since the agent's base, where it did anything - the one rule every weighing of
        /// such a path reads: made a file where the base holds none, removed the base's file, made a directory of it, or
        /// changed it; <see langword="null"/> where the main tree holds what the base holds, a file or none.
        /// </summary>
        /// <param name="baseBlob">The blob the base holds at the path, or none where it holds no file there.</param>
        /// <param name="now">What the main tree holds there now.</param>
        /// <param name="moved">Whether git says the main tree moved from the base there, as git status compares.</param>
        public static Since? Of(string? baseBlob, Holds now, bool moved) => (baseBlob, now) switch
        {
            (null, Holds.File) => new Made(),
            (null, Holds.Nothing or Holds.Directory) => null,
            ({ } blob, Holds.Nothing) => new Removed(blob),
            ({ } blob, Holds.Directory) => new MadeADirectory(blob),
            ({ } blob, Holds.File) => moved ? new Changed(blob) : null,
            var unknown => throw new ArgumentOutOfRangeException(nameof(now), unknown, "Not what a main tree holds at a path."),
        };

        /// <summary>The refusal of the path, saying how the main tree came to hold what it holds there.</summary>
        /// <param name="path">The path.</param>
        /// <param name="at">The agent's base, as a line names it.</param>
        /// <param name="came">How the main tree came to hold it.</param>
        /// <param name="agentRemoved">Whether the agent removed the path, rather than holding a file there.</param>
        public abstract string Said(string path, string at, Came came, bool agentRemoved);

        /// <summary>
        /// What it did, short, as a list of files in the way of the agent's says each: <paramref name="since"/> naming the
        /// agent's base, or the base already named.
        /// </summary>
        /// <param name="since">When from: since the agent's base, named, or since then.</param>
        /// <param name="came">How the main tree came to hold it.</param>
        public abstract string Short(string since, Came came);

        /// <summary>Made a file where the base holds none, as the agent did - or holds one git ignores, which says nothing of when it came.</summary>
        public sealed record Made : Since
        {
            public override Holds Now => Holds.File;

            public override string Said(string path, string at, Came came, bool agentRemoved)
            {
                ArgumentNullException.ThrowIfNull(came);

                return came.Ignored
                    ? $"'{path}' is not at the agent's base {at}, and the main tree holds a file there that git ignores, {Lose(agentRemoved, "that file")}"
                    : $"'{path}' is not at the agent's base {at}, and the main tree made it since, {came.How}, {Lose(agentRemoved, "that change")}";
            }

            public override string Short(string since, Came came)
            {
                ArgumentNullException.ThrowIfNull(came);

                return came.Ignored ? "ignored by git" : $"made {since} {came.How}";
            }
        }

        /// <summary>
        /// Did something to the file the base holds there, whose blob is <paramref name="BaseBlob"/>: what a merge of the
        /// two is measured from, where both trees hold a file.
        /// </summary>
        /// <param name="BaseBlob">The blob the base holds at the path.</param>
        public abstract record OfABaseFile(string BaseBlob) : Since;

        /// <summary>Changed the file the base holds there.</summary>
        /// <param name="BaseBlob">The blob the base holds at the path.</param>
        public sealed record Changed(string BaseBlob) : OfABaseFile(BaseBlob)
        {
            public override Holds Now => Holds.File;

            public override string Said(string path, string at, Came came, bool agentRemoved)
            {
                ArgumentNullException.ThrowIfNull(came);

                return $"'{path}': the main tree changed it after the agent's base {at}, {came.How}, {Lose(agentRemoved, "that change")}";
            }

            public override string Short(string since, Came came)
            {
                ArgumentNullException.ThrowIfNull(came);

                return $"changed {since} {came.How}";
            }
        }

        /// <summary>Made a directory of the file the base holds there.</summary>
        /// <param name="BaseBlob">The blob the base holds at the path.</param>
        public sealed record MadeADirectory(string BaseBlob) : OfABaseFile(BaseBlob)
        {
            public override Holds Now => Holds.Directory;

            public override string Said(string path, string at, Came came, bool agentRemoved)
            {
                ArgumentNullException.ThrowIfNull(came);

                return $"'{path}' is at the agent's base {at}, and the main tree holds a directory there now, made {came.How}, {Lose(agentRemoved, "that change")}";
            }

            public override string Short(string since, Came came)
            {
                ArgumentNullException.ThrowIfNull(came);

                return $"made a directory {since} {came.How}";
            }
        }

        /// <summary>Removed the file the base holds there.</summary>
        /// <param name="BaseBlob">The blob the base holds at the path.</param>
        public sealed record Removed(string BaseBlob) : OfABaseFile(BaseBlob)
        {
            public override Holds Now => Holds.Nothing;

            public override string Said(string path, string at, Came came, bool agentRemoved)
            {
                ArgumentNullException.ThrowIfNull(came);

                return $"'{path}' is at the agent's base {at}, and missing from the main tree, removed {came.How}, {Lose(agentRemoved, "that change")}";
            }

            public override string Short(string since, Came came)
            {
                ArgumentNullException.ThrowIfNull(came);

                return $"removed {since} {came.How}";
            }
        }
    }

    /// <summary>
    /// Whether a path lies in a repository the main tree records as a submodule - a gitlink in its index above the path -
    /// and whether its HEAD holds that record too. git looks at nothing below one.
    /// </summary>
    internal enum Submodule
    {
        /// <summary>In none: git looks at the path itself.</summary>
        None,

        /// <summary>In one the index holds and HEAD does not: staged, uncommitted.</summary>
        Staged,

        /// <summary>In one HEAD holds.</summary>
        Committed,
    }

    /// <summary>What an uncommitted edit did at a path, from what the main tree's HEAD holds there to what the main tree holds.</summary>
    private enum Edit
    {
        /// <summary>Nothing: the main tree holds what its HEAD holds.</summary>
        None,

        /// <summary>Changed what its HEAD holds there, a file or a directory still.</summary>
        Changed,

        /// <summary>Made of it something of another kind than its HEAD holds there: a file, a directory, or nothing.</summary>
        Replaced,

        /// <summary>Made something its HEAD holds nothing of, which git says it ignores, so its status lists nothing there.</summary>
        Ignored,
    }

    /// <summary>
    /// What the refusal of a path adds where git was told not to look at the file in the main tree and it is changed all the
    /// same: git's status shows a person nothing there, so the refusal says why, whose change it takes it for, and what
    /// goes on from there.
    /// </summary>
    /// <param name="marks">What git was told (<see cref="MainTreeAnswers.MarksOfAsync"/>).</param>
    /// <param name="mergeable">Whether both trees hold a file there, which a merge could be made of.</param>
    /// <param name="byRun">Whether a step of a run folds, which hands no agent such a change, whatever it names.</param>
    private static string Unseen(string marks, bool mergeable, bool byRun)
        => $"; git was told not to look at it in the main tree ({marks}), so its status shows no change there, and the uncommitted one it holds is taken for a person's: "
            + (byRun ? "no step of a run hands an agent that change, whatever its allow names, so a person folds this one by hand: " : string.Empty)
            + (mergeable
                ? $"{FoldAllowances.SettledOption}, or {FoldAllowances.MergeOption} where a merge is clean, goes on from there, and hands the agent that change with it"
                : $"{FoldAllowances.SettledOption} goes on from there, and hands the agent that change with it");

    /// <summary>How the main tree came to hold what it holds at a path since the agent's base.</summary>
    /// <param name="Now">What the main tree holds there now.</param>
    /// <param name="Based">
    /// The base's entry there, or none: found as its HEAD's is, as git spells the path, which where the repository ignores
    /// case may differ from the agent's spelling in case alone.
    /// </param>
    /// <param name="Head">
    /// Its HEAD's entry there - blob and mode, as git compares a commit - or none: found as the main tree's git spells the
    /// path, which where the repository ignores case may differ from the agent's spelling in case alone.
    /// </param>
    /// <param name="HeadSpelledOtherwise">Whether its HEAD spells the path otherwise than the base does, both holding it: a rename of case alone.</param>
    /// <param name="Listed">
    /// Whether git status, untracked files listed and its paths compared as the repository's <c>core.ignorecase</c> says,
    /// lists the path, anything below it, or a directory above it that it folds into one entry - an untracked repository
    /// nested in the tree, which it does not look into: false where the main tree holds there what its HEAD holds, what
    /// git ignores, or an empty directory.
    /// </param>
    /// <param name="GitIgnores">
    /// Whether git says it ignores the path, as <c>git add</c> judges it: asked only where its status lists nothing at the
    /// path, below it or above it, HEAD holds nothing there, and it lies in no submodule.
    /// </param>
    /// <param name="InSubmodule">
    /// Whether the path lies in a submodule of the main tree's, staged or committed: what is there came as that record
    /// did - and <paramref name="Listed"/> then says whether git status lists the record.
    /// </param>
    internal sealed record Came(Holds Now, GitEntry? Based, GitEntry? Head, bool HeadSpelledOtherwise, bool Listed, bool GitIgnores, Submodule InSubmodule)
    {
        /// <summary>
        /// Whether the main tree holds there something git ignores where neither its HEAD nor the base holds anything: git
        /// never recorded it, so nothing says when it came, and no refusal claims it came since the base.
        /// </summary>
        public bool Ignored => Edited == Edit.Ignored && !Committed;

        /// <summary>
        /// How, in the one wording every refusal of a path the main tree moved since the agent's base says it: by a commit
        /// alone where its HEAD already holds what the main tree holds there now; by an uncommitted edit alone where its HEAD
        /// holds what the base holds; and where a commit moved it and an edit moved it again, both, each with what it did -
        /// the edit after what the commit did where the edit made it of another kind than HEAD holds, an edit git ignores
        /// where what it made is ignored, and the commit then the edit's change where the commit already made it of that
        /// kind.
        /// </summary>
        /// <exception cref="InvalidOperationException">It is <see cref="Ignored"/>: nothing says how it came.</exception>
        public string How => (Edited, Committed) switch
        {
            (Edit.Ignored, false) => throw new InvalidOperationException("What git ignores where neither HEAD nor the base holds anything came no way a refusal can say."),

            // Nothing edited and nothing committed is git's two answers read at different moments: the main tree moved, uncommitted.
            (Edit.None or Edit.Changed or Edit.Replaced, false) => "by an uncommitted edit",
            (Edit.None, true) => "by a commit",
            (Edit.Changed, true) => "by a commit, then changed by an uncommitted edit",
            (Edit.Replaced, true) => $"by an uncommitted edit, after a commit {Did}",
            (Edit.Ignored, true) => $"by an uncommitted edit git ignores, after a commit {Did}",
            var unknown => throw new ArgumentOutOfRangeException(nameof(Edited), unknown, "Not something an uncommitted edit did."),
        };

        /// <summary>Whether a commit moved the path: its HEAD's entry there not the base's, or spelled otherwise.</summary>
        private bool Committed => InSubmodule switch
        {
            Submodule.None => Head != Based || HeadSpelledOtherwise,

            // Below a submodule, what is there came as its record did: by the commit that holds it, or staged.
            Submodule.Staged => false,
            Submodule.Committed => true,
            var unknown => throw new ArgumentOutOfRangeException(nameof(InSubmodule), unknown, "Not where a path lies."),
        };

        /// <summary>What an uncommitted edit did there, from its HEAD's entry to what the main tree holds.</summary>
        private Edit Edited => (InSubmodule, Listed, HoldsOf(Head) == Now) switch
        {
            // Below a submodule HEAD holds, an edit changed it where git status lists the record; below one only staged,
            // the staging is the edit.
            (Submodule.Committed, true, _) => Edit.Changed,
            (Submodule.Committed or Submodule.Staged, _, _) => Edit.None,

            // Nothing there, as HEAD holds nothing: nothing in the tree an edit changed, whatever the index stages.
            (Submodule.None, _, true) when Now == Holds.Nothing => Edit.None,
            (Submodule.None, true, true) => Edit.Changed,
            (Submodule.None, true, false) => Edit.Replaced,
            (Submodule.None, false, true) => Edit.None,

            // Unlisted, yet of another kind than HEAD holds: what git says it ignores, and otherwise an edit all the same -
            // an empty directory, of which git lists nothing, or git's two answers read at different moments.
            (Submodule.None, false, false) => GitIgnores ? Edit.Ignored : Edit.Replaced,
            var unknown => throw new ArgumentOutOfRangeException(nameof(InSubmodule), unknown.Item1, "Not where a path lies."),
        };

        /// <summary>What the commit did there, from the base's entry to its HEAD's, where an edit made of it another kind since.</summary>
        private string Did => (HoldsOf(Based), HoldsOf(Head)) switch
        {
            (Holds.File, Holds.File) when Head == Based => "renamed it",
            (Holds.File, Holds.File) => "changed it",
            (Holds.File, Holds.Nothing) => "removed it",
            (Holds.File, Holds.Directory) => "made a directory of it",
            (Holds.Directory, Holds.Directory) when Head == Based => "renamed the directory there",
            (Holds.Directory, Holds.Directory) => "changed the directory there",
            (Holds.Directory, Holds.Nothing) => "removed the directory there",
            (Holds.Nothing, Holds.Directory) => "made a directory there",
            var unsaid => throw new InvalidOperationException($"No refusal says a commit took {unsaid.Item1} to {unsaid.Item2} before an edit made of it another kind."),
        };
    }

    /// <summary>The files of one commit, by its whole id (<see cref="MainTreeAnswers"/>).</summary>
    private sealed record CommitFiles(string Commit, IReadOnlyList<string> Files);

    /// <summary>The files of the last commit a fold of an engine's session listed whole (<see cref="MainTreeAnswers"/>).</summary>
    private sealed class LastListed
    {
        private CommitFiles? _files;

        /// <summary>The commit and its files; null before any is listed.</summary>
        public CommitFiles? Files
        {
            get => Volatile.Read(ref _files);
            set => Volatile.Write(ref _files, value);
        }
    }

    /// <summary>
    /// What git answers of the main tree in one measuring of a fold, each question asked once, and only where something
    /// asks it: whether it moved from the agent's base, what its status lists, whether it ignores case, what its HEAD and
    /// the agent's base hold, which submodules its index records, and which paths it ignores.
    /// </summary>
    /// <param name="git">Asks git.</param>
    /// <param name="main">The main tree.</param>
    /// <param name="baseCommit">The agent's base.</param>
    /// <param name="inAnyCase">
    /// Whether the main tree's file system finds a name in any case: a path is then found in any case in what a commit holds
    /// and in what its status lists, whatever core.ignorecase says, since the main tree holds one file under any of them.
    /// </param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    private sealed class MainTreeAnswers(TreeGit git, string main, string baseCommit, bool inAnyCase, CancellationToken cancellationToken)
    {
        private IReadOnlySet<string>? _movedFromBase;
        private IReadOnlyList<(string Path, bool Folded)>? _listed;
        private IReadOnlyList<GitName>? _markedChanged;
        private ILookup<string, string>? _marks;
        private bool? _ignoresCase;
        private readonly Dictionary<string, IReadOnlyList<string>> _files = new(StringComparer.Ordinal);
        private readonly Dictionary<string, bool> _ignored = new(StringComparer.Ordinal);
        private Submodules? _submodules;

        /// <summary>
        /// Every path where the main tree holds otherwise than the base, as git status compares - a file git was told not to look at (assume-unchanged, skip-worktree) among them, which a
        /// person changed all the same and no diff of git's tells.
        /// </summary>
        public async Task<IReadOnlySet<string>> MovedFromBaseAsync()
            => _movedFromBase ??= await git.ListChangedSinceAsync(main, baseCommit, cancellationToken, await MarkedChangedAsync().ConfigureAwait(false)).ConfigureAwait(false);

        /// <summary>
        /// Whether git status, untracked files listed one by one and ignored ones not, lists <paramref name="path"/>,
        /// anything below it, or a directory above it that it folds into one entry - an untracked repository nested in the
        /// tree, which git does not look into - or would list it, had git not been told to look away from it (<see cref="TreeGit.ListMarkedChangedAsync"/>): the main tree holds there otherwise than its HEAD, or something untracked.
        /// </summary>
        /// <param name="path">The path, as the agent spells it.</param>
        public async Task<bool> ListsAsync(string path)
        {
            _listed ??= [.. (await git.ReadStatusAsync(main, [], cancellationToken).ConfigureAwait(false))
                .SelectMany(entry => entry.Paths)
                .Concat(await MarkedChangedAsync().ConfigureAwait(false))
                .Where(name => name.IsUtf8)
                .Select(name => (name.Text.TrimEnd('/'), name.Text.EndsWith('/')))];

            var comparison = inAnyCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

            return _listed.Any(listed => string.Equals(listed.Path, path, comparison)
                || Below(listed.Path, path, comparison)
                || (listed.Folded && Below(path, listed.Path, comparison)));
        }

        /// <summary>
        /// What git was told of <paramref name="path"/>, which it does not look at in the main tree - assume-unchanged,
        /// skip-worktree, or both - where its file is changed all the same; null where it is in no such state.
        /// </summary>
        /// <param name="path">The path, as the agent spells it.</param>
        public async Task<string?> MarksOfAsync(string path)
        {
            if (_marks is null)
            {
                var spelling = inAnyCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
                var changed = GitName.PathsOf(await MarkedChangedAsync().ConfigureAwait(false));

                _marks = (changed.Count == 0 ? [] : await git.ListIndexAsync(main, cancellationToken).ConfigureAwait(false))
                    .Where(entry => (entry.IsAssumedUnchanged || entry.IsSkipWorktree) && changed.Contains(entry.Path))
                    .ToLookup(
                        entry => entry.Path,
                        entry => (entry.IsAssumedUnchanged, entry.IsSkipWorktree) switch
                        {
                            (true, true) => "assume-unchanged and skip-worktree",
                            (true, false) => "assume-unchanged",
                            _ => "skip-worktree",
                        },
                        spelling);
            }

            return _marks[path].FirstOrDefault();
        }

        /// <summary>The names of <see cref="TreeGit.ListMarkedChangedAsync"/> in the main tree, asked once.</summary>
        private async Task<IReadOnlyList<GitName>> MarkedChangedAsync()
            => _markedChanged ??= await git.ListMarkedChangedAsync(main, cancellationToken).ConfigureAwait(false);

        /// <summary>The submodule of the main tree's each of <paramref name="paths"/> is or lies in, where one does (<see cref="Submodules"/>).</summary>
        /// <param name="paths">The paths, as the agent spells them.</param>
        public Task<IReadOnlyDictionary<string, (string Gitlink, Submodule In)>> SubmodulesAsync(IReadOnlyList<string> paths)
            => (_submodules ??= new Submodules(git, main, commit: null, IgnoresCaseAsync, cancellationToken)).OfAsync(paths);

        /// <summary>
        /// Which of <paramref name="paths"/> git says it ignores, as <c>git add</c> judges them: one process for the paths
        /// not asked of before, none where there are none.
        /// </summary>
        /// <param name="paths">The paths, as the agent spells them.</param>
        public async Task<IReadOnlySet<string>> IgnoredAsync(IReadOnlyList<string> paths)
        {
            var unasked = paths.Where(path => !_ignored.ContainsKey(path)).Distinct(StringComparer.Ordinal).ToList();

            if (unasked.Count > 0)
            {
                var ignored = await git.FindIgnoredAsync(main, unasked, cancellationToken).ConfigureAwait(false);

                foreach (var path in unasked)
                {
                    _ignored[path] = ignored.Contains(path);
                }
            }

            return paths.Where(path => _ignored[path]).ToHashSet(StringComparer.Ordinal);
        }

        /// <summary>The agent's base's entry at each of <paramref name="paths"/>, found as its HEAD's is (<see cref="EntriesAtAsync"/>).</summary>
        /// <param name="paths">The paths, as the agent spells them.</param>
        public Task<IReadOnlyDictionary<string, (GitEntry Entry, string Spelling)>> BaseAsync(IReadOnlyList<string> paths) => EntriesAtAsync(baseCommit, paths);

        /// <summary>Its HEAD's entry at each of <paramref name="paths"/>, found as the agent's base's is (<see cref="EntriesAtAsync"/>).</summary>
        /// <param name="paths">The paths, as the agent spells them.</param>
        public Task<IReadOnlyDictionary<string, (GitEntry Entry, string Spelling)>> HeadAsync(IReadOnlyList<string> paths) => EntriesAtAsync("HEAD", paths);

        /// <summary>
        /// Each file <paramref name="commit"/> holds whose name is UTF-8. A commit named by its whole id holds the same files
        /// whenever it is asked, so an engine's session keeps those of the last one a fold asked for, the base the next fold
        /// most often weighs against too; one named otherwise is listed at each asking, for the name may move.
        /// </summary>
        private async Task<IReadOnlyList<string>> FilesAtAsync(string commit)
        {
            var last = GitObjectId.IsWhole(commit) ? Execution.EngineSession.Of(() => new LastListed()) : null;

            // What is listed of a commit turns on which submodules' files are listed with it.
            var listed = string.Join('\0', git.Mended.Prepend(commit));

            if (last?.Files is { } kept && string.Equals(kept.Commit, listed, StringComparison.Ordinal))
            {
                return kept.Files;
            }

            IReadOnlyList<string> files = [.. (await git.ListFilesAtCommitAsync(main, commit, cancellationToken).ConfigureAwait(false)).Where(name => name.IsUtf8).Select(name => name.Text)];

            if (last is not null)
            {
                last.Files = new CommitFiles(listed, files);
            }

            return files;
        }

        /// <summary>
        /// The entry <paramref name="commit"/> holds at each of <paramref name="paths"/>, found as git spells the path: as
        /// asked, and where the main tree finds a name in any case (<c>inAnyCase</c>) and the commit holds nothing so
        /// spelled, as the commit spells it in another case - with that spelling.
        /// </summary>
        /// <param name="commit">The commit.</param>
        /// <param name="paths">The paths, as the agent spells them.</param>
        private async Task<IReadOnlyDictionary<string, (GitEntry Entry, string Spelling)>> EntriesAtAsync(string commit, IReadOnlyList<string> paths)
        {
            var exact = await git.ListEntriesAtAsync(main, commit, paths, cancellationToken).ConfigureAwait(false);
            var found = exact.ToDictionary(held => held.Key, held => (held.Value, Spelling: held.Key), StringComparer.Ordinal);
            var missing = paths.Where(path => !exact.ContainsKey(path)).ToList();

            if (missing.Count == 0 || !inAnyCase)
            {
                return found;
            }

            if (!_files.TryGetValue(commit, out var files))
            {
                _files[commit] = files = await FilesAtAsync(commit).ConfigureAwait(false);
            }

            // A file spelled so in another case, or the directory a file lies in.
            var spelled = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (var path in missing)
            {
                var spelling = files.FirstOrDefault(file => string.Equals(file, path, StringComparison.OrdinalIgnoreCase))
                    ?? (files.FirstOrDefault(file => Below(file, path, StringComparison.OrdinalIgnoreCase)) is { } below ? below[..path.Length] : null);

                if (spelling is not null)
                {
                    spelled[path] = spelling;
                }
            }

            if (spelled.Count > 0)
            {
                var otherwise = await git.ListEntriesAtAsync(main, commit, [.. spelled.Values.Distinct(StringComparer.Ordinal)], cancellationToken).ConfigureAwait(false);

                foreach (var (path, spelling) in spelled)
                {
                    if (otherwise.TryGetValue(spelling, out var entry))
                    {
                        found[path] = (entry, spelling);
                    }
                }
            }

            return found;
        }

        /// <summary>Whether the repository ignores case in the names of its paths: its <c>core.ignorecase</c>.</summary>
        private async Task<bool> IgnoresCaseAsync()
            => _ignoresCase ??= await git.IgnoresCaseAsync(main, cancellationToken).ConfigureAwait(false);

        /// <summary>Whether <paramref name="name"/> lies below the directory <paramref name="path"/>.</summary>
        private static bool Below(string name, string path, StringComparison comparison)
            => name.Length > path.Length && name[path.Length] == '/' && name.StartsWith(path, comparison);
    }

    /// <summary>
    /// The submodules a tree records - the gitlinks its index holds, read once and only where a path is asked about, or
    /// those a commit records at or above the paths asked about - and the one each path asked about is or lies in, compared
    /// as the repository's <c>core.ignorecase</c> says, with whether the tree's HEAD, or that commit, holds that gitlink.
    /// The one reading of it, for the main tree a fold writes into, the agent's worktree a hand-over writes into, and the
    /// worktree a new agent's is made as.
    /// </summary>
    /// <param name="git">Asks git.</param>
    /// <param name="tree">The tree.</param>
    /// <param name="commit">The commit whose gitlinks are read; null for those the tree's index holds.</param>
    /// <param name="ignoresCase">Whether the repository ignores case in the names of its paths.</param>
    /// <param name="cancellationToken">Cancels the git processes.</param>
    private sealed class Submodules(TreeGit git, string tree, string? commit, Func<Task<bool>> ignoresCase, CancellationToken cancellationToken)
    {
        private IReadOnlyList<string>? _indexed;

        /// <summary>The submodule each of <paramref name="paths"/> is or lies in, where one does, and where its record is: none for a file of one whose files the agent may change (<see cref="TreeGit.Mended"/>).</summary>
        /// <param name="paths">The paths.</param>
        public async Task<IReadOnlyDictionary<string, (string Gitlink, Submodule In)>> OfAsync(IReadOnlyList<string> paths)
        {
            if (paths.Count == 0)
            {
                return new Dictionary<string, (string, Submodule)>(StringComparer.Ordinal);
            }

            // A commit is asked only about the paths and the directories they lie in: a gitlink at any other path holds none of them.
            IReadOnlyList<string> gitlinks = commit is null
                ? _indexed ??= [.. (await git.ListIndexAsync(tree, cancellationToken).ConfigureAwait(false))
                    .Where(entry => entry.IsSubmodule)
                    .Select(entry => entry.Path)
                    .Distinct(StringComparer.Ordinal)]
                : [.. (await git.ListEntriesAtAsync(tree, commit, [.. paths.SelectMany(path => Leading(path).Append(path)).Distinct(StringComparer.Ordinal)], cancellationToken)
                        .ConfigureAwait(false))
                    .Where(entry => entry.Value.Type == "commit")
                    .Select(entry => entry.Key)];

            if (gitlinks.Count == 0)
            {
                return new Dictionary<string, (string, Submodule)>(StringComparer.Ordinal);
            }

            var comparison = await ignoresCase().ConfigureAwait(false) ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            var found = paths
                .Distinct(StringComparer.Ordinal)
                .Select(path => (Path: path, Gitlink: gitlinks.FirstOrDefault(gitlink => string.Equals(path, gitlink, comparison) || (Below(path, gitlink, comparison) && !git.Mended.Contains(gitlink)))))
                .Where(path => path.Gitlink is not null)
                .ToList();
            var held = found.Count == 0
                ? new Dictionary<string, GitEntry>(StringComparer.Ordinal)
                : await git.ListEntriesAtAsync(tree, commit ?? "HEAD", [.. found.Select(path => path.Gitlink!).Distinct(StringComparer.Ordinal)], cancellationToken)
                    .ConfigureAwait(false);

            return found.ToDictionary(
                path => path.Path,
                path => (path.Gitlink!, held.TryGetValue(path.Gitlink!, out var entry) && entry.Type == "commit" ? Submodule.Committed : Submodule.Staged),
                StringComparer.Ordinal);
        }

        /// <summary>Whether <paramref name="name"/> lies below the directory <paramref name="path"/>.</summary>
        private static bool Below(string name, string path, StringComparison comparison)
            => name.Length > path.Length && name[path.Length] == '/' && name.StartsWith(path, comparison);
    }

    /// <summary>
    /// How the main tree came to hold what it holds at each of <paramref name="paths"/> since the agent's base, asked through
    /// <paramref name="answers"/>: the base's entries there and its HEAD's, each found as git spells the path - so a rename
    /// of case alone is the commit's that made it, and no other's - the submodule a path HEAD holds nothing at lies in, what
    /// its status lists where a commit moved a path or neither HEAD nor the base holds one - of the submodule's record, for
    /// a path in one - and which paths git ignores where its status lists nothing, HEAD holds nothing and no submodule holds
    /// the path. Nothing is written.
    /// </summary>
    /// <param name="answers">What git answers of the main tree in this measuring.</param>
    /// <param name="paths">Each path, with what the main tree holds there now.</param>
    private static async Task<IReadOnlyDictionary<string, Came>> CameAsync(MainTreeAnswers answers, IReadOnlyList<(string Path, Holds Now)> paths)
    {
        var asked = paths.DistinctBy(path => path.Path, StringComparer.Ordinal).ToList();
        IReadOnlyList<string> names = [.. asked.Select(path => path.Path)];
        var based = await answers.BaseAsync(names).ConfigureAwait(false);
        var head = await answers.HeadAsync(names).ConfigureAwait(false);
        var unrecorded = asked.Where(path => path.Now != Holds.Nothing && !head.ContainsKey(path.Path)).Select(path => path.Path).ToList();

        // git looks at nothing below a submodule, and check-ignore refuses such a path: it came as the record above it did.
        var submodules = await answers.SubmodulesAsync(unrecorded).ConfigureAwait(false);
        var read = new List<(string Path, Holds Now, GitEntry? AtBase, GitEntry? AtHead, bool SpelledOtherwise, bool Listed, Submodule In)>();

        foreach (var (path, now) in asked)
        {
            var inBase = based.TryGetValue(path, out var baseHeld);
            var inHead = head.TryGetValue(path, out var headHeld);
            var atBase = inBase ? baseHeld.Entry : null;
            var atHead = inHead ? headHeld.Entry : null;
            var spelledOtherwise = inBase && inHead && baseHeld.Spelling != headHeld.Spelling;

            if (submodules.TryGetValue(path, out var submodule))
            {
                read.Add((path, now, atBase, atHead, spelledOtherwise, await answers.ListsAsync(submodule.Gitlink).ConfigureAwait(false), submodule.In));
                continue;
            }

            // Whether git lists it decides how only where a commit moved it, or where neither HEAD nor the base holds
            // anything there and what the main tree holds may be what git ignores; otherwise it was an uncommitted edit.
            var asks = atHead != atBase || spelledOtherwise || (atHead is null && atBase is null);
            var listed = asks && await answers.ListsAsync(path).ConfigureAwait(false);

            read.Add((path, now, atBase, atHead, spelledOtherwise, listed, Submodule.None));
        }

        // Only git says what it ignores: asked once, of what its status lists nothing at, HEAD holds nothing at and no
        // submodule holds.
        var ignored = await answers.IgnoredAsync([.. read
                .Where(path => !path.Listed && path.AtHead is null && path.Now != Holds.Nothing && path.In == Submodule.None)
                .Select(path => path.Path)])
            .ConfigureAwait(false);

        return read.ToDictionary(
            path => path.Path,
            path => new Came(path.Now, path.AtBase, path.AtHead, path.SpelledOtherwise, path.Listed, ignored.Contains(path.Path), path.In),
            StringComparer.Ordinal);
    }

    /// <summary>
    /// What writing or removing the agent's copy of a path the main tree changed would lose: the one wording of it.
    /// </summary>
    /// <param name="agentRemoved">Whether the agent removed the path, rather than holding a file there.</param>
    /// <param name="lost">What would be lost: that change, or a file.</param>
    private static string Lose(bool agentRemoved, string lost) => agentRemoved ? $"so removing it would lose {lost}" : $"so writing the agent's copy would lose {lost}";

    /// <summary>What one tree holds at a path.</summary>
    private readonly record struct Side(Kind Kind, FileIdentity? File);

    /// <summary>What both trees hold at a path, or the link along it that stops it being read.</summary>
    private sealed record Look(string Path, string? Link, bool Escapes, Side Agent, Side Main)
    {
        /// <summary>The directory of the main tree's the path lies in that holds a <c>.git</c> of its own (<see cref="NestedRepository.Above"/>); null where there is none.</summary>
        public string? InRepository { get; init; }
    }

    /// <summary>What one tree holds at a path reached through no link above it, the other tree not asked.</summary>
    /// <param name="Side">What it holds there, where it holds no link.</param>
    /// <param name="Link">What the symbolic link it holds there names, as git stores it; null where it holds none.</param>
    private sealed record Alone(Side Side, string? Link);

    /// <summary>A path of the agent's own in the way of writing <see cref="Written"/>: above it, or <see cref="Below"/> it.</summary>
    private readonly record struct InTheWayOf(string Own, string Written, bool Below);

    /// <summary>Both trees' roots as spelt, and the main tree's with every link along it followed.</summary>
    private sealed record Roots(string Main, string ReachedMain, string Agent);

    /// <summary>How each tree spells a file the agent renamed in case alone (<see cref="RenamedInCaseByTheAgentAsync"/>).</summary>
    /// <param name="Agent">As the agent's worktree spells it.</param>
    /// <param name="Main">As the main tree spells it; null where neither its git index nor its file system holds it.</param>
    /// <param name="IndexedInMain">As the main tree's git index spells it; null where it holds it under no one spelling.</param>
    private sealed record Spellings(string Agent, string? Main, string? IndexedInMain);

    /// <summary>
    /// What an agent shares with the main tree, read from its seed once: each shared path's baseline. A name recorded absent
    /// beside a file recorded under another case of it, where a tree finds a name in any case, is that file: 0.7.2's fold
    /// recorded so the old name of a file both trees had renamed, and read as an absence it made the file, found under either
    /// name, the agent's change for good.
    /// </summary>
    /// <param name="seed">The seed.</param>
    /// <param name="names">How names compare in the tree weighed against it.</param>
    private sealed class Baselines(SeedRecord seed, StringComparer names)
    {
        private readonly ILookup<string, string>? _anyCase = seed.Absent is { Count: > 0 } && names.Equals("a", "A") ? seed.Paths.Keys.ToLookup(path => path, names) : null;
        private readonly HashSet<string> _executable = (seed.Executable ?? []).ToHashSet(StringComparer.Ordinal);
        private readonly HashSet<string> _absent = (seed.Absent ?? []).ToHashSet(StringComparer.Ordinal);

        /// <summary>What both trees held at <paramref name="path"/> when the agent was last handed it or folded; null where it shares nothing for it.</summary>
        public Side? Of(string path)
            => seed.Paths.TryGetValue(path, out var digest) ? new Side(Kind.File, new FileIdentity(digest, _executable.Contains(path)))
                : !_absent.Contains(path) ? null
                : _anyCase?[path].FirstOrDefault() is { } file ? Of(file)
                : new Side(Kind.Absent, null);
    }
}
