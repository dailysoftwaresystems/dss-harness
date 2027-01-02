using System.Text.RegularExpressions;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// A leg whose <c>dotnet test</c> names what its leg's build is given and runs in shards: what has MSBuild say what each
/// process ran is said into a record of that process's own, and the leg is held to what they ran together.
/// </summary>
public sealed partial class TestServiceTests
{
    /// <summary>
    /// A split dotnet test passes where its shards ran between them every test project the build made - each its own
    /// alone, which covers nothing by itself: what a shard's command line gives that can leave tests out is the harness's
    /// own selection of its tests - VSTest's filter, which the shard's args say, and on Microsoft.Testing.Platform the
    /// arguments its application is started with, which no arg of the leg's names, and which its record says word by word,
    /// as the witness judges them - and is never a property the leg's args do not say. A filter of the leg's own is said by
    /// its args in every process, the listing's among them, as it is of a run that is not split.
    /// </summary>
    /// <param name="gives">What each shard's record says its command line gave its tests.</param>
    /// <param name="selection">The option each shard's command is given to choose its tests.</param>
    /// <param name="legFilters">Whether the leg's own args filter its tests, which every record then says of its command line.</param>
    [Theory]
    [InlineData("VSTestTestCaseFilter", "--filter", false)]
    [InlineData(PlatformArguments, "--filter-uid", false)]
    [InlineData("VSTestTestCaseFilter", "--filter", true)]
    public async Task ASplitDotnetTest_WhoseShardsChooseTheirOwnTests_Passes(string gives, string selection, bool legFilters)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var kit = ASplitDotnet(temp, factory, unit => [(unit == "T" ? "T.dll" : "U.dll", gives)], legFilters ? gives : null, selection);

        var result = await kit.RunAsync(new Filtering(selection, Units("T", "U")), new ShardSplit(2), legFilters);

        Assert.Equal((LegVerdict.Passed, string.Empty), (result.Verdict.Verdict, result.Verdict.Detail));
        Assert.Equal(["T.One", "U.One"], kit.Runner.Reports.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The strategy that serves a dotnet test is told, of a part that failed naming red tests - a shard, or the leg's one
    /// process - the test applications that part's process started, each with what it registers and is given as MSBuild said
    /// it as that process was about to start it, and the variables its applications start with, the host's among them.
    /// </summary>
    /// <param name="split">Whether the leg runs in shards.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADotnetTestsStrategy_IsToldWhichApplicationsAFailedPartStarted_AndWhatEachRegistersAndIsGiven(bool split)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var kit = ASplitDotnet(
            temp,
            factory,
            unit => [(unit == "T" ? "T.dll" : "U.dll", PlatformArguments)],
            selection: "--filter-uid",
            hooks: "generated Microsoft.Testing.Platform.MSBuild.TestingPlatformBuilderHook");
        var strategy = new Filtering("--filter-uid", Units("T", "U"));

        kit.Runner.Fails = test => test == "T.One";
        kit.Runner.WholeReport = split ? null : Path.Combine(ResultsDirectory(temp), "junit.xml");

        var result = await kit.RunAsync(
            strategy,
            split ? new ShardSplit(2) : null,
            host: new Dictionary<string, string> { ["SAID_BY_HOST"] = "yes" },
            results: split ? null : ["{resultsDir}/junit.xml"]);
        var ended = Assert.Single(strategy.Ended);

        string[] started = split
            ? [$"{Output(temp, "T.dll")}: Microsoft.Testing.Platform.MSBuild.TestingPlatformBuilderHook"]
            : [$"{Output(temp, "T.dll")}: Microsoft.Testing.Platform.MSBuild.TestingPlatformBuilderHook", $"{Output(temp, "U.dll")}: Microsoft.Testing.Platform.MSBuild.TestingPlatformBuilderHook"];

        Assert.Equal(LegVerdict.Failed, result.Verdict.Verdict);
        Assert.Equal(
            started,
            ended.Started!.OrderBy(application => application.Key, StringComparer.Ordinal).Select(application => $"{application.Key}: {string.Join(' ', application.Value!.Extensions!)}"));
        Assert.Equal("yes", ended.Variables["SAID_BY_HOST"]);
    }

    /// <summary>
    /// A split dotnet test on Microsoft.Testing.Platform runs each shard's applications one at a time where the configuration
    /// file beside one the leg's build made turns xUnit v3's own report on, as a run of them whole does: MSBuild said which
    /// applications the build made, and what each reads beside it is read as each shard is started. Where none does, a
    /// shard is given nothing of it.
    /// </summary>
    /// <param name="configured">Whether the file beside <c>U.dll</c> turns the report on.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASplitDotnetTest_WhoseApplicationsConfigurationAsksForXunitsReport_RunsEachShardsOneAtATime(bool configured)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var kit = ASplitDotnet(temp, factory, unit => [(unit == "T" ? "T.dll" : "U.dll", PlatformArguments)], selection: "--filter-uid");

        temp.WriteFile("global.json", """{ "test": { "runner": "Microsoft.Testing.Platform" } }""");
        File.WriteAllText(Output(temp, "U.testconfig.json"), $$"""{ "commandLineOptions": { "report-xunit-trx": {{(configured ? "true" : "false")}} } }""");

        _ = await kit.RunAsync(new Filtering("--filter-uid", Units("T", "U")), new ShardSplit(2));

        Assert.Equal(
            [configured, configured],
            kit.Runner.ShardCommands.Select(arguments => DotnetOptions.Values(DotnetOptions.Parts(arguments).Own, DotnetTest.ParallelApplicationsOption).SequenceEqual(["1"])));
    }

    /// <summary>
    /// A split dotnet test whose project names one file for a report in what MSBuild hands its test applications, which the
    /// applications of each shard write in that shard's own results directory, each over the one before it: where the
    /// shard's strategy reads that file, the tests prove nothing, naming the project, the property and each shard's file;
    /// where it reads none of it, it is said on the leg's line. What the leg's args give is held to it too: no shard was held
    /// to it before it started.
    /// </summary>
    /// <param name="handed">What the project's TestingPlatformCommandLineArguments give after each shard's own selection.</param>
    /// <param name="read">Whether the strategy reads the file: it reads each shard's every *.xml.</param>
    [Theory]
    [InlineData("--report-trx-filename=r.xml", true)]
    [InlineData("--report-trx-filename=r.trx", false)]
    public async Task ASplitDotnetTest_WhoseProjectNamesOneReportFile_IsHeldInEachShard(string handed, bool read)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var kit = ASplitDotnet(temp, factory, _ => [("T.dll", PlatformArguments), ("U.dll", PlatformArguments)], selection: "--filter-uid", handed: handed);

        var result = await kit.RunAsync(new Filtering("--filter-uid", Units("T", "U")), new ShardSplit(2), after: ["--results-directory", "{resultsDir}"]);
        var file = handed[(handed.IndexOf('=', StringComparison.Ordinal) + 1)..];
        var each = $"2 test applications each wrote their report to '{Regex.Escape(ResultsDirectory(temp))}[^']*{Regex.Escape(file)}', as "
            + $"'--report-trx-filename' in the TestingPlatformCommandLineArguments of '{Regex.Escape(Path.GetFullPath("/tree/App.csproj"))}' names it, over the "
            + "one before it";
        var noted = factory.StandardError.ToString();

        Assert.Equal(read ? LegVerdict.Unwitnessed : LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Equal(
            read ? 2 : 0,
            Regex.Count(
                result.Verdict.Detail,
                $"{each}, and the leg's results are read from that file, which says one application's tests alone; {Regex.Escape(DotnetTest.OwnReportFiles)}"));
        Assert.Equal(read ? 0 : 2, Regex.Count(noted, $"{each}: one of them is left there"));
    }

    /// <summary>
    /// Shards that between them ran nothing of a test project the leg's build made prove nothing, though each passed: the
    /// listing alone shows what there was, and the shards together are held to it.
    /// </summary>
    [Fact]
    public async Task ASplitDotnetTest_WhoseShardsTogetherMissAMadeTestProject_IsUnwitnessed()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var kit = ASplitDotnet(temp, factory, _ => [("T.dll", "VSTestTestCaseFilter")]);

        var result = await kit.RunAsync(new Filtering("--filter", Units("T", "U")), new ShardSplit(2));

        Assert.Equal(
            (LegVerdict.Unwitnessed, $"its tests passed, and prove nothing of this leg: dotnet test ran nothing of {Output(temp, "U.dll")}, which the leg's build "
                + "made as a test project: one of its options, or a variable or a response file that only one of the two reads, leaves it out; to run fewer tests, "
                + "filter them, name one --framework, or have the leg build a solution filter or a project that holds no others"),
            (result.Verdict.Verdict, result.Verdict.Detail));
    }

    /// <summary>
    /// What an earlier run left in a record is never read: each record is readied as its first process is started, so a
    /// stale word of an assembly the build did not make says nothing of this run.
    /// </summary>
    [Fact]
    public async Task ARecordOfAnEarlierRun_IsNotReadOfThisOne()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var kit = ASplitDotnet(temp, factory, unit => [(unit == "T" ? "T.dll" : "U.dll", "VSTestTestCaseFilter")]);
        var elsewhere = Output(temp, "Elsewhere.dll");

        // What an earlier run left in the record of the listing and of each shard: that it ran an assembly this build did not make.
        foreach (var phase in new[] { ShardedTests.Listing, "s1of2", "s2of2" })
        {
            MSBuildWords.Say(MSBuildWords.In(Output(temp), MSBuildWitness.TestedArgument(Built.Project, $"test.{phase}")), Path.GetFullPath("/tree/App.csproj"), elsewhere);
        }

        var result = await kit.RunAsync(new Filtering("--filter", Units("T", "U")), new ShardSplit(2));

        Assert.Equal((LegVerdict.Passed, string.Empty), (result.Verdict.Verdict, result.Verdict.Detail));
    }

    /// <summary>
    /// A record is readied as its first process is started and never again: what a second process is started into it, the
    /// first said stays. A listing asked twice, once of each of two assemblies, names both.
    /// </summary>
    [Fact]
    public async Task ARecordIsReadiedOnce_BeforeItsFirstProcess_NotBeforeItsSecond()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var kit = ASplitDotnet(temp, factory, unit => [(unit == "T" ? "T.dll" : "U.dll", "VSTestTestCaseFilter")], asks: 2);

        var result = await kit.RunAsync(new Filtering("--filter", Units("T", "U"), asks: 2), new ShardSplit(2));

        Assert.Equal((LegVerdict.Passed, string.Empty), (result.Verdict.Verdict, result.Verdict.Detail));
        Assert.Equal(2, kit.Runner.Asked);
    }

    /// <summary>
    /// One shard of a matrix, run alone, covers nothing of what the build made: the other shards run elsewhere. Only the
    /// listing is held to it, and the leg passes where the listing named every test project.
    /// </summary>
    [Fact]
    public async Task AShardRunAlone_IsHeldToNothingOfCoverage_TheListingAloneIs()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var kit = ASplitDotnet(temp, factory, _ => [("T.dll", "VSTestTestCaseFilter")]);

        var result = await kit.RunAsync(new Filtering("--filter", Units("T", "U")), new ShardSplit(2, Shard: 1));

        Assert.Equal((LegVerdict.Passed, string.Empty), (result.Verdict.Verdict, result.Verdict.Detail));
        Assert.Single(result.Entry.Shards!.Ran);
    }

    /// <summary>
    /// Only one of this project's own records, below the witness's directory, is readied: a path of a person's own, or
    /// another project's record in the same build directory, named as the tested record by an arg of the leg's, is never
    /// touched. The last given is the one MSBuild obeys and the one read: named after what the build is given, it is where
    /// dotnet test says what it ran, which is nowhere of the witness's, so the leg proves nothing - it ran nothing, as far
    /// as the witness knows, of what the build made; named before it, the harness's own stands, and the leg passes as any
    /// other.
    /// </summary>
    /// <param name="last">Whether the arg comes after what the leg's build is given.</param>
    /// <param name="another">Whether it names another project's record rather than a path of a person's own.</param>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task ARecordThatIsNotThisProjects_NamedAsTheTestedRecord_IsNeverTouched(bool last, bool another)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var kit = ASplitDotnet(temp, factory, unit => [(unit == "T" ? "T.dll" : "U.dll", "VSTestTestCaseFilter")]);

        // Another project's record, as its build in the same build directory keeps one with what it said of its tests; or a
        // path of a person's own under the leg's tree, with a file of theirs in it.
        string named;
        string[] kept;

        if (another)
        {
            named = MSBuildWitness.TestedArgument(Path.GetFullPath("/tree/Other.csproj"), "test");

            var record = MSBuildWords.In(Output(temp), named);

            MSBuildWords.Say(record, Path.GetFullPath("/tree/Other.csproj"), Output(temp, "Other.dll"));
            kept = Directory.GetFiles(record);
        }
        else
        {
            temp.WriteFile(Path.Combine("theirs", "kept"), "the person's own");
            named = $"-p:DssHarnessTested={TempDirectory.InTemplate(temp.Combine("theirs"))}";
            kept = [temp.Combine("theirs", "kept")];
        }

        Assert.NotEmpty(kept);

        var result = await kit.RunAsync(
            new Filtering("--filter", Units("T", "U")),
            new ShardSplit(2),
            before: last ? null : new[] { named },
            after: last ? new[] { named } : null);

        Assert.Equal(
            last
                ? (LegVerdict.Unwitnessed, $"its tests passed, and prove nothing of this leg: dotnet test ran nothing of {Output(temp, "T.dll")}, {Output(temp, "U.dll")}, "
                    + "which the leg's build made as a test project: one of its options, or a variable or a response file that only one of the two reads, leaves it out; "
                    + "to run fewer tests, filter them, name one --framework, or have the leg build a solution filter or a project that holds no others")
                : (LegVerdict.Passed, string.Empty),
            (result.Verdict.Verdict, result.Verdict.Detail));
        Assert.All(kept, file => Assert.True(File.Exists(file), file));
    }

    /// <summary>
    /// A record is named by a bare name under this project's records, never one that climbs out of them: a name that
    /// would, given as the tested record by an arg of the leg's, names none, and what it would climb to - the build's own
    /// record, or the project's records as a whole - is never touched.
    /// </summary>
    /// <param name="climb">How the name ends after this project's records, where it would climb to.</param>
    [Theory]
    [InlineData("../made")]
    [InlineData("..")]
    public async Task ARecordNameThatClimbsOutOfTheLegsRecords_IsNeverTouched(string climb)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var kit = ASplitDotnet(temp, factory, unit => [(unit == "T" ? "T.dll" : "U.dll", "VSTestTestCaseFilter")]);
        var before = Directory.GetFiles(Path.GetDirectoryName(MSBuildWords.In(Output(temp), "=witness.targets"))!, "*", SearchOption.AllDirectories);
        var named = MSBuildWitness.TestedArgument(Built.Project, "test").Replace("/tested/test", "/tested/" + climb, StringComparison.Ordinal);

        Assert.NotEmpty(before);

        var result = await kit.RunAsync(new Filtering("--filter", Units("T", "U")), new ShardSplit(2), after: [named]);

        Assert.Equal(
            (LegVerdict.Unwitnessed, $"its tests passed, and prove nothing of this leg: dotnet test ran nothing of {Output(temp, "T.dll")}, {Output(temp, "U.dll")}, "
                + "which the leg's build made as a test project: one of its options, or a variable or a response file that only one of the two reads, leaves it out; "
                + "to run fewer tests, filter them, name one --framework, or have the leg build a solution filter or a project that holds no others"),
            (result.Verdict.Verdict, result.Verdict.Detail));
        Assert.All(before, file => Assert.True(File.Exists(file), file));
    }

    /// <summary>
    /// What an earlier run left in the leg's own record is never read by a run that readied none of it: where every process
    /// of the leg's tests names another record - another project's, given last, so it is the one MSBuild obeys - the leg's own
    /// record keeps whatever an earlier run of it said, and nothing of this run wrote into it. The run is judged by what this
    /// run readied, which is nothing - in shards or not - and never by those words.
    /// </summary>
    /// <param name="split">Whether the tests run in shards.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatAnEarlierRunLeftInTheLegsOwnRecord_IsNeverReadByARunThatReadiedNone(bool split)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var kit = ASplitDotnet(temp, factory, unit => [(unit == "T" ? "T.dll" : "U.dll", "VSTestTestCaseFilter")]);

        // The leg's own record, as an earlier run of it left it: both test projects ran, and nothing leaves tests out.
        var own = MSBuildWords.In(Output(temp), MSBuildWitness.TestedArgument(Built.Project, "test"));

        MSBuildWords.Say(own, Path.GetFullPath("/tree/App.csproj"), Output(temp, "T.dll"));
        MSBuildWords.Say(own, Path.GetFullPath("/tree/App.csproj"), Output(temp, "U.dll"));
        Assert.NotEmpty(Directory.GetFiles(own, "*", SearchOption.AllDirectories));

        // Another project's record, named last.
        var named = MSBuildWitness.TestedArgument(Path.GetFullPath("/tree/Other.csproj"), "test");

        var result = await kit.RunAsync(new Filtering("--filter", Units("T", "U")), split ? new ShardSplit(2) : null, after: [named]);

        Assert.Equal(
            (LegVerdict.Unwitnessed, $"its tests passed, and prove nothing of this leg: dotnet test ran nothing of {Output(temp, "T.dll")}, {Output(temp, "U.dll")}, "
                + "which the leg's build made as a test project: one of its options, or a variable or a response file that only one of the two reads, leaves it out; "
                + "to run fewer tests, filter them, name one --framework, or have the leg build a solution filter or a project that holds no others"),
            (result.Verdict.Verdict, result.Verdict.Detail));
    }

    /// <summary>Two classes of one test each: the units of a split dotnet test.</summary>
    private static IReadOnlyList<TestUnit> Units(params string[] classes)
        => [.. classes.Select(name => new TestUnit(name, [new($"{name}.One", $"{name}.One")]))];

    /// <summary>The property that gives a test application of Microsoft.Testing.Platform its arguments, which a shard's record then says its command line gave.</summary>
    private const string PlatformArguments = "TestingPlatformCommandLineArguments";

    /// <summary>
    /// A leg whose dotnet test names what its leg's build is given, which made <c>T.dll</c> and <c>U.dll</c>, tested in shards
    /// over a runner of the test's own (<see cref="Witnessing"/>), as <see cref="Service"/> runs one.
    /// </summary>
    /// <param name="temp">The leg's tree.</param>
    /// <param name="factory">Its services.</param>
    /// <param name="shards">What each shard's process says it ran, by the class of the tests it was given.</param>
    /// <param name="listingGives">What every record says its command line gave its tests; none where <see langword="null"/>.</param>
    /// <param name="selection">The option each shard's command is given to choose its tests; what a record of the platform then says its application was started with.</param>
    /// <param name="asks">How many times the listing is asked: once of every assembly, or twice, once of each.</param>
    /// <param name="handed">What a record of the platform says its application was started with after a shard's own selection.</param>
    /// <param name="hooks">What each process's record of each application says it registers with the platform; nothing where <see langword="null"/>.</param>
    private static SplitDotnet ASplitDotnet(
        TempDirectory temp,
        HarnessFactory factory,
        Func<string, IReadOnlyList<(string Output, string Gives)>> shards,
        string? listingGives = null,
        string? selection = null,
        int asks = 1,
        string handed = "",
        string? hooks = null)
    {
        temp.WriteFile(Fixture, "fixture");

        // Its build said what each application registers as each process's record says it, and neither variables nor options.
        _ = BuildSays(temp, factory, hooks is null ? null : $"{hooks}||", made: ["T.dll", "U.dll"]);

        // One listing ask says every assembly; two say one each, so a record is seen to keep what its first process said.
        IReadOnlyList<IReadOnlyList<(string Output, string Gives)>> listing;

        if (asks == 1)
        {
            listing = [[("T.dll", listingGives ?? string.Empty), ("U.dll", listingGives ?? string.Empty)]];
        }
        else
        {
            listing = [.. new[] { "T.dll", "U.dll" }.Select(output => new[] { (output, listingGives ?? string.Empty) })];
        }

        return new SplitDotnet(temp, factory, new Witnessing(temp, listing) { Shards = shards, Selection = selection, Handed = handed, Hooks = hooks });
    }

    /// <summary>A leg of a split dotnet test over its runner.</summary>
    private sealed class SplitDotnet(TempDirectory temp, HarnessFactory factory, Witnessing runner)
    {
        /// <summary>Its runner: what each process said and reported.</summary>
        public Witnessing Runner { get; } = runner;

        /// <summary>
        /// Runs the leg's tests as <paramref name="strategy"/> splits them - or whole, where <paramref name="split"/> is
        /// <see langword="null"/> - its own args filtering them where <paramref name="legFilters"/> says, and given
        /// <paramref name="before"/> and <paramref name="after"/> around what its build is given; on a host whose variables
        /// are <paramref name="host"/> where given, its invocation naming <paramref name="results"/> as its results.
        /// </summary>
        public async Task<TestLegResult> RunAsync(
            ITestShardStrategy strategy,
            ShardSplit? split,
            bool legFilters = false,
            string[]? before = null,
            string[]? after = null,
            IReadOnlyDictionary<string, string>? host = null,
            List<string>? results = null)
        {
            var request = TestServiceTests.Request(
                temp,
                new TestInvocation
                {
                    Runner = "dotnet",
                    Args =
                    [
                        "test", .. before ?? Array.Empty<string>(), "{buildProject}", "--no-build", "{buildArgs}",
                        .. legFilters ? new[] { "--filter", "Name~One" } : Array.Empty<string>(), .. after ?? Array.Empty<string>(),
                    ],
                    SuccessPattern = "tests passed",
                },
                results: results) with
            {
                Build = TestServiceTests.Built,
                Split = split,
            };

            return await TestServiceTests.Service(factory, Runner, strategies: [strategy]).RunAsync(
                TestServiceTests.Config(),
                host is null ? request : request with { LegEnvironment = new LegEnvironment(host, []) },
                TestContext.Current.CancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// A strategy of the test's own over dotnet test: its units are classes, listed <paramref name="asks"/> times once its
    /// runner has answered, and each shard is given its classes by <paramref name="selection"/> and a file of their tests, as
    /// a runner's own option would.
    /// </summary>
    private sealed class Filtering(string selection, IReadOnlyList<TestUnit> units, int asks = 1) : ITestShardStrategy
    {
        /// <summary>The option that has dotnet test list the tests in place of running them.</summary>
        public const string ListOption = "--list-tests";

        /// <summary>How each part it was asked of ended, in the order it was asked.</summary>
        public System.Collections.Concurrent.ConcurrentQueue<RedRunEnded> Ended { get; } = new();

        public Task<string?> BeyondAsync(RedRunEnded ended, CancellationToken cancellationToken)
        {
            Ended.Enqueue(ended);

            return Task.FromResult<string?>(null);
        }

        public string Runner => "dotnet test of the test's own";

        public string? TakesWhole => null;

        public string Reports => "*.xml";

        public bool Matches(SplitTests tests) => true;

        public bool Reads(string program) => false;

        public string? Problem(SplitTests tests) => null;

        public async Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken)
        {
            for (var ask = 0; ask < asks; ask++)
            {
                _ = await tests.Ask(tests.Command with { Arguments = [.. tests.Command.Arguments, ListOption] }, cancellationToken).ConfigureAwait(false);
            }

            return new TestListing(units);
        }

        public IReadOnlyList<ShardRun> Give(SplitTests tests, TestListing listing, IReadOnlyList<TestUnit> chosen, Func<ShardRun> next)
        {
            var run = next();

            File.WriteAllLines(run.Given, chosen.SelectMany(unit => unit.Tests).Select(test => test.Name));

            return [run.With([selection, string.Join(',', chosen.Select(unit => unit.Name)), run.Given])];
        }

        public IEnumerable<string> ListedAs(ReportedTest test) => [test.Joined];
    }

    /// <summary>
    /// dotnet test of the test's own, saying what MSBuild would: each ask of its listing says a record of what
    /// <paramref name="listing"/> has for it, an assembly with what its command line gives; a shard's process, known by the
    /// tests it is given, a record of the assemblies it is said to run (<see cref="Shards"/>), each the same way; and it
    /// writes the report of the tests it was given, and says the leg's success pattern.
    /// </summary>
    /// <param name="temp">The leg's tree.</param>
    /// <param name="listing">What each ask of the listing says dotnet test would run.</param>
    private sealed class Witnessing(TempDirectory temp, IReadOnlyList<IReadOnlyList<(string Output, string Gives)>> listing) : IProcessRunner
    {
        /// <summary>What a record of the platform says its application was started with after the shard's own selection; nothing where empty.</summary>
        public string Handed { get; init; } = string.Empty;

        /// <summary>What each record says its application's build registers with the platform; nothing where <see langword="null"/>.</summary>
        public string? Hooks { get; init; }

        /// <summary>What a shard's process says it ran, by the class of the tests it was given: each assembly with what its command line gives.</summary>
        public Func<string, IReadOnlyList<(string Output, string Gives)>> Shards { get; init; } = _ => [];

        /// <summary>The option each shard's command is given to choose its tests, which a record of the platform says its application was started with.</summary>
        public string? Selection { get; init; }

        /// <summary>The version its <c>dotnet --version</c> names.</summary>
        public string Sdk { get; set; } = "10.0.116";

        /// <summary>The tests each process reported, in the order they were given.</summary>
        public List<string> Reports { get; } = [];

        /// <summary>Which tests its reports say failed; a process that reports one ends 2, as the platform does.</summary>
        public Func<string, bool> Fails { get; set; } = _ => false;

        /// <summary>Where the whole command of a leg that was not split writes its JUnit report of every test; none where it writes none.</summary>
        public string? WholeReport { get; set; }

        /// <summary>What each shard's process was started with, in the order they were.</summary>
        public List<IReadOnlyList<string>> ShardCommands { get; } = [];

        /// <summary>How many times the listing was asked.</summary>
        public int Asked { get; private set; }

        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            if (request.Arguments is ["--version"])
            {
                return SaidSdk(request, Sdk);
            }

            // The last given is the one MSBuild obeys.
            var record = MSBuildWords.In(
                TestServiceTests.Output(temp),
                request.Arguments.Last(argument => argument.StartsWith("-p:DssHarnessTested=", StringComparison.Ordinal)));

            var failed = false;

            // What MSBuild says of an application of Microsoft.Testing.Platform, as of any other: that its tests run on it,
            // and what it is started with, option by option - the shard's own selection, each other value as MSBuild says it,
            // a <c>_</c> - which the witness reads, as it does not the property's name.
            void Said(string output, string gives)
                => MSBuildWords.Say(
                    record,
                    Path.GetFullPath("/tree/App.csproj"),
                    TestServiceTests.Output(temp, output),
                    gives: gives,
                    platform: gives == PlatformArguments ? "true" : "",
                    options: gives == PlatformArguments ? $"{Selection} _ {Handed}".TrimEnd() : "",
                    calibration: Hooks is null ? null : string.Empty,
                    shown: Hooks is null ? null : string.Empty,
                    hooks: Hooks);

            if (request.Arguments.Contains(Filtering.ListOption))
            {
                foreach (var (output, gives) in listing[Math.Min(Asked++, listing.Count - 1)])
                {
                    Said(output, gives);
                }
            }
            else if (request.Arguments.LastOrDefault(argument => argument.EndsWith(".given", StringComparison.Ordinal) && File.Exists(argument)) is { } given)
            {
                // A shard's process: known by the file of the tests it is given, wherever the harness's own arguments leave it.
                var tests = await File.ReadAllLinesAsync(given, cancellationToken).ConfigureAwait(false);

                lock (ShardCommands)
                {
                    ShardCommands.Add(request.Arguments);
                }

                Reports.AddRange(tests);

                foreach (var (output, gives) in Shards(tests[0][..tests[0].LastIndexOf('.')]))
                {
                    Said(output, gives);
                }

                await File.WriteAllTextAsync(Path.Combine(given[..^".given".Length], "report.xml"), Report(tests), cancellationToken).ConfigureAwait(false);
                failed = tests.Any(Fails);
            }
            else
            {
                // The whole command of a leg that was not split: it says what the listing said dotnet test would run.
                foreach (var (output, gives) in listing[^1])
                {
                    Said(output, gives);
                }

                if (WholeReport is { } report)
                {
                    string[] every = ["T.One", "U.One"];

                    Directory.CreateDirectory(Path.GetDirectoryName(report)!);
                    await File.WriteAllTextAsync(report, Report(every), cancellationToken).ConfigureAwait(false);
                    failed = every.Any(Fails);
                }
            }

            request.OnOutputLine?.Invoke("tests passed");

            return new ProcessResult(failed ? 2 : 0, "tests passed\n", string.Empty, TimeSpan.FromMilliseconds(5), TimedOut: false);

            // A report of each test, those its kit fails with a failure.
            string Report(IEnumerable<string> tests)
                => $"<testsuites><testsuite name=\"all\">{string.Concat(tests.Select(test => Fails(test) ? $"<testcase name=\"{test}\"><failure message=\"broke\" /></testcase>" : $"<testcase name=\"{test}\" />"))}</testsuite></testsuites>\n";
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }
}
