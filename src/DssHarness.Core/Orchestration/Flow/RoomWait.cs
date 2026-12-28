using DssHarness.Core.Execution;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The one wait for the room on the disk a copy of the run's takes, once the work that needs it has begun: a red test's, a sweep's, an advisor's. A worktree a step makes as it
/// starts is waited for by the engine instead, before the step begins (<see cref="FlowCoordinator"/>), by the same rule: it waits while anything may free the room, saying why.
/// </summary>
/// <param name="clock">What the looks are spaced by.</param>
/// <param name="says">Told what is waited for as the wait begins and as others come to hold the room, who holds it named last; and null as the wait is over.</param>
/// <param name="othersAtWork">Whether anything else of the run is at work, so may free it; null for a wait something else ends, which goes on whatever holds the room.</param>
internal sealed class RoomWait(TimeProvider clock, Action<string?> says, Func<bool>? othersAtWork) : IDisposable
{
    private IReadOnlyList<string>? _holders;

    /// <summary>
    /// Waits before the room is asked for again: every <see cref="RoomFloorWatch.Every"/>, for what frees a disk tells no one.
    /// </summary>
    /// <param name="lacks">What it is short of now.</param>
    /// <param name="cancellationToken">Ends the wait.</param>
    /// <returns>Whether to ask again: false, nothing waited, where nothing of this run or of another on the machine is there to free it.</returns>
    public async Task<bool> AgainAsync(TreeRoomShort lacks, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lacks);

        if (lacks.Holders.Count == 0 && othersAtWork?.Invoke() == false)
        {
            return false;
        }

        // What is free turns at every look: it is said anew with who holds the rest alone.
        if (_holders is null || !_holders.SequenceEqual(lacks.Holders, StringComparer.Ordinal))
        {
            _holders = lacks.Holders;
            says(FlowWaits.Disk(lacks));
        }

        await Task.Delay(RoomFloorWatch.Every, clock, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Says that the wait is over, where one was.</summary>
    public void Dispose()
    {
        if (_holders is not null)
        {
            _holders = null;
            says(null);
        }
    }
}
