using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Output;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The lines a change added to the files it is of, and took out of them: of each file, how many lines one side holds that the
/// other does not, each line as often as it stands there. A line only moved counts for none: it tells how large a change is,
/// and is no diff.
/// </summary>
/// <param name="Added">How many it added.</param>
/// <param name="Removed">How many it took out.</param>
public sealed record FlowChangedLines(long Added, long Removed)
{
    /// <summary>The lines <paramref name="after"/> holds more than <paramref name="before"/>, and those it holds no more: one look at each line of either, whatever they hold.</summary>
    /// <param name="before">The older side's lines, each by its hash.</param>
    /// <param name="after">The newer side's.</param>
    internal static FlowChangedLines Between(IReadOnlyList<UInt128> before, IReadOnlyList<UInt128> after)
    {
        var held = new Dictionary<UInt128, long>();

        foreach (var line in Work.Each(before))
        {
            held[line] = held.GetValueOrDefault(line) + 1;
        }

        var (added, kept) = (0L, 0L);

        foreach (var line in Work.Each(after))
        {
            if (held.GetValueOrDefault(line) is > 0 and var left)
            {
                held[line] = left - 1;
                kept++;
            }
            else
            {
                added++;
            }
        }

        return new(added, before.Count - kept);
    }
}

/// <summary>One attempt of a work item's agent that held a conversation, with each it took.</summary>
/// <param name="Step">The step, as the workflow names it.</param>
/// <param name="Model">The model that served it; null where its record names none.</param>
/// <param name="Conversations">Its conversations, in order.</param>
public sealed record FlowItemWork(string Step, string? Model, IReadOnlyList<FlowStepConversation> Conversations);

/// <summary>What a work item really took, measured: what its folds changed, and the conversations its agents held.</summary>
/// <param name="Files">How many files its folds wrote or removed, each once.</param>
/// <param name="Lines">The lines they changed; null where a fold of it could not count them.</param>
/// <param name="Work">Each attempt that held a conversation, in the order the run made their steps.</param>
public sealed record FlowItemSize(int Files, FlowChangedLines? Lines, IReadOnlyList<FlowItemWork> Work)
{
    /// <summary>
    /// The size as a planner reads it: files, lines, the tests its plan names, then the attempts that show how it fitted its
    /// agents - each that took more than one conversation, and the one that filled most of its model's context.
    /// </summary>
    /// <param name="planned">The item as planned; null or missing where it is not known.</param>
    public string Said(JsonNode? planned)
    {
        var tests = planned is JsonObject item && item["tests"] is JsonArray named ? named.Count : 0;
        var fullest = Work.Where(work => FillOf(work) is not null).MaxBy(FillOf);
        var said = Work.Where(work => work.Conversations.Count > 1 || ReferenceEquals(work, fullest)).Select(WorkSaid);

        return string.Join("; ", (string[])[$"{ReportText.Counted(Files, "file")}, {LinesSaid()}, {ReportText.Counted(tests, "test")} named", .. said]);
    }

    private string LinesSaid()
        => Lines is { } lines
            ? string.Create(CultureInfo.InvariantCulture, $"{lines.Added:N0} line(s) added and {lines.Removed:N0} taken out")
            : "its lines not counted";

    /// <summary>The most of its model's context a conversation of <paramref name="work"/> held; null where none was measured.</summary>
    private static double? FillOf(FlowItemWork work)
        => work.Conversations.Max(held => held is { Tokens: { } tokens, Context: > 0 and var context } ? (double?)tokens / context : null);

    private static string WorkSaid(FlowItemWork work)
        => $"'{work.Step}'{(work.Model is { } model ? $" on {model}" : string.Empty)} took {ReportText.Counted(work.Conversations.Count, "conversation")}: {string.Join(", then ", work.Conversations.Select(held => held.Said()))}";
}

/// <summary>
/// The measured sizes of a run's work items: the one owner of them, read of what the run's records keep of each step - what
/// its folds changed and the conversations its attempts held - never of what an agent says. Linear in the steps. An item no
/// fold of which is done has none: it was not built.
/// </summary>
public static class FlowItemSizes
{
    /// <summary>One step of a run, as its item's size reads it.</summary>
    /// <param name="Item">What the step is known to be of (<see cref="FlowItems.KnownItemOf"/>).</param>
    /// <param name="Name">The step, as the workflow names it.</param>
    /// <param name="Type">Its type; null for a group.</param>
    /// <param name="Done">Whether it ended done.</param>
    /// <param name="Output">Its output.</param>
    /// <param name="Attempts">Its attempts; null where none is kept.</param>
    public sealed record Step(string Item, string Name, string? Type, bool Done, JsonNode? Output, IReadOnlyList<FlowStepAttempt>? Attempts);

    /// <summary>The size of each work item <paramref name="steps"/> are of that was built, by the item.</summary>
    /// <param name="steps">The run's steps, in the order it made them.</param>
    public static IReadOnlyDictionary<string, FlowItemSize> Of(IEnumerable<Step> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);

        var gathered = new Dictionary<string, Gathered>(StringComparer.Ordinal);

        foreach (var step in Work.Each(steps))
        {
            var folds = step is { Type: "fold" or "delete-agent", Done: true, Output: JsonObject };
            var held = (step.Attempts ?? []).Where(attempt => attempt.Conversations is { Count: > 0 }).ToList();

            if (!folds && held.Count == 0)
            {
                continue;
            }

            if (!gathered.TryGetValue(step.Item, out var item))
            {
                gathered[step.Item] = item = new Gathered();
            }

            item.Work.AddRange(held.Select(attempt => new FlowItemWork(step.Name, attempt.Model, attempt.Conversations!)));

            if (folds)
            {
                item.Folded((JsonObject)step.Output!);
            }
        }

        return gathered.Where(item => item.Value.Files.Count > 0).ToDictionary(
            item => item.Key,
            item => new FlowItemSize(item.Value.Files.Count, item.Value.Lines, item.Value.Work),
            StringComparer.Ordinal);
    }

    /// <summary>The size of each work item <paramref name="flow"/> records that was built, a line each by its name, in the order the run made them.</summary>
    /// <param name="flow">The run's state.</param>
    public static IReadOnlyList<string> Of(FlowFile flow)
    {
        ArgumentNullException.ThrowIfNull(flow);

        var items = FlowItems.Of(flow);
        var sizes = Of(flow.Steps.Select(step => new Step(
            items.KnownItemOf(step.Instance),
            step.Step,
            step.Group ? null : step.Type,
            step.State == nameof(FlowInstanceState.Done),
            step.Output,
            step.Measure?.Attempts)));

        return [.. FlowNamedItems.Of(flow, items).All.Where(item => item.Item is not null && sizes.ContainsKey(item.Item)).Select(item => $"'{item.Name}': {sizes[item.Item!].Said(item.Planned)}")];
    }

    /// <summary>What the steps of one item gave it so far.</summary>
    private sealed class Gathered
    {
        public HashSet<string> Files { get; } = new(StringComparer.Ordinal);

        public List<FlowItemWork> Work { get; } = [];

        public FlowChangedLines? Lines { get; private set; } = new(0, 0);

        /// <summary>Adds what one fold of the item changed.</summary>
        public void Folded(JsonObject output)
        {
            string[] paths = [.. new[] { "written", "deleted" }.SelectMany(member => output[member] as JsonArray ?? []).Select(path => path!.GetValue<string>())];

            if (paths.Length == 0)
            {
                return;
            }

            Files.UnionWith(paths);
            Lines = Lines is { } so && output["lines"] is JsonObject lines
                ? new FlowChangedLines(so.Added + lines["added"]!.GetValue<long>(), so.Removed + lines["removed"]!.GetValue<long>())
                : null;
        }
    }
}
