namespace DssHarness.Core.Walks;

/// <summary>
/// Work that waits on the machine's files and is given threads of its own, never the pool's: a look at a thousand folders begun from many places at once would hold every
/// thread of the pool in a wait, each for what only another of them could do, and the pool grows by a thread or two a second.
/// </summary>
internal static class OwnThreads
{
    /// <summary>How many things are looked at at once.</summary>
    private const int AtOnce = 8;

    /// <summary>How many things a further thread is worth starting for.</summary>
    private const int Worth = 16;

    /// <summary><paramref name="work"/>'s answer, worked out on a thread of its own, which whoever awaits it holds none for.</summary>
    /// <param name="work">The work.</param>
    public static Task<T> RunAsync<T>(Func<T> work)
        => Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    /// <summary>
    /// What <paramref name="ask"/> answers of each of <paramref name="items"/>, in their order, several asked side by side (<see cref="SideBySide"/>) on threads of their own
    /// beside the caller's, which takes its share and waits for no thread of the pool.
    /// </summary>
    /// <param name="items">What is asked of.</param>
    /// <param name="ask">Asks of one; called by several threads at once.</param>
    /// <param name="cancellationToken">Stops the asking between two.</param>
    /// <param name="together">How many are asked at once at the most; by how many there are where null.</param>
    public static IReadOnlyList<TAnswer> Each<TItem, TAnswer>(IReadOnlyList<TItem> items, Func<TItem, TAnswer> ask, CancellationToken cancellationToken, int? together = null)
        => SideBySide.Each(
            items,
            ask,
            together ?? Math.Clamp((items.Count + Worth - 1) / Worth, 1, AtOnce),
            static take => Task.Factory.StartNew(take, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default),
            cancellationToken);
}
