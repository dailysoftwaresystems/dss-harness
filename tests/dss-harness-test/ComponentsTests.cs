using DssHarness.Core.Walks;

namespace DssHarness.Tests;

/// <summary>
/// The strongly connected sets of a graph: which nodes are one set, each set after every one it leads to, each node asked
/// once, lazily and at any depth.
/// </summary>
public sealed class ComponentsTests
{
    /// <summary>
    /// Nodes that all lead to one another are one set, however they do - a ring, a second ring that shares a node of the
    /// first, a node that leads to itself - and a node nothing leads back to is a set alone, one reached from a ring that
    /// closed before too. Each set comes after every one it leads to, its nodes in the order they were met.
    /// </summary>
    [Fact]
    public void NodesThatAllLeadToOneAnother_AreOneSet_AfterEverySetTheyLeadTo()
    {
        var graph = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["a"] = ["b", "g"],
            ["b"] = ["c"],
            ["c"] = ["b", "d", "e"],
            ["d"] = ["c", "h"],
            ["e"] = ["f"],
            ["f"] = ["f"],
            ["g"] = ["f", "h", "b"],
            ["h"] = [],
        };

        Assert.Equal(["h", "f", "e", "bcd", "g", "a"], Sets(["a"], graph));
    }

    /// <summary>
    /// A node that leads back to one of a set that is closed is none of it: only a way that comes back makes one, so two
    /// nodes that lead to one ring and to each other one way are three sets.
    /// </summary>
    [Fact]
    public void ANodeThatLeadsToAClosedSet_IsNoneOfIt()
    {
        var graph = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["a"] = ["x", "b"],
            ["b"] = ["y"],
            ["x"] = ["y"],
            ["y"] = ["x"],
        };

        Assert.Equal(["xy", "b", "a"], Sets(["a"], graph));
    }

    /// <summary>Each start not reached before begins again, in its order: what it leads to that is told already is not told again.</summary>
    [Fact]
    public void EachStart_IsWalkedFrom_AndWhatIsToldIsToldOnce()
    {
        var graph = new Dictionary<string, string[]>(StringComparer.Ordinal) { ["a"] = ["b"], ["b"] = [], ["c"] = ["b"], ["d"] = ["c"] };

        Assert.Equal(["b", "a", "c", "d"], Sets(["a", "b", "c", "a", "d"], graph));
        Assert.Empty(Sets([], graph));
    }

    /// <summary>Nodes are one where the comparer given says they are, and else where they equal one another.</summary>
    [Fact]
    public void AComparer_SaysWhichNodesAreOne()
    {
        var graph = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase) { ["a"] = ["B"], ["b"] = ["A"], ["c"] = [] };

        Assert.Equal(["aB"], Told(Components.Of(["a"], node => graph[node], StringComparer.OrdinalIgnoreCase)));
        Assert.Equal(["Ab", "B", "a"], Told(Components.Of(["a"], node => node switch { "a" => ["B"], "B" => ["A"], "A" => ["b"], _ => (string[])["A"] })));
    }

    /// <summary>A node is asked its next ones once, however many lead to it, and none is before the sets are asked for or after the last that is.</summary>
    [Fact]
    public void ANode_IsAskedItsNextOnesOnce_AndOnlyAsTheSetsAreRead()
    {
        var asked = new List<string>();
        var left = new List<string>();
        var graph = new Dictionary<string, string[]>(StringComparer.Ordinal) { ["a"] = ["b", "c"], ["b"] = ["d"], ["c"] = ["d", "b"], ["d"] = [] };

        IEnumerable<string> Next(string node)
        {
            asked.Add(node);

            try
            {
                foreach (var next in graph[node])
                {
                    yield return next;
                }
            }
            finally
            {
                left.Add(node);
            }
        }

        var sets = Told(Components.Of(["a"], Next, StringComparer.Ordinal));
        Assert.Empty(asked);

        // What was asked and not read to its end is let go of too, once no more is read.
        Assert.Equal(["d"], sets.Take(1));
        Assert.Equal(["a", "b", "d"], asked);
        Assert.Equal(["d", "b", "a"], left);

        asked.Clear();
        Assert.Equal(["d", "b", "c", "a"], sets);
        Assert.Equal(["a", "b", "d", "c"], asked);
    }

    /// <summary>A missing start or way on is refused as it is given, before any set is asked for.</summary>
    [Fact]
    public void AMissingArgument_IsRefusedAtOnce()
    {
        Assert.Equal("starts", Assert.Throws<ArgumentNullException>(() => Components.Of(null!, (int node) => [node])).ParamName);
        Assert.Equal("next", Assert.Throws<ArgumentNullException>(() => Components.Of<int>([1], null!)).ParamName);
    }

    /// <summary>
    /// A chain of two hundred thousand nodes and a ring of as many are walked on a stack of the walk's own, in a thread
    /// whose stack would hold no such recursion: each node of the chain a set alone, the last of it first, and the ring one
    /// set.
    /// </summary>
    [Fact]
    public void AChainAndARingOfAnyLength_AreWalkedOnNoThreadsStack()
    {
        const int Length = 200_000;
        List<int> firsts = [];
        List<int> ring = [];

        var thread = new Thread(
            () =>
            {
                firsts = [.. Components.Of([0], node => node + 1 < Length ? [node + 1] : Array.Empty<int>()).Select(set => set.Count == 1 ? set[0] : -1)];
                ring = [.. Components.Of([0], node => [(node + 1) % Length]).Select(set => set.Count)];
            },
            256 * 1024);

        thread.Start();
        thread.Join();

        Assert.Equal(Enumerable.Range(0, Length).Reverse(), firsts);
        Assert.Equal([Length], ring);
    }

    /// <summary>The sets of <paramref name="graph"/> reached from <paramref name="starts"/>, each its nodes' names together, taken to a hundred: one that never ended fails here.</summary>
    private static IEnumerable<string> Sets(string[] starts, Dictionary<string, string[]> graph)
        => Told(Components.Of(starts, node => graph[node], StringComparer.Ordinal).Take(100));

    /// <summary>Each of <paramref name="sets"/> as its nodes' names together.</summary>
    private static IEnumerable<string> Told(IEnumerable<IReadOnlyList<string>> sets) => sets.Select(set => string.Concat(set));
}
