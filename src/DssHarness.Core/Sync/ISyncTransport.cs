using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Sync;

/// <summary>
/// Reaching the tree a sync writes into, wherever it is.
/// </summary>
/// <remarks>
/// One interface for this machine, a WSL distribution and an ssh host, so a sync to a host and a
/// sync to a directory here run the same code and cannot drift apart. Every path a caller passes is
/// relative to the tree root and spelled with forward separators; the transport joins it to whatever
/// the far side calls that root.
/// <para>
/// Whoever makes one disposes it: every request to a host goes over one connection, a login and a start of the host's
/// DssHarness for all of them, which ends as the transport is disposed. One that opened nothing has nothing to end.
/// </para>
/// </remarks>
public interface ISyncTransport : IAsyncDisposable
{
    /// <inheritdoc/>
    ValueTask IAsyncDisposable.DisposeAsync() => ValueTask.CompletedTask;

    /// <summary>The host this transport reaches, as reports name it.</summary>
    HostId Host { get; }

    /// <summary>
    /// The most bytes of one file a request to the copy carries, either way: a file larger crosses a piece at a time, each
    /// a request of its own (<see cref="ReadFileAsync"/>, <see cref="WritePieceAsync"/>), and a file crossing is never held
    /// in memory past one piece, however large it is. Never below one. The paths of the files one request asks deleted fill no
    /// more (<see cref="SyncServe.DeletedTogether"/>).
    /// </summary>
    int PieceBytes { get; }

    /// <summary>Whether the copy's root directory exists.</summary>
    /// <param name="root">The copy's root, as the far side spells it.</param>
    /// <param name="cancellationToken">Stops the check.</param>
    /// <exception cref="Results.HarnessException">
    /// It could not be looked at - below a directory the user there may not enter, say - a file failure the harness met
    /// (<see cref="HarnessExit.FileFailed"/>), never answered as one that is not there.
    /// </exception>
    Task<bool> RootExistsAsync(string root, CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates the copy's root and every missing parent, and records that the harness made it; on a copy
    /// already there, marks it again, keeping how it came to be.
    /// </summary>
    /// <param name="root">The copy's root.</param>
    /// <param name="mark">
    /// What to record about how this copy came to be. A takeover is marked before it starts and
    /// again when it finishes, because the two are indistinguishable afterwards and one of them
    /// deleted files that were already there. A sync is marked unfinished before its first write or
    /// deletion and complete once the copy is verified, because a copy part written is no tree a run
    /// began with.
    /// </param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <exception cref="Results.HarnessException">
    /// The path exists and is not a directory, or its marker could not be read; or it could not be created, or its marker
    /// could not be written, the refusal of a copy that could not be written (<see cref="SyncRefusals.Unwritten"/>).
    /// Never a silent fallback to somewhere else: a sync that writes to a directory
    /// nobody named is worse than one that refuses, because the leg's verdict then describes a tree
    /// the reader cannot find.
    /// </exception>
    Task CreateRootAsync(string root, CopyMark mark = CopyMark.Complete, CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks the copy finished - a sync of it verified, or a takeover of it done - holding <paramref name="reading"/>,
    /// keeping how it came to be: what a leg that later finds it reads to know whose tree it holds.
    /// </summary>
    /// <param name="root">The copy's root.</param>
    /// <param name="reading">The reading the copy was made from, and the run that read it.</param>
    /// <param name="from">
    /// The tree the copy was made from, as the machine that synced it spells it, and that machine: recorded beside the
    /// reading, so a listing of the host's copies tells which tree a copy is of where no record of that machine's names it,
    /// and a sync from another tree is refused it (<see cref="SyncInspectAnswer.From"/>); none where the build asking sends
    /// none, as one from before the tree was carried does, and the marker then names none.
    /// </param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <exception cref="Results.HarnessException">As <see cref="CreateRootAsync"/>.</exception>
    /// <remarks>
    /// One mark with the reading, rather than a mark and then the reading: between two, a copy marked finished would
    /// name the reading before this one.
    /// </remarks>
    Task MarkFinishedAsync(string root, CopyReading reading, CopiedFrom? from, CancellationToken cancellationToken = default);

    /// <summary>
    /// What the harness has recorded about this copy. A directory it did not make is never taken
    /// over on its own, because sync deletes whatever the source does not have and a checkout
    /// somebody made by hand holds work nobody told the harness about.
    /// </summary>
    /// <param name="root">The copy's root.</param>
    /// <param name="cancellationToken">Stops the check.</param>
    Task<CopyMark> ReadMarkAsync(string root, CancellationToken cancellationToken = default);

    /// <summary>
    /// Whether the copy's root is there and what the harness has recorded about it, in one answer.
    /// </summary>
    /// <param name="root">The copy's root.</param>
    /// <param name="wanted">
    /// The commit the tree synced is at and how much behind it the copy is asked to hold, where the answer is to say
    /// what of it the copy's repository holds; <see langword="null"/> to ask only where that repository's HEAD stands.
    /// </param>
    /// <param name="cancellationToken">Stops the question.</param>
    /// <remarks>
    /// Asked as one question rather than as <see cref="RootExistsAsync"/> and then
    /// <see cref="ReadMarkAsync"/>. Over ssh those are two round trips for something the far side
    /// answers in one, and between them the directory can change — so the mark that decides whether
    /// a sync may delete could describe a directory other than the one found. What the copy's repository holds rides
    /// on it for the same reason, and for one more: a sync decides by the answer before it writes anything.
    /// </remarks>
    Task<SyncInspectAnswer> InspectAsync(string root, GitHistoryWanted? wanted = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Makes the copy a git repository, because the DssHarness on that host finds everything through
    /// git. Does nothing when it already is the top of one of its own; a copy inside another
    /// repository's work tree is given one of its own.
    /// </summary>
    /// <param name="root">The copy's root.</param>
    /// <param name="objectFormat">
    /// How a repository made here names its objects - as the tree's own does, so it can hold that tree's commits - or
    /// <see langword="null"/> to leave that to git.
    /// </param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <exception cref="HarnessException">
    /// git could not make it one: what kept it is what stands in the copy's way, git's words kept whole, and the copy is refused
    /// (<see cref="SyncRefusals.Unmade"/>, <see cref="HarnessExit.Refused"/>) - no command the copy was for failed.
    /// </exception>
    Task InitialiseRepositoryAsync(string root, string? objectFormat = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends the copy a piece of a pack of git objects it lacks, which it keeps aside until
    /// <see cref="TakeHistoryAsync"/> takes the pack whole.
    /// </summary>
    /// <param name="root">The copy's root.</param>
    /// <param name="pack">The name git gave the pack.</param>
    /// <param name="offset">How many bytes of the pack came before this piece; a piece at the start begins the pack again.</param>
    /// <param name="piece">The bytes: at most <see cref="SyncServe.LargestBatch"/> of them, the budget a batch of files is held to.</param>
    /// <param name="cancellationToken">Stops the write.</param>
    /// <exception cref="HarnessException">
    /// It does not follow what was kept before it; what an earlier pack left could not be cleared
    /// (<see cref="SyncRefusals.Unremoved"/>); or it could not be kept (<see cref="SyncRefusals.Unwritten"/>).
    /// </exception>
    Task SendHistoryAsync(string root, string pack, long offset, byte[] piece, CancellationToken cancellationToken = default);

    /// <summary>
    /// Makes the copy's HEAD name the commit <paramref name="taken"/> asks for, once it holds all that commit names:
    /// takes the pack sent, where one was, and moves HEAD itself, detached - never the branch it was on - where it names
    /// another commit. No branch, tag or commit of the copy's repository is changed, and no file of the copy.
    /// </summary>
    /// <param name="root">The copy's root.</param>
    /// <param name="taken">The commit, how much behind it, and the pack sent for it.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>Where the copy's HEAD was before, and whether it was moved.</returns>
    Task<GitHeadMoved> TakeHistoryAsync(string root, GitHistoryTaken taken, CancellationToken cancellationToken = default);

    /// <summary>
    /// Makes the copy's git index hold exactly <paramref name="paths"/>: the files the sync placed there, so
    /// that what the harness there reads as "the files git tracks" is what the copy was given.
    /// </summary>
    /// <param name="root">The copy's root.</param>
    /// <param name="paths">Every file the copy holds from the sync, relative to its root, with forward separators.</param>
    /// <param name="executable">
    /// Those of them that can be run, as the tree holds them: recorded so where the copy's file system keeps no such thing, so
    /// git there shows none of them changed (<see cref="Git.IGitClient.IndexExactlyAsync"/>).
    /// </param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <param name="submodules">
    /// The submodules it is to record besides, each by its path and the commit it is at, whose directories are made where
    /// they are not there; none where null.
    /// </param>
    /// <remarks>
    /// A copy is a git repository the sync made, and the sync wrote its files without staging one, so its
    /// index named nothing. Everything that reads the tracked files there read none: a build fingerprinted
    /// no inputs, so each after the first started from clean, and every guard that watches the inputs
    /// watched nothing - silently. Asked on every sync, rather than only of a new copy, so a copy made
    /// before this is put right by the next sync, whatever that sync carries.
    /// </remarks>
    Task IndexAsync(string root, IReadOnlyList<string> paths, IReadOnlySet<string> executable, CancellationToken cancellationToken = default, IReadOnlyDictionary<string, string>? submodules = null);

    /// <summary>
    /// What the copy holds at each directory asked about as a submodule's, before anything is written: its repository's HEAD
    /// and what it holds of the history asked of it; or, where the tree has no submodule there, whose repository that is.
    /// </summary>
    /// <param name="root">The copy's root.</param>
    /// <param name="asked">The directories.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    /// <returns>What each holds, in the order asked.</returns>
    /// <exception cref="HarnessException">A link is on the way to one, one's <c>.git</c> leads out of the copy, or git could not answer: the copy is refused.</exception>
    Task<IReadOnlyList<SubmoduleHeld>> InspectSubmodulesAsync(string root, IReadOnlyList<SubmoduleAsked> asked, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends the copy pieces of the packs its submodules lack, each kept aside in that submodule's own repository as a piece
    /// of the copy's own history is (<see cref="SendHistoryAsync"/>), made there where there is none, until
    /// <see cref="PlaceSubmodulesAsync"/> takes the pack.
    /// </summary>
    /// <param name="root">The copy's root.</param>
    /// <param name="pieces">The pieces, at most <see cref="SyncServe.LargestBatch"/> bytes together, those of one pack in order.</param>
    /// <param name="cancellationToken">Stops the write.</param>
    /// <exception cref="HarnessException">As <see cref="SendHistoryAsync"/> and <see cref="InitialiseRepositoryAsync"/> say.</exception>
    Task SendSubmoduleHistoryAsync(string root, IReadOnlyList<SubmodulePiece> pieces, CancellationToken cancellationToken = default);

    /// <summary>
    /// Makes each submodule of the copy what it is in the tree: a repository of its own, made where there is none, its HEAD at
    /// the commit given as the copy's own is moved (<see cref="TakeHistoryAsync"/>), and its index holding its files.
    /// </summary>
    /// <param name="root">The copy's root.</param>
    /// <param name="submodules">The submodules, each after the one it is in.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>Where the HEAD of each was, in their order; none for one given no history to take.</returns>
    Task<IReadOnlyList<GitHeadMoved?>> PlaceSubmodulesAsync(string root, IReadOnlyList<SubmodulePlaced> submodules, CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes the repository a sync made for each submodule the tree no longer has - its <c>.git</c> alone: its files go by
    /// the plan, as any other. One no sync made, by its record, is refused naming it, and none of them is then removed.
    /// </summary>
    /// <param name="root">The copy's root.</param>
    /// <param name="paths">The submodules' directories, relative to the root.</param>
    /// <param name="cancellationToken">Stops the removal between one and the next.</param>
    Task RemoveSubmodulesAsync(string root, IReadOnlyList<string> paths, CancellationToken cancellationToken = default);

    /// <summary>
    /// Refuses, before anything of them crosses, the first of <paramref name="paths"/> the machine at <paramref name="root"/>
    /// would refuse to join to it (<see cref="LocalSyncTransport.Resolve"/>) - one leaving the tree, or naming a name that
    /// machine takes for another where it stands last - each read as the way of names a tree carries, its names parted by
    /// <c>/</c> alone, so a name that machine cannot hold as one name (on Windows one holding a <c>\</c>, a <c>:</c> or a
    /// character it holds in no name, as a tree on Linux and macOS may) is one it takes for another too - each asked once, in
    /// order, where they land. Its three callers: a sync's plan,
    /// its paths read at a copy's root before anything of the plan is carried, so a refused name leaves the copy as it was,
    /// nothing of it read, written, deleted or renamed; a run's kept artifacts carried, read at each host's copy's root before
    /// anything is written on any host, a dry run's too; and a pull's files as a copy lists them, read at the root where they
    /// land here before any file of any copy crosses (<see cref="SyncService.SyncHostsAsync"/>), a dry run's too, so a
    /// refused name leaves the landing as it was. Every write, deletion and rename asks its own path again as it acts. A
    /// plan that names no path - nothing to rename, delete, write or remove - asks the copy nothing, as no renames and no
    /// removals do; an up-to-date sync's plan names each directory the copy holds empty, which it removes.
    /// </summary>
    /// <param name="root">Where the paths are read: a copy's root, for a plan's or a carry's; the root a pull lands in, for a listing's.</param>
    /// <param name="paths">
    /// Every path a plan acts on (<see cref="SyncPlan.Named"/>), every file a run kept, as this tree names it, or every file a
    /// copy lists for a pull, as it names it - each relative to <paramref name="root"/>.
    /// </param>
    /// <param name="cancellationToken">Stops the asking.</param>
    /// <exception cref="HarnessException">One of them is refused, naming it (<see cref="HarnessExit.Refused"/>).</exception>
    Task AdmitAsync(string root, IReadOnlyList<string> paths, CancellationToken cancellationToken = default);

    /// <summary>
    /// Which of <paramref name="names"/> the file system <paramref name="root"/> is on, or is to be made on, takes for one
    /// another: looked at there by the names themselves, each made in a directory of the look's own - in the root, or in the
    /// nearest directory of it that is there - which is removed again, never told by the system's name nor by a rule of
    /// Unicode's, so names it keeps apart are never answered as one. Asked only where two names could be one
    /// (<see cref="NamesTaken.ToAsk"/>), by a dry run too, which exits as the run it previews: the one thing a dry run makes
    /// there, for as long as the look takes. Linear in the names.
    /// </summary>
    /// <param name="root">A copy's root; the root a pull lands in, for a listing's.</param>
    /// <param name="names">The names asked after, none twice, each one name and no path.</param>
    /// <param name="cancellationToken">Stops the look.</param>
    /// <returns>For each name, the place among them of the first the file system takes it for: its own where it is none but itself.</returns>
    /// <exception cref="HarnessException">
    /// One of them is refused as <see cref="AdmitAsync"/> refuses it; or the look could not be made there, or what it made not
    /// removed, for a disk's failure (<see cref="HarnessException.Unmeasured"/>).
    /// </exception>
    Task<IReadOnlyList<int>> TakenForOneAsync(string root, IReadOnlyList<string> names, CancellationToken cancellationToken = default);

    /// <summary>
    /// What the copy holds at each of <paramref name="paths"/>, by content: how a carry of a run's artifacts tells a file of
    /// that run an earlier carry left there (<see cref="SyncService"/>) from one it has to write. Linear in the paths and in
    /// what stands at them, each file read through and never held whole.
    /// </summary>
    /// <param name="root">The copy's root.</param>
    /// <param name="paths">The files asked after, each relative to <paramref name="root"/>.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>
    /// An entry for each of them a file is at, in their order. One where nothing is, or a directory, or that a link is at or
    /// on the way to, has none: no file of the copy's is there, and what stands there is told by the write that meets it.
    /// </returns>
    /// <exception cref="HarnessException">
    /// A path leaves the copy, or names a name its machine takes for another; or a file is there and could not be read.
    /// </exception>
    Task<IReadOnlyList<SyncEntry>> ReadHeldAsync(string root, IReadOnlyList<string> paths, CancellationToken cancellationToken = default);

    /// <summary>Reads what the copy currently holds, by content.</summary>
    /// <param name="root">The copy's root.</param>
    /// <param name="withheld">Paths the manifest must not walk, so the copy's own state is never listed.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <exception cref="HarnessException">
    /// A file or a directory the copy holds could not be read, named with why (<see cref="HarnessException.Unmeasured"/>).
    /// </exception>
    Task<SyncManifest> ReadManifestAsync(
        string root,
        IReadOnlyList<string> withheld,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes one file whose bytes are in hand into the copy, creating any missing directory above it: one larger than
    /// <see cref="PieceBytes"/> crosses a piece at a time, as <see cref="WritePieceAsync"/> carries it, and is put in place
    /// once all of it has arrived. Either is read back where it lands before it is put in place, as what was sent.
    /// </summary>
    /// <param name="root">The copy's root.</param>
    /// <param name="relativePath">Where the file goes, relative to the root.</param>
    /// <param name="contents">Its bytes.</param>
    /// <param name="executable">
    /// Whether it is a file that can be run, set where the copy's file system keeps that; null where nothing says, which keeps
    /// what the file it replaces was.
    /// </param>
    /// <param name="cancellationToken">Stops the write.</param>
    /// <exception cref="HarnessException">
    /// It could not be written (<see cref="SyncRefusals.Unwritten"/>); or it arrived, or landed, otherwise than it was sent -
    /// carried to a host, its bytes hash otherwise than the hash taken of them here; or they read back otherwise where they
    /// landed - and nothing was put in its place (<see cref="SyncServe.ArrivedOtherwise"/>).
    /// </exception>
    Task WriteFileAsync(
        string root,
        string relativePath,
        byte[] contents,
        bool? executable,
        CancellationToken cancellationToken = default);

    /// <summary>Writes several files whose bytes are in hand into the copy, as one exchange with the far side.</summary>
    /// <param name="root">The copy's root, as the far side spells it.</param>
    /// <param name="files">The files, each with its path relative to the root and its bytes.</param>
    /// <param name="cancellationToken">Stops the write.</param>
    /// <remarks>
    /// Over a connection, one exchange is one session, and a session costs far more than the bytes it
    /// carries. The files are written in the order given, so a failure leaves the copy in a state the
    /// caller can reason about: everything before the file named is there, and nothing after it is. A file
    /// larger than <see cref="PieceBytes"/> crosses on its own, in its place among them, as <see cref="WriteFileAsync"/>
    /// carries one.
    /// </remarks>
    Task WriteFilesAsync(
        string root,
        IReadOnlyList<SyncFileContent> files,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Begins, or goes on with, a file on its way into the copy a piece at a time: answers the hash of each piece kept of it by
    /// a carrying whose connection was lost, from its start and as far as each follows the one before, taken now of what is on
    /// the disk - never believed by a name, a size or a date - so the carrying goes on at the first that is not its own. What is
    /// kept of the path for another content, or beyond those, is removed.
    /// </summary>
    /// <param name="root">The copy's root.</param>
    /// <param name="relativePath">Where the file goes, relative to the root.</param>
    /// <param name="whole">What the file holds where it was read: what its pieces are kept under.</param>
    /// <param name="pieceBytes">How many bytes each piece but the last holds.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="HarnessException">
    /// The room free there is less than the pieces to come and the whole they are joined to need
    /// (<see cref="SyncRefusals.Unwritten"/>), told before any of it crosses; or what is kept could not be read or removed.
    /// </exception>
    Task<PiecesHeld> BeginPiecesAsync(string root, string relativePath, FileContent whole, int pieceBytes, CancellationToken cancellationToken = default);

    /// <summary>
    /// The hashes of the first <paramref name="count"/> pieces of a file of the tree, or of all it has where those are fewer,
    /// read there in one pass: what <see cref="BeginPiecesAsync"/> answers of the other side is held against.
    /// </summary>
    /// <param name="root">The tree's root.</param>
    /// <param name="relativePath">The file, relative to the root.</param>
    /// <param name="pieceBytes">How many bytes each piece but the last holds.</param>
    /// <param name="count">How many pieces are asked after.</param>
    /// <param name="hidden">The places a pull never reaches, or null for a read that follows no link.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="HarnessException">As <see cref="ReadFileAsync"/>.</exception>
    Task<PiecesHeld> HashPiecesAsync(string root, string relativePath, int pieceBytes, int count, IReadOnlyList<IsolatedPath>? hidden, CancellationToken cancellationToken = default);

    /// <summary>
    /// Begins, or goes on with, a pack of history on its way to the copy, as <see cref="BeginPiecesAsync"/> does a file: a pack
    /// larger than one piece, whose carrying a lost connection may have left part way.
    /// </summary>
    /// <param name="root">The copy's root.</param>
    /// <param name="submodule">The submodule whose repository takes it, relative to the root; <see langword="null"/> for the copy's own.</param>
    /// <param name="pack">The name git gave the pack.</param>
    /// <param name="bytes">How many bytes the pack holds.</param>
    /// <param name="pieceBytes">How many bytes each piece but the last holds.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    Task<PiecesHeld> BeginHistoryAsync(string root, string? submodule, string pack, long bytes, int pieceBytes, CancellationToken cancellationToken = default);

    /// <summary>
    /// Keeps one piece of a file on its way into the copy aside - in the copy's own harness directory, which no sync carries
    /// or deletes - until <see cref="PlacePiecesAsync"/> puts the whole of it in place: the file at its path is left as it
    /// is until then.
    /// </summary>
    /// <param name="root">The copy's root.</param>
    /// <param name="relativePath">Where the file goes, relative to the root.</param>
    /// <param name="content">The hash of the whole file it is a piece of, which its pieces are kept under.</param>
    /// <param name="offset">
    /// How many bytes of the file come before this piece: a piece at the start begins the file again, clearing what an
    /// earlier carrying of it left aside, and any other follows exactly what arrived before it.
    /// </param>
    /// <param name="piece">The bytes: at most <see cref="PieceBytes"/> of them.</param>
    /// <param name="cancellationToken">Stops the write.</param>
    /// <exception cref="HarnessException">
    /// It does not follow what arrived, nothing of it kept: what arrived otherwise than it was sent
    /// (<see cref="SyncServe.ArrivedOtherwise"/>: 16 where it is kept on this machine, the connection's where a host's agent
    /// met it, <see cref="Hosts.HostOutages.ArrivedOtherwise"/>); it could not be kept
    /// (<see cref="SyncRefusals.Unwritten"/>); or the path leaves the copy, refused.
    /// </exception>
    Task WritePieceAsync(
        string root,
        string relativePath,
        string content,
        long offset,
        ReadOnlyMemory<byte> piece,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Puts the file whose pieces <see cref="WritePieceAsync"/> kept aside in place, whole and at once, once what it holds
    /// as it lands is <paramref name="whole"/> - read back, before it replaces what was at its path - and removes the pieces.
    /// Once it is in place nothing fails it: pieces that could not be removed then are answered beside it
    /// (<see cref="PiecesPlaced.LeftAside"/>), never as a file that was not placed.
    /// </summary>
    /// <param name="root">The copy's root.</param>
    /// <param name="relativePath">Where the file goes, relative to the root.</param>
    /// <param name="whole">What the file holds where it was read: its length, and the hash of its bytes.</param>
    /// <param name="executable">
    /// Whether it is a file that can be run, set where the copy's file system keeps that; null where nothing says, which keeps
    /// what the file it replaces was.
    /// </param>
    /// <param name="cancellationToken">Stops the write before it begins.</param>
    /// <returns>That it is in place, and why the pieces it was made from stayed, where they could not be removed.</returns>
    /// <exception cref="HarnessException">
    /// Its pieces did not all arrive, or what they hold together is not <paramref name="whole"/> - what arrived otherwise
    /// than it was sent (<see cref="SyncServe.ArrivedOtherwise"/>: 16 on this machine, the connection's where a host's agent
    /// met it): the file at its path is left as it was, and the pieces stay aside until
    /// <see cref="DropPiecesAsync"/> removes them or a first piece begins the file again. Or it could not be written in
    /// place (<see cref="SyncRefusals.Unwritten"/>), left as it was.
    /// </exception>
    Task<PiecesPlaced> PlacePiecesAsync(
        string root,
        string relativePath,
        FileContent whole,
        bool? executable,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes the pieces of a file <see cref="WritePieceAsync"/> kept aside, where carrying it stopped before it was put in
    /// place; nothing where none are kept - a path the copy refuses to join to its root among them, whose every piece's write
    /// was refused before anything was kept (<see cref="LocalSyncTransport.Resolve"/>). The file at its path is left as it is.
    /// </summary>
    /// <param name="root">The copy's root.</param>
    /// <param name="relativePath">Where the file was going, relative to the root.</param>
    /// <param name="cancellationToken">Stops the removal before it begins.</param>
    /// <exception cref="HarnessException">They could not be removed (<see cref="SyncRefusals.Unremoved"/>).</exception>
    Task DropPiecesAsync(string root, string relativePath, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes files from the copy, in order, each handed to <paramref name="answered"/> as it is answered: deleted - as one
    /// no file is there for is, nothing of it left to delete - or refused, with why, the files after it still deleted. A host
    /// is asked for them all in one request (<see cref="SyncServe.DeletedTogether"/> says how many one takes), and says each
    /// as it is made; so where the request ends before every one is answered, those handed on are told and the rest are not.
    /// </summary>
    /// <param name="root">The copy's root.</param>
    /// <param name="relativePaths">The files to delete, each a way of names below the root.</param>
    /// <param name="answered">Given what became of each file, once each, in order.</param>
    /// <param name="cancellationToken">Stops the deletions between two files.</param>
    /// <exception cref="HarnessException">
    /// None of them was asked - the copy is being removed - or the request ended before each was answered
    /// (<see cref="SyncPieces.RemovedNothing"/> says whether those not answered may have been deleted).
    /// </exception>
    Task DeleteFilesAsync(string root, IReadOnlyList<string> relativePaths, Action<FileDeletion> answered, CancellationToken cancellationToken = default);

    /// <summary>
    /// Renames the directories along each of <paramref name="directories"/>, in order, to the tree's spelling
    /// (<see cref="SyncPlan.Respelt"/>) - every way's two spellings asked inside the copy before the first way is renamed, as
    /// every path a sync acts on is (<see cref="LocalSyncTransport.Resolve"/>), so one refused is refused with nothing
    /// renamed: each way walked down once from the copy's root, each directory held from the one above
    /// it as every write into the copy is (<see cref="UnfollowedFiles"/>), so a link on the way is never followed, and renamed
    /// where it stands as the directory held (<see cref="HeldDirectory.Renamed"/>): on Windows by its handle; on Linux and
    /// macOS by its name, the entry at the new name then checked to be the directory held and the rename refused otherwise,
    /// naming both - a link or a directory put at its name since it was held refuses the copy (<see cref="SyncRefusals.Unmade"/>,
    /// <see cref="HarnessExit.Refused"/>). Each way renamed whole is handed to <paramref name="said"/> as it is made - where
    /// the copy is this machine's, before the next is begun - so a stop between two ways leaves no rename made with no line
    /// saying it; a host renames them all in one request, and each is handed on once it answers.
    /// </summary>
    /// <param name="root">The copy's root.</param>
    /// <param name="directories">The ways, relative to the root, in order.</param>
    /// <param name="said">
    /// Given each way once it is renamed whole, in order: what says it. <see langword="null"/> where nothing says them as they
    /// are made - a host's agent, which answers once all are renamed - so a refusal says every way renamed before it; where
    /// it is given, a refusal says only what of the way it failed in was renamed, the ways before it said already.
    /// </param>
    /// <param name="cancellationToken">Stops the renaming, between two ways.</param>
    /// <exception cref="HarnessException">One could not be renamed (<see cref="SyncRefusals.Unwritten"/>).</exception>
    Task RespellAsync(string root, IReadOnlyList<RespeltDirectory> directories, Action<RespeltDirectory>? said, CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes each of <paramref name="directories"/> that is now empty, and every parent of one
    /// that empties with it, and answers with what went and what stayed. Each directory answered for is handed to
    /// <paramref name="answered"/> as it is - where the copy is this machine's, each walk's chain as it is removed, before
    /// the next walk is begun - so a stop between two walks leaves no directory removed with no line saying it; a host
    /// removes them all in one request, and each is handed on once it answers.
    /// </summary>
    /// <param name="root">The copy's root, which is never removed.</param>
    /// <param name="directories">Directories to consider, relative to the root, each with whether it held nothing as the copy was read.</param>
    /// <param name="answered">
    /// Given each directory answered for, in order, as it is: what says it. <see langword="null"/> where nothing says them as
    /// they are made - a host's agent, which answers them all at the end - so a refusal says every one removed before it;
    /// where it is given, a refusal says only the directories of the walk it failed in, the earlier ones said already. It is
    /// given each once the walk's removal is behind it: what it raises - a line the output could not write - escapes as it
    /// was raised, never read as a directory that could not be removed.
    /// </param>
    /// <param name="cancellationToken">Stops the removal, between two walks.</param>
    /// <remarks>
    /// A manifest holds files, so a plan can delete every file a directory had and never mention
    /// the directory. Locally that is invisible — <c>git rm</c> takes the directory with the last
    /// file — and it shows up only on a host, where a directory that a wave emptied stays behind
    /// and whatever reads the tree next finds a directory with nothing addressable in it.
    /// <para>
    /// Emptiness is decided HERE, on the side that holds the directory, by looking at what is
    /// actually in it. Deciding it from the manifest would be wrong in two ways that both cost
    /// somebody their files: a manifest lists no ignored file, so a directory holding what
    /// <c>sync.neverTransfer</c> protects would read as empty, and it lists no link, so a directory
    /// holding only a link would read as empty while holding the one thing no plan can speak for.
    /// </para>
    /// <para>
    /// A directory that stayed is answered for too, with what was still in it. A sync's contract is
    /// that the host's checkout matches this tree, and a directory the plan emptied which survives
    /// because protected content remains is a divergence from that — one that arrives later as a
    /// structural check failing on a host, with nothing connecting it to the sync that caused it.
    /// Named here it is visible when it happens, to somebody who can act on it.
    /// </para>
    /// </remarks>
    /// <exception cref="HarnessException">
    /// One could not be looked in or removed for any cause but holding something (<see cref="SyncRefusals.Unremoved"/>).
    /// </exception>
    Task<IReadOnlyList<EmptiedDirectory>> RemoveEmptyDirectoriesAsync(
        string root,
        IReadOnlyList<PrunedDirectory> directories,
        Action<EmptiedDirectory>? answered,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes the whole copy at <paramref name="root"/>, where the harness made it, or where nothing marks it and it holds
    /// nothing at all. One it took over was somebody's directory before it was a copy, and one holding something and no mark
    /// of the harness's is nothing it knows it may remove: each is left where it is, and answered for. The copy's own lock, and that of each leg copy kept
    /// in it, are asked as it goes, and it is moved aside under them: one a run holds there by then is left whole.
    /// </summary>
    /// <param name="root">The copy's root.</param>
    /// <param name="cancellationToken">Stops the removal.</param>
    /// <exception cref="HarnessException">
    /// The copy could not be looked at, never answered as one that is not there, or could not be removed whole - a file
    /// failure of the harness's own, <see cref="HarnessExit.FileFailed"/>; or its
    /// marker cannot be read, refused where it does not read as this build's record, a file failure where the disk would not
    /// give it, marked so (<see cref="HarnessException.MarkerUnread"/>) here and on a host alike; or a run holds it, or a leg
    /// copy kept in it, or whether one does cannot be told, or somebody's directory is where it would be moved first
    /// (<see cref="HarnessExit.Refused"/>, before any of it goes), which the refusal carries (<see cref="HarnessException.KeptBy"/>).
    /// A copy nothing marks that cannot be looked in, so whether it holds anything cannot be told, is the file failure its look
    /// met: raised as the disk raised it where the copy is this machine's, and in <see cref="HarnessExit.FileFailed"/> from a host.
    /// </exception>
    Task<CopyRemoved> RemoveCopyAsync(string root, CancellationToken cancellationToken = default);

    /// <summary>
    /// The worktree copies kept beside the main copy at <paramref name="repositoryPath"/> - each directory named
    /// <c>&lt;repositoryPath&gt;.worktree-&lt;name&gt;</c> - with what each one's marker says and how many bytes its
    /// files hold, each read as its removal reads it (<see cref="ReadMarkerAsync"/>, <see cref="HostCopyFound.Read"/>), in the
    /// order of their names: one that is gone, of which an earlier removal left something aside, among them, as that is what
    /// the next removal of it takes. None where the directory they would be kept in is not there.
    /// </summary>
    /// <param name="repositoryPath">
    /// The copy of the main checkout the copies are kept beside, as the host spells it: where the host keeps this machine's
    /// copies now (<see cref="HostCopies.RepositoryPathOf"/>), or an earlier place a recorded copy names
    /// (<see cref="HostCopyEntry.KeptBeside()"/>) - taken as it is given, never resolved again against what config.json declares.
    /// </param>
    /// <param name="cancellationToken">Stops the listing between copies.</param>
    Task<IReadOnlyList<HostCopyFound>> ListCopiesAsync(string repositoryPath, CancellationToken cancellationToken = default);

    /// <summary>
    /// What the marker of the one copy at <paramref name="root"/> says - how it came to be, or the code and the words of why
    /// it cannot be read, the very words a listing finds that copy with (<see cref="HostCopyFound"/>) - as a removal of the
    /// copy asks before any of it goes, and its dry run asks the same - and, of one no marker is in, whether it holds nothing
    /// at all, or why it could not be looked in, which that removal goes by (<see cref="CopyMarkerRead.Holds"/>); and all of
    /// that, apart, of what an earlier removal of the copy left aside (<see cref="CopyMarkerRead.Aside"/>), which that removal
    /// takes first. Nothing is weighed unless asked, then those two alone,
    /// and no other copy is looked at, nor the directory it is kept in listed: one copy costs what it costs itself to
    /// read, however many copies are kept beside it, and is read where its host may look it up and not list what is beside it.
    /// </summary>
    /// <param name="root">The copy's root, as the configuration spells it.</param>
    /// <param name="weigh">
    /// Whether to say what the files of each hold as well, as a dry run says it - not of a copy that its removal leaves for
    /// what was read of it, which is said for that.
    /// </param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="HarnessException">
    /// The copy's root could not be looked at - a file failure the harness met, <see cref="HarnessExit.FileFailed"/>, naming the
    /// copy - never answered as nothing there.
    /// </exception>
    Task<CopyMarkerRead> ReadMarkerAsync(string root, bool weigh = false, CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes the mutation workers kept in the tree at <paramref name="root"/> - each a copy of it a sweep made, of
    /// whichever variant, at <c>&lt;root&gt;/.m/&lt;name&gt;-&lt;n&gt;</c> -
    /// and those kept so in each copy in its .legs, whatever that copy's own marker says
    /// or fails to say, with what an unfinished removal of one left aside. A worker a sweep still running holds is left, as is one whose removal stops at something held, and a
    /// directory nothing says the harness made; each is answered for. A tree that is not there holds none.
    /// <para>
    /// The tree goes next, so the runs working in it on its own machine are asked about before any worker is: where one holds
    /// the tree, or a leg copy in its .legs, in that copy's own lock, or such a lock does not say, nothing is removed and
    /// each such copy is answered as left (<see cref="WorkerLeft.Copy"/>), held or in the code of what kept it from being told.
    /// </para>
    /// </summary>
    /// <param name="root">The tree the workers copy: a host's copy, or a tree on this machine.</param>
    /// <param name="measureOnly">Whether to say what would be removed, and remove nothing.</param>
    /// <param name="cancellationToken">Stops the removal between workers.</param>
    /// <returns>What went and what was left, with the place that ended the removal where one did once something had gone (<see cref="WorkersRemoval.Untold"/>).</returns>
    Task<WorkersRemoval> RemoveWorkersAsync(string root, bool measureOnly = false, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads one piece of a file out of the copy - of one a sync or a carry sends on, or a
    /// leg's output brought home - through no link the copy holds: a file of any size is read so, a piece at a time, and
    /// never held whole.
    /// </summary>
    /// <param name="root">The copy's root.</param>
    /// <param name="relativePath">The file to read, relative to the root.</param>
    /// <param name="offset">How many bytes of the file come before the piece.</param>
    /// <param name="count">
    /// The most bytes the piece holds, at most <see cref="PieceBytes"/>: it holds as many as the file has from
    /// <paramref name="offset"/>, up to these. None reads only what the file holds, by its length and hash.
    /// </param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The piece, with the length of the whole file, and its hash where the piece starts it.</returns>
    /// <exception cref="HarnessException">
    /// No file is at the path - nothing at it, nothing along it, a directory, or a link at it or on its way, which a leg's work
    /// put in the copy - said by name as what stands in the way, refused (<see cref="SyncRefusals.Unmade"/>,
    /// <see cref="HarnessExit.Refused"/>): no command failed, and reading again meets it again; the one there could not be
    /// read - another program holding it, this account not let read it - said by name, with why, in a file failure's own code
    /// (<see cref="KnownCauses.UnplacedInOtherWords"/>, <see cref="HarnessExit.FileFailed"/>); a piece arrived otherwise than it was
    /// read, said naming it; or the path leaves the copy, refused.
    /// </exception>
    Task<SyncFilePiece> ReadFileAsync(string root, string relativePath, long offset, int count, CancellationToken cancellationToken = default);

    /// <summary>
    /// The places no read of a pull out of the copy at <paramref name="root"/> reaches, as the side holding it names them:
    /// <paramref name="reachable"/> - this machine's, where that side reaches this machine's files
    /// (<see cref="HostKinds.ReachesThisMachinesFiles"/>) - kept as they are handed, and, on a host, the places its own
    /// isolation hides. Where that side reaches each is judged on this machine, the one that can ask where a place of its own
    /// really is (<see cref="WindowsMountReach"/>, <see cref="HostKinds.HandedTo"/>), and each is handed already in that
    /// side's spelling: that side reads none of them again. Asked once for a pull, and handed to each of its reads
    /// (<see cref="PullFileAsync"/>, <see cref="ListFilesAsync"/>), so no read asks again; the side holding the copy spells
    /// each place once for every read handed the same list - all of a pull's on this machine - and each operation a host
    /// serves for its own. Answered with them, once too: whether what the copy's files say of whether they can be run means
    /// anything there (<see cref="SyncHiddenAnswer.KeepsExecutable"/>), so no read asks that either.
    /// </summary>
    /// <param name="root">The copy's root.</param>
    /// <param name="reachable">
    /// The places the isolation hides on this machine (<see cref="Agents.Isolation.IAgentIsolation.HiddenAsync"/>) where that side
    /// reaches them, each in that side's spelling, as this machine judged where it reaches them; none where it reaches none.
    /// </param>
    /// <param name="cancellationToken">Stops the asking.</param>
    /// <exception cref="HarnessException">
    /// A place handed is no whole path on that side, where every one is handed as it names it: the two ends are different
    /// builds (<see cref="SyncServe.DifferentBuilds"/>, <see cref="HarnessExit.HostUnavailable"/>). On a host, a place its own isolation would hide is one no reader can
    /// tell, refused in the isolation's words (<see cref="HarnessExit.Refused"/>).
    /// </exception>
    Task<SyncHiddenAnswer> HiddenAsync(string root, IReadOnlyList<IsolatedPath> reachable, CancellationToken cancellationToken = default);

    /// <summary>
    /// What is mounted where the copy at <paramref name="root"/> is read, as the side holding it lists it for the process that
    /// reads it (<see cref="Hosts.WindowsDriveMounts.MountsFile"/>): asked of a host that reaches this machine's files through
    /// mounts of its own (<see cref="HostKinds.ReachesThroughItsMounts"/>), for this machine to judge where each mount reaches
    /// (<see cref="Hosts.WindowsMountReach"/>); or why it could not be read.
    /// </summary>
    /// <param name="root">The copy's root.</param>
    /// <param name="cancellationToken">Stops the asking.</param>
    /// <exception cref="HarnessException">
    /// The host could not answer, refused the request, or answered in a shape this build cannot read - one holding neither the
    /// table nor why it could not be read (<see cref="SyncMountsAnswer"/>) among them.
    /// </exception>
    Task<SyncMountsAnswer> MountsAsync(string root, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads one piece of a file a pull brings back out of the copy (<see cref="ReadFileAsync"/>), following a link along its
    /// path as it is spelt - a build directory pointed at another volume is ordinary - but never into a place
    /// <paramref name="hidden"/> names: decided by where the file opened stands, as the system names it by its handle.
    /// </summary>
    /// <param name="root">The copy's root.</param>
    /// <param name="relativePath">The file to read, relative to the root.</param>
    /// <param name="offset">How many bytes of the file come before the piece.</param>
    /// <param name="count">The most bytes the piece holds, as <see cref="ReadFileAsync"/> takes it.</param>
    /// <param name="hidden">The places no read of the pull reaches, as the side holding the copy names them (<see cref="HiddenAsync"/>).</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <exception cref="HarnessException">
    /// As <see cref="ReadFileAsync"/>; or the file opened stands in a hidden place, nothing read, refused as what stands in the
    /// pull's way (<see cref="SyncRefusals.Unmade"/>, <see cref="HarnessExit.Refused"/>).
    /// </exception>
    Task<SyncFilePiece> PullFileAsync(string root, string relativePath, long offset, int count, IReadOnlyList<IsolatedPath> hidden, CancellationToken cancellationToken = default);

    /// <summary>
    /// The first pieces of the first of <paramref name="relativePaths"/>, in order, each read as <see cref="PullFileAsync"/> reads
    /// one, as many as <paramref name="pieceBytes"/> bytes and <see cref="SyncServe.MostFilesInABatch"/> files hold together, and at
    /// least one: small files brought back share an answer, where each asked for alone waits a journey of its own.
    /// </summary>
    /// <param name="root">The copy's root.</param>
    /// <param name="relativePaths">The files, never none; those past the ones answered are asked for next.</param>
    /// <param name="pieceBytes">The most bytes a piece holds, and all of them together.</param>
    /// <param name="hidden">As <see cref="PullFileAsync"/> takes them.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <exception cref="HarnessException">
    /// As <see cref="PullFileAsync"/>, of the first file alone: those before one that cannot be read are answered, and it is
    /// refused as the first of the next request.
    /// </exception>
    Task<IReadOnlyList<SyncFilePiece>> PullFilesAsync(string root, IReadOnlyList<string> relativePaths, int pieceBytes, IReadOnlyList<IsolatedPath> hidden, CancellationToken cancellationToken = default);

    /// <summary>
    /// What one directory of the copy holds, for a pull that names it: every file below it with its size, and every link
    /// below it, which is neither followed nor read: every one, however many, however large and however much they hold
    /// together. The directory named is reached as its path is spelt, a link along it followed, where <paramref name="hidden"/> is
    /// given - never into a place it names - and through no link where it is null.
    /// </summary>
    /// <param name="root">The copy's root.</param>
    /// <param name="relativeDirectory">The directory, relative to the root.</param>
    /// <param name="hidden">
    /// The places no read of the pull reaches, as the side holding the copy names them (<see cref="HiddenAsync"/>), which the
    /// directory named never stands in; null where no link on the way is followed at all.
    /// </param>
    /// <param name="cancellationToken">Stops the listing.</param>
    /// <exception cref="HarnessException">
    /// No directory is at the path - nothing, or a file - it stands in a hidden place, or a link stands on its way where none
    /// is followed, said by name as what stands in the way, refused (<see cref="SyncRefusals.Unmade"/>,
    /// <see cref="HarnessExit.Refused"/>): no command failed, and listing again meets it again; it could not be listed, said
    /// by name in a file failure's own code
    /// (<see cref="KnownCauses.UnplacedCode"/>, <see cref="HarnessExit.FileFailed"/>); or the path leaves the copy, refused.
    /// </exception>
    Task<SyncDirectoryListing> ListFilesAsync(string root, string relativeDirectory, IReadOnlyList<IsolatedPath>? hidden, CancellationToken cancellationToken = default);
}

/// <summary>One file on its way into a copy: where it goes, and what it holds.</summary>
/// <param name="Path">Where it goes, relative to the copy's root.</param>
/// <param name="Contents">Its bytes.</param>
/// <param name="Executable">Whether it is a file that can be run; <see langword="null"/> where nothing says.</param>
public sealed record SyncFileContent(string Path, byte[] Contents, bool? Executable = null);

/// <summary>A file put in place from its pieces (<see cref="ISyncTransport.PlacePiecesAsync"/>).</summary>
/// <param name="LeftAside">
/// Why the pieces it was made from could not be removed once it was in place, naming the file and ending
/// <see cref="SyncPieces.ClearedNext"/>; <see langword="null"/> where they were removed. Said beside the placing, as a pack of
/// history kept aside is (<see cref="Git.GitHeadMoved.LeftAside"/>): the file is there.
/// </param>
public sealed record PiecesPlaced(string? LeftAside);

/// <summary>
/// The hashes of a file's pieces, in order from its start: those a side keeps of one on its way
/// (<see cref="ISyncTransport.BeginPiecesAsync"/>), or those of the file they are sent from (<see cref="ISyncTransport.HashPiecesAsync"/>).
/// </summary>
/// <param name="Hashes">Each piece's hash, taken as it was asked.</param>
public sealed record PiecesHeld(IReadOnlyList<string> Hashes)
{
    /// <summary>Each piece's hash, in order: a list or one of it answered as none is refused as it is read.</summary>
    public IReadOnlyList<string> Hashes { get; } = SyncServe.AnsweredEach(Hashes, "The pieces held of a file", "hashes");
}

/// <summary>What became of one file asked deleted (<see cref="ISyncTransport.DeleteFilesAsync"/>).</summary>
/// <param name="Path">The file, relative to the copy's root.</param>
/// <param name="Refused">Why it was not deleted (<see cref="SyncRefusals.Unremoved"/>); <see langword="null"/> where no file is there any more.</param>
public sealed record FileDeletion(string Path, HarnessException? Refused);

/// <summary>
/// One piece of a file read out of a copy (<see cref="ISyncTransport.ReadFileAsync"/>): the one that starts it, which is made
/// only with what the whole file holds (<see cref="Starting"/>), so no reader of it asks whether it came - a host's answer
/// without it is refused where it is read (<see cref="RemoteSyncTransport"/>) - or a later one (<see cref="Following"/>).
/// </summary>
public sealed record SyncFilePiece
{
    private SyncFilePiece(long length, string? content, byte[] bytes, bool? executable)
    {
        Executable = executable;
        Length = length;
        Content = content;
        Bytes = bytes;
    }

    /// <summary>How many bytes the whole file holds, as it stood when the piece was read.</summary>
    public long Length { get; }

    /// <summary>
    /// The hash of the whole file, where the piece starts it; <see langword="null"/> for a later piece, which a reader holds to
    /// the first piece's.
    /// </summary>
    public string? Content { get; }

    /// <summary>The piece's bytes: as many as the file holds from where it starts, up to as many as were asked for.</summary>
    public byte[] Bytes { get; init; }

    /// <summary>
    /// Whether the file can be run, as the side it was read on keeps it, where the piece starts it; <see langword="null"/> where
    /// that side keeps none, and for a later piece.
    /// </summary>
    public bool? Executable { get; }

    /// <summary>The piece that starts a file.</summary>
    /// <param name="whole">What the whole file holds, as it stood when the piece was read.</param>
    /// <param name="bytes">The piece's bytes.</param>
    /// <param name="executable">Whether the file can be run, where the side it was read on keeps that.</param>
    public static SyncFilePiece Starting(FileContent whole, byte[] bytes, bool? executable = null) => new(whole.Length, whole.Content, bytes, executable);

    /// <summary>A piece of a file that does not start it.</summary>
    /// <param name="length">How many bytes the whole file holds, as it stood when the piece was read.</param>
    /// <param name="bytes">The piece's bytes.</param>
    public static SyncFilePiece Following(long length, byte[] bytes) => new(length, null, bytes, executable: null);

    /// <summary>What the whole file holds: asked of the piece that starts it alone.</summary>
    /// <exception cref="InvalidOperationException">This piece does not start the file, which is this tool's own mistake.</exception>
    internal FileContent Whole => Content is { } content
        ? new FileContent(Length, content)
        : throw new InvalidOperationException("A piece that does not start its file was asked what the whole of it holds.");

    /// <summary>Whether this piece is the whole file: one that starts it and holds every byte of it.</summary>
    public bool IsWholeFile => Content is not null && Bytes.LongLength == Length;
}
