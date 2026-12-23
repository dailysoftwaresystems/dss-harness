namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// Names the engine hands a step to hold others to, each asked by one look (<see cref="Holds"/>): the names the run keeps of
/// what every round of it made are looked up where they stand, as they stood when the step was handed them, so what a step is
/// handed costs the names it asks about, never every name the run holds.
/// </summary>
public sealed class FlowNames
{
    private readonly Func<string, bool> _holds;
    private readonly Func<IEnumerable<string>> _all;

    /// <summary>Names kept elsewhere.</summary>
    /// <param name="holds">Whether a name is one of them: one look, on any thread.</param>
    /// <param name="all">Each of them, once, in their order.</param>
    internal FlowNames(Func<string, bool> holds, Func<IEnumerable<string>> all)
    {
        _holds = holds;
        _all = all;
    }

    /// <summary>No name.</summary>
    public static FlowNames None { get; } = Of([]);

    /// <summary>Each of them, once, in their order, gone over one by one: for what shows them, never for a check, which asks <see cref="Holds"/>.</summary>
    public IEnumerable<string> All => Work.Each(_all());

    /// <summary>The names <paramref name="names"/> lists.</summary>
    /// <param name="names">The names, in their order; one written twice is one.</param>
    public static FlowNames Of(IReadOnlyCollection<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);

        var held = names.ToHashSet(StringComparer.Ordinal);
        return new FlowNames(held.Contains, () => names.Distinct(StringComparer.Ordinal));
    }

    /// <summary>Whether <paramref name="name"/> is one of them.</summary>
    /// <param name="name">The name.</param>
    public bool Holds(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        Work.Step();
        return _holds(name);
    }

    /// <summary>These names and those <paramref name="more"/> lists: costs those alone.</summary>
    /// <param name="more">The further names.</param>
    public FlowNames And(IReadOnlyCollection<string> more)
    {
        ArgumentNullException.ThrowIfNull(more);

        var held = more.ToHashSet(StringComparer.Ordinal);
        return new FlowNames(name => _holds(name) || held.Contains(name), () => _all().Concat(more).Distinct(StringComparer.Ordinal));
    }

    /// <summary>These names but those <paramref name="left"/> lists: costs those alone.</summary>
    /// <param name="left">The names left out.</param>
    public FlowNames Without(IReadOnlyCollection<string> left)
    {
        ArgumentNullException.ThrowIfNull(left);

        var held = left.ToHashSet(StringComparer.Ordinal);
        return new FlowNames(name => !held.Contains(name) && _holds(name), () => _all().Where(name => !held.Contains(name)));
    }
}
