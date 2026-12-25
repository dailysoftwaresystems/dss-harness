using DssHarness.Core.Execution;
using DssHarness.Core.Repository;

namespace DssHarness.Tests;

/// <summary>
/// Takes and claims as a command that begins as it asks: its <c>--force-lock</c>, where given, covers whatever stands then
/// (<see cref="LockForcing"/>).
/// </summary>
internal static class LockForceKit
{
    public static Task<LoneLockAttempt> TryAcquireAsync(this RunLock runLock, HarnessLayout layout, LockRequest request, LockForce force, CancellationToken cancellationToken = default)
        => runLock.TryAcquireAsync(layout, request, Now(force, runLock, layout), cancellationToken);

    public static Task<LockAttempts> TryAcquireEachAsync(this RunLock runLock, HarnessLayout layout, IReadOnlyList<LockRequest> requests, LockForce force, CancellationToken cancellationToken = default)
        => runLock.TryAcquireEachAsync(layout, requests, Now(force, runLock, layout), cancellationToken);

    public static LogClaim Claim(this DirectoryClaims claims, string directory, RunId runId, LockForce force)
        => claims.Claim(directory, runId, Now(force, () => claims.Stood(directory)));

    public static Task<LogClaim> ClaimAsync(this LogOwnership logs, string logDirectory, RunId runId, LockForce force, CancellationToken cancellationToken = default)
        => logs.ClaimAsync(logDirectory, runId, Now(force, () => logs.Stood(logDirectory)), cancellationToken);

    /// <summary>What <paramref name="force"/> takes of the locks of <paramref name="layout"/> as they stand now.</summary>
    public static LockForcing Now(LockForce force, RunLock runLock, HarnessLayout layout)
        => force == LockForce.Given ? LockForcing.Given(runLock.Stood(layout), []) : Unforced(force);

    /// <summary>What <paramref name="force"/> takes of the directories whose owners <paramref name="owners"/> reads now.</summary>
    public static LockForcing Now(LockForce force, Func<IEnumerable<(string File, LogOwner Owner)>> owners)
        => force == LockForce.Given ? LockForcing.Given([], owners()) : Unforced(force);

    private static LockForcing Unforced(LockForce force) => force == LockForce.Offered ? LockForcing.Offered : LockForcing.Unoffered;
}
