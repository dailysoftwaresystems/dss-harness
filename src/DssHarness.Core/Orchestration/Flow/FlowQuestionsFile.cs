using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>Who raised a question: a step (a <c>pause</c> step, or a step whose ending did), or the engine itself.</summary>
/// <param name="Who">Who raised it: <c>step</c> or <c>engine</c>.</param>
/// <param name="Step">The instance it is about, where one is; null for the run's own (<c>runBudget</c>).</param>
/// <param name="Agent">The agent that asked, where one did; null for the engine's own, of a step or of the run.</param>
public sealed record FlowQuestionRaisedBy(string Who, string? Step = null, string? Agent = null);

/// <summary>The problem a question states: what happened, what was tried before it asked, and what the answer changes.</summary>
/// <param name="Happened">What happened, as the run's person reads it.</param>
/// <param name="Tried">What the run did about it before it asked; null where nothing had been tried.</param>
/// <param name="Means">What the answer changes: which steps wait on it - the steps of its scope that depend on it and have not ended in this visit - by spelling; null where none do.</param>
public sealed record FlowQuestionProblem(string Happened, string? Tried = null, string? Means = null);

/// <summary>One answer a question takes, with what it does and whether it needs a text.</summary>
/// <param name="Answer">The answer, spelled as it is answered.</param>
/// <param name="Does">What it does, one sentence.</param>
/// <param name="Text">Whether the answer needs a text given with it.</param>
/// <param name="TextOptional">Whether the answer may be given a text it does not need.</param>
/// <param name="Days">What it takes, in a person's working days, where it makes work and an estimate was made; null otherwise.</param>
/// <param name="Leaves">What it leaves unsolved, where it is a workaround and no solution: set for a workaround alone, which is never recommended.</param>
/// <param name="Round">Whether it has the loop around the step that asks go round once more (<see cref="FlowQuestionEntry.Loop"/>); null where it does not.</param>
public sealed record FlowQuestionOption(string Answer, string Does, bool Text = false, bool TextOptional = false, decimal? Days = null, string? Leaves = null, bool? Round = null)
{
    /// <summary>What is wrong with it; null where nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Answer) ? "an answer it takes is empty"
            : Leaves is not null && string.IsNullOrWhiteSpace(Leaves) ? $"'{Answer}' is a workaround and says not what it leaves unsolved"
            : FlowDays.Problem(Days) is { } days ? $"'{Answer}': {days}"
            : null;

    /// <summary>The option as every document shows it: its answer, what it does, that it is a workaround where it is one with what it leaves, and its estimate.</summary>
    public string Said()
    {
        var days = Days is { } estimate ? FlowDays.Said(estimate) : null;

        return Leaves is { } leaves
            ? $"{Answer}: a workaround, not a solution: {ReportText.Sentence(Does)} {(days is null ? string.Empty : $"{days}. ")}It leaves unsolved: {ReportText.Sentence(leaves)}"
            : $"{Answer}: {Does}{(days is null ? string.Empty : $" ({days})")}";
    }
}

/// <summary>
/// The recommendation a question carries: an answer, why, and who gave it - or the plain statement of where it stands
/// where there is none. Nothing is put in a person's place.
/// </summary>
/// <param name="State">
/// <c>given</c>; <c>sought</c> while the advisor runs; <c>deferred</c> where the question was raised while the run was
/// pausing - sought once the pause is complete - or a stop ended its advice or came first, sought again at the resume;
/// <c>cancelled</c> where an answer came before the advisor was asked or while it ran; <c>notObtained</c> where it was sought and none
/// was had; or <c>notSought</c> where none has been sought yet - a question its configuration or the run's input answered
/// at once, which no person was asked. A <c>notSought</c> an earlier build wrote with why none was sought for a question
/// still open - its orchestrator named no advisor, the advisor's kinds left the question's kind out -
/// is read as it stands, and the recommendation is sought at the next session that can (every question is recommended
/// before a person is asked it). The budget's own is none it is ever sought for (<see cref="SpendsNone"/>).
/// </param>
/// <param name="Answer">The answer recommended, where one was.</param>
/// <param name="Text">The text recommended with it, where the answer takes one.</param>
/// <param name="Why">Why that answer, by the bar the recommender was given.</param>
/// <param name="By">Who recommended it: <c>advisor</c>, <c>agent</c>, or <c>engine</c> where the question itself says what is missing.</param>
/// <param name="Agent">The agent that recommended it, where one did.</param>
/// <param name="Model">The model that served it, where one did.</param>
/// <param name="Advice">The directory under the asking step that holds how the advisor came to it.</param>
/// <param name="Days">What the answer recommended takes, in a person's working days; null where it makes no work.</param>
/// <param name="Workaround">A quick win beside it, where a sensible one exists: a workaround, never what is recommended.</param>
public sealed record FlowRecommendation(
    string State,
    string? Answer = null,
    string? Text = null,
    string? Why = null,
    string? By = null,
    string? Agent = null,
    string? Model = null,
    string? Advice = null,
    decimal? Days = null,
    FlowWorkaround? Workaround = null)
{
    /// <summary>The tests its advisor ran, by the harness's own records and not by its word: empty where it ran none; null where it could run none, or nobody's advisor gave it.</summary>
    public IReadOnlyList<FlowAdviceTest>? Tests { get; init; }

    /// <summary>What a person is to know of what its advisor read, by the harness's own look: that it read no file of the repository and why, or that what it read changed meanwhile. Null where there is nothing to say, or nobody's advisor gave it.</summary>
    public string? Reading { get; init; }

    /// <summary>What is wrong with it; null where nothing is.</summary>
    public string? Problem()
        => FlowDays.Problem(Days) ?? Workaround?.Problem();

    /// <summary>What its advisor looked at, by the harness's own records: the tests it ran, and what is to be known of what it read. Empty where nothing says it.</summary>
    private string LookedAt()
    {
        var tested = Tests switch
        {
            null => string.Empty,
            [] => "; it ran no tests",
            _ => $"; it ran {string.Join("; ", Tests.Select(Said))}",
        };

        return $"{tested}{(Reading is { } said ? $"; {said.TrimEnd('.')}" : string.Empty)}";

        static string Said(FlowAdviceTest test)
            => $"{(test.Tests.Count == 0 ? "every test" : string.Join(", ", test.Tests))} on leg '{test.Leg}', {test.Result}{(test.Code is { } code ? $", of {code}" : string.Empty)}{(test.Why is { } unmeasured ? $" ({unmeasured.TrimEnd('.')})" : string.Empty)}";
    }

    /// <summary>
    /// The recommendation in words, as every document says it: the answer recommended, why and its estimate, with who gave it
    /// where <paramref name="by"/> asks for it - or, where none was had, why.
    /// </summary>
    /// <param name="by">Whether who gave it is said.</param>
    public string Said(bool by = false)
        => State == "given" && Answer is { } answer
            ? $"recommended: '{answer}'{(Text is { } text ? $" with \"{text}\"" : string.Empty)}{(Why is { } why ? $", {why}" : string.Empty)}{(Days is { } days ? $" ({FlowDays.Said(days)})" : string.Empty)}{(by && By is { } who ? $" (by {who})" : string.Empty)}{LookedAt()}"
            : Why ?? "no recommendation was sought";

    /// <summary>The recommendation a question carries until one is sought - and for good where it was answered at once, by its configuration or the run's input, asking no person.</summary>
    public static FlowRecommendation NotSought { get; } = new("notSought", Why: "no recommendation was sought");

    /// <summary>The recommendation the budget's own question carries (<see cref="FlowQuestions.RunBudget"/>): none, for what asks for more money spends none of it.</summary>
    public static FlowRecommendation SpendsNone { get; } = new("notSought", Why: "no recommendation: the question is whether to spend more, and asking an advisor would");

    /// <summary>
    /// The recommendation a question owing one carries while the run is past its budget's reserve: no advice is paid for until
    /// a person allows more, and it is sought then. A person may answer the question without it meanwhile
    /// (<see cref="FlowAnswerRules.NextStepOf"/>).
    /// </summary>
    public static FlowRecommendation OverBudget { get; } = new("overBudget", Why: "no advice: the run's budget is reached; the advisor is asked once more is allowed");

    /// <summary>
    /// The recommendation a question owing one carries where a pause or a stop withholds its advice - asked of the session,
    /// its start among it, before the advice was begun: deferred to the pause's end, or to the resume where a stop came
    /// first. The one wording of it, which the engine writes as it defers the advice and a start's standing writes at once
    /// (<see cref="FlowStartsStanding.On(FlowQuestionsFile, IReadOnlyCollection{string})"/>).
    /// </summary>
    public static FlowRecommendation Withheld { get; } = new("deferred", Why: "the run is pausing, and no reason step is started before its pause is complete: the recommendation is sought then, or when the run is resumed where a stop came first");
}

/// <summary>Who gave an answer: a person (and through what), the configuration (and where), or the run's input.</summary>
/// <param name="Who"><c>person</c>, <c>configuration</c> or <c>input</c>.</param>
/// <param name="Through">How a person gave it: <c>answer-orchestrator</c> or <c>front-end</c>; null for every other.</param>
/// <param name="Where">Where the configuration says so, as the run's records name it; null for a person's and an input's.</param>
/// <param name="Input">The entry of a pre-answer that held, with the values it read and the words it quotes; null for every other.</param>
/// <param name="Inbox">
/// The id of the <c>inbox.json</c> entry a person's answer was handed over under, to an engine running the run: written
/// with the answer, so the entry is settled as long as the run is - a session that finds it in the inbox only empties it
/// from there. Null for every answer no inbox handed over.
/// </param>
public sealed record FlowAnswerBy(string Who, string? Through = null, string? Where = null, string? Input = null, string? Inbox = null);

/// <summary>
/// One answer handed over through <c>inbox.json</c> that the run did not take, as <c>questions.jsonl</c> keeps it: the
/// entry's id, what it answered, when and why it was refused - written before the <c>answer</c> event that tells of it, so
/// the entry is settled as long as the run is, and a session that finds it in the inbox only empties it from there.
/// </summary>
/// <param name="Inbox">The id of the entry the answer was handed over under.</param>
/// <param name="Question">The question it named.</param>
/// <param name="Answer">The answer, as it was handed over.</param>
/// <param name="At">When the run refused it.</param>
/// <param name="Why">Why the run did not take it.</param>
public sealed record FlowRefusedAnswer(
    string Inbox,
    string Question,
    string Answer,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset At,
    string Why) : IRecordEntry
{
    /// <summary>The run weighs an inbox entry once, so a refusal is found by its id.</summary>
    string IRecordEntry.Id => Inbox;

    /// <summary>What is wrong with this entry; null when nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Inbox) ? "it names no inbox entry"
            : !FlowQuestionIds.IsWellFormed(Question) ? $"'{Question}' is not a question's id"
            : string.IsNullOrWhiteSpace(Answer) ? "its answer is empty"
            : string.IsNullOrWhiteSpace(Why) ? "it says not why it was refused"
            : null;
}

/// <summary>One answer a question was given, in order: the answer, the text with it, who gave it, and what the engine did.</summary>
/// <param name="Answer">The answer, spelled as the question's options spell it.</param>
/// <param name="Text">The text given with it, where it takes one.</param>
/// <param name="At">When it was given.</param>
/// <param name="By">Who gave it.</param>
/// <param name="Did">What the engine did with it; null where the answer has not been applied yet.</param>
/// <param name="ReplacedAt">When a later answer replaced it, where one did; null while it stands.</param>
/// <param name="Update">The id of the plan update that changed this answer, where one did; null for every answer a person gave as its first.</param>
/// <param name="Order">
/// Where the answer stands among every answer the run recorded, from 1, in the order it recorded them: what tells two
/// answers given in one second apart, which their times - kept to the second - cannot. Null where the record does not
/// say, which orders it before every answer that does.
/// </param>
/// <param name="Chosen">The answer the person chose, where the run carries it out as another, <paramref name="Answer"/>: the workaround, an idea, a no that stops the run; null where the two are one.</param>
/// <param name="Idea">The person's own words, where the answer is what their idea became; null otherwise.</param>
/// <param name="Because">Why their idea became this answer; null where it is none.</param>
/// <param name="Leaves">What it leaves unsolved, where a workaround was chosen; null otherwise.</param>
public sealed record FlowAnswerRecord(
    string Answer,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset At,
    string? Text = null,
    FlowAnswerBy? By = null,
    string? Did = null,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset? ReplacedAt = null,
    string? Update = null,
    int? Order = null,
    string? Chosen = null,
    string? Idea = null,
    string? Because = null,
    string? Leaves = null)
{
    /// <summary>The answer as the person saw it.</summary>
    [JsonIgnore]
    public string Shown => Chosen ?? Answer;
}

/// <summary>
/// One question a run raised, as <c>questions.jsonl</c> holds it: its id, kind and state, who raised it, the problem
/// as it was shown, the options each with what it does, the recommendation and who wrote it, and every answer it was
/// given in order.
/// </summary>
/// <param name="Id">The question's id: <c>q&lt;n&gt;</c>, in the order raised.</param>
/// <param name="State"><c>open</c>, <c>answered</c>, or <c>withdrawn</c> where a redirect ran its step again before anybody answered.</param>
/// <param name="Kind">The question's kind, which says which answers there are.</param>
/// <param name="RaisedAt">When it was raised.</param>
/// <param name="RaisedBy">Who raised it.</param>
/// <param name="ProblemShown">The problem as it was shown, written as the file's <c>problem</c> member.</param>
/// <param name="Questions">The questions an agent or a step's output wrote, where there are any; empty for the engine's own.</param>
/// <param name="Options">The answers it takes, each with what it does.</param>
/// <param name="Recommendation">The recommendation and who wrote it.</param>
/// <param name="Answers">Every answer it was given, in order.</param>
/// <param name="Handler">
/// The handler a <c>visitBound</c> question is about, by its name: what its <c>more</c> grants one more visit, and what a
/// configured answer of it is counted for; null for every other kind.
/// </param>
/// <param name="Type">
/// The question's type, one of <see cref="FlowQuestions.Types"/>: whether one thing is done, answered <c>yes</c> or <c>no</c>,
/// or how to go on, answered by one of its ways.
/// </param>
/// <param name="Ideas">Every idea a person typed to it, in the order given, each with what was said of it; null where none was.</param>
/// <param name="Askings">What each asking of the advisor for it was charged; null where none was charged.</param>
/// <param name="Plan">The name of the file, among the run's own plans, that holds the plan it was answered with (<see cref="OrchestratorLayout.FixPlanFile"/>); null until one is made.</param>
/// <param name="Blocks">What the issue it asks about blocks, which its problem says first; null where it stops no step.</param>
/// <param name="Withdrawn">Why it was withdrawn, where what it asked was settled another way; null otherwise.</param>
/// <param name="Loop">The repeat, by its instance, that goes round once more where an option that says so is answered (<see cref="FlowQuestionOption.Round"/>); null where none does.</param>
/// <param name="Approves">Which submodules an answer to it lets the run change; null for a question that lets none.</param>
/// <param name="Before">The reason step a <c>runBudget</c> question was asked before, by its instance; null for every other question, and where none was known.</param>
public sealed record FlowQuestionEntry(
    string Id,
    string State,
    string Kind,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset RaisedAt,
    IReadOnlyList<Agents.AgentQuestion> Questions,
    IReadOnlyList<FlowQuestionOption> Options,
    IReadOnlyList<FlowAnswerRecord> Answers,
    FlowQuestionRaisedBy? RaisedBy = null,
    [property: JsonPropertyName("problem")] FlowQuestionProblem? ProblemShown = null,
    FlowRecommendation? Recommendation = null,
    string? Handler = null,
    string? Type = null,
    IReadOnlyList<FlowIdea>? Ideas = null,
    IReadOnlyList<FlowAsking>? Askings = null,
    string? Plan = null,
    FlowBlocker? Blocks = null,
    string? Withdrawn = null,
    string? Loop = null,
    FlowApproves? Approves = null,
    string? Before = null) : IRecordEntry
{
    /// <summary>What an answer to the question <paramref name="id"/>, withdrawn for <paramref name="why"/> (<see cref="Withdrawn"/>), is refused with: by the engine, and by the command that finds it withdrawn already.</summary>
    internal static string WithdrawnSaid(string id, string why) => $"question '{id}' was withdrawn and takes no answer: {why}";

    /// <summary>The id of every inbox entry an answer of it was handed over under, in the order given.</summary>
    internal IEnumerable<string> Inboxes => Answers.Select(answer => answer.By?.Inbox).Concat((Ideas ?? []).Select(idea => idea.Inbox)).OfType<string>();

    /// <summary>What was said of the ideas typed to it that did not become its answer, the newest first, as every document shows them ahead of the question asked again.</summary>
    [JsonIgnore]
    public IEnumerable<string> IdeasSaid => (Ideas ?? []).Reverse().Where(idea => idea.State != FlowIdea.Taken).Select(idea => idea.Said());

    /// <summary>Whether it waits on a person again: the newest idea typed to it came back, not taken, with why - never while that one waits to be weighed.</summary>
    [JsonIgnore]
    public bool AskedAgain => State == "open" && Ideas is [.., { State: FlowIdea.DoesNotHold or FlowIdea.Unclear or FlowIdea.NotWeighed }];

    /// <summary>The states a question stands in.</summary>
    public static readonly IReadOnlyList<string> States = ["open", "answered", "withdrawn"];

    /// <summary>
    /// What is wrong with this entry; null when nothing is. The questions an agent asked are held to their record's own rule
    /// (<see cref="Agents.AgentQuestion.Problems"/>), as the answer that held them was; those a step's output wrote are shown as
    /// they stand, whatever they recommend, and are held to what the pause that shows them read them by.
    /// </summary>
    public string? Problem()
        => !FlowQuestionIds.IsWellFormed(Id) ? $"'{Id}' is not a question's id"
            : !States.Contains(State, StringComparer.Ordinal) ? $"'{State}' is not a state a question stands in"
            : string.IsNullOrWhiteSpace(Kind) ? "its kind is empty"
            : Options.Count < 2 ? $"it takes {Options.Count.ToString(CultureInfo.InvariantCulture)} answers, and a question takes at least two"
            : Options.Select(option => option.Problem()).FirstOrDefault(wrong => wrong is not null) is { } option ? option
            : Type is not null && !FlowQuestions.Types.Contains(Type, StringComparer.Ordinal) ? $"'{Type}' is not a type a question has"
            : Recommendation?.Problem() is { } recommended ? $"its recommendation: {recommended}"
            : Recommendation is { State: "given", Answer: { } answer } && Options.Any(option => option.Answer == answer && option.Leaves is not null) ? $"it recommends '{answer}', which is a workaround"
            : (Ideas ?? []).Select(idea => idea.Problem()).FirstOrDefault(wrong => wrong is not null) is { } idea ? $"an idea of it: {idea}"
            : Agents.AgentQuestion.ProblemIn(Questions ?? [], shown: Kind != "ask") is { } asked ? $"its {asked}"
            : Plan is not null && Plan != OrchestratorLayout.FixPlanNameOf(Id) ? $"its plan '{Plan}' is not a file of its own"
            : Blocks?.Problem() is { } blocks ? blocks
            : Loop is null == Options.Any(option => option.Round == true) ? "an answer that gives a loop another round names the loop, and no other question does"
            : null;
}

/// <summary>How a question's id is spelled: <c>q&lt;n&gt;</c> from 1, in the order raised.</summary>
public static class FlowQuestionIds
{
    /// <summary>What a question's id begins with, before its place.</summary>
    internal const string IdPrefix = "q";

    /// <summary>Whether <paramref name="id"/> is a question's id as this build spells it.</summary>
    public static bool IsWellFormed(string? id) => OrchestrationRules.IsNumbered(id, IdPrefix);

    /// <summary>The id the <paramref name="n"/>-th question of a run takes.</summary>
    public static string Of(int n) => OrchestrationRules.Numbered(IdPrefix, n);

    /// <summary>Where <paramref name="id"/> stands among a run's questions, from 1, in the order raised; null where it is no question's id.</summary>
    /// <param name="id">The question's id.</param>
    public static int? PlaceOf(string? id) => OrchestrationRules.PlaceOf(id, IdPrefix);
}

/// <summary>
/// Every question the run raised and every answer it was given, the open ones among them - the one owner of what a
/// question said, what was recommended, who answered and what the engine did, an answer handed over through the inbox among
/// them: one it took under its entry's id (<see cref="FlowAnswerBy.Inbox"/>), one it refused in <see cref="Refused"/>.
/// Created empty with the run, outside every directory an agent may write, and kept as a log of its changes,
/// <c>questions.jsonl</c> (<see cref="FlowQuestionsChange"/>). A step's own record lists only the ids of the questions its step raised. Its texts are masked before
/// they are here: an agent's as its answer is taken, and a person's words as the engine is given them
/// (<see cref="FlowCoordinator.PersonsWordsMasked"/>), by the session's masks.
/// </summary>
/// <param name="Schema">The record's schema whole, 1; a log of its changes says its own.</param>
/// <param name="Run">The run's name.</param>
/// <param name="UpdatedAt">When its last change was written; the least time there is where none was.</param>
/// <param name="Questions">Every question in the order raised, answered, open and withdrawn alike.</param>
/// <param name="Refused">Every answer handed over through the inbox that the run did not take, in the order refused; null where none was.</param>
public sealed record FlowQuestionsFile(
    int Schema,
    string Run,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset UpdatedAt,
    IReadOnlyList<FlowQuestionEntry> Questions,
    IReadOnlyList<FlowRefusedAnswer>? Refused = null) : IOwnedRecord<FlowQuestionsFile, FlowQuestionsChange>
{
    /// <summary>The questions by the inbox entries their answers were handed over under.</summary>
    private KeptIndex<FlowQuestionEntry, string> _took;

    /// <summary>What is wrong with this record read whole; null when nothing is.</summary>
    public string? Problem()
        => new SchemaAlone(Schema).Problem(1)
            ?? (string.IsNullOrWhiteSpace(Run) ? "its run is empty"
            : Whole()?.Problem(Begun(Run)));

    /// <summary>The schema the log of its changes says.</summary>
    static int ILoggedRecord<FlowQuestionsFile, FlowQuestionsChange>.LogSchema => 2;

    /// <summary>The record of a run before any question.</summary>
    /// <param name="run">The run's name.</param>
    public static FlowQuestionsFile Begun(string run) => new(1, run, default, []);

    /// <summary>The record with <paramref name="line"/> taken in: each question it names over the one of its id, or after the last, and each answer it refused after the last.</summary>
    /// <param name="line">The change, which may follow what the record holds (<see cref="FlowQuestionsChange.Problem"/>).</param>
    public FlowQuestionsFile With(FlowQuestionsChange line)
    {
        ArgumentNullException.ThrowIfNull(line);

        IReadOnlyList<FlowQuestionEntry> put = line.Put ?? [];
        var questions = RecordEntries<FlowQuestionEntry>.Over(Questions).With([], put);

        return this with
        {
            UpdatedAt = line.At,
            Questions = questions,
            Refused = line.Refused is { Count: > 0 } refused ? RecordEntries<FlowRefusedAnswer>.Over(Refused ?? []).With([], refused) : Refused,
            _took = _took.With(Questions, questions, questions.PlacesOf(put)),
        };
    }

    /// <summary>Every question and every refused answer of the record as one change; null where it holds none.</summary>
    public FlowQuestionsChange? Whole() => Change(Questions, Refused ?? []);

    /// <summary>The questions raised, answered or changed since <paramref name="before"/>, and the answers refused, as one change; null where there were none.</summary>
    /// <param name="before">The record before.</param>
    public FlowQuestionsChange? Since(FlowQuestionsFile before)
    {
        ArgumentNullException.ThrowIfNull(before);

        return Change(
            RecordEntries<FlowQuestionEntry>.Over(Questions).PutSince(RecordEntries<FlowQuestionEntry>.Over(before.Questions)),
            RecordEntries<FlowRefusedAnswer>.Over(Refused ?? []).PutSince(RecordEntries<FlowRefusedAnswer>.Over(before.Refused ?? [])));
    }

    private FlowQuestionsChange? Change(IReadOnlyList<FlowQuestionEntry> put, IReadOnlyList<FlowRefusedAnswer> refused)
        => put.Count + refused.Count == 0 ? null : new(UpdatedAt, put.Count == 0 ? null : put, refused.Count == 0 ? null : refused);

    /// <summary>The questions the run leaves open, in the order raised.</summary>
    public IReadOnlyList<FlowQuestionEntry> Open => [.. Questions.Where(question => question.State == "open")];

    /// <summary>
    /// What the run did with the answer handed over under the inbox entry <paramref name="inbox"/>, as this file records it
    /// under the entry's id: the question it took it as an answer of, or the refusal it wrote for it - both null where the
    /// run has not weighed it yet.
    /// </summary>
    /// <param name="inbox">The inbox entry's id.</param>
    public (FlowQuestionEntry? Took, FlowRefusedAnswer? Refused) Weighed(string inbox)
        => (
            _took.Of(Questions, question => question.Inboxes).Of([inbox]).FirstOrDefault(),
            RecordEntries<FlowRefusedAnswer>.Of(Refused ?? [], inbox));

    /// <summary>The entry named, or null where the file holds none.</summary>
    public FlowQuestionEntry? Of(string id) => RecordEntries<FlowQuestionEntry>.Of(Questions, id);
}

/// <summary>One change of the run's questions and answers, as a line of <c>questions.jsonl</c> holds it.</summary>
/// <param name="At">When it was written.</param>
/// <param name="Put">Each question raised, answered or changed, whole, in the order raised; null where none was.</param>
/// <param name="Refused">Each answer handed over through the inbox that the run did not take, in the order refused; null where none was.</param>
public sealed record FlowQuestionsChange(
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset At,
    IReadOnlyList<FlowQuestionEntry>? Put = null,
    IReadOnlyList<FlowRefusedAnswer>? Refused = null) : ILoggedLine<FlowQuestionsFile>
{
    /// <summary>
    /// Why this change may not follow what <paramref name="file"/> holds, said of the record as its subject; null where it
    /// may: each question and each refusal right by itself, and each inbox entry what the run did with once.
    /// </summary>
    /// <param name="file">The record as the changes before this one left it.</param>
    public string? Problem(FlowQuestionsFile file)
    {
        ArgumentNullException.ThrowIfNull(file);

        IReadOnlyList<FlowQuestionEntry> put = Put ?? [];
        IReadOnlyList<FlowRefusedAnswer> refused = Refused ?? [];
        var ids = new HashSet<string>(StringComparer.Ordinal);

        return put.Count + refused.Count == 0 ? "it makes and changes nothing"
            : put.FirstOrDefault(question => question.Problem() is not null) is { } wrong ? $"its question '{wrong.Id}': {wrong.Problem()}"
            : !put.All(question => ids.Add(question.Id)) ? "one id holds two questions"
            : refused.FirstOrDefault(answer => answer.Problem() is not null) is { } unsound ? $"its refused answer '{unsound.Inbox}': {unsound.Problem()}"
            : Twice() is { } twice ? $"inbox entry '{twice}' is recorded twice, and the run weighs an entry once"
            : null;

        // Of the entries this line names alone: one it names twice, or one the record holds already otherwise than in a question it puts again.
        string? Twice()
        {
            var met = new HashSet<string>(StringComparer.Ordinal);

            return put.SelectMany(question => question.Inboxes)
                .Concat(refused.Select(answer => answer.Inbox))
                .FirstOrDefault(inbox => !met.Add(inbox) || (file.Weighed(inbox) is var (took, not) && (not is not null || (took is not null && !ids.Contains(took.Id)))));
        }
    }
}

/// <summary>
/// The next step an open question takes, as every document of the run names it and every refusal of an answer says it
/// (<see cref="FlowAnswerRules.NextStepOf"/>, <see cref="FlowAnswerRules.NextStepSaid"/>).
/// </summary>
public enum FlowNextStep
{
    /// <summary>It owes nothing: <c>answer-orchestrator</c> answers it.</summary>
    Answer,

    /// <summary>
    /// Its advisor seeks the recommendation now - or a live engine's start does, which seeks every one the run owes before
    /// it weighs an answer to a question owing one: an answer is taken at once, or as the start seeks it, and ends the asking.
    /// </summary>
    AnswerWhileAdvised,

    /// <summary>A live engine's pause defers its recommendation, which the pause seeks once complete: it is answered then, and <c>abort</c> is taken now.</summary>
    AfterThePause,

    /// <summary>No engine runs the run, or a gone one: <c>resume-orchestrator</c> seeks its recommendation first, and <c>abort</c> is taken now.</summary>
    Resume,

    /// <summary>No engine that goes on runs the run, and an idea a person typed waits: <c>resume-orchestrator</c> has it weighed, and any answer is taken now.</summary>
    ResumeToWeigh,

    /// <summary>The engine is stopping, and seeks none: <c>resume-orchestrator</c> seeks its recommendation once the engine has gone, and <c>abort</c> is taken now.</summary>
    ResumeOnceGone,
}

/// <summary>
/// The rules every path into an answer is held to - <c>answer-orchestrator</c> before anything of the run is touched,
/// and the engine where it weighs an answer handed over, or a change of one - written once, so the command and the
/// engine never disagree about what an answer may be.
/// </summary>
public static class FlowAnswerRules
{
    /// <summary>
    /// Why <paramref name="answer"/>, with <paramref name="text"/>, is no answer the question <paramref name="question"/>
    /// takes; null where it is one. The answer is one of the question's own - <c>abort</c> among them for a first answer,
    /// whatever the kind, and never for a changed one, for a run is ended by <c>stop-orchestrator</c> and gone on with by
    /// <c>resume-orchestrator</c>. An answer whose option takes a text is given one, and one whose option takes none is
    /// given none, whatever the question's kind: a text no step reads would be recorded and never read.
    /// </summary>
    /// <param name="question">The question's id, for the words.</param>
    /// <param name="options">The answers the question takes, as its record holds them: each with whether it takes a text.</param>
    /// <param name="answer">The answer given.</param>
    /// <param name="text">The text given with it; a blank one reads as none.</param>
    /// <param name="change">Whether it changes an answer already given (<see cref="ProblemOfAChange"/>).</param>
    public static string? Problem(string question, IReadOnlyList<FlowQuestionOption> options, string answer, string? text, bool change = false)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (change && answer == "abort")
        {
            return "'abort' does not change an answer: a run is ended by stop-orchestrator, and one an abort ended is gone on with by resume-orchestrator";
        }

        var option = options.FirstOrDefault(option => string.Equals(option.Answer, answer, StringComparison.Ordinal));

        if (option is null && (change || answer != "abort"))
        {
            return $"'{answer}' is not one of the answers '{question}' takes: {Offered()}";
        }

        var given = TextOf(text);

        if (option is { Text: true } && given is null)
        {
            return $"'{answer}' is an answer '{question}' takes with a text; give one";
        }

        if (option is not ({ Text: true } or { TextOptional: true }) && given is not null)
        {
            return $"'{answer}' is an answer '{question}' takes with no text; give none";
        }

        return null;

        string Offered() => string.Join(", ", options.Select(option => option.Answer).Where(taken => !change || taken != "abort"));
    }

    /// <summary>
    /// Why <paramref name="answer"/>, with <paramref name="text"/>, does not change the answer <paramref name="set"/> stands
    /// answered by; null where it does. It is one the question takes (<see cref="Problem"/>), and it changes what the run
    /// carries out (<see cref="FlowAnswerTaken.Of"/>), whatever word each was given in: an idea that became an answer, a
    /// workaround and an agent's yes are the answer they were carried out as.
    /// </summary>
    /// <param name="set">The question, answered.</param>
    /// <param name="answer">The new answer, as the question offers it.</param>
    /// <param name="text">The text given with it, masked as the run's records keep it; a blank one reads as none.</param>
    /// <param name="masked">Masks the text the standing answer was given, which an earlier release kept as it was typed; null where nothing is masked.</param>
    internal static string? ProblemOfAChange(FlowQuestion set, string answer, string? text, Func<string, string>? masked = null)
    {
        ArgumentNullException.ThrowIfNull(set);

        if (Problem(set.Id, set.Held, answer, text, change: true) is { } problem)
        {
            return problem;
        }

        var (standing, taken) = (set.Given[^1], FlowAnswerTaken.Of(set, answer, TextOf(text)));

        return (taken.Answer, taken.Text) == (standing.Answer, standing.Text is { } stood && masked is not null ? masked(stood) : standing.Text)
            ? $"'{answer}' is the answer '{set.Id}' already has; a changed answer changes it"
            : null;
    }

    /// <summary>
    /// The answer a person gave as they gave it: the word, or - where they typed a text and no word - their own idea
    /// (<see cref="FlowQuestions.Idea"/>).
    /// </summary>
    /// <param name="answer">The word given; null where none was.</param>
    /// <param name="text">The text given.</param>
    /// <returns>The answer; null where neither was given.</returns>
    public static string? WordOf(string? answer, string? text) => TextOf(answer) ?? (TextOf(text) is null ? null : FlowQuestions.Idea);

    /// <summary>The text an answer is given, as every record holds it: none where it is blank.</summary>
    /// <param name="text">The text as it was given.</param>
    public static string? TextOf(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

    /// <summary>
    /// Whether a question of <paramref name="kind"/> carries its recommendation within it and is never put to the advisor:
    /// an agent's <c>ask</c>, and a <c>pause</c> step's that shows an upstream step's questions.
    /// </summary>
    /// <param name="kind">The question's kind.</param>
    /// <param name="agentQuestions">How many questions an agent or a step's output wrote into it.</param>
    public static bool CarriesItsOwn(string kind, int agentQuestions) => kind == "ask" || agentQuestions > 0;

    /// <summary>
    /// Whether a question still owes the recommendation it is to be answered with: none sought yet, one a session that
    /// ended left sought, one deferred by a pause under way or a stop, or one the reached budget withholds - never one given, obtained or not, nor an
    /// agent's own question, which carries its own (<see cref="CarriesItsOwn"/>), nor the budget's, which asks for more money
    /// and so spends none on an advisor (<see cref="FlowRecommendation.SpendsNone"/>). The one owner of the rule: the engine
    /// seeks advice by it, and a person's answer is held to it (<see cref="Unrecommended"/>).
    /// </summary>
    /// <param name="kind">The question's kind.</param>
    /// <param name="recommendation">The recommendation it carries; null, as an older questions file may hold it, reads as none sought.</param>
    /// <param name="agentQuestions">How many questions an agent or a step's output wrote into it.</param>
    public static bool OwesRecommendation(string kind, FlowRecommendation? recommendation, int agentQuestions)
        => (recommendation ?? FlowRecommendation.NotSought).State is "notSought" or "sought" or "deferred" or "overBudget"
            && kind != FlowQuestions.RunBudget
            && !CarriesItsOwn(kind, agentQuestions);

    /// <summary>
    /// The next step the open question <paramref name="question"/> takes, as a reader of the run's records names it with
    /// what the run's engine is doing (<see cref="OrchestratorService.EngineOf(OrchestrationStore, FlowRunOwner, OrchestratorLayout)"/>,
    /// the rule <c>answer-orchestrator</c>'s look at the run's owner applies): the one owner of the step every document of
    /// the run names - <c>ask-orchestrator-status</c>'s waits, the report's what is left for a person, which the analyst
    /// is handed too. A question that owes nothing - or whose advice the reached budget withholds, for no one has to allow more
    /// money to answer it (<see cref="FlowRecommendation.OverBudget"/>) - is answered (<see cref="FlowNextStep.Answer"/>), or, where a person's idea
    /// waits on it and no engine goes on to weigh it, resumed (<see cref="FlowNextStep.ResumeToWeigh"/>). One that still owes the
    /// recommendation it is answered with (<see cref="OwesRecommendation"/>) is, with no engine running the run or a gone
    /// one, the resume's, which seeks it first - no advisor seeks one between sessions (<see cref="FlowNextStep.Resume"/>);
    /// with an engine that is stopping, the resume's once the engine has gone, for a stop starts no advice and ends every
    /// one under way (<see cref="FlowNextStep.ResumeOnceGone"/>); with a live engine that is starting - whatever the session
    /// before it left the question saying, sought, deferred or never sought - answered as its start seeks it, for the start
    /// seeks every recommendation the run owes and weighs an answer to a question owing one only then, which takes it and
    /// ends the asking: its state says starting only while its start takes such an answer, never once a stop or a pause is
    /// asked of it, which would refuse it (<see cref="FlowState.Starting"/>, decided by the rule the start weighs it by); with
    /// a live engine whose advisor seeks it now (<c>sought</c>), answered at once, the answer ending the
    /// asking - and so with a running engine whose record does not say it deferred, for a running engine seeks a
    /// recommendation as it raises the question (<see cref="FlowNextStep.AnswerWhileAdvised"/>); and with a live engine that
    /// is pausing or recording what its complete pause left running - or running, its recommendation deferred, which only a
    /// pause asked does - answered once the pause's advice is given, which a complete pause seeks before its session ends
    /// (<see cref="FlowNextStep.AfterThePause"/>).
    /// <c>abort</c> is taken now wherever a recommendation is owed. The engine names the step it refuses an answer with from
    /// its own state, which it knows (<see cref="Unrecommended"/>), and every step is said in one wording (<see cref="NextStepSaid"/>).
    /// </summary>
    /// <param name="question">The open question, as <c>questions.jsonl</c> holds it.</param>
    /// <param name="engine">What the run's engine is doing.</param>
    public static FlowNextStep NextStepOf(FlowQuestionEntry question, FlowEngineState engine)
    {
        ArgumentNullException.ThrowIfNull(question);
        ArgumentNullException.ThrowIfNull(engine);

        var recommendation = question.Recommendation ?? FlowRecommendation.NotSought;

        if (!OwesRecommendation(question.Kind, recommendation, (question.Questions ?? []).Count) || recommendation.State == FlowRecommendation.OverBudget.State)
        {
            return engine.State is FlowEngineState.None or FlowEngineState.Gone or FlowEngineState.Stopping && (question.Ideas ?? []).Any(idea => idea.State == FlowIdea.Waiting)
                ? FlowNextStep.ResumeToWeigh
                : FlowNextStep.Answer;
        }

        return engine.State switch
        {
            FlowEngineState.None or FlowEngineState.Gone => FlowNextStep.Resume,
            FlowEngineState.Stopping => FlowNextStep.ResumeOnceGone,
            FlowEngineState.Starting => FlowNextStep.AnswerWhileAdvised,
            _ when recommendation.State == "sought" => FlowNextStep.AnswerWhileAdvised,
            FlowEngineState.Pausing or FlowEngineState.Recording => FlowNextStep.AfterThePause,
            _ when recommendation.State == "deferred" => FlowNextStep.AfterThePause,
            _ => FlowNextStep.AnswerWhileAdvised,
        };
    }

    /// <summary>
    /// The next step <paramref name="step"/> of the open question <paramref name="question"/> in words: the one wording
    /// every document of the run says it in, each showing a command line as it shows every other (<paramref name="command"/>).
    /// The answer, with <c>answer-orchestrator</c>; while the advisor seeks the recommendation, the answer taken now and
    /// ending the asking; and where the recommendation is still owed, who seeks it - the pause once complete, the resume,
    /// or the resume once a stopping engine has gone - the answer to give then, and <c>abort</c>, taken now.
    /// </summary>
    /// <param name="step">The step (<see cref="NextStepOf"/>).</param>
    /// <param name="run">The run's name; null where the run was given none, and the command lines name it as <c>&lt;run&gt;</c>.</param>
    /// <param name="question">The question's id.</param>
    /// <param name="command">Shows one command line from the command and its arguments; null for the plain words, as a refusal and the report say them.</param>
    public static string NextStepSaid(FlowNextStep step, string? run, string question, Func<string, string[], string>? command = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);

        var shown = command ?? Plain;
        var answer = shown(FlowService.AnswerCommand, [RunOf(run), "<answer>", "--question", question]);

        return step switch
        {
            FlowNextStep.Answer => $"answer with {answer}",
            FlowNextStep.ResumeToWeigh => $"{shown(FlowService.ResumeCommand, [RunOf(run)])} has your idea weighed, once no engine runs the run, or answer with {answer}",
            FlowNextStep.AnswerWhileAdvised => $"its recommendation is being sought: answer with {answer}, taken now and ending the asking",
            _ => $"its recommendation is still owed - {Owed(step, run, question, shown)}",
        };
    }

    /// <summary>
    /// Why a person's answer to the open question <paramref name="question"/> is not taken while it owes its recommendation
    /// and no advisor is seeking it now; null where it is taken. Every question is answered recommended: an answer given
    /// while the advisor works is taken, and ends the asking - one handed over as a session starts waits for the advice the
    /// start seeks, and is taken then - but one given while nothing seeks the recommendation is refused, nothing answered,
    /// naming the step that seeks it first - the resume between sessions, the resume once the engine has gone where a stop
    /// ends the session - a stop once the pause is complete among them, after which the pause seeks none, and one asked as
    /// the session starts, which then seeks none - and the pause once it is complete while a pause under way defers it - in
    /// the one wording every document says the step in (<see cref="NextStepSaid"/>). <c>abort</c> is taken whatever the
    /// recommendation's state: it settles nothing of the question, which stays open with its recommendation owed. The
    /// command, before anything of the run is touched, and the engine, as it weighs a person's answer, hold an answer to
    /// this one rule, each naming the step from what it knows of the engine: the command with no engine running the run
    /// (<see cref="NextStepOf"/>), the engine from its own state.
    /// </summary>
    /// <param name="run">The run's name, for the words; null where the run was given none.</param>
    /// <param name="question">The question's id.</param>
    /// <param name="answer">The answer given.</param>
    /// <param name="step">The step the question takes next: <see cref="FlowNextStep.Answer"/>, <see cref="FlowNextStep.ResumeToWeigh"/> or <see cref="FlowNextStep.AnswerWhileAdvised"/> where it owes nothing or its advisor seeks it now, which takes the answer.</param>
    public static string? Unrecommended(string? run, string question, string answer, FlowNextStep step)
    {
        if (step is FlowNextStep.Answer or FlowNextStep.ResumeToWeigh or FlowNextStep.AnswerWhileAdvised || answer == "abort")
        {
            return null;
        }

        var named = run is { Length: > 0 } ? $"question '{question}' of run '{run}'" : $"question '{question}'";
        return $"{named} still owes the recommendation it is answered with, so nothing was answered - {Owed(step, run, question, Plain)}";
    }

    /// <summary>
    /// The words of a step whose question still owes its recommendation: who seeks it, the answer to give then, and
    /// <c>abort</c>, taken now.
    /// </summary>
    private static string Owed(FlowNextStep step, string? run, string question, Func<string, string[], string> shown)
    {
        var resume = shown(FlowService.ResumeCommand, [RunOf(run)]);
        var seeker = step switch
        {
            FlowNextStep.AfterThePause => "the run seeks it once its pause is complete",
            FlowNextStep.ResumeOnceGone => $"the stop under way seeks none, and {resume} seeks it first once the engine has gone",
            _ => $"no advisor seeks one between sessions, and {resume} seeks it first",
        };

        return $"{seeker}; answer with {shown(FlowService.AnswerCommand, [RunOf(run), "<answer>", "--question", question])} then, "
            + $"and {shown(FlowService.AnswerCommand, [RunOf(run), "abort", "--question", question])} is taken now";
    }

    /// <summary>A command line in plain words: the command and its arguments, as a refusal and the report say them.</summary>
    private static string Plain(string command, string[] arguments) => string.Join(' ', [command, .. arguments]);

    /// <summary>The run as a command line names it: its name, or <c>&lt;run&gt;</c> where it was given none.</summary>
    private static string RunOf(string? run) => run is { Length: > 0 } ? run : "<run>";

    /// <summary>
    /// Why the set <paramref name="set"/> can have its answer changed no more; null where it can. A set is changed one
    /// time, and the run's plan updates are the authority on it: an update that changes the set's answer - queued, under
    /// way, done or failed, every one but a refused one, which changed nothing - holds its one change, whether or not the
    /// set's own record holds the change yet, for a crash may come between the update's entry and the set's record; and a
    /// set whose own record holds a replaced answer was changed, said with when. The command, and the engine where it
    /// takes a change and where it takes a queued one up again, hold a change to this one rule.
    /// </summary>
    /// <param name="run">The run's name, for the words.</param>
    /// <param name="set">The set's question id.</param>
    /// <param name="replacedAt">When the set's own record says its first answer was replaced; null where it says none was.</param>
    /// <param name="updates">Every plan update the run has taken.</param>
    /// <param name="taking">The update being taken up again, which is not counted against itself; null for a change being given.</param>
    public static string? ChangedAlready(string? run, string set, DateTimeOffset? replacedAt, IEnumerable<FlowUpdateEntry> updates, string? taking = null)
    {
        ArgumentNullException.ThrowIfNull(updates);

        if (replacedAt is { } changed)
        {
            return $"question '{set}' of run '{run}' had its answer changed already, at {FlowTimeConverter.Written(changed)}; a set is changed one time";
        }

        return updates.FirstOrDefault(update => update.Cause == FlowUpdateCauses.ChangedAnswer
                && string.Equals(update.Question, set, StringComparison.Ordinal)
                && update.State != FlowUpdateStates.Refused
                && !string.Equals(update.Id, taking, StringComparison.Ordinal)) is { } holds
            ? $"question '{set}' of run '{run}' has its answer changed already - update {holds.Id} holds the change, taken at {FlowTimeConverter.Written(holds.TakenAt)}; a set is changed one time"
            : null;
    }

    /// <summary>
    /// The last set a person answered: the question whose newest answer by a person is the newest of all the run's,
    /// answered and standing - the one set a changed answer may change. Two answers given in one second, which their
    /// times kept to the second cannot tell apart, are told apart by the order the run recorded them in
    /// (<see cref="FlowAnswerRecord.Order"/>). An answer the configuration or the run's input gave is no set, and is
    /// never counted; nor is what a person answered of an older issue, which the run carries out at once and no plan update
    /// follows, or of their disagreement with a work item, which a plan update of its own carries out. Null where no person
    /// has answered the run.
    /// </summary>
    /// <param name="questions">Every question the run raised, with every answer each was given.</param>
    public static FlowQuestionEntry? LastSetAnswered(IEnumerable<FlowQuestionEntry> questions)
    {
        ArgumentNullException.ThrowIfNull(questions);

        FlowQuestionEntry? last = null;
        (DateTimeOffset At, int Order)? newest = null;

        foreach (var entry in questions.Where(entry => entry.State == "answered" && entry.Kind is not (FlowQuestions.OlderIssue or FlowQuestions.Disagreement)))
        {
            foreach (var answer in entry.Answers.Where(answer => answer.By?.Who == "person"))
            {
                var given = (answer.At, answer.Order ?? 0);

                if (newest is not { } standing || given.CompareTo(standing) > 0)
                {
                    last = entry;
                    newest = given;
                }
            }
        }

        return last;
    }

    /// <summary>Why a run has no set to change: no person answered it.</summary>
    /// <param name="run">The run's name.</param>
    public static string NoSetToChange(string? run) => $"no answer of run '{run}' was given by a person, so there is no set to change";
}

/// <summary>
/// What each answer a question takes does, in a person's words, as the option is shown with it: by the question's kind,
/// for one word does another thing for another kind. A <c>pause</c> step's options are its workflow's own words, so each
/// is said by what the engine does with it: the steps after it go by the answer.
/// </summary>
public static class FlowAnswerDoes
{
    private const string Fails = "the step counts as failed, and the run goes on as its workflow says for a failure";
    private const string Skips = "the step is left out, and what waits on it goes on without it";
    private const string StartsOver = "the agent starts this step over, in a new attempt";
    private const string FixesTheFold = "what kept the step from applying goes to the run's recovery with the solution, and the step runs again";
    private const string TriesAgain = "the step is tried again, which helps once what the question names was put right";

    private static readonly IReadOnlyDictionary<(string Kind, string Answer), string> Sentences = new Dictionary<(string Kind, string Answer), string>
    {
        [("loopBound", "more")] = "the loop goes round once more",
        [("loopBound", "accept")] = "the loop ends with what it has reached, and the run goes on",
        [("visitBound", "more")] = "the step that answered it runs once more",
        [("visitBound", "accept")] = "what happened is taken as it is, and the run goes on without another run of the step that answered it",
        [("visitBound", "fail")] = Fails,
        [("recoveryBound", "more")] = "the recovery tries once more to put the failure right",
        [("recoveryBound", FlowQuestions.Fix)] = "the recovery tries once more, told the solution",
        [("loopBound", FlowQuestions.Fix)] = "the loop goes round once more, its agents told the solution",
        [("visitBound", FlowQuestions.Fix)] = "the step that puts it right runs once more, its agent told the solution",
        [("failure", FlowQuestions.Fix)] = "it is put right by the solution: an agent's own step starts over told it, a triage's issue is fixed by it, any other step's failure goes to the run's recovery with it, and the step runs again",
        [("foldConflicts", FlowQuestions.Fix)] = FixesTheFold,
        [("foldTwoChanges", FlowQuestions.Fix)] = FixesTheFold,
        [("foldNewRows", FlowQuestions.Fix)] = FixesTheFold,
        [("foldLostRows", FlowQuestions.Fix)] = FixesTheFold,
        [("foldOverCells", FlowQuestions.Fix)] = FixesTheFold,
        [(FlowQuestions.FoldOutside, FlowQuestions.Fix)] = FixesTheFold,
        [("recoveryBound", "skip")] = Skips,
        [("openAgents", FlowQuestions.Yes)] = "go back: the run goes back once none of those agents is open, and asks again while one is",
        [("openAgents", FlowQuestions.No)] = "do not go back: the run goes on from where it is, and those agents stay open",
        [("foldNewRows", "allow")] = "the step is checked again and goes on with the new rows the question names",
        [("foldNewRows", "retry")] = TriesAgain,
        [("foldNewRows", "fail")] = Fails,
        [("foldLostRows", "allow")] = "the step is checked again and goes on without the rows the question names, which are lost",
        [("foldLostRows", "retry")] = TriesAgain,
        [("foldOverCells", "allow")] = "the step is checked again and goes on, writing over the cells the question names",
        [("foldOverCells", "retry")] = TriesAgain,
        [("foldTwoChanges", "merge")] = "the step is checked again and goes on, with both changes to each path the question names merged",
        [("foldTwoChanges", "retry")] = TriesAgain,
        [("foldTwoChanges", "fail")] = Fails,
        [("foldConflicts", "retry")] = TriesAgain,
        [("foldConflicts", "fail")] = Fails,
        [("foldOutside", "allow")] = "the step is checked again and goes on, writing the paths the question names as well",
        [("foldOutside", "retry")] = TriesAgain,
        [("foldOutside", "fail")] = Fails,
        [("turnLimit", "retry")] = StartsOver,
        [("turnLimit", "more")] = "the agent goes on where it stopped, with as many turns once again",
        [("turnLimit", "skip")] = Skips,
        [("turnLimit", "fail")] = Fails,
        [("stepBudget", "retry")] = StartsOver,
        [("stepBudget", "more")] = "the agent goes on where it stopped, with the step's budget once again",
        [("stepBudget", "skip")] = Skips,
        [("stepBudget", "fail")] = Fails,
        [("truncated", "retry")] = StartsOver,
        [("truncated", "more")] = "the agent goes on where its answer was cut off",
        [("truncated", "skip")] = Skips,
        [("truncated", "fail")] = Fails,
        [("contextLimit", "retry")] = StartsOver,
        [("contextLimit", "compact")] = "the agent goes on with the same work, from a shortened form of its conversation",
        [("contextLimit", "skip")] = Skips,
        [("contextLimit", "fail")] = Fails,
        [("runBudget", FlowQuestions.Yes)] = "go on: each amount of the run's budget is allowed once again",
        [("runBudget", FlowQuestions.No)] = "do not go on: the run stops here, what is running is ended, and nothing more is started",
        [("noChecks", "retry")] = "the run waits again for checks to appear",
        [("noChecks", "accept")] = "the run goes on, though no check ran",
        [("noChecks", "fail")] = Fails,
        [("checksUnsettled", "retry")] = "the run waits for the checks again",
        [("checksUnsettled", "accept")] = "the run goes on with the checks as they stand",
        [("checksUnsettled", "fail")] = Fails,
        [("checksPending", "more")] = "the run waits for the checks once more, as long as before",
        [("checksPending", "accept")] = "the run goes on with the checks as they stand",
        [("checksPending", "fail")] = Fails,
        [("failure", "retry")] = "the step runs again, which helps once what made it fail was put right",
        [("failure", FlowQuestions.GoOn)] = "the step runs again and waits for that fix no more, whichever of its visits meets the issue: the fix is made after it",
        [("failure", "skip")] = Skips,
        [("ask", "decide")] = "the agent goes on with what it recommended",
        [(FlowQuestions.BuildOutputs, FlowQuestions.Choose)] = "the file the text names, by its number in the list or its path, is written into config.json as what the build makes, committed, and the step runs again",
        [(FlowQuestions.BuildOutputs, "retry")] = "nothing is written, and the step runs again, which helps once you put right what the question names",
        [(FlowQuestions.CompilerId, FlowQuestions.Yes)] = "take it: the compiler CMake found is written into config.json as the toolchain's compilerId, committed, and the step runs again",
        [(FlowQuestions.CompilerId, FlowQuestions.No)] = "do not take it: nothing is written, and the step runs again, which helps once CMake is given the compiler the toolchain declares",
        [(FlowQuestions.CompilerId, "retry")] = "nothing is written, and the step runs again, which helps once CMake is given the compiler the toolchain declares",
        [(FlowQuestions.Submodule, FlowQuestions.Yes)] = "this run may change the submodule: it commits there on a branch of its own, pushes that and opens a pull request there, and the step goes on",
        [(FlowQuestions.Submodule, FlowQuestions.No)] = "nothing is written there: the step fails, and the run goes on from that as its workflow says",
        [(FlowQuestions.SubmoduleKept, "retry")] = "the plan is checked again, which helps once you put right what the question names",
        [(FlowQuestions.SubmoduleKept, FlowQuestions.Without)] = "the plan is to do without it: the check gives what the question names as a problem of the plan, which is then made anew",
        [(FlowQuestions.PathTooLong, "retry")] = "the step runs again, which helps once you put right what the question names",
        [(FlowQuestions.LaunchElsewhere, "retry")] = "the step runs again now, and waits again where the other launch still runs; the run does this itself once that has ended",
        [(FlowQuestions.LaunchElsewhere, "fail")] = Fails,
        [(FlowQuestions.OlderIssue, "fix")] = "this run builds, reviews and folds the solution, as a piece of work of its own; with a text, the solution the text gives",
        [(FlowQuestions.OlderIssue, FlowQuestions.Workaround)] = "this run builds, reviews and folds the workaround, not the solution; what it leaves unsolved is kept as still open",
        [(FlowQuestions.OlderIssue, FlowQuestions.Plan)] = "this run makes a plan of the fix and gives you its file, changing no code; with a text, a plan of the solution the text gives",
        [(FlowQuestions.OlderIssue, "ignore")] = "nothing is built, planned or filed; the run's list says it was ignored and by whom, and no later run asks of it again unless it has grown worse",
        [(FlowQuestions.Disagreement, FlowQuestions.Keep)] = "the work item stays as it is, and nothing of the plan changes",
        [(FlowQuestions.Disagreement, FlowQuestions.Mine)] = "your way, as you first said it, is planned and done all the same, against the work item as it stands then; the reason against it is kept in the report",
    };

    /// <summary>
    /// What <paramref name="answer"/> to a question of <paramref name="kind"/> does: <c>abort</c> the same for every kind;
    /// an answer that is no kind's own - a <c>pause</c> step's option - by what the run goes on by.
    /// </summary>
    /// <param name="kind">The question's kind.</param>
    /// <param name="answer">The answer, as the question's options spell it.</param>
    /// <param name="text">Whether the answer takes a text.</param>
    public static string Of(string kind, string answer, bool text = false)
        => answer == "abort" ? "the run stops here: what is running is ended, and nothing more is started"
            : answer == FlowQuestions.Idea ? $"your own words in the text: {WhoWeighs(kind)} weighs them against the code and the run's record, and the run goes on by the answer that carries them out, or asks again saying why they do not hold"
            : Sentences.TryGetValue((kind, answer), out var sentence) ? sentence
            : answer == FlowQuestions.Plan ? "this run makes a plan of the solution and gives you its file, changing no code, and the question stays open for what you decide by it; with a text, a plan of the solution the text gives"
            : OfAPause(answer, text);

    /// <summary>
    /// What a person is told before an idea they typed to a question of <paramref name="kind"/> is weighed, where the run is past
    /// its budget's reserve: theirs is the one advice paid for then.
    /// </summary>
    /// <param name="kind">The question's kind.</param>
    public static string WeighedBeyondTheBudget(string kind)
        => $"{WhoWeighs(kind)} weighs it at a cost beyond the run's budget, which is reached";

    /// <summary>Who weighs a person's own idea typed to a question of <paramref name="kind"/>: the run's advisor, save of a disagreement with a work item, which the step that plans an update judges as it judged the first.</summary>
    /// <param name="kind">The question's kind.</param>
    public static string WhoWeighs(string kind)
        => kind == FlowQuestions.Disagreement ? "the step that plans an update" : "the run's advisor";

    /// <summary>What an option a <c>pause</c> step declares does: the step is done, and the steps after it read the answer, and its text where it takes one.</summary>
    /// <param name="option">The option.</param>
    /// <param name="text">Whether it takes a text.</param>
    /// <param name="round">Whether it has the loop around the step go round once more.</param>
    /// <param name="ends">Whether it ends the loop the step is in as it stands.</param>
    public static string OfAPause(string option, bool text, bool round = false, bool ends = false)
        => $"{(round ? "the work goes round once more, past its bound too" : ends ? "the loop ends as it stands, what it left said" : "the run goes on")}, and the steps after this one go by the answer '{option}'{(text ? " and by the text you give with it" : string.Empty)}";
}
