using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>Declared steps as the engine names them, by their place in a definition (<see cref="FlowScope.Placed"/>), for the rows that name one by its path.</summary>
internal static class DeclaredSteps
{
    /// <summary>The step declared at <paramref name="path"/>; null where the path is null, for the top of the flow.</summary>
    /// <param name="definition">The definition.</param>
    /// <param name="path">The step's dotted path.</param>
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(path))]
    public static FlowScope.Placed? PlaceOf(this WorkflowDefinition definition, string? path)
        => path is null ? null : FlowScope.Of(definition).At(path) ?? throw new ArgumentException($"the definition holds no step at '{path}'", nameof(path));

    /// <summary>The run whose files a refusal of <see cref="PlacedIn"/> names: none is kept.</summary>
    private static readonly OrchestratorLayout Nowhere = new("r1", "r1");

    /// <summary><paramref name="flow"/> held to <paramref name="definition"/>, as every reader that holds the two takes them; refused where a record names no step of it.</summary>
    /// <param name="flow">The run's state.</param>
    /// <param name="definition">The definition.</param>
    public static FlowPlaced PlacedIn(this FlowFile flow, WorkflowDefinition definition) => FlowPlaced.Of(flow, definition, Nowhere);

    /// <summary>
    /// <paramref name="flow"/>, whose records a row names by their declared steps' dotted paths, as a run this build begins
    /// writes them: each names its declared step by its name and its place, and each visit of the recovery the failed step it
    /// puts right by its place (<see cref="FlowRecoveryThread.OfFailure"/>).
    /// </summary>
    /// <param name="flow">The run's state.</param>
    /// <param name="definition">The definition, which holds every step the records name.</param>
    public static FlowFile ByPlace(this FlowFile flow, WorkflowDefinition definition)
    {
        var tree = FlowScope.Of(definition);

        return flow with { Steps = [.. flow.Steps.Select(Placed)] };

        FlowStepRecord Placed(FlowStepRecord record)
        {
            var place = tree.PlaceOf(record) ?? throw new ArgumentException($"'{record.Instance}' names no step of the definition", nameof(flow));
            string? why = null;
            var thread = record.Thread is null ? null : record.Thread.PlacedIn(tree, out why) ?? throw new ArgumentException($"'{record.Instance}' {why}", nameof(flow));
            return record with { Step = place.Name, Place = place.Index, Thread = thread };
        }
    }

    /// <summary><paramref name="step"/> as the one step of a definition: a place for an instance no definition is read for.</summary>
    /// <param name="step">The step.</param>
    public static FlowScope.Placed Alone(WorkflowStep step) => FlowScope.Of(new WorkflowDefinition("flow", new Dictionary<string, FlowAnswer>(), [], [], [], [step], "flow.yml")).Top[0];

    /// <summary>The recovery of a definition whose one step, and the recovery's, is <paramref name="step"/>: the place a visit of a recovery stands at.</summary>
    /// <param name="step">The step.</param>
    public static FlowScope.Placed Recovery(WorkflowStep step)
        => FlowScope.Of(new WorkflowDefinition("flow", new Dictionary<string, FlowAnswer>(), [], [], [], [step], "flow.yml")
        {
            Recover = new FlowRecover(null, [step], FlowRecover.FailedStep, FlowRecover.PauseOnFailure),
        }).At(FlowScope.Recovery)!;

    /// <summary>A step named <paramref name="name"/> of type <paramref name="type"/>, as the one step of a definition.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="type">Its type.</param>
    public static FlowScope.Placed Alone(string name, string type = "orient") => Alone(new WorkflowStep { Name = name, Type = type });

    /// <summary>The models of <paramref name="byPath"/>, each by its step's place, as the engine takes them; null where none is given.</summary>
    /// <param name="definition">The definition.</param>
    /// <param name="byPath">Each model, by its step's dotted path.</param>
    public static IReadOnlyDictionary<FlowScope.Placed, string>? ModelsOf(this WorkflowDefinition definition, IReadOnlyDictionary<string, string>? byPath)
        => byPath?.ToDictionary(model => definition.PlaceOf(model.Key), model => model.Value);
}
