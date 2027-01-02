using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Loop;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.Waiting;
using DssHarness.Core.Web;

namespace DssHarness.Tests;

/// <summary>
/// The loop the two API clients share, driven by a fake provider: each turn's calls decided and run by the harness's own
/// tools - a denial obeyed, nothing run undecided - the conversation stored whole and sent back as it was, the two ways a
/// turn is cut off, the provider's pause, the retries and their waits, the step's bounds, the handoff turn and a message
/// to an agent at work.
/// </summary>
public sealed class ToolLoopTests : IDisposable
{
    private const string Asked = "the task";

    private readonly TempDirectory _temp = new();
    private readonly HarnessFactory _harness = new();
    private readonly RecordedEvents _events = new();
    private readonly List<IDisposable> _opened = [];
    private readonly List<TimeSpan> _waits = [];
    private readonly FakeChat _chat = new();
    private readonly string _worktree;
    private readonly string _main;
    private readonly string _step;
    private readonly string _sessions;

    public ToolLoopTests()
    {
        // By their real paths, so a temporary root reached through a link (macOS's /var) says nothing of the links here.
        string Real(string name) => _harness.FileSystem.ResolveLinks(Directory.CreateDirectory(_temp.Combine(name)).FullName);

        _worktree = Real("worktree");
        _main = Real("main");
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
    /// The calls a turn makes run as the policy lets them, and one it denies is refused with its rule's sentence, which the
    /// agent reads beside the other's answer in the request that follows; the denial is recorded as every denial is.
    /// </summary>
    [Fact]
    public async Task TheCallsThePolicyLets_Run_ADenialIsObeyed_AndTheAgentReadsBoth()
    {
        Write("a.txt", "alpha");
        Write(Path.Combine("secrets", "key.txt"), "s3cret");
        _chat.Answer(FakeChat.Calling(View("c1", "a.txt"), View("c2", "secrets/key.txt"))).Answer(FakeChat.Said("done"));

        var result = await Ran(Run(restrictions: [new AgentRestriction("Read(secrets/**)", AgentPolicySource.Config)]));

        Assert.Equal((AgentRunStatus.Completed, "done", 2, 2, 1), (result.Status, result.FinalText, result.Turns, result.ToolCalls, result.Denials));

        var second = _chat.Requests[1].Messages;
        var (read, denied) = (Answer(second, "c1"), Answer(second, "c2"));
        Assert.True(read.Ok);
        Assert.Contains("alpha", read.Text, StringComparison.Ordinal);
        Assert.False(denied.Ok);
        Assert.Contains("Read(secrets/**)", denied.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("s3cret", string.Concat(second), StringComparison.Ordinal);

        Assert.Single(File.ReadAllLines(Path.Combine(_step, AgentCallRecords.DenialsFileName)));
        Assert.Single(_events.All.OfType<PermissionDenied>());
        Assert.Equal(["c1", "c2"], _events.All.OfType<ToolCallFinished>().Select(finished => finished.Id).Order(StringComparer.Ordinal));
        Assert.Equal(
            [("c1", AgentTools.ViewFile, AgentToolRunner.Harness), ("c2", AgentTools.ViewFile, AgentToolRunner.Harness)],
            _events.All.OfType<ToolCallStarted>().Select(started => (started.Id, started.Tool, started.Runner)));
        Assert.All(
            _events.All.OfType<ToolCallFinished>(),
            finished => Assert.True(_events.All.ToList().FindIndex(@event => @event is ToolCallStarted started && started.Id == finished.Id) < _events.All.ToList().IndexOf(finished)));
    }

    /// <summary>A run given no policy to decide its calls by is never started, and the provider is asked nothing.</summary>
    [Fact]
    public async Task ARunGivenNoPolicy_NeverStarts_AndAsksTheProviderNothing()
    {
        var result = await Ran(Run(ground: false));

        Assert.Equal((AgentRunStatus.NotStarted, AgentNotStartedBecause.ConfigurationWrong), (result.Status, result.NotStartedBecause));
        Assert.Equal("client 'claude-api' was not started: the step was given no policy to decide its calls by, and no call runs undecided", result.Error);
        Assert.Empty(_chat.Requests);
        Assert.False(Directory.Exists(_sessions));
    }

    /// <summary>A call the policy cannot decide runs nothing: what kept it from being decided is its answer, and its file is never written.</summary>
    [Fact]
    public async Task ACallThePolicyCannotDecide_RunsNothing()
    {
        _chat.Answer(FakeChat.Calling(FakeChat.Call("c1", AgentTools.CreateFile, ("path", "faulty.txt"), ("content", "x")))).Answer(FakeChat.Said("ok"));

        var result = await Ran(Run(), loop: Loop(new FaultsOnResolve(_harness.FileSystem, "faulty.txt")));

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        var answer = Answer(_chat.Requests[1].Messages, "c1");
        Assert.False(answer.Ok);
        Assert.Contains("cannot be looked at", answer.Text, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_worktree, "faulty.txt")));
        Assert.Equal(0, result.FilesWritten);
    }

    /// <summary>
    /// A run whose write's graph sync meets a place the walk could not see past raises it, and tells what it did and used
    /// until then - its turn, its call, its file, its tokens - before the raise goes on, for it answers no result. Red where
    /// the loop raises saying nothing (ToolLoop.RunAsync).
    /// </summary>
    [Fact]
    public async Task ARunThatRaises_TellsWhatItDidAndUsedUntilThen()
    {
        _chat.Answer(FakeChat.Calling(FakeChat.Call("c1", AgentTools.CreateFile, ("path", "made.txt"), ("content", "x"))));
        var place = new DssHarness.Core.FileSystem.UntoldPathException(Path.Combine(_worktree, "made.txt"), _worktree, "is a directory this process may not look in");
        AgentRunResult? told = null;
        using var behind = await AgentToolRuntimeTests.MetAsync(place);

        var raised = await Assert.ThrowsAsync<DssHarness.Core.FileSystem.UntoldPathException>(
            () => Ran(Run() with { Graph = new AgentGraphSupport(null, Behind: behind), Raised = ended => told = ended }));

        Assert.Same(place, raised);
        Assert.Equal((1, 1, 1, FakeChat.Used()), (told!.Turns, told.ToolCalls, told.FilesWritten, told.Usage!.Total));
    }

    /// <summary>
    /// The conversation is stored as it was sent and received, one line for each point where the history is whole - a
    /// turn that called tools with their answers - and a step that goes on in it sends it back byte for byte, with what it
    /// began with, never what the step composes now, which a notice says.
    /// </summary>
    [Fact]
    public async Task TheConversation_IsStoredAsItWasSent_AndAStepThatGoesOnSendsItBack()
    {
        Write("a.txt", "alpha");
        _chat.Answer(FakeChat.Calling(View("c1", "a.txt"))).Answer(FakeChat.Said("first"));

        var first = await Ran(Run());

        var lines = File.ReadAllLines(Path.Combine(_sessions, first.Session!, StoredConversation.ConversationFileName));
        Assert.Equal(2, lines.Length);
        Assert.Equal(["user", "assistant", "tool"], Roles(lines[0]));
        Assert.Equal(["assistant"], Roles(lines[1]));

        _chat.Answer(FakeChat.Said("second"));
        var goneOn = Run(userPrompt: "the next task", conversation: new AgentSessionRef("claude-api", "anthropic", first.Session!)) with { SystemPrompt = "another system" };

        var second = await Ran(goneOn);

        Assert.Equal((AgentRunStatus.Completed, first.Session), (second.Status, second.Session));

        var sent = _chat.Requests[2];
        Assert.Equal("system", sent.System);
        Assert.Equal([.. _chat.Requests[1].Messages, FakeChat.Said("first").Message, FakeChat.User("the next task")], sent.Messages);
        Assert.Contains(_events.All.OfType<Notice>(), notice => notice.Text.Contains("goes on with the system prompt it began with", StringComparison.Ordinal));
        Assert.True(_events.All.OfType<SessionStarted>().Last().HandedConversation);
        Assert.Equal(3, File.ReadAllLines(Path.Combine(_sessions, first.Session!, StoredConversation.ConversationFileName)).Length);
    }

    /// <summary>
    /// Every request sends the conversation whole - the one asked again after a failure, and a later step's that goes on
    /// in it, among them, each holding the last one's messages first - and carries the context of the model asked, for a
    /// provider that keeps its own count of the conversation to send none past it.
    /// </summary>
    [Fact]
    public async Task EveryRequest_SendsTheConversationWhole_WithTheContextOfTheModelAsked()
    {
        Write("a.txt", "alpha");
        _chat.Answer(FakeChat.Calling(View("c1", "a.txt")))
            .Reply(new ChatPart.Failed(new ChatFailure(ChatFailureKind.Transient, "overloaded")))
            .Answer(FakeChat.Calling(View("c2", "a.txt")))
            .Answer(FakeChat.Said("first"));

        var first = await Ran(Run());

        _chat.Answer(FakeChat.Said("second"));

        var second = await Ran(Run(userPrompt: "the next task", conversation: new AgentSessionRef("claude-api", "anthropic", first.Session!)));

        Assert.Equal((AgentRunStatus.Completed, AgentRunStatus.Completed), (first.Status, second.Status));
        Assert.All(_chat.Requests, request => Assert.Equal(200000, request.ContextTokens));
        Assert.Equal(_chat.Requests[1].Messages, _chat.Requests[2].Messages);

        for (var at = 1; at < _chat.Requests.Count; at++)
        {
            Assert.Equal(_chat.Requests[at - 1].Messages, _chat.Requests[at].Messages.Take(_chat.Requests[at - 1].Messages.Count));
        }
    }

    /// <summary>
    /// An answer cut off at its length and calling no tool is stored and nudged on, twice at most, and the answer is every
    /// piece of it; a third cut ends the run truncated.
    /// </summary>
    [Fact]
    public async Task AnAnswerCutOff_IsNudgedOnTwice_ThenTheRunIsTruncated()
    {
        _chat.Answer(FakeChat.CutOff("one ")).Answer(FakeChat.CutOff("two ")).Answer(FakeChat.Said("three"));

        var done = await Ran(Run());

        Assert.Equal((AgentRunStatus.Completed, "one two three", 3), (done.Status, done.FinalText, done.Turns));
        Assert.Equal([FakeChat.User(Asked), FakeChat.CutOff("one ").Message, FakeChat.User(ToolLoop.ContinueNudge)], _chat.Requests[1].Messages);
        Assert.Equal(2, _events.All.OfType<MessageSent>().Count(sent => sent.Which == AgentMessageKind.Continue));

        var chat = new FakeChat();
        chat.Answer(FakeChat.CutOff("one")).Answer(FakeChat.CutOff("two")).Answer(FakeChat.CutOff("three"));

        var cut = await Ran(Run(), chat: chat);

        Assert.Equal(AgentRunStatus.Truncated, cut.Status);
        Assert.Equal("the answer was cut off at its length 3 times in a row, at 16000 tokens", cut.Error);
    }

    /// <summary>
    /// A turn cut off while it called a tool never runs its calls and is never stored: it is thrown away and asked again
    /// with room to grow - a quarter of the model's most, then half, then all - and cut at the most it ends the run truncated.
    /// </summary>
    [Fact]
    public async Task ATurnCutOffWhileItCalledATool_IsThrownAway_AndAskedAgainWithRoomToGrow()
    {
        var calling = FakeChat.CutOff(string.Empty, FakeChat.Call("c1", AgentTools.CreateFile, ("path", "made.txt"), ("content", "x")));
        _chat.Answer(calling).Answer(calling).Answer(calling);

        var result = await Ran(Run());

        Assert.Equal(AgentRunStatus.Truncated, result.Status);
        Assert.Equal("the answer was cut off at 64000 tokens while it called a tool, the most a reply of 'claude-opus-5-5' holds", result.Error);
        Assert.Equal([16000L, 32000L, 64000L], _chat.Requests.Select(request => request.MaxOutputTokens));
        Assert.All(_chat.Requests, request => Assert.Equal([FakeChat.User(Asked)], request.Messages));
        Assert.Equal(3, _events.All.OfType<TurnRestarted>().Count());
        Assert.Equal((1, new AgentUsage(300, 30, 0, 0, 0, 0), "max_tokens"), (Assert.Single(_events.All.OfType<TurnFinished>()).Turn, _events.All.OfType<TurnFinished>().Single().Usage, _events.All.OfType<TurnFinished>().Single().StopReason));
        Assert.Empty(_events.All.OfType<ToolCallFinished>());
        Assert.False(File.Exists(Path.Combine(_worktree, "made.txt")));
        Assert.Equal(1, result.Turns);
        Assert.Empty(File.ReadAllLines(Path.Combine(_sessions, result.Session!, StoredConversation.ConversationFileName)));
    }

    /// <summary>Room a turn grew to is kept for the rest of the run: the next request asks for as much.</summary>
    [Fact]
    public async Task RoomATurnGrewTo_IsKeptForTheRestOfTheRun()
    {
        Write("a.txt", "alpha");
        _chat.Answer(FakeChat.CutOff(string.Empty, View("c1", "a.txt"))).Answer(FakeChat.Calling(View("c1", "a.txt"))).Answer(FakeChat.Said("done"));

        var result = await Ran(Run());

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal([16000L, 32000L, 32000L], _chat.Requests.Select(request => request.MaxOutputTokens));
    }

    /// <summary>
    /// A turn the provider paused is stored as it is and sent again with nothing added, as the same turn - no turn of the
    /// step's bound - each pause told before the request that goes on from it.
    /// </summary>
    [Fact]
    public async Task APausedTurn_IsSentAgainWithNothingAdded_AsTheSameTurn()
    {
        Write("a.txt", "alpha");
        var paused = FakeChat.Said("a", stop: ChatStop.Paused);
        _chat.Answer(paused).Answer(FakeChat.Said("b"));

        var result = await Ran(Run(limits: Limits(maxTurns: 1)), loop: Loop(clock: new ManualClock()));

        Assert.Equal((AgentRunStatus.Completed, "ab", 1), (result.Status, result.FinalText, result.Turns));
        Assert.Equal([FakeChat.User(Asked), paused.Message], _chat.Requests[1].Messages);
        Assert.Equal(new AgentUsage(200, 20, 0, 0, 0, 0), Assert.Single(_events.All.OfType<TurnFinished>()).Usage);
        Assert.Equal(["a", "b"], _events.All.OfType<AssistantMessage>().Select(message => message.Text));
        Assert.Equal(["user", "assistant", "assistant"], Roles(Assert.Single(File.ReadAllLines(Path.Combine(_sessions, result.Session!, StoredConversation.ConversationFileName)))));
        Assert.Equal($"waits for {ToolLoop.PausedTurn}: {ToolLoop.PausedAgain}; tries again now", Assert.Single(_events.All.OfType<Notice>()).Text);

        // Once stored, a paused turn is in the history: it is sent once, never again beside it.
        var stored = new FakeChat();
        stored.Answer(paused).Answer(FakeChat.Calling(View("c1", "a.txt"))).Answer(FakeChat.Said("b"));

        Assert.Equal(AgentRunStatus.Completed, (await Ran(Run(), chat: stored)).Status);
        Assert.Single(stored.Requests[2].Messages, message => message == paused.Message);
    }

    /// <summary>
    /// A provider that pauses a turn eleven times in a row is waited on for as long as it pauses - no count of pauses
    /// ends the turn - each pause told with how long the turn has waited, and the answer is every piece of it. Red where
    /// ten pauses in a row fail the run (MostPausesInARow).
    /// </summary>
    [Fact]
    public async Task ElevenPausesInARow_KeepWaiting_Told()
    {
        var clock = new ManualClock();
        var paused = FakeChat.Said("a", stop: ChatStop.Paused);

        for (var each = 0; each < 11; each++)
        {
            _chat.Answer(paused);
        }

        _chat.Answer(FakeChat.Said("b"));

        var result = await Ran(Run(), loop: Loop(clock: clock));
        var told = _events.All.OfType<Notice>().Select(notice => notice.Text).ToList();

        Assert.Equal((AgentRunStatus.Completed, $"{new string('a', 11)}b", 1), (result.Status, result.FinalText, result.Turns));
        Assert.Equal(12, _chat.Requests.Count);
        Assert.Equal([FakeChat.User(Asked), .. Enumerable.Repeat(paused.Message, 11)], _chat.Requests[^1].Messages);
        Assert.Equal(11, told.Count);
        Assert.All(told, line => Assert.Equal($"waits for {ToolLoop.PausedTurn}: {ToolLoop.PausedAgain}; tries again now", line));
    }

    /// <summary>
    /// The pauses a turn waits through end at the step's own bounds, never at a count: a step's budget the paused
    /// answers spent ends the run at it, said as the budget, before another request is sent.
    /// </summary>
    [Fact]
    public async Task APausedTurnThatSpentTheBudget_EndsAtTheBudget()
    {
        var paused = FakeChat.Said("a", stop: ChatStop.Paused);

        for (var each = 0; each < 5; each++)
        {
            _chat.Answer(paused);
        }

        var result = await Ran(Run(limits: Limits(budget: 0.002m)));

        Assert.Equal((AgentRunStatus.BudgetSpent, "the step spent 0.00225 of its 0.002 USD budget"), (result.Status, result.Error));
        Assert.Equal(3, _chat.Requests.Count);
    }

    /// <summary>
    /// A request the service fails is asked again after a wait that doubles from two seconds - or the one the provider
    /// names - each wait said; a failure part way throws the partial turn away and asks the same history again.
    /// </summary>
    [Fact]
    public async Task AFailedRequest_IsAskedAgain_AfterAWaitThatDoubles()
    {
        _chat.Fail(new ChatFailure(ChatFailureKind.Transient, "overloaded"))
            .Fail(new ChatFailure(ChatFailureKind.Transient, "cut"), written: "half")
            .Fail(new ChatFailure(ChatFailureKind.RateLimited, "slow down", RetryAfter: TimeSpan.FromSeconds(7)))
            .Answer(FakeChat.Said("ok"));

        // A clock of the test's own, which stands: the machine's may be set back between two looks at it.
        var clock = new TimerClock();

        var result = await Ran(Run(), loop: Loop(clock: clock));

        Assert.Equal((AgentRunStatus.Completed, 3, 1), (result.Status, result.Retries, result.Turns));
        Assert.Equal([TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(7)], _waits);
        Assert.Equal(_waits, _events.All.OfType<WaitingToRetry>().Select(waiting => waiting.Delay));
        Assert.All(_events.All.OfType<WaitingToRetry>(), waiting => Assert.Equal(clock.GetUtcNow() + waiting.Delay, waiting.Until));
        Assert.Equal([(1, 3), (2, 3), (3, 3)], _events.All.OfType<WaitingToRetry>().Select(waiting => (waiting.Attempt, waiting.Of)));
        Assert.Equal("the answer failed part way: cut", Assert.Single(_events.All.OfType<TurnRestarted>()).Why);
        Assert.All(_chat.Requests, request => Assert.Equal([FakeChat.User(Asked)], request.Messages));
    }

    /// <summary>
    /// A service failing past the client's tries ends the run failed, saying so; a rate limit past them, or naming a wait past
    /// the longest, is the account at its limit; every other failure ends the run at once, never asked again.
    /// </summary>
    [Theory]
    [InlineData("transient", "Failed", 3)]
    [InlineData("limited", "RateLimited", 3)]
    [InlineData("longWait", "RateLimited", 1)]
    [InlineData("account", "RateLimited", 1)]
    [InlineData("key", "Failed", 1)]
    [InlineData("declined", "Refused", 1)]
    [InlineData("context", "ContextExhausted", 1)]
    [InlineData("unserved", "NotStarted", 1)]
    [InlineData("fatal", "Failed", 1)]
    public async Task AFailure_EndsTheRunAsItsKindSays(string kind, string status, int requests)
    {
        var failure = kind switch
        {
            "transient" => new ChatFailure(ChatFailureKind.Transient, "down"),
            "limited" => new ChatFailure(ChatFailureKind.RateLimited, "slow down", Lifts: Lifts),
            "longWait" => new ChatFailure(ChatFailureKind.RateLimited, "slow down", RetryAfter: TimeSpan.FromMinutes(10)),
            "account" => new ChatFailure(ChatFailureKind.AccountLimit, "the balance is spent", Lifts: Lifts, BalanceSpent: true),
            "key" => new ChatFailure(ChatFailureKind.KeyRefused, "invalid x-api-key"),
            "declined" => new ChatFailure(ChatFailureKind.Declined, "sensitive", Category: "cyber"),
            "context" => new ChatFailure(ChatFailureKind.ContextFull, "prompt is too long"),
            "unserved" => new ChatFailure(ChatFailureKind.Unserved, "the model is not given this organization"),
            _ => new ChatFailure(ChatFailureKind.Fatal, "the plan does not cover the call"),
        };

        for (var each = 0; each < requests; each++)
        {
            _chat.Fail(failure);
        }

        var result = await Ran(Run(), Terms(maxRetries: 2));

        Assert.Equal(Enum.Parse<AgentRunStatus>(status), result.Status);
        Assert.Equal(requests, _chat.Requests.Count);
        Assert.Equal(kind == "key" ? new[] { "WORK_KEY" } : [], result.KeysRefused);
        Assert.Equal(kind == "declined" ? "cyber" : null, result.DeclinedFor);
        Assert.Equal("sk-1", _chat.Requests[0].Key!.Value);

        switch (kind)
        {
            case "transient":
                Assert.Equal("the provider's service failed past its 2 tries: down", result.Error);
                break;
            case "longWait":
                Assert.Empty(_waits);
                Assert.NotNull(result.Limit!.Lifts);
                break;
            case "limited":
                // A rate limit is the model's on the key; a limit at once is the key's whole.
                Assert.Equal(new AgentAccountLimit(false, Lifts, "WORK_KEY", FakeChat.Model), result.Limit);
                Assert.StartsWith($"the provider reported the account at its limit for '{FakeChat.Model}' on WORK_KEY, an allowance used up until ", result.Error);
                break;
            case "account":
                Assert.Equal(new AgentAccountLimit(true, Lifts, "WORK_KEY"), result.Limit);
                Assert.StartsWith("the provider reported the account at its limit on WORK_KEY, its balance or included usage spent until ", result.Error);
                break;
            case "unserved":
                Assert.Equal((AgentNotStartedBecause.ConfigurationWrong, "client 'claude-api' was not started: the model is not given this organization"), (result.NotStartedBecause, result.Error));
                break;
        }
    }

    /// <summary>A model the provider will not serve the account, met after the run had an answer, fails the step: the run began.</summary>
    [Fact]
    public async Task AModelUnservedAfterAnAnswer_FailsTheStep()
    {
        Write("a.txt", "alpha");
        _chat.Answer(FakeChat.Calling(View("c1", "a.txt"))).Fail(new ChatFailure(ChatFailureKind.Unserved, "the model is not given this organization"));

        var result = await Ran(Run());

        Assert.Equal((AgentRunStatus.Failed, null, "the model is not given this organization"), (result.Status, result.NotStartedBecause, result.Error));
    }

    /// <summary>
    /// A model the provider will not serve, met after it began an answer with the model asked - one cut part way and
    /// asked again - fails the step: the provider served the model, so the run began.
    /// </summary>
    [Fact]
    public async Task AModelUnservedAfterAnAnswerBegan_FailsTheStep()
    {
        _chat.Fail(new ChatFailure(ChatFailureKind.Transient, "the stream broke"), written: "half")
            .Fail(new ChatFailure(ChatFailureKind.Unserved, "the model is not given this organization"));

        var result = await Ran(Run(), Terms(maxRetries: 2));

        Assert.Equal((AgentRunStatus.Failed, null, "the model is not given this organization", 2), (result.Status, result.NotStartedBecause, result.Error, _chat.Requests.Count));
    }

    /// <summary>
    /// The run tells its sink the conversation began once, as the provider begins its first answer with the model asked -
    /// after the session and the first message, before anything the answer wrote - and never where the provider does not
    /// serve the model before any answer, the run never started though its session began.
    /// </summary>
    [Fact]
    public async Task TheConversation_IsBegunAsItsFirstAnswerBegins_NeverByAModelUnservedBeforeAnyAnswer()
    {
        Write("a.txt", "alpha");
        _chat.Answer(FakeChat.Calling(View("c1", "a.txt"))).Answer(FakeChat.Said("done"));
        var begun = new Begun();

        var answered = await Ran(Run(), sink: begun);

        Assert.Equal(AgentRunStatus.Completed, answered.Status);
        var at = Assert.Single(begun.At);
        Assert.Equal(["SessionStarted", "MessageSent", "TurnStarted"], begun.Events.Take(at).Select(one => one.GetType().Name));
        Assert.Equal(
            ["ToolCallStarted", "UsageReported", "AssistantMessage", "TurnFinished", "ToolCallFinished", "TurnStarted", "TextDelta", "UsageReported", "AssistantMessage", "TurnFinished"],
            begun.Events.Skip(at).Select(one => one.GetType().Name));

        var unserved = new FakeChat();
        unserved.Fail(new ChatFailure(ChatFailureKind.Unserved, "the model is not given this organization"));
        var refused = new Begun();

        var never = await Ran(Run(), chat: unserved, sink: refused);

        Assert.Equal(AgentRunStatus.NotStarted, never.Status);
        Assert.Single(refused.Events.OfType<SessionStarted>());
        Assert.Empty(refused.At);
    }

    /// <summary>
    /// A request of a step with a model after its own asks that a decline leave it a credit, and the decline's credit
    /// is sent back with the same request on that model; a step with no model after its own asks none, and neither does
    /// one whose every later entry cannot be used here.
    /// </summary>
    [Fact]
    public async Task ADeclinedTurnsCredit_IsSentBackOnTheStepSNextModel()
    {
        var credit = new AgentFallbackCredit("tok-1", PrefillClaim: true);
        _chat.Answer(FakeChat.Said(string.Empty, stop: ChatStop.Declined, category: "cyber") with { Credit = credit }).Answer(FakeChat.Said("done", model: "claude-opus-4-8"));

        var result = await Ran(Run() with { Fallback = [Entry("claude-opus-4-8", "anthropic")] });

        Assert.Equal((AgentRunStatus.Completed, "done"), (result.Status, result.FinalText));
        Assert.True(_chat.Requests[0].Credit);
        Assert.Equal(("tok-1", "claude-opus-4-8"), (_chat.Requests[1].CreditToken!.Token, _chat.Requests[1].Model));

        var alone = new FakeChat().Answer(FakeChat.Said("no", stop: ChatStop.Declined));
        var unused = new FakeChat().Answer(FakeChat.Said("no", stop: ChatStop.Declined));

        Assert.Null((await Ran(Run(), chat: alone)).Credit);
        Assert.False(Assert.Single(alone.Requests).Credit);

        await Ran(Run() with { Fallback = [Entry("claude-opus-4-8", "anthropic", usable: false)] }, chat: unused);
        Assert.False(Assert.Single(unused.Requests).Credit);
    }

    /// <summary>A request whose answer goes silent past the step's bound on silence is asked again, and still silent past the tries ends the run stalled.</summary>
    [Fact]
    public async Task ARequestSilentPastItsBound_IsAskedAgain_ThenTheRunIsStalled()
    {
        var clock = new TimerClock();
        _chat.Hang(whenHanging: () => clock.Advance(TimeSpan.FromSeconds(1))).Hang(whenHanging: () => clock.Advance(TimeSpan.FromSeconds(1)));

        var result = await Ran(Run(limits: Limits(stallSeconds: 1)), Terms(maxRetries: 1), loop: Loop(clock: clock));

        Assert.Equal(AgentRunStatus.Stalled, result.Status);
        Assert.Equal("the provider's answer went silent past its 1 tries: nothing of the answer came for 1 s", result.Error);
        Assert.Equal(2, _chat.Requests.Count);
    }

    /// <summary>A step past its time ends timed out, the request under way abandoned.</summary>
    [Fact]
    public async Task AStepPastItsTime_EndsTimedOut()
    {
        var clock = new TimerClock();
        _chat.Hang("half", () => clock.Advance(TimeSpan.FromMilliseconds(300)));

        var result = await Ran(Run(limits: Limits(maxDuration: TimeSpan.FromMilliseconds(300))), loop: Loop(clock: clock));

        Assert.Equal(AgentRunStatus.TimedOut, result.Status);
        Assert.Equal(ToolLoop.PastItsTime, Assert.Single(_events.All.OfType<TurnRestarted>()).Why);
        Assert.Equal((1, "the run ended TimedOut"), (Assert.Single(_events.All.OfType<TurnFinished>()).Turn, _events.All.OfType<TurnFinished>().Single().StopReason));
    }

    /// <summary>The turn bound ends the run before a turn past it is asked: the calls of the last turn it allows still run.</summary>
    [Fact]
    public async Task TheTurnBound_EndsTheRunBeforeATurnPastIt()
    {
        Write("a.txt", "alpha");
        _chat.Answer(FakeChat.Calling(View("c1", "a.txt"))).Answer(FakeChat.Calling(View("c2", "a.txt")));

        var result = await Ran(Run(limits: Limits(maxTurns: 2)));

        Assert.Equal((AgentRunStatus.MaxTurns, 2, 2), (result.Status, result.Turns, result.ToolCalls));
        Assert.Equal(2, _chat.Requests.Count);
        Assert.Equal("the step took the 2 turns it may", result.Error);
    }

    /// <summary>
    /// A turn whose request spends the step's budget runs none of its calls: each is answered as not run, the turn stored
    /// with those answers, and the run ends with its budget spent.
    /// </summary>
    [Fact]
    public async Task ATurnThatSpendsTheBudget_RunsNoneOfItsCalls()
    {
        _chat.Answer(FakeChat.Calling(FakeChat.Used(input: 1000), FakeChat.Call("c1", AgentTools.CreateFile, ("path", "made.txt"), ("content", "x"))));

        var result = await Ran(Run(limits: Limits(budget: 0.001m)));

        Assert.Equal(AgentRunStatus.BudgetSpent, result.Status);
        Assert.False(File.Exists(Path.Combine(_worktree, "made.txt")));

        var stored = File.ReadAllLines(Path.Combine(_sessions, result.Session!, StoredConversation.ConversationFileName));
        var answer = JsonNode.Parse(Assert.Single(stored))!.AsArray()[^1]!;
        Assert.Equal((false, AgentToolRuntime.NotRun(ToolLoop.BudgetSpent)), (answer["ok"]!.GetValue<bool>(), answer["content"]!.GetValue<string>()));
        Assert.Equal(0.00525m, result.Usage!.Cost!.Counted);
    }

    /// <summary>
    /// A request's cost at a price the configuration accepts that is past what the run's usage keeps a cost in - a decimal,
    /// the number its released records hold - is refused as the request is counted, code 12, in the words of a cost past the
    /// largest number a cost is counted in and naming the prices, never a defect of a conversion that overflows: two million
    /// output tokens at 5e28 per million, a price the configuration accepts, cost 1e29, which a decimal does not hold. Red
    /// where the cost is turned into a decimal as it is (AgentPrices.InDecimal in ToolLoop).
    /// </summary>
    [Fact]
    public async Task ARequestsCostPastWhatADecimalHolds_IsRefusedNamingItsPrices()
    {
        _chat.Answer(FakeChat.Said("ok", FakeChat.Used(input: 100, output: 2_000_000)));
        var terms = Terms() with { Model = new AgentModelConfig { Code = FakeChat.Model, MaxOutputTokens = 64000, ContextTokens = 200000, PriceInputMiss = 5, PriceInputHit = 1, PriceOutput = 5e28 } };

        var refused = await Assert.ThrowsAsync<HarnessException>(() => Ran(Run(), terms));

        Assert.Equal(
            (HarnessExit.ConfigInvalid, $"a request's cost is past the largest number a cost is counted in, at the prices of providers 'anthropic', model '{FakeChat.Model}': priceInputMiss, priceOutput; nothing of it was charged: give the model prices a cost can be counted at"),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// What a run spent, each request's cost within what its usage keeps a cost in, is refused where its sum passes that - a
    /// decimal's range - as the request that passes it is counted, code 12, in the words of a cost past the largest number a
    /// cost is counted in and naming the prices, never a defect of a sum that overflows: two requests of a million output tokens at 5e28 per million,
    /// a price the configuration accepts, cost 5e28 each, which a decimal holds, and 1e29 together, which it does not. Red
    /// where the run's cost is added as it is (AgentPrices.Plus in ToolLoop).
    /// </summary>
    [Fact]
    public async Task ARunsCostPastWhatADecimalHolds_IsRefusedAtTheRequestThatPassesIt()
    {
        var used = FakeChat.Used(input: 100, output: 1_000_000);
        _chat.Answer(FakeChat.Calling(used, FakeChat.Call("c1", AgentTools.CreateFile, ("path", "made.txt"), ("content", "x")))).Answer(FakeChat.Said("ok", used));
        var terms = Terms() with { Model = new AgentModelConfig { Code = FakeChat.Model, MaxOutputTokens = 64000, ContextTokens = 200000, PriceInputMiss = 5, PriceInputHit = 1, PriceOutput = 5e28 } };

        var refused = await Assert.ThrowsAsync<HarnessException>(() => Ran(Run(), terms));

        Assert.Equal(
            (HarnessExit.ConfigInvalid, $"what the run spent is past the largest number a cost is counted in, at the prices of providers 'anthropic', model '{FakeChat.Model}': priceInputMiss, priceOutput; nothing of it was charged: give the model prices a cost can be counted at"),
            (refused.ExitCode, refused.Message));
        Assert.Equal(2, _chat.Requests.Count);
    }

    /// <summary>Without a budget, a model missing a price runs: its cost is unknown and says the key to fill, never zero.</summary>
    [Fact]
    public async Task WithoutABudget_AMissingPrice_LeavesTheCostUnknown()
    {
        _chat.Answer(FakeChat.Said("ok", new AgentUsage(100, 10, 50, 0, 0, 0)));

        var result = await Ran(Run(), Terms(priceHit: null));

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Null(result.Usage!.Cost!.Counted);
        Assert.Equal("no price for 'claude-opus-5-5' (providers 'anthropic', model 'claude-opus-5-5': priceInputHit)", result.Usage.Cost.MissingPrice);
    }

    /// <summary>
    /// A tool call that waits for room on the disk takes none of the step's time and is no stall, however long it waits; the same time in a call that holds nothing ends the
    /// step. Red where the wait is counted.
    /// </summary>
    /// <param name="holds">Whether the call holds the run's time.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACallThatWaitsForTheDisk_TakesNoneOfTheStepsTime_AndIsNoStall(bool holds)
    {
        var clock = new ManualClock();
        var held = new HeldTime(clock);
        var run = Run(limits: new AgentLimits(MaxTurns: null, MaxBudgetUsd: null, MaxDuration: TimeSpan.FromHours(1), StallSeconds: 60) { Held = held }) with
        {
            Legs = new AgentLegs
            {
                TestTree = _ =>
                {
                    using var waits = holds ? held.Begin() : null;
                    clock.Advance(TimeSpan.FromHours(2));
                    return Task.FromResult(new AgentTestTreeAnswer(Ready: true, "commit abc", Why: null, WaitedSeconds: 7200));
                },
            },
        };
        _chat.Answer(FakeChat.Calling(FakeChat.Call("c1", AgentTools.RequestTestTree))).Answer(FakeChat.Said("done"));

        var result = await Ran(run, loop: Loop(clock: clock));

        Assert.Equal(holds ? AgentRunStatus.Completed : AgentRunStatus.TimedOut, result.Status);
    }

    /// <summary>The hard stop abandons the request under way and stores nothing of it: the conversation ends at its last whole turn.</summary>
    [Fact]
    public async Task TheHardStop_AbandonsTheRequest_AndStoresNothingOfIt()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        _chat.Hang("half", whenHanging: stop.Cancel);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Loop().RunAsync(Run(), _events, _chat, Terms(), stop.Token));

        var session = _events.All.OfType<SessionStarted>().Single().SessionId!;
        Assert.Empty(File.ReadAllLines(Path.Combine(_sessions, session, StoredConversation.ConversationFileName)));
    }

    /// <summary>
    /// A handoff asked while a request is under way abandons it, throws its partial turn away, and asks the agent for its
    /// handoff in one more message of the same conversation; the answer is the run's handoff.
    /// </summary>
    [Fact]
    public async Task AHandoffAskedWhileARequestIsUnderWay_AbandonsIt_AndAsksTheAgent()
    {
        var run = Run();
        _chat.Hang("half", whenHanging: () => run.Handoff.Ask()).Answer(FakeChat.Said("done: a; left: b"));

        var result = await Ran(run);

        Assert.Equal((AgentRunStatus.HandedOff, "done: a; left: b", 2), (result.Status, result.Handoff!.Answer, result.Turns));
        Assert.Equal(ToolLoop.Pausing, Assert.Single(_events.All.OfType<TurnRestarted>()).Why);
        Assert.Equal([(1, ToolLoop.Pausing), (2, "Done")], _events.All.OfType<TurnFinished>().Select(finished => (finished.Turn, finished.StopReason)));
        Assert.Equal([FakeChat.User(Asked), FakeChat.User(AgentHandoffSignal.Prompt)], _chat.Requests[1].Messages);
        Assert.True(Assert.Single(_events.All.OfType<HandoffAnswered>()).Answered);
        Assert.Single(_events.All.OfType<HandoffAsked>());
    }

    /// <summary>
    /// A handoff asked while a turn's calls run cuts them: a child in flight - a verb harness_read runs - is ended and
    /// answered as interrupted, a write queued behind it answered as not run - each counted and finished as every call is -
    /// the turn stored with those answers, and the handoff asked next.
    /// </summary>
    [Fact]
    public async Task AHandoffAskedWhileCallsRun_CutsThem_AndStoresTheTurnWhole()
    {
        var run = Run();
        _chat.Answer(FakeChat.Calling(FakeChat.Call("c1", AgentTools.HarnessRead, ("verb", "help")), Made("c2"))).Answer(FakeChat.Said("left it running"));

        var result = await Ran(run, loop: Loop(processes: new Blocking(() =>
        {
            run.Messages.Post("too late");
            run.Handoff.Ask();
        })));

        Assert.Equal((AgentRunStatus.HandedOff, "left it running", 2), (result.Status, result.Handoff!.Answer, result.ToolCalls));
        Assert.DoesNotContain(_chat.Requests.SelectMany(request => request.Messages), message => message.Contains("too late", StringComparison.Ordinal));
        Assert.Equal(["c1", "c2"], _events.All.OfType<ToolCallFinished>().Select(finished => finished.Id).Order(StringComparer.Ordinal));

        var stored = File.ReadAllLines(Path.Combine(_sessions, result.Session!, StoredConversation.ConversationFileName));
        Assert.Equal(2, stored.Length);
        var messages = JsonNode.Parse(stored[0])!.AsArray().Select(message => message!.ToJsonString()).ToList();
        Assert.Equal((false, AgentToolRuntime.Interrupted(ToolLoop.Pausing)), Answer(messages, "c1"));
        Assert.Equal((false, AgentToolRuntime.NotRun(ToolLoop.Pausing)), Answer(messages, "c2"));
        Assert.Equal(["user", "assistant"], Roles(stored[1]));
        Assert.False(File.Exists(Path.Combine(_worktree, "made.txt")));
    }

    /// <summary>
    /// The person's interrupt leaves the request under way where it stands and ends the run Cancelled with what it used:
    /// what the provider said the request used counted at the model's prices, the partial answer thrown away so the
    /// conversation holds nothing of it, and no request sent after it. A request whose provider had said nothing of what
    /// it used leaves the cost unknown, saying why - never nothing.
    /// </summary>
    [Fact]
    public async Task ThePersonsInterrupt_LeavesTheRequestUnderWay_CountsWhatItsProviderSaid_AndEndsCancelled()
    {
        var run = Run() with { Interrupt = new AgentTurnInterrupt() };
        _chat.Reply((_, cancellationToken) => SaidThenSilent(FakeChat.Used(input: 1000, output: 0), () => run.Interrupt!.Interrupt(), cancellationToken));

        // Bounded, so a cut the loop does not honour fails here rather than waiting on the silent request for good.
        var result = await Ran(run).WaitAsync(TestBound.Hang, Token);

        Assert.Equal((AgentRunStatus.Cancelled, AgentTurnInterrupt.Cut, 1), (result.Status, result.Error, result.Turns));
        Assert.Equal((FakeChat.Used(input: 1000, output: 0), new AgentCost(Counted: 0.005m)), (result.Usage!.Total, result.Usage.Cost));
        Assert.Equal(AgentTurnInterrupt.Cut, Assert.Single(_events.All.OfType<TurnRestarted>()).Why);
        Assert.Equal([(1, "the run ended Cancelled")], _events.All.OfType<TurnFinished>().Select(finished => (finished.Turn, finished.StopReason)));
        Assert.Single(_chat.Requests);
        Assert.Empty(File.ReadAllLines(Path.Combine(_sessions, result.Session!, StoredConversation.ConversationFileName)));

        var unsaid = Run() with { Interrupt = new AgentTurnInterrupt() };
        var silent = new FakeChat();
        silent.Hang("half", whenHanging: () => unsaid.Interrupt!.Interrupt());

        var unknown = await Ran(unsaid, chat: silent).WaitAsync(TestBound.Hang, Token);

        Assert.Equal((AgentRunStatus.Cancelled, AgentTurnInterrupt.Cut), (unknown.Status, unknown.Error));
        Assert.Equal(
            (AgentUsage.None, new AgentCost(MissingPrice: $"a request to '{FakeChat.Model}' on WORK_KEY was left before its provider said what it used")),
            (unknown.Usage!.Total, unknown.Usage.Cost));
        Assert.Equal(
            [null, $"a request to '{FakeChat.Model}' on WORK_KEY was left before its provider said what it used"],
            _events.All.OfType<UsageReported>().Select(told => told.Unsaid));
        Assert.Single(silent.Requests);

        // Begins, says what it used and a piece of its answer, then says nothing more - doing what then says once it has.
        static async IAsyncEnumerable<ChatPart> SaidThenSilent(AgentUsage usage, Action then, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            yield return new ChatPart.Began(FakeChat.Model);
            yield return new ChatPart.Used(usage);
            yield return new ChatPart.Text("half");
            then();
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }
    }

    /// <summary>
    /// The person's interrupt while a turn's calls run cuts them as a handoff does - a child in flight answered as
    /// interrupted, a write queued behind it as not run, each saying the turn was cut - the turn stored whole with those
    /// answers, and the run ends Cancelled with no request sent after it.
    /// </summary>
    [Fact]
    public async Task ThePersonsInterrupt_WhileCallsRun_CutsThem_StoresTheTurnWhole_AndEndsCancelled()
    {
        var run = Run() with { Interrupt = new AgentTurnInterrupt() };
        _chat.Answer(FakeChat.Calling(FakeChat.Call("c1", AgentTools.HarnessRead, ("verb", "help")), Made("c2")));

        var result = await Ran(run, loop: Loop(processes: new Blocking(() => run.Interrupt!.Interrupt()))).WaitAsync(TestBound.Hang, Token);

        Assert.Equal((AgentRunStatus.Cancelled, AgentTurnInterrupt.Cut, 2), (result.Status, result.Error, result.ToolCalls));
        Assert.Single(_chat.Requests);

        var stored = File.ReadAllLines(Path.Combine(_sessions, result.Session!, StoredConversation.ConversationFileName));
        var messages = JsonNode.Parse(Assert.Single(stored))!.AsArray().Select(message => message!.ToJsonString()).ToList();
        Assert.Equal((false, AgentToolRuntime.Interrupted(AgentTurnInterrupt.Cut)), Answer(messages, "c1"));
        Assert.Equal((false, AgentToolRuntime.NotRun(AgentTurnInterrupt.Cut)), Answer(messages, "c2"));
        Assert.False(File.Exists(Path.Combine(_worktree, "made.txt")));
    }

    /// <summary>
    /// The person's interrupt during the wait before a retry ends the run Cancelled with nothing more sent - the wait cut
    /// where it stands, or a wait that ended as the interrupt came seen before the next request: what the failed request
    /// said it used is counted, and the wait - no request under way - leaves no cost unknown.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ThePersonsInterrupt_InARetrysWait_SendsNothingMore_AndEndsCancelled(bool waitCut)
    {
        var run = Run() with { Interrupt = new AgentTurnInterrupt() };
        _chat.Reply(Using(1000, new ChatPart.Failed(new ChatFailure(ChatFailureKind.Transient, "overloaded")))).Answer(FakeChat.Said("never asked"));

        var result = await Ran(run, loop: Loop(wait: (_, cancellationToken) =>
        {
            run.Interrupt!.Interrupt();
            return waitCut ? Task.Delay(Timeout.Infinite, cancellationToken) : Task.CompletedTask;
        })).WaitAsync(TestBound.Hang, Token);

        Assert.Equal((AgentRunStatus.Cancelled, AgentTurnInterrupt.Cut), (result.Status, result.Error));
        Assert.Equal((FakeChat.Used(input: 1000, output: 0), new AgentCost(Counted: 0.005m)), (result.Usage!.Total, result.Usage.Cost));
        Assert.Single(_chat.Requests);
    }

    /// <summary>
    /// No tool runs in a handoff turn: each call is refused with the handoff's rule, recorded as every denial is, and the
    /// agent asked again - three answers at most, then the run hands off with none.
    /// </summary>
    [Fact]
    public async Task NoToolRunsInAHandoffTurn_AndThreeAnswersAtMost()
    {
        Write("a.txt", "alpha");
        var run = Run();
        run.Handoff.Ask();
        _chat.Answer(FakeChat.Calling(View("c1", "a.txt"))).Answer(FakeChat.Said("here it is"));

        var answered = await Ran(run);

        Assert.Equal((AgentRunStatus.HandedOff, "here it is"), (answered.Status, answered.Handoff!.Answer));
        var refused = Answer(_chat.Requests[1].Messages, "c1");
        Assert.Equal((false, AgentHandoffSignal.ToolRefusal), (refused.Ok, refused.Text));
        Assert.Contains(FakeChat.Calling(View("c1", "a.txt")).Message, _chat.Requests[1].Messages);
        Assert.Equal(AgentHandoffSignal.TurnRule, Assert.Single(_events.All.OfType<PermissionDenied>()).Rule);

        var chat = new FakeChat();
        var again = Run();
        again.Handoff.Ask();
        chat.Answer(FakeChat.Calling(View("c1", "a.txt"))).Answer(FakeChat.Calling(View("c2", "a.txt"))).Answer(FakeChat.Calling(View("c3", "a.txt")));

        var none = await Ran(again, chat: chat);

        Assert.Equal((AgentRunStatus.HandedOff, null, "the agent gave no handoff in 3 answers"), (none.Status, none.Handoff!.Answer, none.Handoff.WhyNone));
    }

    /// <summary>
    /// An agent whose conversation is nearly full is asked for a handoff with its last calls' answers, not one answer earlier:
    /// nothing is cut, the answer after the question may still run calls, each after it is refused, and the run ends on what it
    /// left. The turns are the run's own, told and counted like any. Red where it is asked an answer earlier or later, or the
    /// calls in hand are cut.
    /// </summary>
    [Fact]
    public async Task AConversationNearlyFull_IsHandedOffByItsAgent_WithTheCallsInHandFinished()
    {
        Write("a.txt", "alpha");
        var fill = new AgentContextFill();
        _chat.Answer(Calling(100, "c1")).Answer(Calling(200, "c2")).Answer(Calling(290, "c3")).Answer(Calling(310, "c4")).Answer(Calling(320, "c5")).Answer(Calling(330, "c6"))
            .Answer(FakeChat.Said("done: a; left: b", FakeChat.Used(340, 0)));

        var result = await Ran(Run() with { Fill = fill }, sink: new Measuring(_events, fill, fullAt: 310));

        Assert.Equal((AgentRunStatus.ContextHandedOff, "done: a; left: b", 7), (result.Status, result.Handoff!.Answer, result.Turns));
        Assert.StartsWith("the conversation held 310 of the 310 tokens its model's context holds, and about ", result.Error, StringComparison.Ordinal);
        Assert.Equal([false, false, false, false, true, false, false], _chat.Requests.Select(request => request.Messages[^1] == FakeChat.User(AgentHandoffSignal.FullPrompt)));
        Assert.True(Answer(_chat.Requests[4].Messages, "c4").Ok);
        Assert.True(Answer(_chat.Requests[5].Messages, "c5").Ok);
        Assert.Equal((false, AgentHandoffSignal.ToolRefusal), (Answer(_chat.Requests[6].Messages, "c6").Ok, Answer(_chat.Requests[6].Messages, "c6").Text));
        Assert.Equal(new HandoffAsked(result.Error!), Assert.Single(_events.All.OfType<HandoffAsked>()));
        Assert.Equal(new HandoffAnswered(true, null, "done: a; left: b"), Assert.Single(_events.All.OfType<HandoffAnswered>()));
    }

    /// <summary>
    /// One answer that opens two files, with room for one of them in the context: the one read first is given, the other held back with
    /// what gives it, the handoff asked with both, and nothing sent that passes the context. The conversation that goes on
    /// is told to make the view again, for its record says the file was never seen. Red where an answer of a call is sent unweighed.
    /// </summary>
    [Fact]
    public async Task AnAnswerTheConversationHasNoRoomFor_IsHeldBack()
    {
        Write("one.txt", new string('o', 6000));
        Write("two.txt", new string('t', 6000));
        var fill = new AgentContextFill();
        _chat.Answer(FakeChat.Calling(FakeChat.Used(990, 10), View("c1", "one.txt"), View("c2", "two.txt")))
            .Answer(FakeChat.Calling(FakeChat.Used(4000, 10), Edit("e1", "one.txt", "o"), Edit("e2", "two.txt", "t")))
            .Answer(FakeChat.Said("left: two.txt", FakeChat.Used(4100, 10)));
        var run = Run() with { Fill = fill };

        var result = await Ran(run, sink: new Measuring(_events, fill, fullAt: 0, context: 1000 + 16_000 + 5_000));

        Assert.Equal((AgentRunStatus.ContextHandedOff, "left: two.txt"), (result.Status, result.Handoff!.Answer));
        var sent = _chat.Requests[1].Messages;
        var held = Answer(sent, "c1").Text.StartsWith('[') ? "c1" : "c2";
        var given = Answer(sent, held == "c1" ? "c2" : "c1").Text;
        Assert.Contains(held == "c1" ? new string('t', 1000) : new string('o', 1000), given, StringComparison.Ordinal);
        Assert.Matches($"^\\[held back unseen: view_file did what it was asked, and its answer of 6,[0-9]{{3}} characters has no room left in this conversation: ask for it no more here\\. In the one you go on in, make the same call again\\]$", Answer(sent, held).Text);
        Assert.Equal(FakeChat.User(AgentHandoffSignal.FullPrompt), sent[^1]);

        // The round after the asking edits what it saw, and nothing it did not.
        var last = _chat.Requests[2].Messages;
        Assert.True(Answer(last, held == "c1" ? "e2" : "e1").Ok);
        Assert.Equal((false, AgentToolRuntime.NeverViewed), (Answer(last, held == "c1" ? "e1" : "e2").Ok, Answer(last, held == "c1" ? "e1" : "e2").Text));

        var kept = KeptResults.Of(_harness.FileSystem, run.StepDirectory);
        Assert.Contains(
            AgentCompaction.Reduce([new RunStarted(1), .. _events.All], new AgentCompactionBounds(), run.Ground!, kept).Record.Split('\n'),
            line => line.StartsWith($"  call {held} (view_file): ", StringComparison.Ordinal) && line.Contains("[held back unseen: ", StringComparison.Ordinal));
    }

    /// <summary>
    /// Two views of one file in one answer, both held back, show the agent nothing: an edit of it is refused. Red where the one
    /// stands for the other.
    /// </summary>
    [Fact]
    public async Task TwoViewsOfOneFile_HeldBack_ShowNothingOfIt()
    {
        Write("one.txt", string.Join('\n', Enumerable.Repeat(new string('o', 90), 120)));
        var fill = new AgentContextFill();
        ChatCall Part(string id, int from) => FakeChat.Call(id, AgentTools.ViewFile, ("path", "one.txt"), ("start_line", from), ("end_line", from + 59));
        _chat.Answer(FakeChat.Calling(FakeChat.Used(990, 10), Part("c1", 1), Part("c2", 61)))
            .Answer(FakeChat.Calling(FakeChat.Used(1700, 10), Edit("e1", "one.txt", "x")))
            .Answer(FakeChat.Said("left: one.txt", FakeChat.Used(1800, 10)));

        var result = await Ran(Run() with { Fill = fill }, sink: new Measuring(_events, fill, fullAt: 0, context: 1000 + 16_000 + 2_000));

        Assert.Equal(AgentRunStatus.ContextHandedOff, result.Status);
        Assert.All(new[] { "c1", "c2" }, id => Assert.StartsWith("[held back unseen: ", Answer(_chat.Requests[1].Messages, id).Text, StringComparison.Ordinal));
        Assert.Equal((false, AgentToolRuntime.NeverViewed), (Answer(_chat.Requests[2].Messages, "e1").Ok, Answer(_chat.Requests[2].Messages, "e1").Text));
    }

    /// <summary>
    /// A call's input is told with a secret masked however its model wrote it in JSON - escaped, or
    /// its plain letters by their numbers -, and as it was written where it holds none. Red where it is masked as text alone.
    /// </summary>
    /// <param name="input">The input, as the model wrote it.</param>
    /// <param name="told">What is told of it.</param>
    [Theory]
    [InlineData("""{"path":"bpa\"s\\s\n1.txt"}""", """{"path":"b***.txt"}""")]
    [InlineData("""{"path":"\u0070a\"s\\s\n1.txt"}""", """{"path":"***.txt"}""")]
    [InlineData("""{"path":"\u0070a\"s\\s\n1","path":"a.txt"}""", """{"path":"***","path":"a.txt"}""")]
    [InlineData("""{ "path":  "\u0061.txt" }""", """{ "path":  "\u0061.txt" }""")]
    public async Task ACallsInput_TellsNoSecret_HoweverItsModelWroteIt(string input, string told)
    {
        const string Secret = "pa\"s\\s\n1";
        var mask = new GrowingMask(new ActionValues(new EnvironmentVariables(), new EnvironmentVariables { ["KEY"] = Secret }));
        Write("a.txt", "alpha");
        _chat.Answer(FakeChat.Calling(FakeChat.Used(990, 10), new ChatCall("c1", AgentTools.ViewFile, input))).Answer(FakeChat.Said("done", FakeChat.Used(1000, 10)));

        _ = await Ran(Run() with { Mask = mask });

        Assert.Equal(told, Assert.Single(_events.All.OfType<ToolCallFinished>()).Input);
    }

    /// <summary>
    /// The agent's calls, which read an input anew, hold no secret its model wrote by its letters' numbers. Red where the input is masked as
    /// text alone: the secret then stands there in plain letters.
    /// </summary>
    [Fact]
    public async Task TheAgentsCalls_HoldNoSecretItsModelWroteByNumbers()
    {
        var mask = new GrowingMask(new ActionValues(new EnvironmentVariables(), new EnvironmentVariables { ["KEY"] = "hunter2secret" }));
        var kept = Directory.CreateDirectory(_temp.Combine("agent")).FullName;
        _chat.Answer(FakeChat.Calling(FakeChat.Used(990, 10), new ChatCall("c1", AgentTools.ViewFile, """{"path":"\u0068unter2secret.txt"}"""))).Answer(FakeChat.Said("done", FakeChat.Used(1000, 10)));

        _ = await Ran(Run() with { Mask = mask, Calls = new AgentCallLog(_harness.FileSystem, kept, "s1", TimeProvider.System) });

        Assert.DoesNotContain("hunter2secret", File.ReadAllText(Path.Combine(kept, AgentCallLog.FileName)), StringComparison.Ordinal);
        Assert.Equal("""{"path":"***.txt"}""", Assert.Single(AgentCallLog.Read(_harness.FileSystem, kept)).Asked);
    }

    /// <summary>
    /// An answer to a schema is the JSON its model wrote: told, and given as the run's text, with a secret masked that stands in it by its letters' numbers.
    /// Red where it is masked as text alone, for whoever reads the message again has the letters.
    /// </summary>
    [Fact]
    public async Task ASchemasAnswer_TellsNoSecretItsModelWroteByNumbers()
    {
        var mask = new GrowingMask(new ActionValues(new EnvironmentVariables(), new EnvironmentVariables { ["KEY"] = "hunter2secret" }));
        _chat.Answer(FakeChat.Said(Envelopes.Text("""{ "a": "hunter2secret" }""").Replace("hunter2secret", "\\u0068unter2secret", StringComparison.Ordinal)));

        var result = await Ran(Run(output: Schema) with { Mask = mask });

        Assert.Equal((AgentRunStatus.Completed, """{"a":"***"}"""), (result.Status, result.StructuredOutput));
        Assert.All(
            new[] { result.FinalText!, Assert.Single(_events.All.OfType<AssistantMessage>()).Text },
            text => Assert.Equal("***", JsonNode.Parse(text)!["output"]!["a"]!.GetValue<string>()));
    }

    /// <summary>
    /// An answer that is no view, held back, is kept whole, and <c>read_result</c> gives it by the call's id; asked for in the same
    /// conversation all the same, it is held back again, and no second copy is kept. Red where it is lost, or each asking keeps one.
    /// </summary>
    [Fact]
    public async Task AnAnswerThatIsNoView_HeldBack_IsKeptOnce()
    {
        Write("one.txt", string.Join('\n', Enumerable.Repeat(new string('o', 90), 60)));
        var fill = new AgentContextFill();
        _chat.Answer(FakeChat.Calling(FakeChat.Used(990, 10), FakeChat.Call("c1", AgentTools.SearchFiles, ("pattern", "ooo"))))
            .Answer(FakeChat.Calling(FakeChat.Used(1700, 10), FakeChat.Call("c2", AgentTools.ReadResult, ("id", "c1"))))
            .Answer(FakeChat.Said("left: the search", FakeChat.Used(1800, 10)));
        var run = Run() with { Fill = fill };

        var result = await Ran(run, sink: new Measuring(_events, fill, fullAt: 0, context: 1000 + 16_000 + 2_000));

        Assert.Equal((AgentRunStatus.ContextHandedOff, "left: the search"), (result.Status, result.Handoff!.Answer));
        Assert.EndsWith("ask for it no more here. In the one you go on in, read_result with id 'c1' gives it]", Answer(_chat.Requests[1].Messages, "c1").Text, StringComparison.Ordinal);
        Assert.EndsWith("ask for it no more here. In the one you go on in, make the same call again]", Answer(_chat.Requests[2].Messages, "c2").Text, StringComparison.Ordinal);

        var kept = KeptResults.Of(_harness.FileSystem, run.StepDirectory);
        Assert.Contains(new string('o', 90), (await kept.ReadAsync("c1", 1, Token))!.Text, StringComparison.Ordinal);
        Assert.Null(await kept.ReadAsync("c2", 1, Token));
    }

    /// <summary>
    /// A nearly full conversation whose last answer is the step's ends as it always did: nothing is asked, for nothing goes on.
    /// One full at its first answer that called is asked with that call's answer. Where the context fills before the handoff is given, the run
    /// ends <see cref="AgentRunStatus.ContextExhausted"/>, saying that none was. And a pause outranks it: the pause's own question
    /// is asked, and the run ends handed off by it.
    /// </summary>
    [Fact]
    public async Task ANearlyFullConversation_ThatEndsFillsOrIsPaused_EndsAsThatSays()
    {
        Write("a.txt", "alpha");
        AgentRun Measured() => Run() with { Fill = new AgentContextFill() };
        Task<AgentRunResult> Works(AgentRun run, FakeChat chat, RecordedEvents events, Action<AgentEvent>? told = null)
            => Ran(run, chat: chat, sink: new Measuring(events, run.Fill!, fullAt: 390, told));

        var chat = new FakeChat().Answer(Calling(100, "c1")).Answer(FakeChat.Said("the answer", FakeChat.Used(390, 0)));
        var events = new RecordedEvents();
        Assert.Equal((AgentRunStatus.Completed, "the answer"), (await Works(Measured(), chat, events)) is var ended ? (ended.Status, ended.FinalText) : default);
        Assert.Empty(events.All.OfType<HandoffAsked>());

        chat = new FakeChat().Answer(Calling(490, "c1")).Answer(FakeChat.Said("the answer", FakeChat.Used(495, 0)));
        Assert.Equal(AgentRunStatus.ContextHandedOff, (await Works(Measured(), chat, events)).Status);
        Assert.Single(events.All.OfType<HandoffAsked>());
        events = new RecordedEvents();

        chat = new FakeChat().Answer(Calling(100, "c1")).Answer(Calling(390, "c2")).Answer(FakeChat.Said(string.Empty, FakeChat.Used(500, 0), stop: ChatStop.ContextFull));
        Assert.Equal((AgentRunStatus.ContextExhausted, null), (await Works(Measured(), chat, events)) is var full ? (full.Status, full.Handoff) : default);
        Assert.Equal((1, false), (events.All.OfType<HandoffAsked>().Count(), Assert.Single(events.All.OfType<HandoffAnswered>()).Answered));

        chat = new FakeChat().Answer(Calling(100, "c1")).Answer(Calling(390, "c2")).Answer(Calling(395, "c3")).Answer(FakeChat.Said("paused here", FakeChat.Used(400, 0)));
        var pausing = Measured();
        var paused = await Works(pausing, chat, new RecordedEvents(), @event =>
        {
            if (@event is ToolCallFinished { Id: "c3" })
            {
                pausing.Handoff.Ask();
            }
        });
        Assert.Equal((AgentRunStatus.HandedOff, "paused here"), (paused.Status, paused.Handoff!.Answer));
        Assert.Equal(FakeChat.User(AgentHandoffSignal.Prompt), chat.Requests[^1].Messages[^1]);
    }

    /// <summary>
    /// A nearly full conversation is asked for a handoff only after an answer whose calls were answered: a final answer sent
    /// back to be mended, and one set aside for a message that waited, are gone on from as ever, and the step ends on the
    /// answer that follows. Red where the question goes out wherever a turn begins.
    /// </summary>
    /// <param name="how">Whether the answer is sent back for its <c>repair</c>, or set <c>aside</c>.</param>
    [Theory]
    [InlineData("repair")]
    [InlineData("aside")]
    public async Task ANearlyFullConversation_IsNotAskedAfterAnAnswerThatMadeNoCall(string how)
    {
        Write("a.txt", "alpha");
        var fill = new AgentContextFill();
        var output = how == "repair" ? new AgentOutput("result", """{ "type": "object", "additionalProperties": false, "required": ["a"], "properties": { "a": { "type": "string" } } }""") : null;
        var run = Run(output: output) with { Fill = fill };
        var final = how == "repair" ? Envelopes.Text("""{ "a": "x" }""") : "the answer, told";
        _ = _chat.Answer(Calling(100, "c1"));
        _ = how == "aside"
            ? _chat.Reply((_, _) => PostingThenAnswering(run, FakeChat.Said("my answer", FakeChat.Used(390, 0))))
            : _chat.Answer(FakeChat.Said("not json", FakeChat.Used(390, 0)));
        _ = _chat.Answer(FakeChat.Said(final, FakeChat.Used(400, 0)));

        var result = await Ran(run, sink: new Measuring(_events, fill, fullAt: 390));

        Assert.True(fill.NearlyFull);
        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal(how == "repair" ? """{"a":"x"}""" : "the answer, told", how == "repair" ? result.StructuredOutput : result.FinalText);
        Assert.Empty(_events.All.OfType<HandoffAsked>());
        Assert.Equal(3, _chat.Requests.Count);
    }

    /// <summary>
    /// The handoff of a nearly full conversation is waited for in three answers after the one that may still call, as a pause's
    /// is: one given in the last of them is taken, and where that one calls again the run ends there, with none, no request
    /// after it. Red where the run ends earlier or later.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ANearlyFullConversationsHandoff_IsWaitedForInThreeAnswers(bool late)
    {
        Write("a.txt", "alpha");
        var fill = new AgentContextFill();
        _chat.Answer(Calling(100, "c1")).Answer(Calling(390, "c2")).Answer(Calling(391, "c3")).Answer(Calling(392, "c4")).Answer(FakeChat.Said(" ", FakeChat.Used(393, 0)))
            .Answer(late ? FakeChat.Said("at last", FakeChat.Used(394, 0)) : Calling(394, "c6"));

        var result = await Ran(Run() with { Fill = fill }, sink: new Measuring(_events, fill, fullAt: 390));

        Assert.Equal(
            (AgentRunStatus.ContextHandedOff, late ? "at last" : null, late ? null : "the agent gave no handoff in 3 answers"),
            (result.Status, result.Handoff!.Answer, result.Handoff.WhyNone));
        Assert.Equal(6, _chat.Requests.Count);
        Assert.Equal((true, false), (Answer(_chat.Requests[3].Messages, "c3").Ok, Answer(_chat.Requests[4].Messages, "c4").Ok));
    }

    /// <summary>An answer that calls view_file, its request and it <paramref name="tokens"/> tokens in all.</summary>
    private static ChatTurn Calling(long tokens, string id) => FakeChat.Calling(FakeChat.Used(tokens - 10, 10), View(id, "a.txt"));

    /// <summary>A sink that measures the conversation of what it is told, as the runner does, against a context full once it holds <c>fullAt</c> tokens.</summary>
    private sealed class Measuring(RecordedEvents inner, AgentContextFill fill, long fullAt, Action<AgentEvent>? told = null, long? context = null) : IAgentEventSink
    {
        public async ValueTask EmitAsync(AgentEvent @event)
        {
            await inner.EmitAsync(@event);
            _ = fill.Read(@event, context ?? (@event is UsageReported used && used.Turn.AllTokens >= fullAt ? fullAt : 1_000_000));
            told?.Invoke(@event);
        }
    }

    /// <summary>A handoff not answered within its bound hands off with none, saying why.</summary>
    [Fact]
    public async Task AHandoffNotAnsweredWithinItsBound_HandsOffWithNone()
    {
        var clock = new TimerClock();
        var run = Run(limits: Limits(maxDuration: TimeSpan.FromMilliseconds(100))) with { Handoff = new AgentHandoffSignal(TimeSpan.FromMilliseconds(400)) };
        run.Handoff.Ask();
        _chat.Hang("half", () => clock.Advance(TimeSpan.FromMilliseconds(400)));

        var result = await Ran(run, loop: Loop(clock: clock));

        Assert.Equal((AgentRunStatus.HandedOff, "the bound passed before the agent answered"), (result.Status, result.Handoff!.WhyNone));
        Assert.Equal(AgentHandoffSignal.BoundPassed, Assert.Single(_events.All.OfType<TurnRestarted>()).Why);
        Assert.Equal(AgentHandoffSignal.BoundPassed, Assert.Single(_events.All.OfType<TurnFinished>()).StopReason);
        Assert.False(Assert.Single(_events.All.OfType<HandoffAnswered>()).Answered);
    }

    /// <summary>A handoff turn is counted against no bound of the step's: a step that took every turn it may still hands off.</summary>
    [Fact]
    public async Task AHandoffTurn_IsCountedAgainstNoBound()
    {
        Write("a.txt", "alpha");
        var run = Run(limits: Limits(maxTurns: 1, budget: 0.001m));
        _chat.Answer(FakeChat.Calling(View("c1", "a.txt"))).Answer(FakeChat.Said("handed"));

        var result = await Ran(run, sink: new Reacting(_events, @event => @event is ToolCallFinished, () => run.Handoff.Ask()));

        Assert.Equal((AgentRunStatus.HandedOff, "handed", 2), (result.Status, result.Handoff!.Answer, result.Turns));
    }

    /// <summary>
    /// A message the engine gives an agent at work lands after the results of the calls it is running, in the same request,
    /// and the earlier request stays a byte-for-byte prefix of the later one; no call is cut for it.
    /// </summary>
    [Fact]
    public async Task AMessageToAnAgentAtWork_LandsAfterTheResultsOfItsCalls()
    {
        Write("a.txt", "alpha");
        var run = Run();
        _chat.Answer(FakeChat.Calling(View("c1", "a.txt"))).Answer(FakeChat.Said("done"));

        var result = await Ran(run, sink: new Reacting(_events, @event => @event is AssistantMessage { Calls.Count: > 0 }, () => run.Messages.Post("the plan changed")));

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        var (first, second) = (_chat.Requests[0].Messages, _chat.Requests[1].Messages);
        Assert.Equal(first, second.Take(first.Count));
        Assert.Equal(FakeChat.User("the plan changed"), second[^1]);
        Assert.True(Answer(second, "c1").Ok);
        Assert.Equal("the plan changed", Assert.Single(_events.All.OfType<MessageSent>(), sent => sent.Which == AgentMessageKind.PlanUpdate).Text);
    }

    /// <summary>A note posted to an agent is kept in its stream as a note, under its id, for a crash to be judged by; the agent reads its words alone.</summary>
    [Fact]
    public async Task ANote_IsKeptInTheStreamUnderItsId_AndTheAgentReadsItsWordsAlone()
    {
        Write("a.txt", "alpha");
        var run = Run();
        _chat.Answer(FakeChat.Calling(View("c1", "a.txt"))).Answer(FakeChat.Said("done"));

        _ = await Ran(run, sink: new Reacting(_events, @event => @event is AssistantMessage { Calls.Count: > 0 }, () => run.Messages.Post("a hint", "n1", AgentMessageKind.Note)));

        Assert.Equal(FakeChat.User("a hint"), _chat.Requests[1].Messages[^1]);
        Assert.Equal(new MessageSent("a hint", AgentMessageKind.Note) { Id = "n1" }, Assert.Single(_events.All.OfType<MessageSent>(), sent => sent.Which == AgentMessageKind.Note));

        // Taken once the model answered the request that carried it, and not before.
        Assert.Equal(["sent", "answered", "taken"], _events.All.SkipWhile(@event => @event is not MessageSent { Id: "n1" }).Select(@event => @event switch { MessageSent => "sent", AssistantMessage => "answered", MessageTaken { Id: "n1" } => "taken", _ => null }).OfType<string>());
    }

    /// <summary>A message written while the agent's answer was is given after it, and the answer is not the step's: the step ends on the one that follows.</summary>
    [Fact]
    public async Task AMessageWrittenWhileTheAnswerWas_MakesTheStepEndOnTheAnswerThatFollows()
    {
        var run = Run();
        _chat.Reply((_, _) => PostingThenAnswering(run, FakeChat.Said("my answer"))).Answer(FakeChat.Said("the answer, told"));

        var result = await Ran(run);

        Assert.Equal((AgentRunStatus.Completed, "the answer, told"), (result.Status, result.FinalText));
        Assert.Equal([FakeChat.User(Asked), FakeChat.Said("my answer").Message, FakeChat.User("the plan changed")], _chat.Requests[1].Messages);
    }

    /// <summary>
    /// A message posted after the loop's last look at the run's messages - as the agent's answer is stored, before the run
    /// ends - is given after it, and the answer is not the step's: the run's messages end only where none waits, so the step
    /// ends on the answer that follows, and a message posted after that is refused, never taken by nobody. Red where the
    /// loop ends on the stored answer, the message left untaken (ToolLoop's end through AgentMessages.EndUnlessWaiting).
    /// </summary>
    [Fact]
    public async Task AMessagePostedAsTheAnswerIsStored_IsGivenAfterIt_AndTheStepEndsOnTheAnswerThatFollows()
    {
        var run = Run();
        var disk = new PostingAsItStores(_harness.FileSystem, "my answer", () => run.Messages.Post("the plan changed"));
        _chat.Answer(FakeChat.Said("my answer")).Answer(FakeChat.Said("the answer, told"));

        var result = await Ran(run, loop: Loop(fileSystem: disk));

        Assert.Equal((AgentRunStatus.Completed, "the answer, told"), (result.Status, result.FinalText));
        Assert.Equal([true], disk.Posted);
        Assert.Equal([FakeChat.User(Asked), FakeChat.Said("my answer").Message, FakeChat.User("the plan changed")], _chat.Requests[1].Messages);
        Assert.False(run.Messages.Post("too late"));
    }

    /// <summary>
    /// A message posted at the run's last turn - as its answer streams, as the answer is stored, or as the turn's calls run
    /// - is never taken where no turn may follow to carry it: the answer stands as the step's, or the run ends on its turns
    /// taken, and the message waits for the run's end to hand it back, never taken and lost. Red where the loop takes it
    /// and goes on regardless of the turns it may take (ToolLoop.NoTurnLeft, asked before each take).
    /// </summary>
    /// <param name="when">When the message is posted: "streamed", "stored" or "calls".</param>
    [Theory]
    [InlineData("streamed")]
    [InlineData("stored")]
    [InlineData("calls")]
    public async Task AMessagePostedAtTheLastTurn_IsLeftUntaken_AndTheRunEndsAsItsTurnsLetIt(string when)
    {
        Write("a.txt", "alpha");
        var run = Run(limits: new AgentLimits(MaxTurns: 1, MaxBudgetUsd: null, MaxDuration: null, StallSeconds: null));
        var disk = new PostingAsItStores(_harness.FileSystem, "my answer", () => when == "stored" && run.Messages.Post("the plan changed"));

        if (when == "streamed")
        {
            _chat.Reply((_, _) => PostingThenAnswering(run, FakeChat.Said("my answer")));
        }
        else if (when == "calls")
        {
            _chat.Answer(FakeChat.Calling(View("c1", "a.txt")));
        }
        else
        {
            _chat.Answer(FakeChat.Said("my answer"));
        }

        var result = await Ran(run, loop: Loop(fileSystem: disk), sink: new Reacting(_events, @event => when == "calls" && @event is AssistantMessage { Calls.Count: > 0 }, () => run.Messages.Post("the plan changed")));

        Assert.Equal(when == "calls" ? (AgentRunStatus.MaxTurns, (string?)null) : (AgentRunStatus.Completed, "my answer"), (result.Status, result.FinalText));
        _ = Assert.Single(_chat.Requests);
        Assert.DoesNotContain(_events.All.OfType<MessageSent>(), sent => sent.Which == AgentMessageKind.PlanUpdate);
        run.Messages.Close();
        Assert.Equal(["the plan changed"], run.Messages.Untaken.Select(message => message.Text));
    }

    /// <summary>
    /// A message posted as a bound other than the turns is met - the step's budget its answer spent, the step's time
    /// passed, or the person's cut raised - as the answer streams, as it is stored, or as the turn's calls run, is never
    /// taken where no turn may follow to carry it: the answer stands as the step's, or the run ends at the bound, and the
    /// message waits for the run's end to hand it back. Red where the one owner of whether a turn may follow leaves out the
    /// budget, the time or the cut (ToolLoop.NoTurnLeft, its bounds and its cut, asked before each take).
    /// </summary>
    /// <param name="when">When the message is posted: "streamed", "stored" or "calls".</param>
    /// <param name="bound">The bound met: "budget", "deadline" or "cut".</param>
    [Theory]
    [InlineData("streamed", "budget")]
    [InlineData("stored", "budget")]
    [InlineData("calls", "budget")]
    [InlineData("streamed", "deadline")]
    [InlineData("stored", "deadline")]
    [InlineData("calls", "deadline")]
    [InlineData("stored", "cut")]
    [InlineData("calls", "cut")]
    public async Task AMessagePostedAsABoundIsMet_IsLeftUntaken_AndTheRunEndsAtTheBound(string when, string bound)
    {
        Write("a.txt", "alpha");
        var clock = new ManualClock();
        var run = Run(limits: Limits(budget: bound == "budget" ? 0.0001m : null, maxDuration: bound == "deadline" ? TimeSpan.FromHours(1) : null)) with { Interrupt = new AgentTurnInterrupt() };

        bool Posted()
        {
            // The step's time passes as the message is posted: its clock moves, and no timer of the machine's is waited on.
            if (bound == "deadline")
            {
                clock.Advance(TimeSpan.FromHours(2));
            }

            var posted = run.Messages.Post("the plan changed");

            if (bound == "cut")
            {
                run.Interrupt!.Interrupt();
            }

            return posted;
        }

        var disk = new PostingAsItStores(_harness.FileSystem, "my answer", () => when == "stored" && Posted());

        if (when == "streamed")
        {
            // The step's time passes as the message is posted mid-answer, as Posted moves it at the other takes.
            _chat.Reply((_, _) => PostingThenAnswering(run, FakeChat.Said("my answer"), asPosted: () =>
            {
                if (bound == "deadline")
                {
                    clock.Advance(TimeSpan.FromHours(2));
                }
            }));
        }
        else if (when == "calls")
        {
            _chat.Answer(FakeChat.Calling(View("c1", "a.txt")));
        }
        else
        {
            _chat.Answer(FakeChat.Said("my answer"));
        }

        var result = await Ran(run, loop: Loop(fileSystem: disk, clock: bound == "deadline" ? clock : null), sink: new Reacting(_events, @event => when == "calls" && @event is AssistantMessage { Calls.Count: > 0 }, () => Posted()));

        var ended = (when, bound) switch
        {
            ("calls", "budget") => (AgentRunStatus.BudgetSpent, (string?)null),
            ("calls", "deadline") => (AgentRunStatus.TimedOut, (string?)null),
            ("calls", _) => (AgentRunStatus.Cancelled, (string?)null),
            _ => (AgentRunStatus.Completed, "my answer"),
        };
        Assert.Equal(ended, (result.Status, result.FinalText));
        _ = Assert.Single(_chat.Requests);
        Assert.DoesNotContain(_events.All.OfType<MessageSent>(), sent => sent.Which == AgentMessageKind.PlanUpdate);
        run.Messages.Close();
        Assert.Equal(["the plan changed"], run.Messages.Untaken.Select(message => message.Text));
    }

    /// <summary>
    /// A message told after an answer - so the answer is not the step's - and sent with the next request is given back as
    /// the run ends where no answered request carried it: that request failing past its tries, written by another model,
    /// left at the step's time, at its budget spent by what failed requests used, or at the person's cut. The run's next
    /// launch or entry takes it first, and the run's end names it untaken, never "by a message"; where the run ends at a
    /// met bound, the answer it was told past stands - also where a request that carried it was answered and its turn
    /// never stored, cut off while calling a tool and asked again with more room, or declined to the step's next model,
    /// before the time passed. One an answered request carried is the agent's, and never given back. A message posted as
    /// the answer is stored - read once the gate read the answer, by the end that finds it waiting - is told and given
    /// back alike, the answer as the gate read it standing. Red where the loop keeps what it took (ToolLoop's
    /// AgentMessageTaking.GiveBack), takes one past an answer without keeping it (AgentMessageTaking.EndUnlessWaiting),
    /// gives back what an answered request carried (AgentMessageTaking.GivenThrough at the store), ends at the bound with
    /// the answer thrown away (AgentAnswerAside.StandingAsync), or drops the answer set aside at a request answered and
    /// never stored (the set-aside answer dropped only by ToolLoop's Store, beside the give), or leaves what reached the
    /// agent off its result (AgentRunResult.Reached, from ToolLoop's AgentMessageTaking.Reached).
    /// </summary>
    /// <param name="ending">How the next request ends: "answered", "failed", "model", "time", "budget", "cut", or "cutoff"
    /// or "declined" and then the time.</param>
    /// <param name="posted">When the message is posted: as the answer "streamed", or as it is "stored".</param>
    [Theory]
    [InlineData("answered", "streamed")]
    [InlineData("failed", "streamed")]
    [InlineData("model", "streamed")]
    [InlineData("time", "streamed")]
    [InlineData("budget", "streamed")]
    [InlineData("cut", "streamed")]
    [InlineData("cutoff", "streamed")]
    [InlineData("declined", "streamed")]
    [InlineData("answered", "stored")]
    [InlineData("failed", "stored")]
    [InlineData("time", "stored")]
    public async Task AMessageToldAndNeverCarriedByAnAnsweredRequest_IsGivenBack_AndTheAnswerStandsAtABound(string ending, string posted)
    {
        var clock = new TimerClock();
        var timed = ending is "time" or "cutoff" or "declined";
        var run = Run(limits: Limits(budget: ending == "budget" ? 0.001m : null, maxDuration: timed ? TimeSpan.FromMilliseconds(300) : null)) with { Interrupt = new AgentTurnInterrupt() };

        if (ending == "declined")
        {
            run = run with { Fallback = [Entry("claude-opus-4-8", "anthropic")] };
        }

        var disk = new PostingAsItStores(_harness.FileSystem, "my answer", () => posted == "stored" && run.Messages.Post("the plan changed"));
        _ = posted == "stored" ? _chat.Answer(FakeChat.Said("my answer")) : _chat.Reply((_, _) => PostingThenAnswering(run, FakeChat.Said("my answer")));

        _ = ending switch
        {
            "answered" => _chat.Answer(FakeChat.Said("the answer, told")),
            "failed" => _chat.Fail(new ChatFailure(ChatFailureKind.Fatal, "the request is refused")),
            "model" => _chat.Answer(FakeChat.Said("another's", model: "another-model")),
            "time" => _chat.Hang(whenHanging: () => clock.Advance(TimeSpan.FromMilliseconds(300))),
            "budget" => _chat.Reply(new ChatPart.Used(FakeChat.Used(input: 1000)), new ChatPart.Failed(new ChatFailure(ChatFailureKind.Transient, "the service is busy"))),
            "cutoff" => _chat.Answer(FakeChat.CutOff(string.Empty, View("c1", "a.txt"))).Hang(whenHanging: () => clock.Advance(TimeSpan.FromMilliseconds(300))),
            "declined" => _chat.Answer(FakeChat.Said(string.Empty, stop: ChatStop.Declined, category: "cyber")).Hang(whenHanging: () => clock.Advance(TimeSpan.FromMilliseconds(300))),
            _ => _chat.Hang(whenHanging: () => run.Interrupt!.Interrupt()),
        };

        var result = await Ran(run, loop: Loop(fileSystem: disk, clock: clock));

        var expected = ending switch
        {
            "answered" => (AgentRunStatus.Completed, "the answer, told"),
            "failed" => (AgentRunStatus.Failed, (string?)null),
            "model" => (AgentRunStatus.WrongModel, (string?)null),
            _ => (AgentRunStatus.Completed, "my answer"),
        };
        Assert.Equal(expected, (result.Status, result.FinalText));

        // The request answered and never stored, and the one asked after it, each carried the message: neither was stored.
        Assert.Equal(ending is "cutoff" or "declined" ? 3 : 2, _chat.Requests.Count);
        Assert.All(_chat.Requests.Skip(1), request => Assert.Equal(FakeChat.User("the plan changed"), request.Messages[^1]));
        Assert.Equal(["the plan changed"], _events.All.OfType<MessageSent>().Where(sent => sent.Which == AgentMessageKind.PlanUpdate).Select(sent => sent.Text));

        // What reached the agent is handed on by the result, for a run that goes on in a new conversation to give back.
        AgentMessage[] reached = ending == "answered" ? [new AgentMessage("the plan changed")] : [];
        Assert.Equal(reached, result.Reached);

        if (ending == "answered")
        {
            // Carried and answered: the agent's, the run's messages ended where none waited, and nothing given back.
            Assert.False(run.Messages.Post("posted after"));
            run.Messages.Close();
            Assert.Empty(run.Messages.Untaken);
            return;
        }

        // Given back ahead of what waits: the run's next launch takes it first.
        Assert.True(run.Messages.Post("posted after"));
        Assert.True(run.Messages.TryTake(out var first));
        Assert.Equal(new AgentMessage("the plan changed"), first);
        run.Messages.Close();
        Assert.Equal(["posted after"], run.Messages.Untaken.Select(message => message.Text));
    }

    /// <summary>
    /// A message told as a turn's calls end goes with the next request as a message of its own, and is stored - and
    /// given - only with that request's answered turn: where the request fails, the stored conversation ends at the calls'
    /// answers without it, and it is given back as the run ends, ahead of what waits - never both stored and given back,
    /// so a run that goes on from the stored conversation never holds it twice, nor the record "in its prompt" one that
    /// reached the agent. Red where the calls' answers are stored with the told messages (ToolLoop.RunCallsAsync).
    /// </summary>
    [Fact]
    public async Task AMessageToldAsCallsEnd_AndTheNextRequestFailing_IsGivenBack_AndNeverStored()
    {
        Write("a.txt", "alpha");
        var run = Run();
        _chat.Answer(FakeChat.Calling(View("c1", "a.txt"))).Fail(new ChatFailure(ChatFailureKind.Fatal, "the request is refused"));

        var result = await Ran(run, sink: new Reacting(_events, @event => @event is AssistantMessage { Calls.Count: > 0 }, () => run.Messages.Post("the plan changed")));

        Assert.Equal(AgentRunStatus.Failed, result.Status);
        Assert.Equal(2, _chat.Requests.Count);
        Assert.Equal(FakeChat.User("the plan changed"), _chat.Requests[1].Messages[^1]);
        Assert.True(Answer(_chat.Requests[1].Messages, "c1").Ok);

        // Stored: the first prompt, the turn and its calls' answers, and nothing the failed request carried.
        var stored = Assert.Single(File.ReadAllLines(Path.Combine(_sessions, result.Session!, StoredConversation.ConversationFileName)));
        Assert.Equal(["user", "assistant", "tool"], Roles(stored));
        Assert.DoesNotContain("the plan changed", stored, StringComparison.Ordinal);

        // Given back ahead of what waits: the run's next launch takes it first.
        Assert.True(run.Messages.Post("posted after"));
        Assert.True(run.Messages.TryTake(out var first));
        Assert.Equal(new AgentMessage("the plan changed"), first);
        run.Messages.Close();
        Assert.Equal(["posted after"], run.Messages.Untaken.Select(message => message.Text));
    }

    /// <summary>An answer that does not read against the step's schema is sent back with its problems while its model has a try left, then the run's output is invalid.</summary>
    [Fact]
    public async Task AnAnswerOutsideItsSchema_IsSentBack_ThenTheOutputIsInvalid()
    {
        var output = new AgentOutput("result", """{ "type": "object", "additionalProperties": false, "required": ["a"], "properties": { "a": { "type": "string" } } }""");
        _chat.Answer(FakeChat.Said("not json")).Answer(FakeChat.Said(Envelopes.Text("""{ "a": "x" }""")));

        var repaired = await Ran(Run(output: output));

        Assert.Equal((AgentRunStatus.Completed, """{"a":"x"}"""), (repaired.Status, repaired.StructuredOutput));
        var repair = Assert.Single(_events.All.OfType<OutputRepair>());
        Assert.Equal(1, repair.Attempt);
        Assert.Equal(new StructuredOutputGate(output, new Masking()).Problems(null), repair.Problems);
        Assert.Equal(StructuredOutputGate.Repair(repair.Problems), Assert.Single(_events.All.OfType<MessageSent>(), sent => sent.Which == AgentMessageKind.Repair).Text);
        Assert.StartsWith("Your answer does not read against the schema", FakeChat.ContentOf(_chat.Requests[1].Messages[^1]), StringComparison.Ordinal);

        var chat = new FakeChat();
        chat.Answer(FakeChat.Said("no")).Answer(FakeChat.Said("still no")).Answer(FakeChat.Said("never"));

        var invalid = await Ran(Run(output: output), chat: chat);

        Assert.Equal(AgentRunStatus.InvalidOutput, invalid.Status);
    }

    /// <summary>
    /// A turn written by another model than the one asked for ends the step - at once where the answer begins, its text
    /// never told, or on the turn where it named none before - and the id with a date after it is the same model.
    /// </summary>
    [Fact]
    public async Task ATurnByAnotherModel_EndsTheStep()
    {
        _chat.Answer(FakeChat.Said("dated", model: "claude-opus-5-5-20261001"));
        var dated = await Ran(Run());
        Assert.Equal(AgentRunStatus.Completed, dated.Status);
        Assert.Equal([FakeChat.Model], dated.Usage!.PerModel.Select(part => part.Model));

        var chat = new FakeChat();
        chat.Answer(FakeChat.Said("other", model: "claude-sonnet-5-5"));
        var events = new RecordedEvents();

        var wrong = await Ran(Run(), chat: chat, sink: events);

        Assert.Equal(AgentRunStatus.WrongModel, wrong.Status);
        Assert.Equal("the step asked for 'claude-opus-5-5' and its turn 1 was written by 'claude-sonnet-5-5'; a step's model is its configuration's and the engine's to choose, and neither chose this one", wrong.Error);
        Assert.Empty(events.All.OfType<TextDelta>());
        Assert.Empty(events.All.OfType<UsageReported>());

        var unnamed = new FakeChat();
        unnamed.Reply(new ChatPart.Answered(FakeChat.Said("other", model: "claude-sonnet-5-5")));
        var finished = new RecordedEvents();

        var late = await Ran(Run(), chat: unnamed, sink: finished);

        Assert.Equal(AgentRunStatus.WrongModel, late.Status);
        Assert.Equal("claude-sonnet-5-5", Assert.Single(finished.All.OfType<TurnFinished>()).Model);
        Assert.Equal(["claude-sonnet-5-5"], late.Usage!.PerModel.Select(part => part.Model));

        // What a request of another model read before it was known as one is counted to that model all the same.
        var read = new FakeChat();
        read.Reply(new ChatPart.Used(FakeChat.Used(input: 700, output: 0)), new ChatPart.Began("claude-sonnet-5-5"), new ChatPart.Text("never read"));

        var counted = await Ran(Run(), chat: read);

        Assert.Equal(AgentRunStatus.WrongModel, counted.Status);
        Assert.Equal(("claude-sonnet-5-5", 700), (Assert.Single(counted.Usage!.PerModel).Model, counted.Usage.Total.InputTokens));
    }

    /// <summary>A turn the model declined ends the run refused with what it was of; one its context could not hold ends it out of context.</summary>
    [Theory]
    [InlineData(ChatStop.Declined, "Refused")]
    [InlineData(ChatStop.ContextFull, "ContextExhausted")]
    public async Task ATurnThatEndsTheConversation_EndsTheRun(ChatStop stop, string status)
    {
        _chat.Answer(FakeChat.Said("no", stop: stop, category: "cyber"));

        var result = await Ran(Run());

        Assert.Equal(Enum.Parse<AgentRunStatus>(status), result.Status);
        Assert.Equal(stop == ChatStop.Declined ? "cyber" : null, result.DeclinedFor);
        Assert.Equal((1, FakeChat.Used(), stop.ToString()), (Assert.Single(_events.All.OfType<TurnFinished>()).Turn, _events.All.OfType<TurnFinished>().Single().Usage, _events.All.OfType<TurnFinished>().Single().StopReason));
        Assert.Equal(["no"], _events.All.OfType<AssistantMessage>().Select(message => message.Text));
        Assert.Empty(File.ReadAllLines(Path.Combine(_sessions, result.Session!, StoredConversation.ConversationFileName)));
    }

    /// <summary>
    /// A run the engine made the session id of begins its conversation as that id - the one a skill's
    /// <c>${CLAUDE_SESSION_ID}</c> in its prompt was given - and says it where its session begins.
    /// </summary>
    [Fact]
    public async Task ARunTheEngineMadeTheSessionIdOf_BeginsItsConversationAsThatId()
    {
        _chat.Answer(FakeChat.Said("done"));
        const string id = "3f2504e0-4f89-41d3-9a0c-0305e82c3301";

        var result = await Ran(Run() with { SessionId = id });

        Assert.Equal((id, id), (result.Session, Assert.Single(_events.All.OfType<SessionStarted>()).SessionId));
    }

    /// <summary>
    /// What a run says of itself: the session it began with its tools and its credential's name, each turn numbered and
    /// finished with what it used, the cumulative usage, and the cost counted at the model's prices.
    /// </summary>
    [Fact]
    public async Task ARunSaysWhatItBeganWith_EachTurn_AndWhatItCost()
    {
        Write("a.txt", "alpha");
        _chat.Answer(FakeChat.Calling(View("c1", "a.txt"))).Answer(FakeChat.Said("done"));
        var skill = new AgentSkill("review", ".harness-config/skills", "SKILL.md", "digest", "folder digest", "review");
        var run = Run() with { Skills = [skill] };

        var result = await Ran(run);

        var began = Assert.Single(_events.All.OfType<SessionStarted>());
        Assert.Equal([skill], began.Skills);
        Assert.Equal(AgentCredentialSource.EnvironmentFile, began.Credential!.Kind);
        Assert.Equal([FakeChat.Used(), FakeChat.Used()], _events.All.OfType<UsageReported>().Select(used => used.Turn));
        Assert.Equal(("claude-api", FakeChat.Model, "WORK_KEY", false), (began.Client, began.Model, began.Credential!.Variable, began.HandedConversation));
        Assert.Equal(("anthropic", null, result.Session, FileContentHash.Of(System.Text.Encoding.UTF8.GetBytes("system"))), (began.Provider, began.Effort, began.SessionId, began.SystemPromptHash));
        Assert.Equal(FakeChat.Model, result.Model);
        Assert.True(result.Duration > TimeSpan.Zero);
        Assert.Equal([new AgentModelUsage(FakeChat.Model, new AgentUsage(200, 20, 0, 0, 0, 0), "WORK_KEY", new AgentCost(Counted: 0.0015m))], result.Usage!.PerModel);
        Assert.Contains(AgentTools.ViewFile, began.Tools);
        Assert.Equal([1, 2], _events.All.OfType<TurnStarted>().Select(turn => turn.Turn));
        Assert.Equal([1, 2], _events.All.OfType<TurnFinished>().Select(turn => turn.Turn));
        Assert.Equal(new AgentUsage(200, 20, 0, 0, 0, 0), _events.All.OfType<UsageReported>().Last().Cumulative);
        Assert.Equal(new AgentUsage(200, 20, 0, 0, 0, 0), result.Usage!.Total);
        Assert.Equal(0.0015m, result.Usage.Cost!.Counted);
        Assert.Equal([new AgentServedModel(FakeChat.Model, 1)], result.Served);
        Assert.Equal(FakeChat.User(Asked), _chat.Requests[0].Messages[0]);
    }

    /// <summary>
    /// A conversation is sent with the tools it began with, in the order the runtime offers them - by name - and a step
    /// that goes on in it with other capabilities still sends those, which a notice says.
    /// </summary>
    [Fact]
    public async Task TheToolsAConversationBeganWith_AreSentWithEveryRequest()
    {
        _chat.Answer(FakeChat.Said("first")).Answer(FakeChat.Said("second"));

        var first = await Ran(Run());
        var goneOn = await Ran(Run(conversation: new AgentSessionRef("claude-api", "anthropic", first.Session!), capabilities: [AgentCapability.Read]));

        Assert.Equal(AgentRunStatus.Completed, goneOn.Status);
        Assert.Equal(_chat.Requests[0].Tools, _chat.Requests[1].Tools);
        var names = JsonNode.Parse(_chat.Requests[0].Tools)!.AsArray().Select(tool => tool!["name"]!.GetValue<string>()).ToList();
        Assert.Contains(AgentTools.CreateFile, names);
        Assert.Equal(names.Order(StringComparer.Ordinal), names);
        Assert.Contains(_events.All.OfType<Notice>(), notice => notice.Text.Contains("goes on with the tools it began with", StringComparison.Ordinal));
    }

    /// <summary>The wait before a try doubles from two seconds to a minute, up to a quarter of it taken off; a try before the first is no try.</summary>
    [Fact]
    public void TheWaitBeforeATry_DoublesFromTwoSeconds_ToAMinute()
    {
        Assert.Equal(
            [2, 4, 8, 16, 32, 60, 60],
            Enumerable.Range(1, 7).Select(retry => ToolLoop.Backoff(retry, 0).TotalSeconds));
        Assert.Equal(TimeSpan.FromSeconds(1.5), ToolLoop.Backoff(1, 1));
        Assert.Equal(TimeSpan.FromSeconds(45), ToolLoop.Backoff(40, 1));
        Assert.Equal(TimeSpan.FromSeconds(1.5), ToolLoop.Backoff(1, 2));
        Assert.Equal(TimeSpan.FromSeconds(2), ToolLoop.Backoff(1, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ToolLoop.Backoff(0, 0));
        Assert.Equal(16000, ToolLoop.FirstMaxTokens(64000));
        Assert.Equal(1, ToolLoop.FirstMaxTokens(1));
        Assert.Equal(2, ToolLoop.FirstMaxTokens(5));
    }

    /// <summary>
    /// A doubled wait is held to the client's longest; a service that names a wait past it has failed, never waited for,
    /// and a rate limit that names one is the account at its limit.
    /// </summary>
    [Fact]
    public async Task AWait_IsHeldToTheLongest_AndAServiceNamingOnePastItHasFailed()
    {
        _chat.Fail(new ChatFailure(ChatFailureKind.Transient, "down")).Fail(new ChatFailure(ChatFailureKind.Transient, "down")).Fail(new ChatFailure(ChatFailureKind.Transient, "down")).Answer(FakeChat.Said("ok"));

        var held = await Ran(Run(), Terms(maxRetryWait: TimeSpan.FromSeconds(3)));

        Assert.Equal(AgentRunStatus.Completed, held.Status);
        Assert.Equal([TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(3)], _waits);

        var chat = new FakeChat();
        chat.Fail(new ChatFailure(ChatFailureKind.Transient, "come back later", RetryAfter: TimeSpan.FromSeconds(4)));

        var failed = await Ran(Run(), Terms(maxRetryWait: TimeSpan.FromSeconds(3)), chat: chat);

        Assert.Equal((AgentRunStatus.Failed, "the provider asked for a wait of 00:00:04, past the longest of 00:00:03: come back later"), (failed.Status, failed.Error));
        Assert.Equal(3, _waits.Count);
    }

    /// <summary>
    /// A key the provider refuses is passed over for the next of the run's, told as a fallback to the same model, and the
    /// same request sent again with it - no try of the service's, no wait; the refused key is named in the result.
    /// </summary>
    [Fact]
    public async Task ARefusedKey_IsPassedOverForTheNext_AndTheSameRequestSentAgain()
    {
        _chat.Fail(new ChatFailure(ChatFailureKind.KeyRefused, "invalid x-api-key")).Answer(FakeChat.Said("ok"));
        var run = Run() with { Credential = new AgentCredential(AgentAuth.ApiKey, [new AgentKey("WORK_KEY", "sk-1"), new AgentKey("SPARE_KEY", "sk-2")]) };

        var result = await Ran(run);

        Assert.Equal((AgentRunStatus.Completed, 0), (result.Status, result.Retries));
        Assert.Equal(["sk-1", "sk-2"], _chat.Requests.Select(request => request.Key!.Value));
        Assert.Equal((1, false, "key refused: the provider refused WORK_KEY: invalid x-api-key"), (_events.All.OfType<FallbackStarted>().Single().Turn, _events.All.OfType<FallbackStarted>().Single().ThrewAway, _events.All.OfType<FallbackStarted>().Single().Why));
        Assert.Equal(_chat.Requests[0].Messages, _chat.Requests[1].Messages);
        Assert.Equal(["WORK_KEY"], result.KeysRefused);
        Assert.Empty(_waits);
        var fallback = Assert.Single(_events.All.OfType<FallbackStarted>());
        Assert.Equal((FakeChat.Model, FakeChat.Model, "WORK_KEY", "SPARE_KEY", "the request sent again"), (fallback.FromModel, fallback.ToModel, fallback.FromKey, fallback.ToKey, fallback.How));

        var chat = new FakeChat();
        chat.Fail(new ChatFailure(ChatFailureKind.KeyRefused, "invalid")).Fail(new ChatFailure(ChatFailureKind.KeyRefused, "invalid"));

        var none = await Ran(run, chat: chat);

        Assert.Equal((AgentRunStatus.Failed, "the provider refused every key the run was given (WORK_KEY, SPARE_KEY): invalid"), (none.Status, none.Error));
        Assert.Equal(["WORK_KEY", "SPARE_KEY"], none.KeysRefused);
    }

    /// <summary>
    /// A run that moved keys while it worked says what it used and cost on each, apart: the part of each model served on
    /// each key, so the runner books each key's spend to that key and never the whole to the key the run began on.
    /// </summary>
    [Fact]
    public async Task ARunThatMovedKeys_SaysWhatEachKeyUsedAndCost_Apart()
    {
        Write("a.txt", "alpha");
        _chat.Answer(FakeChat.Calling(View("c1", "a.txt")))
            .Fail(new ChatFailure(ChatFailureKind.KeyRefused, "invalid x-api-key"))
            .Answer(FakeChat.Said("done"));
        var run = Run() with { Credential = new AgentCredential(AgentAuth.ApiKey, [new AgentKey("WORK_KEY", "sk-1"), new AgentKey("SPARE_KEY", "sk-2")]) };

        var result = await Ran(run);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal(
            [
                new AgentModelUsage(FakeChat.Model, new AgentUsage(100, 10, 0, 0, 0, 0), "WORK_KEY", new AgentCost(Counted: 0.00075m)),
                new AgentModelUsage(FakeChat.Model, new AgentUsage(100, 10, 0, 0, 0, 0), "SPARE_KEY", new AgentCost(Counted: 0.00075m)),
            ],
            result.Usage!.PerModel);
        Assert.Equal((new AgentUsage(200, 20, 0, 0, 0, 0), new AgentCost(Counted: 0.0015m)), (result.Usage.Total, result.Usage.Cost));
    }

    /// <summary>A run the loop cannot sign, keep or serve is never started, saying why, and the provider is asked nothing.</summary>
    [Theory]
    [InlineData("noCredential", "KeyMissing", "the run was given no credential, and every request is signed with a key")]
    [InlineData("noKeys", "KeyMissing", "the run signs in with auth: apiKey, and the slot holds no value for it")]
    [InlineData("noModel", "ConfigurationWrong", "the step names no model, and its client is told the model by its id")]
    [InlineData("noSessions", "ConfigurationWrong", "the run was given no place to keep its conversation")]
    [InlineData("otherEntry", "ConfigurationWrong", "the step runs on 'claude-sonnet-5-5', and the model's entry it was given is 'claude-opus-5-5'")]
    [InlineData("noMaxOutput", "ConfigurationWrong", "the entry of 'claude-opus-5-5' says no maxOutputTokens, and a request asks for at most that many")]
    [InlineData("badSession", "ConfigurationWrong", "the conversation it was handed is named '../other', which is no conversation's id: letters, digits, '-' and '_'")]
    [InlineData("otherClient", "ConfigurationWrong", "the conversation it was handed is client 'claude-code''s, and a conversation is gone on with by the client that began it")]
    [InlineData("search", "ConfigurationWrong", "the run's step has sources to search, and its host was given no web search to search them with")]
    public async Task ARunTheLoopCannotSignKeepOrServe_NeverStarts(string kind, string because, string why)
    {
        var run = kind switch
        {
            "noCredential" => Run() with { Credential = null },
            "noKeys" => Run() with { Credential = new AgentCredential(AgentAuth.ApiKey, []) },
            "badSession" => Run(conversation: new AgentSessionRef("claude-api", "anthropic", "../other")),
            "otherClient" => Run(conversation: new AgentSessionRef("claude-code", "anthropic", "s1")),
            "noModel" => Run() with { Model = null },
            "noSessions" => Run() with { SessionsDirectory = null },
            "otherEntry" => Run() with { Model = "claude-sonnet-5-5" },
            "noMaxOutput" => Run(),
            "search" => Run() with { WebSearch = new AgentWebSearch([WebSearchFixtures.Source("alpha", """{ "kind": "json-api", "url": "https://alpha.example.test/?q={query}", "items": "$.items", "title": "{@.title}", "link": "{@.link}" }""")], 60, new Dictionary<string, DssHarness.Core.Web.Search.WebSearchKey>()) },
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "no such run"),
        };

        var result = await Ran(run, Terms(maxOutput: kind == "noMaxOutput" ? 0 : 64000));

        Assert.Equal((AgentRunStatus.NotStarted, Enum.Parse<AgentNotStartedBecause>(because)), (result.Status, result.NotStartedBecause));
        Assert.Equal($"client 'claude-api' was not started: {why}", result.Error);
        Assert.Empty(_chat.Requests);
        Assert.False(Directory.Exists(_sessions));
    }

    /// <summary>
    /// What the provider's own search used - a side-task's native part: its tokens, the results billed as input among
    /// them, and its searches - joins the run's usage, as the serving model's, and is priced as every request of the
    /// provider's is: its tokens at the model's prices, its searches at the provider's.
    /// </summary>
    [Fact]
    public async Task WhatTheProvidersOwnSearchUsed_JoinsTheRunsUsage_AndIsPriced()
    {
        var run = Run(capabilities: [AgentCapability.Read, AgentCapability.Web]) with
        {
            WebSearch = new AgentWebSearch([WebSearchFixtures.Source("alpha", """{ "kind": "json-api", "url": "https://alpha.example.test/?q={query}", "items": "$.items", "title": "{@.title}", "link": "{@.link}" }""")], 60, new Dictionary<string, DssHarness.Core.Web.Search.WebSearchKey>()),
            NativeSearch = new UsingNativeSearch(new AgentUsage(1000, 50, 0, 0, 0, 1)),
        };
        _chat.Answer(FakeChat.Calling(FakeChat.Call("c1", AgentTools.WebSearch, ("query", "group by")))).Answer(FakeChat.Said("done"));

        var result = await Ran(run, Terms(perThousandSearches: 10), loop: Loop(search: true));

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal(new AgentUsage(1200, 70, 0, 0, 0, 1), result.Usage!.Total);
        Assert.Equal([new AgentModelUsage(FakeChat.Model, new AgentUsage(1200, 70, 0, 0, 0, 1), "WORK_KEY", new AgentCost(Counted: 0.01775m))], result.Usage.PerModel);

        // What an answer of the conversation used is marked as that, and what the search did is not.
        Assert.Equal([true, false, true], _events.All.OfType<UsageReported>().Select(used => used.OfAnswer));

        // Two requests of the chat at 100 in and 10 out each, and the search's 1,000 in, 50 out and one search: at 5 and
        // 25 a million tokens and 10 a thousand searches.
        Assert.Equal(new AgentCost(Counted: 0.01775m), result.Usage.Cost);
    }

    /// <summary>
    /// The provider's own search is asked as the run stands when the agent asks it: a run that moved to its next key -
    /// the first refused - asks the search with the key serving it then, and what the search used is counted at once to
    /// that key's part, never the key the run began on.
    /// </summary>
    [Fact]
    public async Task TheProvidersOwnSearch_IsAskedWithTheEntryServingTheRunNow_AndCountedToIt()
    {
        var native = new UsingNativeSearch(new AgentUsage(1000, 50, 0, 0, 0, 1));
        var run = Searching(native) with { Credential = new AgentCredential(AgentAuth.ApiKey, [new AgentKey("WORK_KEY", "sk-1"), new AgentKey("SPARE_KEY", "sk-2")]) };
        _chat.Fail(new ChatFailure(ChatFailureKind.KeyRefused, "invalid x-api-key"))
            .Answer(FakeChat.Calling(FakeChat.Call("c1", AgentTools.WebSearch, ("query", "group by"))))
            .Answer(FakeChat.Said("done"));

        var result = await Ran(run, Terms(perThousandSearches: 10), loop: Loop(search: true));

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal([(FakeChat.Model, "SPARE_KEY")], native.Asked);
        Assert.Equal([new AgentModelUsage(FakeChat.Model, new AgentUsage(1200, 70, 0, 0, 0, 1), "SPARE_KEY", new AgentCost(Counted: 0.01775m))], result.Usage!.PerModel);

        // The search's usage is said when it is had, before the request that follows it.
        Assert.Equal(
            [FakeChat.Used(), new AgentUsage(1000, 50, 0, 0, 0, 1), FakeChat.Used()],
            _events.All.OfType<UsageReported>().Select(used => used.Turn));
    }

    /// <summary>
    /// The provider's own search goes through the lane of its provider and the key serving the run, as every request of
    /// the conversation does: a hold past the client's longest wait fails its part at once, naming the limit, and the
    /// search is never sent; a shorter one is waited, said as the search waits.
    /// </summary>
    [Fact]
    public async Task TheProvidersOwnSearch_GoesThroughTheLane_FailingAtOnceWhereItIsHeldPastTheLongestWait()
    {
        var clock = new ManualClock();
        var waits = new List<TimeSpan>();
        var gates = new ClientGates(clock, (wait, _) =>
        {
            waits.Add(wait);
            clock.Advance(wait);
            return Task.CompletedTask;
        });
        var lane = gates.LaneOf("anthropic", "claude-api", null, new AgentKey("WORK_KEY", "sk-1"));
        var held = new UsingNativeSearch(new AgentUsage(1000, 50, 0, 0, 0, 1));
        var heldRun = Searching(held) with { Gates = gates };

        // The model is held for an hour as the agent calls the search, past the longest wait of 300 s: the search's part
        // fails at once, and the run's next request meets the same limit.
        _chat.Answer(FakeChat.Calling(FakeChat.Call("c1", AgentTools.WebSearch, ("query", "group by"))));

        var limited = await Ran(heldRun, Terms(perThousandSearches: 10), loop: Loop(search: true, clock: clock), sink: new Reacting(_events, @event => @event is ToolCallStarted, () => lane.RateLimited(TimeSpan.FromHours(1), FakeChat.Model)));
        var until = clock.GetUtcNow() + TimeSpan.FromHours(1);

        Assert.Empty(held.Asked);
        Assert.Empty(waits);
        Assert.Equal(AgentRunStatus.RateLimited, limited.Status);
        Assert.EndsWith(
            DssHarness.Core.Web.WebBlocks.Search("group by", "native", $"native: the lane of WORK_KEY holds '{FakeChat.Model}' by a 429's cool-down until {until:u}"),
            Assert.Single(_events.All.OfType<ToolCallFinished>()).Result,
            StringComparison.Ordinal);

        // Held for less than the longest wait, the search waits the hold out, said as the search's wait, and is asked
        // after it.
        var shortLane = gates.LaneOf("anthropic", "claude-api", null, new AgentKey("SPARE_KEY", "sk-2"));
        var chat = new FakeChat();
        chat.Answer(FakeChat.Calling(FakeChat.Call("c1", AgentTools.WebSearch, ("query", "group by")))).Answer(FakeChat.Said("done"));
        var waited = new UsingNativeSearch(new AgentUsage(1000, 50, 0, 0, 0, 1));
        var seen = new RecordedEvents();
        var spare = Searching(waited) with { Gates = gates, Credential = new AgentCredential(AgentAuth.ApiKey, [new AgentKey("SPARE_KEY", "sk-2")]) };

        var shortly = await Ran(spare, Terms(perThousandSearches: 10), loop: Loop(search: true, clock: clock), chat: chat, sink: new Reacting(seen, @event => @event is ToolCallStarted, () => shortLane.RateLimited(TimeSpan.FromSeconds(5), FakeChat.Model)));

        Assert.Equal(AgentRunStatus.Completed, shortly.Status);
        Assert.Equal([(FakeChat.Model, "SPARE_KEY")], waited.Asked);
        Assert.Equal([TimeSpan.FromSeconds(5)], waits);
        Assert.Equal([$"the search waits for {ClientGate.CoolDown}"], seen.All.OfType<WaitingToRetry>().Select(wait => wait.Cause));
    }

    /// <summary>A side-task's run that searches the configured source alpha and carries <paramref name="native"/>, the provider's own search.</summary>
    private AgentRun Searching(IAgentNativeSearch native)
        => Run(capabilities: [AgentCapability.Read, AgentCapability.Web]) with
        {
            WebSearch = new AgentWebSearch([WebSearchFixtures.Source("alpha", """{ "kind": "json-api", "url": "https://alpha.example.test/?q={query}", "items": "$.items", "title": "{@.title}", "link": "{@.link}" }""")], 60, new Dictionary<string, DssHarness.Core.Web.Search.WebSearchKey>()),
            NativeSearch = native,
        };

    /// <summary>
    /// The provider's own search that meets a 429 holds the lane it was asked through, as the conversation's own request
    /// does: the model is held there for the wait the 429 named, so the run's next request - past the longest wait - meets
    /// the limit and is never sent.
    /// </summary>
    [Fact]
    public async Task TheProvidersOwnSearch_ThatMeetsA429_HoldsTheLaneItWasAskedThrough()
    {
        var clock = new ManualClock();
        var gates = new ClientGates(clock, (wait, _) => Task.CompletedTask);
        var lane = gates.LaneOf("anthropic", "claude-api", null, new AgentKey("WORK_KEY", "sk-1"));
        var native = new UsingNativeSearch(AgentUsage.None, failure: new ChatFailure(ChatFailureKind.RateLimited, "rate limited", RetryAfter: TimeSpan.FromHours(1)));
        _chat.Answer(FakeChat.Calling(FakeChat.Call("c1", AgentTools.WebSearch, ("query", "group by")))).Answer(FakeChat.Said("done"));

        var result = await Ran(Searching(native) with { Gates = gates }, Terms(perThousandSearches: 10), loop: Loop(search: true, clock: clock));

        Assert.Equal(AgentRunStatus.RateLimited, result.Status);
        Assert.Single(_chat.Requests);
        Assert.Equal((FakeChat.Model, TimeSpan.FromHours(1)), (lane.CoolDownOf(FakeChat.Model)?.Model, lane.CoolDownOf(FakeChat.Model)?.Left));
    }

    /// <summary>
    /// The provider's own search whose cost cannot be counted under a budget ends the run before its next request, saying
    /// so - the agent given the search's answer, and nothing more asked of the model.
    /// </summary>
    [Fact]
    public async Task TheProvidersOwnSearch_WhoseCostCannotBeCounted_EndsABudgetedRun()
    {
        var native = new UsingNativeSearch(new AgentUsage(1000, 50, 0, 0, 0, 1));
        _chat.Answer(FakeChat.Calling(FakeChat.Call("c1", AgentTools.WebSearch, ("query", "group by")))).Answer(FakeChat.Said("done"));

        var result = await Ran(Searching(native) with { Limits = Limits(budget: 5m) }, Terms(), loop: Loop(search: true));

        Assert.Equal(
            (AgentRunStatus.Failed, $"the step's cost cannot be counted against its budget: no price for '{FakeChat.Model}' (providers 'anthropic', model '{FakeChat.Model}': pricePerThousandSearches)"),
            (result.Status, result.Error));
        Assert.Single(_chat.Requests);
    }

    /// <summary>
    /// The provider's own search, answering one result and saying what its request used and the failure it met - or
    /// throwing <paramref name="throws"/> - each ask kept with the model and the key it was asked with.
    /// </summary>
    private sealed class UsingNativeSearch(AgentUsage used, Exception? throws = null, ChatFailure? failure = null) : IAgentNativeSearch
    {
        private readonly List<(string Model, string Key)> _asked = [];

        public IReadOnlyList<(string Model, string Key)> Asked
        {
            get
            {
                lock (_asked)
                {
                    return [.. _asked];
                }
            }
        }

        public string Source => "native";

        public long InputTokens(string query, string model) => 10;

        public Task<AgentNativeSearched> SearchAsync(string query, string model, AgentKey key, CancellationToken cancellationToken)
        {
            lock (_asked)
            {
                _asked.Add((model, key.Name));
            }

            return throws is not null
                ? Task.FromException<AgentNativeSearched>(throws)
                : Task.FromResult(new AgentNativeSearched(
                    new DssHarness.Core.Web.Search.WebSearchPart(
                        Source,
                        Source,
                        1,
                        query,
                        DssHarness.Core.Web.Search.WebSearchAnswer.Read([new DssHarness.Core.Web.Search.WebSearchResult("One", "https://one.example.test/", "the one")]),
                        Withheld: 0,
                        Cached: false,
                        KeyMissing: null),
                    used,
                    failure));
        }
    }

    /// <summary>
    /// The provider's own search whose request fails - its answer cut, or the system's abort of the call, which the runtime
    /// raises as a cancellation nobody gave - is a failed part of the search, saying why, beside the configured sources'
    /// answers, and counted as nothing it used.
    /// </summary>
    /// <param name="raised">What the request raised, by its name in <see cref="RaisingStream"/>.</param>
    /// <param name="why">Its words, as the part says them.</param>
    [Theory]
    [InlineData("failed", "The device is not ready.")]
    [InlineData("aborted", "the system ended the call.")]
    public async Task TheProvidersOwnSearch_WhoseRequestFails_IsAFailedPart_SayingWhy(string raised, string why)
    {
        var native = new UsingNativeSearch(new AgentUsage(1000, 50, 0, 0, 0, 1), RaisingStream.Raised(raised));
        _chat.Answer(FakeChat.Calling(FakeChat.Call("c1", AgentTools.WebSearch, ("query", "group by")))).Answer(FakeChat.Said("done"));

        var result = await Ran(Searching(native), Terms(perThousandSearches: 10), loop: Loop(search: true));

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.EndsWith(
            DssHarness.Core.Web.WebBlocks.Search("group by", "native", $"native: {why}"),
            Answer(_chat.Requests[1].Messages, "c1").Text,
            StringComparison.Ordinal);
        Assert.Equal(new AgentUsage(200, 20, 0, 0, 0, 0), result.Usage!.Total);
    }

    /// <summary>The harness's own search for a loop's host, over <paramref name="fetch"/>, its pace and indexes beside the step.</summary>
    private DssHarness.Core.Web.Search.HarnessWebSearch Search(HarnessFetch fetch)
    {
        var files = new PhysicalFileSystem(DssHarness.Core.Platform.FilePermissionsFactory.Create());
        var indexes = new DssHarness.Core.Web.Index.WebIndexes(files, new DssHarness.Core.Web.Index.SitemapFill(files, fetch, TimeProvider.System, (_, _) => Task.CompletedTask), TimeProvider.System);
        var pace = new DssHarness.Core.Web.Search.WebSearchPace(files, () => Path.Combine(_step, "..", "pace.json"), TimeProvider.System, (_, _) => Task.CompletedTask, new DssHarness.Core.Execution.ProcessIdentity(new DssHarness.Core.Platform.HostPlatform()));
        var search = new DssHarness.Core.Web.Search.HarnessWebSearch(DssHarness.Core.Web.Search.WebSearchKinds.OfThisBuild, fetch, indexes, pace, files, TimeProvider.System);

        _opened.Add(search);
        _opened.Add(indexes);

        return search;
    }

    /// <summary>No request is sent once the step's budget is spent: an answer that spent it and needs a repair ends the run there.</summary>
    [Fact]
    public async Task NoRequestIsSent_OnceTheBudgetIsSpent()
    {
        var output = new AgentOutput("result", """{ "type": "object", "additionalProperties": false, "required": ["a"], "properties": { "a": { "type": "string" } } }""");
        _chat.Answer(FakeChat.Said("not json", FakeChat.Used(input: 1000)));

        var result = await Ran(Run(limits: Limits(budget: 0.001m), output: output));

        Assert.Equal((AgentRunStatus.BudgetSpent, "the step spent 0.00525 of its 0.001 USD budget"), (result.Status, result.Error));
        Assert.Single(_chat.Requests);
    }

    /// <summary>
    /// What a request that ended without its turn said it used is counted as an answer's is - one that failed, one gone
    /// silent past the stall bound, one the run left - in the run's usage and its cost, and once the budget is spent by
    /// it no request is sent again, a refused key's next among them.
    /// </summary>
    [Fact]
    public async Task WhatARequestWithoutItsTurnUsed_IsCounted_AndSpendsTheBudget()
    {
        _chat.Reply(Using(1000, new ChatPart.Failed(new ChatFailure(ChatFailureKind.Transient, "overloaded")))).Answer(FakeChat.Said("done"));

        var counted = await Ran(Run());

        Assert.Equal((AgentRunStatus.Completed, 1100, 10), (counted.Status, counted.Usage!.Total.InputTokens, counted.Usage.Total.OutputTokens));
        Assert.Equal(2, _events.All.OfType<UsageReported>().Count());
        Assert.Empty(_events.All.OfType<TurnRestarted>());

        var silent = new FakeChat();
        var clock = new TimerClock();
        silent.Reply((_, cancellationToken) => Silent(() => clock.Advance(TimeSpan.FromSeconds(1)), cancellationToken)).Answer(FakeChat.Said("done"));

        var stalled = await Ran(Run(limits: Limits(stallSeconds: 1)), loop: Loop(clock: clock), chat: silent);

        Assert.Equal((AgentRunStatus.Completed, 1100), (stalled.Status, stalled.Usage!.Total.InputTokens));

        var pausing = Run();
        var left = new FakeChat();
        left.Reply((_, cancellationToken) => Silent(() => pausing.Handoff.Ask(), cancellationToken)).Answer(FakeChat.Said("handed"));

        var handed = await Ran(pausing, chat: left);

        Assert.Equal((AgentRunStatus.HandedOff, 1100), (handed.Status, handed.Usage!.Total.InputTokens));

        var budgeted = new FakeChat();
        budgeted.Reply(Using(1000, new ChatPart.Failed(new ChatFailure(ChatFailureKind.Transient, "overloaded")))).Answer(FakeChat.Said("done"));

        var spent = await Ran(Run(limits: Limits(budget: 0.001m)), chat: budgeted);

        Assert.Equal((AgentRunStatus.BudgetSpent, "the step spent 0.005 of its 0.001 USD budget"), (spent.Status, spent.Error));
        Assert.Single(budgeted.Requests);

        var refused = new FakeChat();
        refused.Reply(Using(1000, new ChatPart.Failed(new ChatFailure(ChatFailureKind.KeyRefused, "invalid")))).Answer(FakeChat.Said("done"));

        var twoKeys = Run(limits: Limits(budget: 0.001m)) with { Credential = new AgentCredential(AgentAuth.ApiKey, [new AgentKey("WORK_KEY", "sk-1"), new AgentKey("SPARE_KEY", "sk-2")]) };

        Assert.Equal(AgentRunStatus.BudgetSpent, (await Ran(twoKeys, chat: refused)).Status);
        Assert.Single(refused.Requests);
        Assert.Empty(_events.All.OfType<FallbackStarted>());

        // Begins, says what it used, then says nothing more - doing what then says once it has said it.
        static async IAsyncEnumerable<ChatPart> Silent(Action? then, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            yield return new ChatPart.Began(FakeChat.Model);
            yield return new ChatPart.Used(FakeChat.Used(input: 1000, output: 0));
            then?.Invoke();
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }
    }

    /// <summary>
    /// A request whose usage spent the budget leaves the end to the loop's own order - a pause asked meanwhile outranks
    /// the budget - and the handoff turn's requests are sent whatever the budget says.
    /// </summary>
    [Fact]
    public async Task ABudgetSpentByAFailedRequest_KeepsTheLoopsOrder_AndTheHandoffTurnGoesOn()
    {
        var run = Run(limits: Limits(budget: 0.001m));
        _chat.Reply(Using(1000, new ChatPart.Failed(new ChatFailure(ChatFailureKind.Transient, "overloaded")))).Answer(FakeChat.Said("handed"));

        var paused = await Ran(run, sink: new Reacting(_events, @event => @event is UsageReported, () => run.Handoff.Ask()));

        Assert.Equal((AgentRunStatus.HandedOff, "handed"), (paused.Status, paused.Handoff!.Answer));

        var handing = Run(limits: Limits(budget: 0.001m));
        var chat = new FakeChat();
        chat.Answer(FakeChat.Calling(FakeChat.Used(input: 1000), View("c1", "a.txt")))
            .Reply(Using(1000, new ChatPart.Failed(new ChatFailure(ChatFailureKind.Transient, "overloaded"))))
            .Answer(FakeChat.Said("handed too"));

        var handed = await Ran(handing, chat: chat, sink: new Reacting(_events, @event => @event is UsageReported, () => handing.Handoff.Ask()));

        Assert.Equal((AgentRunStatus.HandedOff, "handed too", 3), (handed.Status, handed.Handoff!.Answer, chat.Requests.Count));

        // A key refused by the request whose usage spent the budget is never asked again, the handoff turn's among them.
        var refusing = Run(limits: Limits(budget: 0.001m)) with { Credential = new AgentCredential(AgentAuth.ApiKey, [new AgentKey("WORK_KEY", "sk-1"), new AgentKey("SPARE_KEY", "sk-2")]) };
        var refused = new FakeChat();
        refused.Reply(Using(1000, new ChatPart.Failed(new ChatFailure(ChatFailureKind.KeyRefused, "invalid")))).Answer(FakeChat.Said("handed with the next"));

        var next = await Ran(refusing, chat: refused, sink: new Reacting(new RecordedEvents(), @event => @event is UsageReported, () => refusing.Handoff.Ask()));

        Assert.Equal((AgentRunStatus.HandedOff, "SPARE_KEY"), (next.Status, refused.Requests[1].Key!.Name));
        Assert.Equal(["WORK_KEY"], next.KeysRefused);
    }

    /// <summary>
    /// The move a failed request planned as it spent the budget is said as the handoff turn's request takes it, and is a move
    /// like any other there: an entry its provider does not serve is passed over for the one after it. With no handoff asked
    /// no request follows, and no move is said. Red where the move is not kept for the handoff turn, or is taken unsaid
    /// (ToolLoop.SendAsync).
    /// </summary>
    /// <param name="pausing">Whether the run is asked for its handoff meanwhile.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AMovePlannedAsTheBudgetWasSpent_IsSaidWhereTheHandoffTurnTakesIt_PastAnEntryNotServed(bool pausing)
    {
        var run = Run(limits: Limits(budget: 0.001m)) with
        {
            Credential = new AgentCredential(AgentAuth.ApiKey, [new AgentKey("WORK_KEY", "sk-1"), new AgentKey("SPARE_KEY", "sk-2"), new AgentKey("LAST_KEY", "sk-3")]),
        };
        _chat
            .Reply(Using(1000, new ChatPart.Failed(new ChatFailure(ChatFailureKind.KeyRefused, "invalid"))))
            .Fail(new ChatFailure(ChatFailureKind.Unserved, "the model is not given this organization"))
            .Answer(FakeChat.Said("handed with the last"));

        var result = await Ran(run, sink: new Reacting(_events, @event => pausing && @event is UsageReported, () => run.Handoff.Ask()));
        var moves = _events.All.OfType<FallbackStarted>().Select(moved => (moved.FromKey, moved.ToKey));

        if (!pausing)
        {
            Assert.Equal(AgentRunStatus.BudgetSpent, result.Status);
            Assert.Single(_chat.Requests);
            Assert.Empty(moves);
            return;
        }

        Assert.Equal((AgentRunStatus.HandedOff, "handed with the last"), (result.Status, result.Handoff!.Answer));
        Assert.Equal(["WORK_KEY", "SPARE_KEY", "LAST_KEY"], _chat.Requests.Select(request => request.Key!.Name));
        Assert.Equal([("WORK_KEY", "SPARE_KEY"), ("WORK_KEY", "LAST_KEY")], moves);
        Assert.Equal(new FallbackPassedOver(FakeChat.Model, "the model is not given this organization", Unserved: true, Provider: "anthropic", Client: "claude-api", Key: "SPARE_KEY"), Assert.Single(_events.All.OfType<FallbackPassedOver>()));
    }

    /// <summary>
    /// A declined turn's move is taken only where a turn follows it: none does once that turn spent the budget or was the
    /// last the run may take, so no move is said and nothing stands on a model never asked; a handoff turn takes it, says it,
    /// and sends no credit, for the handoff's question makes its request another than the declined one. Red where the move is
    /// taken as it is planned (ToolLoop.LoopAsync), and where the credit goes with it (ToolLoop.Redeemable).
    /// </summary>
    /// <param name="bound">What the declined turn spent.</param>
    /// <param name="pausing">Whether the run is asked for its handoff meanwhile.</param>
    [Theory]
    [InlineData("budget", false)]
    [InlineData("budget", true)]
    [InlineData("turns", false)]
    public async Task ADeclinedTurnsMove_IsTakenOnlyWhereATurnFollows(string bound, bool pausing)
    {
        const string Next = "claude-opus-4-8";
        var run = Run(limits: bound == "budget" ? Limits(budget: 0.001m) : Limits(maxTurns: 1)) with { Fallback = [Entry(Next, "anthropic")] };
        _chat
            .Answer(FakeChat.Said("no", FakeChat.Used(input: 1000), stop: ChatStop.Declined, category: "cyber") with { Credit = new AgentFallbackCredit("tok-1", PrefillClaim: false) })
            .Answer(FakeChat.Said("handed", model: Next));

        var result = await Ran(run, sink: new Reacting(_events, @event => pausing && @event is UsageReported, () => run.Handoff.Ask()));
        var moves = _events.All.OfType<FallbackStarted>().ToList();

        if (!pausing)
        {
            Assert.Equal(bound == "budget" ? AgentRunStatus.BudgetSpent : AgentRunStatus.MaxTurns, result.Status);
            Assert.Single(_chat.Requests);
            Assert.Empty(moves);
            return;
        }

        Assert.Equal((AgentRunStatus.HandedOff, "handed"), (result.Status, result.Handoff!.Answer));
        Assert.Equal([FakeChat.Model, Next], _chat.Requests.Select(request => request.Model));
        Assert.Null(_chat.Requests[1].CreditToken);
        Assert.Equal((FakeChat.Model, Next, false), (Assert.Single(moves).FromModel, moves[0].ToModel, moves[0].CreditAsked));
    }

    /// <summary>
    /// No credit goes with a request changed to say the envelope in words, which the next model refused as a schema earlier
    /// in the client's life, and the move says none is asked. Red where the format's change is not looked at
    /// (ToolLoop.Redeemable).
    /// </summary>
    [Fact]
    public async Task ACredit_GoesNotWithARequestWhoseEnvelopeIsSaidInWords()
    {
        const string Next = "claude-opus-4-8";
        var loop = Loop();
        var answer = Envelopes.Text("""{ "a": "x" }""");
        var refusing = new FakeChat().Fail(new ChatFailure(ChatFailureKind.SchemaRefused, "too large")).Answer(FakeChat.Said(answer, model: Next));
        Assert.Equal(AgentRunStatus.Completed, (await Ran(Run(output: Schema) with { Model = Next }, OfModel(Next), loop, refusing, new RecordedEvents())).Status);
        _chat
            .Answer(FakeChat.Said("no", stop: ChatStop.Declined) with { Credit = new AgentFallbackCredit("tok-1", PrefillClaim: false) })
            .Answer(FakeChat.Said(answer, model: Next));

        var result = await Ran(Run(output: Schema) with { Fallback = [Entry(Next, "anthropic")] }, loop: loop);

        Assert.Equal((AgentRunStatus.Completed, (string?)null, (string?)null), (result.Status, _chat.Requests[1].Schema, _chat.Requests[1].CreditToken?.Token));
        Assert.False(Assert.Single(_events.All.OfType<FallbackStarted>()).CreditAsked);
    }

    /// <summary>
    /// An answer paused, then cut off at its length, then ended is every piece of it, each once, in order. Red where the
    /// paused piece is left out of what is stored, or kept to be said again (ToolLoop.GoesOnAsync).
    /// </summary>
    [Fact]
    public async Task AnAnswerPausedThenCutOff_IsEveryPieceOnce()
    {
        _chat.Answer(FakeChat.Said("a ", stop: ChatStop.Paused)).Answer(FakeChat.CutOff("b ")).Answer(FakeChat.Said("c"));

        var result = await Ran(Run());

        Assert.Equal((AgentRunStatus.Completed, "a b c"), (result.Status, result.FinalText));
    }

    /// <summary>
    /// An answer the provider tells apart from a turn's text is the whole of it: a piece it paused before that answer, left
    /// unfinished, is no part of it. Red where the paused piece is joined to it (ToolLoop.Said).
    /// </summary>
    [Fact]
    public async Task ATurnsAnswerSaidApartFromItsText_AfterAPausedPiece_IsTheWholeAnswer()
    {
        var answer = Envelopes.Text("""{ "a": "x" }""");
        _chat
            .Answer(FakeChat.Said("{\"notes\":", stop: ChatStop.Paused))
            .Answer(FakeChat.Said("{\"notes\":" + answer) with { Answer = answer });

        var result = await Ran(Run(output: Schema));

        Assert.Equal((AgentRunStatus.Completed, """{"a":"x"}""", 2), (result.Status, result.StructuredOutput, _chat.Requests.Count));
    }

    /// <summary>
    /// A failed request's usage that cannot be priced under a budget ends the run saying so, unless the failure ends it
    /// otherwise: the failure's own end outranks it.
    /// </summary>
    [Fact]
    public async Task AFailedRequestsUncountableUsage_EndsTheRun_UnlessItsFailureDoes()
    {
        var searched = new AgentUsage(100, 0, 0, 0, 0, 1);
        _chat.Reply(Used(searched, new ChatPart.Failed(new ChatFailure(ChatFailureKind.Transient, "overloaded"))));

        var uncounted = await Ran(Run(limits: Limits(budget: 5m)));

        Assert.Equal(AgentRunStatus.Failed, uncounted.Status);
        Assert.StartsWith("the step's cost cannot be counted against its budget:", uncounted.Error, StringComparison.Ordinal);

        var full = new FakeChat();
        full.Reply(Used(searched, new ChatPart.Failed(new ChatFailure(ChatFailureKind.ContextFull, "prompt is too long"))));

        var exhausted = await Ran(Run(limits: Limits(budget: 5m)), chat: full);

        Assert.Equal((AgentRunStatus.ContextExhausted, 100), (exhausted.Status, exhausted.Usage!.Total.InputTokens));

        var fatal = new FakeChat();
        fatal.Reply(Used(FakeChat.Used(input: 300, output: 0), new ChatPart.Failed(new ChatFailure(ChatFailureKind.Fatal, "no"))));

        var failed = await Ran(Run(), chat: fatal);

        Assert.Equal((AgentRunStatus.Failed, 300), (failed.Status, failed.Usage!.Total.InputTokens));

        // A request the run left is left whatever its cost: the handoff goes on, its cost said missing where the run ends.
        var pausing = Run(limits: Limits(budget: 5m));
        var left = new FakeChat();
        left.Reply((_, cancellationToken) => SaidThenSilent(searched, () => pausing.Handoff.Ask(), cancellationToken)).Answer(FakeChat.Said("handed"));

        var handed = await Ran(pausing, chat: left);

        Assert.Equal((AgentRunStatus.HandedOff, "handed"), (handed.Status, handed.Handoff!.Answer));
        Assert.NotNull(handed.Usage!.Cost!.MissingPrice);

        static async IAsyncEnumerable<ChatPart> SaidThenSilent(AgentUsage usage, Action then, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            yield return new ChatPart.Began(FakeChat.Model);
            yield return new ChatPart.Used(usage);
            then();
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }
    }

    /// <summary>A step whose time and budget have both run out ends past its time: the time is said before the budget.</summary>
    [Fact]
    public async Task TheStepsTime_OutranksItsBudget()
    {
        _chat.Answer(FakeChat.Calling(FakeChat.Used(input: 1000), View("c1", "a.txt")));
        Write("a.txt", "alpha");

        var clock = new LateTimers();

        var result = await Ran(
            Run(limits: Limits(budget: 0.001m, maxDuration: TimeSpan.FromMilliseconds(200))),
            loop: Loop(clock: clock),
            sink: new Reacting(_events, @event => @event is UsageReported, () => clock.Advance(TimeSpan.FromMilliseconds(600))));

        Assert.Equal(AgentRunStatus.TimedOut, result.Status);
        Assert.Single(_chat.Requests);
    }

    /// <summary>A reply that begins, says it used <paramref name="input"/> tokens in, and then ends as <paramref name="last"/> says.</summary>
    private static ChatPart[] Using(long input, ChatPart last) => Used(FakeChat.Used(input: input, output: 0), last);

    /// <summary>A reply that begins, says it used <paramref name="usage"/>, and then ends as <paramref name="last"/> says.</summary>
    private static ChatPart[] Used(AgentUsage usage, ChatPart last) => [new ChatPart.Began(FakeChat.Model), new ChatPart.Used(usage), last];

    /// <summary>
    /// An answer heard of within the stall bound is never stalled, however long it takes: what the provider says of no
    /// part - its keep-alive among it - is the answer heard.
    /// </summary>
    [Fact]
    public async Task AnAnswerHeardOf_IsNeverStalled()
    {
        var clock = new TimerClock();
        _chat.Reply((_, cancellationToken) => Heard(FakeChat.Said("done"), clock, cancellationToken));

        var result = await Ran(Run(limits: Limits(stallSeconds: 1)), loop: Loop(clock: clock));

        Assert.Equal((AgentRunStatus.Completed, "done"), (result.Status, result.FinalText));
        Assert.Single(_chat.Requests);
        Assert.Empty(_events.All.OfType<WaitingToRetry>());

        // Heard of after each 400 ms of the clock, five times: two seconds in all, never one without a part.
        static async IAsyncEnumerable<ChatPart> Heard(ChatTurn turn, TimerClock clock, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            yield return new ChatPart.Began(turn.Model);

            for (var at = 0; at < 5; at++)
            {
                await clock.AdvanceAsync(TimeSpan.FromMilliseconds(400));
                cancellationToken.ThrowIfCancellationRequested();
                yield return new ChatPart.Heard();
            }

            yield return new ChatPart.Answered(turn);
        }
    }

    /// <summary>
    /// An answer cut off at its length while its request held it to a schema is never nudged on - the answer to a nudge is
    /// held to the schema too, a whole object of its own, which joined to the first is no JSON - but thrown away and asked
    /// again with room to grow, as one cut off while it called a tool is, and cut at the most it ends the run truncated.
    /// </summary>
    [Fact]
    public async Task AnAnswerToASchemaCutOff_IsThrownAway_AndAskedAgainWithRoomToGrow()
    {
        // Answered again, the API writes the object whole, as it writes every answer to the schema.
        _chat.Answer(FakeChat.CutOff("""{ "notes": "n", "output": { "a": """)).Answer(FakeChat.Said(Envelopes.Text("""{ "a": "x" }""")));

        var result = await Ran(Run(output: Schema));

        Assert.Equal((AgentRunStatus.Completed, """{"a":"x"}""", 1), (result.Status, result.StructuredOutput, result.Turns));
        Assert.Equal([16000L, 32000L], _chat.Requests.Select(request => request.MaxOutputTokens));
        Assert.Equal([FakeChat.User(Asked)], _chat.Requests[1].Messages);
        Assert.Equal($"the answer was cut off at 16000 tokens {ToolLoop.WhileHeld}; asked again with room for 32000", Assert.Single(_events.All.OfType<TurnRestarted>()).Why);
        Assert.DoesNotContain(_events.All.OfType<MessageSent>(), sent => sent.Which == AgentMessageKind.Continue);
        Assert.Empty(_events.All.OfType<OutputRepair>());
        Assert.Equal([["user", "assistant"]], File.ReadAllLines(Path.Combine(_sessions, result.Session!, StoredConversation.ConversationFileName)).Select(Roles));

        var chat = new FakeChat();
        chat.Answer(FakeChat.CutOff("{")).Answer(FakeChat.CutOff("{")).Answer(FakeChat.CutOff("{"));

        var cut = await Ran(Run(output: Schema), chat: chat);

        Assert.Equal((AgentRunStatus.Truncated, $"the answer was cut off at 64000 tokens {ToolLoop.WhileHeld}, the most a reply of 'claude-opus-5-5' holds"), (cut.Status, cut.Error));
    }

    /// <summary>
    /// On a provider whose wire holds no answer to a schema, an answer asked as every other is held to nothing - its
    /// cut-off nudged on, the pieces one answer - and one asked for in JSON alone is held: its cut-off thrown away and asked
    /// again with room to grow.
    /// </summary>
    [Fact]
    public async Task AnAnswerAskedInJsonAloneCutOff_IsAskedAgain_AndOneAskedAsAnyOther_IsNudgedOn()
    {
        var chat = new FakeChat { SendsSchema = false };
        chat.Answer(FakeChat.CutOff("""{ "notes": "n", "output": { "a": """))
            .Answer(FakeChat.Said(""" 1 }, "assumptions": [] }"""))
            .Answer(FakeChat.Said("not json"))
            .Answer(FakeChat.CutOff("{"))
            .Answer(FakeChat.Said(Envelopes.Text("""{ "a": "x" }""")));

        var result = await Ran(Run(output: Schema), chat: chat);

        Assert.Equal((AgentRunStatus.Completed, """{"a":"x"}"""), (result.Status, result.StructuredOutput));
        Assert.Equal([false, false, false, true, true], chat.Requests.Select(request => request.JsonAlone));
        Assert.Equal([16000L, 16000L, 16000L, 16000L, 32000L], chat.Requests.Select(request => request.MaxOutputTokens));
        Assert.Equal(["$.output.a: 1 is not a string"], _events.All.OfType<OutputRepair>().First().Problems);
        Assert.Equal($"the answer was cut off at 16000 tokens {ToolLoop.WhileHeld}; asked again with room for 32000", Assert.Single(_events.All.OfType<TurnRestarted>()).Why);
        Assert.Equal(1, _events.All.OfType<MessageSent>().Count(sent => sent.Which == AgentMessageKind.Continue));
    }

    /// <summary>
    /// A message written while the agent's answer was makes one more turn, which counts against the step's turns: of two a
    /// step may take, the second is the message's, so one written while that turn's answer was makes none - the answer
    /// stands, as at any last turn (AMessagePostedAtTheLastTurn_IsLeftUntaken_AndTheRunEndsAsItsTurnsLetIt), and the message
    /// is given back. Red where a message's turn is not counted, a third then asked.
    /// </summary>
    [Fact]
    public async Task TheTurnAMessageMakes_CountsAgainstTheStepsTurns()
    {
        var run = Run(limits: Limits(maxTurns: 2));
        _chat.Reply((_, _) => PostingThenAnswering(run, FakeChat.Said("my answer")));
        _chat.Reply((_, _) => PostingThenAnswering(run, FakeChat.Said("my second answer"), posted: "it changed again"));

        var result = await Ran(run);

        Assert.Equal((AgentRunStatus.Completed, 2, "my second answer"), (result.Status, result.Turns, result.FinalText));
        Assert.Equal(2, _chat.Requests.Count);
        run.Messages.Close();
        Assert.Equal(["it changed again"], run.Messages.Untaken.Select(message => message.Text));
    }

    /// <summary>
    /// The handoff's question is said after what the engine tells the agent first; a message posted while the agent is
    /// asked is never given it, and its answer cut off at its length is read whole.
    /// </summary>
    [Fact]
    public async Task TheHandoffsQuestion_FollowsItsLead_AndItsAnswerIsReadWhole()
    {
        var run = Run();
        run.Handoff.Ask("the plan changed", lead: "Your work item was withdrawn.");
        run.Messages.Post("too late");
        _chat.Answer(FakeChat.CutOff("done: a; ")).Answer(FakeChat.Said("left: b"));

        var result = await Ran(run);

        Assert.Equal((AgentRunStatus.HandedOff, "done: a; left: b"), (result.Status, result.Handoff!.Answer));
        Assert.Equal(new HandoffAsked("the plan changed", TimeSpan.FromSeconds(30)), Assert.Single(_events.All.OfType<HandoffAsked>()));
        Assert.Equal([FakeChat.User(Asked), FakeChat.User($"Your work item was withdrawn.\n\n{AgentHandoffSignal.Prompt}")], _chat.Requests[0].Messages);
        Assert.DoesNotContain(_chat.Requests.SelectMany(request => request.Messages), message => message.Contains("too late", StringComparison.Ordinal));
        Assert.DoesNotContain(_events.All.OfType<MessageSent>(), sent => sent.Which == AgentMessageKind.PlanUpdate);
        Assert.Equal(AgentMessageKind.Continue, _events.All.OfType<MessageSent>().Last().Which);
    }

    /// <summary>A handoff turn is held to its bound alone: the step's time passing while the agent answers cuts nothing.</summary>
    [Fact]
    public async Task AHandoffTurn_IsHeldToItsBoundAlone()
    {
        var clock = new TimerClock();
        var run = Run(limits: Limits(maxDuration: TimeSpan.FromMilliseconds(200)));
        run.Handoff.Ask();
        _chat.Reply((_, cancellationToken) => Late(FakeChat.Said("handed"), clock, TimeSpan.FromMilliseconds(600), cancellationToken));

        var result = await Ran(run, loop: Loop(clock: clock));

        Assert.Equal((AgentRunStatus.HandedOff, "handed"), (result.Status, result.Handoff!.Answer));
    }

    /// <summary>What the provider says of a request beside its answer is told as a notice; a part no provider streams is a defect, which fails the run.</summary>
    [Fact]
    public async Task AProvidersNotice_IsTold_AndAPartItCannotStream_FailsTheRun()
    {
        _chat.Reply(new ChatPart.Began(FakeChat.Model), new ChatPart.Notice("cleared 3 tool results"), new ChatPart.Answered(FakeChat.Said("ok")));

        Assert.Equal(AgentRunStatus.Completed, (await Ran(Run())).Status);
        Assert.Contains(_events.All.OfType<Notice>(), notice => notice.Text == "cleared 3 tool results");

        var chat = new FakeChat();
        chat.Reply(new Strange());

        var defect = await Assert.ThrowsAsync<InvalidOperationException>(() => Loop().RunAsync(Run(), _events, chat, Terms(), Token));
        Assert.Equal("'Strange' is no part a provider streams.", defect.Message);
    }

    /// <summary>
    /// An answer gone on from is let go once the agent calls a tool: its pieces are no part of a later answer, and the
    /// nudges that asked for them no part of a later streak.
    /// </summary>
    [Fact]
    public async Task AnAnswerGoneOnFrom_IsLetGoOnceItCallsATool()
    {
        Write("a.txt", "alpha");
        _chat.Answer(FakeChat.CutOff("a ")).Answer(FakeChat.Calling(View("c1", "a.txt")))
            .Answer(FakeChat.CutOff("b ")).Answer(FakeChat.Calling(View("c2", "a.txt")))
            .Answer(FakeChat.CutOff("c ")).Answer(FakeChat.Said("d"));

        var result = await Ran(Run());

        Assert.Equal((AgentRunStatus.Completed, "c d"), (result.Status, result.FinalText));
    }

    /// <summary>
    /// An answer that needed a repair may itself be cut off and nudged on, where its request held it to no schema: the
    /// nudges of the answer before are let go with it.
    /// </summary>
    [Fact]
    public async Task AnAnswerAfterARepair_MayBeNudgedOnAgain()
    {
        // JSON that does not read is asked again as every answer is, never in JSON alone.
        var chat = new FakeChat { SendsSchema = false };
        chat.Answer(FakeChat.CutOff("""{"a":""")).Answer(FakeChat.CutOff("1")).Answer(FakeChat.Said("}"))
            .Answer(FakeChat.CutOff("""{ "notes": "n", "output": { "a": """)).Answer(FakeChat.Said(""" "b" }, "assumptions": [] }"""));

        var result = await Ran(Run(output: Schema), chat: chat);

        Assert.Equal((AgentRunStatus.Completed, """{"a":"b"}"""), (result.Status, result.StructuredOutput));
        Assert.Single(_events.All.OfType<OutputRepair>());
        Assert.Equal(3, _events.All.OfType<MessageSent>().Count(sent => sent.Which == AgentMessageKind.Continue));
    }

    /// <summary>A rate limit that names no wait is waited out by the doubled wait, held to the longest: the service asked for nothing past it.</summary>
    [Fact]
    public async Task ARateLimitNamingNoWait_IsWaitedOut_HeldToTheLongest()
    {
        var limited = new ChatFailure(ChatFailureKind.RateLimited, "slow down");
        _chat.Fail(limited).Fail(limited).Fail(limited).Answer(FakeChat.Said("ok"));

        var result = await Ran(Run(), Terms(maxRetryWait: TimeSpan.FromSeconds(3)));

        Assert.Equal((AgentRunStatus.Completed, 3), (result.Status, result.Retries));
        Assert.Equal([TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(3)], _waits);
    }

    /// <summary>Each wait takes off what the jitter gives it, up to a quarter.</summary>
    [Fact]
    public async Task EachWait_TakesOffWhatTheJitterGives()
    {
        _chat.Fail(new ChatFailure(ChatFailureKind.Transient, "down")).Fail(new ChatFailure(ChatFailureKind.Transient, "down")).Answer(FakeChat.Said("ok"));

        await Ran(Run(), loop: Loop(jitter: () => 1));

        Assert.Equal([TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(3)], _waits);
    }

    /// <summary>A stream that ends before its turn did is a failure part way: what it wrote is thrown away, and the request asked again.</summary>
    [Fact]
    public async Task AStreamThatEndsBeforeItsTurn_IsAskedAgain()
    {
        _chat.Reply(new ChatPart.Began(FakeChat.Model), new ChatPart.Text("half")).Answer(FakeChat.Said("ok"));

        var result = await Ran(Run());

        Assert.Equal((AgentRunStatus.Completed, 1), (result.Status, result.Retries));
        Assert.Equal("the answer failed part way: the answer ended before its turn did", Assert.Single(_events.All.OfType<TurnRestarted>()).Why);
    }

    /// <summary>The bound on silence is the longest the answer may go without a part: an answer slower than it in all, but never silent that long, is read whole.</summary>
    [Fact]
    public async Task TheBoundOnSilence_RunsFromEachPart()
    {
        var clock = new TimerClock();
        _chat.Reply((_, cancellationToken) => Slowly(FakeChat.Said("abcd"), clock, TimeSpan.FromMilliseconds(400), cancellationToken));

        var result = await Ran(Run(limits: Limits(stallSeconds: 1)), loop: Loop(clock: clock));

        Assert.Equal((AgentRunStatus.Completed, "abcd", 0), (result.Status, result.FinalText, result.Retries));
    }

    /// <summary>
    /// A file the agent writes is counted and named in the result among the files it wrote, and one it only reads among the
    /// files it touched alone - each once, though one is read, then written twice. Red where the tool runtime's one list of
    /// paths is the files written too (AgentToolTally, AgentFilesTouched).
    /// </summary>
    [Fact]
    public async Task AFileTheAgentWrites_IsCountedAndNamed_ApartFromOneItOnlyReads()
    {
        File.WriteAllText(Path.Combine(_worktree, "only-read.txt"), "r");
        _chat.Answer(FakeChat.Calling(
            View("c1", "only-read.txt"),
            FakeChat.Call("c2", AgentTools.CreateFile, ("path", "made.txt"), ("content", "y")),
            View("c3", "made.txt"),
            FakeChat.Call("c4", AgentTools.CreateFile, ("path", "made.txt"), ("content", "x"), ("overwrite", true)))).Answer(FakeChat.Said("done"));

        var result = await Ran(Run());

        Assert.Equal((AgentRunStatus.Completed, 2), (result.Status, result.FilesWritten));
        Assert.Equal(["made.txt", "only-read.txt"], result.Files.Select(Path.GetFileName));
        Assert.Equal(["made.txt"], result.Written.Select(Path.GetFileName));
        Assert.Equal("x", File.ReadAllText(Path.Combine(_worktree, "made.txt")));
    }

    /// <summary>
    /// An answer that says nothing and calls nothing is never stored - an empty message is no history a provider takes - and
    /// what was sent before it stays to be sent.
    /// </summary>
    [Fact]
    public async Task AnAnswerThatSaysNothing_IsNeverStored()
    {
        _chat.Answer(FakeChat.Said(string.Empty)).Answer(FakeChat.Said(Envelopes.Text("""{ "a": "x" }""")));

        var result = await Ran(Run(output: Schema));

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal(["user", "user"], _chat.Requests[1].Messages.Select(message => JsonNode.Parse(message)!["role"]!.GetValue<string>()));
        Assert.Equal([["user"], ["user", "assistant"]], File.ReadAllLines(Path.Combine(_sessions, result.Session!, StoredConversation.ConversationFileName)).Select(Roles));

        Write("a.txt", "alpha");
        var chat = new FakeChat();
        chat.Answer(FakeChat.Calling(View("c1", "a.txt"))).Answer(FakeChat.Said(string.Empty));

        var quiet = await Ran(Run(), chat: chat);

        Assert.Equal((AgentRunStatus.Completed, string.Empty), (quiet.Status, quiet.FinalText));
        Assert.Single(File.ReadAllLines(Path.Combine(_sessions, quiet.Session!, StoredConversation.ConversationFileName)));
    }

    /// <summary>
    /// What a run says of a secret is masked wherever it says it - a refusal and a failure as they are told, each part of
    /// an answer as it streams, the answer whole, how the run ended, and a handoff - and every message the engine sends is
    /// masked as its system prompt is, the step's prompt and a message to an agent at work among them: the agent is never
    /// told a secret, and the stored conversation never holds one the engine wrote.
    /// </summary>
    [Fact]
    public async Task ASecretTheProviderEchoes_IsMaskedWhereverTheRunSaysIt()
    {
        var run = Run() with { Mask = new Masking("sk-1"), Credential = new AgentCredential(AgentAuth.ApiKey, [new AgentKey("WORK_KEY", "sk-1"), new AgentKey("SPARE_KEY", "sk-2")]) };
        run = run with { SystemPrompt = "system sk-1", UserPrompt = "the task sk-1" };
        _chat.Fail(new ChatFailure(ChatFailureKind.KeyRefused, "refused sk-1"))
            .Fail(new ChatFailure(ChatFailureKind.Transient, "down sk-1"))
            .Fail(new ChatFailure(ChatFailureKind.Transient, "cut sk-1"), written: "half")
            .Reply(new ChatPart.Began(FakeChat.Model), new ChatPart.Text("text sk-1"), new ChatPart.Thinking("think sk-1"), new ChatPart.Notice("notice sk-1"), new ChatPart.CallInput("c0", "input sk-1"), new ChatPart.Answered(FakeChat.Said("final sk-1") with { Thinking = "deep sk-1" }));

        var result = await Ran(run);

        Assert.Equal((AgentRunStatus.Completed, "final ***"), (result.Status, result.FinalText));
        Assert.Equal("key refused: the provider refused WORK_KEY: refused ***", Assert.Single(_events.All.OfType<FallbackStarted>()).Why);
        Assert.Equal(["down ***", "cut ***"], _events.All.OfType<WaitingToRetry>().Select(waiting => waiting.Cause));
        Assert.Equal("the answer failed part way: cut ***", Assert.Single(_events.All.OfType<TurnRestarted>()).Why);
        Assert.Equal("system ***", _chat.Requests[0].System);
        Assert.Equal("the task ***", Assert.Single(_events.All.OfType<MessageSent>(), sent => sent.Which == AgentMessageKind.FirstPrompt).Text);
        Assert.All(_chat.Requests, request => Assert.Equal([FakeChat.User("the task ***")], request.Messages));
        var stored = File.ReadAllText(Path.Combine(_sessions, result.Session!, StoredConversation.ConversationFileName));
        Assert.StartsWith($"[{FakeChat.User("the task ***")},", stored, StringComparison.Ordinal);
        Assert.DoesNotContain("the task sk-1", stored, StringComparison.Ordinal);
        Assert.Equal(["half", "text ***"], _events.All.OfType<TextDelta>().Select(delta => delta.Text));
        Assert.Equal("think ***", Assert.Single(_events.All.OfType<ThinkingDelta>()).Text);
        Assert.Contains(_events.All.OfType<Notice>(), notice => notice.Text == "notice ***");
        Assert.Equal(new ToolCallInputDelta("c0", "input ***"), Assert.Single(_events.All.OfType<ToolCallInputDelta>()));
        Assert.Equal(("final ***", "deep ***"), (Assert.Single(_events.All.OfType<AssistantMessage>()).Text, _events.All.OfType<AssistantMessage>().Single().Thinking));

        var failing = new FakeChat();
        failing.Fail(new ChatFailure(ChatFailureKind.Fatal, "boom sk-1"));

        Assert.Equal("boom ***", (await Ran(run, chat: failing)).Error);

        var handing = Run() with { Mask = new Masking("sk-1") };
        handing.Handoff.Ask();
        var answering = new FakeChat();
        answering.Answer(FakeChat.Said("handed sk-1"));

        Assert.Equal("handed ***", (await Ran(handing, chat: answering)).Handoff!.Answer);

        var structured = new FakeChat();
        structured.Answer(FakeChat.Said(Envelopes.Text("""{ "a": "sk-1" }""")));

        Assert.Equal("""{"a":"***"}""", (await Ran(Run(output: Schema) with { Mask = new Masking("sk-1") }, chat: structured)).StructuredOutput);

        var telling = Run() with { Mask = new Masking("sk-1") };
        var told = new FakeChat();
        told.Reply((_, _) => PostingThenAnswering(telling, FakeChat.Said("my answer"), "the plan sk-1")).Answer(FakeChat.Said("done"));
        var heard = new RecordedEvents();

        Assert.Equal(AgentRunStatus.Completed, (await Ran(telling, chat: told, sink: heard)).Status);
        Assert.Equal(FakeChat.User("the plan ***"), told.Requests[1].Messages[^1]);
        Assert.Equal("the plan ***", Assert.Single(heard.All.OfType<MessageSent>(), sent => sent.Which == AgentMessageKind.PlanUpdate).Text);
    }

    /// <summary>
    /// A handoff is what the answer says: the notes of an answer held to a schema, else the answer whole - its text where
    /// the step has no schema - and an answer that says nothing is asked again.
    /// </summary>
    [Theory]
    [InlineData("blank", "ok", 2)]
    [InlineData("notes", "done: a", 1)]
    [InlineData("blankNotes", "x", 2)]
    [InlineData("noSchema", """{"notes":"x"}""", 1)]
    public async Task AHandoff_IsWhatTheAnswerSays_AndOneThatSaysNothingIsAskedAgain(string kind, string handed, int asked)
    {
        var run = Run(output: kind is "notes" or "blankNotes" ? Schema : null);
        run.Handoff.Ask();
        _ = kind switch
        {
            "blank" => _chat.Answer(FakeChat.Said("  ")).Answer(FakeChat.Said("ok")),
            "notes" => _chat.Answer(FakeChat.Said("""{"notes":"done: a"}""")),
            "blankNotes" => _chat.Answer(FakeChat.Said("""{"notes":""}""")).Answer(FakeChat.Said("""{"notes":"x"}""")),
            _ => _chat.Answer(FakeChat.Said("""{"notes":"x"}""")),
        };

        var result = await Ran(run);

        Assert.Equal((AgentRunStatus.HandedOff, handed), (result.Status, result.Handoff!.Answer));
        Assert.Equal(asked, _events.All.OfType<MessageSent>().Count(sent => sent.Which == AgentMessageKind.HandoffQuestion));
    }

    /// <summary>A handoff turn that ends otherwise than with an answer hands off with none, saying how it ended.</summary>
    [Theory]
    [InlineData("failed", "the handoff turn ended Failed: boom")]
    [InlineData("wrong", "the handoff turn ended WrongModel: the step asked for 'claude-opus-5-5' and its turn 1 was written by 'claude-sonnet-5-5'; a step's model is its configuration's and the engine's to choose, and neither chose this one")]
    [InlineData("wrongLate", "the handoff turn ended WrongModel: the step asked for 'claude-opus-5-5' and its turn 1 was written by 'claude-sonnet-5-5'; a step's model is its configuration's and the engine's to choose, and neither chose this one")]
    [InlineData("declined", "the handoff turn ended Refused: the model declined the request (cyber): no")]
    [InlineData("stuck", "the handoff turn ended Truncated: the answer was cut off at its length 3 times in a row, at 16000 tokens")]
    public async Task AHandoffTurnThatEnds_HandsOffWithNone_SayingHow(string kind, string why)
    {
        var run = Run();
        run.Handoff.Ask();
        _ = kind switch
        {
            "failed" => _chat.Fail(new ChatFailure(ChatFailureKind.Fatal, "boom")),
            "wrong" => _chat.Answer(FakeChat.Said("x", model: "claude-sonnet-5-5")),
            "wrongLate" => _chat.Reply(new ChatPart.Answered(FakeChat.Said("x", model: "claude-sonnet-5-5"))),
            "declined" => _chat.Answer(FakeChat.Said("no", stop: ChatStop.Declined, category: "cyber")),
            _ => _chat.Answer(FakeChat.CutOff("x")).Answer(FakeChat.CutOff("y")).Answer(FakeChat.CutOff("z")),
        };

        var result = await Ran(run);

        Assert.Equal((AgentRunStatus.HandedOff, null, why), (result.Status, result.Handoff!.Answer, result.Handoff.WhyNone));
    }

    /// <summary>The pieces of a handoff answer cut off at its length are one answer: they never use up the answers the handoff may take.</summary>
    [Fact]
    public async Task ThePiecesOfAHandoffAnswer_AreOneAnswer()
    {
        Write("a.txt", "alpha");
        var run = Run();
        run.Handoff.Ask();
        _chat.Answer(FakeChat.Calling(View("c1", "a.txt"))).Answer(FakeChat.CutOff("x ")).Answer(FakeChat.CutOff("y ")).Answer(FakeChat.Said("z"));

        var result = await Ran(run);

        Assert.Equal((AgentRunStatus.HandedOff, "x y z"), (result.Status, result.Handoff!.Answer));
    }

    /// <summary>A handoff answer gone on from is let go once the agent calls a tool: the handoff is the answer that follows.</summary>
    [Fact]
    public async Task AHandoffAnswerGoneOnFrom_IsLetGoOnceItCallsATool()
    {
        Write("a.txt", "alpha");
        var run = Run();
        run.Handoff.Ask();
        _chat.Answer(FakeChat.CutOff("x ")).Answer(FakeChat.Calling(View("c1", "a.txt"))).Answer(FakeChat.Said("z"));

        var result = await Ran(run);

        Assert.Equal((AgentRunStatus.HandedOff, "z"), (result.Status, result.Handoff!.Answer));
    }

    /// <summary>
    /// The handoff turn goes on through its own pauses, and leaves behind what the provider paused of the turn it
    /// abandoned: the handoff is the handoff turn's answer alone.
    /// </summary>
    [Fact]
    public async Task APausedTurnAbandonedForAHandoff_LeavesItsPiecesBehind()
    {
        var run = Run();
        var paused = FakeChat.Said("a", stop: ChatStop.Paused);

        for (var each = 0; each < 9; each++)
        {
            _chat.Answer(paused);
        }

        _chat.Hang(whenHanging: () => run.Handoff.Ask()).Answer(paused).Answer(FakeChat.Said("handed"));

        var result = await Ran(run);

        Assert.Equal((AgentRunStatus.HandedOff, "ahanded"), (result.Status, result.Handoff!.Answer));
    }

    /// <summary>
    /// An answer cut off before it wrote anything - its room spent on thinking - is thrown away and asked again with room
    /// to grow, never nudged on: there is nothing to go on from, and a message of white space is never kept.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("\n\n")]
    public async Task AnAnswerCutOffBeforeItWroteAnything_IsAskedAgainWithRoomToGrow(string text)
    {
        _chat.Answer(FakeChat.CutOff(text)).Answer(FakeChat.Said("done"));

        var result = await Ran(Run());

        Assert.Equal((AgentRunStatus.Completed, "done", 1), (result.Status, result.FinalText, result.Turns));
        Assert.Equal([16000L, 32000L], _chat.Requests.Select(request => request.MaxOutputTokens));
        Assert.Equal([FakeChat.User(Asked)], _chat.Requests[1].Messages);
        Assert.Equal("the answer was cut off at 16000 tokens before it wrote anything; asked again with room for 32000", Assert.Single(_events.All.OfType<TurnRestarted>()).Why);
        Assert.DoesNotContain(_events.All.OfType<MessageSent>(), sent => sent.Which == AgentMessageKind.Continue);

        var chat = new FakeChat();
        chat.Answer(FakeChat.CutOff(text)).Answer(FakeChat.CutOff(text)).Answer(FakeChat.CutOff(text));

        var cut = await Ran(Run(), chat: chat);

        Assert.Equal((AgentRunStatus.Truncated, "the answer was cut off at 64000 tokens before it wrote anything, the most a reply of 'claude-opus-5-5' holds"), (cut.Status, cut.Error));
    }

    /// <summary>An answer of nothing but white space is never stored: no provider takes such a message back.</summary>
    [Fact]
    public async Task AnAnswerOfWhiteSpace_IsNeverStored()
    {
        _chat.Answer(FakeChat.Said("\n\n")).Answer(FakeChat.Said(Envelopes.Text("""{ "a": "x" }""")));

        var result = await Ran(Run(output: Schema));

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal([["user"], ["user", "assistant"]], File.ReadAllLines(Path.Combine(_sessions, result.Session!, StoredConversation.ConversationFileName)).Select(Roles));
    }

    /// <summary>The room a turn grows to is the model's most at most, however its doubling falls.</summary>
    [Fact]
    public async Task TheRoomATurnGrowsTo_IsTheModelsMostAtMost()
    {
        var calling = FakeChat.CutOff(string.Empty, FakeChat.Call("c1", AgentTools.CreateFile, ("path", "made.txt"), ("content", "x")));
        _chat.Answer(calling).Answer(calling).Answer(calling);

        var result = await Ran(Run(), Terms(maxOutput: 5));

        Assert.Equal(AgentRunStatus.Truncated, result.Status);
        Assert.Equal([2L, 4L, 5L], _chat.Requests.Select(request => request.MaxOutputTokens));
    }

    /// <summary>An answer gone on from when the handoff is asked is let go: the handoff is the answer to its question alone.</summary>
    [Fact]
    public async Task AnAnswerGoneOnFromWhenTheHandoffIsAsked_IsNoPartOfIt()
    {
        var run = Run();
        _chat.Answer(FakeChat.CutOff("x ")).Answer(FakeChat.Said("handed"));

        var result = await Ran(run, sink: new Reacting(_events, @event => @event is MessageSent { Which: AgentMessageKind.Continue }, () => run.Handoff.Ask()));

        Assert.Equal((AgentRunStatus.HandedOff, "handed"), (result.Status, result.Handoff!.Answer));
        Assert.Equal([FakeChat.User(Asked), FakeChat.CutOff("x ").Message, FakeChat.User(ToolLoop.ContinueNudge), FakeChat.User(AgentHandoffSignal.Prompt)], _chat.Requests[1].Messages);
    }

    /// <summary>A turn the provider paused, abandoned by the handoff, is never sent again nor stored: no request goes on from it.</summary>
    [Fact]
    public async Task APausedTurnTheHandoffAbandons_IsNeverSentAgain()
    {
        var run = Run();
        var paused = FakeChat.Said("a", stop: ChatStop.Paused);
        _chat.Answer(paused).Hang(whenHanging: () => run.Handoff.Ask()).Answer(FakeChat.Said("handed"));

        var result = await Ran(run);

        Assert.Equal((AgentRunStatus.HandedOff, "handed"), (result.Status, result.Handoff!.Answer));
        Assert.Equal([FakeChat.User(Asked), paused.Message], _chat.Requests[1].Messages);
        Assert.Equal([FakeChat.User(Asked), FakeChat.User(AgentHandoffSignal.Prompt)], _chat.Requests[2].Messages);
        Assert.Equal(["user", "user", "assistant"], Roles(Assert.Single(File.ReadAllLines(Path.Combine(_sessions, result.Session!, StoredConversation.ConversationFileName)))));
    }

    /// <summary>A handoff asked while the run waits to ask again ends the wait - or the try after it - and asks the agent.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AHandoffAskedWhileTheRunWaitsToAskAgain_AsksTheAgent(bool waitHolds)
    {
        var run = Run();
        _chat.Fail(new ChatFailure(ChatFailureKind.Transient, "down")).Answer(FakeChat.Said("handed"));
        var loop = Loop(wait: (_, token) =>
        {
            run.Handoff.Ask();

            return waitHolds ? Task.Delay(Timeout.InfiniteTimeSpan, token) : Task.CompletedTask;
        });

        var result = await Ran(run, loop: loop);

        Assert.Equal((AgentRunStatus.HandedOff, "handed"), (result.Status, result.Handoff!.Answer));
        Assert.Equal([FakeChat.User(Asked), FakeChat.User(AgentHandoffSignal.Prompt)], _chat.Requests[1].Messages);
    }

    /// <summary>The run's pause outranks its time and its budget: asked as either runs out, the run hands off.</summary>
    [Fact]
    public async Task APauseAsked_OutranksTheStepsTimeAndBudget()
    {
        var clock = new TimerClock();
        var late = Run(limits: Limits(maxDuration: TimeSpan.FromMilliseconds(200)));
        _chat.Reply((_, cancellationToken) => AskingLate(late, clock, cancellationToken)).Answer(FakeChat.Said("handed"));

        var handed = await Ran(late, loop: Loop(clock: clock));

        Assert.Equal((AgentRunStatus.HandedOff, "handed"), (handed.Status, handed.Handoff!.Answer));

        var spent = Run(limits: Limits(budget: 0.001m));
        var chat = new FakeChat();
        chat.Answer(FakeChat.Calling(FakeChat.Used(input: 1000), FakeChat.Call("c1", AgentTools.CreateFile, ("path", "made.txt"), ("content", "x")))).Answer(FakeChat.Said("handed"));
        var events = new RecordedEvents();

        var result = await Ran(spent, chat: chat, sink: new Reacting(events, @event => @event is AssistantMessage { Calls.Count: > 0 }, () => spent.Handoff.Ask()));

        Assert.Equal((AgentRunStatus.HandedOff, "handed"), (result.Status, result.Handoff!.Answer));
        Assert.Equal((false, AgentToolRuntime.NotRun(ToolLoop.Pausing)), Answer(chat.Requests[1].Messages, "c1"));
        Assert.False(File.Exists(Path.Combine(_worktree, "made.txt")));
    }

    /// <summary>A step past its time while its calls run cuts them, each answered as interrupted, and ends timed out.</summary>
    [Fact]
    public async Task AStepPastItsTimeWhileCallsRun_CutsThem_AndEndsTimedOut()
    {
        var clock = new TimerClock();
        _chat.Answer(FakeChat.Calling(FakeChat.Call("c1", AgentTools.HarnessRead, ("verb", "help"))));

        var result = await Ran(Run(limits: Limits(maxDuration: TimeSpan.FromMilliseconds(300))), loop: Loop(processes: new Blocking(() => clock.Advance(TimeSpan.FromMilliseconds(300))), clock: clock));

        Assert.Equal(AgentRunStatus.TimedOut, result.Status);
        var stored = JsonNode.Parse(Assert.Single(File.ReadAllLines(Path.Combine(_sessions, result.Session!, StoredConversation.ConversationFileName))))!.AsArray().Select(message => message!.ToJsonString()).ToList();
        Assert.Equal((false, AgentToolRuntime.Interrupted(ToolLoop.PastItsTime)), Answer(stored, "c1"));
    }

    /// <summary>A cost the model's prices cannot count ends a step held to a budget - which could no longer be kept - but never its handoff.</summary>
    [Fact]
    public async Task ACostThatCannotBeCounted_EndsAStepHeldToABudget_ButNotItsHandoff()
    {
        var unpriced = new AgentUsage(100, 10, 0, 50, 0, 0);
        _chat.Answer(FakeChat.Said("ok", unpriced));

        var failed = await Ran(Run(limits: Limits(budget: 1)));

        Assert.Equal(AgentRunStatus.Failed, failed.Status);
        Assert.Equal("the step's cost cannot be counted against its budget: no price for 'claude-opus-5-5' (providers 'anthropic', model 'claude-opus-5-5': priceCacheWrite)", failed.Error);
        Assert.Equal("Done", Assert.Single(_events.All.OfType<TurnFinished>()).StopReason);

        var handing = Run(limits: Limits(budget: 1));
        handing.Handoff.Ask();
        var chat = new FakeChat();
        chat.Answer(FakeChat.Said("handed", unpriced));

        var handed = await Ran(handing, chat: chat);

        Assert.Equal((AgentRunStatus.HandedOff, "handed"), (handed.Status, handed.Handoff!.Answer));
    }

    /// <summary>A request carries the step's model, its effort, its output and the key it is signed with.</summary>
    [Fact]
    public async Task ARequest_CarriesTheStepsModelEffortOutputAndKey()
    {
        _chat.Answer(FakeChat.Said(Envelopes.Text("""{ "a": "x" }""")));

        await Ran(Run(output: Schema) with { Effort = "high" });

        var sent = Assert.Single(_chat.Requests);
        Assert.Equal((FakeChat.Model, "high", AgentEnvelope.Schema(Schema), "WORK_KEY", 16000L), (sent.Model, sent.Effort, sent.Schema, sent.Key!.Name, sent.MaxOutputTokens));
    }

    /// <summary>
    /// A provider whose wire holds no answer to the schema is told it in words in a message of its own after the step's
    /// first - the first message exactly the parts the engine writes, which its reader takes apart again to the task - an
    /// answer that read as no JSON is asked again in JSON alone, and the request after any other turn - a turn of calls,
    /// JSON that did not read - is asked as every other is. A provider whose wire holds it is told nothing in words.
    /// </summary>
    [Fact]
    public async Task AProviderThatHoldsNoSchema_IsToldItInWords_AndAnAnswerOfNoJson_IsAskedAgainInJsonAlone()
    {
        Write("a.txt", "alpha");
        var chat = new FakeChat { SendsSchema = false };
        chat.Answer(FakeChat.Said("not json")).Answer(FakeChat.Calling(View("c1", "a.txt"))).Answer(FakeChat.Said("""{"a":1}""")).Answer(FakeChat.Said(Envelopes.Text("""{ "a": "x" }""")));
        var run = Run(output: Schema) with { RunContext = "run facts" };
        var first = AgentPromptParts.FirstMessage(run, newConversation: true);
        var inWords = AgentEnvelope.InWords(AgentEnvelope.Schema(Schema));

        var result = await Ran(run, chat: chat);

        Assert.Equal((AgentRunStatus.Completed, """{"a":"x"}"""), (result.Status, result.StructuredOutput));
        Assert.Equal([false, true, false, false], chat.Requests.Select(request => request.JsonAlone));
        Assert.Equal([FakeChat.User(first), FakeChat.User(inWords)], chat.Requests[0].Messages);
        Assert.Equal(
            [(AgentMessageKind.FirstPrompt, first), (AgentMessageKind.EnvelopeInWords, inWords)],
            _events.All.OfType<MessageSent>().Take(2).Select(sent => (sent.Which, sent.Text)));
        Assert.Equal(Asked, AgentPromptParts.TaskOf(_events.All.OfType<MessageSent>().First().Text));
        Assert.Equal([StructuredOutputGate.NoObject], _events.All.OfType<OutputRepair>().First().Problems);

        _chat.Answer(FakeChat.Said(Envelopes.Text("""{ "a": "x" }""")));
        await Ran(Run(output: Schema));

        Assert.Equal([FakeChat.User(Asked)], _chat.Requests[0].Messages);
    }

    /// <summary>
    /// A run that was given the run's repository map sends it as its own part of the conversation's first user message -
    /// the provider asked for the map and the rest after it apart, so a provider that caches a prefix marks the map
    /// alone - and the message the engine records reads as the two joined, its reader taking the task out of it as of
    /// any other first message.
    /// </summary>
    [Fact]
    public async Task ARunThatWasGivenTheRepositoryMap_SendsItAsItsOwnPartOfTheFirstMessage()
    {
        _chat.Answer(FakeChat.Said("done"));

        var run = Run() with { Map = "the run's repository map", Codebase = "the pack of the step's work" };
        var first = AgentPromptParts.FirstMessage(run, newConversation: true);
        var mapPart = AgentPromptParts.MapPart("the run's repository map");

        await Ran(run);

        Assert.Equal([FakeChat.User(mapPart, first[mapPart.Length..])], _chat.Requests[0].Messages);
        Assert.Equal(first, _events.All.OfType<MessageSent>().First().Text);
        Assert.Equal(Asked, AgentPromptParts.TaskOf(_events.All.OfType<MessageSent>().First().Text));
    }

    /// <summary>
    /// The requests of two agents that share a task are alike, byte by byte, up to where the one's own part begins: the tools,
    /// the system prompt that holds the map, the run context and the task, and the message as far as its part - what follows
    /// the prompt's own-part heading is each one's own.
    /// </summary>
    [Fact]
    public async Task TheRequestsOfAgentsThatShareATask_AreAlikeByteByByte_UpToTheirOwnPart()
    {
        var bodies = new List<string>();

        foreach (var (definition, reads) in new[] { ("alpha looks at errors", "the whole"), ("beta looks at tests", "what changed") })
        {
            var chat = new FakeChat();
            chat.Answer(FakeChat.Said("done"));
            var run = Run() with
            {
                SystemPrompt = definition,
                UserPrompt = $"Review this.\n\n{AgentPromptParts.OwnPart}\n\nYou read {reads}.",
                RunContext = "the facts",
                Map = "the map",
                OwnFrom = "Review this.\n\n".Length,
            };

            await Ran(run, chat: chat);

            var request = chat.Requests[0];
            Assert.All(["Review this.", "the facts", "the map"], shared => Assert.Contains(shared, request.System, StringComparison.Ordinal));
            Assert.DoesNotContain(reads, request.System, StringComparison.Ordinal);
            Assert.EndsWith($"You read {reads}.", AgentPromptParts.TaskOf(_events.All.OfType<MessageSent>().Last()), StringComparison.Ordinal);
            Assert.StartsWith("Review this.", AgentPromptParts.TaskOf(_events.All.OfType<MessageSent>().Last()), StringComparison.Ordinal);
            Assert.Equal(
                AgentPromptParts.FirstMessage(run with { OwnFrom = null }, newConversation: true).ReplaceLineEndings("\n"),
                AgentPromptParts.WholeOf(_events.All.OfType<MessageSent>().Last()).ReplaceLineEndings("\n"));
            bodies.Add(System.Text.Encoding.UTF8.GetString(DssHarness.Core.Agents.ClaudeApi.ClaudeApiRequest.Body(request, DssHarness.Core.Agents.ClaudeApi.ClaudeApiSettings.Of(null))));
        }

        var alike = bodies[0].Zip(bodies[1]).TakeWhile(pair => pair.First == pair.Second).Count();

        Assert.StartsWith("alpha looks at errors", bodies[0][alike..], StringComparison.Ordinal);
        Assert.StartsWith("beta looks at tests", bodies[1][alike..], StringComparison.Ordinal);
    }

    /// <summary>
    /// A map the mask changes the length of is masked apart from the rest of the first message: the provider is sent the
    /// masked map as its own part and the masked rest whole after it - not a character of the rest lost or said twice -
    /// and the message the engine records is those two parts joined.
    /// </summary>
    [Fact]
    public async Task AMapTheMaskChangesTheLengthOf_IsMaskedApartFromTheRest_TheRecordTheTwoJoined()
    {
        _chat.Answer(FakeChat.Said("done"));

        var run = Run() with { Map = "the map names sk-1 and sk-1 again", Codebase = "the pack names sk-1 too", Mask = new Masking("sk-1") };
        var first = AgentPromptParts.FirstMessage(run, newConversation: true);
        var mapPart = AgentPromptParts.MapPart(run.Map!);
        var (map, rest) = (mapPart.Replace("sk-1", "***", StringComparison.Ordinal), first[mapPart.Length..].Replace("sk-1", "***", StringComparison.Ordinal));

        await Ran(run);

        Assert.Equal([FakeChat.User(map, rest)], _chat.Requests[0].Messages);
        Assert.Equal(map + rest, _events.All.OfType<MessageSent>().First().Text);
        Assert.Equal(first.Replace("sk-1", "***", StringComparison.Ordinal), map + rest);
    }

    /// <summary>
    /// The ask for JSON alone is the one request after an answer that read as no JSON: after an answer the engine told the
    /// agent something while it was written, the agent goes on as in any other request, and the handoff turn is asked as
    /// every turn is.
    /// </summary>
    [Fact]
    public async Task AJsonAloneAsk_IsOnlyTheRequestAfterAnAnswerOfNoJson()
    {
        var run = Run(output: Schema);
        var chat = new FakeChat { SendsSchema = false };
        chat.Answer(FakeChat.Said("not json")).Reply((_, _) => PostingThenAnswering(run, FakeChat.Said(Envelopes.Text("""{ "a": "x" }""")))).Answer(FakeChat.Said(Envelopes.Text("""{ "a": "y" }""")));

        var result = await Ran(run, chat: chat);

        Assert.Equal((AgentRunStatus.Completed, """{"a":"y"}"""), (result.Status, result.StructuredOutput));
        Assert.Equal([false, true, false], chat.Requests.Select(request => request.JsonAlone));

        var handing = Run(output: Schema);
        var asking = new FakeChat { SendsSchema = false };
        asking.Answer(FakeChat.Said("not json")).Answer(FakeChat.Said("handed: half done"));

        var handed = await Ran(handing, chat: asking, sink: new Reacting(_events, @event => @event is OutputRepair, () => handing.Handoff.Ask()));

        Assert.Equal((AgentRunStatus.HandedOff, "handed: half done"), (handed.Status, handed.Handoff!.Answer));
        Assert.Equal([false, false], asking.Requests.Select(request => request.JsonAlone));
    }

    /// <summary>
    /// An answer that asks, on a step that may, ends the run Asked with its questions and notes, said by a PersonAsked; the
    /// envelope it was asked for offered them.
    /// </summary>
    [Fact]
    public async Task AnAnswerThatAsks_EndsTheRunAsked()
    {
        _chat.Answer(FakeChat.Said(Envelopes.Of(null, questions: [Envelopes.Question()]).ToJsonString()));

        var result = await Ran(Run(output: Schema with { AskRounds = 1 }));

        Assert.Equal((AgentRunStatus.Asked, "use the cache", Envelopes.Notes), (result.Status, Assert.Single(result.Questions).Recommended, result.Notes));
        Assert.Equal(result.Questions, Assert.Single(_events.All.OfType<PersonAsked>()).Questions);
        Assert.Equal(AgentEnvelope.Schema(Schema with { AskRounds = 1 }), _chat.Requests[0].Schema);
    }

    /// <summary>
    /// A schema the provider refuses is said in words in the conversation, never in its system prompt: the request is sent
    /// again at once with no schema and the envelope in words in a message after what it held - no try of the service's -
    /// and so is every later request of the run, a repair's among them; the message is stored with the conversation as
    /// every message the engine sends is, and a notice says so.
    /// </summary>
    [Fact]
    public async Task ASchemaTheProviderRefuses_IsSaidInWordsInTheConversation_ForTheRestOfTheRun()
    {
        _chat.Fail(new ChatFailure(ChatFailureKind.SchemaRefused, "too large sk-1"))
            .Answer(FakeChat.Said("not json"))
            .Answer(FakeChat.Said(Envelopes.Text("""{ "a": "x" }""")));

        var result = await Ran(Run(output: Schema) with { Mask = new Masking("sk-1") });

        var inWords = AgentEnvelope.InWords(AgentEnvelope.Schema(Schema));
        Assert.Equal((AgentRunStatus.Completed, """{"a":"x"}""", 0, 2), (result.Status, result.StructuredOutput, result.Retries, result.Turns));
        Assert.Equal([AgentEnvelope.Schema(Schema), null, null], _chat.Requests.Select(request => request.Schema));
        Assert.All(_chat.Requests, request => Assert.Equal("system", request.System));
        Assert.Equal([FakeChat.User(Asked), FakeChat.User(inWords)], _chat.Requests[1].Messages);
        Assert.Equal([FakeChat.User(Asked), FakeChat.User(inWords), FakeChat.Said("not json").Message], _chat.Requests[2].Messages.Take(3));
        Assert.Equal(ToolLoop.SchemaSaidInWords("too large ***"), Assert.Single(_events.All.OfType<Notice>()).Text);
        Assert.Equal(inWords, Assert.Single(_events.All.OfType<MessageSent>(), sent => sent.Which == AgentMessageKind.EnvelopeInWords).Text);
        Assert.Single(_events.All.OfType<OutputRepair>());
        Assert.Empty(_waits);
        Assert.Empty(_events.All.OfType<WaitingToRetry>());
        Assert.Equal(
            [["user", "user", "assistant"], ["user", "assistant"]],
            File.ReadAllLines(Path.Combine(_sessions, result.Session!, StoredConversation.ConversationFileName)).Select(Roles));

        // A request that sent no schema has none to drop: the refusal ends the run, as one after the schema was dropped does.
        var plain = new FakeChat();
        plain.Fail(new ChatFailure(ChatFailureKind.SchemaRefused, "too large"));
        var twice = new FakeChat();
        twice.Fail(new ChatFailure(ChatFailureKind.SchemaRefused, "too large")).Fail(new ChatFailure(ChatFailureKind.SchemaRefused, "still too large"));

        Assert.Equal((AgentRunStatus.Failed, "too large"), await Ran(Run(), chat: plain) is var failed ? (failed.Status, failed.Error) : default);
        Assert.Single(plain.Requests);
        Assert.Equal((AgentRunStatus.Failed, "still too large"), await Ran(Run(output: Schema), chat: twice) is var again ? (again.Status, again.Error) : default);
        Assert.Equal(2, twice.Requests.Count);
    }

    /// <summary>The handoff turn after a schema the provider refused is asked as every later request is: no schema, the envelope said in words before its question.</summary>
    [Fact]
    public async Task TheHandoffTurnAfterASchemaRefused_IsAskedWithNone()
    {
        var run = Run(output: Schema);
        _chat.Fail(new ChatFailure(ChatFailureKind.SchemaRefused, "too large")).Answer(FakeChat.Said("""{"notes":"handed"}"""));

        var result = await Ran(run, sink: new Reacting(_events, @event => @event is MessageSent { Which: AgentMessageKind.EnvelopeInWords }, () => run.Handoff.Ask()));

        Assert.Equal((AgentRunStatus.HandedOff, "handed"), (result.Status, result.Handoff!.Answer));
        Assert.Equal([AgentEnvelope.Schema(Schema), null], _chat.Requests.Select(request => request.Schema));
        Assert.Equal([FakeChat.User(Asked), FakeChat.User(AgentEnvelope.InWords(AgentEnvelope.Schema(Schema))), FakeChat.User(AgentHandoffSignal.Prompt + AgentHandoffSignal.HowHeld)], _chat.Requests[1].Messages);
    }

    /// <summary>
    /// An envelope the provider refused as a schema is remembered for the loop's life - its client's, every run of it - by
    /// the provider's API address, the model and the envelope exactly as sent: a later run of that envelope on that model
    /// sends no schema from its first request, told the envelope in words in a message of its own after its first, as a
    /// provider whose wire holds no schema is, and a notice says why with what the provider said then, masked as it was.
    /// The same envelope on another model or at another API address, and another envelope on that model, still send the
    /// schema: the grammar the provider refused is of that envelope on that model alone.
    /// </summary>
    [Fact]
    public async Task AnEnvelopeTheProviderRefused_IsSaidInWordsFromTheFirstRequestOfEveryLaterRunOfItOnThatModel()
    {
        const string Other = "claude-opus-4-8";
        var loop = Loop();
        var envelope = AgentEnvelope.Schema(Schema);
        var inWords = AgentEnvelope.InWords(envelope);
        var refusing = new FakeChat().Fail(new ChatFailure(ChatFailureKind.SchemaRefused, "too large sk-1")).Answer(FakeChat.Said(Envelopes.Text("""{ "a": "x" }""")));
        var later = new FakeChat().Answer(FakeChat.Said(Envelopes.Text("""{ "a": "y" }""")));
        var told = new RecordedEvents();

        var first = await Ran(Run(output: Schema) with { Mask = new Masking("sk-1") }, loop: loop, chat: refusing);
        var second = await Ran(Run(output: Schema), loop: loop, chat: later, sink: told);

        Assert.Equal((AgentRunStatus.Completed, """{"a":"x"}"""), (first.Status, first.StructuredOutput));
        Assert.Equal([envelope, null], refusing.Requests.Select(request => request.Schema));
        Assert.Equal((AgentRunStatus.Completed, """{"a":"y"}""", 1), (second.Status, second.StructuredOutput, second.Turns));
        Assert.Equal([null], later.Requests.Select(request => request.Schema));
        Assert.Equal([FakeChat.User(Asked), FakeChat.User(inWords)], later.Requests[0].Messages);

        // Told before its first request as a provider that holds no schema is, the notice between the two messages; what
        // the provider said is the refusing run's masked text, its secret never carried to another run.
        Assert.Equal(["SessionStarted", "MessageSent", "Notice", "MessageSent"], told.All.TakeWhile(@event => @event is not TurnStarted).Select(@event => @event.GetType().Name));
        Assert.Equal(ToolLoop.SchemaRefusedEarlier("too large ***"), Assert.Single(told.All.OfType<Notice>()).Text);
        Assert.Equal(
            [(AgentMessageKind.FirstPrompt, Asked), (AgentMessageKind.EnvelopeInWords, inWords)],
            told.All.OfType<MessageSent>().Select(sent => (sent.Which, sent.Text)));

        var onAnother = new FakeChat().Answer(FakeChat.Said(Envelopes.Text("""{ "a": "z" }"""), model: Other));
        var anotherEnvelope = new FakeChat().Answer(FakeChat.Said(Envelopes.Text("""{ "a": "z" }""")));
        var atAnother = new FakeChat().Answer(FakeChat.Said(Envelopes.Text("""{ "a": "z" }""")));
        var asking = Schema with { AskRounds = 1 };
        var others = new RecordedEvents();

        await Ran(Run(output: Schema) with { Model = Other }, OfModel(Other), loop, onAnother, others);
        await Ran(Run(output: asking), loop: loop, chat: anotherEnvelope, sink: others);
        await Ran(Run(output: Schema), Terms() with { Provider = new AgentProviderConfig { Name = "anthropic", Type = "anthropic", Api = "https://gateway.example", Currency = "USD" } }, loop, atAnother, others);

        Assert.Equal([envelope], onAnother.Requests.Select(request => request.Schema));
        Assert.Equal([AgentEnvelope.Schema(asking)], anotherEnvelope.Requests.Select(request => request.Schema));
        Assert.Equal([envelope], atAnother.Requests.Select(request => request.Schema));
        Assert.Empty(others.All.OfType<Notice>());
        Assert.DoesNotContain(others.All.OfType<MessageSent>(), sent => sent.Which == AgentMessageKind.EnvelopeInWords);
    }

    /// <summary>
    /// An answer that matched nothing of the schema its request held it to is thrown away, what it used counted, and the
    /// same request sent again at once with no schema and the envelope said in words after it - no try of the service's -
    /// for this run alone: the next run of that envelope on that model still sends it. On a request that sent no schema it
    /// fails the step.
    /// </summary>
    [Fact]
    public async Task AnAnswerThatMatchedNothingOfItsSchema_IsThrownAway_AndTheEnvelopeSaidInWords_ForThisRunAlone()
    {
        var loop = Loop();
        var envelope = AgentEnvelope.Schema(Schema);
        var inWords = AgentEnvelope.InWords(envelope);
        var unmet = new ChatFailure(ChatFailureKind.SchemaUnmet, "nothing matched sk-1");
        _chat
            .Reply(new ChatPart.Began(FakeChat.Model), new ChatPart.Text("""{"a":"""), new ChatPart.Used(FakeChat.Used(100, 7)), new ChatPart.Failed(unmet))
            .Answer(FakeChat.Said(Envelopes.Text("""{ "a": "x" }""")));
        var later = new FakeChat().Answer(FakeChat.Said(Envelopes.Text("""{ "a": "y" }""")));
        var plain = new FakeChat().Fail(unmet with { Message = "nothing matched" });

        var result = await Ran(Run(output: Schema) with { Mask = new Masking("sk-1") }, loop: loop);

        Assert.Equal((AgentRunStatus.Completed, """{"a":"x"}""", 0, 1), (result.Status, result.StructuredOutput, result.Retries, result.Turns));
        var used = _events.All.OfType<UsageReported>().Last().Cumulative;
        Assert.Equal((200L, 17L), (used.InputTokens, used.OutputTokens));
        Assert.Equal([envelope, null], _chat.Requests.Select(request => request.Schema));
        Assert.Equal([FakeChat.User(Asked), FakeChat.User(inWords)], _chat.Requests[1].Messages);
        Assert.Equal("the answer failed part way: nothing matched ***", Assert.Single(_events.All.OfType<TurnRestarted>()).Why);
        Assert.Equal(ToolLoop.SchemaUnmetSaid("nothing matched ***"), Assert.Single(_events.All.OfType<Notice>()).Text);
        Assert.Empty(_waits);

        await Ran(Run(output: Schema), loop: loop, chat: later, sink: new RecordedEvents());
        Assert.Equal([envelope], later.Requests.Select(request => request.Schema));

        var failed = await Ran(Run(), chat: plain, sink: new RecordedEvents());
        Assert.Equal((AgentRunStatus.Failed, "nothing matched"), (failed.Status, failed.Error));
        Assert.Single(plain.Requests);
    }

    /// <summary>
    /// What the provider paused of an answer held to a schema is thrown away where the envelope comes to be said in words:
    /// the words never stand ahead of a stored answer made without them, and the answer in words is read alone.
    /// </summary>
    [Fact]
    public async Task APausedPieceOfAnAnswerHeldToASchema_IsThrownAwayAsTheEnvelopeIsSaidInWords()
    {
        _chat
            .Answer(FakeChat.Said("""{"notes":""", stop: ChatStop.Paused))
            .Fail(new ChatFailure(ChatFailureKind.SchemaUnmet, "nothing matched"))
            .Answer(FakeChat.Said(Envelopes.Text("""{ "a": "x" }""")));

        var result = await Ran(Run(output: Schema));

        Assert.Equal((AgentRunStatus.Completed, """{"a":"x"}""", 3), (result.Status, result.StructuredOutput, _chat.Requests.Count));
        Assert.Equal([FakeChat.User(Asked), FakeChat.User(AgentEnvelope.InWords(AgentEnvelope.Schema(Schema)))], _chat.Requests[2].Messages);
    }

    /// <summary>The step's answer is the turn's own where the provider says it apart from the turn's text, and the turn is stored whole.</summary>
    [Fact]
    public async Task ATurnsAnswerSaidApartFromItsText_IsTheStepsAnswer()
    {
        var answer = Envelopes.Text("""{ "a": "x" }""");
        var turn = FakeChat.Said("{\"notes\":" + answer) with { Answer = answer };
        _chat.Answer(turn);

        var result = await Ran(Run(output: Schema));

        Assert.Equal((AgentRunStatus.Completed, """{"a":"x"}"""), (result.Status, result.StructuredOutput));
        Assert.Single(_chat.Requests);
        Assert.Equal(turn.Text, Assert.Single(_events.All.OfType<AssistantMessage>()).Text);
    }

    /// <summary>
    /// A run that moves to a model the provider refused the envelope on earlier in the loop's life sends that model no
    /// schema: the first request to it, the same request sent again, carries the envelope in words in a message after what
    /// it held, a notice saying why - and so does every later request of the run.
    /// </summary>
    [Fact]
    public async Task ARunThatMovesToAModelThatRefusedTheEnvelope_SendsItNoSchema()
    {
        const string Other = "claude-opus-4-8";
        var loop = Loop();
        var envelope = AgentEnvelope.Schema(Schema);
        var inWords = AgentEnvelope.InWords(envelope);
        var refusing = new FakeChat().Fail(new ChatFailure(ChatFailureKind.SchemaRefused, "too large")).Answer(FakeChat.Said(Envelopes.Text("""{ "a": "x" }""")));
        var moving = new FakeChat()
            .Fail(new ChatFailure(ChatFailureKind.Declined, "sensitive", Category: "cyber"))
            .Answer(FakeChat.Said("not json"))
            .Answer(FakeChat.Said(Envelopes.Text("""{ "a": "y" }""")));
        var told = new RecordedEvents();

        await Ran(Run(output: Schema), loop: loop, chat: refusing);
        var result = await Ran(Run(output: Schema) with { Model = Other, Fallback = [Entry(FakeChat.Model)] }, OfModel(Other), loop, moving, told);

        Assert.Equal((AgentRunStatus.Completed, """{"a":"y"}"""), (result.Status, result.StructuredOutput));
        Assert.Equal([(Other, envelope), (FakeChat.Model, null), (FakeChat.Model, null)], moving.Requests.Select(request => (request.Model, request.Schema)));
        Assert.Equal([FakeChat.User(Asked), FakeChat.User(inWords)], moving.Requests[1].Messages);
        Assert.Equal(ToolLoop.SchemaRefusedEarlier("too large"), Assert.Single(told.All.OfType<Notice>()).Text);
        Assert.Equal(inWords, Assert.Single(told.All.OfType<MessageSent>(), sent => sent.Which == AgentMessageKind.EnvelopeInWords).Text);
    }

    /// <summary>A step past its time between requests asks nothing more: the answer that needed a repair is its last.</summary>
    [Fact]
    public async Task AStepPastItsTimeBetweenRequests_AsksNothingMore()
    {
        var clock = new TimerClock();
        _chat.Reply((_, _) => Unheeding(FakeChat.Said("not json"), clock, TimeSpan.FromMilliseconds(400)));

        var result = await Ran(Run(output: Schema, limits: Limits(maxDuration: TimeSpan.FromMilliseconds(200))), loop: Loop(clock: clock));

        Assert.Equal((AgentRunStatus.TimedOut, 1), (result.Status, result.Turns));
        Assert.Single(_chat.Requests);
    }

    /// <summary>A handoff's bound passing between its requests asks nothing more: the run hands off with none.</summary>
    [Fact]
    public async Task AHandoffsBoundPassingBetweenItsRequests_AsksNothingMore()
    {
        var clock = new TimerClock();
        var run = Run() with { Handoff = new AgentHandoffSignal(TimeSpan.FromMilliseconds(200)) };
        run.Handoff.Ask();
        _chat.Reply((_, _) => Unheeding(FakeChat.Said(" "), clock, TimeSpan.FromMilliseconds(400)));

        var result = await Ran(run, loop: Loop(clock: clock));

        Assert.Equal((AgentRunStatus.HandedOff, AgentHandoffSignal.BoundPassed), (result.Status, result.Handoff!.WhyNone));
        Assert.Single(_chat.Requests);
    }

    /// <summary>
    /// A step's time the clock has passed asks nothing more though its timer has not fired - a busy machine runs a timer's
    /// callback late: the clock, not the timer, says the time is spent.
    /// </summary>
    [Fact]
    public async Task AStepPastItsTimeByTheClock_ItsTimerLate_AsksNothingMore()
    {
        var clock = new LateTimers();
        _chat.Reply((_, _) => Unheeding(FakeChat.Said("not json"), clock, TimeSpan.FromMilliseconds(400)));

        var result = await Ran(Run(output: Schema, limits: Limits(maxDuration: TimeSpan.FromMilliseconds(200))), loop: Loop(clock: clock));

        Assert.Equal((AgentRunStatus.TimedOut, 1), (result.Status, result.Turns));
        Assert.Single(_chat.Requests);
    }

    /// <summary>A handoff's bound the clock has passed asks nothing more though its timer has not fired.</summary>
    [Fact]
    public async Task AHandoffsBoundPassedByTheClock_ItsTimerLate_AsksNothingMore()
    {
        var clock = new LateTimers();
        var run = Run() with { Handoff = new AgentHandoffSignal(TimeSpan.FromMilliseconds(200)) };
        run.Handoff.Ask();
        _chat.Reply((_, _) => Unheeding(FakeChat.Said(" "), clock, TimeSpan.FromMilliseconds(400)));

        var result = await Ran(run, loop: Loop(clock: clock));

        Assert.Equal((AgentRunStatus.HandedOff, AgentHandoffSignal.BoundPassed), (result.Status, result.Handoff!.WhyNone));
        Assert.Single(_chat.Requests);
    }

    /// <summary>A wait to ask again that outlasts the step's time sends nothing more, though the time's timer has not fired.</summary>
    [Fact]
    public async Task AWaitToAskAgainOutlastingTheStepsTime_ItsTimerLate_SendsNothingMore()
    {
        _chat.Fail(new ChatFailure(ChatFailureKind.Transient, "busy")).Answer(FakeChat.Said("ok"));
        var clock = new LateTimers();
        var loop = Loop(clock: clock, wait: (_, _) => clock.AdvanceAsync(TimeSpan.FromMilliseconds(400)));

        var result = await Ran(Run(limits: Limits(maxDuration: TimeSpan.FromMilliseconds(200))), loop: loop);

        Assert.Equal(AgentRunStatus.TimedOut, result.Status);
        Assert.Single(_chat.Requests);
    }

    /// <summary>A key refused after the answer began throws away what it wrote, and says so.</summary>
    [Fact]
    public async Task AKeyRefusedAfterTheAnswerBegan_SaysWhatWasThrownAway()
    {
        _chat.Fail(new ChatFailure(ChatFailureKind.KeyRefused, "invalid"), written: "half").Answer(FakeChat.Said("ok"));
        var run = Run() with { Credential = new AgentCredential(AgentAuth.ApiKey, [new AgentKey("WORK_KEY", "sk-1"), new AgentKey("SPARE_KEY", "sk-2")]) };

        var result = await Ran(run);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.True(Assert.Single(_events.All.OfType<FallbackStarted>()).ThrewAway);
        Assert.Equal("the answer failed part way: invalid", Assert.Single(_events.All.OfType<TurnRestarted>()).Why);
    }

    /// <summary>A handoff asked while the calls are cut for the step's time is the run's end: the pause outranks the time.</summary>
    [Fact]
    public async Task AHandoffAskedAsTheCallsAreCutForTime_HandsOff()
    {
        var clock = new TimerClock();
        var run = Run(limits: Limits(maxDuration: TimeSpan.FromMilliseconds(300)));
        _chat.Answer(FakeChat.Calling(FakeChat.Call("c1", AgentTools.HarnessRead, ("verb", "help")))).Answer(FakeChat.Said("handed"));

        var result = await Ran(run, loop: Loop(processes: new Blocking(() => clock.Advance(TimeSpan.FromMilliseconds(300))), clock: clock), sink: new Reacting(_events, @event => @event is ToolCallFinished, () => run.Handoff.Ask()));

        Assert.Equal((AgentRunStatus.HandedOff, "handed"), (result.Status, result.Handoff!.Answer));
        Assert.Equal((false, AgentToolRuntime.Interrupted(ToolLoop.PastItsTime)), Answer(_chat.Requests[1].Messages, "c1"));
    }

    /// <summary>Calls that begin with the run both pausing and past its time are cut for the pause, which outranks it.</summary>
    [Fact]
    public async Task CallsBegunPausingAndPastTheStepsTime_AreCutForThePause()
    {
        var clock = new TimerClock();
        var run = Run(limits: Limits(maxDuration: TimeSpan.FromMilliseconds(200)));
        _chat.Reply((_, _) => Unheeding(FakeChat.Calling(FakeChat.Call("c1", AgentTools.CreateFile, ("path", "made.txt"), ("content", "x"))), clock, TimeSpan.FromMilliseconds(400))).Answer(FakeChat.Said("handed"));

        var result = await Ran(run, loop: Loop(clock: clock), sink: new Reacting(_events, @event => @event is AssistantMessage { Calls.Count: > 0 }, () => run.Handoff.Ask()));

        Assert.Equal((AgentRunStatus.HandedOff, "handed"), (result.Status, result.Handoff!.Answer));
        Assert.Equal((false, AgentToolRuntime.NotRun(ToolLoop.Pausing)), Answer(_chat.Requests[1].Messages, "c1"));
        Assert.False(File.Exists(Path.Combine(_worktree, "made.txt")));
    }

    /// <summary>When a limit lifts, where the provider names it.</summary>
    private static readonly DateTimeOffset Lifts = new(2026, 10, 26, 12, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// An answer that comes once <paramref name="clock"/> has moved <paramref name="after"/>, whatever the run asks: a
    /// provider slower than the bound it is held to. What the move fires has run before it answers.
    /// </summary>
    private static async IAsyncEnumerable<ChatPart> Unheeding(ChatTurn turn, ManualClock clock, TimeSpan after)
    {
        await clock.AdvanceAsync(after);

        yield return new ChatPart.Began(turn.Model);
        yield return new ChatPart.Answered(turn);
    }

    private static AgentOutput Schema => new("result", """{ "type": "object", "additionalProperties": false, "required": ["a"], "properties": { "a": { "type": "string" } } }""");

    private static ChatCall View(string id, string path) => FakeChat.Call(id, AgentTools.ViewFile, ("path", path));

    /// <summary>A call that adds a line before the first of <paramref name="path"/>.</summary>
    private static ChatCall Edit(string id, string path, string text) => FakeChat.Call(id, AgentTools.InsertInFile, ("path", path), ("line", 1), ("text", text + "\n"));

    /// <summary>A call that writes <c>made.txt</c> in the worktree: one that stands alone in its turn, after the calls before it.</summary>
    private static ChatCall Made(string id) => FakeChat.Call(id, AgentTools.CreateFile, ("path", "made.txt"), ("content", "x"));

    /// <summary>An answer whose each letter comes once <paramref name="clock"/> has moved <paramref name="each"/> more, unless the run left it meanwhile.</summary>
    private static async IAsyncEnumerable<ChatPart> Slowly(ChatTurn turn, TimerClock clock, TimeSpan each, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        yield return new ChatPart.Began(turn.Model);

        foreach (var letter in turn.Text)
        {
            await clock.AdvanceAsync(each);
            cancellationToken.ThrowIfCancellationRequested();
            yield return new ChatPart.Text(letter.ToString());
        }

        yield return new ChatPart.Answered(turn);
    }

    /// <summary>A request that asks the run's handoff only once <paramref name="clock"/> has moved past the step's time, then is abandoned.</summary>
    private static async IAsyncEnumerable<ChatPart> AskingLate(AgentRun run, TimerClock clock, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await clock.AdvanceAsync(TimeSpan.FromMilliseconds(500));
        run.Handoff.Ask();
        cancellationToken.ThrowIfCancellationRequested();

        yield break;
    }

    /// <summary>An answer that comes once <paramref name="clock"/> has moved <paramref name="after"/>, unless the run left it meanwhile.</summary>
    private static async IAsyncEnumerable<ChatPart> Late(ChatTurn turn, TimerClock clock, TimeSpan after, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await clock.AdvanceAsync(after);
        cancellationToken.ThrowIfCancellationRequested();
        yield return new ChatPart.Began(turn.Model);
        yield return new ChatPart.Answered(turn);
    }

    private static AgentLimits Limits(int? maxTurns = null, decimal? budget = null, TimeSpan? maxDuration = null, int? stallSeconds = null)
        => new(maxTurns, budget, maxDuration, stallSeconds);

    private static ToolLoopTerms Terms(double? priceHit = 1, int maxRetries = 3, TimeSpan? maxRetryWait = null, string currency = "USD", long maxOutput = 64000, double? perThousandSearches = null)
        => new(
            "claude-api",
            new AgentProviderConfig { Name = "anthropic", Type = "anthropic", Currency = currency, PricePerThousandSearches = perThousandSearches },
            new AgentModelConfig { Code = FakeChat.Model, MaxOutputTokens = maxOutput, ContextTokens = 200000, PriceInputMiss = 5, PriceInputHit = priceHit, PriceOutput = 25 },
            maxRetries,
            maxRetryWait);

    /// <summary>The terms of a run on <paramref name="model"/>: the loop's provider and client, the model's entry of its own.</summary>
    private static ToolLoopTerms OfModel(string model)
        => Terms() with { Model = new AgentModelConfig { Code = model, MaxOutputTokens = 64000, ContextTokens = 200000, PriceInputMiss = 5, PriceInputHit = 1, PriceOutput = 25 } };

    /// <summary>One entry of the run's order, of the loop's provider and client, for a fallback a test names.</summary>
    private static AgentRunEntry Entry(string model, string provider = "anthropic", string client = "claude-api", string? key = "WORK_KEY", string? effort = null, bool usable = true)
        => new(
            model,
            provider,
            client,
            key,
            effort,
            usable,
            usable ? null : $"no file under '.harness-config/workflows/.env/' declares '{key}'")
        {
            Entries = usable
                ? new AgentEntries(
                    new AgentProviderConfig { Name = provider, Type = "anthropic", Currency = "USD" },
                    new AgentModelConfig { Code = model, MaxOutputTokens = 64000, ContextTokens = 200000, PriceInputMiss = 5, PriceInputHit = 1, PriceOutput = 25 },
                    null)
                : null,
        };

    /// <summary>The answer a request gave the call <paramref name="id"/>.</summary>
    private static (bool Ok, string Text) Answer(IReadOnlyList<string> messages, string id)
    {
        var answer = messages.Select(message => JsonNode.Parse(message)!).Single(message => message["role"]!.GetValue<string>() == "tool" && message["id"]!.GetValue<string>() == id);

        return (answer["ok"]!.GetValue<bool>(), answer["content"]!.GetValue<string>());
    }

    /// <summary>The roles of the messages a stored line holds, in order.</summary>
    private static string[] Roles(string line) => [.. JsonNode.Parse(line)!.AsArray().Select(message => message!["role"]!.GetValue<string>())];

    private static async IAsyncEnumerable<ChatPart> PostingThenAnswering(AgentRun run, ChatTurn turn, string posted = "the plan changed", Action? asPosted = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        yield return new ChatPart.Text(turn.Text);
        asPosted?.Invoke();
        run.Messages.Post(posted);
        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();
        yield return new ChatPart.Answered(turn);
    }

    private void Write(string relative, string text)
    {
        var full = Path.Combine(_worktree, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    private AgentRun Run(
        AgentLimits? limits = null,
        IReadOnlyList<AgentRestriction>? restrictions = null,
        AgentOutput? output = null,
        AgentSessionRef? conversation = null,
        bool ground = true,
        string userPrompt = Asked,
        IReadOnlyList<AgentCapability>? capabilities = null)
        => AgentRuns.Of(_step, _worktree, null, ground ? PolicyGrounds.Of(_worktree, [_main], [_worktree], [], [], restrictions ?? [], capabilities) : null, limits) with
        {
            UserPrompt = userPrompt,
            Output = output,
            Conversation = conversation,
            Model = FakeChat.Model,
            Handoff = new AgentHandoffSignal(TimeSpan.FromSeconds(30)),
            SessionsDirectory = _sessions,
            Credential = new AgentCredential(AgentAuth.ApiKey, [new AgentKey("WORK_KEY", "sk-1")]),
        };

    private ToolLoop Loop(IFileSystem? fileSystem = null, IProcessRunner? processes = null, Func<TimeSpan, CancellationToken, Task>? wait = null, Func<double>? jitter = null, TimeProvider? clock = null, bool search = false)
    {
        var fetch = new HarnessFetch(new RunningToolDouble("1.2.3"), WebNamesDouble.AllPublic, new WebEndpoint(_ => WebEndpoint.Page("page", "text/plain")));
        var files = fileSystem ?? _harness.FileSystem;
        var host = new AgentToolHost(files, _harness.Platform, _harness.GitClient, new PhaseRunner(processes ?? _harness.ProcessRunner, files, _harness.Output), _harness.ChildSessions, fetch, new RunningToolDouble("1.2.3"), TimeProvider.System, search: search ? Search(fetch) : null);
        _opened.Add(fetch);

        return new ToolLoop(
            files,
            host,
            AgentConversationHandling.Handed,
            clock ?? TimeProvider.System,
            (delay, token) =>
            {
                lock (_waits)
                {
                    _waits.Add(delay);
                }

                return wait?.Invoke(delay, token) ?? Task.CompletedTask;
            },
            jitter ?? (() => 0));
    }

    /// <summary>Works <paramref name="run"/> and holds its result together, as the runner would.</summary>
    private async Task<AgentRunResult> Ran(AgentRun run, ToolLoopTerms? terms = null, ToolLoop? loop = null, FakeChat? chat = null, IAgentEventSink? sink = null)
    {
        var result = await (loop ?? Loop()).RunAsync(run, sink ?? _events, chat ?? _chat, terms ?? Terms(), Token);

        Assert.Null(result.Problem());

        return result;
    }

    /// <summary>A part no provider streams.</summary>
    private sealed record Strange : ChatPart;

    /// <summary>A sink that records every event, and where among them it was told the conversation began.</summary>
    private sealed class Begun : IAgentEventSink
    {
        public List<AgentEvent> Events { get; } = [];

        public List<int> At { get; } = [];

        public ValueTask EmitAsync(AgentEvent @event)
        {
            Events.Add(@event);
            return ValueTask.CompletedTask;
        }

        public ValueTask ConversationBegunAsync()
        {
            At.Add(Events.Count);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>A sink that records every event and, at the first that <paramref name="when"/> picks, does <paramref name="then"/>.</summary>
    private sealed class Reacting(RecordedEvents inner, Func<AgentEvent, bool> when, Action then) : IAgentEventSink
    {
        private int _done;

        public async ValueTask EmitAsync(AgentEvent @event)
        {
            await inner.EmitAsync(@event);

            if (when(@event) && Interlocked.Exchange(ref _done, 1) == 0)
            {
                then();
            }
        }
    }

    /// <summary>A file system that posts a message, once, as a line holding <paramref name="text"/> is first appended to a file.</summary>
    /// <param name="inner">The file system everything is done on.</param>
    /// <param name="text">What the line holds.</param>
    /// <param name="post">Posts the message, answering what the post answered.</param>
    private sealed class PostingAsItStores(IFileSystem inner, string text, Func<bool> post) : PassThroughFileSystem(inner)
    {
        /// <summary>What the post answered, where it was made.</summary>
        public List<bool> Posted { get; } = [];

        public override IAppendFile OpenForAppend(string path) => new Watched(base.OpenForAppend(path), this);

        /// <summary>The real file, whose appends are watched for the line.</summary>
        private sealed class Watched(IAppendFile file, PostingAsItStores disk) : IAppendFile
        {
            public long Length => file.Length;

            public void ReadExactlyAt(long position, Span<byte> buffer) => file.ReadExactlyAt(position, buffer);

            public void TruncateTo(long length) => file.TruncateTo(length);

            public void AppendFlushed(ReadOnlySpan<byte> bytes)
            {
                file.AppendFlushed(bytes);

                if (disk.Posted.Count == 0 && System.Text.Encoding.UTF8.GetString(bytes).Contains(disk._text, StringComparison.Ordinal))
                {
                    disk.Posted.Add(disk._post());
                }
            }

            public void Dispose() => file.Dispose();
        }

        private readonly string _text = text;

        private readonly Func<bool> _post = post;
    }

    /// <summary>A file system that cannot look at <paramref name="file"/>: what decides a path's place fails on it.</summary>
    private sealed class FaultsOnResolve(IFileSystem inner, string file) : PassThroughFileSystem(inner)
    {
        public override string ResolveLinks(string path)
            => Path.GetFileName(path) == file ? throw new IOException($"'{path}' cannot be looked at") : base.ResolveLinks(path);
    }

    /// <summary>Processes that run until they are stopped, doing <paramref name="started"/> as each starts.</summary>
    private sealed class Blocking(Action started) : IProcessRunner
    {
        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            started();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);

            return new ProcessResult(0, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false);
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }
}
