using System.Text.Json.Serialization;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Core.Testing.Affected;

/// <summary>
/// One unit a leg's runner lists on the leg's own build, where a call asked for the leg's listing
/// (<see cref="TestRequest.ListTests"/>): its name, and the names its tests are listed by - each a name a call may give to
/// run (<see cref="NamedTestsAsk"/>), exactly as the listing names it. Kept on the leg's line, so a host's listing comes back
/// as the rest of its line does.
/// </summary>
/// <param name="Name">The unit's own name, which runs it whole where it is named.</param>
/// <param name="Tests">The names its tests are listed by, each once, in the listing's order; none where it lists none.</param>
/// <remarks>Wherever it is read back - a ledger's line among them (<see cref="Execution.LedgerDocument"/>) - <paramref name="Name"/> and <paramref name="Tests"/> must be there, as every writer of one writes both; <see cref="Off"/> is always written, and read as none from a line that says nothing of it.</remarks>
public sealed record LegListedUnit([property: JsonRequired] string Name, [property: JsonRequired] IReadOnlyList<string> Tests)
{
    /// <summary>
    /// The names of <see cref="Tests"/> its runner runs no test of, as the listing says - each test of that name skipped or
    /// disabled, or run only where that is asked for (<see cref="Shards.ListedTest.Off"/>) - in the listing's order, as the
    /// one owner of it reads them (<see cref="TestUnit.NamesOff"/>): a call that names one, or the unit where each of its
    /// names is one, runs nothing it names, and none of the leg's tests runs (<see cref="AffectedLeg.Off"/>).
    /// </summary>
    public IReadOnlyList<string> Off { get; init; } = [];

    /// <summary>
    /// The hidden option of <c>test</c> that asks a leg to list its tests on its own build and run none, given a host that
    /// runs the leg for the machine that asked: typed by nobody.
    /// </summary>
    public const string Option = "--list-tests";

    /// <summary>
    /// Each unit of <paramref name="listing"/>, in its order, with the names its tests are listed by, each once, and those its
    /// runner runs no test of, as the one owner of that reads them (<see cref="TestUnit.NamesOff"/>): a step for each test
    /// listed (<see cref="Work.Step"/>), linear in what it lists.
    /// </summary>
    /// <param name="listing">What the leg's runner listed of its own build.</param>
    public static IReadOnlyList<LegListedUnit> Of(TestListing listing)
    {
        ArgumentNullException.ThrowIfNull(listing);

        return [.. listing.Units.Select(unit => new LegListedUnit(unit.Name, [.. unit.Tests.Select(test => test.Name).Distinct(StringComparer.Ordinal)]) { Off = unit.NamesOff() })];
    }
}
