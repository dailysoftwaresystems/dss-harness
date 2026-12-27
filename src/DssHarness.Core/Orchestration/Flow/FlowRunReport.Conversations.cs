using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Output;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>What the report tells of the conversations the run's agents held: how full each was of what its model's context holds, how that ended it and what it came to.</summary>
public static partial class FlowRunReport
{
    /// <summary>
    /// Every attempt that held a conversation, in the order the run made their steps: each of its conversations with what it
    /// held at its last answer, how its context ended it and what it came to none before it had, and how often it was compacted.
    /// </summary>
    private static IEnumerable<JsonObject> ConversationsOf(IReadOnlyList<FlowStepRecord> steps, FlowInstanceTree ids)
        => ConversedOf(steps).Select(held => new JsonObject
        {
            ["id"] = $"{ids.Spelt(held.Step.Instance)}@{held.Attempt.N.ToString(CultureInfo.InvariantCulture)}",
            ["step"] = ids.Spelt(held.Step.Instance),
            ["attempt"] = held.Attempt.N,
            ["compactions"] = held.Attempt.Compactions ?? 0,
            ["conversations"] = new JsonArray([.. held.Attempt.Conversations!.Select(one => (JsonNode)new JsonObject
            {
                ["tokens"] = one.Tokens,
                ["context"] = one.Context,
                ["ended"] = one.Ended,
                ["progress"] = one.Progress is { } came ? new JsonArray([.. came.Select(what => (JsonNode?)what)]) : null,
                ["said"] = one.Said() + (one.Progress is { } made ? $", {(made.Count > 0 ? string.Join(" and ", made) : "came no further")}" : string.Empty),
            })]),
        });

    /// <summary>One attempt's conversations, as a person reads them.</summary>
    private static string ConversationsSaid(JsonNode held)
    {
        var conversations = held["conversations"]!.AsArray();
        var compactions = held["compactions"]!.GetValue<int>();

        return $"{held["id"]!.GetValue<string>()} held {ReportText.Counted(conversations.Count, "conversation")}"
            + (compactions > 0 ? $", compacted {ReportText.Times(compactions)}" : string.Empty)
            + $": {string.Join("; then ", conversations.Select(one => one!["said"]!.GetValue<string>()))}";
    }

    /// <summary>A signal for each attempt that took more than one conversation: its work did not fit its agent's context.</summary>
    private static IEnumerable<FlowReportSignal> MoreThanOneConversation(IReadOnlyList<FlowStepRecord> steps, FlowInstanceTree ids)
        => ConversedOf(steps)
            .Where(held => held.Attempt.Conversations!.Count > 1)
            .OrderBy(held => ids.Spelt(held.Step.Instance), StringComparer.Ordinal)
            .ThenBy(held => held.Attempt.N)
            .Select(held => new FlowReportSignal(
                "moreThanOneConversation",
                [ids.Spelt(held.Step.Instance)],
                $"{ids.Spelt(held.Step.Instance)} attempt {held.Attempt.N.ToString(CultureInfo.InvariantCulture)} took {ReportText.Counted(held.Attempt.Conversations!.Count, "conversation")}: its work did not fit its agent's context"));

    /// <summary>The attempts that held a conversation, each with its step.</summary>
    private static IEnumerable<(FlowStepRecord Step, FlowStepAttempt Attempt)> ConversedOf(IReadOnlyList<FlowStepRecord> steps)
        => steps.SelectMany(step => (step.Measure?.Attempts ?? []).Where(attempt => attempt.Conversations is { Count: > 0 }).Select(attempt => (step, attempt)));
}
