using DssHarness.Core.Application.Legs;
using DssHarness.Core.Execution;
using DssHarness.Core.Runs;

namespace DssHarness.Tests;

/// <summary>
/// The leg use cases a test that runs no leg gives an agent's leg tools (<see cref="Core.Orchestration.Flow.FlowLegTools"/>):
/// its agents build, test and run nothing, so none of them is ever asked.
/// </summary>
internal sealed class NoLegs : ITestLegs, IBuildLegs, IRunnerLegs
{
    /// <summary>The one of every test that gives it.</summary>
    public static NoLegs One { get; } = new();

    public Task<LegRunResult> RunAsync(TestLegsRequest request, RunId run, CancellationToken cancellationToken = default) => throw Unasked();

    public Task<LegRunResult> RunAsync(BuildLegsRequest request, RunId run, CancellationToken cancellationToken = default) => throw Unasked();

    public Task<LegRunResult> RunAsync(RunnerLegsRequest request, RunId run, CancellationToken cancellationToken = default) => throw Unasked();

    public Task<LegRunResult> CheckBeforeAdmissionAsync(RunnerLegsRequest request, CancellationToken cancellationToken = default) => throw Unasked();

    private static NotSupportedException Unasked() => new("this test's agents build, test and run nothing");
}
