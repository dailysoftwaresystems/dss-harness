using System.Runtime.ExceptionServices;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Runs;

/// <summary>
/// What removing a build directory came to, whole or part way: what went, what is left and where, and the end it met, if
/// any - so a caller says what went from what the removal did, and never asks the disk what it may have done.
/// </summary>
/// <param name="Bytes">What was removed: what the directory held, and what earlier removals of it had left aside - of each only once it was gone whole.</param>
/// <param name="Moved">Whether the directory was there, and was moved out of a build's way to be removed.</param>
/// <param name="HeldBy">The run holding it, as a refusal names one, where one did; nothing of the directory was moved then.</param>
public sealed record BuildDirectoryRemoved(long Bytes, bool Moved, string? HeldBy)
{
    /// <summary>
    /// Where what could not be removed whole lies, in the removal's own aside: the directory, where it was moved
    /// (<see cref="Moved"/>), and otherwise what an earlier removal of it had left; <see langword="null"/> where all that
    /// was moved there went.
    /// </summary>
    public string? Left { get; init; }

    /// <summary>
    /// The end the removal met part way, as it was raised; <see langword="null"/> where it met none. Whoever asked raises it
    /// (<see cref="ExceptionDispatchInfo.Throw()"/>) once it has read what went before it.
    /// </summary>
    public ExceptionDispatchInfo? Met { get; init; }

    /// <summary>Whether the directory itself went, whole: never where what earlier removals of it had left aside alone did.</summary>
    public bool DirectoryGone => Moved && Left is null;

    /// <summary>Whether anything was removed whole: the directory, or what earlier removals of it had left aside.</summary>
    public bool Removed => DirectoryGone || Bytes > 0;

    /// <summary>Whether anything went, or was moved aside to go: what must be said whatever ended the removal.</summary>
    public bool Changed => Moved || Left is not null || Bytes > 0;

    /// <summary>
    /// What a removal that did not end whole did, part by part: where what is left lies - of <paramref name="directory"/>,
    /// which the caller has named, or of what an earlier removal of it had left - and what went before. None where nothing
    /// changed. The one wording of it, for every caller.
    /// </summary>
    /// <param name="directory">The build directory.</param>
    /// <param name="again">What tries again to remove what is left, as its caller names it.</param>
    public IEnumerable<string> PartWay(string directory, string again)
    {
        if (Left is not null)
        {
            yield return (Moved ? string.Empty : $"what an earlier removal of '{directory}' had left aside could not be removed whole; ")
                + $"what is left of it is at '{Left}', which {again} tries again to remove";
        }

        if (Bytes > 0)
        {
            yield return $"what earlier removals of '{directory}' had left aside was removed: {DiskSpace.Size(Bytes)}";
        }
    }
}

/// <summary>
/// Removes a leg's build directory on this machine, the one way it is removed: renamed aside while no run holds the lock a
/// build of it takes - under the mutex a run needs to take one, so no build can start in between, and writing nothing on a
/// disk that may be full - into an aside of this process's own, named by its id and its stamp
/// (<see cref="RemovalAside.Of(string, int, string?, string?)"/>), and removed from there by this process alone. <c>clean --legs</c>
/// removes each leg's own this way, and a leg short of room another tree's idle one (<see cref="IdleBuilds"/>).
/// </summary>
/// <remarks>
/// Two processes may remove one build directory at once - a clean of it, and another tree's leg making room - and only one
/// of them finds it to move: each deletes only what it moved, so neither counts the room the other freed, nor fails on
/// entries the other took. What an earlier removal left aside - one that stopped part way, or a build's before this one,
/// named by no process - is finished by the next removal of the directory, taken first into that removal's own aside: a
/// rename, which only one removal can make, and never of one a process still running is removing - told by the id, the
/// stamp and the system its aside is named by, as every other holder is (<see cref="ProcessHolders"/>), so a process given
/// the id of a removal killed part way never keeps its aside unreclaimed, and a removal the other system - Windows or its
/// WSL, in a checkout both reach - is making is never taken for an ended one of this system's.
/// </remarks>
/// <param name="runLock">
/// Reads which run holds a build of the directory; its process names this removal's asides, and tells whether the process
/// that named another still runs, as it tells a lock's holders.
/// </param>
/// <param name="fileSystem">Moves and removes it.</param>
public sealed class BuildDirectoryRemoval(RunLock runLock, IFileSystem fileSystem)
{
    private readonly RunLock _runLock = runLock;
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IProcessIdentity _identity = runLock.Identity;

    /// <summary>
    /// Removes <paramref name="directory"/>, a build directory below <paramref name="root"/>, where no run holds what
    /// <paramref name="building"/> asks of <paramref name="layout"/>'s lock; said as held, and nothing of it moved, where one
    /// does. What earlier removals left aside is removed first, whether or not one does: nothing builds in an aside. An end
    /// it meets is answered beside what it had done by then (<see cref="BuildDirectoryRemoved.Met"/>), and never raised from
    /// here, where it would carry none of that: the directory, or what an earlier removal left aside, that could not be
    /// moved or removed, the lock file that could not be read, a place that could not be told.
    /// </summary>
    /// <param name="layout">The repository whose lock file holds the builds of the directory.</param>
    /// <param name="root">The tree the directory is in, which nothing of the removal is followed out of.</param>
    /// <param name="directory">The build directory.</param>
    /// <param name="building">The lock a build of it takes (<see cref="PlacedLeg.BuildLock(RunId, string)"/>).</param>
    public BuildDirectoryRemoved Remove(HarnessLayout layout, string root, string directory, LockRequest building)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(building);

        var own = AsideOf(directory);
        var removed = 0L;
        var moved = false;

        // Where what this removal has moved aside lies, until it is gone whole.
        string? left = null;
        string? holder = null;
        ExceptionDispatchInfo? met = null;

        try
        {
            // What a dry run lists: this process's own first - one of its removals of the directory that stopped part way -
            // then each an ended removal left, taken into this one's own and removed from there.
            foreach (var aside in LeftAside(directory))
            {
                if (IsOwn(aside, own) || TakenOver(root, aside, own))
                {
                    left = own;
                    removed += Delete(_fileSystem, root, own);
                    left = null;
                }
            }

            holder = _runLock.HeldBy(layout, building, () =>
            {
                if (_fileSystem.IsDirectoryOrUnlooked(directory))
                {
                    UnfollowedFiles.Move(_fileSystem, root, directory, own, replace: false);
                    moved = true;
                    left = own;
                }

                // What the harness saved of its builds goes with it, while no build of it can begin and save anew.
                Build.MSBuildWitness.Forget(_fileSystem, root, directory);
            });

            if (moved)
            {
                removed += Delete(_fileSystem, root, own);
                left = null;
            }
        }
        catch (Exception ex)
        {
            met = ExceptionDispatchInfo.Capture(ex);
        }

        return new BuildDirectoryRemoved(removed, moved, holder) { Left = left, Met = met };
    }

    /// <summary>
    /// The aside this process moves <paramref name="directory"/> to as it removes it, where what it could not finish is
    /// left: named by its id, the stamp that tells it from a later holder of that id and the system it runs on.
    /// </summary>
    /// <param name="directory">The build directory.</param>
    public string AsideOf(string directory) => RemovalAside.Of(directory, _identity.CurrentId, _identity.Current, _identity.CurrentSystem);

    /// <summary>
    /// What earlier removals of <paramref name="directory"/> left aside that a removal of it finishes - what a dry run of
    /// that removal lists, and the removal removes: this process's own first, where one of its removals stopped part way,
    /// then, in the order of their names, the aside named by no process and each named by a process that has ended - told
    /// by its id, its stamp and its system, as the run lock tells a holder, so an id another process carries now is never
    /// taken for the one that named it, and one naming this process's id on this system under another stamp, or none, is
    /// an ended process's, this one holding the id now. Never one a process still running is removing, which that process
    /// alone deletes, nor one the other system's process named, which this system's process table cannot judge. None where
    /// the directory's parent is not there; one that could not be looked at is listed, and raises what kept it
    /// (<see cref="LookedFiles.IsDirectoryOrUnlooked"/>).
    /// </summary>
    /// <param name="directory">The build directory.</param>
    /// <exception cref="IOException">The directory's parent could not be looked in.</exception>
    /// <exception cref="UnauthorizedAccessException">The same, for want of leave.</exception>
    public IReadOnlyList<string> LeftAside(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        var whole = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        var parent = Path.GetDirectoryName(whole)!;
        var name = Path.GetFileName(whole);
        var own = AsideOf(directory);

        if (!_fileSystem.IsDirectoryOrUnlooked(parent))
        {
            return [];
        }

        return
        [
            .. _fileSystem.EnumerateDirectories(parent)
                .Where(aside => Path.GetFileName(Path.TrimEndingDirectorySeparator(aside)) is var found
                    && string.Equals(RemovalAside.Was(found), name, StringComparison.Ordinal)
                    && (IsOwn(aside, own) || RemovalAside.By(found) is not { } by || Ended(by)))
                .OrderBy(aside => IsOwn(aside, own) ? 0 : 1)
                .ThenBy(aside => aside, StringComparer.Ordinal),
        ];
    }

    /// <summary>Whether <paramref name="aside"/> is <paramref name="own"/>, this process's own aside of the directory.</summary>
    private static bool IsOwn(string aside, string own)
        => string.Equals(Path.GetFileName(Path.TrimEndingDirectorySeparator(aside)), Path.GetFileName(own), StringComparison.Ordinal);

    /// <summary>
    /// Whether the removal <paramref name="by"/> names has ended, judged as every other holder is (<see cref="ProcessHolders"/>):
    /// its process, of this system, is not running, or - where it names this process's id on this system, under a stamp this
    /// process's own aside does not carry - was another, which ended before this one took the id: decided by the id alone,
    /// never by this very process's rule (<see cref="ProcessHolders.IsThisProcess(IProcessIdentity, IRecordedProcess)"/>), for
    /// this process's own aside is told by its name (<see cref="IsOwn"/>), and none other naming its id can be this one's. One
    /// of the other system stands. An aside names no machine: one naming no system, which builds before this one wrote, is judged by this
    /// system's process table, as those builds judged it.
    /// </summary>
    private bool Ended(AsideRemover by)
        => (by.ProcessId == _identity.CurrentId && _identity.IsHere(_identity.CurrentMachine, by.System))
            || !_identity.Stands(_identity.CurrentMachine, by.ProcessId, by.Stamp, by.System);

    /// <summary>
    /// Whether <paramref name="left"/> was taken into <paramref name="own"/>: renamed there whole, which only one removal can
    /// do - one another removal took first is no longer there, and is that removal's to finish.
    /// </summary>
    /// <exception cref="IOException">It is still there, and could not be moved.</exception>
    private bool TakenOver(string root, string left, string own)
    {
        try
        {
            UnfollowedFiles.Move(_fileSystem, root, left, own, replace: false);
            return true;
        }
        catch (IOException) when (!_fileSystem.StandsAtNameOrUnlooked(left))
        {
            return false;
        }
    }

    /// <summary>
    /// Removes <paramref name="directory"/>, below <paramref name="root"/>, and says what it held: counted only once it is
    /// gone, so one that could not be removed is never among what a removal says it freed - it is still there, for the next
    /// to count.
    /// </summary>
    /// <param name="fileSystem">Measures and removes it.</param>
    /// <param name="root">The tree it is in, which nothing of the removal is followed out of.</param>
    /// <param name="directory">The directory; nothing where it is not there.</param>
    /// <exception cref="IOException">It could not be measured - a failed look is never a size of nothing (<see cref="IFileSystem.DirectorySize"/>) - or removed.</exception>
    /// <exception cref="UnauthorizedAccessException">The same, for want of leave.</exception>
    /// <exception cref="UntoldPathException">It is past a place whose way cannot be told, so it was neither measured nor removed.</exception>
    public static long Delete(IFileSystem fileSystem, string root, string directory)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        var held = fileSystem.DirectorySize(directory);

        UnfollowedFiles.DeleteDirectory(fileSystem, root, directory);

        return held;
    }

    /// <summary>
    /// Removes <paramref name="directory"/>, below <paramref name="root"/>, and says what that freed, added up as each file went: one
    /// walk, where <see cref="Delete"/> measures first and leaves what it cannot measure. A file another name holds still counts nothing.
    /// </summary>
    /// <param name="fileSystem">Removes it.</param>
    /// <param name="root">The tree it is in, which nothing of the removal is followed out of.</param>
    /// <param name="directory">The directory; nothing where it is not there.</param>
    /// <exception cref="IOException">It could not be removed; what was removed before it stays removed.</exception>
    /// <exception cref="UnauthorizedAccessException">The same, for want of leave.</exception>
    public static long DeleteCounting(IFileSystem fileSystem, string root, string directory)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        var freed = new HeldFreed();

        UnfollowedFiles.DeleteDirectory(fileSystem, root, directory, freed);

        return freed.Bytes;
    }
}
