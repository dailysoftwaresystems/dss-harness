using System.Runtime.ExceptionServices;
using DssHarness.Core.Codebase;

namespace DssHarness.Core.Walks;

/// <summary>
/// One piece of work made of each of many items, on the share of the machine's processors a sync works on
/// (<see cref="CodebaseGraphService.ReadTogether"/>): what each makes in the items' order, whichever ends first. The items are
/// taken in their order, one at a time by each thread, so no more of them are under way at once than that, and what an item's
/// work holds while it runs is held for that many alone.
/// </summary>
internal static class SideBySide
{
    /// <summary>
    /// What <paramref name="made"/> makes of each of <paramref name="items"/>, in their order. The calling thread takes its
    /// share, so the work goes on though no other thread is to be had. The work of one that fails is thrown as it is, that of
    /// the first of the items where several do, as one after another it would be; no item is begun after one failed or the
    /// caller stopped, and every one begun has ended when this answers or throws.
    /// </summary>
    /// <typeparam name="TItem">What the work is of.</typeparam>
    /// <typeparam name="T">What it makes.</typeparam>
    /// <param name="items">The items.</param>
    /// <param name="made">Makes one item's; called by several threads at once, never twice of one item.</param>
    /// <param name="cancellationToken">Stops the work before its next item.</param>
    /// <param name="together">How many items are under way at once at the most: a sync's share of the processors where null, and one where a test counts the work (<see cref="Work.Counts"/>).</param>
    public static T[] Each<TItem, T>(IReadOnlyList<TItem> items, Func<TItem, T> made, CancellationToken cancellationToken = default, int? together = null)
        => Each(items, made, together ?? (Work.Counts ? 1 : CodebaseGraphService.ReadTogether), static take => Task.Run(take, CancellationToken.None), cancellationToken);

    /// <summary><see cref="Each{TItem, T}(IReadOnlyList{TItem}, Func{TItem, T}, CancellationToken, int?)"/>, each thread beside the calling one started by <paramref name="start"/>.</summary>
    internal static T[] Each<TItem, T>(IReadOnlyList<TItem> items, Func<TItem, T> made, int together, Func<Action, Task> start, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(made);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(together);

        var results = new T[items.Count];
        var beside = new Task?[Math.Max(0, Math.Min(together, items.Count) - 1)];
        var failing = new Lock();
        Exception? failed = null;
        var failedAt = int.MaxValue;
        var taken = -1;
        var over = false;
        var whole = false;

        try
        {
            for (var at = 0; at < beside.Length; at++)
            {
                beside[at] = start(Take);
            }

            Take();
            whole = true;
        }
        finally
        {
            // Left by a start that failed, those started take no item more and are waited for all the same.
            if (!whole)
            {
                Volatile.Write(ref over, true);
            }

            foreach (var one in beside)
            {
                one?.Wait(CancellationToken.None);
            }

            Raise(failed);
        }

        return results;

        // An item is taken after every one before it, so once one failed those before it are done or under way. What failed is
        // kept as it is, with nothing made of it: memory that ran out ends here too.
        void Take()
        {
            while (!Volatile.Read(ref over) && Interlocked.Increment(ref taken) is var at && at < results.Length)
            {
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    results[at] = made(items[at]);
                }
                catch (Exception ex)
                {
                    Volatile.Write(ref over, true);

                    lock (failing)
                    {
                        if (at < failedAt)
                        {
                            failedAt = at;
                            failed = ex;
                        }
                    }
                }
            }
        }
    }

    /// <summary>Throws <paramref name="failed"/> as it was thrown; nothing where it is null.</summary>
    private static void Raise(Exception? failed)
    {
        if (failed is not null)
        {
            ExceptionDispatchInfo.Throw(failed);
        }
    }
}
