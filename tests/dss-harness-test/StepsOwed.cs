namespace DssHarness.Tests;

/// <summary>
/// The steps whose writes a double of a run's records refused, each owed until one of it is written: what such a double
/// answers <c>IFlowRecords.Owes</c> by, as a run's own records answer of what they could not write.
/// </summary>
internal sealed class StepsOwed
{
    private readonly Lock _section = new();
    private readonly HashSet<string> _steps = new(StringComparer.Ordinal);

    /// <summary>Whether a write of <paramref name="instance"/> was refused, and none of it made since.</summary>
    public bool Owes(string instance)
    {
        lock (_section)
        {
            return _steps.Contains(instance);
        }
    }

    /// <summary>A write of <paramref name="instance"/> is refused: it is owed, and what the refusal throws is handed back.</summary>
    /// <param name="instance">The step, by its instance id; null for a change of no step, which is owed nothing.</param>
    /// <param name="failure">What the refused write throws.</param>
    public Exception Refused(string? instance, Exception failure)
    {
        if (instance is not null)
        {
            lock (_section)
            {
                _ = _steps.Add(instance);
            }
        }

        return failure;
    }

    /// <summary>A write of <paramref name="instance"/> was made: nothing of it is owed.</summary>
    public void Written(string? instance)
    {
        if (instance is not null)
        {
            lock (_section)
            {
                _ = _steps.Remove(instance);
            }
        }
    }
}
