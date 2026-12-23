namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// Which nodes each node of a graph leads to, however many edges along: found for every node in one walk, so that whether
/// one leads to another is one look, however many pairs are asked of.
/// </summary>
/// <remarks>
/// <para>
/// Pure, and of any graph, rings among it: the walk is iterative, so no stack is spent on a graph however deep. Each node
/// is ended once everything it leads to is, the nodes of a ring together, and each node asked for is given the next number
/// as it ends. So what a node leads to lies in runs of numbers (<see cref="Reached"/>) - one run along a chain, down a
/// tree and wherever ways part and meet again, for the walk begins at what nothing leads to - and what leads to just the
/// same shares it.
/// </para>
/// <para>
/// The work is one step for each node and edge and, where ways meet, one for each run the narrower of them bring to the
/// widest: each put in on one way down its runs, halved again and again, every other run shared with it - so what leads to
/// a crossing, however long a chain of it, shares the crossing's runs and adds its own. Which pairs of a graph's nodes lead
/// to one another is no list this makes or keeps; a graph whose ways cross and never meet is kept as the runs they cross
/// in, and no way is known to answer that of every graph in less than it takes to look at them.
/// </para>
/// </remarks>
/// <typeparam name="T">What a node is, told apart by reference.</typeparam>
internal sealed class Reach<T>
    where T : class
{
    private readonly Dictionary<T, int> _places = new(ReferenceEqualityComparer.Instance);

    /// <summary>The number of each node asked for, from 1, by its place; 0 for a node that is not.</summary>
    private readonly int[] _numbers;

    /// <summary>What the edges of each node lead to, by its place.</summary>
    private readonly Reached[] _reached;

    /// <summary>Walks the graph.</summary>
    /// <param name="nodes">Every node, each once.</param>
    /// <param name="edges">The nodes a node's edges lead to, each one of <paramref name="nodes"/>: asked once for each node.</param>
    /// <param name="asked">Whether a node is one it may be asked whether another leads to.</param>
    public Reach(IReadOnlyList<T> nodes, Func<T, IEnumerable<T>> edges, Func<T, bool> asked)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(edges);
        ArgumentNullException.ThrowIfNull(asked);

        foreach (var node in nodes)
        {
            _places.Add(node, _places.Count);
        }

        _numbers = new int[nodes.Count];
        _reached = new Reached[nodes.Count];

        var along = new int[nodes.Count][];
        var ledTo = new bool[nodes.Count];

        for (var at = 0; at < nodes.Count; at++)
        {
            Work.Step();
            along[at] = [.. Work.Each(edges(nodes[at])).Select(next => _places[next])];

            foreach (var next in along[at])
            {
                ledTo[next] = true;
            }
        }

        // The order each node is met in, from 1, the earliest a ring it is on was met, and how far along its edges the walk is.
        var (met, ring, taken) = (new int[nodes.Count], new int[nodes.Count], new int[nodes.Count]);
        var path = new Stack<int>();
        var open = new Stack<int>();
        var order = 0;

        foreach (var start in Enumerable.Range(0, nodes.Count).Where(at => !ledTo[at]).Concat(Enumerable.Range(0, nodes.Count)))
        {
            if (met[start] != 0)
            {
                continue;
            }

            Meet(start);

            while (path.TryPeek(out var at))
            {
                Work.Step();

                if (taken[at] < along[at].Length)
                {
                    var next = along[at][taken[at]++];

                    if (met[next] == 0)
                    {
                        Meet(next);
                    }
                    else if (_reached[next] is null)
                    {
                        ring[at] = Math.Min(ring[at], met[next]);
                    }

                    continue;
                }

                path.Pop();

                if (path.TryPeek(out var before))
                {
                    ring[before] = Math.Min(ring[before], ring[at]);
                }

                if (ring[at] == met[at])
                {
                    End(at);
                }
            }
        }

        void Meet(int at)
        {
            met[at] = ring[at] = ++order;
            path.Push(at);
            open.Push(at);
        }

        // The node the walk met first of a ring, with every other of it - or a node on none, alone.
        void End(int first)
        {
            var together = new List<int>();

            do
            {
                together.Add(open.Pop());
            }
            while (together[^1] != first);

            // Beyond the ring: what each edge out of it leads to, and the node it leads to itself.
            var reached = new List<Reached>();

            foreach (var next in together.SelectMany(at => along[at]).Where(next => _reached[next] is not null))
            {
                reached.Add(_reached[next]);
                reached.Add(Reached.One(_numbers[next]));
            }

            foreach (var at in together.Where(at => asked(nodes[at])))
            {
                _numbers[at] = ++Asked;
            }

            // On a ring each node leads to every one of it, itself too.
            if (together.Count > 1)
            {
                reached.AddRange(together.Select(at => Reached.One(_numbers[at])));
            }

            var whole = Reached.Together(reached);

            foreach (var at in together)
            {
                _reached[at] = whole;
            }
        }
    }

    /// <summary>How many nodes it may be asked whether another leads to.</summary>
    public int Asked { get; private set; }

    /// <summary>What <paramref name="node"/>'s edges lead to, however many along - itself only on a ring - or nothing for what is no node of the graph.</summary>
    /// <param name="node">A node, or none.</param>
    public Reached From(T? node) => node is not null && _places.TryGetValue(node, out var at) ? _reached[at] : Reached.Nothing;

    /// <summary>What an edge to <paramref name="node"/> leads to: the node, and all it leads to.</summary>
    /// <param name="node">A node.</param>
    public Reached Along(T node) => Reached.Together([From(node), Reached.One(NumberOf(node))]);

    /// <summary>The number <paramref name="node"/> is known by in a <see cref="Reached"/>; 0 where it is not asked for, which none holds.</summary>
    /// <param name="node">A node, or none.</param>
    public int NumberOf(T? node) => node is not null && _places.TryGetValue(node, out var at) ? _numbers[at] : 0;
}

/// <summary>
/// The nodes asked for that a node leads to (<see cref="Reach{T}"/>), as the runs of their numbers: a balanced tree of the
/// runs, sorted, that is never changed - what is made of it by a run more is a tree of its own, whose parts are this one's
/// but for those on one way down (<see cref="With"/>). Every walk down it is as short as its runs halved again and again.
/// </summary>
internal sealed class Reached
{
    /// <summary>What leads to no node asked for: the end of every way down.</summary>
    public static readonly Reached Nothing = new();

    private Reached() => Below = Above = this;

    private Reached(Reached below, (int First, int Last) run, Reached above)
    {
        Below = below;
        Run = run;
        Above = above;
        Height = Math.Max(below.Height, above.Height) + 1;
        Count = below.Count + 1 + above.Count;
        Nodes = below.Nodes + run.Last - run.First + 1 + above.Nodes;
    }

    /// <summary>Its part of the runs below <see cref="Run"/>.</summary>
    public Reached Below { get; }

    /// <summary>The run the tree parts its others by: none of them touches it.</summary>
    public (int First, int Last) Run { get; }

    /// <summary>Its part of the runs above <see cref="Run"/>.</summary>
    public Reached Above { get; }

    /// <summary>How many runs the longest way down meets: of two parts beside each other never more than one more in the one.</summary>
    public int Height { get; }

    /// <summary>How many runs it holds.</summary>
    public int Count { get; }

    /// <summary>How many nodes asked for its runs hold together.</summary>
    public int Nodes { get; }

    /// <summary>Whether it holds a node at all.</summary>
    public bool Any => Count > 0;

    /// <summary>The runs of the numbers it holds, the lowest first, none touching the next.</summary>
    public IEnumerable<(int First, int Last)> Runs
    {
        get
        {
            var above = new Stack<Reached>();

            for (var at = this; at.Any || above.Count > 0; at = at.Above)
            {
                for (; at.Any; at = at.Below)
                {
                    above.Push(at);
                }

                at = above.Pop();
                yield return at.Run;
            }
        }
    }

    /// <summary>One node alone, by its number; nothing for 0, the number of a node not asked for.</summary>
    /// <param name="number">The number.</param>
    public static Reached One(int number) => number == 0 ? Nothing : new(Nothing, (number, number), Nothing);

    /// <summary>
    /// What every one of <paramref name="reached"/> holds, together: the one of them of the most runs with each run of the
    /// others put in (<see cref="With"/>), so that all it held is shared, and where the others add nothing it is answered as
    /// it is. One step for each of them and for each run of the narrower.
    /// </summary>
    /// <param name="reached">What is put together.</param>
    public static Reached Together(IEnumerable<Reached> reached)
    {
        var apart = Work.Each(reached.Where(one => one.Any)).Distinct().ToList();
        var widest = apart.MaxBy(one => one.Count) ?? Nothing;
        var whole = widest;

        foreach (var run in Work.Each(apart.Where(one => !ReferenceEquals(one, widest)).SelectMany(one => one.Runs)))
        {
            whole = whole.With(run);
        }

        return whole;
    }

    /// <summary>Whether it holds the node numbered <paramref name="number"/>: one look, halving the runs.</summary>
    /// <param name="number">The number; 0 for a node not asked for, which none holds.</param>
    public bool Holds(int number) => Holds((number, number));

    /// <summary>Whether one of its runs holds the whole of <paramref name="run"/>.</summary>
    private bool Holds((int First, int Last) run)
    {
        var at = this;

        while (at.Any)
        {
            if (at.Run.Last < run.First)
            {
                at = at.Above;
            }
            else if (at.Run.First > run.First)
            {
                at = at.Below;
            }
            else
            {
                return run.Last <= at.Run.Last;
            }
        }

        return false;
    }

    /// <summary>
    /// What it holds and <paramref name="run"/>: itself where it holds the run whole; else a tree that shares every part of
    /// this one no way down to the run goes through, each run the run meets or touches one with it.
    /// </summary>
    private Reached With((int First, int Last) run)
    {
        if (Holds(run))
        {
            return this;
        }

        // A run that ends just before it, or begins just after it, touches it.
        var (before, after) = (run.First - 1, run.Last + 1);
        var (first, last) = run;

        for (var at = this; at.Any;)
        {
            if (at.Run.Last < before)
            {
                at = at.Above;
            }
            else
            {
                first = Math.Min(first, at.Run.First);
                at = at.Below;
            }
        }

        for (var at = this; at.Any;)
        {
            if (at.Run.First > after)
            {
                at = at.Below;
            }
            else
            {
                last = Math.Max(last, at.Run.Last);
                at = at.Above;
            }
        }

        return Joined(EndingBefore(before), (first, last), BeginningAfter(after));
    }

    /// <summary>The runs that end before <paramref name="number"/>.</summary>
    private Reached EndingBefore(int number)
        => !Any ? this : Run.Last < number ? Joined(Below, Run, Above.EndingBefore(number)) : Below.EndingBefore(number);

    /// <summary>The runs that begin after <paramref name="number"/>.</summary>
    private Reached BeginningAfter(int number)
        => !Any ? this : Run.First > number ? Joined(Below.BeginningAfter(number), Run, Above) : Above.BeginningAfter(number);

    /// <summary>
    /// The tree of <paramref name="below"/>, <paramref name="run"/> and <paramref name="above"/>, in that order: the lower of
    /// the two parts joined down the near side of the higher, to where their heights meet, and balanced on the way back.
    /// </summary>
    private static Reached Joined(Reached below, (int First, int Last) run, Reached above)
        => below.Height > above.Height + 1 ? Balanced(below.Below, below.Run, Joined(below.Above, run, above))
            : above.Height > below.Height + 1 ? Balanced(Joined(below, run, above.Below), above.Run, above.Above)
            : new Reached(below, run, above);

    /// <summary>
    /// The tree of <paramref name="below"/>, <paramref name="run"/> and <paramref name="above"/>, each balanced and neither
    /// more than two higher than the other: turned where it is two, once or - where the near side of the higher is what makes
    /// it so - twice, as an AVL tree is.
    /// </summary>
    private static Reached Balanced(Reached below, (int First, int Last) run, Reached above)
        => below.Height > above.Height + 1
            ? below.Below.Height >= below.Above.Height
                ? new(below.Below, below.Run, new(below.Above, run, above))
                : new(new(below.Below, below.Run, below.Above.Below), below.Above.Run, new(below.Above.Above, run, above))
            : above.Height > below.Height + 1
                ? above.Above.Height >= above.Below.Height
                    ? new(new(below, run, above.Below), above.Run, above.Above)
                    : new(new(below, run, above.Below.Below), above.Below.Run, new(above.Below.Above, above.Run, above.Above))
                : new(below, run, above);
}

/// <summary>
/// A weight for each node asked for (<see cref="Reach{T}"/>), by its number, and what the nodes of a <see cref="Reached"/>
/// weigh together: each run of them one look, however many nodes it holds, so what a node leads to is weighed without being
/// listed - and each part of its runs weighed once, however many share it, so that of a long chain above one crossing each
/// link costs one way down. A weight may be given once others were asked for: a node whose weight is not given yet weighs
/// nothing, and a part that holds one is weighed again where it is asked again.
/// </summary>
/// <param name="asked">How many nodes are asked for (<see cref="Reach{T}.Asked"/>).</param>
internal sealed class ReachedWeights(int asked)
{
    /// <summary>The weights of a stretch of numbers ending at each number, as long as the number's lowest bit, and how many of them were given: what a number and those before it weigh is the sum of as few of them as the number has bits.</summary>
    private readonly (Int128 Weight, int Given)[] _stretches = new (Int128 Weight, int Given)[asked + 1];

    /// <summary>What each part asked weighs, each of its nodes given its weight.</summary>
    private readonly Dictionary<Reached, Int128> _parts = new(ReferenceEqualityComparer.Instance);

    /// <summary>Gives the node numbered <paramref name="number"/> its weight, once.</summary>
    /// <param name="number">The node's number, from 1.</param>
    /// <param name="weight">What it weighs.</param>
    public void Give(int number, long weight)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(number, 1);

        Work.Step();

        for (var at = number; at < _stretches.Length; at += at & -at)
        {
            _stretches[at].Weight += weight;
            _stretches[at].Given++;
        }
    }

    /// <summary>What the nodes <paramref name="reached"/> holds weigh together: a look for each part of it not weighed before.</summary>
    /// <param name="reached">Nodes of the graph the weights are of.</param>
    public Int128 Of(Reached reached)
    {
        ArgumentNullException.ThrowIfNull(reached);

        return Weighed(reached).Weight;
    }

    /// <summary>What <paramref name="part"/> weighs, and whether each of its nodes was given its weight: a part whose nodes all were is kept, for nothing it weighs changes any more.</summary>
    private (Int128 Weight, bool Given) Weighed(Reached part)
    {
        if (!part.Any)
        {
            return (Int128.Zero, true);
        }

        if (_parts.TryGetValue(part, out var kept))
        {
            return (kept, true);
        }

        Work.Step();

        var below = Weighed(part.Below);
        var above = Weighed(part.Above);
        var (first, last) = part.Run;
        var (to, from) = (To(last), To(first - 1));
        var weight = below.Weight + to.Weight - from.Weight + above.Weight;
        var given = below.Given && above.Given && to.Given - from.Given == last - first + 1;

        if (given)
        {
            _parts[part] = weight;
        }

        return (weight, given);
    }

    /// <summary>What the nodes numbered <paramref name="number"/> and before weigh, and how many of them were given their weight.</summary>
    private (Int128 Weight, int Given) To(int number)
    {
        var (weight, given) = (Int128.Zero, 0);

        for (var at = number; at > 0; at -= at & -at)
        {
            weight += _stretches[at].Weight;
            given += _stretches[at].Given;
        }

        return (weight, given);
    }
}
