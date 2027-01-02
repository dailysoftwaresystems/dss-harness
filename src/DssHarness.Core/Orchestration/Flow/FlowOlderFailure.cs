using System.Text.Json.Nodes;
using DssHarness.Core.Execution;
using DssHarness.Core.Json;
using DssHarness.Core.Output;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// A failure a test step met that is not its work item's and that blocks the item, as the engine words it from its own proof
/// (<see cref="FlowProof.Older"/>). Its title and its place are made of what failed alone, never of who met it, so the reports of
/// every work item that meets it are of one issue (<see cref="FlowPreExistingReport.Key"/>), and it is fixed once for all of them.
/// </summary>
/// <param name="Title">What is red.</param>
/// <param name="Where">Where: the file a build's first error names, the test, or the leg.</param>
/// <param name="Description">What it is, in a sentence or two.</param>
/// <param name="Evidence">What the engine's own runs showed of it, leg by leg.</param>
/// <param name="BrokenBy">The other work items whose folded changes broke it, as each is said; none where it was there before them all, or that is not proved.</param>
public sealed record FlowOlderFailure(string Title, string Where, string Description, string Evidence, IReadOnlyList<string> BrokenBy)
{
    /// <summary>The test it is, where it is one its step names; null for a build, and for a leg that names no test.</summary>
    public string? Test { get; init; }

    /// <summary>Each leg that is red by it, in the order met.</summary>
    public IReadOnlyList<string> Legs { get; init; } = [];

    /// <summary>One of them as a test step's output lists it: the report it makes, whether it is a test and on which legs it is red.</summary>
    /// <param name="Report">The issue the engine reports it as.</param>
    /// <param name="Test">The test (<see cref="FlowOlderFailure.Test"/>).</param>
    /// <param name="Legs">The legs (<see cref="FlowOlderFailure.Legs"/>).</param>
    internal readonly record struct Met(FlowPreExistingReport Report, string? Test, IReadOnlyList<string> Legs);

    /// <summary>The member of a test step's output that lists them.</summary>
    public const string Member = "older";

    /// <summary>The member of a test step's output that says whether they are all that fails it (<see cref="FlowProof.OnlyOlder"/>).</summary>
    public const string Only = "onlyOlder";

    private const string BrokenBuild = "The build is broken: ";

    /// <summary>The error a broken build is named by (<see cref="Named"/>): its code, its message where it has none, or its leg where nothing was read.</summary>
    /// <param name="build">What is reported of the build.</param>
    internal static string ErrorOf(FlowPreExistingReport build)
    {
        var said = build.Title.StartsWith(BrokenBuild, StringComparison.Ordinal) ? build.Title[BrokenBuild.Length..] : build.Title;
        return IsOfFile(build.Title, build.Where) ? said[..^FileOf(build.Where).Length] : said;
    }

    /// <summary>Whether <paramref name="title"/> names a broken build's error in <paramref name="file"/> (<see cref="Named"/>).</summary>
    internal static bool IsOfFile(string title, string file)
        => title.StartsWith(BrokenBuild, StringComparison.Ordinal) && title.EndsWith(FileOf(file), StringComparison.Ordinal);

    private static string FileOf(string file) => $" in {file}";

    /// <summary>The red test <paramref name="test"/> of <paramref name="leg"/>, named by what it is; its evidence is its caller's to give.</summary>
    internal static FlowOlderFailure Named(FlowProofLeg leg, FlowProofTest test)
    {
        if (test.OfABuild)
        {
            var error = test.Error;
            var said = error is null ? $"leg '{leg.Leg}'" : error.Code ?? ReportText.Clause(error.Message);

            return new(
                $"{BrokenBuild}{said}{(error is { File: { } file } ? FileOf(file) : string.Empty)}",
                error?.File ?? (error is null ? $"leg '{leg.Leg}'" : "the build"),
                $"The tree does not build{(error is null ? "." : $": {ReportText.Sentence(error.Message)}")} No test can run there till it does.",
                string.Empty,
                []);
        }

        return leg.Whole is not null
            ? new(RedLeg(leg.Leg), LegPlace(leg.Leg), "The leg fails, and its run says no test that does.", string.Empty, [])
            : new(TitleOf(test.Test), test.Test, $"The test fails, and a work item is proved by it{(test.Unit is { } unit && unit != test.Test ? $"; its unit is '{unit}'" : string.Empty)}.", string.Empty, []) { Test = test.Test };
    }

    /// <summary>It as a test step's output says it.</summary>
    internal JsonObject Told() => new()
    {
        ["title"] = Title,
        ["where"] = Where,
        ["description"] = Description,
        ["evidence"] = Evidence,
        ["brokenBy"] = new JsonArray([.. BrokenBy.Select(item => (JsonNode)item)]),
        ["test"] = Test,
        ["legs"] = new JsonArray([.. Legs.Select(leg => (JsonNode)leg)]),
    };

    /// <summary>
    /// Those <paramref name="output"/>, a test step's, lists, each with the report it makes: each blocks, and says the engine proved it, met in the
    /// tree as it stood at <paramref name="metIn"/>.
    /// </summary>
    /// <param name="output">The step's output.</param>
    /// <param name="metIn">Where in the run's own order the tree the tests ran in took the main tree in last (<see cref="FlowPreExistingReport.MetIn"/>).</param>
    internal static IReadOnlyList<Met> MetIn(JsonNode? output, long metIn)
        => output is JsonObject told && told[Member] is JsonArray listed
            ? [.. listed.OfType<JsonObject>().Select(each => new Met(
                new FlowPreExistingReport(Text(each, "title"), Text(each, "description"), Text(each, "where"), Proof(each), Blocks: true) { MetIn = metIn },
                each["test"]?.GetValue<string>(),
                [.. (each["legs"] as JsonArray ?? []).OfType<JsonValue>().Select(leg => leg.GetValue<string>())]))]
            : [];

    /// <summary>
    /// Every failure that fails the step whose <paramref name="output"/> this is, where each may be another's than its work item's: those it
    /// lists as older (<see cref="MetIn(JsonNode?, long)"/>), and each build that shows another error than it did without the item's changes,
    /// for which <paramref name="known"/> says whether the run holds that error as an older failure already - one another tree without
    /// those changes showed. Null where anything else is red, or may be (<see cref="FlowProofLeg.Said"/>) - save for
    /// <paramref name="orMayBe"/>, which passes over what only may be.
    /// </summary>
    /// <param name="output">The step's output.</param>
    /// <param name="metIn">Where the tree the tests ran in took the main tree in last.</param>
    /// <param name="known">Whether the run holds what is reported of such a build.</param>
    /// <param name="orMayBe">Whether a leg whose run may have failed beyond the tests it names counts as failed by those alone.</param>
    internal static IReadOnlyList<Met>? AllIn(JsonNode? output, long metIn, Func<FlowPreExistingReport, bool> known, bool orMayBe = false)
    {
        var older = MetIn(output, metIn);

        if (output is not JsonObject told || told[Only]?.GetValue<bool>() == true)
        {
            return output is JsonObject ? older : null;
        }

        var behind = new Dictionary<string, (FlowPreExistingReport Report, List<string> Legs)>(StringComparer.Ordinal);

        foreach (var entry in Work.Each((told["red"] as JsonArray ?? []).OfType<JsonObject>()))
        {
            if (entry["tests"] is not JsonArray { Count: > 0 } tests || (!orMayBe && entry["beyond"] is not null))
            {
                return null;
            }

            foreach (var test in Work.Each(tests.OfType<JsonObject>()))
            {
                if (test["verdict"]?.GetValue<string>() == FlowProofVerdicts.Before)
                {
                    continue;
                }

                if (test["failure"] is not JsonObject failure || failure[InsteadOf] is null)
                {
                    return null;
                }

                var report = new FlowPreExistingReport(Text(failure, "title"), "The tree does not build.", Text(failure, "where"), $"The engine's own runs proved it. {ReportText.Sentence($"Leg '{Text(entry, "leg")}': {Text(test, "said")}")}", Blocks: true) { MetIn = metIn };

                if (!known(report))
                {
                    return null;
                }

                if (!behind.TryGetValue(report.Title, out var held))
                {
                    behind[report.Title] = held = (report, []);
                }

                held.Legs.Add(Text(entry, "leg"));
            }
        }

        return [.. older, .. behind.Values.Where(held => older.All(each => each.Report.Title != held.Report.Title)).Select(held => new Met(held.Report, null, held.Legs))];
    }

    /// <summary>The member of a red test's failure that names the failure a build showed without the item's changes, where it shows another now (<see cref="FlowProofTest.ErrorWithout"/>).</summary>
    public const string InsteadOf = "insteadOf";

    /// <summary>
    /// What each red entry of <paramref name="output"/>, a test step's, says failed on its leg, by the words an older failure is known by
    /// (<see cref="Named"/>), whatever it was proved: what a visit of the recovery taken for that step is there to fix.
    /// </summary>
    /// <param name="output">The step's output.</param>
    internal static IEnumerable<Failure> FailuresIn(JsonNode? output)
        => (output is JsonObject told ? told["red"] as JsonArray : null)?.OfType<JsonObject>()
            .SelectMany(entry => (entry["tests"] as JsonArray ?? []).OfType<JsonObject>()
                .Where(test => test["failure"] is JsonObject)
                .Select(test => (Test: test, Failure: (JsonObject)test["failure"]!))
                .Select(red => new Failure(Text(entry, "leg"), Text(red.Failure, "title"), Text(red.Failure, "where"), red.Failure[InsteadOf]?.GetValue<string>(), red.Test["unit"]?.GetValue<string>()))) ?? [];

    /// <summary>Each red test <paramref name="output"/>, a test step's, says is of an older problem, with that problem (<see cref="OlderReds.Tell"/>).</summary>
    /// <param name="output">The step's output.</param>
    internal static IEnumerable<FlowShownFailure> CausesIn(JsonNode? output)
        => (output is JsonObject told ? told["red"] as JsonArray : null)?.OfType<JsonObject>()
            .SelectMany(entry => (entry["tests"] as JsonArray ?? []).OfType<JsonObject>()
                .Where(test => test[OlderReds.CauseMember] is JsonObject)
                .Select(test => (Red: Of(new FlowRedTest(Text(entry, "leg"), Text(test, "test") is var name && name != Text(entry, "leg") ? name : null, test["unit"]?.GetValue<string>())), Cause: (JsonObject)test[OlderReds.CauseMember]!))
                .Select(each => new FlowShownFailure(each.Red.Leg, each.Red.Title, each.Red.Where, each.Red.Unit) { Cause = new(Text(each.Cause, "title"), Text(each.Cause, "where")) })) ?? [];

    /// <summary>One failure a leg showed (<see cref="FailuresIn"/>).</summary>
    /// <param name="Leg">The leg.</param>
    /// <param name="Title">What it is called.</param>
    /// <param name="Where">Where it is: a build's file, a test's name, or the leg.</param>
    /// <param name="InsteadOf">The failure the leg's build showed without the item's changes; null where it shows no other.</param>
    /// <param name="Unit">The unit that holds the test; null for none.</param>
    internal readonly record struct Failure(string Leg, string Title, string Where, string? InsteadOf, string? Unit)
    {
        /// <summary>The test it is of; null for a build, and for a leg that is red and names no test.</summary>
        public string? Test => Title == TitleOf(Where) ? Where : null;

        /// <summary>Whether it is a build that failed.</summary>
        public bool IsBuild => Title.StartsWith(BrokenBuild, StringComparison.Ordinal);
    }

    /// <summary><paramref name="red"/>, one of an issue's red tests, as a failure its leg showed.</summary>
    internal static Failure Of(FlowRedTest red) => red.Test is { } test ? new(red.Leg, TitleOf(test), test, null, red.Unit) : new(red.Leg, RedLeg(red.Leg), LegPlace(red.Leg), null, null);

    private static string RedLeg(string leg) => $"Leg '{leg}' is red and names no test";

    private static string LegPlace(string leg) => $"leg '{leg}'";

    private static string TitleOf(string test) => $"The test '{test}' is red";

    /// <summary>The member of a test step's output that says of each red test and leg it was asked to show again whether it ran there and how it came out (<see cref="FlowRedToMend"/>).</summary>
    public const string Mended = "mended";

    /// <summary>How what a test step was asked to show again came out, by the leg and the test, null for the leg's own build; none where it was asked for nothing.</summary>
    /// <param name="output">The step's output.</param>
    internal static IReadOnlyDictionary<(string Leg, string? Test), string> MendedIn(JsonNode? output)
        => ((output as JsonObject)?[Mended] as JsonArray ?? []).OfType<JsonObject>()
            .ToDictionary(each => (Text(each, "leg"), each["test"]?.GetValue<string>()), each => Text(each, "came"));

    /// <summary>
    /// Each leg <paramref name="output"/>, a test step's, gives a verdict, and whether its tests were seen to run: it passed, or is red by tests it names.
    /// One whose one red test is the leg itself - its build failed, or its run named none -, and one that did not run, was cut off or shows nothing it ran
    /// hides whatever else is wrong there. Null for one none of whose tests the step's changes chose: no other fix has them run, so nothing is hidden there
    /// that a wait would show. Read of what the step answered, which its record keeps, so every session of the run sees the same.
    /// </summary>
    /// <param name="output">The step's output.</param>
    internal static IReadOnlyDictionary<string, bool?> LegsSeen(JsonNode? output)
    {
        var told = output as JsonObject;
        var hiding = (told?["red"] as JsonArray ?? []).OfType<JsonObject>()
            .Where(entry => (entry["tests"] as JsonArray ?? []).OfType<JsonObject>().Any(test => Text(test, "test") == Text(entry, "leg")))
            .Select(entry => Text(entry, "leg")).ToHashSet(StringComparer.Ordinal);
        var seen = new Dictionary<string, bool?>(StringComparer.Ordinal);

        foreach (var ended in Work.Each((told?["verdicts"] as JsonArray ?? []).OfType<JsonObject>()))
        {
            var leg = Text(ended, "leg");
            seen[leg] = Verdicts.Parse(Text(ended, "verdict")) switch
            {
                LegVerdict.Passed or LegVerdict.Failed => !hiding.Contains(leg),
                LegVerdict.SkippedNotSelected => null,
                _ => false,
            };
        }

        return seen;
    }

    /// <summary>How the failure of <paramref name="test"/> on <paramref name="leg"/> is told in its red entry (<see cref="FailuresIn"/>).</summary>
    internal static JsonObject FailureOf(FlowProofLeg leg, FlowProofTest test) => Named(leg, test) is var named
        ? new() { ["title"] = named.Title, ["where"] = named.Where, [InsteadOf] = test is { OfABuild: true, ErrorWithout: { } without } ? Named(leg, test with { Error = without }).Title : null }
        : [];

    /// <summary>
    /// The places <paramref name="where"/>, an issue's as whoever reports it wrote it, names: all of it, and each word of it, without the
    /// marks around it and the line after it. A test and a file are each known by its whole name, never by a part of another's.
    /// </summary>
    internal static IReadOnlyCollection<string> PlacesIn(string where)
    {
        var places = new HashSet<string>(StringComparer.Ordinal) { where.Trim() };

        foreach (var word in Work.Each(where.Split([' ', '\t', '\r', '\n', ',', ';', '"', '\'', '`'], StringSplitOptions.RemoveEmptyEntries)))
        {
            var place = word.Trim('(', ')', '.', ':');
            _ = places.Add(place);

            // A line, and a column after it.
            for (var at = place.LastIndexOf(':'); at > 0 && place.AsSpan(at + 1) is { IsEmpty: false } number && !number.ContainsAnyExceptInRange('0', '9'); at = place.LastIndexOf(':'))
            {
                place = place[..at];
                _ = places.Add(place);
            }
        }

        _ = places.Remove(string.Empty);
        return places;
    }

    private static string Proof(JsonObject each)
    {
        var breakers = (each["brokenBy"] as JsonArray ?? []).OfType<JsonValue>().Select(item => item.GetValue<string>()).ToList();

        return $"The engine's own runs proved it. {ReportText.Sentence(Text(each, "evidence"))}"
            + (breakers.Count == 0 ? string.Empty : $" The changes this run folded of {ReportText.Listed(breakers, "and")} broke it: the base commit does not have it, and its root is in those changes.");
    }

    private static string Text(JsonObject each, string member) => each[member]?.GetValue<string>() ?? string.Empty;
}
