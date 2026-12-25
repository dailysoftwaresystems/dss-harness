namespace DssHarness.Core.Walks;

/// <summary>
/// Answers made once each by readings that ask this store for others as they are made, where the store must not be asked by a
/// call inside a call: each key is read for what it asks for first, and the keys are then answered from the innermost out, so
/// however long a chain of them is, no stack is as deep as it.
/// </summary>
/// <remarks>
/// <para>
/// A thread's stack is gone through whole by every collection the runtime makes while it stands, so a recursion as deep as its
/// input takes time that grows faster than its depth, though the steps it counts grow evenly. So a reading runs twice: once to
/// tell the keys it asks for - each answered with nothing known where it has no answer yet - and once with all of them answered.
/// What a reading asks for the first time must be all it asks for, however it is answered; a key it asks for only the second
/// time is answered inside it - save where that key's own ring would take in what the ring being read holds open, which
/// <see cref="JoinedRing{TSelf, TAsked}"/> refuses as a fault (<see cref="InvalidOperationException"/>), never answered.
/// </para>
/// <para>
/// Keys that all ask for one another (<see cref="Components"/>) have no innermost: each begins as their ring says
/// (<see cref="IAskedRing{TAnswer}"/>), each is read with those once, and the ring closes them all from what was read. So each key is
/// read twice, in a ring and out of one, and what one of them holds reaches each that asks for it, whichever was asked first.
/// </para>
/// <para>One store serves one walker at a time: it is not safe for use from several threads at once.</para>
/// </remarks>
/// <typeparam name="TKey">What is answered.</typeparam>
/// <typeparam name="TAnswer">The answer.</typeparam>
/// <param name="none">Nothing known: what a key is answered while a reading is run for what it asks for.</param>
/// <param name="ring">Makes what answers one set of keys that all ask for one another.</param>
/// <param name="comparer">What makes two keys one; the key's own equality where none is given.</param>
public sealed class AskedOnce<TKey, TAnswer>(TAnswer none, Func<IAskedRing<TAnswer>> ring, IEqualityComparer<TKey>? comparer = null)
    where TKey : notnull
{
    private readonly Dictionary<TKey, TAnswer> _answers = new(comparer);

    /// <summary>How each key asked for and not answered yet is read.</summary>
    private readonly Dictionary<TKey, Func<TAnswer>> _readings = new(comparer);

    /// <summary>The keys the one being read asks for, while it is read for them; <see langword="null"/> while none is.</summary>
    private List<TKey>? _asks;

    /// <summary>
    /// <paramref name="key"/>'s answer, as <paramref name="reading"/> reads it; nothing known yet, the key noted, where another is
    /// being read for what it asks for.
    /// </summary>
    /// <remarks>Where a reading throws, the exception goes on and what was not answered yet is read afresh at its next ask.</remarks>
    /// <param name="key">The key.</param>
    /// <param name="reading">Reads it, asking here for each key it is made of.</param>
    public TAnswer Of(TKey key, Func<TAnswer> reading)
    {
        ArgumentNullException.ThrowIfNull(reading);

        if (_answers.TryGetValue(key, out var kept))
        {
            return kept;
        }

        _ = _readings.TryAdd(key, reading);

        if (_asks is { } noted)
        {
            noted.Add(key);
            return none;
        }

        var asks = new Dictionary<TKey, IReadOnlyList<TKey>>(comparer);

        foreach (var set in Components.Of([key], asked => asks[asked] = AskedBy(asked), comparer))
        {
            Answer(set, asks);
        }

        return _answers[key];
    }

    /// <summary>The keys without an answer yet that <paramref name="key"/>'s reading asks for, in its order.</summary>
    private List<TKey> AskedBy(TKey key)
    {
        // Answered since it was met, by a reading that asked for it only once it was answered itself: it asks for nothing more.
        if (_answers.ContainsKey(key))
        {
            return [];
        }

        var asks = _asks = [];

        try
        {
            _ = _readings[key]();
        }
        finally
        {
            _asks = null;
        }

        return asks;
    }

    /// <summary>Answers each of <paramref name="set"/>, a key alone or keys that all ask for one another, every other key they ask for answered.</summary>
    /// <param name="set">The keys, in the order they were met.</param>
    /// <param name="asks">What each asks for.</param>
    private void Answer(IReadOnlyList<TKey> set, Dictionary<TKey, IReadOnlyList<TKey>> asks)
    {
        set = [.. set.Where(key => !_answers.ContainsKey(key))];

        foreach (var key in set)
        {
            _answers[key] = none;
        }

        var answered = false;

        try
        {
            if (set is [var alone] && !Work.Each(asks[alone]).Contains(alone, comparer))
            {
                // One step for each reading of a key with what it asks for answered.
                Work.Step();
                _answers[alone] = _readings[alone]();
            }
            else if (set.Count > 0)
            {
                var closing = ring();
                var read = new List<TAnswer>(set.Count);

                foreach (var key in set)
                {
                    _answers[key] = closing.Begin();
                }

                foreach (var key in set)
                {
                    Work.Step();
                    read.Add(_readings[key]());
                }

                foreach (var (key, answer) in set.Zip(closing.Close(read)))
                {
                    _answers[key] = answer;
                }
            }

            answered = true;
        }
        finally
        {
            foreach (var key in set)
            {
                _ = _readings.Remove(key);
                _ = asks.Remove(key);

                if (!answered)
                {
                    _ = _answers.Remove(key);
                }
            }
        }
    }
}
