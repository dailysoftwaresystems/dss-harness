using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration;

/// <summary>
/// The orchestrator a command writes to no longer stands - its record gone, or another made since under its name
/// (<see cref="OrchestrationStore.Gone"/>) - as the door every such write goes through met it
/// (<see cref="OrchestrationStore.IntoStanding{T}"/>): the cause what is raised over it keeps, so an answer tells a run
/// deleted as the command worked from a file of it that could not be written, and names no record of it. Never raised alone.
/// </summary>
/// <param name="why">Why it does not stand.</param>
internal sealed class OrchestratorGoneException(string why) : Exception(why)
{
    /// <summary>The refusal of a write to an orchestrator gone (<see cref="HarnessExit.Refused"/>), nothing written, this its cause: the one maker of it.</summary>
    /// <param name="why">Why it does not stand.</param>
    public static HarnessException Raised(string why) => new(HarnessExit.Refused, why, new OrchestratorGoneException(why));

    /// <summary>Whether <paramref name="met"/> is that refusal.</summary>
    /// <param name="met">What a write raised.</param>
    public static bool Is(Exception met)
    {
        ArgumentNullException.ThrowIfNull(met);
        return met.InnerException is OrchestratorGoneException;
    }
}
