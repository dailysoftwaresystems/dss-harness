using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Execution;

/// <summary>
/// The memory one admitted leg's processes take, counted while its work runs - by this process where it runs the work (<see cref="MemoryLooks"/>), else by the one a
/// WSL distribution runs it with, whose notes this one hears (<see cref="Hears"/>): what its
/// machine still holds for it falls as it takes it (<see cref="MachineDispatchQueue.Took"/>), and the most it took is kept as
/// its work ends (<see cref="MachineDispatchQueue.KeepPeak"/>).
/// </summary>
/// <remarks>
/// What is claimed for the leg stands as it was last told till the leg gives its slot back, however its work or what tells of it ended: a row of a leg that holds no
/// slot, or whose process is gone, counts for nothing.
/// </remarks>
internal sealed class CountedLeg : IDisposable
{
    /// <summary>How many parts of what is expected of a leg its claim falls by at least, each time it is written: a leg that grows writes the machine's record as many times at most, never at each look.</summary>
    private const int Parts = 10;

    private readonly MachineDispatchQueue _slots;
    private readonly SlotPlace _place;
    private readonly PeakWeight? _expected;
    private readonly MemoryGrowth? _growth;
    private readonly long _began = TimeProvider.System.GetTimestamp();
    private readonly MemoryLooks? _looks;
    private readonly Lock _hearing = new();
    private long _told;
    private long _heard;
    private bool _heardItsEnd;
    private bool _over;

    /// <summary>Counts what the calling operation starts from here on, or hears what another process counts.</summary>
    /// <param name="slots">The slots the leg is recorded in.</param>
    /// <param name="place">Its place.</param>
    /// <param name="expected">What it is expected to take at most; null where nothing says.</param>
    /// <param name="settleLeast">How long its memory must not have grown to be at rest, where no run of its own work says what it takes.</param>
    /// <param name="hears">Whether another process counts it, and tells this one (<see cref="Hears"/>).</param>
    public CountedLeg(MachineDispatchQueue slots, SlotPlace place, PeakWeight? expected, TimeSpan settleLeast, bool hears = false)
    {
        (_slots, _place, _expected, RestsAfter) = (slots, place, expected, settleLeast);
        _growth = expected is { Guess: false } ? null : new MemoryGrowth(settleLeast);
        _looks = hears ? null : new MemoryLooks(Look);
    }

    /// <summary>How long its memory must not have grown to be at rest: what the process that counts it is told.</summary>
    public TimeSpan RestsAfter { get; }

    /// <summary>Whether the leg's work ran to its end, its tests red or not (<see cref="LegEntry.RanToItsEnd"/>): one that did not may have taken less than its work does.</summary>
    public bool Whole { get; set; }

    /// <summary>
    /// Takes what the process that runs the leg's work tells of its memory. Each note stands for itself: a start of the work made again there begins anew, and holds less
    /// than the one before it did.
    /// </summary>
    /// <param name="note">What it tells.</param>
    public void Hears(MemoryNote note)
    {
        lock (_hearing)
        {
            if (_over)
            {
                return;
            }

            (_heard, _heardItsEnd) = (Math.Max(_heard, note.Took), note.Ended);

            // Its end gives nothing up: the slot it holds is given back by the leg, and its claim with it.
            if (note.Ended)
            {
                return;
            }

            try
            {
                _slots.Took(_place, _expected is { Guess: false, Bytes: var known } ? Math.Min(note.Took, known) : note.Took, note.Rests);
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex))
            {
                // Its claim stands as it was, which holds the machine to more than the leg needs and never to less.
            }
        }
    }

    /// <summary>Looks at what the leg took, and gives up as much of what it claimed; of one no run of its own says what it takes, says whether it still grows.</summary>
    /// <param name="peak">The most it held at once so far.</param>
    private void Look(long? peak)
    {
        if (_growth is not null)
        {
            if (_growth.Look(peak ?? 0, TimeProvider.System.GetElapsedTime(_began)) is (var grown, var rests))
            {
                _slots.Took(_place, grown, rests);
            }

            return;
        }

        // What it takes past what was expected is in the reading already, and was claimed by nothing.
        if (peak is not { } holds || _expected is not { Bytes: var expected } || _told >= expected)
        {
            return;
        }

        var took = Math.Min(holds, expected);

        if (took == expected || took - _told >= Math.Max(1, expected / Parts))
        {
            _slots.Took(_place, took);
            _told = took;
        }
    }

    /// <summary>Ends the counting, and keeps the most the leg took, saying so where it took more than its runs before.</summary>
    public void Dispose()
    {
        long? peak;
        bool whole;

        if (_looks is { } looks)
        {
            using (looks)
            {
                (peak, whole) = (looks.End(), Whole);
            }
        }
        else
        {
            lock (_hearing)
            {
                // One whose last word never came may have taken more after what was heard of it.
                (_over, peak, whole) = (true, _heard > 0 ? _heard : null, Whole && _heardItsEnd);
            }
        }

        if (peak is { } took)
        {
            _slots.KeepPeak(_place, took, whole, _expected is { Guess: false } known ? known.Bytes : null);
        }
    }
}
