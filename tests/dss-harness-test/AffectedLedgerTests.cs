using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Execution;
using DssHarness.Core.Testing.Affected;
using ChangeAsked = DssHarness.Core.Testing.Affected.AffectedChange;

namespace DssHarness.Tests;

/// <summary>
/// What a work item's changes chose of a leg's tests, in its records: the leg's line and the line said as it ends, the
/// document, and what reads it back - as the machine that placed the leg reads its host's. A leg given no ask has none.
/// </summary>
public sealed class AffectedLedgerTests
{
    private static readonly AffectedLeg Chosen = new(
        "linux",
        10,
        [
            new AffectedUnit("Shop.CartTests", AffectedSources.Changes, ["csharp:Shop.CartTests.Adds()"], [new ChangeAsked("src/Cart.cs") { Id = "csharp:Cart.Add()" }], [new AffectedStep("csharp:Cart.Add()", "Add", "changed")]),
            new AffectedUnit("Shop.BoxTests", AffectedSources.Changes, [], [new ChangeAsked("src/Box.cs")], []),
            new AffectedUnit("Shop.SlowTests", AffectedSources.Named, [], [], []),
        ],
        [new AffectedDoubt("untold", "src/Box.cs", "a side of it could not be read")],
        false)
    {
        Elsewhere = ["javascript:web/a.test.js.'adds'"],
        Unlisted = ["Shop.Gone"],
    };

    private static readonly AffectedLeg Whole = new("linux", 0, [], [new AffectedDoubt(AffectedDoubtKinds.NoGraph, string.Empty, "the run graphs no codebase") { Unbounded = true }], true)
    {
        WholeBecause = "noGraph: the run graphs no codebase",
    };

    private static readonly JsonSerializerOptions Plain = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// The leg's line says how many of its units its changes chose - those named for the item among them, each name its
    /// runner lists nothing for, and those of which that is not known - and so does the line said as it ends; a leg left
    /// whole says why.
    /// </summary>
    [Fact]
    public void TheLegsLine_SaysWhatItsChangesChose_AndSoDoesTheLineSaidAsItEnds()
    {
        const string Said = "its changes chose 3 of its 10 unit(s), 1 of them named for it; it lists no unit and no test named 'Shop.Gone', named for it, and a name is taken only as its listing names it";
        var untold = Chosen with { Unlisted = [], Untold = [new("Shop.SlowTests", "the runner's filter is not read here"), new("Shop.Gone", "the runner's filter is not read here")] };

        Assert.Contains(Report(Entry(Chosen)).Render(), row => row.EndsWith(Said, StringComparison.Ordinal));
        Assert.Equal($"linux: passed ({Said})", Assert.Single(new LegFinished("test", Entry(Chosen)).TextForms()).Text);
        Assert.Equal(
            "linux: passed (ran whole for its changes: noGraph: the run graphs no codebase)",
            Assert.Single(new LegFinished("test", Entry(Whole)).TextForms()).Text);
        Assert.Equal(
            "linux: passed (its changes chose 3 of its 10 unit(s), 1 of them named for it; whether its runner lists anything for 'Shop.SlowTests', 'Shop.Gone', "
                + "named for it, is not known: the runner's filter is not read here)",
            Assert.Single(new LegFinished("test", Entry(untold)).TextForms()).Text);
    }

    /// <summary>
    /// What a leg's changes chose is kept for its line as it is chosen: a line made for it however its work ended - from an
    /// exception its runner threw after the choice - says it; one that says a choice of its own keeps that.
    /// </summary>
    [Fact]
    public void AChoiceKeptAsItIsChosen_GoesOnTheLegsLine_HoweverThatLineIsMade()
    {
        var factory = new HarnessFactory();
        var ledger = new LegLedger(factory.Output, "test");

        var mac = Whole with { Leg = "mac" };

        ledger.Chose("linux", Chosen);
        ledger.Chose("mac", Chosen with { Leg = "mac" });
        ledger.Record(Entry(Chosen) with { Affected = null, Verdict = LegVerdict.Failed, Detail = "its runner threw" });
        ledger.Record(Entry(mac) with { Leg = "mac" });

        var entries = ledger.Build(durationWarningFactor: 0).ToJson(cancelled: false, unfinished: []);
        var legs = LedgerDocument.Read(entries)!.Legs!.Select(leg => leg.Entry(said => said)).ToList();

        Assert.Equal(["linux", "mac"], legs.Select(leg => leg.Leg));
        Assert.Equivalent(Chosen, legs[0].Affected, strict: true);
        Assert.Equivalent(mac, legs[1].Affected, strict: true);
        Assert.Contains(
            "test: linux: failed (its runner threw; its changes chose 3 of its 10 unit(s), 1 of them named for it; it lists no unit and no test named 'Shop.Gone', named for it, and a name is taken only as its listing names it)",
            factory.StandardOutput.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A ledger line whose choice of tests cannot be - read from another machine's ledger - is read as a leg the harness
    /// failed, saying what and what the line said, with no choice of its own: never shown as a choice that ran, never a
    /// skip and never a pass, whatever verdict it gave.
    /// </summary>
    [Fact]
    public void ALineWhoseChoiceCannotBe_IsPoisoned_SayingWhat()
    {
        var twice = Chosen with { Units = [Chosen.Units[0], Chosen.Units[0]] };
        var leg = LedgerDocument.Read(Report(Entry(twice) with { Detail = "ran 4 test(s)" }).ToJson(cancelled: false, unfinished: []))!.Legs!.Single().Entry(said => said.ToUpperInvariant());

        Assert.Equal(
            (LegVerdict.Poisoned, "its line says a choice of its tests that cannot be (LEG 'LINUX' CHOOSES THE UNIT 'SHOP.CARTTESTS' TWICE), so its verdict stands on nothing; it said: RAN 4 TEST(S)", (AffectedLeg?)null),
            (leg.Verdict, leg.Detail, leg.Affected));
    }

    /// <summary>
    /// The document holds the choice whole under the leg, each text of it as this machine shows a text; read back it gives
    /// the choice it was written from, each text read as any another machine wrote is.
    /// </summary>
    [Fact]
    public void TheDocument_HoldsTheChoiceWhole_AndIsReadBackWithIt()
    {
        var document = Report(Entry(Whole)).ToJson(cancelled: false, unfinished: [], shown: text => text.Replace("graphs", "has", StringComparison.Ordinal));

        using (var json = JsonDocument.Parse(document))
        {
            Assert.Equal(
                """{"leg":"linux","listed":0,"units":[],"doubts":[{"kind":"noGraph","path":"","why":"the run has no codebase","unbounded":true}],"whole":true,"wholeBecause":"noGraph: the run has no codebase","elsewhere":[],"unbuilt":[],"unlisted":[],"untold":[],"again":false,"absent":[],"off":[],"gone":[],"namedUnits":[],"filters":[]}""",
                JsonSerializer.Serialize(json.RootElement.GetProperty("legs")[0].GetProperty("affected"), Plain));
        }

        var read = LedgerDocument.Read(Report(Entry(Chosen)).ToJson(cancelled: false, unfinished: []))!.Legs!.Single();
        var unbuilt = Chosen with { Unbuilt = ["csharp:Shapes.GeometryTests.Describes()"] };

        Assert.Equivalent(Chosen, read.Entry(text => text).Affected, strict: true);
        Assert.Equivalent(unbuilt, LedgerDocument.Read(Report(Entry(unbuilt)).ToJson(cancelled: false, unfinished: []))!.Legs!.Single().Entry(text => text).Affected, strict: true);
        Assert.Equal(["SAID"], read.Entry(_ => "SAID").Affected!.Doubts.Select(doubt => doubt.Why));
        Assert.Equal("SAID", LedgerDocument.Read(document)!.Legs!.Single().Entry(_ => "SAID").Affected!.WholeBecause);
    }

    /// <summary>
    /// A line that says nothing of the members no release wrote - the tests only what is not seen builds, the filters a leg
    /// ran under and the units it left off - is read with each as none, never refused as one
    /// that left out a member every writer wrote.
    /// </summary>
    [Fact]
    public void ALineSayingNothingOfTheMembersNoReleaseWrote_IsReadWithEachAsNone()
    {
        var document = JsonNode.Parse(Report(Entry(Chosen)).ToJson(cancelled: false, unfinished: []))!;
        var affected = document["legs"]![0]!["affected"]!.AsObject();

        foreach (var member in new[] { "unbuilt", "filters", "off" })
        {
            Assert.True(affected.Remove(member), $"the writer wrote '{member}'");
        }

        Assert.Equivalent(Chosen, LedgerDocument.Read(document.ToJsonString())!.Legs!.Single().Entry(text => text).Affected, strict: true);
    }

    /// <summary>A leg given no work item's ask says nothing of one: not on its line, not in the document.</summary>
    [Fact]
    public void ALegGivenNoAsk_SaysNothingOfOne()
    {
        var entry = Entry(Chosen) with { Affected = null };

        using var json = JsonDocument.Parse(Report(entry).ToJson(cancelled: false, unfinished: []));

        Assert.False(json.RootElement.GetProperty("legs")[0].TryGetProperty("affected", out _));
        Assert.Equal("linux: passed", Assert.Single(new LegFinished("test", entry).TextForms()).Text);
        Assert.Null(LedgerDocument.Read(Report(entry).ToJson(cancelled: false, unfinished: []))!.Legs!.Single().Entry(text => text).Affected);
    }

    private static LegEntry Entry(AffectedLeg affected) => new()
    {
        Leg = "linux",
        Verdict = LegVerdict.Passed,
        Detail = string.Empty,
        Duration = TimeSpan.FromSeconds(70),
        Affected = affected,
    };

    private static LedgerReport Report(LegEntry entry) => LedgerReport.From([entry], durationWarningFactor: 0);
}
