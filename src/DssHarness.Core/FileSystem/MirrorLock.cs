using Microsoft.Win32.SafeHandles;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// The lock of a mirror's place (<see cref="TreeMirror"/>), held across processes as within one: a file of the place
/// (<see cref="Name"/>), each hold an open of it of its own (<see cref="IHeldNative.Lock"/>), so two holds exclude each other
/// whether one process or two take them, and a process that ends lets go of what it held by the system's own hand. Held
/// exclusively while anything writes the place - a mirror made and what a crash left finished and cleared, a sync, a writer
/// from its sync to its sync back - and shared while a git reads it, so no sync writes what a git is reading. The file
/// holds a stamp (<see cref="Stamp"/>) each exclusive holder writes anew as it lets go (<see cref="Restamp"/>): a holder
/// that finds another than the one it wrote last knows another wrote the place since, and what it knew of it is no more.
/// The place is hidden from the work by the isolation, so no program of the work's can open the file to hold it.
/// </summary>
internal sealed class MirrorLock : IDisposable
{
    /// <summary>What the lock's file is called in the place.</summary>
    internal const string Name = "lock";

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
    /// Takes the lock of <paramref name="place"/>, made with its file where neither is there: at once where it can be, else told
    /// first through <paramref name="waiting"/> and waited for, on a thread of its own, for as long as its holders hold it - a
    /// holder that ends lets go by the system's own hand. The token ends the wait, never a hold taken: one taken after it is
    /// let go at once.
    /// </summary>
    /// <param name="native">How the place and the file are acted on.</param>
    /// <param name="place">The mirror's place, whole.</param>
    /// <param name="shared">Whether to hold it beside other shared holds, or alone.</param>
    /// <param name="waiting">Told before it waits for another's hold; nothing is told where it is taken at once.</param>
    /// <param name="cancellationToken">Ends the wait.</param>
    /// <exception cref="IOException">The place or its file could not be made or opened, or the lock not taken.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not open the file.</exception>
    /// <exception cref="OperationCanceledException">The wait was ended; nothing is held.</exception>
    public static async Task<MirrorLock> TakeAsync(IHeldNative native, string place, bool shared, Action? waiting, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(native);
        ArgumentException.ThrowIfNullOrWhiteSpace(place);

        cancellationToken.ThrowIfCancellationRequested();

        var path = System.IO.Path.Join(place, Name);
        SafeFileHandle file;

        using (var held = HeldDirectory.Hold(native, System.IO.Path.GetDirectoryName(place)!, place, make: true))
        {
            file = held.OpenLock(Name);
        }

        try
        {
            if (native.Lock(file, shared, wait: false, path))
            {
                return new MirrorLock(file, path, shared);
            }

            waiting?.Invoke();

            var taken = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread = new Thread(() =>
            {
                try
                {
                    native.Lock(file, shared, wait: true, path);
                    taken.TrySetResult();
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

            try
            {
                await taken.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // The wait goes on on its thread, which no token reaches: the file is closed once its call returns - the call
                // holds the handle open through it - so a hold it takes then is let go at once.
                file.Dispose();
                throw;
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

    /// <summary>Writes a stamp of its own in the file, as an exclusive holder lets go of a place it wrote, and answers it.</summary>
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
