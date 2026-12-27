using System.Diagnostics;
using DssHarness.Core.Results;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// The file a machine-wide mutex is held by besides itself on Linux and macOS (<see cref="Platform.MachineWideMutex"/>): named
/// after the mutex, in the directory of the account's own the mirrors' locks are kept in
/// (<see cref="Git.GitWorkRecords.LocksIn"/>), and locked as they are (<see cref="MirrorLock"/>, <see cref="IHeldNative.Lock"/>), so a
/// holder that ends, however it ends, lets it go by the system's own hand, and a program a holder starts holds nothing of it.
/// </summary>
/// <remarks>
/// It is removed as it is let go, while it is still held, where its name still holds the very file held; a taker that opened it
/// before finds that once it holds it, lets it go and takes the one the name holds then, as a mirror's lock swept is taken. One a
/// killed holder left is the next holder's to remove, or the next sweep's (<see cref="MirrorLock.Sweep"/>).
/// </remarks>
internal sealed class MutexFile : IDisposable
{
    /// <summary>
    /// The file a sweep is held apart by in the directory of the locks: alone by a sweep while it looks at one mutex's file
    /// (<see cref="HeldForASweep"/>), beside others by a look that met a hold of its file. Never removed, so its name is one file for all.
    /// </summary>
    internal const string SweepName = "sweep";

    /// <summary>What every mutex of the tool's is named by first, as its file is.</summary>
    private const string Prefix = "dss-harness-";

    private readonly IHeldNative _native;
    private readonly string _locks;
    private readonly string _path;
    private SafeFileHandle? _file;
    private LockWait? _waiting;
    private bool _held;

    /// <summary>The file named <paramref name="name"/> in <paramref name="locks"/>: nothing is opened before it is taken.</summary>
    /// <param name="native">How the directory and the file are acted on.</param>
    /// <param name="locks">The directory the locks are kept in, whole.</param>
    /// <param name="name">The file's name (<see cref="NameOf"/>).</param>
    public MutexFile(IHeldNative native, string locks, string name)
        => (_native, _locks, _path) = (native, locks, Path.Join(locks, name));

    /// <summary>
    /// The name of the file of the mutex <paramref name="mutex"/> on the machine <paramref name="machineId"/> tells apart: a home
    /// several machines share keeps a file for each, for the mutex is one machine's.
    /// </summary>
    /// <param name="mutex">The mutex's name, its scope before it (<see cref="Platform.MachineWideMutex.NameFor"/>).</param>
    /// <param name="machineId">What tells the machine from every other.</param>
    public static string NameOf(string mutex, string machineId)
        => $"{mutex[(mutex.LastIndexOf('\\') + 1)..]}-{FileNames.SafeFor(machineId)}";

    /// <summary>Whether <paramref name="name"/> is one a mutex's file is given.</summary>
    /// <param name="name">An entry's name in the directory of the locks.</param>
    public static bool Names(string name) => name.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>
    /// Whether another held the file as it was last asked for, and has not let it go since: a failure met then leaves the lock the
    /// other's, never one that no file goes with.
    /// </summary>
    public bool AnotherHolds { get; private set; }

    /// <summary>
    /// Holds every look that meets a hold apart from a sweep of <paramref name="directory"/>, until the file returned is let go
    /// (<see cref="MirrorLock.LetGo"/>): waited for, for as long as such a look lasts.
    /// </summary>
    /// <param name="native">How the file is acted on.</param>
    /// <param name="directory">The directory of the locks, held.</param>
    /// <param name="locks">Its path.</param>
    internal static SafeFileHandle HeldForASweep(IHeldNative native, HeldDirectory directory, string locks) => HeldApart(native, directory, locks, shared: false);

    private static SafeFileHandle HeldApart(IHeldNative native, HeldDirectory directory, string locks, bool shared)
    {
        var file = directory.OpenLock(SweepName);

        try
        {
            native.Lock(file, shared, wait: true, Path.Join(locks, SweepName));
            return file;
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Takes it, waiting at most <paramref name="wait"/>: at once where nobody holds it. Asked again, a wait goes on where the one
    /// before it ended, in its place among those that wait. A look is refused by a holder alone: where a sweep held the file for its own
    /// look it asks again once that has let go, and where the file met is one removed since, held by another that has yet to find it so, it takes the name's own.
    /// </summary>
    /// <param name="wait">How long it may wait; nothing for one look.</param>
    /// <returns>Whether it is held, until this is disposed.</returns>
    /// <exception cref="IOException">The directory or the file could not be made or opened, or the file system keeps no lock.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not make or open one.</exception>
    public bool Take(TimeSpan wait)
    {
        var started = Stopwatch.GetTimestamp();

        while (!_held)
        {
            if (_file is null)
            {
                // Made with every directory above it: the account's home alone must stand, which is the system's to say.
                Directory.CreateDirectory(Path.GetDirectoryName(_locks)!);

                using var directory = MirrorLock.MadeHeld(_native, _locks);
                _file = directory.OpenLock(Path.GetFileName(_path));
            }

            if (_waiting is null && !_native.Lock(_file, shared: false, wait: false, _path))
            {
                AnotherHolds = true;

                if (wait > TimeSpan.Zero)
                {
                    _waiting = LockWait.Begin(_native, _file, shared: false, _path);
                }
                else if (!TakenBesideNoSweep(_file, out var another))
                {
                    if (another)
                    {
                        return false;
                    }

                    _file.Dispose();
                    (_file, AnotherHolds) = (null, false);
                    continue;
                }
            }

            if (_waiting is { } waiting)
            {
                var left = wait - Stopwatch.GetElapsedTime(started);

                if (Task.WaitAny([waiting.Taken], left > TimeSpan.Zero ? left : TimeSpan.Zero) < 0)
                {
                    return false;
                }

                // A wait the system failed raises why, the file still this one's to close.
                waiting.Taken.GetAwaiter().GetResult();
                _waiting = null;
            }

            (_held, AnotherHolds) = (true, false);

            if (!MirrorLock.Names(_native, _locks, _path, _file))
            {
                // Its last holder removed it as it let it go: the name holds another now, or none.
                (_held, var gone, _file) = (false, _file, null);
                MirrorLock.LetGo(_native, gone, _path);
            }
        }

        return true;
    }

    /// <summary>
    /// Whether <paramref name="file"/>'s lock, met held, is taken at once while no sweep looks at any mutex's file; where it is not, whether
    /// <paramref name="another"/> holds the lock: the file is the name's still. Where that cannot be asked - no more files opened, a full disk - the
    /// hold met stands as another's, as it was met: a take that waits only waits on.
    /// </summary>
    private bool TakenBesideNoSweep(SafeFileHandle file, out bool another)
    {
        another = true;

        try
        {
            using var directory = MirrorLock.MadeHeld(_native, _locks);
            var apart = HeldApart(_native, directory, _locks, shared: true);

            try
            {
                if (_native.Lock(file, shared: false, wait: false, _path))
                {
                    return true;
                }
            }
            finally
            {
                MirrorLock.LetGo(_native, apart, Path.Join(_locks, SweepName));
            }

            another = MirrorLock.Names(_native, _locks, _path, file);
        }
        catch (Exception unasked) when (KnownCauses.FileFailure(unasked))
        {
            // Another's, as it was met.
        }

        return false;
    }

    /// <summary>Lets it go and removes it, where it is held; gives up the wait for it, where one goes on.</summary>
    public void Dispose()
    {
        if (_file is not { } file)
        {
            return;
        }

        _file = null;

        if (_waiting is { } waiting)
        {
            waiting.GiveUp();
        }
        else if (_held)
        {
            try
            {
                Removed(file);
            }
            finally
            {
                MirrorLock.LetGo(_native, file, _path);
            }
        }
        else
        {
            file.Dispose();
        }
    }

    /// <summary>Removes it where its name still holds the file held; one that cannot be is left, for its next holder.</summary>
    private void Removed(SafeFileHandle file)
    {
        try
        {
            using var directory = HeldDirectory.Hold(_native, Path.GetDirectoryName(_locks)!, _locks, make: false);

            if (directory.StillHolds(Path.GetFileName(_path), file) is true)
            {
                directory.DeleteFile(Path.GetFileName(_path));
            }
        }
        catch (Exception left) when (KnownCauses.FileFailure(left))
        {
            // Held by nobody once it is let go: the next holder takes it as it stands, and removes it.
        }
    }
}
