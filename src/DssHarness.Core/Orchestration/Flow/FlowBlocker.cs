using System.Text.Json.Nodes;
using DssHarness.Core.Json;
using DssHarness.Core.Output;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// An issue that was there before the run and that the run fixes at once, asking nobody, as its triage said in so many words:
/// it stops a step (<c>blocks</c>), or it is critical (<c>critical</c>). The one saying of it, wherever a person is shown such
/// an issue - the question, the notice as its fix begins, the run's status, its report and its JSON.
/// </summary>
/// <param name="Step">The step it holds, by its spelling; null for one that is critical and holds none.</param>
/// <param name="Why">What it keeps that step from doing, or why it is critical, as its triage said it.</param>
/// <param name="Title">The issue in one line.</param>
/// <param name="Solution">The long-term solution the run builds of it; null where no triage gave one.</param>
/// <param name="Days">What that solution costs a person, in working days; null where its triage said none.</param>
public sealed record FlowBlocker(string? Step, string Why, string Title, string? Solution = null, decimal? Days = null)
{
    /// <summary>The member of a triage's output that holds this while it is so, as the engine that holds the run last judged it.</summary>
    internal const string Member = "fixedNow";

    /// <summary>It as a person reads it, before anything else that is said of the issue.</summary>
    public string Said()
        => (Step is { } step
                ? $"This blocks the work: it has to be fixed before the run can go on. It holds '{step}'{(string.IsNullOrWhiteSpace(Why) ? "." : $": {ReportText.Sentence(Why)}")}"
                : $"This is critical{(string.IsNullOrWhiteSpace(Why) ? "." : $": {ReportText.Sentence(Why)}")}")
            + (string.IsNullOrWhiteSpace(Solution) ? string.Empty : $" The run fixes it at once, by its long-term solution: {ReportText.Sentence(Solution)}")
            + (Days is { } days ? $" Estimate: {FlowDays.Said(days)}." : string.Empty);

    /// <summary>It with the issue it is of, where nothing beside it names that.</summary>
    public string Whole() => $"{ReportText.Sentence(Title)} {Said()}";

    /// <summary>What is wrong with it; null when nothing is.</summary>
    public string? Problem() => Step is not null && string.IsNullOrWhiteSpace(Step) ? "it says it blocks the work and names no step" : null;

    /// <summary>It as every document holds it.</summary>
    internal JsonObject ToJson() => new() { ["step"] = Step, ["why"] = Why, ["title"] = Title, ["solution"] = Solution, ["days"] = Days };

    /// <summary>The blocker <paramref name="held"/>, a document's, holds (<see cref="ToJson"/>).</summary>
    /// <param name="held">The document's member.</param>
    internal static FlowBlocker FromJson(JsonNode held)
        => new(
            held["step"]?.GetValue<string>(),
            held["why"]!.GetValue<string>(),
            held["title"]!.GetValue<string>(),
            held["solution"]?.GetValue<string>(),
            held["days"] is { } days ? decimal.Parse(days.ToText(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture) : null);

    /// <summary>Whether <paramref name="answer"/>, a triage's, says its issue stops the step that reported it.</summary>
    /// <param name="answer">The answer.</param>
    internal static bool In(JsonNode? answer) => answer?["blocks"] is JsonValue said && said.TryGetValue<bool>(out var blocks) && blocks;

    /// <summary>
    /// Every issue that holds a step of the run as its records stand, in the order they were met: what the engine wrote with
    /// each triage while the run could not go past the step. None once it did, however it did.
    /// </summary>
    /// <param name="flow">The run's state.</param>
    /// <param name="ids">The run's instances.</param>
    public static IReadOnlyList<FlowBlocker> Holding(FlowFile flow, FlowInstanceTree ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        return [.. FixedNow(flow).Where(blocker => blocker.Step is not null)];
    }

    /// <summary>Every issue the run is fixing at once because it is critical, and that holds no step, in the order they were met.</summary>
    /// <param name="flow">The run's state.</param>
    public static IReadOnlyList<FlowBlocker> Critical(FlowFile flow) => [.. FixedNow(flow).Where(blocker => blocker.Step is null)];

    private static IEnumerable<FlowBlocker> FixedNow(FlowFile flow)
    {
        ArgumentNullException.ThrowIfNull(flow);
        return flow.Steps.Where(step => step.Issue is not null).Select(step => (step.Output as JsonObject)?[Member]).OfType<JsonObject>().Select(FromJson);
    }
}
