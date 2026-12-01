using DssHarness.Core.Configuration;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// The same over the runners that are started by no .NET: each runs its project (<see cref="ShardProjects"/>) whole and in
/// shards. None is one every machine that tests this repository is meant to hold, so a test is skipped where its runner, or
/// a package of its project's, is not on this machine already: nothing is ever fetched.
/// </summary>
public sealed partial class ShardsEndToEndTests
{
    /// <summary>A GoogleTest program runs, in four shards, every test of its whole run, a disabled one told as it tells it.</summary>
    [Fact]
    public Task AGoogleTestProgramsShards_AreItsRunThatWasNotSplit()
        => AreTheWholeRunAsync(
            ShardProjects.GoogleTest,
            shards: 4,
            "gtest.xml",
            BuiltAsync,
            _ => new TestInvocation
            {
                Runner = OfTheBuild("units"),
                WorkingDirectory = "{buildDir}",
                Args = ["--gtest_output=xml:{resultsDir}/gtest.xml"],
                SuccessPattern = @"\[  PASSED  \]",
            });

    /// <summary>A Catch2 program runs, in four shards, every test of its whole run, whatever its tests are named: two whose names differ in their case alone in one.</summary>
    [Fact]
    public Task ACatch2ProgramsShards_AreItsRunThatWasNotSplit()
        => AreTheWholeRunAsync(
            ShardProjects.Catch2,
            shards: 4,
            "catch2.xml",
            BuiltAsync,
            _ => new TestInvocation
            {
                Runner = OfTheBuild("units"),
                WorkingDirectory = "{buildDir}",
                Args = ["--reporter", "console", "--reporter", "xml::out={resultsDir}/catch2.xml"],
                SuccessPattern = "passed",
            });

    /// <summary>jest runs, in a shard for each, every file of its whole run, those named alike apart.</summary>
    [Fact]
    public Task JestsShards_AreItsRunThatWasNotSplit()
        => AreTheWholeRunAsync(
            ShardProjects.Jest,
            shards: 3,
            "jest.json",
            InstalledAsync,
            harness => Node(harness, "jest/bin/jest.js", "--json", "--outputFile={resultsDir}/jest.json"));

    /// <summary>vitest runs every file of its whole run, two that one path chooses in one shard.</summary>
    [Fact]
    public Task VitestsShards_AreItsRunThatWasNotSplit()
        => AreTheWholeRunAsync(
            ShardProjects.Vitest,
            shards: 2,
            "vitest.json",
            InstalledAsync,
            harness => Node(harness, "vitest/vitest.mjs", "run", "--reporter=default", "--reporter=json", "--outputFile.json={resultsDir}/vitest.json"));

    /// <summary>Playwright runs, in four shards, every file of each project of its whole run, and a project another needs in each shard that needs it.</summary>
    [Fact]
    public Task PlaywrightsShards_AreItsRunThatWasNotSplit()
        => AreTheWholeRunAsync(
            ShardProjects.Playwright,
            shards: 4,
            "playwright-shard.json",
            InstalledAsync,
            harness => Node(harness, "@playwright/test/cli.js", "test"),
            whole: "whole.json",
            again: ShardProjects.NeededByOthers);

    /// <summary><c>dart test</c> runs, in a shard for each, every file of its whole run but one that is another platform's, which neither runs.</summary>
    [Fact]
    public Task DartTestsShards_AreItsRunThatWasNotSplit()
        => AreTheWholeRunAsync(
            ShardProjects.Dart,
            shards: 3,
            "dart.jsonl",
            (harness, temp) => RanAsync(harness, temp, Found(harness, "dart"), "pub", "get", "--offline"),
            harness => new TestInvocation { Runner = Found(harness, "dart"), Args = ["test", "--file-reporter=json:{resultsDir}/dart.jsonl"], SuccessPattern = "All tests" });

    /// <summary><c>flutter test</c> does so too, its shards' runs sharing one <c>build</c> directory.</summary>
    [Fact]
    public Task FlutterTestsShards_AreItsRunThatWasNotSplit()
        => AreTheWholeRunAsync(
            ShardProjects.Flutter,
            shards: 3,
            "flutter.jsonl",
            (harness, temp) => RanAsync(harness, temp, Found(harness, "flutter", "flutter.bat"), "pub", "get", "--offline"),
            harness => new TestInvocation
            {
                Runner = Found(harness, "flutter", "flutter.bat"),
                Args = ["test", "--no-pub", "--file-reporter=json:{resultsDir}/flutter.jsonl"],
                SuccessPattern = "All tests",
            });

    /// <summary>PHPUnit runs, in a shard for each, every class of its whole run, one whose name another's begins with apart from it.</summary>
    [Fact]
    public Task PhpUnitsShards_AreItsRunThatWasNotSplit()
        => AreTheWholeRunAsync(
            ShardProjects.PhpUnit,
            shards: 3,
            "junit.xml",
            (harness, temp) => RanAsync(harness, temp, Found(harness, "php"), PhpUnit(harness), "--atleast-version", "11.5"),
            harness => new TestInvocation { Runner = Found(harness, "php"), Args = [PhpUnit(harness), "--log-junit", "{resultsDir}/junit.xml"], SuccessPattern = "OK" });

    /// <summary>
    /// Runs <paramref name="project"/> whole, in up to four shards, and in two run alone, one after the other: each runs every
    /// test the project's whole run reports, by name and as often.
    /// </summary>
    /// <param name="project">The project.</param>
    /// <param name="shards">How many shards its units make, of four asked for.</param>
    /// <param name="report">What each run's report is called, below its results.</param>
    /// <param name="prepare">Makes it ready to be tested, or skips the test.</param>
    /// <param name="invocation">How its tests are run.</param>
    /// <param name="whole">What the whole run's is called, in the project's directory, where it is there.</param>
    /// <param name="again">The one test each shard that needs it runs, and the whole run once; none where left out.</param>
    private static async Task AreTheWholeRunAsync(
        ShardProject project,
        int shards,
        string report,
        Func<HarnessFactory, TempDirectory, Task> prepare,
        Func<HarnessFactory, TestInvocation> invocation,
        string? whole = null,
        string? again = null)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        await RepositoryAsync(temp, invocation(harness));
        project.WriteTo(temp);
        File.AppendAllText(temp.Combine(".gitignore"), ShardProject.Ignored);
        await harness.CommitAllAsync(temp.Path, "a project of tests", TestContext.Current.CancellationToken);
        await prepare(harness, temp);

        var ran = await TestedAsync(temp, HarnessExit.Success, report);
        var reported = whole is null ? ran.Reported : ReportedIn([temp.Combine(whole)]);
        var split = await TestedAsync(temp, HarnessExit.Success, report, "--shards", "4");
        var first = await TestedAsync(temp, HarnessExit.Success, report, "--shards", "2", "--shard", "1");
        var second = await TestedAsync(temp, HarnessExit.Success, report, "--shards", "2", "--shard", "2");
        var dealt = split.Leg.GetProperty("shards");

        Assert.Equal(project.Reports, reported);
        Assert.Equal(Once(project.Reports), Once(split.Reported));
        Assert.Equal((shards, project.Units.Count), (dealt.GetProperty("ran").GetArrayLength(), dealt.GetProperty("units").GetInt32()));

        Assert.NotEmpty(Once(first.Reported));
        Assert.NotEmpty(Once(second.Reported));
        Assert.Equal(Once(project.Reports), Once([.. first.Reported, .. second.Reported]));
        Assert.Equal(first.Leg.GetProperty("shards").GetProperty("listing").GetString(), dealt.GetProperty("listing").GetString());

        // What each shard may run again is left out.
        IEnumerable<string> Once(IEnumerable<string> names) => names.Where(test => test != again).Order(StringComparer.Ordinal);
    }

    /// <summary>The program <paramref name="name"/> of the directory its tests start in, as this system calls it.</summary>
    private static string OfTheBuild(string name) => OperatingSystem.IsWindows() ? $"./{name}.exe" : $"./{name}";

    /// <summary>The first of <paramref name="names"/> this machine has, whole; skips the test where it has none.</summary>
    private static string Found(HarnessFactory harness, params string[] names)
    {
        var found = names.Select(harness.ProcessRunner.FindExecutable).FirstOrDefault(program => program is not null);

        Assert.SkipWhen(found is null, $"This machine lacks {names[0]}.");
        return found!;
    }

    /// <summary>PHPUnit, in one file of its own.</summary>
    private static string PhpUnit(HarnessFactory harness) => Found(harness, "phpunit.phar", "phpunit");

    /// <summary>A project's runner, started by Node.js from its packages.</summary>
    private static TestInvocation Node(HarnessFactory harness, string module, params string[] arguments)
        => new() { Runner = Found(harness, "node"), Args = [$"node_modules/{module}", .. arguments], SuccessPattern = "passed" };

    /// <summary>Installs the packages of a project for Node.js, from what this machine keeps of them.</summary>
    private static Task InstalledAsync(HarnessFactory harness, TempDirectory temp)
        => RanAsync(harness, temp, Found(harness, OperatingSystem.IsWindows() ? "npm.cmd" : "npm"), "install", "--offline", "--ignore-scripts", "--no-audit", "--no-fund");

    /// <summary>
    /// Builds a project of C++ to its leg's build directory, as no leg does: the test is skipped where its framework or a
    /// compiler is not found, and fails where both are and it does not build.
    /// </summary>
    private static async Task BuiltAsync(HarnessFactory harness, TempDirectory temp)
    {
        var (cmake, build) = (Found(harness, "cmake"), Build(harness));

        await RanAsync(harness, temp, cmake, "-S", ".", "-B", build);

        var built = await StartedAsync(harness, temp, cmake, "--build", build, "--config", "Release");

        Assert.True(built.ExitCode == 0, built.StandardOutput + built.StandardError);
    }

    /// <summary>Runs a program that finds what a project needs; skips the test where it could not.</summary>
    private static async Task RanAsync(HarnessFactory harness, TempDirectory temp, string program, params string[] arguments)
    {
        var ran = await StartedAsync(harness, temp, program, arguments);

        Assert.SkipUnless(
            ran.ExitCode == 0,
            $"This machine lacks what the tests need: '{Path.GetFileName(program)} {string.Join(' ', arguments)}' exited {ran.ExitCode}: "
            + $"{ran.StandardOutput.Trim()} {ran.StandardError.Trim()}");
    }

    private static Task<ProcessResult> StartedAsync(HarnessFactory harness, TempDirectory temp, string program, params string[] arguments)
        => harness.ProcessRunner.RunAsync(
            new ProcessRequest { FileName = program, Arguments = arguments, WorkingDirectory = temp.Path, Timeout = TimeSpan.FromMinutes(5) },
            TestContext.Current.CancellationToken);
}
