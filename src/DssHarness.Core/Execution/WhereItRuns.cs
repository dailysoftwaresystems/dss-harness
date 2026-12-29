using DssHarness.Core.Agents;
using DssHarness.Core.Platform;

namespace DssHarness.Core.Execution;

/// <summary>
/// The variables this tool gives what it starts to say where that runs - within which heavy leg, under which process slot,
/// under an agent, in the isolation of which trees: they name a process and a run, so they differ each time, and choose nothing of what a program makes.
/// The one list of them, for whoever tells two environments apart.
/// </summary>
internal static class WhereItRuns
{
    /// <summary>Each of them, by its name.</summary>
    public static IReadOnlyList<string> Variables { get; } = [LegAdmission.HeavyLegVariable, LegAdmission.ProcessSlotVariable, AgentChildEnvironment.AgentMarker, HeldTrees.Variable];
}
