using System.Collections;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>One visit of a step, by its instance, and those before it: never changed once made, so visits share what stands before them.</summary>
/// <param name="Visit">The visit.</param>
/// <param name="Before">The visit before it, with those before that; null for the first.</param>
internal sealed record FlowVisitsBack(string Visit, FlowVisitsBack? Before);

/// <summary>
/// The folds a step is there to put right (<see cref="FlowStepRun.Mends"/>): each visit of the step its group was raised over, then
/// those of each group around that. Never changed once made, and read a visit at a time as it is gone over, so a run is given
/// it at no cost of how many there are, and may ask it on a thread of its own.
/// </summary>
internal sealed class FlowMends : IEnumerable<string>
{
    private readonly FlowVisitsBack? _mended;
    private readonly FlowMends? _around;

    private FlowMends()
    {
    }

    /// <summary>The visits of a step, and what stands around the group raised over it.</summary>
    /// <param name="mended">The step's visits, the newest first.</param>
    /// <param name="around">What the groups around put right.</param>
    public FlowMends(FlowVisitsBack mended, FlowMends around)
    {
        _mended = mended;
        _around = around;
    }

    /// <summary>None: what a step no such group holds puts right.</summary>
    public static FlowMends None { get; } = new();

    /// <inheritdoc/>
    public IEnumerator<string> GetEnumerator()
    {
        for (var at = this; at is not null; at = at._around)
        {
            for (var visit = at._mended; visit is not null; visit = visit.Before)
            {
                Work.Step();
                yield return visit.Visit;
            }
        }
    }

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
