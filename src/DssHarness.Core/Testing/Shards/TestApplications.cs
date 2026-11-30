using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Results;
using DssHarness.Core.Text;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// A test application that runs its own tests - one of Microsoft.Testing.Platform, or of xUnit v3's own runner: how it is
/// asked which tests its arguments choose, with the class each is of, and how it is given them. What the platform's
/// <c>dotnet test</c> and xUnit's executable share.
/// </summary>
/// <remarks>
/// Measured with Microsoft.Testing.Platform 2.5.1 and 1.9.1 and xUnit v3 4.0.2 and 3.2.2. <c>--list-tests json</c> says
/// each test's id and class; a platform that takes no value there exits 5. xUnit v3 hands its own runner the command line
/// that holds <c>-automated</c>, which lists as JSON too, by the same ids as long as it lists a theory's rows as the
/// platform does (<c>-preEnumerateTheories</c>); it reads none of the platform's filters, so what they choose is told by
/// the names the platform's plain listing shows. An id holds for the build that listed it, and <c>--filter-uid</c> keeps
/// only those another filter chooses too, whichever kind it is. A file of arguments, named after <c>@</c>, takes any
/// number of them, a line each.
/// </remarks>
internal static class TestApplications
{
    /// <summary>The option that gives an application its tests by their ids.</summary>
    public const string ById = "--filter-uid";

    /// <summary>What an application exits with where it is given none of its tests.</summary>
    public const int NoTests = 8;

    /// <summary>What says the first platform that lists as JSON, to end a sentence that begins with what does not.</summary>
    private const string ListsAsJson = "Microsoft.Testing.Platform 2.5";

    /// <summary>The line an application's plain listing ends on.</summary>
    private static readonly Regex Found = LinearRegex.Compile(@"^Test discovery summary: found (?<count>\d+) test\(s\)");

    /// <summary>The reports an application may write of each test, as each is asked for, the one more of them write first.</summary>
    public static IReadOnlyList<string> Reports { get; } = ["--report-xunit-trx", "--report-trx"];

    /// <summary>The options that name a report's file, which every application of a leg would be given alike.</summary>
    private static readonly string[] ReportNames = [.. Reports.Select(report => report + "-filename")];

    /// <summary>Whether <paramref name="arguments"/> ask for a report of each test already.</summary>
    /// <param name="arguments">An application's arguments, or the command's that gives it them.</param>
    public static bool Reporting(IReadOnlyList<string> arguments) => arguments.Any(argument => Reports.Contains(argument, StringComparer.Ordinal));

    /// <summary>The one name <paramref name="arguments"/> give every application's report, where they do.</summary>
    /// <param name="arguments">The command's arguments.</param>
    public static string? ReportName(IReadOnlyList<string> arguments) => DotnetOptions.Values(arguments, ReportNames).LastOrDefault();

    /// <summary>Why the applications cannot be run in shards as <paramref name="arguments"/> give them, to end a sentence; null where they can.</summary>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="arguments">Their command's arguments, all of them.</param>
    public static string? Problem(SplitTests tests, IReadOnlyList<string> arguments)
        => arguments.Any(argument => DotnetOptions.Is(argument, ById)) ? $"its args give '{ById}', which is how each shard is given its tests"
            : arguments.Any(argument => DotnetOptions.Is(argument, DotnetOptions.MinimumExpected))
                ? $"its args give '{DotnetOptions.MinimumExpected}', a count of all the tests, of which each shard runs some"
                : DotnetOptions.Values(arguments, DotnetOptions.ResultsDirectory)
                    .Select(results => ShardReports.Apart(tests, results))
                    .FirstOrDefault(problem => problem is not null);

    /// <summary>The tests <paramref name="arguments"/> choose of the application <paramref name="application"/> starts, none of them run.</summary>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="application">What starts the application, its program and what stands before its own arguments.</param>
    /// <param name="named">The application, as a refusal names it.</param>
    /// <param name="arguments">Its own arguments.</param>
    /// <param name="cancellationToken">Stops the listing.</param>
    /// <exception cref="HarnessException">It could not list them, or not by the class each is of.</exception>
    public static async Task<IReadOnlyList<ApplicationTest>> ListAsync(
        SplitTests tests,
        TestCommand application,
        string named,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        var json = await AskAsync([.. arguments, "--list-tests", "json"]).ConfigureAwait(false);

        // None chosen is an answer, which it exits 8 over, and a listing of none.
        if (json.ExitCode is 0 or NoTests && Read(json.Output, OfPlatform) is { } listed)
        {
            return Classed(listed, named);
        }

        // An older platform: xUnit's own runner lists every test of the application, and the platform's plain listing
        // says which of them are chosen.
        var own = await AskAsync(["-automated", "-list", "full", "-preEnumerateTheories"]).ConfigureAwait(false);

        if (own.ExitCode != 0 || Read(own.Output, OfXunit) is not { } all)
        {
            throw new HarnessException(
                HarnessExit.Refused,
                $"'{named}' cannot list its tests as JSON, which says the class each is of: {json.Said}. No test was run. "
                + $"{ListsAsJson} can, and so can an xUnit v3 application's own runner.");
        }

        var shown = await AskAsync([.. arguments, "--list-tests"]).ConfigureAwait(false);

        return Chosen(all, shown.Output, out var why)
            ?? throw new HarnessException(
                HarnessExit.Refused,
                $"The tests of '{named}' could not be told apart by what each runs as: {why}. No test was run. "
                + $"{ListsAsJson} lists them as JSON, which says it.");

        Task<ShardAnswer> AskAsync(IReadOnlyList<string> asked)
            => tests.Ask(application with { Arguments = [.. application.Arguments, .. asked] }, cancellationToken);
    }

    /// <summary>The tests <paramref name="json"/> names as xUnit's own runner lists them, or null where it lists none so.</summary>
    /// <param name="json">What it wrote.</param>
    /// <param name="named">The application, as a refusal names it.</param>
    /// <exception cref="HarnessException">A test of it is of no class.</exception>
    public static IReadOnlyList<ApplicationTest>? ReadXunit(string json, string named)
        => Read(json, OfXunit) is { } listed ? Classed(listed, named) : null;

    /// <summary>
    /// The first report every one of <paramref name="applications"/> can write of each test, by what each says of itself -
    /// <see langword="null"/> where <paramref name="arguments"/> ask for one already.
    /// </summary>
    /// <param name="arguments">The command's arguments, all of them.</param>
    /// <param name="applications">What each said of its options.</param>
    /// <exception cref="HarnessException">There is none they all write.</exception>
    public static string? ReportOf(IReadOnlyList<string> arguments, IReadOnlyList<string> applications)
        => Reporting(arguments) ? null
            : Reports.FirstOrDefault(report => applications.All(said => LineEnds.Lines(said).Any(line => line.TrimStart().Split(' ')[0] == report)))
                ?? throw new HarnessException(
                    HarnessExit.Refused,
                    "The leg's test applications write no report of each test that every one of them writes alike - "
                    + $"{Reports[0]}, which xUnit v3 writes, or {Reports[1]} - so nothing would say which tests a shard ran. No test was "
                    + "run. Add the Microsoft.Testing.Extensions.TrxReport package to each of them.");

    /// <summary>The units of <paramref name="tests"/>: a class each, over every application it is in.</summary>
    /// <param name="tests">The tests of every application.</param>
    public static IReadOnlyList<TestUnit> UnitsOf(IEnumerable<ApplicationTest> tests)
        => [.. tests
            .GroupBy(test => test.Class!, StringComparer.Ordinal)
            .Select(named => new TestUnit(named.Key, [.. named.Select(test => new ListedTest($"{test.Class}.{test.Method}", test.Id))]))];

    /// <summary>Writes the file that gives an application <paramref name="units"/>, and the argument that names it.</summary>
    /// <param name="files">The file system it is on.</param>
    /// <param name="run">The run it is for.</param>
    /// <param name="units">The units.</param>
    public static string Given(IFileSystem files, ShardRun run, IReadOnlyList<TestUnit> units)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(run);

        files.WriteAllTextAtomic(run.Given, string.Concat(units.SelectMany(unit => unit.Tests).Select(test => test.Given).Distinct(StringComparer.Ordinal).Prepend(ById).Select(line => line + "\n")));

        return "@" + run.Given;
    }

    /// <summary>
    /// Those of <paramref name="all"/> that <paramref name="listing"/> shows, or null, with why, where that cannot be told:
    /// a shown name of several tests chooses them only where it is shown as often as there are of them.
    /// </summary>
    private static IReadOnlyList<ApplicationTest>? Chosen(IReadOnlyList<ApplicationTest> all, string listing, out string? why)
    {
        var lines = LineEnds.Lines(listing);
        var end = lines.TakeWhile(line => !Found.IsMatch(line)).Count();

        if (end == lines.Count)
        {
            why = "it does not say how many tests it found";
            return null;
        }

        var shown = lines.Take(end).Where(line => line.StartsWith("  ", StringComparison.Ordinal)).Select(line => line[2..]).ToList();
        var found = Found.Match(lines[end]).Groups["count"].Value;

        if (found != shown.Count.ToString(CultureInfo.InvariantCulture))
        {
            why = $"it says it found {found} tests and shows {shown.Count}";
            return null;
        }

        var known = all.ToLookup(test => test.Shown, StringComparer.Ordinal);
        var chosen = new List<ApplicationTest>();

        foreach (var name in shown.GroupBy(name => name, StringComparer.Ordinal))
        {
            var tests = known[name.Key].ToList();

            if (tests.Count == 0)
            {
                why = $"it shows a test as '{name.Key}', which its own runner lists none by";
                return null;
            }

            if (tests.Count != name.Count())
            {
                why = $"it shows {tests.Count} tests as '{name.Key}' and chooses {name.Count()} of them";
                return null;
            }

            chosen.AddRange(tests);
        }

        why = null;
        return chosen;
    }

    private static IReadOnlyList<ApplicationTest> Classed(IReadOnlyList<ApplicationTest> tests, string named)
        => tests.FirstOrDefault(test => test.Class is null) is { } classless
            ? throw new HarnessException(
                HarnessExit.Refused,
                $"'{named}' does not say the class its test '{classless.Shown}' is of, which its tests are split by. No test was run.")
            : tests;

    /// <summary>What <paramref name="json"/> lists, or null where it is no listing of the form <paramref name="tests"/> reads.</summary>
    private static IReadOnlyList<ApplicationTest>? Read(string json, Func<JsonElement, IEnumerable<ApplicationTest>?> tests)
    {
        try
        {
            using var document = JsonDocument.Parse(json, JsonDepth.Document);

            return tests(document.RootElement) is { } listed ? [.. listed] : null;
        }
        catch (Exception ex) when (ex is JsonException or FormatException)
        {
            return null;
        }
    }

    /// <summary>The platform's listing: an object whose <c>tests</c> each have a <c>uid</c> and, where it is known, a <c>type</c>.</summary>
    private static IEnumerable<ApplicationTest>? OfPlatform(JsonElement root)
        => root.ValueKind == JsonValueKind.Object && root.TryGetProperty("tests", out var tests) && tests.ValueKind == JsonValueKind.Array
            ? tests.EnumerateArray().Select(test =>
            {
                var type = test.TryGetProperty("type", out var said) && said.ValueKind == JsonValueKind.Object ? said : default;
                var named = TextOf(type, "typeName");

                return new ApplicationTest(
                    TextOf(test, "uid") ?? throw new FormatException("A test has no uid."),
                    named is null || TextOf(type, "methodName") is null ? null : TextOf(type, "namespace") is { Length: > 0 } space ? $"{space}.{named}" : named,
                    TextOf(type, "methodName"),
                    TextOf(test, "displayName") ?? string.Empty);
            })
            : null;

    /// <summary>xUnit's own listing: an array of tests, each with its <c>ID</c>, its <c>Class</c> and its <c>Method</c>.</summary>
    private static IEnumerable<ApplicationTest>? OfXunit(JsonElement root)
        => root.ValueKind == JsonValueKind.Array
            ? root.EnumerateArray().Select(test => new ApplicationTest(
                TextOf(test, "ID") ?? throw new FormatException("A test has no ID."),
                TextOf(test, "Method") is null ? null : TextOf(test, "Class"),
                TextOf(test, "Method"),
                TextOf(test, "DisplayName") ?? string.Empty))
            : null;

    private static string? TextOf(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}

/// <summary>One test an application listed.</summary>
/// <param name="Id">What the application knows it by, in the build that listed it.</param>
/// <param name="Class">The class it is of, with its namespace; <see langword="null"/> where the application does not say.</param>
/// <param name="Method">Its method; <see langword="null"/> where the application does not say.</param>
/// <param name="Shown">The name it is shown by.</param>
internal sealed record ApplicationTest(string Id, string? Class, string? Method, string Shown);
