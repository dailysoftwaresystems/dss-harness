using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DssHarness.Core.Agents;

/// <summary>
/// The engine's account of a stored stream, written where an agent could not answer for itself: the handoff a safe
/// pause, a limit or a cut-off leaves holds what the stream shows and no more - the files every attempt wrote
/// the next one is told of (<see cref="AgentAttempt.SinceTold"/>), what their calls came to (<see cref="AgentWorkCalls"/>), and the last messages word for word, as many as
/// its caller keeps - beside the steps before it that left notes, named by step and never by path.
/// Nothing in it is written or shortened by a model, and nothing the engine wrote is given out as the model's own account:
/// the first line says the engine wrote it.
/// </summary>
public static class AgentStreamAccount
{
    /// <summary>
    /// The account of <paramref name="work"/> for the engine's own handoff: the handoff its agent wrote before, the files
    /// written, each once, what the calls came to, what was cut off before it answered, the last messages word for word, the
    /// steps named in <paramref name="before"/> that left notes, and where each attempt's conversation is. Null where the
    /// stream holds nothing to say, for the handoff then stands on its first line alone.
    /// </summary>
    /// <param name="work">The attempts the next one is told of (<see cref="AgentAttempt.SinceTold"/>).</param>
    /// <param name="calls">Their calls.</param>
    /// <param name="before">The spellings of the steps before this one that left notes, oldest first; each named by step and not by path.</param>
    /// <param name="keepMessages">How many of the agent's last messages the account keeps word for word.</param>
    /// <param name="conversations">For each attempt whose conversation is told (<see cref="AgentAttemptsSince.Conversed"/>), oldest first, the id <c>read_result</c> gives its conversation by, the answer of each call kept beside it; null where neither is kept.</param>
    internal static string? Of(AgentAttemptsSince work, AgentWorkCalls calls, IReadOnlyList<string> before, int keepMessages, IReadOnlyList<string>? conversations)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(calls);
        ArgumentNullException.ThrowIfNull(before);

        if (work.Events.Count == 0)
        {
            return null;
        }

        // What the agent's handoff covers it tells itself, but the calls it does not name: those the engine told beside it.
        var since = work.After.OfType<ToolCallFinished>().Select(call => call.Id).ToHashSet(StringComparer.Ordinal);
        var untold = calls.Untold(told: null, work.Handoff).Select(call => call.Id).ToHashSet(StringComparer.Ordinal);
        var ran = calls.Calls.Where(call => since.Contains(call.Id) || untold.Contains(call.Id)).ToList();
        var messages = LastMessages(work.After, keepMessages).Select(message => message.Text.TrimEnd()).ToList();
        var attempts = Named(work.Attempts.Count);

        // Every part says what it holds, or that it holds nothing: the next attempt reads the whole account as one
        // truth of where the work stood, and a part left out would read as a part unknown.
        var told = new StringBuilder();

        if (work.Handoff is { } handoff)
        {
            told.AppendLine($"The handoff the agent wrote as attempt {AgentCallLog.Number(work.Attempts[work.Covered - 1].Attempt)} ended:{Environment.NewLine}{handoff}");
        }

        told.AppendLine(calls.Written.Count == 0
            ? $"The files {attempts} wrote: none."
            : $"The files {attempts} wrote:{Environment.NewLine}{string.Join(Environment.NewLine, calls.Written.Select(path => $"- {path}"))}");
        told.AppendLine(AgentWorkCalls.Said(ran, conversations is not null, calls.Wrote) ?? "What it ran: none.");

        if (calls.BegunSaid(work.Handoff) is { } begun)
        {
            told.AppendLine(begun);
        }

        // Where the newest attempt ended with the handoff, that is what it said last.
        if (messages.Count > 0 || work.Covered < work.Attempts.Count)
        {
            told.AppendLine(messages.Count == 0
                ? $"The agent's last messages: {Named(work.Attempts.Count - work.Covered)} wrote none."
                : $"The agent's last messages, word for word:{Environment.NewLine}{string.Join($"{Environment.NewLine}{Environment.NewLine}", messages)}");
        }

        if (conversations is [_, ..])
        {
            told.AppendLine(conversations is [var one]
                ? $"Its conversation, the newest iteration first, is {Runtime.KeptPlaces.ById(one)}."
                : $"Its conversations, an attempt each, the oldest first: {string.Join(", ", conversations.Select(id => $"'{id}'"))}, which {Runtime.AgentTools.ReadResult} gives page by page.");
        }

        if (before is [_, ..] noted)
        {
            told.AppendLine(noted.Count > 2
                ? $"The steps before it that left notes: {AgentCallLog.Number(noted.Count)} of them, '{noted[0]}' to '{noted[^1]}'."
                : $"The steps before it that left notes: {string.Join(", ", noted.Select(spelling => $"'{spelling}'"))}.");
        }

        return told.ToString().TrimEnd();

        static string Named(int count) => count == 1 ? "the attempt" : $"the last {AgentCallLog.Number(count)} attempts";
    }

    /// <summary>
    /// The last messages <paramref name="attempt"/>'s agent wrote, oldest first: the one rule of what an agent said last,
    /// which the engine's own handoff and the state read of a run read alike. A
    /// message that only made calls said nothing, and is none of them.
    /// </summary>
    /// <param name="attempt">One attempt's events (<see cref="AgentAttempt.Newest"/>), in order.</param>
    /// <param name="keep">How many are kept; one at least.</param>
    internal static IReadOnlyList<AssistantMessage> LastMessages(IReadOnlyList<AgentEvent> attempt, int keep)
        => [.. attempt.OfType<AssistantMessage>().Where(message => !string.IsNullOrWhiteSpace(message.Text)).TakeLast(Math.Max(1, keep))];

    /// <summary>
    /// A retired tool's call as a line says it: the members <paramref name="saidBy"/> names, in order - a string as it
    /// stands, a list as its strings - never its input whole: an earlier release's command, its program and its arguments.
    /// As it stands where its first member is no string, or it does not read.
    /// </summary>
    /// <param name="input">The call's input, as the stream holds it masked.</param>
    /// <param name="saidBy">The members of its input the line says it by (<see cref="Runtime.AgentRetiredTool.SaidBy"/>).</param>
    internal static string Said(string input, IReadOnlyList<string> saidBy)
    {
        try
        {
            if (Json.JsonDepth.ParseNode(input) is JsonObject { } call && saidBy is [var first, ..] && Text(call[first]) is not null)
            {
                return string.Join(" ", saidBy.SelectMany(member => call[member] switch
                {
                    JsonArray list => list.Select(Text).OfType<string>(),
                    var value => Text(value) is { } text ? new[] { text } : [],
                })).TrimEnd();
            }
        }
        catch (JsonException)
        {
            // An input that does not read is said as it stands.
        }

        return input;
    }

    /// <summary>The string <paramref name="node"/> is; null where it is none.</summary>
    private static string? Text(JsonNode? node)
        => node is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;

    /// <summary>The paths a write's call names: its <c>path</c>, or both ends of a move; none where the input reads no path.</summary>
    /// <param name="input">The call's input, as the stream holds it masked.</param>
    internal static IReadOnlyList<string> Paths(string input)
    {
        try
        {
            if (Json.JsonDepth.ParseNode(input) is not JsonObject call)
            {
                return [];
            }

            var named = new List<string>();

            foreach (var member in new[] { "path", "from", "to" })
            {
                if (call[member] is JsonValue path && path.GetValueKind() == JsonValueKind.String)
                {
                    named.Add(path!.GetValue<string>());
                }
            }

            return named.Count == 0 ? [] : [.. named.Distinct(StringComparer.Ordinal)];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
