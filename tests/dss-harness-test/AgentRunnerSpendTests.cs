using DssHarness.Core.Agents;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;

namespace DssHarness.Tests;

/// <summary>
/// What the walk of a step's order records of its keys' spend, and the lane it holds: each entry's cost recorded by the
/// key's name - what the client reported where it does, else what the engine counted - and the run's requests held to
/// the client's parallel bound on one provider and key, a 429's cool-down set from when the provider said the limit
/// lifts.
/// </summary>
public sealed class AgentRunnerSpendTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Every line a run's step recorded, as the sink the request carried took them.</summary>
    private sealed class Spent : IAgentSpendSink
    {
        public List<(string Provider, string? Key, string Model, decimal Cost)> Lines { get; } = [];

        public string? Record(string provider, string? key, string model, decimal cost)
        {
            Lines.Add((provider, key, model, cost));
            return null;
        }
    }

    /// <summary>A client that works whatever its script says, remembering the run it was given.</summary>
    private sealed class Scripted(string name) : IAgentClient
    {
        public string Name { get; } = name;

        public AgentClientCapabilities Capabilities { get; } = new(
            Streaming: true,
            Thinking: true,
            WritableWhileWorking: true,
            AgentConversationHandling.Rendered,
            SchemaEnforcedOutput: false,
            AgentToolsOwner.Harness,
            AgentToolsOwner.Harness,
            ReportsCost: false,
            ["low", "high"],
            ProviderType: "none",
            ToldModelBy: "the test");

        public Func<AgentRun, IAgentEventSink, CancellationToken, Task<AgentRunResult>> Script { get; init; }
            = (_, _, _) => Task.FromResult(new AgentRunResult(AgentRunStatus.Completed, FinalText: "done"));

        public Task<AgentRunResult> RunAsync(AgentRun run, IAgentEventSink events, CancellationToken cancellationToken)
            => Script(run, events, cancellationToken);

        public async IAsyncEnumerable<AgentEvent> Stream(AgentStepRequest step, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            _ = await Script(null!, null!, cancellationToken);
            yield break;
        }
    }

    /// <summary>Starts no program: each it is asked to is counted and refused, so a client launched where none may be fails at once.</summary>
    private sealed class NoProcesses : DssHarness.Core.Processes.IProcessRunner
    {
        private int _asked;

        public int Asked => Volatile.Read(ref _asked);

        public Task<DssHarness.Core.Processes.ProcessResult> RunAsync(DssHarness.Core.Processes.ProcessRequest request, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _asked);
            throw new InvalidOperationException($"'{request.FileName}' was started, and no program may be");
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }

    /// <summary>One entry of the order, priced, so the engine can count what it used, signing in with its key's value <c>sk-</c> and the key's name.</summary>
    private static AgentRunEntry Entry(string model = "claude-opus-5-5", string key = "WORK_KEY", string client = "claude-api")
        => new(model, "anthropic", client, key, null, Usable: true)
        {
            Entries = new(
                new AgentProviderConfig { Name = "anthropic", Type = "anthropic", Currency = "USD" },
                new AgentModelConfig { Code = model, ContextTokens = 200000, MaxOutputTokens = 32000, PriceInputMiss = 5, PriceInputHit = 1, PriceOutput = 25 },
                null),
            Credential = new AgentCredential(AgentAuth.ApiKey, [new AgentKey(key, $"sk-{key}")]),
        };

    /// <summary>
    /// The lane the key named <paramref name="key"/> signs a request into, found as the account is - by a hash of the
    /// key's value, never its name - so a test that holds it holds the lane the runner enters.
    /// </summary>
    private static ClientGate LaneOfTheKey(ClientGates gates, string key)
        => gates.Lane("anthropic", DssHarness.Core.FileSystem.FileContentHash.Of(System.Text.Encoding.UTF8.GetBytes($"sk-{key}")), new ClientGateSettings(MaxParallel: 1));

    /// <summary>A step whose order and spend sink a test names, over a temporary directory.</summary>
    private static AgentStepRequest Step(IReadOnlyList<AgentRunEntry> order, Spent spent, TempDirectory temp)
        => new(
            "r1",
            "a1",
            "s1",
            Attempt: 1,
            AgentDefinition: null,
            Provider: null,
            Client: null,
            Tier: null,
            Model: order[0].Model,
            Effort: null,
            Fallback: null,
            SystemPrompt: "be terse",
            Prompt: "do it",
            ResumeTemplate: null,
            new AgentWorkspace(null, temp.Path, temp.Path, [], temp.Path, temp.Path),
            Output: null,
            Conversation: null,
            new AgentLimits(10, null, null, null),
            Mask: null)
        {
            Order = order,
            Spend = spent,
        };

    /// <summary>
    /// What a run used, at prices that make its cost plain: one part, of <paramref name="model"/> on <paramref name="key"/>,
    /// costing <paramref name="cost"/> - the engine's count of two cents where none is named - which is the whole's too.
    /// </summary>
    private static AgentUsageReport Used(long input, long output, string model = "claude-opus-5-5", string? key = "WORK_KEY", AgentCost? cost = null)
    {
        var priced = cost ?? new AgentCost(Reported: null, Counted: 0.02m);

        return new(
            new AgentUsage(input, output, 0, 0, 0, 0),
            [new AgentModelUsage(model, new AgentUsage(input, output, 0, 0, 0, 0), key, priced)],
            priced);
    }

    /// <summary>
    /// Each part of each entry's run records what it spent under the name of the key its requests were signed with: what
    /// the client reported where it does, else what the engine counted; a part no price counted records nothing, and a
    /// part signed with a login records nothing.
    /// </summary>
    [Fact]
    public async Task EachEntrysRun_RecordsWhatItsKeySpent_ByTheKeysName()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var spent = new Spent();
        var counted = new Scripted("one")
        {
            Script = (_, _, _) => Task.FromResult(new AgentRunResult(AgentRunStatus.Refused, Usage: Used(100, 50)) { DeclinedFor = "the request" }),
        };
        var reported = new Scripted("two")
        {
            Script = (_, _, _) => Task.FromResult(new AgentRunResult(
                AgentRunStatus.Refused,
                Usage: Used(100, 50, "claude-fable-5-1", "SPARE_KEY", new AgentCost(Reported: 0.07m, Counted: 0.02m)))
            {
                DeclinedFor = "the request",
            }),
        };
        var login = new Scripted("three")
        {
            Script = (_, _, _) => Task.FromResult(new AgentRunResult(AgentRunStatus.Refused, Usage: Used(100, 50, "claude-sonnet-5-0", key: null)) { DeclinedFor = "the request" }),
        };
        var done = new Scripted("four") { Script = (_, _, _) => Task.FromResult(new AgentRunResult(AgentRunStatus.Completed, FinalText: "done", Usage: Used(100, 50, "claude-haiku-5-3", "THIRD_KEY", AgentCost.Unknown))) };
        var runner = new AgentRunner([counted, reported, login, done], harness.FileSystem, Elevation.User, TimeProvider.System);

        var result = await runner.RunAsync(
            Step(
                [
                    Entry(client: "one"),
                    Entry(model: "claude-fable-5-1", key: "SPARE_KEY", client: "two"),
                    Entry(model: "claude-sonnet-5-0", key: "FOURTH_KEY", client: "three"),
                    Entry(model: "claude-haiku-5-3", key: "THIRD_KEY", client: "four"),
                ],
                spent,
                temp),
            events: null,
            Token);

        Assert.True(result.Status == AgentRunStatus.Completed, $"{result.Status}: {result.Error}");
        Assert.Equal(
            [("anthropic", "WORK_KEY", "claude-opus-5-5", 0.02m), ("anthropic", "SPARE_KEY", "claude-fable-5-1", 0.07m)],
            spent.Lines);
    }

    /// <summary>
    /// A run whose client moved through its model's keys by itself books each key's part to that key - never the whole to
    /// the key the run began on, which would have the balance choose the key that spent first.
    /// </summary>
    [Fact]
    public async Task ARunOverTwoKeys_BooksEachKeysPartToThatKey()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var spent = new Spent();
        var moved = new Scripted("one")
        {
            Script = (_, _, _) => Task.FromResult(new AgentRunResult(
                AgentRunStatus.Completed,
                FinalText: "done",
                Usage: new AgentUsageReport(
                    new AgentUsage(300, 30, 0, 0, 0, 0),
                    [
                        new AgentModelUsage("claude-opus-5-5", new AgentUsage(100, 10, 0, 0, 0, 0), "WORK_KEY", new AgentCost(Counted: 0.01m)),
                        new AgentModelUsage("claude-opus-5-5", new AgentUsage(200, 20, 0, 0, 0, 0), "SPARE_KEY", new AgentCost(Counted: 5m)),
                    ],
                    new AgentCost(Counted: 5.01m)))),
        };
        var runner = new AgentRunner([moved], harness.FileSystem, Elevation.User, TimeProvider.System);

        _ = await runner.RunAsync(Step([Entry(client: "one"), Entry(key: "SPARE_KEY", client: "one")], spent, temp), events: null, Token);

        Assert.Equal([("anthropic", "WORK_KEY", "claude-opus-5-5", 0.01m), ("anthropic", "SPARE_KEY", "claude-opus-5-5", 5m)], spent.Lines);
    }

    /// <summary>
    /// What a launch that raised had spent until then is booked to the key that spent it, by the rule of every other launch -
    /// the run stopped, or a refusal met on its way - and the run still raises what the launch raised, as it came. Red where
    /// the walk's way out of a raise books nothing (AgentRunner.SpentAsItRaisedAsync), for the next step's choice would count
    /// the key as spent less than it is.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALaunchThatRaised_BooksWhatItHadSpentToItsKey_AndTheRunRaisesItAsItCame(bool stopped)
    {
        using var temp = new TempDirectory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var spent = new Spent();
        Exception raised = stopped
            ? new OperationCanceledException(stop.Token)
            : new DssHarness.Core.Results.HarnessException(DssHarness.Core.Results.HarnessExit.Refused, "the place is shut");
        var raising = Raising(raised, stopped ? stop : null);
        var runner = new AgentRunner([raising], new HarnessFactory().FileSystem, Elevation.User, TimeProvider.System);

        var met = await Record.ExceptionAsync(() => runner.RunAsync(Step([Entry(client: "one")], spent, temp), events: null, stop.Token));

        Assert.Same(raised, met);
        Assert.Equal([("anthropic", "WORK_KEY", "claude-opus-5-5", 0.02m)], spent.Lines);
    }

    /// <summary>
    /// What a launch that raised had spent and cannot be recorded is said as any other launch's is, and the run still raises
    /// what the launch raised, as it came; a place no look can tell, met as it is recorded, is raised beside it, neither
    /// hiding the other. Red where what the recording met takes the place of what the launch raised, and where it is dropped
    /// (AgentRunner.SpentAsItRaisedAsync).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatARaisingLaunchSpent_ThatCannotBeRecorded_NeverTakesThePlaceOfWhatItRaised(bool untold)
    {
        using var temp = new TempDirectory();
        var raised = new InvalidOperationException("the sync broke");
        var place = new DssHarness.Core.FileSystem.UntoldPathException(temp.Combine("shut", "x"), temp.Combine("shut"), "is shut");
        var runner = new AgentRunner([Raising(raised, stop: null)], new HarnessFactory().FileSystem, Elevation.User, TimeProvider.System);
        var seen = new List<AgentEvent>();

        var met = await Record.ExceptionAsync(() => runner.RunAsync(
            Step([Entry(client: "one")], new Spent(), temp) with { Spend = untold ? new Unwritable(place) : new Unwritable() },
            new Collecting(seen),
            Token));

        string[] said = untold ? [] : [$"What WORK_KEY spent on 'claude-opus-5-5' could not be recorded for the balancing of keys: {Unwritable.Why}."];

        Assert.Equal(said, seen.OfType<Notice>().Select(notice => notice.Text));

        if (untold)
        {
            Assert.Equal(new DssHarness.Core.Results.KnownCauses.EndBeside(raised, place), DssHarness.Core.Results.KnownCauses.KeptBeside(met!));
        }
        else
        {
            Assert.Same(raised, met);
        }
    }

    /// <summary>
    /// What a launch that raised as the run was stopped had spent and cannot be recorded is still said, once there is room
    /// for it: the pump's room filled behind a record that holds its first event, the notice waits for room however the run
    /// stopped, and the run raises what the launch raised, as it came. Red where the notice is posted as a producer's event
    /// is, refused in the stop (AgentRunner.SpentAsync, AgentEventPump.PostOwnAsync).
    /// </summary>
    [Fact]
    public async Task WhatAStoppedRaisingLaunchSpent_ThatCannotBeRecorded_IsSaid_ThoughThePumpWasFull()
    {
        using var temp = new TempDirectory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        using var gate = new ManualResetEventSlim();
        var raised = new InvalidOperationException("the sync broke");
        var filling = new Scripted("one")
        {
            Script = async (run, events, _) =>
            {
                // The record holds the first, so the room is whole for what follows: filled, and the run stopped.
                await events.EmitAsync(new Notice("held"));

                for (var count = 0; count < AgentEventPump.Capacity; count++)
                {
                    await events.EmitAsync(new Notice("filling"));
                }

                await stop.CancelAsync();
                run.Raised!(new AgentRunResult(AgentRunStatus.Failed, Usage: Used(100, 50)));

                throw raised;
            },
        };
        var runner = new AgentRunner([filling], new HarnessFactory().FileSystem, Elevation.User, TimeProvider.System);
        var seen = new List<AgentEvent>();

        // The record lets the held event go as the spend is recorded and fails, the notice about to be posted.
        var met = await Record.ExceptionAsync(() => runner.RunAsync(
            Step([Entry(client: "one")], new Spent(), temp) with { Spend = new Unwritable(meeting: gate.Set) },
            new HeldAt("held", gate, seen),
            stop.Token));

        Assert.Same(raised, met);
        Assert.Equal(
            ["held", .. Enumerable.Repeat("filling", AgentEventPump.Capacity), $"What WORK_KEY spent on 'claude-opus-5-5' could not be recorded for the balancing of keys: {Unwritable.Why}."],
            seen.OfType<Notice>().Select(notice => notice.Text));
    }

    /// <summary>
    /// A client named <c>one</c> that raises <paramref name="raised"/> having said what its launch used - two cents of
    /// <c>WORK_KEY</c>'s - once <paramref name="stop"/>, where there is one, has stopped the run.
    /// </summary>
    private static Scripted Raising(Exception raised, CancellationTokenSource? stop)
        => new("one")
        {
            Script = async (run, _, _) =>
            {
                await (stop?.CancelAsync() ?? Task.CompletedTask);
                run.Raised!(new AgentRunResult(AgentRunStatus.Failed, Usage: Used(100, 50)));

                throw raised;
            },
        };

    /// <summary>
    /// The run's requests go through the lane of its provider and key: the lane held while the client works - a second
    /// request of it waits - and freed when the run is done, and a 429's cool-down holding every later request of the
    /// lane until the provider said the limit lifts.
    /// </summary>
    [Fact]
    public async Task TheRunsRequests_GoThroughTheLaneOfItsProviderAndKey()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new ManualClock();
        var waits = new List<TimeSpan>();

        // The wait a spent bucket or a cool-down waits out on the standing clock: it never passes on its own, so a
        // request the cool-down holds is held for good until the test says otherwise.
        var gates = new ClientGates(clock, async (wait, cancellationToken) =>
        {
            waits.Add(wait);
            await Task.Delay(wait, clock, cancellationToken);
        });

        // The lane of the run's provider and key, bound to one at a time: made before the run, so the run's own ask
        // of it finds the bound the test wants rather than the client's built-in.
        var lane = LaneOfTheKey(gates, "WORK_KEY");
        var working = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new Scripted("claude-api")
        {
            Script = async (_, _, _) =>
            {
                started.SetResult();
                await working.Task.WaitAsync(TestBound.Hang, Token);
                return new AgentRunResult(AgentRunStatus.Completed, FinalText: "done", Usage: Used(100, 50));
            },
        };
        var runner = new AgentRunner([client], harness.FileSystem, Elevation.User, clock, gates);
        var spent = new Spent();
        var run = runner.RunAsync(Step([Entry()], spent, temp), events: null, Token);

        // The lane is held while the client works - a client that does not pace its own requests is held in it for the
        // whole run - so a second request of the same provider and key waits for the run to be done. The lane is the
        // key's own: the entry's credential holds the value, and the runner hashes the value, never the name.
        await started.Task.WaitAsync(TestBound.Hang, Token);
        var second = lane.EnterAsync(inputTokens: 0, Token);

        // An asker is let in, or made to wait, before its asking returns: one let in is so already.
        Assert.False(second.IsCompleted, "a second request was let into the lane while the run worked");
        Assert.Empty(waits);

        working.SetResult();
        _ = await run;

        // The lane is freed when the run is done: the second request is let in.
        await second.WaitAsync(TestBound.Hang, Token);
        second.Dispose();
    }

    /// <summary>A run that ended at its account's limit, with no fallback left, sets its lane's cool-down from when the provider said the limit lifts: a later request of the lane waits it out.</summary>
    [Fact]
    public async Task ARunThatEndedAtItsAccountsLimit_SetsTheLanesCoolDown()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new ManualClock();
        var waits = new List<TimeSpan>();

        var gates = new ClientGates(clock, async (wait, cancellationToken) =>
        {
            waits.Add(wait);
            await Task.Delay(wait, clock, cancellationToken);
        });

        var lane = LaneOfTheKey(gates, "WORK_KEY");
        var lifts = clock.GetUtcNow() + TimeSpan.FromMinutes(2);
        var client = new Scripted("claude-api")
        {
            Script = (_, _, _) => Task.FromResult(new AgentRunResult(AgentRunStatus.RateLimited, Error: "the account is at its limit")
            {
                Limit = new AgentAccountLimit(BalanceSpent: false, lifts, Key: "WORK_KEY"),
            }),
        };
        var runner = new AgentRunner([client], harness.FileSystem, Elevation.User, clock, gates);

        var result = await runner.RunAsync(Step([Entry()], new Spent(), temp), events: null, Token);

        Assert.Equal(AgentRunStatus.RateLimited, result.Status);

        clock.Advance(TimeSpan.FromMinutes(1));

        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var later = lane.EnterAsync(inputTokens: 0, stopping.Token);

        // Two minutes from the run's end, one of them passed: the minute left is what the later request waits.
        Assert.False(later.IsCompleted, "the later request was let into the lane in its cool-down");
        Assert.Equal([TimeSpan.FromMinutes(1)], waits);

        // Its wait is ended, so nothing of it is left waiting to take the lane after the test.
        await stopping.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => later);
    }

    /// <summary>
    /// A launch that ended at one model's limit holds that model's launches on the lane alone: another model of the same
    /// key is free to go at once.
    /// </summary>
    [Fact]
    public async Task ALaunchAtAModelsLimit_HoldsThatModelOfTheLaneAlone()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new ManualClock();
        var gates = new ClientGates(clock, (_, cancellationToken) => Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken));
        var lifts = clock.GetUtcNow() + TimeSpan.FromMinutes(2);
        var client = new Scripted("claude-code")
        {
            Script = (_, _, _) => Task.FromResult(new AgentRunResult(AgentRunStatus.RateLimited, Error: "the model is at its limit")
            {
                Limit = new AgentAccountLimit(BalanceSpent: false, lifts, Key: "WORK_KEY", Model: "claude-opus-5-5"),
            }),
        };
        var runner = new AgentRunner([client], harness.FileSystem, Elevation.User, clock, gates);

        var result = await runner.RunAsync(Step([Entry(client: "claude-code")], new Spent(), temp), events: null, Token);

        Assert.Equal(AgentRunStatus.RateLimited, result.Status);
        Assert.Equal(
            (new ClientCoolDown(TimeSpan.FromMinutes(2), "claude-opus-5-5"), (ClientCoolDown?)null),
            (LaneOfTheKey(gates, "WORK_KEY").CoolDownOf("claude-opus-5-5"), LaneOfTheKey(gates, "WORK_KEY").CoolDownOf("claude-fable-5-1")));
    }

    /// <summary>
    /// What the walk cost is every entry's own cost summed: a client's reported number - a Claude Code launch's - kept, an
    /// entry its client reports nothing of counted in at the engine's count, never dropped and never read as zero.
    /// </summary>
    [Fact]
    public async Task TheWalksCost_IsEveryEntrysOwn_TheReportedKept()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var reported = new Scripted("one")
        {
            Script = (_, _, _) => Task.FromResult(new AgentRunResult(AgentRunStatus.Refused, Usage: Used(100, 50, cost: new AgentCost(Reported: 1.80m))) { DeclinedFor = "the request" }),
        };
        var counted = new Scripted("two") { Script = (_, _, _) => Task.FromResult(new AgentRunResult(AgentRunStatus.Completed, FinalText: "done", Usage: Used(100, 50))) };
        var runner = new AgentRunner([reported, counted], harness.FileSystem, Elevation.User, TimeProvider.System);

        var result = await runner.RunAsync(Step([Entry(client: "one"), Entry(model: "claude-fable-5-1", key: "SPARE_KEY", client: "two")], new Spent(), temp), events: null, Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal(new AgentCost(Reported: 1.82m, Counted: null), result.Usage!.Cost);
        Assert.Equal(1.82m, result.Usage.Cost!.Usd);

        // The one entry's own: what the client said, as it said it.
        var alone = await new AgentRunner([reported], harness.FileSystem, Elevation.User, TimeProvider.System)
            .RunAsync(Step([Entry(client: "one")], new Spent(), temp), events: null, Token);

        Assert.Equal(new AgentCost(Reported: 1.80m), alone.Usage!.Cost);
    }

    /// <summary>
    /// A walk where one entry's cost is known by neither the client nor the engine has an unknown cost, never zero, the
    /// price that was missing named.
    /// </summary>
    [Fact]
    public async Task AWalkWithAnEntryOfUnknownCost_HasAnUnknownCost()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var unpriced = new Scripted("one")
        {
            Script = (_, _, _) => Task.FromResult(new AgentRunResult(AgentRunStatus.Refused, Usage: Used(100, 50, cost: new AgentCost(MissingPrice: "claude-opus-5-5's priceOutput"))) { DeclinedFor = "the request" }),
        };
        var counted = new Scripted("two") { Script = (_, _, _) => Task.FromResult(new AgentRunResult(AgentRunStatus.Completed, FinalText: "done", Usage: Used(100, 50))) };
        var runner = new AgentRunner([unpriced, counted], harness.FileSystem, Elevation.User, TimeProvider.System);

        var result = await runner.RunAsync(Step([Entry(client: "one"), Entry(model: "claude-fable-5-1", key: "SPARE_KEY", client: "two")], new Spent(), temp), events: null, Token);

        Assert.Equal(new AgentCost(Reported: null, Counted: null, MissingPrice: "claude-opus-5-5's priceOutput"), result.Usage!.Cost);
        Assert.Null(result.Usage.Cost!.Usd);

        // An entry whose client said and counted nothing of what it used leaves the walk's cost unknown alike.
        var silent = new Scripted("one")
        {
            Script = (_, _, _) => Task.FromResult(new AgentRunResult(AgentRunStatus.Refused, Usage: new AgentUsageReport(new AgentUsage(100, 50, 0, 0, 0, 0), [], null)) { DeclinedFor = "the request" }),
        };
        var unknown = await new AgentRunner([silent, counted], harness.FileSystem, Elevation.User, TimeProvider.System)
            .RunAsync(Step([Entry(client: "one"), Entry(model: "claude-fable-5-1", key: "SPARE_KEY", client: "two")], new Spent(), temp), events: null, Token);

        Assert.Equal((AgentRunStatus.Completed, AgentCost.Unknown), (unknown.Status, unknown.Usage!.Cost));
    }

    /// <summary>
    /// An entry whose launch used nothing and said no number - Claude Code rejected by its limit before any result - adds
    /// nothing to the walk's cost: the entry after it that counted its cost is the walk's whole, never made unknown by a
    /// launch that never began its work.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnEntryThatUsedNothing_LeavesTheWalksCostToTheOthers(bool emptyCost)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var rejected = new Scripted("one")
        {
            Script = (_, _, _) => Task.FromResult(new AgentRunResult(AgentRunStatus.RateLimited, Error: "five_hour", Usage: new AgentUsageReport(AgentUsage.None, [], emptyCost ? new AgentCost() : null))
            {
                Limit = new AgentAccountLimit(BalanceSpent: false, Key: "WORK_KEY"),
            }),
        };
        var counted = new Scripted("two") { Script = (_, _, _) => Task.FromResult(new AgentRunResult(AgentRunStatus.Completed, FinalText: "done", Usage: Used(100, 50, "claude-fable-5-1", "SPARE_KEY", new AgentCost(Counted: 0.40m)))) };
        var runner = new AgentRunner([rejected, counted], harness.FileSystem, Elevation.User, TimeProvider.System);

        var result = await runner.RunAsync(Step([Entry(client: "one"), Entry(model: "claude-fable-5-1", key: "SPARE_KEY", client: "two")], new Spent(), temp), events: null, Token);

        Assert.Equal((AgentRunStatus.Completed, new AgentCost(Counted: 0.40m)), (result.Status, result.Usage!.Cost));
    }

    /// <summary>
    /// What a run spent that cannot be recorded for the balancing of keys - its section held past its wait, the disk full -
    /// is said as a notice, and the step ends as it ended: the record is for choosing a key, never part of the work.
    /// </summary>
    [Fact]
    public async Task ASpendThatCannotBeRecorded_IsSaid_AndNeverEndsTheStep()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var done = new Scripted("one") { Script = (_, _, _) => Task.FromResult(new AgentRunResult(AgentRunStatus.Completed, FinalText: "done", Usage: Used(100, 50))) };
        var runner = new AgentRunner([done], harness.FileSystem, Elevation.User, TimeProvider.System);
        var seen = new List<AgentEvent>();

        var result = await runner.RunAsync(Step([Entry(client: "one")], new Spent(), temp) with { Spend = new Unwritable() }, new Collecting(seen), Token);

        Assert.Equal((AgentRunStatus.Completed, "done"), (result.Status, result.FinalText));
        Assert.Equal(
            $"What WORK_KEY spent on 'claude-opus-5-5' could not be recorded for the balancing of keys: {Unwritable.Why}.",
            Assert.Single(seen.OfType<Notice>()).Text);
    }

    /// <summary>
    /// A spend recorded whose record could not drop, after the line, what it no longer reads is said as a notice of its own -
    /// the line kept, the upkeep's failure in its own words - and the step ends as it ended. Red where the upkeep's failure
    /// goes unsaid.
    /// </summary>
    [Fact]
    public async Task ASpendRecordedWhoseRecordCouldNotDropWhatItNoLongerReads_IsSaidApartFromTheLine()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var done = new Scripted("one") { Script = (_, _, _) => Task.FromResult(new AgentRunResult(AgentRunStatus.Completed, FinalText: "done", Usage: Used(100, 50))) };
        var runner = new AgentRunner([done], harness.FileSystem, Elevation.User, TimeProvider.System);
        var seen = new List<AgentEvent>();
        var upkept = new Upkept();

        var result = await runner.RunAsync(Step([Entry(client: "one")], new Spent(), temp) with { Spend = upkept }, new Collecting(seen), Token);

        Assert.Equal((AgentRunStatus.Completed, "done"), (result.Status, result.FinalText));
        Assert.Equal(["WORK_KEY"], upkept.Keys);
        Assert.Equal(
            $"What WORK_KEY spent on 'claude-opus-5-5' was recorded for the balancing of keys; what the record no longer reads could not be dropped, and the next entry tries again: {Upkept.Why}",
            Assert.Single(seen.OfType<Notice>()).Text);
    }

    /// <summary>
    /// A step budgeted in dollars is never started on a model without a price of each kind its client is billed by, on
    /// every client and before any is taken: a claude-code launch writes both caches, so a model priced for input and
    /// output alone is refused, naming the keys to fill - its cost could never be charged to the budget. So is a step no
    /// bound of its own holds, in a run that budgets dollars.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStepBudgetedInDollars_IsNeverStarted_OnAModelWithoutThePricesItsClientIsBilledBy(bool byItsRun)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var started = new NoProcesses();
        using var fetch = new DssHarness.Core.Web.HarnessFetch(new RunningToolDouble("1.2.3"), WebNamesDouble.AllPublic, new WebEndpoint(_ => WebEndpoint.Page("page", "text/plain")));
        var tools = new DssHarness.Core.Agents.Runtime.AgentToolHost(harness.FileSystem, harness.Platform, harness.GitClient, new PhaseRunner(started, harness.FileSystem, harness.Output), harness.ChildSessions, fetch, new RunningToolDouble("1.2.3"), TimeProvider.System);
        var code = new DssHarness.Core.Agents.ClaudeCode.ClaudeCodeClient(started, harness.FileSystem, harness.Platform, harness.ChildSessions, TimeProvider.System, tools);
        var runner = new AgentRunner([code], harness.FileSystem, Elevation.User, TimeProvider.System);

        var result = await runner.RunAsync(
            Step([Entry(client: code.Name)], new Spent(), temp) with { Limits = new AgentLimits(10, byItsRun ? null : 5m, null, null) { RunsDollars = byItsRun } },
            events: null,
            Token);

        Assert.Equal(
            (AgentRunStatus.NotStarted, AgentNotStartedBecause.ConfigurationWrong, "client 'claude-code' was not started: no price for 'claude-opus-5-5' (providers 'anthropic', model 'claude-opus-5-5': priceCacheWrite, priceCacheWrite1h), and a budget is charged with the cost counted from them", 0),
            (result.Status, result.NotStartedBecause, result.Error, started.Asked));
        Assert.Equal(AgentPrices.EveryRequestUses with { CacheWriteTokens = 1, CacheWrite1hTokens = 1 }, ((IAgentClient)code).BilledBy(Entry().Entries!));
    }

    /// <summary>
    /// A later entry of a budgeted step without the prices its client is billed by is handed to the serving client as one
    /// it may not take, with the reason, and passed over where the walk reaches it - never asked; a provider whose prices
    /// are in another currency is refused alike. A step with no budget takes it.
    /// </summary>
    [Fact]
    public async Task ALaterEntryWithoutThePrices_IsPassedOver_WhereTheStepIsBudgeted()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        AgentRun? given = null;
        var declines = new Scripted("one")
        {
            Script = (run, _, _) =>
            {
                given = run;
                return Task.FromResult(new AgentRunResult(AgentRunStatus.Refused, Error: "no") { DeclinedFor = "the request" });
            },
        };
        var asked = 0;
        var later = new Scripted("two") { Script = (_, _, _) => { asked++; return Task.FromResult(new AgentRunResult(AgentRunStatus.Completed, FinalText: "done")); } };
        var runner = new AgentRunner([declines, later], harness.FileSystem, Elevation.User, TimeProvider.System);
        var priced = Entry(model: "claude-fable-5-1", client: "two");
        var euros = priced with { Entries = priced.Entries! with { Provider = new AgentProviderConfig { Name = "anthropic", Type = "anthropic", Currency = "EUR" } } };
        var seen = new List<AgentEvent>();

        var result = await runner.RunAsync(Step([Entry(client: "one"), euros], new Spent(), temp) with { Limits = new AgentLimits(10, 5m, null, null) }, new Collecting(seen), Token);

        const string Why = "providers 'anthropic' prices its models in EUR, and a budget is counted in USD";

        Assert.Equal((AgentRunStatus.Refused, 0), (result.Status, asked));
        Assert.Equal((false, Why), (given!.Fallback.Single().Usable, given.Fallback.Single().WhyNot));
        Assert.Equal(("claude-fable-5-1", $"client 'two' was not started: {Why}"), (Assert.Single(seen.OfType<FallbackPassedOver>()).Model, seen.OfType<FallbackPassedOver>().Single().Why));

        var free = await runner.RunAsync(Step([Entry(client: "one"), euros], new Spent(), temp), events: null, Token);

        Assert.Equal((AgentRunStatus.Completed, 1), (free.Status, asked));
    }

    /// <summary>
    /// A launch whose lane a cool-down holds past the client's longest wait is not begun: that limit is met, as the loop
    /// reads one, and the walk moves the step to an entry the cool-down does not hold - the lane keeping it for every
    /// later step of the run. The launch never waits the hours out.
    /// </summary>
    [Fact]
    public async Task ALaunchHeldPastTheLongestWait_IsPassedOver_ToAnEntryTheCoolDownDoesNotHold()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new ManualClock();
        var waits = new List<TimeSpan>();
        var gates = new ClientGates(clock, (wait, cancellationToken) =>
        {
            waits.Add(wait);
            return Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        });
        LaneOfTheKey(gates, "WORK_KEY").RateLimited(TimeSpan.FromHours(2), "claude-opus-5-5");

        var held = new Scripted("claude-code") { Script = (_, _, _) => throw new InvalidOperationException("the held launch was begun") };
        var free = new Scripted("claude-api") { Script = (_, _, _) => Task.FromResult(new AgentRunResult(AgentRunStatus.Completed, FinalText: "done")) };
        var runner = new AgentRunner([held, free], harness.FileSystem, Elevation.User, clock, gates);
        var seen = new List<AgentEvent>();

        var result = await runner.RunAsync(Step([Entry(client: "claude-code"), Entry(model: "claude-fable-5-1", client: "claude-api")], new Spent(), temp), new Collecting(seen), Token)
            .WaitAsync(TestBound.Hang, Token);

        Assert.Equal((AgentRunStatus.Completed, "done"), (result.Status, result.FinalText));
        Assert.Empty(waits);

        var moved = Assert.Single(seen.OfType<FallbackStarted>());

        Assert.Equal(("claude-opus-5-5", "claude-fable-5-1", "limit"), (moved.FromModel, moved.ToModel, moved.Why));
        Assert.Equal(new ClientCoolDown(TimeSpan.FromHours(2), "claude-opus-5-5"), LaneOfTheKey(gates, "WORK_KEY").CoolDownOf("claude-opus-5-5"));
    }

    /// <summary>
    /// A launch waiting its turn at the gate says so - the wait and when it ends - and the run's pause ends the wait: the
    /// launch never began, so the run hands off nothing, saying why, its client is never asked, and it names no model a
    /// launch stood on. Red where the walk names the entry it waited on as the last launch's (AgentRunner, Watching.BegunOn).
    /// </summary>
    [Fact]
    public async Task ALaunchWaitingAtTheGate_IsSaid_AndThePauseEndsIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new ManualClock();
        var gates = new ClientGates(clock, (wait, cancellationToken) => Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken));
        LaneOfTheKey(gates, "WORK_KEY").RateLimited(TimeSpan.FromMinutes(2));

        var asked = 0;
        var client = new Scripted("claude-api") { Script = (_, _, _) => { asked++; return Task.FromResult(new AgentRunResult(AgentRunStatus.Completed, FinalText: "done")); } };
        var runner = new AgentRunner([client], harness.FileSystem, Elevation.User, clock, gates);
        var handoff = new AgentHandoffSignal(TimeSpan.FromSeconds(30));
        var waiting = new TaskCompletionSource<WaitingToRetry>(TaskCreationOptions.RunContinuationsAsynchronously);
        var seen = new List<AgentEvent>();

        var run = runner.RunAsync(Step([Entry()], new Spent(), temp) with { Handoff = handoff }, new Collecting(seen, waiting), Token);
        var wait = await waiting.Task.WaitAsync(TestBound.Hang, Token);

        Assert.Equal(
            ($"the run waits for {ClientGate.CoolDown}", TimeSpan.FromMinutes(2), clock.GetUtcNow() + TimeSpan.FromMinutes(2)),
            (wait.Cause, wait.Delay, wait.Until));

        handoff.Ask();
        var result = await run.WaitAsync(TestBound.Hang, Token);

        Assert.Equal((AgentRunStatus.HandedOff, AgentRunner.PausedAtTheGate, (string?)null), (result.Status, result.Handoff!.WhyNone, result.LastModel));
        Assert.Equal(0, asked);
    }

    /// <summary>
    /// A launch every place of whose lane is taken says so before it waits, in its stream and to the run, with the setting that
    /// gives the lane its places, and says that it is over as it begins. Red where it stands with nothing said.
    /// </summary>
    [Fact]
    public async Task ALaunchWaitingForAPlaceOfItsLane_IsSaid_ToTheRunToo_UntilItBegins()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new ManualClock();
        var gates = new ClientGates(clock, (_, _) => Task.CompletedTask);
        var place = await LaneOfTheKey(gates, "WORK_KEY").EnterAsync(0, Token);
        var client = new Scripted("claude-api") { Script = (_, _, _) => Task.FromResult(new AgentRunResult(AgentRunStatus.Completed, FinalText: "done")) };
        var runner = new AgentRunner([client], harness.FileSystem, Elevation.User, clock, gates);
        var told = new List<string?>();
        var waits = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var seen = new List<AgentEvent>();

        var run = runner.RunAsync(
            Step([Entry()], new Spent(), temp) with { WaitsFor = why => { told.Add(why); waits.TrySetResult(); } },
            new Collecting(seen, new TaskCompletionSource<WaitingToRetry>()),
            Token);
        await waits.Task.WaitAsync(TestBound.Hang, Token);
        Assert.Equal([ClientGate.PlacesTaken(1)], told);

        place.Dispose();
        Assert.Equal(AgentRunStatus.Completed, (await run.WaitAsync(TestBound.Hang, Token)).Status);
        Assert.Equal([ClientGate.PlacesTaken(1), null], told);
        Assert.Contains($"the launch waits for {ClientGate.PlacesTaken(1)}", seen.OfType<Notice>().Select(notice => notice.Text));
    }

    /// <summary>
    /// A failed agent waiting to be tried again is a wait the run's pause ends: the step ends handed off at once, saying it
    /// paused while it waited and what failed, and the launch it waited for is never begun - however long the backoff.
    /// </summary>
    [Fact]
    public async Task AFailedAgentWaitingToBeTriedAgain_IsEndedByThePause_AndBeginsNoLaunch()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var asked = 0;
        var client = new Scripted("claude-api") { Script = (_, _, _) => { asked++; return Task.FromResult(new AgentRunResult(AgentRunStatus.Failed, Error: "boom")); } };
        var runner = new AgentRunner([client], harness.FileSystem, Elevation.User, new LateTimers());
        var handoff = new AgentHandoffSignal(TimeSpan.FromSeconds(30));
        var waiting = new TaskCompletionSource<WaitingToRetry>(TaskCreationOptions.RunContinuationsAsynchronously);
        var seen = new List<AgentEvent>();

        var run = runner.RunAsync(Step([Entry()], new Spent(), temp) with { Handoff = handoff, Retries = 2, BackoffSeconds = 600 }, new Collecting(seen, waiting), Token);
        var wait = await waiting.Task.WaitAsync(TestBound.Hang, Token);

        Assert.Equal(("the agent failed: boom", 1, 2, TimeSpan.FromSeconds(600)), (wait.Cause, wait.Attempt, wait.Of, wait.Delay));

        handoff.Ask();
        var result = await run.WaitAsync(TestBound.Hang, Token);

        Assert.Equal((AgentRunStatus.HandedOff, $"{AgentRunner.PausedWhileItWaited}: boom", 1), (result.Status, result.Handoff!.WhyNone, asked));
    }

    /// <summary>
    /// What a failed agent's stop left is said by its retry's cause: a pause that ends the wait hands off saying the failure
    /// alone, the leftover carried by the run's result, never said again in why it has no handoff.
    /// </summary>
    [Fact]
    public async Task AFailedAgentsLeftover_IsNeverSaidAgain_ByThePauseThatEndsItsRetrysWait()
    {
        const string Left = "'c.part-1', the temporary copy made for 'c', could not be removed: it is held";
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var client = new Scripted("claude-api")
        {
            Script = (_, _, _) => Task.FromResult(new AgentRunResult(AgentRunStatus.TimedOut, Error: $"boom. Then, met beside it: {Left}.") { StopLeft = Left }),
        };
        var runner = new AgentRunner([client], harness.FileSystem, Elevation.User, new LateTimers());
        var handoff = new AgentHandoffSignal(TimeSpan.FromSeconds(30));
        var waiting = new TaskCompletionSource<WaitingToRetry>(TaskCreationOptions.RunContinuationsAsynchronously);
        var seen = new List<AgentEvent>();

        var run = runner.RunAsync(Step([Entry()], new Spent(), temp) with { Handoff = handoff, Retries = 2, BackoffSeconds = 600 }, new Collecting(seen, waiting), Token);

        Assert.Equal($"the agent failed: boom. Then, met beside it: {Left}.", (await waiting.Task.WaitAsync(TestBound.Hang, Token)).Cause);

        handoff.Ask();
        var result = await run.WaitAsync(TestBound.Hang, Token);

        Assert.Equal(
            (AgentRunStatus.HandedOff, $"{AgentRunner.PausedWhileItWaited}: boom.", null, Left, null),
            (result.Status, result.Handoff!.WhyNone, result.StopLeft, result.EarlierLeft, result.Problem()));
    }

    /// <summary>
    /// A pause asked while a launch ends that moves the step begins no launch after it: the step ends handed off between
    /// the two, and the entry it would have moved to is never asked.
    /// </summary>
    [Fact]
    public async Task APauseAskedAsALaunchEnds_BeginsNoLaunchAfterIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var handoff = new AgentHandoffSignal(TimeSpan.FromSeconds(30));
        var declines = new Scripted("one")
        {
            Script = (_, _, _) =>
            {
                handoff.Ask();
                return Task.FromResult(new AgentRunResult(AgentRunStatus.Refused, Error: "no") { DeclinedFor = "the request" });
            },
        };
        var asked = 0;
        var later = new Scripted("two") { Script = (_, _, _) => { asked++; return Task.FromResult(new AgentRunResult(AgentRunStatus.Completed, FinalText: "done")); } };
        var runner = new AgentRunner([declines, later], harness.FileSystem, Elevation.User, TimeProvider.System);

        var result = await runner.RunAsync(Step([Entry(client: "one"), Entry(model: "claude-fable-5-1", client: "two")], new Spent(), temp) with { Handoff = handoff }, events: null, Token);

        Assert.Equal((AgentRunStatus.HandedOff, AgentRunner.PausedBeforeItsNextLaunch, 0), (result.Status, result.Handoff!.WhyNone, asked));
    }

    /// <summary>
    /// A pause asked as the walk passes over an entry whose lane a cool-down holds - a try that began no launch - begins no
    /// launch after it either: the pause reads its own request, never whether the try before it began a launch, so the step
    /// ends handed off before the entry it would have moved to, which is never asked, and names no model a launch stood on,
    /// saying no launch had begun - never "between two launches". Red where the pause between two tries is read only once a
    /// launch began, or says two launches where none began (AgentRunner.OrderedAsync).
    /// </summary>
    [Fact]
    public async Task APauseAskedAsTheWalkPassesOverAHeldEntry_BeginsNoLaunchAfterIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new ManualClock();
        var gates = new ClientGates(clock, (_, cancellationToken) => Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken));
        LaneOfTheKey(gates, "WORK_KEY").RateLimited(TimeSpan.FromHours(2), "claude-opus-5-5");
        var handoff = new AgentHandoffSignal(TimeSpan.FromSeconds(30));
        handoff.Ask();

        var held = new Scripted("claude-code") { Script = (_, _, _) => throw new InvalidOperationException("the held launch was begun") };
        var asked = 0;
        var later = new Scripted("claude-api") { Script = (_, _, _) => { asked++; return Task.FromResult(new AgentRunResult(AgentRunStatus.Completed, FinalText: "done")); } };
        var runner = new AgentRunner([held, later], harness.FileSystem, Elevation.User, clock, gates);

        var result = await runner.RunAsync(Step([Entry(client: "claude-code"), Entry(model: "claude-fable-5-1", client: "claude-api")], new Spent(), temp) with { Handoff = handoff }, events: null, Token)
            .WaitAsync(TestBound.Hang, Token);

        Assert.Equal((AgentRunStatus.HandedOff, AgentRunner.PausedBeforeItsFirstLaunch, 0, (string?)null), (result.Status, result.Handoff!.WhyNone, asked, result.LastModel));
    }

    /// <summary>
    /// A run that ended on a key its provider refused - the client handed the model's other key too, and ended before it
    /// moved to it - moves to the model's next key at once, never waiting a retry's backoff, which is for an agent that
    /// failed, and the step goes on there.
    /// </summary>
    [Fact]
    public async Task ARefusedKeyWithAnotherLeft_MovesToItAtOnce()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var keys = new List<string?>();
        var client = new Scripted("claude-api")
        {
            Script = (run, _, _) =>
            {
                var key = run.Credential?.Keys[0].Name;
                keys.Add(key);

                return Task.FromResult(key == "WORK_KEY"
                    ? new AgentRunResult(AgentRunStatus.Failed, Error: "invalid x-api-key") { KeysRefused = ["WORK_KEY"] }
                    : new AgentRunResult(AgentRunStatus.Completed, FinalText: "done"));
            },
        };
        var runner = new AgentRunner([client], harness.FileSystem, Elevation.User, new LateTimers());
        var seen = new List<AgentEvent>();

        var result = await runner.RunAsync(Step([Entry(), Entry(key: "OTHER_KEY")], new Spent(), temp) with { Retries = 2, BackoffSeconds = 600 }, new Collecting(seen), Token)
            .WaitAsync(TestBound.Hang, Token);

        Assert.Equal((AgentRunStatus.Completed, "done"), (result.Status, result.FinalText));
        Assert.Equal(["WORK_KEY", "OTHER_KEY"], keys);
        Assert.Empty(seen.OfType<WaitingToRetry>());

        var moved = Assert.Single(seen.OfType<FallbackStarted>());

        Assert.Equal(("WORK_KEY", "OTHER_KEY", "key refused"), (moved.FromKey, moved.ToKey, moved.Why));
    }

    /// <summary>A recorder whose every line fails as a section held past its wait does, or raises <paramref name="met"/> where it is given one.</summary>
    private sealed class Unwritable(Exception? met = null, Action? meeting = null) : IAgentSpendSink
    {
        public const string Why = "the section across runs is held past its wait";

        public string? Record(string provider, string? key, string model, decimal cost)
        {
            meeting?.Invoke();
            throw met ?? new DssHarness.Core.Results.HarnessException(DssHarness.Core.Results.HarnessExit.CommandFailed, Why);
        }
    }

    /// <summary>A recorder that records each line, and answers that its upkeep after the line failed.</summary>
    private sealed class Upkept : IAgentSpendSink
    {
        public const string Why = "the old week's file is held.";

        /// <summary>The key of each line recorded, in order.</summary>
        public List<string?> Keys { get; } = [];

        public string? Record(string provider, string? key, string model, decimal cost)
        {
            Keys.Add(key);
            return Why;
        }
    }

    /// <summary>A sink that collects what it is given, holding the notice <paramref name="held"/> until <paramref name="gate"/> is set.</summary>
    private sealed class HeldAt(string held, ManualResetEventSlim gate, List<AgentEvent> seen) : IAgentEventSink
    {
        public ValueTask EmitAsync(AgentEvent @event)
        {
            lock (seen)
            {
                seen.Add(@event);
            }

            if (@event is Notice notice && string.Equals(notice.Text, held, StringComparison.Ordinal))
            {
                gate.Wait(TestContext.Current.CancellationToken);
            }

            return ValueTask.CompletedTask;
        }
    }

    /// <summary>A sink that collects what it is given, telling the first wait it sees.</summary>
    private sealed class Collecting(List<AgentEvent> seen, TaskCompletionSource<WaitingToRetry>? waiting = null) : IAgentEventSink
    {
        public ValueTask EmitAsync(AgentEvent @event)
        {
            lock (seen)
            {
                seen.Add(@event);
            }

            if (@event is WaitingToRetry wait)
            {
                waiting?.TrySetResult(wait);
            }

            return ValueTask.CompletedTask;
        }
    }
}
