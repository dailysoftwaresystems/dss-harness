using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace DssHarness.Core.Codebase;

/// <summary>
/// A table made whole once and changed per key after: what the whole making gave, never changed once made, and over it a
/// persistent map of each key changed since - the value it holds now, or none - which every table made from this one
/// shares. So a change of k keys makes k entries anew, in steps of the map's depth, and leaves the rest of both as they
/// were; two tables made from one share all neither changed; and a key no change touched is looked up where the whole
/// making put it. What a table keeps is what it holds and no more than once more: a key the whole making held and a change
/// took out or put anew is hidden by one entry of the changes, and a key put in and taken out again leaves none.
/// </summary>
/// <typeparam name="TKey">What it is keyed by.</typeparam>
/// <typeparam name="TValue">What it holds.</typeparam>
internal sealed class KeptTable<TKey, TValue>
    where TKey : notnull
{
    private readonly IReadOnlyDictionary<TKey, TValue> _whole;

    /// <summary>Each key changed since the whole making, with what it holds now: none where it was taken out.</summary>
    private readonly ImmutableDictionary<TKey, Held> _changed;

    private KeptTable(IReadOnlyDictionary<TKey, TValue> whole, ImmutableDictionary<TKey, Held> changed)
    {
        _whole = whole;
        _changed = changed;
    }

    /// <summary>The table <paramref name="whole"/> made whole: never changed after, so the caller hands it over.</summary>
    /// <param name="whole">What the whole making gave.</param>
    /// <param name="comparer">How its keys are compared; the default where none is given.</param>
    public static KeptTable<TKey, TValue> Whole(IReadOnlyDictionary<TKey, TValue> whole, IEqualityComparer<TKey>? comparer = null)
        => new(whole, ImmutableDictionary.Create<TKey, Held>(comparer));

    /// <summary>What it holds of <paramref name="key"/>.</summary>
    /// <exception cref="KeyNotFoundException">It holds no value of <paramref name="key"/>.</exception>
    public TValue this[TKey key] => TryGetValue(key, out var value) ? value : throw new KeyNotFoundException();

    /// <summary>What it holds of <paramref name="key"/>, where it holds it.</summary>
    public bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TValue value)
    {
        if (_changed.TryGetValue(key, out var changed))
        {
            value = changed.Value!;
            return changed.Is;
        }

        return _whole.TryGetValue(key, out value);
    }

    /// <summary>What it holds of <paramref name="key"/>; the default where it holds none.</summary>
    public TValue? GetValueOrDefault(TKey key) => TryGetValue(key, out var value) ? value : default;

    /// <summary>Whether it holds <paramref name="key"/>.</summary>
    public bool ContainsKey(TKey key) => TryGetValue(key, out _);

    /// <summary>
    /// Every key it holds with its value, in no order: the whole making's that no change touched, then each changed that it
    /// holds. What a whole walk of it reads, once - a step each entry it goes through, of the whole making and of the changes
    /// since (<see cref="Work.Each"/>), so a whole walk is counted as the work it is wherever it is taken, in whatever form it
    /// is written.
    /// </summary>
    public IEnumerable<KeyValuePair<TKey, TValue>> Pairs
        => Work.Each(_whole).Where(pair => !_changed.ContainsKey(pair.Key))
            .Concat(Work.Each(_changed).Where(pair => pair.Value.Is).Select(pair => new KeyValuePair<TKey, TValue>(pair.Key, pair.Value.Value!)));

    /// <summary>A builder of the table made from this one by changes, which shares all it does not change.</summary>
    public Builder ToBuilder() => new(_whole, _changed.ToBuilder());

    /// <summary>What a key holds since the whole making: a value, or none where it was taken out.</summary>
    /// <param name="Is">Whether it holds one.</param>
    /// <param name="Value">The value it holds; the default where it holds none.</param>
    internal readonly record struct Held(bool Is, TValue? Value);

    /// <summary>The changes of a table under way: each a step, in the depth of the persistent map, never a copy of the rest.</summary>
    /// <param name="whole">The whole making the table stands over.</param>
    /// <param name="changed">The keys changed since it, being changed.</param>
    internal sealed class Builder(IReadOnlyDictionary<TKey, TValue> whole, ImmutableDictionary<TKey, Held>.Builder changed)
    {
        /// <summary>What the table holds of <paramref name="key"/> as it stands now, where it holds it.</summary>
        public bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TValue value)
        {
            if (changed.TryGetValue(key, out var held))
            {
                value = held.Value!;
                return held.Is;
            }

            return whole.TryGetValue(key, out value);
        }

        /// <summary>What the table holds of <paramref name="key"/> as it stands now.</summary>
        /// <exception cref="KeyNotFoundException">It holds no value of <paramref name="key"/>.</exception>
        public TValue this[TKey key] => TryGetValue(key, out var value) ? value : throw new KeyNotFoundException();

        /// <summary>Holds <paramref name="value"/> at <paramref name="key"/>.</summary>
        public void Set(TKey key, TValue value)
        {
            Work.Step();
            changed[key] = new Held(true, value);
        }

        /// <summary>Takes <paramref name="key"/> out.</summary>
        public void Remove(TKey key)
        {
            Work.Step();

            // A key the whole making did not hold leaves no change behind: there is nothing of it to hide.
            if (!whole.ContainsKey(key))
            {
                changed.Remove(key);
                return;
            }

            changed[key] = new Held(false, default);
        }

        /// <summary>The table as the changes left it.</summary>
        public KeptTable<TKey, TValue> ToImmutable() => new(whole, changed.ToImmutable());
    }
}

/// <summary>
/// A table of lists kept as <see cref="KeptTable{TKey, TValue}"/> is, each list a persistent one that every table made from
/// this one shares: a change of a key's list makes a new list in steps of its depth, never a copy of the values it does not
/// change. A list holds each file's values together, the files in their paths' order and each file's values in the order it
/// gave them - so the values of one file are changed as one run (<see cref="Builder.Replace"/>), found by its path in steps
/// of the list's depth - or, for a table that orders its values otherwise, each value at its place by an order
/// (<see cref="Builder.Insert"/>). A key holds a list of one value at least, or none.
/// </summary>
/// <typeparam name="TKey">What it is keyed by.</typeparam>
/// <typeparam name="TValue">What its lists hold.</typeparam>
internal sealed class KeptLists<TKey, TValue>
    where TKey : notnull
{
    private readonly KeptTable<TKey, ImmutableList<TValue>> _lists;

    private KeptLists(KeptTable<TKey, ImmutableList<TValue>> lists) => _lists = lists;

    /// <summary>The table of <paramref name="whole"/>'s lists, each made a persistent list once: a step a value.</summary>
    /// <param name="whole">What the whole making gave each key: a list of one value at least.</param>
    /// <param name="comparer">How its keys are compared; the default where none is given.</param>
    public static KeptLists<TKey, TValue> Whole(Dictionary<TKey, List<TValue>> whole, IEqualityComparer<TKey>? comparer = null)
        => new(KeptTable<TKey, ImmutableList<TValue>>.Whole(
            whole.ToDictionary(pair => pair.Key, pair => ImmutableList.CreateRange(Work.Each(pair.Value)), comparer ?? EqualityComparer<TKey>.Default),
            comparer));

    /// <summary>The list of <paramref name="key"/>; none where it holds no value.</summary>
    public IReadOnlyList<TValue> this[TKey key] => _lists.TryGetValue(key, out var list) ? list : [];

    /// <summary>The list of <paramref name="key"/>, where it holds a value.</summary>
    public bool TryGetValue(TKey key, [MaybeNullWhen(false)] out IReadOnlyList<TValue> list)
    {
        if (_lists.TryGetValue(key, out var held))
        {
            list = held;
            return true;
        }

        list = null;
        return false;
    }

    /// <summary>Whether <paramref name="key"/> holds a value.</summary>
    public bool ContainsKey(TKey key) => _lists.ContainsKey(key);

    /// <summary>Every key that holds a value, with its list, in no order: a whole walk of the table, once - a step each key (<see cref="KeptTable{TKey, TValue}.Pairs"/>).</summary>
    public IEnumerable<KeyValuePair<TKey, ImmutableList<TValue>>> Pairs => _lists.Pairs;

    /// <summary>A builder of the table made from this one by changes, which shares all it does not change.</summary>
    public Builder ToBuilder() => new(_lists.ToBuilder());

    /// <summary>The changes of a table of lists under way.</summary>
    /// <param name="lists">The table's lists, being changed.</param>
    internal sealed class Builder(KeptTable<TKey, ImmutableList<TValue>>.Builder lists)
    {
        /// <summary>Whether <paramref name="key"/> holds a value as the table stands now.</summary>
        public bool ContainsKey(TKey key) => lists.TryGetValue(key, out _);

        /// <summary>
        /// Puts <paramref name="values"/> in <paramref name="key"/>'s list in place of every value of the file at
        /// <paramref name="path"/> it holds, where that file's values stand - after those of every file whose path is before
        /// it, before the rest - by <paramref name="pathOf"/>, which says each value's file.
        /// </summary>
        public void Replace(TKey key, string path, IReadOnlyList<TValue> values, Func<TValue, string> pathOf)
        {
            var list = lists.TryGetValue(key, out var held) ? held : [];
            var start = First(list, value => string.CompareOrdinal(pathOf(value), path) >= 0);
            var end = First(list, value => string.CompareOrdinal(pathOf(value), path) > 0);

            if (start == end && values.Count == 0)
            {
                return;
            }

            Put(key, list.RemoveRange(start, end - start).InsertRange(start, Work.Each(values)));
        }

        /// <summary>Puts <paramref name="value"/> in <paramref name="key"/>'s list at its place by <paramref name="order"/>, after every value it does not precede.</summary>
        public void Insert(TKey key, TValue value, IComparer<TValue> order)
        {
            var list = lists.TryGetValue(key, out var held) ? held : [];
            Put(key, list.Insert(First(list, at => order.Compare(at, value) > 0), value));
        }

        /// <summary>Takes <paramref name="value"/> out of <paramref name="key"/>'s list, found at its place by <paramref name="order"/>, where it holds it.</summary>
        public void Remove(TKey key, TValue value, IComparer<TValue> order)
        {
            if (!lists.TryGetValue(key, out var list))
            {
                return;
            }

            var at = First(list, held => order.Compare(held, value) >= 0);

            if (at < list.Count && order.Compare(list[at], value) == 0)
            {
                Put(key, list.RemoveAt(at));
            }
        }

        /// <summary>The table as the changes left it.</summary>
        public KeptLists<TKey, TValue> ToImmutable() => new(lists.ToImmutable());

        /// <summary>Holds <paramref name="list"/> as <paramref name="key"/>'s, the key taken out where it holds no value.</summary>
        private void Put(TKey key, ImmutableList<TValue> list)
        {
            if (list.IsEmpty)
            {
                lists.Remove(key);
            }
            else
            {
                lists.Set(key, list);
            }
        }

        /// <summary>
        /// The first place of <paramref name="list"/> whose value <paramref name="from"/> holds of - every value after it held
        /// of too - or its end: an operation of an ordered list, a step down each half (<see cref="Work.Down"/>) - or, in a count
        /// that takes each operation of an ordered set as one step, one step for the whole search (<see cref="Work.Operation"/>),
        /// as a <c>Ranked</c> set's is: a list's halves deepen with the values its key holds, the files of one name among them.
        /// </summary>
        private static int First(ImmutableList<TValue> list, Func<TValue, bool> from)
        {
            Work.Operation();
            var (low, high) = (0, list.Count);

            while (low < high)
            {
                Work.Down();

                var middle = low + ((high - low) / 2);

                if (from(list[middle]))
                {
                    high = middle;
                }
                else
                {
                    low = middle + 1;
                }
            }

            return low;
        }
    }
}

/// <summary>
/// A set kept as <see cref="KeptTable{TKey, TValue}"/> is, of values each held as often as it was put in: a value is in the
/// set while it was put in more often than taken out, so each owner that holds it - a file, a part of a link's output - puts
/// it in once and a change of the owner takes out what that owner put in, whichever owners hold it besides. Where an order is
/// given, its values are kept in that order too (<see cref="Ordered"/>), a persistent set every set made from this one
/// shares. The one keeper of what is held while some owner holds it: a value taken out more often than it was put in is a
/// defect of what takes it out, refused alike wherever it is kept (<see cref="KeptCounts.Moved"/>).
/// </summary>
/// <typeparam name="T">What it holds.</typeparam>
internal sealed class KeptCounts<T>
    where T : notnull
{
    private readonly KeptTable<T, int> _counts;

    private readonly ImmutableSortedSet<T>? _ordered;

    private KeptCounts(KeptTable<T, int> counts, ImmutableSortedSet<T>? ordered)
    {
        _counts = counts;
        _ordered = ordered;
    }

    /// <summary>The set of <paramref name="values"/>, each as often as it stands there.</summary>
    /// <param name="values">What the whole making gave, a value once for each time it was put in.</param>
    /// <param name="comparer">How its values are compared; the default where none is given.</param>
    /// <param name="order">The order its values are kept in too (<see cref="Ordered"/>); none where none is given.</param>
    public static KeptCounts<T> Whole(IEnumerable<T> values, IEqualityComparer<T>? comparer = null, IComparer<T>? order = null)
    {
        var counts = new Dictionary<T, int>(comparer);

        foreach (var value in values)
        {
            Work.Step();
            counts[value] = counts.GetValueOrDefault(value) + 1;
        }

        return Counted(counts, comparer, order);
    }

    /// <summary>The set of the values <paramref name="counts"/> holds, each as often as it counts it.</summary>
    /// <param name="counts">How often each value was put in, each once at least; the set keeps it as it is.</param>
    /// <param name="comparer">How its values are compared; the default where none is given.</param>
    /// <param name="order">The order its values are kept in too (<see cref="Ordered"/>); none where none is given.</param>
    public static KeptCounts<T> Counted(Dictionary<T, int> counts, IEqualityComparer<T>? comparer = null, IComparer<T>? order = null)
        => new(KeptTable<T, int>.Whole(counts, comparer), order is null ? null : ImmutableSortedSet.CreateRange(order, counts.Keys));

    /// <summary>Whether it holds <paramref name="value"/>.</summary>
    public bool Contains(T value) => _counts.ContainsKey(value);

    /// <summary>Each value it holds, once, in no order: a whole walk of the set - a step each value (<see cref="KeptTable{TKey, TValue}.Pairs"/>).</summary>
    public IEnumerable<T> Values => _counts.Pairs.Select(pair => pair.Key);

    /// <summary>Every value it holds with how many times it was put in, in no order: a whole walk of it.</summary>
    public IEnumerable<KeyValuePair<T, int>> Pairs => _counts.Pairs;

    /// <summary>
    /// Each value it holds, once, in its order: a whole walk of the set - a step each value it goes through
    /// (<see cref="Work.Each"/>), as every whole walk of what a link keeps is counted.
    /// </summary>
    /// <exception cref="InvalidOperationException">It was made with no order.</exception>
    public IEnumerable<T> Ordered => Work.Each(Order);

    /// <summary>Whether it holds no value: read off its order, never a walk.</summary>
    /// <exception cref="InvalidOperationException">It was made with no order.</exception>
    public bool IsEmpty => Order.IsEmpty;

    /// <summary>The last value it holds in its order, where it holds one: read off its order, never a walk.</summary>
    /// <param name="last">The last value; the default where it holds none.</param>
    /// <exception cref="InvalidOperationException">It was made with no order.</exception>
    public bool TryLast([MaybeNullWhen(false)] out T last)
    {
        if (Order is { IsEmpty: false } order)
        {
            last = order.Max!;
            return true;
        }

        last = default;
        return false;
    }

    /// <summary>Its values in its order, as it keeps them.</summary>
    /// <exception cref="InvalidOperationException">It was made with no order.</exception>
    private ImmutableSortedSet<T> Order => _ordered ?? throw new InvalidOperationException("the set keeps no order");

    /// <summary>A builder of the set made from this one by changes, which shares all it does not change.</summary>
    public Builder ToBuilder() => new(_counts.ToBuilder(), _ordered?.ToBuilder());

    /// <summary>The changes of a set under way.</summary>
    /// <param name="counts">How often each value was put in, being changed.</param>
    /// <param name="ordered">Its values in its order, being changed; none where it keeps no order.</param>
    internal sealed class Builder(KeptTable<T, int>.Builder counts, ImmutableSortedSet<T>.Builder? ordered)
    {
        /// <summary>Whether the set holds <paramref name="value"/> as it stands now.</summary>
        public bool Contains(T value) => counts.TryGetValue(value, out _);

        /// <summary>How often <paramref name="value"/> was put in more than taken out, as the set stands now: none where it is not held.</summary>
        public int CountOf(T value) => counts.TryGetValue(value, out var count) ? count : 0;

        /// <summary>
        /// Puts <paramref name="value"/> in <paramref name="by"/> times more, or takes it out where <paramref name="by"/> is
        /// below none: whether it came or went - held now and not before, or held before and not now.
        /// </summary>
        /// <exception cref="InvalidOperationException">It is taken out more often than it was put in (<see cref="KeptCounts.Moved"/>).</exception>
        public bool Move(T value, int by)
        {
            var was = CountOf(value);
            var now = KeptCounts.Moved(value, was, by);

            if (now == was)
            {
                return false;
            }

            if (now == 0)
            {
                counts.Remove(value);
                ordered?.Remove(value);
                return true;
            }

            counts.Set(value, now);

            if (was == 0)
            {
                ordered?.Add(value);
                return true;
            }

            return false;
        }

        /// <summary>Puts <paramref name="value"/> in <paramref name="by"/> times more: whether it came, held now and not before.</summary>
        public bool Add(T value, int by = 1) => Move(value, by);

        /// <summary>Takes <paramref name="value"/> out <paramref name="by"/> times: whether it went, held before and not now.</summary>
        /// <exception cref="InvalidOperationException">It was put in fewer than <paramref name="by"/> times (<see cref="KeptCounts.Moved"/>).</exception>
        public bool Remove(T value, int by = 1) => Move(value, -by);

        /// <summary>The set as the changes left it.</summary>
        public KeptCounts<T> ToImmutable() => new(counts.ToImmutable(), ordered?.ToImmutable());
    }
}

/// <summary>
/// Values kept by each beginning of the sequence of names each is put in by: a tree of the names, each place one name
/// below the place above it, numbered once and kept while a value's names come to it or pass it, with the values whose
/// names do, in ordinal order. A beginning is held once, as the one name its place adds, whatever sequences share it - the
/// endings of a path are the beginnings of its names read from the last - so a sequence of n names is put in, taken out
/// or looked up a step a name, never a beginning made again as a text of its own: what it keeps is linear in the names it
/// was given (<see cref="Characters"/>). How often a value's names come to a place is held as what is held while an owner
/// holds it is (<see cref="KeptCounts{T}"/>): the value is among the place's while they come to it, and a take of what was
/// not put in is refused by the one count rule (<see cref="KeptCounts.Moved"/>). Persistent
/// (<see cref="KeptTable{TKey, TValue}"/>): two made from one share all neither changed.
/// </summary>
/// <remarks>
/// What a lookup reads is told by keys that never grow with the names: the place its names come to, by the place's number
/// (<see cref="Values"/>); or, where it asks only whether a value is there or its names come to no place, that place's
/// standing - or the standing of the place they would come to, with the last place they came to's
/// (<see cref="Stands"/>). A change tells the values key of each place whose values it changed, and the standing key of
/// each place it made or took out (<see cref="Builder.Put"/>, <see cref="Builder.Take"/>). A place's number is never given
/// to another, so a key names one place for good, and a place taken out and made again is another.
/// </remarks>
internal sealed class KeptPrefixes
{
    /// <summary>The place every sequence begins at, which holds no value: where a walk a name a step begins (<see cref="Below"/>).</summary>
    public const int Top = 0;

    private static readonly ImmutableSortedSet<string> None = ImmutableSortedSet.Create<string>(StringComparer.Ordinal);

    /// <summary>Each place, by the place above it and the name it adds.</summary>
    private readonly KeptTable<(int Above, string Name), int> _below;

    /// <summary>The values each place holds, by its number: those whose names come to it or pass it.</summary>
    private readonly KeptTable<int, ImmutableSortedSet<string>> _values;

    /// <summary>
    /// How many times each value's names come to each place, by the place above it, the name it adds and the value: more
    /// than once where names of one value begin alike.
    /// </summary>
    private readonly KeptCounts<(int Above, string Name, string Value)> _counts;

    /// <summary>The number the next place made is given.</summary>
    private readonly int _next;

    private KeptPrefixes(KeptTable<(int Above, string Name), int> below, KeptTable<int, ImmutableSortedSet<string>> values, KeptCounts<(int Above, string Name, string Value)> counts, int next, long characters)
    {
        _below = below;
        _values = values;
        _counts = counts;
        _next = next;
        Characters = characters;
    }

    /// <summary>No value, and no place but the one every sequence begins at.</summary>
    public static KeptPrefixes Empty { get; } = new(
        KeptTable<(int Above, string Name), int>.Whole(new Dictionary<(int Above, string Name), int>()),
        KeptTable<int, ImmutableSortedSet<string>>.Whole(new Dictionary<int, ImmutableSortedSet<string>>()),
        KeptCounts<(int Above, string Name, string Value)>.Whole([]),
        Top + 1,
        0);

    /// <summary>How many characters the names of its places hold together: all it keeps of the sequences it was given.</summary>
    public long Characters { get; }

    /// <summary>The key of the values of the place numbered <paramref name="place"/>.</summary>
    public static string Values(int place) => place.ToString(CultureInfo.InvariantCulture);

    /// <summary>The key of whether the place <paramref name="name"/> adds below the place numbered <paramref name="above"/> stands.</summary>
    public static string Stands(int above, string name) => string.Concat(above.ToString(CultureInfo.InvariantCulture), "?", name);

    /// <summary>
    /// The values whose names begin with <paramref name="names"/>, in ordinal order - none of no names - a step a name; what
    /// it read told to <paramref name="told"/>: the values of the place the names come to - or, where <paramref name="stands"/>
    /// says the lookup asks only whether some value is there, that place's standing - else the standing of the place they
    /// would come to and of the last they come to.
    /// </summary>
    public ImmutableSortedSet<string> Of(IReadOnlyList<string> names, bool stands, Action<string> told)
    {
        var (at, above, last) = (Top, Top, (string?)null);

        foreach (var name in names)
        {
            Work.Step();

            if (!_below.TryGetValue((at, name), out var place))
            {
                told(Stands(at, name));

                if (last is not null)
                {
                    told(Stands(above, last));
                }

                return None;
            }

            (above, last, at) = (at, name, place);
        }

        if (last is null)
        {
            return None;
        }

        told(stands ? Stands(above, last) : Values(at));
        return _values[at];
    }

    /// <summary>
    /// The values of the place <paramref name="end"/> adds below each place <paramref name="names"/> come to - the place every
    /// sequence begins at first - a step a name: where each sequence was put in by its names and then <paramref name="end"/>,
    /// which no name is, the values of every sequence <paramref name="names"/> begin with, the shortest first, each of them
    /// found where it ends and never among the sequences that pass it.
    /// </summary>
    public IEnumerable<string> Along(IReadOnlyList<string> names, string end)
    {
        int? at = Top;

        for (var read = 0; at is { } place; read++)
        {
            foreach (var value in Ending(place, end))
            {
                yield return value;
            }

            at = read < names.Count ? Below(place, names[read]) : null;
        }
    }

    /// <summary>
    /// The place the name <paramref name="name"/> adds below the place numbered <paramref name="at"/>, a step: the one step of
    /// every walk down the tree a name at a time (<see cref="Along"/>); none where no value's names come to it.
    /// </summary>
    public int? Below(int at, string name)
    {
        Work.Step();
        return _below.TryGetValue((at, name), out var place) ? place : null;
    }

    /// <summary>
    /// The values of the sequences whose names come to the place numbered <paramref name="at"/> and end there - each put in
    /// by its names and then <paramref name="end"/>, which no name is - in ordinal order; none where none does.
    /// </summary>
    public ImmutableSortedSet<string> Ending(int at, string end) => _below.TryGetValue((at, end), out var ended) ? _values[ended] : None;

    /// <summary>Every place but the one every sequence begins at, with the place above it and the name it adds: a walk of them all.</summary>
    public IEnumerable<(int Place, int Above, string Name)> Places => _below.Pairs.Select(pair => (pair.Value, pair.Key.Above, pair.Key.Name));

    /// <summary>A builder of the tree made from this one by values put in and taken out, which shares all it does not change.</summary>
    public Builder ToBuilder() => new(_below.ToBuilder(), _values.ToBuilder(), _counts.ToBuilder(), _next, Characters);

    /// <summary>The changes of a tree under way: each a step, in the depth of its persistent maps, never a copy of the rest.</summary>
    internal sealed class Builder(
        KeptTable<(int Above, string Name), int>.Builder below,
        KeptTable<int, ImmutableSortedSet<string>>.Builder values,
        KeptCounts<(int Above, string Name, string Value)>.Builder counts,
        int next,
        long characters)
    {
        /// <summary>
        /// Puts <paramref name="value"/> in by <paramref name="names"/>: in the values of each place they come to, made where
        /// none is, a step a name. Each place whose values it changed is told to <paramref name="altered"/> by its values
        /// key, with its standing key where it made the place; a place the value's names came to before counts it once more.
        /// </summary>
        public void Put(IReadOnlyList<string> names, string value, Action<string> altered)
        {
            var at = Top;

            foreach (var name in names)
            {
                Work.Step();

                if (!below.TryGetValue((at, name), out var place))
                {
                    place = next++;
                    below.Set((at, name), place);
                    characters += name.Length;
                    altered(Stands(at, name));
                }

                // Where the value came to the place: its names came to it no more before.
                if (counts.Add((at, name, value)))
                {
                    values.Set(place, (values.TryGetValue(place, out var held) ? held : None).Add(value));
                    altered(Values(place));
                }

                at = place;
            }
        }

        /// <summary>
        /// Takes <paramref name="value"/>, put in by <paramref name="names"/> before, out of each place they come to, a step a
        /// name: out of the values of a place its names come to once only, a place left with none taken out and its number
        /// never given again. Each place whose values it changed is told to <paramref name="altered"/> by its values key,
        /// with its standing key where it took the place out. A place below another holds no value the other does not, so
        /// none is left below a place taken out once the names below it are walked too.
        /// </summary>
        /// <exception cref="InvalidOperationException">
        /// A name comes to no place, or to one its value's names came to fewer times than they are taken out by: what takes it
        /// out never put it in (<see cref="KeptCounts.Moved"/>).
        /// </exception>
        public void Take(IReadOnlyList<string> names, string value, Action<string> altered)
        {
            var at = Top;

            foreach (var name in names)
            {
                Work.Step();

                // A take where the value's names never came - none where no value's do, for a place stands only while some
                // value's names come to it - is refused by the one count rule; so the place stands once the count moved.
                var went = counts.Remove((at, name, value));
                var place = below[(at, name)];

                if (went)
                {
                    var held = values[place].Remove(value);

                    if (held.IsEmpty)
                    {
                        values.Remove(place);
                        below.Remove((at, name));
                        characters -= name.Length;
                        altered(Stands(at, name));
                    }
                    else
                    {
                        values.Set(place, held);
                    }

                    altered(Values(place));
                }

                at = place;
            }
        }

        /// <summary>The tree as the changes left it.</summary>
        public KeptPrefixes ToImmutable() => new(below.ToImmutable(), values.ToImmutable(), counts.ToImmutable(), next, characters);
    }
}
