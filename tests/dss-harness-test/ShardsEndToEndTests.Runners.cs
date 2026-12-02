using DssHarness.Core.Configuration;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// The same over the runners that are started by no .NET: each runs its project (<see cref="ShardProjects"/>) whole and in
/// shards. Few machines that test this repository hold them, so a test is skipped where its runner, or a package of its
/// project's, is not on this machine already: nothing is fetched, nothing is sent, and nothing is written into a cache of
/// the machine's user's. Each package manager - pub, npm - and jest are given caches of the test's own, made anew for each
/// test in a directory of its own and removed with it, which read the packages the user's cache holds through links to
/// them and hold a copy of what each manager rewrites as it reads, so whatever they write lands there (<see cref="ToolCaches"/>,
/// named to each in its own process's environment, never this one's); npm looks for no newer npm, which it does even
/// offline, and writes no log of its run (<see cref="NpmInstall"/>); Flutter looks for no newer Flutter, which it does
/// every third day by fetching its own repository (<see cref="FlutterQuiet"/>); and Dart and Flutter send no analytics,
/// which they do where the machine's user lets them - each told so for its own run, no setting of the machine's changed. What Flutter writes into its own installation as it runs - its lock and the stamps of what it holds - is its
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
            (_, temp, _) => BuiltAsync(temp),
            (_, _) => new TestInvocation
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
            (_, temp, _) => BuiltAsync(temp),
            (_, _) => new TestInvocation
            {
                Runner = OfTheBuild(Program),
                WorkingDirectory = "{buildDir}",
                Args = ["--reporter", "console", "--reporter", "xml::out={resultsDir}/catch2.xml"],
                SuccessPattern = "passed",
            });

    /// <summary>jest runs, in four shards, every file of its whole run, whatever it is named, keeping its own cache in the test's (<see cref="ToolCaches.Jest"/>).</summary>
    [Fact]
    public Task JestsShards_AreItsRunThatWasNotSplit()
        => AreTheWholeRunAsync(
            ShardProjects.Jest,
            "jest.json",
            InstalledAsync,
            (harness, caches) => Node(harness, "jest/bin/jest.js", "--json", "--outputFile={resultsDir}/jest.json", $"--cacheDirectory={caches.Jest}"),
            keeps: caches => caches.Jest);

    /// <summary>vitest runs, in four shards, every file of its whole run, two that one path chooses in one of them.</summary>
    [Fact]
    public Task VitestsShards_AreItsRunThatWasNotSplit()
        => AreTheWholeRunAsync(
            ShardProjects.Vitest,
            "vitest.json",
            InstalledAsync,
            (harness, _) => Node(harness, "vitest/vitest.mjs", "run", "--reporter=default", "--reporter=json", "--outputFile.json={resultsDir}/vitest.json"));

    /// <summary>
    /// Playwright runs, in four shards, every file of each project of its whole run, and a project another needs in each shard
    /// that needs it, keeping its transform cache in the test's own (<see cref="ToolCaches.Playwright"/>).
    /// </summary>
    [Fact]
    public Task PlaywrightsShards_AreItsRunThatWasNotSplit()
        => AreTheWholeRunAsync(
            ShardProjects.Playwright,
            "playwright-shard.json",
            InstalledAsync,
            (harness, caches) => Node(harness, new() { [ToolCaches.PlaywrightVariable] = caches.Playwright }, "@playwright/test/cli.js", "test"),
            whole: "whole.json",
            again: ShardProjects.NeededByOthers,
            keeps: caches => caches.Playwright);

    /// <summary><c>dart test</c> runs, in four shards, every file of its whole run but one that is another platform's, which neither runs.</summary>
    [Fact]
    public Task DartTestsShards_AreItsRunThatWasNotSplit()
        => AreTheWholeRunAsync(
            ShardProjects.Dart,
            "dart.jsonl",
            (harness, temp, caches) => ResolvedAsync(harness, temp, caches, Found(harness, "dart"), [Unreported, "pub", "get", .. Offline]),
            (harness, caches) => new TestInvocation
            {
                Runner = Found(harness, "dart"),
                Args = [Unreported, "test", "--file-reporter=json:{resultsDir}/dart.jsonl"],
                Env = new() { [ToolCaches.PubVariable] = caches.PubCache },
                SuccessPattern = "All tests",
            });

    /// <summary><c>flutter test</c> does so too, each of its shards' runs over one <c>build</c> directory.</summary>
    [Fact]
    public Task FlutterTestsShards_AreItsRunThatWasNotSplit()
        => AreTheWholeRunAsync(
            ShardProjects.Flutter,
            "flutter.jsonl",
            (harness, temp, caches) => ResolvedAsync(harness, temp, caches, Found(harness, "flutter", "flutter.bat"), [.. FlutterQuiet, "pub", "get", .. Offline]),
            (harness, caches) => new TestInvocation
            {
                Runner = Found(harness, "flutter", "flutter.bat"),
                Args = [.. FlutterQuiet, "test", "--no-pub", "--file-reporter=json:{resultsDir}/flutter.jsonl"],
                Env = new() { [ToolCaches.PubVariable] = caches.PubCache },
                SuccessPattern = "All tests",
            });

    /// <summary>PHPUnit runs, in a shard for each of its four, every class of its whole run, one whose name another's begins with apart from it.</summary>
    [Fact]
    public Task PhpUnitsShards_AreItsRunThatWasNotSplit()
        => AreTheWholeRunAsync(
            ShardProjects.PhpUnit,
            "junit.xml",
            (harness, temp, _) => RanAsync(harness, temp, NoCache, Found(harness, "php"), PhpUnit(harness), "--atleast-version", "11.5"),
            (harness, _) => new TestInvocation { Runner = Found(harness, "php"), Args = [PhpUnit(harness), "--log-junit", "{resultsDir}/junit.xml"], SuccessPattern = "OK" });

    /// <summary>
    /// Runs <paramref name="project"/> whole, in four shards, and in two run alone, one after the other: each runs every
    /// test the project's whole run reports, by name and as often.
    /// </summary>
    /// <param name="project">The project.</param>
    /// <param name="report">What each run's report is called, below its results.</param>
    /// <param name="prepare">Makes it ready to be tested, or skips the test, with the test's own caches.</param>
    /// <param name="invocation">How its tests are run, with the test's own caches.</param>
    /// <param name="whole">What the whole run's is called, in the project's directory, where it is there.</param>
    /// <param name="again">The one test each shard that needs it runs, and the whole run once; none where left out.</param>
    /// <param name="exit">
    /// What the whole run ends with, and so the leg in shards: <see cref="HarnessExit.CommandFailed"/> where the project has a
    /// test that fails. Of two shards run alone, the one dealt that test ends so, and the other passes.
    /// </param>
    /// <param name="keeps">The directory of the test's own caches the runner keeps its own cache in, which its runs fill; none where left out.</param>
    private static async Task AreTheWholeRunAsync(
        ShardProject project,
        string report,
        Func<HarnessFactory, TempDirectory, ToolCaches, Task> prepare,
        Func<HarnessFactory, ToolCaches, TestInvocation> invocation,
        string? whole = null,
        string? again = null,
        int exit = HarnessExit.Success,
        Func<ToolCaches, string>? keeps = null)
    {
        using var temp = new TempDirectory();
        using var own = new TempDirectory();
        var caches = new ToolCaches(own.Path);
        var harness = new HarnessFactory();

        BuildTools.Need(harness.ProcessRunner, "a build of the leg", "cmake");

        // A project of C++ brings its own CMake project, which its leg builds (<see cref="BuiltAsync"/>), and whose program
        // is its one output; any other brings none, and its leg's declares no language. Built by the harness either way,
        // as the tests of a leg are run without building, on the build it made.
        var cmake = project.Files.Any(file => file.Path == "CMakeLists.txt");
        IReadOnlyList<BuildOutput>? outputs = cmake ? new[] { BuildOutput.Keyed([new("windows", Program + ".exe"), new("all", Program)]) } : null;

        await RepositoryAsync(temp, invocation(harness, caches), cmake ? null : string.Empty, outputs: outputs);
        project.WriteTo(temp);
        File.AppendAllText(temp.Combine(".gitignore"), ShardProject.Ignored);
        await harness.CommitAllAsync(temp.Path, "a project of tests", TestContext.Current.CancellationToken);
        await prepare(harness, temp, caches);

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

        if (keeps is not null)
        {
            Assert.NotEmpty(Directory.EnumerateFileSystemEntries(keeps(caches)));
        }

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

    /// <summary>
    /// A package manager's cache of the test's own, named to it by its variable, reads each package of the user's as the
    /// user's holds it and writes none of it: what the manager writes there - a package or a content file new to it, the
    /// hashes, the lists of versions and the index it rewrites, the projects pub marks - never reaches the user's, whose
    /// every file stays as it was; and removing the test's own removes nothing of the user's.
    /// </summary>
    [Fact]
    public void APackageManagersCacheOfTheTestsOwn_ReadsTheUsersAndWritesNoneOfIt()
    {
        using var user = new TempDirectory();
        using var own = new TempDirectory();
        var caches = new ToolCaches(own.Path);
        string[] held =
        [
            user.WriteFile("pub/hosted/pub.dev/test-1.0.0/pubspec.yaml", "name: test"),
            user.WriteFile("pub/hosted/pub.dev/.cache/test-versions.json", "{}"),
            user.WriteFile("pub/hosted-hashes/pub.dev/test-1.0.0.sha256", "abc"),
            user.WriteFile("npm/_cacache/index-v5/aa/bb/key", "entry\n"),
            user.WriteFile("npm/_cacache/content-v2/sha512/aa/bb/rest", "tarball"),
        ];
        var before = Listed(user.Path);

        var pub = Assert.Single(caches.Pub(user.Combine("pub")));
        var npm = Assert.Single(caches.Npm(user.Combine("npm")));

        Assert.Equal((ToolCaches.PubVariable, CliRunner.NpmCacheVariable), (pub.Key, npm.Key));
        Assert.Equal((caches.PubCache, caches.NpmCache), (pub.Value!, npm.Value!));
        Assert.Equal(
            ("name: test", "tarball"),
            (File.ReadAllText(Path.Combine(caches.PubCache, "hosted", "pub.dev", "test-1.0.0", "pubspec.yaml")),
                File.ReadAllText(Path.Combine(caches.NpmCache, "_cacache", "content-v2", "sha512", "aa", "bb", "rest"))));

        Directory.CreateDirectory(Path.Combine(caches.PubCache, "hosted", "pub.dev", "test-2.0.0"));
        Directory.CreateDirectory(Path.Combine(caches.PubCache, "active_roots"));
        File.AppendAllText(Path.Combine(caches.PubCache, "hosted", "pub.dev", ".cache", "test-versions.json"), "[]");
        File.AppendAllText(Path.Combine(caches.PubCache, "hosted-hashes", "pub.dev", "test-1.0.0.sha256"), "def");
        File.AppendAllText(Path.Combine(caches.NpmCache, "_cacache", "index-v5", "aa", "bb", "key"), "more\n");
        File.WriteAllText(Path.Combine(caches.NpmCache, "_cacache", "content-v2", "sha512", "aa", "bb", "new"), "fetched");
        Assert.Equal(before, Listed(user.Path));

        own.Dispose();
        Assert.Equal(before, Listed(user.Path));
        Assert.All(held, file => Assert.True(File.Exists(file), file));

        // Every file below the directory, by its path from it, with what it holds.
        static IReadOnlyList<(string, string)> Listed(string directory)
            => [.. Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(file => (Path.GetRelativePath(directory, file), File.ReadAllText(file)))];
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
    private static TestInvocation Node(HarnessFactory harness, string module, params string[] arguments) => Node(harness, null, module, arguments);

    /// <summary>A project's runner, started by Node.js from its packages, with <paramref name="env"/> in its process's environment.</summary>
    private static TestInvocation Node(HarnessFactory harness, Dictionary<string, string>? env, string module, params string[] arguments)
        => new() { Runner = Found(harness, "node"), Args = [$"node_modules/{module}", .. arguments], Env = env, SuccessPattern = "passed" };

    /// <summary>No cache of the test's own: what a program is started with where it writes into none.</summary>
    private static readonly IReadOnlyDictionary<string, string?> NoCache = new Dictionary<string, string?>();

    /// <summary>
    /// Installs the packages of a project for Node.js (<see cref="NpmInstall"/>), through npm's cache of the test's own,
    /// made of the one the machine's user's npm reads (<see cref="ToolCaches.Npm"/>) - which npm, started as the install is,
    /// says it reads, so the user's own is never the one it writes.
    /// </summary>
    private static async Task InstalledAsync(HarnessFactory harness, TempDirectory temp, ToolCaches caches)
    {
        var npm = Found(harness, OperatingSystem.IsWindows() ? "npm.cmd" : "npm");
        var own = caches.Npm(await ToolCaches.NpmCacheAsync(harness.ProcessRunner, npm, temp.Path));

        // Started as the install is, npm says the cache it reads is the test's own.
        Assert.Equal(
            Path.GetFullPath(caches.NpmCache),
            Path.GetFullPath((await RanAsync(harness, temp, own, npm, "config", "get", "cache", "--no-update-notifier", "--logs-max=0")).Trim()));

        await RanAsync(harness, temp, own, npm, [.. NpmInstall]);
    }

    /// <summary>
    /// Resolves the packages of a project of Dart's or Flutter's through pub's cache of the test's own, made of the one
    /// <paramref name="program"/> reads (<see cref="ToolCaches.Pub"/>): every package the project was resolved to is read
    /// there, and none from the user's own.
    /// </summary>
    private static async Task ResolvedAsync(HarnessFactory harness, TempDirectory temp, ToolCaches caches, string program, params string[] arguments)
    {
        var user = ToolCaches.UserPub(program);

        await RanAsync(harness, temp, caches.Pub(user), program, arguments);

        var resolved = File.ReadAllText(temp.Combine(".dart_tool", "package_config.json"));

        Assert.Contains(new Uri(caches.PubCache + Path.DirectorySeparatorChar).AbsoluteUri, resolved, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(new Uri(user + Path.DirectorySeparatorChar).AbsoluteUri, resolved, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Builds a project of C++ as its leg does, through the harness, so that its tests run on the build it made: the test
    /// ends where its leg could not build it, for want of its framework or a compiler (<see
    /// cref="BuildTools.LacksRunner(string)"/>), and fails where the machine is meant to hold every runner.
    /// </summary>
    private static async Task BuiltAsync(TempDirectory temp)
    {
        var built = await CliRunner.RunAsync(["build", "-C", temp.Path], TestContext.Current.CancellationToken);

        if (built.ExitCode != 0)
        {
            BuildTools.LacksRunner(
                $"This machine lacks what the tests need: its leg's build exited {built.ExitCode}: "
                + $"{built.StandardOutput.Trim()} {built.StandardError.Trim()}");
        }
    }

    /// <summary>
    /// Runs a program that finds what a project needs, with <paramref name="environment"/> - the caches of the test's own it
    /// writes into - in its own process's, given no time to finish in; the test ends where it could not
    /// (<see cref="BuildTools.LacksRunner(string)"/>). What it printed.
    /// </summary>
    private static async Task<string> RanAsync(HarnessFactory harness, TempDirectory temp, IReadOnlyDictionary<string, string?> environment, string program, params string[] arguments)
    {
        var ran = await harness.ProcessRunner.RunAsync(
            new ProcessRequest
            {
                FileName = program,
                Arguments = arguments,
                WorkingDirectory = temp.Path,
                Environment = environment,
            },
            TestContext.Current.CancellationToken);

        if (ran.ExitCode != 0)
        {
            BuildTools.LacksRunner(
                $"This machine lacks what the tests need: '{Path.GetFileName(program)} {string.Join(' ', arguments)}' exited {ran.ExitCode}: "
                + $"{ran.StandardOutput.Trim()} {ran.StandardError.Trim()}");
        }

        return ran.StandardOutput;
    }
}
