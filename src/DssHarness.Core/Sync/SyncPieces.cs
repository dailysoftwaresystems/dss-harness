using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Sync;

/// <summary>
/// How a file crosses between two trees reached through transports a piece at a time: the one way a file larger than a
/// piece (<see cref="ISyncTransport.PieceBytes"/>) is carried, whichever way it goes, so no side ever holds it whole.
/// </summary>
/// <remarks>
/// <para>
/// Held whole inside one request, as every file once was, the largest that could cross was one whose base64 one string
/// holds, about 767 MiB, and a build's output that size was refused. Now each piece is a request of its own, checked as it
/// arrives against the hash the side that read it took of it (<see cref="SyncServe.PieceChanged"/>), and kept aside
/// where the file lands until every piece has arrived (<see cref="ISyncTransport.WritePieceAsync"/>). The file is put in place
/// only then, and only where what its pieces hold together is what the whole file was read as - its length, and the hash
/// the side that read it took of all of it as the first piece was read (<see cref="ISyncTransport.PlacePiecesAsync"/>).
/// </para>
/// <para>
/// As a pack of history is sent (<see cref="ISyncTransport.SendHistoryAsync"/>): a piece follows exactly what arrived before
/// it, and the first begins the file again, so a carrying stopped part way is carried again from its start the next time,
/// clearing what the last left aside. A call over ssh that fails before its session begins is made again for that one piece.
/// </para>
/// </remarks>
internal static class SyncPieces
{
    /// <summary>What becomes of pieces of a file that stayed aside, as whatever says they did ends.</summary>
    public const string ClearedNext = "The next carrying of it clears them.";

    /// <summary>
    /// One piece of a file of <paramref name="from"/>'s tree: read through no link where <paramref name="hidden"/> is null,
    /// and as a pull reads one otherwise (<see cref="ISyncTransport.PullFileAsync"/>).
    /// </summary>
    /// <param name="from">How the tree is reached.</param>
    /// <param name="root">The tree's root.</param>
    /// <param name="relativePath">The file, relative to the root.</param>
    /// <param name="offset">How many bytes of the file come before the piece.</param>
    /// <param name="count">The most bytes the piece holds.</param>
    /// <param name="hidden">The places a pull never reaches, or null for a read that follows no link.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    public static Task<SyncFilePiece> ReadAsync(
        ISyncTransport from,
        string root,
        string relativePath,
        long offset,
        int count,
        IReadOnlyList<IsolatedPath>? hidden,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(from);

        return hidden is null
            ? from.ReadFileAsync(root, relativePath, offset, count, cancellationToken)
            : from.PullFileAsync(root, relativePath, offset, count, hidden, cancellationToken);
    }

    /// <summary>
    /// Sends the file whose first piece <paramref name="first"/> is to <paramref name="to"/>, a piece at a time - each read
    /// by <paramref name="next"/> once the one before it is sent, and never kept past that - and puts it in place there once
    /// every piece has arrived. On any failure, what was sent is removed where it was kept aside, and the file at its path
    /// there is as it was - unless the request to put it in place ended in a way that does not prove nothing was put there
    /// (<paramref name="placing"/>, <see cref="PutNothing"/>). Once it is in place the sending has
    /// succeeded: pieces that stayed aside are told (<paramref name="warn"/>).
    /// </summary>
    /// <param name="first">The file's first piece, which says what the whole of it holds.</param>
    /// <param name="next">Reads the piece that starts after the bytes given.</param>
    /// <param name="hashes">The hashes of the file's first pieces, as many as asked, where it is read (<see cref="ISyncTransport.HashPiecesAsync"/>).</param>
    /// <param name="to">How the tree it is written to is reached.</param>
    /// <param name="toRoot">That tree's root.</param>
    /// <param name="relativePath">The file, relative to both roots.</param>
    /// <param name="changed">
    /// What is raised where the pieces read do not hold what the first said the whole file holds - another length, or bytes
    /// that hash otherwise together: the file changed while it was read.
    /// </param>
    /// <param name="warn">Told why what was sent could not be removed, where a failure left it or the file is in place, and it could not.</param>
    /// <param name="executable">Whether it is put in place as a file that can be run; null where nothing says (<see cref="ISyncTransport.PlacePiecesAsync"/>).</param>
    /// <param name="placing">Told just before the file is asked to be put in place, the one request that can; null where nobody counts it.</param>
    /// <param name="cancellationToken">Stops the carrying between pieces.</param>
    /// <param name="crossed">Says how much of the file has crossed, for a person who waits; null where nobody is told.</param>
    public static async Task SendAsync(
        SyncFilePiece first,
        Func<long, CancellationToken, Task<SyncFilePiece>> next,
        Func<int, CancellationToken, Task<PiecesHeld>> hashes,
        ISyncTransport to,
        string toRoot,
        string relativePath,
        Func<Exception> changed,
        Action<string> warn,
        bool? executable,
        Action? placing,
        CancellationToken cancellationToken,
        PiecesCrossed? crossed = null)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(hashes);
        ArgumentNullException.ThrowIfNull(to);
        ArgumentNullException.ThrowIfNull(changed);
        ArgumentNullException.ThrowIfNull(warn);

        var whole = first.Whole;
        PiecesPlaced placed;
        var there = 0L;

        try
        {
            using var hash = FileContentHash.Running();
            var piece = first;
            var pieceBytes = first.Bytes.Length;
            var held = await HeldAsync(first, hashes, to, toRoot, relativePath, cancellationToken).ConfigureAwait(false);
            var sent = Math.Min(whole.Length, (long)held * pieceBytes);

            there = sent;

            if (sent > 0)
            {
                crossed?.GoesOnFrom(sent, whole.Length);
            }

            // Gone on with at the first piece the other side does not hold.
            if (sent > 0 && sent < whole.Length)
            {
                piece = await next(sent, cancellationToken).ConfigureAwait(false);
            }

            while (sent < whole.Length)
            {
                // A piece of a file of another length, or one holding nothing short of the end, was read of a file that
                // changed since its first piece was.
                if (piece.Length != whole.Length || (piece.Bytes.Length == 0 && sent < whole.Length))
                {
                    throw changed();
                }

                hash.Append(piece.Bytes);
                await to.WritePieceAsync(toRoot, relativePath, whole.Content, sent, piece.Bytes, cancellationToken).ConfigureAwait(false);
                there = sent += piece.Bytes.Length;
                crossed?.Crossed(sent, whole.Length);

                if (sent >= whole.Length)
                {
                    break;
                }

                piece = await next(sent, cancellationToken).ConfigureAwait(false);
            }

            // Every piece was read as it was, and together they are not the file the first was read of: it changed between.
            // Those the other side held were not all read again here, so where any was, its own reading of the whole tells.
            if (held == 0 && !string.Equals(hash.Content(), whole.Content, StringComparison.Ordinal))
            {
                throw changed();
            }

            placing?.Invoke();

            try
            {
                placed = await to.PlacePiecesAsync(toRoot, relativePath, whole, executable, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception otherwise) when (held > 0 && KnownCauses.Answerable(otherwise) && otherwise is HarnessException { ArrivedOtherwise: true })
            {
                // What the pieces hold together is not what the file was read as: the file that changed since, or the journey.
                if ((await next(0, cancellationToken).ConfigureAwait(false)).Whole != whole)
                {
                    throw changed();
                }

                throw;
            }
        }
        catch (Exception ended) when (KeptToGoOn(ended))
        {
            if (there > 0)
            {
                warn($"{to.Host}: {DiskSpace.Size(there)} of {DiskSpace.Size(whole.Length)} of '{relativePath}' are kept in '{toRoot}', and the next carrying of it goes on from there");
            }

            throw;
        }
        catch (Exception)
        {
            await DropAsync(to, toRoot, relativePath, warn, cancellationToken).ConfigureAwait(false);
            throw;
        }

        if (placed.LeftAside is { } aside)
        {
            warn($"{to.Host}: {aside}");
        }
    }

    /// <summary>
    /// How many of the file's first pieces the other side holds already, each proved by its hash: those a carrying whose
    /// connection was lost had sent.
    /// </summary>
    private static async Task<int> HeldAsync(
        SyncFilePiece first,
        Func<int, CancellationToken, Task<PiecesHeld>> hashes,
        ISyncTransport to,
        string toRoot,
        string relativePath,
        CancellationToken cancellationToken)
    {
        var there = (await to.BeginPiecesAsync(toRoot, relativePath, first.Whole, first.Bytes.Length, cancellationToken).ConfigureAwait(false)).Hashes;

        if (there.Count == 0)
        {
            return 0;
        }

        var here = (await hashes(there.Count, cancellationToken).ConfigureAwait(false)).Hashes;

        return there.Zip(here).TakeWhile(pair => string.Equals(pair.First, pair.Second, StringComparison.Ordinal)).Count();
    }

    /// <summary>
    /// Whether what a carrying had sent stays where it arrived once <paramref name="ended"/> ended it: its connection was lost, or
    /// it was stopped - which the side that holds the pieces cannot tell apart, and either is carried again. The next carrying of
    /// the same content proves each by its hash and goes on (<see cref="ISyncTransport.BeginPiecesAsync"/>); after any other end -
    /// a file that changed, a disk with no room, a refusal - they would only take room, and go.
    /// </summary>
    private static bool KeptToGoOn(Exception ended) => KnownCauses.Stop(ended) || HostOutages.UnreportedIn(ended) is not null;

    /// <summary>
    /// Whether what ended a request that puts a file in place - a file written whole (<see cref="ISyncTransport.WriteFileAsync"/>),
    /// or one placed from its pieces (<see cref="ISyncTransport.PlacePiecesAsync"/>) - proves nothing was put in its place: the
    /// landing refused it - what stood in the way (13) or the copy could not be written (3, <see cref="SyncRefusals.Unwritten"/>),
    /// each raised only before the file is in place - what was sent arrived or landed otherwise
    /// (<see cref="HarnessException.ArrivedOtherwise"/>), or the host never served the request
    /// (<see cref="HostOutages.NeverServed(Exception)"/>). Every other end - the
    /// connection lost, a stop that came while the answer was waited for, an answer this build cannot read, a defect there -
    /// may have come after the file was put in place.
    /// </summary>
    /// <param name="raised">What the request ended with.</param>
    public static bool PutNothing(Exception raised)
        => raised is HarnessException { ArrivedOtherwise: true } || Undone(raised);

    /// <summary>
    /// Whether what ended a request that removes files (<see cref="ISyncTransport.DeleteFilesAsync"/>) proves one it had not answered was not
    /// removed: the host refused its removal, or never served the request. Every other end - the connection lost, a stop that
    /// came while the answer was waited for, output that could be read here no more, a defect there - may have come after the
    /// file went, so whether it is there is untold.
    /// </summary>
    /// <param name="raised">What the request ended with.</param>
    public static bool RemovedNothing(Exception raised) => Undone(raised);

    /// <summary>
    /// Whether what ended a request that writes or removes a file of a copy proves it was not done: refused where the copy is -
    /// what stood in the way (13), or the machine's failure to do it (3, <see cref="SyncRefusals.Unwritten"/>,
    /// <see cref="SyncRefusals.Unremoved"/>), each raised only before it is done - or never served there
    /// (<see cref="HostOutages.NeverServed(Exception)"/>): not sent, as the wait for an earlier request ended first, or ended
    /// before an agent started.
    /// </summary>
    private static bool Undone(Exception raised)
        => raised is HarnessException { ExitCode: HarnessExit.Refused or LegExit.InputsMoved } || HostOutages.NeverServed(raised);

    /// <summary>
    /// The whole of one file of a tree, read a piece at a time into the bytes it holds, with whether it can be run: for a file whose reader holds it whole
    /// by its nature - a configuration it parses - and never for one that crosses on, which goes a piece at a time
    /// (<see cref="SendAsync"/>).
    /// </summary>
    /// <param name="from">How the tree is reached.</param>
    /// <param name="root">The tree's root.</param>
    /// <param name="relativePath">The file, relative to the root.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <exception cref="HarnessException">
    /// As <see cref="ISyncTransport.ReadFileAsync"/>; or the file changed while it was read (<see cref="SyncRefusals.ChangedAsRead"/>).
    /// </exception>
    public static async Task<SyncFileContent> ReadWholeAsync(ISyncTransport from, string root, string relativePath, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(from);

        var first = await from.ReadFileAsync(root, relativePath, 0, from.PieceBytes, cancellationToken).ConfigureAwait(false);

        if (first.IsWholeFile)
        {
            return new SyncFileContent(relativePath, first.Bytes, first.Executable);
        }

        var whole = first.Whole;
        var bytes = new byte[whole.Length];
        using var hash = FileContentHash.Running();
        var piece = first;
        var read = 0L;

        while (true)
        {
            if (piece.Length != whole.Length || piece.Bytes.Length == 0)
            {
                throw ChangedWhileRead(from, root, relativePath);
            }

            piece.Bytes.CopyTo(bytes.AsSpan((int)read));
            hash.Append(piece.Bytes);
            read += piece.Bytes.Length;

            if (read >= whole.Length)
            {
                break;
            }

            piece = await from.ReadFileAsync(root, relativePath, read, from.PieceBytes, cancellationToken).ConfigureAwait(false);
        }

        return string.Equals(hash.Content(), whole.Content, StringComparison.Ordinal)
            ? new SyncFileContent(relativePath, bytes, first.Executable)
            : throw ChangedWhileRead(from, root, relativePath);
    }

    /// <summary>What a whole read of a file that changed while it was read raises.</summary>
    private static HarnessException ChangedWhileRead(ISyncTransport from, string root, string relativePath)
        => SyncRefusals.ChangedAsRead($"'{relativePath}' changed in '{root}' on {from.Host} while it was read a piece at a time; read it again once it has settled.");

    /// <summary>
    /// What a clean-up after a carrying that stopped runs under - the one rule of it, for a stopped carrying's pieces
    /// (<see cref="DropAsync"/>) and for what a carry that stopped part way had written (<c>SyncService.TakeBackAsync</c>):
    /// nothing, where the stop had come before the clean-up began, for that stop - the one that may have ended the carrying -
    /// is what the clean-up answers, and is never what cuts it short; the command's stop otherwise, so one that comes while
    /// the clean-up waits for its host ends the wait at once.
    /// </summary>
    /// <param name="cancellationToken">The command's stop.</param>
    public static CancellationToken CleanUpUnder(CancellationToken cancellationToken)
        => cancellationToken.IsCancellationRequested ? CancellationToken.None : cancellationToken;

    /// <summary>
    /// Why a clean-up's request leaves nothing more of the clean-up worth asking, where it does: the host did not answer it -
    /// the request came to no report, its connection, ssh or machine lost or an end no waiting changes, told by what raised it
    /// (<see cref="HostOutages.UnreportedIn"/>), never by its code alone, which a host that answered in a shape this build
    /// cannot read ends in too - so it would not answer the next, each waiting for it again - or a stop came while it waited
    /// for the host. Said of the
    /// request, as <c>the removal of 'x' ...</c> goes on, ending with the host's failure in its own words as they came: where it
    /// is said decides how they end - a sentence through <see cref="ReportText.Sentence"/>, a clause inside another with no
    /// stop of their own.
    /// </summary>
    /// <param name="exception">What the request ended with.</param>
    /// <param name="stop">What the clean-up runs under (<see cref="CleanUpUnder"/>).</param>
    /// <returns>
    /// Why, or <see langword="null"/> for a request the host answered - by refusing it, or in a shape this build cannot read -
    /// whose next may still be answered.
    /// </returns>
    public static string? Unanswered(Exception exception, CancellationToken stop) => exception switch
    {
        OperationCanceledException when stop.IsCancellationRequested => "was stopped while it waited for the host",
        HarnessException unanswered when HostOutages.UnreportedIn(unanswered) is not null => $"was not answered: {unanswered.Message}",
        _ => null,
    };

    /// <summary>
    /// Removes what a carrying that stopped left aside of the file where it was going, under the one rule of a clean-up after
    /// a stop (<see cref="CleanUpUnder"/>): never cut short by the stop that ended the carrying, which is what leaves the
    /// pieces there, but by one that comes while it waits for the host. Where it fails too - the connection that stopped the
    /// carrying gone with it, or that later stop - the carrying's own failure is what is raised, and why its pieces stayed is
    /// told; the next carrying of the file clears them, its first piece beginning the file again, and removing the copy
    /// removes them with it.
    /// </summary>
    private static async Task DropAsync(ISyncTransport to, string toRoot, string relativePath, Action<string> warn, CancellationToken cancellationToken)
    {
        var stop = CleanUpUnder(cancellationToken);

        try
        {
            await to.DropPiecesAsync(toRoot, relativePath, stop).ConfigureAwait(false);
        }
        catch (Exception ex) when (WhyStayed(ex, stop) is { } why)
        {
            warn(
                $"{to.Host}: the pieces of '{relativePath}' sent to '{toRoot}' before carrying it stopped could not be removed there: "
                + $"{ReportText.Sentence(why)} {ClearedNext}");
        }
    }

    /// <summary>
    /// Why a stopped carrying's pieces stayed, where their removal ended so: the host did not answer it, or a stop came while
    /// it waited for the host - said of the removal, by the one reading of a clean-up's request (<see cref="Unanswered"/>) -
    /// or the host or the file system refused it, in its own words as they came, which the line saying it ends
    /// (<see cref="ReportText.Sentence"/>).
    /// </summary>
    /// <param name="exception">What the removal ended with.</param>
    /// <param name="stop">What the clean-up runs under (<see cref="CleanUpUnder"/>).</param>
    /// <returns>Why, or <see langword="null"/> for any other end, which is raised as it came.</returns>
    private static string? WhyStayed(Exception exception, CancellationToken stop)
        => Unanswered(exception, stop) is { } unanswered
            ? $"their removal {unanswered}"
            : KnownCauses.Answerable(exception) || KnownCauses.FileFailure(exception) ? exception.Message : null;
}
