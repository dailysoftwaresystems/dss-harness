using DssHarness.Core.Output;

namespace DssHarness.Tests;

/// <summary>
/// An output that cannot tell some lines, as one whose console has gone or whose disk is full cannot: each line of a
/// message, of a leg's progress or of a program's output echoed, for which <paramref name="raises"/> gives a failure raises
/// it, and every other goes on to <paramref name="inner"/>. Told from any thread.
/// </summary>
internal sealed class UntellableOutput(IHarnessOutput inner, Func<string, Exception?> raises) : IHarnessOutput
{
    /// <summary>An output whose every line <paramref name="untellable"/> names raises <paramref name="why"/>.</summary>
    public UntellableOutput(IHarnessOutput inner, Func<string, bool> untellable, Exception why)
        : this(inner, line => untellable(line) ? why : null)
    {
    }

    private readonly Lock _gate = new();
    private readonly List<string> _untold = [];
    private readonly List<string> _told = [];

    /// <summary>Each line that could not be told, in the order it was tried.</summary>
    public IReadOnlyList<string> Untold
    {
        get
        {
            lock (_gate)
            {
                return [.. _untold];
            }
        }
    }

    /// <summary>Each line told, in order.</summary>
    public IReadOnlyList<string> Told
    {
        get
        {
            lock (_gate)
            {
                return [.. _told];
            }
        }
    }

    public bool IsVerbose => inner.IsVerbose;

    public bool IsDataOnly => inner.IsDataOnly;

    public void Publish(RunEvent @event)
    {
        if (@event switch
            {
                Core.Execution.PhaseLine { Line: var line } => line,
                Core.Execution.LegProgressed { Message: var message } => message,
                _ => null,
            } is { } told)
        {
            Try(told);
        }

        inner.Publish(@event);
    }

    public void Ok(string command, string message) => Tell(message, () => inner.Ok(command, message));

    public void Fail(string command, string message) => Tell(message, () => inner.Fail(command, message));

    public void Warn(string command, string message) => Tell(message, () => inner.Warn(command, message));

    public void Info(string command, string message) => Tell(message, () => inner.Info(command, message));

    public void Detail(string command, string message) => Tell(message, () => inner.Detail(command, message));

    public void Data(string text) => inner.Data(text);

    public void Raw(string line) => Tell(line, () => inner.Raw(line));

    public void RawError(string line) => Tell(line, () => inner.RawError(line));

    public string Shown(string text) => inner.Shown(text);

    public IDisposable DataOnly() => inner.DataOnly();

    private void Tell(string line, Action tell)
    {
        Try(line);
        tell();
    }

    private void Try(string line)
    {
        var why = raises(line);

        lock (_gate)
        {
            (why is not null ? _untold : _told).Add(line);
        }

        if (why is not null)
        {
            throw why;
        }
    }
}
