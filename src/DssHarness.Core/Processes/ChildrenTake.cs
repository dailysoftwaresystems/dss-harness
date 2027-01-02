using System.ComponentModel;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Core.Processes;

/// <summary>
/// What the children an operation starts for its work take, themselves and all they started: the most memory they held at
/// once, which is what one leg's work takes, read beside the machine's own count, which says nothing of whose memory it is;
/// and the processors' time they used, which tells a program that works from one that waits.
/// </summary>
/// <remarks>
/// <para>
/// On Windows the system keeps it: each bound or contained child joins, beside the job that holds it, a job of the
/// operation's own that ends nothing (<see cref="Containment.CountingJob"/>), whose peak commit is what was asked of the
/// machine at most, whenever it is read. On Linux and macOS nothing the system keeps is of a tree of processes no
/// container holds, so it is sampled: the trees of the children that run, added up at each <see cref="Peak"/>.
/// </para>
/// <para>
/// It flows with the operation that entered it, as <see cref="ProcessScope"/> does: legs run at once in one process, each in
/// a flow of its own, and what one enters never reaches another's.
/// </para>
/// </remarks>
public sealed class ChildrenTake : IDisposable
{
    private static readonly AsyncLocal<ChildrenTake?> Ambient = new();

    private readonly Lock _counting = new();
    private readonly Dictionary<int, int> _running = [];
    private readonly string _name = $"dssharness-counted-{Guid.NewGuid():N}";
    private SafeWaitHandle? _job;
    private bool _unmade;
    private bool _over;
    private long _peak;

    /// <summary>Why what this machine's processes take cannot be read, as this one's own is read now; <see langword="null"/> where it can.</summary>
    public static string? Unread()
        => Containment.OwnMemoryReads() ? null : "the memory of its processes could not be read";

    /// <summary>What counts the children the calling operation starts; <see langword="null"/> where nothing does.</summary>
    internal static ChildrenTake? Current => Ambient.Value;

    /// <summary>Has the children the calling operation starts from here on counted by <paramref name="memory"/>, until the handle returned is disposed.</summary>
    /// <param name="memory">What counts them.</param>
    /// <returns>Puts back what counted them before.</returns>
    public static IDisposable Enter(ChildrenTake memory)
    {
        ArgumentNullException.ThrowIfNull(memory);

        var before = Ambient.Value;
        Ambient.Value = memory;

        return new Left(() => Ambient.Value = before);
    }

    /// <summary>
    /// The name of the job a bound child joins to be counted, on Windows, made as it is first asked for;
    /// <see langword="null"/> where it could not be made, and once the counting is over: the child then runs uncounted.
    /// </summary>
    internal string? Job()
    {
        lock (_counting)
        {
            if (_over || _unmade)
            {
                return null;
            }

            try
            {
                _job ??= Containment.CountingJob(_name);
            }
            catch (Win32Exception)
            {
                _unmade = true;
            }

            return _unmade ? null : _name;
        }
    }

    /// <summary>Counts the child <paramref name="id"/> names, with all it starts, until the handle returned is disposed, on Linux and macOS.</summary>
    /// <param name="id">The child, which stands: an id is another process's once it has gone.</param>
    internal IDisposable Counts(int id)
    {
        lock (_counting)
        {
            _running[id] = _running.GetValueOrDefault(id) + 1;
        }

        return new Left(() =>
        {
            lock (_counting)
            {
                if (--_running[id] == 0)
                {
                    _ = _running.Remove(id);
                }
            }
        });
    }

    /// <summary>
    /// The most the children held at once as far as is known now, in bytes - on Linux and macOS of the looks made so far,
    /// this one among them -; <see langword="null"/> while none was counted.
    /// </summary>
    public long? Peak()
    {
        lock (_counting)
        {
            if (_job is { IsClosed: false } job)
            {
                _peak = Math.Max(_peak, Containment.PeakOf(job) ?? 0);
            }
            else if (_running.Count > 0)
            {
                _peak = Math.Max(_peak, Containment.MemoryOfTrees(_running.Keys, StartedBy() ?? Nothing));
            }

            return _peak > 0 ? _peak : null;
        }
    }

    /// <summary>
    /// The processors' time the children used as far as is known now: on Windows of every one there was, on Linux and macOS
    /// of those that run and what they started; <see langword="null"/> while none is counted, or where the system will not say.
    /// </summary>
    public TimeSpan? Worked()
    {
        lock (_counting)
        {
            return _job is { IsClosed: false } job ? Containment.WorkedIn(job)
                : _running.Count > 0 ? Containment.WorkedByTrees(_running.Keys, StartedBy() ?? Nothing)
                : null;
        }
    }

    private static readonly TimeSpan TableStands = TimeSpan.FromMilliseconds(500);
    private static readonly ILookup<int, int> Nothing = Array.Empty<int>().ToLookup(id => id);
    private static readonly Lock Reading = new();
    private static (ILookup<int, int>? Children, long At)? _table;

    /// <summary>
    /// What each process of this machine started, read once for every count of this process that looks within half a second: a sweep's arms at once each look each second, and
    /// would each read the whole table. A child started since is counted at the next look; a leader, whose id is known, at once.
    /// </summary>
    private static ILookup<int, int>? StartedBy()
    {
        lock (Reading)
        {
            if (_table is not { } table || TimeProvider.System.GetElapsedTime(table.At) >= TableStands)
            {
                _table = table = (Containment.ChildrenByParent(), TimeProvider.System.GetTimestamp());
            }

            return table.Children;
        }
    }

    /// <summary>Ends the counting; what the children still running go on with is not touched.</summary>
    public void Dispose()
    {
        lock (_counting)
        {
            _over = true;
            _job?.Dispose();
        }
    }

    /// <summary>Does what ends something, once.</summary>
    private sealed class Left(Action leave) : IDisposable
    {
        private Action? _leave = leave;

        public void Dispose() => Interlocked.Exchange(ref _leave, null)?.Invoke();
    }
}
