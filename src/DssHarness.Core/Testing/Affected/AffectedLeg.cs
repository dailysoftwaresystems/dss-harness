using System.Globalization;
using System.Text.Json.Serialization;

namespace DssHarness.Core.Testing.Affected;

/// <summary>
/// What one leg runs for a work item's changes (<see cref="AffectedTests.Units"/>): the units of its own listing that hold
/// a test the changes reach or a doubt adds, each with what selected it - or the whole leg, where something leaves every
/// test of it in doubt, saying what. Made once the leg is built and listed, before any of its tests runs.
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

    /// <summary>The units the leg is given, each once: none where it runs whole, which is given no choice.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> Names => Whole ? [] : [.. Units.Select(unit => unit.Name).Except(Excluded, StringComparer.Ordinal)];

    /// <summary>What is wrong with it; <see langword="null"/> where nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Leg) ? "a leg's selection names no leg"
            : Listed < 0 ? $"leg '{Leg}' says it listed {Listed.ToString(CultureInfo.InvariantCulture)} units"
            : Whole != (WholeBecause is not null) ? $"leg '{Leg}' says it runs whole and not why, or why and not that it does"
            : Units.Select(one => one.Problem()).FirstOrDefault(problem => problem is not null) is { } unit ? unit
            : Units.GroupBy(one => one.Name, StringComparer.Ordinal).FirstOrDefault(twice => twice.Count() > 1) is { } same ? $"leg '{Leg}' chooses the unit '{same.Key}' twice"
            : Doubts.Select(one => one.Problem()).FirstOrDefault(problem => problem is not null) is { } doubt ? doubt
            : Excluded.Except(Units.Select(one => one.Name), StringComparer.Ordinal).FirstOrDefault() is { } left ? $"leg '{Leg}' leaves out '{left}', a unit it did not choose"
            : null;
}

/// <summary>One unit a leg runs for a work item's changes, with what selected it.</summary>
/// <param name="Name">The unit, as its runner's listing names it.</param>
/// <param name="Source">Why it runs (<see cref="AffectedSources"/>): a test the changes reach, or one a doubt adds.</param>
/// <param name="Tests">The tests the graph reached that it holds, by the graph's id; none for a unit run with one that does (<see cref="Shards.TestUnit.Together"/>).</param>
/// <param name="Changes">The changes that selected it, each once, in the order they were asked of.</param>
/// <param name="Path">One path that selected it: the best to the first test it holds.</param>
public sealed record AffectedUnit(string Name, string Source, IReadOnlyList<string> Tests, IReadOnlyList<AffectedChange> Changes, IReadOnlyList<AffectedStep> Path)
{
    /// <summary>What is wrong with it; <see langword="null"/> where nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Name) ? "a chosen unit names nothing"
            : !AffectedSources.All.Contains(Source, StringComparer.Ordinal) ? $"the unit '{Name}' comes from '{Source}', which is none of {string.Join(", ", AffectedSources.All)}"
            : null;
}
