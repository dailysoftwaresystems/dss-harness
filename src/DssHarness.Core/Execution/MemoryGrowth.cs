namespace DssHarness.Core.Execution;

/// <summary>
/// Whether the memory a leg takes still grows, told by the most it held at each look: grown where that is a tenth more than was last told, and at rest once it
/// was not for the settle's least. A leg that grows again after a rest, as its tests do after its build, is told again.
/// </summary>
/// <remarks>What is told goes to the machine's record: a tenth more each time, so a leg writes it as many times as its memory has tenths of growth, and never at each look.</remarks>
/// <param name="least">How long it must not have grown to be at rest.</param>
internal sealed class MemoryGrowth(TimeSpan least)
{
    /// <summary>How many parts of what was last told it must take more by to have grown.</summary>
    private const int Parts = 10;

    private long _told;
    private TimeSpan _grew;
    private bool _rests;

    /// <summary>What the look at <paramref name="at"/> adds to what is told: the most the leg took so far, and whether it is at rest; <see langword="null"/> where it adds nothing.</summary>
    /// <param name="peak">The most the leg held at once so far, in bytes; 0 before it started anything.</param>
    /// <param name="at">When, by any clock that only goes on.</param>
    public (long Took, bool Rests)? Look(long peak, TimeSpan at)
    {
        if (peak > 0 && peak - _told >= Math.Max(1, _told / Parts))
        {
            (_told, _grew, _rests) = (peak, at, false);
            return (peak, false);
        }

        if (_told == 0 || _rests || at - _grew < least)
        {
            return null;
        }

        _rests = true;
        return (_told, true);
    }
}
