using System.Text.Json.Serialization;
using DssHarness.Core.Results;

namespace DssHarness.Core.Agents;

/// <summary>How a step's run ended.</summary>
public enum AgentRunStatus
{
    /// <summary>The agent finished, and its output reads against its schema where one is named.</summary>
    Completed,

    /// <summary>The agent answered with questions for the person and no output, on a step that may ask.</summary>
    Asked,

    /// <summary>A hard stop.</summary>
    Cancelled,

    /// <summary>Ended by a safe pause, with the agent's handoff or without.</summary>
    HandedOff,

    /// <summary>
    /// Never began: the program is missing or does not start as this tool starts it, the key is missing, the configuration
    /// is wrong, or this tool itself runs elevated.
    /// </summary>
    NotStarted,

    /// <summary>No progress for longer than the stall bound.</summary>
    Stalled,

    /// <summary>Longer than the duration bound.</summary>
    TimedOut,

    /// <summary>The account is at its limit, and no fallback was left to take over.</summary>
    RateLimited,

    /// <summary>The turn bound was reached.</summary>
    MaxTurns,

    /// <summary>The budget was spent.</summary>
    BudgetSpent,

    /// <summary>The model's context could hold no more.</summary>
    ContextExhausted,

    /// <summary>The model's context was nearly full, and the agent was asked for a handoff before it was: it goes on in a new conversation.</summary>
    ContextHandedOff,

    /// <summary>The answer was cut off by the provider.</summary>
    Truncated,

    /// <summary>The run failed.</summary>
    Failed,

    /// <summary>The output did not read against the schema, after its repairs.</summary>
    InvalidOutput,

    /// <summary>The model declined, and no fallback was left to take over.</summary>
    Refused,

    /// <summary>A message was written by a model the engine did not ask for.</summary>
    WrongModel,
}

/// <summary>Why a run that never began did not.</summary>
public enum AgentNotStartedBecause
{
    /// <summary>The program is missing, or does not start as this tool starts it.</summary>
    ProgramMissing,

    /// <summary>The key is missing.</summary>
    KeyMissing,

    /// <summary>The configuration is wrong.</summary>
    ConfigurationWrong,

    /// <summary>
    /// This tool itself runs elevated, as root or an administrator: no agent starts while it does, for every rule of the
    /// agents' policy assumes a user's powers.
    /// </summary>
    Elevated,
}

/// <summary>
/// What one model that served a run did: which model, from which turn. One entry unless a fallback was taken, and then
/// one for each model that served, in order.
/// </summary>
/// <param name="Model">The model.</param>
/// <param name="FromTurn">The turn it began serving on, from one, counted as the run's turns are (<see cref="AgentRunResult.Turns"/>).</param>
public sealed record AgentServedModel(string Model, int FromTurn);

/// <summary>
/// What a run's usage cost, in United States dollars, with where each number is from, kept side by side as
/// <c>cost.reported</c> and <c>cost.counted</c>: what the client said the launch cost, where it says (Claude Code's
/// <c>total_cost_usd</c>), and what this tool counted at the configuration's prices - or, where it could not count it,
/// why: the price that was missing, or a request left before its provider said what it used, for a cost nothing counted
/// is unknown and never zero.
/// </summary>
/// <param name="Reported">What the client said the run cost; null where the client says nothing of it, as the two APIs do.</param>
/// <param name="Counted">What this tool counted at the configuration's prices; null where a price it needed was missing.</param>
/// <param name="MissingPrice">
/// Why the cost could not be counted: the price that was missing - the model and the key to fill - or a request left
/// before its provider said what it used; null where it was counted.
/// </param>
public sealed record AgentCost(decimal? Reported = null, decimal? Counted = null, string? MissingPrice = null)
{
    /// <summary>
    /// The run's cost: the client's own number where it reports one, for it holds what the stream does not show as the
    /// agent's; the counted one where it does not; null where neither is known.
    /// </summary>
    [JsonIgnore]
    public decimal? Usd => Reported ?? Counted;

    /// <summary>
    /// What two parts of a run cost together - two entries of a step's walk, two turns of a side-task, two requests of one
    /// key and model: the counted cost summed where both parts were counted, else unknown, for a part this tool could not
    /// count leaves the whole uncounted - a missed price or a client that only reports alike; the reported one summed
    /// where either part reports, a part that reports none adding what this tool counted of it, and unknown where a
    /// part's own is known by neither; the first reason a cost could not be counted kept. Null where neither part says or
    /// counts anything.
    /// </summary>
    /// <param name="first">The first part's cost; null where nothing said or counted it.</param>
    /// <param name="second">The second part's cost; null where nothing said or counted it.</param>
    /// <param name="pricedAt">The models the parts were counted at, as a refusal of a sum past a decimal's range names them (<see cref="AgentPrices.Plus"/>).</param>
    /// <exception cref="Results.HarnessException">Where a sum is past a decimal's range: refused by the one rule of a cost's range.</exception>
    public static AgentCost? Sum(AgentCost? first, AgentCost? second, Func<string> pricedAt)
    {
        if (first is null || second is null)
        {
            return first ?? second;
        }

        var counted = first.Counted is { } one && second.Counted is { } other ? AgentPrices.Plus(one, other, "what the parts of a run cost together", pricedAt) : (decimal?)null;
        var reported = first.Reported is null && second.Reported is null
            ? null
            : first.Usd is { } said && second.Usd is { } more ? AgentPrices.Plus(said, more, "what the parts of a run cost together", pricedAt) : (decimal?)null;

        return new AgentCost(reported, counted, first.MissingPrice ?? second.MissingPrice);
    }

    /// <summary>The cost of a part that used something nothing said or counted: unknown by both, never zero.</summary>
    public static AgentCost Unknown { get; } = new();
}

/// <summary>
/// One part of what a run used: a model's, on the key it was signed with - the parts a run moves through inside its
/// client, a model's next key after a refused or limited one among them - with what that part cost.
/// </summary>
/// <param name="Model">The model.</param>
/// <param name="Usage">What it used.</param>
/// <param name="Key">The key its requests were signed with, by its name and never its value; null for a login, or where the client names none.</param>
/// <param name="Cost">What the part cost, and where each number is from; null where nothing said or counted it.</param>
public sealed record AgentModelUsage(string Model, AgentUsage Usage, string? Key = null, AgentCost? Cost = null);

/// <summary>What a run used: in all, and for each model that served it.</summary>
/// <param name="Total">The whole of it.</param>
/// <param name="PerModel">Each model's part, on its key, in the order they served.</param>
/// <param name="Cost">What it cost, and where each number is from; null where nothing has said or counted it.</param>
public sealed record AgentUsageReport(AgentUsage Total, IReadOnlyList<AgentModelUsage> PerModel, AgentCost? Cost = null)
{
    /// <summary>
    /// What two parts of a run used together - the one fold of usage over parts, every walk of a step's entries and every
    /// side-task's turns folded by it: the totals added, each model's part kept in the order the parts served, and what
    /// they cost by <see cref="AgentCost.Sum"/> - a part that used something with no cost said or counted of it leaving
    /// the whole's unknown (<see cref="AgentCost.Unknown"/>), never left out of it. Null where neither part says anything.
    /// </summary>
    /// <param name="first">What the first part used; null where nothing said it.</param>
    /// <param name="second">What the second part used; null where nothing said it.</param>
    public static AgentUsageReport? Sum(AgentUsageReport? first, AgentUsageReport? second)
        => first is null || second is null
            ? first ?? second
            : new(first.Total.Plus(second.Total), [.. first.PerModel, .. second.PerModel], AgentCost.Sum(CostOf(first), CostOf(second), () => ModelsOf(first, second)));

    /// <summary>The models two parts were served by, each once in the order they served, as a refusal of their sum names them.</summary>
    private static string ModelsOf(AgentUsageReport first, AgentUsageReport second)
        => string.Join(", ", first.PerModel.Concat(second.PerModel).Select(part => part.Model).Distinct(StringComparer.Ordinal).Select(model => AgentPrices.PricedAt(null, model, [])));

    /// <summary>
    /// A part's cost as the fold reads it: its own, unknown where it used something and nothing said or counted it, and
    /// nothing where it used nothing and no number was said or counted of it - a launch that never began its work leaves
    /// no cost to know, so it never makes the whole's unknown. A part that says why its cost could not be counted - a
    /// price missing, a request left before its provider said what it used - is unknown, whatever it was seen to use.
    /// </summary>
    private static AgentCost? CostOf(AgentUsageReport part)
        => part.Total == AgentUsage.None && part.Cost is not { Reported: not null } and not { Counted: not null } and not { MissingPrice: not null }
            ? null
            : part.Cost ?? AgentCost.Unknown;
}

/// <summary>
/// An account at its limit: what a request is billed to - a provider's key, or a client's login - has no more to give
/// for now, as the provider said it.
/// </summary>
/// <param name="BalanceSpent">Whether what is spent is its balance or its included usage, which time alone does not give back.</param>
/// <param name="Lifts">When the limit lifts, where the provider says; null where it does not.</param>
/// <param name="Key">The key whose limit it is, by its name and never its value; null for a client's login.</param>
/// <param name="Model">
/// The model whose limit on that key it is - a rate limit is a model's on a key - where the limit is no other model's;
/// null where it is the key's whole, every model it signs: its balance, its plan.
/// </param>
public sealed record AgentAccountLimit(bool BalanceSpent, DateTimeOffset? Lifts = null, string? Key = null, string? Model = null);

/// <summary>
/// What a declined request leaves the step's next model, where the provider gives it: a token the same request sent
/// again on that model carries, so what the declined one had cached is billed as read rather than written again.
/// </summary>
/// <param name="Token">The provider's token, opaque, good for minutes.</param>
/// <param name="PrefillClaim">Whether the request sent again may carry what the declined answer wrote, for the next model to go on from.</param>
public sealed record AgentFallbackCredit(string Token, bool PrefillClaim);

/// <summary>The agent's answer to the handoff turn, or why there is none.</summary>
/// <param name="Answer">The answer, masked; null where the agent gave none.</param>
/// <param name="WhyNone">Why there is none; null where it answered.</param>
/// <param name="FromRefused">Whether it was taken from the notes of an answer the client refused by the step's schema.</param>
public sealed record AgentHandoff(string? Answer = null, string? WhyNone = null, bool FromRefused = false)
{
    /// <summary>There is an answer.</summary>
    public bool Answered => Answer is not null;
}

/// <summary>
/// How a step's run ended, and everything it knows beyond its text: what it wrote, what it used, what it asked, and
/// what it left for whoever goes on.
/// </summary>
/// <param name="Status">How it ended.</param>
/// <param name="NotStartedBecause">Why, where it never began; null otherwise.</param>
/// <param name="FinalText">The agent's answer as text.</param>
/// <param name="StructuredOutput">Its answer against the schema, where one was named and it read; null otherwise.</param>
/// <param name="Notes">
/// What the agent left for whoever goes on, masked: the notes of an answer's envelope, where the run answered in one; null
/// otherwise - a run that did not reach its answer leaves none, and its handoff stands in their place.
/// </param>
/// <param name="Session">The session the run worked as, where the client names one.</param>
/// <param name="Model">The model the step asked for.</param>
/// <param name="Usage">What it used and what that cost.</param>
/// <param name="Turns">
/// How many turns it took: the model's answers, one response each - what re-reads the conversation and what the step's
/// <c>maxTurns</c> bounds - on every client alike: an API client's turns, and on Claude Code each assistant message of every
/// launch of the run, as Claude Code counts the turns its <c>--max-turns</c> holds, never the engine's messages to it.
/// </param>
/// <param name="ToolCalls">How many tool calls it made.</param>
/// <param name="Duration">How long it ran.</param>
/// <param name="Denials">How many permissions it was denied.</param>
/// <param name="FilesWritten">How many files it wrote or removed, one written twice counted twice; which they are is <see cref="Written"/>.</param>
/// <param name="WebRequests">How many searches and fetches it asked the web for.</param>
/// <param name="Compactions">How many times its conversation was compacted.</param>
/// <param name="Retries">How many failures were retried.</param>
/// <param name="Handoff">Its answer to the handoff turn, masked, or why there is none; null where none was asked.</param>
/// <param name="Error">Why it failed, where it did; masked.</param>
public sealed record AgentRunResult(
    AgentRunStatus Status,
    AgentNotStartedBecause? NotStartedBecause = null,
    string? FinalText = null,
    string? StructuredOutput = null,
    string? Notes = null,
    string? Session = null,
    string? Model = null,
    AgentUsageReport? Usage = null,
    int Turns = 0,
    int ToolCalls = 0,
    TimeSpan Duration = default,
    int Denials = 0,
    int FilesWritten = 0,
    int WebRequests = 0,
    int Compactions = 0,
    int Retries = 0,
    AgentHandoff? Handoff = null,
    string? Error = null)
{
    /// <summary>What it assumed where a person could have told it, masked, as its answer said it; empty where it assumed nothing.</summary>
    public IReadOnlyList<AgentAssumption> Assumptions { get; init; } = [];

    /// <summary>What it asks the person, where the step may ask and it did; empty where it asked nothing.</summary>
    public IReadOnlyList<AgentQuestion> Questions { get; init; } = [];

    /// <summary>Each model that served it, and from which turn; empty where none did.</summary>
    public IReadOnlyList<AgentServedModel> Served { get; init; } = [];

    /// <summary>
    /// The files it wrote and read, each once and in ordinal order, on every client alike; always filled, empty where it
    /// touched none.
    /// </summary>
    public IReadOnlyList<string> Files { get; init; } = [];

    /// <summary>
    /// The files it wrote, each once and in ordinal order - those among <see cref="Files"/> a call created, changed, moved
    /// or deleted, a directory moved or deleted whole by its own path - and never one it only read; always filled, empty
    /// where it wrote none. How many files that was is <see cref="FilesWritten"/>, which counts every write of one.
    /// </summary>
    public IReadOnlyList<string> Written { get; init; } = [];

    /// <summary>
    /// The keys the provider refused while it ran, by their names and never their values, in the order they were met:
    /// each passed over for the rest of the run, which the engine records. Empty where none was refused.
    /// </summary>
    public IReadOnlyList<string> KeysRefused { get; init; } = [];

    /// <summary>
    /// A session file a launch left all the same, told to keep none, which the client removed - its own launch's, named
    /// by the session id the client chose, and nothing else; empty where none was left.
    /// </summary>
    public IReadOnlyList<string> SessionFilesRemoved { get; init; } = [];

    /// <summary>
    /// How many of the messages a chat's run was given - its prompt first, then each posted to it, in order - are settled:
    /// answered by a turn of the agent's, taken by a turn the chat's interrupt cut, or dropped by that interrupt, which the
    /// person is told to send again. A message written and never taken, or taken by a turn that ended without answering,
    /// is not among them, and is the chat's to send again. Null for every run but a chat's, and where the client does not
    /// count them.
    /// </summary>
    public int? MessagesAnswered { get; init; }

    /// <summary>
    /// The order a chat goes on by, where its run ended on what moves a step on to its next entry - a decline, a limit, a
    /// refused key, a failure, or a first entry a move had brought it to that could not be started: the entry the walk
    /// would have moved to first, each entry after it marked as the walk would pass it over, its key refused or a limit
    /// the run met covering it, and the move that brought the chat there. A chat's run is never moved inside the runner,
    /// for a launch begun there would answer the run's first message again and lose every line its channel had given the
    /// one before; the chat goes on there itself, from the conversation so far with the lines no turn answered. Null for
    /// every other run, and where no entry is left. Never written to a record: its entries hold their keys.
    /// </summary>
    [JsonIgnore]
    public AgentGoingOn? GoesOnBy { get; init; }

    /// <summary>
    /// Whether the run ended at its last turn's own end: its ending was read from that turn's result, or nothing happened
    /// after that turn but the run's messages ending. False where it ended anywhere else - its program gone between two
    /// turns or in the middle of one, a bound passed, a stop - so the turn before keeps its own ending, never the run's.
    /// Said by a client that holds a launch open (Claude Code); false for every other.
    /// </summary>
    [JsonIgnore]
    public bool EndedWithItsLastTurn { get; init; }

    /// <summary>
    /// The run's messages that reached the agent of the conversation the run ended in, in the order taken
    /// (<see cref="AgentMessageTaking.Reached"/>), and by the session they were stored in (<see cref="Session"/>): handed to
    /// whoever goes on after the run, which gives them back (<see cref="AgentMessages.GiveBack"/>) wherever it does not go on
    /// in that session - a new conversation of a retry, another model or a key moved on, which begins with the step's prompt,
    /// or a stored one handed that never held them - for its agent never saw them. Empty where none reached it, and for a
    /// chat, whose lines are its own to count: set empty by the client at a chat's result.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<AgentMessage> Reached { get; init; } = [];

    /// <summary>
    /// The account's limit, where the run ended on one (<see cref="AgentRunStatus.RateLimited"/>): whether its balance or
    /// included usage is spent, and when it lifts where the provider says. Null for every other ending.
    /// </summary>
    public AgentAccountLimit? Limit { get; init; }

    /// <summary>What a declined request was of, where the run ended <see cref="AgentRunStatus.Refused"/> and the provider names it.</summary>
    public string? DeclinedFor { get; init; }

    /// <summary>
    /// The credit a declined request left for the step's next model, where the run ended <see cref="AgentRunStatus.Refused"/>
    /// and the provider gave one: what the engine's fallback sends the same request again with.
    /// </summary>
    public AgentFallbackCredit? Credit { get; init; }

    /// <summary>
    /// What the end of a child the client started could not reach or end, and why - its container, a process of its tree a
    /// stop could not end - one entry for each child whose end missed some of what it was to end, for what that child
    /// started may still run. Empty where every child was ended whole.
    /// </summary>
    public IReadOnlyList<string> Uncontained { get; init; } = [];

    /// <summary>
    /// The operating system's isolation a process of the launch's agent ran under, where an attempt started one - the mode,
    /// and the mechanism the engine decided and its version, or why there was none - and else that none was needed
    /// (<see cref="Isolation.LaunchIsolation.RecordFor"/>). Null where none was decided, and not written then.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Isolation.AgentIsolationRecord? Isolation { get; init; }

    /// <summary>
    /// The provider's service failed past the client's own tries - unreachable, down, or refusing the account - which is
    /// the provider's state and no model's answer: the run is neither retried on its model nor moved to another, for
    /// every model of the step is reached through the same service. False for every other failure, and written only
    /// where it is true.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ServiceFailed { get; init; }

    /// <summary>
    /// What a stop of the run's work left of its making and could not take away, and why, as one clause, masked - a call of
    /// its tools a stop ended, its copy left (<see cref="StoppedLeavingException.Said"/>, read by
    /// <see cref="StoppedLeavingException.SaidOf"/>): said in <see cref="Error"/> after the run's own words
    /// (<see cref="StoppedLeavingException.Told(string, string?)"/>), and kept apart from them so an end that takes the
    /// error's place says it once - a run failed after the fact (<see cref="FailedFor"/>), a step a stop drained. Null where no
    /// stop left anything; also where the run says no error and its stream says what a stop left instead - a run that
    /// completed, handed off or asked, its launch's end saying it in a notice - and for a call Claude Code cancelled, whose
    /// leftover its notice says however the run ended; and, of a walk's result, for what the launches it went on past left,
    /// the one whose ending stands because none after it could start among them, which <see cref="EarlierLeft"/> carries.
    /// Written only where it is not null.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? StopLeft { get; init; }

    /// <summary>
    /// What a stop of each launch the step's walk went on past left - one it tried again, or moved from to the order's next
    /// entry - as one clause, in the order they ended, masked (<see cref="StopLeft"/> of each): each said once where the walk
    /// went on past it - the retry's cause (<see cref="WaitingToRetry"/>), the move (<see cref="FallbackStarted.Left"/>) -
    /// and carried here, whatever the launch after it answered, so whoever reads how the run ended holds everything its
    /// launches left; never said again in <see cref="Error"/>, which says the last launch's own - nor where that launch's
    /// ending is the run's after all, the launch tried again or moved to never started and none left
    /// (<see cref="LeftSaid"/>). The same of a side-task message's tries, the line of each wait saying them
    /// (<see cref="AgentRunTotals"/>). Null where none left anything, and for one launch's own result; written only where
    /// one did.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EarlierLeft { get; init; }

    /// <summary>
    /// The model the last launch of the run stood on as it ended, as the walk that began it says it - the entry it was begun
    /// on, or the one its client said it moved to last inside its own run - whether that model served anything or not: a
    /// launch that failed at its first request is on it all the same, and none of <see cref="Served"/> names it - but for one
    /// moved to that its provider does not serve, which leaves the run on the model it moved from. An ending no
    /// launch made - a pause between two launches, an interrupt before one, an entry that could not be started - leaves the
    /// last launch's. Null for one launch's own result and where no launch was begun; written only where one was.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LastModel { get; init; }

    /// <summary>
    /// The model the run ended on: the one its last launch stood on (<see cref="LastModel"/>), for a run that moved ends on
    /// the model it moved to - never the one it moved from, whatever the launch after the move came to, but where the
    /// provider does not serve the one moved to inside a launch, which leaves the run on the model moved from; of one launch's own
    /// result the last of those that served it (<see cref="Served"/>), else the model it was asked for; null where it names
    /// none.
    /// </summary>
    [JsonIgnore]
    public string? EndedOn => LastModel ?? (Served is [.., var last] ? last.Model : Model);

    /// <summary>
    /// The run's error in its own words, apart from what its stop left (<see cref="StopLeft"/>), which <see cref="Error"/>
    /// says after them (<see cref="StoppedLeavingException.Apart"/>); null where it says no error.
    /// </summary>
    [JsonIgnore]
    public string? ErrorApart => Error is { } error ? StoppedLeavingException.Apart(error, StopLeft) : null;

    /// <summary>
    /// This run as it ended, what its stop left said already where its runner went on past it - a walk's retry or move, the
    /// wait before a side-task's next try - so an ending that stands after all never says it again: its error in its own
    /// words (<see cref="ErrorApart"/>), and the leftover after those its earlier launches left
    /// (<see cref="EarlierLeft"/>) in place of its own (<see cref="StopLeft"/>). As it is where its stop left nothing.
    /// </summary>
    public AgentRunResult LeftSaid()
        => StopLeft is { } left
            ? this with { Error = ErrorApart, StopLeft = null, EarlierLeft = StoppedLeavingException.Joined(EarlierLeft, left) }
            : this;

    /// <summary>
    /// What is wrong with this result, as its own fields say it; null when nothing is. Each field that only one ending
    /// carries is held to it - why it never began to <see cref="AgentRunStatus.NotStarted"/>, an account's limit to
    /// <see cref="AgentRunStatus.RateLimited"/>, what a declined request was of to <see cref="AgentRunStatus.Refused"/>, an
    /// answer read against its schema to <see cref="AgentRunStatus.Completed"/>, a handoff to
    /// <see cref="AgentRunStatus.HandedOff"/> and <see cref="AgentRunStatus.ContextHandedOff"/>, questions to <see cref="AgentRunStatus.Asked"/> - and each ending that
    /// carries one says it, and notes and assumptions to an answer that read - <see cref="AgentRunStatus.Completed"/> or
    /// <see cref="AgentRunStatus.Asked"/>; a run that completed says no error, no count is below naught, every list is
    /// written, none holds a null, and each assumption and question holds together by its record's own rule
    /// (<see cref="AgentAssumption.Problems"/>, <see cref="AgentQuestion.Problems"/>).
    /// </summary>
    public string? Problem()
    {
        var lists = new (string Name, string Item, IEnumerable<object?>? List)[]
        {
            ("assumptions", "an assumption", Assumptions), ("questions", "a question", Questions), ("served", "a model that served it", Served),
            ("files", "a file", Files), ("written", "a file it wrote", Written), ("keysRefused", "a key refused", KeysRefused), ("sessionFilesRemoved", "a session file removed", SessionFilesRemoved),
            ("uncontained", "an uncontained child", Uncontained),
        };

        var counts = new (string Name, int Count)[]
        {
            ("turns", Turns), ("toolCalls", ToolCalls), ("denials", Denials), ("filesWritten", FilesWritten),
            ("webRequests", WebRequests), ("compactions", Compactions), ("retries", Retries),
        };

        return !Enum.IsDefined(Status) ? $"its status {(int)Status} is no ending a run has"
            : lists.FirstOrDefault(list => list.List is null) is { Name: { } unwritten } ? $"its {unwritten} is null, and that list is always written"
            : lists.FirstOrDefault(list => list.List!.Any(item => item is null)) is { Item: { } nulled } ? $"it names {nulled} as null"
            : counts.FirstOrDefault(count => count.Count < 0) is { Name: { } below } named ? $"its {below} is {named.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)}, and a count is never below naught"
            : Duration < TimeSpan.Zero ? $"its duration is {Duration}, and a run never ran for less than naught"
            : Status == AgentRunStatus.NotStarted && NotStartedBecause is null ? "it never began, and says not why"
            : Status != AgentRunStatus.NotStarted && NotStartedBecause is not null ? $"it ended {Status}, and says why it never began"
            : NotStartedBecause is { } because && !Enum.IsDefined(because) ? $"why it never began, {(int)because}, is no reason a run never begins"
            : Status == AgentRunStatus.RateLimited && Limit is null ? "it ended RateLimited, and names no account's limit"
            : Status != AgentRunStatus.RateLimited && Limit is not null ? $"it ended {Status}, and names an account's limit, which only a run that ended RateLimited does"
            : Status != AgentRunStatus.Refused && DeclinedFor is not null ? $"it ended {Status}, and names what a declined request was of, which only a run that ended Refused does"
            : Status != AgentRunStatus.Refused && Credit is not null ? $"it ended {Status}, and holds a declined request's credit, which only a run that ended Refused does"
            : Status != AgentRunStatus.Completed && StructuredOutput is not null ? $"it ended {Status}, and holds an answer read against its schema, which only a run that completed does"
            : Status is AgentRunStatus.HandedOff or AgentRunStatus.ContextHandedOff && Handoff is null ? $"it ended {Status}, and says not whether its agent answered the handoff"
            : Status is not (AgentRunStatus.HandedOff or AgentRunStatus.ContextHandedOff) && Handoff is not null ? $"it ended {Status}, and holds a handoff, which only a run that handed off does"
            : Handoff is { Answer: not null, WhyNone: not null } ? "its handoff holds both an answer and why there is none, and it holds one of them"
            : Handoff is { Answer: null, WhyNone: null } ? "its handoff holds neither an answer nor why there is none, and it holds one of them"
            : Status == AgentRunStatus.Asked && Questions.Count == 0 ? "it ended Asked, and asks nothing"
            : Status != AgentRunStatus.Asked && Questions.Count > 0 ? $"it ended {Status}, and asks the person, which only a run that ended Asked does"
            : Status is not (AgentRunStatus.Completed or AgentRunStatus.Asked) && Notes is not null ? $"it ended {Status}, and holds notes, which only a run whose answer read does"
            : Status is not (AgentRunStatus.Completed or AgentRunStatus.Asked) && Assumptions.Count > 0 ? $"it ended {Status}, and holds assumptions, which only a run whose answer read does"
            : AgentAssumption.ProblemIn(Assumptions) is { } assumed ? $"its {assumed}"
            : AgentQuestion.ProblemIn(Questions) is { } asked ? $"its {asked}"
            : Status == AgentRunStatus.Completed && Error is not null ? "it completed, and says why it failed"
            : StopLeft is { } left && !StoppedLeavingException.Tells(Error, left) ? "it holds what a stop of its work left, and its error says it not"
            : Status is not (AgentRunStatus.Failed or AgentRunStatus.Stalled) && ServiceFailed ? $"it ended {Status}, and says the provider's service failed, which only a run that ended Failed or Stalled does"
            : Served.FirstOrDefault(served => served.FromTurn < 1) is { } early ? $"it names '{early.Model}' as serving from turn {early.FromTurn.ToString(System.Globalization.CultureInfo.InvariantCulture)}, and turns are counted from one"
            : null;
    }

    /// <summary>
    /// This run as one that failed for <paramref name="error"/>: what only another ending carries - why it never began, an
    /// account's limit, what a declined request was of and its credit, an answer read against its schema, its notes, what it
    /// assumed, its questions, its handoff -
    /// is not a failed run's, and goes; what it did and what it used stay, and what a stop of it left
    /// (<see cref="StopLeft"/>) is said after the new error, never dropped with the error it replaces.
    /// </summary>
    /// <param name="error">Why it failed, masked.</param>
    public AgentRunResult FailedFor(string error)
        => this with
        {
            Status = AgentRunStatus.Failed,
            NotStartedBecause = null,
            StructuredOutput = null,
            Notes = null,
            Handoff = null,
            Assumptions = [],
            Questions = [],
            Limit = null,
            DeclinedFor = null,
            Credit = null,
            Error = StoppedLeavingException.Told(error, StopLeft),
        };

    /// <summary>
    /// The exit code the run command answers for a step whose agent asked the person and produced no output: its own
    /// per-command code, which the run command's slice wires.
    /// </summary>
    public const int AskedExitCode = 1;

    /// <summary>
    /// The result as a command's outcome: the exit code its status table gives, over a line that says how the run ended.
    /// </summary>
    /// <remarks>
    /// The line is the result's own terse one - status, turns, the model it ended on - because the result is data a
    /// front end reads, not text a person was meant to; the run command's own lines come with it.
    /// </remarks>
    public CommandOutcome ToOutcome()
    {
        var on = EndedOn ?? "no model";

        var line = $"{Status} after {Turns} turn{(Turns == 1 ? string.Empty : "s")} on {on}"
            + (Status == AgentRunStatus.Completed || Error is null ? string.Empty : $": {Error}");

        return Status switch
        {
            AgentRunStatus.Completed => CommandOutcome.Ok(line),
            AgentRunStatus.Asked => CommandOutcome.Failed(AskedExitCode, line),
            AgentRunStatus.Cancelled or AgentRunStatus.HandedOff => CommandOutcome.Failed(HarnessExit.Cancelled, line),
            AgentRunStatus.NotStarted => CommandOutcome.Failed(
                NotStartedBecause switch
                {
                    AgentNotStartedBecause.ProgramMissing => HarnessExit.ToolMissing,
                    AgentNotStartedBecause.KeyMissing or AgentNotStartedBecause.Elevated => HarnessExit.Refused,
                    _ => HarnessExit.ConfigInvalid,
                },
                line),
            AgentRunStatus.Stalled or AgentRunStatus.TimedOut or AgentRunStatus.RateLimited => CommandOutcome.Failed(HarnessExit.Incomplete, line),
            _ => CommandOutcome.Failed(HarnessExit.CommandFailed, line),
        };
    }
}

/// <summary>A move of a walk's: the entry it moved from and why, as its record says it.</summary>
/// <param name="From">The entry it moved from: the one that served last.</param>
/// <param name="Why">Why it moved.</param>
public sealed record AgentMove(AgentRunEntry From, string Why);

/// <summary>
/// The order a chat goes on by, handed back by the run that ended it (<see cref="AgentRunResult.GoesOnBy"/>): the entry
/// to go on from first, and the entries after it; and the move that brought it there, which the next run's walk goes on
/// from (<see cref="AgentStepRequest.Moved"/>).
/// </summary>
/// <param name="Order">The order, the entry to go on from first.</param>
/// <param name="Moved">The move that brought the chat to its first entry.</param>
public sealed record AgentGoingOn(IReadOnlyList<AgentRunEntry> Order, AgentMove Moved);
