using System.Text;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// Which shard each unit of a leg's tests runs in: the one owner of that rule, which is the one this repository's own CI
/// deals its suite by. The units are dealt heaviest first, each to the shard lightest so far, ties by name, so the same
/// units at the same weights are dealt alike on every machine. A unit weighs the seconds it took where they are known; one
/// never timed weighs the names of its tests and one more for itself, at the seconds the timed ones took for each of
/// theirs, so both are weighed on one scale; and where none is known, counts alone. A name counts once however often it
/// was listed: how many rows a theory has, and how often a runner lists it, may differ from one listing to the next. Of two
/// shards that weigh alike the one holding fewer units is the lighter, so units that took no time are spread as well and no
/// shard is empty while there are units for each. Units that must run in one process (<see cref="TestUnit.Together"/>) are
/// dealt as one.
/// </summary>
public static class ShardDealer
{
    /// <summary>The fewest shards a leg's tests are asked to run in: one, which is every test in one process.</summary>
    public const int Fewest = 1;

    /// <summary>
    /// The most shards a leg's tests are asked to run in: a planned range of how they are dealt, which drops nothing -
    /// every unit runs however many shards are asked, in one each where there are fewer units, and a count past it is
    /// refused, never cut.
    /// </summary>
    public const int Most = 64;

    /// <summary>Whether <paramref name="shards"/> is a count a leg's tests may be asked to run in.</summary>
    /// <param name="shards">The count asked.</param>
    public static bool Holds(int shards) => shards is >= Fewest and <= Most;

    /// <summary>
    /// Deals <paramref name="units"/> into <paramref name="shards"/> shards, or into one each where there are fewer to deal:
    /// every unit in one shard and one only, and no shard empty.
    /// </summary>
    /// <param name="units">The units, each named once, in any order.</param>
    /// <param name="shards">How many shards were asked for.</param>
    /// <param name="seconds">
    /// What each unit took when it was last timed, by name; none for counts alone, which is what every machine that deals
    /// one run's shards apart agrees on.
    /// </param>
    public static IReadOnlyList<IReadOnlyList<TestUnit>> Deal(
        IReadOnlyList<TestUnit> units,
        int shards,
        IReadOnlyDictionary<string, double>? seconds = null)
    {
        ArgumentNullException.ThrowIfNull(units);
        ArgumentOutOfRangeException.ThrowIfLessThan(shards, Fewest);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(shards, Most);

        var rate = RateOf(units, seconds);

        // Each with its name, which a tie is settled by: of units dealt as one, the first of theirs.
        var dealt = DealtAsOne(units)
            .Select(group => (Units: group, group[0].Name, Weight: group.Sum(unit => WeightOf(unit, seconds, rate))))
            .OrderByDescending(group => group.Weight)
            .ThenBy(group => group.Name, StringComparer.Ordinal)
            .ToList();

        var holds = Enumerable.Range(0, Math.Min(shards, dealt.Count)).Select(_ => new List<TestUnit>()).ToList();
        var lightest = new PriorityQueue<int, (double Weight, int Units, int Shard)>();

        for (var shard = 0; shard < holds.Count; shard++)
        {
            lightest.Enqueue(shard, (0, 0, shard));
        }

        foreach (var group in dealt)
        {
            lightest.TryDequeue(out var shard, out var held);
            holds[shard].AddRange(group.Units);
            lightest.Enqueue(shard, (held.Weight + group.Weight, holds[shard].Count, shard));
        }

        return holds;
    }

    /// <summary>
    /// What <paramref name="units"/> are dealt by where nothing was timed, in 16 characters: the same from every listing
    /// that holds the same units, by the same names of their tests, dealt as one alike. Machines that each run one of the
    /// same shards dealt them alike where theirs are the same, and may have left a unit out between them where they are not.
    /// </summary>
    /// <param name="units">The units, each named once, in any order.</param>
    public static string FingerprintOf(IReadOnlyList<TestUnit> units)
    {
        ArgumentNullException.ThrowIfNull(units);

        var text = new StringBuilder();

        foreach (var group in DealtAsOne(units).OrderBy(group => group[0].Name, StringComparer.Ordinal))
        {
            foreach (var unit in group)
            {
                text.AppendJoin('\0', [group[0].Name, unit.Name, .. unit.Names.Order(StringComparer.Ordinal)]).Append('\n');
            }
        }

        return FileContentHash.OfText(text.ToString())[..16];
    }

    /// <summary>The units of <paramref name="units"/> that are dealt as one, each in the order of its units' names.</summary>
    private static IEnumerable<List<TestUnit>> DealtAsOne(IReadOnlyList<TestUnit> units)
        => units
            .GroupBy(unit => (Together: unit.Together is not null, Name: unit.Together ?? unit.Name))
            .Select(group => group.OrderBy(unit => unit.Name, StringComparer.Ordinal).ToList());

    /// <summary>What <paramref name="unit"/> weighs.</summary>
    private static double WeightOf(TestUnit unit, IReadOnlyDictionary<string, double>? seconds, double rate)
        => seconds is not null && seconds.TryGetValue(unit.Name, out var took) ? took : CountOf(unit) * rate;

    /// <summary>What <paramref name="unit"/> counts for where it was never timed: the names of its tests, and one more for itself.</summary>
    private static int CountOf(TestUnit unit) => unit.Tests.Select(test => test.Name).Distinct(StringComparer.Ordinal).Count() + 1;

    /// <summary>The seconds the timed units took for each they count for; one where none was timed, or they took none.</summary>
    private static double RateOf(IReadOnlyList<TestUnit> units, IReadOnlyDictionary<string, double>? seconds)
    {
        if (seconds is null)
        {
            return 1;
        }

        var timed = units.Where(unit => seconds.ContainsKey(unit.Name)).OrderBy(unit => unit.Name, StringComparer.Ordinal).ToList();
        var took = timed.Sum(unit => seconds[unit.Name]);

        return took > 0 ? took / timed.Sum(CountOf) : 1;
    }
}
