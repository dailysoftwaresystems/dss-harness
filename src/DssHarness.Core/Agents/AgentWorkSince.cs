namespace DssHarness.Core.Agents;

/// <summary>
/// What of an agent's whole work a step that goes on with it is told beside its steps: whether the files still stand as the
/// step that answered last left them, what earlier steps ran that still holds, and what a person decided.
/// </summary>
/// <param name="Changed">Each thing that may have changed the files since that step, as a clause; none where nothing did.</param>
/// <param name="OthersWrote">When anything but that step last wrote in the tree, or moved it, before its answer or after; null where nothing did.</param>
/// <param name="Standing">The calls of the other steps of the work that nothing written since takes back.</param>
/// <param name="Decided">What a person decided, a line each (<see cref="Orchestration.Flow.FlowDecided.Said"/>).</param>
internal sealed record AgentWorkSince(IReadOnlyList<string> Changed, DateTimeOffset? OthersWrote, IReadOnlyList<AgentWorkCall> Standing, IReadOnlyList<string> Decided)
{
    /// <summary>Nothing beside the steps.</summary>
    public static AgentWorkSince None { get; } = new([], null, [], []);
}
