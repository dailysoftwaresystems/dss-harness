using System.Globalization;

namespace DssHarness.Core;

/// <summary>
/// The steps the algorithms the rules hold linear take, counted where a test asks and nowhere else: each counts a step at
/// the loop its cost is made of (<see cref="Step"/>) - a token a scanner looks at, a glob a file is asked of, a mapping a
/// walk looks in, a character of a text it makes (<see cref="Text"/>) - and a test counts what one call takes
/// (<see cref="Counted"/>) at sizes that grow alike, to pin its work linear by the steps it takes, never by a clock. While no
/// test counts, a step reads one field and does nothing more; while one does, only the steps taken in its flow - what it
/// calls, awaits and starts - are its. A test may name the most steps a count holds: the step past them throws
/// (<see cref="WorkPastMostException"/>) in the counted flow, so work that would never end fails there, red, and never
/// hangs - a test's assertion of a bound in steps, never a cap of the work's: nothing outside a count names one.
/// </summary>
internal static class Work
{
    /// <summary>The count the flow a step is taken in adds to, where a test opened one for it.</summary>
    private static readonly AsyncLocal<Tally?> Current = new();

    /// <summary>How many counts are open, in any flow: a step looks further only while one is.</summary>
    private static int _open;

    /// <summary>One step of an algorithm held linear: past the most steps its count names (<see cref="Counted"/>), it throws (<see cref="WorkPastMostException"/>).</summary>
    public static void Step()
    {
        if (Volatile.Read(ref _open) > 0 && Current.Value is { } tally && Interlocked.Increment(ref tally.Steps) > tally.Most)
        {
            throw new WorkPastMostException(tally.Most);
        }
    }

    /// <summary>
    /// <paramref name="count"/> steps at once (<see cref="Step"/>): where one look of an algorithm held linear reads that many
    /// characters - a part of a path hashed or compared - so a test counts the characters its work reads.
    /// </summary>
    /// <param name="count">How many steps.</param>
    public static void Steps(int count)
    {
        if (Volatile.Read(ref _open) > 0 && Current.Value is { } tally && Interlocked.Add(ref tally.Steps, count) > tally.Most)
        {
            throw new WorkPastMostException(tally.Most);
        }
    }

    /// <summary>
    /// One step down an ordered set (<c>Ranked</c>), or a search of an ordered list (<c>KeptLists</c>) or of the affected walk's sorted orders: a step (<see cref="Step"/>), save in a count that takes each operation of
    /// such a set as one step (<see cref="Counted"/>), which counted it as the operation began (<see cref="Operation"/>).
    /// </summary>
    public static void Down()
    {
        if (Volatile.Read(ref _open) > 0 && Current.Value is { Operations: false })
        {
            Step();
        }
    }

    /// <summary>
    /// An operation of an ordered set (<c>Ranked</c>) begun - its first, the one after a place, an entry added or removed - or a
    /// search of an ordered list (<c>KeptLists</c>) or of the affected walk's sorted orders: one
    /// step (<see cref="Step"/>) in a count that takes each such operation as one (<see cref="Counted"/>), and none in any
    /// other, which counts its steps down (<see cref="Down"/>). So a row that claims a count of operations counts each
    /// operation once, whatever the set holds, and states exactly what is linear.
    /// </summary>
    public static void Operation()
    {
        if (Volatile.Read(ref _open) > 0 && Current.Value is { Operations: true })
        {
            Step();
        }
    }

    /// <summary>
    /// Whether the steps of this flow are counted: read by what does one piece of work of many items on several threads
    /// (<see cref="Walks.SideBySide"/>), which then does one after another, so what each step is taken for - which of them first
    /// asks what is told once - is the same each time it is counted.
    /// </summary>
    public static bool Counts => Volatile.Read(ref _open) > 0 && Current.Value is not null;

    /// <summary>
    /// Whether the count this flow adds to takes each node of a value copied whole as a step (<see cref="Counted"/>): read by
    /// what copies such a value, which counts its nodes only then.
    /// </summary>
    public static bool CountsCopies => Volatile.Read(ref _open) > 0 && Current.Value is { Copies: true };

    /// <summary>
    /// One token of a JSON text made a node, or one place of a JSON value walked: a step (<see cref="Step"/>) in a count that
    /// takes them (<see cref="Counted"/>), and none in any other - a schema or a table the build holds is read by whichever call
    /// first needs it, which would otherwise be counted for it.
    /// </summary>
    public static void Json()
    {
        if (Volatile.Read(ref _open) > 0 && Current.Value is { Json: true })
        {
            Step();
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

    /// <summary>
    /// <paramref name="items"/> as a view each read of which is a step (<see cref="Step"/>), by its place or in turn: where
    /// what an algorithm's cost is made of is what it looks at in a list, however it looks - so a search of the whole list
    /// for each of something counts as the work it is, and not only the loops written in it today.
    /// </summary>
    /// <typeparam name="T">What the list holds.</typeparam>
    /// <param name="items">The list, read through the view; nothing copied.</param>
    public static IReadOnlyList<T> Looked<T>(IReadOnlyList<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return new LookedList<T>(items);
    }

    /// <summary>
    /// <paramref name="text"/>, made by an algorithm held linear, a step for each of its characters (<see cref="Step"/>), in
    /// the one count: where a text it makes - a path made whole, the names a path is split into - is part of its cost, so a
    /// test pins that linear by its steps too, and a text made again where it is made once goes red there. Its steps are
    /// held to the most its count names as every other step is: past them, it throws (<see cref="WorkPastMostException"/>).
    /// </summary>
    /// <param name="text">The text made.</param>
    public static string Text(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        Steps(text.Length);

        return text;
    }

    /// <summary>
    /// The steps <paramref name="action"/> takes, in its flow and in what it starts - none past <paramref name="most"/>, where a
    /// test names it: the step past it throws (<see cref="WorkPastMostException"/>).
    /// </summary>
    /// <param name="action">What is counted.</param>
    /// <param name="most">The most steps it may take; none where the test bounds none.</param>
    /// <param name="operations">
    /// Whether each operation of an ordered set is counted as one step (<see cref="Operation"/>), its steps down not counted
    /// (<see cref="Down"/>): for a row that claims a count of operations.
    /// </param>
    /// <param name="copies">Whether each node of a value copied whole is a step (<see cref="CountsCopies"/>): for a row that claims a walk copies nothing it passes.</param>
    /// <param name="json">Whether each token of a JSON text read and each place of a JSON value walked is a step (<see cref="Json"/>): for a row of JSON's own reading.</param>
    public static long Counted(Action action, long? most = null, bool operations = false, bool copies = false, bool json = false)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentOutOfRangeException.ThrowIfNegative(most ?? 0, nameof(most));

        var tally = new Tally { Most = most ?? long.MaxValue, Operations = operations, Copies = copies, Json = json };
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

    /// <summary>
    /// What <paramref name="made"/> makes, none of its steps counted: work a process does once - a table read as it is first
    /// needed (<see cref="FileSystem.UnicodeFolding"/>) - is no step of the call that happens to need it first, whichever
    /// that is.
    /// </summary>
    /// <typeparam name="T">What is made.</typeparam>
    /// <param name="made">Makes it.</param>
    public static T Uncounted<T>(Func<T> made)
    {
        ArgumentNullException.ThrowIfNull(made);

        var outer = Current.Value;
        Current.Value = null;

        try
        {
            return made();
        }
        finally
        {
            Current.Value = outer;
        }
    }

    /// <summary>
    /// What <paramref name="made"/> makes, made the first time it is asked for and kept as long as the process runs, none of its
    /// steps counted (<see cref="Uncounted{T}"/>): what a build holds of itself and reads once - a shipped workflow's
    /// definition - costs the same whatever a call is given, and is no step of the call that first needs it.
    /// </summary>
    /// <typeparam name="T">What is made.</typeparam>
    /// <param name="made">Makes it.</param>
    public static Lazy<T> Once<T>(Func<T> made)
    {
        ArgumentNullException.ThrowIfNull(made);
        return new(() => Uncounted(made));
    }

    /// <summary>The steps <paramref name="action"/> takes, in its flow and in what it starts, once it has run.</summary>
    /// <param name="action">What is counted.</param>
    /// <param name="operations">
    /// Whether each operation of an ordered set is counted as one step (<see cref="Operation"/>), its steps down not counted
    /// (<see cref="Down"/>): for a row that claims a count of operations.
    /// </param>
    public static async Task<long> CountedAsync(Func<Task> action, bool operations = false)
    {
        ArgumentNullException.ThrowIfNull(action);

        // Set in this method's own flow, the count is what the action's flow reads, and the caller's is back as it was once
        // this returns.
        var tally = new Tally { Operations = operations };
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

    /// <summary>The steps one count holds, the most it may, and whether it takes each operation of an ordered set as one step.</summary>
    private sealed class Tally
    {
        public long Steps;

        public long Most = long.MaxValue;

        public bool Operations;

        public bool Copies;

        public bool Json;
    }

    /// <summary>A list each read of which is a step (<see cref="Looked{T}"/>).</summary>
    /// <typeparam name="T">What it holds.</typeparam>
    private sealed class LookedList<T>(IReadOnlyList<T> items) : IReadOnlyList<T>
    {
        /// <inheritdoc/>
        public int Count => items.Count;

        /// <inheritdoc/>
        public T this[int index]
        {
            get
            {
                Step();
                return items[index];
            }
        }

        /// <inheritdoc/>
        public IEnumerator<T> GetEnumerator()
        {
            foreach (var item in items)
            {
                Step();
                yield return item;
            }
        }

        /// <inheritdoc/>
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}

/// <summary>
/// A count of work (<see cref="Work.Counted"/>) took a step past the most its test named: thrown from that step, in the counted
/// flow. Cancelled work, on a token that is cancelled as a stop's is (<see cref="Results.KnownCauses.Stop"/>), so code that
/// passes a stop on passes this on too, and none that stops for another failure keeps it.
/// </summary>
/// <param name="most">The most steps the count allowed.</param>
internal sealed class WorkPastMostException(long most) : OperationCanceledException(
    string.Create(CultureInfo.InvariantCulture, $"the work counted took a step past the most its count allows, {most}"),
    new CancellationToken(canceled: true))
{
    /// <summary>The most steps the count allowed.</summary>
    public long Most { get; } = most;
}
