using System.Runtime.ExceptionServices;

namespace DssHarness.Tests;

/// <summary>
/// Work a test runs on a thread of its own - a stack of a size it chooses, a holder another thread must find holding, a
/// watcher beside the work - and the one way a test starts such a thread: what the work throws is kept, and thrown again, as
/// it was thrown, on the thread that joins it. Left on a thread nothing watches, an exception ends the whole test process,
/// and every row it was running fails with it, not the one whose work threw.
/// </summary>
internal sealed class TestThread
{
    private readonly Thread _thread;
    private ExceptionDispatchInfo? _thrown;

    private TestThread(Action work, int maxStackSize)
    {
        _thread = new Thread(
            () =>
            {
                try
                {
                    work();
                }
                catch (Exception ex)
                {
                    _thrown = ExceptionDispatchInfo.Capture(ex);
                }
            },
            maxStackSize);
    }

    /// <summary>Starts <paramref name="work"/> on a thread of its own.</summary>
    /// <param name="work">The work.</param>
    /// <param name="maxStackSize">The thread's stack, in bytes; 0 for the system's default.</param>
    /// <param name="name">The thread's name, if it is given one.</param>
    /// <param name="background">Whether the thread is one that does not keep the process alive.</param>
    /// <param name="priority">The thread's priority.</param>
    internal static TestThread Start(Action work, int maxStackSize = 0, string? name = null, bool background = false, ThreadPriority priority = ThreadPriority.Normal)
    {
        ArgumentNullException.ThrowIfNull(work);

        var started = new TestThread(work, maxStackSize);
        started._thread.IsBackground = background;
        started._thread.Priority = priority;

        if (name is not null)
        {
            started._thread.Name = name;
        }

        started._thread.Start();
        return started;
    }

    /// <summary>What <paramref name="work"/> answers, run on a thread of its own and waited for; what it throws is thrown here, as it was thrown.</summary>
    /// <param name="work">The work.</param>
    /// <param name="maxStackSize">The thread's stack, in bytes; 0 for the system's default.</param>
    internal static T Run<T>(Func<T> work, int maxStackSize = 0)
    {
        ArgumentNullException.ThrowIfNull(work);

        var answer = default(T);
        Start(() => answer = work(), maxStackSize).Join();

        return answer!;
    }

    /// <summary>Waits for the thread to end, and throws what its work threw, the first time a join sees it.</summary>
    internal void Join()
    {
        _thread.Join();
        Raise();
    }

    /// <summary>
    /// Waits for the thread to end for <paramref name="timeout"/> at most; once it has, throws what its work threw, the first
    /// time a join sees it.
    /// </summary>
    /// <param name="timeout">How long to wait; <see cref="Timeout.InfiniteTimeSpan"/> for as long as the thread runs.</param>
    /// <returns>Whether the thread ended.</returns>
    internal bool Join(TimeSpan timeout)
    {
        if (!_thread.Join(timeout))
        {
            return false;
        }

        Raise();
        return true;
    }

    private void Raise() => Interlocked.Exchange(ref _thrown, null)?.Throw();
}
