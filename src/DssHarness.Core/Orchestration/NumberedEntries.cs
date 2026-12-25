using System.Collections.Immutable;

namespace DssHarness.Core.Orchestration;

/// <summary>
/// The entries of one kind of a run's record, each numbered by its id from 1 in the order first written - a fold's
/// <c>f&lt;n&gt;</c>, an update's <c>u&lt;n&gt;</c> - so the entry of an id is at the place the id says, and is found there
/// without looking at another. The one rule of such a list, for a record read whole and for one change of it.
/// </summary>
/// <typeparam name="T">The entry.</typeparam>
/// <param name="prefix">What the ids of the kind begin with (<see cref="OrchestrationRules.PlaceOf"/>).</param>
internal sealed class NumberedEntries<T>(string prefix)
    where T : class, IRecordEntry
{
    /// <summary>The entry of <paramref name="id"/> among <paramref name="held"/>; null where it holds none.</summary>
    /// <param name="held">The entries, in their order.</param>
    /// <param name="id">The id.</param>
    public T? Of(IReadOnlyList<T> held, string? id)
        => OrchestrationRules.PlaceOf(id, prefix) is { } n && n <= held.Count && held[n - 1] is { } entry && string.Equals(entry.Id, id, StringComparison.Ordinal)
            ? entry
            : null;

    /// <summary>Where each of <paramref name="put"/>, none of them out of order, stands in the list it is put in, from 0 (<see cref="EntryIndex{T, TKey}.With"/>).</summary>
    /// <param name="put">The entries made or changed.</param>
    public IEnumerable<int> PlacesOf(IReadOnlyList<T> put) => put.Select(entry => OrchestrationRules.PlaceOf(entry.Id, prefix)!.Value - 1);

    /// <summary>
    /// The first of <paramref name="put"/> that may not be put into <paramref name="held"/>: one whose id is neither that of
    /// an entry there, whose place it takes, nor the next after them all, or is put twice at once; null where each may.
    /// </summary>
    /// <param name="held">The entries, in their order.</param>
    /// <param name="put">The entries made or changed, each whole, in order.</param>
    public T? OutOfOrder(IReadOnlyList<T> held, IReadOnlyList<T> put)
    {
        var count = held.Count;
        var changed = new HashSet<int>();

        foreach (var entry in put)
        {
            if (OrchestrationRules.PlaceOf(entry.Id, prefix) is not { } n || n > count + 1 || !changed.Add(n))
            {
                return entry;
            }

            count = Math.Max(count, n);
        }

        return null;
    }

    /// <summary>
    /// <paramref name="held"/> with each of <paramref name="put"/> in it, none of them out of order
    /// (<see cref="OutOfOrder"/>): over the entry of its id, or after the last. Costs the entries put, however many are held.
    /// </summary>
    /// <param name="held">The entries, in their order.</param>
    /// <param name="put">The entries made or changed, each whole, in order.</param>
    public IReadOnlyList<T> With(IReadOnlyList<T> held, IReadOnlyList<T> put)
    {
        if (put.Count == 0)
        {
            return held;
        }

        var entries = (held as ImmutableList<T> ?? [.. held]).ToBuilder();

        foreach (var (at, entry) in PlacesOf(put).Zip(put))
        {
            if (at == entries.Count)
            {
                entries.Add(entry);
            }
            else
            {
                entries[at] = entry;
            }
        }

        return entries.ToImmutable();
    }

    /// <summary>
    /// What <paramref name="now"/> holds that <paramref name="before"/> does not: each entry added or changed, in order
    /// (<see cref="RecordEntries{T}.PutSince"/>).
    /// </summary>
    /// <param name="before">The entries before.</param>
    /// <param name="now">The entries as their owner holds them.</param>
    /// <exception cref="InvalidOperationException">An entry of <paramref name="before"/> is gone: the entries of such a list are never taken out.</exception>
    public IReadOnlyList<T> Since(IReadOnlyList<T> before, IReadOnlyList<T> now) => RecordEntries<T>.Over(now).PutSince(RecordEntries<T>.Over(before));
}
