using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The fold's own dry weighing of an agent's worktree, where a run asks what a fold of it would do, or what the agent
/// changed: weighed by the fold itself and nothing written, so no reader of what an agent changed has a rule of its own.
/// </summary>
internal static class FlowWeighing
{
    /// <summary>
    /// What a fold of <paramref name="agent"/> plans, with no allowance - or, where it could not be weighed, its worktree
    /// gone or a tree it cannot read, how that ended: short of success, with the weighing's own code and words. A weighing
    /// that could not be made is never one that found nothing.
    /// </summary>
    /// <param name="agents">Weighs it.</param>
    /// <param name="place">The run's place.</param>
    /// <param name="agent">The agent.</param>
    /// <param name="cancellationToken">Stops the weighing.</param>
    public static Task<(AgentPlanned? Planned, CommandOutcome? Unweighed)> OfAsync(IAgentService agents, FlowRunPlace place, string agent, CancellationToken cancellationToken)
        => WeighedAsync(agents, place, agent, new FoldAllowances(), ownOnly: false, cancellationToken);

    /// <summary>
    /// What <paramref name="agent"/> changed itself, as <see cref="OfAsync"/> answers it: nothing of what a merge of what
    /// both trees changed would give, so none is measured (<see cref="FoldAgentRequest.OwnOnly"/>).
    /// </summary>
    /// <param name="agents">Weighs it.</param>
    /// <param name="place">The run's place.</param>
    /// <param name="agent">The agent.</param>
    /// <param name="cancellationToken">Stops the weighing.</param>
    public static Task<(AgentPlanned? Planned, CommandOutcome? Unweighed)> OwnAsync(IAgentService agents, FlowRunPlace place, string agent, CancellationToken cancellationToken)
        => WeighedAsync(agents, place, agent, new FoldAllowances(), ownOnly: true, cancellationToken);

    /// <summary>
    /// What <paramref name="agent"/> changed itself, as <see cref="OwnAsync"/> answers it, each row it files that no registry
    /// holds taken for a new one. Nobody has named one new until its fold is asked to apply it, and until then no fold plans
    /// it or the registry it goes into: the row is the agent's own change all the same.
    /// </summary>
    /// <param name="agents">Weighs it.</param>
    /// <param name="place">The run's place.</param>
    /// <param name="agent">The agent.</param>
    /// <param name="cancellationToken">Stops the weighing.</param>
    public static async Task<(AgentPlanned? Planned, CommandOutcome? Unweighed)> OwnWithNewRowsAsync(IAgentService agents, FlowRunPlace place, string agent, CancellationToken cancellationToken)
    {
        var weighed = await OwnAsync(agents, place, agent, cancellationToken).ConfigureAwait(false);

        return weighed.Planned is { NewRows: { Count: > 0 } unnamed }
            ? await WeighedAsync(agents, place, agent, new FoldAllowances { New = unnamed }, ownOnly: true, cancellationToken).ConfigureAwait(false)
            : weighed;
    }

    /// <summary>What a fold of <paramref name="agent"/> plans with <paramref name="allowances"/>, as <see cref="OfAsync"/> answers it, or <see cref="OwnAsync"/> where <paramref name="ownOnly"/>.</summary>
    private static async Task<(AgentPlanned? Planned, CommandOutcome? Unweighed)> WeighedAsync(
        IAgentService agents,
        FlowRunPlace place,
        string agent,
        FoldAllowances allowances,
        bool ownOnly,
        CancellationToken cancellationToken)
    {
        try
        {
            var weighed = await agents.FoldAsync(
                new FoldAgentRequest(place.Repository, place.Run, agent, allowances, Apply: false) { ByRun = true, OwnOnly = ownOnly },
                cancellationToken).ConfigureAwait(false);

            return weighed.Facts?.Planned is { } planned
                ? (planned, null)
                : (null, weighed.Outcome.Succeeded ? new CommandOutcome(HarnessExit.InternalError, weighed.Outcome.Message) : weighed.Outcome);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return (null, new CommandOutcome(ex.ExitCode, ex.Message));
        }
    }
}
