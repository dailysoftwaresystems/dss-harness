using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Mutations;
using DssHarness.Core.Output;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// Jasmine's tests in shards, each spec a unit by its full name: listed by its <c>enumerate</c> command, given by an
/// anchored regular expression through <c>--filter</c>, and read back from a JUnit report a reporter of ours writes
/// through jasmine's own <c>--reporter=</c>. It is known by how it is started (<see cref="RunnerStart.OfNode(SplitTests, TestCommand, string, IReadOnlyList{string})"/>).
/// </summary>
/// <remarks>
/// <para>
/// Measured with jasmine 7.0.0 (jasmine-core 7.0.2) on Node.js 22.12.0 (<c>fixtures/shards/jasmine</c>). <c>enumerate</c>
/// loads the configuration's requires, helpers and specs, runs nothing, and prints the top suite's children as JSON
/// trees of <c>description</c> and <c>type</c>; it reads no option, so the configuration is given to it by the
/// <c>JASMINE_CONFIG_PATH</c> variable, and it names no file and tells no pending spec apart. A spec's full name is the
/// descriptions of the suites around it and its own joined by blanks; specs of one full name - in two files, say - are one
/// unit, which a filter runs together. <c>--filter</c> is a regular expression matched against the full name, not anchored;
/// given <c>^(?:name|name)$</c> with every name escaped it chooses exactly the units it names, and of several the last alone
/// is read.
/// </para>
/// <para>
/// Jasmine writes no report of each test that a file could hold, so the strategy gives it a reporter of its own
/// (<see cref="ShardReporters.Jasmine"/>), which becomes the only one and writes a JUnit file below the shard's results
/// directory, told by <see cref="ShardReporters.ReportVariable"/>: each spec the run ran or held pending, with its file, and
/// apart the name of each it left out. Spec files named on the command line replace the configuration's, and helpers and
/// requires named there are loaded beside its own, none of which <c>enumerate</c> can be told; <c>--filter-path</c> and
/// <c>--parallel</c> choose or part the tests each shard would again; each is refused before anything is built. jasmine
/// tells the reporter of every spec it defined, so a spec a shard's run defined that the listing does not name is said, and
/// the shard is red. A run that chooses nothing ends as one that passed (0 specs, measured); one of no spec at all ends 2.
/// </para>
/// </remarks>
public sealed class JasmineShards : ITestShardStrategy
{
    /// <summary>What a run's report is called where the leg's command names none of its own.</summary>
    public const string ReportName = "jasmine-junit.xml";

    /// <summary>What the reporter is written as, beside a shard's results directory.</summary>
    private const string ReporterFile = ".reporter.cjs";

    private const string Modules = "node_modules/jasmine/bin/jasmine.js";

    private const string Enumerate = "enumerate";

    private const string Filter = "--filter";
    private const string FilterPath = "--filter-path";
    private const string Reporter = "--reporter";
    private const string Config = "--config";

    /// <summary>The variable jasmine reads its configuration from, where no option names it.</summary>
    private const string ConfigVariable = "JASMINE_CONFIG_PATH";

    private static readonly string[] Commands = ["init", "examples", Enumerate, "help", "version", "-h", "-v"];

    private static readonly RunnerOptions Options = new()
    {
        Valued = RunnerOptions.Set("--filter --filter-path --helper --require --random --seed --config --reporter --parallel"),
        Flags = RunnerOptions.Set("--no-color --color --list-not-applicable --fail-fast --verbose"),
    };

    private static readonly Dictionary<string, string> Refused = new(StringComparer.Ordinal)
    {
        [Filter] = Chosen,
        [FilterPath] = Chosen,
        ["--parallel"] = Workers,
        [Reporter] = "with which it names a reporter of its own, and each shard is given the one that writes its report",
        ["--fail-fast"] = Stops,
        ["--helper"] = Loads,
        ["--require"] = Loads,
    };

    private const string Loads = "with which it loads a file beside its configuration's, which jasmine's listing cannot be told: name it in the configuration";

    /// <summary>What the reporter names a spec its run left out by, apart from the specs it ran.</summary>
    private const string Excluded = "excluded";

    private const string Chosen = "with which it chooses its specs again in each shard, and only the last given is read";
    private const string Workers = "with which it runs its spec files in workers of its own, and a shard's report is one process's";
    private const string Stops = "with which it stops at its first failure, and a shard would report fewer than it was dealt";

    /// <inheritdoc/>
    public string Runner => "jasmine";

    /// <inheritdoc/>
    /// <remarks>The reporter of ours is jasmine's only one, and prints a line a spec and no summary of jasmine's.</remarks>
    public bool PrintsItsSummary => false;

    /// <inheritdoc/>
    public IReadOnlyList<string> Frameworks => [Codebase.CodeTestFrameworks.Jasmine];

    /// <inheritdoc/>
    public bool RunsPrograms => false;

    /// <inheritdoc/>
    public NamedChoice Named(SplitTests tests, TestListing listing, string name) => NamedChoice.Unread("jasmine reads a name as a regular expression of JavaScript's, matched anywhere in a test's name, which is not read here");

    /// <inheritdoc/>
    public bool Matches(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return StartOf(tests, tests.Command) is not null;
    }

    /// <inheritdoc/>
    /// <remarks>Jasmine's own program, Node.js and the package managers that start it (<see cref="RunnerStart.ReadsNode"/>).</remarks>
    public bool Reads(string program) => RunnerStart.ReadsNode(program, "jasmine");

    /// <inheritdoc/>
    public string? Problem(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var start = StartOf(tests, tests.Command)!;
        var words = Options.Read(start.Own);

        return start.Problem
            ?? words.UnclearProblem
            ?? words.Refused(Refused)
            ?? (words.Targets.FirstOrDefault(target => Commands.Contains(target)) is { } command
                ? $"its args have jasmine run its '{command}' command, and not its specs alone"
                : null)
            ?? (words.Targets.FirstOrDefault(target => !IsSetting(target)) is { } file
                ? $"its args name the spec file '{file}', and jasmine's listing cannot be told it: name the file in the configuration's spec_files, or start jasmine without it"
                : null);
    }

    /// <inheritdoc/>
    public async Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var start = StartOf(tests, tests.Command)!;
        var config = Options.Read(start.Own).Values(Config).LastOrDefault();
        var environment = new Dictionary<string, string>(tests.Command.Environment, StringComparer.OrdinalIgnoreCase);

        if (config is not null)
        {
            environment[ConfigVariable] = Path.GetFullPath(config, tests.Start);
        }

        var answer = await tests.Ask(
            tests.Command with { Program = start.Program, Arguments = [.. start.Before, Enumerate], Environment = environment },
            cancellationToken).ConfigureAwait(false);

        if (answer.ExitCode != 0 || Specs(answer.Output) is not { } specs)
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"jasmine did not enumerate its specs as one JSON document: {answer.Said}. No test was run.");
        }

        // Specs of one full name are one unit, which a filter of that name runs together.
        return new TestListing([.. specs.GroupBy(name => name, StringComparer.Ordinal).Select(same => new TestUnit(same.Key, [.. same.Select(name => new ListedTest(name, name))]))]);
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
            names => Reported(tests, next(), names),
            joined: ($"{Filter}=^(?:)$", name => GivenText.LengthWithin($"{Regex.Escape(name)}|")));
    }

    /// <inheritdoc/>
    public IEnumerable<string> ListedAs(ReportedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);

        // A full name may hold a dot, which the JUnit reader takes for a class's end: the whole is the name.
        return [test.Full];
    }

    /// <inheritdoc/>
    /// <remarks>
    /// jasmine tells the reporter of every spec it defined, those its filter left out among them, which the report names
    /// apart: a spec it defined that no unit of the listing is - one a file the listing did not load defines - runs in no
    /// shard, and is said, so the shard is red, never a pass that ran less than the whole run. A report that cannot be read
    /// is said by its reading, as every shard's is.
    /// </remarks>
    public string? Otherwise(SplitTests tests, TestListing listing, ShardRun run)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(run);

        if (run.Report is not { } report)
        {
            return null;
        }

        var listed = listing.Units.Select(unit => unit.Name).ToHashSet(StringComparer.Ordinal);
        var unlisted = new SortedSet<string>(StringComparer.Ordinal);

        try
        {
            using var text = new StreamReader(UnfollowedFiles.OpenRead(tests.Files, run.Results, report), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            using var reader = JUnitReport.ReaderOf(text);

            JUnitReport.ElementsOf(reader, () => reader.LocalName == "property", property =>
            {
                if ((string?)property.Attribute("name") == Excluded && (string?)property.Attribute("value") is { } name && !listed.Contains(name))
                {
                    unlisted.Add(name);
                }
            });
        }
        catch (Exception ex) when (ex is XmlException or LinkOnTheWayException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }

        return unlisted.Count == 0
            ? null
            : $"jasmine defined {ReportText.Counted(unlisted.Count, "spec")} its listing does not name, which no shard runs: {Names.Line([.. unlisted], "its report")}. "
                + "Its listing loads what its configuration names, and nothing else";
    }

    /// <inheritdoc/>
    public IEnumerable<TestUnit> Holding(TestListing listing, AffectedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);

        return Holding(listing, test.Groups, test.Name);
    }

    /// <summary>
    /// The units that hold a test the graph lists by <paramref name="name"/> under the titles <paramref name="groups"/>: those
    /// whose full name is the titles and it joined by blanks, found by the listing's index of its units' names
    /// (<see cref="ListingIndex.Named"/>). A title code makes answers none, for the listing names no file.
    /// </summary>
    /// <param name="listing">What <see cref="ListAsync"/> listed.</param>
    /// <param name="groups">The graph's titles of the suites around the test, outermost first; a <see langword="null"/> entry where code makes one.</param>
    /// <param name="name">The test's own title; <see langword="null"/> where code makes it.</param>
    internal IEnumerable<TestUnit> Holding(TestListing listing, IReadOnlyList<string?>? groups, string? name)
    {
        ArgumentNullException.ThrowIfNull(listing);

        return name is not null && (groups ?? []).All(group => group is not null)
            ? ListingIndex.Named(listing, string.Join(' ', [.. (groups ?? []).Select(group => group!), name]))
            : [];
    }

    /// <summary>
    /// How <paramref name="command"/> starts jasmine, read in <paramref name="tree"/>; null where it does not, or not so
    /// that it is known: what a filter's units are given as, and what it is given already, is told by it
    /// (<see cref="FilterUnits"/>).
    /// </summary>
    /// <param name="tree">Where the command starts, and its files; <see langword="null"/> where that is not known.</param>
    /// <param name="command">The command.</param>
    internal static RunnerStart? StartIn(RunnerTree? tree, TestCommand command) => RunnerStart.OfNode(tree, command, "jasmine", Modules);

    private static RunnerStart? StartOf(SplitTests tests, TestCommand command) => RunnerStart.OfNode(tests, command, "jasmine", Modules);

    /// <summary>
    /// <paramref name="run"/>, once, of the specs given, with the reporter of ours beside its results directory and its
    /// JUnit report below it.
    /// </summary>
    /// <param name="tests">The leg's tests.</param>
    /// <param name="run">The run, made as any is.</param>
    /// <param name="names">The full names of the specs it is given.</param>
    private static ShardRun Reported(SplitTests tests, ShardRun run, IReadOnlyList<string> names)
    {
        var start = StartOf(tests, run.Command)!;
        var words = Options.Read(start.Own);
        var report = Path.Combine(run.Results, ReportName);
        var reporter = ShardReporters.Write(tests.Files, run, ShardReporters.Jasmine, ReporterFile);
        var environment = new Dictionary<string, string>(run.Command.Environment, StringComparer.OrdinalIgnoreCase)
        {
            [ShardReporters.ReportVariable] = report,
        };

        return run with
        {
            Command = start.Giving(run.Command, words.With([$"{Filter}=^(?:{string.Join('|', names.Select(Regex.Escape))})$", $"{Reporter}={reporter}"])) with { Environment = environment },
            Report = ShardReports.At(tests, report),
        };
    }

    /// <summary>Whether <paramref name="target"/> sets a variable for the run, as jasmine reads <c>NAME=value</c>, rather than naming a spec file.</summary>
    /// <param name="target">An argument that is no option.</param>
    private static bool IsSetting(string target) => target.Contains('=', StringComparison.Ordinal);

    /// <summary>The full names of every spec of the trees <paramref name="text"/> enumerates; null where it is none.</summary>
    /// <param name="text">The JSON jasmine printed.</param>
    private static IReadOnlyList<string>? Specs(string text)
    {
        try
        {
            return JsonDepth.ParseNode(text) is JsonArray roots ? [.. roots.SelectMany(root => Named(root as JsonObject, []))] : null;
        }
        catch (JsonException)
        {
            return null;
        }

        static IEnumerable<string> Named(JsonObject? node, IReadOnlyList<string> around)
        {
            if (ResultFiles.TextOf(ResultFiles.Member(node, "description")) is not { } description)
            {
                return [];
            }

            var full = string.Join(' ', [.. around, description]);

            return ResultFiles.TextOf(ResultFiles.Member(node, "type")) == "suite"
                ? (ResultFiles.Member(node, "children") as JsonArray ?? []).SelectMany(child => Named(child as JsonObject, [.. around, description]))
                : [full];
        }
    }
}
