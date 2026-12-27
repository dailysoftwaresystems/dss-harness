using System.Collections.Concurrent;
using DssHarness.Core.Execution;

namespace DssHarness.Tests;

/// <summary>
/// A kind of watch that watches nothing. It keeps what it was asked to watch and whom to tell, so a test tells the watch
/// what a platform would, at the moment it chooses - and it refuses to start where the test says so, as a machine that
/// cannot watch does.
/// </summary>
/// <param name="refusal">What starting raises, or nothing for a kind that starts.</param>
/// <param name="wholeRoot">Whether it watches a tree through one watch of its root, as .NET's watcher does, rather than a watch a directory, as inotify's hub does.</param>
internal sealed class ScriptedWatchKind(InputsUnwatchedException? refusal = null, bool wholeRoot = false) : IWatchKind
{
    /// <summary>What a machine that will not watch says, in a system's own words.</summary>
    public const string SystemsWords = "The configured user limit (128) on the number of inotify instances has been reached.";

    /// <summary>A kind that refuses every start as a machine out of what watching takes does.</summary>
    public static ScriptedWatchKind Refusing() => new(InputsUnwatchedException.BySystem(new IOException(SystemsWords)));

    /// <summary>What a span refused by <see cref="Refusing"/> says, whole.</summary>
    public static string Refused => InputsUnwatchedException.Opening + SystemsWords;

    /// <inheritdoc/>
    public bool WatchesTheRootWhole => wholeRoot;

    /// <summary>The directories the last start was asked to watch, as it was asked.</summary>
    public IReadOnlyList<WatchTarget>? Targets { get; private set; }

    /// <summary>Whom the last start was to tell.</summary>
    public IWatchSink? Sink { get; private set; }

    /// <summary>How many times it was asked to start.</summary>
    public int Starts { get; private set; }

    /// <summary>How many of the watches it started were stopped.</summary>
    public int Stops { get; private set; }

    public IDisposable Start(IReadOnlyList<WatchTarget> targets, IWatchSink sink)
    {
        Starts++;

        if (refusal is not null)
        {
            throw refusal;
        }

        Targets = targets;
        Sink = sink;

        return new Stop(this);
    }

    private sealed class Stop(ScriptedWatchKind kind) : IDisposable
    {
        public void Dispose() => kind.Stops++;
    }
}

/// <summary>This machine's own kind of watch, <paramref name="inner"/>, for a test to wait until what it watches for has been told of a path.</summary>
internal sealed class HeardWatchKind(IWatchKind inner) : IWatchKind
{
    private readonly ConcurrentDictionary<string, bool> _told = new(StringComparer.Ordinal);

    /// <inheritdoc/>
    public bool WatchesTheRootWhole => inner.WatchesTheRootWhole;

    /// <inheritdoc/>
    public IDisposable Start(IReadOnlyList<WatchTarget> targets, IWatchSink sink) => inner.Start(targets, new Telling(sink, _told));

    /// <summary>Waits until who started the watch has been told that <paramref name="path"/> was written to, arrived or went.</summary>
    public Task ToldAsync(string path, CancellationToken cancellationToken)
        => TestWaits.UntilAsync(() => _told.ContainsKey(Path.GetFullPath(path)), cancellationToken, seen: () => $"told of: {string.Join(", ", _told.Keys)}");

    /// <summary>Tells <paramref name="to"/> first, and keeps what it was told of after.</summary>
    private sealed class Telling(IWatchSink to, ConcurrentDictionary<string, bool> told) : IWatchSink
    {
        public void Written(string fullPath)
        {
            to.Written(fullPath);
            told[Path.GetFullPath(fullPath)] = true;
        }

        public void Named(string fullPath)
        {
            to.Named(fullPath);
            told[Path.GetFullPath(fullPath)] = true;
        }

        public void Lost(string why) => to.Lost(why);

        public void Overflowed(string why) => to.Overflowed(why);
    }
}

/// <summary>Keeps what a kind of watch tells, in the order it was told, for a test of a real one to wait on.</summary>
internal sealed class RecordingWatchSink : IWatchSink
{
    /// <summary>How <see cref="Heard"/> says an entry was written to.</summary>
    public const string WasWritten = "written";

    /// <summary>How <see cref="Heard"/> says an entry arrived, went or was renamed.</summary>
    public const string WasNamed = "named";

    /// <summary>How <see cref="Heard"/> says the watch was lost.</summary>
    public const string WasLost = "lost";

    /// <summary>How <see cref="Heard"/> says events were lost to an overflow, the watch going on.</summary>
    public const string WasOverflowed = "overflowed";

    private readonly ConcurrentQueue<(string What, string Path)> _heard = new();

    /// <summary>Everything told so far: what happened, and to which path - or why, for a watch lost.</summary>
    public IReadOnlyList<(string What, string Path)> Heard => [.. _heard];

    public void Written(string fullPath) => _heard.Enqueue((WasWritten, fullPath));

    public void Named(string fullPath) => _heard.Enqueue((WasNamed, fullPath));

    public void Lost(string why) => _heard.Enqueue((WasLost, why));

    public void Overflowed(string why) => _heard.Enqueue((WasOverflowed, why));

    /// <summary>
    /// Waits until the sink has been told <paramref name="what"/> of <paramref name="path"/>. File system notifications
    /// are delivered by the operating system when it gets to them, so the wait is generous and its failure is a real one.
    /// </summary>
    public Task WaitForAsync(string what, string path, CancellationToken cancellationToken)
        => TestWaits.UntilAsync(
            () => _heard.Contains((what, path)),
            cancellationToken,
            seen: () => $"The watch was never told '{path}' was {what}. It was told: {string.Join("; ", _heard.Select(heard => $"{heard.What} {heard.Path}"))}");
}
