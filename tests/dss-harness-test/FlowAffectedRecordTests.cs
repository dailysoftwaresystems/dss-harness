using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Codebase;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Affected;
using ChangeAsked = DssHarness.Core.Testing.Affected.AffectedChange;

namespace DssHarness.Tests;

/// <summary>
/// The run's record of affected tests as schema 2 keeps it, and as a step that runs the run's work items together reads it
/// leg by leg: a leg any item ran whole runs whole - the union of a whole leg with anything is the whole leg - and so does
/// one an item owes a choice on and holds none for; what a later visit of an item chose joins what an earlier one did,
/// never smaller, and a leg it did not choose on is owed again; what the graph missed is held like with like; and a
/// record a release from 0.6.21 to 0.7.2 wrote reads its units as of no known giver, every leg whole for them.
/// </summary>
public sealed class FlowAffectedRecordTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    /// <summary>The run's work items where no record of its steps is read: each item its own.</summary>
    private static readonly FlowItems Items = SpeltRun.ItemsOf(null, OrchestrationKit.Spelt);

    /// <summary>The filters a person wrote out as a list in a flow configuration (<see cref="FlowAffectedTestsFile.WrittenIn"/>).</summary>
    private static IReadOnlySet<string> Wrote(params string[] filters) => filters.ToHashSet(StringComparer.Ordinal);

    private static AffectedLeg Whole(string leg, string why) => new(leg, 3, [], [], Whole: true) { WholeBecause = why };

    private static AffectedLeg Chose(string leg, params string[] units)
        => new(leg, 3, [.. units.Select(unit => new AffectedUnit(unit, AffectedSources.Changes, [], [], []))], [], Whole: false);

    private static FlowAffectedTests Item(string item, string? name, IReadOnlyList<AffectedLeg>? legs)
        => new(item, [], $"{item}.verify", At) { Item = item, Name = name, Legs = legs };

    /// <summary>
    /// Units a check named join a work item's entry and nothing else of it: a leg it owes a choice on stays owed, so the gate
    /// still runs it whole; what its changes reached no test of, and what ran nowhere, stay; each unit is named once, the
    /// first namer kept; and the check is who kept it last. With a later visit's choice the named units join the same way.
    /// </summary>
    [Fact]
    public void UnitsACheckNamed_JoinAnItemsEntry_LeavingWhatItsLegsOweAndItsUntestedChangesAsTheyWere()
    {
        var untested = new AffectedUntested(new ChangeAsked("README.md"), [new AffectedStep("readme:README.md", "README.md", "was changed")]);
        var owed = Item("items[0]", "a", []) with { Named = [new AffectedNamed("PlanTests", AffectedNamers.Plan)], Untested = [untested], Nowhere = ["PlanTests"] };

        var named = owed.Naming([new AffectedNamed("CheckTests", AffectedNamers.Check), new AffectedNamed("PlanTests", AffectedNamers.Check)], "items[0]", "items[0].fix#1.route", At.AddMinutes(1), Items);

        Assert.Equal([new AffectedNamed("PlanTests", AffectedNamers.Plan), new AffectedNamed("CheckTests", AffectedNamers.Check)], named.Named);
        // Owed on every leg still: a check chooses no leg's units.
        Assert.NotNull(named.Legs);
        Assert.Empty(named.Legs);
        Assert.Equal([untested], named.Untested);
        Assert.Equal(["PlanTests"], named.Nowhere);
        Assert.Equal(("items[0].fix#1.route", At.AddMinutes(1)), (named.By, named.At));
        Assert.Equal(
            "work item 'a' (items[0]) kept no choice of units on the leg, so what it needs there is not known",
            FlowAffectedTestsFile.Together([named]).Of("native").WholeBecause);
        Assert.Equal("""["PlanTests","CheckTests"]""", FlowAffectedTestsFile.ValueOf([named]).ToJsonString());
    }

    /// <summary>
    /// An entry reads as one text for a review of its item and the self-audit: the units named for the item and by whom,
    /// what each leg chose or why it ran whole, each doubt, which chose no test, each change that reaches no test with what it
    /// reached, and what ran nowhere; an item whose changes reach nothing says no leg owes it a choice, one that chose on no
    /// leg yet says so, and a step's names under a key read as the names every leg is given.
    /// </summary>
    [Fact]
    public void AnEntry_ReadsAsOneTextOfWhatEachLegChose_ItsDoubts_AndItsChangesThatReachNoTest()
    {
        var doubt = new AffectedDoubt(AffectedDoubtKinds.Match, "src/a.cs", "no unit holds it");
        var chose = Chose("wsl", "A.1") with { Doubts = [doubt] };
        var untested = new AffectedUntested(new ChangeAsked("docs/a.md") { Id = "md:docs/a.md#Use" }, [new AffectedStep("md:docs/a.md#Use", "Use", "was changed"), new AffectedStep("md:docs/b.md", "b.md", "links Use")]);
        var entry = Item("items[0]", "a", [Whole("native", "the run graphs no codebase"), chose]) with
        {
            Named = [new AffectedNamed("CheckTests", AffectedNamers.Check)],
            Untested = [untested],
            Nowhere = ["CheckTests"],
        };

        Assert.Equal(
            "work item 'a' (items[0]): named for it: CheckTests (by check); leg 'native': ran whole for its changes: the run graphs no codebase; "
                + "leg 'wsl': its changes chose 1 of its 3 unit(s); chose no test for match at 'src/a.cs': no unit holds it; "
                + "docs/a.md (md:docs/a.md#Use) reaches no test: it reached Use, b.md; named for it and run nowhere: CheckTests",
            entry.Told());

        // A project whose language's tool is lacking had every test of it chosen: said as that, never as a doubt that chose none.
        var lacking = new AffectedDoubt(GraphAffectedDoubts.Lacking, string.Empty, "every test of dart runs, as nothing says which of them the changes reach: it is not installed here");
        Assert.Equal(
            "work item 'a' (items[0]): leg 'wsl': its changes chose 1 of its 3 unit(s); every test of dart runs, as nothing says which of them the changes reach: it is not installed here",
            Item("items[0]", "a", [chose with { Doubts = [lacking] }]).Told());
        Assert.Equal("work item 'b' (items[1]): no leg owes it a choice: its changes reach no test", Item("items[1]", "b", null).Told());
        Assert.Equal(
            "work item 'items[2]': no leg's choice is kept yet, so what it needs on each is not known and each runs whole at the gate",
            Item("items[2]", null, []).Told());
        Assert.Equal("'kept': given every leg: Named.1, Named.2", new FlowAffectedTests("kept", ["Named.1", "Named.2"], "named", At).Told());
        Assert.Equal("'none': nothing kept", new FlowAffectedTests("none", [], "named", At).Told());

        // A step's filter's units kept under its key with its work item's instance are no choice of the item: none of
        // its legs is said owed.
        Assert.Equal("'kept': given every leg: Named.1", new FlowAffectedTests("kept", ["Named.1"], "items[0].verify", At) { Item = "items[0]" }.Told());
    }

    /// <summary>
    /// A step's filter's units kept under the key it filled hold each leg's listing of them, in the shape a work item's choice
    /// is kept in; where the run's work items run together they are given every leg by their names and their filters alone -
    /// which each leg's listing finds again - so a leg the step listed nothing on is never run whole for it, and its listing's
    /// units add nothing to <c>run.affectedTests</c> beside those names and filters.
    /// </summary>
    [Fact]
    public void AStepsFilterUnitsWithEachLegsListing_AreGivenEveryLegByTheirNamesAndFiltersAlone()
    {
        var listed = new AffectedLeg("native", 3, [new AffectedUnit("Plan.Tests", AffectedSources.Named, [], [], []), new AffectedUnit("Shop.RateTests", AffectedSources.Filter, [], [], [])], [], Whole: false) { Filters = ["Shop.*"] };
        var step = new FlowAffectedTests("a", ["Plan.1"], "items[0].verify", At) { Item = "items[0]", Filters = ["Shop.*"], Legs = [listed] };

        var together = FlowAffectedTestsFile.Together([step]);

        foreach (var leg in new[] { "native", "wsl" })
        {
            var given = together.Of(leg);

            Assert.Null(given.WholeBecause);
            Assert.Empty(given.Units);
            Assert.Equal(["Plan.1"], given.Named);
            Assert.Equal(["Shop.*"], given.Filters);
        }

        Assert.Equal("""["Plan.1",{"filter":"Shop.*"}]""", FlowAffectedTestsFile.ValueOf([step]).ToJsonString());
    }

    /// <summary>
    /// A leg one work item ran whole runs whole where the items run together, though another item and a step's names give
    /// it units, saying which item and why; a leg every item chose on runs every unit any kept on it, each once, the names
    /// every leg is given apart from them, for a unit's name is its listing's key and a name given every leg its runner's
    /// filter's; and a leg an item owes a choice on and holds none for runs whole, saying so of each such item.
    /// run.affectedTests reads the units kept alone: a whole leg adds nothing to it.
    /// </summary>
    [Fact]
    public void ALegOneItemRanWhole_RunsWholeWhereTheItemsRunTogether_ThoughAnotherItemNamedUnitsOnIt()
    {
        IReadOnlyList<FlowAffectedTests> entries =
        [
            Item("items[0]", "a", [Whole("native", "the run graphs no codebase"), Chose("wsl", "A.1")]),
            Item("items[1]", "b", [Chose("native", "B.1"), Chose("wsl", "B.2", "A.1")]),
            new FlowAffectedTests("kept", ["Named.1"], "named", At),
        ];
        var together = FlowAffectedTestsFile.Together(entries);

        var native = together.Of("native");
        var wsl = together.Of("wsl");
        var arm = together.Of("arm");

        Assert.Equal("work item 'a' (items[0]) ran the leg whole: the run graphs no codebase", native.WholeBecause);
        Assert.True(native.Whole);
        Assert.Empty(native.Units);
        Assert.Null(wsl.WholeBecause);
        Assert.Equal(["A.1", "B.2"], wsl.Units);
        Assert.Equal(["Named.1"], wsl.Named);
        Assert.Empty(native.Named);
        Assert.Equal(
            "work item 'a' (items[0]) kept no choice of units on the leg, so what it needs there is not known; "
                + "work item 'b' (items[1]) kept no choice of units on the leg, so what it needs there is not known",
            arm.WholeBecause);
        Assert.False(together.HoldsNothing);
        Assert.Equal("""["A.1","B.1","B.2","Named.1"]""", FlowAffectedTestsFile.ValueOf(entries).ToJsonString());
        Assert.Equal("native", native.Line("native")!.Leg);
        Assert.Equal((true, native.WholeBecause), (native.Line("native")!.Whole, native.Line("native")!.WholeBecause));
        Assert.Null(wsl.Line("wsl"));
    }

    /// <summary>
    /// What a later visit of a work item chose joins what an earlier one did, never smaller: a leg either ran whole stays
    /// whole, saying the newest whole one's why; a unit either chose stays; a leg only one chose is kept as it chose it;
    /// the names given for the item are each kept once; and its name stays where the later one gives none.
    /// </summary>
    [Fact]
    public void WhatALaterVisitChose_JoinsWhatAnEarlierOneDid_NeverSmaller()
    {
        var earlier = Item("items[0]", "a", [Chose("native", "A.1"), Whole("wsl", "first why")]) with { Named = [new AffectedNamed("N.1", AffectedNamers.Plan)] };
        var later = Item("items[0]", null, [Whole("native", "later why"), Chose("wsl", "W.1"), Chose("arm", "R.1")])
            with { Named = [new AffectedNamed("N.1", AffectedNamers.Plan), new AffectedNamed("N.2", AffectedNamers.Check)], By = "items[0].again" };

        var joined = earlier.With(later, Items);
        var legs = joined.Legs!;

        Assert.Equal(["native", "wsl", "arm"], legs.Select(leg => leg.Leg));
        Assert.Equal((true, "later why"), (legs[0].Whole, legs[0].WholeBecause));
        Assert.Equal((true, "first why"), (legs[1].Whole, legs[1].WholeBecause));
        Assert.Equal(["W.1"], legs[1].Units.Select(unit => unit.Name));
        Assert.Equal(["R.1"], legs[2].Names);
        Assert.Equal(["N.1", "N.2"], joined.Named.Select(named => named.Unit));
        Assert.Equal(("a", "items[0].again"), (joined.Name, joined.By));

        var chosen = Item("items[0]", "a", [Chose("native", "A.1")]).With(Item("items[0]", "a", [Chose("native", "A.2", "A.1")]), Items);

        Assert.Equal(["A.2", "A.1"], chosen.Legs!.Single().Names);
    }

    /// <summary>
    /// An entry holds one owner's units, whatever joins it: a later visit of another owner - another work item's, a step of
    /// no work item's where the entry is of one, or the reverse - and the units a check of another owner named are each
    /// refused, naming both; its own owner's join it, and it stays its own owner's. Red where another owner's joins.
    /// </summary>
    [Fact]
    public void AnEntry_JoinsItsOwnOwnersUnitsAlone_AnotherOwnersRefusedNamingBoth()
    {
        var item = Item("items[0]", "a", [Chose("native", "A.1")]);
        var none = new FlowAffectedTests("a", ["Plan.1"], "verify", At);

        Assert.Equal(
            "the entry 'items[0]' holds the units of work item 'items[0]', and those of work item 'items[1]' are never joined to them (Parameter 'later')",
            Assert.Throws<ArgumentException>(() => item.With(Item("items[0]", "b", [Chose("native", "B.1")]) with { Item = "items[1]" }, Items)).Message);
        Assert.Equal(
            "the entry 'items[0]' holds the units of work item 'items[0]', and those of a step of no work item are never joined to them (Parameter 'later')",
            Assert.Throws<ArgumentException>(() => item.With(new FlowAffectedTests("items[0]", ["Plan.1"], "verify", At), Items)).Message);
        Assert.Equal(
            "the entry 'a' holds the units of steps of no work item, and those of work item 'items[0]' are never joined to them (Parameter 'later')",
            Assert.Throws<ArgumentException>(() => none.With(new FlowAffectedTests("a", ["B.1"], "items[0].again", At) { Item = "items[0]" }, Items)).Message);
        Assert.Equal(
            "the entry 'items[0]' holds the units of work item 'items[0]', and those of a step of no work item are never joined to them (Parameter 'item')",
            Assert.Throws<ArgumentException>(() => item.Naming([new AffectedNamed("Check.1", AffectedNamers.Check)], null, "review", At, Items)).Message);
        Assert.Equal(
            "the entry 'a' holds the units of steps of no work item, and those of work item 'items[1]' are never joined to them (Parameter 'item')",
            Assert.Throws<ArgumentException>(() => none.Naming([new AffectedNamed("Check.1", AffectedNamers.Check)], "items[1]", "items[1].route", At, Items)).Message);

        // Its own owner's join it, and it stays theirs.
        Assert.Equal(
            ["items[0]", "items[0]"],
            new[] { item.With(Item("items[0]", null, [Chose("native", "A.2")]), Items).Item, item.Naming([new AffectedNamed("Check.1", AffectedNamers.Check)], "items[0]", "items[0].route", At, Items).Item });
        Assert.Equal(["Plan.1", "B.1"], none.With(new FlowAffectedTests("a", ["B.1"], "again", At), Items).Units);
        Assert.Null(none.Naming([new AffectedNamed("Check.1", AffectedNamers.Check)], null, "review", At, Items).Item);
    }

    /// <summary>
    /// An entry held among the instances of a run this build began, whose record names each by its key, says its work item,
    /// its key and the owners a refusal names by their spellings, and keeps the keys themselves: what a leg's line and the
    /// run's report read, and what the record writes. Red where it says the key its record keeps.
    /// </summary>
    [Fact]
    public void AnEntryOfARunOfKeys_IsSaidByItsSpelling_AndKeepsTheKey()
    {
        FlowStepRecord Group(string instance) => new(instance, "items", true, "Running", 1, 1, [], []);
        var flow = new FlowFile(1, "r1", "flow", "digest", new Dictionary<string, string>(), "Running", new FlowBudgetRecord(0, 0, 0), 0, [Group("items"), Group("items[0]"), Group("items[1]")], [], At);
        var run = FlowItems.Of(SpeltRun.Keyed(flow, flow));
        var (first, second) = (run.Ids.Named("items[0]"), run.Ids.Named("items[1]"));
        var entry = Item(first, "a", [Chose("native", "A.1")]);

        Assert.True(FlowInstanceId.IsKey(first));
        Assert.Equal(("items[0]", "work item 'a' (items[0])", first), (entry.Among(run.Ids).KeySaid, entry.Among(run.Ids).Said, entry.Among(run.Ids).Key));
        Assert.Equal("'shared'", new FlowAffectedTests("shared", ["Plan.1"], run.Ids.Named("verify"), At).Among(run.Ids).Said);

        // Held among no run's instances, it has no spelling to be said by, and is never said by its key.
        Assert.Equal($"the entry '{first}' is kept under an instance's key, and is said only among the instances of its run.", Assert.Throws<InvalidOperationException>(entry.Told).Message);

        // As the run's record holds each entry it is given, and each it reads.
        var entries = new FlowAffectedEntries();
        entries.Put(entry, run);
        Assert.Equal("items[0]", entries.At(first)!.KeySaid);
        Assert.Equal("items[0]", Assert.Single(new FlowAffectedTestsFile(FlowAffectedTestsFile.CurrentSchema, "r1", At, [entry]).AsWritten(run).Entries).KeySaid);

        Assert.Equal(
            "the entry 'items[0]' holds the units of work item 'items[0]', and those of work item 'items[1]' are never joined to them (Parameter 'later')",
            Assert.Throws<ArgumentException>(() => entry.Among(run.Ids).With(Item(first, "b", [Chose("native", "B.1")]) with { Item = second }, run)).Message);
    }

    /// <summary>
    /// An entry says the work item it was kept for by the item's own instance, whose units it holds as the run's steps
    /// read that item now (<see cref="FlowAffectedTests.OwnerAmong"/>): one that names a step of an item, or a step of none,
    /// is no record of an entry - held where the run's instances are known, by the run's store as it writes and reads the
    /// record. Red where it is read.
    /// </summary>
    [Fact]
    public void AnEntrysItem_IsAnItemsOwnInstance_OrTheEntryIsNoRecord()
    {
        var entry = new FlowAffectedTests("a", ["A.1"], "items[0].verify", At) { Item = "items[0]" };

        var ids = new FlowInstanceTree(keyed: false);

        Assert.Null(entry.ItemProblem(ids));
        Assert.Equal("the entry 'a' is of the work item 'items[0].verify', which is not an item's own instance", (entry with { Item = "items[0].verify" }).ItemProblem(ids));
        Assert.Equal("the entry 'a' is of the work item 'plan', which is not an item's own instance", (entry with { Item = "plan" }).ItemProblem(ids));

        // The run's store holds it so both ways: it writes no such record, and reads none back.
        using var directory = new TempDirectory();
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(directory.Path, directory.Path), "r1");
        var step = new FlowAffectedTestsFile(FlowAffectedTestsFile.CurrentSchema, "r1", At, [entry with { Item = "items[0].verify" }]);
        const string Refused = "the entry 'a' is of the work item 'items[0].verify', which is not an item's own instance";

        Assert.Equal(
            $"Refusing to write '{layout.AffectedTestsFile}', which would not read back: {Refused}.",
            Assert.Throws<InvalidOperationException>(() => store.WriteAffectedTests(layout, step, ids)).Message);
        Assert.False(File.Exists(layout.AffectedTestsFile));

        // Nor does it write one over a record it holds, or read one back, from its log or from an earlier release's document.
        store.WriteAffectedTests(layout, step with { Entries = [entry] }, ids);
        var written = File.ReadAllText(layout.AffectedTestsFile);

        Assert.Equal(
            $"Refusing to write '{layout.AffectedTestsFile}', which would not read back: {Refused}.",
            Assert.Throws<InvalidOperationException>(() => store.WriteAffectedTests(layout, step, ids)).Message);
        Assert.Equal(written, File.ReadAllText(layout.AffectedTestsFile));

        File.WriteAllText(layout.AffectedTestsFile, written.Replace("\"item\":\"items[0]\"", "\"item\":\"items[0].verify\"", StringComparison.Ordinal));
        IsRefused(layout.AffectedTestsFile);
        IsRefused(EarlierRelease.KeepWhole(layout.AffectedTestsFile, step));

        void IsRefused(string file)
        {
            var fresh = new OrchestrationStore(harness.FileSystem, harness.Output);

            Assert.Equal(
                $"'{file}' is {OrchestrationStore.AffectedTestsKind}, and does not read as one: {Refused}. Nothing was changed: a record is never guessed at.",
                Assert.Throws<HarnessException>(() => fresh.ReadAffectedTests(layout, SpeltRun.ItemsOf(null, OrchestrationKit.Spelt))).Message);
            Assert.True(fresh.HoldsAffectedTests(layout));
        }
    }

    /// <summary>
    /// An item's entry owed on every leg - kept as its test step starts - is settled by a visit that owes no leg a choice,
    /// its changes reaching nothing, and a record of that alone holds nothing for a gate; a choice a visit made is never
    /// settled so; and an entry owed on every leg leaves each leg whole, saying so.
    /// </summary>
    [Fact]
    public void AnEntryOwedOnEveryLeg_IsSettledByAVisitThatOwesNone_AndAChoiceIsNot()
    {
        var owed = Item("items[0]", null, []);
        var none = Item("items[0]", "a", null);

        Assert.Null(owed.With(none, Items).Legs);
        Assert.True(FlowAffectedTestsFile.Together([owed.With(none, Items)]).HoldsNothing);
        Assert.Equal(["native"], Item("items[0]", "a", [Chose("native", "A.1")]).With(none, Items).Legs!.Select(leg => leg.Leg));
        Assert.Empty(none.With(owed, Items).Legs!);
        Assert.False(FlowAffectedTestsFile.Together([owed]).HoldsNothing);
        Assert.Equal(
            "work item 'items[0]' kept no choice of units on the leg, so what it needs there is not known",
            FlowAffectedTestsFile.Together([owed]).Of("native").WholeBecause);
    }

    /// <summary>
    /// A filter a person wrote, kept under a key, is joined visit by visit, said by its entry, read by run.affectedTests as
    /// the filter it is - never a name, and a name never a filter - and alone makes the gate run; there every leg is given it as a filter, never among the names found in its listing; a
    /// unit a leg's runner listed under it is not kept as a unit of the leg's listing, for the filter gives it again; and an
    /// empty one is refused.
    /// </summary>
    [Fact]
    public void AFilterAsAPersonWroteIt_IsGivenEveryLegAsAFilter_NeverAsAName()
    {
        var first = new FlowAffectedTests("a", [], "items[0].verify", default) { Filters = ["Smoke*"] };
        var later = first.With(new FlowAffectedTests("a", ["Plan.1"], "items[0].again", default) { Filters = ["Smoke*", "Fast*"] }, Items);

        Assert.Equal(["Smoke*", "Fast*"], later.Filters);
        Assert.Equal(["Plan.1"], later.Units);
        Assert.Equal("'a': given every leg: Plan.1; given every leg as a person wrote its filter: Smoke*, Fast*", later.Told());
        Assert.Equal("""["Plan.1",{"filter":"Smoke*"},{"filter":"Fast*"}]""", FlowAffectedTestsFile.ValueOf([later]).ToJsonString());

        // Read back by a step's filter, each keeps who gave it - a filter a person wrote out in the flow configuration is
        // theirs though no entry holds it any longer - and a filter no person wrote, and anything else, is refused.
        Assert.Null(FlowAffectedTestsFile.Read(FlowAffectedTestsFile.ValueOf([later]), "run.affectedTests", FlowAffectedSaid.Of([later]), Wrote("Smoke*", "Fast*"), false, out var names, out var filters, out var unknown));
        Assert.Equal(["Plan.1"], names);
        Assert.Equal(["Smoke*", "Fast*"], filters);
        Assert.Empty(unknown);
        Assert.Null(FlowAffectedTestsFile.Read(System.Text.Json.Nodes.JsonNode.Parse("""[{"filter": "Fast*"}]"""), "x", FlowAffectedSaid.Of([]), Wrote("Smoke*", "Fast*"), false, out _, out var removed, out _));
        Assert.Equal(["Fast*"], removed);
        Assert.Equal(
            "'x' yields the filter 'Rogue*', which no person wrote in the flow configuration: a filter is given its runner as written only where a person wrote it out as a step's list, and never where an agent's value made it",
            FlowAffectedTestsFile.Read(System.Text.Json.Nodes.JsonNode.Parse("""["Plan.1", {"filter": "Rogue*"}]"""), "x", FlowAffectedSaid.Of([later]), Wrote("Smoke*", "Fast*"), false, out _, out _, out _));
        Assert.Equal(
            "'x' yields no list of names or of filters as a person wrote them: an item of it is neither a text nor an object that holds, alone, a filter under 'filter' or why what it selects is not known under 'unknown'",
            FlowAffectedTestsFile.Read(System.Text.Json.Nodes.JsonNode.Parse("""[{"filter": "Smoke*", "also": 1}]"""), "x", FlowAffectedSaid.Of([later]), Wrote(), false, out _, out _, out _));
        Assert.Equal(
            "'x' yields no list of names or of filters as a person wrote them",
            FlowAffectedTestsFile.Read(System.Text.Json.Nodes.JsonNode.Parse("""{"filter": "Smoke*"}"""), "x", FlowAffectedSaid.Of([later]), Wrote(), false, out _, out _, out _));
        Assert.False(FlowAffectedTestsFile.Together([first]).HoldsNothing);

        // A unit a leg's runner listed under the filter is not kept as a unit of its listing: the filter gives it again.
        var chose = new FlowAffectedTests("items[1]", [], "items[1].verify", default)
        {
            Item = "items[1]",
            Legs = [new AffectedLeg("native", 2, [new AffectedUnit("Smoke.1", AffectedSources.Filter, [], [], []), new AffectedUnit("Cart.1", AffectedSources.Changes, [], [], [])], [], false) { Filters = ["Smoke*"] }],
            Filters = ["Smoke*"],
        };
        var gate = FlowAffectedTestsFile.Together([later, chose]).Of("native");

        Assert.Equal(["Cart.1"], gate.Units);
        Assert.Equal(["Plan.1"], gate.Named);
        Assert.Equal(["Smoke*", "Fast*"], gate.Filters);

        // A leg's choice joined visit by visit keeps every filter either listed under, so its units listed so stay told.
        var visit = FlowAffectedTests.Joined(chose.Legs![0], new AffectedLeg("native", 2, [new AffectedUnit("Cart.2", AffectedSources.Changes, [], [], [])], [], false) { Filters = ["Fast*"] });

        Assert.Equal(["Fast*", "Smoke*"], visit.Filters);
        Assert.Null(visit.Problem());
        Assert.Equal("the entry 'a' holds a filter that is empty, or spaces alone", (later with { Filters = [" "] }).Problem());
    }

    /// <summary>
    /// A record a release from 0.6.21 to 0.7.2 wrote - schema 1, a step's filter written out as a list, a person's, kept among its units beside
    /// the names an expression yielded, an agent's, with nothing said of who gave each - is read by its schema as what it
    /// says: each unit one of no known giver, never a filter given a runner as written, for an agent's text never reaches a
    /// runner as its syntax, never a name, for a person's pattern would then select fewer, and none in run.affectedTests; a
    /// step that runs the run's work items together runs every leg whole for it, saying why, and its entry says so; that
    /// release said no owner of an entry, so each is of the work item of the step that kept it, or of none; the
    /// record is then one of schema 2, which reads back as it was - itself, needing nothing - and a later visit of the same
    /// key keeps them, never fewer. One that says schema 1 and holds what only schema 2 says, one of a schema this build does not know, and one
    /// whose units of no known giver are blank or twice, are refused; and a record of schema 2 reads back as it was kept,
    /// each leg's choice with it.
    /// </summary>
    [Fact]
    public void ARecordOfRelease072_ReadsItsUnitsAsOfNoKnownGiver_NoneHandedOnAndEveryLegWhole_AndOneOfSchema2ReadsBackAsKept()
    {
        const string written = """
            {
              "schema": 1,
              "run": "r1",
              "updatedAt": "2026-12-01 10:00:00",
              "entries": [
                {
                  "key": "a",
                  "units": [
                    "X",
                    "Y"
                  ],
                  "by": "items[0].verify",
                  "at": "2026-12-01 10:00:00"
                }
              ]
            }
            """;
        var file = JsonSerializer.Deserialize<FlowAffectedTestsFile>(written, JsonStateFile.Options)!;
        var meant = file.AsWritten(SpeltRun.ItemsOf(null, OrchestrationKit.Spelt));
        var entry = Assert.Single(meant.Entries);
        var together = FlowAffectedTestsFile.Together(meant.Entries);
        const string Why = "a release from 0.6.21 to 0.7.2 kept 'a''s units without saying who gave each - a filter a person wrote, or a name an agent's expression yielded";
        const string NewGone = "a release from 0.6.21 to 0.7.2 kept the run's units without saying who gave each - a filter a person wrote, or a name an agent's expression yielded; a value made from them may hold one no entry of the run's record holds as a unit of no known giver";

        Assert.Null(file.Problem());
        Assert.Equal((FlowAffectedTestsFile.CurrentSchema, (string?)null), (meant.Schema, meant.Problem()));

        // Read so, it is marked as a run a release from 0.6.21 to 0.7.2 began, which it wrote none of; the mark is kept as written, and a record
        // of schema 2 whose entry holds units of no known giver is marked as it is read; one that holds none is not.
        Assert.Equal((false, true), (file.BeganSchema1, meant.BeganSchema1));
        Assert.Equal(
            "its schema is 1, and it says what only a record of schema 2 says: that a release from 0.6.21 to 0.7.2 began the run",
            (file with { BeganSchema1 = true }).Problem());
        Assert.True(JsonSerializer.Deserialize<FlowAffectedTestsFile>(JsonSerializer.Serialize(meant with { Entries = [] }, JsonStateFile.Options), JsonStateFile.Options)!.AsWritten(SpeltRun.ItemsOf(null, OrchestrationKit.Spelt)).BeganSchema1);
        Assert.DoesNotContain("beganSchema1", JsonSerializer.Serialize(meant with { BeganSchema1 = false }, JsonStateFile.Options), StringComparison.Ordinal);
        Assert.Equal([true, false], new IReadOnlyList<FlowAffectedTests>[] { meant.Entries, [] }.Select(entries => (meant with { BeganSchema1 = false, Entries = entries }).AsWritten(SpeltRun.ItemsOf(null, OrchestrationKit.Spelt)).BeganSchema1));
        Assert.Empty(entry.Units);
        Assert.Empty(entry.Filters);
        Assert.Equal(["X", "Y"], entry.Unsourced);
        // That release said no owner: the entry is of the work item of the step that kept it, as the run's record of its
        // steps says it, and one a step of no work item kept is of none - so a later visit of that item joins it, and it is
        // still said by its key.
        Assert.Equal(((string?)"items[0]", false, "'a'"), (entry.Item, entry.Chosen, entry.Said));
        Assert.Null(Assert.Single(JsonSerializer.Deserialize<FlowAffectedTestsFile>(written.Replace("items[0].verify", "verify", StringComparison.Ordinal), JsonStateFile.Options)!.AsWritten(SpeltRun.ItemsOf(null, OrchestrationKit.Spelt)).Entries).Item);
        // Neither a name nor a person's filter: none of its units reaches run.affectedTests, so no step's filter that reads it
        // hands either on - in their place it says which tests they select is not known, which a step's filter reads as such
        // where the record says it, and refuses where it does not.
        var value = FlowAffectedTestsFile.ValueOf(meant.Entries);
        var unknown = $"{Why}, so which tests they select is not known";

        Assert.Equal(new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { [FlowAffectedTestsFile.UnknownMember] = unknown }).ToJsonString(), value.ToJsonString());
        Assert.Null(FlowAffectedTestsFile.Read(value, "run.affectedTests", new FlowAffectedSaid(meant.UnknownsSaid), Wrote(), meant.BeganSchema1, out var names, out var filters, out var unknowns));
        Assert.Empty(names);
        Assert.Empty(filters);
        Assert.Equal([unknown], unknowns);
        Assert.Equal(
            $"'x' yields that '{unknown}', which the run's record of affected tests never said: only the record says which of its units no one knows the giver of",
            FlowAffectedTestsFile.Read(value, "x", FlowAffectedSaid.Of([]), Wrote(), false, out _, out _, out _));
        // In a run a release from 0.6.21 to 0.7.2 began, a value may say it may hold units that release kept which no entry holds as such,
        // which a step's filter reads as such too - and so it reads an object this release wrote for an entry since removed,
        // never refusing it, every leg whole; in a run this release began neither is said, and both are refused.
        var gone = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { [FlowAffectedTestsFile.UnknownMember] = FlowAffectedTestsFile.UnknownOfGone });

        Assert.Equal(
            """a release from 0.6.21 to 0.7.2 kept the run's units without saying who gave each - a filter a person wrote, or a name an agent's expression yielded; a value made from them may hold one no entry of the run's record holds as a unit of no known giver, so which tests they select is not known""",
            FlowAffectedTestsFile.UnknownOfGone);
        Assert.Null(FlowAffectedTestsFile.Read(gone, "part.told", new FlowAffectedSaid(meant.UnknownsSaid), Wrote(), meant.BeganSchema1, out _, out _, out var goneUnknowns));
        Assert.Equal([FlowAffectedTestsFile.UnknownOfGone], goneUnknowns);
        Assert.Null(FlowAffectedTestsFile.Read(value, "part.told", FlowAffectedSaid.Of([]), Wrote(), beganSchema1: true, out _, out _, out var removedUnknowns));
        Assert.Equal([FlowAffectedTestsFile.UnknownOfGone], removedUnknowns);
        Assert.Equal(
            "its filter read that " + NewGone + ", so which tests they select is not known",
            FlowAffectedTestsFile.Unsourced([], removedUnknowns)!.Of("native").WholeBecause);
        Assert.Equal(
            $"'x' yields that '{FlowAffectedTestsFile.UnknownOfGone}', which the run's record of affected tests never said: only the record says which of its units no one knows the giver of",
            FlowAffectedTestsFile.Read(gone, "x", FlowAffectedSaid.Of([new FlowAffectedTests("kept", ["Alpha"], "items[2].verify", At)]), Wrote(), false, out _, out _, out _));
        // No runner is given any of it, and the leg runs whole, saying why.
        Assert.False(together.HoldsNothing);
        Assert.Empty(together.Of("native").Units);
        Assert.Empty(together.Of("native").Named);
        Assert.Empty(together.Of("native").Filters);
        Assert.Equal($"{Why}, so none is given its runner, and what it needs there is not known", together.Of("native").WholeBecause);
        Assert.Equal(
            "'a': a release from 0.6.21 to 0.7.2 kept its units without saying who gave each - a filter a person wrote, or a name an agent's expression yielded, so none is given a runner, and every leg runs whole at the gate: X, Y",
            entry.Told());

        // Written back as schema 2, it reads back as it was; a later visit of the key keeps them, the leg still whole.
        var back = JsonSerializer.Deserialize<FlowAffectedTestsFile>(JsonSerializer.Serialize(meant, JsonStateFile.Options), JsonStateFile.Options)!;
        var later = entry.With(new FlowAffectedTests("a", ["Z"], "items[0].verify#2", At) { Item = "items[0]" }, Items);

        Assert.Null(back.Problem());
        Assert.Same(back, back.AsWritten(SpeltRun.ItemsOf(null, OrchestrationKit.Spelt)));
        Assert.Equal(["X", "Y"], Assert.Single(back.Entries).Unsourced);
        Assert.Equal(["Z"], later.Units);
        Assert.Equal(["X", "Y"], later.Unsourced);
        Assert.Equal(new System.Text.Json.Nodes.JsonArray("Z", new System.Text.Json.Nodes.JsonObject { [FlowAffectedTestsFile.UnknownMember] = unknown }).ToJsonString(), FlowAffectedTestsFile.ValueOf([later]).ToJsonString());
        Assert.Equal($"{Why}, so none is given its runner, and what it needs there is not known", FlowAffectedTestsFile.Together([later]).Of("native").WholeBecause);

        Assert.Equal(
            "its schema is 1, and its entry 'a' says what only a record of schema 2 says",
            (file with { Entries = [file.Entries[0] with { Item = "items[0]" }] }).Problem());
        Assert.Equal(
            "its schema is 1, and its entry 'a' says what only a record of schema 2 says",
            (file with { Entries = [file.Entries[0] with { Filters = ["Smoke*"] }] }).Problem());
        Assert.Equal(
            "its schema is 1, and its entry 'a' says what only a record of schema 2 says",
            (file with { Entries = [file.Entries[0] with { Unsourced = ["X"] }] }).Problem());
        Assert.Equal("its schema is 3, and this build reads 1 and 2", (file with { Schema = 3 }).Problem());
        Assert.Equal("the entry 'a' says what it keeps and not every list it is made of", (meant with { Entries = [entry with { Unsourced = null! }] }).Problem());
        Assert.Equal("the entry 'a' holds a unit a release from 0.6.21 to 0.7.2 kept that is empty, or spaces alone", (meant with { Entries = [entry with { Unsourced = ["X", " "] }] }).Problem());
        Assert.Equal("the entry 'a' holds a unit a release from 0.6.21 to 0.7.2 kept twice", (meant with { Entries = [entry with { Unsourced = ["X", "X"] }] }).Problem());

        var kept = new FlowAffectedTestsFile(
            FlowAffectedTestsFile.CurrentSchema,
            "r1",
            At,
            [Item("items[0]", "a", [Whole("native", "why"), Chose("wsl", "A.1") with { NamedUnits = [new AffectedNamedUnits("A", ["A.1"])] }, Chose("arm", "R.1") with { Owed = true }])]);
        var read = JsonSerializer.Deserialize<FlowAffectedTestsFile>(JsonSerializer.Serialize(kept, JsonStateFile.Options), JsonStateFile.Options)!;

        Assert.Null(read.Problem());
        Assert.Same(read, read.AsWritten(SpeltRun.ItemsOf(null, OrchestrationKit.Spelt)));
        Assert.Equal("work item 'a' (items[0]) ran the leg whole: why", FlowAffectedTestsFile.Together(read.Entries).Of("native").WholeBecause);
        Assert.Equal(["A.1"], FlowAffectedTestsFile.Together(read.Entries).Of("wsl").Units);
        Assert.Equal(
            "work item 'a' (items[0]) owes the leg a choice for its newest changes, so what it needs there now is not known",
            FlowAffectedTestsFile.Together(read.Entries).Of("arm").WholeBecause);
        Assert.Equal(["A: A.1"], read.Entries[0].Legs![1].NamedUnits.Select(named => $"{named.Unit}: {string.Join(", ", named.Chose)}"));
    }

    /// <summary>
    /// What a step whose filter reads run.affectedTests runs where the record holds units of no known giver is every leg
    /// whole, each such entry said once in the record's order in the words a step that runs the run's work items together
    /// says it - and nothing of another entry's, whatever it chose or ran whole, for that step reads none of what an item
    /// chose on a leg; where no entry holds such units there is nothing of the kind, and what it reads is every unit kept.
    /// </summary>
    [Fact]
    public void WhatAStepReadingTheAffectedTestsRuns_WhereUnitsOfNoKnownGiverAreKept_IsEveryLegWholeForThemAlone()
    {
        var plain = new FlowAffectedTests("kept", ["Alpha"], "items[2].verify", At) { Filters = ["Smoke*"] };
        var whole = Item("items[0]", "a", [Whole("native", "why")]);
        var first = new FlowAffectedTests("b", [], "items[1].verify", At) { Unsourced = ["Parser.*"] };
        var second = new FlowAffectedTests("c", [], "items[3].verify", At) { Unsourced = ["Cart.Adds"] };

        var unsourced = FlowAffectedTestsFile.Unsourced([plain, first, whole, second], [])!;
        const string B = "a release from 0.6.21 to 0.7.2 kept 'b''s units without saying who gave each - a filter a person wrote, or a name an agent's expression yielded, so none is given its runner, and what it needs there is not known";

        Assert.Equal([first, second], unsourced.Entries);
        Assert.Empty(unsourced.Unknown);
        Assert.Equal(
            B + "; a release from 0.6.21 to 0.7.2 kept 'c''s units without saying who gave each - a filter a person wrote, or a name an agent's expression yielded, so none is given its runner, and what it needs there is not known",
            unsourced.Of("native").WholeBecause);
        // A value such a release made, whose texts no entry holds as units of no known giver, says they may be units it kept,
        // and the step says it after the entries -
        // an entry's own why, which it read too, said once, by the entry.
        Assert.Equal(
            B + "; its filter read that a release from 0.6.21 to 0.7.2 kept the run's units without saying who gave each - a filter a person wrote, or a name an agent's expression yielded; a value made from them may hold one no entry of the run's record holds as a unit of no known giver, so which tests they select is not known",
            FlowAffectedTestsFile.Unsourced([plain, first], [FlowAffectedTestsFile.UnknownOf(first), FlowAffectedTestsFile.UnknownOfGone])!.Of("native").WholeBecause);
        Assert.Null(FlowAffectedTestsFile.Unsourced([plain, whole], []));
        Assert.Null(FlowAffectedTestsFile.Unsourced([], []));
    }

    /// <summary>
    /// An entry that says the filter that kept it read what is not known (FlowAffectedTests.Unknown) - its step ran every
    /// leg whole for it - is read so by every reader of the record: a step that runs the run's work items together runs
    /// every leg whole for it, saying why, and never holds it as nothing; run.affectedTests says each why again where the
    /// entry stands, each once, which a step's filter reads as the record saying it, every leg whole for it, and refuses
    /// where no entry says it; a later visit of its key keeps every why; it reads back as kept; its entry says it; and a
    /// blank why, one twice, none at all, and a record of schema 1 that holds one are refused.
    /// </summary>
    [Fact]
    public void AnEntryWhoseFilterReadWhatIsNotKnown_IsReadSoByEveryReaderOfTheRecord()
    {
        const string Why = "it may hold what no one knows";
        var entry = new FlowAffectedTests("k", ["Alpha"], "read", At) { Unknown = [Why] };
        var other = new FlowAffectedTests("m", [], "again", At) { Unknown = [Why] };
        var together = FlowAffectedTestsFile.Together([entry]);

        Assert.False(together.HoldsNothing);
        Assert.False(FlowAffectedTestsFile.Together([other]).HoldsNothing);
        Assert.Equal("'k' ran every test of its legs: its filter read that " + Why, together.Of("native").WholeBecause);
        Assert.Empty(together.Of("native").Named);
        Assert.Equal(
            "'k' ran every test of its legs: its filter read that " + Why + "; 'm' ran every test of its legs: its filter read that " + Why,
            FlowAffectedTestsFile.Together([entry, other]).Of("native").WholeBecause);

        // run.affectedTests says it again, once, where the first entry that says it stands; a step's filter reads it as the
        // record says it, every leg whole for it, and refuses it where no entry says it.
        var value = FlowAffectedTestsFile.ValueOf([entry, other]);

        Assert.Equal("""["Alpha",{"unknown":"it may hold what no one knows"}]""", value.ToJsonString());
        Assert.Null(FlowAffectedTestsFile.Read(value, "run.affectedTests", FlowAffectedSaid.Of([entry, other]), Wrote(), false, out var names, out var filters, out var unknown));
        Assert.Equal(["Alpha"], names);
        Assert.Empty(filters);
        Assert.Equal([Why], unknown);
        Assert.Equal("its filter read that " + Why, FlowAffectedTestsFile.Unsourced([entry, other], unknown)!.Of("native").WholeBecause);
        Assert.Equal(
            $"'x' yields that '{Why}', which the run's record of affected tests never said: only the record says which of its units no one knows the giver of",
            FlowAffectedTestsFile.Read(value, "x", FlowAffectedSaid.Of([new FlowAffectedTests("n", ["Alpha"], "read", At)]), Wrote(), false, out _, out _, out _));

        // Each why is read once, however often a value says it - in a run a release from 0.6.21 to 0.7.2 began, every object no entry says
        // stands for the one text that may be a unit that release kept - and one an entry of no known giver's units says is
        // said by that entry, never again after the entries.
        Assert.Null(FlowAffectedTestsFile.Read(new System.Text.Json.Nodes.JsonArray(FlowAffectedTestsFile.UnknownObject(Why), FlowAffectedTestsFile.UnknownObject(Why)), "x", FlowAffectedSaid.Of([entry]), Wrote(), false, out _, out _, out var once));
        Assert.Equal([Why], once);
        Assert.Null(FlowAffectedTestsFile.Read(new System.Text.Json.Nodes.JsonArray(FlowAffectedTestsFile.UnknownObject("one"), FlowAffectedTestsFile.UnknownObject("two")), "x", FlowAffectedSaid.Of([]), Wrote(), beganSchema1: true, out _, out _, out var gone));
        Assert.Equal([FlowAffectedTestsFile.UnknownOfGone], gone);

        var both = new FlowAffectedTests("b", [], "both", At) { Unsourced = ["X"], Unknown = [Why] };

        Assert.Equal(
            new System.Text.Json.Nodes.JsonArray(FlowAffectedTestsFile.UnknownObject(FlowAffectedTestsFile.UnknownOf(both)), FlowAffectedTestsFile.UnknownObject(Why)).ToJsonString(),
            FlowAffectedTestsFile.ValueOf([both]).ToJsonString());
        Assert.Equal(
            "a release from 0.6.21 to 0.7.2 kept 'b''s units without saying who gave each - a filter a person wrote, or a name an agent's expression yielded, so none is given its runner, and what it needs there is not known; "
                + "'b' ran every test of its legs: its filter read that " + Why,
            FlowAffectedTestsFile.Unsourced([both], [FlowAffectedTestsFile.UnknownOf(both), Why])!.Of("native").WholeBecause);

        // A later visit keeps every why, each once; the record reads back as kept; the entry says it.
        Assert.Equal([Why, "another"], entry.With(new FlowAffectedTests("k", [], "read#2", At) { Unknown = ["another", Why] }, Items).Unknown);

        var kept = new FlowAffectedTestsFile(FlowAffectedTestsFile.CurrentSchema, "r1", At, [entry]);
        var back = JsonSerializer.Deserialize<FlowAffectedTestsFile>(JsonSerializer.Serialize(kept, JsonStateFile.Options), JsonStateFile.Options)!;

        Assert.Null(back.Problem());
        Assert.Equal([Why], Assert.Single(back.Entries).Unknown);
        Assert.Equal(
            "'k': given every leg: Alpha; its step ran every test of its legs, and every leg runs whole at the gate: its filter read that it may hold what no one knows",
            entry.Told());

        Assert.Equal("the entry 'k' says its filter read what is not known, and why is empty, or spaces alone", (kept with { Entries = [entry with { Unknown = [" "] }] }).Problem());
        Assert.Equal("the entry 'k' says twice why what its filter read is not known", (kept with { Entries = [entry with { Unknown = [Why, Why] }] }).Problem());
        Assert.Equal("the entry 'k' says what it keeps and not every list it is made of", (kept with { Entries = [entry with { Unknown = null! }] }).Problem());
        Assert.Equal("its schema is 1, and its entry 'k' says what only a record of schema 2 says", (kept with { Schema = 1, Entries = [entry with { Units = [] }] }).Problem());
    }

    /// <summary>
    /// An entry whose step was given no filter - its filterWhen read false, or it gives none - says so
    /// (FlowAffectedTests.Unfiltered), and is read by every reader of the record through the one reading that its step ran
    /// every test of its legs (FlowAffectedTests.RanWhole), beside what its filter read as not known: a step that runs the
    /// run's work items together runs every leg whole for it, alone or beside an entry that kept units, saying why, and never
    /// holds it as nothing; run.affectedTests says it under unknown, which a step's filter reads as the record saying it,
    /// every leg whole for it, and refuses where no entry says it; a later visit with a filter keeps it; it reads back as
    /// kept; its entry says it; and a blank why, and a record of schema 1 that holds one, are refused.
    /// </summary>
    [Fact]
    public void AnEntryWhoseStepWasGivenNoFilter_IsReadAsRunningEveryTestOfItsLegs_ByEveryReaderOfTheRecord()
    {
        const string Unfiltered = "the step that kept 'k' ran every test of its legs - its filterWhen read false - so which of them it needs is not known";
        var entry = new FlowAffectedTests("k", [], "items[0].verify", At) { Unfiltered = FlowAffectedTests.FilterWhenFalse };
        var other = new FlowAffectedTests("m", [], "items[1].verify", At) { Filters = ["Shop.*"] };

        Assert.Equal(["its filterWhen read false"], entry.RanWhole);
        Assert.Equal(["its filterWhen read false", "its filter read that it may hold what no one knows"], (entry with { Unknown = ["it may hold what no one knows"] }).RanWhole);
        Assert.Empty(other.RanWhole);

        // The gate runs every leg whole for it, alone or beside an entry that kept units, saying why, and never holds it as nothing.
        Assert.False(FlowAffectedTestsFile.Together([entry]).HoldsNothing);
        Assert.Equal("'k' ran every test of its legs: its filterWhen read false", FlowAffectedTestsFile.Together([entry]).Of("native").WholeBecause);

        var beside = FlowAffectedTestsFile.Together([other, entry]).Of("wsl");

        Assert.Equal("'k' ran every test of its legs: its filterWhen read false", beside.WholeBecause);
        Assert.Empty(beside.Filters);
        Assert.Equal(
            "'k' ran every test of its legs: it gives no filter",
            FlowAffectedTestsFile.Together([entry with { Unfiltered = FlowAffectedTests.NoFilter }]).Of("native").WholeBecause);

        // A work item's choice whose step ran every test of its legs is read so whatever it chose, said once: the gate's one
        // rule of a leg an entry leaves whole (FlowAffectedTests.WholeOn).
        var chosen = new FlowAffectedTests("items[0]", [], "items[0].verify", At) { Item = "items[0]", Legs = [], Unfiltered = FlowAffectedTests.FilterWhenFalse };

        Assert.Equal("work item 'items[0]' ran every test of its legs: its filterWhen read false", FlowAffectedTestsFile.Together([chosen]).Of("native").WholeBecause);
        Assert.Equal(["ran every test of its legs: its filterWhen read false"], chosen.WholeOn(null));
        Assert.Equal(["kept no choice of units on the leg, so what it needs there is not known"], (chosen with { Unfiltered = null }).WholeOn(null));
        Assert.Empty(other.WholeOn(null));

        // run.affectedTests says it under unknown; a step's filter reads it as the record says it, every leg whole for it, and
        // refuses it where no entry says it.
        var value = FlowAffectedTestsFile.ValueOf([other, entry]);

        Assert.Equal(
            (2, "Shop.*", Unfiltered),
            (value.Count, value[0]![FlowAffectedTestsFile.FilterMember]!.GetValue<string>(), value[1]![FlowAffectedTestsFile.UnknownMember]!.GetValue<string>()));
        Assert.Null(FlowAffectedTestsFile.Read(value, "run.affectedTests", FlowAffectedSaid.Of([other, entry]), Wrote("Shop.*"), false, out var names, out var filters, out var unknown));
        Assert.Empty(names);
        Assert.Equal(["Shop.*"], filters);
        Assert.Equal([Unfiltered], unknown);
        Assert.Equal("its filter read that " + Unfiltered, FlowAffectedTestsFile.Unsourced([other, entry], unknown)!.Of("native").WholeBecause);
        Assert.Equal(
            $"'x' yields that '{Unfiltered}', which the run's record of affected tests never said: only the record says which of its units no one knows the giver of",
            FlowAffectedTestsFile.Read(value, "x", FlowAffectedSaid.Of([other]), Wrote("Shop.*"), false, out _, out _, out _));

        // A later visit given a filter keeps it, for its step ran every test of its legs all the same; the record reads back as
        // kept; the entry says it.
        Assert.Equal(FlowAffectedTests.FilterWhenFalse, entry.With(new FlowAffectedTests("k", ["Alpha"], "items[0].verify#2", At), Items).Unfiltered);
        Assert.Equal(FlowAffectedTests.FilterWhenFalse, new FlowAffectedTests("k", ["Alpha"], "items[0].verify", At).With(entry, Items).Unfiltered);

        var kept = new FlowAffectedTestsFile(FlowAffectedTestsFile.CurrentSchema, "r1", At, [entry]);
        var back = JsonSerializer.Deserialize<FlowAffectedTestsFile>(JsonSerializer.Serialize(kept, JsonStateFile.Options), JsonStateFile.Options)!;

        Assert.Null(back.Problem());
        Assert.Equal(FlowAffectedTests.FilterWhenFalse, Assert.Single(back.Entries).Unfiltered);
        Assert.Equal("'k': its step ran every test of its legs, and every leg runs whole at the gate: its filterWhen read false", entry.Told());

        Assert.Equal("the entry 'k' says its step was given no filter, and why is empty, or spaces alone", (kept with { Entries = [entry with { Unfiltered = " " }] }).Problem());
        Assert.Equal("its schema is 1, and its entry 'k' says what only a record of schema 2 says", (kept with { Schema = 1 }).Problem());
    }

    /// <summary>
    /// A later visit never narrows an earlier one's choice: as it starts it owes every leg a choice, so a leg an earlier
    /// visit chose on is owed again - its units kept for the record, the gate running it whole - until the later visit
    /// chooses on it, its units then joined to the earlier ones; a leg the later visit never answers for - its step's leg
    /// ended before it chose - stays owed, and its entry says so; and while a leg is owed nothing is said missed.
    /// </summary>
    [Fact]
    public void ALaterVisit_NeverNarrowsAnEarlierChoice_ALegItDidNotChooseOnIsOwedAgain_AndRunsWholeAtTheGate()
    {
        var first = Item("items[0]", "a", [Chose("native", "A.1"), Chose("wsl", "W.1")]) with { Named = [new AffectedNamed("A", AffectedNamers.Check)] };
        var started = first.With(Item("items[0]", null, []), Items);

        Assert.Equal([true, true], started.Legs!.Select(leg => leg.Owed));
        Assert.Equal(["A.1"], started.Legs![0].Names);
        Assert.Equal(
            "work item 'a' (items[0]) owes the leg a choice for its newest changes, so what it needs there now is not known",
            FlowAffectedTestsFile.Together([started]).Of("native").WholeBecause);

        var answered = started.With(Item("items[0]", null, [Chose("native", "A.2")]), Items);
        var native = FlowAffectedTestsFile.Together([answered]).Of("native");

        Assert.Equal([false, true], answered.Legs!.Select(leg => leg.Owed));
        Assert.Equal(["A.2", "A.1"], native.Units);
        Assert.Null(native.WholeBecause);
        Assert.Equal(
            "work item 'a' (items[0]) owes the leg a choice for its newest changes, so what it needs there now is not known",
            FlowAffectedTestsFile.Together([answered]).Of("wsl").WholeBecause);
        Assert.Equal(
            "work item 'a' (items[0]): named for it: A (by check); leg 'native': its changes chose 2 of its 3 unit(s); "
                + "leg 'wsl': its newest visit owes it a choice, so what it needs there now is not known and it runs whole at the gate; "
                + "before, its changes chose 1 of its 3 unit(s)",
            answered.Told());
        Assert.Empty(answered.Missed);

        // A visit whose item's changes reach nothing owes no leg: what earlier visits chose stays as it was, owed nowhere.
        Assert.Equal([false, false], first.With(Item("items[0]", null, null), Items).Legs!.Select(leg => leg.Owed));
    }

    /// <summary>
    /// What a check named beyond the graph's choice holds that name to the units its leg's runner lists for it, and those to what chose
    /// them - never the name to a unit's name, another language for most runners: a name whose units the changes chose is
    /// no miss, though its name is no unit's; one with a unit only the name chose is; one its runner lists nothing for ran
    /// nowhere and is none; and one named by a plan is none, for only a check's judges the graph. None is said where a leg
    /// ran whole, or the newest visit owes a leg a choice: what the graph chose there is not known.
    /// </summary>
    [Fact]
    public void WhatTheGraphMissed_HoldsANameToTheUnitsItsRunnerListsForIt_NeverToAUnitsName()
    {
        var leg = new AffectedLeg(
            "wsl",
            4,
            [
                new AffectedUnit("tests/cart.test.js", AffectedSources.Changes, [], [], []),
                new AffectedUnit("tests/pay.test.js", AffectedSources.Named, [], [], []),
                new AffectedUnit("tests/plan.test.js", AffectedSources.Named, [], [], []),
            ],
            [],
            Whole: false)
        {
            NamedUnits =
            [
                new AffectedNamedUnits("cart", ["tests/cart.test.js"]),
                new AffectedNamedUnits("pay", ["tests/pay.test.js"]),
                new AffectedNamedUnits("gone", []),
                new AffectedNamedUnits("plan", ["tests/plan.test.js"]),
            ],
        };
        var entry = Item("items[0]", "a", [leg]) with
        {
            Named =
            [
                new AffectedNamed("cart", AffectedNamers.Check),
                new AffectedNamed("pay", AffectedNamers.Check),
                new AffectedNamed("gone", AffectedNamers.Check),
                new AffectedNamed("plan", AffectedNamers.Plan),
            ],
        };

        Assert.Equal((0, "pay"), (entry.Missed.Count, Assert.Single(entry.Besides)));
        Assert.Empty((entry with { Legs = [leg, Whole("native", "why")] }).Besides);
        Assert.Empty((entry with { Legs = [leg with { Owed = true }] }).Besides);

        // One that failed is what the graph missed, and stays so once it is mended; one of another leg or unit is not.
        var failed = entry with { Ran = [Came("wsl", "tests/pay.test.js", AgainOutcomes.Red)] };
        var mended = failed.With(entry with { Ran = [Came("wsl", "tests/pay.test.js", AgainOutcomes.Passed)] }, Items);

        Assert.Equal(("pay", 0), (Assert.Single(failed.Missed), failed.Besides.Count));
        Assert.Equal(("pay", 0), (Assert.Single(mended.Missed), mended.Besides.Count));
        Assert.Equal("pay", Assert.Single(mended.With(entry with { Ran = [Came("wsl", "tests/pay.test.js", AgainOutcomes.Passed)] }, Items).Missed));
        Assert.Empty((entry with { Ran = [Came("native", "tests/pay.test.js", AgainOutcomes.Red), Came("wsl", "tests/cart.test.js", AgainOutcomes.Red)] }).Missed);

        // One red without the item's change, or now and then, is none; one red of its own beside it, or of no verdict, is.
        Assert.Equal(("pay", 0), (Assert.Single(Proved(FlowProofVerdicts.Before, FlowProofVerdicts.Changing).Besides), Proved(FlowProofVerdicts.Before, FlowProofVerdicts.Changing).Missed.Count));
        Assert.Equal("pay", Assert.Single(Proved(FlowProofVerdicts.Before, null).Missed));
        Assert.Empty(Proved(FlowProofVerdicts.Before).With(entry with { Ran = [Came("wsl", "tests/pay.test.js", AgainOutcomes.Passed)] }, Items).Missed);

        FlowAffectedTests Proved(params string?[] verdicts)
            => entry with { Ran = [Came("wsl", "tests/pay.test.js", AgainOutcomes.Red) with { Red = [.. verdicts.Select((verdict, at) => new FlowAffectedRanTest($"t{at}", verdict))] }] };

        static FlowAffectedRan Came(string on, string unit, string came) => new(on, unit, came, [], "items[0].verify", DateTimeOffset.UnixEpoch);
    }

    /// <summary>
    /// An entry made to keep the units a check named before any test step of its item asked of its changes says it was not
    /// asked - never that its changes reach no test - until a step asks, whose answer it then says.
    /// </summary>
    [Fact]
    public void AnEntryMadeWithNoAsk_SaysItWasNotAsked_NeverThatItsChangesReachNoTest()
    {
        var unasked = new FlowAffectedTests("items[0]", [], "items[0].fix#1.route", At)
        {
            Item = "items[0]",
            Named = [new AffectedNamed("CheckTests", AffectedNamers.Check)],
            Unasked = true,
        };

        Assert.Equal(
            "work item 'items[0]': named for it: CheckTests (by check); no test step of it has asked what its changes reach, so nothing is said of them",
            unasked.Told());

        var asked = unasked.With(Item("items[0]", null, null), Items);

        Assert.False(asked.Unasked);
        Assert.Equal(
            "work item 'items[0]': named for it: CheckTests (by check); no leg owes it a choice: its changes reach no test",
            asked.Told());
    }

    /// <summary>
    /// How each unit a work item's test steps ran came out is kept by leg and unit, the newest step's kept: a later visit's
    /// result of a unit replaces an earlier one's, and one it did not run stays - and one of the leg under a filter as a
    /// person wrote it never replaces the leg run whole, nor the reverse. A test reads red, with its verdict, only where
    /// its run named it red; any other of a run that passed, or came out red naming others, by what that run's reports said
    /// of it - not known where it kept none, as these runs kept none; and the leg itself as every result the newest step
    /// that ran it kept says - passed only where each passed.
    /// </summary>
    [Fact]
    public void EachUnitsOwnResult_IsTheNewestStepsThatRanIt_ReadTestByTest()
    {
        var earlier = Item("items[0]", "a", [Chose("native", "A.1", "B.1")]) with
        {
            Ran = [Ran("native", "A.1", AgainOutcomes.Red, "items[0].verify", ("A.1.Holds", FlowProofVerdicts.Own)), Ran("native", "B.1", AgainOutcomes.Passed, "items[0].verify")],
        };
        var later = Item("items[0]", "a", [Chose("native", "A.1"), Whole("wsl", "why")]) with
        {
            Ran = [Ran("native", "A.1", AgainOutcomes.Passed, "items[0].reverify"), Ran("wsl", null, AgainOutcomes.Red, "items[0].reverify", ("W.Holds", FlowProofVerdicts.Before))],
        };

        var joined = earlier.With(later, Items);

        Assert.Equal(
            [("native", (string?)"B.1", "items[0].verify"), ("native", "A.1", "items[0].reverify"), ("wsl", null, "items[0].reverify")],
            joined.Ran.Select(ran => (ran.Leg, ran.Unit, ran.By)));
        Assert.Equal("unknown::items[0].reverify", Said(joined.RanOf("native", "A.1", "A.1.Holds", itself: false)));
        Assert.Equal("unknown::items[0].verify", Said(joined.RanOf("native", "B.1", "B.1.Holds", itself: false)));
        Assert.Equal("red:before:items[0].reverify", Said(joined.RanOf("wsl", "W", "W.Holds", itself: false)));
        Assert.Equal("unknown::items[0].reverify", Said(joined.RanOf("wsl", "W", "W.Other", itself: false)));
        Assert.Equal(FlowAffectedResults.NoneKept, joined.RanOf("wsl", "W", "W.Other", itself: false)!.Why);
        Assert.Equal("none", Said(joined.RanOf("native", "C.1", "C.1.Holds", itself: false)));
        Assert.Equal("passed::items[0].reverify", Said(joined.RanOf("native", null, "native", itself: true)));
        Assert.Equal("red::items[0].reverify", Said(joined.RanOf("wsl", null, "wsl", itself: true)));
        Assert.Equal("red::items[0].verify", Said(earlier.RanOf("native", null, "native", itself: true)));
        Assert.Equal("none", Said(joined.RanOf("other", null, "other", itself: true)));

        // A leg's result under a filter as a person wrote it is kept apart from the leg run whole, visit by visit: neither
        // replaces the other.
        var underFilter = earlier with { Ran = [Ran("wsl", null, AgainOutcomes.Passed, "items[0].verify") with { Filtered = true }] };

        Assert.Equal([true, false], underFilter.With(later, Items).Ran.Where(ran => ran.Leg == "wsl").Select(ran => ran.Filtered));
    }

    /// <summary>
    /// A test of a unit its item's own run came out red by - another test of it, which that run named red - is told by how
    /// it came out itself there, as that run's reports said it, for a run that came out red read its reports whole and named
    /// every test red in it: passed where they named it as one that ran, skipped where they said it did not run, and not
    /// known, saying why, where they do not say it ran - never red from its unit's red; red, with its verdict, only where
    /// the run named it so. The same run under a filter as a person wrote it is read by the same rule - one that came out
    /// neither passed nor red tells each test as it came out, whatever its reports said - and so is whether every run of the
    /// leg passed it: one rule of a test's own outcome in a run.
    /// </summary>
    [Fact]
    public void ATestOfAUnitItsOwnRunCameOutRedByAnother_IsToldByWhatThatRunsReportsSaid_NeverRedFromItsUnitsRed()
    {
        static FlowAffectedRan Red(string? unit)
            => new("native", unit, AgainOutcomes.Red, [new FlowAffectedRanTest("Cart.Old", FlowProofVerdicts.Before)], "items[0].verify", At) { Order = 1, Filtered = unit is null };

        static FlowAffectedReported Reports(LegReported reported) => new("native", reported) { Order = 1 };

        static (string, string?) Unknown(FlowAffectedResult? result) => (result!.Came, result.Why);

        var reported = Reports(new LegReported(["Cart.Old", "Cart.Total", "Cart.Skip"], skipped: ["Cart.Skip"]));
        var unit = new FlowAffectedResults([Red("Cart")], [reported]);

        Assert.Equal("red:before:items[0].verify", Said(unit.RanOf("native", "Cart", "Cart.Old", itself: false)));
        Assert.Equal("passed::items[0].verify", Said(unit.RanOf("native", "Cart", "Cart.Total", itself: false)));
        Assert.Equal("skipped::items[0].verify", Said(unit.RanOf("native", "Cart", "Cart.Skip", itself: false)));
        Assert.Equal((FlowProofOutcomes.Unknown, (string?)FlowAffectedResults.Unnamed), Unknown(unit.RanOf("native", "Cart", "Cart.Gone", itself: false)));
        Assert.Equal((FlowProofOutcomes.Unknown, (string?)FlowAffectedResults.NoneKept), Unknown(new FlowAffectedResults([Red("Cart")]).RanOf("native", "Cart", "Cart.Total", itself: false)));
        Assert.Equal(
            (FlowProofOutcomes.Unknown, (string?)LegReported.NoReport),
            Unknown(new FlowAffectedResults([Red("Cart")], [Reports(new LegReported(["Cart.Old"], LegReported.NoReport))]).RanOf("native", "Cart", "Cart.Total", itself: false)));
        Assert.Equal("red::items[0].verify", Said(unit.RanOf("native", null, "native", itself: true)));

        // The same run under a filter as a person wrote it says the same of each test it reported.
        var filter = new FlowAffectedResults([Red(unit: null)], [reported]);

        Assert.Equal("red:before:items[0].verify", Said(filter.RanOf("native", null, "Cart.Old", itself: false)));
        Assert.Equal("passed::items[0].verify", Said(filter.RanOf("native", null, "Cart.Total", itself: false)));
        Assert.Equal("skipped::items[0].verify", Said(filter.RanOf("native", null, "Cart.Skip", itself: false)));

        // A run that came out neither passed nor red tells each test as it came out, whatever its reports said of it: which
        // of its tests are red is not known whole there.
        var stopped = new FlowAffectedResults([Red(unit: null) with { Came = FlowProofOutcomes.Stopped, Red = [] }], [reported]);

        Assert.Equal("stopped::items[0].verify", Said(stopped.RanOf("native", null, "Cart.Skip", itself: false)));
        Assert.Equal("stopped::items[0].verify", Said(stopped.RanOf("native", null, "Cart.Total", itself: false)));

        // Every run of the leg read together, by the same rule: the test its run did not name red passed there.
        Assert.Equal([true, false, false, false, false], new[] { "Cart.Total", "Cart.Old", "Cart.Skip", "Cart.Gone", "native" }.Select(test => unit.PassedOn("native", test, itself: test == "native")));
    }

    /// <summary>
    /// A leg's line says how each unit it ran came out: a unit holding a test its run named red is red, each red test with
    /// what the step's proof made of it - none where the proof did not end - and a unit beside it passed; a leg red at its
    /// build leaves each unit not built, and one whose reports were not read whole leaves each unreported, the leg itself
    /// its one red test; a leg run whole is one result; a leg that ended otherwise, stopped; and a leg that chose nothing,
    /// none. Units a step was given by name are said alike, but one no red test is held in passes only where every red test
    /// is held in one of them; and a leg run under a filter as a person wrote it is one result of the leg under it, which
    /// tells of the leg itself alone and never of a unit.
    /// </summary>
    [Fact]
    public void ALegsLine_SaysHowEachUnitItRanCameOut_EachRedTestWithWhatTheProofMadeOfIt()
    {
        static LedgerLine Line(LegVerdict verdict, AffectedLeg? chose, LegRed? red)
            => Assert.Single(LedgerReport.From([new LegEntry { Leg = "native", Verdict = verdict, Affected = chose, Red = red }], 0).Lines);

        static FlowProofTest Proved(string test, string verdict) => new(test, null, verdict, null, "why", new FlowProofRuns(AgainOutcomes.Red, null, null, null));

        var proof = new FlowProof(FlowProof.CurrentSchema, "items[0].verify", 1, "items[0]", [new FlowProofLeg("native", [Proved("A.1.Holds", FlowProofVerdicts.Own), Proved("native", FlowProofVerdicts.Before)], null)]) { Ended = true };
        var named = new LegRed([new LegRedTest("A.1.Holds", "A.1")]);

        Assert.Equal("native A.1 red [A.1.Holds:own] | native B.1 passed []", Said(FlowAffectedRan.Of(Line(LegVerdict.Failed, Chose("native", "A.1", "B.1"), named), proof, "items[0].verify").Ran));
        Assert.Equal("native A.1 red [A.1.Holds:]", Said(FlowAffectedRan.Of(Line(LegVerdict.Failed, Chose("native", "A.1"), named), proof with { Ended = false }, "items[0].verify").Ran));
        Assert.Equal("native A.1 unbuilt [native:before]", Said(FlowAffectedRan.Of(Line(LegVerdict.Failed, Chose("native", "A.1"), red: null), proof, "items[0].verify").Ran));

        var unbuilt = new FlowAffectedResults([Assert.Single(FlowAffectedRan.Of(Line(LegVerdict.Failed, Chose("native", "A.1"), red: null), proof, "items[0].verify").Ran) with { Order = 1 }]);

        Assert.Equal("unbuilt::items[0].verify", Said(unbuilt.RanOf("native", "A.1", "A.1.Holds", itself: false)));

        // The leg itself, its one red test where it was red at its build, or where its reports could not be read, is red there
        // with what the proof made of it.
        var unreported = new FlowAffectedResults([Assert.Single(FlowAffectedRan.Of(Line(LegVerdict.Failed, Chose("native", "A.1"), named with { Unknown = "a report could not be read" }), proof, "items[0].verify").Ran) with { Order = 1 }]);

        Assert.Equal("red:before:items[0].verify", Said(unbuilt.RanOf("native", null, "native", itself: true)));
        Assert.Equal("red:before:items[0].verify", Said(unreported.RanOf("native", null, "native", itself: true)));
        Assert.Equal("native A.1 unreported [native:before]", Said(FlowAffectedRan.Of(Line(LegVerdict.Failed, Chose("native", "A.1"), named with { Unknown = "a report could not be read" }), proof, "items[0].verify").Ran));
        Assert.Equal("native - passed []", Said(FlowAffectedRan.Of(Line(LegVerdict.Passed, Whole("native", "why"), red: null), proof, "items[0].verify").Ran));
        Assert.Equal("native A.1 stopped []", Said(FlowAffectedRan.Of(Line(LegVerdict.Unwitnessed, Chose("native", "A.1"), red: null), proof, "items[0].verify").Ran));
        Assert.Empty(FlowAffectedRan.Of(Line(LegVerdict.Passed, chose: null, red: null), proof, "items[0].verify").Ran);

        // Units given by name, its line choosing none: one no red test is held in passed only where every red test is held
        // in one of them; else which of them its red tests are of is not known, and each red test none of them holds is kept
        // once for the run - never in each unit's result.
        Assert.Equal("native A.1 red [A.1.Holds:own] | native B.1 passed []", Said(FlowAffectedRan.Of(Line(LegVerdict.Failed, chose: null, named), ["A.1", "B.1"], proof, "items[0].verify").Ran));
        Assert.Equal("native B.1 unreported []", Said(FlowAffectedRan.Of(Line(LegVerdict.Failed, chose: null, named), ["B.1"], proof, "items[0].verify").Ran));
        Assert.Equal("native [A.1.Holds:own]", Said(FlowAffectedRan.Of(Line(LegVerdict.Failed, chose: null, named), ["B.1"], proof, "items[0].verify").Unplaced));
        Assert.Equal("native B.1 passed []", Said(FlowAffectedRan.Of(Line(LegVerdict.Passed, chose: null, red: null), ["B.1"], proof, "items[0].verify").Ran));
        Assert.Equal("native - unreported [native:before]", Said(FlowAffectedRan.Of(Line(LegVerdict.Failed, chose: null, named with { Unknown = "a report could not be read" }), units: null, proof, "items[0].verify").Ran));

        // None is kept for the run where every red test is held in a unit it ran, or it ran the leg whole.
        Assert.Equal(["none", "none", "none"], new IReadOnlyList<string>?[] { ["A.1", "B.1"], ["A.1"], null }.Select(units => Said(FlowAffectedRan.Of(Line(LegVerdict.Failed, chose: null, named), units, proof, "items[0].verify").Unplaced)));

        // A leg run under a filter as a person wrote it, given its runner as written, is one result of the leg under it -
        // never of a unit, never keyed by the filter's text - which, its run keeping no outcome of each test, tells of the
        // leg itself alone, and says why whether it selected a test is not known, in the one words of a run that kept none.
        var under = FlowAffectedRan.UnderFilter(Line(LegVerdict.Failed, chose: null, named), proof, "items[0].verify") with { Order = 1 };
        var results = new FlowAffectedResults([under]);

        Assert.Equal((true, (string?)null, AgainOutcomes.Red, "leg 'native' run under a filter as a person wrote it"), (under.Filtered, under.Unit, under.Came, under.Told));
        Assert.Null(FlowAffectedReported.Of(Line(LegVerdict.Failed, chose: null, named)));
        Assert.Null(results.RanOf("native", "A.1", "A.1.Holds", itself: false));
        Assert.Null(results.RanOf("native", null, "A.1.Holds", itself: false));
        Assert.Equal<(bool, string?)?>((false, FlowAffectedResults.NoneKept), results.UnderFilter("native", "A.1.Holds"));
        Assert.Null(results.UnderFilter("wsl", "A.1.Holds"));
        Assert.Equal(AgainOutcomes.Red, results.RanOf("native", null, "native", itself: true)!.Came);
        Assert.Equal(
            "the result of leg 'native' run under a filter as a person wrote it names the unit 'Smoke*', and no listing says which units that filter selected",
            (under with { Unit = "Smoke*" }).Problem());
        Assert.Null(under.Problem());
    }

    /// <summary>
    /// A test its item's own run named red that no unit it ran holds - its listing held it in no unit, or in one the run did
    /// not run - is red in every result of that run, with what the step's proof made of it, though kept once for the run and
    /// never in each unit's result: the unit the run came out red by another test is never read as passing it by the run's
    /// reports, nor is the leg with every run of it read together. Kept while a result of its run is - a later visit that
    /// ran the unit again drops it, one that ran another unit keeps it - refused where it cannot be, and read back from the
    /// record as kept.
    /// </summary>
    [Fact]
    public void ARedTestItsRunNamedThatNoUnitItRanHolds_IsRedInEveryResultOfThatRun_KeptOnceForTheRun()
    {
        static FlowProofTest Proved(string test, string verdict) => new(test, null, verdict, null, "why", new FlowProofRuns(AgainOutcomes.Red, null, null, null));

        var line = Assert.Single(LedgerReport.From(
            [
                new LegEntry
                {
                    Leg = "native",
                    Verdict = LegVerdict.Failed,
                    Affected = Chose("native", "Cart"),
                    Red = new LegRed([new LegRedTest("Cart.Old", "Cart"), new LegRedTest("Gap.Lost"), new LegRedTest("Shop.Rate", "Shop")]),
                    Reported = new LegReported(["Cart.Old", "Cart.Total", "Gap.Lost", "Shop.Rate"]),
                },
            ],
            0).Lines);
        var proof = new FlowProof(FlowProof.CurrentSchema, "items[0].verify", 1, "items[0]", [new FlowProofLeg("native", [Proved("Cart.Old", FlowProofVerdicts.Own), Proved("Gap.Lost", FlowProofVerdicts.Before)], null)]) { Ended = true };
        var (ran, unplaced) = FlowAffectedRan.Of(line, proof, "items[0].verify");

        Assert.Equal("native Cart red [Cart.Old:own]", Said(ran));
        Assert.Equal("native [Gap.Lost:before,Shop.Rate:]", Said(unplaced));

        var entry = Item("items[0]", "a", [Chose("native", "Cart")]) with
        {
            Ran = [.. ran.Select(one => one with { Order = 1 })],
            Reported = [FlowAffectedReported.Of(line)! with { Order = 1 }],
            Unplaced = [unplaced! with { Order = 1 }],
        };

        // Red, with its verdict, whichever result of the run is asked; the run's other tests by its reports.
        Assert.Equal("red:before:items[0].verify", Said(entry.RanOf("native", "Cart", "Gap.Lost", itself: false)));
        Assert.Equal("red::items[0].verify", Said(entry.RanOf("native", "Cart", "Shop.Rate", itself: false)));
        Assert.Equal("red:own:items[0].verify", Said(entry.RanOf("native", "Cart", "Cart.Old", itself: false)));
        Assert.Equal("passed::items[0].verify", Said(entry.RanOf("native", "Cart", "Cart.Total", itself: false)));
        Assert.Equal([false, false, false, true], new[] { "Gap.Lost", "Shop.Rate", "Cart.Old", "Cart.Total" }.Select(test => entry.Results.PassedOn("native", test, itself: false)));

        // A later visit that ran the unit again leaves no result of the first run: what it kept for the run goes with it. One
        // that ran another unit leaves the first run's result of Cart, and what it kept for the run stays.
        static FlowAffectedTests Visit(string unit, long order)
            => new("items[0]", [], "items[0].reverify", At)
            {
                Item = "items[0]",
                Ran = [new FlowAffectedRan("native", unit, AgainOutcomes.Passed, [], "items[0].reverify", At) { Order = order }],
                Reported = [new FlowAffectedReported("native", new LegReported([$"{unit}.Total", "Gap.Lost", "Shop.Rate"])) { Order = order }],
            };

        var again = entry.With(Visit("Cart", 2), Items);
        var beside = entry.With(Visit("Other", 2), Items);

        Assert.Empty(again.Unplaced);
        Assert.Equal("passed::items[0].reverify", Said(again.RanOf("native", "Cart", "Gap.Lost", itself: false)));
        Assert.Equal([1L], beside.Unplaced.Select(kept => kept.Order));
        Assert.Equal("red:before:items[0].verify", Said(beside.RanOf("native", "Cart", "Gap.Lost", itself: false)));
        Assert.False(beside.Results.PassedOn("native", "Gap.Lost", itself: false));

        // Held to sense where it is read, and read back as kept.
        Assert.Null(entry.Problem());
        Assert.Equal(
            "the entry 'items[0]' holds the red tests leg 'native''s run in place 1 named that no unit of it holds twice",
            (entry with { Unplaced = [entry.Unplaced[0], entry.Unplaced[0]] }).Problem());
        Assert.Equal(
            "the entry 'items[0]': the red tests leg 'native''s run named that no unit of it holds hold no place in the record's order: 0",
            (entry with { Unplaced = [entry.Unplaced[0] with { Order = 0 }] }).Problem());
        Assert.Equal(
            "the entry 'items[0]': the red tests leg 'native''s run named that no unit of it holds name a test twice",
            (entry with { Unplaced = [entry.Unplaced[0] with { Red = [new("Gap.Lost", null), new("Gap.Lost", null)] }] }).Problem());
        Assert.Equal(
            "the entry 'items[0]': the red tests leg 'native''s run named that no unit of it holds name a test it says nothing of",
            (entry with { Unplaced = [entry.Unplaced[0] with { Red = [] }] }).Problem());
        Assert.Equal(
            "the entry 'items[0]': the red tests leg 'native''s run named that no unit of it holds say 'Gap.Lost' was proved 'green', which is none of " + string.Join(", ", FlowProofVerdicts.All),
            (entry with { Unplaced = [entry.Unplaced[0] with { Red = [new("Gap.Lost", "green")] }] }).Problem());
        Assert.Equal(
            "the entry 'items[0]': the red tests a run named that no unit of it holds name no leg",
            (entry with { Unplaced = [entry.Unplaced[0] with { Leg = " " }] }).Problem());
        Assert.Equal(
            "its schema is 1, and its entry 'items[0]' says what only a record of schema 2 says",
            new FlowAffectedTestsFile(1, "r1", At, [new FlowAffectedTests("items[0]", [], "items[0].verify", At) { Unplaced = entry.Unplaced }]).Problem());

        var read = JsonSerializer.Deserialize<FlowAffectedTestsFile>(JsonSerializer.Serialize(new FlowAffectedTestsFile(FlowAffectedTestsFile.CurrentSchema, "r1", At, [entry]), JsonStateFile.Options), JsonStateFile.Options)!;

        Assert.Null(read.Problem());
        Assert.Equal(Said(entry.Unplaced[0]), Said(Assert.Single(read.Entries[0].Unplaced)));
        Assert.Equal(1L, read.Entries[0].Unplaced[0].Order);
    }

    /// <summary>
    /// A run of a leg that came out neither passed nor red - its reports could not all be read, or it stopped - is no pass
    /// of a test when every run of the leg is read together, though its reports name the test as one that ran: which of
    /// its tests were red is not known whole. A run that passed, its reports naming the test, is one.
    /// </summary>
    /// <param name="came">How the run came out.</param>
    /// <param name="passed">Whether the test passed in every run of the leg.</param>
    [Theory]
    [InlineData(AgainOutcomes.Unreported, false)]
    [InlineData(FlowProofOutcomes.Stopped, false)]
    [InlineData(AgainOutcomes.Passed, true)]
    public void ARunThatCameOutNeitherPassedNorRed_IsNoPassOfATestItsReportsName_WhenEveryRunOfTheLegIsReadTogether(string came, bool passed)
    {
        var results = new FlowAffectedResults(
            [new FlowAffectedRan("native", "Cart", came, [], "items[0].verify", At) { Order = 1 }],
            [new FlowAffectedReported("native", new LegReported(["Cart.Total"])) { Order = 1 }]);

        Assert.Equal(passed, results.PassedOn("native", "Cart.Total", itself: false));
    }

    /// <summary>
    /// Whether a test passed in every run of a leg is read in work linear in what the runs kept: what a run's reports said,
    /// and the red tests it named that no unit of it holds, are read once for the run, whatever number of its units' results
    /// is read - never its units times its tests.
    /// </summary>
    [Fact]
    public void WhetherATestPassedInEveryRunOfALeg_IsReadOnceForEachRun_InWorkLinearInWhatTheRunsKept()
    {
        LinearWork.Holds(
            size =>
            {
                var results = new FlowAffectedResults(
                    [.. Enumerable.Range(0, size).Select(at => new FlowAffectedRan("native", $"U{at}", AgainOutcomes.Passed, [], "items[0].verify", At) { Order = 1 })],
                    [new FlowAffectedReported("native", new LegReported([.. Enumerable.Range(0, size).Select(at => $"U{at}.Holds")])) { Order = 1 }],
                    [new FlowAffectedUnplaced("native", [.. Enumerable.Range(0, size).Select(at => new FlowAffectedRanTest($"Gap{at}.Lost", null))]) { Order = 1 }]);

                return () => Assert.True(results.PassedOn("native", "U0.Holds", itself: false));
            },
            100,
            "reading every run of a leg together");
    }

    /// <summary>
    /// A leg run under a filter as a person wrote it keeps every test its run reported, as its line keeps them, beside its
    /// one result - in the one shape every run's reports are kept in: a test among them was selected by that filter, and
    /// came out red where its run named it so and passed otherwise; one not among them was not selected where they are every
    /// test it ran, and where they may not be, whether it was is not known, for the reason its line gives; one its run
    /// reported skipped was selected and came out skipped, never passed. A run of a unit keeps what its reports said beside
    /// its results alike, and a test of it that passed is told by its own outcome there.
    /// </summary>
    [Fact]
    public void ALegRunUnderAFilterAsWritten_KeepsTheTestsItsRunReported_WhichSayWhatTheFilterSelected()
    {
        static LedgerLine Line(LegVerdict verdict, LegRed? red, LegReported? reported)
            => Assert.Single(LedgerReport.From([new LegEntry { Leg = "native", Verdict = verdict, Red = red, Reported = reported }], 0).Lines);

        // The leg's one result under the filter, and what its run's reports said, kept beside it in its place.
        static (FlowAffectedRan Ran, FlowAffectedReported Said) Under(LedgerLine line, long order)
            => (FlowAffectedRan.UnderFilter(line, null, "items[0].verify") with { Order = order }, FlowAffectedReported.Of(line)! with { Order = order });

        static FlowAffectedResults Results(params (FlowAffectedRan Ran, FlowAffectedReported Said)[] runs)
            => new([.. runs.Select(run => run.Ran)], [.. runs.Select(run => run.Said)]);

        var whole = Under(Line(LegVerdict.Failed, new LegRed([new LegRedTest("A.1.Holds")]), new LegReported(["A.1.Holds", "A.2.Holds", "A.3.Holds"], skipped: ["A.3.Holds"])), 1);
        var results = Results(whole);

        Assert.Equal(["A.1.Holds", "A.2.Holds", "A.3.Holds"], whole.Said.Reported.Tests);
        Assert.Equal(["A.3.Holds"], whole.Said.Reported.Skipped);
        Assert.Null(whole.Said.Reported.Unknown);
        Assert.Equal((AgainOutcomes.Skipped, (string?)null, "items[0].verify"), Came(results.RanOf("native", null, "A.3.Holds", itself: false)!));
        Assert.Equal<(bool, string?)?>((true, (string?)null), results.UnderFilter("native", "A.3.Holds"));
        Assert.Equal((AgainOutcomes.Red, "items[0].verify"), (results.RanOf("native", null, "A.1.Holds", itself: false)!.Came, results.RanOf("native", null, "A.1.Holds", itself: false)!.By));
        Assert.Equal(AgainOutcomes.Passed, results.RanOf("native", "A.2", "A.2.Holds", itself: false)!.Came);
        Assert.Null(results.RanOf("native", "B.1", "B.1.Holds", itself: false));
        Assert.Equal<(bool, string?)?>((true, (string?)null), results.UnderFilter("native", "A.2.Holds"));
        Assert.Equal<(bool, string?)?>((false, (string?)null), results.UnderFilter("native", "B.1.Holds"));
        Assert.Equal<(bool, string?)?>((true, (string?)null), results.UnderFilter("native", test: null));

        var some = Under(Line(LegVerdict.Passed, null, new LegReported(["A.2.Holds"], LegReported.NoReport)), 2);
        var none = Under(Line(LegVerdict.Passed, null, new LegReported([], LegReported.NoReport)), 1);

        Assert.Empty(some.Said.Reported.Skipped);

        Assert.Equal<(bool, string?)?>((false, LegReported.NoReport), Results(some).UnderFilter("native", "B.1.Holds"));
        Assert.Equal<(bool, string?)?>((false, LegReported.NoReport), Results(none).UnderFilter("native", test: null));
        Assert.Equal<(bool, string?)?>((true, (string?)null), Results(whole, some).UnderFilter("native", "A.1.Holds"));
        Assert.Equal(AgainOutcomes.Passed, Results(whole, some).RanOf("native", null, "A.2.Holds", itself: false)!.Came);

        // What a run's reports said is read at its result's own place: a run's kept at another place says nothing of it.
        Assert.Equal<(bool, string?)?>((false, FlowAffectedResults.NoneKept), new FlowAffectedResults([whole.Ran], [whole.Said with { Order = 2 }]).UnderFilter("native", "A.2.Holds"));

        // A newer run that reported the test it skipped before tells how it came out there.
        var again = Under(Line(LegVerdict.Passed, null, new LegReported(["A.3.Holds"])), 2);

        Assert.Equal(AgainOutcomes.Passed, Results(whole, again).RanOf("native", null, "A.3.Holds", itself: false)!.Came);
        Assert.Equal(AgainOutcomes.Skipped, Results(again, whole).RanOf("native", null, "A.3.Holds", itself: false)!.Came);
        Assert.Equal(AgainOutcomes.Passed, new FlowAffectedResults([whole.Ran, new FlowAffectedRan("native", "A.3", AgainOutcomes.Passed, [], "items[0].verify", default) { Order = 2 }], [whole.Said, new FlowAffectedReported("native", new LegReported(["A.3.Holds"])) { Order = 2 }]).RanOf("native", "A.3", "A.3.Holds", itself: false)!.Came);
        Assert.Null(whole.Ran.Problem());
        Assert.Null(whole.Said.Problem());

        static (string, string?, string) Came(FlowAffectedResult result) => (result.Came, result.Verdict, result.By);
    }

    /// <summary>
    /// What the reports of a leg's run in a work item's test steps said of each test is kept once for that run, beside its
    /// results, while a result of that run is: a later visit that ran a unit again keeps the earlier run's for the unit it did
    /// not, and drops it once no result of that run is left. Held to sense: kept twice for one run, or holding no place in
    /// the record's order, is refused where it is read; and a test said skipped that is none of the tests named is refused
    /// where it is made - by code, read back from the record, or read back from a ledger's line - for every one is made by
    /// the one constructor.
    /// </summary>
    [Fact]
    public void WhatARunsReportsSaid_IsKeptWhileAResultOfThatRunIs()
    {
        static FlowAffectedRan Unit(string unit, long order) => new("native", unit, AgainOutcomes.Passed, [], "items[0].verify", default) { Order = order };
        static FlowAffectedReported Said(long order) => new("native", new LegReported(["A.1.Holds", "B.1.Holds"])) { Order = order };
        static FlowAffectedTests Visit(long order, params string[] units)
            => new("items[0]", [], "items[0].verify", default) { Item = "items[0]", Ran = [.. units.Select(unit => Unit(unit, order))], Reported = [Said(order)] };

        var first = Visit(1, "A", "B");
        var again = first.With(Visit(2, "A"), Items);
        var whole = again.With(Visit(3, "A", "B"), Items);

        Assert.Equal([1L, 2L], again.Reported.Select(said => said.Order));
        Assert.Equal([3L], whole.Reported.Select(said => said.Order));
        Assert.Equal(AgainOutcomes.Passed, again.RanOf("native", "B", "B.1.Holds", itself: false)!.Came);
        Assert.Null(first.Problem());
        Assert.Equal(
            "the entry 'items[0]' holds what the reports of leg 'native''s run in place 1 said twice",
            (first with { Reported = [Said(1), Said(1)] }).Problem());
        Assert.Equal(
            "the entry 'items[0]': what the reports of leg 'native''s run said holds no place in the record's order: 0",
            (first with { Reported = [Said(0)] }).Problem());

        // A test said skipped that is none of those named: refused as it is made, and as a record or a line holding it is read.
        const string Outside = "its reports skip 'C.1.Holds', which is none of the tests they named";

        Assert.Equal(Outside, Assert.Throws<JsonException>(() => new LegReported(["A.1.Holds"], skipped: ["C.1.Holds"])).Message);

        var record = JsonNode.Parse(JsonSerializer.Serialize(new FlowAffectedTestsFile(FlowAffectedTestsFile.CurrentSchema, "r1", At, [first]), JsonStateFile.Options))!;
        record["entries"]![0]!["reported"]![0]!["reported"]!["skipped"] = new JsonArray("C.1.Holds");

        Assert.Equal(Outside, Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<FlowAffectedTestsFile>(record.ToJsonString(), JsonStateFile.Options)).Message);

        var ledger = JsonNode.Parse(LedgerReport.From([new LegEntry { Leg = "native", Verdict = LegVerdict.Passed, Reported = new LegReported(["A.1.Holds"]) }], 0).ToJson(cancelled: false, unfinished: []))!;
        ledger["legs"]![0]!["reported"]!["skipped"] = new JsonArray("C.1.Holds");

        Assert.Equal($"{Outside}, at $.legs[0].reported", Assert.Throws<JsonException>(() => LedgerDocument.Read(ledger.ToJsonString())).Message);
    }

    /// <summary>
    /// The run's record of affected tests that holds a test said skipped that is none of those named, read by the run's
    /// store, is refused naming where in it that stands - which entry, and which leg's run of it - so a record of many
    /// entries and legs says which one does not read; and read by a reader that answers anyway, its why says the same.
    /// </summary>
    [Fact]
    public void ARecordOfAffectedTestsOneLegOfWhoseReportsSkipsATestTheyDoNotName_IsRefusedNamingTheEntryAndTheLeg()
    {
        using var directory = new TempDirectory();
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(directory.Path, directory.Path), "r1");
        var other = new FlowAffectedTests("other", [], "items[0].verify", default) { Item = "items[0]" };
        var kept = new FlowAffectedTests("items[1]", [], "items[1].verify", default)
        {
            Item = "items[1]",
            Reported = [new FlowAffectedReported("native", new LegReported(["A.1.Holds"])) { Order = 1 }, new FlowAffectedReported("wsl", new LegReported(["B.1.Holds"])) { Order = 1 }],
        };

        store.WriteAffectedTests(layout, new FlowAffectedTestsFile(FlowAffectedTestsFile.CurrentSchema, "r1", At, [other, kept]), FlowInstanceTree.Of(null));

        var lines = File.ReadAllLines(layout.AffectedTestsFile);
        var line = JsonNode.Parse(Assert.Single(lines.Skip(1)))!;
        line["put"]![1]!["reported"]![1]!["reported"]!["skipped"] = new JsonArray("C.1.Holds");
        File.WriteAllText(layout.AffectedTestsFile, $"{lines[0]}\n{line.ToJsonString(JsonStateFile.LineOptions)}\n");

        const string Said = "its reports skip 'C.1.Holds', which is none of the tests they named, at $";
        IsRefused(layout.AffectedTestsFile, $"line 2: {Said}.put[1].reported[1].reported");

        // And so is the document an earlier release kept it in.
        var document = EarlierRelease.KeepWhole(
            layout.AffectedTestsFile,
            new FlowAffectedTestsFile(FlowAffectedTestsFile.CurrentSchema, "r1", At, [other, kept]),
            whole => whole["entries"]![1]!["reported"]![1]!["reported"]!["skipped"] = new JsonArray("C.1.Holds"));
        IsRefused(document, $"{Said}.entries[1].reported[1].reported");

        void IsRefused(string file, string why)
        {
            var fresh = new OrchestrationStore(harness.FileSystem, harness.Output);

            Assert.Equal(
                $"'{file}' is {OrchestrationStore.AffectedTestsKind}, and does not read as one: {why}. Nothing was changed: a record is never guessed at.",
                Assert.Throws<HarnessException>(() => fresh.ReadAffectedTests(layout, SpeltRun.ItemsOf(null, OrchestrationKit.Spelt))).Message);
            Assert.Equal(((FlowAffectedTestsFile?)null, ((string, StoreUnread)?)(file, new StoreUnread(why, AsOne: true))), fresh.ReadAffectedTestsOrWhy(layout, SpeltRun.ItemsOf(null, OrchestrationKit.Spelt)));
        }
    }

    /// <summary>
    /// An entry's own results are refused where one says it came out in a way none is, where two are of the same unit, where
    /// one holds no place in the record's own order, and in a record of schema 1, which releases 0.6.21 to 0.7.2 wrote and which keeps
    /// none; a record of schema 2 reads them back as kept.
    /// </summary>
    [Fact]
    public void AnEntrysOwnResults_AreRefusedWhereTheyCannotBe_AndReadBackAsKept()
    {
        var entry = Item("items[0]", "a", [Chose("native", "A.1")]);

        Assert.Equal(
            "the entry 'items[0]': the result of unit 'A.1' on leg 'native' says it came out 'green', which is none of passed, red, unbuilt, unreported, stopped",
            (entry with { Ran = [Ran("native", "A.1", "green", "items[0].verify")] }).Problem());
        Assert.Equal(
            "the entry 'items[0]' holds the result of unit 'A.1' on leg 'native' twice",
            (entry with { Ran = [Ran("native", "A.1", AgainOutcomes.Passed, "items[0].verify"), Ran("native", "A.1", AgainOutcomes.Red, "items[0].verify")] }).Problem());
        Assert.Equal(
            "the entry 'items[0]': the result of unit 'A.1' on leg 'native' holds no place in the record's order: 0",
            (entry with { Ran = [Ran("native", "A.1", AgainOutcomes.Passed, "items[0].verify") with { Order = 0 }] }).Problem());

        // A leg run whole names no unit, and a red test whose proof did not end has no verdict: both read back as kept.
        var kept = entry with { Ran = [Ran("native", "A.1", AgainOutcomes.Red, "items[0].verify", ("A.1.Holds", FlowProofVerdicts.Own), ("A.1.Cut", null)), Ran("wsl", null, AgainOutcomes.Passed, "items[0].verify")] };

        Assert.Equal(
            "its schema is 1, and its entry 'items[0]' says what only a record of schema 2 says",
            new FlowAffectedTestsFile(1, "r1", At, [kept with { Item = null, Legs = null }]).Problem());

        var read = JsonSerializer.Deserialize<FlowAffectedTestsFile>(JsonSerializer.Serialize(new FlowAffectedTestsFile(FlowAffectedTestsFile.CurrentSchema, "r1", At, [kept]), JsonStateFile.Options), JsonStateFile.Options)!;

        Assert.Null(read.Problem());
        Assert.Equal(Said(kept.Ran), Said(read.Entries[0].Ran));
        Assert.Equal([1L, 1L], read.Entries[0].Ran.Select(ran => ran.Order));
    }

    /// <summary>A result of <paramref name="unit"/> on <paramref name="leg"/> as <paramref name="by"/> kept it, each of <paramref name="red"/> red.</summary>
    private static FlowAffectedRan Ran(string leg, string? unit, string came, string by, params (string Test, string? Verdict)[] red)
        => new(leg, unit, came, [.. red.Select(test => new FlowAffectedRanTest(test.Test, test.Verdict))], by, At) { Order = 1 };

    /// <summary>A test's own result as text: how it came out, its verdict and the step; none where none is kept.</summary>
    private static string Said(FlowAffectedResult? ran) => ran is { } kept ? $"{kept.Came}:{kept.Verdict}:{kept.By}" : "none";

    /// <summary>The red tests a run named that no unit of it holds as text: its leg and each with its verdict; none where it named none.</summary>
    private static string Said(FlowAffectedUnplaced? unplaced)
        => unplaced is { } kept ? $"{kept.Leg} [{string.Join(",", kept.Red.Select(red => $"{red.Test}:{red.Verdict}"))}]" : "none";

    /// <summary>
    /// The run's record of affected tests says every why it has said which tests an entry selects is not known, for the
    /// run's whole life (FlowAffectedTestsFile.UnknownsSaid): read, what its entries say now joins what it said, each once in
    /// the order first said - a record of schema 1, which says none, saying its entries' - and it is written and read back
    /// as it is; it is refused where it says none at all, one empty or spaces alone, one twice, or, of schema 1, any. A
    /// value that says a why it said is read as one whose tests are not known though no entry says it now, and one it never
    /// said is refused.
    /// </summary>
    [Fact]
    public void TheRecord_SaysEveryWhyItHasSaid_ForTheRunsWholeLife()
    {
        const string WhySaid = "the step that kept 'k' ran every test of its legs - its filterWhen read false - so which of them it needs is not known";
        var entry = new FlowAffectedTests("k", [], "verify", At) { Unfiltered = FlowAffectedTests.FilterWhenFalse };
        var file = new FlowAffectedTestsFile(FlowAffectedTestsFile.CurrentSchema, "r1", At, [entry]) { UnknownsSaid = ["earlier"] };
        var old = new FlowAffectedTestsFile(1, "r1", At, [new FlowAffectedTests("a", ["Parser.*"], "items[0].verify", At)]);

        Assert.Equal(["earlier", WhySaid], file.AsWritten(SpeltRun.ItemsOf(null, OrchestrationKit.Spelt)).UnknownsSaid);
        Assert.Equal(["earlier", WhySaid], (file with { UnknownsSaid = ["earlier", WhySaid] }).AsWritten(SpeltRun.ItemsOf(null, OrchestrationKit.Spelt)).UnknownsSaid);
        Assert.Equal([FlowAffectedTestsFile.UnknownOf(old.AsWritten(SpeltRun.ItemsOf(null, OrchestrationKit.Spelt)).Entries[0])], old.AsWritten(SpeltRun.ItemsOf(null, OrchestrationKit.Spelt)).UnknownsSaid);
        Assert.Equal(["earlier"], JsonSerializer.Deserialize<FlowAffectedTestsFile>(JsonSerializer.Serialize(file, JsonStateFile.Options), JsonStateFile.Options)!.UnknownsSaid);

        Assert.Null(file.Problem());
        Assert.Equal("it says what it keeps and not the whys it has said which tests an entry selects is not known", (file with { UnknownsSaid = null! }).Problem());
        Assert.Equal("it says it has said why which tests an entry selects is not known, and why is empty, or spaces alone", (file with { UnknownsSaid = [" "] }).Problem());
        Assert.Equal("it says twice a why it has said which tests an entry selects is not known", (file with { UnknownsSaid = ["earlier", "earlier"] }).Problem());
        Assert.Equal(
            "its schema is 1, and it says what only a record of schema 2 says: the whys it has said which tests an entry selects is not known",
            (old with { UnknownsSaid = ["earlier"] }).Problem());

        // The entry is taken out since, and the record said its why.
        var said = new FlowAffectedSaid((file with { Entries = [], UnknownsSaid = ["earlier", WhySaid] }).AsWritten(SpeltRun.ItemsOf(null, OrchestrationKit.Spelt)).UnknownsSaid);
        var value = new JsonArray(FlowAffectedTestsFile.UnknownObject(WhySaid));

        Assert.Null(FlowAffectedTestsFile.Read(value, "part.told", said, Wrote(), false, out var names, out var filters, out var unknown));
        Assert.Empty(names);
        Assert.Empty(filters);
        Assert.Equal([WhySaid], unknown);
        Assert.Equal(
            $"'part.told' yields that '{WhySaid}', which the run's record of affected tests never said: only the record says which of its units no one knows the giver of",
            FlowAffectedTestsFile.Read(value, "part.told", FlowAffectedSaid.Of([]), Wrote(), false, out _, out _, out _));
    }

    /// <summary>
    /// A change of the record may follow what it holds where each entry is right by itself and its key's only one, each key
    /// taken out holds an entry, each why is said for the first time, and the run is marked as an earlier release's once. One
    /// that takes an entry out and keeps another under its key puts it after every other.
    /// </summary>
    [Fact]
    public void AChangeOfTheRecord_IsRefusedWhereItMayNotFollowWhatItHolds()
    {
        FlowAffectedTests Entry(string key, params string[] units) => new(key, units, "verify", At);
        var held = FlowAffectedTestsFile.Begun("r1").With(new(At, [Entry("a", "A.1"), Entry("b", "B.1")], UnknownsSaid: ["why"]) { BeganSchema1 = true });

        foreach (var (change, problem) in new (FlowAffectedChange Change, string? Problem)[]
        {
            (new(At), "it makes and changes nothing"),
            (new(At, [], [], []) { BeganSchema1 = true }, "it makes and changes nothing"),
            (new(At, UnknownsSaid: [" "]), "it says it has said why which tests an entry selects is not known, and why is empty, or spaces alone"),
            (new(At, UnknownsSaid: ["other", "why"]), "it says twice a why it has said which tests an entry selects is not known"),
            (new(At, UnknownsSaid: ["other", "other"]), "it says twice a why it has said which tests an entry selects is not known"),
            (new(At, [Entry("a", " ")]), "the entry 'a' holds a unit that is empty, or spaces alone"),
            (new(At, [Entry("c"), Entry("c")]), "it holds the key 'c' twice, and a key holds one entry"),
            (new(At, Drop: [" "]), "it takes out an entry and names no key"),
            (new(At, [Entry("c")], ["a", "c"]), "it takes out the key 'c', which holds no entry"),
            (new(At, Drop: ["a", "a"]), "it takes out the key 'a' twice"),
            (new(At, [Entry("a", "A.2")], ["a"], ["other"]), null),
        })
        {
            Assert.Equal(problem, change.Problem(held));
        }

        var after = held.With(new(At, [Entry("a", "A.2")], ["a"], ["other"]));

        Assert.Equal(["b", "a"], after.Entries.Select(entry => entry.Key));
        Assert.Equal(["why", "other"], after.UnknownsSaid);
        Assert.True(after.BeganSchema1);
        Assert.Equal(["a", "b"], held.Entries.Select(entry => entry.Key));
        Assert.Equal(["why"], held.UnknownsSaid);
        Assert.Null(after.Problem());
        Assert.Equal("it holds the key 'a' twice, and a key holds one entry", (held with { Entries = [Entry("a"), Entry("a")] }).Problem());
    }

    /// <summary>
    /// A step that keeps its units puts one entry, says the whys it says, and hands the record on whole, of which what changed
    /// is told: at the same steps where it holds ten entries, each that said a why of its own, as where it holds a thousand -
    /// and what was handed on before stands as it was.
    /// </summary>
    [Fact]
    public void AnEntryKept_IsHandedOnAndTold_AtTheSameCost_HoweverManyTheRecordHolds()
    {
        static FlowAffectedTests Entry(string key, params string[] filters) => new(key, [], "verify", At) { Filters = filters, Unfiltered = FlowAffectedTests.FilterWhenFalse };
        var costs = new List<long>();

        foreach (var held in new[] { 10, 1_000 })
        {
            var entries = new FlowAffectedEntries();

            foreach (var key in Enumerable.Range(1, held).Select(n => $"k{n}"))
            {
                entries.Put(Entry(key), Items);
            }

            var said = FlowAffectedSaid.Of(entries.All);
            var before = new FlowAffectedTestsFile(FlowAffectedTestsFile.CurrentSchema, "r1", At, entries.All) { UnknownsSaid = said };
            FlowAffectedChange? change = null;
            string? problem = null;

            Assert.Equal(held, said.Count);

            costs.Add(DssHarness.Core.Work.Counted(() =>
            {
                entries.Put(Entry("k7", "A.*"), Items);
                entries.Put(Entry("new"), Items);
                Assert.True(entries.Remove("k3", Items));
                said = said.Saying([entries.At("k7")!]).Saying([entries.At("new")!]);
                change = (before with { Entries = entries.All, UnknownsSaid = said }).Since(before);
                problem = change!.Problem(before);
            }));

            Assert.Null(problem);
            Assert.Equal(["k7", "new"], change!.Put!.Select(entry => entry.Key));
            Assert.Equal(["k3"], change.Drop!);
            Assert.Equal(FlowAffectedTestsFile.UnknownsOf(Entry("new")), change.UnknownsSaid!);
            Assert.Equal((held, held, held + 1), (before.Entries.Count, before.UnknownsSaid.Count, said.Count));
            Assert.Empty(before.Entries[6].Filters);
        }

        Assert.Single(costs.Distinct());
        Assert.True(costs[0] > 0);
    }

    /// <summary>Results as text, each its leg, its unit, how it came out and each red test with its verdict.</summary>
    private static string Said(IEnumerable<FlowAffectedRan> ran)
        => string.Join(" | ", ran.Select(each => $"{each.Leg} {each.Unit ?? "-"} {each.Came} [{string.Join(",", each.Red.Select(red => $"{red.Test}:{red.Verdict}"))}]"));
}
