using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Loop;
using DssHarness.Core.Configuration;

namespace DssHarness.Tests;

/// <summary>
/// The gate: one lane per provider and key - a client that signs in with a login one lane by
/// its client - holding the client's <c>maxParallel</c> (none where its entry says none), the optional
/// buckets that pace a minute's requests, input and output tokens, and a cool-down a 429 sets for what its failure
/// covers - a model's requests on the lane, or every waiter of it. The
/// engine's step runner holds the lane a run's requests go through; here the lane is held over a clock and a wait that
/// move only when told.
/// </summary>
public sealed class ClientGateTests
{
    private static readonly DateTimeOffset At = new(2026, 10, 27, 12, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// A client whose entry says no bound has none, so as many agents as the workflow lets work are let in at once; an entry's
    /// own stand. Red where a number of the tool's holds an agent back that the workflow let start.
    /// </summary>
    [Fact]
    public async Task AnEntryThatSaysNoBound_LetsInAsManyAsAsk()
    {
        Assert.Equal(new ClientGateSettings(), ClientGateSettings.Of(null));
        var (gates, _, _) = Gates();
        var lane = gates.LaneOf("anthropic", "claude-code", entry: null, key: null);

        for (var asked = 0; asked < 32; asked++)
        {
            var entering = lane.EnterAsync(0, TestContext.Current.CancellationToken);
            Assert.True(entering.IsCompletedSuccessfully);
            _ = await entering;
        }

        var set = ClientGateSettings.Of(new AgentClientConfig { MaxParallel = 6, RequestsPerMinute = 30, InputTokensPerMinute = 100_000, OutputTokensPerMinute = 20_000 });

        Assert.Equal(new ClientGateSettings(6, 30, 100_000, 20_000), set);
    }

    /// <summary>A lane holds its client's parallel bound: a request past it waits for a slot to be released, another lane's its own.</summary>
    [Fact]
    public async Task AParallelBoundIsHeldToTheSlotsOfOneLane()
    {
        var (gates, _, _) = Gates();
        var lane = gates.Lane("anthropic", "hash-of-key-a", new ClientGateSettings(MaxParallel: 1));
        var other = gates.Lane("anthropic", "hash-of-key-b", new ClientGateSettings(MaxParallel: 1));

        var first = await lane.EnterAsync(0, TestContext.Current.CancellationToken);
        var pending = lane.EnterAsync(0, TestContext.Current.CancellationToken);
        Assert.False(pending.IsCompleted);

        // The lane's bound is the lane's alone: another key of the provider runs beside it.
        using (await other.EnterAsync(0, TestContext.Current.CancellationToken))
        {
            Assert.False(pending.IsCompleted);
        }

        first.Dispose();
        using var second = await pending.WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken);
    }

    /// <summary>A minute's requests are waited past: the third of two waits for the oldest of the minute to be a minute old.</summary>
    [Fact]
    public async Task ARequestsBucketIsWaitedPast()
    {
        var (gates, clock, waited) = Gates();
        var lane = gates.Lane("zai", "hash-of-key", new ClientGateSettings(4, RequestsPerMinute: 2));

        using var first = await lane.EnterAsync(0, TestContext.Current.CancellationToken);
        clock.Advance(TimeSpan.FromSeconds(20));
        using var second = await lane.EnterAsync(0, TestContext.Current.CancellationToken);
        Assert.Empty(waited);

        using var third = await lane.EnterAsync(0, TestContext.Current.CancellationToken);

        Assert.Equal([TimeSpan.FromSeconds(40)], waited);
        Assert.Equal(At.AddSeconds(60), clock.GetUtcNow());
    }

    /// <summary>A request's own input tokens are counted against its bucket as it enters; a later one waits for the oldest to age out.</summary>
    [Fact]
    public async Task AnInputBucketCountsTheRequestsOwn()
    {
        var (gates, clock, waited) = Gates();
        var lane = gates.Lane("anthropic", "hash-of-key", new ClientGateSettings(4, InputTokensPerMinute: 100));

        using var first = await lane.EnterAsync(60, TestContext.Current.CancellationToken);
        clock.Advance(TimeSpan.FromSeconds(30));
        using var second = await lane.EnterAsync(60, TestContext.Current.CancellationToken);

        Assert.Equal([TimeSpan.FromSeconds(30)], waited);
        Assert.Equal(At.AddSeconds(60), clock.GetUtcNow());
    }

    /// <summary>An answer's output tokens are charged once they are had: a lane whose last minute answered its fill waits for the oldest to age out.</summary>
    [Fact]
    public async Task AnOutputBucketIsChargedByTheAnswer()
    {
        var (gates, clock, waited) = Gates();
        var lane = gates.Lane("anthropic", "hash-of-key", new ClientGateSettings(4, OutputTokensPerMinute: 100));

        var first = await lane.EnterAsync(0, TestContext.Current.CancellationToken);
        first.Answered(80);
        first.Dispose();
        clock.Advance(TimeSpan.FromSeconds(10));

        var second = await lane.EnterAsync(0, TestContext.Current.CancellationToken);
        Assert.Empty(waited);

        second.Answered(60);
        second.Dispose();
        clock.Advance(TimeSpan.FromSeconds(10));

        using var third = await lane.EnterAsync(0, TestContext.Current.CancellationToken);

        Assert.Equal([TimeSpan.FromSeconds(40)], waited);
        Assert.Equal(At.AddSeconds(60), clock.GetUtcNow());
    }

    /// <summary>A 429's cool-down of the whole lane holds every waiter of it, a later or longer one holding past a sooner one.</summary>
    [Fact]
    public async Task ACoolDownA429Sets_HoldsEveryWaiter()
    {
        var (gates, clock, waited) = Gates();
        var lane = gates.Lane("anthropic", "hash-of-key", new ClientGateSettings(2));

        lane.RateLimited(TimeSpan.FromSeconds(30));
        lane.RateLimited(TimeSpan.FromSeconds(10));

        using var first = await lane.EnterAsync(0, TestContext.Current.CancellationToken);

        Assert.Equal([TimeSpan.FromSeconds(30)], waited);
        Assert.Equal(At.AddSeconds(30), clock.GetUtcNow());

        // A sooner cool-down never shortens the one in force; a lane is free the moment it lifts.
        lane.RateLimited(TimeSpan.Zero);
        using var second = await lane.EnterAsync(0, TestContext.Current.CancellationToken);
        Assert.Single(waited);
    }

    /// <summary>
    /// A request whose own input is more than the input bucket holds in a minute waits for the bucket to be empty and
    /// then goes in alone: no minute could ever hold it beside another, and waiting for one that does would wait forever.
    /// </summary>
    [Fact]
    public async Task ARequestLargerThanTheInputBucket_GoesInAloneOnceTheBucketIsEmpty()
    {
        // Each wait yields and is bounded, so a request that would wait forever fails the test and stops waiting.
        var clock = new ManualClock(At);
        var waited = new List<TimeSpan>();
        var gates = new ClientGates(clock, async (wait, cancellation) =>
        {
            waited.Add(wait);
            clock.Advance(wait);
            await Task.Yield();
            cancellation.ThrowIfCancellationRequested();
        });
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        bounded.CancelAfter(TestBound.Hang.Span);
        var lane = gates.Lane("anthropic", "hash-of-key", new ClientGateSettings(4, InputTokensPerMinute: 100));

        using var first = await lane.EnterAsync(60, bounded.Token);
        clock.Advance(TimeSpan.FromSeconds(10));
        using var large = await lane.EnterAsync(500, bounded.Token);

        Assert.Equal([TimeSpan.FromSeconds(50)], waited);

        // The large one is the minute's whole: the next waits for it to age out.
        using var next = await lane.EnterAsync(10, bounded.Token);

        Assert.Equal([TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(60)], waited);
    }

    /// <summary>
    /// The lane's minutes and its cool-down are counted on the clock's timestamps: a wall clock stepped back holds no
    /// lane longer than the time the provider asked for, and one stepped forward lets none in sooner.
    /// </summary>
    [Fact]
    public async Task AWallClockStepped_HoldsTheLaneNoLongerAndNoShorter()
    {
        var clock = new SteppedWallClock(At);
        var waited = new List<TimeSpan>();
        var gates = new ClientGates(clock, (wait, _) =>
        {
            waited.Add(wait);
            clock.Advance(wait);
            return Task.CompletedTask;
        });
        var lane = gates.Lane("anthropic", "hash-of-key", new ClientGateSettings(2, RequestsPerMinute: 1));

        lane.RateLimited(TimeSpan.FromSeconds(30));
        clock.StepWall(TimeSpan.FromHours(-1));

        using var first = await lane.EnterAsync(0, TestContext.Current.CancellationToken);

        Assert.Equal([TimeSpan.FromSeconds(30)], waited);

        clock.StepWall(TimeSpan.FromHours(2));

        using var second = await lane.EnterAsync(0, TestContext.Current.CancellationToken);

        Assert.Equal([TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60)], waited);
    }

    /// <summary>Each wait of the lane is told before it is waited - how long, and what holds the lane - so the caller says it rather than going silent.</summary>
    [Fact]
    public async Task EachWait_IsToldBeforeItIsWaited()
    {
        var (gates, _, _) = Gates();
        var lane = gates.Lane("anthropic", "hash-of-key", new ClientGateSettings(2, RequestsPerMinute: 1));
        var told = new List<(TimeSpan? Wait, string Why)>();

        lane.RateLimited(TimeSpan.FromSeconds(5));

        using var first = await lane.EnterAsync(0, model: null, (wait, why) => { told.Add((wait, why)); return ValueTask.CompletedTask; }, TestContext.Current.CancellationToken);
        using var second = await lane.EnterAsync(0, model: null, (wait, why) => { told.Add((wait, why)); return ValueTask.CompletedTask; }, TestContext.Current.CancellationToken);

        Assert.Equal([(TimeSpan.FromSeconds(5), ClientGate.CoolDown), (TimeSpan.FromSeconds(60), ClientGate.RequestsSpent)], told);
        Assert.Null(lane.CoolDownOf(model: null));
    }

    /// <summary>
    /// A request that waits for a place says so before it waits, with how many places there are and the setting that says it, and no
    /// time, for none is known. Red where a launch stands with nothing said.
    /// </summary>
    [Fact]
    public async Task AWaitForAPlace_IsToldBeforeItIsWaited_NamingItsSetting()
    {
        var (gates, _, _) = Gates();
        var lane = gates.LaneOf("anthropic", "claude-code", new AgentClientConfig { MaxParallel = 1 }, key: null);
        var told = new List<(TimeSpan? Wait, string Why)>();
        var first = await lane.EnterAsync(0, TestContext.Current.CancellationToken);

        var second = lane.EnterAsync(0, model: null, (wait, why) => { told.Add((wait, why)); return ValueTask.CompletedTask; }, TestContext.Current.CancellationToken);

        Assert.False(second.IsCompleted);
        Assert.Equal([((TimeSpan?)null, "one of the 1 its client's maxParallel (agentClients) lets be under way at once to end")], told);

        first.Dispose();
        (await second.WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken)).Dispose();
        _ = Assert.Single(told);
    }

    /// <summary>
    /// A cool-down is scoped as the 429 that set it: a model's rate limit holds that model's requests on the key and no
    /// other model's, and an account's limit - the key's whole - holds every model's.
    /// </summary>
    [Fact]
    public async Task ACoolDown_HoldsWhatItsFailureCovers_AndNothingElse()
    {
        var (gates, clock, waited) = Gates();
        var lane = gates.Lane("anthropic", "hash-of-key", Settings);

        lane.Met(new ChatFailure(ChatFailureKind.RateLimited, "slow down", RetryAfter: TimeSpan.FromMinutes(10)), "claude-opus-5-5");

        Assert.Equal(new ClientCoolDown(TimeSpan.FromMinutes(10), "claude-opus-5-5"), lane.CoolDownOf("claude-opus-5-5"));
        Assert.Null(lane.CoolDownOf("claude-sonnet-5-0"));

        using (await lane.EnterAsync(0, "claude-sonnet-5-0", waiting: null, TestContext.Current.CancellationToken))
        {
            Assert.Empty(waited);
        }

        lane.Met(new ChatFailure(ChatFailureKind.AccountLimit, "the plan is spent", Lifts: clock.GetUtcNow() + TimeSpan.FromMinutes(20)), "claude-opus-5-5");

        Assert.Equal(new ClientCoolDown(TimeSpan.FromMinutes(20), null), lane.CoolDownOf("claude-sonnet-5-0"));

        using var held = await lane.EnterAsync(0, "claude-sonnet-5-0", waiting: null, TestContext.Current.CancellationToken);

        Assert.Equal([TimeSpan.FromMinutes(20)], waited);
    }

    /// <summary>A lane's own key of the registry is a hash of the key's value: two names of one value are one lane, and a login one lane by its client.</summary>
    [Fact]
    public void ALanesKey_IsTheKeysValue_OrTheClientsLogin()
    {
        var (gates, _, _) = Gates();

        Assert.Same(gates.LaneOf("anthropic", "claude-api", null, new AgentKey("WORK_KEY", "sk-1")), gates.LaneOf("anthropic", "claude-api", null, new AgentKey("SPARE_KEY", "sk-1")));
        Assert.NotSame(gates.LaneOf("anthropic", "claude-api", null, new AgentKey("WORK_KEY", "sk-1")), gates.LaneOf("anthropic", "claude-api", null, new AgentKey("WORK_KEY", "sk-2")));
        Assert.Same(gates.Lane("anthropic", ClaudeCodeClientName(), Settings), gates.LaneOf("anthropic", ClaudeCodeClientName(), null, key: null));
    }

    /// <summary>One registry, one lane per provider and key: the same two again answer the same lane, another key its own.</summary>
    [Fact]
    public void TheRegistryLanesByProviderAndKey()
    {
        var (gates, _, _) = Gates();

        Assert.Same(gates.Lane("anthropic", "hash-of-key-a", Settings), gates.Lane("anthropic", "hash-of-key-a", Settings));
        Assert.NotSame(gates.Lane("anthropic", "hash-of-key-a", Settings), gates.Lane("anthropic", "hash-of-key-b", Settings));
        Assert.NotSame(gates.Lane("anthropic", "hash-of-key-a", Settings), gates.Lane("zai", "hash-of-key-a", Settings));

        // A client that signs in with a login is one lane by its client, whatever key would be hashed for another.
        Assert.Same(gates.Lane("anthropic", ClaudeCodeClientName(), Settings), gates.Lane("anthropic", ClaudeCodeClientName(), Settings));
    }

    /// <summary>The client's bounds are held to what they can be, and the buckets to the API clients, where the configuration is read.</summary>
    [Fact]
    public void TheClientsBoundsAreHeldToWhatTheyCanBe()
    {
        var (_, problems) = AgentProviders.Resolve(Config(
            new()
            {
                ["claude-code"] = new AgentClientConfig { MaxParallel = 0, RequestsPerMinute = 30 },
                ["glm"] = new AgentClientConfig { InputTokensPerMinute = 0 },
            }));

        Assert.Equal(
            [
                "agentClients 'claude-code' names requestsPerMinute, a key of the API clients alone (claude-api, glm): at most this many requests in any minute on one provider and key",
                "agentClients 'claude-code' maxParallel is 0; the runs of one provider and key under way at once is one or more",
                "agentClients 'glm' inputTokensPerMinute is 0; a minute's bucket is one or more, or left out",
            ],
            problems);
    }

    /// <summary>The gates, the clock they count by and the waits they waited, each wait moving the clock by what it waited.</summary>
    private static (ClientGates Gates, ManualClock Clock, List<TimeSpan> Waited) Gates()
    {
        var clock = new ManualClock(At);
        var waited = new List<TimeSpan>();

        return (new ClientGates(clock, (wait, _) =>
        {
            waited.Add(wait);
            clock.Advance(wait);
            return Task.CompletedTask;
        }), clock, waited);
    }

    private static ClientGateSettings Settings => new(2);

    private static string ClaudeCodeClientName() => DssHarness.Core.Agents.ClaudeCode.ClaudeCodeClient.ClientName;

    /// <summary>A config over both providers whose client entries are <paramref name="clients"/>, as the provider tests build one.</summary>
    private static HarnessConfig Config(Dictionary<string, AgentClientConfig> clients)
        => new()
        {
            Defaults = new HarnessDefaults { AgentTier = "balanced" },
            Providers =
            [
                new AgentProviderConfig
                {
                    Name = "anthropic",
                    Type = "anthropic",
                    Api = "https://api.anthropic.com",
                    Client = "claude-api",
                    ApiKeyNames = ["ANTHROPIC_API_KEY"],
                    Currency = "USD",
                    ReadOn = "2026-10-12",
                    Models = [new AgentModelConfig { Code = "claude-sonnet-5-5", Name = "Claude Sonnet 5.5", Efforts = ["low", "high"], Tiers = ["balanced"], ContextTokens = 1_000_000, MaxOutputTokens = 131_072 }],
                },
                new AgentProviderConfig
                {
                    Name = "zai",
                    Type = "zai",
                    Api = "https://api.z.ai",
                    Client = "glm",
                    ApiKeyNames = ["ZAI_API_KEY"],
                    Currency = "USD",
                    ReadOn = "2026-10-12",
                    Models = [new AgentModelConfig { Code = "glm-5.3", Name = "GLM 5.3", Efforts = ["low", "high"], Tiers = ["balanced"], ContextTokens = 1_000_000, MaxOutputTokens = 131_072 }],
                },
            ],
            TierConfig = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["balanced"] = ["claude-sonnet-5-5", "glm-5.3"],
            },
            AgentClients = clients,
        };
}
