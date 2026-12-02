using System.Text.Json;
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
            new AffectedUnit("Shop.BoxTests", AffectedSources.Doubt, [], [new ChangeAsked("src/Box.cs")], []),
            new AffectedUnit("Shop.SlowTests", AffectedSources.Named, [], [], []),
        ],
        [new AffectedDoubt("untold", "src/Box.cs", "a side of it could not be read") { Projects = ["msbuild:src/Shop/Shop.csproj"], Tests = ["csharp:Shop.BoxTests.Fills()"] }],
        false,
        ["csharp:Program.Main(string[])"],
        ["Shop.SlowTests"])
    {
        Elsewhere = ["javascript:web/a.test.js.'adds'"],
        Unlisted = ["Shop.Gone"],
    };

    private static readonly AffectedLeg Whole = new("linux", 0, [], [new AffectedDoubt(AffectedDoubtKinds.NoGraph, string.Empty, "the run graphs no codebase") { Unbounded = true }], true, [], [])
    {
        WholeBecause = "noGraph: the run graphs no codebase",
    };

    private static readonly JsonSerializerOptions Plain = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// The leg's line says how many of its units its changes chose - those named for the item among them, those its settings
    /// leave out, each name its runner lists nothing for - and so does the line said as it ends; a leg left whole says why.
    /// </summary>
    [Fact]
    public void TheLegsLine_SaysWhatItsChangesChose_AndSoDoesTheLineSaidAsItEnds()
    {
        const string Said = "its changes chose 2 of its 10 unit(s), 1 of them named for it, 1 unit(s) its settings leave out; its runner lists nothing for 'Shop.Gone', named for it";

        Assert.Contains(Report(Entry(Chosen)).Render(), row => row.EndsWith(Said, StringComparison.Ordinal));
        Assert.Equal($"linux: passed ({Said})", Assert.Single(new LegFinished("test", Entry(Chosen)).TextForms()).Text);
        Assert.Equal(
            "linux: passed (ran whole for its changes: noGraph: the run graphs no codebase)",
            Assert.Single(new LegFinished("test", Entry(Whole)).TextForms()).Text);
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
                """{"leg":"linux","listed":0,"units":[],"doubts":[{"kind":"noGraph","path":"","why":"the run has no codebase","projects":[],"tests":[],"unbounded":true}],"whole":true,"programs":[],"excluded":[],"wholeBecause":"noGraph: the run has no codebase","elsewhere":[],"unlisted":[]}""",
                JsonSerializer.Serialize(json.RootElement.GetProperty("legs")[0].GetProperty("affected"), Plain));
        }

        var read = LedgerDocument.Read(Report(Entry(Chosen)).ToJson(cancelled: false, unfinished: []))!.Legs!.Single();

        Assert.Equivalent(Chosen, read.Entry(text => text).Affected, strict: true);
        Assert.Equal(["SAID"], read.Entry(_ => "SAID").Affected!.Doubts.Select(doubt => doubt.Why));
        Assert.Equal("SAID", LedgerDocument.Read(document)!.Legs!.Single().Entry(_ => "SAID").Affected!.WholeBecause);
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
