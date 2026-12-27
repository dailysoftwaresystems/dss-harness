using DssHarness.Core.Execution;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>How a slice of a run - one of its work items - stands, for another slice's agent.</summary>
public enum FlowSliceStanding
{
    /// <summary>Planned, and no step of it has begun: nobody works on it.</summary>
    NotBegun,

    /// <summary>Under way: a step of it runs, or is to run as soon as the run lets it.</summary>
    AtWork,

    /// <summary>Under way and standing still: no step of it runs, and its agent is paused, a step of it waits for a person's answer, or an older issue stopped one.</summary>
    Paused,

    /// <summary>Ended: nothing more of it runs unless something opens it again.</summary>
    Over,
}

/// <summary>One slice of a run, as another slice's agent is told of it.</summary>
/// <param name="Named">The work item, with what it was planned to do.</param>
/// <param name="Standing">How it stands.</param>
/// <param name="Now">Its steps that run or wait, in the order they began, those not begun last (<see cref="FlowStatus.IsUnderWay"/>).</param>
/// <param name="Owns">The paths its plan lets it write, as the plan says them.</param>
/// <param name="Agents">Each agent that writes its code.</param>
public sealed record FlowSlice(FlowNamedItem Named, FlowSliceStanding Standing, IReadOnlyList<ItemViewStep> Now, IReadOnlyList<string> Owns, IReadOnlyList<string> Agents)
{
    /// <summary>What an agent names it by: its name, or its instance's spelling where another slice has that name too.</summary>
    public string Name => Named.Asked;

    /// <summary>What it is to deliver, as its plan says it in one line; null where the plan says none.</summary>
    public string? Aim => FlowWorkItems.TitleOf(Named.Planned);

    /// <summary>Whether somebody works on it, or goes on with it once what it waits for is there.</summary>
    public bool UnderWay => Standing is FlowSliceStanding.AtWork or FlowSliceStanding.Paused;
}

/// <summary>
/// The slices of a run and how each stands: the one owner of which are at work, for every tool by which one slice's agent
/// learns of another. Read from the run's records alone, in one pass over its steps; it opens no file and starts nothing.
/// </summary>
public sealed class FlowSlices
{
    private readonly FlowItems _items;
    private readonly FlowNamedItems _named;

    private FlowSlices(FlowItems items, FlowNamedItems named, IReadOnlyList<FlowSlice> all)
    {
        _items = items;
        _named = named;
        All = all;
        UnderWay = [.. all.Where(slice => slice.UnderWay)];
    }

    /// <summary>Every slice of the run: each that began, in the order the run made them, then each planned that has not.</summary>
    public IReadOnlyList<FlowSlice> All { get; }

    /// <summary>Those at work or paused, in the same order.</summary>
    public IReadOnlyList<FlowSlice> UnderWay { get; }

    /// <summary>The slices <paramref name="flow"/> records. Linear in the run's steps, but for the order of each slice's own (<see cref="ItemViewReader.View"/>).</summary>
    /// <param name="flow">The run's state.</param>
    /// <param name="items">Its work items (<see cref="FlowItems.Of"/>).</param>
    public static FlowSlices Of(FlowFile flow, FlowItems items)
    {
        ArgumentNullException.ThrowIfNull(flow);
        ArgumentNullException.ThrowIfNull(items);

        var named = FlowNamedItems.Of(flow, items);
        var readers = named.All.Where(item => item.Item is not null).ToDictionary(item => item.Item!, item => new ItemViewReader(item, items), StringComparer.Ordinal);

        foreach (var step in Work.Each(flow.Steps))
        {
            if (items.ItemOf(step.Instance) is { } item && readers.TryGetValue(item, out var reader))
            {
                _ = reader.Take(step);
            }
        }

        return new FlowSlices(items, named, [.. named.All.Select(item => item.Item is { } began ? SliceOf(readers[began].View()) : new FlowSlice(item, FlowSliceStanding.NotBegun, [], FlowWorkItems.OwnedOf(item.Planned), []))]);
    }

    /// <summary>The slice an agent names, whatever its standing; or why it names none, with the names to choose from (<see cref="FlowNamedItems.Find"/>).</summary>
    /// <param name="asked">What the agent gives.</param>
    /// <param name="by">What it was given as, which a refusal says.</param>
    public (FlowSlice? Slice, string? Refusal) Find(string asked, string by = "slice")
    {
        var (item, refusal) = _named.Find(asked, by);

        return item is null ? (null, refusal) : (All.First(slice => slice.Named.Spelling == item.Spelling), null);
    }

    /// <summary>The slice the step <paramref name="instance"/> is of; null where it is of none.</summary>
    /// <param name="instance">A step's instance, or a slice's own.</param>
    public FlowSlice? Holding(string instance)
        => _items.ItemOf(instance) is { } item ? All.FirstOrDefault(slice => slice.Named.Item == item) : null;

    private static FlowSlice SliceOf(ItemView view)
    {
        var now = view.Steps.Where(step => FlowStatus.IsUnderWay(step.Record)).ToList();

        // A step that is done and still under way waits for an older issue: one the issue stopped, or the one that made an agent paused for it.
        var standing = view.Ended ? FlowSliceStanding.Over
            : now.Any(step => FlowStatus.IsRunning(step.Record)) ? FlowSliceStanding.AtWork
            : now.Any(step => step.Record.State is nameof(FlowInstanceState.Paused) or nameof(FlowInstanceState.Done)) ? FlowSliceStanding.Paused
            : view.State == nameof(FlowInstanceState.NotStarted) ? FlowSliceStanding.NotBegun
            : FlowSliceStanding.AtWork;

        return new FlowSlice(view.Named, standing, now, FlowWorkItems.OwnedOf(view.Named.Planned), view.Agents);
    }
}
