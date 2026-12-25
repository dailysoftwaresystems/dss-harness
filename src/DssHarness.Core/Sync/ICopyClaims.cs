using DssHarness.Core.Execution;

namespace DssHarness.Core.Sync;

/// <summary>
/// Which run is using a copy kept in a tree, as whatever would remove the copy asks first: a mutation worker's copy is
/// claimed by the sweep mutating it, and is not removed from under it. And what such a copy is named, which is all that
/// tells what an unfinished removal of one left aside; what a line calls one; and how a line says one is held. One for
/// each family of copies kept in a tree, so whatever removes a family's copies says them in the family's words.
/// </summary>
public interface ICopyClaims
{
    /// <summary>
    /// Whether <paramref name="name"/> is spelt as a copy of the family is: the name of a directory in the tree's slot
    /// for the family. What a removal left aside is told by this alone, whatever marker it still holds.
    /// </summary>
    /// <param name="name">A directory's name in the slot.</param>
    bool Names(string name);

    /// <summary>
    /// Which copy one of the family is (<see cref="WorkerLeft.Copy"/>), which every copy of it left carries and every line
    /// calls it by (<see cref="Worktrees.KeptCopyLine.Called"/>).
    /// </summary>
    KeptCopy Copy { get; }

    /// <summary>How a line says a run still running holds a copy of the family: <c>a sweep still running holds it: ...</c>.</summary>
    /// <param name="holder">The run, as <see cref="CopyHolder.Said"/> names it.</param>
    string SaidHeld(string holder);

    /// <summary>
    /// Why <paramref name="copy"/>, which a sync made, may not be removed, or <see langword="null"/> where it may, by the one
    /// rule of it (<see cref="WorkerLeft.Keeping"/>): the run that holds it and still runs, which the line of it then says
    /// (<see cref="SaidHeld"/>); that whether one does cannot be told of it - its own lock, the record beside it, or a sweep's
    /// claim, that does not read (13), or that the disk would not give (16): never read as no claim, nor as a hold, so
    /// whatever asked leaves that copy not removed in that code, failed or file-failed, never refused-locked, and goes on to
    /// the rest (<see cref="WorkerLeft.Untold"/>, <see cref="LocalSyncTransport.RemoveInSlotAsync"/>); or that its files could
    /// not be counted.
    /// </summary>
    /// <param name="copy">The copy, as a listing found it, where this machine keeps it.</param>
    /// <exception cref="Results.HarnessException">
    /// What every copy of the family is asked of - the repository's own lock - could not be read: no one copy's fact, so
    /// whatever asked ends on it, said once.
    /// </exception>
    WorkerLeft? Keeping(HostCopyFound copy);

    /// <summary>
    /// Forgets the claim recorded on <paramref name="copy"/>, once the copy is gone - unless a run still running holds
    /// it: one that claimed the copy while it was being removed, to make it again, keeps its claim.
    /// </summary>
    /// <param name="copy">The copy that was removed.</param>
    void Forget(string copy);
}

/// <summary>
/// The claims of a family whose copies a run takes under a lock, which asking holds off every run while what is done with a
/// free copy is done: a removal then moves each copy out of a run's way there, and removes it where no run is sent. A sweep
/// claims a worker in a file beside it, which holds nothing off, so a worker's claims are none of these.
/// </summary>
public interface ILockedCopyClaims : ICopyClaims
{
    /// <summary>
    /// Why each of <paramref name="copies"/> may not be removed, as <see cref="ICopyClaims.Keeping"/> says it of one, or
    /// <see langword="null"/> where it may - every one asked in one question, so what they are all asked of is read once
    /// however many there are.
    /// </summary>
    /// <param name="copies">The copies, as a listing found them, each where this machine keeps it.</param>
    /// <param name="whileFree">
    /// Done for each that may be removed, handed where it stands in <paramref name="copies"/>, before any run can take any of
    /// them; what it raises is raised as it came. Null where they are only asked about.
    /// </param>
    /// <returns>Why each may not, in the order given.</returns>
    /// <exception cref="Results.HarnessException">As <see cref="ICopyClaims.Keeping"/> says, before anything is done for any of them.</exception>
    IReadOnlyList<WorkerLeft?> KeepingEach(IReadOnlyList<HostCopyFound> copies, Action<int>? whileFree);
}

/// <summary>The run that holds a copy kept in a tree and still runs, as the family that keeps the copy answers for it.</summary>
/// <param name="Said">The run, as a line names it.</param>
/// <param name="Claim">
/// What the family's own claim on the copy records of the run - its machine, its process, its run and when it claimed the
/// copy - where such a claim names it; <see langword="null"/> where the run lock is what holds a copy of the family, whose
/// entry says the same of its holder.
/// </param>
public sealed record CopyHolder(string Said, LogOwner? Claim);
