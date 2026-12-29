using DssHarness.Core.Repository;
using DssHarness.Core.Output;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The room on the disk a copy takes that a step makes while it runs: claimed as an agent's worktree's is (<see cref="AgentTreeRooms"/>), and waited for where it is short, the
/// step's record saying on what, as it says what its machine holds its legs back for.
/// </summary>
public sealed class StepCopyRoom
{
    private readonly AgentTreeRooms _rooms;
    private readonly FlowStepRun _run;
    private readonly string _ofRun;
    private readonly HarnessContext _context;
    private readonly string _command;
    private readonly IHarnessOutput _output;
    private readonly TimeProvider _clock;

    /// <summary>The room asked for last, and for which copy: what a copy takes is read once, however often its room is asked for.</summary>
    private (string Place, string Commit, AgentTreeRooms.CopyRoom Room)? _asked;

    private StepCopyRoom(AgentTreeRooms rooms, FlowStepRun run, string ofRun, HarnessContext context, string command, IHarnessOutput output, TimeProvider clock)
        => (_rooms, _run, _ofRun, _context, _command, _output, _clock) = (rooms, run, ofRun, context, command, output, clock);

    /// <summary>The room of the copies of <paramref name="run"/>, a step at work; null where <paramref name="rooms"/> is, and none is asked for.</summary>
    /// <param name="rooms">The machine's record of who claims what room.</param>
    /// <param name="run">The step.</param>
    /// <param name="place">Its run.</param>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="command">What makes the copy, as a line names who claims the room.</param>
    /// <param name="output">Says why the room is not checked.</param>
    /// <param name="clock">What the looks are spaced by; the system's where null.</param>
    internal static StepCopyRoom? Of(AgentTreeRooms? rooms, FlowStepRun run, FlowRunPlace place, HarnessContext context, string command, IHarnessOutput output, TimeProvider? clock)
        => rooms is null ? null : new(rooms, run, place.Run, context, command, output, clock ?? TimeProvider.System);

    /// <summary>Claims the room a copy of <paramref name="commit"/> at <paramref name="place"/> takes, or says what it is short of.</summary>
    internal async Task<(TreeRoomShort? Short, IDisposable Claim)> ClaimAsync(string place, string commit, string what, CancellationToken cancellationToken)
    {
        if (_asked is not { } asked || asked.Place != place || asked.Commit != commit)
        {
            asked = (place, commit, await _rooms.OfACopyAsync(_context, _ofRun, _command, place, commit, what, said => _output.Warn(_command, said), cancellationToken).ConfigureAwait(false));
            _asked = asked;
        }

        return asked.Room.Take();
    }

    /// <summary>The wait for it, told as the step's own, which goes on while anything else of the run or another on the machine may free the room.</summary>
    internal RoomWait Waits() => new(_clock, wait => _run.Events.Held(wait is null ? [] : [wait], []), _run.OthersFreeTheDisk ?? (static () => true));
}
