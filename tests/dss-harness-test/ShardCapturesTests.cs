using System.Text;
using System.Xml.Linq;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// What the runners that are started by no .NET really listed and reported of a project of tests
/// (<see cref="ShardProjects"/>), read as a leg's shards read it. A capture is only ever what its runner wrote, with where
/// the project stood named <see cref="Root"/>: until a runner's is made, its test here is skipped and says so.
/// </summary>
/// <remarks>
/// Each is of the project's whole run, or of the listing its strategy asks for, in <c>fixtures/shards</c> by the name
/// given here; a listing Playwright wrote of one project's file is named for that project as well. GoogleTest's are of
/// <see cref="ShardProjects.GoogleTest"/>; Catch2's are of <see cref="ShardProjects.Catch2Names"/>, a program its strategy
/// refuses to split, and so are held to that refusal; PHPUnit's are of 13.4 and of 10.5.
/// </remarks>
public sealed class ShardCapturesTests : IDisposable
{
    /// <summary>
    /// Where each capture says its project stood, as its runner spells it: with <c>\</c>, with <c>/</c>, or with <c>\\</c>
    /// inside JSON.
    /// </summary>
    private const string Root = @"D:\a\app\app";

    /// <summary>Where Dart's and Flutter's captures say their project stood: their runners spell a whole path with <c>/</c>.</summary>
    private const string RootWithSlashes = "D:/a/app/app";

    private readonly TempDirectory _temp = new();

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// A runner's listing holds the project's units, its report every test of them, and each of those is one it listed:
    /// what a leg's shards are held to.
    /// </summary>
    /// <param name="folder">Its captures' directory.</param>
    [Theory]
    [InlineData("googletest")]
    [InlineData("jest")]
    [InlineData("vitest")]
    [InlineData("playwright")]
    [InlineData("dart")]
    [InlineData("flutter")]
    [InlineData("phpunit")]
    [InlineData("phpunit-10")]
    public async Task What_a_runner_reports_is_what_it_listed(string folder)
    {
        var capture = Of(folder);

        Need(folder, capture.Strategy);

        if (capture.Here)
        {
            capture.Project.WriteTo(_temp);
        }

        var tests = Tests(capture);
        var listing = await capture.Strategy.ListAsync(tests, TestContext.Current.CancellationToken);
        var sources = new SourceFiles(tests.Files, tests.Start);
        var reported = new List<ReportedTest>();

        Assert.Equal(capture.Project.Units, listing.Units.Select(unit => unit.Name).Order(StringComparer.Ordinal));
        Assert.Null(ResultFiles.ReadTests(() => new MemoryStream(Encoding.UTF8.GetBytes(Text(folder, capture.Report))), reported.Add));
        Assert.Equal(capture.Project.Reports, reported.Where(test => !test.Loaded).Select(test => test.Full).Order(StringComparer.Ordinal));

        var names = listing.Units.SelectMany(unit => unit.Names).Concat(listing.Needed).ToHashSet(StringComparer.Ordinal);

        // A test that was listed by none of them is told as none here.
        Assert.Equal(
            names.Order(StringComparer.Ordinal),
            reported.Select(test => capture.Strategy.ListedAs(test.Source is { } source ? test with { Source = sources.Name(source) } : test).FirstOrDefault(names.Contains) ?? "none")
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal));
    }

    /// <summary>What a GoogleTest program prints as it lists its tests, where it writes no XML, holds the same ones.</summary>
    [Fact]
    public async Task A_list_GoogleTest_prints_holds_the_same_tests()
    {
        var capture = Of("googletest");

        Need("googletest", capture.Strategy);

        var printed = capture with { Answer = (_, _) => new ShardAnswer(0, ShardFixtures.Text("googletest", "printed.txt"), string.Empty) };
        var listing = await capture.Strategy.ListAsync(Tests(printed), TestContext.Current.CancellationToken);

        Assert.Equal(capture.Project.Units, listing.Units.Select(unit => unit.Name).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A Catch2 program that lists a test named across two lines is refused as it is listed, naming that test, and no test of
    /// it is run: no line of the file a shard's tests are given in can choose it. The listing it wrote and printed is the real
    /// program's, whose every test it names, and its report of its whole run names each of them once.
    /// </summary>
    [Fact]
    public async Task A_Catch2_program_that_lists_a_name_of_two_lines_is_refused_naming_it()
    {
        var capture = Of("catch2");

        Need("catch2", capture.Strategy);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => capture.Strategy.ListAsync(Tests(capture), TestContext.Current.CancellationToken));
        var reported = new List<ReportedTest>();

        Assert.Equal(
            (HarnessExit.CommandFailed,
                "Catch2 lists 'over\ntwo lines', and it chooses no test by a name that is empty, begins or ends with '*', begins with 'exclude:' "
                + "or is of several lines. Give it another name. No test was run."),
            (refused.ExitCode, refused.Message));

        // The listing is read here as the XML it is, for its strategy reads no further than the name it refuses.
        Assert.Equal(
            capture.Project.Units,
            XDocument.Parse(Text("catch2", "list.xml")).Descendants("Name").Select(name => name.Value).Order(StringComparer.Ordinal));
        Assert.Null(ResultFiles.ReadTests(() => new MemoryStream(Encoding.UTF8.GetBytes(Text("catch2", capture.Report))), reported.Add));
        Assert.Equal(capture.Project.Reports, reported.Select(test => test.Full).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// PHPUnit 10.5 lists every test whatever filter or group its command gives with the listing, and says that it passed
    /// over that option: what it printed is refused, naming the option, and no test is run.
    /// </summary>
    /// <param name="printed">What it printed as it wrote that listing.</param>
    /// <param name="option">The option its command gave, with its value.</param>
    [Theory]
    [InlineData("filtered.txt", "--filter|CartTest")]
    [InlineData("grouped.txt", "--group|default")]
    public async Task What_PHPUnit_10_says_of_a_listing_that_passes_over_its_command_is_refused(string printed, string option)
    {
        var capture = Of("phpunit-10");

        Need("phpunit-10", capture.Strategy);

        var said = capture with
        {
            Command = $"{capture.Command}|{option}",
            Answer = (command, at) => capture.Answer(command, at) with { Output = ShardFixtures.Text("phpunit-10", printed) },
        };
        var refused = await Assert.ThrowsAsync<HarnessException>(() => capture.Strategy.ListAsync(Tests(said), TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.CommandFailed, $"PHPUnit lists its tests whatever '{option.Split('|')[0]}' chooses, as 11.5 and later do not. No test was run."),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// A capture's text. Dart's names its files by the paths of the system it was made on, from where its tests start, which
    /// here is a directory of this one: they are told by a <c>/</c>, which every system reads. Flutter's names them whole,
    /// below where its project stood: here, for their strategy reads the project's own files, written here.
    /// </summary>
    private string Text(string folder, string capture)
    {
        var text = ShardFixtures.Text(folder, capture);

        return Path.GetExtension(capture) == ".jsonl"
            ? text.Replace(@"\\", "/", StringComparison.Ordinal).Replace(RootWithSlashes, _temp.Path.Replace('\\', '/'), StringComparison.Ordinal)
            : text;
    }

    /// <summary>Skips a test of a runner whose output is still to be captured.</summary>
    private static void Need(string folder, ITestShardStrategy strategy)
        => Assert.SkipUnless(
            Directory.Exists(ShardFixtures.PathOf(folder)),
            $"Waits for real output of {strategy.Runner}: none is captured yet in fixtures/shards/{folder}, and none is ever made up.");

    /// <summary>What is captured of a runner, and where its listing is asked to go.</summary>
    private Capture Of(string folder)
    {
        return folder switch
        {
            // Each prints its list as it writes it: GoogleTest as it prints one alone, Catch2 as it writes it.
            "googletest" => new(
                new GoogleTestShards(),
                ShardProjects.GoogleTest,
                "./units|--gtest_color=no",
                "report.xml",
                (command, _) => Written("list.xml", After(command, "--gtest_output=xml:"), Text(folder, "printed.txt"))),
            "catch2" => new(
                new Catch2Shards(),
                ShardProjects.Catch2Names,
                "./units|--allow-running-no-tests",
                "report.xml",
                (command, _) => Written("list.xml", command.Arguments.First(argument => argument.StartsWith("--reporter=xml::out=", StringComparison.Ordinal))["--reporter=xml::out=".Length..], Text(folder, "list.xml"))),
            "jest" => new(new JestShards(), ShardProjects.Jest, "npx|jest", "report.json", (_, _) => Said("list.txt")),
            "vitest" => new(
                new VitestShards(),
                ShardProjects.Vitest,
                "npx|vitest|run",
                "report.json",

                // Its version, every file, and those the path of a.test.js chooses.
                (command, at) => at == 0 ? Said("version.txt") : Written(at == 1 ? "list.json" : "chosen.json", After(command, "--json="))),
            "playwright" => new(
                new PlaywrightShards(),
                ShardProjects.Playwright,
                "npx|playwright|test",
                "report.json",
                (command, at) => Written(at == 0 ? "list.json" : $"list-{ProjectOf(command)}.json", command.Environment["PLAYWRIGHT_JSON_OUTPUT_FILE"])),
            "dart" => new(new DartShards(), ShardProjects.Dart, "dart|test", "report.jsonl", Loaded) { Here = true },
            "flutter" => new(new FlutterShards(), ShardProjects.Flutter, "flutter|test", "report.jsonl", Loaded) { Here = true },
            // 13.4's, and 10.5's, whose listing is of its own form.
            "phpunit" or "phpunit-10" => new(new PhpUnitShards(), ShardProjects.PhpUnit, "php|vendor/bin/phpunit", "report.xml", (command, _) => Written("list.xml", After(command, "--list-tests-xml="))),
            _ => throw new ArgumentOutOfRangeException(nameof(folder), folder, "It has no captures."),
        };

        ShardAnswer Loaded(TestCommand command, int at) => Written("list.jsonl", After(command, "--file-reporter=json:"));

        ShardAnswer Said(string capture) => new(0, Text(folder, capture), string.Empty);

        ShardAnswer Written(string capture, string path, string printed = "")
        {
            File.WriteAllText(path, Text(folder, capture));
            return new ShardAnswer(0, printed, string.Empty);
        }

        // What follows an option, the last time it is given.
        static string After(TestCommand command, string option)
            => command.Arguments.Last(argument => argument.StartsWith(option, StringComparison.Ordinal))[option.Length..];

        // The project whose file is asked about, its blanks taken out.
        static string ProjectOf(TestCommand command)
            => File.ReadLines(After(command, "--test-list=")).First().Split(']')[0][1..].Replace(" ", string.Empty, StringComparison.Ordinal);
    }

    private SplitTests Tests(Capture capture)
    {
        var words = capture.Command.Split('|');
        var tests = Shards.Tests(_temp.Path, words[0], _ => words[1..], new Answers(capture.Answer));

        return capture.Here ? tests : tests with { Start = Root };
    }

    /// <summary>What is captured of one runner.</summary>
    /// <param name="Strategy">Its strategy.</param>
    /// <param name="Project">The project it is of.</param>
    /// <param name="Command">The command that starts it.</param>
    /// <param name="Report">The report of the project's whole run.</param>
    /// <param name="Answer">Answers what its strategy asks by what was captured of it.</param>
    private sealed record Capture(ITestShardStrategy Strategy, ShardProject Project, string Command, string Report, Func<TestCommand, int, ShardAnswer> Answer)
    {
        /// <summary>Whether its strategy reads the project's own files, which are written where its tests start.</summary>
        public bool Here { get; init; }
    }
}
