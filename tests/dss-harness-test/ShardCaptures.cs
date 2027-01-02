using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// What the runners that are started by no .NET really listed and reported of a project of tests
/// (<see cref="ShardProjects"/>), answered as a leg's shards ask it: the one owner of how each capture in
/// <c>fixtures/shards</c> answers its strategy, read by <see cref="ShardCapturesTests"/> and by the selection's fixtures
/// (<see cref="AffectedStrategyTests"/>). A capture is only ever what its runner wrote, with where the project stood named
/// <see cref="Root"/>; a test of one not made is red, never skipped (<see cref="Captured"/>).
/// </summary>
internal sealed class ShardCaptures : IDisposable
{
    /// <summary>
    /// Where each capture says its project stood, as its runner spells it: with <c>\</c>, with <c>/</c>, or with <c>\\</c>
    /// inside JSON.
    /// </summary>
    private const string Root = @"D:\a\app\app";

    /// <summary>Where Dart's and Flutter's captures say their project stood: their runners spell a whole path with <c>/</c>.</summary>
    private const string RootWithSlashes = "D:/a/app/app";

    private readonly TempDirectory _temp = new();

    /// <summary>Where the tests start: where a project whose strategy reads its own files is written.</summary>
    public TempDirectory Temp => _temp;

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// What the strategy of <paramref name="folder"/>'s runner lists of its project by what was captured of it, as a leg's
    /// shards list it: the fixture of its strategy in the selection's registry test (<see cref="AffectedStrategyTests"/>),
    /// which fails where nothing is captured - a strategy with no fixture is red there, never passed over.
    /// </summary>
    /// <param name="folder">Its captures' directory.</param>
    /// <param name="cancellationToken">Stops the listing.</param>
    public async Task<TestListing> ListedAsync(string folder, CancellationToken cancellationToken)
    {
        var capture = Of(folder);

        Captured(folder, capture.Strategy, Directory.Exists);

        if (capture.Here)
        {
            capture.Project.WriteTo(_temp);
        }

        return await capture.Strategy.ListAsync(Tests(capture), cancellationToken);
    }

    /// <summary>
    /// A capture's text. Dart's names its files by the paths of the system it was made on, from where its tests start, which
    /// here is a directory of this one: they are told by a <c>/</c>, which every system reads. Flutter's names them whole,
    /// below where its project stood: here, for their strategy reads the project's own files, written here.
    /// </summary>
    public string Text(string folder, string capture)
    {
        var text = ShardFixtures.Text(folder, capture);

        return Path.GetExtension(capture) == ".jsonl"
            ? text.Replace(@"\\", "/", StringComparison.Ordinal).Replace(RootWithSlashes, _temp.Path.Replace('\\', '/'), StringComparison.Ordinal)
            : text;
    }

    /// <summary>
    /// Fails where <paramref name="folder"/> holds nothing captured of <paramref name="strategy"/>'s runner, as
    /// <paramref name="exists"/> says of its directory: a fixture listed from its runner's real output has none else.
    /// </summary>
    /// <param name="folder">Its captures' directory.</param>
    /// <param name="strategy">The strategy whose runner it is of.</param>
    /// <param name="exists">Whether a directory is there.</param>
    public static void Captured(string folder, ITestShardStrategy strategy, Func<string, bool> exists)
    {
        if (!exists(ShardFixtures.PathOf(folder)))
        {
            Assert.Fail($"{strategy.Runner}'s fixture is listed from its runner's real output, and none is in fixtures/shards/{folder}.");
        }
    }

    /// <summary>What is captured of a runner, and where its listing is asked to go.</summary>
    public Capture Of(string folder)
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
            "jest" => new(new JestShards(), ShardProjects.Jest, "npx|jest", "report.json", (command, _) => command.Arguments.Contains("--showConfig")
                ? new ShardAnswer(0, "{\n  \"configs\": [{ \"runner\": \"/t/node_modules/jest-runner/build/index.js\" }],\n  \"globalConfig\": { \"maxWorkers\": 63 }\n}\n", string.Empty)
                : Said("list.txt")),
            "vitest" => new(
                new VitestShards(),
                ShardProjects.Vitest,
                "npx|vitest|run",
                "report.json",

                // Its version, no project of one worker, every file, and those the path of a.test.js chooses.
                (command, at) => at == 0 ? Said("version.txt")
                    : !command.Arguments.Any(argument => argument.StartsWith("--json=", StringComparison.Ordinal)) ? NoneLimited(command.Environment[ShardReporters.ReportVariable]!)
                    : Written(command.Arguments.Any(argument => argument.EndsWith("a.test.js", StringComparison.Ordinal)) ? "chosen.json" : "list.json", After(command, "--json="))),
            "playwright" => new(
                new PlaywrightShards(),
                ShardProjects.Playwright,
                "npx|playwright|test",
                "report.json",
                (command, at) =>
                {
                    // The first asks which projects have one worker too, by the reporter beside.
                    if (command.Environment.TryGetValue(ShardReporters.ReportVariable, out var limits) && limits is not null)
                    {
                        NoneLimited(limits);
                    }

                    return Written(at == 0 ? "list.json" : $"list-{ProjectOf(command)}.json", command.Environment["PLAYWRIGHT_JSON_OUTPUT_FILE"]);
                }),
            "dart" => new(new DartShards(), ShardProjects.Dart, "dart|test", "report.jsonl", Loaded) { Here = true },
            "flutter" => new(new FlutterShards(), ShardProjects.Flutter, "flutter|test", "report.jsonl", Loaded) { Here = true },
            "phpunit" => new(new PhpUnitShards(), ShardProjects.PhpUnit, "php|vendor/bin/phpunit", "report.xml", (command, _) => Written("list.xml", After(command, "--list-tests-xml="))),
            _ => throw new ArgumentOutOfRangeException(nameof(folder), folder, "It has no captures."),
        };

        ShardAnswer Loaded(TestCommand command, int at) => Written("list.jsonl", After(command, "--file-reporter=json:"));

        ShardAnswer Said(string capture) => new(0, Text(folder, capture), string.Empty);

        ShardAnswer Written(string capture, string path, string printed = "")
        {
            File.WriteAllText(path, Text(folder, capture));
            return new ShardAnswer(0, printed, string.Empty);
        }

        ShardAnswer NoneLimited(string path)
        {
            File.WriteAllText(path, "[]");
            return new ShardAnswer(0, string.Empty, string.Empty);
        }

        // What follows an option, the last time it is given.
        static string After(TestCommand command, string option)
            => command.Arguments.Last(argument => argument.StartsWith(option, StringComparison.Ordinal))[option.Length..];

        // The project whose file is asked about, its blanks taken out.
        static string ProjectOf(TestCommand command)
            => File.ReadLines(After(command, "--test-list=")).First().Split(']')[0][1..].Replace(" ", string.Empty, StringComparison.Ordinal);
    }

    public SplitTests Tests(Capture capture)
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
    public sealed record Capture(ITestShardStrategy Strategy, ShardProject Project, string Command, string Report, Func<TestCommand, int, ShardAnswer> Answer)
    {
        /// <summary>Whether its strategy reads the project's own files, which are written where its tests start.</summary>
        public bool Here { get; init; }
    }
}
