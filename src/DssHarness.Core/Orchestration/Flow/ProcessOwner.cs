using System.Globalization;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The live owner of one thing a process holds open - a run's engine, a side-task's chat - recorded in one owner file:
/// who holds it, whether that process still does, the claim that refuses a live one and reclaims a dead one, and the
/// release that removes only this process's own. The one rule of a live owner, parameterised by the file and the words
/// the thing is named by; the owner is read strictly (<see cref="OrchestrationStore.ReadOwner(string, string)"/>), so a
/// file that cannot be read, holds null or does not hold together is refused, never read as no owner. The caller holds
/// whatever keeps a second claim of the same thing out while one is made.
/// </summary>
/// <param name="store">Reads and writes the owner file, strictly.</param>
/// <param name="identity">This process, and how another's liveness is told.</param>
/// <param name="clock">When the owner took the thing.</param>
public sealed class ProcessOwner(OrchestrationStore store, IProcessIdentity identity, TimeProvider? clock = null)
{
    private readonly OrchestrationStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly IProcessIdentity _identity = identity ?? throw new ArgumentNullException(nameof(identity));
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <summary>The owner <paramref name="ownerFile"/> records, where one is live; null where none is recorded or the recorded one has gone.</summary>
    /// <param name="ownerFile">The owner file.</param>
    /// <param name="what">What the file is, as a refusal names it.</param>
    public RunOwner? Live(string ownerFile, string what)
        => _store.ReadOwner(ownerFile, what) is { } held && Stands(held) ? held : null;

    /// <summary>
    /// <see cref="Live"/> for what its caller does from the answer - asks the engine something, or refuses as none is live: read
    /// once no other program holds the file (<see cref="OrchestrationStore.ReadOwnerToChange(string, string)"/>).
    /// </summary>
    /// <param name="ownerFile">The owner file.</param>
    /// <param name="what">What the file is, as a refusal names it.</param>
    public RunOwner? LiveToChange(string ownerFile, string what)
        => _store.ReadOwnerToChange(ownerFile, what) is { } held && Stands(held) ? held : null;

    /// <summary>Whether the process <paramref name="held"/> names still holds what it owns.</summary>
    /// <param name="held">The owner recorded.</param>
    public bool Stands(RunOwner held)
    {
        ArgumentNullException.ThrowIfNull(held);
        return _identity.Stands(held);
    }

    /// <summary>Whether the process <paramref name="held"/> names runs on this machine.</summary>
    /// <param name="held">The owner recorded.</param>
    public bool IsHere(RunOwner held)
    {
        ArgumentNullException.ThrowIfNull(held);
        return _identity.IsHere(held);
    }

    /// <summary>
    /// The owner a claim of <paramref name="thing"/> looks at before it takes anything (<see cref="Claim"/>), and a start
    /// before it makes anything: refused (13) where a live owner holds it, in the words <paramref name="refusal"/> gives from
    /// the owner's name; an owner that does not read refused while it stays so (<see cref="NotClaimed"/>). The one look of
    /// both, so a start never makes what its claim would refuse.
    /// </summary>
    /// <param name="ownerFile">The owner file.</param>
    /// <param name="what">What the file is, as a refusal names it.</param>
    /// <param name="thing">What is owned, as a line names it.</param>
    /// <param name="refusal">The refusal of a claim a live owner holds, from that owner's name, whole.</param>
    /// <returns>The owner recorded, which has ended; null where none is.</returns>
    /// <exception cref="HarnessException">A live owner holds it, or the owner does not read as one, in its own code.</exception>
    /// <exception cref="UntoldPathException">A place the walk to the owner could not see past, raised as it came.</exception>
    public RunOwner? Looked(string ownerFile, string what, string thing, Func<string, string> refusal)
    {
        ArgumentNullException.ThrowIfNull(thing);
        ArgumentNullException.ThrowIfNull(refusal);

        RunOwner? held;

        try
        {
            held = _store.ReadOwnerToChange(ownerFile, what);
        }
        catch (HarnessException unread) when (KnownCauses.Unplaced(unread))
        {
            throw KnownCauses.UnplacedInOtherWords(unread, why => $"{thing} was not claimed: {NotClaimed(ownerFile, thing, why)}");
        }

        return held is not null && Stands(held) ? throw new HarnessException(HarnessExit.Refused, refusal(Named(held))) : held;
    }

    /// <summary>The process <paramref name="held"/> names, as a line names it: its id, and that it runs on another machine where it does - never that machine's name.</summary>
    /// <param name="held">The owner recorded.</param>
    public string Named(RunOwner held)
    {
        ArgumentNullException.ThrowIfNull(held);
        return $"process {held.ProcessId.ToString(CultureInfo.InvariantCulture)}{_identity.Elsewhere(held)}";
    }

    /// <summary>
    /// Claims what <paramref name="ownerFile"/> records the owner of for this process: refused (13) where a live owner
    /// holds it, in the words <paramref name="refusal"/> gives from the owner's name; a dead one is reclaimed and said.
    /// An owner that does not read is never read as none: the claim is refused while it stays so, in words that say what
    /// holds there and what lets the thing be claimed again (<see cref="NotClaimed"/>), the record's own words after them.
    /// Once the owner is found gone, or none is recorded, and before this process takes it, <paramref name="taking"/>
    /// decides what the claim still waits on: a refusal it throws goes on as the claim's, the owner file left as it was.
    /// An owner that cannot be written refuses the claim as well, in words that say which file, why and what lets the thing be
    /// claimed again (<see cref="NotWritten"/>) - a place the walk could not see past raised as it came - never as a defect of
    /// this tool's.
    /// </summary>
    /// <param name="ownerFile">The owner file.</param>
    /// <param name="what">What the file is, as a refusal names it.</param>
    /// <param name="thing">What is owned, as a line names it: <c>run 'r1'</c>, <c>side-task 'fix-it'</c>.</param>
    /// <param name="refusal">The refusal of a claim a live owner holds, from that owner's name, whole.</param>
    /// <param name="taking">What is decided at the claim itself, once no live owner holds it, given the owner this process is to be written as (<see cref="Mine"/>); null where nothing is.</param>
    /// <param name="unwritten">The refusal of a claim whose owner could not be written, from the failure - a new thing's, whose name is what the file system may refuse; null, or null answered, for the one every other claim answers (<see cref="NotWritten"/>), in the failure's code.</param>
    /// <returns>What is said of a dead owner's record reclaimed; null where none was recorded.</returns>
    /// <exception cref="HarnessException">
    /// A live owner holds it (<see cref="HarnessExit.Refused"/>), the owner does not read as one or could not be written - in
    /// its own code, in words that say what holds there (<see cref="KnownCauses.UnplacedInOtherWords"/>), or as
    /// <paramref name="unwritten"/> refuses it - or <paramref name="taking"/> refuses it, no owner written.
    /// </exception>
    /// <exception cref="UntoldPathException">A place the walk to the owner could not see past as it was written, raised as it came: no owner was written.</exception>
    public string? Claim(string ownerFile, string what, string thing, Func<string, string> refusal, Action<RunOwner>? taking = null, Func<Exception, HarnessException?>? unwritten = null)
    {
        var held = Looked(ownerFile, what, thing, refusal);

        var mine = Mine();
        taking?.Invoke(mine);

        try
        {
            _store.WriteOwner(ownerFile, what, mine);
        }
        catch (Exception failed) when (KnownCauses.Unplaced(failed))
        {
            throw unwritten?.Invoke(failed) ?? NotWritten($"its owner '{ownerFile}'", thing, failed);
        }

        return held is null
            ? null
            : $"the owner recorded for {thing} ({Named(held)}) has gone; it was reclaimed";
    }

    /// <summary>
    /// Releases what <paramref name="ownerFile"/> records the owner of, where this process holds it: the owner removed, so
    /// the next claim takes it afresh. An owner that names another process - one that reclaimed it after this one was
    /// taken for gone - is left as it is.
    /// </summary>
    /// <param name="ownerFile">The owner file.</param>
    /// <param name="what">What the file is, as a refusal names it.</param>
    public void Release(string ownerFile, string what)
    {
        if (Holds(ownerFile, what))
        {
            _store.RemoveOwner(ownerFile);
        }
    }

    /// <summary>
    /// What holds where <paramref name="thing"/>'s owner does not read, and what to do: every claim of it, which reads its
    /// owner strictly, is refused while it stays so - its owner never read as none - and removing the record once the
    /// process that wrote it has ended lets it be claimed again; <paramref name="why"/>, the record's own words, after. The
    /// one wording of it, for a claim refused over such an owner and a release that leaves one behind alike.
    /// </summary>
    /// <param name="ownerFile">The owner file.</param>
    /// <param name="thing">What is owned, as a line names it.</param>
    /// <param name="why">Why the owner does not read.</param>
    public static string NotClaimed(string ownerFile, string thing, string why)
        => $"its owner '{ownerFile}' does not read, and every claim of {thing} is refused while it stays so - once the process that wrote it has ended, removing it lets {thing} be claimed again: {ReportText.Sentence(why)}";

    /// <summary>
    /// A claim of <paramref name="thing"/> refused over a record of it the claim could not write - its owner, or a run's state
    /// as it is marked and handed what is asked of it: which file, what it means for every claim of the thing, what lets it be
    /// claimed again, and the failure's own words, its code kept (<see cref="KnownCauses.UnplacedInOtherWords"/>). The one
    /// wording of it.
    /// </summary>
    /// <param name="record">The record that could not be written, as the line names it: <c>its owner '...'</c>.</param>
    /// <param name="thing">What is claimed, as a line names it.</param>
    /// <param name="failed">The write's failure, which no place made.</param>
    public static HarnessException NotWritten(string record, string thing, Exception failed)
        => KnownCauses.UnplacedInOtherWords(failed, why => $"{thing} was not claimed: {record} could not be written, and every claim of {thing} is refused while it cannot be - once it can be, {thing} can be claimed again: {why}");

    /// <summary>This process as an owner record names it, as of now: what a claim writes, and what a request handed to its session names (<see cref="FlowHanded.To"/>).</summary>
    public RunOwner Mine() => new(_identity.CurrentMachine, _identity.CurrentId, _clock.GetUtcNow(), _identity.Current, _identity.CurrentSystem);

    /// <summary>Whether this process is the owner <paramref name="ownerFile"/> records.</summary>
    /// <param name="ownerFile">The owner file.</param>
    /// <param name="what">What the file is, as a refusal names it.</param>
    public bool Holds(string ownerFile, string what)
        => _store.ReadOwnerToChange(ownerFile, what) is { } held && IsMine(held);

    /// <summary>
    /// Whether <paramref name="held"/> names this very process, as every record is read as this process's own
    /// (<see cref="ProcessHolders.IsThisProcess(IProcessIdentity, IRecordedProcess)"/>): an owner that ended, whose id this one
    /// now has, under another stamp, is never read as this one.
    /// </summary>
    /// <param name="held">An owner recorded, or the owner a request was handed to (<see cref="FlowHanded.To"/>).</param>
    public bool IsMine(RunOwner held) => _identity.IsThisProcess(held);

    /// <summary>
    /// Whether <paramref name="held"/> and <paramref name="named"/> name one start of one process - its machine, its id and
    /// its start's stamp - whenever each was written: the one test of whether the owner a record names is the one that holds.
    /// </summary>
    /// <param name="held">An owner recorded.</param>
    /// <param name="named">Another record of an owner.</param>
    public static bool Same(RunOwner held, RunOwner named)
    {
        ArgumentNullException.ThrowIfNull(held);
        ArgumentNullException.ThrowIfNull(named);
        return held.ProcessId == named.ProcessId && string.Equals(held.Machine, named.Machine, StringComparison.Ordinal) && string.Equals(held.Stamp, named.Stamp, StringComparison.Ordinal);
    }

    /// <summary>Removes an owner record whose process has gone, or was ended.</summary>
    /// <param name="ownerFile">The owner file.</param>
    /// <param name="what">What the file is, as a refusal names it.</param>
    public void RemoveGone(string ownerFile, string what)
    {
        if (_store.ReadOwnerToChange(ownerFile, what) is { } held && !Stands(held))
        {
            _store.RemoveOwner(ownerFile);
        }
    }
}
