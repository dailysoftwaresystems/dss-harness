namespace DssHarness.Tests;

/// <summary>A clock whose time of day a test sets back or ahead, the time it has counted staying what it was: as a machine's clock that is set, by a person or a time server.</summary>
/// <param name="start">The time it starts at.</param>
internal sealed class SteppedWallClock(DateTimeOffset start) : ManualClock(start)
{
    private TimeSpan _stepped;

    /// <summary>Sets the time of day by <paramref name="by"/> from what it is; nothing it has counted turns.</summary>
    /// <param name="by">How far: back where it is negative.</param>
    public void StepWall(TimeSpan by) => _stepped += by;

    public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + _stepped;
}
