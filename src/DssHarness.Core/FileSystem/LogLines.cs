using System.Globalization;
using System.Text;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// A place in a log, where one of its lines ends: how much of the log comes before it. The default is the log's start.
/// What a reader keeps to read on from where it stopped, and what a record beside the log says the log goes to.
/// </summary>
/// <param name="Bytes">How many bytes come before it.</param>
/// <param name="Lines">How many lines those bytes hold, so a line read after it is named by its number in the log.</param>
public readonly record struct LogPlace(long Bytes, int Lines);

/// <summary>
/// A log's id as a reader asked it (<see cref="Orchestration.EntryLogHead.NewLog"/>): the id the log said, or none - an earlier
/// release's log, which kept none, or no log at all. Said none is a value of its own: every reading names the id it asked,
/// so a reading never stands for one that was not asked.
/// </summary>
/// <param name="Said">The id the log said; null where it said none.</param>
public readonly record struct LogId(string? Said)
{
    /// <summary>A log that said no id.</summary>
    public static LogId None => default;

    /// <summary>
    /// The one owner of whether what is read of a log is the log's whose id it is taken under: the id asked before the
    /// lines are read - the id the reading names, given to <paramref name="read"/> - and again after them; where the two
    /// differ, the log was made again between the looks, and it is read again, so lines of a log made again are never
    /// taken under the id of the one read before it. A reading that goes on from a kept place tells a log made again
    /// before the first look by the id it gives (<see cref="LogLineMark.Same"/>). Constant cost: two looks at the id.
    /// </summary>
    /// <typeparam name="T">What is read.</typeparam>
    /// <param name="ask">Asks the log's id as it says it now.</param>
    /// <param name="read">Reads the log, as the log of the id it is given.</param>
    /// <returns>What was read, and the id the log said before and after it.</returns>
    public static (T Read, LogId Log) Steady<T>(Func<LogId> ask, Func<LogId, T> read)
    {
        ArgumentNullException.ThrowIfNull(ask);
        ArgumentNullException.ThrowIfNull(read);

        while (true)
        {
            var before = ask();
            var answer = read(before);

            if (ask() == before)
            {
                return (answer, before);
            }
        }
    }
}

/// <summary>
/// The line of a log that ends at a place a reader keeps (<see cref="LogPlace"/>), told by the log's id and the line's
/// bytes: where it begins and their digest, its line feed among them. Kept beside the place, it tells a log made again
/// since from the one read in constant cost: one the harness made again by its id, for every log the harness makes again
/// and a reader keeps a place in - an entry log, a step's stored stream - is a new log with an id of its own
/// (<see cref="Same"/>); one made otherwise, a line of which still ends at the place, by that line, which a line feed
/// there alone does not (<see cref="Check"/>) - that one line is read, never the log before it.
/// </summary>
/// <param name="Start">Where the line begins.</param>
/// <param name="Digest">The digest of its bytes, its line feed among them (<see cref="FileContentHash.Of(ReadOnlySpan{byte})"/>), as the reading that read them took it.</param>
/// <param name="Log">The id of the log the line was read in, asked before the line was read (<see cref="LogId.Steady{T}"/>).</param>
public readonly record struct LogLineMark(long Start, string Digest, LogId Log)
{
    /// <summary>The mark of <paramref name="line"/> - its bytes, its line feed among them - which begins at <paramref name="start"/> of the log <paramref name="log"/>.</summary>
    /// <param name="line">The line's bytes, as the reading read them.</param>
    /// <param name="start">Where it begins in its log.</param>
    /// <param name="log">The id of the log it was read in, asked before it was read.</param>
    public static LogLineMark Of(ReadOnlySpan<byte> line, long start, LogId log) => new(start, FileContentHash.Of(line), log);

    /// <summary>
    /// Raises where the log at <paramref name="path"/>, which says it is <paramref name="log"/> as a reading begins, is not
    /// the log this mark was read in: the two ids are not the same - another id, an id where the log said none before, or
    /// none where it said one - compared exactly.
    /// </summary>
    /// <param name="path">The log.</param>
    /// <param name="at">Where the line ends, as the reader kept it.</param>
    /// <param name="log">The log's id as it says it now.</param>
    /// <param name="holds">How many bytes the log holds, for what the refusal says.</param>
    /// <exception cref="LogCutException">The log is another than the one read.</exception>
    internal void Same(string path, LogPlace at, LogId log, Func<long> holds)
    {
        if (Log != log)
        {
            throw LogCutException.Anew(path, holds(), at.Bytes);
        }
    }

    /// <summary>
    /// Raises where the line of <paramref name="path"/> that ends at <paramref name="at"/> is not the one this mark tells:
    /// the log ends before it - as it is opened, or cut as the line is read - or the bytes from where the line began are
    /// others - the log was made again since. Those bytes alone are read: the one owner of whether the log still reaches the
    /// place.
    /// </summary>
    /// <param name="fileSystem">The file system it is read through.</param>
    /// <param name="path">The log.</param>
    /// <param name="at">Where the line ends, as the reader kept it.</param>
    /// <exception cref="LogCutException">The log ends before <paramref name="at"/> - or is not there - or the line there is not this one.</exception>
    internal void Check(IFileSystem fileSystem, string path, LogPlace at)
    {
        using var stream = LogLines.Opened(path, at.Bytes, () => fileSystem.OpenRead(path));
        var holds = stream.Length;

        if (holds < at.Bytes)
        {
            throw LogCutException.At(path, holds, at.Bytes);
        }

        if (Start < 0 || Start >= at.Bytes)
        {
            throw LogCutException.Other(path, holds, at.Bytes);
        }

        var line = new byte[at.Bytes - Start];
        stream.Seek(Start, SeekOrigin.Begin);
        var given = stream.ReadAtLeast(line, line.Length, throwOnEndOfStream: false);

        if (given < line.Length)
        {
            throw LogCutException.At(path, Start + given, at.Bytes);
        }

        if (!string.Equals(FileContentHash.Of(line), Digest, StringComparison.Ordinal))
        {
            throw LogCutException.Other(path, holds, at.Bytes);
        }
    }
}

/// <summary>Takes a piece of a log's bytes as a reading reads it (<see cref="LogLines.Read"/>), in the order the log holds them.</summary>
/// <param name="piece">The bytes; only while the call lasts.</param>
public delegate void LogBytesGiven(ReadOnlySpan<byte> piece);

/// <summary>
/// The bytes a reading of a log read, held in the pieces it read them in - never one array, so no reading is bounded by
/// what one array holds: what a reader that copies the log keeps of a reading of it, handed to the reading that fills it.
/// </summary>
public sealed class LogBytesKept
{
    private readonly List<byte[]> _pieces = [];

    /// <summary>How many bytes are kept.</summary>
    public long Length { get; private set; }

    /// <summary>Keeps <paramref name="piece"/>, after what is kept.</summary>
    /// <param name="piece">The bytes the reading read next.</param>
    public void Give(ReadOnlySpan<byte> piece)
    {
        if (piece.Length > 0)
        {
            _pieces.Add(piece.ToArray());
            Length += piece.Length;
        }
    }

    /// <summary>Keeps nothing: a reading that begins again fills it anew.</summary>
    public void Clear()
    {
        _pieces.Clear();
        Length = 0;
    }

    /// <summary>Keeps the first <paramref name="length"/> bytes alone: what the reading read past its last whole line goes.</summary>
    /// <param name="length">How many bytes stay.</param>
    public void Keep(long length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(length, Length);

        while (Length > length)
        {
            var last = _pieces[^1];
            var over = Length - length;

            if (over >= last.Length)
            {
                _pieces.RemoveAt(_pieces.Count - 1);
                Length -= last.Length;
            }
            else
            {
                _pieces[^1] = last[..(last.Length - (int)over)];
                Length = length;
            }
        }
    }

    /// <summary>Gives every byte kept to <paramref name="write"/>, piece by piece, in order.</summary>
    /// <param name="write">Takes each piece.</param>
    public void WriteTo(LogBytesGiven write)
    {
        ArgumentNullException.ThrowIfNull(write);

        foreach (var piece in _pieces)
        {
            write(piece);
        }
    }
}

/// <summary>
/// The bytes of the line a reading of a log read last, from the pieces the reading gives (<see cref="LogBytesGiven"/>):
/// what was read before that line's start is let go as each line is read, so what is held is that line and what the
/// reading read past it alone - never the reading whole - and the line's mark is taken of its own bytes
/// (<see cref="LogLineMark.Of"/>) however long the reading.
/// </summary>
/// <param name="from">Where in the log the reading begins: the place of the first byte it gives.</param>
internal sealed class LogLastLine(long from)
{
    private byte[] _held = [];

    // The first byte of _held still held, how many of _held's bytes were given, and where in the log _held[0] stands.
    private int _first;
    private int _given;
    private long _at = from;

    /// <summary>The most bytes held at once: the measure a row holds the reading to.</summary>
    internal long HeldAtMost { get; private set; }

    /// <summary>Takes the next piece the reading read.</summary>
    /// <param name="piece">The bytes.</param>
    public void Give(ReadOnlySpan<byte> piece)
    {
        if (_given + piece.Length > _held.Length)
        {
            // What is held moves to the start, into a larger array where it would not fit beside the piece: each byte moves
            // only as the array fills, so the moves are linear in what is read.
            var held = _given - _first;
            var room = held + piece.Length > _held.Length ? new byte[Math.Max(_held.Length * 2, held + piece.Length)] : _held;
            Array.Copy(_held, _first, room, 0, held);
            _held = room;
            _at += _first;
            _first = 0;
            _given = held;
        }

        piece.CopyTo(_held.AsSpan(_given));
        _given += piece.Length;
        HeldAtMost = Math.Max(HeldAtMost, _given - _first);
    }

    /// <summary>Lets go of every byte before <paramref name="start"/>, where the line read next begins.</summary>
    /// <param name="start">Where in the log the line begins.</param>
    public void Begins(long start) => _first = checked((int)(start - _at));

    /// <summary>The mark of the line that begins at <paramref name="start"/> and ends at <paramref name="end"/>, of its bytes as read.</summary>
    /// <param name="start">Where it begins.</param>
    /// <param name="end">Where it ends, its line feed counted.</param>
    /// <param name="log">The id of the log it was read in, asked before it was read.</param>
    public LogLineMark Mark(long start, long end, LogId log)
        => LogLineMark.Of(_held.AsSpan(checked((int)(start - _at)), checked((int)(end - start))), start, log);
}

/// <summary>What a line of a log is to whoever reads the log, by the one rule of which lines of it are whole (<see cref="LogLines"/>).</summary>
public enum LogLineKind
{
    /// <summary>Whole: a line feed ended it, and it holds no NUL.</summary>
    Whole,

    /// <summary>
    /// Never whole, with nothing whole after it: what a writer that stopped part way or a power loss left at the log's end, or
    /// one being written now. Read as no record, and cut by the next writer.
    /// </summary>
    SetAside,

    /// <summary>
    /// Holding a NUL where the log's writer put a whole line: no end of a writer leaves it, so something other than its writer
    /// changed the log (<see cref="LogLines.Damage"/>).
    /// </summary>
    Damaged,
}

/// <summary>One line of a log, read as bytes: its text, what it is, and where the log is whole to.</summary>
/// <param name="Text">The line, without the line feed that ended it; of one that is not whole, what comes up to its first NUL, which it ends in.</param>
/// <param name="Kind">Whether it is whole, and what it is where it is not.</param>
/// <param name="Whole">Where the log's whole lines end, this one counted where it is whole: its own end, or the beginning of one that is not.</param>
public readonly record struct LogLine(string Text, LogLineKind Kind, LogPlace Whole);

/// <summary>
/// A log that does not hold the lines another record says it does: it ends before the place those lines end at, no line
/// of it ends there, the line that ends there is not the one a reader kept, or the log is another, made again since
/// (<see cref="LogLineMark"/>). Raised before
/// anything of it is changed, for that alone, so a caller that knows what the log is
/// refuses it in its own words, never taking a disk's failure for it.
/// </summary>
public sealed class LogCutException : IOException
{
    private LogCutException(string message, string path, long holds, long asked, bool missing = false)
        : base(message)
    {
        Path = path;
        Holds = holds;
        Asked = asked;
        Missing = missing;
    }

    /// <summary>The log.</summary>
    public string Path { get; }

    /// <summary>How many bytes it holds.</summary>
    public long Holds { get; }

    /// <summary>The byte its lines were said to end at.</summary>
    public long Asked { get; }

    /// <summary>
    /// Whether the log was not there at all, as what opened it, to read or to append, found it (<see cref="LogLines.Opened"/>):
    /// the one word of it, so whoever refuses the log says it is not there, or was cut, without a look of its own that could
    /// find otherwise.
    /// </summary>
    public bool Missing { get; }

    /// <summary>
    /// <paramref name="path"/>, which holds <paramref name="holds"/> bytes, has no line that ends at byte
    /// <paramref name="asked"/>: it ends before it, or the byte before it is no line feed.
    /// </summary>
    /// <param name="path">The log.</param>
    /// <param name="holds">How many bytes it holds.</param>
    /// <param name="asked">The byte its lines were said to end at.</param>
    internal static LogCutException At(string path, long holds, long asked)
        => new(
            holds < asked
                ? string.Create(CultureInfo.InvariantCulture, $"'{path}' holds {holds} bytes, and its lines are said to go to byte {asked}: something cut it.")
                : string.Create(CultureInfo.InvariantCulture, $"No line of '{path}' ends at byte {asked}, where its lines are said to end: something other than its writer wrote it."),
            path,
            holds,
            asked);

    /// <summary>
    /// <paramref name="path"/>, whose lines are said to go to byte <paramref name="asked"/>, is not there
    /// (<see cref="Missing"/>): it holds no byte of them, said as of one cut to none.
    /// </summary>
    /// <param name="path">The log.</param>
    /// <param name="asked">The byte its lines were said to end at, past 0.</param>
    internal static LogCutException Gone(string path, long asked)
        => new(At(path, 0, asked).Message, path, 0, asked, missing: true);

    /// <summary>
    /// <paramref name="path"/>, which holds <paramref name="holds"/> bytes, ends a line at byte <paramref name="asked"/>
    /// that is not the one a reader kept there (<see cref="LogLineMark.Check"/>): it was made again since.
    /// </summary>
    /// <param name="path">The log.</param>
    /// <param name="holds">How many bytes it holds.</param>
    /// <param name="asked">The byte the line kept ends at.</param>
    internal static LogCutException Other(string path, long holds, long asked)
        => new(
            string.Create(CultureInfo.InvariantCulture, $"The line of '{path}' that ends at byte {asked} is not the one read there: something other than its writer made it again."),
            path,
            holds,
            asked);

    /// <summary>
    /// <paramref name="path"/>, which holds <paramref name="holds"/> bytes, is another log than the one read to byte
    /// <paramref name="asked"/>: its id is not that one's (<see cref="LogLineMark.Same"/>) - it was made again since.
    /// </summary>
    /// <param name="path">The log.</param>
    /// <param name="holds">How many bytes it holds.</param>
    /// <param name="asked">The byte the log read was read to.</param>
    internal static LogCutException Anew(string path, long holds, long asked)
        => new(
            string.Create(CultureInfo.InvariantCulture, $"'{path}' is another log than the one read to byte {asked}: it was made again since."),
            path,
            holds,
            asked);
}

/// <summary>
/// The lines of a log - UTF-8, each ended by a line feed alone, as <see cref="Agents.AppendLog"/> writes every one -
/// split from its bytes a piece at a time, never the whole log at once, each with the place it ends at: so a reader reads a
/// part of a log alone, and goes on later from where it stopped. The one splitter of a log's bytes; a file of text in an
/// encoding of its own is read by <see cref="FileLines"/>.
/// </summary>
/// <remarks>
/// <para>
/// The one owner, too, of which lines of a log are whole, for its readers (<see cref="Read"/>) and its writer
/// (<see cref="EndOfWhole"/>) alike. A line is whole where a line feed ended it and it holds no NUL: no writer of a log writes
/// one (<see cref="Agents.AppendLog"/>), and a file system shows a byte that never reached the disk as one. A writer that
/// stopped part way leaves half a line; a power loss leaves a line whose last page reached the disk and an earlier one did
/// not, its line feed there and NULs in it, however few bytes it is - a line crosses a page wherever it happens to begin.
/// </para>
/// <para>
/// Where each line of the log is put on the disk before the next is written, only the last can be such a line: lines never
/// whole at the log's end are set aside, and one with a whole line after it is damage, for its writer went on from it. Where
/// the lines are put on the disk a batch at a time, the batch's pages reach it in any order, so nothing from the first NUL on
/// is known to be whole, however whole it looks, and all of it is set aside. Of lines another record says the log holds, none
/// is ever set aside: they were on the disk before it said so.
/// </para>
/// </remarks>
internal static class LogLines
{
    /// <summary>Why a line that is <see cref="LogLineKind.Damaged"/> is none of its log's, in a refusal's words.</summary>
    public const string Damage = "it holds a NUL, which no line of a log holds";

    /// <summary>How many bytes of a log are read at a time, from its end backwards, looking for the end of its last whole line (<see cref="EndOfWhole"/>).</summary>
    internal const int ScanChunk = 4096;

    /// <summary>How many bytes are read at a time: a piece, whatever a line's length - for every reader of a log's bytes that reads them by pieces.</summary>
    internal const int Piece = 1 << 16;

    /// <summary>Fills <paramref name="buffer"/> with the bytes that begin at <paramref name="at"/>, as many as are there.</summary>
    /// <param name="at">Where the bytes begin.</param>
    /// <param name="buffer">Where they go.</param>
    /// <returns>How many there were; none at the log's end.</returns>
    internal delegate int Bytes(long at, Span<byte> buffer);

    /// <summary>
    /// The lines of <paramref name="path"/> from <paramref name="from"/> on, up to byte <paramref name="through"/> where one
    /// is given, in order, read as they are asked for: the bytes before and after them are never read, save the one line
    /// feed before <paramref name="from"/>, which says a line ends there.
    /// </summary>
    /// <param name="fileSystem">The file system it is read through.</param>
    /// <param name="path">The log.</param>
    /// <param name="from">Where the reading begins; the log's start where none is given.</param>
    /// <param name="through">The byte the last line read ends at, as another record says it; null reads to the log's end.</param>
    /// <param name="batched">Whether the log's lines are put on the disk a batch at a time, and not each before the next.</param>
    /// <param name="given">Takes each piece of the log's bytes as it is read, in order from <paramref name="from"/> on, so a reader keeps the bytes its lines were read from with no second open; null where none does.</param>
    /// <returns>Each whole line, with where it ends; last, where there is one, the first that is not, which says what it is (see the remarks).</returns>
    /// <exception cref="LogCutException">No line of the log ends at <paramref name="from"/> or at <paramref name="through"/> - or, where either names any of its bytes, it is not there (<see cref="Opened"/>).</exception>
    public static IEnumerable<LogLine> Read(IFileSystem fileSystem, string path, LogPlace from = default, long? through = null, bool batched = false, LogBytesGiven? given = null)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentOutOfRangeException.ThrowIfNegative(from.Bytes);
        ArgumentOutOfRangeException.ThrowIfLessThan(through ?? from.Bytes, from.Bytes);

        return Judged(Part(fileSystem, path, from, through, given), from, said: through is not null, batched);
    }

    /// <summary>
    /// The lines of the log open in <paramref name="file"/> from its start up to byte <paramref name="through"/>, by the same
    /// rule, read through what is open: for a writer that reads what it holds, which no second open of the log's path could
    /// find gone or another.
    /// </summary>
    /// <param name="file">The log, open.</param>
    /// <param name="path">The log's path, for what a refusal names.</param>
    /// <param name="through">The byte the last line read ends at.</param>
    /// <returns>Each whole line, with where it ends; last, where there is one, the first that is not.</returns>
    /// <exception cref="LogCutException">No line of the log ends at <paramref name="through"/>.</exception>
    public static IEnumerable<LogLine> ReadOpen(IAppendFile file, string path, long through)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentOutOfRangeException.ThrowIfNegative(through);

        return Judged(UpTo(Split((at, buffer) => Given(file, at, buffer), through: through), path, default, through, () => file.Length), default, said: true, batched: false);
    }

    /// <summary>Fills <paramref name="buffer"/> with the bytes of <paramref name="file"/>, open, that begin at <paramref name="at"/>, as many as it holds: how a log its writer holds gives its bytes (<see cref="Bytes"/>).</summary>
    /// <param name="file">The log, open.</param>
    /// <param name="at">Where the bytes begin.</param>
    /// <param name="buffer">Where they go.</param>
    /// <returns>How many there were; none at the log's end.</returns>
    internal static int Given(IAppendFile file, long at, Span<byte> buffer)
    {
        var read = (int)Math.Clamp(file.Length - at, 0, buffer.Length);
        file.ReadExactlyAt(at, buffer[..read]);
        return read;
    }

    /// <summary>
    /// The log at <paramref name="path"/>, opened as <paramref name="open"/> opens it: one that is not there where another
    /// record, or an earlier reading, says it holds bytes is raised as cut, and gone (<see cref="LogCutException.Missing"/>) -
    /// the one owner of that, for the readers of a log and its writers alike. A place held made once that was removed stays
    /// what it is (<see cref="PlaceRemovedException"/>), and a log nothing says any byte of is raised as the file system raises it.
    /// </summary>
    /// <param name="path">The log.</param>
    /// <param name="said">How many bytes it is said to hold.</param>
    /// <param name="open">Opens it.</param>
    /// <exception cref="LogCutException">It is said to hold bytes, and it is not there.</exception>
    internal static T Opened<T>(string path, long said, Func<T> open)
    {
        try
        {
            return open();
        }
        catch (Exception gone) when (said > 0 && gone is FileNotFoundException or DirectoryNotFoundException and not PlaceRemovedException)
        {
            throw LogCutException.Gone(path, said);
        }
    }

    /// <summary>
    /// How many bytes of a log its whole lines hold, by the same rule: where its next writer begins, cutting what comes after.
    /// Read backwards from the log's end a chunk at a time, no further than the beginning of its last whole line, however long
    /// the log - save one written a batch at a time, which is looked through from its start for its first NUL.
    /// </summary>
    /// <param name="bytes">Gives the log's bytes, each asked for among the first <paramref name="length"/>.</param>
    /// <param name="length">How many bytes the log holds.</param>
    /// <param name="batched">Whether its lines are put on the disk a batch at a time.</param>
    internal static long EndOfWhole(Bytes bytes, long length, bool batched)
    {
        var buffer = new byte[ScanChunk];
        var end = batched ? FirstNul(bytes, length) : length;

        // Where the line looked at ends, once its line feed is met: whole where the one before it is met with no NUL between.
        long? ended = null;

        while (end > 0)
        {
            var start = Math.Max(0, end - buffer.Length);
            var rest = buffer.AsSpan(0, (int)(end - start));

            _ = bytes(start, rest);

            while (rest.LastIndexOfAny((byte)'\n', (byte)0) is var at and >= 0)
            {
                if (rest[at] == 0)
                {
                    ended = null;
                }
                else if (ended is { } whole)
                {
                    return whole;
                }
                else
                {
                    ended = start + at + 1;
                }

                rest = rest[..at];
            }

            end = start;
        }

        return ended ?? 0;
    }

    /// <summary>Where the first NUL among a log's first <paramref name="length"/> bytes is, read from its start a piece at a time; <paramref name="length"/> where they hold none.</summary>
    private static long FirstNul(Bytes bytes, long length)
    {
        var buffer = new byte[Piece];

        for (var at = 0L; at < length;)
        {
            var piece = buffer.AsSpan(0, (int)Math.Min(buffer.Length, length - at));

            _ = bytes(at, piece);

            if (piece.IndexOf((byte)0) is var nul and >= 0)
            {
                return at + nul;
            }

            at += piece.Length;
        }

        return length;
    }

    /// <summary>
    /// Each whole line of <paramref name="lines"/>, then the first that is not, as the rule says it (see the remarks): set aside
    /// where nothing whole follows it, which is looked for only where each line was on the disk before the next was written.
    /// </summary>
    /// <param name="lines">The lines read, in order, each with where it ends.</param>
    /// <param name="from">Where the first begins.</param>
    /// <param name="said">Whether another record says the log holds them.</param>
    /// <param name="batched">As <see cref="Read"/>'s.</param>
    private static IEnumerable<LogLine> Judged(IEnumerable<(string Text, bool Ended, LogPlace Ends)> lines, LogPlace from, bool said, bool batched)
    {
        var whole = from;
        var damaged = said;
        string? never = null;

        foreach (var (text, ended, ends) in lines)
        {
            var nul = text.IndexOf('\0', StringComparison.Ordinal);

            if (never is null && ended && nul < 0)
            {
                whole = ends;
                yield return new LogLine(text, LogLineKind.Whole, whole);
            }
            else if (never is null)
            {
                never = nul < 0 ? text : text[..(nul + 1)];

                if (said || batched)
                {
                    break;
                }
            }
            else if (ended && nul < 0)
            {
                damaged = true;
                break;
            }
        }

        if (never is not null)
        {
            yield return new LogLine(never, damaged ? LogLineKind.Damaged : LogLineKind.SetAside, whole);
        }
    }

    /// <summary>The lines <paramref name="bytes"/> gives from <paramref name="from"/> on, up to byte <paramref name="through"/> where one is given: whoever holds the log open gives its bytes.</summary>
    /// <param name="bytes">Gives the log's bytes.</param>
    /// <param name="from">Where the reading begins, a line's end.</param>
    /// <param name="through">The byte the reading ends at; null reads until no byte is given.</param>
    /// <returns>Each line, whether a line feed ended it, and where it ends - or, of a last one none ended, where it begins.</returns>
    internal static IEnumerable<(string Text, bool Ended, LogPlace Ends)> Split(Bytes bytes, LogPlace from = default, long? through = null)
    {
        var buffer = new byte[Piece];
        using var begun = new MemoryStream();
        var whole = from;
        var at = from.Bytes;

        while (true)
        {
            var room = through is { } end ? (int)Math.Min(buffer.Length, end - at) : buffer.Length;
            var read = room == 0 ? 0 : bytes(at, buffer.AsSpan(0, room));

            if (read == 0)
            {
                break;
            }

            var line = 0;

            for (int feed; (feed = Array.IndexOf(buffer, (byte)'\n', line, read - line)) >= 0; line = feed + 1)
            {
                var text = TextOf(begun, buffer.AsSpan(line, feed - line), first: whole == default);
                whole = new LogPlace(at + feed + 1, whole.Lines + 1);
                yield return (text, true, whole);
            }

            begun.Write(buffer, line, read - line);
            at += read;
        }

        if (begun.Length > 0)
        {
            yield return (TextOf(begun, [], first: whole == default), false, whole);
        }
    }

    private static IEnumerable<(string Text, bool Ended, LogPlace Ends)> Part(IFileSystem fileSystem, string path, LogPlace from, long? through, LogBytesGiven? given)
    {
        using var stream = Opened(path, through ?? from.Bytes, () => fileSystem.OpenRead(path));

        if (from.Bytes > 0)
        {
            stream.Seek(from.Bytes - 1, SeekOrigin.Begin);

            if (stream.ReadByte() != '\n')
            {
                throw LogCutException.At(path, stream.Length, from.Bytes);
            }
        }

        var read = from.Bytes;

        // Read to where its lines were said to end, it holds what its own length says; one that gave less holds what it gave.
        foreach (var line in UpTo(Split((_, buffer) => Given(stream, buffer, ref read, given), from, through), path, from, through, () => read < through ? read : stream.Length))
        {
            yield return line;
        }
    }

    /// <summary>
    /// <paramref name="lines"/>, read up to byte <paramref name="through"/> where one is given, held to end there: where none
    /// of them does, the log is cut (<see cref="LogCutException.At"/>), and the line no feed ended is never given.
    /// </summary>
    /// <param name="lines">The lines read, in order.</param>
    /// <param name="path">The log.</param>
    /// <param name="from">Where the first begins.</param>
    /// <param name="through">The byte the last is said to end at; null where nothing says one.</param>
    /// <param name="holds">How many bytes the log holds, asked only where it is refused.</param>
    private static IEnumerable<(string Text, bool Ended, LogPlace Ends)> UpTo(IEnumerable<(string Text, bool Ended, LogPlace Ends)> lines, string path, LogPlace from, long? through, Func<long> holds)
    {
        var whole = from;

        foreach (var line in lines)
        {
            whole = line.Ends;

            if (line.Ended || through is null)
            {
                yield return line;
            }
        }

        if (through is { } end && whole.Bytes != end)
        {
            throw LogCutException.At(path, holds(), end);
        }
    }

    /// <summary>Reads what <paramref name="stream"/> gives next into <paramref name="buffer"/>, counted in <paramref name="read"/> and handed to <paramref name="kept"/> where one keeps it.</summary>
    private static int Given(Stream stream, Span<byte> buffer, ref long read, LogBytesGiven? kept)
    {
        var given = stream.Read(buffer);
        read += given;
        kept?.Invoke(buffer[..given]);
        return given;
    }

    /// <summary>
    /// One line's text: what <paramref name="begun"/> holds of it from the pieces before, which is emptied, and
    /// <paramref name="rest"/>. A byte order mark at the log's start, which an editor that saved the log again writes, is none
    /// of its first line.
    /// </summary>
    private static string TextOf(MemoryStream begun, ReadOnlySpan<byte> rest, bool first)
    {
        var bytes = rest;

        if (begun.Length > 0)
        {
            begun.Write(rest);
            bytes = begun.GetBuffer().AsSpan(0, (int)begun.Length);
            begun.SetLength(0);
        }

        return Encoding.UTF8.GetString(first && bytes.StartsWith(Encoding.UTF8.Preamble) ? bytes[Encoding.UTF8.Preamble.Length..] : bytes);
    }
}
