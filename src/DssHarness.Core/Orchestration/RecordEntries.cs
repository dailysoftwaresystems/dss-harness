using System.Collections;
using System.Collections.Immutable;
using System.Text.Json;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Orchestration;

/// <summary>One entry of a record of a run, which the record holds once under its id.</summary>
public interface IRecordEntry
{
    /// <summary>The entry's id.</summary>
    string Id { get; }

    /// <summary>
    /// Whether a record writes the same of this entry and of <paramref name="other"/>, another object under its id: the same
    /// text, as a line of it is written. An entry that is never written as it is says by what else the two are told apart.
    /// </summary>
    /// <param name="other">The other entry of this id.</param>
    bool IsWrittenAs(IRecordEntry other)
    {
        ArgumentNullException.ThrowIfNull(other);

        return string.Equals(Written(this), Written(other), StringComparison.Ordinal);

        static string Written(IRecordEntry entry) => JsonSerializer.Serialize(entry, entry.GetType(), JsonStateFile.LineOptions);
    }
}

/// <summary>
/// The entries of a record of a run as its owner holds them, by value, in the order each was first put: each found by its
/// id, and put, put again or taken out at a cost the others never add to. It knows in which order its entries were changed,
/// so what differs from any value of it before is told by those changes alone (<see cref="Since"/>), however much the two
/// hold - which is what its record writes.
/// </summary>
/// <typeparam name="T">The entry.</typeparam>
internal sealed class RecordEntries<T> : IReadOnlyList<T>
    where T : class, IRecordEntry
{
    private static readonly IComparer<Held> ByPlace = Comparer<Held>.Create((one, other) => one.Place.CompareTo(other.Place));

    /// <summary>Every entry where its id was first put, in that order.</summary>
    private readonly ImmutableList<Held> _entries;

    /// <summary>The place of each entry, by its id.</summary>
    private readonly ImmutableDictionary<string, long> _places;

    /// <summary>The id of each entry put or taken out, in the order it was: one for each change made of it.</summary>
    private readonly ImmutableList<string> _changes;

    /// <summary>The place the next id first put takes.</summary>
    private readonly long _next;

    /// <summary>What each value made of another by a change shares with it.</summary>
    private readonly Descent _descent;

    private RecordEntries(ImmutableList<Held> entries, ImmutableDictionary<string, long> places, ImmutableList<string> changes, long next, Descent descent)
    {
        _entries = entries;
        _places = places;
        _changes = changes;
        _next = next;
        _descent = descent;
    }

    /// <summary>The entries of a record before any: the first value of another record's than every other's.</summary>
    public static RecordEntries<T> None()
        => new([], ImmutableDictionary.Create<string, long>(StringComparer.Ordinal), [], 0, new Descent());

    /// <summary><paramref name="entries"/> as its owner holds them, or, where they are another list, those entries put in their order.</summary>
    /// <param name="entries">The entries of a record, each id once.</param>
    public static RecordEntries<T> Over(IEnumerable<T> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return entries as RecordEntries<T> ?? None().With([], entries);
    }

    /// <inheritdoc/>
    public int Count => _entries.Count;

    /// <inheritdoc/>
    public T this[int index] => _entries[index].Entry;

    /// <summary>The entry of <paramref name="id"/>; null where none has it.</summary>
    /// <param name="id">The id.</param>
    public T? Of(string id) => _places.TryGetValue(id, out var place) ? _entries[At(_entries, place)].Entry : null;

    /// <summary>The entry of <paramref name="id"/> among <paramref name="held"/>: found where the list is held so, else looked for; null where none has it.</summary>
    /// <param name="held">The entries of a record.</param>
    /// <param name="id">The id.</param>
    public static T? Of(IReadOnlyList<T> held, string id)
    {
        ArgumentNullException.ThrowIfNull(held);
        return held is RecordEntries<T> entries ? entries.Of(id) : held.FirstOrDefault(entry => string.Equals(entry.Id, id, StringComparison.Ordinal));
    }

    /// <summary>Where each of <paramref name="entries"/>, all of them held, stands here, from 0 (<see cref="EntryIndex{T, TKey}.With"/>): the same for good, where no entry is ever taken out.</summary>
    /// <param name="entries">The entries.</param>
    public IEnumerable<int> PlacesOf(IEnumerable<T> entries) => entries.Select(entry => At(_entries, _places[entry.Id]));

    /// <summary>
    /// The place the entry of <paramref name="id"/> took as it was first put, or put again after it was taken out: the
    /// order the entries were put in, for good - a place taken out stays below every place put after it; null where none
    /// has it.
    /// </summary>
    /// <param name="id">The id.</param>
    public long? PlaceOf(string id) => _places.TryGetValue(id, out var place) ? place : null;

    /// <summary>These with <paramref name="entry"/> in the place of the entry of its id, or after every other where none has it.</summary>
    /// <param name="entry">The entry.</param>
    public RecordEntries<T> Put(T entry) => With([], [entry]);

    /// <summary>These without the entry of <paramref name="id"/>; these themselves where none has it.</summary>
    /// <param name="id">The id.</param>
    public RecordEntries<T> Without(string id) => With([id], []);

    /// <summary>
    /// These with the entry of each id of <paramref name="without"/> taken out, and then each of <paramref name="put"/> in
    /// the place of the entry of its id, or after every other where none has it: one step for each of them.
    /// </summary>
    /// <param name="without">The ids.</param>
    /// <param name="put">The entries, in their order.</param>
    public RecordEntries<T> With(IEnumerable<string> without, IEnumerable<T> put)
    {
        ArgumentNullException.ThrowIfNull(without);
        ArgumentNullException.ThrowIfNull(put);

        var entries = _entries.ToBuilder();
        var places = _places.ToBuilder();
        var changes = _changes.ToBuilder();
        var next = _next;

        foreach (var id in without)
        {
            if (places.Remove(id, out var place))
            {
                Work.Step();
                entries.RemoveAt(At(entries, place));
                changes.Add(id);
            }
        }

        foreach (var entry in put)
        {
            Work.Step();

            if (places.TryGetValue(entry.Id, out var place))
            {
                entries[At(entries, place)] = new Held(place, entry);
            }
            else
            {
                places.Add(entry.Id, next);
                entries.Add(new Held(next, entry));
                next++;
            }

            changes.Add(entry.Id);
        }

        return changes.Count == _changes.Count
            ? this
            : new(entries.ToImmutable(), places.ToImmutable(), changes.ToImmutable(), next, _descent.Of(_changes.Count, changes.Count));
    }

    /// <summary>
    /// What these hold that <paramref name="before"/> do not: each id to take out of them, then each entry to put, in the
    /// order they stand here, which make them these. Told by the changes made since where these were made of them, one step for each -
    /// else, as for the entries a file was read as, by the two compared entry by entry, each by what its record writes of it,
    /// so that nothing a write left unsaid stays so.
    /// </summary>
    /// <param name="before">The entries before.</param>
    public (IReadOnlyList<string> TakenOut, IReadOnlyList<T> Put) Since(RecordEntries<T> before)
    {
        ArgumentNullException.ThrowIfNull(before);

        if (!ReferenceEquals(_descent, before._descent) || before._changes.Count > _changes.Count)
        {
            return Beside(before);
        }

        List<string> takenOut = [];
        List<Held> put = [];
        var met = new HashSet<string>(StringComparer.Ordinal);

        for (var change = before._changes.Count; change < _changes.Count; change++)
        {
            Work.Step();
            var id = _changes[change];

            if (!met.Add(id))
            {
                continue;
            }

            var stands = _places.TryGetValue(id, out var place);

            // One taken out and put again since stands after every other: it is taken out of its place first.
            if (before._places.TryGetValue(id, out var was) && (!stands || was != place))
            {
                takenOut.Add(id);
            }

            if (stands)
            {
                put.Add(_entries[At(_entries, place)]);
            }
        }

        put.Sort(ByPlace);
        return (takenOut, [.. put.Select(held => held.Entry)]);
    }

    /// <summary>As <see cref="Since"/>, of a list no entry is ever taken out of: each entry added to <paramref name="before"/>, or changed, in order.</summary>
    /// <param name="before">The entries before.</param>
    /// <exception cref="InvalidOperationException">An entry of <paramref name="before"/> is gone, or stands in another place.</exception>
    public IReadOnlyList<T> PutSince(RecordEntries<T> before)
    {
        var (takenOut, put) = Since(before);

        return takenOut is [var gone, ..]
            ? throw new InvalidOperationException($"The entry '{gone}' is gone, and nothing takes an entry out of its record.")
            : put;
    }

    /// <summary>
    /// As <see cref="Since"/>, with nothing known of how the one came from the other: the entries these begin with that
    /// <paramref name="before"/> holds in the same order stay in their places, each put where what is written of it differs;
    /// every other entry <paramref name="before"/> holds is taken out, and every other of these put after them, where it
    /// stands here - so an entry taken out and put again after every other is the one entry said so, never all of them.
    /// Costs the entries of both once.
    /// </summary>
    private (IReadOnlyList<string> TakenOut, IReadOnlyList<T> Put) Beside(RecordEntries<T> before)
    {
        var both = Work.Each(before).Where(entry => _places.ContainsKey(entry.Id)).Select(entry => entry.Id).ToList();
        var stay = new HashSet<string>(StringComparer.Ordinal);
        var next = 0;

        // The longest run these begin with whose entries the other holds in their order: one the other holds before an entry
        // that stays already stands in another order, and is taken out to be put again.
        foreach (var entry in this)
        {
            Work.Step();

            while (next < both.Count && !string.Equals(both[next], entry.Id, StringComparison.Ordinal))
            {
                next++;
            }

            if (next == both.Count)
            {
                break;
            }

            _ = stay.Add(entry.Id);
            next++;
        }

        return (
            [.. before.Select(entry => entry.Id).Where(id => !stay.Contains(id))],
            [.. Work.Each(this).Where(entry => !stay.Contains(entry.Id) || !IsWrittenAs(before.Of(entry.Id)!, entry))]);
    }

    /// <summary>Whether a record writes the same of <paramref name="one"/> and of <paramref name="other"/>, by the entry's own rule (<see cref="IRecordEntry.IsWrittenAs"/>).</summary>
    /// <param name="one">An entry.</param>
    /// <param name="other">Another of its id.</param>
    public static bool IsWrittenAs(T one, T other) => ReferenceEquals(one, other) || one.IsWrittenAs(other);

    /// <inheritdoc/>
    public IEnumerator<T> GetEnumerator() => _entries.Select(held => held.Entry).GetEnumerator();

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    private static int At(ImmutableList<Held> entries, long place) => entries.BinarySearch(new Held(place, null!), ByPlace);

    private static int At(ImmutableList<Held>.Builder entries, long place) => entries.BinarySearch(new Held(place, null!), ByPlace);

    /// <summary>One entry in its place.</summary>
    /// <param name="Place">The place its id took as it was first put.</param>
    /// <param name="Entry">The entry.</param>
    private readonly record struct Held(long Place, T Entry);

    /// <summary>
    /// The values made one of the other, each by the changes after the one before: so of two of them the one of fewer
    /// changes is always what the other was. A value made of one that another was made of already begins a descent of its own.
    /// </summary>
    private sealed class Descent
    {
        private long _changes;

        /// <summary>The descent of a value of <paramref name="now"/> changes made of one of <paramref name="before"/>: this, where that is the newest of it.</summary>
        /// <param name="before">How many changes were made of the value it is made of.</param>
        /// <param name="now">How many were made of it.</param>
        public Descent Of(long before, long now)
            => Interlocked.CompareExchange(ref _changes, now, before) == before ? this : new Descent { _changes = now };
    }
}
