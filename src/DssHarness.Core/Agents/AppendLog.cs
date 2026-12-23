using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Agents;

/// <summary>
/// One file of lines, appended: a line is written whole and on the disk before the next is taken (<see cref="Append"/>) -
/// or, for a writer that puts its lines on the disk a batch at a time, written whole and handed to the system before the
/// next is taken, and on the disk at the batch's <see cref="Flush"/> (<see cref="Write"/>) - so a file whose writer was
/// killed ends at its last whole line, and one opened again begins there, whatever a torn write left.
/// </summary>
/// <remarks>
/// <para>
/// The seam both records of a step hang off: the stored stream's events and a stored conversation's turns are the
/// same kind of thing, lines that only grow and must never tear. The file is reached through
/// <see cref="IFileSystem.OpenForAppend"/>, and every append takes the one lock the log has, so two writers in this
/// process never interleave their lines.
/// </para>
/// <para>
/// A line holds no line break of its own: a record cut after a break inside it would be taken back as half a record that
/// looks whole. Nor does it hold a NUL, which a file system shows where a byte never reached the disk, so that one in the
/// file says what a power loss left - JSON escapes it, as every control character. A line that holds either is refused before
/// anything is written.
/// </para>
/// <para>
/// A power loss leaves of a log what had not reached the disk: of one whose every line is put there before the next
/// (<see cref="Append"/>), part of its last line, of one written a batch at a time (<see cref="Write"/>) any part of its last
/// batch - and in either the file can come back with its size, its last line feed and NULs before it, where an earlier page
/// never landed. Which lines are whole is <see cref="LogLines"/>'s one rule, its readers' and this opening's alike: the opening
/// cuts whatever comes after them.
/// </para>
/// </remarks>
internal sealed class AppendLog : IDisposable
{
    private readonly IAppendFile _file;
    private readonly Lock _gate = new();

    /// <summary>Whether a line was written since the last flush (<see cref="Write"/>), which the next flush puts on the disk.</summary>
    private bool _unflushed;

    /// <summary>Whether a flush its writer asked met a failure: the writer heard it then, and the close never raises it again.</summary>
    private bool _flushMet;

    private AppendLog(IAppendFile file, string path)
    {
        _file = file;
        FilePath = path;
    }

    /// <summary>The log's own file.</summary>
    public string FilePath { get; }

    /// <summary>
    /// Opens <paramref name="path"/> for appending, taking back what a killed writer or a power loss left after its last whole
    /// line (<see cref="LogLines.EndOfWhole"/>): a torn line, one a page of which never reached the disk, or, of a log written a
    /// batch at a time, whatever comes from its first NUL on.
    /// </summary>
    /// <param name="fileSystem">The file system the log is kept on.</param>
    /// <param name="path">The log's own path, its directory already there.</param>
    /// <param name="batched">Whether the log's lines are put on the disk a batch at a time (<see cref="Write"/>), and not each before the next (<see cref="Append"/>).</param>
    /// <returns>The log, at the end of its last whole line.</returns>
    /// <exception cref="AppendFileHeldException">Another writer holds it, and nothing of it was read or cut.</exception>
    /// <exception cref="IOException">It could not be opened, or a torn line taken back, for any other reason.</exception>
    public static AppendLog Open(IFileSystem fileSystem, string path, bool batched = false)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        return TakenBack(fileSystem.OpenForAppend(path), path, batched);
    }

    /// <summary>
    /// Opens <paramref name="path"/> as <see cref="Open(IFileSystem, string, bool)"/> does - what a killed writer or a power
    /// loss left after its last whole line taken back - waiting for as long as another open holds it
    /// (<see cref="OpenFileOnceFree"/>): for a log opened anew for each line whose writer keeps no record of where its lines end.
    /// </summary>
    /// <param name="fileSystem">The file system the log is kept on.</param>
    /// <param name="path">The log's own path, its directory already there.</param>
    /// <param name="told">Told each wait, as it begins and while it lasts.</param>
    /// <param name="clock">Times the waits.</param>
    /// <param name="cancellationToken">The stop of the work the log is written for: it ends a wait for a holder, raised as a stop; none as <paramref name="givenNone"/> says.</param>
    /// <param name="givenNone">What a wait given no stop waits until: the work's stop, else - a log of what happened - the holder's letting go, whatever stop came.</param>
    /// <returns>The log, at the end of its last whole line.</returns>
    /// <exception cref="IOException">It could not be opened, or a torn line taken back, for any reason but a holder.</exception>
    /// <exception cref="OperationCanceledException">The stop of the wait stopped a wait for a holder.</exception>
    public static AppendLog OpenOnceFree(IFileSystem fileSystem, string path, Action<WaitTold> told, TimeProvider clock, CancellationToken cancellationToken, GivenNone givenNone = GivenNone.TheWorksStop)
        => TakenBack(OpenFileOnceFree(fileSystem, path, told, clock, cancellationToken, givenNone), path, batched: false);

    /// <summary>The log open in <paramref name="file"/>, what comes after its last whole line taken back (<see cref="LogLines.EndOfWhole"/>).</summary>
    /// <param name="file">The log's file, open to append to; disposed where it cannot be taken back.</param>
    /// <param name="path">The log's own path.</param>
    /// <param name="batched">Whether the log's lines are put on the disk a batch at a time.</param>
    private static AppendLog TakenBack(IAppendFile file, string path, bool batched)
    {
        try
        {
            var whole = LogLines.EndOfWhole(
                (at, buffer) =>
                {
                    file.ReadExactlyAt(at, buffer);
                    return buffer.Length;
                },
                file.Length,
                batched);

            if (whole < file.Length)
            {
                file.TruncateTo(whole);
            }

            return new AppendLog(file, path);
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Opens <paramref name="path"/> for appending where its own record says its lines end, cutting whatever was written
    /// after them - a line appended whose record was never written, or half of one - so the next line is the first after
    /// <paramref name="at"/>. Of the log, the one byte that ends its last line is read, however long it is: what it holds
    /// before <paramref name="at"/> is its reader's to check. A log whose record names bytes of it that is not there is
    /// refused as one cut (<see cref="LogLines.Opened"/>), and nothing is made in its place
    /// (<see cref="IFileSystem.OpenExistingForAppend"/>), for every writer of a log its record names the bytes of.
    /// </summary>
    /// <param name="fileSystem">The file system the log is kept on.</param>
    /// <param name="path">The log's own path, its directory already there.</param>
    /// <param name="at">How many bytes its lines hold, as the record that names them says; 0 empties it, made where it is not there.</param>
    /// <returns>The log, holding its first <paramref name="at"/> bytes.</returns>
    /// <exception cref="AppendFileHeldException">Another writer holds it, and nothing of it was read or cut.</exception>
    /// <exception cref="LogCutException">No line of it ends at <paramref name="at"/> - or, where it names any, it is not there - and nothing of it was cut or made.</exception>
    /// <exception cref="IOException">It could not be opened or cut for any other reason.</exception>
    public static AppendLog Open(IFileSystem fileSystem, string path, long at)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentOutOfRangeException.ThrowIfNegative(at);

        var file = Opened(path, at, existing => existing ? fileSystem.OpenExistingForAppend(path) : fileSystem.OpenForAppend(path));

        try
        {
            Cut(file, path, at);
            return new AppendLog(file, path);
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Opens <paramref name="path"/> as <see cref="Open(IFileSystem, string, long)"/> does, waiting for as long as another
    /// open holds it - a program that reads it and shares no writing of it, a virus scanner, another writer's claim
    /// (<see cref="FileHolds.OnceFree"/>): for a log opened anew for each line, whose writer would otherwise lose a change to
    /// whoever looks at it. Any other refusal is raised as it came.
    /// </summary>
    /// <param name="fileSystem">The file system the log is kept on.</param>
    /// <param name="path">The log's own path, its directory already there.</param>
    /// <param name="at">How many bytes its lines hold; 0 empties it.</param>
    /// <param name="told">Told each wait, as it begins and while it lasts.</param>
    /// <param name="clock">Times the waits.</param>
    /// <param name="cancellationToken">The stop of the work the log is written for: it ends a wait for a holder, raised as a stop; none as <paramref name="givenNone"/> says.</param>
    /// <param name="givenNone">What a wait given no stop waits until: the work's stop, else - a log of what happened - the holder's letting go, whatever stop came.</param>
    /// <returns>The log, holding its first <paramref name="at"/> bytes.</returns>
    /// <exception cref="LogCutException">No line of it ends at <paramref name="at"/> - or, where it names any, it is not there - and nothing of it was cut or made.</exception>
    /// <exception cref="IOException">It could not be opened or cut for any other reason.</exception>
    /// <exception cref="OperationCanceledException">The stop of the wait stopped a wait for a holder.</exception>
    public static AppendLog OpenOnceFree(IFileSystem fileSystem, string path, long at, Action<WaitTold> told, TimeProvider clock, CancellationToken cancellationToken, GivenNone givenNone = GivenNone.TheWorksStop)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(at);

        var file = Opened(path, at, existing => OpenFileOnceFree(fileSystem, path, told, clock, cancellationToken, givenNone, existing));

        try
        {
            Cut(file, path, at);
            return new AppendLog(file, path);
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Opens <paramref name="path"/> to append to, waiting for as long as another open holds it - a program that reads it and
    /// shares no writing of it, a virus scanner, another writer's claim (<see cref="FileHolds.OnceFree"/>): the one rule of a
    /// file opened anew for each change - a log of lines, or a record a part at a time - whose writer would otherwise lose a
    /// change to whoever looks at it. Nothing of it is read or cut. Any other refusal is raised as it came.
    /// </summary>
    /// <param name="fileSystem">The file system the file is kept on.</param>
    /// <param name="path">The file, its directory already there.</param>
    /// <param name="told">Told each wait, as it begins and while it lasts.</param>
    /// <param name="clock">Times the waits.</param>
    /// <param name="cancellationToken">The stop of the work the file is written for: it ends a wait for a holder, raised as a stop; none as <paramref name="givenNone"/> says.</param>
    /// <param name="givenNone">What a wait given no stop waits until: the work's stop, else - a record of what happened - the holder's letting go, whatever stop came.</param>
    /// <param name="existing">Whether the file must be there, nothing made where it is not (<see cref="IFileSystem.OpenExistingForAppend"/>); else it is made where it is not.</param>
    /// <returns>The file, open to append to.</returns>
    /// <exception cref="IOException">It could not be opened for any reason but a holder.</exception>
    /// <exception cref="OperationCanceledException">The stop of the wait stopped a wait for a holder.</exception>
    public static IAppendFile OpenFileOnceFree(IFileSystem fileSystem, string path, Action<WaitTold> told, TimeProvider clock, CancellationToken cancellationToken, GivenNone givenNone = GivenNone.TheWorksStop, bool existing = false)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(told);
        ArgumentNullException.ThrowIfNull(clock);

        return FileHolds.OnceFree<IAppendFile>(
            $"'{path}' to be opened for writing",
            () =>
            {
                try
                {
                    return new RetryTry<IAppendFile>.Done(existing ? fileSystem.OpenExistingForAppend(path) : fileSystem.OpenForAppend(path));
                }
                catch (IOException held) when (held is AppendFileHeldException || FileHolds.HeldElsewhere(held))
                {
                    return FileHolds.Held<IAppendFile>(held.Message);
                }
            },
            told,
            clock,
            cancellationToken,
            givenNone);
    }

    /// <summary>
    /// The log at <paramref name="path"/>, opened to be cut to <paramref name="at"/>: only where it is there where its record
    /// names any of its bytes - one that is not there refused as one cut, nothing made in its place - and made where it is
    /// not there where its record names none, for it holds no line of it yet.
    /// </summary>
    /// <param name="path">The log's own path.</param>
    /// <param name="at">How many bytes its lines hold, as its record says.</param>
    /// <param name="open">Opens it, given whether it must be there.</param>
    /// <exception cref="LogCutException">Its record names bytes of it, and it is not there (<see cref="LogCutException.Missing"/>); nothing was made.</exception>
    private static IAppendFile Opened(string path, long at, Func<bool, IAppendFile> open)
        => LogLines.Opened(path, at, () => open(at > 0));

    /// <summary>
    /// Makes <paramref name="path"/> a log of <paramref name="lines"/>, whole: written beside its place, put on the disk, and
    /// only then moved there, over whatever stood there. So wherever the log stands it holds every one of them, whatever ended
    /// the machine, and what they were made of - another form of the same record - may go once it does.
    /// </summary>
    /// <param name="fileSystem">The file system the log is kept on.</param>
    /// <param name="path">The log's own path, its directory made where it is not there.</param>
    /// <param name="lines">The lines, each without its newline, and holding none.</param>
    /// <param name="cancellationToken">
    /// Ends a wait for a program that holds the log's place, raised as a stop, nothing put (<see cref="IFileSystem.WriteAtomic"/>);
    /// none where the log must stand whatever stop came - a record of what was done.
    /// </param>
    /// <returns>Where each of the lines ends, in their order.</returns>
    /// <exception cref="ArgumentOutOfRangeException">As <see cref="Append"/>; no log was made.</exception>
    /// <exception cref="IOException">It could not be written, put on the disk or moved into its place; what stood there stands.</exception>
    public static IReadOnlyList<LogPlace> Make(IFileSystem fileSystem, string path, IEnumerable<string> lines, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(lines);

        var ends = new List<LogPlace>();

        fileSystem.WriteAtomic(
            path,
            stream =>
            {
                var end = new LogPlace();

                foreach (var line in lines)
                {
                    var bytes = BytesOf(line, path);

                    stream.Write(bytes);
                    ends.Add(end = new LogPlace(end.Bytes + bytes.Length, end.Lines + 1));
                }

                fileSystem.PutOnDisk(stream);
            },
            cancellationToken);

        return ends;
    }

    /// <summary>
    /// Removes the log at <paramref name="path"/>, which no writer will open again, with the claim its writers took beside it
    /// (<see cref="IFileSystem.OpenForAppend"/>): the claim first, so a removal cut off between the two leaves the log, which
    /// the next removal finds, never a claim nothing names. Each where it is there; nothing where neither is. A removal
    /// another open's hold refuses - a program that reads the log, a virus scanner - waits for as long as the hold lasts
    /// (<see cref="FileHolds.OnceFree"/>), as the log's opening does.
    /// </summary>
    /// <remarks>
    /// Only for a log whose every writer is inside the same section as its removal: a claim removed while a writer holds it
    /// would let another writer open the log beside the first.
    /// </remarks>
    /// <param name="fileSystem">The file system the log is kept on.</param>
    /// <param name="path">The log's own path.</param>
    /// <param name="told">Told each wait, as it begins and while it lasts.</param>
    /// <param name="clock">Times the waits.</param>
    /// <param name="cancellationToken">The stop of the work the log is removed for: it ends a wait for a holder, raised as a stop; none as <paramref name="givenNone"/> says.</param>
    /// <param name="givenNone">What a wait given no stop waits until: the work's stop, else the holder's letting go, whatever stop came.</param>
    /// <exception cref="IOException">The claim or the log could not be removed for any reason but a holder; what was not removed stands.</exception>
    /// <exception cref="OperationCanceledException">The stop of the wait stopped a wait for a holder; what was not removed stands.</exception>
    public static void Remove(IFileSystem fileSystem, string path, Action<WaitTold> told, TimeProvider clock, CancellationToken cancellationToken, GivenNone givenNone = GivenNone.TheWorksStop)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(told);
        ArgumentNullException.ThrowIfNull(clock);

        foreach (var file in new[] { path + PhysicalAppendFile.ClaimSuffix, path })
        {
            if (fileSystem.StandsAtNameOrUnlooked(file))
            {
                _ = FileHolds.OnceFree<string>(
                    $"'{file}' to be removed",
                    () =>
                    {
                        try
                        {
                            fileSystem.DeleteFile(file);
                            return new RetryTry<string>.Done(file);
                        }
                        catch (IOException held) when (FileHolds.HeldElsewhere(held))
                        {
                            return FileHolds.Held<string>(held.Message);
                        }
                    },
                    told,
                    clock,
                    cancellationToken,
                    givenNone);
            }
        }
    }

    /// <summary>Appends one line, whole, and has it on the disk before any other line may be written.</summary>
    /// <param name="line">The line, without its newline, and holding none.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The line holds a line break of its own, or a NUL, which no line a writer here makes holds - a guard against its writer's
    /// defect, raised as one; nothing was written.
    /// </exception>
    public void Append(string line)
    {
        var bytes = BytesOf(line, FilePath);

        lock (_gate)
        {
            _file.AppendFlushed(bytes);
        }
    }

    /// <summary>
    /// Appends one line, whole, handed to the system before any other line may be written - a reader sees it, and an end of
    /// this process loses none of it - and on the disk at the next <see cref="Flush"/>, with every line written before it.
    /// </summary>
    /// <param name="line">The line, without its newline, and holding none.</param>
    /// <exception cref="ArgumentOutOfRangeException">As <see cref="Append"/>; nothing was written.</exception>
    public void Write(string line)
    {
        var bytes = BytesOf(line, FilePath);

        lock (_gate)
        {
            _file.Append(bytes);
            _unflushed = true;
        }
    }

    /// <summary>
    /// Puts every line written since the last flush (<see cref="Write"/>) on the disk, at once; nothing where none was, so a
    /// flush asked with nothing written costs nothing.
    /// </summary>
    /// <exception cref="IOException">They could not be put on the disk; they are written still, and the next flush tries again.</exception>
    public void Flush()
    {
        lock (_gate)
        {
            if (!_unflushed)
            {
                return;
            }

            var flushed = false;

            try
            {
                _file.Flush();
                _unflushed = false;
                flushed = true;
            }
            finally
            {
                _flushMet |= !flushed;
            }
        }
    }

    /// <summary>
    /// The lines a text from a program or a person is written as in a log - the one place such text is made lines: every line
    /// end splits it, a lone carriage return as much as a line feed or the two together, and a NUL, which no line of a log
    /// holds, is kept as a space - so what a program or a person said is kept a line to a line, whatever it holds, and never
    /// refused as a line no writer here makes. A text that ends with a line end ends with an empty line; an empty one is one.
    /// </summary>
    /// <param name="text">What the program or the person said.</param>
    /// <returns>Its lines, in order, each without its ending.</returns>
    public static IReadOnlyList<string> LinesOf(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var lines = new List<string>();
        var start = 0;

        for (var at = 0; at < text.Length; at++)
        {
            if (text[at] is '\n' or '\r')
            {
                lines.Add(text[start..at].Replace('\0', ' '));

                if (text[at] == '\r' && at + 1 < text.Length && text[at + 1] == '\n')
                {
                    at++;
                }

                start = at + 1;
            }
        }

        lines.Add(text[start..].Replace('\0', ' '));
        return lines;
    }

    /// <summary>
    /// <paramref name="line"/> as the bytes its writing in the log <paramref name="path"/> appends, its newline last - refused,
    /// with nothing written, where it holds a line break of its own, or a NUL.
    /// </summary>
    private static byte[] BytesOf(string line, string path)
    {
        ArgumentNullException.ThrowIfNull(line);

        if (line.AsSpan().IndexOfAny('\n', '\r') is var at and >= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(line),
                $"A line of '{path}' holds a line break at character {at}, and would be read back as two; nothing was written.");
        }

        if (line.Contains('\0', StringComparison.Ordinal))
        {
            throw new ArgumentOutOfRangeException(
                nameof(line),
                $"A line of '{path}' holds a NUL, and would be read back as one a power loss left unwritten; nothing was written.");
        }

        return Encoding.UTF8.GetBytes(line + "\n");
    }

    /// <summary>How many bytes the log holds, its last line whole.</summary>
    public long Length
    {
        get
        {
            lock (_gate)
            {
                return _file.Length;
            }
        }
    }

    /// <summary>Everything the log holds, every line whole, as UTF-8 text.</summary>
    public string ReadAll()
    {
        lock (_gate)
        {
            var bytes = new byte[checked((int)_file.Length)];
            _file.ReadExactlyAt(0, bytes);

            return Encoding.UTF8.GetString(bytes);
        }
    }

    /// <summary>
    /// Every line the log holds, whole, in its order, each without its newline: read a piece at a time, so a log of any
    /// length is read through and never held whole - what a writer that keeps its log compact reads it by.
    /// </summary>
    public IEnumerable<string> Lines()
        => LogLines.Split((at, buffer) =>
        {
            lock (_gate)
            {
                return LogLines.Given(_file, at, buffer);
            }
        }).Select(line => line.Text);

    /// <summary>Empties the log, for a log kept to a most: what it held is gone, and the next line is its first.</summary>
    public void Clear() => CutTo(0);

    /// <summary>
    /// Cuts the log to its first <paramref name="length"/> bytes: a line appended whose record could not be written after
    /// it, taken back, so the next line is the first after those the record names.
    /// </summary>
    /// <param name="length">How many bytes it keeps, its lines' end.</param>
    /// <exception cref="LogCutException">No line of it ends there, and nothing of it was cut.</exception>
    /// <exception cref="IOException">It could not be cut.</exception>
    public void CutTo(long length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);

        lock (_gate)
        {
            Cut(_file, FilePath, length);
        }
    }

    /// <summary>
    /// Closes the log, every line written since the last flush put on the disk first where it can be. Its last line is
    /// whole, and the next open begins after it.
    /// </summary>
    /// <remarks>
    /// A close runs as its writer leaves by a failure too, so it never throws a flush's failure over the one leaving: what
    /// the flush could not put on the disk is the system's still - an end of this process loses none of it - and a writer
    /// that must hear of it flushes before it closes (<see cref="Flush"/>), as the run's records do. Whatever a flush its
    /// writer asked met - a defect too - was heard by that writer then, and the close's own flush never raises it again. A
    /// place the walk could not see past is no flush's to meet, the file open, and the close never takes one: it goes on as
    /// it came.
    /// </remarks>
    public void Dispose()
    {
        var heard = _flushMet;

        try
        {
            Flush();
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || (heard && KnownCauses.Meaning(ex) is { Untold: null }))
        {
            // Heard by the writer's own flush before the close, where it must be; never thrown over a failure in flight, nor
            // raised a second time. A place the walk could not see past is no flush's to meet - the file is open, no path is
            // walked - and it is never taken here: it goes on as it came, as every untold place does.
        }
        finally
        {
            _file.Dispose();
        }
    }

    /// <summary>
    /// Cuts <paramref name="file"/> to its first <paramref name="at"/> bytes, where the last of them ends a line: that byte
    /// alone is read, and nothing is cut where it ends none or the file is shorter.
    /// </summary>
    /// <param name="file">The file, open for its writer.</param>
    /// <param name="path">The file, as a refusal names it.</param>
    /// <param name="at">How many bytes it keeps.</param>
    /// <exception cref="LogCutException">No line of it ends there.</exception>
    private static void Cut(IAppendFile file, string path, long at)
    {
        var holds = file.Length;
        Span<byte> last = [(byte)'\n'];

        if (at > 0 && at <= holds)
        {
            file.ReadExactlyAt(at - 1, last);
        }

        if (holds < at || last[0] != '\n')
        {
            throw LogCutException.At(path, holds, at);
        }

        if (holds > at)
        {
            file.TruncateTo(at);
        }
    }
}
