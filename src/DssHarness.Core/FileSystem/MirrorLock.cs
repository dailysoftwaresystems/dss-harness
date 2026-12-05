using System.Buffers.Binary;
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
/// process or two take them, and a process that ends lets go of what it held by the system's own hand. A hold is let go by
/// unlocking it before its handle is closed (<see cref="IHeldNative.Unlock"/>): a program the process starts meanwhile, on
/// any of its threads, holds a copy of the handle until it runs its own code, and a close alone would leave the hold to it
/// that long. Held exclusively
/// while anything writes the place - a mirror made and what a crash left finished and cleared, a sync, a writer from its
/// sync to its sync back - and shared while a git reads it, so no sync writes what a git is reading. The file holds a stamp
/// (<see cref="Stamp"/>) each exclusive holder writes anew as it takes it (<see cref="Restamp"/>): a holder that finds
/// another than the one it wrote last knows another wrote the place since, and what it knew of it is no more. The stamp
/// counts the holders that wrote the place otherwise than by bringing it up to date (<see cref="Writes"/>) - a mirror made
/// again, a git that writes - so a git that reads, between its sync and its read, tells a holder that only synced after
/// it, whose mirror is as fresh as its own, from one whose writes it would read unsynced. A wait for another's hold is said
/// as it begins and every so often while it lasts (<see cref="Waits.ForAsync"/>). After the stamp the file records the
/// place it is the lock of, so the lock of a place whose directory is gone, and one that records no place, is swept
/// (<see cref="Sweep"/>): removed while
/// held, and a taker that opened it before finds its name gone or another file there once it holds it, lets it go and
/// takes the one the name holds now - the standard way of removing a lock's file.
/// </summary>
internal sealed class MirrorLock : IDisposable
{
    /// <summary>How many bytes a stamp's own mark is: what tells one holder's stamp from every other's.</summary>
    private const int MarkLength = 16;

    /// <summary>How many bytes a stamp is: its mark, and the count of the holders that wrote the place (<see cref="Writes"/>), little-endian.</summary>
    private const int StampLength = MarkLength + sizeof(long);

    /// <summary>Where the record of the place begins: its length in bytes, little-endian, then its UTF-8, after the stamp.</summary>
    private const int RecordAt = StampLength + sizeof(int);

    private readonly IHeldNative _native;
    private readonly SafeFileHandle _file;
    private readonly string _path;
    private readonly string _place;
    private bool _letGo;

    private MirrorLock(IHeldNative native, SafeFileHandle file, string path, string place, bool shared)
    {
        _native = native;
        _file = file;
        _path = path;
        _place = place;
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

        return Path.Join(locks, HeldDirectory.KeyOf(Whole(place)));
    }

    /// <summary>The place whole, as its lock is named by it and its file records it.</summary>
    private static string Whole(string place) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(place));

    /// <summary>
    /// Takes the lock of <paramref name="place"/>, its file made in <paramref name="locks"/> where neither is there - the
    /// directory alone, below the one it stands in, which must stand (<see cref="MadeHeld"/>): at once where it can be, else
    /// said through <paramref name="tell"/> as the wait begins and every so often while it lasts, and
    /// waited for, on a thread of its own, for as long as its holders hold it - a holder that ends lets go by the system's own
    /// hand. The token ends the wait, never a hold taken: one taken after it is let go at once. A file swept between its open
    /// and its hold (<see cref="Sweep"/>) - its name gone, or another file there - is let go once held, and the one the name
    /// holds then taken, as many times as a sweep comes between: each needs a sweep between its open and its hold, and a sweep
    /// removes a file whose place's directory is gone or that records no place - as a file just made does until its first
    /// exclusive holder stamps it (<see cref="Restamp"/>), and one a holder never stamps.
    /// </summary>
    /// <param name="native">How the directory and the file are acted on.</param>
    /// <param name="locks">The directory every place's lock is kept in, which the isolation hides from every launch.</param>
    /// <param name="place">The mirror's place, whole.</param>
    /// <param name="shared">Whether to hold it beside other shared holds, or alone.</param>
    /// <param name="tell">Told where a wait for another's hold stands; nothing is told where it is taken at once.</param>
    /// <param name="waiting">Told before it waits, after the wait is said: the seam a test orders holders by; none where null.</param>
    /// <param name="cancellationToken">Ends the wait.</param>
    /// <exception cref="DirectoryNotFoundException">The directory <paramref name="locks"/> stands in is not there: nothing is made.</exception>
    /// <exception cref="IOException">The directory or the file could not be made or opened, or the lock not taken.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not open the file.</exception>
    /// <exception cref="OperationCanceledException">The wait was ended; nothing is held.</exception>
    public static async Task<MirrorLock> TakeAsync(IHeldNative native, string locks, string place, bool shared, Action<WaitTold> tell, Action? waiting, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(native);
        ArgumentNullException.ThrowIfNull(tell);

        cancellationToken.ThrowIfCancellationRequested();

        var path = PathOf(locks, place);

        while (true)
        {
            var file = await HeldAsync(native, locks, place, path, shared, tell, waiting, cancellationToken).ConfigureAwait(false);

            try
            {
                if (Names(native, locks, path, file))
                {
                    return new MirrorLock(native, file, path, Whole(place), shared);
                }
            }
            catch
            {
                LetGo(native, file, path);
                throw;
            }

            LetGo(native, file, path);
        }
    }

    /// <summary>
    /// Opens the file the name <paramref name="path"/> holds, made where none is there, and takes its lock: at once where it
    /// can be, else waited for as <see cref="TakeAsync"/> says.
    /// </summary>
    private static async Task<SafeFileHandle> HeldAsync(IHeldNative native, string locks, string place, string path, bool shared, Action<WaitTold> tell, Action? waiting, CancellationToken cancellationToken)
    {
        SafeFileHandle file;

        using (var held = MadeHeld(native, locks))
        {
            file = held.OpenLock(Path.GetFileName(path));
        }

        // The file is the blocking take's thread's once the wait is given up (its task cancelled before the hold came): a hold
        // it takes then, it lets go of itself, which no one else can do before its call returns.
        TaskCompletionSource<bool>? taken = null;

        try
        {
            if (native.Lock(file, shared, wait: false, path))
            {
                return file;
            }

            var watch = new WaitWatch($"another git of the tool's to let go of the mirror at '{place}'", tell, Bound: null, TimeProvider.System);
            tell(new WaitTold(watch.Subject, TimeSpan.Zero, null, null));
            waiting?.Invoke();

            var blocking = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread = new Thread(() =>
            {
                try
                {
                    native.Lock(file, shared, wait: true, path);
                }
                catch (Exception ex)
                {
                    if (!blocking.TrySetException(ex))
                    {
                        file.Dispose();
                    }

                    return;
                }

                if (!blocking.TrySetResult(true))
                {
                    LetGo(native, file, path);
                }
            })
            {
                IsBackground = true,
                Name = "dssharness mirror lock",
            };

            thread.Start();
            taken = blocking;

            WaitEnd<bool> end;

            try
            {
                end = await Waits.ForAsync(token => blocking.Task.WaitAsync(token), watch, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                end = new WaitEnd<bool>(WaitEndKind.Cancelled, false, TimeSpan.Zero);
            }

            if (end.Kind is not WaitEndKind.Done)
            {
                // The wait goes on on its thread, which no token reaches.
                GiveUp(native, file, path, blocking);
                throw new OperationCanceledException(cancellationToken);
            }

            return file;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (taken is null)
            {
                file.Dispose();
            }
            else
            {
                GiveUp(native, file, path, taken);
            }

            throw;
        }
    }

    /// <summary>
    /// Gives up the wait <paramref name="taken"/> ends: the file is its thread's from here, and a hold it takes is let go at
    /// once; where its call ended first, the hold it took is let go here, and a file it could not hold closed.
    /// </summary>
    private static void GiveUp(IHeldNative native, SafeFileHandle file, string path, TaskCompletionSource<bool> taken)
    {
        if (taken.TrySetCanceled())
        {
            return;
        }

        if (taken.Task.IsCompletedSuccessfully)
        {
            LetGo(native, file, path);
        }
        else
        {
            file.Dispose();
        }
    }

    /// <summary>
    /// The directory <paramref name="locks"/> held, made where it is not there - it alone, opened by handle below the
    /// directory it stands in, never through a link. That one must stand, and nothing above it is made: the account's
    /// isolation directory (<see cref="Git.GitWorkRecords.LocksIn"/>), which a launch makes below the account's home - a home
    /// that is there, the system's answer (<see cref="Platform.IHostPlatform.AccountHome"/>) - as it records what its work
    /// writes, before it pins any tree a lock is taken for; or a process's own directory of locks in the system's temporary
    /// directory, where it keeps no records.
    /// </summary>
    /// <exception cref="DirectoryNotFoundException">The directory it stands in is not there: nothing is made.</exception>
    private static HeldDirectory MadeHeld(IHeldNative native, string locks)
    {
        var standing = Path.GetDirectoryName(locks)!;

        try
        {
            return HeldDirectory.Hold(native, standing, locks, make: true);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new DirectoryNotFoundException($"'{standing}', which the mirrors' locks are kept in, is not there: a launch makes it below the account's home, and a lock's take makes nothing above its own directory", ex);
        }
    }

    /// <summary>
    /// Whether the name <paramref name="path"/> still holds the very file <paramref name="file"/> is open on, read once its lock
    /// is held, when no sweep can remove it any more: a sweep removes only a file it holds alone, and one it tells from every
    /// other. Where the system tells no file from another, none is swept, and the file held is the name's.
    /// </summary>
    private static bool Names(IHeldNative native, string locks, string path, SafeFileHandle file)
    {
        byte[]? held;

        try
        {
            held = native.IdentityOf(file, path);
        }
        catch (FileNotFoundException)
        {
            // No name holds what it is open on any more.
            return false;
        }

        if (held is null)
        {
            return true;
        }

        using var directory = HeldDirectory.Hold(native, Path.GetDirectoryName(locks)!, locks, make: false);

        return directory.IdentityOf(Path.GetFileName(path)) is { } named && named.AsSpan().SequenceEqual(held);
    }

    /// <summary>
    /// Removes, in one pass over <paramref name="locks"/>, the lock of every place whose directory is gone - the git
    /// directory a mirror's place is named in (<see cref="Git.GitMirrors.LockOf"/>), an agent's repository taken back with
    /// its tree - and every lock that records no place whole (<see cref="PlaceIn"/>) - one never stamped, which holds no stamp
    /// either, or one whose record is torn or foreign: each file taken alone at once, and left
    /// where another holds it; removed only while held, where its name still holds the very file held, so a taker that
    /// opened it before lets it go once it holds it and takes the one the name holds then (<see cref="TakeAsync"/>). A place
    /// whose directory cannot be told gone is kept, and what cannot be read or removed is left for the next sweep: one lock
    /// removed while its place stands would cost its holders a whole sync, as a stamp they did not write does.
    /// </summary>
    /// <param name="native">How the directory and the files are acted on.</param>
    /// <param name="locks">The directory every place's lock is kept in (<see cref="Git.GitWorkRecords.LocksIn"/>).</param>
    public static void Sweep(IHeldNative native, string locks)
    {
        ArgumentNullException.ThrowIfNull(native);
        ArgumentException.ThrowIfNullOrWhiteSpace(locks);

        HeldDirectory directory;

        try
        {
            directory = HeldDirectory.Hold(native, Path.GetDirectoryName(locks)!, locks, make: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // None made yet, or none that can be held: nothing to sweep now.
            return;
        }

        using (directory)
        {
            // The names the tool gives its locks alone (HeldDirectory.KeyOf): whatever else stands here is not one.
            foreach (var entry in directory.Entries().Where(entry => entry is { Told: true, Kind: PathKind.File } && IsLockName(entry.Name)))
            {
                try
                {
                    SweepOne(native, directory, entry.Name, Path.Join(locks, entry.Name));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Left for the next sweep, which finds it again.
                }
            }
        }
    }

    /// <summary>Whether <paramref name="name"/> is one a lock is given: a place's name as <see cref="HeldDirectory.KeyOf"/> makes it.</summary>
    private static bool IsLockName(string name) => name.Length == SHA256.HashSizeInBytes * 2 && name.All(char.IsAsciiHexDigitUpper);

    /// <summary>Removes the lock <paramref name="name"/> where it is held alone at once, and its place's directory is gone or it records none.</summary>
    private static void SweepOne(IHeldNative native, HeldDirectory directory, string name, string path)
    {
        var file = directory.OpenLock(name);

        if (!Took(native, file, path))
        {
            return;
        }

        try
        {
            if (PlaceIn(file) is { } place && (Path.GetDirectoryName(place) is not { } kept || !Gone(native, kept)))
            {
                return;
            }

            if (native.IdentityOf(file, path) is { } held && directory.IdentityOf(name) is { } named && named.AsSpan().SequenceEqual(held))
            {
                directory.DeleteFile(name);
            }
        }
        finally
        {
            LetGo(native, file, path);
        }
    }

    /// <summary>Whether the lock of <paramref name="file"/> is taken alone at once; the file closed where it is not.</summary>
    private static bool Took(IHeldNative native, SafeFileHandle file, string path)
    {
        try
        {
            if (native.Lock(file, shared: false, wait: false, path))
            {
                return true;
            }
        }
        catch
        {
            file.Dispose();
            throw;
        }

        file.Dispose();
        return false;
    }

    /// <summary>
    /// Lets go of the hold <paramref name="file"/> has and closes it: unlocked first, for every copy of the handle a program
    /// started meanwhile holds (<see cref="IHeldNative.Unlock"/>); where the system refuses that, the close lets go once the
    /// last copy is closed, as it always did.
    /// </summary>
    private static void LetGo(IHeldNative native, SafeFileHandle file, string path)
    {
        try
        {
            native.Unlock(file, path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Let go by the close below, once the last copy of the handle is closed.
        }
        finally
        {
            file.Dispose();
        }
    }

    /// <summary>
    /// Whether the directory <paramref name="kept"/> is gone as the system says - nothing there, or a file on the way - never
    /// where it cannot be told.
    /// </summary>
    private static bool Gone(IHeldNative native, string kept)
    {
        try
        {
            HeldDirectory.Hold(native, kept, kept, make: false).Dispose();
            return false;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// The place the file's last exclusive holder recorded (<see cref="Restamp"/>); null where it records none whole - none
    /// written, one cut short, or one that is no whole path: its bytes never written, a NUL among them, a later format's -
    /// which names no directory to tell gone, so the lock is one that records no place.
    /// </summary>
    private static string? PlaceIn(SafeFileHandle file)
    {
        var length = new byte[sizeof(int)];

        if (!ReadAll(file, length, StampLength))
        {
            return null;
        }

        var count = BinaryPrimitives.ReadInt32LittleEndian(length);

        if (count <= 0 || count > RandomAccess.GetLength(file) - RecordAt)
        {
            return null;
        }

        var bytes = new byte[count];

        return ReadAll(file, bytes, RecordAt) && Encoding.UTF8.GetString(bytes) is var place && !place.Contains('\0') && Path.IsPathFullyQualified(place)
            ? place
            : null;
    }

    /// <summary>Reads <paramref name="into"/> whole from <paramref name="at"/>; false where the file ends first.</summary>
    private static bool ReadAll(SafeFileHandle file, Span<byte> into, long at)
    {
        var read = 0;

        while (read < into.Length && RandomAccess.Read(file, into[read..], at + read) is var count and > 0)
        {
            read += count;
        }

        return read == into.Length;
    }

    /// <summary>The stamp the file holds - the one the last exclusive holder wrote - as hexadecimal; empty where none was written.</summary>
    /// <exception cref="IOException">The file could not be read.</exception>
    public string Stamp => Read() is { } bytes ? Convert.ToHexString(bytes) : string.Empty;

    /// <summary>
    /// How many exclusive holders wrote the place otherwise than by bringing it up to date, as the stamp counts them
    /// (<see cref="Restamp"/>); none where no stamp was written.
    /// </summary>
    /// <exception cref="IOException">The file could not be read.</exception>
    public long Writes => Read() is { } bytes ? BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(MarkLength)) : 0;

    /// <summary>
    /// Writes a stamp of its own in the file, as an exclusive holder takes the place, and answers it: a mark no other holder's
    /// stamp holds, and the count of the holders that wrote the place (<see cref="Writes"/>), one more where this one
    /// <paramref name="writes"/> it - makes a mirror of it again, or runs a git that writes it - and the same where it only
    /// brings the mirror up to date. The place is recorded after it, whole, for a sweep to tell whether its directory is gone
    /// (<see cref="Sweep"/>).
    /// </summary>
    /// <param name="writes">Whether the holder writes the place otherwise than by bringing its mirror up to date.</param>
    /// <exception cref="InvalidOperationException">The hold is shared: a shared holder writes nothing.</exception>
    /// <exception cref="IOException">The file could not be read or written.</exception>
    public string Restamp(bool writes)
    {
        if (Shared)
        {
            throw new InvalidOperationException($"'{_path}' is held shared, and only its exclusive holder stamps it");
        }

        var place = Encoding.UTF8.GetBytes(_place);
        var bytes = new byte[RecordAt + place.Length];
        Guid.NewGuid().ToByteArray().CopyTo(bytes, 0);
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(MarkLength), Writes + (writes ? 1 : 0));
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(StampLength), place.Length);
        place.CopyTo(bytes, RecordAt);
        RandomAccess.Write(_file, bytes, 0);

        return Convert.ToHexString(bytes.AsSpan(0, StampLength));
    }

    /// <summary>The stamp's bytes, whole; null where the file holds none - none written, or one cut short.</summary>
    private byte[]? Read()
    {
        var bytes = new byte[StampLength];

        return ReadAll(_file, bytes, 0) ? bytes : null;
    }

    /// <summary>Lets the lock go, for every copy of its handle (<see cref="LetGo"/>); once.</summary>
    public void Dispose()
    {
        if (_letGo)
        {
            return;
        }

        _letGo = true;
        LetGo(_native, _file, _path);
    }
}
