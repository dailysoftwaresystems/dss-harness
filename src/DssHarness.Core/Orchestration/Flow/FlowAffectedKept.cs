using System.Collections.Immutable;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The run's record of affected tests as the engine hands it to a step's runner (<see cref="FlowRunHeld.Affected"/>), so no
/// step reads that record: its entries by value, in the order each key was first written, each found by what who selected a
/// red test is asked by - the work item it holds the units of, and what it chose on a leg - so a look costs what it finds,
/// however many entries the run keeps. Made anew with each change, at the cost of the entry that changed alone.
/// </summary>
public sealed class FlowAffectedKept
{
    /// <summary>A record of no entry.</summary>
    public static readonly FlowAffectedKept None = new(
        ImmutableSortedDictionary<long, FlowAffectedTests>.Empty,
        ImmutableDictionary<(Found, string?, string?), ImmutableSortedSet<long>>.Empty,
        ImmutableDictionary.Create<string, Listing>(StringComparer.Ordinal));

    /// <summary>Each entry, by its key's place in the record's order.</summary>
    private readonly ImmutableSortedDictionary<long, FlowAffectedTests> _entries;

    /// <summary>The places of the entries found by each thing, one of them by a leg and one by a name beside it.</summary>
    private readonly ImmutableDictionary<(Found By, string? Leg, string? Name), ImmutableSortedSet<long>> _places;

    /// <summary>The entries that may select a test of a leg they listed nothing of, those that listed the same legs together, by those legs.</summary>
    private readonly ImmutableDictionary<string, Listing> _listings;

    private FlowAffectedKept(
        ImmutableSortedDictionary<long, FlowAffectedTests> entries,
        ImmutableDictionary<(Found By, string? Leg, string? Name), ImmutableSortedSet<long>> places,
        ImmutableDictionary<string, Listing> listings)
    {
        _entries = entries;
        _places = places;
        _listings = listings;
    }

    /// <summary>What an entry is found by.</summary>
    private enum Found
    {
        /// <summary>The instance that first carried the work item it holds the units of (<see cref="FlowAffectedTests.Item"/>).</summary>
        Item,

        /// <summary>That it holds units of no known giver (<see cref="FlowAffectedTests.Unsourced"/>).</summary>
        Unsourced,

        /// <summary>That the gate runs every leg whole for it (<see cref="FlowAffectedTests.RanWhole"/>).</summary>
        EveryLeg,

        /// <summary>A leg it ran whole, or owes a choice.</summary>
        Leg,

        /// <summary>A leg it chose units of.</summary>
        Units,

        /// <summary>A unit it chose, by its leg and its name.</summary>
        Unit,
    }

    /// <summary>The record that holds <paramref name="entries"/>, for a run read of its records rather than told by its engine.</summary>
    /// <param name="entries">The entries, in the record's order.</param>
    public static FlowAffectedKept Of(IEnumerable<FlowAffectedTests> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        var (kept, place) = (None, 0L);

        foreach (var entry in entries)
        {
            kept = kept.Put(place++, entry);
        }

        return kept;
    }

    /// <summary>Each entry of the work item <paramref name="item"/>, whichever instance of it the entry was kept for, in the record's order: one step for each, and for each instance that carries the item.</summary>
    /// <param name="item">The work item, by any instance that carries it.</param>
    /// <param name="items">The run's work items.</param>
    public IReadOnlyList<FlowAffectedTests> Of(string item, FlowItems items)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(items);

        return At(PlacesOf(item, items));
    }

    /// <summary>Each entry that holds units of no known giver (<see cref="FlowAffectedTests.Unsourced"/>), in the record's order.</summary>
    public IReadOnlyList<FlowAffectedTests> Unsourced => At(Places((Found.Unsourced, null, null)));

    /// <summary>Where each entry of the work item <paramref name="item"/> stands in the record's order (<see cref="Of(string, FlowItems)"/>).</summary>
    /// <param name="item">The work item, by any instance that carries it.</param>
    /// <param name="items">The run's work items.</param>
    internal SortedSet<long> PlacesOf(string item, FlowItems items) => [.. Work.Each(items.CarriersOf(item)).SelectMany(carrier => Places((Found.Item, null, carrier)))];

    /// <summary>What finds the entries that may have selected a red test of one line's leg.</summary>
    /// <param name="leg">The leg, as the configuration names it.</param>
    /// <param name="namesChose">What each name given every leg chose of the leg in that line's run, by the name; null where the line kept no choice.</param>
    internal FlowAffectedOnLeg On(string leg, IReadOnlyDictionary<string, IReadOnlyList<string>>? namesChose) => new(this, leg, namesChose);

    /// <summary>The entries that may have selected any test of <paramref name="leg"/> by what they listed of it: those that ran it whole or owe it a choice, and those the gate runs every leg whole for.</summary>
    internal IEnumerable<long> OfLeg(string leg) => Places((Found.EveryLeg, null, null)).Concat(Places((Found.Leg, leg, null)));

    /// <summary>The entries that chose <paramref name="unit"/> of <paramref name="leg"/>, or, where none is named, any unit of it.</summary>
    internal IEnumerable<long> OfUnit(string leg, string? unit) => Places(unit is null ? (Found.Units, leg, null) : (Found.Unit, leg, unit));

    /// <summary>The entries that may select a test of <paramref name="leg"/> though they listed nothing of it: one step for each set of legs entries listed, and for each such entry.</summary>
    internal IEnumerable<(long Place, FlowAffectedTests Entry)> Unlisted(string leg)
        => Work.Each(_listings.Values).Where(listing => !listing.Legs.Contains(leg)).SelectMany(listing => Work.Each(listing.Places)).Select(place => (place, _entries[place]));

    /// <summary>The entries at <paramref name="places"/>, each once, in the record's order.</summary>
    internal IReadOnlyList<FlowAffectedTests> At(IEnumerable<long> places) => [.. Work.Each(new SortedSet<long>(places)).Select(place => _entries[place])];

    /// <summary>This with <paramref name="entry"/> at <paramref name="place"/>, in the place of the one that stood there, where one did.</summary>
    /// <param name="place">Its key's place in the record's order.</param>
    /// <param name="entry">The entry.</param>
    internal FlowAffectedKept Put(long place, FlowAffectedTests entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return With(place, entry);
    }

    /// <summary>This without the entry at <paramref name="place"/>.</summary>
    /// <param name="place">Its key's place in the record's order.</param>
    internal FlowAffectedKept Without(long place) => With(place, null);

    private FlowAffectedKept With(long place, FlowAffectedTests? entry)
    {
        var was = _entries.GetValueOrDefault(place);
        var (before, now) = (KeysOf(was), KeysOf(entry));
        var places = _places.ToBuilder();

        foreach (var key in Work.Each(before).Where(key => !now.Contains(key)))
        {
            if (places[key].Remove(place) is { Count: > 0 } left)
            {
                places[key] = left;
            }
            else
            {
                places.Remove(key);
            }
        }

        foreach (var key in Work.Each(now).Where(key => !before.Contains(key)))
        {
            places[key] = (places.GetValueOrDefault(key) ?? []).Add(place);
        }

        return new(entry is null ? _entries.Remove(place) : _entries.SetItem(place, entry), places.ToImmutable(), Listed(Listed(_listings, place, was, holds: false), place, entry, holds: true));
    }

    /// <summary><paramref name="listings"/> with <paramref name="entry"/> among those that listed the legs it did, or no more, where it may select a test of a leg it listed nothing of.</summary>
    private static ImmutableDictionary<string, Listing> Listed(ImmutableDictionary<string, Listing> listings, long place, FlowAffectedTests? entry, bool holds)
    {
        // One that keeps no listing, gives no name and ran nothing under a person's filter selects nothing anywhere, and one
        // the gate runs every leg whole for is found by that.
        if (entry is null || entry.RanWhole.Count > 0 || (entry.Legs is null && entry.Everywhere.Count == 0 && !entry.Ran.Any(ran => ran.Filtered)))
        {
            return listings;
        }

        var legs = (entry.Legs ?? []).Select(leg => leg.Leg).ToImmutableSortedSet(StringComparer.Ordinal);
        var key = string.Join('\n', legs);
        var held = listings.GetValueOrDefault(key) ?? new Listing(legs, []);
        var places = holds ? held.Places.Add(place) : held.Places.Remove(place);

        return places.IsEmpty ? listings.Remove(key) : listings.SetItem(key, held with { Places = places });
    }

    /// <summary>All <paramref name="entry"/> is found by; nothing where there is none.</summary>
    private static HashSet<(Found By, string? Leg, string? Name)> KeysOf(FlowAffectedTests? entry)
    {
        var keys = new HashSet<(Found, string?, string?)>();

        if (entry is null)
        {
            return keys;
        }

        if (entry.Item is { } item)
        {
            keys.Add((Found.Item, null, item));
        }

        if (entry.Unsourced.Count > 0)
        {
            keys.Add((Found.Unsourced, null, null));
        }

        if (entry.RanWhole.Count > 0)
        {
            keys.Add((Found.EveryLeg, null, null));
        }

        foreach (var leg in entry.Legs ?? [])
        {
            if (leg.Whole || leg.Owed)
            {
                keys.Add((Found.Leg, leg.Leg, null));
            }

            if (leg.Units.Count > 0)
            {
                keys.Add((Found.Units, leg.Leg, null));
            }

            foreach (var unit in leg.Units)
            {
                keys.Add((Found.Unit, leg.Leg, unit.Name));
            }
        }

        return keys;
    }

    private ImmutableSortedSet<long> Places((Found By, string? Leg, string? Name) key) => _places.GetValueOrDefault(key) ?? [];

    /// <summary>The entries that listed the same legs and may select a test of another.</summary>
    /// <param name="Legs">The legs.</param>
    /// <param name="Places">The entries' places.</param>
    private sealed record Listing(ImmutableSortedSet<string> Legs, ImmutableSortedSet<long> Places);
}

/// <summary>
/// Which entries of the run's record of affected tests may have selected a red test of one line's leg, or may have though
/// whether they did is not known, each found and none of the others looked at: by what each listed of the leg
/// (<see cref="FlowAffectedKept"/>), and, of those that listed nothing of it, by the names they give every leg - as that
/// line's own listing found them - and by what their runs of it under a person's filter reported, each of them read once for
/// all the leg's red tests. What an entry found says of the test is the proof's own to tell.
/// </summary>
internal sealed class FlowAffectedOnLeg
{
    private readonly FlowAffectedKept _kept;
    private readonly string _leg;

    /// <summary>Those that may have selected any test of the leg.</summary>
    private readonly SortedSet<long> _any;

    /// <summary>Of those that listed nothing of the leg: those whose names chose each unit, by its name.</summary>
    private readonly Dictionary<string, List<long>> _byUnit = new(StringComparer.Ordinal);

    /// <summary>Of those that listed nothing of the leg: those whose names chose a unit of it.</summary>
    private readonly List<long> _units = [];

    /// <summary>Of those that listed nothing of the leg: those whose runs under a person's filter reported each test, by its name.</summary>
    private readonly Dictionary<string, List<long>> _byTest = new(StringComparer.Ordinal);

    /// <summary>Of those that listed nothing of the leg: those whose runs under a person's filter reported a test.</summary>
    private readonly List<long> _tests = [];

    /// <summary>What finds the entries of <paramref name="kept"/> that may have selected a red test of <paramref name="leg"/>.</summary>
    /// <param name="kept">The record.</param>
    /// <param name="leg">The leg, as the configuration names it.</param>
    /// <param name="namesChose">What each name given every leg chose of the leg in the line's run; null where the line kept no choice.</param>
    public FlowAffectedOnLeg(FlowAffectedKept kept, string leg, IReadOnlyDictionary<string, IReadOnlyList<string>>? namesChose)
    {
        ArgumentNullException.ThrowIfNull(kept);
        ArgumentNullException.ThrowIfNull(leg);

        _kept = kept;
        _leg = leg;
        _any = [.. Work.Each(kept.OfLeg(leg))];

        foreach (var (place, entry) in kept.Unlisted(leg))
        {
            var names = new RedProof.NamesGivenEveryLeg(entry.Everywhere.ToHashSet(StringComparer.Ordinal));
            var (units, unknown) = names.On(namesChose);
            var filtered = entry.Results.ReportedUnderFilter(leg);

            if (unknown || filtered is { Unknown: true } || entry.WholeOn(null).Count > 0)
            {
                _any.Add(place);
                continue;
            }

            Found(_byUnit, names.Names.Union(units, StringComparer.Ordinal), place);
            Found(_byTest, filtered?.Tests ?? [], place);

            if (units.Count > 0)
            {
                _units.Add(place);
            }

            if (filtered is { Tests.Count: > 0 })
            {
                _tests.Add(place);
            }
        }

        static void Found(Dictionary<string, List<long>> by, IEnumerable<string> names, long place)
        {
            foreach (var name in Work.Each(names))
            {
                if (!by.TryGetValue(name, out var places))
                {
                    by.Add(name, places = []);
                }

                places.Add(place);
            }
        }
    }

    /// <summary>Each entry that may have selected a red test of the leg, in the record's order: one step for each.</summary>
    /// <param name="unit">The unit of the leg's listing that holds the test; null where none is known to.</param>
    /// <param name="test">The test, as its run named it red.</param>
    /// <param name="itself">Whether the leg itself is the one red test, which any test of it is of.</param>
    public IReadOnlyList<FlowAffectedTests> MaySelect(string? unit, string test, bool itself)
    {
        ArgumentNullException.ThrowIfNull(test);

        IEnumerable<long> places = [.. _any, .. itself ? _tests : _byTest.GetValueOrDefault(test) ?? []];

        if (unit is not null)
        {
            places = [.. places, .. _kept.OfUnit(_leg, unit), .. _byUnit.GetValueOrDefault(unit) ?? []];
        }

        return _kept.At(unit is null || itself ? [.. places, .. _kept.OfUnit(_leg, null), .. _units] : places);
    }
}
