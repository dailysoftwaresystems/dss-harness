using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <content>
/// <c>fix</c>, the answer to a question about something to put right that carries a solution out - the recommended one or a
/// person's: where a question may offer it, and the one way each step takes it. An agent's step starts over told the
/// solution; a loop goes round once more, and a handler at its bound runs once more, their agents told it; any other step's
/// failure goes to the run's recovery with it, and the step runs again.
/// </content>
public sealed partial class FlowCoordinator
{
    /// <summary>
    /// Why a question of <paramref name="kind"/> about <paramref name="instance"/> offers no <c>fix</c>: nothing in the run could
    /// carry a solution out there. Null where something can. Asked as the question is raised, at the cost of the loop's or the
    /// handler's own declaration, which the visits before the question drew.
    /// </summary>
    /// <param name="instance">The step the question is about.</param>
    /// <param name="kind">The question's kind, one whose answers hold <c>fix</c>.</param>
    /// <param name="handler">The handler a question of a bound names; null for every other kind.</param>
    private string? WhyNoFix(FlowInstance instance, string kind, string? handler)
    {
        switch (kind)
        {
            case "recoveryBound":
                return RecoveryReaching(instance.DeclaredScope ?? _top) is var (_, bounded, _) ? WhyNoneIsCarriedOut(bounded, instance) : null;
            case "loopBound":
                return TakesASolution(instance.Place) ? null : "no agent works in the loop, so nothing in it could carry a solution out";
            case "visitBound":
                return instance.DeclaredScope is { } scope && handler is not null && HandlerNamed(scope, handler) is { } named && TakesASolution(PlaceOf(scope, named))
                    ? null
                    : $"no agent works in '{handler}', so it could carry no solution out";
        }

        if (kind == "failure")
        {
            if (instance.Cause == OutcomeCause.Configuration)
            {
                return "what is missing is yours to say in config.json, and no agent's work gives it";
            }

            if (instance.PlansFor is not null)
            {
                return "the step plans a solution chosen already";
            }

            if (instance is { IsRecoveryVisit: true, RaisedBy: { } source })
            {
                return WhyNoneIsCarriedOut(instance.Place, source);
            }
        }

        if (instance.IsAlways)
        {
            return RunsAtTheEnd;
        }

        if (kind == "failure" && instance.Step.Type == "reason")
        {
            return null;
        }

        return instance.Step.WorksOnTargets ? "the step works on one agent after another, and the answer is about one of them"
            : RecoveryAround(instance) is not null ? "the step is one of the run's recovery, which never calls itself"
            : RecoveryReaching(instance.DeclaredScope ?? _top) is not var (_, recovery, _) ? "the workflow has no recovery, which would carry a solution out"
            : WhyItTakesNone(recovery);
    }

    private const string RunsAtTheEnd = "the step runs at the end of the run, where nothing sends the run back to it";

    /// <summary>
    /// Why <paramref name="recovery"/>, working for <paramref name="source"/>, offers no <c>fix</c>: it was taken for the failure of
    /// a step it never sends the run back to, or it would tell no step the solution. Null otherwise - for an issue a triage
    /// sent it, wherever that ran, the solution is the issue's, and no step has to run again for it.
    /// </summary>
    /// <param name="recovery">The recovery.</param>
    /// <param name="source">The step whose failure, or the triage whose issue, it works for.</param>
    private string? WhyNoneIsCarriedOut(FlowScope.Placed recovery, FlowInstance source)
        => source.IsAlways && IssueSentToFix(source) is null ? RunsAtTheEnd : WhyItTakesNone(recovery);

    /// <summary>Why a recovery offers no <c>fix</c>: no step of it would be told the solution. Null where one would.</summary>
    private string? WhyItTakesNone(FlowScope.Placed recovery)
        => TakesASolution(recovery) ? null : "no agent works in the run's recovery and no step of it reads source.direction, so nothing in it could carry a solution out";

    /// <summary>
    /// Whether something in <paramref name="place"/> - a loop, a handler, a recovery - is told the solution it is given: an
    /// agent's step at any depth, which is told it at its prompt's end; or, in what an ending raises whole, a step that reads it
    /// as <c>source.direction</c>, but one in a handler inside it that is a group, whose source is another. Found once for each
    /// place of the definition.
    /// </summary>
    private bool TakesASolution(FlowScope.Placed place)
    {
        if (_takesASolution.TryGetValue(place, out var known))
        {
            return known;
        }

        var takes = false;
        var open = new Stack<(FlowScope.Placed At, bool Reads)>([(place, place.IsRecovery || place.Step is { IsGroup: true, On: not null })]);

        while (!takes && open.TryPop(out var one))
        {
            takes = one.At.Step.Type == "reason" || (one.Reads && ReadsTheSolution(one.At.Step));

            foreach (var member in one.At.Members)
            {
                open.Push((member, one.Reads && member.Step is not { IsGroup: true, On: not null }));
            }
        }

        return _takesASolution[place] = takes;
    }

    private readonly Dictionary<FlowScope.Placed, bool> _takesASolution = new(ReferenceEqualityComparer.Instance);

    /// <summary>Whether an expression or a template of <paramref name="step"/> reads <c>source.direction</c>.</summary>
    private static bool ReadsTheSolution(WorkflowStep step)
    {
        IEnumerable<string?> texts =
        [
            step.When, step.ForEach, step.Repeat?.Until, step.Repeat?.Blocking, step.Repeat?.Leftover, step.Filter?.Expression, step.FilterWhen, step.Questions, step.Submodules,
            .. step.With.Values,
            .. step.PreAnswer.SelectMany(before => new[] { before.When, before.Quote?.Text }),
            .. StartReadsOf(step).Select(read => read.Expression),
            .. ((step.Type is null ? null : WorkflowStepTypes.Find(step.Type))?.TemplateKeys ?? []).SelectMany(key => FlowStepTemplates.Texts(step, key)),
        ];

        return texts.OfType<string>().Any(text => WorkflowExpressions.ReadsOf(text).Any(read => read.Names is ["source", "direction", ..]));
    }

    /// <summary>
    /// Carries out <c>fix</c>, for every kind but an older issue's. What it says is held by the
    /// record of the step it is told to (<see cref="FlowInstance.Direction"/>) in the write that starts the work, and until that
    /// write the step's record names the question still, so a session that takes the run up between the two carries it out again.
    /// </summary>
    /// <param name="instance">The step the question is about.</param>
    /// <param name="asked">The question, answered.</param>
    private void CarryTheFix(FlowInstance instance, FlowQuestion asked)
    {
        var solution = SolutionChosen(asked);

        switch (asked.Kind)
        {
            case "loopBound":
                instance.Direction = solution;
                AnswerLoopBound(instance, "more");
                return;
            case "visitBound":
                CarryingOut(instance, asked.Id);
                var raised = RaiseFor(instance, solution: (asked.Handler!, solution));
                CarryingOut(instance, question: null);
                SettleWhereNoneIsRaised(instance, raised);
                return;
            case "recoveryBound":
                FixOf(FixLeave.Unasked(instance, FixLeave.For.APersonsAnswer), asked);
                return;
            case "failure" when instance.IsRecoveryVisit:
                // Its next visit is made on the question's answer as it stands then (TheFixOwedAfter), which this visit's own
                // record names from the write that says its next is owed.
                instance.Answered(new FlowAnswerGiven(asked.Id, FlowQuestions.Fix, solution, asked.Kind, instance.Attempt));
                Retry(instance);
                return;
            case "failure" when IsTriage(instance) && solution.Length > 0:
                FixAsThePersonSays(instance, solution, asked.Given[^1].By);
                return;
            case "failure" when instance.Step.Type == "reason":
                instance.Direction = solution;
                Retry(instance);
                return;
        }

        CarryingOut(instance, asked.Id);

        if (asked.Kind == "failure")
        {
            instance.State = FlowInstanceState.Failed;
        }
        else if (instance.State != FlowInstanceState.Failed)
        {
            End(instance, FlowInstanceState.Failed, FlowQuestions.FailCodeOf(asked.Kind), asked.Problem);
        }

        // The answer decides the failure, so no record says it owed from here: this session and the next would decide it again.
        ClearOwed(instance);
        FixOf(FixLeave.Unasked(instance, FixLeave.For.APersonsAnswer), asked);
        CarryingOut(instance, question: null);
    }

    /// <summary>
    /// The solution <paramref name="asked"/>, answered <c>fix</c>, is carried out by, as its agents are told it: the person's own or
    /// the one the answer alone took, with the plan made of it where it was planned.
    /// </summary>
    private string SolutionChosen(FlowQuestion asked)
    {
        var solution = asked.Given[^1].Text ?? string.Empty;

        return asked.Plan is not null && solution == asked.Solution && TextOf(_plans.GetValueOrDefault(asked.Id)?.Output?["plan"]) is { } plan
            ? $"{solution}\n\nThe plan made of it, which the person was given:\n\n{plan.Trim()}"
            : solution;
    }

    /// <summary>
    /// The question of a failed visit of the recovery whose <c>fix</c> its next visit is made on, as its answer stands now;
    /// null where that visit owes none, or a person has changed the answer to another since.
    /// </summary>
    /// <param name="before">The recovery's visit before; null where there is none.</param>
    private FlowQuestion? TheFixOwedAfter(FlowInstance? before)
        => before is { Retried: true, Answers: [.., { Kind: "failure", Answer: FlowQuestions.Fix } given] }
            && QuestionOf(given.Question) is { Given: [.., { Answer: FlowQuestions.Fix }] } asked
                ? asked
                : null;

    /// <summary>
    /// The solution the agent of <paramref name="instance"/> is told at the end of its prompt: the one its own record holds, or
    /// that of the nearest group around it that was given one - the loop, the handler, the visit of the recovery it works in.
    /// Null where none was given, and where the prompt says it itself.
    /// </summary>
    /// <param name="instance">The agent's step, about to start.</param>
    /// <param name="readsTheVisits">Whether its prompt reads <c>{source.direction}</c>, which is the solution of the visit it works in and of nothing else.</param>
    private string? SolutionToldTo(FlowInstance instance, bool readsTheVisits)
    {
        var holder = instance;
        var visit = VisitReadBy(instance.DeclaredScope ?? _top, instance);

        for (var at = instance.DeclaredScope; holder?.Direction is not { Length: > 0 } && at is not null; at = at.Parent)
        {
            // An iteration's scope is of the iteration; the solution a loop was given is the loop's own.
            var group = at.OwnGroupInstance ?? at.GroupInstance;
            holder = group?.Direction is { Length: > 0 } ? group : at.LoopOf;
        }

        return holder?.Direction is { Length: > 0 } solution && !(readsTheVisits && holder == visit)
            ? $"\n\nThis work was asked of a person, and the solution to carry out was chosen. It decides how you do it:\n\n{solution}"
            : null;
    }

    /// <summary>
    /// The visit whose solution <paramref name="reader"/> in <paramref name="scope"/> reads as <c>source.direction</c>: a step that
    /// makes a plan reads its own, and every other that of the nearest group around it an ending raised (<see cref="RaisedGroupOf"/>).
    /// Null outside every one.
    /// </summary>
    private static FlowInstance? VisitReadBy(Scope scope, FlowInstance? reader) => reader is { PlansFor: not null } ? reader : RaisedGroupOf(scope);

    /// <summary>What a question means, with why it offers no <c>fix</c> where it could have.</summary>
    /// <param name="means">What it means otherwise; null for nothing.</param>
    /// <param name="noFix">Why it offers none; null where it does, or its kind never does.</param>
    private static string? WithWhyNoFix(string? means, string? noFix)
        => noFix is null ? means
            : $"{(means is null ? string.Empty : $"{ReportText.Sentence(means)} ")}No '{FlowQuestions.Fix}' is offered: {noFix}";
}
