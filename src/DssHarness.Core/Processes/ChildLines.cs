using System.Threading.Channels;

namespace DssHarness.Core.Processes;

/// <summary>
/// Further lines for a running child's standard input, each written as it comes - once the child's own input is, for as long
/// as it is held open (<see cref="ProcessRequest.HoldStandardInputOpen"/>) - and never within its beat's, or its beat
/// within one of them. Once they end (<see cref="End"/>) the input is closed after the last of them, so the child reads its
/// end. One that comes once the child has gone, or once they ended, is written to nobody.
/// </summary>
public sealed class ChildLines
{
    private readonly Channel<ChildLine> _lines = Channel.CreateUnbounded<ChildLine>();

    /// <summary>Has <paramref name="line"/> written, after every one before it: from any thread, waiting for nothing.</summary>
    /// <param name="line">The line, without its ending.</param>
    public void Write(string line)
    {
        ArgumentNullException.ThrowIfNull(line);

        _lines.Writer.TryWrite(new ChildLine(line, null));
    }

    /// <summary>
    /// Has the line <paramref name="line"/> writes written, its ending with it, after every one before it: for one too long to
    /// be held as text, as a request that carries a piece of a file is. From any thread, waiting for nothing.
    /// </summary>
    /// <param name="line">Writes one whole line, and its ending.</param>
    public void Write(ChildInput line)
    {
        ArgumentNullException.ThrowIfNull(line);

        _lines.Writer.TryWrite(new ChildLine(null, line));
    }

    /// <summary>
    /// Ends the lines: once every one written before is, the child's input is closed - its beat with it - so the child reads
    /// its end. From any thread, waiting for nothing.
    /// </summary>
    public void End() => _lines.Writer.TryComplete();

    /// <summary>The next line to write, once there is one; <see langword="null"/> once they have ended and every one was taken.</summary>
    /// <param name="cancellationToken">Stops the wait, with no line taken.</param>
    internal async Task<ChildLine?> NextAsync(CancellationToken cancellationToken)
    {
        while (await _lines.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (_lines.Reader.TryRead(out var line))
            {
                return line;
            }
        }

        return null;
    }
}

/// <summary>A further line for a child's standard input (<see cref="ChildLines"/>): its text, without its ending, or what writes it whole.</summary>
/// <param name="Text">The text; <see langword="null"/> where <paramref name="Input"/> writes it.</param>
/// <param name="Input">Writes the line and its ending; <see langword="null"/> where it is text.</param>
internal sealed record ChildLine(string? Text, ChildInput? Input);
