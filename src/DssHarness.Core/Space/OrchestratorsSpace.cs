using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Space;

/// <summary>
/// A repository's orchestrators: one whose run is done may go, by its own deletion, which keeps the evidence of its agents; one
/// that a resume goes on with - paused, stopped or failed - never may, nor one an engine works for.
/// </summary>
/// <param name="orchestrators">Deletes them.</param>
/// <param name="store">Lists them, and reads their runs.</param>
/// <param name="identity">Tells whether a run's engine still stands.</param>
/// <param name="fileSystem">Measures them.</param>
/// <param name="clock">What a run's engine is timed by.</param>
public sealed class OrchestratorsSpace(IOrchestratorService orchestrators, OrchestrationStore store, IProcessIdentity identity, IFileSystem fileSystem, TimeProvider clock)
{
    private readonly FlowRunOwner _owner = new(store, identity, clock);

    /// <summary>Each orchestrator of <paramref name="layout"/>'s repository.</summary>
    /// <param name="layout">The repository.</param>
    /// <param name="rules">What each is weighed by.</param>
    /// <param name="cancellationToken">Stops the listing.</param>
    /// <exception cref="IOException">The orchestrators' directory could not be listed.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not list it.</exception>
    public IEnumerable<SpaceItem> Find(HarnessLayout layout, SpaceRules rules, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(rules);

        foreach (var orchestrator in store.Orchestrators(layout))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var measure = rules.Measures.Of(fileSystem, orchestrator.Directory, cancellationToken);
            var (standing, why) = Standing(orchestrator);
            var item = new SpaceItem(layout.MainCheckoutRoot, SpaceKind.Orchestrator, orchestrator.Directory, $"orchestrator {orchestrator.Name}, but its agents' evidence", measure.Bytes, measure.LastWrittenUtc, standing, why)
            {
                Unread = measure.Unread,
                Name = orchestrator.Name,
                Tree = layout.MainCheckoutRoot,
            };

            yield return standing == SpaceStanding.Recommended ? rules.Weighed(item) : item;
        }
    }

    /// <summary>Deletes the orchestrator <paramref name="item"/> is, where its run is done still.</summary>
    /// <param name="layout">The repository.</param>
    /// <param name="item">The item, as a listing gave it.</param>
    /// <param name="cancellationToken">Stops the deletion.</param>
    public async Task<SpaceRemoval> RemoveAsync(HarnessLayout layout, SpaceItem item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (Standing(OrchestratorLayout.Of(layout, item.Name!)) is (SpaceStanding.InUse, var held))
        {
            return new SpaceRemoval(item, Gone: false, held);
        }

        var deleted = await orchestrators.DeleteAsync(new OrchestratorDeleteRequest(layout.MainCheckoutRoot, item.Name!, DeleteEvidence: false), cancellationToken).ConfigureAwait(false);

        return deleted.Outcome.Succeeded ? new SpaceRemoval(item, Gone: true, Why: null) : new SpaceRemoval(item, Gone: false, deleted.Outcome.Message.TrimEnd('.'));
    }

    private (SpaceStanding Standing, string Why) Standing(OrchestratorLayout orchestrator)
    {
        try
        {
            if (_owner.MayBeLive(orchestrator))
            {
                return (SpaceStanding.InUse, "its run is still going");
            }

            return OrchestratorService.EngineHeld(store, _owner, orchestrator, out var gone) switch
            {
                _ when gone is not null => (SpaceStanding.InUse, gone.TrimEnd('.')),
                null => (SpaceStanding.Listed, "it was made by hand, and only you know whether its work is over"),
                { Flow.Status: nameof(FlowRunStatus.Done) } => (SpaceStanding.Recommended, "its run is done"),
                { Flow.Status: var status } => (SpaceStanding.InUse, $"its run is {status.ToLowerInvariant()}, and '{Hosts.ToolPackage.Command} resume-orchestrator {orchestrator.Name}' goes on with it"),
            };
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return (SpaceStanding.InUse, $"whether its run is over is not told: {ex.Message.TrimEnd('.')}");
        }
    }
}
