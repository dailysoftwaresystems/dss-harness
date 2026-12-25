using DssHarness.Core.Codebase;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>One step instance whose working set a reason step is given, and the agent whose directory keeps it.</summary>
/// <param name="Instance">The instance's id: a key in a run this build began, its dotted spelling in one an earlier release began (<see cref="FlowInstanceTree"/>).</param>
/// <param name="Agent">The agent it works in; null where it works in none.</param>
public record FlowWorkedFrom(string Instance, string? Agent);

/// <summary>
/// The working sets a reason step's context pack is seeded from (value 372): those of the step it goes on with, of each
/// step it depends on directly, and of its own earlier visits - so a round's <c>rework</c> starts from what the last
/// <c>rework</c> edited and what the reviewers read, and <c>mend</c> from what <c>implement</c> edited.
/// </summary>
public static class FlowWorkingSets
{
    /// <summary>
    /// The seeds the working sets of <paramref name="sources"/> give, in their order (<see cref="CodebaseWorkingSet.Seeds(IEnumerable{CodebaseWorkingSet})"/>):
    /// each kept in its instance's directory, a source that kept none giving none.
    /// </summary>
    /// <param name="store">Reads each working set.</param>
    /// <param name="layout">Where the run keeps its steps.</param>
    /// <param name="sources">The instances, as the coordinator gave them (<see cref="FlowStepRun.WorkedFrom"/>).</param>
    /// <exception cref="HarnessException">A working set kept does not read as one (<see cref="HarnessExit.Refused"/>).</exception>
    public static IReadOnlyList<ContextPackWorked> SeedsOf(OrchestrationStore store, OrchestratorLayout layout, IReadOnlyList<FlowWorkedFrom> sources)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(sources);

        return CodebaseWorkingSet.Seeds(SetsOf(store, layout, sources));
    }

    /// <summary>
    /// The seeds the working sets of <paramref name="sources"/> give, as <see cref="SeedsOf(OrchestrationStore, OrchestratorLayout, IReadOnlyList{FlowWorkedFrom})"/>
    /// gives them, where they end with the step's own earlier visits (<paramref name="earlier"/>, newest first there): the
    /// visits' seeds read once for the thread of them, each visit's set put before those of the ones before it as the work
    /// goes on (<see cref="CodebaseWorkingSet.Seeds(IEnumerable{CodebaseWorkingSet}, IEnumerable{ContextPackWorked})"/>),
    /// and the rest's read here. So a step that goes on over many rounds reads each visit's working set once, never once
    /// for each round after it.
    /// </summary>
    /// <param name="store">Reads each working set.</param>
    /// <param name="layout">Where the run keeps its steps.</param>
    /// <param name="sources">The instances, as the coordinator gave them (<see cref="FlowStepRun.WorkedFrom"/>).</param>
    /// <param name="earlier">The step's own earlier visits (<see cref="FlowStepRun.Earlier"/>).</param>
    /// <exception cref="HarnessException">A working set kept does not read as one (<see cref="HarnessExit.Refused"/>).</exception>
    public static IReadOnlyList<ContextPackWorked> SeedsOf(OrchestrationStore store, OrchestratorLayout layout, IReadOnlyList<FlowWorkedFrom> sources, FlowEarlierVisits earlier)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(earlier);

        if (earlier.Visits.Count == 0 || earlier.EndOf(sources, newestLast: false) is not { } visits)
        {
            return SeedsOf(store, layout, sources);
        }

        // The visits' seeds, newest first: each added before those of the ones before it, all of them read at once.
        var seeds = earlier.Read<IReadOnlyList<ContextPackWorked>>(
            nameof(SeedsOf),
            [],
            (before, added) => CodebaseWorkingSet.Seeds(SetsOf(store, layout, [.. Enumerable.Reverse(added)]), before));

        return CodebaseWorkingSet.Seeds(SetsOf(store, layout, [.. sources.Take(sources.Count - visits)]), seeds);
    }

    /// <summary>The working sets <paramref name="sources"/> kept, in their order, a source that kept none giving none.</summary>
    private static IEnumerable<CodebaseWorkingSet> SetsOf(OrchestrationStore store, OrchestratorLayout layout, IReadOnlyList<FlowWorkedFrom> sources)
        => sources
            .Select(source => store.ReadWorkingSet(layout.InstanceDirectory(store.FileSystem, source.Instance, source.Agent)))
            .OfType<CodebaseWorkingSet>();
}
