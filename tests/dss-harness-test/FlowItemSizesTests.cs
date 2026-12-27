using System.Text.Json.Nodes;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>What a run's work items really took (<see cref="FlowItemSizes"/>), as the next plan is told it.</summary>
public sealed class FlowItemSizesTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 27, 9, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// An item's size is what its folds changed, each file once and their lines together, the tests its plan names, and the
    /// attempts that show how it fitted: each that took more than one conversation, and the one that filled most of its
    /// model's context. An item no fold of which is done, and one whose folds changed nothing, has none; and a fold whose
    /// lines could not be counted leaves them said uncounted, never less.
    /// </summary>
    [Fact]
    public void AnItemsSize_IsWhatItsFoldsAndConversationsMeasured()
    {
        var flow = Flow(
        [
            ItemSteps.Group(ItemSteps.One, "parser", carriesOn: ItemSteps.One) with { Item = JsonNode.Parse("""{"name":"parser","tests":["ParserTests","LexerTests"]}""") },
            Step($"{ItemSteps.One}.implement", "reason", attempts:
            [
                new FlowStepAttempt(1, Model: "m-large") { Conversations = [new(900_000, 1_000_000, FlowStepConversation.HandedOff, ["its tree changed"]), new(41_000, 1_000_000)] },
                new FlowStepAttempt(2, Model: "m-large") { Conversations = [new(20_000, 1_000_000)] },
            ]),
            Step($"{ItemSteps.One}.review", "reason", attempts: [new FlowStepAttempt(1, Model: "m-small") { Conversations = [new(190_000, 200_000)] }]),
            Step($"{ItemSteps.One}.fold", "fold", Folded(["a.cs", "b.cs"], ["old.cs"], added: 1200, removed: 30)),
            Step($"{ItemSteps.One}.fold+2", "fold", Folded(["a.cs"], [], added: 5, removed: 1)),
            ItemSteps.Group(ItemSteps.Two, "printer", carriesOn: ItemSteps.Two) with { Item = JsonNode.Parse("""{"name":"printer","tests":[]}""") },
            Step($"{ItemSteps.Two}.implement", "reason", attempts: [new FlowStepAttempt(1) { Conversations = [new(5, 10)] }]),
            Step($"{ItemSteps.Two}.fold", "fold", Folded([], [], 0, 0)),
        ]);

        Assert.Equal(
            [
                "'parser': 3 file(s), 1,205 line(s) added and 31 taken out, 2 test(s) named; "
                    + "'implement' on m-large took 2 conversation(s): 900,000 of 1,000,000 tokens, handed off, then 41,000 of 1,000,000 tokens; "
                    + "'review' on m-small took 1 conversation(s): 190,000 of 200,000 tokens",
            ],
            FlowItemSizes.Of(flow));

        var uncounted = Folded(["c.cs"], [], 0, 0);
        uncounted["lines"] = null;

        Assert.StartsWith(
            "'parser': 4 file(s), its lines not counted, 2 test(s) named; ",
            Assert.Single(FlowItemSizes.Of(flow with { Steps = [.. flow.Steps, Step($"{ItemSteps.One}.fold+3", "fold", uncounted)] })),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A change's lines are those one side holds more than the other, each as often as it stands there: a moved one counts for
    /// none. Counted in one look at each line of either side, for a large file with nothing in common on its two sides too. Red
    /// where they are told of a diff.
    /// </summary>
    [Fact]
    public void AChangesLines_AreCountedInOneLookAtEach()
    {
        Assert.Equal(new FlowChangedLines(2, 1), FlowChangedLines.Between([1, 2, 3, 3], [3, 1, 3, 4, 1]));

        foreach (var size in (int[])[100_000, 200_000])
        {
            UInt128[] before = [.. Enumerable.Range(0, size).Select(line => (UInt128)line)];
            UInt128[] after = [.. Enumerable.Range(size, size).Select(line => (UInt128)line)];

            Assert.Equal(2 * size, Core.Work.Counted(() => Assert.Equal(new FlowChangedLines(size, size), FlowChangedLines.Between(before, after))));
        }
    }

    /// <summary>The sizes are read in work linear in the run's steps.</summary>
    [Fact]
    public void TheSizes_AreReadInWorkLinearInTheSteps()
        => LinearWork.HoldsAtAnySize(size =>
        {
            FlowItemSizes.Step[] steps = [.. Enumerable.Range(0, size).Select(at => new FlowItemSizes.Step($"item-{at / 2}", "fold", "fold", Done: true, Folded([$"{at}.cs"], [], 1, 0), Attempts: null))];
            return () => Assert.Equal((size + 1) / 2, FlowItemSizes.Of(steps).Count);
        });

    /// <summary>A run of <paramref name="steps"/>, done.</summary>
    internal static FlowFile Flow(IReadOnlyList<FlowStepRecord> steps, string run = "r9", DateTimeOffset? began = null)
        => new(1, run, "flow", "digest", new Dictionary<string, string>(StringComparer.Ordinal), nameof(FlowRunStatus.Done), new FlowBudgetRecord(0, 0, 0), 0, steps, [], began ?? At);

    /// <summary>What a fold that wrote and removed these files answers.</summary>
    internal static JsonObject Folded(string[] written, string[] deleted, long added, long removed) => new()
    {
        ["written"] = new JsonArray([.. written.Select(path => (JsonNode?)path)]),
        ["deleted"] = new JsonArray([.. deleted.Select(path => (JsonNode?)path)]),
        ["registries"] = new JsonArray(),
        ["rows"] = new JsonArray(),
        ["lines"] = new JsonObject { ["added"] = added, ["removed"] = removed },
    };

    /// <summary>A step of a run, done.</summary>
    internal static FlowStepRecord Step(string instance, string type, JsonObject? output = null, IReadOnlyList<FlowStepAttempt>? attempts = null)
        => new(instance, instance.Split('.')[^1].Split('+')[0], Group: false, nameof(FlowInstanceState.Done), attempts?.Count ?? 1, 1, [], [], type, At, At.AddMinutes(1), Output: output, Measure: attempts is null ? null : new FlowStepMeasure(Attempts: attempts));
}
