using System.Globalization;
using DssHarness.Core.Agents;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// What one agent run of the engine spends, counted from its events as each turn's usage is reported - the one count a
/// run's budget, an advice and the reporter's answer are charged with: every token of every kind the turn used (<see cref="AgentUsage.AllTokens"/>)
/// and its cost at the configuration's prices for the model serving the run then - the one its session started on, or the
/// one a fallback moved it to. A turn whose cost cannot be counted - its model has no price of a kind it used - leaves
/// the run's dollars unknown past what was counted, never zero, naming the price missing (<see cref="FlowDollars"/>). A
/// run budgeted in dollars never comes to one: the runner refuses it, on every client, a model without the prices its
/// client is billed by before any client is taken, so the budget is charged a counted cost or nothing at all. Each turn is
/// handed on as it is counted where the run's events are given - its tokens by kind, its cost or why it could not be
/// counted, the model that served it and the price copied as it was counted - so a run's budget is charged while its
/// agent works, and what an asking ended part way had spent is still known.
/// </summary>
/// <param name="providers">The configuration's providers, whose models' prices count each turn.</param>
/// <param name="serving">The model the run starts on; null where none resolved, until a session names one.</param>
/// <param name="events">Where each turn is handed on as it is counted - a reason step's, charged to the run's budget at once; null where only the totals are wanted.</param>
/// <param name="effort">The effort the run starts at, where the step gives one; null otherwise.</param>
public sealed class AgentRunSpend(AgentProviders providers, string? serving, IFlowRunEvents? events = null, string? effort = null) : IAgentEventSink
{
    private string? _serving = serving;
    private string? _firstModel = serving;
    private readonly Dictionary<string, (int Calls, int Failed, int Denied)> _tools = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _calls = new(StringComparer.Ordinal);
    private readonly HashSet<string> _denied = new(StringComparer.Ordinal);
    private readonly List<(string Id, string Tool)> _open = [];
    private readonly List<FlowTurnSpend> _turns = [];

    // The turns of every run of the stream whose end was read, or that a later run's start showed cut; and the answers the
    // ended turns of the run under way held, until its end says the run's own count.
    private int _runsTurns;
    private int _endedTurns;

    // Whether a launch before the one under way began - earned once, and never taken back by a later launch's end - and
    // whether the one under way has (Began); with when the newest earlier launch that began, and the one under way,
    // opened their sessions (BeganAt).
    private bool _earlierBegan;
    private bool _launchBegan;

    // Whether the run whose events are read has ended, as its own end says.
    private bool _ended;
    private DateTimeOffset? _earlierOpened;
    private DateTimeOffset? _launchOpened;

    // What the run stood on as the walk left the launch under way for another try (LaunchLeft) - its model, effort and the
    // fallback said of it - for an entry the walk then tried and could not start stands on none of what the move to it said
    // (FallbackPassedOver.Tried): put back once, by that entry alone; null where the walk left no launch since, or the entry
    // it went on to put it back already.
    private (string? Serving, string? Effort, string? FallbackFrom, string? FallbackWhy)? _beforeMove;

    // What the run stood on as the last move was made, the walk's or a client's own: an entry a client moved to inside its
    // launch that its provider does not serve (FallbackPassedOver.Unserved) stands on none of what that move said. Put back
    // once; the launch under way, and what it began, is none of it.
    private (string? Serving, string? Effort, string? FallbackFrom, string? FallbackWhy)? _beforeLastMove;

    /// <summary>
    /// The pages past the first the run's <c>graph</c> calls asked for, by answer - the key the graph tool kept the page's
    /// answer under, its ask as the tool resolved it (<see cref="Agents.Runtime.GraphToolAnswer.PageOf"/>,
    /// <see cref="GraphPageAsk.Answer"/>), said in the call's end and never read again from its input: the
    /// operation, how many pages past the first were asked of that answer, and the deepest page it reached. One entry an
    /// answer, in the order the run first asked of it.
    /// </summary>
    private readonly Dictionary<string, (string Op, int Asked, int Page)> _graphPages = new(StringComparer.Ordinal);

    /// <summary>Every token the run's turns used, of every kind.</summary>
    public long Tokens { get; private set; }

    /// <summary>The tokens the run's turns used, by kind - input, output, the caches, the searches; <see cref="AgentUsage.None"/> where none was reported.</summary>
    public AgentUsage Usage { get; private set; } = AgentUsage.None;

    /// <summary>
    /// What the run's turns cost at the configuration's prices, as far as each could be counted, and why the rest could
    /// not be - the price missing, or the model no provider lists - where a turn's could not.
    /// </summary>
    public FlowDollars Dollars { get; private set; }

    /// <summary>Whether a turn's cost could not be counted at all, for want of a price: one counted as far as a cut answer said is none.</summary>
    public bool Unpriced { get; private set; }

    /// <summary>Whether any turn's usage was reported: where none was, nothing is known of what the run spent.</summary>
    public bool Reported { get; private set; }

    /// <summary>Every turn the run's usage reports said, in order, each with its spend as it was counted.</summary>
    public IReadOnlyList<FlowTurnSpend> Turns => _turns;

    /// <summary>
    /// How many turns the run's conversation took - the model's answers, one response each, on every client: each run's
    /// own count as its end says it (<see cref="RunFinished.Turns"/>), a launch cut before its turn's end among it; and for
    /// a run a crash cut before its end, and one whose stream was written before runs said it, the answers its ended turns
    /// held (<see cref="TurnFinished.AnswersHeld"/>).
    /// </summary>
    public int TurnsTaken => _runsTurns + _endedTurns;

    /// <summary>How many times the run's conversation was compacted.</summary>
    public int Compactions { get; private set; }

    /// <summary>The conversations the run held, in order, each with what it held of its model's context and how that ended it.</summary>
    private readonly List<FlowStepConversation> _conversations = [];

    /// <summary>Whether the conversation under way ended on its context, so a session that opens after is another's.</summary>
    private bool _conversationEnded = true;

    /// <summary>The conversation under way: another begun where the one before ended on its context.</summary>
    private void Holds(Func<FlowStepConversation, FlowStepConversation> now)
    {
        if (_conversationEnded)
        {
            _conversations.Add(new FlowStepConversation());
            _conversationEnded = false;
        }

        _conversations[^1] = now(_conversations[^1]);
    }

    /// <summary>
    /// What the run's last conversation came to, as it was measured once its context ended it (<see cref="StepProgress"/>):
    /// kept with it in the run's account.
    /// </summary>
    /// <param name="came">What it came to; none where it came to nothing.</param>
    public void CameTo(IReadOnlyList<string> came)
    {
        if (_conversations.Count > 0)
        {
            _conversations[^1] = _conversations[^1] with { Progress = came };
        }
    }

    /// <summary>The model the run began on and left, where a fallback moved it; null where none did.</summary>
    public string? FallbackFrom { get; private set; }

    /// <summary>Why the fallback moved it, as the walk said so.</summary>
    public string? FallbackWhy { get; private set; }

    /// <summary>The provider of the model that served the run's last counted turn; null where none was counted.</summary>
    public string? Provider { get; private set; }

    /// <summary>
    /// Whether a launch of the run began (<see cref="SessionStarted"/>): its agent was given what the launch holds - its
    /// prompt, the skills in it - and may have worked. What tells a run that made something - however it ended, raised among
    /// the ways - from one whose agent never started: one stopped, paused or refused before any launch of it began, and one
    /// whose every launch never started (<see cref="AgentRunStatus.NotStarted"/>, an entry the walk tried and could not start:
    /// <see cref="FallbackPassedOver.Tried"/>), its session opened on a model its provider served no answer of. Counted a
    /// launch at a time - a launch ends where the walk says it leaves it for another try, a move or a retry
    /// (<see cref="LaunchLeft"/>), or another run begins (<see cref="RunStarted"/>); a client's own move or wait, and an entry
    /// it moved to that its provider does not serve (<see cref="FallbackPassedOver.Unserved"/>), go on in the launch under way - so a launch that never started takes back its own beginning alone, never one an earlier launch of
    /// the run earned; an entry passed over untried takes back nothing.
    /// </summary>
    public bool Began => _earlierBegan || _launchBegan;

    /// <summary>
    /// When the newest launch of the run that began opened its session, as its stream says it (<see cref="AgentEvent.At"/>):
    /// its prompt, and the handoff in it, was given then - a launch that never started after it, passed over or ending
    /// so, never moves it. Null where no launch began (<see cref="Began"/>).
    /// </summary>
    public DateTimeOffset? BeganAt => _launchBegan ? _launchOpened : _earlierBegan ? _earlierOpened : null;

    /// <summary>The launch under way ends - the walk leaves it for another try, or another run begins: what it began stands.</summary>
    private void LaunchEnded()
    {
        if (_launchBegan)
        {
            (_earlierBegan, _earlierOpened) = (true, _launchOpened);
        }

        _launchBegan = false;
    }

    /// <summary>The effort the run goes on at - the one it began at, or the one a fallback moved it to.</summary>
    public string? Effort { get; private set; } = effort;

    /// <summary>
    /// What the run spent, as an answer carries it: its dollars - what was counted, and why the rest is not known where a
    /// turn's cost could not be counted - and every token it used; null where no turn's usage was reported, and nothing is
    /// known of what it spent.
    /// </summary>
    public (FlowDollars Dollars, long Tokens)? Spent => Reported ? (Dollars, Tokens) : null;

    /// <inheritdoc/>
    public ValueTask EmitAsync(AgentEvent @event)
    {
        ArgumentNullException.ThrowIfNull(@event);

        switch (@event)
        {
            case SessionStarted started:
                // The session says what it started on - the model and the effort - so a run read back from its stream
                // alone knows both as the run that wrote it did.
                (_launchBegan, _launchOpened) = (true, started.At);
                _ended = false;
                events?.LaunchBegan(Began);
                _serving = started.Model;
                Effort = started.Effort ?? Effort;
                Holds(held => held);
                break;

            case ContextFill fill:
                Holds(held => held with { Tokens = fill.Tokens, Context = fill.Context });
                break;

            case MessageSent { Id: { } posted }:
                events?.MessageWritten(posted);
                break;

            case LaunchLeft:
                // The walk leaves the launch under way for another try - a move, a retry: what it began stands, whatever the
                // next comes to, and what the run stands on now is what a next try that cannot start leaves it on.
                LaunchEnded();
                _beforeMove = (_serving, Effort, FallbackFrom, FallbackWhy);
                break;

            case FallbackStarted moved:
                _beforeLastMove = (_serving, Effort, FallbackFrom, FallbackWhy);

                if (_firstModel is null)
                {
                    _firstModel = moved.FromModel;
                }

                FallbackFrom ??= moved.FromModel;
                FallbackWhy ??= moved.Why;
                _serving = moved.ToModel;
                Effort = moved.ToEffort ?? Effort;
                break;

            case RunStarted:
                // A run before it that never ended - a crash cut it - took the answers its ended turns held, and began what
                // it began.
                _runsTurns += _endedTurns;
                _endedTurns = 0;
                LaunchEnded();
                _beforeMove = null;
                _beforeLastMove = null;
                break;

            case FallbackPassedOver { Unserved: true }:
                // The entry the client moved to inside its launch is not served: the launch began and goes on, and the run
                // stands where that move found it - an entry that answered nothing is no model of the run's.
                if (_beforeLastMove is { } stood)
                {
                    (_serving, Effort, FallbackFrom, FallbackWhy) = stood;
                    _beforeLastMove = null;
                }

                break;

            case FallbackPassedOver { Tried: true }:
                // The entry the walk went on to could not be started: whatever session it opened, it began no launch, and
                // the run stands where the move found it - the model and effort it served on, as the walk's own ending
                // names the model its last launch stood on, and no fallback said of a move that came to nothing. An entry
                // passed over untried - before a move, or before the walk's first launch - was never handed a launch, and
                // changes nothing.
                _launchBegan = false;
                events?.LaunchBegan(Began);

                if (_beforeMove is { } before)
                {
                    (_serving, Effort, FallbackFrom, FallbackWhy) = before;
                    _beforeMove = null;
                }

                break;

            case TurnFinished finished:
                _endedTurns += finished.AnswersHeld;
                break;

            case RunFinished finished:
                // The run's own count stands for what its ended turns held: it holds a launch cut before its turn's end too.
                _runsTurns += finished.Turns ?? _endedTurns;
                _endedTurns = 0;
                _ended = true;

                if (finished.Status is AgentRunStatus.ContextExhausted or AgentRunStatus.ContextHandedOff && !_conversationEnded)
                {
                    Holds(held => held with { Ended = finished.Status == AgentRunStatus.ContextHandedOff ? FlowStepConversation.HandedOff : FlowStepConversation.Filled });
                    _conversationEnded = true;
                }

                // A run ends so where its last launch never worked: the session that launch opened is none its agent began
                // in - an earlier launch's beginning stands.
                if (finished.Status == AgentRunStatus.NotStarted)
                {
                    _launchBegan = false;
                    events?.LaunchBegan(Began);
                }

                break;

            case Compacted:
                Compactions++;
                break;

            case ToolCallStarted call:
                // A call is counted as it begins, by the tool the agent named - its id kept for the finish, which says how
                // it ended but not the name.
                _calls[call.Id] = call.Tool;
                _open.Add((call.Id, call.Tool));
                var use = _tools.GetValueOrDefault(call.Tool);
                _tools[call.Tool] = (use.Calls + 1, use.Failed, use.Denied);
                break;

            case PermissionDenied denied:
                // A denial is counted on its own. The call it refused - the newest of the tool's the run saw begin and not
                // yet end - is no call that ran and failed, so its finish is not counted again as a failure.
                var deniedUse = _tools.GetValueOrDefault(denied.Tool);
                _tools[denied.Tool] = (deniedUse.Calls, deniedUse.Failed, deniedUse.Denied + 1);

                if (_open.FindLastIndex(open => string.Equals(open.Tool, denied.Tool, StringComparison.Ordinal) && !_denied.Contains(open.Id)) is var at and >= 0)
                {
                    _ = _denied.Add(_open[at].Id);
                }

                break;

            case ToolCallFinished finished:
                // A call is counted failed as it ends, where it was not denied and did not end well. A call whose start
                // the run never saw is counted by no name.
                _ = _open.RemoveAll(open => string.Equals(open.Id, finished.Id, StringComparison.Ordinal));

                if (_calls.Remove(finished.Id, out var tool))
                {
                    if (!_denied.Remove(finished.Id) && !finished.Ok && _tools.TryGetValue(tool, out var made))
                    {
                        _tools[tool] = (made.Calls, made.Failed + 1, made.Denied);
                    }

                    // A page of the graph the call asked for and was answered counts here, past the first: the one
                    // measure of what a step reached for in pages, by the answer the graph tool kept it as, whichever
                    // client called it.
                    if (finished.Ok && finished.GraphPage is { } page)
                    {
                        CountGraphPage(page);
                    }
                }

                break;

            case UsageReported used:
                Count(used, unreported: false);
                break;
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>Counts one report of what was used, at the price of the model that used it.</summary>
    /// <param name="used">The report.</param>
    /// <param name="unreported">Whether no event of the run's stream holds it.</param>
    private void Count(UsageReported used, bool unreported)
    {
        var serving = used.Model ?? _serving;
        var entry = serving is { } model ? providers.Of(model) : null;
        var usd = used is { Unsaid: not null } && used.Turn == AgentUsage.None ? 0
            : entry is { } priced ? AgentPrices.CostOf(priced.Provider, priced.Model, used.Turn)
            : null;

        // What is counted of a request left, or an answer cut, is not all of it: its dollars are at least these.
        var uncounted = usd is not null ? used.Unsaid
            : entry is { } listed ? AgentPrices.UnknownOf(listed.Provider, listed.Model, used.Turn)
            : $"no provider lists '{serving ?? "the run's model"}', whose prices the cost is counted at";

        // A model the client's program asked beside the agent is none the configuration chose, so nobody is asked for its
        // price: nothing is counted of it, and the run's dollars say so.
        usd ??= used.Model is null ? null : 0;

        // The price is copied as the turn is counted, from the configuration as it stands now: one changed later
        // never changes what a past turn cost, for the copy stands in the attempt's record.
        // The keys that priced it are kept with it too, so a refusal of a sum it passes names the large-prompt set's
        // where that set priced it.
        var turn = entry is { } costed
            ? FlowTurnSpend.Priced(used.Turn, usd, uncounted, serving, costed.Provider, costed.Model)
            : new FlowTurnSpend(used.Turn, usd, uncounted, serving);
        turn = turn with { Beside = used.Model is not null, Unreported = unreported };

        // The run's dollars are held exactly; a sum past the largest number a cost is counted in is refused before
        // anything of the turn is counted, naming the prices it was counted at.
        var dollars = Dollars.Plus(FlowDollars.Of(usd, uncounted));
        _ = AgentPrices.InDecimal(dollars.Counted, "what the agent's run spent", turn.PricedAt);

        if (turn is { Price: { } price, Beside: false })
        {
            Provider = price.Provider;
        }

        Tokens += used.Turn.AllTokens;
        Usage = Usage.Plus(used.Turn);
        Dollars = dollars;
        Reported = true;
        Unpriced |= usd is null;
        _turns.Add(turn);
        events?.Used(turn);
    }

    /// <summary>
    /// Counts what no event of a run says, read back from its stream, where the engine's process ended while it went on: a
    /// launch of it began, the run's end was never written, and more may have been used than was said.
    /// </summary>
    public void LeftWithItsProcess()
    {
        if (_launchBegan && !_ended)
        {
            Count(new UsageReported(AgentUsage.None, Usage, "the engine's process ended before all that its agent used was said"), unreported: true);
        }
    }

    /// <summary>
    /// The run's own account, as the runner hands it to the engine with its answer: what served it - the provider, the
    /// model, the effort, where a fallback moved it from and why - with the turns it took, the tools it called, how
    /// often its conversation was compacted, and the pages past the first its <c>graph</c> calls asked for. No spend:
    /// that is the engine's own count, charged turn by turn into the attempt's entry as each was reported
    /// (<see cref="Turns"/>).
    /// </summary>
    public FlowStepAttempt Account()
        => new(
            N: 0,
            Provider: Provider,
            Model: _serving ?? _firstModel,
            Effort: Effort,
            FallbackFrom: FallbackFrom,
            FallbackReason: FallbackWhy,
            Turns: TurnsTaken > 0 ? TurnsTaken : null,
            Tools: _tools.Count > 0
                ? [.. _tools.OrderBy(tool => tool.Key, StringComparer.Ordinal).Select(tool => new FlowStepToolUse(tool.Key, tool.Value.Calls, tool.Value.Failed, tool.Value.Denied))]
                : null,
            Compactions: Compactions > 0 ? Compactions : null,
            GraphPages: _graphPages.Count > 0
                ? new(
                    _graphPages.Values.Sum(each => each.Asked),
                    _graphPages.Values.OrderByDescending(each => each.Page).Select(each => new FlowStepGraphAsk(each.Op, each.Asked, each.Page)).First())
                : null,
            Conversations: _conversations.Count > 0 ? [.. _conversations] : null);

    /// <summary>
    /// One answered <c>graph</c> call's page past the first, counted by the answer it is a page of as the graph tool kept it
    /// (<see cref="GraphPageAsk"/>: its operation and its ask as the tool resolved it - a node by its id, each default filled
    /// in, a whole number as the tool read it), so every page of one answer is counted together however its call spelled
    /// the ask: the answer's asks grow and its deepest page reaches the page given.
    /// </summary>
    /// <param name="page">The page, as the call's end says the graph tool gave it.</param>
    private void CountGraphPage(GraphPageAsk page)
    {
        var held = _graphPages.GetValueOrDefault(page.Answer, (Op: page.Op, Asked: 0, Page: 0));
        _graphPages[page.Answer] = (page.Op, held.Asked + 1, Math.Max(held.Page, page.Page));
    }
}

/// <summary>
/// Dollars spent as the engine counts them, part by part - a turn, an agent run, a run's reasoning: what the parts whose
/// cost was counted cost together, and - once a part's could not be counted - why, the first such part's. The whole is
/// then not known past the counted sum, and never read as that sum: the one fold of what the engine's agents spend, an
/// agent run's turns and a run's steps and advices alike (<see cref="Plus"/>). The counted sum is held exactly
/// (<see cref="ExactSum"/>) and rounded once, where it is read, so it is the same to the last bit in whatever order its parts
/// were added, and the run's is the sum of its steps' to the bit.
/// </summary>
public readonly record struct FlowDollars
{
    /// <summary>One part's dollars, or a sum's as a record holds it.</summary>
    /// <param name="counted">What the parts whose cost was counted cost together, in United States dollars: a finite number.</param>
    /// <param name="uncounted">Why a part's cost could not be counted, the first such part's; null where every part's was counted.</param>
    public FlowDollars(double counted, string? uncounted = null)
        : this(ExactSum.Of(counted), uncounted)
    {
    }

    /// <summary>Dollars summed exactly.</summary>
    /// <param name="sum">What the parts whose cost was counted cost together, exactly.</param>
    /// <param name="uncounted">Why a part's cost could not be counted, the first such part's; null where every part's was counted.</param>
    internal FlowDollars(ExactSum sum, string? uncounted)
    {
        Sum = sum;
        Uncounted = uncounted;
    }

    /// <summary>What the parts whose cost was counted cost together, in United States dollars, rounded once from <see cref="Sum"/>.</summary>
    public double Counted => Sum.Rounded;

    /// <summary>Why a part's cost could not be counted - the price missing, the model no provider lists, a part that came with no cost - the first such part's; null where every part's was counted.</summary>
    public string? Uncounted { get; }

    /// <summary>What the parts whose cost was counted cost together, exactly.</summary>
    internal ExactSum Sum { get; }

    /// <summary>One part's dollars: its cost where it was counted, with why that is not all of it where <paramref name="why"/> says so; else nothing counted of it and why.</summary>
    /// <param name="usd">The part's cost, as far as it was counted; null where it could not be.</param>
    /// <param name="why">Why it, or the rest of it, could not be counted, where it could not.</param>
    public static FlowDollars Of(double? usd, string? why)
        => usd is { } counted ? new(counted, why is { Length: > 0 } ? why : null) : new(0, why is { Length: > 0 } ? why : "a part came with no cost said or counted of it");

    /// <summary>
    /// What a change of a measure's spend from <paramref name="before"/> to <paramref name="after"/> adds to the run's
    /// dollars: the difference of the two exact sums, so the run's dollars stay the exact sum of its measures' however each
    /// attempt's own dollars were rounded as its turns were added; with the reason the part charged gives, where it gives one.
    /// </summary>
    /// <param name="before">The measure's spend before the change.</param>
    /// <param name="after">Its spend after it.</param>
    /// <param name="part">The part the change charged, whose reason it could not be counted is kept.</param>
    internal static FlowDollars Moved(FlowDollars before, FlowDollars after, FlowDollars part) => new(after.Sum - before.Sum, part.Uncounted);

    /// <summary>These dollars and <paramref name="part"/>'s together: the counted sums added exactly, and the first reason a part could not be counted kept.</summary>
    /// <param name="part">The part to add.</param>
    public FlowDollars Plus(FlowDollars part) => new(Sum + part.Sum, Uncounted ?? part.Uncounted);

    /// <summary>
    /// The dollars as a person reads them - in status, a report, the budget's question and an ask's answer: the sum, of
    /// <paramref name="budget"/> where one is named, or - where a part's cost could not be counted - at least the counted
    /// sum, and why the rest is not known.
    /// </summary>
    /// <param name="budget">The amount the run may spend, where one is named; null where none is.</param>
    /// <param name="format">How the amounts are written: to the cent by default, finer for a cost that is small.</param>
    public string Said(double? budget = null, string format = "0.00")
    {
        var of = budget is { } named ? $" of {named.ToString(format, CultureInfo.InvariantCulture)}" : string.Empty;
        var counted = Counted.ToString(format, CultureInfo.InvariantCulture);

        return Uncounted is { } why ? $"at least {counted}{of} USD (the rest is not known: {why})" : $"{counted}{of} USD";
    }
}
