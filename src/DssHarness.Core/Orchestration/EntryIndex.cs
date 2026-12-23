using System.Collections.Immutable;

namespace DssHarness.Core.Orchestration;

/// <summary>
/// The entries of a list of a run's record, each found by what it is asked for by - the folds of an agent, those that name
/// a path - without looking at another: by value, as the list is, and carried on with it (<see cref="With"/>), so a change
/// of the record costs what its own entries are found by, and what one question costs follows what it finds, however long
/// the run. One list is found by several kinds of key at once, each key saying its kind.
/// </summary>
/// <typeparam name="T">The entry.</typeparam>
/// <typeparam name="TKey">What an entry is found by.</typeparam>
internal sealed class EntryIndex<T, TKey>
    where TKey : notnull
{
    private readonly IReadOnlyList<T> _held;
    private readonly Func<T, IEnumerable<TKey>> _keysOf;

    /// <summary>What the keys of an entry are read by beside the entry itself; null where they are its own.</summary>
    private readonly object? _by;

    /// <summary>Where the entries found by each key stand in the list, from 0; a key none is found by is not there.</summary>
    private readonly ImmutableDictionary<TKey, ImmutableSortedSet<int>> _places;

    private EntryIndex(IReadOnlyList<T> held, Func<T, IEnumerable<TKey>> keysOf, object? by, ImmutableDictionary<TKey, ImmutableSortedSet<int>> places)
    {
        _held = held;
        _keysOf = keysOf;
        _by = by;
        _places = places;
    }

    /// <summary>The index of <paramref name="held"/>, every entry of it read once.</summary>
    /// <param name="held">The entries, in their order.</param>
    /// <param name="keysOf">Each key an entry is found by.</param>
    /// <param name="by">What <paramref name="keysOf"/> reads an entry's keys by beside the entry itself; null where they are its own.</param>
    public static EntryIndex<T, TKey> Over(IReadOnlyList<T> held, Func<T, IEnumerable<TKey>> keysOf, object? by = null)
    {
        ArgumentNullException.ThrowIfNull(held);
        ArgumentNullException.ThrowIfNull(keysOf);

        var places = ImmutableDictionary.CreateBuilder<TKey, ImmutableSortedSet<int>>();
        var place = 0;

        foreach (var entry in held)
        {
            Put(places, place++, [], [.. keysOf(entry)]);
        }

        return new(held, keysOf, by, places.ToImmutable());
    }

    /// <summary>Whether the keys of an entry are read by <paramref name="by"/>, that very one, beside the entry itself.</summary>
    /// <param name="by">What they are read by; null where they are the entry's own.</param>
    public bool IsBy(object? by) => ReferenceEquals(_by, by);

    /// <summary>
    /// The index of <paramref name="now"/>, which holds what this one's list does but at the places <paramref name="changed"/>:
    /// each of them read, and no other - nor the keys of one that hands back the very list of keys the entry before it did,
    /// for it is found by what that one was: an entry of many keys that carries them on costs nothing of them at a change that
    /// touched none.
    /// </summary>
    /// <param name="now">The entries, in their order.</param>
    /// <param name="changed">The place of each entry that is another, or is there only now, from 0.</param>
    public EntryIndex<T, TKey> With(IReadOnlyList<T> now, IEnumerable<int> changed)
    {
        ArgumentNullException.ThrowIfNull(now);
        ArgumentNullException.ThrowIfNull(changed);

        var places = _places.ToBuilder();

        foreach (var place in changed)
        {
            IEnumerable<TKey> before = place < _held.Count ? _keysOf(_held[place]) : [];
            var keys = _keysOf(now[place]);

            if (!ReferenceEquals(before, keys))
            {
                Put(places, place, [.. before], [.. keys]);
            }
        }

        return new(now, _keysOf, _by, places.ToImmutable());
    }

    /// <summary>Every entry found by any of <paramref name="keys"/>, and the last found by each of <paramref name="newestOf"/>: each once, in the order of the list.</summary>
    /// <param name="keys">The keys every entry of which is asked for.</param>
    /// <param name="newestOf">The keys the last entry of which alone is.</param>
    public IReadOnlyList<T> Of(IEnumerable<TKey> keys, IEnumerable<TKey>? newestOf = null)
    {
        ArgumentNullException.ThrowIfNull(keys);

        var places = new SortedSet<int>(keys.SelectMany(key => _places.GetValueOrDefault(key) ?? []));

        foreach (var key in newestOf ?? [])
        {
            if (_places.TryGetValue(key, out var found))
            {
                places.Add(found.Max);
            }
        }

        return [.. Work.Each(places).Select(place => _held[place])];
    }

    /// <summary>How many entries <paramref name="key"/> finds, in one look, whatever the list holds.</summary>
    /// <param name="key">The key.</param>
    public int Count(TKey key)
    {
        Work.Step();
        return _places.GetValueOrDefault(key)?.Count ?? 0;
    }

    /// <summary>Every entry found by <paramref name="key"/>, the last of the list first, each looked at only as it is asked for.</summary>
    /// <param name="key">The key.</param>
    public IEnumerable<T> NewestFirst(TKey key)
        => Work.Each(_places.GetValueOrDefault(key)?.Reverse() ?? []).Select(place => _held[place]);

    /// <summary>Puts what stands at <paramref name="place"/> where <paramref name="now"/> finds it, and no more where only <paramref name="before"/> did.</summary>
    private static void Put(ImmutableDictionary<TKey, ImmutableSortedSet<int>>.Builder places, int place, HashSet<TKey> before, HashSet<TKey> now)
    {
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
    }
}

/// <summary>
/// The index of a list a record holds, kept beside it from the first time it is asked for, and carried on by each change
/// of the record: no part of what the record is, so two that hold the same are the same whichever was asked. What a change
/// makes or changes is read at the next question, by what that question reads keys by: a change never reads its entries'
/// keys by what an earlier question read them by - a reader of the run's instances that may not hold the instance a new
/// entry names - so the index is carried on to what the asker holds, each changed entry read once however many changes
/// come between two questions.
/// </summary>
/// <typeparam name="T">The entry.</typeparam>
/// <typeparam name="TKey">What an entry is found by.</typeparam>
internal struct KeptIndex<T, TKey> : IEquatable<KeptIndex<T, TKey>>
    where TKey : notnull
{
    /// <summary>
    /// What is kept, whole, behind the one reference: read once by each question and each change, and put in the place of
    /// what was there in one write - so two that ask at once, or one that asks as the record changes, each read an index
    /// with the changes that are its own, and the loser of the two costs one more reading of what it read, never an index
    /// of one with the changes of another. Null where none was asked for yet.
    /// </summary>
    private Kept? _kept;

    /// <summary>
    /// The index of <paramref name="held"/>: the one kept, where it is of that very list - each entry changed since read
    /// now, once - and its keys are read by the same, else one made of it, and kept.
    /// </summary>
    /// <param name="held">The list the record holds.</param>
    /// <param name="keysOf">Each key an entry is found by.</param>
    /// <param name="by">What <paramref name="keysOf"/> reads an entry's keys by beside the entry itself; null where they are its own.</param>
    public EntryIndex<T, TKey> Of(IReadOnlyList<T> held, Func<T, IEnumerable<TKey>> keysOf, object? by = null)
    {
        var kept = Volatile.Read(ref _kept);
        var ofHeld = kept is not null && kept.Index.IsBy(by) && ReferenceEquals(kept.Now, held) ? kept : null;

        if (ofHeld is { Changed.IsEmpty: true })
        {
            return ofHeld.Index;
        }

        var index = ofHeld is null ? EntryIndex<T, TKey>.Over(held, keysOf, by) : ofHeld.Index.With(held, ofHeld.Changed);
        Volatile.Write(ref _kept, new(index, held, []));
        return index;
    }

    /// <summary>
    /// What is kept beside a record that holds <paramref name="now"/> where this one held <paramref name="before"/>: its
    /// index carried on, the places <paramref name="changed"/> read at the next question (<see cref="Of"/>); none where none
    /// was asked for yet.
    /// </summary>
    /// <param name="before">The list before the change.</param>
    /// <param name="now">The list after it.</param>
    /// <param name="changed">The place of each entry the change made or changed, from 0.</param>
    public readonly KeptIndex<T, TKey> With(IReadOnlyList<T> before, IReadOnlyList<T> now, IEnumerable<int> changed)
        => _kept is { } kept && ReferenceEquals(kept.Now, before)
            ? new() { _kept = new(kept.Index, now, kept.Changed.Union(changed)) }
            : default;

    /// <inheritdoc/>
    public readonly bool Equals(KeptIndex<T, TKey> other) => true;

    /// <inheritdoc/>
    public override readonly bool Equals(object? obj) => obj is KeptIndex<T, TKey>;

    /// <inheritdoc/>
    public override readonly int GetHashCode() => 0;

    /// <summary>An index, the list it is to find, and what of that list it has not read: one whole, which nothing changes once it is made.</summary>
    /// <param name="Index">The index, of the list as it was last read.</param>
    /// <param name="Now">The list the record holds now, which <paramref name="Index"/> finds but at the places <paramref name="Changed"/>.</param>
    /// <param name="Changed">The place of each entry changes made or changed since <paramref name="Index"/> was made, from 0, not read yet; none where it is of that very list.</param>
    private sealed record Kept(EntryIndex<T, TKey> Index, IReadOnlyList<T> Now, ImmutableHashSet<int> Changed);
}
