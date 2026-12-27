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
    /// The fill is what the last answer's request sent, read from a cache or not, with what it wrote; the growth the most one
    /// answer added, none until two were measured, and no less where an answer thrown away left less. A session and a move to
    /// another model begin it anew - a session handed the conversation, and a move to another key of the model, do not, for the
    /// conversation is the same - and what is no answer of the conversation leaves it as it stood.
    /// </summary>
    [Fact]
    public void TheFill_IsTheLastAnswersOwn_AndTheGrowthTheLargestOfThisConversation()
    {
        var fill = new AgentContextFill();
        var session = new SessionStarted("one", "a-model", "hash", [], [], HandedConversation: false, "a-provider");

        Assert.Null(fill.Read(session, 1000));
        Assert.Equal(new ContextFill(100, 1000), fill.Read(Answered(new AgentUsage(10, 20, 30, 25, 15, 3)), 1000));
        Assert.Equal(new ContextFill(180, 1000, 80), fill.Read(Answered(Used(180)), 1000));
        Assert.Null(fill.Read(new UsageReported(Used(900), Used(900)), 1000));
        Assert.Equal(new ContextFill(150, 1000, 80), fill.Read(Answered(Used(150)), 1000));
        Assert.Equal(new ContextFill(240, 1000, 90), fill.Read(Answered(Used(240)), 1000));
        Assert.Null(fill.Read(Answered(Used(250)), null));

        Assert.Null(fill.Read(session, 1000));
        Assert.Equal(new ContextFill(500, 1000), fill.Read(Answered(Used(500)), 1000));
        Assert.Equal(new ContextFill(510, 1000, 10), fill.Read(Answered(Used(510)), 1000));

        Assert.Null(fill.Read(new FallbackStarted("a-model", "a-provider", "one", "a-model", "a-provider", "one", "limit", "sent again", 2, ThrewAway: false, CreditAsked: false, "KEY_ONE", "KEY_TWO", "high", "low"), 1000));
        Assert.Equal(new ContextFill(515, 1000, 10), fill.Read(Answered(Used(515)), 1000));
        Assert.Null(fill.Read(session with { HandedConversation = true }, 1000));
        Assert.Equal(new ContextFill(518, 1000, 10), fill.Read(Answered(Used(518)), 1000));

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
            ["usage", "100 of 1000", "usage", "130 of 1000, 30", "usage", "moved", "usage", "140 of 500"],
            Told());

        await Ran(client, [Entry("a-model", 0), Entry("b-model", 0)]);

        Assert.DoesNotContain(Told(), told => told.Contains(" of ", StringComparison.Ordinal));
    }

    /// <summary>
    /// A conversation is nearly full where its room is less than two answers of its largest growth, not one answer earlier: the
    /// room what its context holds less what it holds and what its client keeps back. One of a single answer never is, however
    /// full, for nothing of it was measured; nor is one another model goes on with, until two of its answers were. Red where the
    /// room is held against one growth, against a share of the context, or without what is kept back.
    /// </summary>
    [Theory]
    [InlineData(0, 1000)]
    [InlineData(300, 1300)]
    public void AConversation_IsNearlyFull_WhereItsRoomIsLessThanTwoOfItsLargestAnswers(long keptBack, long context)
    {
        var fill = new AgentContextFill { KeptBack = keptBack };

        void After(long tokens, bool nearlyFull)
        {
            _ = fill.Read(Answered(Used(tokens)), context);
            Assert.Equal(nearlyFull, fill.NearlyFull);
        }

        After(500, nearlyFull: false);
        After(600, nearlyFull: false);
        After(800, nearlyFull: true);
        After(610, nearlyFull: true);
        After(600, nearlyFull: false);
        After(601, nearlyFull: true);

        _ = fill.Read(new SessionStarted("one", "a-model", "hash", [], [], HandedConversation: false, "a-provider"), context);
        Assert.False(fill.NearlyFull);
        After(990, nearlyFull: false);
        After(995, nearlyFull: true);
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

        await Ran(Client(), [Entry("a-model", 449)], handsOff: true);
        await Ran(Client(), [Entry("a-model", 450)], handsOff: true);
        await Ran(Client(), [Entry("a-model", 449)]);

        Assert.Equal([false, true, false, false, null, null], seen);
    }

    /// <summary>What the step's stored stream tells of usage, of the fill and of a move, in order.</summary>
    private List<string> Told()
        => [.. new OrchestrationStore(Disk(), _harness.Output).ReadStepStream(StepDirectory).Select(@event => @event switch
        {
            UsageReported => "usage",
            FallbackStarted => "moved",
            ContextFill fill => $"{fill.Tokens} of {fill.Context}{(fill.Growth is { } growth ? $", {growth}" : string.Empty)}",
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
