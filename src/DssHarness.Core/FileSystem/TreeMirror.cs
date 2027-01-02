using System.Text;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Execution;
using DssHarness.Core.Git;
using DssHarness.Core.Platform;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// A mirror of a tree for a program that opens files by name to be asked over, as git is asked of a tree an isolated
/// agent works in (<see cref="Hold"/>): every entry of the tree is taken by handle and told by its inode, which cannot
/// change, and the mirror holds nothing the work could change the kind of. A directory is made anew and entered; a regular
/// file is hard-linked, so the mirror holds the very inode and how it stands is the tree's own - or, where the system
/// refuses the link, copied by its bytes and said (<see cref="Copies"/>), and a file of a git directory git may write in
/// place - a reflog, <c>FETCH_HEAD</c>, every one but the object store's and those git writes only through its lock and a
/// rename - copied whatever the system grants, as git over the mirror would write the very inode past the way back's weighing
/// (<see cref="WrittenInPlace"/>, <see cref="Rewritten"/>); a pipe, a socket or a device is left out and said
/// (<see cref="LeftOut"/>): an open of one waits for ever, and a device acts as it is opened. A hidden place is left out
/// too, as the work is shown nothing of one. A symbolic link of the tree is held as itself, a link saying the same
/// (<see cref="Walking.HeldAsLink"/>), where what it says, followed from where it stands, leads no further than the
/// mirror's work tree - a path from its directory, never above the tree's root, never into the tree's own <c>.git</c>, and
/// through no other link - so a link the tree tracks is what the index holds, never a change of its kind, and one unchanged
/// never a conflict; any other link - by a whole path, one that climbs out of the tree or into its <c>.git</c>, one through
/// another link - is left out and said. The one link the mirror holds besides is its own <c>.git</c>, made by the harness to
/// the mirror of the tree's git directory (<see cref="GitDirectoryPath"/>), for a git that looks for one: every git of the
/// tool's is given it by name. Measured on git 2.43 and 2.56: no verb the tool classes as
/// a question or a writer opens through a link the tree tracks - each reads it as a link - but <c>hash-object</c> of a link
/// it is named, and <c>check-attr</c> reads a <c>.gitattributes</c> through a link to its directory: each, over the mirror,
/// meets the mirror's own entries alone, hard links of regular files as they stood at the sync, none of which waits; so
/// nothing in the mirror leads where the work writes, and nothing of the machine the work is not shown is taken into it. A <c>.git</c> file below is kept as a copy of the bytes it was
/// judged by, never as the work's own inode, where what git follows of it leads git into the mirror's work tree alone; one
/// that leads by an absolute path, above the tree's root or into the tree's own <c>.git</c> is left out and said. The tree's
/// own <c>.git</c> is never walked as the tree's: its git directories are mirrored beside the work tree, from a root of their
/// own (<see cref="SyncGit"/>, <see cref="GitPath"/>), the common directory whole and the tree's own git directory in it, and
/// no walk of the tree enters them, or the mirror's own place, however it is reached. A repository of its own below the root - a directory holding a <c>.git</c> directory, as an orchestrator's agent's
/// below the main checkout - is held as any directory is, its files for the tree's git to list (<see cref="NestedRepository"/>),
/// and its <c>.git</c> so git takes it for the repository it is; a question asked in it is asked over a mirror of its own. A
/// git directory the mirror holds - the tree's own, and a repository of its own's in the tree - is held as any directory is,
/// its regular files by their inodes, each told regular once linked - those git may write in place by their bytes, as
/// above - but for what would lead git elsewhere, run what was
/// configured, or is no file git writes: a link in it is left out and said (<see cref="GitLink"/>), as git writes none and
/// the tool follows none; its hooks, and a mirror's place in it (<see cref="GitMirrors.PlaceName"/>), passed in silence, as
/// no hook runs over a mirror and git reads nothing of a place; its <c>objects/info/alternates</c> kept only where each object
/// directory it names is a pinned repository's or one the work cannot write. Where the work writes the git directory - a
/// repository of its own, and the tree's own where <see cref="Hold"/>'s <c>gitMirrored</c> says so - its configuration is
/// made by the tool of the keys that run nothing and name no place, and its
/// remotes as data, each address one git may reach (<see cref="GitMirrorSettings.Made"/>), what of it a reader would miss said (<see cref="Narrowed"/>);
/// a worktree's own files (<c>config.worktree</c>, <c>commondir</c>, <c>gitdir</c>) and each remote it records the old way
/// (in <c>remotes</c>, <c>branches</c>) left out and said; so are its submodules' and its linked worktrees' git directories
/// (<c>modules</c>, <c>worktrees</c>) and, where the git directory held is the tree's own, every <c>.git</c> file in its work
/// tree, as a submodule of such a repository is asked over a mirror of its own and a linked worktree of it not at all (<see cref="OthersOut"/>). Where the
/// isolation seals it from the work, the configuration is the person's own, kept whole: the file itself, by its inode, or,
/// where it includes another - which git over the mirror would read as it stands - or holds a conditional include on the
/// git directory - which git over the mirror would weigh against the mirror's - made by the tool with each such condition
/// weighed as git weighs it against the git directory itself, each include naming the tool's copy of its file in the
/// mirror's own place, made the same way, at every depth git follows, and nothing else changed
/// (<see cref="GitMirrorSettings.Whole"/>), as is a
/// worktree's own <c>config.worktree</c>; its submodules' git directories and its own <c>commondir</c> passed in silence,
/// as no git over the mirror reads them; and the records of its linked worktrees held as data, which git reads to tell
/// which branch each holds.
/// </summary>
/// <remarks>
/// <para>
/// Made once for a tree and synced before each question (<see cref="Sync"/>): each entry the walk meets is taken once;
/// what the mirror already holds, told by the file's own identity, stands, and its changes are the mirror's by its inode;
/// what changed is taken again; what the tree no longer holds is removed. Every directory of the tree is opened at each sync,
/// and one found at the times of last write and last change the last sync found it at is not listed: nothing was made,
/// removed or renamed in it since, and the directories it holds, which the syncs know, are each looked at by their own times
/// in turn. So a sync costs as the tree's directories and what changed in them, not as the tree's files. A directory that
/// holds a link, a copy, or a directory that could not be entered is listed at every sync, as what each is can change with
/// nothing of the directory's times; one changed within <see cref="Settled"/> of a sync is listed the next time whatever its
/// times say, as a file system that keeps its times in a coarse grain could give a change made as the directory was listed
/// the time it had before.
/// </para>
/// <para>
/// The link moves the change time of every file it names, once (measured on ext4: all 3000, then all 20000). A program
/// that keeps each file's change time, as git does in its index, so reads each file again once: with git 2.43.0, 20000
/// files of 4000 bytes, a status went from 14 ms to about 200 ms after the links, and stayed there over an index no
/// question writes. So the mirror keeps a copy of the tree's index beside the tree (<see cref="TakeIndex"/>), for a question
/// to read instead of the tree's own: taken again where the tree's index changed, and said fresh for the owner to refresh
/// once in place (measured: one refresh 177 ms, a status over the refreshed copy 14 ms). Let go, all the mirror's place
/// holds is removed, the place kept (<see cref="Dispose"/>); what a crash left is removed before one is made anew
/// (<see cref="Hold"/>).
/// </para>
/// <para>
/// The work tree is mirrored where an open can wait (<see cref="IHeldNative.WaitsOnOpens"/>), on Linux and macOS. Where none
/// can, on Windows, the git directories alone are (<see cref="SyncGit"/>), for a git given the tree itself as its work tree,
/// as nothing there holds it, and the configuration the mirror holds of a repository of its own's - the work's - in place of
/// the work's; but for a git that writes the tree of a repository of its own, whose work tree is mirrored there too
/// (<see cref="Sync"/>), so its writes come back through held directories; the mirror's work tree holds no <c>.git</c> link
/// there, every git given it being given its git directories by name, and is made anew, a directory at a time, for an init
/// (<see cref="Way"/>).
/// </para>
/// </remarks>
internal sealed partial class TreeMirror : IDisposable
{
    /// <summary>What the work tree of the mirror is called in the mirror's own place.</summary>
    private const string Work = "tree";

    /// <summary>What the copy of the tree's index is called in the mirror's own place: the name git gives the index, as git names it there.</summary>
    private const string Index = "index";

    /// <summary>What the mirror of the tree's common git directory is called in the mirror's own place (<see cref="GitPath"/>).</summary>
    internal const string GitRoot = "git";

    /// <summary>The directory a common git directory keeps the records of its linked worktrees in.</summary>
    private const string Worktrees = "worktrees";

    /// <summary>
    /// What the copies of the files a sealed git directory's configuration includes are kept in, in the mirror's own place
    /// (<see cref="Walking.Included"/>): beside the mirrors, never in the mirror of a git directory, which a sync back carries.
    /// </summary>
    private const string IncludedRoot = "included";

    /// <summary>
    /// What the mirrors of the object directories a mirrored git directory's alternates name are kept in, in the mirror's own
    /// place, each under the hash of the directory's whole path: a pinned repository's objects that a live launch's work may
    /// write, held as the git directories are - every regular file linked by its handle and kept only once told regular - so
    /// the made alternates name these, never the real directory (<see cref="Walking.Borrowed"/>). Beside the mirrors, never in
    /// the mirror of a git directory, which a sync back carries.
    /// </summary>
    internal const string BorrowedRoot = "borrowed";

    /// <summary>How deep git follows includes from a configuration file: git's own bound (its <c>MAX_INCLUDE_DEPTH</c>), the eleventh refused with the configuration.</summary>
    private const int MaximumIncludeDepth = 10;

    /// <summary>
    /// An include deeper than git follows met through a configuration the tool made (<see cref="Walking.Included"/>): the
    /// configuration refused as git refuses it where it stands, as the made configuration's own includes are.
    /// </summary>
    /// <param name="path">The include met too deep.</param>
    private sealed class TooDeep(string path) : FormatException($"its includes go deeper than git follows (ten), at '{path}'");

    /// <summary>
    /// A configuration file the tool cannot read as git does - none git reads, or no UTF-8 and naming a file to include
    /// (<see cref="GitConfigText.ReadBytes"/>) - whose own includes it could not weigh: never handed to git over the mirror
    /// as it stands (<see cref="Included"/>).
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="why">Why it cannot be read.</param>
    private sealed class UnreadableConfiguration(string path, string why) : IOException($"'{path}' is none the tool reads as git does: {why}")
    {
        /// <summary>Why it cannot be read.</summary>
        public string Why { get; } = why;
    }

    /// <summary>Why a link in a git directory the mirror holds is left out, as a refusal says it.</summary>
    private const string GitLink = "a link in a git directory, which git writes none of: the tool follows no link there";

    /// <summary>Why a pipe, a socket or a device is left out, as a refusal says it.</summary>
    private const string NotRegular = "a pipe, a socket or a device, which an open would wait on or that would act as it is opened";

    /// <summary>Why a file whose identity the system cannot tell is left out (<see cref="IHeldNative.EntryIdentityOf(Microsoft.Win32.SafeHandles.SafeFileHandle, string, WalkedPath)"/>).</summary>
    private const string Untold = "a file this system cannot tell from another, on a volume that gives no file identity: taken nothing of";

    /// <summary>Why a name that is no UTF-8 is left out, as a refusal says it.</summary>
    private const string NotUtf8 = "a name that is no UTF-8, as the system gave it: taken nothing of it, as no name the system takes for it can be told";

    /// <summary>Why a hidden place is left out, as a refusal says it.</summary>
    private const string HiddenPlace = "a hidden place, which the work is shown nothing of";

    /// <summary>Why the tree's git directory, or the mirror's own place in it, is never entered, as a refusal says it.</summary>
    private const string OwnPlace = "the tree's git directory, or the mirror's own place, which no walk of the mirror enters";

    /// <summary>Why a git directory's file that leads git elsewhere is left out, as a refusal says it.</summary>
    private const string GitPointer = "a git directory's file that would lead git elsewhere or give it a configuration the tool did not make: config.worktree, commondir and gitdir are no file of a repository of its own";

    /// <summary>
    /// Why a submodule's or a linked worktree's git directory in a git directory the mirror holds, or a <c>.git</c> file in the
    /// work tree of a repository whose git directory it holds, is left out, as a refusal says it.
    /// </summary>
    internal const string OthersOut = "a submodule's or a linked worktree's, of a repository whose git directory the work writes: the mirror holds none of them - a submodule is asked over a mirror of its own, and no question in a linked worktree";

    /// <summary>Why a git directory's remotes recorded the old way are left out of it, as a refusal says it.</summary>
    private const string RemotesOut = "a git directory's remote recorded the old way (in remotes or branches), which names a place, and git over the mirror is given none";

    /// <summary>What the mirrors of the repositories nested in a tree are kept in, in the place of the tree's mirror (<see cref="Hold"/>).</summary>
    internal const string Below = "below";

    /// <summary>
    /// Where a file of the tree is linked first, in the mirror's place beside its work tree, and judged, before it is renamed
    /// into the mirror (<see cref="Walking.Filed"/>).
    /// </summary>
    private const string StagingRoot = "staging";

    /// <summary>What a mirror's place names its tree by, so a sync back a crash left in it is finished with the right tree.</summary>
    private const string Of = "of";

    /// <summary>Why a <c>.git</c> file is left out that would lead git out of the mirror's work tree, as a refusal says it.</summary>
    private const string GitFileOut = "a .git file that leads git out of the mirror's work tree: by an absolute path, above the tree's root, into the tree's own .git, or through a link";

    /// <summary>
    /// Why a <c>.git</c> file is left out that names a git directory of the mirror's work tree not named <c>.git</c>: the mirror
    /// holds a git directory by a git directory's rules - its <c>commondir</c>, <c>gitdir</c> and <c>config.worktree</c> left
    /// out, its configuration made - only under that name, and git would follow the files of any other wherever they lead.
    /// </summary>
    private const string GitFileElsewhere = "a .git file that names a git directory not named .git, which the mirror holds by no git directory's rules: git would follow its commondir wherever it leads";

    /// <summary>Why a <c>.git</c> that is a link is left out (<see cref="Walking.HeldAsLink"/>).</summary>
    private const string GitLinkOut = "a .git that is a link, which git would follow to whatever it leads to, judged by no git directory's rules";

    /// <summary>Why a link by a whole path is left out (<see cref="Walking.HeldAsLink"/>).</summary>
    private const string LinkWhole = "a link by a whole path, which git over the mirror would follow out of it";

    /// <summary>Why a link that climbs out of the tree or into its <c>.git</c> is left out (<see cref="Walking.HeldAsLink"/>).</summary>
    private const string LinkOut = "a link that leads above the tree's root or into the tree's own .git";

    /// <summary>Why a link that leads through another link is left out (<see cref="Walking.Weighed"/>).</summary>
    private const string LinkThrough = "a link that leads through another link, which could lead git out of the mirror's work tree";

    /// <summary>
    /// How long before a sync a directory's times must be for it to be stood, not listed again: longer than any grain a file
    /// system keeps its times in (two seconds on FAT), so a change made as the directory was listed - which the system could
    /// give the very time it had before - is found the next time.
    /// </summary>
    private static readonly TimeSpan Settled = TimeSpan.FromSeconds(4);

    /// <summary>
    /// How the names of one directory are told apart: as the system takes one for another (<see cref="PathCase.Compared"/>),
    /// so an entry the tree's listing spells in another letter case than the mirror holds it in is the same entry.
    /// </summary>
    private static readonly StringComparer Names = StringComparer.FromComparison(PathCase.Compared);

    /// <summary>How a file of a git directory's is read as text: UTF-8, a byte that is none refused, never replaced.</summary>
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly IHeldNative _native;
    private readonly HiddenPlaces _hidden;
    private readonly string _tree;

    /// <summary>
    /// The place the tree is held from (<see cref="Anchored"/>): the launch's tree, which no isolated process moves or
    /// replaces, for a tree met below it - a submodule's, a linked worktree's, a repository of its own's; the tree itself
    /// where it is the launch's.
    /// </summary>
    private readonly string _anchor;
    private readonly string _gitDirectory;
    private readonly string _commonDirectory;
    private readonly string _place;

    /// <summary>The tree's own git directory's path from its common one, its names parted by <c>/</c>: empty where they are one, a linked worktree's record else.</summary>
    private readonly string _gitWithin;

    /// <summary>Whether the work writes the tree's own git directory: its configuration made by the tool, never the person's kept whole - as the last <see cref="SyncGit"/> was told.</summary>
    private bool _gitMirrored;

    /// <summary>What answers the object directories an <c>objects/info/alternates</c> the mirror holds may name - the pinned repositories' - asked at each sync.</summary>
    private readonly Func<IReadOnlyList<GitObjectStore>> _objects;

    /// <summary>What answers for an object directory that is a submodule's of a pinned repository (<see cref="GitDirectoryPins.SubmoduleStoreOf"/>); null for any other.</summary>
    private readonly Func<string, GitObjectStore?> _submoduleObjects;

    /// <summary>
    /// Whether any live launch's work may write the directory given, whole, with why where that cannot be told (<see cref="GitDirectoryPins.Writing"/>): what an
    /// <c>objects/info/alternates</c> the work cannot write may name besides the pinned repositories' objects, and which of
    /// those the mirror keeps a mirror of in its stead (<see cref="BorrowedRoot"/>).
    /// </summary>
    private readonly Func<string, WrittenAnswer> _workWrites;

    /// <summary>What the syncs know of each object directory the mirror keeps a mirror of (<see cref="BorrowedRoot"/>), by that directory, whole.</summary>
    private readonly Dictionary<string, Known> _knownBorrowed = new(Names);

    /// <summary>Each object directory the last <see cref="Sync"/> kept a mirror of, whole, with that mirror.</summary>
    private IReadOnlyDictionary<string, string> _borrowedTree = new Dictionary<string, string>(Names);

    /// <summary>Each object directory the last <see cref="SyncGit"/> kept a mirror of, whole, with that mirror.</summary>
    private IReadOnlyDictionary<string, string> _borrowedGit = new Dictionary<string, string>(Names);

    /// <summary>
    /// The configuration files the isolation seals, the person's own, whole (<see cref="SealedConfigurations"/>): what an
    /// include of a configuration the tool makes carries whole - asked at each sync, as more are pinned.
    /// </summary>
    private readonly Func<IReadOnlyList<string>> _configurations;

    /// <summary>Reads the environment git reads its home from (<see cref="Platform.GitHome"/>): this process's own, which every git of the tool's inherits.</summary>
    private readonly Func<string, string?> _environment;

    /// <summary>Whether git runs on Windows, where an address that starts with a drive's name is a path (<see cref="GitTransport.Of"/>).</summary>
    private readonly bool _windows;

    /// <summary>Whether a directory of the tree, whole, whose <c>.git</c> file names the git directory given is the checkout of another repository (<see cref="OtherCheckouts"/>).</summary>
    private readonly Func<string, string, bool> _others;

    /// <summary>What the syncs know of the mirror's work tree, from its root down (<see cref="Known"/>).</summary>
    private Known _known = new();

    /// <summary>What the syncs know of the mirror of the common directory, from its root down (<see cref="SyncGit"/>).</summary>
    private Known _knownGit = new();

    /// <summary>
    /// What the last listing of the mirror's work tree found in each directory of it, by the directory's key
    /// (<see cref="Listed"/>): what the next listing takes again, unread, for a directory that stands at the times it stood at
    /// then, settled before it was read; null where none is kept.
    /// </summary>
    private IReadOnlyDictionary<string, ListedDirectory>? _listedTree;

    /// <summary>What the last listing of the mirror of the common directory found in each directory of it, as <see cref="_listedTree"/> is kept.</summary>
    private IReadOnlyDictionary<string, ListedDirectory>? _listedGit;

    /// <summary>How the tree's index stood, and which inode it was, when the copy was made or last found the same; null while none is.</summary>
    private (byte[] Identity, long Length, DateTime Written, DateTime Changed)? _taken;

    /// <summary>The hash of the tree's index's bytes the copy was made from, as they were before any refresh; null while none is.</summary>
    private byte[]? _takenHash;

    private TreeMirror(IHeldNative native, HiddenPlaces hidden, string tree, string anchor, string gitDirectory, string commonDirectory, string gitWithin, string place, bool gitMirrored, Func<IReadOnlyList<GitObjectStore>> objects, Func<string, GitObjectStore?> submoduleObjects, Func<string, WrittenAnswer> workWrites, Func<IReadOnlyList<string>> configurations, Func<string, string?> environment, bool windows, Func<string, string, bool> others)
    {
        _native = native;
        _hidden = hidden;
        _tree = tree;
        _anchor = anchor;
        _gitDirectory = gitDirectory;
        _commonDirectory = commonDirectory;
        _gitWithin = gitWithin;
        _place = place;
        _gitMirrored = gitMirrored;
        _objects = objects;
        _submoduleObjects = submoduleObjects;
        _workWrites = workWrites;
        _configurations = configurations;
        _environment = environment;
        _windows = windows;
        _others = others;
    }

    /// <summary>The configuration files the isolation seals, the person's own, whole, as the mirror was told them now.</summary>
    internal IReadOnlyList<string> SealedConfigurations => _configurations();

    /// <summary>The mirror's own place: the work tree of the mirror (<see cref="Path"/>) in a directory named <c>tree</c> in it, the copy of the index beside it.</summary>
    public string Place => _place;

    /// <summary>The work tree of the mirror: the tree as the program asked over it is given it, in place of the tree.</summary>
    public string Path => System.IO.Path.Join(_place, Work);

    /// <summary>
    /// The mirror of the tree's common git directory, in the mirror's own place: what git over the mirror is given as its
    /// common directory (<c>GIT_COMMON_DIR</c>), synced by <see cref="SyncGit"/>.
    /// </summary>
    public string GitPath => System.IO.Path.Join(_place, GitRoot);

    /// <summary>
    /// The mirror of the tree's own git directory: <see cref="GitPath"/> where the two are one, as a main checkout's and a
    /// submodule's are, and the linked worktree's record in it else - what git over the mirror is given as its git directory
    /// (<c>GIT_DIR</c>), and what the mirror's own <c>.git</c> leads to.
    /// </summary>
    public string GitDirectoryPath => _gitWithin.Length == 0 ? GitPath : System.IO.Path.Join(GitPath, _gitWithin.Replace('/', System.IO.Path.DirectorySeparatorChar));

    /// <summary>
    /// Whether the configuration the mirror holds of the tree's git directory is one the tool made, as the last
    /// <see cref="SyncGit"/> left it - the work's made safe, or the person's made whole - so a command that writes it would
    /// write the tool's file, which no sync back carries; or left out, so one would write where nothing was.
    /// </summary>
    public bool ConfigurationMade => _knownGit.Made.Contains("config") || _knownGit.LeftOut.ContainsKey("config");

    /// <summary>
    /// Whether the mirror of the git directory leaves the record of a linked worktree out, as the last <see cref="SyncGit"/>
    /// left it: where the work writes the git directory and its <c>worktrees</c> holds anything now - looked at anew, through
    /// the git directory held, as the times a sync stands a directory by say nothing of what is below it. An empty one records
    /// no worktree: git leaves none, but the isolation makes one in every git directory the work writes, to seal it
    /// (<see cref="AgentIsolation.GitPlacesAsync"/>), so an agent's repository holds one from its first isolated run on.
    /// </summary>
    /// <exception cref="IOException">It could not be looked at.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not list it.</exception>
    public bool LeavesARecordOut()
    {
        if (!_knownGit.LeftOut.ContainsKey(Worktrees))
        {
            return false;
        }

        using var real = Anchored(_native, _anchor, _commonDirectory);

        switch (real.KindOf(Worktrees))
        {
            case PathKind.None:
                return false;

            case PathKind.Directory:
                using (var records = real.Below(Worktrees, make: false))
                {
                    return records.Entries().Count > 0;
                }

            default:
                return true;
        }
    }

    /// <summary>The copy of the tree's index, where the mirror keeps it (<see cref="TakeIndex"/>); nothing is there until one is taken.</summary>
    public string IndexPath => System.IO.Path.Join(_place, Index);

    /// <summary>
    /// What the mirror leaves out of the tree as the last <see cref="Sync"/> left it, by its path from the tree and why; nothing
    /// where all of the tree is in it. Kept for a directory the sync did not list, as nothing in it changed. A name that is no
    /// UTF-8 is said by its bytes as the system gave them, escaped (<see cref="HeldName.Said"/>).
    /// </summary>
    public IReadOnlyList<LeftOutOf> LeftOut => [.. Said(known => known.LeftOut)];

    /// <summary>
    /// Each entry the mirror holds as a copy because the system refused a hard link of it (<see cref="Walking.Filed"/>), by its path
    /// from the tree, with the system's reason as it was first given: the tree's mirror record. Said once for an entry, copied
    /// again only where the tree's file changed, forgotten where the link is granted or the tree no longer holds the entry. A
    /// file of a git directory git writes in place, which the mirror holds as a copy whatever the system grants
    /// (<see cref="WrittenInPlace"/>), is none of them.
    /// </summary>
    public IReadOnlyList<LeftOutOf> Copies
        => [.. Said(known => known.Copies.Where(pair => pair.Value.Why is not null).Select(pair => KeyValuePair.Create(pair.Key, pair.Value.Why!)))];

    /// <summary>
    /// Each file the tool made in a git directory the mirror holds that does not carry what the work's says, as the last
    /// <see cref="Sync"/> made it, by its path from the tree, with what it does not carry that a reader of the repository
    /// would miss (<see cref="GitMadeConfiguration.NotCarried"/>): a configuration's remote whose address git may not reach,
    /// a conditional include.
    /// </summary>
    public IReadOnlyList<LeftOutOf> Narrowed => [.. Said(known => known.Narrowed)];

    /// <summary>
    /// Makes the mirror of <paramref name="tree"/> in <paramref name="place"/>: a sync back a crash left part way finished
    /// first from what it left (<see cref="Finished"/>) - in the place, and in each mirror of a nested repository kept in its
    /// <see cref="Below"/>, by the tree and the common directory each names (<see cref="Of"/>) - then everything in the place
    /// removed, the place itself kept, as the isolation hides it by what it is - its lock is kept elsewhere
    /// (<see cref="MirrorLock"/>), where no clearing reaches it; then in it the work tree's root, holding one
    /// link named <c>.git</c> to the mirror of the tree's own git directory (<see cref="GitDirectoryPath"/>) where an open can
    /// wait (<see cref="IHeldNative.WaitsOnOpens"/>) and none where none can, as no git is given the mirror's work tree there
    /// but an init, which makes its own, and the root of
    /// the mirror of its common one (<see cref="GitPath"/>). Nothing of the tree is in it until <see cref="Sync"/>, and nothing
    /// of its git directories until <see cref="SyncGit"/>.
    /// </summary>
    /// <param name="native">How the directories held are acted on; this system's own, or what a test stands in for it.</param>
    /// <param name="hidden">What is hidden here, which the mirror takes nothing of.</param>
    /// <param name="tree">The tree's root, whole.</param>
    /// <param name="gitDirectory">Its real git directory, whole: its common directory, or a linked worktree's record in that.</param>
    /// <param name="place">
    /// The mirror's own place, whole and below a root: on the tree's own file system, as every file is linked into it, and
    /// where the work cannot reach - a place the isolation hides.
    /// </param>
    /// <param name="gitMirrored">
    /// Whether the work writes the tree's git directory - a repository of its own: its configuration made by the tool of
    /// the work's, never the person's kept whole, and the records of its submodules and linked worktrees left out.
    /// </param>
    /// <param name="objects">
    /// The pinned repositories' object directories an <c>objects/info/alternates</c> the mirror holds may name, each with
    /// whether a live launch's work may write it - named through the mirror's own of it then (<see cref="Borrowed"/>) -
    /// asked at each sync, as more are pinned; none where null.
    /// </param>
    /// <param name="commonDirectory">The common directory <paramref name="gitDirectory"/> shares, whole; that one where null.</param>
    /// <param name="workWrites">Whether any live launch's work may write the directory given, whole, with why where that cannot be told (<see cref="GitDirectoryPins.Writing"/>); every one where null.</param>
    /// <param name="anchor">
    /// The launch's tree, whole, where <paramref name="tree"/> is one met below it: the tree, and each git directory below
    /// the anchor, held from it name by name by handles, never through a link (<see cref="Anchored"/>), so a directory on
    /// the way the work replaced by a link - after the pin was judged, while git ran - is refused, never followed, by the
    /// sync, the copy of the index and the sync back alike; <paramref name="tree"/> itself where null.
    /// </param>
    /// <param name="configurations">
    /// The configuration files the isolation seals, the person's own, whole, asked at each sync: an include of one in a
    /// configuration the tool makes is carried whole (<see cref="SealedConfigurations"/>); none where null.
    /// </param>
    /// <param name="environment">Reads the environment git reads its home from; this process's own where null, which every git of the tool's inherits.</param>
    /// <param name="platform">Says which system git runs on, for how it reads a remote's address (<see cref="GitTransport.Of"/>); this machine where null.</param>
    /// <param name="submoduleObjects">Answers for an object directory that is a submodule's of a pinned repository, which an alternates may name as it may one of <paramref name="objects"/>; none is where null.</param>
    /// <param name="others">Whether a directory of the tree whose <c>.git</c> file names the git directory given is the checkout of another repository; none is where null.</param>
    /// <exception cref="ArgumentException"><paramref name="place"/> is no whole path below a root.</exception>
    /// <exception cref="IOException">
    /// What was there could not be removed, or the place could not be made; or <paramref name="gitDirectory"/> is neither its
    /// common directory nor a linked worktree's record in it, which no mirror holds.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">This process may not remove what was there, or make the place.</exception>
    public static TreeMirror Hold(IHeldNative native, HiddenPlaces hidden, string tree, string gitDirectory, string place, bool gitMirrored = false, Func<IReadOnlyList<GitObjectStore>>? objects = null, string? commonDirectory = null, Func<string, WrittenAnswer>? workWrites = null, string? anchor = null, Func<IReadOnlyList<string>>? configurations = null, Func<string, string?>? environment = null, Platform.IHostPlatform? platform = null, Func<string, GitObjectStore?>? submoduleObjects = null, Func<string, string, bool>? others = null)
    {
        ArgumentNullException.ThrowIfNull(native);
        ArgumentNullException.ThrowIfNull(hidden);
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);
        ArgumentException.ThrowIfNullOrWhiteSpace(gitDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(place);

        if (!System.IO.Path.IsPathFullyQualified(place) || System.IO.Path.GetDirectoryName(place) is not { })
        {
            throw new ArgumentException($"'{place}' is no whole path below a root, and a mirror is made below one.", nameof(place));
        }

        var common = commonDirectory ?? gitDirectory;
        var within = GitWithin(gitDirectory, common)
            ?? throw new IOException($"'{gitDirectory}' is neither its common directory '{common}' nor a linked worktree's record in it, and no mirror holds another git directory");

        // A sync back a crash stopped part way is finished first, from the mirror it left, before that is removed - and so is
        // one of each nested repository's mirror kept in the place, by the tree that mirror names.
        var from = anchor ?? tree;
        List<LeftOutOf> finished = [.. FinishPending(native, new BackRoots(tree, System.IO.Path.Join(place, Work), common, System.IO.Path.Join(place, GitRoot)) { Anchor = from }, place), .. FinishedBelow(native, tree, place)];

        try
        {
            Cleared(native, place);

            using var own = HeldDirectory.Hold(native, System.IO.Path.GetDirectoryName(place)!, place, make: true);
            using var root = own.Below(Work, make: true);
            own.Below(GitRoot, make: true).Dispose();
            if (native.WaitsOnOpens)
            {
                root.MakeLink(within.Length == 0 ? System.IO.Path.Join(place, GitRoot) : System.IO.Path.Join(place, GitRoot, within.Replace('/', System.IO.Path.DirectorySeparatorChar)), GitFile.Name);
            }

            own.Write(Of, stream => stream.Write(Encoding.UTF8.GetBytes(tree + "\0" + common)), waits: false);
        }
        catch (Exception ex) when (finished.Count > 0 && KnownCauses.FileFailure(ex))
        {
            // What the finish did not carry is never dropped: its journal is gone, so the failure carries it.
            throw new IOException(
                ReportText.Clauses([
                    Why(ex),
                    "the sync back a crash stopped part way, finished first, did not carry "
                        + string.Join(", ", finished.Select(left => left.Path.Length == 0 ? left.Why : $"'{left.Path}' ({left.Why})"))]),
                ex);
        }

        return new TreeMirror(native, hidden, tree, from, gitDirectory, common, within, place, gitMirrored, objects ?? (() => []), submoduleObjects ?? (_ => null), workWrites ?? (_ => WrittenAnswer.Written), configurations ?? (() => []), environment ?? Environment.GetEnvironmentVariable, (platform ?? new Platform.HostPlatform()).Current == Platform.PlatformId.Windows, others ?? ((_, _) => false)) { Finished = finished };
    }

    /// <summary>
    /// Whether the entry <paramref name="name"/> of a git directory the mirror holds, at <paramref name="inGit"/> from it - its
    /// names parted by <c>/</c> - is passed in silence, mirrored not and said not, as no git over the mirror reads it: a
    /// mirror's place, at the top or in a linked worktree's record; the hooks, as no hook runs over a mirror; and where the
    /// isolation seals the git directory (<paramref name="own"/> false), its submodules' git directories, as a question in a
    /// submodule is asked over that one's own mirror, and its own <c>commondir</c>, as git over the mirror is given its
    /// common directory. The one rule the sync and the way back both hold to.
    /// </summary>
    private static bool Passed(string inGit, string name, bool own)
        => (inGit.Length == 0 && (Names.Equals(name, GitMirrors.PlaceName) || Names.Equals(name, "hooks")
                || (!own && (Names.Equals(name, "modules") || Names.Equals(name, AgentIsolation.CommonDirectoryFile)))))
            || (IsRecord(inGit) && Names.Equals(name, GitMirrors.PlaceName));

    /// <summary>
    /// Why the entry <paramref name="name"/> at the top of a git directory the work writes, which the mirror holds, is left
    /// out, whatever it is; null where it is held: a worktree's own file, which leads git elsewhere (<see cref="GitPointer"/>),
    /// and the git directories of its submodules and its linked worktrees (<see cref="OthersOut"/>).
    /// </summary>
    private static string? GitDirectoryOut(string name)
        => Names.Equals(name, "config.worktree") || Names.Equals(name, AgentIsolation.CommonDirectoryFile) || Names.Equals(name, "gitdir") ? GitPointer
            : Names.Equals(name, "modules") || Names.Equals(name, Worktrees) ? OthersOut
            : null;

    /// <summary>Whether <paramref name="inGit"/>, a path from a git directory the mirror holds, its names parted by <c>/</c>, is a linked worktree's record: <c>worktrees/&lt;name&gt;</c>.</summary>
    private static bool IsRecord(string inGit)
        => inGit.Split('/') is [var records, var one] && Names.Equals(records, Worktrees) && one.Length > 0;

    /// <summary>
    /// The path of <paramref name="gitDirectory"/> from <paramref name="common"/>, its names parted by <c>/</c>: empty where they
    /// are one, <c>worktrees/&lt;name&gt;</c> where it is a linked worktree's record there; null where it is neither, a git
    /// directory no mirror holds.
    /// </summary>
    private static string? GitWithin(string gitDirectory, string common)
    {
        var from = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(common));
        var to = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(gitDirectory));

        if (string.Equals(from, to, PathCase.Compared))
        {
            return string.Empty;
        }

        return string.Equals(System.IO.Path.GetDirectoryName(to), System.IO.Path.Join(from, Worktrees), PathCase.Compared)
            && System.IO.Path.GetFileName(to) is { Length: > 0 } name && name is not ("." or "..")
            ? $"{Worktrees}/{name}"
            : null;
    }

    /// <summary>
    /// <paramref name="directory"/> - a tree, or a git directory - held from <paramref name="anchor"/>, name by name by
    /// handles, never through a link, where it is the anchor or below it; from itself where it is not, as a git directory the
    /// isolation seals outside the tree is: the one way the mirror holds what the work may have replaced since its pin was
    /// judged.
    /// </summary>
    /// <exception cref="LinkOnTheWayException">A link stands on the way, or at the directory.</exception>
    /// <exception cref="IOException">A directory on the way could not be held.</exception>
    internal static HeldDirectory Anchored(IHeldNative native, string anchor, string directory)
    {
        var whole = System.IO.Path.TrimEndingDirectorySeparator(directory);
        var from = System.IO.Path.TrimEndingDirectorySeparator(anchor);

        return HeldDirectory.Hold(
            native,
            string.Equals(from, whole, PathCase.Compared) || PathContainment.IsBelow(from, whole, PathCase.Compared) ? from : whole,
            whole,
            make: false);
    }

    /// <summary>
    /// Finishes the sync back a crash left part way in each mirror of a nested repository kept in <paramref name="place"/>'s
    /// <see cref="Below"/> (<see cref="FinishPending"/>), by the tree and the common directory each names (<see cref="Of"/>),
    /// each path said from <paramref name="tree"/>; one that names no tree, or none that can be read, is said and its journal
    /// left to go with it.
    /// </summary>
    private static List<LeftOutOf> FinishedBelow(IHeldNative native, string tree, string place)
    {
        var left = new List<LeftOutOf>();
        HeldDirectory? below;

        try
        {
            using var own = HeldDirectory.Hold(native, place, place, make: false);

            if (own.KindOf(Below) != PathKind.Directory)
            {
                return left;
            }

            below = own.Below(Below, make: false);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return left;
        }

        using (below)
        {
            foreach (var entry in below.Entries().Where(entry => entry is { Kind: PathKind.Directory, Told: true }))
            {
                var nested = System.IO.Path.Join(place, Below, entry.Name);

                try
                {
                    using var held = below.Below(entry.Name, make: false);

                    if (held.KindOf(Journal) != PathKind.File)
                    {
                        continue;
                    }

                    var (named, common) = OfRead(held);
                    var from = PathContainment.Forward(SpeltPath.Relative(tree, named, PathCase.Compared));
                    var roots = new BackRoots(named, System.IO.Path.Join(nested, Work), common, System.IO.Path.Join(nested, GitRoot)) { Anchor = tree };
                    left.AddRange(FinishPending(native, roots, nested).Select(one => one with { Path = one.Path.Length == 0 ? from : $"{from}/{one.Path}" }));
                }
                catch (Exception ex) when (KnownCauses.FileFailure(ex))
                {
                    left.Add(new LeftOutOf(string.Empty, $"a sync back of the mirror at '{nested}' stopped part way, and the tree it was of could not be told ({Why(ex)}): what git wrote over it may not all be in that tree"));
                }
            }
        }

        return left;
    }

    /// <summary>
    /// The tree and the common directory a mirror's place names (<see cref="Of"/>): the tree, then a NUL and the common
    /// directory; the common directory null where the place names the tree alone.
    /// </summary>
    /// <exception cref="IOException">It could not be read.</exception>
    private static (string Tree, string? Common) OfRead(HeldDirectory own)
    {
        string named;

        using (var read = own.OpenRead(Of))
        using (var text = new StreamReader(read, Encoding.UTF8))
        {
            named = text.ReadToEnd();
        }

        var at = named.IndexOf('\0', StringComparison.Ordinal);

        return at < 0 ? (named, null) : (named[..at], named[(at + 1)..]);
    }

    /// <summary>
    /// The mirror's copy of the tree's index, for a question to read where it names it by <c>GIT_INDEX_FILE</c> instead of
    /// the tree's own: the tree's index read by its handle in the mirror of its git directory - the very inode, linked and
    /// told regular by <see cref="SyncGit"/> - never by a path the work wrote. Compared
    /// first by how it stands - which inode, how long, its times - and, where that moved, by its bytes: a copy is made only
    /// where the bytes differ from those the copy was made from, so an index git rewrote with the same bytes is not copied
    /// again. A copy has the time of last write of the index it was made from, never a later one, for git weighs each file's time against it. One newly made is said fresh (<see cref="IndexCopy.Fresh"/>), for the owner to refresh once in place, as
    /// the link moved every file's change time; where the tree has no index, none is in the mirror, and git reads an empty
    /// one there as it would in the tree.
    /// </summary>
    /// <returns>The copy's path, and whether it was made now.</returns>
    /// <exception cref="IOException">The tree's index could not be read, or the copy not written.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read the tree's index or write the copy.</exception>
    public IndexCopy TakeIndex()
    {
        using var git = Anchored(_native, _anchor, GitDirectoryPath);
        using var own = HeldDirectory.Hold(_native, _place, _place, make: false);

        if (git.StandingOf(Index) is not { } standing || git.IdentityOf(Index) is not { } identity)
        {
            // No index of the tree's, so none of the mirror's.
            Gone(own, Index);
            _taken = null;
            _takenHash = null;

            return new IndexCopy(IndexPath, Fresh: false);
        }

        if (_taken is { } taken && taken.Identity.AsSpan().SequenceEqual(identity) && standing.Length == taken.Length
            && standing.Written == taken.Written && standing.Changed == taken.Changed && own.KindOf(Index) == PathKind.File)
        {
            return new IndexCopy(IndexPath, Fresh: false);
        }

        byte[] bytes;

        using (var opened = git.OpenRead(Index))
        {
            using var whole = new MemoryStream();
            opened.CopyTo(whole);
            bytes = whole.ToArray();
        }

        var hash = FileContentHash.BytesOf(bytes);
        var same = _takenHash is not null && _takenHash.AsSpan().SequenceEqual(hash) && own.KindOf(Index) == PathKind.File;

        if (!same)
        {
            // By the index's own time git tells an entry it must read by content, one written no earlier than the index: a copy younger than it would have git trust such an entry.
            own.Write(Index, stream => stream.Write(bytes), written: standing.Written, waits: false);
            _takenHash = hash;
        }

        _taken = (identity, standing.Length, standing.Written, standing.Changed);

        return new IndexCopy(IndexPath, Fresh: !same);
    }

    /// <summary>
    /// Takes into the mirror what changed in the tree since the last sync, and removes what the tree no longer holds: the
    /// tree walked by handles, two directories held at a time (<see cref="HeldDirectory.WalkWhere(HeldDirectory, Func{HeldDirectory, HeldName, string, bool}, CancellationToken)"/>),
    /// a directory stood since the last sync opened and not listed, a link held as itself where it leads no further than the
    /// mirror's work tree (<see cref="Walking.HeldAsLink"/>), weighed again against the whole mirror at the sync's end
    /// (<see cref="Walking.Weighed"/>). What is left out is said (<see cref="LeftOut"/>), what is copied for a refused link is
    /// said (<see cref="Copies"/>), and the program asked over the mirror is given all else as the tree has it.
    /// </summary>
    /// <param name="cancellationToken">Stops the sync between entries; what was taken before stands.</param>
    /// <exception cref="IOException">The tree could not be listed, or an entry could not be taken or removed.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not list the tree or the mirror.</exception>
    /// <exception cref="OperationCanceledException">It was stopped.</exception>
    public void Sync(CancellationToken cancellationToken)
    {
        // Before anything is listed: a directory found at times older than these by Settled cannot be given one of them again.
        var now = DateTime.UtcNow;

        // The walk takes the tree's root over and lets it go at its end; this lets it go again where the walk never began.
        using var real = Anchored(_native, _anchor, _tree);

        // The mirror's work tree, the tree as the program will be given it.
        using var mirror = HeldDirectory.Hold(_native, Path, Path, make: false);

        // What no walk enters, by what tells each from every other directory: the tree's git directories and the mirror's own
        // place in them, whatever name or link leads there - mirrored from a root of their own (SyncGit), and a walk inside the
        // place would walk into the mirror it is making, for ever.
        using var walking = new Walking(this, real.FinalPath(), [.. new[] { _gitDirectory, _commonDirectory, _place }.Select(IdentityAt).OfType<byte[]>()], now, cancellationToken);

        _known = walking.Take(real, () => Anchored(_native, _anchor, _tree), mirror, string.Empty, walking.TreeNamed, _known, root: true);
        walking.Weighed(mirror);
        _borrowedTree = walking.BorrowedNamed;
        Unborrowed();
        WorktreesInside = walking.Inside;
    }

    /// <summary>
    /// Each linked worktree of the tree's own repository, and each checkout of another one (<see cref="OtherCheckouts"/>), that stands
    /// inside the tree, as the last <see cref="Sync"/> met it, by its path from the tree: what git is asked of before <see cref="StandIn"/>.
    /// </summary>
    internal IReadOnlyList<string> WorktreesInside { get; private set; } = [];

    /// <summary>Those of <see cref="WorktreesInside"/> an empty git directory of the tool's stands in for in the mirror: another tree, of which git names nothing, stages nothing and carries nothing back.</summary>
    private readonly HashSet<string> _stoodIn = new(Names);

    /// <summary>
    /// Has an empty git directory of the tool's stand in the mirror for the <c>.git</c> file of each linked worktree inside the
    /// tree, so git over the mirror names it as one entry, as it does over the tree - but not where the index holds an entry at
    /// it or below it: a file of this tree's is weighed there as any is, and a submodule's git would be started in it.
    /// </summary>
    /// <param name="held">Those of <see cref="WorktreesInside"/> the index holds an entry at or below.</param>
    /// <exception cref="IOException">The mirror could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not write it.</exception>
    internal void StandIn(IReadOnlySet<string> held)
    {
        _stoodIn.Clear();

        foreach (var inside in WorktreesInside)
        {
            using var mirror = HeldDirectory.Hold(_native, Path, System.IO.Path.Join(Path, inside), make: false);

            if (held.Contains(inside))
            {
                Gone(mirror, GitFile.Name);
                continue;
            }

            Walking.StandIn(mirror, GitFile.Name);
            _stoodIn.Add(inside);
        }
    }

    /// <summary>
    /// Makes the mirror's work tree anew for an init where no work tree is mirrored (<see cref="IHeldNative.WaitsOnOpens"/>
    /// false): emptied, then for each of <paramref name="ways"/> each directory on the way from the tree's root to it that the
    /// tree holds as a directory of its own and outside every hidden place, entered from the root by handles, never through a
    /// link, and made empty in it - so the init runs where it is asked as the tree has it, and the sync back weighs what it made
    /// against the directories alone (<see cref="Listed"/>), carrying what it made and nothing of the tree's.
    /// </summary>
    /// <remarks>
    /// Each directory is weighed against the hidden places below the name the system gives the tree's root, asked once a way
    /// (<see cref="HeldDirectory.FinalPath"/>) - by its name as the way asks it, and by the name the directory above keeps for
    /// it (<see cref="HeldDirectory.KeptNameOf"/>), which another letter case or a short name stands for - a name at a time
    /// from where the one above stands (<see cref="HiddenPlaces.Walked"/>): so a way of n names asks the system and the places
    /// n names' worth, however deep, never naming each directory anew from the root.
    /// </remarks>
    /// <param name="ways">Paths of the tree from its root, their names parted by the system's separator; empty for the root.</param>
    /// <returns>For each way, how many of its names the tree holds so, and the mirror now does.</returns>
    /// <exception cref="IOException">
    /// The tree or the mirror's work tree could not be held, the name the system gives the tree's root not taken, a name on
    /// the way not asked, or a directory made.
    /// </exception>
    internal IReadOnlyList<int> Way(IReadOnlyList<string> ways)
    {
        ArgumentNullException.ThrowIfNull(ways);

        using (var top = HeldDirectory.Hold(_native, Path, Path, make: false))
        {
            top.Empty();
        }

        var made = new List<int>();

        foreach (var way in ways)
        {
            var count = 0;
            var real = Anchored(_native, _anchor, _tree);
            var mirror = HeldDirectory.Hold(_native, Path, Path, make: false);

            // Where each directory on the way stands among the hidden places, from the tree's root as the system names it,
            // asked where the way has a name.
            var stands = _hidden.Walked();
            WalkedPath? named = null;

            try
            {
                foreach (var name in way.Split(System.IO.Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (real.KindOf(name) != PathKind.Directory)
                    {
                        break;
                    }

                    named ??= WalkedPath.Whole(real.FinalPath());

                    var asked = named.Then(name);
                    var kept = real.KeptNameOf(name, asked);
                    var keptAs = string.Equals(kept, name, StringComparison.Ordinal) ? asked : named.Then(kept);

                    if (stands.Holding(asked) is not null || stands.Holding(keptAs) is not null)
                    {
                        break;
                    }

                    named = keptAs;

                    var realBelow = real.Below(name, make: false);
                    real.Dispose();
                    real = realBelow;

                    var mirrorBelow = mirror.Below(name, make: true);
                    mirror.Dispose();
                    mirror = mirrorBelow;
                    count++;
                }
            }
            finally
            {
                real.Dispose();
                mirror.Dispose();
            }

            made.Add(count);
        }

        return made;
    }

    /// <summary>
    /// Takes into the mirror of the tree's common git directory (<see cref="GitPath"/>) what changed in it since the last
    /// sync of it, and removes what it no longer holds, as <see cref="Sync"/> does the tree's - the same walk, from the common
    /// directory: each regular file hard-linked by its handle and kept only once the inode linked is told regular, so a pipe
    /// put at a name git opens - its <c>HEAD</c>, a ref, <c>packed-refs</c>, its index, a loose object - is left out and said,
    /// never in the mirror git is asked over; each directory entered by its handle, one stood since the last sync opened and
    /// not listed, so a sync costs as the git directory's directories and what changed in them; and what is no file of git's,
    /// or names what git over the mirror must not run or read, held as a git directory is (<see cref="TreeMirror"/>). The
    /// mirror's own place, whatever name or link leads there, is never entered. Where <paramref name="own"/> says otherwise of
    /// the git directory than the syncs before were told - a launch since wrote it - what they knew is forgotten, so this
    /// sync holds every directory to the rules it says.
    /// </summary>
    /// <param name="cancellationToken">Stops the sync between entries; what was taken before stands.</param>
    /// <param name="own">Whether the work writes the git directory now (<see cref="Hold"/>'s <c>gitMirrored</c>); as before where null.</param>
    /// <exception cref="IOException">The common directory could not be listed, or an entry could not be taken or removed.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not list the common directory or the mirror.</exception>
    /// <exception cref="OperationCanceledException">It was stopped.</exception>
    public void SyncGit(CancellationToken cancellationToken, bool? own = null)
    {
        if (own is { } writes && writes != _gitMirrored)
        {
            _gitMirrored = writes;
            Forget();
        }

        var now = DateTime.UtcNow;

        using var real = Anchored(_native, _anchor, _commonDirectory);
        using var mirror = HeldDirectory.Hold(_native, GitPath, GitPath, make: false);
        using var walking = new Walking(this, real.FinalPath(), [.. new[] { _place }.Select(IdentityAt).OfType<byte[]>()], now, cancellationToken);

        _knownGit = walking.Take(real, () => Anchored(_native, _anchor, _commonDirectory), mirror, string.Empty, walking.TreeNamed, _knownGit, root: false, inGit: string.Empty, own: _gitMirrored);
        walking.Weighed(mirror);
        Included = walking.IncludedNamed;
        _borrowedGit = walking.BorrowedNamed;
        Unborrowed();

        // The copies of included files an earlier sync made that this one did not: no configuration the mirror holds names one.
        using var place = HeldDirectory.Hold(_native, _place, _place, make: false);

        if (place.KindOf(IncludedRoot) == PathKind.Directory)
        {
            using var copies = place.Below(IncludedRoot, make: false);

            foreach (var entry in copies.Entries())
            {
                if (!int.TryParse(entry.Name, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var made)
                    || made >= walking.CopiesMade || !string.Equals(entry.Name, made.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal))
                {
                    Gone(copies, entry.Name);
                }
            }
        }
    }

    /// <summary>
    /// Each copy the last <see cref="SyncGit"/> made of a file a sealed git directory's configuration includes, by both its
    /// spellings - as made, and as the system names it - with the file it is a copy of, as found: what an answer naming the
    /// copy names instead.
    /// </summary>
    public IReadOnlyList<KeyValuePair<string, string>> Included { get; private set; } = [];

    /// <summary>
    /// Each mirror of an object directory the last syncs kept (<see cref="BorrowedRoot"/>), by both its spellings - as made,
    /// and as the system names it - with the directory it mirrors: what an answer naming the mirror names instead.
    /// </summary>
    public IReadOnlyList<KeyValuePair<string, string>> Borrowed
    {
        get
        {
            var named = new List<KeyValuePair<string, string>>();

            foreach (var (store, mirror) in _borrowedTree.Concat(_borrowedGit).DistinctBy(pair => pair.Value, Names))
            {
                named.Add(new(mirror, store));

                using var held = HeldDirectory.Hold(_native, mirror, mirror, make: false);
                named.Add(new(held.FinalPath(), store));
            }

            return named;
        }
    }

    /// <summary>
    /// Removes each mirror of an object directory (<see cref="BorrowedRoot"/>) the last <see cref="Sync"/> and the last
    /// <see cref="SyncGit"/> both kept none of - no alternates the mirror holds names it - and forgets what the syncs knew of
    /// it: linear in the mirrors kept.
    /// </summary>
    private void Unborrowed()
    {
        foreach (var store in _knownBorrowed.Keys.Where(store => !_borrowedTree.ContainsKey(store) && !_borrowedGit.ContainsKey(store)).ToList())
        {
            _knownBorrowed.Remove(store);
        }

        using var place = HeldDirectory.Hold(_native, _place, _place, make: false);

        if (place.KindOf(BorrowedRoot) != PathKind.Directory)
        {
            return;
        }

        var kept = _borrowedTree.Values.Concat(_borrowedGit.Values).Select(System.IO.Path.GetFileName).ToHashSet(Names);
        using var borrowed = place.Below(BorrowedRoot, make: false);

        foreach (var entry in borrowed.Entries().Where(entry => !entry.Told || !kept.Contains(entry.Name)))
        {
            if (entry.Kind == PathKind.Directory)
            {
                borrowed.DeleteDirectory(entry, CancellationToken.None);
            }
            else
            {
                borrowed.DeleteFile(entry);
            }
        }
    }

    /// <summary>What tells the directory <paramref name="directory"/> from every other, read by its handle; null where this system cannot say.</summary>
    private byte[]? IdentityAt(string directory)
    {
        using var held = HeldDirectory.Hold(_native, directory, directory, make: false);

        return held.Identity();
    }

    /// <summary>An exception's message as a refusal says it, with no full stop at its end.</summary>
    private static string Why(Exception exception) => exception.Message.TrimEnd('.');

    /// <inheritdoc/>
    public void Dispose() => Cleared(_native, _place);

    /// <summary>
    /// Each record <paramref name="records"/> gives of each directory the syncs know, by its path from the tree - one of the
    /// mirror of the common directory after the tree's <c>.git</c> where the common directory is that, else after the common
    /// directory whole: walked on a stack of its own, never a recursion, however deep the tree.
    /// </summary>
    private IEnumerable<LeftOutOf> Said(Func<Known, IEnumerable<KeyValuePair<string, string>>> records)
    {
        var pending = new Stack<(string Prefix, Known Known)>();

        // A mirror of an object directory an alternates names, by that directory, whole: no path of the tree's.
        foreach (var (store, known) in _knownBorrowed)
        {
            pending.Push((store, known));
        }

        pending.Push((Roots.GitSaid, _knownGit));
        pending.Push((string.Empty, _known));

        while (pending.TryPop(out var at))
        {
            foreach (var (name, why) in records(at.Known))
            {
                yield return new LeftOutOf(BackRoots.Below(at.Prefix, name), why);
            }

            foreach (var (name, below) in at.Known.Below)
            {
                pending.Push((BackRoots.Below(at.Prefix, name), below));
            }
        }
    }

    /// <summary>
    /// Whether a <c>.git</c> file or a link at <paramref name="full"/>, its path from the tree as the mirror holds it, leads
    /// git only into the mirror's work tree, where git follows <paramref name="spelled"/> from its directory: the path is
    /// relative, it never goes above the work tree's root, and it never goes into or to the root's <c>.git</c> - the
    /// mirror's link to the real git directory, from which a <c>..</c> leads into the real tree. Judged by what the path says
    /// alone, which is exact once <see cref="Walking.Weighed"/> finds no link on the way before its last name: every name on
    /// the way is then a directory of the mirror's own or nothing, and a <c>..</c> goes where the letters say. These two
    /// rules are this judgement's alone, as no link is met on the way of a path that ends at the root's <c>.git</c> or whose
    /// <c>..</c> leaves the root.
    /// </summary>
    private static bool StaysInTheMirror(string spelled, string full)
    {
        if (spelled.StartsWith('/'))
        {
            return false;
        }

        var depth = (System.IO.Path.GetDirectoryName(full) ?? string.Empty).Split('/', StringSplitOptions.RemoveEmptyEntries).Length;

        foreach (var part in spelled.Split('/'))
        {
            if (part.Length == 0 || part == ".")
            {
                continue;
            }

            if (part == "..")
            {
                if (depth == 0)
                {
                    return false;
                }

                depth--;
                continue;
            }

            if (depth == 0 && Names.Equals(part, GitFile.Name))
            {
                return false;
            }

            depth++;
        }

        return true;
    }

    /// <summary>
    /// Whether a link that stands in a mirror's place is one a mirror holds, by where it stands and what it says, so that one put there by another is told from it: the mirror's own
    /// <c>.git</c>, to the mirror of the git directory in that very place; or, below its work tree and in no git directory there, one that says a path staying in that work tree and
    /// meeting no link on its way, as a link of the tree is held (<see cref="Walking.HeldAsLink"/>, <see cref="Walking.Weighed"/>): two that each stay there by their letters may lead out together. A mirror kept below the place, of a repository of its own, is judged the same from its own. It may be of a sync before this one.
    /// None is on Windows, where a mirror holds no link (<see cref="IHeldNative.MakeLink"/>), and where one says its path in another separator than this reads.
    /// </summary>
    /// <param name="places">The mirror's place, by each path it may have been made by.</param>
    /// <param name="relative">The directory the link is in, from the place, its names parted by <c>/</c>.</param>
    /// <param name="name">The link's name.</param>
    /// <param name="target">What it says; null where that is not told.</param>
    /// <param name="hold">Holds a directory of the place, by its path from it; the caller's to let go. One that cannot be held has the link taken for another's.</param>
    internal static bool Holds(IReadOnlyList<string> places, string relative, string name, LinkTarget? target, Func<string, HeldDirectory> hold)
    {
        ArgumentNullException.ThrowIfNull(hold);

        if (OperatingSystem.IsWindows())
        {
            return false;
        }

        var root = Work;
        var way = relative.Split('/', StringSplitOptions.RemoveEmptyEntries);

        if (way is [Below, var key, ..])
        {
            places = [.. places.Select(place => System.IO.Path.Join(place, Below, key))];
            root = System.IO.Path.Join(Below, key, Work);
            way = way[2..];
        }

        if (target is null || way is not [Work, .. var within])
        {
            return false;
        }

        if (within.Length == 0 && name == GitFile.Name)
        {
            return target.Kind == LinkTargetKind.Whole && places.Any(place => PathContainment.IsInsideOrSame(System.IO.Path.Join(place, GitRoot), System.IO.Path.GetFullPath(target.Path), PathCase.Compared));
        }

        if (target.Kind != LinkTargetKind.Relative
            || within.Append(name).Any(part => Names.Equals(part, GitFile.Name))
            || !StaysInTheMirror(target.Path, string.Join('/', within.Append(name))))
        {
            return false;
        }

        var held = new List<HeldDirectory>();

        try
        {
            held.Add(hold(root));

            foreach (var part in within)
            {
                held.Add(held[^1].Below(part, make: false));
            }

            return !Walking.ThroughALink(held, target.Path);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return false;
        }
        finally
        {
            held.ForEach(static directory => directory.Dispose());
        }
    }

    /// <summary>Removes from <paramref name="mirror"/> whatever is held under <paramref name="name"/>, a link as itself and a directory whole.</summary>
    private static void Gone(HeldDirectory mirror, string name)
    {
        switch (mirror.KindOf(name))
        {
            case PathKind.Directory:
                mirror.DeleteDirectory(name);
                break;

            case PathKind.None:
                break;

            default:
                mirror.DeleteFile(name);
                break;
        }
    }

    /// <summary>
    /// Removes everything in the mirror's place where one is there - what a crash left, a mirror let go, the lock's file an
    /// earlier version kept there - and keeps the place itself, the directory the isolation hides by what it is: one made
    /// anew there would be another, which the isolation's rule for the one before would not hold. What stands there that is
    /// no directory is removed as itself. The place's lock is kept where no clearing reaches it (<see cref="MirrorLock"/>).
    /// </summary>
    private static void Cleared(IHeldNative native, string place)
    {
        var parent = System.IO.Path.GetDirectoryName(place)!;
        var name = System.IO.Path.GetFileName(place);

        using var held = HeldDirectory.Hold(native, parent, parent, make: false);

        if (held.KindOf(name) != PathKind.Directory)
        {
            // Whatever stands there under the mirror's name that is no directory: what a crash, or anything, left.
            Gone(held, name);
            return;
        }

        using var own = held.Below(name, make: false);
        own.Empty();
    }

    /// <summary>
    /// One sync's walk of the tree (<see cref="Take"/>), and each link and <c>.git</c> file it held, weighed again against the
    /// whole mirror at its end (<see cref="Weighed"/>).
    /// </summary>
    /// <param name="owner">The mirror.</param>
    /// <param name="treeNamed">The tree's root as the system names it.</param>
    /// <param name="excluded">What tells the tree's git directory and the mirror's own place from every other directory: no walk enters them.</param>
    /// <param name="now">When the sync began, for the directories stood.</param>
    /// <param name="cancellationToken">Stops the sync between entries.</param>
    private sealed class Walking(TreeMirror owner, string treeNamed, IReadOnlyList<byte[]> excluded, DateTime now, CancellationToken cancellationToken) : IDisposable
    {
        /// <summary>The place's staging directory, held the first time a file is linked this walk; let go with the walk.</summary>
        private HeldDirectory? _staging;

        /// <summary>The place's staging directory (<see cref="StagingRoot"/>), made where it is not there.</summary>
        private HeldDirectory Staging => _staging ??= HeldDirectory.Hold(owner._native, owner._place, System.IO.Path.Join(owner._place, StagingRoot), make: true);

        /// <summary>Lets the staging directory go.</summary>
        public void Dispose() => _staging?.Dispose();

        /// <summary>Each link and <c>.git</c> file the mirror holds this sync, with what it says (<see cref="Weighed"/>).</summary>
        private readonly List<Saying> _says = [];

        /// <summary>Each copy of a file a configuration includes this sync made, by both its spellings, with the file it is a copy of (<see cref="Copied(byte[], string)"/>).</summary>
        private readonly List<KeyValuePair<string, string>> _copies = [];

        /// <summary>How many copies of files a configuration includes this sync made: the name of the next.</summary>
        private int _copied;

        /// <summary>Each object directory this sync kept a mirror of (<see cref="Borrowed"/>), whole, with that mirror: each synced once a sync, however many alternates name it.</summary>
        private readonly Dictionary<string, string> _borrowed = new(Names);

        /// <summary>Each object directory this sync kept a mirror of, whole, with that mirror (<see cref="Borrowed"/>).</summary>
        public IReadOnlyDictionary<string, string> BorrowedNamed => _borrowed;

        /// <summary>The pinned repositories' object directories as this sync found them, each by its directory (<see cref="GitObjectStore.ByObjects"/>).</summary>
        private IReadOnlyDictionary<string, GitObjectStore>? _stores;

        /// <summary>The one walk of the chains of alternates this sync reads (<see cref="Alternates"/>).</summary>
        private GitAlternatesWalk? _alternates;

        /// <summary>The pinned repositories' object directories, each by its directory, as this sync found them: asked once a sync.</summary>
        private IReadOnlyDictionary<string, GitObjectStore> Stores => _stores ??= GitObjectStore.ByObjects(owner._objects());

        /// <summary>The submodules' object directories asked of this sync, each judged once (<see cref="PinnedStore"/>).</summary>
        private readonly Dictionary<string, GitObjectStore?> _submoduleStores = new(PathCase.Comparer);

        /// <summary>The object directory <paramref name="whole"/> where it is a pinned repository's or that of a submodule of one; null where it is neither.</summary>
        private GitObjectStore? PinnedStore(string whole)
        {
            if (Stores.TryGetValue(whole, out var store) || _submoduleStores.TryGetValue(whole, out store))
            {
                return store;
            }

            return _submoduleStores[whole] = owner._submoduleObjects(whole);
        }

        /// <summary>
        /// The one walk of the chains of alternates this sync reads (<see cref="GitAlternatesWalk"/>), which every alternates it
        /// makes asks - the tree's and each borrowed store's - so each store is read and judged once a sync however many name
        /// it: one a pinned repository's judged by whether the work may write it (<see cref="GitObjectStore.Written"/>), any
        /// other by whether a place the work writes holds it; each one's own alternates read as this sync reads a file
        /// (<see cref="Bytes(string, out string)"/>) - never into a hidden place, never waiting on a pipe.
        /// </summary>
        private GitAlternatesWalk Alternates => _alternates ??= new GitAlternatesWalk(
            whole => PinnedStore(whole)?.Written ?? owner._workWrites(whole).Writes,
            store => Bytes(System.IO.Path.Join(store, GitAlternates.Information, GitAlternates.FileName), out var held) is { } read
                ? (read, System.IO.Path.GetDirectoryName(held!)!)
                : null);

        /// <summary>How many copies of files a configuration includes this sync made, named <c>0</c> on.</summary>
        public int CopiesMade => _copied;

        /// <summary>The tree's root as the system names it.</summary>
        public string TreeNamed => treeNamed;

        /// <summary>
        /// One walk of a directory of the tree (<paramref name="real"/>), its entries taken into the mirror's directory for it
        /// (<paramref name="mirror"/>): the tree's root. A link met in it is held as itself, never followed
        /// (<see cref="HeldAsLink"/>). The walk takes <paramref name="real"/> over and lets it go at its end;
        /// <paramref name="mirror"/> is the caller's to let go; every directory the walk enters below is let go as it is left,
        /// or at the end however the walk ends.
        /// </summary>
        /// <param name="real">The tree's directory, held: taken over, let go at the end.</param>
        /// <param name="again">Holds the tree's directory anew, so a directory that goes while the walk is below it is passed over as one gone, whoever's it was, and the walk goes on.</param>
        /// <param name="mirror">The mirror's directory for it, held: its caller's.</param>
        /// <param name="prefix">The directory's path from the tree, as the mirror holds it; empty for the root.</param>
        /// <param name="named">The directory as the system names it, for the hidden places.</param>
        /// <param name="was">What the last sync knew of the directory; null where it knew nothing.</param>
        /// <param name="root">Whether this is the tree's root, whose own <c>.git</c> is never mirrored.</param>
        /// <param name="inGit">Where the directory is a git directory the mirror holds, its path from that one: empty for the common directory's own; null where it is none.</param>
        /// <param name="own">Whether that git directory is the work's to write (<see cref="Level.Own"/>).</param>
        /// <returns>What this sync knows of the directory.</returns>
        public Known Take(HeldDirectory real, Func<HeldDirectory> again, HeldDirectory mirror, string prefix, string named, Known? was, bool root, string? inGit = null, bool own = false)
        {
            var levels = new Stack<Level>();
            var top = new Level(mirror, prefix, named, standing: null, was, listed: true, owner._hidden.AnyBelow(named)) { InGit = inGit, Own = own };
            levels.Push(top);

            try
            {
                foreach (var step in HeldDirectory.WalkWhere(
                    real,
                    (parent, entry, relative) => Enters(levels.Peek(), parent, entry, root && relative.Length == 0),
                    _ => Listing(levels.Peek()),
                    again,
                    cancellationToken))
                {
                    var current = levels.Peek();

                    switch (step.Kind)
                    {
                        case HeldWalkKind.Entering:
                            current.Seen.Add(step.Entry.Name);
                            levels.Push(Enter(current, step.Child!, step.Entry.Name));
                            break;

                        case HeldWalkKind.Met:
                            current.Seen.Add(step.Entry.Name);
                            Met(current, step.Directory, step.Entry, root);
                            break;

                        case HeldWalkKind.Left:
                            var done = levels.Pop();
                            Left(done);
                            levels.Peek().Now.Below[step.Entry.Name] = done.Now;
                            done.Mirror.Dispose();
                            break;

                        case HeldWalkKind.Gone:
                            // Entered, and gone before it was left: nothing is known of it, and the directory it was in is
                            // listed again at the next sync. What the mirror holds under the outermost such name is settled by
                            // what the walk says of that name next.
                            levels.Pop().Mirror.Dispose();
                            levels.Peek().Unstandable = true;
                            break;

                        case HeldWalkKind.Fell or HeldWalkKind.Unread:
                            // Gone since it was listed, a link or a file put in its place, or not to be listed: the mirror holds none
                            // of what it held under the name, and takes what stands there now as what that is. One that was entered
                            // and could not be listed was pushed at its entering, as the walk pushed none for it: let go here.
                            if (step.Kind == HeldWalkKind.Unread)
                            {
                                levels.Pop().Mirror.Dispose();
                            }

                            Fell(levels.Peek(), step);
                            break;
                    }
                }

                Left(levels.Pop());

                return top.Now;
            }
            finally
            {
                // Where the sync was stopped or failed, the directories still in are let go; the top's by its caller.
                foreach (var level in levels)
                {
                    if (level.Mirror != mirror)
                    {
                        level.Mirror.Dispose();
                    }
                }
            }
        }

        /// <summary>
        /// Whether the walk enters the directory <paramref name="entry"/> of <paramref name="parent"/>, whose level is
        /// <paramref name="level"/>: never the tree's own <c>.git</c> (at its root, <paramref name="atRoot"/>), never one whose
        /// name is no UTF-8 (<see cref="HeldName.Bytes"/>), which is said whole as the walk meets it, and never one refused
        /// (<see cref="Refusal"/>), whose reason is kept for when the walk meets it. Every other is entered: one stood since the
        /// last sync is opened and not listed (<see cref="Listing"/>).
        /// </summary>
        private bool Enters(Level level, HeldDirectory parent, HeldName entry, bool atRoot)
        {
            if (entry.Kind != PathKind.Directory || !entry.Told || (atRoot && Names.Equals(entry.Name, GitFile.Name)))
            {
                return false;
            }

            // In a git directory the mirror holds: what git over the mirror reads nothing of is passed in silence (Passed); what
            // the mirror leaves out of one the work writes is left out and said (GitDirectoryOut).
            if (level.InGit is { } inGit)
            {
                if (Passed(inGit, entry.Name, level.Own))
                {
                    return false;
                }

                if (inGit.Length == 0 && level.Own && GitDirectoryOut(entry.Name) is { } left)
                {
                    level.Refused[entry.Name] = left;
                    return false;
                }
            }

            if (Refusal(level, parent, entry.Name) is { } why)
            {
                level.Refused[entry.Name] = why;
                return false;
            }

            return true;
        }

        /// <summary>
        /// Why the directory <paramref name="name"/> of <paramref name="parent"/> is not entered; null where it is: a hidden place,
        /// which the work is shown nothing of; the tree's git directory or the mirror's own place, by what tells each from every
        /// other; and one that cannot be told.
        /// </summary>
        private string? Refusal(Level level, HeldDirectory parent, string name)
        {
            if (level.Hidden && owner._hidden.Holding(System.IO.Path.Join(level.Named, name)) is not null)
            {
                return HiddenPlace;
            }

            byte[]? told;

            try
            {
                told = parent.IdentityOf(name);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return $"a directory that cannot be told from another: {Why(ex)}";
            }

            // Gone since it was listed: the walk finds it so as it enters.
            if (told is not { } identity)
            {
                return null;
            }

            return excluded.Any(one => one.AsSpan().SequenceEqual(identity)) ? OwnPlace : null;
        }

        /// <summary>
        /// What the walk is to meet of the directory <paramref name="level"/> stands for, entered now: nothing given, so the walk
        /// lists it, where it is listed (<see cref="Level.Listed"/>); else the directories the last sync knew in it, which are
        /// each looked at by their own times - its other entries stand as they were, as nothing was made, removed or renamed in
        /// it since.
        /// </summary>
        private static IReadOnlyList<HeldName>? Listing(Level level)
            => level.Listed ? null : [.. level.Was!.Below.Keys.Select(name => new HeldName(name, PathKind.Directory))];

        /// <summary>
        /// The level of the directory <paramref name="name"/> of <paramref name="top"/>'s, entered now: the mirror's directory for
        /// it made where the mirror holds none under the name, whatever it holds there that is no directory removed first. It is
        /// listed unless the last sync knew it at the times it stands at now and the mirror holds it: then nothing was made,
        /// removed or renamed in it since, and what the mirror holds of it stands.
        /// </summary>
        private Level Enter(Level top, HeldDirectory child, string name)
        {
            var was = top.Was is { } known && known.Below.TryGetValue(name, out var below) ? below : null;
            var kind = top.Mirror.KindOf(name);

            if (kind is not (PathKind.Directory or PathKind.None))
            {
                Gone(top.Mirror, name);
            }

            var standing = child.Standing();
            var relative = System.IO.Path.Join(top.Relative, name);
            var named = System.IO.Path.Join(top.Named, name);
            var listed = kind != PathKind.Directory || was?.Stood is not { } stood || standing.Written != stood.Written || standing.Changed != stood.Changed;

            // Inside a git directory the mirror holds: its path from that directory. A .git directory entered in the tree is one
            // - a repository's of its own, which the work writes.
            var inGit = top.InGit is { } within ? within.Length == 0 ? name : $"{within}/{name}"
                : Names.Equals(name, GitFile.Name) ? string.Empty
                : null;

            var level = new Level(top.Mirror.Below(name, make: true), relative, named, standing, was, listed, owner._hidden.AnyBelow(named))
            {
                InGit = inGit,
                Own = top.InGit is null || top.Own,
            };

            // What tells the tree's directory from every other, as the sync held it: a sync back weighs it before removing it.
            level.Now.Identity = child.Identity();

            return level;
        }

        /// <summary>
        /// Takes the entry <paramref name="entry"/> the walk met in the directory of <paramref name="level"/>, as what it is: a file
        /// linked or copied, a link held as itself (<see cref="HeldAsLink"/>), and a directory not entered left out with the
        /// reason it was refused for - the tree's own <c>.git</c> at its root (<paramref name="root"/>) excepted, which the
        /// mirror's own link stands for.
        /// </summary>
        private void Met(Level level, HeldDirectory real, HeldName entry, bool root)
        {
            if (root && level.Relative.Length == 0 && Names.Equals(entry.Name, GitFile.Name))
            {
                return;
            }

            // A name that is no UTF-8 (HeldName.Bytes): no told name reaches it, so nothing is done through one to it - said,
            // with its bytes as the system gave them, and a directory so named whole with what it holds.
            if (entry is { Told: false } untold)
            {
                level.Now.LeftOut[untold.Said] = NotUtf8;
                level.Now.Untold[untold.Said] = untold.Bytes!;
                return;
            }

            if (entry.Kind == PathKind.Directory)
            {
                if (level.Refused.TryGetValue(entry.Name, out var refused))
                {
                    LeaveOut(level, entry.Name, refused);
                }

                return;
            }

            if (level.Hidden && owner._hidden.Holding(System.IO.Path.Join(level.Named, entry.Name)) is not null)
            {
                LeaveOut(level, entry.Name, HiddenPlace);
                return;
            }

            // In a git directory the mirror holds, what git over the mirror reads nothing of is passed in silence; a link is left
            // out, as git writes none; and what leads git elsewhere or says what it runs is never the work's own inode: where the
            // work writes the git directory, its configuration is made by the tool and what names another place is left out,
            // and where the isolation seals it, the person's configuration is kept whole.
            if (level.InGit is { } inGit)
            {
                if (Passed(inGit, entry.Name, level.Own))
                {
                    Gone(level.Mirror, entry.Name);
                    return;
                }

                if (entry.Kind == PathKind.Link)
                {
                    LeaveOut(level, entry.Name, GitLink);
                    return;
                }

                if (inGit.Length == 0 && level.Own)
                {
                    if (GitDirectoryOut(entry.Name) is { } left)
                    {
                        LeaveOut(level, entry.Name, left);
                        return;
                    }

                    if (Names.Equals(entry.Name, "config"))
                    {
                        MadeConfiguration(level, entry.Name);
                        return;
                    }
                }

                if (!level.Own && KeptWhole(inGit, entry.Name))
                {
                    WholeConfiguration(level, real, entry.Name);
                    return;
                }
            }

            if (level.Own && OfRemotes(level.InGit))
            {
                LeaveOut(level, entry.Name, RemotesOut);
                return;
            }

            if (string.Equals(level.InGit, "objects/info", PathCase.Compared) && Names.Equals(entry.Name, "alternates"))
            {
                MadeAlternates(level, entry.Name);
                return;
            }

            switch (entry.Kind)
            {
                case PathKind.Link:
                    HeldAsLink(level, real, entry);
                    break;

                case PathKind.File:
                    Filed(level, real, entry.Name, entry.Name);
                    break;
            }
        }

        /// <summary>The home directory git reads a <c>~</c> as (<see cref="Platform.GitHome"/>); null where it reads none.</summary>
        private string? Home => Platform.GitHome.Of(owner._environment, System.IO.Directory.Exists);

        /// <summary>
        /// The names a condition on the git directory is weighed against (<see cref="GitDirectoryNames"/>): the git directory as
        /// named and whole, the directory <c>./</c> stands for, the home as named - from which git reads an include's
        /// <c>~/</c> - and the home's real path, each link on the way followed, which git weighs a condition's <c>~</c> as
        /// (its <c>interpolate_path</c> with the real home); empty where the tool cannot hold it - no directory there, or one it
        /// may not open - and weighs no such condition: kept for git over the mirror to weigh, which reads the same home, and
        /// said.
        /// </summary>
        private GitDirectoryNames NamesOf(string whole, string configurationDirectory)
        {
            var home = Home;
            string? real = null;

            if (home is not null)
            {
                try
                {
                    using var held = HeldDirectory.Hold(owner._native, home, home, make: false);
                    real = held.FinalPath();
                }
                catch (Exception ex) when (KnownCauses.FileFailure(ex))
                {
                    real = string.Empty;
                }
            }

            return new GitDirectoryNames(System.IO.Path.TrimEndingDirectorySeparator(owner._gitDirectory), whole, configurationDirectory, home) { RealHome = real };
        }

        /// <summary>
        /// Whether the configuration <paramref name="name"/> of a git directory the isolation seals, at <paramref name="inGit"/>
        /// from it, is the person's, kept whole (<see cref="WholeConfiguration"/>): its <c>config</c> and <c>config.worktree</c>,
        /// and a linked worktree's own <c>config.worktree</c> in its record.
        /// </summary>
        private static bool KeptWhole(string inGit, string name)
            => (inGit.Length == 0 && Names.Equals(name, "config")) || ((inGit.Length == 0 || IsRecord(inGit)) && Names.Equals(name, "config.worktree"));

        /// <summary>
        /// The configuration <paramref name="name"/> of a git directory the isolation seals from the work (<paramref name="level"/>'s),
        /// the person's own, kept whole: the very file, hard-linked as any of git's, where git over the mirror reads it as it
        /// would where it stands - it includes nothing and weighs nothing of the git directory; and where it includes a file,
        /// which git over the mirror would read as it stands - from the mirror's directory where it is named from the
        /// configuration's own - or holds a conditional include on the git directory, which git over the mirror would weigh
        /// against the mirror's, a file the tool makes of it with each such condition weighed as git weighs it against the
        /// tree's own git directory, each include naming the tool's copy of its file, made the same way, at every depth git
        /// follows (<see cref="WholeOf"/>, <see cref="Included"/>), and nothing else changed
        /// (<see cref="GitMirrorSettings.Whole"/>), what that cannot carry said (<see cref="Known.Narrowed"/>). One the tool cannot
        /// read as git does is left out and said, never kept as it is: what it includes, the tool could not weigh
        /// (<see cref="UnreadableConfiguration"/>). Its directory is listed at each sync, as a file made of it can change with
        /// nothing of the directory's times.
        /// </summary>
        private void WholeConfiguration(Level level, HeldDirectory real, string name)
        {
            level.Unstandable = true;
            var path = System.IO.Path.Join(level.Named, name);

            try
            {
                if (Bytes(path, out var directory) is not { } bytes)
                {
                    // Gone since it was listed: the mirror holds none.
                    Gone(level.Mirror, name);
                    return;
                }

                // A condition on the git directory weighed as git weighs it where it stands: the tree's own git directory as named
                // and whole, the home directory git reads - and the directory of each file the condition is in, whole, as git
                // takes it from the file's own whole name: where the configuration is a link, its target's.
                GitDirectoryNames names;

                using (var own = Anchored(owner._native, owner._anchor, owner._gitDirectory))
                {
                    names = NamesOf(own.FinalPath(), directory ?? real.FinalPath());
                }

                var notCarried = new List<string>();

                if (WholeOf(bytes, path, names, depth: 0, notCarried, made: false) is not { } whole)
                {
                    Filed(level, real, name, name);
                    return;
                }

                Made(level, name, Encoding.UTF8.GetBytes(whole));

                if (notCarried.Count > 0)
                {
                    level.Now.Narrowed[name] = ReportText.Apart(notCarried);
                }
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                LeaveOut(level, name, $"a git directory's configuration the tool could not read: {Why(ex)}");
            }
        }

        /// <summary>
        /// The configuration file at <paramref name="path"/> of a git directory the isolation seals, or one it includes, read
        /// as <paramref name="bytes"/>, made whole (<see cref="GitMirrorSettings.Whole"/>): its conditions on the git
        /// directory weighed from its own directory, whole (<paramref name="names"/>'s, made so), and each file it includes
        /// named by the tool's copy of it (<see cref="Included"/>), at <paramref name="depth"/> and one deeper; what it does
        /// not carry added to <paramref name="notCarried"/>, said from the file where it is not the configuration itself;
        /// <paramref name="made"/> whether it is reached through a configuration the tool made (<see cref="Included"/>);
        /// <paramref name="forbidsRemoteAddresses"/> whether git reads it as a file a condition on the remotes includes, where
        /// a remote's address refuses the configuration whole, as git refuses it (<see cref="GitRemoteAddressRefusedException"/>).
        /// Null where nothing of it is made: it includes nothing and weighs no condition, and git reads it as it stands.
        /// </summary>
        /// <exception cref="GitRemoteAddressRefusedException">It, or a file it includes, sets a remote's address where git refuses one.</exception>
        /// <exception cref="UnreadableConfiguration">The tool cannot read it as git does, so cannot weigh what it includes.</exception>
        /// <exception cref="IOException">A file it includes is in a hidden place, or is no regular file, or could not be read.</exception>
        /// <exception cref="UnauthorizedAccessException">This process may not read a file it includes, or one is a directory.</exception>
        private string? WholeOf(byte[] bytes, string path, GitDirectoryNames names, int depth, List<string> notCarried, bool made, bool forbidsRemoteAddresses = false)
        {
            GitMadeConfiguration? whole;

            try
            {
                whole = GitMirrorSettings.Whole(GitConfigText.ReadBytes(bytes), path, names, (file, forbids) => Included(file, depth + 1, names, notCarried, made, forbids), forbidsRemoteAddresses);
            }
            catch (FormatException ex) when (ex is not TooDeep and not GitRemoteAddressRefusedException)
            {
                throw new UnreadableConfiguration(path, Why(ex));
            }

            if (whole is null)
            {
                return null;
            }

            notCarried.AddRange(depth == 0 ? whole.NotCarried : whole.NotCarried.Select(said => $"in '{path}', {said}"));

            return whole.Text;
        }

        /// <summary>
        /// What an include of the file <paramref name="path"/>, found as git finds it, names in the configuration the tool
        /// makes, where git reads that file at <paramref name="depth"/> - one for the configuration's own includes: null where
        /// nothing is there, as git passes such an include in silence; the file itself where git refuses to read it, deeper
        /// than git follows (ten, git's own bound: the eleventh include refused, and the configuration with it), so git over the
        /// mirror refuses it as git does where it stands, having opened nothing of it; and else the tool's copy of it, in the
        /// mirror's own place (<see cref="IncludedRoot"/>) - made whole as the configuration is, its conditions weighed from its
        /// own directory and the files it includes copied in turn (<see cref="WholeOf"/>), or its very bytes where nothing of
        /// it is made - so git over the mirror reads no include as the work could have left it, whatever place it is in. One
        /// the tool cannot read as git does is left out and said, never handed on as it stands: what it includes in turn, the
        /// tool could not weigh (<see cref="UnreadableConfiguration"/>). One in a place the work may write - a sealed place
        /// below a written one among them, as the work may replace it (<see cref="GitDirectoryPins.WorkWrites"/>) - is the
        /// work's, never carried whole: left out, as git passes an include of nothing, and said. Reached through a configuration the tool made (<paramref name="made"/>), which git over the mirror reads
        /// with every include of the work's in it, its copies start a depth git counts otherwise than where it stands: one
        /// deeper than git follows there refuses the configuration (<see cref="TooDeep"/>), as the made configuration's own do.
        /// </summary>
        /// <exception cref="IOException">The file is in a hidden place, or is no regular file, or could not be read.</exception>
        /// <exception cref="UnauthorizedAccessException">This process may not read it, or it is a directory.</exception>
        /// <exception cref="TooDeep">Reached through a made configuration, it is deeper than git follows.</exception>
        private string? Included(string path, int depth, GitDirectoryNames names, List<string> notCarried, bool made, bool forbidsRemoteAddresses = false)
        {
            byte[] bytes;
            string directory;

            using (var reach = owner._hidden.Reach(path, itself: false))
            {
                if (reach.Hidden)
                {
                    throw new IOException($"'{path}', which it includes, leads into a hidden place, which the tool reads nothing of");
                }

                if (reach.Kind == PathKind.None)
                {
                    return null;
                }

                // As git: the eleventh include deep is refused - once the file is there - and the configuration with it: named for
                // git over the mirror to refuse where it counts the depth as where it stands, and refused here where it does not.
                if (depth > MaximumIncludeDepth)
                {
                    return made ? throw new TooDeep(path) : path;
                }

                if (reach.Parent is not { } parent || reach.Name is not { } name)
                {
                    throw new IOException($"'{path}', which it includes, leads to no file");
                }

                using (var opened = parent.OpenRead(name))
                using (var whole = new MemoryStream())
                {
                    opened.CopyTo(whole);
                    bytes = whole.ToArray();
                }

                // As git weighs a ./ in a condition: from the directory of the file as the system names it, each link followed.
                directory = parent.FinalPath();
            }

            // What the work may write is the work's - a sealed place below a written one among it, which the work may replace -
            // and so may be what it cannot be told whether the work writes, said so (WrittenAnswer.CannotBeTold).
            if (owner._workWrites(directory) is { Writes: true } writes)
            {
                notCarried.Add(writes.Untold is { } untold
                    ? $"include '{path}' ({untold}: what it says may be the work's, which git over the mirror reads none of)"
                    : $"include '{path}' (a file in a place the work writes: what it says is the work's, which git over the mirror reads none of)");
                return null;
            }

            string? carried;

            try
            {
                carried = WholeOf(bytes, path, names with { ConfigurationDirectory = directory }, depth, notCarried, made, forbidsRemoteAddresses);
            }
            catch (UnreadableConfiguration ex)
            {
                notCarried.Add($"include '{path}' (a file the tool cannot read as git does - {ex.Why} - whose own includes it cannot weigh: left out, never handed to git over the mirror as it stands)");
                return null;
            }

            return Copied(carried is null ? bytes : Encoding.UTF8.GetBytes(carried), path);
        }

        /// <summary>
        /// Writes <paramref name="bytes"/> as the next copy of a file a configuration includes, in the mirror's own place
        /// (<see cref="IncludedRoot"/>), named by its order in this sync, and keeps it for the answers to name as
        /// <paramref name="path"/> (<see cref="IncludedNamed"/>).
        /// </summary>
        /// <returns>The copy, as git over the mirror is to name it.</returns>
        private string Copied(byte[] bytes, string path)
        {
            using var own = HeldDirectory.Hold(owner._native, owner._place, owner._place, make: false);
            using var copies = own.Below(IncludedRoot, make: true);
            var name = _copied++.ToString(System.Globalization.CultureInfo.InvariantCulture);
            copies.Write(name, stream => stream.Write(bytes), waits: false);
            var copy = System.IO.Path.Join(owner._place, IncludedRoot, name);
            _copies.Add(new(copy, path));
            _copies.Add(new(System.IO.Path.Join(copies.FinalPath(), name), path));

            return copy;
        }

        /// <summary>Each copy of a file a configuration includes this sync made (<see cref="Copied(byte[], string)"/>), by both its spellings, with the file it is a copy of.</summary>
        public IReadOnlyList<KeyValuePair<string, string>> IncludedNamed => _copies;

        /// <summary>
        /// Whether <paramref name="inGit"/>, a directory's path from the git directory the mirror holds it in, is one where git
        /// keeps its remotes the old way (<c>remotes</c>, <c>branches</c>), or below one: each record there names a place
        /// (<see cref="RemotesOut"/>), and the directories themselves - which git's templates make empty - are held.
        /// </summary>
        private static bool OfRemotes(string? inGit)
            => inGit is not null
                && (Names.Equals(inGit, "remotes") || Names.Equals(inGit, "branches")
                    || inGit.StartsWith("remotes/", PathCase.Compared) || inGit.StartsWith("branches/", PathCase.Compared));

        /// <summary>
        /// The configuration of a git directory the mirror holds (<paramref name="level"/>'s, its file <paramref name="name"/>),
        /// made by the tool in place of the work's (<see cref="GitMirrorSettings"/>): the file and each it includes read as git
        /// reads them (<see cref="Settings"/>), and the keys that run nothing and name no place written, with the remotes as
        /// data, where the mirror does not hold the same already; what it does not carry that a reader would miss kept to be
        /// said (<see cref="Known.Narrowed"/>). Made again at each sync, its directory listed at each, as what it says can change with
        /// nothing of the directory's times. One that cannot be read as git reads it is left out and said: git over the mirror
        /// reads no configuration there.
        /// </summary>
        private void MadeConfiguration(Level level, string name)
        {
            level.Unstandable = true;

            try
            {
                // A condition in a sealed configuration an include carries whole weighed as git weighs it where it stands: from
                // the tree's own git directory, as named and whole.
                GitDirectoryNames names;

                using (var own = Anchored(owner._native, owner._anchor, owner._gitDirectory))
                {
                    var whole = own.FinalPath();
                    names = NamesOf(whole, whole);
                }

                var entries = new List<GitConfigEntry>();
                var carried = new HashSet<GitConfigEntry>();
                var notCarried = new List<string>();
                var sealedConfigurations = owner._configurations().ToHashSet(StringComparer.FromComparison(PathCase.Compared));
                var file = System.IO.Path.Join(level.Named, name);

                // Every remote's address the repository's configuration sets, read first, every include followed: a condition on
                // them in a sealed configuration carried whole is weighed against them all, as git weighs it where it stands.
                var read = new List<GitConfigEntry>();
                Settings(file, read, depth: 0, new Carrying(names, [], [], sealedConfigurations, Collecting: true));
                names = names with { RemoteAddresses = [.. read.Where(entry => entry is { Section: "remote", Subsection: not null, Key: "url", Value: not null }).Select(entry => entry.Value!)] };

                Settings(file, entries, depth: 0, new Carrying(names, carried, notCarried, sealedConfigurations));
                var made = GitMirrorSettings.Made(entries, owner._windows, carried);
                Made(level, name, Encoding.UTF8.GetBytes(made.Text));
                List<string> said = [.. made.NotCarried, .. notCarried];

                if (said.Count > 0)
                {
                    level.Now.Narrowed[name] = ReportText.Apart(said);
                }
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is FormatException)
            {
                LeaveOut(level, name, $"a git directory's configuration the tool could not read as git does: {Why(ex)}");
            }
        }

        /// <summary>
        /// Each key the configuration file at <paramref name="path"/> sets, into <paramref name="entries"/>, in order, as git
        /// reads it (<see cref="GitConfigText.Read"/>): reached by handles, a link followed as git follows one, never into a
        /// hidden place and never waiting on what is no regular file (<see cref="HiddenPlaces.Reach"/>); and each
        /// <c>include.path</c> it holds followed in its place, as git follows one - a path whole, from the home directory where
        /// it starts at <c>~/</c>, or from the file's own directory - one not there passed in silence, each read each time it
        /// is named, and one there deeper than git follows refused as git refuses it (ten, <see cref="MaximumIncludeDepth"/>,
        /// <paramref name="depth"/> the file's) - but an include of a configuration the isolation seals, the person's own
        /// (<see cref="SealedConfigurations"/>), which is carried whole: an include of the tool's copy of it, made whole as a
        /// sealed configuration is - its conditions on the git directory weighed against the tree's own, the files it includes
        /// copied in turn (<see cref="Included"/>) - into <paramref name="carrying"/>'s set, which the made configuration
        /// writes as it is (<see cref="GitMirrorSettings.Made"/>). A conditional include (<c>includeIf</c>) is not followed: the
        /// made configuration holds nothing of it, and says so.
        /// </summary>
        /// <exception cref="FormatException">A file is none git reads, or no UTF-8; or the includes go deeper than git follows, or one starts at another user's home, or at a home where none is set.</exception>
        /// <exception cref="IOException">A file is in a hidden place, or is no regular file, or could not be read.</exception>
        /// <exception cref="UnauthorizedAccessException">This process may not read a file, or one is a directory.</exception>
        private void Settings(string path, List<GitConfigEntry> entries, int depth, Carrying carrying)
        {
            if (Bytes(path) is not { } bytes)
            {
                // Not there: git passes an include in silence, and a configuration gone since it was listed holds nothing.
                return;
            }

            // As git: the eleventh include deep is refused - once the file is there - and git reads none of the configuration.
            if (depth > MaximumIncludeDepth)
            {
                throw new FormatException($"its includes go deeper than git follows (ten), at '{path}'");
            }

            string text;

            try
            {
                text = StrictUtf8.GetString(bytes);
            }
            catch (DecoderFallbackException ex)
            {
                throw new FormatException($"'{path}' is no UTF-8", ex);
            }

            var from = System.IO.Path.GetDirectoryName(path)!;

            foreach (var entry in GitConfigText.Read(text))
            {
                if (entry is not { Section: "include", Subsection: null, Key: "path", Value: { Length: > 0 } included })
                {
                    entries.Add(entry);
                    continue;
                }

                if (included.StartsWith("~/", StringComparison.Ordinal))
                {
                    // As git expands it, from HOME.
                    included = Home is { } home
                        ? System.IO.Path.Join(home, included[2..])
                        : throw new FormatException($"'{path}' includes '{included}', from a home directory, and none is set");
                }
                else if (included.StartsWith('~'))
                {
                    throw new FormatException($"'{path}' includes '{included}', from another user's home, which the tool follows none of");
                }

                var target = System.IO.Path.GetFullPath(included, from);

                // The person's own configuration, which the work cannot write, carried whole - as git reads it where it stands; read
                // as every other where only the addresses of the remotes are collected.
                if (carrying.Sealed.Contains(target) && !carrying.Collecting
                    && Included(target, depth + 1, carrying.Names, carrying.NotCarried, made: true) is { } copy)
                {
                    var whole = new GitConfigEntry("include", null, "path", copy);
                    entries.Add(whole);
                    carrying.Carried.Add(whole);
                    continue;
                }

                Settings(target, entries, depth + 1, carrying);
            }
        }

        /// <summary>
        /// What reading a made configuration carries whole (<see cref="Settings"/>): the names its conditions are weighed
        /// against, the includes carried whole, what they do not carry, to be said, and the configurations the isolation seals,
        /// asked once for the whole reading, so each include met is a lookup.
        /// </summary>
        /// <param name="Names">What a condition on the git directory in a configuration carried whole is weighed against.</param>
        /// <param name="Carried">The includes of the made configuration that carry a sealed one whole.</param>
        /// <param name="NotCarried">What the carried configurations do not carry, to be said.</param>
        /// <param name="Sealed">The configurations the isolation seals, whole.</param>
        /// <param name="Collecting">Whether the reading only collects the keys every file sets, a sealed one's among them, copying nothing.</param>
        private sealed record Carrying(GitDirectoryNames Names, HashSet<GitConfigEntry> Carried, List<string> NotCarried, IReadOnlySet<string> Sealed, bool Collecting = false);

        /// <summary>
        /// The bytes of the file at <paramref name="path"/>, reached by handles, a link followed, never into a hidden place and
        /// never waiting on what is no regular file (<see cref="HiddenPlaces.Reach"/>); null where nothing is there.
        /// </summary>
        /// <exception cref="IOException">It is in a hidden place, or is no regular file, or could not be read.</exception>
        /// <exception cref="UnauthorizedAccessException">This process may not read it, or it is a directory.</exception>
        private byte[]? Bytes(string path) => Bytes(path, out _);

        /// <inheritdoc cref="Bytes(string)"/>
        /// <param name="path">The file.</param>
        /// <param name="directory">The directory the file is in as the system names it whole, each link followed - its own where it is a link; null where nothing is there.</param>
        private byte[]? Bytes(string path, out string? directory)
        {
            directory = null;
            using var reach = owner._hidden.Reach(path, itself: false);

            if (reach.Hidden)
            {
                throw new IOException($"'{path}' leads into a hidden place, which the tool reads nothing of");
            }

            if (reach.Kind == PathKind.None)
            {
                return null;
            }

            if (reach.Parent is not { } parent || reach.Name is not { } name)
            {
                throw new IOException($"'{path}' leads to no file");
            }

            using var opened = parent.OpenRead(name);
            using var whole = new MemoryStream();
            opened.CopyTo(whole);
            directory = parent.FinalPath();

            return whole.ToArray();
        }

        /// <summary>
        /// The <c>objects/info/alternates</c> of a git directory the mirror holds (<paramref name="level"/>'s, its file
        /// <paramref name="name"/>), read as the configuration is (<see cref="Bytes(string, out string)"/>) and as git reads it
        /// (<see cref="GitAlternates.Named"/>) - each line made whole from the object directory as the system names it, as git
        /// resolves one - and kept as a copy made by the tool where each object directory it names is a pinned repository's or a submodule's of one,
        /// or, where the work cannot write the file - in a git directory the isolation seals, and in one the work writes but for that file
        /// (<see cref="GitObjectStore.AlternatesSealed"/>) - one the work cannot write - a
        /// clone made with <c>--reference</c> or <c>--shared</c> keeps its objects - and left out and said where any other is named, as git over
        /// the mirror would open whatever that holds. What git reads is the whole chain - each store's own alternates in turn,
        /// asked of this sync's one walk (<see cref="Alternates"/>), every store read once a sync however many alternates name
        /// it, a borrowed store's copy made from what that walk read of it, as deep as it goes - so no line of the copy names a real
        /// object directory from which git would reach one any live launch's work may write: the tree's own is the mirror's
        /// own objects; another pinned repository's that the work may write (<see cref="GitObjectStore.Written"/>), or whose
        /// chain reaches one, the mirror of it kept in the mirror's own place (<see cref="Borrowed"/>), whose own alternates
        /// are made by this same rule - so a pipe the work put there is never opened, and an object it put there is read as
        /// the mirror holds it; and a line naming any other whose chain reaches one, or one whose alternates could not be read,
        /// leaves the copy out, said. Every other line names its directory whole. Made again at each sync, as the file can
        /// change with nothing of the directory's times.
        /// </summary>
        private void MadeAlternates(Level level, string name)
        {
            level.Unstandable = true;
            var path = System.IO.Path.Join(level.Named, name);

            try
            {
                byte[] bytes;
                string objects;

                // A store this sync's walk read already is read no more: its copy is made from what the walk judged.
                if (Alternates.ReadOf(System.IO.Path.GetDirectoryName(level.Named)!) is { } walked)
                {
                    (bytes, objects) = walked;
                }
                else if (Bytes(path, out var information) is { } read)
                {
                    (bytes, objects) = (read, System.IO.Path.GetDirectoryName(information!)!);
                }
                else
                {
                    // Gone since it was listed: the mirror holds none.
                    Gone(level.Mirror, name);
                    return;
                }

                var own = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.Join(owner._commonDirectory, "objects"));

                // The tree's own objects as the system names them too, where this is their file: a line made whole from there
                // names them so.
                var ownAsNamed = string.Equals(System.IO.Path.GetDirectoryName(level.Named), own, PathCase.Compared) ? objects : own;
                bool IsOwn(string whole) => string.Equals(whole, own, PathCase.Compared) || string.Equals(whole, ownAsNamed, PathCase.Compared);

                var lines = GitAlternates.Named(bytes, objects);
                var directory = System.IO.Path.GetDirectoryName(level.Named)!;
                var works = level.Own && PinnedStore(IsOwn(directory) ? own : directory) is not { AlternatesSealed: true };

                // What git over the mirror reads along each line's chain, asked of this sync's one walk: where the
                // work writes the file only a pinned repository's line is kept, so only those are followed.
                Alternates.Walk(lines.Where(whole => !IsOwn(whole) && (!works || PinnedStore(whole) is not null)));
                var named = new StringBuilder();

                foreach (var whole in lines)
                {
                    if (IsOwn(whole))
                    {
                        named.Append(System.IO.Path.Join(owner.GitPath, "objects")).Append('\n');
                        continue;
                    }

                    var reach = Alternates.ReachOf(whole);

                    if (PinnedStore(whole) is not { } store)
                    {
                        if (works || reach is not null)
                        {
                            throw new IOException(works
                                ? $"it names '{whole}', no pinned repository's object directory"
                                : $"it names '{whole}', no pinned repository's object directory, {reach!.SaidOf(whole)}");
                        }

                        named.Append(whole).Append('\n');
                        continue;
                    }

                    named.Append(reach is not null ? Borrowed(store) : whole).Append('\n');
                }

                Made(level, name, Encoding.UTF8.GetBytes(named.ToString()));
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is ArgumentException)
            {
                LeaveOut(level, name, $"a git directory's alternates the tool keeps no copy of: {Why(ex)}");
            }
        }

        /// <summary>
        /// The mirror of <paramref name="store"/>, a pinned repository's object directory a live launch's work may write - or
        /// whose chain of alternates reaches one (<see cref="GitAlternatesWalk.ReachOf"/>) - kept in the mirror's own place
        /// (<see cref="BorrowedRoot"/>) under a name made of it (<see cref="HeldDirectory.ShortKeyOf"/>), one for every spelling
        /// of it, and synced now as the git directories are: held by handles from the nearest place to it the work cannot
        /// replace (<see cref="GitObjectStore.Anchor"/>), never through a link - one the work put on the way, its own place
        /// among it, met and said, nothing of where it leads taken - each regular file linked by its handle and kept only once told regular - a pipe, a socket or a device left out and
        /// said - each directory stood since the last sync opened and not listed, and its own alternates made by the same
        /// rule (<see cref="MadeAlternates"/>) - the work's to write where it may write the store, else the person's, judged
        /// as a sealed git directory's are. Synced once a sync, however many alternates name it - a chain of them that comes
        /// back to it among them. What a made alternates names in its stead.
        /// </summary>
        /// <exception cref="IOException">The directory could not be held - a link on the way among it - or synced.</exception>
        private string Borrowed(GitObjectStore store)
        {
            var whole = System.IO.Path.TrimEndingDirectorySeparator(store.Objects);

            if (_borrowed.TryGetValue(whole, out var kept))
            {
                return kept;
            }

            // Named by the one rule of a name made of a place: every spelling of the store one mirror where the system takes one
            // letter case for another.
            var at = System.IO.Path.Join(owner._place, BorrowedRoot, HeldDirectory.ShortKeyOf(whole));
            _borrowed[whole] = at;

            using var place = HeldDirectory.Hold(owner._native, owner._place, owner._place, make: false);
            using var borrowed = place.Below(BorrowedRoot, make: true);
            using var mirror = borrowed.Below(System.IO.Path.GetFileName(at), make: true);
            var was = owner._knownBorrowed.GetValueOrDefault(whole);

            // What the syncs knew of it is no more until this one is done: one stopped part way lists every directory again.
            owner._knownBorrowed.Remove(whole);

            var real = Anchored(owner._native, store.Anchor, whole);
            string named;

            try
            {
                named = real.FinalPath();
            }
            catch
            {
                real.Dispose();
                throw;
            }

            owner._knownBorrowed[whole] = Take(real, () => Anchored(owner._native, store.Anchor, whole), mirror, string.Empty, named, was, root: false, inGit: "objects", own: store.Written);

            return at;
        }

        /// <summary>
        /// Puts <paramref name="made"/> in the mirror's directory of <paramref name="level"/> as <paramref name="name"/>, a file
        /// of the tool's own, written where the mirror holds anything but the same bytes the last sync made there - a file a
        /// writer over the mirror rewrote, which the syncs forget, among it - and records it as made: a sync back never
        /// carries it to the tree (<see cref="Known.Made"/>).
        /// </summary>
        private static void Made(Level level, string name, byte[] made)
        {
            var mirror = level.Mirror;
            var same = false;

            if (level.Was?.Made.Contains(name) is true && mirror.StandingOf(name) is { Regular: true } standing && standing.Length == made.Length)
            {
                using var opened = mirror.OpenRead(name);
                var held = new byte[made.Length];
                opened.ReadExactly(held);
                same = held.AsSpan().SequenceEqual(made);
            }

            if (!same)
            {
                Gone(mirror, name);
                mirror.Write(name, stream => stream.Write(made), waits: false);
            }

            level.Now.Made.Add(name);
        }

        /// <summary>
        /// A directory of <paramref name="level"/>'s the walk could not enter or list (<paramref name="step"/>): the mirror holds
        /// none of what it held under the name, and takes what stands there now as what that is; a directory that cannot be
        /// entered is left out, said with the tree's own word of why, and the directory it is in is listed again at the next sync.
        /// </summary>
        private void Fell(Level level, HeldWalkStep step)
        {
            level.Seen.Add(step.Entry.Name);
            level.Unstandable = true;
            Gone(level.Mirror, step.Entry.Name);

            // Nothing is asked of the system through a name that is no UTF-8: said with its bytes, and left.
            if (step.Entry is { Told: false } unnamed)
            {
                level.Now.LeftOut[unnamed.Said] = $"a name that is no UTF-8, as the system gave it: a directory that could not be entered: {step.Why!.Message}";
                level.Now.Untold[unnamed.Said] = unnamed.Bytes!;
                return;
            }

            switch (step.Directory.KindOf(step.Entry.Name))
            {
                case PathKind.File:
                    Filed(level, step.Directory, step.Entry.Name, step.Entry.Name);
                    break;

                case PathKind.Link:
                    HeldAsLink(level, step.Directory, step.Entry);
                    break;

                case PathKind.Directory:
                    level.Now.LeftOut[step.Entry.Name] = $"a directory that could not be entered: {step.Why!.Message}";
                    break;
            }
        }

        /// <summary>
        /// Once a directory's entries are all met: where it was listed, what the mirror holds that the tree no longer does is
        /// removed, an entry the tree spells in another letter case renamed to the tree's spelling, and the directory stood by its
        /// times where nothing at it is listed again at each sync and it changed before <see cref="Settled"/>; where it was not
        /// listed, what the last sync knew of its entries stands.
        /// </summary>
        private void Left(Level level)
        {
            if (!level.Listed)
            {
                foreach (var (name, why) in level.Was!.LeftOut)
                {
                    level.Now.LeftOut[name] = why;
                }

                foreach (var (name, bytes) in level.Was.Untold)
                {
                    level.Now.Untold[name] = bytes;
                }

                foreach (var (name, copy) in level.Was.Copies)
                {
                    level.Now.Copies[name] = copy;
                }

                foreach (var name in level.Was.Made)
                {
                    level.Now.Made.Add(name);
                }

                foreach (var (name, what) in level.Was.Narrowed)
                {
                    level.Now.Narrowed[name] = what;
                }

                // A directory of it that could no longer be entered is listed again at the next sync, which tries it again.
                level.Now.Stood = level.Unstandable ? null : level.Was.Stood;
                return;
            }

            foreach (var entry in level.Mirror.Entries())
            {
                // The mirror's own .git at the tree's root, made by the harness to the mirror of the git directory.
                if (level.InGit is null && level.Relative.Length == 0 && entry.Name == GitFile.Name)
                {
                    continue;
                }

                // An entry under a name that is no UTF-8 - one git made in the mirror, carried to the tree by its bytes: the
                // tree's own under such a name is left out, so the mirror holds nothing there, removed by its bytes, never by
                // what it reads as, which two such names can share.
                if (!entry.Told)
                {
                    if (entry.Kind == PathKind.Directory)
                    {
                        level.Mirror.DeleteDirectory(entry, cancellationToken);
                    }
                    else
                    {
                        level.Mirror.DeleteFile(entry);
                    }

                    continue;
                }

                if (!level.Seen.TryGetValue(entry.Name, out var spelled))
                {
                    Gone(level.Mirror, entry.Name);
                }
                else if (!string.Equals(spelled, entry.Name, StringComparison.Ordinal))
                {
                    // The same entry, as a system that takes one letter case for another says: renamed to the tree's spelling.
                    level.Mirror.Move(entry.Name, level.Mirror, spelled, replace: true);
                }
            }

            level.Now.Stood = !level.Unstandable && level.Standing is { } standing && standing.Written < now - Settled && standing.Changed < now - Settled
                ? (standing.Written, standing.Changed)
                : null;
        }

        /// <summary>
        /// Links the regular file <paramref name="name"/> of the tree's directory <paramref name="real"/> into the mirror's directory
        /// of <paramref name="level"/> as <paramref name="newName"/>, so the mirror holds the very inode; where the system refuses the link, copies it by its bytes
        /// and says so (<see cref="Copies"/>), and copies it again only where it changed; and keeps it only where it is a regular
        /// file, judged where it is first linked, in the place's staging directory (<see cref="StagingRoot"/>), before it is
        /// renamed into the mirror: a pipe, a socket or a device is removed there and said, never in the mirror's work tree. A
        /// <c>.git</c> file is judged as git reads it
        /// (<see cref="GitFiled"/>). What the mirror held under the name that is not this very file is removed first.
        /// </summary>
        private void Filed(Level level, HeldDirectory real, string name, string newName)
        {
            if (Names.Equals(newName, GitFile.Name))
            {
                GitFiled(level, real, name, newName);
                return;
            }

            var mirror = level.Mirror;
            byte[]? identity;
            HeldStanding? standing;

            try
            {
                identity = real.IdentityOf(name);
                standing = real.StandingOf(name);
            }
            catch (FileNotFoundException)
            {
                // Gone since it was listed: nothing to take this time.
                return;
            }

            if (standing is null)
            {
                return;
            }

            // A file whose identity the system cannot tell - a volume that gives none, as some network shares on Windows - is
            // taken nothing of, and said: neither a link nor a copy could be known again at the next sync, or at the way back.
            if (identity is null)
            {
                Gone(mirror, newName);
                level.Now.Copies.Remove(newName);
                level.Now.LeftOut[newName] = Untold;
                return;
            }

            // A file of a git directory that git writes in place - a reflog it appends to, FETCH_HEAD, a message it rewrites - is
            // never the very inode in the mirror, where git over it would write the git directory's own file past the way back's
            // weighing: held as a copy, and what git writes in it carried back by the same protocol as every other write.
            var inPlace = level.InGit is { } inGit && WrittenInPlace(inGit.Length == 0 ? newName : $"{inGit}/{newName}");

            if (!inPlace && mirror.IdentityOf(newName) is { } kept && kept.AsSpan().SequenceEqual(identity))
            {
                // The very file is in the mirror already; its changes are the mirror's by its inode.
                return;
            }

            // Held as a copy, the tree's file stands as it stood when it was copied, and the copy as it stood once made - what a
            // git over the mirror wrote in it is carried and then copied anew: the copy stands, whatever a sync back did elsewhere.
            if (level.Was is { } was && was.Copies.TryGetValue(newName, out var copied) && copied.Identity.AsSpan().SequenceEqual(identity)
                && copied.Length == standing.Length && copied.Written == standing.Written && copied.Changed == standing.Changed
                && mirror.StandingOf(newName) is { Regular: true } held && copied.Held.Stands(mirror.IdentityOf(newName), held))
            {
                level.Now.Copies[newName] = copied;
                level.Unstandable = true;
                return;
            }

            Gone(mirror, newName);

            if (inPlace)
            {
                // Only a regular file is copied, opened as itself: a pipe, a socket or a device - or one put there since it
                // was looked at - is left out, never waited on.
                if (!standing.Regular)
                {
                    level.Now.Copies.Remove(newName);
                    level.Now.LeftOut[newName] = NotRegular;
                    return;
                }

                Copied(level, real, name, newName, identity, standing, refused: null);
                return;
            }

            // Linked first in the place's staging directory, beside the mirror's work tree, and judged there by the inode linked,
            // whose kind cannot change: only a regular file is renamed into the mirror, so no git over it, whenever it runs -
            // while another sync of the mirror goes on among them - ever meets a pipe, a socket or a device there.
            var staging = Staging;
            var staged = Guid.NewGuid().ToString("N");

            try
            {
                real.Link(name, staging, staged);
            }
            catch (IOException) when (real.StandingOf(name) is not { Regular: true })
            {
                // No regular file any more - a directory or a link put in its place since it was listed: taken as that the next time.
                return;
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                // The system refuses a hard link of this file: under protected_hardlinks, for a file of another user's; on a file
                // system that keeps none. A refusal is never an exception past the sync: the mirror holds a copy of its bytes,
                // read from a file opened as itself, regular alone.
                Copied(level, real, name, newName, identity, standing, ex);
                return;
            }

            if (staging.StandingOf(staged) is not { Regular: true })
            {
                staging.DeleteFile(staged);
                level.Now.Copies.Remove(newName);
                level.Now.LeftOut[newName] = NotRegular;
                return;
            }

            staging.Move(staged, mirror, newName, replace: true);
        }

        /// <summary>
        /// Copies the regular file <paramref name="name"/> of the tree's directory into the mirror's directory of
        /// <paramref name="level"/> as <paramref name="newName"/> - the system having refused a hard link of it
        /// (<paramref name="refused"/>), or a file of a git directory git writes in place, where that is null
        /// (<see cref="WrittenInPlace"/>): its bytes, read once, its mode kept and its time of last write the file's, what the
        /// copy holds (<see cref="Copy.Digest"/>), the record of how the file stood (<paramref name="identity"/>,
        /// <paramref name="standing"/>) and of how the copy stands once made (<see cref="HeldCopy"/>), so it is copied again
        /// only once either changed; the reason first given is kept (<see cref="Copies"/>). The directory is listed again at
        /// each sync, as the file can change with nothing of the directory's times. Where the copy fails, the entry is left out
        /// and said with every reason; false then.
        /// </summary>
        private bool Copied(Level level, HeldDirectory real, string name, string newName, byte[] identity, HeldStanding standing, Exception? refused)
        {
            byte[] digest;
            HeldCopy held;

            try
            {
                digest = real.CopyInto(name, level.Mirror, newName, written: standing.Written);
                var made = level.Mirror.StandingOf(newName) ?? throw new IOException($"the copy of '{name}' is gone as it was made");
                held = new HeldCopy(level.Mirror.IdentityOf(newName), made.Length, made.Written, made.Changed, made.Written < now - Settled);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                Gone(level.Mirror, newName);
                level.Now.Copies.Remove(newName);
                level.Now.LeftOut[newName] = refused is null
                    ? $"a file git writes in place, which the mirror holds as a copy, that could not be copied ({Why(ex)})"
                    : $"a regular file the system would let be neither linked ({Why(refused)}) nor copied ({Why(ex)})";
                return false;
            }

            var why = refused is null
                ? null
                : level.Was is { } was && was.Copies.TryGetValue(newName, out var before) && before.Why is { } first
                    ? first
                    : $"copied by its bytes, and again whenever it changes, for the system refused a hard link of it: {Why(refused)}";

            level.Now.Copies[newName] = new Copy(identity, standing.Length, standing.Written, standing.Changed, why, digest, held);
            level.Unstandable = true;
            return true;
        }

        /// <summary>
        /// Takes the <c>.git</c> file <paramref name="name"/> of the tree's directory into the mirror's directory of
        /// <paramref name="level"/> as <paramref name="newName"/>: as a copy of its bytes, never the work's own inode, which the work
        /// could rewrite once it was judged; the copy read whole, as git reads a <c>.git</c> file (<see cref="GitFile.Followed"/>),
        /// and kept where what git follows of it leads git into the mirror's work tree alone (<see cref="StaysInTheMirror"/>,
        /// weighed again at the sync's end, <see cref="Weighed"/>) - else left out and said. Copied and judged again at each sync, its directory listed at each, as the work can rewrite
        /// the tree's file with nothing of the directory's times. One that is no regular file, or larger than git reads, is left
        /// out: git refuses to read either. In the work tree of a repository whose git directory the mirror holds, every one is
        /// left out and said (<see cref="OthersOut"/>); what stands in for a linked worktree's is made once the index was asked (<see cref="TreeMirror.StandIn"/>).
        /// </summary>
        private void GitFiled(Level level, HeldDirectory real, string name, string newName)
        {
            var mirror = level.Mirror;
            var full = System.IO.Path.Join(level.Relative, newName);
            HeldStanding? standing;

            // Judged at each sync, as below: the work can rewrite it with nothing of its directory's times.
            level.Unstandable = true;

            if (level.InGit is null && NamesAnotherTree(level, real, name))
            {
                // What stands in for it is the tool's to make or take away once git said what the index holds below it.
                if (mirror.KindOf(newName) != PathKind.Directory)
                {
                    Gone(mirror, newName);
                }

                Inside.Add(PathContainment.Forward(level.Relative));
                level.Now.LeftOut[newName] = owner._gitMirrored ? OthersOut : GitFileOut;
                return;
            }

            if (owner._gitMirrored)
            {
                LeaveOut(level, newName, OthersOut);
                return;
            }

            Gone(mirror, newName);

            try
            {
                standing = real.StandingOf(name);
            }
            catch (FileNotFoundException)
            {
                return;
            }

            if (standing is null)
            {
                return;
            }

            if (!standing.Regular)
            {
                level.Now.LeftOut[newName] = NotRegular;
                return;
            }

            try
            {
                if (standing.Length > GitFile.Largest)
                {
                    throw new IOException($"it holds {standing.Length} bytes, and git reads no .git file of more than {GitFile.Largest}");
                }

                real.CopyInto(name, mirror, newName);

                byte[] content;

                using (var opened = mirror.OpenRead(newName))
                {
                    if (opened.Length > GitFile.Largest)
                    {
                        throw new IOException($"it holds {opened.Length} bytes, and git reads no .git file of more than {GitFile.Largest}");
                    }

                    content = new byte[opened.Length];
                    opened.ReadExactly(content);
                }

                // One that names no path git follows is kept: git takes it for no repository, over the mirror as over the tree.
                // One that names a path that is no UTF-8 is left out by the catch below: no name the tool judges says it.
                if (GitFile.Followed(content) is { } spelled)
                {
                    if (!StaysInTheMirror(spelled, full))
                    {
                        Gone(mirror, newName);
                        level.Now.LeftOut[newName] = GitFileOut;
                    }
                    else if (!Names.Equals(spelled.TrimEnd('/').Split('/')[^1], GitFile.Name))
                    {
                        // Kept only where it names a .git directory, which the mirror holds by a git directory's rules.
                        Gone(mirror, newName);
                        level.Now.LeftOut[newName] = GitFileElsewhere;
                    }
                    else
                    {
                        _says.Add(new Saying(level.Now, newName, full, spelled, GitFileOut));
                    }
                }
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                Gone(mirror, newName);
                level.Now.LeftOut[newName] = $"a .git file that could not be taken to be judged: {Why(ex)}";
            }
        }

        /// <summary>Each directory that is a linked worktree of the tree's own repository or the checkout of another, by its path from the tree, its names parted by <c>/</c>.</summary>
        public List<string> Inside { get; } = [];

        /// <summary>
        /// Whether the <c>.git</c> file <paramref name="name"/> of the tree's directory <paramref name="real"/> is that of a linked
        /// worktree of the very repository the mirror holds - it names a record in the common directory's <c>worktrees/</c>, which
        /// stands there and names this file back - or of the checkout of another one, as the mirror is told (<see cref="OtherCheckouts"/>).
        /// What cannot be read is neither.
        /// </summary>
        private bool NamesAnotherTree(Level level, HeldDirectory real, string name)
        {
            try
            {
                if (Small(real, name) is not { } content || GitFile.Named(content, level.Named) is not { } named)
                {
                    return false;
                }

                if (owner._others(level.Named, named))
                {
                    return true;
                }

                if (!PathContainment.AreSame(System.IO.Path.GetDirectoryName(named) ?? named, System.IO.Path.Join(owner._commonDirectory, Worktrees), PathCase.Compared)
                    || System.IO.Path.GetFileName(named) is not { Length: > 0 } record)
                {
                    return false;
                }

                using var common = Anchored(owner._native, owner._anchor, owner._commonDirectory);

                if (common.KindOf(Worktrees) != PathKind.Directory)
                {
                    return false;
                }

                using var records = common.Below(Worktrees, make: false);

                if (records.KindOf(record) != PathKind.Directory)
                {
                    return false;
                }

                using var own = records.Below(record, make: false);

                // git may keep it relative to the record (worktree.useRelativePaths).
                return own.KindOf("HEAD") == PathKind.File
                    && Small(own, "gitdir") is { } back
                    && PlatformPaths.TryMadeWhole(System.IO.Path.Combine(named, Encoding.UTF8.GetString(back).TrimEnd('\r', '\n')), OperatingSystem.IsWindows(), directory: false, out var whole, out _)
                    && PathContainment.AreSame(whole, System.IO.Path.Join(level.Named, GitFile.Name), PathCase.Compared);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return false;
            }

            // The regular file whole, where git would read one so long as a .git file.
            static byte[]? Small(HeldDirectory directory, string file)
            {
                if (directory.StandingOf(file) is not { Regular: true, Length: <= GitFile.Largest })
                {
                    return null;
                }

                using var opened = directory.OpenRead(file);

                if (opened.Length > GitFile.Largest)
                {
                    return null;
                }

                var content = new byte[opened.Length];
                opened.ReadExactly(content);
                return content;
            }
        }

        /// <summary>What the <c>HEAD</c> of a stand-in says: a branch never born, so it has no commit.</summary>
        private static ReadOnlySpan<byte> NoCommit => "ref: refs/heads/dssharness-none\n"u8;

        /// <summary>
        /// Holds as <paramref name="name"/> in <paramref name="mirror"/>, for the <c>.git</c> file of a linked worktree of the tree's
        /// own repository, an empty git directory the tool makes: it names no place and holds nothing of the work's, and by it git
        /// tells that another tree stands there and names it as one entry, as it does over the tree itself - without it, each of
        /// that worktree's files is an untracked one of this tree. One that stands so already is kept, and what is there else is
        /// removed first.
        /// </summary>
        public static void StandIn(HeldDirectory mirror, string name)
        {
            if (mirror.KindOf(name) == PathKind.Directory)
            {
                using var standing = mirror.Below(name, make: false);

                if (standing.Entries().Select(entry => entry.Name).Order(StringComparer.Ordinal).SequenceEqual(["HEAD", "objects", "refs"])
                    && standing.StandingOf("HEAD") is { Regular: true } head && head.Length == NoCommit.Length)
                {
                    using var opened = standing.OpenRead("HEAD");
                    var content = new byte[NoCommit.Length];

                    if (opened.ReadAtLeast(content, content.Length, throwOnEndOfStream: false) == content.Length && NoCommit.SequenceEqual(content))
                    {
                        return;
                    }
                }
            }

            Gone(mirror, name);

            using var made = mirror.Below(name, make: true);
            made.Below("objects", make: true).Dispose();
            made.Below("refs", make: true).Dispose();
            made.Write("HEAD", stream => stream.Write(NoCommit), waits: false);
        }

        /// <summary>
        /// Holds the link <paramref name="entry"/> of the tree's directory <paramref name="real"/> in the mirror's directory of
        /// <paramref name="level"/> as itself: a link saying the same, copied by what it says
        /// (<see cref="HeldDirectory.CopyLink(string, HeldDirectory, string)"/>), where what it says, followed from where it
        /// stands, leads no further than the mirror's work tree - a path from its directory, never above the tree's root and never
        /// into the tree's own <c>.git</c> (<see cref="StaysInTheMirror"/>), and through no other link (<see cref="Weighed"/>):
        /// so a link the tree tracks is what the index holds, never a change of its kind, and one unchanged never a conflict.
        /// What it leads to is the mirror's own - a hard link of a regular file, a directory of the mirror, another link held so,
        /// or nothing, as the mirror holds no pipe, socket, device or hidden place - so git, which follows one only to hash a
        /// link it is named or to read a <c>.gitattributes</c> through a link to its directory, meets nothing that waits. One by a whole path, one that climbs out of the tree or
        /// into its <c>.git</c>, one that says no path, and one that cannot be read or copied is left out and said
        /// (<see cref="LeftOut"/>). The same link held already stands. The directory it is in is listed again at each sync, so
        /// every link is weighed at each.
        /// </summary>
        private void HeldAsLink(Level level, HeldDirectory real, HeldName entry)
        {
            var mirror = level.Mirror;
            var full = System.IO.Path.Join(level.Relative, entry.Name);
            LinkTarget? target;

            level.Unstandable = true;

            // A .git of the work tree that is a link is never held as one: git would follow it to what it leads to - a file the
            // work rewrites, a directory - whose files the mirror holds by no git directory's rules.
            if (level.InGit is null && Names.Equals(entry.Name, GitFile.Name))
            {
                LeaveOut(level, entry.Name, GitLinkOut);
                return;
            }

            try
            {
                target = real.LinkOf(entry.Name);
            }
            catch (UnauthorizedAccessException)
            {
                LeaveOut(level, entry.Name, "a link this process may not read");
                return;
            }
            catch (IOException ex)
            {
                LeaveOut(level, entry.Name, $"a link that could not be read: {Why(ex)}");
                return;
            }

            if (target is null)
            {
                // No link there any more, since it was listed: taken as what there is the next time.
                Gone(mirror, entry.Name);
                return;
            }

            var why = target.Kind == LinkTargetKind.Whole ? LinkWhole
                : target.Kind != LinkTargetKind.Relative ? "a link that says what is no path that can be followed"
                : !StaysInTheMirror(target.Path, full) ? LinkOut
                : null;

            if (why is not null)
            {
                LeaveOut(level, entry.Name, why);
                return;
            }

            if (mirror.KindOf(entry.Name) != PathKind.Link || !Equals(mirror.LinkOf(entry.Name), target))
            {
                Gone(mirror, entry.Name);

                try
                {
                    real.CopyLink(entry.Name, mirror, entry.Name);
                }
                catch (Exception ex) when (KnownCauses.FileFailure(ex))
                {
                    LeaveOut(level, entry.Name, $"a link that could not be copied: {Why(ex)}");
                    return;
                }
            }

            // The mirror's link is a copy, another inode: what tells the tree's own from every other kept beside it, for a sync
            // back to weigh the tree's link by before it replaces or removes it.
            if (real.IdentityOf(entry.Name) is { } identity)
            {
                level.Now.Links[entry.Name] = identity;
            }

            _says.Add(new Saying(level.Now, entry.Name, full, target.Path, LinkThrough));
        }

        /// <summary>
        /// Weighs each link and <c>.git</c> file the mirror holds this sync against the whole mirror as the walk left it, which
        /// nothing but the tool writes (<paramref name="root"/>, its work tree's root): what each says, followed from its
        /// directory, meets no link before its last name - each name on the way a directory of the mirror, or nothing, where
        /// the path ends - so every <c>..</c> goes where the letters say, and what <see cref="StaysInTheMirror"/> judged by them
        /// holds; one that meets a link on the way would lead git wherever that link leads from, out of the mirror among it,
        /// and is removed, left out and said, as is one that cannot be weighed. Linear in the names the links and files say.
        /// </summary>
        /// <param name="root">The mirror's work tree's root, held: its caller's.</param>
        /// <exception cref="IOException">The directory one is in could not be held.</exception>
        public void Weighed(HeldDirectory root)
        {
            foreach (var saying in _says)
            {
                // The directories from the root down to the one it is in, each held, the root its caller's.
                var way = new List<HeldDirectory> { root };

                try
                {
                    foreach (var part in (System.IO.Path.GetDirectoryName(saying.Full) ?? string.Empty).Split('/', StringSplitOptions.RemoveEmptyEntries))
                    {
                        way.Add(way[^1].Below(part, make: false));
                    }

                    var home = way[^1];

                    try
                    {
                        if (ThroughALink(way, saying.Says))
                        {
                            Gone(home, saying.Name);
                            saying.Known.LeftOut[saying.Name] = saying.Why;
                        }
                    }
                    catch (Exception ex) when (KnownCauses.FileFailure(ex))
                    {
                        Gone(home, saying.Name);
                        saying.Known.LeftOut[saying.Name] = $"{saying.Why}: it could not be weighed: {Why(ex)}";
                    }
                }
                finally
                {
                    foreach (var held in way.Skip(1))
                    {
                        held.Dispose();
                    }
                }
            }
        }

        /// <summary>
        /// Whether <paramref name="says"/>, followed from the last of the mirror's directories <paramref name="way"/> - each held,
        /// from the root down to it - meets a link before its last name: each <c>..</c> back to the directory above, never above
        /// the root (<see cref="StaysInTheMirror"/> judged that), each other name entered where it is a directory, and the path
        /// ended where it is nothing or a file. Each directory entered is added to <paramref name="way"/>, for the caller to let
        /// go, and stays there when a <c>..</c> leaves it.
        /// </summary>
        internal static bool ThroughALink(List<HeldDirectory> way, string says)
        {
            var parts = says.Split('/').Where(part => part.Length > 0 && part != ".").ToList();
            var at = new Stack<HeldDirectory>(way);

            for (var name = 0; name < parts.Count - 1; name++)
            {
                if (parts[name] == "..")
                {
                    _ = at.Pop();
                    continue;
                }

                switch (at.Peek().KindOf(parts[name]))
                {
                    case PathKind.Link:
                        return true;

                    case PathKind.Directory:
                        var below = at.Peek().Below(parts[name], make: false);
                        way.Add(below);
                        at.Push(below);
                        break;

                    default:
                        return false;
                }
            }

            return false;
        }

        /// <summary>Removes from the mirror's directory of <paramref name="level"/> whatever is held under <paramref name="name"/>, and says the entry left out for <paramref name="why"/>.</summary>
        private static void LeaveOut(Level level, string name, string why)
        {
            Gone(level.Mirror, name);
            level.Now.LeftOut[name] = why;
        }
    }

    /// <summary>
    /// What the syncs know of one directory of the mirror, the last sync's: the tree's times it was stood by, the directories
    /// known below it, what is left out of it and what is held in it as a copy - each by its name, the system's way of telling
    /// names apart. A directory the mirror no longer holds is forgotten with all below it, as its record goes with it.
    /// </summary>
    private sealed class Known
    {
        /// <summary>The tree's times of the directory when a sync last listed it, where it may be stood by them; null where it is listed at the next sync.</summary>
        public (DateTime Written, DateTime Changed)? Stood { get; set; }

        /// <summary>The directories below it the last sync walked, by name.</summary>
        public Dictionary<string, Known> Below { get; } = new(Names);

        /// <summary>Each entry of it the mirror leaves out, by name, and why.</summary>
        public Dictionary<string, string> LeftOut { get; } = new(Names);

        /// <summary>Each entry of it the mirror holds as a copy for a refused hard link, by name (<see cref="Copy"/>).</summary>
        public Dictionary<string, Copy> Copies { get; } = new(Names);

        /// <summary>Each link of it the mirror holds - a copy, another inode - by name, with what told the tree's link from every other as the sync held it.</summary>
        public Dictionary<string, byte[]> Links { get; } = new(Names);

        /// <summary>What told the tree's directory from every other as the sync held it; null for the root, or where the system cannot say.</summary>
        public byte[]? Identity { get; set; }

        /// <summary>
        /// The bytes each entry left out for a name that is no UTF-8 is named by, by the name it is said by
        /// (<see cref="HeldName.Said"/>): what names it to git where it is to be left out of a command (<see cref="LeftOutPaths"/>).
        /// </summary>
        public Dictionary<string, byte[]> Untold { get; } = new(Names);

        /// <summary>Each entry of it the tool made itself - a git directory's configuration, its alternates - by name: never carried to the tree.</summary>
        public HashSet<string> Made { get; } = new(Names);

        /// <summary>Each file of it the tool made that does not carry what the work's says, by name, and what it does not carry (<see cref="TreeMirror.Narrowed"/>).</summary>
        public Dictionary<string, string> Narrowed { get; } = new(Names);
    }

    /// <summary>
    /// A file the mirror holds as a copy: how the tree's file stood when it was copied, why it was, what the copy held, and
    /// how the copy stood once made - so it stands at a sync only where both sides stand (<see cref="Walking.Filed"/>), and
    /// its bytes are read again at a sync back only where the copy's own standing moved (<see cref="TreeMirror.Rewritten"/>).
    /// </summary>
    /// <param name="Identity">What told the tree's file from every other.</param>
    /// <param name="Length">How many bytes it held.</param>
    /// <param name="Written">When it was last written.</param>
    /// <param name="Changed">When its inode last changed.</param>
    /// <param name="Why">Why it is a copy, as the system first refused the link; null for a file of a git directory git writes in place (<see cref="WrittenInPlace"/>).</param>
    /// <param name="Digest">
    /// What the copy held as made (<see cref="TreeMirror.Digest"/>), the real file's bytes then: a copy git wrote in place
    /// since, the very inode, is told by it where its standing cannot tell, and made a file of its own before the way back
    /// weighs the mirror (<see cref="TreeMirror.Rewritten"/>); and the real file is weighed by it at the way back
    /// (<see cref="TreeMirror.CopiedFrom"/>), so one rewritten to the same length within one tick of its clock is told.
    /// </param>
    /// <param name="Held">How the copy itself stood in the mirror once made.</param>
    private readonly record struct Copy(byte[] Identity, long Length, DateTime Written, DateTime Changed, string? Why, byte[] Digest, HeldCopy Held);

    /// <summary>
    /// How the mirror's copy of a file stood once made, or once last found to hold what it was made with: given the time the
    /// file it copies was last written (<see cref="HeldDirectory.Write"/>'s <c>written</c>), so a write in place since -
    /// which the system gives the time it is made at - moves it.
    /// </summary>
    /// <param name="Identity">What told the copy from every other file.</param>
    /// <param name="Length">How many bytes it held.</param>
    /// <param name="Written">When it was last written, as the system says.</param>
    /// <param name="Changed">When its inode last changed.</param>
    /// <param name="Settled">
    /// Whether <paramref name="Written"/> was older than <see cref="TreeMirror.Settled"/> when it was found, so a write since cannot
    /// have been given it again: else the copy's bytes are read at each sync back until one, that long after, finds them as
    /// they were made.
    /// </param>
    private readonly record struct HeldCopy(byte[]? Identity, long Length, DateTime Written, DateTime Changed, bool Settled)
    {
        /// <summary>Whether the copy stands as <paramref name="standing"/> and <paramref name="identity"/> say it stands now: the very file, at the same length and times.</summary>
        public bool Stands(byte[]? identity, HeldStanding standing)
            => identity is not null && Identity is not null && identity.AsSpan().SequenceEqual(Identity)
                && standing.Length == Length && standing.Written == Written && standing.Changed == Changed;
    }

    /// <summary>A link or a <c>.git</c> file the mirror holds, with what it says, weighed at the sync's end (<see cref="Walking.Weighed"/>).</summary>
    /// <param name="Known">The record of the directory it is in.</param>
    /// <param name="Name">Its name there.</param>
    /// <param name="Full">Its path from the tree.</param>
    /// <param name="Says">What it says git follows: the link's path, or the <c>.git</c> file's.</param>
    /// <param name="Why">Why it is left out where it meets a link on the way.</param>
    private sealed record Saying(Known Known, string Name, string Full, string Says, string Why);

    /// <summary>
    /// One directory a sync is in: the mirror's, held; its path from the tree as the mirror holds it, and the tree's as the
    /// system names it; how the tree's directory stood and what tells it from every other; what the last sync knew of it and
    /// what this one knows; and what the walk met in it.
    /// </summary>
    /// <param name="mirror">The mirror's directory, held until the walk leaves it.</param>
    /// <param name="relative">Its path from the tree as the mirror holds it; empty for the root.</param>
    /// <param name="named">The tree's directory as the system names it.</param>
    /// <param name="standing">How the tree's directory stands, as found on entering it; null for the top of a walk.</param>
    /// <param name="was">What the last sync knew of it; null where it knew nothing.</param>
    /// <param name="listed">Whether it is listed: else the last sync's knowledge of its entries stands, and only its known directories are looked at.</param>
    /// <param name="hidden">Whether a hidden place is below it, so each of its entries is asked whether it is one.</param>
    private sealed class Level(HeldDirectory mirror, string relative, string named, HeldStanding? standing, Known? was, bool listed, bool hidden)
    {
        public HeldDirectory Mirror { get; } = mirror;

        public string Relative { get; } = relative;

        public string Named { get; } = named;

        public HeldStanding? Standing { get; } = standing;

        public Known? Was { get; } = was;

        /// <summary>Whether it is listed this sync.</summary>
        public bool Listed { get; } = listed;

        public bool Hidden { get; } = hidden;

        /// <summary>What this sync knows of it.</summary>
        public Known Now { get; } = new();

        /// <summary>Each name the tree has in it, this sync, as the tree's listing spells it.</summary>
        public HashSet<string> Seen { get; } = new(Names);

        /// <summary>Each directory of it the walk does not enter, by name, and why.</summary>
        public Dictionary<string, string> Refused { get; } = new(Names);

        /// <summary>Whether it holds what can change with nothing of its times - a link, a copy, a directory that could not be entered - so it is listed at the next sync.</summary>
        public bool Unstandable { get; set; }

        /// <summary>Its path from the git directory it is in, which the mirror holds: empty for that <c>.git</c> itself; null where it is in none.</summary>
        public string? InGit { get; init; }

        /// <summary>
        /// Whether the git directory it is in is the work's to write - a repository of its own's, or the tree's own where the
        /// work writes it: its configuration made by the tool, never the person's kept whole. False where it is in none.
        /// </summary>
        public bool Own { get; init; }
    }
}

/// <summary>What a sync left out of a mirror (<see cref="TreeMirror.LeftOut"/>).</summary>
/// <param name="Path">Its path from the tree.</param>
/// <param name="Why">Why it is left out, as a refusal says it.</param>
internal readonly record struct LeftOutOf(string Path, string Why);

/// <summary>The mirror's copy of the tree's index, as <see cref="TreeMirror.TakeIndex"/> leaves it.</summary>
/// <param name="Path">Where the copy is, in the mirror's own place.</param>
/// <param name="Fresh">Whether it was made now, its entries still holding how each file stood before the link moved its change time: for the owner to refresh once, in place.</param>
internal readonly record struct IndexCopy(string Path, bool Fresh);
