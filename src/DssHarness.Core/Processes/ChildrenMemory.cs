using System.ComponentModel;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Core.Processes;

/// <summary>
/// The most memory the children an operation starts for its work held at once, themselves and all they started: what one
/// leg's work takes, read beside the machine's own count, which says nothing of whose memory it is.
/// </summary>
/// <remarks>
/// <para>
/// On Windows the system keeps it: each bound child joins, beside the job the process holds for its life, a job of the
/// operation's own that ends nothing (<see cref="Containment.CountingJob"/>), whose peak commit is what was asked of the
/// machine at most, whenever it is read. On Linux and macOS nothing the system keeps is of a tree of processes no
/// container holds, so it is sampled: the trees of the children that run, added up at each <see cref="Peak"/>.
/// </para>
/// <para>
/// It flows with the operation that entered it, as <see cref="ProcessScope"/> does: legs run at once in one process, each in
/// a flow of its own, and what one enters never reaches another's.
/// </para>
/// </remarks>
public sealed class ChildrenMemory : IDisposable
{
    private static readonly AsyncLocal<ChildrenMemory?> Ambient = new();

    private readonly Lock _counting = new();
    private readonly Dictionary<int, int> _running = [];
    private readonly string _name = $"dssharness-counted-{Guid.NewGuid():N}";
    private SafeWaitHandle? _job;
    private bool _unmade;
    private bool _over;
    private long _peak;

    /// <summary>What counts the children the calling operation starts; <see langword="null"/> where nothing does.</summary>
    internal static ChildrenMemory? Current => Ambient.Value;

    /// <summary>Has the children the calling operation starts from here on counted by <paramref name="memory"/>, until the handle returned is disposed.</summary>
    /// <param name="memory">What counts them.</param>
    /// <returns>Puts back what counted them before.</returns>
    public static IDisposable Enter(ChildrenMemory memory)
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
                _peak = Math.Max(_peak, Containment.MemoryOfTrees(_running.Keys) ?? 0);
            }

            return _peak > 0 ? _peak : null;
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
