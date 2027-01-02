using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Text;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// Mocha's tests in shards, each test a unit by its full title: listed by a dry run as the <c>json</c> reporter writes it,
/// given by an anchored regular expression through <c>--grep</c>, and read back from the <c>json</c> report of the run.
/// It is known by how it is started (<see cref="RunnerStart.OfNode(SplitTests, TestCommand, string, IReadOnlyList{string})"/>) and by an option only mocha takes.
/// </summary>
/// <remarks>
/// <para>
/// Measured with mocha 12.0.3 on Node.js 22.12.0 (<c>fixtures/shards/mocha</c>). A dry run runs no hook and no test and its
/// JSON names each test with its <c>fullTitle</c> - the titles of its suites and its own joined by blanks - and the file it
/// is in. <c>--grep</c> is matched against the full title, not anchored; given <c>^(?:title|title)$</c> with every title
/// escaped it chooses exactly the units it names. It reads a value that looks like <c>/re/flags</c> as a regular expression,
/// which an anchored one never is. Of several <c>--grep</c> the last alone is read, and <c>--grep</c> with <c>--fgrep</c> is
/// a usage error, so the command's own are refused. <c>--reporter-option output=</c> writes the report to a file.
/// </para>
/// <para>
/// The listing names a test that skips itself at run time as one that passes: the shard is held to its report, where it is
/// pending. A run that chooses nothing ends as one that passed unless <c>--fail-zero</c> is given, which is kept as the
/// command says it.
/// </para>
/// </remarks>
public sealed class MochaShards : ITestShardStrategy
{
    /// <summary>What a run's report is called where the leg's command names none of its own.</summary>
    public const string ReportName = "mocha.json";

    /// <summary>What a listing is written to, below its results directory.</summary>
    private const string ListName = "mocha-list.json";

    /// <summary>What the listing is written to, below its results directory.</summary>
    private const string DryRun = "--dry-run";

    private const string Grep = "--grep";
    private const string Fgrep = "--fgrep";
    private const string Reporter = "--reporter";
    private const string ReporterOption = "--reporter-option";
    private const string Json = "json";
    private const string Output = "output";

    private static readonly string[] Modules = ["node_modules/mocha/bin/mocha.js", "node_modules/mocha/mocha.js", "node_modules/.bin/mocha"];

    private static readonly Dictionary<string, string> Aliases = new(StringComparer.Ordinal)
    {
        ["-A"] = "--async-only",
        ["-b"] = "--bail",
        ["-c"] = "--color",
        ["--colors"] = "--color",
        ["-g"] = Grep,
        ["-f"] = Fgrep,
        ["-i"] = "--invert",
        ["-j"] = "--jobs",
        ["-O"] = ReporterOption,
        ["-R"] = Reporter,
        ["-r"] = "--require",
        ["-s"] = "--slow",
        ["-S"] = "--sort",
        ["-t"] = "--timeout",
        ["-u"] = "--ui",
        ["-w"] = "--watch",
        ["-W"] = "--watch-files",
    };

    private static readonly RunnerOptions Options = new()
    {
        // Handed no name in place of its command's own targets: a shard's tests are chosen inside an option's value or a file.
        Place = TargetPlace.Unsaid,
        Valued = RunnerOptions.Set("--config --fgrep --grep --package --reporter --ui --slow --timeout --retries --jobs"),
        Flags = RunnerOptions.Set(
            "--allow-uncaught --async-only --bail --check-leaks --clear-screen --color --delay --diff --dry-run --exit --fail-hook-affected-tests "
            + "--pass-on-failing-test-suite --fail-zero --forbid-only --forbid-pending --full-trace --inline-diffs --invert --list-interfaces "
            + "--list-reporters --no-colors --parallel --posix-exit-codes --recursive --sort --watch --watch-all --pass-with-no-tests"),
        Lists = RunnerOptions.Set("--extension --file --global --ignore --node-option --reporter-option --require --spec --watch-files --watch-ignore"),
        Named = option => Aliases.GetValueOrDefault(option, option),
    };

    private static readonly Dictionary<string, string> Refused = new(StringComparer.Ordinal)
    {
        [Grep] = Chosen,
        ["-g"] = Chosen,
        [Fgrep] = Chosen,
        ["-f"] = Chosen,
        ["--invert"] = Chosen,
        ["--watch"] = Waits,
        ["-w"] = Waits,
        ["--watch-all"] = Waits,
        ["--parallel"] = Workers,
        ["--jobs"] = Workers,
        ["--bail"] = Stops,
        ["--retries"] = Again,
        [DryRun] = "with which it reports its tests and runs none",
        ["--list-interfaces"] = "with which it lists and runs no test",
        ["--list-reporters"] = "with which it lists and runs no test",
    };

    private const string Chosen = "with which it chooses its tests again in each shard, and only the last given is read";
    private const string Waits = "with which it does not end";
    private const string Workers = "with which it runs its files in workers of its own, and a shard's report is one process's";
    private const string Stops = "with which it stops at its first failure, and a shard would report fewer than it was dealt";
    private const string Again = "with which it runs a failed test again, and its report would name it more often than it was listed";

    /// <inheritdoc/>
    public bool FailsWith(int? code) => code > 0 && code <= Most;

    /// <inheritdoc/>
    public string Runner => "mocha";

    /// <inheritdoc/>
    public string? TakesWhole => null;

    /// <inheritdoc/>
    /// <remarks>mocha has one reporter, the <c>json</c> one a shard's report is written by: its console holds no summary.</remarks>
    public bool PrintsItsSummary => false;

    /// <summary>The releases of mocha whose own code was read for what a run of it ends with.</summary>
    private static readonly RunnerReleases Releases = RunnerReleases.Lines("mocha", new Version(12, 0));

    /// <summary>The most failures mocha says by its exit code, which it ends with for more too.</summary>
    private const int Most = 255;

    /// <summary>With it, mocha ends 1 however many failed.</summary>
    private const string Posix = "--posix-exit-codes";

    /// <summary>Takes back what a configuration file or <c>MOCHA_OPTIONS</c> says of <see cref="Posix"/>.</summary>
    private const string NoPosix = "--no-posix-exit-codes";

    /// <summary>The line Node.js ends its word of an error nothing caught with, on stderr (seen of 26.15.1).</summary>
    private static readonly Regex Uncaught = LinearRegex.Compile(@"^Node\.js v[0-9]+\.[0-9]+\.[0-9]+\s*$");

    /// <inheritdoc/>
    /// <remarks>
    /// Read of mocha 12.0.3's own code (<c>run-helpers.cjs</c>, <c>mocha.cjs</c>, <c>runner.js</c>): it ends with how many
    /// failures it counted, 255 at most, one more where what its global teardown runs threw; and its JSON report counts those
    /// of its tests and of its hooks, a hook's named by no test (<see cref="LegRed.Unnamed"/>). An error nothing caught once its
    /// tests ended leaves that code as it is, for mocha sets it as Node.js ends, and is said on stderr alone. A configuration
    /// file or <c>MOCHA_OPTIONS</c> that asks for <see cref="Posix"/> has it only where mocha starts itself again for an option
    /// of Node.js's (<c>bin/mocha.js</c>), and the command's <see cref="NoPosix"/>, which each shard is given, takes it back.
    /// </remarks>
    public string? Tells
        => $"its exit code, how many failures it counted, where that is as many as its JSON report counts and under {Most}, the most it says, {Posix} is not given, with which it ends 1 however many "
            + $"failed, and which a shard's {NoPosix} takes back where a configuration file asks for it, it says it is a final release {Releases.Said}, asked with --version, its report holds an outcome of each test it was dealt, and what it wrote to stderr, kept apart from its "
            + "stdout, holds no line of Node.js's version alone, with which Node.js ends its word of an error nothing caught";

    /// <inheritdoc/>
    public bool ShowsMore(RedRunEnded ended)
    {
        ArgumentNullException.ThrowIfNull(ended);

        return (ended.Unreported is null && Counted(ended).Failures is { } failures && ended.ExitCode != Math.Min(failures, Most)) || Threw(ended);
    }

    /// <inheritdoc/>
    public async Task<string?> BeyondAsync(RedRunEnded ended, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ended);

        if (ended.Unreported is { } unreported)
        {
            return unreported;
        }

        var start = StartOf(ended.Tests, ended.Command)!;

        if (Options.Read(start.Own).Gives(Posix))
        {
            return $"it was given {Posix}, with which mocha ends 1 however many failed";
        }

        var (counted, unread) = Counted(ended);

        if (unread is not null)
        {
            return unread;
        }

        if (counted is not { } failures)
        {
            return "its report does not count its failures";
        }

        if (ended.ExitCode != failures || failures >= Most)
        {
            return $"mocha ended {ended.Code}, and it ends with how many failures it counted, {Most} at most, where its report counts {failures.ToString(CultureInfo.InvariantCulture)}";
        }

        try
        {
            if (ended.Output.Errors is not { } errors)
            {
                return "what it wrote to stderr was not kept apart from what it wrote to stdout, so whether an error nothing caught came once its tests ended is not read";
            }

            if (Threw(errors))
            {
                return "it wrote to stderr what Node.js ends its word of an error nothing caught with, which mocha's exit code does not say";
            }
        }
        catch (Execution.PhaseOutputUnreadException ex)
        {
            return $"what it wrote to stderr could not be read: {ex.Message.TrimEnd('.')}";
        }

        return await Releases.UnreadAsync(ended, start.Program, [.. start.Before, "--version"], answer => answer.Trim(), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Whether what a run wrote to stderr holds what Node.js ends its word of an error nothing caught with.</summary>
    private static bool Threw(Execution.PhaseOutput errors) => errors.Lines().Any(line => Uncaught.IsMatch(line));

    /// <summary>Whether a run is known to have met an error nothing caught: false where its stderr was not kept apart or could not be read.</summary>
    private static bool Threw(RedRunEnded ended)
    {
        try
        {
            return ended.Output.Errors is { } errors && Threw(errors);
        }
        catch (Execution.PhaseOutputUnreadException)
        {
            return false;
        }
    }

    /// <summary>How many failures the report of a run counts, or why it could not be read; neither where it counts none.</summary>
    private static (int? Failures, string? Unread) Counted(RedRunEnded ended)
    {
        int? counted = null;
        var unread = ShardReports.SaysOfItsRun(ended.Tests.Files, ended.Tests.Root, ended.Report, stream => counted = Failures(stream));

        return (counted, unread);

        static int? Failures(Stream report)
            => JsonDepth.ParseDocument(report).RootElement is { ValueKind: JsonValueKind.Object } root
                && root.TryGetProperty("stats", out var stats) && stats.ValueKind == JsonValueKind.Object
                && stats.TryGetProperty("failures", out var failures) && failures.ValueKind == JsonValueKind.Number && failures.TryGetInt32(out var count) ? count : null;
    }

    /// <inheritdoc/>
    public IReadOnlyList<string> Frameworks => [Codebase.CodeTestFrameworks.Mocha];

    /// <inheritdoc/>
    public bool Matches(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return StartOf(tests, tests.Command) is not null;
    }

    /// <inheritdoc/>
    public string? Problem(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var words = Options.Read(StartOf(tests, tests.Command)!.Own);

        return words.UnclearProblem
            ?? words.Refused(Refused)
            ?? Outputs(words).Select(output => ShardReports.Apart(tests, output, tests.Start)).FirstOrDefault(problem => problem is not null);
    }

    /// <inheritdoc/>
    public async Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var start = StartOf(tests, tests.Command)!;
        var list = Path.Combine(tests.Results, ListName);

        tests.Delete(list);

        var answer = await tests.Ask(start.Giving(tests.Command, Options.Read(start.Own).With([DryRun, Reporter, Json, ReporterOption, $"{Output}={list}"], null, Reporter, ReporterOption, DryRun)), cancellationToken).ConfigureAwait(false);

        if (answer.ExitCode != 0 || !tests.Wrote(list))
        {
            throw new HarnessException(HarnessExit.CommandFailed, $"mocha did not list the tests it would run as one JSON document: {answer.Said}. No test was run.");
        }

        var listed = Listed(tests.ReadText(list));

        if (listed is not { Unread: null })
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"mocha's listing '{list}' could not be read: {listed?.Unread ?? "it holds no list of tests, each with its full title"}. No test was run.");
        }

        var sources = new SourceFiles(tests.Files, tests.Start);
        var units = listed.Tests
            .GroupBy(test => test.Full, StringComparer.Ordinal)
            .Select(same => (Same: same, Files: same.Select(test => test.File).OfType<string>().Select(sources.Name).Distinct(StringComparer.Ordinal).ToList()))
            .Select(unit => new TestUnit(unit.Same.Key, [.. unit.Same.Select(test => new ListedTest(test.Full, test.Full) { Off = test.Off })])
            {
                // A full title tests of several files share is one unit, which a filter runs in each.
                Source = unit.Files.FirstOrDefault(),
                Sources = unit.Files,
            })
            .ToList();

        return new TestListing(units)
        {
            MayBeGone = "a test that skips itself at run time is listed as one that passes",
        };
    }

    /// <inheritdoc/>
    public IReadOnlyList<ShardRun> Give(SplitTests tests, TestListing listing, IReadOnlyList<TestUnit> units, Func<ShardRun> next)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(units);
        ArgumentNullException.ThrowIfNull(next);
        ArgumentOutOfRangeException.ThrowIfZero(units.Count);

        return GivenText.Runs(
            Runner,
            units,
            unit => unit.Tests[0].Given,
            GivenText.RoomOf(tests.Command, StartOf(tests, tests.Command)!.ByShell),
            titles => Reported(tests, next(), titles),
            joined: ($"{Grep}=^(?:)$", title => GivenText.LengthWithin($"{Regex.Escape(title)}|")));
    }

    /// <inheritdoc/>
    public IEnumerable<string> ListedAs(ReportedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);

        // A hook's failure is no test, and Mocha lists only tests.
        return test.Loaded ? [] : [test.Name];
    }

    /// <inheritdoc/>
    public IEnumerable<TestUnit> Holding(TestListing listing, AffectedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);

        // The files that run it: a test a function makes for its caller runs in the caller's, never in the function's.
        IReadOnlyList<string> files = test.Files.Count > 0 ? test.Files : [test.Path];

        return files.SelectMany(file => Holding(listing, file, test.Groups, test.Name)).Distinct<TestUnit>(ReferenceEqualityComparer.Instance);
    }

    /// <inheritdoc/>
    /// <remarks>A unit that names no file (<see cref="SourceFiles.MayHold"/>): a test whose file no unit is, no unit holds.</remarks>
    public IEnumerable<UntoldUnit> MayHold(TestListing listing, UntoldAsk ask) => SourceFiles.MayHold(listing);

    /// <summary>
    /// The units that hold a test the graph lists by <paramref name="name"/> under the titles <paramref name="groups"/> in the
    /// file <paramref name="path"/>, for the listing names each test's file: those of that file whose full title is the titles
    /// and it joined by blanks, where neither is made by code, found by the listing's index of each file's units by their
    /// titles (<see cref="ListingIndex.OfFile(TestListing, string, string, Func{TestUnit, IEnumerable{string}}, string)"/>);
    /// where code makes a title, every unit of that file.
    /// </summary>
    /// <param name="listing">What <see cref="ListAsync"/> listed.</param>
    /// <param name="path">The test's file, from the tree's root.</param>
    /// <param name="groups">The graph's titles of the suites around the test, outermost first; a <see langword="null"/> entry where code makes one.</param>
    /// <param name="name">The test's own title; <see langword="null"/> where code makes it.</param>
    internal IEnumerable<TestUnit> Holding(TestListing listing, string path, IReadOnlyList<string?>? groups, string? name)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(path);

        return name is not null && (groups ?? []).All(group => group is not null)
            ? ListingIndex.OfFile(listing, path, nameof(MochaShards), unit => [unit.Name], string.Join(' ', (groups ?? []).Select(group => group!).Append(name)))
            : ListingIndex.OfFile(listing, path);
    }

    /// <summary>
    /// How <paramref name="command"/> starts mocha, read in <paramref name="tree"/>; null where it does not, or not so that it is
    /// known: what a filter's units are given as, and what it is given already, is told by it (<see cref="FilterUnits"/>).
    /// </summary>
    /// <param name="tree">Where the command starts, and its files; <see langword="null"/> where that is not known.</param>
    /// <param name="command">The command.</param>
    internal static RunnerStart? StartIn(RunnerTree? tree, TestCommand command) => RunnerStart.OfNode(tree, command, "mocha", Modules);

    private static RunnerStart? StartOf(SplitTests tests, TestCommand command) => RunnerStart.OfNode(tests, command, "mocha", Modules);

    /// <summary><paramref name="run"/>, once, of the tests given, with the JSON report below its own results directory in place of any output its command names.</summary>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="run">The run, made as any is.</param>
    /// <param name="titles">The full titles of the tests it is given.</param>
    private static ShardRun Reported(SplitTests tests, ShardRun run, IReadOnlyList<string> titles)
    {
        var words = Options.Read(StartOf(tests, run.Command)!.Own);
        var report = Path.Combine(run.Results, ReportName);

        // The command's own word stands: mocha takes it whatever else it is given.
        IReadOnlyList<string> counted = words.Gives(Posix, NoPosix) ? [] : [NoPosix];

        return run with
        {
            Command = StartOf(tests, run.Command)!.Giving(run.Command, words.With([$"{Grep}=^(?:{string.Join('|', titles.Select(Regex.Escape))})$", .. counted, Reporter, Json, ReporterOption, $"{Output}={report}"], null, Reporter, ReporterOption)),
            Report = ShardReports.At(tests, report, tests.Start),
        };
    }

    /// <summary>Where the command has its reporter write, as it says so.</summary>
    /// <param name="words">The command's own arguments, read.</param>
    private static IEnumerable<string> Outputs(RunnerWords words)
        => words.Values(ReporterOption).Where(value => value.StartsWith($"{Output}=", StringComparison.Ordinal)).Select(value => value[(Output.Length + 1)..]);

    /// <summary>
    /// The tests of a dry run's JSON: each once by its full title, with its file, and whether it is one the run would not run,
    /// as Mocha's JSON says that of a report too (<see cref="ResultFiles.MochaNotRun"/>); null where the JSON holds no list of
    /// tests each with its full title; and why it is no JSON, where it is none - a break of its syntax, or a string of it that
    /// is no Unicode text, in the words of the one owner of JSON's reading (<see cref="JsonDepth"/>).
    /// </summary>
    /// <param name="text">The JSON.</param>
    private static DryRunTests? Listed(string text)
    {
        try
        {
            if (JsonDepth.ParseNode(text, JsonDepth.LastStands) is not JsonObject document || document["tests"] is not JsonArray tests)
            {
                return null;
            }

            var listed = tests.ToList();
            var off = ResultFiles.MochaNotRun(listed, document["pending"] as JsonArray ?? []);
            var found = listed
                .Select((test, at) => (Full: ResultFiles.TextOf(ResultFiles.Member(test, "fullTitle")), File: ResultFiles.TextOf(ResultFiles.Member(test, "file")), Off: off[at]))
                .ToList();

            return found.TrueForAll(test => test.Full is not null) ? new DryRunTests([.. found.Select(test => new Test(test.Full!, test.File, test.Off))], null) : null;
        }
        catch (JsonException ex)
        {
            return new DryRunTests([], $"it is no JSON: {ex.Message}");
        }
    }

    private sealed record Test(string Full, string? File, bool Off);

    private sealed record DryRunTests(IReadOnlyList<Test> Tests, string? Unread);
}
