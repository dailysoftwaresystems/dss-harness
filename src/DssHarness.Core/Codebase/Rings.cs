namespace DssHarness.Core.Codebase;

/// <summary>The one walk over what leads to what where some of it leads back to itself: Tarjan's, its frames on a stack of its own, so no depth ends it. Work linear in what is walked and what each leads to.</summary>
internal static class Rings
{
    /// <summary>
    /// Each ring <paramref name="starts"/> lead to - what leads to each other at any remove, and what is in none as a ring of one -, once every other it leads to is given. What each leads to is asked once, as it is come to; an answer is made as it is
    /// asked for, so what a caller makes of one ring is there for the next.
    /// </summary>
    /// <typeparam name="T">What is walked.</typeparam>
    /// <param name="starts">Where the walk begins, one after another.</param>
    /// <param name="leads">What one leads to.</param>
    /// <param name="comparer">Tells one from another.</param>
    internal static IEnumerable<IReadOnlyList<T>> From<T>(IEnumerable<T> starts, Func<T, IReadOnlyList<T>> leads, IEqualityComparer<T> comparer)
        where T : notnull
    {
        ArgumentNullException.ThrowIfNull(starts);
        ArgumentNullException.ThrowIfNull(leads);

        var steps = new Dictionary<T, Step<T>>(comparer);
        var open = new Stack<Step<T>>();
        var walk = new Stack<Step<T>>();

        foreach (var start in starts)
        {
            if (!steps.ContainsKey(start))
            {
                Enter(start);
            }

            while (walk.TryPeek(out var at))
            {
                Work.Step();

                if (at.Next < at.Leads.Count)
                {
                    var next = at.Leads[at.Next++];

                    if (!steps.TryGetValue(next, out var seen))
                    {
                        Enter(next);
                    }
                    else if (seen.Open)
                    {
                        at.Low = Math.Min(at.Low, seen.Low);
                    }

                    continue;
                }

                walk.Pop();

                if (walk.TryPeek(out var from))
                {
                    from.Low = Math.Min(from.Low, at.Low);
                }

                if (at.Low != at.Order)
                {
                    continue;
                }

                var ring = new List<T>();
                Step<T> last;

                do
                {
                    last = open.Pop();
                    last.Open = false;
                    ring.Add(last.Of);
                }
                while (last != at);

                yield return ring;
            }
        }

        void Enter(T of)
        {
            var step = new Step<T>(of, steps.Count, leads(of));
            steps[of] = step;
            open.Push(step);
            walk.Push(step);
        }
    }

    /// <summary>One as the walk stands in it.</summary>
    private sealed class Step<T>(T of, int order, IReadOnlyList<T> leads)
    {
        internal T Of { get; } = of;

        internal int Order { get; } = order;

        internal IReadOnlyList<T> Leads { get; } = leads;

        internal int Next { get; set; }

        /// <summary>The first of the walk this one leads back to.</summary>
        internal int Low { get; set; } = order;

        internal bool Open { get; set; } = true;
    }
}
