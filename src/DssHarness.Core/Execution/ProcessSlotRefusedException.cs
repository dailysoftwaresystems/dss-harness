namespace DssHarness.Core.Execution;

/// <summary>
/// A phase its machine did not let start: the process slot it asks for as it is about to start
/// (<see cref="PhaseRequest.ProcessSlot"/>) was not given it in the time its machine's rule allows. Nothing of the phase was
/// started or written; what ran it ends its leg <c>not-admitted</c>, or answers its agent's call not run.
/// </summary>
/// <param name="leg">The phase's leg.</param>
/// <param name="phase">The phase.</param>
/// <param name="refusal">Why, as a <c>not-admitted</c> line says it.</param>
public sealed class ProcessSlotRefusedException(string leg, string phase, string refusal)
    : Exception($"its {phase} phase was not let start: {refusal}")
{
    /// <summary>The phase's leg.</summary>
    public string Leg { get; } = leg;

    /// <summary>The phase.</summary>
    public string Phase { get; } = phase;

    /// <summary>Why, as a <c>not-admitted</c> line says it.</summary>
    public string Refusal { get; } = refusal;
}
