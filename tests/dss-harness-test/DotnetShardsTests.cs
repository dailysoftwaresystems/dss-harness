using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// How the .NET runners' tests are listed, given and reported, by what they were measured to do: <c>dotnet test</c> on
/// VSTest and on Microsoft.Testing.Platform with the .NET SDKs 10.0.115 and 11.0.100, and xUnit v3's own executable.
/// </summary>
public sealed class DotnetShardsTests : IDisposable
{
    /// <summary>
    /// Nothing it defines tells a failure of its run by its red tests alone from one beside them, so each is left untold,
    /// naming why, whatever the run ended with.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ItsFailure_IsNeverToldItsRedTestsAlone_NamingWhy(int exitCode)
    {
        const string Untold = "xUnit v3's own runner ends 1 where a test failed, as it does where an error came outside its tests - what a class, a collection or the assembly took down - and Microsoft.Testing.Platform's, which ends 2 where a test failed, is started here with no build that says which extensions its program registers, so neither code tells a run that failed by its red tests alone from one that failed beside them too";
        ITestShardStrategy strategy = new XunitShards();

        Assert.Equal((null, Untold, Untold), (strategy.Tells, strategy.Untold, await strategy.BeyondAsync(Shards.Ended(exitCode), TestContext.Current.CancellationToken)));
    }

    private const string Work = @"C:\work\build\leg\bin";

    /// <summary>The 15 tests the captures' first project declares, as its results name them; a theory once for all its rows.</summary>
    private static readonly string[] DeclaredInT =
    [
        "Alpha.Named.Said", "Alpha.Named.Skipped", "Alpha.OfInt.Inherited", "Alpha.OfInt.Own", "Alpha.OfText.Inherited",
        "Alpha.Outer+Inner.Deep", "Alpha.Outer.Shallow", "Alpha.Plain.One", "Alpha.Plain.Two", "Alpha.Plainer.One",
        "Alpha.Rows.Each", "Beta.Alpha.Plain.One", "Beta.Alpha.Plain.Three", "Global.Here", "Réservé.Ça",
    ];

    private readonly TempDirectory _temp = new();

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>What dotnet test on VSTest says first of a run that ended 1 that may have failed beyond its red tests.</summary>
    private const string Vsted = "dotnet test on VSTest ends 1 wherever its run failed, and ";

    /// <summary>The lines xUnit's adapter tells of two red tests, as errors of the run: as measured.</summary>
    private const string RedLines = "Error:[xUnit.net 00:00:00.35]     A.Rows(i: 2) [FAIL]\nError:[xUnit.net 00:00:00.36]     A.Red [FAIL]";

    /// <summary>
    /// dotnet test on VSTest says a failed run's failure is its red tests' alone only where it ended 1, every test it was dealt reported an outcome, each test project it started wrote a report, no report of them
    /// names an error but the line xUnit's adapter tells of a red test, or a run that failed with none red, and MSBuild printed no error of a project: each word as xUnit, NUnit and MSTest were measured to leave it.
    /// </summary>
    /// <param name="exitCode">What the run ended with.</param>
    /// <param name="outcome">What its one report says its run came to.</param>
    /// <param name="red">Its red tests, apart by <c>|</c>.</param>
    /// <param name="infos">What its run information says, a line each, its outcome before its text.</param>
    /// <param name="printed">What it printed.</param>
    /// <param name="given">What its command is given beside.</param>
    /// <param name="why">Why it may have failed beyond them; none where it did not.</param>
    [Theory]
    [InlineData(1, "Failed", "A.Red|A.Rows(i: 2)", RedLines, "", "", null)]
    [InlineData(1, "Failed", "Red", "", "  Failed Red\n  error: what a test wrote [of it]\n", "", null)]
    [InlineData(1, "Failed", "Red", "Warning:Data collection : Could not find data collector 'x'", "", "", null)]
    [InlineData(2, "Failed", "Red", "", "", "", "dotnet test on VSTest ended 2, and it ends 1 where a test failed")]
    [InlineData(null, "Failed", "Red", "", "", "", "dotnet test on VSTest ended otherwise than with a code of its own, and it ends 1 where a test failed")]
    [InlineData(1, "Failed", "A.Red|A.Rows(i: 2)", RedLines + "\nError:[xUnit.net 00:00:00.27]     [Test Class Cleanup Failure (A)] System.InvalidOperationException", "", "",
        Vsted + "its report 'a.trx' names 1 error(s) beside its tests, the first '[xUnit.net 00:00:00.27]     [Test Class Cleanup Failure (A)] System.InvalidOperationException'")]
    [InlineData(1, "Failed", "A.Red", RedLines, "", "", Vsted + "its report 'a.trx' names 1 error(s) beside its tests, the first '[xUnit.net 00:00:00.35]     A.Rows(i: 2) [FAIL]'")]
    [InlineData(1, "Failed", "Red", "Error:TearDown failed for test fixture A\nError:TearDown : System.InvalidOperationException : the clean-up", "", "",
        Vsted + "its report 'a.trx' names 2 error(s) beside its tests, the first 'TearDown failed for test fixture A'")]
    [InlineData(1, "Failed", "Red", "Error:The active test run was aborted. Reason: Test host process crashed", "", "",
        Vsted + "its report 'a.trx' names 1 error(s) beside its tests, the first 'The active test run was aborted. Reason: Test host process crashed'")]
    [InlineData(1, "Failed", "", "Warning:No test matches the given testcase filter", "", "", Vsted + "its report 'a.trx' says its run failed, and holds no red test")]
    [InlineData(1, "", "Red", "", "", "", Vsted + "its report 'a.trx' does not say how its run came out")]
    [InlineData(1, "Failed", "Red", "", "/p/coverlet.msbuild.targets(73,5): error : The minimum line coverage is below the specified 100 [/t/C.csproj]\n", "",
        Vsted + "MSBuild printed an error: '/p/coverlet.msbuild.targets(73,5): error : The minimum line coverage is below the specified 100 [/t/C.csproj]'")]
    [InlineData(1, "Failed", "Red", "", "/t/p.csproj(1,32): error : of the project\n", "", Vsted + "MSBuild printed an error: '/t/p.csproj(1,32): error : of the project'")]
    [InlineData(1, "Failed", "Red", "", "/t/Directory.Solution.targets(1,2): error GATE1: no [/t/x.slnx]\n", "", Vsted + "MSBuild printed an error: '/t/Directory.Solution.targets(1,2): error GATE1: no [/t/x.slnx]'")]
    [InlineData(1, "Failed", "Red", "", "MSBUILD : error MSB1025: an internal failure\n", "", Vsted + "MSBuild printed an error: 'MSBUILD : error MSB1025: an internal failure'")]
    [InlineData(1, "Failed", "Red", "", "a.txt(3,4): shop gate error GATE1: of a kind [/t/p.csproj]\n", "", Vsted + "MSBuild printed an error: 'a.txt(3,4): shop gate error GATE1: of a kind [/t/p.csproj]'")]
    [InlineData(1, "Failed", "Red", "", "/t/p.csproj(12,50): error my-gate: of Error\n", "", Vsted + "MSBuild printed an error: '/t/p.csproj(12,50): error my-gate: of Error'")]
    [InlineData(1, "Failed", "Red", "", "", "-tl:off", null)]
    [InlineData(1, "Failed", "Red", "", "", "--tl:on", Vsted + "it is given '--tl:on', by which MSBuild may print no error, or not as it is read")]
    [InlineData(1, "Failed", "Red", "", "", "-terminallogger", Vsted + "it is given '-terminallogger', by which MSBuild may print no error, or not as it is read")]
    [InlineData(1, "Failed", "Red", "", "", "-clp:WarningsOnly", Vsted + "it is given '-clp:WarningsOnly', by which MSBuild may print no error, or not as it is read")]
    public async Task Vstest_SaysAFailureIsItsRedTestsAlone_WhereItsReportsAndMSBuildNameNoOtherError(int? exitCode, string outcome, string red, string infos, string printed, string given, string? why)
    {
        ITestShardStrategy vstest = new VstestShards();
        var report = Trx("a.trx", outcome, red, infos);
        var tests = Shards.Tests(_temp.Path, "dotnet", _ => ["test", "x.sln", "--no-build", .. given.Length == 0 ? Array.Empty<string>() : [given]], Unasked, "--filter-class") with { Root = _temp.Path };
        var ended = Shards.Ended(exitCode, printed, tests) with { Reported = true, Reports = () => [report], Started = Projects("a.dll") };

        Assert.NotNull(vstest.Tells);
        Assert.Null(vstest.Untold);
        Assert.Equal(why, await vstest.BeyondAsync(ended, TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// A project it started that wrote no report, none it is known to have started, a test that reported no outcome, a report that is no TRX, and a switch in a response file MSBuild reads unasked each leave it untold;
    /// a report of a project that ran no test, its run completed, does not.
    /// </summary>
    [Fact]
    public async Task Vstest_LeavesItUntold_WhereAProjectsReportIsMissing()
    {
        ITestShardStrategy vstest = new VstestShards();
        var (red, none, torn) = (Trx("a.trx", "Failed", "Red", string.Empty), Trx("b.trx", "Completed", string.Empty, "Warning:No test matches the given testcase filter"), _temp.WriteFile("c.trx", "<TestRun><Results>"));
        var tests = Shards.Tests(_temp.Path, "dotnet", _ => ["test", "x.sln", "--no-build"], Unasked, "--filter-class") with { Root = _temp.Path };

        Assert.Null(await BeyondAsync([red, none], Projects("a.dll", "b.dll"), true));
        Assert.Equal(Vsted + "it started 2 test project(s) and wrote 1 report(s)", await BeyondAsync([red], Projects("a.dll", "b.dll"), true));
        Assert.Equal(Vsted + "MSBuild said nothing of the test projects it was about to start, so whether each wrote a report is not read", await BeyondAsync([red], null, true));
        Assert.StartsWith(Vsted + "its reports do not hold an outcome of each test it was dealt", await BeyondAsync([red], Projects("a.dll"), false), StringComparison.Ordinal);
        Assert.StartsWith(Vsted + "what its report says of its run could not be read: ", await BeyondAsync([torn], Projects("a.dll"), true), StringComparison.Ordinal);

        Assert.Equal(Vsted + "it is given 'MSBUILDTERMINALLOGGER=on', by which MSBuild may print no error, or not as it is read", await vstest.BeyondAsync(
            Shards.Ended(1, string.Empty, tests) with { Reported = true, Reports = () => [red], Started = Projects("a.dll"), Variables = new Dictionary<string, string?> { ["MSBuildTerminalLogger"] = "on" } },
            TestContext.Current.CancellationToken));

        _temp.WriteFile("Directory.Build.rsp", "\"-clp:ErrorsOnly\"\n");
        Assert.Equal(Vsted + "it is given '-clp:ErrorsOnly', by which MSBuild may print no error, or not as it is read", await BeyondAsync([red], Projects("a.dll"), true));

        _temp.WriteFile("Directory.Build.rsp", "-noconlog\n");
        Assert.Equal(Vsted + "it is given '-noconlog', by which MSBuild may print no error, or not as it is read", await BeyondAsync([red], Projects("a.dll"), true));

        Task<string?> BeyondAsync(IReadOnlyList<string> reports, IReadOnlyDictionary<string, BuiltApplication?>? started, bool reported)
            => vstest.BeyondAsync(Shards.Ended(1, string.Empty, tests) with { Reported = reported, Reports = () => reports, Started = started }, TestContext.Current.CancellationToken);
    }

    /// <summary>Test projects on VSTest as MSBuild said them, which register nothing it knows.</summary>
    private static Dictionary<string, BuiltApplication?> Projects(params string[] assemblies) => assemblies.ToDictionary(assembly => assembly, _ => (BuiltApplication?)null, StringComparer.Ordinal);

    /// <summary>A TRX of one passed test and <paramref name="red"/>, whose run says <paramref name="outcome"/> and <paramref name="infos"/>; answers where it is.</summary>
    private string Trx(string name, string outcome, string red, string infos)
    {
        System.Xml.Linq.XNamespace of = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";

        return _temp.WriteFile(name, new System.Xml.Linq.XElement(
            of + "TestRun",
            new System.Xml.Linq.XElement(
                of + "Results",
                red.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(test => (Test: test, Outcome: "Failed")).Append((Test: "Green", Outcome: "Passed"))
                    .Select(test => new System.Xml.Linq.XElement(of + "UnitTestResult", new System.Xml.Linq.XAttribute("testName", test.Test), new System.Xml.Linq.XAttribute("outcome", test.Outcome)))),
            new System.Xml.Linq.XElement(
                of + "ResultSummary",
                new System.Xml.Linq.XAttribute("outcome", outcome),
                new System.Xml.Linq.XElement(
                    of + "RunInfos",
                    infos.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(info => info.Split(':', 2))
                        .Select(info => new System.Xml.Linq.XElement(of + "RunInfo", new System.Xml.Linq.XAttribute("outcome", info[0]), new System.Xml.Linq.XElement(of + "Text", info[1])))))).ToString());
    }

    /// <summary>What dotnet test on Microsoft.Testing.Platform says first of a run that ended 2 that may have failed beyond its red tests.</summary>
    private const string Session = "Microsoft.Testing.Platform ends 2 where a test failed, whatever else its session came to, and ";

    /// <summary>
    /// dotnet test on Microsoft.Testing.Platform says a failed run's failure is its red tests' alone only where it ended 2 -
    /// which it ends with only where each application that failed ended 2, as one does where a test failed - and all else
    /// that could have ended a session of it beside its tests is read and holds: nothing its applications read - their
    /// command line, their configuration file, the variables they start with, what their project gives them - asks for a
    /// least count of tests, coverage or a deadline, their builds register no extension but those shown harmless, by the
    /// entry point the build generates, as their builds said before their tests started and MSBuild said the same as it was
    /// about to start each, and each test they were dealt reported an outcome. Anything unread or set leaves it untold,
    /// naming which.
    /// </summary>
    /// <param name="condition">What differs from a run of which all holds.</param>
    /// <param name="beyond">
    /// What the strategy says of it, <c>{app}</c> and <c>{config}</c> standing for the application and its configuration file;
    /// empty where its failure is its red tests' alone.
    /// </param>
    [Theory]
    [InlineData("holds", "")]
    [InlineData("empty deadline", "")]
    [InlineData("ended 1", "dotnet test ended 1, and it ends 2 only where each test application that failed ended 2, as one does where a test failed")]
    [InlineData("ended otherwise", "dotnet test ended otherwise than with a code of its own, and it ends 2 only where each test application that failed ended 2, as one does where a test failed")]
    [InlineData("minimum", Session + "a least count of tests is asked by '--minimum-expected-tests'")]
    [InlineData("coverage", Session + "coverage is asked by '--coverage-output-format'")]
    [InlineData("coverage variable", Session + "coverage is asked by '--coverage' in 'commandLineOptions__coverage'")]
    [InlineData("timeout", Session + "a deadline is given by '--timeout'")]
    [InlineData("deadline variable", Session + "a deadline is given by TESTINGPLATFORM_DEADLINE, which they start with")]
    [InlineData("configured minimum", Session + "a least count of tests is asked by '--minimum-expected-tests' in '{config}'")]
    [InlineData("configured deadline", Session + "a deadline is given by TESTINGPLATFORM_DEADLINE in '{config}'")]
    [InlineData("configuration unread", Session + "a configuration file of its test applications could not be read, so what it asks is not read")]
    [InlineData("no applications", Session + "MSBuild said nothing of the test applications it was about to start, so what they read and register is not read")]
    [InlineData("no record", Session + "MSBuild said nothing of the test applications it was about to start, so what they read and register is not read")]
    [InlineData("no start", Session + "where its test applications start is not known, so what they read of a file is not read")]
    [InlineData("not built", Session + "MSBuild did not say, as it was about to start '{app}', what it registers and is given by its project")]
    [InlineData("own entry point", Session + "the entry point of '{app}' is its project's own, which registers what its code says")]
    [InlineData("differs", Session + "what MSBuild said, as it was about to start '{app}', of what it registers and is given by its project is not what its build said of it before its tests started, and its tests may have written it")]
    [InlineData("hang dump", Session + "'{app}' registers Microsoft.Testing.Extensions.HangDump.TestingPlatformBuilderHook, which nothing here shows cannot end its session beside its tests")]
    [InlineData("project options untold", Session + "what the project of '{app}' gives it on its command line cannot be told option by option, or names a file that is not read")]
    [InlineData("project timeout", Session + "a deadline is given by '--timeout', which the project of '{app}' gives it")]
    [InlineData("project deadline", Session + "a deadline is given by TESTINGPLATFORM_DEADLINE, which the project of '{app}' gives it")]
    [InlineData("project minimum", Session + "a least count of tests is asked by commandLineOptions__minimum-expected-tests, which the project of '{app}' gives it")]
    [InlineData("unlisted", Session + "which tests it was dealt is not listed, so whether each reported an outcome is not read")]
    [InlineData("unreported", Session + "it did not report each test it was dealt, as a session aborted does not")]
    [InlineData("several", Session + "a least count of tests is asked by '--minimum-expected-tests'; it did not report each test it was dealt, as a session aborted does not")]
    public async Task ThePlatform_TellsAFailureIsItsRedTestsAlone_OnlyWhereItEnded2_AndNothingElseCouldHaveEndedItsSession(string condition, string beyond)
    {
        var application = _temp.Combine("bin", "T.dll");
        var config = TestingPlatformConfiguration.Beside(application);
        List<string> extensions = ["Microsoft.Testing.Platform.MSBuild.TestingPlatformBuilderHook", "Microsoft.Testing.Extensions.TrxReport.TestingPlatformBuilderHook"];

        Directory.CreateDirectory(Path.GetDirectoryName(application)!);

        if (condition == "hang dump")
        {
            extensions.Add("Microsoft.Testing.Extensions.HangDump.TestingPlatformBuilderHook");
        }

        if (condition.StartsWith("configur", StringComparison.Ordinal))
        {
            File.WriteAllText(
                config,
                condition switch
                {
                    "configured minimum" => """{ "commandLineOptions": { "minimum-expected-tests": 5 } }""",
                    "configured deadline" => """{ "environmentVariables": { "TESTINGPLATFORM_DEADLINE": "600000" } }""",
                    _ => "{ not json",
                });
        }

        var built = new BuiltApplication(
            condition == "own entry point" ? null : extensions,
            condition switch
            {
                "project deadline" => ["TESTINGPLATFORM_DEADLINE"],
                "project minimum" => ["commandLineOptions__minimum-expected-tests"],
                _ => [],
            },
            condition switch
            {
                "project options untold" => null,
                "project timeout" => ["--report-trx", "--timeout"],
                _ => ["--report-trx"],
            }) { Differs = condition == "differs" ? "is not what its build said of it before its tests started, and its tests may have written it" : null };
        var tests = PlatformTests(
            Unasked,
            condition switch
            {
                "minimum" or "several" => ["--no-build", "--minimum-expected-tests", "5"],
                "coverage" => ["--no-build", "--", "--coverage-output-format", "cobertura"],
                "timeout" => ["--no-build", "--", "--timeout", "10m"],
                _ => ["--no-build"],
            }) with
        {
            ApplicationsStart = condition == "no start" ? null : _temp.Path,
        };
        var ended = Shards.Ended(condition switch { "ended 1" => 1, "ended otherwise" => (int?)null, _ => 2 }, string.Empty, tests) with
        {
            Variables = condition switch
            {
                "deadline variable" => new Dictionary<string, string?> { ["TESTINGPLATFORM_DEADLINE"] = "600000" },
                "empty deadline" => new Dictionary<string, string?> { ["TESTINGPLATFORM_DEADLINE"] = string.Empty },
                "coverage variable" => new Dictionary<string, string?> { ["commandLineOptions__coverage"] = "true" },
                _ => new Dictionary<string, string?>(),
            },
            Reported = condition switch { "unlisted" => (bool?)null, "unreported" or "several" => false, _ => true },
            Started = condition switch
            {
                "no applications" => new Dictionary<string, BuiltApplication?>(),
                "no record" => null,
                "not built" => new Dictionary<string, BuiltApplication?> { [application] = null },
                _ => new Dictionary<string, BuiltApplication?> { [application] = built },
            },
        };

        Assert.Equal(
            beyond.Length == 0 ? null : beyond.Replace("{app}", application, StringComparison.Ordinal).Replace("{config}", config, StringComparison.Ordinal),
            await new TestingPlatformShards().BeyondAsync(ended, TestContext.Current.CancellationToken));
    }

    // ---- Which strategy serves which tests.

    /// <summary>
    /// <c>dotnet test</c> is on Microsoft.Testing.Platform where the nearest global.json at or above where it starts says
    /// so, as the SDK reads it, and on VSTest where that file says nothing or there is none. Each runner has one strategy.
    /// </summary>
    [Fact]
    public void The_nearest_global_json_says_which_platform_dotnet_test_is_on()
    {
        var outer = Directory.CreateDirectory(Path.Combine(_temp.Path, "outer")).FullName;
        var inner = Directory.CreateDirectory(Path.Combine(outer, "inner")).FullName;

        File.WriteAllText(Path.Combine(outer, "global.json"), """{ "test": { "runner": "Microsoft.Testing.Platform" } }""");

        Assert.Equal([typeof(TestingPlatformShards)], Serving(DotnetTests(inner)));

        File.WriteAllText(Path.Combine(inner, "global.json"), """{ "sdk": {} }""");

        Assert.Equal([typeof(VstestShards)], Serving(DotnetTests(inner)));
        Assert.Equal([typeof(VstestShards)], Serving(DotnetTests(_temp.Path)));
    }

    /// <summary>xUnit v3's own executable is known by the options only it takes, whatever it is called; another runner is served by none.</summary>
    [Theory]
    [InlineData("./tests/Suite.Tests", "--filter-class", true)]
    [InlineData("./tests/Suite.Tests", "-class", true)]
    [InlineData("dotnet", "-method", true)]
    [InlineData("./tests/Suite.Tests", "--filter", false)]
    [InlineData("./tests/Suite.Tests", null, false)]
    [InlineData("rspec", "-e", false)]
    public void Xunits_own_executable_is_known_by_its_options(string runner, string? filterArg, bool serves)
        => Assert.Equal(serves ? [typeof(XunitShards)] : [], Serving(Shards.Tests(_temp.Path, runner, _ => [], Unasked, filterArg)));

    /// <summary>Its options in its args say so as much as its filterArg does, and <c>dotnet test</c>'s own are never taken for its.</summary>
    [Fact]
    public void Xunits_options_among_its_args_say_so_too()
    {
        Assert.Equal([typeof(XunitShards)], Serving(Shards.Tests(_temp.Path, "./suite", _ => ["--filter-trait", "a=b"], Unasked)));
        Assert.Equal([typeof(VstestShards)], Serving(Shards.Tests(_temp.Path, "dotnet", _ => ["test", "x.sln", "--no-build"], Unasked, "--filter-class")));
    }

    // ---- VSTest.

    /// <summary>
    /// VSTest's tests are listed by their fully qualified names, from each assembly <c>dotnet test</c> says it would run: its
    /// own listing shows a test by a name that may not say its class. Each is asked by itself, with what its project gives
    /// VSTest - its framework, platform, settings and adapters, whole against the project's directory, and the filter as
    /// MSBuild reads it - and what stands after the command's <c>--</c>. A unit is a class, over every assembly it is in.
    /// </summary>
    [Theory]
    [InlineData("10")]
    [InlineData("11")]
    public async Task Vstests_classes_are_listed_by_the_assemblies_dotnet_test_runs(string sdk)
    {
        // The last two are of the second project.
        var names = ShardFixtures.Text("vstest", "names.txt").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var more = _temp.Combine("more");
        var answers = Vstest(
            ShardFixtures.Text("vstest", $"list-tests-sdk-{sdk}.txt"),
            assembly => string.Join('\n', assembly.EndsWith("T.dll", StringComparison.Ordinal) ? names[..15] : names[15..]),
            says: assembly => assembly.EndsWith("T.dll", StringComparison.Ordinal)
                ? $"platform=x64\nsettings=my.runsettings\nadapters=adapters; {more};\nfilter=Category!=slow;net\nfrom={_temp.Combine("T")}\n"
                : "platform=AnyCPU\nsettings=\nadapters=\nfilter=Category!=slow;net\nfrom=\n");
        var tests = Tests(answers, ["--filter", "Category!=slow%3Bnet", "--logger", "trx", "--settings", "my.runsettings", "--", "xUnit.MaxParallelThreads=2"]);
        var listing = (await new VstestShards().ListAsync(tests, TestContext.Current.CancellationToken))!;

        Assert.Equal(
            [
                "Alpha.Named", "Alpha.OfInt", "Alpha.OfText", "Alpha.Outer", "Alpha.Outer+Inner", "Alpha.Plain", "Alpha.Plainer",
                "Alpha.Rows", "Beta.Alpha.Plain", "Gamma.Only", "Global", "Réservé",
            ],
            listing.Units.Select(unit => unit.Name).Order(StringComparer.Ordinal));
        Assert.Equal(
            ["Alpha.Plain.Four", "Alpha.Plain.One", "Alpha.Plain.Two"],
            listing.Units.Single(unit => unit.Name == "Alpha.Plain").Tests.Select(test => test.Name).Order(StringComparer.Ordinal));

        // Asked where nothing it prints is translated, the option last of its own: SDK 11 takes a value after it.
        Assert.Equal(
            ["test", "S2.slnx", "--no-build", "--filter", "Category!=slow%3Bnet", "--logger", "trx", "--settings", "my.runsettings", "--list-tests", "--", "xUnit.MaxParallelThreads=2"],
            answers.Asked[0].Arguments);
        Assert.Equal("en", answers.Asked[0].Environment["DOTNET_CLI_UI_LANGUAGE"]);
        Assert.Equal(Path.Combine(tests.Results, "assemblies", "asked.targets"), answers.Asked[0].Environment[VstestAssembly.Variable]);

        Assert.Equal(
            [
                [
                    "vstest", $@"{Work}\T\release\T.dll", "--framework:.NETCoreApp,Version=v10.0", "--platform:x64",
                    $"--Settings:{Path.Combine(_temp.Path, "T", "my.runsettings")}", $"--TestAdapterPath:{Path.Combine(_temp.Path, "T", "adapters")}",
                    $"--TestAdapterPath:{more}", "--TestCaseFilter:Category!=slow;net", "--ListFullyQualifiedTests",
                    $"--ListTestsTargetPath:{Path.Combine(tests.Results, "assemblies", "names-1.txt")}", "--", "xUnit.MaxParallelThreads=2",
                ],
                [
                    "vstest", $@"{Work}\U\release\U.dll", "--framework:.NETCoreApp,Version=v10.0", "--TestCaseFilter:Category!=slow;net",
                    "--ListFullyQualifiedTests", $"--ListTestsTargetPath:{Path.Combine(tests.Results, "assemblies", "names-2.txt")}", "--",
                    "xUnit.MaxParallelThreads=2",
                ],
            ],
            answers.Asked.Skip(1).Select(command => command.Arguments));

        // Each project's answer is asked for of the listing alone, so nothing of how the tests run changes.
        Assert.All(answers.Asked.Skip(1), command => Assert.False(command.Environment.ContainsKey(VstestAssembly.Variable)));
    }

    /// <summary>
    /// What is read after the SDK's targets says what each test project gives VSTest, before its target runs, and reads the
    /// file the environment named there already, where that is there, as the tests' own run does: named in a variable of
    /// its own, so nothing its path holds is read as MSBuild's.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("their's & own.targets")]
    public void Each_project_is_asked_by_a_file_msbuild_reads_after_the_sdks_targets(string? before)
    {
        var tests = Tests(Unasked) with { Variable = name => name == VstestAssembly.Variable ? before : null };
        var asking = VstestAssembly.Asking(tests, tests.Command);
        var asked = System.Xml.Linq.XDocument.Load(asking.Environment["CustomAfterMicrosoftCommonTargets"]).Root!;

        Assert.Equal(tests.Command.Arguments, asking.Arguments);
        Assert.Equal(before, asking.Environment.GetValueOrDefault("DssHarnessCustomAfterMicrosoftCommonTargets"));
        Assert.Equal(
            [
                (
                    "$(DssHarnessCustomAfterMicrosoftCommonTargets)",
                    "'$(DssHarnessCustomAfterMicrosoftCommonTargets)' != '' and Exists('$(DssHarnessCustomAfterMicrosoftCommonTargets)')"),
            ],
            asked.Elements("Import").Select(import => ((string)import.Attribute("Project")!, (string)import.Attribute("Condition")!)));
        Assert.Equal(
            ("VSTest", "'$(IsTestProject)' == 'true'"),
            ((string)asked.Element("Target")!.Attribute("BeforeTargets")!, (string)asked.Element("Target")!.Attribute("Condition")!));
    }

    /// <summary>
    /// A listing that names no assembly says nothing of the leg's tests - <c>dotnet test</c> exits 0 over a directory
    /// nothing was built in - and is refused, never read as no tests. So are a failed listing, one that names none of an
    /// assembly's tests where it shows some of them or cannot show that there are none, though it names another's, and
    /// one that names more tests than would run.
    /// </summary>
    [Theory]
    [InlineData(0, "", "", 0, "", "dotnet test --list-tests named no test assembly, so nothing says the leg's build is there")]
    [InlineData(1, "boom", "", 0, "", "dotnet test --list-tests failed: it exited 1: boom")]
    [InlineData(0, "Test run for a.dll (x)\n    A.B.C\n", "", 1, "", "dotnet vstest could not name the tests of 'a.dll': it exited 1: no such file")]
    [InlineData(0, "Test run for a.dll (x)\nTest run for b.dll (x)\n    1\n    2\n", "a.dll", 0, "Shown:\n    A.B.D\n", "dotnet vstest named no test of 'b.dll', and shows 1 test(s) of it")]
    [InlineData(0, "Test run for a.dll (x)\n    1\n", "", 0, null, "dotnet vstest named no test of 'a.dll', and could not show that it has none: it exited 1: no such framework")]
    [InlineData(
        0,
        "Test run for a.dll (x)\n    A.B.C\n",
        "a.dll a.dll",
        0,
        "",
        "dotnet test would run 1 test(s), and dotnet vstest named 2: what chooses a project's tests reaches one of them alone. Give it in "
            + "the invocation, as a filter or with --settings")]
    public async Task A_vstest_listing_that_says_nothing_certain_is_refused(int exit, string listed, string namesOf, int named, string? shown, string why)
    {
        // A name of each assembly for each time it is said here.
        var tests = Tests(Vstest(
            listed,
            assembly => string.Concat(namesOf.Split(' ').Where(one => one == assembly).Select((one, at) => $"{one}.Test{at}\n")),
            exit,
            named,
            shown: shown));
        var refused = await Assert.ThrowsAsync<HarnessException>(() => new VstestShards().ListAsync(tests, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.CommandFailed, refused.ExitCode);
        Assert.Equal($"{why}. No test was run.", refused.Message);
    }

    /// <summary>
    /// Each assembly is asked for its names by itself, for its own framework, so every one is listed, and one of whose tests
    /// none is named is known.
    /// </summary>
    [Fact]
    public async Task Each_assembly_is_asked_by_itself_for_its_own_framework()
    {
        var answers = Vstest(
            "Test run for new/a.dll (.NETCoreApp,Version=v10.0)\n    1\nTest run for old/a.dll (.NETCoreApp,Version=v8.0)\n    2\n"
            + "Test run for new/b.dll (.NETCoreApp,Version=v10.0)\n    3\n",
            assembly => assembly switch { "new/a.dll" => "New.One\n", "new/b.dll" => "New.Two\n", _ => "Old.One\n" });
        var listing = (await new VstestShards().ListAsync(Tests(answers), TestContext.Current.CancellationToken))!;

        Assert.Equal(
            [
                ["new/a.dll", "--framework:.NETCoreApp,Version=v10.0"],
                ["new/b.dll", "--framework:.NETCoreApp,Version=v10.0"],
                ["old/a.dll", "--framework:.NETCoreApp,Version=v8.0"],
            ],
            answers.Asked.Skip(1).Select(command => command.Arguments.Skip(1).Take(2)));
        Assert.Equal(["New.One", "New.Two", "Old.One"], listing.Units.SelectMany(unit => unit.Tests).Select(test => test.Name));
    }

    /// <summary>
    /// VSTest writes a theory's name again for each batch that holds a row of it, so one assembly's names are each one test,
    /// however often it wrote them. Two assemblies that name one test each run it, and so list it twice.
    /// </summary>
    [Fact]
    public async Task A_name_is_one_test_of_each_assembly_however_often_vstest_writes_it()
    {
        var listing = await new VstestShards().ListAsync(
            Tests(Vstest(
                "Test run for a.dll (x)\n    1\n    2\n    3\nTest run for b.dll (x)\n    1\n",
                assembly => assembly == "a.dll" ? "A.B.Theory\nA.B.Fact\nA.B.Theory\n" : "A.B.Fact\n")),
            TestContext.Current.CancellationToken);

        Assert.Equal(["A.B.Theory", "A.B.Fact", "A.B.Fact"], Assert.Single(listing.Units).Tests.Select(test => test.Name));
    }

    /// <summary>
    /// What <c>dotnet test</c> says it runs and what the projects say they give VSTest are held to each other: an assembly
    /// only one of them names is refused, for what is listed of it would be a guess.
    /// </summary>
    [Theory]
    [InlineData(
        false,
        "dotnet test --list-tests says it runs 'b.dll' (x), and its project did not say what it gives VSTest, so its tests could not be "
            + "listed as they would run: the listing asks it by CustomAfterMicrosoftCommonTargets, which something sets instead. Have what "
            + "sets it import the file it named before")]
    [InlineData(true, "dotnet test --list-tests did not say it runs 'c.dll' (x), which its project gives VSTest")]
    public async Task What_dotnet_test_runs_and_what_its_projects_say_are_the_same_assemblies(bool another, string why)
    {
        var listed = "Test run for a.dll (x)\nTest run for b.dll (x)\n    1\n";
        var answers = another
            ? Vstest(listed, _ => "A.B.C\n", also: "c.dll")
            : Vstest(listed, _ => "A.B.C\n", says: assembly => assembly == "b.dll" ? null : "filter=\n");
        var refused = await Assert.ThrowsAsync<HarnessException>(() => new VstestShards().ListAsync(Tests(answers), TestContext.Current.CancellationToken));

        Assert.Equal((HarnessExit.CommandFailed, $"{why}. No test was run."), (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// A project that chooses its tests by a filter of its own is refused where the command gives none: each shard's filter
    /// would take its place, and the shards between them run tests the whole run does not. The command's takes its place in
    /// the whole run too, and is then listed by.
    /// </summary>
    [Fact]
    public async Task A_projects_own_filter_is_refused_where_the_command_gives_none()
    {
        var answers = Vstest("Test run for a.dll (x)\n    1\n", _ => "A.B.C\n", says: _ => "filter=Category=fast\n");
        var refused = await Assert.ThrowsAsync<HarnessException>(() => new VstestShards().ListAsync(Tests(answers), TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.CommandFailed,
                "the project of 'a.dll' chooses its tests by a VSTestTestCaseFilter of its own, 'Category=fast', whose place the filter each "
                + "shard is given takes. Give it in the invocation instead, as a filter. No test was run."),
            (refused.ExitCode, refused.Message));
        Assert.Single((await new VstestShards().ListAsync(Tests(answers, ["--filter", "Category=fast"]), TestContext.Current.CancellationToken))!.Units);
    }

    /// <summary>A selection that chooses nothing of an assembly that is there is a listing of no units, not a refusal.</summary>
    [Fact]
    public async Task A_vstest_selection_of_nothing_lists_nothing()
        => Assert.Empty((await new VstestShards().ListAsync(Tests(Vstest("Test run for a.dll (x)\nNo test matches\n", _ => "")), TestContext.Current.CancellationToken))!.Units);

    /// <summary>
    /// VSTest is given each test by its whole name, in one filter beside the one the leg's command gives, every character
    /// either VSTest or MSBuild reads specially written so each reads it as itself.
    /// </summary>
    [Fact]
    public void Vstest_is_given_every_name_exactly()
    {
        var names = ShardFixtures.Text("vstest", "odd-names.txt").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var tests = Tests(Unasked, ["--filter", "A|B", "--", "x=y"]);
        var run = Assert.Single(new VstestShards().Give(
            tests,
            new TestListing([]),
            [new TestUnit("Odd.Names", [.. names.Select(name => new ListedTest(name, name))])],
            Shards.Next(tests)));

        Assert.Equal(["test", "S2.slnx", "--no-build", "--filter"], run.Command.Arguments.Take(4));
        Assert.Equal(["--logger", "trx", "--results-directory", run.Results, "--", "x=y"], run.Command.Arguments.Skip(5));

        var filter = run.Command.Arguments[4];

        Assert.StartsWith("(A|B)&(FullyQualifiedName=Odd.Names.plain words|", filter, StringComparison.Ordinal);
        Assert.Contains(@"|FullyQualifiedName=Odd.Names.a \(b\) c|FullyQualifiedName=Odd.Names.a \| b|", filter, StringComparison.Ordinal);
        Assert.Contains("|FullyQualifiedName=Odd.Names.semi%3B colon|FullyQualifiedName=Odd.Names.comma%2C here|", filter, StringComparison.Ordinal);
        Assert.Contains("|FullyQualifiedName=Odd.Names.percent %2541 %25|", filter, StringComparison.Ordinal);
        Assert.Contains("|FullyQualifiedName=Odd.Names.quote %22 in|FullyQualifiedName=Odd.Names.apos %27 in|", filter, StringComparison.Ordinal);
        Assert.Contains(@"|FullyQualifiedName=Odd.Names.dollar %24\(x\) %4045|", filter, StringComparison.Ordinal);
    }

    /// <summary>Without a filter of the command's own, the names alone are the filter.</summary>
    [Fact]
    public void Vstest_is_given_the_names_alone_where_nothing_else_chooses()
        => Assert.Equal("FullyQualifiedName=A.B.C", Filter(Assert.Single(Give(new VstestShards(), Tests(Unasked), Unit("A.B", "A.B.C")))));

    /// <summary>More names than a command line holds are given over several runs, every one of them once, each with the command's own filter.</summary>
    [Fact]
    public void More_names_than_a_command_line_holds_are_several_vstest_runs()
    {
        string[] names = [.. Enumerable.Range(0, 1500).Select(at => $"Some.Long.Namespace.Of.Tests.Class{at / 100:00}.Method{at:0000}")];
        var tests = Tests(Unasked, ["--filter", "Category=x"]);
        var runs = Give(new VstestShards(), tests, Unit("Some", names));

        Assert.True(runs.Count > 1);
        Assert.All(runs, run => Assert.InRange(Filter(run).Length, 1, GivenText.Longest));
        Assert.All(runs, run => Assert.StartsWith("(Category=x)&(", Filter(run), StringComparison.Ordinal));
        Assert.Equal(
            names,
            runs.SelectMany(run => Filter(run)["(Category=x)&(".Length..^1].Split('|')).Select(name => name["FullyQualifiedName=".Length..]));
        Assert.Equal(runs.Count, runs.Select(run => run.Results).Distinct().Count());
    }

    /// <summary>A name no command line holds beside the command's own filter fails its leg, and is named: left out, its test would not run.</summary>
    [Fact]
    public void A_name_no_command_line_holds_is_refused()
    {
        var name = "A.B." + new string('c', GivenText.Longest);
        var refused = Assert.Throws<HarnessException>(() => Give(new VstestShards(), Tests(Unasked, ["--filter", "Category=x"]), Unit("A.B", "A.B.C", name)));

        Assert.Equal(
            (HarnessExit.CommandFailed,
                $"A command line does not hold 'FullyQualifiedName={name}' beside the filter the leg's tests are chosen by, so dotnet test cannot "
                + "be given it. No test was run. Choose them by a shorter filter."),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// VSTest reads a name whatever its case, so classes that differ by case alone are dealt together, and each name is
    /// given once: in two shards, or twice in one, each test would run twice.
    /// </summary>
    [Fact]
    public async Task Vstest_names_that_differ_by_case_alone_run_together_and_once()
    {
        var tests = Tests(Vstest("Test run for a.dll (x)\n    1\n    2\n    3\n", _ => "A.Case.One\nA.case.one\nA.Other.One\n"));
        var listing = (await new VstestShards().ListAsync(tests, TestContext.Current.CancellationToken))!;

        Assert.Equal(["A.Case", "A.case"], listing.Units.Where(unit => unit.Together is not null).Select(unit => unit.Name));
        Assert.Single(listing.Units.Select(unit => unit.Together).OfType<string>().Distinct());
        Assert.Equal("FullyQualifiedName=A.Case.One|FullyQualifiedName=A.Other.One", Filter(Assert.Single(Give(new VstestShards(), tests, [.. listing.Units]))));
    }

    /// <summary>A class is what stands before the last dot outside brackets and quotes: a name may hold arguments, and they may hold dots.</summary>
    [Theory]
    [InlineData("A.B.C", "A.B")]
    [InlineData("A.B+C.D", "A.B+C")]
    [InlineData("A.B.C(1.5,\"x.y)\")", "A.B")]
    [InlineData("A.B(\"p.q\").C(2.5)", "A.B(\"p.q\")")]
    [InlineData("A.B<System.Int32>.C", "A.B<System.Int32>")]
    [InlineData("Alone", "Alone")]
    [InlineData("A.B('(').C", "A.B('(')")]
    [InlineData("A.B('\"',1.5d).C(')')", "A.B('\"',1.5d)")]
    [InlineData("A.B('\\'').C", "A.B('\\'')")]
    [InlineData("A.B(it's).C", "A.B(it's)")]
    [InlineData("A.B(it's 'so').C", "A.B(it's 'so')")]
    public void A_class_is_read_from_a_name_that_holds_arguments(string name, string expected) => Assert.Equal(expected, VstestShards.ClassOf(name));

    /// <summary>
    /// What NUnit 5.0.0 lists of one project (<c>fixtures/shards/nunit</c>), through VSTest and as an application of the platform: both name each test alike, and of each name the class read is the type NUnit says the test is of, but where
    /// the name gives a name of its source's own, or the class runs a test it inherits, which the type said does not tell. A
    /// unit of the platform's is of the class its report names (<c>platform.trx.txt</c>): each fixture as it is given its
    /// arguments. Red where a bracket or a quotation mark given as a character opens what nothing closes.
    /// </summary>
    [Fact]
    public void Each_name_NUnit_lists_is_read_as_the_class_that_runs_it()
    {
        var names = ShardFixtures.Text("nunit", "names.txt").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var platform = ShardFixtures.Text("nunit", "platform.json");
        using var listed = System.Text.Json.JsonDocument.Parse(platform);

        // A theory's cases are listed twice there, once by its values and once by its data points.
        var types = listed.RootElement.GetProperty("tests").EnumerateArray().DistinctBy(test => test.GetProperty("uid").GetString(), StringComparer.Ordinal).ToDictionary(
            test => test.GetProperty("uid").GetString()!,
            test => (test.GetProperty("type").TryGetProperty("namespace", out var space) ? $"{space.GetString()}." : string.Empty) + test.GetProperty("type").GetProperty("typeName").GetString(),
            StringComparer.Ordinal);

        Assert.Equal(56, names.Length);
        Assert.Equal(types.Keys.Order(StringComparer.Ordinal), names.Order(StringComparer.Ordinal));
        Assert.Equal(
            ["Ns.A name of its own of Ns.Named", "Ns.Cases.Empty of Ns.Cases", "Ns.Cases.Renamed of Ns.Cases", .. Enumerable.Repeat("Ns.More.Built of Ns.More.Base", 3), "Ns.More.Built.Renamed of Ns.More.Base", .. Enumerable.Repeat("Ns.More.BuiltGiven of Ns.More.Base", 4)],
            names.Select(name => (Read: DotnetClasses.Declared(VstestShards.ClassOf(name)), Type: types[name])).Where(name => name.Read != name.Type).Select(name => $"{name.Read} of {name.Type}").Order(StringComparer.Ordinal));

        var units = TestApplications.UnitsOf(TestApplications.ReadPlatform(platform, "Listing.dll").Listed!, TestApplications.ById, TestApplications.ById);
        Assert.Equal(["Ns.More.Built.A case", "Ns.More.Built.Cased(3)", "Ns.More.Built.Kept", "Ns.More.Built.One", "Ns.More.Built.Renamed.kept"], Assert.Single(units, unit => unit.Name == "Ns.More.Built").Tests.Select(test => test.Given).Order(StringComparer.Ordinal));
        Assert.Equal(["Ns.Cases.Empty.Of", "Ns.Cases.Of(1,\"a.b(c)\")", "Ns.Cases.Renamed.case"], Assert.Single(units, unit => unit.Name == "Ns.Cases").Tests.Select(test => test.Given).Order(StringComparer.Ordinal));

        // Every class and method the platform's own report names a test by, as the TRX of a run of them all says it.
        Assert.Equal(
            ShardFixtures.Text("nunit", "platform.trx.txt").Split('\n', StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal),
            units.SelectMany(unit => unit.Tests).Select(test => test.Name).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A quotation mark after a <c>\</c>, as NUnit writes one of a fixture's text, reaches VSTest: each <c>\</c> before it,
    /// two as a filter's value holds it, is written so that what writes VSTest's command line leaves them and the mark. Red
    /// where they are written as the filter alone reads them.
    /// </summary>
    [Theory]
    [InlineData("N.A(\"\\\"q\\\"\").One", @"N.A\(%22\\\%22q\\\%22%22\).One")]
    [InlineData("N.A(\"\\\\\").One", @"N.A\(%22\\\\\\\%22\).One")]
    [InlineData("N.A(\"\\ b\").One", @"N.A\(%22\\ b%22\).One")]
    public void A_quotation_mark_after_a_backslash_reaches_vstest(string name, string expected)
        => Assert.Equal($"FullyQualifiedName={expected}", Filter(Assert.Single(Give(new VstestShards(), Shards.Tests(_temp.Path, "dotnet", _ => ["test", "x.sln", "--no-build"], Unasked), Unit("N.A", name)))));

    /// <summary>
    /// A filter whose last name ends in a <c>\</c>, as a name an NUnit case is given may, stands in brackets, for no argument
    /// of VSTest's command line may end in one; beside a filter of the command's it does already. Red where it ends the filter.
    /// </summary>
    [Theory]
    [InlineData(null, @"(FullyQualifiedName=N.A.a|FullyQualifiedName=N.A.b\\)")]
    [InlineData("X", @"(X)&(FullyQualifiedName=N.A.a|FullyQualifiedName=N.A.b\\)")]
    public void A_filter_that_ends_in_a_backslash_stands_in_brackets(string? own, string expected)
        => Assert.Equal(
            expected,
            Filter(Assert.Single(Give(
                new VstestShards(),
                Shards.Tests(_temp.Path, "dotnet", _ => ["test", "x.sln", "--no-build", .. own is null ? Array.Empty<string>() : ["--filter", own]], Unasked),
                Unit("N.A", "N.A.a", "N.A.b\\")))));

    /// <summary>What would have shards build, or write over each other's results, is refused by name before anything is built.</summary>
    [Theory]
    [InlineData("x.sln", "its dotnet test builds before it tests, and each shard would build beside the others: give it --no-build, as every invocation that tests the leg's build is")]
    [InlineData("--no-build|--results-directory|/elsewhere", "its args write a report to '/elsewhere', where each shard would write over the others': name it under '{resultsDir}', which is each shard's own")]
    [InlineData("--no-build|-l:trx|--results-directory=/elsewhere", "its args write a report to '/elsewhere', where each shard would write over the others': name it under '{resultsDir}', which is each shard's own")]
    [InlineData("--no-build|--logger|trx;LogFileName=/elsewhere/r.trx", "its args write a report to '/elsewhere/r.trx', where each shard would write over the others': name it under '{resultsDir}', which is each shard's own")]
    [InlineData("--no-build|-l:trx;LogFilePrefix=../p", "its args write a report to '../p', where each shard would write over the others': name it under '{resultsDir}', which is each shard's own")]
    [InlineData("--no-build|bin/T.dll", "its dotnet test is given the assembly 'bin/T.dll', whose tests the harness knows no way to split: give it the project the leg builds")]
    public void What_would_break_vstests_shards_is_refused(string args, string problem)
        => Assert.Equal(problem, new VstestShards().Problem(Shards.Tests(_temp.Path, "dotnet", _ => ["test", .. args.Split('|')], Unasked)));

    /// <summary>A TRX logger of the command's own is the report, and no other is asked for; its results directory too.</summary>
    [Theory]
    [InlineData("--logger", "trx")]
    [InlineData("-l:trx;LogFilePrefix=p", null)]
    [InlineData("--logger=TRX", null)]
    public void A_trx_logger_of_the_commands_is_kept(string option, string? value)
    {
        var tests = Shards.Tests(
            _temp.Path,
            "dotnet",
            results => [.. new[] { "test", "S2.slnx", "--no-build", option, value, "--results-directory", results }.OfType<string>()],
            Unasked);
        var run = Assert.Single(Give(new VstestShards(), tests, Unit("A", "A.B")));

        Assert.Null(new VstestShards().Problem(tests));
        Assert.Equal(["--results-directory", run.Results, "--filter", "FullyQualifiedName=A.B"], run.Command.Arguments.TakeLast(4));
        Assert.Single(run.Command.Arguments, argument => argument.Contains("trx", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// A TRX of one name is written over by each assembly after the first - measured, with a warning nothing reads - so a
    /// shard's tests could not be read back where there are several; with one assembly it is that shard's report.
    /// </summary>
    [Fact]
    public async Task A_trx_of_one_name_is_refused_over_several_assemblies()
    {
        string[] args = ["--logger", "trx;LogFileName=r.trx"];
        var two = Tests(Vstest("Test run for a.dll (x)\nTest run for b.dll (x)\n    1\n", _ => "A.B.C\n"), args);
        var one = Tests(Vstest("Test run for a.dll (x)\n    1\n", _ => "A.B.C\n"), args);
        var refused = await Assert.ThrowsAsync<HarnessException>(() => new VstestShards().ListAsync(two, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.CommandFailed, refused.ExitCode);
        Assert.Equal(
            "The leg's tests are in 2 assemblies, and its args have each write its TRX to 'r.trx', as the LogFileName of '--logger' "
            + "names it, over the one before it, so nothing would say which tests a shard ran. No test was run. Leave the file's name "
            + "out, and each writes one of its own.",
            refused.Message);
        Assert.Single((await new VstestShards().ListAsync(one, TestContext.Current.CancellationToken))!.Units);
    }

    /// <summary>
    /// A TRX's one name is seen wherever it is asked: a response file the args name, as dotnet reads one - on VSTest, before
    /// <c>--</c> - or as each application does - on the platform, after it. Over several assemblies it is refused, naming the
    /// option and the file it is in.
    /// </summary>
    /// <param name="platform">Whether the tests run on Microsoft.Testing.Platform.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_trx_named_once_by_a_response_file_is_refused_over_several_assemblies(bool platform)
    {
        File.WriteAllText(
            Path.Combine(_temp.Path, "a.rsp"),
            platform ? "--report-xunit-trx\n--report-xunit-trx-filename\nr.trx\n" : "# its logger\n--logger\ntrx;LogFileName=r.trx\n");

        var refused = await Assert.ThrowsAsync<HarnessException>(() => platform
            ? new TestingPlatformShards().ListAsync(
                PlatformTests(Platform(ShardFixtures.Text("testing-platform", "list-tests-sdk-10.txt")), ["--no-build", "--", "@a.rsp"]),
                TestContext.Current.CancellationToken)
            : new VstestShards().ListAsync(
                Tests(Vstest("Test run for a.dll (x)\nTest run for b.dll (x)\n    1\n", _ => "A.B.C\n"), ["@a.rsp"]),
                TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.CommandFailed,
                "The leg's tests are in 2 assemblies, and its args have each write its TRX to 'r.trx', as "
                    + (platform ? "'--report-xunit-trx-filename' in 'a.rsp'" : "the LogFileName of '--logger'")
                    + " names it, over the one before it, so nothing would say which tests a shard ran. No test was run. Leave the "
                    + "file's name out, and each writes one of its own."),
            (refused.ExitCode, refused.Message));
    }

    // ---- Microsoft.Testing.Platform.

    /// <summary>
    /// The platform's tests are listed by each test application itself, which alone says a test's class: <c>dotnet test</c>
    /// says which applications it would run, and each is given the command's own choice of tests and none of what
    /// <c>dotnet test</c> keeps for itself.
    /// </summary>
    [Theory]
    [InlineData("10")]
    [InlineData("11")]
    public async Task The_platforms_classes_are_listed_by_each_application(string sdk)
    {
        var answers = Platform(ShardFixtures.Text("testing-platform", $"list-tests-sdk-{sdk}.txt"));
        var tests = PlatformTests(
            answers,
            [
                "--no-build", "--configuration", "Release", "-p:ArtifactsPath=x", "-v", "q", "--results-directory", "RESULTS",
                "--artifacts-path", "--odd",
                "--filter-trait", "a=b", "c=d", "--config-file=my.json", "--max-parallel-test-modules", "2", "--", "--filter-not-class", "X",
            ]);
        var listing = (await new TestingPlatformShards().ListAsync(tests, TestContext.Current.CancellationToken))!;

        Assert.Equal(20, listing.Units.Sum(unit => unit.Tests.Count));
        Assert.Equal(4, listing.Units.Single(unit => unit.Name == "Alpha.Rows").Tests.Count);
        Assert.Equal(
            ["Alpha.Plain.Four", "Alpha.Plain.One", "Alpha.Plain.Two"],
            listing.Units.Single(unit => unit.Name == "Alpha.Plain").Tests.Select(test => test.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["--filter-uid", "--filter-uid", "--report-xunit-trx"], listing.About);
        Assert.Equal(["--config-file=my.json", "--max-parallel-test-modules", "2", "--list-tests", "--", "--filter-not-class", "X"], answers.Asked[0].Arguments.TakeLast(7));

        string[] given = ["--filter-trait", "a=b", "c=d", "--config-file=my.json", "--filter-not-class", "X"];

        // Given by its ids, each is listed again: an id that is another each time is given to no process that has it.
        Assert.Equal(
            [
                [.. given, "--list-tests", "json"], ["--help"], [.. given, "--list-tests", "json"], ["--help"],
                [.. given, "--list-tests", "json"], [.. given, "--list-tests", "json"],
            ],
            answers.Asked.Skip(1).Select(command => command.Arguments.Skip(1)));
        Assert.All(answers.Asked.Skip(1), command => Assert.Equal("dotnet", command.Program));
    }

    /// <summary>
    /// A response file before <c>--</c> is read as dotnet reads one, its lines in its place: each application is listed with
    /// what of them dotnet does not keep for itself, before what follows the command's <c>--</c>.
    /// </summary>
    [Fact]
    public async Task A_response_file_before_the_end_of_dotnets_own_gives_the_applications_what_dotnet_hands_on()
    {
        File.WriteAllText(Path.Combine(_temp.Path, "a.rsp"), "# dotnet's own and theirs\n-v\nq\n--filter-trait\na=b\n");

        var answers = Platform(ShardFixtures.Text("testing-platform", "list-tests-sdk-10.txt"), only: "T");
        var tests = PlatformTests(answers, ["--no-build", "@a.rsp", "--", "--filter-not-class", "X"]);

        await new TestingPlatformShards().ListAsync(tests, TestContext.Current.CancellationToken);

        Assert.Equal(["--filter-trait", "a=b", "--filter-not-class", "X", "--list-tests", "json"], answers.Asked[1].Arguments.Skip(1));
    }

    /// <summary>
    /// No listing is given the options that have a run write its report, whose extension refuses to be asked beside one, nor
    /// the values of those: on <c>dotnet test</c>'s side of its <c>--</c>, and on the applications'. The shards are.
    /// </summary>
    [Fact]
    public async Task A_listing_asks_for_no_report()
    {
        var answers = Platform(ShardFixtures.Text("testing-platform", "list-tests-sdk-10.txt"), only: "T");
        var tests = PlatformTests(
            answers,
            ["--no-build", "--report-xunit-trx", "--report-xunit-trx-filename", "r.trx", "--filter-trait", "a=b", "--", "--report-junit", "--filter-not-class", "X"]);
        var listing = (await new TestingPlatformShards().ListAsync(tests, TestContext.Current.CancellationToken))!;
        var run = Assert.Single(new TestingPlatformShards().Give(tests, listing, [listing.Units[0]], Shards.Next(tests)));

        Assert.Equal(["test", "--no-build", "--filter-trait", "a=b", "--list-tests", "--", "--filter-not-class", "X"], answers.Asked[0].Arguments);
        Assert.Equal(["--filter-trait", "a=b", "--filter-not-class", "X", "--list-tests", "json"], answers.Asked[1].Arguments.Skip(1));
        Assert.Equal(["--filter-uid", "--filter-uid"], listing.About);
        Assert.Equal(
            ["--report-xunit-trx", "--report-xunit-trx-filename", "r.trx", "--report-junit"],
            run.Command.Arguments.Where(argument => argument.StartsWith("--report", StringComparison.Ordinal) || argument == "r.trx"));
    }

    /// <summary>
    /// The options that have a run write its report are known in every spelling the platform reads one by - one dash or
    /// two, in any case: no listing is given them, and a report the args ask already is the one each shard writes.
    /// </summary>
    [Fact]
    public async Task A_listing_asks_for_no_report_in_any_spelling()
    {
        var answers = Platform(ShardFixtures.Text("testing-platform", "list-tests-sdk-10.txt"), only: "T");
        var tests = PlatformTests(answers, ["--no-build", "--", "-Report-Xunit-Trx", "--REPORT-JUNIT", "--filter-not-class", "X"]);
        var listing = (await new TestingPlatformShards().ListAsync(tests, TestContext.Current.CancellationToken))!;

        Assert.Equal(["--filter-not-class", "X", "--list-tests", "json"], answers.Asked[1].Arguments.Skip(1));
        Assert.Equal(["--filter-uid", "--filter-uid"], listing.About);
    }

    /// <summary>
    /// A listing asks for no report a response file holds either, read as what reads it reads it: dotnet test's own before
    /// --, by its lines, and each application's after it, by its words - that file given as the words it holds but those,
    /// and one that holds none as it is named; and a response file after a report's option is never taken for its value.
    /// </summary>
    [Fact]
    public async Task A_listing_asks_for_no_report_a_response_file_holds()
    {
        File.WriteAllText(Path.Combine(_temp.Path, "own.rsp"), "--no-build\n--\n-Report-Trx\n--filter-not-class\nY\n");
        File.WriteAllText(Path.Combine(_temp.Path, "app.rsp"), "--report-xunit-trx --filter-not-class X\n");
        File.WriteAllText(Path.Combine(_temp.Path, "plain.rsp"), "--filter-not-namespace Z\n");

        var answers = Platform(ShardFixtures.Text("testing-platform", "list-tests-sdk-10.txt"), only: "T");
        var tests = PlatformTests(answers, ["@own.rsp", "@app.rsp", "--report-trx", "@plain.rsp"]);
        var listing = (await new TestingPlatformShards().ListAsync(tests, TestContext.Current.CancellationToken))!;

        // dotnet test's listing: each file read as it reads it; the application's, of what dotnet test hands it on.
        Assert.Equal(
            ["test", "--no-build", "--list-tests", "--", "--filter-not-class", "Y", "--filter-not-class", "X", "@plain.rsp"],
            answers.Asked[0].Arguments.SkipWhile(argument => argument != "test"));
        Assert.Equal(
            ["--filter-not-class", "Y", "--filter-not-class", "X", "@plain.rsp", "--list-tests", "json"],
            answers.Asked[1].Arguments.Skip(1));
        Assert.Equal(["--filter-uid", "--filter-uid"], listing.About);
    }

    /// <summary>
    /// A response file that stands as it is named - the applications' start not known, so nothing of theirs is read - is
    /// never taken for the value of a report's option before it: a listing leaves the option out and keeps the file, which
    /// each application reads as its words, in dotnet test's listing and in each application's.
    /// </summary>
    [Fact]
    public async Task A_listing_never_takes_a_response_file_for_a_reports_value()
    {
        File.WriteAllText(Path.Combine(_temp.Path, "plain.rsp"), "--filter-not-namespace Z\n");

        var answers = Platform(ShardFixtures.Text("testing-platform", "list-tests-sdk-10.txt"), only: "T");
        var tests = PlatformTests(answers, ["--no-build", "--", "--report-trx", "@plain.rsp"]) with { ApplicationsStart = null };

        _ = await new TestingPlatformShards().ListAsync(tests, TestContext.Current.CancellationToken);

        Assert.Equal(["test", "--no-build", "--list-tests", "--", "@plain.rsp"], answers.Asked[0].Arguments.SkipWhile(argument => argument != "test"));
        Assert.Equal(["@plain.rsp", "--list-tests", "json"], answers.Asked[1].Arguments.Skip(1));
    }

    /// <summary>
    /// Each application a listing asks by itself is started where dotnet test starts it (SplitTests.ApplicationsStart) - its
    /// project's RunWorkingDirectory - and a response file it is handed is read from there, never from where dotnet test
    /// starts, which holds another of that name.
    /// </summary>
    [Fact]
    public async Task An_application_a_listing_asks_starts_and_reads_where_dotnet_test_starts_it()
    {
        var run = Path.Combine(_temp.Path, "run");

        Directory.CreateDirectory(run);
        File.WriteAllText(Path.Combine(_temp.Path, "plain.rsp"), "--report-trx --filter-not-namespace Y\n");
        File.WriteAllText(Path.Combine(run, "plain.rsp"), "--report-trx --filter-not-namespace Z\n");

        var answers = Platform(ShardFixtures.Text("testing-platform", "list-tests-sdk-10.txt"), only: "T");
        var tests = PlatformTests(answers, ["--no-build", "--", "@plain.rsp"]) with { ApplicationsStart = run };

        _ = await new TestingPlatformShards().ListAsync(tests, TestContext.Current.CancellationToken);

        Assert.Equal(tests.Command.WorkingDirectory, answers.Asked[0].WorkingDirectory);
        Assert.Equal(run, answers.Asked[1].WorkingDirectory);
        Assert.Equal(["--filter-not-namespace", "Z", "--list-tests", "json"], answers.Asked[1].Arguments.Skip(1));
    }

    /// <summary>
    /// Where the projects' applications start in directories of their own (SplitTests.ApplicationStarts), a listing starts
    /// each where its own project says, never all in one.
    /// </summary>
    [Fact]
    public async Task Each_application_a_listing_asks_starts_where_its_own_project_says()
    {
        var (t, u) = (Path.Combine(_temp.Path, "t"), Path.Combine(_temp.Path, "u"));
        var answers = Platform(ShardFixtures.Text("testing-platform", "list-tests-sdk-10.txt"));
        var tests = PlatformTests(answers, ["--no-build"]) with
        {
            ApplicationsStart = null,
            ApplicationStarts = new Dictionary<string, string>
            {
                [@"C:\work\build\leg\bin\T\release\T.dll"] = t,
                [@"C:\work\build\leg\bin\U\release\U.dll"] = u,
            },
        };

        _ = await new TestingPlatformShards().ListAsync(tests, TestContext.Current.CancellationToken);

        Assert.Equal([t, u], answers.Asked.Where(asked => asked.Arguments.Contains("json")).Select(asked => asked.WorkingDirectory).Distinct());
    }

    /// <summary>
    /// What a listing is given of a run's arguments is made in work linear in the arguments and their words, never their
    /// product: each argument's words are found by an index made in one pass, never by asking every word of each - each
    /// read of a word a step, however it is read, so such a search is counted as the work it is.
    /// </summary>
    [Fact]
    public void A_listings_arguments_are_made_in_work_linear_in_their_words()
    {
        var files = new HarnessFactory().FileSystem;

        LinearWork.Holds(
            count => () => TestApplications.Listing(
                [.. Enumerable.Range(0, count).SelectMany(at => new[] { "--filter", $"x{at}", "--report-trx" })],
                files,
                null,
                null,
                own: false),
            50,
            "the steps of a listing's arguments");
    }

    /// <summary>
    /// Each response file the arguments name is read once, however many name it - as dotnet reads its own, and as an
    /// application reads its - so what reading files that each name two that name the same costs is linear in how deep
    /// they go: each file read and each word placed a step, never a file again for each name that reaches it.
    /// </summary>
    /// <param name="own">Whether they are dotnet test's own, or an application's.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Each_response_file_is_read_once_however_many_name_it(bool own)
    {
        var files = new HarnessFactory().FileSystem;

        LinearWork.Holds(
            depth =>
            {
                var at = Directory.CreateDirectory(Path.Combine(_temp.Path, $"{own}-{depth}")).FullName;

                File.WriteAllText(Path.Combine(at, "d.rsp"), "@l1a.rsp\n@l1b.rsp\n");

                for (var layer = 1; layer <= depth; layer++)
                {
                    foreach (var side in "ab")
                    {
                        File.WriteAllText(Path.Combine(at, $"l{layer}{side}.rsp"), layer < depth ? $"@l{layer + 1}a.rsp\n@l{layer + 1}b.rsp\n" : "--no-progress\n");
                    }
                }

                return () => Assert.Equal(
                    [("--no-progress", 0), ("--no-progress", 0)],
                    DotnetTest.Words(["@d.rsp"], files, own ? at : null, at, own).Each);
            },
            4,
            "the steps of reading files that each name two that name the same");
    }

    /// <summary>
    /// A response file named again gives what it holds where it is named last, once - by dotnet's reading and by an
    /// application's, each word with the file it is in and the argument it stands under: the last of each option, which is
    /// what each keeps of one given twice, stands where they read it. The earlier name of it does not hold what it gives,
    /// and a listing leaves out such a name that gives no word there, so a report option its words hold is left out of
    /// them where they stand.
    /// </summary>
    [Fact]
    public void A_response_file_named_again_gives_its_words_where_it_is_named_last()
    {
        var files = new HarnessFactory().FileSystem;

        File.WriteAllText(Path.Combine(_temp.Path, "a.rsp"), "@b.rsp\n@c.rsp\n@b.rsp\n");
        File.WriteAllText(Path.Combine(_temp.Path, "b.rsp"), "--report-trx\n--filter-class\nB\n");
        File.WriteAllText(Path.Combine(_temp.Path, "c.rsp"), "--filter-class\nC\n");

        var (each, whole) = DotnetTest.Words(["@b.rsp", "@c.rsp", "@b.rsp"], files, _temp.Path, null, own: true);

        Assert.Equal(
            [
                new AskedArgument("test", null, Own: true),
                new AskedArgument("--filter-class", "c.rsp", Own: true),
                new AskedArgument("C", "c.rsp", Own: true),
                new AskedArgument("--report-trx", "b.rsp", Own: true),
                new AskedArgument("--filter-class", "b.rsp", Own: true),
                new AskedArgument("B", "b.rsp", Own: true),
            ],
            DotnetTest.Given(["test", "@a.rsp"], files, _temp.Path, null));
        Assert.Equal(
            [
                new AskedArgument("--filter-class", "c.rsp", Own: false),
                new AskedArgument("C", "c.rsp", Own: false),
                new AskedArgument("--report-trx", "b.rsp", Own: false),
                new AskedArgument("--filter-class", "b.rsp", Own: false),
                new AskedArgument("B", "b.rsp", Own: false),
            ],
            DotnetTest.ApplicationGiven(["@a.rsp"], files, _temp.Path));
        Assert.Equal([("--filter-class", 1), ("C", 1), ("--report-trx", 2), ("--filter-class", 2), ("B", 2)], each);
        Assert.Equal([false, true, true], whole);
        Assert.Equal(
            ["@c.rsp", "--filter-class", "B"],
            TestApplications.Listing(["@b.rsp", "@c.rsp", "@b.rsp"], files, _temp.Path, null, own: true));
    }

    /// <summary>
    /// A response file two arguments reach - one that the first one's file names in turn and the second's too - stands
    /// under the second alone, so the first does not hold what it gives: a listing gives the first as the words that stand
    /// under it but a report's, never as it is named, which would give the shared file's words again - here a report option,
    /// which the platform's TRX extension refuses beside a listing - and the second, whose one word is a report's, not at
    /// all. Alike by dotnet's reading and by an application's.
    /// </summary>
    /// <param name="own">Whether they are dotnet test's own, or an application's.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_argument_whose_file_reaches_one_a_later_argument_reaches_is_given_a_listing_as_its_words(bool own)
    {
        var files = new HarnessFactory().FileSystem;

        File.WriteAllText(Path.Combine(_temp.Path, "a.rsp"), "--filter-class\nA\n@c.rsp\n");
        File.WriteAllText(Path.Combine(_temp.Path, "b.rsp"), "@c.rsp\n");
        File.WriteAllText(Path.Combine(_temp.Path, "c.rsp"), "--report-trx\n");

        var (each, whole) = DotnetTest.Words(["@a.rsp", "@b.rsp"], files, own ? _temp.Path : null, _temp.Path, own);

        Assert.Equal([("--filter-class", 0), ("A", 0), ("--report-trx", 1)], each);
        Assert.Equal([false, true], whole);
        Assert.Equal(["--filter-class", "A"], TestApplications.Listing(["@a.rsp", "@b.rsp"], files, own ? _temp.Path : null, _temp.Path, own));
    }

    /// <summary>
    /// A response file that gives no word - it holds none but a comment and a file that holds none - is left out of a
    /// listing, never given as it is named: by dotnet's reading and by an application's.
    /// </summary>
    /// <param name="own">Whether they are dotnet test's own, or an application's.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_response_file_that_gives_no_word_is_left_out_of_a_listing(bool own)
    {
        var files = new HarnessFactory().FileSystem;

        File.WriteAllText(Path.Combine(_temp.Path, "e.rsp"), "# nothing to give\n@f.rsp\n");
        File.WriteAllText(Path.Combine(_temp.Path, "f.rsp"), "\n");

        Assert.Equal(["--filter-class", "A"], TestApplications.Listing(["--filter-class", "A", "@e.rsp"], files, own ? _temp.Path : null, _temp.Path, own));
    }

    /// <summary>
    /// Neither dotnet test's listing nor an application's is handed a report option through a response file two of the
    /// arguments reach: the first, whose file names that one in turn, is given as the words that stand under it but a
    /// report's, as dotnet reads its own before its --, and as each application reads its own after it.
    /// </summary>
    /// <param name="given">What the args give after --no-build.</param>
    /// <param name="listed">What dotnet test's listing is given.</param>
    [Theory]
    [InlineData(new[] { "@a.rsp", "@b.rsp" }, new[] { "test", "--no-build", "--filter-class", "A", "--list-tests" })]
    [InlineData(new[] { "--", "@a.rsp", "@b.rsp" }, new[] { "test", "--no-build", "--list-tests", "--", "--filter-class", "A" })]
    public async Task A_listing_is_handed_no_report_through_a_file_two_arguments_reach(string[] given, string[] listed)
    {
        File.WriteAllText(Path.Combine(_temp.Path, "a.rsp"), "--filter-class\nA\n@c.rsp\n");
        File.WriteAllText(Path.Combine(_temp.Path, "b.rsp"), "@c.rsp\n");
        File.WriteAllText(Path.Combine(_temp.Path, "c.rsp"), "--report-trx\n");

        var answers = Platform(ShardFixtures.Text("testing-platform", "list-tests-sdk-10.txt"), only: "T");

        _ = await new TestingPlatformShards().ListAsync(PlatformTests(answers, ["--no-build", .. given]), TestContext.Current.CancellationToken);

        Assert.Equal(listed, answers.Asked[0].Arguments);
        Assert.Equal(["--filter-class", "A", "--list-tests", "json"], answers.Asked[1].Arguments.Skip(1));
    }

    /// <summary>
    /// A report's one name over several applications is refused whatever spelling of its option the platform reads, and
    /// wherever each application reads it: a word of a line of a response file after the command's --.
    /// </summary>
    /// <param name="given">What the args give after --.</param>
    /// <param name="held">What a.rsp holds.</param>
    /// <param name="said">How the option is named.</param>
    [Theory]
    [InlineData(new[] { "-Report-Xunit-Trx", "-Report-Xunit-Trx-Filename", "r.trx" }, "", "'-Report-Xunit-Trx-Filename'")]
    [InlineData(new[] { "@a.rsp" }, "--report-xunit-trx --report-xunit-trx-filename r.trx\n", "'--report-xunit-trx-filename' in 'a.rsp'")]
    public async Task A_report_of_one_name_is_refused_over_several_applications_however_the_platform_reads_it(string[] given, string held, string said)
    {
        File.WriteAllText(Path.Combine(_temp.Path, "a.rsp"), held);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => new TestingPlatformShards().ListAsync(
            PlatformTests(Platform(ShardFixtures.Text("testing-platform", "list-tests-sdk-10.txt")), ["--no-build", "--", .. given]),
            TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.CommandFailed,
                $"The leg's tests are in 2 assemblies, and its args have each write its TRX to 'r.trx', as {said} names it, over the one "
                    + "before it, so nothing would say which tests a shard ran. No test was run. Leave the file's name out, and each writes "
                    + "one of its own."),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// What the harness adds to dotnet test's own arguments - a listing's --list-tests, a shard's results directory - lands
    /// last of them as dotnet reads them: before a response file whose lines end them at a --, after which no -- is added
    /// to a shard's; what follows it in the file is each application's.
    /// </summary>
    [Fact]
    public async Task What_the_harness_adds_to_dotnets_own_lands_before_a_response_file_that_ends_them()
    {
        File.WriteAllText(Path.Combine(_temp.Path, "a.rsp"), "--\n--filter-not-class\nX\n");

        var answers = Platform(ShardFixtures.Text("testing-platform", "list-tests-sdk-10.txt"), only: "T");
        var tests = PlatformTests(answers, ["--no-build", "@a.rsp"]);
        var listing = (await new TestingPlatformShards().ListAsync(tests, TestContext.Current.CancellationToken))!;
        var run = Assert.Single(new TestingPlatformShards().Give(tests, listing, [listing.Units[0]], Shards.Next(tests)));
        var arguments = run.Command.Arguments.ToList();

        Assert.Equal(["test", "--no-build", "--list-tests", "@a.rsp"], answers.Asked[0].Arguments);
        Assert.Equal(["--filter-not-class", "X", "--list-tests", "json"], answers.Asked[1].Arguments.Skip(1));
        Assert.Equal(["test", "--no-build", DotnetOptions.ResultsDirectory, run.Results, "@a.rsp"], arguments.Take(5));
        Assert.DoesNotContain(DotnetOptions.Ends, arguments);
    }

    /// <summary>VSTest's shards are given their filter, their logger and their results directory last of dotnet's own arguments, before a response file whose lines end them.</summary>
    [Fact]
    public void Vstest_is_given_its_own_before_a_response_file_that_ends_them()
    {
        File.WriteAllText(Path.Combine(_temp.Path, "a.rsp"), "--\nxUnit.MaxParallelThreads=2\n");

        var run = Assert.Single(Give(new VstestShards(), Tests(Unasked, ["@a.rsp"]), Unit("A.B", "A.B.C")));

        Assert.Equal(
            ["test", "S2.slnx", "--no-build", "--filter", "FullyQualifiedName=A.B.C", "--logger", "trx", "--results-directory", run.Results, "@a.rsp"],
            run.Command.Arguments);
    }

    /// <summary>
    /// The applications are given their tests by class, else by method, where each of them takes that, and else by id: never
    /// by an option the command gives, beside which it would have them run more, nor beside a filter that goes with neither.
    /// By a name, nothing depends on a theory's data, so nothing is listed again. A class run in part is given by its tests'
    /// methods where classes are the way, and by what all are given by otherwise; where no method can be given, none is a part.
    /// </summary>
    [Theory]
    [InlineData("--filter-class --filter-method", "--filter-not-class X", "--filter-class", "Alpha.Rows", "--filter-method")]
    [InlineData("--filter-class", "", "--filter-class", "Alpha.Rows", null)]
    [InlineData("--filter-class --filter-method", "--filter-method Alpha.*", "--filter-class", "Alpha.Rows", null)]
    [InlineData("--filter-class --filter-method", "--filter-class Alpha.*", "--filter-method", "Alpha.Rows.Each", "--filter-method")]
    [InlineData("--filter-class --filter-method", "--filter-class=A --filter-method B", "--filter-uid", null, "--filter-uid")]
    [InlineData("--filter-class --filter-method", "--filter-query /*", "--filter-uid", null, "--filter-uid")]
    [InlineData("--filter-class --filter-method", "--filter Category=x", "--filter-uid", null, "--filter-uid")]
    [InlineData("--filter-class --filter-method", "-- -Filter-Query /*", "--filter-uid", null, "--filter-uid")]
    [InlineData("--filter-class --filter-method", "-- -FILTER-CLASS Alpha.*", "--filter-method", "Alpha.Rows.Each", "--filter-method")]
    [InlineData("--filter-method", "", "--filter-method", "Alpha.Rows.Each", "--filter-method")]
    [InlineData("", "", "--filter-uid", null, "--filter-uid")]
    public async Task Applications_are_given_classes_or_methods_where_they_take_them(string offered, string args, string by, string? given, string? alone)
    {
        var help = string.Concat(offered.Split(' ').Append("--report-xunit-trx").Select(option => $"    {option}\n        what it does\n"));
        var answers = Platform(ShardFixtures.Text("testing-platform", "list-tests-sdk-10.txt"), help: help);
        var listing = (await new TestingPlatformShards().ListAsync(
            PlatformTests(answers, ["--no-build", .. args.Split(' ', StringSplitOptions.RemoveEmptyEntries)]),
            TestContext.Current.CancellationToken))!;
        var rows = listing.Units.Single(unit => unit.Name == "Alpha.Rows").Tests;

        Assert.Equal([by, alone ?? by, "--report-xunit-trx"], listing.About);
        Assert.Equal(alone is null ? [null] : alone == "--filter-method" ? ["Alpha.Rows.Each"] : rows.Select(test => (string?)test.Given), rows.Select(test => test.Alone).Distinct());

        if (alone is not null)
        {
            // A part among whole units: all go by what gives one test, for two of its options would choose only what both do.
            var tests = PlatformTests(answers, ["--no-build"]);
            var part = listing.Units.Single(unit => unit.Name == "Alpha.Rows").Of(new HashSet<string>(["Alpha.Rows.Each"]));
            var run = Assert.Single(new TestingPlatformShards().Give(tests, listing, [part, .. listing.Units.Where(unit => unit.Name != part.Name)], Shards.Next(tests)));

            Assert.Equal(alone, File.ReadLines(run.Given).First());
            Assert.Equal(alone == "--filter-method", File.ReadLines(run.Given).Contains("Alpha.Rows.Each"));
            Assert.DoesNotContain("Alpha.Rows", File.ReadLines(run.Given));
            Assert.Contains("--report-xunit-trx", run.Command.Arguments);
        }

        Assert.Equal(given is null ? 4 : 1, rows.Select(test => test.Given).Distinct().Count());
        Assert.Contains(given ?? rows[0].Given, rows.Select(test => test.Given));
        Assert.Equal(given is null ? 4 : 2, answers.Asked.Count(command => command.Arguments.Contains("json")));
        Assert.Equal(
            "a theory whose data is made anew each time - of a new GUID, the time, a random value - may have had other rows when it ran",
            listing.MayBeGone);
    }

    /// <summary>An option only one application takes, and a name that another would read as more than itself, is given to none.</summary>
    [Fact]
    public async Task Applications_are_given_ids_where_a_name_would_not_do_for_each()
    {
        const string Takes = "    --filter-class\n    --filter-method\n    --report-xunit-trx\n";
        var one = await new TestingPlatformShards().ListAsync(
            PlatformTests(
                Platform(
                    ShardFixtures.Text("testing-platform", "list-tests-sdk-10.txt"),
                    command => command.Arguments[0].EndsWith("T.dll", StringComparison.Ordinal) ? Takes : "    --report-xunit-trx\n"),
                ["--no-build"]),
            TestContext.Current.CancellationToken);
        var odd = await new TestingPlatformShards().ListAsync(
            PlatformTests(Platform(Discovered(1), json: $$"""{"tests":[{{Test("1", "A*", "M")}}]}""", help: Takes), ["--no-build"]),
            TestContext.Current.CancellationToken);

        Assert.Equal(("--filter-uid", "--filter-uid"), (one!.About[0], odd!.About[0]));
    }

    /// <summary>
    /// A theory whose data is made anew in each process has other ids in each, which no shard would run: given by id, it is
    /// refused by its class and method. Given by name, it is listed, and so is each test whose id stays the same.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_test_whose_id_changes_is_refused_where_ids_are_given(bool byClass)
    {
        var listings = 0;
        var answers = new Answers((command, _) => new ShardAnswer(
            0,
            command.Arguments[0] == "test" ? Discovered(2)
                : command.Arguments.Contains("--help") ? (byClass ? "    --filter-class\n" : "") + "    --report-xunit-trx\n"
                : $$"""{"tests":[{{Test("same", "A", "Same")}},{{Test($"{++listings}", "A", "Random")}}]}""",
            string.Empty));
        var listing = () => new TestingPlatformShards().ListAsync(PlatformTests(answers, ["--no-build"]), TestContext.Current.CancellationToken);

        if (byClass)
        {
            Assert.Equal(["N.A.Same", "N.A.Random"], Assert.Single((await listing())!.Units).Tests.Select(test => test.Name));
            Assert.Equal(1, listings);
            return;
        }

        var refused = await Assert.ThrowsAsync<HarnessException>(listing);

        Assert.Equal(
            (HarnessExit.CommandFailed,
                $"'{Work}\\T\\release\\T.dll' takes its tests by their ids, and gives some of them others each time it is started, so a shard "
                + "would run none of them: N.A.Random. Their data is made anew each time - of a new GUID, the time, a random value: give them "
                + "data that stays the same. No test was run."),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// Given by id, a test whose id the platform would read as something else however it is given - an option, another file of
    /// arguments, nothing, one without the blanks or the quotation marks at its ends - is refused as its tests are listed,
    /// by its id quoted; any other is given (<see cref="A_test_is_given_by_an_id_the_platform_reads_as_itself"/>).
    /// </summary>
    [Theory]
    [InlineData("-x", "\"-x\"")]
    [InlineData("@x", "\"@x\"")]
    [InlineData(" a", "\" a\"")]
    [InlineData("a\\t", "\"a\\t\"")]
    [InlineData("'a'", "\"'a'\"")]
    [InlineData("\\\"a\\\"", "\"\\\"a\\\"\"")]
    [InlineData("", "\"\"")]
    [InlineData("a\\u0000b", "\"a\\u0000b\"")]
    [InlineData("0-1001@#", null)]
    [InlineData("#x", null)]
    [InlineData("a b", null)]
    [InlineData("a\\\"b", null)]
    public async Task A_test_whose_id_the_platform_reads_as_another_is_refused_where_ids_are_given(string id, string? quoted)
    {
        var answers = new Answers((command, _) => new ShardAnswer(
            0,
            command.Arguments[0] == "test" ? Discovered(2)
                : command.Arguments.Contains("--help") ? "    --report-xunit-trx\n"
                : $$"""{"tests":[{{Test("same", "A", "Same")}},{{Test(id, "A", "Odd")}}]}""",
            string.Empty));
        var listing = () => new TestingPlatformShards().ListAsync(PlatformTests(answers, ["--no-build"]), TestContext.Current.CancellationToken);

        if (quoted is null)
        {
            Assert.Equal(["N.A.Odd", "N.A.Same"], (await listing())!.Units.SelectMany(unit => unit.Tests).Select(test => test.Name).Order(StringComparer.Ordinal));
            return;
        }

        var refused = await Assert.ThrowsAsync<HarnessException>(listing);

        Assert.Equal(
            (HarnessExit.CommandFailed,
                $"'{Work}\\T\\release\\T.dll' takes its tests by their ids, and lists some that it would read as no id - one that is "
                + "empty, begins with '-' or '@', begins or ends with a blank, stands between two quotation marks or two apostrophes, or holds a null character, is read as "
                + $"something else: {quoted}. No test was run."),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// An id is given in the shard's file, quoted where it holds a blank or begins as a comment does, and on the command line
    /// where it holds a quotation mark or the end of a line, which no line of that file holds: as many as one command line
    /// takes, and the rest in a run of their own, each once. Red where every id is written in the file as it is.
    /// </summary>
    [Fact]
    public async Task A_test_is_given_by_an_id_the_platform_reads_as_itself()
    {
        string[] long_ = [.. Enumerable.Range(0, 3).Select(at => $"N.Long(\"{at}{new string('x', 10_000)}\")")];
        string[] ids = ["N.A.M", "N.a name.M", "#M", "N.A(\"eu\",2).M", "N.A('\"').M", "N.A(\n).M", .. long_];
        var answers = new Answers((command, _) => new ShardAnswer(
            0,
            command.Arguments[0] == "test" ? Discovered(ids.Length)
                : command.Arguments.Contains("--help") ? "    --report-trx\n"
                : $$"""{"tests":[{{string.Join(',', ids.Select(id => Test(System.Text.Json.JsonEncodedText.Encode(id).ToString(), "A", "M")))}}]}""",
            string.Empty));
        var tests = PlatformTests(answers, ["--no-build"]);
        var listing = (await new TestingPlatformShards().ListAsync(tests, TestContext.Current.CancellationToken))!;

        var runs = new TestingPlatformShards().Give(tests, listing, listing.Units, Shards.Next(tests));

        // The words each run's applications read of the platform's option for ids.
        var given = runs.Select(run => run.Command.Arguments.SkipWhile(argument => argument != "--").Skip(1).ToList()).ToList();
        Assert.Equal(2, given.Count);
        Assert.StartsWith("@", given[0][0], StringComparison.Ordinal);
        Assert.Equal(["\"#M\"", "\"N.a name.M\"", "--filter-uid", "N.A.M"], tests.Files.ReadAllText(given[0][0][1..]).Split('\n', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal));

        string[][] beside = [[.. given[0].Skip(1)], [.. given[1]]];
        Assert.All(beside, words => Assert.Equal(("--filter-uid", "--report-trx"), (words[0], words[^1])));
        Assert.Equal(ids[3..].Order(StringComparer.Ordinal), beside.SelectMany(words => words[1..^1]).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// An application that lists another number than <c>dotnet test</c> shows of it is refused: its project has it run with
    /// something the listing does not know, so its shards could run other tests than the whole run.
    /// </summary>
    [Fact]
    public async Task An_application_that_lists_another_number_than_dotnet_test_shows_is_refused()
    {
        var answers = Platform(Discovered(3), json: $$"""{"tests":[{{Test("1", "A", "M")}},{{Test("2", "A", "N")}}]}""");
        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => new TestingPlatformShards().ListAsync(PlatformTests(answers, ["--no-build"]), TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.CommandFailed,
                $"dotnet test lists 3 test(s) of '{Work}\\T\\release\\T.dll', which by itself lists 2: its project gives it arguments or an "
                + "environment of its own, or its tests are others each time they are listed. Give what chooses its tests in the invocation. "
                + "No test was run."),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// An application whose configuration file gives it an option that decides how a shard is run is refused, whatever the
    /// case of its name: it is told of the command's arguments alone. One that gives none of those is not, nor is one the
    /// command gives too, or the variable where it stands for it, which is then read in its place; nor one the file turns
    /// off; nor what stands in a section that gives an application nothing.
    /// </summary>
    [Theory]
    [InlineData("""{ "commandLineOptions": { "ignore-exit-code": "2" } }""", "", "", "--ignore-exit-code")]
    [InlineData("""{ "commandLineOptions": { "ignore-exit-code": false, "filter": [] } }""", "", "", null)]
    [InlineData("""{ "CommandLineOptions": { "timeout": "1m", "Ignore-Exit-Code": ["2"] }, /* why */ }""", "", "", "--ignore-exit-code")]
    [InlineData("""{ "commandLineOptions": { "minimum-expected-tests": "5" } }""", "", "3", "--minimum-expected-tests")]
    [InlineData("""{ "commandLineOptions": { "treenode-filter": "/*" } }""", "", "", "--treenode-filter")]
    [InlineData("""{ "commandLineOptions": { "filter-query": "/*" } }""", "", "", "--filter-query")]
    [InlineData("""{ "commandLineOptions": { "filter": "Category=x" } }""", "", "", "--filter")]
    [InlineData("""{ "commandLineOptions": { "report-xunit-trx-filename": "r.trx" } }""", "", "", "--report-xunit-trx-filename")]
    [InlineData("""{ "commandLineOptions": { "ignore-exit-code": "2" } }""", "--ignore-exit-code=3", "", null)]
    [InlineData("""{ "commandLineOptions": { "ignore-exit-code": "2" } }""", "-- -Ignore-Exit-Code=3", "", null)]
    [InlineData("""{ "commandLineOptions": { "ignore-exit-code": "2" } }""", "", "3", null)]
    [InlineData("""{ "commandLineOptions": { "timeout": "1m", "filter-trait": "a=b" }, "platformOptions": {} }""", "", "", null)]
    [InlineData("""{ "commandLineOptionDefaults": { "ignore-exit-code": "2" } }""", "", "", null)]
    [InlineData("""{ "environmentVariables": {}, /* why */ }""", "", "", null)]
    public async Task What_decides_how_a_shard_runs_is_refused_in_an_applications_configuration(string config, string option, string variable, string? refuses)
    {
        var file = _temp.WriteFile("my.json", config);
        var tests = PlatformTests(Platform(Discovered(1), json: $$"""{"tests":[{{Test("1", "A", "M")}}]}"""), ["--no-build", "--config-file", "my.json", .. option.Split(' ', StringSplitOptions.RemoveEmptyEntries)])
            with { Variable = name => name == "TESTINGPLATFORM_EXITCODE_IGNORE" ? variable : null };

        if (refuses is null)
        {
            Assert.Single((await new TestingPlatformShards().ListAsync(tests, TestContext.Current.CancellationToken))!.Units);
            return;
        }

        var refused = await Assert.ThrowsAsync<HarnessException>(() => new TestingPlatformShards().ListAsync(tests, TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.CommandFailed,
                $"'{Path.GetFullPath(file)}' gives '{Work}\\T\\release\\T.dll' its {refuses}, which decides how its tests can run in shards and is read "
                + "of the leg's command alone. Give it in the invocation instead. No test was run."),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// A configuration file's <c>environmentVariables</c> is refused whatever it names and in any case of its name, and
    /// though the leg's environment gives the same variable: the platform reads the section, every variable in
    /// it reaches the process that runs the tests, and no list of names is kept. The invocation's <c>env</c> is the remedy
    /// the refusal names.
    /// </summary>
    /// <param name="config">The configuration file.</param>
    [Theory]
    [InlineData("""{ "environmentVariables": { "TESTINGPLATFORM_EXITCODE_IGNORE": "2" } }""")]
    [InlineData("""{ "environmentVariables": { "MY_OWN": "x" } }""")]
    [InlineData("""{ "EnvironmentVariables": { "A": "1" }, /* why */ }""")]
    [InlineData("""{ "commandLineOptions": { "filter": "Category=x" }, "environmentVariables": { "A": "1" } }""")]
    public async Task A_configuration_that_sets_environment_variables_is_refused_whatever_it_names(string config)
    {
        var file = _temp.WriteFile("my.json", config);
        var tests = PlatformTests(Platform(Discovered(1), json: $$"""{"tests":[{{Test("1", "A", "M")}}]}"""), ["--no-build", "--config-file", "my.json"])
            with { Variable = name => name == "TESTINGPLATFORM_EXITCODE_IGNORE" ? "2" : null };

        var refused = await Assert.ThrowsAsync<HarnessException>(() => new TestingPlatformShards().ListAsync(tests, TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.CommandFailed,
                $"'{Path.GetFullPath(file)}' gives '{Work}\\T\\release\\T.dll' environment variables in its 'environmentVariables', a section the platform "
                + "reads: every variable in it reaches the process that runs the tests, where it may decide how they run in shards, "
                + "which is read of the leg's command alone. Give them in the invocation's env instead. No test was run."),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// An application's configuration file is read through no link, which a process of the leg's tests may have put there,
    /// and one that is no JSON object is no configuration the platform reads: either is refused, never read as none. A link
    /// in the leg's own place is the leg's own work (<see cref="KnownCauses.InALegsPlace"/>), so the listing fails
    /// (<see cref="HarnessExit.CommandFailed"/>), as a step's directory reached through one does - never a file failure the
    /// harness met.
    /// </summary>
    [Fact]
    public async Task A_configuration_through_a_link_or_of_no_object_is_refused()
    {
        var elsewhere = _temp.WriteFile(Path.Combine("elsewhere", "my.json"), """{ "commandLineOptions": { "ignore-exit-code": "2" } }""");
        var linked = _temp.Combine("linked");
        var listed = Platform(Discovered(1), json: $$"""{"tests":[{{Test("1", "A", "M")}}]}""");

        TestLinks.DirectoryLink(linked, Path.GetDirectoryName(elsewhere)!);

        var through = await Assert.ThrowsAsync<HarnessException>(
            () => new TestingPlatformShards().ListAsync(PlatformTests(listed, ["--no-build", "--config-file", Path.Combine("linked", "my.json")]), TestContext.Current.CancellationToken));
        var file = Path.Combine(linked, "my.json");

        Assert.Equal(
            (HarnessExit.CommandFailed,
                $"'{file}', the configuration of '{Work}\\T\\release\\T.dll', could not be read: '{file}' is reached through the link '{linked}', which the tool "
                + "never follows in a place an isolated process writes. No test was run."),
            (through.ExitCode, through.Message));

        var list = _temp.WriteFile("list.json", "[]");
        var none = await Assert.ThrowsAsync<HarnessException>(
            () => new TestingPlatformShards().ListAsync(PlatformTests(listed, ["--no-build", "--config-file", "list.json"]), TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.CommandFailed,
                $"'{Path.GetFullPath(list)}', the configuration of '{Work}\\T\\release\\T.dll', could not be read: a test application's configuration is no object. "
                + "No test was run."),
            (none.ExitCode, none.Message));
    }

    /// <summary>
    /// An application's configuration file the disk would not give - denied to this user, or held by another program - is a
    /// file failure the harness met, never the work failing: the listing ends in a file failure's own code
    /// (<see cref="HarnessExit.FileFailed"/>), in its own words, as a Dart runner's listing does; one that is none the
    /// platform reads stays the work's failing (above).
    /// </summary>
    [Fact]
    public async Task A_configuration_the_disk_would_not_give_ends_as_a_file_failure()
    {
        var file = Path.GetFullPath(_temp.WriteFile("my.json", """{ "commandLineOptions": { } }"""));
        var tests = PlatformTests(Platform(Discovered(1), json: $$"""{"tests":[{{Test("1", "A", "M")}}]}"""), ["--no-build", "--config-file", "my.json"])
            with { Files = new DeniedRead(new PhysicalFileSystem(FilePermissionsFactory.Create()), file) };

        var refused = await Assert.ThrowsAsync<HarnessException>(() => new TestingPlatformShards().ListAsync(tests, TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.FileFailed, $"'{file}', the configuration of '{Work}\\T\\release\\T.dll', could not be read: Access to the path is denied. No test was run."),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>The real file system, but the file <paramref name="denied"/> is denied to this user as its directory is held to open it.</summary>
    private sealed class DeniedRead(IFileSystem inner, string denied) : PassThroughFileSystem(inner)
    {
        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
            => !make && string.Equals(asked, denied, StringComparison.Ordinal)
                ? throw new UnauthorizedAccessException("Access to the path is denied.")
                : base.Hold(anchor, directory, make, asked);
    }

    /// <summary>
    /// Where nothing names an application's configuration file, it is the one beside it that is named for it - as the platform
    /// names it: the application's name with its last extension taken off, whatever that is, so <c>Suite.Tests</c> with no
    /// extension loses <c>.Tests</c> (<c>JsonConfigurationSource</c>).
    /// </summary>
    [Theory]
    [InlineData("T.dll", "T.testconfig.json")]
    [InlineData("T", "T.testconfig.json")]
    [InlineData("Suite.Tests.exe", "Suite.Tests.testconfig.json")]
    [InlineData("Suite.Tests", "Suite.testconfig.json")]
    public async Task An_applications_configuration_file_is_the_one_named_for_it(string application, string config)
    {
        var file = _temp.WriteFile(config, "{");
        var listed = $"Discovered 1 tests in assembly - {Path.Combine(_temp.Path, application)} (net10.0|x64)\n";
        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => new TestingPlatformShards().ListAsync(PlatformTests(Platform(listed), ["--no-build"]), TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.CommandFailed, refused.ExitCode);
        Assert.StartsWith(
            $"'{Path.GetFullPath(file)}', the configuration of '{Path.Combine(_temp.Path, application)}', could not be read: ",
            refused.Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Classes whose names differ by case alone are dealt as one, whichever runner lists them: VSTest reads no difference in
    /// what it is given, so each of two shards would run the tests of both.
    /// </summary>
    [Fact]
    public void Classes_that_differ_by_case_alone_are_dealt_as_one()
    {
        var units = DotnetClasses.Of([("N.A", new("N.A.M", "1")), ("N.a", new("N.a.M", "2")), ("N.B", new("N.B.M", "3")), ("N.A", new("N.A.O", "4"))]);

        Assert.Equal([("N.A", 2, "N.A"), ("N.a", 1, "N.A"), ("N.B", 1, null)], units.Select(unit => (unit.Name, unit.Tests.Count, unit.Together)));
    }

    /// <summary>
    /// A listing that failed, or that names no application - as of a solution nothing was built of - says nothing of the
    /// leg's tests and is refused, never read as no tests. The 8 that SDK 10 exits with over an application given none of
    /// its tests is no failure by itself.
    /// </summary>
    [Theory]
    [InlineData(1, "boom", "dotnet test --list-tests failed: it exited 1: boom")]
    [InlineData(8, "Zero tests", "dotnet test --list-tests named no test application, so nothing says the leg's build is there")]
    [InlineData(0, "", "dotnet test --list-tests named no test application, so nothing says the leg's build is there")]
    public async Task A_platform_listing_that_says_nothing_certain_is_refused(int exit, string listed, string why)
    {
        var tests = PlatformTests(new Answers((_, _) => new ShardAnswer(exit, listed, string.Empty)), ["--no-build"]);
        var refused = await Assert.ThrowsAsync<HarnessException>(() => new TestingPlatformShards().ListAsync(tests, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.CommandFailed, refused.ExitCode);
        Assert.Equal($"{why}. No test was run.", refused.Message);
    }

    /// <summary>An application none of whose tests are chosen exits 8 over a listing of none, beside one whose tests are.</summary>
    [Fact]
    public async Task An_application_given_none_of_its_tests_lists_none()
    {
        var all = Platform(ShardFixtures.Text("testing-platform", "list-tests-sdk-10.txt").Replace("Discovered 18 tests", "Discovered 0 tests", StringComparison.Ordinal));
        var answers = new Answers((command, at) =>
            at > 0 && command.Arguments[0].EndsWith("T.dll", StringComparison.Ordinal) && command.Arguments.Contains("json")
                ? new ShardAnswer(8, """{"schemaVersion":1,"tests":[]}""", string.Empty)
                : all.Answer(command));
        var listing = (await new TestingPlatformShards().ListAsync(PlatformTests(answers, ["--no-build"]), TestContext.Current.CancellationToken))!;

        Assert.Equal(["Alpha.Plain", "Gamma.Only"], listing.Units.Select(unit => unit.Name).Order(StringComparer.Ordinal));
    }

    /// <summary>What is listed is what is reported: every test's class and method by one name, a theory's rows as often as they run.</summary>
    [Theory]
    [InlineData("T")]
    [InlineData("U")]
    public async Task A_listed_test_is_named_as_its_result_is(string project)
    {
        var listing = (await new TestingPlatformShards().ListAsync(
            PlatformTests(Platform(ShardFixtures.Text("testing-platform", "list-tests-sdk-10.txt"), only: project), ["--no-build"]),
            TestContext.Current.CancellationToken))!;

        Assert.Equal(
            Reported("testing-platform", $"{project}.trx").Select(test => test.Full).Order(StringComparer.Ordinal),
            listing.Units.SelectMany(unit => unit.Tests).Select(test => test.Name).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The variables the test applications start with are named as the system they start on names its variables: one that
    /// dotnet test's <c>-e</c> spells in another case than the environment's is that variable, its value standing over the
    /// environment's, where the system takes any case for one; where it tells spellings apart it is another, beside it.
    /// </summary>
    [Fact]
    public void A_variable_given_by_e_in_another_case_is_the_environments_where_the_system_takes_any_case_for_one()
    {
        using var temp = new TempDirectory();

        var (_, variables) = DotnetTest.Reading(
            ["test", "-e", "TestingPlatform_Deadline=5"],
            new HarnessFactory().FileSystem,
            temp.Path,
            temp.Path,
            temp.Path,
            [],
            new Dictionary<string, string?> { ["TESTINGPLATFORM_DEADLINE"] = "600000" },
            HarnessExit.CommandFailed);

        (string, string?)[] expected = new HostPlatform().Current == PlatformId.Windows
            ? [("TESTINGPLATFORM_DEADLINE", "5")]
            : [("TESTINGPLATFORM_DEADLINE", "600000"), ("TestingPlatform_Deadline", "5")];

        Assert.Equal(expected, variables.Select(variable => (variable.Name, variable.Value)).OrderBy(variable => variable.Name, StringComparer.Ordinal));
    }

    /// <summary>
    /// A command asked for in English over an environment that names the SDK's language variable in another case is given the
    /// variable as the SDK reads it: the harness's spelling and value stand in the configured one's place, so a system that
    /// tells spellings apart hands dotnet <c>DOTNET_CLI_UI_LANGUAGE</c> and what is read of it is in English - kept under the
    /// configured spelling, dotnet there would answer in the machine's language, read as English.
    /// </summary>
    [Fact]
    public void A_command_asked_in_english_over_its_language_spelt_in_another_case_is_given_it_as_dotnet_reads_it()
    {
        var asked = DotnetOptions.InEnglish(new TestCommand("dotnet", ["test", "--list-tests"], new EnvironmentVariables([new("dotnet_cli_ui_language", "de")])));

        Assert.Equal(new KeyValuePair<string, string>("DOTNET_CLI_UI_LANGUAGE", "en"), Assert.Single(asked.Environment));
        Assert.Equal("en", ProcessRunner.Sees(PhaseEnvironment.Layered(asked.Environment))["DOTNET_CLI_UI_LANGUAGE"]);
    }

    /// <summary>
    /// Everything read of what an application says in a person's words is asked for in English: on a machine of another
    /// language its words are in that one, and nothing would be found of it.
    /// </summary>
    [Fact]
    public async Task What_an_application_says_is_asked_for_in_english()
    {
        var answers = Platform(ShardFixtures.Text("testing-platform", "list-tests-sdk-10.txt"));

        await new TestingPlatformShards().ListAsync(PlatformTests(answers, ["--no-build"]), TestContext.Current.CancellationToken);

        Assert.All(answers.Asked, command => Assert.Equal("en", command.Environment.GetValueOrDefault("DOTNET_CLI_UI_LANGUAGE")));
    }

    /// <summary>An application whose platform lists no JSON, as one of version 1, is refused with what it said and what lists it, and one that names no class with that.</summary>
    [Fact]
    public async Task An_application_that_cannot_say_its_classes_is_refused()
    {
        var neither = PlatformTests(
            new Answers((command, _) => command.Arguments[0] == "test"
                ? new ShardAnswer(0, Discovered(1), string.Empty)
                : new ShardAnswer(5, ShardFixtures.Text("testing-platform", "version-1-refuses-json.txt"), string.Empty)),
            ["--no-build"]);
        var refused = await Assert.ThrowsAsync<HarnessException>(() => new TestingPlatformShards().ListAsync(neither, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.CommandFailed, refused.ExitCode);
        Assert.Equal(
            $"'{Work}\\T\\release\\T.dll' cannot list its tests as JSON, which says the class each is of: it exited 5: Option '--list-tests' from "
            + "provider 'Platform command line provider' (UID: PlatformCommandLineProvider) expects no arguments. No test was run. "
            + "Microsoft.Testing.Platform 2.3.3 can, which xUnit v3 4.0 brings: give its project that or a later one.",
            refused.Message);

        var classless = PlatformTests(
            Platform(ShardFixtures.Text("testing-platform", "list-tests-sdk-10.txt"), json: """{"schemaVersion":1,"tests":[{"uid":"1","displayName":"shown"}]}"""),
            ["--no-build"]);
        refused = await Assert.ThrowsAsync<HarnessException>(() => new TestingPlatformShards().ListAsync(classless, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.CommandFailed, refused.ExitCode);
        Assert.Equal(
            $"'{Work}\\T\\release\\T.dll' does not say the class its test 'shown' is of, which its tests are split by. No test was run.",
            refused.Message);
    }

    /// <summary>
    /// A listing refused is refused for what it is: the reader says where it stopped and what stands there - text that is no
    /// JSON, a line said after the listing, a stream that said nothing - and says nothing of a listing read whole.
    /// </summary>
    [Fact]
    public void A_listing_refused_says_where_the_reader_stopped()
    {
        var (listed, unread) = TestApplications.ReadXunit(ShardFixtures.Text("xunit-v3", "list-4.0.2.json"), "T.dll", null);

        Assert.Null(unread);
        Assert.Equal(15, listed!.Count);

        var (none, nothing) = TestApplications.ReadXunit(string.Empty, "T.dll", null);

        Assert.Null(none);
        Assert.Equal(
            "is no JSON the reader takes: The input does not contain any JSON tokens. Expected the input to start with a valid JSON token, when isFinalBlock "
            + "is true. LineNumber: 0 | BytePositionInLine: 0",
            nothing);

        var (text, begun) = TestApplications.ReadXunit("not json", "T.dll", null);

        Assert.Null(text);
        Assert.Equal(
            "is no JSON: it begins 'not json', where the reader stopped ('not json' is an invalid JSON literal. Expected the literal 'null'. LineNumber: 0 | "
            + "BytePositionInLine: 1)",
            begun);

        var (more, added) = TestApplications.ReadXunit("[{\"ID\":\"1\",\"Class\":\"A\",\"Method\":\"B\",\"DisplayName\":\"A.B\"}]\nTotal: 1\n", "T.dll", null);

        Assert.Null(more);
        Assert.Equal("is no JSON whole: after its listing it also says 'Total: 1'", added);
    }

    /// <summary>
    /// xUnit v3's own runner ends its listing on Linux with a reset of the terminal, <c>ESC [ 0 m</c> on a line of its own,
    /// which on Windows goes through the console and reaches the pipe as nothing. A listing is the one JSON value the runner
    /// wrote: what follows may be whitespace and such sequences, and is none of it; anything else after a listing is refused,
    /// and said. The capture is of the real listing on Linux (Ubuntu 24.04, .NET SDK 10.0.115, xUnit v3 4.0.2); without the
    /// reader's rule it is refused on every system alike.
    /// </summary>
    [Fact]
    public void A_listing_that_resets_the_terminal_after_itself_is_read_whole()
    {
        var capture = ShardFixtures.Text("xunit-v3", "list-4.0.2-linux.json");
        string[] shown = ["First.Outer.Shallow", "First.Outer+Inner.Deep", "First.Quiet.Skipped", "First.Rows.Each", "Shared.Both.One", "Shared.Both.Two"];

        // The capture is what it claims: the listing, then the reset on a line of its own.
        Assert.EndsWith("]\n\u001b[0m\n", capture, StringComparison.Ordinal);

        var (listed, unread) = TestApplications.ReadXunit(capture, "First.dll", null);

        Assert.Null(unread);
        Assert.Equal(shown, listed!.Select(test => test.Shown).ToArray());

        var (sequences, none) = TestApplications.ReadXunit(capture.TrimEnd('\n') + "\u001b[K\u001b[1;31m  \n\n", "First.dll", null);

        Assert.Null(none);
        Assert.Equal(shown, sequences!.Select(test => test.Shown).ToArray());

        var (still, said) = TestApplications.ReadXunit(capture + "Total: 6\n", "First.dll", null);

        Assert.Null(still);
        Assert.Equal("is no JSON whole: after its listing it also says 'Total: 6'", said);

        var (halfway, then) = TestApplications.ReadXunit(capture.TrimEnd('\n') + "\u001b[0mTotal: 6\n", "First.dll", null);

        Assert.Null(halfway);
        Assert.Equal("is no JSON whole: after its listing it also says 'Total: 6'", then);
    }

    /// <summary>
    /// Applications that can write no report every one of them writes alike are refused, saying what would; one a command
    /// already asks for is the report, whatever else they could write.
    /// </summary>
    [Fact]
    public async Task Applications_need_a_report_they_all_write()
    {
        var listed = ShardFixtures.Text("testing-platform", "list-tests-sdk-10.txt");
        var none = PlatformTests(Platform(listed, help: "    --filter-uid\n"), ["--no-build"]);
        var refused = await Assert.ThrowsAsync<HarnessException>(() => new TestingPlatformShards().ListAsync(none, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.CommandFailed, refused.ExitCode);
        Assert.Equal(
            "The leg's test applications write no report of each test that every one of them writes alike - --report-xunit-trx, which "
            + "xUnit v3 writes, or --report-trx - so nothing would say which tests a shard ran. No test was run. Add the "
            + "Microsoft.Testing.Extensions.TrxReport package to each of them.",
            refused.Message);

        var extension = await new TestingPlatformShards().ListAsync(
            PlatformTests(Platform(listed, help: "    --report-trx\n    --report-trx-filename\n"), ["--no-build"]),
            TestContext.Current.CancellationToken);
        var own = await new TestingPlatformShards().ListAsync(PlatformTests(Platform(listed), ["--no-build", "--", "--report-trx"]), TestContext.Current.CancellationToken);

        var mixed = await new TestingPlatformShards().ListAsync(
            PlatformTests(
                Platform(listed, command => command.Arguments[0].EndsWith("T.dll", StringComparison.Ordinal) ? "    --report-xunit-trx\n    --report-trx\n" : "    --report-trx\n"),
                ["--no-build"]),
            TestContext.Current.CancellationToken);

        Assert.Equal([["--filter-uid", "--filter-uid", "--report-trx"], ["--filter-uid", "--filter-uid", "--report-trx"], ["--filter-uid", "--filter-uid"]], new[] { extension!.About, mixed!.About, own!.About });
    }

    /// <summary>
    /// Where two or more applications left a report, <c>dotnet test</c> ends by merging them into <c>merged</c> under the
    /// results directory, which repeats every test the applications' own hold: the platform's strategy names that folder,
    /// and no other <c>dotnet</c> strategy names one, so each test is read once, of the file its own process wrote.
    /// </summary>
    [Fact]
    public void The_platforms_reports_are_merged_by_dotnet_test_under_merged()
    {
        ITestShardStrategy platform = new TestingPlatformShards(), vstest = new VstestShards(), xunit = new XunitShards();

        Assert.Equal("merged", platform.MergedReports);
        Assert.Null(vstest.MergedReports);
        Assert.Null(xunit.MergedReports);
    }

    /// <summary>
    /// The platform is given its tests in a file after <c>--</c>, where <c>dotnet test</c> hands it on as it is - before it,
    /// it writes the file's lines on each application's command line - so one run holds them all, beside whatever else
    /// chooses tests: here by their ids. A project given none of them ends 8, which is no failure of the shard's.
    /// </summary>
    [Theory]
    [InlineData("", new[] { "--", "--filter-not-class", "X" })]
    [InlineData("2;9", new[] { "--ignore-exit-code", "7", "--", "--ignore-exit-code=3" })]
    public void The_platform_is_given_ids_in_a_file(string environment, string[] args)
    {
        var tests = PlatformTests(Unasked, ["--no-build", .. args]) with
        {
            Variable = name => name == "TESTINGPLATFORM_EXITCODE_IGNORE" ? environment : null,
        };

        string[] ids = [.. Enumerable.Range(0, 5000).Select(at => $"{at:x64}")];
        var run = Assert.Single(new TestingPlatformShards().Give(
            tests,
            new TestListing([], "--filter-uid", "--filter-uid", "--report-xunit-trx"),
            [new TestUnit("A", [.. ids.Select(id => new ListedTest("A.B", id))])],
            Shards.Next(tests)));
        var after = run.Command.Arguments.SkipWhile(argument => argument != "--").ToList();

        Assert.Equal(["--results-directory", run.Results], run.Command.Arguments.TakeWhile(argument => argument != "--").TakeLast(2));
        Assert.Equal([.. args.SkipWhile(argument => argument != "--"), "@" + run.Given, "--report-xunit-trx"], after);
        Assert.Equal(["--filter-uid", .. ids], File.ReadAllLines(run.Given));

        // The variable is read in place of the option, never beside it, so it carries every code either would have.
        Assert.Equal(environment.Length == 0 ? "8" : "2;9;8", run.Command.Environment.GetValueOrDefault("TESTINGPLATFORM_EXITCODE_IGNORE"));
    }

    /// <summary>A class, or a method, is given once, however many tests it holds: the file says what its tests were listed to be given by.</summary>
    [Theory]
    [InlineData("--filter-class", "N.A", "N.B")]
    [InlineData("--filter-method", "N.A.M", "N.B.M")]
    public void The_platform_is_given_each_name_once(string by, string first, string second)
    {
        var tests = PlatformTests(Unasked, ["--no-build"]);
        var run = Assert.Single(new TestingPlatformShards().Give(
            tests,
            new TestListing([], by),
            [new TestUnit("N.A", [new("N.A.M", first), new("N.A.M", first)]), new TestUnit("N.B", [new("N.B.M", second)])],
            Shards.Next(tests)));

        Assert.Equal([by, first, second], File.ReadAllLines(run.Given));
    }

    /// <summary>
    /// A results directory a property hands the applications is where they write, as the one owner of it reads it
    /// (<see cref="DotnetTest.ResultsDirectoryGiven"/>): no shard is given another beside it.
    /// </summary>
    [Fact]
    public void A_results_directory_a_property_hands_the_applications_is_given_no_other()
    {
        var tests = Shards.Tests(_temp.Path, "dotnet", results => ["test", "--no-build", $"-p:TestingPlatformCommandLineArguments=--results-directory {results}"], Unasked);
        var run = Assert.Single(Give(new TestingPlatformShards(), tests, Unit("A", "A.B")));

        Assert.Null(new TestingPlatformShards().Problem(tests));
        Assert.Equal(["test", "--no-build", $"-p:TestingPlatformCommandLineArguments=--results-directory {run.Results}", "--", "@" + run.Given], run.Command.Arguments);
    }

    /// <summary>A command with no <c>--</c> is given one before the file, which <c>dotnet test</c> hands on as it is only there.</summary>
    [Fact]
    public void The_platforms_file_stands_after_a_double_dash()
    {
        var run = Assert.Single(Give(new TestingPlatformShards(), PlatformTests(Unasked, ["--no-build"]), Unit("A", "A.B")));

        Assert.Equal(["test", "--no-build", "--results-directory", run.Results, "--", "@" + run.Given], run.Command.Arguments);
    }

    /// <summary>
    /// The codes the applications already pass over are kept beside the shard's own: those of the variable, wherever what
    /// they start in sets it, and those of the command's options only where it is unset or empty, as the platform reads
    /// the two - a blank one stands in their place.
    /// </summary>
    [Theory]
    [InlineData(null, "2;9;3;8")]
    [InlineData("", "2;9;3;8")]
    [InlineData(" ", "8")]
    [InlineData("5", "5;8")]
    public void The_exit_codes_a_command_ignores_are_kept(string? variable, string carried)
    {
        var tests = PlatformTests(Unasked, ["--no-build", "--ignore-exit-code", "2;9", "--", "--ignore-exit-code=3"]) with
        {
            Variable = name => name == "TESTINGPLATFORM_EXITCODE_IGNORE" ? variable : null,
        };

        Assert.Equal(carried, Assert.Single(Give(new TestingPlatformShards(), tests, Unit("A", "A.B"))).Command.Environment["TESTINGPLATFORM_EXITCODE_IGNORE"]);
    }

    /// <summary>What would break the platform's shards is refused by name before anything is built.</summary>
    [Theory]
    [InlineData("--solution|x.slnx", "its dotnet test builds before it tests, and each shard would build beside the others: give it --no-build, as every invocation that tests the leg's build is")]
    [InlineData("--no-build|--|--filter-uid|1", "its args give '--filter-uid', which is how each shard is given its tests")]
    [InlineData("--no-build|--treenode-filter=/*", "its args give '--treenode-filter', beside which the platform takes no test by its id, as a shard may be given its tests")]
    [InlineData("--no-build|--minimum-expected-tests=5", "its args give '--minimum-expected-tests', a count of all the tests, of which each shard runs some")]
    [InlineData("--no-build|--report-xunit-trx-filename|/elsewhere/r.trx", "its args write a report to '/elsewhere/r.trx', where each shard would write over the others': name it under '{resultsDir}', which is each shard's own")]
    [InlineData("--no-build|--results-directory|RESULTS|--|--report-trx-filename=../r.trx", "its args write a report to '../r.trx', where each shard would write over the others': name it under '{resultsDir}', which is each shard's own")]
    [InlineData("--no-build|--|--results-directory|/elsewhere", "its args write a report to '/elsewhere', where each shard would write over the others': name it under '{resultsDir}', which is each shard's own")]
    [InlineData("--no-build|--|-Filter-Uid|1", "its args give '--filter-uid', which is how each shard is given its tests")]
    [InlineData("--no-build|--|-treenode-filter:/*", "its args give '--treenode-filter', beside which the platform takes no test by its id, as a shard may be given its tests")]
    [InlineData("--no-build|--|--Minimum-Expected-Tests=5", "its args give '--minimum-expected-tests', a count of all the tests, of which each shard runs some")]
    [InlineData("--no-build|--|-Results-Directory|/elsewhere", "its args write a report to '/elsewhere', where each shard would write over the others': name it under '{resultsDir}', which is each shard's own")]
    [InlineData("--no-build|-p:TestingPlatformCommandLineArguments=--results-directory /elsewhere", "its args write a report to '/elsewhere', where each shard would write over the others': name it under '{resultsDir}', which is each shard's own")]
    [InlineData("--no-build|-p:TestingPlatformCommandLineArguments=--results-directory /elsewhere|--results-directory|RESULTS", "its args write a report to '/elsewhere', where each shard would write over the others': name it under '{resultsDir}', which is each shard's own")]
    public void What_would_break_the_platforms_shards_is_refused(string args, string problem)
        => Assert.Equal(problem, new TestingPlatformShards().Problem(PlatformTests(Unasked, args.Split('|'))));

    /// <summary>
    /// A listing writes none of a shard's reports: where the platform's applications write theirs refuses the shards and never
    /// the listing; what gives them their tests by their ids refuses both.
    /// </summary>
    [Theory]
    [InlineData("--no-build|--report-xunit-trx-filename|/elsewhere/r.trx", null)]
    [InlineData("--no-build|--|--results-directory|/elsewhere", null)]
    [InlineData("--no-build|--|--filter-uid|1", "its args give '--filter-uid', which is how each shard is given its tests")]
    public void Where_the_platforms_reports_are_written_refuses_no_listing(string args, string? problem)
    {
        Assert.Equal(problem, new TestingPlatformShards().ListingProblem(PlatformTests(Unasked, args.Split('|'))));
        Assert.NotNull(new TestingPlatformShards().Problem(PlatformTests(Unasked, args.Split('|'))));
    }

    /// <summary>
    /// What would break the platform's shards is read as each application reads it: in a response file it is handed, by
    /// the words of its lines, in any spelling of the option.
    /// </summary>
    /// <param name="held">What the response file after the command's -- holds.</param>
    /// <param name="problem">Why the shards cannot run.</param>
    [Theory]
    [InlineData("--filter-uid 1", "its args give '--filter-uid', which is how each shard is given its tests")]
    [InlineData("\"-TREENODE-FILTER\" /*", "its args give '--treenode-filter', beside which the platform takes no test by its id, as a shard may be given its tests")]
    [InlineData("-minimum-expected-tests:5", "its args give '--minimum-expected-tests', a count of all the tests, of which each shard runs some")]
    public void What_would_break_the_platforms_shards_in_a_response_file_is_refused(string held, string problem)
    {
        File.WriteAllText(Path.Combine(_temp.Path, "p.rsp"), held);

        Assert.Equal(problem, new TestingPlatformShards().Problem(PlatformTests(Unasked, ["--no-build", "--", "@p.rsp"])));
    }

    /// <summary>
    /// The codes the applications pass over are carried in every spelling they read the option by, and out of a response
    /// file they read, beside the one an application given none of its tests exits with.
    /// </summary>
    [Fact]
    public void The_exit_codes_an_application_reads_in_any_spelling_are_kept()
    {
        File.WriteAllText(Path.Combine(_temp.Path, "codes.rsp"), "--IGNORE-EXIT-CODE 4\n");
        var tests = PlatformTests(Unasked, ["--no-build", "--", "-ignore-exit-code:3", "@codes.rsp"]);

        Assert.Equal("3;4;8", Assert.Single(Give(new TestingPlatformShards(), tests, Unit("A", "A.B"))).Command.Environment["TESTINGPLATFORM_EXITCODE_IGNORE"]);
    }

    /// <summary>A TRX of one name is refused over several applications, each of which writes it over the one before without a word.</summary>
    [Fact]
    public async Task A_platform_trx_of_one_name_is_refused_over_several_applications()
    {
        var tests = PlatformTests(
            Platform(ShardFixtures.Text("testing-platform", "list-tests-sdk-10.txt")),
            ["--no-build", "--report-xunit-trx", "--report-xunit-trx-filename", "r.trx"]);
        var refused = await Assert.ThrowsAsync<HarnessException>(() => new TestingPlatformShards().ListAsync(tests, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.CommandFailed, refused.ExitCode);
        Assert.StartsWith("The leg's tests are in 2 assemblies, and its args have each write its TRX to 'r.trx', ", refused.Message, StringComparison.Ordinal);
    }

    // ---- xUnit v3's own executable.

    /// <summary>
    /// xUnit's own runner lists as JSON what its arguments choose, and says which of them their code skips.
    /// </summary>
    [Fact]
    public async Task Xunits_own_runner_lists_its_classes()
    {
        const string version = "4.0.2";
        var answers = new Answers((command, _) => command.Arguments.Contains("-assemblyInfo")
            ? new ShardAnswer(0, $$"""{"core-framework":"{{version}}"}""", string.Empty)
            : new ShardAnswer(0, ShardFixtures.Text("xunit-v3", $"list-{version}.json"), string.Empty));
        var listing = (await new XunitShards().ListAsync(
            Shards.Tests(_temp.Path, "./suite", _ => ["-class-", "X"], answers, "-class"),
            TestContext.Current.CancellationToken))!;

        Assert.Equal(DeclaredInT, listing.Units.SelectMany(unit => unit.Tests).Select(test => test.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["Alpha.Named.Skipped"], listing.Units.SelectMany(unit => unit.Tests).Where(test => test.Off).Select(test => test.Name));
        Assert.Equal(["-result-trx"], listing.About);
        Assert.Equal([["-assemblyInfo"], ["-class-", "X", "-list", "full/json"]], answers.Asked.Select(command => command.Arguments));
    }

    /// <summary>
    /// An explicit test, which its listing says from 4.0, would run only where the command asks for those, and where it asks
    /// for those only, no other would. Nothing is said of one whose listing does not say it.
    /// </summary>
    [Theory]
    [InlineData("", "N.A.Explicit")]
    [InlineData("-explicit off", "N.A.Explicit")]
    [InlineData("-explicit on", "")]
    [InlineData("-explicit ONLY", "N.A.Plain")]
    public async Task Xunits_own_runner_says_which_explicit_tests_it_would_not_run(string args, string off)
    {
        const string Listed = """
            [{"ID":"1","Class":"N.A","Method":"Explicit","Explicit":true},{"ID":"2","Class":"N.A","Method":"Plain","Explicit":false},
            {"ID":"3","Class":"N.A","Method":"Unsaid"}]
            """;
        var tests = Shards.Tests(
            _temp.Path,
            "./suite",
            _ => ["-trx", "{resultsDir}/r.trx", .. args.Split(' ', StringSplitOptions.RemoveEmptyEntries)],
            new Answers((command, _) => new ShardAnswer(0, command.Arguments.Contains("-assemblyInfo") ? """{"core-framework":"4.0.2"}""" : Listed, string.Empty)),
            "-class");
        var listing = (await new XunitShards().ListAsync(tests, TestContext.Current.CancellationToken))!;

        Assert.Equal(off, string.Join(' ', Assert.Single(listing.Units).Tests.Where(test => test.Off).Select(test => test.Name)));
    }

    /// <summary>
    /// It is given everything in one file, which it takes alone or not at all: what its command gives it first, a line
    /// each, then each test by its id, and where its report goes. Its assembly stays on the command where dotnet starts it,
    /// dotnet known by its name as a program's is read (Windows' trailing dots gone).
    /// </summary>
    [Theory]
    [InlineData("./suite", new string[0])]
    [InlineData("dotnet", new[] { "bin/suite.dll" })]
    [InlineData("dotnet.exe.", new[] { "bin/suite.dll" })]
    [InlineData("dotnet", new[] { "exec", "--roll-forward", "Major", "bin/suite.dll" })]
    public void Xunits_own_runner_is_given_one_file(string program, string[] before)
    {
        var tests = Shards.Tests(_temp.Path, program, _ => [.. before, "-trait", "a=b c"], Unasked, "-class");
        var run = Assert.Single(new XunitShards().Give(
            tests,
            new TestListing([], "-result-trx"),
            [new TestUnit("A", [new ListedTest("A.B", "id1"), new ListedTest("A.C", "id2")])],
            Shards.Next(tests)));

        Assert.Equal([.. before, "@@", run.Given], run.Command.Arguments);
        Assert.Equal(
            ["-trait", "a=b c", "-id", "id1", "-id", "id2", "-result-trx", Path.Combine(run.Results, XunitShards.ReportName)],
            File.ReadAllLines(run.Given));
    }

    /// <summary>
    /// On the platform's command line what it reads is read as it reads it: a results directory in any spelling of the
    /// option is its own, and none is added beside it; and what would break its shards in a response file it names is refused.
    /// </summary>
    [Fact]
    public async Task Xunits_executable_on_the_platform_is_read_as_it_reads_its_options()
    {
        var answers = new Answers((command, _) => command.Arguments.Contains("--help")
            ? new ShardAnswer(0, "    --report-xunit-trx\n", string.Empty)
            : new ShardAnswer(0, ShardFixtures.Text("testing-platform", "T.json"), string.Empty));
        var tests = Shards.Tests(_temp.Path, "./suite", results => ["--filter-not-class", "X", "-Results-Directory", results], answers, "--filter-class");
        var listing = (await new XunitShards().ListAsync(tests, TestContext.Current.CancellationToken))!;
        var run = Assert.Single(new XunitShards().Give(tests, listing, [listing.Units[0]], Shards.Next(tests)));

        File.WriteAllText(Path.Combine(_temp.Path, "x.rsp"), "-FILTER-UID 1\n");

        Assert.Equal(["--filter-not-class", "X", "-Results-Directory", run.Results, "@" + run.Given, "--report-xunit-trx"], run.Command.Arguments);
        Assert.Equal(
            "its args give '--filter-uid', which is how each shard is given its tests",
            new XunitShards().Problem(Shards.Tests(_temp.Path, "./suite", _ => ["--filter-class", "A", "@x.rsp"], Unasked, "--filter-class")));
    }

    /// <summary>A results directory the applications read in any spelling of the option is theirs: none of dotnet test's own is added beside it.</summary>
    [Fact]
    public void The_platforms_shard_is_given_no_results_directory_beside_one_its_applications_read()
    {
        var run = Assert.Single(Give(new TestingPlatformShards(), PlatformTests(Unasked, ["--no-build", "--", "-Results-Directory", "R"]), Unit("A", "A.B")));

        Assert.Equal(["test", "--no-build", "--", "-Results-Directory", "R", "@" + run.Given], run.Command.Arguments);
    }

    /// <summary>
    /// On the platform's command line it lists and is given its tests as any of the platform's applications is, and passes
    /// over the code one exits with whose tests are all skipped, which earlier platforms do.
    /// </summary>
    [Fact]
    public async Task Xunits_executable_on_the_platform_is_given_ids()
    {
        var answers = new Answers((command, _) => command.Arguments.Contains("--help")
            ? new ShardAnswer(0, "    --report-xunit-trx\n", string.Empty)
            : new ShardAnswer(0, ShardFixtures.Text("testing-platform", "T.json"), string.Empty));
        var tests = Shards.Tests(_temp.Path, "./suite", results => ["--filter-not-class", "X", "--results-directory", results], answers, "--filter-class");
        var listing = (await new XunitShards().ListAsync(tests, TestContext.Current.CancellationToken))!;
        var run = Assert.Single(new XunitShards().Give(tests, listing, [listing.Units[0]], Shards.Next(tests)));

        Assert.Equal(18, listing.Units.Sum(unit => unit.Tests.Count));
        Assert.Equal("./suite", answers.Asked[0].Program);
        Assert.Equal(["--filter-not-class", "X", "--results-directory", tests.Results, "--list-tests", "json"], answers.Asked[0].Arguments);
        Assert.Equal(["--filter-not-class", "X", "--results-directory", run.Results, "@" + run.Given, "--report-xunit-trx"], run.Command.Arguments);
        Assert.Equal(["--filter-uid", .. listing.Units[0].Tests.Select(test => test.Given)], File.ReadAllLines(run.Given));
        Assert.Equal(new KeyValuePair<string, string>("TESTINGPLATFORM_EXITCODE_IGNORE", "8"), Assert.Single(run.Command.Environment));
    }

    /// <summary>What would break its shards is refused by name before anything is built, on either of its command lines.</summary>
    [Theory]
    [InlineData("-class", "-id|1", "its args give '-id', which is how each shard is given its tests")]
    [InlineData("-class", "-run|x", "its args give '-run', which is how each shard is given its tests")]
    [InlineData("-class", "@@|a.txt", "its args give '@@', which xUnit's runner takes alone, as each shard is given its tests")]
    [InlineData("-class", "-trait|", "its args give an empty argument, or one of several lines, which the file each shard is given cannot hold")]
    [InlineData("-class", "-trx|/elsewhere/r.trx", "its args write a report to '/elsewhere/r.trx', where each shard would write over the others': name it under '{resultsDir}', which is each shard's own")]
    [InlineData("--filter-class", "--filter-uid|1", "its args give '--filter-uid', which is how each shard is given its tests")]
    [InlineData("--filter-class", "--minimum-expected-tests|5", "its args give '--minimum-expected-tests', a count of all the tests, of which each shard runs some")]
    [InlineData("--filter-class", "-Filter-Uid:1", "its args give '--filter-uid', which is how each shard is given its tests")]
    [InlineData("--filter-class", "-MINIMUM-EXPECTED-TESTS|5", "its args give '--minimum-expected-tests', a count of all the tests, of which each shard runs some")]
    public void What_would_break_xunits_shards_is_refused(string filterArg, string args, string problem)
        => Assert.Equal(problem, new XunitShards().Problem(Shards.Tests(_temp.Path, "./suite", _ => args.Split('|'), Unasked, filterArg)));

    /// <summary>
    /// A listing writes none of a shard's reports: where xUnit's own runner, or the platform its executable runs on, writes
    /// one refuses its shards and never its listing; what gives its tests by their ids, or counts them all, refuses both. A
    /// listing of its program starts its own runner with its report taken off with its file.
    /// </summary>
    [Theory]
    [InlineData("-class", "-trx|/elsewhere/r.trx", null)]
    [InlineData("--filter-class", "--report-xunit-trx-filename|/elsewhere/r.trx", null)]
    [InlineData("-class", "-id|1", "its args give '-id', which is how each shard is given its tests")]
    [InlineData("--filter-class", "--minimum-expected-tests|5", "its args give '--minimum-expected-tests', a count of all the tests, of which each shard runs some")]
    public void Where_xunits_report_is_written_refuses_no_listing(string filterArg, string args, string? problem)
    {
        var tests = Shards.Tests(_temp.Path, "./suite", _ => args.Split('|'), Unasked, filterArg);

        Assert.Equal(problem, new XunitShards().ListingProblem(tests));
        Assert.NotNull(new XunitShards().Problem(tests));
        Assert.Equal(
            ["-class", "A", "-noLogo"],
            new XunitShards().Unreported(Shards.Tests(_temp.Path, "./suite", _ => ["-trx", "/elsewhere/r.trx", "-class", "A", "-result-trx", "r.trx", "-noLogo"], Unasked, "-class")).Arguments);
    }

    /// <summary>Every result's test is looked for by its class and method, and by the name alone, as VSTest's logger may write it whole.</summary>
    [Fact]
    public void A_dotnet_result_is_found_by_its_class_and_method()
    {
        Assert.Equal(["A.B", "B"], new VstestShards().ListedAs(new ReportedTest("B", "A", null)));
        Assert.Equal(["A.B"], new XunitShards().ListedAs(new ReportedTest("A.B", null, null)));
    }

    private static Answers Unasked => new((_, _) => throw new InvalidOperationException("Nothing is asked of the runner here."));

    private static IReadOnlyList<Type> Serving(SplitTests tests) => [.. TestShardStrategies.All.Where(strategy => strategy.Matches(tests)).Select(strategy => strategy.GetType())];

    private SplitTests DotnetTests(string start) => Shards.Tests(start, "dotnet", _ => ["test", "x.sln"], Unasked);

    private SplitTests Tests(Answers answers, IReadOnlyList<string>? more = null)
        => Shards.Tests(_temp.Path, "dotnet", _ => ["test", "S2.slnx", "--no-build", .. more ?? []], answers);

    private SplitTests PlatformTests(Answers answers, IReadOnlyList<string> more)
        => Shards.Tests(
            _temp.Path,
            "dotnet",
            results => ["test", .. more.Select(argument => argument == "RESULTS" ? results : argument)],
            answers);

    /// <summary>
    /// VSTest's answers: what it would run - with, beside the file the listing names, what each project says of its
    /// assembly, as the target in that file writes it - and the names it writes of the assembly it is asked about.
    /// </summary>
    /// <param name="listed">What <c>dotnet test</c> lists.</param>
    /// <param name="names">The names it writes of an assembly.</param>
    /// <param name="exit">What <c>dotnet test</c> exits with.</param>
    /// <param name="named">What it exits with where it is asked for names, writing none, where that is not 0.</param>
    /// <param name="says">What an assembly's project says of it but its path and its framework; null where it says nothing.</param>
    /// <param name="also">An assembly a project says that <paramref name="listed"/> does not name.</param>
    /// <param name="shown">What it shows of an assembly it named no test of; null where it fails to.</param>
    private static Answers Vstest(
        string listed,
        Func<string, string> names,
        int exit = 0,
        int named = 0,
        Func<string, string?>? says = null,
        string? also = null,
        string? shown = "")
        => new((command, _) =>
        {
            const string Run = "Test run for ";
            const string Target = "--ListTestsTargetPath:";

            if (command.Arguments[0] == "test")
            {
                var beside = Path.GetDirectoryName(command.Environment[VstestAssembly.Variable])!;
                var run = listed.Split('\n').Where(line => line.StartsWith(Run, StringComparison.Ordinal)).Concat(also is null ? [] : [$"{Run}{also} (x)"]);

                foreach (var (at, line) in run.Index())
                {
                    var framework = line.LastIndexOf(" (", StringComparison.Ordinal);
                    var assembly = line[Run.Length..framework];

                    if ((says is null ? "filter=\n" : says(assembly)) is { } said)
                    {
                        File.WriteAllText(Path.Combine(beside, $"{at}.assembly"), $"path={assembly}\nframework={line[(framework + 2)..^1]}\n{said}");
                    }
                }

                return new ShardAnswer(exit, listed, string.Empty);
            }

            if (named != 0)
            {
                return new ShardAnswer(named, string.Empty, "no such file");
            }

            if (command.Arguments.SingleOrDefault(argument => argument.StartsWith(Target, StringComparison.Ordinal)) is { } target)
            {
                File.WriteAllText(target[Target.Length..], names(command.Arguments[1]));
                return new ShardAnswer(0, string.Empty, string.Empty);
            }

            Assert.Contains("--ListTests", command.Arguments);
            return shown is null ? new ShardAnswer(1, string.Empty, "no such framework") : new ShardAnswer(0, shown, string.Empty);
        });

    /// <summary>The line <c>dotnet test</c> says the first application, and how many tests of it, on.</summary>
    private static string Discovered(int tests) => $"Discovered {tests} tests in assembly - {Work}\\T\\release\\T.dll (net10.0|x64)\n";

    /// <summary>A test as the platform lists it, of a class in namespace <c>N</c>.</summary>
    private static string Test(string id, string type, string method)
        => $$$"""{"uid":"{{{id}}}","displayName":"shown","type":{"namespace":"N","typeName":"{{{type}}}","methodName":"{{{method}}}"}}""";

    /// <summary>The platform's answers: the applications it would run, and what each says of itself.</summary>
    private static Answers Platform(string listed, string? only = null, string? json = null, string help = "    --report-xunit-trx\n    --report-xunit-trx-filename\n")
        => Platform(listed, _ => help, only, json);

    /// <summary>The same, what each says of its options as given.</summary>
    private static Answers Platform(string listed, Func<TestCommand, string> help, string? only = null, string? json = null)
        => new((command, _) =>
        {
            if (command.Arguments[0] == "test")
            {
                return new ShardAnswer(0, only is null ? listed : string.Join('\n', listed.Split('\n').Where(line => !line.Contains("tests in assembly", StringComparison.Ordinal) || line.Contains($@"\{only}.dll", StringComparison.Ordinal))), string.Empty);
            }

            return new ShardAnswer(0, command.Arguments.Contains("--help") ? help(command) : json ?? ShardFixtures.Text("testing-platform", Path.GetFileNameWithoutExtension(command.Arguments[0].Replace('\\', '/')) + ".json"), string.Empty);
        });

    private static IReadOnlyList<ShardRun> Give(ITestShardStrategy strategy, SplitTests tests, params TestUnit[] units)
        => strategy.Give(tests, new TestListing(units, "--filter-uid"), units, Shards.Next(tests));

    private static TestUnit Unit(string name, params string[] tests) => new(name, [.. tests.Select(test => new ListedTest(test, test))]);

    private static string Filter(ShardRun run) => run.Command.Arguments[run.Command.Arguments.ToList().IndexOf("--filter") + 1];

    private static List<ReportedTest> Reported(params string[] below)
    {
        var tests = new List<ReportedTest>();

        Assert.Null(ResultFiles.ReadTests(() => File.OpenRead(ShardFixtures.PathOf(below)), tests.Add));
        return tests;
    }
}
