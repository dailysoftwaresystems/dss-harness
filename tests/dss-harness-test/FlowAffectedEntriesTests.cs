using DssHarness.Core;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// The run's record of affected tests as the engine holds it, alone (<see cref="FlowAffectedEntries"/>): what each work
/// item's entries are once the run's work items are found one, entries are taken out and put again - read by any instance
/// that carries the item, in the order each key was first written - and what keeping them so costs.
/// </summary>
public sealed class FlowAffectedEntriesTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 12, 9, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Two work items found one, where the one the run made first holds fewer entries than the one that joins it: every
    /// instance of the item reads the entries of both, in the order each key was first written, and so it does once another
    /// is put by any of them, one is put again in its place, and one is taken out - which none reads any more. Another item
    /// reads its own alone throughout.
    /// </summary>
    [Fact]
    public void ItemsFoundOne_ReadTheEntriesOfBoth_WhicheverHeldMore_AndNoneTakenOut()
    {
        var entries = new FlowAffectedEntries();
        var items = FlowItems.Among([], new FlowInstanceTree(keyed: false), entries.Joined);

        foreach (var item in new[] { "items[0]", "items[1]", "items[2]" })
        {
            items.Take(new FlowItemStep(item) { CarriesOn = item });
        }

        entries.Put(Entry("wide two", "items[1]"), items);
        entries.Put(Entry("one", "items[0]"), items);
        entries.Put(Entry("three", "items[2]"), items);
        entries.Put(Entry("fast two", "items[1]"), items);

        // A later visit's item, which cannot be told from the first two: one item with both since.
        items.Take(new FlowItemStep("items+2[0]") { MayCarryOn = ["items[0]", "items[1]"] });
        string[] carriers = ["items[0]", "items[1]", "items+2[0]", "items+2[0].verify"];
        Assert.All(carriers, carrier => Assert.Equal(["wide two", "one", "fast two"], Keys(carrier)));

        entries.Put(Entry("late", "items+2[0]"), items);
        entries.Put(Entry("wide two", "items+2[0]"), items);
        Assert.All(carriers, carrier => Assert.Equal(["wide two", "one", "fast two", "late"], Keys(carrier)));

        Assert.True(entries.Remove("fast two", items));
        Assert.False(entries.Remove("fast two", items));
        Assert.All(carriers, carrier => Assert.Equal(["wide two", "one", "late"], Keys(carrier)));
        Assert.Null(entries.At("fast two"));

        // Put again, its key is written anew: after every other.
        entries.Put(Entry("fast two", "items[1]"), items);
        Assert.All(carriers, carrier => Assert.Equal(["wide two", "one", "late", "fast two"], Keys(carrier)));

        Assert.Equal(["three"], Keys("items[2]"));
        Assert.Equal(["wide two", "one", "three", "late", "fast two"], entries.All.Select(entry => entry.Key));
        Assert.Equal(5, entries.Count);

        IEnumerable<string> Keys(string item) => entries.Of(item, items).Select(entry => entry.Key);
    }

    /// <summary>
    /// Items found one after another move the fewer entries each time, whichever item stands for both: one entry each,
    /// where every item joins the one made just before it, however many it has been joined by - and where they join in
    /// pairs, and the pairs in pairs, each entry as often as the logarithm of their count, counted.
    /// </summary>
    [Fact]
    public void ItemsFoundOne_MoveTheFewerEntries_NoneMoreOftenThanTheLogarithm()
    {
        foreach (var doublings in new[] { 5, 10 })
        {
            var many = 1 << doublings;

            Assert.Equal(many - 1, MovedBy(many, [.. Enumerable.Range(1, many - 1).Reverse().Select(later => (later - 1, later))]));
            Assert.Equal(
                (long)many / 2 * doublings,
                MovedBy(many, [.. Enumerable.Range(0, doublings).SelectMany(round => Enumerable.Range(0, many >> (round + 1)).Select(pair => (pair << (round + 1), (pair << (round + 1)) + (1 << round))))]));
        }

        // The steps the joins of the items take, each item holding one entry as the first join is made.
        static long MovedBy(int many, IReadOnlyList<(int First, int Second)> joins)
        {
            var entries = new FlowAffectedEntries();
            var moved = 0L;
            var items = FlowItems.Among([], new FlowInstanceTree(keyed: false), (first, joined) => moved += Work.Counted(() => entries.Joined(first, joined)));

            for (var at = 0; at < many; at++)
            {
                items.Take(new FlowItemStep($"items[{at}]") { CarriesOn = $"items[{at}]" });
                entries.Put(Entry($"key {at}", $"items[{at}]"), items);
            }

            for (var at = 0; at < joins.Count; at++)
            {
                items.Take(new FlowItemStep($"items+2[{at}]") { MayCarryOn = [$"items[{joins[at].First}]", $"items[{joins[at].Second}]"] });
            }

            Assert.Equal(Enumerable.Range(0, many).Select(at => $"key {at}"), entries.Of($"items[{many - 1}]", items).Select(entry => entry.Key));
            return moved;
        }
    }

    private static FlowAffectedTests Entry(string key, string item) => new(key, [$"{key}.Runs"], $"{item}.verify", At) { Item = item };
}
