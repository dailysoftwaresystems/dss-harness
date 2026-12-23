using System.Text.Json.Nodes;
using DssHarness.Core.Output;

namespace DssHarness.Core.Orchestration.Flow;

/// <content>
/// A person who disagrees with how one work item is being done: the step that plans an update judges their way before it
/// plans anything. One that holds is planned as any amendment. One that does not, or is not clear, changes nothing: the run
/// goes on with the item as it is, and the person is asked, told why, whether it stays so.
/// </content>
public sealed partial class FlowCoordinator
{
    /// <summary>The updates that hold a disagreement, by the question each asked or was given to and the place of the idea it weighs: 0 for the one that asked, -1 for the person's way carried out all the same.</summary>
    private Dictionary<(string Question, int Place), string>? _disagreements;

    private const int AsAsked = 0;
    private const int AllTheSame = -1;

    private Dictionary<(string Question, int Place), string> Disagreements
    {
        get
        {
            if (_disagreements is null)
            {
                _disagreements = [];

                foreach (var update in Core.Work.Each(_updates.Amendments()))
                {
                    TakeDisagreement(update);
                }
            }

            return _disagreements;
        }
    }

    /// <summary>Keeps which question <paramref name="update"/>'s disagreement asked or was given to, where it holds one.</summary>
    private void TakeDisagreement(FlowUpdateEntry update)
    {
        if (_disagreements is not null && update.Disagreement is { Question: { } question } held)
        {
            _disagreements[(question, held.Against is not null ? AllTheSame : held.Idea ?? AsAsked)] = update.Id;
        }
    }

    /// <summary>The disagreement <paramref name="planner"/>, a visit of the step that plans an update, judges first; null where its update holds none, or the workflow names no member that judges one (<see cref="FlowAmend.Judged"/>).</summary>
    private FlowDisagreement? JudgedIn(FlowInstance planner)
        => _definition.Amend?.Judged is not null && planner.RaisedByUpdate is { } raised ? _updates.Of(raised)?.Disagreement?.Unjudged() : null;

    /// <summary>
    /// What the answer of <paramref name="planner"/> is held to where it judges a disagreement: the verdict first, whole
    /// (<see cref="FlowDisagreement.JudgedBy"/>), and where the person's way holds, a piece that says what becomes of their item.
    /// Null for every other step.
    /// </summary>
    private Func<JsonNode, IReadOnlyList<string>>? JudgementHeld(FlowInstance planner)
    {
        if (JudgedIn(planner) is not { } disagreement)
        {
            return null;
        }

        var member = _definition.Amend!.Judged!;
        var scope = _definition.Amend.Scope.Split('.')[^1];
        var decided = IsDecided(disagreement);

        return answer => disagreement.JudgedBy(answer[member], decided, out var problem) is not { } judged ? [$"{member} {problem}"]
            : !judged.IsTurnedDown && answer[scope] is JsonArray pieces && !pieces.Any(piece => FlowWorkItems.NameOf(piece?["item"]) == judged.Item)
                ? [$"{member} says the person's way holds, and {scope} holds no piece of '{judged.Item}': say what it changes there"]
                : [];
    }

    /// <summary>What both <paramref name="one"/> and <paramref name="other"/> hold an answer to; null where neither is.</summary>
    private static Func<JsonNode, IReadOnlyList<string>>? HeldToBoth(Func<JsonNode, IReadOnlyList<string>>? one, Func<JsonNode, IReadOnlyList<string>>? other)
        => one is null ? other : other is null ? one : answer => [.. one(answer), .. other(answer)];

    /// <summary>
    /// Whether the person's way <paramref name="disagreement"/> holds is decided, so it is carried out and turned down no more:
    /// they decided for it told why it does not hold, or their idea was taken as their answer and its planning was cut off.
    /// </summary>
    private bool IsDecided(FlowDisagreement disagreement)
        => disagreement.Against is not null || IdeaOf(disagreement)?.State == FlowIdea.Taken;

    /// <summary>The idea <paramref name="disagreement"/>'s update weighs, as its question holds it; null for any other.</summary>
    private FlowIdea? IdeaOf(FlowDisagreement? disagreement)
        => disagreement is { Idea: { } place, Question: { } question } && QuestionOf(question) is { } asked && asked.Ideas.Count >= place
            ? asked.Ideas[place - 1]
            : null;

    /// <summary>Whether an answer of <paramref name="planner"/> turns the person's way down, so nothing of the plan it holds is read; null where it judges none.</summary>
    private Func<JsonNode, bool>? TurnsDownOf(FlowInstance planner)
    {
        if (JudgedIn(planner) is not { } disagreement)
        {
            return null;
        }

        var member = _definition.Amend!.Judged!;
        var decided = IsDecided(disagreement);

        return answer => disagreement.JudgedBy(answer[member], decided, out _) is { IsTurnedDown: true };
    }

    /// <summary>
    /// Puts the plan as it was in the place of the one <paramref name="planner"/> answered with, where it turned the person's
    /// way down, or another answer settled their idea meanwhile: what every step reads of the plan stays what it was, whatever
    /// the answer holds beside its judgement and the issues it met (<see cref="With(JsonNode, PlanBefore)"/>).
    /// </summary>
    /// <param name="planner">The visit, before it ends.</param>
    private void KeepThePlan(FlowInstance planner)
    {
        if (planner.Output is { } answer
            && planner.RaisedByUpdate is { } raised
            && _updates.Of(raised) is { } update
            && (TurnsDownOf(planner)?.Invoke(answer) is true || OvertakenBy(update.Disagreement) is not null))
        {
            planner.Output = With(answer, PlanBeforeOf(FirstPlannerOf(update) ?? planner));
        }
    }

    /// <summary>Whether the plan update under way still waits for what its planning step, ended done, judged of a disagreement.</summary>
    private bool OwesItsVerdict(FlowUpdateEntry update)
        => _definition.Amend?.Judged is not null && update.Disagreement is { Verdict: null };

    /// <summary>
    /// Takes what <paramref name="planner"/> judged of <paramref name="update"/>'s disagreement, once. One that holds goes on as
    /// any amendment. One turned down ends the update here: nothing of the plan changes, nothing is placed and nobody told, the
    /// hold ends, no later step reads its words, and the person is asked - by a question of its own, or by the one their idea
    /// was typed to. One a person settled meanwhile by another answer ends so too, whatever was judged.
    /// </summary>
    private void TakeTheVerdict(FlowUpdateEntry update, FlowInstance planner)
    {
        if (update.Disagreement!.JudgedBy(planner.Output?[_definition.Amend!.Judged!], IsDecided(update.Disagreement), out var unread) is not { } judged)
        {
            GiveUpUpdate(update, $"what '{planner.Spelling}' judged of the disagreement with '{update.Disagreement.Item}' does not read - it {unread}: {NoPlanHolds(update)}");
            return;
        }

        var overtaken = OvertakenBy(judged);

        if (!judged.IsTurnedDown && overtaken is null)
        {
            PutUpdate(update with { Disagreement = judged });
            Record(FlowChangeKind.Answer, detail: $"update {update.Id}: the person's way for '{judged.Item}' holds, and the plan is updated with it");
            _ = SayOfItsIdea(update.Id);
            return;
        }

        if (judged.IsFirst)
        {
            // The entry says the question before it is raised, so a session that finds it raised never asks it twice.
            judged = judged with { Question = FlowQuestionIds.Of(_questionsRaised + 1) };
        }

        // Before the entry says so: a session that takes the run up between the two judges the same of the same answer.
        if (PlannedFor(update, out var before) is { Count: > 0 } planned)
        {
            PutThePlanBack(planned, before!);
        }

        HoldFor(null);
        PutUpdate(update with { State = FlowUpdateStates.Refused, Why = overtaken ?? judged.TurnedDownSaid(), Disagreement = judged });
        Record(FlowChangeKind.Answer, detail: $"update {update.Id} changes nothing: {overtaken ?? judged.TurnedDownSaid()}");
        _ = AskOfTheDisagreement(update.Id);
        _ = SayOfItsIdea(update.Id);
        _ = RetryTheWaitingChecks(update.Id);
        _ = TakeQueuedUpdates();
    }

    /// <summary>Why an idea is taken no further: its question was settled by another answer; null where it stands open, or this is no idea.</summary>
    private string? OvertakenBy(FlowDisagreement? disagreement)
        => IdeaOf(disagreement)?.State == FlowIdea.Overtaken
            ? $"question '{disagreement!.Question}' was settled by another answer before this idea was"
            : null;

    /// <summary>
    /// Asks the person whose way for a work item was turned down whether the item stays as it is: the run's own question, which
    /// no step waits on - only the run's end does (<see cref="WaitsForTheDisagreements"/>). Asked once, by the id the update names.
    /// </summary>
    /// <returns>Whether it was asked now.</returns>
    private bool AskOfTheDisagreement(string id)
    {
        if (_updates.Of(id) is not { State: FlowUpdateStates.Refused, Disagreement: { IsFirst: true, IsTurnedDown: true, Question: { } question } judged } update
            || QuestionOf(question) is { Kind: FlowQuestions.Disagreement })
        {
            return false;
        }

        if (FlowQuestionIds.Of(_questionsRaised + 1) is var next && next != question)
        {
            // Another question took the id since: the entry names the one it is asked under now, before it is raised.
            question = next;
            judged = judged with { Question = next };
            PutUpdate(update with { Disagreement = judged });
        }

        _questionsRaised++;
        var options = FlowQuestions.OptionsOf(FlowQuestions.Disagreement, step: null);
        var asked = new FlowQuestion(
            question,
            FlowQuestions.Disagreement,
            FlowQuestions.RunsOwn,
            string.Join('\n', judged.TurnedDownSaid(), $"The work item: '{judged.Item}'.", $"What you said: {ReportText.Sentence(update.Amendment!)}"),
            options)
        {
            RaisedAt = _clock.GetUtcNow(),
            Means = $"'{judged.Item}' goes on in its present way meanwhile, and so does the rest of the run; only the run's end waits for your answer. Your way is taken against the item as it stands when you answer, built and folded work included.",
            Held = [.. FlowQuestions.HeldOptionsOf(FlowQuestions.Disagreement, step: null, options).Select(option => option.Answer switch
            {
                FlowQuestions.Keep => option with { Days = judged.KeepDays },
                FlowQuestions.Mine => option with { Days = judged.MineDays },
                _ => option,
            })],
            Recommendation = new FlowRecommendation("given", FlowQuestions.Keep, Why: judged.Why, By: "agent", Days: judged.KeepDays),
        };

        Raise(asked);
        WaitOn(null, asked);
        WriteQuestions();
        Record(FlowChangeKind.Answer, detail: $"{question} asks whether '{judged.Item}' stays as it is, for update {id}");
        return true;
    }

    /// <summary>The questions of a disagreement that stand open, by where each was raised (<see cref="HoldOpen(FlowQuestion, int, bool)"/>).</summary>
    private readonly SortedDictionary<int, string> _openDisagreements = [];

    /// <summary>What a step that waits for the disagreements is filed under: asked again as one is asked or decided.</summary>
    private static readonly object DisagreementsHold = new();

    /// <summary>Whether a disagreement was asked or decided since the last walk.</summary>
    private bool _disagreementsTurned;

    /// <summary>Has the step the run's end begins with asked again where a disagreement was asked or decided since the last walk.</summary>
    private void RefreshDisagreementsHeld()
    {
        if (_disagreementsTurned)
        {
            _disagreementsTurned = false;
            _holds.Release(DisagreementsHold);
        }
    }

    /// <summary>
    /// Whether <paramref name="step"/> begins the run's end, which waits for every disagreement to be decided: the step past
    /// which nothing is planned again (<c>amend.before</c>), and so everything after it.
    /// </summary>
    private bool WaitsForTheDisagreements(FlowInstance step)
        => _definition.Amend is { Judged: not null, Before: { } before }
            && ReferenceEquals(step.DeclaredScope, _top)
            && step.Step.Name == before;

    /// <summary>Carries out what a person answered of a disagreement: <c>keep</c> changes nothing, and <c>mine</c> plans their way as an amendment given now, against the work item as it stands - save where an idea of theirs became that answer, which its own update plans.</summary>
    private void AnswerDisagreement(FlowQuestion asked, string answer)
    {
        if (answer == FlowQuestions.Mine && asked.Given is [.., { Idea: null }])
        {
            GiveToTheDisagreement(asked, AllTheSame, words: null);
        }
    }

    /// <summary>
    /// Has the planning step weigh each idea typed to <paramref name="asked"/> that waits, as an amendment given when it was
    /// typed: under way at once where nothing is before it, or queued in its turn - never in the advisor's, one at a time - and
    /// each once, however often it is asked.
    /// </summary>
    private void WeighTheIdeas(FlowQuestion asked)
    {
        // The newest are those that may wait for an update yet: every one before the newest that has its own has one too.
        var from = asked.Ideas.Count;

        while (from > 0 && !Disagreements.ContainsKey((asked.Id, from)))
        {
            from--;
        }

        for (var place = from + 1; place <= asked.Ideas.Count; place++)
        {
            if (asked.Ideas[place - 1] is { State: FlowIdea.Waiting } idea)
            {
                GiveToTheDisagreement(asked, place, idea.Words);
            }
        }
    }

    /// <summary>
    /// Raises the plan update a person's answer to <paramref name="asked"/> comes to, by the one path every amendment passes.
    /// One the run takes no more - its rounds spent - is recorded refused with why, and an idea is told so.
    /// </summary>
    private void GiveToTheDisagreement(FlowQuestion asked, int place, string? words)
    {
        if (EndsHere || Disagreements.ContainsKey((asked.Id, place)))
        {
            return;
        }

        if (_updates.Of(Disagreements.GetValueOrDefault((asked.Id, AsAsked)) ?? string.Empty) is not { Disagreement: { } first, Amendment: { } said })
        {
            return;
        }

        var given = place == AllTheSame
            ? first.Unjudged() with { Against = first.TurnedDownSaid() }
            : first.Unjudged() with { Idea = place };

        // How the person gave it: an idea by what its own words came through, their answer by what that did.
        var through = place == AllTheSame ? asked.Given[^1].Through : asked.Ideas[place - 1].Through;
        _ = AmendmentHandedOver(words ?? said, through ?? AnswerThrough, out _, at: place == AllTheSame ? null : asked.Ideas[place - 1].At, disagreement: given);
    }

    private const string AnswerThrough = "answer-orchestrator";

    /// <summary>
    /// Tells the question an idea was typed to what became of it, where <paramref name="id"/>'s update weighed one and it was
    /// decided: taken as the person's answer where it holds, and where it was turned down, or could not be planned, the
    /// question asked again as it stood, saying why; and taken too where no plan held anything yet, so every step that starts
    /// reads it. Once: an idea told already waits no more.
    /// </summary>
    /// <returns>Whether the question was told now.</returns>
    private bool SayOfItsIdea(string id)
    {
        if (EndsHere
            || _updates.Of(id) is not { Disagreement: { Idea: { } place, Question: { } question } judged } update
            || !_open.Contains(question)
            || QuestionOf(question) is not { } asked
            || asked.Ideas.Count < place
            || asked.Ideas[place - 1].State != FlowIdea.Waiting)
        {
            return false;
        }

        if (judged.Verdict is not null)
        {
            SaidOfTheIdea(null, asked, place, new FlowAdvice(judged.IsTurnedDown ? null : FlowQuestions.Mine, judged.Why, Text: null)
            {
                Idea = new FlowIdeaWeighed(judged.Verdict switch { FlowDisagreement.Holds => FlowIdea.Taken, FlowDisagreement.Unclear => FlowIdea.Unclear, _ => FlowIdea.DoesNotHold }, judged.Shown ?? []),
            });
        }
        else if (update.State is FlowUpdateStates.DoneAtOnce)
        {
            SaidOfTheIdea(null, asked, place, new FlowAdvice(FlowQuestions.Mine, "no plan held it yet, so every step that starts reads it", Text: null) { Idea = new FlowIdeaWeighed(FlowIdea.Taken, []) });
        }
        else if (update.State is FlowUpdateStates.Refused or FlowUpdateStates.Failed)
        {
            SaidOfTheIdea(null, asked, place, new FlowAdvice(Answer: null, Why: null, Text: null, NotObtained: update.Why));
        }
        else
        {
            return false;
        }

        return true;
    }

    /// <summary>Whether this session's start asked or told what the one before it was cut off from (<see cref="TakeUpTheDisagreements"/>): it goes on, though nothing else can run, so a person is shown it.</summary>
    private bool _tookUpADisagreement;

    /// <summary>
    /// Makes, at a session's start, what the session before was cut off from: the question an update turned down names and was
    /// never raised, what an idea came to that its question was never told, and the update a person's answer was never raised
    /// for. Each is made once, whatever is found made.
    /// </summary>
    private void TakeUpTheDisagreements()
    {
        if (_definition.Amend?.Judged is null)
        {
            return;
        }

        foreach (var id in Core.Work.Each(Disagreements.Values.ToList()))
        {
            _tookUpADisagreement |= AskOfTheDisagreement(id);
            _tookUpADisagreement |= SayOfItsIdea(id);
        }

        foreach (var asked in Core.Work.Each(_questions.Where(asked => asked.Kind == FlowQuestions.Disagreement).ToList()))
        {
            if (_open.Contains(asked.Id))
            {
                WeighTheIdeas(asked);
            }
            else if (asked is { State: "answered", Given.Count: > 0 })
            {
                AnswerDisagreement(asked, asked.Given[^1].Answer);
            }
        }
    }

    /// <summary>What the planning step is told of a disagreement, before the words: the item, what was decided or said before, and what is asked of it.</summary>
    private string? DisagreementSaid(FlowUpdateEntry update)
    {
        if (update.Disagreement is not { } held)
        {
            return null;
        }

        var lines = new List<string> { $"The person disagrees with how work item '{held.Item}'{(held.Instance is { } instance ? $" ({instance})" : string.Empty)} is being done." };

        if (_definition.Amend?.Judged is not null)
        {
            lines.Add(held.Against is { } against
                ? $"They were told this, and decided for their way all the same: carry it out as they ask. {against}"
                : IsDecided(held)
                    ? "Their way was judged to hold, and they decided for it: carry it out as they ask."
                    : "Judge their way first, against the code and the work of that item so far.");
        }

        if (held.Question is { } question && QuestionOf(question) is { } asked)
        {
            lines.AddRange(asked.Ideas.Take((held.Idea ?? (asked.Ideas.Count + 1)) - 1).Select(idea => $"Before: {idea.Said()}"));
        }

        return string.Join('\n', lines);
    }
}
