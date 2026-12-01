using System.Threading.Channels;

namespace DssHarness.Core.Processes;

/// <summary>
/// Further lines for a running child's standard input, each written as it comes - once the child's own input is, for as long
/// as it is held open (<see cref="ProcessRequest.HoldStandardInputOpen"/>) - and never within its beat's, or its beat
/// within one of them. One that comes once the child has gone is written to nobody.
/// </summary>
public sealed class ChildLines
{
    private readonly Channel<string> _lines = Channel.CreateUnbounded<string>();

    /// <summary>Has <paramref name="line"/> written, after every one before it: from any thread, waiting for nothing.</summary>
    /// <param name="line">The line, without its ending.</param>
    public void Write(string line)
    {
        ArgumentNullException.ThrowIfNull(line);

        _lines.Writer.TryWrite(line);
    }

    /// <summary>The next line to write, once there is one.</summary>
    /// <param name="cancellationToken">Stops the wait, with no line taken.</param>
    internal Task<string> NextAsync(CancellationToken cancellationToken) => _lines.Reader.ReadAsync(cancellationToken).AsTask();
}
