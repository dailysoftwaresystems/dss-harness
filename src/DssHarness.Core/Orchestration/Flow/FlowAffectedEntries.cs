namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The run's record of affected tests as the engine holds it (<see cref="FlowAffectedTests"/>): each entry under its key, in
/// the order each key was first written, found by its key and by its owner - the work item it holds the units of, as the
/// run's steps read its work items now (<see cref="FlowAffectedTests.OwnerAmong"/>) - so a lookup costs one step and a read
/// of an item's entries one step for each of them, never the whole record: the one owner of where an entry stands. Owners
/// are kept as the run's work items are found one (<see cref="Joined"/>): the item holding fewer entries joins the one
/// holding more, under the item that stands for both, so no entry moves more often than the logarithm of the entries'
/// count. Each result a step keeps takes its place in the record's own order after every result the record holds
/// (<see cref="NextOrder"/>), kept as entries are put and never sought among them. The entries are held by value
/// (<see cref="RecordEntries{T}"/>), so the record is handed on whole at no cost and written by what changed of it; and a
/// step's runner is handed them by value too, found by what a red test's proof asks by (<see cref="Kept"/>).
/// </summary>
internal sealed class FlowAffectedEntries
{
    /// <summary>Entries in the order each key was first written.</summary>
    private static readonly IComparer<Held> InOrder = Comparer<Held>.Create((one, other) => one.Written.CompareTo(other.Written));

    /// <summary>Each entry by its key.</summary>
    private readonly Dictionary<string, Held> _byKey = new(StringComparer.Ordinal);

    /// <summary>Every entry, in the order each key was first written.</summary>
    private RecordEntries<FlowAffectedTests> _entries = RecordEntries<FlowAffectedTests>.None();

    /// <summary>The entries of each work item, by the instance that stands for it (<see cref="FlowItems.ItemOf"/>), in the order each key was first written.</summary>
    private readonly Dictionary<string, SortedSet<Held>> _byOwner = new(StringComparer.Ordinal);

    /// <summary>Where the next key first written stands in the record's order.</summary>
    private long _written;

    /// <summary>How many entries it holds.</summary>
    public int Count => _byKey.Count;

    /// <summary>Every entry, in the order each key was first written, by value: the record whole, for what reads it whole or hands it on to be written.</summary>
    public IReadOnlyList<FlowAffectedTests> All => _entries;

    /// <summary>Every entry as a step's runner is handed them, on its own thread: what they are now, which no later change of them touches.</summary>
    public FlowAffectedKept Kept { get; private set; } = FlowAffectedKept.None;

    /// <summary>
    /// The place in the record's own order of the results a step keeps next: after every result the record holds, whichever
    /// entry holds it, so the greatest place among those it holds is the newest's - which is all that is ever compared. No
    /// place is given twice while these entries stand; one whose results were taken out with their entry may be given again
    /// once a resume has read the record back, for the record says the results it holds alone.
    /// </summary>
    public long NextOrder { get; private set; } = 1;

    /// <summary>The entry under <paramref name="key"/>; <see langword="null"/> where none. One step.</summary>
    /// <param name="key">The key: a work item's instance for the item's own entry, or the key a step filled.</param>
    public FlowAffectedTests? At(string key)
    {
        Work.Step();
        return _byKey.TryGetValue(key, out var held) ? held.Entry : null;
    }

    /// <summary>
    /// The entries of the work item <paramref name="item"/> is of, as <paramref name="items"/> read the run's steps now
    /// (<see cref="FlowAffectedTests.IsOf"/>) - those kept for any instance found one item with it since among them - in the
    /// order each key was first written: one step for each, and none for another item's.
    /// </summary>
    /// <param name="item">The work item, by any instance that carries it.</param>
    /// <param name="items">The run's work items, whose joins this was told of (<see cref="Joined"/>).</param>
    public IReadOnlyList<FlowAffectedTests> Of(string item, FlowItems items)
    {
        Work.Step();
        return items.ItemOf(item) is { } owner && _byOwner.TryGetValue(owner, out var held) ? [.. Work.Each(held).Select(one => one.Entry)] : [];
    }

    /// <summary>
    /// Puts <paramref name="entry"/> under its key: in the place of the entry the key holds, where it holds one, or after
    /// every other; the next result's place in the record's order after each of its results' (<see cref="NextOrder"/>).
    /// Held among the run's instances (<see cref="FlowAffectedTests.Among"/>), so whatever says it names them by their
    /// spellings.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <param name="items">The run's work items, whose joins this was told of (<see cref="Joined"/>).</param>
    public void Put(FlowAffectedTests entry, FlowItems items)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(items);
        Work.Step();

        entry = entry.Among(items.Ids);

        if (_byKey.TryGetValue(entry.Key, out var held))
        {
            Unowned(held, items);
            held.Entry = entry;
        }
        else
        {
            held = new Held(_written++, entry);
            _byKey.Add(entry.Key, held);
        }

        _entries = _entries.Put(entry);
        Kept = Kept.Put(held.Written, entry);
        Owned(held, items);

        foreach (var ran in entry.Ran)
        {
            NextOrder = Math.Max(NextOrder, ran.Order + 1);
        }
    }

    /// <summary>Takes out the entry under <paramref name="key"/>, where it holds one; whether it did.</summary>
    /// <param name="key">The key a step filled.</param>
    /// <param name="items">The run's work items, whose joins this was told of (<see cref="Joined"/>).</param>
    public bool Remove(string key, FlowItems items)
    {
        Work.Step();

        if (!_byKey.Remove(key, out var held))
        {
            return false;
        }

        _entries = _entries.Without(key);
        Kept = Kept.Without(held.Written);
        Unowned(held, items);
        return true;
    }

    /// <summary>
    /// Takes in that the work items <paramref name="first"/> and <paramref name="joined"/> stood for are one item since,
    /// <paramref name="first"/> standing for both (<see cref="FlowItems"/>): the entries of the one holding fewer join those
    /// of the other, one step for each that moves.
    /// </summary>
    /// <param name="first">The instance that stands for the item both are since.</param>
    /// <param name="joined">The instance that stood for the other.</param>
    public void Joined(string first, string joined)
    {
        if (!_byOwner.Remove(joined, out var moving))
        {
            return;
        }

        if (!_byOwner.TryGetValue(first, out var staying))
        {
            _byOwner.Add(first, moving);
            return;
        }

        if (moving.Count > staying.Count)
        {
            (moving, staying) = (staying, moving);
            _byOwner[first] = staying;
        }

        foreach (var held in Work.Each(moving))
        {
            _ = staying.Add(held);
        }
    }

    /// <summary>Puts <paramref name="held"/> among its owner's entries, where it is of a work item.</summary>
    private void Owned(Held held, FlowItems items)
    {
        if (held.Entry.OwnerAmong(items) is not { } owner)
        {
            return;
        }

        if (!_byOwner.TryGetValue(owner, out var of))
        {
            _byOwner.Add(owner, of = new SortedSet<Held>(InOrder));
        }

        _ = of.Add(held);
    }

    /// <summary>Takes <paramref name="held"/> out of its owner's entries, where it is of a work item.</summary>
    private void Unowned(Held held, FlowItems items)
    {
        if (held.Entry.OwnerAmong(items) is { } owner && _byOwner.TryGetValue(owner, out var of) && of.Remove(held) && of.Count == 0)
        {
            _ = _byOwner.Remove(owner);
        }
    }

    /// <summary>One entry where it stands: its key's place in the record's order, and the entry its key holds now.</summary>
    /// <param name="written">Where its key was first written in the record's order.</param>
    /// <param name="entry">The entry.</param>
    private sealed class Held(long written, FlowAffectedTests entry)
    {
        /// <summary>Where its key was first written in the record's order.</summary>
        public long Written { get; } = written;

        /// <summary>The entry its key holds now.</summary>
        public FlowAffectedTests Entry { get; set; } = entry;
    }
}
