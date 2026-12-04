using System.Text.Json;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Affected;
using ChangeAsked = DssHarness.Core.Testing.Affected.AffectedChange;

namespace DssHarness.Tests;

/// <summary>
/// The run's record of affected tests as schema 2 keeps it, and as a step that runs the run's work items together reads it
/// leg by leg: a leg any item ran whole runs whole - the union of a whole leg with anything is the whole leg - and so does
/// one an item owes a choice on and holds none for; what a later visit of an item chose joins what an earlier one did,
/// never smaller; and a record release 0.7.2 wrote, names alone, reads as it is.
/// </summary>
public sealed class FlowAffectedRecordTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    private static AffectedLeg Whole(string leg, string why) => new(leg, 3, [], [], Whole: true, []) { WholeBecause = why };

    private static AffectedLeg Chose(string leg, params string[] units)
        => new(leg, 3, [.. units.Select(unit => new AffectedUnit(unit, AffectedSources.Changes, [], [], []))], [], Whole: false, []);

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

        var named = owed.Naming([new AffectedNamed("CheckTests", AffectedNamers.Check), new AffectedNamed("PlanTests", AffectedNamers.Check)], "items[0].fix#1.route", At.AddMinutes(1));

        Assert.Equal([new AffectedNamed("PlanTests", AffectedNamers.Plan), new AffectedNamed("CheckTests", AffectedNamers.Check)], named.Named);
        // Owed on every leg still: a check chooses no leg's units.
        Assert.NotNull(named.Legs);
        Assert.Empty(named.Legs);
        Assert.Equal([untested], named.Untested);
        Assert.Equal(["PlanTests"], named.Nowhere);
        Assert.Equal(("items[0].fix#1.route", At.AddMinutes(1)), (named.By, named.At));
        Assert.Equal(
            "work item 'a' (items[0]) kept no choice of units on it, so what it needs there is not known",
            FlowAffectedTestsFile.Together([named]).Of("native").WholeBecause);
        Assert.Equal(["PlanTests", "CheckTests"], FlowAffectedTestsFile.UnitsOf([named]));
    }

    /// <summary>
    /// An entry reads as one text for a review of its item and the self-audit: the units named for the item and by whom,
    /// what each leg chose or why it ran whole, each doubt that added tests, each change that reaches no test with what it
    /// reached, and what ran nowhere; an item whose changes reach nothing says no leg owes it a choice, one that chose on no
    /// leg yet says so, and a step's names under a key read as the names every leg is given.
    /// </summary>
    [Fact]
    public void AnEntry_ReadsAsOneTextOfWhatEachLegChose_ItsDoubts_AndItsChangesThatReachNoTest()
    {
        var doubt = new AffectedDoubt(AffectedDoubtKinds.Match, "src/a.cs", "no unit holds it") { Tests = ["csharp:A.T()"] };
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
                + "leg 'wsl': its changes chose 1 of its 3 unit(s); leg 'wsl' runs more for a doubt, match at 'src/a.cs': no unit holds it; "
                + "docs/a.md (md:docs/a.md#Use) reaches no test: it reached Use, b.md; named for it and run nowhere: CheckTests",
            entry.Told());
        Assert.Equal("work item 'b' (items[1]): no leg owes it a choice: its changes reach no test and leave none in doubt", Item("items[1]", "b", null).Told());
        Assert.Equal(
            "work item 'items[2]': no leg's choice is kept yet, so what it needs on each is not known and each runs whole at the gate",
            Item("items[2]", null, []).Told());
        Assert.Equal("'kept': given every leg: Named.1, Named.2", new FlowAffectedTests("kept", ["Named.1", "Named.2"], "named", At).Told());
        Assert.Equal("'none': nothing kept", new FlowAffectedTests("none", [], "named", At).Told());
    }

    /// <summary>
    /// A leg one work item ran whole runs whole where the items run together, though another item and a step's names give
    /// it units, saying which item and why; a leg every item chose on runs every unit any kept on it, each once, the names
    /// every leg is given among them; and a leg an item owes a choice on and holds none for runs whole, saying so of each
    /// such item. run.affectedTests reads the names alone: a whole leg adds nothing to it.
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

        Assert.Equal("work item 'a' (items[0]) ran it whole: the run graphs no codebase", native.WholeBecause);
        Assert.True(native.Whole);
        Assert.Empty(native.Units);
        Assert.Null(wsl.WholeBecause);
        Assert.Equal(["A.1", "B.2", "Named.1"], wsl.Units);
        Assert.Equal(
            "work item 'a' (items[0]) kept no choice of units on it, so what it needs there is not known; "
                + "work item 'b' (items[1]) kept no choice of units on it, so what it needs there is not known",
            arm.WholeBecause);
        Assert.False(together.HoldsNothing);
        Assert.Equal(["A.1", "B.1", "B.2", "Named.1"], FlowAffectedTestsFile.UnitsOf(entries));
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

        var joined = earlier.With(later);
        var legs = joined.Legs!;

        Assert.Equal(["native", "wsl", "arm"], legs.Select(leg => leg.Leg));
        Assert.Equal((true, "later why"), (legs[0].Whole, legs[0].WholeBecause));
        Assert.Equal((true, "first why"), (legs[1].Whole, legs[1].WholeBecause));
        Assert.Equal(["W.1"], legs[1].Units.Select(unit => unit.Name));
        Assert.Equal(["R.1"], legs[2].Names);
        Assert.Equal(["N.1", "N.2"], joined.Named.Select(named => named.Unit));
        Assert.Equal(("a", "items[0].again"), (joined.Name, joined.By));

        var chosen = Item("items[0]", "a", [Chose("native", "A.1")]).With(Item("items[0]", "a", [Chose("native", "A.2", "A.1")]));

        Assert.Equal(["A.2", "A.1"], chosen.Legs!.Single().Names);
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

        Assert.Null(owed.With(none).Legs);
        Assert.True(FlowAffectedTestsFile.Together([owed.With(none)]).HoldsNothing);
        Assert.Equal(["native"], Item("items[0]", "a", [Chose("native", "A.1")]).With(none).Legs!.Select(leg => leg.Leg));
        Assert.Empty(none.With(owed).Legs!);
        Assert.False(FlowAffectedTestsFile.Together([owed]).HoldsNothing);
        Assert.Equal(
            "work item 'items[0]' kept no choice of units on it, so what it needs there is not known",
            FlowAffectedTestsFile.Together([owed]).Of("native").WholeBecause);
    }

    /// <summary>
    /// A record release 0.7.2 wrote - schema 1, names alone - reads as it is, its names given to every leg; one that says
    /// schema 1 and holds what only schema 2 says, and one of a schema this build does not know, are refused; and a record
    /// of schema 2 reads back as it was kept, each leg's choice with it.
    /// </summary>
    [Fact]
    public void ARecordOfRelease072_ReadsAsItIs_AndOneOfSchema2ReadsBackAsKept()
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

        Assert.Null(file.Problem());
        Assert.Equal(["X", "Y"], FlowAffectedTestsFile.UnitsOf(file.Entries));
        Assert.Equal(["X", "Y"], FlowAffectedTestsFile.Together(file.Entries).Of("native").Units);
        Assert.Equal(
            "its schema is 1, and its entry 'a' says what only a record of schema 2 says",
            (file with { Entries = [file.Entries[0] with { Item = "items[0]" }] }).Problem());
        Assert.Equal("its schema is 3, and this build reads 1 and 2", (file with { Schema = 3 }).Problem());

        var kept = new FlowAffectedTestsFile(FlowAffectedTestsFile.CurrentSchema, "r1", At, [Item("items[0]", "a", [Whole("native", "why"), Chose("wsl", "A.1")])]);
        var read = JsonSerializer.Deserialize<FlowAffectedTestsFile>(JsonSerializer.Serialize(kept, JsonStateFile.Options), JsonStateFile.Options)!;

        Assert.Null(read.Problem());
        Assert.Equal("work item 'a' (items[0]) ran it whole: why", FlowAffectedTestsFile.Together(read.Entries).Of("native").WholeBecause);
        Assert.Equal(["A.1"], FlowAffectedTestsFile.Together(read.Entries).Of("wsl").Units);
    }

    /// <summary>
    /// How each unit a work item's test steps ran came out is kept by leg and unit, the newest step's kept: a later visit's
    /// result of a unit replaces an earlier one's, and one it did not run stays. A test reads red, with its verdict, where
    /// its run named it red; passed where its run read its reports whole and named others; and the leg itself as every
    /// result the newest step that ran it kept says - passed only where each passed.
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

        var joined = earlier.With(later);

        Assert.Equal(
            [("native", (string?)"B.1", "items[0].verify"), ("native", "A.1", "items[0].reverify"), ("wsl", null, "items[0].reverify")],
            joined.Ran.Select(ran => (ran.Leg, ran.Unit, ran.By)));
        Assert.Equal("passed::items[0].reverify", Said(joined.RanOf("native", "A.1", "A.1.Holds", itself: false)));
        Assert.Equal("passed::items[0].verify", Said(joined.RanOf("native", "B.1", "B.1.Holds", itself: false)));
        Assert.Equal("red:before:items[0].reverify", Said(joined.RanOf("wsl", "W", "W.Holds", itself: false)));
        Assert.Equal("passed::items[0].reverify", Said(joined.RanOf("wsl", "W", "W.Other", itself: false)));
        Assert.Equal("none", Said(joined.RanOf("native", "C.1", "C.1.Holds", itself: false)));
        Assert.Equal("passed::items[0].reverify", Said(joined.RanOf("native", null, "native", itself: true)));
        Assert.Equal("red::items[0].reverify", Said(joined.RanOf("wsl", null, "wsl", itself: true)));
        Assert.Equal("red::items[0].verify", Said(earlier.RanOf("native", null, "native", itself: true)));
        Assert.Equal("none", Said(joined.RanOf("other", null, "other", itself: true)));
    }

    /// <summary>
    /// A leg's line says how each unit it ran came out: a unit holding a test its run named red is red, each red test with
    /// what the step's proof made of it - none where the proof did not end - and a unit beside it passed; a leg red at its
    /// build leaves each unit not built, and one whose reports were not read whole leaves each unreported, the leg itself
    /// its one red test; a leg run whole is one result; a leg that ended otherwise, stopped; and a leg that chose nothing,
    /// none.
    /// </summary>
    [Fact]
    public void ALegsLine_SaysHowEachUnitItRanCameOut_EachRedTestWithWhatTheProofMadeOfIt()
    {
        static LedgerLine Line(LegVerdict verdict, AffectedLeg? chose, LegRed? red)
            => Assert.Single(LedgerReport.From([new LegEntry { Leg = "native", Verdict = verdict, Affected = chose, Red = red }], 0).Lines);

        static FlowProofTest Proved(string test, string verdict) => new(test, null, verdict, null, "why", new FlowProofRuns(AgainOutcomes.Red, null, null, null));

        var proof = new FlowProof(FlowProof.CurrentSchema, "items[0].verify", 1, "items[0]", [new FlowProofLeg("native", [Proved("A.1.Holds", FlowProofVerdicts.Own), Proved("native", FlowProofVerdicts.Before)], null)]) { Ended = true };
        var named = new LegRed([new LegRedTest("A.1.Holds", "A.1")]);

        Assert.Equal("native A.1 red [A.1.Holds:own] | native B.1 passed []", Said(FlowAffectedRan.Of(Line(LegVerdict.Failed, Chose("native", "A.1", "B.1"), named), proof, "items[0].verify")));
        Assert.Equal("native A.1 red [A.1.Holds:]", Said(FlowAffectedRan.Of(Line(LegVerdict.Failed, Chose("native", "A.1"), named), proof with { Ended = false }, "items[0].verify")));
        Assert.Equal("native A.1 unbuilt [native:before]", Said(FlowAffectedRan.Of(Line(LegVerdict.Failed, Chose("native", "A.1"), red: null), proof, "items[0].verify")));
        Assert.Equal((FlowProofOutcomes.Unbuilt, (string?)null), Assert.Single(FlowAffectedRan.Of(Line(LegVerdict.Failed, Chose("native", "A.1"), red: null), proof, "items[0].verify")).Of("A.1.Holds"));
        Assert.Equal("native A.1 unreported [native:before]", Said(FlowAffectedRan.Of(Line(LegVerdict.Failed, Chose("native", "A.1"), named with { Unknown = "a report could not be read" }), proof, "items[0].verify")));
        Assert.Equal("native - passed []", Said(FlowAffectedRan.Of(Line(LegVerdict.Passed, Whole("native", "why"), red: null), proof, "items[0].verify")));
        Assert.Equal("native A.1 stopped []", Said(FlowAffectedRan.Of(Line(LegVerdict.Unwitnessed, Chose("native", "A.1"), red: null), proof, "items[0].verify")));
        Assert.Empty(FlowAffectedRan.Of(Line(LegVerdict.Passed, chose: null, red: null), proof, "items[0].verify"));
    }

    /// <summary>
    /// An entry's own results are refused where one says it came out in a way none is, where two are of the same unit, and
    /// in a record of schema 1, which release 0.7.2 wrote and which keeps none; a record of schema 2 reads them back as kept.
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

        // A leg run whole names no unit, and a red test whose proof did not end has no verdict: both read back as kept.
        var kept = entry with { Ran = [Ran("native", "A.1", AgainOutcomes.Red, "items[0].verify", ("A.1.Holds", FlowProofVerdicts.Own), ("A.1.Cut", null)), Ran("wsl", null, AgainOutcomes.Passed, "items[0].verify")] };

        Assert.Equal(
            "its schema is 1, and its entry 'items[0]' says what only a record of schema 2 says",
            new FlowAffectedTestsFile(1, "r1", At, [kept with { Item = null, Legs = null }]).Problem());

        var read = JsonSerializer.Deserialize<FlowAffectedTestsFile>(JsonSerializer.Serialize(new FlowAffectedTestsFile(FlowAffectedTestsFile.CurrentSchema, "r1", At, [kept]), JsonStateFile.Options), JsonStateFile.Options)!;

        Assert.Null(read.Problem());
        Assert.Equal(Said(kept.Ran), Said(read.Entries[0].Ran));
    }

    /// <summary>A result of <paramref name="unit"/> on <paramref name="leg"/> as <paramref name="by"/> kept it, each of <paramref name="red"/> red.</summary>
    private static FlowAffectedRan Ran(string leg, string? unit, string came, string by, params (string Test, string? Verdict)[] red)
        => new(leg, unit, came, [.. red.Select(test => new FlowAffectedRanTest(test.Test, test.Verdict))], by, At);

    /// <summary>A test's own result as text: how it came out, its verdict and the step; none where none is kept.</summary>
    private static string Said((string Came, string? Verdict, string By)? ran) => ran is { } kept ? $"{kept.Came}:{kept.Verdict}:{kept.By}" : "none";

    /// <summary>Results as text, each its leg, its unit, how it came out and each red test with its verdict.</summary>
    private static string Said(IEnumerable<FlowAffectedRan> ran)
        => string.Join(" | ", ran.Select(each => $"{each.Leg} {each.Unit ?? "-"} {each.Came} [{string.Join(",", each.Red.Select(red => $"{red.Test}:{red.Verdict}"))}]"));
}
