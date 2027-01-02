namespace DssHarness.Core.Agents;

/// <summary>
/// How often one model is asked again for a step, in one count: for an answer sent back that is no better than the best before it, whether it did not
/// read (<see cref="StructuredOutputGate"/>) or a step that reads it found it wrong, and for a launch begun anew once its agent failed
/// (<see cref="AgentRunner"/>). One is held for a model by every launch of it, so a step's <c>retries</c> bounds its answers on a model whichever way
/// they fail, never each way for itself.
/// </summary>
/// <param name="allowed">How often it may be asked again: the step's <c>retries</c>.</param>
public sealed class AgentTries(int allowed)
{
    /// <summary>How often it may be asked again.</summary>
    public int Allowed { get; } = allowed;

    /// <summary>How often it was.</summary>
    public int Spent { get; private set; }

    /// <summary>Takes one of what is left; false where none is.</summary>
    public bool Take()
    {
        if (Spent >= Allowed)
        {
            return false;
        }

        Spent++;

        return true;
    }
}
