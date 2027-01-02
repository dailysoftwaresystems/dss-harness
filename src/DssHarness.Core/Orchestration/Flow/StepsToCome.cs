using System.Text.Json.Nodes;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>Whether a run will begin a step, as far as it can be told before it does.</summary>
internal enum StepComing
{
    /// <summary>It will not: it is over, or its condition does not hold.</summary>
    Never,

    /// <summary>What the run itself meets decides: it stands in for a failure or an ending, it is raised, or its condition reads what is not known yet.</summary>
    Perhaps,

    /// <summary>It will, unless the run ends before it. A step of a <c>forEach</c> is among these: that its list may be empty is no choice the workflow leaves open.</summary>
    Surely,
}

/// <summary>
/// Which steps of a workflow are to come, told of each from itself and every group around it: what is over, what a failure or an
/// ending alone begins, and each <c>when</c> that can be answered now - one that reads only the run's inputs, and of an
/// <c>orient</c> step what the checkout says of its remote and the configuration of its legs. What a session asks before it begins is a fault of a step that surely comes alone.
/// </summary>
internal sealed class StepsToCome
{
    private readonly Dictionary<string, (StepComing Coming, string? Condition)> _steps = new(StringComparer.Ordinal);

    /// <param name="workflow">The workflow.</param>
    /// <param name="over">Whether the step at a path is over.</param>
    /// <param name="inputs">The run's inputs, resolved.</param>
    /// <param name="unknown">The names among them nothing gives a value yet.</param>
    /// <param name="checkout">The main checkout, as an <c>orient</c> step would read it.</param>
    /// <param name="legs">How many legs the configuration declares.</param>
    /// <param name="records">The run's records, whose <c>orient</c> steps that ended have said what their conditions read; none where there is no run yet.</param>
    public StepsToCome(WorkflowDefinition workflow, Func<string, bool> over, IReadOnlyDictionary<string, string> inputs, IReadOnlyCollection<string> unknown, FlowCheckout checkout, int legs, IReadOnlyList<FlowStepRecord> records)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        ArgumentNullException.ThrowIfNull(over);
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(unknown);
        ArgumentNullException.ThrowIfNull(checkout);
        ArgumentNullException.ThrowIfNull(records);

        var scope = FlowScope.Of(workflow);
        var given = FlowInputs.AsObject(inputs);
        var said = records.Where(record => record is { Place: not null, Output: JsonObject }).ToLookup(record => record.Place!.Value, record => (JsonObject)record.Output!);
        var orients = scope.OfType("orient").Where(placed => placed.Parent is null).ToDictionary(
            placed => placed.Name,
            placed => said[placed.Index].LastOrDefault() ?? new JsonObject { ["hasRemote"] = checkout.HasRemote, ["onForge"] = checkout.OnForge, ["hasLegs"] = legs > 0, ["legCount"] = legs },
            StringComparer.Ordinal);
        var places = new Dictionary<FlowScope.Placed, (StepComing Coming, string? Condition, bool Used)>(ReferenceEqualityComparer.Instance);

        // A group's place is met before those in it.
        foreach (var placed in scope.All)
        {
            var (around, condition, used) = placed.Parent is { } parent ? places[parent] : (StepComing.Surely, null, false);
            var step = placed.Step;
            var (itself, why) = over(placed.Path) ? (StepComing.Never, null)
                : placed.IsRecovery ? (StepComing.Perhaps, "only after a step that failed")
                : step.On is not null ? (StepComing.Perhaps, "only after the ending it waits for")
                : step.Raised is not null ? (StepComing.Perhaps, "only where it is raised")
                : step.When is { } when ? (Answer(when, used), $"only when {when}")
                : (StepComing.Surely, (string?)null);

            places[placed] = around <= itself ? (around, condition, used || step.Use is not null) : (itself, why, used || step.Use is not null);
        }

        foreach (var (placed, (coming, condition, _)) in places)
        {
            _steps[placed.Path] = (coming, coming == StepComing.Perhaps ? condition : null);
        }

        // A used workflow reads names of its own, which say nothing of the run's.
        StepComing Answer(string when, bool used)
        {
            if (used)
            {
                return StepComing.Perhaps;
            }

            try
            {
                var value = FlowExpression.Parse(when).Evaluate(Read);

                return value.IsMissing ? StepComing.Perhaps : value.AsBoolean(when) ? StepComing.Surely : StepComing.Never;
            }
            catch (UnresolvedReadException)
            {
                return StepComing.Perhaps;
            }
        }

        FlowValue Read(FlowExpression.Path path)
        {
            var key = path.Steps is [{ Key: { } first }, ..] ? first : null;

            return path.Root == "input" && key is not null && !unknown.Contains(key) ? FlowValue.Of(given)
                : key is not null && orients.TryGetValue(path.Root, out var facts) && facts.ContainsKey(key) ? FlowValue.Of(facts)
                : throw new UnresolvedReadException($"'{path.Root}' is not known before the run reaches it");
        }
    }

    /// <summary>Whether the step at <paramref name="path"/> is to come.</summary>
    /// <param name="path">The step's path.</param>
    public StepComing Of(string path) => _steps.TryGetValue(path, out var step) ? step.Coming : StepComing.Surely;

    /// <summary>What decides whether the step at <paramref name="path"/> comes, as <c>only when input.publish</c>; null where nothing open does.</summary>
    /// <param name="path">The step's path.</param>
    public string? Condition(string path) => _steps.TryGetValue(path, out var step) ? step.Condition : null;
}
