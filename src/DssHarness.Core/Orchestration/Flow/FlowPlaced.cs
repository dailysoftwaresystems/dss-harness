using DssHarness.Core.Results;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// A run's state beside the definition its run froze as it began, each step's record held to that definition
/// (<see cref="FlowStepRecord.PlaceProblem"/>): the one form in which a reader that holds the two takes them - a resume, the
/// gates an amendment passes, a status's facts and what may still come of the run, the facts an advisor is given, the
/// report's critical path. This type alone makes one, so no reader guesses which step a record is of, or leaves one out for
/// naming none.
/// </summary>
public sealed class FlowPlaced
{
    private FlowPlaced(FlowFile flow, WorkflowDefinition definition, FlowScope.Tree tree, OrchestratorLayout layout)
    {
        Layout = layout;
        Flow = flow;
        Definition = definition;
        Tree = tree;
    }

    /// <summary>The run's own places, by which its files are named.</summary>
    public OrchestratorLayout Layout { get; }

    /// <summary>The run's state whole.</summary>
    public FlowFile Flow { get; }

    /// <summary>The definition the run froze as it began.</summary>
    public WorkflowDefinition Definition { get; }

    /// <summary>The definition's placed steps, which every record of <see cref="Flow"/> names one of.</summary>
    public FlowScope.Tree Tree { get; }

    /// <summary>The run's state held to its definition, for a reader with nothing to do where the two do not agree.</summary>
    /// <param name="flow">The run's state whole.</param>
    /// <param name="definition">The run's frozen definition.</param>
    /// <param name="layout">The run, whose file the refusal names (<see cref="OrchestratorLayout.StepsFile"/>).</param>
    /// <exception cref="HarnessException">
    /// A record names a step the definition does not hold, or holds under another name (<see cref="HarnessExit.Refused"/>).
    /// </exception>
    public static FlowPlaced Of(FlowFile flow, WorkflowDefinition definition, OrchestratorLayout layout)
    {
        var (placed, why) = OrWhy(flow, definition, layout);

        return placed ?? throw FlowStepRecord.Misplaced(why!);
    }

    /// <summary><paramref name="flow"/> as a model is told it: no wait of a step names who holds a room of the machine (<see cref="FlowWaits.ForAModel"/>). The state itself where none does.</summary>
    /// <param name="flow">The run's state.</param>
    internal static FlowFile ForAModel(FlowFile flow)
    {
        ArgumentNullException.ThrowIfNull(flow);

        return flow.Steps.Any(step => step.WaitsOn.Any(wait => FlowWaits.ForAModel(wait) != wait))
            ? flow with { Steps = [.. flow.Steps.Select(step => step with { WaitsOn = [.. step.WaitsOn.Select(FlowWaits.ForAModel)] })] }
            : flow;
    }

    /// <summary>
    /// The run's state held to its definition, or which record of it names no step of the definition, for a reader that says
    /// so and goes on with the rest.
    /// </summary>
    /// <param name="flow">The run's state whole.</param>
    /// <param name="definition">The run's frozen definition.</param>
    /// <param name="layout">The run, whose file the words name.</param>
    /// <returns>The two held together, or, where they do not agree, the file, the record and what it names.</returns>
    public static (FlowPlaced? Placed, string? Why) OrWhy(FlowFile flow, WorkflowDefinition definition, OrchestratorLayout layout)
    {
        ArgumentNullException.ThrowIfNull(flow);
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(layout);

        var tree = FlowScope.Of(definition);

        foreach (var step in Work.Each(flow.Steps))
        {
            if (step.PlaceProblem(tree) is { } why)
            {
                return (null, FlowStepRecord.MisplacedIn(layout.StepsFile, FlowInstanceTree.Of(flow).Said(step.Instance), why));
            }
        }

        return (new FlowPlaced(flow, definition, tree, layout), null);
    }

    /// <summary>The declared step <paramref name="record"/> is an instance of: every record of <see cref="Flow"/> names one.</summary>
    /// <param name="record">A record of <see cref="Flow"/>.</param>
    public FlowScope.Placed PlaceOf(FlowStepRecord record)
        => Tree.PlaceOf(record) ?? throw new ArgumentException($"'{record.Instance}' names no step of the run's definition, and no record of its state does that", nameof(record));
}
