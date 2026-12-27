using System.Text.Json.Nodes;
using DssHarness.Core.Execution;
using DssHarness.Core.Output;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>One work item of a run, as a person names it.</summary>
/// <param name="Item">The item, as the run's records name it: the instance that first carried it (<see cref="FlowItems.ItemOf"/>); null for one that is planned and not begun.</param>
/// <param name="Spelling">How it is told from every other of the run: its instance's whole spelling; its name, for one not begun.</param>
/// <param name="Name">Its name, as the instance that carries it now holds it (<see cref="FlowWorkItems.NameOf"/>); its spelling, for one that has none.</param>
/// <param name="Planned">The item as planned, as the instance that carries it now holds it; for one not begun, as the check of its plan left it.</param>
public sealed record FlowNamedItem(string? Item, string Spelling, string Name, JsonNode? Planned)
{
    /// <summary>What <c>--item</c> names it by: its name, or its spelling where another of the run has that name too.</summary>
    public string Asked { get; init; } = Name;
}

/// <summary>
/// The work items of a run by the names a person knows them by, and the one rule by which a command's <c>--item</c> names one:
/// its whole name, letter for letter, or its instance's whole spelling, which tells two of one name apart. A part of a name
/// names none, and a name several have names none of them: each is refused with the whole names to choose from.
/// </summary>
/// <param name="run">The run's name, which a refusal says.</param>
/// <param name="all">Every work item of the run: each that began, in the order the run made them, then each planned that has not.</param>
public sealed class FlowNamedItems(string run, IReadOnlyList<FlowNamedItem> all)
{
    /// <summary>Every work item of the run: each that began, in the order the run made them, then each planned that has not.</summary>
    public IReadOnlyList<FlowNamedItem> All { get; } = all;

    /// <summary>The work items <paramref name="flow"/> records, and those its newest plan holds that no instance carries by their name yet. Linear in the run's steps.</summary>
    /// <param name="flow">The run's state.</param>
    /// <param name="items">Its work items (<see cref="FlowItems.Of"/>).</param>
    public static FlowNamedItems Of(FlowFile flow, FlowItems items)
    {
        ArgumentNullException.ThrowIfNull(flow);
        ArgumentNullException.ThrowIfNull(items);

        var began = new List<string>();
        var carrying = new Dictionary<string, FlowStepRecord>(StringComparer.Ordinal);
        var checks = new Dictionary<(string Step, int? Place), FlowStepRecord>();

        foreach (var step in Work.Each(flow.Steps))
        {
            if (step is { Type: "validate-plan", State: nameof(FlowInstanceState.Done) })
            {
                checks[(step.Step, step.Place)] = step;
            }
            else if (step.Group && items.Ids.ItemOrNone(step.Instance) == step.Instance && items.ItemOf(step.Instance) is { } item)
            {
                if (!carrying.ContainsKey(item))
                {
                    began.Add(item);
                }

                carrying[item] = step;
            }
        }

        List<FlowNamedItem> named = [.. began.Select(item =>
        {
            var spelling = items.Ids.Said(item);
            var planned = carrying[item].Item;

            return new FlowNamedItem(item, spelling, FlowWorkItems.NameOf(planned) ?? spelling, planned);
        })];
        var names = named.Select(item => item.Name).ToHashSet(StringComparer.Ordinal);

        foreach (var planned in checks.Values.SelectMany(check => check.Output is JsonObject output && output["items"] is JsonArray held ? held : []))
        {
            Work.Step();

            if (FlowWorkItems.NameOf(planned) is { } name && names.Add(name))
            {
                named.Add(new FlowNamedItem(Item: null, name, name, planned));
            }
        }

        var twice = named.CountBy(item => item.Name, StringComparer.Ordinal).Where(name => name.Value > 1).Select(name => name.Key).ToHashSet(StringComparer.Ordinal);

        return new FlowNamedItems(flow.Run, twice.Count == 0 ? named : [.. named.Select(item => twice.Contains(item.Name) ? item with { Asked = item.Spelling } : item)]);
    }

    /// <summary>The one work item <paramref name="asked"/> names; or why it names none, with the names to choose from.</summary>
    /// <param name="asked">What the command line, or an agent's call, gives.</param>
    /// <param name="by">What gave it, as a refusal names it.</param>
    public (FlowNamedItem? Item, string? Refusal) Find(string asked, string by = "--item")
    {
        ArgumentNullException.ThrowIfNull(asked);
        ArgumentException.ThrowIfNullOrWhiteSpace(by);

        if (All.FirstOrDefault(item => string.Equals(item.Spelling, asked, StringComparison.Ordinal)) is { } spelt)
        {
            return (spelt, null);
        }

        var named = All.Where(item => string.Equals(item.Name, asked, StringComparison.Ordinal)).ToList();

        if (named is [var one])
        {
            return (one, null);
        }

        if (named.Count > 1)
        {
            return (null, $"{by} '{asked}' names {ReportText.Counted(named.Count, "work item")} of run '{run}': name one by its instance, {ReportText.Listed(named.Select(item => $"'{item.Spelling}'"), "or")}");
        }

        var holding = All.Where(item => asked.Length > 0 && item.Name.Contains(asked, StringComparison.OrdinalIgnoreCase)).ToList();

        return (null, holding.Count > 0
            ? $"{by} '{asked}' is the whole name of no work item of run '{run}': give a name whole, {ReportText.Listed(holding.Select(Told), "or")}"
            : $"{by} names '{asked}', a work item run '{run}' does not hold: {(All.Count == 0 ? "it holds none yet" : $"it holds {ReportText.Listed(All.Select(Told), "and")}")}");
    }

    private static string Told(FlowNamedItem item) => $"'{item.Name}'";
}
