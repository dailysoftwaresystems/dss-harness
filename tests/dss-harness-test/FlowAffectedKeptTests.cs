using DssHarness.Core;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Tests;

/// <summary>
/// The run's record of affected tests as a step's runner is handed it (<see cref="FlowAffectedKept"/>): which entries may
/// have selected a red test, found by what each chose, named or ran of its leg, and none of the others looked at.
/// </summary>
public sealed class FlowAffectedKeptTests
{
    private const string Leg = "win";
    private const string Test = "Shop.RateTests.Adds";
    private const string Unit = "Shop.RateTests";

    private static readonly DateTimeOffset At = new(2026, 12, 12, 9, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Each way an entry may have selected a red test, or may have though that is not known, finds it - a unit chosen on the
    /// leg, the leg run whole or owed a choice, every leg run whole, a choice that kept none of the leg, a name given every
    /// leg that the line's listing found the unit under or did not say the units of, and a run under a person's filter that
    /// reported the test or kept no reports - in the record's order; and none is found by what it chose of another unit, named
    /// for another or ran on another leg. A test whose unit is not known, and the leg itself, find each entry that chose any
    /// unit of the leg beside them.
    /// </summary>
    [Fact]
    public void AnEntry_IsFound_WhereItMayHaveSelectedTheTest_AndNowhereElse()
    {
        FlowAffectedTests[] entries =
        [
            Entry("other unit") with { Legs = [Chose(Leg, "Shop.Other")] },
            Entry("unit") with { Legs = [Chose(Leg, "Shop.Other", Unit)] },
            Entry("unit elsewhere") with { Legs = [Chose(Leg), Chose("linux", Unit)] },
            Entry("whole") with { Legs = [new AffectedLeg(Leg, 3, [], [], Whole: true) { WholeBecause = "a doubt" }] },
            Entry("owed") with { Legs = [Chose(Leg, "Shop.Other") with { Owed = true }] },
            Entry("given no filter") with { Key = "all", Unfiltered = "it was given none" },
            Entry("no choice there") with { Legs = [Chose("linux", "Shop.Other")] },
            Entry("named") with { Key = "named", Units = ["Rate"] },
            Entry("named another") with { Key = "another", Units = ["Other"] },
            Entry("named itself") with { Key = "itself", Units = [Unit], Legs = [Chose("linux", Unit)] },
            Entry("not found") with { Key = "unfound", Units = ["Gone"] },
            Entry("filter reported it") with { Key = "reported", Ran = [Filtered(Leg)], Reported = [Reports([Test, "Shop.Other.Runs"])] },
            Entry("filter reported another") with { Key = "reported another", Ran = [Filtered(Leg)], Reported = [Reports(["Shop.Other.Runs"])] },
            Entry("filter kept none") with { Key = "unreported", Ran = [Filtered(Leg)] },
            Entry("filter elsewhere") with { Key = "elsewhere", Ran = [Filtered("linux")] },
            Entry("nothing") with { Key = "nothing" },
        ];
        var onLeg = FlowAffectedKept.Of(entries).On(Leg, new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { ["Rate"] = [Unit], ["Other"] = ["Shop.Other"], [Unit] = [] });
        string[] always = ["whole", "owed", "given no filter", "no choice there", "not found", "filter kept none"];

        Found([.. always, "unit", "named", "named itself", "filter reported it"], Unit, Test, itself: false);
        Found([.. always, "unit", "other unit", "named", "named another", "filter reported it"], null, Test, itself: false);
        Found([.. always, "unit", "other unit", "named", "named another", "filter reported it", "filter reported another"], null, Leg, itself: true);

        void Found(string[] names, string? unit, string test, bool itself)
            => Assert.Equal(
                entries.Select(entry => entry.Name).Where(name => names.Contains(name)),
                onLeg.MaySelect(unit, test, itself).Select(entry => entry.Name));
    }

    /// <summary>
    /// Which entries may have selected a red test costs what it finds: as many steps in a record of ten entries as in one of
    /// a thousand, where one of them chose the test's unit and each other item's chose units of its own - and as many for an
    /// entry changed, and for one work item's entries. Red where an entry that may not have selected it is looked at.
    /// </summary>
    [Fact]
    public void WhoMayHaveSelectedATest_CostsWhatItFinds_HoweverManyEntriesTheRunKeeps()
    {
        var items = SpeltRun.ItemsOf(null, OrchestrationKit.Spelt);

        // The ids the run's items are read by keep each instance's reading once it is read, in a tree every row of the process
        // shares: read here first, so no size pays it and the counts are of the record's own lookup, whatever ran before.
        _ = items.CarriersOf("items[7].verify");

        var counted = new[] { 10, 100, 1_000 }.Select(CostIn).ToList();

        Assert.All(counted, cost => Assert.Equal(counted[0], cost));
        Assert.All(new[] { counted[0].Asked, counted[0].Changed, counted[0].Item }, steps => Assert.InRange(steps, 1, 12));

        (long Asked, long Changed, long Item) CostIn(int many)
        {
            var kept = FlowAffectedKept.Of(Enumerable.Range(0, many).Select(at => Entry($"items[{at}]") with { Item = $"items[{at}]", Legs = [Chose(Leg, at == 5 ? Unit : $"Shop.T{at}")] }));
            var asked = Work.Counted(() => Assert.Equal(["items[5]"], kept.On(Leg, null).MaySelect(Unit, Test, itself: false).Select(entry => entry.Name)));
            var changed = Work.Counted(() => kept = kept.Put(7, Entry("items[7]") with { Item = "items[7]", Legs = [Chose(Leg, Unit)] }));
            var item = Work.Counted(() => Assert.Equal(["items[7]"], kept.Of("items[7].verify", items).Select(entry => entry.Name)));

            Assert.Equal(["items[5]", "items[7]"], kept.On(Leg, null).MaySelect(Unit, Test, itself: false).Select(entry => entry.Name));
            return (asked, changed, item);
        }
    }

    /// <summary>
    /// Entries put, put again otherwise and taken out leave what a record made of those that stand finds - and what was
    /// handed before finds what it did.
    /// </summary>
    [Fact]
    public void EntriesPutAgainAndTakenOut_AreFoundByWhatTheyAreNow_AndAsTheyWereInWhatWasHandedBefore()
    {
        var items = SpeltRun.ItemsOf(null, OrchestrationKit.Spelt);
        var entries = new FlowAffectedEntries();
        entries.Put(Entry("one") with { Legs = [Chose(Leg, Unit)] }, items);
        entries.Put(Entry("two") with { Legs = [Chose("linux", Unit)], Unsourced = ["Rate*"] }, items);
        entries.Put(Entry("three") with { Units = ["Rate"] }, items);
        var before = entries.Kept;

        entries.Put(Entry("one") with { Legs = [Chose(Leg, "Shop.Other")] }, items);
        entries.Put(Entry("two") with { Legs = [Chose(Leg, Unit)] }, items);
        Assert.True(entries.Remove("three", items));

        Assert.Equal("one three; of no known giver two", Said(before));
        Assert.Equal("two; of no known giver ", Said(entries.Kept));
        Assert.Equal("two; of no known giver ", Said(FlowAffectedKept.Of(entries.All)));

        static string Said(FlowAffectedKept kept)
            => $"{string.Join(' ', kept.On(Leg, null).MaySelect(Unit, Test, itself: false).Select(entry => entry.Key))}; of no known giver {string.Join(' ', kept.Unsourced.Select(entry => entry.Key))}";
    }

    private static FlowAffectedTests Entry(string name) => new(name, [], $"{name}.verify", At) { Item = name, Name = name };

    private static AffectedLeg Chose(string leg, params string[] units)
        => new(leg, 3, [.. units.Select(unit => new AffectedUnit(unit, AffectedSources.Changes, [], [], []))], [], Whole: false);

    private static FlowAffectedRan Filtered(string leg) => new(leg, null, "passed", [], "verify", At) { Order = 1, Filtered = true };

    private static FlowAffectedReported Reports(IReadOnlyList<string> tests) => new(Leg, new LegReported(tests)) { Order = 1 };
}
