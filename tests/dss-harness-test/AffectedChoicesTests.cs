using System.Text.Json;
using DssHarness.Core;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Testing.Shards;
using ChangeAsked = DssHarness.Core.Testing.Affected.AffectedChange;

namespace DssHarness.Tests;

/// <summary>How many tests were chosen of how many, and the list of them, read a page at a time.</summary>
public sealed class AffectedChoicesTests
{
    /// <summary>
    /// A leg's choice counts the tests its units hold, which all run, of those its runner listed - those reached and those
    /// that run beside them alike - on its line and in its document; where the listing names no test of some unit neither is told.
    /// </summary>
    [Fact]
    public void AChoice_CountsTheTestsItsUnitsHold_OfThoseListed()
    {
        var listing = new TestListing([Unit("ShopTests", 3), Unit("RateTests", 4)]);
        var kept = AffectedTests.Kept("native", new AffectedTogether(["ShopTests"], [], null), new JestShards(), listing);
        var unnamed = AffectedTests.Kept("native", new AffectedTogether(["ShopTests"], [], null), new JestShards(), new TestListing([Unit("ShopTests", 3), Unit("RateTests", 0)]));

        Assert.Equal("the run's work items kept 1 of its 2 unit(s), holding 3 of its 7 test(s)", kept.Describe());
        Assert.Equal((3L, 7L), (kept.ChosenTests, kept.ListedTests));
        Assert.Equal("the run's work items kept 1 of its 2 unit(s)", unnamed.Describe());
        Assert.Equal((null, null), (unnamed.ChosenTests, unnamed.ListedTests));

        using var document = JsonDocument.Parse(JsonSerializer.Serialize(kept, JsonStateFile.Options));

        Assert.Equal((3, 7), (document.RootElement.GetProperty("chosenTests").GetInt32(), document.RootElement.GetProperty("listedTests").GetInt32()));
        Assert.Equivalent(kept, JsonSerializer.Deserialize<AffectedLeg>(document, JsonStateFile.Options), strict: true);
    }

    /// <summary>
    /// The list says each leg's choice, then each test by its own way from the changed member that brought it - never by its
    /// unit's - then why a unit no change reached runs; a leg run whole is one line saying why, and so is one nothing is told of.
    /// </summary>
    [Fact]
    public void TheList_SaysEachTest_TheChangedMemberThatBroughtIt_AndTheWayBetween()
    {
        var page = AffectedChoices.Read("the run", Legs());

        Assert.Equal(
            [
                "native  its changes chose 2 of its 3 unit(s), 1 of them named for it, holding 3 of its 9 test(s)",
                "native  ShopTests.APrice: Price.Of changed in 'src/Price.cs'; ShopTests.APrice calls Price.Of",
                "native  ShopTests.ATotal: Rate.Of changed in 'src/Rate.cs'; Cart.Total calls Rate.Of; ShopTests.ATotal calls Cart.Total",
                "native  PlanTests: it was named",
                "wsl  ran whole for its changes: its runner could not list its tests",
                "mac  nothing has been chosen of its tests yet",
            ],
            page.Text);

        using var second = JsonDocument.Parse(page.Part.Lines[2]);

        Assert.Equal(
            """{"leg":"native","unit":"ShopTests","test":"ShopTests.ATotal","changed":"Rate.Of changed","in":"src/Rate.cs","way":["Cart.Total calls Rate.Of","ShopTests.ATotal calls Cart.Total"]}""",
            second.RootElement.GetRawText());
        Assert.StartsWith("""{"leg":"native","said":"its changes chose""", page.Part.Lines[0], StringComparison.Ordinal);
        Assert.EndsWith(""","chosen":3,"listed":9,"whole":false}""", page.Part.Lines[0], StringComparison.Ordinal);
    }

    /// <summary>
    /// The pages, each read on from where the one before ended, are the list with nothing twice and nothing left out, the
    /// last saying there is no more; a place in a list that is no longer the same, or that no list gave, is refused.
    /// </summary>
    [Fact]
    public void ThePages_AreTheListOnce_AndAPlaceInAnotherListIsRefused()
    {
        var whole = AffectedChoices.Read("the run", Legs());
        var read = new List<string>();
        var firsts = new List<int>();
        string? from = null;
        AffectedPage page;

        do
        {
            page = AffectedChoices.Read("the run", Legs(), from, lines: 4);
            read.AddRange(page.Part.Lines);
            firsts.Add(page.Part.First);
            from = page.Part.Next;
        }
        while (page.Part.More);

        Assert.Equal(whole.Part.Lines, read);
        Assert.Equal([1, 5], firsts);
        Assert.Equal(whole.Part.Next, from);

        var after = AffectedChoices.Read("the run", Legs(), from);

        Assert.Equal((0, 7, from, false), (after.Part.Lines.Count, after.Part.First, after.Part.Next, after.Part.More));

        var changed = Assert.Throws<HarnessException>(() => AffectedChoices.Read("the run", [Legs()[1]], from));
        var other = Assert.Throws<HarnessException>(() => AffectedChoices.Read("the run", [Legs()[0] with { Leg = "other!" }, .. Legs()[1..]], from));
        var none = Assert.Throws<HarnessException>(() => AffectedChoices.Read("the run", Legs(), "next"));

        Assert.Equal((HarnessExit.Refused, HarnessExit.Refused, HarnessExit.UsageError), (changed.ExitCode, other.ExitCode, none.ExitCode));
        Assert.StartsWith($"The tests chosen for the run are not those '{from}' was read of: ", changed.Message, StringComparison.Ordinal);
    }

    /// <summary>A page takes a step for each line up to its end, and none for what follows it.</summary>
    [Fact]
    public void APage_CostsTheLinesUpToItsEnd()
    {
        var legs = Legs();

        Assert.Equal(
            (2, 6),
            (Work.Counted(() => _ = AffectedChoices.Read("the run", legs, lines: 2)), Work.Counted(() => _ = AffectedChoices.Read("the run", legs))));
    }

    /// <summary>
    /// What chose the tests is read from the first of its places that is there; without it each test is told by its unit's
    /// way, one that is there and cannot be read saying so. A unit the run's work items kept says whose choice it was.
    /// </summary>
    [Fact]
    public void WhatChoseThem_IsReadWhereItIsKept_AndAUnitKeptSaysWhoseChoiceItWas()
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var (own, run) = (temp.Combine("own.json"), temp.Combine("run.json"));
        var native = Legs()[0];

        Assert.Equal((null, null), AffectedChoices.AskIn(files, own, run));
        Assert.Equal("native  t:total: Price.Of changed; ShopTests.APrice calls Price.Of", AffectedChoices.Read("the run", [native with { Ask = null }]).Text[2]);

        JsonStateFile.Write(files, run, native.Ask!, TestContext.Current.CancellationToken);
        Assert.Equivalent(native.Ask, AffectedChoices.AskIn(files, own, run).Ask, strict: true);

        File.WriteAllText(own, "{");
        var (none, why) = AffectedChoices.AskIn(files, own, run);

        Assert.Null(none);
        Assert.StartsWith($"'{own}': ", why, StringComparison.Ordinal);
        Assert.EndsWith($"; what chose them could not be read, so each is told by the way to its unit: {why}", AffectedChoices.Read("the run", [native with { Ask = null, AskUnread = why }]).Text[0], StringComparison.Ordinal);

        var kept = new AffectedChoice("native", new AffectedLeg("native", 2, [new AffectedUnit("A", AffectedSources.Kept, [], [], []), new AffectedUnit("B", AffectedSources.Kept, [], [], [])], [], false) { ByItems = true }, null)
        {
            KeptBy = new Dictionary<string, IReadOnlyList<string>> { ["A"] = ["work item 'one'", "work item 'two'"] },
        };

        Assert.Equal(["native  A: work item 'one' and work item 'two' kept it", "native  B: a work item of the run kept it"], AffectedChoices.Read("the run", [kept]).Text.Skip(1));
    }

    private static AffectedChoice[] Legs()
    {
        AffectedStep[] price = [new("m:price", "Price.Of", "changed"), new("t:price", "ShopTests.APrice", "calls Price.Of")];
        AffectedStep[] total = [new("m:rate", "Rate.Of", "changed"), new("m:total", "Cart.Total", "calls Rate.Of"), new("t:total", "ShopTests.ATotal", "calls Cart.Total")];
        var ofPrice = new ChangeAsked("src/Price.cs") { Id = "m:price" };
        var ofRate = new ChangeAsked("src/Rate.cs") { Id = "m:rate" };
        var ask = new AffectedAsk("item", "what changed", [], AffectedAnswer.None with
        {
            Tests =
            [
                new AffectedReach(new AffectedTest("t:price", "ShopTests.APrice", "tests/ShopTests.cs", 1, 1, ["xunit"]) { Name = "APrice" }, [ofPrice], price),
                new AffectedReach(new AffectedTest("t:total", "ShopTests.ATotal", "tests/ShopTests.cs", 2, 2, ["xunit"]) { Name = "ATotal" }, [ofPrice, ofRate], total),
            ],
        });
        var native = new AffectedLeg(
            "native",
            3,
            [
                new AffectedUnit("ShopTests", AffectedSources.Changes, ["t:price", "t:total"], [ofPrice with { Id = null }], price) { Holds = 2 },
                new AffectedUnit("PlanTests", AffectedSources.Named, [], [], []) { Holds = 1 },
            ],
            [],
            false)
        { ListedTests = 9 };
        var wsl = new AffectedLeg("wsl", 0, [], [], true) { WholeBecause = "its runner could not list its tests" };

        return [new("native", native, ask), new("wsl", wsl, ask), new("mac", null, ask, "nothing has been chosen of its tests yet")];
    }

    private static TestUnit Unit(string name, int tests)
        => new(name, [.. Enumerable.Range(1, tests).Select(test => new ListedTest($"{name}.{test}", $"{test}"))]);
}
