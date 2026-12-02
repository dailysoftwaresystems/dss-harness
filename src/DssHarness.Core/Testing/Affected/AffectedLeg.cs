using System.Globalization;
using System.Text.Json.Serialization;
using DssHarness.Core.Output;

namespace DssHarness.Core.Testing.Affected;

/// <summary>
/// What one leg runs for a work item's changes (<see cref="AffectedTests.Units"/>): the units of its own listing that hold
/// a test the changes reach or a doubt adds, or that its runner lists for a unit named for the item, each with what
/// selected it - or the whole leg, where something leaves every test of it in doubt, saying what. Made once the leg is
/// built and listed, before any of its tests runs, and kept on the leg's line in the ledger.
/// </summary>
/// <param name="Leg">The leg, as the configuration names it.</param>
/// <param name="Listed">How many units its runner listed; 0 where it was not listed.</param>
/// <param name="Units">The units chosen, each once, in the listing's order.</param>
/// <param name="Doubts">The ask's doubts, then those of this leg's match, each once with why.</param>
/// <param name="Whole">Whether every test of the leg runs, saying why (<see cref="WholeBecause"/>): a whole leg is given no choice.</param>
/// <param name="Programs">The programs the changes reach, by the graph's id.</param>
/// <param name="Excluded">The units chosen that the leg's own settings leave out, which stay out.</param>
public sealed record AffectedLeg(
    string Leg,
    int Listed,
    IReadOnlyList<AffectedUnit> Units,
    IReadOnlyList<AffectedDoubt> Doubts,
    bool Whole,
    IReadOnlyList<string> Programs,
    IReadOnlyList<string> Excluded)
{
    /// <summary>What leaves every test of it in doubt (<see cref="AffectedDoubt.Said"/>); <see langword="null"/> where it is not whole.</summary>
    public string? WholeBecause { get; init; }

    /// <summary>
    /// The tests the changes reach or a doubt adds that are of no framework the leg's runner runs, by the graph's id: tests of
    /// another leg's, which this one neither holds nor is in doubt of.
    /// </summary>
    public IReadOnlyList<string> Elsewhere { get; init; } = [];

    /// <summary>
    /// The units named for the item that its runner, given each alone as its filter, lists no unit for, in the order they
    /// were named: of another leg's runner, or of no runner's. A name every leg of a run leaves here ran nowhere, which the
    /// item's record says. None where its runner was not asked: nothing was named, or no strategy serves it.
    /// </summary>
    public IReadOnlyList<string> Unlisted { get; init; } = [];

    /// <summary>The units the leg is given, each once: none where it runs whole, which is given no choice.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> Names => Whole ? [] : [.. Units.Select(unit => unit.Name).Except(Excluded, StringComparer.Ordinal)];

    /// <summary>
    /// The choice as the leg's line says it: that it ran whole, and why; or how many of its listed units were chosen - those
    /// named for the item among them - how many of those its settings leave out, and each name its runner lists nothing for.
    /// </summary>
    public string Describe()
    {
        var said = Whole
            ? $"ran whole for its changes: {WholeBecause}"
            : $"its changes chose {(Names.Count == 0 ? "none" : Number(Names.Count))} of its {ReportText.Counted(Listed, "unit")}";

        if (!Whole && Units.Count(unit => unit.Source == AffectedSources.Named) is > 0 and var named)
        {
            said += $", {Number(named)} of them named for it";
        }

        if (!Whole && Excluded.Count > 0)
        {
            said += $", {ReportText.Counted(Excluded.Count, "unit")} its settings leave out";
        }

        return Unlisted.Count == 0 ? said : $"{said}; its runner lists nothing for {string.Join(", ", Unlisted.Select(name => $"'{name}'"))}, named for it";
    }

    /// <summary>
    /// It with each text a runner or a harness wrote of it read through <paramref name="said"/> - why it ran whole, why each
    /// doubt is one - as every other text of a leg's line is where the line is shown or read back.
    /// </summary>
    /// <param name="said">What each such text becomes.</param>
    public AffectedLeg Through(Func<string, string> said)
    {
        ArgumentNullException.ThrowIfNull(said);

        return this with
        {
            WholeBecause = WholeBecause is { } why ? said(why) : null,
            Doubts = [.. Doubts.Select(doubt => doubt with { Why = said(doubt.Why) })],
        };
    }

    /// <summary>What is wrong with it; <see langword="null"/> where nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Leg) ? "a leg's selection names no leg"
            : Listed < 0 ? $"leg '{Leg}' says it listed {Number(Listed)} units"
            : Whole != (WholeBecause is not null) ? $"leg '{Leg}' says it runs whole and not why, or why and not that it does"
            : Units.Select(one => one.Problem()).FirstOrDefault(problem => problem is not null) is { } unit ? unit
            : Units.GroupBy(one => one.Name, StringComparer.Ordinal).FirstOrDefault(twice => twice.Count() > 1) is { } same ? $"leg '{Leg}' chooses the unit '{same.Key}' twice"
            : Doubts.Select(one => one.Problem()).FirstOrDefault(problem => problem is not null) is { } doubt ? doubt
            : Excluded.Except(Units.Select(one => one.Name), StringComparer.Ordinal).FirstOrDefault() is { } left ? $"leg '{Leg}' leaves out '{left}', a unit it did not choose"
            : Unlisted.Any(string.IsNullOrWhiteSpace) ? $"leg '{Leg}' says its runner lists nothing for a name that is empty"
            : null;

    /// <summary>
    /// What is wrong with it as the leg's choice for <paramref name="ask"/>: <see cref="Problem()"/>, and a name it says its
    /// runner lists nothing for that the ask did not name.
    /// </summary>
    /// <param name="ask">The ask it was chosen for.</param>
    public string? Problem(AffectedAsk ask)
    {
        ArgumentNullException.ThrowIfNull(ask);

        return Problem()
            ?? (Unlisted.Except(ask.Named.Select(named => named.Unit), StringComparer.Ordinal).FirstOrDefault() is { } stranger
                ? $"leg '{Leg}' says its runner lists nothing for '{stranger}', which was not named for the item"
                : null);
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>One unit a leg runs for a work item's changes, with what selected it.</summary>
/// <param name="Name">The unit, as its runner's listing names it.</param>
/// <param name="Source">Why it runs (<see cref="AffectedSources"/>): a test the changes reach, one a doubt adds, or a name given for the item.</param>
/// <param name="Tests">The tests the graph reached that it holds, by the graph's id; none for a unit run with one that does (<see cref="Shards.TestUnit.Together"/>), or named.</param>
/// <param name="Changes">The changes that selected it, each once, in the order they were asked of; none for a unit named.</param>
/// <param name="Path">One path that selected it: the best to the first test it holds; none for a unit named.</param>
public sealed record AffectedUnit(string Name, string Source, IReadOnlyList<string> Tests, IReadOnlyList<AffectedChange> Changes, IReadOnlyList<AffectedStep> Path)
{
    /// <summary>What is wrong with it; <see langword="null"/> where nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Name) ? "a chosen unit names nothing"
            : !AffectedSources.All.Contains(Source, StringComparer.Ordinal) ? $"the unit '{Name}' comes from '{Source}', which is none of {string.Join(", ", AffectedSources.All)}"
            : null;
}
