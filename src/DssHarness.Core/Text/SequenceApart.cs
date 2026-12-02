namespace DssHarness.Core.Text;

/// <summary>
/// Which of the changes one sequence makes of another are proved to stand apart from everything a third makes of it: the
/// one rule of whether a change may be another's too. Nothing is said to stand apart that is not proved to: where both
/// changed one place, alike or not, or two places with nothing unchanged between them, nothing that was changed there does.
/// </summary>
/// <remarks>
/// <para>
/// The three are laid beside each other by the items that occur exactly once in each of them, in one order in all three:
/// an item that recurs, or that moved, says nothing of which place of one is which place of another. The items between
/// two of those are one place of all three. What was changed of a place stands apart where the third sequence holds that
/// place as it was, item for item, and where it holds nowhere an item that the change made new - one the sequence that
/// was changed never held - for that may be the same change, made at another place. An item that only parts places parts
/// them between those, where it lies between the same two in all three, so it never takes the place of one of them, which
/// would then read as moved.
/// </para>
/// <para>
/// The items are numbered once and everything after compares numbers, so sequences of any length take time linear in
/// them, but for the order of the items that occur once, which takes k log k of how many there are. No diff is made, no
/// bound is set, and no depth is recursed through.
/// </para>
/// </remarks>
public sealed class SequenceApart
{
    /// <summary>What <see cref="At"/> says of an item that does not occur.</summary>
    private const int Nowhere = -1;

    /// <summary>What <see cref="At"/> says of an item that occurs more than once.</summary>
    private const int Often = -2;

    /// <summary>The place of an item that parts two places: none.</summary>
    private const int Parts = -1;

    private readonly int[] _before;
    private readonly int[] _after;
    private readonly List<bool> _apart = [];

    private SequenceApart(int[] before, int[] after) => (_before, _after) = (before, after);

    /// <summary>Whether one change at least stands apart.</summary>
    public bool Any { get; private set; }

    /// <summary>Whether every change stands apart; so it is where nothing was changed.</summary>
    public bool All { get; private set; } = true;

    /// <summary>Which changes <paramref name="after"/> makes of <paramref name="before"/> stand apart from all <paramref name="other"/> makes of it.</summary>
    /// <typeparam name="T">The items' type, whose own equality is theirs.</typeparam>
    /// <param name="before">What both were made of.</param>
    /// <param name="after">What the changes made of it.</param>
    /// <param name="other">What another made of it.</param>
    /// <param name="onlyParts">
    /// Which items only part places, where they can, and are themselves in none: added, taken out or moved, they are no
    /// change. No item is where it is null.
    /// </param>
    public static SequenceApart Of<T>(IReadOnlyList<T> before, IReadOnlyList<T> after, IReadOnlyList<T> other, Predicate<T>? onlyParts = null)
        where T : notnull
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        ArgumentNullException.ThrowIfNull(other);

        var numbers = new Dictionary<T, int>();
        var counts = new List<bool>();

        int[] Numbered(IReadOnlyList<T> items)
        {
            var numbered = new int[items.Count];

            for (var index = 0; index < numbered.Length; index++)
            {
                var item = items[index];

                if (!numbers.TryGetValue(item, out var number))
                {
                    numbers.Add(item, number = counts.Count);
                    counts.Add(onlyParts is null || !onlyParts(item));
                }

                numbered[index] = number;
            }

            return numbered;
        }

        var (was, made, others) = (Numbered(before), Numbered(after), Numbered(other));
        var (wasAt, madeAt, othersAt) = (At(was, counts.Count), At(made, counts.Count), At(others, counts.Count));

        List<int> Parting(Predicate<int> may)
            => Ordered(Ordered([.. was.Where(item => wasAt[item] >= 0 && madeAt[item] >= 0 && othersAt[item] >= 0 && may(item))], madeAt), othersAt);

        var parting = Parting(item => counts[item]);

        if (onlyParts is not null)
        {
            var (wasAfter, madeAfter, othersAfter) = (After(was, parting, counts.Count), After(made, parting, counts.Count), After(others, parting, counts.Count));
            var counting = parting.ToHashSet();

            parting = Parting(item => counting.Contains(item) || (!counts[item] && wasAfter[item] == madeAfter[item] && wasAfter[item] == othersAfter[item]));
        }

        var apart = new SequenceApart(new int[was.Length], new int[made.Length]);
        var (wasFrom, madeFrom, othersFrom) = (0, 0, 0);

        for (var place = 0; place <= parting.Count; place++)
        {
            var parts = place < parting.Count;
            var (wasTo, madeTo, othersTo) = parts ? (wasAt[parting[place]], madeAt[parting[place]], othersAt[parting[place]]) : (was.Length, made.Length, others.Length);
            var wasHere = was.AsSpan(wasFrom, wasTo - wasFrom);
            var madeHere = made.AsSpan(madeFrom, madeTo - madeFrom);
            var othersHere = others.AsSpan(othersFrom, othersTo - othersFrom);

            apart._before.AsSpan(wasFrom, wasHere.Length).Fill(place);
            apart._after.AsSpan(madeFrom, madeHere.Length).Fill(place);

            if (parts)
            {
                (apart._before[wasTo], apart._after[madeTo]) = (Parts, Parts);
            }

            apart.Add(
                changed: !Same(wasHere, madeHere, counts),
                stands: Same(wasHere, othersHere, counts) && !NewInBoth(madeHere, wasAt, othersAt, counts));

            (wasFrom, madeFrom, othersFrom) = (wasTo + 1, madeTo + 1, othersTo + 1);
        }

        return apart;
    }

    /// <summary>
    /// Whether a run of changed items lies whole in one place whose change stands apart: those of it that were there
    /// before, and those that are there after. One that holds no item does not, nor one with an item that parts two places.
    /// </summary>
    /// <param name="before">The index of its first item before.</param>
    /// <param name="beforeCount">How many items it holds before.</param>
    /// <param name="after">The index of its first item after.</param>
    /// <param name="afterCount">How many items it holds after.</param>
    public bool Holds(int before, int beforeCount, int after, int afterCount)
    {
        var was = _before.AsSpan(beforeCount > 0 ? before : 0, beforeCount);
        var made = _after.AsSpan(afterCount > 0 ? after : 0, afterCount);
        var place = was.Length > 0 ? was[0] : made.Length > 0 ? made[0] : Parts;

        return place != Parts && _apart[place] && !was.ContainsAnyExcept(place) && !made.ContainsAnyExcept(place);
    }

    /// <summary>Adds the next place: whether it was changed, and whether a change of it stands apart.</summary>
    private void Add(bool changed, bool stands)
    {
        _apart.Add(changed && stands);
        Any |= changed && stands;
        All &= !changed || stands;
    }

    /// <summary>Where each of <paramref name="count"/> items stands in <paramref name="items"/>; that it does not (<see cref="Nowhere"/>), or does more than once (<see cref="Often"/>).</summary>
    private static int[] At(int[] items, int count)
    {
        var at = new int[count];
        Array.Fill(at, Nowhere);

        for (var index = 0; index < items.Length; index++)
        {
            at[items[index]] = at[items[index]] == Nowhere ? index : Often;
        }

        return at;
    }

    /// <summary>How many of <paramref name="parting"/>, which stand in their order in <paramref name="items"/>, come before each of <paramref name="count"/> items there that occurs once.</summary>
    private static int[] After(int[] items, List<int> parting, int count)
    {
        var after = new int[count];
        var passed = 0;

        foreach (var item in items)
        {
            after[item] = passed;
            passed += passed < parting.Count && parting[passed] == item ? 1 : 0;
        }

        return after;
    }

    /// <summary>The most of <paramref name="items"/> that stand, by <paramref name="at"/>, in the order they are in.</summary>
    private static List<int> Ordered(List<int> items, int[] at)
    {
        var values = items.Select(item => at[item]).ToArray();
        var previous = new int[values.Length];
        var ordered = new List<int>();

        for (var index = LongestIncreasing.Last(values, new int[values.Length], previous); index >= 0; index = previous[index])
        {
            ordered.Add(items[index]);
        }

        ordered.Reverse();
        return ordered;
    }

    /// <summary>Whether two places hold the same items, those that only part places left out.</summary>
    private static bool Same(ReadOnlySpan<int> one, ReadOnlySpan<int> two, List<bool> counts)
    {
        var (first, second) = (0, 0);

        while (true)
        {
            while (first < one.Length && !counts[one[first]])
            {
                first++;
            }

            while (second < two.Length && !counts[two[second]])
            {
                second++;
            }

            if (first == one.Length || second == two.Length)
            {
                return first == one.Length && second == two.Length;
            }

            if (one[first++] != two[second++])
            {
                return false;
            }
        }
    }

    /// <summary>Whether <paramref name="made"/> holds an item that was nowhere before and that the other holds too, wherever.</summary>
    private static bool NewInBoth(ReadOnlySpan<int> made, int[] wasAt, int[] othersAt, List<bool> counts)
    {
        foreach (var item in made)
        {
            if (counts[item] && wasAt[item] == Nowhere && othersAt[item] != Nowhere)
            {
                return true;
            }
        }

        return false;
    }
}
