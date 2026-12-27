using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Configuration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// A cost counted from a request's usage at its model's prices, with no number of the tool's own: each kind of token
/// at that kind's price per million, a large prompt at its own prices, each search at the provider's thousand - and a
/// kind that holds no price is unknown, never zero, said naming the keys that would fill it.
/// </summary>
public sealed class AgentPricesTests
{
    /// <summary>One model with the flat prices the shipped GLM holds, for the arithmetic.</summary>
    private static readonly AgentModelConfig Glm = new()
    {
        Code = "glm-5.3",
        Name = "GLM 5.3",
        Tiers = ["balanced"],
        Efforts = ["low", "high", "max"],
        ContextTokens = 1_000_000,
        MaxOutputTokens = 131_072,
        PriceInputMiss = 1.4,
        PriceInputHit = 0.26,
        PriceOutput = 4.4,
    };

    /// <summary>Haiku's shape: a flat set and a large-prompt set over 100,000 tokens.</summary>
    private static readonly AgentModelConfig Haiku = new()
    {
        Code = "claude-haiku-5-5",
        Name = "Claude Haiku 5.5",
        Tiers = ["fast"],
        Efforts = ["low", "medium", "high", "xhigh", "max"],
        ContextTokens = 1_000_000,
        MaxOutputTokens = 128_000,
        PriceInputMiss = 0.1,
        PriceInputHit = 0.01,
        PriceOutput = 0.5,
        PriceCacheWrite = 0.125,
        LargePrompt = new LargePromptPrices { OverTokens = 100_000, PriceInputMiss = 0.5, PriceInputHit = 0.05, PriceOutput = 2.5 },
    };

    private static AgentProviderConfig Provider(AgentModelConfig model, double? searches = null, string currency = "USD")
        => new() { Name = "zai", Type = "zai", Api = "https://api", ApiKeyNames = ["KEY"], Client = "glm", Currency = currency, ReadOn = "2026-10-12", PricePerThousandSearches = searches, Models = [model] };

    /// <summary>Each kind of token is counted at that kind's price per million: input, cache read, output.</summary>
    [Fact]
    public void EachKindOfToken_IsCountedAtItsOwnPrice()
    {
        Assert.Equal(
            2_000_000 / 1_000_000.0 * 1.4 + 500_000 / 1_000_000.0 * 0.26 + 100_000 / 1_000_000.0 * 4.4,
            AgentPrices.CostOf(Provider(Glm), Glm, new AgentUsage(InputTokens: 2_000_000, OutputTokens: 100_000, CacheReadTokens: 500_000, CacheWriteTokens: 0, CacheWrite1hTokens: 0, Searches: 0)));
    }

    /// <summary>
    /// A prompt over the model's own bound is priced by the large-prompt entry, one request at a time - the prompt
    /// counted from the request's own usage as the provider counts it: input, cache writes and cache reads together,
    /// so a request whose cache reads take it over the bound is a large one. At the bound exactly it is not over it.
    /// </summary>
    [Fact]
    public void APromptOverTheModelsOwnBound_IsPricedByTheLargePromptEntry()
    {
        var under = AgentPrices.CostOf(Provider(Haiku), Haiku, new AgentUsage(InputTokens: 50_000, OutputTokens: 10_000, CacheReadTokens: 0, CacheWriteTokens: 0, CacheWrite1hTokens: 0, Searches: 0));
        var over = AgentPrices.CostOf(Provider(Haiku), Haiku, new AgentUsage(InputTokens: 150_000, OutputTokens: 10_000, CacheReadTokens: 0, CacheWriteTokens: 0, CacheWrite1hTokens: 0, Searches: 0));
        var atTheBound = AgentPrices.CostOf(Provider(Haiku), Haiku, new AgentUsage(InputTokens: 100_000, OutputTokens: 10_000, CacheReadTokens: 0, CacheWriteTokens: 0, CacheWrite1hTokens: 0, Searches: 0));
        var byItsCache = AgentPrices.CostOf(Provider(Haiku), Haiku, new AgentUsage(InputTokens: 10_000, OutputTokens: 10_000, CacheReadTokens: 95_000, CacheWriteTokens: 0, CacheWrite1hTokens: 0, Searches: 0));

        // Under: 50k at 0.1, 10k at 0.5. Over: the same request at the large-prompt prices.
        Assert.Equal(50_000 / 1_000_000.0 * 0.1 + 10_000 / 1_000_000.0 * 0.5, under);
        Assert.Equal(150_000 / 1_000_000.0 * 0.5 + 10_000 / 1_000_000.0 * 2.5, over);
        Assert.Equal(100_000 / 1_000_000.0 * 0.1 + 10_000 / 1_000_000.0 * 0.5, atTheBound);
        Assert.Equal(10_000 / 1_000_000.0 * 0.5 + 95_000 / 1_000_000.0 * 0.05 + 10_000 / 1_000_000.0 * 2.5, byItsCache);
    }

    /// <summary>
    /// A large prompt using a kind of token its large-prompt set has no price for is unknown, never priced at the
    /// flat price, which would count it short: said naming the large-prompt key that would fill it.
    /// </summary>
    [Fact]
    public void ALargePromptUsingAKindItsSetHasNoPriceFor_IsUnknown()
    {
        // Haiku's large-prompt set here prices no cache write, while its flat set does.
        var usage = new AgentUsage(InputTokens: 150_000, OutputTokens: 10_000, CacheReadTokens: 0, CacheWriteTokens: 1_000, CacheWrite1hTokens: 0, Searches: 0);

        Assert.Null(AgentPrices.CostOf(Provider(Haiku), Haiku, usage));
        Assert.Equal("no price for 'claude-haiku-5-5' (providers 'zai', model 'claude-haiku-5-5': largePrompt.priceCacheWrite)", AgentPrices.UnknownOf(Provider(Haiku), Haiku, usage));
    }

    /// <summary>
    /// A cache write kept an hour is counted at its own price, apart from one kept five minutes: the Claude API bills the
    /// two apart, and counted as the other the budget would be short. A model with no price for it is unknown where a
    /// request wrote one; the hour-long writes are part of the prompt a large-prompt price is chosen by.
    /// </summary>
    [Fact]
    public void AnHourLongCacheWrite_IsCountedAtItsOwnPrice_AndUnknownWhereThereIsNone()
    {
        var fable = new AgentModelConfig
        {
            Code = "claude-fable-5-1",
            Name = "Claude Fable 5.1",
            Tiers = ["best"],
            Efforts = ["low", "medium", "high", "xhigh", "max"],
            ContextTokens = 1_000_000,
            MaxOutputTokens = 128_000,
            PriceInputMiss = 10,
            PriceInputHit = 0.25,
            PriceOutput = 50,
            PriceCacheWrite = 12.5,
            PriceCacheWrite1h = 20,
        };
        var both = new AgentUsage(InputTokens: 0, OutputTokens: 0, CacheReadTokens: 0, CacheWriteTokens: 1_000_000, CacheWrite1hTokens: 500_000, Searches: 0);

        Assert.Equal(1_000_000 / 1_000_000.0 * 12.5 + 500_000 / 1_000_000.0 * 20, AgentPrices.CostOf(Provider(fable), fable, both));

        var hour = new AgentUsage(InputTokens: 100, OutputTokens: 0, CacheReadTokens: 0, CacheWriteTokens: 0, CacheWrite1hTokens: 100, Searches: 0);

        Assert.Null(AgentPrices.CostOf(Provider(Glm), Glm, hour));
        Assert.Equal("no price for 'glm-5.3' (providers 'zai', model 'glm-5.3': priceCacheWrite1h)", AgentPrices.UnknownOf(Provider(Glm), Glm, hour));

        var large = new AgentUsage(InputTokens: 1_000, OutputTokens: 0, CacheReadTokens: 0, CacheWriteTokens: 0, CacheWrite1hTokens: 150_000, Searches: 0);

        Assert.Equal(
            "no price for 'claude-haiku-5-5' (providers 'zai', model 'claude-haiku-5-5': largePrompt.priceCacheWrite1h)",
            AgentPrices.UnknownOf(Provider(Haiku), Haiku, large));
    }

    /// <summary>Each search is counted at the provider's price for a thousand of them.</summary>
    [Fact]
    public void EachSearch_IsCountedAtTheProvidersThousand()
    {
        var provider = Provider(Glm, searches: 10);

        Assert.Equal(2 / 1000.0 * 10, AgentPrices.CostOf(provider, Glm, new AgentUsage(InputTokens: 0, OutputTokens: 0, CacheReadTokens: 0, CacheWriteTokens: 0, CacheWrite1hTokens: 0, Searches: 2)));
    }

    /// <summary>A model with no price for a kind the request used is unknown, never zero, said naming the keys to fill.</summary>
    [Fact]
    public void AModelWithNoPriceForAKind_IsUnknownNeverZero_SaidNamingTheKeys()
    {
        // GLM holds no cache-write price: a request that wrote a cache is unknown.
        var usage = new AgentUsage(InputTokens: 100, OutputTokens: 0, CacheReadTokens: 0, CacheWriteTokens: 100, CacheWrite1hTokens: 0, Searches: 0);

        Assert.Null(AgentPrices.CostOf(Provider(Glm), Glm, usage));
        Assert.Equal("no price for 'glm-5.3' (providers 'zai', model 'glm-5.3': priceCacheWrite)", AgentPrices.UnknownOf(Provider(Glm), Glm, usage));

        // A search with no price for one is said the same way.
        var searched = new AgentUsage(InputTokens: 100, OutputTokens: 0, CacheReadTokens: 0, CacheWriteTokens: 0, CacheWrite1hTokens: 0, Searches: 1);

        Assert.Null(AgentPrices.CostOf(Provider(Glm), Glm, searched));
        Assert.Equal("no price for 'glm-5.3' (providers 'zai', model 'glm-5.3': pricePerThousandSearches)", AgentPrices.UnknownOf(Provider(Glm), Glm, searched));
    }

    /// <summary>
    /// A budget is charged with the cost counted from the prices every request is charged at - input missed and hit, and
    /// output, and the cache write a provider's requests make - in the budget's currency: a model missing any of them, or
    /// a provider pricing in another currency, refuses a budget, naming what to fill; a write no request makes needs no price.
    /// </summary>
    [Theory]
    [InlineData("none", "none", null)]
    [InlineData("miss", "none", "no price for 'glm-5.3' (providers 'zai', model 'glm-5.3': priceInputMiss), and a budget is charged with the cost counted from them")]
    [InlineData("hit", "none", "no price for 'glm-5.3' (providers 'zai', model 'glm-5.3': priceInputHit), and a budget is charged with the cost counted from them")]
    [InlineData("output", "none", "no price for 'glm-5.3' (providers 'zai', model 'glm-5.3': priceOutput), and a budget is charged with the cost counted from them")]
    [InlineData("all", "none", "no price for 'glm-5.3' (providers 'zai', model 'glm-5.3': priceInputMiss, priceInputHit, priceOutput), and a budget is charged with the cost counted from them")]
    [InlineData("cacheWrite", "none", null)]
    [InlineData("cacheWrite", "5m", "no price for 'glm-5.3' (providers 'zai', model 'glm-5.3': priceCacheWrite), and a budget is charged with the cost counted from them")]
    [InlineData("cacheWrite", "1h", "no price for 'glm-5.3' (providers 'zai', model 'glm-5.3': priceCacheWrite1h), and a budget is charged with the cost counted from them")]
    [InlineData("currency", "none", "providers 'zai' prices its models in EUR, and a budget is counted in USD")]
    [InlineData("largeHit", "none", "no price for 'glm-5.3' (providers 'zai', model 'glm-5.3': largePrompt.priceInputHit), and a budget is charged with the cost counted from them")]
    [InlineData("largeWhole", "none", null)]
    [InlineData("largeWhole", "5m", "no price for 'glm-5.3' (providers 'zai', model 'glm-5.3': priceCacheWrite, largePrompt.priceCacheWrite), and a budget is charged with the cost counted from them")]
    public void ABudget_NeedsThePricesEveryRequestIsChargedAt_InItsCurrency(string missing, string writes, string? refusal)
    {
        var uses = writes switch
        {
            "5m" => AgentPrices.EveryRequestUses with { CacheWriteTokens = 1 },
            "1h" => AgentPrices.EveryRequestUses with { CacheWrite1hTokens = 1 },
            _ => AgentPrices.EveryRequestUses,
        };

        var model = new AgentModelConfig
        {
            Code = Glm.Code,
            Name = Glm.Name,
            Tiers = Glm.Tiers,
            Efforts = Glm.Efforts,
            ContextTokens = Glm.ContextTokens,
            MaxOutputTokens = Glm.MaxOutputTokens,
            PriceInputMiss = missing is "miss" or "all" ? null : Glm.PriceInputMiss,
            PriceInputHit = missing is "hit" or "all" ? null : Glm.PriceInputHit,
            PriceOutput = missing is "output" or "all" ? null : Glm.PriceOutput,
            LargePrompt = missing switch
            {
                "largeHit" => new LargePromptPrices { OverTokens = 200_000, PriceInputMiss = 2.8, PriceOutput = 8.8 },
                "largeWhole" => new LargePromptPrices { OverTokens = 200_000, PriceInputMiss = 2.8, PriceInputHit = 0.52, PriceOutput = 8.8 },
                _ => null,
            },
        };

        Assert.Equal(refusal, AgentPrices.BudgetRefusal(Provider(model, currency: missing == "currency" ? "EUR" : "USD"), model, uses));
    }

    /// <summary>A kind the request did not use holds no price and decides nothing.</summary>
    [Fact]
    public void AKindTheRequestDidNotUse_DecidesNothing()
    {
        // No cache write in the request: the missing cache-write price is not read.
        Assert.NotNull(AgentPrices.CostOf(Provider(Glm), Glm, new AgentUsage(InputTokens: 1_000_000, OutputTokens: 1_000_000, CacheReadTokens: 0, CacheWriteTokens: 0, CacheWrite1hTokens: 0, Searches: 0)));
    }
}

/// <summary>
/// The agent sections of the template <c>init</c> writes: the four Claude models with their sizes and prices as read,
/// GLM's own, the four tiers in their order, and the default tier - a config that loads is one the tool can use, and
/// the shipped workflow's every step resolves under it.
/// </summary>
public sealed class AgentModelTests
{
    /// <summary>The template's sections resolve with no problem at all.</summary>
    [Fact]
    public void TheTemplateResolves_WithNoProblemAtAll()
    {
        var (agentTier, providers, tierConfig) = AgentProviderTemplates.Read();
        var (resolved, problems) = AgentProviders.Resolve(new HarnessConfig
        {
            Defaults = new HarnessDefaults { AgentTier = agentTier },
            Providers = [.. providers],
            TierConfig = new Dictionary<string, List<string>>(tierConfig, StringComparer.OrdinalIgnoreCase),
        });

        Assert.Empty(problems);
        Assert.NotNull(resolved);
        Assert.Equal("balanced", agentTier);
        Assert.Equal(["anthropic", "zai"], [.. providers.Select(provider => provider.Name)]);
        Assert.Equal(6, providers.SelectMany(provider => provider.Models).Count());

        // Every Claude model holds a 1M context and a 128K output - 128000, the max_tokens Anthropic's own Models API
        // reports and the API clients send, which a request over it is refused for - and each GLM model its own 1M and
        // 131072.
        Assert.Equal(
            [
                ("claude-fable-5-2", 1_000_000L, 128_000L),
                ("claude-opus-5-6", 1_000_000L, 128_000L),
                ("claude-sonnet-5-6", 1_000_000L, 128_000L),
                ("claude-haiku-5-5", 1_000_000L, 128_000L),
                ("glm-5.4", 1_000_000L, 131_072L),
                ("glm-5.3-flash", 1_000_000L, 131_072L),
            ],
            providers.SelectMany(provider => provider.Models).Select(model => (model.Code, model.ContextTokens, model.MaxOutputTokens)));
    }

    /// <summary>
    /// Claude Opus 5.6 is the high tier's Claude model, under its own name, taking every effort and at the prices of
    /// Anthropic's pricing page on the date its provider names: a miss, a hit, output, a five-minute cache write and an
    /// hour's.
    /// </summary>
    [Fact]
    public void TheHighTiersClaudeModel_IsOpus56_AtThePricesReadOnItsProvidersDate()
    {
        var provider = AgentProviderTemplates.Read().Providers[0];
        var model = Assert.Single(provider.Models, model => model.Tiers.Contains("high"));

        Assert.Equal(("claude-opus-5-6", "Claude Opus 5.6", "2026-12-21"), (model.Code, model.Name, provider.ReadOn));
        Assert.Equal(["high"], model.Tiers);
        Assert.Equal(["low", "medium", "high", "xhigh", "max"], model.Efforts);
        Assert.Equal(
            (4, 0.2, 20, 5, 8, (LargePromptPrices?)null),
            (model.PriceInputMiss, model.PriceInputHit, model.PriceOutput, model.PriceCacheWrite, model.PriceCacheWrite1h, model.LargePrompt));
    }

    /// <summary>
    /// Claude Sonnet 5.6 is the Claude model of the balanced tier and the reporting one, under its own name, taking every
    /// effort and at the prices of Anthropic's pricing page on the date its provider names: a miss, a hit, output, a
    /// five-minute cache write and an hour's.
    /// </summary>
    [Fact]
    public void TheBalancedAndReportingTiersClaudeModel_IsSonnet56_AtThePricesReadOnItsProvidersDate()
    {
        var provider = AgentProviderTemplates.Read().Providers[0];
        var model = Assert.Single(provider.Models, model => model.Tiers.Contains("balanced"));

        Assert.Equal(("claude-sonnet-5-6", "Claude Sonnet 5.6", "2026-12-21"), (model.Code, model.Name, provider.ReadOn));
        Assert.Equal(["balanced", "reporting"], model.Tiers);
        Assert.Equal(["low", "medium", "high", "xhigh", "max"], model.Efforts);
        Assert.Equal(
            (2, 0.1, 10, 2.5, 4, (LargePromptPrices?)null),
            (model.PriceInputMiss, model.PriceInputHit, model.PriceOutput, model.PriceCacheWrite, model.PriceCacheWrite1h, model.LargePrompt));
    }

    /// <summary>Each tier is its models in the order they are tried, another company's model last.</summary>
    [Fact]
    public void EachTierIsItsModelsInOrder_AnotherCompanysModelLast()
    {
        var (_, _, tierConfig) = AgentProviderTemplates.Read();

        Assert.Equal(["claude-fable-5-2", "glm-5.4"], tierConfig["best"]);
        Assert.Equal(["claude-opus-5-6", "glm-5.4"], tierConfig["high"]);
        Assert.Equal(["claude-sonnet-5-6", "glm-5.4"], tierConfig["balanced"]);
        Assert.Equal(["claude-haiku-5-5", "glm-5.3-flash"], tierConfig["fast"]);
        Assert.Equal(["claude-sonnet-5-6", "glm-5.3-flash"], tierConfig["reporting"]);
    }

    /// <summary>
    /// What an analysis runs on as init seeds it is said the same everywhere, from the template: the help of both topics that
    /// say the tier, the README and the architecture. Red where one says another tier's models.
    /// </summary>
    [Fact]
    public void TheReportingTiersModels_AreSaidAsTheTemplateSeedsThem()
    {
        var said = AgentProviderTemplates.TierSaid("reporting");

        Assert.Equal("Claude Sonnet 5.6, then GLM 5.3 Flash", said);
        Assert.Contains($"init seeds it as it seeds every other tier ({said}), so a configuration init wrote", Prose.Words(DssHarness.Core.Help.HelpTopics.Render("agent-clients")), StringComparison.Ordinal);
        Assert.Contains($"which init seeds, as it seeds every other tier ({said}), the person's to change", Prose.Words(DssHarness.Core.Help.HelpTopics.Render("orchestrators")), StringComparison.Ordinal);
        Assert.Contains(said, Prose.Document("README.md"), StringComparison.Ordinal);
        Assert.Contains($"`Agents\\Templates\\agent-providers.json`: {said}, the person's to change", Prose.Document("docs", "architecture.md"), StringComparison.Ordinal);
    }

    /// <summary>
    /// The configuration init writes holds the sections whole, resolves with no problem, and the shipped workflow holds
    /// under it: every step's tier defined, every effort taken. (What init leaves in an existing config is
    /// InitServiceTests'.)
    /// </summary>
    [Fact]
    public void TheConfigurationInitWrites_Resolves_AndTheShippedWorkflowHoldsUnderIt()
    {
        var config = DefaultConfigFactory.Create([], "windows", "x64");

        Assert.Equal("balanced", config.Defaults.AgentTier);
        Assert.Equal(2, config.Providers.Count);
        Assert.Equal(["best", "high", "balanced", "fast", "reporting"], config.TierConfig.Keys);
        Assert.Null(config.BalanceKeyUsage);

        // The shipped workflow resolves under what init writes: every step's tier is defined, every effort taken.
        var (resolved, problems) = AgentProviders.Resolve(config);

        Assert.Empty(problems);
        Assert.NotNull(resolved);
        Assert.Empty(WorkflowValidator.Validate(WorkflowTemplates.ShippedDefinition(), hasCommitTemplate: false, files: null, resolved));
    }
}

/// <summary>
/// What an engine's agent run spent, counted from its turns at the prices of the model serving each: a turn whose cost
/// cannot be counted leaves the run's dollars unknown, naming the price missing, never a cost of nothing.
/// </summary>
public sealed class AgentRunSpendTests
{
    /// <summary>
    /// A launch that begins and pays for turns, then declines, earns the run its beginning: the launch the fallback moves to,
    /// passed over as one that could not be started - its session opened, no answer served - and the run then ending as one
    /// that never started, takes back its own beginning alone. So the run is said as made, by the one reader of its cost
    /// (FlowAskedCost) - its model the one that served the paid turns, its cost theirs - which is what keeps an analysis's
    /// record and says an asking's cost; and the launch that began is the one whose session's opening is said as when its
    /// prompt was given (AgentRunSpend.BeganAt), never the passed-over one's. Red where a launch's end that never started
    /// clears what an earlier launch began (AgentRunSpend.Began), or the walk's leaving the launch (LaunchLeft) drops it.
    /// </summary>
    [Fact]
    public async Task ALaterLaunchThatNeverStarted_KeepsTheBeginningAnEarlierLaunchEarned()
    {
        var providers = Anthropic();
        var spend = new AgentRunSpend(providers, "claude-opus-5-5");
        var turn = new AgentUsage(InputTokens: 1_000_000, OutputTokens: 0, CacheReadTokens: 0, CacheWriteTokens: 0, CacheWrite1hTokens: 0, Searches: 0);
        var began = new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);

        await spend.EmitAsync(new RunStarted(1));
        await spend.EmitAsync(new SessionStarted("claude-api", "claude-opus-5-5", "hash", [], [], HandedConversation: false, Provider: "anthropic") { At = began });
        await spend.EmitAsync(new UsageReported(turn, turn));
        await spend.EmitAsync(new LaunchLeft());
        await spend.EmitAsync(new FallbackStarted("claude-opus-5-5", "anthropic", "claude-api", "claude-fable-5-1", "anthropic", "claude-api", "declined", AgentFallback.NewConversation, 1, ThrewAway: false, CreditAsked: false));
        await spend.EmitAsync(new SessionStarted("claude-api", "claude-fable-5-1", "hash", [], [], HandedConversation: false, Provider: "anthropic") { At = began.AddMinutes(1) });
        await spend.EmitAsync(new FallbackPassedOver("claude-fable-5-1", "no answer was served", Tried: true));

        Assert.Equal((true, (DateTimeOffset?)began), (spend.Began, spend.BeganAt));

        await spend.EmitAsync(new RunFinished(AgentRunStatus.NotStarted, "no answer was served"));

        var cost = new FlowAskedCost(spend);

        Assert.Equal(
            (true, (DateTimeOffset?)began, true, "claude-opus-5-5", (double?)5.0, (long?)1_000_000L),
            (spend.Began, spend.BeganAt, cost.Ran, cost.Model, cost.Usd, cost.Tokens));
    }

    /// <summary>
    /// A run whose only launch opened its session and was never served an answer began nothing: its end says it never
    /// started, and the one reader of its cost says no run was made.
    /// </summary>
    [Fact]
    public async Task ARunWhoseOnlyLaunchNeverStarted_BeganNothing()
    {
        var spend = new AgentRunSpend(Anthropic(), "claude-opus-5-5");

        await spend.EmitAsync(new RunStarted(1));
        await spend.EmitAsync(new SessionStarted("claude-api", "claude-opus-5-5", "hash", [], [], HandedConversation: false, Provider: "anthropic"));

        Assert.True(spend.Began);

        await spend.EmitAsync(new RunFinished(AgentRunStatus.NotStarted, "no answer was served"));

        Assert.Equal((false, (DateTimeOffset?)null, false, (string?)null), (spend.Began, spend.BeganAt, new FlowAskedCost(spend).Ran, new FlowAskedCost(spend).Model));
    }

    /// <summary>
    /// An entry the walk passes over untried - the declining model's other key, said before the move a decline makes inside
    /// the launch - was never handed a launch, and takes nothing back: the launch under way began and paid, and the run that
    /// then completes on the model moved to is a run made. Its analysis is given (FlowAnalysed.Given, which refuses a run
    /// that never began), its cost said, its beginning the session the launch opened, the move said from the model it began
    /// on. Red where every entry passed over is read as one the walk tried and could not start (AgentRunSpend's
    /// FallbackPassedOver.Tried).
    /// </summary>
    [Fact]
    public async Task AnEntryPassedOverUntried_BeforeAMoveInsideTheLaunch_TakesBackNothing()
    {
        var spend = new AgentRunSpend(Anthropic(), "claude-opus-5-5", effort: "high");
        var turn = new AgentUsage(InputTokens: 1_000_000, OutputTokens: 0, CacheReadTokens: 0, CacheWriteTokens: 0, CacheWrite1hTokens: 0, Searches: 0);
        var began = new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);

        await spend.EmitAsync(new RunStarted(1));
        await spend.EmitAsync(new SessionStarted("claude-api", "claude-opus-5-5", "hash", [], [], HandedConversation: false, Provider: "anthropic") { At = began });
        await spend.EmitAsync(new UsageReported(turn, turn));
        await spend.EmitAsync(new FallbackPassedOver("claude-opus-5-5", "a decline passes over the model's other keys"));
        await spend.EmitAsync(new FallbackStarted("claude-opus-5-5", "anthropic", "claude-api", "claude-fable-5-1", "anthropic", "claude-api", "declined (cyber)", AgentFallback.SentAgain, 1, ThrewAway: true, CreditAsked: false, "ANTHROPIC_KEY", "ANTHROPIC_KEY"));
        await spend.EmitAsync(new UsageReported(turn, turn.Plus(turn)));
        await spend.EmitAsync(new RunFinished(AgentRunStatus.Completed) { Turns = 2 });

        var analysed = FlowAnalysed.Given(new FlowAnalysis("the summary", [], []), spend);
        var cost = new FlowAskedCost(spend);

        Assert.Equal(
            (true, (DateTimeOffset?)began, HarnessExit.Success, "claude-fable-5-1", (double?)10.0, "claude-opus-5-5", "declined (cyber)", "high"),
            (spend.Began, spend.BeganAt, analysed.ExitCode, cost.Model, cost.Usd, spend.FallbackFrom, spend.FallbackWhy, spend.Effort));
    }

    /// <summary>
    /// Two moves, an entry passed over untried before the second, and the entry the second reached tried and never started:
    /// the run is said moved from the model it began on, why the first move was made, and stands on the model its last
    /// launch that began stood on, begun as that launch opened its session. Red where the entry passed over untried puts
    /// back what the run stood on, so the entry tried finds nothing to put back and the run is said on the model it never
    /// started on (AgentRunSpend's FallbackPassedOver.Tried), or where what is put back is not what the run stood on as the
    /// walk left the launch before the move (LaunchLeft).
    /// </summary>
    [Fact]
    public async Task TwoMoves_AnEntryPassedOverUntriedBeforeTheSecond_TheFallbackSaidFromTheFirstModel()
    {
        var spend = new AgentRunSpend(Anthropic(), "claude-opus-5-5");
        var began = new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);

        await spend.EmitAsync(new RunStarted(1));
        await spend.EmitAsync(new SessionStarted("claude-api", "claude-opus-5-5", "hash", [], [], HandedConversation: false, Provider: "anthropic") { At = began });
        await spend.EmitAsync(new LaunchLeft());
        await spend.EmitAsync(new FallbackStarted("claude-opus-5-5", "anthropic", "claude-api", "claude-fable-5-1", "anthropic", "claude-api", "declined (cyber)", AgentFallback.NewConversation, 1, ThrewAway: false, CreditAsked: false));
        await spend.EmitAsync(new SessionStarted("claude-api", "claude-fable-5-1", "hash", [], [], HandedConversation: false, Provider: "anthropic") { At = began.AddMinutes(1) });
        await spend.EmitAsync(new LaunchLeft());
        await spend.EmitAsync(new FallbackPassedOver("claude-fable-5-1", "a decline passes over the model's other keys"));
        await spend.EmitAsync(new FallbackStarted("claude-fable-5-1", "anthropic", "claude-api", "glm-5.3", "zai", "glm", "declined (bio)", AgentFallback.NewConversation, 2, ThrewAway: false, CreditAsked: false));
        await spend.EmitAsync(new SessionStarted("glm", "glm-5.3", "hash", [], [], HandedConversation: false, Provider: "zai") { At = began.AddMinutes(2) });
        await spend.EmitAsync(new FallbackPassedOver("glm-5.3", "no answer was served", Tried: true));
        await spend.EmitAsync(new RunFinished(AgentRunStatus.Refused, "the model declined the request (bio)") { Turns = 2 });

        Assert.Equal(
            ("claude-opus-5-5", "declined (cyber)", "claude-fable-5-1", true, (DateTimeOffset?)began.AddMinutes(1)),
            (spend.FallbackFrom, spend.FallbackWhy, spend.Account().Model, spend.Began, spend.BeganAt));
    }

    /// <summary>
    /// A client's own move - a decline served on another model inside the launch - is no end of that launch: where the launch
    /// then never started, the run began nothing, and no moment its prompt was given is said. Red where every move ends the
    /// launch under way (AgentRunSpend's FallbackStarted), which keeps a beginning its own end takes back.
    /// </summary>
    [Fact]
    public async Task AClientsOwnMoveInsideALaunchThatNeverStarted_BeganNothing()
    {
        var spend = new AgentRunSpend(Anthropic(), "claude-opus-5-5");

        await spend.EmitAsync(new RunStarted(1));
        await spend.EmitAsync(new SessionStarted("claude-api", "claude-opus-5-5", "hash", [], [], HandedConversation: false, Provider: "anthropic"));
        await spend.EmitAsync(new FallbackStarted("claude-opus-5-5", "anthropic", "claude-api", "claude-fable-5-1", "anthropic", "claude-api", "declined (cyber)", AgentFallback.SentAgain, 1, ThrewAway: true, CreditAsked: false));
        await spend.EmitAsync(new RunFinished(AgentRunStatus.NotStarted, "no answer was served"));

        Assert.Equal((false, (DateTimeOffset?)null, false), (spend.Began, spend.BeganAt, new FlowAskedCost(spend).Ran));
    }

    /// <summary>
    /// A launch the walk moved to, whose client moved again on its own before the entry was passed over as one that could not
    /// be started, puts back what the run stood on before the walk's move - never what the client's own move found: its
    /// model and effort the first launch's, no move said, its prompt given as that launch opened its session. Red where a
    /// client's own move ends the launch under way, so the one passed over is said as when the run began.
    /// </summary>
    [Fact]
    public async Task AClientsOwnMoveInsideALaunchPassedOver_PutsBackWhatStoodBeforeTheWalksMove()
    {
        var spend = new AgentRunSpend(Anthropic(), "claude-opus-5-5", effort: "high");
        var began = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);

        await spend.EmitAsync(new RunStarted(1));
        await spend.EmitAsync(new SessionStarted("claude-api", "claude-opus-5-5", "hash", [], [], HandedConversation: false, Provider: "anthropic") { At = began });
        await spend.EmitAsync(new LaunchLeft());
        await spend.EmitAsync(new FallbackStarted("claude-opus-5-5", "anthropic", "claude-api", "claude-fable-5-1", "anthropic", "claude-api", "declined (cyber)", AgentFallback.NewConversation, 1, ThrewAway: false, CreditAsked: false));
        await spend.EmitAsync(new SessionStarted("claude-api", "claude-fable-5-1", "hash", [], [], HandedConversation: false, Provider: "anthropic") { At = began.AddMinutes(1) });
        await spend.EmitAsync(new FallbackStarted("claude-fable-5-1", "anthropic", "claude-api", "glm-5.3", "zai", "glm", "declined (bio)", AgentFallback.SentAgain, 2, ThrewAway: true, CreditAsked: false));
        await spend.EmitAsync(new FallbackPassedOver("glm-5.3", "no answer was served", Tried: true));

        Assert.Equal(
            (true, (DateTimeOffset?)began, "claude-opus-5-5", "high", (string?)null, (string?)null),
            (spend.Began, spend.BeganAt, spend.Account().Model, spend.Effort, spend.FallbackFrom, spend.FallbackWhy));
    }

    /// <summary>
    /// An entry passed over before the walk's first launch - one the machine cannot use - leaves the run as the step set it:
    /// on its model, at the effort the step gives it, no move said. Red where it puts back a state no move made, wiping the
    /// step's effort and model.
    /// </summary>
    [Fact]
    public async Task AnEntryPassedOverBeforeTheFirstLaunch_KeepsTheStepsModelAndEffort()
    {
        var spend = new AgentRunSpend(Anthropic(), "claude-opus-5-5", effort: "high");

        await spend.EmitAsync(new RunStarted(1));
        await spend.EmitAsync(new FallbackPassedOver("claude-fable-5-1", "it cannot be used on this machine"));

        Assert.Equal(("high", "claude-opus-5-5", (string?)null, false), (spend.Effort, spend.Account().Model, spend.FallbackFrom, spend.Began));

        await spend.EmitAsync(new SessionStarted("claude-api", "claude-opus-5-5", "hash", [], [], HandedConversation: false, Provider: "anthropic"));

        Assert.Equal(("high", "claude-opus-5-5", true), (spend.Account().Effort, spend.Account().Model, spend.Began));
    }

    /// <summary>
    /// A run whose turns each cost an amount a cost is counted in, at prices the configuration accepts, and whose sum passes
    /// the largest number a cost is counted in, is refused at the turn that passes it, code 12, naming the prices it was
    /// counted at - its dollars and tokens what the turns before it made, nothing of it counted - never a sum no answer or
    /// record holds: two turns of a million output tokens at 7e28 per million. Red where the run's dollars are summed past
    /// that range (AgentRunSpend's usage, AgentPrices.InDecimal).
    /// </summary>
    [Fact]
    public async Task ARunsDollarsPastTheLargestNumberACostIsCountedIn_AreRefusedAtTheTurnThatPassesIt()
    {
        var spend = new AgentRunSpend(Anthropic(priceOutput: 7e28), "claude-opus-5-5");
        var turn = new AgentUsage(InputTokens: 0, OutputTokens: 1_000_000, CacheReadTokens: 0, CacheWriteTokens: 0, CacheWrite1hTokens: 0, Searches: 0);

        await spend.EmitAsync(new UsageReported(turn, turn));
        var refused = await Assert.ThrowsAsync<HarnessException>(async () => await spend.EmitAsync(new UsageReported(turn, turn)));

        Assert.Equal(
            (HarnessExit.ConfigInvalid, "what the agent's run spent is past the largest number a cost is counted in, at the prices of providers 'anthropic', model 'claude-opus-5-5': priceOutput; nothing of it was charged: give the model prices a cost can be counted at"),
            (refused.ExitCode, refused.Message));
        Assert.Equal((7e28, 1_000_000L, 1), (spend.Dollars.Counted, spend.Tokens, spend.Turns.Count));
    }

    /// <summary>
    /// A turn priced by the model's large-prompt set - its prompt over the set's bound - is named by the keys that priced it
    /// where a sum it passes is refused: <c>largePrompt.priceInputMiss</c> and <c>largePrompt.priceOutput</c>, never the
    /// flat keys, which priced nothing of it. Red where the refusal names the flat keys of the kinds the turn used
    /// (FlowTurnSpend.PricedAt, FlowTurnSpend.Keys).
    /// </summary>
    [Fact]
    public async Task ARefusalOfATurnTheLargePromptSetPriced_NamesItsKeys()
    {
        var spend = new AgentRunSpend(Anthropic(large: new LargePromptPrices { OverTokens = 100_000, PriceInputMiss = 10, PriceOutput = 7e28 }), "claude-opus-5-5");
        var turn = new AgentUsage(InputTokens: 200_000, OutputTokens: 1_000_000, CacheReadTokens: 0, CacheWriteTokens: 0, CacheWrite1hTokens: 0, Searches: 0);

        await spend.EmitAsync(new UsageReported(turn, turn));
        var refused = await Assert.ThrowsAsync<HarnessException>(async () => await spend.EmitAsync(new UsageReported(turn, turn)));

        Assert.Equal(
            (HarnessExit.ConfigInvalid, "what the agent's run spent is past the largest number a cost is counted in, at the prices of providers 'anthropic', model 'claude-opus-5-5': largePrompt.priceInputMiss, largePrompt.priceOutput; nothing of it was charged: give the model prices a cost can be counted at"),
            (refused.ExitCode, refused.Message));
        Assert.Equal(["largePrompt.priceInputMiss", "largePrompt.priceOutput"], Assert.Single(spend.Turns).Keys!);
    }

    /// <summary>A double becomes the decimal of its fifteen digits, whatever the runtime's own conversion writes out. Red where that one is asked.</summary>
    [Fact]
    public void ADoubleBecomesTheDecimalItsDigitsSay()
        => Assert.Equal(
            ["0.005", "0.01775", "0.3", "2.1", "0", "12", "-1.5", "79000000000000000000000000000"],
            new[] { 0.005, 0.01775, 0.1 + 0.2, 2.1, 0, 12, -1.5, 7.9e28 }.Select(amount => AgentPrices.Decimal(amount).ToString(System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>
    /// An amount in dollars given that is no finite number - a share the engine works out, a budget built in code - is said
    /// to be no finite number, never past the largest number a cost is counted in, which it may not be; one at or below zero
    /// is left to its giver, which refuses or reads it in its own words; one above zero within a decimal's range passes.
    /// Red where every amount no cost is counted in is said past that number (AgentPrices.PastCountingProblem).
    /// </summary>
    [Fact]
    public void AnAmountThatIsNoFiniteNumber_IsSaidSo_AndOneBelowZeroIsLeftToItsGiver()
    {
        Assert.Equal(
            [
                "budget.usd is no finite number, found NaN",
                "budget.usd is no finite number, found Infinity",
                "budget.usd is no finite number, found -Infinity",
                null,
                null,
                "budget.usd is past the largest number a cost is counted in (about 7.9e28), found 1E+30",
            ],
            new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity, -1e30, 7.9e28, 1e30 }.Select(amount => AgentPrices.PastCountingProblem("budget.usd", amount)));
    }

    /// <summary>The configuration's one provider, with two models of the best tier, each priced - their output at <paramref name="priceOutput"/>.</summary>
    /// <param name="priceOutput">The models' price of a million output tokens.</param>
    /// <param name="large">The models' large-prompt set; none where null.</param>
    internal static AgentProviders Anthropic(double priceOutput = 25, LargePromptPrices? large = null)
    {
        var (providers, problems) = AgentProviders.Resolve(new HarnessConfig
        {
            TierConfig = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase) { ["best"] = ["claude-opus-5-5", "claude-fable-5-1"] },
            Providers =
            [
                new AgentProviderConfig
                {
                    Name = "anthropic",
                    Type = "anthropic",
                    Api = "https://api.anthropic.com",
                    ApiKeyNames = ["ANTHROPIC_KEY"],
                    Client = "claude-api",
                    Currency = "USD",
                    ReadOn = "2026-10-12",
                    Models =
                    [
                        new AgentModelConfig { Code = "claude-opus-5-5", Name = "Opus", Tiers = ["best"], Efforts = ["high"], ContextTokens = 200000, MaxOutputTokens = 32000, PriceInputMiss = 5, PriceInputHit = 0.5, PriceOutput = priceOutput, LargePrompt = large },
                        new AgentModelConfig { Code = "claude-fable-5-1", Name = "Fable", Tiers = ["best"], Efforts = ["high"], ContextTokens = 200000, MaxOutputTokens = 32000, PriceInputMiss = 5, PriceInputHit = 0.5, PriceOutput = priceOutput, LargePrompt = large },
                    ],
                },
            ],
        });

        Assert.Empty(problems);

        return providers!;
    }

    /// <summary>What a client writes its agent under an id is told on as it is written, and nothing else it says is.</summary>
    [Fact]
    public async Task AMessageWritten_IsToldByItsId()
    {
        var events = new SpendingEvents();
        var spend = new AgentRunSpend(Anthropic(), "claude-opus-5-5", events);

        await spend.EmitAsync(new MessageSent("Work.", AgentMessageKind.FirstPrompt));
        await spend.EmitAsync(new MessageSent("A hint.", AgentMessageKind.Note) { Id = "n1" });
        await spend.EmitAsync(new MessageTaken("n1"));

        Assert.Equal(["n1"], events.Written);
    }

    /// <summary>
    /// The turns of a run are counted at the model serving each - the one it started on, then the one a fallback moved
    /// it to - and a turn of a kind its model holds no price of makes the run's dollars unknown, the sentence naming the
    /// key to fill, while its tokens are still counted.
    /// </summary>
    [Fact]
    public async Task ATurnWithoutAPrice_LeavesTheRunsDollarsUnknown_NeverZero()
    {
        var providers = Anthropic();
        var events = new SpendingEvents();
        var spend = new AgentRunSpend(providers, "claude-opus-5-5", events);
        var first = new AgentUsage(InputTokens: 1_000_000, OutputTokens: 0, CacheReadTokens: 0, CacheWriteTokens: 0, CacheWrite1hTokens: 0, Searches: 0);

        await spend.EmitAsync(new UsageReported(first, first));

        Assert.Equal((new FlowDollars(5.0), 1_000_000L), (spend.Dollars, spend.Tokens));

        var second = new AgentUsage(InputTokens: 10, OutputTokens: 10, CacheReadTokens: 0, CacheWriteTokens: 1000, CacheWrite1hTokens: 0, Searches: 0);

        await spend.EmitAsync(new FallbackStarted("claude-opus-5-5", "anthropic", "claude-api", "claude-fable-5-1", "anthropic", "claude-api", "limit", AgentFallback.NewConversation, 1, ThrewAway: false, CreditAsked: false));
        await spend.EmitAsync(new UsageReported(second, first));

        const string Why = "no price for 'claude-fable-5-1' (providers 'anthropic', model 'claude-fable-5-1': priceCacheWrite)";

        Assert.Equal(
            (new FlowDollars(5.0, Why), 1_001_020L, true),
            (spend.Dollars, spend.Tokens, spend.Reported));
        Assert.Equal(
            "at least 5.00 USD (the rest is not known: no price for 'claude-fable-5-1' (providers 'anthropic', model 'claude-fable-5-1': priceCacheWrite))",
            spend.Dollars.Said());

        // Each turn is handed on as counted - the unpriced one with no cost and why, never as a cost of nothing.
        Assert.Equal([(1_000_000L, (double?)5.0, (string?)null), (1_020L, null, Why)], events.Spent);
    }

    /// <summary>
    /// The run's account counts the pages past the first its <c>graph</c> calls were given, each as its call ends well, by
    /// the answer its end says the graph tool kept it as - whichever client called the tool, by whatever name: how many in
    /// all, and the deepest page one answer reached with how many pages were asked of that answer, another answer of the same
    /// operation counted on its own. A call whose end says no page - a first page, a call of another tool - and a call that
    /// did not end well count nothing; the input a call was written with is never read for it (each spelling of one ask is
    /// one answer as the tool keeps it: AgentToolRuntimeTests'
    /// <c>AGraphPagesCallEnd_SaysTheAnswerAsTheToolKeptIt_AndARunCountsEachSpellingOfOneAskAsOneAnswer</c>).
    /// </summary>
    [Fact]
    public async Task TheRunsAccount_CountsTheGraphPagesItsCallsAskedForPastTheFirst()
    {
        var (providers, problems) = AgentProviders.Resolve(new HarnessConfig
        {
            TierConfig = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase) { ["best"] = ["glm-5.3"] },
            Providers =
            [
                new AgentProviderConfig
                {
                    Name = "zai",
                    Type = "zai",
                    Api = "https://api",
                    ApiKeyNames = ["KEY"],
                    Client = "glm",
                    Currency = "USD",
                    ReadOn = "2026-10-12",
                    Models = [new AgentModelConfig { Code = "glm-5.3", Name = "GLM 5.3", Tiers = ["best"], Efforts = ["high"], ContextTokens = 1_000_000, MaxOutputTokens = 131_072, PriceInputMiss = 1.4, PriceInputHit = 0.26, PriceOutput = 4.4 }],
                },
            ],
        });

        Assert.Empty(problems);

        var spend = new AgentRunSpend(providers!, "glm-5.3");

        async Task Asked(string id, GraphPageAsk? page, bool ok = true, string tool = AgentGraphSupport.ToolName)
        {
            await spend.EmitAsync(new ToolCallStarted(id, tool, AgentToolRunner.Harness));
            await spend.EmitAsync(new ToolCallFinished(id, Ok: ok, TimeSpan.Zero, """{"op":"find","query":"Other","page":8}""", ok ? "a page" : "a usage line", GraphPage: page));
        }

        // Claude Code calls the engine's tools by the names its tool server serves them under.
        var served = DssHarness.Core.Agents.ClaudeCode.ClaudeCodeTools.ServedName(AgentGraphSupport.ToolName);

        await Asked("g1", new GraphPageAsk("find", "find Total", 2));
        await Asked("g2", new GraphPageAsk("find", "find Total", 6), tool: served);
        await Asked("g3", null);
        await Asked("g4", new GraphPageAsk("body", "body Total", 3));
        await Asked("g5", new GraphPageAsk("find", "find Total", 9), ok: false);
        await Asked("g6", new GraphPageAsk("find", "find Total", 3));
        await Asked("g7", new GraphPageAsk("find", "find Rate", 2));
        await Asked("g8", new GraphPageAsk("find", "find Tax", 5), tool: served);
        await Asked("g9", new GraphPageAsk("find", "find Total", 4));
        await spend.EmitAsync(new ToolCallStarted("v1", AgentTools.ViewFile, AgentToolRunner.Harness));
        await spend.EmitAsync(new ToolCallFinished("v1", Ok: true, TimeSpan.Zero, """{"path":"a.txt"}""", "the file"));

        // Seven pages past the first in all; the deepest answer is find Total's, four of them asked of it.
        Assert.NotEqual(AgentGraphSupport.ToolName, served);
        Assert.Equal(new FlowStepGraphPages(7, new FlowStepGraphAsk("find", 4, 6)), spend.Account().GraphPages);
    }

    /// <summary>
    /// The run's account counts its turns as the model's answers, run by run: a run whose end says its own count is that
    /// count - its launch cut before a turn's end answered more than its ended turns say - a run a crash cut before its
    /// end, which a later run's start shows, is the answers its ended turns held, and a run whose end says none, as a
    /// stream written before runs said it, is its ended turns', each one where it says no answers of its own.
    /// </summary>
    [Fact]
    public async Task TheRunsAccount_CountsItsTurnsAsTheModelsAnswers_EachRunsOwnCountWhereItsEndSaysIt()
    {
        var (providers, problems) = AgentProviders.Resolve(new HarnessConfig());

        Assert.Empty(problems);

        var spend = new AgentRunSpend(providers!, "claude-sonnet-5-5");
        var used = AgentUsage.None;
        AgentEvent[] stream =
        [
            new RunStarted(1),
            new TurnStarted(1),
            new TurnFinished(1, "claude-sonnet-5-5", used, "end_turn", Answers: 3),
            new TurnStarted(2),
            new RunFinished(AgentRunStatus.Stalled) { Turns = 5 },
            new RunStarted(1),
            new TurnStarted(1),
            new TurnFinished(1, "claude-sonnet-5-5", used, "tool_use", Answers: 4),
            new RunStarted(1),
            new TurnStarted(1),
            new TurnFinished(1, "claude-sonnet-5-5", used, "end_turn"),
            new TurnStarted(2),
            new TurnFinished(2, "claude-sonnet-5-5", used, "end_turn"),
            new RunFinished(AgentRunStatus.Completed),
            new RunStarted(1),
            new TurnStarted(1),
            new TurnFinished(1, "claude-sonnet-5-5", used, "tool_use", Answers: 6),
        ];

        foreach (var happened in stream)
        {
            await spend.EmitAsync(happened);
        }

        // 5 the first run's end says, 4 of the run the second's start showed cut, 2 of the run whose end said none, and 6 of
        // the run under way.
        Assert.Equal((17, (int?)17), (spend.TurnsTaken, spend.Account().Turns));
    }

    /// <summary>
    /// What was used past what was said - a request left, an answer cut - is said with what was counted, never as a price missing,
    /// the model's or its provider's; and so is a run its stream leaves without its end, whose process went, once and for no
    /// other. Red where such a report is counted as all that was used, and a total too low is read as the whole.
    /// </summary>
    [Fact]
    public async Task WhatWasUsedPastWhatWasSaid_IsSaidWithWhatWasCounted()
    {
        const string Cut = "an answer was cut";
        const string Gone = "the engine's process ended before all that its agent used was said";
        var providers = Anthropic();
        var begun = new AgentUsage(100_000, 0, 0, 0, 0, 0);
        AgentRunSpend Opened(string? model) => new(providers, serving: model);
        var part = Opened("claude-opus-5-5");
        await part.EmitAsync(new UsageReported(begun, begun, Cut));

        Assert.Equal((new FlowDollars(0.5, Cut), false, true), (part.Dollars, part.Unpriced, part.Reported));

        var nothing = Opened(null);
        await nothing.EmitAsync(new UsageReported(AgentUsage.None, AgentUsage.None, Cut));

        Assert.Equal((new FlowDollars(0, Cut), false), (nothing.Dollars, nothing.Unpriced));

        // Read back: a run that went on as its process ended, one that ended, and one that never began.
        var session = new SessionStarted("claude-api", "claude-opus-5-5", "sha", [], [], HandedConversation: false, Provider: "anthropic", Effort: "high");

        foreach (var (stream, left) in new (AgentEvent[], string?)[] { ([new RunStarted(1), session], Gone), ([new RunStarted(1), session, new RunFinished(AgentRunStatus.Completed)], null), ([new RunStarted(1)], null) })
        {
            var read = Opened(null);

            foreach (var happened in stream)
            {
                await read.EmitAsync(happened);
            }

            read.LeftWithItsProcess();
            Assert.Equal((new FlowDollars(0, left), left is not null), (read.Dollars, read.Reported));
            Assert.All(read.Turns, turn => Assert.True(turn.Unreported));
        }
    }

    /// <summary>
    /// What a client's program asked of a model beside its agent is the run's at that model's price, and serves nothing of it; of a
    /// model nobody lists nothing is counted, the dollars say so, and it is no price a person is asked for. Red where it is priced as
    /// the model serving the run, or taken for it.
    /// </summary>
    [Fact]
    public async Task WhatAModelBesideTheAgentUsed_IsCountedAtItsOwnPrice()
    {
        var used = new AgentUsage(1_000_000, 0, 0, 0, 0, 0);
        var beside = new AgentUsage(1234, 25, 0, 0, 0, 0);
        var spend = new AgentRunSpend(Anthropic(), serving: "claude-opus-5-5");
        await spend.EmitAsync(new UsageReported(used, used));
        await spend.EmitAsync(new UsageReported(beside, used.Plus(beside), Model: "claude-unlisted-1"));

        Assert.Equal(
            (new FlowDollars(5, "no provider lists 'claude-unlisted-1', whose prices the cost is counted at"), false, "claude-opus-5-5"),
            (spend.Dollars, spend.Unpriced, spend.Account().Model));

        var entry = spend.Turns.Aggregate(new FlowStepAttempt(1), (attempt, turn) => attempt.Charged(turn));
        Assert.Equal(("claude-opus-5-5", "anthropic", 2), (entry.Model, entry.Provider, entry.Reports));
        Assert.Equal(["claude-opus-5-5", "claude-unlisted-1"], entry.Parts!.Select(part => part.Model));
    }

    /// <summary>
    /// An attempt cut off twice as its engine's process ended is charged, at each start after, with the reports of its stream it was
    /// not charged with before, each once: what the engine says of itself is none of them. Red where that is counted among them, and
    /// the first answer after it is lost.
    /// </summary>
    [Fact]
    public async Task AnAttemptCutOffTwice_IsChargedWithEachAnswerOnce()
    {
        var answer = new AgentUsage(100_000, 0, 0, 0, 0, 0);
        List<AgentEvent> stream = [new RunStarted(1), new SessionStarted("claude-api", "claude-opus-5-5", "sha", [], [], HandedConversation: false, Provider: "anthropic", Effort: "high"), new UsageReported(answer, answer)];
        var entry = await TakenUp(new FlowStepAttempt(1));

        Assert.Equal((0.5, 1), (entry.Usd, entry.Reports));

        stream.AddRange([.. stream]);
        entry = await TakenUp(entry);

        Assert.Equal((1.0, 2, "the engine's process ended before all that its agent used was said"), (entry.Usd, entry.Reports, entry.Uncounted));

        async Task<FlowStepAttempt> TakenUp(FlowStepAttempt charged)
        {
            var read = new AgentRunSpend(Anthropic(), serving: null);

            foreach (var happened in stream)
            {
                await read.EmitAsync(happened);
            }

            read.LeftWithItsProcess();
            return read.Turns.Skip(charged.Reports ?? 0).Aggregate(charged, (attempt, turn) => attempt.Charged(turn));
        }
    }

    /// <summary>
    /// Parts fold into one: the counted sums add, and the first reason a part could not be counted is kept - a later
    /// counted part never makes the whole known again, and a part said uncounted with no reason still says one.
    /// </summary>
    [Fact]
    public void PartsFoldIntoOne_TheFirstUncountedReasonKept()
    {
        var whole = new FlowDollars(1.25)
            .Plus(FlowDollars.Of(null, "no price for 'a'"))
            .Plus(FlowDollars.Of(0.75, null))
            .Plus(FlowDollars.Of(null, "no price for 'b'"));

        Assert.Equal(new FlowDollars(2.0, "no price for 'a'"), whole);
        Assert.Equal(new FlowDollars(0, "a part came with no cost said or counted of it"), FlowDollars.Of(null, null));

        // One counted as far as it was said: its dollars stand, and why they are not all of it.
        Assert.Equal("at least 1.50 USD (the rest is not known: an answer was cut)", FlowDollars.Of(1.5, "an answer was cut").Said());
        Assert.Equal("at least 2.00 of 40.00 USD (the rest is not known: no price for 'a')", whole.Said(40));
        Assert.Equal("2.5 of 40 USD", new FlowDollars(2.5).Said(40, "0.####"));
    }

    /// <summary>Records what each turn handed on, as a reason step's run is charged with it.</summary>
    private sealed class SpendingEvents : IFlowRunEvents
    {
        public List<(long Tokens, double? Usd, string? Uncounted)> Spent { get; } = [];

        public void LegPlaced(string leg, bool inACopy) { }

        public void EveryLegPlaced() { }

        public void LegCopyMade(string leg) { }

        public void LegEnded(string leg) { }

        public void Used(FlowTurnSpend turn) => Spent.Add((turn.Usage.AllTokens, turn.Usd, turn.Uncounted));

        public void Held(IReadOnlyList<string> on, IReadOnlyList<DssHarness.Core.Execution.QueueAhead> ahead) { }

        public void HandoffTaken() { }

        public void PlanToldTaken() { }

        public List<string> Written { get; } = [];

        public void MessageWritten(string id) => Written.Add(id);
    }
}
