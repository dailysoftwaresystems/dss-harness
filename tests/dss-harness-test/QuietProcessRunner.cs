using System.Diagnostics;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// A process runner that says one thing and then goes quiet, so a stall is what the bound sees rather
/// than a machine that was busy. Runs <paramref name="life"/> out and exits 0 if nothing stops it, so a
/// bound that never fires ends the test rather than hanging it, and the test says whether that passes.
/// </summary>
internal sealed class QuietProcessRunner(TimeSpan life, bool speaks = true) : IProcessRunner
{
    /// <summary>Whether the phase was stopped, rather than left to finish on its own.</summary>
    public bool Stopped { get; private set; }

    public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var watch = Stopwatch.StartNew();
        const string Line = "starting";

        request.OnStarted?.Invoke();

        if (speaks)
        {
            request.OnOutputLine?.Invoke(Line);
        }

        try
        {
            await Task.Delay(life, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // What the real runner reports when it stopped the child: the exit code is
            // meaningless and the phase is marked as stopped.
            Stopped = true;
            return new ProcessResult(-1, Said(speaks, Line), string.Empty, watch.Elapsed, TimedOut: true);
        }

        return new ProcessResult(0, Said(speaks, Line), string.Empty, watch.Elapsed, TimedOut: false);
    }

    public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

    public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);

    private static string Said(bool speaks, string line) => speaks ? line + "\n" : string.Empty;
}
