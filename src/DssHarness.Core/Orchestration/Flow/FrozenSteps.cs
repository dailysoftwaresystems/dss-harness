using System.Globalization;
using System.Text.Json;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// A run's definition as this build writes its <c>definition.json</c> and takes its digest: the definition with no step in
/// it, and every step an entry of its own - its own members, with its own steps and its use's recovery's left out - beside
/// where it stands: how many entries before it its parent is, none for a step of the flow or of the flow's recovery, and
/// which of its parent's lists holds it. One entry a step however deep it nests, each written at the same depth, so the text
/// grows with the steps alone, never with how deep they nest. An earlier release wrote each step inside its parent, and such
/// a file is read as it was written (<see cref="FrozenDefinition.Read"/>).
/// </summary>
/// <param name="Definition">The definition, its steps and its recovery's left out.</param>
/// <param name="Steps">Every step of it, each after its parent, in the order the definition holds them.</param>
public sealed record FrozenSteps(WorkflowDefinition Definition, IReadOnlyList<FrozenStep> Steps)
{
    /// <summary>The list a step stands in where it is one of its parent's own steps, or of the flow's.</summary>
    public const string StepsList = "steps";

    /// <summary>The list a step stands in where it is one of its parent's use's recovery's steps, or of the flow's recovery's.</summary>
    public const string RecoverList = "recover";

    /// <summary>
    /// <paramref name="definition"/> with every step an entry of its own, each after its parent: a step's own steps after
    /// it, then its use's recovery's, then its next sibling - written from a stack of the lists still to write, each step
    /// once, so no nesting is recursed through however deep.
    /// </summary>
    /// <param name="definition">The definition, whole.</param>
    public static FrozenSteps Of(WorkflowDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        var entries = new List<FrozenStep>();
        var lists = new Stack<(IReadOnlyList<WorkflowStep> Steps, int Next, int? Parent, string In)>();

        if (definition.Recover is { } recover)
        {
            lists.Push((recover.Steps, 0, null, RecoverList));
        }

        lists.Push((definition.Steps, 0, null, StepsList));

        while (lists.TryPop(out var list))
        {
            if (list.Next == list.Steps.Count)
            {
                continue;
            }

            // One step of the work: each step is written once.
            Work.Step();

            var step = list.Steps[list.Next];
            var at = entries.Count;

            entries.Add(new FrozenStep(at - list.Parent, list.In, Alone(step)));
            lists.Push(list with { Next = list.Next + 1 });

            if (step.Use?.Recover is { Steps.Count: > 0 } used)
            {
                lists.Push((used.Steps, 0, at, RecoverList));
            }

            if (step.Steps.Count > 0)
            {
                lists.Push((step.Steps, 0, at, StepsList));
            }
        }

        return new(definition with { Steps = [], Recover = definition.Recover is { } own ? own with { Steps = [] } : null }, entries);
    }

    /// <summary>
    /// The definition whole again: each step given its own steps and its use's recovery's, from the last entry to the first -
    /// a step's entries stand after it, so each is whole before its parent is - each entry looked at twice, so no nesting is
    /// recursed through however deep.
    /// </summary>
    /// <exception cref="JsonException">
    /// An entry names a parent no entry before it is, a list its parent has not, or holds steps of its own - its own steps or
    /// its use's recovery's - or the definition or its recovery holds steps of its own, as no definition written step by
    /// step does.
    /// </exception>
    public WorkflowDefinition Whole()
    {
        // Every step stands as an entry, the flow's and its recovery's as much as any step's members: a definition that
        // holds steps of its own would be read as a tree beside its entries, and is refused as an entry that holds them is.
        if (Definition.Steps.Count > 0)
        {
            throw new JsonException("the definition holds steps of its own, which stand in the definition's steps as entries of their own");
        }

        if (Definition.Recover?.Steps.Count > 0)
        {
            throw new JsonException("the definition's recovery holds steps of its own, which stand in the definition's steps as entries of their own");
        }

        var own = new List<int>?[Steps.Count];
        var recovering = new List<int>?[Steps.Count];
        var flow = new List<int>();
        var flowRecovering = new List<int>();

        for (var at = 0; at < Steps.Count; at++)
        {
            // One step of the work: each entry is placed once.
            Work.Step();

            var entry = Steps[at];

            if (entry.In is not (StepsList or RecoverList))
            {
                throw new JsonException($"{Said(at, entry)} stands in '{entry.In}', and a step stands in '{StepsList}' or '{RecoverList}'");
            }

            if (entry.Step.Steps.Count > 0 || entry.Step.Use?.Recover?.Steps.Count > 0)
            {
                throw new JsonException($"{Said(at, entry)} holds steps of its own, which stand after it as entries of their own");
            }

            if (entry.Parent is not { } back)
            {
                if (entry.In == RecoverList && Definition.Recover is null)
                {
                    throw new JsonException($"{Said(at, entry)} stands in the flow's recovery, and the definition has none");
                }

                (entry.In == StepsList ? flow : flowRecovering).Add(at);
                continue;
            }

            if (back < 1 || back > at)
            {
                throw new JsonException($"{Said(at, entry)} names its parent {back.ToString(CultureInfo.InvariantCulture)} entries before it, where no step stands");
            }

            var parent = at - back;

            if (entry.In == RecoverList && Steps[parent].Step.Use?.Recover is null)
            {
                throw new JsonException($"{Said(at, entry)} stands in the recovery of the workflow step {parent.ToString(CultureInfo.InvariantCulture)} uses, and it uses none with one");
            }

            ((entry.In == StepsList ? own : recovering)[parent] ??= []).Add(at);
        }

        var whole = new WorkflowStep[Steps.Count];

        for (var at = Steps.Count - 1; at >= 0; at--)
        {
            // One step of the work: each step is made whole once.
            Work.Step();

            var step = Steps[at].Step;

            whole[at] = step with
            {
                Steps = own[at] is { } steps ? [.. steps.Select(child => whole[child])] : step.Steps,
                Use = recovering[at] is { } recovered ? step.Use! with { Recover = step.Use.Recover! with { Steps = [.. recovered.Select(child => whole[child])] } } : step.Use,
            };
        }

        return Definition with
        {
            Steps = [.. flow.Select(at => whole[at])],
            Recover = Definition.Recover is { } recover ? recover with { Steps = [.. flowRecovering.Select(at => whole[at])] } : null,
        };
    }

    /// <summary>An entry as a refusal names it: its place among the entries, from 0, and its step's name.</summary>
    private static string Said(int at, FrozenStep entry)
        => $"step {at.ToString(CultureInfo.InvariantCulture)} of the definition's steps ('{entry.Step.Name}')";

    /// <summary><paramref name="step"/> on its own: its own steps and its use's recovery's left out, each an entry of its own.</summary>
    private static WorkflowStep Alone(WorkflowStep step)
        => step with
        {
            Steps = [],
            Use = step.Use is { Recover: { } recover } use ? use with { Recover = recover with { Steps = [] } } : step.Use,
        };
}

/// <summary>One step of a definition as <see cref="FrozenSteps"/> writes it.</summary>
/// <param name="Parent">How many entries before this one its parent stands; null where it is a step of the flow or of the flow's recovery.</param>
/// <param name="In">Which list of its parent's holds it: <see cref="FrozenSteps.StepsList"/> or <see cref="FrozenSteps.RecoverList"/>.</param>
/// <param name="Step">The step on its own, its own steps and its use's recovery's left out.</param>
public sealed record FrozenStep(int? Parent, string In, WorkflowStep Step);
