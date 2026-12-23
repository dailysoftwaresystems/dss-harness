namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// An answer kept for each entry of a list - its place in the list - made again alone as what it read turns: each answer
/// is made by one rule, which says each thing it reads as it reads it (<see cref="Read"/>); a thing told turned
/// (<see cref="Turned(object)"/>) has each entry that read it made again at the next look (<see cref="Refresh"/>), and an
/// entry told turned itself - a new one, or one changed - is made again there too. So a look costs the entries whose reads
/// turned and what each reads, never every entry, and an answer that read nothing that turned stands as it was made. It
/// decides nothing: a thing the rule reads and nothing tells turned leaves an answer stale, which a reading of every answer
/// from nothing beside it says.
/// </summary>
/// <typeparam name="TAnswer">What the rule answers of one entry; null for nothing.</typeparam>
/// <param name="make">The rule: the answer for an entry, by its place, each thing it reads said as it reads it.</param>
internal sealed class FlowReadsKept<TAnswer>(Func<int, TAnswer?> make)
    where TAnswer : class
{
    /// <summary>The answer kept for each entry, by its place; null where it has none, or was never made.</summary>
    private readonly List<TAnswer?> _answers = [];

    /// <summary>What each entry's answer read as it was last made, by its place; null where it was never made.</summary>
    private readonly List<HashSet<object>?> _reads = [];

    /// <summary>The entries whose answer read each thing as it was last made.</summary>
    private readonly Dictionary<object, HashSet<int>> _readers = [];

    /// <summary>The entries to make again at the next look: each told turned itself.</summary>
    private readonly HashSet<int> _due = [];

    /// <summary>The things told turned since the last look: each entry that read one is made again there.</summary>
    private readonly HashSet<object> _turned = [];

    /// <summary>What the answer being made has read so far; null while none is made.</summary>
    private HashSet<object>? _reading;

    /// <summary>
    /// Whether an answer is being made now: what the rule reads is then said as it is read (<see cref="Read"/>), so nothing
    /// the rule asks may answer from what was kept of a read it would not say.
    /// </summary>
    public bool Making => _reading is not null;

    /// <summary>The answer kept for the entry at <paramref name="entry"/>; null where it has none, or was never made.</summary>
    /// <param name="entry">The entry's place.</param>
    public TAnswer? this[int entry] => entry < _answers.Count ? _answers[entry] : null;

    /// <summary>Says that the answer being made reads <paramref name="thing"/>; nothing while none is made.</summary>
    /// <param name="thing">What it reads: a thing some change of the run is told turned by.</param>
    public void Read(object thing)
    {
        if (_reading is { } reading)
        {
            Work.Step();
            _ = reading.Add(thing);
        }
    }

    /// <summary>Has every entry whose answer read <paramref name="thing"/> made again at the next look.</summary>
    /// <param name="thing">What turned.</param>
    public void Turned(object thing)
    {
        Work.Step();
        _ = _turned.Add(thing);
    }

    /// <summary>Has the entry at <paramref name="entry"/> made again at the next look: it is new, or it changed.</summary>
    /// <param name="entry">The entry's place.</param>
    public void Turned(int entry)
    {
        Work.Step();
        _ = _due.Add(entry);
    }

    /// <summary>
    /// Makes again the answer of every entry told turned, and of every one that read a thing told turned, since the last
    /// look, each once and in the order of their places.
    /// </summary>
    /// <returns>Each entry made again, with the answer it had and the one it has now.</returns>
    public List<(int Entry, TAnswer? Was, TAnswer? Now)> Refresh()
    {
        foreach (var thing in Work.Each(_turned))
        {
            if (_readers.TryGetValue(thing, out var readers))
            {
                foreach (var entry in Work.Each(readers))
                {
                    _ = _due.Add(entry);
                }
            }
        }

        _turned.Clear();
        var due = new List<int>(_due);
        _due.Clear();
        due.Sort();
        var made = new List<(int Entry, TAnswer? Was, TAnswer? Now)>(due.Count);

        foreach (var entry in Work.Each(due))
        {
            while (_answers.Count <= entry)
            {
                _answers.Add(null);
                _reads.Add(null);
            }

            foreach (var thing in Work.Each(_reads[entry] ?? []))
            {
                if (_readers.TryGetValue(thing, out var readers) && readers.Remove(entry) && readers.Count == 0)
                {
                    _ = _readers.Remove(thing);
                }
            }

            var reading = _reading = [];
            TAnswer? now;

            try
            {
                now = make(entry);
            }
            finally
            {
                _reading = null;
            }

            _reads[entry] = reading;

            foreach (var thing in Work.Each(reading))
            {
                if (!_readers.TryGetValue(thing, out var readers))
                {
                    _readers[thing] = readers = [];
                }

                _ = readers.Add(entry);
            }

            made.Add((entry, _answers[entry], now));
            _answers[entry] = now;
        }

        return made;
    }
}
