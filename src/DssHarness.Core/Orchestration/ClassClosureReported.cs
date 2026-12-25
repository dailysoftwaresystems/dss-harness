using DssHarness.Core.Execution;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Core.Orchestration;

/// <summary>
/// How each name came out of one leg's run, which is all a run shows a cell by: a test's by the name its report gives it, and
/// a unit's or a listed one's as whoever read the reports held them to the leg's listing (<see cref="Testing.LegReported"/>).
/// The one reading of a run's ledger for a measure call and a test step of the run alike; a name is found here exactly as it
/// is written, and never taken apart.
/// </summary>
/// <param name="Came">How each name came out (<see cref="AgainOutcomes"/>): passed, red or skipped.</param>
/// <param name="Units">The units it ran, by their names; null where it ran every one of the leg.</param>
/// <param name="AllRed">Whether it failed before any test ran, at its build, which fails every one.</param>
/// <param name="Failed">Whether it failed.</param>
/// <param name="Untold">Why how each came out is not known, or not of all, as a clause; null where it is.</param>
/// <param name="Filtered">Whether a filter given as written chose what it ran, so it is a run of some tests of the leg, never of every one.</param>
public sealed record ClassClosureReported(
    IReadOnlyDictionary<string, string> Came,
    IReadOnlyList<string>? Units,
    bool AllRed = false,
    bool Failed = false,
    string? Untold = null,
    bool Filtered = false)
{
    private static readonly IReadOnlyDictionary<string, string> None = new Dictionary<string, string>();

    /// <summary>What a run says whose reports are not there to read.</summary>
    /// <param name="why">Why, a clause.</param>
    public static ClassClosureReported NotTold(string why) => new(None, null, Untold: why);

    /// <summary>How each name came out of the run <paramref name="line"/> is of; nothing of any where it neither passed nor failed.</summary>
    /// <param name="line">The leg's line, as the run's ledger keeps it; null where it keeps none.</param>
    /// <param name="measured">Whether the run measured what it was asked: one that did not shows nothing passed.</param>
    public static ClassClosureReported Of(LedgerDocumentLeg? line, bool measured)
    {
        if (line is null || Verdicts.Parse(line.Verdict) is not { } verdict)
        {
            return NotTold("it kept no line of its leg");
        }

        var failed = FlowLegVerdicts.ClassOf(verdict) == FlowLegClass.Red;

        // One asked for tests by name that chose none of them ran nothing.
        if (!failed && verdict != LegVerdict.Passed || line.Affected is { Whole: false, Units: [] })
        {
            return new(None, []);
        }

        var filtered = line.Reported is { Filtered: true };
        var units = line.Affected is { Whole: false } chosen ? chosen.Units.Select(unit => unit.Name).ToList() : null;

        if (failed && line.Red is null)
        {
            return new(None, units, AllRed: true, Failed: true, Filtered: filtered);
        }

        var untold = line.Reported is not { } reported ? "it kept none of the tests its reports named" : reported.Unknown ?? line.Red?.Unknown;
        var came = new Dictionary<string, string>(StringComparer.Ordinal);

        // A name its reports give a test is that test's own, written last; each other is the listing's, as it was held to it.
        foreach (var (name, now) in (line.Reported?.Listed ?? []).Select(listed => (listed.Name, listed.Came))
            .Concat((line.Asked ?? []).Select(asked => (asked.Name, asked.Came)))
            .Concat((line.Reported?.Tests ?? []).Select(test => (test, AgainOutcomes.Passed)))
            .Concat((line.Reported?.Skipped ?? []).Select(test => (test, AgainOutcomes.Skipped)))
            .Concat((line.Red?.Tests ?? []).Select(red => (red.Name, AgainOutcomes.Red))))
        {
            Work.Step();
            came[name] = now;
        }

        // What is not known whole is known to be red alone; and a run of names asked for says of each itself, where it passed.
        var asks = !failed ? (line.Asked ?? []).Select(asked => asked.Name).ToHashSet(StringComparer.Ordinal) : [];
        var shown = came
            .Where(name => name.Value is AgainOutcomes.Red
                || name.Value is AgainOutcomes.Passed && measured && (untold is null || asks.Contains(name.Key))
                || name.Value is AgainOutcomes.Skipped && (untold is null || asks.Contains(name.Key)))
            .ToDictionary(StringComparer.Ordinal);

        return new(shown, units, Failed: failed, Untold: untold, Filtered: filtered);
    }
}
