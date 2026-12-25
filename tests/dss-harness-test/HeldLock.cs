using DssHarness.Core.Execution;

namespace DssHarness.Tests;

/// <summary>
/// A lock a test holds as another run would, given up as the test leaves the block that took it. The tool's own handle
/// is no disposal (<see cref="RunLockHandle"/>): its work gives it up by the one way out, which keeps what that work came to.
/// </summary>
/// <param name="handle">The lock, taken.</param>
public sealed class HeldLock(RunLockHandle handle) : IAsyncDisposable
{
    /// <summary>The lock, as the tool holds one.</summary>
    public RunLockHandle Handle { get; } = handle ?? throw new ArgumentNullException(nameof(handle));

    /// <summary>The entry taken.</summary>
    public LockEntry Entry => Handle.Entry;

    /// <summary>The lock <paramref name="attempt"/> took; the test ends where a run holds it.</summary>
    /// <param name="attempt">What asking for it came to.</param>
    /// <exception cref="InvalidOperationException">It was not taken, named with who holds it.</exception>
    public static HeldLock Of(LockAttempt attempt)
    {
        ArgumentNullException.ThrowIfNull(attempt);

        return new HeldLock(attempt.Handle ?? throw new InvalidOperationException($"the test could not hold it: {attempt.HeldBy}"));
    }

    /// <summary>Gives the lock up; given up already, nothing.</summary>
    /// <exception cref="Core.Results.HarnessException">A claim was left by the change that gave it up.</exception>
    public void Release() => RunLockHandle.ReleaseTogether([Handle]);

    /// <inheritdoc/>
    public ValueTask DisposeAsync()
    {
        Release();
        return ValueTask.CompletedTask;
    }
}
