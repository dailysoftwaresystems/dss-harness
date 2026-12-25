using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// A listing's units found by what a strategy says holds a test (<see cref="ITestShardStrategy.Holding"/>): by their whole
/// name, by each file they name (<see cref="TestUnit.Sources"/>), and by a key of a strategy's own. Each made once for a
/// listing, at the first question asked of it, and kept while the listing is: so asking it of every test a change reaches
/// is linear in the tests and the units, never their product - a step for each unit indexed and each unit found
/// (<see cref="Work.Step"/>).
/// </summary>
internal static class ListingIndex
{
    private static readonly ConditionalWeakTable<TestListing, Index> Indexes = new();

    /// <summary>The units of <paramref name="listing"/> named <paramref name="name"/>, in the listing's order.</summary>
    /// <param name="listing">A strategy's listing.</param>
    /// <param name="name">A unit's name, whole.</param>
    public static IEnumerable<TestUnit> Named(TestListing listing, string name)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(name);

        return Found(IndexOf(listing).ByName[name]);
    }

    /// <summary>
    /// The units of <paramref name="listing"/> whose files hold the file at <paramref name="path"/> - from the tree's root,
    /// with <c>/</c> between - as <see cref="SourceFiles.Holders"/> names them from the folder the listing's tests start in
    /// (<see cref="TestListing.StartsIn"/>). In the listing's order, each once.
    /// </summary>
    /// <param name="listing">A strategy's listing.</param>
    /// <param name="path">A test's file.</param>
    public static IEnumerable<TestUnit> OfFile(TestListing listing, string path)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(path);

        var index = IndexOf(listing);

        return Found(SourceFiles.Holders(path, listing.StartsIn).SelectMany(holder => index.ByFile[holder]).Distinct<TestUnit>(ReferenceEqualityComparer.Instance)).OrderBy(unit => index.Order[unit]);
    }

    /// <summary>
    /// The units of <paramref name="listing"/> whose files hold the file at <paramref name="path"/>, as <see cref="OfFile(TestListing, string)"/>
    /// says, that <paramref name="keysOf"/> gives <paramref name="key"/>: a strategy's own way to find a file's units by what it
    /// reads of a test, indexed once for the listing under <paramref name="kind"/> by each file and key of each unit. In the
    /// listing's order, each once: a step for each unit indexed and each unit found (<see cref="Work.Step"/>).
    /// </summary>
    /// <param name="listing">A strategy's listing.</param>
    /// <param name="path">A test's file.</param>
    /// <param name="kind">What names the index, the same for the same <paramref name="keysOf"/>.</param>
    /// <param name="keysOf">Each key a unit is found by among its file's.</param>
    /// <param name="key">The key asked for.</param>
    public static IEnumerable<TestUnit> OfFile(TestListing listing, string path, string kind, Func<TestUnit, IEnumerable<string>> keysOf, string key)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(kind);
        ArgumentNullException.ThrowIfNull(keysOf);
        ArgumentNullException.ThrowIfNull(key);

        var index = IndexOf(listing);
        var byFile = Own(listing, $"{nameof(OfFile)}:{kind}", made => made.Units
            .SelectMany(unit =>
            {
                Work.Step();

                return unit.Sources.SelectMany(source => keysOf(unit).Select(own => (Key: (Source: source, Own: own), Unit: unit))).Distinct();
            })
            .ToLookup(pair => pair.Key, pair => pair.Unit));

        return Found(SourceFiles.Holders(path, listing.StartsIn).SelectMany(holder => byFile[(holder, key)]).Distinct<TestUnit>(ReferenceEqualityComparer.Instance))
            .OrderBy(unit => index.Order[unit]);
    }

    /// <summary>
    /// The units of <paramref name="listing"/> that <paramref name="keysOf"/> gives <paramref name="key"/>: a strategy's own
    /// way to find its units by what it reads of a test, indexed once for the listing under <paramref name="kind"/>. In the
    /// listing's order: a step for each unit indexed and each unit found (<see cref="Work.Step"/>). A key at each separator
    /// of a name is a slice of it, never a copy (<see cref="Sliced"/>).
    /// </summary>
    /// <param name="listing">A strategy's listing.</param>
    /// <param name="kind">What names the index, the same for the same <paramref name="keysOf"/>.</param>
    /// <param name="keysOf">Each key a unit is found by.</param>
    /// <param name="key">The key asked for.</param>
    public static IEnumerable<TestUnit> Keyed(TestListing listing, string kind, Func<TestUnit, IEnumerable<string>> keysOf, string key)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(kind);
        ArgumentNullException.ThrowIfNull(keysOf);
        ArgumentNullException.ThrowIfNull(key);

        return Found(IndexOf(listing).Keyed.GetOrAdd(
            kind,
            _ => listing.Units
                .SelectMany(unit =>
                {
                    Work.Step();

                    return keysOf(unit).Distinct(StringComparer.Ordinal).Select(made => (Key: made, Unit: unit));
                })
                .ToLookup(pair => pair.Key, pair => pair.Unit, StringComparer.Ordinal))[key]);
    }

    /// <summary>
    /// The units of <paramref name="listing"/> that <paramref name="keysOf"/> gives <paramref name="key"/>, each key made of
    /// slices of the unit's name - the place at each separator of it - never of copies (<see cref="TextSlice"/>): indexed once
    /// for the listing under <paramref name="kind"/>, each unit under each of its keys once, so the index holds and hashes
    /// characters linear in the names' length however many separators a name holds. In the listing's order: a step for each
    /// unit indexed, each character of its name, and each unit found (<see cref="Work.Step"/>).
    /// </summary>
    /// <typeparam name="TKey">A key: a slice, or several together.</typeparam>
    /// <param name="listing">A strategy's listing.</param>
    /// <param name="kind">What names the index, the same for the same <paramref name="keysOf"/>.</param>
    /// <param name="keysOf">Each key a unit is found by, made of the slices of its name.</param>
    /// <param name="key">The key asked for.</param>
    public static IEnumerable<TestUnit> Sliced<TKey>(TestListing listing, string kind, Func<string, TextSlices, IEnumerable<TKey>> keysOf, TKey key)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(kind);
        ArgumentNullException.ThrowIfNull(keysOf);

        return Found(Own(listing, $"{nameof(Sliced)}:{kind}", made => made.Units
            .SelectMany(unit =>
            {
                Work.Step();

                return keysOf(unit.Name, new TextSlices(unit.Name)).Distinct().Select(made => (Key: made, Unit: unit));
            })
            .ToLookup(pair => pair.Key, pair => pair.Unit))[key]);
    }

    /// <summary>
    /// A strategy's own index of <paramref name="listing"/>, of any shape: made by <paramref name="make"/> at the first
    /// question asked under <paramref name="kind"/>, and kept while the listing is.
    /// </summary>
    /// <typeparam name="T">The index.</typeparam>
    /// <param name="listing">A strategy's listing.</param>
    /// <param name="kind">What names the index, the same for the same <paramref name="make"/>.</param>
    /// <param name="make">Makes the index of a listing.</param>
    public static T Own<T>(TestListing listing, string kind, Func<TestListing, T> make)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(kind);
        ArgumentNullException.ThrowIfNull(make);

        return (T)IndexOf(listing).Own.GetOrAdd(kind, _ => make(listing));
    }

    private static Index IndexOf(TestListing listing) => Indexes.GetValue(listing, made => new Index(made));

    /// <summary><paramref name="units"/>, a step for each as it is found.</summary>
    private static IEnumerable<TestUnit> Found(IEnumerable<TestUnit> units)
        => units.Select(unit =>
        {
            Work.Step();
            return unit;
        });

    /// <summary>One listing's index.</summary>
    private sealed class Index(TestListing listing)
    {
        /// <summary>Each unit by its name.</summary>
        public ILookup<string, TestUnit> ByName { get; } = listing.Units.ToLookup(unit => unit.Name, StringComparer.Ordinal);

        /// <summary>Each unit by each of its files.</summary>
        public ILookup<string, TestUnit> ByFile { get; } = listing.Units
            .SelectMany(unit => unit.Sources.Select(source => (Source: source, Unit: unit)))
            .ToLookup(pair => pair.Source, pair => pair.Unit, StringComparer.Ordinal);

        /// <summary>Each strategy's own index, by its kind.</summary>
        public ConcurrentDictionary<string, ILookup<string, TestUnit>> Keyed { get; } = new(StringComparer.Ordinal);

        /// <summary>Each strategy's own index of another shape, by its kind (<see cref="Own{T}"/>).</summary>
        public ConcurrentDictionary<string, object> Own { get; } = new(StringComparer.Ordinal);

        /// <summary>Each unit's place in the listing, the first where it is listed twice.</summary>
        public IReadOnlyDictionary<TestUnit, int> Order { get; } = OrderOf(listing);

        private static Dictionary<TestUnit, int> OrderOf(TestListing listing)
        {
            var order = new Dictionary<TestUnit, int>(ReferenceEqualityComparer.Instance);

            for (var at = 0; at < listing.Units.Count; at++)
            {
                Work.Step();
                order.TryAdd(listing.Units[at], at);
            }

            return order;
        }
    }
}
