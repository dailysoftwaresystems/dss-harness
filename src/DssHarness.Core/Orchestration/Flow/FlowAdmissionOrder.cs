namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// Where a step that has not started stands among those the run could start, the least first: the visit a plan update raised
/// and the triage of an issue that stops a step, with each step of the visit of the recovery that mends it, before every other; then by the pass that drew it, the earliest first, one not drawn yet after every one that is; then by
/// its turn among the steps the definition declares (<see cref="FlowScope.Placed.Turn"/>): the place it is declared in, and of siblings that may
/// start together the one that took longest in earlier runs first; one whose record says none after those that say it. Steps that stand alike go in
/// the order the run made them. The one owner of the order, which the engine's admission walks the steps in and a reader of
/// the run's records works out what starts next by.
/// </summary>
/// <param name="Ahead">Whether it goes before every other: a plan update raised the visit, or it triages an issue that stops a step, or is of its mend.</param>
/// <param name="DrawnIn">The pass that drew it, in the run's own order; 0 where none did yet.</param>
/// <param name="Turn">The turn of its declared step in the run's definition.</param>
internal readonly record struct FlowAdmissionOrder(bool Ahead, long DrawnIn, int Turn) : IComparable<FlowAdmissionOrder>
{
    /// <summary>The order itself, of a run's steps: steps that stand alike in the order the run made them (<see cref="FlowInstance.MadeAt"/>), so no two are alike.</summary>
    public static IComparer<FlowInstance> Steps { get; } = Comparer<FlowInstance>.Create(static (one, other) =>
    {
        var order = Of(one).CompareTo(Of(other));
        return order != 0 ? order : one.MadeAt.CompareTo(other.MadeAt);
    });

    /// <summary>Where <paramref name="instance"/> stands.</summary>
    /// <param name="instance">A step of the run, as its engine holds it.</param>
    public static FlowAdmissionOrder Of(FlowInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);

        return new(instance.RaisedByUpdate is not null || instance.Issue is { Blocks: true } || instance.MendsABlocker, instance.DrawnIn, instance.Place.Turn);
    }

    /// <summary>Where the step of <paramref name="record"/> stands.</summary>
    /// <param name="record">A step of the run, as its record says it.</param>
    public static FlowAdmissionOrder Of(FlowStepRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        return new(record.RaisedByUpdate is not null || record.Issue is { Blocks: true } || record.MendsABlocker == true, record.DrawnIn ?? 0, record.Turn ?? record.Place ?? int.MaxValue);
    }

    /// <summary>Where the step of <paramref name="step"/> stands.</summary>
    /// <param name="step">A step of the run, as a change of it holds it.</param>
    public static FlowAdmissionOrder Of(FlowSnapshotStep step)
    {
        ArgumentNullException.ThrowIfNull(step);

        return new(step.RaisedByUpdate is not null || step.Issue is { Blocks: true } || step.MendsABlocker == true, step.DrawnIn ?? 0, step.Place.Turn);
    }

    /// <summary>
    /// Where each of <paramref name="steps"/> stands against another, as their records say them: by the order, and steps that
    /// stand alike in the order the run made them, which is the order they are listed in - as the engine orders the steps
    /// themselves (<see cref="Steps"/>). The answer, of a step's id and another's: below 0 where the first stands before the
    /// other, 0 where they are one, above 0 where it stands after; null where either is none of them. Costs the steps once.
    /// </summary>
    /// <param name="steps">The run's steps, by id and where each stands, in the order the run made them.</param>
    public static Func<string, string, int?> Among(IReadOnlyList<(string Id, FlowAdmissionOrder Order)> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        var at = new Dictionary<string, (FlowAdmissionOrder Order, int Made)>(steps.Count, StringComparer.Ordinal);

        for (var made = 0; made < steps.Count; made++)
        {
            Work.Step();
            at[steps[made].Id] = (steps[made].Order, made);
        }

        return (step, other) => at.TryGetValue(step, out var one) && at.TryGetValue(other, out var two)
            ? one.Order.CompareTo(two.Order) is var order && order != 0 ? order : one.Made.CompareTo(two.Made)
            : null;
    }

    /// <summary>
    /// The steps that would start now, in the order they would: each that has not started, is no group and waits on nothing -
    /// its own words none, and no queue it waits in named (<see cref="FlowStepRecord.Queue"/>).
    /// </summary>
    /// <param name="steps">The run's steps, in the order the run made them.</param>
    public static IReadOnlyList<string> Next(IEnumerable<FlowStepRecord> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);

        return
        [
            .. steps
                .Where(step => step is { Group: false, State: nameof(FlowInstanceState.NotStarted), WaitsOn: [], Queue: null })
                .OrderBy(Of)
                .Select(step => step.Instance),
        ];
    }

    /// <inheritdoc/>
    public int CompareTo(FlowAdmissionOrder other)
    {
        var raised = other.Ahead.CompareTo(Ahead);

        if (raised != 0)
        {
            return raised;
        }

        var drawn = Drawn(DrawnIn).CompareTo(Drawn(other.DrawnIn));
        return drawn != 0 ? drawn : Turn.CompareTo(other.Turn);

        static long Drawn(long pass) => pass == 0 ? long.MaxValue : pass;
    }
}
