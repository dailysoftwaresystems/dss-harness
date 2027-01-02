using System.Globalization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Sync;

/// <summary>
/// The pieces of one thing on its way into a copy - a file of the tree (<see cref="ISyncTransport.WritePieceAsync"/>), or the
/// pack of its history (<see cref="Git.IGitClient.ReceiveHistoryAsync"/>) - kept in a directory held from the copy's root until
/// the whole of it has arrived: the one owner of how a piece is kept, how what arrived is read, and how the pieces are
/// joined. Each piece is a file of its own, named by where it ends, written whole and at once as every write into a copy is
/// (<see cref="HeldDirectory.Write"/>): never through a link, and never part written, so a piece is all there or not there at
/// all, however its writing stopped. A piece follows what arrived where the one before it ends where it starts, which one
/// look at that name tells, however many pieces arrived before.
/// </summary>
/// <param name="said">What the pieces make, as a refusal names it: a file's path, quoted, or "the history".</param>
/// <param name="into">The copy they are sent to.</param>
/// <param name="whole">What they make together, in a word: "file" or "pack".</param>
internal sealed class ArrivingPieces(string said, string into, string whole)
{
    /// <summary>
    /// Keeps <paramref name="piece"/>, the bytes from <paramref name="offset"/> on, in the directory <paramref name="hold"/>
    /// holds: the first begins the whole again, and whatever an earlier carrying of it left there is no part of this one.
    /// </summary>
    /// <param name="offset">How many bytes come before the piece.</param>
    /// <param name="piece">The bytes, never none.</param>
    /// <param name="hold">Holds the directory the pieces are kept in, made where it is not there; asked once the piece is found to hold some.</param>
    /// <exception cref="HarnessException">
    /// The piece holds nothing - the two ends are different builds - or does not follow what arrived before it, what arrived
    /// otherwise than it was sent (<see cref="SyncServe.ArrivedOtherwise"/>): nothing of it is kept.
    /// </exception>
    public void Keep(long offset, ReadOnlyMemory<byte> piece, Func<HeldDirectory> hold)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentNullException.ThrowIfNull(hold);

        // Named by where it ends, a piece of nothing would take the name of the one before it, and stand for it.
        if (piece.IsEmpty)
        {
            throw SyncServe.DifferentBuilds($"A piece of {said} sent to '{into}' holds nothing, and every piece of a {whole} holds some of it. The two ends are different builds.");
        }

        using var pieces = hold();

        if (offset == 0)
        {
            pieces.Empty();
        }
        else if (pieces.KindOf(NameOf(offset)) != PathKind.File)
        {
            // Refused rather than kept where it landed: a whole with a piece lost, or one out of its turn, is none anybody sent
            // - what arrived otherwise than it was sent, never a command's failure (SyncServe.ArrivedOtherwise).
            throw SyncServe.ArrivedOtherwise(
                $"A piece of {said} sent to '{into}' did not follow what arrived before it: it starts at byte "
                + $"{offset.ToString(CultureInfo.InvariantCulture)}, and {ReportText.Counted(Arrived(pieces).Bytes, "byte")} "
                + "had arrived. Nothing of it was kept.");
        }

        pieces.Write(NameOf(offset + piece.Length), stream => stream.Write(piece.Span));
    }

    /// <summary>
    /// The directory <paramref name="directory"/> below <paramref name="top"/> held, or <see langword="null"/> where nothing is
    /// there, or nothing at <paramref name="top"/> yet: none arrived. A file where one of them is to be is no such thing, and is raised.
    /// </summary>
    /// <param name="files">Holds it.</param>
    /// <param name="top">The directory it is held from, no link below it gone through.</param>
    /// <param name="directory">The directory.</param>
    public static HeldDirectory? HeldIfThere(IFileSystem files, string top, string directory)
    {
        ArgumentNullException.ThrowIfNull(files);

        try
        {
            return files.Hold(top, directory, make: false);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException and not NoDirectoryOnTheWayException)
        {
            return null;
        }
    }

    /// <summary>
    /// The hash of each piece kept in <paramref name="pieces"/> of a whole of <paramref name="length"/> bytes parted every
    /// <paramref name="pieceBytes"/>, from its start and as far as each is there and holds what its name says, read now; what is
    /// there beside them - a piece past one that is missing, one parted otherwise - is removed, for it follows nothing.
    /// </summary>
    /// <param name="pieces">The directory they are kept in, held.</param>
    /// <param name="length">How many bytes the whole holds.</param>
    /// <param name="pieceBytes">How many bytes each piece but the last holds.</param>
    /// <param name="cancellationToken">Stops the reading between pieces.</param>
    public static PiecesHeld Held(HeldDirectory pieces, long length, int pieceBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pieces);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pieceBytes);

        var hashes = new List<string>();
        var names = new HashSet<string>(StringComparer.Ordinal);

        for (var start = 0L; start < length;)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var end = Math.Min(length, start + pieceBytes);
            var name = NameOf(end);

            if (pieces.KindOf(name) != PathKind.File)
            {
                break;
            }

            using (var read = pieces.OpenRead(name))
            {
                if (read.Length != end - start)
                {
                    break;
                }

                hashes.Add(FileContentHash.OfStream(read));
            }

            names.Add(name);
            start = end;
        }

        foreach (var entry in pieces.Entries().Where(entry => !names.Contains(entry.Said)))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (entry.Kind == PathKind.Directory)
            {
                pieces.DeleteDirectory(entry, cancellationToken);
            }
            else
            {
                pieces.DeleteFile(entry);
            }
        }

        return new PiecesHeld(hashes);
    }

    /// <summary>
    /// The pieces kept in <paramref name="pieces"/>, in the order they follow, and how many bytes of the whole they hold from
    /// its start: each must hold exactly the bytes between the end of the one before it and its own, or they are no whole sent.
    /// </summary>
    /// <param name="pieces">The directory they are kept in, held.</param>
    /// <exception cref="HarnessException">
    /// One is named as no piece is, or does not hold what its name says: what arrived otherwise than it was sent
    /// (<see cref="SyncServe.ArrivedOtherwise"/>).
    /// </exception>
    /// <remarks>
    /// A name the system gives as bytes that are no UTF-8 is no piece's - each is named by its digits - and is never asked
    /// for by what it reads as, which names another entry or none: said by its bytes (<see cref="HeldName.Said"/>) and
    /// refused before any piece is opened. A name is read as a piece's before what it names is opened.
    /// </remarks>
    public (IReadOnlyList<string> Names, long Bytes) Arrived(HeldDirectory pieces)
    {
        ArgumentNullException.ThrowIfNull(pieces);

        var entries = pieces.Entries();

        if (entries.FirstOrDefault(entry => !entry.Told) is { } untold)
        {
            throw SyncServe.ArrivedOtherwise(
                $"What is kept of {said} in '{into}' until the rest of it arrives is no {whole} sent: '{untold.Said}' is named "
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

        HarnessException NotFollowing(string name) => SyncServe.ArrivedOtherwise(
            $"What is kept of {said} in '{into}' until the rest of it arrives is no {whole} sent: '{name}' does not "
            + $"follow the {ReportText.Counted(bytes, "byte")} before it. Send it again from its start.");
    }

    /// <summary>
    /// Copies the pieces <paramref name="names"/>, as <see cref="Arrived"/> gave them, out of <paramref name="pieces"/> into
    /// <paramref name="joined"/>, in the order they follow: the whole they make, each piece read through the held directory.
    /// </summary>
    /// <param name="pieces">The directory they are kept in, held.</param>
    /// <param name="names">The pieces, in order.</param>
    /// <param name="joined">What the whole is written to: a file made new beside where it is put (<see cref="UnfollowedFiles"/>).</param>
    public static void Join(HeldDirectory pieces, IReadOnlyList<string> names, Stream joined)
    {
        ArgumentNullException.ThrowIfNull(pieces);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(joined);

        foreach (var name in names)
        {
            using var read = pieces.OpenRead(name);
            read.CopyTo(joined);
        }
    }

    /// <summary>A piece's name: where it ends, in digits enough for any length, so the pieces sort in the order they follow.</summary>
    private static string NameOf(long end) => end.ToString("D19", CultureInfo.InvariantCulture);
}
