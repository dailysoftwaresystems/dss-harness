namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// What a run asks again only once what it waits on turns: each kept under the visits, or the places, whose turn may change
/// its answer, and woken as one of them turns - never asked again at each round of the schedule's decisions while nothing
/// it waits on changed. What is woken is asked again by its owner, which keeps it waiting again, under what it waits on
/// then, where its answer still holds it. The one owner of the keeping; what the owner learns of what woke is its kind's: one
/// that asks only whether something waits (<see cref="FlowAskedWaits{T}"/>) keeps no list of it, one that takes what woke
/// (<see cref="FlowWokenWaits{T}"/>) is told it. One woken through one key waits no more under any: it is let go of every
/// other key it waited under, as it keeps them, so what a key holds is what waits on it now, however often what waited
/// there woke through another - and a key that never turns holds nothing that woke: nothing grows for the run but what
/// waits. Each one kept under a key, each woken, and each key a woken one is let go of, is a step (<see cref="Work.Step"/>):
/// what a wait costs is what turned and the keys of what woke, never the rounds it waited through; a turn nothing waits on
/// is one look in a map.
/// </summary>
/// <typeparam name="T">What waits.</typeparam>
/// <param name="same">Whether two of what waits are the same one.</param>
internal abstract class FlowTurnWaits<T>(IEqualityComparer<T> same)
    where T : notnull
{
    private readonly Dictionary<object, HashSet<T>> _on = new(ReferenceEqualityComparer.Instance);
    /// <summary>What waits, each with the keys it waits under: what a waking lets it go of.</summary>
    private readonly Dictionary<T, List<object>> _waiting = new(same);

    /// <summary>Whether <paramref name="waiter"/> waits, not woken since it was kept waiting.</summary>
    /// <param name="waiter">What may wait.</param>
    public bool Waits(T waiter) => _waiting.ContainsKey(waiter);

    /// <summary>What <paramref name="waiter"/> waits on, each a visit or a place whose turn wakes it; none where it does not wait.</summary>
    /// <param name="waiter">What may wait.</param>
    public IReadOnlyList<object> WaitedOnBy(T waiter) => _waiting.TryGetValue(waiter, out var keys) ? keys : [];

    /// <summary>Whether anything waits: one look, whatever waits.</summary>
    public bool Any => _waiting.Count > 0;

    /// <summary>
    /// Lets go of <paramref name="waiter"/>, which its owner no longer asks of - it waits no more, and is let go of each key it
    /// waited under, a step each (<see cref="Work.Step"/>) - so nothing it waited on wakes it after. One not waiting is one
    /// look in a map.
    /// </summary>
    /// <param name="waiter">What its owner asks no more.</param>
    public void Forget(T waiter)
    {
        if (!_waiting.Remove(waiter, out var keys))
        {
            return;
        }

        foreach (var key in keys)
        {
            Work.Step();

            if (_on.TryGetValue(key, out var there) && there.Remove(waiter) && there.Count == 0)
            {
                _ = _on.Remove(key);
            }
        }
    }

    /// <summary>
    /// Keeps <paramref name="waiter"/> waiting under each of <paramref name="on"/> - the visits, or the places, whose turn may
    /// change its answer - until one turns (<see cref="Turned"/>). One waiting already waits on as it did.
    /// </summary>
    /// <param name="waiter">What waits.</param>
    /// <param name="on">What it waits on.</param>
    public void Wait(T waiter, IEnumerable<object> on)
    {
        ArgumentNullException.ThrowIfNull(on);

        if (_waiting.ContainsKey(waiter))
        {
            return;
        }

        var keys = new List<object>();
        _waiting[waiter] = keys;

        foreach (var key in on)
        {
            Work.Step();

            if (!_on.TryGetValue(key, out var waiters))
            {
                _on[key] = waiters = new HashSet<T>(same);
            }

            if (waiters.Add(waiter))
            {
                keys.Add(key);
            }
        }
    }

    /// <summary>
    /// Told that <paramref name="key"/>, a visit or a place, turned: what waits on it is woken, for its owner to ask again -
    /// waiting no more (<see cref="Waits"/>), let go of every other key it waited under, and told its owner as its kind tells
    /// it (<see cref="Woken"/>); so none is woken twice by one waiting.
    /// </summary>
    /// <param name="key">What turned.</param>
    public void Turned(object key)
    {
        ArgumentNullException.ThrowIfNull(key);

        if (!_on.Remove(key, out var waiters))
        {
            return;
        }

        foreach (var waiter in waiters)
        {
            Work.Step();
            _ = _waiting.Remove(waiter, out var keys);

            foreach (var other in keys!)
            {
                if (ReferenceEquals(other, key))
                {
                    continue;
                }

                Work.Step();

                if (_on.TryGetValue(other, out var there) && there.Remove(waiter) && there.Count == 0)
                {
                    _ = _on.Remove(other);
                }
            }

            Woken(waiter);
        }
    }

    /// <summary>Lets go of everything waiting and woken: its owner asks each again, and keeps waiting what still waits.</summary>
    public virtual void Clear()
    {
        _on.Clear();
        _waiting.Clear();
    }

    /// <summary>Tells the owner that <paramref name="waiter"/> woke, as its kind keeps what woke: once for each waking.</summary>
    /// <param name="waiter">What woke.</param>
    private protected abstract void Woken(T waiter);
}

/// <summary>
/// The waits of an owner that asks only whether something waits (<see cref="FlowTurnWaits{T}.Waits"/>): nothing of what woke
/// is kept for it - it has no list a turn could grow - so all it holds is what waits.
/// </summary>
/// <typeparam name="T">What waits.</typeparam>
/// <param name="same">Whether two of what waits are the same one.</param>
internal sealed class FlowAskedWaits<T>(IEqualityComparer<T> same) : FlowTurnWaits<T>(same)
    where T : notnull
{
    /// <inheritdoc/>
    private protected override void Woken(T waiter)
    {
    }
}

/// <summary>
/// The waits of an owner that takes what woke (<see cref="TakeWoken"/>): each one woken is listed for it, once for each
/// waking, until it takes them.
/// </summary>
/// <typeparam name="T">What waits.</typeparam>
/// <param name="same">Whether two of what waits are the same one.</param>
internal sealed class FlowWokenWaits<T>(IEqualityComparer<T> same) : FlowTurnWaits<T>(same)
    where T : notnull
{
    private readonly IEqualityComparer<T> _same = same;
    private readonly List<T> _woken = [];

    /// <summary>Whether anything waiting was woken since its owner last took what was.</summary>
    public bool Woke => _woken.Count > 0;

    /// <summary>Whether <paramref name="waiter"/> was woken since its owner last took what was: a look through what was.</summary>
    /// <param name="waiter">What may have woken.</param>
    public bool IsWoken(T waiter) => _woken.Contains(waiter, _same);

    /// <summary>What was woken since the owner last took it, taken: none is woken any more, and none waits until kept waiting again.</summary>
    public IReadOnlyList<T> TakeWoken()
    {
        var woken = _woken.ToList();
        _woken.Clear();
        return woken;
    }

    /// <inheritdoc/>
    public override void Clear()
    {
        base.Clear();
        _woken.Clear();
    }

    /// <inheritdoc/>
    private protected override void Woken(T waiter) => _woken.Add(waiter);
}
