using System.Text.Json.Nodes;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// Which work item each step of a run is of, and whose each agent's work is, read once from the run's steps: the one
/// place that decides it. A step's item is the one its instance names (<see cref="FlowInstanceId.ItemOrNone"/>), and one
/// work item may be carried by several instances of its group - where a plan update redoes or undoes it, its work goes on
/// in one that visits its instance again in its place, or in a new one once that has ended, and where its group is opened
/// again, whole, in the place of an earlier visit, it goes on in the instance that visit opens for it - so the item is the
/// instance that first carried it.
/// </summary>
/// <remarks>
/// <para>
/// Which instances carry one item is what their records say (<see cref="FlowStepRecord.CarriesOn"/>), and never a name or
/// a place in a list: work a plan update adds is an item of its own, though one whose work is over is named alike, and so
/// is an item of a later round, and one of a remedy for another failure.
/// </para>
/// <para>
/// Where a visit took another's place (<see cref="FlowPlaces"/>) and which item an instance of it carries on cannot be
/// told (<see cref="FlowEarlierItems"/>), all it may be are read as one item with it. Its tests then cover each, and whose
/// change it is is not known (<see cref="OwnerOf"/>). An earlier release recorded none of it, and so its instances are
/// read the same way: as one item with the one they may carry on, whose work it is not known. Nor did it tell work a plan
/// update added from work done again, so there an instance that carries a piece of an update is one item with the one it
/// visits again (<see cref="FlowStepRecord.AgainOf"/>), or else with the newest before it that is named alike.
/// </para>
/// </remarks>
public sealed class FlowItems
{
    /// <summary>For each instance joined to another: one it is one item with, nearer to the first that carried it.</summary>
    private readonly Dictionary<string, string> _joined = new(StringComparer.Ordinal);

    /// <summary>For each item's instance: where the run made it among them, from 0.</summary>
    private readonly Dictionary<string, int> _order = new(StringComparer.Ordinal);

    /// <summary>Each item that may be more than one, by the instance that first carried any of it.</summary>
    private readonly HashSet<string> _untold;

    /// <summary>For each agent the run's steps made or worked in: the item of each of those steps, null among them for a step of none.</summary>
    private readonly ILookup<string, string?> _itemsOf;

    /// <summary>Each agent a <c>create-agent</c> step made and ended done.</summary>
    private readonly HashSet<string> _made;

    private FlowItems(IReadOnlyList<FlowItemStep> groups, IReadOnlyList<FlowStepRecord> steps)
    {
        var items = groups.Where(step => FlowInstanceId.ItemOrNone(step.Instance) == step.Instance).ToList();

        foreach (var item in items)
        {
            _order.Add(item.Instance, _order.Count);
        }

        _untold = [.. Joined(groups.ToDictionary(step => step.Instance, StringComparer.Ordinal), items).Select(First)];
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
    public static FlowItems Of(FlowFile? flow)
    {
        IReadOnlyList<FlowStepRecord> steps = flow?.Steps ?? [];
        var began = FlowItemStep.Beginning(steps.Where(step => !step.Group && step.StartedAt is not null).Select(step => step.Instance));

        return new([.. steps.Where(step => step.Group).Select(step => FlowItemStep.Of(step, began.Contains(step.Instance)))], steps) { Known = flow is not null };
    }

    /// <summary>The work items of the steps the engine holds, whose agents it knows itself: none of them is known here.</summary>
    /// <param name="groups">Each group's instance, in the order the run made them.</param>
    internal static FlowItems Among(IReadOnlyList<FlowItemStep> groups) => new(groups, []) { Known = true };

    /// <summary>Whether the run's record of its steps was read: where it was not, no agent's steps are known.</summary>
    public bool Known { get; private init; }

    /// <summary>The work item <paramref name="instance"/> is a step of, by the instance that first carried it; null for a step of none.</summary>
    /// <param name="instance">The step's instance, or an item's own.</param>
    public string? ItemOf(string instance)
        => FlowInstanceId.ItemOrNone(instance) is { } item ? First(item) : null;

    /// <summary>
    /// What <paramref name="instance"/> is known to be a step of, which is all that stands for what one item did and
    /// nothing else: its work item, or the instance that carries it where that item may be more than one; a step of no
    /// item is a step of itself.
    /// </summary>
    /// <param name="instance">The step's instance, or an item's own.</param>
    public string KnownItemOf(string instance)
        => FlowInstanceId.ItemOrNone(instance) is { } item ? OwnerNamed(item) ?? item : instance;

    /// <summary>
    /// Whose the work of <paramref name="agent"/> is: the one item every step that made it or worked in it is of. Null
    /// where they are of several items, where one is of none, where no step did, and where that item may be more than one:
    /// whose its change is cannot be told.
    /// </summary>
    /// <param name="agent">The agent.</param>
    public string? OwnerOf(string agent) => _itemsOf[agent].Take(2).ToList() is [{ } owner] ? OwnerNamed(owner) : null;

    /// <summary>
    /// The item a record of a change says it is of, whichever instance carried it then; null where that may be more than
    /// one, as <see cref="OwnerOf"/> says.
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

    /// <summary>Joins each of <paramref name="items"/>, in the order the run made them, to those it is one item with.</summary>
    /// <returns>Each whose record does not say which item it carries on, where it was joined to one all the same.</returns>
    private List<string> Joined(IReadOnlyDictionary<string, FlowItemStep> groups, IReadOnlyList<FlowItemStep> items)
    {
        var places = new FlowPlaces(groups.GetValueOrDefault);
        var byName = items.Any(item => item is { CarriesOn: null, PieceOf: not null });
        var named = new Dictionary<(string Group, string Name), string>();
        var anyOf = new Dictionary<IReadOnlyList<string>, FlowEarlier>(ReferenceEqualityComparer.Instance);
        var pieces = new Dictionary<string, string>(StringComparer.Ordinal);
        var untold = new List<string>();

        // What an earlier release's item given a piece of a plan update may carry on is also the one that piece may be of.
        void Carries(string item, FlowEarlier earlier)
            => places.Carries(item, pieces.TryGetValue(item, out var piece) ? new FlowEarlier(told: false, alone: false, recorded: false, () => [piece, .. earlier.Ids]) : earlier);

        // In the order the run made them, an item is decided after the one it is in, for it may carry on only what is in
        // what that one carries on, and after whatever carried it before.
        foreach (var opened in items.GroupBy(item => FlowInstanceId.LoopOf(item.Instance)!, StringComparer.Ordinal))
        {
            var earlier = places.ItemsBefore(opened.Key);
            var recorded = earlier != FlowEarlier.None && earlier.Recorded;
            var unsaid = new List<FlowItemStep>();

            foreach (var item in opened)
            {
                var name = byName ? FlowWorkItems.KeyOf(FlowInstanceId.PathOf(item.Instance), FlowWorkItems.NameOf(item.Value())) : null;

                if (item.CarriesOn is { } before)
                {
                    Join(item.Instance, before);
                }
                else if (recorded || item.PieceOf is null)
                {
                    unsaid.Add(item);
                }
                else
                {
                    // An earlier release's, given a piece of a plan update. Its own round of work updates alone owe it
                    // holds no other, and took no visit's place: nothing left or retried the one before it.
                    if (TookAPlace(groups, opened.Key))
                    {
                        unsaid.Add(item);
                    }

                    if ((item.AgainOf ?? (name is { } known ? named.GetValueOrDefault(known) : null)) is { } piece && piece != item.Instance)
                    {
                        Join(item.Instance, piece);
                        untold.Add(item.Instance);
                        pieces.Add(item.Instance, piece);
                    }

                    Carries(item.Instance, FlowEarlier.None);
                }

                if (name is { } of)
                {
                    named[of] = item.Instance;
                }
            }

            if (earlier == FlowEarlier.None || unsaid.Count == 0)
            {
                continue;
            }

            earlier.Items ??= new FlowEarlierItems([.. earlier.Ids.Select(id => groups[id])]);

            foreach (var (instance, (one, any)) in earlier.Items.CarriedBy(unsaid, opened.Select(item => item.CarriesOn).OfType<string>(), earlier.Alone))
            {
                if (one is not null)
                {
                    Join(instance, one);
                    untold.Add(instance);
                    Carries(instance, places.One(one, told: false, earlier.Alone, earlier.Recorded));
                }
                else if (any is [var first, ..])
                {
                    if (!anyOf.TryGetValue(any, out var all))
                    {
                        all = anyOf[any] = new FlowEarlier(told: false, alone: false, earlier.Recorded, () => any);

                        foreach (var other in any)
                        {
                            Join(first, other);
                        }
                    }

                    Join(instance, first);
                    untold.Add(instance);
                    Carries(instance, all);
                }
                else
                {
                    Carries(instance, FlowEarlier.None);
                }
            }
        }

        return untold;
    }

    /// <summary>Whether an earlier release's record says <paramref name="visit"/> took another's place: it is the first of its name, inside one that did, or the one before it was left or retried.</summary>
    private static bool TookAPlace(IReadOnlyDictionary<string, FlowItemStep> groups, string visit)
        => FlowInstanceId.MemberOf(visit) is var (_, name, number)
            && (number == 1 || groups.GetValueOrDefault(FlowInstanceId.OfVisit(FlowInstanceId.SiblingOf(visit, name), number - 1)) is { Left: true });

    /// <summary>Makes two instances of one item.</summary>
    private void Join(string instance, string other)
    {
        var one = First(instance);
        var two = First(other);

        if (one == two)
        {
            return;
        }

        // The one the run made first stands for both; one no record is of stands for none but itself.
        var (first, joined) = _order.GetValueOrDefault(one, int.MaxValue) <= _order.GetValueOrDefault(two, int.MaxValue) ? (one, two) : (two, one);
        _joined[joined] = first;
    }

    /// <summary>The instance that first carried the item <paramref name="item"/> is an instance of.</summary>
    private string First(string item)
    {
        var first = item;

        while (_joined.TryGetValue(first, out var nearer))
        {
            first = nearer;
        }

        // Each gone through is joined to it at once, so however many are joined one after another, each is gone through
        // but a few times.
        while (item != first)
        {
            (item, _joined[item]) = (_joined[item], first);
        }

        return first;
    }
}

/// <summary>
/// One group's instance of a run - a block, a loop, an item or a round of one - as what decides which work items the run
/// has reads it (<see cref="FlowItems"/>), of the run's record and of the engine's own steps alike.
/// </summary>
/// <param name="Instance">Its id.</param>
internal sealed record FlowItemStep(string Instance)
{
    /// <summary>Reads the work item, where it is an item's own instance: asked for only where it is compared or its name is, for the engine copies it.</summary>
    public Func<JsonNode?> Value { get; init; } = () => null;

    /// <summary><see cref="FlowStepRecord.PieceOf"/>.</summary>
    public string? PieceOf { get; init; }

    /// <summary><see cref="FlowStepRecord.AgainOf"/>.</summary>
    public string? AgainOf { get; init; }

    /// <summary><see cref="FlowStepRecord.CarriesOn"/>.</summary>
    public string? CarriesOn { get; init; }

    /// <summary><see cref="FlowStepRecord.InPlaceOf"/>.</summary>
    public string? InPlaceOf { get; init; }

    /// <summary><see cref="FlowStepRecord.RaisedBy"/>.</summary>
    public string? RaisedBy { get; init; }

    /// <summary><see cref="FlowStepRecord.RaisedByAttempt"/>.</summary>
    public int? RaisedByAttempt { get; init; }

    /// <summary>Whether it ended failed: read of a run's record, where an earlier release's raise says no attempt; the engine holds no instance it asks, its visits saying their place (<see cref="FlowPlaces.RaisedBefore"/>).</summary>
    public bool Failed { get; init; }

    /// <summary>Whether a redirect left it, or a retry the schedule opens runs it again (<see cref="FlowStepRecord.LeftBy"/>, <see cref="FlowStepRecord.Retried"/>): read of a run's record, where no visit says its place (<see cref="FlowItems.TookAPlace"/>).</summary>
    public bool Left { get; init; }

    /// <summary>Whether it is an item's own instance a step of which began, at any depth.</summary>
    public bool Began { get; init; }

    /// <summary>One group's instance as its record says it.</summary>
    /// <param name="step">Its record.</param>
    /// <param name="began">Whether it is an item's own a step of which began (<see cref="Beginning"/>).</param>
    public static FlowItemStep Of(FlowStepRecord step, bool began) => new(step.Instance)
    {
        Value = () => step.Item,
        PieceOf = step.PieceOf,
        AgainOf = step.AgainOf,
        CarriesOn = step.CarriesOn,
        InPlaceOf = step.InPlaceOf,
        RaisedBy = step.RaisedBy,
        RaisedByAttempt = step.RaisedByAttempt,
        Failed = step.State == nameof(FlowInstanceState.Failed),
        Left = step.LeftBy is not null || step.Retried == true,
        Began = began,
    };

    /// <summary>Each item a step of <paramref name="begun"/> is in, at any depth.</summary>
    /// <param name="begun">Each step that began, by its instance.</param>
    public static IReadOnlySet<string> Beginning(IEnumerable<string> begun)
    {
        var items = new HashSet<string>(StringComparer.Ordinal);

        foreach (var step in begun)
        {
            // Up from the innermost item, to the first that is known to have begun already.
            for (var item = FlowInstanceId.ItemOrNone(step); item is not null && items.Add(item); item = FlowInstanceId.MemberOf(item).Scope is { Length: > 0 } around ? FlowInstanceId.ItemOrNone(around) : null)
            {
            }
        }

        return items;
    }
}
