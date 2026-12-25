using System.Numerics;
using DssHarness.Core;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>Which nodes of a graph each node leads to, however many edges along (<see cref="Reach{T}"/>): the answer, and the work of finding it.</summary>
public sealed class ReachTests
{
    /// <summary>
    /// Every graph of four nodes, rings and all, answers each pair of them as following the edges from the one to the other
    /// does - asked of every node, and of two of them alone, where the others lead to one another and are never said led to.
    /// Red where a ring's nodes are ended apart, or what meets is put together wrong.
    /// </summary>
    [Fact]
    public void EveryGraphOfFourNodes_AnswersEachPair_AsFollowingItsEdgesDoes()
    {
        object[] nodes = [new(), new(), new(), new()];
        (int From, int To)[] pairs = [.. from one in Enumerable.Range(0, 4) from other in Enumerable.Range(0, 4) where one != other select (one, other)];
        var wrong = new List<string>();

        for (var graph = 0; graph < 1 << pairs.Length; graph++)
        {
            var edges = pairs.Where((_, at) => (graph & (1 << at)) != 0).ToLookup(edge => edge.From, edge => edge.To);

            IEnumerable<object> Edges(object node) => edges[Array.IndexOf(nodes, node)].Select(to => nodes[to]);

            var each = new Reach<object>(nodes, Edges, _ => true);
            var two = new Reach<object>(nodes, Edges, node => Array.IndexOf(nodes, node) is 1 or 2);

            Assert.Equal((4, 2), (each.Asked, two.Asked));

            for (var from = 0; from < 4; from++)
            {
                var followed = new HashSet<int>();
                var next = new Stack<int>(edges[from]);

                while (next.TryPop(out var at))
                {
                    if (followed.Add(at))
                    {
                        foreach (var to in edges[at])
                        {
                            next.Push(to);
                        }
                    }
                }

                wrong.AddRange(Enumerable.Range(0, 4)
                    .Where(to => each.From(nodes[from]).Holds(each.NumberOf(nodes[to])) != followed.Contains(to)
                        || two.From(nodes[from]).Holds(two.NumberOf(nodes[to])) != (to is 1 or 2 && followed.Contains(to)))
                    .Select(to => $"graph {graph}: {from} to {to}"));
            }
        }

        Assert.Empty(wrong);
    }

    /// <summary>
    /// A graph whose ways part and meet again at every level - each of two nodes leading to both of the level below, 10,
    /// 1,000 and 100,000 levels deep, every node asked for - is walked in work linear in it, and what its top leads to is
    /// every node below. Red where what a node leads to is copied for each node that leads to it.
    /// </summary>
    [Fact]
    public void WaysThatPartAndMeetAtEveryLevel_AreWalked_InWorkLinearInTheGraph()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                object[] nodes = [.. Enumerable.Range(0, 2 * size).Select(_ => new object())];
                var places = nodes.Select((node, at) => (node, at)).ToDictionary(one => one.node, one => one.at, ReferenceEqualityComparer.Instance);

                return () =>
                {
                    var reach = new Reach<object>(nodes, node => places[node] < 2 ? [] : nodes[((places[node] & ~1) - 2)..(places[node] & ~1)], _ => true);

                    Assert.All(nodes[..^2], node => Assert.True(reach.From(nodes[^1]).Holds(reach.NumberOf(node))));
                    Assert.False(reach.From(nodes[^1]).Holds(reach.NumberOf(nodes[^2])));
                };
            },
            "ways that part and meet at every level");

    /// <summary>
    /// What a chain picks up along its way is kept as one run, whatever else the graph holds: a chain of 10, 1,000 and
    /// 100,000 nodes, each leading to the one before it and to one node of its own, declared after twice as many of those
    /// - every other one led to by nothing - is walked in work linear in the graph. Red where the walk begins at the nodes
    /// in the order given, not at what nothing leads to: what each node of the chain leads to is then as many runs as it
    /// has picked up.
    /// </summary>
    [Fact]
    public void WhatAChainPicksUpAlongItsWay_IsKept_InWorkLinearInTheGraph()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                object[] nodes = [.. Enumerable.Range(0, 3 * size).Select(_ => new object())];
                var places = nodes.Select((node, at) => (node, at)).ToDictionary(one => one.node, one => one.at, ReferenceEqualityComparer.Instance);

                return () =>
                {
                    var reach = new Reach<object>(
                        nodes,
                        node => (places[node] - (2 * size)) switch
                        {
                            < 0 => [],
                            0 => [nodes[0]],
                            var along => [nodes[places[node] - 1], nodes[2 * along]],
                        },
                        _ => true);

                    Assert.Single(reach.From(nodes[^1]).Runs);

                    for (var at = 0; at < 2 * size; at++)
                    {
                        Assert.Equal(at % 2 == 0, reach.From(nodes[^1]).Holds(reach.NumberOf(nodes[at])));
                    }
                };
            },
            "what a chain picks up along its way");

    /// <summary>
    /// What a chain above one crossing leads to shares the crossing's runs: of twice 10, 1,000 and 100,000 nodes, one node
    /// that leads to each, another to every other one, and a chain of as many that leads to the other, what each link leads
    /// to - every other node, and the links under it - is found in work linear in the graph. Red where the runs a node leads
    /// to are copied for each node that leads to a little more (Reached.Together).
    /// </summary>
    [Fact]
    public void AChainAboveOneCrossing_SharesItsRuns_InWorkLinearInTheGraph()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var (nodes, edges) = ChainAboveACrossing(size);

                return () =>
                {
                    var reach = new Reach<object>(nodes, edges, _ => true);
                    var top = reach.From(nodes[^1]);

                    // Every other node alone, and the crossing with the links under the last, one run.
                    Assert.Equal(size + 1, top.Count);

                    for (var at = 0; at < nodes.Length; at++)
                    {
                        Assert.Equal(at < 2 * size ? at % 2 == 0 : at > 2 * size && at < nodes.Length - 1, top.Holds(reach.NumberOf(nodes[at])));
                    }
                };
            },
            "a chain above one crossing");

    /// <summary>
    /// What each link of a chain above one crossing leads to is weighed on one way down the crossing's runs: each node of
    /// the graph of <see cref="AChainAboveOneCrossing_SharesItsRuns_InWorkLinearInTheGraph"/> weighing one, at 10, 1,000 and
    /// 100,000 links, each is asked what it leads to weighs in steps that are the graph's, and for each link twice as many as
    /// the crossing's runs are halved, at most. Red where each run is weighed for each link (ReachedWeights.Of).
    /// </summary>
    [Fact]
    public void WhatEachLinkAboveOneCrossingLeadsTo_IsWeighed_OnOneWayDownItsRuns()
        => LinearWork.AtAnySize(size =>
        {
            var (nodes, edges) = ChainAboveACrossing(size);
            var reach = new Reach<object>(nodes, edges, _ => true);

            var steps = Work.Counted(() =>
            {
                var weights = new ReachedWeights(reach.Asked);

                foreach (var node in nodes)
                {
                    weights.Give(reach.NumberOf(node), 1);
                }

                for (var link = 0; link < size; link++)
                {
                    Assert.Equal(size + 1 + link, (int)weights.Of(reach.From(nodes[(2 * size) + 2 + link])));
                }
            });

            Assert.InRange(steps, nodes.Length, (2 * nodes.Length) + (2L * size * (BitOperations.Log2((uint)size) + 1)));
        });

    /// <summary>The nodes and edges of twice <paramref name="size"/> nodes that lead nowhere, one that leads to each of them, one that leads to every other one, and a chain of <paramref name="size"/> links that leads to that one, its last the last node.</summary>
    private static (object[] Nodes, Func<object, IEnumerable<object>> Edges) ChainAboveACrossing(int size)
    {
        object[] nodes = [.. Enumerable.Range(0, (3 * size) + 2).Select(_ => new object())];
        var places = nodes.Select((node, at) => (node, at)).ToDictionary(one => one.node, one => one.at, ReferenceEqualityComparer.Instance);

        return (nodes, node => (places[node] - (2 * size)) switch
        {
            < 0 => [],
            0 => nodes[..(2 * size)],
            1 => Enumerable.Range(0, size).Select(at => nodes[2 * at]),
            _ => [nodes[places[node] - 1]],
        });
    }

    /// <summary>
    /// What is put together holds what each held, in runs that do not touch, and changes none of them: two hundred numbers
    /// in an order of no pattern put in one at a time, and every two of what that made put together, each answered as a set
    /// of the numbers answers, its runs the set's, balanced - no part of it more than one way down longer than the one
    /// beside it. Red where runs that touch are kept apart, a run is lost, what was put together is changed, or it is not
    /// balanced.
    /// </summary>
    [Fact]
    public void WhatIsPutTogether_HoldsWhatEachHeld_InBalancedRunsThatDoNotTouch()
    {
        const int Numbers = 200;

        var made = new List<(Reached Reached, SortedSet<int> Held)> { (Reached.Nothing, []) };

        // Each number from 1 to 200 once: a multiplier that shares no divisor with 211, a prime, walks every number below it.
        foreach (var number in Enumerable.Range(1, 210).Select(at => at * 97 % 211).Where(number => number <= Numbers))
        {
            var (reached, held) = made[^1];
            made.Add((Reached.Together([reached, Reached.One(number)]), [.. held, number]));
        }

        Assert.Equal(Numbers, made[^1].Held.Count);
        Assert.Equal([(1, Numbers)], made[^1].Reached.Runs);

        // Those of every seventh number beside the rest, so that what is put together crosses.
        var sevenths = made.Select(one => (
            Reached: Reached.Together(one.Held.Where(number => number % 7 == 0).Select(Reached.One)),
            Held: new SortedSet<int>(one.Held.Where(number => number % 7 == 0)))).ToList();

        foreach (var (one, other) in from one in made where one.Held.Count % 9 == 0 from other in sevenths select (one, other))
        {
            Same([.. one.Held, .. other.Held], Reached.Together([one.Reached, other.Reached]));
            Same([.. one.Held, .. other.Held], Reached.Together([other.Reached, one.Reached]));
        }

        Assert.All(made, one => Same(one.Held, one.Reached));
        Assert.All(sevenths, one => Same(one.Held, one.Reached));

        static void Same(SortedSet<int> held, Reached reached)
        {
            var runs = new List<(int First, int Last)>();

            foreach (var number in held)
            {
                if (runs is [.., var last] && last.Last == number - 1)
                {
                    runs[^1] = (last.First, number);
                }
                else
                {
                    runs.Add((number, number));
                }
            }

            Assert.Equal(runs, reached.Runs);
            Assert.Equal(runs.Count, reached.Count);
            Assert.Equal(Enumerable.Range(0, Numbers + 2).Where(held.Contains), Enumerable.Range(0, Numbers + 2).Where(reached.Holds));
            Balanced(reached);
        }

        static void Balanced(Reached reached)
        {
            if (reached.Any)
            {
                Assert.InRange(reached.Below.Height - reached.Above.Height, -1, 1);
                Balanced(reached.Below);
                Balanced(reached.Above);
            }
        }
    }

    /// <summary>
    /// A weight given once what holds its node was asked counts from then on, in it and in what shares its runs; what was
    /// given before is answered as it was. Red where a part is kept as it weighed before each of its nodes was given its
    /// weight (ReachedWeights.Of).
    /// </summary>
    [Fact]
    public void AWeightGivenOnceOthersWereAsked_CountsFromThenOn()
    {
        var some = Reached.Together([Reached.One(1), Reached.One(3), Reached.One(5)]);
        var more = Reached.Together([some, Reached.One(7)]);
        var weights = new ReachedWeights(7);

        weights.Give(1, 10);
        weights.Give(3, 100);

        Assert.Equal(110, (int)weights.Of(some));
        Assert.Equal(110, (int)weights.Of(more));

        weights.Give(5, 1_000);

        Assert.Equal(1_110, (int)weights.Of(some));
        Assert.Equal(1_110, (int)weights.Of(more));

        weights.Give(7, 10_000);

        Assert.Equal(1_110, (int)weights.Of(some));
        Assert.Equal(11_110, (int)weights.Of(more));
        Assert.Equal(0, (int)weights.Of(Reached.Nothing));
    }
}
