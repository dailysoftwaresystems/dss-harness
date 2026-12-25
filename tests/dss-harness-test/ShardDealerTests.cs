using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>Which shard each unit of a leg's tests is dealt to.</summary>
public sealed class ShardDealerTests
{
    /// <summary>The heaviest unit is dealt first, each to the shard lightest so far, as the repository's own CI deals.</summary>
    [Fact]
    public void Units_are_dealt_heaviest_first_to_the_lightest_shard()
    {
        // Six, four, three and two with no time measured: seven, five, four and three with each unit's own.
        var dealt = ShardDealer.Deal([Unit("c", 3), Unit("a", 6), Unit("d", 2), Unit("b", 4)], shards: 2);

        Assert.Equal([["a", "d"], ["b", "c"]], Names(dealt));
    }

    /// <summary>The same units deal the same shards whatever order a runner lists them in, ties by name.</summary>
    [Fact]
    public void The_order_units_are_listed_in_changes_no_shard()
    {
        List<TestUnit> units = [.. Enumerable.Range(0, 24).Select(at => Unit($"unit{at:00}", at % 4))];
        var dealt = Names(ShardDealer.Deal(units, shards: 5));

        units.Reverse();

        Assert.Equal(dealt, Names(ShardDealer.Deal(units, shards: 5)));
        Assert.Equal("unit03", ShardDealer.Deal(units, shards: 5)[0][0].Name);
    }

    /// <summary>
    /// A name listed more than once counts once, so a theory one listing has more rows of than another - VSTest writes its
    /// name again for each batch it finds, and a batch ends by time - changes no shard. Counted by its rows, 't' would be
    /// dealt first, and 'a' to the second shard: run by one machine, the first of the shards dealt so and, by another, the
    /// second of those dealt here would leave 'a' in neither, and both would pass.
    /// </summary>
    [Fact]
    public void A_name_listed_more_than_once_changes_no_shard()
    {
        Assert.Equal([["a", "t"], ["b"]], Names(ShardDealer.Deal(Listed(1), shards: 2)));
        Assert.Equal([["a", "t"], ["b"]], Names(ShardDealer.Deal(Listed(5), shards: 2)));
        Assert.Equal(ShardDealer.FingerprintOf(Listed(1)), ShardDealer.FingerprintOf(Listed(5)));

        static IReadOnlyList<TestUnit> Listed(int rows)
            => [new TestUnit("t", [.. Enumerable.Range(0, rows).Select(row => new ListedTest("t.theory", $"{row}"))]), Unit("a", 2), Unit("b", 2)];
    }

    /// <summary>
    /// What units are dealt from is said alike by every machine that listed the same ones, in whatever order: 16
    /// characters, which any other unit, name, or choice of what is dealt as one changes.
    /// </summary>
    [Fact]
    public void What_units_are_dealt_from_is_said_alike_wherever_they_are_the_same()
    {
        List<TestUnit> units = [Unit("a", 2), Unit("b", 1)];

        Assert.Equal("a77a30f87849f711", ShardDealer.FingerprintOf(units));
        Assert.Equal("a77a30f87849f711", ShardDealer.FingerprintOf([Unit("b", 1), new TestUnit("a", [.. units[0].Tests.Reverse()])]));
        Assert.Equal(
            4,
            new IReadOnlyList<TestUnit>[]
            {
                units,
                [Unit("a", 2), Unit("b", 2)],
                [Unit("a", 2), Unit("b", 1), Unit("c", 0)],
                [Unit("a", 2) with { Together = "db" }, Unit("b", 1) with { Together = "db" }],
            }.Select(ShardDealer.FingerprintOf).Distinct().Count());
    }

    /// <summary>A unit the leg timed weighs what it took, however few tests it holds.</summary>
    [Fact]
    public void A_measured_unit_weighs_what_it_took()
    {
        var costs = new Dictionary<string, double> { ["slow"] = 60, ["many"] = 1, ["some"] = 1, ["few"] = 1 };
        var dealt = ShardDealer.Deal([Unit("many", 50), Unit("some", 40), Unit("few", 30), Unit("slow", 1)], shards: 2, costs);

        Assert.Equal([["slow"], ["few", "many", "some"]], Names(dealt));
    }

    /// <summary>
    /// A unit never timed weighs its tests' names and one more at the seconds the timed ones took for each of theirs, so a new
    /// unit is neither the heaviest nor the lightest by the scale it is counted on.
    /// </summary>
    [Fact]
    public void A_unit_never_timed_is_weighed_on_the_scale_of_those_that_were()
    {
        // A tenth of a second a test: the new unit of nine tests weighs one second, under 'timed' and over 'quick'.
        var costs = new Dictionary<string, double> { ["timed"] = 1.4, ["quick"] = 0.6 };
        var dealt = ShardDealer.Deal([Unit("new", 9), Unit("quick", 9), Unit("timed", 9)], shards: 3, costs);

        Assert.Equal([["timed"], ["new"], ["quick"]], Names(dealt));
    }

    /// <summary>
    /// Units that took no time at all are spread as any others: the shard that holds the fewest is the lighter of two
    /// that weigh alike, so no shard is left empty while there are units for each.
    /// </summary>
    [Fact]
    public void Units_that_weigh_nothing_leave_no_shard_empty()
    {
        var costs = new Dictionary<string, double> { ["a"] = 0, ["b"] = 0, ["c"] = 0, ["d"] = 0 };
        var dealt = ShardDealer.Deal([Unit("a", 1), Unit("b", 1), Unit("c", 1), Unit("d", 1)], shards: 3, costs);

        Assert.Equal([["a", "d"], ["b"], ["c"]], Names(dealt));
    }

    /// <summary>Every unit is in one shard and one only, whatever the count.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(7)]
    [InlineData(64)]
    public void Every_unit_is_dealt_once(int shards)
    {
        List<TestUnit> units = [.. Enumerable.Range(0, 90).Select(at => Unit($"unit{at:00}", (at * 7) % 11))];
        var dealt = ShardDealer.Deal(units, shards);

        Assert.Equal(shards, dealt.Count);
        Assert.Equal(units.Select(unit => unit.Name), dealt.SelectMany(shard => shard).Select(unit => unit.Name).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(dealt, shard => shard.Count == 0);
    }

    /// <summary>Fewer units than shards are one shard each, and none is made to hold nothing.</summary>
    [Fact]
    public void Fewer_units_than_shards_are_a_shard_each()
        => Assert.Equal([["a"], ["b"]], Names(ShardDealer.Deal([Unit("b", 1), Unit("a", 1)], shards: 8)));

    /// <summary>No unit at all is no shard.</summary>
    [Fact]
    public void No_units_are_no_shards() => Assert.Empty(ShardDealer.Deal([], shards: 4));

    /// <summary>Units that must run in one process are dealt as one, at their weights together, and count as one shard's worth.</summary>
    [Fact]
    public void Units_that_must_run_together_are_dealt_together()
    {
        var dealt = ShardDealer.Deal(
            [Unit("up", 1) with { Together = "db" }, Unit("one", 1) with { Together = "db" }, Unit("other", 4), Unit("last", 1)],
            shards: 2);

        // Two and two together weigh four: less than 'other', and more than 'last'.
        Assert.Equal([["other"], ["last", "one", "up"]], Names(dealt));
        Assert.Equal(
            [["one", "up"]],
            Names(ShardDealer.Deal([Unit("up", 1) with { Together = "db" }, Unit("one", 1) with { Together = "db" }], shards: 2)));
    }

    /// <summary>A count outside what a leg's tests may be split into is refused by the dealer too, not only where it was read.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(65)]
    public void A_count_outside_the_range_is_refused(int shards)
        => Assert.Throws<ArgumentOutOfRangeException>(() => ShardDealer.Deal([Unit("a", 1)], shards));

    private static TestUnit Unit(string name, int tests)
        => new(name, [.. Enumerable.Range(0, tests).Select(at => new ListedTest($"{name}.{at}", $"{name}.{at}"))]);

    private static IReadOnlyList<IReadOnlyList<string>> Names(IReadOnlyList<IReadOnlyList<TestUnit>> dealt)
        => [.. dealt.Select(shard => (IReadOnlyList<string>)[.. shard.Select(unit => unit.Name).Order(StringComparer.Ordinal)])];
}
