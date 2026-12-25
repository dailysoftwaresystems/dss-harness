using System.Collections.Immutable;
using System.Text.Json.Nodes;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// Which work items each issue being fixed holds, kept both ways, so neither side is asked of every one of the other: each
/// hold (<see cref="FlowIssueHold"/>) by its key, and each item by itself, are filed by the names every path each holds or
/// owns begins with (<see cref="Repository.GlobPattern.Literal"/>), a directory at a time, case folded as a hold compares paths, and
/// by the ids a hold is named by and an item needs (<see cref="FlowWorkItems.NeedsOf"/>). A hold put finds the items it may
/// meet - those filed above its paths, at them and beneath them, and those that name it - and the hold's own rule decides
/// which it meets (<see cref="FlowIssueHold.Meeting"/>, <see cref="FlowIssueHold.NeededBy"/>); an item put finds the holds
/// the same way, turned round. Two paths whose names differ at one place before either holds a wildcard match no path
/// both, so no hold meets an item it does not find. Each item keeps the holds that meet it: what holds one of its steps
/// is asked of those (<see cref="Of"/>), never of every hold. So a hold put costs the items it may meet and those it met,
/// and an item put the holds it may meet. The ids a group of joins also names one hold by (<see cref="FlowIssueHold.Also"/>)
/// are kept apart, by the group (<see cref="Name"/>), and the hold they name chosen apart (<see cref="NameOn"/>): an id
/// added or taken costs the items that name it, and the hold chosen again the items that name any of the group's, never
/// the group's ids again. An item leaves the index (<see cref="TakeItem"/>) as the run says it may no longer wait - it began,
/// its group instance ended, or the run took it back - and for a moment as it is put again: a hold changed never asks one
/// that left.
/// </summary>
/// <typeparam name="TItem">A work item, by what stands for it in the run.</typeparam>
/// <param name="directories">Whether a path from the root names a directory of the run's start tree, which a hold and an item are read against.</param>
internal sealed class FlowItemHolds<TItem>(Func<string, bool> directories)
    where TItem : class
{
    /// <summary>The items, filed by the names each path they own begins with.</summary>
    private readonly Place<TItem> _itemsAt = new();

    /// <summary>The holds, by key, filed by the names each path they hold begins with.</summary>
    private readonly Place<int> _holdsAt = new();

    /// <summary>The items that name each id among those whose fix they need.</summary>
    private readonly Dictionary<string, HashSet<TItem>> _needing = new(StringComparer.Ordinal);

    /// <summary>The holds, by key, that each id names as its own (<see cref="FlowIssueHold.Issue"/>).</summary>
    private readonly Dictionary<string, HashSet<int>> _named = new(StringComparer.Ordinal);

    /// <summary>Each group of ids that also name one hold (<see cref="Name"/>), by what stands for the group.</summary>
    private readonly Dictionary<object, Others> _groups = [];

    /// <summary>The group each id is one of the others of.</summary>
    private readonly Dictionary<string, Others> _othersNamed = new(StringComparer.Ordinal);

    /// <summary>The group whose ids also name the hold under each key.</summary>
    private readonly Dictionary<int, Others> _othersOn = [];

    /// <summary>Each hold put, by its key.</summary>
    private readonly Dictionary<int, Held> _holds = [];

    /// <summary>Each item put.</summary>
    private readonly Dictionary<TItem, Item> _items = [];

    /// <summary>
    /// Puts <paramref name="hold"/> under <paramref name="key"/> in the place of what stood there, or takes that away where
    /// it is null, and keeps for each item whether the hold meets it.
    /// </summary>
    /// <param name="key">The hold's key.</param>
    /// <param name="hold">The hold; null for none.</param>
    /// <param name="order">Where it stands among the holds: an item's holds are given in this order (<see cref="Of"/>).</param>
    /// <returns>Each item the hold met or meets now, whose steps' words may have turned; none where it says what it said.</returns>
    public IReadOnlyCollection<TItem> Put(int key, FlowIssueHold? hold, long order)
    {
        var turned = new HashSet<TItem>();

        if (hold is not null && _othersOn.TryGetValue(key, out var others))
        {
            hold = hold.NeededAlsoBy(others.Ids);
        }

        if (_holds.Remove(key, out var was))
        {
            if (hold is not null && was.Order == order && was.Hold.SameAs(hold))
            {
                _holds[key] = was;
                return [];
            }

            foreach (var place in was.Places)
            {
                _holdsAt.Take(place, key);
            }

            Take(_named, was.Hold.Issue, key);

            foreach (var item in Work.Each(was.Meets))
            {
                _ = _items[item].Met.Remove(key);
                _ = turned.Add(item);
            }
        }

        if (hold is null)
        {
            return turned;
        }

        var held = new Held(order, [.. hold.Places], []) { Hold = hold };
        _holds[key] = held;
        var found = new HashSet<TItem>();

        foreach (var place in held.Places)
        {
            _itemsAt.Find(place, found);
            _holdsAt.Put(place, key);
        }

        foreach (var item in Work.Each(_needing.GetValueOrDefault(hold.Issue) ?? []))
        {
            _ = found.Add(item);
        }

        Put(_named, hold.Issue, key);

        foreach (var item in Work.Each(_othersOn.GetValueOrDefault(key)?.Needers.Keys ?? Enumerable.Empty<TItem>()))
        {
            _ = found.Add(item);
        }

        foreach (var item in Work.Each(found))
        {
            var entry = _items[item];

            if (hold.Meets(entry.Owned) is { Any: true } met)
            {
                _ = held.Meets.Add(item);
                entry.Met[key] = met;
                _ = turned.Add(item);
            }
        }

        return turned;
    }

    /// <summary>
    /// Puts <paramref name="item"/>, the work item <paramref name="owned"/> says, in the place of what it said before, and
    /// keeps which holds meet it.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="owned">The work item, as its scope holds it; null for one that says nothing.</param>
    /// <returns>Whether a hold met it before or meets it now, so its steps' words may have turned.</returns>
    public bool PutItem(TItem item, JsonNode? owned)
    {
        var met = TakeItem(item);
        var entry = new Item(owned, [.. FlowIssueHold.PlacesOwnedBy(owned, directories)], [.. FlowWorkItems.NeedsOf(owned).Distinct(StringComparer.Ordinal)], []);
        _items[item] = entry;
        var found = new HashSet<int>();

        foreach (var place in entry.Places)
        {
            _holdsAt.Find(place, found);
            _itemsAt.Put(place, item);
        }

        foreach (var id in entry.Needs)
        {
            foreach (var key in Work.Each(_named.GetValueOrDefault(id) ?? []))
            {
                _ = found.Add(key);
            }

            if (_othersNamed.TryGetValue(id, out var others))
            {
                others.Need(item, 1);

                if (others.Key is { } on && _holds.ContainsKey(on))
                {
                    _ = found.Add(on);
                }
            }

            Put(_needing, id, item);
        }

        foreach (var key in Work.Each(found))
        {
            var held = _holds[key];

            if (held.Hold.Meets(entry.Owned) is { Any: true } meeting)
            {
                _ = held.Meets.Add(item);
                entry.Met[key] = meeting;
                met = true;
            }
        }

        return met;
    }

    /// <summary>
    /// Takes <paramref name="item"/> out of the index - as the run says it may no longer wait, or as it is put again
    /// (<see cref="PutItem"/>): no hold is asked of it, nor it of a hold, from here (<see cref="Of"/> answers none) until it
    /// is put.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns>Whether a hold met it, so its steps' words may have turned.</returns>
    public bool TakeItem(TItem item)
    {
        if (!_items.Remove(item, out var was))
        {
            return false;
        }

        foreach (var place in was.Places)
        {
            _itemsAt.Take(place, item);
        }

        foreach (var id in was.Needs)
        {
            Take(_needing, id, item);
            _othersNamed.GetValueOrDefault(id)?.Need(item, -1);
        }

        foreach (var key in Work.Each(was.Met.Keys))
        {
            _ = _holds[key].Meets.Remove(item);
        }

        return was.Met.Count > 0;
    }

    /// <summary>Whether <paramref name="item"/> is among the items put, and not taken out since.</summary>
    /// <param name="item">The item.</param>
    public bool Holds(TItem item) => _items.ContainsKey(item);

    /// <summary>How many items are put and not taken out since: those that may still wait, never every item ever put.</summary>
    public int Count => _items.Count;

    /// <summary>
    /// Has <paramref name="id"/> one of the ids of <paramref name="group"/>, which also name the hold the group is on
    /// (<see cref="NameOn"/>), or no more one of them: the hold is met, as its own rule says (<see cref="FlowIssueHold.NeededBy"/>),
    /// by every item that names one of them. Costs the items that name <paramref name="id"/>, never the group's other ids.
    /// </summary>
    /// <param name="group">What stands for the group: the triage that holds the joins whose ids they are.</param>
    /// <param name="id">The id.</param>
    /// <param name="named">Whether it is one of them from here.</param>
    /// <returns>Each item that names <paramref name="id"/> and is met by the group's hold, before or now.</returns>
    public IReadOnlyCollection<TItem> Name(object group, string id, bool named)
    {
        if (!_groups.TryGetValue(group, out var others))
        {
            if (!named)
            {
                return [];
            }

            _groups[group] = others = new();
        }

        var needing = _needing.GetValueOrDefault(id) ?? [];

        if (named ? others.Ids.Contains(id) : !others.Ids.Contains(id))
        {
            return [];
        }

        Work.Step();
        others.Ids = named ? others.Ids.Add(id) : others.Ids.Remove(id);

        if (named)
        {
            _othersNamed[id] = others;
        }
        else
        {
            _ = _othersNamed.Remove(id);
        }

        foreach (var item in Work.Each(needing))
        {
            others.Need(item, named ? 1 : -1);
        }

        var turned = others.Key is { } key ? Named(key, others.Ids, needing) : [];
        Forget(group, others);
        return turned;
    }

    /// <summary>
    /// Has the ids of <paramref name="group"/> name the hold under <paramref name="key"/> from here, and that under the key
    /// they named before no more; none where <paramref name="key"/> is null. A key another group's ids named is theirs no
    /// more: that group is chosen again too. Costs the items that name any of the group's ids, never the ids themselves.
    /// </summary>
    /// <param name="group">What stands for the group.</param>
    /// <param name="key">The key of the hold its ids name; null for none.</param>
    /// <returns>Each item that names one of the group's ids and was met or is met by either hold.</returns>
    public IReadOnlyCollection<TItem> NameOn(object group, int? key)
    {
        if (!_groups.TryGetValue(group, out var others))
        {
            if (key is null)
            {
                return [];
            }

            _groups[group] = others = new();
        }

        if (others.Key == key)
        {
            return [];
        }

        var turned = new HashSet<TItem>();

        if (others.Key is { } was && _othersOn.TryGetValue(was, out var on) && ReferenceEquals(on, others))
        {
            _ = _othersOn.Remove(was);
            turned.UnionWith(Named(was, FlowIssueHold.NoAlso, others.Needers.Keys));
        }

        others.Key = key;

        if (key is { } now)
        {
            if (_othersOn.TryGetValue(now, out var before) && !ReferenceEquals(before, others))
            {
                // Another group's ids named it: theirs no more, until that group is chosen again.
                before.Key = null;
                turned.UnionWith(Named(now, FlowIssueHold.NoAlso, before.Needers.Keys));
            }

            _othersOn[now] = others;
            turned.UnionWith(Named(now, others.Ids, others.Needers.Keys));
        }

        Forget(group, others);
        return turned;
    }

    /// <summary>The holds that meet <paramref name="item"/>, in their order, each with how it meets it (<see cref="FlowIssueHold.Meets"/>); none for one never put.</summary>
    /// <param name="item">The item.</param>
    public IReadOnlyList<(FlowIssueHold Hold, FlowIssueMeeting Met)> Of(TItem item)
        => _items.TryGetValue(item, out var entry) && entry.Met.Count > 0
            ? [.. Work.Each(entry.Met).Select(met => (Held: _holds[met.Key], Met: met.Value)).OrderBy(held => held.Held.Order).Select(held => (held.Held.Hold, held.Met))]
            : [];

    /// <summary>
    /// Has the hold under <paramref name="key"/>, where one stands, also named by <paramref name="ids"/> in the place of what
    /// named it before, and asks each of <paramref name="items"/> put whether it meets it now.
    /// </summary>
    /// <returns>Each of the items met before or now.</returns>
    private HashSet<TItem> Named(int key, ImmutableSortedSet<string> ids, IEnumerable<TItem> items)
    {
        var turned = new HashSet<TItem>();

        if (!_holds.TryGetValue(key, out var held))
        {
            return turned;
        }

        held.Hold = held.Hold.NeededAlsoBy(ids);

        foreach (var item in Work.Each(items))
        {
            if (!_items.TryGetValue(item, out var entry))
            {
                continue;
            }

            var was = held.Meets.Contains(item);

            if (held.Hold.Meets(entry.Owned) is { Any: true } met)
            {
                _ = held.Meets.Add(item);
                entry.Met[key] = met;
                _ = turned.Add(item);
            }
            else if (was)
            {
                _ = held.Meets.Remove(item);
                _ = entry.Met.Remove(key);
                _ = turned.Add(item);
            }
        }

        return turned;
    }

    /// <summary>Lets go of <paramref name="others"/> once it holds no id and names no hold.</summary>
    private void Forget(object group, Others others)
    {
        if (others.Ids.Count == 0 && others.Key is null)
        {
            _ = _groups.Remove(group);
        }
    }

    /// <summary>Puts <paramref name="value"/> among those kept under <paramref name="key"/>.</summary>
    private static void Put<T>(Dictionary<string, HashSet<T>> sets, string key, T value)
    {
        Work.Step();

        if (!sets.TryGetValue(key, out var set))
        {
            sets[key] = set = [];
        }

        _ = set.Add(value);
    }

    /// <summary>Takes <paramref name="value"/> out of those kept under <paramref name="key"/>.</summary>
    private static void Take<T>(Dictionary<string, HashSet<T>> sets, string key, T value)
    {
        Work.Step();

        if (sets.TryGetValue(key, out var set) && set.Remove(value) && set.Count == 0)
        {
            _ = sets.Remove(key);
        }
    }

    /// <summary>One hold put.</summary>
    /// <param name="Order">Where it stands among the holds.</param>
    /// <param name="Places">The names each path it holds begins with.</param>
    /// <param name="Meets">The items it meets.</param>
    private sealed record Held(long Order, IReadOnlyList<IReadOnlyList<string>> Places, HashSet<TItem> Meets)
    {
        /// <summary>The hold, also named by the ids of the group that names it (<see cref="NameOn"/>).</summary>
        public required FlowIssueHold Hold { get; set; }
    }

    /// <summary>One group of ids that also name one hold.</summary>
    private sealed class Others
    {
        /// <summary>The ids.</summary>
        public ImmutableSortedSet<string> Ids { get; set; } = FlowIssueHold.NoAlso;

        /// <summary>The key of the hold they name; null for none.</summary>
        public int? Key { get; set; }

        /// <summary>Each item put that names any of the ids, with how many of them it names.</summary>
        public Dictionary<TItem, int> Needers { get; } = [];

        /// <summary>Counts <paramref name="item"/> as naming one more of the ids, or one fewer where <paramref name="count"/> is -1.</summary>
        public void Need(TItem item, int count)
        {
            Work.Step();
            var now = Needers.GetValueOrDefault(item) + count;

            if (now > 0)
            {
                Needers[item] = now;
            }
            else
            {
                _ = Needers.Remove(item);
            }
        }
    }

    /// <summary>One item put.</summary>
    /// <param name="Owned">The work item, as its scope holds it.</param>
    /// <param name="Places">The names each path it owns begins with.</param>
    /// <param name="Needs">The ids of the issues whose fix it needs.</param>
    /// <param name="Met">The keys of the holds that meet it, each with how it does.</param>
    private sealed record Item(JsonNode? Owned, IReadOnlyList<IReadOnlyList<string>> Places, IReadOnlyList<string> Needs, Dictionary<int, FlowIssueMeeting> Met);

    /// <summary>
    /// One directory of the tree as the index files things by: what is filed with its names ending here, and the
    /// directories beneath it, by name, case folded.
    /// </summary>
    /// <typeparam name="T">What is filed.</typeparam>
    private sealed class Place<T>
    {
        private Dictionary<string, Place<T>>? _beneath;
        private HashSet<T>? _here;

        /// <summary>Files <paramref name="value"/> at the place <paramref name="names"/> name, from this one.</summary>
        public void Put(IReadOnlyList<string> names, T value)
        {
            var at = this;

            foreach (var name in names)
            {
                Work.Step();
                at._beneath ??= new(StringComparer.OrdinalIgnoreCase);

                if (!at._beneath.TryGetValue(name, out var next))
                {
                    at._beneath[name] = next = new();
                }

                at = next;
            }

            at._here ??= [];
            _ = at._here.Add(value);
        }

        /// <summary>
        /// Takes <paramref name="value"/> from the place <paramref name="names"/> name, from this one, and lets go of each
        /// place on the way that holds nothing then, nor any place beneath it: the index holds what stands, never every path
        /// it held, so a walk beneath a place costs what is filed there now.
        /// </summary>
        public void Take(IReadOnlyList<string> names, T value)
        {
            var way = new List<(Place<T> Place, string Name)>(names.Count);
            var at = this;

            foreach (var name in names)
            {
                Work.Step();

                if (at._beneath is null || !at._beneath.TryGetValue(name, out var next))
                {
                    return;
                }

                way.Add((at, name));
                at = next;
            }

            _ = at._here?.Remove(value);

            for (var back = way.Count - 1; back >= 0 && at.Empty; back--)
            {
                Work.Step();
                var (above, name) = way[back];
                _ = above._beneath!.Remove(name);
                at = above;
            }
        }

        /// <summary>Whether nothing is filed here, nor at any place beneath.</summary>
        private bool Empty => (_here is null || _here.Count == 0) && (_beneath is null || _beneath.Count == 0);

        /// <summary>
        /// Adds to <paramref name="found"/> what is filed at each place on the way to the one <paramref name="names"/> name,
        /// this one and that one among them, and, where the way goes that far, at every place beneath it: whatever may
        /// match a path both with a path that begins with those names.
        /// </summary>
        public void Find(IReadOnlyList<string> names, HashSet<T> found)
        {
            var at = this;

            foreach (var name in names)
            {
                Work.Step();
                Add(at._here, found);

                if (at._beneath is null || !at._beneath.TryGetValue(name, out var next))
                {
                    return;
                }

                at = next;
            }

            var beneath = new Stack<Place<T>>([at]);

            while (beneath.TryPop(out var place))
            {
                Work.Step();
                Add(place._here, found);

                foreach (var next in place._beneath?.Values ?? Enumerable.Empty<Place<T>>())
                {
                    beneath.Push(next);
                }
            }

            static void Add(HashSet<T>? here, HashSet<T> found)
            {
                foreach (var value in Work.Each(here ?? []))
                {
                    _ = found.Add(value);
                }
            }
        }
    }
}
