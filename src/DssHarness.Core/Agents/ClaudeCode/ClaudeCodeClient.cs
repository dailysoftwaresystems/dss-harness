using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using DssHarness.Core.Agents.ClaudeApi;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Agents.ClaudeCode;

/// <summary>
/// The Claude Code client: every launch a new session, streamed both ways, the engine its host. It writes the
/// <c>initialize</c> request and the prompt, answers every call the launch asks about from the agent's own policy, sends
/// back an answer that does not read against its schema, gives the agent what the engine tells it while it works, asks it
/// for a handoff when the run pauses, and turns everything the launch says into the run's events - which the runner writes
/// as the step's stored stream as they come. No launch is resumed and none keeps a session file: one it leaves all the
/// same is removed.
/// </summary>
/// <remarks>
/// <para>
/// The model is the engine's to choose. Every message the launch writes names the model that wrote it, and one written by
/// any model but the one asked for ends the step <see cref="AgentRunStatus.WrongModel"/>: a step configured for one model
/// and run on another has not done what it was configured to do.
/// </para>
/// <para>
/// A turn of the run's is one answer of the model's, as on the API clients and as Claude Code counts the turns its
/// <c>--max-turns</c> holds: each response the launch writes - its lines sharing one message id, a line that names none its
/// own - counted over every launch as it arrives, the run's <see cref="AgentRunResult.Turns"/>. Claude Code counts its
/// <c>--max-turns</c> afresh for each message it takes, so the harness holds a launch to the step's turns over every message
/// itself (<see cref="Launch.NoTurnLeft"/>, asked as each answer arrives). The engine's own exchanges
/// with a launch - each message of the engine's a turn took, which may hold many answers - number the turns' events
/// (<see cref="TurnStarted"/>, <see cref="TurnFinished"/>), and each exchange's end says the answers it held
/// (<see cref="TurnFinished.Answers"/>).
/// </para>
/// <para>
/// A launch that signs in with a key is given its entry's key; one Claude Code reports invalid is passed over, and where
/// the step had done no work yet the next key is given a new launch with the step's prompt. Work a key refused part way
/// through leaves for the engine's fallback, which goes on from what it stored.
/// </para>
/// <para>
/// Every tool a launch has is served by the engine's tool server (<see cref="AgentToolServer"/>): the tool runtime's tools
/// of the agent's capabilities - its file tools, its reads of history and of this tool's own state, and the web's -
/// read_result, which every step is given, and the run's graph, leg tools and search_issues,
/// from one MCP server of type <c>sdk</c>, the one <c>--mcp-config</c> names, served in the engine's own process over the
/// launch's control channel. Each call of it is asked of the engine first, by its ask rule, and run by the tool runtime as
/// on the API clients; a call the engine never allowed runs nothing and fails the step. Claude Code's own shell and file
/// tools are given no launch - a side-task keeps its own web tools alone - so no command and no file of an agent's is
/// opened by Claude Code's own process.
/// </para>
/// <para>
/// Nothing the launch is waited on for has a time of the client's own: its answer to the host's <c>initialize</c> request,
/// and its end once its input was closed, are each waited on to their end - told every <see cref="Waits.SaidEvery"/>
/// as every wait of the harness is - and ended by the step's own time, its stop, or an ending that ends the launch at once.
/// </para>
/// </remarks>
/// <param name="processes">Starts the launch.</param>
/// <param name="fileSystem">Writes what the launch is given and what it leaves beside the stream.</param>
/// <param name="platform">The machine's case rule and home, for the policy and Claude Code's directory.</param>
/// <param name="sessions">Where the contained launch records its session, so a killed engine's launch is ended by the next command.</param>
/// <param name="clock">When each thing happened, the bounds of a handoff, and how long each wait of a launch has lasted.</param>
/// <param name="tools">The host of the tool runtime the engine's tool server answers from - every launch takes its tools from it, read_result at the least.</param>
/// <param name="environment">The tool's own environment, which a launch would otherwise inherit; the process's where none is given.</param>
/// <exception cref="ArgumentNullException">A service is null - the tool runtime's host among them, without which no launch would have a tool.</exception>
public sealed class ClaudeCodeClient(
    IProcessRunner processes,
    IFileSystem fileSystem,
    IHostPlatform platform,
    ChildSessions sessions,
    TimeProvider clock,
    AgentToolHost tools,
    Func<IReadOnlyDictionary<string, string>>? environment = null) : IAgentClient
{
    /// <summary>The client's key under <c>agentClients</c>.</summary>
    public const string ClientName = "claude-code";

    /// <summary>How long a launch has to take the interrupt before it is ended whole.</summary>
    public static readonly TimeSpan InterruptBound = TimeSpan.FromSeconds(10);

    /// <summary>The id of the host's <c>initialize</c> request, which its answer names.</summary>
    public const string InitializeId = "initialize";


    /// <summary>What a run that is no chat's - a one shot - ends with where its interrupt cut its turn: every client's words for it.</summary>
    public const string TurnCut = AgentTurnInterrupt.Cut;

    /// <summary>The id of the interrupt a launch asks of itself where the person left the chat while a turn ran or a line waited.</summary>
    private const string LeaveInterruptId = "chat-leave";

    /// <summary>The stop reason of a message the model declined to write.</summary>
    private const string Declined = "refusal";

    /// <summary>The control request that carries a message of an MCP server the host serves.</summary>
    private const string McpMessage = "mcp_message";

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly IProcessRunner _processes = processes ?? throw new ArgumentNullException(nameof(processes));
    private readonly IFileSystem _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
    private readonly IHostPlatform _platform = platform ?? throw new ArgumentNullException(nameof(platform));
    private readonly ChildSessions _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
    private readonly TimeProvider _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly Func<IReadOnlyDictionary<string, string>> _environment = environment ?? AgentChildEnvironment.Own;
    private readonly AgentToolHost _tools = tools ?? throw new ArgumentNullException(nameof(tools));

    /// <summary>The host of the tool runtime the engine's tool server answers from - every launch takes its tools from it, read_result at the least.</summary>
    internal AgentToolHost Tools => _tools;

    /// <summary>
    /// Awaited by a launch's pump once a message is posted, before it hands what was posted to the loop: what a test holds
    /// the pump at, so a message posted stands untaken as the launch's loop reads on - an answer checked with it waiting
    /// (the launch's GoesOnPastTheAnswer) - never by a wait on the clock. Null where nothing holds it; given as the client
    /// is made, never changed after.
    /// </summary>
    internal Func<Task>? PumpHeld { get; init; }

    /// <summary>What this client can do, as the capabilities table states it.</summary>
    public static AgentClientCapabilities Descriptor { get; } = new(
        Streaming: true,
        Thinking: true,
        WritableWhileWorking: true,
        GoesOnWith: AgentConversationHandling.Rendered,
        SchemaEnforcedOutput: true,
        FileAndCommandTools: AgentToolsOwner.Harness,
        Web: AgentToolsOwner.Harness,
        ReportsCost: true,
        EffortLevels: Kind.Efforts,
        ProviderType: Kind.ProviderType,
        ToldModelBy: "--model with the id")
    {
        // Claude Code sends no prompt that would leave less than this of the window: in the probe's recording full-context.jsonl,
        // its window 50,000 tokens, it sent one of 22,351 and refused the next, about 11,000 longer. How much it keeps exactly it
        // does not say; what the recording shows it sends leaves this much, and a handoff asked that little earlier costs nothing.
        ContextKeptBack = 28_000,
    };

    /// <summary>The client's kind, as the tool builds it in.</summary>
    private static AgentClientKind Kind => AgentProviders.ClientKinds.First(kind => kind.Name == ClientName);

    /// <inheritdoc/>
    public string Name => ClientName;

    /// <inheritdoc/>
    public AgentClientCapabilities Capabilities => Descriptor;

    /// <inheritdoc/>
    public async Task<AgentRunResult> RunAsync(AgentRun run, IAgentEventSink events, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(events);

        var began = _clock.GetTimestamp();

        if (run.Model is not { Length: > 0 } model)
        {
            return NotStarted(AgentNotStartedBecause.ConfigurationWrong, AgentEndings.NoModel, run);
        }

        if (run.Program is not { Length: > 0 } program)
        {
            return NotStarted(AgentNotStartedBecause.ProgramMissing, "no Claude Code program was found ready for this launch", run);
        }

        if (run.Ground is not { } ground)
        {
            return NotStarted(AgentNotStartedBecause.ConfigurationWrong, AgentEndings.NoPolicy, run);
        }

        IReadOnlyList<AgentKey?> keys = run.Credential is { } credential && credential.Auth != AgentAuth.Login ? [.. credential.Keys] : [null];

        if (keys.Count == 0)
        {
            return NotStarted(AgentNotStartedBecause.KeyMissing, AgentEndings.NoKey(run.Credential!.Auth), run);
        }

        // The user's settings are read by every launch: one that would give it a credential refuses the run before any
        // launch, and the file and its digest are what each launch's record names.
        var settings = ClaudeUserSettings.Read(_fileSystem, Transcripts(run).ConfigDirectory, run.Credential?.Auth ?? AgentAuth.Login);

        if (settings.Refusal is { } refusal)
        {
            return NotStarted(AgentNotStartedBecause.ConfigurationWrong, refusal, run);
        }

        // Claude Code's own process opens no agent's file and runs nothing of the agents' work: --tools names a side-task's own web
        // tools alone, and every other tool the launch has is the engine's tool server's.
        var totals = new Totals();
        var tools = ClaudeCodeTools.Of(ground.Given, ground.SideTask);
        var policy = new AgentPolicy(_fileSystem, _platform, ground);

        // The runtime's tools the launch takes from the engine's tool server: every one the runtime offers the step - its
        // file tools, its reads of history and of this tool's own state and the web's by the step's capabilities, read_result
        // to every step, and the run's graph, leg tools and search_issues
        // where the run gives them - each with an ask rule, from the one owner the API clients' tools come from
        // (AgentTools.Offered), so the launch is never told to take a tool the server does not list.
        var served = ClaudeCodeTools.Served(AgentTools.Offered(ground, AgentToolOffer.Of(run)));
        AgentRunResult? ended = null;

        try
        {
            for (var entry = 0; ; entry++)
            {
                // Each launch's records of its calls, and the tool runtime its engine's tool server answers through, its own.
                LaunchOutcome outcome;

                using (var records = new AgentCallRecords(_fileSystem, run, _clock, events))
                using (var runtime = _tools.Serve(run, events, records, served))
                {
                    outcome = await new Launch(this, run, model, program, events, policy, tools, served, keys[entry], settings, totals, records, runtime).RunAsync(cancellationToken).ConfigureAwait(false);
                }

                if (outcome.KeyRefused && keys[entry] is { } refused)
                {
                    totals.Refused.Add(refused.Name);
                    run.KeyRefused?.Invoke(refused.Name);

                    // A chat's run is one launch: a second would answer the chat's first message again, on the channel the
                    // first had read the person's lines from. The refused key ends it, and the walk moves the chat on. The
                    // next key's launch begins a new conversation with the step's prompt: what reached the refused one's
                    // agent is given back for it to take first, as the walk gives back wherever it begins one.
                    if (entry + 1 < keys.Count && !totals.Worked && !run.Chat)
                    {
                        run.Messages.GiveBack(outcome.Result.Reached);
                        await events.EmitAsync(FallbackStarted.KeyRefused(
                            model, run.Provider ?? string.Empty, ClientName, refused.Name, keys[entry + 1]!.Name,
                            $"Claude Code reported {refused.Name} invalid", "a new launch with the step's prompt",
                            totals.Answers, threwAway: false)).ConfigureAwait(false);
                        continue;
                    }
                }

                return ended = Finished(outcome.Result, run, totals, _clock.GetElapsedTime(began));
            }
        }
        finally
        {
            // Raised, the run answers nothing: what its launches did and used until then is told, for the run's result to hold.
            if (ended is null)
            {
                run.Raised?.Invoke(Finished(new AgentRunResult(AgentRunStatus.Failed) { MessagesAnswered = totals.Settled }, run, totals, _clock.GetElapsedTime(began)));
            }
        }
    }

    /// <summary>A run that never began, and why.</summary>
    private static AgentRunResult NotStarted(AgentNotStartedBecause because, string why, AgentRun run)
        => AgentEndings.NotStarted(ClientName, because, why, run.Model, run.Mask);

    /// <summary>A launch's result with what every launch of the run used, said, refused and left.</summary>
    private static AgentRunResult Finished(AgentRunResult result, AgentRun run, Totals totals, TimeSpan duration)
        => result with
        {
            Model = run.Model,
            Turns = totals.Answers,
            ToolCalls = totals.Calls,
            Denials = totals.Denials,
            WebRequests = totals.WebRequests,
            FilesWritten = totals.FilesWritten,
            Files = totals.Files.All,
            Written = totals.Files.Written,
            Duration = duration,
            Session = totals.Session,
            Usage = totals.Used.Report(totals.Cost is { } reported ? new AgentCost(Reported: reported) : null),
            Served = [.. totals.Used.Served],
            KeysRefused = [.. totals.Refused],
            SessionFilesRemoved = [.. totals.Removed],
            Uncontained = [.. totals.Uncontained],
        };

    /// <summary>Claude Code's directory and transcripts as a launch of <paramref name="run"/> reads them: its credential's directory, else the tool's own.</summary>
    private ClaudeTranscripts Transcripts(AgentRun run)
        => new(
            _fileSystem,
            _platform,
            name => name == ClaudeTranscripts.ConfigDirectoryVariable && run.Credential?.ConfigDirectory is { Length: > 0 } directory
                ? directory
                : _environment().GetValueOrDefault(name));

    /// <summary>What every launch of a run adds to.</summary>
    private sealed class Totals
    {
        /// <summary>
        /// The engine's exchanges with the run's launches: each message of the engine's a launch took that began a turn,
        /// numbered from one over every launch - what the turns' events are numbered by (<see cref="TurnStarted"/>,
        /// <see cref="TurnFinished"/>).
        /// </summary>
        public int Exchanges { get; set; }

        /// <summary>
        /// The run's turns: the model's answers over every launch of it, one response each, counted as each first arrives
        /// (<see cref="AgentRunResult.Turns"/>).
        /// </summary>
        public int Answers { get; set; }

        /// <summary>The id of every response counted among <see cref="Answers"/>: the lines of one response are one answer.</summary>
        public HashSet<string> Answered { get; } = new(StringComparer.Ordinal);

        public int Calls { get; set; }

        public int Denials { get; set; }

        public int WebRequests { get; set; }

        public int FilesWritten { get; set; }

        /// <summary>The files the calls of every launch's tool server read and wrote: Claude Code's own process opens none.</summary>
        public AgentFilesTouched Files { get; } = new();

        public bool Worked { get; set; }

        /// <summary>Whether the run did anything that stands: a call ran, or a turn ended.</summary>
        public bool Acted { get; set; }

        public string? Session { get; set; }

        public decimal? Cost { get; set; }

        public AgentUsageTally Used { get; } = new();

        public List<string> Refused { get; } = [];

        public List<string> Removed { get; } = [];

        public List<string> Uncontained { get; } = [];

        /// <summary>How many of a chat's messages its launch settled, as the launch ended (<see cref="AgentRunResult.MessagesAnswered"/>); null for every run but a chat's.</summary>
        public int? Settled { get; set; }
    }

    /// <summary>
    /// How one launch ended: its result, whether the key it signed in with was refused, and whether the child is ended at
    /// once - a launch that did what it was never let do, that the engine is not the host of, or that stalled is not waited
    /// on to end by itself.
    /// </summary>
    private sealed record LaunchOutcome(AgentRunResult Result, bool KeyRefused = false, bool KillNow = false);

    /// <summary>What reaches a launch's one loop, in the order it reached it.</summary>
    private abstract record Arrival
    {
        public sealed record Line(string Text) : Arrival;

        public sealed record Ended(Task<ProcessResult> Process) : Arrival;

        public sealed record HandoffAsked(AgentHandoffAsked Asked) : Arrival;

        /// <summary>A message of the engine's, the <paramref name="Taken"/>th the launch took from the run's (from zero).</summary>
        public sealed record Posted(AgentMessage Message, int Taken) : Arrival;

        public sealed record Bound(string Why, Handing While) : Arrival;

        /// <summary>A wait of the launch's told where it stands (<see cref="WaitTold.Line"/>), said as a notice of the step's.</summary>
        public sealed record Told(string Said) : Arrival;

        /// <summary>A call of the engine's tool server answered, to send back on the request that carried it.</summary>
        public sealed record Served(string RequestId, AgentToolServerMessage.Call Call, JsonObject Reply, AgentToolCallResult? Result) : Arrival;

        /// <summary>A call of the engine's tool server the runtime failed on, a fault of the engine's own.</summary>
        public sealed record ServeFailed(string RequestId, AgentToolServerMessage.Call Call, Exception Fault) : Arrival;

        /// <summary>The stall bound of a message the launch had not taken, counted from when <paramref name="Taken"/> messages were taken.</summary>
        public sealed record Untaken(int Taken) : Arrival;

        /// <summary>
        /// The messages of a chat ended: the person left, and a launch that was held open between their messages ends
        /// with its last text.
        /// </summary>
        public sealed record ChatEnded : Arrival;

        /// <summary>The engine interrupted the agent's current turn alone, the launch left open for the chat's next message.</summary>
        public sealed record TurnInterrupted : Arrival;

        /// <summary>The bound a launch the person left reads on to its cut turn's result in passed.</summary>
        public sealed record LeaveBound : Arrival;

        /// <summary>A chat's interrupt asked before the launch's init has waited for that init as long as an interrupt is waited on.</summary>
        public sealed record CutBound : Arrival;
    }

    /// <summary>Where a launch stands with the handoff.</summary>
    private enum Handing
    {
        No,
        Interrupting,
        Asking,
    }

    /// <summary>
    /// One launch: one process, and the one loop that reads everything that reaches it, in order - its calls recorded in
    /// <paramref name="records"/>, and every tool of the engine's tool server answered through <paramref name="runtime"/>.
    /// </summary>
    private sealed class Launch(
        ClaudeCodeClient client,
        AgentRun run,
        string model,
        string program,
        IAgentEventSink events,
        AgentPolicy policy,
        IReadOnlyList<string> tools,
        IReadOnlyList<string> served,
        AgentKey? key,
        ClaudeUserSettings.Reading settings,
        Totals totals,
        AgentCallRecords records,
        AgentToolRuntime runtime)
    {
        // Every tool the launch has, as Claude Code names it: a side-task's own web tools --tools names, and those of the
        // engine's tool server.
        private readonly IReadOnlyList<string> _given = [.. tools, .. served.Select(ClaudeCodeTools.ServedName)];

        // Each call of the engine's tool server running, by its request's id, and each the server answered, by the call's
        // id, with the file the runtime kept its whole answer in and whether its tool ran - a call the runtime refused, or
        // whose input did not read, Claude Code gives back as any tool's error, which it says ran.
        private readonly Dictionary<string, CancellationTokenSource> _serving = new(StringComparer.Ordinal);
        private readonly List<Task> _calling = [];
        private readonly Dictionary<string, AgentToolCallResult> _servedFiles = new(StringComparer.Ordinal);

        /// <summary>The answers given to the schema that Claude Code has not yet said it took, by their calls' ids.</summary>
        private readonly Dictionary<string, JsonNode?> _structured = new(StringComparer.Ordinal);
        private readonly AgentToolServer _server = new(runtime);

        // The tool runtime the server serves through, which keeps what each call a stop ended left (TakeStopLeft).
        private readonly AgentToolRuntime _runtime = runtime;
        private CancellationToken _ending;

        private readonly Channel<Arrival> _arrivals = Channel.CreateUnbounded<Arrival>(new UnboundedChannelOptions { SingleReader = true });

        /// <summary>Held while the engine's messages, their end and the run's interrupt are handed to the loop, so each reaches it in the order it was given.</summary>
        private readonly Lock _handingOn = new();

        // How many of the messages handed to the loop (_taking) the loop has read: an end the launch decides is the run's
        // only where none it was handed waits to be read.
        private int _postedRead;

        // Every message of the engine's the launch took from the run's and handed to the loop, in the order taken (under
        // _handingOn), each given as Claude Code echoes the line it was written in: what the launch took and never gave is
        // given back as it ends (GiveBackUnsaid), and no more is taken once it has.
        private readonly AgentMessageTaking _taking = new(run.Messages);

        // The model's answers this launch wrote, and when its process was started: what the step's turns and its duration
        // hold it to (NoTurnLeft).
        private int _answers;
        private long _began;
        private TimeSpan _heldBefore;
        private readonly Channel<string> _input = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });
        private readonly Dictionary<string, (string Tool, string Input, JsonNode? Asked, long Started)> _calls = new(StringComparer.Ordinal);
        private readonly Dictionary<int, string> _callAt = [];

        // Every call the engine was asked about, by its id, with the tool it was asked about and whether it allowed it.
        private readonly Dictionary<string, (string Tool, bool Allowed)> _decided = new(StringComparer.Ordinal);

        // Every request of the launch's the engine answered, by its id.
        private readonly HashSet<string> _answered = new(StringComparer.Ordinal);

        // Every call of the engine's tool server run, by its id: each runs once.
        private readonly HashSet<string> _served = new(StringComparer.Ordinal);

        // The launch's answer to the host's initialize request, whichever way it answered: what the wait for it waits on.
        private readonly TaskCompletionSource<bool> _initializeAnswered = new(TaskCreationOptions.RunContinuationsAsynchronously);

        // Every call Claude Code refused by itself, by its id: each is told once, by its permission_denied line, its
        // result, or both.
        private readonly HashSet<string> _refused = new(StringComparer.Ordinal);
        private readonly string _session = run.SessionId ?? Guid.NewGuid().ToString("D");
        private readonly string _auth = run.Credential?.Auth ?? AgentAuth.Login;

        private AppendLog? _control;
        private readonly AgentCallRecords _records = records;

        // Whether the launch's init was read and held to what it was given; and what waits to be written until it is, in the
        // order it came: every message of the engine's and every interrupt. Given more than its prompt before its init,
        // Claude Code was seen to begin before it said what it runs as, which is refused. A message is said to be sent, and
        // carried, only as it is written, so one a launch that ended before its init never got is given back (GiveBackUnsaid).
        private bool _started;
        private readonly Queue<Func<Task>> _afterItsInit = new();

        // How many messages posted wait there, and how many a chat's interrupt asked before the init found, written or waiting:
        // those it drops where the init never comes.
        private int _postedBeforeItsInit;
        private int _cutBeforeItsInit;
        private bool _initialized;
        private string? _version = run.ProgramVersion;
        private bool _inTurn;

        // How many of the model's answers the turn under way - or the one last ended - holds, which its end says.
        private int _turnAnswers;

        // What the turn under way used, answer by answer, as each ended: told as it was, so the run's budget is charged while
        // its agent works and a launch cut before its turn's result loses none of it.
        private AgentUsage _turnUsed = AgentUsage.None;

        // What the answer being written has used so far, as its start said it - what it read, and next to nothing of what it
        // writes, which its stop alone says - by the one reader of the API's usage; null while none is, or it said nothing.
        private ClaudeApiUsage? _answerUsed;

        // What the launch's ended turns used of the model serving it, and of each other its program asked beside the agent with what
        // that cost: what Claude Code's account of the launch, which only grows, is read past at a turn's end. That account, and its cost,
        // begin at nothing with each launch only because none is started with --resume (ClaudeLaunch): one that was would hold what
        // the launches before it used, to be read past as well. And whether
        // the launch's cache writes are kept for the hour, as its answers say, for that account says no lifetime.
        private AgentUsage _launchUsed = AgentUsage.None;
        private readonly Dictionary<string, (AgentUsage Usage, decimal CostUsd)> _besideUsed = new(StringComparer.Ordinal);
        private bool _writesForAnHour;

        // Whether a request of the turn under way may be at work: from the turn's beginning, and from the last result of a call the
        // answer before it made, till an answer's stop says all that it used.
        private bool _requestAtWork;

        // The ids of the messages written that no turn has taken yet, in the order they were written.
        private readonly List<string> _pending = [];
        private int _taken;

        // How many of the messages taken a turn answered - every one taken before a turn that ended well, or that a chat's
        // interrupt cut, of a turn begun before the person left - and how many a chat's interrupts dropped, which the
        // person was told to send again, whenever the receipt that says so arrives: together, in order, the messages a
        // chat's run settled, the rest its to send again.
        private int _answeredTaken;
        private int _dropped;

        /// <summary>How many of a chat's messages are settled: those turns took and answered, and those interrupts dropped; null for every run but a chat's.</summary>
        private int? Settled => run.Chat ? _answeredTaken + _dropped : null;

        private string? _declined;
        private AgentAccountLimit? _limit;
        private DateTimeOffset? _resets;
        private readonly StructuredOutputGate? _gate = run.Output is { } output ? new(output, run.Mask) : null;
        private int _handoffAnswers;

        // The handoff asked in the turn under way as the conversation is nearly full, the id of the last question written, and
        // whether one was taken.
        private readonly AgentFullHandoff _full = new(run.Fill, run.Handoff.MaxAnswers, run.Output);
        private string? _fullQuestion;
        private bool _fullTaken;

        // Whether a turn gave the step's answer before one took that question: the agent had done its work, and the turn that takes
        // the question may take with it what sent that answer back.
        private bool _answeredUntaken;
        private Handing _handing;
        private string? _interruptId;
        private string? _held;
        private bool _keyRefused;
        private string? _lastText;
        private string? _lead;
        private string? _chatText;
        private string? _chatInterruptId;

        // Whether an interrupt that cuts a turn was sent - the person's, or a bound's an answer was begun past - and the
        // result it cuts has not come yet: in a chat that result is the cut turn's end, never the launch's - an interrupted
        // turn ends on an error of its own, and the chat goes on; a one shot ends at its own interrupt's result, on the
        // person's cut or the bound's.
        private bool _chatCut;

        // The messages waiting as that interrupt was written, by id: one its receipt does not drop was taken as it came.
        private HashSet<string> _writtenBeforeTheCut = [];

        // Whether the turn under way began with such a message: an error it ends on is the cut's, not the launch's.
        private bool _turnTakenAsCut;

        // How the launch ends where an answer was begun past a bound it is held to (NoTurnLeft): its turn cut, and the
        // launch ended on that bound at the cut turn's result.
        private AgentRunResult? _pastItsBound;

        // The step's answer set aside at a result a message's turn follows, until that turn's first counted answer: where
        // a bound or the person's cut ends the launch before then, it stands, as on the tool loop.
        private readonly AgentAnswerAside _aside = new();

        // Whether an answer's beginning was read (its message_start piece) and its first line not yet: the bound was asked
        // where it began, and is not asked again at that line (BeganPastItsBoundAsync).
        private bool _begun;
        private decimal _cost;

        // Whether the person left the chat - its messages ended - while a turn ran or a line waited: the launch interrupts
        // the turn, drops the lines, reads on to the cut turn's result within the interrupt's bound, and ends there; and
        // whether its own interrupt for that is still unanswered.
        private bool _leaving;
        private bool _leaveAsked;

        // Whether the turn under way - or the one last ended - began once the person had left: Claude Code took its line
        // only for an interrupt to cut it on the way out, so its end settles nothing, and the line goes on to the chat's
        // next launch.
        private bool _turnAfterLeaving;

        // Whether the launch ended at its last turn's own end: its ending read from that turn's result, or nothing after
        // that turn but the messages ending.
        private bool _withItsLastTurn;

        public async Task<LaunchOutcome> RunAsync(CancellationToken cancellationToken)
        {
            var files = client._fileSystem;
            var directory = run.StepDirectory;
            files.CreateDirectory(directory);

            var settings = Path.Combine(directory, ClaudeLaunch.SettingsFileName);
            var system = Path.Combine(directory, ClaudeLaunch.SystemFileName);

            // The isolation Claude Code's own process runs inside, where it has one: one profile on every mechanism. Every
            // file of the agent's is the tool runtime's, never Claude Code's, and no agent runs a command line.
            var whole = run.Isolation;

            if (whole is not null)
            {
                // Inside it Claude Code can make neither its own directory nor the file it keeps its state in, and it ends
                // at once without them: where it has never run here, each is made as it would make it - the file holding
                // no state yet.
                var own = client.Transcripts(run);
                files.CreateDirectory(own.ConfigDirectory);

                if (!files.FileExists(own.StateFile) && !files.DirectoryExists(own.StateFile))
                {
                    files.WriteAllTextAtomic(own.StateFile, "{}\n", cancellationToken);
                }

                // Its own temporary directory, put away with its records: bubblewrap binds it as its /tmp, which fails where
                // it is not there, no mechanism lets it be made inside, and the launch's directory is its caller's to make.
                // The profile names it - in the run's temp, named for the launch, for a step's of a run; in the launch's own
                // records for a side-task's, a reporter's or an analyst's - for the one owner of the path is the isolation. A launch's profile always names one: ClaudeCodeOf makes it with the profile it gives.
                files.CreateDirectory(whole.Profile.Temp!);
            }

            // A deny rule is left out only where it would cover a root the launch writes, as names compare beneath each root
            // on its own volume: exactly where it cannot say, so no deny is dropped for another place.
            files.WriteAllTextAtomic(settings, ClaudeSettings.Render(_given, run.Ground!, new PathCase.Asking(files).Permitting, isolated: whole is not null, cacheTtl: ClaudeSettings.CacheTtlOf(run.Entries?.Client)), cancellationToken);
            files.WriteAllTextAtomic(system, run.Mask.Redact(SystemPrompt), cancellationToken);

            // The engine's tool server, which every launch takes its tools from - read_result, every step's, at the least.
            var mcp = Path.Combine(directory, ClaudeLaunch.McpFileName);
            files.WriteAllTextAtomic(mcp, ClaudeLaunch.McpConfiguration, cancellationToken);

            var working = run.Workspace.WorkingDirectory;
            var comparison = StringComparer.FromComparison(client._platform.PathComparison);

            // A root that is not there - the run's downloads before its first - is none to Claude Code: what comes to be there
            // is read by the engine's tools, which hold the ground whole.
            var roots = run.Ground!.Roots(client._platform.PathComparison)
                .Where(root => !comparison.Equals(root, working) && files.IsDirectoryOrUnlooked(root))
                .ToList();

            using var control = _control = AppendLog.Open(files, Path.Combine(directory, ClaudeLaunch.ControlFileName));
            using var stderr = AppendLog.Open(files, Path.Combine(directory, ClaudeLaunch.ErrorFileName));
            using var ending = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            using var answering = CancellationTokenSource.CreateLinkedTokenSource(ending.Token);
            _ending = ending.Token;

            var request = new ProcessRequest
            {
                FileName = program,
                Arguments = ClaudeLaunch.Arguments(run, model, _session, tools, roots, settings, system, mcp),
                WorkingDirectory = working,
                Environment = ClaudeLaunch.Environment(run, key, client._environment().Keys),
                StandardInput = ChildInput.WrittenBy((stream, exited) => Pump(_input.Reader, stream, exited)),
                OnOutputLine = line => _arrivals.Writer.TryWrite(new Arrival.Line(line)),
                OutputKept = StreamKept.TailOfWholeLines,

                // A program's text holds what it holds: it is kept a line to a line, as every text a program says is.
                OnErrorLine = line =>
                {
                    foreach (var one in AppendLog.LinesOf(run.Mask.Redact(line)))
                    {
                        stderr.Append(one);
                    }
                },
                ErrorKept = StreamKept.Tail,
                CutLine = run.Mask.Cut,
                Contained = true,
                Isolation = whole,
                SessionRecord = client._sessions.For(directory),
                Timeout = run.Limits.MaxDuration,
                Held = run.Limits.Held,
                OnStarted = run.ProcessStarted,
            };

            totals.Session = _session;

            // The initialize request the SDK sends before anything else, then the prompt: both written before the child
            // reads a line, so nothing it does comes before the engine is its host. Of the engine's nothing but an answer
            // follows them till the launch's init was read (_afterItsInit).
            Control(new JsonObject
            {
                ["type"] = "control_request",
                ["request_id"] = InitializeId,
                ["request"] = new JsonObject { ["subtype"] = "initialize" },
            });
            await SayAsync(await UserPromptAsync(ending.Token).ConfigureAwait(false), AgentMessageKind.FirstPrompt).ConfigureAwait(false);

            _began = client._clock.GetTimestamp();
            _heldBefore = run.Limits.Held?.SoFar ?? TimeSpan.Zero;
            var process = client._processes.RunAsync(request, ending.Token);
            _ = process.ContinueWith(
                ended => _arrivals.Writer.TryWrite(new Arrival.Ended(ended)),
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);

            // The run's pause reaches the loop as it is raised, before anything the launch says after: a turn cut at a bound
            // whose result comes after the asking hands off, and does not end the launch on the bound.
            using var handingOff = run.Handoff.OnAsked(asked => _arrivals.Writer.TryWrite(new Arrival.HandoffAsked(asked)));

            // The person's interrupt reaches the loop in the order they gave it: after each message they posted before it,
            // handed on as it is raised, and before any posted after.
            using var interrupted = run.Interrupt?.WhenAsked(Interrupted);

            // The run's stop gives back what the launch took and never gave at once, on the thread that raises it: before
            // the engine closes the run's messages after it, which then names them untaken whether the launch ends or not.
            using var givingBackAtTheStop = cancellationToken.Register(GiveBackUnsaid);
            var posting = PostAsync(ending.Token);

            // The launch's answer to the host's initialize request is waited on for as long as it takes - a first start
            // that fills Claude Code's own caches, a slow disk, a proxy on its way - told while it does not come, as every
            // wait of the harness is, and ended by the step's own time and its stop alone: never a time of the client's own.
            var initializing = Waits.ForAsync(
                token => _initializeAnswered.Task.WaitAsync(token),
                new WaitWatch($"{Claude} to answer the host's initialize request", Tell, Bound: null, client._clock),
                answering.Token);

            // How the loop ended: its outcome, or the hard stop, once caught - each said once the launch and its calls have
            // ended, with what the calls its end stopped left; neither is a fault of the loop's, which goes on as it came.
            LaunchOutcome? ended = null;
            OperationCanceledException? hardStop = null;

            // What the calls of the engine's tool server the launch's end stopped left, which the tool runtime kept as each
            // ended (AgentToolRuntime.ServeAsync): taken once, however the loop ended, for no reply to such a call is read.
            string? left = null;

            try
            {
                var outcome = await LoopAsync(ending.Token).ConfigureAwait(false);

                // The launch has its outcome: it takes no message of the engine's more, and gives back what it took and
                // never gave, before its end is waited for; what reached its agent its result hands on (Reached).
                GiveBackUnsaid();

                // The loop has its outcome: nothing is waited on for the launch's initialize any more.
                await answering.CancelAsync().ConfigureAwait(false);

                if (outcome.Result.Handoff is { } handoff)
                {
                    await Emit(HandoffAnswered.Of(handoff)).ConfigureAwait(false);
                }
                else if (_handing != Handing.No || _full.Why is not null)
                {
                    // A launch that ended another way while it was asked for its handoff answered none, and says so.
                    await Emit(new HandoffAnswered(false, outcome.Result.Error ?? $"the launch ended {outcome.Result.Status}")).ConfigureAwait(false);
                }

                if (outcome.KillNow)
                {
                    await ending.CancelAsync().ConfigureAwait(false);
                }

                await EndAsync(process, ending.Token).ConfigureAwait(false);

                // A chat's run says how many of the messages it was given are settled, from its own count of what each
                // turn took and what each interrupt dropped, so the chat sends again what no turn answered; and every run
                // whether it ended at its last turn's own end.
                ended = outcome with
                {
                    Result = outcome.Result with
                    {
                        MessagesAnswered = Settled ?? outcome.Result.MessagesAnswered,
                        EndedWithItsLastTurn = _withItsLastTurn,
                        Reached = run.Chat ? [] : _taking.Reached,
                    },
                };
            }
            catch (OperationCanceledException stopped) when (cancellationToken.IsCancellationRequested)
            {
                hardStop = stopped;
            }
            finally
            {
                // A launch still running is ended whole here, however the loop ended: one whose outcome came has ended by
                // itself once its input was closed, or was ended at once; a fault or the hard stop ends it now.
                _input.Writer.TryComplete();

                // Raised or stopped, the launch gives back what it took and never gave all the same, once.
                GiveBackUnsaid();
                await ending.CancelAsync().ConfigureAwait(false);
                await Quietly(posting).ConfigureAwait(false);
                await Quietly(initializing).ConfigureAwait(false);

                // The calls of the engine's tool server still running end with the launch, before its records close: what
                // they asked of the web and were refused is the run's, as on every client. Each said how it ended as an
                // arrival, and none is thrown here.
                await Ended(Task.WhenAll(_calling)).ConfigureAwait(false);

                // And with them each program that goes on past its call's answer.
                await Ended(_runtime.EndGoingOnAsync()).ConfigureAwait(false);
                left = _runtime.TakeStopLeft();
                totals.Settled = Settled;
                totals.Denials += _runtime.Tally.Denials;
                totals.WebRequests += _runtime.Tally.WebRequests;
                totals.FilesWritten += _runtime.Tally.FilesWritten;
                totals.Files.Add(_runtime.Tally.Files, _runtime.Tally.Written);
                totals.Uncontained.AddRange(_runtime.Tally.Uncontained);

                try
                {
                    // A fault of the loop's goes on as it came, and what the calls its end stopped left is said beside it
                    // in the run's stream, before the fault ends the run.
                    if (left is not null && ended is null && hardStop is null)
                    {
                        await Emit(new Notice(Masked(LeftByTheEnd(left))) { SaysLeft = true }).ConfigureAwait(false);
                    }

                    await TurnCutAsync().ConfigureAwait(false);

                    // However the launch ended - its outcome, a fault of the loop's, the hard stop - what its end left is
                    // said once it has gone: what its end could not reach or end, and a session file it kept all the same.
                    await EndedAsync(process).ConfigureAwait(false);
                    await RemoveSessionFileAsync().ConfigureAwait(false);
                }
                catch (OperationCanceledException ex) when (KnownCauses.Stop(ex))
                {
                    // The run stopped with no room left in its record: what is left to say reaches nothing, and how the
                    // launch ended stands as it is.
                }
            }

            if (hardStop is not null)
            {
                // The hard stop ended the loop before the replies of the calls it ended were read: what they left is carried
                // by the stop, said where every stop's leftover is, never dropped with the replies.
                if (left is not null)
                {
                    throw new StoppedLeavingException(left, hardStop.CancellationToken, hardStop);
                }

                ExceptionDispatchInfo.Throw(hardStop);
            }

            return left is null ? ended! : await SaidWithAsync(ended!, left).ConfigureAwait(false);
        }

        /// <summary>
        /// What the calls of the engine's tool server the launch's end stopped left, as a clause of the launch's: the calls
        /// its end stopped, and what they left (<see cref="AgentToolRuntime.TakeStopLeft"/>).
        /// </summary>
        /// <param name="left">What the calls left, as one clause.</param>
        private static string LeftByTheEnd(string left) => $"the launch's end stopped the calls of the engine's tool server still running, and {left}";

        /// <summary>
        /// <paramref name="ended"/>, the launch's own outcome, saying what the calls its end stopped left, once: after the
        /// error its ending says (<see cref="StoppedLeavingException.Told(string, string?)"/>), kept apart from it too
        /// (<see cref="AgentRunResult.StopLeft"/>), so whoever reads how the run ended reads it - its record, the step's end,
        /// an error that takes its place; and where its ending says no error - a run that completed - in the run's stream, as
        /// a call Claude Code cancelled says its own (<see cref="OnServedAsync"/>).
        /// </summary>
        /// <param name="ended">The launch's outcome.</param>
        /// <param name="left">What the calls its end stopped left, as one clause.</param>
        private async Task<LaunchOutcome> SaidWithAsync(LaunchOutcome ended, string left)
        {
            var said = Masked(LeftByTheEnd(left));

            if (ended.Result.Error is { } error)
            {
                return ended with { Result = ended.Result with { Error = StoppedLeavingException.Told(error, said), StopLeft = said } };
            }

            try
            {
                await Emit(new Notice(said) { SaysLeft = true }).ConfigureAwait(false);
            }
            catch (OperationCanceledException stopped) when (KnownCauses.Stop(stopped))
            {
                // The run stopped as the notice waited for room in its record: the stop carries what the calls left on, said
                // where every stop's leftover is.
                throw new StoppedLeavingException(said, stopped.CancellationToken, stopped);
            }

            return ended;
        }

        /// <summary>The system prompt a launch appends to Claude Code's own.</summary>
        private string SystemPrompt => AgentPromptParts.SystemOf(run, AgentPromptParts.NewConversation(Descriptor.GoesOnWith, run));

        /// <summary>The step's prompt, as the first message of a launch.</summary>
        /// <param name="cancellationToken">Stops the making of the continuation the message sends.</param>
        private async Task<string> UserPromptAsync(CancellationToken cancellationToken)
            => run.Compaction is { Length: > 0 } compacted
                ? compacted
                : await AgentPromptParts.FirstMessageAsync(run, AgentPromptParts.NewConversation(Descriptor.GoesOnWith, run), cancellationToken).ConfigureAwait(false);

        /// <summary>Reads what reaches the launch, one thing at a time, until it has ended one way or another.</summary>
        private async Task<LaunchOutcome> LoopAsync(CancellationToken cancellationToken)
        {
            while (true)
            {
                var arrival = await _arrivals.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);

                var outcome = arrival switch
                {
                    Arrival.Line line => await OnLineAsync(line.Text).ConfigureAwait(false),
                    Arrival.Ended ended => await OnEndedAsync(ended.Process).ConfigureAwait(false),
                    Arrival.HandoffAsked asked => await OnHandoffAskedAsync(asked.Asked).ConfigureAwait(false),
                    Arrival.Posted posted => await OnPostedAsync(posted).ConfigureAwait(false),
                    Arrival.Bound bound => Bounded(bound),
                    Arrival.Told told => await SaidAsync(told).ConfigureAwait(false),
                    Arrival.Untaken untaken => untaken.Taken == _taken && _pending.Count > 0 && !_inTurn
                        ? Ends(Failed(AgentRunStatus.Stalled, $"Claude Code did not take the engine's message within {run.Limits.StallSeconds} s ({Claude})"), killNow: true)
                        : null,
                    Arrival.Served answered => await OnServedAsync(answered).ConfigureAwait(false),
                    Arrival.ServeFailed failed => OnServeFailed(failed),
                    Arrival.ChatEnded => ChatEnded(),
                    Arrival.TurnInterrupted => await OnTurnInterruptedAsync().ConfigureAwait(false),
                    Arrival.LeaveBound => _leaving ? Left(withItsLastTurn: false) : null,
                    Arrival.CutBound => await CutUnbegunAsync().ConfigureAwait(false),
                    _ => null,
                };

                if (outcome is not null)
                {
                    return outcome;
                }
            }
        }

        private async Task<LaunchOutcome?> OnLineAsync(string text)
        {
            var line = ClaudeLine.Read(text);

            // What the launch runs as is said by its init before it does anything: one that works before its init has
            // given nothing its tools and its credential could be held to, and nothing it does is taken as its work. The
            // engine's tool server is connected before it, as its init then says.
            if (!_started && line is ClaudeLine.User or ClaudeLine.Piece or ClaudeLine.Assistant or ClaudeLine.ControlRequest { Subtype: not McpMessage } or ClaudeLine.Refusal or ClaudeLine.Result)
            {
                // Kept whole, as every control message is: what it was is what tells why the launch did.
                Record(line.Node);
                return NotHost($"{Claude} began its work before its init said what it runs as, with a line of {line.Named} ({ClaudeLaunch.ControlFileName} keeps it), so its tools and its credential were never held to this launch's: this tool runs Claude Code only as its host");
            }

            switch (line)
            {
                case ClaudeLine.Init init:
                    return await OnInitAsync(init).ConfigureAwait(false);

                case ClaudeLine.User user:
                    return await OnUserAsync(user).ConfigureAwait(false);

                case ClaudeLine.Piece piece:
                    await OnPieceAsync(piece).ConfigureAwait(false);

                    // The answers a nearly full conversation's handoff is waited for in are over with one that called again: the
                    // turn would go on past them, so the launch is ended here.
                    return piece.Kind == "stop" && _handing == Handing.No && _pastItsBound is null && _calls.Count > 0 && _full.NoneIn(calls: true) is { } none
                        ? new LaunchOutcome(AgentEndings.ContextHandedOff(null, none, _full.Why!, run.Mask), KillNow: true)
                        : null;

                case ClaudeLine.Assistant assistant:
                    return await OnAssistantAsync(assistant).ConfigureAwait(false);

                case ClaudeLine.ControlRequest asked:
                    Record(asked.Node);
                    return await OnControlRequestAsync(asked).ConfigureAwait(false);

                case ClaudeLine.ControlResponse answered when _answered.Contains(answered.RequestId):
                    // The launch writes back each answer the engine gave it: kept once, as the engine wrote it.
                    return null;

                case ClaudeLine.ControlResponse answered:
                    Record(answered.Node);
                    return await OnControlResponseAsync(answered).ConfigureAwait(false);

                case ClaudeLine.ControlCancel cancelled:
                    // An ask withdrawn wants no answer: the engine answers each ask as it reads it, so none waits to be.
                    Record(cancelled.Node);
                    return null;

                case ClaudeLine.Refusal refusal:
                    return await OnRefusalAsync(refusal).ConfigureAwait(false);

                case ClaudeLine.RateLimit limit:
                    return OnRateLimit(limit);

                case ClaudeLine.HookStarted hook:
                    // A program of neither the engine's nor Claude Code's, which no isolation of the engine's holds. Claude Code
                    // says none of the events that tell of a session's end, its compaction or a notification.
                    Record(hook.Node);
                    run.RanAHook?.Invoke();
                    return null;

                case ClaudeLine.Retry retry:
                    await Emit(new WaitingToRetry(Masked(retry.Cause), retry.Attempt, retry.Of, retry.Delay, client._clock.GetUtcNow() + retry.Delay)).ConfigureAwait(false);
                    return null;

                case ClaudeLine.Result result:
                    return await OnResultAsync(result).ConfigureAwait(false);

                default:
                    return null;
            }
        }

        private async Task<LaunchOutcome?> OnInitAsync(ClaudeLine.Init init)
        {
            var named = init.Model ?? model;
            _version = init.Version ?? _version;

            // What the launch runs as is held at every turn's init: no tool it was not given, and no credential but the
            // one its way of signing in gave.
            var given = run.Output is null ? _given : [.. _given, ClaudeCodeTools.StructuredOutput];

            if (init.Tools.FirstOrDefault(tool => !given.Contains(tool, StringComparer.Ordinal)) is { } offered)
            {
                return NotHost(ClaudeCodeTools.NeverOffered.Contains(offered, StringComparer.Ordinal)
                    ? $"{Claude} offered the tool '{offered}', which this tool never gives an agent"
                    : $"{Claude} offered the tool '{offered}', which this launch was not given");
            }

            // No MCP server but the engine's own, which every launch takes its tools from - read_result, every step's, at the
            // least: connected, every tool of it taken - a launch that did not take it has not the web, or the file tools, it
            // was given.
            if (init.McpServers.Select(server => server.Name).FirstOrDefault(name => name != ClaudeCodeTools.Server) is { } other)
            {
                return NotHost($"{Claude} connected the MCP server '{other}', which this launch was not given: --strict-mcp-config names none but the engine's own");
            }

            var status = init.McpServers.Where(server => server.Name == ClaudeCodeTools.Server).Select(server => server.Status ?? "no status").FirstOrDefault();

            if (status != "connected")
            {
                return NotHost($"{Claude} did not connect the engine's tool server ({(status is null ? "its init names none" : $"it says '{status}'")}), which serves this launch {string.Join(", ", served)}, given to Claude Code through it alone");
            }

            if (served.Select(ClaudeCodeTools.ServedName).FirstOrDefault(name => !init.Tools.Contains(name, StringComparer.Ordinal)) is { } untaken)
            {
                return NotHost($"{Claude} did not take '{untaken}' from the engine's tool server, which serves it this launch");
            }

            var sources = ClaudeLaunch.ApiKeySources(_auth);

            if (init.ApiKeySource is { } source && !sources.Contains(source, StringComparer.Ordinal))
            {
                return NotHost($"{Claude} signed in by '{source}', and this launch signs in with {AgentAuth.Described(_auth)}, which Claude Code names '{string.Join("' or '", sources)}'");
            }

            var first = !_started;

            if (first)
            {
                _started = true;

                // An alias names no id a message could be compared with: what the launch says it runs is what it stands
                // for in this launch, and every message after is held to that.
                _held = model.Contains('-', StringComparison.Ordinal) ? model : named;

                await Emit(new SessionStarted(
                    ClientName,
                    named,
                    FileContentHash.OfText(Masked(SystemPrompt)),
                    init.Tools,
                    run.Skills,
                    HandedConversation: false,
                    run.Provider,
                    Effort: run.Effort,
                    SessionId: _session,
                    Credential: key is null ? new AgentCredentialSource(AgentCredentialSource.Login) : new AgentCredentialSource(AgentCredentialSource.EnvironmentFile, key.Name),
                    ApiKeySource: init.ApiKeySource,
                    SettingsFile: settings.File,
                    SettingsDigest: settings.Digest,
                    Hooks: ClaudeUserSettings.HooksOff)).ConfigureAwait(false);
            }

            if (Served(named, "its launch") is { } mistaken)
            {
                return mistaken;
            }

            // What came before it is written now, in the order it came: a launch refused here wrote none of it.
            while (first && _afterItsInit.TryDequeue(out var write))
            {
                await write().ConfigureAwait(false);
            }

            return null;
        }

        private async Task<LaunchOutcome?> OnUserAsync(ClaudeLine.User user)
        {
            if (user.Replay)
            {
                // Messages are taken in the order they were written: the echo is of the oldest still waiting - a message of
                // the engine's, where it was one, reached the agent.
                if (_pending.Count > 0)
                {
                    if (_pending[0] == _fullQuestion)
                    {
                        _fullTaken = true;
                        _full.Taken();
                    }

                    _turnTakenAsCut |= _writtenBeforeTheCut.Remove(_pending[0]) && !_inTurn;

                    var given = _taking.Given(_pending[0]);
                    _pending.RemoveAt(0);

                    if (given?.Id is { } posted)
                    {
                        await Emit(new MessageTaken(posted)).ConfigureAwait(false);
                    }
                }

                _taken++;
                _requestAtWork = true;

                if (!_inTurn)
                {
                    _inTurn = true;
                    _declined = null;
                    _limit = null;
                    _turnAnswers = 0;
                    _turnUsed = AgentUsage.None;
                    _answerUsed = null;
                    totals.Exchanges++;
                    await Emit(new TurnStarted(totals.Exchanges)).ConfigureAwait(false);

                    // A turn that began after the person left - a line taken before the interrupt dropped it, or once the
                    // interrupt that cut the turn before was answered - is cut too, and settles nothing.
                    _turnAfterLeaving = _leaving;

                    if (_leaving && !_leaveAsked)
                    {
                        AskToLeave();
                    }
                }

                return null;
            }

            foreach (var result in user.Results)
            {
                if (!_calls.Remove(result.CallId, out var call))
                {
                    if (_structured.Remove(result.CallId, out var written) && !result.Ok && await SchemaRefusedAsync(written, result.Content).ConfigureAwait(false) is { } handed)
                    {
                        return handed;
                    }

                    continue;
                }

                totals.Worked = true;

                // A call the engine's tool server answered was masked, cut and kept by the runtime as it answered it: what
                // Claude Code gives back of it is told, by the file the runtime kept the whole in, and it ran where both
                // Claude Code and the runtime say it did.
                var served = _servedFiles.Remove(result.CallId, out var kept);
                var (content, file) = served
                    ? (Masked(result.Content), kept!.File)
                    : _records.Kept(result.CallId, result.Content);

                await Emit(new ToolCallFinished(result.CallId, result.Ok, client._clock.GetElapsedTime(call.Started), call.Input, content, file, result.Ran && (kept?.Ran ?? true), kept?.GraphPage) { GoesOn = kept?.GoesOn ?? false, AnswerOf = kept?.AnswerOf }).ConfigureAwait(false);

                // A call Claude Code's own deny rules refused as it read the call - never asked of the engine - is told by its
                // result alone: it is Claude Code's refusal as one its permission_denied line tells.
                if (result.RefusedByRule && await RefusedByItselfAsync(call.Tool, result.CallId, result.Content, (call.Tool, call.Asked)).ConfigureAwait(false) is { } refused)
                {
                    return refused;
                }

                // Every call that ran is one the engine was asked about and allowed: one that was not ends the launch at
                // once, its result told above, since the launch has done what nothing decided.
                if (!result.Ran)
                {
                    continue;
                }

                await ActedAsync().ConfigureAwait(false);

                if (!_decided.TryGetValue(result.CallId, out var decided))
                {
                    return new LaunchOutcome(Failed(AgentRunStatus.Failed, $"Claude Code ran '{call.Tool}' without asking the engine ({Claude})"), KillNow: true);
                }

                if (!decided.Allowed)
                {
                    return new LaunchOutcome(Failed(AgentRunStatus.Failed, $"Claude Code ran '{call.Tool}' though the engine refused it ({Claude})"), KillNow: true);
                }
            }

            // With the last of the calls answered, Claude Code asks the model again.
            _requestAtWork |= user.Results.Count > 0 && _calls.Count == 0;

            return null;
        }

        private async Task OnPieceAsync(ClaudeLine.Piece piece)
        {
            // What an answer used is the run's whatever is told of the answer, one cut at a bound included.
            await UsedAsync(piece).ConfigureAwait(false);

            // An answer begins with its message_start piece, which every launch's partial messages write before anything of
            // it: the bound is asked there, and no piece of an answer begun past it - a delta, a call - is told or counted.
            if (piece.Kind == "start")
            {
                _begun = true;
                await BeganPastItsBoundAsync().ConfigureAwait(false);
            }

            if (_pastItsBound is not null)
            {
                return;
            }

            switch (piece.Kind)
            {
                case "text" when piece.Text is { Length: > 0 } text:
                    await Emit(new TextDelta(Masked(text))).ConfigureAwait(false);
                    break;
                case "thinking" when piece.Text is { Length: > 0 } thinking:
                    await Emit(new ThinkingDelta(Masked(thinking))).ConfigureAwait(false);
                    break;
                case "start":
                    // A message's blocks are counted from naught again: no piece of it is an earlier message's call.
                    _callAt.Clear();
                    break;
                case "stop" when piece.Text?.Split(':', 2) is [Declined, .. var category]:
                    _declined = category is [{ } named] ? named : string.Empty;
                    break;
                case "call" when piece.CallId is { } id:
                    if (piece.Text == ClaudeCodeTools.StructuredOutput)
                    {
                        // The answer's own block, which is no call: none of its pieces is told as one.
                        _callAt.Remove(piece.Index ?? -1);
                        break;
                    }

                    if (piece.Index is { } index)
                    {
                        _callAt[index] = id;
                    }

                    await StartedAsync(id, piece.Text ?? string.Empty).ConfigureAwait(false);
                    break;
                case "input" when piece.Index is { } at && _callAt.TryGetValue(at, out var call) && piece.Text is { Length: > 0 } fragment:
                    await Emit(new ToolCallInputDelta(call, Masked(fragment))).ConfigureAwait(false);
                    break;
            }
        }

        private async Task<LaunchOutcome?> OnAssistantAsync(ClaudeLine.Assistant assistant)
        {
            // Each answer of the model's is one of the run's turns, counted as its first line arrives - so a launch cut before
            // its turn's result still counts what it answered: Claude Code writes a line for each block of a response, every
            // line of it naming the response's id, and a line that names none is an answer of its own. A message Claude Code
            // wrote itself is no answer of a model's.
            var answer = assistant.Model != ClaudeLine.Synthetic && (assistant.Id is not { Length: > 0 } response || !totals.Answered.Contains(response));

            // An answer whose beginning was read was held to the bound there (OnPieceAsync); one that came with none - its
            // first line its beginning - is held to it here.
            if (answer && !_begun)
            {
                await BeganPastItsBoundAsync().ConfigureAwait(false);
            }

            _begun &= !answer;

            // What the cut answer goes on to write is none of the run's.
            if (_pastItsBound is not null)
            {
                return null;
            }

            if (answer)
            {
                if (assistant.Id is { Length: > 0 } id)
                {
                    totals.Answered.Add(id);
                }

                totals.Answers++;
                _turnAnswers++;
                _answers++;
                _full.Began();

                // The agent answers the messages told after an answer set aside: that answer is not the step's.
                _aside.Drop();
            }

            switch (assistant.Error)
            {
                case "authentication_failed":
                    _keyRefused = true;
                    break;

                // Written only after Claude Code's own tries: the account is at its limit, which the turn's end ends the step on.
                case "rate_limit":
                    _limit = new AgentAccountLimit(BalanceSpent: false, _resets);
                    break;
                case "billing_error":
                    _limit = new AgentAccountLimit(BalanceSpent: true);
                    break;
            }

            if (assistant.StopReason == Declined)
            {
                _declined = assistant.Category ?? _declined ?? string.Empty;
            }

            if (assistant.Model is { } named && named != ClaudeLine.Synthetic && Served(named, $"its turn {totals.Answers}") is { } wrong)
            {
                return wrong;
            }

            foreach (var call in assistant.Calls.Where(call => call.Tool != ClaudeCodeTools.StructuredOutput))
            {
                await StartedAsync(call.Id, call.Tool).ConfigureAwait(false);
                _calls[call.Id] = (call.Tool, Masked(call.Input?.ToText(ClaudeLine.Written) ?? "{}"), call.Input, _calls.TryGetValue(call.Id, out var known) ? known.Started : client._clock.GetTimestamp());
            }

            foreach (var given in assistant.Calls.Where(call => call.Tool == ClaudeCodeTools.StructuredOutput))
            {
                _structured[given.Id] = given.Input;
            }

            var calls = assistant.Calls.Where(call => call.Tool != ClaudeCodeTools.StructuredOutput).ToList();

            if (assistant.Text.Length > 0 || calls.Count > 0)
            {
                totals.Worked |= assistant.Error is null;
                _lastText = assistant.Text.Length > 0 ? assistant.Text : _lastText;

                await Emit(new AssistantMessage(
                    Masked(assistant.Text),
                    [.. calls.Select(call => new AgentToolCall(call.Id, call.Tool))],
                    assistant.Thinking is { } thinking ? Masked(thinking) : null)).ConfigureAwait(false);
            }

            return null;
        }

        /// <summary>
        /// Where an answer begins: an answer begun past a bound the launch is held to - the step's turns, which Claude Code
        /// counts afresh for each message it takes, its cost or its time (<see cref="NoTurnLeft"/>) - is cut where it
        /// stands, no piece, line or call of it told or counted and its calls' asks denied, and the launch ends on that bound
        /// at the cut turn's result, what it used counted, as the tool loop ends at its top. The person's interrupt cuts its
        /// own turn, and a handoff's turn is the engine's own. A chat's lines are the person's, each a turn of its own.
        /// </summary>
        private async Task BeganPastItsBoundAsync()
        {
            if (!run.Chat && _handing == Handing.No && _pastItsBound is null && NoTurnLeft() is { Status: not AgentRunStatus.Cancelled } past)
            {
                _pastItsBound = past;
                await CutTheTurnAsync($"the turn was cut where it stands: {past.Error}").ConfigureAwait(false);
            }
        }

        private async Task StartedAsync(string id, string tool)
        {
            if (_calls.ContainsKey(id))
            {
                return;
            }

            _calls[id] = (tool, "{}", null, client._clock.GetTimestamp());
            totals.Calls++;

            // A call of the engine's tool server is run by this harness; every other by Claude Code.
            await Emit(new ToolCallStarted(id, tool, ClaudeCodeTools.ServedAs(tool) is null ? AgentToolRunner.ClaudeCode : AgentToolRunner.Harness)).ConfigureAwait(false);
        }

        private async Task<LaunchOutcome?> OnControlRequestAsync(ClaudeLine.ControlRequest asked)
        {
            if (asked.Subtype == McpMessage)
            {
                return OnMcpMessage(asked);
            }

            if (asked.Subtype != "can_use_tool")
            {
                Control(Error(asked.RequestId, $"this host answers no '{asked.Subtype}' request"));
                return null;
            }

            // A call of an answer begun past the launch's bound is none of the run's: never decided, never run.
            if (_pastItsBound is { } past)
            {
                Control(Answer(asked.RequestId, new JsonObject { ["behavior"] = "deny", ["message"] = past.Error }));
                return null;
            }

            var tool = asked.Tool ?? string.Empty;
            var answer = Decide(tool, asked.Input);

            Asked(asked.CallId, tool, answer is AgentPolicyAnswer.Allowed);

            if (answer.Refusal() is { } denied)
            {
                await DenyAsync(asked, denied).ConfigureAwait(false);
                return null;
            }

            // Allowed as asked: what the call does - a side-task's write holding the main tree's lock among it -
            // is the tool runtime's, as it runs the call.
            Control(Answer(asked.RequestId, new JsonObject { ["behavior"] = "allow", ["updatedInput"] = asked.Input?.Copy() ?? new JsonObject() }));
            return null;
        }

        /// <summary>
        /// Answers the ask <paramref name="asked"/> with <paramref name="denied"/>, counted and recorded as every denial is - a
        /// line of the step's denials and its event - so the person sees why.
        /// </summary>
        private async Task DenyAsync(ClaudeLine.ControlRequest asked, AgentPolicyAnswer.Denied denied)
        {
            var tool = asked.Tool ?? string.Empty;
            totals.Denials++;
            var subject = ClaudeToolDecider.SubjectOf(tool, asked.Input, run.Workspace.WorkingDirectory) ?? asked.Input?.ToText(ClaudeLine.Written) ?? string.Empty;
            Control(Answer(asked.RequestId, new JsonObject { ["behavior"] = "deny", ["message"] = Masked(denied.Reason) }));
            await _records.DeniedAsync(tool, subject, denied).ConfigureAwait(false);
        }

        /// <summary>
        /// A message of the engine's tool server: answered at once, but a call, which is run in the background by the tool
        /// runtime - so the loop goes on reading the launch while it runs - where the engine was asked about it and allowed
        /// it, and refused where it was not, which ends the launch: it called what nothing decided.
        /// </summary>
        private LaunchOutcome? OnMcpMessage(ClaudeLine.ControlRequest asked)
        {
            if (asked.Server != ClaudeCodeTools.Server)
            {
                Control(Error(asked.RequestId, $"this host serves no MCP server '{asked.Server}' to this launch"));
                return null;
            }

            switch (_server.Read(asked.Message))
            {
                case AgentToolServerMessage.Cancelled cancelled:
                    if (_serving.TryGetValue(cancelled.RequestId, out var running))
                    {
                        running.Cancel();
                    }

                    Control(McpAnswer(asked.RequestId, cancelled.Reply));
                    return null;

                case AgentToolServerMessage.Call call:
                    var name = ClaudeCodeTools.ServedName(call.Tool);

                    if (Unallowed(call, name) is { } why)
                    {
                        Control(McpAnswer(asked.RequestId, AgentToolServer.Refused(call, $"this call was made {why}, so it does not run")));
                        return new LaunchOutcome(Failed(AgentRunStatus.Failed, $"Claude Code called '{name}' of the engine's tool server {why} ({Claude})"), KillNow: true);
                    }

                    var serving = CancellationTokenSource.CreateLinkedTokenSource(_ending);
                    _serving[AgentToolServer.Key(call.Id)] = serving;

                    // It takes its place among the calls here, as its message is read, so they run in the order they were asked.
                    _calling.Add(ServeAsync(asked.RequestId, call, serving));
                    return null;

                case AgentToolServerMessage.Answered answered:
                    Control(McpAnswer(asked.RequestId, answered.Reply));
                    return null;

                default:
                    return null;
            }
        }

        /// <summary>
        /// Why a call of the engine's tool server does not run; null for one that does. Each that runs is one the engine was
        /// asked about, by the id Claude Code gave it, as a call of this tool, and allowed - and runs once.
        /// </summary>
        private string? Unallowed(AgentToolServerMessage.Call call, string name)
        {
            if (call.CallId is not { } id || !_decided.TryGetValue(id, out var decided) || decided.Tool != name)
            {
                return "without asking the engine";
            }

            if (!decided.Allowed)
            {
                return "though the engine refused it";
            }

            return _served.Add(id) ? null : "a second time, though the engine allowed it once";
        }

        /// <summary>Runs one call of the engine's tool server, and hands its answer, or the fault it ended on, to the loop.</summary>
        private async Task ServeAsync(string requestId, AgentToolServerMessage.Call call, CancellationTokenSource serving)
        {
            try
            {
                var (reply, result) = await _server.CallAsync(call, serving.Token).ConfigureAwait(false);
                _arrivals.Writer.TryWrite(new Arrival.Served(requestId, call, reply, result));
            }
            catch (OperationCanceledException) when (_ending.IsCancellationRequested)
            {
                // The launch ended: nothing is left to answer.
            }
            catch (Exception ex)
            {
                _arrivals.Writer.TryWrite(new Arrival.ServeFailed(requestId, call, ex));
            }
        }

        /// <summary>
        /// A call of the engine's tool server answered: its reply sent back, the file its whole answer is kept in noted for
        /// its result, and - for a call Claude Code cancelled - what its stop left said in the run's stream.
        /// </summary>
        private async Task<LaunchOutcome?> OnServedAsync(Arrival.Served served)
        {
            if (_serving.Remove(AgentToolServer.Key(served.Call.Id), out var serving))
            {
                serving.Dispose();
            }

            if (served.Result is { } result)
            {
                _servedFiles[served.Call.CallId!] = result;
            }

            // The answer is weighed as it is made: where it leaves the conversation nearly full, or had no room and was held back, the
            // question is written before it is given, and is taken with it.
            await AskWhereNearlyFullAsync().ConfigureAwait(false);
            Control(McpAnswer(served.RequestId, served.Reply));

            // A call Claude Code cancelled, the launch going on: the reply that says what its stop left is one Claude Code
            // ignores, so the run's stream says it, once - taken from the runtime that kept it.
            if (served.Result is null && _runtime.TakeStopLeft(served.Call.CallId) is { } left)
            {
                await Emit(new Notice(Masked($"the call of '{served.Call.Tool}' Claude Code cancelled was stopped, and {left}")) { SaysLeft = true }).ConfigureAwait(false);
            }

            return null;
        }

        /// <summary>
        /// A call of the engine's tool server the runtime failed on by a fault of the engine's own, not of the tool: answered
        /// as an error, and the step failed by it, as it fails on every client. A place the walk could not see past - met by
        /// the graph's sync after the call's write, which stands (<see cref="AgentToolRuntime.ServeAsync"/>) - is raised once
        /// the error is answered, as on every client: the launch ended as the loop ends, the run's record kept, and the place
        /// named (<see cref="Results.KnownCauses.Refusal"/>), never a failed run. A disk with no room for a file the agent
        /// downloaded is raised alike, in its own code.
        /// </summary>
        /// <exception cref="UntoldPathException">The place the call's serving met, which is named.</exception>
        /// <exception cref="HarnessException">The disk had no room for what the call downloaded (<see cref="HarnessExit.FileFailed"/>).</exception>
        private LaunchOutcome OnServeFailed(Arrival.ServeFailed failed)
        {
            if (_serving.Remove(AgentToolServer.Key(failed.Call.Id), out var serving))
            {
                serving.Dispose();
            }

            var why = $"the engine's tool server failed on '{ClaudeCodeTools.ServedName(failed.Call.Tool)}': {failed.Fault.Message.TrimEnd('.')}";
            Control(Error(failed.RequestId, Masked(why)));

            if (failed.Fault is UntoldPathException || failed.Fault is HarnessException { ExitCode: HarnessExit.FileFailed })
            {
                ExceptionDispatchInfo.Throw(failed.Fault);
            }

            return new LaunchOutcome(Failed(AgentRunStatus.Failed, why), KillNow: true);
        }

        /// <summary>
        /// The engine's answer to a call of <paramref name="tool"/>: its policy's, or, in the handoff turn, that turn's
        /// refusal. A fault of the engine's own while deciding is a denial too, by <see cref="AgentPolicy.UndecidedRule"/> - recorded as
        /// every denial is, and never a failure that escapes - for nothing runs that was not decided. A call of the engine's
        /// tool server is allowed as asked: what it does, each thing decided as it does it, is the tool runtime's - a whole
        /// read narrowed (<c>graphReads: narrow</c>), a side-task's command that would leave a process behind it refused.
        /// </summary>
        /// <param name="tool">The tool, as Claude Code names it.</param>
        /// <param name="input">The call's input, as asked.</param>
        private AgentPolicyAnswer Decide(string tool, JsonNode? input)
        {
            // The answer after the question of a nearly full conversation may still finish what it is in; each after it is for the handoff alone.
            if (_handing != Handing.No || _full.RefusesCalls)
            {
                return new AgentPolicyAnswer.Denied(AgentHandoffSignal.TurnRule, AgentPolicySource.Builtin, AgentHandoffSignal.ToolRefusal);
            }

            try
            {
                return ClaudeToolDecider.Decide(policy, _given, tool, input, run.Workspace.WorkingDirectory);
            }
            catch (Exception ex) when (!KnownCauses.Stop(ex))
            {
                return new AgentPolicyAnswer.Denied(AgentPolicy.UndecidedRule, AgentPolicySource.Builtin, $"the engine could not decide this call ({ex.Message.TrimEnd('.')}): it denies what it cannot decide");
            }
        }

        /// <summary>Notes that the engine was asked about the call <paramref name="callId"/> of <paramref name="tool"/>, and whether it allowed it; the last answer stands.</summary>
        private void Asked(string? callId, string tool, bool allowed)
        {
            if (callId is not null)
            {
                _decided[callId] = (tool, allowed);
            }
        }

        /// <summary>
        /// A call Claude Code refused by itself. Its own deny rules are the engine's restriction rules written a second
        /// time, so a call they refuse is one the engine refuses too; one the engine would have allowed was refused by a
        /// launch that did not ask its host - no call of it would ever be decided by the engine - and ends it.
        /// </summary>
        private Task<LaunchOutcome?> OnRefusalAsync(ClaudeLine.Refusal refusal)
            => RefusedByItselfAsync(
                refusal.Tool,
                refusal.CallId,
                refusal.Message,
                refusal.CallId is { } id && _calls.TryGetValue(id, out var call) ? (call.Tool, call.Asked) : null);

        /// <summary>
        /// One call Claude Code refused by itself, told by its <c>permission_denied</c> line or by its result: counted and
        /// recorded once, however many say it, and held to what the engine answers of it.
        /// </summary>
        /// <param name="tool">The tool, as Claude Code names it.</param>
        /// <param name="callId">The call's id, where what told it names one.</param>
        /// <param name="message">What Claude Code said of it.</param>
        /// <param name="call">The call's tool and input, where the call is known; none leaves it undecided by the engine.</param>
        private async Task<LaunchOutcome?> RefusedByItselfAsync(string? tool, string? callId, string message, (string Tool, JsonNode? Asked)? call)
        {
            if (callId is not null && !_refused.Add(callId))
            {
                return null;
            }

            totals.Denials++;

            // Claude Code's own refusal is recorded as every denial is: a line of the step's denials, and its event.
            await _records.DeniedAsync(tool ?? string.Empty, string.Empty, new AgentPolicyAnswer.Denied(string.Empty, AgentPolicySource.ClaudeCode, message)).ConfigureAwait(false);

            if (callId is null || call is not { } made || _decided.ContainsKey(callId))
            {
                return null;
            }

            // What the engine cannot decide it would not have allowed: such a call is a denial, as its refusal said.
            return Decide(made.Tool, made.Asked) is AgentPolicyAnswer.Allowed
                ? NotHost($"Claude Code refused '{made.Tool}' without asking the engine, which allows it ({Claude}): {ReportText.Clause(message)}; this tool runs Claude Code only as its host")
                : null;
        }

        /// <summary>
        /// The account's standing, as the stream says it: <c>rejected</c> is an account at its limit - an allowance used
        /// up, or its included usage spent - which ends the step at once, with when it lifts where it says.
        /// </summary>
        private LaunchOutcome? OnRateLimit(ClaudeLine.RateLimit limit)
        {
            _resets = limit.ResetsAt ?? _resets;

            if (limit.Status != "rejected")
            {
                return null;
            }

            return Ends(AtLimit(
                new AgentAccountLimit(BalanceSpent: limit.ErrorCode == "credits_required", limit.ResetsAt),
                $"its {limit.Window ?? "allowance"} rejected{(limit.ErrorCode is { } code ? $" ({code})" : string.Empty)}"));
        }

        /// <summary>The step's end at an account's limit.</summary>
        private AgentRunResult AtLimit(AgentAccountLimit limit, string said) => AgentEndings.AtLimit("Claude Code", limit, said, run.Mask);

        private async Task<LaunchOutcome?> OnControlResponseAsync(ClaudeLine.ControlResponse answered)
        {
            if (answered.RequestId == InitializeId)
            {
                _initialized = answered.Succeeded;
                _initializeAnswered.TrySetResult(answered.Succeeded);

                if (!answered.Succeeded)
                {
                    return NotHost($"{Claude} refused the host's initialize request ({Masked(answered.Error ?? "no reason given")}): this tool runs Claude Code only as its host");
                }

                // A message written before the launch answered waited on its start, not on the launch: its bound starts
                // now. An interrupt's starts as it is written, once the init was read.
                Watch();

                return null;
            }

            if (answered.RequestId == _chatInterruptId)
            {
                _chatInterruptId = null;

                if (!answered.Succeeded)
                {
                    _chatCut = false;
                    _writtenBeforeTheCut.Clear();
                    await Emit(new Notice($"Claude Code refused the turn's interrupt: {Masked(answered.Error ?? "no reason given")}")).ConfigureAwait(false);

                    // A turn past a bound that cannot be cut is ended with the launch, at once - on an answer set aside, where
                    // one stands.
                    return _pastItsBound is { } past ? new LaunchOutcome(await _aside.StandingAsync().ConfigureAwait(false) ?? past, KillNow: true) : null;
                }

                // The receipt names each waiting message the interrupt dropped, by the id the engine gave it: no turn
                // takes them, and the person is told, for each was theirs. The turn it cuts ends by itself, and the
                // launch stays open for the chat's next message.
                var dropped = _pending.RemoveAll(id => answered.Cancelled?.Contains(id, StringComparer.Ordinal) == true);
                _dropped += dropped;

                if (dropped > 0)
                {
                    await Emit(new MessagesDropped(dropped, _pending.Count)).ConfigureAwait(false);
                }

                // An interrupt that found no turn to cut - it dropped the lines waiting - leaves no result to come for it, but that
                // of a turn told only now, of a line it did not drop (_turnTakenAsCut).
                _writtenBeforeTheCut.IntersectWith(_pending);

                if (!_inTurn)
                {
                    _chatCut = false;

                    // A run that is no chat's - a one shot - ends where its interrupt left nothing to come.
                    if (!run.Chat && _pending.Count == 0)
                    {
                        return new LaunchOutcome(await _aside.StandingAsync().ConfigureAwait(false) ?? _pastItsBound ?? Failed(AgentRunStatus.Cancelled, TurnCut));
                    }
                }

                return Leaving() ?? Watch(null);
            }

            if (answered.RequestId == LeaveInterruptId)
            {
                _leaveAsked = false;

                // The lines it dropped were never taken: no turn answers them, so they are the run's unsettled, which the
                // chat sends on to its next launch - never said to the person as dropped.
                if (answered.Succeeded)
                {
                    _pending.RemoveAll(id => answered.Cancelled?.Contains(id, StringComparer.Ordinal) == true);
                }

                return Leaving();
            }

            if (answered.RequestId == _interruptId && !answered.Succeeded)
            {
                return HandedOff(null, $"Claude Code refused the interrupt: {Masked(answered.Error ?? "no reason given")}");
            }

            if (answered.RequestId != _interruptId)
            {
                return null;
            }

            _interruptId = null;

            // The receipt names each waiting message the interrupt dropped, by the id the engine gave it: no turn takes
            // them. One Claude Code had taken for its next turn already is not named, and that turn runs - cut - first.
            if (_pending.RemoveAll(id => answered.Cancelled?.Contains(id, StringComparer.Ordinal) == true) is > 0 and var cancelled)
            {
                await Emit(new MessagesDropped(cancelled, _pending.Count)).ConfigureAwait(false);
            }

            return await AskWhenCutAsync().ConfigureAwait(false);
        }

        /// <summary>
        /// Tells what each answer of the model's used, as its own pieces say it: its start what it read, its stop all of it.
        /// Told as the answer stops, one request's usage a report, as every client tells it - its price is chosen by one
        /// request's prompt. An answer another begins after, its stop never read, is told as far as it said.
        /// </summary>
        private async Task UsedAsync(ClaudeLine.Piece piece)
        {
            switch (piece.Kind)
            {
                case "start":
                    await AnswerCutAsync().ConfigureAwait(false);
                    (_answerUsed, _requestAtWork) = (Said(piece, null), true);
                    run.Fill?.AnswerBegan();
                    break;

                case "stop":
                    if (Said(piece, _answerUsed)?.Used() is { } used)
                    {
                        _turnUsed = _turnUsed.Plus(used);
                        await Emit(new UsageReported(used, totals.Used.Total.Plus(_turnUsed), piece.Usage is null ? Unsaid : null) { OfAnswer = piece.Usage is not null }).ConfigureAwait(false);
                        await AskWhereNearlyFullAsync().ConfigureAwait(false);
                    }

                    (_answerUsed, _requestAtWork) = (null, false);
                    break;
            }

            static ClaudeApiUsage? Said(ClaudeLine.Piece piece, ClaudeApiUsage? before)
            {
                if (piece.Usage is not { } usage)
                {
                    return before;
                }

                var said = before ?? new ClaudeApiUsage(cacheTtl: null);
                said.Take(JsonDepth.ParseDocument(usage.ToText(ClaudeLine.Written)).RootElement);
                return said;
            }
        }

        /// <summary>
        /// Asks the agent whose conversation is nearly full for its handoff (<see cref="AgentContextFill.NearlyFull"/>), once,
        /// after an answer that made calls, and again as each of them is answered: written before the last of their answers is given,
        /// the question is taken with them, and nothing is cut. An answer that made none is the turn's last, and the run ends on it.
        /// </summary>
        private async Task AskWhereNearlyFullAsync()
        {
            if (_full.Due && _calls.Count > 0 && _handing == Handing.No && _pastItsBound is null && !_leaving)
            {
                await Emit(new HandoffAsked(_full.Asked())).ConfigureAwait(false);
                await AskFullAsync().ConfigureAwait(false);
            }
        }

        /// <summary>Writes the question a nearly full conversation is handed off by (<see cref="AgentHandoffSignal.FullQuestion"/>).</summary>
        private async Task AskFullAsync()
        {
            await SayAsync(_full.Question, AgentMessageKind.HandoffQuestion).ConfigureAwait(false);
            _fullQuestion = _pending[^1];
        }

        /// <summary>
        /// The end of a turn that took the question of a nearly full conversation: the run ends on the handoff it gives, or as the
        /// turn ended where that was no answer - its context full first among the ways -, and is asked again where it said nothing.
        /// Never asked of the step's own answer put right, given by a turn that took the question with what sent that answer back
        /// (<see cref="_answeredUntaken"/>): one that reads stands.
        /// </summary>
        private async Task<LaunchOutcome?> FullAnsweredAsync(ClaudeLine.Result result)
        {
            if (Ending(result) is { } ended)
            {
                return new LaunchOutcome(ended, KillNow: _pending.Count > 0);
            }

            var answer = AgentHandoffSignal.AnswerOf(result.Structured, result.Text);
            var none = answer is null ? _full.NoneIn(calls: false) : null;

            if (answer is null && none is null)
            {
                await AskFullAsync().ConfigureAwait(false);
                return null;
            }

            return new LaunchOutcome(AgentEndings.ContextHandedOff(answer, none, _full.Why!, run.Mask), KillNow: _pending.Count > 0);
        }

        /// <summary>
        /// Claude Code refused an answer by its schema: told as it was written, for nothing else of the run says it. One given
        /// after the question for a handoff, a nearly full conversation's or a pause's, that wants nothing but an output
        /// (<see cref="StructuredOutputGate.IsHandoff"/>), is the handoff, and ends the run on it: a handoff has none. Null where the agent
        /// goes on and answers again.
        /// </summary>
        /// <param name="written">What the agent gave.</param>
        /// <param name="why">What Claude Code said of it.</param>
        private async Task<LaunchOutcome?> SchemaRefusedAsync(JsonNode? written, string why)
        {
            await Emit(new Notice(Masked($"Claude Code did not take the answer given to the schema: {why.TrimEnd('.')}. It was: {written?.ToText(AgentEnvelope.Written) ?? "nothing"}"))).ConfigureAwait(false);

            var paused = _handing == Handing.Asking;

            if (!(paused || (_handing == Handing.No && _full.Answering)) || _gate?.IsHandoff(written) != true)
            {
                return null;
            }

            var answer = AgentHandoffSignal.AnswerOf(written, null);
            var ended = paused ? AgentEndings.HandedOff(answer, null, run.Mask) : AgentEndings.ContextHandedOff(answer, null, _full.Why!, run.Mask);

            return new LaunchOutcome(ended with { Handoff = ended.Handoff! with { FromRefused = true } }, KillNow: true);
        }

        /// <summary>Tells what the answer being written used as far as it said, that more was used than that, where one is.</summary>
        private async Task AnswerCutAsync()
        {
            if (_answerUsed?.Used() is not { } used)
            {
                return;
            }

            _answerUsed = null;
            _turnUsed = _turnUsed.Plus(used);
            await Emit(new UsageReported(used, totals.Used.Total.Plus(_turnUsed), Unsaid)).ConfigureAwait(false);
        }

        /// <summary>
        /// Settles what the turn under way used, where the launch ended before that turn's result - a stop, its time, a fault, its
        /// process gone: what its answers told is the run's, and a request at work then used more than anyone said.
        /// </summary>
        private async Task TurnCutAsync()
        {
            if (!_inTurn)
            {
                return;
            }

            var unsaid = _requestAtWork && _answerUsed is null;
            await AnswerCutAsync().ConfigureAwait(false);

            if (_turnUsed != AgentUsage.None)
            {
                totals.Used.Add(_held ?? model, _turnUsed, 1, key?.Name);
                _turnUsed = AgentUsage.None;
            }

            if (unsaid)
            {
                await Emit(new UsageReported(AgentUsage.None, totals.Used.Total, Unsaid)).ConfigureAwait(false);
            }

            _requestAtWork = false;
        }

        /// <summary>What each model but <paramref name="served"/> used since the turn's end before, as Claude Code accounts for it, with what that cost; none that used nothing.</summary>
        private List<(string Model, AgentUsage Usage, decimal CostUsd)> BesideOf(IReadOnlyDictionary<string, ClaudeLine.ModelUsed> models, string served)
        {
            List<(string Model, AgentUsage Usage, decimal CostUsd)> beside = [];

            foreach (var (named, said) in models)
            {
                if (AgentModelIds.Same(served, named))
                {
                    continue;
                }

                var (usage, spent) = _besideUsed.GetValueOrDefault(named, (AgentUsage.None, 0m));

                if (said.Usage.Past(usage, _writesForAnHour) is var rest && rest != AgentUsage.None)
                {
                    beside.Add((named, rest, said.CostUsd - spent));
                    _besideUsed[named] = (usage.Plus(rest), said.CostUsd);
                }
            }

            return beside;
        }

        /// <summary>Why more was used than an answer said.</summary>
        private string Unsaid => $"an answer of '{_held ?? model}' was cut before Claude Code said all it used";

        /// <summary>A turn's result, and where the launch ends at it, the launch's ending its own.</summary>
        private async Task<LaunchOutcome?> OnResultAsync(ClaudeLine.Result result)
        {
            var outcome = await OnTurnEndedAsync(result).ConfigureAwait(false);
            _withItsLastTurn |= outcome is not null;

            return outcome;
        }

        private async Task<LaunchOutcome?> OnTurnEndedAsync(ClaudeLine.Result result)
        {
            _inTurn = false;

            // A turn a bound cut ends here, and with it what the bound swallows (OnAssistantAsync, the calls' asks): what
            // follows is the engine's own - a handoff asked meanwhile, whose turn is never cut and ends the launch handed
            // off, as the tool loop answers its pause before its bounds - or the launch's end on that bound, below. The one
            // decision of what ends a launch at the cut turn's result.
            var bound = _pastItsBound;
            _pastItsBound = null;
            _begun = false;

            await ActedAsync().ConfigureAwait(false);
            var served = _held ?? model;

            var told = _turnUsed;
            var begun = _answerUsed?.Used();
            var atWork = _requestAtWork;
            (_turnUsed, _answerUsed, _requestAtWork) = (AgentUsage.None, null, false);
            _writesForAnHour |= Math.Max(result.Usage.CacheWrite1hTokens, Math.Max(told.CacheWrite1hTokens, begun?.CacheWrite1hTokens ?? 0)) > 0;

            // What no answer of it told. Claude Code's own account of each model holds every request it made - one the turn's cut
            // ended, whose use the turn's count leaves out, and those it asked beside its agent - so what it says past what was
            // told is the rest. Where it gives none, the turn's count stands beside the answers', which it sums: of each kind the
            // one that says more, for a turn cut on its budget says nothing.
            var whole = result.Models?.Where(model => AgentModelIds.Same(served, model.Key)).Select(model => model.Value.Usage).ToList() is { Count: > 0 } said
                ? said.Aggregate((one, other) => one.Plus(other))
                : null;
            var rest = whole is not null
                ? whole.Past(_launchUsed.Plus(told), _writesForAnHour)
                : result.Usage.Most(told.Plus(begun ?? AgentUsage.None)).Less(told);
            var used = told.Plus(rest);
            _launchUsed = _launchUsed.Plus(used);

            // An answer the turn's cut ended before all it used was said by any of them: no more of it is known than its beginning told.
            var unsaid = result.TerminalReason == ClaudeLine.CutInAnAnswer && atWork && (whole is null || rest.OutputTokens <= (begun?.OutputTokens ?? 0));

            if (unsaid && begun is not null)
            {
                var least = rest.Most(begun);
                used = told.Plus(least);
                _launchUsed = _launchUsed.Plus(least.Less(rest));
                rest = least;
            }

            // What Claude Code asked of another model beside its agent - a page it had read for it, a name for the session.
            var beside = whole is null ? [] : BesideOf(result.Models!, served);
            AgentCost? part = null;

            if (result.CostUsd is { } cost)
            {
                // The launch's running total, never another launch's: what the run cost is each launch's last, and what
                // this result added to it is the part's of the key the launch signed in with.
                part = new AgentCost(Reported: cost - _cost - beside.Sum(one => one.CostUsd));
                totals.Cost = (totals.Cost ?? 0) - _cost + cost;
                _cost = cost;
            }

            // The first model to serve the run serves it from its first turn: a launch's turns are all of one model, on
            // the one key it signed in with.
            totals.Used.Add(served, used, 1, key?.Name, part);

            await Emit(new TurnFinished(totals.Exchanges, served, used, result.StopReason, _turnAnswers)).ConfigureAwait(false);

            // Nothing where the answers told it all.
            if (rest != AgentUsage.None || told == AgentUsage.None || unsaid)
            {
                await Emit(new UsageReported(rest, totals.Used.Total, unsaid ? Unsaid : null)).ConfigureAwait(false);
            }

            foreach (var (named, usage, spent) in beside)
            {
                totals.Used.Add(named, usage, 1, key?.Name, new AgentCost(Reported: spent), beside: true);
                await Emit(new UsageReported(usage, totals.Used.Total, Model: named)).ConfigureAwait(false);
            }

            switch (_handing)
            {
                case Handing.Interrupting:
                    return await AskWhenCutAsync().ConfigureAwait(false);
                case Handing.Asking:
                    return await HandoffAnsweredAsync(result).ConfigureAwait(false);
            }

            // The first result after a chat's interrupt is the turn it cut - or one that ended before the interrupt
            // reached it - however it ended.
            var cut = _chatCut || _turnTakenAsCut;
            _chatCut = _turnTakenAsCut = false;

            // Every message a turn took is answered by its end - a turn that ended well, or one the chat's interrupt cut;
            // one taken by a turn that ended on an error is not, nor one taken by a turn that began once the person had
            // left, cut on the way out, and a chat sends each again.
            if (!_turnAfterLeaving && (cut || Ending(result) is null))
            {
                _answeredTaken = _taken;
            }

            // A run that is no chat's - a one shot - ends at the turn its interrupt cut, with what it said and used: the
            // person's cut, or the bound an answer was begun past - on an answer set aside for the messages that turn was
            // told, where one stands.
            if (cut && !run.Chat)
            {
                return new LaunchOutcome(await _aside.StandingAsync().ConfigureAwait(false) ?? bound ?? Failed(AgentRunStatus.Cancelled, TurnCut));
            }

            // A key refused ends the launch at once, before any turn a message written and not taken yet would begin: where
            // nothing worked yet the run goes on in a launch of another key begun again with the step's prompt; else the
            // step ends on the refused key, and the walk goes on where it goes on.
            if (_keyRefused)
            {
                return new LaunchOutcome(Failed(AgentRunStatus.Failed, $"Claude Code reported the key {key?.Name ?? "it signed in with"} invalid: {result.Text ?? "no text"}"), KeyRefused: true, KillNow: _pending.Count > 0);
            }

            // A message written and not taken yet begins a turn of its own where the launch may take one: this result is
            // not the step's answer. Where it may take none (NoTurnLeft, asked before the turn that message queued is
            // waited for), the result is the step's - unless the gate sends a repair - and the launch is ended at once, so
            // the turn Claude Code would begin for the message, which the step's bound leaves no room for, never runs;
            // what it wrote and no turn took is given back as it ends (GiveBackUnsaid). A chat's lines are the person's,
            // each a turn of its own.
            if (_fullTaken && !(_answeredUntaken && Ending(result) is null && _gate?.Reads(result.Structured) == true))
            {
                return await FullAnsweredAsync(result).ConfigureAwait(false);
            }

            // The question of a nearly full conversation is no message a turn is waited for: a turn that ended before it took it
            // gave the step's answer.
            var queued = _pending.Any(id => id != _fullQuestion);
            _answeredUntaken |= Ending(result) is null && _fullQuestion is { } untaken && _pending.Contains(untaken);
            var answer = Answer(result);

            if (queued && (run.Chat || NoTurnLeft() is null))
            {
                // A one shot's answer is set aside for the message's turn: where a bound or the person's cut ends the
                // launch before that turn answers, it stands, read by the step's gate then (AgentAnswerAside).
                if (!run.Chat && Ending(result) is null)
                {
                    _aside.SetAside(() => answer(StandingRepairAsync), _taking);
                }

                Watch();
                return null;
            }

            // A chat's launch stays open between the person's messages: this turn's end is not the run's. The run ends
            // when the engine ends the messages - the chat's exit, answered with the last text - or where the launch
            // itself fails. A turn the chat's interrupt cut ends on an error of its own, and is no failure of the
            // launch's: it stays open, unless the account met its limit or the model declined on the way.
            if (run.Chat && (Ending(result) is null || (cut && _limit is null && _declined is null)))
            {
                _chatText = Masked(result.Text ?? _lastText ?? _chatText ?? string.Empty);

                // The person left while this turn ran: the launch ends at its result, what it used counted.
                return Leaving() ?? Watch(null);
            }

            if (Ending(result) is { } ended)
            {
                return new LaunchOutcome(ended, KillNow: _pending.Count > 0);
            }

            // The envelope Claude Code held the answer to, read by the gate: what its own retries passed, the harness's
            // validator may still send back, to the same launch.
            var answered = await answer(repair => SayAsync(repair, AgentMessageKind.Repair)).ConfigureAwait(false);

            if (answered is null)
            {
                return null;
            }

            // An answer that is the step's ends the launch where no message of the engine's waits; one that waits begins a
            // turn of its own, and the answer is not the step's - set aside, it stands where that turn cannot answer.
            if (answered.Status == AgentRunStatus.Completed && GoesOnPastTheAnswer())
            {
                _aside.SetAside(answered, _taking);
                return null;
            }

            return new LaunchOutcome(answered, KillNow: _pending.Count > 0);
        }

        /// <summary>
        /// A result's answer as the step's gate reads it, given how a repair is sent back: the answer as the result ended it,
        /// read now or where it comes to stand (<see cref="AgentAnswerAside"/>). Null where the gate sent a repair.
        /// </summary>
        private Func<Func<string, Task>, Task<AgentRunResult?>> Answer(ClaudeLine.Result result)
        {
            var text = result.Text ?? _lastText ?? string.Empty;

            return sendBack => _gate is not { } gate
                ? Task.FromResult<AgentRunResult?>(new AgentRunResult(AgentRunStatus.Completed, FinalText: Masked(text)))
                : gate.CheckedAsync(result.Structured, result.Text ?? string.Empty, events, sendBack);
        }

        /// <summary>
        /// A repair the gate sends back to an answer that stands where the launch may take no other turn: said, as the tool
        /// loop says one its bound leaves unanswered, and never written, for no turn answers it.
        /// </summary>
        private Task StandingRepairAsync(string repair) => Emit(new MessageSent(Masked(repair), AgentMessageKind.Repair)).AsTask();

        /// <summary>How a turn that ended on an error, a decline or the account's limit ends the step, where it did; null for a success.</summary>
        private AgentRunResult? Ending(ClaudeLine.Result result)
        {
            var said = Masked(ReportText.Apart(result.Errors.Count > 0 ? result.Errors : [result.Text ?? result.Subtype]));

            if (_limit is { } limit)
            {
                return AtLimit(limit, said);
            }

            if (_declined is not null || result.StopReason == Declined)
            {
                return AgentEndings.Declined(_declined, said, run.Mask);
            }

            return (result.Subtype, result.TerminalReason) switch
            {
                ("error_max_turns", _) => Failed(AgentRunStatus.MaxTurns, said),
                ("error_max_budget_usd", _) => Failed(AgentRunStatus.BudgetSpent, $"Claude Code ended the launch on its --max-budget-usd: {said}"),
                ("error_max_structured_output_retries", _) => Failed(AgentRunStatus.InvalidOutput, $"Claude Code asked for the schema as often as it will: {said}"),
                (_, "prompt_too_long" or "blocking_limit") => Failed(AgentRunStatus.ContextExhausted, said),
                ("success", _) when !result.IsError => null,
                _ => Failed(AgentRunStatus.Failed, said),
            };
        }

        private async Task<LaunchOutcome?> OnHandoffAskedAsync(AgentHandoffAsked asked)
        {
            if (_handing != Handing.No)
            {
                return null;
            }

            await Emit(new HandoffAsked(asked.Why, run.Handoff.Bound)).ConfigureAwait(false);
            _lead = asked.Lead;
            After(run.Handoff.Bound, new Arrival.Bound(AgentHandoffSignal.BoundPassed, Handing.Asking));

            if (!_inTurn && _pending.Count == 0)
            {
                // Between turns there is nothing to cut: the agent is asked at once.
                return await AskHandoffAsync().ConfigureAwait(false);
            }

            _handing = Handing.Interrupting;
            _interruptId = "interrupt";
            Interrupt(_interruptId, then: WatchInterrupt);

            return null;
        }

        /// <summary>
        /// Writes the interrupt <paramref name="id"/> names, which cuts the turn under way and drops the messages no turn took,
        /// once the launch's init was read (<see cref="_afterItsInit"/>); and does <paramref name="then"/> as it is written.
        /// </summary>
        private void Interrupt(string id, Action? then = null)
        {
            if (!_started)
            {
                _afterItsInit.Enqueue(() =>
                {
                    Interrupt(id, then);
                    return Task.CompletedTask;
                });
                return;
            }

            Control(new JsonObject
            {
                ["type"] = "control_request",
                ["request_id"] = id,
                ["request"] = new JsonObject { ["subtype"] = "interrupt", ["cancel_queued"] = true },
            });
            then?.Invoke();
        }

        /// <summary>
        /// Starts the interrupt's bound as it is written: a launch whose init did not come has not been asked yet, and is ended
        /// by the handoff's own bound, which runs from its asking.
        /// </summary>
        private void WatchInterrupt()
        {
            if (_handing == Handing.Interrupting && _interruptId is not null)
            {
                After(InterruptBound, new Arrival.Bound($"the agent did not take the interrupt within {InterruptBound.TotalSeconds:0} s", Handing.Interrupting));
            }
        }

        /// <summary>
        /// Asks the agent for its handoff once the interrupt has left nothing to come: no turn runs, and every message
        /// written was taken or dropped - a turn still to come would answer the question in its place. A question written
        /// before the receipt is read after the interrupt, which then has nothing left to drop.
        /// </summary>
        private async Task<LaunchOutcome?> AskWhenCutAsync()
            => _handing == Handing.Interrupting && !_inTurn && _pending.Count == 0
                ? await AskHandoffAsync().ConfigureAwait(false)
                : null;

        private async Task<LaunchOutcome?> AskHandoffAsync()
        {
            _handing = Handing.Asking;
            _handoffAnswers++;
            var question = AgentHandoffSignal.Question(_lead, run.Output);
            await SayAsync(question, AgentMessageKind.HandoffQuestion).ConfigureAwait(false);

            return null;
        }

        private async Task<LaunchOutcome?> HandoffAnsweredAsync(ClaudeLine.Result result)
        {
            var answer = AgentHandoffSignal.AnswerOf(result.Structured, result.Text);

            if (Ending(result) is { } ended)
            {
                return HandedOff(null, AgentHandoffSignal.TurnEnded(ended.Status, ended.Error));
            }

            if (answer is not null)
            {
                return HandedOff(answer, null);
            }

            if (_handoffAnswers >= run.Handoff.MaxAnswers)
            {
                return HandedOff(null, AgentHandoffSignal.NoneIn(_handoffAnswers));
            }

            return await AskHandoffAsync().ConfigureAwait(false);
        }

        private LaunchOutcome HandedOff(string? answer, string? whyNone) => new(AgentEndings.HandedOff(answer, whyNone, run.Mask));

        private async Task<LaunchOutcome?> OnPostedAsync(Arrival.Posted posted)
        {
            if (_started)
            {
                await GiveAsync(posted).ConfigureAwait(false);
            }
            else
            {
                _postedBeforeItsInit++;
                _afterItsInit.Enqueue(() => GiveAsync(posted));
            }

            return null;
        }

        /// <summary>Writes the launch a message of the engine's it was handed.</summary>
        private async Task GiveAsync(Arrival.Posted posted)
        {
            // Read by the loop: no longer a message handed to it that waits (GoesOnPastTheAnswer).
            _postedRead++;

            // One read while the agent is asked for its handoff is never written: it is given back as the launch ends.
            if (_handing != Handing.No)
            {
                return;
            }

            // A chat's posted message is the person's next line; any other run's is what its poster says it is.
            await SayAsync(posted.Message.Text, run.Chat ? AgentMessageKind.ChatMessage : posted.Message.Kind, posted.Taken, posted.Message.Id).ConfigureAwait(false);
        }

        /// <summary>
        /// A bound that passed, where it still holds: the interrupt's ends nothing once the launch said it took the
        /// interrupt - the turn it cuts then ends within the handoff's own bound - and nothing once the turn was cut.
        /// </summary>
        private LaunchOutcome? Bounded(Arrival.Bound bound)
            => _handing == Handing.No || (bound.While == Handing.Interrupting && (_handing != Handing.Interrupting || _interruptId is null))
                ? null
                : HandedOff(null, bound.Why);

        private async Task<LaunchOutcome> OnEndedAsync(Task<ProcessResult> process)
        {
            var raised = TaskEnding.RaisedBy(process);

            // The launch's stop, raised on the token that gave it, read as the end it began as - a stop raised beside what was
            // met is the stop, what was met said once the launch has ended (EndedAsync); a stop raised beside a defect of this
            // tool's is the defect, raised as it came, ending 70 (KnownCauses.StoppedWithoutDefect); the system's abort of a
            // call of the launch's is no stop, but the failure it is, said below as every other.
            if (raised is not null && KnownCauses.Stopped(raised) && KnownCauses.MeaningAmong(raised).Defect)
            {
                ExceptionDispatchInfo.Throw(raised);
            }

            if (raised is not null && KnownCauses.StoppedWithoutDefect(raised) && KnownCauses.FirstEnd(raised) is OperationCanceledException stopped)
            {
                throw new OperationCanceledException(AgentRunner.StoppedError, stopped, stopped.CancellationToken);
            }

            if (raised is ProgramStartException unstarted)
            {
                return new LaunchOutcome(AgentEndings.NotStarted(ClientName, AgentNotStartedBecause.ProgramMissing, unstarted.Message, run.Model, run.Mask));
            }

            var ended = raised is { } failure
                ? $"Claude Code could not be run: {failure.Message}"
                : process.Result.TimedOut
                    ? null
                    : $"Claude Code ended before its turn's result, exit {process.Result.ExitCode}: {process.Result.StandardError.Trim()}";

            if (_handing != Handing.No)
            {
                return HandedOff(null, "the client had already ended");
            }

            // The process ended at the step's time is the step past its time, in the words every client ends it in - unless
            // an answer set aside stands, or the launch was cut for a bound already, which it ends on, as it would at the cut
            // turn's result.
            return ended is null
                ? new LaunchOutcome(await _aside.StandingAsync().ConfigureAwait(false) ?? _pastItsBound ?? AgentEndings.PastItsTime(run.Limits.MaxDuration, run.Mask))
                : new LaunchOutcome(Failed(AgentRunStatus.Failed, ended));
        }

        /// <summary>Holds every message to the model asked for, ending the step where another wrote one.</summary>
        private LaunchOutcome? Served(string named, string where)
        {
            if (_held is null || AgentModelIds.Same(_held, named))
            {
                return null;
            }

            return new LaunchOutcome(AgentEndings.WrongModel(_held, named, where, run.Mask));
        }

        private AgentRunResult Failed(AgentRunStatus status, string error) => AgentEndings.Ended(status, error, run.Mask);

        /// <summary>
        /// A launch the engine is not the host of: never started where nothing it did stands - no call ran and no turn
        /// ended, for the program does not start as this tool starts it - and failed where something does; ended at once
        /// either way.
        /// </summary>
        private LaunchOutcome NotHost(string why)
            => new(totals.Acted ? Failed(AgentRunStatus.Failed, why) : ClaudeCodeClient.NotStarted(AgentNotStartedBecause.ProgramMissing, why, run), KillNow: true);

        /// <summary>The step's end <paramref name="ended"/>; in the handoff turn, the handoff that turn did not give.</summary>
        private LaunchOutcome Ends(AgentRunResult ended, bool killNow = false)
            => (_handing == Handing.No ? new LaunchOutcome(ended) : HandedOff(null, AgentHandoffSignal.TurnEnded(ended.Status, ended.Error))) with { KillNow = killNow };

        /// <summary>The program, by its version where it is known, as a refusal names it.</summary>
        private string Claude => _version is { Length: > 0 } version ? $"claude {version}" : "claude";

        /// <summary>
        /// Starts the stall bound where the launch is between turns with a message it has not taken: a message the engine
        /// writes begins a turn within the bound, or the step is <see cref="AgentRunStatus.Stalled"/>. A message written
        /// while a turn runs is taken when the turn ends, and one written before the launch answered the initialize is
        /// taken once it has, so their bounds start then.
        /// </summary>
        private void Watch()
        {
            if (run.Limits.StallSeconds is > 0 and var seconds && _initialized && _pending.Count > 0 && !_inTurn)
            {
                After(TimeSpan.FromSeconds(seconds), new Arrival.Untaken(_taken));
            }
        }

        /// <summary>Starts the stall bound as <see cref="Watch()"/> does, answering <paramref name="outcome"/>: the launch goes on.</summary>
        private LaunchOutcome? Watch(LaunchOutcome? outcome)
        {
            Watch();
            return outcome;
        }

        /// <summary>
        /// Writes a user message, as the event that says so first - masked, as the system prompt is: the agent is never told
        /// a secret of the run's, and nothing Claude Code keeps of what it was told holds one the engine wrote.
        /// </summary>
        /// <param name="text">The message.</param>
        /// <param name="kind">What it is.</param>
        /// <param name="taken">Where it is a message of the engine's the launch took, which it was (<see cref="Arrival.Posted.Taken"/>); null for the launch's own.</param>
        /// <param name="posted">What its poster names it by; null for one named by nothing.</param>
        private async Task SayAsync(string text, AgentMessageKind kind, int? taken = null, string? posted = null)
        {
            var masked = Masked(text);
            await Emit(new MessageSent(masked, kind)
            {
                Id = posted,
                Shared = kind == AgentMessageKind.FirstPrompt && AgentPromptParts.SharedOf(run, AgentPromptParts.NewConversation(Descriptor.GoesOnWith, run)) is { } shared ? Masked(shared) : null,
            }).ConfigureAwait(false);
            // Each message carries an id of the engine's, by which the interrupt's receipt names the messages it dropped, and
            // by which Claude Code's echo says a message of the engine's reached the agent.
            var id = Guid.NewGuid().ToString("D");
            _pending.Add(id);

            if (taken is { } at)
            {
                _taking.Carrying(at, id);
            }
            Write(new JsonObject
            {
                ["type"] = "user",
                ["message"] = new JsonObject { ["role"] = "user", ["content"] = masked },
                ["uuid"] = id,
            });
            Watch();
        }

        /// <summary>Writes a control message, and records it.</summary>
        private void Control(JsonObject message)
        {
            if (message["response"]?["request_id"] is JsonValue id && id.TryGetValue<string>(out var answered))
            {
                _answered.Add(answered);
            }

            Record(message);
            Write(message);
        }

        private void Write(JsonObject message) => _input.Writer.TryWrite(message.ToText(ClaudeLine.Written));

        /// <summary>Keeps a control message, a copy of it with each text masked before it is written (<see cref="StoredStream.Masked"/>) and the line as it was written, for a secret may stand there as a number: what the launch is sent, and what is read of it, stay as they are.</summary>
        private void Record(JsonNode message) => _control?.Append(Masked(StoredStream.Masked(message.Copy(), run.Mask)!.ToText(ClaudeLine.Written)));

        private ValueTask Emit(AgentEvent @event) => events.EmitAsync(@event);

        /// <summary>Hands the loop where a wait of the launch's stands, to be said as it reads it.</summary>
        private void Tell(WaitTold told) => _arrivals.Writer.TryWrite(new Arrival.Told(told.Line()));

        /// <summary>Says where a wait of the launch's stands, as a notice of the step's: the launch goes on.</summary>
        private async Task<LaunchOutcome?> SaidAsync(Arrival.Told told)
        {
            await Emit(new Notice(Masked(told.Said))).ConfigureAwait(false);
            return null;
        }

        /// <summary>
        /// The run did something that stands - a call ran, or a turn ended - so it never ends NotStarted from here
        /// (<see cref="NotHost"/>): the sink is told the conversation began, once.
        /// </summary>
        private async ValueTask ActedAsync()
        {
            if (totals.Acted)
            {
                return;
            }

            totals.Acted = true;
            await events.ConversationBegunAsync().ConfigureAwait(false);
        }

        private string Masked(string text) => run.Mask.Redact(text);

        /// <summary>Starts the bound <paramref name="span"/>, which hands the loop <paramref name="passed"/> once it passes.</summary>
        private void After(TimeSpan span, Arrival passed)
            => _ = Task.Delay(span, client._clock).ContinueWith(
                _ => _arrivals.Writer.TryWrite(passed),
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);

        /// <summary>Hands each message the engine posts to the loop, until the launch ends; the end of the messages is the end of a chat's launch.</summary>
        private async Task PostAsync(CancellationToken cancellationToken)
        {
            while (await run.Messages.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                if (client.PumpHeld is { } held)
                {
                    await held().WaitAsync(cancellationToken).ConfigureAwait(false);
                }

                lock (_handingOn)
                {
                    HandOnPosted();

                    // The launch has its outcome and takes nothing more (AgentMessageTaking.TryTake): what waits is the run's
                    // next launch's, or handed back as the run ends, and the pump ends.
                    if (_taking.GaveBack)
                    {
                        return;
                    }
                }
            }

            lock (_handingOn)
            {
                _arrivals.Writer.TryWrite(new Arrival.ChatEnded());
            }
        }

        /// <summary>
        /// The run's interrupt raised, on the thread that raised it: the messages posted before it are handed to the loop
        /// first, so the interrupt cuts what they queued rather than a message the launch was never given.
        /// </summary>
        private void Interrupted()
        {
            lock (_handingOn)
            {
                if (!_taking.GaveBack)
                {
                    HandOnPosted();
                    _arrivals.Writer.TryWrite(new Arrival.TurnInterrupted());
                }
            }
        }

        /// <summary>Hands the loop each message posted and not yet taken, in order: under <see cref="_handingOn"/>, which keeps what reaches the loop in the order it was given.</summary>
        private void HandOnPosted()
        {
            while (_taking.TryTake(out var message, out var taken))
            {
                HandOn(message, taken);
            }
        }

        /// <summary>Hands the loop <paramref name="message"/>, the launch's <paramref name="taken"/>th, under <see cref="_handingOn"/>.</summary>
        private void HandOn(AgentMessage message, int taken) => _arrivals.Writer.TryWrite(new Arrival.Posted(message, taken));

        /// <summary>
        /// Takes no message of the engine's more, and gives back to the run's messages every one the launch took and never
        /// gave the agent (<see cref="AgentMessageTaking.GiveBack"/>), in the order posted: handed to the loop and not read, read
        /// while the agent was asked for its handoff, written and dropped by an interrupt's receipt, or written and never
        /// taken by a turn - so the run's next launch takes them first, and what none takes is named as untaken where the
        /// run ends (<see cref="AgentMessages.Close"/>). Once, as the launch has its outcome, as the run's stop is raised - at
        /// once, on the thread that raises it, so the engine's closing of the messages after the stop finds them - or as it
        /// ends another way. A chat's
        /// lines are its own to count (<see cref="AgentRunResult.MessagesAnswered"/>), and none is given back.
        /// </summary>
        private void GiveBackUnsaid()
        {
            lock (_handingOn)
            {
                if (run.Chat)
                {
                    _taking.StopTaking();
                    return;
                }

                _taking.GiveBack();
            }
        }

        /// <summary>
        /// Whether the launch goes on past an answer that is the step's. Where it may take no other turn
        /// (<see cref="NoTurnLeft"/>), false, and nothing waiting is taken: the messages are left open, for the run's end to
        /// hand back what waits (<see cref="AgentMessages.Close"/>) and the launch's end what it took (<see cref="GiveBackUnsaid"/>).
        /// Else a message of the engine's handed to the loop and not read yet, or one posted as the answer was checked -
        /// handed to the loop now - begins a turn of its own; where none waits, the run's messages are ended there
        /// (<see cref="AgentMessages.EndUnlessWaiting"/>), so one posted after is refused, never taken by nobody.
        /// </summary>
        private bool GoesOnPastTheAnswer()
        {
            // A launch that may take no other turn ends on its answer, and takes nothing that waits: the run hands it back.
            if (NoTurnLeft() is not null)
            {
                return false;
            }

            lock (_handingOn)
            {
                if (_taking.Count != _postedRead)
                {
                    return true;
                }

                var waiting = _taking.EndUnlessWaiting();

                foreach (var (message, taken) in waiting)
                {
                    HandOn(message, taken);
                }

                return waiting.Count > 0;
            }
        }

        /// <summary>
        /// How the launch ends where it may take no other turn - the person's interrupt raised, the step's <c>maxTurns</c>
        /// answered over every message the launch took, the cost its <c>--max-budget-usd</c> holds reached, or its duration passed - null where one
        /// may follow: the one owner of whether the launch goes on. Claude Code takes each message of the engine's as it is
        /// posted, and counts its <c>--max-turns</c> afresh for each - only its budget is a bound it keeps across messages -
        /// so the harness holds the step's turns over the run itself: this is asked at a turn's result, before the turn a
        /// message written and not taken yet would begin is waited for, and before what waits is handed on past an answer
        /// that is the step's - where a bound is met the answer stands, and the launch is ended at once - and as each answer
        /// of the model's begins, one begun past a bound cut where it stands (<see cref="BeganPastItsBoundAsync"/>).
        /// </summary>
        private AgentRunResult? NoTurnLeft()
            => run.Interrupt?.Asked.IsCompleted == true ? Failed(AgentRunStatus.Cancelled, TurnCut)
                : AgentEndings.TurnsTaken(_answers, run.Limits, run.Mask) is { } taken ? taken
                : AgentEndings.BudgetSpent(_cost, run.Limits, run.Mask) is { } spent ? spent
                : run.Limits.MaxDuration is { } duration && client._clock.GetElapsedTime(_began) - ((run.Limits.Held?.SoFar ?? TimeSpan.Zero) - _heldBefore) >= duration ? AgentEndings.PastItsTime(duration, run.Mask)
                : null;

        /// <summary>
        /// The chat's messages ended - the person left - and the launch that was held open for them ends with its last
        /// text: at once where no turn runs and no line waits, its last turn's end its own; else the turn under way is
        /// interrupted and the lines waiting dropped, as the person's interrupt does, and the launch reads on to that
        /// turn's result - what it used counted - within the interrupt's bound, ending there. Null where the run was no
        /// chat, for the end of any run's messages reaches here too.
        /// </summary>
        private LaunchOutcome? ChatEnded()
        {
            if (!run.Chat)
            {
                return null;
            }

            if (!_inTurn && _pending.Count == 0)
            {
                return Left(withItsLastTurn: true);
            }

            _leaving = true;

            // The person's own interrupt cuts the turn already - unanswered yet, or answered with the cut turn's result still
            // to come; otherwise the launch asks its own. A turn cut is never interrupted again.
            if (!_chatCut)
            {
                AskToLeave();
            }

            After(InterruptBound, new Arrival.LeaveBound());

            return null;
        }

        /// <summary>
        /// Interrupts the turn under way, and drops the lines waiting, for the person left: the result that follows is the
        /// cut turn's.
        /// </summary>
        private void AskToLeave()
        {
            _leaveAsked = true;
            _chatCut = true;
            Interrupt(LeaveInterruptId);
        }

        /// <summary>The launch's end, where the person left and nothing is to come: no turn runs and no line waits.</summary>
        private LaunchOutcome? Leaving()
            => _leaving && !_inTurn && _pending.Count == 0 ? Left(withItsLastTurn: true) : null;

        /// <summary>The chat's launch ended for the person left, with its last text.</summary>
        /// <param name="withItsLastTurn">Whether it ends at its last turn's own end - false where a bound ended it while a turn ran.</param>
        private LaunchOutcome Left(bool withItsLastTurn)
        {
            _withItsLastTurn = withItsLastTurn;
            return new LaunchOutcome(new AgentRunResult(AgentRunStatus.Completed, FinalText: _chatText ?? _lastText ?? string.Empty));
        }

        /// <summary>
        /// The engine interrupted the agent's current turn alone: the interrupt control request is sent - the turn it cuts
        /// ends by itself, and what it had said stands - and a chat's launch is left open for the chat's next message,
        /// while a one shot ends at that interrupt's result (<see cref="OnTurnEndedAsync"/>). Between turns there is nothing
        /// to cut. Asked before the launch's init, when nothing is written to it (<see cref="_afterItsInit"/>), it ends a one
        /// shot at once, for nothing of it began, and a chat's launch where the init does not come within
        /// <see cref="InterruptBound"/> of the asking (<see cref="CutUnbegunAsync"/>): a person's interrupt never waits on a
        /// launch that may never start.
        /// </summary>
        private Task<LaunchOutcome?> OnTurnInterruptedAsync()
        {
            // A turn cut already - by an interrupt unanswered yet, or answered with its result still to come - is never
            // interrupted again.
            if ((!_inTurn && _pending.Count == 0) || _chatCut || _leaving)
            {
                return Task.FromResult<LaunchOutcome?>(null);
            }

            if (!_started && !run.Chat)
            {
                return Task.FromResult<LaunchOutcome?>(new LaunchOutcome(Failed(AgentRunStatus.Cancelled, TurnCut), KillNow: true));
            }

            _ = CutTheTurnAsync("the turn was interrupted where it stands; the conversation keeps what was said").ConfigureAwait(false);

            if (!_started)
            {
                _cutBeforeItsInit = _pending.Count + _postedBeforeItsInit;
                After(InterruptBound, new Arrival.CutBound());
            }

            return Task.FromResult<LaunchOutcome?>(null);
        }

        /// <summary>
        /// The bound of a chat's interrupt asked before the launch's init: where that init has not come, the launch is ended at
        /// once, and the messages that stood as it was asked are dropped and said so, as the interrupt would have dropped them;
        /// one typed since goes on with the chat. Null where it came, and the interrupt was written.
        /// </summary>
        private async Task<LaunchOutcome?> CutUnbegunAsync()
        {
            if (_started)
            {
                return null;
            }

            _dropped += _cutBeforeItsInit;
            await Emit(new MessagesDropped(_cutBeforeItsInit, _pending.Count + _postedBeforeItsInit - _cutBeforeItsInit)).ConfigureAwait(false);

            return new LaunchOutcome(
                Failed(AgentRunStatus.Cancelled, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{TurnCut}, and {Claude} had not started within {InterruptBound.TotalSeconds:0} s of it")),
                KillNow: true);
        }

        /// <summary>
        /// Interrupts the turn under way, said as <paramref name="why"/>: the interrupt control request is sent, and the result
        /// that follows is the cut turn's - the person's interrupt's, or a bound's (<see cref="_pastItsBound"/>).
        /// </summary>
        /// <param name="why">What the notice says of the cut.</param>
        private ValueTask CutTheTurnAsync(string why)
        {
            _chatCut = true;
            _chatInterruptId = "chat-interrupt";
            var said = Emit(new Notice(why));
            Interrupt(_chatInterruptId, () => _writtenBeforeTheCut = [.. _pending]);

            return said;
        }

        /// <summary>
        /// Closes the launch's input and waits for the launch to end by itself, its own exit awaited - never looked for
        /// again - for as long as it takes, told while it lasts as every wait of the harness is: what Claude Code writes
        /// and flushes as it ends is its own to finish. The step's own time, its stop, or an ending that ends the launch at
        /// once (<paramref name="cancellationToken"/>, which the launch's process was started with) ends it whole, at once.
        /// </summary>
        /// <param name="process">The launch's process.</param>
        /// <param name="cancellationToken">The launch's own token: cancelled, the process is ended whole.</param>
        private async Task EndAsync(Task<ProcessResult> process, CancellationToken cancellationToken)
        {
            _input.Writer.TryComplete();

            // A launch that has ended already - the loop read its end - has nothing to wait for; else its end reaches the
            // loop's arrivals still, as it does whenever it comes.
            if (process.IsCompleted)
            {
                return;
            }

            var exited = process.ContinueWith(_ => true, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            var waiting = Waits.ForAsync(
                token => exited.WaitAsync(token),
                new WaitWatch($"{Claude} to end once its input was closed", Tell, Bound: null, client._clock),
                cancellationToken);

            // The arrivals are read on until the launch's end, which comes once it exits or is ended: what its wait tells is
            // said as it is told, and the rest - the lines it writes after its outcome among them - passed by, for the launch
            // has its outcome.
            while (await _arrivals.Reader.ReadAsync(CancellationToken.None).ConfigureAwait(false) is var arrival and not Arrival.Ended)
            {
                if (arrival is Arrival.Told told)
                {
                    await SaidAsync(told).ConfigureAwait(false);
                }
            }

            await waiting.ConfigureAwait(false);
        }

        /// <summary>
        /// Waits for the launch to have ended, and says what its end could not reach or end - its container, a process of its
        /// tree a stop could not end - where it could not reach and end all it was to, however it ended, stopped among the
        /// ways: what the launch started may still run, which the step's stream and its result say. A stop raised beside what
        /// was met - a place this tool could not look past among it - says that after the stop in the step's stream, the
        /// stop's own end standing (<see cref="KnownCauses.ApartFromTheStop"/>); a stop raised beside a defect is no stop, and
        /// the defect, which the launch's end raises as it came, goes on.
        /// </summary>
        private async Task EndedAsync(Task<ProcessResult> process)
        {
            string? unreached;
            string? beside = null;

            try
            {
                unreached = (await process.ConfigureAwait(false)).Uncontained;
            }
            catch (Exception ex) when (KnownCauses.StoppedWithoutDefect(ex) && KnownCauses.FirstEnd(ex) is ProcessStoppedException stopped)
            {
                // The stop's own end stands - the launch's end read it as the stop it began as (OnEndedAsync) - and what was met
                // beside it, a place this tool could not look past among it, is said after it, never dropped with it.
                unreached = stopped.Uncontained;
                beside = KnownCauses.ApartFromTheStop(ex);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Stop(ex) || ex is ProgramStartException)
            {
                // A launch that never started, or a stop that says nothing of its container: how it ended was seen to
                // where it mattered.
                return;
            }

            if (unreached is not null)
            {
                var said = Masked($"Claude Code's launch ended, and {unreached}");
                totals.Uncontained.Add(said);
                await Emit(new Notice(said) { SaysLeft = true }).ConfigureAwait(false);
            }

            if (beside is not null)
            {
                await Emit(new Notice(Masked(KnownCauses.Then(StoppedLaunch, beside)))).ConfigureAwait(false);
            }
        }

        /// <summary>What a launch whose process was stopped says of it, before what was met beside the stop.</summary>
        private const string StoppedLaunch = "Claude Code's launch was stopped";

        /// <summary>
        /// Removes the session file the launch left all the same, told to keep none - its own, by its id, and nothing else -
        /// and says each directory a file could not be looked for in.
        /// </summary>
        private async Task RemoveSessionFileAsync()
        {
            var found = client.Transcripts(run).Find(_session);

            foreach (var unread in found.Unread)
            {
                await Emit(new Notice($"A session file Claude Code may have kept though told to keep none could not be looked for in {Masked(unread)}")).ConfigureAwait(false);
            }

            foreach (var file in found.Files.Where(file => Path.GetFileName(file) == _session + ".jsonl"))
            {
                try
                {
                    client._fileSystem.DeleteFile(file);
                }
                catch (Exception ex) when (KnownCauses.FileFailure(ex))
                {
                    // The launch's work stands: the file it left is said, and so is why it is still there.
                    await Emit(new Notice($"Claude Code kept a session file though told to keep none, and it could not be removed: '{file}': {Masked(ex.Message)}") { SaysLeft = true }).ConfigureAwait(false);
                    continue;
                }

                totals.Removed.Add(file);
                await Emit(new Notice($"Claude Code kept a session file though told to keep none, and it was removed: '{file}'")).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Writes what the loop gives the launch's input, line by line, until the input is closed, the launch stops reading
        /// or it has exited - a launch that ended by itself is waited on for nothing more, so its end reaches the loop.
        /// </summary>
        private static void Pump(ChannelReader<string> lines, Stream stream, CancellationToken exited)
        {
            try
            {
                while (lines.WaitToReadAsync(exited).AsTask().GetAwaiter().GetResult())
                {
                    while (lines.TryRead(out var line))
                    {
                        stream.Write(Utf8.GetBytes(line + "\n"));
                        stream.Flush();
                    }
                }
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Stop(ex))
            {
                // The launch has stopped reading, or has gone: what is left to write reaches nothing, and its end says why.
            }
        }

        private static JsonObject Answer(string requestId, JsonObject decision)
            => new()
            {
                ["type"] = "control_response",
                ["response"] = new JsonObject { ["subtype"] = "success", ["request_id"] = requestId, ["response"] = decision },
            };

        /// <summary>The answer to an <c>mcp_message</c>: its server's reply, as the SDK answers one.</summary>
        private static JsonObject McpAnswer(string requestId, JsonObject reply)
            => Answer(requestId, new JsonObject { ["mcp_response"] = reply });

        private static JsonObject Error(string requestId, string error)
            => new()
            {
                ["type"] = "control_response",
                ["response"] = new JsonObject { ["subtype"] = "error", ["request_id"] = requestId, ["error"] = error },
            };

        private static async Task Quietly(Task task)
        {
            try
            {
                await task.ConfigureAwait(false);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Stop(ex) || ex is ProgramStartException)
            {
                // Its end was seen to where it mattered.
            }
        }

        /// <summary>
        /// Waits for the launch's own tasks - the calls of the engine's tool server - to have
        /// ended: each hands the loop how it ended, its fault among them, so none ends the launch's end in turn.
        /// </summary>
        private static async Task Ended(Task tasks)
        {
            try
            {
                await tasks.ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Each fault was handed to the loop as an arrival, and said there: the launch's end goes on whole.
            }
        }
    }
}
