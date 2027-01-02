using System.Globalization;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Sync;

/// <summary>
/// A sync into a WSL distribution's or an ssh host's copy of the repository, served by the DssHarness
/// already installed there.
/// </summary>
/// <remarks>
/// The far side runs the same <see cref="LocalSyncTransport"/> this machine uses for a local copy, so
/// there is one implementation of what a sync does to a tree and no second one to drift from it.
/// Requests travel inside the host agent's own request on standard input, never on a command line: a
/// command line is bounded, and an ssh server hands it to a shell whose identity is not known in
/// advance, so only a small set of characters may appear there at all.
/// </remarks>
/// <param name="host">The host, as reports name it.</param>
/// <param name="session">How the host is reached, and where its DssHarness is.</param>
/// <param name="hostCommands">Runs the host's agent.</param>
/// <param name="output">Where what the host says on its standard error, and a beat it lost, are told.</param>
/// <param name="keepAwake">What keeps the host awake while it serves each request, as the configuration declares it.</param>
/// <param name="keepAwakeEnvironment">What the host declares under <c>env</c>.</param>
/// <param name="keepAwakeDirectories">Where the survey found the host's programs.</param>
/// <param name="pieceBytes">
/// The most bytes of one file a request carries (<see cref="ISyncTransport.PieceBytes"/>); none for
/// <see cref="SyncServe.LargestBatch"/>. A test gives one of its own, to carry a file in pieces of the size it needs.
/// </param>
/// <param name="wakeWindow">
/// Keeps a request that met an ssh host that may be asleep connecting for the host's wake window; <see langword="null"/>
/// where none is kept.
/// </param>
/// <remarks>
/// A request that came to no report ends the host unavailable, carrying how it ended and what ended it
/// (<see cref="HostOutages.Unreported"/>) for the stage that makes its work again (<see cref="HostOutages.StageAsync{T}"/>):
/// its connection, ssh or machine lost, or an end no waiting changes. The agent of one never heard to finish - over ssh or
/// WSL, whatever its end is called, its first line heard or not, unless its host is known never to have served it
/// (<see cref="HostOutages.NeverServed(ProcessResult, HostAgentStart, HostConnection)"/>) or it failed as a defect
/// (<see cref="HostOutages.EndedAsADefect"/>), which ended it there - may still serve it on the host until it
/// hears its asker has gone, so this transport's next request waits first until it has ended there
/// (<see cref="SettleAsync"/>): no request of one sync runs on the host beside one it lost or stopped, so what a stopped
/// carry takes back is asked removed only once nothing can still put it in place.
/// Its requests are asked one at a time.
/// </remarks>
public sealed class RemoteSyncTransport(
    HostId host,
    HostSession session,
    IHostCommandRunner hostCommands,
    IHarnessOutput output,
    IReadOnlyList<string>? keepAwake = null,
    EnvironmentVariables? keepAwakeEnvironment = null,
    IReadOnlyList<string>? keepAwakeDirectories = null,
    int? pieceBytes = null,
    SshWakeWindow? wakeWindow = null) : ISyncTransport
{
    private readonly HostSession _session = session;
    private readonly IHostCommandRunner _hostCommands = hostCommands;
    private readonly IHarnessOutput _output = output;
    private readonly SshWakeWindow? _wakeWindow = wakeWindow;

    /// <summary>
    /// The nonce of the request whose end was never heard and that its host may have served, whatever ended it here
    /// (<see cref="HostOutages.NeverServed(ProcessResult, HostAgentStart, HostConnection)"/>) otherwise than by its agent failing as a
    /// defect, which ended it there (<see cref="HostOutages.EndedAsADefect"/>), until the host has said nothing of it runs any longer
    /// (<see cref="SettleAsync"/>); <see langword="null"/> where none is.
    /// </summary>
    private string? _unsettled;

    /// <summary>
    /// The connection this transport's requests are asked over, from the first until it ends or the transport is disposed;
    /// <see langword="null"/> where none is open.
    /// </summary>
    private HostAgentConnection? _connection;

    /// <summary>Held by the one request under way: the host serves a connection's requests one after another, each answered before the next is asked.</summary>
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);

    /// <inheritdoc/>
    public int PieceBytes { get; } = pieceBytes is { } given
        ? given > 0 ? given : throw new ArgumentOutOfRangeException(nameof(pieceBytes), given, "A piece of a file holds at least one byte.")
        : (int)SyncServe.LargestBatch;

    /// <summary>
    /// What keeps the host awake while it serves each of this sync's requests, as the configuration
    /// declares it for that host. A sync to a fresh copy is the longest work a host does with no leg of
    /// its own running there, and a leg's own hold was all that ever kept one awake.
    /// </summary>
    private readonly IReadOnlyList<string> _keepAwake = keepAwake ?? [];

    /// <summary>What the host declares under <c>env</c>, which its keepAwake command starts under.</summary>
    private readonly EnvironmentVariables _keepAwakeEnvironment = keepAwakeEnvironment ?? new();

    /// <summary>Where the survey found the host's programs, which its keepAwake command is looked for in.</summary>
    private readonly IReadOnlyList<string> _keepAwakeDirectories = keepAwakeDirectories ?? [];

    /// <inheritdoc/>
    public HostId Host { get; } = host;

    /// <inheritdoc/>
    public async Task<bool> RootExistsAsync(string root, CancellationToken cancellationToken = default)
        => (await InspectAsync(root, cancellationToken: cancellationToken).ConfigureAwait(false)).Exists;

    /// <inheritdoc/>
    public async Task<CopyMark> ReadMarkAsync(string root, CancellationToken cancellationToken = default)
        => (await InspectAsync(root, cancellationToken: cancellationToken).ConfigureAwait(false)).Mark;

    /// <inheritdoc/>
    public Task CreateRootAsync(string root, CopyMark mark = CopyMark.Complete, CancellationToken cancellationToken = default)
        => AskAsync<object>(SyncServe.Create, root, [mark.ToString()], cancellationToken);

    /// <inheritdoc/>
    public Task MarkFinishedAsync(string root, CopyReading reading, CopiedFrom? from, CancellationToken cancellationToken = default)
        => AskAsync<object>(
            SyncServe.Create,
            root,
            [CopyMark.Complete.ToString(), .. SyncServe.Recording(reading, from).Select(HostArgument.Of)],
            cancellationToken);

    /// <inheritdoc/>
    public Task InitialiseRepositoryAsync(string root, string? objectFormat = null, CancellationToken cancellationToken = default)
        => AskAsync<object>(SyncServe.InitRepository, root, objectFormat is null ? [] : [objectFormat], cancellationToken);

    /// <inheritdoc/>
    public Task SendHistoryAsync(string root, string pack, long offset, byte[] piece, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(piece);

        return AskAsync<object>(
            SyncServe.HistoryPiece,
            root,
            [pack, offset.ToString(CultureInfo.InvariantCulture), FileContentHash.Of(piece), HostArgument.Carrying(piece)],
            cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<GitHeadMoved> TakeHistoryAsync(string root, GitHistoryTaken taken, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(taken);

        return await AskAsync<GitHeadMoved>(
                    SyncServe.TakeHistory,
                    root,
                    [taken.Pack ?? SyncServe.Nothing, taken.LeftOut ?? SyncServe.Nothing, .. SyncServe.Asking(taken.Wanted).Select(HostArgument.Of)],
                    cancellationToken)
                .ConfigureAwait(false)
            ?? throw Unanswered($"whether the HEAD of '{root}' was moved to {taken.Wanted.Commit}");
    }

    /// <inheritdoc/>
    public Task IndexAsync(string root, IReadOnlyList<string> paths, IReadOnlySet<string> executable, CancellationToken cancellationToken = default, IReadOnlyDictionary<string, string>? submodules = null)
    {
        ArgumentNullException.ThrowIfNull(paths);

        var holds = new IndexHolds(paths, executable, submodules ?? new Dictionary<string, string>());

        return AskAsync<object>(SyncServe.Index, root, [.. SyncServe.Indexing(holds).Select(HostArgument.Of)], cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<SubmoduleHeld>> InspectSubmodulesAsync(string root, IReadOnlyList<SubmoduleAsked> asked, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(asked);

        var answer = await AskAsync<SubmodulesAnswer>(SyncServe.InspectSubmodules, root, [.. SubmoduleWords.Asking(asked).Select(HostArgument.Of)], cancellationToken).ConfigureAwait(false)
            ?? throw Unanswered($"what the submodules of '{root}' hold");

        return answer.Submodules.Count == asked.Count
            ? answer.Submodules
            : throw SyncServe.DifferentBuilds($"{Host} answered {answer.Submodules.Count} of the {asked.Count} submodules asked about in '{root}'. The two ends are different builds.");
    }

    /// <inheritdoc/>
    public Task SendSubmoduleHistoryAsync(string root, IReadOnlyList<SubmodulePiece> pieces, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pieces);

        return AskAsync<object>(SyncServe.SubmoduleHistory, root, [.. SubmoduleWords.Carrying(pieces)], cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<GitHeadMoved?>> PlaceSubmodulesAsync(string root, IReadOnlyList<SubmodulePlaced> submodules, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(submodules);

        var answer = await AskAsync<SubmodulesPlacedAnswer>(SyncServe.PlaceSubmodules, root, [.. SubmoduleWords.Placing(submodules).Select(HostArgument.Of)], cancellationToken).ConfigureAwait(false)
            ?? throw Unanswered($"whether the submodules of '{root}' are in place");

        return answer.Moved.Count == submodules.Count
            ? answer.Moved
            : throw SyncServe.DifferentBuilds($"{Host} answered {answer.Moved.Count} of the {submodules.Count} submodules placed in '{root}'. The two ends are different builds.");
    }

    /// <inheritdoc/>
    public Task RemoveSubmodulesAsync(string root, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);

        return AskAsync<object>(SyncServe.RemoveSubmodules, root, [.. paths.Select(HostArgument.Of)], cancellationToken);
    }

    /// <inheritdoc/>
    public Task AdmitAsync(string root, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);

        // A plan that names no path - nothing to rename, delete, write or remove - has nothing to admit, and asks no host
        // process for it.
        return paths.Count == 0 ? Task.CompletedTask : AskAsync<object>(SyncServe.Admit, root, [.. paths.Select(HostArgument.Of)], cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<int>> TakenForOneAsync(string root, IReadOnlyList<string> names, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(names);

        var answer = await AskAsync<SyncTakenAnswer>(SyncServe.TakenForOne, root, [.. names.Select(HostArgument.Of)], cancellationToken).ConfigureAwait(false)
            ?? throw Unanswered($"which names the file system of '{root}' takes for one");

        return answer.TakenAs.Count == names.Count
            ? answer.TakenAs
            : throw SyncServe.DifferentBuilds($"{Host} answered {answer.TakenAs.Count} of the {names.Count} names asked after '{root}'. The two ends are different builds.");
    }

    /// <inheritdoc/>
    /// <remarks>
    /// A copy the host answers it left for a marker it could not read is raised as the removal there raised it, in its code
    /// and its words, marked so (<see cref="HarnessException.MarkerUnread"/>): its message names the host, its cause is the
    /// host's words alone. One a run there keeps is raised carrying that (<see cref="HarnessException.KeptBy"/>).
    /// </remarks>
    public async Task<CopyRemoved> RemoveCopyAsync(string root, CancellationToken cancellationToken = default)
        => await AskAsync<SyncRemoveAnswer>(SyncServe.RemoveCopy, root, [], cancellationToken).ConfigureAwait(false) switch
        {
            null => throw Unanswered($"whether it removed '{root}'"),
            { Removal: { } removal } answer => new CopyRemoved(removal, answer.Bytes),
            { Kept: { } kept } => throw kept.Keeps($"{Host}: '{root}' was left whole: {kept.Told()}"),
            var unread => throw new HarnessException(unread.ProblemCode!.Value, $"{Host}: {unread.Problem}")
            {
                Cause = unread.Problem!,
                MarkerUnread = true,
            },
        };

    /// <inheritdoc/>
    public async Task<IReadOnlyList<HostCopyFound>> ListCopiesAsync(string repositoryPath, CancellationToken cancellationToken = default)
        => (await AskAsync<SyncCopiesAnswer>(SyncServe.ListCopies, repositoryPath, [], cancellationToken).ConfigureAwait(false))?.Copies
            ?? throw Unanswered($"which copies it keeps beside '{repositoryPath}'");

    /// <inheritdoc/>
    public async Task<CopyMarkerRead> ReadMarkerAsync(string root, bool weigh = false, CancellationToken cancellationToken = default)
        => await AskAsync<CopyMarkerRead>(SyncServe.ReadMarker, root, weigh ? [SyncServe.Weigh] : [], cancellationToken).ConfigureAwait(false)
            ?? throw Unanswered($"what the marker of '{root}' says");

    /// <inheritdoc/>
    public async Task<WorkersRemoval> RemoveWorkersAsync(string root, bool measureOnly = false, CancellationToken cancellationToken = default)
        => ((await AskAsync<SyncWorkersAnswer>(
                    SyncServe.RemoveWorkers,
                    root,
                    measureOnly ? [SyncServe.MeasureOnly] : [],
                    cancellationToken)
                .ConfigureAwait(false))?.Workers
            ?? throw Unanswered($"which mutation workers in '{root}' it removed")) with { Measured = measureOnly };

    /// <inheritdoc/>
    public async Task<IReadOnlyList<SyncEntry>> ReadHeldAsync(string root, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);

        return (await AskAsync<SyncManifestAnswer>(SyncServe.Held, root, [.. paths.Select(HostArgument.Of)], cancellationToken).ConfigureAwait(false))?.Entries
            ?? throw Unanswered($"with which of the files asked after '{root}' holds");
    }

    /// <inheritdoc/>
    public async Task<SyncManifest> ReadManifestAsync(
        string root,
        IReadOnlyList<string> withheld,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(withheld);

        var answer = await AskAsync<SyncManifestAnswer>(
                SyncServe.Manifest,
                root,
                [.. withheld.Select(HostArgument.Of)],
                cancellationToken)
            .ConfigureAwait(false);

        // An answer that never arrived is refused rather than read as an empty copy. Empty is the
        // most dangerous thing this could return: it disables the deletion bound, which measures
        // against what the copy holds, and it makes a refusal report that taking the directory over
        // would remove nothing — advice somebody acts on, after which the manifest read succeeds and
        // everything the host held goes.
        if (answer is null)
        {
            throw Unanswered($"with what '{root}' holds, so what a sync would delete there is unknown and nothing was changed");
        }

        return new SyncManifest(
            root,
            answer.Entries.ToDictionary(entry => entry.Path, entry => entry, StringComparer.Ordinal))
        {
            Links = answer.Links,
            Hollow = answer.Hollow,
            Withholding = answer.Withholding,
            NamesIgnoreCase = answer.NamesIgnoreCase,
            Repositories = answer.Repositories,
        };
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Its content is encoded into the request as the request is written, and never held here as text. One larger than a
    /// piece is sent a piece to a request (<see cref="SyncPieces.SendAsync"/>): a request is read on the host as one line,
    /// which one string holds, and a file inside one could be no larger than about 767 MiB.
    /// </remarks>
    public Task WriteFileAsync(
        string root,
        string relativePath,
        byte[] contents,
        bool? executable,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(contents);

        return contents.LongLength > PieceBytes
            ? WriteInPiecesAsync(root, relativePath, contents, executable, cancellationToken)
            : AskAsync<object>(SyncServe.Write, root, [.. SyncServe.Carrying(new SyncFileContent(relativePath, contents, executable))], cancellationToken);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// One request, and so one session: the cost of reaching this host is paid once for the batch rather
    /// than once per file. Each crosses as its path, its hash, whether it can be run, then its content, encoded into the request as the request is written:
    /// a batch built as text first - its files' base64, inside its JSON, inside the request's - left a
    /// consumer's first sync of 85 MiB holding 3.2 GiB here. A file larger than a piece is sent on its own, a piece to a
    /// request, after the files before it and before those after it.
    /// </remarks>
    public async Task WriteFilesAsync(
        string root,
        IReadOnlyList<SyncFileContent> files,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(files);

        var batch = new List<SyncFileContent>();

        foreach (var file in files)
        {
            if (file.Contents.LongLength <= PieceBytes)
            {
                batch.Add(file);
                continue;
            }

            await SendBatchAsync().ConfigureAwait(false);
            await WriteInPiecesAsync(root, file.Path, file.Contents, file.Executable, cancellationToken).ConfigureAwait(false);
        }

        await SendBatchAsync().ConfigureAwait(false);

        async Task SendBatchAsync()
        {
            if (batch.Count == 0)
            {
                return;
            }

            await AskAsync<object>(
                    SyncServe.WriteMany,
                    root,
                    [.. batch.SelectMany(SyncServe.Carrying)],
                    cancellationToken)
                .ConfigureAwait(false);

            batch.Clear();
        }
    }

    /// <summary>A file whose bytes are in hand and larger than a piece, sent a piece to a request and put in place once all have arrived.</summary>
    private Task WriteInPiecesAsync(string root, string relativePath, byte[] contents, bool? executable, CancellationToken cancellationToken)
    {
        byte[] Piece(long offset) => contents.AsSpan((int)offset, (int)Math.Min(PieceBytes, contents.LongLength - offset)).ToArray();

        SyncFilePiece Starting() => SyncFilePiece.Starting(new FileContent(contents.LongLength, FileContentHash.Of(contents)), Piece(0));

        return SyncPieces.SendAsync(
            Starting(),
            (offset, _) => Task.FromResult(offset == 0 ? Starting() : SyncFilePiece.Following(contents.LongLength, Piece(offset))),
            (count, _) => Task.FromResult(new PiecesHeld([.. Enumerable.Range(0, count).Select(at => FileContentHash.Of(Piece((long)at * PieceBytes)))])),
            this,
            root,
            relativePath,
            // Bytes in hand do not change while they are sent: a whole that differs from its pieces is a defect here.
            changed: () => new InvalidOperationException($"The bytes of '{relativePath}' in hand changed while they were sent to {Host}."),
            warn: message => _output.Warn(SyncService.CommandName, message),
            executable,
            placing: null,
            cancellationToken);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The piece's content is encoded into the request as the request is written, with the hash taken here of its bytes,
    /// which the host checks them against as they arrive (<see cref="SyncServe.PieceIn"/>), keeping nothing of a piece
    /// that arrived otherwise.
    /// </remarks>
    public Task WritePieceAsync(string root, string relativePath, string content, long offset, ReadOnlyMemory<byte> piece, CancellationToken cancellationToken = default)
        => AskAsync<object>(
            SyncServe.WritePiece,
            root,
            [relativePath, offset.ToString(CultureInfo.InvariantCulture), FileContentHash.Of(piece.Span), HostArgument.Carrying(piece), content],
            cancellationToken);

    /// <inheritdoc/>
    public async Task<PiecesHeld> BeginPiecesAsync(string root, string relativePath, FileContent whole, int pieceBytes, CancellationToken cancellationToken = default)
        => await AskAsync<PiecesHeld>(
                SyncServe.BeginPieces,
                root,
                [relativePath, whole.Length.ToString(CultureInfo.InvariantCulture), whole.Content, pieceBytes.ToString(CultureInfo.InvariantCulture)],
                cancellationToken)
            .ConfigureAwait(false)
            ?? throw Unanswered($"what of '{relativePath}' it holds in '{root}'");

    /// <inheritdoc/>
    public async Task<PiecesHeld> HashPiecesAsync(string root, string relativePath, int pieceBytes, int count, IReadOnlyList<IsolatedPath>? hidden, CancellationToken cancellationToken = default)
        => await AskAsync<PiecesHeld>(
                SyncServe.HashPieces,
                root,
                [
                    relativePath,
                    pieceBytes.ToString(CultureInfo.InvariantCulture),
                    count.ToString(CultureInfo.InvariantCulture),
                    .. (hidden is null ? [] : SyncServe.Hiding(hidden)).Select(HostArgument.Of),
                ],
                cancellationToken)
            .ConfigureAwait(false)
            ?? throw Unanswered($"what the pieces of '{relativePath}' in '{root}' hold");

    /// <inheritdoc/>
    public async Task<PiecesHeld> BeginHistoryAsync(string root, string? submodule, string pack, long bytes, int pieceBytes, CancellationToken cancellationToken = default)
        => await AskAsync<PiecesHeld>(
                SyncServe.BeginHistory,
                root,
                [submodule ?? SyncServe.Nothing, pack, bytes.ToString(CultureInfo.InvariantCulture), pieceBytes.ToString(CultureInfo.InvariantCulture)],
                cancellationToken)
            .ConfigureAwait(false)
            ?? throw Unanswered($"what of the history sent to '{root}' it holds");

    /// <inheritdoc/>
    public async Task<PiecesPlaced> PlacePiecesAsync(string root, string relativePath, FileContent whole, bool? executable, CancellationToken cancellationToken = default)
        => await AskAsync<PiecesPlaced>(
                SyncServe.PlacePieces,
                root,
                [relativePath, whole.Length.ToString(CultureInfo.InvariantCulture), whole.Content, SyncServe.RunsWord(executable)],
                cancellationToken)
            .ConfigureAwait(false)
            ?? throw Unanswered($"whether '{relativePath}' is in place in '{root}'");

    /// <inheritdoc/>
    public Task DropPiecesAsync(string root, string relativePath, CancellationToken cancellationToken = default)
        => AskAsync<object>(SyncServe.DropPieces, root, [relativePath], cancellationToken);

    /// <inheritdoc/>
    /// <remarks>
    /// One request for them all, and so one session, each file's end read as its line arrives: over ssh a file at a time, each
    /// cost a connection and a start of the host's DssHarness.
    /// </remarks>
    public async Task DeleteFilesAsync(string root, IReadOnlyList<string> relativePaths, Action<FileDeletion> answered, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(relativePaths);
        ArgumentNullException.ThrowIfNull(answered);

        if (relativePaths.Count == 0)
        {
            return;
        }

        var told = 0;

        await AskAsync<SyncDeletedAnswer>(
                SyncServe.Delete,
                root,
                [.. relativePaths.Select(HostArgument.Of)],
                cancellationToken,
                each: file =>
                {
                    if (told == relativePaths.Count || !string.Equals(file.Path, relativePaths[told], StringComparison.Ordinal))
                    {
                        throw SyncServe.Unreadable($"'{file.Path}' was answered where "
                            + (told == relativePaths.Count ? "every file asked deleted had been." : $"'{relativePaths[told]}' was next to be deleted."));
                    }

                    told++;
                    answered(new FileDeletion(file.Path, file.Refused is { } refused ? RefusedThere(refused.ExitCode, $"{Host}: {refused.Why}") : null));
                })
            .ConfigureAwait(false);

        if (told < relativePaths.Count)
        {
            throw Unanswered($"whether '{relativePaths[told]}' was deleted from '{root}'");
        }
    }

    /// <inheritdoc/>
    /// <remarks>The host renames every way in one request; each is handed to <paramref name="said"/> once it answers, in order.</remarks>
    public async Task RespellAsync(string root, IReadOnlyList<RespeltDirectory> directories, Action<RespeltDirectory>? said, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(directories);

        if (directories.Count == 0)
        {
            return;
        }

        await AskAsync<object>(SyncServe.Respell, root, [.. SyncServe.Respelling(directories).Select(HostArgument.Of)], cancellationToken).ConfigureAwait(false);

        foreach (var directory in directories)
        {
            said?.Invoke(directory);
        }
    }

    /// <inheritdoc/>
    /// <remarks>The host removes every walk in one request; each directory is handed to <paramref name="answered"/> once it answers, in order.</remarks>
    public async Task<IReadOnlyList<EmptiedDirectory>> RemoveEmptyDirectoriesAsync(
        string root,
        IReadOnlyList<PrunedDirectory> directories,
        Action<EmptiedDirectory>? answered,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(directories);

        if (directories.Count == 0)
        {
            return [];
        }

        var answer = await AskAsync<SyncPruneAnswer>(
                SyncServe.Prune,
                root,
                [.. SyncServe.Pruning(directories).Select(HostArgument.Of)],
                cancellationToken)
            .ConfigureAwait(false);

        // An answer that never arrived is refused rather than read as "nothing was removed": this
        // reports what a sync did to a host, and a report that quietly under-states it is the one
        // thing running the command again cannot put right.
        if (answer is null)
        {
            throw Unanswered($"which directories of '{root}' it removed");
        }

        foreach (var directory in answer.Directories)
        {
            answered?.Invoke(directory);
        }

        return answer.Directories;
    }

    /// <inheritdoc/>
    /// <remarks>The host answers it (<see cref="SyncServe.Mounts"/>), reading its own table as the process serving the copy.</remarks>
    public async Task<SyncMountsAnswer> MountsAsync(string root, CancellationToken cancellationToken = default)
        => await AskAsync<SyncMountsAnswer>(SyncServe.Mounts, root, [], cancellationToken).ConfigureAwait(false)
            ?? throw Unanswered($"what is mounted where '{root}' is read");

    /// <inheritdoc/>
    /// <remarks>
    /// The host answers it (<see cref="SyncServe.Hidden"/>): the places its own isolation hides, and each of
    /// <paramref name="reachable"/> - this machine's, as the host names them where it reaches them.
    /// </remarks>
    public async Task<SyncHiddenAnswer> HiddenAsync(string root, IReadOnlyList<IsolatedPath> reachable, CancellationToken cancellationToken = default)
        => await AskAsync<SyncHiddenAnswer>(SyncServe.Hidden, root, [.. SyncServe.Hiding(reachable).Select(HostArgument.Of)], cancellationToken).ConfigureAwait(false)
            ?? throw Unanswered($"which places no pull out of '{root}' reaches");

    /// <inheritdoc/>
    /// <remarks>
    /// The host reads its own copy (<see cref="SyncServe.Pull"/>), the links along the path followed and none into a place
    /// <paramref name="hidden"/> names - the host's, as it answered them (<see cref="HiddenAsync"/>), handed with each piece -
    /// and the file comes as <see cref="ReadFileAsync"/>'s does.
    /// </remarks>
    public Task<SyncFilePiece> PullFileAsync(string root, string relativePath, long offset, int count, IReadOnlyList<IsolatedPath> hidden, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(hidden);

        return ReadAsync(SyncServe.Pull, root, relativePath, offset, count, cancellationToken, SyncServe.Hiding(hidden));
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Decoded a line at a time as it arrives, into the bytes the answer said the piece holds, so it is never held here as
    /// text, and checked against the hash the host took of it before it is answered.
    /// </remarks>
    public Task<SyncFilePiece> ReadFileAsync(
        string root,
        string relativePath,
        long offset,
        int count,
        CancellationToken cancellationToken = default)
        => ReadAsync(SyncServe.Read, root, relativePath, offset, count, cancellationToken, []);

    /// <inheritdoc/>
    /// <remarks>Each file's bytes are checked against the hash the host took of them, as one asked for alone is (<see cref="ReadAsync"/>).</remarks>
    public async Task<IReadOnlyList<SyncFilePiece>> PullFilesAsync(string root, IReadOnlyList<string> relativePaths, int pieceBytes, IReadOnlyList<IsolatedPath> hidden, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(relativePaths);
        ArgumentNullException.ThrowIfNull(hidden);

        List<string> asked = [.. relativePaths.Take(SyncServe.MostFilesInABatch)];
        var files = new List<(SyncFileAnswer Told, byte[] Bytes)>();
        var filled = 0;
        string? otherwise = null;

        await AskAsync<SyncFileAnswer>(
                SyncServe.PullMany,
                root,
                [
                    pieceBytes.ToString(CultureInfo.InvariantCulture),
                    asked.Count.ToString(CultureInfo.InvariantCulture),
                    .. asked.Select(HostArgument.Of),
                    .. SyncServe.Hiding(hidden).Select(HostArgument.Of),
                ],
                cancellationToken,
                following: (_, line) => filled += SyncServe.ReadContentLine(line, files[^1].Bytes.AsSpan(filled), asked[files.Count - 1]),
                arrived: _ =>
                {
                    Whole();
                    return otherwise;
                },
                each: told =>
                {
                    Whole();

                    if (files.Count == asked.Count)
                    {
                        throw SyncServe.Unreadable("a file was answered where every file asked for had been.");
                    }

                    files.Add((told, new byte[Told(told, 0, pieceBytes)]));
                    filled = 0;
                })
            .ConfigureAwait(false);

        if (files.Count == 0)
        {
            throw Unanswered($"with the content of '{relativePaths[0]}'");
        }

        return [.. files.Select((file, at) => SyncFilePiece.Starting(
            new FileContent(file.Told.Length, file.Told.ContentHash ?? throw NoWholeHash(asked[at], 0)),
            file.Bytes,
            file.Told.Executable))];

        // The last file answered, once another is or the answer ends: every byte of it, as it was read.
        void Whole()
        {
            if (files.Count > 0 && otherwise is null)
            {
                otherwise = Otherwise(asked[files.Count - 1], 0, files[^1].Bytes, filled, files[^1].Told);
            }
        }
    }

    /// <summary>
    /// What of the piece <paramref name="told"/> answered arrived otherwise than it was sent, or <see langword="null"/>. Fewer
    /// bytes than it said is a piece cut short on the way - lines of it lost - and said so rather than as a file that changed.
    /// Checked after against the hash the far side took of what it read, not against what arrived here: a piece whose bytes
    /// changed on the way - as many as it said arrived, not as they were read - can only be caught by a number computed before the
    /// journey. Either arrived otherwise than it was sent: the connection's, never a command's failure.
    /// </summary>
    private string? Otherwise(string relativePath, long offset, byte[] bytes, int filled, SyncFileAnswer told)
        => filled != bytes.Length
            ? $"'{relativePath}' did not arrive whole from {Host}: {filled.ToString(CultureInfo.InvariantCulture)} of the "
                + $"{bytes.Length.ToString(CultureInfo.InvariantCulture)} bytes of its piece at byte {offset.ToString(CultureInfo.InvariantCulture)} did."
            : SyncServe.PieceChanged(relativePath, offset, bytes, told.PieceHash, $"{Host} and here");

    /// <summary>
    /// A piece that starts a file says what all of it holds, which the rest of it is held to; one that does not, never: the one
    /// refusal of either, so every reader of a piece has it.
    /// </summary>
    private HarnessException NoWholeHash(string relativePath, long offset)
        => SyncServe.DifferentBuilds($"{Host} answered with a piece of '{relativePath}' at byte {offset.ToString(CultureInfo.InvariantCulture)} in a shape "
            + "this build cannot read: the hash of the whole file comes with the piece that starts it, and only with that one.");

    /// <summary>
    /// One piece of a file read out of the host's copy by <paramref name="operation"/>, checked against the hash the host took
    /// of it; <paramref name="after"/> what the request carries after the piece asked.
    /// </summary>
    private async Task<SyncFilePiece> ReadAsync(string operation, string root, string relativePath, long offset, int count, CancellationToken cancellationToken, IEnumerable<string> after)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(count);

        byte[]? bytes = null;
        var filled = 0;

        var answer = await AskAsync<SyncFileAnswer>(
                operation,
                root,
                [relativePath, offset.ToString(CultureInfo.InvariantCulture), count.ToString(CultureInfo.InvariantCulture), .. after.Select(HostArgument.Of)],
                cancellationToken,
                following: (told, line) =>
                {
                    bytes ??= new byte[Told(told, offset, count)];
                    filled += SyncServe.ReadContentLine(line, bytes.AsSpan(filled), relativePath);
                },
                arrived: told =>
                {
                    bytes ??= new byte[Told(told, offset, count)];

                    return Otherwise(relativePath, offset, bytes, filled, told);
                })
            .ConfigureAwait(false);

        if (answer is null || bytes is null)
        {
            throw Unanswered($"with the content of '{relativePath}'");
        }

        if ((offset == 0) != (answer.ContentHash is not null))
        {
            throw NoWholeHash(relativePath, offset);
        }

        return answer.ContentHash is { } content
            ? SyncFilePiece.Starting(new FileContent(answer.Length, content), bytes, answer.Executable)
            : SyncFilePiece.Following(answer.Length, bytes);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The host lists its own copy (<see cref="SyncServe.List"/>), the links along the path followed and none into a place
    /// <paramref name="hidden"/> names - the host's, as it answered them (<see cref="HiddenAsync"/>) - where it is given.
    /// </remarks>
    public async Task<SyncDirectoryListing> ListFilesAsync(string root, string relativeDirectory, IReadOnlyList<IsolatedPath>? hidden, CancellationToken cancellationToken = default)
        => await AskAsync<SyncDirectoryListing>(SyncServe.List, root, [relativeDirectory, .. (hidden is null ? [] : SyncServe.Hiding(hidden)).Select(HostArgument.Of)], cancellationToken).ConfigureAwait(false)
            ?? throw Unanswered($"with what '{relativeDirectory}' holds");

    /// <summary>
    /// The end of an operation whose host finished with no answer line of what it asks - a line lost on the way, or an agent
    /// that answers no such operation as this build asks it - by the one rule of an answer lost on the way (<see cref="LostOnTheWay"/>).
    /// The one end of every operation that came to no answer.
    /// </summary>
    /// <param name="what">What was not answered, as it follows "did not answer".</param>
    private HarnessException Unanswered(string what) => LostOnTheWay($"{Host} did not answer {what}.");

    /// <summary>
    /// The end of an operation whose host finished with no answer line of what it asks (<see cref="Unanswered"/>): a host this
    /// build cannot work with (<see cref="HarnessExit.HostUnavailable"/>), whatever the operation, by the one owner of an
    /// answer it cannot read (<see cref="SyncServe.DifferentBuilds"/>) - never the wrapped command failing, which nothing here
    /// ran. A piece whose lines arrived fewer than its answer said, the answer read, arrived otherwise than it was sent
    /// (<see cref="HostOutages.ArrivedOtherwise"/>), the connection's.
    /// </summary>
    /// <param name="said">What was lost, as the refusal says it.</param>
    private static HarnessException LostOnTheWay(string said) => SyncServe.DifferentBuilds(said);

    /// <summary>
    /// How many bytes the piece <paramref name="answer"/> answers holds: as many as its file holds from
    /// <paramref name="offset"/> on, up to the <paramref name="count"/> asked for - a length the answer holds none or more of,
    /// as it is read (<see cref="SyncFileAnswer.Length"/>).
    /// </summary>
    private static int Told(SyncFileAnswer answer, long offset, int count)
        => (int)Math.Clamp(answer.Length - offset, 0, count);

    /// <inheritdoc/>
    public async Task<SyncInspectAnswer> InspectAsync(string root, GitHistoryWanted? wanted = null, CancellationToken cancellationToken = default)
        => await AskAsync<SyncInspectAnswer>(SyncServe.Inspect, root, [.. SyncServe.Asking(wanted).Select(HostArgument.Of)], cancellationToken).ConfigureAwait(false)
            ?? throw Unanswered($"whether '{root}' exists");

    /// <summary>
    /// Runs one sync operation on the host and reads its answer.
    /// </summary>
    /// <remarks>
    /// The exit code is read from the agent's completion line, never from the transport's own: ssh
    /// exits 255, and wsl.exe with codes of its own, when a connection fails, and neither is the
    /// command's result. A line that never arrives means the operation may not have run, or run only
    /// in part, which is exactly what must not be reported as a success.
    /// </remarks>
    /// <param name="operation">The operation.</param>
    /// <param name="root">The copy the operation acts on.</param>
    /// <param name="operands">What the operation takes after the copy's root, each value an argument of its own.</param>
    /// <param name="cancellationToken">Stops the operation here and there.</param>
    /// <param name="following">Given each line the agent writes after its answer, with that answer: a file's content.</param>
    /// <param name="arrived">
    /// Given the answer once the operation finished as it should, and says what of what it carried arrived otherwise than it
    /// was sent - a piece of a file cut short or changed on the way - or <see langword="null"/> where all of it arrived as sent.
    /// </param>
    /// <param name="each">
    /// Given each answer as its line arrives, for an operation that answers of each thing asked on a line of its own; the last
    /// is then the answer returned.
    /// </param>
    /// <exception cref="HarnessException">
    /// What the request carried, or its answer, arrived otherwise than it was sent - answered so by the host's agent
    /// (<see cref="SyncServe.ArrivedOtherwisePrefix"/>), or found so here by <paramref name="arrived"/>: the connection's,
    /// ended as a host lost is, so a stage made again whole tries it again on the schedule
    /// (<see cref="HostOutages.ArrivedOtherwise"/>).
    /// </exception>
    private async Task<T?> AskAsync<T>(
        string operation,
        string root,
        IReadOnlyList<HostArgument> operands,
        CancellationToken cancellationToken,
        Action<T, string>? following = null,
        Func<T, string?>? arrived = null,
        Action<T>? each = null)
        where T : class
    {
        try
        {
            await _oneAtATime.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException stopped)
        {
            // Stopped before its turn: never sent.
            HostOutages.MarkNeverServed(stopped);
            throw;
        }

        try
        {
            return await AskAloneAsync(operation, root, operands, cancellationToken, following, arrived, each).ConfigureAwait(false);
        }
        finally
        {
            _oneAtATime.Release();
        }
    }

    /// <summary>Asks one operation, no other of this transport's under way (<see cref="AskAsync{T}"/>).</summary>
    private async Task<T?> AskAloneAsync<T>(
        string operation,
        string root,
        IReadOnlyList<HostArgument> operands,
        CancellationToken cancellationToken,
        Action<T, string>? following,
        Func<T, string?>? arrived,
        Action<T>? each)
        where T : class
    {
        try
        {
            await SettleAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch (Exception ex)
        {
            // However the wait for an earlier request ended, or a stop that came before this one was sent, it never was.
            HostOutages.MarkNeverServed(ex);
            throw;
        }

        T? answer = null;
        string? arrivedOtherwise = null;

        // One that ended with nothing asked of it lost nothing: the next request opens another.
        if (_connection is { TakesRequests: false })
        {
            await EndConnectionAsync().ConfigureAwait(false);
        }

        var opens = _connection is null;
        var nonce = HostAgentProtocol.NewNonce();

        var request = new HostAgentRequest
        {
            Kind = HostAgentRequestKind.Run,

            // Every operation names the tree it acts on in its own arguments, so the agent starts in the host's home,
            // the one directory that is there whatever the copy's is: a first sync's copy is not there yet, nor - where
            // repositoryPath names directories the host never had - the directory it is to be kept in, which the sync
            // makes with it; and a removal or a listing is asked where those may be gone since. Started anywhere else, the
            // agent refuses a directory that is not there, and the sync fails as a host keeping no copy.
            Directory = HomeDirectory,
            Arguments = [SyncServe.CommandName, operation, SyncServe.OperandsFollow, root, .. operands],

            // The first holds the host awake for every request of the connection.
            KeepAwake = opens ? [.. _keepAwake] : [],
            KeepAwakeEnvironment = opens ? new(_keepAwakeEnvironment) : new(),
            KeepAwakeDirectories = opens ? [.. _keepAwakeDirectories] : [],
            Nonce = nonce,
            Further = true,
        };

        var ask = new HostAgentAsk(
            request,
            output: line =>
            {
                // Answered in place of the answer: what the request carried arrived otherwise than it was sent.
                if (SyncServe.ArrivedOtherwiseIn(line) is { } otherwise)
                {
                    arrivedOtherwise = otherwise;
                    return;
                }

                if (each is not null)
                {
                    if (SyncServe.ReadAnswer<T>(line) is { } one)
                    {
                        answer = one;
                        each(one);
                    }
                    else if (answer is not null)
                    {
                        following?.Invoke(answer, line);
                    }

                    return;
                }

                if (answer is null)
                {
                    answer = SyncServe.ReadAnswer<T>(line);
                    return;
                }

                following?.Invoke(answer, line);
            },

            // ssh writes here too, and names the address it dialled - one the host's name resolved
            // to - rather than the one the configuration declares.
            error: line => _output.RawError(HostProbes.AsConfigured(line, _session.Connection)));

        var connection = _connection ??= new HostAgentConnection(ask, _session.ToolPath, ReachingAsync, cancellationToken);
        ProcessResult? result;

        try
        {
            result = await connection.AskAsync(ask, cancellationToken).ConfigureAwait(false);
            ask.RaiseFailure();
        }
        catch (Exception ex) when (ask.Finished is null)
        {
            // Ended here with no completion line heard - by a stop, by output that could be read no more, by anything else
            // raised, the agent's first line heard or not. As after any end with no report below, its agent may serve it on
            // until it hears this machine has gone - a file it is placing put in place after the stop - so the next request, a
            // clean-up's among them, waits for it to end first, unless it is known never to have been served - ended before ssh
            // or wsl.exe was started, as the runner that starts it marks (HostCommandRunner), or between two tries.
            if (!HostOutages.NeverServed(ex))
            {
                _unsettled = connection.Nonce;
            }

            throw;
        }

        if (result is not null && HostProbes.BeatLost(result) is { } unheard)
        {
            _output.Warn(SyncService.CommandName, $"{Host}: {unheard}");
        }

        if (ask.Finished is not { } exitCode)
        {
            // Not answered, so the connection ended: AskAsync waits for the one or the other.
            var ending = result!;

            // A further request is given to an agent that said it started: whether it read it is untold, so it may have been served.
            var start = opens ? ask.Lines.Start : connection.Start;
            var said = $"{Host}: {HostProbes.NeverFinished($"'{operation}'", ending, _session.Connection)}";

            var end = HostOutages.NoReport(ending, start, _session.Connection);

            var neverServed = HostOutages.NeverServed(ending, start, _session.Connection);

            // No completion line was heard, whatever the end is called - a host lost over ssh, or an end over WSL that no
            // waiting changes: the agent may serve it on until it hears this machine has gone, so the next request waits for it
            // to end first. One known never to have been served runs nothing there, nor does one whose agent said it failed as
            // a defect: that agent has ended, and a wait made of the same build would meet its defect.
            if (!neverServed && !HostOutages.EndedAsADefect(ending, start, _session.Connection))
            {
                _unsettled = connection.Nonce;
            }

            var ended = HostOutages.Unreported(said, nonce, end);

            if (neverServed)
            {
                HostOutages.MarkNeverServed(ended);
            }

            throw ended;
        }

        if (exitCode != HarnessExit.Success)
        {
            // From the agent's own output on, without the protocol's own lines - the completion line, which carries the
            // nonce and the code said here already, and a note's (HostAgentProtocol.Said) - and under the name the
            // configuration declares, as every other reason built here is: the whole capture holds whatever reached it
            // ahead of the agent (see HostAgentProtocol.StartedLine), and ssh names the address it dialled, one the host's
            // name resolved to.
            throw RefusedThere(
                exitCode,
                $"{Host}: '{operation}' exited {exitCode}"
                + HostProbes.Detail(HostProbes.AsConfigured(HostAgentProtocol.Said(result?.StandardError ?? ask.Said, nonce), _session.Connection)));
        }

        if (arrivedOtherwise is { } atTheHost)
        {
            throw HostOutages.ArrivedOtherwise($"{Host}: {atTheHost}", nonce, _session.Connection);
        }

        return answer is not null && arrived?.Invoke(answer) is { } here
            ? throw HostOutages.ArrivedOtherwise(here, nonce, _session.Connection)
            : answer;
    }

    /// <summary>What the host answered instead of doing what it was asked - the whole request, or one file of it - ending in <paramref name="exitCode"/>.</summary>
    private static HarnessException RefusedThere(int exitCode, string said) => new(exitCode, said)
    {
        // Of what the agent serves, its copy alone answers this code: a file there that could not be read, one that
        // could not be written into it, and one that could not be removed from it (SyncRefusals.Unread,
        // SyncRefusals.Unwritten, SyncRefusals.Unremoved) - said there of the copy, it is said here as the same
        // refusal - and a child of its whose output could be read no more, which ends
        // its command as the machine's failure (KnownCauses.Meaning): a host's 3 as a leg's command reads one
        // (LegExit.UnmeasuredAtAHost) - and so a 16, a file the agent itself met that the disk or the system refused.
        Unmeasured = LegExit.UnmeasuredAtAHost(exitCode),

        // The host's own code, a defect's (70) among them: that host's end, never this process's defect.
        AnsweredByAHost = true,
    };

    /// <summary>
    /// Runs <paramref name="command"/> on the host once - and again for the host's wake window where it never reached a host
    /// that may be asleep (<see cref="SshWakeWindow.ReachingAsync"/>) - saying what its end could not reach or end. What ends
    /// it between two tries, each before it known never to have been served, is marked never served
    /// (<see cref="HostOutages.MarkNeverServed"/>): a stop in the window's wait ended a request no host was given.
    /// </summary>
    private async Task<ProcessResult> ReachingAsync(HostCommand command, Func<bool> reached, CancellationToken cancellationToken)
    {
        // Whether the last try may have been served: one under way, or one that ended otherwise than known never to have
        // been. The one before it never was: the window makes no other again.
        var maybeServed = false;

        async Task<ProcessResult> ConnectAsync(CancellationToken token)
        {
            maybeServed = true;

            var result = await _hostCommands
                .RunAsync(_session.Connection, command, token)
                .SayingUnreached($"{Host}", line => _output.Warn(SyncService.CommandName, line))
                .ConfigureAwait(false);

            // Whether the agent's started line came is all of its start the rule reads.
            maybeServed = !HostOutages.NeverServed(result, reached() ? HostAgentStart.Heard : HostAgentStart.Unheard, _session.Connection);

            return result;
        }

        try
        {
            return await (_wakeWindow is null
                    ? ConnectAsync(cancellationToken)
                    : _wakeWindow.ReachingAsync(_session.Connection, ConnectAsync, reached, cancellationToken))
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            if (!maybeServed)
            {
                HostOutages.MarkNeverServed(ex);
            }

            throw;
        }
    }

    /// <summary>
    /// Waits, where a request its host may have served ended unheard, or a stop ended one (<see cref="_unsettled"/>), until the host says
    /// nothing of it runs: asked to take it up (<see cref="HostAgentRequestKind.Resume"/>), the host answers it gone once
    /// the agent that served it has ended (<see cref="HostHeldRuns"/>) - which it does once it hears its asker's input end,
    /// or its beat stop. The host's waits are shown as they are said.
    /// </summary>
    /// <exception cref="HarnessException">
    /// The wait came to no report, unavailable, carrying how it ended as the request's own end did
    /// (<see cref="HostOutages.Unreported"/>): the host lost again - the request still to be settled - or an end no waiting
    /// changes.
    /// </exception>
    private async Task SettleAsync(CancellationToken cancellationToken)
    {
        if (_unsettled is not { } nonce)
        {
            return;
        }

        var opening = new HostRelayOpening(nonce);
        var request = new HostAgentRequest { Kind = HostAgentRequestKind.Resume, ResumeOf = nonce };

        var result = await ReachingAsync(
                new HostCommand
                {
                    Program = _session.ToolPath,
                    Arguments = [HostAgentProtocol.CommandName],
                    StandardInput = HostAgentProtocol.Input(request),
                    HoldStandardInputOpen = true,

                    // Written as the request says: the agent that answers it hears this machine there by it while it waits.
                    StandardInputBeat = HostAgentProtocol.BeatOf(request),
                    ErrorKept = StreamKept.Tail,
                    OnOutputLine = line => _ = opening.Output(line),
                    OnErrorLine = line =>
                    {
                        // What it waits for - the agent of the request lost - or why it refused.
                        if (opening.Error(line) is HostRelayError.Agents)
                        {
                            _output.RawError(HostProbes.AsConfigured(line, _session.Connection));
                        }
                    },
                },
                () => opening.Reached,
                cancellationToken)
            .ConfigureAwait(false);

        // Whatever the host found - gone, the host restarted meanwhile - nothing of the request runs there now.
        if (opening.Found is not null)
        {
            _unsettled = null;
            return;
        }

        var said = $"{Host}: {HostProbes.NeverFinished("the wait for the request lost or stopped before to end there", result, _session.Connection)}";

        throw HostOutages.Unreported(said, nonce, HostOutages.NoReport(result, opening.Start, _session.Connection));
    }

    /// <summary>
    /// Ends the connection this transport's requests were asked over: its agent on the host has ended once this returns. A
    /// request asked after it opens another.
    /// </summary>
    public ValueTask DisposeAsync() => EndConnectionAsync();

    private async ValueTask EndConnectionAsync()
    {
        if (_connection is not { } connection)
        {
            return;
        }

        _connection = null;
        await connection.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>The home directory, as the agent is asked to start in it.</summary>
    private const string HomeDirectory = "~";
}
