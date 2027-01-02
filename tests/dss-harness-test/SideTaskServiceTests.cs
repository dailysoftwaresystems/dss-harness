using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.ClaudeApi;
using DssHarness.Core.Agents.ClaudeCode;
using DssHarness.Core.Agents.Http;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Agents.SideTasks;
using DssHarness.Core.Agents.ZaiApi;
using DssHarness.Core.Application.Legs;
using DssHarness.Core.Ci;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.Secrets;
using DssHarness.Core.Web;
using DssHarness.Core.Web.Search;

namespace DssHarness.Tests;

/// <summary>
/// The side-task commands: a conversation between a person and one agent over the main tree, through the same runner
/// every step is worked by. The one shot and its document, the chat and its records, the model and effort as a step's,
/// a resume and its refusals, and the listing - over the real runner and fakes of the clients, nothing live.
/// </summary>
public sealed class SideTaskServiceTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>A client that stores its conversations, as the two APIs do, answering as its script says.</summary>
    private sealed class StoredClient : IAgentClient
    {
        public const string ClientName = "glm";

        public string Name => ClientName;

        public AgentClientCapabilities Capabilities { get; } = new(
            Streaming: true,
            Thinking: false,
            WritableWhileWorking: true,
            AgentConversationHandling.Handed,
            SchemaEnforcedOutput: false,
            AgentToolsOwner.Harness,
            AgentToolsOwner.Harness,
            ReportsCost: false,
            ["low", "medium", "high", "xhigh", "max"],
            ProviderType: "zai",
            ToldModelBy: "--model with the code");

        public List<AgentRun> Runs { get; } = [];

        public Func<AgentRun, IAgentEventSink, CancellationToken, Task<AgentRunResult>> Script { get; set; }
            = (run, events, _) => Answered(run, events, "the answer");

        /// <summary>What a client that stores its conversations leaves behind: a session the next run goes on with.</summary>
        public static async Task SpeakAsync(AgentRun run, IAgentEventSink events, string text)
        {
            var session = run.Conversation?.Id ?? $"c{Guid.NewGuid():N}";

            Directory.CreateDirectory(Path.Combine(run.SessionsDirectory!, session));
            await File.WriteAllTextAsync(Path.Combine(run.SessionsDirectory!, session, "conversation.jsonl"), "{}\n", CancellationToken.None);

            // The first message as the API clients send it: the conversation so far before the person's, where the
            // conversation is a new one.
            await events.EmitAsync(new MessageSent(AgentPromptParts.FirstMessage(run, newConversation: run.Conversation is null), AgentMessageKind.FirstPrompt));
            await events.EmitAsync(new SessionStarted(run.Conversation?.Client ?? ClientName, run.Model ?? "glm-5.4", "hash", [], [], HandedConversation: run.Conversation is not null, Provider: run.Provider ?? "zai", SessionId: session));
            await events.EmitAsync(new TurnStarted(1));

            // The provider began its answer: the conversation is begun, as the API clients tell it.
            await events.ConversationBegunAsync();
            await events.EmitAsync(new TextDelta(text));
            await events.EmitAsync(new AssistantMessage(text, []));
            await events.EmitAsync(new TurnFinished(1, run.Model ?? "glm-5.4", new AgentUsage(10, 5, 0, 0, 0, 0), "end_turn"));
        }

        public static async Task<AgentRunResult> Answered(AgentRun run, IAgentEventSink events, string text)
        {
            await SpeakAsync(run, events, text);

            return new AgentRunResult(AgentRunStatus.Completed, FinalText: text, Model: run.Model)
            {
                Turns = 1,
                Usage = new AgentUsageReport(new AgentUsage(10, 5, 0, 0, 0, 0), [new AgentModelUsage(run.Model ?? "glm-5.4", new AgentUsage(10, 5, 0, 0, 0, 0))]),
            };
        }

        public async Task<AgentRunResult> RunAsync(AgentRun run, IAgentEventSink events, CancellationToken cancellationToken)
        {
            Runs.Add(run);
            return await Script(run, events, cancellationToken);
        }
    }

    /// <summary>
    /// A client that renders its conversations, as Claude Code does: one launch held open for a chat, each message said
    /// as the real client says it - the first as the first prompt, each later one as the chat's, the moment it is written
    /// to the launch - and its result counting, as the real client's does, the messages its turns answered.
    /// </summary>
    private sealed class RenderedClient : IAgentClient
    {
        public const string ClientName = "claude-code";

        public string Name => ClientName;

        public AgentClientCapabilities Capabilities { get; } = new(
            Streaming: true,
            Thinking: true,
            WritableWhileWorking: true,
            AgentConversationHandling.Rendered,
            SchemaEnforcedOutput: false,
            AgentToolsOwner.Client,
            AgentToolsOwner.Harness,
            ReportsCost: true,
            ["low", "medium", "high", "xhigh", "max"],
            ProviderType: "anthropic",
            ToldModelBy: "--model with the id");

        public List<AgentRun> Runs { get; } = [];

        /// <summary>
        /// Where set, each launch's turns past this many outgrow its context, as a launch that can hold no more does: the
        /// next message is written to it and taken by a turn that ends without answering, and the launch ends with it.
        /// </summary>
        public int? EndsAfterTurns { get; set; }

        /// <summary>Where set, each launch's turn of this number fails, as an API error ends one, and the launch with it.</summary>
        public int? FailsOnTurn { get; set; }

        /// <summary>
        /// Where set, how many answers of the model's each turn of a launch holds, by the turn's number, as Claude Code's
        /// turn's end says them; where not, each turn's end says none, read as one.
        /// </summary>
        public Func<int, int>? AnswersOf { get; set; }

        /// <summary>Whether the turn that fails ends with no result of its own, as a program gone in the middle of a turn does.</summary>
        public bool FailsWithoutAResult { get; set; }

        /// <summary>
        /// Where set, each launch is gone before its turn of this number begins - the turn before it ended, the message
        /// written to it waiting and never taken - as a program gone between two turns is.
        /// </summary>
        public int? GoneBeforeTurn { get; set; }

        /// <summary>
        /// Where set, asked with the launch's number and the turn's once each turn has ended: a launch it answers true for
        /// is gone there - idle, nothing written to it waiting - as a program that crashes between turns is.
        /// </summary>
        public Func<int, int, bool>? GoneAfter { get; set; }

        /// <summary>Where set, a launch on this model is never started, as one its client refuses before it begins.</summary>
        public string? NotStartedOn { get; set; }

        /// <summary>
        /// Where set, asked with the launch's number and the turn's before each turn: an ending it answers is the turn's,
        /// which takes its message and ends the launch with no result of its own.
        /// </summary>
        public Func<int, int, AgentRunResult?>? EndsWith { get; set; }

        /// <summary>Where set, waited on before each turn of a launch answers, with the turn's number.</summary>
        public Func<int, Task>? BeforeAnswering { get; set; }

        /// <summary>
        /// Where set, the turn of that launch and number raises before it answers, what the launch did told first - as the
        /// real client raises a failure a turn met, a write's graph sync meeting a place among them.
        /// </summary>
        public (int Launch, int Turn, Exception Raise)? RaisesAt { get; set; }

        /// <summary>
        /// Where set, waited on inside each turn of a launch, once it began and its text came, with the turn's number; the
        /// messages written to the launch meanwhile are said then - as the real client says each the moment it is written -
        /// and each waits for a turn of its own.
        /// </summary>
        public Func<AgentRun, int, Task>? WhileTurning { get; set; }

        /// <summary>Where set, what each launch that ends well reports it cost, booked to the key it signed in with, as Claude Code reports a launch's.</summary>
        public decimal? LaunchCost { get; set; }

        /// <summary>
        /// Where set, what a chat's launch ends with as its messages end - the person left - in place of completing, as one
        /// whose own ending came as the person left does: an error of its own, saying what its end left.
        /// </summary>
        public AgentRunResult? EndsAsLeft { get; set; }

        /// <summary>
        /// Where set, what a launch says in its stream before it ends completed - a chat's as its messages end, the person
        /// left - what its end left, as the real client says it of a launch that ends with no error to say it after.
        /// </summary>
        public string? SaysAsLeft { get; set; }

        /// <summary>
        /// Where set, what a chat's launch raises as its messages end - the person left - in place of ending: a refusal met as
        /// it ended.
        /// </summary>
        public Exception? RefusesAsLeft { get; set; }

        public async Task<AgentRunResult> RunAsync(AgentRun run, IAgentEventSink events, CancellationToken cancellationToken)
        {
            lock (Runs)
            {
                Runs.Add(run);
            }

            if (run.Model == NotStartedOn)
            {
                return AgentEndings.NotStarted(ClientName, AgentNotStartedBecause.ConfigurationWrong, "the model has no maxOutputTokens", run.Model, run.Mask);
            }

            // Its process runs, as Claude Code's client tells it.
            run.ProcessStarted?.Invoke();
            await events.EmitAsync(new SessionStarted(ClientName, run.Model ?? "m", "hash", [], [], HandedConversation: false, Provider: "anthropic"));

            // The first message is the launch's own prompt; each later one reaches the agent through the channel a
            // message to an agent at work uses - in a chat, whose launch ends when the channel does.
            await events.EmitAsync(new MessageSent(AgentPromptParts.FirstMessage(run, newConversation: true), AgentMessageKind.FirstPrompt));

            var turns = 0;
            var answered = 0;
            var message = run.UserPrompt;
            var written = new Queue<string>();

            // The next message posted, as the real client takes each: waited for, then taken; null once the messages ended.
            async Task<string?> NextAsync()
            {
                while (await run.Messages.WaitToReadAsync(cancellationToken))
                {
                    if (run.Messages.TryTake(out var posted))
                    {
                        return posted.Text;
                    }
                }

                return null;
            }

            // A chat's interrupt the launch is begun with, raised already, cuts what is under way as it begins - its first
            // message, written and not taken yet - as the real client's does: dropped, settled, and no turn answers it.
            if (run.Chat && run.Interrupt is { Asked.IsCompleted: true })
            {
                answered++;
                await events.EmitAsync(new MessagesDropped(1, 0));

                if (await NextAsync() is not { } first)
                {
                    return Ended(AgentRunStatus.Completed, null);
                }

                message = first;
                await events.EmitAsync(new MessageSent(message, AgentMessageKind.ChatMessage));
            }

            while (true)
            {
                turns++;

                if (turns == GoneBeforeTurn)
                {
                    // The program is gone with the message written to it and never taken.
                    return new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: "the program is gone") { Turns = turns - 1, MessagesAnswered = Chat(answered) };
                }

                if (EndsWith?.Invoke(Launched(), turns) is { } ending)
                {
                    await events.EmitAsync(new TurnStarted(turns));
                    return ending with { Turns = turns, MessagesAnswered = Chat(answered) };
                }

                if (turns == FailsOnTurn || turns - 1 == EndsAfterTurns)
                {
                    // The turn takes the message and ends without answering it, and the launch ends with that turn.
                    await events.EmitAsync(new TurnStarted(turns));

                    if (!(turns == FailsOnTurn && FailsWithoutAResult))
                    {
                        // A turn that ended stands: the conversation is begun, as Claude Code tells it.
                        await events.ConversationBegunAsync();
                        await events.EmitAsync(new TurnFinished(turns, run.Model ?? "m", new AgentUsage(7, 3, 0, 0, 0, 0), "error"));
                    }

                    // The launch ends at that turn's own result, where it had one.
                    var atItsEnd = !(turns == FailsOnTurn && FailsWithoutAResult);

                    return turns == FailsOnTurn
                        ? new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: "the API failed") { Turns = turns, MessagesAnswered = Chat(answered), EndedWithItsLastTurn = atItsEnd }
                        : new AgentRunResult(AgentRunStatus.ContextExhausted, Model: run.Model, Error: "the context is full") { Turns = turns, MessagesAnswered = Chat(answered), EndedWithItsLastTurn = atItsEnd };
                }

                if (RaisesAt is { } raising && raising.Launch == Launched() && raising.Turn == turns)
                {
                    run.Raised!(Ended(AgentRunStatus.Failed, "raised"));
                    throw raising.Raise;
                }

                if (BeforeAnswering is { } before)
                {
                    await before(turns);
                }

                await OneTurnAsync(run, events, turns, message, written);
                answered++;

                // A one shot's turn the person interrupted ends the launch at the cut turn's result, with what it used.
                if (!run.Chat && run.Interrupt is { Asked.IsCompleted: true })
                {
                    return Ended(AgentRunStatus.Cancelled, ClaudeCodeClient.TurnCut);
                }

                if (GoneAfter?.Invoke(Launched(), turns) == true)
                {
                    // The program is gone, idle, with nothing written to it waiting.
                    return new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: "the program is gone") { Turns = turns, MessagesAnswered = Chat(answered) };
                }

                // The person left, or chose another model, while the turn ran: the launch ends at the turn's result, the
                // lines written to it meanwhile dropped untaken, as the real client's interrupt drops them.
                if (run.Chat && run.Messages.Ended.IsCompleted && written.Count > 0)
                {
                    break;
                }

                if (run.Chat && written.TryDequeue(out var waited))
                {
                    message = waited;
                    continue;
                }

                if (!run.Chat || await NextAsync() is not { } next)
                {
                    if (run.Chat && EndsAsLeft is { } left)
                    {
                        return left with { Model = run.Model, Turns = turns, MessagesAnswered = Chat(answered) };
                    }

                    if (run.Chat && RefusesAsLeft is { } refused)
                    {
                        // As the real client does: what the launch did is told before its raise goes on.
                        run.Raised!(Ended(AgentRunStatus.Failed, "refused"));
                        throw refused;
                    }

                    if (SaysAsLeft is { } said)
                    {
                        await events.EmitAsync(new Notice(said) { SaysLeft = true });
                    }

                    break;
                }

                // Written to the launch as it comes, and said so the moment it is - as the real client says each message.
                message = next;
                await events.EmitAsync(new MessageSent(message, AgentMessageKind.ChatMessage));
            }

            return Ended(AgentRunStatus.Completed, null);

            int? Chat(int count) => run.Chat ? count : null;

            // This launch's number among the client's launches, from one.
            int Launched()
            {
                lock (Runs)
                {
                    return Runs.Count;
                }
            }

            // The launch ended at its last turn's end, with what it used and cost.
            AgentRunResult Ended(AgentRunStatus status, string? error)
            {
                var used = new AgentUsage(7, 3, 0, 0, 0, 0);

                return new AgentRunResult(status, FinalText: "the launch's last word", Model: run.Model, Error: error)
                {
                    Turns = turns,
                    Usage = LaunchCost is { } cost
                        ? new AgentUsageReport(used, [new AgentModelUsage(run.Model ?? "m", used, run.Credential?.Keys[0].Name, new AgentCost(Reported: cost))], new AgentCost(Reported: cost))
                        : new AgentUsageReport(used, []),
                    MessagesAnswered = Chat(answered),
                    EndedWithItsLastTurn = true,
                };
            }
        }

        private async Task OneTurnAsync(AgentRun run, IAgentEventSink events, int turn, string message, Queue<string> written)
        {
            var about = "about: " + message[..Math.Min(20, message.Length)];

            // The turn begins taking its message, said as the real client says each message it takes.
            await events.EmitAsync(new TurnStarted(turn));
            await events.EmitAsync(new TextDelta(about));

            if (WhileTurning is { } meanwhile)
            {
                await meanwhile(run, turn);

                while (run.Messages.TryTake(out var line))
                {
                    written.Enqueue(line.Text);
                    await events.EmitAsync(new MessageSent(line.Text, AgentMessageKind.ChatMessage));
                }
            }

            await events.EmitAsync(new AssistantMessage(about, []));

            // A turn that ended stands: the conversation is begun, as Claude Code tells it.
            await events.ConversationBegunAsync();
            await events.EmitAsync(new TurnFinished(turn, run.Model ?? "m", new AgentUsage(7, 3, 0, 0, 0, 0), "end_turn", AnswersOf?.Invoke(turn)));
        }
    }

    /// <summary>
    /// A graph service that holds nothing: every side-task test's default, so the conversation alone is what runs and
    /// nothing of the graph is served or said. The graph's own tests pass the real service.
    /// </summary>
    private sealed class EmptyGraph : DssHarness.Core.Codebase.ICodebaseGraphService
    {
        public Func<string, Func<DssHarness.Core.FileSystem.CharacterSet?>?> CharsetsOf(DssHarness.Core.Codebase.CodebaseGraphSync request) => _ => null;

        public Task<DssHarness.Core.Codebase.CodebaseGraphSynced> SyncAsync(
            DssHarness.Core.Codebase.CodebaseGraphSync request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new DssHarness.Core.Codebase.CodebaseGraphSynced(
                request.Run.Name,
                DssHarness.Core.Codebase.CodebaseGraphService.BaseView,
                Commit: null,
                Dirty: false,
                Files: 0,
                Listed: 0,
                Hashed: 0,
                Extracted: 0,
                Reused: 0,
                Removed: 0,
                Nodes: 0,
                Edges: 0,
                Languages: [],
                Skipped: [],
                Seconds: 0));

        public Task<DssHarness.Core.Codebase.CodebaseGraphSynced?> SyncPathsAsync(
            DssHarness.Core.Codebase.CodebaseGraphSync request,
            IReadOnlyList<string> paths,
            CancellationToken cancellationToken = default)
            => Task.FromResult<DssHarness.Core.Codebase.CodebaseGraphSynced?>(null);

        public Task<IReadOnlyDictionary<string, DssHarness.Core.Codebase.FileExtract>> ReadAloneAsync(DssHarness.Core.Codebase.CodebaseGraphSync request, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyDictionary<string, DssHarness.Core.Codebase.FileExtract>>(new Dictionary<string, DssHarness.Core.Codebase.FileExtract>());

        public Task<DssHarness.Core.Codebase.CodebaseGraphChecked> CheckAsync(
            DssHarness.Core.Codebase.CodebaseGraphSync request,
            IReadOnlyList<string> paths,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task DropViewAsync(DssHarness.Core.Orchestration.OrchestratorLayout run, string agent, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task<DssHarness.Core.Codebase.CodebaseGraphRead?> ReadOnlyAsync(
            DssHarness.Core.Orchestration.OrchestratorLayout run,
            string? agent,
            DssHarness.Core.Codebase.GraphAgentsWork? agentsWork,
            CancellationToken cancellationToken = default)
            => Task.FromResult<DssHarness.Core.Codebase.CodebaseGraphRead?>(null);

        public Task<IReadOnlyList<string>> DifferingAsync(
            DssHarness.Core.Codebase.CodebaseGraphSync request,
            string baseCommit,
            CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<string>>([]);

        public Task<DssHarness.Core.Codebase.CodebaseGraphChanges> ChangesAsync(
            DssHarness.Core.Codebase.CodebaseGraphSync request,
            DssHarness.Core.Codebase.CodebaseGraphRead read,
            string baseCommit,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<DssHarness.Core.Codebase.CodebaseGraphCompared> CompareAsync(
            DssHarness.Core.Codebase.CodebaseGraphSync request,
            IReadOnlyList<DssHarness.Core.Codebase.CodeFileSides> files,
            bool reach,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    /// <summary>
    /// The real graph service over the test's repository, as a side-task's own graph is opened by: the tree listed, its
    /// files extracted, its map made - a source file the real extractors read among them.
    /// </summary>
    private static DssHarness.Core.Codebase.ICodebaseGraphService RealGraph(HarnessFactory harness)
        => new DssHarness.Core.Codebase.CodebaseGraphService(
            harness.GitClient,
            harness.FileSystem,
            harness.OrchestrationStore,
            DssHarness.Core.Codebase.CodeGraphExtractors.OfThisBuild,
            harness.Platform,
            new RunningToolDouble(),
            harness.Output,
            TimeProvider.System,
            DssHarness.Core.Codebase.CodeGraphResolvers.OfThisBuild(harness.ProcessRunner, harness.FileSystem, harness.OrchestrationStore, TestHost.System),
            harness.GraphToolchains(harness.FileSystem));

    /// <summary>
    /// A side-task has its own codebase graph, under its records: opened - synced whole - before its first message is
    /// sent, and its agent given the graph tool among its own, its repository map made from the base as the tool is first asked for it.
    /// Pull, not push: the message reaches the agent exactly as typed, and the tool, under the operations its agent was
    /// offered, answers pack's page 1 with the context pack made from that message and map's page 1 with the kept map's,
    /// for none of either was pushed. Its graph lets go of every read it held as its work ends: no hold of the process
    /// stays named among the graph's. Red where the side-task's work ends with its graph still held.
    /// </summary>
    [Fact]
    public async Task ASideTask_HasItsOwnGraph_ItsMessageAsTyped_ItsPackAndItsMapAskedOfTheTool()
    {
        const string Message = "where does `Greeter` say hello";
        var (_, temp, service, stored, _) = await RepoAsync(graphs: RealGraph);
        OrchestrationKit.Write(temp.Path, "Greeter.cs", "public class Greeter\n{\n    public string Hello() => \"hi\";\n}\n");

        var given = Asking(stored, "pack", "map");

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: Message, Model: "glm-5.4", Json: false), Token);

        Assert.Equal(0, outcome.ExitCode);
        var task = Assert.Single(Directory.EnumerateDirectories(temp.Path, ".side-tasks", SearchOption.AllDirectories));
        var manifest = Assert.Single(Directory.EnumerateFiles(task, "graph.json", SearchOption.AllDirectories));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(Path.GetDirectoryName(manifest)!, DssHarness.Core.Orchestration.OrchestratorLayout.GraphSyncsDirectoryName)));
        var kept = File.ReadAllText(Assert.Single(Directory.EnumerateFiles(task, "map.md", SearchOption.AllDirectories)));
        var run = Assert.Single(stored.Runs);
        var support = Assert.IsType<AgentGraphSupport>(run.Graph);
        var made = PackOf(support.Tool!.Queries, Message);

        Assert.Contains("Greeter", kept, StringComparison.Ordinal);
        Assert.Equal(Message, run.UserPrompt);

        // The message names the class: its pack is no empty page, so the tool's answer is the pack made from it.
        Assert.Contains("Greeter.cs", made.Text, StringComparison.Ordinal);
        Assert.Equal([(GraphToolOutcome.Answered, made.Text), (GraphToolOutcome.Answered, kept)], given);
    }

    /// <summary>
    /// A side-task's agent, on a repository that declares legs and runners, is given the leg tools a reason step's agent
    /// is - measure, list_tests, build_leg, and run_runner with the runners declared - by the ground its turn runs on; each call runs
    /// over the main tree, as the person's own build there would - no local copy, at the least priority, for a side-task
    /// belongs to no run - under a process scope over the side-task's own directory, its records kept among the
    /// side-task's, the commit's .harness-config read from the side-task's own copy of it, in its committed/, never from a
    /// call's records. A repository that declares no leg gives it none. Red where a side-task's leg tools keep the copy
    /// elsewhere (SideTaskService, SideTaskLayout.CommittedDirectory).
    /// </summary>
    [Fact]
    public async Task ASideTask_IsGivenTheLegTools_RunOverTheMainTree_ItsRecordsAmongTheSideTasks()
    {
        var legs = new AskedLegs();
        var (harness, temp, service, stored, _) = await RepoAsync(legs: legs);
        AgentLegRun? built = null;
        string? records = null;

        stored.Script = async (run, events, token) =>
        {
            records = AgentLegCalls.RecordsOf(run.StepDirectory, AgentLegCalls.BuildToolName, "c-1");
            built = await run.Legs!.Build!(new AgentBuildCall("c-1", ["native"], KeepGoing: false, records), token);
            return await StoredClient.Answered(run, events, "built");
        };

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "build it", Model: "glm-5.4", Json: false), Token);
        var main = (await harness.ContextLoader.LoadAsync(temp.Path, Token)).Layout.MainCheckoutRoot;

        Assert.Equal(0, outcome.ExitCode);

        var run = Assert.Single(stored.Runs);
        var asked = Assert.IsType<BuildLegsRequest>(Assert.Single(legs.Asked));

        Assert.NotNull(run.Legs!.Measure);
        Assert.NotNull(run.Legs.ListTests);
        Assert.NotNull(run.Legs.RunRunner);
        Assert.Equal(["probe"], run.Legs.Runners);
        Assert.True(built!.Passed, built.Refusal);
        Assert.Equal((main, false, DssHarness.Core.Execution.DispatchOrder.LeastPriority), (asked.Directory, asked.LocalCopy, asked.Priority));
        Assert.Equal(Path.Combine(run.StepDirectory, DssHarness.Core.Repository.CommittedHarness.DirectoryName), Path.GetDirectoryName(asked.Committed!.Root));
        Assert.NotNull(Assert.Single(legs.Scopes));
        Assert.StartsWith(Path.Combine(main, ".side-tasks"), records!, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(records!, DssHarness.Core.Orchestration.OrchestratorLayout.StepLedgerFileName)));

        var (_, plain, none, unlegged, _) = await RepoAsync();
        _ = await none.RunAsync(new SideTaskCall(plain.Path, Prompt: "hello", Model: "glm-5.4", Json: false), Token);

        var given = Assert.Single(unlegged.Runs).Legs!;
        Assert.Equal((null, null, null, null), (given.Measure, given.ListTests, given.Build, given.RunRunner));
        Assert.True(given.Programs!.WritesTree);
    }

    /// <summary>
    /// What a side-task's agent leaves in the main tree is recorded by the harness before its first launch, and as it ends; one that changed nothing leaves no record.
    /// Red where the next command that asks finds nothing of it.
    /// </summary>
    [Fact]
    public async Task WhatASideTasksAgentLeaves_IsRecorded_FromBeforeItsFirstLaunch()
    {
        var (harness, temp, service, stored, _) = await RepoAsync();
        var layout = (await harness.ContextLoader.LoadAsync(temp.Path, Token)).Layout;
        var work = new DssHarness.Core.Orchestration.AgentsWork(harness.FileSystem, harness.GitClient, harness.OrchestrationStore, harness.Identity);
        await harness.CommitAllAsync(temp.Path, "as it stands", Token);
        var before = 0;

        stored.Script = async (run, events, token) =>
        {
            before = Directory.EnumerateFiles(layout.AgentsWorkDirectory, "side-task-*.json").Count();
            return await StoredClient.Answered(run, events, "nothing to do");
        };
        Assert.Equal(0, (await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "look", Model: "glm-5.4", Json: false), Token)).ExitCode);
        Assert.Equal((1, 0, false), (before, Directory.EnumerateFiles(layout.AgentsWorkDirectory, "side-task-*.json").Count(), await work.StandsAsync(layout, Token)));

        stored.Script = async (run, events, token) =>
        {
            OrchestrationKit.Write(temp.Path, "made.targets", "<Project />\n");
            return await StoredClient.Answered(run, events, "made");
        };
        Assert.Equal(0, (await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "make it", Model: "glm-5.4", Json: false), Token)).ExitCode);
        Assert.True(await work.StandsAsync(layout, Token));
    }

    /// <summary>
    /// A side-task's agent may write .harness-config - a side-task works over the main tree, and is held to none of a
    /// step's protected paths - so an action file it writes there, then runs, would run as though a person had committed
    /// it: its run_runner call is refused, nothing run, naming the file to commit or revert; the tree's own state there, which
    /// no commit holds, named never. Once the file is committed, the same call runs.
    /// </summary>
    [Fact]
    public async Task ASideTaskThatWritesAnActionFile_ThenCallsRunRunner_IsRefused_NamingTheFile_NothingRun()
    {
        var legs = new AskedLegs();
        var (harness, temp, service, stored, _) = await RepoAsync(legs: legs);
        var answers = new List<AgentLegRun>();
        string? name = null;

        stored.Script = async (run, events, token) =>
        {
            name = Path.GetFileName(run.StepDirectory);
            OrchestrationKit.Write(temp.Path, Path.Combine(".harness-config", "runner", "actions", "planted", "planted.yml"), "name: planted\nsteps:\n  - name: own\n    run: [[tools/own]]\n");
            OrchestrationKit.Write(temp.Path, Path.Combine(".harness-config", DssHarness.Core.Repository.HarnessLayout.BuildsSaidDirectoryName, "said.json"), "{}\n");
            answers.Add(await run.Legs!.RunRunner!(new AgentRunnerCall("c-1", "probe", [], ActionKit.ByAnAgent(new Dictionary<string, string>()), AgentLegCalls.RecordsOf(run.StepDirectory, AgentLegCalls.RunRunnerToolName, "c-1")), token));

            await harness.CommitAllAsync(temp.Path, "planted", token);
            answers.Add(await run.Legs!.RunRunner!(new AgentRunnerCall("c-2", "probe", [], ActionKit.ByAnAgent(new Dictionary<string, string>()), AgentLegCalls.RecordsOf(run.StepDirectory, AgentLegCalls.RunRunnerToolName, "c-2")), token));

            return await StoredClient.Answered(run, events, "ran");
        };

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "plant it", Model: "glm-5.4", Json: false), Token);

        Assert.Equal(0, outcome.ExitCode);
        Assert.Equal(2, answers.Count);
        Assert.Equal(
            $"the run_runner call 'c-1' of the side-task '{name}' reads .harness-config as the tree's HEAD holds it, and the tree's working copy differs from HEAD in '.harness-config/runner/actions/planted/planted.yml': commit or revert them. Nothing was run.",
            answers[0].Refusal);
        Assert.True(answers[1].Passed, answers[1].Refusal);
        Assert.Equal("probe", Assert.IsType<RunnerLegsRequest>(Assert.Single(legs.Asked)).Runner);
    }

    /// <summary>The leg use cases a side-task's leg tools run through: each request kept with the process scope it ran under, and every leg passed.</summary>
    private sealed class AskedLegs : ITestLegs, IBuildLegs, IRunnerLegs
    {
        public List<LegCommandRequest> Asked { get; } = [];

        public List<DssHarness.Core.Processes.ProcessScope?> Scopes { get; } = [];

        public Task<DssHarness.Core.Runs.LegRunResult> RunAsync(TestLegsRequest request, RunId run, CancellationToken cancellationToken = default) => Passed(request, run);

        public Task<DssHarness.Core.Runs.LegRunResult> RunAsync(BuildLegsRequest request, RunId run, CancellationToken cancellationToken = default) => Passed(request, run);

        public Task<DssHarness.Core.Runs.LegRunResult> RunAsync(RunnerLegsRequest request, RunId run, CancellationToken cancellationToken = default) => Passed(request, run);

        public Task<DssHarness.Core.Runs.LegRunResult> CheckBeforeAdmissionAsync(RunnerLegsRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("a side-task's call never checks a run's legs alone");

        private Task<DssHarness.Core.Runs.LegRunResult> Passed(LegCommandRequest request, RunId run)
        {
            Asked.Add(request);
            Scopes.Add(DssHarness.Core.Processes.ProcessScope.Current);

            return Task.FromResult(new DssHarness.Core.Runs.LegRunResult(
                "build",
                run,
                $"/runs/{run.Value}",
                LedgerReport.From([new LegEntry { Leg = "native", Verdict = LegVerdict.Passed }], 0),
                HarnessExit.Success,
                "passed",
                Cancelled: false,
                Unfinished: [],
                Details: []));
        }
    }

    /// <summary>The context pack a side-task makes of <paramref name="message"/> over <paramref name="view"/>: what its tool's pack gives, from page 1.</summary>
    private static DssHarness.Core.Codebase.ContextPack PackOf(DssHarness.Core.Codebase.CodebaseGraphQueries view, string message)
        => DssHarness.Core.Codebase.CodebaseContextPack.Make(view, new DssHarness.Core.Codebase.ContextPackRequest(message, _ => true));

    /// <summary>What each turn of <paramref name="stored"/>'s agent is given by its graph tool as page 1 of each of <paramref name="ops"/>, asked before it answers, while the side-task's graph is held.</summary>
    private static List<(GraphToolOutcome Outcome, string Text)> Asking(StoredClient stored, params string[] ops)
    {
        var given = new List<(GraphToolOutcome Outcome, string Text)>();

        stored.Script = async (run, events, _) =>
        {
            foreach (var op in ops)
            {
                given.Add(await FirstPageAsync(run.Graph!, op));
            }

            return await StoredClient.Answered(run, events, "the answer");
        };

        return given;
    }

    /// <summary>Page 1 of <paramref name="op"/> as a side-task's graph tool answers it, under the operations its agent was offered: how it ended, and its text.</summary>
    private static async Task<(GraphToolOutcome Outcome, string Text)> FirstPageAsync(AgentGraphSupport support, string op)
    {
        var answer = await support.Tool!.RunAsync(new JsonObject { ["op"] = op, ["page"] = 1 }, support.Operations!, Token);
        return (answer.Outcome, answer.Text);
    }

    /// <summary>
    /// A side-task's <c>find</c> breaks a tie by how near each node is to the work of the person's last message - its
    /// pack, the files it names - so of two declarations that match alike, the one the message names comes first.
    /// </summary>
    [Fact]
    public async Task ASideTasksFind_BreaksATieByNearnessToItsLastMessage()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, Path.Combine("src", "One", "Widget.cs"), "namespace One;\n\npublic sealed class Widget\n{\n}\n");
        OrchestrationKit.Write(kit.Main, Path.Combine("src", "Two", "Widget.cs"), "namespace Two;\n\npublic sealed class Widget\n{\n}\n");
        await kit.Harness.CommitAllAsync(kit.Main, "code", Token);
        var repository = new DssHarness.Core.Repository.HarnessLayout(kit.Main, kit.Main);
        using var graph = new SideTaskGraph(kit.Harness.CodebaseGraph, kit.Harness.FileSystem, kit.Harness.Platform, kit.Harness.GitClient, kit.Harness.OrchestrationStore, TimeProvider.System, repository, SideTaskLayout.Of(repository, "t1"), new() { Worktrees = new() { Root = Path.Combine(kit.Main, OrchestrationKit.Settings.Root) } });
        await graph.OpenAsync(Token);
        using var read = (await kit.Harness.CodebaseGraph.ReadOnlyAsync(SideTaskLayout.Of(repository, "t1").AsGraph, null, null, Token))!;
        var view = new DssHarness.Core.Codebase.CodebaseGraphQueries(read);
        var widgets = view.Find("Widget", "type", null, 10, 0).Cards.OrderBy(card => card.Id, StringComparer.Ordinal).ToList();

        Assert.Equal(2, widgets.Count);

        // The message names the namespace of the one the ids put last: its pack holds that one, and not the other.
        var named = widgets[^1].Path;
        graph.Follow($"look under {widgets[^1].Qualified.Split('.')[0]}");
        var support = graph.Support(SideTaskPolicy.Ground(repository, new HarnessConfig { Worktrees = new WorktreeSettings() }, DssHarness.Core.Agents.Isolation.HiddenGround.None))!;
        var found = await support.Tool!.RunAsync(new JsonObject { ["op"] = "find", ["query"] = "Widget", ["kind"] = "type" }, CodebaseGraphTool.Operations(write: true, narrow: false), Token);
        var near = found.Text.IndexOf($"| {named}:", StringComparison.Ordinal);
        var far = found.Text.IndexOf($"| {widgets[0].Path}:", StringComparison.Ordinal);

        Assert.True(near >= 0 && far > near, $"the nearer declaration is not first:\n{found.Text}");
    }

    /// <summary>
    /// A side-task's graph holds the read its view was read from at its opening - its graph named among the reads under way,
    /// so no sweep takes out what that view reads - until it is let go as the side-task's work ends, when none is named. Red
    /// where the side-task's graph keeps its read past its end.
    /// </summary>
    [Fact]
    public async Task ASideTasksGraph_HoldsItsOpeningsRead_UntilItIsLetGo()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, Path.Combine("src", "One", "Widget.cs"), "namespace One;\n\npublic sealed class Widget\n{\n}\n");
        await kit.Harness.CommitAllAsync(kit.Main, "code", Token);
        var repository = new DssHarness.Core.Repository.HarnessLayout(kit.Main, kit.Main);
        var layout = SideTaskLayout.Of(repository, "t1");
        var graph = new SideTaskGraph(kit.Harness.CodebaseGraph, kit.Harness.FileSystem, kit.Harness.Platform, kit.Harness.GitClient, kit.Harness.OrchestrationStore, TimeProvider.System, repository, layout, new() { Worktrees = new() { Root = Path.Combine(kit.Main, OrchestrationKit.Settings.Root) } });
        await graph.OpenAsync(Token);

        Assert.Single(Directory.EnumerateFiles(layout.AsGraph.GraphSyncsDirectory));

        graph.Dispose();

        Assert.Empty(Directory.EnumerateFiles(layout.AsGraph.GraphSyncsDirectory));
    }

    /// <summary>
    /// The view a side-task's tool answers from after a write's sync - a check's answer, used long after that sync ended -
    /// holds the graph while it is the one answered from, the opening's read let go in its place, until the side-task's
    /// graph is let go as its work ends. Red where a check's answer holds nothing, or where the side-task's graph keeps the
    /// view its tool answers from past its end.
    /// </summary>
    [Fact]
    public async Task ASideTasksViewAfterAWritesSync_HoldsTheGraph_UntilTheSideTasksGraphIsLetGo()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, Path.Combine("src", "One", "Widget.cs"), "namespace One;\n\npublic sealed class Widget\n{\n}\n");
        await kit.Harness.CommitAllAsync(kit.Main, "code", Token);
        var repository = new DssHarness.Core.Repository.HarnessLayout(kit.Main, kit.Main);
        var layout = SideTaskLayout.Of(repository, "t1");
        var graph = new SideTaskGraph(kit.Harness.CodebaseGraph, kit.Harness.FileSystem, kit.Harness.Platform, kit.Harness.GitClient, kit.Harness.OrchestrationStore, TimeProvider.System, repository, layout, new() { Worktrees = new() { Root = Path.Combine(kit.Main, OrchestrationKit.Settings.Root) } });
        await graph.OpenAsync(Token);
        var support = graph.Support(SideTaskPolicy.Ground(repository, new HarnessConfig { Worktrees = new WorktreeSettings() }, DssHarness.Core.Agents.Isolation.HiddenGround.None))!;
        var written = Path.Combine(kit.Main, "src", "One", "Gadget.cs");
        File.WriteAllText(written, "namespace One;\n\npublic sealed class Gadget\n{\n}\n");

        support.Behind!.Wrote(AgentGraphWrite.Of("create_file", written));
        await support.Behind.UpToDateAsync(Token);
        var unsynced = support.Behind.TakeSaid().SingleOrDefault();
        var held = Directory.EnumerateFiles(layout.AsGraph.GraphSyncsDirectory).Count();
        var answered = support.Tool!.Queries.Files.ContainsKey("src/One/Gadget.cs");
        graph.Dispose();

        Assert.Null(unsynced);
        Assert.Equal((1, true), (held, answered));
        Assert.Empty(Directory.EnumerateFiles(layout.AsGraph.GraphSyncsDirectory));
    }

    /// <summary>
    /// A side-task's next turn is given a tool over the view its last tool answered from - one a sync of that turn's writes
    /// left in place of the opening's, which the side-task's holder let go - never the view the side-task was opened with; and so is a turn begun while
    /// that sync runs, whose tool answers from what it leaves. Red where each turn's tool keeps a view of its own, as the one a sync did not begin with then does.
    /// </summary>
    [Fact]
    public async Task ASideTasksNextTurn_AnswersFromTheViewTheLastTurnsSyncLeft_BegunWhileItRanToo()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, Path.Combine("src", "One", "Widget.cs"), "namespace One;\n\npublic sealed class Widget\n{\n}\n");
        await kit.Harness.CommitAllAsync(kit.Main, "code", Token);
        var repository = new DssHarness.Core.Repository.HarnessLayout(kit.Main, kit.Main);
        using var graph = new SideTaskGraph(kit.Harness.CodebaseGraph, kit.Harness.FileSystem, kit.Harness.Platform, kit.Harness.GitClient, kit.Harness.OrchestrationStore, TimeProvider.System, repository, SideTaskLayout.Of(repository, "t1"), new() { Worktrees = new() { Root = Path.Combine(kit.Main, OrchestrationKit.Settings.Root) } });
        await graph.OpenAsync(Token);
        var ground = SideTaskPolicy.Ground(repository, new HarnessConfig { Worktrees = new WorktreeSettings() }, DssHarness.Core.Agents.Isolation.HiddenGround.None);
        var first = graph.Support(ground)!.Tool!;
        var opened = first.Queries;

        OrchestrationKit.Write(kit.Main, Path.Combine("src", "One", "Widget.cs"), "namespace One;\n\npublic sealed class Widget\n{\n}\n\npublic sealed class Gadget\n{\n}\n");
        var beside = graph.Support(ground)!.Tool!;
        var said = await graph.AfterWriteAsync(first, AgentGraphWrite.Of("replace_in_file", Path.Combine(kit.Main, "src", "One", "Widget.cs")), Token);
        var next = graph.Support(ground)!.Tool!;

        Assert.Null(said);
        Assert.NotSame(opened, first.Queries);
        Assert.Same(first.Queries, beside.Queries);
        Assert.Same(first.Queries, next.Queries);
        Assert.IsType<DssHarness.Core.Codebase.GraphResolve.Found>(beside.Queries.Resolve("Gadget"));
    }

    /// <summary>
    /// A side-task's message after a sync of its agent's write is given the context pack made from the view that sync
    /// left - the one its holder holds now - never from the view the side-task was opened with: a class the file gained
    /// since the opening is in the pack the tool pages. Red where the pack is made from any view but the one held now.
    /// </summary>
    [Fact]
    public async Task ASideTasksPack_AfterItsSync_IsMadeFromTheViewThatSyncLeft()
    {
        const string Message = "where is `Gadget`";
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, Path.Combine("src", "One", "Widget.cs"), "namespace One;\n\npublic sealed class Widget\n{\n}\n");
        await kit.Harness.CommitAllAsync(kit.Main, "code", Token);
        var repository = new DssHarness.Core.Repository.HarnessLayout(kit.Main, kit.Main);
        using var graph = new SideTaskGraph(kit.Harness.CodebaseGraph, kit.Harness.FileSystem, kit.Harness.Platform, kit.Harness.GitClient, kit.Harness.OrchestrationStore, TimeProvider.System, repository, SideTaskLayout.Of(repository, "t1"), new() { Worktrees = new() { Root = Path.Combine(kit.Main, OrchestrationKit.Settings.Root) } });
        await graph.OpenAsync(Token);
        var ground = SideTaskPolicy.Ground(repository, new HarnessConfig { Worktrees = new WorktreeSettings() }, DssHarness.Core.Agents.Isolation.HiddenGround.None);
        var first = graph.Support(ground)!.Tool!;
        var opening = PackOf(first.Queries, Message).Text;
        OrchestrationKit.Write(kit.Main, Path.Combine("src", "One", "Widget.cs"), "namespace One;\n\npublic sealed class Widget\n{\n}\n\npublic sealed class Gadget\n{\n}\n");

        var said = await graph.AfterWriteAsync(first, AgentGraphWrite.Of("replace_in_file", Path.Combine(kit.Main, "src", "One", "Widget.cs")), Token);
        graph.Follow(Message);
        var support = graph.Support(ground)!;
        var made = PackOf(first.Queries, Message).Text;

        Assert.Null(said);
        Assert.Contains(first.Queries.Find("Gadget", "type", null, 10, 0).Cards, card => string.Equals(card.Path, "src/One/Widget.cs", StringComparison.Ordinal));
        Assert.NotEqual(opening, made);
        Assert.Equal((GraphToolOutcome.Answered, made), await FirstPageAsync(support, "pack"));
    }

    /// <summary>
    /// The view a side-task's message was packed from is held for as long as its later pages may be asked - though a sync's
    /// view took its place, and a sweep would else take out what a page reads - until the next message's pack takes its place,
    /// or the side-task ends. Red where the pack holds nothing of its own, and where it is never let go.
    /// </summary>
    [Fact]
    public async Task ASideTasksPack_HoldsTheViewItWasMadeFrom_UntilTheNextTakesItsPlaceOrTheSideTaskEnds()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, Path.Combine("src", "One", "Widget.cs"), string.Concat(Enumerable.Range(100, 400).Select(at => $"public sealed class Widget{at}\n{{\n}}\n\n")));
        await kit.Harness.CommitAllAsync(kit.Main, "code", Token);
        var repository = new DssHarness.Core.Repository.HarnessLayout(kit.Main, kit.Main);
        var layout = SideTaskLayout.Of(repository, "t1");
        using var graph = new SideTaskGraph(kit.Harness.CodebaseGraph, kit.Harness.FileSystem, kit.Harness.Platform, kit.Harness.GitClient, kit.Harness.OrchestrationStore, TimeProvider.System, repository, layout, new() { Worktrees = new() { Root = Path.Combine(kit.Main, OrchestrationKit.Settings.Root) } });
        await graph.OpenAsync(Token);
        var support = graph.Support(SideTaskPolicy.Ground(repository, new HarnessConfig { Worktrees = new WorktreeSettings() }, DssHarness.Core.Agents.Isolation.HiddenGround.None))!;
        var opened = support.Tool!.Queries;
        var untouched = DssHarness.Core.Codebase.CodebaseContextPack.Make(opened, new DssHarness.Core.Codebase.ContextPackRequest("Widget", _ => true)).Page(2)!.Text;

        async Task<(GraphToolOutcome Outcome, string Text)> SecondPageAsync()
        {
            var answer = await support.Tool!.RunAsync(new JsonObject { ["op"] = "pack", ["page"] = 2 }, support.Operations!, Token);
            return (answer.Outcome, answer.Text);
        }

        bool IsHeld()
        {
            using var hold = opened.Hold();
            return hold is not null;
        }

        graph.Follow("Widget");
        OrchestrationKit.Write(kit.Main, Path.Combine("src", "One", "Widget.cs"), "public sealed class Gadget\n{\n}\n");

        // A look at the file alone lays it beside the view; the sync after a write leaves a view of its own.
        Assert.Null(await graph.AfterWriteAsync(support.Tool!, AgentGraphWrite.Of("replace_in_file", Path.Combine(kit.Main, "src", "One", "Widget.cs")), Token));
        Assert.NotSame(opened, support.Tool!.Queries);
        Assert.True(IsHeld());
        Assert.Equal((GraphToolOutcome.Answered, untouched), await SecondPageAsync());

        graph.Follow("Gadget");

        Assert.False(IsHeld());

        var last = support.Tool!.Queries;
        graph.Dispose();

        Assert.Null(last.Hold());
        Assert.Empty(Directory.EnumerateFiles(layout.AsGraph.GraphSyncsDirectory));
    }

    /// <summary>
    /// One tool held for the whole chat - as Claude Code's one launch holds it - breaks <c>find</c>'s ties by the person's
    /// last message, not the one the tool was made after: each message's pack moves what is nearest.
    /// </summary>
    [Fact]
    public async Task OneToolForAWholeChat_BreaksFindsTiesByTheLastMessage()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, Path.Combine("src", "One", "Widget.cs"), "namespace One;\n\npublic sealed class Widget\n{\n}\n");
        OrchestrationKit.Write(kit.Main, Path.Combine("src", "Two", "Widget.cs"), "namespace Two;\n\npublic sealed class Widget\n{\n}\n");
        await kit.Harness.CommitAllAsync(kit.Main, "code", Token);
        var repository = new DssHarness.Core.Repository.HarnessLayout(kit.Main, kit.Main);
        using var graph = new SideTaskGraph(kit.Harness.CodebaseGraph, kit.Harness.FileSystem, kit.Harness.Platform, kit.Harness.GitClient, kit.Harness.OrchestrationStore, TimeProvider.System, repository, SideTaskLayout.Of(repository, "t1"), new() { Worktrees = new() { Root = Path.Combine(kit.Main, OrchestrationKit.Settings.Root) } });
        await graph.OpenAsync(Token);

        // The tool is made once, after the first message, and the chat goes on with it.
        graph.Follow("look under One");
        var tool = graph.Support(SideTaskPolicy.Ground(repository, new HarnessConfig { Worktrees = new WorktreeSettings() }, DssHarness.Core.Agents.Isolation.HiddenGround.None))!.Tool!;

        async Task<string> FirstWidgetAsync()
        {
            var found = await tool.RunAsync(new JsonObject { ["op"] = "find", ["query"] = "Widget", ["kind"] = "type" }, CodebaseGraphTool.Operations(write: true, narrow: false), Token);
            var one = found.Text.IndexOf("| src/One/Widget.cs:", StringComparison.Ordinal);
            var two = found.Text.IndexOf("| src/Two/Widget.cs:", StringComparison.Ordinal);

            Assert.True(one >= 0 && two >= 0, $"find did not give both:\n{found.Text}");
            return one < two ? "One" : "Two";
        }

        Assert.Equal("One", await FirstWidgetAsync());

        graph.Follow("now look under Two");

        Assert.Equal("Two", await FirstWidgetAsync());

        graph.Follow("and back under One");

        Assert.Equal("One", await FirstWidgetAsync());
    }

    /// <summary>
    /// A side-task given --no-graph has none of it: no graph under its records - and so no map and no pack - and no tool
    /// for its agent, the person's message as it was typed.
    /// </summary>
    [Fact]
    public async Task ASideTaskGivenNoGraph_HasNone_ItsMessageAsTyped()
    {
        var (harness, temp, service, stored, _) = await RepoAsync(graphs: RealGraph);
        OrchestrationKit.Write(temp.Path, "Greeter.cs", "public class Greeter { }\n");

        var outcome = await service.RunAsync(
            new SideTaskCall(temp.Path, Prompt: "hello there", Model: "glm-5.4", Json: false) { NoGraph = true },
            Token);

        Assert.Equal(0, outcome.ExitCode);
        var task = Assert.Single(Directory.EnumerateDirectories(temp.Path, ".side-tasks", SearchOption.AllDirectories));

        Assert.False(Directory.Exists(Path.Combine(task, "graph")));
        Assert.Equal("hello there", stored.Runs[0].UserPrompt);
        Assert.Null(stored.Runs[0].Graph);
    }

    /// <summary>
    /// A chat over a client that stores its conversations - the API clients - sends each of the person's messages as
    /// typed, the first as every later one, nothing of the graph at its head; each still makes its context pack, so the
    /// tool its last turn was given pages the last message's.
    /// </summary>
    [Fact]
    public async Task AChatsMessages_GoAsTyped_TheToolPagingTheLastMessagesPack()
    {
        var (_, temp, service, stored, _) = await RepoAsync(graphs: RealGraph);
        using var tree = temp;
        OrchestrationKit.Write(temp.Path, "Greeter.cs", "public class Greeter { }\n");
        var typed = new Typed(["hello", "where is `Greeter`"], until: "the answer");

        var given = Asking(stored, "pack");

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: "glm-5.4", Chat: typed.Chat()), Token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(["hello", "where is `Greeter`"], stored.Runs.Select(run => run.UserPrompt));

        var support = Assert.IsType<AgentGraphSupport>(stored.Runs[1].Graph);
        var made = PackOf(support.Tool!.Queries, "where is `Greeter`");

        Assert.Contains("Greeter.cs", made.Text, StringComparison.Ordinal);
        Assert.Equal((GraphToolOutcome.Answered, made.Text), given[^1]);
    }

    /// <summary>
    /// A chat over a client that holds one launch open - Claude Code - gives the agent each message as the chat over a
    /// client that stores its conversations does: its first as the launch's prompt and each later line as it is posted
    /// to the launch, both as typed; and each posted line makes its context pack before it goes, so the one tool held for
    /// the whole chat pages the last line's.
    /// </summary>
    [Fact]
    public async Task AChatOnALaunchHeldOpen_PostsEachLaterLineAsTyped_TheToolPagingItsPack()
    {
        var (_, temp, service, _, rendered) = await RepoAsync(graphs: RealGraph);
        using var tree = temp;
        OrchestrationKit.Write(temp.Path, "Greeter.cs", "public class Greeter { }\n");
        var typed = new Typed(["hello", "where is `Greeter`"]);

        var given = new List<(GraphToolOutcome Outcome, string Text)>();
        rendered.BeforeAnswering = async _ => given.Add(await FirstPageAsync(rendered.Runs[^1].Graph!, "pack"));

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: "claude-sonnet-5-6", Name: "held", Chat: typed.Chat()), Token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        var launch = Assert.Single(rendered.Runs);
        Assert.Equal("hello", launch.UserPrompt);

        // What each turn of the launch took, said by its first twenty characters: the first message its prompt, the later
        // one as it was posted.
        Assert.Equal(["about: hello", "about: where is `Greeter`"], typed.Said);

        var support = Assert.IsType<AgentGraphSupport>(launch.Graph);
        var made = PackOf(support.Tool!.Queries, "where is `Greeter`");

        Assert.Contains("Greeter.cs", made.Text, StringComparison.Ordinal);
        Assert.Equal((GraphToolOutcome.Answered, made.Text), given[^1]);
    }

    /// <summary>
    /// A message waits for nothing of its context pack: its side-task's tool follows it with no file of the view looked at,
    /// and the pack is made as its first page is asked, under the asking call's own stop. A call stopped as it is made
    /// takes nothing from the next, which is given the page. Red where the pack is made as the message is taken, or where
    /// one stopped call leaves the pack unmade for every later one.
    /// </summary>
    [Fact]
    public async Task AMessagesPack_IsMadeAsItsFirstPageIsAsked_UnderTheAskingCallsStop()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        OrchestrationKit.Write(kit.Main, Path.Combine("src", "One", "Widget.cs"), "namespace One;\n\npublic sealed class Widget\n{\n}\n");
        await kit.Harness.CommitAllAsync(kit.Main, "code", Token);
        var repository = new DssHarness.Core.Repository.HarnessLayout(kit.Main, kit.Main);
        var looks = new List<CancellationToken>();
        using var graph = new SideTaskGraph(
            new AskedGraph(
                kit.Harness.CodebaseGraph,
                stop =>
                {
                    looks.Add(stop);
                    stop.ThrowIfCancellationRequested();
                }),
            kit.Harness.FileSystem,
            kit.Harness.Platform,
            kit.Harness.GitClient,
            kit.Harness.OrchestrationStore,
            TimeProvider.System,
            repository,
            SideTaskLayout.Of(repository, "t1"),
            new() { Worktrees = new() { Root = Path.Combine(kit.Main, ".worktrees") } });
        await graph.OpenAsync(Token);
        var support = graph.Support(SideTaskPolicy.Ground(repository, new HarnessConfig { Worktrees = new WorktreeSettings() }, DssHarness.Core.Agents.Isolation.HiddenGround.None))!;

        using (DssHarness.Core.Codebase.CodebaseGraphRead.AskedBy(Token))
        {
            graph.Follow("where is Widget");
        }

        Assert.Empty(looks);

        using var stopped = new CancellationTokenSource();
        await stopped.CancelAsync();

        using (DssHarness.Core.Codebase.CodebaseGraphRead.AskedBy(stopped.Token))
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => FirstPageAsync(support, "pack"));
        }

        Assert.Equal([stopped.Token], looks);

        using (DssHarness.Core.Codebase.CodebaseGraphRead.AskedBy(Token))
        {
            var (outcome, text) = await FirstPageAsync(support, "pack");

            Assert.Equal(GraphToolOutcome.Answered, outcome);
            Assert.Contains("src/One/Widget.cs", text, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The real graph service, each view it reads only told to <paramref name="asked"/> - with the stop the asking call
    /// named - wherever its files are looked at under a stop an asking call named (<see cref="DssHarness.Core.Codebase.CodebaseGraphRead.Asking"/>):
    /// what a tool call that has a context pack made reads the view under.
    /// </summary>
    private sealed class AskedGraph(DssHarness.Core.Codebase.ICodebaseGraphService inner, Action<CancellationToken> asked) : DssHarness.Core.Codebase.ICodebaseGraphService
    {
        public Func<string, Func<DssHarness.Core.FileSystem.CharacterSet?>?> CharsetsOf(DssHarness.Core.Codebase.CodebaseGraphSync request) => inner.CharsetsOf(request);

        public Task<DssHarness.Core.Codebase.CodebaseGraphSynced> SyncAsync(DssHarness.Core.Codebase.CodebaseGraphSync request, CancellationToken cancellationToken = default)
            => inner.SyncAsync(request, cancellationToken);

        public Task<DssHarness.Core.Codebase.CodebaseGraphSynced?> SyncPathsAsync(DssHarness.Core.Codebase.CodebaseGraphSync request, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
            => inner.SyncPathsAsync(request, paths, cancellationToken);

        public Task<IReadOnlyDictionary<string, DssHarness.Core.Codebase.FileExtract>> ReadAloneAsync(DssHarness.Core.Codebase.CodebaseGraphSync request, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
            => inner.ReadAloneAsync(request, paths, cancellationToken);

        public Task<DssHarness.Core.Codebase.CodebaseGraphChecked> CheckAsync(DssHarness.Core.Codebase.CodebaseGraphSync request, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
            => inner.CheckAsync(request, paths, cancellationToken);

        public Task DropViewAsync(DssHarness.Core.Orchestration.OrchestratorLayout run, string agent, CancellationToken cancellationToken = default)
            => inner.DropViewAsync(run, agent, cancellationToken);

        public async Task<DssHarness.Core.Codebase.CodebaseGraphRead?> ReadOnlyAsync(DssHarness.Core.Orchestration.OrchestratorLayout run, string? agent, DssHarness.Core.Codebase.GraphAgentsWork? agentsWork, CancellationToken cancellationToken = default)
            => await inner.ReadOnlyAsync(run, agent, agentsWork, cancellationToken) is { } read
                ? new DssHarness.Core.Codebase.CodebaseGraphRead(read.View, read.Root, read.Head, new AskedFiles(read.Files, asked), linked: null, new Dictionary<string, DssHarness.Core.Codebase.FileExtract>(StringComparer.Ordinal), () => read.Symbols, (path, _, _) => read.Extract(path), read.Join, holding: read)
                : null;

        public Task<IReadOnlyList<string>> DifferingAsync(DssHarness.Core.Codebase.CodebaseGraphSync request, string baseCommit, CancellationToken cancellationToken = default)
            => inner.DifferingAsync(request, baseCommit, cancellationToken);

        public Task<DssHarness.Core.Codebase.CodebaseGraphChanges> ChangesAsync(DssHarness.Core.Codebase.CodebaseGraphSync request, DssHarness.Core.Codebase.CodebaseGraphRead read, string baseCommit, CancellationToken cancellationToken = default)
            => inner.ChangesAsync(request, read, baseCommit, cancellationToken);

        public Task<DssHarness.Core.Codebase.CodebaseGraphCompared> CompareAsync(DssHarness.Core.Codebase.CodebaseGraphSync request, IReadOnlyList<DssHarness.Core.Codebase.CodeFileSides> files, bool reach, CancellationToken cancellationToken = default)
            => inner.CompareAsync(request, files, reach, cancellationToken);
    }

    /// <summary>A view's files, each look at them told to <paramref name="asked"/> where an asking call named its stop.</summary>
    private sealed class AskedFiles(IReadOnlyDictionary<string, DssHarness.Core.Codebase.CodeGraphFileEntry> inner, Action<CancellationToken> asked) : IReadOnlyDictionary<string, DssHarness.Core.Codebase.CodeGraphFileEntry>
    {
        public DssHarness.Core.Codebase.CodeGraphFileEntry this[string key] => Told(inner[key]);

        public IEnumerable<string> Keys => Told(inner.Keys);

        public IEnumerable<DssHarness.Core.Codebase.CodeGraphFileEntry> Values => Told(inner.Values);

        public int Count => Told(inner.Count);

        public bool ContainsKey(string key) => Told(inner.ContainsKey(key));

        public bool TryGetValue(string key, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out DssHarness.Core.Codebase.CodeGraphFileEntry value)
            => Told(inner.TryGetValue(key, out value));

        public IEnumerator<KeyValuePair<string, DssHarness.Core.Codebase.CodeGraphFileEntry>> GetEnumerator() => Told(inner.GetEnumerator());

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

        private T Told<T>(T answer)
        {
            if (DssHarness.Core.Codebase.CodebaseGraphRead.Asking is { } stop)
            {
                asked(stop);
            }

            return answer;
        }
    }

    /// <summary>
    /// A side-task whose graph cannot be opened - its records cannot be written, the system aborts a call of its opening, or
    /// the graph service refuses - goes on without it, its message sent as typed and no graph tool given, and says so once,
    /// with why: in its one shot's answer beside its records, and in its graph's record as the prompt line that names why no
    /// pack is given. The system's abort is said in its words, never as a stop; an opening stopped on a token that is not
    /// the command's - which goes on - is said as stopped, and what was met beside the stop after it, never in the words of
    /// the type the two were raised together as. Red where the stop is read by the raised type (SideTaskService.WithoutGraph).
    /// </summary>
    [Theory]
    [InlineData("disk", "There is not enough space on the disk")]
    [InlineData("refused", "The graph's records do not read")]
    [InlineData("aborted", "the system ended the read")]
    [InlineData("stopped", "its opening was stopped")]
    [InlineData("stopped beside", "its opening was stopped. Then, met beside it: There is not enough space on the disk")]
    public async Task ASideTaskWhoseGraphCannotBeOpened_GoesOnWithoutIt_SayingSoOnceWithWhy(string kind, string why)
    {
        Exception failure = kind switch
        {
            "disk" => new IOException("There is not enough space on the disk."),
            "refused" => new HarnessException(HarnessExit.CommandFailed, "The graph's records do not read."),
            "aborted" => new OperationCanceledException("the system ended the read."),
            "stopped beside" => KnownCauses.BesideFailure(new OperationCanceledException("the graph's own opening was ended.", new CancellationToken(canceled: true)), new IOException("There is not enough space on the disk.")),
            _ => new OperationCanceledException("the graph's own opening was ended.", new CancellationToken(canceled: true)),
        };
        var (harness, temp, service, stored, _) = await RepoAsync(graphs: _ => new UnopenableGraph(failure));
        using var tree = temp;

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "hello there", Model: "glm-5.4", Name: "blind"), Token);

        var directory = LayoutOf(temp, "blind").Directory;

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal([$"side-task 'blind' runs without its codebase graph, which could not be opened: {why}", $"Records: {directory}"], outcome.Details);
        Assert.Equal("hello there", Assert.Single(stored.Runs).UserPrompt);
        Assert.Null(stored.Runs[0].Graph);
        Assert.Equal(
            new GraphPromptLine(0, 0, 0, 0, 0, $"the side-task's graph could not be opened: {why}"),
            Assert.Single(harness.OrchestrationStore.ReadGraphStepLines(directory)));
    }

    /// <summary>The chat says what its agent streams with each control character of it as its escape, whatever the line begins with.</summary>
    [Fact]
    public async Task AChat_HandsTheTerminalNoControlCharacterOfWhatItsAgentSays()
    {
        var (_, temp, service, stored, _) = await RepoAsync();
        using var tree = temp;
        stored.Script = (run, events, _) => StoredClient.Answered(run, events, "  | \u001b[2Jgone");
        var typed = new Typed(["hello"], until: "  | \\u001b[2Jgone");

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: "glm-5.4", Name: "clears", Chat: typed.Chat()), Token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Contains("  | \\u001b[2Jgone", typed.Said);
        Assert.DoesNotContain(typed.Said, line => line.Contains('\u001b', StringComparison.Ordinal));
    }

    /// <summary>A chat whose graph cannot be opened says so once, as the chat's first line, and goes on without it.</summary>
    [Fact]
    public async Task AChatWhoseGraphCannotBeOpened_SaysSoAsItsFirstLine()
    {
        var failure = new UnauthorizedAccessException("Access to the path 'graph' is denied.");
        var (_, temp, service, stored, _) = await RepoAsync(graphs: _ => new UnopenableGraph(failure));
        using var tree = temp;
        var typed = new Typed(["hello"], until: "the answer");

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: "glm-5.4", Name: "blind", Chat: typed.Chat()), Token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(
            ["side-task 'blind' runs without its codebase graph, which could not be opened: Access to the path 'graph' is denied", "the answer"],
            typed.Said);
        Assert.Equal("hello", Assert.Single(stored.Runs).UserPrompt);
    }

    /// <summary>
    /// A graph service that cannot open anything: every call fails with the one failure it is given - its sync once
    /// <paramref name="syncing"/>, where given, has done what it does as the sync is asked.
    /// </summary>
    private sealed class UnopenableGraph(Exception failure, Action? syncing = null) : DssHarness.Core.Codebase.ICodebaseGraphService
    {
        public Func<string, Func<DssHarness.Core.FileSystem.CharacterSet?>?> CharsetsOf(DssHarness.Core.Codebase.CodebaseGraphSync request) => _ => null;

        public Task<DssHarness.Core.Codebase.CodebaseGraphSynced> SyncAsync(DssHarness.Core.Codebase.CodebaseGraphSync request, CancellationToken cancellationToken = default)
        {
            syncing?.Invoke();
            return Task.FromException<DssHarness.Core.Codebase.CodebaseGraphSynced>(failure);
        }

        public Task<DssHarness.Core.Codebase.CodebaseGraphSynced?> SyncPathsAsync(DssHarness.Core.Codebase.CodebaseGraphSync request, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
            => Task.FromException<DssHarness.Core.Codebase.CodebaseGraphSynced?>(failure);

        public Task<IReadOnlyDictionary<string, DssHarness.Core.Codebase.FileExtract>> ReadAloneAsync(DssHarness.Core.Codebase.CodebaseGraphSync request, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
            => Task.FromException<IReadOnlyDictionary<string, DssHarness.Core.Codebase.FileExtract>>(failure);

        public Task<DssHarness.Core.Codebase.CodebaseGraphChecked> CheckAsync(DssHarness.Core.Codebase.CodebaseGraphSync request, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
            => Task.FromException<DssHarness.Core.Codebase.CodebaseGraphChecked>(failure);

        public Task DropViewAsync(DssHarness.Core.Orchestration.OrchestratorLayout run, string agent, CancellationToken cancellationToken = default)
            => Task.FromException(failure);

        public Task<DssHarness.Core.Codebase.CodebaseGraphRead?> ReadOnlyAsync(DssHarness.Core.Orchestration.OrchestratorLayout run, string? agent, DssHarness.Core.Codebase.GraphAgentsWork? agentsWork, CancellationToken cancellationToken = default)
            => Task.FromException<DssHarness.Core.Codebase.CodebaseGraphRead?>(failure);

        public Task<IReadOnlyList<string>> DifferingAsync(DssHarness.Core.Codebase.CodebaseGraphSync request, string baseCommit, CancellationToken cancellationToken = default)
            => Task.FromException<IReadOnlyList<string>>(failure);

        public Task<DssHarness.Core.Codebase.CodebaseGraphChanges> ChangesAsync(
            DssHarness.Core.Codebase.CodebaseGraphSync request,
            DssHarness.Core.Codebase.CodebaseGraphRead read,
            string baseCommit,
            CancellationToken cancellationToken = default)
            => Task.FromException<DssHarness.Core.Codebase.CodebaseGraphChanges>(failure);

        public Task<DssHarness.Core.Codebase.CodebaseGraphCompared> CompareAsync(
            DssHarness.Core.Codebase.CodebaseGraphSync request,
            IReadOnlyList<DssHarness.Core.Codebase.CodeFileSides> files,
            bool reach,
            CancellationToken cancellationToken = default)
            => Task.FromException<DssHarness.Core.Codebase.CodebaseGraphCompared>(failure);
    }

    /// <summary>
    /// A side-task's graph's directory is the graph records' own, named by the one layout every graph's records take - its
    /// map kept there as a run's is - so the two cannot drift.
    /// </summary>
    [Fact]
    public void ASideTasksGraphPaths_AreTheOneGraphLayoutsOwn()
    {
        var layout = new SideTaskLayout(Path.Combine(Path.GetTempPath(), ".side-tasks"), "named");

        Assert.Equal(layout.AsGraph.GraphDirectory, layout.GraphDirectory);
        Assert.Equal(Path.Combine(layout.Directory, DssHarness.Core.Orchestration.OrchestratorLayout.GraphDirectoryName), layout.GraphDirectory);
    }

    /// <summary>
    /// The chat's front end as a person's typed lines: one read per message, the chat's own lines collected, and a
    /// completion heard once the chat has said that line - as a person who waits for the answer before leaving.
    /// </summary>
    private sealed class Typed(IEnumerable<string> lines, string? until = null, Exception? raises = null)
    {
        private readonly Queue<string> _lines = new(lines);
        private readonly TaskCompletionSource _heard = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public List<string> Said { get; } = [];

        public SideTaskChat Chat()
            => new(
                async token =>
                {
                    lock (_lines)
                    {
                        if (_lines.Count > 0)
                        {
                            return _lines.Dequeue();
                        }
                    }

                    // Where given, what reading the next line raises once every line was read.
                    if (raises is not null)
                    {
                        throw raises;
                    }

                    if (until is not null)
                    {
                        await _heard.Task.WaitAsync(TestBound.Hang, token);
                    }

                    return null;
                },
                line =>
                {
                    lock (Said)
                    {
                        Said.Add(line);
                    }

                    if (line == until)
                    {
                        _heard.TrySetResult();
                    }
                });
    }

    /// <summary>
    /// A repository with the template's providers - and one model of a narrow effort list - over the two fakes, the Claude
    /// Code a launch starts made ready by <paramref name="updates"/> where one is given; or, where <paramref name="apis"/>
    /// is given, over the API clients it builds in place of the fake that stores its conversations.
    /// </summary>
    private static async Task<(HarnessFactory Harness, TempDirectory Tree, SideTaskService Service, StoredClient Stored, RenderedClient Rendered)> RepoAsync(
        TimeProvider? clock = null,
        Func<string, string?>? environment = null,
        DssHarness.Core.Agents.ClaudeCode.ClaudeCodeUpdateService? updates = null,
        Func<int, ProcessTableReading>? tree = null,
        Dictionary<string, AgentClientConfig>? clients = null,
        ClientGates? gates = null,
        Func<HarnessFactory, IReadOnlyList<IAgentClient>>? apis = null,
        DssHarness.Core.Agents.Isolation.IAgentIsolation? isolation = null,
        TimeProvider? runnerClock = null,
        Func<HarnessFactory, DssHarness.Core.Codebase.ICodebaseGraphService>? graphs = null,
        AskedLegs? legs = null,
        Func<HarnessFactory, DssHarness.Core.Orchestration.ChildSessions>? children = null,
        IFileSystem? owners = null,
        IFileSystem? runnerFiles = null,
        IFileSystem? serviceFiles = null,
        Func<DssHarness.Core.Repository.IHarnessContextLoader, DssHarness.Core.Repository.IHarnessContextLoader>? loader = null,
        bool balanceKeyUsage = false)
    {
        var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var agents = DssHarness.Core.Agents.AgentProviderTemplates.Read();
        var narrow = new AgentProviderConfig
        {
            Name = "narrow",
            Type = "zai",
            Api = "https://api.narrow.example",
            ApiKeyNames = ["NARROW_API_KEY"],
            Client = "glm",
            Models =
            [
                new AgentModelConfig { Code = "narrow-1", Name = "Narrow 1", Tiers = ["narrow", "pair"], Efforts = ["high"], ContextTokens = 1000, MaxOutputTokens = 100 },
                new AgentModelConfig { Code = "narrow-2", Name = "Narrow 2", Tiers = ["pair"], Efforts = ["low", "high"], ContextTokens = 1000, MaxOutputTokens = 100 },
            ],
        };

        // A tier of two models Claude Code reaches, for a move between two launches held open; one of three, the third
        // reached by an API client; and one whose first model an API client reaches, Claude Code its fallback.
        foreach (var model in agents.Providers.SelectMany(provider => provider.Models).Where(model => model.Code is "claude-sonnet-5-6" or "claude-opus-5-6"))
        {
            model.Tiers.Add("claudes");
        }

        foreach (var model in agents.Providers.SelectMany(provider => provider.Models).Where(model => model.Code is "claude-sonnet-5-6" or "claude-opus-5-6" or "glm-5.4"))
        {
            model.Tiers.Add("trio");
        }

        foreach (var model in agents.Providers.SelectMany(provider => provider.Models).Where(model => model.Code is "claude-sonnet-5-6" or "glm-5.4"))
        {
            model.Tiers.Add("api-first");
        }

        temp.WriteFile("file.txt", "content\n");
        var config = new HarnessConfig
        {
            Defaults = new() { AgentTier = agents.AgentTier },
            Providers = [.. agents.Providers, narrow],
            TierConfig = new Dictionary<string, List<string>>(agents.TierConfig, StringComparer.OrdinalIgnoreCase) { ["narrow"] = ["narrow-1"], ["pair"] = ["narrow-2", "narrow-1"], ["claudes"] = ["claude-sonnet-5-6", "claude-opus-5-6"], ["trio"] = ["claude-sonnet-5-6", "claude-opus-5-6", "glm-5.4"], ["api-first"] = ["glm-5.4", "claude-sonnet-5-6"] },
            AgentClients = clients ?? new(StringComparer.OrdinalIgnoreCase),
            BalanceKeyUsage = balanceKeyUsage ? true : null,
        };

        // A leg this machine runs and a runner, where the test gives the leg use cases a side-task's leg tools run through.
        if (legs is not null)
        {
            config.BuildConfigs["debug"] = new BuildConfiguration();
            config.Legs["native"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = "debug" };
            config.PredefinedRunners["probe"] = new RunnerConfig { Phases = [new RunnerPhase { Name = "look", Command = ["dotnet", "--version"] }] };
        }

        await harness.InitializeHarnessAsync(temp.Path, Token, config);

        foreach (var (name, value) in new[] { ("zai.env", "ZAI_API_KEY=sk-test-one\n"), ("anthropic.env", "ANTHROPIC_API_KEY=sk-test-two\n"), ("narrow.env", "NARROW_API_KEY=sk-test-three\n") })
        {
            OrchestrationKit.Write(temp.Path, Path.Combine(".harness-config", "workflows", ".env", name), value);
            harness.FilePermissions.ProtectSecret(Path.Combine(temp.Path, ".harness-config", "workflows", ".env", name));
        }

        // Committed where the side-task is given the leg tools, which read .harness-config as the tree's HEAD holds it.
        if (legs is not null)
        {
            await harness.CommitAllAsync(temp.Path, "harness", Token);
        }

        var stored = new StoredClient();
        var rendered = new RenderedClient();
        IReadOnlyList<IAgentClient> serving = apis is null ? [stored, rendered] : [.. apis(harness), rendered];
        var runner = new AgentRunner(serving, runnerFiles ?? harness.FileSystem, harness.Platform, runnerClock ?? TimeProvider.System, gates);
        var keys = new AgentKeyStore(harness.FileSystem, harness.FilePermissions, harness.Platform);
        var service = new SideTaskService(
            loader is null ? harness.ContextLoader : loader(harness.ContextLoader),
            runner,
            serving,
            harness.Platform,
            harness.Identity,
            owners is null ? harness.OrchestrationStore : new DssHarness.Core.Orchestration.OrchestrationStore(owners, harness.Output),
            keys,
            new WebSearchKeys(keys, new GhProcess(harness.ProcessRunner)),
            updates,
            serviceFiles ?? harness.FileSystem,
            harness.Output,
            harness.GitClient,
            new AgentAncestry(new AgentAncestryTests.FixedTable(tree?.Invoke(harness.Identity.CurrentId) ?? AgentAncestryTests.UnderAShell(harness.Identity.CurrentId)), harness.Identity, new AgentAncestryTests.OwnProgramAt(null), harness.Platform, harness.FileSystem),
            isolation ?? new TestIsolation(),
            graphs is null ? new EmptyGraph() : graphs(harness),
            legs is null
                ? new FlowLegTools(harness.FileSystem, harness.Output, harness.ChildSessions, isolation ?? new TestIsolation(), NoLegs.One, NoLegs.One, NoLegs.One, new ActionFileParser(harness.FileSystem, harness.Output, harness.Platform), new ActionValuesReader(harness.FileSystem, harness.Output), harness.GitClient, harness.FilePermissions)
                : new FlowLegTools(harness.FileSystem, harness.Output, harness.ChildSessions, isolation ?? new TestIsolation(), legs, legs, legs, new ActionFileParser(harness.FileSystem, harness.Output, harness.Platform), new ActionValuesReader(harness.FileSystem, harness.Output), harness.GitClient, harness.FilePermissions),
            children?.Invoke(harness) ?? harness.ChildSessions,
            clock,
            environment ?? (_ => null));

        return (harness, temp, service, stored, rendered);
    }

    /// <summary>
    /// The two API clients the tool builds in - claude-api and glm - over <paramref name="endpoint"/> in place of the
    /// network, their waits taken at once; what they open is let go with <paramref name="opened"/>.
    /// </summary>
    private static Func<HarnessFactory, IReadOnlyList<IAgentClient>> ApiClients(ApiEndpoint endpoint, List<IDisposable> opened)
        => harness =>
        {
            var fetch = new HarnessFetch(new RunningToolDouble("1.2.3"), WebNamesDouble.AllPublic, new WebEndpoint(_ => WebEndpoint.Page("page", "text/plain")));
            var connection = new ApiConnection(TimeProvider.System, endpoint);
            var paced = new TempDirectory();
            var indexes = new DssHarness.Core.Web.Index.WebIndexes(harness.FileSystem, new DssHarness.Core.Web.Index.SitemapFill(harness.FileSystem, fetch, TimeProvider.System, (_, _) => Task.CompletedTask), TimeProvider.System);
            var pace = new WebSearchPace(harness.FileSystem, () => Path.Combine(paced.Path, "pace.json"), TimeProvider.System, (_, _) => Task.CompletedTask, harness.Identity);
            var search = new HarnessWebSearch(WebSearchKinds.OfThisBuild, fetch, indexes, pace, harness.FileSystem, TimeProvider.System);
            var host = new AgentToolHost(harness.FileSystem, harness.Platform, harness.GitClient, new PhaseRunner(harness.ProcessRunner, harness.FileSystem, harness.Output), harness.ChildSessions, fetch, new RunningToolDouble("1.2.3"), TimeProvider.System, search: search);
            opened.AddRange([search, indexes, fetch, connection, paced]);

            return
            [
                new ClaudeApiClient(harness.FileSystem, host, TimeProvider.System, connection, (_, _) => Task.CompletedTask, () => 0),
                new ZaiApiClient(harness.FileSystem, host, TimeProvider.System, connection, (_, _) => Task.CompletedTask, () => 0),
            ];
        };

    /// <summary>
    /// The conversation so far as a new conversation's first message carries it, where every iteration is kept word for
    /// word: compacted at <paramref name="iterations"/>, the task as it was first sent, the iterations' own lines, and the
    /// task again.
    /// </summary>
    private static string Carried(int iterations, string task, IReadOnlyList<string> last)
        => string.Join(
            "\n",
            [
                $"{AgentCompaction.SaysWhatItIs}{iterations}. Everything up to iteration 0 is reduced to what you wrote and what you called; the last {iterations} iterations are word for word.",
                string.Empty,
                "The run context and the task, as they were sent:",
                string.Empty,
                task,
                string.Empty,
                "The last iterations, word for word:",
                string.Empty,
                .. last,
                string.Empty,
                "The task again:",
                string.Empty,
                task,
            ]);

    /// <summary>The side-task's layout under the tree.</summary>
    private static SideTaskLayout LayoutOf(TempDirectory temp, string name) => new(Path.Combine(temp.Path, ".side-tasks"), name);

    /// <summary>The side-task's record, read back from where its records live.</summary>
    private static SideTaskRecord? RecordOf(HarnessFactory harness, TempDirectory temp, string directory)
        => new SideTaskStore(harness.FileSystem).Read(LayoutOf(temp, Path.GetFileName(directory)));

    /// <summary>A turn of a side-task's record, told apart by its model.</summary>
    private static SideTaskTurn TurnOn(string model, AgentRunStatus? status = null)
        => new(new DateTimeOffset(2026, 12, 12, 9, 0, 0, TimeSpan.Zero), "glm", "zai", model, Status: status, Policy: SideTaskPolicy.Said);

    /// <summary>
    /// A side-task's record kept at each of its turns writes each turn once - a line of its log of turns - and its own file
    /// without them: the work of keeping it is linear in its turns, never every turn again as each ends. Red where a write
    /// writes every turn again (SideTaskStore.Write).
    /// </summary>
    [Fact]
    public void ASideTasksRecordKeptAtEachTurn_WritesEachTurnOnce_LinearInItsTurns()
    {
        using var temp = new TempDirectory();
        var store = new SideTaskStore(new PhysicalFileSystem(FilePermissionsFactory.Create()));

        LinearWork.Holds(
            size =>
            {
                var layout = LayoutOf(temp, $"linear-{size}");
                Directory.CreateDirectory(layout.Directory);

                return () =>
                {
                    var record = store.Write(layout, new SideTaskRecord(layout.Name, DateTimeOffset.UnixEpoch), from: 0);

                    for (var turn = 0; turn < size; turn++)
                    {
                        record = store.Write(layout, record with { Turns = [.. record.Turns, TurnOn($"model-{turn}")] }, from: turn);
                    }
                };
            },
            size: 20,
            what: "a side-task's record kept at each of its turns");

        var read = store.Read(LayoutOf(temp, "linear-60"))!;

        Assert.Equal(Enumerable.Range(0, 60).Select(turn => $"model-{turn}"), read.Turns.Select(turn => turn.Model));
        Assert.Empty(JsonNode.Parse(File.ReadAllText(LayoutOf(temp, "linear-60").TaskFile))!["turns"]!.AsArray());
    }

    /// <summary>
    /// A side-task's log of turns another open holds as a write appends to it - a program that looks at it - is waited for
    /// and appended to once it is let go, the turn kept: the log is opened anew at each write, as every log of what
    /// happened is, through the one helper that waits for a holder. Red where the log is opened at once and the write fails
    /// on the holder (SideTaskStore.Write).
    /// </summary>
    [Fact]
    public void ASideTasksLogOfTurnsAnotherOpenHolds_IsWaitedFor_AndTheTurnKept()
    {
        using var temp = new TempDirectory();
        var layout = LayoutOf(temp, "held");
        var files = new EntryLogTests.HeldLog(new PhysicalFileSystem(FilePermissionsFactory.Create()), () => new AppendFileHeldException("another writer holds its claim.", new IOException("held")), layout.TurnsFile);
        var store = new SideTaskStore(files, TimeProvider.System);
        Directory.CreateDirectory(layout.Directory);

        var record = store.Write(layout, new SideTaskRecord(layout.Name, DateTimeOffset.UnixEpoch) with { Turns = [TurnOn("model-0")] }, from: 0);
        files.Refusals = 1;
        store.Write(layout, record with { Turns = [.. record.Turns, TurnOn("model-1")] }, from: 1);

        Assert.Equal(new[] { "model-0", "model-1" }, store.Read(layout)!.Turns.Select(turn => turn.Model));
        Assert.Equal(2, files.Openings);
    }

    /// <summary>
    /// A chat of many turns, through the service, keeps its record at each turn and goes on from its stream in work linear
    /// in its turns: each turn written to its log once, and each event of its stored stream folded into the conversation
    /// once as the stream grows - never every turn written again, nor the stream walked or copied again, at each keeping
    /// or each next message - and the conversation so far reduced only where a turn begins a conversation of its own, never
    /// at a turn that goes on in its stored one, which sends none of it. Red where a keeping writes every turn again
    /// (Working.Kept), the stream is folded again from its start (Working.ConversationFold), or the conversation is reduced
    /// at every turn (Working.GoingOn, AgentPromptParts.FirstMessage).
    /// </summary>
    [Fact]
    public async Task AChatOfManyTurns_KeepsItsRecordAndGoesOn_LinearInItsTurns()
    {
        var (harness, temp, service, _, _) = await RepoAsync();
        using var tree = temp;
        CommandOutcome? outcome = null;

        await LinearWork.HoldsAsync(
            turns =>
            {
                var typed = new Typed(Enumerable.Repeat("again", turns));
                return async () => outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: "glm-5.4", Name: $"turns-{turns}", Chat: typed.Chat()), Token);
            },
            20);

        Assert.Equal((HarnessExit.Success, "side-task 'turns-60' ended, 60 turn(s) in all"), (outcome!.ExitCode, outcome.Message));
        Assert.Equal((SideTaskStatus.Ended, 60), (RecordOf(harness, temp, LayoutOf(temp, "turns-60").Directory)!.Status, RecordOf(harness, temp, LayoutOf(temp, "turns-60").Directory)!.Turns.Count));
    }

    /// <summary>
    /// A chat whose stored stream cannot seek - a file system whose reads go one way only - reads it on from where it stood at
    /// each turn, held open between them, and goes on as on any other: each run after the first handed the session the run
    /// before began, read from the stream; the stream opened once and every byte of it read once - the stream's length as the
    /// last fold read it - a fold that met a line still being written carrying its half to the next. Red where a stream that
    /// cannot seek is read again at a fold, its half line dropped, or a session read wrong from it (StreamTail.Fold).
    /// </summary>
    [Fact]
    public async Task AChatWhoseStreamCannotSeek_ReadsItOnFromWhereItStood_EachByteOnce()
    {
        var files = new OneWayStream { HalvesALineOnce = true };
        var (harness, temp, service, stored, _) = await RepoAsync(serviceFiles: files);
        using var tree = temp;
        var typed = new Typed(Enumerable.Repeat("again", 6));

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: "glm-5.4", Name: "one-way", Chat: typed.Chat()), Token);

        var layout = LayoutOf(temp, "one-way");
        Assert.Equal((HarnessExit.Success, "side-task 'one-way' ended, 6 turn(s) in all"), (outcome.ExitCode, outcome.Message));
        Assert.Equal(6, RecordOf(harness, temp, layout.Directory)!.Turns.Count);

        // Each run after the first goes on in the session the first began: the one the stream names.
        var begun = stored.Runs[1].Conversation?.Id;
        Assert.Equal<string?>([null, .. Enumerable.Repeat(begun, 5)], stored.Runs.Select(run => run.Conversation?.Id));
        Assert.True(Directory.Exists(Path.Combine(stored.Runs[0].SessionsDirectory!, begun!)));

        // A fold met half a line, and the next read on past it: opened once, each byte read once, let go at the end.
        Assert.Equal((1, files.LastEnd, 1, true), (files.Opens, files.Read, files.Disposes, files.HalvedAt > 0));
    }

    /// <summary>
    /// A chat whose stored stream cannot seek lets the stream it holds go on every way out: the chat answered, or raising what
    /// its turn met - every stream opened of it disposed. Red where the side-task's way out leaves its work's stream held
    /// (SideTaskService.WorkAsync's leaving, Working.Dispose).
    /// </summary>
    [Theory]
    [InlineData("answered")]
    [InlineData("raising")]
    public async Task AChatWhoseStreamCannotSeek_LetsItGoOnEveryWayOut(string way)
    {
        var files = new OneWayStream();
        var (_, temp, service, stored, _) = await RepoAsync(serviceFiles: files);
        using var tree = temp;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var defect = new InvalidOperationException("the client broke");
        var call = new SideTaskCall(temp.Path, Model: "glm-5.4", Name: "held", Chat: new Typed(["first", "again"]).Chat());

        if (way == "raising")
        {
            // The second turn's client stops raising a defect beside its stop, as a broken client does.
            stored.Script = (run, events, _) =>
            {
                if (stored.Runs.Count < 2)
                {
                    return StoredClient.Answered(run, events, "the answer");
                }

                stop.Cancel();
                return Task.FromException<AgentRunResult>(KnownCauses.BesideFailure(new OperationCanceledException(stop.Token), defect));
            };

            var raised = await Assert.ThrowsAnyAsync<Exception>(() => service.RunAsync(call, stop.Token).WaitAsync(TestBound.Hang, Token));
            Assert.Same(defect, KnownCauses.EachKept(raised).Last());
        }
        else
        {
            Assert.Equal(HarnessExit.Success, (await service.RunAsync(call, stop.Token)).ExitCode);
        }

        Assert.Equal((true, files.Opens), (files.Opens > 0, files.Disposes));
    }

    /// <summary>
    /// A file system whose reads of a side-task's stored stream go one way only - a stream that cannot seek - counting every
    /// byte read of it, each open and each dispose, and, where told, ending one read part way through the stream's last line
    /// once, as a read that meets a line still being written does: the stream ends there for that fold, and gives the rest to
    /// the next read after it.
    /// </summary>
    private sealed class OneWayStream() : PassThroughFileSystem(new PhysicalFileSystem(FilePermissionsFactory.Create()))
    {
        /// <summary>How far before the stream's end the read that meets half a line ends.</summary>
        private const int HalfOf = 5;

        private long _read;
        private int _opens;
        private int _disposes;
        private int _halved;

        /// <summary>Every byte read of the stored stream so far.</summary>
        public long Read => Interlocked.Read(ref _read);

        /// <summary>How many times the stored stream was opened.</summary>
        public int Opens => Volatile.Read(ref _opens);

        /// <summary>How many of the streams opened were disposed.</summary>
        public int Disposes => Volatile.Read(ref _disposes);

        /// <summary>Whether one read ends part way through the stream's last line, once.</summary>
        public bool HalvesALineOnce { get; init; }

        /// <summary>Where the read that met half a line ended; naught where none did.</summary>
        public long HalvedAt { get; private set; }

        /// <summary>Where the last read that reached the stream's end stood: the stream's length as it was read last.</summary>
        public long LastEnd { get; private set; }

        public override Stream OpenRead(string path)
        {
            if (!string.Equals(Path.GetFileName(path), StoredStream.FileName, StringComparison.Ordinal))
            {
                return base.OpenRead(path);
            }

            Interlocked.Increment(ref _opens);
            return new OneWay(this, base.OpenRead(path), read => Interlocked.Add(ref _read, read));
        }

        /// <summary>A stream read one way only, each read counted.</summary>
        private sealed class OneWay(OneWayStream files, Stream inner, Action<int> counted) : Stream
        {
            private bool _paused;

            public override bool CanRead => true;

            public override bool CanSeek => false;

            public override bool CanWrite => false;

            public override long Length => throw new NotSupportedException();

            public override long Position
            {
                get => throw new NotSupportedException();
                set => throw new NotSupportedException();
            }

            public override void Flush()
            {
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                // The read after the one that met half a line ends the fold's reading there, once: the rest comes after.
                if (_paused)
                {
                    _paused = false;
                    return 0;
                }

                // The one read that meets a line still being written: it ends part way through the stream's last line.
                if (files.HalvesALineOnce && inner.Length - HalfOf > inner.Position && inner.Position + count >= inner.Length
                    && Interlocked.Exchange(ref files._halved, 1) == 0)
                {
                    _paused = true;
                    files.HalvedAt = inner.Length - HalfOf;
                    count = (int)(files.HalvedAt - inner.Position);
                }

                var read = inner.Read(buffer, offset, count);
                counted(read);

                if (read == 0)
                {
                    files.LastEnd = inner.Position;
                }

                return read;
            }

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

            public override void SetLength(long value) => throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    inner.Dispose();
                    Interlocked.Increment(ref files._disposes);
                }

                base.Dispose(disposing);
            }
        }
    }

    /// <summary>
    /// A side-task's record an earlier release wrote - its turns inside it, no log of them named - reads as it was written,
    /// and its first write keeps every turn it held in the log, then the record without them: read back, it holds each turn
    /// as before with the new one after them. Red where a record read keeps the log's turns alone (SideTaskStore.Read), or a
    /// write leaves the turns inside the record too (SideTaskStore.Write).
    /// </summary>
    [Fact]
    public void ARecordAnEarlierReleaseWrote_ReadsAsItWas_ItsFirstWriteKeepsItsTurnsInTheLog()
    {
        using var temp = new TempDirectory();
        var files = new PhysicalFileSystem(FilePermissionsFactory.Create());
        var store = new SideTaskStore(files);
        var layout = LayoutOf(temp, "earlier");
        Directory.CreateDirectory(layout.Directory);
        JsonStateFile.Write(files, layout.TaskFile, new SideTaskRecord(layout.Name, DateTimeOffset.UnixEpoch, Turns: [TurnOn("one"), TurnOn("two")]), Token);

        var earlier = store.Read(layout)!;
        store.Write(layout, earlier with { Turns = [.. earlier.Turns, TurnOn("three")] }, from: 2);

        Assert.Equal(["one", "two"], earlier.Turns.Select(turn => turn.Model));
        Assert.Null(earlier.TurnsKept);
        Assert.Equal(["one", "two", "three"], store.Read(layout)!.Turns.Select(turn => turn.Model));
        Assert.Equal(3, File.ReadAllLines(layout.TurnsFile).Length);
    }

    /// <summary>
    /// A turn written over - its launch's ending said of it once it was kept - reads as the last line said it, and lines past
    /// where the record names its log read to - a crash between the log's write and the record's left them - are none of
    /// the record's: read past, and cut by the next write. A log that holds less than its record names is refused, naming
    /// it. Red where a line written over is taken for a turn of its own, or a write appends after what lies past the record
    /// (SideTaskStore).
    /// </summary>
    [Fact]
    public void ATurnWrittenOver_AndLinesPastTheRecord_ReadAsTheRecordNamesThem()
    {
        using var temp = new TempDirectory();
        var store = new SideTaskStore(new PhysicalFileSystem(FilePermissionsFactory.Create()));
        var layout = LayoutOf(temp, "over");
        Directory.CreateDirectory(layout.Directory);

        var record = store.Write(layout, new SideTaskRecord(layout.Name, DateTimeOffset.UnixEpoch, Turns: [TurnOn("one"), TurnOn("two")]), from: 0);
        record = store.Write(layout, record with { Turns = [record.Turns[0], TurnOn("two", AgentRunStatus.Completed)] }, from: 1);
        File.AppendAllText(layout.TurnsFile, "{\"number\":7,\"turn\":null}\n");

        var read = store.Read(layout)!;
        store.Write(layout, read with { Turns = [.. read.Turns, TurnOn("three")] }, from: 2);

        Assert.Equal([(AgentRunStatus?)null, AgentRunStatus.Completed], read.Turns.Select(turn => turn.Status));
        Assert.Equal(["one", "two", "three"], store.Read(layout)!.Turns.Select(turn => turn.Model));

        File.WriteAllText(layout.TurnsFile, string.Empty);
        var refused = Assert.Throws<HarnessException>(() => store.Read(layout));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith($"'{layout.TurnsFile}' does not read as side-task 'over''s turns", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Each way a side-task's log of turns does not hold what its record names is refused (13) in words of its own, naming
    /// the log: a line naming a turn out of order, a log whose lines come to another count of turns, a log shorter than
    /// the byte its record names, and a log that is not there, said as that and never as one cut; and a write that says turns were written that the record does not hold is refused before
    /// anything is written. Red where a refusal of the log loses its words or its log (SideTaskStore.TurnsOf), or a write
    /// takes a place its record cannot hold (SideTaskStore.Write).
    /// </summary>
    /// <param name="how">What is wrong.</param>
    [Theory]
    [InlineData("out of order")]
    [InlineData("count")]
    [InlineData("short")]
    [InlineData("removed")]
    [InlineData("from")]
    public void EachWayALogOfTurnsDoesNotHoldItsRecord_IsRefusedInItsOwnWords_NamingTheLog(string how)
    {
        using var temp = new TempDirectory();
        var store = new SideTaskStore(new PhysicalFileSystem(FilePermissionsFactory.Create()));
        var layout = LayoutOf(temp, "unheld");
        Directory.CreateDirectory(layout.Directory);
        var record = store.Write(layout, new SideTaskRecord(layout.Name, DateTimeOffset.UnixEpoch, Turns: [TurnOn("one"), TurnOn("two")]), from: 0);
        var log = File.ReadAllText(layout.TurnsFile);
        var head = $"'{layout.TurnsFile}' does not read as side-task 'unheld''s turns: ";

        if (how == "from")
        {
            var written = File.ReadAllBytes(layout.TaskFile);
            var refused = Assert.Throws<InvalidOperationException>(() => store.Write(layout, record with { Turns = [record.Turns[0]] }, from: 1));
            Assert.Equal("Refusing to write side-task 'unheld''s record: its log holds 2 turn(s), it holds 1, and turns from 2 on were said written.", refused.Message);
            // A tuple holds its array by reference: the bytes are compared apart, item by item.
            Assert.Equal(written, File.ReadAllBytes(layout.TaskFile));
            Assert.Equal(log, File.ReadAllText(layout.TurnsFile));
            return;
        }

        if (how == "removed")
        {
            File.Delete(layout.TurnsFile);
        }
        else
        {
            File.WriteAllText(
                layout.TurnsFile,
                how switch
                {
                    "out of order" => log.Replace("\"number\":2", "\"number\":3", StringComparison.Ordinal),
                    "count" => log.Replace("\"number\":2", "\"number\":1", StringComparison.Ordinal),
                    _ => log[..(log.IndexOf('\n', StringComparison.Ordinal) + 1)],
                });
        }

        var unread = Assert.Throws<HarnessException>(() => store.Read(layout));

        Assert.Equal(
            (HarnessExit.Refused, how switch
            {
                "out of order" => $"{head}line 2: it names turn 3, and 1 came before it",
                "count" => $"{head}it holds 1 turn(s), and its record names 2",
                "removed" => $"{head}it is not there, and its record names {record.TurnsKept!.Bytes} byte(s) of it",
                _ => $"{head}it does not hold the {record.TurnsKept!.Bytes} byte(s) its record names",
            }),
            (unread.ExitCode, unread.Message));
    }

    /// <summary>
    /// Lines past where the record names its log read to - a crash between the log's write and the record's left them - are
    /// cut by the next write even where it adds no turn - a side-task opened again and left with no message, a record ended
    /// as its work never began - so the log ends where the record says. Red where a write that adds no turn leaves what lies
    /// past the record (SideTaskStore.Write).
    /// </summary>
    [Fact]
    public void LinesPastTheRecord_AreCutByTheNextWrite_ThoughItAddsNoTurn()
    {
        using var temp = new TempDirectory();
        var store = new SideTaskStore(new PhysicalFileSystem(FilePermissionsFactory.Create()));
        var layout = LayoutOf(temp, "stray");
        Directory.CreateDirectory(layout.Directory);

        var record = store.Write(layout, new SideTaskRecord(layout.Name, DateTimeOffset.UnixEpoch, Turns: [TurnOn("one")]), from: 0);
        var kept = File.ReadAllBytes(layout.TurnsFile);
        File.AppendAllText(layout.TurnsFile, "{\"number\":2,\"turn\":null}\n");

        var ended = store.Write(layout, store.Read(layout)! with { Status = SideTaskStatus.Ended }, from: 1);

        Assert.Equal(record.TurnsKept, ended.TurnsKept);
        Assert.Equal(kept, File.ReadAllBytes(layout.TurnsFile));
        Assert.Equal(SideTaskStatus.Ended, store.Read(layout)!.Status);
        Assert.Equal(["one"], store.Read(layout)!.Turns.Select(turn => turn.Model));
    }

    /// <summary>
    /// A side-task's log of turns removed, or cut short, under the write that goes on appending to it is refused (13) in the
    /// words a reading of the record refuses it in - never a file failure - and a log removed is never made again in its
    /// place: nothing is created, and the record stands as it was. Red where the write opens the log where its record says
    /// it ends whatever stands there (SideTaskStore.Appended).
    /// </summary>
    /// <param name="removed">Whether the log is removed; else it is cut short.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALogOfTurnsRemovedOrCutUnderItsWrite_IsRefusedAsTheRecordsReadingRefusesIt_NothingMade(bool removed)
    {
        using var temp = new TempDirectory();
        var store = new SideTaskStore(new PhysicalFileSystem(FilePermissionsFactory.Create()));
        var layout = LayoutOf(temp, "gone");
        Directory.CreateDirectory(layout.Directory);

        var record = store.Write(layout, new SideTaskRecord(layout.Name, DateTimeOffset.UnixEpoch, Turns: [TurnOn("one")]), from: 0);
        var written = File.ReadAllText(layout.TaskFile);

        if (removed)
        {
            File.Delete(layout.TurnsFile);
        }
        else
        {
            File.WriteAllText(layout.TurnsFile, "{");
        }

        var refused = Assert.Throws<HarnessException>(() => store.Write(layout, record with { Turns = [.. record.Turns, TurnOn("two")] }, from: 1));

        Assert.Equal(
            (HarnessExit.Refused, $"'{layout.TurnsFile}' does not read as side-task 'gone''s turns: {(removed ? $"it is not there, and its record names {record.TurnsKept!.Bytes} byte(s) of it" : $"it does not hold the {record.TurnsKept!.Bytes} byte(s) its record names")}"),
            (refused.ExitCode, refused.Message));
        Assert.Equal(written, File.ReadAllText(layout.TaskFile));

        if (removed)
        {
            // A write that adds no turn has nothing to cut of a log that is not there: kept, nothing made.
            Assert.Equal(record.TurnsKept, store.Write(layout, record, from: 1).TurnsKept);
            Assert.Empty(Directory.EnumerateFiles(layout.Directory, Path.GetFileName(layout.TurnsFile) + "*"));
        }
        else
        {
            Assert.Equal("{", File.ReadAllText(layout.TurnsFile));
        }
    }

    /// <summary>
    /// A side-task's log of turns this process may not look at is raised as what it is - a failure of this machine's, never
    /// the refusal that says the log was cut or removed - by a write that adds a turn and by one that adds none, whether or
    /// not its record names bytes of the log, the record standing as it was. Red where a write takes a path it may not look
    /// at for no log there (SideTaskStore.Appended, its look where no turn is added to a log its record names none of, and
    /// the opening of a log its record names the bytes of).
    /// </summary>
    /// <param name="holdsATurn">Whether the record names a turn the log holds.</param>
    /// <param name="addsATurn">Whether the write adds a turn.</param>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void ALogOfTurnsThisProcessMayNotLookAt_IsRaisedAsWhatItIs_NeverAsOneCut(bool holdsATurn, bool addsATurn)
    {
        using var temp = new TempDirectory();
        var layout = LayoutOf(temp, "hidden");
        Directory.CreateDirectory(layout.Directory);
        var files = new PhysicalFileSystem(FilePermissionsFactory.Create());
        var record = new SideTaskStore(files).Write(layout, new SideTaskRecord(layout.Name, DateTimeOffset.UnixEpoch, Turns: holdsATurn ? [TurnOn("one")] : []), from: 0);
        var written = File.ReadAllText(layout.TaskFile);
        var store = new SideTaskStore(new Unlookable(files, layout.TurnsFile));
        var held = record.Turns.Count;

        var raised = Assert.Throws<UnauthorizedAccessException>(() => store.Write(layout, addsATurn ? record with { Turns = [.. record.Turns, TurnOn("two")] } : record, from: held));

        Assert.Equal(Unlookable.Why, raised.Message);
        Assert.Equal(written, File.ReadAllText(layout.TaskFile));
    }

    /// <summary>
    /// The real file system, save that <paramref name="path"/> may not be looked at or opened by this process: asked whether a
    /// file is there it answers no, as the system answers for a path it may not look at, and every look at it or opening of
    /// it is refused.
    /// </summary>
    /// <param name="inner">The file system every other member passes through to.</param>
    /// <param name="path">The path this process may not look at.</param>
    private sealed class Unlookable(IFileSystem inner, string path) : PassThroughFileSystem(inner)
    {
        /// <summary>What a look at the path, or an opening of it, raises.</summary>
        public const string Why = "Access to the path is denied.";

        public override bool FileExists(string asked) => !Is(asked) && base.FileExists(asked);

        public override PathKind KindOf(string asked) => Is(asked) ? throw new UnauthorizedAccessException(Why) : base.KindOf(asked);

        public override IAppendFile OpenForAppend(string asked) => Is(asked) ? throw new UnauthorizedAccessException(Why) : base.OpenForAppend(asked);

        public override IAppendFile OpenExistingForAppend(string asked) => Is(asked) ? throw new UnauthorizedAccessException(Why) : base.OpenExistingForAppend(asked);

        /// <summary>Whether <paramref name="asked"/> is the path this process may not look at.</summary>
        private bool Is(string asked) => string.Equals(Path.GetFullPath(asked), Path.GetFullPath(path), StringComparison.Ordinal);
    }

    /// <summary>
    /// A side-task's record that names its log of turns by a count or a byte below 0 - a damaged <c>task.json</c> - is
    /// refused (13) as no side-task's record, naming what it says, never read through to the log as a defect. Red where
    /// the record's strict read leaves the place it names unread (SideTaskRecord.Problems, SideTaskTurnsKept.Problem).
    /// </summary>
    /// <param name="turns">The count the record names.</param>
    /// <param name="bytes">The byte it names.</param>
    [Theory]
    [InlineData(-1, 0)]
    [InlineData(1, -5)]
    public void ARecordNamingItsLogBelowZero_IsRefusedAsNoRecord_NamingWhatItSays(int turns, long bytes)
    {
        using var temp = new TempDirectory();
        var files = new PhysicalFileSystem(FilePermissionsFactory.Create());
        var layout = LayoutOf(temp, "damaged");
        Directory.CreateDirectory(layout.Directory);
        JsonStateFile.Write(files, layout.TaskFile, new SideTaskRecord(layout.Name, DateTimeOffset.UnixEpoch) { TurnsKept = new SideTaskTurnsKept(turns, bytes) }, Token);

        var refused = Assert.Throws<HarnessException>(() => new SideTaskStore(files).Read(layout));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal(
            string.Create(System.Globalization.CultureInfo.InvariantCulture, $"'{layout.TaskFile}' does not read as a side-task's record: turnsKept: it names {turns} turn(s) ending at byte {bytes}, and neither is ever below 0"),
            refused.Message);
        Assert.False(File.Exists(layout.TurnsFile), "nothing was read of a log, nor made");
    }

    /// <summary>An owner file naming this very process, live as any running one is - a chat open in another process - or, given another stamp, one whose process has gone.</summary>
    private static void HeldElsewhere(TempDirectory temp, string name, string? stamp = null)
    {
        var identity = new ProcessIdentity(new HostPlatform());
        JsonStateFile.Write(
            new PassThroughFileSystem(new PhysicalFileSystem(FilePermissionsFactory.Create())),
            Path.Combine(temp.Path, ".side-tasks", name + SideTaskLayout.OwnerSuffix),
            new RunOwner(identity.CurrentMachine, identity.CurrentId, DateTimeOffset.UtcNow, stamp ?? identity.Current),
            TestContext.Current.CancellationToken);
    }

    /// <summary>The one shot: one message, one turn, the answer printed and the records named on every exit.</summary>
    [Fact]
    public async Task OneShot_AnswersOnce_AndKeepsItsRecordsUnderSideTasks()
    {
        var (harness, temp, service, stored, _) = await RepoAsync();
        using var tree = temp;

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "add a search source", Model: "glm-5.4", Name: "one"), Token);

        var directory = LayoutOf(temp, "one").Directory;
        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal("side-task 'one' answered on glm-5.4", outcome.Message);
        Assert.Equal(["the answer"], outcome.Data);
        Assert.Equal([$"Records: {directory}"], outcome.Details);

        var run = Assert.Single(stored.Runs);
        Assert.Equal(SideTaskService.AgentSystemPrompt, run.SystemPrompt);
        Assert.Equal(temp.Path, run.Workspace.WorkingDirectory);
        Assert.Equal(temp.Path, run.Workspace.MainCheckout);
        Assert.Equal(
            DssHarness.Core.Repository.RunDownloads.OfSideTask(temp.Path, "one", new SideTaskStore(harness.FileSystem).Read(LayoutOf(temp, "one"))!.Began),
            run.Workspace.Downloads);
        Assert.Equal(directory, run.StepDirectory);
        Assert.Null(run.Output);
        Assert.Null(run.Limits.MaxTurns);
        Assert.Null(run.Limits.MaxBudgetUsd);
        Assert.Equal("add a search source", run.UserPrompt);
        Assert.Equal(["ANTHROPIC_API_KEY", "NARROW_API_KEY", "ZAI_API_KEY"], run.Withheld.Intersect(["ANTHROPIC_API_KEY", "NARROW_API_KEY", "ZAI_API_KEY"]).Order(StringComparer.Ordinal));
        Assert.True(File.Exists(Path.Combine(directory, StoredStream.FileName)), "the stored stream is kept under the side-task's own records");
        Assert.True(File.Exists(Path.Combine(directory, AgentRunner.ResultFileName)), "and the run's own record beside it");

        var record = RecordOf(harness, temp, directory)!;
        Assert.Equal(SideTaskStatus.Ended, record.Status);
        Assert.Equal(new SideTaskRunsOn(Model: "glm-5.4"), record.RunsOn);
        var turn = Assert.Single(record.Turns);
        Assert.Equal(("glm", "glm-5.4", SideTaskPolicy.Said, (AgentRunStatus?)AgentRunStatus.Completed), (turn.Client, turn.Model, turn.Policy, turn.Status));
        Assert.NotNull(record.Conversation);
        Assert.True(Directory.Exists(Path.Combine(directory, "sessions")), "the conversation is stored under the task's own sessions, in the shape every stored conversation keeps");

        Assert.Equal(
            ["person:", "    add a search source", string.Empty, "agent:", "    the answer"],
            (await File.ReadAllLinesAsync(Path.Combine(directory, "transcript.md"), Token)).SkipWhile(line => line.Length == 0));
    }

    /// <summary>
    /// What a person and a model said is kept in the transcript a line to a line, whatever it holds: a NUL kept as a space,
    /// a lone carriage return ending a line as a line feed does - never a line the log refuses, never a turn lost to it.
    /// </summary>
    [Theory]
    [InlineData("a\0b\rc\r\nd", "the\0answer\rgoes on")]
    [InlineData("a\rb", "\0\rdone")]
    public async Task WhatAPersonAndAModelSay_IsKeptInTheTranscript_ALineToALine(string prompt, string answer)
    {
        var (_, temp, service, stored, _) = await RepoAsync();
        using var tree = temp;
        stored.Script = (run, events, _) => StoredClient.Answered(run, events, answer);

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: prompt, Model: "glm-5.4", Name: "said"), Token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(
            ["person:", .. AppendLog.LinesOf(prompt).Select(line => $"    {line}"), string.Empty, "agent:", .. AppendLog.LinesOf(answer).Select(line => $"    {line}")],
            (await File.ReadAllLinesAsync(Path.Combine(LayoutOf(temp, "said").Directory, "transcript.md"), Token)).SkipWhile(line => line.Length == 0));
        Assert.Equal(["a b", "c", "d"], AppendLog.LinesOf("a\0b\rc\r\nd"));
        Assert.Equal([" ", string.Empty], AppendLog.LinesOf("\0\r"));
    }

    /// <summary>
    /// Where agentPolicy.isolation is required and the machine has no isolation of the operating system's, a side-task on
    /// the client that starts Claude Code's process starts all the same, its turn's record saying why it ran under none;
    /// one on an API client starts no process of the agent's and is never asked of the isolation, its record saying it
    /// needs none. Where the isolation is decided, each turn's record says what it ran under, and the client is handed
    /// what a Claude Code launch's whole process runs under - and a turn an API model served first, Claude Code its
    /// fallback, says it needed none. The isolation is asked of the side-task's own ground and its records' directory.
    /// </summary>
    [Fact]
    public async Task ASideTaskWithNoIsolation_StartsUnderEitherMode_AndEachTurnRecordsItsIsolation()
    {
        var unavailable = TestIsolation.Unavailable("bubblewrap is not here", "install it");
        var (unheldHarness, unheldTemp, unheldService, unheldStored, unheldRendered) = await RepoAsync(isolation: unavailable);
        using var unheldTree = unheldTemp;

        var started = await unheldService.RunAsync(new SideTaskCall(unheldTemp.Path, Prompt: "add a search source", Model: "claude-sonnet-5-6", Name: "one"), Token);

        Assert.Equal(HarnessExit.Success, started.ExitCode);
        Assert.Null(Assert.Single(unheldRendered.Runs).Isolation);
        Assert.Equal(
            new DssHarness.Core.Agents.Isolation.AgentIsolationRecord("required") { None = "bubblewrap is not here" },
            Assert.Single(RecordOf(unheldHarness, unheldTemp, LayoutOf(unheldTemp, "one").Directory)!.Turns).Isolation);

        var (ground, launchDirectory) = Assert.Single(unavailable.Asked);

        Assert.Equal((true, LayoutOf(unheldTemp, "one").Directory), (ground.SideTask, launchDirectory));
        Assert.Contains(Path.Combine(unheldHarness.Platform.HomeDirectory, ".ssh"), ground.Hidden.CredentialPlaces.Select(place => place.Path));

        var api = await unheldService.RunAsync(new SideTaskCall(unheldTemp.Path, Prompt: "add a search source", Model: "glm-5.4", Name: "two"), Token);

        Assert.Equal(HarnessExit.Success, api.ExitCode);
        Assert.Single(unavailable.Asked);
        Assert.Null(Assert.Single(unheldStored.Runs).Isolation);
        Assert.Equal(
            new DssHarness.Core.Agents.Isolation.AgentIsolationRecord("required") { None = DssHarness.Core.Agents.Isolation.LaunchIsolation.StartsNoProcess },
            Assert.Single(RecordOf(unheldHarness, unheldTemp, LayoutOf(unheldTemp, "two").Directory)!.Turns).Isolation);

        var under = new DssHarness.Core.Agents.Isolation.LaunchIsolation("required", new PassThroughMechanism("bubblewrap", "0.9.0"), null, null) { ClaudeCode = DssHarness.Core.Processes.IsolationProfile.Nothing };
        var (harness, temp, service, stored, rendered) = await RepoAsync(isolation: new TestIsolation((_, _) => under));
        using var tree = temp;

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "add a search source", Model: "claude-sonnet-5-6", Name: "one"), Token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(under.ForClaudeCode, Assert.Single(rendered.Runs).Isolation);
        Assert.Equal(
            new DssHarness.Core.Agents.Isolation.AgentIsolationRecord("required") { Mechanism = "bubblewrap", Version = "0.9.0" },
            Assert.Single(RecordOf(harness, temp, LayoutOf(temp, "one").Directory)!.Turns).Isolation);

        // On a tier whose first model an API client reaches, Claude Code its fallback, the isolation decided for Claude Code
        // is never the turn's: the API model serves, no process of the agent's starts, none is handed one, and the turn's
        // record says none was needed.
        var servedByApi = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "add a search source", Tier: "api-first", Name: "api-first"), Token);

        Assert.Equal(HarnessExit.Success, servedByApi.ExitCode);
        Assert.Null(Assert.Single(stored.Runs).Isolation);
        Assert.Equal(
            new DssHarness.Core.Agents.Isolation.AgentIsolationRecord("required") { None = DssHarness.Core.Agents.Isolation.LaunchIsolation.StartsNoProcess },
            Assert.Single(RecordOf(harness, temp, LayoutOf(temp, "api-first").Directory)!.Turns).Isolation);
    }

    /// <summary>
    /// Each turn of a chat records the isolation of the attempt that served it: where the walk moved a launch held open
    /// from Claude Code to a model an API client reaches, each turn that model served records that it needed none, though
    /// the launch's Claude Code ran under the isolation decided for it.
    /// </summary>
    [Fact]
    public async Task EachTurnOfAChat_RecordsTheIsolationOfTheAttemptThatServedIt()
    {
        var under = new DssHarness.Core.Agents.Isolation.LaunchIsolation("required", new PassThroughMechanism("bubblewrap", "0.9.0"), null, null) { ClaudeCode = IsolationProfile.Nothing };
        var (harness, temp, service, _, rendered) = await RepoAsync(isolation: new TestIsolation((_, _) => under));
        using var tree = temp;
        rendered.FailsOnTurn = 1;
        rendered.NotStartedOn = "claude-opus-5-6";
        var lines = new Queue<string>(["first", "second"]);
        var answered = 0;
        var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var once = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var chat = new SideTaskChat(
            async token =>
            {
                if (lines.TryDequeue(out var line))
                {
                    if (line == "second")
                    {
                        await once.Task.WaitAsync(TestBound.Hang, token);
                    }

                    return line;
                }

                await both.Task.WaitAsync(TestBound.Hang, token);
                return null;
            },
            line =>
            {
                if (line == "the answer" && Interlocked.Increment(ref answered) is var count)
                {
                    (count == 1 ? once : both).TrySetResult();
                }
            });

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Tier: "trio", Name: "served", Chat: chat), Token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);

        var ran = new DssHarness.Core.Agents.Isolation.AgentIsolationRecord("required") { Mechanism = "bubblewrap", Version = "0.9.0" };
        var none = new DssHarness.Core.Agents.Isolation.AgentIsolationRecord("required") { None = DssHarness.Core.Agents.Isolation.LaunchIsolation.StartsNoProcess };

        Assert.Equal(
            [(RenderedClient.ClientName, "claude-sonnet-5-6", ran), (StoredClient.ClientName, "glm-5.4", none), (StoredClient.ClientName, "glm-5.4", none)],
            RecordOf(harness, temp, LayoutOf(temp, "served").Directory)!.Turns.Select(turn => (turn.Client, turn.Model, turn.Isolation)));
    }

    /// <summary>
    /// A turn of a launch held open records the isolation that launch's process was started under, though it is recorded
    /// once <c>/model</c> has set the chat up on a model an API client reaches, which needs none.
    /// </summary>
    [Fact]
    public async Task ATurnRecordedAfterAModelIsChosen_RecordsTheIsolationItsLaunchRanUnder()
    {
        var under = new DssHarness.Core.Agents.Isolation.LaunchIsolation("required", new PassThroughMechanism("bubblewrap", "0.9.0"), null, null) { ClaudeCode = IsolationProfile.Nothing };
        var (harness, temp, service, _, rendered) = await RepoAsync(isolation: new TestIsolation((_, _) => under));
        using var tree = temp;

        // The launch's turn runs until its messages end, as the person's /model ends them.
        rendered.WhileTurning = (run, _) => run.Messages.Ended.WaitAsync(TestBound.Hang);
        var lines = new Queue<string>(["A", "/model narrow-1"]);
        var heard = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var chat = new SideTaskChat(
            async token =>
            {
                if (lines.Count == 1)
                {
                    await heard.Task.WaitAsync(TestBound.Hang, token);
                }

                return lines.TryDequeue(out var line) ? line : null;
            },
            line =>
            {
                if (line == "about: A")
                {
                    heard.TrySetResult();
                }
            });

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: "claude-sonnet-5-6", Name: "chosen", Chat: chat), Token);

        Assert.Equal((HarnessExit.Success, "side-task 'chosen' ended, 1 turn(s) in all"), (outcome.ExitCode, outcome.Message));
        Assert.Equal(
            [("claude-sonnet-5-6", new DssHarness.Core.Agents.Isolation.AgentIsolationRecord("required") { Mechanism = "bubblewrap", Version = "0.9.0" })],
            RecordOf(harness, temp, LayoutOf(temp, "chosen").Directory)!.Turns.Select(turn => (turn.Model, turn.Isolation)));
    }

    /// <summary>The one shot's document: the exit code and its line first, the task, its records, how the turn stood, what it used and cost, its denials and its text.</summary>
    [Fact]
    public async Task OneShot_WithJson_AnswersWithOneDocument()
    {
        var (_, temp, service, _, _) = await RepoAsync();
        using var tree = temp;

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "how big is the tree?", Model: "glm-5.4", Name: "sized", Json: true), Token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        var document = JsonNode.Parse(Assert.Single(outcome.Data))!.AsObject();

        Assert.Equal(
            ["exitCode", "summary", "task", "records", "status", "client", "provider", "model", "served", "usage", "cost", "turns", "toolCalls", "filesWritten", "webRequests", "denials", "left", "finalText", "handoff"],
            document.Select(member => member.Key));
        Assert.Equal(HarnessExit.Success, (int)document["exitCode"]!);
        Assert.Equal("side-task 'sized' answered on glm-5.4", (string)document["summary"]!);
        Assert.Equal("sized", (string)document["task"]!);
        Assert.Equal(LayoutOf(temp, "sized").Directory, (string)document["records"]!);
        Assert.Equal("the answer", (string)document["finalText"]!);
        Assert.Equal("Completed", (string)document["status"]!);
        Assert.Equal("glm-5.4", (string)document["model"]!);
        Assert.Equal("glm", (string)document["client"]!);
        Assert.Equal(1, (int)document["turns"]!);
        Assert.Equal(10, (int)document["usage"]!["inputTokens"]!);
        Assert.Empty(document["denials"]!.AsArray());
        Assert.Null(document["left"]);
    }

    /// <summary>
    /// Every exit before the side-task was claimed says no records were written: --json without a prompt, --name with
    /// --resume, an effort that does not read - each a usage error, the whole line said.
    /// </summary>
    [Fact]
    public async Task EveryExitBeforeTheClaim_IsAUsageError_SayingNoRecordsWereWritten()
    {
        var (_, temp, service, stored, _) = await RepoAsync();
        using var tree = temp;

        var json = await service.RunAsync(new SideTaskCall(temp.Path, Model: "glm-5.4", Json: true, Chat: new Typed([]).Chat()), Token);
        var both = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Resume: "a", Name: "b"), Token);
        var effort = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Efforts: ["high", "high"]), Token);

        Assert.Equal(
            [
                (HarnessExit.UsageError, "--json without a prompt is a usage error: a chat is no document. Give --prompt or --prompt-file for one message."),
                (HarnessExit.UsageError, "--name with --resume is a usage error: a side-task opened again keeps the name it has. Give --resume alone to open it, or --name alone to begin a new one."),
                (HarnessExit.UsageError, "'--effort high' gives a second level after 'high': one level, or entries by model"),
            ],
            new[] { json, both, effort }.Select(outcome => (outcome.ExitCode, outcome.Message)));
        Assert.All(new[] { json, both, effort }, outcome => Assert.Equal([SideTaskService.NoRecords], outcome.Details));
        Assert.Empty(stored.Runs);
        Assert.False(Directory.Exists(LayoutOf(temp, "b").Directory));
    }

    /// <summary>
    /// A --prompt-file the disk would not give - another program holds it - ends before the side-task is claimed in the code
    /// of a file failure the harness met (16), naming it and saying no records were written: nothing the command line has
    /// to put right, never a usage error.
    /// </summary>
    [Fact]
    public async Task APromptFileTheDiskWouldNotGive_EndsInTheCodeOfAFileFailure_NoRecordsWritten()
    {
        var (_, temp, service, stored, _) = await RepoAsync(serviceFiles: new PromptHeld(new HarnessFactory().FileSystem));
        using var tree = temp;
        temp.WriteFile(PromptHeld.Name, "hello there");

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, PromptFile: PromptHeld.Name, Model: "glm-5.4", Json: false), Token);

        Assert.Equal((HarnessExit.FileFailed, $"--prompt-file '{PromptHeld.Name}' could not be read: {HeldReads.Why}."), (outcome.ExitCode, outcome.Message));
        Assert.Equal([SideTaskService.NoRecords], outcome.Details);
        Assert.Empty(stored.Runs);
    }

    /// <summary>
    /// A --prompt-file gone by the read - removed between the look and the read - is no file, a usage error (10) naming it
    /// before the side-task is claimed, as one the look found none at: the one look and read of a file a person names
    /// (<see cref="LookedFiles.ReadNamedFile"/>).
    /// </summary>
    [Fact]
    public async Task APromptFileGoneByTheRead_IsAUsageError_NoRecordsWritten()
    {
        var (_, temp, service, stored, _) = await RepoAsync(serviceFiles: new PromptGone(new HarnessFactory().FileSystem));
        using var tree = temp;
        temp.WriteFile(PromptGone.Name, "hello there");

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, PromptFile: PromptGone.Name, Model: "glm-5.4", Json: false), Token);

        Assert.Equal((HarnessExit.UsageError, $"--prompt-file names '{PromptGone.Name}', which is not a file: one message is asked"), (outcome.ExitCode, outcome.Message));
        Assert.Equal([SideTaskService.NoRecords], outcome.Details);
        Assert.Empty(stored.Runs);
    }

    /// <summary>
    /// A --prompt-file that names no file - nothing there, or a directory - is the command line's to put right: a usage error
    /// (10) naming it, before the side-task is claimed and with no records written, never a file failure the harness met (16),
    /// which a file the disk would not give is (<see cref="APromptFileTheDiskWouldNotGive_EndsInTheCodeOfAFileFailure_NoRecordsWritten"/>).
    /// </summary>
    [Fact]
    public async Task APromptFileThatNamesNoFile_IsAUsageError_NoRecordsWritten()
    {
        var (_, temp, service, stored, _) = await RepoAsync();
        using var tree = temp;
        Directory.CreateDirectory(temp.Combine("prompts"));

        var outcomes = new List<CommandOutcome>();

        foreach (var named in new[] { "nosuch.md", "prompts" })
        {
            outcomes.Add(await service.RunAsync(new SideTaskCall(temp.Path, PromptFile: named, Model: "glm-5.4", Json: false), Token));
        }

        Assert.Equal(
            [
                (HarnessExit.UsageError, "--prompt-file names 'nosuch.md', which is not a file: one message is asked"),
                (HarnessExit.UsageError, "--prompt-file names 'prompts', which is not a file: one message is asked"),
            ],
            outcomes.Select(outcome => (outcome.ExitCode, outcome.Message)));
        Assert.All(outcomes, outcome => Assert.Equal([SideTaskService.NoRecords], outcome.Details));
        Assert.Empty(stored.Runs);

        // The help says the two apart: a path that names no file is the command line's, a file the disk kept the harness's.
        Assert.Contains(
            $"a --prompt-file that names no file, or names it by what the system takes no file by, is a usage error "
                + $"({HarnessExit.UsageError}) too, and one the disk would not let be looked at or give ends before anything is "
                + $"written, a file failure the harness met ({HarnessExit.FileFailed}).",
            Prose.Words(DssHarness.Core.Help.HelpTopics.Render("side-tasks")),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A --prompt-file named by what Windows takes no file by - a '*' the shell passed through - is the command line's to put
    /// right as one that names no file is: a usage error (10) in the words of the system's refusal, before the side-task is
    /// claimed and with no records written, never a file failure the harness met (16), which the look's failure alone once
    /// made it. Windows' alone: Linux and macOS take '*' in a name.
    /// </summary>
    [Fact]
    public async Task APromptFileNamedByWhatTheSystemTakesNoFileBy_IsAUsageError_NoRecordsWritten()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses '*' in a file's name.");

        var (_, temp, service, stored, _) = await RepoAsync();
        using var tree = temp;
        var refused = Assert.ThrowsAny<IOException>(() => File.GetAttributes(temp.Combine("a*b.md")));

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, PromptFile: "a*b.md", Model: "glm-5.4", Json: false), Token);

        Assert.Equal((HarnessExit.UsageError, $"--prompt-file 'a*b.md' could not be looked at: {ReportText.Sentence(refused.Message)}"), (outcome.ExitCode, outcome.Message));
        Assert.Equal([SideTaskService.NoRecords], outcome.Details);
        Assert.Empty(stored.Runs);
    }

    /// <summary>
    /// A --prompt-file that is a link is told by where it leads: one to a place the disk would not let be looked at ends
    /// before the side-task is claimed in the code of a file failure the harness met (16), naming it, with no records
    /// written - never a usage error saying it is not a file, which a link's own look alone once made it.
    /// </summary>
    [Fact]
    public async Task APromptFileLinkingToAPlaceThatCannotBeLookedAt_EndsInTheCodeOfAFileFailure_NoRecordsWritten()
    {
        var (_, temp, service, stored, _) = await RepoAsync(
            serviceFiles: new LinkToUnlooked(new HarnessFactory().FileSystem, asked => string.Equals(Path.GetFileName(asked), "linked.md", StringComparison.Ordinal)));
        using var tree = temp;

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, PromptFile: "linked.md", Model: "glm-5.4", Json: false), Token);

        Assert.Equal((HarnessExit.FileFailed, $"--prompt-file 'linked.md' could not be looked at: {LinkToUnlooked.Why}."), (outcome.ExitCode, outcome.Message));
        Assert.Equal([SideTaskService.NoRecords], outcome.Details);
        Assert.Empty(stored.Runs);
    }

    /// <summary>
    /// A --prompt-file the disk would not let be looked at - under a directory this user may not search, so neither said there
    /// nor told apart - is a file failure the harness met (16), naming the file and what the system said, nothing written and
    /// no run begun: never said as a file that is not there.
    /// </summary>
    [Fact]
    public async Task APromptFileThatCouldNotBeLookedAt_EndsInTheCodeOfAFileFailure_NoRecordsWritten()
    {
        using var elsewhere = new TempDirectory();
        var file = elsewhere.Combine("unsearchable", "prompt.md");
        var (_, temp, service, stored, _) = await RepoAsync(serviceFiles: new UnlookedAt(new HarnessFactory().FileSystem, file));
        using var tree = temp;

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, PromptFile: file, Model: "glm-5.4", Json: false), Token);

        Assert.Equal((HarnessExit.FileFailed, $"--prompt-file '{file}' could not be looked at: {UnlookedAt.Why}."), (outcome.ExitCode, outcome.Message));
        Assert.Equal([SideTaskService.NoRecords], outcome.Details);
        Assert.Empty(stored.Runs);
    }

    /// <summary>The real file system, save that the prompt file is removed as it is opened to be read: gone by the read.</summary>
    private sealed class PromptGone(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        /// <summary>The prompt file's name.</summary>
        public const string Name = "gone.md";

        public override Stream OpenRead(string path)
        {
            if (Path.GetFileName(path) == Name)
            {
                File.Delete(path);
            }

            return base.OpenRead(path);
        }
    }

    /// <summary>The real file system, but that a file named <see cref="Name"/> is held by another program as it is opened to be read.</summary>
    private sealed class PromptHeld(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        /// <summary>The prompt file's name.</summary>
        public const string Name = "prompt.md";

        public override Stream OpenRead(string path) => Path.GetFileName(path) == Name ? throw HeldReads.Refusal() : base.OpenRead(path);
    }

    /// <summary>
    /// A side-task started under an agent - its environment marked as every agent's child's is - refuses itself, by
    /// whatever name it was started and whatever the mark holds, a mark cleared to nothing among them, saying the mark made
    /// it an agent's and where a person starts one instead: nothing is begun and nothing written.
    /// </summary>
    [Theory]
    [InlineData("1")]
    [InlineData("")]
    public async Task ASideTaskStartedUnderAnAgent_RefusesItself(string marked)
    {
        var (_, temp, service, stored, _) = await RepoAsync(environment: name => name == AgentChildEnvironment.AgentMarker ? marked : null);
        using var tree = temp;

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "start another", Model: "glm-5.4", Name: "nested"), Token);

        Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
        Assert.Equal(
            $"'run-side-task' is refused: {SideTaskService.NoAgentStartsOne}, and this command is taken for an agent's: it carries DSSHARNESS_UNDER_AGENT, the mark every agent's child is given, whatever the mark holds. A person starts one from a shell of the person's own, which no process of this tool's started and which carries no DSSHARNESS_UNDER_AGENT. Nothing was started.",
            outcome.Message);
        Assert.Equal([SideTaskService.NoRecords], outcome.Details);
        Assert.Empty(stored.Runs);
        Assert.False(Directory.Exists(LayoutOf(temp, "nested").Directory));
    }

    /// <summary>
    /// A side-task whose mark was taken away is still told by the process tree: started, through an agent and its shell,
    /// by a process of this tool's, it refuses itself naming that process by its name and id, so a person whose own command
    /// a process of this tool's started knows what refused it; where the tree could not be read it is refused saying why,
    /// never read as one with no agent in it. Each says where a person starts one instead. Nothing is begun and nothing
    /// written.
    /// </summary>
    [Fact]
    public async Task ASideTaskStartedUnderAnAgent_WithItsMarkTakenAway_IsToldByTheProcessTree()
    {
        ProcessTableReading UnderTheEngine(int current)
            => new(
                [
                    new SampledProcess(10, null, "dssharness", null, "dssharness run-orchestrator implementation", null),
                    new SampledProcess(20, 10, "claude", null, "claude --print", "/usr/bin/node"),
                    new SampledProcess(30, 20, "bash", null, "bash -c 'printf ... | sed e'", "/usr/bin/bash"),
                    new SampledProcess(current, 30, "dssharness", null, "dssharness run-side-task --prompt x", null),
                ],
                null);

        var (_, temp, service, stored, _) = await RepoAsync(tree: UnderTheEngine);
        using var tree = temp;

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "start another", Model: "glm-5.4", Name: "nested"), Token);

        Assert.Equal(
            (HarnessExit.Refused, $"'run-side-task' is refused: {SideTaskService.NoAgentStartsOne}, and this command is taken for an agent's: the process 'dssharness' (id 10) above it in the process tree is a process of this tool's, as an agent's engine is, and a command any process of this tool's starts is taken for an agent's, a leg's, a check's or a machine step's as much, for an agent's child can take its mark away but not its place in the tree. A person starts one from a shell of the person's own, which no process of this tool's started and which carries no DSSHARNESS_UNDER_AGENT. Nothing was started."),
            (outcome.ExitCode, outcome.Message));
        Assert.Equal([SideTaskService.NoRecords], outcome.Details);

        var (_, unreadTemp, unread, _, _) = await RepoAsync(tree: current => new ProcessTableReading([new SampledProcess(current, null, "dssharness", null, null)], "the process table came back empty, which no running machine's is"));
        using var unreadTree = unreadTemp;

        var refused = await unread.RunAsync(new SideTaskCall(unreadTemp.Path, Prompt: "start another", Model: "glm-5.4", Name: "nested"), Token);

        Assert.Equal(
            (HarnessExit.Refused, $"'run-side-task' is refused: {SideTaskService.NoAgentStartsOne}, and this command is taken for an agent's: which processes started this one could not be read - the process table came back empty, which no running machine's is - so whether an agent started it could not be told. A person starts one from a shell of the person's own, which no process of this tool's started and which carries no DSSHARNESS_UNDER_AGENT. Nothing was started."),
            (refused.ExitCode, refused.Message));
        Assert.Empty(stored.Runs);
        Assert.False(Directory.Exists(LayoutOf(temp, "nested").Directory));
        Assert.False(Directory.Exists(LayoutOf(unreadTemp, "nested").Directory));
    }

    /// <summary>
    /// Where git does not ignore the side-tasks' directory, nothing is written there - a record committed by
    /// <c>git add -A</c> would travel to every clone - and the refusal names <c>init</c>.
    /// </summary>
    [Fact]
    public async Task ASideTasksDirectoryGitDoesNotIgnore_IsRefused_NothingWritten()
    {
        var (_, temp, service, stored, _) = await RepoAsync();
        using var tree = temp;

        foreach (var ignore in Directory.EnumerateFiles(temp.Path, ".gitignore", SearchOption.AllDirectories)
            .Where(file => !file.Contains(Path.DirectorySeparatorChar + ".git" + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
        {
            if (Path.GetDirectoryName(ignore) == Path.Combine(temp.Path, ".side-tasks"))
            {
                File.Delete(ignore);
                continue;
            }

            File.WriteAllLines(ignore, File.ReadAllLines(ignore).Where(line => !line.Contains(".side-tasks", StringComparison.Ordinal)));
        }

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "unignored"), Token);

        Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
        Assert.Equal(
            "git does not ignore '.side-tasks/unignored/task.json', so what side-task 'unignored' keeps would be committed. Run 'dssharness init', which keeps .side-tasks in git and everything made in it out. Nothing was started.",
            outcome.Message);
        Assert.Equal([SideTaskService.NoRecords], outcome.Details);
        Assert.Empty(stored.Runs);
        Assert.False(Directory.Exists(LayoutOf(temp, "unignored").Directory));
    }

    /// <summary>
    /// A side-task's record is written as it is claimed, before its first turn: a process killed in that turn leaves a
    /// side-task that opens again, never a directory with no record.
    /// </summary>
    [Fact]
    public async Task TheRecordIsWrittenAsTheSideTaskIsClaimed_BeforeItsFirstTurn()
    {
        var (harness, temp, service, stored, _) = await RepoAsync();
        using var tree = temp;
        SideTaskRecord? during = null;

        stored.Script = (run, events, _) =>
        {
            during = RecordOf(harness, temp, run.StepDirectory);
            return StoredClient.Answered(run, events, "the answer");
        };

        await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "early"), Token);

        Assert.NotNull(during);
        Assert.Equal(("early", SideTaskStatus.Open, 0, new SideTaskRunsOn(Model: "glm-5.4")), (during!.Name, during.Status, during.Turns.Count, during.RunsOn));
    }

    /// <summary>
    /// What an earlier process of a side-task left running - a group its leg tools' work led, recorded in the side-task's
    /// own children/ - once that process has gone is ended by the next run-side-task of that name before anything of it
    /// runs, as every command over an orchestrator ends what its steps left: said as a line of the command, kept for its
    /// document's ended - the side-task named in place of an orchestrator's step - and its record gone before the agent's
    /// first turn; and by list-side-tasks over every side-task it lists. Windows ends nothing a record names, for none is
    /// ever written there: the record is said as one that system never writes, by the same command, and left. Nothing is
    /// signalled: the group a record names is no process's, and the table that would name its members cannot be read.
    /// </summary>
    [Fact]
    public async Task WhatAGoneProcessOfASideTaskLeftRunning_IsEndedByItsNextRun_BeforeAnythingRuns_AndByTheListing()
    {
        var said = new StringWriter();
        var ended = new DssHarness.Core.Orchestration.EndedChildSessions();
        var (harness, temp, service, stored, _) = await RepoAsync(children: made => new DssHarness.Core.Orchestration.ChildSessions(
            made.FileSystem,
            made.Identity,
            new LeftSessions(made.Platform, new ChildSessionsTests.WithheldTable()),
            new DssHarness.Core.Output.ConsoleHarnessOutput(said, said, verbose: false),
            ended));
        using var tree = temp;
        const int Owner = ChildSessionsTests.NoProcess - 1;
        const int Listed = ChildSessionsTests.NoProcess - 4;

        _ = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "first", Model: "glm-5.4", Name: "kept"), Token);

        var layout = LayoutOf(temp, "kept");
        var record = Left(ChildSessionsTests.NoProcess);
        bool? leftAtTheTurn = null;

        stored.Script = (run, events, _) =>
        {
            leftAtTheTurn = File.Exists(record);
            return StoredClient.Answered(run, events, "the answer");
        };

        var again = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "again", Model: "glm-5.4", Resume: "kept"), Token);

        Assert.Equal(HarnessExit.Success, again.ExitCode);

        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(
                [
                    $"run-side-task: WARN - '{record}' is {DssHarness.Core.Orchestration.ChildSessions.RecordKind}, which this system never writes: session "
                        + $"{ChildSessionsTests.NoProcess} cannot be ended on Windows, whose bound and contained children are held in a job that ends them with "
                        + "the process that held it, so none is ever left running for a sweep to end. It was left as it is.",
                ],
                ChildSessionsTests.Lines(said).Where(line => line.Length > 0));
            Assert.Equal(((bool?)true, true), (leftAtTheTurn, File.Exists(record)));
            Assert.Empty(ended.All);
            return;
        }

        var unreached = "the process table could not be read to end the contained child's session (the table is withheld): its group had "
            + "already ended, and what it started outside the group was not reached";
        var first = new DssHarness.Core.Orchestration.EndedChildSession(null, null, null, ChildSessionsTests.NoProcess, "p", Owner, unreached, Group: false, SideTask: "kept");

        Assert.Equal(
            [
                $"run-side-task: the side-task 'kept' left session {ChildSessionsTests.NoProcess} ('p') running, and the process that started it "
                    + $"(pid {Owner}) has gone; it was ended, and {unreached}",
            ],
            ChildSessionsTests.Lines(said).Where(line => line.Length > 0));
        Assert.Equal([first], ended.All);
        Assert.Equal(((bool?)false, false), (leftAtTheTurn, File.Exists(record)));

        var document = new JsonObject();
        ended.WriteInto(document);

        Assert.True(
            JsonNode.DeepEquals(
                new JsonArray(new JsonObject
                {
                    ["sideTask"] = "kept",
                    ["session"] = ChildSessionsTests.NoProcess,
                    ["group"] = false,
                    ["program"] = "p",
                    ["owner"] = Owner,
                    ["unreached"] = unreached,
                }),
                document["ended"]),
            document.ToJsonString());

        var listedRecord = Left(Listed);
        var listing = await service.ListAsync(temp.Path, json: false, Token);

        Assert.Equal(HarnessExit.Success, listing.ExitCode);
        Assert.Equal([first, first with { Session = Listed }], ended.All);
        Assert.False(File.Exists(listedRecord));
        Assert.Equal(
            $"list-side-tasks: the side-task 'kept' left session {Listed} ('p') running, and the process that started it (pid {Owner}) has gone; it was "
                + $"ended, and {unreached}",
            ChildSessionsTests.Lines(said).Where(line => line.Length > 0).Last());

        // A record the side-task's process left behind it, as a killed one leaves it: its leader no process, its owner gone.
        string Left(int session)
        {
            var file = DssHarness.Core.Orchestration.OrchestratorLayout.ChildFile(layout.Directory, session);

            Directory.CreateDirectory(DssHarness.Core.Orchestration.OrchestratorLayout.ChildrenDirectory(layout.Directory));
            File.WriteAllText(file, new JsonObject
            {
                ["session"] = session,
                ["started"] = "a start",
                ["program"] = "p",
                ["owner"] = new JsonObject { ["machine"] = harness.Identity.CurrentMachine, ["processId"] = Owner },
            }.ToJsonString());

            return file;
        }
    }

    /// <summary>
    /// A side-task's directory that holds what a killed process left - children/ - and no record of its own (task.json
    /// never written, or removed) is no side-task, so --name takes its name: the claim sweeps it once every refusal has
    /// passed, before its owner is written, and what was left is ended before anything of the new one runs - said as a line
    /// of the command, its record gone. Windows ends nothing a record names: the record is said as one that system never
    /// writes, and left. Red where a side-task named by the person sweeps nothing at its claim (SideTaskService.NewAsync).
    /// </summary>
    [Fact]
    public async Task ANameWhoseDirectoryHoldsOnlyWhatAKilledProcessLeft_IsTaken_AndWhatWasLeftIsEnded()
    {
        var said = new StringWriter();
        var ended = new DssHarness.Core.Orchestration.EndedChildSessions();
        var (harness, temp, service, stored, _) = await RepoAsync(children: made => new DssHarness.Core.Orchestration.ChildSessions(
            made.FileSystem,
            made.Identity,
            new LeftSessions(made.Platform, new ChildSessionsTests.WithheldTable()),
            new DssHarness.Core.Output.ConsoleHarnessOutput(said, said, verbose: false),
            ended));
        using var tree = temp;
        const int Owner = ChildSessionsTests.NoProcess - 1;
        var layout = LayoutOf(temp, "left");
        var record = DssHarness.Core.Orchestration.OrchestratorLayout.ChildFile(layout.Directory, ChildSessionsTests.NoProcess);
        bool? leftAtTheTurn = null;

        Directory.CreateDirectory(DssHarness.Core.Orchestration.OrchestratorLayout.ChildrenDirectory(layout.Directory));
        File.WriteAllText(record, new JsonObject
        {
            ["session"] = ChildSessionsTests.NoProcess,
            ["started"] = "a start",
            ["program"] = "p",
            ["owner"] = new JsonObject { ["machine"] = harness.Identity.CurrentMachine, ["processId"] = Owner },
        }.ToJsonString());

        stored.Script = (run, events, _) =>
        {
            leftAtTheTurn = File.Exists(record);
            return StoredClient.Answered(run, events, "the answer");
        };

        var run = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "first", Model: "glm-5.4", Name: "left"), Token);

        Assert.Equal(HarnessExit.Success, run.ExitCode);
        Assert.True(File.Exists(layout.TaskFile));

        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(
                [
                    $"run-side-task: WARN - '{record}' is {DssHarness.Core.Orchestration.ChildSessions.RecordKind}, which this system never writes: session "
                        + $"{ChildSessionsTests.NoProcess} cannot be ended on Windows, whose bound and contained children are held in a job that ends them with "
                        + "the process that held it, so none is ever left running for a sweep to end. It was left as it is.",
                ],
                ChildSessionsTests.Lines(said).Where(line => line.Length > 0));
            Assert.Equal(((bool?)true, true), (leftAtTheTurn, File.Exists(record)));
            Assert.Empty(ended.All);
            return;
        }

        var unreached = "the process table could not be read to end the contained child's session (the table is withheld): its group had "
            + "already ended, and what it started outside the group was not reached";

        Assert.Equal(
            [
                $"run-side-task: the side-task 'left' left session {ChildSessionsTests.NoProcess} ('p') running, and the process that started it "
                    + $"(pid {Owner}) has gone; it was ended, and {unreached}",
            ],
            ChildSessionsTests.Lines(said).Where(line => line.Length > 0));
        Assert.Equal(
            [new DssHarness.Core.Orchestration.EndedChildSession(null, null, null, ChildSessionsTests.NoProcess, "p", Owner, unreached, Group: false, SideTask: "left")],
            ended.All);
        Assert.Equal(((bool?)false, false), (leftAtTheTurn, File.Exists(record)));
    }

    /// <summary>
    /// A side-task the person did not name is named by the second it began with the first words of its first message;
    /// another begun in the same second with the same words takes the first free suffix, inside the claim.
    /// </summary>
    [Fact]
    public async Task ADerivedName_HasItsSecond_AndASuffixWhereAnotherBeganInTheSameSecond()
    {
        var clock = new ManualClock();
        var (harness, temp, service, _, _) = await RepoAsync(clock);
        using var tree = temp;

        var first = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "Hello there, agent!", Model: "glm-5.4"), Token);
        var second = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "Hello there, agent!", Model: "glm-5.4"), Token);

        var name = clock.GetUtcNow().LocalDateTime.ToString("yyyy-MM-dd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + "-hello-there-agent";

        Assert.Equal((HarnessExit.Success, HarnessExit.Success), (first.ExitCode, second.ExitCode));
        Assert.Equal([$"Records: {LayoutOf(temp, name).Directory}"], first.Details);
        Assert.Equal([$"Records: {LayoutOf(temp, name + "-2").Directory}"], second.Details);
        Assert.Equal(name + "-2", RecordOf(harness, temp, LayoutOf(temp, name + "-2").Directory)!.Name);
    }

    /// <summary>
    /// A derived name a thousand side-tasks hold already - each a directory, and one more an owner file alone - is given the
    /// smallest suffix none of them holds, found from one listing of the side-tasks' directory: no count of tries refuses
    /// the thousand-and-second, and the claim writes its record under the name it took.
    /// </summary>
    [Fact]
    public void AThousandSameNamedSideTasks_AreAllNamed()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var root = Path.Combine(temp.Path, ".side-tasks");

        for (var each = 1; each <= 1000; each++)
        {
            Directory.CreateDirectory(Path.Combine(root, each == 1 ? "same" : $"same-{each}"));
        }

        File.WriteAllText(Path.Combine(root, "same-1001" + SideTaskLayout.OwnerSuffix), "{}");
        var owner = new SideTaskOwner(harness.FileSystem, harness.OrchestrationStore, harness.Identity);

        var (layout, record, reclaimed) = owner.ClaimNew(root, "same", derived: true, taken => new SideTaskRecord(taken, DateTimeOffset.UnixEpoch));

        Assert.Equal(("same-1002", "same-1002", (string?)null), (layout.Name, record.Name, reclaimed));
        Assert.Equal("same-1002", new SideTaskStore(harness.FileSystem).Read(layout)!.Name);

        // Nothing else was written: the thousand directories and the lone owner file are as they were.
        Assert.Equal(1001, Directory.EnumerateDirectories(root).Count());
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(root, "same-1000")));
    }

    /// <summary>
    /// A side-task whose owner file the system would not write ends in the code of a file failure the harness met (16), saying
    /// why, however the system ended the write - its failure, a denial, its abort - in the one wording of a claim whose owner is
    /// not written, with no advice of another name, which the same would meet, and nothing of the side-task written.
    /// </summary>
    [Theory]
    [InlineData("failed", "The device is not ready.")]
    [InlineData("denied", "Access to the path is denied.")]
    [InlineData("aborted", "the system ended the call.")]
    public void ASideTaskWhoseOwnerCannotBeWritten_IsRefused_SayingWhy(string how, string said)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var root = Path.Combine(temp.Path, ".side-tasks");
        var layout = new SideTaskLayout(root, "kept");
        var files = new UnwrittenFile(harness.FileSystem, layout.OwnerFile, RaisingStream.Raised(how));
        var owner = new SideTaskOwner(files, new DssHarness.Core.Orchestration.OrchestrationStore(files, harness.Output), harness.Identity);

        var refused = Assert.Throws<HarnessException>(() => owner.ClaimNew(root, "kept", derived: false, taken => new SideTaskRecord(taken, DateTimeOffset.UnixEpoch)));

        Assert.Equal(
            (HarnessExit.FileFailed, $"side-task 'kept' was not claimed: its owner '{layout.OwnerFile}' could not be written, and every claim of side-task 'kept' is refused while it cannot be - once it can be, side-task 'kept' can be claimed again: {said}"),
            (refused.ExitCode, refused.Message));
        Assert.Empty(Directory.EnumerateFileSystemEntries(root));
    }

    /// <summary>
    /// A new side-task whose first record cannot be written - a full disk - and whose owner cannot then be given back - a file
    /// another program holds - raises the record's failure with the owner's beside it, never in its place, in the code they
    /// come to (16), the record's words first. Red where what giving the owner back met replaces the claim's own failure
    /// (SideTaskOwner.ClaimNew).
    /// </summary>
    [Fact]
    public void ANewClaimWhoseOwnerCannotBeGivenBack_RaisesItBesideTheClaimsFailure()
    {
        const string Full = "There is not enough space on the disk.";
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var root = Path.Combine(temp.Path, ".side-tasks");
        var layout = new SideTaskLayout(root, "kept");
        var files = new UnreleasedClaim(harness.FileSystem, layout, new IOException(Full), new IOException(Held));
        var owner = new SideTaskOwner(files, new DssHarness.Core.Orchestration.OrchestrationStore(files, harness.Output), harness.Identity);

        var raised = Assert.IsType<HarnessException>(Assert.ThrowsAny<Exception>(() => owner.ClaimNew(root, "kept", derived: false, taken => new SideTaskRecord(taken, DateTimeOffset.UnixEpoch))));

        Assert.Equal((HarnessExit.FileFailed, $"{Full} Then, met beside it: {Held}"), (raised.ExitCode, raised.Message));
        Assert.Equal<Exception>([files.Unwritten, files.Unreleased], Assert.IsType<AggregateException>(raised.InnerException).InnerExceptions);
        Assert.True(File.Exists(layout.OwnerFile));
    }

    /// <summary>The file system, but a side-task's record of <paramref name="layout"/> meets <see cref="Unwritten"/> as it is written, and its owner <see cref="Unreleased"/> as it is removed.</summary>
    private sealed class UnreleasedClaim(IFileSystem inner, SideTaskLayout layout, Exception unwritten, Exception unreleased) : PassThroughFileSystem(inner)
    {
        /// <summary>What a write of the record meets.</summary>
        public Exception Unwritten { get; } = unwritten;

        /// <summary>What a removal of the owner meets.</summary>
        public Exception Unreleased { get; } = unreleased;

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (string.Equals(path, layout.TaskFile, StringComparison.Ordinal))
            {
                throw Unwritten;
            }

            base.WriteAtomic(path, write, cancellationToken);
        }

        public override void DeleteFile(string path)
        {
            if (string.Equals(path, layout.OwnerFile, StringComparison.Ordinal))
            {
                throw Unreleased;
            }

            base.DeleteFile(path);
        }
    }

    /// <summary>The file system, but the system ends the write of <paramref name="file"/> as <paramref name="raised"/> says.</summary>
    private sealed class UnwrittenFile(IFileSystem inner, string file, Exception raised) : PassThroughFileSystem(inner)
    {
        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (string.Equals(path, file, StringComparison.Ordinal))
            {
                throw raised;
            }

            base.WriteAtomic(path, write, cancellationToken);
        }
    }

    /// <summary>
    /// A name of two hundred characters is a side-task's, its records past Windows' 260 characters written under it and read
    /// back: no name is held to a length of the tool's own, only to what the file system takes as one.
    /// </summary>
    [Fact]
    public async Task ATwoHundredCharacterSideTaskName_IsTaken_ItsRecordsPastTheSystemsOldLimit()
    {
        var (harness, temp, service, _, _) = await RepoAsync();
        using var tree = temp;
        var name = new string('n', 200);
        var layout = LayoutOf(temp, name);

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: name), Token);

        Assert.True(HarnessExit.Success == outcome.ExitCode, outcome.Message);
        Assert.Equal([$"Records: {layout.Directory}"], outcome.Details);
        Assert.Equal(name, RecordOf(harness, temp, layout.Directory)!.Name);
        Assert.Contains(harness.FileSystem.EnumerateFiles(layout.Directory, recursive: true), file => file.Length > 260 || !OperatingSystem.IsWindows());
    }

    /// <summary>
    /// A one shot's try that failed as the one before it did, in the same words, on another model than that try ended on, is
    /// a new failure, tried again: the model a try ended on is the one its walk last stood on, never the one it was asked
    /// for. Here the first try moves to the second model and fails there; the second fails on the first, the second model
    /// not starting; the third fails as the second did, and ends the turn. Red where a try's failure is told by the model
    /// it was asked for (Failing).
    /// </summary>
    [Fact]
    public async Task ATryThatFailsInTheSameWordsOnAnotherModel_IsTriedAgain_TheModelBeingTheOneItEndedOn()
    {
        var clock = new TimerClock();
        var (_, temp, service, stored, _) = await RepoAsync(clock);
        using var tree = temp;
        stored.Script = (run, _, _) => Task.FromResult(stored.Runs.Count switch
        {
            1 => new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: "the first failure"),
            4 or 6 => AgentEndings.NotStarted(StoredClient.ClientName, AgentNotStartedBecause.ProgramMissing, "the program is gone", run.Model, new Masking()),
            _ => new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: "E"),
        });

        var outcome = await ClockDrive.UntilEndedAsync(
            clock,
            service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Tier: "pair", Name: "models", Efforts: ["high"]), Token),
            SideTaskService.RetryFirstWait,
            mostSteps: 10,
            Token);

        Assert.Equal((HarnessExit.CommandFailed, $"side-task 'models' ended Failed, {Working.FailedTheSameWay}: E"), (outcome.ExitCode, outcome.Message));
        Assert.Equal(["narrow-2", "narrow-1", "narrow-2", "narrow-1", "narrow-2", "narrow-1"], stored.Runs.Select(run => run.Model));
    }

    /// <summary>
    /// A one shot whose agent fails is tried again after a doubling wait, each wait told, for as long as it fails in a new
    /// way; a try that fails as an earlier one did, on the same model, ends it and says so - three tries here, each a turn
    /// of its record, never a count of the tool's own.
    /// </summary>
    [Fact]
    public async Task ASideTaskFailingTheSameWayTwice_StopsAndTells()
    {
        var clock = new TimerClock();
        var (harness, temp, service, stored, _) = await RepoAsync(clock);
        using var tree = temp;
        var errors = new Queue<string>(["the first failure", "the second failure", "the second failure"]);
        stored.Script = (run, _, _) => Task.FromResult(new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: errors.Dequeue()));

        var outcome = await ClockDrive.UntilEndedAsync(
            clock,
            service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "failing"), Token),
            SideTaskService.RetryFirstWait,
            mostSteps: 10,
            Token);

        Assert.Equal(
            (HarnessExit.CommandFailed, $"side-task 'failing' ended Failed, {Working.FailedTheSameWay}: the second failure"),
            (outcome.ExitCode, outcome.Message));
        Assert.Equal(3, stored.Runs.Count);
        Assert.Empty(errors);
        Assert.Equal(
            [(AgentRunStatus?)AgentRunStatus.Failed, AgentRunStatus.Failed, AgentRunStatus.Failed],
            RecordOf(harness, temp, LayoutOf(temp, "failing").Directory)!.Turns.Select(turn => turn.Status));
        Assert.Equal(
            [
                $"{SideTaskService.RunCommand}: waits for the turn of side-task 'failing': the turn ended Failed: the first failure; tries again in 30s",
                $"{SideTaskService.RunCommand}: has waited 30s for the turn of side-task 'failing': the turn ended Failed: the second failure; tries again in 1m00s",
            ],
            harness.StandardOutput.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    /// <summary>
    /// A try that fails as an earlier one did ends the tries whatever each try's stop left: a temporary is named anew each
    /// time, and one failure stands the same beside one, beside another and beside none - each of them a launch paid for.
    /// </summary>
    /// <param name="first">What the first try's stop left; null for nothing.</param>
    /// <param name="second">What the second's did; null for nothing.</param>
    [Theory]
    [InlineData("'c.part-1' could not be removed: it is held", "'c.part-2' could not be removed: it is held")]
    [InlineData("'c.part-1' could not be removed: it is held", null)]
    [InlineData(null, "'c.part-2' could not be removed: it is held")]
    public async Task ASideTaskFailingTheSameWayTwice_Stops_WhateverEachTryLeft(string? first, string? second)
    {
        var clock = new TimerClock();
        var (_, temp, service, stored, _) = await RepoAsync(clock);
        using var tree = temp;
        stored.Script = (run, _, _) =>
        {
            var left = stored.Runs.Count == 1 ? first : second;

            return Task.FromResult(new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: StoppedLeavingException.Told("the same failure", left)) { StopLeft = left });
        };

        var outcome = await ClockDrive.UntilEndedAsync(
            clock,
            service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "same"), Token),
            SideTaskService.RetryFirstWait,
            mostSteps: 10,
            Token);

        Assert.Equal(2, stored.Runs.Count);
        Assert.Equal(
            (HarnessExit.CommandFailed, $"side-task 'same' ended Failed, {Working.FailedTheSameWay}: {StoppedLeavingException.Told("the same failure", second)}"),
            (outcome.ExitCode, outcome.Message));
    }

    /// <summary>
    /// The chat over a client that stores its conversations: one request per message, each going on with the stored
    /// conversation, the turn recorded per message, and the whole in one stored stream.
    /// </summary>
    [Fact]
    public async Task TheChat_RunsOneRequestPerMessage_GoingOnWithTheStoredConversation()
    {
        var (harness, temp, service, stored, _) = await RepoAsync();
        using var tree = temp;
        var typed = new Typed(["what is here?", "and now?"]);

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: "glm-5.4", Name: "talk", Chat: typed.Chat()), Token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal("side-task 'talk' ended, 2 turn(s) in all", outcome.Message);
        Assert.Equal([$"Records: {LayoutOf(temp, "talk").Directory}"], outcome.Details);
        Assert.Equal(2, stored.Runs.Count);
        Assert.Null(stored.Runs[0].Conversation);
        Assert.NotNull(stored.Runs[1].Conversation);
        Assert.Equal(stored.Runs[0].StepDirectory, stored.Runs[1].StepDirectory);

        var record = RecordOf(harness, temp, stored.Runs[0].StepDirectory)!;
        Assert.Equal((2, SideTaskStatus.Ended), (record.Turns.Count, record.Status));
        Assert.Equal(["the answer", "the answer"], typed.Said);
        Assert.Equal(new AgentUsage(20, 10, 0, 0, 0, 0), record.InAll!.Total);
    }

    /// <summary>
    /// The chat over a client that renders its conversations: ONE launch for the whole chat, the person's later
    /// messages reaching the agent through the channel a message to an agent at work uses, each message of the person's
    /// in the transcript - the later ones too - and the launch ending when the chat does, its record ended.
    /// </summary>
    [Fact]
    public async Task TheChat_OverAClientThatHoldsItsLaunchOpen_PostsTheLaterMessagesToIt_AndRecordsEach()
    {
        var (harness, temp, service, _, rendered) = await RepoAsync();
        using var tree = temp;
        var typed = new Typed(["first", "second"]);

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: "claude-sonnet-5-6", Name: "held", Chat: typed.Chat()), Token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        var run = Assert.Single(rendered.Runs);
        Assert.True(run.Chat);
        Assert.Equal(["about: first", "about: second"], typed.Said);

        var record = RecordOf(harness, temp, run.StepDirectory)!;
        Assert.Equal(SideTaskStatus.Ended, record.Status);
        Assert.Equal(new AgentUsage(7, 3, 0, 0, 0, 0), record.InAll!.Total);

        var transcript = await File.ReadAllLinesAsync(Path.Combine(run.StepDirectory, "transcript.md"), Token);
        Assert.Equal(["    first", "    second"], transcript.Where((line, at) => at > 0 && transcript[at - 1] == "person:"));
    }

    /// <summary>
    /// A launch held open that ends by itself - its context outgrown - leaves no line of the person's unanswered: the
    /// line it was given and never answered - written to it, said as written, and taken by the turn that outgrew the
    /// context, as the real client does - begins a new launch, going on from the conversation compacted, and the person
    /// is told, and told the conversation was compacted as the new launch begins it - as its first turn ends, where a
    /// client that renders its conversations can no longer end never started. What is unanswered is the client's own
    /// count of what its turns answered, never what was written.
    /// </summary>
    [Fact]
    public async Task ALaunchThatEndsByItself_LosesNoLine_ANewLaunchGoesOnFromTheConversation()
    {
        var (_, temp, service, _, rendered) = await RepoAsync();
        using var tree = temp;
        rendered.EndsAfterTurns = 1;
        var typed = new Typed(["first", "second"], until: "about: second");

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: "claude-sonnet-5-6", Name: "relaunched", Chat: typed.Chat()), Token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(["first", "second"], rendered.Runs.Select(run => run.UserPrompt));
        Assert.Null(rendered.Runs[0].Continuation);
        Assert.Equal(
            string.Join(
                "\n",
                $"{AgentCompaction.SaysWhatItIs}1. Everything up to iteration 0 is reduced to what you wrote and what you called; the last 1 iterations are word for word.",
                string.Empty,
                "The run context and the task, as they were sent:",
                string.Empty,
                "first",
                string.Empty,
                "The last iterations, word for word:",
                string.Empty,
                "iteration 1 of 1:",
                "about: first",
                string.Empty,
                "The task again:",
                string.Empty,
                "first"),
            rendered.Runs[1].Continuation!.Text!.ReplaceLineEndings("\n"));
        Assert.Equal(
            [
                "about: first",
                "the agent's launch ended ContextExhausted: the context is full; the next message begins a new launch, going on from the conversation so far",
                "about: second",
                $"compacted: {AgentCompaction.OutgrewItsContext}; this turn begins a new conversation from what it holds",
            ],
            typed.Said);

        // The line the ended launch never answered is the new launch's own, read and written once.
        var transcript = await File.ReadAllLinesAsync(Path.Combine(LayoutOf(temp, "relaunched").Directory, "transcript.md"), Token);
        Assert.Equal(["    first", "    second"], transcript.Where((line, at) => at > 0 && transcript[at - 1] == "person:"));
    }

    /// <summary>
    /// A launch gone between one turn's end and taking the message written to it meanwhile - by the client's own count of
    /// the messages it took - ended between turns: the turn before it ended well and keeps its own ending, never the
    /// launch's failure, and the line it never took goes on to the next launch, written to the transcript once.
    /// </summary>
    [Fact]
    public async Task ALaunchGoneBetweenTurns_LeavesTheTurnBeforeItAsItEnded_TheLineItNeverTookGoesOn()
    {
        var (harness, temp, service, _, rendered) = await RepoAsync();
        using var tree = temp;
        rendered.GoneBeforeTurn = 2;
        var posted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var heard = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rendered.WhileTurning = (_, _) => posted.Task.WaitAsync(TestBound.Hang);
        var lines = new Queue<string>(["first", "second"]);
        var said = new List<string>();
        var chat = new SideTaskChat(
            async token =>
            {
                if (lines.TryDequeue(out var line))
                {
                    return line;
                }

                // The second line is written while the first turn runs; the person waits for its answer, then leaves.
                posted.TrySetResult();
                await heard.Task.WaitAsync(TestBound.Hang, token);
                return null;
            },
            line =>
            {
                lock (said)
                {
                    said.Add(line);
                }

                if (line == "about: second")
                {
                    heard.TrySetResult();
                }
            });

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: "claude-sonnet-5-6", Name: "between", Chat: chat), Token);

        Assert.Equal((HarnessExit.Success, "side-task 'between' ended, 2 turn(s) in all"), (outcome.ExitCode, outcome.Message));
        Assert.Equal(["first", "second"], rendered.Runs.Select(run => run.UserPrompt));
        Assert.Equal(
            [
                "about: first",
                "the agent's launch ended Failed: the program is gone; the next message begins a new launch, going on from the conversation so far",
                "about: second",
            ],
            said);

        var record = RecordOf(harness, temp, LayoutOf(temp, "between").Directory)!;
        Assert.Equal([(AgentRunStatus?)null, AgentRunStatus.Completed], record.Turns.Select(turn => turn.Status));

        var transcript = await File.ReadAllLinesAsync(Path.Combine(LayoutOf(temp, "between").Directory, "transcript.md"), Token);
        Assert.Equal(["    first", "    second"], transcript.Where((line, at) => at > 0 && transcript[at - 1] == "person:"));
    }

    /// <summary>
    /// An interrupt at a chat's prompt, which a Windows console ends the reading of the line with, leaves the chat open: it
    /// is said as the first interrupt, the line typed next is the agent's, and only the end of the input ends the chat.
    /// </summary>
    [Fact]
    public async Task AnInterruptThatEndsTheReadingOfAChatsLine_LeavesTheChatOpen_AndTheNextLineIsTaken()
    {
        var (harness, temp, service, _, rendered) = await RepoAsync();
        using var tree = temp;
        using var answered = new ManualResetEventSlim();
        var token = Token;
        var terminal = new SideTaskTerminal(harness.Output, chat: true);
        var readings = 0;
        var interrupted = false;
        var lines = new TerminalLines(
            () =>
            {
                interrupted = false;

                switch (++readings)
                {
                    case 1:
                        // The reading ends before the process is told of the interrupt, as it may.
                        interrupted = true;
                        return null;
                    case 2:
                        terminal.Interrupted();
                        return "first";
                    default:
                        Assert.True(answered.Wait(TestBound.Hang.Span, token), "the line typed after the interrupt was never answered");
                        return null;
                }
            },
            () => interrupted);
        var chat = SideTaskChat.Typed(
            lines,
            said =>
            {
                if (said == "about: first")
                {
                    answered.Set();
                }
            });

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: "claude-sonnet-5-6", Name: "prompted", Chat: chat) { Interrupts = terminal.Interrupts }, token);

        Assert.Equal((HarnessExit.Success, "side-task 'prompted' ended, 1 turn(s) in all"), (outcome.ExitCode, outcome.Message));
        Assert.Equal(["first"], rendered.Runs.Select(run => run.UserPrompt));
        Assert.Equal(3, readings);
        Assert.Equal(
            [$"{SideTaskService.RunCommand}: WARN - {SideTaskTerminal.ChatIdle}"],
            harness.StandardError.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    /// <summary>
    /// The first interrupt of a chat whose launch is held open is said by whether a turn of the agent's is under way - the
    /// launch's own turns telling it: in a turn, the turn is cut; between turns, the launch idle, nothing is, and it says
    /// so. Either way it is the one line the command says of it.
    /// </summary>
    [Theory]
    [InlineData(true, SideTaskTerminal.ChatCut)]
    [InlineData(false, SideTaskTerminal.ChatIdle)]
    public async Task TheFirstInterrupt_OfALaunchHeldOpen_IsSaidByWhetherATurnIsUnderWay(bool inATurn, string line)
    {
        var (harness, temp, service, _, rendered) = await RepoAsync();
        using var tree = temp;
        var terminal = new SideTaskTerminal(harness.Output, chat: true);
        var pressed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var lines = new Queue<string>(["first"]);
        var directory = LayoutOf(temp, "pressed").Directory;

        // In a turn: pressed as the turn's text comes, the turn held until it was.
        rendered.WhileTurning = (_, _) => inATurn ? pressed.Task.WaitAsync(TestBound.Hang) : Task.CompletedTask;

        var chat = new SideTaskChat(
            async token =>
            {
                if (lines.TryDequeue(out var typed))
                {
                    return typed;
                }

                // The turn recorded - so ended - the launch is idle between turns: pressed there, and the person leaves.
                await TestWaits.UntilAsync(() => Recorded() >= 1, token);

                if (!inATurn)
                {
                    terminal.Interrupted();
                }

                return null;
            },
            said =>
            {
                if (inATurn && said == "about: first")
                {
                    terminal.Interrupted();
                    pressed.TrySetResult();
                }
            });

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: "claude-sonnet-5-6", Name: "pressed", Chat: chat) { Interrupts = terminal.Interrupts }, Token);

        Assert.Equal((HarnessExit.Success, "side-task 'pressed' ended, 1 turn(s) in all"), (outcome.ExitCode, outcome.Message));
        Assert.Equal(1, terminal.Interrupts.Presses);
        Assert.Equal(
            [$"{SideTaskService.RunCommand}: WARN - {line}"],
            harness.StandardError.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

        int Recorded()
        {
            try
            {
                return RecordOf(harness, temp, directory)?.Turns.Count ?? 0;
            }
            catch (IOException)
            {
                // Read while it is written: read again.
                return 0;
            }
        }
    }

    /// <summary>
    /// Whether a turn of the agent's is under way is told by its own turns - one begun and not ended - however many of the
    /// person's messages were written to the launch while another ran: a launch gone in the middle of its third turn,
    /// two messages written while its first ran, leaves its second turn - which ended well - as it ended, never with the
    /// launch's failure, and the third turn's line goes on to the next launch, written to the transcript once.
    /// </summary>
    [Fact]
    public async Task ALaunchGoneInsideATurn_LeavesTheTurnsThatEndedAsTheyEnded_HoweverManyMessagesWaited()
    {
        var (harness, temp, service, _, rendered) = await RepoAsync();
        using var tree = temp;
        rendered.FailsOnTurn = 3;
        rendered.FailsWithoutAResult = true;
        var posted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var heard = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rendered.WhileTurning = (_, _) => posted.Task.WaitAsync(TestBound.Hang);
        var lines = new Queue<string>(["first", "second", "third"]);
        var said = new List<string>();
        var chat = new SideTaskChat(
            async token =>
            {
                if (lines.TryDequeue(out var line))
                {
                    return line;
                }

                // Every line is written to the launch while its first turn runs; the person waits for the last one's
                // answer, then leaves.
                posted.TrySetResult();
                await heard.Task.WaitAsync(TestBound.Hang, token);
                return null;
            },
            line =>
            {
                lock (said)
                {
                    said.Add(line);
                }

                if (line == "about: third")
                {
                    heard.TrySetResult();
                }
            });

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: "claude-sonnet-5-6", Name: "waited", Chat: chat), Token);

        Assert.Equal((HarnessExit.Success, "side-task 'waited' ended, 3 turn(s) in all"), (outcome.ExitCode, outcome.Message));
        Assert.Equal(["first", "third"], rendered.Runs.Select(run => run.UserPrompt));
        Assert.Equal(
            [
                "about: first",
                "about: second",
                "the agent's launch ended Failed: the API failed; the next message begins a new launch, going on from the conversation so far",
                "about: third",
            ],
            said);

        var record = RecordOf(harness, temp, LayoutOf(temp, "waited").Directory)!;
        Assert.Equal([(AgentRunStatus?)null, null, AgentRunStatus.Completed], record.Turns.Select(turn => turn.Status));

        var transcript = await File.ReadAllLinesAsync(Path.Combine(LayoutOf(temp, "waited").Directory, "transcript.md"), Token);
        Assert.Equal(["    first", "    second", "    third"], transcript.Where((line, at) => at > 0 && transcript[at - 1] == "person:"));
    }

    /// <summary>
    /// The conversation a new launch goes on from is the whole side-task since it began, every launch of it read as one:
    /// its iterations numbered on across the launches - never each launch's own count from one again - and each later
    /// launch's first message the person's own.
    /// </summary>
    [Fact]
    public async Task TheConversationANewLaunchGoesOnFrom_NumbersItsIterationsAcrossEveryLaunch()
    {
        var (_, temp, service, _, rendered) = await RepoAsync();
        using var tree = temp;
        rendered.EndsAfterTurns = 1;
        var typed = new Typed(["first", "second", "third"], until: "about: third");

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: "claude-sonnet-5-6", Name: "numbered", Chat: typed.Chat()), Token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(["first", "second", "third"], rendered.Runs.Select(run => run.UserPrompt));

        // Each launch's turn that outgrew the context is an iteration of the conversation too: the second launch's answer
        // is the third, never its launch's first. Each line a launch never answered is read once, as the next launch's
        // own: "second" once, and "third" not yet, for it is the third launch's task.
        Assert.Equal(
            string.Join(
                "\n",
                $"{AgentCompaction.SaysWhatItIs}3. Everything up to iteration 0 is reduced to what you wrote and what you called; the last 2 iterations are word for word.",
                string.Empty,
                "The run context and the task, as they were sent:",
                string.Empty,
                "first",
                string.Empty,
                "The last iterations, word for word:",
                string.Empty,
                "iteration 1 of 3:",
                "about: first",
                string.Empty,
                "the engine:",
                "second",
                string.Empty,
                "iteration 3 of 3:",
                "about: second",
                string.Empty,
                "The task again:",
                string.Empty,
                "first"),
            rendered.Runs[2].Continuation!.Text!.ReplaceLineEndings("\n"));
    }

    /// <summary>
    /// A launch held open for a chat is never tried again by the runner - a try would begin again from its first message,
    /// redoing it and losing every line it had taken: a turn that fails ends the launch, and the line it never answered
    /// begins a new launch going on from the conversation so far, the person told. The launch's ending is its failed
    /// turn's where that turn ended with a result; where it ended with none, no turn recorded takes it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFailedTurnOfALaunchHeldOpen_IsNeverTriedAgain_ANewLaunchGoesOnFromTheConversation(bool withoutAResult)
    {
        var (harness, temp, service, _, rendered) = await RepoAsync();
        using var tree = temp;
        rendered.FailsOnTurn = 2;
        rendered.FailsWithoutAResult = withoutAResult;
        var typed = new Typed(["first", "second"], until: "about: second");

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: "claude-sonnet-5-6", Name: "unretried", Chat: typed.Chat()), Token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(["first", "second"], rendered.Runs.Select(run => run.UserPrompt));
        Assert.Equal(
            Carried(1, "first", ["iteration 1 of 1:", "about: first"]),
            rendered.Runs[1].Continuation!.Text!.ReplaceLineEndings("\n"));
        Assert.Equal(
            [
                "about: first",
                "the agent's launch ended Failed: the API failed; the next message begins a new launch, going on from the conversation so far",
                "about: second",
            ],
            typed.Said);
        AgentRunStatus?[] endings = withoutAResult ? [null, AgentRunStatus.Completed] : [null, AgentRunStatus.Failed, AgentRunStatus.Completed];
        Assert.Equal(endings, RecordOf(harness, temp, LayoutOf(temp, "unretried").Directory)!.Turns.Select(turn => turn.Status));
    }

    /// <summary>
    /// A model fallback inside a chat's launch is the chat's to make, never the runner's: the walk ends with the launch's
    /// ending and hands back the entry it would move to, and the chat goes on there from the conversation so far with the
    /// line no turn answered - a new launch where that entry's client holds one open, a request of its own where it
    /// stores its conversations - never answering the chat's first message again. The move is said, and each line is
    /// read and written once.
    /// </summary>
    [Theory]
    [InlineData("claudes", "claude-opus-5-6")]
    [InlineData("balanced", "glm-5.4")]
    public async Task AFallbackInAChat_GoesOnFromTheConversation_NeverFromTheLaunchsFirstMessage(string tier, string movedTo)
    {
        var (harness, temp, service, stored, rendered) = await RepoAsync();
        using var tree = temp;
        rendered.FailsOnTurn = 2;
        var rendersIt = movedTo != "glm-5.4";
        var typed = new Typed(["first", "second"], until: rendersIt ? "about: second" : "the answer");

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Tier: tier, Name: "moved", Chat: typed.Chat()), Token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(
            [
                "about: first",
                $"claude-sonnet-5-6 -> {movedTo} (failed, with no retries)",
                "the agent's launch ended Failed: the API failed; the next message begins a new launch, going on from the conversation so far",
                rendersIt ? "about: second" : "the answer",
            ],
            typed.Said);

        // The launch that failed was the walk's only one: what goes on is the chat's, from "second", the conversation so far
        // carried before it.
        IReadOnlyList<AgentRun> after = rendersIt ? [rendered.Runs[1]] : [Assert.Single(stored.Runs)];
        Assert.Equal(rendersIt ? 2 : 1, rendered.Runs.Count);
        Assert.Equal((movedTo, "second", false), (after[0].Model, after[0].UserPrompt, after[0].Continuation is null));
        Assert.Equal(rendersIt, after[0].Chat);

        var transcript = await File.ReadAllLinesAsync(Path.Combine(LayoutOf(temp, "moved").Directory, "transcript.md"), Token);
        Assert.Equal(["    first", "    second"], transcript.Where((line, at) => at > 0 && transcript[at - 1] == "person:"));

        var record = RecordOf(harness, temp, LayoutOf(temp, "moved").Directory)!;
        Assert.Equal(
            [("claude-sonnet-5-6", (AgentRunStatus?)null), ("claude-sonnet-5-6", AgentRunStatus.Failed), (movedTo, AgentRunStatus.Completed)],
            record.Turns.Select(turn => (turn.Model, turn.Status)));
    }

    /// <summary>
    /// A one shot whose walk moved to a model that served nothing - its launch failed at its first request - ends on that
    /// model, and its document says so beside the one that did serve. Red where `model` is the last that served.
    /// </summary>
    [Fact]
    public async Task AOneShotWhoseLastLaunchWasServedNothing_NamesTheModelItStoodOn()
    {
        var (_, temp, service, _, rendered) = await RepoAsync();
        using var tree = temp;
        rendered.EndsWith = (launch, _) => launch == 1
            ? new AgentRunResult(AgentRunStatus.Failed, Error: "the API failed") { Turns = 1, Served = [new AgentServedModel("claude-sonnet-5-6", 1)] }
            : new AgentRunResult(AgentRunStatus.Failed, Error: "its service is down") { ServiceFailed = true };

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "add a search source", Tier: "claudes", Name: "moved", Json: true), Token);
        var document = JsonNode.Parse(Assert.Single(outcome.Data))!.AsObject();

        Assert.Equal((HarnessExit.CommandFailed, 2, "claude-opus-5-6"), (outcome.ExitCode, rendered.Runs.Count, (string?)document["model"]));
        Assert.Equal(["claude-sonnet-5-6"], document["served"]!.AsArray().Select(served => (string)served!));
    }

    /// <summary>
    /// A one shot's walk that moves past a launch whose stop left something says what it left with the move in the
    /// side-task's transcript, once, and tells the person, whom no line of a chat told the move, after the answer's own
    /// words, once: in the line the command ends on, which is its document's summary, and there as a member of its own too.
    /// The answer is on the model that answered, never the one the walk moved from. Red where the front keeps nothing of a
    /// move it tells no one (TurnFront's FallbackStarted), and where the answer names the first model that served. A control character of the answer
    /// is its escape in text, and as the agent wrote it in the document.
    /// </summary>
    /// <param name="json">Whether the answer is a document.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AOneShotsMovePastALaunchThatLeftSomething_IsSaidWithTheMove_AndToldThePersonWithTheAnswer(bool json)
    {
        const string Left = "'c.part-1', the temporary copy made for 'c', could not be removed: it is held";
        var (_, temp, service, _, rendered) = await RepoAsync();
        using var tree = temp;
        rendered.EndsWith = (launch, _) => launch == 1
            ? new AgentRunResult(AgentRunStatus.Failed, Error: StoppedLeavingException.Told("the API failed", Left)) { StopLeft = Left, Served = [new AgentServedModel("claude-sonnet-5-6", 1)] }
            : new AgentRunResult(AgentRunStatus.Completed, FinalText: "added\u001b[2J") { Served = [new AgentServedModel("claude-opus-5-6", 1)] };

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "add a search source", Tier: "claudes", Name: "moved", Json: json), Token);

        Assert.Equal(
            (HarnessExit.Success, $"side-task 'moved' answered on claude-opus-5-6. Then, met beside it: {Left}.", 2),
            (outcome.ExitCode, outcome.Message, rendered.Runs.Count));

        if (json)
        {
            var document = JsonNode.Parse(Assert.Single(outcome.Data))!.AsObject();
            Assert.Equal((outcome.Message, Left, "claude-opus-5-6", "added\u001b[2J"), ((string?)document["summary"], (string?)document["left"], (string?)document["model"], (string?)document["finalText"]));
        }
        else
        {
            Assert.Equal(["added\\u001b[2J"], outcome.Data);
        }

        var transcript = await File.ReadAllLinesAsync(Path.Combine(LayoutOf(temp, "moved").Directory, "transcript.md"), Token);
        Assert.Equal(
            [$"    moved to claude-opus-5-6: failed, with no retries. Then, met beside it: {Left}."],
            transcript.Where(line => line.Contains(Left, StringComparison.Ordinal)));
    }

    /// <summary>
    /// What each launch of a one shot left is said once, in the order it was: the launch moved past's, then what the ending's
    /// own stop left, after the ending's own words. Red where the answer says the ending's error whole and the move's
    /// leftover after it, the ending's leftover between the two sentences or twice.
    /// </summary>
    [Fact]
    public async Task AOneShotWhoseLaunchesEachLeftSomething_SaysEachOnce_InTheirOrder()
    {
        const string First = "'c.part-1', the temporary copy made for 'c', could not be removed: it is held";
        const string Later = "'d.part-1', the temporary copy made for 'd', could not be removed: it is held";
        var (_, temp, service, _, rendered) = await RepoAsync();
        using var tree = temp;
        rendered.EndsWith = (launch, _) => launch == 1
            ? new AgentRunResult(AgentRunStatus.Failed, Error: StoppedLeavingException.Told("the API failed", First)) { StopLeft = First }
            : new AgentRunResult(AgentRunStatus.Refused, Error: StoppedLeavingException.Told("the model declined", Later)) { StopLeft = Later };

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Tier: "claudes", Name: "both", Json: true), Token);

        Assert.Equal(2, rendered.Runs.Count);
        Assert.Equal($"side-task 'both' ended Refused: the model declined. Then, met beside it: {First}; and {Later}.", outcome.Message);
        Assert.Equal($"{First}; and {Later}", (string?)JsonNode.Parse(Assert.Single(outcome.Data))!["left"]);
    }

    /// <summary>
    /// What a line of a one shot's wait told is never said again by its answer, and what no line told - the launch its walk
    /// moved past in the try before - still is, though a try after it answered: its document holds both. Red where each try
    /// begins with nothing seen of the one before it (TriedAsync's take), and where what the wait told is kept untold.
    /// </summary>
    [Fact]
    public async Task WhatAnEarlierTryOfAOneShotLeft_IsToldWithTheAnswer_WhereNoWaitToldIt()
    {
        const string First = "'c.part-1', the temporary copy made for 'c', could not be removed: it is held";
        const string Later = "'d.part-1', the temporary copy made for 'd', could not be removed: it is held";
        var clock = new TimerClock();
        var (harness, temp, service, _, rendered) = await RepoAsync(clock);
        using var tree = temp;
        rendered.EndsWith = (launch, _) => launch switch
        {
            1 => new AgentRunResult(AgentRunStatus.Failed, Error: StoppedLeavingException.Told("the first failure", First)) { StopLeft = First },
            2 => new AgentRunResult(AgentRunStatus.Failed, Error: StoppedLeavingException.Told("the second failure", Later)) { StopLeft = Later },
            _ => new AgentRunResult(AgentRunStatus.Completed, FinalText: "added") { Served = [new AgentServedModel("claude-sonnet-5-6", 1)] },
        };

        var outcome = await ClockDrive.UntilEndedAsync(
            clock,
            service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Tier: "claudes", Name: "tried", Json: true), Token),
            SideTaskService.RetryFirstWait,
            mostSteps: 10,
            Token);

        Assert.Equal(3, rendered.Runs.Count);
        Assert.Equal((HarnessExit.Success, $"side-task 'tried' answered on claude-sonnet-5-6. Then, met beside it: {First}."), (outcome.ExitCode, outcome.Message));
        Assert.Equal($"{First}; and {Later}", (string?)JsonNode.Parse(Assert.Single(outcome.Data))!["left"]);
        Assert.Equal(
            [$"{SideTaskService.RunCommand}: waits for the turn of side-task 'tried': the turn ended Failed: the second failure. Then, met beside it: {Later}; tries again in 30s"],
            harness.StandardOutput.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    /// <summary>
    /// A one shot's document says what every try of its message did and used, however the turn ended - answered, interrupted
    /// as its agent failed again, or refused, its status then none: never the last try's alone, nor nothing though the tries
    /// worked and cost; and the files it names are those written, never one only read. Red where the turn ends with its last
    /// try's result (TriedAsync), where the interrupted ending is made anew, where a refusal's document holds nothing, and
    /// where the document names every file touched (SideTaskReports).
    /// </summary>
    /// <param name="ended">How the turn ended: its second try.</param>
    [Theory]
    [InlineData("answered")]
    [InlineData("interrupted")]
    [InlineData("refused")]
    public async Task AOneShotsDocument_SaysWhatEveryTryDidAndUsed_HoweverTheTurnEnded(string ended)
    {
        static AgentUsageReport Used(decimal cost) => new(new AgentUsage(10, 5, 0, 0, 0, 0), [new AgentModelUsage("glm-5.4", new AgentUsage(10, 5, 0, 0, 0, 0))], new AgentCost(Counted: cost));

        var clock = new TimerClock();
        var (_, temp, service, stored, _) = await RepoAsync(clock);
        using var tree = temp;
        var interrupts = new SideTaskInterrupts();
        stored.Script = (run, _, _) =>
        {
            if (stored.Runs.Count == 1)
            {
                return Task.FromResult(new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: "the first failure")
                {
                    Turns = 2,
                    ToolCalls = 3,
                    WebRequests = 1,
                    Files = ["a.cs", "only-read.cs"],
                    Written = ["a.cs"],
                    Usage = Used(0.25m),
                });
            }

            if (ended == "refused")
            {
                throw new HarnessException(HarnessExit.Refused, "the provider refused the key");
            }

            if (ended == "interrupted")
            {
                interrupts.Pressed();
            }

            return Task.FromResult(new AgentRunResult(
                ended == "answered" ? AgentRunStatus.Completed : AgentRunStatus.Failed,
                FinalText: ended == "answered" ? "the answer" : null,
                Model: run.Model,
                Error: ended == "answered" ? null : "the second failure")
            {
                Turns = 1,
                ToolCalls = 1,
                WebRequests = 1,
                Files = ["a.cs", "b.cs"],
                Written = ["b.cs"],
                Usage = Used(0.5m),
            });
        };

        var outcome = await ClockDrive.UntilEndedAsync(
            clock,
            service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "summed", Json: true) { Interrupts = interrupts }, Token),
            SideTaskService.RetryFirstWait,
            mostSteps: 10,
            Token);

        var document = JsonNode.Parse(Assert.Single(outcome.Data))!.AsObject();
        Assert.Equal(2, stored.Runs.Count);
        Assert.Equal(
            ended switch
            {
                "answered" => ("Completed", "the answer"),
                "interrupted" => ("Cancelled", null),
                _ => (null, (string?)null),
            },
            ((string?)document["status"], (string?)document["finalText"]));
        Assert.Equal(
            ended == "refused" ? (10, 0.25m, 2, 3, 1) : (20, 0.75m, 3, 4, 2),
            ((int)document["usage"]!["inputTokens"]!, (decimal)document["cost"]!, (int)document["turns"]!, (int)document["toolCalls"]!, (int)document["webRequests"]!));
        Assert.Equal(ended == "refused" ? ["a.cs"] : ["a.cs", "b.cs"], document["filesWritten"]!.AsArray().Select(file => (string)file!));
    }

    /// <summary>
    /// A one shot whose agent wrote a file the graph's sync could not see where it leads ends refused, 13, in the place's
    /// own refusal, the place carried on its answer - and its document and its record say what every try did and used, the
    /// raising one's launch among them, and what the try before it left; the record is ended. Red where the place passes the
    /// one shot (OneShotAsync), where a raising run tells no one what it came to (AgentRunner.RunAsync), and where the turn
    /// that raised is not recorded (TurnAsync).
    /// </summary>
    [Fact]
    public async Task AOneShotWhoseWriteMeetsAnUntoldPlace_EndsInThatPlacesRefusal_WithWhatItsTriesDidAndLeft()
    {
        const string Left = "'c.part-1', the temporary copy made for 'c', could not be removed: it is held";
        static AgentUsageReport Used(decimal cost) => new(new AgentUsage(10, 5, 0, 0, 0, 0), [new AgentModelUsage("glm-5.4", new AgentUsage(10, 5, 0, 0, 0, 0))], new AgentCost(Counted: cost));

        var clock = new TimerClock();
        var (harness, temp, service, stored, _) = await RepoAsync(clock);
        using var tree = temp;
        var place = new UntoldPathException(Path.Combine(temp.Path, "c.cs"), temp.Path, "is a directory this process may not look in");
        stored.Script = (run, _, _) =>
        {
            if (stored.Runs.Count == 1)
            {
                return Task.FromResult(new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: StoppedLeavingException.Told("the first failure", Left)) { StopLeft = Left, Turns = 2, ToolCalls = 3, Usage = Used(0.25m) });
            }

            // As the API clients' loop does: what the launch did is told before its raise goes on.
            run.Raised!(new AgentRunResult(AgentRunStatus.Failed) { Turns = 1, ToolCalls = 1, Files = ["c.cs", "only-read.cs"], Written = ["c.cs"], Usage = Used(0.5m) });
            throw place;
        };

        var outcome = await ClockDrive.UntilEndedAsync(
            clock,
            service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "untold", Json: true), Token),
            SideTaskService.RetryFirstWait,
            mostSteps: 10,
            Token);

        Assert.Equal((HarnessExit.Refused, KnownCauses.Refusal(place).Message, place), (outcome.ExitCode, outcome.Message, outcome.Untold));

        var document = JsonNode.Parse(Assert.Single(outcome.Data))!.AsObject();
        Assert.Equal((outcome.Message, "untold", Left, null), ((string?)document["summary"], (string?)document["task"], (string?)document["left"], (string?)document["status"]));
        Assert.Equal(
            ("glm-5.4", 20, 0.75m, 3, 4),
            ((string?)document["model"], (int)document["usage"]!["inputTokens"]!, (decimal)document["cost"]!, (int)document["turns"]!, (int)document["toolCalls"]!));
        Assert.Equal(["c.cs"], document["filesWritten"]!.AsArray().Select(file => (string)file!));

        var record = RecordOf(harness, temp, LayoutOf(temp, "untold").Directory)!;
        Assert.Equal((SideTaskStatus.Ended, 2, 0.75m), (record.Status, record.Turns.Count, record.InAll?.Cost?.Usd));
    }

    /// <summary>
    /// A chat's turn that meets a place the walk could not see past is refused in that place's own refusal, its launch's use
    /// recorded, and the chat stays open for the next message. Red where the place ends the chat (ChatTurnAsync).
    /// </summary>
    [Fact]
    public async Task AChatsTurnThatMeetsAnUntoldPlace_IsRefusedNamingIt_AndTheChatStaysOpen()
    {
        var (harness, temp, service, stored, _) = await RepoAsync();
        using var tree = temp;
        var place = new UntoldPathException(Path.Combine(temp.Path, "c.cs"), temp.Path, "is a directory this process may not look in");
        stored.Script = async (run, events, _) =>
        {
            if (stored.Runs.Count > 1)
            {
                return await StoredClient.Answered(run, events, "the answer");
            }

            await StoredClient.SpeakAsync(run, events, "writing");
            run.Raised!(new AgentRunResult(AgentRunStatus.Failed) { Turns = 1, Usage = new AgentUsageReport(new AgentUsage(10, 5, 0, 0, 0, 0), [new AgentModelUsage("glm-5.4", new AgentUsage(10, 5, 0, 0, 0, 0))]) });
            throw place;
        };
        var typed = new Typed(["first", "second"], until: "the answer");

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: "glm-5.4", Name: "untold-chat", Chat: typed.Chat()), Token);

        Assert.Equal((HarnessExit.Success, "side-task 'untold-chat' ended, 2 turn(s) in all"), (outcome.ExitCode, outcome.Message));
        Assert.Equal(["writing", $"the turn was refused: {KnownCauses.Refusal(place).Message}", "the answer"], typed.Said);

        var record = RecordOf(harness, temp, LayoutOf(temp, "untold-chat").Directory)!;
        Assert.Equal((SideTaskStatus.Ended, new AgentUsage(20, 10, 0, 0, 0, 0)), (record.Status, record.InAll?.Total));
        Assert.Equal([AgentRunStatus.Failed, AgentRunStatus.Completed], record.Turns.Select(turn => turn.Status));
    }

    /// <summary>
    /// A side-task whose own graph meets a place it cannot see past as it is opened is refused in that place's own refusal,
    /// in its document's own shape with its records named, and its record is ended, no work of it begun. Red where the place
    /// passes the side-task (SideTaskService.WorkAsync), and where a side-task refused before its work leaves its record open.
    /// </summary>
    [Fact]
    public async Task ASideTaskWhoseGraphMeetsAnUntoldPlace_EndsInThatPlacesRefusal_ItsRecordEnded()
    {
        var place = new UntoldPathException(Path.Combine(Path.GetTempPath(), "c.cs"), Path.GetTempPath(), "is a directory this process may not look in");
        var (harness, temp, service, stored, _) = await RepoAsync(graphs: _ => new UnopenableGraph(place));
        using var tree = temp;

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "untold-graph", Json: true), Token);

        var directory = LayoutOf(temp, "untold-graph").Directory;
        Assert.Equal((HarnessExit.Refused, KnownCauses.Refusal(place).Message, place), (outcome.ExitCode, outcome.Message, outcome.Untold));
        Assert.Empty(stored.Runs);

        var document = JsonNode.Parse(Assert.Single(outcome.Data))!.AsObject();
        Assert.Equal((outcome.Message, "untold-graph", directory), ((string?)document["summary"], (string?)document["task"], (string?)document["records"]));
        Assert.Equal(SideTaskStatus.Ended, RecordOf(harness, temp, directory)!.Status);
    }

    /// <summary>
    /// A side-task whose own graph meets, as it is opened, a refusal that carries a place it cannot see past - a full disk
    /// with a place beside it - is refused (13) in what the two say together, the place carried, its records named and its
    /// record ended: never taken for a failure the side-task goes on without its graph for. Red where the graph's opening
    /// takes a refusal by its type (SideTaskService.WorkAsync).
    /// </summary>
    [Fact]
    public async Task ASideTaskWhoseGraphMeetsARefusalCarryingAPlace_EndsRefused_NeverWithoutItsGraph()
    {
        var place = new UntoldPathException(Path.Combine(Path.GetTempPath(), "c.cs"), Path.GetTempPath(), "is a directory this process may not look in");
        var carried = KnownCauses.BesideFailure(new IOException("There is not enough space on the disk."), place);
        var (harness, temp, service, stored, _) = await RepoAsync(graphs: _ => new UnopenableGraph(carried));
        using var tree = temp;

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "carried-graph"), Token);

        var directory = LayoutOf(temp, "carried-graph").Directory;
        Assert.Equal((HarnessExit.Refused, carried.Message, place), (outcome.ExitCode, outcome.Message, outcome.Untold));
        Assert.Equal([$"Records: {directory}"], outcome.Details ?? []);
        Assert.Empty(stored.Runs);
        Assert.Equal(SideTaskStatus.Ended, RecordOf(harness, temp, directory)!.Status);
    }

    /// <summary>
    /// A one shot whose launch is refused once the walk moved past one that left something says it after the refusal, and
    /// in its document. Red where the refusal's answer is its own words alone (OneShotAsync's catch).
    /// </summary>
    [Fact]
    public async Task AOneShotRefusedPastALaunchThatLeftSomething_SaysWhatItLeftAfterTheRefusal()
    {
        const string Left = "'c.part-1', the temporary copy made for 'c', could not be removed: it is held";
        var (_, temp, service, _, rendered) = await RepoAsync();
        using var tree = temp;
        rendered.EndsWith = (launch, _) => launch == 1
            ? new AgentRunResult(AgentRunStatus.Failed, Error: StoppedLeavingException.Told("the API failed", Left)) { StopLeft = Left }
            : null;
        rendered.BeforeAnswering = _ => throw new HarnessException(HarnessExit.Refused, "the provider refused the key");

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Tier: "claudes", Name: "refused-left", Json: true), Token);

        var document = JsonNode.Parse(Assert.Single(outcome.Data))!.AsObject();
        Assert.Equal((HarnessExit.Refused, $"the provider refused the key. Then, met beside it: {Left}."), (outcome.ExitCode, outcome.Message));
        Assert.Equal((outcome.Message, Left, null), ((string?)document["summary"], (string?)document["left"], (string?)document["status"]));
    }

    /// <summary>
    /// What a one shot's launch that answered says its end left, in its stream, is told with the answer: no chat is there to
    /// be told the line, and its ending says no error to say it after. Red where the front keeps nothing of a notice that
    /// says what was left (<see cref="Notice.SaysLeft"/>).
    /// </summary>
    [Fact]
    public async Task AOneShotWhoseLaunchsEndLeftSomething_TellsItWithTheAnswer()
    {
        const string Left = "the launch's end stopped the calls of the engine's tool server still running, and 'c.part-1', the temporary copy made for 'c', could not be removed: it is held";
        var (_, temp, service, _, rendered) = await RepoAsync();
        using var tree = temp;
        rendered.SaysAsLeft = Left;

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "claude-sonnet-5-6", Name: "end-left"), Token);

        // Its words first: what else its way out met, which its code alone would not say, is then what a red shows.
        Assert.Equal($"side-task 'end-left' answered on claude-sonnet-5-6. Then, met beside it: {Left}.", outcome.Message);
        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(["the launch's last word"], outcome.Data);
    }

    /// <summary>
    /// A side-task that worked ends as it worked where another program - a scanner, an indexer - holds its owner file for a
    /// moment as it leaves: the owner is read, and removed, once that program lets go. Red where either is tried once: the
    /// answer then ends 16 over a file nobody kept.
    /// </summary>
    /// <param name="act">What the hold refuses.</param>
    [Theory]
    [InlineData("read")]
    [InlineData("removal")]
    public async Task AnOwnerFileHeldForAMomentAsASideTaskLeaves_IsNoFailureOfIt(string act)
    {
        var files = new PhysicalFileSystem(FilePermissionsFactory.Create());
        var read = new HeldOwner(files);
        var removed = new HeldRemovals(files, path => path.EndsWith(SideTaskLayout.OwnerSuffix, StringComparison.Ordinal));
        var (_, temp, service, _, rendered) = await RepoAsync(owners: act == "read" ? read : removed);
        using var tree = temp;
        rendered.EndsWith = (_, _) =>
        {
            read.Refusals = 2;
            return null;
        };

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "claude-sonnet-5-6", Name: "held"), Token);

        Assert.Equal((HarnessExit.Success, "side-task 'held' answered on claude-sonnet-5-6"), (outcome.ExitCode, outcome.Message));
        Assert.Equal(act == "read" ? (0, 0) : (2, 1), (read.Refusals, removed.Met.Count));
        Assert.False(File.Exists(LayoutOf(temp, "held").OwnerFile));
    }

    /// <summary>
    /// The person leaving a chat whose next launch waits its turn at the gate - the limit its launch met not lifted yet -
    /// ends it there: the launch is never begun, so nothing more is spent after the person left, and the chat ends at once.
    /// The wait is said as it begins, so the chat is never silent while it waits.
    /// </summary>
    [Fact]
    public async Task ThePersonLeavingWhileALaunchWaitsAtTheGate_BeginsNoLaunch()
    {
        // The wait is said from the time the limit lifts at and the gate's own clock, neither moving while the run goes on,
        // so a busy machine says the same wait; the person's leaving ends it.
        var wall = new FrozenWall();
        var gates = new ClientGates(new ManualClock(), (_, token) => Task.Delay(Timeout.InfiniteTimeSpan, token));
        var (_, temp, service, _, rendered) = await RepoAsync(gates: gates, runnerClock: wall);
        using var tree = temp;
        rendered.EndsWith = (launch, turn) => launch == 1 && turn == 1
            ? new AgentRunResult(AgentRunStatus.RateLimited, Model: "claude-sonnet-5-6", Error: "limit") { Limit = new AgentAccountLimit(false, wall.GetUtcNow().AddSeconds(25), null, "claude-sonnet-5-6") }
            : null;
        var interrupts = new SideTaskInterrupts();
        var lines = new Queue<string>(["first"]);
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var said = new List<string>();
        var chat = new SideTaskChat(
            async token =>
            {
                if (lines.TryDequeue(out var line))
                {
                    return line;
                }

                // The next launch waits at the gate: the person presses Ctrl+C twice.
                await waiting.Task.WaitAsync(TestBound.Hang, token);
                interrupts.Pressed();
                interrupts.Pressed();
                await Task.Delay(Timeout.Infinite, token);
                return null;
            },
            line =>
            {
                lock (said)
                {
                    said.Add(line);
                }

                if (line.StartsWith("the run waits for ", StringComparison.Ordinal))
                {
                    waiting.TrySetResult();
                }
            });

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: "claude-sonnet-5-6", Name: "gate", Chat: chat) { Interrupts = interrupts }, Token);

        Assert.Equal((HarnessExit.Success, "side-task 'gate' ended, 0 turn(s) in all"), (outcome.ExitCode, outcome.Message));
        Assert.Single(rendered.Runs);
        Assert.Equal(
            [
                "the agent's launch ended RateLimited: limit; the next message begins a new launch, going on from the conversation so far",
                $"the run waits for {ClientGate.CoolDown}: waiting 25 s",
            ],
            said);
    }

    /// <summary>
    /// A chat's first interrupt while its next launch waits its turn at the gate cuts nothing - no turn of the agent's is
    /// under way - and says so: the launch is begun once the wait passes, never handed the interrupt the person spent
    /// there, so the line it carries is answered rather than dropped as it begins.
    /// </summary>
    [Fact]
    public async Task AChatsFirstInterruptWhileItsLaunchWaitsAtTheGate_CutsNothing_AndTheLaunchBeginsAfterTheWait()
    {
        // The wait is said from the time the limit lifts at and the gate's own clock, neither moving while the run goes on,
        // so a busy machine says the same wait; it passes once the person's interrupt is in, the gate's clock moved past it.
        var wall = new FrozenWall();
        var pressed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var lane = new ManualClock();
        var gates = new ClientGates(
            lane,
            async (wait, token) =>
            {
                await pressed.Task.WaitAsync(TestBound.Hang, token);
                lane.Advance(wait);
            });
        var (harness, temp, service, _, rendered) = await RepoAsync(gates: gates, runnerClock: wall);
        using var tree = temp;
        rendered.EndsWith = (launch, turn) => launch == 1 && turn == 1
            ? new AgentRunResult(AgentRunStatus.RateLimited, Model: "claude-sonnet-5-6", Error: "limit") { Limit = new AgentAccountLimit(false, wall.GetUtcNow().AddSeconds(2), null, "claude-sonnet-5-6") }
            : null;
        var terminal = new SideTaskTerminal(harness.Output, chat: true);
        var lines = new Queue<string>(["first"]);
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var said = new List<string>();
        var chat = new SideTaskChat(
            async token =>
            {
                if (lines.TryDequeue(out var line))
                {
                    return line;
                }

                // The next launch waits at the gate: the person presses Ctrl+C once, and leaves once the line is answered.
                await waiting.Task.WaitAsync(TestBound.Hang, token);
                terminal.Interrupted();
                pressed.TrySetResult();
                await answered.Task.WaitAsync(TestBound.Hang, token);
                return null;
            },
            line =>
            {
                lock (said)
                {
                    said.Add(line);
                }

                (line.StartsWith("the run waits for ", StringComparison.Ordinal) ? waiting : line == "about: first" ? answered : null)?.TrySetResult();
            });

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: "claude-sonnet-5-6", Name: "gate-press", Chat: chat) { Interrupts = terminal.Interrupts }, Token);

        Assert.Equal((HarnessExit.Success, "side-task 'gate-press' ended, 1 turn(s) in all"), (outcome.ExitCode, outcome.Message));
        Assert.Equal(["first", "first"], rendered.Runs.Select(run => run.UserPrompt));
        Assert.Equal(
            [
                "the agent's launch ended RateLimited: limit; the next message begins a new launch, going on from the conversation so far",
                $"the run waits for {ClientGate.CoolDown}: waiting 2 s",
                "about: first",
            ],
            said);
        Assert.Equal(
            [$"{SideTaskService.RunCommand}: WARN - {SideTaskTerminal.ChatIdle}"],
            harness.StandardError.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    /// <summary>
    /// A one shot's interrupt while its launch waits its turn at the gate - a cool-down within the longest wait - stops it
    /// there: no launch is begun, nothing is spent, and it ends interrupted with its records named.
    /// </summary>
    [Fact]
    public async Task AOneShotsInterruptWhileItsLaunchWaitsAtTheGate_BeginsNoLaunch()
    {
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // Its cool-down is counted by a clock that stands still, so it holds however late the launch comes to it.
        var gates = new ClientGates(
            new ManualClock(DateTimeOffset.UtcNow),
            (_, token) =>
            {
                waiting.TrySetResult();
                return Task.Delay(Timeout.InfiniteTimeSpan, token);
            });
        var (harness, temp, service, _, rendered) = await RepoAsync(gates: gates);
        using var tree = temp;

        // The lane is held by a cool-down a 429 set, for the launch to wait out.
        gates.LaneOf("anthropic", "claude-code", null, null).RateLimited(TimeSpan.FromSeconds(25));
        var interrupts = new SideTaskInterrupts();
        _ = waiting.Task.ContinueWith(_ => interrupts.Pressed(), TaskScheduler.Default);

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "slow", Model: "claude-sonnet-5-6", Name: "gate-once") { Interrupts = interrupts }, Token).WaitAsync(TestBound.Hang, Token);

        var directory = LayoutOf(temp, "gate-once").Directory;
        Assert.Equal(
            (HarnessExit.Cancelled, $"side-task 'gate-once' ended Cancelled: {AgentRunner.CutBeforeItBegan}"),
            (outcome.ExitCode, outcome.Message));
        Assert.Equal([$"Records: {directory}"], outcome.Details);
        Assert.Empty(rendered.Runs);
        Assert.Equal([(AgentRunStatus?)AgentRunStatus.Cancelled], RecordOf(harness, temp, directory)!.Turns.Select(turn => turn.Status));
        Assert.Empty(new AgentKeySpend(harness.FileSystem, harness.OrchestrationStore, TimeProvider.System).Spent(new DssHarness.Core.Repository.HarnessLayout(temp.Path, temp.Path)));
    }

    /// <summary>
    /// A one shot interrupted as its launch fails is never tried again: the retry's wait ends at the interrupt, no launch
    /// is begun after it, and it ends interrupted - never waiting out the retry's backoff first.
    /// </summary>
    [Fact]
    public async Task AOneShotInterruptedAsItsLaunchFails_IsNeverTriedAgain()
    {
        var (_, temp, service, _, rendered) = await RepoAsync();
        using var tree = temp;
        var interrupts = new SideTaskInterrupts();
        rendered.EndsWith = (_, _) =>
        {
            interrupts.Pressed();
            return new AgentRunResult(AgentRunStatus.Failed, Model: "claude-sonnet-5-6", Error: "the API failed");
        };

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "slow", Model: "claude-sonnet-5-6", Name: "fail-once") { Interrupts = interrupts }, Token).WaitAsync(TestBound.Hang, Token);

        Assert.Equal(
            (HarnessExit.Cancelled, $"side-task 'fail-once' ended Cancelled: {AgentRunner.CutBeforeItBegan}"),
            (outcome.ExitCode, outcome.Message));
        Assert.Single(rendered.Runs);
    }

    /// <summary>
    /// A one shot interrupted as its launch fails, the launch's end having left something, ends interrupted saying what was
    /// left after its own words: no wait is told for a turn never tried again, so the ending is the one place it is said.
    /// </summary>
    [Fact]
    public async Task AOneShotInterruptedAsItsLaunchFails_SaysWhatItsStopLeft()
    {
        const string Left = "'c.part-1', the temporary copy made for 'c', could not be removed: it is held";
        var (harness, temp, service, _, rendered) = await RepoAsync();
        using var tree = temp;
        var interrupts = new SideTaskInterrupts();
        rendered.EndsWith = (_, _) =>
        {
            interrupts.Pressed();
            return new AgentRunResult(AgentRunStatus.Failed, Model: "claude-sonnet-5-6", Error: StoppedLeavingException.Told("the API failed", Left)) { StopLeft = Left };
        };

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "slow", Model: "claude-sonnet-5-6", Name: "fail-left") { Interrupts = interrupts }, Token).WaitAsync(TestBound.Hang, Token);

        Assert.Equal(
            (HarnessExit.Cancelled, $"side-task 'fail-left' ended Cancelled: {AgentRunner.CutBeforeItBegan}. Then, met beside it: {Left}."),
            (outcome.ExitCode, outcome.Message));
        Assert.Single(rendered.Runs);
        Assert.DoesNotContain(Left, harness.StandardOutput.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A chat's turn interrupted as its agent fails, the launch's end having left something, is said interrupted, and what
    /// was left in the chat's last words: never dropped with the failure the interrupt takes the place of.
    /// </summary>
    [Fact]
    public async Task AChatsTurnInterruptedAsItFails_SaysWhatItsStopLeft_AsTheChatEnds()
    {
        const string Left = "'c.part-1', the temporary copy made for 'c', could not be removed: it is held";
        var (_, temp, service, stored, _) = await RepoAsync();
        using var tree = temp;
        var interrupts = new SideTaskInterrupts();
        var typed = new Typed(["slow one"]);
        stored.Script = (run, _, _) =>
        {
            interrupts.Pressed();
            return Task.FromResult(new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: StoppedLeavingException.Told("the API failed", Left)) { StopLeft = Left });
        };

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: "glm-5.4", Name: "chat-fail-left", Chat: typed.Chat()) { Interrupts = interrupts }, Token).WaitAsync(TestBound.Hang, Token);

        Assert.Equal([$"the turn was interrupted; {Working.KeptWhole} - ask again, or /exit to leave"], typed.Said);
        Assert.Equal(
            (HarnessExit.Success, $"side-task 'chat-fail-left' ended, 1 turn(s) in all. Then, met beside it: {Left}."),
            (outcome.ExitCode, outcome.Message));
    }

    /// <summary>
    /// What a failed try's stop left is told by the line of the wait before the next try: an interrupt that ends the wait,
    /// or the command's stop, ends the turn never saying it again - the interrupted ending, and the failure that stands, in
    /// their own words alone - its document, whose reader is told no line of a wait, holding it as what was left.
    /// </summary>
    /// <param name="pressed">Whether the person's interrupt ends the wait, and not the command's stop.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatAFailedTryLeft_ToldByItsWait_IsNeverSaidAgainByTheTurnsEnding(bool pressed)
    {
        const string Left = "'c.part-1', the temporary copy made for 'c', could not be removed: it is held";
        var clock = new TimerClock();
        var (harness, temp, service, stored, _) = await RepoAsync(clock);
        using var tree = temp;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var interrupts = new SideTaskInterrupts();
        stored.Script = (run, _, _) => Task.FromResult(new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: StoppedLeavingException.Told("the API failed", Left)) { StopLeft = Left });

        var run = service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "wait-left", Json: true) { Interrupts = interrupts }, stop.Token);
        await clock.WaitingAsync().WaitAsync(ClockDrive.Within, Token);

        if (pressed)
        {
            interrupts.Pressed();
        }
        else
        {
            await stop.CancelAsync();
        }

        var outcome = await run.WaitAsync(ClockDrive.Within, Token);

        Assert.Equal(
            pressed
                ? (HarnessExit.Cancelled, $"side-task 'wait-left' ended Cancelled: {AgentRunner.CutBeforeItBegan}")
                : (HarnessExit.CommandFailed, "side-task 'wait-left' ended Failed: the API failed."),
            (outcome.ExitCode, outcome.Message));
        var document = JsonNode.Parse(Assert.Single(outcome.Data))!.AsObject();
        Assert.Equal((outcome.Message, Left), ((string?)document["summary"], (string?)document["left"]));
        Assert.Single(stored.Runs);
        Assert.Equal(
            [$"{SideTaskService.RunCommand}: waits for the turn of side-task 'wait-left': the turn ended Failed: the API failed. Then, met beside it: {Left}; tries again in 30s"],
            harness.StandardOutput.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    /// <summary>
    /// A line of a wait speaks for the try before it alone: what a later try's stop left, the person interrupting as that
    /// try fails, is said by the turn's ending, though an earlier try's was told by its wait.
    /// </summary>
    [Fact]
    public async Task WhatALaterTryLeft_InterruptedAsItFails_IsSaidByTheTurnsEnding_ThoughAnEarlierWaitTold()
    {
        const string First = "'c.part-1', the temporary copy made for 'c', could not be removed: it is held";
        const string Later = "'d.part-1', the temporary copy made for 'd', could not be removed: it is held";
        var clock = new TimerClock();
        var (harness, temp, service, stored, _) = await RepoAsync(clock);
        using var tree = temp;
        var interrupts = new SideTaskInterrupts();
        stored.Script = (run, _, _) =>
        {
            var left = stored.Runs.Count == 1 ? First : Later;

            if (left == Later)
            {
                interrupts.Pressed();
            }

            return Task.FromResult(new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: StoppedLeavingException.Told(left == First ? "the first failure" : "the second failure", left)) { StopLeft = left });
        };

        var outcome = await ClockDrive.UntilEndedAsync(
            clock,
            service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "later-left") { Interrupts = interrupts }, Token),
            SideTaskService.RetryFirstWait,
            mostSteps: 10,
            Token);

        Assert.Equal(
            (HarnessExit.Cancelled, $"side-task 'later-left' ended Cancelled: {AgentRunner.CutBeforeItBegan}. Then, met beside it: {Later}."),
            (outcome.ExitCode, outcome.Message));
        Assert.Equal(2, stored.Runs.Count);
        Assert.Equal(
            [$"{SideTaskService.RunCommand}: waits for the turn of side-task 'later-left': the turn ended Failed: the first failure. Then, met beside it: {First}; tries again in 30s"],
            harness.StandardOutput.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    /// <summary>
    /// A one shot the command's stop ends as its launch's work left something it made and could not take away - a leg
    /// tool's copy - ends cancelled saying what the stop left after the stop's words, its turn recorded as the stop ended
    /// it, with what its launch had used: never "the command was stopped" alone, nor a launch that cost nothing.
    /// </summary>
    [Fact]
    public async Task AOneShotStoppedHavingLeftSomething_EndsCancelled_SayingWhatItLeft()
    {
        const string Left = "'c.part-1', the temporary copy made for 'c', could not be removed: it is held";
        var (harness, temp, service, _, rendered) = await RepoAsync();
        using var tree = temp;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        rendered.BeforeAnswering = async _ =>
        {
            await stop.CancelAsync();
            Assert.Single(rendered.Runs).Raised!(new AgentRunResult(AgentRunStatus.Failed) { Turns = 1, Usage = new AgentUsageReport(new AgentUsage(7, 3, 0, 0, 0, 0), []) });
            throw new StoppedLeavingException(Left, stop.Token);
        };

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "slow", Model: "claude-sonnet-5-6", Name: "stop-left"), stop.Token).WaitAsync(TestBound.Hang, Token);

        Assert.Equal(
            (HarnessExit.Cancelled, $"side-task 'stop-left' ended Cancelled: the command was stopped. Then, met beside it: {Left}."),
            (outcome.ExitCode, outcome.Message));
        var record = RecordOf(harness, temp, LayoutOf(temp, "stop-left").Directory)!;
        Assert.Equal([(AgentRunStatus?)AgentRunStatus.Cancelled], record.Turns.Select(turn => turn.Status));
        Assert.Equal(new AgentUsage(7, 3, 0, 0, 0, 0), record.InAll?.Total);
    }

    /// <summary>
    /// A one shot the command's stop ends as its run's result cannot be written - a full disk - is read as the stop it began
    /// as, never by the type the two were raised together as: it ends cancelled (130), the disk's failure said after the
    /// stop's words in its own, its records named, its record ended with its turn cancelled and what the run used before it
    /// raised. Red where a side-task's stop catch reads the raised type (TurnAsync, KnownCauses.Stopped) - the stop then
    /// passing every catch, its record left open and its records unnamed - or where the failure met beside the stop is
    /// dropped (KnownCauses.StopWords).
    /// </summary>
    [Fact]
    public async Task AOneShotStoppedAsItsResultCannotBeWritten_EndsCancelled_SayingTheFailureBesideTheStop()
    {
        const string Full = "There is not enough space on the disk.";
        var results = new ResultsUnwritten { Failure = new IOException(Full) };
        var (harness, temp, service, _, rendered) = await RepoAsync(runnerFiles: results);
        using var tree = temp;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        rendered.BeforeAnswering = async _ =>
        {
            await stop.CancelAsync();
            Assert.Single(rendered.Runs).Raised!(new AgentRunResult(AgentRunStatus.Failed) { Turns = 1, Usage = new AgentUsageReport(new AgentUsage(7, 3, 0, 0, 0, 0), []) });
            throw new OperationCanceledException(stop.Token);
        };

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "slow", Model: "claude-sonnet-5-6", Name: "stop-unwritten"), stop.Token).WaitAsync(TestBound.Hang, Token);

        var directory = LayoutOf(temp, "stop-unwritten").Directory;
        Assert.Equal(
            (HarnessExit.Cancelled, $"side-task 'stop-unwritten' ended Cancelled: the command was stopped. Then, met beside it: {Full}"),
            (outcome.ExitCode, outcome.Message));
        Assert.Equal([$"Records: {directory}"], outcome.Details ?? []);
        var record = RecordOf(harness, temp, directory)!;
        Assert.Equal(SideTaskStatus.Ended, record.Status);
        Assert.Equal([(AgentRunStatus?)AgentRunStatus.Cancelled], record.Turns.Select(turn => turn.Status));
        Assert.Equal(new AgentUsage(7, 3, 0, 0, 0, 0), record.InAll?.Total);
    }

    /// <summary>
    /// A launch held open that ended by itself is ended once, however the chat leaves after it: where going on from it raises
    /// - the chat's own line failing as it says how the launch ended - the chat's end asks it no second time, so what it used
    /// is counted once in the side-task's record and how it ended is said once, and what was raised goes on. Red where the
    /// chat's end ends a launch already ended again (Working.EndAsync, Launch.Ending).
    /// </summary>
    [Fact]
    public async Task ALaunchEndedAsTheChatGoesOn_IsNeverEndedAgain_WhenGoingOnRaises()
    {
        const string Ended = "the agent's launch ended Failed: the API failed; the next message begins a new launch, going on from the conversation so far";
        var (harness, temp, service, _, rendered) = await RepoAsync();
        using var tree = temp;
        rendered.EndsWith = (launch, _) => launch == 1
            ? new AgentRunResult(AgentRunStatus.Failed, Error: "the API failed") { Usage = new AgentUsageReport(new AgentUsage(7, 3, 0, 0, 0, 0), []) }
            : null;
        var said = new List<string>();
        var broke = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var lines = new Queue<string>(["first"]);
        var chat = new SideTaskChat(
            async token =>
            {
                if (lines.TryDequeue(out var line))
                {
                    return line;
                }

                await broke.Task.WaitAsync(TestBound.Hang, token);
                return null;
            },
            line =>
            {
                lock (said)
                {
                    said.Add(line);
                }

                if (broke.TrySetResult())
                {
                    throw new InvalidOperationException("the chat's front end broke");
                }
            });

        var raised = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.RunAsync(new SideTaskCall(temp.Path, Model: "claude-sonnet-5-6", Name: "ended-once", Chat: chat), Token));

        Assert.Equal("the chat's front end broke", raised.Message);
        Assert.Equal([Ended], said);
        var record = RecordOf(harness, temp, LayoutOf(temp, "ended-once").Directory)!;
        Assert.Equal((SideTaskStatus.Ended, new AgentUsage(7, 3, 0, 0, 0, 0)), (record.Status, record.InAll?.Total));
    }

    /// <summary>
    /// <c>/model</c> typed while the open launch works - a line typed ahead of it - gives the launch way as the person
    /// leaving does: the turn under way ends at its result and is recorded on the model that served it, and the line it
    /// never took goes on to a new launch on the model the person chose, from the conversation so far - never dropped,
    /// never read twice.
    /// </summary>
    [Fact]
    public async Task AModelChosenWhileALaunchWorks_CarriesTheLinesItNeverTookToTheNewLaunch()
    {
        var (harness, temp, service, _, rendered) = await RepoAsync();
        using var tree = temp;

        // The first launch's turn runs until its messages end, as the person's /model ends them.
        rendered.WhileTurning = (run, _) => run.Model == "claude-sonnet-5-6" ? run.Messages.Ended.WaitAsync(TestBound.Hang) : Task.CompletedTask;
        var lines = new Queue<string>(["A", "B", "/model claude-opus-5-6"]);
        var heard = new Dictionary<string, TaskCompletionSource>
        {
            ["about: A"] = new(TaskCreationOptions.RunContinuationsAsynchronously),
            ["about: B"] = new(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        var said = new List<string>();
        var chat = new SideTaskChat(
            async token =>
            {
                // The first turn under way, the person types a line ahead of it and chooses another model; once the line
                // is answered, the person leaves.
                if (lines.Count < 3)
                {
                    await heard[lines.Count == 0 ? "about: B" : "about: A"].Task.WaitAsync(TestBound.Hang, token);
                }

                return lines.TryDequeue(out var line) ? line : null;
            },
            line =>
            {
                lock (said)
                {
                    said.Add(line);
                }

                heard.GetValueOrDefault(line)?.TrySetResult();
            });

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: "claude-sonnet-5-6", Name: "chosen", Chat: chat), Token);

        Assert.Equal((HarnessExit.Success, "side-task 'chosen' ended, 2 turn(s) in all"), (outcome.ExitCode, outcome.Message));
        Assert.Equal([("claude-sonnet-5-6", "A"), ("claude-opus-5-6", "B")], rendered.Runs.Select(run => (run.Model, run.UserPrompt)));
        Assert.Equal(Carried(1, "A", ["iteration 1 of 1:", "about: A"]), rendered.Runs[1].Continuation!.Text!.ReplaceLineEndings("\n"));
        Assert.Equal(
            ["about: A", "the next message goes to claude-opus-5-6 through claude-code, at its own default effort", "about: B"],
            said);

        var directory = LayoutOf(temp, "chosen").Directory;
        Assert.Equal(
            [("claude-sonnet-5-6", (AgentRunStatus?)AgentRunStatus.Completed), ("claude-opus-5-6", AgentRunStatus.Completed)],
            RecordOf(harness, temp, directory)!.Turns.Select(turn => (turn.Model, turn.Status)));

        var transcript = await File.ReadAllLinesAsync(Path.Combine(directory, "transcript.md"), Token);
        Assert.Equal(["    A", "    B"], transcript.Where((line, at) => at > 0 && transcript[at - 1] == "person:"));
    }

    /// <summary>
    /// A chat a move brought to an entry that cannot be started is handed the entry after it, as a step's walk passes one
    /// over - here a model an API client reaches, which answers the line - and goes on there: its next message is never
    /// sent to the entry that cannot start again.
    /// </summary>
    [Fact]
    public async Task AChatMovedToAnEntryThatCannotStart_GoesOnToTheEntryAfterIt()
    {
        var (_, temp, service, stored, rendered) = await RepoAsync();
        using var tree = temp;
        rendered.FailsOnTurn = 1;
        rendered.NotStartedOn = "claude-opus-5-6";
        var lines = new Queue<string>(["first", "second"]);
        var answered = 0;
        var said = new List<string>();
        var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var once = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var chat = new SideTaskChat(
            async token =>
            {
                if (lines.TryDequeue(out var line))
                {
                    if (line == "second")
                    {
                        await once.Task.WaitAsync(TestBound.Hang, token);
                    }

                    return line;
                }

                await both.Task.WaitAsync(TestBound.Hang, token);
                return null;
            },
            line =>
            {
                lock (said)
                {
                    said.Add(line);
                }

                if (line == "the answer" && Interlocked.Increment(ref answered) is var count)
                {
                    (count == 1 ? once : both).TrySetResult();
                }
            });

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Tier: "trio", Name: "past", Chat: chat), Token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(["claude-sonnet-5-6", "claude-opus-5-6"], rendered.Runs.Select(run => run.Model));
        Assert.Equal(["first", "second"], stored.Runs.Select(run => run.UserPrompt));
        Assert.Equal(
            [
                "claude-sonnet-5-6 -> claude-opus-5-6 (failed, with no retries)",
                "the agent's launch ended Failed: the API failed; the next message begins a new launch, going on from the conversation so far",
                "claude-sonnet-5-6 -> glm-5.4 (failed, with no retries)",
                "the agent's launch ended NotStarted: client 'claude-code' was not started: the model has no maxOutputTokens; the next message begins a new launch, going on from the conversation so far",
                "the answer",
                "the answer",
            ],
            said);
    }

    /// <summary>
    /// A launch gone while idle between turns - nothing written to it waiting, the turn before it answered - ended at no
    /// turn's end: the answered turn keeps its own ending, never the launch's failure.
    /// </summary>
    [Fact]
    public async Task ALaunchGoneWhileIdle_LeavesTheTurnItAnsweredAsItEnded()
    {
        var (harness, temp, service, _, rendered) = await RepoAsync();
        using var tree = temp;
        rendered.GoneAfter = (launch, turn) => launch == 1 && turn == 1;
        const string gone = "the agent's launch ended Failed: the program is gone; the next message begins a new launch, going on from the conversation so far";
        var lines = new Queue<string>(["first", "second"]);
        var told = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var heard = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var said = new List<string>();
        var chat = new SideTaskChat(
            async token =>
            {
                if (lines.TryDequeue(out var line))
                {
                    if (line == "second")
                    {
                        await told.Task.WaitAsync(TestBound.Hang, token);
                    }

                    return line;
                }

                await heard.Task.WaitAsync(TestBound.Hang, token);
                return null;
            },
            line =>
            {
                lock (said)
                {
                    said.Add(line);
                }

                (line == gone ? told : line == "about: second" ? heard : null)?.TrySetResult();
            });

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: "claude-sonnet-5-6", Name: "idle", Chat: chat), Token);

        Assert.Equal((HarnessExit.Success, "side-task 'idle' ended, 2 turn(s) in all"), (outcome.ExitCode, outcome.Message));
        Assert.Equal(["about: first", gone, "about: second"], said);
        Assert.Equal(
            [(AgentRunStatus?)null, AgentRunStatus.Completed],
            RecordOf(harness, temp, LayoutOf(temp, "idle").Directory)!.Turns.Select(turn => turn.Status));
    }

    /// <summary>
    /// A one shot's interrupt cuts its launch's turn, never kills the launch: the side-task ends at the cut turn's result,
    /// interrupted (130), with what it used and cost its own and what its key spent recorded for the balancing of keys.
    /// </summary>
    [Fact]
    public async Task AOneShotsInterrupt_CutsItsLaunchsTurn_ItsUseCostAndSpendKept()
    {
        var (harness, temp, service, _, rendered) = await RepoAsync(clients: new(StringComparer.OrdinalIgnoreCase) { ["claude-code"] = new() { Auth = AgentAuth.ApiKey } });
        using var tree = temp;
        rendered.LaunchCost = 0.25m;
        var interrupts = new SideTaskInterrupts();
        rendered.WhileTurning = (_, _) =>
        {
            interrupts.Pressed();
            return Task.CompletedTask;
        };

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "slow", Model: "claude-sonnet-5-6", Name: "cut-launch") { Interrupts = interrupts }, Token);

        Assert.Equal(
            (HarnessExit.Cancelled, $"side-task 'cut-launch' ended Cancelled: {ClaudeCodeClient.TurnCut}"),
            (outcome.ExitCode, outcome.Message));
        var record = RecordOf(harness, temp, LayoutOf(temp, "cut-launch").Directory)!;
        Assert.Equal((new AgentUsage(7, 3, 0, 0, 0, 0), (decimal?)0.25m), (record.InAll!.Total, record.InAll.Cost!.Usd));
        Assert.Equal([(AgentRunStatus?)AgentRunStatus.Cancelled], record.Turns.Select(turn => turn.Status));
        Assert.Equal(
            [new KeyValuePair<(string Provider, string Key), decimal>(("anthropic", "ANTHROPIC_API_KEY"), 0.25m)],
            new AgentKeySpend(harness.FileSystem, harness.OrchestrationStore, TimeProvider.System).Spent(new DssHarness.Core.Repository.HarnessLayout(temp.Path, temp.Path)));
    }

    /// <summary>
    /// The person leaving a chat by the second interrupt ends its open launch as <c>/exit</c> does - its turn cut, its
    /// messages ended - never by stopping it hard: what the launch used and cost is the side-task's, what its key spent is
    /// recorded for the balancing of keys, and its last turn has the launch's ending.
    /// </summary>
    [Fact]
    public async Task TheSecondInterrupt_EndsTheOpenLaunchAsExitDoes_ItsUseCostAndSpendKept()
    {
        // Claude Code signed in with the slot's key, whose spend is the one a balancing of keys reads.
        var (harness, temp, service, _, rendered) = await RepoAsync(clients: new(StringComparer.OrdinalIgnoreCase) { ["claude-code"] = new() { Auth = AgentAuth.ApiKey } });
        using var tree = temp;
        rendered.LaunchCost = 0.25m;
        var interrupts = new SideTaskInterrupts();
        var answered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var lines = new Queue<string>(["first"]);
        var chat = new SideTaskChat(
            async token =>
            {
                if (lines.TryDequeue(out var line))
                {
                    return line;
                }

                // The answer in, the person presses Ctrl+C twice and types nothing more.
                await answered.Task.WaitAsync(TestBound.Hang, token);
                interrupts.Pressed();
                interrupts.Pressed();
                await Task.Delay(Timeout.Infinite, token);
                return null;
            },
            line =>
            {
                if (line == "about: first")
                {
                    answered.TrySetResult();
                }
            });

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: "claude-sonnet-5-6", Name: "left", Chat: chat) { Interrupts = interrupts }, Token);

        Assert.Equal((HarnessExit.Success, "side-task 'left' ended, 1 turn(s) in all"), (outcome.ExitCode, outcome.Message));

        var record = RecordOf(harness, temp, LayoutOf(temp, "left").Directory)!;
        Assert.Equal((new AgentUsage(7, 3, 0, 0, 0, 0), (decimal?)0.25m), (record.InAll!.Total, record.InAll.Cost!.Usd));
        Assert.Equal([(AgentRunStatus?)AgentRunStatus.Completed], record.Turns.Select(turn => turn.Status));
        Assert.Equal(
            [new KeyValuePair<(string Provider, string Key), decimal>(("anthropic", "ANTHROPIC_API_KEY"), 0.25m)],
            new AgentKeySpend(harness.FileSystem, harness.OrchestrationStore, TimeProvider.System).Spent(new DssHarness.Core.Repository.HarnessLayout(temp.Path, temp.Path)));
    }

    /// <summary>
    /// Making Claude Code ready can end on a change npm did not finish - the registry or the download not reached, for an
    /// install is given no time of its own to end it - which is the code every program's update begun and not finished
    /// ends on (21), passed through as the finder answers it with its own words: never read as a model cut short, never
    /// as a program missing.
    /// </summary>
    [Fact]
    public async Task AnInstallOfClaudeCodeNotFinished_RefusesTheSideTask_Incomplete()
    {
        using var kit = new ClaudeCodeUpdateServiceTests.Kit(package: "2.1.201", program: "2.1.201");
        kit.Runner.Install = new ProcessResult(1, "running postinstall\n", "npm ERR! code ETIMEDOUT\n", TimeSpan.FromMinutes(3), TimedOut: false);
        var finder = await kit.Service().ReadyAsync(kit.Layout, [], client: null, DssHarness.Core.Agents.ClaudeCode.ClaudeCodeAsker.SideTask("unfinished"), Token);
        var (_, temp, service, _, rendered) = await RepoAsync(updates: kit.Service());
        using var tree = temp;

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "claude-sonnet-5-6", Name: "unfinished"), Token);

        Assert.Equal((HarnessExit.Incomplete, finder.Message), (outcome.ExitCode, outcome.Message));
        Assert.Equal([.. finder.Details, SideTaskService.NoRecords], outcome.Details);
        Assert.Empty(rendered.Runs);
        Assert.False(Directory.Exists(LayoutOf(temp, "unfinished").Directory));
    }

    /// <summary>
    /// Each turn of a launch held open reaches the side-task's record as it ends - one record each, never two merged
    /// into one, and never only when the launch ends: the first turn is in <c>task.json</c> before the second is
    /// answered, the launch's ending is its last turn's, and each record's turns of the agent's are the model's answers
    /// its turn's end said it held.
    /// </summary>
    [Fact]
    public async Task EachTurnOfALaunchHeldOpen_ReachesTheRecordAsItEnds()
    {
        var (harness, temp, service, _, rendered) = await RepoAsync();
        using var tree = temp;
        var directory = LayoutOf(temp, "turned").Directory;
        var recordedBeforeTheSecond = -1;
        rendered.AnswersOf = turn => turn + 1;

        rendered.BeforeAnswering = async turn =>
        {
            if (turn != 2)
            {
                return;
            }

            // The second turn answers once the first is in the record.
            await TestWaits.UntilAsync(() => RecordOf(harness, temp, directory)?.Turns.Count > 0, Token);
            recordedBeforeTheSecond = RecordOf(harness, temp, directory)?.Turns.Count ?? 0;
        };

        var typed = new Typed(["first", "second"], until: "about: second");

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: "claude-sonnet-5-6", Name: "turned", Chat: typed.Chat()), Token);

        Assert.Equal((HarnessExit.Success, "side-task 'turned' ended, 2 turn(s) in all"), (outcome.ExitCode, outcome.Message));
        Assert.Equal(1, recordedBeforeTheSecond);

        var record = RecordOf(harness, temp, directory)!;
        var served = rendered.Runs[0].Model!;
        Assert.Equal(
            [((AgentRunStatus?)null, served, 2, 7), (AgentRunStatus.Completed, served, 3, 7)],
            record.Turns.Select(turn => (turn.Status, Assert.Single(turn.Served).Model, turn.Turns, turn.Usage!.Total.InputTokens)));
    }

    /// <summary>
    /// A new model named by <c>/model</c> starts from the efforts that name it - the entry for the rest kept - never from an
    /// entry for the model it replaces, which it does not run on; where no entry is left, at its own default effort.
    /// </summary>
    [Fact]
    public async Task ModelInAChat_KeepsOnlyTheEffortsThatNameTheNewModel()
    {
        var (harness, temp, service, stored, _) = await RepoAsync();
        using var tree = temp;
        var rest = new Typed(["/model narrow-1", "after the model"]);
        var none = new Typed(["/model narrow-1", "after the model"]);

        var keptRest = await service.RunAsync(new SideTaskCall(temp.Path, Model: "glm-5.4", Name: "rest", Efforts: ["glm-5.4=low", "all=high"], Chat: rest.Chat()), Token);
        var keptNone = await service.RunAsync(new SideTaskCall(temp.Path, Model: "glm-5.4", Name: "none", Efforts: ["glm-5.4=high"], Chat: none.Chat()), Token);

        Assert.Equal((HarnessExit.Success, HarnessExit.Success), (keptRest.ExitCode, keptNone.ExitCode));
        Assert.Equal(["the next message goes to narrow-1 through glm, at effort high", "the answer"], rest.Said);
        Assert.Equal(["the next message goes to narrow-1 through glm, at its own default effort", "the answer"], none.Said);
        Assert.Equal([("narrow-1", "high"), ("narrow-1", (string?)null)], stored.Runs.Select(run => (run.Model!, run.Effort)));

        var restRunsOn = RecordOf(harness, temp, LayoutOf(temp, "rest").Directory)!.RunsOn!;
        Assert.Equal(("narrow-1", (string?)null), (restRunsOn.Model, restRunsOn.Effort));
        Assert.Equal([new KeyValuePair<string, string>(SideTaskEffort.Every, "high")], restRunsOn.EffortByModel!);
        Assert.Equal(new SideTaskRunsOn(Model: "narrow-1"), RecordOf(harness, temp, LayoutOf(temp, "none").Directory)!.RunsOn);
    }

    /// <summary>
    /// What a side-task's records and its answer are held to is a step's mask, built by the one builder of it: every
    /// provider key the slot answers is masked - in the run's mask and in the stored stream - not only the web search's.
    /// </summary>
    [Fact]
    public async Task TheMaskASideTaskIsHeldTo_IsAStepsWithEveryProviderKey()
    {
        var (_, temp, service, stored, _) = await RepoAsync();
        using var tree = temp;
        const string Keys = "keys: sk-test-one sk-test-two sk-test-three";

        stored.Script = (run, events, _) => StoredClient.Answered(run, events, Keys);

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "masked"), Token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal($"keys: {ActionValues.Mask} {ActionValues.Mask} {ActionValues.Mask}", Assert.Single(stored.Runs).Mask.Redact(Keys));
        Assert.DoesNotContain("sk-test-", File.ReadAllText(Path.Combine(LayoutOf(temp, "masked").Directory, StoredStream.FileName)), StringComparison.Ordinal);
    }

    /// <summary>
    /// The Claude Code a side-task starts is made ready as a step's is, and one not ready refuses it on the finder's own
    /// code and words: an update refused - a session of Claude Code running - is 13, never folded into a missing
    /// program's 14. Nothing is started or written.
    /// </summary>
    [Fact]
    public async Task AClaudeCodeNotReady_RefusesTheSideTask_OnTheFindersOwnCode()
    {
        using var kit = new ClaudeCodeUpdateServiceTests.Kit(package: "2.1.201", program: "2.1.201");
        kit.Table = new ClaudeCodeUpdateServiceTests.ScriptedTable([[new SampledProcess(4242, 1, "claude", null, "claude --resume", kit.Program)]]);
        var (_, temp, service, _, rendered) = await RepoAsync(updates: kit.Service());
        using var tree = temp;

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "claude-sonnet-5-6", Name: "held-back"), Token);

        Assert.Equal(
            (HarnessExit.Refused, "a session of Claude Code is running on this machine (pid 4242); start the side-task again when they have ended."),
            (outcome.ExitCode, outcome.Message));
        Assert.Equal([SideTaskService.NoRecords], outcome.Details);
        Assert.Empty(rendered.Runs);
        Assert.False(Directory.Exists(LayoutOf(temp, "held-back").Directory));
    }

    /// <summary>
    /// A Claude Code that is not ready refuses a side-task only where the entry that would serve it first needs it: on a
    /// tier whose first model an API client reaches, with npm off the PATH, the side-task runs on that model - Claude
    /// Code, its fallback, never asked to start - as a step on the same tier does; on a tier whose first model Claude Code
    /// reaches, it is refused with the finder's own words and code.
    /// </summary>
    [Fact]
    public async Task AClaudeCodeNotReady_RefusesASideTask_OnlyWhereItsFirstEntryNeedsIt()
    {
        using var kit = new ClaudeCodeUpdateServiceTests.Kit(npm: false);
        var finder = await kit.Service().ReadyAsync(kit.Layout, [], client: null, DssHarness.Core.Agents.ClaudeCode.ClaudeCodeAsker.SideTask("claude-first"), Token);
        var (_, temp, service, stored, rendered) = await RepoAsync(updates: kit.Service());
        using var tree = temp;

        var served = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Tier: "api-first", Name: "api-first"), Token);

        Assert.Equal((HarnessExit.Success, "side-task 'api-first' answered on glm-5.4"), (served.ExitCode, served.Message));
        Assert.Equal(["glm-5.4"], stored.Runs.Select(run => run.Model!));
        Assert.Empty(rendered.Runs);

        var refused = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Tier: "claudes", Name: "claude-first"), Token);

        Assert.Equal((false, HarnessExit.ToolMissing, finder.Message), (finder.Ready, refused.ExitCode, refused.Message));
        Assert.Empty(rendered.Runs);
        Assert.False(Directory.Exists(LayoutOf(temp, "claude-first").Directory));
    }

    /// <summary>
    /// An interrupt while the side-task is being set up - here while its Claude Code is made ready, the machine's
    /// processes being read - stops it where it stands: a one shot's first, a chat's second. Nothing is started or
    /// written, and the command ends interrupted (130).
    /// </summary>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public async Task AnInterruptWhileTheSideTaskIsSetUp_StopsIt(bool chat, int presses)
    {
        var interrupts = new SideTaskInterrupts();
        var table = new PressingTable(interrupts, presses);
        using var kit = new ClaudeCodeUpdateServiceTests.Kit(package: "2.1.201", program: "2.1.201");
        var (_, temp, service, _, rendered) = await RepoAsync(updates: kit.Service(table: table));
        using var tree = temp;

        var call = chat
            ? new SideTaskCall(temp.Path, Model: "claude-sonnet-5-6", Name: "stopped", Chat: new Typed(["never read"]).Chat())
            : new SideTaskCall(temp.Path, Prompt: "x", Model: "claude-sonnet-5-6", Name: "stopped");

        var outcome = await service.RunAsync(call with { Interrupts = interrupts }, Token);

        Assert.Equal((HarnessExit.Cancelled, "'run-side-task' was stopped before the side-task began. Nothing was started."), (outcome.ExitCode, outcome.Message));
        Assert.Equal([SideTaskService.NoRecords], outcome.Details);
        Assert.True(table.Stopped, "the wait it stood in was stopped");
        Assert.Empty(rendered.Runs);
        Assert.False(Directory.Exists(LayoutOf(temp, "stopped").Directory));
    }

    /// <summary>What a stop the side-task's tests raise left: a copy it made and could not take away.</summary>
    private const string StopLeft = "'s.part-1', the temporary copy made for 's', could not be removed: it is held";

    /// <summary>
    /// A side-task stopped where it stands - being set up, opened again, its graph opened, another model made ready in its
    /// chat - by a stop that left something on its way out ends saying what it left after its own words, never dropping it
    /// with the stop. Red where any of those catches answers in its own words alone (SideTaskService.RunAsync, AgainAsync,
    /// WorkAsync; SideTaskWorking.ChatAsync).
    /// </summary>
    [Theory]
    [InlineData("set-up")]
    [InlineData("again")]
    [InlineData("graph")]
    [InlineData("model")]
    public async Task ASideTaskStoppedWhereItStands_ByAStopThatLeftSomething_SaysWhatItLeft_AfterItsOwnWords(string where)
    {
        var interrupts = new SideTaskInterrupts();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var table = new PressingTable(interrupts, where == "model" ? 2 : 1, StopLeft);
        using var kit = new ClaudeCodeUpdateServiceTests.Kit(package: "2.1.201", program: "2.1.201");
        var (_, temp, service, _, _) = await RepoAsync(
            updates: kit.Service(table: table),
            graphs: where == "graph" ? _ => new UnopenableGraph(new StoppedLeavingException(StopLeft, stop.Token), () => stop.Cancel()) : null);
        using var tree = temp;

        if (where == "again")
        {
            var first = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "again"), Token);
            Assert.Equal(HarnessExit.Success, first.ExitCode);
        }

        // Only Claude Code's making ready reads the table, so the first run, on a model an API client reaches, never does.
        var call = where switch
        {
            "set-up" => new SideTaskCall(temp.Path, Prompt: "x", Model: "claude-sonnet-5-6", Name: "set-up"),
            "again" => new SideTaskCall(temp.Path, Prompt: "x", Model: "claude-sonnet-5-6", Resume: "again"),
            "graph" => new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "graph"),
            _ => new SideTaskCall(temp.Path, Model: "glm-5.4", Name: "model", Chat: new Typed(["/model claude-sonnet-5-6"]).Chat()),
        };

        var outcome = await service.RunAsync(call with { Interrupts = interrupts }, stop.Token).WaitAsync(TestBound.Hang, Token);

        Assert.Equal(
            where switch
            {
                "set-up" => (HarnessExit.Cancelled, $"'run-side-task' was stopped before the side-task began. Nothing was started. Then, met beside it: {StopLeft}."),
                "again" => (HarnessExit.Cancelled, $"side-task 'again' was stopped before it was opened again. Nothing of it was changed; --resume again opens it again. Then, met beside it: {StopLeft}."),
                "graph" => (HarnessExit.Cancelled, $"side-task 'graph' was stopped where it stood; its records hold what it did, and --resume graph opens it again. Then, met beside it: {StopLeft}."),
                _ => (HarnessExit.Success, $"side-task 'model' ended, 0 turn(s) in all. Then, met beside it: {StopLeft}."),
            },
            (outcome.ExitCode, outcome.Message));
        Assert.Equal(where != "graph", table.Stopped);
    }

    /// <summary>
    /// A side-task whose stop is raised together with a defect - wherever it stands: being set up, opened again, its graph
    /// opened (on the command's stop, or on a token that is not the command's), its turn run, another model made ready in
    /// its chat, its chat's next line read, its chat's launch ended as the person leaves - raises the defect as it is, the
    /// stop beside it, never ended as a stop (130) with the defect only in its words: a defect is never hidden behind a
    /// stop. Red where any of those catches takes a stop raised together with a defect as a stop (SideTaskService.RunAsync,
    /// AgainAsync, WorkAsync; SideTaskWorking.TurnAsync, ChatAsync - its line's reading too - the launch's end;
    /// KnownCauses.StoppedWithoutDefect).
    /// </summary>
    [Theory]
    [InlineData("set-up")]
    [InlineData("again")]
    [InlineData("graph")]
    [InlineData("foreign graph")]
    [InlineData("turn")]
    [InlineData("model")]
    [InlineData("reading")]
    [InlineData("left")]
    public async Task ASideTaskStoppedBesideADefect_RaisesTheDefect_TheStopBesideIt(string where)
    {
        var defect = new InvalidOperationException("the client broke");
        var interrupts = new SideTaskInterrupts();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var table = new PressingTable(interrupts, where == "model" ? 2 : 1, beside: defect);
        using var kit = new ClaudeCodeUpdateServiceTests.Kit(package: "2.1.201", program: "2.1.201");
        var (harness, temp, service, stored, rendered) = await RepoAsync(
            updates: where is "set-up" or "again" or "model" ? kit.Service(table: table) : null,
            graphs: where switch
            {
                "graph" => _ => new UnopenableGraph(KnownCauses.BesideFailure(new OperationCanceledException(stop.Token), defect), () => stop.Cancel()),
                "foreign graph" => _ => new UnopenableGraph(KnownCauses.BesideFailure(new OperationCanceledException(new CancellationToken(canceled: true)), defect)),
                _ => null,
            });
        using var tree = temp;

        if (where == "again")
        {
            var first = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "again"), Token);
            Assert.Equal(HarnessExit.Success, first.ExitCode);
        }

        if (where == "turn")
        {
            stored.Script = (_, _, _) =>
            {
                stop.Cancel();
                return Task.FromException<AgentRunResult>(KnownCauses.BesideFailure(new OperationCanceledException(stop.Token), defect));
            };
        }

        rendered.RefusesAsLeft = KnownCauses.BesideFailure(new OperationCanceledException(new CancellationToken(canceled: true)), defect);

        var call = where switch
        {
            "set-up" => new SideTaskCall(temp.Path, Prompt: "x", Model: "claude-sonnet-5-6", Name: "set-up"),
            "again" => new SideTaskCall(temp.Path, Prompt: "x", Model: "claude-sonnet-5-6", Resume: "again"),
            "graph" or "foreign graph" or "turn" => new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "graph"),
            "model" => new SideTaskCall(temp.Path, Model: "glm-5.4", Name: "model", Chat: new Typed(["/model claude-sonnet-5-6"]).Chat()),
            "reading" => new SideTaskCall(temp.Path, Model: "glm-5.4", Name: "reading", Chat: new Typed([], raises: KnownCauses.BesideFailure(new OperationCanceledException(new CancellationToken(canceled: true)), defect)).Chat()),
            _ => new SideTaskCall(temp.Path, Model: "claude-sonnet-5-6", Name: "left", Chat: new Typed(["first"], until: "about: first").Chat()),
        };

        var raised = await Assert.ThrowsAnyAsync<Exception>(() => service.RunAsync(call with { Interrupts = interrupts }, stop.Token).WaitAsync(TestBound.Hang, Token));

        // The stop the side-task's work met is said beside the defect, which stays what it is: nothing else was met.
        Assert.Equal((true, true), (KnownCauses.Stopped(raised), KnownCauses.MeaningAmong(raised).Defect));
        Assert.Same(defect, KnownCauses.EachKept(raised).Last());
        Assert.Equal(2, KnownCauses.EachKept(raised).Count());

        if (where == "turn")
        {
            // What the turn's run did is told on as it raises: the turn kept in the record, which is ended.
            var record = RecordOf(harness, temp, LayoutOf(temp, "graph").Directory)!;
            Assert.Equal((SideTaskStatus.Ended, 1), (record.Status, record.Turns.Count));
        }
    }

    /// <summary>
    /// An interrupt the terminal took before the side-task's stop was bound to its interrupts is applied once it is: the
    /// one shot stops before it begins, never left to run as though the press had not come.
    /// </summary>
    [Fact]
    public async Task AnInterruptTakenBeforeTheStopIsBound_IsAppliedOnceItIs()
    {
        var interrupts = new SideTaskInterrupts();
        var (_, temp, service, stored, _) = await RepoAsync(environment: name =>
        {
            // Read as the command begins, before anything else: the person presses Ctrl+C right then.
            if (name == AgentChildEnvironment.AgentMarker)
            {
                interrupts.Pressed();
            }

            return null;
        });
        using var tree = temp;

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "early") { Interrupts = interrupts }, Token);

        Assert.Equal((HarnessExit.Cancelled, "'run-side-task' was stopped before the side-task began. Nothing was started."), (outcome.ExitCode, outcome.Message));
        Assert.Equal([SideTaskService.NoRecords], outcome.Details);
        Assert.Empty(stored.Runs);
    }

    /// <summary>
    /// The machine's timers and the time that passes, its time of day held where it began: what a run computes from the
    /// time of day - how long a limit has left - is the same however long the machine takes to get there.
    /// </summary>
    private sealed class FrozenWall : TimeProvider
    {
        private readonly DateTimeOffset _at = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => _at;
    }

    /// <summary>
    /// A process table whose reading takes the person's interrupts - pressed as it is read - and waits, as a slow machine
    /// does, until it is stopped or a while has passed; its stop leaving <paramref name="left"/> where given, as a reading
    /// whose stop could not take back what it made does.
    /// </summary>
    private sealed class PressingTable(SideTaskInterrupts interrupts, int presses, string? left = null, Exception? beside = null) : IProcessTable
    {
        public bool Stopped { get; private set; }

        public async Task<ProcessTableReading> ReadAsync(CancellationToken cancellationToken = default)
        {
            for (var press = 0; press < presses; press++)
            {
                interrupts.Pressed();
            }

            try
            {
                await Task.Delay(TestBound.Hang.Span, cancellationToken);
            }
            catch (OperationCanceledException stopped)
            {
                Stopped = true;

                if (left is not null)
                {
                    throw new StoppedLeavingException(left, cancellationToken, stopped);
                }

                // What reading the table met beside the stop on its way out, where a test gives it, raised together with it.
                if (beside is not null)
                {
                    throw KnownCauses.BesideFailure(stopped, beside);
                }

                throw;
            }

            return new ProcessTableReading([], null);
        }
    }

    /// <summary>
    /// A chat the command's stop ends as its turn's work left something it made and could not take away - a leg tool's
    /// copy - ends cancelled saying what the stop left after its ending's words, on a client that stores its conversations
    /// (its turn recorded as the stop ended it) and on Claude Code's launch held open alike: never dropped with the stop.
    /// </summary>
    [Theory]
    [InlineData("glm-5.4", 1)]
    [InlineData("claude-sonnet-5-6", 0)]
    public async Task AChatStoppedAsItsTurnLeftSomething_EndsCancelled_SayingWhatItLeft(string model, int turns)
    {
        const string Left = "'c.part-1', the temporary copy made for 'c', could not be removed: it is held";
        var (_, temp, service, stored, rendered) = await RepoAsync();
        using var tree = temp;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var typed = new Typed(["slow one"]);

        stored.Script = async (run, events, token) =>
        {
            await StoredClient.SpeakAsync(run, events, "half an answer");
            await stop.CancelAsync();
            throw new StoppedLeavingException(Left, token);
        };
        rendered.BeforeAnswering = async _ =>
        {
            await stop.CancelAsync();
            throw new StoppedLeavingException(Left, stop.Token);
        };

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: model, Name: "chat-left", Chat: typed.Chat()), stop.Token).WaitAsync(TestBound.Hang, Token);

        Assert.Equal(
            (HarnessExit.Cancelled, $"side-task 'chat-left' ended, {turns} turn(s) in all. Then, met beside it: {Left}."),
            (outcome.ExitCode, outcome.Message));
    }

    /// <summary>
    /// A chat the command's stop ends whose record cannot be written - a file another program holds - says so in a line as
    /// its stopped turn is kept, and ends cancelled (130), the stop's code kept: the record's failure said once after the
    /// chat's own ending, never in its place. Red where the chat's last keep replaces its ending or is left unsaid
    /// (ChatAsync, Working.LeftAsync), or an end beside a failure loses the stop's code (KnownCauses.MetOnTheWayOut).
    /// </summary>
    [Fact]
    public async Task AChatStoppedWhoseRecordCannotBeWritten_EndsCancelled_TheFailureBesideIt()
    {
        var results = new ResultsUnwritten { RecordFailure = new IOException(Held) };
        var (_, temp, service, stored, _) = await RepoAsync(runnerFiles: results, serviceFiles: results);
        using var tree = temp;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var typed = new Typed(["slow one"]);

        stored.Script = async (run, events, token) =>
        {
            await StoredClient.SpeakAsync(run, events, "half an answer");
            await stop.CancelAsync();
            throw new OperationCanceledException(token);
        };

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: "glm-5.4", Name: "chat-unkept", Chat: typed.Chat()), stop.Token).WaitAsync(TestBound.Hang, Token);

        Assert.Equal(
            (HarnessExit.Cancelled, $"side-task 'chat-unkept' ended, 1 turn(s) in all. Then, met beside it: {Held}"),
            (outcome.ExitCode, outcome.Message));
        Assert.Contains($"the side-task's record could not be written: {Held}", typed.Said);
    }

    /// <summary>
    /// A chat the command's stop ends as its launch's result cannot be written - a full disk - ends cancelled (130), the
    /// stop's code kept, and the write's failure said once after the chat's own ending: on a client that stores its
    /// conversations, whose turn the stop ended, and on Claude Code's launch held open alike - never dropped with the stop.
    /// Red where what was met beside the stop is left out of the chat's ending (Working.TurnAsync, Working.StopMet,
    /// ChatAsync).
    /// </summary>
    /// <param name="model">The model, which picks the client.</param>
    /// <param name="turns">The turns the chat ends with.</param>
    [Theory]
    [InlineData("glm-5.4", 1)]
    [InlineData("claude-sonnet-5-6", 0)]
    public async Task AChatStoppedAsItsLaunchsResultCannotBeWritten_EndsCancelled_TheFailureBesideIt(string model, int turns)
    {
        const string Full = "There is not enough space on the disk.";
        var results = new ResultsUnwritten { Failure = new IOException(Full) };
        var (_, temp, service, stored, rendered) = await RepoAsync(runnerFiles: results, serviceFiles: results);
        using var tree = temp;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var typed = new Typed(["slow one"]);

        stored.Script = async (run, events, token) =>
        {
            await StoredClient.SpeakAsync(run, events, "half an answer");
            await stop.CancelAsync();
            throw new OperationCanceledException(token);
        };
        rendered.BeforeAnswering = async _ =>
        {
            await stop.CancelAsync();
            throw new OperationCanceledException(stop.Token);
        };

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: model, Name: "chat-full", Chat: typed.Chat()), stop.Token).WaitAsync(TestBound.Hang, Token);

        Assert.Equal(
            (HarnessExit.Cancelled, $"side-task 'chat-full' ended, {turns} turn(s) in all. Then, met beside it: {Full}"),
            (outcome.ExitCode, outcome.Message));
    }

    /// <summary>
    /// A chat's turn that failed, its stop having left something, says it in the turn's line alone - its error, which ends
    /// with it - on a client that stores its conversations: the chat's last words keep what no line said, and never say it
    /// again.
    /// </summary>
    [Fact]
    public async Task WhatAFailedChatTurnLeft_IsSaidInItsLine_NeverAgainInTheChatsLastWords()
    {
        const string Left = "'c.part-1', the temporary copy made for 'c', could not be removed: it is held";
        var (_, temp, service, stored, _) = await RepoAsync();
        using var tree = temp;

        // The provider's service failing is no failure another try of the turn mends, so the turn ends with it.
        stored.Script = async (run, events, _) =>
        {
            await StoredClient.SpeakAsync(run, events, "half an answer");
            return new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: StoppedLeavingException.Told("the service is down", Left)) { StopLeft = Left, ServiceFailed = true };
        };

        var line = $"the turn ended Failed: the service is down. Then, met beside it: {Left}; {Working.KeptWhole}";
        var typed = new Typed(["first"], until: line);

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: "glm-5.4", Name: "failed-left", Chat: typed.Chat()), Token);

        Assert.Equal((HarnessExit.Success, "side-task 'failed-left' ended, 1 turn(s) in all"), (outcome.ExitCode, outcome.Message));
        Assert.Equal(["half an answer", line], typed.Said);
    }

    /// <summary>
    /// A chat's turn whose run moves past a launch whose stop left something tells the person what it left with the move, the
    /// one place it is said, on a client that stores its conversations: the model moved to answers for itself alone, so
    /// neither the turn's end nor the chat's last words say it.
    /// </summary>
    [Fact]
    public async Task AChatTurnsMovePastALaunchThatLeftSomething_SaysWhatItLeftInTheMovesLine_Once()
    {
        const string Left = "'c.part-1', the temporary copy made for 'c', could not be removed: it is held";
        var (_, temp, service, stored, _) = await RepoAsync();
        using var tree = temp;
        stored.Script = (run, events, _) => run.Model == "narrow-2"
            ? Task.FromResult(new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: StoppedLeavingException.Told("it broke", Left)) { StopLeft = Left })
            : StoredClient.Answered(run, events, "the answer");
        var typed = new Typed(["first"], until: "the answer");

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Tier: "pair", Name: "moved-left", Chat: typed.Chat(), Efforts: ["high"]), Token);

        Assert.Equal((HarnessExit.Success, "side-task 'moved-left' ended, 1 turn(s) in all"), (outcome.ExitCode, outcome.Message));
        Assert.Equal(
            [$"narrow-2 -> narrow-1 (failed, with no retries). Then, met beside it: {Left}.", "the answer"],
            typed.Said);
    }

    /// <summary>
    /// A chat the person leaves as its open launch raises a refusal says it once, in a line of the chat, though nothing goes on
    /// from it: the person left, and how the launch ended is said all the same - a place it could not see past in that
    /// place's own refusal, never ending the command in the chat's place - and its record is ended, with what the launch
    /// used. Red where the place passes the launch's end (EndAsync), and where what a launch that raised used is dropped.
    /// </summary>
    /// <param name="untold">Whether the launch raises a place it could not see past; else a refusal.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LeavingAChatWhoseLaunchIsRefusedAsItEnds_SaysTheRefusalOnce(bool untold)
    {
        var (harness, temp, service, _, rendered) = await RepoAsync();
        using var tree = temp;
        var place = new UntoldPathException(Path.Combine(temp.Path, "c.cs"), temp.Path, "is a directory this process may not look in");
        rendered.RefusesAsLeft = untold ? place : new HarnessException(HarnessExit.CommandFailed, "the launch's own record could not be read back");
        var typed = new Typed(["first"], until: "about: first");

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: "claude-sonnet-5-6", Name: "refused", Chat: typed.Chat()), Token);

        Assert.Equal((HarnessExit.Success, "side-task 'refused' ended, 1 turn(s) in all"), (outcome.ExitCode, outcome.Message));
        Assert.Equal(["about: first", $"the launch was refused: {(untold ? KnownCauses.Refusal(place).Message : "the launch's own record could not be read back")}"], typed.Said);

        var record = RecordOf(harness, temp, LayoutOf(temp, "refused").Directory)!;
        Assert.Equal(SideTaskStatus.Ended, record.Status);
        Assert.NotNull(record.InAll);
    }

    /// <summary>
    /// A chat whose launch held open raises in its second turn while the chat goes on says it once, and sends the launch it
    /// goes on with the line that turn never answered - and only that one: the first was answered, as the raising launch
    /// told it, and is never done twice. Red where the lines sent again are counted by a result the raising launch never
    /// answered (EndAsync).
    /// </summary>
    [Fact]
    public async Task AChatsLaunchThatRaisesInItsSecondTurn_SendsTheNextLaunchTheLineItNeverAnswered_Alone()
    {
        var (_, temp, service, _, rendered) = await RepoAsync();
        using var tree = temp;
        rendered.RaisesAt = (1, 2, new HarnessException(HarnessExit.Refused, "the provider refused the key"));
        var typed = new Typed(["first", "second"], until: "about: second");

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: "claude-sonnet-5-6", Name: "raised-turn", Chat: typed.Chat()), Token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(["about: first", "the launch was refused: the provider refused the key", "about: second"], typed.Said);
        Assert.Equal(2, rendered.Runs.Count);
        Assert.Equal("second", rendered.Runs[1].UserPrompt);
    }

    /// <summary>
    /// A chat the person leaves as its launch held open ends by an ending of its own, its stop having left something,
    /// says it once as the chat ends, in a line of the chat: its error, which says what was left. Never read and dropped as
    /// the chat ends.
    /// </summary>
    [Fact]
    public async Task LeavingAChatWhoseLaunchEndsOnItsOwn_SaysHowItEndedAndWhatItLeft()
    {
        const string Left = "'c.part-1', the temporary copy made for 'c', could not be removed: it is held";
        var (_, temp, service, _, rendered) = await RepoAsync();
        using var tree = temp;
        var error = StoppedLeavingException.Told("the program is gone", Left);
        rendered.EndsAsLeft = new AgentRunResult(AgentRunStatus.Failed, Error: error) { StopLeft = Left };
        var typed = new Typed(["first"], until: "about: first");

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: "claude-sonnet-5-6", Name: "left", Chat: typed.Chat()), Token);

        Assert.Equal((HarnessExit.Success, "side-task 'left' ended, 1 turn(s) in all"), (outcome.ExitCode, outcome.Message));
        Assert.Equal(["about: first", $"the agent's launch ended Failed: {error}"], typed.Said);
    }

    /// <summary>
    /// What the end of a launch the person's leaving cut left is a line of the chat as the launch ends - its client says it in
    /// the launch's stream, for a chat's launch the person left ends completed, with no error to say it after - and is said
    /// nowhere again: the chat's last words say how it ended alone.
    /// </summary>
    [Fact]
    public async Task LeavingAChatWhoseLaunchsEndLeftSomething_SaysItInALineOfTheChat_AndNeverAgain()
    {
        const string Left = "the launch's end stopped the calls of the engine's tool server still running, and 'c.part-1', the temporary copy made for 'c', could not be removed: it is held";
        var (_, temp, service, _, rendered) = await RepoAsync();
        using var tree = temp;
        rendered.SaysAsLeft = Left;
        var typed = new Typed(["first"], until: "about: first");

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: "claude-sonnet-5-6", Name: "cut-left", Chat: typed.Chat()), Token);

        Assert.Equal((HarnessExit.Success, "side-task 'cut-left' ended, 1 turn(s) in all"), (outcome.ExitCode, outcome.Message));
        Assert.Equal(["about: first", Left], typed.Said);
    }

    /// <summary>The first interrupt cuts the agent's turn and leaves the chat open; what was said is kept.</summary>
    [Fact]
    public async Task TheFirstInterruptCutsTheTurn_AndTheChatStaysOpen()
    {
        var (harness, temp, service, stored, _) = await RepoAsync();
        using var tree = temp;
        var typed = new Typed(["slow one", "quick one"]);
        var interrupts = new SideTaskInterrupts();

        stored.Script = async (run, events, token) =>
        {
            if (!run.UserPrompt.Contains("slow", StringComparison.Ordinal))
            {
                return await StoredClient.Answered(run, events, "quickly done");
            }

            await StoredClient.SpeakAsync(run, events, "half an answer");

            // The person presses Ctrl+C while the turn runs; the client cuts the turn where it stands, as every client does.
            interrupts.Pressed();
            await run.Interrupt!.Asked.WaitAsync(TestBound.Hang, token);
            return new AgentRunResult(AgentRunStatus.Cancelled, Model: run.Model, Error: AgentTurnInterrupt.Cut);
        };

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: "glm-5.4", Name: "cut", Chat: typed.Chat()) { Interrupts = interrupts }, Token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(
            ["half an answer", "the turn was interrupted; the conversation keeps what was said up to its last whole turn - ask again, or /exit to leave", "quickly done"],
            typed.Said);
        Assert.Equal(2, stored.Runs.Count);
        Assert.Equal([AgentRunStatus.Cancelled, AgentRunStatus.Completed], RecordOf(harness, temp, stored.Runs[0].StepDirectory)!.Turns.Select(turn => turn.Status!.Value));
    }

    /// <summary>
    /// The first interrupt of a one shot cuts its turn; the side-task ends with what it said, its record ended and its
    /// records named, on the code an interrupted run ends on everywhere (130).
    /// </summary>
    [Fact]
    public async Task TheFirstInterruptOfAOneShot_CutsItsTurn_AndItEndsCancelled()
    {
        var (harness, temp, service, stored, _) = await RepoAsync();
        using var tree = temp;
        var interrupts = new SideTaskInterrupts();

        stored.Script = async (run, events, token) =>
        {
            await StoredClient.SpeakAsync(run, events, "half an answer");
            interrupts.Pressed();
            await run.Interrupt!.Asked.WaitAsync(TestBound.Hang, token);
            return new AgentRunResult(AgentRunStatus.Cancelled, Model: run.Model, Error: AgentTurnInterrupt.Cut);
        };

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "slow", Model: "glm-5.4", Name: "cut-once") { Interrupts = interrupts }, Token);

        Assert.Equal(HarnessExit.Cancelled, outcome.ExitCode);
        Assert.Equal([$"Records: {LayoutOf(temp, "cut-once").Directory}"], outcome.Details);
        Assert.Equal(SideTaskStatus.Ended, RecordOf(harness, temp, LayoutOf(temp, "cut-once").Directory)!.Status);
        Assert.False(File.Exists(LayoutOf(temp, "cut-once").OwnerFile), "its owner is released");
    }

    /// <summary>
    /// A one shot's interrupt on a client that stores its conversations cuts its turn where it stands, as a Claude Code
    /// launch's is: the request under way is left, what its provider had said it used is the side-task's - counted at the
    /// model's prices, its key's spend recorded - and it ends interrupted (130); where the provider had said nothing of it
    /// yet, as Z.AI says it only at its answer's end, the cost is unknown, saying why, and no spend is recorded - never
    /// naught.
    /// </summary>
    [Theory]
    [InlineData(ClaudeApiClient.ClientName)]
    [InlineData(ZaiApiClient.ClientName)]
    public async Task AOneShotsInterrupt_OnAnApiClient_LeavesItsRequest_ItsUseCostAndSpendKept(string client)
    {
        var endpoint = new ApiEndpoint();
        var opened = new List<IDisposable>();

        try
        {
            var (harness, temp, service, _, _) = await RepoAsync(apis: ApiClients(endpoint, opened));
            using var tree = temp;
            var interrupts = new SideTaskInterrupts();
            var api = Api.Of(client);
            endpoint.Then(api.Cut(() => interrupts.Pressed()));

            // Bounded, so a cut the client does not honour fails here rather than waiting on the silent request for good.
            var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "slow", Model: api.Model, Client: client, Name: "cut-api") { Interrupts = interrupts }, Token).WaitAsync(TestBound.Hang, Token);

            Assert.Equal((HarnessExit.Cancelled, $"side-task 'cut-api' ended Cancelled: {AgentTurnInterrupt.Cut}"), (outcome.ExitCode, outcome.Message));
            Assert.Single(endpoint.Asked);
            var record = RecordOf(harness, temp, LayoutOf(temp, "cut-api").Directory)!;
            Assert.Equal((api.CutUsed, api.CutCost), (record.InAll!.Total, record.InAll.Cost));
            Assert.Equal([(AgentRunStatus?)AgentRunStatus.Cancelled], record.Turns.Select(turn => turn.Status));
            Assert.Equal(
                api.CutSpend,
                new AgentKeySpend(harness.FileSystem, harness.OrchestrationStore, TimeProvider.System).Spent(new DssHarness.Core.Repository.HarnessLayout(temp.Path, temp.Path)));
        }
        finally
        {
            opened.ForEach(each => each.Dispose());
        }
    }

    /// <summary>
    /// The first interrupt of a chat on a client that stores its conversations cuts the turn where it stands and leaves
    /// the chat open: the request under way is left - what its provider said it used kept as the turn's, an unknown cost
    /// unknown - its partial answer thrown away, so the next message goes on from the conversation's last whole turn,
    /// and what both turns used is the side-task's.
    /// </summary>
    [Theory]
    [InlineData(ClaudeApiClient.ClientName)]
    [InlineData(ZaiApiClient.ClientName)]
    public async Task TheFirstInterrupt_OnAnApiClient_CutsTheTurnWhereItStands_AndTheChatGoesOn(string client)
    {
        var endpoint = new ApiEndpoint();
        var opened = new List<IDisposable>();

        try
        {
            var (harness, temp, service, _, _) = await RepoAsync(apis: ApiClients(endpoint, opened));
            using var tree = temp;
            var interrupts = new SideTaskInterrupts();
            var typed = new Typed(["slow one", "quick one"]);
            var api = Api.Of(client);
            endpoint.Then(api.Cut(() => interrupts.Pressed())).Then(api.Answer("quickly done"));

            var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: api.Model, Client: client, Name: "cut-chat", Chat: typed.Chat()) { Interrupts = interrupts }, Token).WaitAsync(TestBound.Hang, Token);

            Assert.Equal(HarnessExit.Success, outcome.ExitCode);
            Assert.Equal(
                ["half an answer", "the turn was interrupted; the conversation keeps what was said up to its last whole turn - ask again, or /exit to leave", "quickly done"],
                typed.Said);
            Assert.Equal(2, endpoint.Asked.Count);
            Assert.DoesNotContain("half an answer", endpoint.Asked[1].Body, StringComparison.Ordinal);
            var record = RecordOf(harness, temp, LayoutOf(temp, "cut-chat").Directory)!;
            Assert.Equal([AgentRunStatus.Cancelled, AgentRunStatus.Completed], record.Turns.Select(turn => turn.Status!.Value));
            Assert.Equal((api.CutUsed.Plus(api.AnswerUsed), api.ChatCost), (record.InAll!.Total, record.InAll.Cost));
        }
        finally
        {
            opened.ForEach(each => each.Dispose());
        }
    }

    /// <summary>
    /// What a test of an API client's interrupted turn sends and reads back, by the client: the request cut after its
    /// provider began a piece of its answer - the Claude API having said what it read, Z.AI nothing yet - and a whole
    /// answer after it.
    /// </summary>
    /// <param name="Model">The model the side-task runs on.</param>
    /// <param name="Cut">The answer that falls silent after half an answer, doing the given action as it does.</param>
    /// <param name="Answer">A whole answer of the given text.</param>
    /// <param name="CutUsed">What the cut request is counted to have used.</param>
    /// <param name="CutCost">What the cut turn cost.</param>
    /// <param name="CutSpend">What its key is recorded to have spent.</param>
    /// <param name="AnswerUsed">What the whole answer used.</param>
    /// <param name="ChatCost">What the cut turn and the whole answer cost together.</param>
    private sealed record Api(
        string Model,
        Func<Action, ApiReply> Cut,
        Func<string, ApiReply> Answer,
        AgentUsage CutUsed,
        AgentCost CutCost,
        KeyValuePair<(string Provider, string Key), decimal>[] CutSpend,
        AgentUsage AnswerUsed,
        AgentCost ChatCost)
    {
        public static Api Of(string client)
        {
            if (client == ClaudeApiClient.ClientName)
            {
                // Sonnet at 2 a million in and 10 out: the cut request's 1000 in and 1 out cost 0.00201, the answer's 10 in
                // and 5 out 0.00007.
                return new Api(
                    "claude-sonnet-5-6",
                    held => ApiReply.Silent(ClaudeApiFixtures.Events(Begun(1000), TextBegun, Text("half an answer")), held),
                    text => ApiReply.Stream(ClaudeApiFixtures.Events([Begun(10), TextBegun, Text(text), ("content_block_stop", """{"type":"content_block_stop","index":0}"""), .. ClaudeApiFixtures.End("end_turn")])),
                    new AgentUsage(1000, 1, 0, 0, 0, 0),
                    new AgentCost(Counted: 0.00201m),
                    [new(("anthropic", "ANTHROPIC_API_KEY"), 0.00201m)],
                    new AgentUsage(10, 5, 0, 0, 0, 0),
                    new AgentCost(Counted: 0.00208m));
            }

            var unsaid = new AgentCost(MissingPrice: "a request to 'glm-5.4' on ZAI_API_KEY was left before its provider said what it used");

            return new Api(
                "glm-5.4",
                held => ApiReply.Silent(Chunk("half an answer"), held),
                text => ZaiApiFixtures.Answer("glm-5.4", text),
                AgentUsage.None,
                unsaid,
                [],
                new AgentUsage(20, 8, 0, 0, 0, 0),
                unsaid);

            static (string, string) Begun(long input)
                => ("message_start", """{"type":"message_start","message":{"id":"msg_000000000000000000000099","type":"message","role":"assistant","model":"claude-sonnet-5-6","content":[],"stop_reason":null,"usage":{"input_tokens":""" + input.ToString(System.Globalization.CultureInfo.InvariantCulture) + ""","output_tokens":1}}}""");

            static (string, string) Text(string text)
                => ("content_block_delta", """{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":""" + JsonSerializer.Serialize(text) + "}}");

            static string Chunk(string text)
                => "data: {\"id\":\"1\",\"object\":\"chat.completion.chunk\",\"model\":\"glm-5.4\",\"choices\":[{\"index\":0,\"delta\":{\"role\":\"assistant\",\"content\":" + JsonSerializer.Serialize(text) + "}}]}\n\n";
        }

        private static (string, string) TextBegun => ("content_block_start", """{"type":"content_block_start","index":0,"content_block":{"type":"text","text":""}}""");
    }

    /// <summary>
    /// The chat's own commands: /help and /records say what they say, an unknown command says so, a line ending in a
    /// backslash goes on to the next, and /model and /effort set up the next message's model and effort again - its
    /// order, not a label: the next request runs on what they named, a level the model does not take is refused by the
    /// one check of it, and the record says what the side-task runs on.
    /// </summary>
    [Fact]
    public async Task TheChatsCommands_AndALineThatGoesOn_AndModelAndEffortChangeWhatTheNextMessageRunsOn()
    {
        var (harness, temp, service, stored, _) = await RepoAsync();
        using var tree = temp;
        var typed = new Typed(["/help", "/records", "/nope", "one \\", "two", "/effort high", "after the effort", "/model narrow-1", "after the model", "/effort medium", "/exit"]);

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: "glm-5.4", Name: "commanded", Chat: typed.Chat()), Token);

        var directory = LayoutOf(temp, "commanded").Directory;
        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(
            [
                Working.HelpLine,
                $"Records: {directory}",
                "'/nope' is no command of this chat; /help lists them",
                "the answer",
                "the next message goes to glm-5.4 through glm, at effort high",
                "the answer",
                "the next message goes to narrow-1 through glm, at effort high",
                "the answer",
                "the side-task runs at effort 'medium', which 'narrow-1' does not take. It takes: high. Give it a level of its own: /effort narrow-1=high, with all=<level> for the rest; the next message goes to narrow-1 as before",
            ],
            typed.Said);
        Assert.Equal(
            [("one\ntwo", "glm-5.4", (string?)null), ("after the effort", "glm-5.4", "high"), ("after the model", "narrow-1", "high")],
            stored.Runs.Select(run => (Task(run.UserPrompt), run.Model, run.Effort)));
        Assert.Equal(new SideTaskRunsOn(Model: "narrow-1", Effort: "high"), RecordOf(harness, temp, directory)!.RunsOn);

        // The person's message a first message carries after the conversation so far, where it carries any.
        static string Task(string prompt)
            => prompt.Contains("<task>", StringComparison.Ordinal) ? prompt[(prompt.LastIndexOf("<task>", StringComparison.Ordinal) + "<task>".Length)..prompt.LastIndexOf("</task>", StringComparison.Ordinal)].Trim() : prompt;
    }

    /// <summary>
    /// A turn that outgrew its model's context compacts the conversation: the next message begins a new conversation,
    /// the engine's compaction of the one before carried in its first message before the person's message - and the
    /// compaction is said in the side-task's stream and counted in its run's record, as a step's is, once, and told the
    /// person once, as the run given it begins: the turn's ending says what the next message does, never that it was
    /// compacted, and the command's own lines say nothing of it.
    /// </summary>
    [Fact]
    public async Task ATurnThatOutgrewItsContext_CompactsTheConversation_ForTheNextMessage()
    {
        var (harness, temp, service, stored, _) = await RepoAsync();
        using var tree = temp;
        var typed = new Typed(["a long one", "go on"]);
        stored.Script = OutgrowsItsContextOn("a long one");

        await service.RunAsync(new SideTaskCall(temp.Path, Model: "glm-5.4", Name: "compacted", Chat: typed.Chat()), Token);

        Assert.Equal(2, stored.Runs.Count);
        Assert.Null(stored.Runs[1].Conversation);
        Assert.Null(stored.Runs[1].Compaction);
        Assert.Equal("go on", stored.Runs[1].UserPrompt);
        Assert.Equal(
            Carried(1, "a long one", ["iteration 1 of 1:", "too much"]),
            stored.Runs[1].Continuation!.Text!.ReplaceLineEndings("\n"));

        var directory = LayoutOf(temp, "compacted").Directory;
        var stream = (await File.ReadAllLinesAsync(Path.Combine(directory, StoredStream.FileName), Token))
            .Select(line => System.Text.Json.JsonSerializer.Deserialize<AgentEvent>(line, JsonStateFile.LineOptions)!)
            .ToList();
        var left = stream.OfType<SessionStarted>().First().SessionId;
        var said = Assert.Single(stream.OfType<Compacted>());

        Assert.Equal(
            (AgentCompaction.OutgrewItsContext, left, stream.OfType<SessionStarted>().Last().SessionId, 1, 0, (long)stored.Runs[1].Continuation!.Text!.Length),
            (said.Why, said.Left, said.Began, said.KeptWordForWord, said.Reduced, said.SizeAfter));
        Assert.True(stream.FindLastIndex(one => one is RunStarted) < stream.IndexOf(said), "said by the second turn's run, which is given it");
        Assert.Equal(
            1,
            System.Text.Json.JsonSerializer.Deserialize<AgentRunResult>(File.ReadAllText(Path.Combine(directory, AgentRunner.ResultFileName)), JsonStateFile.Options)!.Compactions);

        Assert.Equal(
            [
                "too much",
                "the turn ended ContextExhausted: the context is full; the next message begins a new conversation, going on from the conversation so far",
                $"compacted: {AgentCompaction.OutgrewItsContext}; this turn begins a new conversation from what it holds",
                "fresh",
            ],
            typed.Said);
        Assert.Equal(
            [$"{SideTaskService.RunCommand}: side-task 'compacted' on glm-5.4 through glm; /help lists what the chat takes"],
            harness.StandardOutput.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    /// <summary>
    /// A side-task whose last turn outgrew its model's context - a one shot's, or a chat's left right after it - keeps no
    /// stored conversation to go on with, for handed again it would meet the same wall: opened again, it goes on from
    /// the engine's compaction of its conversation, said and counted once as the run given it begins, and the new
    /// conversation that run began is the one it goes on with after.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASideTaskThatOutgrewItsContext_OpenedAgain_GoesOnFromItsCompaction(bool chat)
    {
        var (harness, temp, service, stored, _) = await RepoAsync();
        using var tree = temp;
        stored.Script = OutgrowsItsContextOn("a long one");

        var first = await service.RunAsync(
            chat
                ? new SideTaskCall(temp.Path, Model: "glm-5.4", Name: "walled", Chat: new Typed(["a long one"]).Chat())
                : new SideTaskCall(temp.Path, Prompt: "a long one", Model: "glm-5.4", Name: "walled"),
            Token);

        var directory = LayoutOf(temp, "walled").Directory;
        Assert.Equal(chat ? HarnessExit.Success : HarnessExit.CommandFailed, first.ExitCode);
        Assert.Null(RecordOf(harness, temp, directory)!.Conversation);

        var again = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "go on", Resume: "walled"), Token);

        Assert.Equal((HarnessExit.Success, "side-task 'walled' answered on glm-5.4"), (again.ExitCode, again.Message));
        Assert.Equal(2, stored.Runs.Count);
        Assert.Equal(("go on", (AgentSessionRef?)null), (stored.Runs[1].UserPrompt, stored.Runs[1].Conversation));
        Assert.Equal(
            Carried(1, "a long one", ["iteration 1 of 1:", "too much"]),
            stored.Runs[1].Continuation!.Text!.ReplaceLineEndings("\n"));

        var stream = (await File.ReadAllLinesAsync(Path.Combine(directory, StoredStream.FileName), Token))
            .Select(line => System.Text.Json.JsonSerializer.Deserialize<AgentEvent>(line, JsonStateFile.LineOptions)!)
            .ToList();
        Assert.Equal(AgentCompaction.OutgrewItsContext, Assert.Single(stream.OfType<Compacted>()).Why);

        var began = stream.OfType<SessionStarted>().Last();
        Assert.Equal(new AgentSessionRef(StoredClient.ClientName, "zai", began.SessionId!), RecordOf(harness, temp, directory)!.Conversation);
    }

    /// <summary>
    /// A turn given the compaction that never starts - its provider not serving the model before any answer, though its
    /// session began - says and counts none, and leaves the conversation outgrown: the next message is given the
    /// compaction again, and it is said and counted once, then.
    /// </summary>
    [Fact]
    public async Task ACompactedTurnThatNeverStarted_LeavesTheConversationOutgrown_ForTheNextMessage()
    {
        var (_, temp, service, stored, _) = await RepoAsync();
        using var tree = temp;
        var typed = new Typed(["a long one", "go on", "again"]);
        var outgrows = OutgrowsItsContextOn("a long one");
        stored.Script = async (run, events, token) =>
        {
            if (run.UserPrompt != "go on")
            {
                return await outgrows(run, events, token);
            }

            await events.EmitAsync(new SessionStarted(StoredClient.ClientName, run.Model ?? "glm-5.4", "hash", [], [], HandedConversation: false, Provider: "zai", SessionId: $"c{Guid.NewGuid():N}"));
            return AgentEndings.NotStarted(StoredClient.ClientName, AgentNotStartedBecause.ConfigurationWrong, "the plan does not serve the model", run.Model, run.Mask);
        };

        await service.RunAsync(new SideTaskCall(temp.Path, Model: "glm-5.4", Name: "unserved", Chat: typed.Chat()), Token);

        Assert.Equal(["a long one", "go on", "again"], stored.Runs.Select(run => run.UserPrompt));
        Assert.Equal(((AgentSessionRef?)null, (AgentSessionRef?)null), (stored.Runs[1].Conversation, stored.Runs[2].Conversation));
        Assert.Equal(stored.Runs[1].Continuation?.Text, stored.Runs[2].Continuation?.Text);

        var stream = (await File.ReadAllLinesAsync(Path.Combine(LayoutOf(temp, "unserved").Directory, StoredStream.FileName), Token))
            .Select(line => System.Text.Json.JsonSerializer.Deserialize<AgentEvent>(line, JsonStateFile.LineOptions)!)
            .ToList();
        var said = Assert.Single(stream.OfType<Compacted>());

        Assert.Equal((AgentCompaction.OutgrewItsContext, stream.OfType<SessionStarted>().Last().SessionId), (said.Why, said.Began));
        Assert.True(stream.FindLastIndex(one => one is RunStarted) < stream.IndexOf(said), "said by the third message's run, which began the conversation");
    }

    /// <summary>A side-task's agent may keep where its work stands, a one shot's and a chat's alike: either may be gone on with from its compaction.</summary>
    [Fact]
    public async Task ASideTasksAgent_MayKeepWhereItsWorkStands()
    {
        var (_, temp, service, stored, _) = await RepoAsync();
        using var tree = temp;

        await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "begin", Model: "glm-5.4", Name: "shot"), Token);
        await service.RunAsync(new SideTaskCall(temp.Path, Model: "glm-5.4", Name: "talk", Chat: new Typed(["hello"]).Chat()), Token);

        Assert.Equal([true, true], stored.Runs.Select(run => run.KeepsStanding));
    }

    /// <summary>
    /// A side-task's compaction that gives its oldest message by reference keeps it among the results of the side-task's
    /// own directory, where its read_result reads it: read back by its id with the stored stream gone, never opened again.
    /// Red where the side-task hands the compaction another directory to keep its references in (SideTaskWorking.Reduced's
    /// KeptResults.Of).
    /// </summary>
    [Fact]
    public async Task ASideTasksCompactionReferences_AreKeptInItsOwnDirectory_ReadBackWithNoStreamOpen()
    {
        var (_, temp, service, stored, _) = await RepoAsync();
        using var tree = temp;
        var analysis = string.Concat(Enumerable.Range(0, 250_000 / 10).Select(at => at.ToString("D9", System.Globalization.CultureInfo.InvariantCulture) + " "));
        var typed = new Typed(["analyse", "then", "more", "a long one", "go on"]);
        var outgrows = OutgrowsItsContextOn("a long one");
        stored.Script = (run, events, token) => run.UserPrompt == "analyse" ? StoredClient.Answered(run, events, analysis) : outgrows(run, events, token);

        await service.RunAsync(new SideTaskCall(temp.Path, Model: "glm-5.4", Name: "referenced", Chat: typed.Chat()), Token);

        var id = StoredStream.MessageId(analysis);
        var directory = LayoutOf(temp, "referenced").Directory;

        Assert.Contains($"[a message of 250,000 characters, given whole by read_result with id '{id}']", stored.Runs[^1].Continuation!.Text!, StringComparison.Ordinal);

        File.Delete(Path.Combine(directory, StoredStream.FileName));

        Assert.Contains(analysis[..100], (await KeptResults.Of(new PhysicalFileSystem(FilePermissionsFactory.Create()), directory).ReadAsync(id, 1, Token))!.Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// A one shot's agent is measured, to be asked for a handoff before its conversation is full, and a chat's turn is not, for
    /// its person waits for the answer. A conversation handed off so is gone on with in a new one, from its compaction, which
    /// gives what the agent left. Red where a handed-off conversation is handed on as it is stored.
    /// </summary>
    [Fact]
    public async Task AOneShotNearlyFull_IsHandedOff_AndItsNextMessageGoesOnFromWhatItLeft()
    {
        var (_, temp, service, stored, _) = await RepoAsync();
        using var tree = temp;
        stored.Script = async (run, events, token) =>
        {
            if (run.UserPrompt != "begin")
            {
                return await StoredClient.Answered(run, events, "fresh");
            }

            await StoredClient.SpeakAsync(run, events, "at work");
            await events.EmitAsync(new HandoffAnswered(true, null, "Left: the printer."));
            return AgentEndings.ContextHandedOff("Left: the printer.", null, "nearly full", run.Mask) with { Model = run.Model, Turns = 1 };
        };

        var handed = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "begin", Model: "glm-5.4", Name: "full"), Token);

        // What it left is printed, and the line says how it is gone on with: nothing goes on by itself.
        Assert.Equal(
            (HarnessExit.CommandFailed, "side-task 'full' ended ContextHandedOff: nearly full; --resume full --prompt \"...\" goes on with it in a new conversation"),
            (handed.ExitCode, handed.Message));
        Assert.Equal(["Left: the printer."], handed.Data);

        var document = JsonNode.Parse(Assert.Single((await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "begin", Model: "glm-5.4", Name: "told", Json: true), Token)).Data))!;
        Assert.Equal(("ContextHandedOff", null, "Left: the printer."), ((string?)document["status"], (string?)document["finalText"], (string?)document["handoff"]));
        stored.Runs.RemoveAt(1);

        await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "go on", Resume: "full"), Token);
        await service.RunAsync(new SideTaskCall(temp.Path, Model: "glm-5.4", Name: "talk", Chat: new Typed(["hello"]).Chat()), Token);

        Assert.Equal([true, true, false], stored.Runs.Select(run => run.Fill is not null));
        Assert.Null(stored.Runs[1].Conversation);
        Assert.Contains("What you left for yourself as the conversation before this one ended:" + Environment.NewLine + "Left: the printer.", stored.Runs[1].Continuation!.Text!, StringComparison.Ordinal);
    }

    /// <summary>A stored client's script whose turn on <paramref name="prompt"/> outgrows the model's context, every other answered.</summary>
    private static Func<AgentRun, IAgentEventSink, CancellationToken, Task<AgentRunResult>> OutgrowsItsContextOn(string prompt)
        => async (run, events, _) =>
        {
            if (run.UserPrompt == prompt)
            {
                await StoredClient.SpeakAsync(run, events, "too much");
                return new AgentRunResult(AgentRunStatus.ContextExhausted, Model: run.Model, Error: "the context is full") { Turns = 1 };
            }

            return await StoredClient.Answered(run, events, "fresh");
        };

    /// <summary>
    /// --resume opens a side-task again on what the person set it to run on: begun on a tier, it keeps the tier's later
    /// models as its order - never the model it last ran on named outright - going on with its stored conversation.
    /// </summary>
    [Fact]
    public async Task ResumeOpensItAgain_OnTheTierItWasSetTo_WithTheConversationItStored()
    {
        var (_, temp, service, stored, _) = await RepoAsync();
        using var tree = temp;

        var first = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "begin", Tier: "pair", Name: "again", Efforts: ["high"]), Token);
        Assert.Equal(HarnessExit.Success, first.ExitCode);

        var second = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "go on", Resume: "again"), Token);

        Assert.Equal(HarnessExit.Success, second.ExitCode);
        Assert.Equal(2, stored.Runs.Count);
        Assert.Equal(("narrow-2", "narrow-2"), (stored.Runs[0].Model, stored.Runs[1].Model));
        Assert.Equal(["narrow-1"], stored.Runs[0].Fallback.Select(entry => entry.Model));
        Assert.Equal(["narrow-1"], stored.Runs[1].Fallback.Select(entry => entry.Model));
        Assert.NotNull(stored.Runs[1].Conversation);
        Assert.Equal("go on", stored.Runs[1].UserPrompt);
    }

    /// <summary>
    /// The checkouts a side-task's agent edits besides the main tree: the submodules that tree's index records, and each the
    /// person names with --edit-checkout, kept for the side-task - a --resume adds to them, one on another model too. A
    /// folder that is not below the main tree, or that holds no .git of its own, is refused before anything is written.
    /// </summary>
    [Fact]
    public async Task TheCheckoutsThePersonNames_AreKeptForTheSideTask_BesideTheSubmodulesTheTreeRecords()
    {
        var (harness, temp, service, stored, _) = await RepoAsync();
        using var tree = temp;

        foreach (var at in new[] { "lib", "one", "two" })
        {
            await harness.InitializeGitRepositoryAsync(Directory.CreateDirectory(temp.Combine(at)).FullName, Token);
        }

        Directory.CreateDirectory(temp.Combine("plain"));
        await harness.RunGitAsync(temp.Path, ["update-index", "--add", "--cacheinfo", $"160000,{new string('1', 40)},lib"], Token);

        foreach (var (folder, code, why) in new[] { ("plain", HarnessExit.Refused, "holds no .git of its own"), ("..", HarnessExit.UsageError, "is no folder below the main tree"), (".", HarnessExit.UsageError, "is no folder below the main tree") })
        {
            var refused = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "begin", Model: "glm-5.4", Name: "again") { EditCheckouts = [folder] }, Token);

            Assert.Equal(code, refused.ExitCode);
            Assert.Contains(why, refused.Message, StringComparison.Ordinal);
        }

        Assert.Empty(stored.Runs);
        Assert.False(Directory.Exists(temp.Combine(".side-tasks", "again")));

        Assert.Equal(HarnessExit.Success, (await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "begin", Model: "glm-5.4", Name: "again") { EditCheckouts = ["one", "one"] }, Token)).ExitCode);
        Assert.Equal(HarnessExit.Success, (await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "go on", Resume: "again"), Token)).ExitCode);
        Assert.Equal(HarnessExit.Success, (await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "go on", Resume: "again", Tier: "pair") { EditCheckouts = [temp.Combine("two")] }, Token)).ExitCode);

        Assert.Equal(["lib,one", "lib,one", "lib,one,two"], stored.Runs.Select(run => string.Join(',', run.Ground!.PersonsTree!.Editable)));
    }

    /// <summary>
    /// A submodule whose <c>.git</c> cannot be read - another program holds it - never keeps a side-task from starting, which
    /// may be begun to put that right: it is the main tree's submodule by that tree's own record, and is edited as one. Red
    /// where the reading of it ends the set-up (RecordedSubmodules.ReadAsync).
    /// </summary>
    [Fact]
    public async Task ASubmoduleThatCannotBeRead_KeepsNoSideTaskFromStarting_AndIsTheTreesByItsRecord()
    {
        var unread = new Unopened(".git");
        var (harness, temp, service, stored, _) = await RepoAsync(serviceFiles: new TreeMirrorTests.HeldBy(new HarnessFactory().FileSystem, unread));
        using var tree = temp;
        OrchestrationKit.Write(temp.Path, "lib/.git", "gitdir: ../.git/modules/lib\n");
        await harness.RunGitAsync(temp.Path, ["update-index", "--add", "--cacheinfo", $"160000,{new string('1', 40)},lib"], Token);

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "begin", Model: "glm-5.4"), Token);

        Assert.True(outcome.Succeeded, outcome.Message);
        Assert.True(unread.Refused > 0, "the submodule's .git was asked for");
        Assert.Equal(["lib"], Assert.Single(stored.Runs).Ground!.PersonsTree!.Editable);
    }

    /// <summary>This system's way of acting on held directories, where another program holds every file of the name given.</summary>
    private sealed class Unopened(string held) : PassThroughNative
    {
        public int Refused { get; private set; }

        public override Microsoft.Win32.SafeHandles.SafeFileHandle OpenFile(Microsoft.Win32.SafeHandles.SafeFileHandle parent, string name, string path)
        {
            if (name != held)
            {
                return base.OpenFile(parent, name, path);
            }

            Refused++;
            throw new IOException($"The process cannot access the file '{path}' because it is being used by another process.");
        }
    }

    /// <summary>
    /// A side-task opened again on another provider's model - whose client is handed no conversation of another's -
    /// goes on from the conversation so far, carried in the new conversation's first message; and so does one opened
    /// again on a client that renders its conversations.
    /// </summary>
    [Fact]
    public async Task ResumeOnAnotherProviderOrClient_GoesOnFromTheConversationSoFar()
    {
        var (_, temp, service, stored, rendered) = await RepoAsync();
        using var tree = temp;

        await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "begin here", Model: "glm-5.4", Name: "moved"), Token);
        var other = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "go on there", Resume: "moved", Model: "narrow-1", Efforts: ["high"]), Token);
        var claude = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "and here", Resume: "moved", Model: "claude-sonnet-5-6"), Token);

        Assert.Equal((HarnessExit.Success, HarnessExit.Success), (other.ExitCode, claude.ExitCode));
        Assert.Equal(
            Carried(1, "begin here", ["iteration 1 of 1:", "the answer"]),
            stored.Runs[1].Continuation!.Text!.ReplaceLineEndings("\n"));

        var launch = Assert.Single(rendered.Runs);
        Assert.Equal(
            Carried(2, "begin here", ["iteration 1 of 2:", "the answer", string.Empty, "the engine:", "go on there", string.Empty, "iteration 2 of 2:", "the answer"]),
            launch.Continuation!.Text!.ReplaceLineEndings("\n"));
    }

    /// <summary>
    /// What a later turn's first message carried of the conversation before it is that conversation's, which the
    /// side-task's own stream holds itself: the conversation is carried once, the person's message alone standing for
    /// that turn - never a record nested in the next, growing with every move.
    /// </summary>
    [Fact]
    public async Task TheConversationCarried_IsCarriedOnce_NeverARecordNestedInTheNext()
    {
        var (_, temp, service, stored, rendered) = await RepoAsync();
        using var tree = temp;

        await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "one", Model: "glm-5.4", Name: "carried"), Token);
        await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "two", Resume: "carried", Model: "narrow-1", Efforts: ["high"]), Token);

        foreach (var prompt in new[] { "three", "four", "five" })
        {
            await service.RunAsync(new SideTaskCall(temp.Path, Prompt: prompt, Resume: "carried"), Token);
        }

        var six = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "six", Resume: "carried", Model: "claude-sonnet-5-6"), Token);

        Assert.Equal(HarnessExit.Success, six.ExitCode);
        Assert.Equal(
            Carried(1, "one", ["iteration 1 of 1:", "the answer"]),
            stored.Runs[1].Continuation!.Text!.ReplaceLineEndings("\n"));
        Assert.Null(stored.Runs[1].Conversation);
        Assert.All(stored.Runs.Skip(2), run => Assert.NotNull(run.Conversation));

        // Carried once: the earlier turns reduced, the last three word for word, and no record inside another.
        Assert.Equal(
            string.Join(
                "\n",
                $"{AgentCompaction.SaysWhatItIs}5. Everything up to iteration 2 is reduced to what you wrote and what you called; the last 3 iterations are word for word.",
                string.Empty,
                "The run context and the task, as they were sent:",
                string.Empty,
                "one",
                string.Empty,
                "Reduced, everything up to the last iterations:",
                string.Empty,
                "iteration 1: the answer",
                "the engine:",
                "two",
                "iteration 2: the answer",
                "the engine:",
                "three",
                string.Empty,
                "The last iterations, word for word:",
                string.Empty,
                "iteration 3 of 5:",
                "the answer",
                string.Empty,
                "the engine:",
                "four",
                string.Empty,
                "iteration 4 of 5:",
                "the answer",
                string.Empty,
                "the engine:",
                "five",
                string.Empty,
                "iteration 5 of 5:",
                "the answer",
                string.Empty,
                "The task again:",
                string.Empty,
                "one"),
            Assert.Single(rendered.Runs).Continuation!.Text!.ReplaceLineEndings("\n"));
    }

    /// <summary>--resume naming no side-task is refused saying none were written, and one open in another process is refused naming its records.</summary>
    [Fact]
    public async Task ResumeNamingNoneIsRefused_AndOneOpenInAnotherProcessIsRefused()
    {
        var (_, temp, service, _, _) = await RepoAsync();
        using var tree = temp;

        var none = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Resume: "no-such"), Token);

        Assert.Equal(HarnessExit.Refused, none.ExitCode);
        Assert.Equal("side-task 'no-such' names no side-task of this repository: list-side-tasks lists them. Nothing was changed.", none.Message);
        Assert.Equal([SideTaskService.NoRecords], none.Details);

        await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "open me", Model: "glm-5.4", Name: "held"), Token);
        HeldElsewhere(temp, "held");

        var held = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "again", Model: "glm-5.4", Resume: "held", Json: true), Token);

        Assert.Equal(HarnessExit.Refused, held.ExitCode);
        Assert.Equal($"side-task 'held' is open in another process (process {Environment.ProcessId}); end its chat there, or wait for it to leave. Nothing was changed.", held.Message);
        Assert.Equal([$"Records: {LayoutOf(temp, "held").Directory}"], held.Details);

        var document = JsonNode.Parse(Assert.Single(held.Data))!.AsObject();
        Assert.Equal(("held", LayoutOf(temp, "held").Directory), ((string?)document["task"], (string?)document["records"]));
    }

    /// <summary>
    /// run-side-task --resume sweeps what a side-task's gone process left running once every refusal of the command, of the
    /// claim and of the set-up has passed, right before its work's first write, so a refused run ends nothing and removes no
    /// record, as its "Nothing was changed." says: one open in another process is refused at its claim, and one naming a
    /// model no provider serves at its set-up (12), its owner given back; the record a sweep would have said is neither said
    /// nor touched. Red where the run sweeps before it claims the side-task (SideTaskService.RunAsync), or at the claim, before
    /// the set-up (SideTaskOwner.ClaimAgain's taking).
    /// </summary>
    /// <param name="refusing">What refuses the run.</param>
    [Theory]
    [InlineData("a live owner")]
    [InlineData("a model no provider serves")]
    public async Task ARunRefusedAtItsClaimOrItsSetUp_SweepsNothing_AsItsNothingWasChangedSays(string refusing)
    {
        var (harness, temp, service, _, _) = await RepoAsync();
        using var tree = temp;

        _ = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "open me", Model: "glm-5.4", Name: "held"), Token);

        if (refusing == "a live owner")
        {
            HeldElsewhere(temp, "held");
        }

        var layout = LayoutOf(temp, "held");
        var record = DssHarness.Core.Orchestration.OrchestratorLayout.ChildFile(layout.Directory, 7);
        const string kept = """{ "session": 0, "started": "1", "program": "p", "owner": { "machine": "m", "processId": 1 } }""";

        Directory.CreateDirectory(DssHarness.Core.Orchestration.OrchestratorLayout.ChildrenDirectory(layout.Directory));
        File.WriteAllText(record, kept);

        var held = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "again", Model: refusing == "a live owner" ? "glm-5.4" : "no-such-model", Resume: "held"), Token);

        Assert.Equal(
            refusing == "a live owner"
                ? (HarnessExit.Refused, $"side-task 'held' is open in another process (process {Environment.ProcessId}); end its chat there, or wait for it to leave. Nothing was changed.")
                : (HarnessExit.ConfigInvalid, "the side-task names model 'no-such-model', which no provider of the configuration serves; list-agent-providers lists them"),
            (held.ExitCode, held.Message));
        Assert.DoesNotContain(ChildSessionsTests.Lines(harness.StandardError), line => line.Contains($"'{record}'", StringComparison.Ordinal));
        Assert.Equal(kept, File.ReadAllText(record));

        // Refused at its set-up, the side-task's owner was given back: none holds it.
        Assert.Equal(refusing == "a live owner", File.Exists(layout.OwnerFile));
    }

    /// <summary>
    /// run-side-task --resume whose sweep keeps a record because the session it names holds this very process is refused
    /// (13) in the sweep's words, nothing of its work begun: its owner given back and the isolation its set-up made let go,
    /// once each - never a side-task left claimed by this process, nor an isolation's place left behind - and the record
    /// kept, for a command run from outside it. Linux's and macOS's: Windows ends nothing a record names, and says such a
    /// record and leaves it (WhatAGoneProcessOfASideTaskLeftRunning_IsEndedByItsNextRun_BeforeAnythingRuns_AndByTheListing).
    /// Red where the sweep's refusal leaves the owner written or the isolation held (SideTaskService.AgainAsync).
    /// </summary>
    [Fact]
    public async Task AResumeWhoseSweepKeepsARecordHoldingThisProcess_IsRefused_ItsOwnerGivenBack_ItsIsolationLetGo()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "nothing there ends a recorded session: a record found is said and left, which WhatAGoneProcessOfASideTaskLeftRunning_IsEndedByItsNextRun_BeforeAnythingRuns_AndByTheListing holds.");

        var released = 0;
        var (harness, temp, service, _, _) = await RepoAsync(isolation: new TestIsolation((_, _) => new DssHarness.Core.Agents.Isolation.LaunchIsolation("required", new PassThroughMechanism("bubblewrap", "0.9.0"), null, null) { ClaudeCode = IsolationProfile.Nothing, Release = () => released++ }));
        using var tree = temp;

        _ = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "open me", Model: "claude-sonnet-5-6", Name: "held"), Token);

        var first = released;
        var layout = LayoutOf(temp, "held");
        var here = Environment.ProcessId;
        var record = DssHarness.Core.Orchestration.OrchestratorLayout.ChildFile(layout.Directory, here);

        // The session this very process is in, its leader this process as it started, left by a process of the side-task
        // that has gone: the sweep would end it, and refuses before anything is read or signalled.
        Directory.CreateDirectory(DssHarness.Core.Orchestration.OrchestratorLayout.ChildrenDirectory(layout.Directory));
        File.WriteAllText(record, new JsonObject
        {
            ["session"] = here,
            ["started"] = harness.Identity.StampOf(here),
            ["program"] = "p",
            ["owner"] = new JsonObject { ["machine"] = harness.Identity.CurrentMachine, ["processId"] = ChildSessionsTests.NoProcess - 1 },
        }.ToJsonString());
        var kept = File.ReadAllText(record);

        var held = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "again", Model: "claude-sonnet-5-6", Resume: "held"), Token);

        Assert.Equal(
            (HarnessExit.Refused, $"side-task 'held' was not opened: '{record}' records session {here}, which holds this very process (pid {here}), and its work inside it "
                + $"would be ended with it by the next command run from outside. Run {SideTaskService.RunCommand} from outside it. Nothing was changed.", 1),
            (held.ExitCode, held.Message, released - first));
        Assert.Equal([$"Records: {layout.Directory}"], held.Details);
        Assert.False(File.Exists(layout.OwnerFile), $"the side-task is still claimed: '{layout.OwnerFile}'");
        Assert.Equal(kept, File.ReadAllText(record));
    }

    /// <summary>
    /// A side-task whose sweep raises a defect - a listing of its records' children that breaks, at the claim of a new one
    /// the person named or at the opening again of one - raises the defect as it came, nothing of its work begun: the
    /// isolation its set-up made let go once, and, opened again, its owner given back - never a side-task left claimed by
    /// this process, nor an isolation's place left behind, by a command a defect ended. Every system's: the sweep lists
    /// before it ends anything. Red where the claim's raise, or the sweep's, goes out of the command without its way out
    /// (SideTaskService.NewAsync, AgainAsync, Raising).
    /// </summary>
    /// <param name="where">Where the sweep raises: the claim of a new side-task, or the opening again of one.</param>
    [Theory]
    [InlineData("new")]
    [InlineData("again")]
    public async Task ASideTaskWhoseSweepRaisesADefect_RaisesItAsItCame_ItsIsolationLetGoOnce_ItsOwnerGivenBack(string where)
    {
        var defect = new InvalidOperationException("the listing broke");
        var released = 0;
        var files = new SideTasksUnseen(defect);
        var (_, temp, service, _, _) = await RepoAsync(
            isolation: new TestIsolation((_, _) => new DssHarness.Core.Agents.Isolation.LaunchIsolation("required", new PassThroughMechanism("bubblewrap", "0.9.0"), null, null) { ClaudeCode = IsolationProfile.Nothing, Release = () => released++ }),
            children: made => made.SessionsOver(files));
        using var tree = temp;
        var layout = LayoutOf(temp, "swept");

        if (where == "again")
        {
            Assert.Equal(HarnessExit.Success, (await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "open me", Model: "claude-sonnet-5-6", Name: "swept"), Token)).ExitCode);
        }

        // The directory a process of the side-task keeps its children's records in, there to be listed.
        var children = DssHarness.Core.Orchestration.OrchestratorLayout.ChildrenDirectory(layout.Directory);
        Directory.CreateDirectory(children);
        files.Root = children;
        var first = released;
        var call = where == "again"
            ? new SideTaskCall(temp.Path, Prompt: "again", Model: "claude-sonnet-5-6", Resume: "swept")
            : new SideTaskCall(temp.Path, Prompt: "open me", Model: "claude-sonnet-5-6", Name: "swept");

        var raised = await Assert.ThrowsAsync<InvalidOperationException>(() => service.RunAsync(call, Token));

        Assert.Same(defect, raised);
        Assert.Equal(1, released - first);
        Assert.False(File.Exists(layout.OwnerFile), $"the side-task is still claimed: '{layout.OwnerFile}'");
    }

    /// <summary>
    /// An owner file that does not read as an owner - one holding null - is refused, never read as no owner and claimed
    /// over, saying what holds there and what to do: the side-task is left as it is, its records named.
    /// </summary>
    [Fact]
    public async Task AnOwnerThatDoesNotReadAsOne_IsRefused_NeverClaimedOver()
    {
        var (_, temp, service, stored, _) = await RepoAsync();
        using var tree = temp;

        await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "open me", Model: "glm-5.4", Name: "unread"), Token);
        var owner = LayoutOf(temp, "unread").OwnerFile;
        File.WriteAllText(owner, "null");

        var again = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "again", Resume: "unread"), Token);

        Assert.Equal(HarnessExit.Refused, again.ExitCode);
        Assert.Equal(
            $"side-task 'unread' was not claimed: its owner '{owner}' does not read, and every claim of side-task 'unread' is refused while it stays so - once the process that wrote it has ended, removing it lets side-task 'unread' be claimed again: '{owner}' is {SideTaskOwner.OwnerKind}, and does not read as one: it holds null. Nothing was changed: a record is never guessed at.",
            again.Message);
        Assert.Equal([$"Records: {LayoutOf(temp, "unread").Directory}"], again.Details);
        Assert.Single(stored.Runs);
        Assert.Equal("null", File.ReadAllText(owner));
    }

    /// <summary>
    /// A file system whose reads of a file named <see cref="Named"/> - a side-task's record (<see cref="SideTaskLayout.TaskFileName"/>)
    /// unless another is named - meet <see cref="Failure"/>, where it is set.
    /// </summary>
    private sealed class RecordsUnread() : PassThroughFileSystem(new PhysicalFileSystem(FilePermissionsFactory.Create()))
    {
        /// <summary>The name of the file whose reads fail.</summary>
        public string Named { get; init; } = SideTaskLayout.TaskFileName;

        /// <summary>What a read of the file meets; null where it is read.</summary>
        public Exception? Failure { get; set; }

        public override Stream OpenRead(string path)
        {
            if (Failure is { } failure && string.Equals(Path.GetFileName(path), Named, StringComparison.Ordinal))
            {
                throw failure;
            }

            return base.OpenRead(path);
        }
    }

    /// <summary>
    /// A side-task opened again whose record cannot be read - another program holds it - is not opened: it ends failed (16)
    /// in the failure's own words, never as a defect of this tool's, its records named and left as they were. Red where the
    /// claim's catch takes a refusal alone (AgainAsync).
    /// </summary>
    [Fact]
    public async Task ASideTaskOpenedAgainWhoseRecordCannotBeRead_EndsFailedInTheFailuresWords_ItsRecordsNamed()
    {
        const string Held = "The process cannot access the file because it is being used by another process.";
        var files = new RecordsUnread();
        var (_, temp, service, stored, _) = await RepoAsync(serviceFiles: files);
        using var tree = temp;
        Assert.Equal(HarnessExit.Success, (await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "open me", Model: "glm-5.4", Name: "held"), Token)).ExitCode);
        files.Failure = new IOException(Held);

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "again", Resume: "held"), Token);

        Assert.Equal((HarnessExit.FileFailed, Held), (outcome.ExitCode, outcome.Message));
        Assert.Equal([$"Records: {LayoutOf(temp, "held").Directory}"], outcome.Details ?? []);
        Assert.Single(stored.Runs);
    }

    /// <summary>A file system whose writes of a side-task's record (<see cref="SideTaskLayout.TaskFileName"/>) meet <see cref="RecordFailure"/>, where it is set.</summary>
    private sealed class ClaimsUnmade() : PassThroughFileSystem(new PhysicalFileSystem(FilePermissionsFactory.Create()))
    {
        /// <summary>What a write of a side-task's record meets; null where it is written.</summary>
        public Exception? RecordFailure { get; set; }

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (RecordFailure is { } failure && string.Equals(Path.GetFileName(path), SideTaskLayout.TaskFileName, StringComparison.Ordinal))
            {
                throw failure;
            }

            base.WriteAtomic(path, write, cancellationToken);
        }
    }

    /// <summary>
    /// A new side-task whose claim cannot make its first record - a full disk - or its directory - a file stands where it
    /// would be - is not begun: it ends failed (16) in the failure's own words, never as a defect of this tool's, the
    /// directory named where it stands and no records said written where it does not, the owner the claim wrote given
    /// back, so the same name is claimed once the failure is gone, and the isolation its set-up made let go once, whatever
    /// the claim came to. Red where the new side-task's claim takes a refusal alone (NewAsync), the claim keeps its owner
    /// past a failure after it (SideTaskOwner.ClaimNew), or a claim that made the directory answers without letting the
    /// isolation go (NewAsync).
    /// </summary>
    /// <param name="record">Whether the first record cannot be written; else the directory cannot be made.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ANewSideTaskWhoseClaimCannotMakeItsRecords_EndsFailedInTheFailuresWords_ItsOwnerGivenBack(bool record)
    {
        const string Full = "There is not enough space on the disk.";
        var files = new ClaimsUnmade();
        var released = 0;
        var (harness, temp, service, stored, _) = await RepoAsync(
            serviceFiles: files,
            isolation: new TestIsolation((_, _) => new DssHarness.Core.Agents.Isolation.LaunchIsolation("required", new PassThroughMechanism("bubblewrap", "0.9.0"), null, null) { ClaudeCode = IsolationProfile.Nothing, Release = () => released++ }));
        using var tree = temp;
        var layout = LayoutOf(temp, "unmade");
        files.RecordFailure = record ? new IOException(Full) : null;

        if (!record)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(layout.Directory)!);
            File.WriteAllText(layout.Directory, "a stray file\n");
        }

        // What making the directory over the stray file meets, in the platform's own words.
        var why = record ? Full : Assert.ThrowsAny<IOException>(() => Directory.CreateDirectory(layout.Directory)).Message;

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "open me", Model: "claude-sonnet-5-6", Name: "unmade"), Token);

        Assert.Equal((HarnessExit.FileFailed, why), (outcome.ExitCode, outcome.Message));
        Assert.Equal([record ? $"Records: {layout.Directory}" : SideTaskService.NoRecords], outcome.Details ?? []);
        Assert.Equal((0, false, 1), (stored.Runs.Count, File.Exists(layout.OwnerFile), released));

        files.RecordFailure = null;

        if (!record)
        {
            File.Delete(layout.Directory);
        }

        var claimed = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "open me", Model: "claude-sonnet-5-6", Name: "unmade"), Token);

        Assert.Equal(HarnessExit.Success, claimed.ExitCode);
        Assert.Equal("unmade", RecordOf(harness, temp, layout.Directory)!.Name);
    }

    /// <summary>
    /// A new side-task whose derived name took a suffix - another began in the same second with the same words - and whose
    /// first record then cannot be written - a full disk - ends failed (16) in the failure's own words, naming the records
    /// of the name it took, suffix and all, in its text and its document, never the other side-task's, and its owner given
    /// back. Red where the claim's catch names the records of the name asked (NewAsync), or the claim raises without what
    /// it came to (SideTaskOwner.ClaimNew).
    /// </summary>
    [Fact]
    public async Task ADerivedNameThatTookASuffix_WhoseFirstRecordCannotBeWritten_NamesItsOwnRecords()
    {
        const string Full = "There is not enough space on the disk.";
        var clock = new ManualClock();
        var files = new ClaimsUnmade();
        var (_, temp, service, stored, _) = await RepoAsync(clock, serviceFiles: files);
        using var tree = temp;
        Assert.Equal(HarnessExit.Success, (await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "Hello there, agent!", Model: "glm-5.4"), Token)).ExitCode);
        files.RecordFailure = new IOException(Full);

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "Hello there, agent!", Model: "glm-5.4", Json: true), Token);

        var name = clock.GetUtcNow().LocalDateTime.ToString("yyyy-MM-dd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + "-hello-there-agent-2";
        var layout = LayoutOf(temp, name);
        Assert.Equal((HarnessExit.FileFailed, Full), (outcome.ExitCode, outcome.Message));
        Assert.Equal([$"Records: {layout.Directory}"], outcome.Details ?? []);
        Assert.Equal((1, false), (stored.Runs.Count, File.Exists(layout.OwnerFile)));

        var document = JsonNode.Parse(Assert.Single(outcome.Data))!.AsObject();
        Assert.Equal((Full, name, layout.Directory), ((string?)document["summary"], (string?)document["task"], (string?)document["records"]));
    }

    /// <summary>
    /// A new side-task whose side-tasks' directory this user cannot look in - named or derived - ends failed (16) in the
    /// failure's own words, saying no records were written: the look at the records there are takes the failure, never
    /// raising it in the claim's place. Red where the claim's catch looks with a look that raises (NewAsync, SideTaskService.Stands).
    /// </summary>
    /// <param name="named">Whether the person named the side-task; else its name is derived.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASideTasksDirectoryThisUserCannotLookIn_EndsFailedInItsWords_NoRecordsWritten(bool named)
    {
        const string Denied = "Access to the path is denied.";
        var files = new SideTasksUnseen(new UnauthorizedAccessException(Denied));
        var (_, temp, service, stored, _) = await RepoAsync(serviceFiles: files);
        using var tree = temp;
        files.Root = LayoutOf(temp, "unseen").Root;

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "open me", Model: "glm-5.4", Name: named ? "unseen" : null), Token);

        Assert.Equal((HarnessExit.FileFailed, Denied), (outcome.ExitCode, outcome.Message));
        Assert.Equal([SideTaskService.NoRecords], outcome.Details ?? []);
        Assert.Empty(stored.Runs);
    }

    /// <summary>A file system whose looks inside <see cref="Root"/> - and its listings of it - meet <paramref name="failure"/>, once it is set.</summary>
    private sealed class SideTasksUnseen(Exception failure) : PassThroughFileSystem(new PhysicalFileSystem(FilePermissionsFactory.Create()))
    {
        /// <summary>The directory nothing inside is seen; null where everything is.</summary>
        public string? Root { get; set; }

        public override PathKind KindOf(string path)
            => Inside(path) ? throw failure : base.KindOf(path);

        public override IEnumerable<string> EnumerateDirectories(string path)
            => Root is not null && string.Equals(path, Root, StringComparison.Ordinal) ? throw failure : base.EnumerateDirectories(path);

        public override IEnumerable<string> EnumerateFiles(string path, bool recursive)
            => Root is not null && string.Equals(path, Root, StringComparison.Ordinal) ? throw failure : base.EnumerateFiles(path, recursive);

        /// <summary>Whether <paramref name="path"/> is inside <see cref="Root"/>.</summary>
        private bool Inside(string path)
            => Root is not null && path.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    /// <summary>A loader whose loads of the repository's context meet <see cref="Failure"/>, where it is set, and are <paramref name="inner"/>'s otherwise.</summary>
    private sealed class ConfigUnread(DssHarness.Core.Repository.IHarnessContextLoader inner) : DssHarness.Core.Repository.IHarnessContextLoader
    {
        /// <summary>What a load meets; null where it loads.</summary>
        public Exception? Failure { get; set; }

        public Task<DssHarness.Core.Repository.HarnessContext> LoadAsync(string startDirectory, CancellationToken cancellationToken = default)
            => Failure is { } failure ? Task.FromException<DssHarness.Core.Repository.HarnessContext>(failure) : inner.LoadAsync(startDirectory, cancellationToken);

        public Task<DssHarness.Core.Repository.HarnessContext> LoadAtAsync(string startDirectory, DssHarness.Core.Repository.CommittedHarness? committed, CancellationToken cancellationToken = default)
            => inner.LoadAtAsync(startDirectory, committed, cancellationToken);

        public DssHarness.Core.Repository.HarnessContext ForCopy(DssHarness.Core.Repository.HarnessContext of, string copy) => inner.ForCopy(of, copy);

        public Task<string> RepositoryOfAsync(DssHarness.Core.Repository.HarnessContext context, CancellationToken cancellationToken = default)
            => inner.RepositoryOfAsync(context, cancellationToken);
    }

    /// <summary>
    /// The side-tasks' listing whose configuration cannot be read - another program holds it - lists nothing: it ends failed
    /// (16) in the failure's own words, never as a defect of this tool's, as a side-task's own start does. Red where the
    /// listing's load takes a refusal alone (ListAsync).
    /// </summary>
    [Fact]
    public async Task AListingWhoseConfigurationCannotBeRead_EndsFailedInTheFailuresWords()
    {
        const string Held = "The process cannot access the file because it is being used by another process.";
        ConfigUnread? unread = null;
        var (_, temp, service, _, _) = await RepoAsync(loader: inner => unread = new ConfigUnread(inner));
        using var tree = temp;
        unread!.Failure = new IOException(Held);

        var outcome = await service.ListAsync(temp.Path, json: false, Token);

        Assert.Equal((HarnessExit.FileFailed, Held), (outcome.ExitCode, outcome.Message));
        Assert.Empty(outcome.Details ?? []);
    }

    /// <summary>
    /// A side-task whose configuration cannot be read - another program holds it - is not begun: it ends failed (16) in the
    /// failure's own words, never as a defect of this tool's, no records said written, for nothing of it was. Red where the
    /// side-task's load takes a refusal alone (SideTaskService.RunAsync).
    /// </summary>
    [Fact]
    public async Task ASideTaskWhoseConfigurationCannotBeRead_EndsFailedInTheFailuresWords_NoRecordsWritten()
    {
        const string Held = "The process cannot access the file because it is being used by another process.";
        ConfigUnread? unread = null;
        var (_, temp, service, stored, _) = await RepoAsync(loader: inner => unread = new ConfigUnread(inner));
        using var tree = temp;
        unread!.Failure = new IOException(Held);

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "unloaded"), Token);

        Assert.Equal((HarnessExit.FileFailed, Held), (outcome.ExitCode, outcome.Message));
        Assert.Equal([SideTaskService.NoRecords], outcome.Details ?? []);
        Assert.Empty(stored.Runs);
        Assert.False(Directory.Exists(LayoutOf(temp, "unloaded").Directory));
    }

    /// <summary>
    /// The side-tasks' listing that meets a record it cannot read - another program holds it - names that side-task in the
    /// failure's own words, never as a defect of this tool's, and to be looked at again, never removed; it ends failed (16),
    /// naming where the side-tasks' records are. Red where the
    /// listing's walk takes a refusal alone (SideTaskService.ListAsync).
    /// </summary>
    [Fact]
    public async Task AListingThatMeetsARecordItCannotRead_EndsFailedInTheFailuresWords_TheRecordsNamed()
    {
        const string Held = "The process cannot access the file because it is being used by another process.";
        var files = new RecordsUnread();
        var (_, temp, service, _, _) = await RepoAsync(serviceFiles: files);
        using var tree = temp;
        Assert.Equal(HarnessExit.Success, (await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "list me", Model: "glm-5.4", Name: "held"), Token)).ExitCode);
        files.Failure = new IOException(Held);

        var outcome = await service.ListAsync(temp.Path, json: false, Token);

        Assert.Equal((HarnessExit.FileFailed, "0 side-task(s) listed; 1 side-task(s) could not be read: 'held'"), (outcome.ExitCode, outcome.Message));
        Assert.Equal(
            [
                $"held  unreadable: {Held} Next: it could not be read just now, as while another program holds it: {OrchestrationReports.Line(SideTaskService.ListCommand)} looks at it again",
                $"Records: {Path.GetDirectoryName(LayoutOf(temp, "held").Directory)}",
            ],
            outcome.Details ?? []);
    }

    /// <summary>
    /// A side-task whose set-up cannot read what each key spent - balanceKeyUsage on, the record held by another program -
    /// is not begun: it ends failed (16) in the failure's own words, never as a defect of this tool's, no records said
    /// written and no launch begun. Red where the set-up takes a refusal alone (SideTaskService.SetUpAsync).
    /// </summary>
    [Fact]
    public async Task ASideTaskWhoseSetUpCannotReadWhatItsKeysSpent_EndsFailedInTheFailuresWords_NoRecordsWritten()
    {
        const string Held = "The process cannot access the file because it is being used by another process.";
        var week = Path.GetFileName(AgentKeySpend.FileOf(new(Path.GetTempPath(), Path.GetTempPath()), DateTimeOffset.UtcNow));
        var files = new RecordsUnread { Named = week };
        var (_, temp, service, stored, _) = await RepoAsync(serviceFiles: files, balanceKeyUsage: true);
        using var tree = temp;
        OrchestrationKit.Write(temp.Path, Path.Combine(DssHarness.Core.Repository.HarnessLayout.OrchestratorsDirectoryName, AgentKeySpend.DirectoryName, week), "");
        files.Failure = new IOException(Held);

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "unspent"), Token);

        Assert.Equal((HarnessExit.FileFailed, Held), (outcome.ExitCode, outcome.Message));
        Assert.Equal([SideTaskService.NoRecords], outcome.Details ?? []);
        Assert.Empty(stored.Runs);
    }

    /// <summary>
    /// A side-task stopped while its own graph is opened, before any work of it began, ends stopped (130) with its records
    /// named, and its record ended - never left open as it was claimed. Red where the stop leaves the record as it stood
    /// (WorkAsync).
    /// </summary>
    [Fact]
    public async Task ASideTaskStoppedWhileItsGraphOpens_EndsStopped_ItsRecordEnded()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var (harness, temp, service, stored, _) = await RepoAsync(graphs: _ => new UnopenableGraph(new OperationCanceledException(stop.Token), syncing: stop.Cancel));
        using var tree = temp;

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "stopped-graph"), stop.Token);

        var directory = LayoutOf(temp, "stopped-graph").Directory;
        Assert.Equal(
            (HarnessExit.Cancelled, "side-task 'stopped-graph' was stopped where it stood; its records hold what it did, and --resume stopped-graph opens it again."),
            (outcome.ExitCode, outcome.Message));
        Assert.Equal([$"Records: {directory}"], outcome.Details ?? []);
        Assert.Empty(stored.Runs);
        Assert.Equal(SideTaskStatus.Ended, RecordOf(harness, temp, directory)!.Status);
    }

    /// <summary>
    /// A side-task stopped while its own graph is opened, as the opening met a place it cannot see past beside the stop, ends
    /// stopped (130) in the stop's own words with --resume, the place's refusal said after them, its records named and its
    /// record ended - the stop's catch answering it, never taken as the place. Red where a stop beside a place is taken as
    /// the place (KnownCauses.UnplacedOrPlace).
    /// </summary>
    [Fact]
    public async Task ASideTaskStoppedBesideAPlaceAsItsGraphOpens_EndsStopped_ThePlaceSaidAfter()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var place = new UntoldPathException(Path.Combine(Path.GetTempPath(), "c.cs"), Path.GetTempPath(), "is a directory this process may not look in");
        var (harness, temp, service, stored, _) = await RepoAsync(graphs: _ => new UnopenableGraph(KnownCauses.BesideFailure(new OperationCanceledException(stop.Token), place), syncing: stop.Cancel));
        using var tree = temp;

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "stopped-place"), stop.Token);

        var directory = LayoutOf(temp, "stopped-place").Directory;
        Assert.Equal(
            (HarnessExit.Cancelled, $"side-task 'stopped-place' was stopped where it stood; its records hold what it did, and --resume stopped-place opens it again. Then, met beside it: {KnownCauses.Refusal(place).Message}"),
            (outcome.ExitCode, outcome.Message));
        Assert.Equal([$"Records: {directory}"], outcome.Details ?? []);
        Assert.Empty(stored.Runs);
        Assert.Equal(SideTaskStatus.Ended, RecordOf(harness, temp, directory)!.Status);
    }

    /// <summary>
    /// A side-task whose graph raises a defect as it is opened, before any work of it began, raises the defect as it came,
    /// its record ended - never left open as it was claimed - and its claim given back. Red where only a refusal or a stop
    /// there ends the record (WorkAsync).
    /// </summary>
    [Fact]
    public async Task ASideTaskWhoseGraphRaisesADefectAsItOpens_EndsItsRecord()
    {
        var broke = new InvalidOperationException("the graph broke as it opened");
        var (harness, temp, service, stored, _) = await RepoAsync(graphs: _ => new UnopenableGraph(broke));
        using var tree = temp;

        var raised = await Assert.ThrowsAsync<InvalidOperationException>(() => service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "broken-graph"), Token));

        var layout = LayoutOf(temp, "broken-graph");
        Assert.Same(broke, raised);
        Assert.Empty(stored.Runs);
        Assert.Equal((SideTaskStatus.Ended, false), (RecordOf(harness, temp, layout.Directory)!.Status, File.Exists(layout.OwnerFile)));
    }

    /// <summary>
    /// A side-task refused while its graph opens - a place it cannot see past - before any work of it began, whose record
    /// cannot be ended - a file another program holds - is refused in the place's refusal, the record's failure said once
    /// beside it, in the code they come to (13), the place carried, its records named; a defect there is raised with the
    /// record's failure beside it, read as the defect it is; and one the command's stop ended there ends stopped (130) in the
    /// stop's own words, the record's failure said after them. Red where the record's end replaces what ended the work, or
    /// is left unsaid (SideTaskService.Unbegun).
    /// </summary>
    /// <param name="how">How the graph's opening ends: a place it cannot see past, a defect, or the command's stop.</param>
    [Theory]
    [InlineData("place")]
    [InlineData("defect")]
    [InlineData("stop")]
    public async Task ASideTaskEndedBeforeItsWorkBeganWhoseRecordCannotBeEnded_SaysItBesideTheEnd(string how)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var place = new UntoldPathException(Path.Combine(Path.GetTempPath(), "c.cs"), Path.GetTempPath(), "is a directory this process may not look in");
        Exception ending = how switch
        {
            "defect" => new InvalidOperationException("the graph broke as it opened"),
            "stop" => new OperationCanceledException(stop.Token),
            _ => place,
        };
        var results = new ResultsUnwritten { EndedFailure = new IOException(Held) };
        var (harness, temp, service, stored, _) = await RepoAsync(graphs: _ => new UnopenableGraph(ending, syncing: how == "stop" ? stop.Cancel : null), serviceFiles: results);
        using var tree = temp;
        var layout = LayoutOf(temp, "unended");

        if (how == "stop")
        {
            var stopped = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "unended"), stop.Token);
            Assert.Equal(
                (HarnessExit.Cancelled, $"side-task 'unended' was stopped where it stood; its records hold what it did, and --resume unended opens it again. Then, met beside it: {Held}"),
                (stopped.ExitCode, stopped.Message));
            Assert.Equal($"Records: {layout.Directory}", stopped.Details![^1]);
        }
        else if (how == "defect")
        {
            var raised = await Assert.ThrowsAsync<AggregateException>(() => service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "unended"), Token));
            Assert.Equal([ending.Message, Held], raised.InnerExceptions.Select(inner => inner.Message));
            Assert.Same(ending, raised.InnerExceptions[0]);
            Assert.True(KnownCauses.MeaningAmong(raised).Defect);
        }
        else
        {
            var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "unended"), Token);
            Assert.Equal((HarnessExit.Refused, KnownCauses.BesideFailure(place, new IOException(Held)).Message, place), (outcome.ExitCode, outcome.Message, outcome.Untold));
            Assert.Equal($"Records: {layout.Directory}", outcome.Details![^1]);
        }

        Assert.Empty(stored.Runs);
        Assert.Equal((SideTaskStatus.Open, false), (RecordOf(harness, temp, layout.Directory)!.Status, File.Exists(layout.OwnerFile)));
    }

    /// <summary>
    /// A file system whose writes of a run's result (<see cref="AgentRunner.ResultFileName"/>) meet <see cref="Failure"/>,
    /// whose writes of a side-task's record (<see cref="SideTaskLayout.TaskFileName"/>) that holds a turn - every one once
    /// the side-task has worked, as a disk that filled after its claim - meet <see cref="RecordFailure"/>, and whose writes of
    /// one that ends it meet <see cref="EndedFailure"/>, where they are set: each write a failure of its own in those words,
    /// as a real disk raises a fresh one for every write it refuses.
    /// </summary>
    private sealed class ResultsUnwritten() : PassThroughFileSystem(new PhysicalFileSystem(FilePermissionsFactory.Create()))
    {
        /// <summary>What a write of a run's result meets; null where it is written.</summary>
        public Exception? Failure { get; set; }

        /// <summary>What a write of a side-task's record holding a turn meets; null where it is written.</summary>
        public Exception? RecordFailure { get; set; }

        /// <summary>What a write of a side-task's record that ends it meets; null where it is written.</summary>
        public Exception? EndedFailure { get; set; }

        /// <summary>Whether <see cref="EndedFailure"/> is met as a defect - a fault no file failure is - rather than as a failure of the file's.</summary>
        public bool EndedDefect { get; set; }

        /// <summary>What a removal of a side-task's owner meets - it given back as its work ends; null where it is removed.</summary>
        public Exception? OwnerFailure { get; set; }

        /// <summary>What an opening of a side-task's log of turns to append to meets; null where it opens.</summary>
        public Exception? LogFailure { get; set; }

        public override IAppendFile OpenForAppend(string path)
        {
            if (LogFailure is { } unopened && string.Equals(Path.GetFileName(path), SideTaskLayout.TurnsFileName, StringComparison.Ordinal))
            {
                throw new IOException(unopened.Message);
            }

            return base.OpenForAppend(path);
        }

        public override void DeleteFile(string path)
        {
            if (OwnerFailure is { } unreleased && Path.GetFileName(path).EndsWith(SideTaskLayout.OwnerSuffix, StringComparison.Ordinal))
            {
                throw new IOException(unreleased.Message);
            }

            base.DeleteFile(path);
        }

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (Failure is { } failure && string.Equals(Path.GetFileName(path), AgentRunner.ResultFileName, StringComparison.Ordinal))
            {
                throw new IOException(failure.Message);
            }

            if (RecordFailure is { } unkept && string.Equals(Path.GetFileName(path), SideTaskLayout.TaskFileName, StringComparison.Ordinal) && Turned(write))
            {
                throw new IOException(unkept.Message);
            }

            if (EndedFailure is { } unended && string.Equals(Path.GetFileName(path), SideTaskLayout.TaskFileName, StringComparison.Ordinal) && Read(write)?["status"]?.ToString() == nameof(SideTaskStatus.Ended))
            {
                throw EndedDefect ? new InvalidOperationException(unended.Message) : new IOException(unended.Message);
            }

            base.WriteAtomic(path, write, cancellationToken);
        }

        /// <summary>Whether the record <paramref name="write"/> writes holds a turn.</summary>
        private static bool Turned(Action<Stream> write) => (int?)Read(write)?["turnsKept"]?["turns"] > 0;

        /// <summary>The record <paramref name="write"/> writes.</summary>
        private static JsonNode? Read(Action<Stream> write)
        {
            using var held = new MemoryStream();
            write(held);
            return JsonNode.Parse(held.ToArray());
        }
    }

    /// <summary>What a side-task's record that another program holds meets as it is written.</summary>
    private const string Held = "The process cannot access the file because it is being used by another process.";

    /// <summary>
    /// A one shot whose run's result cannot be written - a full disk - ends failed (16) in the failure's own words, never as
    /// a defect of this tool's, its records named, its document and its record holding what the run told it did before it
    /// raised, and its record ended. Where its own record cannot be written either, each failure is said once, in order - the
    /// result's, then the record's, which its keeping of the turn and its ending both met - and the document still holds what
    /// the run did. Red where the one shot lets a file failure through (OneShotAsync), where the answer gives it a defect's
    /// code (KnownCauses.PartWay), where a run whose result cannot be written tells no one what it did
    /// (AgentRunner.RunAsync), where a record that cannot be kept takes the place of what the turn raised (TriedAsync) or
    /// of the one shot's answer (OneShotAsync), and where the record's failure, raised afresh by each write, is said again in
    /// its own words (KnownCauses.EachKept).
    /// </summary>
    /// <param name="records">Whether the side-task's own record cannot be written either.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AOneShotWhoseResultCannotBeWritten_EndsFailedInTheFailuresWords_WithWhatItsRunDid(bool records)
    {
        const string Full = "There is not enough space on the disk.";
        var results = new ResultsUnwritten { Failure = new IOException(Full), RecordFailure = records ? new IOException(Held) : null };
        var (harness, temp, service, stored, _) = await RepoAsync(runnerFiles: results, serviceFiles: results);
        using var tree = temp;
        stored.Script = (run, _, _) => Task.FromResult(new AgentRunResult(AgentRunStatus.Completed, Model: run.Model) { Turns = 2, ToolCalls = 3 });

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "unwritten-result", Json: true), Token);

        var directory = LayoutOf(temp, "unwritten-result").Directory;
        var said = records ? $"{Full} Then, met beside it: {Held}" : Full;
        Assert.Equal((HarnessExit.FileFailed, said, null), (outcome.ExitCode, outcome.Message, outcome.Untold));
        Assert.Equal($"Records: {directory}", outcome.Details![^1]);
        Assert.Single(stored.Runs);

        var document = JsonNode.Parse(Assert.Single(outcome.Data))!.AsObject();
        Assert.Equal((said, "unwritten-result", 2, 3), ((string?)document["summary"], (string?)document["task"], (int)document["turns"]!, (int)document["toolCalls"]!));

        // The record stands as it was last written: ended with the turn, or as claimed where no write holding a turn was.
        var record = RecordOf(harness, temp, directory)!;
        Assert.Equal(records ? SideTaskStatus.Open : SideTaskStatus.Ended, record.Status);
        Assert.Equal(records ? Array.Empty<AgentRunStatus?>() : new AgentRunStatus?[] { AgentRunStatus.Completed }, record.Turns.Select(turn => turn.Status));
    }

    /// <summary>
    /// A one shot that answered whose record cannot be written - a file another program holds - answers with what its turn
    /// did, the record's failure said once beside it, in its own words and code (16): its final words, its document's turns
    /// and tool calls, its records named - never the failure in the answer's place, never an answer that says nothing of it.
    /// Red where the per-try keep raises in the try's place (TriedAsync), or the last keep is made before the answer is built
    /// or replaces it (OneShotAsync).
    /// </summary>
    [Fact]
    public async Task AOneShotThatAnsweredWhoseRecordCannotBeWritten_AnswersWithTheFailureBesideIt()
    {
        var results = new ResultsUnwritten { RecordFailure = new IOException(Held) };
        var (harness, temp, service, stored, _) = await RepoAsync(runnerFiles: results, serviceFiles: results);
        using var tree = temp;
        stored.Script = (run, _, _) => Task.FromResult(new AgentRunResult(AgentRunStatus.Completed, Model: run.Model) { Turns = 2, ToolCalls = 3 });

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "unkept-answer", Json: true), Token);

        var directory = LayoutOf(temp, "unkept-answer").Directory;
        var said = $"side-task 'unkept-answer' answered on glm-5.4. Then, met beside it: {Held}";
        Assert.Equal((HarnessExit.FileFailed, said), (outcome.ExitCode, outcome.Message));
        Assert.Equal($"Records: {directory}", outcome.Details![^1]);
        Assert.Single(stored.Runs);

        var document = JsonNode.Parse(Assert.Single(outcome.Data))!.AsObject();
        Assert.Equal((said, HarnessExit.FileFailed, 2, 3), ((string?)document["summary"], (int)document["exitCode"]!, (int)document["turns"]!, (int)document["toolCalls"]!));
        Assert.Equal((SideTaskStatus.Open, 0), (RecordOf(harness, temp, directory)!.Status, RecordOf(harness, temp, directory)!.Turns.Count));
    }

    /// <summary>
    /// A one shot that answered whose record cannot be ended - only its last keeping fails, a file another program holds -
    /// answers as it would have, its words first and the failure's after them, in the failure's own code (16): in text its
    /// final words still given, in --json its document saying that end, its records named either way. Red where the one
    /// shot's last keep is left unsaid or replaces its answer (Working.OneShotAsync, Working.EndedBeside).
    /// </summary>
    /// <param name="json">Whether the answer is a document; else text.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AOneShotWhoseLastKeepAloneFails_AnswersAsItWould_TheFailureSaidAfter(bool json)
    {
        var results = new ResultsUnwritten { EndedFailure = new IOException(Held) };
        var (harness, temp, service, _, _) = await RepoAsync(runnerFiles: results, serviceFiles: results);
        using var tree = temp;

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "last-keep", Json: json), Token);

        var directory = LayoutOf(temp, "last-keep").Directory;
        var said = $"side-task 'last-keep' answered on glm-5.4. Then, met beside it: {Held}";
        Assert.Equal((HarnessExit.FileFailed, said), (outcome.ExitCode, outcome.Message));
        Assert.Equal($"Records: {directory}", outcome.Details![^1]);

        if (json)
        {
            var document = JsonNode.Parse(Assert.Single(outcome.Data))!.AsObject();
            Assert.Equal((said, HarnessExit.FileFailed), ((string?)document["summary"], (int)document["exitCode"]!));
        }
        else
        {
            Assert.Equal(["the answer"], outcome.Data);
        }

        Assert.Equal((SideTaskStatus.Open, 1), (RecordOf(harness, temp, directory)!.Status, RecordOf(harness, temp, directory)!.Turns.Count));
    }

    /// <summary>
    /// A chat whose turn raises a defect, and whose record cannot be ended as it goes out - a file another program holds -
    /// raises the defect with the record's failure beside it, never in its place, read as the defect it is. Red where a chat
    /// that raised loses what keeping its record ended met, or raises it in the defect's place (Working.LeftRaisingAsync,
    /// Working.EndedBeside).
    /// </summary>
    [Fact]
    public async Task AChatThatRaisesWhoseRecordCannotBeEnded_RaisesTheDefect_TheFailureBesideIt()
    {
        const string Broke = "the client broke";
        var results = new ResultsUnwritten { EndedFailure = new IOException(Held) };
        var (harness, temp, service, stored, _) = await RepoAsync(runnerFiles: results, serviceFiles: results);
        using var tree = temp;
        var defect = new InvalidOperationException(Broke);
        stored.Script = (_, _, _) => throw defect;

        var raised = await Assert.ThrowsAsync<AggregateException>(
            () => service.RunAsync(new SideTaskCall(temp.Path, Model: "glm-5.4", Name: "broke-unended", Chat: new Typed(["first"]).Chat()), Token));

        Assert.Same(defect, raised.InnerExceptions[0]);
        Assert.Equal([Broke, Held], raised.InnerExceptions.Select(inner => inner.Message));
        Assert.True(KnownCauses.MeaningAmong(raised).Defect);
        Assert.Equal(SideTaskStatus.Open, RecordOf(harness, temp, LayoutOf(temp, "broke-unended").Directory)!.Status);
    }

    /// <summary>
    /// A one shot whose turn raises a defect after its run told what it did raises it as the defect it is, its record kept
    /// ended; where its record cannot be written throughout - a file another program holds - what keeping its try met, and
    /// keeping it ended, is raised beside the defect, never dropped. Red where the one shot's way out takes only a failure or
    /// a place (Working.OneShotAsync).
    /// </summary>
    /// <param name="records">Whether the side-task's own record cannot be written.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AOneShotWhoseTurnRaisesADefect_EndsItsRecord_WhatItsKeepingMetRaisedBesideIt(bool records)
    {
        const string Broke = "the client broke";
        var results = new ResultsUnwritten { RecordFailure = records ? new IOException(Held) : null };
        var (harness, temp, service, stored, _) = await RepoAsync(runnerFiles: results, serviceFiles: results);
        using var tree = temp;
        stored.Script = (_, _, _) => throw new InvalidOperationException(Broke);

        var raised = await Assert.ThrowsAnyAsync<Exception>(() => service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "broke"), Token));

        var record = RecordOf(harness, temp, LayoutOf(temp, "broke").Directory)!;

        if (records)
        {
            // Each keeping raises a failure of its own in the same words: what is pinned is that none is dropped for the defect,
            // which the whole began as. Flatten lists an aggregate's own failures before those of the aggregates inside it, so
            // its order is no order of what was met: the messages are compared as a set.
            Assert.Equal(Broke, KnownCauses.FirstEnd(raised).Message);
            Assert.Equal([Held, Broke], Assert.IsType<AggregateException>(raised).Flatten().InnerExceptions.Select(inner => inner.Message).Distinct().Order(StringComparer.Ordinal));
            Assert.True(KnownCauses.MeaningAmong(raised).Defect);
        }
        else
        {
            Assert.Equal(Broke, Assert.IsType<InvalidOperationException>(raised).Message);
            Assert.Equal(SideTaskStatus.Ended, record.Status);
        }
    }

    /// <summary>
    /// A one shot whose turn raises other than a refusal ends its record all the same: a stop on a token that is not the
    /// command's goes on as itself, its record ended; and where keeping the record ended raises a defect of its own, that is
    /// raised beside what the turn raised - the turn's first - never in its place. Red where the one shot's way out takes
    /// only what is no stop (Working.OneShotAsync), or the end keep's defect replaces what was ending
    /// (Working.EndedBeside).
    /// </summary>
    /// <param name="how">What the turn raises and what its end keep meets: a foreign stop, or a defect whose end keep raises a defect.</param>
    [Theory]
    [InlineData("foreign stop")]
    [InlineData("end keep defect")]
    public async Task AOneShotWhoseTurnRaises_EndsItsRecord_WhatEndingItRaisesBesideWhatTheTurnRaised(string how)
    {
        const string Broke = "the client broke";
        var results = new ResultsUnwritten { EndedFailure = how == "end keep defect" ? new IOException(Held) : null, EndedDefect = true };
        var (harness, temp, service, stored, _) = await RepoAsync(runnerFiles: results, serviceFiles: results);
        using var tree = temp;
        Exception turn = how == "foreign stop" ? new OperationCanceledException(new CancellationToken(canceled: true)) : new InvalidOperationException(Broke);
        stored.Script = (_, _, _) => Task.FromException<AgentRunResult>(turn);

        var raised = await Assert.ThrowsAnyAsync<Exception>(() => service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "raising"), Token));

        if (how == "foreign stop")
        {
            Assert.Same(turn, raised);
            Assert.Equal(SideTaskStatus.Ended, RecordOf(harness, temp, LayoutOf(temp, "raising").Directory)!.Status);
        }
        else
        {
            var kept = KnownCauses.EachKept(raised).ToList();
            Assert.Equal(2, kept.Count);
            Assert.Same(turn, kept[0]);
            Assert.Equal((Held, true), (Assert.IsType<InvalidOperationException>(kept[1]).Message, KnownCauses.MeaningAmong(raised).Defect));
        }
    }

    /// <summary>
    /// A side-task's work that raises a defect - its one shot's client, or setting it up as it is opened again - whose owner
    /// cannot be given back as it ends raises the defect first and what giving the owner back met after it, together: the
    /// owner's failure never in the defect's place, nor dropped. Red where the way out of a side-task's work, or of its opening
    /// again, gives its owner back in place of what was raised (SideTaskService.WorkAsync, AgainAsync).
    /// </summary>
    /// <param name="where">Where the defect is raised: the work's turn, or the set-up of a side-task opened again.</param>
    [Theory]
    [InlineData("work")]
    [InlineData("again")]
    public async Task ASideTasksDefectWhoseOwnerCannotBeGivenBack_RaisesTheDefectFirst_ThenWhatTheOwnerMet(string where)
    {
        var defect = new InvalidOperationException("the client broke");
        var results = new ResultsUnwritten();
        var interrupts = new SideTaskInterrupts();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        using var kit = new ClaudeCodeUpdateServiceTests.Kit(package: "2.1.201", program: "2.1.201");
        var (_, temp, service, stored, _) = await RepoAsync(owners: results, updates: where == "again" ? kit.Service(table: new PressingTable(interrupts, 1, beside: defect)) : null);
        using var tree = temp;

        if (where == "again")
        {
            Assert.Equal(HarnessExit.Success, (await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "again"), Token)).ExitCode);
        }

        stored.Script = (_, _, _) => Task.FromException<AgentRunResult>(defect);
        results.OwnerFailure = new IOException(Held);
        var call = where == "again"
            ? new SideTaskCall(temp.Path, Prompt: "x", Model: "claude-sonnet-5-6", Resume: "again")
            : new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "work");

        var raised = await Assert.ThrowsAsync<AggregateException>(() => service.RunAsync(call with { Interrupts = interrupts }, stop.Token).WaitAsync(TestBound.Hang, Token));

        var kept = KnownCauses.EachKept(raised).ToList();
        Assert.Equal<(bool, Exception, string)>((true, defect, Held), (KnownCauses.MeaningAmong(raised).Defect, kept[^2], Assert.IsType<IOException>(kept[^1]).Message));
    }

    /// <summary>
    /// A one shot whose record cannot be written at any try - its log of turns another program holds - holds what each
    /// keeping met in the order met and raises it together once its turn has ended: the work of it linear in its tries,
    /// never each failure read beside all before it as it comes. It answers as its turn ended, the failure said once after
    /// its words. Red where each keeping's failure is raised beside all before it as it comes (Working.OneShotAsync), or
    /// where each try that begins a conversation reads the conversation's events again to make its continuation, never its
    /// items read once as they came (ConversationFold, ConversationSoFar.Items).
    /// </summary>
    [Fact]
    public async Task AOneShotWhoseRecordCannotBeWrittenAtAnyTry_HoldsWhatEachKeepingMet_LinearInItsTries()
    {
        var clock = new TimerClock();
        var results = new ResultsUnwritten { LogFailure = new IOException(Held) };
        var (_, temp, service, stored, _) = await RepoAsync(clock, runnerFiles: results, serviceFiles: results);
        using var tree = temp;
        CommandOutcome? outcome = null;

        await LinearWork.HoldsAsync(
            tries =>
            {
                var tried = 0;
                stored.Script = (run, _, _) => Task.FromResult(++tried < tries
                    ? new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: $"failure {tried}")
                    : new AgentRunResult(AgentRunStatus.Completed, Model: run.Model));

                return async () => outcome = await ClockDrive.UntilEndedAsync(
                    clock,
                    service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: $"tries-{tries}"), Token),
                    SideTaskService.RetryFirstWait,
                    mostSteps: tries * 1_000,
                    Token);
            },
            20);

        Assert.Equal((HarnessExit.FileFailed, $"side-task 'tries-60' answered on glm-5.4. Then, met beside it: {Held}"), (outcome!.ExitCode, outcome.Message));
    }

    /// <summary>
    /// A one shot whose record's own file cannot be written at any try once it has worked - another program holds it - while
    /// its log of turns takes each line writes each turn to the log once, whatever every keeping's record met: the next
    /// keeping appends after what the one before appended, never every unkept turn again, so the work is linear in its
    /// tries. Its log holds each try once, in order, and it answers as its turn ended, the failure said once after its words.
    /// Red where a keeping whose record failed leaves the log's place where the record last named it (Working.Kept), the
    /// writer is not told where the log ends before the record is written (SideTaskStore.Write), or each try that begins a
    /// conversation reads the conversation's events again to make its continuation (ConversationSoFar.Items).
    /// </summary>
    [Fact]
    public async Task AOneShotWhoseRecordFailsAtEveryTry_WritesEachTurnToItsLogOnce_LinearInItsTries()
    {
        var clock = new TimerClock();
        var results = new ResultsUnwritten { RecordFailure = new IOException(Held) };
        var (_, temp, service, stored, _) = await RepoAsync(clock, runnerFiles: results, serviceFiles: results);
        using var tree = temp;
        CommandOutcome? outcome = null;

        await LinearWork.HoldsAsync(
            tries =>
            {
                var tried = 0;
                stored.Script = (run, _, _) => Task.FromResult(++tried < tries
                    ? new AgentRunResult(AgentRunStatus.Failed, Model: run.Model, Error: $"failure {tried}")
                    : new AgentRunResult(AgentRunStatus.Completed, Model: run.Model));

                return async () => outcome = await ClockDrive.UntilEndedAsync(
                    clock,
                    service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: $"unkept-{tries}"), Token),
                    SideTaskService.RetryFirstWait,
                    mostSteps: tries * 1_000,
                    Token);
            },
            20);

        Assert.Equal((HarnessExit.FileFailed, $"side-task 'unkept-60' answered on glm-5.4. Then, met beside it: {Held}"), (outcome!.ExitCode, outcome.Message));
        Assert.Equal(
            Enumerable.Range(1, 60),
            File.ReadAllLines(LayoutOf(temp, "unkept-60").TurnsFile).Select(line => (int)JsonNode.Parse(line)!["number"]!));
    }

    /// <summary>
    /// A one shot that answered whose owner cannot be given back as its work ends - a file another program holds - answers
    /// as it would have, the failure said after its words in the failure's own code (16): its document saying that end, its
    /// turns and tool calls kept, its records named and its record ended - never the failure in the answer's place. Red where
    /// the way out of a side-task's work raises in place of its answer (SideTaskService.WorkAsync, Left), or its document
    /// says the end it had before (SideTaskAnswer.Written).
    /// </summary>
    [Fact]
    public async Task AOneShotWhoseOwnerCannotBeGivenBack_AnswersAsItWould_TheFailureSaidAfter()
    {
        var results = new ResultsUnwritten { OwnerFailure = new IOException(Held) };
        var (harness, temp, service, stored, _) = await RepoAsync(owners: results);
        using var tree = temp;
        stored.Script = (run, _, _) => Task.FromResult(new AgentRunResult(AgentRunStatus.Completed, Model: run.Model) { Turns = 2, ToolCalls = 3 });

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "unreleased", Json: true), Token);

        var layout = LayoutOf(temp, "unreleased");
        var said = $"side-task 'unreleased' answered on glm-5.4. Then, met beside it: {Held}";
        Assert.Equal((HarnessExit.FileFailed, said), (outcome.ExitCode, outcome.Message));
        Assert.Equal($"Records: {layout.Directory}", outcome.Details![^1]);

        var document = JsonNode.Parse(Assert.Single(outcome.Data))!.AsObject();
        Assert.Equal((said, HarnessExit.FileFailed, 2, 3), ((string?)document["summary"], (int)document["exitCode"]!, (int)document["turns"]!, (int)document["toolCalls"]!));
        Assert.Equal(SideTaskStatus.Ended, RecordOf(harness, temp, layout.Directory)!.Status);
        Assert.True(File.Exists(layout.OwnerFile), "the owner it could not give back stands");
    }

    /// <summary>
    /// A defect a chat raises - its client's, as a turn runs, or its launch's, as the person leaves - goes on as itself, its
    /// trace kept from where it was raised, for whoever says a defect to say where it came from - never a trace that begins
    /// where the chat raised it again. Red where the chat raises again what it caught, a trace of its own
    /// (Working.ChatAsync).
    /// </summary>
    /// <param name="launch">Whether the chat's launch held open raises as the person leaves; else its client raises as its turn runs.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADefectRaisedOutOfAChat_GoesOnAsItself_ItsTraceKeptFromWhereItWasRaised(bool launch)
    {
        const string Broke = "the client broke";
        var (_, temp, service, stored, rendered) = await RepoAsync();
        using var tree = temp;
        var defect = new InvalidOperationException(Broke);
        stored.Script = (_, _, _) => throw defect;
        rendered.RefusesAsLeft = defect;
        var typed = new Typed(["first"], until: launch ? "about: first" : null);

        var raised = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.RunAsync(new SideTaskCall(temp.Path, Model: launch ? "claude-sonnet-5-6" : "glm-5.4", Name: "broke-chat", Chat: typed.Chat()), Token));

        Assert.Same(defect, raised);
        Assert.Contains(nameof(SideTaskServiceTests), raised.StackTrace, StringComparison.Ordinal);
    }

    /// <summary>
    /// A chat whose owner cannot be given back as it ends - a file another program holds - ends as it would have, its
    /// summary first and the failure's words after it, in the failure's own code (16), its records named and its record
    /// ended - never the failure in the chat's place. Red where the way out of a side-task's work raises in place of its
    /// answer (SideTaskService.WorkAsync, Left).
    /// </summary>
    [Fact]
    public async Task AChatWhoseOwnerCannotBeGivenBack_EndsAsItWould_TheFailureSaidAfter()
    {
        var results = new ResultsUnwritten { OwnerFailure = new IOException(Held) };
        var (harness, temp, service, _, _) = await RepoAsync(owners: results);
        using var tree = temp;
        var typed = new Typed(["first"]);

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: "glm-5.4", Name: "unreleased-chat", Chat: typed.Chat()), Token);

        var directory = LayoutOf(temp, "unreleased-chat").Directory;
        Assert.Equal((HarnessExit.FileFailed, $"side-task 'unreleased-chat' ended, 1 turn(s) in all. Then, met beside it: {Held}"), (outcome.ExitCode, outcome.Message));
        Assert.Equal([$"Records: {directory}"], outcome.Details ?? []);
        Assert.Equal(["the answer"], typed.Said);
        Assert.Equal((SideTaskStatus.Ended, 1), (RecordOf(harness, temp, directory)!.Status, RecordOf(harness, temp, directory)!.Turns.Count));
    }

    /// <summary>
    /// A side-task opened again whose set-up is refused - a model no provider serves - and whose owner cannot be given back
    /// ends in the refusal's own code (12), the failure said after its words, its document saying that end and its records
    /// named - never the failure in the refusal's place. Red where opening a side-task again gives its owner back in place of
    /// what it answered (SideTaskService.AgainAsync, Left).
    /// </summary>
    [Fact]
    public async Task ASideTaskOpenedAgainWhoseSetUpIsRefused_AndWhoseOwnerCannotBeGivenBack_SaysTheRefusalFirst()
    {
        var results = new ResultsUnwritten();
        var (_, temp, service, _, _) = await RepoAsync(owners: results);
        using var tree = temp;
        Assert.Equal(HarnessExit.Success, (await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "again"), Token)).ExitCode);
        results.OwnerFailure = new IOException(Held);

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "no-such-model", Resume: "again", Json: true), Token);

        var said = $"the side-task names model 'no-such-model', which no provider of the configuration serves; list-agent-providers lists them. Then, met beside it: {Held}";
        Assert.Equal((HarnessExit.ConfigInvalid, said), (outcome.ExitCode, outcome.Message));
        Assert.Equal([$"Records: {LayoutOf(temp, "again").Directory}"], outcome.Details ?? []);

        var document = JsonNode.Parse(Assert.Single(outcome.Data))!.AsObject();
        Assert.Equal((said, HarnessExit.ConfigInvalid), ((string?)document["summary"], (int)document["exitCode"]!));
    }

    /// <summary>
    /// A chat on an API client whose record cannot be written says so in a line of the chat as each turn is kept, the turn's
    /// answer still said and the chat open to the person leaving; as it ends, the record's failure is said beside the chat's
    /// own ending, never in its place: the chat's summary first, the failure's words after it, in the failure's code (16),
    /// its records named. Red where the per-try keep raises in the turn's place (TriedAsync), or the chat's last keep
    /// replaces its ending (ChatAsync, Working.LeftAsync).
    /// </summary>
    [Fact]
    public async Task AChatWhoseRecordCannotBeWritten_SaysItAsItGoes_AndBesideItsEnding()
    {
        var unkept = $"the side-task's record could not be written: {Held}";
        var results = new ResultsUnwritten { RecordFailure = new IOException(Held) };
        var (harness, temp, service, _, _) = await RepoAsync(runnerFiles: results, serviceFiles: results);
        using var tree = temp;
        var typed = new Typed(["first"], until: unkept);

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: "glm-5.4", Name: "unkept-chat", Chat: typed.Chat()), Token);

        var directory = LayoutOf(temp, "unkept-chat").Directory;
        Assert.Equal((HarnessExit.FileFailed, $"side-task 'unkept-chat' ended, 1 turn(s) in all. Then, met beside it: {Held}"), (outcome.ExitCode, outcome.Message));
        Assert.Equal([$"Records: {directory}"], outcome.Details ?? []);
        Assert.Equal(["the answer", unkept], typed.Said);
        Assert.Equal((SideTaskStatus.Open, 0), (RecordOf(harness, temp, directory)!.Status, RecordOf(harness, temp, directory)!.Turns.Count));
    }

    /// <summary>
    /// A chat the person leaves as the result of its launch held open cannot be written says it once, in a line of the chat,
    /// in the failure's own words, and ends 0 as every chat the person left does, its record ended with the launch's turn.
    /// Where its own record cannot be written either, each keeping of it says so in a line of the chat - the turn's as it
    /// ends, and the launch's - and the chat goes on to the person leaving; the record's last keeping, as the chat ends, is
    /// said beside the chat's own ending, in the failure's own words and code (16), its records named. Red where a file
    /// failure passes the launch's end (EndAsync), a record that cannot be kept ends the chat as a turn or a launch ends
    /// (KeptGoingOn), or the chat's last keep replaces its ending (Working.LeftAsync).
    /// </summary>
    /// <param name="records">Whether the side-task's own record cannot be written either.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LeavingAChatWhoseLaunchsResultCannotBeWritten_SaysItInTheChat_AndEndsItsRecord(bool records)
    {
        const string Full = "There is not enough space on the disk.";
        var unkept = $"the side-task's record could not be written: {Held}";
        var results = new ResultsUnwritten { Failure = new IOException(Full), RecordFailure = records ? new IOException(Held) : null };
        var (harness, temp, service, _, _) = await RepoAsync(runnerFiles: results, serviceFiles: results);
        using var tree = temp;
        var typed = new Typed(["first"], until: records ? unkept : "about: first");

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: "claude-sonnet-5-6", Name: "unwritten-chat", Chat: typed.Chat()), Token);

        var directory = LayoutOf(temp, "unwritten-chat").Directory;
        var record = RecordOf(harness, temp, directory)!;

        if (records)
        {
            Assert.Equal((HarnessExit.FileFailed, $"side-task 'unwritten-chat' ended, 1 turn(s) in all. Then, met beside it: {Held}"), (outcome.ExitCode, outcome.Message));
            Assert.Equal([$"Records: {directory}"], outcome.Details ?? []);
            Assert.Equal(["about: first", unkept, $"the launch was refused: {Full}", unkept], typed.Said);
            Assert.Equal((SideTaskStatus.Open, 0), (record.Status, record.Turns.Count));
            return;
        }

        Assert.Equal((HarnessExit.Success, "side-task 'unwritten-chat' ended, 1 turn(s) in all"), (outcome.ExitCode, outcome.Message));
        Assert.Equal(["about: first", $"the launch was refused: {Full}"], typed.Said);
        Assert.Equal((SideTaskStatus.Ended, 1), (record.Status, record.Turns.Count));
    }

    /// <summary>
    /// A chat whose run's result cannot be written - a full disk - says it in a line of the chat, in the failure's own words,
    /// and stays open to the person leaving, ending 0 as every chat the person left does, its record ended with the turn:
    /// on an API client as the turn's refusal, the turn ending; on Claude Code as its launch's, the launch held open ending
    /// as the person leaves. Never a defect of this tool's, never the chat's end. Red where a chat's turn lets a file failure
    /// through (SideTaskWorking.ChatTurnAsync), or a launch's end does (EndAsync).
    /// </summary>
    /// <param name="api">Whether the chat runs on an API client; else on Claude Code.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AChatWhoseResultCannotBeWritten_SaysItInTheChat_AndStaysOpen(bool api)
    {
        const string Full = "There is not enough space on the disk.";
        var results = new ResultsUnwritten { Failure = new IOException(Full) };
        var (harness, temp, service, _, _) = await RepoAsync(runnerFiles: results, serviceFiles: results);
        using var tree = temp;
        string[] said = api ? ["the answer", $"the turn was refused: {Full}"] : ["about: first", $"the launch was refused: {Full}"];
        var typed = new Typed(["first"], until: api ? said[^1] : said[0]);

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Model: api ? "glm-5.4" : "claude-sonnet-5-6", Name: "unwritten-turn", Chat: typed.Chat()), Token);

        Assert.Equal((HarnessExit.Success, "side-task 'unwritten-turn' ended, 1 turn(s) in all"), (outcome.ExitCode, outcome.Message));
        Assert.Equal(said, typed.Said);

        var record = RecordOf(harness, temp, LayoutOf(temp, "unwritten-turn").Directory)!;
        Assert.Equal((SideTaskStatus.Ended, 1), (record.Status, record.Turns.Count));
    }

    /// <summary>A file system whose writes of a side-task's owner file meet <see cref="Failure"/>, where it is set.</summary>
    private sealed class OwnersUnwritten() : PassThroughFileSystem(new PhysicalFileSystem(FilePermissionsFactory.Create()))
    {
        /// <summary>What a write of an owner file meets; null where it is written.</summary>
        public Exception? Failure { get; set; }

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (Failure is { } failure && path.EndsWith(SideTaskLayout.OwnerSuffix, StringComparison.Ordinal))
            {
                throw failure;
            }

            base.WriteAtomic(path, write, cancellationToken);
        }
    }

    /// <summary>
    /// A side-task whose owner file cannot be written is not claimed, its records as they were: a new one whose name the file
    /// system refuses is refused (13) with the advice of another name; for every other failure, and for a side-task opened
    /// again, whose name is not asked anew, the claim is refused in the one wording of it, in the failure's own code - never
    /// with advice to take another name, which the same failure would meet.
    /// </summary>
    /// <param name="again">Whether the side-task is opened again; else it is new.</param>
    /// <param name="name">Whether the file system refuses the name; else the disk is full.</param>
    /// <param name="json">Whether the command answers with its document.</param>
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public async Task AnOwnerThatCannotBeWritten_IsRefusedInTheFailuresCode_AnotherNameAdvisedWhereTheNameIsRefusedAlone(bool again, bool name, bool json)
    {
        var owners = new OwnersUnwritten();
        var (harness, temp, service, stored, _) = await RepoAsync(owners: owners);
        using var tree = temp;
        var layout = LayoutOf(temp, "unwritten");

        if (again)
        {
            Assert.Equal(HarnessExit.Success, (await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "open me", Model: "glm-5.4", Name: "unwritten"), Token)).ExitCode);
        }

        var ran = stored.Runs.Count;
        var why = name ? "The specified file name is too long." : "There is not enough space on the disk.";
        owners.Failure = name ? new PathTooLongException(why) : new IOException(why);

        var outcome = await service.RunAsync(
            again
                ? new SideTaskCall(temp.Path, Prompt: "again", Resume: "unwritten", Json: json)
                : new SideTaskCall(temp.Path, Prompt: "open me", Model: "glm-5.4", Name: "unwritten", Json: json),
            Token);

        Assert.Equal(
            name && !again
                ? (HarnessExit.Refused, $"side-task 'unwritten' cannot keep its records on this machine: its owner file '{layout.OwnerFile}' could not be written ({why.TrimEnd('.')}); --name gives it another name. Nothing was changed.")
                : (HarnessExit.FileFailed,
                    $"side-task 'unwritten' was not claimed: its owner '{layout.OwnerFile}' could not be written, and every claim of side-task 'unwritten' is refused while it cannot be - once it can be, side-task 'unwritten' can be claimed again: {why}"),
            (outcome.ExitCode, outcome.Message));
        Assert.Equal([again ? $"Records: {layout.Directory}" : SideTaskService.NoRecords], outcome.Details ?? []);
        Assert.Equal((ran, false, again), (stored.Runs.Count, File.Exists(layout.OwnerFile), Directory.Exists(layout.Directory)));

        if (again && json)
        {
            // The document of a side-task opened again names it and its records; a new one's command answers in its stopped shape.
            var document = JsonNode.Parse(Assert.Single(outcome.Data))!.AsObject();
            Assert.Equal((outcome.Message, "unwritten", layout.Directory), ((string?)document["summary"], (string?)document["task"], (string?)document["records"]));
        }
        else
        {
            Assert.Empty(outcome.Data);
        }

        // Once it can be written, the same name is claimed: nothing the refusal left stands in its way.
        owners.Failure = null;
        var claimed = await service.RunAsync(
            again
                ? new SideTaskCall(temp.Path, Prompt: "again", Resume: "unwritten")
                : new SideTaskCall(temp.Path, Prompt: "open me", Model: "glm-5.4", Name: "unwritten"),
            Token);

        Assert.Equal(HarnessExit.Success, claimed.ExitCode);
        Assert.Equal("unwritten", RecordOf(harness, temp, layout.Directory)!.Name);
    }

    /// <summary>An owner recorded for a side-task whose process has gone is reclaimed, said so, and the side-task opens again.</summary>
    [Fact]
    public async Task ADeadOwnersRecord_IsReclaimed_AndSaid()
    {
        var (harness, temp, service, stored, _) = await RepoAsync();
        using var tree = temp;

        await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "open me", Model: "glm-5.4", Name: "orphan"), Token);
        HeldElsewhere(temp, "orphan", stamp: "a process long gone");

        var again = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "again", Resume: "orphan"), Token);

        Assert.Equal(HarnessExit.Success, again.ExitCode);
        Assert.Equal(2, stored.Runs.Count);
        Assert.Contains(
            $"{SideTaskService.RunCommand}: WARN - the owner recorded for side-task 'orphan' (process {Environment.ProcessId}) has gone; it was reclaimed",
            harness.StandardError.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        Assert.False(File.Exists(LayoutOf(temp, "orphan").OwnerFile), "and released once it ended");
    }

    /// <summary>
    /// A name that is taken is refused, never taken over: the command wrote no records, and the records the name holds
    /// are named as the other side-task's - never as this command's, in text or in its document.
    /// </summary>
    [Fact]
    public async Task ANameThatIsTakenIsRefused_TheRecordsItHoldsNamedAsTheOthers()
    {
        var (_, temp, service, _, _) = await RepoAsync();
        using var tree = temp;

        var first = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "one", Model: "glm-5.4", Name: "mine"), Token);
        Assert.Equal(HarnessExit.Success, first.ExitCode);

        var second = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "two", Model: "glm-5.4", Name: "mine"), Token);
        var json = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "two", Model: "glm-5.4", Name: "mine", Json: true), Token);

        Assert.Equal((HarnessExit.Refused, HarnessExit.Refused), (second.ExitCode, json.ExitCode));
        Assert.Equal("side-task 'mine' is taken: --resume mine opens it again, or --name gives a new one another name. Nothing was changed.", second.Message);
        Assert.Equal([SideTaskService.NoRecords, $"Side-task 'mine' keeps its own records in {LayoutOf(temp, "mine").Directory}"], second.Details);

        // No document of the side-task's: the command answers in its stopped shape, naming no records of its own.
        Assert.Empty(json.Data);
    }

    /// <summary>
    /// A new side-task whose claim is refused - its name taken - lets go of the isolation its set-up made for the Claude Code
    /// it would start, once, as every refused way out of the command does: never an isolation's place left behind by a command that changed nothing. Red
    /// where the claim's refusal answers without it (SideTaskService.NewAsync).
    /// </summary>
    [Fact]
    public async Task ANewSideTaskWhoseClaimIsRefused_LetsGoOfTheIsolationItsSetUpMade()
    {
        var released = 0;
        var (_, temp, service, _, _) = await RepoAsync(isolation: new TestIsolation((_, _) => new DssHarness.Core.Agents.Isolation.LaunchIsolation("required", new PassThroughMechanism("bubblewrap", "0.9.0"), null, null) { ClaudeCode = IsolationProfile.Nothing, Release = () => released++ }));
        using var tree = temp;

        var first = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "one", Model: "claude-sonnet-5-6", Name: "mine"), Token);
        var made = released;
        var second = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "two", Model: "claude-sonnet-5-6", Name: "mine"), Token);

        Assert.Equal((HarnessExit.Success, HarnessExit.Refused, 1), (first.ExitCode, second.ExitCode, released - made));
    }

    /// <summary>A name that begins with what no name begins with, or holds what none holds, is refused by the rule it breaks.</summary>
    [Theory]
    [InlineData("-dash")]
    [InlineData("_under")]
    [InlineData(".dot")]
    [InlineData("a b")]
    public async Task ANameThatBreaksTheRule_IsRefused(string name)
    {
        var (_, temp, service, _, _) = await RepoAsync();
        using var tree = temp;

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: name), Token);

        Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
        Assert.Equal($"the side-task's name '{name}' is no name a side-task's directory takes: {SideTaskService.NameRule}. Nothing was started.", outcome.Message);
        Assert.Equal([SideTaskService.NoRecords], outcome.Details);
    }

    /// <summary>
    /// The effort a model does not take is a usage error naming what it takes; an effort given to a model the side-task
    /// does not run on is one too, by the one check every step's effort is held to; the entry-by-model form reaches the
    /// model it names.
    /// </summary>
    [Fact]
    public async Task AnEffortAModelDoesNotTake_OrAModelItDoesNotRunOn_IsAUsageError()
    {
        var (_, temp, service, stored, _) = await RepoAsync();
        using var tree = temp;

        var refused = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "narrow-1", Efforts: ["medium"]), Token);
        var typo = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Efforts: ["glm-5.4=high", "typo-model=high"]), Token);

        Assert.Equal(
            [
                (HarnessExit.UsageError, "the side-task runs at effort 'medium', which 'narrow-1' does not take. It takes: high. Give it a level of its own: --effort narrow-1=high, with all=<level> for the rest"),
                (HarnessExit.UsageError, "the side-task gives an effort to 'typo-model', which it does not run on. It runs on: glm-5.4"),
            ],
            new[] { refused, typo }.Select(outcome => (outcome.ExitCode, outcome.Message)));
        Assert.Empty(stored.Runs);

        var byModel = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "y", Model: "glm-5.4", Efforts: ["glm-5.4=high", "all=low"]), Token);

        Assert.Equal(HarnessExit.Success, byModel.ExitCode);
        Assert.Equal("high", Assert.Single(stored.Runs).Effort);
    }

    /// <summary>
    /// A one shot ends on the code its turn's ending gives everywhere a run's does: a failed turn 20, one cut short by its
    /// account's limit 21, a key missing 13.
    /// </summary>
    [Fact]
    public async Task AOneShotEndsOnTheCodeItsTurnsEndingGives()
    {
        var (_, temp, service, stored, _) = await RepoAsync();
        using var tree = temp;

        stored.Script = (_, _, _) => Task.FromResult(new AgentRunResult(AgentRunStatus.Refused, Model: "glm-5.4", Error: "the model declined"));
        var failed = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "failed-one"), Token);

        stored.Script = (_, _, _) => Task.FromResult(new AgentRunResult(AgentRunStatus.RateLimited, Model: "glm-5.4", Error: "the key is at its limit") { Limit = new AgentAccountLimit(BalanceSpent: false) });
        var limited = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "failed-two"), Token);

        // No key in the slot: the runner refuses the run before it begins.
        File.Delete(Path.Combine(temp.Path, ".harness-config", "workflows", ".env", "zai.env"));
        stored.Script = (run, events, _) => StoredClient.Answered(run, events, "never reached");
        var missing = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "failed-three"), Token);

        Assert.Equal(
            [HarnessExit.CommandFailed, HarnessExit.Incomplete, HarnessExit.Refused],
            new[] { failed, limited, missing }.Select(outcome => outcome.ExitCode));
        Assert.Equal("side-task 'failed-one' ended Refused: the model declined", failed.Message);
    }

    /// <summary>A turn the runner refuses names the side-task's records in its document too, for they were written.</summary>
    [Fact]
    public async Task ATurnRefused_NamesItsRecordsInItsDocument()
    {
        var (harness, temp, service, stored, _) = await RepoAsync();
        using var tree = temp;

        stored.Script = (_, _, _) => throw new HarnessException(HarnessExit.Refused, "the provider refused the key");

        var outcome = await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "x", Model: "glm-5.4", Name: "refused", Json: true), Token);

        var directory = LayoutOf(temp, "refused").Directory;
        Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
        Assert.Equal([$"Records: {directory}"], outcome.Details);

        var document = JsonNode.Parse(Assert.Single(outcome.Data))!.AsObject();
        Assert.Equal(
            (HarnessExit.Refused, "the provider refused the key", "refused", directory),
            ((int)document["exitCode"]!, (string?)document["summary"], (string?)document["task"], (string?)document["records"]));
        Assert.Equal(SideTaskStatus.Ended, RecordOf(harness, temp, directory)!.Status);
    }

    /// <summary>
    /// What a side-task used in all is its turns' together, by the one fold of usage over parts
    /// (<see cref="AgentUsageReport.Sum"/>): a turn whose client reports no cost adds what was counted of it to the
    /// reported whole, a turn this tool did not count leaves the counted whole unknown, and a turn whose price was missed
    /// leaves the whole unknown - never a sum that leaves a part out.
    /// </summary>
    [Fact]
    public void WhatItUsedInAll_IsItsTurnsTogether_ByTheOneFoldOfUsage()
    {
        static AgentUsageReport Turn(AgentCost cost) => new(new AgentUsage(10, 5, 0, 0, 0, 0), [new AgentModelUsage("glm-5.4", new AgentUsage(10, 5, 0, 0, 0, 0))], cost);

        var two = AgentUsageReport.Sum(Turn(new(Counted: 0.5m)), Turn(new(Reported: 0.25m)))!;

        Assert.Equal(new AgentCost(Reported: 0.75m, Counted: null), two.Cost);
        Assert.Equal(0.75m, two.Cost!.Usd);

        var three = AgentUsageReport.Sum(two, Turn(new(MissingPrice: "glm-5.4")))!;

        Assert.Equal(new AgentCost(MissingPrice: "glm-5.4"), three.Cost);
        Assert.Null(three.Cost!.Usd);
        Assert.Equal(new AgentUsage(30, 15, 0, 0, 0, 0), three.Total);
        Assert.Equal(["glm-5.4", "glm-5.4", "glm-5.4"], three.PerModel.Select(part => part.Model));
        Assert.Same(two, AgentUsageReport.Sum(two, null));
        Assert.Null(AgentUsageReport.Sum(null, null));
    }

    /// <summary>
    /// Two parts of a run whose costs, each within what a run's usage keeps a cost in, sum past it - a decimal's range - are
    /// refused as they are summed by the one fold of usage over parts, code 12, naming the models that served them, never a
    /// defect of a sum that overflows: the counted cost and the reported one alike. Red where either sum is added as it is
    /// (AgentPrices.Plus in AgentCost.Sum).
    /// </summary>
    /// <param name="reported">Whether the parts' cost is the one their client reported, not the one this tool counted.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TwoPartsWhoseCostsSumPastWhatADecimalHolds_AreRefusedNamingTheirModels(bool reported)
    {
        static AgentUsageReport Part(string model, AgentCost cost) => new(new AgentUsage(10, 5, 0, 0, 0, 0), [new AgentModelUsage(model, new AgentUsage(10, 5, 0, 0, 0, 0))], cost);
        var cost = reported ? new AgentCost(Reported: 5e28m) : new AgentCost(Counted: 5e28m);

        var refused = Assert.Throws<HarnessException>(() => AgentUsageReport.Sum(Part("glm-5.4", cost), Part("glm-5.5", cost)));

        Assert.Equal(
            (HarnessExit.ConfigInvalid, "what the parts of a run cost together is past the largest number a cost is counted in, at the prices of model 'glm-5.4', model 'glm-5.5'; nothing of it was charged: give the model prices a cost can be counted at"),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>The listing: each side-task newest first, with its model, turns and whether it is open now.</summary>
    [Fact]
    public async Task TheListingNamesThem_NewestFirst_WithWhetherEachIsOpenNow()
    {
        var (_, temp, service, _, _) = await RepoAsync();
        using var tree = temp;

        await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "one", Model: "glm-5.4", Name: "older"), Token);
        await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "two", Model: "glm-5.4", Name: "newer"), Token);
        HeldElsewhere(temp, "newer");

        var listed = await service.ListAsync(temp.Path, json: false, Token);
        var lines = listed.Details!.ToList();

        Assert.Equal(HarnessExit.Success, listed.ExitCode);
        Assert.True(
            lines.FindIndex(line => line.StartsWith("newer  ", StringComparison.Ordinal))
                < lines.FindIndex(line => line.StartsWith("older  ", StringComparison.Ordinal)),
            "newest first");
        Assert.Contains(listed.Details!, line => line.StartsWith("newer  ", StringComparison.Ordinal) && line.EndsWith(", open now", StringComparison.Ordinal));
        Assert.Contains(listed.Details!, line => line.StartsWith("older  ", StringComparison.Ordinal) && !line.EndsWith(", open now", StringComparison.Ordinal));

        var json = await service.ListAsync(temp.Path, json: true, Token);
        var document = JsonNode.Parse(Assert.Single(json.Data))!.AsObject();
        var tasks = document["sideTasks"]!.AsArray();

        Assert.Equal(2, tasks.Count);
        Assert.Equal("newer", (string)tasks[0]!["name"]!);
        Assert.True((bool)tasks[0]!["open"]!);
        Assert.False((bool)tasks[1]!["open"]!);
    }

    /// <summary>
    /// The listing says what a side-task has cost so far while its agent works: what its record holds, and what the run under
    /// way was said to use, at the configured prices. A run that ended is in the record alone, one of a side-task no process
    /// holds is not counted, and a stream that does not read leaves the record's cost. The document says it in a member of its
    /// own, beside the record's cost. Red where the record alone is read (SideTaskService.UnderWay), and where the document
    /// leaves it out (SideTaskReports.List).
    /// </summary>
    [Fact]
    public async Task TheListing_SaysTheCostSoFar_WhileATurnRuns()
    {
        var (harness, temp, service, _, _) = await RepoAsync();
        using var tree = temp;
        await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "one", Model: "glm-5.4", Name: "task"), Token);
        async Task<string> Cost()
        {
            var line = Assert.Single((await service.ListAsync(temp.Path, json: false, Token)).Details!, line => line.StartsWith("task  ", StringComparison.Ordinal));
            return line[(line.IndexOf("turn(s), ", StringComparison.Ordinal) + 9)..];
        }

        async Task<(string? Usd, string? SoFar)> Told()
        {
            var one = JsonNode.Parse((await service.ListAsync(temp.Path, json: true, Token)).Data!.Single())!["sideTasks"]!.AsArray().Single()!;
            Assert.True(one.AsObject().ContainsKey("costSoFar"));
            return (one["costUsd"]?.ToJsonString(), one["costSoFar"]?.ToJsonString());
        }

        var before = await Cost();
        Assert.DoesNotContain("so far", before, StringComparison.Ordinal);
        Assert.Equal((null, null), await Told());

        void Said(params AgentEvent[] events)
        {
            using var stream = StoredStream.Open(harness.FileSystem, new SideTaskLayout(Path.Combine(temp.Path, ".side-tasks"), "task").Directory, new Masking());

            foreach (var said in events)
            {
                Assert.True(stream.EmitAsync(said).IsCompletedSuccessfully);
            }
        }

        var used = new AgentUsage(1_000_000, 100_000, 0, 0, 0, 0);
        Said(new RunStarted(1), new UsageReported(used, used));
        Assert.Equal(before, await Cost());

        HeldElsewhere(temp, "task");
        Assert.Equal("at least 0 USD (the rest is not known: what its ended turns cost was not said) so far, open now", await Cost());

        Said(new RunStarted(1), new SessionStarted("zai-api", "glm-5.4", "0", [], [], HandedConversation: false), new UsageReported(used, used));
        Assert.Equal("at least 1.84 USD (the rest is not known: what its ended turns cost was not said) so far, open now", await Cost());
        Assert.Equal((null, """{"usd":1.84,"atLeast":true,"uncounted":"what its ended turns cost was not said"}"""), await Told());

        Said(new RunFinished(AgentRunStatus.Completed));
        Assert.Equal(before + ", open now", await Cost());

        File.AppendAllText(Path.Combine(new SideTaskLayout(Path.Combine(temp.Path, ".side-tasks"), "task").Directory, StoredStream.FileName), "no event\n");
        Assert.Equal(before + ", open now", await Cost());

        // The first turn of one that has none yet, whose record holds no cost: the run's alone.
        var began = new SideTaskRecord("task", DateTimeOffset.UnixEpoch);
        var root = Path.Combine(temp.Path, ".side-tasks");
        var first = SideTaskReports.List(root, [(new SideTaskLayout(root, "task"), began, true)], json: false, underWay: new Dictionary<string, FlowDollars> { ["task"] = new(1.84) });
        Assert.EndsWith("  no model yet  0 turn(s), 1.84 USD so far, open now", first.Details![0], StringComparison.Ordinal);
        var document = SideTaskReports.List(root, [(new SideTaskLayout(root, "task"), began, true)], json: true, underWay: new Dictionary<string, FlowDollars> { ["task"] = new(1.84) }).Data!.Single();
        Assert.Equal("""{"usd":1.84,"atLeast":false,"uncounted":null}""", JsonNode.Parse(document)!["sideTasks"]![0]!["costSoFar"]!.ToJsonString());
    }

    /// <summary>
    /// The listing lists every side-task it can read beside those it cannot - an owner, a record that does not read - each
    /// named with why and the way on, and ends in the code they do. Red where the first that does not read ends the listing
    /// (SideTaskService.ListAsync, SideTaskStore.List).
    /// </summary>
    [Fact]
    public async Task TheListing_NamesASideTaskThatDoesNotRead_BesideEveryOneThatDoes()
    {
        var (_, temp, service, _, _) = await RepoAsync();
        using var tree = temp;

        foreach (var name in new[] { "broken", "held", "whole" })
        {
            await service.RunAsync(new SideTaskCall(temp.Path, Prompt: "one", Model: "glm-5.4", Name: name), Token);
        }

        var root = Path.Combine(temp.Path, ".side-tasks");
        File.WriteAllText(new SideTaskLayout(root, "broken").TaskFile, "not a record");
        File.WriteAllText(new SideTaskLayout(root, "held").OwnerFile, "not an owner");

        var lines = await service.ListAsync(temp.Path, json: false, Token);
        var json = await service.ListAsync(temp.Path, json: true, Token);

        const string Summary = "1 side-task(s) listed; 2 side-task(s) could not be read: 'broken', 'held'";
        Assert.Equal((HarnessExit.Refused, Summary), (lines.ExitCode, lines.Message));
        Assert.StartsWith("whole  ", lines.Details![0], StringComparison.Ordinal);
        Assert.StartsWith("broken  unreadable: ", lines.Details![1], StringComparison.Ordinal);
        Assert.EndsWith($"Next: put right what it names, or remove '{new SideTaskLayout(root, "broken").Directory}'", lines.Details![1], StringComparison.Ordinal);

        // Whether another process works in it cannot be told, so nothing offers to remove it.
        Assert.EndsWith($"Next: put right what it names, then {OrchestrationReports.Line(SideTaskService.ListCommand)} looks at it again", lines.Details![2], StringComparison.Ordinal);

        var document = JsonNode.Parse(Assert.Single(json.Data))!;
        Assert.Equal((HarnessExit.Refused, Summary), ((int)document["exitCode"]!, (string?)document["summary"]));
        Assert.Equal(["whole"], document["sideTasks"]!.AsArray().Select(one => (string?)one!["name"]));
        Assert.Equal(["broken", "held"], document["unreadable"]!.AsArray().Select(one => (string?)one!["name"]));
    }

    /// <summary>
    /// The live run a write of the configuration is told of is found past a run whose owner does not read. Red where that
    /// owner's refusal ends the look, and with it the turn that wrote (SideTaskService.LiveRunOf).
    /// </summary>
    [Fact]
    public async Task TheLiveRun_IsFoundPastARunWhoseOwnerDoesNotRead()
    {
        var (harness, temp, service, _, _) = await RepoAsync();
        using var tree = temp;
        var repository = new HarnessLayout(temp.Path, temp.Path);

        foreach (var name in new[] { "r1", "r2" })
        {
            harness.OrchestrationStore.WriteOrchestrator(
                OrchestratorLayout.Of(repository, name),
                new OrchestratorRecord { Kind = OrchestratorRecord.KindName, Name = name, Model = "flow-engine", Parallel = 2, CreatedAt = DateTimeOffset.UnixEpoch });
        }

        File.WriteAllText(OrchestratorLayout.Of(repository, "r1").OwnerFile, "not an owner");
        Assert.Null(service.LiveRunOf(repository));

        var identity = new ProcessIdentity(new HostPlatform());
        JsonStateFile.Write(
            new PassThroughFileSystem(new PhysicalFileSystem(FilePermissionsFactory.Create())),
            OrchestratorLayout.Of(repository, "r2").OwnerFile,
            new RunOwner(identity.CurrentMachine, identity.CurrentId, DateTimeOffset.UtcNow, identity.Current),
            TestContext.Current.CancellationToken);

        Assert.Equal("r2", service.LiveRunOf(repository));
    }

    /// <summary>
    /// The terminal's interrupts are counted for the side-task and said by their place in the count and by whether a turn
    /// was there to cut - the first cuts the turn where one runs, a second ends the chat - and a hang-up is one more, after
    /// which nothing more is said. A first interrupt with no turn to cut - the side-task being set up - never says a turn
    /// was cut.
    /// </summary>
    [Theory]
    [InlineData(true, true, SideTaskTerminal.ChatCut)]
    [InlineData(true, false, SideTaskTerminal.ChatIdle)]
    [InlineData(false, true, SideTaskTerminal.OneShotCut)]
    [InlineData(false, false, SideTaskTerminal.OneShotStopped)]
    public void TheTerminalsInterrupts_AreCountedAndSaid_ByWhetherATurnTookThem(bool chat, bool turning, string first)
    {
        var harness = new HarnessFactory();
        var terminal = new SideTaskTerminal(harness.Output, chat);
        var cut = 0;

        if (turning)
        {
            terminal.Interrupts.WhileTurning(_ =>
            {
                cut++;
                return true;
            });
        }

        terminal.Interrupted();
        Assert.False(terminal.Interrupts.Ended.IsCompleted);
        terminal.HungUp();

        Assert.Equal((2, true, turning ? 2 : 0), (terminal.Interrupts.Presses, terminal.Interrupts.Ended.IsCompleted, cut));
        Assert.Equal(
            [$"{SideTaskService.RunCommand}: WARN - {first}"],
            harness.StandardError.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    /// <summary>The real file system, whose reads of a side-task's owner file another program's hold refuses a number of times.</summary>
    private sealed class HeldOwner(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        private int _refusals;

        /// <summary>How many are refused yet.</summary>
        public int Refusals { get => Volatile.Read(ref _refusals); set => Volatile.Write(ref _refusals, value); }

        /// <inheritdoc/>
        public override Stream OpenRead(string path)
        {
            if (Refusals > 0 && path.EndsWith(SideTaskLayout.OwnerSuffix, StringComparison.Ordinal))
            {
                Refusals--;
                throw HeldReads.Refusal();
            }

            return base.OpenRead(path);
        }
    }
}
