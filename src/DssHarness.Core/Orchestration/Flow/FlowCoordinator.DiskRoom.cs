namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The room on the disk for the worktrees of the run's agents (<see cref="Worktrees.IAgentTreeRoom"/>), asked before one is made: a paused
/// agent keeps its worktree, so a run may hold more of them than <c>maxOpenAgents</c>. Each start that makes one claims its room first, so those
/// admitted together never count the same free space. Where it does not fit, no step that makes one starts: each waits, in no seat, saying what is
/// needed and what is free, and all are asked again once one fits - as anything of the run turns, and every little while beside, for what frees it may be
/// nothing of the run's. Where nothing in the run is left to free it, the wait goes on while another run or build of the machine holds the room, saying which
/// (<see cref="LookOnceMoreAtTheDisk"/>); where none does, the step fails as any that can never start does (<see cref="FailStalled"/>), so the wait is told and a
/// session never stands still over what nothing frees. Nothing of it is kept in the run's records but the words of the wait: a session that takes the run up asks anew.
/// </summary>
public sealed partial class FlowCoordinator
{
    /// <summary>What the steps that wait for the room are held under (<see cref="FlowHolds{TStep}"/>).</summary>
    private static readonly object DiskHold = new();

    /// <summary>What the steps that make a worktree wait on, as it was read when the first came to wait, or when others came to hold the room since; null while one more fits, as far as was asked.</summary>
    private string? _diskShort;

    /// <summary>Who else held the room as <see cref="_diskShort"/> was read.</summary>
    private IReadOnlyList<string> _diskHolders = [];

    /// <summary>Whether others were told that this run frees nothing for now (<see cref="Worktrees.IAgentTreeRoom.Works"/>), till something of it runs again.</summary>
    private bool _freesNothing;

    /// <summary>The step whose room was found short first.</summary>
    private FlowInstance? _diskFound;

    /// <summary>Whether its record is to say what is waited for, once the walk after has the steps that make a worktree wait (<see cref="TellOfTheDisk"/>).</summary>
    private bool _diskUntold;

    /// <summary>
    /// Has the run's records and events say that the room is short, what of it is needed and free, and what frees it: written as the wait begins, for nothing else of the run may
    /// be written while it lasts. While a session's start is held (<see cref="_held"/>) it is not: it is once the session goes on, as what the seats say is (<see cref="TellTheSeats"/>).
    /// </summary>
    private void TellOfTheDisk()
    {
        if (_held is null && _diskUntold)
        {
            _diskUntold = false;

            if (_diskFound is { } found && found.State is FlowInstanceState.NotStarted && _diskShort is { } shortOf)
            {
                Record(FlowChangeKind.Step, found, detail: $"it makes no worktree yet, and waits for {shortOf}");
            }
        }
    }

    /// <summary>Whether <paramref name="step"/>, not started, makes a worktree as it starts: a create-agent step, or a reason step given an agent of its own, whose tree is not there yet.</summary>
    /// <param name="step">A step not started.</param>
    private bool MakesATree(FlowInstance step)
    {
        if (_runnerFacts.TreeRoom is not { } room
            || !(step.Step.Type == "create-agent" || (step.Step.Type == "reason" && WorkflowStepTypes.MakesAgent(step.Step) && WorksInOf(step) is null)))
        {
            return false;
        }

        var agent = step.Made ?? (ResumeChain.ResumesItself(step.Step) ? _visitThreads.AgentOf(step) : null);
        return agent is null || !room.Holds(agent);
    }

    /// <summary>Asks again whether one more worktree fits, where the last did not: once one does, every step that waits for the room is asked again.</summary>
    private void AskForTheDiskAgain()
    {
        if (_diskShort is not null)
        {
            _ = KeepOfTheDisk(_runnerFacts.TreeRoom!.Short(), inFull: false);
        }
    }

    /// <summary>
    /// Keeps what the room read now, <paramref name="shortOf"/>, has the steps wait on: nothing where one more worktree fits, and else its words, where others hold the room than
    /// did - what is free turns at every look, and is said anew with them alone - or <paramref name="inFull"/>. Whether that turned.
    /// </summary>
    private bool KeepOfTheDisk(Worktrees.TreeRoomShort? shortOf, bool inFull)
    {
        if (shortOf is not null && !inFull && shortOf.Holders.SequenceEqual(_diskHolders, StringComparer.Ordinal))
        {
            return false;
        }

        var words = shortOf is null ? null : FlowWaits.Disk(shortOf);
        _diskHolders = shortOf?.Holders ?? [];

        if (words == _diskShort)
        {
            return false;
        }

        _diskShort = words;
        _diskUntold = words is not null;
        _holds.Release(DiskHold);
        return true;
    }

    /// <summary>What a run with nothing at work left is to do over the steps that wait for the room.</summary>
    private enum DiskLook
    {
        /// <summary>Go on as though none did: nothing of this machine frees it, or no step waits for it, and one that does fails with what was read now.</summary>
        NothingFreesIt,

        /// <summary>Go round again: what they wait on turned.</summary>
        Again,

        /// <summary>Wait: another run or build of the machine holds the room.</summary>
        Wait,
    }

    /// <summary>
    /// Reads the room once more, with nothing of the run at work that could free it. Others are told so first: a run that waits for this one, as this one may for that, is to
    /// see that it frees nothing, or both would wait for ever.
    /// </summary>
    private DiskLook LookOnceMoreAtTheDisk()
    {
        if (_diskShort is null || _hardStop || _pausing || EndsHere || _openQuestions.Count > 0 || !_holds.IsWaitedFor(DiskHold))
        {
            return DiskLook.NothingFreesIt;
        }

        var room = _runnerFacts.TreeRoom!;
        room.Works(atWork: false);
        _freesNothing = true;

        var shortOf = room.Short();
        var others = shortOf is { Holders.Count: > 0 };
        var turned = KeepOfTheDisk(shortOf, inFull: !others);

        return shortOf is null || (others && turned) ? DiskLook.Again : others ? DiskLook.Wait : DiskLook.NothingFreesIt;
    }

    /// <summary>Tells others, where they were told that this run frees nothing, that something of it is at work again.</summary>
    private void FreesAgain()
    {
        if (_freesNothing)
        {
            _freesNothing = false;
            _runnerFacts.TreeRoom?.Works(atWork: true);
        }
    }

    /// <summary>Whether something of the run at work may free room on the disk: false where all that runs waits for some itself (<see cref="FlowStepRun.OthersFreeTheDisk"/>). Read by those steps off the loop.</summary>
    private bool _somethingFreesTheDisk = true;

    /// <summary>
    /// Tells the run's own steps that wait for the room of a copy, and others of the machine, whether anything of the run at work may free some: a step or an advisor that waits for room itself
    /// frees none, or it and another - of this run or another's - would wait for each other for ever.
    /// </summary>
    private void TellWhatFreesTheDisk()
    {
        var frees = _advising.Any(static asking => !asking.WaitsForTheDisk) || OwedAWake().Any() || _kept.Running.Any(static step => step.Hold?.On is not [{ } wait] || !FlowWaits.IsOfTheDisk(wait));

        Volatile.Write(ref _somethingFreesTheDisk, frees);

        if (frees)
        {
            FreesAgain();
        }
        else if (!_freesNothing)
        {
            _freesNothing = true;
            _runnerFacts.TreeRoom?.Works(atWork: false);
        }
    }

    /// <summary>
    /// Whether the room for the worktree <paramref name="step"/> makes is short as it is to start, claimed for it where it is not. The first found short has every step that
    /// makes one wait; it leaves the seat it was given, which another may take meanwhile.
    /// </summary>
    /// <param name="step">A step admission starts.</param>
    private bool IsShortOfDisk(FlowInstance step)
    {
        if (!MakesATree(step))
        {
            return false;
        }

        if (_diskShort is null)
        {
            if (_runnerFacts.TreeRoom!.Take(step.Id) is not { } shortOf)
            {
                return false;
            }

            _diskFound = step;
            _ = KeepOfTheDisk(shortOf, inFull: true);

            foreach (var ready in Work.Each(_holds.Ready.Where(MakesATree).ToList()))
            {
                _holds.Track(ready, kept: true);
            }
        }

        if (step.HasASeat)
        {
            step.HasASeat = false;
            KeepInRoom(step);
        }

        _holds.Track(step, kept: true);
        return true;
    }
}
