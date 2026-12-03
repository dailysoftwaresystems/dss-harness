using System.Security.Cryptography;
using System.Text;
using DssHarness.Core.Waiting;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// The lock of a mirror's place (<see cref="TreeMirror"/>), held across processes as within one: a file named by the place
/// (<see cref="PathOf"/>) in one directory of the tool's own that every launch's isolation hides
/// (<see cref="Git.GitWorkRecords.LocksIn"/>) - never in the place, nor anywhere a launch's work could open it and hold it for
/// ever - each hold an open of it of its own (<see cref="IHeldNative.Lock"/>), so two holds exclude each other whether one
/// process or two take them, and a process that ends lets go of what it held by the system's own hand. Held exclusively
/// while anything writes the place - a mirror made and what a crash left finished and cleared, a sync, a writer from its
/// sync to its sync back - and shared while a git reads it, so no sync writes what a git is reading. The file holds a stamp
/// (<see cref="Stamp"/>) each exclusive holder writes anew as it takes it (<see cref="Restamp"/>): a holder that finds
/// another than the one it wrote last knows another wrote the place since, and what it knew of it is no more. A wait for
/// another's hold is said as it begins and every so often while it lasts (<see cref="Waits.ForAsync"/>).
/// </summary>
internal sealed class MirrorLock : IDisposable
{
    /// <summary>How many bytes a stamp is.</summary>
    private const int StampLength = 16;

    private readonly SafeFileHandle _file;
    private readonly string _path;

    private MirrorLock(SafeFileHandle file, string path, bool shared)
    {
        _file = file;
        _path = path;
        Shared = shared;
    }

    /// <summary>Whether the hold is shared, beside others, or exclusive.</summary>
    public bool Shared { get; }

    /// <summary>
    /// The lock's file of the place <paramref name="place"/> in <paramref name="locks"/>: named by the place itself, whole, as
    /// the system compares names - one place, one file, whatever route led a holder to it.
    /// </summary>
    /// <param name="locks">The directory every place's lock is kept in.</param>
    /// <param name="place">The mirror's place, whole.</param>
    public static string PathOf(string locks, string place)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(locks);
        ArgumentException.ThrowIfNullOrWhiteSpace(place);

        var whole = Path.TrimEndingDirectorySeparator(Path.GetFullPath(place));
        var named = HeldDirectory.NamesCompared == StringComparison.OrdinalIgnoreCase ? whole.ToUpperInvariant() : whole;

        return Path.Join(locks, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(named))));
    }

    /// <summary>
    /// Takes the lock of <paramref name="place"/>, its file made in <paramref name="locks"/> where neither is there: at once
    /// where it can be, else said through <paramref name="tell"/> as the wait begins and every so often while it lasts, and
    /// waited for, on a thread of its own, for as long as its holders hold it - a holder that ends lets go by the system's own
    /// hand. The token ends the wait, never a hold taken: one taken after it is let go at once.
    /// </summary>
    /// <param name="native">How the directory and the file are acted on.</param>
    /// <param name="locks">The directory every place's lock is kept in, which the isolation hides from every launch.</param>
    /// <param name="place">The mirror's place, whole.</param>
    /// <param name="shared">Whether to hold it beside other shared holds, or alone.</param>
    /// <param name="tell">Told where a wait for another's hold stands; nothing is told where it is taken at once.</param>
    /// <param name="waiting">Told before it waits, after the wait is said: the seam a test orders holders by; none where null.</param>
    /// <param name="cancellationToken">Ends the wait.</param>
    /// <exception cref="IOException">The directory or the file could not be made or opened, or the lock not taken.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not open the file.</exception>
    /// <exception cref="OperationCanceledException">The wait was ended; nothing is held.</exception>
    public static async Task<MirrorLock> TakeAsync(IHeldNative native, string locks, string place, bool shared, Action<WaitTold> tell, Action? waiting, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(native);
        ArgumentNullException.ThrowIfNull(tell);

        cancellationToken.ThrowIfCancellationRequested();

        var path = PathOf(locks, place);
        SafeFileHandle file;

        using (var held = HeldDirectory.Hold(native, Path.GetDirectoryName(locks)!, locks, make: true))
        {
            file = held.OpenLock(Path.GetFileName(path));
        }

        try
        {
            if (native.Lock(file, shared, wait: false, path))
            {
                return new MirrorLock(file, path, shared);
            }

            var watch = new WaitWatch($"another git of the tool's to let go of the mirror at '{place}'", tell, Bound: null, TimeProvider.System);
            tell(new WaitTold(watch.Subject, TimeSpan.Zero, null, null));
            waiting?.Invoke();

            var taken = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread = new Thread(() =>
            {
                try
                {
                    native.Lock(file, shared, wait: true, path);
                    taken.TrySetResult(true);
                }
                catch (Exception ex)
                {
                    taken.TrySetException(ex);
                }
            })
            {
                IsBackground = true,
                Name = "dssharness mirror lock",
            };

            thread.Start();

            WaitEnd<bool> end;

            try
            {
                end = await Waits.ForAsync(token => taken.Task.WaitAsync(token), watch, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                end = new WaitEnd<bool>(WaitEndKind.Cancelled, false, TimeSpan.Zero);
            }

            if (end.Kind is not WaitEndKind.Done)
            {
                // The wait goes on on its thread, which no token reaches: the file is closed once its call returns - the call
                // holds the handle open through it - so a hold it takes then is let go at once.
                file.Dispose();
                throw new OperationCanceledException(cancellationToken);
            }

            return new MirrorLock(file, path, shared);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            file.Dispose();
            throw;
        }
    }

    /// <summary>The stamp the file holds - the one the last exclusive holder wrote - as hexadecimal; empty where none was written.</summary>
    /// <exception cref="IOException">The file could not be read.</exception>
    public string Stamp
    {
        get
        {
            var bytes = new byte[StampLength];
            var read = 0;

            while (read < bytes.Length && RandomAccess.Read(_file, bytes.AsSpan(read), read) is var count and > 0)
            {
                read += count;
            }

            return read == StampLength ? Convert.ToHexString(bytes) : string.Empty;
        }
    }

    /// <summary>Writes a stamp of its own in the file, as an exclusive holder takes a place it writes, and answers it.</summary>
    /// <exception cref="InvalidOperationException">The hold is shared: a shared holder writes nothing.</exception>
    /// <exception cref="IOException">The file could not be written.</exception>
    public string Restamp()
    {
        if (Shared)
        {
            throw new InvalidOperationException($"'{_path}' is held shared, and only its exclusive holder stamps it");
        }

        var bytes = Guid.NewGuid().ToByteArray();
        RandomAccess.Write(_file, bytes, 0);

        return Convert.ToHexString(bytes);
    }

    /// <summary>Lets the lock go.</summary>
    public void Dispose() => _file.Dispose();
}
