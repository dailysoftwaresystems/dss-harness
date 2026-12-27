using DssHarness.Core.Configuration;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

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
    /// <summary>The program a project of C++ is built into its leg's build directory (<see cref="ShardProjects.GoogleTest"/>, <see cref="ShardProjects.Catch2"/>, <see cref="ShardProjects.Doctest"/>, <see cref="ShardProjects.Boost"/>).</summary>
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

    /// <summary>
    /// A doctest program runs, in four shards, every test of its whole run, two whose names differ in their case alone in one, and none it skips; its failing test fails the leg as it fails the whole run, and only the
    /// shard dealt it. It has one output, so its whole run is held by how many tests it says it ran.
    /// </summary>
    [Fact]
    public Task ADoctestProgramsShards_AreItsRunThatWasNotSplit()
        => AreTheWholeRunAsync(
            ShardProjects.Doctest,
            DoctestShards.ReportName,
            (_, temp, _) => BuiltAsync(temp),
            (_, _) => Counting(new TestInvocation { Runner = OfTheBuild(Program), WorkingDirectory = "{buildDir}", Args = ["--no-path-filenames=true"] }, @"test cases:\s+(?<total>\d+)"),
            exit: HarnessExit.CommandFailed,
            counted: ShardProjects.Doctest.Reports.Count);

    /// <summary>A Boost.Test program does so too: a case by its path, each sample of a data test and each type of a template apart, and none that is disabled.</summary>
    [Fact]
    public Task ABoostTestProgramsShards_AreItsRunThatWasNotSplit()
        => AreTheWholeRunAsync(
            ShardProjects.Boost,
            BoostTestShards.ReportName,
            (_, temp, _) => BuiltAsync(temp),
            (_, _) => Counting(new TestInvocation { Runner = OfTheBuild(Program), WorkingDirectory = "{buildDir}", Args = ["--catch_system_errors=yes"] }, @"^Running (?<total>\d+) test cases"),
            exit: HarnessExit.CommandFailed,
            counted: ShardProjects.Boost.Reports.Count);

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
            (harness, caches) => Node(harness, new EnvironmentVariables { [ToolCaches.PlaywrightVariable] = caches.Playwright }, "@playwright/test/cli.js", "test"),
            whole: "whole.json",
            again: ShardProjects.NeededByOthers,
            keeps: caches => caches.Playwright);

    /// <summary>
    /// Mocha runs, in four shards, every test of its whole run, those of one full title in one of them; its failing test fails the leg as it fails the whole run, and only the shard dealt it. Its whole run writes no
    /// report beside what it prints, so it is held by how many tests it says passed.
    /// </summary>
    [Fact]
    public Task MochasShards_AreItsRunThatWasNotSplit()
        => AreTheWholeRunAsync(
            ShardProjects.Mocha,
            MochaShards.ReportName,
            InstalledAsync,
            (harness, _) => Counting(Node(harness, "mocha/bin/mocha.js", "--recursive"), @"(?<total>\d+) passing"),
            exit: HarnessExit.CommandFailed,
            counted: 5);

    /// <summary>Jasmine does so too, in whatever order it runs its specs, each of its shards' reports written by a reporter of the harness's; its whole run writes none, and is held by how many specs it says it has.</summary>
    [Fact]
    public Task JasminesShards_AreItsRunThatWasNotSplit()
        => AreTheWholeRunAsync(
            ShardProjects.Jasmine,
            JasmineShards.ReportName,
            InstalledAsync,
            (harness, _) => Counting(Node(harness, "jasmine/bin/jasmine.js"), @"^(?<total>\d+) specs,"),
            exit: HarnessExit.CommandFailed,
            counted: ShardProjects.Jasmine.Reports.Count);

    /// <summary>
    /// Node's own runner runs, in four shards, every file of its whole run, one its glob would read as more than its name among them, and none it does not find by its name; its whole run writes no report a file could
    /// hold, and is held by how many tests it says it ran. A machine whose Node is none that is split with lacks one, in the product's own words.
    /// </summary>
    [Fact]
    public Task NodesOwnRunnersShards_AreItsRunThatWasNotSplit()
        => AreTheWholeRunAsync(
            ShardProjects.Node,
            NodeTestShards.ReportName,
            async (harness, temp, _) =>
            {
                var version = Version.Parse((await RanAsync(harness, temp, NoCache, Found(harness, "node"), "--version")).Trim().TrimStart('v'));

                if (NodeTestShards.Unsplit(version) is { } unsplit)
                {
                    BuildTools.LacksRunner($"This machine lacks what the tests need: {unsplit}");
                }
            },
            (harness, _) => new TestInvocation { Runner = Named(harness, "node"), Args = ["--test"], SuccessPattern = "^(#|ℹ) pass ", CountPattern = @"^(#|ℹ) tests (?<total>\d+)" },
            exit: HarnessExit.CommandFailed,
            counted: ShardProjects.Node.Reports.Count);

    /// <summary>
    /// <c>dart test</c> runs, in four shards, every file of its whole run but one that is another platform's, which neither
    /// runs; and passes as one pattern reads it on a CI machine too, where it ends in other words unless its args name the
    /// reporter (<see cref="DartTest"/>).
    /// </summary>
    [Fact]
    public Task DartTestsShards_AreItsRunThatWasNotSplit()
        => AreTheWholeRunAsync(
            ShardProjects.Dart,
            "dart.jsonl",
            (harness, temp, caches) => ResolvedAsync(harness, temp, caches, Found(harness, "dart"), [Unreported, "pub", "get", Locked, .. Offline]),
            (harness, caches) => new TestInvocation
            {
                Runner = Named(harness, "dart"),
                Args = [Unreported, "test", DartTest.ReporterArg, "--file-reporter=json:{resultsDir}/dart.jsonl"],
                Env = new() { ["GITHUB_ACTIONS"] = "true", [ToolCaches.PubVariable] = caches.PubCache },
                SuccessPattern = "All tests",
            });

    /// <summary><c>flutter test</c> does so too, each of its shards' runs over one <c>build</c> directory.</summary>
    [Fact]
    public Task FlutterTestsShards_AreItsRunThatWasNotSplit()
        => AreTheWholeRunAsync(
            ShardProjects.Flutter,
            "flutter.jsonl",
            (harness, temp, caches) => ResolvedAsync(harness, temp, caches, Found(harness, "flutter", "flutter.bat"), [.. FlutterQuiet, "pub", "get", Locked, .. Offline]),
            (harness, caches) => new TestInvocation
            {
                Runner = Named(harness, "flutter", "flutter.bat"),
                Args = [.. FlutterQuiet, "test", "--no-pub", DartTest.ReporterArg, "--file-reporter=json:{resultsDir}/flutter.jsonl"],
                Env = new() { ["GITHUB_ACTIONS"] = "true", [ToolCaches.PubVariable] = caches.PubCache },
                SuccessPattern = "All tests",
            });

    /// <summary>PHPUnit runs, in a shard for each of its four, every class of its whole run, one whose name another's begins with apart from it.</summary>
    [Fact]
    public Task PhpUnitsShards_AreItsRunThatWasNotSplit()
        => AreTheWholeRunAsync(
            ShardProjects.PhpUnit,
            "junit.xml",
            (harness, temp, _) => RanAsync(harness, temp, NoCache, Found(harness, "php"), PhpUnit(harness), "--atleast-version", "11.5"),
            (harness, _) => new TestInvocation { Runner = Named(harness, "php"), Args = [PhpUnit(harness), "--log-junit", "{resultsDir}/junit.xml"], SuccessPattern = "OK" });

    /// <summary>pytest runs, in four shards, every test of its whole run, by node ids of every form an argument can give; its failing test fails the leg as it fails the whole run, and only the shard dealt it.</summary>
    [Fact]
    public async Task PytestsShards_AreItsRunThatWasNotSplit()
    {
        var python = await PythonTools.WithAsync("pytest", "a real run of its tests");

        await AreTheWholeRunAsync(
            ShardProjects.Pytest,
            PytestShards.ReportName,
            (_, _, _) => Task.CompletedTask,
            (_, _) => new TestInvocation { Runner = python, Args = ["-m", "pytest"], SuccessPattern = @"\d+ (passed|skipped|xfailed)" },
            whole: "whole.xml",
            exit: HarnessExit.CommandFailed);
    }

    /// <summary>
    /// unittest runs, in four shards, every test its discovery finds - one a base class of another module declares, one whose class's fixture skips it - and as many as its whole run,
    /// which writes no report of them, says it ran beside those its fixture skipped; its failing test fails the leg as it fails the whole run, and only the shard dealt it.
    /// </summary>
    [Fact]
    public async Task UnittestsShards_AreItsRunThatWasNotSplit()
    {
        var python = await PythonTools.WithAsync("unittest", "a real run of its tests", "--help");

        await AreTheWholeRunAsync(
            ShardProjects.Unittest,
            UnittestShards.ReportName,
            (_, _, _) => Task.CompletedTask,
            (_, _) => new TestInvocation { Runner = python, Args = ["-m", "unittest"], SuccessPattern = "^OK", CountPattern = @"^Ran (?<total>\d+) tests?" },
            exit: HarnessExit.CommandFailed,
            counted: ShardProjects.Unittest.Reports.Count - 1);
    }

    /// <summary>
    /// Pest runs, in four shards, every file of its whole run, those of closures and a class of PHPUnit's; its failing test fails the leg as it fails the whole run, and only the shard dealt it. Its whole run's report is
    /// asked for by its configuration, over which each shard's own is read.
    /// </summary>
    [Fact]
    public Task PestsShards_AreItsRunThatWasNotSplit()
        => AreTheWholeRunAsync(
            ShardProjects.Pest,
            PestShards.ReportName,
            ComposedAsync,
            (harness, _) => new TestInvocation { Runner = Named(harness, "php"), Args = ["vendor/bin/pest"], SuccessPattern = "Tests:" },
            whole: "whole.xml",
            exit: HarnessExit.CommandFailed);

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
    /// <param name="counted">How many tests the whole run says it ran, where it writes no report that names them: what holds it then; none where it writes one.</param>
    /// <param name="keeps">The directory of the test's own caches the runner keeps its own cache in, which its runs fill; none where left out.</param>
    private static async Task AreTheWholeRunAsync(
        ShardProject project,
        string report,
        Func<HarnessFactory, TempDirectory, ToolCaches, Task> prepare,
        Func<HarnessFactory, ToolCaches, TestInvocation> invocation,
        string? whole = null,
        string? again = null,
        int exit = HarnessExit.Success,
        int? counted = null,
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

        // Its packages are the tree its lock names, which its package manager left as it was committed.
        if (project.Lock is { } locked)
        {
            Assert.Equal(ShardFixtures.Text(locked.Folder, locked.Name), File.ReadAllText(temp.Combine(locked.Name)));
        }

        var ran = await TestedAsync(temp, exit, report);
        var reported = whole is null ? ran.Reported : ReportedIn([temp.Combine(whole)]);
        var split = await TestedAsync(temp, exit, report, "--shards", "4");
        var (firstExit, first) = await EndedAsync(temp, [HarnessExit.Success, exit], report, ["--shards", "2", "--shard", "1"]);
        var (secondExit, second) = await EndedAsync(temp, [HarnessExit.Success, exit], report, ["--shards", "2", "--shard", "2"]);

        // A leg refused its shards ends as one whose test failed does: what it says is why.
        Assert.True(split.Leg.TryGetProperty("shards", out var dealt), split.Said + split.Leg.GetRawText());
        Assert.Equal(counted is null ? project.Reports : [], reported);
        Assert.Equal(counted, ran.Count);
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
    /// What has pub resolve a project to its lock alone (<see cref="ShardProject.Lock"/>): it fails where the lock does not
    /// satisfy the project, or a package's hash is not the lock's, and changes no lock - as <c>npm ci</c> does for npm.
    /// </summary>
    private const string Locked = "--enforce-lockfile";

    /// <summary>
    /// What installs the packages of a project for Node.js: the tree its lock names alone (<see cref="ShardProject.Lock"/>),
    /// failing where the lock does not satisfy the project and changing no lock, as <c>npm ci</c> does; from what this machine
    /// holds alone, where it may not fetch (<see cref="Offline"/>); running none of their scripts; asking nothing of the
    /// registry beside them, nor of a newer npm; and writing no log of the run, which npm otherwise keeps in its cache - the
    /// machine user's own, which it only reads here.
    /// </summary>
    private static IReadOnlyList<string> NpmInstall => ["ci", .. Offline, "--ignore-scripts", "--no-audit", "--no-fund", "--no-update-notifier", "--logs-max=0"];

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
    /// A package manager's cache of the test's own, named to it by its variable, holds what the project's lock names alone -
    /// each hosted package of pub's, each package npm fetches, where its cache keeps it - and reads each as the user's holds
    /// it, writing none of it: what the user's holds that the lock does not name - another version, another package, its
    /// list of versions or its hash, a package of an SDK's, one npm links - is not there; what the manager writes there - a
    /// package or a content file new to it, the hashes, the lists of versions and the index it rewrites, the projects pub
    /// marks - never reaches the user's, whose every file stays as it was; and removing the test's own removes nothing of
    /// the user's.
    /// </summary>
    [Fact]
    public void APackageManagersCacheOfTheTestsOwn_HoldsWhatTheLockNamesAlone_ReadingTheUsersAndWritingNoneOfIt()
    {
        using var user = new TempDirectory();
        using var own = new TempDirectory();
        using var project = new TempDirectory();
        var caches = new ToolCaches(own.Path);

        // Where npm 10.9.0 keeps the entry of https://registry.npmjs.org/a/-/a-1.0.0.tgz in its index, and the content of
        // "tarball" by its SHA-512, below its _cacache: as it was read of its cacache, make-fetch-happen and pacote.
        const string Index = "index-v5/11/64/c5002e0b39d1b45405309b25f3dd7230df66fb84772ccc9dd009643ce678";
        const string Content = "content-v2/sha512/58/14/0cf5fb8b929067eb4705714f465273811328705716cea7295ed200ff69b2bf5b4d50b5c16d12c0c68f7459616ae93f65316ac1e3436a65084e85af32d876";
        string[] held =
        [
            user.WriteFile("pub/hosted/pub.dev/test-1.0.0/pubspec.yaml", "name: test"),
            user.WriteFile("pub/hosted/pub.dev/test-2.0.0/pubspec.yaml", "name: test"),
            user.WriteFile("pub/hosted/pub.dev/other-1.0.0/pubspec.yaml", "name: other"),
            user.WriteFile("pub/hosted/pub.dev/.cache/test-versions.json", "{}"),
            user.WriteFile("pub/hosted/pub.dev/.cache/other-versions.json", "{}"),
            user.WriteFile("pub/hosted-hashes/pub.dev/test-1.0.0.sha256", "abc"),
            user.WriteFile("pub/hosted-hashes/pub.dev/other-1.0.0.sha256", "abc"),
            user.WriteFile($"npm/_cacache/{Index}", "entry\n"),
            user.WriteFile($"npm/_cacache/{Content}", "tarball"),

            // https://registry.npmjs.org/b/-/b-1.0.0.tgz, and "other", which the lock does not name.
            user.WriteFile("npm/_cacache/index-v5/0e/ee/8615a34ea5cfafd4cbf7598ca986e895ed8b744ed85b31530f39bc039397", "other\n"),
            user.WriteFile("npm/_cacache/content-v2/sha512/e2/5a/c3845f8cbe12801a2dfa5a89d4c55dc47900f3b6edc9a9ee590f3c2b9312f665d0039c93828b7b58f33950bc817a0955a9c5000a8d3e280569f08745ca68", "other"),
        ];
        var pubLock = project.WriteFile("pubspec.lock", """
            packages:
              flutter:
                dependency: "direct main"
                description: flutter
                source: sdk
                version: "0.0.0"
              test:
                dependency: "direct dev"
                description:
                  name: test
                  sha256: "abc"
                  url: "https://pub.dev"
                source: hosted
                version: "1.0.0"
            sdks:
              dart: ">=3.0.0 <4.0.0"
            """);
        var npmLock = project.WriteFile("package-lock.json", """
            { "name": "units", "lockfileVersion": 3, "packages": {
              "": { "name": "units", "devDependencies": { "a": "1.0.0", "mine": "file:mine" } },
              "node_modules/a": { "version": "1.0.0", "resolved": "https://registry.npmjs.org/a/-/a-1.0.0.tgz", "integrity": "sha512-WBQM9fuLkpBn60cFcU9GUnOBEyhwVxbOpyle0gD/abK/W01QtcFtEsDGj3RZYWrpP2UxasHjQ2plCE6FrzLYdg==", "dev": true },
              "node_modules/mine/node_modules/a": { "version": "1.0.0", "resolved": "https://registry.npmjs.org/a/-/a-1.0.0.tgz", "integrity": "sha512-WBQM9fuLkpBn60cFcU9GUnOBEyhwVxbOpyle0gD/abK/W01QtcFtEsDGj3RZYWrpP2UxasHjQ2plCE6FrzLYdg==", "dev": true },
              "node_modules/mine": { "resolved": "mine", "link": true } } }
            """);
        var before = Listed(user.Path);

        var pub = Assert.Single(caches.Pub(user.Combine("pub"), pubLock));
        var npm = Assert.Single(caches.Npm(user.Combine("npm"), npmLock));

        Assert.Equal((ToolCaches.PubVariable, CliRunner.NpmCacheVariable), (pub.Key, npm.Key));
        Assert.Equal((caches.PubCache, caches.NpmCache), (pub.Value!, npm.Value!));
        Assert.Equal(
            ("name: test", "tarball", "entry\n"),
            (File.ReadAllText(Path.Combine(caches.PubCache, "hosted", "pub.dev", "test-1.0.0", "pubspec.yaml")),
                File.ReadAllText(Path.Combine(caches.NpmCache, "_cacache", Content)),
                File.ReadAllText(Path.Combine(caches.NpmCache, "_cacache", Index))));

        // What the lock names, and nothing else of the user's.
        Assert.Equal([".cache", "test-1.0.0"], Names(caches.PubCache, "hosted", "pub.dev"));
        Assert.Equal(["test-versions.json"], Names(caches.PubCache, "hosted", "pub.dev", ".cache"));
        Assert.Equal(["test-1.0.0.sha256"], Names(caches.PubCache, "hosted-hashes", "pub.dev"));
        Assert.Equal(["hosted", "hosted-hashes"], Names(caches.PubCache));
        Assert.Equal([Content, Index], Listed(Path.Combine(caches.NpmCache, "_cacache")).Select(file => file.Item1.Replace('\\', '/')));

        Directory.CreateDirectory(Path.Combine(caches.PubCache, "hosted", "pub.dev", "test-2.0.0"));
        Directory.CreateDirectory(Path.Combine(caches.PubCache, "active_roots"));
        File.AppendAllText(Path.Combine(caches.PubCache, "hosted", "pub.dev", ".cache", "test-versions.json"), "[]");
        File.AppendAllText(Path.Combine(caches.PubCache, "hosted-hashes", "pub.dev", "test-1.0.0.sha256"), "def");
        File.AppendAllText(Path.Combine(caches.NpmCache, "_cacache", Index), "more\n");
        File.WriteAllText(Path.Combine(caches.NpmCache, "_cacache", "content-v2", "sha512", "58", "14", "new"), "fetched");
        Assert.Equal(before, Listed(user.Path));

        own.Dispose();
        Assert.Equal(before, Listed(user.Path));
        Assert.All(held, file => Assert.True(File.Exists(file), file));

        // Every file below the directory, by its path from it, with what it holds.
        static IReadOnlyList<(string, string)> Listed(string directory)
            => [.. Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(file => (Path.GetRelativePath(directory, file), File.ReadAllText(file)))];

        // What a directory holds, by name, and none below it.
        static IReadOnlyList<string> Names(params string[] below)
            => [.. Directory.EnumerateFileSystemEntries(Path.Combine(below)).Select(entry => Path.GetFileName(entry)).Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// A project's lock (<see cref="ShardProject.Lock"/>) names packages of the public registries alone, every entry of it
    /// read (<see cref="ToolCaches.NotOfAPublicRegistry"/>): npm's each from npm's registry, with its hash; pub's each of
    /// pub.dev's or an SDK's; Composer's each GitHub's archive of one commit - none of another registry, which the settings of the machine it was made on could have named,
    /// and none of a git, a path, a file or a link, which would name a place of that machine.
    /// </summary>
    [Theory]
    [InlineData("jest")]
    [InlineData("vitest")]
    [InlineData("playwright")]
    [InlineData("mocha")]
    [InlineData("jasmine")]
    [InlineData("dart")]
    [InlineData("flutter")]
    [InlineData("pest")]
    public void AProjectsLock_NamesThePublicRegistrysPackagesAlone(string captures)
    {
        var (_, name) = new[] { ShardProjects.Jest, ShardProjects.Vitest, ShardProjects.Playwright, ShardProjects.Mocha, ShardProjects.Jasmine, ShardProjects.Dart, ShardProjects.Flutter, ShardProjects.Pest }
            .Select(project => project.Lock!.Value)
            .Single(locked => locked.Folder == captures);
        var lockFile = ShardFixtures.PathOf(captures, name);

        Assert.Empty(ToolCaches.NotOfAPublicRegistry(lockFile));
        Assert.NotEmpty(name switch { "package-lock.json" => ToolCaches.NpmLocked(lockFile), "composer.lock" => ToolCaches.ComposerLocked(lockFile), _ => ToolCaches.PubLocked(lockFile) });
    }

    /// <summary>
    /// The npm of a project of Node.js reads peer dependencies as its lock was made - vitest's as npm 6 did, by its own
    /// <c>.npmrc</c> (<see cref="ShardProjects.Vitest"/>), and jest's, Playwright's, Mocha's and Jasmine's as npm reads them by default - so
    /// every npm command on it reads its tree alike: read where its install runs, of the project alone, no configuration
    /// of the machine's user's or of npm's install read beside it.
    /// </summary>
    /// <param name="captures">The project's captures, which name it.</param>
    /// <param name="asNpm6">Whether its lock was made with npm reading peer dependencies as npm 6 did.</param>
    [Theory]
    [InlineData("jest", false)]
    [InlineData("vitest", true)]
    [InlineData("playwright", false)]
    [InlineData("mocha", false)]
    [InlineData("jasmine", false)]
    public async Task AProjectsNpm_ReadsPeerDependenciesAsItsLockWasMade(string captures, bool asNpm6)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var npm = Found(harness, OperatingSystem.IsWindows() ? "npm.cmd" : "npm");
        var user = temp.WriteFile("user.npmrc", string.Empty);
        var global = temp.WriteFile("global.npmrc", string.Empty);

        new[] { ShardProjects.Jest, ShardProjects.Vitest, ShardProjects.Playwright, ShardProjects.Mocha, ShardProjects.Jasmine }.Single(project => project.Lock!.Value.Folder == captures).WriteTo(temp);

        Assert.Equal(
            asNpm6 ? "true" : "false",
            (await RanAsync(
                harness,
                temp,
                new Dictionary<string, string?> { ["npm_config_legacy_peer_deps"] = null },
                npm,
                "config",
                "get",
                "legacy-peer-deps",
                $"--userconfig={user}",
                $"--globalconfig={global}",
                "--no-update-notifier",
                "--logs-max=0")).Trim());
    }

    /// <summary>
    /// A lock is held to the public registries by every entry it holds: a git, a <c>file:</c>, a path and a linked
    /// dependency, one of another registry and one with no hash are each named, and the project's own entry and a public
    /// registry's are not - of npm's lock, of pub's and of Composer's.
    /// </summary>
    [Fact]
    public void ALocksGitPathFileOrLinkedPackage_IsNamedAsNoPublicRegistrys()
    {
        using var temp = new TempDirectory();
        var npm = temp.WriteFile(
            "package-lock.json",
            """
            { "name": "units", "lockfileVersion": 3, "packages": {
              "": { "name": "units", "devDependencies": { "a": "1.0.0" } },
              "node_modules/a": { "version": "1.0.0", "resolved": "https://registry.npmjs.org/a/-/a-1.0.0.tgz", "integrity": "sha512-AAAA" },
              "node_modules/g": { "version": "1.0.0", "resolved": "git+ssh://git@example.com/g.git#0123456789abcdef" },
              "node_modules/f": { "version": "1.0.0", "resolved": "file:../f" },
              "node_modules/l": { "resolved": "../l", "link": true },
              "node_modules/o": { "version": "1.0.0", "resolved": "https://npm.example.com/o/-/o-1.0.0.tgz", "integrity": "sha512-BBBB" },
              "node_modules/u": { "version": "1.0.0", "resolved": "https://registry.npmjs.org/u/-/u-1.0.0.tgz" },
              "node_modules/p": { "version": "1.0.0" }
            } }
            """);
        var pub = temp.WriteFile(
            "pubspec.lock",
            """
            packages:
              a:
                dependency: "direct dev"
                description:
                  name: a
                  sha256: "0000000000000000000000000000000000000000000000000000000000000000"
                  url: "https://pub.dev"
                source: hosted
                version: "1.0.0"
              f:
                dependency: transitive
                description: flutter
                source: sdk
                version: "0.0.0"
              p:
                dependency: "direct dev"
                description:
                  path: "../p"
                  relative: true
                source: path
                version: "1.0.0"
              g:
                dependency: "direct dev"
                description:
                  path: "."
                  ref: main
                  resolved-ref: "0123456789abcdef0123456789abcdef01234567"
                  url: "https://example.com/g.git"
                source: git
                version: "1.0.0"
              h:
                dependency: transitive
                description:
                  name: h
                  sha256: "0000000000000000000000000000000000000000000000000000000000000000"
                  url: "https://pub.example.com"
                source: hosted
                version: "1.0.0"
            sdks:
              dart: ">=3.0.0 <4.0.0"
            """);

        var composer = temp.WriteFile(
            "composer.lock",
            """
            { "packages": [
              { "name": "app/a", "dist": { "type": "zip", "url": "https://api.github.com/repos/app/a/zipball/0123456789abcdef0123456789abcdef01234567", "reference": "0123456789abcdef0123456789abcdef01234567" } },
              { "name": "app/moved", "dist": { "type": "zip", "url": "https://api.github.com/repos/app/a/zipball/main", "reference": "0123456789abcdef0123456789abcdef01234567" } },
              { "name": "app/other", "dist": { "type": "zip", "url": "https://php.example.com/a/zipball/0123456789abcdef0123456789abcdef01234567", "reference": "0123456789abcdef0123456789abcdef01234567" } }
            ], "packages-dev": [
              { "name": "app/path", "dist": { "type": "path", "url": "../path", "reference": "0123456789abcdef0123456789abcdef01234567" } },
              { "name": "app/source", "source": { "type": "git", "url": "https://example.com/a.git", "reference": "0123456789abcdef0123456789abcdef01234567" } }
            ] }
            """);

        Assert.Equal(["node_modules/g", "node_modules/f", "node_modules/l", "node_modules/o", "node_modules/u", "node_modules/p"], ToolCaches.NotOfAPublicRegistry(npm));
        Assert.Equal(["p", "g", "h"], ToolCaches.NotOfAPublicRegistry(pub));
        Assert.Equal(["app/moved", "app/other", "app/path", "app/source"], ToolCaches.NotOfAPublicRegistry(composer));
    }

    /// <summary>The first of <paramref name="names"/> this machine has, whole; the test ends where it has none (<see cref="BuildTools.LacksRunner(string)"/>).</summary>
    private static string Found(HarnessFactory harness, params string[] names) => Located(harness, names).Path;

    /// <summary>
    /// The first of <paramref name="names"/> this machine has, by that name, as a runner is declared: one word, which a
    /// program's whole path is not where a directory on its way holds a space, as Node.js's own on Windows does.
    /// </summary>
    private static string Named(HarnessFactory harness, params string[] names) => Located(harness, names).Name;

    /// <summary>The first of <paramref name="names"/> this machine has, and its whole path; the test ends where it has none.</summary>
    private static (string Name, string Path) Located(HarnessFactory harness, string[] names)
    {
        foreach (var name in names)
        {
            if (harness.ProcessRunner.Locate(name).Path is { } path)
            {
                return (name, path);
            }
        }

        BuildTools.LacksRunner($"This machine lacks {names[0]}.");
        throw new InvalidOperationException("a runner this machine lacks ends its test");
    }

    /// <summary>PHPUnit, in one file of its own.</summary>
    private static string PhpUnit(HarnessFactory harness) => Found(harness, "phpunit.phar", "phpunit");

    /// <summary>A project's runner, started by Node.js from its packages.</summary>
    private static TestInvocation Node(HarnessFactory harness, string module, params string[] arguments) => Node(harness, null, module, arguments);

    /// <summary>A project's runner, started by Node.js from its packages, with <paramref name="env"/> in its process's environment.</summary>
    private static TestInvocation Node(HarnessFactory harness, EnvironmentVariables? env, string module, params string[] arguments)
        => new() { Runner = Named(harness, "node"), Args = [$"node_modules/{module}", .. arguments], Env = env, SuccessPattern = "passed" };

    /// <summary><paramref name="invocation"/>, which says how many tests ran by <paramref name="pattern"/>, the same line that shows it ran.</summary>
    private static TestInvocation Counting(TestInvocation invocation, string pattern)
        => new() { Runner = invocation.Runner, Args = invocation.Args, WorkingDirectory = invocation.WorkingDirectory, SuccessPattern = pattern, CountPattern = pattern };

    /// <summary>No cache of the test's own: what a program is started with where it writes into none.</summary>
    private static readonly IReadOnlyDictionary<string, string?> NoCache = new Dictionary<string, string?>();

    /// <summary>
    /// Installs the packages of a project for Node.js from its lock (<see cref="NpmInstall"/>), through npm's cache of the
    /// test's own, made of the one the machine's user's npm reads of what the lock names (<see cref="ToolCaches.Npm"/>) -
    /// which npm, started as the install is, says it reads, so the user's own is never the one it writes.
    /// </summary>
    private static async Task InstalledAsync(HarnessFactory harness, TempDirectory temp, ToolCaches caches)
    {
        var npm = Found(harness, OperatingSystem.IsWindows() ? "npm.cmd" : "npm");
        var own = caches.Npm(await ToolCaches.NpmCacheAsync(harness.ProcessRunner, npm, temp.Path), temp.Combine("package-lock.json"));

        // Started as the install is, npm says the cache it reads is the test's own.
        Assert.Equal(
            Path.GetFullPath(caches.NpmCache),
            Path.GetFullPath((await RanAsync(harness, temp, own, npm, "config", "get", "cache", "--no-update-notifier", "--logs-max=0")).Trim()));

        await RanAsync(harness, temp, own, npm, [.. NpmInstall]);
    }

    /// <summary>
    /// Installs the packages of a project of PHP's from its lock alone, by Composer, from the cache of the machine's user, which it only reads (<c>COMPOSER_CACHE_READ_ONLY</c>), and with no network
    /// (<c>COMPOSER_DISABLE_NETWORK</c>) on any machine: the one that is meant to hold every runner fills that cache as it installs them, for each package is asked of an address that answers few who say not who they
    /// are. No script and no plugin of a package runs, the root's version is given so that no git is asked for it, and what Composer keeps for its user is the test's own.
    /// </summary>
    private static async Task ComposedAsync(HarnessFactory harness, TempDirectory temp, ToolCaches caches)
    {
        var php = Found(harness, "php");
        var composer = Found(harness, "composer.phar", "composer");
        var user = (await RanAsync(harness, temp, NoCache, php, composer, "config", "--global", "cache-dir", "--no-plugins", "--no-interaction")).Trim();

        await RanAsync(
            harness,
            temp,
            new Dictionary<string, string?>
            {
                ["COMPOSER_HOME"] = caches.ComposerHome,
                ["COMPOSER_CACHE_DIR"] = user,
                ["COMPOSER_CACHE_READ_ONLY"] = "1",
                ["COMPOSER_DISABLE_NETWORK"] = "1",
                ["COMPOSER_ROOT_VERSION"] = "1.0.0",
            },
            php,
            composer,
            "install",
            "--no-scripts",
            "--no-plugins",
            "--no-interaction",
            "--no-progress");
    }

    /// <summary>
    /// Resolves the packages of a project of Dart's or Flutter's to its lock (<see cref="Locked"/>) through pub's cache of
    /// the test's own, made of the one <paramref name="program"/> reads of what the lock names (<see cref="ToolCaches.Pub"/>):
    /// every package the project was resolved to is read there, and none from the user's own.
    /// </summary>
    private static async Task ResolvedAsync(HarnessFactory harness, TempDirectory temp, ToolCaches caches, string program, params string[] arguments)
    {
        var user = ToolCaches.UserPub(program);

        await RanAsync(harness, temp, caches.Pub(user, temp.Combine("pubspec.lock")), program, arguments);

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
