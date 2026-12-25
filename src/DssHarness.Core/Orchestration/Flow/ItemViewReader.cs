using DssHarness.Core.Execution;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The one reading of a work item's steps from a run's records, of every instance that carries it: what a look at an item, its
/// transcript and the following of it say alike. It keeps the item's own steps alone, and takes each step's newer record as the
/// run writes it, so following an item costs what changed of it.
/// </summary>
/// <param name="named">The item.</param>
/// <param name="items">The run's work items.</param>
internal sealed class ItemViewReader(FlowNamedItem named, FlowItems items)
{
    /// <summary>Its steps, each with its place among those the run made.</summary>
    private readonly Dictionary<string, (long Made, FlowStepRecord Record)> _steps = new(StringComparer.Ordinal);
    private long _made;

    /// <summary>The instance that carries the item now: the newest the run made for it.</summary>
    private FlowStepRecord? _carrier;

    /// <summary>Each instance that carried it.</summary>
    private readonly HashSet<string> _carriers = new(StringComparer.Ordinal);

    /// <summary>The item, with what the instance that carries it now was given to do.</summary>
    public FlowNamedItem Named { get; private set; } = named;

    /// <summary>How the instance that carries it now stands, by its record's word; null where none does.</summary>
    public string? State => _carrier?.State;

    /// <summary>Whether that instance ended: nothing more of it runs, unless something opens the item again.</summary>
    public bool Ended => _carrier is { } carrier && HasEnded(carrier);

    /// <summary>The item as <paramref name="flow"/> records it. Linear in the run's steps; its own are put in the order they began.</summary>
    /// <param name="flow">The run's state.</param>
    /// <param name="items">Its work items.</param>
    /// <param name="named">The item.</param>
    public static ItemViewReader Of(FlowFile flow, FlowItems items, FlowNamedItem named)
    {
        ArgumentNullException.ThrowIfNull(flow);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(named);

        var reader = new ItemViewReader(named, items);

        foreach (var step in Work.Each(flow.Steps))
        {
            _ = reader.Take(step);
        }

        return reader;
    }

    /// <summary>Takes <paramref name="record"/>, a step's record as it is now, in the place of what it said before.</summary>
    /// <param name="record">The record; one of another item's is passed over.</param>
    /// <returns>The step, where it is one of the item's; null for the item's own instances, a group in it and every other step.</returns>
    public ItemViewStep? Take(FlowStepRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (Named.Item is not { } item || items.ItemOf(record.Instance) != items.ItemOf(item))
        {
            return null;
        }

        if (record.Group)
        {
            // The newest the run made for the item carries it: an older one's record written again says nothing of it now.
            if (items.Ids.ItemOrNone(record.Instance) == record.Instance && (_carriers.Add(record.Instance) || _carrier?.Instance == record.Instance))
            {
                _carrier = record;
                Named = Named with { Planned = record.Item, Name = FlowWorkItems.NameOf(record.Item) ?? Named.Name };
            }

            return null;
        }

        _steps[record.Instance] = (_steps.TryGetValue(record.Instance, out var before) ? before.Made : _made++, record);

        return Of(record);
    }

    /// <summary>Lets go of a step the run took back.</summary>
    /// <param name="instance">The step.</param>
    public void Drop(string instance) => _steps.Remove(instance);

    /// <summary>
    /// The item as it stands. Its steps are put in the order they began, which their records say and no order they are kept in
    /// does - a step made with its group begins after one a failure raised later -, so that much of it is a sort, n log n in the
    /// item's own steps: no linear order of them is recorded.
    /// </summary>
    public ItemView View()
    {
        var made = _steps.Values.OrderBy(step => step.Made).Select(step => step.Record).ToList();

        return new ItemView(
            Named,
            State,
            [.. made.Where(HasBegun).OrderBy(BeganAt).Concat(made.Where(step => !HasBegun(step))).Select(Of)],
            Named.Item is { } item ? [.. items.AgentsOf(item).Where(items.Made)] : [],
            made.Any(step => step is { Type: "fold", State: nameof(FlowInstanceState.Done) }))
        {
            Ended = Ended,
        };
    }

    /// <summary>Whether <paramref name="step"/> ever began.</summary>
    internal static bool HasBegun(FlowStepRecord step) => step.StartedAt is not null || step.AttemptBegan is not null;

    /// <summary>Whether <paramref name="step"/> ended, by the engine's own rule of what is left (<see cref="FlowInstance.IsLeft"/>).</summary>
    internal static bool HasEnded(FlowStepRecord step)
        => FlowRecordNames.Is<FlowInstanceState>(step.State) && !FlowInstance.IsLeft(FlowRecordNames.Of<FlowInstanceState>(step.State), step.EndedFor);

    private static long BeganAt(FlowStepRecord step) => step.FirstAttemptBegan ?? step.AttemptBegan ?? long.MaxValue;

    private ItemViewStep Of(FlowStepRecord step)
        => new(step, items.Ids.Said(step.Instance), step is { Type: "reason", Agent: { } agent } && items.Made(agent));
}
