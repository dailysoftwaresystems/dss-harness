using System.Text.Json.Nodes;
using DssHarness.Core.Json;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// Which earlier instances of a run an instance of it was opened in the place of: none, the ones it was, or every one it
/// may have been.
/// </summary>
/// <param name="told">Whether it was opened in the place of these, rather than of any of them.</param>
/// <param name="alone">Whether no other may have been: always where it is told.</param>
/// <param name="recorded">Whether the engine said whose place was taken as it was: an earlier release never did.</param>
/// <param name="ids">The instances, found once they are asked for: there may be many, and the engine needs none that are not told.</param>
internal sealed class FlowEarlier(bool told, bool alone, bool recorded, Func<IReadOnlyList<string>> ids)
{
    private IReadOnlyList<string>? _ids;

    /// <summary>No instance: it was opened in no other's place.</summary>
    public static FlowEarlier None { get; } = new(told: true, alone: true, recorded: true, () => []);

    /// <summary>Whether the instance was opened in the place of <see cref="Ids"/>, rather than of any of them.</summary>
    public bool Told => told;

    /// <summary>Whether no other instance may have been opened in their place.</summary>
    public bool Alone => alone;

    /// <summary>Whether the engine said whose place was taken as it was, rather than that being read into an earlier release's record.</summary>
    public bool Recorded => recorded;

    /// <summary>The earlier instances, each once.</summary>
    public IReadOnlyList<string> Ids => _ids ??= ids();

    /// <summary>What was found of these instances' own members, by name (<see cref="FlowPlaces"/>): found once for all that share them.</summary>
    internal Dictionary<string, FlowEarlier> Members { get; } = new(StringComparer.Ordinal);

    /// <summary>What was found of the items or the rounds these instances opened (<see cref="FlowPlaces"/>): found once for all that share them.</summary>
    internal FlowEarlier? Opened { get; set; }

    /// <summary>The work items these instances are, as those opened in their place are told from them: read once for all that share them.</summary>
    internal FlowEarlierItems? Items { get; set; }
}

/// <summary>
/// Which earlier instances of a run each one was opened in the place of: the one place that decides it, for the engine as
/// it opens a group and for whatever reads the run's record of its steps (<see cref="FlowItems"/>). A group's visit says
/// whose place it took (<see cref="FlowStepRecord.InPlaceOf"/>), and what is opened inside an instance takes the place of
/// what its own name opened inside the one whose place that instance took - or, where nothing was opened there, inside the
/// one whose place that one took.
/// </summary>
/// <remarks>
/// A handler or a recovery raised anew is new work, whatever it was raised in, and so is a round a plan update adds. Only
/// their number tells the rounds of a <c>repeat</c> apart, so a round of one that begins again may be any round it made
/// before. An earlier release never said whose place a visit took: there, a visit after the first may have taken that of
/// the one before it - of those one ending raised, where an ending raised it.
/// </remarks>
/// <param name="ids">The run's instances, which say each visit's, round's and item's place (<see cref="FlowInstanceTree"/>).</param>
/// <param name="find">Each instance the run made, by its id; null for one it did not.</param>
internal sealed class FlowPlaces(FlowInstanceTree ids, Func<string, FlowItemStep?> find)
{
    private readonly Dictionary<string, FlowEarlier> _visits = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FlowEarlier> _rounds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FlowEarlier> _items = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Id, bool Told, bool Alone, bool Recorded), FlowEarlier> _single = [];
    private readonly Dictionary<string, Dictionary<string, string>> _raisedBefore = new(StringComparer.Ordinal);

    /// <summary>The visits whose place <paramref name="visit"/>, a group's own instance, took.</summary>
    /// <param name="visit">The visit, by its id.</param>
    public FlowEarlier VisitsBefore(string visit)
        => _visits.TryGetValue(visit, out var found) ? found : _visits[visit] = VisitsFoundBefore(visit);

    /// <summary>
    /// The items whose work those <paramref name="visit"/>, a <c>forEach</c>'s own instance, opens may carry on: those of
    /// each visit whose place it took, or of the one before where one opened none.
    /// </summary>
    /// <param name="visit">The visit, by its id.</param>
    public FlowEarlier ItemsBefore(string visit)
    {
        var before = VisitsBefore(visit);

        return before == FlowEarlier.None ? before : before.Opened ??= Opened(before, ItemsOf, VisitsBefore);
    }

    /// <summary>Says which instances' work item <paramref name="item"/> carries on, or may, where its own record does not say whose.</summary>
    /// <param name="item">The item's instance.</param>
    /// <param name="earlier">Those instances.</param>
    public void Carries(string item, FlowEarlier earlier) => _items[item] = earlier;

    /// <summary><paramref name="id"/> alone, as the instance whose place another took, or may have.</summary>
    /// <param name="id">The instance.</param>
    /// <param name="told">Whether the other did.</param>
    /// <param name="alone">Whether no other may have.</param>
    /// <param name="recorded">Whether the engine said so as it did.</param>
    public FlowEarlier One(string id, bool told, bool alone, bool recorded)
        => _single.TryGetValue((id, told, alone, recorded), out var found)
            ? found
            : _single[(id, told, alone, recorded)] = new FlowEarlier(told, alone, recorded, () => [id]);

    private FlowEarlier VisitsFoundBefore(string visit)
    {
        var step = find(visit);

        if (step?.InPlaceOf is { } place)
        {
            return place == visit ? FlowEarlier.None : One(place, told: true, alone: true, recorded: true);
        }

        var (scope, name, number) = ids.MemberOf(visit);

        if (number > 1)
        {
            var before = step?.RaisedBy is null ? ids.OfVisit(ids.SiblingOf(visit, name), number - 1) : RaisedBefore(visit, name);

            return before is null ? FlowEarlier.None : One(before, told: false, alone: true, recorded: false);
        }

        if (step?.RaisedBy is not null || scope.Length == 0)
        {
            return FlowEarlier.None;
        }

        var scopes = ScopesBefore(scope);

        return scopes == FlowEarlier.None ? scopes
            : scopes.Members.TryGetValue(name, out var found) ? found
            : scopes.Members[name] = Opened(scopes, within => StandingVisitsOf(ids.Member(within, name, 1)), ScopesBefore);
    }

    /// <summary>The instances whose place <paramref name="scope"/> took: a block's visit, an item or a round, each by its own instance.</summary>
    private FlowEarlier ScopesBefore(string scope)
    {
        if (ids.LoopOf(scope) is not { } loop)
        {
            return VisitsBefore(scope);
        }

        if (ids.IterationOf(scope) is not null)
        {
            return _rounds.TryGetValue(loop, out var rounds) ? rounds : _rounds[loop] = RoundsBefore(loop);
        }

        var item = find(scope);

        if (item?.CarriesOn is { } carried)
        {
            return carried == scope ? FlowEarlier.None : One(carried, told: true, alone: true, recorded: true);
        }

        return _items.TryGetValue(scope, out var found) ? found
            : _items[scope] = item?.MayCarryOn is { } may ? new FlowEarlier(told: false, item.MayCarryOnAlone, recorded: true, () => may)
            : MayCarryOn(scope, loop);
    }

    /// <summary>
    /// What <paramref name="item"/> may carry on, where neither its record nor a reader of them all (<see cref="Carries"/>)
    /// says - an earlier release's record, which says none of it: nothing, where its visit took no other's place and no
    /// plan update's piece is its own, and otherwise what is not told.
    /// </summary>
    private FlowEarlier MayCarryOn(string item, string loop)
    {
        var before = VisitsBefore(loop);

        return before == FlowEarlier.None && find(item)?.PieceOf is null ? before : new FlowEarlier(told: false, alone: false, before.Recorded, () => []);
    }

    /// <summary>Every round of the visits whose place <paramref name="loop"/>, a <c>repeat</c>'s own instance, took: each of its own may be any of them.</summary>
    private FlowEarlier RoundsBefore(string loop)
    {
        var before = VisitsBefore(loop);

        return before == FlowEarlier.None ? before : new FlowEarlier(told: false, alone: false, before.Recorded, () => Opened(before, RoundsOf, VisitsBefore).Ids);
    }

    /// <summary>
    /// What each of <paramref name="earlier"/> opened - or, where one opened nothing, each instance whose place it took -
    /// told where every step of the way was. What is not told is found once it is asked for.
    /// </summary>
    private static FlowEarlier Opened(FlowEarlier earlier, Func<string, IReadOnlyList<string>> opens, Func<string, FlowEarlier> before)
    {
        // Null where something on the way is not told, and only what is was asked for.
        IReadOnlyList<string>? Found(bool toldAlone)
        {
            var found = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var next = new Queue<string>(earlier.Ids);

            while (next.TryDequeue(out var at))
            {
                if (!seen.Add(at))
                {
                    continue;
                }

                if (opens(at) is { Count: > 0 } opened)
                {
                    found.AddRange(opened);
                    continue;
                }

                var further = before(at);

                if (toldAlone && !further.Told)
                {
                    return null;
                }

                foreach (var one in further.Ids)
                {
                    next.Enqueue(one);
                }
            }

            return found;
        }

        return earlier.Told && Found(toldAlone: true) is { } told
            ? told.Count == 0 ? FlowEarlier.None : new FlowEarlier(told: true, alone: true, earlier.Recorded, () => told)
            : new FlowEarlier(told: false, earlier.Alone, earlier.Recorded, () => Found(toldAlone: false)!);
    }

    /// <summary>The items <paramref name="visit"/>, a <c>forEach</c>'s own instance, opened.</summary>
    private List<string> ItemsOf(string visit) => Numbered(0, number => ids.ItemAt(visit, number));

    /// <summary>The rounds <paramref name="visit"/>, a <c>repeat</c>'s own instance, opened.</summary>
    private List<string> RoundsOf(string visit) => Numbered(1, number => ids.IterationAt(visit, number));

    /// <summary>The visits of the member whose first is <paramref name="first"/> whose place no other took.</summary>
    private List<string> StandingVisitsOf(string first)
    {
        var visits = VisitsOf(first);
        var taken = visits.Where(visit => visit.InPlaceOf != visit.Instance).Select(visit => visit.InPlaceOf).ToHashSet(StringComparer.Ordinal);

        return [.. visits.Select(visit => visit.Instance).Where(visit => !taken.Contains(visit))];
    }

    /// <summary>Each visit of the member whose first is <paramref name="first"/>.</summary>
    private IReadOnlyList<FlowItemStep> VisitsOf(string first)
        => [.. Numbered(1, number => ids.OfVisit(first, number)).Select(id => find(id)!)];

    /// <summary>Each instance the run made of those <paramref name="id"/> names from number <paramref name="from"/> on, which it numbers without a gap.</summary>
    private List<string> Numbered(int from, Func<int, string> id)
    {
        var found = new List<string>();

        for (var number = from; find(id(number)) is not null; number++)
        {
            found.Add(id(number));
        }

        return found;
    }

    /// <summary>
    /// The newest visit before <paramref name="visit"/> that the same ending raised, as an earlier release's records say
    /// it; null where none was. Where either names no attempt, only one that failed was raised again for its ending.
    /// </summary>
    private string? RaisedBefore(string visit, string name)
    {
        var first = ids.SiblingOf(visit, name);

        if (!_raisedBefore.TryGetValue(first, out var found))
        {
            found = _raisedBefore[first] = new Dictionary<string, string>(StringComparer.Ordinal);
            var newest = new Dictionary<string, FlowItemStep>(StringComparer.Ordinal);

            foreach (var step in VisitsOf(first).Where(step => step.RaisedBy is not null))
            {
                if (newest.TryGetValue(step.RaisedBy!, out var before)
                    && (before.RaisedByAttempt is { } earlier && step.RaisedByAttempt is { } later ? earlier == later : before.Failed))
                {
                    found.Add(step.Instance, before.Instance);
                }

                newest[step.RaisedBy!] = step;
            }
        }

        return found.GetValueOrDefault(visit);
    }
}

/// <summary>The work items some earlier instances are, as the items opened in their place are told from them.</summary>
/// <remarks>
/// They are told by their whole value alone, and never by their name or their place in the list: a list made again may
/// name two items alike, or hold them in another order. Where one earlier item and one opened anew are the only two of a
/// value, they are one item; and one opened anew that is none of those may be any earlier item no other is known to carry
/// on, or is its own where none of these began any work.
/// </remarks>
internal sealed class FlowEarlierItems
{
    /// <summary>For each earlier instance: its work item, by the first of these instances that carries it, or by the one from before them all that it does.</summary>
    private readonly Dictionary<string, string> _itemOf = new(StringComparer.Ordinal);

    /// <summary>The newest of these instances of each work item.</summary>
    private readonly Dictionary<string, string> _newest = new(StringComparer.Ordinal);

    /// <summary>The work items of each value.</summary>
    private readonly ILookup<JsonNode?, string> _byValue;

    /// <summary>Each work item a step of which began, in order.</summary>
    private readonly List<string> _began = [];

    /// <summary>The newest instance of each of these work items that began any work.</summary>
    private readonly IReadOnlyList<string> _any;

    /// <summary>Reads the work items <paramref name="earlier"/> are.</summary>
    /// <param name="earlier">The instances, each after those it carries on.</param>
    public FlowEarlierItems(IReadOnlyList<FlowItemStep> earlier)
    {
        var began = new HashSet<string>(StringComparer.Ordinal);

        foreach (var step in earlier)
        {
            var item = step.CarriesOn is { } before ? _itemOf.GetValueOrDefault(before, before) : step.Instance;
            _itemOf[step.Instance] = item;
            _newest[item] = step.Instance;

            if (step.Began && began.Add(item))
            {
                _began.Add(item);
            }
        }

        _byValue = earlier
            .GroupBy(step => _itemOf[step.Instance], StringComparer.Ordinal)
            .SelectMany(item => item.Select(step => step.Value()).Distinct(JsonWalk.BySaid).Select(value => (Value: value, Item: item.Key)))
            .ToLookup(said => said.Value, said => said.Item, JsonWalk.BySaid);
        _any = [.. _began.Select(item => _newest[item])];
    }

    /// <summary>
    /// What each of <paramref name="opened"/>, items opened together in the place of these, carries on: by its instance,
    /// the newest instance of the one earlier item it is, or every instance it may carry on - none where it is its own.
    /// </summary>
    /// <param name="opened">The items whose records do not say it, in order.</param>
    /// <param name="carried">What each item opened with them carries on, as its record says.</param>
    /// <param name="alone">
    /// Whether these took the earlier ones' place alone, so one that carries an item on leaves it to no other; otherwise
    /// others may have, and each may be any of them.
    /// </param>
    public IReadOnlyDictionary<string, (string? One, IReadOnlyList<string> Any)> CarriedBy(IReadOnlyList<FlowItemStep> opened, IEnumerable<string> carried, bool alone)
    {
        var taken = alone ? carried.Select(one => _itemOf.GetValueOrDefault(one, one)).ToHashSet(StringComparer.Ordinal) : [];
        var values = opened
            .GroupBy(step => step.Value(), JsonWalk.BySaid)
            .Select(alike => (Opened: alike.ToList(), Earlier: _byValue[alike.Key].Where(item => !taken.Contains(item)).ToList()))
            .ToList();
        var claims = values.SelectMany(value => value.Earlier).CountBy(item => item, StringComparer.Ordinal).ToDictionary(StringComparer.Ordinal);
        var found = new Dictionary<string, (string? One, IReadOnlyList<string> Any)>(StringComparer.Ordinal);
        var left = new List<string>();

        foreach (var value in values)
        {
            if (value is { Opened: [var only], Earlier: [var item] } && claims[item] == 1)
            {
                found.Add(only.Instance, (_newest[item], []));
                taken.Add(item);
            }
            else
            {
                left.AddRange(value.Opened.Select(step => step.Instance));
            }
        }

        IReadOnlyList<string> any = alone ? [.. _began.Where(item => !taken.Contains(item)).Select(item => _newest[item])] : _any;

        foreach (var instance in left)
        {
            found.Add(instance, (null, any));
        }

        return found;
    }
}
