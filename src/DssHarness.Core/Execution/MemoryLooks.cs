using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Execution;

/// <summary>
/// Counts what the calling operation starts from here on (<see cref="ChildrenTake"/>), and looks at it while it runs: the one way a leg's memory is counted, whether
/// its machine's record is told of it by this process (<see cref="CountedLeg"/>) or by the one that dispatched the leg (<see cref="ToldMemory"/>).
/// </summary>
internal sealed class MemoryLooks : IDisposable
{
    private readonly ChildrenTake _memory = new();
    private readonly IDisposable _entered;
    private readonly CancellationTokenSource _over = new();
    private readonly Action<long?> _look;
    private readonly Task _looking;

    /// <summary>Counts from here on.</summary>
    /// <param name="look">Told at each look the most it held at once so far, in bytes; null while it started nothing, or nothing of it could be read.</param>
    public MemoryLooks(Action<long?> look)
    {
        _look = look;
        _entered = ChildrenTake.Enter(_memory);
        _looking = Task.Run(LookAsync);
    }

    /// <summary>The most it held at once so far, in bytes.</summary>
    public long? Peak() => _memory.Peak();

    /// <summary>Ends the looks, and answers the most it held at once.</summary>
    public long? End()
    {
        _entered.Dispose();
        _over.Cancel();
        _looking.GetAwaiter().GetResult();

        return _memory.Peak();
    }

    /// <summary>Gives the count back, its looks ended (<see cref="End"/>).</summary>
    public void Dispose()
    {
        _over.Dispose();
        _memory.Dispose();
    }

    private async Task LookAsync()
    {
        while (!_over.IsCancellationRequested)
        {
            await Task.Delay(LegAdmission.LooksEvery, TimeProvider.System, _over.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

            if (_over.IsCancellationRequested)
            {
                return;
            }

            try
            {
                _look(_memory.Peak());
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex))
            {
                // What was last told of it stands, which holds the machine to more than the leg needs and never to less.
            }
        }
    }
}
