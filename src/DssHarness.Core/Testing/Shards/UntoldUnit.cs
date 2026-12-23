using DssHarness.Core.Testing.Affected;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// A unit of a listing whose tests its strategy cannot tell (<see cref="ITestShardStrategy.MayHold"/>): it may hold a test the
/// changes reach, so it is said with why, and never chosen for it.
/// </summary>
/// <param name="Unit">The unit, one of the listing's own.</param>
/// <param name="Why">Why its tests are not told, as a clause of its own.</param>
public sealed record UntoldUnit(TestUnit Unit, string Why);

/// <summary>
/// What a strategy is asked the units it cannot tell the tests of for (<see cref="ITestShardStrategy.MayHold"/>): a leg the
/// changes reach a test of.
/// </summary>
/// <param name="Reached">Each test the changes reach that may be the leg's: none of another leg's framework, nor of a file built by none.</param>
/// <param name="Unheld">Those of <paramref name="Reached"/> no unit of the listing is told to hold.</param>
/// <param name="Known">Each other test the codebase graph knows.</param>
/// <param name="Collects">Whether the leg's command changes what its runner collects as a test in a way the graph does not read (<see cref="ITestShardStrategy.CollectsBy"/>).</param>
public sealed record UntoldAsk(IReadOnlyList<AffectedTest> Reached, IReadOnlyList<AffectedTest> Unheld, IReadOnlyList<AffectedTest> Known, bool Collects = false)
{
    /// <summary>Why a unit <see cref="UnknownTo"/> answers is untold.</summary>
    public const string NoneKnown = "each is told to hold no test the codebase graph knows, as one whose name code makes: a name written out in its source tells it";

    /// <summary>
    /// The units of <paramref name="listing"/> that <paramref name="strategy"/> tells of no test the graph knows that they
    /// hold it: a test the changes reach that no unit is told to hold may be in these. A step for each test the graph knows
    /// and each unit that holds it, and one for each unit (<see cref="Work.Step"/>).
    /// </summary>
    /// <param name="strategy">The strategy that listed them.</param>
    /// <param name="listing">Its listing.</param>
    public IEnumerable<UntoldUnit> UnknownTo(ITestShardStrategy strategy, TestListing listing)
    {
        ArgumentNullException.ThrowIfNull(strategy);
        ArgumentNullException.ThrowIfNull(listing);

        var told = new HashSet<TestUnit>(ReferenceEqualityComparer.Instance);

        foreach (var test in Reached.Concat(Known))
        {
            Work.Step();

            foreach (var unit in strategy.Holding(listing, test))
            {
                Work.Step();
                told.Add(unit);
            }
        }

        var unknown = new List<UntoldUnit>();

        foreach (var unit in listing.Units)
        {
            Work.Step();

            if (!told.Contains(unit))
            {
                unknown.Add(new UntoldUnit(unit, NoneKnown));
            }
        }

        return unknown;
    }
}
