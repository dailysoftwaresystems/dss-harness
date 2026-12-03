namespace DssHarness.Core;

/// <summary>
/// The steps the algorithms the rules hold linear take, counted where a test asks and nowhere else: each counts a step at
/// the loop its cost is made of (<see cref="Step"/>) - a token a scanner looks at, a glob a file is asked of, a mapping a
/// walk looks in - and a test counts what one call takes (<see cref="Counted"/>) at sizes that grow alike, to pin its work
/// linear by the steps it takes, never by a clock. While no test counts, a step reads one field and does nothing more; while
/// one does, only the steps taken in its flow - what it calls, awaits and starts - are its.
/// </summary>
internal static class Work
{
    /// <summary>The count the flow a step is taken in adds to, where a test opened one for it.</summary>
    private static readonly AsyncLocal<Tally?> Current = new();

    /// <summary>How many counts are open, in any flow: a step looks further only while one is.</summary>
    private static int _open;

    /// <summary>One step of an algorithm held linear.</summary>
    public static void Step()
    {
        if (Volatile.Read(ref _open) > 0 && Current.Value is { } tally)
        {
            Interlocked.Increment(ref tally.Steps);
        }
    }

    /// <summary>
    /// <paramref name="items"/>, a step each as it is gone through (<see cref="Step"/>): where a pipeline of queries is the
    /// loop an algorithm's cost is made of.
    /// </summary>
    /// <typeparam name="T">What is gone through.</typeparam>
    /// <param name="items">The items.</param>
    public static IEnumerable<T> Each<T>(IEnumerable<T> items)
    {
        foreach (var item in items)
        {
            Step();
            yield return item;
        }
    }

    /// <summary>The steps <paramref name="action"/> takes, in its flow and in what it starts.</summary>
    /// <param name="action">What is counted.</param>
    public static long Counted(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        var tally = new Tally();
        var outer = Current.Value;
        Interlocked.Increment(ref _open);
        Current.Value = tally;

        try
        {
            action();
        }
        finally
        {
            Current.Value = outer;
            Interlocked.Decrement(ref _open);
        }

        return Interlocked.Read(ref tally.Steps);
    }

    /// <summary>The steps <paramref name="action"/> takes, in its flow and in what it starts, once it has run.</summary>
    /// <param name="action">What is counted.</param>
    public static async Task<long> CountedAsync(Func<Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        // Set in this method's own flow, the count is what the action's flow reads, and the caller's is back as it was once
        // this returns.
        var tally = new Tally();
        Interlocked.Increment(ref _open);
        Current.Value = tally;

        try
        {
            await action().ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Decrement(ref _open);
        }

        return Interlocked.Read(ref tally.Steps);
    }

    /// <summary>The steps one count holds.</summary>
    private sealed class Tally
    {
        public long Steps;
    }
}
