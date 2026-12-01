namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// Which work item each step of a run is of, and whose each agent's work is, read once from the run's record of its
/// steps: the one place that decides it. A step's item is the one its instance names
/// (<see cref="FlowInstanceId.ItemOrNone"/>), and one work item may be carried by several instances of its group - where a
/// plan update redoes or undoes it, its work goes on in one that visits its instance again in its place, or in a new one
/// once that has ended - so the item is the instance that first carried it.
/// </summary>
/// <remarks>
/// Which instances carry one item is what their records say (<see cref="FlowStepRecord.CarriesOn"/>), and never a name:
/// work a plan update adds is an item of its own, though one whose work is over is named alike, and so is an item of a
/// later round. An earlier release recorded none of it, and did not tell work added from work done again: there, an
/// instance that carries a piece of an update is read as one item with the one it visits again
/// (<see cref="FlowStepRecord.AgainOf"/>), or else with the newest before it that is named alike. Its tests then cover
/// both, and whose change it is is not known (<see cref="OwnerOf"/>).
/// </remarks>
public sealed class FlowItems
{
    /// <summary>For each instance that carries an item on: the instance that first carried it. Any other is its own.</summary>
    private readonly Dictionary<string, string> _first = new(StringComparer.Ordinal);

    /// <summary>Each item that may be two: an earlier release recorded too little to tell them apart.</summary>
    private readonly HashSet<string> _untold = new(StringComparer.Ordinal);

    /// <summary>For each agent the run's steps made or worked in: the item of each of those steps, null among them for a step of none.</summary>
    private readonly ILookup<string, string?> _itemsOf;

    /// <summary>Each agent a <c>create-agent</c> step made and ended done.</summary>
    private readonly HashSet<string> _made;

    private FlowItems(IReadOnlyList<FlowStepRecord> steps)
    {
        var named = new Dictionary<(string Group, string Name), string>();

        // In the order the run made them, so what carried an item before is always read first.
        foreach (var step in steps.Where(step => step.Group))
        {
            var name = FlowWorkItems.KeyOf(FlowInstanceId.PathOf(step.Instance), FlowWorkItems.NameOf(step.Item));
            var untold = step is { CarriesOn: null, PieceOf: not null } ? step.AgainOf ?? (name is { } known ? named.GetValueOrDefault(known) : null) : null;

            if ((step.CarriesOn ?? untold) is { } before && before != step.Instance)
            {
                _first[step.Instance] = _first.GetValueOrDefault(before, before);
            }

            if (untold is not null)
            {
                _untold.Add(_first[step.Instance]);
            }

            if (name is { } item)
            {
                named[item] = step.Instance;
            }
        }

        _itemsOf = steps
            .SelectMany(step => new[] { step.Made, step.Agent }.OfType<string>().Distinct(StringComparer.Ordinal).Select(agent => (Agent: agent, Item: ItemOf(step.Instance))))
            .Distinct()
            .ToLookup(work => work.Agent, work => work.Item, StringComparer.Ordinal);
        _made = steps
            .Where(step => step is { Type: "create-agent", State: nameof(FlowInstanceState.Done) })
            .Select(step => step.Made)
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>The work items of the run <paramref name="flow"/> records.</summary>
    /// <param name="flow">The run's record; null where it holds none, and each step's item is its instance's alone and no agent's is known.</param>
    public static FlowItems Of(FlowFile? flow) => new(flow?.Steps ?? []) { Known = flow is not null };

    /// <summary>Whether the run's record of its steps was read: where it was not, no agent's steps are known.</summary>
    public bool Known { get; private init; }

    /// <summary>The work item <paramref name="instance"/> is a step of, by the instance that first carried it; null for a step of none.</summary>
    /// <param name="instance">The step's instance, or an item's own.</param>
    public string? ItemOf(string instance)
        => FlowInstanceId.ItemOrNone(instance) is { } item ? _first.GetValueOrDefault(item, item) : null;

    /// <summary>
    /// Whose the work of <paramref name="agent"/> is: the one item every step that made it or worked in it is of. Null
    /// where they are of several items, where one is of none, where no step did, and where that item may be two:
    /// whose its change is cannot be told.
    /// </summary>
    /// <param name="agent">The agent.</param>
    public string? OwnerOf(string agent) => _itemsOf[agent].Take(2).ToList() is [{ } owner] ? OwnerNamed(owner) : null;

    /// <summary>
    /// The item a record of a change says it is of, whichever instance carried it then; null where that may be two, as
    /// <see cref="OwnerOf"/> says.
    /// </summary>
    /// <param name="instance">The item's instance, as the record names it.</param>
    public string? OwnerNamed(string instance) => ItemOf(instance) is { } item && !_untold.Contains(item) ? item : null;

    /// <summary>Whether a step of <paramref name="item"/> made <paramref name="agent"/> or worked in it.</summary>
    /// <param name="item">The item, as <see cref="ItemOf"/> names it.</param>
    /// <param name="agent">The agent.</param>
    public bool Works(string item, string agent) => _itemsOf[agent].Contains(item, StringComparer.Ordinal);

    /// <summary>
    /// Whether a step made <paramref name="agent"/> as one whose work is folded: never where it was only given its name, nor
    /// where a <c>reason</c> step made it for itself, for that one only reads.
    /// </summary>
    /// <param name="agent">The agent.</param>
    public bool Made(string agent) => _made.Contains(agent);

    /// <summary>Each agent a step of <paramref name="item"/> made or worked in, by name.</summary>
    /// <param name="item">The item, as <see cref="ItemOf"/> names it.</param>
    public IReadOnlyList<string> AgentsOf(string item)
        => [.. _itemsOf.Where(work => work.Contains(item, StringComparer.Ordinal)).Select(work => work.Key).Order(StringComparer.Ordinal)];
}
