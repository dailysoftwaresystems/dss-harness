using DssHarness.Core.Walks;

namespace DssHarness.Tests;

/// <summary>What tells one state of all a node reaches from another (<see cref="ReachedDigests"/>).</summary>
public sealed class ReachedDigestsTests
{
    /// <summary>A node's digest moves with what any node it reaches holds, through a round of nodes too, and with a way that moves, and with nothing it does not reach.</summary>
    [Fact]
    public void ANodesDigest_MovesWithAllItReaches_AndNothingElse()
    {
        var ways = new Dictionary<string, string[]>(StringComparer.Ordinal) { ["a"] = ["b"], ["b"] = ["c"], ["c"] = ["b", "d"], ["d"] = [], ["e"] = ["d"] };
        var holds = ways.Keys.ToDictionary(node => node, _ => "1", StringComparer.Ordinal);
        IReadOnlyDictionary<string, string> Now() => ReachedDigests.Of(ways.Keys, node => ways[node], node => holds[node]);
        var before = Now();

        Assert.Equal(["a", "b", "c", "d", "e"], Moved(() => holds["d"] = "2"));
        Assert.Equal(["a", "b", "c"], Moved(() => holds["c"] = "2"));
        Assert.Equal(["a"], Moved(() => ways["a"] = ["b", "d"]));

        List<string> Moved(Action edit)
        {
            edit();
            var after = Now();
            var moved = after.Where(node => before[node.Key] != node.Value).Select(node => node.Key).Order(StringComparer.Ordinal).ToList();
            before = after;
            return moved;
        }
    }

    /// <summary>A line of nodes is told in a step for each, however long.</summary>
    [Fact]
    public void ALineOfNodes_IsToldInAStepForEach()
        => LinearWork.HoldsAtAnySize(size => () => Assert.Equal(size, ReachedDigests.Of(["0"], node => int.Parse(node, System.Globalization.CultureInfo.InvariantCulture) is var at && at + 1 < size ? [$"{at + 1}"] : [], node => node).Count));
}
