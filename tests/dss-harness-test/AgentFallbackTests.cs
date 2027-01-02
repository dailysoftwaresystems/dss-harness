using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Loop;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Web;

namespace DssHarness.Tests;

/// <summary>
/// The engine's fallback: a declined request, an account at its limit and a key the
/// provider refuses move a step through its order - inside the one conversation on the same provider and client, across
/// clients with the step's prompt - each model's keys before the next model, a limit passed over by what it covers, and
/// what each move records.
/// </summary>
public sealed class AgentFallbackTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly HarnessFactory _harness = new();
    private readonly RecordedEvents _events = new();
    private readonly List<IDisposable> _opened = [];
    private readonly FakeChat _chat = new();
    private readonly string _worktree;
    private readonly string _step;
    private readonly string _sessions;

    public AgentFallbackTests()
    {
        string Real(string name) => _harness.FileSystem.ResolveLinks(Directory.CreateDirectory(_temp.Combine(name)).FullName);

        _worktree = Real("worktree");
        var agent = Path.Combine(Real("run"), "agents", "a1");
        _step = Path.Combine(agent, "steps", "s1");
        _sessions = Path.Combine(agent, "sessions");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        foreach (var opened in _opened)
        {
            opened.Dispose();
        }

        _temp.Dispose();
    }

    /// <summary>
    /// A decline part way through an answer moves the run to its next model of the same provider and client - the same
    /// request sent again with the model changed - and the part is thrown away: none of it in the answer, none in the
    /// conversation, and every later request on the model that took over.
    /// </summary>
    [Fact]
    public async Task ADeclinePartWay_IsThrownAway_AndTheNextModelTakesTheConversation()
    {
        _chat
            .Reply(new ChatPart.Began(FakeChat.Model), new ChatPart.Text("thrown "), new ChatPart.Answered(FakeChat.Said("thrown ", stop: ChatStop.Declined, category: "cyber")))
            .Answer(FakeChat.Said("done", model: "claude-opus-4-8"));

        var result = await Ran(Run() with { Fallback = [Entry("claude-opus-4-8", "anthropic")] });

        Assert.Equal((AgentRunStatus.Completed, "done"), (result.Status, result.FinalText));
        Assert.Equal(["claude-opus-5-5", "claude-opus-4-8"], _chat.Requests.Select(request => request.Model));
        Assert.Equal(["claude-opus-5-5", "claude-opus-4-8"], result.Served.Select(served => served.Model));

        var moved = Assert.Single(_events.All.OfType<FallbackStarted>());

        Assert.Equal(
            ("claude-opus-5-5", "anthropic", "claude-api", "claude-opus-4-8", "anthropic", "claude-api", "declined (cyber)", AgentFallback.SentAgain, 1, true, false, "WORK_KEY", "WORK_KEY"),
            (moved.FromModel, moved.FromProvider, moved.FromClient, moved.ToModel, moved.ToProvider, moved.ToClient, moved.Why, moved.How, moved.Turn, moved.ThrewAway, moved.CreditAsked, moved.FromKey, moved.ToKey));
        Assert.Equal("the model declined the request: the turn is thrown away, and none of it is the agent's", Assert.Single(_events.All.OfType<TurnRestarted>(), restarted => restarted.Why.StartsWith("the model declined", StringComparison.Ordinal)).Why);

        // The declined turn was stored never: the conversation holds the first message and the taking model's answer.
        Assert.Equal(["user", "assistant"], [.. ReadConversation().Select(message => (string)System.Text.Json.Nodes.JsonNode.Parse(message)!["role"]!)]);
        Assert.DoesNotContain("thrown", string.Concat(ReadConversation()), StringComparison.Ordinal);
    }

    /// <summary>
    /// An entry the run moved to that the provider does not serve is passed over, as the runner passes over one that cannot be
    /// started: the move that brought the run there goes on to the entry after it, in the same conversation, whether or not
    /// the run had an answer before.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnEntryMovedToThatIsNotServed_IsPassedOver_AndTheMoveGoesOnToTheNext(bool declined)
    {
        _ = declined
            ? _chat.Answer(FakeChat.Said("no", stop: ChatStop.Declined, category: "cyber"))
            : _chat.Fail(new ChatFailure(ChatFailureKind.AccountLimit, "the plan is spent"));
        _chat
            .Fail(new ChatFailure(ChatFailureKind.Unserved, "the model is not given this organization by hidden-value"))
            .Answer(FakeChat.Said("done", model: "claude-haiku-5-5"));

        var result = await Ran(Run() with
        {
            Mask = new Masking("hidden-value"),
            Fallback =
            [
                Entry("claude-opus-4-8", key: "SPARE_KEY", credential: new AgentCredential(AgentAuth.ApiKey, [new AgentKey("SPARE_KEY", "sk-2")])),
                Entry("claude-haiku-5-5", key: "SPARE_KEY", credential: new AgentCredential(AgentAuth.ApiKey, [new AgentKey("SPARE_KEY", "sk-2")])),
            ],
        });

        Assert.Equal((AgentRunStatus.Completed, "done"), (result.Status, result.FinalText));
        Assert.Equal(["claude-opus-5-5", "claude-opus-4-8", "claude-haiku-5-5"], _chat.Requests.Select(request => request.Model));
        Assert.Equal(_chat.Requests[0].Messages, _chat.Requests[2].Messages);
        Assert.Equal(new FallbackPassedOver("claude-opus-4-8", "the model is not given this organization by ***", Unserved: true, Provider: "anthropic", Client: "claude-api", Key: "SPARE_KEY"), Assert.Single(_events.All.OfType<FallbackPassedOver>()));

        var why = declined ? "declined (cyber)" : "limit: the plan is spent";
        Assert.Equal(
            [("claude-opus-5-5", "claude-opus-4-8", why), ("claude-opus-5-5", "claude-haiku-5-5", why)],
            _events.All.OfType<FallbackStarted>().Select(moved => (moved.FromModel, moved.ToModel, moved.Why)));
    }

    /// <summary>
    /// Where no entry is left after one the provider does not serve, the ending the run moved on from stands - the decline
    /// with its category, for the runner to go on from - and never the unserved model's.
    /// </summary>
    [Fact]
    public async Task AnEntryMovedToThatIsNotServed_WithNoneAfterIt_LeavesTheEndingMovedOnFrom()
    {
        _chat
            .Answer(FakeChat.Said("no", stop: ChatStop.Declined, category: "cyber"))
            .Fail(new ChatFailure(ChatFailureKind.Unserved, "the model is not given this organization"));

        var result = await Ran(Run() with { Fallback = [Entry("claude-opus-4-8")] });

        Assert.Equal((AgentRunStatus.Refused, "cyber", (AgentNotStartedBecause?)null), (result.Status, result.DeclinedFor, result.NotStartedBecause));
        Assert.Equal(new FallbackPassedOver("claude-opus-4-8", "the model is not given this organization", Unserved: true, Provider: "anthropic", Client: "claude-api", Key: "WORK_KEY"), Assert.Single(_events.All.OfType<FallbackPassedOver>()));
        Assert.Equal(2, _chat.Requests.Count);
    }

    /// <summary>
    /// A run whose client moved to an entry its provider does not serve began and stands: the loop's own events, counted as a
    /// step's spend is, leave its launch begun as its session opened, and put back the model, effort and fallback that move
    /// changed alone - the run goes on to the model that answers, moved from the first, or ends on the model that declined
    /// where none is left. Red where the entry not served is said as one the walk tried (ToolLoop.SendAsync), and where the
    /// spend takes the launch back for it or leaves the run on the entry that answered nothing (AgentRunSpend.EmitAsync).
    /// </summary>
    /// <param name="answers">Whether an entry after the one not served answers.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARunWhoseClientMovedToAnEntryNotServed_BeganAndStandsOnWhatServedIt(bool answers)
    {
        _chat
            .Answer(FakeChat.Said("no", stop: ChatStop.Declined, category: "cyber"))
            .Fail(new ChatFailure(ChatFailureKind.Unserved, "the model is not given this organization"));

        if (answers)
        {
            _chat.Answer(FakeChat.Said("done", model: "claude-fable-5-1"));
        }

        var result = await Ran(Run() with
        {
            Effort = "low",
            Fallback = [Entry("claude-opus-4-8", effort: "high"), .. answers ? [Entry("claude-fable-5-1", effort: "max")] : Array.Empty<AgentRunEntry>()],
        });
        var spend = new AgentRunSpend(AgentRunSpendTests.Anthropic(), FakeChat.Model, effort: "low");

        foreach (var happened in _events.All)
        {
            await spend.EmitAsync(happened);
        }

        var began = _events.All.OfType<SessionStarted>().Single().At;
        var account = spend.Account();

        Assert.Equal(answers ? AgentRunStatus.Completed : AgentRunStatus.Refused, result.Status);
        Assert.Equal((true, (DateTimeOffset?)began, true), (spend.Began, spend.BeganAt, new FlowAskedCost(spend).Ran));
        Assert.Equal(answers ? ("claude-fable-5-1", "max") : (FakeChat.Model, "low"), (account.Model!, account.Effort!));
        Assert.Equal(answers ? FakeChat.Model : null, account.FallbackFrom);
        Assert.Equal(answers ? "declined (cyber)" : null, account.FallbackReason);
    }

    /// <summary>
    /// The move past an entry its provider does not serve carries what the move there did: the credit the declined request
    /// left goes with the same request to the entry after it. Red where the move onward drops it (ToolLoop.PlannedFor).
    /// </summary>
    [Fact]
    public async Task TheCreditOfADeclinedRequest_GoesPastAnEntryNotServed_ToTheOneThatAnswers()
    {
        _chat
            .Answer(FakeChat.Said("no", stop: ChatStop.Declined, category: "cyber") with { Credit = new AgentFallbackCredit("tok-1", PrefillClaim: false) })
            .Fail(new ChatFailure(ChatFailureKind.Unserved, "the model is not given this organization"))
            .Answer(FakeChat.Said("done", model: "claude-haiku-5-5"));

        var result = await Ran(Run() with { Fallback = [Entry("claude-opus-4-8"), Entry("claude-haiku-5-5")] });

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal([null, "tok-1", "tok-1"], _chat.Requests.Select(request => request.CreditToken?.Token));
        Assert.Equal([true, true], _events.All.OfType<FallbackStarted>().Select(moved => moved.CreditAsked));
    }

    /// <summary>
    /// A model not served on one key is asked on its next, which may be another organization's: the move past it is no
    /// decline of that model's. Red where the move onward passes the unserved model's other keys (ToolLoop.PlannedFor).
    /// </summary>
    [Fact]
    public async Task AModelNotServedOnOneKey_IsAskedOnItsNext()
    {
        _chat
            .Answer(FakeChat.Said("no", stop: ChatStop.Declined, category: "cyber"))
            .Fail(new ChatFailure(ChatFailureKind.Unserved, "the model is not given this organization"))
            .Answer(FakeChat.Said("done", model: "claude-opus-4-8"));

        var spare = new AgentCredential(AgentAuth.ApiKey, [new AgentKey("SPARE_KEY", "sk-2")]);
        var result = await Ran(Run() with { Fallback = [Entry("claude-opus-4-8"), Entry("claude-opus-4-8", key: "SPARE_KEY", credential: spare)] });

        Assert.Equal((AgentRunStatus.Completed, "done"), (result.Status, result.FinalText));
        Assert.Equal(
            [(FakeChat.Model, "WORK_KEY"), ("claude-opus-4-8", "WORK_KEY"), ("claude-opus-4-8", "SPARE_KEY")],
            _chat.Requests.Select(request => (request.Model, request.Key!.Name)));
    }

    /// <summary>
    /// A paused piece a move threw away is said by that move and by the one onward from an entry not served alike, each made
    /// from the entry whose answer it was. Red where the move onward says what was planned before the piece was known
    /// (ToolLoop.Take).
    /// </summary>
    [Fact]
    public async Task APausedPieceThrownAwayByAMove_IsSaidByTheMovePastAnEntryNotServedToo()
    {
        _chat
            .Answer(FakeChat.Said("paused ", stop: ChatStop.Paused))
            .Fail(new ChatFailure(ChatFailureKind.AccountLimit, "the plan is spent"))
            .Fail(new ChatFailure(ChatFailureKind.Unserved, "the model is not given this organization"))
            .Answer(FakeChat.Said("done", model: "claude-haiku-5-5"));

        var spare = new AgentCredential(AgentAuth.ApiKey, [new AgentKey("SPARE_KEY", "sk-2")]);
        var result = await Ran(Run() with { Fallback = [Entry("claude-opus-4-8", key: "SPARE_KEY", credential: spare), Entry("claude-haiku-5-5", key: "SPARE_KEY", credential: spare)] });

        Assert.Equal((AgentRunStatus.Completed, "done"), (result.Status, result.FinalText));
        Assert.Equal(
            [(FakeChat.Model, "claude-opus-4-8", true), (FakeChat.Model, "claude-haiku-5-5", true)],
            _events.All.OfType<FallbackStarted>().Select(moved => (moved.FromModel, moved.ToModel, moved.ThrewAway)));
    }

    /// <summary>
    /// A move after an answer cut off at its length keeps the pieces the conversation holds: the entry that takes over is
    /// sent them and goes on from them, and the answer is every piece of it. Red where a move lets go of the stored pieces
    /// (ToolLoop.LeavePaused).
    /// </summary>
    [Fact]
    public async Task AMoveAfterACutOffAnswer_KeepsThePiecesStored()
    {
        _chat
            .Answer(FakeChat.Said("first half, ", stop: ChatStop.CutOff))
            .Fail(new ChatFailure(ChatFailureKind.AccountLimit, "the plan is spent"))
            .Answer(FakeChat.Said("second half", model: "claude-opus-4-8"));

        var spare = new AgentCredential(AgentAuth.ApiKey, [new AgentKey("SPARE_KEY", "sk-2")]);
        var result = await Ran(Run() with { Fallback = [Entry("claude-opus-4-8", key: "SPARE_KEY", credential: spare)] });

        Assert.Equal((AgentRunStatus.Completed, "first half, second half"), (result.Status, result.FinalText));
        Assert.Equal(_chat.Requests[1].Messages, _chat.Requests[2].Messages);
        Assert.False(Assert.Single(_events.All.OfType<FallbackStarted>()).ThrewAway);
    }

    /// <summary>
    /// A key refused, then the model's next key whose organization is not given it: the ending is the refused key's, naming
    /// that key alone, and the walk goes on from it at once, whatever retries the step has - to the next provider's entry, the
    /// move said from the first key as a key refused, the entry not served never launched again - and the run ends on the model
    /// that answered. Red where the walk stands on the entry not served (AgentRunner's Watching), and where the ending says
    /// every key was refused (ToolLoop.KeysRefusedSaid).
    /// </summary>
    /// <param name="retries">The step's retries.</param>
    /// <param name="onward">Whether an entry of another provider follows.</param>
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(1, false)]
    public async Task AKeyRefusedThenAnEntryNotServed_MovesTheWalkFromTheRefusedKey_AtOnce(int retries, bool onward)
    {
        _chat
            .Fail(new ChatFailure(ChatFailureKind.KeyRefused, "invalid x-api-key"))
            .Fail(new ChatFailure(ChatFailureKind.Unserved, "the model is not given this organization"));

        var other = new Scripted("glm") { Script = (run, events, _) => Completed(run, events, run.Model!, turns: 1) };
        var (result, seen) = await WalkedPastAsync(
            [
                Entry(FakeChat.Model, credential: Keys("WORK_KEY")),
                Entry(FakeChat.Model, key: "SPARE_KEY", credential: Keys("SPARE_KEY")),
                .. onward ? [Entry("glm-5.3", "zai", "glm", key: null)] : Array.Empty<AgentRunEntry>(),
            ],
            retries,
            other);

        Assert.Equal(2, _chat.Requests.Count);
        Assert.Empty(seen.OfType<WaitingToRetry>());
        Assert.Equal(["WORK_KEY"], result.KeysRefused);

        if (!onward)
        {
            Assert.Equal((AgentRunStatus.Failed, "the provider refused WORK_KEY: invalid x-api-key", FakeChat.Model), (result.Status, result.Error, result.EndedOn));
            return;
        }

        Assert.Equal((AgentRunStatus.Completed, "glm-5.3"), (result.Status, result.EndedOn));

        var moved = seen.OfType<FallbackStarted>().Last();

        Assert.Equal((FakeChat.Model, "WORK_KEY", "glm-5.3", "key refused"), (moved.FromModel, moved.FromKey, moved.ToModel, moved.Why));
    }

    /// <summary>
    /// A decline, then an entry not served, with none left inside the client: the walk moves from the model that declined,
    /// never from the one that answered nothing, past every entry asked and past the declining model's other entries alone -
    /// one of the unserved model's on another client is asked - and a run that ends there ends on the model that declined.
    /// Red where the walk names the entry not served (AgentRunner's Watching), and where the entries a decline passes over
    /// are read of the last entry asked (AgentFallback.Next).
    /// </summary>
    /// <param name="onward">Whether an entry of another client follows.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADeclineThenAnEntryNotServed_MovesTheWalkFromTheModelThatDeclined(bool onward)
    {
        _chat
            .Answer(FakeChat.Said("no", stop: ChatStop.Declined, category: "cyber"))
            .Fail(new ChatFailure(ChatFailureKind.Unserved, "the model is not given this organization"));

        var other = new Scripted("glm") { Script = (run, events, _) => Completed(run, events, run.Model!, turns: 1) };
        var (result, seen) = await WalkedPastAsync(
            [
                Entry(FakeChat.Model, credential: Keys("WORK_KEY")),
                Entry("claude-opus-4-8", credential: Keys("WORK_KEY")),
                .. onward ? [Entry("claude-opus-4-8", "anthropic", "glm", key: null)] : Array.Empty<AgentRunEntry>(),
            ],
            retries: 0,
            other);

        Assert.Equal(2, _chat.Requests.Count);
        Assert.Equal(onward ? (AgentRunStatus.Completed, "claude-opus-4-8") : (AgentRunStatus.Refused, FakeChat.Model), (result.Status, result.EndedOn));
        Assert.Equal(
            [(FakeChat.Model, "claude-opus-4-8", "claude-api"), .. onward ? [(FakeChat.Model, "claude-opus-4-8", "glm")] : Array.Empty<(string, string, string)>()],
            seen.OfType<FallbackStarted>().Select(moved => (moved.FromModel, moved.ToModel, moved.ToClient)));
        Assert.All(seen.OfType<FallbackStarted>(), moved => Assert.Equal("declined (cyber)", moved.Why));
    }

    /// <summary>
    /// An entry the run moved to that began an answer is served: a request of its later refused as unserved fails the run, for
    /// the run goes on from what that model did, never from the ending moved on from.
    /// </summary>
    [Fact]
    public async Task AnEntryMovedToThatAnswered_ThenIsNotServed_FailsTheRun()
    {
        _chat
            .Fail(new ChatFailure(ChatFailureKind.AccountLimit, "the plan is spent"))
            .Fail(new ChatFailure(ChatFailureKind.Transient, "the stream broke"), written: "half")
            .Fail(new ChatFailure(ChatFailureKind.Unserved, "the model is not given this organization"));

        var result = await Ran(Run() with { Credential = Keys("WORK_KEY", "SPARE_KEY"), Fallback = [Entry("claude-opus-4-8", key: "SPARE_KEY")] });

        Assert.Equal((AgentRunStatus.Failed, "the model is not given this organization"), (result.Status, result.Error));
    }

    /// <summary>
    /// What the provider paused of a turn is part of the answer a move throws away: the entry that takes over is sent the
    /// conversation without it, its answer is the step's alone, and no credit goes with a request that is not the same.
    /// </summary>
    [Fact]
    public async Task APausedPieceOfTheTurn_IsThrownAwayByAMove()
    {
        _chat
            .Answer(FakeChat.Said("paused ", stop: ChatStop.Paused))
            .Answer(FakeChat.Said(string.Empty, stop: ChatStop.Declined, category: "cyber") with { Credit = new AgentFallbackCredit("tok-1", PrefillClaim: false) })
            .Answer(FakeChat.Said("done", model: "claude-opus-4-8"));

        var result = await Ran(Run() with { Fallback = [Entry("claude-opus-4-8")] });

        Assert.Equal((AgentRunStatus.Completed, "done"), (result.Status, result.FinalText));
        Assert.Equal(2, _chat.Requests[1].Messages.Count);
        Assert.Equal(_chat.Requests[0].Messages, _chat.Requests[2].Messages);
        Assert.Null(_chat.Requests[2].CreditToken);
        Assert.False(Assert.Single(_events.All.OfType<FallbackStarted>()).CreditAsked);
    }

    /// <summary>
    /// A move to a model the step gives another effort goes on at that level and says both: the change is told in the
    /// conversation as the provider takes it, the request carries the new level, and a provider that caches the
    /// conversation is sent top-level the level it began at - and no credit token goes with it, for it is not the same
    /// request.
    /// </summary>
    [Fact]
    public async Task AMoveToAModelOfAnotherEffort_GoesOnAtThatLevel_AndSaysBoth()
    {
        _chat
            .Answer(FakeChat.Said("no", stop: ChatStop.Declined) with { Credit = new AgentFallbackCredit("tok-1", PrefillClaim: false) })
            .Answer(FakeChat.Said("done", model: "claude-opus-4-8"));

        var result = await Ran(Run() with { Effort = "low", Fallback = [Entry("claude-opus-4-8", "anthropic", effort: "high")] });

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal(("low", "high", "low"), (_chat.Requests[0].Effort, _chat.Requests[1].Effort, _chat.Requests[1].FirstEffort));
        Assert.Null(_chat.Requests[1].CreditToken);

        var told = Assert.Single(_events.All.OfType<MessageSent>(), sent => sent.Which == AgentMessageKind.Effort);

        Assert.Equal("The step goes on at effort 'high'.", told.Text);

        // The effort message is the provider's own form, appended to the conversation: the taking model reads it.
        var message = System.Text.Json.Nodes.JsonNode.Parse(_chat.Requests[1].Messages[^1])!;

        Assert.Equal(("system", "high"), (message["role"]!.GetValue<string>(), message["output_config"]!["effort"]!.GetValue<string>()));
        Assert.Equal(("low", "high"), (Assert.Single(_events.All.OfType<FallbackStarted>()).FromEffort, _events.All.OfType<FallbackStarted>().Single().ToEffort));
    }

    /// <summary>
    /// A rate limit past the client's tries moves the run to the same model's next key first - the same request sent
    /// again with only the key changed - and the limit is said with when it lifts.
    /// </summary>
    [Fact]
    public async Task ARateLimitPastTheTries_MovesToTheSameModelsNextKeyFirst()
    {
        for (var each = 0; each <= 2; each++)
        {
            _chat.Fail(new ChatFailure(ChatFailureKind.RateLimited, "slow down", Lifts: Lifts));
        }

        _chat.Answer(FakeChat.Said("done"));

        var result = await Ran(Run() with { Credential = Keys("WORK_KEY", "SPARE_KEY") }, Terms(maxRetries: 2));

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal(["sk-1", "sk-1", "sk-1", "sk-2"], _chat.Requests.Select(request => request.Key!.Value));
        Assert.Equal(_chat.Requests[2].Messages, _chat.Requests[3].Messages);

        var moved = Assert.Single(_events.All.OfType<FallbackStarted>());

        Assert.Equal(("claude-opus-5-5", "claude-opus-5-5", "WORK_KEY", "SPARE_KEY"), (moved.FromModel, moved.ToModel, moved.FromKey, moved.ToKey));
        Assert.StartsWith("limit, until ", moved.Why, StringComparison.Ordinal);
        Assert.EndsWith(": slow down", moved.Why, StringComparison.Ordinal);
    }

    /// <summary>
    /// A spent balance is the key's whole limit: every later entry on that key is passed over - a later model's too -
    /// and the same model on another key is tried first.
    /// </summary>
    [Fact]
    public async Task ASpentBalance_PassesOverEveryEntryOnItsKey_OfAnyModel()
    {
        _chat
            .Fail(new ChatFailure(ChatFailureKind.AccountLimit, "credit balance too low", BalanceSpent: true))
            .Answer(FakeChat.Said("no", stop: ChatStop.Declined))
            .Answer(FakeChat.Said("done", model: "claude-opus-4-8"));

        var run = Run() with
        {
            Credential = Keys("WORK_KEY", "SPARE_KEY"),
            Fallback = [Entry("claude-opus-4-8", "anthropic", key: "WORK_KEY"), Entry("claude-opus-4-8", "anthropic", key: "SPARE_KEY")],
        };

        var result = await Ran(run);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal(["sk-1", "sk-2", "sk-2"], _chat.Requests.Select(request => request.Key!.Value));
        Assert.Equal(["claude-opus-5-5", "claude-opus-5-5", "claude-opus-4-8"], _chat.Requests.Select(request => request.Model));

        // The balance spent on WORK_KEY covers the later model's entry on it too: said, and passed over, in the words of
        // the fallback's one rule, which the loop and the runner both walk by.
        var passed = _events.All.OfType<FallbackPassedOver>().Single();

        Assert.Equal(("claude-opus-4-8", "the limit covers it"), (passed.Model, passed.Why));
    }

    /// <summary>
    /// A key the provider refuses is said, passed over for the rest of the run - never asked again, of this model or
    /// another - and the next entry taken: the same model's next key, and past its last key the next model's entries,
    /// each of whose keys the run has seen refused passed over and said, for a provider's models share its keys.
    /// </summary>
    [Fact]
    public async Task AKeyTheProviderRefuses_IsNeverAskedAgain_OfAnyModel()
    {
        _chat
            .Fail(new ChatFailure(ChatFailureKind.KeyRefused, "invalid sk-1"))
            .Fail(new ChatFailure(ChatFailureKind.KeyRefused, "invalid sk-2"));

        var run = Run() with
        {
            Credential = Keys("WORK_KEY", "SPARE_KEY"),
            Fallback = [Entry("claude-opus-4-8", "anthropic", key: "WORK_KEY"), Entry("claude-opus-4-8", "anthropic", key: "SPARE_KEY")],
        };

        var result = await Ran(run);

        Assert.Equal(AgentRunStatus.Failed, result.Status);
        Assert.Equal(["sk-1", "sk-2"], _chat.Requests.Select(request => request.Key!.Value));
        Assert.Equal(["claude-opus-5-5", "claude-opus-5-5"], _chat.Requests.Select(request => request.Model));
        Assert.Equal(["WORK_KEY", "SPARE_KEY"], result.KeysRefused);

        // The ending names every key the run was given, all refused - the next model's entries name the same two, for
        // a provider's models share its keys, and neither is asked again.
        Assert.Equal("the provider refused every key the run was given (WORK_KEY, SPARE_KEY): invalid sk-2", result.Error);
        Assert.Empty(_events.All.OfType<FallbackPassedOver>());
    }

    /// <summary>
    /// A declined request passes over the model's other keys - another account of the same model is asked the same and
    /// answers the same - and the next model takes over; a later entry naming one of the serving model's own keys is
    /// that key's entry already in the order, said once and never twice.
    /// </summary>
    [Fact]
    public async Task ADeclinePassesOverTheServingModelsOtherKeys()
    {
        _chat.Answer(FakeChat.Said("no", stop: ChatStop.Declined)).Answer(FakeChat.Said("done", model: "claude-opus-4-8"));

        var run = Run() with
        {
            Credential = Keys("WORK_KEY", "SPARE_KEY"),
            Fallback = [Entry("claude-opus-5-5", "anthropic", key: "SPARE_KEY"), Entry("claude-opus-4-8", "anthropic", key: "WORK_KEY"), Entry("claude-opus-4-8", "anthropic", key: "SPARE_KEY")],
        };

        var result = await Ran(run);

        Assert.Equal((AgentRunStatus.Completed, "done"), (result.Status, result.FinalText));
        Assert.Equal(["sk-1", "sk-1"], _chat.Requests.Select(request => request.Key!.Value));
        Assert.Equal(["claude-opus-5-5", "claude-opus-4-8"], _chat.Requests.Select(request => request.Model));

        var passed = Assert.Single(_events.All.OfType<FallbackPassedOver>());

        Assert.Equal(("claude-opus-5-5", "a decline passes over the model's other keys"), (passed.Model, passed.Why));
    }

    /// <summary>
    /// A credit the provider refused is answered by the same request sent again without it, no try of the service's, and the
    /// model it was sent to neither failed nor passed over. Red where the refusal is any other failure (ToolLoop.SendAsync).
    /// </summary>
    [Fact]
    public async Task ACreditTheProviderRefuses_IsAnsweredByTheSameRequestWithoutIt()
    {
        _chat
            .Answer(FakeChat.Said("no", stop: ChatStop.Declined) with { Credit = new AgentFallbackCredit("tok-1", PrefillClaim: false) })
            .Fail(new ChatFailure(ChatFailureKind.CreditRefused, "fallback_credit_token: has expired; retry without it"))
            .Answer(FakeChat.Said("done", model: "claude-opus-4-8"));

        var result = await Ran(Run() with { Fallback = [Entry("claude-opus-4-8", "anthropic")] });

        Assert.Equal((AgentRunStatus.Completed, "done"), (result.Status, result.FinalText));
        Assert.Equal(["tok-1", null], [.. _chat.Requests.Skip(1).Select(request => request.CreditToken?.Token)]);
        Assert.Equal(_chat.Requests[1].Messages, _chat.Requests[2].Messages);
        Assert.Empty(_events.All.OfType<WaitingToRetry>());
        Assert.Empty(_events.All.OfType<FallbackPassedOver>());
        Assert.Contains(
            "The provider refused the credit token the declined request left (fallback_credit_token: has expired; retry without it); the same request is sent again without it.",
            _events.All.OfType<Notice>().Select(notice => notice.Text));
    }

    /// <summary>
    /// The credit a declined request left goes with that request and no other: sent again with it while no answer to it
    /// began, and never once one did - neither with the request the answer's call makes nor with the same request after the
    /// answer broke. Red where the credit outlives the answer begun (ToolLoop.BegunAsync) and where it goes with any request
    /// (ToolLoop.Redeemable).
    /// </summary>
    /// <param name="how">What the first request that carries the credit comes to.</param>
    [Theory]
    [InlineData("answered")]
    [InlineData("not begun")]
    [InlineData("broken")]
    public async Task ACredit_GoesWithTheDeclinedRequestAlone(string how)
    {
        const string Next = "claude-opus-4-8";
        var broken = new ChatFailure(ChatFailureKind.Transient, "overloaded");
        _chat.Answer(FakeChat.Said("no", stop: ChatStop.Declined) with { Credit = new AgentFallbackCredit("tok-1", PrefillClaim: false) });
        _ = how switch
        {
            "answered" => _chat.Answer(FakeChat.Calling(new ChatCall("c1", "view_file", """{"path":"a.txt"}""")) with { Model = Next }),
            "not begun" => _chat.Fail(broken),
            _ => _chat.Reply(new ChatPart.Began(Next), new ChatPart.Text("half"), new ChatPart.Failed(broken)),
        };
        _chat.Answer(FakeChat.Said("done", model: Next));

        var result = await Ran(Run() with { Fallback = [Entry(Next)] });

        Assert.Equal((AgentRunStatus.Completed, "done"), (result.Status, result.FinalText));
        Assert.Equal([null, "tok-1", how == "not begun" ? "tok-1" : null], _chat.Requests.Select(request => request.CreditToken?.Token));
    }

    /// <summary>
    /// A credit the provider cannot read for now is waited out with the request that carries it, as any failure of the
    /// service's is; the tries for it spent, the same request goes on without it, with tries of its own, for nothing but the
    /// credit failed. Red where the spent tries end the run (ToolLoop.SendAsync).
    /// </summary>
    [Fact]
    public async Task ACreditTheProviderCannotRead_IsWaitedOut_ThenLeftOut()
    {
        const string Next = "claude-opus-4-8";
        var unread = new ChatFailure(ChatFailureKind.Transient, "fallback_credit_token: redemption temporarily unavailable", CreditUnread: true);
        var tries = Terms().MaxRetries;
        _chat.Answer(FakeChat.Said("no", stop: ChatStop.Declined) with { Credit = new AgentFallbackCredit("tok-1", PrefillClaim: false) });

        for (var at = 0; at <= tries; at++)
        {
            _chat.Fail(unread);
        }

        _chat.Fail(new ChatFailure(ChatFailureKind.Transient, "overloaded")).Answer(FakeChat.Said("done", model: Next));

        var result = await Ran(Run() with { Fallback = [Entry(Next)] });

        Assert.Equal((AgentRunStatus.Completed, "done"), (result.Status, result.FinalText));
        Assert.Equal(
            [null, .. Enumerable.Repeat("tok-1", tries + 1), null, null],
            _chat.Requests.Select(request => request.CreditToken?.Token));
        Assert.Contains(_events.All.OfType<Notice>(), notice => notice.Text.StartsWith("The provider could not read the credit token", StringComparison.Ordinal));
    }

    /// <summary>
    /// The turn a run ends in the middle of is said to be served by the model that served it: the one the last move left,
    /// where the one it moved to is not served. Red where it names the entry asked last (ToolLoop.LeaveTurnAsync).
    /// </summary>
    [Fact]
    public async Task ATurnLeftOnAnEntryNotServed_IsTheModelsThatServedIt()
    {
        _chat
            .Answer(FakeChat.Said("paused ", stop: ChatStop.Paused))
            .Fail(new ChatFailure(ChatFailureKind.AccountLimit, "the plan is spent"))
            .Fail(new ChatFailure(ChatFailureKind.Unserved, "the model is not given this organization"));

        await Ran(Run() with { Fallback = [Entry("claude-opus-4-8", key: "SPARE_KEY", credential: Keys("SPARE_KEY"))] });

        Assert.Equal(["claude-opus-5-5", "claude-opus-5-5", "claude-opus-4-8"], _chat.Requests.Select(request => request.Model));
        Assert.Equal(FakeChat.Model, Assert.Single(_events.All.OfType<TurnFinished>()).Model);
    }

    /// <summary>
    /// The model a turn is said to end on is the one the run ends on, whether it served anything or not: a decline, then the
    /// next model's service failing past its tries before any answer, end both on that next model. Red where the turn goes
    /// back to the model that declined (ToolLoop.StandsOn).
    /// </summary>
    [Fact]
    public async Task ATurnTheNextModelFailed_EndsOnIt_AsTheRunDoes()
    {
        const string Next = "claude-opus-4-8";
        _chat.Answer(FakeChat.Said("no", stop: ChatStop.Declined, category: "cyber"));

        for (var at = 0; at <= ToolLoopTerms.DefaultMaxRetries; at++)
        {
            _chat.Fail(new ChatFailure(ChatFailureKind.Transient, "overloaded"));
        }

        var (result, seen) = await WalkedPastAsync(
            [Entry(FakeChat.Model, credential: Keys("WORK_KEY")), Entry(Next, credential: Keys("WORK_KEY"))],
            retries: 0,
            new Scripted("glm"));

        Assert.Equal((AgentRunStatus.Failed, Next), (result.Status, result.EndedOn));
        Assert.Equal([FakeChat.Model, Next], seen.OfType<TurnFinished>().Select(turn => turn.Model));
    }

    /// <summary>
    /// A move is said once the new entry's lane lets its request in: a run cut while it waits there says none, and ends its
    /// turn on the model that served it, the wait alone told. Red where the move is said as it is taken
    /// (ToolLoop.SayMoveAsync).
    /// </summary>
    [Fact]
    public async Task AMoveWhoseLaneNeverLetsItIn_IsNotSaid()
    {
        var run = Run() with { Entries = LaneEntries(null), Interrupt = new AgentTurnInterrupt(), Fallback = [Entry("claude-opus-4-8", key: "SPARE_KEY", credential: new AgentCredential(AgentAuth.ApiKey, [new AgentKey("SPARE_KEY", "sk-2")]))] };
        var gates = new ClientGates(new ManualClock(), (_, cancellationToken) =>
        {
            run.Interrupt!.Interrupt();
            return Task.Delay(Timeout.Infinite, cancellationToken);
        });
        gates.LaneOf("anthropic", "claude-api", null, new AgentKey("SPARE_KEY", "sk-2")).RateLimited(TimeSpan.FromSeconds(5));
        _chat.Answer(FakeChat.Said("no", stop: ChatStop.Declined, category: "cyber"));

        var result = await Ran(run with { Gates = gates }).WaitAsync(TestBound.Hang, Token);

        Assert.Equal(AgentRunStatus.Cancelled, result.Status);
        Assert.Single(_chat.Requests);
        Assert.Single(_events.All.OfType<WaitingToRetry>());
        Assert.Empty(_events.All.OfType<FallbackStarted>());
        Assert.All(_events.All.OfType<TurnFinished>(), turn => Assert.Equal(FakeChat.Model, turn.Model));
    }

    /// <summary>
    /// An entry a move reaches whose lane holds it past the longest wait is passed over, never asked, and no move to it said:
    /// the move goes on to the entry after it, from the model it left - and where none is left the ending it moved on from
    /// stands, the walk looking on past the held entry, never beginning a launch on it. Red where the held entry's limit is
    /// taken as a move made to it (ToolLoop.PlannedFor), and where the walk asks it again (AgentRunner's Watching).
    /// </summary>
    /// <param name="inside">Whether an entry of the client's follows the held one; else one of another client does.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnEntryWhoseLaneIsHeldPastTheLongestWait_IsPassedOver_AndNoMoveToItSaid(bool inside)
    {
        const string Held = "claude-opus-4-8";
        const string After = "claude-haiku-5-5";
        var (gates, waits) = Gates();
        gates.LaneOf("anthropic", "claude-api", null, new AgentKey("HELD_KEY", "sk-9")).RateLimited(TimeSpan.FromHours(1));
        _chat.Answer(FakeChat.Said("no", stop: ChatStop.Declined, category: "cyber")).Answer(FakeChat.Said("done", model: After));

        var other = new Scripted("glm") { Script = (run, events, _) => Completed(run, events, run.Model!, turns: 1) };
        var (result, seen) = await WalkedPastAsync(
            [
                Entry(FakeChat.Model, credential: Keys("WORK_KEY")),
                Entry(Held, key: "HELD_KEY", credential: new AgentCredential(AgentAuth.ApiKey, [new AgentKey("HELD_KEY", "sk-9")])),
                inside ? Entry(After, credential: Keys("WORK_KEY")) : Entry(After, "anthropic", "glm", key: null),
            ],
            retries: 0,
            other,
            gates);

        Assert.Equal((AgentRunStatus.Completed, After), (result.Status, result.EndedOn));
        Assert.Equal(inside ? [FakeChat.Model, After] : [FakeChat.Model], _chat.Requests.Select(request => request.Model));
        Assert.Empty(waits);
        Assert.Equal([(FakeChat.Model, After, "declined (cyber)")], seen.OfType<FallbackStarted>().Select(moved => (moved.FromModel, moved.ToModel, moved.Why)));

        var passed = Assert.Single(seen.OfType<FallbackPassedOver>());

        Assert.Equal((Held, false, false), (passed.Model, passed.Tried, passed.Unserved));
        Assert.StartsWith("the lane of HELD_KEY is held by a 429's cool-down until ", passed.Why, StringComparison.Ordinal);
    }

    /// <summary>
    /// An entry held past the longest wait is passed over by the walk too where a key of the serving model between two it may
    /// take is unset, or refused by an earlier launch - the client holds that key after the model's others, so it says the
    /// entries it passes over in another order than the step's: the walk goes on past the held entry, and where none is left
    /// the decline stands. Red where the walk reads the entries passed over in the step's order (AgentRunner's
    /// Watching.LookedPast), or where one is said by its model alone (FallbackPassedOver.Of).
    /// </summary>
    /// <param name="unset">Whether the middle key is unset; else an earlier launch's provider refused it.</param>
    /// <param name="onward">Whether an entry of another client follows the held one.</param>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task AHeldEntryAfterAKeyThatMayNotBeTaken_BetweenTwoThatMay_IsPassedOverByTheWalk(bool unset, bool onward)
    {
        const string Held = "claude-opus-4-8";
        const string After = "claude-haiku-5-5";
        const string Before = "glm-5.3";
        static AgentCredential Of(string key, string value) => new(AgentAuth.ApiKey, [new AgentKey(key, value)]);

        var (gates, waits) = Gates();
        gates.LaneOf("anthropic", "claude-api", null, new AgentKey("HELD_KEY", "sk-9")).RateLimited(TimeSpan.FromHours(1));
        _chat
            .Fail(new ChatFailure(ChatFailureKind.KeyRefused, "the key was refused"))
            .Answer(FakeChat.Said("no", stop: ChatStop.Declined, category: "cyber"));

        var other = new Scripted("glm")
        {
            Script = (run, events, _) => run.Model == Before
                ? Task.FromResult(new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: "the key was refused") { KeysRefused = ["MIDDLE_KEY"] })
                : Completed(run, events, run.Model!, turns: 1),
        };
        var (result, seen) = await WalkedPastAsync(
            [
                .. unset ? Array.Empty<AgentRunEntry>() : [Entry(Before, "anthropic", "glm", key: "MIDDLE_KEY", credential: Of("MIDDLE_KEY", "sk-2"))],
                Entry(FakeChat.Model, credential: Of("WORK_KEY", "sk-1")),
                unset ? Entry(FakeChat.Model, key: "MIDDLE_KEY", usable: false) : Entry(FakeChat.Model, key: "MIDDLE_KEY", credential: Of("MIDDLE_KEY", "sk-2")),
                Entry(FakeChat.Model, key: "LAST_KEY", credential: Of("LAST_KEY", "sk-3")),
                Entry(Held, key: "HELD_KEY", credential: Of("HELD_KEY", "sk-9")),
                .. onward ? [Entry(After, "anthropic", "glm", key: null)] : Array.Empty<AgentRunEntry>(),
            ],
            retries: 0,
            other,
            gates);

        Assert.Equal(onward ? (AgentRunStatus.Completed, After) : (AgentRunStatus.Refused, FakeChat.Model), (result.Status, result.EndedOn));
        Assert.Equal(onward ? null : "cyber", result.DeclinedFor);
        Assert.Equal(["WORK_KEY", "LAST_KEY"], _chat.Requests.Select(request => request.Key!.Name));
        Assert.Empty(waits);
        Assert.Equal(
            [
                .. unset ? Array.Empty<(string, string?, string, string?)>() : [(Before, "MIDDLE_KEY", FakeChat.Model, "WORK_KEY")],
                (FakeChat.Model, "WORK_KEY", FakeChat.Model, "LAST_KEY"),
                .. onward ? [(FakeChat.Model, "LAST_KEY", After, null)] : Array.Empty<(string, string?, string, string?)>(),
            ],
            seen.OfType<FallbackStarted>().Select(moved => (moved.FromModel, moved.FromKey, moved.ToModel, moved.ToKey)));
        Assert.Equal(
            [(FakeChat.Model, "anthropic", "claude-api", "MIDDLE_KEY"), (Held, "anthropic", "claude-api", "HELD_KEY")],
            seen.OfType<FallbackPassedOver>().Select(passed => (passed.Model, passed.Provider, passed.Client, passed.Key)));
    }

    /// <summary>
    /// Two models decline, then an entry is not served: the run stands on the second, which answered last and is paid, moved
    /// from the first - the walk's next move said from it, past its own other entries, and the spend put back to it and to
    /// the move that brought the run there. Red where either goes back to the first entry (AgentRunner's Watching,
    /// AgentRunSpend.EmitAsync).
    /// </summary>
    /// <param name="onward">Whether entries of another client follow: the second model's, which its decline passes over, and one that answers.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TwoDeclinesThenAnEntryNotServed_StandOnTheSecond(bool onward)
    {
        const string Second = "claude-opus-4-8";
        _chat
            .Answer(FakeChat.Said("no", stop: ChatStop.Declined, category: "cyber"))
            .Answer(FakeChat.Said("no", model: Second, stop: ChatStop.Declined, category: "bio"))
            .Fail(new ChatFailure(ChatFailureKind.Unserved, "the model is not given this organization"));

        var other = new Scripted("glm") { Script = (run, events, _) => Completed(run, events, run.Model!, turns: 1) };
        var (result, seen) = await WalkedPastAsync(
            [
                Entry(FakeChat.Model, credential: Keys("WORK_KEY")),
                Entry(Second, effort: "high", credential: Keys("WORK_KEY")),
                Entry("claude-haiku-5-5", credential: Keys("WORK_KEY")),
                .. onward ? [Entry(Second, "anthropic", "glm", key: null), Entry("glm-5.3", "zai", "glm", key: null)] : Array.Empty<AgentRunEntry>(),
            ],
            retries: 0,
            other);

        Assert.Equal(3, _chat.Requests.Count);
        Assert.Equal(onward ? (AgentRunStatus.Completed, "glm-5.3") : (AgentRunStatus.Refused, Second), (result.Status, result.EndedOn));

        if (onward)
        {
            var moved = seen.OfType<FallbackStarted>().Last();

            Assert.Equal((Second, "glm-5.3", "declined (bio)"), (moved.FromModel, moved.ToModel, moved.Why));
            Assert.Equal((Second, "a decline passes over the model's other keys"), (seen.OfType<FallbackPassedOver>().Last().Model, seen.OfType<FallbackPassedOver>().Last().Why));
            return;
        }

        var spend = new AgentRunSpend(AgentRunSpendTests.Anthropic(), FakeChat.Model, effort: null);

        foreach (var happened in seen)
        {
            await spend.EmitAsync(happened);
        }

        var account = spend.Account();

        Assert.Equal((Second, "high", FakeChat.Model, "declined (cyber)"), (account.Model, account.Effort, account.FallbackFrom, account.FallbackReason));
    }

    /// <summary>
    /// An agent that failed past its retries moves to the next model past its model's other keys, each passed over with that
    /// cause and never a decline's. Red where the reason names a decline (AgentFallback.Next).
    /// </summary>
    [Fact]
    public async Task AFailedAgent_PassesOverItsModelsOtherKeys_SayingWhy()
    {
        var failing = new Scripted("one") { Script = (run, _, _) => Task.FromResult(new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: "it broke")) };
        var next = new Scripted("glm") { Script = (run, events, _) => Completed(run, events, "glm-5.3", turns: 1) };
        var seen = new Collecting();

        var result = await new AgentRunner([failing, next], _harness.FileSystem, Elevation.User, TimeProvider.System).RunAsync(
            Step([Entry("claude-fable-5-1", "anthropic", "one", key: "WORK_KEY"), Entry("claude-fable-5-1", "anthropic", "one", key: "SPARE_KEY"), Entry("glm-5.3", "zai", "glm", key: null)]),
            seen,
            Token);

        Assert.Equal((AgentRunStatus.Completed, "glm-5.3"), (result.Status, result.EndedOn));

        var passed = Assert.Single(seen.Seen.OfType<FallbackPassedOver>());

        Assert.Equal(("claude-fable-5-1", "a failure past the retries passes over the model's other keys"), (passed.Model, passed.Why));
    }

    /// <summary>
    /// The look at the other slices the step was given is each run's of it: the first entry's, the next one's after a move, and
    /// the run of a step with no order.
    /// </summary>
    [Fact]
    public async Task TheLookAtTheOtherSlices_IsEveryRunsOfTheStep()
    {
        Func<CancellationToken, Task<IReadOnlyList<string>>> look = _ => Task.FromResult<IReadOnlyList<string>>([]);
        var first = new Scripted("one") { Script = (run, events, _) => Refused(run, events, null, turns: 1) };
        var second = new Scripted("two") { Script = (run, events, _) => Completed(run, events, "claude-haiku-5-5", turns: 1) };
        var step = Step(order: [Entry("claude-fable-5-1", "anthropic", "one", key: "WORK_KEY"), Entry("claude-haiku-5-5", "anthropic", "two", key: "WORK_KEY")]) with { Slices = look };

        _ = await new AgentRunner([first, second], _harness.FileSystem, Elevation.User, TimeProvider.System).RunAsync(step, new Collecting(), Token);

        Assert.Same(look, first.Given!.Slices);
        Assert.Same(look, second.Given!.Slices);

        var alone = new Scripted("one");
        _ = await new AgentRunner([alone], _harness.FileSystem, Elevation.User, TimeProvider.System).RunAsync(step with { Order = [], Attempt = 2 }, new Collecting(), Token);

        Assert.Same(look, alone.Given!.Slices);
    }

    /// <summary>
    /// What a client said it moved to is that run's, not the next one's: a later run that said nothing is read from
    /// the entry the walk started it on.
    /// </summary>
    [Fact]
    public async Task WhatTheLastRunSaidItMovedTo_IsNotTheNextRunsFrom()
    {
        var first = new Scripted("one")
        {
            Script = async (run, events, _) =>
            {
                await events.EmitAsync(new FallbackStarted(run.Model!, "anthropic", "one", "claude-opus-5-5", "anthropic", "one", "limit", AgentFallback.SentAgain, 1, false, false, "WORK_KEY", "SPARE_KEY"));
                return await Refused(run, events, null, turns: 2);
            },
        };
        var second = new Scripted("two") { Script = (run, events, _) => Refused(run, events, null, turns: 1) };
        var third = new Scripted("glm") { Script = (run, events, _) => Completed(run, events, "glm-5.3", turns: 1) };
        var runner = new AgentRunner([first, second, third], _harness.FileSystem, Elevation.User, TimeProvider.System);
        var seen = new Collecting();

        var result = await runner.RunAsync(
            Step(order:
            [
                Entry("claude-fable-5-1", "anthropic", "one", key: "WORK_KEY"),
                Entry("claude-haiku-5-5", "anthropic", "two", key: "WORK_KEY"),
                Entry("glm-5.3", "zai", "glm", key: null),
            ]),
            seen,
            Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);

        // The walk's own moves - not the client's internal one - each read from where its run stood: the first from
        // what its client said it moved to, the second from the entry its run began on, never the first run's said move.
        var moves = seen.Seen.OfType<FallbackStarted>().Where(moved => moved.How == AgentFallback.NewConversation).ToList();

        Assert.Equal([("claude-opus-5-5", "claude-haiku-5-5"), ("claude-haiku-5-5", "glm-5.3")], [.. moves.Select(moved => (moved.FromModel, moved.ToModel))]);
        Assert.Equal(["SPARE_KEY", "WORK_KEY"], [.. moves.Select(moved => moved.FromKey)]);
    }

    /// <summary>
    /// What moves no step: a rate limit the client can still wait out, and an overloaded service - the provider's state,
    /// not the account's - and a context that is full; and a decline about what the prompt asks is no other model's to
    /// answer differently.
    /// </summary>
    [Fact]
    public async Task WhatMovesNoStep()
    {
        _chat.Fail(new ChatFailure(ChatFailureKind.RateLimited, "slow down", RetryAfter: TimeSpan.FromSeconds(1))).Answer(FakeChat.Said("done"));

        var waited = await Ran(Run() with { Fallback = [Entry("claude-opus-4-8", "anthropic")] });

        Assert.Equal(AgentRunStatus.Completed, waited.Status);
        Assert.Equal(2, _chat.Requests.Count);
        Assert.Equal(FakeChat.Model, _chat.Requests[1].Model);
        Assert.Empty(_events.All.OfType<FallbackStarted>());

        var overloaded = new FakeChat();
        for (var each = 0; each <= 2; each++)
        {
            overloaded.Fail(new ChatFailure(ChatFailureKind.Transient, "overloaded"));
        }

        var failed = await Ran(Run() with { Fallback = [Entry("claude-opus-4-8", "anthropic")] }, Terms(maxRetries: 2), chat: overloaded);

        Assert.Equal(AgentRunStatus.Failed, failed.Status);
        Assert.Equal(3, overloaded.Requests.Count);

        var full = new FakeChat();
        full.Fail(new ChatFailure(ChatFailureKind.ContextFull, "prompt is too long"));

        var exhausted = await Ran(Run() with { Fallback = [Entry("claude-opus-4-8", "anthropic")] }, chat: full);

        Assert.Equal(AgentRunStatus.ContextExhausted, exhausted.Status);
        Assert.Single(full.Requests);

        var extraction = new FakeChat();
        extraction.Answer(FakeChat.Said("no", stop: ChatStop.Declined, category: AgentFallback.ReasoningExtraction));

        var aboutThePrompt = await Ran(Run() with { Fallback = [Entry("claude-opus-4-8", "anthropic")] }, chat: extraction);

        Assert.Equal(AgentRunStatus.Refused, aboutThePrompt.Status);
        Assert.Equal(AgentFallback.ReasoningExtraction, aboutThePrompt.DeclinedFor);
        Assert.Single(extraction.Requests);
        Assert.DoesNotContain(_events.All, @event => @event is FallbackStarted);
    }

    /// <summary>
    /// The walk across clients: a declined request with no entry left on the client that served moves the step to its
    /// next entry on another client - a new conversation with the step's prompt - and what both did is the step's one
    /// result.
    /// </summary>
    [Fact]
    public async Task ADeclineWithNoEntryOnItsClient_MovesTheStepToAnotherClientsEntry()
    {
        var first = new Scripted("claude-code") { Script = (run, events, _) => Refused(run, events, "cyber", turns: 2) };
        var second = new Scripted("glm") { Script = (run, events, _) => Completed(run, events, "glm-5.3", turns: 3) };
        var runner = new AgentRunner([first, second], _harness.FileSystem, Elevation.User, TimeProvider.System);
        var seen = new Collecting();

        var result = await runner.RunAsync(Step(order: [Entry("claude-fable-5-1", "anthropic", "claude-code", key: null), Entry("glm-5.3", "zai", "glm", key: null)]), seen, Token);

        Assert.Equal((AgentRunStatus.Completed, "done", 5), (result.Status, result.FinalText, result.Turns));
        Assert.Equal((2, 2, 2), (result.Retries, result.ToolCalls, result.WebRequests));
        Assert.Equal(["claude-fable-5-1", "glm-5.3"], result.Served.Select(served => served.Model));
        Assert.Equal([1, 3], result.Served.Select(served => served.FromTurn));
        Assert.Equal("glm-5.3", second.Given!.Model);

        var moved = Assert.Single(seen.Seen.OfType<FallbackStarted>());

        Assert.Equal(
            ("claude-fable-5-1", "anthropic", "claude-code", "glm-5.3", "zai", "glm", "declined (cyber)", AgentFallback.NewConversation, 2),
            (moved.FromModel, moved.FromProvider, moved.FromClient, moved.ToModel, moved.ToProvider, moved.ToClient, moved.Why, moved.How, moved.Turn));

        // A move to another client is never a conversation gone on with: the run it begins is a new one.
        Assert.Null(second.Given.Conversation);
    }

    /// <summary>
    /// An entry the machine cannot use is said and passed over when its turn comes, and never refuses a run: the
    /// step's own first model's too, where another of its keys is held.
    /// </summary>
    [Fact]
    public async Task AnEntryTheMachineCannotUse_IsSaidAndPassedOver_AtItsTurn()
    {
        var first = new Scripted("claude-code") { Script = (run, events, _) => Refused(run, events, null, turns: 1) };
        var third = new Scripted("glm") { Script = (run, events, _) => Completed(run, events, "glm-5.3", turns: 1) };
        var runner = new AgentRunner([first, third], _harness.FileSystem, Elevation.User, TimeProvider.System);
        var seen = new Collecting();

        var result = await runner.RunAsync(
            Step(order:
            [
                Entry("claude-fable-5-1", "anthropic", "claude-code", key: null),
                new AgentRunEntry("claude-opus-5-5", "anthropic", "claude-code", null, null, Usable: false, "no file under '.harness-config/workflows/.env/' declares 'ANTHROPIC_API_KEY'"),
                Entry("glm-5.3", "zai", "glm", key: null),
            ]),
            seen,
            Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);

        var passed = Assert.Single(seen.Seen.OfType<FallbackPassedOver>());

        Assert.Equal(("claude-opus-5-5", "no file under '.harness-config/workflows/.env/' declares 'ANTHROPIC_API_KEY'"), (passed.Model, passed.Why));

        // A first model with another key that is held is begun on that key, its unusable entry said as the run starts.
        var other = new Scripted("one") { Script = (run, events, _) => Completed(run, events, "claude-fable-5-1", turns: 1) };
        var walking = new AgentRunner([other], _harness.FileSystem, Elevation.User, TimeProvider.System);
        var told = new Collecting();

        var begun = await walking.RunAsync(
            Step(order:
            [
                new AgentRunEntry("claude-fable-5-1", "anthropic", "one", "ANTHROPIC_MISSING", null, Usable: false, "no file under '.harness-config/workflows/.env/' declares 'ANTHROPIC_MISSING'"),
                Entry("claude-fable-5-1", "anthropic", "one", key: "ANTHROPIC_HELD"),
            ]),
            told,
            Token);

        Assert.Equal(AgentRunStatus.Completed, begun.Status);

        var said = Assert.Single(told.Seen.OfType<FallbackPassedOver>());

        Assert.Equal(("claude-fable-5-1", "no file under '.harness-config/workflows/.env/' declares 'ANTHROPIC_MISSING'"), (said.Model, said.Why));
    }

    /// <summary>
    /// Where no entry is left to move to, each one looked at is said passed over all the same, with why: a step whose later
    /// models' key cannot be used ends on its first model's answer, and its stream says why none took over. Red where the walk
    /// ends saying nothing of them.
    /// </summary>
    [Fact]
    public async Task WhereNoEntryIsLeft_EachPassedOverIsStillSaid()
    {
        const string Why = "other users can read 'keys.env', and it holds ZAI_API_KEY; make it private with: chmod 600 'keys.env'";
        var first = new Scripted("claude-code") { Script = (run, events, _) => Refused(run, events, null, turns: 1) };
        var runner = new AgentRunner([first, new Scripted("glm")], _harness.FileSystem, Elevation.User, TimeProvider.System);
        var seen = new Collecting();

        var result = await runner.RunAsync(
            Step(order: [Entry("claude-fable-5-1", "anthropic", "claude-code", key: null), new AgentRunEntry("glm-5.3", "zai", "glm", "ZAI_API_KEY", null, Usable: false, Why)]),
            seen,
            Token);

        Assert.Equal(AgentRunStatus.Refused, result.Status);

        var passed = Assert.Single(seen.Seen.OfType<FallbackPassedOver>());

        Assert.Equal(("glm-5.3", "ZAI_API_KEY", Why, false), (passed.Model, passed.Key, passed.Why, passed.Tried));
        Assert.Empty(seen.Seen.OfType<FallbackStarted>());
    }

    /// <summary>
    /// The slot holds none of the first model's keys: the run never begins, refused as one that could not start. A
    /// later model's missing key is only said and passed over, and never refuses a run.
    /// </summary>
    [Fact]
    public async Task WhereNoneOfTheFirstModelsKeysIsThere_TheRunIsRefused()
    {
        var other = new Scripted("glm") { Script = (run, events, _) => Completed(run, events, "glm-5.3", turns: 1) };
        var runner = new AgentRunner([other], _harness.FileSystem, Elevation.User, TimeProvider.System);

        var refused = await runner.RunAsync(
            Step(order:
            [
                new AgentRunEntry("claude-fable-5-1", "anthropic", "claude-api", "ANTHROPIC_API_KEY", null, Usable: false, "no file under '.harness-config/workflows/.env/' declares 'ANTHROPIC_API_KEY'"),
                new AgentRunEntry("claude-fable-5-1", "anthropic", "claude-api", "ANTHROPIC_SPARE", null, Usable: false, "no file under '.harness-config/workflows/.env/' declares 'ANTHROPIC_SPARE'"),
            ]),
            events: null,
            Token);

        Assert.Equal((AgentRunStatus.NotStarted, AgentNotStartedBecause.KeyMissing), (refused.Status, refused.NotStartedBecause));
        Assert.Equal(
            "client 'claude-api' was not started: none of the keys of the step's first model can be used (ANTHROPIC_API_KEY, ANTHROPIC_SPARE): "
                + "no file under '.harness-config/workflows/.env/' declares 'ANTHROPIC_API_KEY'; no file under '.harness-config/workflows/.env/' declares 'ANTHROPIC_SPARE'",
            refused.Error);
        Assert.Null(other.Given);

        var moved = await runner.RunAsync(
            Step(order:
            [
                Entry("glm-5.3", "zai", "glm", key: null),
                new AgentRunEntry("claude-fable-5-1", "anthropic", "claude-api", "ANTHROPIC_API_KEY", null, Usable: false, "no file under '.harness-config/workflows/.env/' declares 'ANTHROPIC_API_KEY'"),
            ]),
            events: null,
            Token);

        Assert.Equal(AgentRunStatus.Completed, moved.Status);
    }

    /// <summary>
    /// An entry whose key was refused earlier in the run is said and passed over, never asked: the run begins on the next
    /// model where the first has no other key, and ends never started, saying how to go on, where nothing else can serve.
    /// Red where every step of a run asks the refused key first again.
    /// </summary>
    [Fact]
    public async Task AKeyRefusedEarlierInTheRun_IsPassedOver_AndTheNextModelBegins()
    {
        const string Why = "its key WORK_KEY was refused earlier in this run";
        var other = new Scripted("glm") { Script = (run, events, _) => Completed(run, events, run.Model!, turns: 1) };
        var refusedEarlier = Entry(FakeChat.Model, credential: Keys("WORK_KEY")) with { Key = "WORK_KEY", Usable = false, WhyNot = Why, KeyRefused = true };

        var (result, seen) = await WalkedPastAsync([refusedEarlier, Entry("glm-5.3", "zai", "glm", key: null)], retries: 0, other);

        Assert.Equal((AgentRunStatus.Completed, "glm-5.3"), (result.Status, result.EndedOn));
        Assert.Empty(_chat.Requests);
        Assert.Equal((FakeChat.Model, "WORK_KEY", Why), Assert.Single(seen.OfType<FallbackPassedOver>().Select(passed => (passed.Model, passed.Key!, passed.Why))));

        var (none, _) = await WalkedPastAsync([refusedEarlier], retries: 0, other);

        Assert.Equal((AgentRunStatus.NotStarted, AgentNotStartedBecause.KeyMissing), (none.Status, none.NotStartedBecause));
        Assert.EndsWith(
            $"none of the keys of the step's first model can be used (WORK_KEY): {Why}, and no later model of it can serve; put a key its provider takes in .harness-config/workflows/.env/ and resume the run, which asks each key again",
            none.Error,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A limit the run met is remembered until its end: an entry the limit covers is passed over, said so, whichever
    /// client would serve it - and the first the limit does not cover takes over.
    /// </summary>
    [Fact]
    public async Task ALimitTheRunRemembers_CoversTheEntriesAfterIt()
    {
        var first = new Scripted("one") { Script = (run, events, _) => Refused(run, events, null, turns: 1) };
        var limited = new Scripted("two") { Script = (run, events, _) => AtLimit(run, events, "WORK_KEY") };
        var third = new Scripted("glm") { Script = (run, events, _) => Completed(run, events, "glm-5.3", turns: 1) };
        var runner = new AgentRunner([first, limited, third], _harness.FileSystem, Elevation.User, TimeProvider.System);
        var seen = new Collecting();

        var result = await runner.RunAsync(
            Step(order:
            [
                Entry("claude-fable-5-1", "anthropic", "one", key: "WORK_KEY"),
                Entry("claude-opus-5-5", "anthropic", "two", key: "WORK_KEY"),
                Entry("glm-5.3", "zai", "glm", key: "WORK_KEY"),
                Entry("glm-5.3", "zai", "glm", key: "SPARE_KEY"),
            ]),
            seen,
            Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal(("glm-5.3", 0), (third.Given!.Model, third.Given.Fallback.Count));

        var passed = Assert.Single(seen.Seen.OfType<FallbackPassedOver>());

        Assert.Equal($"the limit covers it until {StillLifts:u}", passed.Why);
        Assert.Equal("glm-5.3", passed.Model);
    }

    /// <summary>
    /// A message written by a model nobody asked for is an agent failure like any other: tried
    /// again on the model that served it - its retries, and none here - and then on each next model of the order, for
    /// only when every model was tried does the step end failed.
    /// </summary>
    [Fact]
    public async Task AMessageOfAModelNobodyAskedFor_IsTriedAgainOnTheNextModel()
    {
        var first = new Scripted("claude-api")
        {
            Script = (run, events, _) => Task.FromResult(new AgentRunResult(AgentRunStatus.WrongModel, Model: run.Model, Error: "the step asked for 'claude-fable-5-1' and its turn 4 was written by 'claude-opus-5'")),
        };
        var second = new Scripted("glm") { Script = (run, events, _) => Completed(run, events, "glm-5.3", turns: 1) };
        var runner = new AgentRunner([first, second], _harness.FileSystem, Elevation.User, TimeProvider.System);

        var result = await runner.RunAsync(Step(order: [Entry("claude-fable-5-1", "anthropic", "claude-api", key: "WORK_KEY"), Entry("glm-5.3", "zai", "glm", key: null)]), events: null, Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.NotNull(second.Given);
    }

    /// <summary>When a limit lifts, where the provider says: a future one for coverage, a past one for its lifting.</summary>
    private static readonly DateTimeOffset Lifts = DateTimeOffset.UtcNow.AddDays(-2);

    /// <summary>A limit that has not lifted yet: an hour from whenever the test runs, never a date the clock has passed.</summary>
    private static readonly DateTimeOffset StillLifts = DateTimeOffset.UtcNow.AddHours(1);

    /// <summary>A run as the loop takes it, on the loop's provider and client.</summary>
    private AgentRun Run()
        => AgentRuns.Of(_step, _worktree, null, PolicyGrounds.Of(_worktree, [_worktree], [_worktree], [], [], [], null)) with
        {
            Model = FakeChat.Model,
            Handoff = new AgentHandoffSignal(TimeSpan.FromSeconds(30)),
            SessionsDirectory = _sessions,
            Credential = Keys("WORK_KEY"),
        };

    /// <summary>The provider's keys, one per name, all of one value shape.</summary>
    private static AgentCredential Keys(params string[] names)
        => new(AgentAuth.ApiKey, [.. names.Select((name, at) => new AgentKey(name, $"sk-{at + 1}"))]);

    /// <summary>One entry of the run's order, of the loop's provider and client, for a fallback a test names.</summary>
    private static AgentRunEntry Entry(string model, string provider = "anthropic", string client = "claude-api", string? key = "WORK_KEY", string? effort = null, bool usable = true, AgentCredential? credential = null)
        => new(
            model,
            provider,
            client,
            key,
            effort,
            usable,
            usable ? null : $"no file under '.harness-config/workflows/.env/' declares '{key}'")
        {
            Credential = credential,
            Entries = usable
                ? new AgentEntries(
                    new AgentProviderConfig { Name = provider, Type = "anthropic", Currency = "USD" },
                    new AgentModelConfig { Code = model, MaxOutputTokens = 64000, ContextTokens = 200000, PriceInputMiss = 5, PriceInputHit = 1, PriceOutput = 25 },
                    null)
                : null,
        };

    private static ToolLoopTerms Terms(int maxRetries = 3)
        => new(
            "claude-api",
            new AgentProviderConfig { Name = "anthropic", Type = "anthropic", Currency = "USD" },
            new AgentModelConfig { Code = FakeChat.Model, MaxOutputTokens = 64000, ContextTokens = 200000, PriceInputMiss = 5, PriceInputHit = 1, PriceOutput = 25 },
            maxRetries);

    private ToolLoop Loop()
    {
        var fetch = new HarnessFetch(new RunningToolDouble("1.2.3"), WebNamesDouble.AllPublic, new WebEndpoint(_ => WebEndpoint.Page("page", "text/plain")));
        _opened.Add(fetch);

        return new ToolLoop(
            _harness.FileSystem,
            new AgentToolHost(_harness.FileSystem, _harness.Platform, _harness.GitClient, new PhaseRunner(_harness.ProcessRunner, _harness.FileSystem, _harness.Output), _harness.ChildSessions, fetch, new RunningToolDouble("1.2.3"), TimeProvider.System),
            AgentConversationHandling.Handed,
            TimeProvider.System,
            (_, _) => Task.CompletedTask,
            () => 0);
    }

    /// <summary>Works <paramref name="run"/> and holds its result together, as the runner would.</summary>
    private async Task<AgentRunResult> Ran(AgentRun run, ToolLoopTerms? terms = null, FakeChat? chat = null)
    {
        var result = await Loop().RunAsync(run, _events, chat ?? _chat, terms ?? Terms(), Token);

        Assert.Null(result.Problem());

        return result;
    }

    /// <summary>The stored conversation's messages, as they were stored: every line's array, flattened.</summary>
    private IReadOnlyList<string> ReadConversation()
    {
        var session = _events.All.OfType<SessionStarted>().Single().SessionId;

        Assert.NotNull(session);

        return [.. File.ReadAllLines(Path.Combine(_sessions, session!, "conversation.jsonl"))
            .SelectMany(line => System.Text.Json.Nodes.JsonNode.Parse(line)!.AsArray().Select(message => message!.ToJsonString()))];
    }

    /// <summary>A step to work, on a repository of a temporary directory, with the order its engine resolved.</summary>
    private AgentStepRequest Step(IReadOnlyList<AgentRunEntry> order)
        => new(
            "r1",
            "a7",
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
            Prompt: "do the thing",
            ResumeTemplate: null,
            new AgentWorkspace(
                Worktree: null,
                WorkDirectory(_temp),
                _temp.Path,
                ExtraRoots: [],
                WorkingDirectory: WorkDirectory(_temp),
                RunDirectory: Path.Combine(_temp.Path, ".orchestrators", "r1")),
            Output: null,
            Conversation: null,
            new AgentLimits(MaxTurns: 10, MaxBudgetUsd: null, MaxDuration: null, StallSeconds: 7),
            Mask: null)
        {
            Order = order,
        };

    /// <summary>The agent's work directory, the only place it writes.</summary>
    private string WorkDirectory(TempDirectory temp) => Path.Combine(temp.Path, ".orchestrators", "r1", "work", "a7");

    /// <summary>A client that works whatever its script says, remembering the run it was given.</summary>
    private sealed class Scripted(string name) : IAgentClient
    {
        public string Name { get; } = name;

        public AgentClientCapabilities Capabilities { get; init; } = new(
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

        public AgentRun? Given { get; private set; }

        public Func<AgentRun, IAgentEventSink, CancellationToken, Task<AgentRunResult>> Script { get; init; }
            = (_, _, _) => Task.FromResult(new AgentRunResult(AgentRunStatus.Completed, FinalText: "done"));

        public async Task<AgentRunResult> RunAsync(AgentRun run, IAgentEventSink events, CancellationToken cancellationToken)
        {
            Given = run;
            return await Script(run, events, cancellationToken);
        }
    }

    /// <summary>A run the model declined, with what it was of.</summary>
    private static async Task<AgentRunResult> Refused(AgentRun run, IAgentEventSink events, string? category, int turns)
    {
        await events.EmitAsync(new SessionStarted("the client", run.Model!, "hash", [], [], HandedConversation: false, run.Provider));
        return new AgentRunResult(AgentRunStatus.Refused, Model: run.Model, Turns: turns, Error: $"the model declined the request{(category is null ? string.Empty : $" ({category})")}")
        {
            DeclinedFor = category,
            Served = [new AgentServedModel(run.Model!, 1)],
            Retries = 1,
        };
    }

    /// <summary>A run that completed its step's work.</summary>
    private static async Task<AgentRunResult> Completed(AgentRun run, IAgentEventSink events, string model, int turns)
    {
        await events.EmitAsync(new SessionStarted("the client", model, "hash", [], [], HandedConversation: false, run.Provider));
        return new AgentRunResult(AgentRunStatus.Completed, FinalText: "done", Model: run.Model, Turns: turns)
        {
            Served = [new AgentServedModel(model, 1)],
            Retries = 1,
            ToolCalls = 2,
            WebRequests = 2,
            Usage = new AgentUsageReport(FakeChat.Used(), [new AgentModelUsage(model, FakeChat.Used())]),
        };
    }

    /// <summary>A run that ended on its account's limit, the key's whole spent, lifting in the future.</summary>
    private static async Task<AgentRunResult> AtLimit(AgentRun run, IAgentEventSink events, string key)
    {
        await events.EmitAsync(new SessionStarted("claude-api", run.Model!, "hash", [], [], HandedConversation: false, run.Provider));
        return AgentEndings.AtLimit("the provider", new AgentAccountLimit(true, StillLifts, key), "credit balance too low", run.Mask) with { Turns = 1 };
    }

    /// <summary>
    /// A run whose first launch cannot begin makes no continuation, for no launch sends it: none of its first model's keys
    /// held, its first usable entry's model priced at nothing under a budget, the one client it names not registered, a
    /// refusal of the run's own (a process past a user's powers) - each ends the run never started, as it did, and the
    /// record of the work is never written, its stream never copied. And each ends the run's messages, so what is posted
    /// to it once it has ended is refused, never taken as told and lost. Red where the continuation is made for the order's
    /// first usable entry, or the client the step names, whatever the gate a launch is held to says
    /// (AgentRunner.FirstLaunchOf), or where a run that never began leaves its messages open (AgentRunner.RunAsync).
    /// </summary>
    [Fact]
    public async Task ARunWhoseFirstLaunchCannotBegin_MakesNoContinuation()
    {
        var made = 0;
        var continuation = AgentContinuationText.WhenRead(_ =>
        {
            made++;
            return Task.FromResult<string?>("the record");
        });
        var client = new Scripted("claude-api") { Script = (run, events, _) => Completed(run, events, run.Model!, turns: 1) };
        var runner = new AgentRunner([client], _harness.FileSystem, Elevation.User, TimeProvider.System);
        var unpriced = Entry("claude-opus-5-5") with
        {
            Entries = new AgentEntries(
                new AgentProviderConfig { Name = "anthropic", Type = "anthropic", Currency = "USD" },
                new AgentModelConfig { Code = "claude-opus-5-5", MaxOutputTokens = 64000, ContextTokens = 200000 },
                null),
        };

        var messages = new[] { new AgentMessages(), new AgentMessages(), new AgentMessages(), new AgentMessages() };

        var keyless = await runner.RunAsync(Step(order: [Entry("claude-opus-5-5", usable: false), Entry("claude-fable-5-1")]) with { Continuation = continuation, Messages = messages[0] }, events: null, Token);
        var priceless = await runner.RunAsync(
            Step(order: [unpriced]) with { Continuation = continuation, Limits = new AgentLimits(MaxTurns: 10, MaxBudgetUsd: 5m, MaxDuration: null, StallSeconds: 7), Messages = messages[1] },
            events: null,
            Token);
        var unregistered = await runner.RunAsync(Step(order: [Entry("claude-opus-5-5")]) with { Order = null, Client = "nobody", Continuation = continuation, Messages = messages[2] }, events: null, Token);
        var elevated = await new AgentRunner([client], _harness.FileSystem, new Elevation(elevated: true), TimeProvider.System)
            .RunAsync(Step(order: [Entry("claude-opus-5-5")]) with { Continuation = continuation, Messages = messages[3] }, events: null, Token);

        Assert.Equal((AgentRunStatus.NotStarted, AgentNotStartedBecause.KeyMissing), (keyless.Status, keyless.NotStartedBecause));
        Assert.Equal((AgentRunStatus.NotStarted, AgentNotStartedBecause.ConfigurationWrong), (priceless.Status, priceless.NotStartedBecause));
        Assert.Equal((AgentRunStatus.NotStarted, "No agent client named 'nobody' is registered."), (unregistered.Status, unregistered.Error));
        Assert.Equal((AgentRunStatus.NotStarted, AgentNotStartedBecause.Elevated), (elevated.Status, elevated.NotStartedBecause));
        Assert.Equal(0, made);
        Assert.Null(client.Given);
        Assert.Equal([false, false, false, false], messages.Select(each => each.Post("the plan changed")));
    }

    /// <summary>
    /// A run's messages are ended where its end is decided, before its result is written: a message posted while the result
    /// is written - the write held, the post made inside it - answers that the run does not hold it, for no client will read
    /// it again, so nothing posted to a run that has ended is taken as told and lost. Red where the messages are ended only
    /// once the result is written (AgentRunner.RunAsync).
    /// </summary>
    [Fact]
    public async Task AMessagePostedWhileARunsResultIsWritten_IsRefused()
    {
        var messages = new AgentMessages();
        var client = new Scripted("claude-api") { Script = (run, events, _) => Completed(run, events, run.Model!, turns: 1) };
        var disk = new PostedAsTheResultIsWritten(_harness.FileSystem, messages);

        var result = await new AgentRunner([client], disk, Elevation.User, TimeProvider.System)
            .RunAsync(Step(order: [Entry("claude-opus-5-5")]) with { Messages = messages }, events: null, Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal([false], disk.Posted);
        Assert.False(messages.TryTake(out _));
    }

    /// <summary>
    /// A message posted after the client's last look at the run's messages - its client answered without ending them, and
    /// the run's end is being made final, its last event handed to the listener - and before they are closed, is held by
    /// the channel and never taken: the runner hands it back where the run's end is decided, and the messages keep it - their
    /// one holder of what none took - so its poster records it as told elsewhere, never that the run held it. Red where the
    /// runner ends the messages without handing back what none took (AgentRunner.RunAsync, AgentMessages.Close).
    /// </summary>
    [Fact]
    public async Task AMessagePostedAfterTheClientsLastLook_IsHandedBackUntaken_ByTheRunsResult()
    {
        var messages = new AgentMessages();
        var client = new Scripted("claude-api") { Script = (run, events, _) => Completed(run, events, run.Model!, turns: 1) };
        var listener = new PostedAtTheRunsEnd(messages);

        var result = await new AgentRunner([client], _harness.FileSystem, Elevation.User, TimeProvider.System)
            .RunAsync(Step(order: [Entry("claude-opus-5-5")]) with { Messages = messages }, listener, Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal([true], listener.Posted);
        Assert.Equal(["the plan changed"], messages.Untaken.Select(message => message.Text));
        Assert.False(messages.Post("the plan changed again"));
        Assert.False(messages.TryTake(out _));
    }

    /// <summary>
    /// A launch that gave back what it took takes nothing more, at the end it asks for past its answer too: a message
    /// posted after waits for the run's next launch, never taken by one that has ended. Red where the end past an answer
    /// takes what waits after the launch gave back (AgentMessageTaking.EndUnlessWaiting, its guard).
    /// </summary>
    [Fact]
    public void ALaunchThatGaveBack_TakesNothingAtTheEndItAsksFor()
    {
        var messages = new AgentMessages();
        var taking = new AgentMessageTaking(messages);
        taking.GiveBack();

        Assert.True(messages.Post("the plan changed"));
        Assert.Empty(taking.EndUnlessWaiting());
        Assert.True(messages.TryTake(out var waiting));
        Assert.Equal(new AgentMessage("the plan changed"), waiting);
    }

    /// <summary>
    /// A message marked as reaching the agent after an answer was set aside is given back where that answer stands, though
    /// the run's stop, raised while its standing was decided, gave back what the launch took first: it lands among what is
    /// untaken once the run's messages close, and the launch names it reached nowhere - never lost between the two, which
    /// of them runs first changing nothing - and one taken that never reached the agent, given back at the stop, is given
    /// back no second time. Red where a message reached no longer after the launch gave back is left to a give-back that
    /// already ran, and where every message taken since is given back again (AgentMessageTaking.UnreachedSince).
    /// </summary>
    /// <param name="reach">How the message reached the agent: <c>named</c> by its echo, or <c>carried</c> in order by a request.</param>
    [Theory]
    [InlineData("named")]
    [InlineData("carried")]
    public async Task AMessageReachedNoLongerAsAnAnswerStands_IsUntaken_ThoughTheRunsStopGaveBackWhileItsStandingWasDecided(string reach)
    {
        var messages = new AgentMessages();
        var taking = new AgentMessageTaking(messages);
        var aside = new AgentAnswerAside();
        Assert.True(messages.Post("the plan changed", "u2"));
        Assert.True(taking.TryTake(out _, out var taken));
        taking.Carrying(taken, "line-u2");
        Assert.True(messages.Post("the plan changed again", "u3"));
        Assert.True(taking.TryTake(out _, out _));

        // The run's stop is raised as the gate reads the answer: the launch gives back at once, u2 still reached, u3 never.
        aside.SetAside(
            () =>
            {
                taking.GiveBack();
                return Task.FromResult<AgentRunResult?>(new AgentRunResult(AgentRunStatus.Completed, FinalText: "first"));
            },
            taking);

        if (reach == "named")
        {
            taking.Given("line-u2");
        }
        else
        {
            taking.GivenThrough(1);
        }

        var standing = await aside.StandingAsync();
        messages.Close();

        Assert.NotNull(standing);
        Assert.Equal((AgentRunStatus.Completed, "first"), (standing.Status, standing.FinalText));
        Assert.Empty(taking.Reached);
        Assert.Equal([new AgentMessage("the plan changed", "u2"), new AgentMessage("the plan changed again", "u3")], messages.Untaken);
    }

    /// <summary>
    /// A message the launch gave back as the run's stop was raised, and that the agent is heard to have read only after - its
    /// echo read late, or the request that carried it answered late - is given back once, and never said to have reached the
    /// agent: whether or not an answer set aside stands after. Red where what is heard after the give-back still marks the
    /// message reached, so it is handed back again beside the first (AgentMessageTaking.Given, GivenThrough).
    /// </summary>
    /// <param name="reach">How the message is heard to have reached the agent: <c>named</c> by its echo, or <c>carried</c> in order by a request.</param>
    /// <param name="stands">Whether an answer set aside before it stands after it.</param>
    [Theory]
    [InlineData("named", true)]
    [InlineData("carried", true)]
    [InlineData("named", false)]
    [InlineData("carried", false)]
    public async Task AMessageGivenBackAtTheStop_AndHeardToHaveReachedTheAgentAfter_IsGivenBackOnce(string reach, bool stands)
    {
        var messages = new AgentMessages();
        var taking = new AgentMessageTaking(messages);
        var aside = new AgentAnswerAside();
        aside.SetAside(() => Task.FromResult<AgentRunResult?>(new AgentRunResult(AgentRunStatus.Completed, FinalText: "first")), taking);

        Assert.True(messages.Post("the plan changed", "u2"));
        Assert.True(taking.TryTake(out _, out var taken));
        taking.Carrying(taken, "line-u2");
        taking.GiveBack();

        if (reach == "named")
        {
            taking.Given("line-u2");
        }
        else
        {
            taking.GivenThrough(1);
        }

        Assert.Empty(taking.Reached);

        if (stands)
        {
            Assert.NotNull(await aside.StandingAsync());
        }

        messages.Close();
        Assert.Empty(taking.Reached);
        Assert.Equal([new AgentMessage("the plan changed", "u2")], messages.Untaken);
    }

    /// <summary>
    /// A message whose turn answered stays reached where a later answer set aside stands: only what was marked as reaching
    /// the agent since that answer was set aside is reached no longer, and given back as the launch ends, so it lands among
    /// what is untaken once the run's messages close while the earlier stays among what reached the agent. Red where an
    /// answer standing un-marks every message the launch gave the agent, from its first (AgentAnswerAside.StandingAsync,
    /// the mark it was set aside at).
    /// </summary>
    /// <param name="reach">How the messages reached the agent: <c>named</c> by their echoes, or <c>carried</c> in order by requests.</param>
    [Theory]
    [InlineData("named")]
    [InlineData("carried")]
    public async Task AMessageWhoseTurnAnswered_StaysReached_WhereALaterAnswerSetAsideStands(string reach)
    {
        var messages = new AgentMessages();
        var taking = new AgentMessageTaking(messages);
        var aside = new AgentAnswerAside();

        // u1's turn answers: it reached the agent.
        Assert.True(messages.Post("the plan changed", "u1"));
        Assert.True(taking.TryTake(out _, out var first));
        taking.Carrying(first, "line-u1");
        Given(taking, reach, "line-u1", 1);

        // u2 is taken as an answer is set aside, and reaches the agent after it.
        Assert.True(messages.Post("the plan changed again", "u2"));
        Assert.True(taking.TryTake(out _, out var second));
        taking.Carrying(second, "line-u2");
        aside.SetAside(() => Task.FromResult<AgentRunResult?>(new AgentRunResult(AgentRunStatus.Completed, FinalText: "first")), taking);
        Given(taking, reach, "line-u2", 2);

        var standing = await aside.StandingAsync();
        taking.GiveBack();
        messages.Close();

        Assert.NotNull(standing);
        Assert.Equal([new AgentMessage("the plan changed", "u1")], taking.Reached);
        Assert.Equal([new AgentMessage("the plan changed again", "u2")], messages.Untaken);

        static void Given(AgentMessageTaking taking, string reach, string line, int through)
        {
            if (reach == "named")
            {
                taking.Given(line);
            }
            else
            {
                taking.GivenThrough(through);
            }
        }
    }

    /// <summary>
    /// The end a client asks for where its answer is the step's ends the messages only where none waits: one waiting is
    /// handed back and the messages stay open for it, and once none waits they end, every later post refused. Red where the
    /// end takes nothing back, or ends the messages over what waits (AgentMessages.EndUnlessWaiting).
    /// </summary>
    [Fact]
    public void TheEndAClientAsksFor_EndsTheMessagesOnlyWhereNoneWaits()
    {
        var messages = new AgentMessages();

        Assert.True(messages.Post("the plan changed"));
        Assert.Equal([new AgentMessage("the plan changed")], messages.EndUnlessWaiting());
        Assert.True(messages.Post("and again"));
        Assert.Equal([new AgentMessage("and again")], messages.EndUnlessWaiting());
        Assert.Empty(messages.EndUnlessWaiting());
        Assert.True(messages.Ended.IsCompleted);
        Assert.False(messages.Post("too late"));
        messages.Close();
        Assert.Empty(messages.Untaken);
    }

    /// <summary>
    /// What a client took and gives back unsaid waits ahead of every message posted after it, in the order posted, so the
    /// run's next launch takes it first; given back once the messages were ended, it is kept as untaken ahead of what the
    /// end handed back, for it was posted before all of that - each with the id it was posted under, so what was never taken
    /// names what it told by its id alone. Two givings back with no take between - each launch's, the later one's taken
    /// before the earlier's - wait in the order posted, the later one's ahead. Red where a giving back is put behind what
    /// waits, or lost once the messages ended (AgentMessages.GiveBack).
    /// </summary>
    [Fact]
    public void WhatAClientGivesBack_WaitsAheadOfWhatWasPostedAfter_OrIsUntakenOnceTheMessagesEnded()
    {
        var messages = new AgentMessages();

        Assert.True(messages.Post("first", "u1"));
        Assert.True(messages.Post("second", "u2"));
        Assert.True(messages.TryTake(out var first));
        Assert.True(messages.Post("third", "u3"));
        messages.GiveBack([first]);

        Assert.True(messages.WaitToReadAsync(TestContext.Current.CancellationToken).IsCompletedSuccessfully);
        Assert.True(messages.TryTake(out var again));
        Assert.True(messages.TryTake(out var then));
        messages.GiveBack([again, then]);
        Assert.Equal([new AgentMessage("first", "u1"), new AgentMessage("second", "u2"), new AgentMessage("third", "u3")], messages.EndUnlessWaiting());

        Assert.False(messages.TryTake(out _));
        Assert.True(messages.Post("fourth", "u4"));
        Assert.True(messages.TryTake(out var taken));
        Assert.Empty(messages.EndUnlessWaiting());
        messages.GiveBack([taken]);
        messages.Close();
        Assert.Equal([new AgentMessage("fourth", "u4")], messages.Untaken);

        var twice = new AgentMessages();
        Assert.True(twice.Post("earlier", "e1"));
        Assert.True(twice.Post("later", "l1"));
        Assert.True(twice.TryTake(out var earlier));
        Assert.True(twice.TryTake(out var later));
        twice.GiveBack([later]);
        twice.GiveBack([earlier]);
        Assert.Equal([new AgentMessage("earlier", "e1"), new AgentMessage("later", "l1")], twice.EndUnlessWaiting());
    }

    /// <summary>
    /// A plan update that reached the agent of a launch whose run goes on in a new conversation - a retry on its model, a
    /// move to the next entry - is given back before that launch begins, for it begins with the step's prompt and its agent
    /// never saw the update: the next launch takes it first, ahead of what was posted after. Where the retry goes on in the
    /// stored conversation the step was handed, which holds it, nothing is given back; where a move goes on in a stored
    /// conversation the step was handed that the launch the update reached never wrote into - it began one of its own -
    /// it is given back. What was given back is given back once: a retry and then a move each begin a new conversation, and
    /// the move gives back what reached the retry's agent alone, never again what the retry was given back. Red where the
    /// walk drops what reached a launch's agent (AgentRunner's give-back, by the session what reached was stored in), or
    /// keeps what it gave back as reached.
    /// </summary>
    /// <param name="how">How the walk goes on: "retry", "move", "handed" (a retry in the handed conversation), "new-then-handed" (a move from a new conversation to the handed one), or "retry-then-move" (a retry that fails too, then a move).</param>
    [Theory]
    [InlineData("retry")]
    [InlineData("move")]
    [InlineData("handed")]
    [InlineData("new-then-handed")]
    [InlineData("retry-then-move")]
    public async Task AMessageThatReachedALaunchsAgent_IsGivenBackWhereTheWalkBeginsANewConversation(string how)
    {
        var messages = new AgentMessages();
        Assert.True(messages.Post("the plan changed", "u1"));
        var taken = new List<string>();
        var begun = 0;

        // Each launch works as the session it goes on in, or as one of its own.
        AgentRunResult Taking(AgentRun run, AgentRunResult result)
        {
            var took = new List<AgentMessage>();

            while (run.Messages.TryTake(out var message))
            {
                took.Add(message);
                taken.Add($"{run.Model}: {message.Id}");
            }

            return result with { Reached = took, Session = run.Conversation?.Id ?? $"begun-{++begun}" };
        }

        AgentClientCapabilities Going(bool handed) => new(
            Streaming: true, Thinking: true, WritableWhileWorking: true, handed ? AgentConversationHandling.Handed : AgentConversationHandling.Rendered,
            SchemaEnforcedOutput: false, AgentToolsOwner.Harness, AgentToolsOwner.Harness, ReportsCost: false, ["low", "high"], ProviderType: "none", ToldModelBy: "the test");

        var asked = 0;
        var failing = new Scripted("one")
        {
            Capabilities = Going(how == "handed"),
            Script = (run, events, _) =>
            {
                // The update reached the first launch's agent; one is posted after it, for the next launch to take behind it.
                var result = Taking(run, new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: "it broke"));
                Assert.True(++asked > 1 || messages.Post("posted after", "u2"));
                return Task.FromResult(asked > (how == "retry-then-move" ? 2 : 1) ? result with { Status = AgentRunStatus.Completed, FinalText = "done", Error = null } : result);
            },
        };
        var next = new Scripted("glm") { Capabilities = Going(how == "new-then-handed"), Script = (run, events, _) => Task.FromResult(Taking(run, new AgentRunResult(AgentRunStatus.Completed, FinalText: "done", Model: run.Model, Turns: 1))) };
        var runner = new AgentRunner([failing, next], _harness.FileSystem, Elevation.User, new JumpingClock());
        var step = Step([Entry("claude-fable-5-1", "anthropic", "one"), Entry("glm-5.3", "zai", "glm", key: null)]) with
        {
            Retries = how is "move" or "new-then-handed" ? 0 : 1,
            BackoffSeconds = 0,
            Messages = messages,
            Conversation = how switch
            {
                "handed" => new AgentSessionRef("one", "anthropic", "11111111-1111-1111-1111-111111111111"),
                "new-then-handed" => new AgentSessionRef("glm", "zai", "11111111-1111-1111-1111-111111111111"),
                _ => null,
            },
        };

        var result = await runner.RunAsync(step, new Collecting(), Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal(
            how switch
            {
                "retry" => ["claude-fable-5-1: u1", "claude-fable-5-1: u1", "claude-fable-5-1: u2"],
                "move" or "new-then-handed" => ["claude-fable-5-1: u1", "glm-5.3: u1", "glm-5.3: u2"],
                "retry-then-move" => ["claude-fable-5-1: u1", "claude-fable-5-1: u1", "claude-fable-5-1: u2", "glm-5.3: u1", "glm-5.3: u2"],
                _ => ["claude-fable-5-1: u1", "claude-fable-5-1: u2"],
            },
            taken);
        messages.Close();
        Assert.Empty(messages.Untaken);
    }

    /// <summary>
    /// A chat's end - the person leaving - stops the posts and nothing more: a line a launch gives back after it is taken
    /// again, as every line still unread is, never named untaken; only an end that takes nothing more (Close, or a
    /// client's end that found none waiting) keeps what is given back as untaken. Red where the giving back reads the end
    /// of the posts as the end of the taking (AgentMessages.GiveBack).
    /// </summary>
    [Fact]
    public void WhatALaunchGivesBackAfterAChatsEnd_IsTakenAgain_NeverUntaken()
    {
        var messages = new AgentMessages();

        Assert.True(messages.Post("first line", "c1"));
        Assert.True(messages.TryTake(out var taken));
        messages.Complete();
        Assert.False(messages.Post("too late"));
        messages.GiveBack([taken]);

        Assert.True(messages.TryTake(out var again));
        Assert.Equal(new AgentMessage("first line", "c1"), again);
        Assert.Empty(messages.Untaken);
    }

    /// <summary>A listener that posts a message to <paramref name="messages"/> as the run's last event reaches it, after its client answered.</summary>
    /// <param name="messages">The run's messages.</param>
    private sealed class PostedAtTheRunsEnd(AgentMessages messages) : IAgentEventSink
    {
        /// <summary>What each post answered, in order.</summary>
        public List<bool> Posted { get; } = [];

        public ValueTask EmitAsync(AgentEvent @event)
        {
            if (@event is RunFinished)
            {
                Posted.Add(messages.Post("the plan changed"));
            }

            return ValueTask.CompletedTask;
        }
    }

    /// <summary>A file system on which a message is posted to <paramref name="messages"/> as a run's result is written, the write held for it.</summary>
    /// <param name="inner">The file system everything is done on.</param>
    /// <param name="messages">The run's messages.</param>
    private sealed class PostedAsTheResultIsWritten(IFileSystem inner, AgentMessages messages) : PassThroughFileSystem(inner)
    {
        /// <summary>What each post made as a result was written answered, in order.</summary>
        public List<bool> Posted { get; } = [];

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (Path.GetFileName(path) == AgentRunner.ResultFileName)
            {
                Posted.Add(messages.Post("the plan changed"));
            }

            base.WriteAtomic(path, write, cancellationToken);
        }
    }

    /// <summary>
    /// The continuation an ordered run's first launch sends is made before the run begins, for the launch the walk begins
    /// at - the order's first usable entry, its first model's other entry where the first cannot be used - and only where
    /// that launch's conversation is a new one: the stored conversation is handed only to its own client and provider, so
    /// an entry of another begins anew and sends it, made before any event of the run; one of its own goes on in it and
    /// makes none. And a later launch of another client, which begins a conversation of its own, makes it as its first
    /// message is written, once the run began - a record it reads that does not read refusing the run there, its
    /// <c>RunStarted</c> said: the edge a later fallback is held to. The walk begins at the entry the first launch was decided
    /// on, each entry before it said passed over once. Red where the first launch's continuation is the order's first entry's,
    /// or reads the conversation the step stored whatever entry serves, or where the walk finds its first entry again by a
    /// rule of its own, the entries before it said twice or not at all (AgentRunner.FirstLaunchOf, OrderedAsync).
    /// </summary>
    [Fact]
    public async Task TheFirstLaunchOfAnOrder_MakesItsContinuationBeforeTheRunBegins_OnlyWhereItsConversationIsNew()
    {
        var stored = new AgentSessionRef("claude-api", "anthropic", "s1");
        var handed = new Scripted("glm").Capabilities with { GoesOnWith = AgentConversationHandling.Handed };
        var seen = new Collecting();
        var made = new List<int>();
        AgentContinuationText Counted() => AgentContinuationText.WhenRead(_ =>
        {
            made.Add(seen.Seen.Count);
            return Task.FromResult<string?>("the record");
        });
        var api = new Scripted("claude-api") { Capabilities = handed, Script = (run, events, _) => Completed(run, events, run.Model!, turns: 1) };
        var glm = new Scripted("glm") { Capabilities = handed, Script = (run, events, _) => Completed(run, events, run.Model!, turns: 1) };
        var runner = new AgentRunner([api, glm], _harness.FileSystem, Elevation.User, TimeProvider.System);

        // The first model's first entry cannot be used; its other entry, of another client and provider, begins anew.
        var anew = await runner.RunAsync(
            Step(order: [Entry("claude-opus-5-5", usable: false), Entry("claude-opus-5-5", "zai", "glm")]) with { Conversation = stored, Continuation = Counted() },
            seen,
            Token);

        Assert.Equal(AgentRunStatus.Completed, anew.Status);
        Assert.Equal(0, Assert.Single(made));
        Assert.Equal("the record", glm.Given?.Continuation?.Text);

        // The walk begins at the entry the first launch was decided on, the one before it said passed over once.
        Assert.Equal(
            [("claude-opus-5-5", "no file under '.harness-config/workflows/.env/' declares 'WORK_KEY'")],
            seen.Seen.OfType<FallbackPassedOver>().Select(passed => (passed.Model, passed.Why)));

        // Its first usable entry is the conversation's own: it goes on in it, and nothing is made.
        made.Clear();
        seen.Seen.Clear();
        var goingOn = await runner.RunAsync(
            Step(order: [Entry("claude-opus-5-5", "zai", "glm", usable: false), Entry("claude-opus-5-5")]) with { Conversation = stored, Continuation = Counted() },
            seen,
            Token);

        Assert.Equal(AgentRunStatus.Completed, goingOn.Status);
        Assert.Empty(made);
        Assert.Equal(stored, api.Given?.Conversation);

        // The conversation's own entry declines, and the walk moves to another client: that launch makes it, the run begun.
        made.Clear();
        seen.Seen.Clear();
        var unread = new HarnessException(HarnessExit.Refused, "'record' does not read.");
        var declining = new Scripted("claude-api") { Capabilities = handed, Script = (run, events, _) => Refused(run, events, null, turns: 1) };
        var moving = new AgentRunner([declining, glm], _harness.FileSystem, Elevation.User, TimeProvider.System);

        var raised = await Assert.ThrowsAsync<HarnessException>(() => moving.RunAsync(
            Step(order: [Entry("claude-opus-5-5"), Entry("glm-5.3", "zai", "glm")]) with
            {
                Conversation = stored,
                Continuation = AgentContinuationText.WhenRead(_ =>
                {
                    made.Add(seen.Seen.Count);
                    throw unread;
                }),
            },
            seen,
            Token));

        Assert.Same(unread, raised);
        Assert.Single(made);
        Assert.IsType<RunStarted>(seen.Seen[0]);
    }

    /// <summary>
    /// A failed agent is tried again on its model - its retries, waiting its backoff doubled before each later ask,
    /// at most fifteen minutes - and only then does the step move to the next model, said so by the move its walk emits.
    /// </summary>
    [Fact]
    public async Task AFailedAgent_IsTriedAgainOnItsModel_BeforeTheStepMovesToTheNextModel()
    {
        var asked = 0;
        var failing = new Scripted("one")
        {
            Script = (run, events, _) =>
            {
                asked++;
                return Task.FromResult(new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: "it broke"));
            },
        };
        var next = new Scripted("glm") { Script = (run, events, _) => Completed(run, events, "glm-5.3", turns: 1) };

        // Every wait passes at once on the clock, which moves by what was waited: the backoff is the clock's, not the test's.
        var clock = new JumpingClock();
        var runner = new AgentRunner([failing, next], _harness.FileSystem, Elevation.User, clock);
        var seen = new Collecting();

        var result = await runner.RunAsync(
            Step([Entry("claude-fable-5-1", "anthropic", "one"), Entry("glm-5.3", "zai", "glm", key: null)]) with { Retries = 2, BackoffSeconds = 1 },
            seen,
            Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal(3, asked);
        Assert.Equal([TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)], clock.Waits);
        Assert.Equal(
            [("the agent failed: it broke", 1, 2, TimeSpan.FromSeconds(1)), ("the agent failed: it broke", 2, 2, TimeSpan.FromSeconds(2))],
            seen.Seen.OfType<WaitingToRetry>().Select(wait => (wait.Cause, wait.Attempt, wait.Of, wait.Delay)));

        var moved = seen.Seen.OfType<FallbackStarted>().Single();

        Assert.Equal("failed past its 2 retries", moved.Why);
        Assert.Equal("glm-5.3", moved.ToModel);
    }

    /// <summary>
    /// What a stop of a launch the walk moves past left - one that failed with no retries, stalled, met its account's
    /// limit, was declined, or ended on a key the provider refused - is said by the move, once in the run's stream, and
    /// carried by the walk's result, though the launch moved to completes and says no error: never dropped with the ending
    /// the next one replaces.
    /// </summary>
    /// <param name="kind">How the launch moved past ended.</param>
    [Theory]
    [InlineData("failed")]
    [InlineData("stalled")]
    [InlineData("limit")]
    [InlineData("declined")]
    [InlineData("key")]
    public async Task WhatALaunchTheWalkMovesPastLeft_IsSaidByTheMoveOnce_AndCarriedByTheWalksResult(string kind)
    {
        const string Left = "'c.part-1', the temporary copy made for 'c', could not be removed: it is held";
        var ended = new Scripted("one")
        {
            Script = async (run, events, _) => Leaving(
                kind switch
                {
                    "failed" => new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: "it broke"),
                    "stalled" => new AgentRunResult(AgentRunStatus.Stalled, Model: run.Model, Error: "it said nothing for 7 s"),
                    "limit" => await AtLimit(run, events, "WORK_KEY"),
                    "declined" => await Refused(run, events, "cyber", turns: 1),
                    _ => new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: "the provider refused WORK_KEY") { KeysRefused = ["WORK_KEY"] },
                },
                Left),
        };
        var next = new Scripted("glm") { Script = (run, events, _) => Completed(run, events, "glm-5.3", turns: 1) };
        var runner = new AgentRunner([ended, next], _harness.FileSystem, Elevation.User, TimeProvider.System);
        var seen = new Collecting();

        var result = await runner.RunAsync(Step([Entry("claude-fable-5-1", "anthropic", "one"), Entry("glm-5.3", "zai", "glm", key: null)]), seen, Token);

        var moved = Assert.Single(seen.Seen.OfType<FallbackStarted>());

        Assert.Equal((AgentRunStatus.Completed, null, null, Left, null), (result.Status, result.Error, result.StopLeft, result.EarlierLeft, result.Problem()));
        Assert.Equal(("glm-5.3", Left), (moved.ToModel, moved.Left));
        Assert.Equal(1, SaidIn(seen.Seen, Left));
    }

    /// <summary>
    /// A failed launch's stop leftover is said once wherever the walk goes on past it: an earlier try's by the retry's
    /// cause, the last try's - the one that spends the retries - by the move; and the walk's result carries both, in the
    /// order they ended, though the launch moved to completes.
    /// </summary>
    [Fact]
    public async Task WhatEachTryOfAFailedAgentLeft_IsSaidOnceWhereTheWalkGoesOnPastIt_TheLastTrysByTheMove()
    {
        const string First = "'c.part-1', the temporary copy made for 'c', could not be removed: it is held";
        const string Last = "'d.part-1', the temporary copy made for 'd', could not be removed: it is held";
        var asked = 0;
        var failing = new Scripted("one")
        {
            Script = (run, _, _) => Task.FromResult(Leaving(new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: "it broke"), ++asked == 1 ? First : Last)),
        };
        var next = new Scripted("glm") { Script = (run, events, _) => Completed(run, events, "glm-5.3", turns: 1) };
        var runner = new AgentRunner([failing, next], _harness.FileSystem, Elevation.User, new JumpingClock());
        var seen = new Collecting();

        var result = await runner.RunAsync(
            Step([Entry("claude-fable-5-1", "anthropic", "one"), Entry("glm-5.3", "zai", "glm", key: null)]) with { Retries = 1, BackoffSeconds = 1 },
            seen,
            Token);

        Assert.Equal((AgentRunStatus.Completed, 2, $"{First}; and {Last}", null), (result.Status, asked, result.EarlierLeft, result.Problem()));
        Assert.Equal($"the agent failed: it broke. Then, met beside it: {First}.", Assert.Single(seen.Seen.OfType<WaitingToRetry>()).Cause);
        Assert.Equal(("failed past its 1 retries", Last), (Assert.Single(seen.Seen.OfType<FallbackStarted>()).Why, seen.Seen.OfType<FallbackStarted>().Single().Left));
        Assert.Equal((1, 1), (SaidIn(seen.Seen, First), SaidIn(seen.Seen, Last)));
    }

    /// <summary>
    /// Where the entry the walk moved to cannot start and none is left, the ending that moved it is the step's after all -
    /// and what its stop left, said by the move, is never said again: the run ends in that ending's own words, its leftover
    /// carried with what the walk went on past and kept as its own no more.
    /// </summary>
    [Fact]
    public async Task WhatALaunchTheWalkMovesPastLeft_IsNeverSaidAgain_WhereTheEntryMovedToCannotStart()
    {
        const string Left = "'c.part-1', the temporary copy made for 'c', could not be removed: it is held";
        var failing = new Scripted("one") { Script = (run, _, _) => Task.FromResult(Leaving(new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: "it broke"), Left)) };
        var unserved = new Scripted("glm") { Script = (run, _, _) => Task.FromResult(AgentEndings.NotStarted("glm", AgentNotStartedBecause.ConfigurationWrong, "the model has no prices", run.Model, run.Mask)) };
        var runner = new AgentRunner([failing, unserved], _harness.FileSystem, Elevation.User, TimeProvider.System);
        var seen = new Collecting();

        var result = await runner.RunAsync(Step([Entry("claude-fable-5-1", "anthropic", "one"), Entry("glm-5.3", "zai", "glm", key: null)]), seen, Token);

        Assert.Equal((AgentRunStatus.Failed, "it broke.", null, Left, null), (result.Status, result.Error, result.StopLeft, result.EarlierLeft, result.Problem()));
        Assert.Equal("it broke.", Assert.Single(seen.Seen.OfType<RunFinished>()).Error);
        Assert.Equal(("glm-5.3", Left), (Assert.Single(seen.Seen.OfType<FallbackStarted>()).ToModel, seen.Seen.OfType<FallbackStarted>().Single().Left));
        Assert.Equal("client 'glm' was not started: the model has no prices", Assert.Single(seen.Seen.OfType<FallbackPassedOver>()).Why);
        Assert.Equal(1, SaidIn(seen.Seen, Left));
    }

    /// <summary>
    /// A failed launch tried again whose retry cannot start, with no entry left, is the step's ending after all - and what
    /// its stop left, said by the retry's cause, is never said again: the run ends in that launch's own words, its leftover
    /// carried after what the launch before it left, each said once.
    /// </summary>
    [Fact]
    public async Task WhatAFailedAgentLeft_IsNeverSaidAgain_WhereItsRetryCannotStart()
    {
        const string First = "'c.part-1', the temporary copy made for 'c', could not be removed: it is held";
        const string Last = "'d.part-1', the temporary copy made for 'd', could not be removed: it is held";
        var asked = 0;
        var declining = new Scripted("one") { Script = async (run, events, _) => Leaving(await Refused(run, events, "cyber", turns: 1), First) };
        var failing = new Scripted("glm")
        {
            Script = (run, _, _) => Task.FromResult(++asked == 1
                ? Leaving(new AgentRunResult(AgentRunStatus.TimedOut, Model: run.Model, Error: "it ran past its time"), Last)
                : AgentEndings.NotStarted("glm", AgentNotStartedBecause.ProgramMissing, "its program is gone", run.Model, run.Mask)),
        };
        var runner = new AgentRunner([declining, failing], _harness.FileSystem, Elevation.User, new JumpingClock());
        var seen = new Collecting();

        var result = await runner.RunAsync(
            Step([Entry("claude-fable-5-1", "anthropic", "one"), Entry("glm-5.3", "zai", "glm", key: null)]) with { Retries = 1, BackoffSeconds = 1 },
            seen,
            Token);

        Assert.Equal(
            (AgentRunStatus.TimedOut, 2, "it ran past its time.", null, $"{First}; and {Last}", null),
            (result.Status, asked, result.Error, result.StopLeft, result.EarlierLeft, result.Problem()));
        Assert.Equal("it ran past its time.", Assert.Single(seen.Seen.OfType<RunFinished>()).Error);
        Assert.Equal(First, Assert.Single(seen.Seen.OfType<FallbackStarted>()).Left);
        Assert.Equal($"the agent failed: it ran past its time. Then, met beside it: {Last}.", Assert.Single(seen.Seen.OfType<WaitingToRetry>()).Cause);
        Assert.Equal((1, 1), (SaidIn(seen.Seen, First), SaidIn(seen.Seen, Last)));
    }

    /// <summary>
    /// A failed agent's retry that cannot be started never ends a step whose agent worked, no move before it: it is passed
    /// over, said so, as an entry a move reaches is - the entry after it asked, from the launch that failed, and where none
    /// is left that launch's ending the step's, what its stop left said by the retry's cause alone. Red where the walk
    /// passes over only an entry a move brought it to (AgentRunner.OrderedAsync).
    /// </summary>
    /// <param name="another">Whether the order holds an entry after the one that failed.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARetryThatCannotStart_IsPassedOver_TheNextEntryAsked_ElseTheFailureStands(bool another)
    {
        const string Left = "'c.part-1', the temporary copy made for 'c', could not be removed: it is held";
        var asked = 0;
        var failing = new Scripted("glm")
        {
            Script = (run, _, _) => Task.FromResult(++asked == 1
                ? Leaving(new AgentRunResult(AgentRunStatus.TimedOut, Model: run.Model, Error: "it ran past its time") { Turns = 1 }, Left)
                : AgentEndings.NotStarted("glm", AgentNotStartedBecause.ProgramMissing, "its program is gone", run.Model, run.Mask)),
        };
        var next = new Scripted("one") { Script = (run, events, _) => Completed(run, events, run.Model!, turns: 1) };
        var runner = new AgentRunner([failing, next], _harness.FileSystem, Elevation.User, new JumpingClock());
        var seen = new Collecting();
        var last = Entry("glm-5.3", "zai", "glm", key: null);

        var result = await runner.RunAsync(
            Step(another ? [last, Entry("claude-fable-5-1", "anthropic", "one", key: null)] : [last]) with { Retries = 1, BackoffSeconds = 1 },
            seen,
            Token);

        Assert.Equal(
            another ? (AgentRunStatus.Completed, null, 2) : (AgentRunStatus.TimedOut, (string?)"it ran past its time.", 1),
            (result.Status, result.Error, result.Turns));
        Assert.Equal((2, null, Left, null), (asked, result.StopLeft, result.EarlierLeft, result.Problem()));
        Assert.Equal("client 'glm' was not started: its program is gone", Assert.Single(seen.Seen.OfType<FallbackPassedOver>()).Why);
        Assert.Equal(
            another ? [("glm-5.3", "claude-fable-5-1", AgentRunner.RetryNotStarted, null)] : Array.Empty<(string, string, string, string?)>(),
            seen.Seen.OfType<FallbackStarted>().Select(moved => (moved.FromModel, moved.ToModel, moved.Why, moved.Left)));
        Assert.Equal(1, SaidIn(seen.Seen, Left));
    }

    /// <summary>
    /// The most answers a step can take that are no better: on each model of its order a first and one more for each of its retries, whichever way each fails - an answer
    /// that does not read, one a check finds wrong, a launch whose agent broke. Where the run says no retries, a model's answers are sent back as often as the output says, each
    /// model's for itself, and no launch is begun anew. Red where each way has a count of its own, a launch begun anew has the repairs of a first, or one model spends another's.
    /// </summary>
    /// <param name="retries">The retries the run says; null where it says none.</param>
    [Theory]
    [InlineData(3)]
    [InlineData(null)]
    public async Task AModelsAnswers_AreCountedTogether_WhicheverWayEachFails(int? retries)
    {
        var most = 1 + (retries ?? 2);
        const string Schema = """{"type":"object","additionalProperties":false,"required":["at"],"properties":{"at":{"type":"string"}}}""";
        var answers = new List<string>();

        async Task<AgentRunResult> Script(AgentRun run, IAgentEventSink events, CancellationToken token)
        {
            var gate = new StructuredOutputGate(run.Output!, run.Mask);

            while (true)
            {
                answers.Add(run.Model!);

                // By turns: one that does not read, one found wrong, an agent that breaks; without retries, ones that do not read alone.
                var nth = answers.Count(model => model == run.Model);

                if (nth % 3 == 0 && retries is not null)
                {
                    return new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: "it broke");
                }

                var output = System.Text.Json.Nodes.JsonNode.Parse(nth % 3 == 1 || retries is null ? "{\"at\":1}" : $"{{\"at\":\"{nth}\"}}")!;

                if (await gate.CheckedAsync(Envelopes.Of(output), "t", events, _ => Task.CompletedTask) is { } ended)
                {
                    return ended with { Model = run.Model };
                }

                Assert.True(answers.Count < 50, "the model is asked without end");
            }
        }

        var runner = new AgentRunner([new Scripted("one") { Script = Script }, new Scripted("two") { Script = Script }], _harness.FileSystem, Elevation.User, new JumpingClock());
        var seen = new Collecting();
        var step = Step([Entry("claude-opus-5-5", "anthropic", "one", key: null), Entry("claude-fable-5-1", "anthropic", "two", key: null)]) with
        {
            Output = new AgentOutput("o", Schema) { Corrections = given => Task.FromResult<IReadOnlyList<string>>(given.Unread.Count > 0 ? [] : [$"'{given.Output["at"]}' is wrong"]) },
            Retries = retries,
            BackoffSeconds = 1,
        };

        var result = await runner.RunAsync(step, seen, Token);

        Assert.Equal(AgentRunStatus.InvalidOutput, result.Status);
        Assert.Equal([.. Enumerable.Repeat("claude-opus-5-5", most), .. Enumerable.Repeat("claude-fable-5-1", most)], answers);
        Assert.Equal(retries is null ? [] : [(3, 3), (3, 3)], seen.Seen.OfType<WaitingToRetry>().Select(waits => (waits.Attempt, waits.Of)));
    }

    /// <summary>
    /// A retry that cannot be started, of an agent the walk had moved to, moves the step on from the launch that failed and
    /// for its failure, never from the launch the move before it left. Red where what the walk goes on from is the last
    /// move's alone (AgentRunner.OrderedAsync).
    /// </summary>
    [Fact]
    public async Task ARetryThatCannotStart_PastAMove_MovesOnFromTheLaunchThatFailed()
    {
        var asked = 0;
        var declining = new Scripted("one") { Script = (run, events, _) => Refused(run, events, "cyber", turns: 1) };
        var failing = new Scripted("glm")
        {
            Script = (run, _, _) => Task.FromResult(++asked == 1
                ? new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: "it broke") { Turns = 1 }
                : AgentEndings.NotStarted("glm", AgentNotStartedBecause.ProgramMissing, "its program is gone", run.Model, run.Mask)),
        };
        var last = new Scripted("two") { Script = (run, events, _) => Completed(run, events, run.Model!, turns: 1) };
        var runner = new AgentRunner([declining, failing, last], _harness.FileSystem, Elevation.User, new JumpingClock());
        var seen = new Collecting();

        var result = await runner.RunAsync(
            Step([Entry("claude-fable-5-1", "anthropic", "one", key: null), Entry("glm-5.3", "zai", "glm", key: null), Entry("claude-opus-5-5", "anthropic", "two", key: null)]) with { Retries = 1, BackoffSeconds = 1 },
            seen,
            Token);

        Assert.Equal((AgentRunStatus.Completed, 3), (result.Status, result.Turns));
        Assert.Equal(
            [("claude-fable-5-1", "glm-5.3", "declined (cyber)"), ("glm-5.3", "claude-opus-5-5", AgentRunner.RetryNotStarted)],
            seen.Seen.OfType<FallbackStarted>().Select(moved => (moved.FromModel, moved.ToModel, moved.Why)));
    }

    /// <summary>
    /// The walk says which entries it tried: one the machine cannot use, passed over on the way to the entry a decline
    /// moves to, untried; the entry moved to that could not be started, tried. So a run whose first launch began and paid,
    /// then declined, is a run made over that whole walk - its model the one that served the paid turns, their cost its -
    /// though an unusable entry stood between that launch and the one that could not start. Red where the walk says every
    /// entry it passes over alike (AgentRunner.OrderedAsync, FallbackPassedOver.Tried), or the spend reads an untried one
    /// as one tried (AgentRunSpend).
    /// </summary>
    [Fact]
    public async Task AnUnusableEntryBetweenAPaidLaunchAndOneThatCannotStart_LeavesTheRunMade()
    {
        var turn = new AgentUsage(InputTokens: 1_000_000, OutputTokens: 0, CacheReadTokens: 0, CacheWriteTokens: 0, CacheWrite1hTokens: 0, Searches: 0);
        var declining = new Scripted("one")
        {
            Script = async (run, events, _) =>
            {
                await events.EmitAsync(new SessionStarted("one", run.Model!, "hash", [], [], HandedConversation: false, run.Provider));
                await events.EmitAsync(new UsageReported(turn, turn));

                return new AgentRunResult(AgentRunStatus.Refused, Model: run.Model, Turns: 1, Error: "the model declined the request (cyber)")
                {
                    DeclinedFor = "cyber",
                    Served = [new AgentServedModel(run.Model!, 1)],
                };
            },
        };
        var unserved = new Scripted("two")
        {
            Script = (run, _, _) => Task.FromResult(AgentEndings.NotStarted("two", AgentNotStartedBecause.ConfigurationWrong, "no answer was served", run.Model, run.Mask)),
        };
        var runner = new AgentRunner([declining, unserved], _harness.FileSystem, Elevation.User, new JumpingClock());
        var seen = new Collecting();

        var result = await runner.RunAsync(
            Step([Entry("claude-opus-5-5", "anthropic", "one", key: null), Entry("glm-5.3", "zai", "glm", key: "ZAI_KEY", usable: false), Entry("claude-fable-5-1", "anthropic", "two", key: null)]),
            seen,
            Token);

        var spend = new AgentRunSpend(AgentRunSpendTests.Anthropic(), "claude-opus-5-5");

        foreach (var happened in seen.Seen)
        {
            await spend.EmitAsync(happened);
        }

        var cost = new FlowAskedCost(spend);

        Assert.Equal(AgentRunStatus.Refused, result.Status);
        Assert.Equal([("glm-5.3", false), ("claude-fable-5-1", true)], seen.Seen.OfType<FallbackPassedOver>().Select(passed => (passed.Model, passed.Tried)));
        Assert.Equal((true, true, "claude-opus-5-5", (double?)5.0), (spend.Began, cost.Ran, cost.Model, cost.Usd));
    }

    /// <summary>
    /// A retry is a launch of its own, and the walk says it leaves the one under way before its wait: a first launch that
    /// began, paid and failed, then a retry that opened its session and could not start, is a run made - its cost said, its
    /// model the one that served it, its beginning the first launch's session, never the retry's. Red where the walk says
    /// no launch left at a retry (AgentRunner.OrderedAsync, LaunchLeft), or the spend reads where a launch ends from a move
    /// alone (AgentRunSpend).
    /// </summary>
    [Fact]
    public async Task APaidLaunchsRetryThatCannotStart_LeavesTheRunMade_BegunAsTheFirstLaunchBegan()
    {
        var turn = new AgentUsage(InputTokens: 1_000_000, OutputTokens: 0, CacheReadTokens: 0, CacheWriteTokens: 0, CacheWrite1hTokens: 0, Searches: 0);
        var asked = 0;
        var failing = new Scripted("one")
        {
            Script = async (run, events, _) =>
            {
                await events.EmitAsync(new SessionStarted("one", run.Model!, "hash", [], [], HandedConversation: false, run.Provider));

                if (++asked > 1)
                {
                    return AgentEndings.NotStarted("one", AgentNotStartedBecause.ConfigurationWrong, "no answer was served", run.Model, run.Mask);
                }

                await events.EmitAsync(new UsageReported(turn, turn));

                return new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: "it broke") { Turns = 1 };
            },
        };
        var runner = new AgentRunner([failing], _harness.FileSystem, Elevation.User, new JumpingClock());
        var seen = new Collecting();

        var result = await runner.RunAsync(Step([Entry("claude-opus-5-5", "anthropic", "one", key: null)]) with { Retries = 1, BackoffSeconds = 1 }, seen, Token);

        var spend = new AgentRunSpend(AgentRunSpendTests.Anthropic(), "claude-opus-5-5");

        foreach (var happened in seen.Seen)
        {
            await spend.EmitAsync(happened);
        }

        var cost = new FlowAskedCost(spend);
        var sessions = seen.Seen.OfType<SessionStarted>().Select(session => session.At).ToList();

        Assert.Equal((AgentRunStatus.Failed, 2), (result.Status, asked));
        Assert.Equal(2, sessions.Count);
        Assert.NotEqual(sessions[0], sessions[1]);
        Assert.Equal(seen.Seen.FindIndex(one => one is WaitingToRetry) - 1, seen.Seen.FindIndex(one => one is LaunchLeft));
        Assert.Single(seen.Seen.OfType<LaunchLeft>());
        Assert.Equal((true, (DateTimeOffset?)sessions[0], true, "claude-opus-5-5", (double?)5.0), (spend.Began, spend.BeganAt, cost.Ran, cost.Model, cost.Usd));
    }

    /// <summary>
    /// A run ends on the model its last launch stood on, served or not: one whose launch after a move failed at its first
    /// request names the model moved to, and one whose client moved inside its own run the model it moved to there - never
    /// the last that served, which each moved from. Red where the model the run ended on is read of those that served it
    /// (AgentRunResult.EndedOn), and where the walk names the entry it began the launch on (AgentRunner.OrderedAsync).
    /// </summary>
    /// <param name="inside">Whether the client itself moves inside the launch.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARunWhoseLastLaunchWasServedNothing_EndsOnTheModelItStoodOn(bool inside)
    {
        var declining = new Scripted("one") { Script = (run, events, _) => Refused(run, events, "cyber", turns: 1) };
        var failing = new Scripted("glm")
        {
            Script = async (run, events, _) =>
            {
                if (inside)
                {
                    await events.EmitAsync(new FallbackStarted("glm-5.3", "zai", "glm", "glm-5.4", "zai", "glm", "declined", "the request is sent again", Turn: 1, ThrewAway: false, CreditAsked: false));
                }

                return new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: "its service failed") { ServiceFailed = true };
            },
        };
        var runner = new AgentRunner([declining, failing], _harness.FileSystem, Elevation.User, new JumpingClock());

        var result = await runner.RunAsync(
            Step([Entry("claude-fable-5-1", "anthropic", "one", key: null), Entry("glm-5.3", "zai", "glm", key: null)]),
            events: null,
            Token);

        Assert.Equal((AgentRunStatus.Failed, "its service failed"), (result.Status, result.Error));
        Assert.Equal(["claude-fable-5-1"], result.Served.Select(served => served.Model));
        Assert.Equal(inside ? "glm-5.4" : "glm-5.3", result.EndedOn);
    }

    /// <summary>
    /// What a launch that raised did and used, as its client told it, is the run's with what the launches before it did -
    /// in its result, and told to whoever asked for the run, which a raise hands no result - and how it ended is the raise's.
    /// Red where the runner's result of a throw holds nothing (AgentRunner.Thrown), and where the raise is told no one
    /// (AgentRunner.RunAsync).
    /// </summary>
    [Fact]
    public async Task WhatALaunchThatRaisedDid_IsTheRuns_AndToldBeforeTheRaiseGoesOn()
    {
        var declining = new Scripted("one") { Script = (run, events, _) => Refused(run, events, "cyber", turns: 2) };
        var raising = new Scripted("glm")
        {
            Script = (run, _, _) =>
            {
                run.Raised!(new AgentRunResult(AgentRunStatus.Failed) { Turns = 1, ToolCalls = 4, Files = ["a.cs"], Usage = new AgentUsageReport(FakeChat.Used(), [new AgentModelUsage(run.Model!, FakeChat.Used())]) });
                throw new InvalidOperationException("the sync broke");
            },
        };
        var runner = new AgentRunner([declining, raising], _harness.FileSystem, Elevation.User, new JumpingClock());
        AgentRunResult? told = null;

        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunAsync(
            Step([Entry("claude-fable-5-1", "anthropic", "one", key: null), Entry("glm-5.3", "zai", "glm", key: null)]) with { Raised = ended => told = ended },
            events: null,
            Token));

        Assert.Equal((AgentRunStatus.Failed, "the sync broke", 3, 4, "glm-5.3"), (told!.Status, told.Error, told.Turns, told.ToolCalls, told.EndedOn));
        Assert.Equal((FakeChat.Used(), null), (told.Usage!.Total, told.Problem()));
        Assert.Equal(["a.cs"], told.Files);
    }

    /// <summary>
    /// A run paused before its next launch ends on the model its last launch stood on, for the pause began none. Red where an
    /// ending no launch made names no model of its own (AgentRunTotals.Add).
    /// </summary>
    [Fact]
    public void AnEndingNoLaunchMade_EndsOnTheModelOfTheLaunchBeforeIt()
    {
        var totals = new AgentRunTotals();
        totals.Add(new AgentRunResult(AgentRunStatus.Failed, Model: "m1", Error: "it broke") { LastModel = "m2", Served = [new AgentServedModel("m1", 1)], Turns = 1 });
        totals.Add(AgentEndings.HandedOff(null, "the run paused", new Masking()));

        Assert.Equal("m2", totals.Finished("m1").EndedOn);
    }

    /// <summary>
    /// A run whose one entry's client is handed it and answers it could not start - its program gone - began no launch, and
    /// names no model a launch stood on. Red where an entry that could not start counts as begun (Watching.BegunOn).
    /// </summary>
    [Fact]
    public async Task AnEntryWhoseClientCouldNotStart_BeganNoLaunch()
    {
        var unstarted = new Scripted("one") { Script = (run, _, _) => Task.FromResult(AgentEndings.NotStarted("one", AgentNotStartedBecause.ProgramMissing, "its program is gone", run.Model, run.Mask)) };
        var runner = new AgentRunner([unstarted], _harness.FileSystem, Elevation.User, TimeProvider.System);

        var result = await runner.RunAsync(Step([Entry("claude-fable-5-1", "anthropic", "one")]), new Collecting(), Token);

        Assert.Equal((AgentRunStatus.NotStarted, (string?)null), (result.Status, result.LastModel));
    }

    /// <summary>
    /// A run's totals have launched only once an ending a launch began is added - one carrying the model it stood on - never
    /// for an ending no launch made: a pause, a run ended before it began. Red where any ending added counts as a launch
    /// (AgentRunTotals.Launched).
    /// </summary>
    [Fact]
    public void ARunsTotals_HaveLaunchedOnlyOnceALaunchBegan()
    {
        var totals = new AgentRunTotals();
        totals.Add(AgentEndings.HandedOff(null, "the run paused", new Masking()));
        totals.Add(new AgentRunResult(AgentRunStatus.Cancelled, Model: "m1", Error: AgentRunner.CutBeforeItBegan));
        var unbegun = totals.Launched;
        totals.Add(new AgentRunResult(AgentRunStatus.Failed, Model: "m1", Error: "it broke") { LastModel = "m1" });

        Assert.Equal((false, true), (unbegun, totals.Launched));
    }

    /// <summary>
    /// What every launch of a run did is the run's, whatever the last of them came to: a file or a refused key named by
    /// several once - a file one launch read and another wrote among those written, one none wrote never - what the end of each could not reach and the session files each kept, the models that served each from
    /// the turn of the run it began at, and what each launch gone on past left - a launch that is a walk of its own carrying
    /// what its own launches left before its ending's - each once, in their order. Red where the run keeps the last launch's
    /// alone of any of them (AgentRunTotals).
    /// </summary>
    [Fact]
    public void WhatEveryLaunchOfARunDid_IsTheRuns_WhateverTheLastCameTo()
    {
        var totals = new AgentRunTotals();

        totals.Add(Leaving(
            new AgentRunResult(AgentRunStatus.Failed, Model: "m1", Error: "it broke")
            {
                Turns = 2,
                Files = ["a", "b"],
                Written = ["a"],
                KeysRefused = ["K1"],
                Uncontained = ["a child of the first"],
                SessionFilesRemoved = ["s1"],
                Served = [new AgentServedModel("m1", 1)],
                EarlierLeft = "what its first launch left",
            },
            "what its ending left"));
        totals.WentOnPast();
        totals.Add(new AgentRunResult(AgentRunStatus.Completed, FinalText: "done", Model: "m2")
        {
            Turns = 1,
            Files = ["a", "b", "c"],
            Written = ["b"],
            KeysRefused = ["K1", "K2"],
            Uncontained = ["a child of the second"],
            SessionFilesRemoved = ["s2"],
            Served = [new AgentServedModel("m2", 1)],
            EarlierLeft = "what the second's first launch left",
        });

        var run = totals.Finished("m");

        Assert.Equal((AgentRunStatus.Completed, "done", "m", "m2", 3, null), (run.Status, run.FinalText, run.Model, run.EndedOn, run.Turns, run.Problem()));
        Assert.Equal(["a", "b", "c"], run.Files);
        Assert.Equal(["a", "b"], run.Written);
        Assert.Equal(["K1", "K2"], run.KeysRefused);
        Assert.Equal(["a child of the first", "a child of the second"], run.Uncontained);
        Assert.Equal(["s1", "s2"], run.SessionFilesRemoved);
        Assert.Equal([new AgentServedModel("m1", 1), new AgentServedModel("m2", 3)], run.Served);
        Assert.Equal((null, "what its first launch left; and what its ending left; and what the second's first launch left"), (run.StopLeft, run.EarlierLeft));
    }

    /// <summary><paramref name="result"/>, ended by a stop of its work that left <paramref name="left"/>, said after its error as every leftover is.</summary>
    private static AgentRunResult Leaving(AgentRunResult result, string left)
        => result with { Error = DssHarness.Core.Results.StoppedLeavingException.Told(result.Error!, left), StopLeft = left };

    /// <summary>How many times <paramref name="text"/> is said in <paramref name="events"/>, each written as the run's stream writes it but for its escaping.</summary>
    private static int SaidIn(IEnumerable<AgentEvent> events, string text)
        => events.Sum(one =>
        {
            var written = System.Text.Json.JsonSerializer.Serialize(one, typeof(AgentEvent), Unescaped);

            return (written.Length - written.Replace(text, string.Empty, StringComparison.Ordinal).Length) / text.Length;
        });

    /// <summary>The stream's own writing, with nothing escaped a reader of the text would not see.</summary>
    private static readonly System.Text.Json.JsonSerializerOptions Unescaped = new(JsonStateFile.LineOptions) { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// A chat's run is never moved inside the runner: a launch begun there would answer the chat's first message again,
    /// on the channel the ended one had read the person's lines from. The walk ends with the launch's ending, says the
    /// move as the chat's own going on, and hands back the order the chat goes on by - the entry it would move to, and
    /// each after it marked as the walk would pass it over.
    /// </summary>
    [Fact]
    public async Task AChatsRun_IsNeverMovedInsideTheRunner_TheMoveHandedBack()
    {
        var limited = new Scripted("one") { Script = (run, events, _) => AtLimit(run, events, "WORK_KEY") };
        var next = new Scripted("glm");
        var runner = new AgentRunner([limited, next], _harness.FileSystem, Elevation.User, TimeProvider.System);
        var seen = new Collecting();

        var result = await runner.RunAsync(
            Step([Entry("claude-fable-5-1", "anthropic", "one"), Entry("glm-5.3", "zai", "glm", key: null), Entry("claude-opus-5-5", "anthropic", "one")])
                with { Chat = true, Messages = new AgentMessages() },
            seen,
            Token);

        Assert.Equal(AgentRunStatus.RateLimited, result.Status);
        Assert.Null(next.Given);
        Assert.Equal(
            [("glm-5.3", true, (string?)null), ("claude-opus-5-5", false, $"the limit covers it until {StillLifts:u}")],
            result.GoesOnBy!.Order.Select(entry => (entry.Model, entry.Usable, entry.WhyNot)));
        Assert.Equal(("claude-fable-5-1", "limit"), (result.GoesOnBy.Moved.From.Model, result.GoesOnBy.Moved.Why));

        var moved = Assert.Single(seen.Seen.OfType<FallbackStarted>());
        Assert.Equal(("claude-fable-5-1", "glm-5.3", "limit", AgentFallback.ChatGoesOn), (moved.FromModel, moved.ToModel, moved.Why, moved.How));
    }

    /// <summary>
    /// The move a chat's run hands back names nothing the launch it moves from left: that launch's ending is the run's own,
    /// and says it - so what it left is said once in the run's record, and kept as the ending's.
    /// </summary>
    [Fact]
    public async Task AChatsMoveHandedBack_NamesNoLeftover_TheRunsEndingSaysIt()
    {
        const string Left = "'c.part-1', the temporary copy made for 'c', could not be removed: it is held";
        var failing = new Scripted("one") { Script = (run, _, _) => Task.FromResult(Leaving(new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: "it broke"), Left)) };
        var next = new Scripted("glm");
        var runner = new AgentRunner([failing, next], _harness.FileSystem, Elevation.User, TimeProvider.System);
        var seen = new Collecting();

        var result = await runner.RunAsync(
            Step([Entry("claude-fable-5-1", "anthropic", "one"), Entry("glm-5.3", "zai", "glm", key: null)]) with { Chat = true, Messages = new AgentMessages() },
            seen,
            Token);

        var moved = Assert.Single(seen.Seen.OfType<FallbackStarted>());
        Assert.Equal(("glm-5.3", AgentFallback.ChatGoesOn, (string?)null), (moved.ToModel, moved.How, moved.Left));
        Assert.Null(next.Given);
        Assert.Equal(
            (AgentRunStatus.Failed, $"it broke. Then, met beside it: {Left}.", Left, null, null),
            (result.Status, result.Error, result.StopLeft, result.EarlierLeft, result.Problem()));
        Assert.Equal(result.Error, Assert.Single(seen.Seen.OfType<RunFinished>()).Error);
        Assert.Equal(1, SaidIn(seen.Seen, Left));
    }

    /// <summary>
    /// A chat whose order a move handed back goes on from that move: the walk passes a first entry that cannot be started
    /// over - as it passes one a move of its own reached - and, a chat's run never being moved inside the runner, hands
    /// back the order from the entry after it with the move that brought the chat there, said again as the chat's own
    /// going on, so the chat's next run begins there and never asks the entry that cannot start again - and names no model a
    /// launch stood on, for none began.
    /// </summary>
    [Fact]
    public async Task AChatAMoveBroughtToAnEntryThatCannotStart_IsHandedTheEntryAfterIt()
    {
        var unserved = new Scripted("two") { Script = (run, _, _) => Task.FromResult(AgentEndings.NotStarted("two", AgentNotStartedBecause.ConfigurationWrong, "the model has no maxOutputTokens", run.Model, run.Mask)) };
        var third = new Scripted("three") { Script = (run, events, _) => Completed(run, events, "claude-haiku-5-5", turns: 1) };
        var runner = new AgentRunner([unserved, third], _harness.FileSystem, Elevation.User, TimeProvider.System);
        var seen = new Collecting();
        var from = Entry("claude-fable-5-1", "anthropic", "one", key: null);

        var result = await runner.RunAsync(
            Step([Entry("claude-opus-5-5", "anthropic", "two", key: null), Entry("claude-haiku-5-5", "anthropic", "three", key: null)])
                with { Chat = true, Messages = new AgentMessages(), Moved = new AgentMove(from, "failed, with no retries") },
            seen,
            Token);

        Assert.Equal(
            (AgentRunStatus.NotStarted, "client 'two' was not started: the model has no maxOutputTokens"),
            (result.Status, result.Error));
        Assert.Null(third.Given);
        Assert.Equal(
            ("claude-opus-5-5", "client 'two' was not started: the model has no maxOutputTokens"),
            (Assert.Single(seen.Seen.OfType<FallbackPassedOver>()).Model, seen.Seen.OfType<FallbackPassedOver>().Single().Why));
        Assert.Equal(
            [("claude-fable-5-1", "claude-haiku-5-5", "failed, with no retries", AgentFallback.ChatGoesOn)],
            seen.Seen.OfType<FallbackStarted>().Select(moved => (moved.FromModel, moved.ToModel, moved.Why, moved.How)));
        Assert.Equal(["claude-haiku-5-5"], result.GoesOnBy!.Order.Select(entry => entry.Model));
        Assert.Equal(("claude-fable-5-1", "failed, with no retries"), (result.GoesOnBy.Moved.From.Model, result.GoesOnBy.Moved.Why));
        Assert.Null(result.LastModel);
    }

    /// <summary>
    /// A run interrupted as its first launch fails moves on to the next entry, where it ends before its client is handed
    /// it: no launch began there, so the model the run last stood on stays the first launch's, never the entry it moved
    /// to. Red where the walk names an ending no launch made as one a launch stood on (AgentRunner, Watching.BegunOn).
    /// </summary>
    [Fact]
    public async Task ARunEndedBeforeItsNextLaunchBegan_StandsOnTheModelItsLastLaunchDid()
    {
        var interrupt = new AgentTurnInterrupt();
        var failing = new Scripted("one")
        {
            Script = (run, _, _) =>
            {
                interrupt.Interrupt();
                return Task.FromResult(new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: "it broke"));
            },
        };
        var next = new Scripted("glm") { Script = (run, events, _) => Completed(run, events, "glm-5.3", turns: 1) };
        var runner = new AgentRunner([failing, next], _harness.FileSystem, Elevation.User, TimeProvider.System);

        var result = await runner.RunAsync(
            Step([Entry("claude-fable-5-1", "anthropic", "one"), Entry("glm-5.3", "zai", "glm", key: null)]) with { Interrupt = interrupt },
            new Collecting(),
            Token);

        Assert.Equal((AgentRunStatus.Cancelled, AgentRunner.CutBeforeItBegan, "claude-fable-5-1"), (result.Status, result.Error, result.LastModel));
        Assert.Null(next.Given);
    }

    /// <summary>
    /// A chat's run is one launch held open between the person's messages, which only a client that renders its
    /// conversations holds: one that stores them, and takes each message as a run of its own, never begins one - so a
    /// chat's run is always counted by a client that says which of its messages it answered.
    /// </summary>
    [Fact]
    public async Task AChatsRun_OnAClientThatStoresItsConversations_NeverBegins()
    {
        var storing = new Scripted("glm")
        {
            Capabilities = new(
                Streaming: true,
                Thinking: true,
                WritableWhileWorking: true,
                AgentConversationHandling.Handed,
                SchemaEnforcedOutput: false,
                AgentToolsOwner.Harness,
                AgentToolsOwner.Harness,
                ReportsCost: false,
                ["low", "high"],
                ProviderType: "none",
                ToldModelBy: "the test"),
        };
        var runner = new AgentRunner([storing], _harness.FileSystem, Elevation.User, TimeProvider.System);

        var result = await runner.RunAsync(Step([Entry("glm-5.3", "zai", "glm", key: null)]) with { Chat = true, Messages = new AgentMessages() }, new Collecting(), Token);

        Assert.Equal(
            (AgentRunStatus.NotStarted, (AgentNotStartedBecause?)AgentNotStartedBecause.ConfigurationWrong, "client 'glm' was not started: a chat's run is one launch held open between the person's messages, and the client 'glm' holds none open: it takes each message as a run of its own"),
            (result.Status, result.NotStartedBecause, result.Error));
        Assert.Null(storing.Given);
    }

    /// <summary>
    /// The session id the engine made before the prompt was written is the first launch's alone: a retry on the model,
    /// and the move to the next, each begin a session of their own, which their clients name.
    /// </summary>
    [Fact]
    public async Task TheSessionIdTheEngineMade_IsTheFirstLaunchsAlone()
    {
        var given = new List<string?>();
        var failing = new Scripted("one")
        {
            Script = (run, events, _) =>
            {
                given.Add(run.SessionId);
                return Task.FromResult(new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: "it broke"));
            },
        };
        var next = new Scripted("glm")
        {
            Script = (run, events, _) =>
            {
                given.Add(run.SessionId);
                return Completed(run, events, "glm-5.3", turns: 1);
            },
        };
        const string id = "3f2504e0-4f89-41d3-9a0c-0305e82c3301";

        var result = await new AgentRunner([failing, next], _harness.FileSystem, Elevation.User, TimeProvider.System).RunAsync(
            Step([Entry("claude-fable-5-1", "anthropic", "one"), Entry("glm-5.3", "zai", "glm", key: null)]) with { Retries = 1, BackoffSeconds = 0, SessionId = id },
            new Collecting(),
            Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal([id, null, null], given);
    }

    /// <summary>
    /// A compacted step is said compacted once, as its first launch is given the compacted conversation, and counted
    /// once however many launches its walk makes - a retry and a move are given the same conversation, never a new
    /// compaction. Each launch is given the record as the compaction says it is carried: the first message whole, or
    /// the continuation before the step's own task.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACompactedStep_IsSaidCompactedOnce_AsItsFirstLaunchIsGivenIt(bool beforeItsTask)
    {
        var given = new List<(string? Compaction, string? Continuation, string Task)>();
        var failing = new Scripted("one")
        {
            Script = (run, events, _) =>
            {
                given.Add((run.Compaction, run.Continuation?.Text, run.UserPrompt));
                return Task.FromResult(new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: "it broke"));
            },
        };
        var next = new Scripted("glm")
        {
            Script = (run, events, _) =>
            {
                given.Add((run.Compaction, run.Continuation?.Text, run.UserPrompt));
                return Completed(run, events, "glm-5.3", turns: 1);
            },
        };
        var compaction = new AgentCompacted("the record", KeptWordForWord: 1, Reduced: 2, SizeBefore: 300, SizeAfter: 10) { BeforeItsTask = beforeItsTask };
        var seen = new Collecting();

        var result = await new AgentRunner([failing, next], _harness.FileSystem, Elevation.User, TimeProvider.System).RunAsync(
            Step([Entry("claude-fable-5-1", "anthropic", "one"), Entry("glm-5.3", "zai", "glm", key: null)]) with
            {
                Retries = 1,
                BackoffSeconds = 0,
                Continuation = AgentContinuationText.Of("the request's own continuation"),
                Compaction = compaction,
            },
            seen,
            Token);

        (string?, string?, string) each = beforeItsTask ? (null, "the record", "do the thing") : ("the record", "the request's own continuation", "do the thing");

        Assert.Equal((AgentRunStatus.Completed, 1), (result.Status, result.Compactions));
        Assert.Equal([each, each, each], given);
        Assert.Equal(
            new Compacted(AgentCompaction.AnsweredCompact, string.Empty, string.Empty, 1, 2, 300, 10),
            Assert.Single(seen.Seen.OfType<Compacted>()) with { Seq = 0, At = default });
        Assert.True(seen.Seen.FindIndex(one => one is Compacted) < seen.Seen.FindIndex(one => one is WaitingToRetry), "said as the first launch is given it, before the retry");
    }

    /// <summary>
    /// A failed agent with no retries given moves at once, and one whose retries are spent on its last model ends
    /// failed: only when every model was tried does the failure meet the step's own ending.
    /// </summary>
    [Fact]
    public async Task AFailedAgentWithNoRetries_MovesAtOnce_AndEndsFailedWhereEveryModelWasTried()
    {
        var failing = new Scripted("one") { Script = (run, events, _) => Task.FromResult(new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: "it broke")) };
        var alsoFailing = new Scripted("glm") { Script = (run, events, _) => Task.FromResult(new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: "it broke too")) };
        var runner = new AgentRunner([failing, alsoFailing], _harness.FileSystem, Elevation.User, TimeProvider.System);

        var result = await runner.RunAsync(
            Step([Entry("claude-fable-5-1", "anthropic", "one"), Entry("glm-5.3", "zai", "glm", key: null)]),
            events: null,
            Token);

        Assert.Equal(AgentRunStatus.Failed, result.Status);
        Assert.Contains("it broke too", result.Error, StringComparison.Ordinal);
    }

    /// <summary>
    /// The provider's service failing past the client's own tries is neither retried nor moved past: every model of
    /// the step is reached through the same service, so the ending stands for the run to pause on.
    /// </summary>
    [Fact]
    public async Task AProvidersServiceFailure_IsNeitherRetriedNorMovedPast()
    {
        var asked = 0;
        var unreachable = new Scripted("one")
        {
            Script = (run, events, _) =>
            {
                asked++;
                return Task.FromResult(new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: "the provider's service failed past its 4 tries: unreachable") { ServiceFailed = true });
            },
        };
        var next = new Scripted("glm") { Script = (run, events, _) => Completed(run, events, "glm-5.3", turns: 1) };
        var runner = new AgentRunner([unreachable, next], _harness.FileSystem, Elevation.User, TimeProvider.System);
        var seen = new Collecting();

        var result = await runner.RunAsync(
            Step([Entry("claude-fable-5-1", "anthropic", "one"), Entry("glm-5.3", "zai", "glm", key: null)]) with { Retries = 3, BackoffSeconds = 1 },
            seen,
            Token);

        Assert.Equal(AgentRunStatus.Failed, result.Status);
        Assert.True(result.ServiceFailed);
        Assert.Equal(1, asked);
        Assert.Empty(seen.Seen.OfType<WaitingToRetry>());
        Assert.Empty(seen.Seen.OfType<FallbackStarted>());
    }

    /// <summary>
    /// A launch's isolation is the attempt's that starts a process of the agent's: where the order's API model serves, the
    /// launch says no notice and records no mechanism, whether it was decided one or none - on a machine with none, nothing
    /// is said of it; where the API model fails and the walk moves to Claude Code, the isolation is said as Claude Code
    /// starts - its notice, where it has one, after the move - Claude Code is handed its profile, and the record names
    /// what it ran under; and where Claude Code, moved to, never starts its process and the walk moves on to an API model
    /// that serves, the record says none was needed.
    /// </summary>
    [Fact]
    public async Task ALaunchsIsolation_IsTheAttemptsThatStartsClaudeCode_NoneSaidOrRecordedWhereAnApiModelServes()
    {
        const string ClaudeCode = DssHarness.Core.Agents.ClaudeCode.ClaudeCodeClient.ClientName;
        const string StartsNone = DssHarness.Core.Agents.Isolation.LaunchIsolation.StartsNoProcess;
        var under = new DssHarness.Core.Agents.Isolation.LaunchIsolation("required", new PassThroughMechanism("bubblewrap", "0.9.0") { Leaves = "abstract Unix sockets" }, null, null)
        {
            ClaudeCode = IsolationProfile.Nothing,
        };
        var none = new DssHarness.Core.Agents.Isolation.LaunchIsolation("preferred", null, "bubblewrap is not here", "install it");

        foreach (var (isolation, apiServes, notices, record) in new (DssHarness.Core.Agents.Isolation.LaunchIsolation, bool, string[], DssHarness.Core.Agents.Isolation.AgentIsolationRecord)[]
        {
            (under, true, [], new("required") { None = StartsNone }),
            (none, true, [], new("preferred") { None = StartsNone }),
            (under, false, ["the agent runs inside bubblewrap, which leaves abstract Unix sockets reached"], new("required") { Mechanism = "bubblewrap", Version = "0.9.0", Leaves = "abstract Unix sockets" }),
            (none, false, [none.Notice!], new("preferred") { None = "bubblewrap is not here" }),
        })
        {
            var api = new Scripted("claude-api")
            {
                Script = (run, events, _) => apiServes ? Completed(run, events, run.Model!, turns: 1) : Task.FromResult(new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: "it broke")),
            };
            var code = new Scripted(ClaudeCode)
            {
                Script = (run, events, _) =>
                {
                    run.ProcessStarted!();
                    return Completed(run, events, run.Model!, turns: 1);
                },
            };
            var seen = new Collecting();

            var result = await new AgentRunner([api, code], _harness.FileSystem, Elevation.User, TimeProvider.System).RunAsync(
                Step([Entry("claude-fable-5-1", "anthropic", "claude-api"), Entry("claude-opus-5-5", "anthropic", ClaudeCode, key: null)]) with
                {
                    Retries = 0,
                    BackoffSeconds = 0,
                    Isolation = isolation,
                },
                seen,
                Token);

            Assert.Equal(AgentRunStatus.Completed, result.Status);
            Assert.Equal(notices, seen.Seen.OfType<Notice>().Select(notice => notice.Text));
            Assert.Equal(record, result.Isolation);
            Assert.Equal(apiServes ? null : isolation.ForClaudeCode, code.Given?.Isolation);
            Assert.Null(api.Given!.Isolation);

            // The notice is said as Claude Code starts, after the walk's move to it, never before the API model's attempt.
            if (notices.Length > 0)
            {
                Assert.True(seen.Seen.FindIndex(one => one is FallbackStarted) < seen.Seen.FindIndex(one => one is Notice));
            }
        }

        var failing = new Scripted("claude-api")
        {
            Script = (run, events, _) => run.Model == "claude-fable-5-1" ? Task.FromResult(new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: "it broke")) : Completed(run, events, run.Model!, turns: 1),
        };
        var unstarted = new Scripted(ClaudeCode) { Script = (run, _, _) => Task.FromResult(AgentEndings.NotStarted(ClaudeCode, AgentNotStartedBecause.ConfigurationWrong, "it could not start", run.Model, run.Mask)) };

        var passed = await new AgentRunner([failing, unstarted], _harness.FileSystem, Elevation.User, TimeProvider.System).RunAsync(
            Step([Entry("claude-fable-5-1", "anthropic", "claude-api"), Entry("claude-opus-5-5", "anthropic", ClaudeCode, key: null), Entry("claude-sonnet-5-5", "anthropic", "claude-api")]) with
            {
                Retries = 0,
                BackoffSeconds = 0,
                Isolation = under,
            },
            new Collecting(),
            Token);

        Assert.Equal((AgentRunStatus.Completed, "claude-sonnet-5-5"), (passed.Status, failing.Given!.Model));
        Assert.Equal(new DssHarness.Core.Agents.Isolation.AgentIsolationRecord("required") { None = StartsNone }, passed.Isolation);
    }

    /// <summary>
    /// The stored conversation an attempt goes on with is handed to the entry that began it - its own client and
    /// provider, on a client the engine hands conversations to - and to no other entry, nor a client that renders its
    /// conversations.
    /// </summary>
    [Fact]
    public async Task TheStoredConversationAnAttemptGoesOnWith_IsHandedToTheEntryThatBeganIt()
    {
        var handed = new AgentSessionRef("api", "anthropic", "11111111-1111-1111-1111-111111111111");
        var stores = new Scripted("api")
        {
            Capabilities = new AgentClientCapabilities(
                Streaming: true, Thinking: true, WritableWhileWorking: true, AgentConversationHandling.Handed, SchemaEnforcedOutput: false,
                AgentToolsOwner.Harness, AgentToolsOwner.Harness, ReportsCost: false, ["low", "high"], ProviderType: "none", ToldModelBy: "the test"),
            Script = (run, events, _) => Completed(run, events, run.Model!, turns: 1),
        };
        var renders = new Scripted("claude") { Script = (run, events, _) => Completed(run, events, run.Model!, turns: 1) };
        var runner = new AgentRunner([stores, renders], _harness.FileSystem, Elevation.User, TimeProvider.System);
        var step = Step([Entry("claude-fable-5-1", "anthropic", "api"), Entry("claude-opus-5-5", "anthropic", "claude")]) with { Conversation = handed };

        _ = await runner.RunAsync(step, events: null, Token);

        Assert.Same(handed, stores.Given!.Conversation);
        Assert.Null(renders.Given);
    }

    /// <summary>
    /// A step that goes on with a stored conversation carries its map, its pack and the changes of the codebase together:
    /// the launch handed the conversation is told the changes alone, and one the walk moves to another provider begins a
    /// conversation of its own, given the map and the pack - never a delta against a conversation it never had. The step is
    /// told what each launch's first message held, as it was written.
    /// </summary>
    [Fact]
    public async Task ALaunchTheWalkMovesToAnotherProvider_IsGivenTheMapAndThePack_NeverTheChanges()
    {
        var handed = new AgentSessionRef("api", "anthropic", "11111111-1111-1111-1111-111111111111");
        var firsts = new List<string>();
        var api = new Scripted("api")
        {
            Capabilities = new AgentClientCapabilities(
                Streaming: true, Thinking: true, WritableWhileWorking: true, AgentConversationHandling.Handed, SchemaEnforcedOutput: false,
                AgentToolsOwner.Harness, AgentToolsOwner.Harness, ReportsCost: false, ["low", "high"], ProviderType: "none", ToldModelBy: "the test"),
            Script = (run, events, _) =>
            {
                firsts.Add(AgentPromptParts.FirstMessage(run, newConversation: run.Conversation is null));
                return run.Provider == "anthropic" ? Refused(run, events, null, turns: 1) : Completed(run, events, run.Model!, turns: 1);
            },
        };
        var given = new List<AgentCodebaseGiven>();
        var runner = new AgentRunner([api], _harness.FileSystem, Elevation.User, TimeProvider.System);
        var step = Step([Entry("claude-fable-5-1", "anthropic", "api"), Entry("glm-5.3", "zai", "api", key: null)]) with
        {
            Conversation = handed,
            Map = "the run's map",
            Codebase = "the step's pack",
            CodebaseChanges = "what changed since",
            CodebaseGiven = given.Add,
        };

        var result = await runner.RunAsync(step, events: null, Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal([new AgentCodebaseGiven(Map: false, Codebase: false, Changes: true), new AgentCodebaseGiven(Map: true, Codebase: true, Changes: false)], given);
        Assert.Equal("what changed since", AgentPromptParts.PartOf(firsts[0], AgentPromptParts.CodebaseChangesTag));
        Assert.Null(AgentPromptParts.PartOf(firsts[0], AgentPromptParts.CodebaseTag));
        Assert.Equal(("the run's map", "the step's pack", (string?)null), (AgentPromptParts.PartOf(firsts[1], AgentPromptParts.MapTag), AgentPromptParts.PartOf(firsts[1], AgentPromptParts.CodebaseTag), AgentPromptParts.PartOf(firsts[1], AgentPromptParts.CodebaseChangesTag)));
    }

    /// <summary>
    /// A launch the walk begins anew after another - a move to another provider - is told where the work stood as the launch
    /// before it kept it last, masked, in a part of its first message, or after the compaction's record it begins from; the
    /// run's first launch is told none, nor is one after a launch whose keeping was refused.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task ALaunchAfterAnother_IsToldWhereTheWorkStoodAsThatOneKeptIt(bool kept, bool compacted)
    {
        var runs = new List<AgentRun>();
        var api = new Scripted("api")
        {
            Script = async (run, events, _) =>
            {
                runs.Add(run);

                if (run.Provider != "anthropic")
                {
                    return await Completed(run, events, run.Model!, turns: 1);
                }

                await events.EmitAsync(new TurnStarted(1));
                await events.EmitAsync(new AssistantMessage(string.Empty, [new AgentToolCall("k-1", "keep_standing")]));
                await events.EmitAsync(new ToolCallFinished("k-1", kept, TimeSpan.Zero, """{"done":"the parser","left":"the printer","next":"print one line"}""", kept ? "kept" : "refused"));
                return await Refused(run, events, null, turns: 1);
            },
        };
        var runner = new AgentRunner([api], _harness.FileSystem, Elevation.User, TimeProvider.System);
        var step = Step([Entry("claude-fable-5-1", "anthropic", "api"), Entry("glm-5.3", "zai", "api", key: null)]) with
        {
            RunContext = "the run",
            KeepsStanding = true,
            Compaction = compacted ? new AgentCompacted("the record", 1, 1, 10, 10) : null,
        };

        Assert.Equal(AgentRunStatus.Completed, (await runner.RunAsync(step, events: null, Token)).Status);

        const string Stood = "An earlier conversation began this work and ended before it was done. Where the work stood, as its agent kept it at iteration 1:";
        var told = string.Join(Environment.NewLine, Stood, "- Done: the parser", "- Left: the printer", "- Next: print one line");

        Assert.Equal([true, true], runs.Select(run => run.KeepsStanding));
        Assert.Equal([null, kept && !compacted ? told : null], runs.Select(run => run.StandingBefore));
        Assert.Equal(compacted ? ["the record", $"the record{Environment.NewLine}{Environment.NewLine}{told}"] : [null, null], runs.Select(run => run.Compaction));

        if (kept && !compacted)
        {
            var first = AgentPromptParts.FirstMessage(runs[1], newConversation: true);
            Assert.Equal(told, AgentPromptParts.PartOf(first, AgentPromptParts.StandingTag));
            Assert.Equal(runs[1].UserPrompt, AgentPromptParts.TaskOf(first));
            Assert.Null(AgentPromptParts.PartOf(AgentPromptParts.FirstMessage(runs[1], newConversation: false), AgentPromptParts.StandingTag));
        }
    }

    /// <summary>
    /// The order the slot gives - one model, two keys of its provider, each an entry of its own - is walked inside the
    /// client: a key the provider refuses moves the run to the same model's next key in the one conversation, the request
    /// sent again - never the refused key asked again, and never a move past the model.
    /// </summary>
    [Fact]
    public async Task AKeyRefused_MovesToTheSameModelsNextKey_InTheOrderTheSlotGives()
    {
        _chat.Fail(new ChatFailure(ChatFailureKind.KeyRefused, "invalid x-api-key")).Answer(FakeChat.Said("done"));

        var (result, seen) = await WalkedAsync();

        Assert.Equal((AgentRunStatus.Completed, "done"), (result.Status, result.FinalText));
        Assert.Equal(["sk-first", "sk-second"], _chat.Requests.Select(request => request.Key!.Value));
        Assert.Equal(["ANTHROPIC_KEY"], result.KeysRefused);
        Assert.Equal(["ANTHROPIC_KEY"], _refusedKeys.Told);

        var moved = Assert.Single(seen.OfType<FallbackStarted>());

        Assert.Equal(
            (FakeChat.Model, FakeChat.Model, "ANTHROPIC_KEY", "ANTHROPIC_SECOND", AgentFallback.SentAgain),
            (moved.FromModel, moved.ToModel, moved.FromKey, moved.ToKey, moved.How));
        Assert.Empty(seen.OfType<WaitingToRetry>());
    }

    /// <summary>
    /// An account at its limit on the slot's first key moves the run to the same model's next key inside the client first,
    /// in the one conversation, the request sent again - as the limit's rule says, never past it to another model, and
    /// never a launch of its own.
    /// </summary>
    [Fact]
    public async Task AnAccountAtItsLimit_MovesToTheSameModelsNextKey_InTheOrderTheSlotGives()
    {
        _chat.Fail(new ChatFailure(ChatFailureKind.AccountLimit, "credit balance too low", BalanceSpent: true)).Answer(FakeChat.Said("done"));

        var (result, seen) = await WalkedAsync();

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal(["sk-first", "sk-second"], _chat.Requests.Select(request => request.Key!.Value));

        var moved = Assert.Single(seen.OfType<FallbackStarted>());

        Assert.Equal(("ANTHROPIC_KEY", "ANTHROPIC_SECOND", AgentFallback.SentAgain), (moved.FromKey, moved.ToKey, moved.How));
    }

    /// <summary>
    /// The entry a move reaches is asked with tries of its own: the tries the entry it left spent are that entry's, so a
    /// passing failure of the next one is waited and asked again, not taken for the account at its limit.
    /// </summary>
    [Fact]
    public async Task TheEntryAMoveReaches_IsAskedWithTriesOfItsOwn()
    {
        for (var each = 0; each <= 2; each++)
        {
            _chat.Fail(new ChatFailure(ChatFailureKind.RateLimited, "slow down"));
        }

        _chat.Fail(new ChatFailure(ChatFailureKind.RateLimited, "slow down")).Answer(FakeChat.Said("done"));

        var result = await Ran(Run() with { Credential = Keys("WORK_KEY", "SPARE_KEY") }, Terms(maxRetries: 2));

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal(["sk-1", "sk-1", "sk-1", "sk-2", "sk-2"], _chat.Requests.Select(request => request.Key!.Value));
    }

    /// <summary>
    /// The loop's own walk ends at the first entry of another provider or client: the step's order is walked in its order,
    /// so an entry of the same provider and client after one of another is the runner's to reach, never the loop's.
    /// </summary>
    [Fact]
    public async Task TheLoopsWalk_EndsAtTheFirstEntryOfAnotherProviderOrClient()
    {
        _chat.Answer(FakeChat.Said("no", stop: ChatStop.Declined)).Answer(FakeChat.Said("done", model: "claude-opus-4-8"));

        var result = await Ran(Run() with { Fallback = [Entry("glm-5.3", "zai", "glm"), Entry("claude-opus-4-8", "anthropic")] });

        Assert.Equal(AgentRunStatus.Refused, result.Status);
        Assert.Equal([FakeChat.Model], _chat.Requests.Select(request => request.Model));
        Assert.Empty(_events.All.OfType<FallbackStarted>());
    }

    /// <summary>
    /// A move to a model the step gives no level goes on at the model's own default: its requests name no level from then
    /// on - neither the level the conversation began at nor the last model's - and a notice says so, never a message the
    /// conversation was not sent.
    /// </summary>
    [Fact]
    public async Task AMoveToAModelOfItsOwnDefaultEffort_SendsNoLevel_AndSaysSo()
    {
        _chat.Answer(FakeChat.Said("no", stop: ChatStop.Declined)).Answer(FakeChat.Said("done", model: "claude-opus-4-8"));

        var result = await Ran(Run() with { Effort = "low", Fallback = [Entry("claude-opus-4-8", "anthropic", effort: null)] });

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal(("low", null, null), (_chat.Requests[0].Effort, _chat.Requests[1].Effort, _chat.Requests[1].FirstEffort));
        Assert.Equal(_chat.Requests[0].Messages, _chat.Requests[1].Messages);
        Assert.DoesNotContain(_events.All.OfType<MessageSent>(), sent => sent.Which == AgentMessageKind.Effort);
        Assert.Contains(_events.All.OfType<Notice>(), notice => notice.Text == "The step goes on at its model's own default effort: its requests name no level from now on.");

        // The Claude API's body names no level at all: the model's own default is what no level asks for.
        var body = System.Text.Json.Nodes.JsonNode.Parse(DssHarness.Core.Agents.ClaudeApi.ClaudeApiRequest.Body(_chat.Requests[1], DssHarness.Core.Agents.ClaudeApi.ClaudeApiSettings.Of(null)))!;

        Assert.Null(body["output_config"]);
    }

    /// <summary>
    /// A move to a model's own default after a level was told in the conversation sends the level no more: the requests
    /// that follow carry none top-level - never the level the conversation began at - and the change is said, for no
    /// message of the conversation tells it.
    /// </summary>
    [Fact]
    public async Task AMoveToTheDefaultAfterALevelWasTold_SendsNoLevelFromThen()
    {
        _chat
            .Answer(FakeChat.Said("no", stop: ChatStop.Declined))
            .Answer(FakeChat.Said("no", stop: ChatStop.Declined, model: "claude-opus-4-8"))
            .Answer(FakeChat.Said("done", model: "claude-fable-5-1"));

        var result = await Ran(Run() with
        {
            Effort = "low",
            Fallback = [Entry("claude-opus-4-8", "anthropic", effort: "high"), Entry("claude-fable-5-1", "anthropic", effort: null)],
        });

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal(("high", "low"), (_chat.Requests[1].Effort, _chat.Requests[1].FirstEffort));
        Assert.Equal((null, string.Empty), (_chat.Requests[2].Effort, _chat.Requests[2].FirstEffort));
        Assert.Equal(["The step goes on at effort 'high'."], _events.All.OfType<MessageSent>().Where(sent => sent.Which == AgentMessageKind.Effort).Select(sent => sent.Text));
        Assert.Contains(_events.All.OfType<Notice>(), notice => notice.Text == "The step goes on at its model's own default effort: its requests name no level from now on.");

        var body = System.Text.Json.Nodes.JsonNode.Parse(DssHarness.Core.Agents.ClaudeApi.ClaudeApiRequest.Body(_chat.Requests[2], DssHarness.Core.Agents.ClaudeApi.ClaudeApiSettings.Of(null)))!;

        Assert.Null(body["output_config"]);
    }

    /// <summary>
    /// After a move inside the client, a failed agent is tried again where the step stood - the entry its client moved
    /// to - never the entry it began on, whose key the move left behind.
    /// </summary>
    [Fact]
    public async Task AFailedAgentAfterAMoveInsideItsClient_IsTriedAgainWhereItStood()
    {
        var given = new List<AgentRun>();
        var client = new Scripted("one")
        {
            Script = async (run, events, _) =>
            {
                given.Add(run);

                if (given.Count == 1)
                {
                    await events.EmitAsync(new FallbackStarted(run.Model!, "anthropic", "one", run.Model!, "anthropic", "one", "limit", AgentFallback.SentAgain, 1, false, false, "WORK_KEY", "SPARE_KEY"));
                    return new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: "it broke");
                }

                return new AgentRunResult(AgentRunStatus.Completed, FinalText: "done", Model: run.Model);
            },
        };
        var runner = new AgentRunner([client], _harness.FileSystem, Elevation.User, new JumpingClock());

        var result = await runner.RunAsync(
            Step([Entry("claude-fable-5-1", "anthropic", "one", credential: Keys("WORK_KEY")), Entry("claude-fable-5-1", "anthropic", "one", key: "SPARE_KEY", credential: Keys("SPARE_KEY"))]) with { Retries = 1, BackoffSeconds = 1 },
            events: null,
            Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal([["WORK_KEY", "SPARE_KEY"], ["SPARE_KEY"]], given.Select(run => run.Credential!.Keys.Select(key => key.Name).ToArray()));
    }

    /// <summary>
    /// An entry a move reaches that cannot be started is passed over, said so, as one the machine cannot use is: the step
    /// has done work by then, so it goes on to the entry after it, and the move that brought it there is said again to
    /// the one that takes over.
    /// </summary>
    [Fact]
    public async Task AnEntryAMoveReachesThatCannotStart_IsPassedOver()
    {
        var first = new Scripted("one") { Script = (run, events, _) => Refused(run, events, "cyber", turns: 2) };
        var unserved = new Scripted("two") { Script = (run, _, _) => Task.FromResult(AgentEndings.NotStarted("two", AgentNotStartedBecause.ConfigurationWrong, "the account is not served 'claude-opus-5-5'", run.Model, run.Mask)) };
        var third = new Scripted("glm") { Script = (run, events, _) => Completed(run, events, "glm-5.3", turns: 1) };
        var runner = new AgentRunner([first, unserved, third], _harness.FileSystem, Elevation.User, TimeProvider.System);
        var seen = new Collecting();

        var result = await runner.RunAsync(
            Step([Entry("claude-fable-5-1", "anthropic", "one", key: null), Entry("claude-opus-5-5", "anthropic", "two", key: null), Entry("glm-5.3", "zai", "glm", key: null)]),
            seen,
            Token);

        Assert.Equal((AgentRunStatus.Completed, 3), (result.Status, result.Turns));
        Assert.Equal(
            ("claude-opus-5-5", "client 'two' was not started: the account is not served 'claude-opus-5-5'"),
            (Assert.Single(seen.Seen.OfType<FallbackPassedOver>()).Model, seen.Seen.OfType<FallbackPassedOver>().Single().Why));
        Assert.Equal(
            [("claude-fable-5-1", "claude-opus-5-5", "declined (cyber)"), ("claude-fable-5-1", "glm-5.3", "declined (cyber)")],
            seen.Seen.OfType<FallbackStarted>().Select(moved => (moved.FromModel, moved.ToModel, moved.Why)));
    }

    /// <summary>
    /// Each request of the loop goes through the lane of its provider and key, its input counted as it enters: a lane
    /// whose minute of requests is spent holds the next request until the minute passes, said as the request waits.
    /// </summary>
    [Fact]
    public async Task EachRequest_GoesThroughItsLane_SaidWhereItWaits()
    {
        var (gates, waits) = Gates();
        _chat.Fail(new ChatFailure(ChatFailureKind.Transient, "overloaded")).Answer(FakeChat.Said("done"));

        var result = await Ran(Run() with { Gates = gates, Entries = LaneEntries(new AgentClientConfig { RequestsPerMinute = 1 }) });

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal([TimeSpan.FromMinutes(1)], waits);
        Assert.Contains(_events.All.OfType<WaitingToRetry>(), wait => wait.Cause == $"the request waits for {ClientGate.RequestsSpent}" && wait.Delay == TimeSpan.FromMinutes(1));
    }

    /// <summary>
    /// The runner hands its gate to a client that paces its own requests and holds it in no lane of its own: the loop's
    /// request enters the lane of its provider and key, the lane's cool-down said as the request's wait - never the run's.
    /// </summary>
    [Fact]
    public async Task TheRunnersGate_IsHandedToTheLoop_WhichEntersItForEachRequest()
    {
        var (gates, waits) = Gates();
        gates.LaneOf("anthropic", DssHarness.Core.Agents.ClaudeApi.ClaudeApiClient.ClientName, null, new AgentKey("ANTHROPIC_KEY", "sk-first")).RateLimited(TimeSpan.FromSeconds(5));
        _chat.Answer(FakeChat.Said("done"));

        var (result, seen) = await WalkedAsync(gates);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal([TimeSpan.FromSeconds(5)], waits);
        Assert.Equal([$"the request waits for {ClientGate.CoolDown}"], seen.OfType<WaitingToRetry>().Select(wait => wait.Cause));
    }

    /// <summary>
    /// A 429 a request meets sets its lane's cool-down from the wait the provider named, holding every request of the lane
    /// until it lifts - the loop's own next request among them.
    /// </summary>
    [Fact]
    public async Task A429_SetsItsLanesCoolDown()
    {
        var (gates, waits) = Gates();
        _chat.Fail(new ChatFailure(ChatFailureKind.RateLimited, "slow down", RetryAfter: TimeSpan.FromSeconds(5))).Answer(FakeChat.Said("done"));

        var result = await Ran(Run() with { Gates = gates, Entries = LaneEntries(null) });

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal([TimeSpan.FromSeconds(5)], waits);
    }

    /// <summary>
    /// A lane held by a cool-down longer than the client's longest wait is the account at its limit, as a 429 naming that
    /// wait is: the run moves to the same model's next key, whose lane is free, and never sends the held one's request.
    /// </summary>
    [Fact]
    public async Task ALaneHeldPastTheLongestWait_IsTheAccountAtItsLimit()
    {
        var (gates, waits) = Gates();
        gates.LaneOf("anthropic", "claude-api", null, new AgentKey("WORK_KEY", "sk-1")).RateLimited(TimeSpan.FromHours(1));
        _chat.Answer(FakeChat.Said("done"));

        var result = await Ran(Run() with { Gates = gates, Entries = LaneEntries(null), Credential = Keys("WORK_KEY", "SPARE_KEY") });

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal(["sk-2"], _chat.Requests.Select(request => request.Key!.Value));
        Assert.Empty(waits);
        Assert.Equal(("WORK_KEY", "SPARE_KEY"), (Assert.Single(_events.All.OfType<FallbackStarted>()).FromKey, _events.All.OfType<FallbackStarted>().Single().ToKey));
    }

    /// <summary>
    /// A record lost while a failed agent waits to be tried again stops the wait as it stops a client: the run is not one
    /// to go on with, so it ends at once, failed and naming the record, and the agent is never asked again.
    /// </summary>
    [Fact]
    public async Task ARecordLostWhileARetryWaits_EndsTheWait()
    {
        var asked = 0;
        var failing = new Scripted("one")
        {
            Script = (run, _, _) =>
            {
                asked++;
                return Task.FromResult(new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: "it broke"));
            },
        };

        // The record takes the run's first line and refuses the second: the wait's own.
        var runner = new AgentRunner([failing], new AppendsFailFrom(_harness.FileSystem, 2), Elevation.User, TimeProvider.System);

        var result = await runner.RunAsync(Step([Entry("claude-fable-5-1", "anthropic", "one")]) with { Retries = 1, BackoffSeconds = 900 }, events: null, Token)
            .WaitAsync(TestBound.Hang, Token);

        Assert.Equal(AgentRunStatus.Failed, result.Status);
        Assert.StartsWith("The step's stored stream '", result.Error, StringComparison.Ordinal);
        Assert.EndsWith($"' could not be written, so the run was stopped: {AppendsFailFrom.Why}.", result.Error, StringComparison.Ordinal);
        Assert.Equal(1, asked);
    }

    /// <summary>The real file system, whose appends to a file opened for appending fail from the one numbered <paramref name="failing"/> on.</summary>
    private sealed class AppendsFailFrom(IFileSystem inner, int failing) : PassThroughFileSystem(inner)
    {
        /// <summary>What the disk says once it fails.</summary>
        public const string Why = "the disk went away";

        public override IAppendFile OpenForAppend(string path) => new Appending(base.OpenForAppend(path), failing);

        private sealed class Appending(IAppendFile file, int failing) : IAppendFile
        {
            private int _appended;

            public long Length => file.Length;

            public void ReadExactlyAt(long position, Span<byte> buffer) => file.ReadExactlyAt(position, buffer);

            public void TruncateTo(long length) => file.TruncateTo(length);

            public void AppendFlushed(ReadOnlySpan<byte> bytes)
            {
                if (++_appended >= failing)
                {
                    throw new IOException(Why);
                }

                file.AppendFlushed(bytes);
            }

            public void Dispose() => file.Dispose();
        }
    }

    /// <summary>The gates the loop's requests go through, each wait recorded and passing at once on its own clock.</summary>
    private static (ClientGates Gates, List<TimeSpan> Waits) Gates()
    {
        var clock = new ManualClock();
        var waits = new List<TimeSpan>();

        return (new ClientGates(clock, (wait, _) =>
        {
            waits.Add(wait);
            clock.Advance(wait);
            return Task.CompletedTask;
        }), waits);
    }

    /// <summary>The loop's provider's entries with the client's entry <paramref name="client"/>, whose buckets pace the lane.</summary>
    private static AgentEntries LaneEntries(AgentClientConfig? client)
        => new(
            new AgentProviderConfig { Name = "anthropic", Type = "anthropic", Currency = "USD" },
            new AgentModelConfig { Code = FakeChat.Model, MaxOutputTokens = 64000, ContextTokens = 200000, PriceInputMiss = 5, PriceInputHit = 1, PriceOutput = 25 },
            client);

    /// <summary>
    /// Works a step whose order <see cref="AgentStepOrder.Of"/> built from a slot holding two keys of one provider -
    /// its one model's two entries - through the runner, on a client that is the loop over the fake provider.
    /// </summary>
    private async Task<(AgentRunResult Result, IReadOnlyList<AgentEvent> Seen)> WalkedAsync(ClientGates? gates = null)
    {
        var (providers, layout, keys, temp) = AgentStepOrderTests.Ready(["ANTHROPIC_KEY=sk-first", "ANTHROPIC_SECOND=sk-second"]);
        using var owned = temp;
        var order = AgentStepOrder.Of(providers, AgentResolution.Of(providers, "best", null, null, null, null, null)!, layout, keys, toolConfigDirectory: null);

        Assert.Equal([("ANTHROPIC_KEY", true), ("ANTHROPIC_SECOND", true)], order.Select(entry => (entry.Key!, entry.Usable)));

        var work = WorkDirectory(_temp);
        Directory.CreateDirectory(work);
        var runner = new AgentRunner([new LoopClient(Loop(), _chat)], _harness.FileSystem, Elevation.User, TimeProvider.System, gates);
        var seen = new Collecting();
        var result = await runner.RunAsync(Step(order) with { RefusedKeys = _refusedKeys, Ground = PolicyGrounds.Of(work, [work], [work], [], [], [], null) }, seen, Token);

        return (result, seen.Seen);
    }

    /// <summary>The keys a walked run told its sink were refused.</summary>
    private readonly RefusedKeySink _refusedKeys = new();

    private sealed class RefusedKeySink : IAgentRefusedKeySink
    {
        public List<string> Told { get; } = [];

        public void Refused(string key) => Told.Add(key);
    }

    /// <summary>Works a step of <paramref name="order"/> through the runner, on the loop over the fake provider and <paramref name="other"/>.</summary>
    private async Task<(AgentRunResult Result, IReadOnlyList<AgentEvent> Seen)> WalkedPastAsync(IReadOnlyList<AgentRunEntry> order, int retries, IAgentClient other, ClientGates? gates = null)
    {
        var work = WorkDirectory(_temp);
        Directory.CreateDirectory(work);
        var runner = new AgentRunner([new LoopClient(Loop(), _chat), other], _harness.FileSystem, Elevation.User, new JumpingClock(), gates);
        var seen = new Collecting();
        var result = await runner.RunAsync(Step(order) with { Retries = retries, BackoffSeconds = 1, Ground = PolicyGrounds.Of(work, [work], [work], [], [], [], null) }, seen, Token);

        return (result, seen.Seen);
    }

    /// <summary>The claude-api client as the loop over the fake provider: what the runner hands it is what the loop runs.</summary>
    private sealed class LoopClient(ToolLoop loop, FakeChat chat) : IAgentClient
    {
        public string Name => DssHarness.Core.Agents.ClaudeApi.ClaudeApiClient.ClientName;

        public AgentClientCapabilities Capabilities => DssHarness.Core.Agents.ClaudeApi.ClaudeApiClient.Descriptor;

        public Task<AgentRunResult> RunAsync(AgentRun run, IAgentEventSink events, CancellationToken cancellationToken)
            => loop.RunAsync(run, events, chat, ToolLoopTerms.Of(Name, run.Entries!), cancellationToken);
    }

    /// <summary>A sink that collects what it is given.</summary>
    private sealed class Collecting : IAgentEventSink
    {
        public List<AgentEvent> Seen { get; } = [];

        public ValueTask EmitAsync(AgentEvent @event)
        {
            Seen.Add(@event);
            return ValueTask.CompletedTask;
        }
    }
}
