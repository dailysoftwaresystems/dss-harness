using DssHarness.Core.Orchestration;
using DssHarness.Core.Output;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// One question a run raises: what was asked, of which step, with the answers it takes, and every answer it was
/// given - by a person or by the configuration - while the run held it. The run's one file of questions and answers
/// on disk is written from these; this is the question itself, as the coordinator holds it.
/// </summary>
/// <param name="Id">The question's id (<c>q1</c>, <c>q2</c>, in the order raised).</param>
/// <param name="Kind">The kind of question it is, one of <see cref="WorkflowValidator.QuestionKinds"/>.</param>
/// <param name="Instance">The instance that asks it, by its id.</param>
/// <param name="Problem">What the question says: the problem, in the engine's own words.</param>
/// <param name="Options">The answers it takes, spelled as the kind spells them.</param>
public sealed class FlowQuestion(string Id, string Kind, string Instance, string Problem, IReadOnlyList<string> Options)
{
    /// <summary>The question's id (<c>q1</c>, <c>q2</c>, in the order raised).</summary>
    public string Id { get; } = Id;

    /// <summary>The kind of question it is, one of <see cref="WorkflowValidator.QuestionKinds"/>.</summary>
    public string Kind { get; } = Kind;

    /// <summary>The instance that asks it, by its id.</summary>
    public string Instance { get; } = Instance;

    /// <summary>What the question says: the problem, in the engine's own words, begun by what it blocks where it does (<see cref="Blocks"/>).</summary>
    public string Problem { get; private set => Set(ref field, value); } = Problem;

    /// <summary>How the last line of an older issue's problem begins, which says beside it what stands still for the answer (<see cref="SayWhatWaits"/>).</summary>
    private const string ThereBefore = "It was there before this run";

    /// <summary>What the issue it asks about blocks, or that it is critical, where it is fixed at once after all; null otherwise.</summary>
    public FlowBlocker? Blocks { get; private set => Set(ref field, value); }

    /// <summary>Why it was withdrawn, where what it asked was settled another way: a sentence that stays true; null otherwise.</summary>
    public string? Withdrawn { get; private set => Set(ref field, value); }

    /// <summary>Keeps why it is withdrawn, as it is.</summary>
    internal void WithdrawnFor(string why) => Withdrawn = why;

    /// <summary>
    /// Has the question say, before anything else, that what it asks about blocks the work, or is critical, and is fixed at
    /// once - and no more what stands still for the answer, for none is waited for; nothing where it says so already.
    /// </summary>
    /// <param name="blocks">What it blocks, or that it is critical.</param>
    internal void SayItIsFixedNow(FlowBlocker blocks)
    {
        if (Blocks is null)
        {
            Problem = $"{blocks.Said()}\n{WithLastLine($"{ThereBefore}.")}";
            Blocks = blocks;
        }
    }

    /// <summary>
    /// The last line of an older issue's problem: what stands still for the answer, in words that stay true once it is given. The one owner of them:
    /// a step waits by its own report that it cannot go on past the issue, whatever the issue's triage found, so what is said is what the run holds.
    /// </summary>
    /// <param name="step">The first step that waits for the answer; null where none does.</param>
    /// <param name="more">How many more wait for it.</param>
    internal static string WhatWaits(string? step, int more)
        => step is null ? $"{ThereBefore}, and no step waits for this answer: the run goes on, and only its end waits for it."
            : more == 0 ? $"{ThereBefore}. '{step}' reported that it cannot go on past it, so it and everything that comes after it stand still at least until this is answered; only what does not come after it goes on meanwhile."
            : $"{ThereBefore}. '{step}' and {ReportText.Counted(more, "more step")} reported that they cannot go on past it, so they and everything that comes after them stand still at least until this is answered; only what does not come after them goes on meanwhile.";

    /// <summary>
    /// What the work an answer to an older issue's question asks for holds up in its turn: a step that runs with nothing beside it (<c>alone</c>),
    /// which waits for the agent of a fix's plan as for any other, for that agent changes no code and yet may have a leg configured, built and listed.
    /// </summary>
    private const string HoldsTheAlone = "What you ask for is work of this run beside the rest: a step that runs alone waits until no agent is at work, the one that makes a plan too, for it may build.";

    /// <summary>What the answer to an older issue's question changes for what waits for it (<see cref="WhatWaits"/>), and what its work holds up.</summary>
    /// <param name="step">The first step that waits for the answer; null where none does.</param>
    /// <param name="more">How many more wait for it.</param>
    internal static string WhatItMeans(string? step, int more)
        => step is null ? $"The run goes on meanwhile; only its end waits for your answer, and for the plan where you ask for one. {HoldsTheAlone}"
            : $"As far as this issue goes, {(more == 0 ? $"'{step}' goes" : $"'{step}' and {ReportText.Counted(more, "more step")} go")} on once the fix or the workaround you ask for is built, and at once where you ask for neither. The run's end waits for your answer too, and for the plan where you ask for one. {HoldsTheAlone}";

    /// <summary>Has an older issue's question say what stands still for the answer now (<see cref="WhatWaits"/>), as the run holds it. Whether that is other than it said.</summary>
    /// <param name="step">The first step that waits for the answer; null where none does.</param>
    /// <param name="more">How many more wait for it.</param>
    internal bool SayWhatWaits(string? step, int more)
    {
        var problem = WithLastLine(WhatWaits(step, more));

        if (problem == Problem)
        {
            return false;
        }

        Problem = problem;
        Means = WhatItMeans(step, more);
        return true;
    }

    /// <summary>The problem with <paramref name="line"/> in the place of its last line.</summary>
    private string WithLastLine(string line) => string.Concat(Problem.AsSpan(0, Problem.LastIndexOf('\n') + 1), line);

    /// <summary>The answers it takes, spelled as the kind spells them.</summary>
    public IReadOnlyList<string> Options { get; } = Options;

    /// <summary>The questions as the run's records are told them, told as this one changes; null until the run holds it.</summary>
    internal FlowQuestionsSaid? Said { get; set; }

    /// <summary>Sets a member the question's record says, and tells of it where the value is another.</summary>
    /// <typeparam name="T">The member's type.</typeparam>
    /// <param name="held">The member as it stands.</param>
    /// <param name="value">The member as it is to be.</param>
    private void Set<T>(ref T held, T value)
    {
        if (!EqualityComparer<T>.Default.Equals(held, value))
        {
            held = value;
            Said?.Told(this);
        }
    }

    /// <summary>Whether the question waits: <c>open</c>, <c>answered</c> where an answer settled it, or <c>withdrawn</c> where a redirect ran its step again before anybody answered.</summary>
    public string State { get; internal set => Set(ref field, value); } = "open";

    /// <summary>When the question was raised.</summary>
    public DateTimeOffset RaisedAt { get; internal set => Set(ref field, value); } = DateTimeOffset.UtcNow;

    /// <summary>What the run tried about it before it asked; null where nothing had been tried.</summary>
    public string? Tried { get; internal set => Set(ref field, value); }

    /// <summary>What the answer changes, as the run's person reads it; null where the run has not said.</summary>
    public string? Means { get; internal set => Set(ref field, value); }

    /// <summary>
    /// Every answer it was given, in the order they were given, and who gave each: each list it hands out is the answers as
    /// they stood when it was read, never changed after - an answer given makes a new one (<see cref="Give"/>) - so a reader
    /// off the engine's loop never reads one the loop is changing.
    /// </summary>
    public IReadOnlyList<FlowAnswerEntry> Given => Volatile.Read(ref _given);

    /// <summary>
    /// The answers it takes as its record holds them: each with what it does and whether it takes a text - the one owner
    /// of which answer needs a text, which the engine and <c>answer-orchestrator</c> both read.
    /// </summary>
    public IReadOnlyList<FlowQuestionOption> Held { get; internal set => Set(ref field, value); } = FlowQuestions.HeldOptionsOf(Kind, null, Options);

    /// <summary>
    /// The handler a <c>visitBound</c> question is about, by its name: what its <c>more</c> grants one more visit, and
    /// what a configured answer of it is counted for; null for every other kind.
    /// </summary>
    public string? Handler { get; internal set => Set(ref field, value); }

    /// <summary>The repeat, by its instance, that goes round once more where an option that says so is answered (<see cref="FlowQuestionOption.Round"/>); null where none does.</summary>
    public string? Loop { get; internal set => Set(ref field, value); }

    /// <summary>Whether <paramref name="answer"/>, one the question offers, has its loop go round once more.</summary>
    /// <param name="answer">The answer, as the question's options spell it.</param>
    internal bool GivesARound(string answer) => Loop is not null && FlowGrants.GivesARound(Held, answer);

    /// <summary>The reason step a <c>runBudget</c> question was asked before, by its instance, which a <c>yes</c> lets start whatever like it came to; null for every other question, and where none was known.</summary>
    public string? Before { get; internal set => Set(ref field, value); }

    /// <summary>Which submodules an answer to it lets the run change; null for a question that lets none.</summary>
    public FlowApproves? Approves { get; internal set => Set(ref field, value); }

    /// <summary>The name of the file, among the run's own plans, that holds the plan it was answered with (<see cref="OrchestratorLayout.FixPlanFile"/>); null until one is made.</summary>
    public string? Plan { get; internal set => Set(ref field, value); }

    /// <summary>Who raised it: a step, about the instance it names, or the engine, about the run itself.</summary>
    public FlowQuestionRaisedBy RaisedBy { get; internal set => Set(ref field, value); } = Instance == FlowQuestions.RunsOwn ? new("engine") : new("step", Instance);

    /// <summary>The questions an agent or a step's output wrote, where there are any; empty for the engine's own.</summary>
    public IReadOnlyList<Agents.AgentQuestion> AgentQuestions { get; internal set => Set(ref field, value); } = [];

    /// <summary>
    /// The recommendation the question carries, and who wrote it - or the plain statement that none was sought. The quick win
    /// it gives beside it (<see cref="FlowRecommendation.Workaround"/>) is an answer of the question's own from then on.
    /// </summary>
    public FlowRecommendation Recommendation
    {
        get;
        internal set
        {
            var held = value is { State: "given", Answer: FlowQuestions.Fix, Text: not null } && Plan is null ? FlowQuestions.WithTheSolution(Kind, Held, "recommended", value.Days) : Held;
            Held = FlowQuestions.WithTheWorkaround(held, value.Workaround);
            Set(ref field, value);
        }
    } = FlowRecommendation.NotSought;

    /// <summary>The question's type, one of <see cref="FlowQuestions.Types"/>.</summary>
    public string Type { get; internal set => Set(ref field, value); } = FlowQuestions.TypeOf(Kind, null, Options);

    /// <summary>Every idea a person typed to it, in the order given, each with what was said of it.</summary>
    public IReadOnlyList<FlowIdea> Ideas { get; internal set => Set(ref field, value); } = [];

    /// <summary>What each asking of the advisor for it was charged to the run.</summary>
    public IReadOnlyList<FlowAsking> Askings { get; internal set => Set(ref field, value); } = [];

    /// <summary>The place of the first of its ideas that waits to be weighed, from 1; null where none does.</summary>
    internal int? IdeaOwed
        => Ideas.Index().Where(idea => idea.Item.State == FlowIdea.Waiting).Select(idea => (int?)(idea.Index + 1)).FirstOrDefault();

    /// <summary>Puts <paramref name="idea"/> in the place <paramref name="place"/>, from 1, of the question's ideas.</summary>
    /// <param name="place">The place.</param>
    /// <param name="idea">The idea as it now stands.</param>
    internal void Weighed(int place, FlowIdea idea) => Ideas = [.. Ideas.Select((held, at) => at == place - 1 ? idea : held)];

    /// <summary>Every idea that waits still is overtaken: the question was settled without it.</summary>
    internal void OvertakeTheIdeas()
    {
        if (IdeaOwed is not null)
        {
            Ideas = [.. Ideas.Select(idea => idea.State == FlowIdea.Waiting ? idea with { State = FlowIdea.Overtaken } : idea)];
        }
    }

    /// <summary>
    /// What a change of its answer leaves of the ideas that wait: the one the change was made of is taken - where a session was
    /// ended after the update was written and before this record said so - and every other is overtaken.
    /// </summary>
    /// <param name="answer">The answer it was changed to.</param>
    /// <param name="text">The text with it.</param>
    /// <param name="idea">The person's idea the change was made of, as it was weighed or as its update kept it; null where they gave an answer.</param>
    internal void SettleTheIdeas(string answer, string? text, FlowIdea? idea)
    {
        if (idea is { Words: var words }
            && !Ideas.Any(held => held.State == FlowIdea.Taken && held.Changes is not null && held.Words == words)
            && Ideas.Index().Where(held => held.Item.State == FlowIdea.Waiting && held.Item.Words == words).Select(held => (int?)(held.Index + 1)).FirstOrDefault() is { } place)
        {
            var held = Ideas[place - 1];
            Weighed(place, held with { State = FlowIdea.Taken, Answer = answer, Text = text, Why = idea.Why, Shown = idea.Shown ?? held.Shown, Advice = idea.Advice ?? held.Advice, Model = idea.Model ?? held.Model });
        }

        OvertakeTheIdeas();
    }

    /// <summary>
    /// The solution <c>fix</c> alone takes: the one a person gave with the plan they asked for, once that is made, else the one recommended, else the
    /// one the plan itself found. Null where there is none, so a text has to be given.
    /// </summary>
    internal string? Solution
        => !FlowQuestions.CarriesASolution(Kind) ? null
            : Plan is not null && Given.LastOrDefault(given => given.Answer == FlowQuestions.Plan)?.Text is { Length: > 0 } planned ? planned
            : Recommendation is { State: "given", Answer: FlowQuestions.Fix, Text: { } recommended } ? recommended
            : Plan is { } file ? $"the one planned in {file}"
            : null;

    /// <summary>
    /// How the run carries out <paramref name="answer"/>, one the question offers: as itself, or - for the quick win, a no that
    /// stops the run and a yes or a no to an agent - as another, with the text it takes and what a workaround leaves unsolved.
    /// </summary>
    /// <param name="answer">The answer, as the question offers it.</param>
    /// <param name="text">The text given with it.</param>
    internal (string Answer, string? Text, string? Leaves) Carried(string answer, string? text)
        => Recommendation.Workaround is { } quick && (answer == FlowQuestions.Workaround || (answer == quick.Answer && text == quick.Told())) ? (quick.Answer, quick.Told(), quick.Leaves)
            : answer == FlowQuestions.Fix && text is null && Solution is { } solution ? (answer, solution, null)
            : FlowQuestions.StopsTheRun(Kind, answer) ? ("abort", null, null)
            : Kind == "ask" && answer is FlowQuestions.Yes or FlowQuestions.No ? (FlowQuestions.Answer, Held.First(option => option.Answer == answer).Does, null)
            : (answer, text, Held.FirstOrDefault(option => option.Answer == answer)?.Leaves);

    /// <summary>The answers given, as <see cref="Given"/> hands them out: replaced whole by each change, never changed in place.</summary>
    private FlowAnswerEntry[] _given = [];

    /// <summary>Records one more answer given to the question, after every one it was given before.</summary>
    /// <param name="entry">The answer, and who gave it through what.</param>
    internal void Give(FlowAnswerEntry entry) => Answered([.. _given, entry]);

    private void Answered(FlowAnswerEntry[] given)
    {
        Volatile.Write(ref _given, given);
        Said?.Told(this);
    }

    /// <summary>
    /// Changes this question's standing answer: both are kept, each with when it was given and by whom - the standing
    /// one marked replaced from the moment the new one was given - and the new one names the update that changed it.
    /// The question stays answered; what the first answer set going is the update's to weigh, not this record's.
    /// </summary>
    /// <param name="standing">The answer as it stands, of this question's <see cref="Given"/>.</param>
    /// <param name="answer">The new answer, spelled as the question's options spell it.</param>
    /// <param name="text">The text given with it, where the answer takes one.</param>
    /// <param name="through">How the person gave it: <c>answer-orchestrator</c> or <c>front-end</c>.</param>
    /// <param name="moment">When the new answer was given to the tool.</param>
    /// <param name="update">The id of the plan update that changed it.</param>
    /// <param name="inbox">The id of the inbox entry the change was handed over under, where one was.</param>
    /// <param name="order">Where the new answer stands among every answer the run recorded (<see cref="FlowAnswerEntry.Order"/>).</param>
    /// <param name="idea">The person's idea the new answer is what became of, taken; null where they gave an answer.</param>
    internal void Change(FlowAnswerEntry standing, string answer, string? text, string? through, DateTimeOffset moment, string update, string? inbox, int order, FlowIdea? idea = null)
    {
        var given = new List<FlowAnswerEntry>(_given);
        var at = given.IndexOf(standing);

        if (at >= 0)
        {
            given[at] = standing with { ReplacedAt = moment };
        }

        var taken = FlowAnswerTaken.Of(this, answer, text, idea);

        SettleTheIdeas(answer, text, idea);
        given.Add(new FlowAnswerEntry(taken.Answer, taken.Text, "person", Where: null, Through: through, At: moment, Did: $"changed by update {update}", ReplacedAt: null, Inbox: inbox, Update: update, Order: order, Chosen: taken.Chosen, Idea: taken.Idea?.Words, Because: taken.Idea?.Why, Leaves: taken.Leaves));
        Answered([.. given]);
    }

    /// <summary>
    /// The question as <c>questions.jsonl</c> holds it: one half of the one pair of conversions between the question the
    /// engine holds and its record, which together lose nothing - <see cref="FromEntry"/> of what this writes is this
    /// question again, and its every answer with it.
    /// </summary>
    public FlowQuestionEntry ToEntry()
        => new(
            Id,
            State,
            Kind,
            RaisedAt,
            AgentQuestions,
            Held,
            [.. Given.Select(entry => new FlowAnswerRecord(
                entry.Answer,
                entry.At ?? RaisedAt,
                entry.Text,
                new FlowAnswerBy(entry.By, entry.Through, entry.Where, entry.Input, entry.Inbox),
                entry.Did,
                entry.ReplacedAt,
                entry.Update,
                entry.Order,
                entry.Chosen,
                entry.Idea,
                entry.Because,
                entry.Leaves))],
            RaisedBy,
            new FlowQuestionProblem(Problem, Tried, Means),
            Recommendation,
            Handler,
            Type,
            Ideas.Count == 0 ? null : Ideas,
            Askings.Count == 0 ? null : Askings,
            Plan,
            Blocks,
            Withdrawn,
            Loop,
            Approves,
            Before);

    /// <summary>
    /// The question a record of <c>questions.jsonl</c> holds, whole - its state, every answer it was given with who gave
    /// it and through what, the answers it takes as they were shown, the handler it is about: the other half of the
    /// pair, so a resume goes on with every question as the run left it, answered, withdrawn and open alike.
    /// </summary>
    /// <param name="entry">The record, read strictly.</param>
    public static FlowQuestion FromEntry(FlowQuestionEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        var raisedBy = entry.RaisedBy ?? new FlowQuestionRaisedBy("engine");
        var question = new FlowQuestion(
            entry.Id,
            entry.Kind,
            raisedBy.Step ?? FlowQuestions.RunsOwn,
            entry.ProblemShown?.Happened ?? string.Empty,

            // A workaround no recommendation gave is the question's own, raised with it: a configuration may answer it.
            [.. entry.Options.Select(option => option.Answer).Where(answer => FlowQuestions.OfTheKind(answer) || (answer == FlowQuestions.Workaround && entry.Recommendation?.Workaround is null))])
        {
            State = entry.State,
            RaisedAt = entry.RaisedAt,
            Tried = entry.ProblemShown?.Tried,
            Means = entry.ProblemShown?.Means,
            Held = entry.Options,
            Type = entry.Type ?? FlowQuestions.TypeOf(entry.Kind, null, [.. entry.Options.Select(option => option.Answer)]),
            Ideas = entry.Ideas ?? [],
            Askings = entry.Askings ?? [],
            Handler = entry.Handler,
            Plan = entry.Plan,
            Blocks = entry.Blocks,
            Withdrawn = entry.Withdrawn,
            Loop = entry.Loop,
            Approves = entry.Approves,
            Before = entry.Before,
            RaisedBy = raisedBy,
            AgentQuestions = entry.Questions,
            Recommendation = entry.Recommendation ?? FlowRecommendation.NotSought,
        };

        question._given = [.. entry.Answers.Select(answer => new FlowAnswerEntry(
            answer.Answer,
            answer.Text,
            answer.By?.Who ?? "person",
            answer.By?.Where,
            answer.By?.Through,
            answer.At,
            answer.Did,
            answer.By?.Input,
            answer.ReplacedAt,
            answer.By?.Inbox,
            answer.Update,
            answer.Order,
            answer.Chosen,
            answer.Idea,
            answer.Because,
            answer.Leaves))];

        return question;
    }
}

/// <summary>
/// The question a fold family step's dry run raises, and what it shows: the rows, the cells or the paths it is about,
/// which an answer gives a consent for by name.
/// </summary>
/// <param name="Kind">The question's kind.</param>
/// <param name="Named">What it shows.</param>
public sealed record FlowFoldQuestion(string Kind, IReadOnlyList<string> Named);

/// <summary>One answer a question was given: what was answered, with what text, and who gave it.</summary>
/// <param name="Answer">The answer, as the question's options spell it.</param>
/// <param name="Text">The text given with it, where the answer takes one; <see langword="null"/> where none was.</param>
/// <param name="By">
/// Who gave it: <c>person</c>, or <c>configuration</c> - the engine gives a configured answer at once, in the place
/// of a person, and records it as every answer is recorded.
/// </param>
/// <param name="Where">
/// Where the answer is configured, a configuration's answer alone: <c>step 'fix'</c>, <c>group 'items'</c> or
/// <c>the orchestrator's answers</c>; <see langword="null"/> for a person's.
/// </param>
/// <param name="Through">How a person gave it: <c>answer-orchestrator</c> or <c>front-end</c>; null for every other answer.</param>
/// <param name="At">When it was given.</param>
/// <param name="Did">What the engine did with it; null where it has not been applied.</param>
/// <param name="Input">The entry of a pre-answer that held, where the run's input gave it; null for every other answer.</param>
/// <param name="ReplacedAt">When a later answer replaced it, where one did; null while it stands.</param>
/// <param name="Inbox">The id of the <c>inbox.json</c> entry a person's answer was handed over under; null for every answer no inbox handed over.</param>
/// <param name="Update">The id of the plan update that changed this answer, where one did; null for every answer a person gave as its first.</param>
/// <param name="Order">Where the answer stands among every answer the run recorded, from 1, in the order it recorded them; null where its record does not say.</param>
/// <param name="Chosen">The answer the person chose, where the run carries it out as <paramref name="Answer"/>, another; null where the two are one.</param>
/// <param name="Idea">The person's own words, where the answer is what their idea became; null otherwise.</param>
/// <param name="Because">Why their idea became this answer; null where it is none.</param>
/// <param name="Leaves">What it leaves unsolved, where a workaround was chosen; null otherwise.</param>
public sealed record FlowAnswerEntry(
    string Answer,
    string? Text,
    string By,
    string? Where,
    string? Through = null,
    DateTimeOffset? At = null,
    string? Did = null,
    string? Input = null,
    DateTimeOffset? ReplacedAt = null,
    string? Inbox = null,
    string? Update = null,
    int? Order = null,
    string? Chosen = null,
    string? Idea = null,
    string? Because = null,
    string? Leaves = null)
{
    /// <summary>The answer as the person saw it.</summary>
    public string Shown => Chosen ?? Answer;
}

/// <summary>One answer as the run carries it out, with what the person chose where that is another (<see cref="FlowQuestion.Carried"/>).</summary>
/// <param name="Answer">The answer carried out.</param>
/// <param name="Text">The text it is carried out with.</param>
/// <param name="Chosen">The answer the person chose, where it is another.</param>
/// <param name="Leaves">What it leaves unsolved, where a workaround was chosen.</param>
/// <param name="Idea">The person's idea it became, where it did.</param>
internal sealed record FlowAnswerTaken(string Answer, string? Text, string? Chosen, string? Leaves, FlowIdea? Idea)
{
    /// <summary>How the run carries out <paramref name="answer"/> to <paramref name="asked"/>.</summary>
    /// <param name="asked">The question.</param>
    /// <param name="answer">The answer, as the question offers it.</param>
    /// <param name="text">The text given with it.</param>
    /// <param name="idea">The person's idea it became; null where it was given as an answer.</param>
    public static FlowAnswerTaken Of(FlowQuestion asked, string answer, string? text, FlowIdea? idea = null)
    {
        ArgumentNullException.ThrowIfNull(asked);

        var carried = asked.Carried(answer, text);

        return new(carried.Answer, carried.Text, idea is not null ? FlowQuestions.Idea
            : carried.Answer != answer ? answer
            : carried.Leaves is not null && answer != FlowQuestions.Workaround ? FlowQuestions.Workaround
            : null, carried.Leaves, idea);
    }
}

/// <summary>Whether a recommendation says how many of a person's working days its answer takes (<see cref="FlowQuestions.EstimateOf"/>).</summary>
public enum FlowEstimate
{
    /// <summary>It says none: the answer makes no work.</summary>
    None,

    /// <summary>It says them where the answer makes work, which the run does not know.</summary>
    MayBeGiven,

    /// <summary>It says them: the answer makes work.</summary>
    Given,
}

/// <summary>
/// The question kinds' own rules, beside the coordinator that raises and answers them: which answers a kind offers a
/// step (one owner of the spellings: <see cref="WorkflowValidator.AnswersOf"/>, with what a step's own keys narrow),
/// which kinds no configuration may answer, what a <c>fail</c> answer ends a kind's step with, and where a counted
/// answer is counted.
/// </summary>
public static class FlowQuestions
{
    /// <summary>The kinds only a person answers, whatever a configuration says: a lost row, a cell both changed, a build output the repository does not show, a compiler other than the one declared, a way for a work item they disagree with, a submodule nobody approved, what keeps one from being changed, a path too long for the machine, and a wait for another process's launch, which the run ends itself.</summary>
    public static readonly IReadOnlyList<string> PersonsKinds = ["foldLostRows", "foldOverCells", BuildOutputs, CompilerId, Disagreement, Submodule, SubmoduleKept, PathTooLong, LaunchElsewhere];

    /// <summary>
    /// The question the run's budget asks at its reserve: whether to spend more. What asks for more money spends none of it,
    /// so no advisor is asked about it (<see cref="FlowAnswerRules.OwesRecommendation"/>).
    /// </summary>
    public const string RunBudget = "runBudget";

    /// <summary>
    /// The question a step that builds raises where the run could not tell from the repository which file witnesses a
    /// project's build (<see cref="BuildOutputsFill"/>): a person names one.
    /// </summary>
    public const string BuildOutputs = "buildOutputs";

    /// <summary>The question a step that builds raises where CMake configured it with another compiler than its toolchain declares (<see cref="CompilerIdFill"/>).</summary>
    public const string CompilerId = "compilerId";

    /// <summary>
    /// The question a step that is to write in a submodule raises where no person approved that the run changes that one: work made after the plan's approval may name
    /// another. <see cref="Yes"/> approves it (<see cref="FlowApproves"/>).
    /// </summary>
    public const string Submodule = "submodule";

    /// <summary>The question a plan's check raises where something a person alone puts right keeps the run from changing a submodule the plan names (<see cref="PlanSubmodules"/>).</summary>
    public const string SubmoduleKept = "submoduleKept";

    /// <summary>
    /// The question a step waits on whose git was not run since the work of another process's launch may write there
    /// (<see cref="Git.LaunchHold"/>): the run answers it itself, <c>retry</c>, once that launch's process has ended.
    /// </summary>
    public const string LaunchElsewhere = "launchElsewhere";

    /// <summary>Who gave an answer the run gave itself (<see cref="LaunchElsewhere"/>).</summary>
    public const string ByTheRun = "engine";

    /// <summary>
    /// The answer to the failure of a step whose wait for another fix closed a circle: it goes on without waiting for it. Asked in the place of <c>retry</c>, which would
    /// have the step meet the same issue in the same tree.
    /// </summary>
    internal const string GoOn = "goOn";

    /// <summary>The answer to <see cref="SubmoduleKept"/> that has the plan do without the submodule: the check then answers it as a problem of the plan.</summary>
    public const string Without = "without";

    /// <summary>
    /// The question a step raises whose agent's worktree, or whose leg's own copy of its tree, would hold a path too long for this machine, met while the run is under way: a build made since the start went deeper than was counted then.
    /// The machine keeps the step from working, never the work, so the run waits for its person and the step runs again (<see cref="FlowStepRunners"/>).
    /// </summary>
    public const string PathTooLong = "pathTooLong";

    /// <summary>Whether a question of <paramref name="kind"/> may be waited on by steps beside the one that asked it: one question for one thing.</summary>
    /// <param name="kind">The question's kind.</param>
    internal static bool Shared(string kind) => kind is BuildOutputs or Submodule or PathTooLong;

    /// <summary>The type of a question whether one thing is done: answered <see cref="Yes"/> or <see cref="No"/>, which has one plain meaning.</summary>
    public const string YesNo = "yesNo";

    /// <summary>The type of a question how to go on: answered by one of its ways.</summary>
    public const string How = "how";

    /// <summary>The types a question has.</summary>
    public static readonly IReadOnlyList<string> Types = [YesNo, How];

    /// <summary>The answer that has the one thing a <see cref="YesNo"/> question asks of done.</summary>
    public const string Yes = "yes";

    /// <summary>The answer that leaves the one thing a <see cref="YesNo"/> question asks of undone.</summary>
    public const string No = "no";

    /// <summary>The answer every question takes last: the person's own words, in its text, weighed by the run's advisor.</summary>
    public const string Idea = "idea";

    /// <summary>The answer that takes the quick win a recommendation gives beside the solution (<see cref="FlowWorkaround"/>).</summary>
    public const string Workaround = "workaround";

    /// <summary>
    /// The answer that carries a solution out: its text the solution, or none for the one recommended. Offered only where
    /// something in the run can carry it out (<see cref="FlowCoordinator.WhyNoFix"/>).
    /// </summary>
    public const string Fix = "fix";

    /// <summary>What the run hands an agent that asked: the person's words, as their idea or their yes or no became them. Offered as no answer.</summary>
    public const string Answer = "answer";

    /// <summary>The words that mean one thing on every question, which no <c>pause</c> step's option may be spelled as.</summary>
    public static readonly IReadOnlyList<string> Reserved = [Idea, Workaround, Plan];

    /// <summary>Whether <paramref name="answer"/> is one of a kind's own words, and none every question or its recommendation adds.</summary>
    /// <param name="answer">The answer.</param>
    internal static bool OfTheKind(string answer) => answer is not (Idea or Workaround);

    /// <summary>
    /// The type of a question: <see cref="YesNo"/> where its two answers are a yes and a no - a <c>pause</c> step's only where
    /// it says so (<see cref="WorkflowStep.QuestionType"/>) - else <see cref="How"/>.
    /// </summary>
    /// <param name="kind">The question's kind.</param>
    /// <param name="step">The step it asks of, where one does.</param>
    /// <param name="options">The answers it takes.</param>
    public static string TypeOf(string kind, WorkflowStep? step, IReadOnlyList<string> options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return kind == "pause" ? step?.QuestionType ?? How
            : options.Contains(Yes, StringComparer.Ordinal) && options.Contains(No, StringComparer.Ordinal) ? YesNo : How;
    }

    /// <summary>The person's own idea, as every question the advisor weighs one of offers it, last.</summary>
    private static readonly FlowQuestionOption IdeaOption = IdeaOptionOf(string.Empty);

    /// <summary>The person's own idea, as a question of <paramref name="kind"/> offers it: with who weighs it (<see cref="FlowAnswerDoes.WhoWeighs"/>).</summary>
    private static FlowQuestionOption IdeaOptionOf(string kind) => new(Idea, FlowAnswerDoes.Of(kind, Idea), Text: true);

    /// <summary>The answers <paramref name="held"/>, with the person's own idea last.</summary>
    /// <param name="held">The answers an asker gives a question.</param>
    internal static IReadOnlyList<FlowQuestionOption> WithAnIdea(IReadOnlyList<FlowQuestionOption> held)
        => [.. held.Where(option => option.Answer != Idea), IdeaOption];

    /// <summary>The answers <paramref name="held"/> with the quick win <paramref name="quick"/> among them, before the person's own idea; without one where there is none, save a workaround the question itself was raised with.</summary>
    /// <param name="held">The answers the question takes.</param>
    /// <param name="quick">The quick win its recommendation gives; null where it gives none.</param>
    internal static IReadOnlyList<FlowQuestionOption> WithTheWorkaround(IReadOnlyList<FlowQuestionOption> held, FlowWorkaround? quick)
    {
        if (quick is null)
        {
            return held;
        }

        // Straight after the solution it stands beside, where the question holds that as an answer of its own.
        List<FlowQuestionOption> taken = [.. held.Where(option => OfTheKind(option.Answer))];
        var solution = taken.FindIndex(option => option.Answer == Fix);
        taken.Insert(solution < 0 ? taken.Count : solution + 1, new FlowQuestionOption(Workaround, quick.Does, Days: quick.Days, Leaves: quick.Leaves));

        return [.. taken, IdeaOption];
    }

    /// <summary>
    /// Whether <c>fix</c> of a question of <paramref name="kind"/> carries a solution out that the answer gives: not a pause step's
    /// own option of that name, nor an older issue's, whose solution is its triage's.
    /// </summary>
    /// <param name="kind">The question's kind.</param>
    internal static bool CarriesASolution(string kind) => kind is not ("pause" or OlderIssue);

    /// <summary>
    /// The answers <paramref name="held"/> of a question of <paramref name="kind"/> with a solution said on <c>fix</c>: the answer
    /// alone then takes that solution, and a text another. Those same answers where they hold no <c>fix</c> that takes a text.
    /// </summary>
    /// <param name="kind">The question's kind.</param>
    /// <param name="held">The answers the question takes.</param>
    /// <param name="which">Which solution it is, in a word: the one recommended, or planned.</param>
    /// <param name="days">Its estimate; null keeps the one the answer has.</param>
    internal static IReadOnlyList<FlowQuestionOption> WithTheSolution(string kind, IReadOnlyList<FlowQuestionOption> held, string which, decimal? days)
        => [.. held.Select(option => CarriesASolution(kind) && option.Answer == Fix
            ? option with { Text = false, TextOptional = true, Days = days ?? option.Days, Does = $"{FlowAnswerDoes.Of(kind, Fix)}: the one {which}, or yours where you give a text" }
            : option)];

    /// <summary>
    /// The kinds whose question a fix plan answers beside its own ways, where the workflow has a step that makes one: those
    /// that ask how something is put right or decided. An older issue's offers it itself.
    /// </summary>
    private static readonly HashSet<string> Planned = new(
        ["failure", "loopBound", "visitBound", "recoveryBound", "foldConflicts", "foldTwoChanges", "foldOutside", "foldNewRows", "foldLostRows", "foldOverCells", "ask", "pause"],
        StringComparer.Ordinal);

    /// <summary>Whether a question of <paramref name="kind"/> may be answered <see cref="Plan"/>, asked how to go on.</summary>
    /// <param name="kind">The question's kind.</param>
    /// <param name="type">Its type.</param>
    internal static bool TakesAPlan(string kind, string type) => type == How && Planned.Contains(kind);

    /// <summary>The answers <paramref name="held"/> with a fix plan among them, straight before the first that leaves what is asked of as it is.</summary>
    /// <param name="kind">The question's kind.</param>
    /// <param name="held">The answers the question takes.</param>
    internal static IReadOnlyList<FlowQuestionOption> WithAPlan(string kind, IReadOnlyList<FlowQuestionOption> held)
    {
        // A pause step's own options say what they say, whatever they are spelled as: only its last two are every question's.
        var at = held.TakeWhile(option => option.Answer is not ("abort" or Idea) && (kind == "pause" || option.Answer is not ("skip" or "accept" or "fail"))).Count();
        return [.. held.Take(at), new FlowQuestionOption(Plan, FlowAnswerDoes.Of(kind, Plan), TextOptional: true), .. held.Skip(at)];
    }

    /// <summary>Whether <paramref name="answer"/> to a question of <paramref name="kind"/> stops the run: an <c>abort</c>, or a no to a run past its budget.</summary>
    /// <param name="kind">The question's kind.</param>
    /// <param name="answer">The answer.</param>
    internal static bool StopsTheRun(string kind, string answer) => answer == "abort" || (kind == "runBudget" && answer == No);

    /// <summary>
    /// Whether <paramref name="answer"/> leaves a question of <paramref name="kind"/> open, to be answered still: an
    /// <c>abort</c>, which settles nothing, and a fix plan, which a person has made to decide by - save an older issue's,
    /// which its plan settles.
    /// </summary>
    /// <param name="kind">The question's kind.</param>
    /// <param name="answer">The answer.</param>
    internal static bool LeavesItOpen(string kind, string answer) => answer == "abort" || (answer == Plan && kind != OlderIssue);

    /// <summary>
    /// The answers of <paramref name="held"/> that can carry a quick win out: those that take a text and make work, on a
    /// question that was raised with no workaround of its own. None on a <see cref="YesNo"/> question.
    /// </summary>
    /// <param name="kind">The question's kind.</param>
    /// <param name="type">Its type.</param>
    /// <param name="held">The answers it takes.</param>
    public static IReadOnlyList<string> CarriesAWorkaround(string kind, string type, IReadOnlyList<FlowQuestionOption> held)
    {
        ArgumentNullException.ThrowIfNull(held);

        return type != How || held.Any(option => option.Leaves is not null)
            ? []
            : [.. held.Where(option => option.Text && OfTheKind(option.Answer) && EstimateOf(kind, option) != FlowEstimate.None).Select(option => option.Answer)];
    }

    /// <summary>Whether an answer recommended says how many of a person's working days it takes.</summary>
    /// <param name="kind">The question's kind.</param>
    /// <param name="option">The answer.</param>
    public static FlowEstimate EstimateOf(string kind, FlowQuestionOption option)
    {
        ArgumentNullException.ThrowIfNull(option);

        return (kind, option.Answer) switch
        {
            (_, "abort" or Idea) => FlowEstimate.None,

            // The question was raised with an estimate of this answer: another is given only for another solution.
            _ when option.Days is not null => FlowEstimate.MayBeGiven,
            (_, Fix) or (OlderIssue, "plan") => FlowEstimate.Given,
            _ when option.Round == true => FlowEstimate.Given,

            // What a repository's own option sets going is its workflow's to know.
            ("pause", _) => FlowEstimate.MayBeGiven,
            _ => FlowEstimate.None,
        };
    }

    /// <summary>The answer to <see cref="BuildOutputs"/> that names the file, in its text.</summary>
    public const string Choose = "choose";

    /// <summary>
    /// The question a triage of an issue that was there before the run raises where the issue stops no step and is not
    /// critical: fix it in this run, build a workaround of it, plan the fix, or ignore it. The configuration may answer it (<see cref="WorkflowValidator.AnswersOf"/>).
    /// </summary>
    public const string OlderIssue = "olderIssue";

    /// <summary>
    /// The question a person whose way for a work item was judged not to hold, or not clear, is asked
    /// (<see cref="FlowDisagreement"/>): whether the item stays as it is. The run's own, a person's alone to answer.
    /// </summary>
    public const string Disagreement = "disagreement";

    /// <summary>The answer to <see cref="Disagreement"/> that leaves the work item as it is.</summary>
    public const string Keep = "keep";

    /// <summary>The answer to <see cref="Disagreement"/> that has the person's own way carried out all the same.</summary>
    public const string Mine = "mine";

    /// <summary>The answer that has a plan of the fix made and given to the person, no code changed.</summary>
    public const string Plan = "plan";

    /// <summary>What a question the run raises of itself - its budget's, and a person's disagreement's, which no step asks - names as the instance it is about.</summary>
    public const string RunsOwn = "run";

    /// <summary>
    /// The answers a question of <paramref name="kind"/> takes, as its record holds them: each with what it does, and
    /// whether it takes a text - a <c>pause</c> step's option its <c>text</c> names, and <c>fix</c>, whose text is the
    /// solution carried out - an older issue's alone takes none, its solution being its triage's.
    /// </summary>
    /// <param name="kind">The question's kind.</param>
    /// <param name="step">The step it asks of, where one does; null for the run's own.</param>
    /// <param name="options">The answers it takes, spelled as the kind spells them.</param>
    public static IReadOnlyList<FlowQuestionOption> HeldOptionsOf(string kind, WorkflowStep? step, IReadOnlyList<string> options)
        => [
            .. options.Where(OfTheKind).Select(option =>
            {
                var text = TakesText(kind, step, option);

                return kind == "pause" && (step?.AnotherRound.Contains(option, StringComparer.Ordinal) ?? false)
                        ? new FlowQuestionOption(option, FlowAnswerDoes.OfAPause(option, text, round: true), text, Round: true)
                    : kind == "pause" && (step?.EndsTheLoop.Contains(option, StringComparer.Ordinal) ?? false)
                        ? new FlowQuestionOption(option, FlowAnswerDoes.OfAPause(option, text, ends: true), text)
                    : new FlowQuestionOption(option, FlowAnswerDoes.Of(kind, option, text), text, TextOptional: option == Plan || (kind == OlderIssue && option == "fix"));
            }),
            IdeaOptionOf(kind),
        ];

    /// <summary>
    /// The answers an agent's own question takes, as its record holds them: for one question of whether one thing is done, its
    /// two choices as the agent wrote them; else to go on with what the agent recommended, its days the sum of what its
    /// questions estimate, and - where one of them gives a quick win - those, each question that gives none as recommended.
    /// </summary>
    /// <param name="questions">The questions the agent asked.</param>
    /// <param name="workaround">The quick win its questions give together; null where none gives one.</param>
    internal static IReadOnlyList<FlowQuestionOption> HeldOptionsOfAnAgent(IReadOnlyList<Agents.AgentQuestion> questions, out FlowWorkaround? workaround)
    {
        workaround = null;

        if (questions is [{ Type: YesNo } only])
        {
            return
            [
                new(Yes, only.Options[0], Days: only.Estimated),
                new(No, only.Options[1]),
                new("abort", FlowAnswerDoes.Of("ask", "abort")),
                IdeaOption,
            ];
        }

        // One made of several: what each gives, or what is recommended where it gives none.
        if (questions.Any(asked => asked.Workaround is not null))
        {
            var each = questions.Select(asked => asked.Workaround is { } quick
                ? (asked.Question, quick.Does, quick.Days, Leaves: (string?)quick.Leaves)
                : (asked.Question, Does: asked.Recommended, Days: asked.RecommendedTakes ?? 0, Leaves: null)).ToList();

            workaround = new FlowWorkaround(
                Answer,
                each.Count == 1 ? each[0].Does : string.Join(" ", each.Select(one => $"For \"{one.Question}\": {ReportText.Sentence(one.Does)}")),
                each.Sum(one => one.Days),
                string.Join(" ", each.Where(one => one.Leaves is not null).Select(one => ReportText.Sentence(one.Leaves!))));
        }

        var days = questions.Sum(asked => asked.RecommendedTakes ?? 0);

        return
        [
            new("decide", FlowAnswerDoes.Of("ask", "decide"), Days: days > 0 ? days : null),
            new("abort", FlowAnswerDoes.Of("ask", "abort")),
            IdeaOption,
        ];
    }

    /// <summary>Whether <paramref name="option"/> of a question of <paramref name="kind"/> on <paramref name="step"/> is answered with a text.</summary>
    private static bool TakesText(string kind, WorkflowStep? step, string option)
        => (kind == "pause" && (step?.Text.Contains(option, StringComparer.Ordinal) ?? false))
            || (CarriesASolution(kind) && option == Fix)
            || (kind == BuildOutputs && option == Choose);

    /// <summary>
    /// The answers <paramref name="kind"/> offers <paramref name="step"/>: the kind's own from
    /// <see cref="WorkflowValidator.AnswersOf"/>, with <c>failure</c> decided by the step's own <c>skippable</c> and
    /// <c>pause</c> by the step's declared <c>options</c> - and <c>skip</c> offered only where the step says
    /// <c>skippable</c>, for whatever kind offers it.
    /// </summary>
    public static IReadOnlyList<string> OptionsOf(string kind, WorkflowStep? step)
    {
        List<string> Options()
        {
            switch (kind)
            {
                case "failure":
                    return step?.Skippable == true ? [Fix, "retry", "abort", "skip"] : [Fix, "retry", "abort"];
                case "pause":
                    // The step's own options, and abort with them: a first answer is always allowed to end the run
                    // instead, as every question's is, so even a pause of one option holds two.
                    return [.. (step?.Options ?? []).Where(option => option != "abort"), "abort"];
                case "ask":
                    // An agent's questions are left to the agent, which goes on with what it recommended, or answered in the
                    // person's own words, their idea; abort is every question's.
                    return ["decide", "abort"];
                case "foldLostRows" or "foldOverCells":
                    // A person's alone: no configuration answers it, so the kind's answers live here and not among the
                    // ones a configuration may give.
                    return [Fix, "allow", "retry", "abort"];
                case BuildOutputs:
                    return [Choose, "retry", "abort"];
                case CompilerId or Submodule:
                    return [Yes, No, "abort"];
                case SubmoduleKept:
                    return ["retry", Without, "abort"];
                case PathTooLong:
                    return ["retry", "abort"];
                case LaunchElsewhere:
                    return ["retry", "fail", "abort"];
                case Disagreement:
                    return [Keep, Mine, "abort"];
                default:
                    return [.. WorkflowValidator.AnswersOf[kind]];
            }
        }

        // skip is a kind's answer, narrowed by the step's own skippable - never a word a pause step's options or the
        // failure question's own list happen to use, which say what they say.
        return kind is "pause" or "failure" || step?.Skippable is true ? Options() : [.. Options().Where(option => option != "skip")];
    }

    /// <summary>
    /// Whether a question of <paramref name="kind"/> asks of an ending that has already happened - a handler at its bound,
    /// the recovery at its bound, a redirect that would leave an agent open - rather than of work a step still has to do.
    /// The step it is about keeps the state it ended in while the question is open, and what depends on it waits on the
    /// answer; a step whose work asks is <see cref="FlowInstanceState.Paused"/> instead.
    /// </summary>
    public static bool AsksOfAnEnding(string kind)
        => kind is "visitBound" or "recoveryBound" or "openAgents";

    /// <summary>
    /// What a <c>fail</c> answer ends a step of <paramref name="kind"/> with: the code the table of codes gives it -
    /// 13 for the fold family and a submodule a person let no run change, 20 for a reason step's limit, 2 where no check ran and 21 where checks were still
    /// running or ended unsettled - with the question's own text as its error.
    /// </summary>
    public static int FailCodeOf(string kind)
        => kind switch
        {
            _ when kind == Submodule || FoldKinds.Contains(kind, StringComparer.Ordinal) => DssHarness.Core.Results.HarnessExit.Refused,
            "turnLimit" or "stepBudget" or "truncated" or "contextLimit"
                => DssHarness.Core.Results.HarnessExit.CommandFailed,
            "noChecks" => 2,
            LaunchElsewhere => DssHarness.Core.Git.GitFailure.Exit,
            "checksPending" or "checksUnsettled" => DssHarness.Core.Results.HarnessExit.Incomplete,
            _ => DssHarness.Core.Results.HarnessExit.CommandFailed,
        };

    /// <summary>The question a fold's dry run raises where it would write a path its <c>within</c> leaves out.</summary>
    public const string FoldOutside = "foldOutside";

    /// <summary>
    /// Every kind of question a fold family step's dry run raises (<see cref="FoldQuestionOf"/>): each consent's
    /// (<see cref="KindOf"/>), a conflict's and a path outside a fold's <c>within</c>.
    /// </summary>
    public static readonly IReadOnlyList<string> FoldKinds = [.. Enum.GetValues<ConsentKind>().Select(KindOf), "foldConflicts", FoldOutside];

    /// <summary>
    /// Whether <paramref name="answer"/> to a fold family step's question of <paramref name="kind"/> gives its consent by
    /// name, which the step's dry run made again is held to: <c>allow</c> or <c>merge</c>, where the kind offers it.
    /// </summary>
    /// <param name="kind">The question's kind.</param>
    /// <param name="answer">The answer, as the kind spells it.</param>
    public static bool GivesConsent(string kind, string answer)
        => FoldKinds.Contains(kind, StringComparer.Ordinal)
            && answer is "allow" or "merge"
            && OptionsOf(kind, step: null).Contains(answer, StringComparer.Ordinal);

    /// <summary>The question kind a consent a fold family step's dry run lacks is named by.</summary>
    /// <param name="consent">The consent.</param>
    public static string KindOf(ConsentKind consent)
        => consent switch
        {
            ConsentKind.FoldNewRows => "foldNewRows",
            ConsentKind.FoldLostRows => "foldLostRows",
            ConsentKind.FoldOverCells => "foldOverCells",
            ConsentKind.FoldTwoChanges => "foldTwoChanges",
            _ => throw new ArgumentOutOfRangeException(nameof(consent), consent, "a consent no fold's question is named by"),
        };

    /// <summary>
    /// The question a fold family step's dry run raises, with what it shows - the one rule the step's runner records what
    /// it asked by and the coordinator raises it by: a refusal for conflicting merges alone raises <c>foldConflicts</c>
    /// with those paths, for a conflict is never answered merge; any other refusal raises none, and fails the step 13;
    /// paths it would write that the step's <c>within</c> leaves out raise <c>foldOutside</c> with them; and a consent it
    /// lacks raises the question its kind names, one at a time, a person's first, with what it is about. Null where it
    /// raises none.
    /// </summary>
    /// <param name="dry">What the dry run stood.</param>
    public static FlowFoldQuestion? FoldQuestionOf(FlowDryRun dry)
    {
        ArgumentNullException.ThrowIfNull(dry);

        if (dry.Standing == RequestStanding.Refused)
        {
            return dry.Refusals.Count > 0 && dry.Refusals.All(reason => reason == RefusalKind.Conflict)
                ? new FlowFoldQuestion("foldConflicts", dry.Conflicting)
                : null;
        }

        if (dry.Outside.Count > 0)
        {
            return new FlowFoldQuestion(FoldOutside, dry.Outside);
        }

        if (dry.Standing == RequestStanding.NeedsConsent && dry.Consents.Count > 0)
        {
            var consent = FirstOf(dry.Consents);
            return new FlowFoldQuestion(KindOf(consent), dry.NamedOf(consent));
        }

        return null;
    }

    /// <summary>
    /// What the question <paramref name="question"/> a fold family step's dry run raised says, in the engine's words: the
    /// step, its target where it is a step of targets, and what the question is about.
    /// </summary>
    /// <param name="instance">The spelling of the step instance that asks, as every line a person reads names it.</param>
    /// <param name="dry">What its dry run stood.</param>
    /// <param name="question">The question it raises (<see cref="FoldQuestionOf"/>).</param>
    public static string FoldProblemOf(string instance, FlowDryRun dry, FlowFoldQuestion question)
    {
        ArgumentNullException.ThrowIfNull(dry);
        ArgumentNullException.ThrowIfNull(question);

        var step = $"'{instance}'{(dry.Target is { } target ? $" (target '{target}')" : string.Empty)}";
        var named = Names.Line([.. question.Named.Select(name => $"'{name}'")], $"the dry run in the step record of '{instance}'");

        return question.Kind switch
        {
            "foldConflicts" => FlowStepResult.Said($"{step} was refused: paths both trees changed conflict in their three-way merge: {string.Join(", ", question.Named)}", dry.Lines),
            FoldOutside => $"{step}: the fold of '{dry.Agent}' would write {named}, which {(question.Named.Count == 1 ? "is" : "are")} outside the paths its within names"
                + (dry.OutsideSaid is { } said ? $"; {said}" : string.Empty),
            _ => $"{step} was not applied: it lacks what nobody gave ({question.Kind}) for {named}: {dry.Summary}",
        };
    }

    /// <summary>
    /// The consents a fold's dry run needs, one at a time: a person's first, for the matter a person alone can
    /// settle is the one to put to a person while the run can still be told the rest.
    /// </summary>
    public static ConsentKind FirstOf(IReadOnlyList<ConsentKind> consents)
    {
        if (consents.Count == 0)
        {
            throw new ArgumentException("a dry run that needs no consent asks no question", nameof(consents));
        }

        var persons = consents
            .Select((consent, at) => (consent, at))
            .Where(entry => entry.consent is ConsentKind.FoldLostRows or ConsentKind.FoldOverCells)
            .Select(entry => (ConsentKind?)entry.consent)
            .FirstOrDefault();

        return persons ?? consents[0];
    }

    /// <summary>
    /// The recommendation the engine gives a question itself, so no advisor is paid for one: of a question about what the
    /// configuration lacks, whose own words say what to declare and where, and of every failure no change of the code mends; null for every other.
    /// </summary>
    /// <param name="kind">The question's kind.</param>
    /// <param name="cause">What the step it asks of failed for.</param>
    /// <param name="options">The answers it takes.</param>
    /// <param name="mendedBy">Who can mend what the step it asks of failed for; null where it asks of no failure.</param>
    public static FlowRecommendation? OwnRecommendation(string kind, Results.OutcomeCause cause, IReadOnlyList<string> options, Results.EndMendedBy? mendedBy = null)
        => kind == BuildOutputs
            ? options.Contains(Choose, StringComparer.Ordinal)
                ? new FlowRecommendation("given", Choose, Why: "nothing the run could read shows the file, and you know what your build makes", By: "engine")
                : new FlowRecommendation("given", "retry", Why: "what the question names keeps the run from writing config.json, and the step goes on once it is put right", By: "engine")
            : kind == CompilerId
                ? new FlowRecommendation("given", options.Contains(No, StringComparer.Ordinal) ? No : "retry", Why: "naming the declared compiler under the toolchain's env or cacheVars keeps the guard; taking what CMake found is right where the declaration is what is wrong", By: "engine")
            : kind == Submodule
                ? new FlowRecommendation("given", Yes, Why: "the work item passed its check, and what it is to change lies in that repository; no is right where you mean this run to leave that repository alone", By: "engine")
            : kind == SubmoduleKept
                ? new FlowRecommendation("given", "retry", Why: "what the question names is put right outside the run, and the plan then stands as it is", By: "engine")
            : kind == PathTooLong
                ? new FlowRecommendation("given", "retry", Why: "what the question names is put right outside the run, and the step goes on once it is", By: "engine")
            : kind == LaunchElsewhere
                ? new FlowRecommendation("given", "retry", Why: "nothing is to be done: the run gives this answer itself once what it waits for has ended, and until then the step would be refused again", By: "engine")
            : kind == "failure" && cause == Results.OutcomeCause.Configuration
                ? new FlowRecommendation("given", "retry", Why: "the leg's line says what config.json is to say: put it right, commit it, and the step runs again", By: "engine")
            : kind == "failure" && options.Contains("retry", StringComparer.Ordinal) && mendedBy is Results.EndMendedBy.ItsOwnTime
                ? new FlowRecommendation("given", "retry", Why: "nothing is to be done: the run gives this answer itself after a while, as often as it takes until what stands in the way has gone", By: "engine")
            : kind == "failure" && options.Contains("retry", StringComparer.Ordinal) && mendedBy is Results.EndMendedBy.Person
                ? new FlowRecommendation("given", "retry", Why: "no change of the code mends it: put right what the question names, and the step runs again", By: "engine")
                : null;

    /// <summary>The question kind a reason step's limit is, by the limit a runner reports.</summary>
    public static string LimitKindOf(string limit)
        => limit switch
        {
            "turns" => "turnLimit",
            "budget" => "stepBudget",
            "truncated" => "truncated",
            "context" => "contextLimit",
            _ => throw new ArgumentOutOfRangeException(nameof(limit), limit, "a runner reported a limit that is no limit of a reason step"),
        };

    /// <summary>The question kind a wait for checks is, by what the wait found.</summary>
    public static string ChecksKindOf(string found)
        => found switch
        {
            "none" => "noChecks",
            "pending" => "checksPending",
            "unsettled" => "checksUnsettled",
            _ => throw new ArgumentOutOfRangeException(nameof(found), found, "a runner reported a reading of checks that is no reading of them"),
        };
}
