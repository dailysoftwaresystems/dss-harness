using System.Collections.Immutable;
using System.Text.Json.Nodes;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// Which work item each step of a run is of, and whose each agent's work is, learned of each step as the run says it: the
/// one place that decides it. A step's item is the one its instance names (<see cref="FlowInstanceTree.ItemOrNone"/>), and one
/// work item may be carried by several instances of its group - where a plan update redoes or undoes it, its work goes on
/// in one that visits its instance again in its place, or in a new one once that has ended, and where its group is opened
/// again, whole, in the place of an earlier visit, it goes on in the instance that visit opens for it - so the item is the
/// instance that first carried it.
/// </summary>
/// <remarks>
/// <para>
/// Which instances carry one item is what their records say (<see cref="FlowStepRecord.CarriesOn"/>), and never a name or
/// a place in a list: work a plan update adds is an item of its own, though one whose work is over is named alike, and so
/// is an item of a later round, and one of a remedy for another failure. Each item's record settles it as the item is
/// made, and nothing made later changes it: the engine takes each item once as it makes it (<see cref="Take"/>), and its
/// reading grows with the run, never read again whole.
/// </para>
/// <para>
/// Where a visit took another's place (<see cref="FlowPlaces"/>) and which item an instance of it carries on cannot be
/// told (<see cref="FlowEarlierItems"/>), its record says all it may be (<see cref="FlowStepRecord.MayCarryOn"/>), read as
/// one item with it. Its tests then cover each, and whose change it is is not known (<see cref="OwnerOf"/>). An earlier
/// release recorded none of it, and so its instances are read the same way, from what its records say: as one item with
/// the one they may carry on, whose work it is not known. Nor did it tell work a plan update added from work done again, so
/// there an instance that carries a piece of an update is one item with the one it visits again
/// (<see cref="FlowStepRecord.AgainOf"/>), or else with the newest before it that is named alike. What that reading
/// settles of each (<see cref="Settled"/>) is what the session that takes such a run up writes into its records, once.
/// </para>
/// <para>
/// The engine holds one of them for the run's whole session, and hands it to each step's runner
/// (<see cref="FlowStepRun.Items"/>, among <see cref="FlowRunHeld"/>), so no step reads the run's record of its steps to learn whose work it meets. It is told
/// of each step as the run's records are (<see cref="Names"/>, <see cref="Forgets"/>), which a runner is asked after: what a
/// runner reads here is what the records say, as a command that reads them learns it (<see cref="Of(FlowFile)"/>). Only the
/// engine tells it anything, on its own thread; a runner asks on another, of one reading of it (<see cref="Now"/>), which
/// nothing told after changes: so what one ask finds an item by, the next does too, whatever the run makes meanwhile.
/// </para>
/// </remarks>
public sealed class FlowItems
{
    /// <summary>What this reading settled of each item whose record said nothing of whose work item it carries on.</summary>
    private readonly Dictionary<string, FlowEarlier> _settled = new(StringComparer.Ordinal);

    /// <summary>What each step that names an agent says of it, as it was last told, by its instance.</summary>
    private readonly Dictionary<string, Naming> _naming = new(StringComparer.Ordinal);

    /// <summary>What this says, as it is being told: what its own asks read.</summary>
    private Reading _reading = Reading.Nothing;

    /// <summary>What it said once the last telling was whole, which a runner's thread reads (<see cref="Now"/>).</summary>
    private volatile Reading _said = Reading.Nothing;

    /// <summary>The one this is a reading of; null for the one the run tells.</summary>
    private readonly FlowItems? _told;

    /// <summary>What stands for the item of a step of none: no instance's id.</summary>
    private const string OfNone = "";

    /// <summary>The run's instances, asked where an item, a loop or a visit is (<see cref="FlowInstanceTree"/>).</summary>
    private readonly FlowInstanceTree _ids;

    /// <summary>
    /// Told each time two items are found one, with the instance that stands for both and the one that stood for the other:
    /// what keeps anything by work item keeps it so (<see cref="FlowAffectedEntries.Joined"/>). Null where nothing is.
    /// </summary>
    private readonly Action<string, string>? _joining;

    private FlowItems(IReadOnlyList<FlowItemStep> groups, FlowInstanceTree ids, Action<string, string>? joining = null)
    {
        _ids = ids;
        _joining = joining;
        var items = groups.Where(IsItem).ToList();

        foreach (var item in items)
        {
            _reading = _reading with { Order = _reading.Order.Add(item.Instance, _reading.Order.Count) };
        }

        Join(groups.ToDictionary(step => step.Instance, StringComparer.Ordinal), items);
        _said = _reading;
    }

    /// <summary>One reading of <paramref name="told"/>, as it stands, which is told nothing more.</summary>
    private FlowItems(FlowItems told)
    {
        _ids = told._ids;
        _told = told;
        _reading = _said = told._said;
    }

    /// <summary>The work items of the run <paramref name="flow"/> records, asked of the instances it records alone.</summary>
    /// <param name="flow">The run's record.</param>
    public static FlowItems Of(FlowFile flow)
    {
        ArgumentNullException.ThrowIfNull(flow);
        var ids = FlowInstanceTree.Of(flow);
        var items = new FlowItems(GroupsOf(flow.Steps, ids), ids);

        foreach (var step in flow.Steps)
        {
            items.Names(step.Instance, step.Agent, step.Made, MakesOne(step.Type, step.State == nameof(FlowInstanceState.Done)));
        }

        return items;
    }

    /// <summary>
    /// The work items of the run <paramref name="flow"/> records, as a session that takes it up holds them: read of the
    /// records once, as the session begins; each item it makes after is taken as it is made (<see cref="Take"/>), and whose
    /// each agent's work is told of each step as the session says it (<see cref="Names"/>), the steps it took up among them.
    /// </summary>
    /// <param name="flow">The run's record.</param>
    /// <param name="ids">The run's instances (<see cref="FlowInstanceTree"/>).</param>
    /// <param name="joining">Told each time two items are found one, the instance that stands for both first.</param>
    internal static FlowItems AmongRecorded(FlowFile flow, FlowInstanceTree ids, Action<string, string> joining)
    {
        ArgumentNullException.ThrowIfNull(flow);
        return Among(GroupsOf(flow.Steps, ids), ids, joining);
    }

    /// <summary>Each group's instance <paramref name="steps"/> record, as its record says it, in the order they are recorded.</summary>
    private static IReadOnlyList<FlowItemStep> GroupsOf(IReadOnlyList<FlowStepRecord> steps, FlowInstanceTree ids)
    {
        var began = FlowItemStep.Beginning(steps.Where(step => !step.Group && step.StartedAt is not null).Select(step => step.Instance), ids);
        return [.. steps.Where(step => step.Group).Select(step => FlowItemStep.Of(step, began.Contains(step.Instance)))];
    }

    /// <summary>
    /// The work items of the steps the engine holds, no step told yet of any agent (<see cref="Names"/>). Read once, as a
    /// session begins; each item made after is taken as it is made (<see cref="Take"/>).
    /// </summary>
    /// <param name="groups">Each group's instance, in the order the run made them.</param>
    /// <param name="ids">The run's instances (<see cref="FlowInstanceTree"/>).</param>
    /// <param name="joining">Told each time two items are found one, the instance that stands for both first.</param>
    internal static FlowItems Among(IReadOnlyList<FlowItemStep> groups, FlowInstanceTree ids, Action<string, string> joining) => new(groups, ids, joining);

    /// <summary>
    /// Takes what the step <paramref name="instance"/> says of the agents it names now, in the place of what it said before:
    /// one step, however many the run holds.
    /// </summary>
    /// <param name="instance">The step's instance.</param>
    /// <param name="agent">The agent it works in; null where it names none.</param>
    /// <param name="made">The agent it makes; null where it makes none.</param>
    /// <param name="makes">Whether it made <paramref name="made"/> as one whose work is folded (<see cref="MakesOne"/>).</param>
    internal void Names(string instance, string? agent, string? made, bool makes)
    {
        ArgumentNullException.ThrowIfNull(instance);
        Work.Step();

        var now = new Naming(_ids.ItemOrNone(instance) ?? OfNone, agent, made, makes && made is not null);

        if (_naming.Remove(instance, out var was) && was != now)
        {
            Count(was, -1);
            was = null;
        }

        if (now is not { Agent: null, Made: null })
        {
            _naming.Add(instance, now);

            if (was is null)
            {
                Count(now, 1);
            }
        }

        _said = _reading;
    }

    /// <summary>Lets go of what the step <paramref name="instance"/>, one the run took back, said of any agent.</summary>
    /// <param name="instance">The step's instance.</param>
    internal void Forgets(string instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        Work.Step();

        if (_naming.Remove(instance, out var was))
        {
            Count(was, -1);
        }

        _said = _reading;
    }

    /// <summary>Whether a step of <paramref name="type"/> that ended as <paramref name="done"/> says made the agent it names as one whose work is folded (<see cref="Made"/>).</summary>
    /// <param name="type">The step's type; null for a group.</param>
    /// <param name="done">Whether it ended done.</param>
    internal static bool MakesOne(string? type, bool done) => done && type == "create-agent";

    /// <summary>Counts what one step says of the agents it names, or takes that count back.</summary>
    private void Count(Naming naming, int by)
    {
        foreach (var agent in new[] { naming.Made, naming.Agent }.OfType<string>().Distinct(StringComparer.Ordinal))
        {
            _reading = _reading with
            {
                ItemsOf = Counted(_reading.ItemsOf, agent, naming.Item),
                AgentsIn = naming.Item.Length > 0 ? Counted(_reading.AgentsIn, naming.Item, agent) : _reading.AgentsIn,
            };
        }

        if (naming is { Makes: true, Made: { } made })
        {
            _reading = _reading with { Made = Held(_reading.Made, made) };
        }

        ImmutableDictionary<string, ImmutableDictionary<string, int>> Counted(ImmutableDictionary<string, ImmutableDictionary<string, int>> among, string key, string said)
            => Held(among.GetValueOrDefault(key) ?? Reading.None, said) is { IsEmpty: false } held ? among.SetItem(key, held) : among.Remove(key);

        ImmutableDictionary<string, int> Held(ImmutableDictionary<string, int> counts, string key)
            => counts.GetValueOrDefault(key) + by is > 0 and var count ? counts.SetItem(key, count) : counts.Remove(key);
    }

    /// <summary>What one step says of the agents it names.</summary>
    /// <param name="Item">The item's own instance it is in; <see cref="OfNone"/> for a step of none.</param>
    /// <param name="Agent">The agent it works in; null where it names none.</param>
    /// <param name="Made">The agent it makes; null where it makes none.</param>
    /// <param name="Makes">Whether it made that one as one whose work is folded.</param>
    private sealed record Naming(string Item, string? Agent, string? Made, bool Makes);

    /// <summary>
    /// Each item this reading found its record said nothing of - whose work item it carries on, or what it may - as an
    /// earlier release's records say none of it, with what the reading settled: <see cref="FlowEarlier.None"/> where its work
    /// item is its own, and otherwise each instance it may carry on. Empty where every record says it.
    /// </summary>
    internal IReadOnlyDictionary<string, FlowEarlier> Settled => _settled;

    /// <summary>
    /// Takes <paramref name="item"/>, an item's own instance the run made after every one taken before it, as its record
    /// settles it (<see cref="FlowStepRecord.CarriesOn"/>, <see cref="FlowStepRecord.MayCarryOn"/>): one step, so reading the
    /// run's work items as the run goes is linear in what it makes, and nothing is read again. One this reading holds
    /// already - an instance a session that takes the run up makes again of its record - is read as that record said it.
    /// </summary>
    /// <param name="item">The item's own instance.</param>
    /// <exception cref="InvalidOperationException">Nothing settled whose work item it carries on: every item is settled before it is made.</exception>
    internal void Take(FlowItemStep item)
    {
        ArgumentNullException.ThrowIfNull(item);
        Work.Step();

        if (_reading.Order.ContainsKey(item.Instance))
        {
            return;
        }

        _reading = _reading with { Order = _reading.Order.Add(item.Instance, _reading.Order.Count) };

        if (!JoinAsRecorded(item))
        {
            throw new InvalidOperationException($"'{_ids.Said(item.Instance)}' was made with nothing settled of whose work item it carries on, and an item is read only as its record settles it.");
        }

        _said = _reading;
    }

    /// <summary>
    /// What the run says now, whole, as one reading nothing told later changes: asked for on any thread, in one look however
    /// long the run - of such a reading too, for whoever was handed one and did what takes time since.
    /// </summary>
    public FlowItems Now() => new(_told ?? this);

    /// <summary>The run's instances these items are read over (<see cref="FlowInstanceTree"/>), which a reader of the run's other records asks of the instances they name.</summary>
    public FlowInstanceTree Ids => _ids;

    /// <summary>The work item <paramref name="instance"/> is a step of, by the instance that first carried it; null for a step of none.</summary>
    /// <param name="instance">The step's instance, or an item's own.</param>
    public string? ItemOf(string instance)
        => _ids.ItemOrNone(instance) is { } item ? Carried(item).First : null;

    /// <summary>
    /// What <paramref name="instance"/> is known to be a step of, which is all that stands for what one item did and
    /// nothing else: its work item, or the instance that carries it where that item may be more than one; a step of no
    /// item is a step of itself.
    /// </summary>
    /// <param name="instance">The step's instance, or an item's own.</param>
    public string KnownItemOf(string instance)
        => OwnerNamed(instance) ?? CarrierOf(_ids, instance);

    /// <summary>The item's own instance <paramref name="instance"/> stands in, which carries its work item; itself for a step of none.</summary>
    /// <param name="ids">The run's instances.</param>
    /// <param name="instance">The step's instance, or an item's own.</param>
    internal static string CarrierOf(FlowInstanceTree ids, string instance)
    {
        ArgumentNullException.ThrowIfNull(ids);
        return ids.ItemOrNone(instance) ?? instance;
    }

    /// <summary>
    /// Each item's own instance that carries the work item <paramref name="instance"/> is a step of, which first carried it
    /// among them - <paramref name="instance"/> alone for a step of none: those whose steps' item (<see cref="ItemOf"/>) is its
    /// own, and where <paramref name="known"/> asks for what it is known to be of, those whose steps are known to be of it
    /// (<see cref="KnownItemOf"/>). What the run's records keep by the instance a step stands in is found by each of them
    /// (<see cref="CarrierOf"/>), however many other items the run has. A set, in the order the items' joins left it - the
    /// fewer added to the more, so a reading of the run's records and the engine's own steps may list it in two orders: no
    /// caller reads the order.
    /// </summary>
    /// <param name="instance">The step's instance, or an item's own.</param>
    /// <param name="known">Whether only what is known to be of it counts: none but its own instance where that item may be more than one.</param>
    public IReadOnlyList<string> CarriersOf(string instance, bool known = false)
    {
        if (_ids.ItemOrNone(instance) is not { } item)
        {
            return [instance];
        }

        var carried = Carried(item);
        return known && carried.Untold ? [item] : carried.By;
    }

    /// <summary>
    /// Whose the work of <paramref name="agent"/> is: the one item every step that made it or worked in it is of. Null
    /// where they are of several items, where one is of none, where no step did, and where that item may be more than one:
    /// whose its change is cannot be told.
    /// </summary>
    /// <param name="agent">The agent.</param>
    public string? OwnerOf(string agent)
        => _reading.ItemsOf.TryGetValue(agent, out var items) && !items.ContainsKey(OfNone) && items.Keys.Select(item => Carried(item).First).Distinct(StringComparer.Ordinal).Take(2).ToList() is [var owner]
            ? OwnerNamed(owner)
            : null;

    /// <summary>
    /// The item a record of a change says it is of, whichever instance carried it then; null where that may be more than
    /// one, as <see cref="OwnerOf"/> says.
    /// </summary>
    /// <param name="instance">The item's instance, as the record names it.</param>
    public string? OwnerNamed(string instance)
        => _ids.ItemOrNone(instance) is { } item && Carried(item) is { Untold: false } carried ? carried.First : null;

    /// <summary>Each work item a step of which made <paramref name="agent"/> or worked in it, as <see cref="ItemOf"/> names it, in the order the run made them.</summary>
    /// <param name="agent">The agent.</param>
    public IReadOnlyList<string> Working(string agent)
        => _reading.ItemsOf.TryGetValue(agent, out var items)
            ?
            [
                .. items.Keys.Where(item => item.Length > 0)
                    .Select(item => Carried(item).First)
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(item => _reading.Order.GetValueOrDefault(item, int.MaxValue))
                    .ThenBy(item => item, StringComparer.Ordinal),
            ]
            : [];

    /// <summary>
    /// Whether a step made <paramref name="agent"/> as one whose work is folded: never where it was only given its name, nor
    /// where a <c>reason</c> step made it for itself, for that one only reads.
    /// </summary>
    /// <param name="agent">The agent.</param>
    public bool Made(string agent) => _reading.Made.ContainsKey(agent);

    /// <summary>Each agent a step of <paramref name="item"/> made or worked in, by name.</summary>
    /// <param name="item">The item, as <see cref="ItemOf"/> names it.</param>
    public IReadOnlyList<string> AgentsOf(string item)
        => [.. CarriersOf(item).SelectMany(carrier => (_reading.AgentsIn.GetValueOrDefault(carrier) ?? Reading.None).Keys).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>
    /// Joins each of <paramref name="items"/>, in the order the run made them, to those it is one item with: as its record
    /// settles it, and - for one an earlier release recorded, which settles none - as that release's records read, what that
    /// settles kept (<see cref="Settled"/>).
    /// </summary>
    private void Join(IReadOnlyDictionary<string, FlowItemStep> groups, IReadOnlyList<FlowItemStep> items)
    {
        var places = new FlowPlaces(_ids, groups.GetValueOrDefault);
        var byName = items.Any(item => item is { CarriesOn: null, MayCarryOn: null, PieceOf: not null });
        var named = new Dictionary<(string Group, string Name), string>();
        var anyOf = new Dictionary<IReadOnlyList<string>, FlowEarlier>(ReferenceEqualityComparer.Instance);
        var pieces = new Dictionary<string, string>(StringComparer.Ordinal);

        // What an earlier release's item given a piece of a plan update may carry on is also the one that piece may be of.
        void Carries(string item, FlowEarlier earlier)
        {
            var carried = pieces.TryGetValue(item, out var piece) ? new FlowEarlier(told: false, alone: false, recorded: false, () => [piece, .. earlier.Ids]) : earlier;
            places.Carries(item, carried);
            _settled[item] = carried;
        }

        // In the order the run made them, an item is decided after the one it is in, for it may carry on only what is in
        // what that one carries on, and after whatever carried it before.
        foreach (var opened in items.GroupBy(item => _ids.LoopOf(item.Instance)!, StringComparer.Ordinal))
        {
            var earlier = places.ItemsBefore(opened.Key);
            var recorded = earlier != FlowEarlier.None && earlier.Recorded;
            var unsaid = new List<FlowItemStep>();

            foreach (var item in opened)
            {
                Work.Step();
                var name = byName ? FlowWorkItems.KeyOf(_ids.PathOf(item.Instance), FlowWorkItems.NameOf(item.Value())) : null;

                if (JoinAsRecorded(item))
                {
                }
                else if (recorded || item.PieceOf is null)
                {
                    // Its work item is its own, unless what is read below says what it may carry on.
                    _settled[item.Instance] = FlowEarlier.None;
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
                        Untell(item.Instance);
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
                    Untell(instance);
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
                    Untell(instance);
                    Carries(instance, all);
                }
                else
                {
                    Carries(instance, FlowEarlier.None);
                }
            }
        }
    }

    /// <summary>
    /// Joins <paramref name="item"/> as its record settles it: to the one whose work item it carries on, or to each it may
    /// carry on, read as one item whose changes nobody is known to have made. Whether its record settles it.
    /// </summary>
    private bool JoinAsRecorded(FlowItemStep item)
    {
        if (item.CarriesOn is { } before)
        {
            Join(item.Instance, before);
            return true;
        }

        if (item.MayCarryOn is not { } may)
        {
            return false;
        }

        foreach (var one in may)
        {
            Join(item.Instance, one);
        }

        Untell(item.Instance);
        return true;
    }

    /// <summary>Whether <paramref name="step"/> is an item's own instance.</summary>
    private bool IsItem(FlowItemStep step) => _ids.ItemOrNone(step.Instance) == step.Instance;

    /// <summary>Whether an earlier release's record says <paramref name="visit"/> took another's place: it is the first of its name, inside one that did, or the one before it was left or retried.</summary>
    private bool TookAPlace(IReadOnlyDictionary<string, FlowItemStep> groups, string visit)
        => _ids.MemberOf(visit) is var (_, name, number)
            && (number == 1 || groups.GetValueOrDefault(_ids.OfVisit(_ids.SiblingOf(visit, name), number - 1)) is { Left: true });

    /// <summary>Makes two instances of one item.</summary>
    private void Join(string instance, string other)
    {
        var (one, two) = (Carried(instance), Carried(other));

        if (one.First == two.First)
        {
            return;
        }

        // The one the run made first stands for both; one no record is of stands for none but itself. Where either may be
        // more than one item, both may.
        var (first, joined) = PlaceOf(one) <= PlaceOf(two) ? (one, two) : (two, one);
        var (more, fewer) = one.By.Count >= two.By.Count ? (one, two) : (two, one);

        Hold(first with { By = more.By.AddRange(fewer.By), Untold = one.Untold || two.Untold }, KeyOf(more), [.. Work.Each(fewer.By)], without: KeyOf(fewer));
        _joining?.Invoke(first.First, joined.First);

        int PlaceOf(Carriers item) => _reading.Order.GetValueOrDefault(item.First, int.MaxValue);
    }

    /// <summary>Says of the item <paramref name="item"/> is an instance of that it may be more than one: kept so as items join.</summary>
    private void Untell(string item)
    {
        var carried = Carried(item);
        Hold(carried with { Untold = true }, KeyOf(carried), [], without: null);
    }

    /// <summary>
    /// Holds <paramref name="item"/> under <paramref name="key"/>, which those <paramref name="joining"/> it are found by from
    /// now on, as those it held before are: so however many items are found one, one after another, each instance is put under
    /// another key but a few times, for it is the fewer that are.
    /// </summary>
    private void Hold(Carriers item, string key, IReadOnlyList<string> joining, string? without)
        => _reading = _reading with
        {
            KeyOf = _reading.KeyOf.SetItem(key, key).SetItems(joining.Select(one => KeyValuePair.Create(one, key))),
            Carried = (without is null ? _reading.Carried : _reading.Carried.Remove(without)).SetItem(key, item),
        };

    /// <summary>What <paramref name="item"/> is held under, an instance that carries it: itself, where it is held under none yet.</summary>
    private string KeyOf(Carriers item) => _reading.KeyOf.GetValueOrDefault(item.First, item.First);

    /// <summary>The item <paramref name="item"/>, an item's own instance, is an instance of: one look, however many carry it.</summary>
    private Carriers Carried(string item)
        => _reading.KeyOf.TryGetValue(item, out var key) ? _reading.Carried[key] : new Carriers(item, [item], Untold: false);

    /// <summary>One work item, by the instances that carry it.</summary>
    /// <param name="First">The instance that first carried it, which stands for it.</param>
    /// <param name="By">Every instance that carries it.</param>
    /// <param name="Untold">Whether it may be more than one.</param>
    private sealed record Carriers(string First, ImmutableList<string> By, bool Untold);

    /// <summary>All that is told, by value, so one reading of it stands while more is told.</summary>
    /// <param name="Order">For each item's own instance: where the run made it among them, from 0.</param>
    /// <param name="KeyOf">For each instance joined to another, or told to be of an item that may be more than one: what its item is held under.</param>
    /// <param name="Carried">Each of those items.</param>
    /// <param name="ItemsOf">For each agent the run's steps made or worked in: each item's own instance those steps stand in, <see cref="OfNone"/> for those of none, with how many say it.</param>
    /// <param name="AgentsIn">For each item's own instance: each agent the steps that stand in it made or worked in, with how many say it.</param>
    /// <param name="Made">Each agent a <c>create-agent</c> step made and ended done, with how many say it.</param>
    private sealed record Reading(
        ImmutableDictionary<string, int> Order,
        ImmutableDictionary<string, string> KeyOf,
        ImmutableDictionary<string, Carriers> Carried,
        ImmutableDictionary<string, ImmutableDictionary<string, int>> ItemsOf,
        ImmutableDictionary<string, ImmutableDictionary<string, int>> AgentsIn,
        ImmutableDictionary<string, int> Made)
    {
        /// <summary>Nothing said by anyone.</summary>
        public static readonly ImmutableDictionary<string, int> None = ImmutableDictionary.Create<string, int>(StringComparer.Ordinal);

        /// <summary>A run of no item, whose steps name no agent.</summary>
        public static readonly Reading Nothing = new(
            None,
            ImmutableDictionary.Create<string, string>(StringComparer.Ordinal),
            ImmutableDictionary.Create<string, Carriers>(StringComparer.Ordinal),
            ImmutableDictionary.Create<string, ImmutableDictionary<string, int>>(StringComparer.Ordinal),
            ImmutableDictionary.Create<string, ImmutableDictionary<string, int>>(StringComparer.Ordinal),
            None);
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

    /// <summary><see cref="FlowStepRecord.MayCarryOn"/>.</summary>
    public IReadOnlyList<string>? MayCarryOn { get; init; }

    /// <summary><see cref="FlowStepRecord.MayCarryOnAlone"/>.</summary>
    public bool MayCarryOnAlone { get; init; }

    /// <summary><see cref="FlowStepRecord.InPlaceOf"/>.</summary>
    public string? InPlaceOf { get; init; }

    /// <summary><see cref="FlowStepRecord.RaisedBy"/>.</summary>
    public string? RaisedBy { get; init; }

    /// <summary><see cref="FlowStepRecord.RaisedByAttempt"/>.</summary>
    public int? RaisedByAttempt { get; init; }

    /// <summary>
    /// Whether it ended failed: what an earlier release's raise, which says no attempt, is read by
    /// (<see cref="FlowPlaces.RaisedBefore"/>) - in the engine as in the run's record, for a session that takes such a run
    /// up holds its visits as that release recorded them.
    /// </summary>
    public bool Failed { get; private init; }

    /// <summary>
    /// Whether a redirect left it, or its next visit is owed in its place - a retry the schedule opens, or one of the
    /// recovery's that waits (<see cref="FlowStepRecord.LeftBy"/>, <see cref="FlowStepRecord.Retried"/>): what an earlier release's visit, which says no place, is read by
    /// (<see cref="FlowItems.TookAPlace"/>) - in the engine as in the run's record.
    /// </summary>
    public bool Left { get; private init; }

    /// <summary>Whether it is an item's own instance a step of which began, at any depth.</summary>
    public bool Began { get; init; }

    /// <summary>One group's instance as its record says it.</summary>
    /// <param name="step">Its record.</param>
    /// <param name="began">Whether it is an item's own a step of which began (<see cref="Beginning"/>).</param>
    public static FlowItemStep Of(FlowStepRecord step, bool began)
        => Of(step.Instance, step.State == nameof(FlowInstanceState.Failed), step.LeftBy, step.Retried == true) with
        {
            Value = () => step.Item,
            PieceOf = step.PieceOf,
            AgainOf = step.AgainOf,
            CarriesOn = step.CarriesOn,
            MayCarryOn = step.MayCarryOn,
            MayCarryOnAlone = step.MayCarryOnAlone == true,
            InPlaceOf = step.InPlaceOf,
            RaisedBy = step.RaisedBy,
            RaisedByAttempt = step.RaisedByAttempt,
            Began = began,
        };

    /// <summary>
    /// One group's instance as the engine holds it: read as its record reads it (<see cref="Of(FlowStepRecord, bool)"/>), so
    /// the engine and every reader of the run's records tell the same work items - a visit an earlier release recorded, which
    /// a session holds as that release wrote it, among them.
    /// </summary>
    /// <param name="group">The group's instance.</param>
    public static FlowItemStep Of(FlowInstance group)
    {
        ArgumentNullException.ThrowIfNull(group);

        return Of(group.Id, group.State == FlowInstanceState.Failed, group.LeftBy, group.Retried) with
        {
            Value = group.Item.ToNode,
            PieceOf = group.ScopeOf?.PieceOf,
            AgainOf = group.ScopeOf?.AgainOf?.Id,
            CarriesOn = group.ScopeOf?.CarriesOn?.Id,
            MayCarryOn = group.ScopeOf?.MayCarryOn,
            MayCarryOnAlone = group.ScopeOf?.MayCarryOnAlone == true,
            InPlaceOf = group.InPlaceOf,
            RaisedBy = group.RaisedBy?.Id,
            RaisedByAttempt = group.RaisedByAttempt == 0 ? null : group.RaisedByAttempt,
            Began = group.ScopeOf?.Began == true,
        };
    }

    /// <summary>
    /// One group's instance with how it ended as either reading gives it: the one place that says what a failed visit and
    /// a visit left or retried are.
    /// </summary>
    /// <param name="instance">Its id.</param>
    /// <param name="failed">Whether it ended failed.</param>
    /// <param name="leftBy">The redirect that left it, by its instance; null where none did.</param>
    /// <param name="retried">Whether a retry the schedule opens runs it again.</param>
    private static FlowItemStep Of(string instance, bool failed, string? leftBy, bool retried) => new(instance)
    {
        Failed = failed,
        Left = leftBy is not null || retried,
    };

    /// <summary>Each item a step of <paramref name="begun"/> is in, at any depth.</summary>
    /// <param name="begun">Each step that began, by its instance.</param>
    /// <param name="ids">The run's instances.</param>
    public static IReadOnlySet<string> Beginning(IEnumerable<string> begun, FlowInstanceTree ids)
    {
        var items = new HashSet<string>(StringComparer.Ordinal);

        foreach (var step in begun)
        {
            // Up from the innermost item, to the first that is known to have begun already.
            for (var item = ids.ItemOrNone(step); item is not null && items.Add(item); item = ids.MemberOf(item).Scope is { Length: > 0 } around ? ids.ItemOrNone(around) : null)
            {
            }
        }

        return items;
    }
}
