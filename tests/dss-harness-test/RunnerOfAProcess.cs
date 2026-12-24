using System.Collections;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>A runner of a test that keeps what it was asked to start, for the row to compare.</summary>
internal interface IKeepsStarts
{
    /// <summary>What it was asked to start, in order: the list itself, each start added as it is asked.</summary>
    IList Started { get; }
}

/// <summary>
/// The runner of a run whose process ends where a test puts it (<see cref="CrashingRecords"/>). The engine goes on past that end in
/// memory, and is answered as the test scripted it; what it asks to start there is none of what the row's runner keeps as
/// started, for a process that ended started nothing more. So a row that compares what was started over both sessions sees what
/// the next one leaves out, never hidden behind what the one before it did past its end.
/// </summary>
/// <param name="runner">The test's runner.</param>
/// <param name="starts">What it keeps of what it was asked to start.</param>
/// <param name="crashing">What ends the process.</param>
internal sealed class RunnerOfAProcess(IFlowStepRunner runner, IKeepsStarts starts, CrashingRecords crashing) : IFlowStepRunner, IHoldsStepStarts
{
    /// <inheritdoc/>
    public StepStarts? Starts => (runner as IHoldsStepStarts)?.Starts;

    /// <inheritdoc/>
    public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
    {
        if (!crashing.Ended)
        {
            return runner.RunAsync(run, cancellationToken);
        }

        // The engine asks one step at a time, and the runner keeps each as it is asked.
        var kept = starts.Started.Count;
        var asked = runner.RunAsync(run, cancellationToken);

        while (starts.Started.Count > kept)
        {
            starts.Started.RemoveAt(starts.Started.Count - 1);
        }

        return asked;
    }

    /// <inheritdoc/>
    public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken) => runner.HandoffAsync(run, cancellationToken);
}
