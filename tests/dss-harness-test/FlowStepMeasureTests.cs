using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// What one step instance's work measured, written by the engine as it runs: the attempt's tokens by kind, dollars and
/// each model that served it, the totals the sum of every attempt's, the record holding it round-tripping through
/// <c>step.json</c> - and, with the engine itself, the waits timed by their causes (a run limit, a person's answer, the
/// machine holding a step's legs), the run's own spend the sum of its instances', an attempt that asks keeping both of
/// its runs, and a resume completing a cut-off attempt's measure from its stored stream, charging only what its record
/// had not.
/// </summary>
public sealed class FlowStepMeasureTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Every bound a test of a session waits for: a session that hangs fails the test rather than the run's minutes.</summary>
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    /// <summary>The fixed time every measure of these tests begins at.</summary>
    private static readonly DateTimeOffset Began = new(2026, 11, 22, 9, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// The measure's types hold their shape: an attempt with its tokens by kind, its cost, the model that served it
    /// and how it ended; the totals the sum of the attempts; the record carrying it through <c>step.json</c>.
    /// </summary>
    [Fact]
    public void TheMeasure_HoldsTheAttemptSpend_WithTheModelAndTotals()
    {
        var measure = new FlowStepMeasure(
            Attempts:
            [
                new FlowStepAttempt(
                    N: 1,
                    StartedAt: DateTimeOffset.UnixEpoch,
                    FinishedAt: DateTimeOffset.UnixEpoch.AddSeconds(30),
                    Outcome: "Done",
                    Exit: 0,
                    Model: "claude-opus-4-5",
                    Provider: "anthropic",
                    Tokens: new AgentUsage(InputTokens: 1000, OutputTokens: 500, CacheReadTokens: 200, CacheWriteTokens: 100, CacheWrite1hTokens: 0, Searches: 2),
                    Usd: 0.015),
                new FlowStepAttempt(
                    N: 2,
                    Outcome: "Failed",
                    Exit: 20,
                    Model: "claude-opus-4-5",
                    Tokens: new AgentUsage(InputTokens: 500, OutputTokens: 200, CacheReadTokens: 100, CacheWriteTokens: 50, CacheWrite1hTokens: 0, Searches: 0),
                    Usd: 0.005,
                    Uncounted: null),
            ],
            Totals: new FlowStepTotals(
                Tokens: new AgentUsage(1500, 700, 300, 150, 0, 2),
                Usd: 0.02));

        Assert.Null(measure.Problem());

        var totals = FlowStepTotals.Of(measure.Attempts!);
        Assert.Equal(1500, totals.Tokens!.InputTokens);
        Assert.Equal(700, totals.Tokens!.OutputTokens);
        Assert.Equal(0.02, totals.Usd);
        Assert.Null(totals.Uncounted);
    }

    /// <summary>
    /// A wait told again as it stands - on the same causes, behind no one else - leaves the measure equal to what it was, so
    /// the step it is of has not changed and no change of the run says it again; one behind another repository too is told.
    /// </summary>
    [Fact]
    public void AWaitToldAgainAsItStands_LeavesTheMeasureEqual()
    {
        var waiting = new FlowStepMeasure(ReadyAt: Began).Waiting([FlowWaits.MachineQueue], Began, [new QueueAhead(DispatchClassName.Heavy, ["local/src/them"])]);

        Assert.Equal(waiting, waiting.Waiting([FlowWaits.MachineQueue], Began.AddMinutes(1)));
        Assert.Equal(waiting, waiting.Waiting([FlowWaits.MachineQueue], Began.AddMinutes(1), [new QueueAhead(DispatchClassName.Heavy, ["local/src/them"])]));
        Assert.NotEqual(waiting, waiting.Waiting([FlowWaits.MachineQueue], Began.AddMinutes(1), [new QueueAhead(DispatchClassName.Heavy, ["local/src/other"])]));
    }

    /// <summary>The record carries the measure through <c>step.json</c>: what the instance held is what the record holds.</summary>
    [Fact]
    public void TheRecordCarriesTheMeasure()
    {
        var record = new FlowStepRecord(
            "think",
            "think",
            false,
            "Done",
            1,
            1,
            [],
            [],
            Type: "reason",
            Measure: new FlowStepMeasure(
                Attempts: [new FlowStepAttempt(N: 1, Model: "claude-opus-4-5", Tokens: new AgentUsage(1000, 500, 200, 100, 0, 2), Usd: 0.015)],
                Totals: new FlowStepTotals(Tokens: new AgentUsage(1000, 500, 200, 100, 0, 2), Usd: 0.015)));

        Assert.Null(record.Problem());
        Assert.NotNull(record.Measure);
        var attempt = Assert.Single(record.Measure.Attempts!);
        Assert.Equal("claude-opus-4-5", attempt.Model);
        Assert.Equal(1000, attempt.Tokens!.InputTokens);
        Assert.Equal(0.015, record.Measure.Totals!.Usd);
    }

    /// <summary>
    /// The measure holds what each attempt asked of the graph in pages past the first - how many in all, and the
    /// deepest page one answer reached, with the operation that asked it and how many pages of it were asked - and an
    /// attempt that runs again keeps both runs' asks whole, its deepest the deeper of them; a count that asks for a
    /// page names its deepest ask, and one that asks for none names no.
    /// </summary>
    [Fact]
    public void AnAttempt_HoldsTheGraphPagesItAskedFor_BothOfItsRunsWhole()
    {
        var entry = new FlowStepAttempt(1, GraphPages: new FlowStepGraphPages(3, new FlowStepGraphAsk("find", 2, 4)));
        var account = new FlowStepAttempt(0, GraphPages: new FlowStepGraphPages(2, new FlowStepGraphAsk("body", 1, 6)));
        var measure = new FlowStepMeasure(Attempts: [entry], Totals: FlowStepTotals.Of([entry]));

        Assert.Null(new FlowStepAttempt(1).GraphPages);
        Assert.Null(measure.Problem());
        Assert.Equal(new FlowStepGraphPages(5, new FlowStepGraphAsk("body", 1, 6)), entry.Accounted(account).GraphPages);
        Assert.Equal(new FlowStepGraphPages(2, new FlowStepGraphAsk("body", 1, 6)), new FlowStepAttempt(1).Accounted(account, whole: true).GraphPages);
        Assert.Equal(new FlowStepGraphPages(3, new FlowStepGraphAsk("find", 2, 4)), entry.Accounted(new FlowStepAttempt(0)).GraphPages);

        // A count holds together or says why: pages asked name their deepest ask, an ask names its operation, and an
        // ask past the first is at least the second page asked of at least one answer.
        Assert.NotNull(new FlowStepGraphPages(1).Problem());
        Assert.NotNull(new FlowStepGraphPages(0, new FlowStepGraphAsk("find", 1, 2)).Problem());
        Assert.NotNull(new FlowStepGraphPages(1, new FlowStepGraphAsk(" ", 1, 2)).Problem());
        Assert.NotNull(new FlowStepGraphPages(1, new FlowStepGraphAsk("find", 1, 1)).Problem());
    }

    /// <summary>The price of an attempt is the model's entry as the configuration gives it, copied - not referenced.</summary>
    [Fact]
    public void ThePrice_IsTheModelsEntry_CopiedFromTheConfiguration()
    {
        var provider = new DssHarness.Core.Configuration.AgentProviderConfig { Name = "anthropic", Currency = "USD", ReadOn = "2026-11-01" };
        var model = new DssHarness.Core.Configuration.AgentModelConfig { Code = "claude-opus-4-5", PriceInputMiss = 3.0, PriceInputHit = 0.3, PriceOutput = 15.0, PriceCacheWrite = 3.75, PriceCacheWrite1h = 5.0 };

        var price = FlowStepPrice.Of(provider, model, new AgentUsage(1000, 100, 0, 0, 0, 0));

        Assert.NotNull(price);
        Assert.Equal(("anthropic", "claude-opus-4-5", "USD", "2026-11-01"), (price.Provider, price.Model, price.Currency, price.ReadOn));
        Assert.Equal((3.0, 0.3, 15.0, 3.75, 5.0), (price.InputMiss, price.InputHit, price.Output, price.CacheWrite, price.CacheWrite1h));
    }

    /// <summary>
    /// A turn's price is copied with the keys that priced it, from the one choice of a price, and never without them: a
    /// refusal of a sum the turn passes names those keys, never ones it guessed from what the turn used. Red where a price
    /// is taken without its keys (FlowTurnSpend.Keys).
    /// </summary>
    [Fact]
    public void ATurnsPrice_IsCopiedWithTheKeysThatPricedIt_AndNeverWithout()
    {
        var provider = new DssHarness.Core.Configuration.AgentProviderConfig { Name = "anthropic", Currency = "USD", ReadOn = "2026-11-01" };
        var model = new DssHarness.Core.Configuration.AgentModelConfig { Code = "claude-opus-4-5", PriceInputMiss = 3.0, PriceInputHit = 0.3, PriceOutput = 15.0 };
        var usage = new AgentUsage(1000, 100, 0, 0, 0, 0);

        var turn = FlowTurnSpend.Priced(usage, 0.0045, null, "claude-opus-4-5", provider, model);

        Assert.Equal(["priceInputMiss", "priceOutput"], turn.Keys!);
        Assert.Equal("providers 'anthropic', model 'claude-opus-4-5': priceInputMiss, priceOutput", turn.PricedAt());
        var refused = Assert.Throws<ArgumentException>(() => new FlowTurnSpend(usage, 0.0045, Serving: "claude-opus-4-5", Price: turn.Price));
        Assert.Equal(("Keys", "A turn's price is copied with the keys that priced it. (Parameter 'Keys')"), (refused.ParamName, refused.Message));
        Assert.Equal("model 'claude-opus-4-5'", new FlowTurnSpend(usage, null, "no provider lists it", "claude-opus-4-5").PricedAt());
    }

    /// <summary>
    /// A turn the model's large-prompt set priced - its prompt over the set's bound - keeps that set's prices as the copy it
    /// was costed at, and its attempt's part records them, never the flat prices, which priced nothing of it: a kind the set
    /// lacks is copied as none, as it was counted. Red where the copy takes the flat prices (FlowStepPrice.Of).
    /// </summary>
    [Fact]
    public void ATurnTheLargePromptSetPriced_IsRecordedAtThatSetsPrices()
    {
        var provider = new DssHarness.Core.Configuration.AgentProviderConfig { Name = "anthropic", Currency = "USD", ReadOn = "2026-11-01" };
        var model = new DssHarness.Core.Configuration.AgentModelConfig
        {
            Code = "claude-opus-4-5",
            PriceInputMiss = 3.0,
            PriceInputHit = 0.3,
            PriceOutput = 15.0,
            PriceCacheWrite = 3.75,
            LargePrompt = new DssHarness.Core.Configuration.LargePromptPrices { OverTokens = 100_000, PriceInputMiss = 6.0, PriceInputHit = 0.6, PriceOutput = 22.5 },
        };
        var usage = new AgentUsage(200_000, 1000, 0, 0, 0, 0);

        var turn = FlowTurnSpend.Priced(usage, AgentPrices.CostOf(provider, model, usage), null, "claude-opus-4-5", provider, model);
        var attempt = new FlowStepAttempt(N: 1).Charged(turn);

        var large = new FlowStepPrice("anthropic", "claude-opus-4-5", "USD", "2026-11-01", InputMiss: 6.0, InputHit: 0.6, Output: 22.5);
        Assert.Equal(large, turn.Price);
        Assert.Equal(large, Assert.Single(attempt.Parts!).Price);
        Assert.Equal(["largePrompt.priceInputMiss", "largePrompt.priceOutput"], turn.Keys!);
    }

    /// <summary>
    /// An attempt whose conversation crosses the large-prompt set's bound, growing past it or brought back under it, keeps a
    /// part for each set that priced its turns - each with the tokens, the dollars and the prices of its own turns alone, a
    /// later turn at the first set joining the first part - and the attempt their sum. Red where a part is found by its
    /// model alone (FlowStepAttempt.Charged).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AConversationThatCrossesTheLargePromptsBound_KeepsAPartAtEachSetsPrices(bool largeFirst)
    {
        var provider = new DssHarness.Core.Configuration.AgentProviderConfig { Name = "anthropic", Currency = "USD", ReadOn = "2026-11-01" };
        var model = new DssHarness.Core.Configuration.AgentModelConfig
        {
            Code = "claude-opus-4-5",
            PriceInputMiss = 4.0,
            PriceOutput = 16.0,
            LargePrompt = new DssHarness.Core.Configuration.LargePromptPrices { OverTokens = 100_000, PriceInputMiss = 8.0, PriceOutput = 32.0 },
        };
        var under = Turn(new AgentUsage(62_500, 0, 0, 0, 0, 0));
        var over = Turn(new AgentUsage(250_000, 0, 0, 0, 0, 0));
        FlowTurnSpend[] turns = largeFirst ? [over, under, over] : [under, over, under];

        var attempt = turns.Aggregate(new FlowStepAttempt(N: 1), (charged, turn) => charged.Charged(turn));

        var flat = new FlowStepPrice("anthropic", "claude-opus-4-5", "USD", "2026-11-01", InputMiss: 4.0, Output: 16.0);
        var large = new FlowStepPrice("anthropic", "claude-opus-4-5", "USD", "2026-11-01", InputMiss: 8.0, Output: 32.0);
        Assert.Equal(
            largeFirst
                ? [Part(500_000, 4.0, large), Part(62_500, 0.25, flat)]
                : [Part(125_000, 0.5, flat), Part(250_000, 2.0, large)],
            attempt.Parts!.Select(part => (part.Model, part.Provider, part.Tokens, part.Usd, part.Price)));
        Assert.Equal((largeFirst ? 562_500 : 375_000, largeFirst ? 4.25 : 2.5), (attempt.Tokens!.InputTokens, attempt.Usd));

        FlowTurnSpend Turn(AgentUsage usage) => FlowTurnSpend.Priced(usage, AgentPrices.CostOf(provider, model, usage), null, "claude-opus-4-5", provider, model);

        static (string?, string?, AgentUsage?, double?, FlowStepPrice?) Part(long input, double usd, FlowStepPrice price)
            => ("claude-opus-4-5", "anthropic", new AgentUsage(input, 0, 0, 0, 0, 0), usd, price);
    }

    /// <summary>
    /// A turn that searched the web keeps its provider's price of a search beside its model's, in a part whose price is that
    /// copy; one that made none keeps none, and a turn no entry priced stands in a part of its model that names no price. A
    /// record an earlier release wrote, one part a model with no search's price, is gone on with where the turn's price is
    /// the part's. Red where the copy holds no price of a search (AgentPrices.SetOf), or a part is found by its model alone.
    /// </summary>
    [Fact]
    public void ATurnThatSearched_IsRecordedWithThePriceOfASearch_AndOneNoEntryPricedWithNone()
    {
        var provider = new DssHarness.Core.Configuration.AgentProviderConfig { Name = "anthropic", Currency = "USD", ReadOn = "2026-11-01", PricePerThousandSearches = 10.0 };
        var model = new DssHarness.Core.Configuration.AgentModelConfig { Code = "claude-opus-4-5", PriceInputMiss = 4.0, PriceOutput = 16.0 };
        var flat = new FlowStepPrice("anthropic", "claude-opus-4-5", "USD", "2026-11-01", InputMiss: 4.0, Output: 16.0);
        var before = new FlowStepAttempt(N: 1, Tokens: new AgentUsage(62_500, 0, 0, 0, 0, 0), Usd: 0.25, Reports: 1, Parts: [new FlowStepPart("claude-opus-4-5", "anthropic", new AgentUsage(62_500, 0, 0, 0, 0, 0), 0.25, null, flat)]);

        var attempt = before
            .Charged(Turn(new AgentUsage(62_500, 0, 0, 0, 0, 0)))
            .Charged(Turn(new AgentUsage(62_500, 0, 0, 0, 0, 50)))
            .Charged(new FlowTurnSpend(new AgentUsage(100, 0, 0, 0, 0, 0), null, "no provider lists it", "claude-opus-4-5"));

        Assert.Equal(
            [
                Part("anthropic", new AgentUsage(125_000, 0, 0, 0, 0, 0), 0.5, null, flat),
                Part("anthropic", new AgentUsage(62_500, 0, 0, 0, 0, 50), 0.75, null, flat with { PerThousandSearches = 10.0 }),
                Part(null, new AgentUsage(100, 0, 0, 0, 0, 0), 0, "no provider lists it", null),
            ],
            attempt.Parts!.Select(part => Part(part.Provider, part.Tokens, part.Usd, part.Uncounted, part.Price)));
        Assert.Equal(1.25, attempt.Usd);

        FlowTurnSpend Turn(AgentUsage usage) => FlowTurnSpend.Priced(usage, AgentPrices.CostOf(provider, model, usage), null, "claude-opus-4-5", provider, model);

        static (string?, AgentUsage?, double?, string?, FlowStepPrice?) Part(string? provider, AgentUsage? tokens, double? usd, string? uncounted, FlowStepPrice? price)
            => (provider, tokens, usd, uncounted, price);
    }

    /// <summary>A wait names its cause and its seconds, and one that does not is refused.</summary>
    [Fact]
    public void AWait_NamesItsCauseAndSeconds()
    {
        Assert.Null(new FlowStepWait("a person", 12.5).Problem());
        Assert.NotNull(new FlowStepWait("", 12.5).Problem());
        Assert.NotNull(new FlowStepWait("a person", -1).Problem());
    }

    /// <summary>
    /// An open wait is closed where its causes change, into the cause it waited on - and the run's own pause is kept
    /// apart, in <c>paused</c> and never in <c>waited</c>. A wait that spans sessions stays whole, for the open period
    /// is kept with its time.
    /// </summary>
    [Fact]
    public void AnOpenWait_ClosesWhereItsCausesChange_IntoItsCause()
    {
        var measure = new FlowStepMeasure()
            .Waiting([FlowWaits.ReasoningAgents], Began)
            .Waiting([FlowWaits.ReasoningAgents], Began.AddSeconds(10))
            .Waiting([FlowWaits.Claim], Began.AddSeconds(30))
            .Waiting([], Began.AddSeconds(45))
            .Waiting([FlowWaits.Resume], Began.AddMinutes(2))
            .Waiting([], Began.AddMinutes(5));

        // Thirty seconds on the reasoning limit, fifteen on a claim - the change of cause split the wait - and the
        // run's own pause, three minutes of it, kept apart from the waits.
        var waited = measure.Waited!;
        Assert.Equal(2, waited.Count);
        Assert.Equal((FlowWaits.ReasoningAgents, 30.0), (waited[0].Cause, waited[0].Seconds));
        Assert.Equal((FlowWaits.Claim, 15.0), (waited[1].Cause, waited[1].Seconds));
        Assert.Equal(180.0, measure.Paused);
        Assert.Null(measure.WaitingOn);
        Assert.Null(measure.WaitingSince);
        Assert.Null(measure.Problem());
    }

    /// <summary>
    /// Each period of a wait is kept as exact as the clock gave it, never rounded: three waits of 40 milliseconds on one
    /// cause sum to 0.12 seconds, where rounding each to a tenth before summing lost them all.
    /// </summary>
    [Fact]
    public void AWait_IsKeptAsTheClockGaveIt()
    {
        var measure = new FlowStepMeasure();

        for (var period = 0; period < 3; period++)
        {
            var at = Began.AddSeconds(period);
            measure = measure.Waiting([FlowWaits.Claim], at).Waiting([], at.AddMilliseconds(40));
        }

        var wait = Assert.Single(measure.Waited!);
        Assert.Equal(FlowWaits.Claim, wait.Cause);
        Assert.Equal(0.12, wait.Seconds, 9);
    }

    /// <summary>What the advisor spent answering a step's questions is kept beside its attempts', summed over askings - and an asking that spent nothing leaves the measure as it was.</summary>
    [Fact]
    public void WhatTheAdvisorSpent_IsSummedBesideTheAttempts()
    {
        var measure = new FlowStepMeasure()
            .Advised(new FlowAdvice("answer", "why", null, Model: "model-a", Usd: 0.01, Tokens: 900, Uncounted: null))
            .Advised(new FlowAdvice("answer", "why", null, Model: "model-b", Usd: 0.02, Tokens: 100));

        Assert.Equal(("model-a", 1000, 0.03), (measure.Advice!.Model, measure.Advice.Tokens, measure.Advice.Usd));
        Assert.Null(measure.Advice.Uncounted);
        Assert.Same(measure, measure.Advised(new FlowAdvice("answer", "why", null, Model: "model-c")));
    }

    /// <summary>
    /// An attempt that falls back from one model to another keeps each model's spend as its own part, at its own price:
    /// the attempt's total is both parts', and the part a turn served is the model that served it, never the last one.
    /// </summary>
    [Fact]
    public void AnAttemptThatFallsBack_KeepsEachModelsSpendAtItsOwnPrice()
    {
        var first = new FlowStepPrice("prov", "model-a", "USD", InputMiss: 3.0, Output: 15.0);
        var second = new FlowStepPrice("other", "model-b", "USD", InputMiss: 1.0, Output: 5.0);

        var attempt = new FlowStepAttempt(N: 1)
            .Charged(new FlowTurnSpend(new AgentUsage(1000, 100, 0, 0, 0, 0), 0.25, Serving: "model-a", Price: first, Keys: ["priceInputMiss", "priceOutput"]))
            .Charged(new FlowTurnSpend(new AgentUsage(3000, 200, 0, 0, 0, 0), 0.25, Serving: "model-a", Price: first, Keys: ["priceInputMiss", "priceOutput"]))
            .Charged(new FlowTurnSpend(new AgentUsage(500, 50, 0, 0, 0, 0), 0.125, Serving: "model-b", Price: second, Keys: ["priceInputMiss", "priceOutput"]));

        Assert.Equal(new AgentUsage(4500, 350, 0, 0, 0, 0), attempt.Tokens);
        Assert.Equal(0.625, attempt.Usd);
        Assert.Equal(3, attempt.Reports);
        Assert.Equal(("other", "model-b"), (attempt.Provider, attempt.Model));
        Assert.Equal(
            [
                new FlowStepPart("model-a", "prov", new AgentUsage(4000, 300, 0, 0, 0, 0), 0.5, null, first),
                new FlowStepPart("model-b", "other", new AgentUsage(500, 50, 0, 0, 0, 0), 0.125, null, second),
            ],
            attempt.Parts);
        Assert.Null(new FlowStepMeasure(Attempts: [attempt], Totals: FlowStepTotals.Of([attempt])).Problem());
    }

    /// <summary>
    /// A turn charged reads no other attempt's entry: over a step of 200 attempts each run once, 1,000 turns charged to its
    /// last attempt and 1,000 to an earlier one read each attempt's runs once, as the first change holds the entries a record
    /// gave, and never again, each charge a step of work alone - where a change that summed every entry again reads each of
    /// them at every turn - and the totals still say what the attempts sum to, the first reason in their order among them:
    /// one an earlier attempt gave after a later one did comes first. Every read of an entry or of a run is a step counted,
    /// wherever it is made, so a sum of every attempt again written over the entries is counted too. Red where a change sums
    /// every attempt again, its run time among them (FlowStepMeasure.Holding, FlowStepEntries, FlowStepRuns).
    /// </summary>
    [Fact]
    public void ChargingATurn_ReadsNoOtherAttempt_SoAStepsChargingIsLinearInItsTurns()
    {
        var reads = new Reads();
        var at = new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);
        List<FlowStepAttempt> entries = [.. Enumerable.Range(1, 200).Select(n => new FlowStepAttempt(n) { Runs = new CountedRuns(new FlowStepSpan(at, at.AddSeconds(1)), reads), Usd = 0.5 })];
        entries[^1] = entries[^1] with { Uncounted = "no price for the later attempt's model" };
        var measure = new FlowStepMeasure(Attempts: entries, Totals: FlowStepTotals.Of(entries), Ran: 200);
        reads.Count = 0;

        var steps = DssHarness.Core.Work.Counted(() =>
        {
            for (var turn = 0; turn < 1000; turn++)
            {
                measure = measure.Charged(200, new FlowTurnSpend(new AgentUsage(100, 10, 0, 0, 0, 0), 0.25, Serving: "model-a"));
                measure = measure.Charged(2, new FlowTurnSpend(new AgentUsage(10, 1, 0, 0, 0, 0), 0.125, Serving: "model-a", Uncounted: turn == 0 ? "no price for the earlier attempt's model" : null));
            }
        });

        // The first change holds the 200 entries a record gave - each entry's run, then each entry, summed once - and every
        // charge reads its one entry and moves the sums by it: each read of an entry is counted wherever it is made, so a
        // change that walks the entries again is counted as the work it is.
        Assert.Equal((200, 400 + 2000 + 2000), (reads.Count, steps));
        Assert.Equal(FlowStepEntries.Of([.. measure.Attempts!]).Totals, measure.Totals);
        Assert.Equal("no price for the earlier attempt's model", measure.Totals!.Uncounted);
        Assert.Equal((200, 200d), (measure.Attempts!.Count, measure.Ran!.Value));
        Assert.Equal((1000, 1000), (measure.Attempts[^1].Reports, measure.Attempts[1].Reports));
    }

    /// <summary>
    /// A step's dollars are the same to the last bit in whatever order its turns are charged, and as a reader of its
    /// attempts sums them: two turns of two attempts charged one way and the other, and the attempts summed again as a resume
    /// sums them, give one total - the attempts' own dollars, 0.7999999999999999 and 0.8999999999999999, summed exactly and
    /// rounded once - where a sum of the dollars as they are gives two. Red where a turn's charge adds its dollars to the
    /// total as they are (FlowStepEntries, ExactSum).
    /// </summary>
    [Fact]
    public void AStepsDollars_AreTheSameToTheBit_InWhateverOrderItsTurnsAreCharged()
    {
        FlowStepAttempt[] attempts = [new FlowStepAttempt(1) { Usd = 0.1 }, new FlowStepAttempt(2) { Usd = 0.3 }];
        var measure = new FlowStepMeasure(Attempts: attempts, Totals: FlowStepTotals.Of(attempts));
        var first = new FlowTurnSpend(AgentUsage.None, 0.7);
        var second = new FlowTurnSpend(AgentUsage.None, 0.6);

        var oneThenTwo = measure.Charged(1, first).Charged(2, second);
        var twoThenOne = measure.Charged(2, second).Charged(1, first);

        Assert.Equal(
            [Bits(1.6999999999999997), Bits(1.6999999999999997), Bits(1.6999999999999997)],
            [Bits(oneThenTwo.Totals!.Usd!.Value), Bits(twoThenOne.Totals!.Usd!.Value), Bits(FlowStepEntries.Of([.. oneThenTwo.Attempts!]).Totals.Usd!.Value)]);
    }

    /// <summary>
    /// The spend a step's measure gives the run is its totals' to the bit: three attempts of 0.1, 0.2 and 0.3 dollars are 0.6
    /// summed exactly and rounded once, in the totals and in the spend a resume sums the run's from alike - where a sum of
    /// the dollars as they are, in the attempts' order, is 0.6000000000000001. Red where the spend adds the attempts'
    /// dollars as they are (FlowStepMeasure.Spent).
    /// </summary>
    [Fact]
    public void AStepsSpend_IsItsTotalsToTheBit()
    {
        FlowStepAttempt[] attempts = [new FlowStepAttempt(1) { Usd = 0.1 }, new FlowStepAttempt(2) { Usd = 0.2 }, new FlowStepAttempt(3) { Usd = 0.3 }];
        var measure = new FlowStepMeasure(Attempts: attempts, Totals: FlowStepTotals.Of(attempts));

        Assert.Equal([Bits(0.6), Bits(0.6)], [Bits(measure.Totals!.Usd!.Value), Bits(measure.Spent.Dollars.Counted)]);
    }

    /// <summary>
    /// An attempt whose machine holds its work back and lets it go again many times costs what each hold changes: the work
    /// of n holds and lets-go of one attempt is linear in n, its run time read from the runs it keeps exactly - where a hold
    /// that copied the attempt's runs, or summed their seconds again, does work that grows with every run before it. Red
    /// where a run closed or opened copies the runs, or a change sums an entry's runs again (FlowStepRuns, FlowStepEntries).
    /// </summary>
    [Fact]
    public void AnAttemptHeldBackManyTimes_CostsWhatEachHoldChanges_SoItsHoldsAreLinear()
    {
        var at = new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);
        var ran = 0.0;

        LinearWork.Holds(
            holds =>
            {
                var measure = new FlowStepMeasure().Running(1, at);

                return () =>
                {
                    for (var hold = 0; hold < holds; hold++)
                    {
                        measure = measure.Held(1, held: true, at.AddSeconds((2 * hold) + 1)).Held(1, held: false, at.AddSeconds((2 * hold) + 2));
                    }

                    ran = measure.Ran!.Value;
                };
            },
            100,
            "the holds of one attempt");

        // Three hundred holds of a second each, the last of the three sizes counted.
        Assert.Equal(300.0, ran);
    }

    /// <summary>
    /// A step that runs again and again finds the entry of the attempt it is on - before it begins, as it runs, once it has
    /// ended - by its number, the last first, at the cost of one entry and never by a walk of those before it, as the engine
    /// asks of it at each attempt's start, end and question: n retries are linear in n. Red where the entry of an attempt is
    /// found by a walk of the entries (FlowStepMeasure.EntryOf).
    /// </summary>
    [Fact]
    public void AStepsRetries_FindTheEntryOfTheAttemptItIsOnByItsNumber_SoTheyAreLinear()
    {
        var at = new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);
        var found = 0;

        LinearWork.Holds(
            retries =>
            {
                var measure = new FlowStepMeasure();

                return () =>
                {
                    for (var attempt = 1; attempt <= retries; attempt++)
                    {
                        found += measure.EntryOf(attempt) is null ? 1 : 0;
                        measure = measure.Running(attempt, at.AddSeconds(attempt));
                        found += measure.EntryOf(attempt) is { IsRunning: true } ? 1 : 0;
                        measure = measure.Ended(attempt, at.AddSeconds(attempt).AddMilliseconds(500), entry => entry with { Outcome = "Failed" });
                        found += measure.EntryOf(attempt) is { Outcome: "Failed", IsRunning: false } ? 1 : 0;
                    }
                };
            },
            100,
            "the retries of one step");

        // Each of the three questions answered for every attempt of the three sizes counted: 100, 200 and 300 retries.
        Assert.Equal(3 * (100 + 200 + 300), found);
    }

    /// <summary>
    /// A step that runs again and again reads the first problems of its output's red entries - as the engine reads them
    /// at each attempt's end - from the one entry of the highest attempt that holds them, which its entries keep, never by
    /// a walk of the entries after it: only the first attempt's output was red, and each read after each later attempt
    /// finds it at the cost of one entry, so n retries are linear in n. Red where the measure walks its entries for the
    /// last that holds them (FlowStepMeasure.RedFirsts, FlowStepEntries.RedFirsts).
    /// </summary>
    [Fact]
    public void AStepsRetries_ReadTheRedFirstsFromTheOneEntryThatHoldsThem_SoTheyAreLinear()
    {
        var at = new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);
        var found = 0;

        LinearWork.Holds(
            retries =>
            {
                var measure = new FlowStepMeasure();

                return () =>
                {
                    for (var attempt = 1; attempt <= retries; attempt++)
                    {
                        measure = measure.Running(attempt, at.AddSeconds(attempt));
                        measure = measure.Ended(attempt, at.AddSeconds(attempt).AddMilliseconds(500), entry => attempt == 1 ? entry with { RedFirsts = [new FlowStepRedFirst(0, "first")] } : entry with { Outcome = "Failed" });
                        found += measure.RedFirsts is [{ Entry: 0, Said: "first" }] ? 1 : 0;
                    }
                };
            },
            100,
            "the retries of one step");

        // Read after every attempt of the three sizes counted: 100, 200 and 300 retries.
        Assert.Equal(100 + 200 + 300, found);
    }

    /// <summary>
    /// How many attempts put right what kept their step from its verdict is kept as they change - one marked twice counted
    /// once - and is the same of the attempts a record read gives. Red where a change leaves the count, or counts one again.
    /// </summary>
    [Fact]
    public void HowManyAttemptsPutRightWhatKeptTheirStep_IsKeptAsTheyChange()
    {
        var at = new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);
        var measure = new FlowStepMeasure();

        Assert.Equal(0, measure.PutRight);

        for (var attempt = 1; attempt <= 3; attempt++)
        {
            measure = measure.Running(attempt, at.AddSeconds(attempt));
        }

        Assert.Equal(0, measure.PutRight);

        measure = measure.Again(1, writes: true).Again(2, writes: false).Again(2, writes: true);

        Assert.Equal(2, measure.PutRight);
        Assert.Equal(2, (measure with { Attempts = [.. measure.Attempts!] }).PutRight);
    }

    /// <summary>
    /// What the run spent is the sum of its step's totals to the bit, as each turn is charged and again as a resume sums it
    /// from the step's record: turns of 0.1, 0.2 and 0.3 dollars charged to one attempt make its dollars 0.6, their exact sum
    /// rounded once, and the run's too - where a running sum of them is 0.6000000000000001; and a turn of 1e40 dollars, past
    /// what a decimal holds, is charged and summed again at the resume as any is. Red where an attempt adds its turns'
    /// dollars as they are (FlowStepAttempt.Charged), the run is charged each turn's dollars as they are
    /// (FlowBudgetSpent.Charged), or the sum has a range (ExactSum).
    /// </summary>
    /// <param name="asking">The dollars of the turns the attempt spends before it asks.</param>
    /// <param name="after">The dollars of the turns it spends once it is answered, in the next session.</param>
    [Theory]
    [InlineData(new[] { 0.1, 0.2, 0.3 }, new[] { 0.4 })]
    [InlineData(new[] { 1e40, 3e40 }, new[] { 1e40 })]
    public async Task ARunsSpend_IsItsStepsTotalsToTheBit_AsEachTurnIsChargedAndAtTheResume(double[] asking, double[] after)
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var runner = new Runner().OnAsync("think", (run, asked) =>
        {
            foreach (var usd in asked == 1 ? asking : after)
            {
                run.Events.Used(new FlowTurnSpend(new AgentUsage(100, 10, 0, 0, 0, 0), usd, Serving: "model-x"));
            }

            return Task.FromResult(asked == 1
                ? FlowStepResult.Asking(new FlowQuestion(FlowQuestions.RunsOwn, "ask", "think", "which way?", FlowQuestions.OptionsOf("ask", step: null)))
                : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        });
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
        }

        var paused = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        var attempt = Exactly(asking);

        Assert.Equal([Bits(attempt), Bits(attempt)], [Bits(paused.Steps.Single().Measure!.Totals!.Usd!.Value), Bits(paused.Spent.Usd)]);

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "idea", "the left one", out var refused), refused);
            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        var done = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        attempt = Exactly([attempt, .. after]);

        Assert.Equal([Bits(attempt), Bits(attempt)], [Bits(done.Steps.Single().Measure!.Totals!.Usd!.Value), Bits(done.Spent.Usd)]);
    }

    /// <summary>
    /// A step an earlier release recorded whose totals are not its entries' - release 0.7.2 added turns' dollars as doubles,
    /// so a step whose three attempts spent 0.1, 0.2 and 0.3 dollars, each entry saying its own, said 0.6000000000000001 in
    /// all - says its entries' exact sum, 0.6, once its run is taken up, though it never changes again, and the run's spend
    /// says the same to the bit. Red where a resume keeps the totals a record read (FlowStepMeasure.HeldByItsEntries in
    /// FlowResume.Load).
    /// </summary>
    [Fact]
    public async Task AStepsTotalsAnEarlierReleaseSummedAsDoubles_AreItsEntriesExactSum_OnceTakenUp()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: first
                type: orient
                retries: 2
              - name: second
                type: reason
                prompt: two.md
                outputs: two.json
                dependsOn: [first]
            """);
        var runner = new Runner()
            .OnAsync("first", (run, attempt) =>
            {
                run.Events.Used(new FlowTurnSpend(new AgentUsage(100, 10, 0, 0, 0, 0), ((double[])[0.1, 0.2, 0.3])[attempt - 1], Serving: "model-x"));

                return Task.FromResult(attempt < 3
                    ? FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, "it did not finish")
                    : FlowStepResult.Ended(passed: true, HarnessExit.Success));
            })
            .OnAsync("second", (run, asked) => Task.FromResult(asked == 1
                ? FlowStepResult.Asking(new FlowQuestion(FlowQuestions.RunsOwn, "ask", "second", "which way?", FlowQuestions.OptionsOf("ask", step: null)))
                : FlowStepResult.Ended(passed: true, HarnessExit.Success)));

        // The retries' waits pass at once: the clock moves by what each waited, never the machine's.
        var clock = new JumpingClock(Began);
        var (harness, layout, records) = Records("r1", temp.Path, definition, clock);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
        }

        // The records as release 0.7.2 left them: one state document, and the first step's totals its attempts' dollars
        // added as doubles in their order, each attempt's entry saying its own.
        EarlierRelease.Flow(layout);

        foreach (var file in Directory.GetFiles(layout.Directory, OrchestratorLayout.StepRecordFileName, SearchOption.AllDirectories).Append(layout.FlowFile))
        {
            var node = JsonNode.Parse(File.ReadAllText(file))!.AsObject();

            foreach (var step in (node["steps"]?.AsArray().Select(step => step!.AsObject()) ?? [node]).Where(step => step["instance"]!.GetValue<string>() == "first"))
            {
                step["measure"]!["totals"]!["usd"] = 0.1 + 0.2 + 0.3;
            }

            File.WriteAllText(file, node.ToJsonString());
        }

        var (_, _, again) = Records("r1", temp.Path, definition, clock);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, resume: TakeUp(harness, layout, definition), records: again);

            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "idea", "the left one", out var refused), refused);
            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        var done = harness.OrchestrationStore.ReadSpeltFlow(layout)!;

        Assert.Equal(
            (Bits(0.6), Bits(0.6), 3),
            (Bits(done.Steps.Single(step => step.Instance == "first").Measure!.Totals!.Usd!.Value), Bits(done.Spent.Usd), done.Steps.Single(step => step.Instance == "first").Measure!.Attempts!.Count));
    }

    /// <summary>
    /// The run's dollars are the exact sum of its measures' however each part was kept: three advices of 0.1, 0.2 and 0.3
    /// dollars kept on one step make its advice 0.6, their exact sum rounded once, and the run, charged with each by what it
    /// moved the step's spend, says the same to the bit - where a running sum of them is 0.6000000000000001. Red where a
    /// step's advice adds the askings' dollars as they are (FlowStepMeasure.Advised), or a part is charged to the run as it
    /// is (FlowBudgetSpent.Charged).
    /// </summary>
    [Fact]
    public void ARunsDollars_AreItsMeasuresToTheBit_HoweverEachPartWasKept()
    {
        var spent = new FlowBudgetSpent();
        var measure = new FlowStepMeasure();

        foreach (var usd in new[] { 0.1, 0.2, 0.3 })
        {
            var advice = new FlowAdvice("go", "because", Text: null, Usd: usd, Tokens: 10);
            var advised = measure.Advised(advice);
            _ = spent.Charged(measure, advised, 10, advice.Dollars, () => "the advisor's model");
            measure = advised;
        }

        Assert.Equal([Bits(0.6), Bits(0.6), Bits(0.6)], [Bits(measure.Advice!.Usd!.Value), Bits(measure.Spent.Dollars.Counted), Bits(spent.Usd)]);
        Assert.Equal(30, spent.Tokens);
    }

    /// <summary>
    /// That an advice was charged is kept with its spend, by its number and the agent whose step numbers it: charged again it
    /// changes nothing, one that spent nothing is marked and no spend is made of it, and numbers that touch are one run,
    /// whatever order they came in - so the record grows by its gaps, never by its advices.
    /// </summary>
    [Fact]
    public void AnAdviceCharged_IsMarkedWithItsSpend_AndNeverChargedTwice()
    {
        static FlowAdvice Of(int number, double? usd = 0.25) => new("go", "because", Text: null, Model: "model-a", Directory: Path.Combine("advice", $"{number}"), Usd: usd, Tokens: usd is null ? null : 10);
        var measure = new FlowStepMeasure().Advised(Of(1, usd: null));

        Assert.Equal(new FlowStepAdvice("model-a", Charged: [new(1, 1)]), measure.Advice);

        measure = measure.Advised(Of(3)).Advised(Of(1), "reader");
        Assert.Same(measure, measure.Advised(Of(3)));
        Assert.Same(measure, measure.Advised(Of(1), "reader"));
        Assert.Equal(new FlowStepAdvice("model-a", 20, 0.5, Charged: [new(1, 1), new(3, 3), new(1, 1, "reader")]), measure.Advice);

        measure = measure.Advised(Of(2));
        Assert.Equal(new FlowStepAdvice("model-a", 30, 0.75, Charged: [new(1, 1, "reader"), new(1, 3)]), measure.Advice);
        Assert.Null(measure.Problem());
        Assert.Equal("it says advices 3 to 2 are charged", new FlowStepAdvice(Charged: [new(3, 2)]).Problem());
    }

    /// <summary>
    /// Entries a record holds out of their numbers' order are put in it once, by the first change of their measure: attempts
    /// written 2 then 1, each giving a reason for what it could not count, then attempt 3 opened, are 1, 2 and 3, and the
    /// totals say attempt 1's reason, the first in their order. Red where the entries are held in the order read
    /// (FlowStepEntries.Of).
    /// </summary>
    [Fact]
    public void EntriesARecordHoldsOutOfTheirOrder_AreHeldInTheOrderOfTheirNumbers()
    {
        FlowStepAttempt[] attempts = [new FlowStepAttempt(2) { Uncounted = "the second's model has no price" }, new FlowStepAttempt(1) { Uncounted = "the first's model has no price" }];
        var measure = new FlowStepMeasure(Attempts: attempts, Totals: new FlowStepTotals(Uncounted: "the second's model has no price")).Running(3, Began);

        Assert.Equal([1, 2, 3], measure.Attempts!.Select(entry => entry.N));
        Assert.Equal("the first's model has no price", measure.Totals!.Uncounted);
    }

    /// <summary>
    /// A sum of what was spent that passes the largest double, every part of it a finite amount at prices the configuration
    /// accepts, is refused where it is charged, code 12, naming the prices the part was counted at, nothing charged - never
    /// a number no record holds, nor a session ended as a defect: two turns of 1e308 dollars in one attempt (its part's sum
    /// meets it first), one in each of two attempts (the step's totals), two advices of one step, and two steps' spends in the
    /// run's. Red where a sum is held past the largest double (AgentPrices.Counted in FlowStepAttempt.Charged,
    /// FlowStepMeasure.Charged, FlowStepMeasure.Advised, FlowBudgetSpent.Charge).
    /// </summary>
    /// <param name="sum">Which sum passes it.</param>
    /// <param name="refusal">The refusal's words.</param>
    [Theory]
    [InlineData("one attempt", "what the part of 'model-x' of attempt 1 spent is past the largest double, at the prices of providers 'prov', model 'model-x': priceOutput; nothing of it was charged: give the model prices a cost can be counted at")]
    [InlineData("two attempts", "what the step's attempts spent is past the largest double, at the prices of providers 'prov', model 'model-x': priceOutput; nothing of it was charged: give the model prices a cost can be counted at")]
    [InlineData("two advices", "what the advisor spent on the step's questions is past the largest double, at the prices of model 'advisor-x'; nothing of it was charged: give the model prices a cost can be counted at")]
    [InlineData("two steps", "what the run spent is past the largest double, at the prices of providers 'prov', model 'model-x': priceOutput; nothing of it was charged: give the model prices a cost can be counted at")]
    public void ASumPastTheLargestDouble_IsRefusedWhereItIsCharged_NamingThePrices(string sum, string refusal)
    {
        var turn = new FlowTurnSpend(new AgentUsage(0, 1_000_000, 0, 0, 0, 0), 1e308, Serving: "model-x", Price: new FlowStepPrice("prov", "model-x", "USD", Output: 1e308), Keys: ["priceOutput"]);
        var advice = new FlowAdvice("go", "because", Text: null, Model: "advisor-x", Usd: 1e308, Tokens: 10);
        var spent = new FlowBudgetSpent();
        var one = new FlowStepMeasure().Charged(1, turn);
        _ = spent.Charged(new FlowStepMeasure(), one, 10, FlowDollars.Of(turn.Usd, null), turn.PricedAt);

        Action charge = sum switch
        {
            "one attempt" => () => one.Charged(1, turn),
            "two attempts" => () => one.Charged(2, turn),
            "two advices" => () => new FlowStepMeasure().Advised(advice).Advised(advice),
            _ => () => spent.Charged(new FlowStepMeasure(), one, 10, FlowDollars.Of(turn.Usd, null), turn.PricedAt),
        };
        var refused = Assert.Throws<HarnessException>(charge);

        Assert.Equal((HarnessExit.ConfigInvalid, refusal), (refused.ExitCode, refused.Message));

        // Nothing of the part was charged: the run's spend is the one turn it held.
        Assert.Equal(Bits(1e308), Bits(spent.Usd));
    }

    /// <summary>
    /// Records whose dollars, each a finite amount, sum past the largest double are refused where they are summed, never a
    /// number no record holds: a step's record whose two attempts' entries say 1e308 dollars each, refused as the record is
    /// read, naming its attempts' sum; and a run whose two steps' records say 1e308 each, refused where a resume or a report
    /// sums the run's spend, code 12, naming the steps as their records hold them. Red where an entries' sum past it is taken
    /// (FlowStepMeasure.Problem), or the run's (FlowBudgetSpent.Summed).
    /// </summary>
    [Fact]
    public void RecordsWhoseDollarsSumPastTheLargestDouble_AreRefusedWhereTheyAreSummed()
    {
        var step = new FlowStepMeasure(Attempts: [new FlowStepAttempt(1) { Usd = 1e308 }, new FlowStepAttempt(2) { Usd = 1e308 }], Totals: new FlowStepTotals());

        Assert.Equal("its attempts' dollars sum past the largest number a record holds", step.Problem());

        var one = new FlowStepMeasure(Attempts: [new FlowStepAttempt(1) { Usd = 1e308 }], Totals: new FlowStepTotals(Usd: 1e308));
        var refused = Assert.Throws<HarnessException>(() => FlowBudgetSpent.Summed([one, one], runsOwn: null, unmeasured: null));

        Assert.Equal(
            (HarnessExit.ConfigInvalid, "what the run spent is past the largest double, at the prices of its steps, as their records hold them; nothing of it was charged: give the model prices a cost can be counted at"),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// A sum of the run's spend that passes the largest double is refused before the step's measure, or the run's own, takes
    /// the part, so no record holds what the run's spent does not: two steps of one turn of 1e308 dollars each, and a step's
    /// 1e308 with the advisor's 1e308 on the run's own question, each end the session refused, code 12, naming the prices -
    /// the second step's record without the turn, the run's spent without the advice - and the run is reported and taken up
    /// again, its spend the sum of what its records hold. Red where the step's measure or the run's own is given the part
    /// before the run is charged (FlowCoordinator.Charge, FlowCoordinator.ChargeAdvice): the report and every resume then sum
    /// the records past the largest double and are refused.
    /// </summary>
    /// <param name="sum">Which part's charge passes it.</param>
    /// <param name="refusal">The refusal's words.</param>
    [Theory]
    [InlineData("two steps", "what the run spent is past the largest double, at the prices of providers 'prov', model 'model-x': priceOutput; nothing of it was charged: give the model prices a cost can be counted at")]
    [InlineData("the run's own advice", "what the run spent is past the largest double, at the prices of model 'advisor-x'; nothing of it was charged: give the model prices a cost can be counted at")]
    public async Task ARunsSumPastTheLargestDouble_IsRefusedBeforeAnyMeasureTakesThePart_AndTheRunGoesOn(string sum, string refusal)
    {
        using var temp = new TempDirectory();
        var advised = sum != "two steps";
        var definition = Parse(advised
            ? """
              name: flow
              budget:
                usd: 50
              steps:
                - name: first
                  type: reason
                  prompt: one.md
                  outputs: one.json
              """
            : """
              name: flow
              steps:
                - name: first
                  type: reason
                  prompt: one.md
                  outputs: one.json
                - name: second
                  type: reason
                  prompt: two.md
                  outputs: two.json
                  dependsOn: [first]
              """);
        var turn = new FlowTurnSpend(new AgentUsage(0, 1_000_000, 0, 0, 0, 0), 1e308, Serving: "model-x", Price: new FlowStepPrice("prov", "model-x", "USD", Output: 1e308), Keys: ["priceOutput"]);
        var runner = new Runner();

        foreach (var step in (string[])["first", "second"])
        {
            _ = runner.OnAsync(step, (run, _) =>
            {
                run.Events.Used(turn);
                return Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            });
        }

        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records, advisor: advised ? new DearAdvisor() : null);
            var refused = await Assert.ThrowsAsync<HarnessException>(async () => await coordinator.EndsAsync(Token));

            Assert.Equal((HarnessExit.ConfigInvalid, refusal), (refused.ExitCode, refused.Message));
        }

        // The records hold what the run's spent holds: the first step's turn alone, never the refused part.
        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        long[] held = advised ? [Bits(1e308)] : [Bits(1e308), Bits(0)];

        Assert.Equal(held, flow.Steps.Select(step => Bits(step.Measure?.Spent.Dollars.Counted ?? 0)));
        Assert.Equal((Bits(1e308), (FlowStepAdvice?)null), (Bits(flow.Spent.Usd), flow.Spent.Advice));

        // The report sums what the records hold as the resume does, and says what was spent.
        var report = FlowRunReport.Of(new FlowRunReportSource(layout, flow, Definition: definition));
        Assert.Equal(Bits(1e308), Bits(report["totals"]!["usd"]!.GetValue<double>()));

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(
                definition,
                new Runner(),
                new RunnerFacts(),
                resume: TakeUp(harness, layout, definition),
                records: again,
                streamAccount: new CutAccount(new FlowCutAttempt(new FlowStepAttempt(0, Model: "model-x"), [], Began)));

            Assert.Equal(advised ? FlowRunStatus.Paused : FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        Assert.Equal(Bits(1e308), Bits(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Spent.Usd));
    }

    /// <summary>An advisor whose every recommendation costs 1e308 dollars, at the prices of its model 'advisor-x'.</summary>
    private sealed class DearAdvisor : IFlowAdvisorRunner
    {
        /// <inheritdoc/>
        public Task<FlowAdvice> AdviseAsync(FlowAdvisorCall call, CancellationToken cancellationToken)
            => Task.FromResult(new FlowAdvice("abort", "what is left is small", null, Model: "advisor-x", Directory: "steps/run/advice/1", Usd: 1e308, Tokens: 10));
    }

    /// <summary>The exact sum of <paramref name="amounts"/>, rounded once: what an attempt's dollars are, however its turns were charged.</summary>
    private static double Exactly(IEnumerable<double> amounts) => amounts.Aggregate(default(ExactSum), (sum, usd) => sum + ExactSum.Of(usd)).Rounded;

    /// <summary>A dollar amount's bits, so two amounts are compared to the last one.</summary>
    /// <param name="usd">The amount.</param>
    private static long Bits(double usd) => BitConverter.DoubleToInt64Bits(usd);

    /// <summary>How often the runs of a measure's entries were read.</summary>
    private sealed class Reads
    {
        public int Count { get; set; }
    }

    /// <summary>An entry's runs, each read counted.</summary>
    private sealed class CountedRuns(FlowStepSpan span, Reads reads) : IReadOnlyList<FlowStepSpan>
    {
        public int Count => 1;

        public FlowStepSpan this[int index]
        {
            get
            {
                reads.Count++;
                return index == 0 ? span : throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        public IEnumerator<FlowStepSpan> GetEnumerator()
        {
            reads.Count++;
            yield return span;
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>A step's record whose measure does not hold is refused, naming what is wrong with the measure.</summary>
    [Fact]
    public void ARecordWhoseMeasureDoesNotHold_IsRefused()
    {
        var record = new FlowStepRecord(
            "think",
            "think",
            false,
            "Done",
            1,
            1,
            [],
            [],
            Type: "reason",
            Measure: new FlowStepMeasure(Attempts: [new FlowStepAttempt(N: 1), new FlowStepAttempt(N: 1)], Totals: new FlowStepTotals()));

        Assert.Equal("its measure: it holds one attempt's entry twice", record.Problem());
    }

    /// <summary>
    /// An amount a record holds that is no finite number is refused as the record is read, naming it - an attempt's, a part
    /// of it, an advice's - for every sum of them is exact, which only a finite number is. Red where only an amount below
    /// zero is refused (FlowStepTotals.CostProblem).
    /// </summary>
    [Fact]
    public void AnAmountThatIsNoFiniteNumber_IsRefusedAsTheRecordIsRead()
    {
        Assert.Equal("it cost Infinity USD, which is not a finite number", new FlowStepAttempt(1) { Usd = double.PositiveInfinity }.Problem());
        Assert.Equal("it cost NaN USD, which is not a finite number", new FlowStepAttempt(1) { Usd = double.NaN }.Problem());
        Assert.Equal("the part of 'model-x' cost -Infinity USD, which is not a finite number", new FlowStepPart("model-x", Usd: double.NegativeInfinity).Problem());
        Assert.Equal("its advice cost Infinity USD, which is not a finite number", new FlowStepAdvice(Usd: double.PositiveInfinity).Problem());
        Assert.Equal("it cost -1.0000 USD", new FlowStepAttempt(1) { Usd = -1 }.Problem());
    }

    /// <summary>
    /// An attempt's entry whose runs it says took seconds below zero or no finite number is refused as the record is read,
    /// naming them: the step's run time is the exact sum of its entries', which only a finite count of seconds is. Red where
    /// an entry's seconds go unread (FlowStepAttempt.Problem).
    /// </summary>
    [Fact]
    public void AnAttemptsRunSecondsBelowZeroOrNotFinite_AreRefusedAsTheRecordIsRead()
    {
        Assert.Equal("its runs took -1 seconds", new FlowStepAttempt(1, Ran: -1).Problem());
        Assert.Equal("its runs took NaN seconds", new FlowStepAttempt(1, Ran: double.NaN).Problem());
        Assert.Equal("its runs took Infinity seconds", new FlowStepAttempt(1, Ran: double.PositiveInfinity).Problem());
        Assert.Null(new FlowStepAttempt(1, Ran: 0.5).Problem());
    }

    /// <summary>
    /// A step that waits for room is timed by the cause it waited on: with one reasoning agent allowed, the second of
    /// two reason steps waits on the limit for as long as the first runs, is ready from the moment the run drew it, and
    /// the first's own run time is its attempt's. The clock moves only once the record says the second waits.
    /// </summary>
    [Fact]
    public async Task AStepThatWaitsForRoom_IsTimedByItsCause()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            maxReasoningAgents: 1
            steps:
              - name: first
                type: reason
                prompt: one.md
                outputs: one.json
              - name: second
                type: reason
                prompt: two.md
                outputs: two.json
            """);
        var runner = new Runner();
        runner.Hold("first");
        runner.On("second", FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var clock = new ManualClock(Began);
        var (harness, layout, records) = Records("r1", temp.Path, definition, clock);

        using (records)
        {
            var seen = new Seen(runner.Starts, records);
            var waiting = seen.SeenAsync(snapshot => Step(snapshot, "second").WaitsOn.SequenceEqual([FlowWaits.ReasoningAgents]));
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: seen);
            var running = coordinator.RunAsync(Token);
            await runner.StartedAsync("first");
            await waiting;

            clock.Advance(TimeSpan.FromSeconds(30));
            runner.Release("first");
            var end = await coordinator.Ends(running);

            Assert.Equal(FlowRunStatus.Done, end.Status);
        }

        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        var first = flow.Steps.Single(step => step.Step == "first").Measure!;
        var second = flow.Steps.Single(step => step.Step == "second").Measure!;

        // The first ran for the thirty seconds the second waited on the limit.
        Assert.Equal(30.0, first.Ran);
        Assert.Equal([new FlowStepWait(FlowWaits.ReasoningAgents, 30.0)], second.Waited);
        Assert.Equal(Began, second.ReadyAt);
        Assert.Null(second.WaitingOn);
    }

    /// <summary>
    /// Only what the run draws to run holds a measure, from the moment it was drawn: a step drawn once the step it depends
    /// on ended is measured from then - that step's run is never its wait - and a group, which runs nothing of its own,
    /// holds none: not its own record, nor any item's scope of it.
    /// </summary>
    [Fact]
    public async Task OnlyWhatTheRunDraws_HoldsAMeasure_FromWhenItWasDrawn()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: items
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: work
                    type: orient
            """);
        var runner = new Runner();
        runner.Hold("plan");
        var clock = new ManualClock(Began);
        var (harness, layout, records) = Records("r1", temp.Path, definition, clock);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);
            var running = coordinator.RunAsync(Token);
            await runner.StartedAsync("plan");

            clock.Advance(TimeSpan.FromMinutes(10));
            _ = runner.Release("plan", JsonNode.Parse("""{"list": ["a", "b"]}"""));

            Assert.Equal(FlowRunStatus.Done, (await coordinator.Ends(running)).Status);
        }

        var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps;

        Assert.Equal(
            [("items", false), ("items[0]", false), ("items[0].work", true), ("items[1]", false), ("items[1].work", true), ("plan", true)],
            steps.Select(step => (step.Instance, step.Measure is not null)).OrderBy(step => step.Instance, StringComparer.Ordinal));
        Assert.All(
            steps.Where(step => step.Step == "items.work"),
            step => Assert.Equal((Began.AddMinutes(10), (IReadOnlyList<FlowStepWait>?)null), (step.Measure!.ReadyAt, step.Measure.Waited)));
    }

    /// <summary>
    /// A step that asks a person is timed on its question, whole across the sessions its answer spans: the wait is one,
    /// from asked to answered. The answer lets the attempt go on where it stood - the same attempt, one entry holding both
    /// of its runs: what each spent, both run times, and how it ended after the answer.
    /// </summary>
    [Fact]
    public async Task AnAttemptThatAsksAndGoesOn_KeepsBothRunsInOneEntry()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: asker
                type: reason
                prompt: ask.md
                outputs: ask.json
            """);
        var clock = new ManualClock(Began);
        var runner = new Runner().OnAsync("asker", (run, asked) =>
        {
            run.Events.Used(new FlowTurnSpend(new AgentUsage(1000, 200, 0, 0, 0, 0), asked == 1 ? 0.25 : 0.125, Serving: "model-x"));
            clock.Advance(TimeSpan.FromSeconds(asked == 1 ? 10 : 20));

            return Task.FromResult(asked == 1
                ? FlowStepResult.Asking(new FlowQuestion(FlowQuestions.RunsOwn, "ask", "asker", "what now?", FlowQuestions.OptionsOf("ask", step: null)))
                : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        });
        var (harness, layout, records) = Records("r1", temp.Path, definition, clock);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);

            var paused = await coordinator.EndsAsync(Token);
            Assert.Equal(FlowRunStatus.Paused, paused.Status);

            var asked = coordinator.OpenQuestions.Single().Id;

            // The person answers a day later, with a text: the wait is the day, whole, and the attempt goes on.
            clock.Advance(TimeSpan.FromHours(26));
            Assert.True(coordinator.TryAnswer(asked, "idea", "do the other thing", out var refused), refused);
            var end = await coordinator.EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Done, end.Status);
        }

        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        var asker = flow.Steps.Single().Measure!;

        Assert.Equal([new FlowStepWait("q1", 93600.0)], asker.Waited);
        Assert.Equal(30.0, asker.Ran);

        var attempt = asker.Attempts!.Single();

        Assert.Equal((1, "Done", 2), (attempt.N, attempt.Outcome, attempt.Reports));
        Assert.Equal(new AgentUsage(2000, 400, 0, 0, 0, 0), attempt.Tokens);
        Assert.Equal(0.375, attempt.Usd);
        Assert.Equal(
            [new FlowStepSpan(Began, Began.AddSeconds(10)), new FlowStepSpan(Began.AddSeconds(93610), Began.AddSeconds(93630))],
            attempt.Runs);

        // The run's spend is the attempt's, both runs of it.
        Assert.Equal((2400, 0.375), (flow.Spent.Tokens, flow.Spent.Usd));
    }

    /// <summary>
    /// What a reason step's turns used is charged to its instance as it is charged to the run - the one place a token
    /// is counted - and the attempt's entry holds its own account: what served it, the effort, where a fallback moved it
    /// from, each part of its spend at the price copied as its cost was counted, the turns, the tools and the
    /// compactions. The run's spend is the sum of its instances'.
    /// </summary>
    [Fact]
    public async Task AReasonStepsTurns_AreChargedToItsInstance_WithItsOwnAccount()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var price = new FlowStepPrice("prov", "model-x", "USD", ReadOn: "2026-11-01", InputMiss: 3.0, InputHit: 0.3, Output: 15.0, CacheWrite: 3.75, CacheWrite1h: 5.0);
        var runner = new Runner().OnAsync("think", (run, _) =>
        {
            run.Events.Used(new FlowTurnSpend(new AgentUsage(1000, 500, 200, 100, 0, 2), 0.015, Serving: "model-x", Price: price, Keys: ["priceInputMiss", "priceInputHit", "priceOutput", "priceCacheWrite", "pricePerThousandSearches"]));
            return Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success) with
            {
                Attempt = new FlowStepAttempt(
                    N: 0,
                    Provider: "prov",
                    Model: "model-x",
                    Effort: "high",
                    FallbackFrom: "model-w",
                    FallbackReason: "key refused",
                    Turns: 3,
                    Tools: [new FlowStepToolUse("read", 4, 1, Denied: 1)],
                    Compactions: 1),
            });
        });
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            var end = await coordinator.EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Done, end.Status);
        }

        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        var measure = flow.Steps.Single().Measure!;
        var attempt = measure.Attempts!.Single();

        // The attempt's own spend and account.
        Assert.Equal((1, "Done", 1), (attempt.N, attempt.Outcome, attempt.Reports));
        Assert.Equal(new AgentUsage(1000, 500, 200, 100, 0, 2), attempt.Tokens);
        Assert.Equal(0.015, attempt.Usd);
        Assert.Equal(("prov", "model-x", "high"), (attempt.Provider, attempt.Model, attempt.Effort));
        Assert.Equal(("model-w", "key refused"), (attempt.FallbackFrom, attempt.FallbackReason));
        Assert.Equal([new FlowStepPart("model-x", "prov", new AgentUsage(1000, 500, 200, 100, 0, 2), 0.015, null, price)], attempt.Parts);
        Assert.Equal([new FlowStepToolUse("read", 4, 1, Denied: 1)], attempt.Tools);
        Assert.Equal((3, 1), (attempt.Turns, attempt.Compactions));

        // The run's spend is the sum of its instances'.
        Assert.Equal(1800, flow.Spent.Tokens);
        Assert.Equal(0.015, flow.Spent.Usd);
        Assert.Equal(1800, flow.Steps.Sum(step => (step.Measure?.Totals?.Tokens?.AllTokens ?? 0) + (step.Measure?.Advice?.Tokens ?? 0)));
        Assert.Equal(0.015, flow.Steps.Sum(step => (step.Measure?.Totals?.Usd ?? 0) + (step.Measure?.Advice?.Usd ?? 0)));
    }

    /// <summary>
    /// A resume completes a cut-off attempt's measure from its stored stream, charging only what its record had not: the
    /// turn the run had charged and written before the crash stays charged once, the turn past it is charged now, so
    /// the run's spend stays the sum of its instances'. The attempt's run ends where the stream ended, and the time from
    /// there to the resume is its pause - as it is for the step that stood waiting on a limit when the engine ended,
    /// whose wait on that limit ends where the run's last record did.
    /// </summary>
    [Fact]
    public async Task AResume_ChargesOnlyWhatTheRecordHadNot_AndTheCrashIsAPause()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            maxReasoningAgents: 1
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
              - name: other
                type: reason
                prompt: other.md
                outputs: other.json
                dependsOn: [tick]
              - name: tick
                type: orient
            """);
        var charged = new FlowTurnSpend(new AgentUsage(600, 100, 0, 0, 0, 0), 0.25, Serving: "model-x");
        var past = new FlowTurnSpend(new AgentUsage(250, 50, 0, 0, 0, 0), 0.125, Serving: "model-x");
        var used = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new Runner();
        var never = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner.OnAsync("think", (run, _) =>
        {
            run.Events.Used(charged);
            used.TrySetResult();
            return never.Hand();
        });
        runner.Hold("tick");
        var (harness, layout, records) = Records("r1", temp.Path, definition, new ManualClock(Began));

        using (records)
        {
            var seen = new Seen(runner.Starts, records);
            var written = seen.SeenAsync(snapshot => Step(snapshot, "tick").State == FlowInstanceState.Done
                && Step(snapshot, "other").WaitsOn.SequenceEqual([FlowWaits.ReasoningAgents])
                && Step(snapshot, "think").Measure?.Attempts?.Single().Reports == 1);
            using var engine = CancellationTokenSource.CreateLinkedTokenSource(Token);
            var session = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(Began), records: seen).RunAsync(engine.Token);
            await used.Task.WaitAsync(Bound, Token);
            runner.Release("tick");
            await written;

            // The crash: the engine's process ends, its records as its last whole writes left them.
            await engine.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.WaitAsync(Bound, Token));
        }

        var resumedAt = Began.AddHours(1);
        var (_, _, again) = Records("r1", temp.Path, definition, new ManualClock(resumedAt));

        using (again)
        {
            var account = new CutAccount(new FlowCutAttempt(new FlowStepAttempt(0, Model: "model-x", Turns: 2), [charged, past], Began.AddSeconds(5)));
            var coordinator = TestAdvice.Coordinator(
                definition,
                new Runner(),
                new RunnerFacts(),
                new ManualClock(resumedAt),
                resume: TakeUp(harness, layout, definition),
                records: again,
                streamAccount: account);
            var end = await coordinator.EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal("think", account.Asked.Single().Spelling);
        }

        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        var think = flow.Steps.Single(step => step.Step == "think").Measure!;
        var cut = think.Attempts![0];

        Assert.Equal((1, "Stopped", "the engine's process ended"), (cut.N, cut.Outcome, cut.Error));
        Assert.Equal(("model-x", 2, 2), (cut.Model, cut.Turns, cut.Reports));
        Assert.Equal(new AgentUsage(850, 150, 0, 0, 0, 0), cut.Tokens);
        Assert.Equal(0.375, cut.Usd);
        Assert.Equal([new FlowStepSpan(Began, Began.AddSeconds(5))], cut.Runs);
        Assert.Equal(3595.0, think.Paused);

        // The run's budget was charged what the cut-off attempt spent once, and its spend is the sum of its instances'.
        Assert.Equal((1000, 0.375), (flow.Spent.Tokens, flow.Spent.Usd));

        // The step that waited on the limit when the engine ended waited no longer on it than the run stood: the hour is its pause.
        var other = flow.Steps.Single(step => step.Step == "other").Measure!;
        Assert.Equal((Began, (IReadOnlyList<FlowStepWait>?)null), (other.ReadyAt, other.Waited));
        Assert.Equal(3600.0, other.Paused);
    }

    /// <summary>
    /// A run an earlier release left paused, which ended the entry of no attempt a handoff stopped, has each such attempt
    /// ended at the resume: the one the step stands stopped on, at when it stopped - since when it has waited for the resume
    /// - with the account its stream gives, nothing of it charged again and never as one a crash cut off; and the one before
    /// it, whose end nothing recorded, where it began, saying so. The attempt after them goes on as any does. Red where the
    /// resume leaves either open - each is then read as running for ever, beside the attempt that does - charges the
    /// stopped one's stream again, or says the engine's process ended.
    /// </summary>
    [Fact]
    public async Task AResume_EndsEveryAttemptAnEarlierReleaseHandedOffAndNeverEnded()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var runner = new Runner();
        _ = runner.OnAsync("think", async (run, _) =>
        {
            await runner.Starts.AskedAsync(run.Telling!.Handoff, Token);
            return FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, "handed off") with { AnswersTheStop = true };
        });
        var (harness, layout, records) = Records("r1", temp.Path, definition, new ManualClock(Began));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(Began), records: records);
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("think");
            coordinator.RequestPause("command");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        // As an earlier release left it, paused twice: no attempt it handed off ended, its own record the truth of it.
        var file = layout.OwnStepRecordFile("think");
        var left = harness.OrchestrationStore.ReadStepRecord(file)!;
        harness.OrchestrationStore.WriteStepRecord(file, left with
        {
            Attempt = 2,
            Error = null,
            FinishedAt = null,
            EndedIn = null,
            Measure = left.Measure! with
            {
                Attempts =
                [
                    new FlowStepAttempt(1, StartedAt: Began, Reports: 1, Runs: [new FlowStepSpan(Began)]),
                    new FlowStepAttempt(2, StartedAt: Began.AddMinutes(10), Reports: 1, Runs: [new FlowStepSpan(Began.AddMinutes(10))]),
                ],
                WaitingOn = [FlowWaits.Resume],
                WaitingSince = Began.AddMinutes(12),
            },
        });

        var resumedAt = Began.AddHours(1);
        var (_, _, again) = Records("r1", temp.Path, definition, new ManualClock(resumedAt));
        var spent = new FlowTurnSpend(new AgentUsage(600, 100, 0, 0, 0, 0), 0.25, Serving: "model-x");
        var account = new CutAccount(new FlowCutAttempt(new FlowStepAttempt(0, Model: "model-x", Turns: 2), [spent, spent], Began.AddMinutes(13)));

        using (again)
        {
            var end = await TestAdvice.Coordinator(
                definition,
                new Runner(),
                new RunnerFacts(),
                new ManualClock(resumedAt),
                resume: TakeUp(harness, layout, definition),
                records: again,
                streamAccount: account).EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Done, end.Status);
        }

        var asked = Assert.Single(account.Asked);
        Assert.Equal(("think", 2), (asked.Spelling, asked.Attempt));

        var flow = harness.OrchestrationStore.ReadFlow(layout)!;
        var think = flow.Steps.Single().Measure!;

        Assert.Equal(
            new (int, string?, string?, DateTimeOffset?, string?, int?)[]
            {
                (1, "Stopped", "it is over, and neither how nor when it ended was recorded", Began, null, null),
                (2, "Stopped", null, Began.AddMinutes(12), "model-x", 2),
                (3, "Done", null, resumedAt, null, null),
            },
            think.Attempts!.Select(entry => (entry.N, entry.Outcome, entry.Error, entry.FinishedAt, entry.Model, entry.Turns)));
        Assert.Equal(
            [[new FlowStepSpan(Began, Began)], [new FlowStepSpan(Began.AddMinutes(10), Began.AddMinutes(12))], [new FlowStepSpan(resumedAt, resumedAt)]],
            think.Attempts!.Select(entry => entry.Runs!));
        Assert.Equal((2880.0, 0), (think.Paused - (left.Measure!.Paused ?? 0), flow.Spent.Tokens));
    }

    /// <summary>
    /// An attempt that asked, was answered and was cut off by a crash as it went on is completed from its stream charging
    /// only the turns past what its own record was charged: the turn its first run spent, written before the answer, is
    /// never charged again, and the turn the crash kept the engine from reading is charged once - the run's spend the
    /// sum of its instances', the reserve never met by a turn counted twice.
    /// </summary>
    [Fact]
    public async Task AResume_AfterAnAnswer_ChargesOnlyTheTurnsPastTheRecord()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var charged = new FlowTurnSpend(new AgentUsage(600, 100, 0, 0, 0, 0), 0.25, Serving: "model-x");
        var past = new FlowTurnSpend(new AgentUsage(250, 50, 0, 0, 0, 0), 0.125, Serving: "model-x");
        var runner = new Runner();
        var never = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner.OnAsync("think", (run, asked) =>
        {
            if (asked > 1)
            {
                // The answer's continuation: its turn is streamed, and the engine ends before it reads it.
                return never.Hand();
            }

            run.Events.Used(charged);
            return Task.FromResult(FlowStepResult.Asking(new FlowQuestion(FlowQuestions.RunsOwn, "ask", "think", "which way?", FlowQuestions.OptionsOf("ask", step: null))));
        });
        var (harness, layout, records) = Records("r1", temp.Path, definition, new ManualClock(Began));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(Began), records: records);

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
        }

        var (_, _, answered) = Records("r1", temp.Path, definition, new ManualClock(Began.AddHours(1)));

        using (answered)
        {
            var seen = new Seen(runner.Starts, answered);
            var running = seen.SeenAsync(snapshot => Step(snapshot, "think").State == FlowInstanceState.Running);
            using var engine = CancellationTokenSource.CreateLinkedTokenSource(Token);
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(Began.AddHours(1)), resume: TakeUp(harness, layout, definition), records: seen);

            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "idea", "the left one", out var refused), refused);
            var session = coordinator.RunAsync(engine.Token);
            await running;

            // The crash, with the continuation's turn in the stream and not read.
            await engine.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.WaitAsync(Bound, Token));
        }

        var (_, _, again) = Records("r1", temp.Path, definition, new ManualClock(Began.AddHours(2)));

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(
                definition,
                new Runner(),
                new RunnerFacts(),
                new ManualClock(Began.AddHours(2)),
                resume: TakeUp(harness, layout, definition),
                records: again,
                streamAccount: new CutAccount(new FlowCutAttempt(new FlowStepAttempt(0, Model: "model-x"), [charged, past], Began.AddHours(1).AddSeconds(5)) { LaunchBeganAt = Began.AddHours(1) }));

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        var think = flow.Steps.Single().Measure!;
        var cut = think.Attempts![0];

        Assert.Equal((1, "Stopped", 2), (cut.N, cut.Outcome, cut.Reports));
        Assert.Equal(new AgentUsage(850, 150, 0, 0, 0, 0), cut.Tokens);
        Assert.Equal(0.375, cut.Usd);
        Assert.Equal([new FlowStepSpan(Began, Began), new FlowStepSpan(Began.AddHours(1), Began.AddHours(1).AddSeconds(5))], cut.Runs);
        Assert.Equal([new FlowStepWait("q1", 3600.0)], think.Waited);
        Assert.Equal(3595.0, think.Paused);
        Assert.Equal((1000, 0.375), (flow.Spent.Tokens, flow.Spent.Usd));
    }

    /// <summary>
    /// A run a build that kept no measures recorded is resumed with what it had spent carried whole beside the measures
    /// kept since (<c>spent.unmeasured</c>): its total is never lost for want of a measure, nor counted twice once one is kept.
    /// </summary>
    [Fact]
    public async Task ARunRecordedWithoutMeasures_CarriesItsSpendBesideTheMeasuresKeptSince()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: asker
                type: reason
                prompt: ask.md
                outputs: ask.json
            """);
        var runner = new Runner().OnAsync("asker", (run, asked) =>
        {
            run.Events.Used(new FlowTurnSpend(new AgentUsage(1000, 200, 0, 0, 0, 0), asked == 1 ? 0.25 : 0.125, Serving: "model-x"));

            return Task.FromResult(asked == 1
                ? FlowStepResult.Asking(new FlowQuestion(FlowQuestions.RunsOwn, "ask", "asker", "what now?", FlowQuestions.OptionsOf("ask", step: null)))
                : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        });
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
        }

        // The records as a build that kept no measures left them: the run's spend and its steps in flow.json, and no step's
        // measure.
        EarlierRelease.Flow(layout);

        foreach (var file in Directory.GetFiles(layout.Directory, OrchestratorLayout.StepRecordFileName, SearchOption.AllDirectories).Append(layout.FlowFile))
        {
            var node = JsonNode.Parse(File.ReadAllText(file))!.AsObject();

            foreach (var step in node["steps"]?.AsArray().Select(step => step!.AsObject()) ?? [node])
            {
                _ = step.Remove("measure");
            }

            File.WriteAllText(file, node.ToJsonString());
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), resume: TakeUp(harness, layout, definition), records: again);

            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "idea", "go on", out var refused), refused);
            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        var spent = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Spent;

        Assert.Equal(new FlowUnmeasuredSpend(0.25, 1200), spent.Unmeasured);
        Assert.Equal((2400, 0.375), (spent.Tokens, spent.Usd));
    }

    /// <summary>
    /// A cut-off attempt whose stream could not be read whole keeps that said on its entry: what it spent past its record
    /// is not known, never charged as nothing, and the run's dollars are not known past what was counted.
    /// </summary>
    [Fact]
    public async Task AResume_WhoseStreamDoesNotRead_SaysTheSpendIsNotKnown()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var runner = new Runner();
        runner.Hold("think");
        var (harness, layout, records) = Records("r1", temp.Path, definition, new ManualClock(Began));

        using (records)
        {
            var seen = new Seen(runner.Starts, records);
            var running = seen.SeenAsync(snapshot => Step(snapshot, "think").State == FlowInstanceState.Running);
            using var engine = CancellationTokenSource.CreateLinkedTokenSource(Token);
            var session = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(Began), records: seen).RunAsync(engine.Token);
            await running;
            await engine.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.WaitAsync(Bound, Token));
        }

        var (_, _, again) = Records("r1", temp.Path, definition, new ManualClock(Began.AddMinutes(1)));

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(
                definition,
                new Runner(),
                new RunnerFacts(),
                new ManualClock(Began.AddMinutes(1)),
                resume: TakeUp(harness, layout, definition),
                records: again,
                streamAccount: new CutAccount(FlowCutAttempt.NotRead("its stream does not read whole")));

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        var cut = flow.Steps.Single().Measure!.Attempts![0];

        const string NotKnown = "what attempt 1 of 'think' spent past its record is not known: its stream does not read whole";

        Assert.Equal(("Stopped", NotKnown), (cut.Outcome, cut.Uncounted));
        Assert.Equal((0, 0.0, NotKnown), (flow.Spent.Tokens, flow.Spent.Usd, flow.Spent.Uncounted));
    }

    /// <summary>
    /// A place a resume's start could not see past - here the cut attempt's own account, as the start completes it - is a
    /// refusal of the start: the place is raised and the session writes nothing of itself, neither its taking up nor a
    /// last record, so the run's records end where the session before left them - never a session's end written for a
    /// session that never went on.
    /// </summary>
    [Fact]
    public async Task AResume_WhoseStartMeetsAnUntoldPlace_IsRefused_WritingNothingOfItself()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var runner = new Runner();
        runner.Hold("think");
        var (harness, layout, records) = Records("r1", temp.Path, definition, new ManualClock(Began));

        using (records)
        {
            var seen = new Seen(runner.Starts, records);
            var running = seen.SeenAsync(snapshot => Step(snapshot, "think").State == FlowInstanceState.Running);
            using var engine = CancellationTokenSource.CreateLinkedTokenSource(Token);
            var session = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(Began), records: seen).RunAsync(engine.Token);
            await running;
            await engine.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.WaitAsync(Bound, Token));
        }

        var (before, _) = SpeltRun.ReadEvents(layout);
        var untold = new UntoldPathException(Path.Combine(temp.Path, "locked", "stream.jsonl"), Path.Combine(temp.Path, "locked"), "is a directory this process may not look in");
        var (_, _, again) = Records("r1", temp.Path, definition, new ManualClock(Began.AddMinutes(1)));

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(
                definition,
                new Runner(),
                new RunnerFacts(),
                new ManualClock(Began.AddMinutes(1)),
                resume: TakeUp(harness, layout, definition),
                records: again,
                streamAccount: new UntoldAccount(untold));

            Assert.Same(untold, await Assert.ThrowsAsync<UntoldPathException>(async () => await coordinator.EndsAsync(Token)));
        }

        var (after, _) = SpeltRun.ReadEvents(layout);

        Assert.Equal(
            before.Select(entry => (entry.Kind, entry.Detail)),
            after.Select(entry => (entry.Kind, entry.Detail)));
    }

    /// <summary>
    /// A machine step's attempt that a crash cut off is completed from the ledger its legs' run kept in the step's own
    /// directory: its run closes where that ledger was written, the latest time the step's own records give, and its legs
    /// are the ledger's lines, each read as the live ending reads them - with the machine's wait, each phase and its time,
    /// and the digest's counts, the lines no parser read counted over all it printed.
    /// </summary>
    [Fact]
    public async Task AResume_ClosesACutMachineStep_AtItsOwnLedgersTime_WithTheLegsItsLinesSay()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: build
            """);
        var runner = new Runner();
        runner.Hold("build");
        var (harness, layout, records) = Records("r1", temp.Path, definition, new ManualClock(Began));

        using (records)
        {
            var seen = new Seen(runner.Starts, records);
            var running = seen.SeenAsync(snapshot => Step(snapshot, "build").State == FlowInstanceState.Running);
            using var engine = CancellationTokenSource.CreateLinkedTokenSource(Token);
            var session = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(Began), records: seen).RunAsync(engine.Token);
            await runner.StartedAsync("build");
            await running;

            // The crash, with the legs' run over and its ledger written in the step's directory, before the engine read
            // the run's answer.
            await engine.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.WaitAsync(Bound, Token));
        }

        // The ledger the legs' run left, as the tool writes it, written 90 seconds into the attempt's run.
        var written = Began.AddSeconds(90);
        var directory = layout.InstanceDirectory("build", agent: null);
        var ledger = Path.Combine(directory, OrchestratorLayout.StepLedgerFileName);
        var report = LedgerReport.From(
            [
                new LegEntry { Leg = "linux", Verdict = LegVerdict.Passed, Duration = TimeSpan.FromSeconds(30) },
                new LegEntry
                {
                    Leg = "windows-gcc",
                    Verdict = LegVerdict.Failed,
                    Duration = TimeSpan.FromSeconds(90),
                    Admission = new AdmissionFact(Admitted: true, WaitedSeconds: 2.5),
                    Phases = [new PhaseRecord("configure", TimeSpan.FromSeconds(12), false), new PhaseRecord("build", TimeSpan.FromSeconds(78), false)],
                    Digest = ResultDigest.Of(
                        [
                            new Diagnostic("gcc", "error", "-Wreturn-type", "control reaches end of non-void function", "src/app.c", 41),
                            new Diagnostic("gcc", "error", "-Wunused-variable", "unused variable 'held'", "src/rows.c", 12),
                            new Diagnostic("gcc", "warning", "-Wformat", "format '%d' expects argument of type 'int'", "src/app.c", 50),
                        ],
                        [],
                        [.. Enumerable.Range(1, 60).Select(number => $"error: a stray line nobody parsed, the {number.ToString(CultureInfo.InvariantCulture)}th")]),
                },
            ],
            durationWarningFactor: 0);
        harness.FileSystem.CreateDirectory(directory);
        harness.FileSystem.WriteAllTextAtomic(ledger, report.ToJson(cancelled: false, unfinished: []) + "\n", TestContext.Current.CancellationToken);
        harness.FileSystem.SetLastWriteTimeUtc(ledger, written.UtcDateTime);

        var (_, _, again) = Records("r1", temp.Path, definition, new ManualClock(Began.AddHours(1)));

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(
                definition,
                new Runner(),
                new RunnerFacts(),
                new ManualClock(Began.AddHours(1)),
                resume: TakeUp(harness, layout, definition),
                records: again,
                streamAccount: new LedgerAccount(harness.FileSystem, layout));

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        var build = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single().Measure!;
        var cut = build.Attempts![0];

        Assert.Equal((1, "Stopped", "the engine's process ended"), (cut.N, cut.Outcome, cut.Error));
        Assert.Equal([new FlowStepSpan(Began, written)], cut.Runs);
        Assert.Equal(
            [
                new FlowStepLeg("linux", "passed", 30.0),
                new FlowStepLeg("windows-gcc", "failed", 90.0, 2.5, [new FlowStepPhase("configure", 12.0), new FlowStepPhase("build", 78.0)], 2, 1, 0, 60),
            ],
            cut.Legs);
        Assert.Equal(("Done", 2), (build.Attempts[1].Outcome, build.Attempts[1].N));
        Assert.Equal((90.0, 3510.0), (build.Ran, build.Paused));
    }

    /// <summary>
    /// A leg's count of the lines that look like errors and no parser read is every one its failing phase printed, as
    /// the digest holds and counts them - every one of three hundred.
    /// </summary>
    [Fact]
    public void ALegsUnparsedLines_AreCountedOverAllItPrinted()
    {
        var printed = 300;
        var line = LedgerReport.From(
            [
                new LegEntry
                {
                    Leg = "linux",
                    Verdict = LegVerdict.Failed,
                    Digest = ResultDigest.Of([], [], [.. Enumerable.Range(1, printed).Select(number => $"error: the {number.ToString(CultureInfo.InvariantCulture)}th")]),
                },
            ],
            durationWarningFactor: 0).Lines.Single();

        Assert.Equal(printed, line.Digest!.Unparsed.Count);
        Assert.Equal(printed, FlowStepLeg.Of(line).Unparsed);
    }

    /// <summary>
    /// A ledger an attempt before left in the step's directory is not the cut attempt's own: written before this
    /// attempt's run began, its lines are left out of the cut attempt's measure - which keeps no legs of the step's
    /// earlier attempt - and its run closes at the run's last record, as the engine closes a step that kept no record of
    /// its own.
    /// </summary>
    [Fact]
    public async Task AResume_LeavesALedgerAnAttemptBeforeLeft_OutOfTheCutAttempt()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: build
                onFailure: stop
            """);
        var runner = new Runner();
        var never = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner.OnAsync("build", (run, asked) => asked == 1
            ? Task.FromResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it did not build") with
            {
                Attempt = new FlowStepAttempt(1, Legs: [new FlowStepLeg("linux", "passed", 30.0)]),
            })
            : never.Hand());
        var (harness, layout, records) = Records("r1", temp.Path, definition, new ManualClock(Began));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(Began), records: records);

            Assert.Equal(FlowRunStatus.Failed, (await coordinator.EndsAsync(Token)).Status);
        }

        // The ledger the failed attempt's legs' run left in the step's directory, written before the next attempt began.
        var directory = layout.InstanceDirectory("build", agent: null);
        var ledger = Path.Combine(directory, OrchestratorLayout.StepLedgerFileName);
        var report = LedgerReport.From(
            [new LegEntry { Leg = "linux", Verdict = LegVerdict.Passed, Duration = TimeSpan.FromSeconds(30) }],
            durationWarningFactor: 0);
        harness.FileSystem.CreateDirectory(directory);
        harness.FileSystem.WriteAllTextAtomic(ledger, report.ToJson(cancelled: false, unfinished: []) + "\n", TestContext.Current.CancellationToken);
        harness.FileSystem.SetLastWriteTimeUtc(ledger, Began.AddSeconds(30).UtcDateTime);

        var resumedAt = Began.AddHours(1);
        var (_, _, again) = Records("r1", temp.Path, definition, new ManualClock(resumedAt));

        using (again)
        {
            var seen = new Seen(runner.Starts, again);
            var running = seen.SeenAsync(snapshot => Step(snapshot, "build").State == FlowInstanceState.Running && Step(snapshot, "build").Attempt == 2);
            using var engine = CancellationTokenSource.CreateLinkedTokenSource(Token);
            var session = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(resumedAt), resume: TakeUp(harness, layout, definition), records: seen).RunAsync(engine.Token);
            await running;

            // The crash, with the second attempt under way and the directory still holding the first attempt's ledger.
            await engine.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.WaitAsync(Bound, Token));
        }

        var (_, _, onceMore) = Records("r1", temp.Path, definition, new ManualClock(Began.AddHours(2)));

        using (onceMore)
        {
            var coordinator = TestAdvice.Coordinator(
                definition,
                new Runner(),
                new RunnerFacts(),
                new ManualClock(Began.AddHours(2)),
                resume: TakeUp(harness, layout, definition),
                records: onceMore,
                streamAccount: new LedgerAccount(harness.FileSystem, layout));

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        var build = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single().Measure!;

        Assert.Equal(["Failed", "Stopped", "Done"], build.Attempts!.Select(attempt => attempt.Outcome));
        Assert.Equal([new FlowStepLeg("linux", "passed", 30.0)], build.Attempts![0].Legs);
        Assert.Null(build.Attempts[1].Legs);
        Assert.Equal([new FlowStepSpan(resumedAt, resumedAt)], build.Attempts[1].Runs);
        Assert.Equal("the engine's process ended", build.Attempts[1].Error);
    }

    /// <summary>
    /// The time a machine step's machine holds every leg of it back is its wait on that cause, never its run: the attempt's
    /// run stops while it is held and goes on as a leg is let start, and its record says what it waits on meanwhile.
    /// </summary>
    [Fact]
    public async Task AMachineHoldingAStepsLegs_IsItsWait_NotItsRun()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
            """);
        var clock = new ManualClock(Began);
        var (harness, layout, records) = Records("r1", temp.Path, definition, clock);
        var runner = new Runner();
        var seen = new Seen(runner.Starts, records);
        runner.OnAsync("build", async (run, _) =>
        {
            var held = seen.SeenAsync(snapshot => Step(snapshot, "build").WaitsOn.SequenceEqual([FlowWaits.MachineQueue, FlowWaits.MachineRoom]));
            run.Events.Held([FlowWaits.MachineQueue, FlowWaits.MachineRoom], [new QueueAhead(DispatchClassName.Heavy, ["local/src/other"])]);
            await held;

            clock.Advance(TimeSpan.FromSeconds(40));
            var let = seen.SeenAsync(snapshot => Step(snapshot, "build").WaitsOn.Count == 0 && Step(snapshot, "build").Measure?.Attempts?.Single().Runs?.Count == 2);
            run.Events.Held([], []);
            await let;

            clock.Advance(TimeSpan.FromSeconds(20));
            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        });

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: seen);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        var build = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single().Measure!;

        Assert.Equal([new FlowStepWait(FlowWaits.MachineQueue, 40.0, [new QueueAhead(DispatchClassName.Heavy, ["local/src/other"])]), new FlowStepWait(FlowWaits.MachineRoom, 40.0)], build.Waited);
        Assert.Equal(20.0, build.Ran);
        Assert.Equal([new FlowStepSpan(Began, Began), new FlowStepSpan(Began.AddSeconds(40), Began.AddSeconds(60))], build.Attempts!.Single().Runs);
    }

    /// <summary>
    /// A machine's hold or let-go of a step's legs writes its change alone: the run's log says it by itself, and no file of
    /// the step's own is written for it - so a step held and let go n times writes bytes of its records linear in n, where its
    /// record, whose runs grow with every let-go, written whole at each came to bytes quadratic in n. The log reads back as the
    /// engine held the step: every run, the wait on the queue and every hold counted. Held 10, 20 and 30 times, for each hold
    /// and each let-go is on the disk before the next: the bytes, counted exactly, tell linear from any faster growth as soon.
    /// Red where a hold writes the step's record whole (FlowRunRecords.HeldAlone).
    /// </summary>
    [Fact]
    public async Task AStepsHoldsAndLetGoes_WriteBytesLinearInHowManyThereAre()
    {
        var measured = new Dictionary<int, long>();

        foreach (var cycles in new[] { 10, 20, 30 })
        {
            measured[cycles] = await BytesOfHoldsAsync(cycles);
        }

        _ = LinearWork.Grows(cycles => measured[cycles], 10, "the bytes of a step's records its holds and let-goes write");
    }

    /// <summary>
    /// A machine's hold or let-go of a step's legs rewrites no file of the step's own, and a resume folds each one the run's log
    /// said since it last put the step onto the step's own record: a run whose process ended while its step was held is taken up
    /// with the step's runs, waits and holds as its engine held them, never as its own record last said them. Its times fall
    /// within seconds, which a record says them to: what the log says of each hold is what the engine counted, exact - the
    /// seconds of the wait and of the run it closed - never worked out again from the record's times. Red where a hold
    /// rewrites the step's own record (FlowRunRecords.HeldAlone), a resume takes that record as it stands
    /// (FlowStepHold.Onto), or a reader works a hold's wait or run out of the record (FlowStepHold.Over).
    /// </summary>
    [Fact]
    public async Task AStepsHolds_RewriteNoFileOfItsOwn_AndAResumeFoldsThemOntoIt()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
            """);
        var clock = new ManualClock(Began);
        var (harness, layout, records) = Records("r1", temp.Path, definition, clock);
        var runner = new Runner();
        var seen = new Seen(runner.Starts, new CrashingRecords(records, _ => false, picksRun: snapshot => snapshot.Steps.FirstOrDefault(step => step.Instance == "build")?.Measure?.Holds == 3));
        runner.OnAsync("build", async (run, _) =>
        {
            clock.Advance(TimeSpan.FromSeconds(0.25));
            var held = seen.SeenAsync(snapshot => Step(snapshot, "build").Measure?.Holds == 1);
            run.Events.Held([FlowWaits.MachineQueue], [new QueueAhead(DispatchClassName.Heavy, ["local/src/other"])]);
            await held;

            clock.Advance(TimeSpan.FromSeconds(30.5));
            var let = seen.SeenAsync(snapshot => Step(snapshot, "build").Measure?.Holds == 2);
            run.Events.Held([], []);
            await let;

            clock.Advance(TimeSpan.FromSeconds(10.25));
            var again = seen.SeenAsync(snapshot => Step(snapshot, "build").Measure?.Holds == 3);
            run.Events.Held([FlowWaits.MachineRoom], []);
            await again;

            clock.Advance(TimeSpan.FromSeconds(5));
            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        });

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: seen);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        // The process ended as the third hold was written: the step's own record is as its start wrote it, and the log holds
        // its three holds.
        var own = harness.OrchestrationStore.ReadStepRecord(Directory.GetFiles(layout.Directory, OrchestratorLayout.StepRecordFileName, SearchOption.AllDirectories).Single())!;
        var logged = harness.OrchestrationStore.ReadFlowAsWritten(layout).File!.Steps.Single();

        Assert.Equal((nameof(FlowInstanceState.Running), null, 1), (own.State, own.Measure?.Holds, own.Measure?.Attempts?.Single().Runs?.Count));
        Assert.Equal((3, 10.5), (logged.Measure?.Holds, logged.Measure?.Ran));

        var taken = TakeUp(harness, layout, definition);
        var build = taken.File.Steps.Single();

        Assert.DoesNotContain(build.Instance, taken.Differing);
        Assert.Equal([FlowWaits.MachineRoom], build.WaitsOn);
        Assert.Equal(3, build.Measure!.Holds);
        Assert.Equal([new FlowStepWait(FlowWaits.MachineQueue, 30.5, [new QueueAhead(DispatchClassName.Heavy, ["local/src/other"])])], build.Measure.Waited);
        Assert.Equal([FlowWaits.MachineRoom], build.Measure.WaitingOn);
        Assert.Equal(Began.AddSeconds(41), build.Measure.WaitingSince);
        Assert.Equal([new FlowStepSpan(Began, Began.AddSeconds(0.25)), new FlowStepSpan(Began.AddSeconds(30.75), Began.AddSeconds(41))], build.Measure.Attempts!.Single().Runs);
    }

    /// <summary>
    /// A step's run time is what its engine counted, read back from the log and taken up by a resume alike, though its runs
    /// and waits began within seconds, which a record says them to. Its attempt starts half a second past a whole second; its
    /// machine holds it a quarter of a second later in the same write as a turn - the step's record whole, the wait it opens
    /// written to the second - and lets it go alone 30.5 s on; holds it on room with a turn 10.25 s later and lets it go with
    /// another 2.25 s on, the run it opens written to the second; and holds it alone 1.5 s later, where the process ends. Each
    /// attempt's entry keeps the seconds its runs took as the engine counted them, and each hold the seconds of the run and
    /// the wait it closed, so the step ran 12 s, waited 30.5 s on the queue and 2.25 s on room after the log is read and after
    /// the resume, never what its runs' times to the second sum to. Red where the entries' runs are summed again from their
    /// times (FlowStepRuns.Of), or a run a hold closed is counted from the record's times (FlowStepAttempt.Stopped).
    /// </summary>
    [Fact]
    public async Task AStepsRunTime_IsTheEnginesAfterTheLogAndAfterAResume_ThoughItsRunsBeganWithinASecond()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
            """);
        var clock = new ManualClock(Began.AddSeconds(0.5));
        var (harness, layout, records) = Records("r1", temp.Path, definition, clock);
        var runner = new Runner();
        var seen = new Seen(runner.Starts, new CrashingRecords(records, _ => false, picksRun: snapshot => snapshot.Steps.FirstOrDefault(step => step.Instance == "build")?.Measure?.Holds == 5));
        var turn = new FlowTurnSpend(new AgentUsage(100, 10, 0, 0, 0, 0), 0.25, Serving: "model-x");
        runner.OnAsync("build", async (run, _) =>
        {
            async Task HoldAsync(int n, double after, bool charged, IReadOnlyList<string> on)
            {
                clock.Advance(TimeSpan.FromSeconds(after));
                var told = seen.SeenAsync(snapshot => Step(snapshot, "build").Measure?.Holds == n);

                if (charged)
                {
                    run.Events.Used(turn);
                }

                run.Events.Held(on, []);
                await told;
            }

            await HoldAsync(1, 0.25, charged: true, [FlowWaits.MachineQueue]);
            await HoldAsync(2, 30.5, charged: false, []);
            await HoldAsync(3, 10.25, charged: true, [FlowWaits.MachineRoom]);
            await HoldAsync(4, 2.25, charged: true, []);
            await HoldAsync(5, 1.5, charged: false, [FlowWaits.MachineQueue]);
            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        });

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: seen);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        FlowStepWait[] waited = [new(FlowWaits.MachineQueue, 30.5), new(FlowWaits.MachineRoom, 2.25)];
        var logged = harness.OrchestrationStore.ReadFlowAsWritten(layout).File!.Steps.Single().Measure!;

        Assert.Equal((5, 12.0, 12.0), (logged.Holds, logged.Ran, logged.Attempts!.Single().Ran));
        Assert.Equal(waited, logged.Waited);

        var taken = TakeUp(harness, layout, definition).File.Steps.Single().Measure!;

        Assert.Equal((5, 12.0, 12.0), (taken.Holds, taken.Ran, taken.Attempts!.Single().Ran));
        Assert.Equal(waited, taken.Waited);
    }

    /// <summary>
    /// A machine's hold of a step is said alone only where it is all that changed of the step since the run's records were last
    /// told it: a turn its attempt was charged just before, which the records were not told yet, is written with it - the
    /// step's record whole, in the run's log and in its own file - never lost behind a hold the log says alone. The process
    /// ends as the hold is written, so what the records hold of the turn is what that write put. Red where a hold is said alone
    /// whatever changed of the step before it (FlowInstance.TakeHold).
    /// </summary>
    [Fact]
    public async Task AHoldAfterAChangeNotWrittenYet_IsWrittenWithIt_NeverAlone()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
            """);
        var clock = new ManualClock(Began);
        var (harness, layout, records) = Records("r1", temp.Path, definition, clock);
        var runner = new Runner();
        var seen = new Seen(runner.Starts, new CrashingRecords(records, _ => false, picksRun: snapshot => snapshot.Steps.FirstOrDefault(step => step.Instance == "build")?.Measure?.Holds == 1));
        runner.OnAsync("build", async (run, _) =>
        {
            var held = seen.SeenAsync(snapshot => Step(snapshot, "build").Measure?.Holds == 1);
            run.Events.Used(new FlowTurnSpend(new AgentUsage(100, 10, 0, 0, 0, 0), 0.25, Serving: "model-x"));
            run.Events.Held([FlowWaits.MachineQueue], []);
            await held;

            clock.Advance(TimeSpan.FromSeconds(3));
            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        });

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: seen);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        // The process ended as the hold was written: the step's own record and the log each hold the turn charged before it.
        var own = harness.OrchestrationStore.ReadStepRecord(Directory.GetFiles(layout.Directory, OrchestratorLayout.StepRecordFileName, SearchOption.AllDirectories).Single())!.Measure!;
        var logged = harness.OrchestrationStore.ReadFlowAsWritten(layout).File!.Steps.Single().Measure!;

        Assert.Equal((1, 110L, 0.25), (own.Holds, own.Totals?.Tokens?.AllTokens, own.Totals?.Usd));
        Assert.Equal((1, 110L, 0.25), (logged.Holds, logged.Totals?.Tokens?.AllTokens, logged.Totals?.Usd));
        Assert.Equal([FlowWaits.MachineQueue], logged.WaitingOn);
    }

    /// <summary>
    /// A resume passes over each hold the log said alone that the step's own record holds already: a step held and let go,
    /// whose next change - a turn charged - wrote its own record, counting both holds, and ended the process before the log
    /// took it, is taken up with its waits, its runs and its holds as that record says them, the turn among them, never with
    /// the holds folded onto it a second time. Red where a resume folds every hold since the log last put the step onto its
    /// own record, whether that record counts it or not (FlowStepHold.Onto).
    /// </summary>
    [Fact]
    public async Task AHoldTheStepsOwnRecordCountsAlready_IsPassedOverByTheResume()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
            """);
        var clock = new ManualClock(Began);
        var (harness, layout, records) = Records("r1", temp.Path, definition, clock);
        var runner = new Runner();
        var seen = new Seen(runner.Starts, new CrashingRecords(records, _ => false, picksRun: snapshot => snapshot.Steps.FirstOrDefault(step => step.Instance == "build")?.Measure?.Holds == 2));
        runner.OnAsync("build", async (run, _) =>
        {
            clock.Advance(TimeSpan.FromSeconds(0.25));
            var held = seen.SeenAsync(snapshot => Step(snapshot, "build").Measure?.Holds == 1);
            run.Events.Held([FlowWaits.MachineQueue], []);
            await held;

            clock.Advance(TimeSpan.FromSeconds(30.5));
            var let = seen.SeenAsync(snapshot => Step(snapshot, "build").Measure?.Holds == 2);
            run.Events.Held([], []);
            await let;

            clock.Advance(TimeSpan.FromSeconds(5));
            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        });

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: seen);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        // The step's next change, as its engine writes its own record first: a turn charged onto the record the log folds the
        // two holds into, written to the step's own file before the process ended, the log never told it.
        var file = Directory.GetFiles(layout.Directory, OrchestratorLayout.StepRecordFileName, SearchOption.AllDirectories).Single();
        var logged = harness.OrchestrationStore.ReadFlowAsWritten(layout).File!.Steps.Single();
        harness.OrchestrationStore.WriteStepRecord(file, logged with { Measure = logged.Measure!.Charged(1, new FlowTurnSpend(new AgentUsage(100, 10, 0, 0, 0, 0), 0.25, Serving: "model-x")) });

        var taken = TakeUp(harness, layout, definition);
        var build = taken.File.Steps.Single();

        Assert.Contains(build.Instance, taken.Differing);
        Assert.Equal((2, 110L, 0.25), (build.Measure!.Holds, build.Measure.Totals?.Tokens?.AllTokens, build.Measure.Totals?.Usd));
        Assert.Equal([new FlowStepWait(FlowWaits.MachineQueue, 30.5)], build.Measure.Waited);
        Assert.Null(build.Measure.WaitingOn);

        // The record says its runs' times to the second, and the seconds its ended run took exact.
        Assert.Equal([new FlowStepSpan(Began, Began), new FlowStepSpan(Began.AddSeconds(30), null)], build.Measure.Attempts!.Single().Runs);
        Assert.Equal(0.25, build.Measure.Attempts!.Single().Ran);
    }

    /// <summary>
    /// The bytes a run's step records - each step's own record and the run's log of its steps - are written in, for a step
    /// whose machine holds its legs and lets one start <paramref name="cycles"/> times, a second each; what the log reads back
    /// held to what the engine counted.
    /// </summary>
    private static async Task<long> BytesOfHoldsAsync(int cycles)
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
            """);
        var clock = new ManualClock(Began);
        var harness = new HarnessFactory();
        var files = new StepBytesWritten(harness.FileSystem);
        var store = new OrchestrationStore(files, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var records = new FlowRunRecords(files, store, layout, FlowRunContext.Of("r1", definition, startedAt: Began), clock);
        var runner = new Runner();
        var seen = new Seen(runner.Starts, records);
        runner.OnAsync("build", async (run, _) =>
        {
            for (var cycle = 1; cycle <= cycles; cycle++)
            {
                var held = seen.SeenAsync(snapshot => Step(snapshot, "build").Measure?.Holds == (2 * cycle) - 1);
                run.Events.Held([FlowWaits.MachineQueue], []);
                await held;

                clock.Advance(TimeSpan.FromSeconds(1));
                var let = seen.SeenAsync(snapshot => Step(snapshot, "build").Measure?.Holds == 2 * cycle);
                run.Events.Held([], []);
                await let;

                clock.Advance(TimeSpan.FromSeconds(1));
            }

            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        });

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: seen);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        var build = store.ReadSpeltFlow(layout)!.Steps.Single().Measure!;

        Assert.Equal((2 * cycles, cycles + 1, (double)cycles), (build.Holds, build.Attempts!.Single().Runs!.Count, build.Ran));
        Assert.Equal([new FlowStepWait(FlowWaits.MachineQueue, cycles)], build.Waited);
        return files.Bytes;
    }

    /// <summary>
    /// A wait on the machine's queue keeps who it waited behind, joined over the whole wait: a later telling of who stands
    /// ahead joins what came before - the class once, its tenants in the order each first stood - and the period's close
    /// folds them into the queue's entry, so a second queue wait on the same step adds to the same tenants. A telling
    /// that names no one takes none away, and a wait on another cause keeps none.
    /// </summary>
    [Fact]
    public void AWaitOnTheMachinesQueue_KeepsWhoItWaitedBehind_JoinedOverTheWait()
    {
        var measure = new FlowStepMeasure()
            .Waiting([FlowWaits.MachineQueue], Began, [new QueueAhead(DispatchClassName.Heavy, ["local/src/them"])])
            .Waiting([FlowWaits.MachineQueue], Began.AddSeconds(10), [new QueueAhead(DispatchClassName.Heavy, ["local/src/other", "local/src/them"])])
            .Waiting([FlowWaits.MachineQueue], Began.AddSeconds(20))
            .Waiting([], Began.AddSeconds(40))
            .Waiting([FlowWaits.MachineRoom], Began.AddMinutes(2), [new QueueAhead(DispatchClassName.Heavy, ["local/src/never"])])
            .Waiting([FlowWaits.MachineQueue], Began.AddMinutes(3), [new QueueAhead(DispatchClassName.Heavy, ["local/src/third"])])
            .Waiting([], Began.AddMinutes(5));

        Assert.Null(measure.Problem());

        // The queue's two waits are one entry, summed, their tenants joined in the order each first stood; the room's
        // wait, told of no one, keeps none.
        Assert.Equal(
            [
                new FlowStepWait(FlowWaits.MachineQueue, 160.0, [new QueueAhead(DispatchClassName.Heavy, ["local/src/them", "local/src/other", "local/src/third"])]),
                new FlowStepWait(FlowWaits.MachineRoom, 60.0),
            ],
            measure.Waited);
        Assert.Null(measure.WaitingAhead);
    }

    /// <summary>
    /// A machine step's legs are held while every one still to run waits at its machine and none holds a slot there: a
    /// leg that runs, or a unit of a leg let start, keeps the step running; a leg that ends no longer counts; each cause
    /// any of them waits on is said, once, in the order of the admission's stages. Who stands ahead in the machine's
    /// queue is said over every unit of the step's legs waiting in it, joined: each tenant once, in the order each first
    /// stands, and not at all where none of them waits on the queue.
    /// </summary>
    [Fact]
    public void AStepsLegs_AreHeldWhileEveryOneStillToRunWaits()
    {
        var hold = new LegStepRunner.StepHold();

        hold.Placed(["linux", "windows"]);
        Assert.Empty(hold.Held().On);

        hold.Admitting("linux", "linux", new AdmissionTold(AdmissionStage.Room));
        Assert.Empty(hold.Held().On);

        hold.Admitting("windows", "windows", new AdmissionTold(AdmissionStage.Queue, new QueueAhead(DispatchClassName.Heavy, ["local/src/them"])));
        Assert.Equal([FlowWaits.MachineQueue, FlowWaits.MachineRoom], hold.Held().On);

        hold.Admitting("windows", "windows", new AdmissionTold(AdmissionStage.Taken));
        Assert.Empty(hold.Held().On);

        hold.Ended("windows");
        Assert.Equal([FlowWaits.MachineRoom], hold.Held().On);

        // A sweep's units: one let start keeps the leg running while another waits; the leg is held once none holds a slot.
        hold.Admitting("linux", "linux", new AdmissionTold(AdmissionStage.Ended));
        hold.Admitting("linux", "linux/arm-1", new AdmissionTold(AdmissionStage.Taken));
        hold.Admitting("linux", "linux/arm-2", new AdmissionTold(AdmissionStage.Memory));
        Assert.Empty(hold.Held().On);

        hold.Admitting("linux", "linux/arm-1", new AdmissionTold(AdmissionStage.Ended));
        Assert.Equal([FlowWaits.MachineMemory], hold.Held().On);

        hold.Ended("linux");
        Assert.Empty(hold.Held().On);
    }

    /// <summary>
    /// Who stands ahead in the machine's queue is joined over every unit of the step's legs waiting in it: two units of
    /// one leg, each behind tenants the other is behind too, say the heavy class once with both tenants, in the order each
    /// first stands. It is said only while the queue holds the step back: while a unit of the leg runs nothing holds the
    /// step, and nothing is said of the unit still in line, whoever stands ahead of it, until that unit is all of the leg
    /// left waiting.
    /// </summary>
    [Fact]
    public void WhoStandsAheadInTheMachinesQueue_IsJoinedOverEveryWaitingUnit_WhileTheQueueHoldsTheStepBack()
    {
        var hold = new LegStepRunner.StepHold();

        hold.Placed(["linux"]);
        Assert.Empty(hold.Held().Ahead);

        hold.Admitting("linux", "linux/arm-1", new AdmissionTold(AdmissionStage.Queue, new QueueAhead(DispatchClassName.Heavy, ["local/src/them"])));
        hold.Admitting("linux", "linux/arm-2", new AdmissionTold(AdmissionStage.Queue, new QueueAhead(DispatchClassName.Heavy, ["local/src/other", "local/src/them"])));
        Assert.Equal([new QueueAhead(DispatchClassName.Heavy, ["local/src/them", "local/src/other"])], hold.Held().Ahead);

        hold.Admitting("linux", "linux/arm-1", new AdmissionTold(AdmissionStage.Taken));
        Assert.Empty(hold.Held().On);
        Assert.Empty(hold.Held().Ahead);

        hold.Admitting("linux", "linux/arm-1", new AdmissionTold(AdmissionStage.Ended));
        Assert.Equal([FlowWaits.MachineQueue], hold.Held().On);
        Assert.Equal([new QueueAhead(DispatchClassName.Heavy, ["local/src/other", "local/src/them"])], hold.Held().Ahead);

        hold.Admitting("linux", "linux/arm-2", new AdmissionTold(AdmissionStage.Taken));
        Assert.Empty(hold.Held().Ahead);
    }

    /// <summary>
    /// The engine is told what holds a step's legs back only as that changes, and each telling is a record of the step's:
    /// while a unit of a sweep's leg runs, the standing of a unit of it still in line changing - the units ahead of it
    /// arriving or leaving - tells the engine nothing, for nothing that holds the step changed; once the running unit ends
    /// and the queue holds the step, it is told, with who stands ahead then, and told again as the waiting unit starts.
    /// </summary>
    [Fact]
    public void AStandingChangingBehindAUnitThatRuns_TellsTheEngineNothing()
    {
        var events = new ToldHolds();
        var watch = new LegStepRunner.StepWatch(events);

        watch.Placed([new LegPlace("linux", InACopy: false)]);
        watch.Admitting("linux", "linux/arm-1", new AdmissionTold(AdmissionStage.Taken));
        watch.Admitting("linux", "linux/arm-2", new AdmissionTold(AdmissionStage.Queue, new QueueAhead(DispatchClassName.Heavy, ["local/src/them", "local/src/other"])));
        watch.Admitting("linux", "linux/arm-2", new AdmissionTold(AdmissionStage.Queue, new QueueAhead(DispatchClassName.Heavy, ["local/src/other"])));
        watch.Admitting("linux", "linux/arm-1", new AdmissionTold(AdmissionStage.Ended));
        watch.Admitting("linux", "linux/arm-2", new AdmissionTold(AdmissionStage.Taken));

        Assert.Equal([$"held on {FlowWaits.MachineQueue}, behind heavy: local/src/other", "a leg runs"], events.Told);
    }

    /// <summary>What a step's legs told the engine of what holds them back, in the words a test reads them in; nothing else.</summary>
    private sealed class ToldHolds : IFlowRunEvents
    {
        /// <summary>Each telling, in order.</summary>
        public List<string> Told { get; } = [];

        public void LegPlaced(string leg, bool inACopy)
        {
        }

        public void EveryLegPlaced()
        {
        }

        public void LegCopyMade(string leg)
        {
        }

        public void LegEnded(string leg)
        {
        }

        public void Used(FlowTurnSpend turn)
        {
        }

        public void Held(IReadOnlyList<string> on, IReadOnlyList<QueueAhead> ahead)
            => Told.Add(on.Count == 0
                ? "a leg runs"
                : $"held on {string.Join(", ", on)}{string.Concat(ahead.Select(standing => $", behind {QueueReports.NameOf(standing.Class)}: {string.Join(", ", standing.Tenants)}"))}");

        public void HandoffTaken()
        {
        }

        public void PlanToldTaken()
        {
        }
    }

    /// <summary>
    /// A failed attempt that the engine runs again carries its backoff on its own entry: the wait is the failed
    /// attempt's ending's, and the next attempt's entry follows it.
    /// </summary>
    [Fact]
    public async Task AFailedAttemptTheEngineRunsAgain_CarriesItsBackoff()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: machine
                type: orient
            """);
        var runner = new Runner().On("machine", attempt => attempt == 1
            ? FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, "it did not finish")
            : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            var end = await coordinator.EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Done, end.Status);
        }

        var machine = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single().Measure!;

        Assert.Equal(2, machine.Attempts!.Count);
        Assert.Equal("Failed", machine.Attempts[0].Outcome);
        Assert.Equal(0.0, machine.Attempts[0].RetryAfter);
        Assert.Null(machine.Attempts[1].RetryAfter);
        Assert.Equal("Done", machine.Attempts[1].Outcome);
    }

    /// <summary>
    /// Each failed attempt keeps what its own ending gave, as the engine ends it: the first error its red entries' digests
    /// read - the first attempt's its own, never the last attempt's, read from the typed digests though each entry hands
    /// its reader the whole log alone - the one line each red entry's digest says first, with which entry it is of, one that
    /// says none left out, so the record reads back - and the question raised while it was the step's own:
    /// none for the attempt the engine ran again, the person's for the one whose failure paused the step, kept on its
    /// entry once the question is answered. What the step's red entries say first is the last attempt's that has them, the
    /// output it holds that attempt's. Red where an earlier one's is read (FlowStepMeasure.RedFirsts).
    /// </summary>
    [Fact]
    public async Task EachFailedAttempt_KeepsItsOwnFirstError_AndTheQuestionItsEndingRaised()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: machine
                type: orient
                retries: 1
                onFailure: pause
            """);
        static FlowStepResult Red(string code, string file)
            => FlowStepResult.Ended(
                passed: false,
                HarnessExit.Incomplete,
                "it did not finish",
                new JsonObject
                {
                    ["passed"] = false,
                    ["red"] = new JsonArray(
                        new JsonObject { ["leg"] = "linux", ["tail"] = new JsonArray("boom"), ["digest"] = null },
                        new JsonObject { ["leg"] = "windows", ["tail"] = new JsonArray($"{file}(3): error {code}: no"), ["digest"] = null }),
                }) with
            {
                RedDigests = [null, ResultDigest.Of([new Diagnostic("msbuild", "error", code, "no", file, 3)], [], [])],
            };
        var runner = new Runner().On("machine", attempt => attempt == 1 ? Red("CS1002", "src/a.cs") : Red("CS0103", "src/b.cs"));
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            var end = await coordinator.EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Paused, end.Status);
            var asked = Assert.Single(coordinator.OpenQuestions);
            Assert.Equal(("q1", "failure"), (asked.Id, asked.Kind));

            // A retry answered runs a third attempt, which fails past its retries and asks again: q1 is answered, q2 open.
            Assert.True(coordinator.TryAnswer(asked.Id, "retry", null, out var problem), problem);
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
        }

        var machine = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single();

        Assert.Equal("q2", machine.Question);
        Assert.Equal(
            [
                (1, "Failed", "d1 CS1002 src/a.cs 3", "1: msbuild CS1002 src/a.cs(3): no", (string?)null),
                (2, "Failed", "d1 CS0103 src/b.cs 3", "1: msbuild CS0103 src/b.cs(3): no", "q1"),
                (3, "Failed", "d1 CS0103 src/b.cs 3", "1: msbuild CS0103 src/b.cs(3): no", "q2"),
            ],
            machine.Measure!.Attempts!.Select(attempt => (
                attempt.N,
                attempt.Outcome!,
                $"{attempt.FirstError!["item"]} {attempt.FirstError["code"]} {attempt.FirstError["file"]} {attempt.FirstError["line"]}",
                string.Join('|', attempt.RedFirsts!.Select(first => $"{first.Entry}: {first.Said}")),
                attempt.Question)));
        Assert.Equal([(1, "msbuild CS0103 src/b.cs(3): no")], machine.Measure.RedFirsts!.Select(first => (first.Entry, first.Said)));
    }

    /// <summary>
    /// What an attempt says first of its red entries names each entry once, in the output's order from 0: an attempt that
    /// names one before the first, twice, or after a later one is refused as no measure of a step.
    /// </summary>
    [Fact]
    public void TheFirstErrorsOfAnAttempt_NameTheirEntriesInOrder()
    {
        static string? Problem(params int[] entries)
            => new FlowStepAttempt(1, RedFirsts: [.. entries.Select(entry => new FlowStepRedFirst(entry, "no x"))]).Problem();

        Assert.Null(Problem());
        Assert.Null(Problem(0, 2));
        Assert.Equal("the first error of its red entry -1 is out of the entries' order, which begins at 0", Problem(-1));
        Assert.Equal("the first error of its red entry 2 is out of the entries' order, which begins at 0", Problem(0, 2, 2));
        Assert.Equal("the first error of its red entry 1 is out of the entries' order, which begins at 0", Problem(2, 1));
    }

    /// <summary>
    /// A runner that throws an exception the engine did not expect ends the step 70, and the attempt's measure entry
    /// keeps the exception's own record: its type, its message, the stack with each frame's file and line.
    /// </summary>
    [Fact]
    public async Task ARunnerThatThrows_ItsAttemptKeepsTheExceptionRecord()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: broke
                type: orient
            """);
        var runner = new Runner().OnAsync("broke", (_, _) => throw new InvalidOperationException("the runner broke"));
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            var end = await coordinator.EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Failed, end.Status);
        }

        var broke = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single().Measure!;
        var attempt = broke.Attempts!.Single();

        Assert.Equal("Failed", attempt.Outcome);
        Assert.NotNull(attempt.Exception);
        Assert.Equal("System.InvalidOperationException", attempt.Exception.Type);
        Assert.Equal("the runner broke", attempt.Exception.Message);
        Assert.Contains(attempt.Exception.Stack, frame => frame.Text.Contains(nameof(FlowStepMeasureTests), StringComparison.Ordinal));
    }

    /// <summary>
    /// A runner that raises an end of this tool's in a defect's code (70), carrying no cause, ends the step 70 as every
    /// defect does, and the attempt's measure entry keeps its record - its type, its words, its stack - as a crash's: the
    /// one reader of an end reads it as the defect it is wherever it is raised (KnownCauses.Meaning), so the step's reader
    /// never takes it for a refusal by its type alone (FlowStepResult.Raised). Red where it does: a refusal that carries
    /// no cause keeps no record.
    /// </summary>
    [Fact]
    public async Task ARunnerThatRaisesAnEndInADefectsCode_ItsAttemptKeepsItsRecord_AsEveryDefectsIsKept()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: broke
                type: orient
            """);
        var runner = new Runner().OnAsync("broke", (_, _) => throw new HarnessException(HarnessExit.InternalError, "the fold went through and recorded no write"));
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            var end = await coordinator.EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Failed, end.Status);
        }

        var attempt = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single().Measure!.Attempts!.Single();

        Assert.Equal(("Failed", HarnessExit.InternalError), (attempt.Outcome, attempt.Exit));
        Assert.NotNull(attempt.Exception);
        Assert.Equal(("DssHarness.Core.Results.HarnessException", "the fold went through and recorded no write"), (attempt.Exception.Type, attempt.Exception.Message));
        Assert.Empty(attempt.Exception.Causes);
        Assert.Contains(attempt.Exception.Stack, frame => frame.Text.Contains(nameof(FlowStepMeasureTests), StringComparison.Ordinal));
    }

    /// <summary>
    /// A runner that refuses for a cause - a refusal carrying what caused it - ends the step with the refusal's code, and
    /// the attempt's measure entry keeps the refusal's record with the cause nested under it, as a crash keeps its own; a
    /// refusal that carries no cause keeps none.
    /// </summary>
    [Fact]
    public async Task ARunnerThatRefusesForACause_ItsAttemptKeepsTheRefusalsRecord_WithItsCause()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: refused
                type: orient
            """);
        var cause = new IOException("There is not enough space on the disk.");
        var runner = new Runner().OnAsync("refused", (_, _) => throw new HarnessException(HarnessExit.CommandFailed, "the step could not write its output", cause));
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records);
            _ = await coordinator.EndsAsync(Token);
        }

        var attempt = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single().Measure!.Attempts!.First();

        Assert.Equal(HarnessExit.CommandFailed, attempt.Exit);
        Assert.NotNull(attempt.Exception);
        Assert.Equal(("DssHarness.Core.Results.HarnessException", "the step could not write its output"), (attempt.Exception.Type, attempt.Exception.Message));
        Assert.Equal(("System.IO.IOException", "There is not enough space on the disk."), (attempt.Exception.Causes.Single().Type, attempt.Exception.Causes.Single().Message));
        Assert.Null(FlowStepResult.Refused(new HarnessException(HarnessExit.CommandFailed, "no cause")).Thrown);
    }

    /// <summary>Parses a definition, refusing a file that does not read: these tests run one that does.</summary>
    private static WorkflowDefinition Parse(string text)
        => WorkflowFileParser.Parse("workflows/flow/flow.yml", text);

    /// <summary>The snapshot's record of <paramref name="instance"/>.</summary>
    private static FlowSnapshotStep Step(FlowSnapshot snapshot, string instance)
        => snapshot.Steps.Single(step => step.Instance == instance);

    /// <summary>The run's records in a directory of their own, timed by <paramref name="clock"/> where one is given.</summary>
    private static (HarnessFactory Harness, OrchestratorLayout Layout, FlowRunRecords Records) Records(string run, string directory, WorkflowDefinition definition, TimeProvider? clock = null)
    {
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(directory, directory), run);
        return (harness, layout, new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of(run, definition, startedAt: Began), clock));
    }

    /// <summary>What a run left, taken up: the records read, reconciled, and handed back.</summary>
    private static FlowResumeState TakeUp(HarnessFactory harness, OrchestratorLayout layout, WorkflowDefinition definition)
        => new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);

    /// <summary>The runners a workflow names, as a test answers them.</summary>
    private sealed class RunnerFacts : IFlowRunnerFacts
    {
        /// <inheritdoc/>
        public bool WritesTree(string runner) => false;
    }

    /// <summary>The account of a cut-off step's stored stream, as a test writes it.</summary>
    private sealed class CutAccount(FlowCutAttempt cut) : IFlowStreamAccount
    {
        /// <summary>Every run the account was asked of, in order.</summary>
        public List<FlowStepRun> Asked { get; } = [];

        /// <inheritdoc/>
        public string? Account(FlowStepRun run) => null;

        /// <inheritdoc/>
        public Task<FlowCutAttempt?> AttemptOf(FlowStepRun run, CancellationToken cancellationToken)
        {
            Asked.Add(run);
            return Task.FromResult<FlowCutAttempt?>(cut);
        }
    }

    /// <summary>The account of a cut-off step whose stored stream lies past a place the walk could not see past.</summary>
    private sealed class UntoldAccount(UntoldPathException untold) : IFlowStreamAccount
    {
        /// <inheritdoc/>
        public string? Account(FlowStepRun run) => null;

        /// <inheritdoc/>
        public Task<FlowCutAttempt?> AttemptOf(FlowStepRun run, CancellationToken cancellationToken)
            => Task.FromException<FlowCutAttempt?>(untold);
    }

    /// <summary>The account of a cut-off machine step, read from its step directory's ledger as the leg runner reads it.</summary>
    private sealed class LedgerAccount(IFileSystem fileSystem, OrchestratorLayout layout) : IFlowStreamAccount
    {
        /// <inheritdoc/>
        public string? Account(FlowStepRun run) => null;

        /// <inheritdoc/>
        public Task<FlowCutAttempt?> AttemptOf(FlowStepRun run, CancellationToken cancellationToken)
            => Task.FromResult(LegStepRunner.CutAccountOf(fileSystem, layout, run));
    }

    /// <summary>
    /// A disk that counts the bytes written to a run's step records - each step's own record (<see cref="OrchestratorLayout.StepRecordFileName"/>)
    /// and the run's log of its steps (<see cref="OrchestratorLayout.StepsFileName"/>) - whether written whole or appended to.
    /// </summary>
    private sealed class StepBytesWritten(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        private long _bytes;

        /// <summary>The bytes written to the step records so far.</summary>
        public long Bytes => Interlocked.Read(ref _bytes);

        /// <inheritdoc/>
        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
            => base.WriteAtomic(path, Counted(path, write), cancellationToken);

        /// <inheritdoc/>
        public override void WriteAtomicIntoExisting(string path, Action<Stream> write, CancellationToken cancellationToken)
            => base.WriteAtomicIntoExisting(path, Counted(path, write), cancellationToken);

        /// <inheritdoc/>
        public override IAppendFile OpenForAppend(string path) => Counted(path, base.OpenForAppend(path));

        /// <inheritdoc/>
        public override IAppendFile OpenExistingForAppend(string path) => Counted(path, base.OpenExistingForAppend(path));

        /// <summary>Whether <paramref name="path"/> is a step record.</summary>
        private static bool Counts(string path)
            => Path.GetFileName(path) is var name
                && (string.Equals(name, OrchestratorLayout.StepRecordFileName, StringComparison.Ordinal) || string.Equals(name, OrchestratorLayout.StepsFileName, StringComparison.Ordinal));

        /// <summary><paramref name="write"/>, its bytes counted where <paramref name="path"/> is a step record.</summary>
        private Action<Stream> Counted(string path, Action<Stream> write)
            => !Counts(path) ? write : stream =>
            {
                using var held = new MemoryStream();
                write(held);
                _ = Interlocked.Add(ref _bytes, held.Length);
                held.Position = 0;
                held.CopyTo(stream);
            };

        /// <summary><paramref name="file"/>, each append counted where <paramref name="path"/> is a step record.</summary>
        private IAppendFile Counted(string path, IAppendFile file) => Counts(path) ? new Appends(file, this) : file;

        /// <summary>A file of lines whose appends are counted.</summary>
        private sealed class Appends(IAppendFile file, StepBytesWritten counts) : IAppendFile
        {
            /// <inheritdoc/>
            public long Length => file.Length;

            /// <inheritdoc/>
            public void ReadExactlyAt(long position, Span<byte> buffer) => file.ReadExactlyAt(position, buffer);

            /// <inheritdoc/>
            public void TruncateTo(long length) => file.TruncateTo(length);

            /// <inheritdoc/>
            public void AppendFlushed(ReadOnlySpan<byte> bytes)
            {
                _ = Interlocked.Add(ref counts._bytes, bytes.Length);
                file.AppendFlushed(bytes);
            }

            /// <inheritdoc/>
            public void Append(ReadOnlySpan<byte> bytes)
            {
                _ = Interlocked.Add(ref counts._bytes, bytes.Length);
                file.Append(bytes);
            }

            /// <inheritdoc/>
            public void Flush() => file.Flush();

            /// <inheritdoc/>
            public void Dispose() => file.Dispose();
        }
    }

    /// <summary>A run's records written as the engine writes them, telling a test the first snapshot that holds what it waits for.</summary>
    /// <param name="starts">The starts of the run's runner, which hold each wait (<see cref="Runner.Starts"/>).</param>
    /// <param name="records">The records written through.</param>
    private sealed class Seen(StepStarts starts, IFlowRecords records) : RecordsOver(records)
    {
        private readonly List<(Func<FlowSnapshot, bool> Holds, TaskCompletionSource<FlowSnapshot> Seen)> _waits = [];

        /// <summary>The first snapshot written after this call that <paramref name="holds"/> holds of, held by the starts of the run's runner (<see cref="StepStarts"/>).</summary>
        /// <param name="holds">What the snapshot holds.</param>
        /// <param name="said">What the snapshot holds, as the call spelt it.</param>
        public RunWait<FlowSnapshot> SeenAsync(Func<FlowSnapshot, bool> holds, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(holds))] string said = "")
        {
            var seen = new TaskCompletionSource<FlowSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);

            lock (_waits)
            {
                _waits.Add((holds, seen));
            }

            return starts.Written(seen.Task, said);
        }

        /// <inheritdoc/>
        public override void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            base.Write(kind, snapshot, instance, from, to, attempt, detail);
            snapshot = snapshot.Said();

            lock (_waits)
            {
                foreach (var (_, seen) in _waits.Where(wait => Holds(wait.Holds, snapshot)))
                {
                    _ = seen.TrySetResult(snapshot);
                }
            }
        }

        // A snapshot that does not hold the step a test asks of yet holds nothing it waits for.
        private static bool Holds(Func<FlowSnapshot, bool> holds, FlowSnapshot snapshot)
        {
            try
            {
                return holds(snapshot);
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// A tool use whose counts cannot be is said wrong with its calls by their count's word, as every message says a count of
    /// times - and a count of calls below one, which no call made, as the number the record holds, which no word says.
    /// </summary>
    [Theory]
    [InlineData(1, 2, 0, "the tool 'read' was called once, 2 of them failing and 0 denied")]
    [InlineData(2, 3, 1, "the tool 'read' was called twice, 3 of them failing and 1 denied")]
    [InlineData(3, 4, 0, "the tool 'read' was called 3 times, 4 of them failing and 0 denied")]
    [InlineData(0, 1, 0, "the tool 'read' was called 0 times, 1 of them failing and 0 denied")]
    [InlineData(-1, 0, 0, "the tool 'read' was called -1 times, 0 of them failing and 0 denied")]
    public void AToolUseThatCannotBe_SaysItsCallsByTheirWord(int calls, int failed, int denied, string said)
        => Assert.Equal(said, new FlowStepToolUse("read", calls, failed, denied).Problem());

    /// <summary>A runner that answers each step as its test scripted it, holding a step open until the test completes it.</summary>
    private sealed class Runner : IFlowStepRunner, IHoldsStepStarts
    {
        private readonly Dictionary<string, Func<FlowStepRun, int, Task<FlowStepResult>>> _scripts = new(StringComparer.Ordinal);
        private readonly Dictionary<string, StepStarts.Gate<FlowStepResult>> _held = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _asked = new(StringComparer.Ordinal);
        private readonly StepStarts _begun = new();

        /// <summary>Answers <paramref name="step"/> with one result, every time it is asked.</summary>
        public Runner On(string step, FlowStepResult result)
        {
            _scripts[step] = (_, _) => Task.FromResult(result);
            return this;
        }

        /// <summary>Answers <paramref name="step"/> by how often it has run, from 1.</summary>
        public Runner On(string step, Func<int, FlowStepResult> script)
        {
            _scripts[step] = (_, asked) => Task.FromResult(script(asked));
            return this;
        }

        /// <summary>Answers <paramref name="step"/> from its run and how often it has run, from 1.</summary>
        public Runner OnAsync(string step, Func<FlowStepRun, int, Task<FlowStepResult>> script)
        {
            _scripts[step] = script;
            return this;
        }

        /// <summary>Holds <paramref name="step"/> open until the test completes it.</summary>
        public void Hold(string step)
            => _held[step] = new StepStarts.Gate<FlowStepResult>(_begun);

        /// <summary>Completes a held <paramref name="step"/> as passed, with <paramref name="output"/> where one is given.</summary>
        public bool Release(string step, JsonNode? output = null)
            => _held[step].TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: output));

        /// <summary>Completes once <paramref name="step"/> was asked once, at once where it already was, failing as soon as the session it waits in ended without it (<see cref="StepStarts"/>).</summary>
        public RunWait<string> StartedAsync(string step)
            => _begun.WaitAsync(step);

        /// <inheritdoc/>
        public StepStarts Starts => _begun;

        /// <inheritdoc/>
        public async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            int asked;
            var held = _held.GetValueOrDefault(run.Step.Name);
            var script = _scripts.GetValueOrDefault(run.Step.Name, (_, _) => Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)));

            lock (_begun)
            {
                asked = _asked[run.Step.Name] = _asked.GetValueOrDefault(run.Step.Name) + 1;
                _begun.Made(run.Step.Name);
            }

            var answer = held is not null ? held.Hand(cancellationToken) : script(run, asked).WaitAsync(cancellationToken);

            return await answer;
        }

        /// <inheritdoc/>
        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken)
            => Task.FromResult<string?>(null);
    }
}
