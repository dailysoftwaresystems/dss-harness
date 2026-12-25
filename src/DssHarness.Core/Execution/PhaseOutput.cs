using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Text;

namespace DssHarness.Core.Execution;

/// <summary>
/// What a phase printed could not be read back whole from its log: the log is gone or cannot be opened, was cut short, or
/// was written again since the phase left it. What is left of it settles nothing, so nothing is decided on it: work a
/// verdict hangs on ends unmeasured, saying this, and a reader that only measures leaves its measure out.
/// </summary>
/// <param name="logFile">The log.</param>
/// <param name="why">Why it could not be read back, as a line ends with it.</param>
/// <param name="innerException">What reading it raised, where something did.</param>
public sealed class PhaseOutputUnreadException(string logFile, string why, Exception? innerException = null)
    : Exception($"what the phase printed could not be read back from its log '{logFile}': {why}", innerException)
{
    /// <summary>The log.</summary>
    public string LogFile { get; } = logFile;
}

/// <summary>
/// What a phase's child printed: its lines, both streams in the order they came, with the run's secrets masked - read
/// back from the phase's log each time they are asked for, never held.
/// </summary>
/// <remarks>
/// <para>
/// The log is where a child's output lives. What the harness holds of it in memory is bounded whatever the child prints:
/// whether the success pattern matched, the timing marks, the last lines. Everything that reads more - ninja's last word
/// on a build, ctest's count and its summary, the exception a failing step printed, the marker a run check looks for -
/// reads it from here, a line at a time. Holding it as text cannot work for a child that prints gigabytes: no string
/// holds more than about a billion characters, so the harness died out of memory however much the machine had free.
/// </para>
/// <para>
/// Only the child's own lines are read: the header the harness wrote above them, which echoes the command line and would
/// witness a pattern the command contains, and the exit line below them are not part of it. Each line reads as the log
/// keeps it - a line longer than <see cref="ProcessRunner.LongestLine"/> characters as pieces of at most that many, each a
/// line of its own, as the phase that wrote it read it.
/// </para>
/// <para>
/// And only from a log that still holds them: one that is gone, cut short, or written again since - held to its length
/// and to the exit line the phase closed its child's lines with - is said as unread
/// (<see cref="PhaseOutputUnreadException"/>) before any line is handed on, and never read as what is there.
/// </para>
/// </remarks>
public abstract class PhaseOutput
{
    /// <summary>How many bytes of a log are read at a time.</summary>
    private const int ReadBufferSize = 64 * 1024;

    /// <summary>How the log is written, and so read: UTF-8, without a byte order mark.</summary>
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Output with no line in it.</summary>
    public static PhaseOutput Empty { get; } = new Text(string.Empty);

    /// <summary>
    /// Each line, in order, from the first that was printed. Read afresh on every call, from the log for a phase that ran;
    /// stopping early reads no further.
    /// </summary>
    public abstract IEnumerable<string> Lines();

    /// <summary>
    /// Each line, as <see cref="Lines"/> gives it, with the numbers the file a reader opens gives it, by the one rule of
    /// where lines end (<see cref="LineEnds"/>), which every reader of a file - a page of it, a view of it - counts by:
    /// for a phase that ran, counted from the line after the header the harness wrote above its child's lines, so the
    /// number a digest's log range names is the line the log holds, one read away. Numbered from 1 for output no log
    /// holds, and for the lines of several logs one after another, which no one file numbers.
    /// </summary>
    /// <exception cref="PhaseOutputUnreadException">The log no longer holds what its phase left in it.</exception>
    public IEnumerable<NumberedLine> NumberedLines()
    {
        var number = FirstLineInLog();

        foreach (var line in Lines())
        {
            // What was read as one line is as many as the rule finds in it and the ending the log wrote after it: a
            // carriage return the child printed alone ends a line of the file as a reader counts it.
            var last = number + LineEnds.Count(string.Concat(line, LineEnding)) - 1;

            yield return new NumberedLine(number, last, line);
            number = last + 1;
        }
    }

    /// <summary>
    /// What the child wrote to stderr alone, its lines in order and masked as the log keeps them, for a reader that tells the
    /// two streams apart: the log weaves them as their lines came, and two pipes read apart give that order no ground to be
    /// trusted - a line one stream held back can come after one the other wrote later. <see langword="null"/> where they
    /// were not kept apart (<see cref="PhaseRequest.ErrorsApart"/>).
    /// </summary>
    public PhaseOutput? Errors { get; private init; }

    /// <summary>The number, in the file a reader opens, of the first line <see cref="Lines"/> gives; 1 where no log holds it.</summary>
    /// <exception cref="PhaseOutputUnreadException">The log no longer holds what its phase left in it.</exception>
    protected virtual int FirstLineInLog() => 1;

    /// <summary>The ending written after each line: the log's own, for a phase that ran.</summary>
    protected virtual string LineEnding => "\n";

    /// <summary>
    /// <paramref name="text"/> as a child that printed it would have it read: for a phase made up rather than run, and the
    /// tests of what reads one.
    /// </summary>
    /// <param name="text">What the child printed, its lines ended however they were.</param>
    public static PhaseOutput Of(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        return new Text(text);
    }

    /// <summary>
    /// <paramref name="text"/> as <see cref="Of(string)"/> reads it, what of it the child wrote to stderr kept apart as
    /// <paramref name="errors"/> (<see cref="Errors"/>).
    /// </summary>
    /// <param name="text">What the child printed, both streams, its lines ended however they were.</param>
    /// <param name="errors">What it wrote to stderr.</param>
    public static PhaseOutput Of(string text, string errors)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(errors);

        return new Text(text) { Errors = new Text(errors) };
    }

    /// <summary>
    /// The lines of each of <paramref name="outputs"/>, one after another: what several phases printed, in the order they ran;
    /// what they wrote to stderr kept apart where each kept it so.
    /// </summary>
    /// <param name="outputs">The phases' outputs.</param>
    public static PhaseOutput Joined(IEnumerable<PhaseOutput> outputs)
    {
        ArgumentNullException.ThrowIfNull(outputs);

        IReadOnlyList<PhaseOutput> parts = [.. outputs];

        return new Concatenated(parts)
        {
            Errors = parts.All(part => part.Errors is not null) ? new Concatenated([.. parts.Select(part => part.Errors!)]) : null,
        };
    }

    /// <summary>
    /// <paramref name="line"/>, read up to the line feed that ended it, without what else ends a line of a log on this machine
    /// (<see cref="PhaseRunner.LogLineEnding"/>): a carriage return before the line feed is the ending only where the runner
    /// writes one, and otherwise the line's own.
    /// </summary>
    /// <param name="line">The line.</param>
    internal static string WithoutEnding(string line)
        => CarriageReturnEnds && line.EndsWith('\r') ? line[..^1] : line;

    /// <summary>Whether a phase's log ends each line with a carriage return before its line feed, on this machine.</summary>
    private static bool CarriageReturnEnds => string.Equals(PhaseRunner.LogLineEnding, "\r\n", StringComparison.Ordinal);

    /// <summary>
    /// The lines between byte <paramref name="start"/> and byte <paramref name="end"/> of <paramref name="logFile"/>: where a
    /// phase's child wrote, below the header and above the exit line.
    /// </summary>
    /// <param name="fileSystem">Opens the log, each time its lines are asked for.</param>
    /// <param name="logFile">The phase's log.</param>
    /// <param name="start">Where the child's first line begins.</param>
    /// <param name="end">Where the line after the child's last one begins.</param>
    /// <param name="closes">
    /// The bytes the phase wrote directly after its child's last line - its exit line, which says to the tick how long it
    /// ran - or none where nothing says. The log is held to them before any line of the range is handed on, so a log
    /// written again since is never read as this phase's, by a reader that stops early no more than by one that reads on.
    /// </param>
    /// <param name="errors">What the child wrote to stderr, kept apart beside the log (<see cref="Errors"/>); none where it was not.</param>
    internal static PhaseOutput InLog(IFileSystem fileSystem, string logFile, long start, long end, ReadOnlyMemory<byte> closes = default, PhaseOutput? errors = null)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(logFile);

        return new LogRange(fileSystem, logFile, start, end, closes) { Errors = errors };
    }

    /// <summary>Text held in memory, read as the process runner reads a child's stream.</summary>
    private sealed class Text(string text) : PhaseOutput
    {
        public override IEnumerable<string> Lines()
        {
            var lines = new List<string>();
            var splitter = new LineSplitter(lines.Add, ProcessRunner.LongestLineHandedOn);

            splitter.Add(text);
            splitter.End();

            return lines;
        }
    }

    /// <summary>Several outputs, one after another.</summary>
    private sealed class Concatenated(IReadOnlyList<PhaseOutput> parts) : PhaseOutput
    {
        public override IEnumerable<string> Lines() => parts.SelectMany(part => part.Lines());
    }

    /// <summary>A range of a log's bytes, read only from a log that still holds what its phase left in it.</summary>
    private sealed class LogRange(IFileSystem fileSystem, string logFile, long start, long end, ReadOnlyMemory<byte> closes) : PhaseOutput
    {
        /// <exception cref="PhaseOutputUnreadException">The log no longer holds the range: said as the first line is asked for.</exception>
        public override IEnumerable<string> Lines()
        {
            var lines = new Queue<string>();

            // Every line ends as the phase runner ended it: a carriage return before the line feed is that ending only where
            // the runner writes one, and otherwise the line's own.
            var splitter = new LineSplitter(
                lines.Enqueue,
                ProcessRunner.LongestLineHandedOn,
                carriageReturnEnds: CarriageReturnEnds);

            using var log = Open();

            var decoder = Utf8NoBom.GetDecoder();
            var bytes = new byte[ReadBufferSize];
            var chars = new char[Utf8NoBom.GetMaxCharCount(ReadBufferSize)];

            for (var remaining = end - start; remaining > 0;)
            {
                var read = Read(log, bytes, (int)Math.Min(bytes.Length, remaining));

                remaining -= read;
                splitter.Add(chars.AsSpan(0, decoder.GetChars(bytes, 0, read, chars, 0, flush: remaining == 0)));

                while (lines.TryDequeue(out var line))
                {
                    yield return line;
                }
            }

            splitter.End();

            while (lines.TryDequeue(out var line))
            {
                yield return line;
            }
        }

        /// <remarks>
        /// Counted from the header's own text by the one rule of where lines end - however many lines the header holds, a
        /// command line that carries a line break among them - so the number is the file's as its reader counts it.
        /// </remarks>
        protected override int FirstLineInLog()
        {
            using var log = Open();

            log.Seek(0, SeekOrigin.Begin);

            var bytes = new byte[ReadBufferSize];
            var header = new StringBuilder();
            var decoder = Utf8NoBom.GetDecoder();
            var chars = new char[Utf8NoBom.GetMaxCharCount(ReadBufferSize)];

            for (var remaining = start; remaining > 0;)
            {
                var read = Read(log, bytes, (int)Math.Min(bytes.Length, remaining));

                remaining -= read;
                header.Append(chars.AsSpan(0, decoder.GetChars(bytes, 0, read, chars, 0, flush: remaining == 0)));
            }

            // The header ends with the ending of its last line, which closes that line rather than opening another.
            return header.Length == 0 ? 1 : LineEnds.Count(header.ToString()) + 1;
        }

        /// <inheritdoc/>
        protected override string LineEnding => PhaseRunner.LogLineEnding;

        /// <summary>
        /// The log, opened where the range begins once it is seen to hold what the phase left: as many bytes as the phase
        /// wrote up to the end of what closed its child's lines, and those very bytes there.
        /// </summary>
        private Stream Open()
        {
            Stream log;

            try
            {
                // Shared for writing and deleting, as every file this harness streams is opened, so a log another process
                // still holds open can be read, as it can while a phase runs.
                log = fileSystem.OpenRead(logFile);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                throw new PhaseOutputUnreadException(logFile, ex.Message, ex);
            }

            var handed = false;

            try
            {
                if (log.Length < end + closes.Length)
                {
                    throw new PhaseOutputUnreadException(logFile, $"it holds {ReportText.Counted(log.Length, "byte")}, fewer than the {end + closes.Length} the phase left in it");
                }

                var found = new byte[closes.Length];

                log.Seek(end, SeekOrigin.Begin);
                log.ReadExactly(found);

                if (!found.AsSpan().SequenceEqual(closes.Span))
                {
                    throw new PhaseOutputUnreadException(logFile, "it no longer holds what the phase wrote after its last line: it was written again since");
                }

                log.Seek(start, SeekOrigin.Begin);
                handed = true;

                return log;
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                throw new PhaseOutputUnreadException(logFile, ex.Message, ex);
            }
            finally
            {
                // Let go wherever it is not handed on: a range it does not hold, a read that failed, a place the harness
                // cannot look into raised as it came.
                if (!handed)
                {
                    log.Dispose();
                }
            }
        }

        /// <summary>Reads up to <paramref name="count"/> bytes of the range, which the log held as it was opened.</summary>
        private int Read(Stream log, byte[] bytes, int count)
        {
            int read;

            try
            {
                read = log.Read(bytes, 0, count);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                throw new PhaseOutputUnreadException(logFile, ex.Message, ex);
            }

            // Whole as it was opened, so cut short only since: what is left is not what the phase printed.
            return read > 0 ? read : throw new PhaseOutputUnreadException(logFile, "it was cut short while it was read");
        }
    }
}
