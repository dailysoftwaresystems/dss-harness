using DssHarness.Core.Build;
using DssHarness.Core.Execution;
using DssHarness.Core.Hosts;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Sync;

namespace DssHarness.Core.Legs;

/// <summary>
/// The copies of a tree its legs work in, kept in the tree's own slot for them
/// (<see cref="HarnessLayout.LegsDirectoryName"/>): each named by the key of the variant the leg working in it builds.
/// </summary>
/// <remarks>
/// <para>
/// One copy per tree and variant, so the same variant excludes itself, as it does in the tree, and nothing else: a leg
/// working in one holds it shared with its variant, the sync that replaces it whole, and no lock of the leg's reaches the
/// tree - a fold, a rebase, a refresh, a commit or an edit meet nothing of the leg's, and the leg ends on the tree its run
/// read. Its build directory is the variant's own within it, kept warm between runs; a runner's steps write into the copy,
/// and what they keep under <c>outputs</c> with <c>persist</c> is kept there, on this machine, named on the leg's line.
/// </para>
/// <para>
/// A copy needs no claim file: one run lock key covers one copy, where a family of mutation workers shares one key among
/// several. Whatever removes the copies with their tree asks the lock (<see cref="Claims"/>), which says a run holds one
/// as the claims on workers say a sweep holds one of them.
/// </para>
/// </remarks>
public static class LegCopies
{
    /// <summary>Where the copy <paramref name="variant"/> builds in is kept: in the tree's own slot for them, named by the variant's key.</summary>
    /// <param name="tree">The tree the copy is of.</param>
    /// <param name="variant">The variant the leg working in the copy builds.</param>
    public static string PathOf(string tree, VariantKey variant)
    {
        ArgumentNullException.ThrowIfNull(variant);
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);

        return HarnessLayout.InSlot(tree, HarnessLayout.LegsDirectoryName, variant.CopyKey);
    }

    /// <summary>Whether <paramref name="name"/> is spelt as a copy's is in the slot: a variant's key, and nothing else.</summary>
    /// <param name="name">A directory's name in the slot.</param>
    public static bool IsKey(string name) => VariantKey.IsCopyKey(name);

    /// <summary>What a line calls one copy of the family, in the singular (<see cref="Worktrees.KeptCopyLine.Called"/>).</summary>
    public const string Member = "leg copy";

    /// <summary>How a line says a run still running holds a copy of the family (<see cref="ICopyClaims.SaidHeld"/>).</summary>
    /// <param name="holder">The run, as <see cref="CopyHolder.Said"/> names it.</param>
    public static string SaidHeld(string holder) => $"a run still running holds it: {holder}";

    /// <summary>
    /// The copy taken whole: what whatever would remove a copy of the family asks the run lock first, so a run holding it
    /// any way - building in it, or replacing it - is named; and what a sweep in a copy of its own on another machine holds
    /// for as long as it runs (<see cref="Mutations.MutationWorkers.SweepLock(Runs.PlacedLeg, RunId, string)"/>); and what
    /// every sync of a host's copy holds while it writes it - a run's, and the sync command's - so neither writes a copy a
    /// run works in or another sync writes. The run it names is the asking's own, new,
    /// and the command the one asking - clean, or a deletion of the tree, whose command asks it as the removal it is
    /// (<see cref="RunLock.RemovalCommand"/>), so a run holding anything kept inside the copy is named too - and asking
    /// writes no entry.
    /// </summary>
    /// <param name="copy">The copy.</param>
    /// <param name="command">The command asking.</param>
    /// <param name="host">The machine the copy is on, as this one names it; this machine where left out.</param>
    public static LockRequest Whole(string copy, string command, HostId? host = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(copy);
        ArgumentException.ThrowIfNullOrWhiteSpace(command);

        return new LockRequest
        {
            Host = (host ?? HostId.Local).ToString(),
            Tree = copy,
            Scope = LockScope.TreeExclusive,
            RunId = RunId.New(),
            Command = command,
        };
    }

    /// <summary>
    /// Which run holds a copy of the family, as whatever would remove it asks first: the run lock's answer for the copy
    /// taken whole (<see cref="Whole"/>), so a run building in one, or replacing it, keeps it.
    /// </summary>
    /// <param name="runLock">Reads the run lock of the repository the tree belongs to.</param>
    /// <param name="layout">The repository, whose main checkout holds the lock file.</param>
    /// <param name="command">The command asking, which the lock is asked under (<see cref="Whole"/>).</param>
    /// <param name="within">
    /// The run that asks, where it holds the tree the copies are kept in as the removal of it all: its own hold keeps none of
    /// them (<see cref="LockRequest.Within"/>).
    /// </param>
    public static ILockedCopyClaims Claims(RunLock runLock, HarnessLayout layout, string command, RunId? within = null)
    {
        ArgumentNullException.ThrowIfNull(runLock);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentException.ThrowIfNullOrWhiteSpace(command);

        return new LegCopyClaims(runLock, layout, command, within);
    }

    /// <summary>
    /// Why each of <paramref name="copies"/>, copies of the family in a tree of <paramref name="layout"/>'s repository on this
    /// machine, may not be removed (<see cref="WorkerLeft.Keeping"/>), or <see langword="null"/> where it may - the one asking of
    /// them, a clean's and a worktree's deletion's alike. The run that holds it, as the repository's lock says it (<see cref="Whole"/>),
    /// then the copy's own, as a command another machine sent here runs in the copy it was sent, which is a repository of its
    /// own whose lock is its own: a sweep a host runs for another machine in a copy of its own
    /// (<see cref="LegWorkload.CopyOnHosts"/>) holds it there, and nowhere else. Or that the copy's own lock does not say, or
    /// that its files could not be counted, each the copy's own fact, which leaves that copy alone. Every lock of them all is asked
    /// in one question (<see cref="RunLock.AskEachInside"/>), each file read once however many copies there are, in the lock's one
    /// order, never one asked inside another's window; and <paramref name="each"/> is told of each under them all, once every one
    /// is weighed, so what ends the weighing of one leaves nothing done for another, and no run can
    /// take one that may be removed while it is done with. The
    /// repository's own lock file, where it cannot be read, is every run's and is raised as it came, before anything is done for
    /// any copy: never said as one copy's. No lock is written.
    /// </summary>
    /// <param name="runLock">Reads the run locks.</param>
    /// <param name="layout">The repository, whose main checkout holds its lock file.</param>
    /// <param name="copies">The copies, as a listing found them.</param>
    /// <param name="command">The command asking.</param>
    /// <param name="each">Handed each copy in turn: where it stands in <paramref name="copies"/>, and why it may not be removed, null where it may; what it raises is raised as it came.</param>
    /// <param name="within">The run that asks, where it holds the tree the copies are kept in (<see cref="Claims"/>).</param>
    /// <returns>Why each may not be removed, in the order given.</returns>
    /// <exception cref="HarnessException">The repository's lock file could not be read, or does not read as this build's.</exception>
    public static IReadOnlyList<WorkerLeft?> Asked(
        RunLock runLock,
        HarnessLayout layout,
        IReadOnlyList<HostCopyFound> copies,
        string command,
        Action<int, WorkerLeft?>? each = null,
        RunId? within = null)
    {
        ArgumentNullException.ThrowIfNull(runLock);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(copies);

        if (copies.Count == 0)
        {
            return [];
        }

        var left = new WorkerLeft?[copies.Count];

        // The run lock is what holds a leg copy, and its entry says what a claim would; each copy's own lock is asked with it.
        runLock.AskEachInside(
            [
                .. copies.Select(copy => new LockAsked(layout, Whole(copy.Path, command) with { Within = within })),
                .. copies.Select(copy => InIt(copy.Path, within)),
            ],
            held =>
            {
                // The repository's lock first, for them all, so where it cannot be read nothing is done for any.
                IReadOnlyList<string?> holders = [.. held.Take(copies.Count).Select(answer => answer.SaidOrRaised())];

                for (var at = 0; at < copies.Count; at++)
                {
                    var own = held[copies.Count + at];

                    left[at] = holders[at] is { } holder
                        ? new WorkerLeft(copies[at].Path, holder, WorkerLeftAs.Held) { Copy = KeptCopy.Leg }
                        : WorkerLeft.Keeping(copies[at], () => own.SaidOrRaised() is { } said ? new CopyHolder(said, Claim: null) : null) is { } keeping
                            ? keeping with { Copy = KeptCopy.Leg }
                            : null;
                }

                // Only once every copy is weighed, so a place one's own lock cannot see past ends the asking with nothing done for any.
                for (var at = 0; at < copies.Count; at++)
                {
                    each?.Invoke(at, left[at]);
                }
            });

        return left;
    }

    /// <summary>
    /// Which run holds <paramref name="copy"/> in the copy's own lock (<see cref="InIt"/>), asked alone; where several copies are
    /// asked together - a tree's copy and each leg copy kept in it - they are asked in one question (<see cref="RunLock.AskEach"/>).
    /// </summary>
    /// <param name="runLock">Reads the run locks.</param>
    /// <param name="copy">The copy, on this machine.</param>
    /// <param name="whileFree">Done where none holds it, before any run can take it (<see cref="RunLock.HeldBy"/>).</param>
    /// <param name="within">The removal asking within its own hold of the copy's place (<see cref="InIt"/>); null where none does.</param>
    /// <returns>The run, as <see cref="SaidHeld"/> takes it; <see langword="null"/> where none holds it.</returns>
    /// <exception cref="HarnessException">As <see cref="RunLock.HeldBy"/> says.</exception>
    public static string? HeldInIt(RunLock runLock, string copy, Action? whileFree = null, RunId? within = null)
    {
        ArgumentNullException.ThrowIfNull(runLock);
        ArgumentException.ThrowIfNullOrWhiteSpace(copy);

        var asked = InIt(copy, within);

        return runLock.HeldBy(asked.Lock, asked.Request, whileFree);
    }

    /// <summary>
    /// What is asked of <paramref name="copy"/>'s own lock - the copy taken whole as the removal it is, within
    /// <paramref name="within"/> - and of which lock: one that runs in the copy as in a repository of its own, as whatever another
    /// machine sent to the copy does, holds it there and nowhere else, and every tree that lock names is the copy, or in it. The
    /// one owner of the question, asked of a copy of a leg kept in a tree (<see cref="Asked"/>), and by a host of a tree's copy it
    /// keeps and of each leg copy in that one, before any of it goes (<see cref="ISyncTransport.RemoveWorkersAsync"/>) and again
    /// as the copy itself does (<see cref="ISyncTransport.RemoveCopyAsync"/>), which moves it out of a run's way under these
    /// locks - each with the others in one question (<see cref="RunLock.AskEach"/>); and for whoever names the holder after
    /// (<see cref="WorkerLeft.Asked"/>).
    /// </summary>
    /// <param name="copy">The copy, on this machine.</param>
    /// <param name="within">
    /// The removal asking within its own hold of the copy's place, or of a tree the copy lies in, which keeps nothing from it
    /// (<see cref="LockRequest.Within"/>): a worktree's deletion holds those places in the record of the places of hosts'
    /// copies (<see cref="RunLock.PlaceAsked"/>), which a question of the copy's own lock reads for the removals standing
    /// there as a run's take of it does (<see cref="RunLock.AskEach"/>); null where none does.
    /// </param>
    public static LockAsked InIt(string copy, RunId? within = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(copy);

        return new(new HarnessLayout(copy, copy), Whole(copy, RunLock.RemovalCommand) with { Within = within });
    }

    /// <summary>How a copy of the family's name reads, as its removal says one it left aside.</summary>
    private sealed class LegCopyClaims(RunLock runLock, HarnessLayout layout, string command, RunId? within) : ILockedCopyClaims
    {
        public bool Names(string name) => IsKey(name);

        public KeptCopy Copy => KeptCopy.Leg;

        public string SaidHeld(string holder) => LegCopies.SaidHeld(holder);

        public WorkerLeft? Keeping(HostCopyFound copy) => KeepingEach([copy], whileFree: null)[0];

        public IReadOnlyList<WorkerLeft?> KeepingEach(IReadOnlyList<HostCopyFound> copies, Action<int>? whileFree)
            => LegCopies.Asked(
                runLock,
                layout,
                copies,
                command,
                (at, keeping) =>
                {
                    if (keeping is null)
                    {
                        whileFree?.Invoke(at);
                    }
                },
                within);

        public void Forget(string copy)
        {
            // The lock entries of a run that has ended are reclaimed by the lock itself; a removal writes none.
        }
    }
}
