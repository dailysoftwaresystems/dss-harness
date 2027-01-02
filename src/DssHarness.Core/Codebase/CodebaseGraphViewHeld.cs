namespace DssHarness.Core.Codebase;

/// <summary>
/// The last view of a graph its owner's tools answer from, held until a later one takes its place or its owner ends - a
/// check's of the files a tool asked again, a sync's after a write, and, for a side-task, the read of its opening, which
/// the first check or sync takes the place of: the one owner of such a series, so each view holds the graph while it is
/// the one answered from (<see cref="CodebaseGraphRead"/>), and one a later took the place of lets go. A step owns one for
/// its tool, its opening read held by the step itself; a side-task owns one for every tool its turns make, each made from
/// the view held now; each disposes its own as it ends.
/// </summary>
public sealed class CodebaseGraphViewHeld : IDisposable
{
    private CodebaseGraphQueries? _held;
    private CodebaseGraphQueries? _last;
    private int _ended;

    /// <summary>What every tool of the owner's knows of the tree since the view was made, and the lock each takes a view under: whichever tool a write, a check or a sync came by, each answers by it.</summary>
    internal CodebaseGraphSince Since { get; } = new();

    /// <summary>The last view taken, held or let go since this ended; null before any: what each tool of the owner's answers from.</summary>
    internal CodebaseGraphQueries? Last => Volatile.Read(ref _last);

    /// <summary>
    /// The view held now - what an owner that makes a tool a turn makes each from, and each message's pack, so none is made
    /// from a view a check or a sync took the place of - null before any was taken, and once this ended.
    /// </summary>
    public CodebaseGraphQueries? Current => Volatile.Read(ref _held);

    /// <summary>
    /// Holds <paramref name="made"/> in place of the view held before, which lets go of the graph, and answers it - let go at
    /// once where this ended, so no view taken after its owner ended holds the graph for ever.
    /// </summary>
    /// <param name="made">The view a tool answers from from now on.</param>
    public CodebaseGraphQueries Take(CodebaseGraphQueries made)
    {
        ArgumentNullException.ThrowIfNull(made);
        Volatile.Write(ref _last, made);

        if (Interlocked.Exchange(ref _held, made) is { } before && !ReferenceEquals(before, made))
        {
            before.Dispose();
        }

        if (Volatile.Read(ref _ended) == 1)
        {
            Interlocked.Exchange(ref _held, null)?.Dispose();
        }

        return made;
    }

    /// <summary>Lets go of the view held, once however often it is disposed; a view taken after lets go at once.</summary>
    public void Dispose()
    {
        Volatile.Write(ref _ended, 1);
        Interlocked.Exchange(ref _held, null)?.Dispose();
    }
}

/// <summary>
/// What the tools of one owner - a step's one, a side-task's one a turn - know of the tree since the view they answer from was made: the files
/// written, and what was read of one alone. One for all of them, as the view is: a turn's tool made while the sync of the turn before still runs
/// knows what that turn wrote, and has it taken in by that sync.
/// </summary>
internal sealed class CodebaseGraphSince
{
    private long _writes;

    /// <summary>Held while a view is made and taken, so one an earlier look gave never takes the place of a later one's.</summary>
    public SemaphoreSlim Taking { get; } = new(1, 1);

    /// <summary>
    /// The declarations of each file read alone since the view was made (<see cref="CodebaseGraphCheckAgain.Alone"/>), by its path, laid over the
    /// view's until a sync takes the file in: what the next edit of the file finds its declaration by. Held to the
    /// file's lines by whoever reads one, as the view's are.
    /// </summary>
    public System.Collections.Concurrent.ConcurrentDictionary<string, (IReadOnlyList<GraphCard> Cards, long At)> Laid { get; } = new(StringComparer.Ordinal);

    /// <summary>The files written since the view was made, by path, each with which write was its last: what is laid of one before that write stands for it no more.</summary>
    public System.Collections.Concurrent.ConcurrentDictionary<string, long> Written { get; } = new(StringComparer.Ordinal);

    /// <summary>How many writes were told of.</summary>
    public long Writes => Interlocked.Read(ref _writes);

    /// <summary>Counts one more write, and answers which it is.</summary>
    public long Write() => Interlocked.Increment(ref _writes);
}

/// <summary>
/// How a graph tool checks files again, and what holds each view it then answers from: one value, so no tool checks again
/// without a holder that lets go of the view a later one took the place of, and of the last as its owner ends - each view
/// a check or a sync leaves holds the graph until it is let go (<see cref="CodebaseGraphRead"/>).
/// </summary>
/// <param name="Check">
/// Checks files again by their paths relative to the tree - every one given in one check, so what a call checks again costs
/// the files it names and one view - and answers the view it leaves.
/// </param>
/// <param name="Held">
/// What holds each view the tool takes in place of the one before - a check's, a sync's after a write - while it is the one
/// answered from (<see cref="CodebaseGraphViewHeld.Take"/>): its owner's, who disposes it as it ends.
/// </param>
public sealed record CodebaseGraphCheckAgain(Func<IReadOnlyList<string>, CancellationToken, Task<CodebaseGraphQueries>> Check, CodebaseGraphViewHeld Held)
{
    /// <summary>
    /// Reads files alone as they stand on the disk, waiting for no sync (<see cref="ICodebaseGraphService.ReadAloneAsync"/>): what an edit's answer
    /// and a view of a file just written tell its declarations by, where the tree's syncs go on behind the writes
    /// (<see cref="Agents.Runtime.GraphBehindWrites"/>); null where none do, and such a file is checked again.
    /// </summary>
    public Func<IReadOnlyList<string>, CancellationToken, Task<IReadOnlyDictionary<string, FileExtract>>>? Alone { get; init; }
}
