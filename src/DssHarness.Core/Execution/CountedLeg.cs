using DssHarness.Core.FileSystem;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Execution;

/// <summary>
/// The memory one admitted leg's processes take, counted while its work runs (<see cref="ChildrenMemory"/>): what its
/// machine still holds for it falls as it takes it (<see cref="MachineDispatchQueue.Took"/>), and the most it took is kept as
/// its work ends (<see cref="MachineDispatchQueue.KeepPeak"/>).
/// </summary>
internal sealed class CountedLeg : IDisposable
{
    /// <summary>How many parts of what is expected of a leg its claim falls by at least, each time it is written: a leg that grows writes the machine's record as many times at most, never at each look.</summary>
    private const int Parts = 10;

    private readonly MachineDispatchQueue _slots;
    private readonly SlotPlace _place;
    private readonly long? _expected;
    private readonly ChildrenMemory _memory = new();
    private readonly IDisposable _entered;
    private readonly CancellationTokenSource _over = new();
    private readonly Task _looking;
    private long _told;

    /// <summary>Counts what the calling operation starts from here on.</summary>
    /// <param name="slots">The slots the leg is recorded in.</param>
    /// <param name="place">Its place.</param>
    /// <param name="expected">What it is expected to take at most, in bytes; null where no run of it is kept.</param>
    public CountedLeg(MachineDispatchQueue slots, SlotPlace place, long? expected)
    {
        (_slots, _place, _expected) = (slots, place, expected);
        _entered = ChildrenMemory.Enter(_memory);
        _looking = Task.Run(LookAsync);
    }

    /// <summary>Whether the leg's work ran to its end and passed: one that did not may have taken less than its work does.</summary>
    public bool Whole { get; set; }

    /// <summary>Looks once at what the leg took, and gives up as much of what it claimed.</summary>
    internal void Look()
    {
        // What it takes past what was expected is in the reading already, and was claimed by nothing.
        if (_memory.Peak() is not { } peak || _expected is not { } expected || _told >= expected)
        {
            return;
        }

        var took = Math.Min(peak, expected);

        if (took == expected || took - _told >= Math.Max(1, expected / Parts))
        {
            _slots.Took(_place, took);
            _told = took;
        }
    }

    /// <summary>Ends the counting, and keeps the most the leg took, saying so where it took more than its runs before.</summary>
    public void Dispose()
    {
        _entered.Dispose();
        _over.Cancel();
        _looking.GetAwaiter().GetResult();
        _over.Dispose();

        var peak = _memory.Peak();

        _memory.Dispose();

        if (peak is { } took)
        {
            _slots.KeepPeak(_place, took, Whole, _expected);
        }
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
                Look();
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex))
            {
                // Its claim stands as it was, which holds the machine to more than the leg needs and never to less.
            }
        }
    }
}
