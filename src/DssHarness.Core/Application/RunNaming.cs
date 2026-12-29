using DssHarness.Core.Execution;
using DssHarness.Core.Output;

namespace DssHarness.Core.Application;

/// <summary>
/// The run an operation began, named to a program that reads its output once: the line it ends on names it, in the path of its
/// records, so the run is named before that only where the operation goes on (<see cref="Long"/>) - for whoever would ask
/// after it or stop it meanwhile - and before that line where the line names it nowhere. One who watches, and one who reads
/// beside a document, is told as it begins (<see cref="RunBegan"/>).
/// </summary>
internal sealed class RunNaming : IDisposable
{
    /// <summary>How long an operation goes on before its run is named to a program that reads its output: as long as a wait of its leg stands before it is told.</summary>
    internal static readonly TimeSpan Long = ToldWait.Long;

    private readonly Lock _gate = new();
    private readonly IHarnessOutput _output;
    private readonly string _command;
    private readonly RunId _run;
    private readonly ITimer _timer;
    private bool _named;

    /// <summary>Begins to time the operation.</summary>
    /// <param name="output">Where its run is named.</param>
    /// <param name="command">The command it runs as.</param>
    /// <param name="run">The run it began.</param>
    /// <param name="clock">Times it.</param>
    public RunNaming(IHarnessOutput output, string command, RunId run, TimeProvider clock)
    {
        (_output, _command, _run) = (output, command, run);
        _timer = clock.CreateTimer(_ => Name(), null, Long, Timeout.InfiniteTimeSpan);
    }

    /// <summary>The operation ends in <paramref name="end"/>, which is about to be published: its run is named before it where nothing it says names it.</summary>
    /// <param name="end">What it ends in.</param>
    public void Ends(RunEvent end)
    {
        ArgumentNullException.ThrowIfNull(end);

        if (end.TextForms().Any(form => form.Text.Contains(_run.Value, StringComparison.Ordinal)))
        {
            Dispose();
            return;
        }

        Name();
    }

    /// <summary>Its run is named no more.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _named = true;
        }

        _timer.Dispose();
    }

    private void Name()
    {
        lock (_gate)
        {
            if (!_named)
            {
                _output.Publish(new RunGoesOn(_command, _run));
            }

            _named = true;
        }
    }
}
