using DssHarness.Core.Configuration;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// The same over the runners that are started by no .NET: each runs its project (<see cref="ShardProjects"/>) whole and in
/// shards. Few machines that test this repository hold them, so a test is skipped where its runner, or a package of its
/// project's, is not on this machine already: nothing is fetched, nothing is sent, and nothing is written into a cache of
/// the machine's user's - npm looks for no newer npm, which it does even offline, and writes no log of its run, which it
/// keeps in the cache it reads the packages from (<see cref="NpmInstall"/>); Flutter looks for no newer Flutter, which it
/// does every third day by fetching its own repository (<see cref="FlutterQuiet"/>); and Dart and Flutter send no
/// analytics, which they do where the machine's user lets them - each told so for its own run, no setting of the machine's
/// changed. What Flutter writes into its own installation as it runs - its lock and the stamps of what it holds - is its
/// own; one whose installation lacks a part fetches it, as any install does, and such a machine lacks the runner. A machine
/// that says it is meant to hold them all, as one of the continuous integration runners does, fails the test instead, and
/// there a project's packages are fetched (<see cref="BuildTools.RunnersVariable"/>).
/// </summary>
public sealed partial class ShardsEndToEndTests
{
    /// <summary>The program a project of C++ is built into its leg's build directory (<see cref="ShardProjects.GoogleTest"/>, <see cref="ShardProjects.Catch2"/>).</summary>
    private const string Program = "units";

    /// <summary>
    /// A GoogleTest program runs, in four shards, every test of its whole run, in each form GoogleTest names one, a disabled
    /// one told as it tells it; its failing test fails the leg as it fails the whole run, and only the shard dealt it.
    /// </summary>
    [Fact]
    public Task AGoogleTestProgramsShards_AreItsRunThatWasNotSplit()
        => AreTheWholeRunAsync(
            ShardProjects.GoogleTest,
            "gtest.xml",
            BuiltAsync,
            _ => new TestInvocation
            {
                Runner = OfTheBuild(Program),
                WorkingDirectory = "{buildDir}",
                Args = ["--gtest_output=xml:{resultsDir}/gtest.xml"],
                SuccessPattern = @"\[  PASSED  \]",
            },
            exit: HarnessExit.CommandFailed);

    /// <summary>A Catch2 program runs, in four shards, every test of its whole run, whatever its tests are named: two whose names differ in their case alone in one.</summary>
    [Fact]
    public Task ACatch2ProgramsShards_AreItsRunThatWasNotSplit()
        => AreTheWholeRunAsync(
            ShardProjects.Catch2,
            "catch2.xml",
            BuiltAsync,
            _ => new TestInvocation
            {
                Runner = OfTheBuild(Program),
                WorkingDirectory = "{buildDir}",
                Args = ["--reporter", "console", "--reporter", "xml::out={resultsDir}/catch2.xml"],
                SuccessPattern = "passed",
            });

    /// <summary>jest runs, in four shards, every file of its whole run, whatever it is named.</summary>
    [Fact]
    public Task JestsShards_AreItsRunThatWasNotSplit()
        => AreTheWholeRunAsync(
            ShardProjects.Jest,
            "jest.json",
            InstalledAsync,
            harness => Node(harness, "jest/bin/jest.js", "--json", "--outputFile={resultsDir}/jest.json"));

    /// <summary>vitest runs, in four shards, every file of its whole run, two that one path chooses in one of them.</summary>
    [Fact]
    public Task VitestsShards_AreItsRunThatWasNotSplit()
        => AreTheWholeRunAsync(
            ShardProjects.Vitest,
            "vitest.json",
            InstalledAsync,
            harness => Node(harness, "vitest/vitest.mjs", "run", "--reporter=default", "--reporter=json", "--outputFile.json={resultsDir}/vitest.json"));

    /// <summary>Playwright runs, in four shards, every file of each project of its whole run, and a project another needs in each shard that needs it.</summary>
    [Fact]
    public Task PlaywrightsShards_AreItsRunThatWasNotSplit()
        => AreTheWholeRunAsync(
            ShardProjects.Playwright,
            "playwright-shard.json",
            InstalledAsync,
            harness => Node(harness, "@playwright/test/cli.js", "test"),
            whole: "whole.json",
            again: ShardProjects.NeededByOthers);

    /// <summary><c>dart test</c> runs, in four shards, every file of its whole run but one that is another platform's, which neither runs.</summary>
    [Fact]
    public Task DartTestsShards_AreItsRunThatWasNotSplit()
        => AreTheWholeRunAsync(
            ShardProjects.Dart,
            "dart.jsonl",
            (harness, temp) => RanAsync(harness, temp, Found(harness, "dart"), [Unreported, "pub", "get", .. Offline]),
            harness => new TestInvocation
            {
                Runner = Found(harness, "dart"),
                Args = [Unreported, "test", "--file-reporter=json:{resultsDir}/dart.jsonl"],
                SuccessPattern = "All tests",
            });

    /// <summary><c>flutter test</c> does so too, each of its shards' runs over one <c>build</c> directory.</summary>
    [Fact]
    public Task FlutterTestsShards_AreItsRunThatWasNotSplit()
        => AreTheWholeRunAsync(
            ShardProjects.Flutter,
            "flutter.jsonl",
            (harness, temp) => RanAsync(harness, temp, Found(harness, "flutter", "flutter.bat"), [.. FlutterQuiet, "pub", "get", .. Offline]),
            harness => new TestInvocation
            {
                Runner = Found(harness, "flutter", "flutter.bat"),
                Args = [.. FlutterQuiet, "test", "--no-pub", "--file-reporter=json:{resultsDir}/flutter.jsonl"],
                SuccessPattern = "All tests",
            });

    /// <summary>PHPUnit runs, in a shard for each of its four, every class of its whole run, one whose name another's begins with apart from it.</summary>
    [Fact]
    public Task PhpUnitsShards_AreItsRunThatWasNotSplit()
        => AreTheWholeRunAsync(
            ShardProjects.PhpUnit,
            "junit.xml",
            (harness, temp) => RanAsync(harness, temp, Found(harness, "php"), PhpUnit(harness), "--atleast-version", "11.5"),
            harness => new TestInvocation { Runner = Found(harness, "php"), Args = [PhpUnit(harness), "--log-junit", "{resultsDir}/junit.xml"], SuccessPattern = "OK" });

    /// <summary>
    /// Runs <paramref name="project"/> whole, in four shards, and in two run alone, one after the other: each runs every
    /// test the project's whole run reports, by name and as often.
    /// </summary>
    /// <param name="project">The project.</param>
    /// <param name="report">What each run's report is called, below its results.</param>
    /// <param name="prepare">Makes it ready to be tested, or skips the test.</param>
    /// <param name="invocation">How its tests are run.</param>
    /// <param name="whole">What the whole run's is called, in the project's directory, where it is there.</param>
    /// <param name="again">The one test each shard that needs it runs, and the whole run once; none where left out.</param>
    /// <param name="exit">
    /// What the whole run ends with, and so the leg in shards: <see cref="HarnessExit.CommandFailed"/> where the project has a
    /// test that fails. Of two shards run alone, the one dealt that test ends so, and the other passes.
    /// </param>
    private static async Task AreTheWholeRunAsync(
        ShardProject project,
        string report,
        Func<HarnessFactory, TempDirectory, Task> prepare,
        Func<HarnessFactory, TestInvocation> invocation,
        string? whole = null,
        string? again = null,
        int exit = HarnessExit.Success)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        BuildTools.Need(harness.ProcessRunner, "a build of the leg", "cmake");

        // A project of C++ brings its own CMake project, which its leg builds (<see cref="BuiltAsync"/>), and whose program
        // is its one output; any other brings none, and its leg's declares no language. Built by the harness either way,
        // as the tests of a leg are run without building, on the build it made.
        var cmake = project.Files.Any(file => file.Path == "CMakeLists.txt");
        IReadOnlyList<BuildOutput>? outputs = cmake ? new[] { BuildOutput.Keyed([new("windows", Program + ".exe"), new("all", Program)]) } : null;

        await RepositoryAsync(temp, invocation(harness), cmake ? null : string.Empty, outputs: outputs);
        project.WriteTo(temp);
        File.AppendAllText(temp.Combine(".gitignore"), ShardProject.Ignored);
        await harness.CommitAllAsync(temp.Path, "a project of tests", TestContext.Current.CancellationToken);
        await prepare(harness, temp);

        var ran = await TestedAsync(temp, exit, report);
        var reported = whole is null ? ran.Reported : ReportedIn([temp.Combine(whole)]);
        var split = await TestedAsync(temp, exit, report, "--shards", "4");
        var (firstExit, first) = await EndedAsync(temp, [HarnessExit.Success, exit], report, ["--shards", "2", "--shard", "1"]);
        var (secondExit, second) = await EndedAsync(temp, [HarnessExit.Success, exit], report, ["--shards", "2", "--shard", "2"]);
        var dealt = split.Leg.GetProperty("shards");

        Assert.Equal(project.Reports, reported);
        Assert.Equal(Once(project.Reports), Once(split.Reported));
        Assert.Equal((4, project.Units.Count), (dealt.GetProperty("ran").GetArrayLength(), dealt.GetProperty("units").GetInt32()));

        // A failing test is dealt to one shard alone: that one ends as the whole run does, and the other passes.
        Assert.Equal(new[] { HarnessExit.Success, exit }.Order(), new[] { firstExit, secondExit }.Order());
        Assert.NotEmpty(Once(first.Reported));
        Assert.NotEmpty(Once(second.Reported));
        Assert.Equal(Once(project.Reports), Once([.. first.Reported, .. second.Reported]));
        Assert.Equal(first.Leg.GetProperty("shards").GetProperty("listing").GetString(), dealt.GetProperty("listing").GetString());

        // What each shard may run again is left out.
        IEnumerable<string> Once(IEnumerable<string> names) => names.Where(test => test != again).Order(StringComparer.Ordinal);
    }

    /// <summary>The program <paramref name="name"/> of the directory its tests start in, as this system calls it.</summary>
    private static string OfTheBuild(string name) => OperatingSystem.IsWindows() ? $"./{name}.exe" : $"./{name}";

    /// <summary>
    /// What keeps a package manager to the packages this machine holds; none where the machine says it is meant to hold
    /// the runners, whose packages are then fetched (<see cref="BuildTools.MayFetch(bool)"/>: the runners' variable alone,
    /// since only such a machine installs the runner).
    /// </summary>
    private static IEnumerable<string> Offline => BuildTools.MayFetch(aRunnerInstalls: true) ? [] : ["--offline"];

    /// <summary>What has <c>dart</c> and <c>flutter</c> send nothing of the run, before the command it is given to: each sends analytics where the machine's user lets it.</summary>
    private const string Unreported = "--suppress-analytics";

    /// <summary>
    /// What <c>flutter</c> is given before its command, for this run alone: no analytics (<see cref="Unreported"/>), and no
    /// look for a newer Flutter, which it takes every third day of any command it is given by fetching its own repository
    /// (<c>git fetch --tags</c>; its <c>VersionFreshnessValidator</c>, read of its tool's source). <c>dart</c> takes no such look.
    /// </summary>
    private static readonly string[] FlutterQuiet = [Unreported, "--no-version-check"];

    /// <summary>
    /// What installs the packages of a project for Node.js: from what this machine holds alone, where it may not fetch
    /// (<see cref="Offline"/>); running none of their scripts; asking nothing of the registry beside them, nor of a newer npm;
    /// and writing no log of the run, which npm otherwise keeps in its cache - the machine user's own, which it only reads here.
    /// </summary>
    private static IReadOnlyList<string> NpmInstall => ["install", .. Offline, "--ignore-scripts", "--no-audit", "--no-fund", "--no-update-notifier", "--logs-max=0"];

    /// <summary>
    /// What the runners are told for each run fetches nothing, sends nothing and writes nothing into a cache of the
    /// machine user's, for the run alone: Flutter looks for no newer Flutter and sends no analytics, Dart sends none, and npm
    /// installs offline - where the machine may not fetch -, looks for no newer npm and writes no log.
    /// </summary>
    [Fact]
    public void TheRunnersAreToldToFetchNothing_SendNothing_AndWriteNoLogOfTheUsers()
    {
        Assert.Equal(["--suppress-analytics", "--no-version-check"], FlutterQuiet);
        Assert.Superset(new HashSet<string> { "--no-update-notifier", "--logs-max=0", "--ignore-scripts", "--no-audit", "--no-fund" }, NpmInstall.ToHashSet());
        Assert.Equal(!BuildTools.MayFetch(aRunnerInstalls: true), NpmInstall.Contains("--offline"));
    }

    /// <summary>The first of <paramref name="names"/> this machine has, whole; the test ends where it has none (<see cref="BuildTools.LacksRunner(string)"/>).</summary>
    private static string Found(HarnessFactory harness, params string[] names)
    {
        var found = names.Select(harness.ProcessRunner.FindExecutable).FirstOrDefault(program => program is not null);

        if (found is null)
        {
            BuildTools.LacksRunner($"This machine lacks {names[0]}.");
        }

        return found;
    }

    /// <summary>PHPUnit, in one file of its own.</summary>
    private static string PhpUnit(HarnessFactory harness) => Found(harness, "phpunit.phar", "phpunit");

    /// <summary>A project's runner, started by Node.js from its packages.</summary>
    private static TestInvocation Node(HarnessFactory harness, string module, params string[] arguments)
        => new() { Runner = Found(harness, "node"), Args = [$"node_modules/{module}", .. arguments], SuccessPattern = "passed" };

    /// <summary>Installs the packages of a project for Node.js (<see cref="NpmInstall"/>).</summary>
    private static Task InstalledAsync(HarnessFactory harness, TempDirectory temp)
        => RanAsync(harness, temp, Found(harness, OperatingSystem.IsWindows() ? "npm.cmd" : "npm"), [.. NpmInstall]);

    /// <summary>
    /// Builds a project of C++ as its leg does, through the harness, so that its tests run on the build it made: the test
    /// ends where its leg could not build it, for want of its framework or a compiler (<see
    /// cref="BuildTools.LacksRunner(string)"/>), and fails where the machine is meant to hold every runner.
    /// </summary>
    private static async Task BuiltAsync(HarnessFactory harness, TempDirectory temp)
    {
        var built = await CliRunner.RunAsync(["build", "-C", temp.Path], TestContext.Current.CancellationToken);

        if (built.ExitCode != 0)
        {
            BuildTools.LacksRunner(
                $"This machine lacks what the tests need: its leg's build exited {built.ExitCode}: "
                + $"{built.StandardOutput.Trim()} {built.StandardError.Trim()}");
        }
    }

    /// <summary>Runs a program that finds what a project needs; the test ends where it could not (<see cref="BuildTools.LacksRunner(string)"/>).</summary>
    private static async Task RanAsync(HarnessFactory harness, TempDirectory temp, string program, params string[] arguments)
    {
        var ran = await StartedAsync(harness, temp, program, arguments);

        if (ran.ExitCode != 0)
        {
            BuildTools.LacksRunner(
                $"This machine lacks what the tests need: '{Path.GetFileName(program)} {string.Join(' ', arguments)}' exited {ran.ExitCode}: "
                + $"{ran.StandardOutput.Trim()} {ran.StandardError.Trim()}");
        }
    }

    private static Task<ProcessResult> StartedAsync(HarnessFactory harness, TempDirectory temp, string program, params string[] arguments)
        => harness.ProcessRunner.RunAsync(
            new ProcessRequest { FileName = program, Arguments = arguments, WorkingDirectory = temp.Path, Timeout = TimeSpan.FromMinutes(5) },
            TestContext.Current.CancellationToken);
}
