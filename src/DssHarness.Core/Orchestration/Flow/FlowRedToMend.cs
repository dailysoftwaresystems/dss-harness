using System.Text.Json.Nodes;
using DssHarness.Core.Execution;
using DssHarness.Core.Json;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// One thing a visit of the recovery is there to mend: a test that was red on a leg, or that leg itself, whose build failed or whose run named no test.
/// A test step of its remedy runs it whatever the remedy's changes choose, and says how it came out (<see cref="CameIn"/>): it is gone only where it was seen to run and pass.
/// </summary>
/// <param name="Leg">The leg.</param>
/// <param name="Test">The test, as the leg's run named it red; null for the leg itself.</param>
/// <param name="Unit">The unit that holds the test, as the leg's runner lists it; null where its run named none.</param>
/// <param name="Build">Of the leg itself: whether its build is what failed, which is gone once it builds. Else its run failed and named no test, which only a run of the whole leg shows gone.</param>
public sealed record FlowRedToMend(string Leg, string? Test, string? Unit, bool Build = false)
{
    /// <summary>How one that was not seen came out once a person took the fix as it is: no test step of that visit of the recovery is asked for it again.</summary>
    internal const string Accepted = "accepted";

    /// <summary>Whether <paramref name="came"/> says that it was asked for and not seen: no more in its leg's listing, skipped, or not run.</summary>
    private static bool IsUnseen(string came) => came is AgainOutcomes.Absent or AgainOutcomes.Skipped or FlowProofOutcomes.NotRun;

    /// <summary><paramref name="output"/>, a test step's, saying of each it did not see that a person took the fix without it.</summary>
    internal static JsonNode? Accepting(JsonNode? output)
    {
        if (output?.Copy() is not JsonObject telling || telling[FlowOlderFailure.Mended] is not JsonArray told)
        {
            return output;
        }

        foreach (var each in told.OfType<JsonObject>().Where(each => IsUnseen(each["came"]!.GetValue<string>())))
        {
            each["came"] = Accepted;
        }

        return telling;
    }

    /// <summary>What the leg's listing is asked for it by: its unit, where one is known, for a runner that lists files holds no test by its name.</summary>
    public string? Named => Unit is not null && Test is not null ? Unit : Test;

    /// <summary>Whether the leg's run as a whole is what failed: the leg is run whole for it.</summary>
    public bool RunsWhole => Test is null && !Build;

    /// <summary>Each of <paramref name="failures"/> once a leg and test. A leg whose build failed, and whose run failed whole too, is to be seen to run, for then it was built.</summary>
    internal static IReadOnlyList<FlowRedToMend> Of(IEnumerable<FlowOlderFailure.Failure> failures)
        => [.. failures.GroupBy(failure => (failure.Leg, failure.Test)).Select(same => new FlowRedToMend(same.Key.Leg, same.Key.Test, same.First().Unit, same.All(failure => failure.IsBuild)))];

    /// <summary>Whether <paramref name="mends"/>, what a diagnosis's item says it mends (<see cref="FlowWorkItems.MendsOf"/>), names it: the test, its unit, or the leg, for all that was red there.</summary>
    /// <param name="mends">The names.</param>
    public bool IsNamedBy(IReadOnlyList<string> mends)
    {
        ArgumentNullException.ThrowIfNull(mends);
        return mends.Any(name => name == Leg || (Test is not null && (name == Test || name == Unit)));
    }

    /// <summary>
    /// How it came out in the run <paramref name="line"/> tells: passed only where the run's reports name the test as one that ran and it is not red. Of a leg whose build failed, where the leg was built - also where
    /// it was built for this alone and none of its tests was chosen. Of a leg whose run failed as a whole, where its tests ran, and it is not red so again. Absent where the leg's listing holds neither
    /// the test nor its unit. Unknown where the reports may not name every test that ran.
    /// </summary>
    /// <param name="line">The leg's line; null where the step had none of it.</param>
    public string CameIn(LedgerLine? line)
    {
        if (line is null)
        {
            return FlowProofOutcomes.NotRun;
        }

        if (Test is null)
        {
            return line.Verdict switch
            {
                LegVerdict.Passed => AgainOutcomes.Passed,

                // Each leg asked for its build is built, whichever way its tests are chosen (LegStepRunner).
                LegVerdict.SkippedNotSelected => Build ? AgainOutcomes.Passed : FlowProofOutcomes.NotRun,
                LegVerdict.Failed => line.Red is { Named: true } ? AgainOutcomes.Passed : AgainOutcomes.Red,
                _ => FlowProofOutcomes.NotRun,
            };
        }

        return line.Red?.Tests.Any(red => red.Name == Test) == true ? AgainOutcomes.Red
            : line.Affected?.Unlisted.Contains(Named!, StringComparer.Ordinal) == true ? AgainOutcomes.Absent
            : line.Verdict is not (LegVerdict.Passed or LegVerdict.Failed) ? FlowProofOutcomes.NotRun
            : line.Reported is not { } reported ? FlowProofOutcomes.Unknown
            : reported.Skipped.Contains(Test, StringComparer.Ordinal) ? AgainOutcomes.Skipped
            : reported.Tests.Contains(Test, StringComparer.Ordinal) ? AgainOutcomes.Passed
            : reported.Unknown is null ? FlowProofOutcomes.NotRun : FlowProofOutcomes.Unknown;
    }

    /// <summary>
    /// What a test step's <paramref name="output"/> tells was not seen though it was asked for, as a sentence that names each and says which it was: no more in its leg's listing,
    /// skipped, or not run. Null where there is none. A test a report may have left out is none: where nothing of its leg is red it is not.
    /// </summary>
    internal static string? Unseen(JsonNode? output)
    {
        var unseen = FlowOlderFailure.MendedIn(output)
            .Select(each => (Said: each.Key.Test is { } test ? $"'{test}' on the leg '{each.Key.Leg}'" : $"the leg '{each.Key.Leg}'", How: each.Value switch
            {
                AgainOutcomes.Absent => "is not listed there any more",
                AgainOutcomes.Skipped => "was skipped",
                FlowProofOutcomes.NotRun => "did not run",
                _ => null,
            }))
            .Where(each => each.How is not null).ToList();

        return unseen.Count == 0 ? null : $"what this work is there to mend was not seen to pass: {string.Join(", ", unseen.Select(each => $"{each.Said} {each.How}"))}";
    }

    /// <summary>It as the check of a diagnosis is handed it, and a test step's output names it.</summary>
    internal JsonObject Value() => new() { ["leg"] = Leg, ["test"] = Test, ["unit"] = Unit, ["build"] = Build };

    /// <summary>It as <paramref name="value"/> holds it (<see cref="Value"/>).</summary>
    internal static FlowRedToMend Of(JsonObject value) => new(value["leg"]!.GetValue<string>(), value["test"]?.GetValue<string>(), value["unit"]?.GetValue<string>(), value["build"]?.GetValue<bool>() == true);

    /// <summary>
    /// <paramref name="output"/> saying of each of <paramref name="asked"/> how it came out: one it tells nothing of was not run. So what a test step was asked for once it is
    /// never asked for again as something new, whatever its runner answers.
    /// </summary>
    internal static JsonNode? Telling(JsonNode? output, IReadOnlyList<FlowRedToMend> asked)
    {
        var told = FlowOlderFailure.MendedIn(output);
        var untold = asked.Where(red => !told.ContainsKey((red.Leg, red.Test))).ToList();

        if (untold.Count == 0 || output is not (null or JsonObject))
        {
            return output;
        }

        var telling = (JsonObject?)output ?? [];
        telling[FlowOlderFailure.Mended] = new JsonArray([.. (telling[FlowOlderFailure.Mended] as JsonArray ?? []).Select(each => each.Copy()), .. Told(untold, _ => FlowProofOutcomes.NotRun).Select(each => each.Copy())]);
        return telling;
    }

    /// <summary>What a test step's output says of each of <paramref name="asked"/> (<see cref="FlowOlderFailure.Mended"/>), by the lines of its legs.</summary>
    internal static JsonArray Told(IEnumerable<FlowRedToMend> asked, Func<FlowRedToMend, string> came)
        => [.. asked.Select(red => (JsonNode)new JsonObject { ["leg"] = red.Leg, ["test"] = red.Test, ["came"] = came(red) })];
}
