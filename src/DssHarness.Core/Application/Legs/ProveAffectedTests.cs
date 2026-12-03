using DssHarness.Core.Execution;
using DssHarness.Core.Mutations;
using DssHarness.Core.Runs;

namespace DssHarness.Core.Application.Legs;

/// <summary>
/// Proves that the tests a work item's changes select miss none its changes break: the use case the
/// <c>prove-affected-tests</c> command runs, over the arms of the registry the tree's configuration names.
/// </summary>
public interface IAffectedProofLegs : IUseCase
{
    /// <summary>Proves every selected leg over every selected arm, and answers what the run reached.</summary>
    /// <param name="request">What was asked.</param>
    /// <param name="run">The run, begun before anything could refuse it.</param>
    /// <param name="cancellationToken">Stops the proof, each arm's files put back.</param>
    /// <returns>What the run reached, in the terms its caller answers in: each leg's line with each arm's proof.</returns>
    Task<LegRunResult> RunAsync(AffectedProofRequest request, RunId run, CancellationToken cancellationToken = default);
}

/// <summary>
/// Proves, for every selected leg and every arm, that what the arm's change selects runs every test the arm reddens in
/// the leg's whole run (<see cref="AffectedProof"/>).
/// </summary>
/// <param name="proof">The proof.</param>
public sealed class AffectedProofLegs(AffectedProof proof) : IAffectedProofLegs
{
    private readonly AffectedProof _proof = proof;

    /// <inheritdoc/>
    public Task<LegRunResult> RunAsync(AffectedProofRequest request, RunId run, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(run);

        return _proof.ExecuteAsync(request, run, cancellationToken);
    }
}
