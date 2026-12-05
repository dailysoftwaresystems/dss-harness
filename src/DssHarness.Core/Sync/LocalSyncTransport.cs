using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Sync;

/// <summary>
/// A sync into a directory on the machine running the harness. Also what a host runs on its own
/// side, so one implementation serves every transport and none of them can drift.
/// </summary>
public sealed class LocalSyncTransport(
    IFileSystem fileSystem,
    IManifestBuilder manifestBuilder,
    IGitClient gitClient,
    IHostPlatform platform,
    ICopyClaims claims) : ISyncTransport
{
    /// <summary>
    /// The file recording that the harness made this copy, inside the copy's own harness directory,
    /// which is withheld from transfer and so can never be overwritten by the source.
    /// </summary>
    public const string MarkerFileName = HarnessLayout.SyncedCopyMarkerName;

    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IManifestBuilder _manifestBuilder = manifestBuilder;
    private readonly IGitClient _gitClient = gitClient;

    /// <summary>
    /// Which run is using a copy kept in a tree, asked before a mutation worker is removed, and what a worker is
    /// named. Never optional: a transport built without it would remove a worker from under the sweep mutating it.
    /// </summary>
    private readonly ICopyClaims _claims = claims ?? throw new ArgumentNullException(nameof(claims));
    private readonly IHostPlatform _platform = platform;

    /// <inheritdoc/>
    public HostId Host { get; } = HostId.Local;

    /// <inheritdoc/>
    /// <remarks>
    /// As large as a batch of files may be (<see cref="SyncServe.LargestBatch"/>): what this machine holds of a file at once
    /// as it reads or writes one a piece at a time, and what a host serving its own copy is asked a piece at a time of.
    /// </remarks>
    public int PieceBytes => (int)SyncServe.LargestBatch;

    /// <summary>
    /// Where the pieces of a file on its way into a copy are kept until the whole of it has arrived, relative to the copy's
    /// root: in its own harness directory, which no sync carries or deletes (<see cref="HarnessDirectorySync.Withholds"/>),
    /// a directory for each file, named by the hash of its path.
    /// </summary>
    public const string PiecesDirectory = HarnessLayout.SyncPiecesDirectoryRelative;

    /// <inheritdoc/>
    public Task<bool> RootExistsAsync(string root, CancellationToken cancellationToken = default)
        => Task.FromResult(_fileSystem.DirectoryExists(Home(root)));

    /// <inheritdoc/>
    public Task CreateRootAsync(string root, CopyMark mark = CopyMark.Complete, CancellationToken cancellationToken = default)
        => MarkAsync(root, mark, reading: null, tree: null);

    /// <inheritdoc/>
    public Task MarkFinishedAsync(string root, CopyReading reading, string? tree, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reading);

        return MarkAsync(root, CopyMark.Complete, reading, tree);
    }

    /// <summary>
    /// Creates the copy's root where it is not there and writes its marker: <paramref name="mark"/>, holding
    /// <paramref name="reading"/> where it is given - and no reading where it is not, since a copy a sync began writing,
    /// or marked without saying, holds no reading anybody can name - and the tree it is of: the one a finished sync names
    /// (<paramref name="tree"/>, none where the build asking sends none), and otherwise the one the marker named before,
    /// since a copy whose sync has begun is of the tree it was last made from until that sync finishes.
    /// </summary>
    private Task MarkAsync(string root, CopyMark mark, CopyReading? reading, string? tree)
    {
        // None is not a mark a copy can carry: it says there is no marker at all, and encoding it
        // would write one claiming the copy was both taken over and finished — the most permissive
        // thing this file can say, and the one nobody asked for. Checked before anything is created,
        // so a caller that gets this wrong leaves nothing behind.
        if (mark is not (CopyMark.Complete or CopyMark.AdoptionStopped or CopyMark.Unfinished))
        {
            throw new ArgumentOutOfRangeException(
                nameof(mark),
                mark,
                "A copy is marked complete, as a takeover that has begun, or as a sync that has begun, never as unmarked.");
        }

        // A file where the directory should be is named rather than worked around. Creating the
        // copy somewhere else would leave a leg reporting on a tree nobody can find.
        if (_fileSystem.FileExists(Home(root)))
        {
            throw new HarnessException(
                HarnessExit.Refused,
                $"'{root}' exists and is a file, so the repository copy cannot be created there.");
        }

        try
        {
            _fileSystem.CreateDirectory(Home(root));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new HarnessException(
                HarnessExit.Refused,
                $"'{root}' could not be created: {ex.Message}");
        }

        // Read whenever a marker is written over one - a takeover begun or finished, a sync begun or finished - so that
        // rewriting it never erases how the copy came to be: when it was made, by which machine, and whether somebody's
        // directory was taken over to make it. A marker that cannot be read refuses, as it would anywhere: answering
        // 'not taken over' would write one indistinguishable from a copy made in an empty directory.
        var before = Marker(root);

        try
        {
            JsonStateFile.Write(
                _fileSystem,
                MarkerPath(root),
                new SyncedCopyMarker(
                    before?.CreatedUtc ?? DateTimeOffset.UtcNow.ToString("O"),
                    before?.CreatedBy ?? Environment.MachineName,
                    Adopted: mark == CopyMark.AdoptionStopped || before is { Adopted: true },
                    Completed: mark != CopyMark.AdoptionStopped,
                    Unfinished: mark == CopyMark.Unfinished,
                    ReadBy: reading?.ReadBy,
                    Commit: reading?.Commit,
                    UncommittedChanges: reading?.UncommittedChanges,
                    Tree: reading is null ? before?.Tree : tree),
                MarkerOptions);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Named, as a file a sync writes is: raised raw, a full disk on a host arrived as a defect in this tool.
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"'{MarkerPath(root)}', which records how '{root}' came to be and whether its last sync finished, could not "
                + $"be written: {ex.Message}",
                ex);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public async Task<SyncInspectAnswer> InspectAsync(string root, GitHistoryWanted? wanted = null, CancellationToken cancellationToken = default)
    {
        var exists = await RootExistsAsync(root, cancellationToken).ConfigureAwait(false);
        var marker = Marker(root);

        return new(
            exists,
            MarkOf(marker),
            exists ? await ConfigurationInAsync(root, cancellationToken).ConfigureAwait(false) : null)
        {
            // Only where a sync that finished recorded one: a copy marked otherwise holds no reading anybody can name.
            Reading = marker is { UncommittedChanges: { } changes } && MarkOf(marker) == CopyMark.Complete
                ? new CopyReading(marker.ReadBy, marker.Commit, changes)
                : null,

            // Of its own repository alone: inside another's work tree, git answers for that one, which is not the copy's.
            Repository = exists && await IsItsOwnRepositoryAsync(root, cancellationToken).ConfigureAwait(false)
                ? await _gitClient.ReadHistoryAsync(Home(root), wanted, cancellationToken).ConfigureAwait(false)
                : null,
        };
    }

    /// <summary>
    /// Whether <paramref name="root"/> is the top of a git repository of its own, as a copy a sync made or a clone it
    /// took over is. Inside another repository's work tree is not that: git would find that repository from the copy,
    /// and everything the harness there asks of git - the files it tracks, its index, its HEAD - would be answered by,
    /// and written to, a repository that is not the copy's.
    /// </summary>
    private async Task<bool> IsItsOwnRepositoryAsync(string root, CancellationToken cancellationToken)
        => await _gitClient.GetLocationAsync(Home(root), cancellationToken).ConfigureAwait(false) is { Prefix.Length: 0 };

    /// <summary>
    /// What the configuration the copy at <paramref name="root"/> holds, by content; <see langword="null"/> where it holds
    /// none, or one that cannot be read, which a sync reads as one its own differs from.
    /// </summary>
    private async Task<string?> ConfigurationInAsync(string root, CancellationToken cancellationToken)
    {
        var path = Path.Combine(Home(root), HarnessLayout.DirectoryName, HarnessLayout.ConfigFileName);

        try
        {
            return _fileSystem.FileExists(path)
                ? (await FileContentHash.OfAsync(_fileSystem, path, cancellationToken).ConfigureAwait(false)).Content
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <inheritdoc/>
    public Task<CopyMark> ReadMarkAsync(string root, CancellationToken cancellationToken = default)
        => Task.FromResult(MarkOf(Marker(root)));

    /// <summary>What <paramref name="marker"/> says of how the copy came to be, and whether its last sync finished.</summary>
    private static CopyMark MarkOf(SyncedCopyMarker? marker) => marker switch
    {
        // An unfinished takeover is told apart from a finished copy, because only one of them
        // still needs somebody to say go ahead; and a copy whose sync has not finished from both,
        // because it is this tool's own and the next sync puts it right.
        null => CopyMark.None,
        { Adopted: true, Completed: false } => CopyMark.AdoptionStopped,
        { Unfinished: true } => CopyMark.Unfinished,
        _ => CopyMark.Complete,
    };

    /// <inheritdoc/>
    public async Task InitialiseRepositoryAsync(string root, string? objectFormat = null, CancellationToken cancellationToken = default)
    {
        if (await IsItsOwnRepositoryAsync(root, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        var result = await InitAsync(root, objectFormat, cancellationToken).ConfigureAwait(false);

        // A git that does not know the option knows one way to name objects, and it is this one: asked again without.
        if (!result.Succeeded && objectFormat == GitHistoryWanted.DefaultObjectFormat)
        {
            result = await InitAsync(root, null, cancellationToken).ConfigureAwait(false);
        }

        if (!result.Succeeded)
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"'{root}' could not be made a git repository, which the harness there needs to find "
                + $"anything: {result.FailureMessage}");
        }
    }

    /// <summary>
    /// Makes <paramref name="root"/> a git repository naming its objects by <paramref name="objectFormat"/>, where one
    /// is given: said always, since a host's own configuration may choose another, and a repository naming them
    /// another way than the tree's can hold no commit of that tree's.
    /// </summary>
    private Task<GitCommandResult> InitAsync(string root, string? objectFormat, CancellationToken cancellationToken)
        => _gitClient.RunAsync(
            Home(root),
            objectFormat is null ? ["init", "--quiet", "."] : ["init", "--quiet", $"--object-format={objectFormat}", "."],
            cancellationToken: cancellationToken);

    /// <inheritdoc/>
    public Task SendHistoryAsync(string root, string pack, long offset, byte[] piece, CancellationToken cancellationToken = default)
        => _gitClient.ReceiveHistoryAsync(Home(root), pack, offset, piece, cancellationToken);

    /// <inheritdoc/>
    public Task<GitHeadMoved> TakeHistoryAsync(string root, GitHistoryTaken taken, CancellationToken cancellationToken = default)
        => _gitClient.TakeHistoryAsync(Home(root), taken, cancellationToken);

    /// <inheritdoc/>
    public Task IndexAsync(string root, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);

        return _gitClient.IndexExactlyAsync(Home(root), paths, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<SyncManifest> ReadManifestAsync(
        string root,
        IReadOnlyList<string> withheld,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(withheld);

        var policy = new PathSet(withheld);

        return _manifestBuilder.BuildAsync(Home(root), policy.Contains, cancellationToken: cancellationToken);
    }

    /// <inheritdoc/>
    public async Task WriteFileAsync(
        string root,
        string relativePath,
        byte[] contents,
        CancellationToken cancellationToken = default)
    {
        var path = Resolve(root, relativePath);

        try
        {
            // Never through a link the copy holds on the way to it (UnfollowedFiles): a copy is a place a leg's work
            // writes, and a link put there would have this write land wherever it leads.
            await UnfollowedFiles.WriteAsync(_fileSystem, Home(root), path, contents, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Named here rather than in the loop that drives the sync, because for every host but
            // this one the write happens on the far side and only the far side's message comes
            // back. Unnamed, the reader gets an exception from somewhere inside a write with
            // neither the path nor what was being written to it.
            //
            // The likeliest cause is offered as a possibility, not asserted: the two halves of it
            // arrive as different exceptions — a file where this tree has a directory fails the
            // directory's creation, a directory where it has a file fails the replace — and a full
            // disk, a read-only mount and a file another process holds open all arrive as one of
            // the same two types. Asserting would send the reader looking for a collision that is
            // not there while the disk stays full.
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"'{relativePath}' could not be written to '{root}': {ex.Message} If something along "
                + "that path is there as the other kind of thing — a file where this tree has a "
                + "directory, or a directory where it has a file — remove it there and sync again.",
                ex);
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Written one after another. Nothing here opens a session, so a batch costs exactly what the files
    /// cost; it exists so that the far side of a connection is asked once rather than once per file, and
    /// this side answers the same question the same way.
    /// </remarks>
    public async Task WriteFilesAsync(
        string root,
        IReadOnlyList<SyncFileContent> files,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(files);

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await WriteFileAsync(root, file.Path, file.Contents, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Each piece is a file of its own in the file's directory of pieces, named by where it ends, written whole and at once as
    /// every write into a copy is (<see cref="HeldDirectory.Write"/>): never through a link, and never part written, so a
    /// piece is all there or not there at all, however its writing stopped. A piece follows what arrived where the one
    /// before it ends where it starts, which one look at that name tells, however many pieces arrived before.
    /// </remarks>
    public Task WritePieceAsync(string root, string relativePath, long offset, ReadOnlyMemory<byte> piece, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        cancellationToken.ThrowIfCancellationRequested();

        Resolve(root, relativePath);

        // Named by where it ends, a piece of nothing would take the name of the one before it, and stand for it.
        if (piece.IsEmpty)
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                $"A piece of '{relativePath}' sent to '{root}' holds nothing, and every piece of a file holds some of it. The two ends are different builds.");
        }

        try
        {
            // The root made first where it is not there, as every write into a copy makes it (UnfollowedFiles): a pull's
            // landing, before its first file, is a root that is not there yet.
            _fileSystem.CreateDirectory(Home(root));

            using var pieces = _fileSystem.Hold(Home(root), PiecesOf(root, relativePath), make: true);

            // The first begins the file again: whatever an earlier carrying of it left aside is no part of this one.
            if (offset == 0)
            {
                pieces.Empty();
            }
            else if (pieces.KindOf(PieceName(offset)) != PathKind.File)
            {
                // Refused rather than kept where it landed: a file with a piece lost, or one out of its turn, is no file
                // anybody sent.
                throw new HarnessException(
                    HarnessExit.CommandFailed,
                    $"A piece of '{relativePath}' sent to '{root}' did not follow what arrived before it: it starts at byte "
                    + $"{offset.ToString(CultureInfo.InvariantCulture)}, and {ReportText.Counted(Arrived(root, relativePath, pieces).Bytes, "byte")} "
                    + "had arrived. Nothing of it was kept.");
            }

            pieces.Write(PieceName(offset + piece.Length), stream => stream.Write(piece.Span));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"A piece of '{relativePath}' could not be kept in '{root}' until the rest of it arrives: {ex.Message.TrimEnd('.')}.",
                ex);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Written as every file of a copy is, whole and at once (<see cref="UnfollowedFiles"/>): the pieces copied in order into
    /// a file made new beside it, which is read back and hashed before it is renamed over what was there, so the file at its
    /// path is either what was sent or what it was before - never part of either. The pieces go once it is placed; where it
    /// is not, the carrying that sent them removes them (<see cref="DropPiecesAsync"/>).
    /// </remarks>
    public Task PlacePiecesAsync(string root, string relativePath, FileContent whole, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var path = Resolve(root, relativePath);

        try
        {
            HeldDirectory? pieces;

            try
            {
                pieces = _fileSystem.Hold(Home(root), PiecesOf(root, relativePath), make: false);
            }
            catch (DirectoryNotFoundException)
            {
                pieces = null;
            }

            using (pieces)
            {
                var arrived = pieces is null ? (Names: [], Bytes: 0L) : Arrived(root, relativePath, pieces);

                if (pieces is null || arrived.Bytes != whole.Length)
                {
                    throw new HarnessException(
                        HarnessExit.CommandFailed,
                        $"'{relativePath}' did not arrive whole in '{root}': {ReportText.Counted(arrived.Bytes, "byte")} of its "
                        + $"{whole.Length.ToString(CultureInfo.InvariantCulture)} did. Nothing was put in its place.");
                }

                UnfollowedFiles.Written(
                    _fileSystem,
                    Home(root),
                    path,
                    write: stream =>
                    {
                        foreach (var name in arrived.Names)
                        {
                            using var read = pieces.OpenRead(name);
                            read.CopyTo(stream);
                        }
                    },
                    mode: null,
                    check: back =>
                    {
                        var landed = new FileContent(back.Length, FileContentHash.Of(sink => back.CopyTo(sink)));

                        if (landed != whole)
                        {
                            throw new HarnessException(
                                HarnessExit.CommandFailed,
                                $"'{relativePath}' did not arrive in '{root}' as it was read: it was read as {whole.Content}, "
                                + $"{ReportText.Counted(whole.Length, "byte")}, and its pieces hold {landed.Content}, "
                                + $"{ReportText.Counted(landed.Length, "byte")}. Nothing was put in its place.");
                        }
                    });
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Named, with the likeliest cause offered as a possibility, as a whole file's write is (WriteFileAsync).
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"'{relativePath}' could not be put in place in '{root}' from its pieces: {ex.Message.TrimEnd('.')}. If something "
                + "along that path is there as the other kind of thing - a file where this tree has a directory, or a directory "
                + "where it has a file - remove it there and sync again.",
                ex);
        }

        try
        {
            RemovePieces(root, relativePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"'{relativePath}' was put in place in '{root}', and the pieces it was made from could not be removed: {ex.Message.TrimEnd('.')}.",
                ex);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task DropPiecesAsync(string root, string relativePath, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        Resolve(root, relativePath);

        try
        {
            RemovePieces(root, relativePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"The pieces of '{relativePath}' kept in '{root}' could not be removed: {ex.Message.TrimEnd('.')}.",
                ex);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// The directory the pieces of <paramref name="relativePath"/> on its way into the copy at <paramref name="root"/> are
    /// kept in: named by the hash of the path as a sync spells it, so every path has a name of one length and any spelling.
    /// </summary>
    private static string PiecesOf(string root, string relativePath)
        => Path.Combine(
            Home(root),
            PiecesDirectory.Replace('/', Path.DirectorySeparatorChar),
            FileContentHash.Of(System.Text.Encoding.UTF8.GetBytes(relativePath.Replace('\\', '/'))));

    /// <summary>A piece's name: where it ends, in digits enough for any length, so the pieces sort in the order they follow.</summary>
    private static string PieceName(long end) => end.ToString("D19", CultureInfo.InvariantCulture);

    /// <summary>
    /// The pieces of <paramref name="relativePath"/> kept in <paramref name="pieces"/>, in the order they follow, and how many
    /// bytes of the file they hold from its start: each must hold exactly the bytes between the end of the one before it and
    /// its own, or they are no file sent.
    /// </summary>
    /// <exception cref="HarnessException">One is named as no piece is, or does not hold what its name says.</exception>
    /// <remarks>
    /// A name the system gives as bytes that are no UTF-8 is no piece's - each is named by its digits - and is never asked
    /// for by what it reads as, which names another entry or none: said by its bytes (<see cref="HeldName.Said"/>) and
    /// refused before any piece is opened. A name is read as a piece's before what it names is opened.
    /// </remarks>
    private static (IReadOnlyList<string> Names, long Bytes) Arrived(string root, string relativePath, HeldDirectory pieces)
    {
        var entries = pieces.Entries();

        if (entries.FirstOrDefault(entry => !entry.Told) is { } untold)
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"What is kept of '{relativePath}' in '{root}' until the rest of it arrives is no file sent: '{untold.Said}' is named "
                + "as no piece is. Send it again from its start.");
        }

        var names = entries.Select(entry => entry.Name).Order(StringComparer.Ordinal).ToList();
        var bytes = 0L;

        foreach (var name in names)
        {
            if (!long.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out var end) || end <= bytes)
            {
                throw NotFollowing(name);
            }

            using (var read = pieces.OpenRead(name))
            {
                if (read.Length != end - bytes)
                {
                    throw NotFollowing(name);
                }
            }

            bytes = end;
        }

        return (names, bytes);

        HarnessException NotFollowing(string name) => new(
            HarnessExit.CommandFailed,
            $"What is kept of '{relativePath}' in '{root}' until the rest of it arrives is no file sent: '{name}' does not "
            + $"follow the {ReportText.Counted(bytes, "byte")} before it. Send it again from its start.");
    }

    /// <summary>
    /// Removes the pieces of <paramref name="relativePath"/> kept for the copy at <paramref name="root"/>, and the directories
    /// they are kept in where nothing else is left in them - the copy's harness directory among them, which a plain
    /// directory synced holds only for this; nothing where none are kept.
    /// </summary>
    private void RemovePieces(string root, string relativePath)
    {
        var home = Home(root);
        var kept = PiecesOf(root, relativePath);
        var all = Path.GetDirectoryName(kept)!;

        UnfollowedFiles.DeleteDirectory(_fileSystem, home, kept);

        if (RemovedIfEmpty(all))
        {
            RemovedIfEmpty(Path.GetDirectoryName(all)!);
        }

        // Whether nothing is left at the directory: it held nothing and was removed, or was not there.
        bool RemovedIfEmpty(string directory)
        {
            if (!_fileSystem.DirectoryExists(directory))
            {
                return true;
            }

            using var above = _fileSystem.Hold(home, Path.GetDirectoryName(directory)!, make: false);

            return above.RemoveIfEmpty(Path.GetFileName(directory));
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Told apart by the copy's marker, which a copy the harness made or took over carries, and the marker goes
    /// last. A removal that stops part way - a file held open, an interruption - then leaves a directory still
    /// marked as the harness's, which asking again finishes; removed in whatever order the disk lists it, it could
    /// leave the rest of the copy unmarked, which the next request would have to leave where it is as somebody's.
    /// The one thing that can outlast the marker is a directory holding nothing at all, the root among them, when
    /// its last removal fails - a process whose working directory it is holds it on Windows - and a directory that
    /// holds no file and no link is removed whatever marks it, as there is nothing in it anybody could lose.
    /// </remarks>
    public Task<CopyRemoval> RemoveCopyAsync(string root, CancellationToken cancellationToken = default)
    {
        var home = Home(root);

        if (!_fileSystem.DirectoryExists(home))
        {
            return Task.FromResult(CopyRemoval.Absent);
        }

        var removal = Marker(root) switch
        {
            null when HoldsNothing(home) => CopyRemoval.Removed,
            null => CopyRemoval.NotACopy,
            { Adopted: true } => CopyRemoval.Adopted,
            _ => CopyRemoval.Removed,
        };

        if (removal == CopyRemoval.Removed)
        {
            try
            {
                // Each entry told by its name alone. A listing spells what it holds as the root was spelt, which is
                // how the host's configuration gives it - 'C:/src/repo', say - where a path built from the root is
                // spelt as this machine spells one, and the two would never be found equal.
                RemoveAllBut(home, HarnessLayout.DirectoryName, cancellationToken);
                RemoveAllBut(Path.Combine(home, HarnessLayout.DirectoryName), MarkerFileName, cancellationToken);
                _fileSystem.DeleteDirectory(home);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Named here, as a write's failure is, because for every host but this one the removal happens on the
                // far side and only this message comes back.
                throw new HarnessException(
                    HarnessExit.CommandFailed,
                    $"'{root}' could not be removed whole: {ex.Message} Its marker goes last, so what is left of it is "
                    + "still marked as the harness's copy, or holds nothing at all, and asking again removes it once "
                    + "nothing holds it.",
                    ex);
            }
        }

        return Task.FromResult(removal);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Told by name, as a sync names them: what follows the main copy's own directory name and
    /// <see cref="HostCopies.WorktreeSuffix"/>. Each is weighed by its files, a link counted as itself and none
    /// walked, and a marker that cannot be read is said as that copy's, rather than ending the listing.
    /// </remarks>
    public Task<IReadOnlyList<HostCopyFound>> ListCopiesAsync(string repositoryPath, CancellationToken cancellationToken = default)
        => ListCopiesAsync(repositoryPath, HostCopies.WorktreeSuffix, HostCopies.IsCopyName, cancellationToken);

    /// <summary>
    /// The copies of <paramref name="family"/> kept beside <paramref name="root"/> whose names <paramref name="named"/>
    /// takes - each directory named <c>&lt;root&gt;&lt;family&gt;&lt;name&gt;</c> - as
    /// <see cref="ListCopiesAsync(string, CancellationToken)"/> lists a host's worktree copies, which are such a family:
    /// told by name, each weighed by its files, in the order of their names. A directory under any other name is none of
    /// the family's, and is not weighed; none is listed where the directory they would be kept in is not there.
    /// </summary>
    /// <param name="root">What the copies are kept beside: the main copy.</param>
    /// <param name="family">The family's suffix: <see cref="HostCopies.WorktreeSuffix"/>.</param>
    /// <param name="named">Whether what follows the suffix in a directory's name is the name of a copy to list.</param>
    /// <param name="cancellationToken">Stops the listing between copies.</param>
    public Task<IReadOnlyList<HostCopyFound>> ListCopiesAsync(string root, string family, Func<string, bool> named, CancellationToken cancellationToken = default)
        => Task.FromResult(Weighed(CopiesBeside(root, family, named), cancellationToken));

    /// <summary>
    /// The copies kept in the slot <paramref name="slot"/> of the tree at <paramref name="tree"/> whose names
    /// <paramref name="named"/> takes - each directory <c>&lt;tree&gt;/&lt;slot&gt;/&lt;name&gt;</c> - told by name, each
    /// weighed by its files, in the order of their names. None where the tree keeps no such slot.
    /// </summary>
    /// <param name="tree">The tree the copies are of, as the configuration spells it.</param>
    /// <param name="slot">The slot: <see cref="HarnessLayout.MutationsDirectoryName"/>.</param>
    /// <param name="named">Whether a directory's name in the slot is the name of a copy to list.</param>
    /// <param name="cancellationToken">Stops the listing between copies.</param>
    public Task<IReadOnlyList<HostCopyFound>> ListInSlotAsync(string tree, string slot, Func<string, bool> named, CancellationToken cancellationToken = default)
        => Task.FromResult(Weighed(CopiesInSlot(tree, slot, named), cancellationToken));

    /// <summary>Each of <paramref name="copies"/>, weighed, with what its marker says.</summary>
    private IReadOnlyList<HostCopyFound> Weighed(IReadOnlyList<(string Name, string Path, string Directory)> copies, CancellationToken cancellationToken)
    {
        var found = new List<HostCopyFound>();

        foreach (var copy in copies)
        {
            cancellationToken.ThrowIfCancellationRequested();

            found.Add(Found(copy.Name, copy.Path, copy.Directory));
        }

        return found;
    }

    /// <summary>
    /// The copies of <paramref name="family"/> kept beside <paramref name="root"/> whose names <paramref name="named"/>
    /// takes, in the order of their names, as <see cref="ListCopiesAsync(string, string, Func{string, bool}, CancellationToken)"/>
    /// finds them - but none weighed: only where each is, which costs one look at the directory they are kept in.
    /// </summary>
    /// <param name="root">What the copies are kept beside, as the configuration spells it.</param>
    /// <param name="family">The family's suffix.</param>
    /// <param name="named">Whether what follows the suffix in a directory's name is the name of a copy to list.</param>
    /// <returns>Each copy's name, where it is as the configuration spells it, and where it is as this machine does.</returns>
    /// <exception cref="IOException">The directory they are kept in could not be looked in.</exception>
    /// <exception cref="UnauthorizedAccessException">The directory they are kept in could not be looked in.</exception>
    public IReadOnlyList<(string Name, string Path, string Directory)> CopiesBeside(string root, string family, Func<string, bool> named)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(family);

        return CopiesIn(Beside(root, family), named);
    }

    /// <summary>
    /// The copies kept in the slot <paramref name="slot"/> of <paramref name="tree"/> whose names <paramref name="named"/>
    /// takes, in the order of their names - but none weighed.
    /// </summary>
    /// <param name="tree">The tree the copies are of, as the configuration spells it.</param>
    /// <param name="slot">The slot.</param>
    /// <param name="named">Whether a directory's name in the slot is the name of a copy to list.</param>
    /// <returns>Each copy's name, where it is as the configuration spells it, and where it is as this machine does.</returns>
    /// <exception cref="IOException">The slot could not be looked in.</exception>
    /// <exception cref="UnauthorizedAccessException">The slot could not be looked in.</exception>
    public IReadOnlyList<(string Name, string Path, string Directory)> CopiesInSlot(string tree, string slot, Func<string, bool> named)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);
        ArgumentException.ThrowIfNullOrWhiteSpace(slot);

        return CopiesIn(InSlot(tree, slot), named);
    }

    /// <summary>The copies kept at <paramref name="place"/> whose names <paramref name="named"/> takes, in the order of their names; none where it is not there.</summary>
    private IReadOnlyList<(string Name, string Path, string Directory)> CopiesIn(CopyPlace? place, Func<string, bool> named)
    {
        ArgumentNullException.ThrowIfNull(named);

        if (place is not { } kept)
        {
            return [];
        }

        var found = new List<(string Name, string Path, string Directory)>();

        foreach (var directory in _fileSystem.EnumerateDirectories(kept.Directory))
        {
            var leaf = Path.GetFileName(Path.TrimEndingDirectorySeparator(directory));

            if (leaf.Length > kept.Prefix.Length && leaf.StartsWith(kept.Prefix, StringComparison.Ordinal) && named(leaf[kept.Prefix.Length..]))
            {
                var name = leaf[kept.Prefix.Length..];
                found.Add((name, kept.PathOf(name), directory));
            }
        }

        return [.. found.OrderBy(copy => copy.Name, StringComparer.Ordinal)];
    }

    /// <summary>
    /// Where a family of copies is kept on this machine: the directory, what the name of each starts with there, and
    /// where a copy kept under a name is as the configuration spells it.
    /// </summary>
    /// <param name="Directory">The directory the copies are in, as this machine spells it.</param>
    /// <param name="Prefix">What the name of each starts with, before the name it is kept under.</param>
    /// <param name="PathOf">Where the copy kept under a name is, as the configuration spells it.</param>
    private sealed record CopyPlace(string Directory, string Prefix, Func<string, string> PathOf);

    /// <summary>
    /// The trees - there still or gone - beside which an earlier version of this tool kept the workers in
    /// <paramref name="directory"/>: the tree each directory there named <c>&lt;tree&gt;.mutation-&lt;worker&gt;</c>, or
    /// named as what an unfinished removal of one left aside, was kept beside, where <paramref name="treeNamed"/> takes
    /// that tree's name; each once, in the order of their names. None where the directory is not there.
    /// </summary>
    /// <param name="directory">Where trees of the repository are, or were, kept.</param>
    /// <param name="treeNamed">Whether a tree there by that name is one of the repository's.</param>
    /// <remarks>
    /// So the workers beside a tree deleted since - a worktree, or a host's copy of one - are found as those beside one
    /// still there are, and removed by <see cref="RemoveFormerWorkersAsync"/> as theirs.
    /// </remarks>
    public IReadOnlyList<string> FormerWorkerTrees(string directory, Func<string, bool> treeNamed)
    {
        ArgumentNullException.ThrowIfNull(treeNamed);

        var kept = Home(directory);

        if (!_fileSystem.DirectoryExists(kept))
        {
            return [];
        }

        return
        [
            .. _fileSystem.EnumerateDirectories(kept)
                .Select(found => Path.GetFileName(Path.TrimEndingDirectorySeparator(found)))
                .Select(name => RemovalAside.Was(name) ?? name)
                .Select(name => (Name: name, At: name.LastIndexOf(Mutations.MutationWorkers.FormerFamily, StringComparison.Ordinal)))
                .Where(found => found.At > 0
                    && _claims.Names(found.Name[(found.At + Mutations.MutationWorkers.FormerFamily.Length)..])
                    && treeNamed(found.Name[..found.At]))
                .Select(found => found.Name[..found.At])
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .Select(tree => Path.Combine(directory, tree)),
        ];
    }

    /// <summary>
    /// Where the copies of <paramref name="family"/> beside <paramref name="root"/> are kept: the directory the root is in,
    /// each named with the root's own name followed by the family's suffix. Or <see langword="null"/> where that directory
    /// is not there, which keeps none.
    /// </summary>
    /// <param name="root">What the copies are kept beside.</param>
    /// <param name="family">The family's suffix.</param>
    private CopyPlace? Beside(string root, string family)
    {
        var main = Path.TrimEndingDirectorySeparator(Home(root));
        var parent = Path.GetDirectoryName(main);

        return string.IsNullOrEmpty(parent) || !_fileSystem.DirectoryExists(parent)
            ? null
            : new CopyPlace(parent, Path.GetFileName(main) + family, name => HostCopies.InFamily(root, family, name));
    }

    /// <summary>
    /// Where the copies kept in the slot <paramref name="slot"/> of <paramref name="tree"/> are: the slot, each named as
    /// it is kept. Or <see langword="null"/> where the tree keeps no such slot, which holds none.
    /// </summary>
    /// <param name="tree">The tree the copies are of.</param>
    /// <param name="slot">The slot.</param>
    private CopyPlace? InSlot(string tree, string slot)
    {
        var directory = Path.Combine(Home(tree), slot);

        return _fileSystem.DirectoryExists(directory)
            ? new CopyPlace(directory, string.Empty, name => HarnessLayout.InSlot(tree, slot, name))
            : null;
    }

    /// <summary>Why a worker a removal was stopped in was left, as its line says it.</summary>
    internal const string StoppedPartWay = "its removal was stopped part way, and asking again finishes it";

    /// <inheritdoc/>
    /// <remarks>
    /// <para>
    /// Each worker is removed as a copy is, by its marker, so one a removal stopped in is still the harness's to remove
    /// when asked again. What a removal left aside (<see cref="RemovalAside"/>) was a worker a sync made, renamed with
    /// nothing sweeping in it, and goes whatever it still holds. Only the tree's own slots are looked in - its .m, and the
    /// .mutations an earlier version kept them in - and those of each copy kept in its .legs that a sync made: nothing of
    /// the harness's is kept beside a tree, and a sweep another machine sent here works in a copy of its own kept there
    /// (<see cref="Legs.LegWorkload.CopyOnHosts"/>), with its workers in it - so a removal of the tree meets each of them,
    /// and the claim on one a live sweep holds keeps it.
    /// </para>
    /// <para>
    /// Everything is listed before anything goes, so a listing that fails has removed nothing - and is raised naming
    /// the directory that could not be looked in, as a failure of the harness's, since for every host but this one only
    /// that message comes back; and from then on each worker answers for itself. One that cannot be removed - something
    /// holds a file of it, its marker cannot be read by now - is left, saying why, and the others still go; and a removal
    /// stopped before every worker was dealt with answers with what it had done rather than throwing it away, since a
    /// worker gone is one nothing else would say went.
    /// </para>
    /// </remarks>
    public async Task<WorkersRemoval> RemoveWorkersAsync(string root, bool measureOnly = false, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<HostCopyFound> copies;

        // Listed before anything goes, and the workers of the tree and of each copy with them, in one removal: so a listing
        // that fails - a copy's slot among them - has removed nothing, and nothing that went goes unsaid.
        try
        {
            copies = await ListInSlotAsync(root, HarnessLayout.LegsDirectoryName, Legs.LegCopies.IsKey, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw WorktreeInspector.CouldNotBeLookedIn(Path.Combine(Home(root), HarnessLayout.LegsDirectoryName), ex);
        }

        return await RemoveInAsync(
                [.. new[] { root }.Concat(copies.Where(copy => copy.Origin == CopyOrigin.Made).Select(copy => copy.Path)).SelectMany(WorkerPlaces)],
                _claims,
                measureOnly,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Removes the mutation workers kept in the tree at <paramref name="root"/> alone, as <see cref="RemoveWorkersAsync"/>
    /// removes them - those in its own slot, and those an earlier version kept in its
    /// <see cref="HarnessLayout.FormerMutationsDirectoryName"/>, both listed before any goes - not those in the copies kept
    /// in its .legs: for a removal that removes each of those copies whole, under the lock a sweep in one holds it by,
    /// rather than removing the tree's copy whole.
    /// </summary>
    /// <param name="root">The tree.</param>
    /// <param name="measureOnly">Whether to say what would be removed, and what left, and remove nothing.</param>
    /// <param name="cancellationToken">Stops the removal between workers.</param>
    /// <remarks>
    /// A former worker goes with its tree as a worker does, a claim that version's sweep still holds keeping it - and the
    /// tree with it: removed with the tree, unasked, it would take a sweep's copy from under it.
    /// </remarks>
    public Task<WorkersRemoval> RemoveWorkersInTreeAsync(string root, bool measureOnly = false, CancellationToken cancellationToken = default)
        => RemoveInAsync(WorkerPlaces(root), _claims, measureOnly, cancellationToken);

    /// <summary>
    /// Where the mutation workers kept in the tree at <paramref name="tree"/> are: its own slot, and the one an earlier
    /// version kept them in - each with the directory a listing that fails names.
    /// </summary>
    private IReadOnlyList<(CopyPlace? Place, string LookedIn)> WorkerPlaces(string tree)
        => [PlaceInSlot(tree, HarnessLayout.MutationsDirectoryName), PlaceInSlot(tree, HarnessLayout.FormerMutationsDirectoryName)];

    /// <summary>
    /// Removes the copies kept in the slot <paramref name="slot"/> of the tree at <paramref name="tree"/>, with what an
    /// unfinished removal of one left aside - or, asked only to measure, says what it would remove and what it would
    /// leave, and removes nothing. The one removal there is of copies kept in a tree, whichever slot they are in:
    /// <see cref="RemoveWorkersInTreeAsync"/> is this, of the mutation workers, by the claims the transport was built with.
    /// </summary>
    /// <param name="tree">The tree the copies are of.</param>
    /// <param name="slot">The slot they are kept in: <see cref="HarnessLayout.MutationsDirectoryName"/>.</param>
    /// <param name="claims">The family's claims: what a copy of it is named, which run holds one, and how that is said.</param>
    /// <param name="measureOnly">Whether to say what would be removed, and what left, and remove nothing.</param>
    /// <param name="cancellationToken">Stops the removal between copies.</param>
    public Task<WorkersRemoval> RemoveInSlotAsync(string tree, string slot, ICopyClaims claims, bool measureOnly = false, CancellationToken cancellationToken = default)
        => RemoveInAsync([PlaceInSlot(tree, slot)], claims, measureOnly, cancellationToken);

    /// <summary>
    /// Removes the former workers of each tree of <paramref name="trees"/> - those an earlier version of this tool kept
    /// beside it, each named <c>&lt;tree&gt;.mutation-&lt;key&gt;&lt;mark&gt;-&lt;n&gt;</c>
    /// (<see cref="Mutations.MutationWorkers.FormerFamily"/>), and those a later one kept in its
    /// <see cref="HarnessLayout.FormerMutationsDirectoryName"/> and in that of each copy kept in its .legs - as the workers
    /// kept in a tree are removed (<see cref="RemoveInSlotAsync"/>): each by its marker, one that version's sweep still
    /// claims, by the claim file beside it that version wrote, left - or, asked only to measure, says what it would remove
    /// and what it would leave. Every place of every tree (<see cref="FormerWorkerPlaces"/>) is listed before any worker
    /// goes, in one removal, so a listing that fails has removed nothing, and no worker that went is lost to a failure in
    /// a tree after its own: the removal answers for every tree at once.
    /// </summary>
    /// <param name="trees">The trees they were kept beside, or in, each once; one gone since keeps none in it.</param>
    /// <param name="measureOnly">Whether to say what would be removed, and what left, and remove nothing.</param>
    /// <param name="cancellationToken">Stops the removal between workers.</param>
    /// <exception cref="HarnessException">
    /// A tree's .legs, or a place its former workers are kept in, could not be looked in, and nothing was removed.
    /// </exception>
    public async Task<WorkersRemoval> RemoveFormerWorkersAsync(IReadOnlyList<string> trees, bool measureOnly = false, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(trees);

        return await RemoveInAsync([.. trees.SelectMany(FormerWorkerPlaces)], _claims, measureOnly, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Where the former workers of the tree at <paramref name="tree"/> are kept (<see cref="RemoveFormerWorkersAsync"/>):
    /// beside it, in its <see cref="HarnessLayout.FormerMutationsDirectoryName"/>, and in that of each copy kept in its
    /// .legs - each with the directory a listing that fails names. Its .legs is looked in here, and nothing is removed.
    /// </summary>
    /// <param name="tree">The tree they were kept beside, or in.</param>
    /// <exception cref="HarnessException">Its .legs could not be looked in.</exception>
    private IReadOnlyList<(CopyPlace? Place, string LookedIn)> FormerWorkerPlaces(string tree)
    {
        IReadOnlyList<(string Name, string Path, string Directory)> copies;

        // Each copy by its name alone, never weighed: a worker in one is told by its own marker, and a copy no sync made
        // holds none whose marker says a sync made it.
        try
        {
            copies = CopiesInSlot(tree, HarnessLayout.LegsDirectoryName, Legs.LegCopies.IsKey);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw WorktreeInspector.CouldNotBeLookedIn(Path.Combine(Home(tree), HarnessLayout.LegsDirectoryName), ex);
        }

        return
        [
            (Beside(tree, Mutations.MutationWorkers.FormerFamily), Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Home(tree))) ?? Home(tree)),
            .. new[] { tree }.Concat(copies.Select(copy => copy.Path)).Select(each => PlaceInSlot(each, HarnessLayout.FormerMutationsDirectoryName)),
        ];
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Every place of every tree whose former workers are there is listed before any of them goes, in one removal
    /// (<see cref="RemoveFormerWorkersAsync"/>), so a listing that fails has removed nothing - and a host, which answers a
    /// failure alone, never leaves a worker that went unsaid: the main copy and each worktree copy beside it, and each
    /// tree the workers kept beside one name (<see cref="FormerWorkerTrees"/>), so a copy removed since - an agent's,
    /// deleted by a version that removed only the workers kept in it - is among them; each once, by where it is.
    /// </remarks>
    public async Task<WorkersRemoval> RemoveFormerWorkersBesideCopiesAsync(string repositoryPath, bool measureOnly = false, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryPath);

        var main = Path.TrimEndingDirectorySeparator(Home(repositoryPath));
        var name = Path.GetFileName(main);
        var worktrees = name + HostCopies.WorktreeSuffix;
        IReadOnlyList<string> trees;

        try
        {
            var besides = Path.GetDirectoryName(main) is { Length: > 0 } parent
                ? FormerWorkerTrees(
                    parent,
                    tree => string.Equals(tree, name, _platform.PathComparison)
                        || (tree.StartsWith(worktrees, _platform.PathComparison) && HostCopies.IsCopyName(tree[worktrees.Length..])))
                : [];

            trees =
            [
                .. new[] { main }
                    .Concat(CopiesBeside(repositoryPath, HostCopies.WorktreeSuffix, HostCopies.IsCopyName).Select(copy => copy.Directory))
                    .Concat(besides)
                    .Select(tree => Path.TrimEndingDirectorySeparator(tree))
                    .Distinct(_platform.PathComparer()),
            ];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw WorktreeInspector.CouldNotBeLookedIn(Path.GetDirectoryName(main) ?? main, ex);
        }

        return await RemoveFormerWorkersAsync(trees, measureOnly, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Where the copies kept in the slot <paramref name="slot"/> of <paramref name="tree"/> are, with the directory a listing that fails names.</summary>
    private (CopyPlace? Place, string LookedIn) PlaceInSlot(string tree, string slot) => (InSlot(tree, slot), Path.Combine(Home(tree), slot));

    /// <summary>
    /// Removes the copies kept at each of <paramref name="places"/> whose names <paramref name="claims"/> takes, with what
    /// an unfinished removal of one left aside - or measures them: the one removal of copies kept together, wherever that
    /// is. Every place is listed before any copy goes, so a listing that fails has removed nothing.
    /// </summary>
    /// <param name="places">
    /// Where they are kept - each <see langword="null"/> where that is not there, which keeps none - with the directory, as
    /// a listing that fails names it.
    /// </param>
    /// <param name="claims">The family's claims: what a copy of it is named, which run holds one, and how that is said.</param>
    /// <param name="measureOnly">Whether to say what would be removed, and what left, and remove nothing.</param>
    /// <param name="cancellationToken">Stops the removal between copies.</param>
    private async Task<WorkersRemoval> RemoveInAsync(IReadOnlyList<(CopyPlace? Place, string LookedIn)> places, ICopyClaims claims, bool measureOnly, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(claims);

        var removed = new List<WorkerRemoved>();
        var left = new List<WorkerLeft>();

        try
        {
            var copies = new List<HostCopyFound>();
            var asides = new List<string>();

            foreach (var (place, lookedIn) in places)
            {
                try
                {
                    copies.AddRange(Weighed(CopiesIn(place, claims.Names), cancellationToken));
                    asides.AddRange(AsidesIn(place, claims.Names));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    throw WorktreeInspector.CouldNotBeLookedIn(lookedIn, ex);
                }
            }

            foreach (var copy in copies)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (copy.Origin != CopyOrigin.Made)
                {
                    // One whose marker cannot be read is not told from one a sync made: left as not removed, which keeps
                    // its tree until it can be told, where somebody's keeps nothing.
                    left.Add(new WorkerLeft(
                        copy.Path,
                        WorktreeReports.Origin(copy),
                        copy.Origin == CopyOrigin.Unreadable ? WorkerLeftAs.NotRemoved : WorkerLeftAs.Somebodys));
                    continue;
                }

                // Asked about where this machine keeps the worker, which is where the sweep that holds it claimed it: the
                // path the caller spelt may start from a home only this machine expands, and names another file as it stands.
                var kept = Home(copy.Path);

                if (claims.HeldBy(kept) is { } holder)
                {
                    left.Add(new WorkerLeft(copy.Path, claims.SaidHeld(holder.Said), WorkerLeftAs.Held, holder.Claim));
                    continue;
                }

                if (measureOnly)
                {
                    removed.Add(new WorkerRemoved(copy.Path, copy.Bytes));
                    continue;
                }

                CopyRemoval removal;

                try
                {
                    removal = await RemoveCopyAsync(copy.Path, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    // Its marker goes last, so what is left of it is still the harness's to remove.
                    left.Add(new WorkerLeft(copy.Path, StoppedPartWay, WorkerLeftAs.NotRemoved));
                    throw;
                }
                catch (Exception ex) when (ex is HarnessException or IOException or UnauthorizedAccessException)
                {
                    left.Add(new WorkerLeft(copy.Path, ex.Message, WorkerLeftAs.NotRemoved));
                    continue;
                }

                switch (removal)
                {
                    // Its marker is read again as it is removed, and may say otherwise by then: a directory left where
                    // it is is said as that, never as removed, and the claim on it stays.
                    case CopyRemoval.Adopted or CopyRemoval.NotACopy:
                        var origin = removal == CopyRemoval.Adopted ? CopyOrigin.TakenOver : CopyOrigin.Unmarked;

                        left.Add(new WorkerLeft(copy.Path, WorktreeReports.Origin(copy with { Origin = origin }), WorkerLeftAs.Somebodys));
                        break;

                    // Gone by now: another command took it meanwhile, and says so. This one took nothing of it.
                    case CopyRemoval.Absent:
                        claims.Forget(kept);
                        break;

                    default:
                        claims.Forget(kept);
                        removed.Add(new WorkerRemoved(copy.Path, copy.Bytes));
                        break;
                }
            }

            foreach (var aside in asides)
            {
                cancellationToken.ThrowIfCancellationRequested();

                long bytes;

                try
                {
                    bytes = _fileSystem.DirectorySize(aside);

                    if (!measureOnly)
                    {
                        _fileSystem.DeleteDirectory(aside);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    left.Add(new WorkerLeft(aside, $"what a removal left aside could not be {(measureOnly ? "measured" : "removed")}: {ex.Message}", WorkerLeftAs.NotRemoved));
                    continue;
                }

                removed.Add(new WorkerRemoved(aside, bytes));
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new WorkersRemoval(removed, left) { Interrupted = true };
        }

        return new WorkersRemoval(removed, left);
    }

    /// <summary>
    /// What an unfinished removal of the copies kept in the slot <paramref name="slot"/> of <paramref name="tree"/> left
    /// aside: each directory in the slot named as the aside (<see cref="RemovalAside"/>) of a copy whose name
    /// <paramref name="named"/> takes, in the order of their names. Told by name alone, as nothing else is left to tell
    /// one by: so only what is spelt as a copy of the slot's is one, and a directory named any other way is nobody's to
    /// remove.
    /// </summary>
    /// <param name="tree">The tree the copies are of.</param>
    /// <param name="slot">The slot.</param>
    /// <param name="named">Whether a name in the slot is the name of a copy the caller removes.</param>
    public IReadOnlyList<string> AsidesInSlot(string tree, string slot, Func<string, bool> named)
        => AsidesIn(InSlot(tree, slot), named);

    /// <summary>
    /// What an unfinished removal of the copies kept at <paramref name="place"/> left aside, as
    /// <see cref="AsidesInSlot"/> finds them in a slot: each directory there named as the aside of a copy of the place
    /// whose name <paramref name="named"/> takes, in the order of their names.
    /// </summary>
    private IReadOnlyList<string> AsidesIn(CopyPlace? place, Func<string, bool> named)
    {
        ArgumentNullException.ThrowIfNull(named);

        if (place is not { } kept)
        {
            return [];
        }

        return
        [
            .. _fileSystem.EnumerateDirectories(kept.Directory)
                .Where(directory => RemovalAside.Was(Path.GetFileName(Path.TrimEndingDirectorySeparator(directory))) is { } was
                    && was.Length > kept.Prefix.Length
                    && was.StartsWith(kept.Prefix, StringComparison.Ordinal)
                    && named(was[kept.Prefix.Length..]))
                .Order(StringComparer.Ordinal),
        ];
    }

    /// <summary>What the copy at <paramref name="directory"/> is, as a listing says it.</summary>
    /// <param name="name">The name it is kept under.</param>
    /// <param name="path">Where it is, as the configuration spells it.</param>
    /// <param name="directory">Where it is, as this machine spells it.</param>
    private HostCopyFound Found(string name, string path, string directory)
    {
        var bytes = _fileSystem.DirectorySize(directory);

        try
        {
            return Marker(directory) switch
            {
                null => new HostCopyFound(name, path, CopyOrigin.Unmarked, bytes),
                var marker => new HostCopyFound(name, path, marker.Adopted ? CopyOrigin.TakenOver : CopyOrigin.Made, bytes)
                {
                    CreatedBy = marker.CreatedBy,
                    CreatedUtc = marker.CreatedUtc,
                    Tree = marker.Tree,
                },
            };
        }
        catch (HarnessException ex)
        {
            return new HostCopyFound(name, path, CopyOrigin.Unreadable, bytes) { Problem = ex.Message };
        }
    }

    /// <summary>Whether <paramref name="directory"/> holds no file and no link, at any depth.</summary>
    /// <param name="directory">The directory.</param>
    private bool HoldsNothing(string directory)
        => !_fileSystem.EnumerateFiles(directory, recursive: true).Any() && !_fileSystem.EnumerateDirectoryLinks(directory).Any();

    /// <summary>Removes everything in <paramref name="directory"/> but the entry named <paramref name="kept"/>, which stays whole.</summary>
    /// <param name="directory">The directory to empty, if it is there.</param>
    /// <param name="kept">The name of the one entry in it to keep.</param>
    /// <param name="cancellationToken">Stops the removal between entries.</param>
    private void RemoveAllBut(string directory, string kept, CancellationToken cancellationToken)
    {
        if (!_fileSystem.DirectoryExists(directory))
        {
            return;
        }

        foreach (var child in _fileSystem.EnumerateDirectories(directory).ToList())
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!string.Equals(Path.GetFileName(child), kept, _platform.PathComparison))
            {
                _fileSystem.DeleteDirectory(child);
            }
        }

        foreach (var file in _fileSystem.EnumerateFiles(directory, recursive: false).ToList())
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!string.Equals(Path.GetFileName(file), kept, _platform.PathComparison))
            {
                _fileSystem.DeleteFile(file);
            }
        }
    }

    /// <inheritdoc/>
    /// <remarks>Never through a link the copy holds on the way to it: a link at the file's own place is removed itself.</remarks>
    public Task DeleteFileAsync(string root, string relativePath, CancellationToken cancellationToken = default)
    {
        UnfollowedFiles.Delete(_fileSystem, Home(root), Resolve(root, relativePath));
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<EmptiedDirectory>> RemoveEmptyDirectoriesAsync(
        string root,
        IReadOnlyList<string> directories,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(directories);

        var expanded = Home(root);
        var answered = new List<EmptiedDirectory>();

        // Deepest first, so a directory that empties only because its child went is considered
        // after that child has gone rather than before.
        foreach (var directory in directories
            .Where(path => path.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .OrderByDescending(path => path.Count(character => character is '/' or '\\'))
            .ThenBy(path => path, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Resolved the same way every other path a sync acts on is, so one arriving with '..'
            // cannot reach a directory beside the copy.
            var full = Resolve(root, directory);

            // A directory reached through a link the copy holds is none of the copy's: what is emptied there is wherever the
            // link leads.
            if (!PathContainment.IsStrictlyInside(expanded, full, _platform.PathComparison)
                || UnfollowedFiles.LinkOnTheWay(_fileSystem, expanded, full, itself: true) is not null
                || !_fileSystem.DirectoryExists(full))
            {
                continue;
            }

            // Files and subdirectories both, and links among them, as the one emptiness test counts them: a directory
            // holding nothing but a link is correctly not empty. That is the case the manifest cannot see, and the one
            // where being wrong deletes what no plan can speak for.
            if (!_fileSystem.IsEmpty(full))
            {
                // Answered for rather than passed over. This is the shape a consumer measured: a directory whose every
                // managed file the plan deleted, kept alive by bytecode that sync.neverTransfer protects, so the checkout
                // diverges from this tree and the next structural check on that host fails with nothing naming the cause.
                answered.Add(EmptiedDirectory.Kept(directory.Replace('\\', '/'), HeldNames(full)));
                continue;
            }

            // Only the directory the plan emptied is answered for. The walk continues upward to take parents the removal
            // has just emptied in turn, but a parent that still holds something is the ordinary case - it is where the
            // tree keeps its other files - and reporting it as a copy that diverges would put a false warning on almost
            // every sync that deletes a nested directory.
            var removed = _fileSystem.RemoveEmptiedDirectories(expanded, full, _platform.PathComparison);
            answered.AddRange(removed.Select((gone, index) => EmptiedDirectory.Gone((index == 0 ? directory : ManifestBuilder.Relative(expanded, gone)).Replace('\\', '/'))));
        }

        return Task.FromResult<IReadOnlyList<EmptiedDirectory>>(answered);

        // Every name a directory still holds, in order, as an answer for it gives them: the warning that says what kept it
        // names those that fit its line, and says where the rest are.
        IReadOnlyList<string> HeldNames(string full)
            => [.. _fileSystem
                .EnumerateFiles(full, recursive: false)
                .Concat(_fileSystem.EnumerateDirectories(full))
                .Select(Path.GetFileName)
                .OfType<string>()
                .Where(name => name.Length > 0)
                .Order(StringComparer.Ordinal)];
    }

    /// <inheritdoc/>
    /// <exception cref="HarnessException">No file is at the path: nothing, a directory, or nothing along it.</exception>
    /// <remarks>
    /// Named here, as <see cref="WriteFileAsync"/> names a write that failed, and with its exit code: for
    /// every host but this one the read happens on the far side and only its message comes back, and the
    /// runtime's own exception arrived as a defect in the harness, exit 70, with the path only inside its
    /// words. A path <c>--pull</c> names is the likeliest. Never a refusal, whose code ends a whole run as a
    /// configuration would: the same read serves a sync's own plan and a carry, and a file removed since
    /// the plan was made stops that transfer part way, for the legs that needed it alone.
    /// </remarks>
    public Task<SyncFilePiece> ReadFileAsync(
        string root,
        string relativePath,
        long offset,
        int count,
        CancellationToken cancellationToken = default)
        => ReadAsync(root, relativePath, offset, count, hidden: null, cancellationToken);

    /// <inheritdoc/>
    /// <remarks>Read as <see cref="ReadFileAsync"/> reads, its failures said alike, but for the links along the path.</remarks>
    public Task<SyncFilePiece> PullFileAsync(string root, string relativePath, long offset, int count, IReadOnlyList<IsolatedPath> hidden, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(hidden);

        return ReadAsync(root, relativePath, offset, count, hidden, cancellationToken);
    }

    /// <summary>
    /// Reads one piece of a file out of the copy: through no link the copy holds where <paramref name="hidden"/> is null, else
    /// following a link along its path but never into a place it names, by where the file opened stands. A piece that starts
    /// the file says what all of it holds: hashed from that one open, its first bytes as they were read and the rest after.
    /// </summary>
    private async Task<SyncFilePiece> ReadAsync(string root, string relativePath, long offset, int count, IReadOnlyList<IsolatedPath>? hidden, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(count);

        var path = Resolve(root, relativePath);

        if (_fileSystem.DirectoryExists(path))
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"'{relativePath}' is a directory in '{root}', and only files cross, each named: name the files in it.");
        }

        try
        {
            // A copy is a place a leg's work writes, and a link put there would carry back what a place hidden from that
            // work holds: never through one the copy holds, the file's own or one on the way to it (UnfollowedFiles) - or,
            // for a pull, never into a hidden place, wherever the links along the path lead.
            var read = hidden is null ? UnfollowedFiles.OpenRead(_fileSystem, Home(root), path) : OpenedOutsideHidden(root, relativePath, path, hidden);

            await using (read.ConfigureAwait(false))
            {
                var length = read.Length;
                var bytes = new byte[(int)Math.Clamp(length - offset, 0, count)];

                if (offset > 0)
                {
                    read.Seek(offset, SeekOrigin.Begin);
                }

                await read.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(false);

                // Where the piece is the whole file, its hash is the piece's; where it only starts it, the rest is read on
                // from the same open, never held - so the hash is of the very file the piece was read of.
                var content = offset > 0 ? null
                    : bytes.LongLength == length ? FileContentHash.Of(bytes)
                    : FileContentHash.Of(sink =>
                    {
                        sink.Write(bytes);
                        read.CopyTo(sink);
                    });

                return new SyncFilePiece(length, content, bytes);
            }
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"'{relativePath}' is not in '{root}': nothing is at that path there.",
                ex);
        }
        catch (IOException ex)
        {
            throw new HarnessException(HarnessExit.CommandFailed, $"'{relativePath}' could not be read in '{root}': {ex.Message}.", ex);
        }
    }

    /// <summary>
    /// <paramref name="path"/> opened to read, the links along it followed - never waiting on a pipe - and refused where the
    /// file opened stands in a place <paramref name="hidden"/> names, as the system names it by its handle.
    /// </summary>
    /// <exception cref="HarnessException">It stands in a hidden place; nothing was read.</exception>
    private Stream OpenedOutsideHidden(string root, string relativePath, string path, IReadOnlyList<IsolatedPath> hidden)
    {
        var stream = _fileSystem.OpenRead(path);

        try
        {
            var opened = _fileSystem.FinalPathOf(stream);

            return Agents.Isolation.IsolationHidden.Holding(_fileSystem, hidden, opened) is { } place
                ? throw new HarnessException(HarnessExit.CommandFailed, Hidden(relativePath, opened, root, place))
                : stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    /// <summary>What a pull refused for reaching a hidden place says.</summary>
    private static string Hidden(string named, string opened, string root, string place)
        => $"'{named}' leads to '{opened}' from '{root}', inside '{place}', which the isolation hides from every command and no pull reaches; nothing was read from it.";

    /// <inheritdoc/>
    /// <remarks>
    /// For a pull - <paramref name="hidden"/> given - the directory named is walked as it is spelt, a link along its path
    /// followed as a file's is - a build directory pointed at another volume is ordinary - and refused where it stands in a
    /// hidden place. Given none, it is walked only where no link the copy holds stands on the way to it or at it. Below it
    /// no link is followed, and each is named.
    /// </remarks>
    public Task<SyncDirectoryListing> ListFilesAsync(string root, string relativeDirectory, IReadOnlyList<IsolatedPath>? hidden, CancellationToken cancellationToken = default)
    {
        var named = relativeDirectory.Replace('\\', '/').TrimEnd('/') + "/";

        try
        {
            return Task.FromResult(ListFiles(root, relativeDirectory, named, hidden, cancellationToken));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A directory this user may not read, or one that changed under the walk: the pull's failure, by name. Left
            // to the runtime it ended the host's command as a defect of this tool, the path inside the system's words.
            throw new HarnessException(HarnessExit.CommandFailed, $"'{named}' could not be listed in '{root}': {ex.Message}", ex);
        }
    }

    private SyncDirectoryListing ListFiles(string root, string relativeDirectory, string named, IReadOnlyList<IsolatedPath>? hidden, CancellationToken cancellationToken)
    {
        var expanded = Home(root);
        var directory = Resolve(root, relativeDirectory);

        if (hidden is null && UnfollowedFiles.LinkOnTheWay(_fileSystem, expanded, directory, itself: true) is { } link)
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"'{named}' is reached through the link '{link}' in '{root}', which a pull never follows: a copy is a place a leg's work writes.");
        }

        if (!_fileSystem.DirectoryExists(directory))
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                _fileSystem.FileExists(directory)
                    ? $"'{named}' names a directory, and a file is at that path in '{root}': name it without the separator at its end."
                    : $"'{named}' is not in '{root}': nothing is at that path there.");
        }

        if (hidden is not null
            && _fileSystem.FinalPathAt(directory) is var opened
            && Agents.Isolation.IsolationHidden.Holding(_fileSystem, hidden, opened) is { } place)
        {
            throw new HarnessException(HarnessExit.CommandFailed, Hidden(named, opened, root, place));
        }

        // Every file below it, however many and however much they hold together: what a pull brings back is what was
        // named, and the side it comes to weighs the room it takes there (SyncService.PullAsync).
        var files = new List<SyncListedFile>();
        var links = new List<string>();

        foreach (var file in _fileSystem.EnumerateWrittenFiles(directory))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var relative = ManifestBuilder.Relative(expanded, file.Path);

            if (_fileSystem.IsLink(file.Path))
            {
                links.Add(relative);
            }
            else
            {
                files.Add(new SyncListedFile(relative, file.Length));
            }
        }

        links.AddRange(_fileSystem.EnumerateDirectoryLinks(directory).Select(link => ManifestBuilder.Relative(expanded, link) + "/"));

        // However large each is: one larger than a piece crosses a piece at a time (SyncPieces).
        return new SyncDirectoryListing([.. files.OrderBy(file => file.Path, StringComparer.Ordinal)])
        {
            Links = [.. links.Order(StringComparer.Ordinal)],
        };
    }

    /// <summary>
    /// Joins a relative path to the copy's root and refuses anything that would land outside it.
    /// </summary>
    /// <param name="root">The copy's root.</param>
    /// <param name="relativePath">The path to resolve, relative to the root.</param>
    /// <exception cref="HarnessException">The path leaves the tree.</exception>
    /// <remarks>
    /// Deletion is confined to the transferred tree, and this is where that is enforced. A path
    /// holding <c>..</c> is what turns a deletion inside a repository copy into a deletion of
    /// whatever sits beside it, and the source of a path is a manifest the far side produced.
    /// </remarks>
    public string Resolve(string root, string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);

        if (Path.IsPathRooted(relativePath))
        {
            throw new HarnessException(
                HarnessExit.Refused,
                $"'{relativePath}' is an absolute path, and a sync acts only inside the tree it was given.");
        }

        var expanded = Home(root);
        var full = Path.GetFullPath(Path.Combine(expanded, relativePath));

        // Compared as spelled, deliberately: a path that leaves the tree is told by its own words, and a link the copy
        // holds on the way is refused by what reads, writes or removes there (UnfollowedFiles), naming the link, never
        // as a path that left the tree.
        //
        // This machine's own comparison. Testing both would be no test at all: a path inside under
        // Ordinal is inside under OrdinalIgnoreCase too, so the pair reduces to the looser of them,
        // and on Linux a path differing only in case would escape the tree.
        if (!PathContainment.IsStrictlyInside(expanded, full, _platform.PathComparison))
        {
            throw new HarnessException(
                HarnessExit.Refused,
                $"'{relativePath}' resolves outside '{root}', so a sync will not touch it.");
        }

        return full;
    }

    /// <summary>
    /// A declared path with a leading <c>~</c> expanded to this machine's home directory.
    /// </summary>
    /// <param name="root">The path as the configuration declares it.</param>
    /// <remarks>
    /// <c>hosts.*.repositoryPath</c> is documented with <c>~/</c> and the README's own example uses
    /// it. Passed through unexpanded it becomes a directory literally named <c>~</c> beside wherever
    /// the tool happened to run, while the host agent — which does expand it — looks in the home
    /// directory: the sync and the run then disagree about where the tree is.
    /// </remarks>
    internal static string Home(string root)
    {
        if (root != "~" && !PlatformPaths.IsHomeRelative(root))
        {
            return root;
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        return home.Length == 0 ? root : Path.Combine(home, root.Length <= 2 ? string.Empty : root[2..]);
    }

    private static string MarkerPath(string root)
        => Path.Combine(Home(root), HarnessLayout.DirectoryName, MarkerFileName);

    private static readonly JsonSerializerOptions MarkerOptions = new()
    {
        WriteIndented = true,

        // A shape this build does not recognise is a hard failure rather than silent data loss, as
        // it is wherever this tool reads JSON that decides something. This file decides whose
        // directory a sync is about to delete into, so it is the last one that should guess.
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,

        // At any depth (JsonDepth): a marker is refused for what its shape cannot hold, never for how deep it nests.
        MaxDepth = JsonDepth.Unbounded,
    };

    /// <summary>What the marker file records, so a reader can tell where a copy came from.</summary>
    /// <param name="CreatedUtc">When the harness created this copy.</param>
    /// <param name="CreatedBy">The machine that created it.</param>
    /// <param name="Adopted">
    /// Whether it took over a directory that was already there, deleting what the source did not
    /// have, rather than creating an empty one. Afterwards the two are indistinguishable, and only
    /// one of them destroyed something.
    /// </param>
    /// <param name="Completed">
    /// Whether a takeover of it got to the end: false only for a takeover that stopped part way, which
    /// is neither the checkout somebody had nor a copy of the source. A sync that has not finished is
    /// said by <c>Unfinished</c>, never here, so this member means one thing to every build that reads it.
    /// </param>
    /// <param name="Unfinished">
    /// Whether a sync began writing it and has not finished: written before a sync's first write, and
    /// cleared once the copy is verified. Written only where true, so a finished copy's marker never says it.
    /// </param>
    /// <param name="ReadBy">The run whose reading a finished sync made the copy, where it kept one.</param>
    /// <param name="Commit">The commit that reading's tree was at, where it was at one.</param>
    /// <param name="UncommittedChanges">
    /// How many of the paths that reading carried git called changed: written with every reading a finished sync
    /// records, so its presence says the marker holds one. Each of the three spelt as a leg's <c>tree</c> spells it,
    /// and written only where set, so a copy marked without a reading carries none of them.
    /// </param>
    /// <param name="Tree">
    /// The tree the copy was last made from, as the machine whose sync finished it spells it: what a listing of the host's
    /// copies says a copy is of where no record names it - a tree still on the machine asking, or one gone from it.
    /// Written only where known, so a copy finished by a build from before it carries none.
    /// </param>
    /// <remarks>
    /// Both strings are nullable because deserialising decides that, not this declaration: a file
    /// holding <c>{}</c> parses into a marker with neither, and that is one of the shapes that has
    /// to be told from a marker this tool wrote. Every marker it has ever written carries both.
    /// <para>
    /// A build from before this one cannot read the marker of a copy this one finished: the reading and the tree it holds
    /// are members that build does not know, which it refuses as unreadable, as a build from before <c>Unfinished</c>
    /// refuses an unfinished copy's. Only going back to such a build meets that - a host is brought to the build of
    /// the machine that asks it, and one ahead of that machine is refused - and the remedy is to update again, never
    /// to delete the marker, which would leave the copy one to take over.
    /// </para>
    /// </remarks>
    private sealed record SyncedCopyMarker(
        string? CreatedUtc,
        string? CreatedBy,
        bool Adopted,
        bool Completed,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Unfinished = false,
        [property: JsonPropertyName("readBy"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ReadBy = null,
        [property: JsonPropertyName("commit"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Commit = null,
        [property: JsonPropertyName("uncommittedChanges"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? UncommittedChanges = null,
        [property: JsonPropertyName("tree"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Tree = null);

    /// <summary>
    /// What the marker at <paramref name="root"/> says, or null where there is none.
    /// </summary>
    /// <param name="root">The copy's root.</param>
    /// <exception cref="HarnessException">A marker is there and cannot be read.</exception>
    /// <remarks>
    /// Every unreadable shape refuses, and that direction is the whole point.
    /// <see cref="CopyMark.Complete"/> is the most permissive answer this can produce — it is what
    /// lets an ordinary <c>build</c> or <c>test</c>, which never carries an adopt list, delete a
    /// directory without asking anybody — so a damaged marker must never reach it. Reading one as
    /// complete because this build wrote it gets the inference backwards: a marker that cannot be
    /// parsed says nothing about who wrote it, and quite a lot about the record of whose directory
    /// this is having been lost. The reader loses nothing by being asked, and the one flag that
    /// answers is already in the message.
    /// <para>
    /// A marker from before takeovers existed holds neither <c>Adopted</c> nor <c>Completed</c>,
    /// which is a copy this tool made and finished. So a missing member stays legal while an
    /// unknown one does not, and the two are told apart by <c>CreatedUtc</c>, which every marker
    /// this tool has ever written carries.
    /// </para>
    /// </remarks>
    private SyncedCopyMarker? Marker(string root)
    {
        var path = MarkerPath(root);

        if (!_fileSystem.FileExists(path))
        {
            return null;
        }

        SyncedCopyMarker? marker;

        try
        {
            marker = JsonStateFile.Read<SyncedCopyMarker>(_fileSystem, path, MarkerOptions);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            throw Damaged(path, root, ex.Message, ex);
        }

        return marker is null or { CreatedUtc: null } or { CreatedBy: null }
            ? throw Damaged(path, root, "it does not hold what this tool writes there.", inner: null)
            : marker;
    }

    private static HarnessException Damaged(string path, string root, string why, Exception? inner)
        => new(
            HarnessExit.Refused,
            $"'{path}' records how '{root}' came to be, and this build cannot read it: {why} Until it "
            + "can be read there is no telling a copy this tool made from a checkout it would be "
            + "deleting into, so nothing was changed. Delete that file to have the directory treated "
            + "as one this tool did not make, which '--adopt' can then take over after listing what "
            + "it would cost.",
            inner);

    /// <summary>A withheld-path test over a list put into its comparison form once.</summary>
    /// <remarks>
    /// Through the one matcher the plan is built with, not a second copy of the rule. The walk on a
    /// host and the plan on the asking machine have to agree about what is covered, and two
    /// implementations are how a file ends up protected by one and deleted by the other.
    /// <para>
    /// The list is normalised here rather than on every comparison. A host walk asks this once per
    /// file and the matcher normalises whatever it is handed, so an un-normalised list would be
    /// re-parsed once per file per pattern — which is what "built once" was claiming not to do.
    /// </para>
    /// </remarks>
    private sealed class PathSet(IReadOnlyList<string> paths)
    {
        private readonly IReadOnlyList<string> _paths = [.. paths.Select(PathPatterns.Normalize)];

        // The harness's own directory is decided in code on this side as on the sending one, so a
        // file the source would carry is one this side sees and can remove when the source no
        // longer has it, and this machine's own state there is never listed at all.
        public bool Contains(string relativePath)
            => HarnessDirectorySync.Withholds(relativePath) || PathPatterns.Matches(_paths, relativePath);
    }
}
