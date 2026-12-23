using System.Text.Json.Nodes;

namespace DssHarness.Core.Agents;

/// <summary>
/// The output a step's agent gave last that was sent back, which its next answer changes: a member that answer leaves out keeps
/// its value here, one it gives replaces it whole (<see cref="StructuredOutputGate"/>). One is held for a step, by every launch
/// of its run, and read back from the step's stream where the step is taken up between two answers.
/// </summary>
/// <remarks>It is held masked, by whoever sent it back, so nothing made of it holds a secret of the run's.</remarks>
/// <param name="output">The output, as the stream holds the last one sent back; null where none was.</param>
public sealed class AgentAnswerGiven(JsonObject? output = null)
{
    /// <summary>The output last sent back, masked, each member as its agent last gave it; null where none was.</summary>
    public JsonObject? Output { get; internal set; } = output;
}
