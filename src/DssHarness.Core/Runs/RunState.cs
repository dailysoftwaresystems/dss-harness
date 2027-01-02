using DssHarness.Core.Execution;
using DssHarness.Core.Results;

namespace DssHarness.Core.Runs;

/// <summary>How a run stands, as its records and its dispatcher's process say.</summary>
public enum RunStanding
{
    /// <summary>Its dispatcher stands, and its record holds no end - as far as this machine can tell, of one another machine runs.</summary>
    Running,

    /// <summary>It runs no more: its record holds its end, or neither a record nor an owner is left, and how it ended is untold (<see cref="RunState.EndUntold"/>).</summary>
    Ended,

    /// <summary>Its dispatcher has gone, and its record holds no end: killed, or stopped with its machine.</summary>
    Abandoned,
}

/// <summary>How a leg of a run stands.</summary>
public enum LegStanding
{
    /// <summary>Placed, and nothing of its work begun: its copy is being made, or a lock or its machine's room is waited for.</summary>
    Placed,

    /// <summary>It waits for its machine to take it.</summary>
    Admitting,

    /// <summary>Its work runs here.</summary>
    Running,

    /// <summary>Its work runs under a run of its host's own.</summary>
    OnAHost,

    /// <summary>It ended, and its line is kept.</summary>
    Ended,

    /// <summary>The run ended, or its dispatcher went, with no line of the leg.</summary>
    Unfinished,
}

/// <summary>The process that runs a run, as its owner file names it.</summary>
/// <param name="Named">How a line names it (<see cref="ProcessHolders.Name(IProcessIdentity, IRecordedProcess)"/>): never by its machine's name.</param>
/// <param name="ProcessId">Its id there.</param>
/// <param name="Here">Whether that is this machine, whose process table can say whether it stands.</param>
/// <param name="Stands">Whether it stands; taken to where another machine's, which this one cannot ask.</param>
public sealed record RunDispatcher(string Named, int ProcessId, bool Here, bool Stands);

/// <summary>What a run is doing, or what it came to, read from its records.</summary>
public sealed record RunState
{
    /// <summary>The run.</summary>
    public required string Run { get; init; }

    /// <summary>Its directory of records.</summary>
    public required string RunDirectory { get; init; }

    /// <summary>The command that runs it; <see langword="null"/> of a run an earlier release kept, which said none.</summary>
    public string? Command { get; init; }

    /// <summary>How it stands.</summary>
    public required RunStanding State { get; init; }

    /// <summary>Its dispatcher; <see langword="null"/> once it gave up the run's records.</summary>
    public RunDispatcher? Dispatcher { get; init; }

    /// <summary>How long it has run, or ran, by the monotonic clock - or why that is not told.</summary>
    public required PhaseSpan For { get; init; }

    /// <summary>The code it ended in; <see langword="null"/> where it has not, or its record holds no end.</summary>
    public int? ExitCode { get; init; }

    /// <summary>Why how it ended is not told, of a run that <see cref="RunStanding.Ended"/> with nothing left that tells it; <see langword="null"/> otherwise.</summary>
    public string? EndUntold { get; init; }

    /// <summary>The verdict its legs gave it, as the ledger names it; <see langword="null"/> where they gave none.</summary>
    public string? Verdict { get; init; }

    /// <summary>The line it ended on; <see langword="null"/> where it has not.</summary>
    public string? Summary { get; init; }

    /// <summary>Its legs, in the order it placed them, then each it turned away before.</summary>
    public required IReadOnlyList<LegState> Legs { get; init; }

    /// <summary>What of the run is not told, and why, each a sentence; none where all is.</summary>
    public IReadOnlyList<string> Untold { get; init; } = [];
}

/// <summary>What a leg of a run is doing, or what it came to.</summary>
public sealed record LegState
{
    /// <summary>The leg.</summary>
    public required string Leg { get; init; }

    /// <summary>How it stands.</summary>
    public required LegStanding State { get; init; }

    /// <summary>The host that runs it; <see langword="null"/> where this machine does.</summary>
    public string? Host { get; init; }

    /// <summary>The run its host runs it under; <see langword="null"/> where none was named.</summary>
    public string? HostRun { get; init; }

    /// <summary>The tree that run is in there.</summary>
    public string? HostTree { get; init; }

    /// <summary>What asks its machine for room, the stage it waits in and who stands ahead, each as its admission told it; none where nothing waits.</summary>
    public IReadOnlyList<(string Asking, AdmissionTold Told)> Waiting { get; init; } = [];

    /// <summary>How long it was held back by its machine, by what it waited on (<see cref="LegWaits"/>), a wait still going on apart (<see cref="Waiting"/>); none where it was not.</summary>
    public IReadOnlyList<LegWait> Waited { get; init; } = [];

    /// <summary>Its verdict, as the ledger names it; <see langword="null"/> until it ends.</summary>
    public string? Verdict { get; init; }

    /// <summary>Why it reached that verdict, as its line says it.</summary>
    public string? Detail { get; init; }

    /// <summary>How long it took, as its line says; <see langword="null"/> until it ends.</summary>
    public double? Seconds { get; init; }

    /// <summary>
    /// Its phases that are open, in the order they began; or, of one that runs no more, each of its own it began - what a part
    /// kept apart ran, a sweep's arm or a control, is in the run's record alone.
    /// </summary>
    public IReadOnlyList<PhaseState> Phases { get; init; } = [];

    /// <summary>Its tests: the sum of the phases that run them, the shards', a count untold where one's is; <see langword="null"/> where it ran none.</summary>
    public TestCounts? Tests { get; init; }

    /// <summary>What the host that ran it answered of its own run, where it was asked (<see cref="HostRunStates"/>).</summary>
    public HostRunAnswer? There { get; init; }

    /// <summary>What its host told of it as a stop left it there, kept as the run ended (<see cref="LeftOnHosts"/>), what could not be brought back said beside it; <see langword="null"/> of any other leg.</summary>
    public HostRunAnswer? Left { get; init; }

    /// <summary>The logs a stop's end brought back from its host, each of a phase it was in.</summary>
    public IReadOnlyList<string> Brought { get; init; } = [];

    /// <summary>What of the leg is not told, and why, each a sentence.</summary>
    public IReadOnlyList<string> Untold { get; init; } = [];
}
