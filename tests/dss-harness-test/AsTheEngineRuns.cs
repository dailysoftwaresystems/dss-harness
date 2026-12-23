using DssHarness.Core.Execution;

namespace DssHarness.Tests;

/// <summary>
/// Tests of what a run's steps do, each run inside an engine's session of its own (<see cref="EngineSession"/>), as the engine
/// runs every step: where a tree is and whose it is are asked of git once, not by every service a step passes through. A
/// test of a session's beginning, or of what is asked outside one, begins its own.
/// </summary>
public abstract class AsTheEngineRuns : IDisposable
{
    // Begun as the test's class is made: xUnit runs the test in the context its constructor leaves.
    private readonly EngineSession _session = EngineSession.Begin();

    /// <inheritdoc/>
    public void Dispose()
    {
        _session.Dispose();
        GC.SuppressFinalize(this);
    }
}
