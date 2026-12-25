using System.Globalization;
using DssHarness.Core;
using DssHarness.Core.Orchestration;

namespace DssHarness.Tests;

/// <summary>
/// The entries of a record of a run as its owner holds them: by value, in the order each was first put, and told apart from
/// any value before by the changes made since, whatever else the two hold.
/// </summary>
public sealed class RecordEntriesTests
{
    private sealed record Entry(string Id, string Says) : IRecordEntry;

    private static RecordEntries<Entry> Made(int count)
        => RecordEntries<Entry>.Over(Enumerable.Range(1, count).Select(n => new Entry(Of(n), "one")));

    private static string Of(int n) => n.ToString(CultureInfo.InvariantCulture);

    private static (string TakenOut, string Put) Said((IReadOnlyList<string> TakenOut, IReadOnlyList<Entry> Put) since)
        => (string.Join(" ", since.TakenOut), string.Join(" ", since.Put.Select(entry => $"{entry.Id}:{entry.Says}")));

    private static string All(IEnumerable<Entry> entries) => string.Join(" ", entries.Select(entry => $"{entry.Id}:{entry.Says}"));

    /// <summary>An entry put again keeps its place, one taken out and put again takes the last, and a value handed on never changes.</summary>
    [Fact]
    public void AnEntryPutAgain_KeepsItsPlace_AndAValueHandedOn_NeverChanges()
    {
        var first = Made(3);
        var second = first.Put(new Entry("2", "two"));
        var third = second.Without("1").Put(new Entry("1", "again")).Put(new Entry("4", "new"));

        Assert.Equal("1:one 2:one 3:one", All(first));
        Assert.Equal("1:one 2:two 3:one", All(second));
        Assert.Equal("2:two 3:one 1:again 4:new", All(third));
        Assert.Equal((4, "1:again", "again"), (third.Count, All([third[2]]), third.Of("1")!.Says));
        Assert.Null(third.Of("5"));
        Assert.Same(third, third.Without("5"));
        Assert.Same(third, RecordEntries<Entry>.Over(third));
    }

    /// <summary>
    /// What differs from a value before is what was changed since, each entry once as it stands, in its place: one taken out
    /// is said so, one taken out and put again is both, and one that came and went is neither.
    /// </summary>
    [Fact]
    public void WhatDiffersFromAValueBefore_IsWhatWasChangedSince()
    {
        var before = Made(4);
        var after = before
            .Put(new Entry("3", "two"))
            .Put(new Entry("5", "new"))
            .Put(new Entry("2", "two"))
            .Put(new Entry("3", "three"))
            .Without("4")
            .Without("1").Put(new Entry("1", "again"))
            .Put(new Entry("6", "came")).Without("6");

        Assert.Equal(("4 1", "2:two 3:three 5:new 1:again"), Said(after.Since(before)));
        Assert.Equal((string.Empty, string.Empty), Said(after.Since(after)));
        Assert.Equal((string.Empty, "1:one 2:one 3:one 4:one"), Said(before.Since(RecordEntries<Entry>.None())));
    }

    /// <summary>
    /// Entries read from a file, and those made of a value another was made of already, share no change with the owner's: the
    /// two are compared, each entry by what is written of it, so one written alike is not said though it is another object;
    /// and of entries in another order, those they begin with in the same order stay where they are, and only the others are
    /// taken out and put again - an entry put again after every other is the one entry said so, the others keeping their
    /// places, which is what a reader orders a step the run took back by against them.
    /// </summary>
    [Fact]
    public void EntriesOfAnotherOrigin_AreCompared_EachByWhatIsWrittenOfIt()
    {
        var read = Made(3);
        var owned = Made(3).Put(new Entry("2", "two")).Put(new Entry("4", "new"));

        Assert.Equal((string.Empty, "2:two 4:new"), Said(owned.Since(read)));
        Assert.Equal((string.Empty, string.Empty), Said(Made(3).Since(read)));
        Assert.Equal(("4", "2:one"), Said(read.Since(owned)));

        var one = read.Put(new Entry("1", "left"));
        var other = read.Put(new Entry("3", "right"));

        Assert.Equal((string.Empty, "1:one 3:right"), Said(other.Since(one)));

        var turned = RecordEntries<Entry>.Over([new Entry("2", "one"), new Entry("1", "one"), new Entry("3", "one")]);

        Assert.Equal(("1 3", "1:one 3:one"), Said(turned.Since(read)));

        var moved = RecordEntries<Entry>.Over([new Entry("1", "one"), new Entry("3", "one"), new Entry("4", "new"), new Entry("2", "again")]);

        Assert.Equal(("2", "4:new 2:again"), Said(moved.Since(read)));
        Assert.Equal(["1", "3", "4", "2"], [.. read.With(["2"], [new Entry("4", "new"), new Entry("2", "again")]).Select(entry => entry.Id)]);
        Assert.Equal((0L, 2L, 4L), (moved.PlaceOf("1")!.Value, moved.PlaceOf("4")!.Value, read.With(["2"], [new Entry("4", "new"), new Entry("2", "again")]).PlaceOf("2")!.Value));
    }

    /// <summary>Saying what changed takes a step for each change, as many at a thousand entries as at ten, and so does each change.</summary>
    [Fact]
    public void WhatChanged_IsTold_AtACostTheOtherEntriesNeverAddTo()
    {
        var costs = new List<long>();

        foreach (var held in new[] { 10, 1_000, 10_000 })
        {
            var before = Made(held);
            (string, string) said = default;

            costs.Add(Work.Counted(() => said = Said(before.Put(new Entry("7", "two")).Without("3").Since(before))));
            Assert.Equal(("3", "7:two"), said);
        }

        Assert.Equal([4L, 4L, 4L], costs);
    }
}
