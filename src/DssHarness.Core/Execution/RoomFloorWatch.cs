using System.Diagnostics;
using System.Runtime.ExceptionServices;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;

namespace DssHarness.Core.Execution;

/// <summary>
/// Watches the room a heavy leg's build leaves on each filesystem it fills, while it builds, and stops the build once one
/// has less than its floor (<see cref="RoomFloor"/>): a consumer's leg, placed where nothing said what its build needed,
/// filled a 47 GiB disk to 79 MiB under two other legs, and died there.
/// </summary>
/// <remarks>
/// <para>
/// Each filesystem is read as the watch starts, and again every <see cref="Every"/>: the room is the filesystem's own
/// count, so a reading costs nothing a build would notice. A room that cannot be read stops nothing - it is said once,
/// with why - as a leg is admitted without a room it could not read. Where its machine says so, a filesystem found under
/// the floor first has room made on it from other trees' idle builds (<see cref="RoomFloor.MakeRoom"/>), said, and is read
/// again: the build is stopped only where it is still under, and not while another leg makes room there, after which it
/// is read again.
/// </para>
/// <para>
/// A room whose path leads past a place the walk could not see past is never read as one that could not be: a reading in
/// the background, where nothing raised reaches the build, keeps the first such place and goes on to the next filesystem,
/// and the build's next foreground question - <see cref="Mark"/>, <see cref="Now"/>, <see cref="Explains"/> - raises it,
/// naming the place, as the first reading and every foreground one raise what they meet.
/// </para>
/// <para>
/// Only those two readings make room. Judging a failure (<see cref="Now"/>) never does: it asks whether the build stood
/// under its floor at any reading since the work that failed began - room made since or not - and else reads the room as
/// it is, so the one question meant to tell a failure for want of room is never answered by first removing the want.
/// </para>
/// </remarks>
public sealed class RoomFloorWatch : IAsyncDisposable
{
    /// <summary>How often the room is read again while the build runs.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(15);

    private readonly CancellationTokenSource _stopping = new();
    private readonly CancellationTokenSource _done;
    private readonly Lock _reading = new();
    private readonly HashSet<string> _unread = new(StringComparer.Ordinal);
    private readonly IFileSystem _fileSystem;
    private readonly RoomFloor _floor;
    private readonly IReadOnlyList<(string Path, string Where)> _filled;
    private readonly Action<string> _say;
    private Task _watching = Task.CompletedTask;
    private string? _why;
    private string? _madeSaid;
    private bool _disposed;

    // The first place a reading in the background could not see past, kept for the build's next foreground question.
    private UntoldPathException? _untold;

    // How many times a reading has found a filesystem under the floor, what the latest such reading would say of a failure
    // beside it, and whether room is being made for it now - outside the reading's lock, which a judgement of a failure
    // takes, so it waits on no removal.
    private long _shortages;
    private string? _short;
    private bool _making;

    private RoomFloorWatch(IFileSystem fileSystem, RoomFloor floor, string buildDirectory, Action<string> say, CancellationToken cancellationToken)
    {
        _fileSystem = fileSystem;
        _floor = floor;
        _filled = [(buildDirectory, string.Empty), .. floor.Also];
        _say = say;
        _done = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Stopping = _stopping.Token;
    }

    /// <summary>
    /// Cancelled once a filesystem the build fills has less room than its floor; <see cref="Why"/> then says so. Read as
    /// well once the watch has ended, when nothing cancels it any more.
    /// </summary>
    public CancellationToken Stopping { get; }

    /// <summary>Why the build was stopped, as its line says it; <see langword="null"/> while it was not.</summary>
    public string? Why
    {
        get
        {
            lock (_reading)
            {
                return _why;
            }
        }
    }

    /// <summary>
    /// Where the watch's readings stand now: taken as a piece of the build's work begins - its record, a phase - and given to
    /// <see cref="Now"/> once that work fails, so a reading that found a filesystem under the floor while it ran says why it
    /// failed, though room was made there since. Room being made now is for a shortage the work began beside, and counts.
    /// </summary>
    /// <exception cref="UntoldPathException">A reading in the background met a place the walk could not see past, which is named.</exception>
    public long Mark
    {
        get
        {
            lock (_reading)
            {
                RaiseKept();

                return _making ? _shortages - 1 : _shortages;
            }
        }
    }

    /// <summary>
    /// Starts watching the filesystems <paramref name="buildDirectory"/>'s build fills, having read each once already:
    /// a build that starts under its floor is stopped before it writes anything.
    /// </summary>
    /// <param name="fileSystem">Reads the room.</param>
    /// <param name="floor">The least room the build leaves free, the filesystems it fills beside its own, and whose it is.</param>
    /// <param name="buildDirectory">Where it builds.</param>
    /// <param name="wait">Waits between readings.</param>
    /// <param name="say">Says what the build is not stopped for, and why.</param>
    /// <param name="cancellationToken">Ends the watch, with the build.</param>
    /// <exception cref="UntoldPathException">The first reading met a place the walk could not see past, which is named: no build is watched.</exception>
    public static async Task<RoomFloorWatch> StartAsync(
        IFileSystem fileSystem,
        RoomFloor floor,
        string buildDirectory,
        Func<TimeSpan, CancellationToken, Task> wait,
        Action<string> say,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(floor);
        ArgumentException.ThrowIfNullOrWhiteSpace(buildDirectory);
        ArgumentNullException.ThrowIfNull(wait);
        ArgumentNullException.ThrowIfNull(say);

        var watch = new RoomFloorWatch(fileSystem, floor, buildDirectory, say, cancellationToken);

        if (floor.Unwatched is { } unwatched)
        {
            say(unwatched);
        }

        // Read once before anything is built, here and not in the loop's first turn, so a build that starts under its
        // floor is known to be stopped before its first phase is - and one whose room cannot be told raised before then.
        try
        {
            if (await watch.UnderAsync(background: false).ConfigureAwait(false))
            {
                return watch;
            }
        }
        catch
        {
            watch.Abandon();
            throw;
        }

        watch._watching = watch.WatchAsync(wait);

        return watch;
    }

    /// <summary>
    /// Why the work of the build that began at <paramref name="since"/> (<see cref="Mark"/>) and has failed is to be read as
    /// stopped for room: a reading since found a filesystem it fills under its floor - room made there since or not - or one
    /// is under it now, read without making any. A build that failed between two readings - a disk filled faster than the
    /// next one came, or one that stopped it as the build ended - failed for want of room, which says nothing about its
    /// code. <see langword="null"/> where every filesystem it fills had room throughout and has it now, and, without reading
    /// any, once the watch has ended: its build has gone past what fills a disk.
    /// </summary>
    /// <param name="since">The watch's <see cref="Mark"/> as the work that failed began.</param>
    /// <exception cref="UntoldPathException">
    /// A reading - in the background since, or this one - met a place the walk could not see past, which is named.
    /// </exception>
    public string? Now(long since)
    {
        lock (_reading)
        {
            RaiseKept();

            if (_why is not null)
            {
                return _why;
            }

            if (_disposed)
            {
                return null;
            }

            if (_shortages > since)
            {
                return _short;
            }
        }

        foreach (var (path, where) in _filled)
        {
            if (Read(path, where, makeRoom: false, background: false).Stopped is { } stopped)
            {
                return stopped ? Why : null;
            }
        }

        return null;
    }

    /// <summary>
    /// The one way a build directory's file failure asks the room: why <paramref name="failure"/>, raised by the work of the
    /// build that began at <paramref name="since"/>, stopped it for want of room, as <see cref="Now"/> tells it - and where
    /// the room does not explain it, <paramref name="failure"/> raised as it came. Asked in the catch of the failure, never
    /// in its filter: a place the room's walk cannot see past, which it raises, would be swallowed there, and the failure
    /// taken for one the room does not explain.
    /// </summary>
    /// <param name="failure">What the work raised: a write that failed, or several raised together, each one.</param>
    /// <param name="since">The watch's <see cref="Mark"/> as the work that failed began.</param>
    /// <exception cref="Exception"><paramref name="failure"/>, as it came, where the room does not explain it.</exception>
    /// <exception cref="UntoldPathException">
    /// A reading - in the background since, or this one - met a place the walk could not see past, which is named.
    /// </exception>
    public string Explains(Exception failure, long since)
    {
        ArgumentNullException.ThrowIfNull(failure);

        if (Now(since) is { } full)
        {
            return full;
        }

        ExceptionDispatchInfo.Throw(failure);
        throw new UnreachableException();
    }

    /// <summary>
    /// Stops watching; the build it watched has ended, or gone past what fills a disk. From here no room is read and nothing
    /// is stopped, whoever asks; ended twice, it ends once.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        lock (_reading)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        await _done.CancelAsync().ConfigureAwait(false);
        await _watching.ConfigureAwait(false);

        _done.Dispose();
        _stopping.Dispose();
    }

    private async Task WatchAsync(Func<TimeSpan, CancellationToken, Task> wait)
    {
        try
        {
            do
            {
                await wait(Every, _done.Token).ConfigureAwait(false);
            }
            while (!await UnderAsync(background: true).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (_done.IsCancellationRequested)
        {
            // The build ended, or the run was stopped: there is nothing left to watch.
        }
    }

    /// <summary>
    /// Reads the filesystem of <paramref name="path"/>, one the build fills: whether the build is stopped, there or already, or the watch has
    /// ended - <see langword="null"/> where neither, and the next is to be read -, with the room there where it is under its floor and
    /// <paramref name="makeRoom"/> and its machine say that room is to be made first. A place the walk of its path could not see past is kept
    /// where the reading is <paramref name="background"/>, and that filesystem passed over; it is raised by any other.
    /// </summary>
    /// <exception cref="UntoldPathException">A reading not in the background met a place the walk could not see past.</exception>
    private (bool? Stopped, DiskSpace? Short) Read(string path, string where, bool makeRoom, bool background)
    {
        lock (_reading)
        {
            if (_why is not null)
            {
                return (true, null);
            }

            if (_disposed)
            {
                return (false, null);
            }

            RoomReading.Told read;

            try
            {
                read = DiskSpace.Measure(_fileSystem, path);
            }
            catch (UntoldPathException untold) when (background)
            {
                // Nothing raised here reaches the build: kept for its next foreground question.
                _untold ??= untold;
                return (null, null);
            }

            if (!read.IsMeasured(out var space, out var why))
            {
                if (_unread.Add(path))
                {
                    _say($"the room on '{path}'{where} could not be read, so the build is not stopped for want of it: {why}");
                }

                return (null, null);
            }

            if (space.FreeBytes >= _floor.Bytes)
            {
                return (null, null);
            }

            _shortages++;
            _short = $"stopped: it failed while '{space.Filesystem}'{where} stood under the {DiskSpace.Size(_floor.Bytes)} admission.minFreeGiB "
                + $"keeps free for every leg there, at {DiskSpace.Size(space.FreeBytes)} free as it was read, so the failure says nothing of its code; "
                + $"what it built is left for '{ToolPackage.Command} clean --legs {_floor.Leg}'";

            if (!makeRoom || _floor.MakeRoom is null)
            {
                return (Stop(space, where), null);
            }

            _making = true;
            return (null, space);
        }
    }

    /// <summary>
    /// Reads each filesystem the build fills, and stops the build where one has less room than its floor - first making
    /// room there, where its machine says so - and whether it is stopped: the watch's own readings, one at a time, the one taken as
    /// it starts among them; a judgement of a failure makes none (<see cref="Now"/>).
    /// Nothing is read once the watch has ended. A place that could not be seen past as room was made is kept, or raised, as one of a
    /// reading is (<see cref="Read"/>).
    /// </summary>
    /// <exception cref="UntoldPathException">A reading not in the background met a place the walk could not see past.</exception>
    private async Task<bool> UnderAsync(bool background)
    {
        foreach (var (path, where) in _filled)
        {
            var (stopped, shortOf) = Read(path, where, makeRoom: true, background);

            if (stopped is { } ended)
            {
                return ended;
            }

            if (shortOf is not { } space)
            {
                continue;
            }

            // Made outside the lock: a removal of gigabytes takes as long as it takes, and a failure judged meanwhile is
            // judged by the shortage counted above.
            MadeRoom? made = null;
            DiskSpace? after = null;
            UntoldPathException? untoldAfter = null;

            try
            {
                made = await _floor.MakeRoom!(space, _floor.Bytes - space.FreeBytes, _floor.Bytes - space.FreeBytes + _floor.Need, _done.Token).ConfigureAwait(false);
                after = DiskSpace.Measure(_fileSystem, path).Space;
            }
            catch (UntoldPathException untold)
            {
                // Raised, or kept, below: once what went by then is said.
                untoldAfter = untold;
            }
            catch
            {
                lock (_reading)
                {
                    _making = false;
                }

                throw;
            }

            lock (_reading)
            {
                _making = false;

                // Said whenever it removed something, and otherwise only where it says something new: why nothing could be,
                // or the leg making room there already.
                if (made is not null && (made.Bytes > 0 || made.Said != _madeSaid))
                {
                    _say(made.Said);
                    _madeSaid = made.Said;
                }

                // Making room, or reading it again, met a place the walk could not see past: what went is said by now, and the
                // place is kept in the background, as a reading's is, and raised by any other.
                if ((made?.Untold ?? untoldAfter) is { } met)
                {
                    if (!background)
                    {
                        ExceptionDispatchInfo.Throw(met);
                    }

                    _untold ??= met;
                    continue;
                }

                if (_why is not null)
                {
                    return true;
                }

                if (_disposed)
                {
                    return false;
                }

                // Not stopped while another leg makes room there: read again at the next reading, once it has.
                if (made is { Behind: true } || after is { } room && room.FreeBytes >= _floor.Bytes)
                {
                    continue;
                }

                return Stop(after ?? space, where);
            }
        }

        return false;
    }

    /// <summary>
    /// Raises the first place a reading in the background could not see past, where one was kept: every foreground question
    /// raises it, naming the place, for no room the watch read since says what that filesystem holds. Called holding the
    /// reading's lock.
    /// </summary>
    private void RaiseKept()
    {
        if (_untold is { } untold)
        {
            ExceptionDispatchInfo.Throw(untold);
        }
    }

    /// <summary>Lets go of what a watch whose first reading raised holds: it watches no build.</summary>
    private void Abandon()
    {
        lock (_reading)
        {
            _disposed = true;
        }

        _done.Dispose();
        _stopping.Dispose();
    }

    /// <summary>
    /// Stops the build for <paramref name="space"/> under the floor, as its line says it; called holding the reading's lock.
    /// A floor above the whole filesystem's size is said so, for no build there could ever leave it free.
    /// </summary>
    private bool Stop(DiskSpace space, string where)
    {
        _why = $"stopped with {DiskSpace.Size(space.FreeBytes)} free on '{space.Filesystem}'{where}, under the {DiskSpace.Size(_floor.Bytes)} "
            + "admission.minFreeGiB keeps free for every leg there"
            + (_floor.Bytes > space.TotalBytes
                ? $", which is more than the whole of '{space.Filesystem}' holds, {DiskSpace.Size(space.TotalBytes)}: lower admission.minFreeGiB, or no build there runs"
                : string.Empty)
            + $"; what it built is left for '{ToolPackage.Command} clean --legs {_floor.Leg}'";
        _stopping.Cancel();

        return true;
    }
}
