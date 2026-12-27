using System.Text.Json.Nodes;
using DssHarness.Core.Output;

namespace DssHarness.Core.Agents.Runtime;

/// <content><c>keep_standing</c>: where the agent says its work stands.</content>
public sealed partial class AgentToolRuntime
{
    /// <summary>
    /// <c>keep_standing</c>: answered as kept where each field given says something. The call is the record: the step's
    /// stream holds its input, masked, and the compaction of the conversation reads the newest of them
    /// (<see cref="AgentStanding"/>).
    /// </summary>
    private static Answer KeepStanding(JsonObject input)
        => AgentStanding.Fields.Where(field => Text(input, field) is { } said && string.IsNullOrWhiteSpace(said)).ToList() is [_, ..] blank
            ? Answer.Failed($"{ReportText.Listed(blank.Select(field => $"'{field}'"), "and")} {(blank.Count == 1 ? "is" : "are")} blank: say it, or leave '{AgentStanding.Decided}' out; what you kept before stands")
            : Answer.Done("kept; it stands until you keep it anew");
}
