using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Testing.Affected;
using ChangeAsked = DssHarness.Core.Testing.Affected.AffectedChange;

namespace DssHarness.Tests;

/// <summary><c>read-run-state --raw affected</c>: the tests each leg chose, read a page at a time.</summary>
public sealed partial class RunStatesTests
{
    /// <summary>
    /// A leg that ended is told by its line, a host's among them, one that runs by what it keeps here, each with the run's ask
    /// or its own; one that has not chosen, or whose record does not read, says so and leaves the rest told. The pages go on
    /// from each other, in JSON and as lines alike.
    /// </summary>
    [Fact]
    public async Task TheTestsEachLegChose_AreRead_APageAtATime_WhereverItRan()
    {
        using var kept = new Kept();

        kept.Log.Placed([new("arm", true) { Host = "ssh pi" }, new("native", false), new("tree", false), new("torn", false), new("later", false)]);
        kept.Log.Ended(new LegEntry { Leg = "arm", Verdict = LegVerdict.Passed, Affected = Chose("arm") });
        Keep("affected-ask.json", Asked("Price.Of"));
        Keep("tree-affected-ask.json", Asked("Rate.Of"));
        Keep("native/affected.json", Chose("native"));
        Keep("tree/affected.json", Chose("tree"));
        var torn = kept.Write("torn/affected.json", "{");

        var request = new RunStateRequest(kept.Tree, Run.Value) { Raw = RunStateService.RawAffected };
        var all = await kept.Service.ReadAsync(request, Token);

        Assert.Equal(
            [
                "arm  its changes chose 1 of its 2 unit(s), holding 2 of its 5 test(s)",
                "arm  ShopTests.APrice: Price.Of changed in 'src/Shop.cs'; ShopTests.APrice calls Price.Of",
                "native  its changes chose 1 of its 2 unit(s), holding 2 of its 5 test(s)",
                "native  ShopTests.APrice: Price.Of changed in 'src/Shop.cs'; ShopTests.APrice calls Price.Of",
                "tree  its changes chose 1 of its 2 unit(s), holding 2 of its 5 test(s)",
                "tree  ShopTests.APrice: Rate.Of changed in 'src/Shop.cs'; ShopTests.APrice calls Rate.Of",
            ],
            all.Data.Take(6));
        Assert.StartsWith($"torn  its choice, '{torn}', could not be read: ", all.Data[6], StringComparison.Ordinal);
        Assert.Equal("later  nothing has been chosen of its tests yet", all.Data[7]);
        Assert.StartsWith($"8 line(s) of what run '{Run.Value}' chose, from line 1: read on with --from ", all.Message, StringComparison.Ordinal);

        var first = await RawAsync(request with { Legs = ["tree", "native"], Lines = 3, Json = true });
        var then = await RawAsync(request with { Legs = ["tree", "native"], From = first["next"]!.GetValue<string>(), Json = true });

        Assert.Equal((true, 4, false), (first["more"]!.GetValue<bool>(), then["first"]!.GetValue<int>(), then["more"]!.GetValue<bool>()));
        Assert.Equal("Rate.Of changed", Assert.Single(then["lines"]!.AsArray())!["changed"]!.GetValue<string>());

        async Task<JsonObject> RawAsync(RunStateRequest asked)
            => JsonNode.Parse(Assert.Single((await kept.Service.ReadAsync(asked, Token)).Data))!["raw"]!.AsObject();

        void Keep<T>(string file, T record) => kept.Write(file, JsonSerializer.Serialize(record, JsonStateFile.Options));
    }

    /// <summary>A leg the run tells nothing of is refused, and so is asking a host, whose legs' choices are told here.</summary>
    [Fact]
    public async Task WhatNoLegOfTheRunCanTell_IsRefused()
    {
        using var kept = new Kept();

        kept.Log.Placed([new("native", false)]);

        foreach (var (asked, why) in new (RunStateRequest, string)[]
        {
            (new(kept.Tree, Run.Value) { Raw = "affected", Legs = ["arm"] }, $"Run '{Run.Value}' tells of no leg 'arm': its legs are native."),
            (new(kept.Tree, Run.Value) { Raw = "affected", Hosts = true }, "'--hosts' goes with '--raw log', or with no '--raw'."),
        })
        {
            var refused = await Assert.ThrowsAsync<HarnessException>(() => kept.Service.ReadAsync(asked, Token));

            Assert.Equal((HarnessExit.UsageError, why), (refused.ExitCode, refused.Message));
        }
    }

    private static AffectedAsk Asked(string changed) => new("the checkout", "what changed", [], AffectedAnswer.None with
    {
        Tests =
        [
            new AffectedReach(
                new AffectedTest("t:price", "ShopTests.APrice", "tests/ShopTests.cs", 1, 1, ["xunit"]) { Name = "APrice" },
                [new ChangeAsked("src/Shop.cs") { Id = "m:shop" }],
                [new AffectedStep("m:shop", changed, "changed"), new AffectedStep("t:price", "ShopTests.APrice", $"calls {changed}")]),
        ],
    });

    private static AffectedLeg Chose(string leg)
        => new(leg, 2, [new AffectedUnit("ShopTests", AffectedSources.Changes, ["t:price"], [new ChangeAsked("src/Shop.cs")], []) { Holds = 2 }], [], false) { ListedTests = 5 };
}
