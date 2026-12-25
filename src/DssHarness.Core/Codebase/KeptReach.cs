using System.Collections.Immutable;

namespace DssHarness.Core.Codebase;

/// <summary>
/// The nodes a walk reaches, kept for the next link made from this one: each node it starts from - a source - and each that a
/// node it reached supports, however many steps on, through whatever cycle. A node is reached where it is a source or one of
/// what supports it is reached; the walk goes from each node reached to each it supports (its dependents). The one owner of
/// which nodes such a walk reaches: made whole once (<see cref="Whole"/>), and changed where a change reaches alone
/// (<see cref="Update"/>) - never by a walk of the whole.
/// </summary>
internal sealed class KeptReach
{
    /// <summary>No node reached: what a whole link starts from.</summary>
    public static readonly KeptReach None = new(ImmutableHashSet.Create<string>(StringComparer.Ordinal));

    private readonly ImmutableHashSet<string> _reached;

    private KeptReach(ImmutableHashSet<string> reached) => _reached = reached;

    /// <summary>How many nodes are reached.</summary>
    public int Count => _reached.Count;

    /// <summary>Whether <paramref name="id"/> is reached.</summary>
    public bool Contains(string id) => _reached.Contains(id);

    /// <summary>
    /// The nodes a walk from <paramref name="sources"/> reaches through <paramref name="dependents"/>: each node once, a step
    /// each node and each node it goes to, so a chain of any length, a cycle among them, is walked once.
    /// </summary>
    /// <param name="sources">The nodes the walk starts from, as often as said.</param>
    /// <param name="dependents">The nodes a node supports: where the walk goes from it.</param>
    public static KeptReach Whole(IEnumerable<string> sources, Func<string, IEnumerable<string>> dependents)
    {
        var reached = ImmutableHashSet.CreateBuilder<string>(StringComparer.Ordinal);
        Reach(reached, new Stack<string>(sources), dependents, gained: null);
        return new(reached.ToImmutable());
    }

    /// <summary>
    /// The nodes reached once a change altered whether each of <paramref name="roots"/> is a source, or what supports it -
    /// each node a change put in, took out or changed among those, and each that stopped being one a walk goes through: first
    /// every node reached that a root supports, however many steps on, is taken out, for each may have been reached through
    /// the change alone; then each of those and each root that is a source now, or that something still reached supports,
    /// is reached again, and the walk goes on from each to each it supports not reached. Its steps are those of what the
    /// roots reach, now and before - never the whole.
    /// </summary>
    /// <param name="roots">The nodes the change altered, as often as said.</param>
    /// <param name="source">Whether a node is a source now.</param>
    /// <param name="supports">The nodes that support a node now: it is reached where one of them is.</param>
    /// <param name="dependents">The nodes a node supports now: the converse of <paramref name="supports"/>.</param>
    /// <param name="flipped">Takes each node reached before and not now, or now and not before: each once.</param>
    public KeptReach Update(
        IEnumerable<string> roots,
        Func<string, bool> source,
        Func<string, IEnumerable<string>> supports,
        Func<string, IEnumerable<string>> dependents,
        ICollection<string> flipped)
    {
        var reached = _reached.ToBuilder();
        var rooted = new HashSet<string>(roots, StringComparer.Ordinal);
        var lost = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>(rooted.Where(reached.Contains));

        // A node the change may have cut off from every source is one a root reaches: each such, however many steps on.
        while (pending.TryPop(out var id))
        {
            Work.Step();

            if (!lost.Add(id))
            {
                continue;
            }

            foreach (var next in dependents(id))
            {
                Work.Step();

                if (reached.Contains(next) && !lost.Contains(next))
                {
                    pending.Push(next);
                }
            }
        }

        reached.ExceptWith(lost);

        var gained = new HashSet<string>(StringComparer.Ordinal);
        Reach(reached, new Stack<string>(lost.Concat(rooted.Where(root => !lost.Contains(root))).Where(id => source(id) || supports(id).Any(reached.Contains))), dependents, gained);

        foreach (var id in lost.Where(id => !reached.Contains(id)).Concat(gained.Where(id => !lost.Contains(id))))
        {
            flipped.Add(id);
        }

        return new(reached.ToImmutable());
    }

    /// <summary>Reaches each node <paramref name="pending"/> holds, and each it supports not reached, however many steps on: each put in <paramref name="gained"/> where one is given.</summary>
    private static void Reach(ImmutableHashSet<string>.Builder reached, Stack<string> pending, Func<string, IEnumerable<string>> dependents, HashSet<string>? gained)
    {
        while (pending.TryPop(out var id))
        {
            Work.Step();

            if (!reached.Add(id))
            {
                continue;
            }

            gained?.Add(id);

            foreach (var next in dependents(id))
            {
                Work.Step();

                if (!reached.Contains(next))
                {
                    pending.Push(next);
                }
            }
        }
    }
}
