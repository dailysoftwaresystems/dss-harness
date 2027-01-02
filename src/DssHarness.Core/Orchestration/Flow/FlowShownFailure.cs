using System.Text.Json.Serialization;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>One failure a test step's tests showed on a leg, as the step's record keeps it once its tests ran again (<see cref="FlowStepRecord.ShownBefore"/>).</summary>
/// <param name="Leg">The leg.</param>
/// <param name="Title">What it is called.</param>
/// <param name="Where">Where it is: a build's file, a test's name, or the leg.</param>
/// <param name="Unit">The unit that holds the test; null for none.</param>
public sealed record FlowShownFailure(string Leg, string Title, string Where, string? Unit)
{
    /// <summary>The older problem a red test is of, where its step reported one (<see cref="OlderReds"/>); null for none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FlowRedCause? Cause { get; init; }

    /// <summary>Whether it says its leg, its title and its place.</summary>
    [JsonIgnore]
    public bool IsWhole => !string.IsNullOrWhiteSpace(Leg) && !string.IsNullOrWhiteSpace(Title) && !string.IsNullOrWhiteSpace(Where);
}

/// <summary>What an older problem that several red tests are of is known by (<see cref="FlowPreExistingReport.Key"/>).</summary>
/// <param name="Title">Its title.</param>
/// <param name="Where">Its place.</param>
public sealed record FlowRedCause(string Title, string Where);
