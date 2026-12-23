namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// Some of a run's instances in the order of what each is kept under - when it ended, when it began - and, of one key, in the
/// order the run made them. The key is the one each was put under, never the instance's own as it stands, so one is taken
/// out by the key it was put under however it changed since. Each instance gone over is a step (<see cref="Work.Step"/>).
/// </summary>
/// <typeparam name="TKey">What each is kept under.</typeparam>
internal sealed class FlowKeyedOrder<TKey>
    where TKey : struct, IComparable<TKey>
{
    private static readonly Comparer<(TKey Key, FlowInstance Instance)> ByKey = Comparer<(TKey Key, FlowInstance Instance)>.Create(static (one, other) =>
        one.Key.CompareTo(other.Key) is var key and not 0 ? key : one.Instance.MadeAt.CompareTo(other.Instance.MadeAt));

    private readonly SortedSet<(TKey Key, FlowInstance Instance)> _held = new(ByKey);

    /// <summary>The lowest key one is kept under; null where none is.</summary>
    public TKey? First
    {
        get
        {
            Work.Step();
            return _held.Count > 0 ? _held.Min.Key : null;
        }
    }

    /// <summary>Each, the lowest key first.</summary>
    public IEnumerable<FlowInstance> Oldest => Work.Each(_held).Select(static held => held.Instance);

    /// <summary>Each, from the highest key back.</summary>
    public IEnumerable<FlowInstance> Newest => Work.Each(_held.Reverse()).Select(static held => held.Instance);

    /// <summary>Each kept under <paramref name="key"/> or a higher one, the highest first: none below it is looked at, save the first.</summary>
    /// <param name="key">The lowest key asked for.</param>
    public IEnumerable<FlowInstance> Since(TKey key)
        => Work.Each(_held.Reverse()).TakeWhile(held => held.Key.CompareTo(key) >= 0).Select(static held => held.Instance);

    /// <summary>Whether <paramref name="instance"/> stands here under <paramref name="key"/>: one look, never by going over the rest.</summary>
    /// <param name="key">What it would be kept under.</param>
    /// <param name="instance">An instance of the run, held here or not.</param>
    public bool Holds(TKey key, FlowInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);

        Work.Step();
        return _held.TryGetValue((key, instance), out var held) && ReferenceEquals(held.Instance, instance);
    }

    /// <summary>Puts <paramref name="instance"/> in its place under <paramref name="key"/>.</summary>
    /// <param name="key">What it is kept under.</param>
    /// <param name="instance">An instance the run holds.</param>
    public void Put(TKey key, FlowInstance instance) => _ = _held.Add((key, instance));

    /// <summary>Takes out <paramref name="instance"/>, put under <paramref name="key"/>.</summary>
    /// <param name="key">What it was put under.</param>
    /// <param name="instance">An instance the run holds.</param>
    public void TakeOut(TKey key, FlowInstance instance) => _ = _held.Remove((key, instance));
}
