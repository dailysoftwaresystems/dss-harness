using System.Text.Json.Serialization;
using DssHarness.Core.Execution;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Core.Agents;

/// <summary>
/// One thing that happened while an agent worked a step, typed: what every client's wire becomes, in this tool's own
/// form and no provider's. Numbered by the pump that delivers it, never by its maker, and stamped when it was.
/// </summary>
/// <remarks>
/// <para>
/// The deltas (<see cref="TextDelta"/>, <see cref="ThinkingDelta"/>, <see cref="ToolCallInputDelta"/>) are what a
/// front end shows while a message is being written; the whole message that follows them holds everything they held,
/// so nothing is lost by a keeper of records leaving them out - which the stored stream does.
/// </para>
/// <para>
/// A member that may be absent is one whose parameter has a default: a line is written without its null members and read
/// back by the options that refuse a member the type needs and the line leaves out, so a nullable member with no default
/// would make the line it was null in unreadable.
/// </para>
/// <para>
/// Each member that carries text a person or a model wrote carries it whole: a record read "as best it can be" is how
/// a continuation ends up carrying the wrong words. Where text is kept it is masked by the keeper, never here.
/// </para>
/// </remarks>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(SessionStarted), "sessionStarted")]
[JsonDerivedType(typeof(MessageSent), "messageSent")]
[JsonDerivedType(typeof(MessageTaken), "messageTaken")]
[JsonDerivedType(typeof(MessagesDropped), "messagesDropped")]
[JsonDerivedType(typeof(TurnStarted), "turnStarted")]
[JsonDerivedType(typeof(TurnFinished), "turnFinished")]
[JsonDerivedType(typeof(TextDelta), "textDelta")]
[JsonDerivedType(typeof(ThinkingDelta), "thinkingDelta")]
[JsonDerivedType(typeof(AssistantMessage), "assistantMessage")]
[JsonDerivedType(typeof(ToolCallStarted), "toolCallStarted")]
[JsonDerivedType(typeof(ToolCallInputDelta), "toolCallInputDelta")]
[JsonDerivedType(typeof(ToolCallProgressed), "toolCallProgressed")]
[JsonDerivedType(typeof(ToolCallFinished), "toolCallFinished")]
[JsonDerivedType(typeof(PermissionDenied), "permissionDenied")]
[JsonDerivedType(typeof(WebRequested), "webRequested")]
[JsonDerivedType(typeof(UsageReported), "usageReported")]
[JsonDerivedType(typeof(ContextFill), "contextFill")]
[JsonDerivedType(typeof(WaitingToRetry), "waitingToRetry")]
[JsonDerivedType(typeof(TurnRestarted), "turnRestarted")]
[JsonDerivedType(typeof(FallbackStarted), "fallbackStarted")]
[JsonDerivedType(typeof(FallbackPassedOver), "fallbackPassedOver")]
[JsonDerivedType(typeof(LaunchLeft), "launchLeft")]
[JsonDerivedType(typeof(OutputRepair), "outputRepair")]
[JsonDerivedType(typeof(OutputCorrection), "outputCorrection")]
[JsonDerivedType(typeof(Compacted), "compacted")]
[JsonDerivedType(typeof(HandoffAsked), "handoffAsked")]
[JsonDerivedType(typeof(HandoffAnswered), "handoffAnswered")]
[JsonDerivedType(typeof(PersonAsked), "personAsked")]
[JsonDerivedType(typeof(PersonAnswered), "personAnswered")]
[JsonDerivedType(typeof(Notice), "notice")]
[JsonDerivedType(typeof(RunStarted), "runStarted")]
[JsonDerivedType(typeof(RunFinished), "runFinished")]
public abstract record AgentEvent
{
    /// <summary>When the event was published.</summary>
    public DateTimeOffset At { get; init; }

    /// <summary>Where this event falls among the events of its run: assigned by the pump, never by its maker.</summary>
    public long Seq { get; init; }
}

/// <summary>
/// Where a launch's credential came from, as the first event names it: a variable of the key slot's file, or the
/// person's login. A value is never named.
/// </summary>
/// <param name="Kind">Which of the two: <c>EnvFile</c> or <c>Login</c>.</param>
/// <param name="Variable">The variable's name, where the kind is <c>EnvFile</c>; null where it is <c>Login</c>.</param>
public sealed record AgentCredentialSource(string Kind, string? Variable = null)
{
    /// <summary>The credential was a variable of the key slot's file.</summary>
    public const string EnvironmentFile = "EnvFile";

    /// <summary>The credential was the person's login.</summary>
    public const string Login = "Login";
}

/// <summary>Which of the messages the engine gives an agent while it works, as <see cref="MessageSent"/> names it.</summary>
public enum AgentMessageKind
{
    /// <summary>The first prompt of the run.</summary>
    FirstPrompt,

    /// <summary>A repair: the output's schema problems sent back - or, of an output that reads, what a step that reads it finds wrong.</summary>
    Repair,

    /// <summary>The handoff turn's question.</summary>
    HandoffQuestion,

    /// <summary>A note that no tool runs now.</summary>
    ToolsOffNote,

    /// <summary>What a plan update changes for its work.</summary>
    PlanUpdate,

    /// <summary>A note about the code the agent works on: another work item's agent's, or a person's.</summary>
    Note,

    /// <summary>A nudge to go on with an answer the provider cut off at its length.</summary>
    Continue,

    /// <summary>
    /// The step's envelope said in words: after the first message where the provider holds no schema or refused it as one on
    /// the run's model earlier in the client's life, or once it refused it as one, or once the model's answer matched nothing
    /// of it.
    /// </summary>
    EnvelopeInWords,

    /// <summary>An effort change told in the conversation: the step goes on at another level.</summary>
    Effort,

    /// <summary>A person's later message in a chat whose launch is held open for it: a side-task's next line.</summary>
    ChatMessage,
}

/// <summary>Who ran a tool call, as the call's events name it.</summary>
public enum AgentToolRunner
{
    /// <summary>Claude Code's own tool.</summary>
    ClaudeCode,

    /// <summary>The provider's server.</summary>
    Provider,

    /// <summary>This harness.</summary>
    Harness,
}

/// <summary>Where the rule that denied a permission came from.</summary>
public enum AgentPermissionSource
{
    /// <summary>This tool's built-in rules.</summary>
    Builtin,

    /// <summary>The repository's configuration.</summary>
    Config,

    /// <summary>The agent's own definition.</summary>
    Agent,

    /// <summary>Claude Code's own guard.</summary>
    ClaudeCode,
}

/// <summary>What a turn or a run used, as reported or counted: tokens and searches, never money.</summary>
/// <param name="InputTokens">Input tokens not read from a cache and written to none.</param>
/// <param name="OutputTokens">Output tokens.</param>
/// <param name="CacheReadTokens">Tokens read from the provider's cache.</param>
/// <param name="CacheWriteTokens">Tokens written to the provider's cache to be kept five minutes - all of them where the provider bills cache writes alike.</param>
/// <param name="CacheWrite1hTokens">Tokens written to the provider's cache to be kept an hour, where it bills them apart: the Claude API's <c>cache_creation.ephemeral_1h_input_tokens</c>.</param>
/// <param name="Searches">The searches the provider ran.</param>
public sealed record AgentUsage(long InputTokens, long OutputTokens, long CacheReadTokens, long CacheWriteTokens, long CacheWrite1hTokens, long Searches)
{
    /// <summary>Nothing used.</summary>
    public static AgentUsage None { get; } = new(0, 0, 0, 0, 0, 0);

    /// <summary>
    /// Every token the usage holds - input, the cache's writes of both lifetimes and its reads, and output - as a run's
    /// budget and an asking's spend count them: each kind is billed, so none is left out.
    /// </summary>
    [JsonIgnore]
    public long AllTokens => InputTokens + CacheWriteTokens + CacheWrite1hTokens + CacheReadTokens + OutputTokens;

    /// <summary><paramref name="other"/> added to this, member by member.</summary>
    /// <param name="other">Another usage.</param>
    public AgentUsage Plus(AgentUsage other)
        => new(
            InputTokens + other.InputTokens,
            OutputTokens + other.OutputTokens,
            CacheReadTokens + other.CacheReadTokens,
            CacheWriteTokens + other.CacheWriteTokens,
            CacheWrite1hTokens + other.CacheWrite1hTokens,
            Searches + other.Searches);

    /// <summary>The larger of this and <paramref name="other"/>, member by member: of two counts of the same work, each kind as the one that says more of it.</summary>
    /// <param name="other">Another count of the same work.</param>
    public AgentUsage Most(AgentUsage other)
        => new(
            Math.Max(InputTokens, other.InputTokens),
            Math.Max(OutputTokens, other.OutputTokens),
            Math.Max(CacheReadTokens, other.CacheReadTokens),
            Math.Max(CacheWriteTokens, other.CacheWriteTokens),
            Math.Max(CacheWrite1hTokens, other.CacheWrite1hTokens),
            Math.Max(Searches, other.Searches));

    /// <summary>
    /// What this says was used past <paramref name="told"/>, member by member, nothing where that told as much: this a sum whose
    /// cache writes are whole, with no lifetime said (<see cref="CacheWriteTokens"/>), <paramref name="told"/> one that says them.
    /// </summary>
    /// <param name="told">What was told of it.</param>
    /// <param name="forAnHour">Whether what it wrote past that is kept for the hour, as what was told says.</param>
    public AgentUsage Past(AgentUsage told, bool forAnHour)
    {
        ArgumentNullException.ThrowIfNull(told);
        var written = Math.Max(0, CacheWriteTokens + CacheWrite1hTokens - told.CacheWriteTokens - told.CacheWrite1hTokens);

        return new(
            Math.Max(0, InputTokens - told.InputTokens),
            Math.Max(0, OutputTokens - told.OutputTokens),
            Math.Max(0, CacheReadTokens - told.CacheReadTokens),
            forAnHour ? 0 : written,
            forAnHour ? written : 0,
            Math.Max(0, Searches - told.Searches));
    }

    /// <summary><paramref name="other"/> taken from this, member by member: a sum with one of the parts it was made of taken out.</summary>
    /// <param name="other">A usage this was made with.</param>
    public AgentUsage Less(AgentUsage other)
        => new(
            InputTokens - other.InputTokens,
            OutputTokens - other.OutputTokens,
            CacheReadTokens - other.CacheReadTokens,
            CacheWriteTokens - other.CacheWriteTokens,
            CacheWrite1hTokens - other.CacheWrite1hTokens,
            Searches - other.Searches);
}

/// <summary>One call an assistant message made, by its id.</summary>
/// <param name="Id">The call's id.</param>
/// <param name="Name">The tool's name.</param>
public sealed record AgentToolCall(string Id, string Name);

/// <summary>
/// One question an agent asks the person or a step's output writes, in the shape every question holds: what is
/// asked, what stands in the way, what was tried, what depends on it, the choices, the one recommended and why.
/// </summary>
/// <param name="Question">What is asked.</param>
/// <param name="Problem">What is open or stands in the way.</param>
/// <param name="Tried">What was looked at or tried before asking.</param>
/// <param name="Means">What depends on the answer.</param>
/// <param name="Options">The choices, at least two, each a sentence that says what it leads to.</param>
/// <param name="Recommended">The one recommended, word for word as it stands among the choices.</param>
/// <param name="Why">Why, by the bar the agent was given.</param>
/// <param name="Type">Whether one thing is done, <see cref="FlowQuestions.YesNo"/>, or how to go on, <see cref="FlowQuestions.How"/>; null reads as how.</param>
/// <param name="Days">What the choice recommended takes, in a person's working days - of a <see cref="FlowQuestions.YesNo"/> question what the yes takes, whichever is recommended -; 0 where it makes no work, null where nothing says.</param>
/// <param name="Workaround">A quick win beside the choices, where a sensible one exists; null where none does.</param>
public sealed record AgentQuestion(
    string Question,
    string Problem,
    string Tried,
    string Means,
    IReadOnlyList<string> Options,
    string Recommended,
    string Why,
    string? Type = null,
    decimal? Days = null,
    AgentWorkaround? Workaround = null)
{
    /// <summary>What <see cref="Days"/> estimates takes, in a person's working days; null where it makes no work, or nothing says.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public decimal? Estimated => Days is > 0 ? Days : null;

    /// <summary>What the choice recommended takes, in a person's working days: the yes's where that is recommended, and none for a no.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public decimal? RecommendedTakes => Type == FlowQuestions.YesNo && Recommended != Options[0] ? null : Estimated;

    /// <summary>The question as a person reads it: what is asked and why, each choice, the one recommended with its estimate - a yes's beside the yes -, and the quick win where one is given - a line each.</summary>
    public IEnumerable<string> Said()
    {
        yield return $"asked: {Question}";
        yield return $"  {Problem}";

        var takes = Estimated is { } days ? $" ({FlowDays.Said(days)})" : string.Empty;

        foreach (var (at, option) in (Options ?? []).Index())
        {
            yield return $"  - {option}{(Type == FlowQuestions.YesNo && at == 0 ? takes : string.Empty)}";
        }

        yield return $"  recommended: '{Recommended}', {Why}{(Type == FlowQuestions.YesNo ? string.Empty : takes)}";

        if (Workaround is { } quick)
        {
            yield return $"  {new FlowQuestionOption(FlowQuestions.Workaround, quick.Does, Days: quick.Days, Leaves: quick.Leaves).Said()}";
        }
    }

    /// <summary>This question with every text of it masked.</summary>
    /// <param name="mask">The run's mask.</param>
    public AgentQuestion MaskedBy(ILineMask mask)
    {
        ArgumentNullException.ThrowIfNull(mask);

        return new(mask.Redact(Question), mask.Redact(Problem), mask.Redact(Tried), mask.Redact(Means), [.. Options.Select(mask.Redact)], mask.Redact(Recommended), mask.Redact(Why), Type, Days, Workaround?.MaskedBy(mask));
    }

    /// <summary>
    /// What is wrong with this question, each problem named by the member it is in as the envelope names it -
    /// <c>options[1]: ...</c>, for the question's own path to go before - and empty where nothing is: every text written, at
    /// least <see cref="AgentEnvelope.FewestOptions"/> options, no two alike, and the one recommended among them, word for
    /// word. The one owner of what no schema says of a question, which the envelope's gate, a run's result and a run's
    /// questions hold it to alike.
    /// </summary>
    public IReadOnlyList<string> Problems()
    {
        // A record read from a file may lack what its type says it holds: what is not there is empty.
        var options = Options ?? [];
        var problems = new List<string>();

        foreach (var (member, text) in new[] { (nameof(Question), Question), (nameof(Problem), Problem), (nameof(Tried), Tried), (nameof(Means), Means) })
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                problems.Add(AgentEnvelope.Empty(member));
            }
        }

        var named = AgentEnvelope.Member(nameof(Options));

        if (options.Count < AgentEnvelope.FewestOptions)
        {
            problems.Add($"{named}: holds {Counted(options.Count)}, and a question offers at least {AgentEnvelope.FewestOptions}");
        }

        for (var at = 0; at < options.Count; at++)
        {
            if (string.IsNullOrWhiteSpace(options[at]))
            {
                problems.Add($"{named}[{at}]: is empty; each option is a sentence that says what it leads to");
            }
            else if (Enumerable.Range(0, at).FirstOrDefault(before => string.Equals(options[before], options[at], StringComparison.Ordinal), -1) is >= 0 and var first)
            {
                problems.Add($"{named}[{at}]: {AgentEnvelope.Quoted(options[at])} stands at {named}[{first}] already; each option is a choice of its own");
            }
        }

        if (string.IsNullOrWhiteSpace(Recommended))
        {
            problems.Add(AgentEnvelope.Empty(nameof(Recommended)));
        }
        else if (!options.Contains(Recommended, StringComparer.Ordinal))
        {
            problems.Add($"{AgentEnvelope.Member(nameof(Recommended))}: {AgentEnvelope.Quoted(Recommended)} is none of the {Counted(options.Count)}; recommend one of them, word for word");
        }

        if (string.IsNullOrWhiteSpace(Why))
        {
            problems.Add(AgentEnvelope.Empty(nameof(Why)));
        }

        var type = AgentEnvelope.Member(nameof(Type));

        if (Type is { } said && !FlowQuestions.Types.Contains(said, StringComparer.Ordinal))
        {
            problems.Add($"{type}: {AgentEnvelope.Quoted(said)} is no type of a question: {string.Join(" or ", FlowQuestions.Types)}");
        }

        if (Type == FlowQuestions.YesNo && !HasAYesAndANo())
        {
            problems.Add($"{named}: a question of the type {FlowQuestions.YesNo} has two, the first beginning with yes and the second with no; one with other choices is of the type {FlowQuestions.How}");
        }

        if (Type == FlowQuestions.YesNo && Workaround is not null)
        {
            problems.Add($"{AgentEnvelope.Member(nameof(Workaround))}: a question of the type {FlowQuestions.YesNo} has none; one with a quick win beside the solution is of the type {FlowQuestions.How}");
        }

        if (Days < 0)
        {
            problems.Add($"{AgentEnvelope.Member(nameof(Days))}: is under 0; say how many of a person's working days {(Type == FlowQuestions.YesNo ? "the yes" : "the choice you recommend")} takes, 0 where it makes no work");
        }

        problems.AddRange((Workaround?.Problems() ?? []).Select(problem => $"{AgentEnvelope.Member(nameof(Workaround))}.{problem}"));

        return problems;
    }

    /// <summary>Whether it is one of the type <see cref="FlowQuestions.YesNo"/>: two choices, a yes and a no, and no quick win beside them.</summary>
    internal bool IsYesOrNo() => HasAYesAndANo() && Workaround is null;

    private bool HasAYesAndANo()
    {
        return Options is { Count: AgentEnvelope.FewestOptions } options && Begins(options[0], FlowQuestions.Yes) && Begins(options[1], FlowQuestions.No);

        static bool Begins(string? option, string word)
            => option is not null
                && option.StartsWith(word, StringComparison.OrdinalIgnoreCase)
                && (option.Length == word.Length || !char.IsLetterOrDigit(option[word.Length]));
    }

    /// <summary>
    /// The first thing wrong with any of <paramref name="questions"/>, said by its place in them - <c>questions[1].why: ...</c>
    /// - or null where every one of them holds together.
    /// </summary>
    /// <param name="questions">The questions, in order.</param>
    /// <param name="shown">Whether a step's output wrote them and a <c>pause</c> step shows them as they stand (<see cref="ProblemsShown"/>).</param>
    public static string? ProblemIn(IReadOnlyList<AgentQuestion?> questions, bool shown = false)
        => AgentEnvelope.ProblemIn(AgentEnvelope.Questions, questions, question => shown ? question.ProblemsShown() : question.Problems());

    /// <summary>
    /// What is wrong with a question a step's output wrote, as the <c>pause</c> step that shows it reads one: it asks nothing,
    /// says no problem, or gives no choice. Whatever else it says - a recommendation outside its choices - is shown as it stands.
    /// </summary>
    private List<string> ProblemsShown()
        => [
            .. string.IsNullOrWhiteSpace(Question) ? [AgentEnvelope.Empty(nameof(Question))] : Array.Empty<string>(),
            .. string.IsNullOrWhiteSpace(Problem) ? [AgentEnvelope.Empty(nameof(Problem))] : Array.Empty<string>(),
            .. (Options ?? []).Count < AgentEnvelope.FewestOptions ? [$"{AgentEnvelope.Member(nameof(Options))}: holds {Counted((Options ?? []).Count)}, and a question offers at least {AgentEnvelope.FewestOptions}"] : Array.Empty<string>(),
        ];

    private static string Counted(int options) => $"{options} option{(options == 1 ? string.Empty : "s")}";
}

/// <summary>A quick win an agent gives beside the choices of its question: a workaround, never what it recommends.</summary>
/// <param name="Does">What it does.</param>
/// <param name="Days">What it takes, in a person's working days.</param>
/// <param name="Leaves">What it leaves unsolved.</param>
public sealed record AgentWorkaround(string Does, decimal Days, string Leaves)
{
    /// <summary>This workaround with every text of it masked.</summary>
    /// <param name="mask">The run's mask.</param>
    public AgentWorkaround MaskedBy(ILineMask mask)
    {
        ArgumentNullException.ThrowIfNull(mask);

        return new(mask.Redact(Does), Days, mask.Redact(Leaves));
    }

    /// <summary>What is wrong with it, each problem named by its member; empty where nothing is.</summary>
    public IReadOnlyList<string> Problems()
        => [
            .. string.IsNullOrWhiteSpace(Does) ? [AgentEnvelope.Empty(nameof(Does))] : Array.Empty<string>(),
            .. Days <= 0 ? [$"{AgentEnvelope.Member(nameof(Days))}: is not over 0; say how many of a person's working days it takes"] : Array.Empty<string>(),
            .. string.IsNullOrWhiteSpace(Leaves) ? [AgentEnvelope.Empty(nameof(Leaves))] : Array.Empty<string>(),
        ];
}

/// <summary>One thing an agent assumed where a person could have told it: what was open, what it took, and why.</summary>
/// <param name="About">What was open.</param>
/// <param name="Assumed">What it took it to be.</param>
/// <param name="Why">Why it took that.</param>
public sealed record AgentAssumption(string About, string Assumed, string Why)
{
    /// <summary>This assumption with every text of it masked.</summary>
    /// <param name="mask">The run's mask.</param>
    public AgentAssumption MaskedBy(ILineMask mask)
    {
        ArgumentNullException.ThrowIfNull(mask);

        return new(mask.Redact(About), mask.Redact(Assumed), mask.Redact(Why));
    }

    /// <summary>
    /// What is wrong with this assumption, each problem named by the member it is in as the envelope names it, for the
    /// assumption's own path to go before; empty where nothing is: every text written. The one owner of what no schema says
    /// of an assumption, which the envelope's gate and a run's result hold it to alike.
    /// </summary>
    public IReadOnlyList<string> Problems()
        => [.. new[] { (nameof(About), About), (nameof(Assumed), Assumed), (nameof(Why), Why) }
            .Where(member => string.IsNullOrWhiteSpace(member.Item2))
            .Select(member => AgentEnvelope.Empty(member.Item1))];

    /// <summary>
    /// The first thing wrong with any of <paramref name="assumptions"/>, said by its place in them -
    /// <c>assumptions[1].why: ...</c> - or null where every one of them holds together.
    /// </summary>
    /// <param name="assumptions">The assumptions, in order.</param>
    public static string? ProblemIn(IReadOnlyList<AgentAssumption?> assumptions)
        => AgentEnvelope.ProblemIn(AgentEnvelope.Assumptions, assumptions, assumption => assumption.Problems());
}

/// <summary>The launch began: what it runs as, where its credential came from, and what it was given.</summary>
/// <param name="Client">The client's key, as the configuration names it.</param>
/// <param name="Provider">The provider the step's model is of, where one is resolved.</param>
/// <param name="Tier">The tier the model came by, where it came by one.</param>
/// <param name="Model">The model the launch runs on.</param>
/// <param name="Effort">The effort it was asked for, where one is.</param>
/// <param name="SessionId">The session's own id, where the client names one.</param>
/// <param name="HandedConversation">Whether it was handed the stored conversation to append to, rather than beginning one.</param>
/// <param name="Credential">Where the launch's credential came from; a value is never named.</param>
/// <param name="SystemPromptHash">The digest of the system prompt as sent.</param>
/// <param name="Tools">The tools the launch was given, as it names them.</param>
/// <param name="Skills">The skills its prompt holds, each with the place and file it was read from and the SHA-256 of its <c>SKILL.md</c> and of its folder.</param>
/// <param name="ApiKeySource">Claude Code: the credential source its <c>system/init</c> named.</param>
/// <param name="SettingsFile">Claude Code: the user's settings file the launch read.</param>
/// <param name="SettingsDigest">Claude Code: the digest of that file.</param>
/// <param name="Hooks">Claude Code: whether the user's hooks run in the launch - <c>off</c> in every launch this tool makes.</param>
public sealed record SessionStarted(
    string Client,
    string Model,
    string SystemPromptHash,
    IReadOnlyList<string> Tools,
    IReadOnlyList<AgentSkill> Skills,
    bool HandedConversation,
    string? Provider = null,
    string? Tier = null,
    string? Effort = null,
    string? SessionId = null,
    AgentCredentialSource? Credential = null,
    string? ApiKeySource = null,
    string? SettingsFile = null,
    string? SettingsDigest = null,
    string? Hooks = null) : AgentEvent;

/// <summary>A message the engine gave the agent, whole: which of them it is beside it.</summary>
/// <param name="Text">The message.</param>
/// <param name="Which">Which of the messages the engine gives an agent while it works.</param>
public sealed record MessageSent(string Text, AgentMessageKind Which) : AgentEvent
{
    /// <summary>What its poster names it by (<see cref="AgentMessage.Id"/>), where it is a message posted to the run; null for every other, and in a stream an earlier release wrote.</summary>
    public string? Id { get; init; }

    /// <summary>
    /// Of a first message whose agent shares its task: the system prompt it was sent beside, which holds the task and the run
    /// context every agent of the task is sent alike (<see cref="AgentPromptParts.SystemOf"/>); null for every other.
    /// </summary>
    public string? Shared { get; init; }
}

/// <summary>
/// A message posted to the run reached its agent: Claude Code took the line it was written in, or the model answered the
/// request that carried it. <see cref="MessageSent"/> says only that it was written, which Claude Code may never take: it
/// holds a line written while an answer is under way until that answer ends.
/// </summary>
/// <param name="Id">What its poster names it by (<see cref="MessageSent.Id"/>).</param>
public sealed record MessageTaken(string Id) : AgentEvent;

/// <summary>An interrupt dropped messages written to the agent that it had not taken: no turn takes them.</summary>
/// <param name="Count">How many it dropped.</param>
/// <param name="Waiting">How many of the messages written to the agent it has still not taken, by the client's own count.</param>
public sealed record MessagesDropped(int Count, int Waiting) : AgentEvent;

/// <summary>
/// A turn of the agent's work began: on the API clients one answer of the model's; on Claude Code one exchange of the
/// engine's with the launch - a message it wrote that the launch took, and every answer the model gave it before its
/// result (<see cref="TurnFinished.Answers"/>).
/// </summary>
/// <param name="Turn">The turn's number, from one.</param>
public sealed record TurnStarted(int Turn) : AgentEvent;

/// <summary>A turn of the agent's work ended.</summary>
/// <param name="Turn">The turn's number.</param>
/// <param name="Model">The model that served it, as its own message named it.</param>
/// <param name="Usage">What the turn used.</param>
/// <param name="StopReason">Why it ended, as the client says it; null where it does not say.</param>
/// <param name="Answers">
/// How many answers of the model's the turn held - one response each, which the run counts as its turns
/// (<see cref="AgentRunResult.Turns"/>): said by a client whose turn is an exchange that may hold many (Claude Code), naught
/// where the model answered nothing; null where the turn is one answer - the API clients' - and in a stream written
/// before turns said it, read as one (<see cref="AnswersHeld"/>).
/// </param>
public sealed record TurnFinished(int Turn, string Model, AgentUsage Usage, string? StopReason = null, int? Answers = null) : AgentEvent
{
    /// <summary>How many answers of the model's the turn held: its <see cref="Answers"/>, one where it says none - the one reading of it.</summary>
    [JsonIgnore]
    public int AnswersHeld => Answers ?? 1;
}

/// <summary>A fragment of the answer's text as it was written. Shown while it is written; the whole message that follows holds it.</summary>
/// <param name="Text">The fragment.</param>
public sealed record TextDelta(string Text) : AgentEvent;

/// <summary>A fragment of the agent's thinking as it was written. Shown while it is written; the whole message that follows holds it.</summary>
/// <param name="Text">The fragment.</param>
public sealed record ThinkingDelta(string Text) : AgentEvent;

/// <summary>The agent's message, whole, when it has ended.</summary>
/// <param name="Text">Its text.</param>
/// <param name="Calls">Each call it made, by id.</param>
/// <param name="Thinking">Its thinking, as far as the provider shows it; null where it shows none.</param>
public sealed record AssistantMessage(string Text, IReadOnlyList<AgentToolCall> Calls, string? Thinking = null) : AgentEvent;

/// <summary>A tool call began.</summary>
/// <param name="Id">The call's id.</param>
/// <param name="Tool">The tool's name.</param>
/// <param name="Runner">Who runs it.</param>
public sealed record ToolCallStarted(string Id, string Tool, AgentToolRunner Runner) : AgentEvent;

/// <summary>A fragment of a tool call's input as it was written. Shown while it is written; the finished call holds it whole.</summary>
/// <param name="Id">The call's id.</param>
/// <param name="Fragment">The fragment.</param>
public sealed record ToolCallInputDelta(string Id, string Fragment) : AgentEvent;

/// <summary>
/// How far a tool call under way is, whole: every state of it stands by itself, and a newer one takes the place of the one
/// before. For a person who watches, never a line of the stored stream nor of the call's answer: a step keeps the newest
/// beside its stream while the call runs (<see cref="Runtime.CallProgressFile"/>). Its <see cref="AgentEvent.Seq"/> is given by the
/// call's progress (<see cref="Runtime.CallProgress"/>): how many changes were told by then, so it grows from one state to the next, by more
/// than one where states between were not given.
/// </summary>
/// <param name="Id">The call's id.</param>
/// <param name="Tool">The tool, as the runtime names it.</param>
/// <param name="Work">What the call does now, each thing of it with how far it is, in the order they began; none where what was told of has ended and the call goes on.</param>
public sealed record ToolCallProgressed(string Id, string Tool, IReadOnlyList<Runtime.WorkUnderWay> Work) : AgentEvent
{
    /// <summary>It as a person reads it, on one line.</summary>
    public string Said() => Work.Count == 0 ? "goes on" : string.Join("; ", Work.Select(work => work.Said()));
}

/// <summary>A tool call ended.</summary>
/// <param name="Id">The call's id.</param>
/// <param name="Ok">Whether it succeeded.</param>
/// <param name="Duration">How long it ran.</param>
/// <param name="Input">Its input, whole.</param>
/// <param name="Result">Its result, masked and capped; the cap's overflow is <paramref name="ResultFile"/>.</param>
/// <param name="ResultFile">Where a result too large for the event is kept whole; null where it was not.</param>
/// <param name="Ran">
/// Whether its tool ran, however it ended - a command that exited 1, a search that found nothing - or did nothing: false
/// for a call refused (a denial of the policy, a tool the step is not given, a call made where no tool runs) or whose
/// input did not read. Null in a stream written before its client said so, where whether it succeeded stands for it.
/// </param>
/// <param name="GraphPage">
/// The page past the first of an answer of the graph's the call was answered, as the graph tool kept it
/// (<see cref="GraphPageAsk"/>); null for any other call - what a run's account counts its graph pages by.
/// </param>
public sealed record ToolCallFinished(string Id, bool Ok, TimeSpan Duration, string Input, string Result, string? ResultFile = null, bool? Ran = null, GraphPageAsk? GraphPage = null) : AgentEvent
{
    /// <summary>Whether its program goes on past this, which says how far it is: the call is answered by the <c>wait_call</c> that says so (<see cref="AnswerOf"/>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool GoesOn { get; init; }

    /// <summary>The call whose own answer this <c>wait_call</c> gave; null for every other call.</summary>
    public CallAnswered? AnswerOf { get; init; }

    /// <summary>This as the end of the call it answers: of the one a <c>wait_call</c> gave the answer of, or itself.</summary>
    internal ToolCallFinished OfItsCall() => AnswerOf is { } of ? this with { Id = of.Id, Input = of.Input, AnswerOf = null } : this;
}

/// <summary>A call whose program went on past its first answer, as the <c>wait_call</c> that gave its own answer names it.</summary>
/// <param name="Id">The call's id.</param>
/// <param name="Tool">Its tool, as the runtime names it.</param>
/// <param name="Input">Its input, whole, masked.</param>
public sealed record CallAnswered(string Id, string Tool, string Input);

/// <summary>
/// A page past the first of one answer of the codebase graph's, as the graph tool kept it: the answer by the key the tool
/// keeps its result under - its operation and the ask as the tool resolved it, each node by its id, each default filled
/// in, a whole number as it read it - so two spellings of one ask are one answer, whoever counts its pages.
/// </summary>
/// <param name="Op">The operation, as <c>op</c> names it.</param>
/// <param name="Answer">The key of the answer it is a page of, as the graph tool keeps it.</param>
/// <param name="Page">The page given, past the first.</param>
public sealed record GraphPageAsk(string Op, string Answer, int Page);

/// <summary>A permission the agent asked for was denied.</summary>
/// <param name="Tool">The tool it asked to run.</param>
/// <param name="Subject">What it asked to run it on.</param>
/// <param name="Rule">The rule that denied it.</param>
/// <param name="Source">Where that rule came from.</param>
/// <param name="Reason">Why it was denied.</param>
public sealed record PermissionDenied(string Tool, string Subject, string Rule, AgentPermissionSource Source, string Reason) : AgentEvent;

/// <summary>A search or a fetch the agent asked the web for.</summary>
/// <param name="QueryOrAddress">The search's query, or the fetch's address.</param>
/// <param name="Runner">Who ran it.</param>
/// <param name="Allowed">Whether it was allowed.</param>
/// <param name="Status">The status of what came back; null where nothing did.</param>
/// <param name="Size">The size of what came back; null where nothing did.</param>
public sealed record WebRequested(string QueryOrAddress, AgentToolRunner Runner, bool Allowed, int? Status = null, long? Size = null) : AgentEvent;

/// <summary>What the run has used, as the client reported it.</summary>
/// <param name="Turn">This turn's usage.</param>
/// <param name="Cumulative">The run's, as it stands.</param>
/// <param name="Unsaid">Why more was used than is said here, how much not known: a request left, or an answer cut, before its provider said all it used; null where this is all of it.</param>
/// <param name="Model">The model that used it, where it is none that serves the run: one a client's program asked beside its agent; null for the one serving.</param>
public sealed record UsageReported(AgentUsage Turn, AgentUsage Cumulative, string? Unsaid = null, string? Model = null) : AgentEvent
{
    /// <summary>
    /// Whether <see cref="Turn"/> is all that one answer of the agent's own conversation used - what its request sent and
    /// what it wrote - and so what the conversation then held (<see cref="AgentContextFill"/>). False for a search a provider
    /// ran, another model a client's program asked, an answer cut before its usage was said, and a sum over several. Never
    /// written: the <see cref="ContextFill"/> that follows says it.
    /// </summary>
    [JsonIgnore]
    public bool OfAnswer { get; init; }
}

/// <summary>
/// How full the agent's conversation is after an answer of it, by the provider's own count, said by the runner after the
/// answer's <see cref="UsageReported"/>, alike for every client (<see cref="AgentContextFill"/>).
/// </summary>
/// <param name="Tokens">What the conversation holds: all the answer's request sent and what it wrote.</param>
/// <param name="Context">What the context of the model that wrote it holds.</param>
public sealed record ContextFill(long Tokens, long Context) : AgentEvent;

/// <summary>A failure that will be retried, after a delay.</summary>
/// <param name="Cause">What failed.</param>
/// <param name="Attempt">Which attempt this is.</param>
/// <param name="Of">Of how many.</param>
/// <param name="Delay">How long the wait is.</param>
/// <param name="Until">When the wait ends.</param>
public sealed record WaitingToRetry(string Cause, int Attempt, int Of, TimeSpan Delay, DateTimeOffset Until) : AgentEvent;

/// <summary>A partial turn was thrown away - what it streamed is none of the run's - and the turn begins again unless the run ends.</summary>
/// <param name="Why">Why it was thrown away.</param>
public sealed record TurnRestarted(string Why) : AgentEvent;

/// <summary>A fallback was taken: another model goes on with the work.</summary>
/// <param name="FromModel">The model that was serving.</param>
/// <param name="FromProvider">Its provider.</param>
/// <param name="FromClient">Its client.</param>
/// <param name="ToModel">The model that takes over.</param>
/// <param name="ToProvider">Its provider.</param>
/// <param name="ToClient">Its client.</param>
/// <param name="Why">Why: declined and the category, or the limit and when it lifts.</param>
/// <param name="How">How: the request sent again, or a new conversation from the record.</param>
/// <param name="Turn">The turn it happened on.</param>
/// <param name="ThrewAway">Whether a part of an answer was thrown away.</param>
/// <param name="CreditAsked">Whether a credit was asked for.</param>
/// <param name="FromKey">The name of the key the serving entry signed in with, where it signed in with one; never its value.</param>
/// <param name="ToKey">The name of the key the entry that takes over signs in with, where it signs in with one; never its value.</param>
/// <param name="FromEffort">The level the step was at, where it was at one; null otherwise.</param>
/// <param name="ToEffort">The level the entry that takes over goes on at, where the step gives it one; null where it goes on at the model's own default.</param>
/// <param name="Left">
/// What a stop of the launch moved from left - a call of its tools its end stopped, its copy left
/// (<see cref="AgentRunResult.StopLeft"/>) - said here, at the move, once, masked: the launch moved to answers for itself
/// alone, and the run's result carries it on (<see cref="AgentRunResult.EarlierLeft"/>), its error saying it no more where
/// no entry moved to could start and the launch moved from is the run's ending after all. Null where it left nothing, where
/// it was said already - by an earlier move from the same launch, the entry that one reached unable to start, or by the
/// cause of a retry that could not - and for a chat's move, handed back: its run ends with the launch moved from, whose own
/// ending says it.
/// </param>
public sealed record FallbackStarted(
    string FromModel,
    string FromProvider,
    string FromClient,
    string ToModel,
    string ToProvider,
    string ToClient,
    string Why,
    string How,
    int Turn,
    bool ThrewAway,
    bool CreditAsked,
    string? FromKey = null,
    string? ToKey = null,
    string? FromEffort = null,
    string? ToEffort = null,
    string? Left = null) : AgentEvent
{
    /// <summary>
    /// The fallback a refused key makes, on every client: the same model of the same provider and client, on the next of
    /// the run's keys, each named and never valued.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="provider">Its provider.</param>
    /// <param name="client">Its client.</param>
    /// <param name="refused">The name of the key refused.</param>
    /// <param name="next">The name of the key that takes over.</param>
    /// <param name="said">What the refusal said, masked.</param>
    /// <param name="how">How the run goes on with the next key.</param>
    /// <param name="turn">The turn it happened on.</param>
    /// <param name="threwAway">Whether a part of an answer was thrown away.</param>
    public static FallbackStarted KeyRefused(string model, string provider, string client, string refused, string next, string said, string how, int turn, bool threwAway)
        => new(model, provider, client, model, provider, client, $"key refused: {said}", how, turn, threwAway, CreditAsked: false, refused, next);
}

/// <summary>An entry of the fallback that was not taken.</summary>
/// <param name="Model">The model not taken.</param>
/// <param name="Why">Why: it cannot be used on this machine, the limit that was met covers it, it was tried and could not be started, or its provider does not serve it.</param>
/// <param name="Tried">
/// Whether the walk tried the entry - moved to it, or tried it again after a failure - and it could not be started: the
/// launch it was handed, whatever session it opened, began nothing, and the run stands where it stood before the walk went
/// on to it. Said by the walk alone (<c>AgentRunner</c>), at that one place; false for every entry passed over untried - one
/// the machine cannot use, the declining model's other keys, a key refused, one a limit covers - which changes nothing of
/// the run, for one a client passed over inside its launch (<paramref name="Unserved"/>), and in a stream written before the
/// walk said it, read so.
/// </param>
/// <param name="Unserved">
/// Whether a client moved to the entry inside the launch under way (<see cref="FallbackStarted"/>), asked it, and its
/// provider does not serve it: the launch goes on, whatever it began standing, and the run stands on the entry that move
/// left. Said by a client alone, of its own last move; never beside <paramref name="Tried"/>, which ends a launch of the walk's.
/// </param>
/// <param name="Provider">The provider that lists the entry's model; null in a stream written before the event named its whole entry.</param>
/// <param name="Client">The client the entry is reached through; null in a stream written before the event named its whole entry.</param>
/// <param name="Key">The name of the entry's key; null where its client signs in with the machine's login, and in a stream written before the event named its whole entry.</param>
public sealed record FallbackPassedOver(string Model, string Why, bool Tried = false, bool Unserved = false, string? Provider = null, string? Client = null, string? Key = null) : AgentEvent
{
    /// <summary><paramref name="entry"/> passed over: the one way the walk and a client say it, so each names the whole entry.</summary>
    /// <param name="entry">The entry not taken.</param>
    /// <param name="why">Why it was not.</param>
    /// <param name="tried">Whether the walk tried it and it could not be started.</param>
    /// <param name="unserved">Whether a client asked it and its provider does not serve it.</param>
    public static FallbackPassedOver Of(AgentRunEntry entry, string why, bool tried = false, bool unserved = false)
    {
        ArgumentNullException.ThrowIfNull(entry);

        return new(entry.Model, why, tried, unserved, entry.Provider, entry.Client, entry.Key);
    }
}

/// <summary>
/// The walk leaves the try under way for another of the step - a move to another entry, or the same entry tried again
/// after a failure - each the start of a launch of its own: whatever the launch under way began stands, whatever the next
/// comes to, and what the run stands on now is what a next entry the walk tries and cannot start leaves it on
/// (<see cref="FallbackPassedOver.Tried"/>). Said by the walk alone (<c>AgentRunner</c>), before the move's own events
/// and before a retry's wait - never by a client, whose own moves (<see cref="FallbackStarted"/>), entries not served
/// (<see cref="FallbackPassedOver.Unserved"/>) and waits (<see cref="WaitingToRetry"/>) go on in the launch under way - so a reader of the stream reads where a launch ends from
/// the walk that knows it, never from what a client said. A stream written before the walk said it holds none.
/// </summary>
public sealed record LaunchLeft : AgentEvent;

/// <summary>The output did not read against its schema, and was sent back to be repaired.</summary>
/// <param name="Attempt">Which repair attempt this is.</param>
/// <param name="Problems">The schema problems sent back.</param>
/// <param name="Answer">The answer sent back, as the agent gave it, masked: a paid answer is kept whether or not it read; null where it gave none.</param>
public sealed record OutputRepair(int Attempt, IReadOnlyList<string> Problems, string? Answer = null) : AgentEvent
{
    /// <summary>The output sent back, masked, which the next answer's members left out keep their values of; null where the answer held none.</summary>
    public System.Text.Json.Nodes.JsonObject? Output { get; init; }
}

/// <summary>
/// The output read against its schema, and a step that reads it found it wrong: it was handed back to be put right, in the
/// same conversation, counted with no repair (<see cref="AgentOutput.Corrections"/>).
/// </summary>
/// <param name="Round">Which output of the run this is that was handed back so: 1 for the first.</param>
/// <param name="Problems">What the step that reads it found wrong, as it words each.</param>
public sealed record OutputCorrection(int Round, IReadOnlyList<string> Problems) : AgentEvent
{
    /// <inheritdoc cref="OutputRepair.Output"/>
    public System.Text.Json.Nodes.JsonObject? Output { get; init; }
}

/// <summary>The conversation was compacted.</summary>
/// <param name="Why">Why it was compacted.</param>
/// <param name="Left">The conversation it left.</param>
/// <param name="Began">The one it began.</param>
/// <param name="KeptWordForWord">How many iterations were kept word for word.</param>
/// <param name="Reduced">How many were reduced.</param>
/// <param name="SizeBefore">Its size before.</param>
/// <param name="SizeAfter">Its size after.</param>
public sealed record Compacted(string Why, string Left, string Began, int KeptWordForWord, int Reduced, long SizeBefore, long SizeAfter) : AgentEvent;

/// <summary>The agent is asked for a handoff: the run is pausing, or its conversation is nearly full (<see cref="AgentContextFill.NearlyFull"/>).</summary>
/// <param name="Why">Why it is asked.</param>
/// <param name="Bound">How long the agent has to answer; null where nothing but the step's own bounds holds it - a conversation nearly full.</param>
public sealed record HandoffAsked(string Why, TimeSpan? Bound = null) : AgentEvent;

/// <summary>The handoff turn ended.</summary>
/// <param name="Answered">Whether the agent answered.</param>
/// <param name="WhyNot">Why it did not, where it did not; null where it answered.</param>
/// <param name="Answer">
/// What it answered, masked, as the run's own answer holds it (<see cref="AgentHandoffSignal.AnswerOf"/>): the one place the
/// stream says it whole, for an answer held to a schema is no message of the agent's on every client. Null where it did not
/// answer, and in a stream written before this was kept.
/// </param>
/// <param name="FromRefused">Whether it was taken from the notes of an answer the client refused by the step's schema (<see cref="AgentHandoff.FromRefused"/>).</param>
public sealed record HandoffAnswered(bool Answered, string? WhyNot = null, string? Answer = null, bool FromRefused = false) : AgentEvent
{
    /// <summary>What a run's <paramref name="handoff"/> tells as the event that ends its handoff turn, on every client.</summary>
    /// <param name="handoff">The run's handoff.</param>
    public static HandoffAnswered Of(AgentHandoff handoff)
    {
        ArgumentNullException.ThrowIfNull(handoff);

        return new(handoff.Answered, handoff.WhyNone, handoff.Answer, handoff.FromRefused);
    }
}

/// <summary>The agent asked the person.</summary>
/// <param name="Questions">Its questions, each with its choices and the one it recommends.</param>
public sealed record PersonAsked(IReadOnlyList<AgentQuestion> Questions) : AgentEvent;

/// <summary>The person answered.</summary>
/// <param name="Answer">The answer as it was given, or that the person said to decide.</param>
public sealed record PersonAnswered(string Answer) : AgentEvent;

/// <summary>Something said that is none of the above's: worth a record, worth no shape of its own.</summary>
/// <param name="Text">What was said.</param>
public sealed record Notice(string Text) : AgentEvent
{
    /// <summary>
    /// Whether it says what a launch left and could not take away, which no error of its ending says
    /// (<see cref="AgentRunResult.StopLeft"/>) - what a call Claude Code cancelled left, what the calls the end of a launch
    /// that ended with no error stopped left, a child the launch's end could not reach, one a verb of
    /// <c>harness_read</c> left running, an answer's file begun and abandoned that could not be removed, a session file it
    /// could not remove -, or what the system said of an agent's program, which its answer leaves out: for a listener whose person is told no line of the stream to keep, and say with its answer. Never
    /// written: the text says it.
    /// </summary>
    [JsonIgnore]
    public bool SaysLeft { get; init; }
}

/// <summary>
/// The run of a step began: the first event of every run, written by the runner before a client is chosen - never by a
/// client - as <see cref="RunFinished"/> is its last.
/// </summary>
/// <remarks>
/// Every attempt of a step appends to the step's one stored stream, and its numbering begins again at one, so this is
/// where a run's own events begin: an attempt's events, which a continuation, a compaction and a handoff are written
/// from, are those of every run that names it (<see cref="AgentAttempt.Of"/>) - more than one where the attempt went on
/// with an answer - whether the attempt before it ended or was killed.
/// </remarks>
/// <param name="Attempt">Which attempt of the step the run is, from one.</param>
public sealed record RunStarted(int Attempt) : AgentEvent
{
    /// <summary>What the step's tree held as the run began, one mark of it: what a conversation the run begins is measured from. Null for a run that goes on in a conversation, and for a step that writes in no tree.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Tree { get; init; }
}

/// <summary>
/// The run of a step ended: the last event of every run, whatever the end - written by the runner, never by a client,
/// once the client has returned or thrown, and where no client could be taken.
/// </summary>
/// <param name="Status">How it ended, as its result says.</param>
/// <param name="Error">Why it failed, where it did; null where it did not.</param>
public sealed record RunFinished(AgentRunStatus Status, string? Error = null) : AgentEvent
{
    /// <summary>
    /// How many of a chat's messages the run settled, as its result says (<see cref="AgentRunResult.MessagesAnswered"/>):
    /// the rest of the messages the stream says it was given, in order, no turn answered, and the chat gives them again to
    /// the launch after it - so whoever reads the stream as one conversation reads each once. Null for every run but a
    /// chat's.
    /// </summary>
    public int? MessagesAnswered { get; init; }

    /// <summary>
    /// How many turns the run took, as its result says (<see cref="AgentRunResult.Turns"/>): the model's answers, one
    /// response each, over every entry and launch of it - a launch cut before its turn's end among them, whose answers no
    /// <see cref="TurnFinished"/> says. Null where it took none, and in a stream written before runs said it: there the
    /// run's turns are what its ended turns held (<see cref="TurnFinished.AnswersHeld"/>).
    /// </summary>
    public int? Turns { get; init; }
}
