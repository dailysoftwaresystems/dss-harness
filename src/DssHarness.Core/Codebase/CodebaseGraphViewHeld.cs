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
    private int _ended;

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
public sealed record CodebaseGraphCheckAgain(Func<IReadOnlyList<string>, CancellationToken, Task<CodebaseGraphQueries>> Check, CodebaseGraphViewHeld Held);
