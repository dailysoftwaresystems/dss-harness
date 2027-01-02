using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Output;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Agents.Loop;

/// <summary>
/// What a run of the loop is held to beyond the run itself: the client it runs as, the model's entry and its provider's -
/// the most a reply holds, and the prices its cost is counted at - and the client's tries.
/// </summary>
/// <param name="Client">The client's key under <c>agentClients</c>, as its records name it.</param>
/// <param name="Provider">The provider's entry: its name and the currency its prices are in.</param>
/// <param name="Model">The model's entry: the most a reply holds, and its prices.</param>
/// <param name="MaxRetries">How many times a failed request is asked again: the client's, <see cref="DefaultMaxRetries"/> where it says none.</param>
/// <param name="MaxRetryWait">
/// The longest wait before a request is asked again: the client's, <see cref="DefaultMaxRetryWait"/> where it says none. A
/// rate limit that names a longer one is the account at its limit, and a service that names a longer one has failed.
/// </param>
public sealed record ToolLoopTerms(
    string Client,
    AgentProviderConfig Provider,
    AgentModelConfig Model,
    int MaxRetries = ToolLoopTerms.DefaultMaxRetries,
    TimeSpan? MaxRetryWait = null)
{
    /// <summary>How many times a failed request is asked again where the client says not: six.</summary>
    public const int DefaultMaxRetries = 6;

    /// <summary>The longest wait before a request is asked again where the client says not: five minutes.</summary>
    public static readonly TimeSpan DefaultMaxRetryWait = TimeSpan.FromSeconds(300);

    /// <summary>The longest wait before a request is asked again.</summary>
    public TimeSpan LongestWait => MaxRetryWait ?? DefaultMaxRetryWait;

    /// <summary>
    /// The longest wait a client whose entry is <paramref name="client"/> waits before asking again - what the entry
    /// says, else <see cref="DefaultMaxRetryWait"/> - past which a limit is the account's, met, and never waited.
    /// </summary>
    /// <param name="client">The client's entry under <c>agentClients</c>; null where the configuration declares none.</param>
    public static TimeSpan LongestWaitOf(AgentClientConfig? client)
        => client?.MaxRetryWaitSeconds is { } seconds ? TimeSpan.FromSeconds(seconds) : DefaultMaxRetryWait;

    /// <summary>The terms an API client works a run by: its entries' - the provider, the model, and the client's own tries and longest wait.</summary>
    /// <param name="client">The client's key under <c>agentClients</c>.</param>
    /// <param name="entries">The run's entries.</param>
    public static ToolLoopTerms Of(string client, AgentEntries entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        return new ToolLoopTerms(
            client,
            entries.Provider,
            entries.Model,
            entries.Client?.MaxRetries ?? DefaultMaxRetries,
            LongestWaitOf(entries.Client));
    }

    /// <summary>
    /// Why <paramref name="run"/> may not start on an API client of <paramref name="kind"/> - its entries missing, of a
    /// provider the client does not reach, of another provider than the run's, or at no absolute address - and null
    /// where it may.
    /// </summary>
    /// <param name="run">The run.</param>
    /// <param name="kind">The client's kind, as the tool builds it in.</param>
    public static string? Unstartable(AgentRun run, AgentClientKind kind)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(kind);

        return run.Entries is not { } entries ? "the run was given no entries of its provider, model and client, which every request is built from"
            : !string.Equals(entries.Provider.Type, kind.ProviderType, StringComparison.Ordinal) ? $"the run's provider '{entries.Provider.Name}' is of type '{entries.Provider.Type}', and {kind.Name} reaches '{kind.ProviderType}' alone"
            : run.Provider is { } named && !string.Equals(named, entries.Provider.Name, StringComparison.Ordinal) ? $"the run is of provider '{named}', and the entries it was given are provider '{entries.Provider.Name}''s"
            : !Uri.TryCreate(entries.Provider.Api, UriKind.Absolute, out _) ? $"provider '{entries.Provider.Name}' api '{entries.Provider.Api}' is no absolute address"
            : null;
    }
}

/// <summary>
/// The loop the two API clients share: one request after another over a provider
/// (<see cref="IChatProvider"/>), each turn's calls decided and run by the harness's tool runtime before the agent goes on,
/// and everything that happens told as the run's events. The loop owns the budgets, the policy and the tools, the events,
/// the stored conversation, the keys, the retries and the stops; the provider owns its wire.
/// </summary>
/// <remarks>
/// <para>
/// The conversation is stored as the provider's own messages under the agent's <c>sessions/&lt;id&gt;/</c>
/// (<see cref="StoredConversation"/>), one line for each point where the history is whole again: an agent's message
/// that called tools is stored with the answers to them, and one the provider paused with what goes on from it, so a run
/// cut anywhere leaves a history the provider takes. A message the engine wrote is stored with the turn that answered it;
/// one no turn answered is not stored, and a step that goes on in the conversation says it again. A message of the
/// agent's that says nothing and calls nothing is never stored: an empty message is no history a provider takes.
/// </para>
/// <para>
/// A turn is one answer of the agent's: the request that asks for it, and every request it is asked again by - a turn
/// the provider paused goes on as the same turn, and one thrown away, cut off while it called a tool or failed part way,
/// is asked again as the same turn. Each counts against the step's <c>maxTurns</c> but a handoff turn's. Every request's
/// usage is counted at the model's prices, and no request is sent once the step's budget is spent, but in the handoff
/// turn. An answer cut off at its length, or paused, is gone on from: the answer is every piece of it, in order, but
/// one the provider tells apart from its turn's text (<see cref="ChatTurn.Answer"/>), which is the whole answer.
/// </para>
/// <para>
/// No call runs undecided: a run given no policy is never started, and every call is decided by the runtime - its tool
/// among those the step is given, its input held to the tool's schema, its place to the agent's roots and the policy -
/// before it runs, a denial answered with its rule's sentence, which the agent reads.
/// </para>
/// <para>
/// A loop is its client's for the client's life, every run of the client through it, in parallel too: an envelope the
/// provider refused as a schema is remembered by the provider's API address, the model and the envelope exactly as sent,
/// so a later run of that envelope on that model sends it as no schema from its first request, and says it in words.
/// </para>
/// </remarks>
/// <param name="fileSystem">Keeps the conversation and the step's records.</param>
/// <param name="tools">The host each run's tool runtime is opened on.</param>
/// <param name="goesOnWith">
/// How the loop's client goes on with a stored conversation (<see cref="AgentClientCapabilities.GoesOnWith"/>), handed by
/// the client: what the one rule of a new conversation reads (<see cref="AgentPromptParts.NewConversation"/>), so the first
/// message the loop sends and the one the runner records never disagree.
/// </param>
/// <param name="clock">Times the run's bounds - its duration, a stall, a handoff's bound - and each wait.</param>
/// <param name="wait">Waits before a request is asked again; <see cref="Task.Delay(TimeSpan, TimeProvider, CancellationToken)"/> on the clock where none is given.</param>
/// <param name="jitter">
/// A number from naught up to one, which takes up to a quarter off each doubled wait - a wait the provider names is kept as
/// named; a random one where none is given.
/// </param>
public sealed class ToolLoop(
    IFileSystem fileSystem,
    AgentToolHost tools,
    AgentConversationHandling goesOnWith,
    TimeProvider clock,
    Func<TimeSpan, CancellationToken, Task>? wait = null,
    Func<double>? jitter = null)
{
    /// <summary>What the agent is told when its answer was cut off at its length and called no tool.</summary>
    public const string ContinueNudge = "Your answer was cut off at its length. Go on from exactly where it stopped.";

    /// <summary>How many times in a row an answer cut off at its length is nudged on before the run ends <see cref="AgentRunStatus.Truncated"/>.</summary>
    public const int MostNudges = 2;

    /// <summary>
    /// What a turn the provider paused is waited for as (<see cref="Retrying"/>): each pause a cause that passes, told, and
    /// the turn sent again at once for as long as the provider pauses it, within the step's own bounds.
    /// </summary>
    public const string PausedTurn = "the turn the provider paused";

    /// <summary>Why a paused turn is sent again, as each pause is told after <see cref="PausedTurn"/>.</summary>
    public const string PausedAgain = "it is sent again with nothing added, and goes on where it stopped";

    /// <summary>Where a turn its request held to a schema was cut off, as the run says it: thrown away, never nudged on.</summary>
    public const string WhileHeld = "while it wrote an answer held to its schema";

    /// <summary>Why a turn's calls are cut, and its request abandoned, when the run pauses: what each call it cut is answered.</summary>
    public const string Pausing = "the run is pausing";

    /// <summary>Why a turn's calls are cut, and its request abandoned, when the step ran past its time.</summary>
    public const string PastItsTime = "the step ran past its time";

    /// <summary>Why a turn's calls are answered unrun when the step's budget was spent by the turn that made them.</summary>
    public const string BudgetSpent = "the step's budget is spent";

    /// <summary>The wait before the first try after a failure, before it doubles.</summary>
    public static readonly TimeSpan FirstWait = TimeSpan.FromSeconds(2);

    /// <summary>The longest a doubled wait grows to.</summary>
    public static readonly TimeSpan LongestDoubledWait = TimeSpan.FromSeconds(60);

    private readonly IFileSystem _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
    private readonly AgentToolHost _tools = tools ?? throw new ArgumentNullException(nameof(tools));
    private readonly AgentConversationHandling _goesOnWith = goesOnWith;
    private readonly TimeProvider _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly Func<TimeSpan, CancellationToken, Task> _wait = wait ?? ((delay, token) => Task.Delay(delay, clock, token));
    private readonly Func<double> _jitter = jitter ?? Random.Shared.NextDouble;

    // The envelopes the provider refused as a schema, each with what it said, masked by the run it refused: what no later
    // run of the client's sends that model as its schema again.
    private readonly ConcurrentDictionary<RefusedFormat, string> _refusedFormats = new();

    /// <summary>
    /// An envelope a provider refused as a schema: the address of the provider's API the request went to, the model it
    /// asked for, and the envelope exactly as the request carried it - what the refusal is of, for a format's grammar is
    /// compiled for a model and the envelope alone.
    /// </summary>
    private readonly record struct RefusedFormat(string Api, string Model, string Envelope);

    /// <summary>
    /// The most a run's first request asks for: a quarter of the most a reply of the model holds, rounded up,
    /// so an ordinary turn reserves no more of the account's output allowance than it needs; a turn cut off
    /// while it calls a tool, before it wrote anything, or while its request held it to a schema doubles it, up to the most,
    /// for the rest of the run.
    /// </summary>
    /// <param name="most">The most a reply of the model holds.</param>
    public static long FirstMaxTokens(long most) => Math.Max(1, (most + 3) / 4);

    /// <summary>
    /// What the run is told where the provider refused the step's envelope as a schema: its requests send none from then
    /// on, and a message of the conversation says it in words.
    /// </summary>
    /// <param name="why">What the provider said, masked.</param>
    public static string SchemaSaidInWords(string why)
        => $"The provider refused the step's envelope as a schema ({why}): the run's requests send it no more, and a message of the conversation says it in words; the harness's own check still holds every answer to it.";

    /// <summary>
    /// What a run is told where the provider refused the step's envelope as a schema on the model it asks earlier in this
    /// session: its requests send none from then on, and a message of the conversation says it in words.
    /// </summary>
    /// <param name="why">What the provider said when it refused it, masked.</param>
    public static string SchemaRefusedEarlier(string why)
        => $"The provider refused the step's envelope as a schema on this model earlier in this session ({why}): the run's requests send it none, and a message of the conversation says it in words; the harness's own check still holds every answer to it.";

    /// <summary>
    /// What the run is told where the model's answer matched nothing of the step's envelope as a schema: its requests send
    /// none from then on, and a message of the conversation says it in words.
    /// </summary>
    /// <param name="why">What the provider said, masked.</param>
    public static string SchemaUnmetSaid(string why)
        => $"The model's answer matched nothing of the step's envelope as a schema ({why}): what it wrote is thrown away, the run's requests send the schema no more, and a message of the conversation says it in words; the harness's own check still holds every answer to it.";

    /// <summary>The wait before the <paramref name="retry"/>th try after a failure: <c>min(60 s, 2 s x 2^(n-1))</c>, up to a quarter of it taken off by <paramref name="jitter"/>.</summary>
    /// <param name="retry">Which try after the failure, from one.</param>
    /// <param name="jitter">A number from naught up to one.</param>
    public static TimeSpan Backoff(int retry, double jitter)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(retry, 1);

        var doubled = FirstWait.TotalSeconds * Math.Pow(2, retry - 1);

        return TimeSpan.FromSeconds(Math.Min(doubled, LongestDoubledWait.TotalSeconds) * (1 - (0.25 * Math.Clamp(jitter, 0, 1))));
    }

    /// <summary>Works <paramref name="run"/> over <paramref name="provider"/>, as <see cref="IAgentClient.RunAsync"/> does.</summary>
    /// <param name="run">The run, resolved.</param>
    /// <param name="events">Where what happens is emitted.</param>
    /// <param name="provider">The provider's side of the loop.</param>
    /// <param name="terms">The client, the model's entry and the tries.</param>
    /// <param name="cancellationToken">The hard stop.</param>
    /// <returns>How the run ended.</returns>
    public async Task<AgentRunResult> RunAsync(AgentRun run, IAgentEventSink events, IChatProvider provider, ToolLoopTerms terms, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(terms);

        var began = _clock.GetTimestamp();

        if (Unstartable(run, terms) is { } refused)
        {
            return AgentEndings.NotStarted(terms.Client, refused.Because, refused.Why, run.Model, run.Mask);
        }

        var looping = new Looping(this, run, events, provider, terms);
        AgentRunResult? result = null;

        try
        {
            result = await looping.RunAsync(cancellationToken).ConfigureAwait(false);

            return result with { Duration = _clock.GetElapsedTime(began) };
        }
        finally
        {
            // Raised, the run answers nothing: what it did and used until then is told, for the run's result to hold.
            if (result is null && looping.SoFar is { } did)
            {
                run.Raised?.Invoke(did with { Duration = _clock.GetElapsedTime(began) });
            }
        }
    }

    /// <summary>Why the run may not start, and the reason a run that never began gives; null where it may.</summary>
    /// <param name="run">The run.</param>
    /// <param name="terms">The client, the model's entry and the tries.</param>
    private (AgentNotStartedBecause Because, string Why)? Unstartable(AgentRun run, ToolLoopTerms terms)
        => run.Model is not { Length: > 0 } ? (AgentNotStartedBecause.ConfigurationWrong, AgentEndings.NoModel)
            : run.Ground is not { } ground ? (AgentNotStartedBecause.ConfigurationWrong, AgentEndings.NoPolicy)
            : run.SessionsDirectory is not { Length: > 0 } ? (AgentNotStartedBecause.ConfigurationWrong, "the run was given no place to keep its conversation")
            : !string.Equals(terms.Model.Code, run.Model, StringComparison.Ordinal) ? (AgentNotStartedBecause.ConfigurationWrong, $"the step runs on '{run.Model}', and the model's entry it was given is '{terms.Model.Code}'")
            : terms.Model.MaxOutputTokens < 1 ? (AgentNotStartedBecause.ConfigurationWrong, $"the entry of '{terms.Model.Code}' says no maxOutputTokens, and a request asks for at most that many")
            : run.Conversation is { } handed && !string.Equals(handed.Client, terms.Client, StringComparison.Ordinal) ? (AgentNotStartedBecause.ConfigurationWrong, $"the conversation it was handed is client '{handed.Client}''s, and a conversation is gone on with by the client that began it")
            : run.Conversation is { } named && !OrchestratorLayout.IsSessionId(named.Id) ? (AgentNotStartedBecause.ConfigurationWrong, $"the conversation it was handed is named '{named.Id}', which is no conversation's id: {OrchestratorLayout.SessionIdShape}")
            : run.Credential is null ? (AgentNotStartedBecause.KeyMissing, "the run was given no credential, and every request is signed with a key")
            : run.Credential is { Keys.Count: 0 } credential ? (AgentNotStartedBecause.KeyMissing, AgentEndings.NoKey(credential.Auth))
            : _tools.Unserved(AgentTools.Offered(ground, AgentToolOffer.Of(run))) is { } unserved ? (AgentNotStartedBecause.ConfigurationWrong, unserved)
            : null;

    /// <summary>
    /// One request answered - and whether that request held the answer to a schema - or how the run ends, or that the run
    /// left it: the run's pause or the handoff's bound abandoned it, or what failed requests used spent the step's budget,
    /// which the loop's top ends the run on. An answered one is kept as it was sent, for a decline's credit is of it alone.
    /// </summary>
    private sealed record Sent(ChatTurn? Turn = null, AgentRunResult? Ending = null, bool Left = false, bool Held = false, ChatRequest? Request = null);

    /// <summary>The credit a declined request left, with the request it was given for: it goes with no other.</summary>
    /// <param name="Credit">The credit.</param>
    /// <param name="Declined">The request the model declined.</param>
    private sealed record Credited(AgentFallbackCredit Credit, ChatRequest Declined);

    /// <summary>A move taken and not yet said, for its entry's lane has not let the request in: what is said of it once it has.</summary>
    private sealed class Unsaid
    {
        /// <summary>Each entry passed over to reach the one moved to, those whose lane never let a request in among them.</summary>
        public List<FallbackPassedOver> Passed { get; } = [];

        /// <summary>The move; null once its entry was passed over, until the one onward is taken.</summary>
        public FallbackStarted? Started { get; set; }

        /// <summary>What the conversation was told for the entry moved to: its level, the envelope in words, a handoff's question.</summary>
        public List<AgentEvent> Told { get; } = [];
    }

    /// <summary>Why the run can go no further from a turn: how it ends, and why.</summary>
    private sealed record Stuck(AgentRunStatus Status, string Why);

    /// <summary>What became of a turn the agent goes on from: it goes on, or, where <see cref="Stuck"/> says why, it cannot.</summary>
    private sealed record Went(Stuck? Stuck = null)
    {
        /// <summary>The agent goes on.</summary>
        public static readonly Went On = new();
    }

    /// <summary>
    /// A time the run is held to - the step's, a handoff's bound - on the loop's clock: its token cancelled once the time
    /// is spent, and whether it is spent read from the clock itself. A timer's callback a busy machine runs late never
    /// lets a request go out past the time: the clock passed it, so it has passed, and the token is cancelled then.
    /// </summary>
    private sealed class ClockLimit : IDisposable
    {
        private readonly TimeProvider _clock;
        private readonly DateTimeOffset? _due;
        private readonly CancellationTokenSource _source;
        private readonly HeldTime? _held;
        private readonly TimeSpan _heldBefore;
        private readonly IDisposable? _standsStill;

        /// <summary>A limit of <paramref name="limit"/> from now; none where it is null or infinite. It stands still while <paramref name="held"/> is held, where one is given.</summary>
        public ClockLimit(TimeSpan? limit, TimeProvider clock, HeldTime? held = null)
        {
            _clock = clock;
            var most = limit is { } given && given != Timeout.InfiniteTimeSpan ? given : (TimeSpan?)null;
            _due = most is { } span ? clock.GetUtcNow() + span : null;
            _source = most is { } after ? new CancellationTokenSource(after, clock) : new CancellationTokenSource();

            if (_due is not null && held is not null)
            {
                _held = held;
                _heldBefore = held.SoFar;
                _standsStill = held.Holds(_source, () => Due!.Value - _clock.GetUtcNow());
            }
        }

        /// <summary>When it is spent, what was held since it began added; null for no limit.</summary>
        private DateTimeOffset? Due => _held is null ? _due : _due + (_held.SoFar - _heldBefore);

        /// <summary>Cancelled once the time is spent.</summary>
        public CancellationToken Token => _source.Token;

        /// <summary>Whether the time is spent: its token cancelled, or the clock past it - which cancels the token.</summary>
        public bool HasPassed()
        {
            if (!_source.IsCancellationRequested && _held?.Now != true && Due is { } due && _clock.GetUtcNow() >= due)
            {
                _source.Cancel();
            }

            return _source.IsCancellationRequested;
        }

        public void Dispose()
        {
            _standsStill?.Dispose();
            _source.Dispose();
        }
    }

    /// <summary>One run of the loop: its conversation, its counts and its bounds.</summary>
    private sealed class Looping(ToolLoop loop, AgentRun run, IAgentEventSink events, IChatProvider provider, ToolLoopTerms terms)
    {
        /// <summary>
        /// One entry of the run's order this loop may serve: a model with one of its provider's keys, at the level the
        /// step gives it, under the terms of its model's entry - or, where it cannot be used here, the reason it cannot,
        /// said and passed over when its turn comes.
        /// </summary>
        private sealed record Serving(string Model, string? Effort, AgentKey? Key, ToolLoopTerms? Terms, string? Unusable)
        {
            /// <summary>The name of the entry's key, held or not: what the entry is said by where its key is not held.</summary>
            public string? KeyName { get; init; } = Key?.Name;

            public bool Usable => Unusable is null && Key is not null && Terms is not null;
        }

        // The messages sent and not yet stored: the engine's, and what began the turn under way.
        private readonly List<string> _pending = [];

        // What the run took of the engine's messages: each given once a request that carried it is answered and its turn
        // stored, and the rest given back as the run ends; and how many of them the request under way carries.
        private readonly AgentMessageTaking _taking = new(run.Messages);
        private int _carried;

        // The ids of the posted messages said since the model last answered: its next answer is what says each reached it.
        private readonly List<string> _toldSince = [];

        // The step's answer set aside for the engine's messages told after it, which no answered and stored request has
        // carried yet (Store, the one owner of what was carried) - as written, or as its gate read it: where the run may
        // take no other turn before one does, it stands.
        private readonly AgentAnswerAside _aside = new();

        // The agent's messages the provider paused, sent again after the pending ones and stored with what goes on from them.
        private readonly List<string> _paused = [];

        private readonly AgentUsageTally _used = new();
        private readonly List<string> _keysRefused = [];

        // How many keys the order holds, counted once a refusal first asks: a refused key is never asked again, so all are
        // refused where as many are.
        private int? _keysGiven;

        // The order as the fallback's shared rules read it, once a move is planned (Entries).
        private IReadOnlyList<AgentRunEntry>? _entries;
        private readonly CancellationTokenSource _pause = new();

        // The person's cut of the turn under way (the run's AgentTurnInterrupt): the request under way left where it
        // stands, the calls running cut, and the run ended Cancelled at the loop's top, with what it used.
        private readonly CancellationTokenSource _cut = new();
        private readonly string _session = run.Conversation?.Id ?? run.SessionId ?? Guid.NewGuid().ToString("D");

        // The run's order on this provider and client: the serving model's keys in the credential's order, then each
        // later model of the same provider and client with each of its keys, each model's keys before the next model, up
        // to the first entry of another provider or client - the loop's own walk, inside the one conversation. That entry
        // and every one after it are the runner's.
        private readonly List<Serving> _order = [.. (run.Credential?.Keys ?? []).Select(key => new Serving(run.Model!, run.Effort, key, terms, null))];

        // The limits the run remembers, each with the client whose entry met it: an entry a limit covers is passed
        // over until it lifts, for the rest of the run.
        private readonly List<(AgentAccountLimit Limit, string Client)> _limits = [];

        // Whether the step has a model after this one to go on with, on any client: a declined request is to leave it a credit.
        private readonly bool _goesOn = run.Fallback.Any(entry => entry.Usable);

        // The answer so far: each piece cut off at its length that the agent went on from, in order - each stored with the
        // conversation, so whichever entry goes on from it goes on with this answer.
        private readonly StringBuilder _said = new();

        // What the provider paused of the turn under way wrote of the answer: thrown away with it (LeavePaused), and part of
        // the answer so far once the turn is stored.
        private readonly StringBuilder _pausedSaid = new();

        private StoredConversation? _conversation;
        private AgentToolRuntime? _runtime;
        private ClockLimit? _deadline;
        private int _at;
        private int _turns;
        private int _counted;
        private int _retries;
        private int _nudges;
        private bool _inTurn;

        // Whether the provider began an answer of the model asked, or answered a request: the conversation is begun, and a
        // model it does not serve, met after, fails the run, which began - but for an entry the run moved to that has begun
        // no answer (_brought), which is passed over.
        private bool _answered;

        // The move that brought the run to the entry serving it now, for as long as the provider has begun no answer of that
        // entry's: one the provider does not serve is passed over, and the run goes on from what brought it there. Null on
        // the run's first entry, and once an answer began.
        private Planned? _brought;

        // The move a declined turn planned, or a failed request that spent the budget: taken, and said, as the next turn
        // begins (BeginTurnAsync) - the handoff's where no other may - and never where none does.
        private Planned? _toTake;

        // The move taken whose entry's lane has let no request in yet, said as it does (SayMoveAsync): a run that ends before
        // it does stands on no entry never asked.
        private Unsaid? _unsaid;

        // The entry the run stands on where a move was said (StandsOn).
        private Serving? _stands;
        private AgentUsage _turnUsage = AgentUsage.None;
        private long _maxTokens = FirstMaxTokens(terms.Model.MaxOutputTokens);
        private decimal _cost;
        private string? _unknown;
        private bool _handing;

        // The handoff asked as the conversation is nearly full, and whether the turn before the next one ran calls: turns of the
        // run like any other, held to the same bounds, so nothing of them is the pause's handoff turn.
        private readonly AgentFullHandoff _full = new(run.Fill, run.Handoff.MaxAnswers, run.Output);
        private bool _callsAnswered;

        // The provider's own searches a turn's calls ask together are counted one at a time; one whose cost could not be
        // counted against the step's budget ends the run at the loop's next top, as a request's does at once.
        private readonly SemaphoreSlim _searchCounting = new(1, 1);
        private AgentRunResult? _searchUncounted;

        // The credit a declined request left, sent back with that same request on the next model (Redeemable); dropped once
        // an answer to the request that carried it begins, where the provider refuses it, and where any other request is
        // sent in its place.
        private Credited? _credit;

        // The gate of the step's answer, where it names an output; and whether the answer it last sent back read as no JSON.
        private readonly StructuredOutputGate? _gate = run.Output is { } output ? new(output, run.Mask) : null;
        private bool _jsonAlone;

        // Whether the step's envelope failed as a schema, refused by the provider or matched by nothing the model wrote: the
        // run's requests then send none, the envelope said in words in a message of the conversation - never in its system
        // prompt, which every stored turn was made under.
        private bool _schemaRefused;

        // The level a provider that caches the conversation is sent top-level once a move has changed it
        // (ChatRequest.FirstEffort): the one it began at while changes are told in the conversation, the new one once a
        // change no message names is sent top-level instead.
        private string? _firstEffort;

        private StoredConversation Conversation => _conversation!;

        private AgentToolRuntime Runtime => _runtime!;

        private CancellationToken Deadline => _deadline!.Token;

        private Serving Now => _order[_at];

        /// <summary>
        /// The entry the run stands on, by the rule the walk reads its events with: the last a move was said to, whether it
        /// served anything or not, but one the provider does not serve, which leaves the run on the entry that move left.
        /// </summary>
        private Serving StandsOn => _stands ?? _order[0];

        public async Task<AgentRunResult> RunAsync(CancellationToken stop)
        {
            try
            {
                return await RunTakingAsync(stop).ConfigureAwait(false);
            }
            finally
            {
                // However the run ends - raised among the ways - what it took of the engine's messages and no answered
                // request carried is given back, once.
                _taking.GiveBack();
            }
        }

        private async Task<AgentRunResult> RunTakingAsync(CancellationToken stop)
        {
            loop._fileSystem.CreateDirectory(run.StepDirectory);
            JoinLaterEntries();

            using var counting = _searchCounting;
            await using var runtime = _runtime = loop._tools.Open(run, events, run.NativeSearch is { } native ? (query, cancellationToken) => NativeSearchAsync(native, query, cancellationToken) : null);
            var system = Masked(AgentPromptParts.SystemOf(run, AgentPromptParts.NewConversation(loop._goesOnWith, run)));
            var tools = provider.Tools(runtime.Tools);
            using var conversation = _conversation = StoredConversation.Open(
                loop._fileSystem,
                OrchestratorLayout.SessionDirectoryIn(run.SessionsDirectory!, _session),
                system,
                tools);
            using var deadline = _deadline = new ClockLimit(run.Limits.MaxDuration, loop._clock, run.Limits.Held);
            using var pause = _pause;
            using var interrupted = _cut;

            // The run's pause abandons the request under way and cuts the calls running: the handoff is asked at once.
            _ = run.Handoff.WhenAsked.ContinueWith(
                _ => _pause.TryCancel(),
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnRanToCompletion | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);

            // The person's interrupt does the same, and the run ends Cancelled: its turn cut where it stands.
            _ = run.Interrupt?.Asked.ContinueWith(
                _ => _cut.TryCancel(),
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnRanToCompletion | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);

            if (run.Conversation is not null)
            {
                // A conversation goes on with what it began with, as every request of it was sent: never the run's own. One
                // begun with a task shared with other agents is said nothing of: that is how its system prompt was composed.
                if (!string.Equals(conversation.SystemPrompt, system, StringComparison.Ordinal) && !conversation.SystemPrompt.StartsWith(AgentPromptParts.SharedLead, StringComparison.Ordinal))
                {
                    await Emit(new Notice($"The conversation {_session} goes on with the system prompt it began with; the step's composes otherwise now.")).ConfigureAwait(false);
                }

                if (!string.Equals(conversation.Tools, tools, StringComparison.Ordinal))
                {
                    await Emit(new Notice($"The conversation {_session} goes on with the tools it began with; the step's compose otherwise now.")).ConfigureAwait(false);
                }
            }

            await Emit(new SessionStarted(
                terms.Client,
                run.Model!,
                FileContentHash.OfText(conversation.SystemPrompt),
                [.. runtime.Tools.Select(tool => tool.Name)],
                run.Skills,
                HandedConversation: run.Conversation is not null,
                run.Provider,
                Effort: run.Effort,
                SessionId: _session,
                Credential: new AgentCredentialSource(AgentCredentialSource.EnvironmentFile, Now.Key!.Name))).ConfigureAwait(false);

            // The first message: a compacted conversation begins with the engine's compaction record, whole; any
            // other begins with the run's parts in their order, the repository map only where the conversation is a
            // new one and the continuation record only where it is, which on an API client a handed conversation never
            // is - the message exactly as AgentPromptParts writes it, so its one reader takes it apart again. Where the
            // message begins with the map, the provider is asked to carry it as its own part, a cache mark set on it
            // alone where the provider sets one.
            var newConversation = AgentPromptParts.NewConversation(loop._goesOnWith, run);
            var shared = AgentPromptParts.SharedOf(run, newConversation);
            string? mapPart = run.Compaction is null && newConversation && shared is null && run.Map is { Length: > 0 } map
                ? AgentPromptParts.MapPart(map)
                : null;
            var first = run.Compaction is { Length: > 0 } compacted
                ? compacted
                : await AgentPromptParts.FirstMessageAsync(run, newConversation, stop).ConfigureAwait(false);

            await SayAsync(first, AgentMessageKind.FirstPrompt, mapPart, shared).ConfigureAwait(false);

            // A provider whose wire holds no answer to the schema is told it in words in a message of its own after the
            // first, as a provider that refuses the schema part way is: every conversation the run begins, a compacted
            // one among them, is told it once.
            if (_gate is { } gate && !provider.SendsSchema)
            {
                await SayAsync(AgentEnvelope.InWords(gate.Envelope), AgentMessageKind.EnvelopeInWords).ConfigureAwait(false);
            }

            // An envelope the provider refused as a schema on the run's model earlier in the client's life is told the same
            // way, from the run's first request: none of its requests sends it.
            await RefusedEarlierAsync().ConfigureAwait(false);

            var result = await LoopAsync(stop).ConfigureAwait(false);

            // A run asked for a handoff as its conversation came near its context says what it gave: its handoff, or how it
            // ended before it gave one. A pause's own turn said its own.
            if (_full.Why is not null && !_handing)
            {
                await Emit(result.Handoff is { } handed ? HandoffAnswered.Of(handed) : new HandoffAnswered(false, result.Error ?? $"the run ended {result.Status}")).ConfigureAwait(false);
            }

            // A turn the run ended in the middle of ends with it.
            await LeaveTurnAsync($"the run ended {result.Status}").ConfigureAwait(false);

            return Finished(result);
        }

        /// <summary>Takes turns until the run ends: each request answered, its calls run, its answer checked.</summary>
        private async Task<AgentRunResult> LoopAsync(CancellationToken stop)
        {
            while (true)
            {
                if (PauseAsked())
                {
                    return await HandOffAsync(stop).ConfigureAwait(false);
                }

                // The turn cut by the person's interrupt ends the run where it stands: what the conversation holds whole
                // is stored, what the run used is counted, and the next message goes on from there; so does a bound met.
                // An answer set aside for messages no answered request carried yet stands instead, and they are given back.
                if (NoTurnLeft() is { } ended)
                {
                    return await _aside.StandingAsync().ConfigureAwait(false) ?? ended;
                }

                if (!_inTurn)
                {
                    // Between two answers, the calls of the last one answered: a conversation nearly full is handed off by its
                    // own agent, asked with those answers.
                    if (_callsAnswered && _full.Due)
                    {
                        await Emit(new HandoffAsked(_full.Asked())).ConfigureAwait(false);
                        await AskFullAsync().ConfigureAwait(false);
                    }

                    _callsAnswered = false;
                    _counted++;
                    await BeginTurnAsync().ConfigureAwait(false);
                }

                var sent = await AnswerAsync(stop, null).ConfigureAwait(false);

                if (sent.Left)
                {
                    continue;
                }

                if (sent.Ending is { } ending)
                {
                    return ending;
                }

                var turn = sent.Turn!;

                if (await CountedAsync(turn).ConfigureAwait(false) is { } uncounted)
                {
                    return uncounted;
                }

                if (await GoesOnAsync(turn, sent.Held).ConfigureAwait(false) is { } went)
                {
                    if (went.Stuck is { } stuck)
                    {
                        return Ended(stuck.Status, stuck.Why);
                    }

                    continue;
                }

                _full.Began();

                switch (turn.Stop)
                {
                    case ChatStop.Done when _full.Why is not null:
                    {
                        // The handoff asked as the conversation came near its context, given: the run ends on it.
                        await AnsweredAsync(turn).ConfigureAwait(false);
                        Store(Kept(turn));
                        var handoff = Said(turn);
                        _jsonAlone = false;

                        if (AgentHandoffSignal.AnswerOf(run.Output is null ? null : Parsed(handoff), handoff) is { } left)
                        {
                            return AgentEndings.ContextHandedOff(left, null, _full.Why, run.Mask);
                        }

                        if (_full.NoneIn(calls: false) is { } none)
                        {
                            return AgentEndings.ContextHandedOff(null, none, _full.Why, run.Mask);
                        }

                        await AskFullAsync().ConfigureAwait(false);
                        continue;
                    }

                    // The answer after the question may still finish what it is in; each after it is for the handoff alone.
                    case ChatStop.Tools when _full.RefusesCalls:
                    {
                        if (_full.NoneIn(calls: true) is { } none)
                        {
                            await AnsweredAsync(turn).ConfigureAwait(false);
                            return AgentEndings.ContextHandedOff(null, none, _full.Why!, run.Mask);
                        }

                        await RefusedAsync(turn).ConfigureAwait(false);
                        continue;
                    }

                    case ChatStop.Done:
                    {
                        await AnsweredAsync(turn).ConfigureAwait(false);
                        var answer = Said(turn);
                        _jsonAlone = false;

                        // The engine's message written while the answer was: the answer is not the step's, and the agent
                        // goes on with what it was told - where the run may take another turn; else the answer stands, and
                        // what waits is handed back as the run ends.
                        if (NoTurnLeft() is null && Told() is [_, ..] told)
                        {
                            Store(Kept(turn));
                            await TellAsync(told).ConfigureAwait(false);
                            _pending.AddRange(provider.Answers(turn, [], [.. told.Select(message => message.Text)]));
                            _aside.SetAside(() => CheckedAsync(answer), _taking);
                            continue;
                        }

                        Store(Kept(turn));

                        if (await CheckedAsync(answer).ConfigureAwait(false) is { } checkedEnd)
                        {
                            // The answer is the step's, and the run's messages end here, unless one was posted as it was
                            // checked and the run may take another turn: that one is the agent's to go on with, and the
                            // answer is not the step's.
                            if (checkedEnd.Status == AgentRunStatus.Completed && NoTurnLeft() is null && EndedUnlessTold() is [_, ..] late)
                            {
                                await TellAsync(late).ConfigureAwait(false);
                                _pending.AddRange(provider.Answers(turn, [], [.. late.Select(message => message.Text)]));
                                _aside.SetAside(checkedEnd, _taking);
                                continue;
                            }

                            return checkedEnd;
                        }

                        continue;
                    }

                    case ChatStop.Tools:
                    {
                        await AnsweredAsync(turn).ConfigureAwait(false);
                        Forget();
                        _jsonAlone = false;

                        // A pause asked before the calls began cuts them before they run, and outranks the budget. What a
                        // cut comes to - the handoff, the step past its time, its budget spent - the loop's top decides,
                        // in that order.
                        var spent = !PauseAsked() && Spent() is not null;
                        await RunCallsAsync(turn, stop, spent ? BudgetSpent : null).ConfigureAwait(false);
                        _callsAnswered = true;
                        continue;
                    }

                    case ChatStop.Declined:
                    {
                        await AnsweredAsync(turn).ConfigureAwait(false);

                        // A decline moves the run to its next model of this provider and client, the declined turn
                        // thrown away - none of it the agent's - where one is left; where none is, the ending stands.
                        if (PlannedDecline(turn.Category, turn.Credit is { } left ? new Credited(left, sent.Request!) : null, threwAway: true, () => TurnEnding(turn)) is { } declined)
                        {
                            await Emit(new TurnRestarted("the model declined the request: the turn is thrown away, and none of it is the agent's")).ConfigureAwait(false);
                            _toTake = declined;
                            continue;
                        }

                        return TurnEnding(turn);
                    }

                    default:
                        await AnsweredAsync(turn).ConfigureAwait(false);
                        return TurnEnding(turn);
                }
            }
        }

        /// <summary>
        /// The handoff turn: the turn under way abandoned, one more message - the handoff's question - and the agent's
        /// answer, no tool run, within the handoff's bound and its answers, counted against none of the step's turns,
        /// budget or time.
        /// </summary>
        private async Task<AgentRunResult> HandOffAsync(CancellationToken stop)
        {
            // The turn under way is abandoned with its request: what it began with is sent with the question, what the
            // provider paused of it is not.
            await LeaveTurnAsync(Pausing).ConfigureAwait(false);
            _handing = true;
            _jsonAlone = false;
            _paused.Clear();
            Forget();

            var asked = await run.Handoff.WhenAsked.ConfigureAwait(false);
            await Emit(new HandoffAsked(asked.Why, run.Handoff.Bound)).ConfigureAwait(false);

            using var bound = new ClockLimit(run.Handoff.Bound, loop._clock);
            var question = AgentHandoffSignal.Question(asked.Lead, run.Output);
            var answers = 0;

            await SayAsync(question, AgentMessageKind.HandoffQuestion).ConfigureAwait(false);

            while (true)
            {
                if (bound.HasPassed())
                {
                    return await HandedAsync(null, AgentHandoffSignal.BoundPassed).ConfigureAwait(false);
                }

                if (!_inTurn)
                {
                    // A turn that goes on from an answer cut off at its length is that answer's, and no other.
                    if (_nudges == 0)
                    {
                        if (answers >= run.Handoff.MaxAnswers)
                        {
                            return await HandedAsync(null, AgentHandoffSignal.NoneIn(answers)).ConfigureAwait(false);
                        }

                        answers++;
                    }

                    await BeginTurnAsync().ConfigureAwait(false);
                }

                var sent = await AnswerAsync(stop, bound).ConfigureAwait(false);

                if (sent.Left)
                {
                    return await HandedAsync(null, AgentHandoffSignal.BoundPassed).ConfigureAwait(false);
                }

                if (sent.Ending is { } ending)
                {
                    return await HandedAsync(null, AgentHandoffSignal.TurnEnded(ending.Status, ending.Error)).ConfigureAwait(false);
                }

                var turn = sent.Turn!;

                if (await CountedAsync(turn).ConfigureAwait(false) is { } wrong)
                {
                    return await HandedAsync(null, AgentHandoffSignal.TurnEnded(wrong.Status, wrong.Error)).ConfigureAwait(false);
                }

                if (await GoesOnAsync(turn, sent.Held).ConfigureAwait(false) is { } went)
                {
                    if (went.Stuck is { } stuck)
                    {
                        return await HandedAsync(null, AgentHandoffSignal.TurnEnded(stuck.Status, stuck.Why)).ConfigureAwait(false);
                    }

                    continue;
                }

                switch (turn.Stop)
                {
                    case ChatStop.Tools:
                        await RefusedAsync(turn).ConfigureAwait(false);
                        continue;

                    case ChatStop.Done:
                    {
                        await AnsweredAsync(turn).ConfigureAwait(false);
                        Store(Kept(turn));
                        var text = Said(turn);

                        if (AgentHandoffSignal.AnswerOf(run.Output is null ? null : Parsed(text), text) is { } answer)
                        {
                            return await HandedAsync(answer, null).ConfigureAwait(false);
                        }

                        await SayAsync(question, AgentMessageKind.HandoffQuestion).ConfigureAwait(false);
                        continue;
                    }

                    default:
                    {
                        await AnsweredAsync(turn).ConfigureAwait(false);
                        var ended = TurnEnding(turn);

                        return await HandedAsync(null, AgentHandoffSignal.TurnEnded(ended.Status, ended.Error)).ConfigureAwait(false);
                    }
                }
            }
        }

        /// <summary>No tool runs in a handoff turn: each call of <paramref name="turn"/> is refused, as every denial is, for the agent to answer again.</summary>
        private async Task RefusedAsync(ChatTurn turn)
        {
            await AnsweredAsync(turn).ConfigureAwait(false);
            Forget();

            var refused = new List<ChatAnswer>();

            foreach (var call in turn.Calls)
            {
                var answer = await Runtime.RefuseAsync(
                    new AgentToolCallRequest(call.Id, call.Name, call.Input),
                    new AgentPolicyAnswer.Denied(AgentHandoffSignal.TurnRule, AgentPolicySource.Builtin, AgentHandoffSignal.ToolRefusal)).ConfigureAwait(false);
                refused.Add(new ChatAnswer(answer.Id, answer.Ok, answer.Text));
            }

            Store([turn.Message, .. provider.Answers(turn, refused, [])]);
        }

        /// <summary>Asks the agent whose conversation is nearly full for its handoff, with the next request (<see cref="AgentHandoffSignal.FullQuestion"/>).</summary>
        private async Task AskFullAsync()
        {
            await SayAsync(_full.Question, AgentMessageKind.HandoffQuestion).ConfigureAwait(false);
            _full.Taken();
        }

        /// <summary>The run handed off: the agent's answer, or why there is none, said by the event that ends the handoff turn.</summary>
        private async Task<AgentRunResult> HandedAsync(string? answer, string? whyNone)
        {
            await LeaveTurnAsync(whyNone ?? "the agent answered").ConfigureAwait(false);
            var handed = AgentEndings.HandedOff(answer, whyNone, run.Mask);
            await Emit(HandoffAnswered.Of(handed.Handoff!)).ConfigureAwait(false);

            return handed;
        }

        /// <summary>
        /// A turn begins: counted, told, its usage from naught - on the entry the turn before it planned to move to, the move
        /// taken here, where a request follows it, and nowhere else.
        /// </summary>
        private async Task BeginTurnAsync()
        {
            if (_toTake is { } move)
            {
                _toTake = null;
                Take(move);
            }

            _turns++;
            _inTurn = true;
            _turnUsage = AgentUsage.None;
            await Emit(new TurnStarted(_turns)).ConfigureAwait(false);
        }

        /// <summary>
        /// What becomes of a turn the agent goes on from - an answer cut off at its length, a turn cut off while it called a
        /// tool - in every turn alike, the handoff's among them; null for every other turn. A turn the provider paused is
        /// gone on from where it was answered (<see cref="AnswerAsync"/>), and never comes here.
        /// </summary>
        /// <param name="turn">The turn.</param>
        /// <param name="held">Whether its request held the answer to a schema (<see cref="HeldToSchema"/>).</param>
        private async Task<Went?> GoesOnAsync(ChatTurn turn, bool held)
        {
            switch (turn.Stop)
            {
                case ChatStop.CutOff when turn.Calls.Count == 0 && Says(turn) && !held:
                {
                    // Kept, and gone on from as a turn of its own: the answer is every piece of it.
                    await AnsweredAsync(turn).ConfigureAwait(false);
                    Store(Kept(turn));
                    _said.Append(_pausedSaid).Append(turn.Text);
                    _pausedSaid.Clear();

                    if (_nudges >= MostNudges)
                    {
                        return new Went(new Stuck(AgentRunStatus.Truncated, $"the answer was cut off at its length {ReportText.Times(_nudges + 1)} in a row, at {_maxTokens} tokens"));
                    }

                    _nudges++;
                    await SayAsync(ContinueNudge, AgentMessageKind.Continue).ConfigureAwait(false);
                    return Went.On;
                }

                case ChatStop.CutOff:
                {
                    // Never run, never stored: a call no answer follows is a history the provider refuses; an answer cut
                    // off before it wrote anything - its room spent on thinking - has nothing to go on from; and one its
                    // request held to a schema cannot be gone on from, for the answer to a nudge is held to it too, a whole
                    // object of its own, which joined to the first is no JSON.
                    var where = turn.Calls.Count > 0 ? "while it called a tool" : Says(turn) ? WhileHeld : "before it wrote anything";

                    if (Regrown() is not { } larger)
                    {
                        var why = $"the answer was cut off at {_maxTokens} tokens {where}, the most a reply of '{Now.Terms!.Model.Code}' holds";
                        await Emit(new TurnRestarted(why)).ConfigureAwait(false);
                        await FinishTurnAsync(turn).ConfigureAwait(false);

                        return new Went(new Stuck(AgentRunStatus.Truncated, why));
                    }

                    await Emit(new TurnRestarted($"the answer was cut off at {_maxTokens} tokens {where}; asked again with room for {larger}")).ConfigureAwait(false);
                    _maxTokens = larger;
                    return Went.On;
                }

                default:
                    return null;
            }
        }

        /// <summary>
        /// Sends the conversation (<see cref="SendAsync"/>) and goes on as the same turn for as long as the provider pauses
        /// it - a cause that passes (<see cref="Retrying"/>), never counted: each paused answer counted, kept with what goes
        /// on from it, told as <see cref="PausedTurn"/> with how long the turn has waited, and sent again with nothing
        /// added, the model going on where it paused. Only the step's own bounds end it: the pause or the person's cut, the
        /// step's time and the handoff's bound, which the next request meets, and the budget the paused answers spent,
        /// which the loop's top says.
        /// </summary>
        /// <param name="stop">The hard stop, which abandons the request and ends the run.</param>
        /// <param name="bound">The handoff's bound, in the handoff turn; none otherwise.</param>
        private async Task<Sent> AnswerAsync(CancellationToken stop, ClockLimit? bound)
        {
            List<string> told = [];
            var watch = new RetryWatch(PausedTurn, waited => told.Add(waited.Line()), FirstWait, Bound: null, loop._clock);

            var answered = await Retrying.RunAsync<Sent>(
                async (_, _) =>
                {
                    // Each pause is told before the request that goes on from it.
                    foreach (var line in told)
                    {
                        await Emit(new Notice(line)).ConfigureAwait(false);
                    }

                    told.Clear();

                    var sent = await SendAsync(stop, bound).ConfigureAwait(false);

                    if (sent.Turn is not { Stop: ChatStop.Paused } paused)
                    {
                        return new RetryTry<Sent>.Done(sent);
                    }

                    if (await CountedAsync(paused).ConfigureAwait(false) is { } uncounted)
                    {
                        return new RetryTry<Sent>.Done(new Sent(Ending: uncounted));
                    }

                    // Stored with what goes on from it: a paused message is no point where the history is whole.
                    await SaidAsync(paused).ConfigureAwait(false);
                    _paused.Add(paused.Message);
                    _pausedSaid.Append(paused.Text);

                    // A bound the paused answer met is the loop's top's to say, as every other: the request is left.
                    return !_handing && Bounded() is not null
                        ? new RetryTry<Sent>.Done(new Sent(Left: true))
                        : new RetryTry<Sent>.Passing(PausedAgain, TimeSpan.Zero);
                },
                watch,
                stop).ConfigureAwait(false);

            // No try fails and no bound is given: a run of tries ends with an answer, or by the hard stop, which ends the run.
            stop.ThrowIfCancellationRequested();

            return answered.Value!;
        }

        /// <summary>
        /// Sends the conversation and reads what it answers, asking again as each failure allows: the turn, or how the run
        /// ends, or that the run left the request - the pause, the person's cut or the step's time, outside the handoff turn, or
        /// the handoff's bound abandoned it, or what failed requests used spent the step's budget - which the loop's top ends
        /// the run on. A schema the provider
        /// refuses is said in words from then on, and the request sent again without it, no try of the service's.
        /// </summary>
        /// <param name="stop">The hard stop, which abandons the request and ends the run.</param>
        /// <param name="bound">The handoff's bound, in the handoff turn; none otherwise.</param>
        private async Task<Sent> SendAsync(CancellationToken stop, ClockLimit? bound)
        {
            // What the request is held to: the handoff's bound in the handoff turn, the step's time otherwise.
            var limit = _handing ? bound! : _deadline!;

            for (var tried = 1; ;)
            {
                if (!_handing && (PauseAsked() || CutAsked()))
                {
                    return new Sent(Left: true);
                }

                // A model the run moved to, or one another run of the client's found meanwhile, that refused the envelope
                // as a schema is sent it no more: said in words before the request.
                await RefusedEarlierAsync().ConfigureAwait(false);

                _carried = _taking.Count;
                run.Fill?.AnswerRoom = _maxTokens;
                var request = new ChatRequest(Now.Model, Now.Effort, Conversation.SystemPrompt, Conversation.Tools, Messages(), _maxTokens, Now.Key, _schemaRefused ? null : _gate?.Envelope, Credit: _goesOn, ContextTokens: Now.Terms!.Model.ContextTokens, JsonAlone: _jsonAlone, FirstEffort: _firstEffort);
                _credit = Redeemable(_credit);
                request = request with { CreditToken = _credit?.Credit };

                // The handoff turn is held to its bound, not to the step's time: it counts against none of the step's
                // turns, budget or time.
                using var left = _handing
                    ? CancellationTokenSource.CreateLinkedTokenSource(stop, limit.Token)
                    : CancellationTokenSource.CreateLinkedTokenSource(stop, limit.Token, _pause.Token, _cut.Token);
                using var stall = new CancellationTokenSource(Timeout.InfiniteTimeSpan, loop._clock);
                using var asking = CancellationTokenSource.CreateLinkedTokenSource(left.Token, stall.Token);
                var parts = 0;
                AgentUsage? soFar = null;
                string? wrote = null;
                ChatTurn? answered = null;
                ChatFailure? failed = null;
                AgentRunResult? other = null;

                // The lane of the provider and the key the request is signed with, entered for this request alone.
                var lane = Lane;
                ClientGate.ClientSlot? slot = null;

                try
                {
                    (slot, failed) = await LaneTurnAsync(
                        lane,
                        Codebase.EstimatedTokens.Of(request.System) + Codebase.EstimatedTokens.Of(request.Tools) + request.Messages.Sum(message => (long)Codebase.EstimatedTokens.Of(message)),
                        "the request",
                        tried,
                        terms.MaxRetries,
                        left.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!stop.IsCancellationRequested && left.IsCancellationRequested)
                {
                    return await LeftAsync(0, null, sent: false).ConfigureAwait(false);
                }

                using var held = slot;

                if (failed is null)
                {
                    await SayMoveAsync(request).ConfigureAwait(false);

                    try
                    {
                        var enumerator = provider.SendAsync(request, asking.Token).GetAsyncEnumerator(asking.Token);

                        await using (enumerator.ConfigureAwait(false))
                        {
                            while (answered is null && failed is null && other is null)
                            {
                                if (run.Limits.StallSeconds is > 0 and var seconds)
                                {
                                    stall.CancelAfter(TimeSpan.FromSeconds(seconds));
                                }

                                if (!await enumerator.MoveNextAsync().ConfigureAwait(false))
                                {
                                    failed = new ChatFailure(ChatFailureKind.Transient, "the answer ended before its turn did");
                                    break;
                                }

                                // What the answer wrote counts: a turn that failed after it wrote anything is thrown away.
                                switch (enumerator.Current)
                                {
                                    case ChatPart.Heard:
                                        break;
                                    case ChatPart.Used said:
                                        soFar = said.SoFar;
                                        break;
                                    case ChatPart.Began began:
                                        wrote = began.Model;
                                        other = AgentModelIds.Same(Now.Model, began.Model) ? null : WrongModel(began.Model);

                                        if (other is null)
                                        {
                                            await BegunAsync().ConfigureAwait(false);
                                        }

                                        break;
                                    case ChatPart.Notice notice:
                                        await Emit(new Notice(Masked(notice.Message))).ConfigureAwait(false);
                                        break;
                                    case ChatPart.Answered done:
                                        answered = done.Turn;
                                        break;
                                    case ChatPart.Failed ended:
                                        failed = ended.Failure;
                                        break;
                                    case ChatPart.Text text:
                                        parts++;
                                        await Emit(new TextDelta(Masked(text.Fragment))).ConfigureAwait(false);
                                        break;
                                    case ChatPart.Thinking thinking:
                                        parts++;
                                        await Emit(new ThinkingDelta(Masked(thinking.Fragment))).ConfigureAwait(false);
                                        break;
                                    case ChatPart.CallBegan call:
                                        parts++;
                                        await Emit(new ToolCallStarted(call.Id, call.Name, AgentToolRunner.Harness)).ConfigureAwait(false);
                                        break;
                                    case ChatPart.CallInput input:
                                        parts++;
                                        await Emit(new ToolCallInputDelta(input.Id, Masked(input.Fragment))).ConfigureAwait(false);
                                        break;
                                    case var unknown:
                                        throw new InvalidOperationException($"'{unknown?.GetType().Name ?? "null"}' is no part a provider streams.");
                                }
                            }
                        }
                    }
                    catch (OperationCanceledException) when (!stop.IsCancellationRequested && left.IsCancellationRequested)
                    {
                        return await LeftAsync(parts, soFar, sent: true).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!stop.IsCancellationRequested && stall.IsCancellationRequested)
                    {
                        failed = new ChatFailure(ChatFailureKind.Transient, $"nothing of the answer came for {run.Limits.StallSeconds} s");
                    }
                }

                // The request is done with its lane before any wait of the loop's: what it answered charged to the output
                // bucket, and a 429 it met holding the waiters it covers until the provider said it lifts - a rate limit
                // the lane's requests of this model, an account at its limit every request of the lane.
                if ((answered?.Usage ?? soFar) is { } charged)
                {
                    slot?.Answered(charged.OutputTokens);
                }

                held?.Dispose();

                if (failed is not null)
                {
                    lane?.Met(failed, Now.Model);
                }

                if (other is not null)
                {
                    // What it read is billed all the same: counted to the model that wrote, as a turn of another model is.
                    if (soFar is { } read)
                    {
                        await TalliedAsync(wrote!, read).ConfigureAwait(false);
                    }

                    return new Sent(Ending: other);
                }

                if (answered is not null)
                {
                    await BegunAsync().ConfigureAwait(false);
                    return new Sent(Turn: answered, Held: HeldToSchema(request), Request: request);
                }

                var failure = failed!;

                if (parts > 0)
                {
                    // A failure part way throws the partial turn away; the same history is asked again.
                    await Emit(new TurnRestarted($"the answer failed part way: {Masked(failure.Message)}")).ConfigureAwait(false);
                }

                // A credit the provider refused is answered by the same request sent again without it, no try of the
                // service's; one it cannot read for now is waited out as any failure of the service's is, and once the tries
                // for it are spent the request goes on without it, with tries of its own: nothing but the credit failed.
                var unread = failure.CreditUnread && Failure(failure, tried, silent: false) is not null;

                if (request.CreditToken is not null && (failure.Kind == ChatFailureKind.CreditRefused || unread))
                {
                    if (soFar is { } read)
                    {
                        await CountedAsync(read).ConfigureAwait(false);
                    }

                    await Emit(new Notice($"The provider {(unread ? "could not read" : "refused")} the credit token the declined request left ({Masked(failure.Message)}); the same request is sent again without it.")).ConfigureAwait(false);
                    _credit = null;
                    tried = unread ? 1 : tried;
                    continue;
                }

                // What a request that failed said it used is counted as an answer's is: its input was read, and billed.
                var uncounted = soFar is { } used ? await CountedAsync(used).ConfigureAwait(false) : null;

                // The engine's fallback, inside the one conversation: a refused key, an
                // account at its limit and a declined request move the run to its next entry of this provider and
                // client - the same request sent again, with the model or the key changed - where one is left. The
                // rest of the step's order is the runner's, and the ending stands for it to read. The move is planned
                // here and taken only where a request will follow it: none is, once the budget is spent.
                var move = PlannedFor(failure, tried, parts > 0);

                if (failure.Kind == ChatFailureKind.Unserved && _brought is { } unserved)
                {
                    _stands = unserved.From;
                    await Emit(FallbackPassedOver.Of(Entries()[_at], Masked(failure.Message), unserved: true)).ConfigureAwait(false);
                }

                // An entry whose lane holds it past the longest wait was never asked: it is passed over, and no move to it said.
                if (_unsaid is { } unsaid)
                {
                    unsaid.Started = null;
                    unsaid.Passed.Add(FallbackPassedOver.Of(Entries()[_at], Masked(failure.Message)));

                    if (move is null)
                    {
                        await PassedOverAsync(unsaid).ConfigureAwait(false);
                        _unsaid = null;

                        return new Sent(Ending: _brought!.Ending());
                    }
                }

                // A schema the provider refused, or the model's answer never matched, is said in words from now on, and the
                // request sent again without it: no try of the service's. A request that sent no schema has none to drop,
                // and its failure ends the run.
                var inWords = move is null && failure.Kind is ChatFailureKind.SchemaRefused or ChatFailureKind.SchemaUnmet && request.Schema is not null;

                // The failure's own end outranks a cost that cannot be counted.
                if (move is null && !inWords && Failure(failure, tried, stall.IsCancellationRequested) is { } ending)
                {
                    return new Sent(Ending: ending);
                }

                if (uncounted is not null)
                {
                    return new Sent(Ending: uncounted);
                }

                // No request is sent again once the budget is spent - by what the failed ones used - but the handoff turn's:
                // the loop's top says how the run ends, the pause before the time and the time before the budget. The
                // entry the failure moves to is the one a handoff turn asked meanwhile goes with: the move is taken and said
                // as that turn begins, for no request is sent here.
                if (!_handing && Spent() is not null)
                {
                    _toTake = move;
                    return new Sent(Left: true);
                }

                if (move is { } take)
                {
                    // The entry moved to is asked with tries of its own: the ones spent were the entry it left's.
                    Take(take);
                    tried = 1;
                    continue;
                }

                if (inWords)
                {
                    await InWordsAsync(failure, request).ConfigureAwait(false);
                    continue;
                }

                // The service's own wait where it names one; else the doubled wait, held to the longest - a named wait past
                // it is the account's limit or the service failed, said above.
                var delay = failure.RetryAfter ?? Waits.Shorter(Backoff(tried, loop._jitter()), terms.LongestWait);
                _retries++;
                await Emit(new WaitingToRetry(Masked(failure.Message), tried, terms.MaxRetries, delay, loop._clock.GetUtcNow() + delay)).ConfigureAwait(false);

                try
                {
                    await loop._wait(delay, left.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!stop.IsCancellationRequested && left.IsCancellationRequested)
                {
                    return await LeftAsync(0, null, sent: false).ConfigureAwait(false);
                }

                // A wait that outlasted the time - its timer's callback late - sends nothing more.
                if (limit.HasPassed())
                {
                    return await LeftAsync(0, null, sent: false).ConfigureAwait(false);
                }

                tried++;
            }
        }

        /// <summary>
        /// The request abandoned by the run itself - its pause, the person's cut, its time, the handoff's bound - what it
        /// used counted as far as the provider said it and what it wrote thrown away, so the conversation stays whole up to
        /// its last whole turn. A request sent whose provider said nothing of what it used leaves the run's cost unknown,
        /// never nothing: what it read and wrote before it was left is billed all the same. The pause outranks the cut, and
        /// the cut the time: the engine asked for the handoff, the person for the cut.
        /// </summary>
        /// <param name="parts">How many parts of the answer had come.</param>
        /// <param name="soFar">What the provider said the request used, as far as it said it; null where it said nothing.</param>
        /// <param name="sent">Whether the request was sent: left at the gate or in a wait, it was not.</param>
        private async Task<Sent> LeftAsync(int parts, AgentUsage? soFar, bool sent)
        {
            // Left is left: a cost that cannot be counted is said where the run ends, never in place of how.
            if (soFar is { } used)
            {
                await CountedAsync(used).ConfigureAwait(false);
            }
            else if (sent)
            {
                var unsaid = $"a request to '{Now.Model}' on {Now.Key!.Name} was left before its provider said what it used";
                await TalliedAsync(Now.Model, AgentUsage.None, new AgentCost(MissingPrice: unsaid), unsaid).ConfigureAwait(false);
                _unknown ??= unsaid;
            }

            var cut = !PauseAsked() && CutAsked();
            var timedOut = !PauseAsked() && !cut && _deadline!.HasPassed();

            if (parts > 0)
            {
                await Emit(new TurnRestarted(_handing ? AgentHandoffSignal.BoundPassed : cut ? AgentTurnInterrupt.Cut : timedOut ? PastItsTime : Pausing)).ConfigureAwait(false);
            }

            // The loop's top says how the run ends - the time past among the ways, in the order it asks them.
            return new Sent(Left: true);
        }

        /// <summary>
        /// The run's later entries of this provider and client, joined to the serving model's keys as the loop's order -
        /// each model's keys before the next model, an entry the machine cannot use held with its reason, said and
        /// passed over when its turn comes - up to the first entry of another provider or client: that one, and every
        /// entry after it, is the runner's, for the step's order is walked in its order and never past an entry between.
        /// </summary>
        private void JoinLaterEntries()
        {
            foreach (var entry in run.Fallback)
            {
                if (!string.Equals(entry.Provider, terms.Provider.Name, StringComparison.Ordinal)
                    || !string.Equals(entry.Client, terms.Client, StringComparison.Ordinal))
                {
                    break;
                }

                // The serving model's keys are the order already, every key of the credential: an entry of the same
                // model and key is that entry, not another one.
                if (_order.Any(held => held.Usable && string.Equals(held.Model, entry.Model, StringComparison.Ordinal) && string.Equals(held.Key?.Name, entry.Key, StringComparison.Ordinal)))
                {
                    continue;
                }

                if (!entry.Usable || entry.Entries is null)
                {
                    _order.Add(new Serving(entry.Model, entry.Effort, null, null, entry.Usable ? $"the run was given no entries of '{entry.Model}'" : entry.WhyNot ?? "it cannot be used on this machine") { KeyName = entry.Key });
                    continue;
                }

                // The key's value is the entry's own credential's, else the run's.
                var held = entry.Key is not { Length: > 0 } name ? null : (entry.Credential?.Keys ?? []).Concat(run.Credential?.Keys ?? []).FirstOrDefault(key => string.Equals(key.Name, name, StringComparison.Ordinal));

                _order.Add(held is null
                    ? new Serving(entry.Model, entry.Effort, null, null, $"its key {entry.Key} is held by neither its own credential nor the run's") { KeyName = entry.Key }
                    : new Serving(entry.Model, entry.Effort, held, ToolLoopTerms.Of(terms.Client, entry.Entries), null));
            }
        }

        /// <summary>The loop's order as the shared rules of the fallback read one: each entry of this provider and client, usable or with why not - read once, for the order never changes from there.</summary>
        private IReadOnlyList<AgentRunEntry> Entries()
            => _entries ??= [.. _order.Select(entry => new AgentRunEntry(entry.Model, terms.Provider.Name, terms.Client, entry.KeyName, entry.Effort, entry.Usable, entry.Unusable))];

        /// <summary>A move of the engine's fallback the loop has planned and not yet taken: where it goes, why, and what it throws away.</summary>
        /// <param name="At">The place in the order it goes to.</param>
        /// <param name="From">The entry it goes from: the one whose ending caused it.</param>
        /// <param name="Why">Why, as the record says it.</param>
        /// <param name="ThrewAway">Whether a part of an answer was thrown away.</param>
        /// <param name="Credit">The credit a declined request left, with that request, where it left one.</param>
        /// <param name="PassedOver">Each entry passed over to reach it, with why.</param>
        /// <param name="Ending">How the run ends where no entry moved to could serve it: the ending it moved on from, written where it stands.</param>
        private sealed record Planned(int At, Serving From, string Why, bool ThrewAway, Credited? Credit, IReadOnlyList<(AgentRunEntry Entry, string Why)> PassedOver, Func<AgentRunResult> Ending);

        /// <summary>
        /// Whether a rate limit is the account at its - past the client's tries, or naming a wait past its longest - and
        /// not a wait the client still has in it, which stays a wait.
        /// </summary>
        private bool AtItsLimit(ChatFailure failure, int tried)
            => tried > terms.MaxRetries || (failure.RetryAfter is { } named && named > terms.LongestWait);

        /// <summary>
        /// The engine's fallback planned for a request that failed: a key the provider refused, an account at its limit
        /// and a declined request each move the run to its next entry of this provider and client. What the failure made
        /// true - a key refused, a limit met - is remembered here; the move itself is only planned, and taken where a
        /// request will follow it. An entry the run moved to that the provider does not serve is passed over, as the runner
        /// passes over one it moved to that cannot be started: the move that brought the run there goes on to the entry
        /// after it. Null where no entry is left.
        /// </summary>
        /// <param name="failure">The failure.</param>
        /// <param name="tried">Which try after the failure this is, from one.</param>
        /// <param name="threwAway">Whether the failure threw away part of an answer.</param>
        private Planned? PlannedFor(ChatFailure failure, int tried, bool threwAway)
        {
            switch (failure.Kind)
            {
                case ChatFailureKind.KeyRefused:
                {
                    // Said, passed over for the rest of the run - never asked again, of this model or another - and the
                    // next entry taken.
                    var refused = Now.Key!.Name;
                    _keysRefused.Add(refused);
                    run.KeyRefused?.Invoke(refused);

                    return Plan(Masked($"key refused: the provider refused {refused}: {failure.Message}"), decline: false, credit: null, threwAway, () => Failure(failure, tried, silent: false)!);
                }

                case ChatFailureKind.RateLimited when AtItsLimit(failure, tried):
                {
                    // The model's limit on the key: the same model's next key is tried first, and every entry the limit
                    // covers - that model on that key - is passed over until it lifts.
                    var limit = new AgentAccountLimit(false, failure.RetryAfter is { } after ? loop._clock.GetUtcNow() + after : failure.Lifts, Now.Key!.Name, Now.Model);
                    _limits.Add((limit, terms.Client));

                    if (_unsaid is not null)
                    {
                        return PlannedOnward(_brought!);
                    }

                    var ending = Failure(failure, tried, silent: false)!;

                    return Plan(LimitSaid(limit, failure), decline: false, credit: null, threwAway, () => ending);
                }

                case ChatFailureKind.AccountLimit:
                {
                    // The key's whole - its balance, its plan: every entry on that key is passed over, and the same
                    // model on another key is tried.
                    var limit = new AgentAccountLimit(failure.BalanceSpent, failure.Lifts, Now.Key!.Name);
                    _limits.Add((limit, terms.Client));

                    if (_unsaid is not null)
                    {
                        return PlannedOnward(_brought!);
                    }

                    var ending = Failure(failure, tried, silent: false)!;

                    return Plan(LimitSaid(limit, failure), decline: false, credit: null, threwAway, () => ending);
                }

                case ChatFailureKind.Declined:
                {
                    return PlannedDecline(failure.Category, credit: null, threwAway, () => Failure(failure, tried, silent: false)!);
                }

                case ChatFailureKind.Unserved when _brought is { } brought:
                {
                    return PlannedOnward(brought);
                }

                default:
                    return null;
            }
        }

        /// <summary>
        /// The move that brought the run to an entry that takes no request of its - its provider does not serve it, or its lane
        /// holds it past the longest wait - gone on to the entry after it, made from where that move was. Null where none is
        /// left.
        /// </summary>
        /// <param name="brought">The move that brought the run to the entry passed over.</param>
        private Planned? PlannedOnward(Planned brought)
            => Plan(brought.Why, decline: false, _credit, brought.ThrewAway, brought.Ending) is { } onward ? onward with { From = brought.From } : null;

        /// <summary>
        /// The engine's fallback planned for a declined request: the next model of this provider and client takes over,
        /// past the model's other keys, which would be asked the same and answer the same. Null where none is left.
        /// </summary>
        /// <param name="category">What the declined request was of, where the provider names it.</param>
        /// <param name="credit">The credit the declined request left, where it left one.</param>
        /// <param name="threwAway">Whether a part of an answer was thrown away with the turn.</param>
        /// <param name="ending">How the decline ends the run where no entry moved to can serve it.</param>
        private Planned? PlannedDecline(string? category, Credited? credit, bool threwAway, Func<AgentRunResult> ending)
        {
            // A decline the provider marks as being about what the prompt asks is no other model's to answer
            // differently: the step ends Refused with the category said.
            if (string.Equals(category, AgentFallback.ReasoningExtraction, StringComparison.Ordinal))
            {
                return null;
            }

            return Plan(Masked($"declined ({category ?? "the request"})"), decline: true, credit, threwAway, ending);
        }

        /// <summary>What a limit the run moved on was said to be, with when it lifts where the provider said.</summary>
        private string LimitSaid(AgentAccountLimit limit, ChatFailure failure)
            => Masked($"limit{(limit.Lifts is { } lifts ? $", until {lifts:u}" : string.Empty)}: {failure.Message}");

        /// <summary>
        /// The move planned for <paramref name="why"/>: the next entry of this provider and client by the fallback's one
        /// rule (<see cref="AgentFallback.Next"/>), with the entries passed over to reach it - the model's other keys on a
        /// decline, an entry the machine cannot use, a key the run has seen refused, and one a remembered limit covers
        /// until it lifts. Null where none is left.
        /// </summary>
        /// <param name="why">Why the run moves, as the record says it.</param>
        /// <param name="decline">Whether the cause is a decline, which passes the model's other keys.</param>
        /// <param name="credit">The credit a declined request left, where it left one.</param>
        /// <param name="threwAway">Whether a part of an answer was thrown away with the turn.</param>
        /// <param name="ending">How the cause ends the run where no entry moved to can serve it.</param>
        private Planned? Plan(string why, bool decline, Credited? credit, bool threwAway, Func<AgentRunResult> ending)
            => AgentFallback.Next(Entries(), _at, decline ? (Now.Model, AgentFallback.Decline) : null, _keysRefused, _limits, loop._clock.GetUtcNow()) is { At: { } at } next
                ? new Planned(at, Now, why, threwAway, credit, next.PassedOver, ending)
                : null;

        /// <summary>
        /// Takes <paramref name="move"/>: the entries passed over and the move itself kept to be said once the entry's lane lets
        /// its request in (<see cref="SayMoveAsync"/>), what the provider
        /// paused of the answer thrown away - the pieces cut off at their length, which the conversation holds, stand - the
        /// room a reply holds the new model's, and a level the step gives this model that differs told in the conversation,
        /// with no credit token, for the request that follows is not the same request.
        /// </summary>
        /// <param name="move">The move planned.</param>
        private void Take(Planned move)
        {
            _unsaid ??= new Unsaid();
            _unsaid.Passed.AddRange(move.PassedOver.Select(over => FallbackPassedOver.Of(over.Entry, over.Why)));

            var from = Now;
            var to = _order[move.At];
            _at = move.At;

            // What the provider paused of the turn is thrown away: the entry that takes over is sent none,
            // and the move onward from one not served says so too.
            var anew = LeavePaused();
            _brought = move = move with { ThrewAway = move.ThrewAway || anew };
            _maxTokens = FirstMaxTokens(to.Terms!.Model.MaxOutputTokens);

            var changed = !string.Equals(from.Effort, to.Effort, StringComparison.Ordinal);

            // The credit goes with the declined request on the next model, and only where the request is that one: a level the
            // step gives the model makes it another, as whatever else changed does (Redeemable). The request says it is asked.
            _credit = changed ? null : Redeemable(move.Credit);

            _unsaid.Started = new FallbackStarted(
                move.From.Model,
                terms.Provider.Name,
                terms.Client,
                to.Model,
                terms.Provider.Name,
                terms.Client,
                move.Why,
                AgentFallback.SentAgain,
                _turns,
                move.ThrewAway,
                CreditAsked: false,
                move.From.Key?.Name,
                to.Key?.Name,
                move.From.Effort,
                to.Effort);

            if (!changed)
            {
                return;
            }

            if (to.Effort is { } level && provider.EffortMessage(level) is { } message)
            {
                // The level the conversation began at is what a provider that caches it is sent top-level still; the
                // change is told in the conversation, where the provider takes a message of its own for it.
                _firstEffort ??= from.Effort ?? string.Empty;

                _unsaid.Told.Add(new MessageSent(Masked(EffortTold(level)), AgentMessageKind.Effort));
                _pending.Add(message);
                return;
            }

            // No message of the conversation tells the change - the provider is told the level with each request, or the
            // entry goes on at its model's own default, which no message names - so the requests carry the new level
            // themselves, none for the default: a provider that caches the conversation has it sent top-level from now
            // on, its cache spent once, for a level kept there would be the last model's. Where the conversation already
            // holds a level told in it, the requests still say that it may.
            if (_firstEffort is not null)
            {
                _firstEffort = to.Effort ?? string.Empty;
            }

            _unsaid.Told.Add(new Notice(EffortSent(to.Effort)));
        }

        /// <summary>
        /// Says the move the run took, where one is unsaid: <paramref name="request"/> is about to be sent to its entry, whose
        /// lane let it in. The run stands on that entry from here.
        /// </summary>
        /// <param name="request">The request, whose credit is the move's to say.</param>
        private async Task SayMoveAsync(ChatRequest request)
        {
            if (_unsaid is not { } unsaid)
            {
                return;
            }

            _unsaid = null;
            _stands = Now;
            await PassedOverAsync(unsaid).ConfigureAwait(false);
            await Emit(unsaid.Started! with { CreditAsked = request.CreditToken is not null }).ConfigureAwait(false);

            foreach (var told in unsaid.Told)
            {
                await Emit(told).ConfigureAwait(false);
            }
        }

        /// <summary>Says each entry <paramref name="unsaid"/> passed over.</summary>
        private async Task PassedOverAsync(Unsaid unsaid)
        {
            foreach (var passed in unsaid.Passed)
            {
                await Emit(passed).ConfigureAwait(false);
            }
        }

        /// <summary>Says what the conversation is told: at once, or with the move not yet said, whose request is the first to carry it.</summary>
        private async ValueTask EmitTold(AgentEvent told)
        {
            if (_unsaid is { } unsaid)
            {
                unsaid.Told.Add(told);
                return;
            }

            await Emit(told).ConfigureAwait(false);
        }

        /// <summary>What a move to a level the provider is told in the conversation says, as the message that tells it.</summary>
        /// <param name="level">The level.</param>
        internal static string EffortTold(string level) => $"The step goes on at effort '{level}'.";

        /// <summary>What a move to a level no message of the conversation tells says: the level each request carries from now on, or none.</summary>
        /// <param name="level">The level; null for the model's own default.</param>
        internal static string EffortSent(string? level)
            => level is null
                ? "The step goes on at its model's own default effort: its requests name no level from now on."
                : $"The step goes on at effort '{level}': its requests name that level from now on.";

        /// <summary>
        /// The step's envelope failed as a schema on <paramref name="request"/>: the run is said in words from now on
        /// (<see cref="SaidInWordsAsync"/>). A refusal of the provider's is remembered for the client's life by the
        /// provider's API address, the request's model and the envelope exactly as it carried it, what the provider said
        /// kept masked; an answer of the model's that matched nothing of it is remembered for no other run.
        /// </summary>
        private async Task InWordsAsync(ChatFailure failure, ChatRequest request)
        {
            var why = Masked(failure.Message);

            if (failure.Kind == ChatFailureKind.SchemaUnmet)
            {
                await SaidInWordsAsync(SchemaUnmetSaid(why), request.Schema!).ConfigureAwait(false);
                return;
            }

            loop._refusedFormats.TryAdd(new RefusedFormat(terms.Provider.Api, request.Model, request.Schema!), why);

            await SaidInWordsAsync(SchemaSaidInWords(why), request.Schema!).ConfigureAwait(false);
        }

        /// <summary>The messages the run's next request sends: the conversation's, what waits to be stored with its answer, and what the provider paused of it.</summary>
        private IReadOnlyList<string> Messages() => [.. Conversation.Messages(), .. _pending, .. _paused];

        /// <summary>
        /// The envelope the run's next request is to hold its answer to; null where it names none, says it in words, or is about
        /// to (<see cref="RefusedEarlierAsync"/>).
        /// </summary>
        private string? EnvelopeSent() => _schemaRefused || RefusedEarlier() is not null ? null : _gate?.Envelope;

        /// <summary>
        /// <paramref name="credit"/> where the run's next request is the declined one it was given for - its system prompt,
        /// tools, messages, format and the level the conversation is sent at the same, as the provider that gave it asks -
        /// null where it is any other: the credit goes with no other request, and one changed since is never what it was
        /// given for again.
        /// </summary>
        /// <param name="credit">The credit, with the request it was given for; null where none was left.</param>
        private Credited? Redeemable(Credited? credit)
            => credit is { Declined: var declined }
                && declined.System == Conversation.SystemPrompt
                && declined.Tools == Conversation.Tools
                && declined.Schema == EnvelopeSent()
                && declined.FirstEffort == _firstEffort
                && declined.Messages.SequenceEqual(Messages(), StringComparer.Ordinal)
                    ? credit
                    : null;

        /// <summary>
        /// What the provider said as it refused the step's envelope as a schema on the model the run asks now, earlier in the
        /// client's life; null where it did not, where the provider's wire holds none, and where the run sends none.
        /// </summary>
        private string? RefusedEarlier()
            => !_schemaRefused && provider.SendsSchema && _gate is { } gate
                ? loop._refusedFormats.GetValueOrDefault(new RefusedFormat(terms.Provider.Api, Now.Model, gate.Envelope))
                : null;

        /// <summary>
        /// Where the provider, whose wire holds an answer to a schema, refused the step's envelope as one on the model the
        /// run asks now earlier in the client's life - this run's or another's - and the run still sends it: the run said in
        /// words from now on (<see cref="SaidInWordsAsync"/>), told why, before its next request is sent.
        /// </summary>
        private async Task RefusedEarlierAsync()
        {
            if (RefusedEarlier() is { } why)
            {
                await SaidInWordsAsync(SchemaRefusedEarlier(Masked(why)), _gate!.Envelope).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// The run's requests send the step's envelope as no schema from now on, and it is said in words in a message of the
        /// conversation - stored with it as every message the engine sends is, so what was sent stays the history and a
        /// step that goes on in it sends it again - which <paramref name="notice"/> tells first. What the provider paused of
        /// the turn was written to the schema, and is thrown away: the answer in words is a whole one, and nothing is ever
        /// said ahead of a stored thinking that was made without it.
        /// </summary>
        private async Task SaidInWordsAsync(string notice, string schema)
        {
            _schemaRefused = true;
            LeavePaused();
            await EmitTold(new Notice(notice)).ConfigureAwait(false);
            await SayAsync(AgentEnvelope.InWords(schema), AgentMessageKind.EnvelopeInWords).ConfigureAwait(false);
        }

        /// <summary>
        /// Whether <paramref name="request"/> held the answer to a schema: the schema it sent, on a provider whose wire holds
        /// every answer to one; the ask for JSON alone, on one whose wire does not.
        /// </summary>
        private bool HeldToSchema(ChatRequest request) => provider.SendsSchema ? request.Schema is not null : request.JsonAlone;

        /// <summary>
        /// How a request's failure ends the run, where it does: one asked again within the client's tries and its longest
        /// wait ends nothing; a rate limit past the tries, or naming a wait past the longest, is the account at its limit -
        /// the model's on the key - and a limit at once is the key's; a service still failing past the tries, or naming
        /// such a wait, ends the run - <see cref="AgentRunStatus.Stalled"/> where it went silent; a model the provider will
        /// not serve the account means a run with no answer yet never began - met on an entry the run moved to, the ending it
        /// moved on from stands; and every other failure ends it at once, a schema refused on a request that sent none among
        /// them.
        /// </summary>
        private AgentRunResult? Failure(ChatFailure failure, int tried, bool silent)
        {
            var said = failure.Message;
            var past = tried > terms.MaxRetries;
            var tooLong = failure.RetryAfter is { } named && named > terms.LongestWait ? $"asked for a wait of {named}, past the longest of {terms.LongestWait}" : null;

            return failure.Kind switch
            {
                ChatFailureKind.RateLimited when past || tooLong is not null => AgentEndings.AtLimit(
                    "the provider",
                    new AgentAccountLimit(BalanceSpent: false, failure.RetryAfter is { } after ? loop._clock.GetUtcNow() + after : failure.Lifts, Now.Key!.Name, Now.Model),
                    past ? $"still limited after {terms.MaxRetries} tries: {said}" : $"it {tooLong}: {said}",
                    run.Mask),
                ChatFailureKind.Transient when past && silent => Ended(AgentRunStatus.Stalled, $"the provider's answer went silent past its {terms.MaxRetries} tries: {said}") with { ServiceFailed = true },
                ChatFailureKind.Transient when past => Ended(AgentRunStatus.Failed, $"the provider's service failed past its {terms.MaxRetries} tries: {said}") with { ServiceFailed = true },
                ChatFailureKind.Transient when tooLong is not null => Ended(AgentRunStatus.Failed, $"the provider {tooLong}: {said}") with { ServiceFailed = true },
                ChatFailureKind.Transient or ChatFailureKind.RateLimited => null,
                ChatFailureKind.AccountLimit => AgentEndings.AtLimit("the provider", new AgentAccountLimit(failure.BalanceSpent, failure.Lifts, Now.Key!.Name), said, run.Mask),
                ChatFailureKind.KeyRefused => Ended(AgentRunStatus.Failed, $"the provider refused {KeysRefusedSaid()}: {said}"),
                ChatFailureKind.Declined => AgentEndings.Declined(failure.Category, said, run.Mask),
                ChatFailureKind.ContextFull => Ended(AgentRunStatus.ContextExhausted, said),
                ChatFailureKind.Unserved when _brought is { } brought => brought.Ending(),
                ChatFailureKind.Unserved when !_answered => AgentEndings.NotStarted(terms.Client, AgentNotStartedBecause.ConfigurationWrong, said, Now.Model, run.Mask),
                ChatFailureKind.Unserved or ChatFailureKind.Fatal or ChatFailureKind.SchemaRefused or ChatFailureKind.SchemaUnmet or ChatFailureKind.CreditRefused => Ended(AgentRunStatus.Failed, said),
                _ => throw new InvalidOperationException($"'{failure.Kind}' is no failure a provider classes."),
            };
        }

        /// <summary>
        /// The keys the provider refused, by name: said to be every key the run was given only where no other of its order is
        /// left, for an ending a move left may stand after another key was asked and its model not served.
        /// </summary>
        private string KeysRefusedSaid()
        {
            var names = string.Join(", ", _keysRefused);

            _keysGiven ??= _order.Select(entry => entry.Key?.Name).OfType<string>().Distinct(StringComparer.Ordinal).Count();

            return _keysRefused.Count == _keysGiven ? $"every key the run was given ({names})" : names;
        }

        /// <summary>
        /// Runs a turn's calls and stores the turn with their answers as the point where the history is whole again, the
        /// engine's messages told after them sent with the next request as a message of their own - stored, and given, only
        /// with that request's answered turn, as after an answer (<see cref="Store"/>, the one owner of what was carried).
        /// Where <paramref name="unrun"/> says why, no call runs, each answered so.
        /// </summary>
        private async Task RunCallsAsync(ChatTurn turn, CancellationToken stop, string? unrun)
        {
            using var cut = new AgentTurnCut();

            if (unrun is not null)
            {
                cut.Cut(unrun);
            }

            using var paused = _pause.Token.Register(() => cut.Cut(Pausing));
            using var interrupted = _cut.Token.Register(() => cut.Cut(AgentTurnInterrupt.Cut));
            using var late = Deadline.Register(() => cut.Cut(PastItsTime));

            var results = await Runtime.RunTurnAsync([.. turn.Calls.Select(call => new AgentToolCallRequest(call.Id, call.Name, call.Input))], stop, cut).ConfigureAwait(false);
            var answers = results.Select(result => new ChatAnswer(result.Id, result.Ok, result.Text)).ToList();

            // The engine's messages are given after the answers, unless the calls were cut - the step is being left - or no
            // turn may follow to carry them: never stored with the answers, for no request carried them yet, and one that
            // fails gives them back.
            List<AgentMessage> told = cut.Why is null && NoTurnLeft() is null ? Told() : [];
            await TellAsync(told).ConfigureAwait(false);
            Store([turn.Message, .. provider.Answers(turn, answers, [])]);
            _pending.AddRange(provider.Answers(turn, [], [.. told.Select(message => message.Text)]));
        }

        /// <summary>
        /// The answer read by the step's gate, where it names an output: the run's end, or null where a repair was sent - one
        /// that read as no JSON asked again in JSON alone.
        /// </summary>
        private async Task<AgentRunResult?> CheckedAsync(string text)
        {
            if (_gate is not { } gate)
            {
                return new AgentRunResult(AgentRunStatus.Completed, FinalText: StoredStream.MaskedJson(text, run.Mask));
            }

            var answer = Parsed(text);
            _jsonAlone = answer is null;

            return await gate.CheckedAsync(answer, text, events, repair => SayAsync(repair, AgentMessageKind.Repair)).ConfigureAwait(false);
        }

        /// <summary>The answer's text as JSON, where it reads as JSON; null where it does not.</summary>
        private static JsonNode? Parsed(string text)
        {
            try
            {
                return JsonDepth.ParseNode(text);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        /// <summary>The gate's lane of the run's provider and the key serving the run now; null where the run holds no gate.</summary>
        private ClientGate? Lane => run.Gates?.LaneOf(terms.Provider.Name, terms.Client, run.Entries?.Client, Now.Key);

        /// <summary>
        /// The lane's turn for one request of the entry serving the run - a request of the conversation's, or the
        /// provider's own search - its input counted as it enters: a cool-down past the client's longest wait that holds
        /// this model - the model's own rate limit, or the key's whole - is that limit met, as a 429 naming that wait is,
        /// and nothing is sent; another model's rate limit holds nothing of this one's; a shorter hold is waited, said as
        /// it is waited, and ended by <paramref name="token"/>.
        /// </summary>
        /// <param name="lane">The lane; null where the run holds no gate.</param>
        /// <param name="inputTokens">The request's input, as the gate counts it.</param>
        /// <param name="what">What waits, as the wait says it.</param>
        /// <param name="tried">The try the request is, as the wait says it.</param>
        /// <param name="of">The tries it may have, as the wait says it.</param>
        /// <param name="token">Ends the wait.</param>
        /// <returns>The slot the request holds while it is under way, and the limit met where the lane holds it past the longest wait.</returns>
        private async Task<(ClientGate.ClientSlot? Slot, ChatFailure? Held)> LaneTurnAsync(ClientGate? lane, long inputTokens, string what, int tried, int of, CancellationToken token)
        {
            if (lane is null)
            {
                return (null, null);
            }

            if (lane.CoolDownOf(Now.Model) is { } cooling && cooling.Left > terms.LongestWait)
            {
                var until = loop._clock.GetUtcNow() + cooling.Left;

                return (null, cooling.Model is null
                    ? new ChatFailure(ChatFailureKind.AccountLimit, $"the lane of {Now.Key!.Name} is held by a 429's cool-down until {until:u}", Lifts: until)
                    : new ChatFailure(ChatFailureKind.RateLimited, $"the lane of {Now.Key!.Name} holds '{cooling.Model}' by a 429's cool-down until {until:u}", RetryAfter: cooling.Left));
            }

            var slot = await lane.EnterAsync(
                inputTokens,
                Now.Model,
                (wait, why) => Emit(wait is { } time ? new WaitingToRetry($"{what} waits for {why}", tried, of, time, loop._clock.GetUtcNow() + time) : new Notice($"{what} waits for {why}")),
                token).ConfigureAwait(false);

            return (slot, null);
        }

        /// <summary>
        /// The provider's own search - a side-task's native part - asked as the run stands when the agent asks it: of the
        /// model and with the key serving the run then, through that key's lane as every request of the conversation goes
        /// (<see cref="LaneTurnAsync"/>: a hold past the longest wait fails the part at once, naming the limit; a shorter one
        /// waited, said as it is waited), a 429 it meets holding the lane's waiters it covers, and what it used counted at
        /// once, at that entry's prices, to that model's part on that key. The searches the provider ran of the one ask -
        /// as many as it chose to make - are carried out with the part, for the step's bound counts each of them. A request
        /// that fails on the way, the system's abort of it among the ways, is a part that failed, saying why; one not
        /// answered is waited for until the run's stop or the turn's cut ends it, which go on as stops.
        /// </summary>
        /// <param name="native">The provider's own search, which the run carries.</param>
        /// <param name="query">The query, as the agent wrote it.</param>
        /// <param name="cancellationToken">The run's stop and the turn's cut.</param>
        private async Task<AgentNativeAnswer> NativeSearchAsync(IAgentNativeSearch native, string query, CancellationToken cancellationToken)
        {
            var model = Now.Model;
            var key = Now.Key!;
            var lane = Lane;

            try
            {
                var (slot, held) = await LaneTurnAsync(lane, native.InputTokens(query, model), "the search", 1, 1, cancellationToken).ConfigureAwait(false);

                if (held is not null)
                {
                    return Failed(native, query, held.Message);
                }

                AgentNativeSearched searched;

                using (slot)
                {
                    searched = await native.SearchAsync(query, model, key, cancellationToken).ConfigureAwait(false);
                    slot?.Answered(searched.Used.OutputTokens);
                }

                if (searched.Failure is { } failure)
                {
                    lane?.Met(failure, model);
                }

                if (searched.Used != AgentUsage.None)
                {
                    await _searchCounting.WaitAsync(CancellationToken.None).ConfigureAwait(false);

                    try
                    {
                        _searchUncounted ??= await CountedAsync(searched.Used).ConfigureAwait(false);
                    }
                    finally
                    {
                        _searchCounting.Release();
                    }
                }

                // The searches the provider ran, as its usage counted them - the one count both the cost and the step's bound read.
                return new AgentNativeAnswer(searched.Part, (int)Math.Min(searched.Used.Searches, int.MaxValue));
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is System.Net.Http.HttpRequestException or JsonException)
            {
                return Failed(native, query, ex.Message);
            }
        }

        /// <summary>
        /// The failed part of a search of <paramref name="query"/> that names no searches: the ask was made - its request
        /// the step's to count - and no search of it is known to have run, whatever the provider did before it failed.
        /// </summary>
        private static AgentNativeAnswer Failed(IAgentNativeSearch native, string query, string why)
            => new(native.Failed(query, why), 0);

        /// <summary>
        /// Counts what a request used - the run's totals, the model's part, the cost at the model's prices - and holds the
        /// turn to the model asked for: the run's end where another model wrote it, or where a budget's cost cannot be
        /// counted outside the handoff turn.
        /// </summary>
        private async Task<AgentRunResult?> CountedAsync(ChatTurn turn)
        {
            if (!AgentModelIds.Same(Now.Model, turn.Model))
            {
                await TalliedAsync(turn.Model, turn.Usage, ofAnswer: true).ConfigureAwait(false);
                await FinishTurnAsync(turn).ConfigureAwait(false);
                return WrongModel(turn.Model);
            }

            if (await CountedAsync(turn.Usage, ofAnswer: true).ConfigureAwait(false) is not { } uncounted)
            {
                return null;
            }

            await FinishTurnAsync(turn).ConfigureAwait(false);
            return uncounted;
        }

        /// <summary>
        /// Counts what a request of the model asked for used - the run's totals, the model's part, the cost at the model's
        /// prices - and the run's end where a budget's cost cannot be counted outside the handoff turn.
        /// </summary>
        private async Task<AgentRunResult?> CountedAsync(AgentUsage usage, bool ofAnswer = false)
        {
            if (AgentPrices.CostOf(Now.Terms!.Provider, Now.Terms.Model, usage) is { } cost)
            {
                // The cost and the run's with it as its usage keeps them, each refused past a decimal's range by the one rule
                // of a cost's range, before anything of the request is counted.
                string PricedAt() => AgentPrices.PricedAt(Now.Terms.Provider, Now.Terms.Model, usage);
                var counted = AgentPrices.InDecimal(cost, "a request's cost", PricedAt);
                var total = AgentPrices.Plus(_cost, counted, "what the run spent", PricedAt);

                await TalliedAsync(Now.Model, usage, new AgentCost(Counted: counted), ofAnswer: ofAnswer).ConfigureAwait(false);
                _cost = total;
                return null;
            }

            var unknown = AgentPrices.UnknownOf(Now.Terms.Provider, Now.Terms.Model, usage);
            await TalliedAsync(Now.Model, usage, new AgentCost(MissingPrice: unknown), ofAnswer: ofAnswer).ConfigureAwait(false);
            _unknown ??= unknown;

            return run.Limits.MaxBudgetUsd is null || _handing ? null : Ended(AgentRunStatus.Failed, $"the step's cost cannot be counted against its budget: {unknown}");
        }

        /// <summary>
        /// Adds what a request used to the turn's, the run's and <paramref name="model"/>'s part on the key it was signed
        /// with, with what it cost - null where nothing counted it - and says it, with why more was used than that where
        /// <paramref name="unsaid"/> says so, and whether it was an answer of the conversation (<paramref name="ofAnswer"/>).
        /// </summary>
        private async Task TalliedAsync(string model, AgentUsage usage, AgentCost? cost = null, string? unsaid = null, bool ofAnswer = false)
        {
            _turnUsage = _turnUsage.Plus(usage);
            _used.Add(model, usage, _turns, Now.Key?.Name, cost);
            await Emit(new UsageReported(usage, _used.Total, unsaid) { OfAnswer = ofAnswer }).ConfigureAwait(false);
        }

        /// <summary>
        /// The room a turn thrown away as it was cut off - while it called a tool, before it wrote anything, or while its
        /// request held it to a schema - is asked again with: double, up to the most; null where it had the most.
        /// </summary>
        private long? Regrown() => _maxTokens >= Now.Terms!.Model.MaxOutputTokens ? null : Math.Min(Now.Terms.Model.MaxOutputTokens, _maxTokens * 2);

        /// <summary>The run's end a turn that ends the conversation comes to: declined, with the credit it left where it left one, or out of context.</summary>
        private AgentRunResult TurnEnding(ChatTurn turn)
            => turn.Stop switch
            {
                ChatStop.Declined => AgentEndings.Declined(turn.Category, Says(turn) ? turn.Text : "it wrote nothing before it declined", run.Mask, turn.Credit),
                ChatStop.ContextFull => Ended(AgentRunStatus.ContextExhausted, $"the model's context could hold no more ({turn.StopReason})"),
                _ => throw new InvalidOperationException($"'{turn.Stop}' is no way a turn ends."),
            };

        /// <summary>The whole answer a turn gives: the one the provider tells apart from its text, else every piece the agent went on from, then the turn's own text; the pieces let go.</summary>
        private string Said(ChatTurn turn)
        {
            // An answer the turn tells apart from its text is the whole of it: what was written before it, paused, is none.
            var said = turn.Answer ?? _said.Append(_pausedSaid).Append(turn.Text).ToString();
            Forget();

            return said;
        }

        /// <summary>Lets go of the answer so far: its pieces, and the nudges that asked for them.</summary>
        private void Forget()
        {
            _said.Clear();
            _pausedSaid.Clear();
            _nudges = 0;
        }

        /// <summary>
        /// Throws away what the provider paused of the turn under way; whether it had paused any. The pieces of the answer the
        /// conversation holds already stand: what follows goes on from them.
        /// </summary>
        private bool LeavePaused()
        {
            var any = _paused.Count > 0;
            _paused.Clear();
            _pausedSaid.Clear();

            return any;
        }

        /// <summary>The messages a turn that calls no tool is stored with: its own, where it says anything.</summary>
        private static IReadOnlyList<string> Kept(ChatTurn turn) => Says(turn) ? [turn.Message] : [];

        /// <summary>Whether a turn's text says anything: a message of nothing but white space is no message a provider takes back.</summary>
        private static bool Says(ChatTurn turn) => !string.IsNullOrWhiteSpace(turn.Text);

        /// <summary>A turn's message whole, and its end: what a turn the run keeps tells.</summary>
        private async Task AnsweredAsync(ChatTurn turn)
        {
            await SaidAsync(turn).ConfigureAwait(false);
            await FinishTurnAsync(turn).ConfigureAwait(false);
        }

        /// <summary>A turn's message whole, and after it each message posted to the run that its request carried first: the model answered, so each reached it.</summary>
        private async Task SaidAsync(ChatTurn turn)
        {
            await Emit(Assistant(turn)).ConfigureAwait(false);

            foreach (var id in _toldSince)
            {
                await Emit(new MessageTaken(id)).ConfigureAwait(false);
            }

            _toldSince.Clear();
        }

        /// <summary>The turn under way ends with <paramref name="turn"/>: what it used, in all.</summary>
        private async Task FinishTurnAsync(ChatTurn turn)
        {
            _inTurn = false;
            await Emit(new TurnFinished(_turns, turn.Model, _turnUsage, turn.StopReason)).ConfigureAwait(false);
        }

        /// <summary>The turn under way, where one is, ends unanswered, for <paramref name="why"/>: what it used, in all.</summary>
        private async Task LeaveTurnAsync(string why)
        {
            if (_inTurn)
            {
                _inTurn = false;
                await Emit(new TurnFinished(_turns, StandsOn.Model, _turnUsage, Masked(why))).ConfigureAwait(false);
            }
        }

        private AssistantMessage Assistant(ChatTurn turn)
            => new(StoredStream.MaskedJson(turn.Text, run.Mask), [.. turn.Calls.Select(call => new AgentToolCall(call.Id, call.Name))], turn.Thinking is null ? null : Masked(turn.Thinking));

        /// <summary>Stores what was sent with <paramref name="messages"/> - the point where the history is whole again - where there is anything.</summary>
        private void Store(IReadOnlyList<string> messages)
        {
            if (_pending.Count + _paused.Count + messages.Count == 0)
            {
                return;
            }

            Conversation.Append([.. _pending, .. _paused, .. messages]);
            _pending.Clear();
            _paused.Clear();

            // The turn stored is the answer of the request that carried what the run had taken when it was sent: those
            // messages are the agent's, and an answer set aside for them is not the step's. A request answered and never
            // stored - cut off and asked again, declined to the next model - carried nothing, and the answer stays aside.
            _taking.GivenThrough(_carried);
            _aside.Drop();
        }

        /// <summary>
        /// Every message the engine has posted and the agent not yet been given, in order, each masked as every message the
        /// engine sends is (<see cref="SayAsync"/>): taken (<see cref="AgentMessageTaking"/>), so what no answered request
        /// carries is given back as the run ends.
        /// </summary>
        private List<AgentMessage> Told()
        {
            var told = new List<AgentMessage>();

            while (_taking.TryTake(out var message, out _))
            {
                told.Add(message with { Text = Masked(message.Text) });
            }

            return told;
        }

        /// <summary>
        /// Ends the run's messages where its answer is the step's and none waits (<see cref="AgentMessages.EndUnlessWaiting"/>):
        /// every message posted after is refused, never taken by nobody; else what waits, each masked as <see cref="Told"/>
        /// gives it, for the agent to go on with.
        /// </summary>
        private List<AgentMessage> EndedUnlessTold() => [.. _taking.EndUnlessWaiting().Select(waiting => waiting.Message with { Text = Masked(waiting.Message.Text) })];

        /// <summary>Says each message the engine gives the agent, masked already, as the event that records it.</summary>
        private async Task TellAsync(IReadOnlyList<AgentMessage> told)
        {
            foreach (var message in told)
            {
                await Emit(new MessageSent(message.Text, message.Kind) { Id = message.Id }).ConfigureAwait(false);

                if (message.Id is { } id)
                {
                    _toldSince.Add(id);
                }
            }
        }

    /// <summary>
    /// A message of the engine's, said as the event that records it and sent with the next request - masked, as the
    /// system prompt is: the agent is never told a secret of the run's, and the stored conversation never holds one the
    /// engine wrote. Where <paramref name="mapBreak"/> names the message's head as the run's repository map, the
    /// provider is asked for that part of its own - a cache mark set on it alone where the provider sets one - the map and
    /// the rest each masked apart, for the mask may change the map's length and no secret stands across the map's
    /// closing tag, and the message recorded is the two masked parts joined, as the provider is sent them.
    /// </summary>
    private async Task SayAsync(string text, AgentMessageKind kind, string? mapBreak = null, string? shared = null)
    {
        if (mapBreak is null)
        {
            var masked = Masked(text);
            await EmitTold(new MessageSent(masked, kind) { Shared = shared is null ? null : Masked(shared) }).ConfigureAwait(false);
            _pending.Add(provider.UserMessage(masked));
            return;
        }

        var (map, rest) = (Masked(mapBreak), Masked(text[mapBreak.Length..]));
        await Emit(new MessageSent(map + rest, kind)).ConfigureAwait(false);
        _pending.Add(provider.UserMessage(map, rest));
    }

        /// <summary>
        /// Whether the run is pausing: the handoff raised - seen at once, before its own continuation cuts what runs - and
        /// the pause then set.
        /// </summary>
        private bool PauseAsked()
        {
            if (run.Handoff.Asked)
            {
                _pause.TryCancel();
            }

            return _pause.IsCancellationRequested;
        }

        /// <summary>Whether the person cut the turn under way: the run's interrupt raised - seen at once - and the cut then set.</summary>
        private bool CutAsked()
        {
            if (run.Interrupt?.Asked.IsCompleted == true)
            {
                _cut.TryCancel();
            }

            return _cut.IsCancellationRequested;
        }

        /// <summary>What the run did, used and left up to now, for one that raises (<see cref="AgentRun.Raised"/>); null before its tools were opened, nothing done yet.</summary>
        public AgentRunResult? SoFar => _runtime is null ? null : Finished(new AgentRunResult(AgentRunStatus.Failed));

        /// <summary>The result with what the whole run used, did and left.</summary>
        private AgentRunResult Finished(AgentRunResult result)
        {
            var usage = _used.Report(_unknown is null ? new AgentCost(Counted: _cost) : new AgentCost(MissingPrice: _unknown));

            return result with
            {
                Model = run.Model,
                Session = _session,
                Turns = _turns,
                ToolCalls = Runtime.Tally.Calls,
                Denials = Runtime.Tally.Denials,
                FilesWritten = Runtime.Tally.FilesWritten,
                WebRequests = Runtime.Tally.WebRequests,
                Retries = _retries,
                Usage = usage,
                Served = [.. _used.Served],
                Files = Runtime.Tally.Files,
                Written = Runtime.Tally.Written,
                KeysRefused = [.. _keysRefused],
                Uncontained = Runtime.Tally.Uncontained,
                Reached = _taking.Reached,
            };
        }

        private AgentRunResult Ended(AgentRunStatus status, string error) => AgentEndings.Ended(status, error, run.Mask);

        private AgentRunResult TimedOut() => AgentEndings.PastItsTime(run.Limits.MaxDuration, run.Mask);

        /// <summary>
        /// How the run ends where one of the step's bounds is met between its requests - past its time, a search whose cost
        /// could not be counted, its budget spent, in that order; null where none is.
        /// </summary>
        private AgentRunResult? Bounded()
            => _deadline!.HasPassed() ? TimedOut()
                : _searchUncounted is { } uncountedSearch ? uncountedSearch
                : Spent() is { } spent ? spent
                : null;

        /// <summary>
        /// How the run ends where it may take no other turn - the person's cut, one of the step's bounds
        /// (<see cref="Bounded"/>), or every turn it may take taken where none runs - null where one may follow: the one
        /// owner of whether the run goes on, asked at the top of each turn and before the engine's messages are taken
        /// for a turn to come. One met after they were taken and before a request carried them leaves the answer they were
        /// taken past standing (<see cref="AgentAnswerAside.StandingAsync"/>), and they are given back as the run ends
        /// (<see cref="AgentMessageTaking.GiveBack"/>).
        /// </summary>
        private AgentRunResult? NoTurnLeft()
            => CutAsked() ? Ended(AgentRunStatus.Cancelled, AgentTurnInterrupt.Cut)
                : Bounded() is { } bounded ? bounded
                : !_inTurn && AgentEndings.TurnsTaken(_counted, run.Limits, run.Mask) is { } taken ? taken
                : null;

        /// <summary>
        /// How the run ends where what it cost reached the step's budget, null where it did not: the one owner of whether the
        /// budget is spent, which the loop's top ends the run on (<see cref="Bounded"/>), a turn's calls are cut by before they
        /// run, and a failed request is not sent again past.
        /// </summary>
        private AgentRunResult? Spent() => AgentEndings.BudgetSpent(_cost, run.Limits, run.Mask);

        private AgentRunResult WrongModel(string named) => AgentEndings.WrongModel(Now.Model, named, $"its turn {_turns}", run.Mask);

        private ValueTask Emit(AgentEvent @event) => events.EmitAsync(@event);

        /// <summary>
        /// The provider began an answer of the model asked - or answered a request, where it named no model first: the
        /// conversation is begun, and the run never ends NotStarted from here. Its sink is told so, once. The credit the
        /// request carried is spent with it.
        /// </summary>
        private async ValueTask BegunAsync()
        {
            _brought = null;
            _credit = null;

            if (_answered)
            {
                return;
            }

            _answered = true;
            await events.ConversationBegunAsync().ConfigureAwait(false);
        }

        private string Masked(string text) => run.Mask.Redact(text);

    }
}
