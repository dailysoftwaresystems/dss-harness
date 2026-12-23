using DssHarness.Core;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>A set kept in an order (<see cref="Ranked{T}"/>): what it answers, held to a plain sorted list, and how long the ways down it are.</summary>
public sealed class RankedTests
{
    /// <summary>The order the places stand in.</summary>
    private static readonly IComparer<Place> InTurn = Comparer<Place>.Create((one, other) => one.Number.CompareTo(other.Number));

    /// <summary>
    /// A set answers as a plain sorted list does after each of 10,000 changes made by chance - entries added in any order,
    /// added again keeping another place or none, and removed, those it does not hold among them: how many it holds, its
    /// first, the first after a place it may not hold and the last before it, and the first after one that keeps none later
    /// than another - of all it holds, too, and that keeps none. Red where a change leaves a branch with what it kept before,
    /// or puts an entry on the wrong side of another.
    /// </summary>
    [Fact]
    public void ASet_AnswersAsASortedListDoes_ThroughTenThousandChanges()
    {
        var chance = new Random(9_131);
        Place[] places = [.. Enumerable.Range(0, 600).Select(number => new Place(number))];
        var set = new Ranked<Place>(InTurn);
        var list = new SortedList<int, int?>();

        for (var change = 0; change < 10_000; change++)
        {
            var entry = places[chance.Next(places.Length)];

            if (chance.Next(5) < 3)
            {
                int? kept = chance.Next(4) == 0 ? null : chance.Next(places.Length);

                Assert.Equal(!list.ContainsKey(entry.Number), set.Add(entry, kept is { } at ? places[at] : null));
                list[entry.Number] = kept;
            }
            else
            {
                Assert.Equal(list.Remove(entry.Number), set.Remove(entry));
            }

            var key = chance.Next(places.Length);
            var atMost = chance.Next(places.Length);

            Assert.Equal(
                (list.Count, First(_ => true), First(held => held.Key > key), Last(held => held.Key < key)),
                (set.Count, set.First?.Number, set.After(places[key])?.Number, set.Before(places[key])?.Number));
            Assert.Equal(
                (First(held => held.Key > key && (held.Value ?? -1) <= atMost), First(held => held.Key > key && held.Value is null), First(held => (held.Value ?? -1) <= atMost)),
                (set.FirstAfter(places[key], places[atMost])?.Number, set.FirstAfter(places[key], null)?.Number, set.FirstAfter(null, places[atMost])?.Number));
        }

        Assert.InRange(list.Count, 100, 500);

        int? First(Func<KeyValuePair<int, int?>, bool> asked) => list.Where(asked).Select(held => (int?)held.Key).FirstOrDefault();

        int? Last(Func<KeyValuePair<int, int?>, bool> asked) => list.Where(asked).Select(held => (int?)held.Key).LastOrDefault();
    }

    /// <summary>
    /// The entries a set holds come out in its order, each the first after the one before it, whatever order they were added
    /// in, and the set holds none once each was removed.
    /// </summary>
    [Fact]
    public void TheEntriesOfASet_ComeOutInItsOrder_AndAreGoneOnceRemoved()
    {
        Place[] places = [.. Enumerable.Range(0, 100).Select(number => new Place(number))];
        var set = new Ranked<Place>(InTurn);

        foreach (var place in places.OrderBy(place => place.Number * 37 % 100))
        {
            Assert.True(set.Add(place));
        }

        var said = new List<Place>();

        for (var at = set.First; at is not null; at = set.After(at))
        {
            said.Add(at);
        }

        Assert.Equal(places, said);
        Assert.All(places, place => Assert.True(set.Remove(place)));
        Assert.Equal((0, null, null), (set.Count, set.First, set.After(places[0])));
    }

    /// <summary>
    /// A way down a set grows as the digits of its count do, though its entries are added in their own order - the worst a
    /// tree that does not weigh them can be given: in one of 1,000,000 entries, a thousand times as large as one of 1,000,
    /// asking what stands after a place and before it, what stands after it and keeps none later than another - where few do -
    /// having an entry keep another place, and removing one and adding it again each take no more than three times the steps,
    /// by the steps counted over a thousand asks of each. Red where an entry's priority is not mixed.
    /// </summary>
    [Fact]
    public void AWayDownASet_TakesNoMoreThanThriceTheSteps_WhereItHoldsAThousandTimesAsMany()
    {
        var few = new Asked(1_000);
        var many = new Asked(1_000_000);

        AssertNear(few, many, (asked, number) => Assert.Same(asked.Place(number + 1), asked.Set.After(asked.Place(number))));
        AssertNear(few, many, (asked, number) => Assert.Same(asked.Place(number), asked.Set.Before(asked.Place(number + 1))));
        AssertNear(few, many, (asked, number) => Assert.True(asked.Set.FirstAfter(asked.Place(number), asked.Place(asked.Size / 100)) is not { } found || found.Number > number));
        AssertNear(few, many, (asked, number) => Assert.False(asked.Set.Add(asked.Place(number), asked.Place(0))));
        AssertNear(few, many, (asked, number) => Assert.True(asked.Set.Remove(asked.Place(number)) && asked.Set.Add(asked.Place(number))));
        Assert.InRange(Work.Counted(() => Assert.Same(many.Place(0), many.Set.First)), 1, 100);
    }

    /// <summary>
    /// The same changes make the same set, down to the steps each ask of it takes: nothing in how it is made is by chance,
    /// so a run's schedule is the same each time.
    /// </summary>
    [Fact]
    public void TheSameChanges_MakeTheSameWaysDown()
    {
        var one = new Asked(5_000);
        var other = new Asked(5_000);

        Assert.Equal(
            Enumerable.Range(0, one.Size).Select(number => Work.Counted(() => _ = one.Set.After(one.Place(number)))),
            Enumerable.Range(0, other.Size).Select(number => Work.Counted(() => _ = other.Set.After(other.Place(number)))));
    }

    /// <summary>Asserts that a thousand <paramref name="asks"/>, spread over the set, take some steps of <paramref name="few"/> and no more than three times as many of <paramref name="many"/>.</summary>
    private static void AssertNear(Asked few, Asked many, Action<Asked, int> asks)
    {
        var steps = Steps(few);

        Assert.InRange(Steps(many), steps, 3 * steps);

        long Steps(Asked asked) => Work.Counted(() =>
        {
            for (var ask = 0; ask < 1_000; ask++)
            {
                asks(asked, (int)((long)ask * (asked.Size - 1) / 1_000));
            }
        });
    }

    /// <summary>One entry: a number, which it stands by.</summary>
    /// <param name="Number">The number.</param>
    private sealed record Place(int Number);

    /// <summary>A set of a size, its entries added in their own order, each keeping the place of another, as if by chance.</summary>
    private sealed class Asked
    {
        private readonly Place[] _places;

        public Asked(int size)
        {
            _places = [.. Enumerable.Range(0, size).Select(number => new Place(number))];

            foreach (var place in _places)
            {
                Set.Add(place, _places[(int)((long)place.Number * 7_919 % size)]);
            }
        }

        public int Size => _places.Length;

        public Ranked<Place> Set { get; } = new(InTurn);

        public Place Place(int number) => _places[number];
    }
}
