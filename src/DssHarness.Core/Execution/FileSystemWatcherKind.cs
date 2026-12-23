using DssHarness.Core.Results;

namespace DssHarness.Core.Execution;

/// <summary>
/// Watches through .NET's own watcher: one for a tree, of its root all the way down, since each watcher is a handle, a
/// buffer and a thread - on Linux an inotify instance besides - whatever it covers. What it hears is kept only where it
/// names an input or a directory above one, and an overflow of its buffer - a build below the root writing faster than
/// it is read - is read again from the inputs themselves (<see cref="IWatchSink.Overflowed"/>). Windows and macOS watch
/// through it, and Linux where inotify cannot be called directly.
/// </summary>
public sealed class FileSystemWatcherKind : IWatchKind
{
    /// <summary>
    /// The largest buffer the operating system accepts. Events arrive faster than they can be read
    /// during a build, and a buffer that overflows loses them silently, which this exists to avoid.
    /// </summary>
    private const int BufferBytes = 64 * 1024;

    private readonly Func<WatchTarget, IWatchSink, IDisposable> _watch;

    /// <summary>Watches through the runtime's own watcher.</summary>
    /// <param name="fsEvents">
    /// Whether the runtime watches through macOS's FSEvents, which says events were dropped by an <see cref="IOException"/>
    /// of its own - the only error it raises once a watch has started - rather than the
    /// <see cref="InternalBufferOverflowException"/> it raises elsewhere.
    /// </param>
    internal FileSystemWatcherKind(bool fsEvents = false)
        : this((target, sink) => Watch(target, sink, fsEvents))
    {
    }

    /// <summary>Watches through what <paramref name="watch"/> makes.</summary>
    /// <param name="watch">Makes the one watcher of a directory, started; the runtime's own unless a test says otherwise.</param>
    internal FileSystemWatcherKind(Func<WatchTarget, IWatchSink, IDisposable> watch)
    {
        _watch = watch;
    }

    /// <inheritdoc/>
    public bool WatchesTheRootWhole => true;

    /// <inheritdoc/>
    IDisposable IWatchKind.Start(IReadOnlyList<WatchTarget> targets, IWatchSink sink) => Start(targets, sink);

    /// <inheritdoc cref="IWatchKind.Start"/>
    internal IDisposable Start(IReadOnlyList<WatchTarget> targets, IWatchSink sink)
    {
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(sink);

        var watchers = new List<IDisposable>(targets.Count);
        var started = false;

        try
        {
            foreach (var target in targets)
            {
                watchers.Add(_watch(target, sink));
            }

            started = true;
            return new Watching(watchers);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is ArgumentException or PlatformNotSupportedException)
        {
            // A machine that cannot watch this tree - one out of inotify instances, say - is told of before the work, in
            // the system's own words.
            throw InputsUnwatchedException.BySystem(ex);
        }
        finally
        {
            // Whatever stopped it: the watchers already made are let go before the failure leaves, so a watch that
            // could not start holds no handle, no buffer and no thread, and nobody is left to dispose of them.
            if (!started)
            {
                Release(watchers);
            }
        }
    }

    /// <summary>
    /// <paramref name="watcher"/>, its events handed on to <paramref name="sink"/>, started by <paramref name="start"/>:
    /// each entry made, removed or renamed - a directory's as well as a file's, since the inputs below a directory that
    /// went are gone with it - by name, under each name of a rename the runtime gives, and each written to as written.
    /// </summary>
    /// <remarks>
    /// An error the watcher raises while it starts refuses the start: .NET raises one on the starting thread, and returns,
    /// where the system will not watch the directory - on Linux, an inotify watch it could not add - so a start that
    /// handed it on as a watch lost would return as though it had started, the work would run, and the leg would be
    /// called unmeasured only once it was done, the watcher holding what it took all the while. One raised once the
    /// watcher has started loses the span, as it always did.
    /// </remarks>
    /// <param name="watcher">The watcher, not yet started.</param>
    /// <param name="sink">Told of what it hears.</param>
    /// <param name="start">Starts it: the runtime's own enables its events.</param>
    /// <param name="fsEvents">Whether the runtime watches through macOS's FSEvents, as <see cref="FileSystemWatcherKind(bool)"/> says.</param>
    /// <exception cref="InputsUnwatchedException">It raised an error while it started: it is let go first.</exception>
    internal static FileSystemWatcher Started(FileSystemWatcher watcher, IWatchSink sink, Action<FileSystemWatcher> start, bool fsEvents = false)
    {
        ArgumentNullException.ThrowIfNull(watcher);
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentNullException.ThrowIfNull(start);

        var gate = new Lock();
        var starting = true;
        Exception? refusal = null;

        try
        {
            watcher.Changed += (_, e) => sink.Written(e.FullPath);
            watcher.Created += (_, e) => sink.Named(e.FullPath);
            watcher.Deleted += (_, e) => sink.Named(e.FullPath);

            watcher.Renamed += (_, e) =>
            {
                // Both names, because a rename is a change to what left and to what arrived - each the runtime names. On
                // Windows a rename whose two halves the system reports in two reads of its buffer is raised as two
                // renames, the first naming only what left and the second only what arrived, and the path of the half it
                // does not name is the watched directory itself: told on, that is the tree's root going and arriving, which
                // takes every input with it. Measured: a .NET restore writing its files by renaming them into place, below
                // build/, had a tree whose every tracked file was untouched reported as 2195 inputs moving, on every build.
                // The half not named here is named by the rename raised for it, so nothing is lost.
                if (!string.IsNullOrEmpty(e.OldName))
                {
                    sink.Named(e.OldFullPath);
                }

                if (!string.IsNullOrEmpty(e.Name))
                {
                    sink.Named(e.FullPath);
                }
            };

            watcher.Error += (_, e) =>
            {
                lock (gate)
                {
                    if (starting)
                    {
                        refusal ??= e.GetException();
                        return;
                    }
                }

                // Events dropped while the watch goes on are read again from the inputs; any other error is the watch lost.
                var error = e.GetException();

                if (Overflow(error, fsEvents))
                {
                    sink.Overflowed(error.Message);
                }
                else
                {
                    sink.Lost(error.Message);
                }
            };

            start(watcher);

            lock (gate)
            {
                starting = false;
            }

            return refusal is null ? watcher : throw InputsUnwatchedException.BySystem(refusal);
        }
        catch
        {
            watcher.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Whether <paramref name="error"/>, raised by a watcher that has started, says events were dropped while the watch goes
    /// on: the runtime's buffer overflowing - or, through FSEvents, the one error it raises once started, its word that
    /// a tree must be scanned again.
    /// </summary>
    /// <param name="error">What the watcher raised.</param>
    /// <param name="fsEvents">Whether the runtime watches through macOS's FSEvents.</param>
    internal static bool Overflow(Exception error, bool fsEvents)
        => error is InternalBufferOverflowException || (fsEvents && error.GetType() == typeof(IOException));

    /// <summary>
    /// The runtime's watcher over <paramref name="target"/>'s directory, started: for every entry in it, or, where only
    /// names are wanted, for the directories in it alone.
    /// </summary>
    private static FileSystemWatcher Watch(WatchTarget target, IWatchSink sink, bool fsEvents)
        => Started(
            new FileSystemWatcher(target.Directory)
            {
                IncludeSubdirectories = target.Depth == WatchDepth.AllTheWayDown,
                InternalBufferSize = BufferBytes,
                NotifyFilter = target.Depth == WatchDepth.NamesOnly
                    ? NotifyFilters.DirectoryName
                    : NotifyFilters.FileName
                        | NotifyFilters.DirectoryName
                        | NotifyFilters.LastWrite
                        | NotifyFilters.Size
                        | NotifyFilters.CreationTime,
            },
            sink,
            watcher => watcher.EnableRaisingEvents = true,
            fsEvents);

    private static void Release(IEnumerable<IDisposable> watchers)
    {
        foreach (var watcher in watchers)
        {
            try
            {
                watcher.Dispose();
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is ObjectDisposedException)
            {
                // Already gone, or the platform tore the watch down first, or aborted its end; whichever it is nothing is
                // lost, because what it heard was handed on as it was heard, and the rest are let go of all the same.
            }
        }
    }

    /// <summary>The watchers of one start, let go together.</summary>
    private sealed class Watching(IReadOnlyList<IDisposable> watchers) : IDisposable
    {
        public void Dispose() => Release(watchers);
    }
}
