using System.Text;
using DssHarness.Core.Results;

namespace DssHarness.Core.Processes;

/// <summary>
/// A process this tool started detached (<see cref="IDetachedProcessLauncher.StartSelf"/>), as the process that started it
/// holds it: its id, and its end - its exit code and the last line it wrote on its standard error - which that process
/// reads for as long as it holds this, and lets go of with it.
/// </summary>
/// <param name="processId">Its id.</param>
/// <param name="ended">Its end, as it comes.</param>
/// <param name="held">What reads it, let go of with this; <see langword="null"/> where nothing is held.</param>
public sealed class DetachedProcess(int processId, Task<DetachedEnd> ended, IDisposable? held = null) : IDisposable
{
    private readonly Task<DetachedEnd> _ended = ended ?? throw new ArgumentNullException(nameof(ended));

    /// <summary>Its id.</summary>
    public int ProcessId { get; } = processId;

    /// <summary>Its end, once it has ended and all it wrote on its standard error was read.</summary>
    /// <param name="cancellationToken">Ends the wait, never the process.</param>
    public Task<DetachedEnd> EndedAsync(CancellationToken cancellationToken) => _ended.WaitAsync(cancellationToken);

    /// <summary>Lets go of it: nothing more of it is read, and it runs on.</summary>
    public void Dispose() => held?.Dispose();
}

/// <summary>How a detached process ended, as the process that started it read it (<see cref="DetachedProcess"/>).</summary>
/// <param name="ExitCode">Its exit code.</param>
/// <param name="LastErrorLine">
/// The last line it wrote on its standard error that held anything, trimmed: what it said last, a failure that ended it
/// above all; <see langword="null"/> where it wrote none.
/// </param>
public sealed record DetachedEnd(int ExitCode, string? LastErrorLine)
{
    /// <summary>
    /// What a line of a detached process's standard error tells of its end: the line trimmed, where it holds anything;
    /// <see langword="null"/> for a line of white space alone, which never takes the place of what it said before.
    /// </summary>
    /// <param name="line">The line.</param>
    public static string? Told(string line)
    {
        ArgumentNullException.ThrowIfNull(line);

        return line.Trim() is { Length: > 0 } said ? said : null;
    }
}

/// <summary>
/// A detached process's standard error, read for the last line it said (<see cref="DetachedEnd.LastErrorLine"/>) as it
/// arrives, cut into lines by the one rule for a child's output (<see cref="LineSplitter"/>) - read to the stream's end, or
/// up to a mark its starter writes on a line of its own once the process has ended, which no line after takes the place of.
/// </summary>
internal sealed class DetachedErrorLines
{
    private readonly LineSplitter _lines;

    /// <summary>The line the reading ends at, or <see langword="null"/> where it is read to the stream's end.</summary>
    private readonly string? _mark;

    /// <summary>Begins the reading.</summary>
    /// <param name="mark">The line the reading ends at, or <see langword="null"/> to read to the stream's end.</param>
    public DetachedErrorLines(string? mark = null)
    {
        _mark = mark;
        _lines = new LineSplitter(OnLine);
    }

    /// <summary>
    /// Writes <paramref name="mark"/> to <paramref name="stream"/>, the standard error of a process that has ended, on a line of
    /// its own - after a last line the process left unended too - where its reading ends (<see cref="LastLine"/>). Raises
    /// nothing: it is written on a thread of the system's, where a raise would end this whole process. Where it cannot be
    /// written - nothing reads the stream any longer, or the system aborted the write - the stream is closed, so a reading
    /// still under way ends where the stream does rather than wait for a mark that never comes.
    /// </summary>
    /// <param name="stream">The starter's own writer of the process's standard error.</param>
    /// <param name="mark">The mark.</param>
    public static void Mark(Stream stream, string mark)
    {
        ArgumentNullException.ThrowIfNull(stream);

        try
        {
            stream.Write(Encoding.UTF8.GetBytes($"\n{mark}\n"));
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            stream.Dispose();
        }
    }

    /// <summary>
    /// Reads <paramref name="stream"/>, a detached process's standard error, up to <paramref name="mark"/>: the last line it
    /// said, or <see langword="null"/> where it said none.
    /// </summary>
    /// <param name="stream">The process's standard error, read: this reading's to close.</param>
    /// <param name="mark">The line the reading ends at (<see cref="Mark"/>).</param>
    public static string? LastLine(Stream stream, string mark)
    {
        var said = new DetachedErrorLines(mark);
        var chunk = new char[4096];
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false);

        try
        {
            int count;

            while (!said.Marked && (count = reader.Read(chunk, 0, chunk.Length)) > 0)
            {
                said.Add(chunk.AsSpan(0, count));
            }

            // Nothing after the mark is the process's. A stream ends unmarked only where the mark could not be written, its
            // writer then closed: a last line it left unended is still a line.
            said.End();
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // Its standard error failed under the reading, or the system aborted it: what was read of it is all it is told by.
        }

        return said.Said;
    }

    /// <summary>The last line it said so far (<see cref="DetachedEnd.Told"/>), or <see langword="null"/> where it said none.</summary>
    public string? Said { get; private set; }

    /// <summary>Whether the mark was read: nothing after it is the process's.</summary>
    public bool Marked { get; private set; }

    /// <summary>Takes what arrived next.</summary>
    /// <param name="text">What arrived.</param>
    public void Add(ReadOnlySpan<char> text) => _lines.Add(text);

    /// <summary>The stream ended: a last line with no line feed after it is still a line.</summary>
    public void End() => _lines.End();

    private void OnLine(string line)
    {
        if (Marked)
        {
            return;
        }

        if (_mark is not null && string.Equals(line, _mark, StringComparison.Ordinal))
        {
            Marked = true;
            return;
        }

        Said = DetachedEnd.Told(line) ?? Said;
    }
}
