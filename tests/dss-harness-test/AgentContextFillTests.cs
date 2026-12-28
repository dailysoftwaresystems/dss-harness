using DssHarness.Core.Agents;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;

namespace DssHarness.Tests;

/// <summary>How full an agent's conversation is, measured of each answer's own usage by one owner, and told in the run's stream alike for every client.</summary>
public sealed class AgentContextFillTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly HarnessFactory _harness = new();

    public void Dispose() => _temp.Dispose();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// The fill is what the last answer's request sent, read from a cache or not, with what it wrote. A session and a move to
    /// another model begin it anew - a session handed the conversation, and a move to another key of the model, do not, for the
    /// conversation is the same - and what is no answer of the conversation leaves it as it stood.
    /// </summary>
    [Fact]
    public void TheFill_IsTheLastAnswersOwn_OfThisConversation()
    {
        var fill = new AgentContextFill();
        var session = new SessionStarted("one", "a-model", "hash", [], [], HandedConversation: false, "a-provider");

        Assert.Null(fill.Read(session, 1000));
        Assert.Equal(new ContextFill(100, 1000), fill.Read(Answered(new AgentUsage(10, 20, 30, 25, 15, 3)), 1000));
        Assert.Equal(new ContextFill(180, 1000), fill.Read(Answered(Used(180)), 1000));
        Assert.Null(fill.Read(new UsageReported(Used(900), Used(900)), 1000));
        Assert.Equal(new ContextFill(150, 1000), fill.Read(Answered(Used(150)), 1000));
        Assert.Equal(new ContextFill(240, 1000), fill.Read(Answered(Used(240)), 1000));
        Assert.Null(fill.Read(Answered(Used(250)), null));

        Assert.Null(fill.Read(session, 1000));
        Assert.Equal(new ContextFill(500, 1000), fill.Read(Answered(Used(500)), 1000));
        Assert.Equal(new ContextFill(510, 1000), fill.Read(Answered(Used(510)), 1000));

        Assert.Null(fill.Read(new FallbackStarted("a-model", "a-provider", "one", "a-model", "a-provider", "one", "limit", "sent again", 2, ThrewAway: false, CreditAsked: false, "KEY_ONE", "KEY_TWO", "high", "low"), 1000));
        Assert.Equal(new ContextFill(515, 1000), fill.Read(Answered(Used(515)), 1000));
        Assert.Null(fill.Read(session with { HandedConversation = true }, 1000));
        Assert.Equal(new ContextFill(518, 1000), fill.Read(Answered(Used(518)), 1000));

        Assert.Null(fill.Read(new FallbackStarted("a-model", "a-provider", "one", "b-model", "a-provider", "one", "declined", "sent again", 2, ThrewAway: false, CreditAsked: false), 1000));
        Assert.Equal(new ContextFill(520, 2000), fill.Read(Answered(Used(520)), 2000));
    }

    /// <summary>
    /// The runner tells the fill after each answer's usage, in the stored stream among the rest: against the context the
    /// serving model's entry says, the entry's a client moved to inside its own run among them - and nothing where no entry
    /// says one.
    /// </summary>
    [Fact]
    public async Task TheRunner_TellsTheFillAfterEachAnswer_ByTheServingModelsOwnContext()
    {
        var client = new Answering(async (_, events) =>
        {
            await events.EmitAsync(new SessionStarted("one", "a-model", "hash", [], [], HandedConversation: false, "a-provider"));
            await events.EmitAsync(Answered(Used(100)));
            await events.EmitAsync(Answered(Used(130)));
            await events.EmitAsync(new UsageReported(Used(7), Used(237)));
            await events.EmitAsync(new FallbackStarted("a-model", "a-provider", "one", "b-model", "a-provider", "one", "declined", "sent again", 2, ThrewAway: false, CreditAsked: false));
            await events.EmitAsync(Answered(Used(140)));
        });

        await Ran(client, [Entry("a-model", 1000), Entry("b-model", 500)]);

        Assert.Equal(
            ["usage", "100 of 1000", "usage", "130 of 1000", "usage", "moved", "usage", "140 of 500"],
            Told());

        await Ran(client, [Entry("a-model", 0), Entry("b-model", 0)]);

        Assert.DoesNotContain(Told(), told => told.Contains(" of ", StringComparison.Ordinal));
    }

    /// <summary>
    /// What was put in since the last answer is weighed by what a byte took so far, and the agent is asked where one more answer
    /// as large as its largest would leave no room for the question and its answer: what the client keeps back and what an
    /// answer may take counted off. A move to another model weighs anew. Red where what was put in is not counted, where any
    /// of the rooms kept is not, or where the measure is another conversation's.
    /// </summary>
    [Fact]
    public void AConversation_IsNearlyFull_ByWhatWasPutInSinceItsLastAnswer()
    {
        var fill = new AgentContextFill { KeptBack = 1000, AnswerRoom = 500 };
        fill.AsksBy(new string('q', 400));

        // Not measured yet, a byte is half a token: 10,000 less 1,500, 2,000 held and 200 of the question leave 6,300.
        _ = fill.Read(Answered(Used(2000)), 10_000);
        Assert.True(fill.Takes(new string('a', 12_580), "held"));
        Assert.False(fill.NearlyFull);
        Assert.True(fill.Takes("ab", "held"));
        Assert.True(fill.NearlyFull);

        // The provider counted a quarter of a token a byte: 5,146 held with what the answer wrote, 100 of the question.
        _ = fill.Read(Answered(new AgentUsage(2000 + (12_582 / 4), 10, 0, 0, 0, 0)), 10_000);
        Assert.False(fill.NearlyFull);
        _ = fill.Read(new MessageSent(new string('m', 12_800), AgentMessageKind.Note), 10_000);
        Assert.False(fill.NearlyFull);
        _ = fill.Read(new MessageSent(new string('m', 400), AgentMessageKind.Note), 10_000);
        Assert.True(fill.NearlyFull);

        _ = fill.Read(new FallbackStarted("a-model", "a-provider", "one", "b-model", "a-provider", "one", "declined", "sent again", 2, ThrewAway: false, CreditAsked: false), 10_000);
        Assert.False(fill.NearlyFull);
    }

    /// <summary>
    /// A request whose provider may have let the thoughts of the answer before go measures nothing, however much its bytes took: 30,000
    /// tokens put in after an answer of 28,000 are counted as 2,000 where those are gone. Red where a byte is taken for less than it was.
    /// </summary>
    [Fact]
    public void ARequestAfterALongAnswer_MeasuresNothing()
    {
        var fill = new AgentContextFill();
        _ = fill.Read(Answered(new AgentUsage(10_000, 28_000, 0, 0, 0, 0)), 200_000);
        Assert.True(fill.Takes(new string('f', 60_000), "held"));
        _ = fill.Read(Answered(new AgentUsage(40_000, 10, 0, 0, 0, 0)), 200_000);

        // 160,000 left less 28,000 for an answer as large as the largest: 264,000 bytes of half a token, never 3,960,000.
        Assert.True(fill.Takes(new string('f', 263_000), "held"));
        Assert.False(fill.NearlyFull);
        Assert.True(fill.Takes(new string('f', 2_000), "held"));
        Assert.True(fill.NearlyFull);
    }

    /// <summary>
    /// A request that carries a message measures nothing, however short the answer before it: a message begins a turn, and
    /// a provider may let the thoughts of all the turn before go at once. One that follows it measures again. Red where the thoughts gone are taken for
    /// what the bytes did not take.
    /// </summary>
    [Fact]
    public void ARequestThatCarriesAMessage_MeasuresNothing()
    {
        var fill = new AgentContextFill();
        _ = fill.Read(Answered(Used(40_000)), 200_000);
        _ = fill.Read(new MessageSent(new string('m', 60_000), AgentMessageKind.Note), 200_000);

        // Its answer broke off, and began again.
        fill.AnswerBegan();
        fill.AnswerBegan();
        _ = fill.Read(Answered(Used(42_000)), 200_000);

        // 158,000 left, half a token a byte: 60,000 bytes counted as 2,000 tokens would leave room for 4,740,000.
        _ = fill.Read(Answered(Used(42_000)), 200_000);
        Assert.False(fill.Takes(new string('f', 320_000), "held"));

        _ = fill.Read(Answered(Used(50_000)), 200_000);
        fill = new AgentContextFill();
        _ = fill.Read(Answered(Used(40_000)), 200_000);
        Assert.True(fill.Takes(new string('f', 60_000), "held"));
        _ = fill.Read(Answered(Used(55_000)), 200_000);
        Assert.True(fill.Takes(new string('f', 320_000), "held"));
    }

    /// <summary>
    /// What is put in while an answer is being written is the next request's: it is not taken for what that answer's request
    /// read. Red where a call answered beside the answer that made it is counted with it, and the room said to be more than it is.
    /// </summary>
    [Fact]
    public void WhatIsPutInWhileAnAnswerIsWritten_IsTheNextRequests()
    {
        var fill = new AgentContextFill();
        _ = fill.Read(Answered(Used(100)), 1000);

        fill.AnswerBegan();
        Assert.True(fill.Takes(new string('a', 1400), "held"));
        _ = fill.Read(Answered(Used(200)), 1000);

        Assert.False(fill.NearlyFull);
        _ = fill.Read(new MessageSent(new string('m', 200), AgentMessageKind.Note), 1000);
        Assert.True(fill.NearlyFull);
    }

    /// <summary>
    /// No request of a conversation passes its context, and none is handed off with room for another answer left: the numbers
    /// are a paid run's, whose agent opened a file of 12,700 bytes and wrote a line in each answer, on the client that asks 4,000
    /// tokens for its answer and on the one that keeps 28,000 back - which, asked by the largest answers before, held
    /// 71,383 of its 70,000 at the end. Red where the look is taken before the calls' answers are weighed.
    /// </summary>
    /// <param name="keptBack">What the client keeps back.</param>
    /// <param name="answerRoom">What an answer may take beside it.</param>
    [Theory]
    [InlineData(0, 4_000)]
    [InlineData(28_000, 0)]
    public void NoRequest_PassesTheContext_AndNoneIsHandedOffWithRoomForAnother(long keptBack, long answerRoom)
    {
        const long Context = 70_000;
        const double Truth = 0.298;
        var file = new string('f', 12_700);
        var question = new string('q', 1_129);

        for (long began = 20_000; began < 24_000; began += 50)
        {
            var fill = new AgentContextFill { KeptBack = keptBack, AnswerRoom = answerRoom };
            fill.AsksBy(question);
            var held = began;
            _ = fill.Read(Answered(new AgentUsage(held - 160, 160, 0, 0, 0, 0)), Context);
            double request;

            do
            {
                // Held back, it is not sent: what stands for it is.
                var given = fill.Takes(file, "held") ? file : "held";
                Assert.True(given == file || fill.NearlyFull);
                request = held + (given.Length * Truth);

                if (!fill.NearlyFull)
                {
                    held = (long)request + 160;
                    _ = fill.Read(Answered(new AgentUsage((long)request, 160, 0, 0, 0, 0)), Context);
                }
            }
            while (!fill.NearlyFull);

            var asked = request + (question.Length * Truth);
            Assert.True(asked + answerRoom <= Context - keptBack + 100, $"begun at {began}, asked with {asked} sent");
            Assert.True(asked + answerRoom + (file.Length * Truth) + 320 > Context - keptBack, $"begun at {began}, asked early with {asked} sent");
        }
    }

    /// <summary>
    /// One answer that opens many files at once: those there is room for are given, and the first there is none for, and each after
    /// it, is held back, whatever the most an answer brought before; one shorter than the word that it was held back is given all the same.
    /// Red where the room is told by the answers before.
    /// </summary>
    [Fact]
    public void ManyAnswersAtOnce_AreGivenAsFarAsThereIsRoom()
    {
        var fill = new AgentContextFill();
        _ = fill.Read(Answered(Used(1000)), 10_000);
        _ = fill.Read(Answered(Used(1010)), 10_000);

        var given = Enumerable.Range(0, 10).Select(_ => fill.Takes(new string('f', 4000), "held back")).ToList();

        Assert.Equal([true, true, true, true, false, false, false, false, false, false], given);
        Assert.True(fill.NearlyFull);
        Assert.True(fill.Takes("line", "held back"));
        Assert.Contains("with an answer held back that had no room", fill.Said(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A run whose caller goes on with a handed-off conversation gives its client the measure, fed before the client's next
    /// step - with what the client keeps back - and any other run none.
    /// </summary>
    [Fact]
    public async Task ARunThatIsHandedOff_GivesItsClientTheMeasure_AsEachAnswerIsTold()
    {
        var seen = new List<bool?>();
        Answering Client() => new(async (run, events) =>
        {
            seen.Add(run.Fill?.NearlyFull);
            await events.EmitAsync(Answered(Used(100)));
            await events.EmitAsync(Answered(Used(200)));
            seen.Add(run.Fill?.NearlyFull);
        }) { KeptBack = 50 };

        await Ran(Client(), [Entry("a-model", 259)], handsOff: true);
        await Ran(Client(), [Entry("a-model", 260)], handsOff: true);
        await Ran(Client(), [Entry("a-model", 259)]);

        Assert.Equal([false, true, false, false, null, null], seen);
    }

    /// <summary>What the step's stored stream tells of usage, of the fill and of a move, in order.</summary>
    private List<string> Told()
        => [.. new OrchestrationStore(Disk(), _harness.Output).ReadStepStream(StepDirectory).Select(@event => @event switch
        {
            UsageReported => "usage",
            FallbackStarted => "moved",
            ContextFill fill => $"{fill.Tokens} of {fill.Context}",
            _ => null,
        }).OfType<string>()];

    private string StepDirectory => OrchestratorLayout.Of(new HarnessLayout(_temp.Path, _temp.Path), "r1").AgentStepDirectory("a7", "s1");

    private static PhysicalFileSystem Disk() => new(FilePermissionsFactory.Create());

    /// <summary>What an answer of the conversation is told it used.</summary>
    private static UsageReported Answered(AgentUsage used) => new(used, used) { OfAnswer = true };

    /// <summary>A usage of <paramref name="tokens"/> tokens, ten of them written.</summary>
    private static AgentUsage Used(long tokens) => new(tokens - 10, 10, 0, 0, 0, 0);

    private static AgentRunEntry Entry(string model, long context)
        => new(model, "a-provider", "one", Key: null, Effort: null, Usable: true)
        {
            Entries = new AgentEntries(new AgentProviderConfig { Name = "a-provider" }, new AgentModelConfig { Code = model, ContextTokens = context }, null),
        };

    private async Task Ran(IAgentClient client, IReadOnlyList<AgentRunEntry> order, bool handsOff = false)
    {
        if (Directory.Exists(StepDirectory))
        {
            Directory.Delete(StepDirectory, recursive: true);
        }

        var work = Directory.CreateDirectory(_temp.Combine("work")).FullName;
        var step = new AgentStepRequest(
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
            new AgentWorkspace(Worktree: null, work, _temp.Path, ExtraRoots: [], WorkingDirectory: work, RunDirectory: _temp.Combine("run")),
            Output: null,
            Conversation: null,
            new AgentLimits(null, null, null, null),
            Mask: null)
        {
            Order = order,
            HandsOffFull = handsOff,
        };

        var result = await new AgentRunner([client], Disk(), Elevation.User, TimeProvider.System).RunAsync(step, null, Token);

        Assert.Equal((AgentRunStatus.Completed, null), (result.Status, result.Error));
    }

    /// <summary>A client whose run says what its script says, then completes.</summary>
    private sealed class Answering(Func<AgentRun, IAgentEventSink, Task> script) : IAgentClient
    {
        public string Name => "one";

        public long KeptBack { get; init; }

        public AgentClientCapabilities Capabilities => new(
            Streaming: true,
            Thinking: true,
            WritableWhileWorking: true,
            AgentConversationHandling.Rendered,
            SchemaEnforcedOutput: false,
            AgentToolsOwner.Harness,
            AgentToolsOwner.Harness,
            ReportsCost: false,
            [],
            ProviderType: "none",
            ToldModelBy: "the test") { ContextKeptBack = KeptBack };

        public async Task<AgentRunResult> RunAsync(AgentRun run, IAgentEventSink events, CancellationToken cancellationToken)
        {
            await script(run, events);

            return new AgentRunResult(AgentRunStatus.Completed, Model: run.Model, FinalText: "done");
        }
    }
}
