using System.Text.Json.Nodes;
using DssHarness.Core.Output;

namespace DssHarness.Core.Orchestration.Flow;

/// <content>
/// A fix plan a person asked for in answer to a question: one instance of the step the workflow has for it, over the solution
/// the answer gave, and the file the person is given. It knows no kind of question: what the asking step does after is its
/// kind's.
/// </content>
public sealed partial class FlowCoordinator
{
    /// <summary>The questions answered <see cref="FlowQuestions.Plan"/> whose plan has no step yet, each once.</summary>
    private readonly List<FlowQuestion> _plansOwed = [];

    /// <summary>Those whose recommendation the advisor still seeks, by the question's id: each is of what that says, so its step is owed once it is said.</summary>
    private readonly Dictionary<string, FlowQuestion> _plansAwaitingAdvice = new(StringComparer.Ordinal);

    /// <summary>The questions a plan was asked for of, by their ids: each has one, however often its answer is carried out.</summary>
    private readonly HashSet<string> _plansAsked = new(StringComparer.Ordinal);

    /// <summary>The steps that make a plan whose person was not given it yet.</summary>
    private readonly HashSet<FlowInstance> _plansOpen = new(ReferenceEqualityComparer.Instance);

    /// <summary>Those of them that turned since plans were last given (<see cref="FixesTurned"/>), so a pass asks no other whether it is over.</summary>
    private readonly HashSet<FlowInstance> _plansTurned = new(ReferenceEqualityComparer.Instance);

    /// <summary>Whether the session's start raised a plan's step, or gave a plan a session before it made and did not give: the session goes on for it beside an open question, else its writes would never be made.</summary>
    private bool _followedOfPlansAtStart;

    /// <summary>The step that makes each question's plan, by the question's id.</summary>
    private readonly Dictionary<string, FlowInstance> _plans = new(StringComparer.Ordinal);

    /// <summary>The step of the flow's top level that makes a fix plan (<see cref="WorkflowStep.RaisedByPlan"/>); null where the workflow has none.</summary>
    private WorkflowStep? Planner => _planMaker ??= _definition.Steps.FirstOrDefault(step => step.Raised == WorkflowStep.RaisedByPlan);

    private WorkflowStep? _planMaker;

    /// <summary>Whether a question of the run may be answered <see cref="FlowQuestions.Plan"/>: the workflow has a step that makes one.</summary>
    private bool HasPlanner => Planner is not null;

    /// <summary>
    /// Has the plan <paramref name="asked"/> was answered with made: one instance of the workflow's step for it, raised in the
    /// pass that follows (<see cref="RaiseThePlans"/>), or by the session that takes the run up where this one starts nothing
    /// more. Once for a question, however often its answer is carried out.
    /// </summary>
    /// <param name="asked">The question, its answer recorded.</param>
    private void RaisePlan(FlowQuestion asked)
    {
        if (_plans.ContainsKey(asked.Id) || !_plansAsked.Add(asked.Id))
        {
            return;
        }

        if (GivenWithAPlan(asked) is null && OwesRecommendation(asked) && RunSeeksAdviceFor(asked))
        {
            _plansAwaitingAdvice[asked.Id] = asked;
        }
        else
        {
            _plansOwed.Add(asked);
        }
    }

    /// <summary>Has the plan of <paramref name="asked"/> made that waited for the advisor's recommendation, whose asking is over, whatever it gave.</summary>
    private void PlanWhatWasRecommended(FlowQuestion asked)
    {
        if (_plansAwaitingAdvice.Remove(asked.Id))
        {
            _plansOwed.Add(asked);
        }
    }

    /// <summary>Whether a person's standing answer to <paramref name="asked"/>, or one they gave before it opened again, is a plan.</summary>
    private static bool AsksForAPlan(FlowQuestion asked)
        => asked.Given.Any(given => given.Answer == FlowQuestions.Plan && given.ReplacedAt is null);

    /// <summary>Where the plan <paramref name="asked"/> was answered with stands among every answer the run recorded (<see cref="FlowAnswerEntry.Order"/>).</summary>
    private static int PlanAnsweredIn(FlowQuestion asked)
        => asked.Given.FirstOrDefault(given => given.Answer == FlowQuestions.Plan && given.ReplacedAt is null)?.Order ?? 0;

    /// <summary>
    /// Raises the step of each plan owed and gives the person each one made: what follows of plans in a pass. Whether anything
    /// changed.
    /// </summary>
    private bool RaiseThePlans()
    {
        var changed = false;

        if (!GivesNothingNow)
        {
            // In the order they were answered, which their records say, however each came to be owed.
            foreach (var asked in _plansOwed.OrderBy(PlanAnsweredIn).ToList())
            {
                RaiseThePlanOf(asked);
                changed = true;
            }

            _plansOwed.Clear();
        }

        var turned = _plansTurned.ToList();
        _plansTurned.Clear();

        foreach (var plan in turned.Where(PlanIsOver).Where(_plansOpen.Remove))
        {
            changed |= GiveThePlan(plan);
        }

        return changed;
    }

    /// <summary>
    /// Raises the step that makes the plan <paramref name="asked"/> was answered with: the first, or the next where an issue that
    /// stopped the one before was fixed (<see cref="IsRaisedAgain"/>). One past a cap on the run's instances is refused as it is made.
    /// </summary>
    /// <param name="asked">The question.</param>
    private void RaiseThePlanOf(FlowQuestion asked)
    {
        var about = _instances.GetValueOrDefault(asked.Instance);
        var made = PassedByOpening(PlaceOf(_top, Planner!)) is { } passed
            ? Refuse(_top, Planner!, passed, made: Made, what: $"the fix plan '{asked.Id}' was answered with")
            : Create(_top, Planner!, FlowInstanceState.NotStarted, made: Made);

        if (made.State == FlowInstanceState.Failed)
        {
            HandleFailure(made);
        }

        void Made(FlowInstance plan)
        {
            plan.RaisedBy = about;
            plan.PlansFor = asked.Id;
            plan.Direction = SolutionOf(asked, about);

            // As it is made: what it goes on from is asked before it is recorded.
            HoldPlan(plan);
        }
    }

    /// <summary>
    /// Whether <paramref name="plan"/>, a step that makes one, is over: nothing of it is still to come. One an issue it reported stops
    /// is not, though it ended done, nor one that is run again, or was, for the fix of one: what it made is half a plan, and the
    /// person is given the one of the visit nothing stopped.
    /// </summary>
    private bool PlanIsOver(FlowInstance plan)
        => !plan.StoppedByAnIssue && !_redirects.SendsBack(plan) && !RaisedAnew(plan)
            && (plan.State is FlowInstanceState.Done or FlowInstanceState.Skipped || (plan.State == FlowInstanceState.Failed && plan.FailureSettled));

    /// <summary>Holds <paramref name="plan"/>, a step that makes a question's plan, under its question, in the place of the one before it.</summary>
    private void HoldPlan(FlowInstance plan)
    {
        plan.PlannedBefore = _plans.GetValueOrDefault(plan.PlansFor!);
        _plans[plan.PlansFor!] = plan;
        _ = _plansOpen.Add(plan);
        _ = _plansTurned.Add(plan);
    }

    /// <summary>
    /// The solution the plan <paramref name="asked"/> was answered with is made of: the text its answer gave, a person's own or
    /// what their idea became; else the one the question itself showed - an agent's own, for each thing it asks, or the advisor's.
    /// Empty where nothing was recommended.
    /// </summary>
    private static string SolutionOf(FlowQuestion asked, FlowInstance? about)
        => GivenWithAPlan(asked) is { } given ? given
            : asked.Kind == FlowQuestions.OlderIssue && TextOf(about?.Output?["solution"]) is { Length: > 0 } solution ? solution
            : asked.AgentQuestions.Count > 0
                ? string.Join('\n', asked.AgentQuestions.Select(one => $"For \"{one.Question}\": {ReportText.Sentence(one.Recommended)}"))
            : asked.Recommendation is { State: "given", Answer: { } answer } recommended ? recommended.Text ?? $"'{answer}': {recommended.Why}"
            : string.Empty;

    /// <summary>The solution a person gave with the plan they asked for of <paramref name="asked"/>; null where they gave none.</summary>
    private static string? GivenWithAPlan(FlowQuestion asked)
        => asked.Given.LastOrDefault(given => given.Answer == FlowQuestions.Plan)?.Text is { Length: > 0 } given ? given : null;

    /// <summary>Why <paramref name="answer"/>, of a step that makes a plan, is no plan a person can be given; null where it is one.</summary>
    private static string? PlanRefusal(JsonNode? answer)
        => WorkflowStep.PlanMembers.FirstOrDefault(member => TextOf(answer?[member]) is not { } said || !said.Any(char.IsLetterOrDigit)) is { } empty
            ? $"its answer is no plan: its {empty} says nothing"
            : null;

    /// <summary>
    /// Gives the person the plan <paramref name="plan"/> made: its file, written whole from the step's own answer, and its path
    /// on the question, which the run's status, report and JSON name it by. A crash at any point leaves it given again, the
    /// same, by the session that takes the run up. One whose step made none is said so. Whether anything of the run changed by it.
    /// </summary>
    /// <param name="plan">The step, over.</param>
    private bool GiveThePlan(FlowInstance plan)
    {
        var asked = QuestionOf(plan.PlansFor);

        var given = false;

        if (asked is null)
        {
            return false;
        }

        if (asked.Plan is not null)
        {
            // Given by the session before.
        }
        else if (plan.State == FlowInstanceState.Done)
        {
            var file = OrchestratorLayout.FixPlanNameOf(asked.Id);

            if (_records is not null)
            {
                Put(records => records.FixPlan(file, PlanSaid(plan, asked)));
            }

            asked.Plan = file;
            asked.Held = FlowQuestions.WithTheSolution(asked.Kind, asked.Held, "planned", DaysOf(plan.Output?["days"]));
            given = true;
            WriteQuestions();
            Record(FlowChangeKind.Step, plan, detail: $"the plan '{asked.Id}' was answered with is made: {file}");
        }
        else
        {
            Record(FlowChangeKind.Step, plan, detail: $"the plan '{asked.Id}' was answered with was not made: '{plan.Spelling}' ended {plan.State}");
        }

        if (asked.Kind == FlowQuestions.OlderIssue && plan.RaisedBy is { } triage)
        {
            given |= AfterThePlanOf(triage, asked.Plan);
        }

        return given;
    }

    /// <summary>The plan as its file holds it: its title, its estimate, the plan, and which question and solution it answers.</summary>
    private static string PlanSaid(FlowInstance plan, FlowQuestion asked)
    {
        var lines = new List<string> { $"# {TextOf(plan.Output!["title"])!.Trim()}", string.Empty };

        if (DaysOf(plan.Output["days"]) is { } days)
        {
            lines.AddRange([$"Estimate: {FlowDays.Said(days)}.", string.Empty]);
        }

        lines.AddRange([TextOf(plan.Output["plan"])!.Trim(), string.Empty, "## What it answers", string.Empty, asked.Problem]);

        if (plan.Direction is { Length: > 0 } solution)
        {
            lines.AddRange([string.Empty, $"The solution planned: {solution}"]);
        }

        return string.Join('\n', lines) + "\n";
    }
}
