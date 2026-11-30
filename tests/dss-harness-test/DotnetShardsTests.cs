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
    [InlineData("pytest", "-k", false)]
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
    /// VSTest's tests are listed by their fully qualified names, from the assemblies <c>dotnet test</c> says it would run:
    /// its own listing shows a test by a name that may not say its class. A unit is a class, over every assembly it is in.
    /// </summary>
    [Theory]
    [InlineData("10")]
    [InlineData("11")]
    public async Task Vstests_classes_are_listed_by_the_assemblies_dotnet_test_runs(string sdk)
    {
        var answers = Vstest(ShardFixtures.Text("vstest", $"list-tests-sdk-{sdk}.txt"), ShardFixtures.Text("vstest", "names.txt"));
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

        // Asked of every assembly with what chooses its tests: the filter as MSBuild reads it, the settings, and what is after --.
        Assert.Equal(
            [
                "vstest", $@"{Work}\T\release\T.dll", $@"{Work}\U\release\U.dll", "--ListFullyQualifiedTests",
                $"--ListTestsTargetPath:{Path.Combine(tests.Results, "names-1.txt")}",
                "--TestCaseFilter:Category!=slow;net", "--Settings:my.runsettings", "--", "xUnit.MaxParallelThreads=2",
            ],
            answers.Asked[1].Arguments);
        Assert.Equal(2, answers.Asked.Count);
    }

    /// <summary>
    /// A listing that names no assembly says nothing of the leg's tests - <c>dotnet test</c> exits 0 over a directory
    /// nothing was built in - and is refused, never read as no tests. So are a failed listing, one that named none of the
    /// tests it showed, and one that names more tests than would run.
    /// </summary>
    [Theory]
    [InlineData(0, "", "", 0, "dotnet test --list-tests named no test assembly, so nothing says the leg's build is there")]
    [InlineData(1, "boom", "", 0, "dotnet test --list-tests failed: it exited 1: boom")]
    [InlineData(0, "Test run for a.dll (x)\n    A.B.C\n", "", 1, "dotnet vstest could not name the tests of a.dll: it exited 1: no such file")]
    [InlineData(0, "Test run for a.dll (x)\n    A.B.C\n", "", 0, "dotnet vstest named none of the 1 test(s) dotnet test lists")]
    [InlineData(
        0,
        "Test run for a.dll (x)\n    A.B.C\n",
        "A.B.C\nA.B.D\n",
        0,
        "dotnet test would run 1 test(s), and dotnet vstest named 2: a project sets what chooses its tests - a RunSettingsFilePath, say - "
            + "where the listing does not read it. Give it in the invocation, as a filter or with --settings")]
    public async Task A_vstest_listing_that_says_nothing_certain_is_refused(int exit, string listed, string names, int named, string why)
    {
        var tests = Tests(Vstest(listed, names, exit, named));
        var refused = await Assert.ThrowsAsync<HarnessException>(() => new VstestShards().ListAsync(tests, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.CommandFailed, refused.ExitCode);
        Assert.Equal($"{why}. No test was run.", refused.Message);
    }

    /// <summary>
    /// VSTest runs the assemblies of one framework at a time and passes over those of another, so it is asked for the names
    /// of each framework's apart, and every one is listed.
    /// </summary>
    [Fact]
    public async Task Each_frameworks_assemblies_are_asked_apart()
    {
        var answers = Vstest(
            "Test run for new/a.dll (.NETCoreApp,Version=v10.0)\n    1\nTest run for old/a.dll (.NETCoreApp,Version=v8.0)\n    2\n"
            + "Test run for new/b.dll (.NETCoreApp,Version=v10.0)\n    3\n",
            command => command.Arguments[1] == "new/a.dll" ? "New.One\nNew.Two\n" : "Old.One\n");
        var listing = (await new VstestShards().ListAsync(Tests(answers), TestContext.Current.CancellationToken))!;

        Assert.Equal(
            [["new/a.dll", "new/b.dll"], ["old/a.dll"]],
            answers.Asked.Skip(1).Select(command => command.Arguments.Skip(1).TakeWhile(argument => argument.EndsWith(".dll", StringComparison.Ordinal))));
        Assert.Equal(["New.One", "New.Two", "Old.One"], listing.Units.SelectMany(unit => unit.Tests).Select(test => test.Name));
    }

    /// <summary>A selection that chooses nothing of an assembly that is there is a listing of no units, not a refusal.</summary>
    [Fact]
    public async Task A_vstest_selection_of_nothing_lists_nothing()
        => Assert.Empty((await new VstestShards().ListAsync(Tests(Vstest("Test run for a.dll (x)\nNo test matches\n", "")), TestContext.Current.CancellationToken))!.Units);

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

    /// <summary>
    /// VSTest reads a name whatever its case, so classes that differ by case alone are dealt together, and each name is
    /// given once: in two shards, or twice in one, each test would run twice.
    /// </summary>
    [Fact]
    public async Task Vstest_names_that_differ_by_case_alone_run_together_and_once()
    {
        var tests = Tests(Vstest("Test run for a.dll (x)\n    1\n    2\n    3\n", "A.Case.One\nA.case.one\nA.Other.One\n"));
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
    public void A_class_is_read_from_a_name_that_holds_arguments(string name, string expected) => Assert.Equal(expected, VstestShards.ClassOf(name));

    /// <summary>What would have shards build, or write over each other's results, is refused by name before anything is built.</summary>
    [Theory]
    [InlineData("x.sln", "its dotnet test builds before it tests, and each shard would build beside the others: give it --no-build, as every invocation that tests the leg's build is")]
    [InlineData("--no-build|--results-directory|/elsewhere", "its args write the report every shard is read by to '/elsewhere', where each would write over the others': name it under '{resultsDir}', which is each shard's own")]
    [InlineData("--no-build|-l:trx|--results-directory=/elsewhere", "its args write the report every shard is read by to '/elsewhere', where each would write over the others': name it under '{resultsDir}', which is each shard's own")]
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
        var two = Tests(Vstest("Test run for a.dll (x)\nTest run for b.dll (x)\n    1\n", "A.B.C\n"), args);
        var one = Tests(Vstest("Test run for a.dll (x)\n    1\n", "A.B.C\n"), args);
        var refused = await Assert.ThrowsAsync<HarnessException>(() => new VstestShards().ListAsync(two, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.ConfigInvalid, refused.ExitCode);
        Assert.Equal(
            "The leg's tests are in 2 assemblies, and its args have each write its TRX to 'r.trx', over the one before it, so nothing "
            + "would say which tests a shard ran. No test was run. Leave the file's name out, and each writes one of its own.",
            refused.Message);
        Assert.Single((await new VstestShards().ListAsync(one, TestContext.Current.CancellationToken))!.Units);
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
        Assert.Equal("--report-xunit-trx", listing.About);
        Assert.Equal(["--config-file=my.json", "--max-parallel-test-modules", "2", "--list-tests", "--", "--filter-not-class", "X"], answers.Asked[0].Arguments.TakeLast(7));

        string[] given = ["--filter-trait", "a=b", "c=d", "--config-file=my.json", "--filter-not-class", "X"];

        Assert.Equal(
            [[.. given, "--list-tests", "json"], ["--help"], [.. given, "--list-tests", "json"], ["--help"]],
            answers.Asked.Skip(1).Select(command => command.Arguments.Skip(1)));
        Assert.All(answers.Asked.Skip(1), command => Assert.Equal("dotnet", command.Program));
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
        var all = Platform(ShardFixtures.Text("testing-platform", "list-tests-sdk-10.txt"));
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
    /// An xUnit v3 application on a platform that cannot list as JSON lists through its own runner, theories' rows as the
    /// platform runs them - the ids are then the platform's own - and only what the platform's own listing chooses.
    /// </summary>
    [Fact]
    public async Task An_xunit_application_on_an_older_platform_lists_through_its_own_runner()
    {
        var all = (await OlderAsync("version-1-list.txt"))!;
        var chosen = (await OlderAsync("version-1-list-filtered.txt"))!;

        Assert.Equal(18, all.Units.Sum(unit => unit.Tests.Count));
        Assert.Equal(DeclaredInT, all.Units.SelectMany(unit => unit.Tests).Select(test => test.Name).Distinct().Order(StringComparer.Ordinal));
        Assert.Equal(["Alpha.Plain", "Alpha.Rows"], chosen.Units.Select(unit => unit.Name).Order(StringComparer.Ordinal));
        Assert.Equal([2, 4], chosen.Units.OrderBy(unit => unit.Name, StringComparer.Ordinal).Select(unit => unit.Tests.Count));
    }

    /// <summary>
    /// Everything read of what an application says in a person's words is asked for in English: on a machine of another
    /// language its summary is in that one - measured, in Portuguese - and nothing would be found of it.
    /// </summary>
    [Fact]
    public async Task What_an_older_application_says_is_asked_for_in_english()
    {
        var answers = Older(ShardFixtures.Text("testing-platform", "version-1-list.txt"), ShardFixtures.Text("testing-platform", "version-1-automated-list.json"));

        await new TestingPlatformShards().ListAsync(PlatformTests(answers, ["--no-build"]), TestContext.Current.CancellationToken);

        Assert.All(answers.Asked, command => Assert.Equal("en", command.Environment.GetValueOrDefault("DOTNET_CLI_UI_LANGUAGE")));

        // Each row of a theory, whose id is then the platform's own: without that it lists a theory once, by another.
        Assert.Equal(["-automated", "-list", "full", "-preEnumerateTheories"], answers.Asked[2].Arguments.Skip(1));
    }

    /// <summary>
    /// Where that choice cannot be told - one shown name of several tests, only some of them chosen; a name its own runner
    /// does not know; fewer names than it says it found - nothing is guessed.
    /// </summary>
    [Theory]
    [InlineData("\n  same\n\nTest discovery summary: found 1 test(s) - a.dll\n", "it shows 2 tests as 'same' and chooses 1 of them")]
    [InlineData("\n  other\n\nTest discovery summary: found 1 test(s) - a.dll\n", "it shows a test as 'other', which its own runner lists none by")]
    [InlineData("\n  same\n  same\n\nTest discovery summary: found 3 test(s) - a.dll\n", "it says it found 3 tests and shows 2")]
    [InlineData("\n  same\n", "it does not say how many tests it found")]
    public async Task An_older_platforms_choice_that_cannot_be_told_is_refused(string listed, string why)
    {
        const string own = """
            [{"DisplayName":"same","ID":"1","Class":"A","Method":"M"},{"DisplayName":"same","ID":"2","Class":"B","Method":"M"}]
            """;
        var tests = PlatformTests(Older(listed, own), ["--no-build"]);
        var refused = await Assert.ThrowsAsync<HarnessException>(() => new TestingPlatformShards().ListAsync(tests, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal(
            $"The tests of '{Work}\\T\\release\\T.dll' could not be told apart by what each runs as: {why}. No test was run. "
            + "Microsoft.Testing.Platform 2.5.1 lists them as JSON, which says it.",
            refused.Message);
    }

    /// <summary>An application that lists neither way is refused with what it said, and one that names no class with that.</summary>
    [Fact]
    public async Task An_application_that_cannot_say_its_classes_is_refused()
    {
        var neither = PlatformTests(Older("", "not json"), ["--no-build"]);
        var refused = await Assert.ThrowsAsync<HarnessException>(() => new TestingPlatformShards().ListAsync(neither, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal(
            $"'{Work}\\T\\release\\T.dll' cannot list its tests as JSON, which says the class each is of: it exited 5: Option '--list-tests' from "
            + "provider 'Platform command line provider' (UID: PlatformCommandLineProvider) expects no arguments. No test was run. "
            + "Microsoft.Testing.Platform 2.5.1 can, and so can an xUnit v3 application's own runner.",
            refused.Message);

        var classless = PlatformTests(
            Platform(ShardFixtures.Text("testing-platform", "list-tests-sdk-10.txt"), json: """{"schemaVersion":1,"tests":[{"uid":"1","displayName":"shown"}]}"""),
            ["--no-build"]);
        refused = await Assert.ThrowsAsync<HarnessException>(() => new TestingPlatformShards().ListAsync(classless, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal(
            $"'{Work}\\T\\release\\T.dll' does not say the class its test 'shown' is of, which its tests are split by. No test was run.",
            refused.Message);
    }

    /// <summary>
    /// Applications that can write no report every one of them writes alike are refused, saying what would; one a command
    /// already asks for is the report, and no application is asked what it can write.
    /// </summary>
    [Fact]
    public async Task Applications_need_a_report_they_all_write()
    {
        var listed = ShardFixtures.Text("testing-platform", "list-tests-sdk-10.txt");
        var none = PlatformTests(Platform(listed, help: "    --filter-uid\n"), ["--no-build"]);
        var refused = await Assert.ThrowsAsync<HarnessException>(() => new TestingPlatformShards().ListAsync(none, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal(
            "The leg's test applications write no report of each test that every one of them writes alike - --report-xunit-trx, which "
            + "xUnit v3 writes, or --report-trx - so nothing would say which tests a shard ran. No test was run. Add the "
            + "Microsoft.Testing.Extensions.TrxReport package to each of them.",
            refused.Message);

        var extension = await new TestingPlatformShards().ListAsync(
            PlatformTests(Platform(listed, help: "    --report-trx\n    --report-trx-filename\n"), ["--no-build"]),
            TestContext.Current.CancellationToken);
        var asked = Platform(listed);
        var own = await new TestingPlatformShards().ListAsync(PlatformTests(asked, ["--no-build", "--", "--report-trx"]), TestContext.Current.CancellationToken);

        var mixed = await new TestingPlatformShards().ListAsync(
            PlatformTests(
                Platform(listed, command => command.Arguments[0].EndsWith("T.dll", StringComparison.Ordinal) ? "    --report-xunit-trx\n    --report-trx\n" : "    --report-trx\n"),
                ["--no-build"]),
            TestContext.Current.CancellationToken);

        Assert.Equal(("--report-trx", "--report-trx"), (extension!.About, mixed!.About));
        Assert.Null(own!.About);
        Assert.DoesNotContain(asked.Asked, command => command.Arguments.Contains("--help"));
    }

    /// <summary>
    /// The platform is given its tests by their ids, in a file after <c>--</c>, where <c>dotnet test</c> hands it on as it
    /// is - before it, it writes the file's lines on each application's command line - so one run holds them all, beside
    /// whatever else chooses tests. A project given none of them ends 8, which is no failure of the shard's.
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
            new TestListing([], "--report-xunit-trx"),
            [new TestUnit("A", [.. ids.Select(id => new ListedTest("A.B", id))])],
            Shards.Next(tests)));
        var after = run.Command.Arguments.SkipWhile(argument => argument != "--").ToList();

        Assert.Equal(["--results-directory", run.Results], run.Command.Arguments.TakeWhile(argument => argument != "--").TakeLast(2));
        Assert.Equal([.. args.SkipWhile(argument => argument != "--"), "@" + run.Given, "--report-xunit-trx"], after);
        Assert.Equal(["--filter-uid", .. ids], File.ReadAllLines(run.Given));

        // The variable is read in place of the option, never beside it, so it carries every code either would have.
        Assert.Equal(environment.Length == 0 ? "8" : "2;9;8", run.Command.Environment["TESTINGPLATFORM_EXITCODE_IGNORE"]);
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
    [InlineData("--no-build|--minimum-expected-tests=5", "its args give '--minimum-expected-tests', a count of all the tests, of which each shard runs some")]
    [InlineData("--no-build|--|--results-directory|/elsewhere", "its args write the report every shard is read by to '/elsewhere', where each would write over the others': name it under '{resultsDir}', which is each shard's own")]
    public void What_would_break_the_platforms_shards_is_refused(string args, string problem)
        => Assert.Equal(problem, new TestingPlatformShards().Problem(PlatformTests(Unasked, args.Split('|'))));

    /// <summary>A TRX of one name is refused over several applications, each of which writes it over the one before without a word.</summary>
    [Fact]
    public async Task A_platform_trx_of_one_name_is_refused_over_several_applications()
    {
        var tests = PlatformTests(
            Platform(ShardFixtures.Text("testing-platform", "list-tests-sdk-10.txt")),
            ["--no-build", "--report-xunit-trx", "--report-xunit-trx-filename", "r.trx"]);
        var refused = await Assert.ThrowsAsync<HarnessException>(() => new TestingPlatformShards().ListAsync(tests, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.ConfigInvalid, refused.ExitCode);
        Assert.StartsWith("The leg's tests are in 2 assemblies, and its args have each write its TRX to 'r.trx', ", refused.Message, StringComparison.Ordinal);
    }

    // ---- xUnit v3's own executable.

    /// <summary>xUnit's own runner lists as JSON what its arguments choose, in every version of it measured.</summary>
    [Theory]
    [InlineData("3.2.2")]
    [InlineData("4.0.2")]
    public async Task Xunits_own_runner_lists_its_classes(string version)
    {
        var answers = new Answers((command, _) => command.Arguments.Contains("-assemblyInfo")
            ? new ShardAnswer(0, $$"""{"core-framework":"{{version}}"}""", string.Empty)
            : new ShardAnswer(0, ShardFixtures.Text("xunit-v3", $"list-{version}.json"), string.Empty));
        var listing = (await new XunitShards().ListAsync(
            Shards.Tests(_temp.Path, "./suite", _ => ["-class-", "X"], answers, "-class"),
            TestContext.Current.CancellationToken))!;

        Assert.Equal(DeclaredInT, listing.Units.SelectMany(unit => unit.Tests).Select(test => test.Name).Order(StringComparer.Ordinal));
        Assert.Equal(version[0] == '3' ? "-trx" : "-result-trx", listing.About);
        Assert.Equal([["-class-", "X", "-list", "full/json"], ["-assemblyInfo"]], answers.Asked.Select(command => command.Arguments));
    }

    /// <summary>
    /// It is given everything in one file, which it takes alone or not at all: what its command gives it first, a line
    /// each, then each test by its id, and where its report goes.
    /// </summary>
    [Theory]
    [InlineData("./suite", new string[0])]
    [InlineData("dotnet", new[] { "bin/suite.dll" })]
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

    /// <summary>On the platform's command line it lists and is given its tests as any of the platform's applications is, and needs no exit code ignored.</summary>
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
        Assert.Empty(run.Command.Environment);
    }

    /// <summary>What would break its shards is refused by name before anything is built, on either of its command lines.</summary>
    [Theory]
    [InlineData("-class", "-id|1", "its args give '-id', which is how each shard is given its tests")]
    [InlineData("-class", "-run|x", "its args give '-run', which is how each shard is given its tests")]
    [InlineData("-class", "@@|a.txt", "its args give '@@', which xUnit's runner takes alone, as each shard is given its tests")]
    [InlineData("-class", "-trait|", "its args give an empty argument, or one of several lines, which the file each shard is given cannot hold")]
    [InlineData("-class", "-trx|/elsewhere/r.trx", "its args write the report every shard is read by to '/elsewhere/r.trx', where each would write over the others': name it under '{resultsDir}', which is each shard's own")]
    [InlineData("--filter-class", "--filter-uid|1", "its args give '--filter-uid', which is how each shard is given its tests")]
    [InlineData("--filter-class", "--minimum-expected-tests|5", "its args give '--minimum-expected-tests', a count of all the tests, of which each shard runs some")]
    public void What_would_break_xunits_shards_is_refused(string filterArg, string args, string problem)
        => Assert.Equal(problem, new XunitShards().Problem(Shards.Tests(_temp.Path, "./suite", _ => args.Split('|'), Unasked, filterArg)));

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

    /// <summary>VSTest's two answers: what it would run, and the names it writes to the file it is given.</summary>
    private static Answers Vstest(string listed, string names, int exit = 0, int named = 0) => Vstest(listed, _ => names, exit, named);

    /// <summary>The same, the names those of the assemblies it is asked about.</summary>
    private static Answers Vstest(string listed, Func<TestCommand, string> names, int exit = 0, int named = 0)
        => new((command, _) =>
        {
            if (command.Arguments[0] == "test")
            {
                return new ShardAnswer(exit, listed, string.Empty);
            }

            if (named != 0)
            {
                return new ShardAnswer(named, string.Empty, "no such file");
            }

            File.WriteAllText(command.Arguments.Single(argument => argument.StartsWith("--ListTestsTargetPath:", StringComparison.Ordinal))["--ListTestsTargetPath:".Length..], names(command));
            return new ShardAnswer(0, string.Empty, string.Empty);
        });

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

    /// <summary>An application whose platform cannot list as JSON: what it refuses it with, its own listing, and its runner's.</summary>
    private static Answers Older(string listed, string own)
        => new((command, _) => command.Arguments[0] == "test"
            ? new ShardAnswer(0, $"Discovered 1 tests in assembly - {Work}\\T\\release\\T.dll (net10.0|x64)\n", string.Empty)
            : command.Arguments.Contains("json") ? new ShardAnswer(5, ShardFixtures.Text("testing-platform", "version-1-refuses-json.txt"), string.Empty)
            : command.Arguments.Contains("-automated") ? new ShardAnswer(0, own, string.Empty)
            : command.Arguments.Contains("--help") ? new ShardAnswer(0, "    --report-xunit-trx\n", string.Empty)
            : new ShardAnswer(0, listed, string.Empty));

    private Task<TestListing?> OlderAsync(string listed)
        => new TestingPlatformShards().ListAsync(
            PlatformTests(Older(ShardFixtures.Text("testing-platform", listed), ShardFixtures.Text("testing-platform", "version-1-automated-list.json")), ["--no-build"]),
            TestContext.Current.CancellationToken);

    private static IReadOnlyList<ShardRun> Give(ITestShardStrategy strategy, SplitTests tests, params TestUnit[] units)
        => strategy.Give(tests, new TestListing(units), units, Shards.Next(tests));

    private static TestUnit Unit(string name, params string[] tests) => new(name, [.. tests.Select(test => new ListedTest(test, test))]);

    private static string Filter(ShardRun run) => run.Command.Arguments[run.Command.Arguments.ToList().IndexOf("--filter") + 1];

    private static List<ReportedTest> Reported(params string[] below)
    {
        var tests = new List<ReportedTest>();

        Assert.Null(ResultFiles.ReadTests(() => File.OpenRead(ShardFixtures.PathOf(below)), tests.Add));
        return tests;
    }
}
