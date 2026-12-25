namespace DssHarness.Core.Walks;

/// <summary>
/// The strongly connected sets of a graph: each set of nodes that all lead to one another - a node alone where nothing
/// leads back to it - told after every set it leads to. So what a node comes to is found from what those it leads to came
/// to, its cycles among them, where nothing is known of a node beforehand to answer a cycle by
/// (<see cref="Memo{TKey, TAnswer}"/>); and, read last to first, what reaches a node is found from what reaches those
/// that lead to it.
/// </summary>
public static class Components
{
    /// <summary>
    /// Each strongly connected set of what is reached from <paramref name="starts"/> through <paramref name="next"/>,
    /// lazily, each after every set it leads to, its nodes in the order they were met. Each node is asked its next ones
    /// once, on a stack of frames of its own - never a recursion, so no depth of the graph reaches past a thread's stack -
    /// and its time and memory are linear in the nodes reached and the ways between them: a node met, a way followed and a
    /// node of a set closed each a counted step (<see cref="Work.Step"/>).
    /// </summary>
    /// <typeparam name="TNode">The nodes.</typeparam>
    /// <param name="starts">Where the walk begins, in order: one reached before is passed over.</param>
    /// <param name="next">The nodes a node leads to, in order.</param>
    /// <param name="comparer">What makes two nodes one; the node's own equality where none is given.</param>
    public static IEnumerable<IReadOnlyList<TNode>> Of<TNode>(IEnumerable<TNode> starts, Func<TNode, IEnumerable<TNode>> next, IEqualityComparer<TNode>? comparer = null)
        where TNode : notnull
    {
        ArgumentNullException.ThrowIfNull(starts);
        ArgumentNullException.ThrowIfNull(next);

        return Found(starts, next, comparer);
    }

    /// <summary>
    /// The sets, as they close: each node is given its place among all met, and keeps the least place of those it reaches
    /// whose set is not closed, so one that reaches none before itself is the first met of its set, which is every node
    /// met since it whose set is not closed.
    /// </summary>
    private static IEnumerable<IReadOnlyList<TNode>> Found<TNode>(IEnumerable<TNode> starts, Func<TNode, IEnumerable<TNode>> next, IEqualityComparer<TNode>? comparer)
        where TNode : notnull
    {
        // Each node's place among all met; past every place once its set is closed, so what reaches it reaches no further back.
        var places = new Dictionary<TNode, int>(comparer);
        var unclosed = new List<TNode>();
        var frames = new Stack<ComponentFrame<TNode>>();

        void Open(TNode node)
        {
            Work.Step();
            var place = places.Count;

            places.Add(node, place);
            frames.Push(new ComponentFrame<TNode>(place, unclosed.Count, next(node).GetEnumerator()));
            unclosed.Add(node);
        }

        try
        {
            foreach (var start in starts)
            {
                if (places.ContainsKey(start))
                {
                    continue;
                }

                Open(start);

                while (frames.TryPeek(out var frame))
                {
                    Work.Step();

                    if (frame.Next.MoveNext())
                    {
                        if (!places.TryGetValue(frame.Next.Current, out var place))
                        {
                            Open(frame.Next.Current);
                        }
                        else
                        {
                            frame.Least = Math.Min(frame.Least, place);
                        }

                        continue;
                    }

                    frames.Pop().Next.Dispose();

                    if (frames.TryPeek(out var before))
                    {
                        before.Least = Math.Min(before.Least, frame.Least);
                    }

                    if (frame.Least < frame.Place)
                    {
                        continue;
                    }

                    var set = unclosed.GetRange(frame.First, unclosed.Count - frame.First);
                    unclosed.RemoveRange(frame.First, set.Count);

                    foreach (var node in set)
                    {
                        Work.Step();
                        places[node] = int.MaxValue;
                    }

                    yield return set;
                }
            }
        }
        finally
        {
            while (frames.TryPop(out var open))
            {
                open.Next.Dispose();
            }
        }
    }
}

/// <summary>A node under way (<see cref="Components"/>).</summary>
/// <param name="place">Its place among all the nodes met.</param>
/// <param name="first">Its place among those whose set is not closed.</param>
/// <param name="next">The nodes it leads to, read so far.</param>
internal sealed class ComponentFrame<TNode>(int place, int first, IEnumerator<TNode> next)
{
    /// <summary>Its place among all the nodes met.</summary>
    public int Place { get; } = place;

    /// <summary>Its place among those whose set is not closed.</summary>
    public int First { get; } = first;

    /// <summary>The nodes it leads to, read so far.</summary>
    public IEnumerator<TNode> Next { get; } = next;

    /// <summary>The least place of a node it reaches whose set is not closed, itself among them.</summary>
    public int Least { get; set; } = place;
}
