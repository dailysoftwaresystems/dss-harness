namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The step instances a command's <c>--steps</c> names, held to those a run holds: the one reading of it, which the read of
/// a run's report and of its state share. Each is named by its whole spelling, as every answer of the run names it, and read
/// through the run's instances (<see cref="FlowInstanceTree.Find"/>): the run's steps read once and each spelling once, so it
/// is linear in both.
/// </summary>
/// <param name="Held">The id of each instance named that the run holds.</param>
/// <param name="Unknown">Each spelling the run holds no instance of, in order; an empty list where it holds every one.</param>
internal sealed record FlowStepsNamed(IReadOnlySet<string> Held, IReadOnlyList<string> Unknown)
{
    /// <summary>Reads what <paramref name="named"/> names of the run <paramref name="flow"/> is.</summary>
    /// <param name="flow">The run's state.</param>
    /// <param name="ids">The run's instances (<see cref="FlowInstanceTree.Of"/>).</param>
    /// <param name="named">Each spelling, as it was given.</param>
    public static FlowStepsNamed Of(FlowFile flow, FlowInstanceTree ids, IReadOnlyList<string> named)
    {
        ArgumentNullException.ThrowIfNull(flow);
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(named);

        var held = flow.Steps.Select(step => step.Instance).ToHashSet(StringComparer.Ordinal);
        var wanted = new HashSet<string>(StringComparer.Ordinal);
        var unknown = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var spelt in named)
        {
            if (ids.Find(spelt) is { } id && held.Contains(id))
            {
                _ = wanted.Add(id);
            }
            else
            {
                _ = unknown.Add(spelt);
            }
        }

        return new(wanted, [.. unknown]);
    }

    /// <summary>The usage error of a command that was given a spelling <paramref name="run"/> holds no instance of, each named.</summary>
    /// <param name="run">The run's name.</param>
    public string Refusal(string run)
        => $"--steps names {string.Join(", ", Unknown.Select(instance => $"'{instance}'"))}, which run '{run}' does not hold";
}
