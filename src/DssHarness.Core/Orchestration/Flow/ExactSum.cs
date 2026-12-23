using System.Numerics;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// A sum of finite numbers held exactly, whatever their sizes and in whatever order they were added or taken away: each
/// number is held as a whole count of the smallest step a double holds (two to the power -1074), which every finite double
/// is exactly, so every sum of them is exact too, with no range. It is rounded to the nearest double, a tie to the even one,
/// once, where it is read (<see cref="Rounded"/>). The one rule a step's dollars and run time and the run's dollars are
/// summed by (<see cref="FlowStepEntries"/>, <see cref="FlowDollars"/>) - an attempt's, a part's and an advice's own
/// dollars too, as their turns are charged (<see cref="ExactCarry"/>) - so each is the same to the last bit however its
/// parts came, and the run's dollars are the sum of its steps' to the bit.
/// </summary>
internal readonly struct ExactSum : IEquatable<ExactSum>
{
    /// <summary>The bits of a double's fraction.</summary>
    private const int FractionBits = 52;

    /// <summary>The bits of a double's exponent, all set: an infinity's, past the largest finite double.</summary>
    private const long Infinite = 0x7FF0_0000_0000_0000L;

    /// <summary>The sum, in whole steps of two to the power -1074.</summary>
    private readonly BigInteger _steps;

    private ExactSum(BigInteger steps) => _steps = steps;

    /// <summary>
    /// <paramref name="number"/> held exactly. Only a finite number is: a price or an amount that is not one is refused where
    /// it is read (<see cref="Agents.AgentProviders"/>, <see cref="FlowStepAttempt.Problem"/>), a sum of costs that passes the
    /// largest double is refused where it is counted (<see cref="Agents.AgentPrices.Counted"/>), and a cost past a decimal's
    /// range where it is kept (<see cref="Agents.AgentPrices.InDecimal"/>) - no request's cost at prices the configuration
    /// accepts passes the largest double - so none reaches a sum.
    /// </summary>
    /// <param name="number">The number.</param>
    public static ExactSum Of(double number)
    {
        if (!double.IsFinite(number))
        {
            throw new ArgumentOutOfRangeException(nameof(number), number, "only a finite number is held exactly");
        }

        var bits = BitConverter.DoubleToInt64Bits(number);
        var exponent = (int)((bits >> FractionBits) & 0x7FF);
        var fraction = bits & ((1L << FractionBits) - 1);

        // A subnormal double is its fraction's count of the smallest step; a normal one its fraction with the leading one
        // set, that many steps moved up by its exponent past the first normal one.
        var steps = exponent == 0 ? new BigInteger(fraction) : new BigInteger(fraction | (1L << FractionBits)) << (exponent - 1);

        return new(bits < 0 ? -steps : steps);
    }

    /// <summary><paramref name="number"/> held exactly (<see cref="Of(double)"/>); nothing where it is null.</summary>
    /// <param name="number">The number, or null.</param>
    public static ExactSum Of(double? number) => number is { } held ? Of(held) : default;

    /// <summary>
    /// The sum rounded to the nearest double, a tie to the one whose last bit is even - the one rounding it ever takes; an
    /// infinity of its sign past the largest finite double, which the charge that made it refuses before any record holds
    /// it (<see cref="Agents.AgentPrices.Counted"/>).
    /// </summary>
    public double Rounded
    {
        get
        {
            var magnitude = BigInteger.Abs(_steps);
            var length = (int)magnitude.GetBitLength();
            long bits;

            if (length <= FractionBits + 1)
            {
                // Fifty-three bits or fewer are a double as they stand: a subnormal one, or the first normal exponent's.
                bits = (long)magnitude;
            }
            else
            {
                var shift = length - FractionBits - 1;
                var kept = magnitude >> shift;
                var rest = magnitude - (kept << shift);
                var half = BigInteger.One << (shift - 1);

                if (rest > half || (rest == half && !kept.IsEven))
                {
                    kept += 1;
                }

                // A double's bits are its exponent above its fraction, so a fraction rounded up past its fifty-three bits
                // carries into the exponent by the same sum; an exponent past the largest is an infinity.
                bits = shift >= 0x7FF ? Infinite : Math.Min(((long)shift << FractionBits) + (long)kept, Infinite);
            }

            return BitConverter.Int64BitsToDouble(_steps.Sign < 0 ? bits | long.MinValue : bits);
        }
    }

    /// <summary>The two sums added.</summary>
    /// <param name="one">One sum.</param>
    /// <param name="other">The other.</param>
    public static ExactSum operator +(ExactSum one, ExactSum other) => new(one._steps + other._steps);

    /// <summary><paramref name="other"/> taken from <paramref name="one"/>.</summary>
    /// <param name="one">One sum.</param>
    /// <param name="other">What is taken from it.</param>
    public static ExactSum operator -(ExactSum one, ExactSum other) => new(one._steps - other._steps);

    /// <summary>Whether the two sums are the same number.</summary>
    /// <param name="one">One sum.</param>
    /// <param name="other">The other.</param>
    public static bool operator ==(ExactSum one, ExactSum other) => one.Equals(other);

    /// <summary>Whether the two sums are different numbers.</summary>
    /// <param name="one">One sum.</param>
    /// <param name="other">The other.</param>
    public static bool operator !=(ExactSum one, ExactSum other) => !one.Equals(other);

    /// <summary>Whether <paramref name="other"/> is the same number.</summary>
    /// <param name="other">The other sum.</param>
    public bool Equals(ExactSum other) => _steps == other._steps;

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is ExactSum other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => _steps.GetHashCode();
}

/// <summary>
/// The exact sum carried beside a number a record holds rounded - an attempt's dollars, a part's, an advice's - as each turn
/// or advice is added to it, so the number is the exact sum of what was added, rounded once, never a running sum of doubles
/// each rounded as it was added. It stands only while the number it rounds to is the record's: a number read from a file, or
/// set another way, is held as it stands (<see cref="ExactSum.Of(double?)"/>). No part of the record's value: two records
/// that hold the same number are equal whatever sum is carried beside it, as a record read back from its file is equal to
/// the one written.
/// </summary>
internal readonly struct ExactCarry : IEquatable<ExactCarry>
{
    private readonly ExactSum _sum;
    private readonly bool _carried;

    private ExactCarry(ExactSum sum)
    {
        _sum = sum;
        _carried = true;
    }

    /// <summary><paramref name="sum"/>, carried beside the number it rounds to.</summary>
    /// <param name="sum">The exact sum.</param>
    public static ExactCarry Of(ExactSum sum) => new(sum);

    /// <summary>The exact sum behind <paramref name="number"/>: the one carried, where it rounds to it; the number itself otherwise.</summary>
    /// <param name="number">The number the record holds; null where it holds none.</param>
    public ExactSum Behind(double? number)
        => _carried && number is { } held && _sum.Rounded.Equals(held) ? _sum : ExactSum.Of(number);

    /// <summary>Always: a carried sum is no part of a record's value.</summary>
    /// <param name="one">One carry.</param>
    /// <param name="other">The other.</param>
    public static bool operator ==(ExactCarry one, ExactCarry other) => one.Equals(other);

    /// <summary>Never: a carried sum is no part of a record's value.</summary>
    /// <param name="one">One carry.</param>
    /// <param name="other">The other.</param>
    public static bool operator !=(ExactCarry one, ExactCarry other) => !one.Equals(other);

    /// <summary>Always true: a carried sum is no part of a record's value.</summary>
    /// <param name="other">The other carry.</param>
    public bool Equals(ExactCarry other) => true;

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is ExactCarry;

    /// <inheritdoc/>
    public override int GetHashCode() => 0;
}
