using DssHarness.Core.Results;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// A wait for a lock the system keeps on an open file (<see cref="IHeldNative.Lock"/>), on a thread of its own, for as long as
/// others hold it: the system's own wait, which no token and no time of the tool's reaches, so whoever began it waits for
/// <see cref="Taken"/> as long as it will and then gives it up (<see cref="GiveUp"/>).
/// </summary>
internal sealed class LockWait
{
    private readonly IHeldNative _native;
    private readonly SafeFileHandle _file;
    private readonly string _path;
    private readonly TaskCompletionSource<bool> _taken = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private LockWait(IHeldNative native, SafeFileHandle file, string path) => (_native, _file, _path) = (native, file, path);

    /// <summary>Ends once the lock is held, the file its beginner's again; or as the system failed the wait.</summary>
    public Task<bool> Taken => _taken.Task;

    /// <summary>Begins to wait.</summary>
    /// <param name="native">How the file is acted on.</param>
    /// <param name="file">The file, open: this wait's until <see cref="Taken"/> ends.</param>
    /// <param name="shared">Whether to hold it beside other shared holds, or alone.</param>
    /// <param name="path">Its path, for a failure.</param>
    public static LockWait Begin(IHeldNative native, SafeFileHandle file, bool shared, string path)
    {
        var wait = new LockWait(native, file, path);

        new Thread(() => wait.Wait(shared))
        {
            IsBackground = true,
            Name = "dssharness file lock",
        }.Start();

        return wait;
    }

    private void Wait(bool shared)
    {
        try
        {
            _native.Lock(_file, shared, wait: true, _path);
        }
        catch (Exception ex)
        {
            if (!_taken.TrySetException(ex))
            {
                _file.Dispose();
            }

            return;
        }

        if (!_taken.TrySetResult(true))
        {
            MirrorLock.LetGo(_native, _file, _path);
        }
    }

    /// <summary>
    /// Gives the wait up: the file is its thread's from here, and a hold it takes is let go at once; where its call ended first,
    /// the hold it took is let go here, and a file it could not hold closed.
    /// </summary>
    public void GiveUp()
    {
        if (_taken.TrySetCanceled())
        {
            return;
        }

        if (_taken.Task.IsCompletedSuccessfully)
        {
            MirrorLock.LetGo(_native, _file, _path);
        }
        else
        {
            _file.Dispose();
        }
    }
}
