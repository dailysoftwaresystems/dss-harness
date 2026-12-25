using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// An engine's runner a test looks at the engine through, every answer the runner's own: each of the interfaces the engine
/// asks its one runner for beside its steps - the account of a stopped or cut-off step's stream - forwarded to it, and answered as the engine reads a runner that has none of it where the runner does not keep it. The
/// one place a wrapper forwards them, so an engine looked at through one works as it does without it.
/// </summary>
/// <param name="runner">The runner wrapped.</param>
internal abstract class WrappedRunner(IFlowStepRunner runner) : IFlowStepRunner, IFlowStreamAccount
{
    /// <inheritdoc/>
    public virtual Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken) => runner.RunAsync(run, cancellationToken);

    /// <inheritdoc/>
    public virtual Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken) => runner.HandoffAsync(run, cancellationToken);

    /// <inheritdoc/>
    public string? Account(FlowStepRun run) => (runner as IFlowStreamAccount)?.Account(run);

    /// <inheritdoc/>
    public Task<FlowCutAttempt?> AttemptOf(FlowStepRun run, CancellationToken cancellationToken)
        => runner is IFlowStreamAccount account ? account.AttemptOf(run, cancellationToken) : Task.FromResult<FlowCutAttempt?>(null);
}
