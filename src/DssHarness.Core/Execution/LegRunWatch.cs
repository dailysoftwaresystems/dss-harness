namespace DssHarness.Core.Execution;

/// <summary>
/// One leg a run placed: its name, and whether it works in a copy - its own under <c>.legs</c>, or the one its host's
/// sync carries there - which reads the tree only to be made, or in its tree itself.
/// </summary>
/// <param name="Leg">The leg's name, as the configuration names it.</param>
/// <param name="InACopy">Whether the leg works in a copy of the tree.</param>
public sealed record LegPlace(string Leg, bool InACopy)
{
    /// <summary>The host another machine's process runs it on, as the configuration names it; <see langword="null"/> where this machine runs it.</summary>
    public string? Host { get; init; }
}

/// <summary>
/// What the caller of one leg run is told of its legs as the run goes, beside the ledger it ends with: every leg the run
/// placed and where each works, each copy once it is made, and each leg once it has ended. A step of an orchestrator run
/// lets its tree go by it: a leg in a copy reads the tree only until its copy is made, and one in the tree itself until
/// it ends.
/// </summary>
/// <remarks>Said from the run's own tasks, several legs at once: an implementation takes calls from any thread.</remarks>
public interface ILegRunWatch
{
    /// <summary>
    /// The run claimed its directory of records, before it placed any leg: where its records are kept as its legs work -
    /// each phase's log as it is written - from here on.
    /// </summary>
    /// <param name="run">The run.</param>
    /// <param name="runDirectory">Its directory of records.</param>
    void Began(RunId run, string runDirectory);

    /// <summary>
    /// The legs the run places, once, before any of them reads the tree: every one that will work, and where. A leg the
    /// run turns away before placing it - skipped, unavailable - is never placed, and is told of only as it ends.
    /// </summary>
    /// <param name="legs">Every leg placed, in the order the run placed them.</param>
    void Placed(IReadOnlyList<LegPlace> legs);

    /// <summary>
    /// The copy <paramref name="leg"/> works in is made: its sync has ended, before the leg's first phase. Never said of
    /// a leg whose copy was not made - its sync refused or failed - which is told of only as it ends.
    /// </summary>
    /// <param name="leg">The leg's name.</param>
    void CopyMade(string leg);

    /// <summary>
    /// The run <paramref name="host"/> runs <paramref name="leg"/> under, as its command there named it: said once each time
    /// the leg's work is begun there, the last the one that stands. Where that run keeps its records is on the host, in
    /// <paramref name="tree"/>; a watch that reads nothing there needs no say of it.
    /// </summary>
    /// <param name="leg">The leg's name.</param>
    /// <param name="host">The host.</param>
    /// <param name="run">The host's own run.</param>
    /// <param name="tree">The tree the leg works in there, as this machine names it.</param>
    void HostRunNamed(string leg, Hosts.HostId host, RunId run, string tree)
    {
    }

    /// <summary>
    /// A leg has ended, its line recorded - <paramref name="line"/>, as the ledger keeps it: whatever of the tree it was to
    /// read, it has read.
    /// </summary>
    /// <param name="line">The leg's line.</param>
    void Ended(LegEntry line);

    /// <summary>
    /// The first try <paramref name="leg"/>'s work made of a host lost under it was kept, in <paramref name="record"/>, where
    /// every later one is kept too (<see cref="LegLedger.Outage"/>): said once a leg, as it is kept, whether the leg ends with a
    /// line or not, so a record of the run kept as it goes names it as the run's end does (<see cref="LedgerReport.OutageRecords"/>).
    /// </summary>
    /// <param name="leg">The leg's name.</param>
    /// <param name="record">Its file of tries (<see cref="LegRecords.Outages"/>).</param>
    void OutagesKept(string leg, string record);

    /// <summary>
    /// <paramref name="asking"/> - <paramref name="leg"/>, or a unit of its work - reached a stage of its admission onto
    /// the machine its work runs on (<see cref="AdmissionTold"/>): each wait on a cause as it begins - with who stands
    /// ahead where the cause is the machine's queue (<see cref="QueueAhead"/>) - the start, and its admission's end. Said
    /// of a leg or unit that asks for a heavy-leg slot, on this machine or - as the note its host writes says it - on an
    /// ssh host; never of one that asks for none.
    /// </summary>
    /// <param name="leg">The leg's name.</param>
    /// <param name="asking">What asked: the leg's name, or <c>&lt;leg&gt;/&lt;unit&gt;</c> for a unit of its work.</param>
    /// <param name="told">What it reached, and - for the machine's queue - who stands ahead there.</param>
    void Admitting(string leg, string asking, AdmissionTold told);
}
