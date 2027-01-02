using System.Text.RegularExpressions;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Projects;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;
using DssHarness.Core.Worktrees;

namespace DssHarness.Tests;

/// <summary>
/// One leg, one verdict. Each rule here answers a way a suite was measured passing without having
/// run: a zero exit code with no witness, a tree edited underneath the run, and a snapshot nobody
/// could take being read as "nothing moved".
/// </summary>
public sealed partial class TestServiceTests
{
    private const string Leg = "win-msvc-release";
    private const string Fixture = "corpus/sample.txt";

    /// <summary>What a leg's detail says of ctest that had no test to run.</summary>
    private const string NoTestFound = "ctest found no test to run - what chose its tests chose none, or it looked where there are none";

    [Fact]
    public async Task ASuiteThatRanAndSaidSo_PassesAndItsCountIsRead()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");

        var result = await Service(factory).RunAsync(
            Config(),
            Request(temp, Child("All 42 tests passed"), countPattern: @"All (?<total>\d+) tests passed"),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.NotNull(result.Inputs);
        Assert.Equal(InputChange.Unchanged, result.Inputs.Change);

        // The count is what makes two legs running "the same tests" comparable at all: a platform
        // that quietly skips a group of them passes on less evidence than its siblings.
        Assert.Equal(42, result.Entry.TestCount);
        Assert.Equal(HarnessExit.Success, Verdicts.ExitCodeFor(result.Verdict.Verdict));
    }

    /// <summary>
    /// The count is recorded with what it belongs to - the leg's project, and the test set the
    /// invocation that ran names for this platform - decided where the count was made, so the report
    /// compares it only with the legs of the same suite.
    /// </summary>
    [Fact]
    public async Task ACountIsRecordedWithItsProject_AndTheTestSetItsPlatformNames()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");

        var request = Request(
            temp,
            Child("All 42 tests passed"),
            countPattern: @"All (?<total>\d+) tests passed",
            windows: new TestInvocation { TestSet = "windows" }) with
        {
            Project = new ProjectConfig { Name = "app", Type = "cmake" },
        };

        var result = await Service(factory).RunAsync(Config(), request, TestContext.Current.CancellationToken);

        Assert.Equal(42, result.Entry.TestCount);
        Assert.Equal("app", result.Entry.Project);
        Assert.Equal("windows", result.Entry.TestSet);
    }

    [Fact]
    public async Task ASuiteThatExitedZeroWithNoMatch_IsUnwitnessed()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");

        // The child prints nothing. A pattern matched against the log rather than against the
        // command's own output would find itself in the header the harness wrote.
        var result = await Service(factory).RunAsync(
            Config(),
            Request(temp, Child(), successPattern: "tests passed"),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Unwitnessed, result.Verdict.Verdict);
        Assert.Equal(LegExit.Unwitnessed, Verdicts.ExitCodeFor(result.Verdict.Verdict));
        Assert.Null(result.Entry.TestCount);
    }

    [Fact]
    public async Task ThePerLegLog_IsKeptWhereARegexCanStillReadIt()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");

        var result = await Service(factory).RunAsync(
            Config(),
            Request(temp, Child("Emulating processor arm64", "All 3 tests passed")),
            TestContext.Current.CancellationToken);

        Assert.Equal(
            Path.Combine(RunDirectory(temp), Leg, "test.log"),
            result.LogFile);

        var log = await File.ReadAllTextAsync(result.LogFile, TestContext.Current.CancellationToken);

        // The witness a suite writes itself — a line naming the processor it emulated — is evidence
        // only while it is still readable. A leg that silently skipped its emulated arm is exactly
        // what this line's absence would show.
        var witness = Regex.Match(log, @"Emulating processor (?<processor>\S+?)\]", RegexOptions.None, TimeSpan.FromSeconds(5));

        Assert.True(witness.Success, log);
        Assert.Equal("arm64", witness.Groups["processor"].Value);
    }

    /// <summary>
    /// The tests' log is among the leg's records as their one owner names a phase's log, so what lists a leg's logs
    /// finds it, with its phase.
    /// </summary>
    [Fact]
    public async Task TheTestsLog_IsFoundAmongTheLegsRecords_WithItsPhase()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");

        var result = await Service(factory).RunAsync(
            Config(),
            Request(temp, Child("All 3 tests passed")),
            TestContext.Current.CancellationToken);

        Assert.Equal(
            [new PhaseLogFile(TestService.DefaultPhaseName, result.LogFile)],
            new LegRecords(RunDirectory(temp), Leg).Logs(factory.FileSystem));
    }

    /// <summary>
    /// What a failed invocation's <c>keepOnFailure</c> names is copied into <c>kept-on-failure/</c> beside the leg's
    /// log, each file's tree as it stood under the build directory - the build directory is where a failing suite
    /// leaves what says why, and the next run overwrites it there.
    /// </summary>
    [Fact]
    public async Task AFailedInvocation_KeepsTheFilesItNames_AsEvidenceBesideItsLog()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");
        var build = temp.Combine("build", "x86_64-msvc-release");
        temp.WriteFile(Path.Combine("build", "x86_64-msvc-release", "corpus-out", "report-N2-r0.json"), "{}");
        temp.WriteFile(Path.Combine("build", "x86_64-msvc-release", "corpus-out", "sub", "stdout.txt"), "arm failed");

        var runner = new ScriptedRunner(() => Task.CompletedTask, 1, "boom");
        var result = await Service(factory, runner).RunAsync(
            Config(),
            Request(temp, new TestInvocation { Runner = "tools/run-tests", Args = [], SuccessPattern = "tests passed" }, keepOnFailure: ["{buildDir}/corpus-out"]),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Failed, result.Verdict.Verdict);

        // The literal name: the evidence sits beside the leg's log, under the run's own directory.
        var evidence = Path.Combine(RunDirectory(temp), Leg, "kept-on-failure");

        Assert.NotNull(result.Entry.KeptOnFailure);
        Assert.Equal(evidence, result.Entry.KeptOnFailure.Directory);
        Assert.Equal(["corpus-out/report-N2-r0.json", "corpus-out/sub/stdout.txt"], result.Entry.KeptOnFailure.Kept);
        Assert.Empty(result.Entry.KeptOnFailure.RefusedOverCap);
        Assert.Empty(result.Entry.KeptOnFailure.Unreadable);
        Assert.Empty(result.Entry.KeptOnFailure.NamedNothing);
        Assert.Equal(
            "arm failed",
            await File.ReadAllTextAsync(Path.Combine(evidence, "corpus-out", "sub", "stdout.txt"), TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// Any verdict but a pass keeps - unwitnessed included, for a suite whose evidence nobody can read is exactly the
    /// one whose files say why.
    /// </summary>
    [Fact]
    public async Task AnUnwitnessedInvocation_KeepsWhatItNamesToo()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");
        temp.WriteFile(Path.Combine("build", "x86_64-msvc-release", "corpus-out", "report.json"), "{}");

        // The child prints nothing, so a zero exit code is no witness and the leg is unwitnessed.
        var result = await Service(factory).RunAsync(
            Config(),
            Request(temp, Child(), keepOnFailure: ["corpus-out"]),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Unwitnessed, result.Verdict.Verdict);
        Assert.Equal(["corpus-out/report.json"], result.Entry.KeptOnFailure?.Kept);
    }

    /// <summary>
    /// Where the invocation named no results, or nothing it named read, the phase's own console is parsed by the
    /// runner's parsers: a red ctest run's failed list is the digest, typed, with no file ever written.
    /// </summary>
    [Fact]
    public async Task AFailedRunNamingNoResults_IsDigestedFromItsConsole()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");

        var runner = new LinesRunner(1, "The following tests FAILED:", "  3 - demo_test (Failed)");
        var result = await Service(factory, runner).RunAsync(
            Config(),
            Request(temp, new TestInvocation { Runner = "ctest", Args = [], SuccessPattern = "tests passed" }),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Failed, result.Verdict.Verdict);

        var one = Assert.Single(result.Entry.Digest!.Failures);

        Assert.Equal(("ctest", "demo_test", "failed"), (one.Framework, one.Id, one.Outcome));
        Assert.Null(result.Entry.Digest.First);
    }

    /// <summary>A runner that prints each of its lines and exits as told, so a phase's log holds what a test decided.</summary>
    private sealed class LinesRunner(int exitCode, params string[] lines) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);

            foreach (var line in lines)
            {
                request.OnOutputLine?.Invoke(line);
            }

            return Task.FromResult(new ProcessResult(exitCode, string.Join("\n", lines) + "\n", string.Empty, TimeSpan.FromMilliseconds(5), TimedOut: false));
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }

    /// <summary>A pass keeps nothing: no directory, no line, for there is no evidence to keep.</summary>
    [Fact]
    public async Task APassedInvocation_KeepsNothing()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");
        temp.WriteFile(Path.Combine("build", "x86_64-msvc-release", "corpus-out", "report.json"), "{}");

        var result = await Service(factory).RunAsync(
            Config(),
            Request(temp, Child("tests passed"), keepOnFailure: ["corpus-out"]),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Null(result.Entry.KeptOnFailure);
        Assert.False(Directory.Exists(new LegRecords(RunDirectory(temp), Leg).Under(KeptOnFailure.DirectoryName)));
    }

    /// <summary>A JUnit XML report of two tests, <c>demo.&lt;failing&gt;</c> failing with <paramref name="message"/>.</summary>
    private static string JUnit(string failing, string message) => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <testsuites tests="2" failures="1">
          <testsuite name="demo" tests="2" failures="1" errors="0" time="0.01">
            <testcase classname="demo" name="{failing}" time="0.006"><failure message="{message}" type="assert"></failure></testcase>
            <testcase classname="demo" name="passing" time="0.004"></testcase>
          </testsuite>
        </testsuites>
        """;

    /// <summary>
    /// The results directory of this leg's test phase in the run these tests use: where <c>{resultsDir}</c> points.
    /// </summary>
    private static string ResultsDirectory(TempDirectory temp)
        => Path.Combine(RunDirectory(temp), Leg, TestResults.DirectoryName, TestService.DefaultPhaseName);

    /// <summary>
    /// A failed invocation's runner writes its results where <c>{resultsDir}</c> in its args points - a directory the
    /// harness made for this run - and what the invocation's <c>results</c> names there is read where it is, never
    /// copied, and digested onto the leg's entry: the typed failures the file holds. A pass reads nothing, as it keeps
    /// nothing.
    /// </summary>
    [Fact]
    public async Task AFailedInvocation_DigestsTheResultsItsRunWrote_APassReadsNothing()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");
        var invocation = new TestInvocation { Runner = "tools/run-tests", Args = ["--output-junit", "{resultsDir}/junit.xml"], SuccessPattern = "tests passed" };

        ScriptedRunner? runner = null;
        runner = new ScriptedRunner(
            () => File.WriteAllTextAsync(runner!.Started!.Arguments[1], JUnit("one", "the charge was wrong"), TestContext.Current.CancellationToken),
            1,
            "boom");

        var phases = new PhasesAsked();
        using var watching = PhaseWatch.Enter(phases);
        var failed = await Service(factory, runner).RunAsync(
            Config(),
            Request(temp, invocation, results: ["{resultsDir}/junit.xml"]),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Failed, failed.Verdict.Verdict);

        // Its phase says that every test of the leg runs in it, how its log is read, and the results file it left.
        var phase = Assert.Single(phases.Begun);

        Assert.Equal(PhaseParsers.ForTests(Config(), "tools/run-tests", null).Select(parser => parser.Name), phase.Reads!.Select(parser => parser.Name));
        Assert.EndsWith("; Whole; junit.xml", Assert.Single(phases.Said), StringComparison.Ordinal);

        // {resultsDir} reached the runner as the directory made for the run, inside the leg's records of it.
        Assert.Equal(["--output-junit", $"{ResultsDirectory(temp)}/junit.xml"], runner.Started!.Arguments);

        // The failure as the file holds it, typed - and the file still where the runner wrote it, for nothing of a results
        // file is copied anywhere.
        var one = Assert.Single(failed.Entry.Digest!.Failures);

        Assert.Equal(("junit", "demo.one", "the charge was wrong", "failed"), (one.Framework, one.Id, one.Message, one.Outcome));
        Assert.Equal(1, failed.Entry.Digest.Failed);
        Assert.True(File.Exists(Path.Combine(ResultsDirectory(temp), "junit.xml")));

        // A pass reads nothing, where even the file the invocation names is there.
        var passed = await Service(factory).RunAsync(
            Config(),
            Request(temp, Child("tests passed"), results: ["{resultsDir}/*.xml"]),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, passed.Verdict.Verdict);
        Assert.Null(passed.Entry.Digest);
        Assert.Null(passed.Entry.Red);
    }

    /// <summary>
    /// A red leg whose tests ran in one process names every test the reports its results name say red, by its name, with no
    /// unit and no shard, whatever form each report is - a JUnit report's failure, a TRX's failure and its time-out - and a
    /// file that names no test, a log beside them, is none of them.
    /// </summary>
    [Fact]
    public async Task ARedLegInOneProcess_NamesEveryTestItsReportsSayRed()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");

        var runner = new ScriptedRunner(
            async () =>
            {
                await File.WriteAllTextAsync(Path.Combine(ResultsDirectory(temp), "junit.xml"), JUnit("one", "the charge was wrong"), TestContext.Current.CancellationToken);
                await File.WriteAllTextAsync(
                    Path.Combine(ResultsDirectory(temp), "r.trx"),
                    """
                    <TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><Results>
                    <UnitTestResult testId="1" testName="Suite.a" outcome="Failed" />
                    <UnitTestResult testId="2" testName="Suite.b" outcome="Timeout" />
                    <UnitTestResult testId="3" testName="Suite.c" outcome="Passed" />
                    </Results></TestRun>
                    """,
                    TestContext.Current.CancellationToken);
                await File.WriteAllTextAsync(Path.Combine(ResultsDirectory(temp), "build.log"), "a log of the build", TestContext.Current.CancellationToken);
            },
            1,
            "boom");
        var result = await Service(factory, runner).RunAsync(
            Config(),
            Request(temp, new TestInvocation { Runner = "tools/run-tests", Args = [], SuccessPattern = "tests passed" }, results: ["{resultsDir}/junit.xml", "{resultsDir}/r.trx", "{resultsDir}/build.log"]),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Failed, result.Verdict.Verdict);
        Assert.Equal(
            [new LegRedTest("Suite.a"), new LegRedTest("Suite.b"), new LegRedTest("demo.one") { Class = "demo" }],
            result.Entry.Red!.Tests.OrderBy(test => test.Name, StringComparer.Ordinal));
        Assert.Null(result.Entry.Red.Unknown);
    }

    /// <summary>
    /// However many tests a red leg's report says red, its line names every one, in the report's order: 120, where the
    /// digest beside them keeps the first 50 for a reader.
    /// </summary>
    [Fact]
    public async Task ARedLegInOneProcess_NamesEveryRedTest_HoweverMany()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");

        var names = Enumerable.Range(1, 120).Select(at => $"t{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}").ToList();
        var report = $"<testsuite>{string.Concat(names.Select(name => $"<testcase classname=\"Suite\" name=\"{name}\"><failure message=\"no\"/></testcase>"))}</testsuite>";
        var runner = new ScriptedRunner(
            () => File.WriteAllTextAsync(Path.Combine(ResultsDirectory(temp), "junit.xml"), report, TestContext.Current.CancellationToken),
            1,
            "boom");
        var result = await Service(factory, runner).RunAsync(
            Config(),
            Request(temp, new TestInvocation { Runner = "tools/run-tests", Args = [], SuccessPattern = "tests passed" }, results: ["{resultsDir}/junit.xml"]),
            TestContext.Current.CancellationToken);

        Assert.Equal(names.Count, result.Entry.Digest!.Failures.Count);
        Assert.Equal(names.Select(name => new LegRedTest($"Suite.{name}") { Class = "Suite" }), result.Entry.Red!.Tests);
    }

    /// <summary>
    /// A red test of a leg whose tests ran in one process is kept with its source file named from where its tests start,
    /// as a listing names the unit that holds it - never the whole path its report wrote - so a run again finds it there;
    /// one its report names no file of keeps none.
    /// </summary>
    [Fact]
    public async Task ARedTestOfOneProcess_IsKeptWithItsSourceFileNamedFromWhereItsTestsStart()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");

        var file = System.Security.SecurityElement.Escape(Path.Combine(temp.Path, "src", "one.test.js"));
        var report = $"<testsuite><testcase classname=\"demo\" name=\"one\" file=\"{file}\"><failure message=\"no\"/></testcase>"
            + "<testcase classname=\"demo\" name=\"two\"><failure message=\"no\"/></testcase></testsuite>";
        var runner = new ScriptedRunner(
            () => File.WriteAllTextAsync(Path.Combine(ResultsDirectory(temp), "junit.xml"), report, TestContext.Current.CancellationToken),
            1,
            "boom");
        var result = await Service(factory, runner).RunAsync(
            Config(),
            Request(temp, new TestInvocation { Runner = "tools/run-tests", Args = [], SuccessPattern = "tests passed" }, results: ["{resultsDir}/junit.xml"]),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Failed, result.Verdict.Verdict);
        Assert.Equal(
            [new LegRedTest("demo.one") { Class = "demo", Source = "src/one.test.js" }, new LegRedTest("demo.two") { Class = "demo" }],
            result.Entry.Red!.Tests);
    }

    /// <summary>
    /// A red leg whose tests wrote no report the harness reads of each test - its invocation names none, or what it names
    /// was never written - names no red test and says which are red is not known; one whose report breaks off names those
    /// before the break and says it could not be read whole; and one that failed though its report, read whole, names no
    /// red test says its failure is none of its tests' that report names, so which are red, if any, is not known.
    /// </summary>
    /// <param name="written">What the runner writes as its report; none where it writes nothing.</param>
    /// <param name="results">What the invocation names as its results, by a <c>|</c>; none where it names nothing.</param>
    /// <param name="red">The tests it names red, by a <c>|</c>.</param>
    /// <param name="unknown">What it says of why which are red is not known, or as far as it says the same of every run.</param>
    [Theory]
    [InlineData(null, null, "", LegRed.NoReport)]
    [InlineData(null, "{resultsDir}/junit.xml", "", "its runner wrote no report its results name ({resultsDir}/junit.xml) in '")]
    [InlineData("<testsuite><testcase classname=\"demo\" name=\"one\"><failure/></testcase><testcase na", "{resultsDir}/junit.xml", "demo.one", "its report 'junit.xml' could not be read whole: it is no XML: ")]
    [InlineData("<testsuite><testcase classname=\"demo\" name=\"one\"/></testsuite>", "{resultsDir}/junit.xml", "", "its run failed, yet no report of it names a red test, so which of its tests are red, if any, is not known")]
    public async Task ARedLegWhoseReportsNameNoTestOrBreakOff_SaysWhichAreRedIsNotKnown(string? written, string? results, string red, string unknown)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");

        var runner = new ScriptedRunner(
            () => written is null ? Task.CompletedTask : File.WriteAllTextAsync(Path.Combine(ResultsDirectory(temp), "junit.xml"), written, TestContext.Current.CancellationToken),
            1,
            "boom");
        var result = await Service(factory, runner).RunAsync(
            Config(),
            Request(temp, new TestInvocation { Runner = "tools/run-tests", Args = [], SuccessPattern = "tests passed" }, results: results?.Split('|').ToList()),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Failed, result.Verdict.Verdict);
        Assert.Equal(red.Split('|', StringSplitOptions.RemoveEmptyEntries), result.Entry.Red!.Tests.Select(test => test.Name));
        Assert.StartsWith(unknown, result.Entry.Red.Unknown, StringComparison.Ordinal);
    }

    /// <summary>
    /// A red leg run in one process whose report the disk would not give is no leg whose report could not be read whole:
    /// the harness met a file failure, and the leg's tests end in its code through the one owner of every reader of a leg's
    /// reports, naming the report.
    /// </summary>
    [Fact]
    public async Task ARedLegWhoseReportTheDiskWouldNotGive_EndsInTheCodeOfAFileFailure_NamingIt()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");
        var report = Path.Combine(ResultsDirectory(temp), "junit.xml");

        var runner = new ScriptedRunner(
            () => File.WriteAllTextAsync(report, "<testsuite><testcase classname=\"demo\" name=\"one\"><failure/></testcase></testsuite>", TestContext.Current.CancellationToken),
            1,
            "boom");
        var raised = await Assert.ThrowsAsync<HarnessException>(() => Service(factory, runner, fileSystem: new Held(factory.FileSystem, report)).RunAsync(
            Config(),
            Request(temp, new TestInvocation { Runner = "tools/run-tests", Args = [], SuccessPattern = "tests passed" }, results: ["{resultsDir}/junit.xml"]),
            TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.FileFailed, $"What a run of the leg's tests wrote at '{report}' could not be read: {Held.Why}."),
            (raised.ExitCode, raised.Message));
    }

    /// <summary>
    /// A leg whose tests ran in one process under a filter given their runner as written keeps every test its reports
    /// named, each once, whatever it came to - what that filter selected, known from its own run, for no listing says it:
    /// every one where its reports were read whole and its run passed; and why they may not be where its run may have failed
    /// beyond its red tests, came to neither a pass nor a failure - its output never matched its success pattern - or its
    /// tests write no report the harness reads; and where a bound stopped its run - the silence bound, the one a phase of tests
    /// is held to - that bound, ahead of any other reason, for its reports may lack what it had still to run. Those every report that named them says did not run are kept apart, as
    /// skipped; a test one case of which ran is not. A leg run with no filter keeps none.
    /// </summary>
    /// <param name="report">
    /// What its runner writes: <c>passed</c>, two tests that passed, one twice; <c>skipped</c>, one skipped, and one skipped
    /// in one case of it and run in another; <c>unwitnessed</c>, those, though what it
    /// prints never matches its success pattern; <c>red</c>, one red beside one that passed; <c>none</c>, nothing;
    /// <c>stopped</c>, those that passed, and it then says nothing until the silence bound stops it; <c>stoppedRed</c>, the
    /// red one and the one that passed, and it then says nothing until that bound stops it.
    /// </param>
    /// <param name="filtered">Whether it runs under a filter.</param>
    /// <param name="tests">The tests its line keeps, by a <c>|</c>; null where it keeps none.</param>
    /// <param name="unknown">Why they may not be every one; empty where they are.</param>
    [Theory]
    [InlineData("passed", true, "demo.a|demo.b", "")]
    [InlineData("skipped", true, "demo.a|demo.b", "")]
    [InlineData("unwitnessed", true, "demo.a|demo.b", "its run came to unwitnessed, so its reports may not name every test it was to run")]
    [InlineData("red", true, "demo.one|demo.passing", "its run may have failed beyond the tests its reports name red: " + LegRed.NoStrategy)]
    [InlineData("none", true, "", LegReported.NoReport)]
    [InlineData("stopped", true, "demo.a|demo.b", "test hung: no output for 1s, so its reports may not name every test it was to run")]
    [InlineData("stoppedRed", true, "demo.one|demo.passing", "test hung: no output for 1s, so its reports may not name every test it was to run")]
    [InlineData("passed", false, null, "")]
    public async Task ALegRunUnderAFilterAsWritten_KeepsEveryTestItsReportsNamed_AndWhyTheyMayNotBeAll(string report, bool filtered, string? tests, string unknown)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");

        var written = report switch
        {
            "passed" or "unwitnessed" or "stopped" => """<testsuite name="demo"><testcase classname="demo" name="b"/><testcase classname="demo" name="a"/><testcase classname="demo" name="a"/></testsuite>""",
            "skipped" => """<testsuite name="demo"><testcase classname="demo" name="b"><skipped/></testcase><testcase classname="demo" name="a"><skipped/></testcase><testcase classname="demo" name="a"/></testsuite>""",
            "red" or "stoppedRed" => JUnit("one", "the charge was wrong"),
            _ => null,
        };
        var runner = new ScriptedRunner(
            () => written is null ? Task.CompletedTask : File.WriteAllTextAsync(Path.Combine(ResultsDirectory(temp), "junit.xml"), written, TestContext.Current.CancellationToken),
            report == "red" ? 1 : 0,
            report switch
            {
                "red" => "boom",
                "unwitnessed" => "its summary went unprinted",
                _ => "tests passed",
            })
        {
            Stalled = report is "stopped" or "stoppedRed",
        };
        var request = Request(temp, new TestInvocation { Runner = "tools/run-tests", Args = [], SuccessPattern = "tests passed" }, filterArg: "--filter", results: ["{resultsDir}/junit.xml"]);
        var result = await Service(factory, runner).RunAsync(Config(stallSeconds: runner.Stalled ? 1 : 0), filtered ? request with { Filters = ["demo"] } : request, TestContext.Current.CancellationToken);

        Assert.Equal(
            report switch
            {
                "red" or "stopped" or "stoppedRed" => LegVerdict.Failed,
                "unwitnessed" => LegVerdict.Unwitnessed,
                _ => LegVerdict.Passed,
            },
            result.Verdict.Verdict);
        Assert.Equal(tests?.Split('|', StringSplitOptions.RemoveEmptyEntries), result.Entry.Reported?.Tests);
        Assert.Equal(unknown.Length == 0 ? null : unknown, result.Entry.Reported?.Unknown);

        string[]? skipped = !filtered ? null : report == "skipped" ? ["demo.b"] : [];
        Assert.Equal(skipped, result.Entry.Reported?.Skipped);
    }

    /// <summary>
    /// A leg whose tests ran whole in one process - nothing chose among them - for a work item's own run, which asks its line
    /// to keep how each test came out (<see cref="TestRequest.EachTest"/>), keeps every test its reports named, each once,
    /// those every report that named them says did not run apart: what the gate judges a test of the leg by, never the
    /// leg's pass. Where its tests write no report the harness reads it says so, the one case the gate cannot tell how a test
    /// of it came out. A whole run nobody asked it of keeps none.
    /// </summary>
    /// <param name="report">What its runner writes: <c>skipped</c>, one test skipped, and one skipped in one case of it and run in another; <c>none</c>, nothing.</param>
    /// <param name="eachTest">Whether its run asks its line to keep how each test came out.</param>
    /// <param name="tests">The tests its line keeps, by a <c>|</c>; null where it keeps none.</param>
    /// <param name="skipped">Those it keeps apart as skipped, by a <c>|</c>; null where it keeps none.</param>
    /// <param name="unknown">Why they may not be every one; empty where they are.</param>
    [Theory]
    [InlineData("skipped", true, "demo.a|demo.b", "demo.b", "")]
    [InlineData("none", true, "", "", LegReported.NoReport)]
    [InlineData("skipped", false, null, null, "")]
    public async Task ALegRunWholeForAWorkItemsOwnRun_KeepsEveryTestItsReportsNamed_TheSkippedApart(string report, bool eachTest, string? tests, string? skipped, string unknown)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");

        var written = report == "skipped"
            ? """<testsuite name="demo"><testcase classname="demo" name="b"><skipped/></testcase><testcase classname="demo" name="a"><skipped/></testcase><testcase classname="demo" name="a"/></testsuite>"""
            : null;
        var runner = new ScriptedRunner(
            () => written is null ? Task.CompletedTask : File.WriteAllTextAsync(Path.Combine(ResultsDirectory(temp), "junit.xml"), written, TestContext.Current.CancellationToken),
            0,
            "tests passed");
        var request = Request(temp, new TestInvocation { Runner = "tools/run-tests", Args = [], SuccessPattern = "tests passed" }, results: ["{resultsDir}/junit.xml"]);
        var result = await Service(factory, runner).RunAsync(Config(), request with { EachTest = eachTest }, TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Equal(tests?.Split('|', StringSplitOptions.RemoveEmptyEntries), result.Entry.Reported?.Tests);
        Assert.Equal(skipped?.Split('|', StringSplitOptions.RemoveEmptyEntries), result.Entry.Reported?.Skipped);
        Assert.Equal(unknown.Length == 0 ? null : unknown, result.Entry.Reported?.Unknown);
    }

    /// <summary>
    /// A pytest leg whose tests ran in one process under a filter given their runner as written keeps every test its report
    /// named, and where they are another number than pytest said it collected - each test counted once, however many cases
    /// its report holds of it - says so: they may not be every test it ran. Where they are as many, and its run passed or
    /// failed by its red tests alone, they are every one.
    /// </summary>
    /// <param name="output">What pytest prints, its root directory as <c>{root}</c> (<see cref="Shards.RootedIn"/>).</param>
    /// <param name="exitCode">What it ends with.</param>
    /// <param name="tests">The tests its line keeps, by a <c>|</c>.</param>
    /// <param name="unknown">Why they may not be every one; empty where they are.</param>
    [Theory]
    [InlineData(Shards.PytestPassedOfThree, 0, "demo.a|demo.b", "its reports name 2 test(s), and its runner said it collected 3 test(s)")]
    [InlineData(Shards.PytestPassed, 0, "demo.a|demo.b", "")]
    [InlineData(Shards.PytestRan, 1, "demo.brokenNow|demo.passing", "")]
    public async Task APytestLegRunUnderAFilterAsWritten_SaysItsReportsMayNotBeAll_WhereTheyNameAnotherNumberThanItCollected(string output, int exitCode, string tests, string unknown)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");
        temp.WriteFile("tests/test_demo.py", "def test_broken():\n    assert False\n");

        // The tree is a repository, whose own listing names the files below the directory its tests are given, none of them
        // a conftest.py that binds a hook.
        Assert.True((await factory.GitClient.RunAsync(temp.Path, ["init", "--quiet"], cancellationToken: TestContext.Current.CancellationToken)).Succeeded);

        // A test its report holds two cases of is one test, as pytest counts it.
        var written = exitCode == 0
            ? """<testsuite name="demo"><testcase classname="demo" name="b"/><testcase classname="demo" name="a"/><testcase classname="demo" name="a"/></testsuite>"""
            : JUnit("brokenNow", "this run's failure");
        var runner = new ScriptedRunner(
            () => File.WriteAllTextAsync(Path.Combine(ResultsDirectory(temp), "junit.xml"), written, TestContext.Current.CancellationToken),
            exitCode,
            Shards.RootedIn(output, temp.Path).Split('\n'));
        var request = Request(temp, new TestInvocation { Runner = "pytest", Args = ["tests"], SuccessPattern = "passed" }, filterArg: "-k", results: ["{resultsDir}/junit.xml"]);
        var result = await Service(factory, runner).RunAsync(Config(), request with { Filters = ["demo"] }, TestContext.Current.CancellationToken);

        Assert.Equal(exitCode == 0 ? LegVerdict.Passed : LegVerdict.Failed, result.Verdict.Verdict);
        Assert.Null(result.Entry.Red?.Beyond);
        Assert.Equal(tests.Split('|'), result.Entry.Reported?.Tests);
        Assert.Equal(unknown.Length == 0 ? null : unknown, result.Entry.Reported?.Unknown);
    }

    /// <summary>
    /// A red leg whose tests ran in one process, its report naming red tests, may have failed beyond them unless the one
    /// strategy that serves its runner says by how it ended - the code it ended with, the output it printed, what it was
    /// given - that its failure is theirs alone: pytest's 1 says so where the process's own header names no plugin and no
    /// conftest.py it may load for what it is given - one below a directory it is given among them, as the tree's own
    /// listing names it, untracked or ignored alike, but in a directory pytest passes by - binds a hook at its top, and
    /// where its report names as many tests as its output says it collected - one that names fewer leaves it untold - and
    /// leaves it unread where its output shows no header, no summary and no count, or where what it wrote to stderr - kept
    /// apart as the phase keeps a test run's - holds Python's report of an exception nothing caught, though its summary
    /// comes last; its 2 does not, and a runner no strategy serves says nothing.
    /// </summary>
    /// <param name="program">The leg's runner.</param>
    /// <param name="given">What it is given to test.</param>
    /// <param name="hooked">Where a conftest.py that binds a hook is, untracked; empty where none is.</param>
    /// <param name="ignored">What the tree's .gitignore says; empty where it has none.</param>
    /// <param name="exitCode">What it ends with.</param>
    /// <param name="output">What it prints, its root directory the tree's.</param>
    /// <param name="beyond">What the leg's red says of it; empty where its failure is its red tests' alone.</param>
    /// <param name="errors">What it writes to stderr before it prints, its lines parted by <c>|</c>; empty where nothing.</param>
    [Theory]
    [InlineData("pytest", "tests/test_demo.py::test_broken", "tests/unit/conftest.py", "", 1, Shards.PytestRan, "")]
    [InlineData("pytest", "tests", "", "", 1, Shards.PytestRan, "")]
    [InlineData("pytest", "tests", "tests/unit/conftest.py", "", 1, Shards.PytestRan, "its run may have failed beyond the tests its reports name red: pytest ends 1 where a test failed, whatever else its run came to, and 'tests/unit/conftest.py', which pytest may load for its tests, binds pytest_configure at its top - pytest_plugins loads the plugins it names, and any other name that begins pytest_ is a hook pytest calls of it")]
    [InlineData("pytest", "tests", "tests/unit/conftest.py", "tests/unit/", 1, Shards.PytestRan, "its run may have failed beyond the tests its reports name red: pytest ends 1 where a test failed, whatever else its run came to, and 'tests/unit/conftest.py', which pytest may load for its tests, binds pytest_configure at its top - pytest_plugins loads the plugins it names, and any other name that begins pytest_ is a hook pytest calls of it")]
    [InlineData("pytest", "tests", "tests/build/conftest.py", "", 1, Shards.PytestRan, "")]
    [InlineData("pytest", "tests/test_demo.py::test_broken", "", "", 1, "boom", "its run may have failed beyond the tests its reports name red: pytest ends 1 where a test failed, whatever else its run came to, and its output shows no header of pytest's - -q and --no-header leave it out - so which plugins it ran with is not read; its output does not end with pytest's summary of how its tests came out, so what ended its run after them is not read; how many tests it was to run is not read - its output says no count of what it collected that can be read, as one that met an error collecting says one beside it - so whether its reports hold an outcome of each is not read")]
    [InlineData("pytest", "tests", "", "", 1, Shards.PytestRanOfThree, "its run may have failed beyond the tests its reports name red: pytest ends 1 where a test failed, whatever else its run came to, and its reports do not hold an outcome of each test it was to run, as those of a run that stopped before its last test do not")]
    [InlineData("pytest", "tests", "", "", 2, Shards.PytestRan, "its run may have failed beyond the tests its reports name red: pytest ended 2, which it ends with where its run was interrupted")]
    [InlineData("pytest", "tests", "", "", 1, Shards.PytestRan, "its run may have failed beyond the tests its reports name red: pytest ends 1 where a test failed, whatever else its run came to, and it wrote a line holding 'Traceback (most recent call last):' to stderr, with which Python begins its report of an exception nothing caught, and that of a group of them after an indent and a margin - one that ended its run after its tests, or, with its capture off (-s, --capture=no), one a test printed there", "Traceback (most recent call last):|  File \"/tree/tests/conftest.py\", line 3, in pytest_unconfigure|KeyError: 'rate'")]
    [InlineData("pytest", "tests", "", "", 1, Shards.PytestRan, "", "/tree/tests/test_demo.py:1: DeprecationWarning: rates are cached")]
    [InlineData("tools/run-tests", "tests", "", "", 1, Shards.PytestRan, "its run may have failed beyond the tests its reports name red: " + LegRed.NoStrategy)]
    public async Task ARedLegOfOneProcess_MayHaveFailedBeyondItsRedTests_UnlessItsRunnerSaysOtherwise(string program, string given, string hooked, string ignored, int exitCode, string output, string beyond, string errors = "")
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");
        temp.WriteFile("tests/test_demo.py", "def test_broken():\n    assert False\n");

        if (hooked.Length > 0)
        {
            temp.WriteFile(hooked, "def pytest_configure(config):\n    pass\n");
        }

        if (ignored.Length > 0)
        {
            temp.WriteFile(".gitignore", ignored + "\n");
        }

        // The tree is a repository, whose own listing names the files below a directory its tests are given, none of them
        // tracked.
        Assert.True((await factory.GitClient.RunAsync(temp.Path, ["init", "--quiet"], cancellationToken: TestContext.Current.CancellationToken)).Succeeded);

        var runner = new ScriptedRunner(
            () => File.WriteAllTextAsync(Path.Combine(ResultsDirectory(temp), "junit.xml"), JUnit("brokenNow", "this run's failure"), TestContext.Current.CancellationToken),
            exitCode,
            Shards.RootedIn(output, temp.Path).Split('\n'))
        {
            Errors = errors.Length == 0 ? [] : errors.Split('|'),
        };
        var result = await Service(factory, runner).RunAsync(
            Config(),
            Request(temp, new TestInvocation { Runner = program, Args = [given], SuccessPattern = "tests passed" }, results: ["{resultsDir}/junit.xml"]),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Failed, result.Verdict.Verdict);
        Assert.Equal(["demo.brokenNow"], result.Entry.Red!.Tests.Select(test => test.Name));
        Assert.Null(result.Entry.Red.Unknown);
        Assert.Equal(beyond.Length == 0 ? null : beyond, result.Entry.Red.Beyond?.Describe());

        // Ended with a code pytest does not end with for a failed test, it was cut short: its last lines are shown.
        Assert.Equal(exitCode != 1, result.Entry.CutShort);
    }

    /// <summary>
    /// A leg whose tests ran in one process has its runner asked, once they ended, what its strategy asks to say whether its
    /// failure is its red tests' alone, as each shard's is: Flutter's version, which no report of it names.
    /// </summary>
    /// <param name="version">The version Flutter says it is.</param>
    /// <param name="beyond">What the leg's red says of it; none where its failure is its red tests' alone.</param>
    [Theory]
    [InlineData("3.47.2", null)]
    [InlineData("3.41.0", "its run may have failed beyond the tests its reports name red: flutter test ends 1 where a test did not pass, and it is Flutter 3.41.0, a version whose rules are not read here: those of its final releases from 3.44.0 through 3.47 are")]
    public async Task ARedLegOfOneProcess_HasItsRunnerAskedWhatItsStrategyAsks(string version, string? beyond)
    {
        using var temp = new TempDirectory();

        temp.WriteFile(Fixture, "fixture");

        var red = ShardFixtures.Text("flutter", "report.jsonl")
            .Replace("{\"testID\":9,\"result\":\"success\"", "{\"testID\":9,\"result\":\"failure\"", StringComparison.Ordinal)
            .Replace("{\"success\":true,\"type\":\"done\"", "{\"success\":false,\"type\":\"done\"", StringComparison.Ordinal);
        var started = 0;
        var runner = new ScriptedRunner(
            () => File.WriteAllTextAsync(Path.Combine(ResultsDirectory(temp), "tests.jsonl"), red, TestContext.Current.CancellationToken),
            1,
            $"{{ \"frameworkVersion\": \"{version}\" }}")
        {
            // The tests fail, and what is asked after them is answered.
            Exits = () => started++ == 0 ? 1 : 0,
        };
        var result = await Service(new HarnessFactory(), runner).RunAsync(
            Config(),
            Request(temp, new TestInvocation { Runner = "flutter", Args = ["test", "--file-reporter=json:{resultsDir}/tests.jsonl"], SuccessPattern = "All tests passed!" }, results: ["{resultsDir}/tests.jsonl"]),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Failed, result.Verdict.Verdict);
        Assert.Single(result.Entry.Red!.Tests);
        Assert.Equal(beyond, result.Entry.Red.Beyond?.Describe());
        Assert.Equal(["--version", "--machine"], runner.Started!.Arguments);
        Assert.Equal(2, started);
    }

    /// <summary>
    /// What an earlier run of the phase left in its results directory is gone before the runner starts: a digest names
    /// only what this run wrote, never a test an earlier run failed that this one passed - though the earlier file is
    /// still there when the run is asked for, and matches what the invocation names.
    /// </summary>
    [Fact]
    public async Task AResultsFileAnEarlierRunLeft_IsNeverReadAsThisRuns()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");
        var stale = Path.Combine(ResultsDirectory(temp), "earlier.xml");
        Directory.CreateDirectory(ResultsDirectory(temp));
        await File.WriteAllTextAsync(stale, JUnit("fixedSince", "an earlier run's failure"), TestContext.Current.CancellationToken);

        var runner = new ScriptedRunner(
            () => File.WriteAllTextAsync(Path.Combine(ResultsDirectory(temp), "this.xml"), JUnit("brokenNow", "this run's failure"), TestContext.Current.CancellationToken),
            1,
            "boom");
        var result = await Service(factory, runner).RunAsync(
            Config(),
            Request(temp, new TestInvocation { Runner = "tools/run-tests", Args = [], SuccessPattern = "tests passed" }, results: ["{resultsDir}/*.xml"]),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Failed, result.Verdict.Verdict);
        Assert.Equal(["demo.brokenNow"], result.Entry.Digest!.Failures.Select(failure => failure.Id));
        Assert.False(File.Exists(stale));
    }

    /// <summary>
    /// A path that names nothing, or a file no form owns, is said in the digest's unparsed lines - never refused, for
    /// the failure may have come before the file was written, and a file of another shape is a line to fix.
    /// </summary>
    [Fact]
    public async Task AResultsPathThatNamesNothingOrNoForm_IsSaidNotRefused()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");

        var runner = new ScriptedRunner(
            () => File.WriteAllTextAsync(Path.Combine(ResultsDirectory(temp), "results.bin"), "not a results file at all", TestContext.Current.CancellationToken),
            1,
            "boom");
        var result = await Service(factory, runner).RunAsync(
            Config(),
            Request(temp, new TestInvocation { Runner = "tools/run-tests", Args = [], SuccessPattern = "tests passed" }, results: ["{resultsDir}/nope.xml", "results.bin"]),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Failed, result.Verdict.Verdict);

        if (result.Entry.Digest is not { } digest)
        {
            Assert.Fail("the digest was read");
            return;
        }

        Assert.Empty(digest.Failures);
        Assert.Equal(
            ["results: '{resultsDir}/nope.xml' named no file", "results: 'results.bin': it is no XML and no JSON"],
            digest.Unparsed);
    }

    /// <summary>
    /// Where the file the invocation names was never written - the runner stopped before it wrote it - the phase's own
    /// console gives the digest's failures, and what the files could not give is said beside it: a red ctest run's
    /// failed list is never lost to a results file that was never written.
    /// </summary>
    [Fact]
    public async Task AResultsFileNeverWritten_LeavesTheDigestToTheConsole_SayingSoBesideIt()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");

        var runner = new LinesRunner(8, "The following tests FAILED:", "  3 - demo_test (Failed)");
        var result = await Service(factory, runner).RunAsync(
            Config(),
            Request(temp, new TestInvocation { Runner = "ctest", Args = ["--output-junit", "{resultsDir}/junit.xml"], SuccessPattern = "tests passed" }, results: ["{resultsDir}/junit.xml"]),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Failed, result.Verdict.Verdict);

        var one = Assert.Single(result.Entry.Digest!.Failures);

        Assert.Equal(("ctest", "demo_test", "failed"), (one.Framework, one.Id, one.Outcome));
        Assert.Equal("results: '{resultsDir}/junit.xml' named no file", result.Entry.Digest.Unparsed[0]);
    }

    /// <summary>
    /// Where the file the invocation names holds its failures, the phase's console is read beside it all the same: a case
    /// that says only how its test ended takes its message from what its test printed, read by the runner's parsers, and
    /// its range in the log from the console's line for it; a test the console says hung, which the file holds nothing
    /// of, is said from the console.
    /// </summary>
    [Fact]
    public async Task ARedRunsConsole_IsReadBesideItsResultsFile_ForWhatTheFileLacks()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");
        const string Report = """
            <testsuite name="(empty)" tests="2" failures="1">
              <testcase name="folds" classname="folds" status="fail"><failure message="Failed"/><system-out>check.c:9: expected 2 records, found 3&#10;</system-out></testcase>
            </testsuite>
            """;

        var runner = new ScriptedRunner(
            () => File.WriteAllTextAsync(Path.Combine(ResultsDirectory(temp), "junit.xml"), Report, TestContext.Current.CancellationToken),
            8,
            "The following tests FAILED:",
            "\t  2 - folds (Failed)",
            "\t  4 - waits (Timeout)");
        var result = await Service(factory, runner).RunAsync(
            Config(),
            Request(temp, new TestInvocation { Runner = "ctest", Args = ["--output-junit", "{resultsDir}/junit.xml"], SuccessPattern = "tests passed" }, results: ["{resultsDir}/junit.xml"]),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Failed, result.Verdict.Verdict);
        Assert.Equal(
            [("junit", "folds", "failed", "check.c:9: expected 2 records, found 3"), ("ctest", "waits", "timedOut", "Timeout")],
            result.Entry.Digest!.Failures.Select(failure => (failure.Framework, failure.Id, failure.Outcome, failure.Message!)));
        Assert.NotNull(result.Entry.Digest.Failures[0].Log);
    }

    /// <summary>
    /// The ctest invocation init seeds prints each failed test's output under its status line and writes the JUnit file
    /// its results name; where that file kept none of a failed test's output - its case says only <c>Failed</c> - what the
    /// console printed under the test's status line is that output: the case takes the message and the place of the
    /// GoogleTest failure printed there, and its range in the log, so nothing the run printed of the failure is out of the
    /// digest's reach, and it is one failure, never the case beside the GoogleTest test it ran.
    /// </summary>
    [Fact]
    public async Task ASeededCTestRunsCaseTheFileKeptNoOutputOf_TakesTheFailureTheConsolePrintedUnderIt()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");
        var seeded = DefaultConfigFactory.Create([new DetectedProject("cmake", ".", "CMakeLists.txt")], PlatformNames.Windows, PlatformNames.X64).Projects[0].Test!.All!;

        // The shape this holds: the console prints a failed test's output, and the file the results name is the JUnit one.
        Assert.Equal(["--test-dir", "{buildDir}", "--output-on-failure", "--no-tests=error", "--output-junit", "{resultsDir}/junit.xml"], seeded.Args);
        Assert.Equal(["{resultsDir}/junit.xml"], seeded.Results);

        const string Report = """
            <?xml version="1.0" encoding="UTF-8"?>
            <testsuite name="(empty)" tests="2" failures="1" disabled="0" skipped="0" hostname="" time="0" timestamp="2026-11-24T10:00:00">
              <testcase name="reads_records" classname="reads_records" time="0.000856772" status="run">
                <properties/>
                <system-out></system-out>
              </testcase>
              <testcase name="store_tests" classname="store_tests" time="0.0114" status="fail">
                <failure message="Failed"/>
                <properties/>
                <system-out></system-out>
              </testcase>
            </testsuite>
            """;

        var runner = new ScriptedRunner(
            () => File.WriteAllTextAsync(Path.Combine(ResultsDirectory(temp), "junit.xml"), Report, TestContext.Current.CancellationToken),
            8,
            "Test project /home/runner/work/app/app/build",
            "    Start 1: reads_records",
            "1/2 Test #1: reads_records ....................   Passed    0.00 sec",
            "    Start 2: store_tests",
            "2/2 Test #2: store_tests ......................***Failed    0.01 sec",
            "Running main() from ./googletest/src/gtest_main.cc",
            "[==========] Running 2 tests from 1 test suite.",
            "[----------] Global test environment set-up.",
            "[----------] 2 tests from StoreTest",
            "[ RUN      ] StoreTest.LoadsItsRecords",
            "/home/runner/work/app/app/tests/store_test.cc:14: Failure",
            "Expected equality of these values:",
            "  store.size()",
            "    Which is: 3",
            "  2",
            "[  FAILED  ] StoreTest.LoadsItsRecords (0 ms)",
            "[ RUN      ] StoreTest.KeepsItsBounds",
            "[       OK ] StoreTest.KeepsItsBounds (0 ms)",
            "[----------] 2 tests from StoreTest (0 ms total)",
            string.Empty,
            "[----------] Global test environment tear-down",
            "[==========] 2 tests from 1 test suite ran. (0 ms total)",
            "[  PASSED  ] 1 test.",
            "[  FAILED  ] 1 test, listed below:",
            "[  FAILED  ] StoreTest.LoadsItsRecords",
            string.Empty,
            " 1 FAILED TEST",
            string.Empty,
            "50% tests passed, 1 tests failed out of 2",
            string.Empty,
            "Total Test time (real) =   0.02 sec",
            string.Empty,
            "The following tests FAILED:",
            "\t  2 - store_tests (Failed)",
            "Errors while running CTest",
            "Output from these tests are in: /home/runner/work/app/app/build/Testing/Temporary/LastTest.log",
            "Use \"--rerun-failed --output-on-failure\" to re-run the failed cases verbosely.");
        var result = await Service(factory, runner).RunAsync(
            Config(),
            Request(temp, seeded, countPattern: seeded.CountPattern, results: seeded.Results),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Failed, result.Verdict.Verdict);

        // The range is the GoogleTest failure's, from its RUN line through its FAILED line, as the phase's log numbers them.
        var log = await File.ReadAllLinesAsync(result.LogFile, TestContext.Current.CancellationToken);
        var printed = (Array.IndexOf(log, "[ RUN      ] StoreTest.LoadsItsRecords") + 1, Array.IndexOf(log, "[  FAILED  ] StoreTest.LoadsItsRecords (0 ms)") + 1);
        var one = Assert.Single(result.Entry.Digest!.Failures);

        Assert.Equal(6, printed.Item2 - printed.Item1);
        Assert.Equal(
            ("junit", "store_tests", "failed", "Expected equality of these values:\n  store.size()\n    Which is: 3\n  2", "/home/runner/work/app/app/tests/store_test.cc", (int?)14, ((int, int)?)printed),
            (one.Framework, one.Id, one.Outcome, one.Message, one.File, one.Line, one.Log));
        Assert.Equal((1, 0, 0), (result.Entry.Digest.Failed, result.Entry.Digest.Crashed, result.Entry.Digest.Errors));
    }

    /// <summary>
    /// A leg whose count pattern is the one init wrote for ctest up to 0.7.2, and whose ctest ends with the summary of CMake
    /// 4.4 and later, tells no count and warns of it once, though its tests are run again in the run, naming the pattern to
    /// write; its verdict stands. Nothing is warned of where that pattern read the count, where init's pattern of now does,
    /// where the pattern is a person's own, and where ctest said no such summary.
    /// </summary>
    /// <param name="runner">What the invocation starts.</param>
    /// <param name="pattern">Its count pattern.</param>
    /// <param name="summary">The summary its run ends with.</param>
    /// <param name="count">The count its leg tells.</param>
    /// <param name="warned">Whether the leg warns.</param>
    [Theory]
    [InlineData("ctest", @"tests failed out of (?<total>\d+)", "100% tests passed out of 12", null, true)]
    [InlineData("ctest", @"tests failed out of (?<total>\d+)", "100% tests passed, 0 tests failed out of 12", 12, false)]
    [InlineData("ctest", @"tests failed out of (?<total>\d+)", "all tests passed", null, false)]
    [InlineData("ctest", @"tests (?:passed|failed) out of (?<total>\d+)", "100% tests passed out of 12", 12, false)]
    [InlineData("ctest", @"tests failed out of (?<total>[0-9]+)", "100% tests passed out of 12", null, false)]
    [InlineData("dart", @"tests failed out of (?<total>\d+)", "100% tests passed out of 12", null, false)]
    public async Task ACountTheOldSeededPatternLeavesUnread_IsWarnedOfOnce_NamingThePatternToWrite(string runner, string pattern, string summary, int? count, bool warned)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var service = Service(factory, new ScriptedRunner(() => Task.CompletedTask, 0, "Test project /work/build", summary));
        var request = Request(temp, new TestInvocation { Runner = runner, SuccessPattern = "tests passed" }, successPattern: "tests passed", countPattern: pattern);

        for (var run = 0; run < 2; run++)
        {
            var result = await service.RunAsync(Config(), request, TestContext.Current.CancellationToken);

            Assert.Equal((LegVerdict.Passed, count), (result.Verdict.Verdict, result.Entry.TestCount));
        }

        var said = $"{Leg}: its test invocation's countPattern, 'tests failed out of (?<total>\\d+)', as an earlier version's init wrote it, reads no count";
        var error = factory.StandardError.ToString();

        Assert.Equal(warned ? 1 : 0, error.Split(said).Length - 1);
        Assert.Equal(warned, error.Contains("Write 'tests (?:passed|failed) out of (?<total>\\d+)' in its place", StringComparison.Ordinal));
    }

    /// <summary>
    /// Files past the cap are not copied and are named, in the order the cap spends itself: file by file, in the
    /// order of their paths, so the same configuration keeps the same files on every machine.
    /// </summary>
    [Fact]
    public async Task FilesPastTheCap_AreRefusedAndNamed()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");
        temp.WriteFile(Path.Combine("build", "x86_64-msvc-release", "a.txt"), "ab");
        temp.WriteFile(Path.Combine("build", "x86_64-msvc-release", "b.txt"), "c");

        var result = await Service(factory, new ScriptedRunner(() => Task.CompletedTask, 1, "boom")).RunAsync(
            Config(),
            Request(
                temp,
                new TestInvocation { Runner = "tools/run-tests", Args = [], SuccessPattern = "tests passed" },
                keepOnFailure: ["*.txt"],
                keepOnFailureCapBytes: 1),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Failed, result.Verdict.Verdict);
        Assert.Equal(["b.txt"], result.Entry.KeptOnFailure?.Kept);
        Assert.Equal(["a.txt"], result.Entry.KeptOnFailure?.RefusedOverCap);
    }

    /// <summary>
    /// A path naming nothing is said, not refused: the failure may have been before it was written, and the verdict is
    /// already reached.
    /// </summary>
    [Fact]
    public async Task APathThatNamesNothing_IsSaidNotRefused()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");

        var result = await Service(factory, new ScriptedRunner(() => Task.CompletedTask, 1, "boom")).RunAsync(
            Config(),
            Request(
                temp,
                new TestInvocation { Runner = "tools/run-tests", Args = [], SuccessPattern = "tests passed" },
                keepOnFailure: ["absent"]),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Failed, result.Verdict.Verdict);
        Assert.NotNull(result.Entry.KeptOnFailure);
        Assert.Equal(["absent"], result.Entry.KeptOnFailure.NamedNothing);
        Assert.Empty(result.Entry.KeptOnFailure.Kept);
    }

    /// <summary>
    /// A file that cannot be read is named unreadable, and the rest kept: evidence is best effort beside a verdict
    /// that is already reached, never a second failure stacked on the first.
    /// </summary>
    [Fact]
    public async Task AFileThatCannotBeRead_IsNamedUnreadable_AndTheRestKept()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");
        temp.WriteFile(Path.Combine("build", "x86_64-msvc-release", "held.txt"), "held");
        temp.WriteFile(Path.Combine("build", "x86_64-msvc-release", "readable.txt"), "read");

        var held = temp.Combine("build", "x86_64-msvc-release", "held.txt");
        var refusing = new RefusingReads(factory.FileSystem, held);

        var result = await Service(factory, new ScriptedRunner(() => Task.CompletedTask, 1, "boom"), fileSystem: refusing).RunAsync(
            Config(),
            Request(
                temp,
                new TestInvocation { Runner = "tools/run-tests", Args = [], SuccessPattern = "tests passed" },
                keepOnFailure: ["*.txt"]),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Failed, result.Verdict.Verdict);
        Assert.Equal(["readable.txt"], result.Entry.KeptOnFailure?.Kept);
        Assert.Equal(["held.txt"], result.Entry.KeptOnFailure?.Unreadable);
    }

    /// <summary>A pattern entry keeps every file it matches, and only those, from the root of the build directory.</summary>
    [Fact]
    public async Task APatternEntry_KeepsEveryFileItMatches()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");
        temp.WriteFile(Path.Combine("build", "x86_64-msvc-release", "corpus-out", "a.json"), "{}");
        temp.WriteFile(Path.Combine("build", "x86_64-msvc-release", "corpus-out", "b.log"), "log");
        temp.WriteFile(Path.Combine("build", "x86_64-msvc-release", "other", "c.json"), "{}");

        var result = await Service(factory, new ScriptedRunner(() => Task.CompletedTask, 1, "boom")).RunAsync(
            Config(),
            Request(
                temp,
                new TestInvocation { Runner = "tools/run-tests", Args = [], SuccessPattern = "tests passed" },
                keepOnFailure: ["corpus-out/*.json"]),
            TestContext.Current.CancellationToken);

        Assert.Equal(["corpus-out/a.json"], result.Entry.KeptOnFailure?.Kept);
    }

    /// <summary>
    /// An absolute path on another root - another drive, or a device-prefixed one, which no path of ".." segments
    /// reaches - taken for relative would be copied over itself: named as nothing instead, and nothing written.
    /// Only Windows has a second root.
    /// </summary>
    [Fact]
    public async Task AnAbsoluteEntryOnAnotherRoot_IsNamedAsNothing_AndNothingWritten()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has a second root a path can sit on.");

        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");

        // A file that is there, named through the device prefix: the keep would find it, and - taken for
        // relative - write it over itself.
        var existing = temp.WriteFile("evidence/report.json", "{}");
        var onAnotherRoot = $@"\\?\{existing}";
        var destination = temp.Combine("kept");

        var kept = await KeptOnFailure.KeepAsync(
            factory.FileSystem,
            [onAnotherRoot],
            KeptOnFailure.DefaultCapBytes,
            new LegPaths(temp.Path, temp.Combine("build", "x86_64-msvc-release")),
            temp.Combine("build", "x86_64-msvc-release"),
            destination,
            TestContext.Current.CancellationToken);

        Assert.NotNull(kept);
        Assert.Equal([onAnotherRoot], kept.NamedNothing);
        Assert.Empty(kept.Kept);
        Assert.False(Directory.Exists(destination));
    }

    /// <summary>
    /// A file keepOnFailure names by its path, deep in the build directory, is kept in work linear in how deep it goes: the
    /// look for a link on the way to it, asked as it is found and again as it is kept, is one walk down each time, a step a
    /// level. Red where each level is asked by its whole path again.
    /// </summary>
    [Fact]
    public async Task AFileKeptOnFailureDeepInTheBuild_IsKeptInWorkLinearInHowDeepItGoes()
    {
        using var temp = new TempDirectory();
        var fileSystem = new HarnessFactory().FileSystem;
        var token = TestContext.Current.CancellationToken;

        await LinearWork.HoldsAsync(
            depth =>
            {
                var tree = Directory.CreateDirectory(temp.Combine($"t{depth}")).FullName;
                var build = Path.Combine(tree, "build");
                var names = Enumerable.Repeat("d", depth).ToList();
                var file = Path.Combine([build, .. names, "f.log"]);
                var entry = string.Join('/', [.. names, "f.log"]);

                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(file, "f");

                return async () => Assert.Single(
                    (await KeptOnFailure.KeepAsync(fileSystem, [entry], KeptOnFailure.DefaultCapBytes, new LegPaths(tree, build), build, Path.Combine(tree, "kept"), token))!.Kept);
            },
            10);
    }

    /// <summary>
    /// A file a pattern of keepOnFailure meets whose name no pattern reads - one of white space alone - is not kept, and is
    /// said with why: whether the pattern names it cannot be asked.
    /// </summary>
    [Fact]
    public async Task AFileWhoseNameNoPatternReads_IsNotKept_AndIsSaidWithWhy()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows takes the spaces off the end of a name.");

        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var build = temp.Combine("build", "x86_64-gcc-release");
        temp.WriteFile(Path.Combine("build", "x86_64-gcc-release", "out", "a.log"), "a");
        temp.WriteFile(Path.Combine("build", "x86_64-gcc-release", "out", "   "), "blank");

        var kept = await KeptOnFailure.KeepAsync(
            factory.FileSystem,
            ["out/**"],
            KeptOnFailure.DefaultCapBytes,
            new LegPaths(temp.Path, build),
            build,
            temp.Combine("kept"),
            TestContext.Current.CancellationToken);

        Assert.NotNull(kept);
        Assert.Equal(["out/a.log"], kept.Kept);
        Assert.Equal([new Core.Repository.UnreadName("out/   ", "it holds a name of white space alone")], kept.Unnamed);
    }

    /// <summary>
    /// A link is never kept through: a build tree holds them (libfoo.so leading to libfoo.so.1.2.3), and what one leads
    /// to may lie outside the build directory or be of any size. It is named as a link, and the file it leads to is kept
    /// where an entry names that.
    /// </summary>
    [Fact]
    public async Task ALinkAnEntryNames_IsNamedAsALink_AndNeverCopiedThrough()
    {
        using var temp = new TempDirectory();
        var build = temp.Combine("build");
        var outside = temp.WriteFile("outside/huge.bin", "far outside the build directory");
        temp.WriteFile("build/lib/libfoo.so.1", "elf");

        TestLinks.OrSkip(() =>
        {
            File.CreateSymbolicLink(Path.Combine(build, "lib", "libfoo.so"), "libfoo.so.1");
            File.CreateSymbolicLink(Path.Combine(build, "lib", "far.bin"), outside);
        });

        var kept = await Keep(new HarnessFactory().FileSystem, temp, ["lib/*"], capBytes: 1024);

        Assert.Equal(["lib/libfoo.so.1"], kept.Kept);
        Assert.Equal(["lib/far.bin", "lib/libfoo.so"], kept.Links);
        Assert.Equal(3, kept.Bytes);
        Assert.Empty(kept.RefusedOverCap);
        Assert.Empty(kept.Unreadable);
        Assert.Equal(["libfoo.so.1"], Directory.EnumerateFileSystemEntries(Path.Combine(temp.Combine("kept"), "lib")).Select(Path.GetFileName));
    }

    /// <summary>
    /// The cap is measured on what a file holds as it is read, never on what its directory entry says: an entry that
    /// says less than the file holds - a link's own size, a file still growing - would let more than the cap through.
    /// </summary>
    [Fact]
    public async Task AFileHoldingMoreThanItsEntrySays_IsRefusedOverTheCap()
    {
        using var temp = new TempDirectory();
        var file = temp.WriteFile("build/core.dump", "0123456789");

        var kept = await Keep(new UnderstatedEntry(new HarnessFactory().FileSystem, file), temp, ["core.dump"], capBytes: 5);

        Assert.Empty(kept.Kept);
        Assert.Equal(["core.dump"], kept.RefusedOverCap);
        Assert.Equal(0, kept.Bytes);
        Assert.False(Directory.Exists(temp.Combine("kept")));
    }

    /// <summary>
    /// A file that grows as it is read is copied no further than the cap has left: past it, the part copied is gone and
    /// the file named over the cap, for evidence cut short is not the evidence.
    /// </summary>
    [Fact]
    public async Task AFileThatGrowsAsItIsRead_IsCopiedNoFurtherThanTheCap()
    {
        using var temp = new TempDirectory();
        var growing = temp.WriteFile("build/growing.log", "abc");
        temp.WriteFile("build/small.log", "ab");

        var kept = await Keep(new GrowingRead(new HarnessFactory().FileSystem, growing, 10_000), temp, ["*.log"], capBytes: 100);

        Assert.Equal(["small.log"], kept.Kept);
        Assert.Equal(["growing.log"], kept.RefusedOverCap);
        Assert.Equal(2, kept.Bytes);
        Assert.Equal(["small.log"], Directory.EnumerateFiles(temp.Combine("kept")).Select(Path.GetFileName));
    }

    /// <summary>
    /// A file that grows past the cap as it is copied, whose part-copy then cannot be removed - held, as on Windows - is
    /// refused over the cap still, and named as having left its part-copy, which stays in the evidence directory: never
    /// the part-copy unsaid, nor the refusal over the cap read as a file that could not be read. Red where the refusal over
    /// the cap names no part-copy left, or is read past the part-copy left beside it, as a file that could not be read
    /// (KeptOnFailure.KeepAsync).
    /// </summary>
    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public async Task AFileGrownPastTheCapAsItIsCopied_WhosePartCopyCannotBeRemoved_IsRefusedOverTheCap_ThePartCopyNamed()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses to remove a file held without its deletion shared.");

        using var temp = new TempDirectory();
        var growing = temp.WriteFile("build/growing.log", "abc");
        var grown = new GrownAsCopied(new HarnessFactory().FileSystem, growing, 10_000);

        try
        {
            var kept = await Keep(grown, temp, ["growing.log"], capBytes: 100);

            Assert.Empty(kept.Kept);
            Assert.Empty(kept.Unreadable);
            Assert.Equal(["growing.log"], kept.RefusedOverCap);
            Assert.Equal(["growing.log"], kept.PartCopiesLeft);
            Assert.Single(Directory.EnumerateFiles(temp.Combine("kept"), "growing.log.tmp-*"));
        }
        finally
        {
            grown.Holder?.Dispose();
        }
    }

    /// <summary>
    /// A file whose copy fails part way - the disk it is read from failing - and whose part-copy then cannot be removed -
    /// held, as on Windows - is named as unreadable, and as having left its part-copy, which stays in the evidence directory,
    /// the files after it kept: never the part-copy unsaid. Red where a file that could not be read names no part-copy left
    /// (KeptOnFailure.KeepAsync).
    /// </summary>
    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public async Task AFileWhoseCopyFailsPartWay_WhosePartCopyCannotBeRemoved_IsUnreadable_ThePartCopyNamed()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses to remove a file held without its deletion shared.");

        using var temp = new TempDirectory();
        temp.WriteFile("build/a.log", "abc");
        temp.WriteFile("build/b.log", "b");
        var held = new HeldAsCopied(new HarnessFactory().FileSystem, "a.log", () => new IOException("the disk could not be read"));

        try
        {
            var kept = await Keep(held, temp, ["a.log", "b.log"], capBytes: 100);

            Assert.Equal(["b.log"], kept.Kept);
            Assert.Equal(["a.log"], kept.Unreadable);
            Assert.Empty(kept.RefusedOverCap);
            Assert.Equal(["a.log"], kept.PartCopiesLeft);
            Assert.Single(Directory.EnumerateFiles(temp.Combine("kept"), "a.log.tmp-*"));
        }
        finally
        {
            held.Holder?.Dispose();
        }
    }

    /// <summary>
    /// A stop that comes as a kept file is copied, whose part-copy then cannot be removed - held, as on Windows - ends the
    /// keep naming that file and every one after it as left at the stop, and the file as having left its part-copy, which
    /// stays in the evidence directory: never the part-copy unsaid. Red where the stop names no part-copy left
    /// (KeptOnFailure.KeepAsync).
    /// </summary>
    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public async Task AStopAsAKeptFileIsCopied_WhosePartCopyCannotBeRemoved_EndsTheKeep_ThePartCopyNamed()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses to remove a file held without its deletion shared.");

        using var temp = new TempDirectory();
        temp.WriteFile("build/a.log", "abc");
        temp.WriteFile("build/b.log", "b");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var held = new HeldAsCopied(new HarnessFactory().FileSystem, "a.log", () =>
        {
            stop.Cancel();
            return null;
        });

        try
        {
            var kept = await Keep(held, temp, ["a.log", "b.log"], capBytes: 100, stop.Token);

            Assert.Empty(kept.Kept);
            Assert.Equal(["a.log", "b.log"], kept.LeftAtStop);
            Assert.Equal(["a.log"], kept.PartCopiesLeft);
            Assert.Single(Directory.EnumerateFiles(temp.Combine("kept"), "a.log.tmp-*"));
        }
        finally
        {
            held.Holder?.Dispose();
        }
    }

    /// <summary>
    /// A directory beneath what an entry names that cannot be read is passed by and named as a directory, and every file
    /// beside it kept: a directory entry is not lost whole for one subdirectory, and a pattern's walk says what it passed
    /// by where the pattern could have named what it holds - never a directory no entry reaches - rather than that its
    /// entry named nothing.
    /// </summary>
    [Fact]
    public async Task ADirectoryThatCannotBeRead_IsNamedWhereAnEntryReachesIt_AndEverythingBesideItKept()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("build/out/a.txt", "a");
        temp.WriteFile("build/out/locked/b.txt", "b");
        temp.WriteFile("build/logs/c.log", "c");
        temp.WriteFile("build/logs/locked/d.log", "d");
        temp.WriteFile("build/other/locked/e.log", "e");
        var fileSystem = new PassedBy(
            new HarnessFactory().FileSystem,
            [temp.Combine("build", "out", "locked"), temp.Combine("build", "logs", "locked"), temp.Combine("build", "other", "locked")]);

        var kept = await Keep(fileSystem, temp, ["out", "logs/**/*.log", "nothing/**/*.json"], capBytes: 1024);

        Assert.Equal(["logs/c.log", "out/a.txt"], kept.Kept);
        Assert.Equal(["out/locked", "logs/locked"], kept.UnreadableDirectories);
        Assert.Empty(kept.Unreadable);
        Assert.Equal(["nothing/**/*.json"], kept.NamedNothing);
    }

    /// <summary>
    /// Nothing is kept through a directory link, wherever on the way from the build directory it stands: an entry that is
    /// one, a file named beneath one, and a pattern's match beneath one - its walk never follows one - are each named as a
    /// link or left, and what the link leads to is never copied.
    /// </summary>
    [Fact]
    public async Task ADirectoryLinkOnTheWay_IsNeverKeptThrough()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("outside/secret.txt", "far outside the build directory");
        temp.WriteFile("build/own/a.txt", "a");

        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(temp.Combine("build", "linked"), temp.Combine("outside")));

        var kept = await Keep(new HarnessFactory().FileSystem, temp, ["linked", "linked/secret.txt", "**/*.txt"], capBytes: 1024);

        Assert.Equal(["own/a.txt"], kept.Kept);
        Assert.Equal(["linked", "linked/secret.txt"], kept.Links);
        Assert.Empty(kept.Unreadable);
        Assert.False(Directory.Exists(temp.Combine("kept", "linked")));
    }

    /// <summary>
    /// A build directory the test's work turned into a link inside the leg's tree - to a place that work may not read - keeps
    /// nothing: every file is read from the tree's root down, so each is named a link and none of what it leads to is copied.
    /// </summary>
    [Fact]
    public async Task ABuildDirectoryTurnedIntoALink_KeepsNothingOfWhereItLeads()
    {
        using var temp = new TempDirectory();
        using var hidden = new TempDirectory();
        hidden.WriteFile("credential.log", "a credential");

        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(temp.Combine("build"), hidden.Path));

        var kept = await Keep(new HarnessFactory().FileSystem, temp, ["*.log"], capBytes: 1024);

        Assert.Empty(kept.Kept);
        Assert.Equal(["credential.log"], kept.Links);
        Assert.False(Directory.Exists(temp.Combine("kept")) && Directory.EnumerateFileSystemEntries(temp.Combine("kept")).Any());
    }

    /// <summary>
    /// A stop that comes while the evidence crosses keeps what is already kept whole, ends the file it stopped in, and
    /// names every file it left - that one among them - rather than dropping them from every list.
    /// </summary>
    [Fact]
    public async Task AStopMidKeep_NamesWhatItLeft()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("build/a.txt", "a");
        var stopping = temp.WriteFile("build/b.txt", new string('b', 200_000));
        temp.WriteFile("build/c.txt", "c");
        using var stop = new CancellationTokenSource();

        var kept = await Keep(new StopsOnOpen(new HarnessFactory().FileSystem, stopping, stop), temp, ["*.txt"], capBytes: 1_000_000, stop.Token);

        Assert.Equal(["a.txt"], kept.Kept);
        Assert.Equal(["b.txt", "c.txt"], kept.LeftAtStop);
        Assert.Equal(["a.txt"], Directory.EnumerateFiles(temp.Combine("kept")).Select(Path.GetFileName));
    }

    /// <summary>
    /// A stop that comes as a kept file's put in place waits on another program holding its place in the evidence directory
    /// ends that wait - the keep's stop handed to the write - and names the file it left, as a stop that comes within its
    /// copy does: never a keep that waits for as long as the holder holds, nor the file kept over the stop. The file held
    /// stays as it was, and no part-copy is left. Driven from the wait being told, the holder let go at the second
    /// (<see cref="PhysicalFileSystemTests.LetGoAtTheSecond"/>), so no wait is waited out for ever. Red where the keep hands
    /// the write no stop (KeptOnFailure.KeepAsync).
    /// </summary>
    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public async Task AStopWhileAKeptFilesPutInPlaceWaitsOnAHolder_EndsTheKeep_NamingTheFileLeft()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses to rename over a file held without its deletion shared.");

        using var temp = new TempDirectory();
        temp.WriteFile("build/a.log", "new");
        var held = temp.WriteFile("kept/a.log", "old");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var told = new List<string>();
        var holder = new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        KeptOnFailure kept;

        try
        {
            var files = new PhysicalFileSystem(FilePermissionsFactory.Create(), wait =>
            {
                told.Add(wait.Line());
                PhysicalFileSystemTests.LetGoAtTheSecond(told.Count, stop, [holder]);
            });

            kept = await Keep(files, temp, ["a.log"], capBytes: 1024, stop.Token);
        }
        finally
        {
            await holder.DisposeAsync();
        }

        Assert.Empty(kept.Kept);
        Assert.Equal(["a.log"], kept.LeftAtStop);
        Assert.Empty(kept.PartCopiesLeft);
        Assert.Equal(["a.log"], Directory.EnumerateFiles(temp.Combine("kept")).Select(Path.GetFileName));
        Assert.Equal(("old", 1), (File.ReadAllText(held), told.Count));
    }

    /// <summary>
    /// A directory an entry names by a short name is walked by that name, and what is found there is named by it: nothing
    /// is asked of what the name stands for, as Windows would ask whichever machine a link on the way leads to.
    /// </summary>
    [Fact]
    public async Task ADirectoryAnEntryNamesByAShortName_IsWalkedAndNamedByThatName()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows gives what is there a short name.");

        using var temp = new TempDirectory();
        temp.WriteFile("build/a long directory name/a.txt", "a");
        var shortName = Path.GetFileName(TestLinks.ShortOf(temp.Combine("build", "a long directory name")) ?? string.Empty);

        Assert.SkipUnless(shortName.Contains('~', StringComparison.Ordinal), "This volume makes no short names.");

        var kept = await Keep(new HarnessFactory().FileSystem, temp, [shortName], capBytes: 1024);

        Assert.Equal([$"{shortName}/a.txt"], kept.Kept);
        Assert.Empty(kept.Links);
        Assert.Empty(kept.Unreadable);
        Assert.Empty(kept.NamedNothing);
    }

    /// <summary>
    /// What an entry names is kept once, under the one name it has from the build directory, however the entry spells it and
    /// however the build directory is spelt: a name that says the same directory twice is still one directory.
    /// </summary>
    [Theory]
    [InlineData("build")]
    [InlineData("build/out/..")]
    public async Task WhatAnEntryNames_IsKeptOnce_HoweverItOrTheBuildDirectoryIsSpelt(string build)
    {
        using var temp = new TempDirectory();
        temp.WriteFile("build/out/sub/a.txt", "a");

        var kept = await Keep(new HarnessFactory().FileSystem, temp, ["out/./sub", "out/sub"], capBytes: 1024, buildDirectory: temp.Combine(build));

        Assert.Equal(["out/sub/a.txt"], kept.Kept);
        Assert.Equal(1, kept.Bytes);
        Assert.Empty(kept.Links);
        Assert.Empty(kept.Unreadable);
        Assert.Empty(kept.NamedNothing);
    }

    /// <summary>
    /// Keeps what <paramref name="declared"/> names under the temporary directory's <c>build</c>, or under
    /// <paramref name="buildDirectory"/> where it is given, into its <c>kept</c>.
    /// </summary>
    private static async Task<KeptOnFailure> Keep(IFileSystem fileSystem, TempDirectory temp, List<string> declared, long capBytes, CancellationToken? cancellationToken = null, string? buildDirectory = null)
    {
        var kept = await KeptOnFailure.KeepAsync(
            fileSystem,
            declared,
            capBytes,
            new LegPaths(temp.Path, buildDirectory ?? temp.Combine("build")),
            buildDirectory ?? temp.Combine("build"),
            temp.Combine("kept"),
            cancellationToken ?? TestContext.Current.CancellationToken);

        Assert.NotNull(kept);
        return kept;
    }

    /// <summary>A file system whose entry for one file says it holds one byte, whatever it holds: as a link's own entry, or a file still growing, says.</summary>
    private sealed class UnderstatedEntry(IFileSystem inner, string understated) : PassThroughFileSystem(inner)
    {
        public override FileStanding? StandingOf(string path)
            => Path.GetFullPath(path) == Path.GetFullPath(understated) && base.StandingOf(path) is { } standing ? standing with { Length = 1 } : base.StandingOf(path);
    }

    /// <summary>
    /// A file system whose read of one file gives more than its entry said when the read was planned: a log still written
    /// as the keep reads it, grown the moment the keep reaches for it relative to a directory held.
    /// </summary>
    private sealed class GrowingRead(IFileSystem inner, string growing, int bytes) : PassThroughFileSystem(inner)
    {
        private bool _grown;

        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
        {
            if (asked is not null && !_grown && Path.GetFullPath(asked) == Path.GetFullPath(growing))
            {
                _grown = true;
                using (File.Open(growing, FileMode.Append, FileAccess.Write))
                {
                }

                File.WriteAllText(growing, new string('g', bytes));
            }

            return base.Hold(anchor, directory, make, asked);
        }
    }

    /// <summary>
    /// A file system whose whole write of <paramref name="growing"/>'s copy first has <paramref name="growing"/> grow by
    /// <paramref name="bytes"/> - a log still written as it is copied, its size already measured - and holds the part-copy
    /// open as it is written, as another program would on Windows, so it cannot be removed.
    /// </summary>
    private sealed class GrownAsCopied(IFileSystem inner, string growing, int bytes) : PassThroughFileSystem(inner)
    {
        /// <summary>What holds the part-copy, once it is begun.</summary>
        public FileStream? Holder { get; private set; }

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
            => base.WriteAtomic(path, written =>
            {
                if (string.Equals(Path.GetFileName(path), Path.GetFileName(growing), StringComparison.Ordinal))
                {
                    File.AppendAllText(growing, new string('g', bytes));
                    Holder = new FileStream(((FileStream)written).Name, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                }

                write(written);
            }, cancellationToken);
    }

    /// <summary>
    /// A file system whose whole write of the copy of the file named <paramref name="file"/> holds the part-copy open as it
    /// is begun, as another program would on Windows, so it cannot be removed - then meets what <paramref name="ending"/>
    /// gives, raised, or, where it gives nothing, copies on: a stop it asked for meanwhile met as the copy goes on.
    /// </summary>
    private sealed class HeldAsCopied(IFileSystem inner, string file, Func<Exception?> ending) : PassThroughFileSystem(inner)
    {
        /// <summary>What holds the part-copy, once it is begun.</summary>
        public FileStream? Holder { get; private set; }

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
            => base.WriteAtomic(path, written =>
            {
                if (string.Equals(Path.GetFileName(path), file, StringComparison.Ordinal))
                {
                    Holder = new FileStream(((FileStream)written).Name, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

                    if (ending() is { } ended)
                    {
                        throw ended;
                    }
                }

                write(written);
            }, cancellationToken);
    }

    /// <summary>
    /// A file system that cannot read some directories, as a walk meets a directory this user may not read: a whole
    /// recursive listing over one fails at it, and a walk that passes such a directory by passes it and says so.
    /// </summary>
    private sealed class PassedBy(IFileSystem inner, IReadOnlyList<string> unreadable) : PassThroughFileSystem(inner)
    {
        public override IEnumerable<string> EnumerateFiles(string path, bool recursive)
            => recursive && unreadable.Any(directory => directory.StartsWith(path, StringComparison.OrdinalIgnoreCase))
                ? throw new UnauthorizedAccessException($"Access to the path '{unreadable[0]}' is denied.")
                : base.EnumerateFiles(path, recursive);

        public override IEnumerable<string> EnumerateReachableFiles(string path, Action<string, Exception> unread)
        {
            foreach (var directory in unreadable.Where(directory => directory.StartsWith(path, StringComparison.OrdinalIgnoreCase)))
            {
                unread(directory, new UnauthorizedAccessException($"Access to the path '{directory}' is denied."));
            }

            return base.EnumerateReachableFiles(path, unread)
                .Where(file => !unreadable.Any(directory => file.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
                .ToList();
        }
    }

    /// <summary>A file system that stops the run as one file is reached for its read: a stop that comes while the evidence crosses.</summary>
    private sealed class StopsOnOpen(IFileSystem inner, string stopping, CancellationTokenSource stop) : PassThroughFileSystem(inner)
    {
        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
        {
            if (asked is not null && Path.GetFullPath(asked) == Path.GetFullPath(stopping))
            {
                stop.Cancel();
            }

            return base.Hold(anchor, directory, make, asked);
        }
    }

    /// <summary>
    /// A file system that refuses one file's read, keeping everything else as it is: the smallest double that makes
    /// a keep name a file it could not read.
    /// </summary>
    private sealed class RefusingReads(IFileSystem inner, string refused) : PassThroughFileSystem(inner)
    {
        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
        {
            if (asked is not null && Path.GetFullPath(asked) == Path.GetFullPath(refused))
            {
                throw new UnauthorizedAccessException($"'{asked}' is held");
            }

            return base.Hold(anchor, directory, make, asked);
        }
    }

    [Fact]
    public async Task AnInputEditedMidRun_IsCaughtEvenWhenItIsRestoredBeforeTheEnd()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var path = temp.WriteFile(Fixture, "fixture");

        // Two snapshots cannot see this: the file is byte for byte what it was. Eight failures were
        // measured this way, all passing seconds later on the unchanged tree.
        var watch = new HeardWatchKind(WatchKinds.For(factory.Platform, factory.Output));
        var runner = new ScriptedRunner(
            async () =>
            {
                await File.WriteAllTextAsync(path, "rewritten while the suite ran", TestContext.Current.CancellationToken);
                await watch.ToldAsync(path, TestContext.Current.CancellationToken);
                await File.WriteAllTextAsync(path, "fixture", TestContext.Current.CancellationToken);
            },
            exitCode: 0,
            "All 42 tests passed");

        var result = await Service(factory, runner, watch: watch).RunAsync(
            Config(),
            Request(temp, Child()),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.InputsMoved, result.Verdict.Verdict);
        Assert.NotNull(result.Inputs);
        Assert.Contains(Fixture, result.Inputs.Changed);
        Assert.Equal(LegExit.InputsMoved, Verdicts.ExitCodeFor(result.Verdict.Verdict));
    }

    /// <summary>
    /// With no <c>test.inputs</c> every file git tracks is watched, a submodule's by its own index: one edited while the
    /// tests ran makes their verdict that the inputs moved.
    /// </summary>
    [Fact]
    public async Task AFileOfASubmoduleEditedMidRun_IsAnInputThatMoved()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var factory = new HarnessFactory();
        var path = temp.WriteFile("inner/fixture.txt", "fixture");

        await factory.InitializeGitRepositoryAsync(temp.Combine("inner"), token);
        await factory.CommitAllAsync(temp.Combine("inner"), "the fixture", token);
        await factory.InitializeGitRepositoryAsync(temp.Path, token);
        await factory.CommitAllAsync(temp.Path, "a submodule", token);

        var runner = new ScriptedRunner(() => File.WriteAllTextAsync(path, "rewritten while the suite ran", token), exitCode: 0, "All 42 tests passed");
        var result = await Service(factory, runner).RunAsync(Config(), Request(temp, Child()) with { Inputs = null }, token);

        Assert.Equal(LegVerdict.InputsMoved, result.Verdict.Verdict);
        Assert.Equal(["inner/fixture.txt"], result.Inputs!.Changed);
    }

    /// <summary>
    /// Tests whose inputs cannot be watched are not run: the refusal leaves before the suite is started, saying why in
    /// the words a leg ends unmeasured with, and no log of a run that never was is left. Run first and called
    /// unmeasured after, the whole suite was spent to learn what was known before it began.
    /// </summary>
    [Fact]
    public async Task TestsWhoseInputsCannotBeWatched_AreNotRun_AndTheRefusalSaysWhy()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");
        var runner = new ScriptedRunner(() => Task.CompletedTask, exitCode: 0, "tests passed");
        var kind = ScriptedWatchKind.Refusing();

        var refused = await Assert.ThrowsAsync<InputsUnwatchedException>(
            () => Service(factory, runner, watch: kind).RunAsync(Config(), Request(temp, Child()), TestContext.Current.CancellationToken));

        Assert.Equal(ScriptedWatchKind.Refused, refused.Message);
        Assert.Equal(ReachedVerdict.Of(LegVerdict.Unmeasured, ScriptedWatchKind.Refused), Verdicts.ForFailure(refused));
        Assert.Equal(1, kind.Starts);
        Assert.Null(runner.Started);
        Assert.Empty(new LegRecords(RunDirectory(temp), Leg).Logs(factory.FileSystem));
    }

    [Fact]
    public async Task InputsThatMoved_OutrankASuiteThatFailed()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var path = temp.WriteFile(Fixture, "fixture");

        var runner = new ScriptedRunner(
            () => File.WriteAllTextAsync(path, "moved", TestContext.Current.CancellationToken),
            exitCode: 1,
            "2 tests failed");

        var result = await Service(factory, runner).RunAsync(
            Config(),
            Request(temp, Child()),
            TestContext.Current.CancellationToken);

        // Not reported as failed even though the suite failed: what failed was a tree that never
        // existed, so the result says nothing about the code and calls for a different remedy.
        Assert.Equal(LegVerdict.InputsMoved, result.Verdict.Verdict);
        Assert.Contains(Fixture, result.Verdict.Detail, StringComparison.Ordinal);
        Assert.Equal(1, result.Phase!.ExitCode);

        // What the suite printed last is on the leg's line, for a reader whose log is on another host.
        Assert.Equal(["2 tests failed"], result.Entry.LogTail);
        Assert.Equal("test", result.Entry.TailPhase);
    }

    [Fact]
    public async Task AnInputSetThatCouldNotBeEstablished_IsUnmeasuredAndNeverClean()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        // Nothing declares inputs and the tree is not a git repository, so the default set — every
        // file git tracks — cannot be read at all. An empty list would fingerprint cleanly, which is
        // the one answer an unmeasured leg must not give.
        var request = Request(temp, Child("All 1 tests passed")) with { Inputs = null };

        var result = await Service(factory).RunAsync(Config(), request, TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Unmeasured, result.Verdict.Verdict);
        Assert.NotNull(result.Inputs);
        Assert.Equal(InputChange.Unmeasured, result.Inputs.Change);
        Assert.Equal(LegExit.InputsMoved, Verdicts.ExitCodeFor(result.Verdict.Verdict));
        Assert.True(result.Phase!.Passed, "the suite itself passed; it is the measurement that did not");
    }

    /// <summary>
    /// A test.inputs pattern under a directory named by what the system takes no file by - a '*' in its directory on Windows -
    /// leaves the leg unmeasured, saying the directory is none of the tree, as one that is not there does: no directory is
    /// at such a path for any process, so it is never listed as one whose look failed, nor its listing's refusal raised as a
    /// file failure the harness met. Windows' alone: Linux and macOS take '*' in a directory's name.
    /// </summary>
    [Fact]
    public async Task AnInputPatternUnderADirectoryNamedByWhatTheSystemTakesNoFileBy_IsUnmeasured()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses '*' in a directory's name.");

        using var temp = new TempDirectory();
        var given = Request(temp, Child("All 1 tests passed"));
        var request = given with
        {
            Inputs = null,
            LegSettings = new LegConfig
            {
                Os = given.LegSettings.Os,
                Processor = given.LegSettings.Processor,
                Config = given.LegSettings.Config,
                Test = new TestConfig { All = given.LegSettings.Test!.All, Inputs = ["fixtures/*/data.json"] },
            },
        };

        var result = await Service(new HarnessFactory()).RunAsync(Config(), request, TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Unmeasured, result.Verdict.Verdict);
        Assert.Equal(
            (InputChange.Unmeasured, "test.inputs names 'fixtures/*/data.json', and 'fixtures/*' is not a directory of this tree"),
            (result.Inputs!.Change, result.Inputs.Detail));
    }

    /// <summary>
    /// A keepOnFailure entry takes choices and classes, a file whose own name holds brackets among what it names, and one that
    /// matches nothing is said to name nothing.
    /// </summary>
    [Fact]
    public async Task AnEntryWithAChoice_KeepsEachOfItsAlternatives()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("build/out/a.log", "a");
        temp.WriteFile("build/out/a.xml", "b");
        temp.WriteFile("build/out/a.txt", "c");
        temp.WriteFile("build/out/[id].bin", "d");

        var kept = await Keep(new HarnessFactory().FileSystem, temp, ["out/*.{log,xml}", "out/[id].bin", "out/*.[ch]"], capBytes: 1024);

        Assert.Equal(["out/[id].bin", "out/a.log", "out/a.xml"], kept.Kept.Order(StringComparer.Ordinal));
        Assert.Equal(["out/*.[ch]"], kept.NamedNothing);
    }

    /// <summary>
    /// An entry is read from the directory it names, a <c>!</c> first there a character of a name; and one a name filled in
    /// leaves no pattern names nothing, or the file of that very path, never a failure of the keep: the verdict is reached.
    /// </summary>
    [Fact]
    public async Task AnEntryThatIsNoPatternOnceItsNamesAreFilledIn_NamesNothing_AndRaisesNothing()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("build/!a.log", "a");
        temp.WriteFile("build/b.log", "b");
        temp.WriteFile("build/app[1", "c");

        var kept = await Keep(new HarnessFactory().FileSystem, temp, ["{buildDir}/!*.log", "./!*.log"], capBytes: 1024);

        Assert.Equal(["!a.log"], kept.Kept);
        Assert.Empty(kept.NamedNothing);

        var fileSystem = new HarnessFactory().FileSystem;
        var build = temp.Combine("build");
        var paths = new LegPaths(temp.Path, build) { Product = Path.Combine(build, "app[1") };
        var found = DeclaredFiles.Find(fileSystem, ["{product}*.log", "{product}"], paths, build, build, "test.keepOnFailure");

        Assert.Equal(["app[1"], found.Files);
        Assert.Equal(["{product}*.log"], found.NamedNothing);
        Assert.False(DeclaredFiles.Names(PathCase.Nearest(fileSystem, build), ["{product}*.log"], paths, build, Path.Combine(build, "app[1.log"), "test.keepOnFailure"));
    }

    /// <summary>A test.inputs pattern watches the files of its directory in any case, a wildcard and a choice alike: one that moves while the suite runs is an input that moved.</summary>
    [Theory]
    [InlineData("data/*.json")]
    [InlineData("data/*.{json,xml}")]
    [InlineData("data/*.[j]son")]
    public async Task AnInputPattern_WatchesNamesInAnyCase(string input)
    {
        using var temp = new TempDirectory();
        temp.WriteFile("data/a.json", "a");
        var moves = temp.WriteFile("data/Cases.JSON", "b");

        var given = Request(temp, new TestInvocation { Runner = "tools/run-tests", Args = [], SuccessPattern = "tests passed" });
        var request = given with
        {
            Inputs = null,
            LegSettings = new LegConfig
            {
                Os = given.LegSettings.Os,
                Processor = given.LegSettings.Processor,
                Config = given.LegSettings.Config,
                Test = new TestConfig { All = given.LegSettings.Test!.All, Inputs = [input] },
            },
        };

        var runner = new ScriptedRunner(() => File.WriteAllTextAsync(moves, "moved", TestContext.Current.CancellationToken), 0, "All 1 tests passed");
        var result = await Service(new HarnessFactory(), runner).RunAsync(Config(), request, TestContext.Current.CancellationToken);

        Assert.Equal(InputChange.Moved, result.Inputs!.Change);
        Assert.Equal(["data/Cases.JSON"], result.Inputs.Changed);
    }

    /// <summary>
    /// A plain test.keepOnFailure entry named by what the system takes no file by - a '|' on Windows - names nothing, as one
    /// that is not there does, beside what the other entries keep: never a look that failed taken for a directory whose
    /// listing is said unreadable. Windows' alone: Linux and macOS take '|' in a name.
    /// </summary>
    [Fact]
    public async Task APlainEntryNamedByWhatTheSystemTakesNoFileBy_NamesNothing()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses '|' in a name.");

        using var temp = new TempDirectory();
        temp.WriteFile("build/out/a.txt", "a");

        var kept = await Keep(new HarnessFactory().FileSystem, temp, ["out", "a|b"], capBytes: 1024);

        Assert.Equal(["out/a.txt"], kept.Kept);
        Assert.Equal(["a|b"], kept.NamedNothing);
        Assert.Empty(kept.Unreadable);
        Assert.Empty(kept.UnreadableDirectories);
    }

    [Fact]
    public async Task AnInputThatCouldNotBeRead_IsUnmeasuredAndNeverClean()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses a read while another program holds the file open.");

        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var path = temp.WriteFile(Fixture, "held");

        using var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);

        var result = await Service(factory).RunAsync(
            Config(),
            Request(temp, Child("All 1 tests passed")),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Unmeasured, result.Verdict.Verdict);
        Assert.NotNull(result.Inputs);
        Assert.Contains(Fixture, result.Inputs.Changed);
    }

    [Fact]
    public async Task ALegsOwnFilterExclusionsAndLabels_ReachTheRunner()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");

        var request = Request(temp, Child("All 1 tests passed"), filterArg: "-R", excludeArg: "-LE", labelArg: "-L") with
        {
            Filters = ["parser"],
            Excludes = ["slow"],
            Labels = ["unit"],
        };

        var result = await Service(factory).RunAsync(Config(), request, TestContext.Current.CancellationToken);

        Assert.Equal(["-R", "parser", "-LE", "slow", "-L", "unit"], result.Command.Arguments.TakeLast(6));
        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
    }

    /// <summary>
    /// A leg in a host's copy of the repository leaves out the invocation's remoteExcludes beside those it
    /// is asked to; a leg this machine runs leaves out only those it is asked to.
    /// </summary>
    [Theory]
    [InlineData(true, new[] { "-LE", "slow", "-LE", "git-state" })]
    [InlineData(false, new[] { "-LE", "slow" })]
    public async Task ALegInAHostsCopy_LeavesOutTheRemoteExcludes_AndOneHereDoesNot(bool remote, string[] expected)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");

        var request = Request(temp, Child("All 1 tests passed"), excludeArg: "-LE", remoteExcludes: ["git-state"]) with
        {
            Excludes = ["slow"],
            InCopy = remote,
        };

        var result = await Service(factory).RunAsync(Config(), request, TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Equal(expected, result.Command.Arguments.TakeLast(expected.Length));
        Assert.DoesNotContain("git-state", result.Command.Arguments.SkipLast(expected.Length));
    }

    /// <summary>
    /// A leg that runs inside an isolation leaves out the tests that start one of their own, which the system makes none of there, and names them as not run in its
    /// entry and on its line, though it passed; a leg that runs in none runs them, and says nothing of them. Red where they are left out unsaid, or run inside.
    /// </summary>
    [Theory]
    [InlineData(true, new[] { "-LE", "slow", "-LE", "contains" }, new[] { "what ownIsolation names 'contains' (its runner's tests cannot be listed)" })]
    [InlineData(false, new[] { "-LE", "slow" }, new string[0])]
    public async Task ALegInsideAnIsolation_LeavesOutTheTestsThatStartOne_AndNamesThemAsNotRun(bool isolated, string[] expected, string[] notRun)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");
        var request = Request(temp, Child("All 1 tests passed"), excludeArg: "-LE", ownIsolation: ["contains"]) with { Excludes = ["slow"] };
        using var held = isolated ? PhaseIsolation.Enter(new ProcessIsolation(new PassThroughMechanism(), IsolationProfile.Nothing), WindowsDouble.Disks()) : null;

        var result = await Service(factory).RunAsync(Config(), request, TestContext.Current.CancellationToken);

        Assert.True(result.Verdict.Verdict == LegVerdict.Passed, result.Verdict.Detail);
        Assert.Equal(expected, result.Command.Arguments.TakeLast(expected.Length));
        Assert.Equal(notRun, result.Entry.NotRunIsolated);
        var report = LedgerReport.From([result.Entry], durationWarningFactor: 0);
        Assert.Equal(notRun, Assert.Single(report.Lines).NotRunIsolated);
        Assert.Equal(
            isolated,
            string.Join('\n', report.Render()).Contains("not run, so not proved here, for each needs an isolation of its own and this leg ran inside one: what ownIsolation names 'contains'", StringComparison.Ordinal));
    }

    /// <summary>
    /// A host's leg refused over its remoteExcludes says so, naming them, since nobody typed them; one
    /// refused over what was asked says only that, and a leg this machine runs is never given them.
    /// </summary>
    [Fact]
    public void ARefusalOverTheRemoteExcludes_NamesThem()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");

        var service = Service(factory);
        var remote = Request(temp, Child("All 1 tests passed"), excludeArg: "-LE", remoteExcludes: ["git-state", " "]) with { InCopy = true };

        var overThem = Assert.Throws<HarnessException>(() => service.Check(Config(), remote with { Excludes = ["slow"] }));
        var overWhatWasAsked = Assert.Throws<HarnessException>(() => service.Check(Config(), remote with { Excludes = [""] }));

        Assert.Contains("refused over the test settings' remoteExcludes - git-state,   -", overThem.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("remoteExcludes", overWhatWasAsked.Message, StringComparison.Ordinal);
        service.Check(Config(), remote with { Excludes = ["slow"], InCopy = false });
    }

    /// <summary>
    /// A host's leg asked for a label its remoteExcludes leave out would choose no test, which ctest says only once the
    /// leg has been built: refused before the build, naming the leg and the remoteExcludes. A leg this machine runs is
    /// not given them, and runs as asked.
    /// </summary>
    [Fact]
    public void ALabelTheRemoteExcludesLeaveOut_IsRefusedBeforeTheBuild_NamingTheLeg()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var service = Service(factory);
        var ctest = new TestInvocation { Runner = "ctest", Args = ["--test-dir", "{buildDir}"], SuccessPattern = "tests passed" };
        var request = Request(temp, ctest, excludeArg: "-LE", labelArg: "-L", remoteExcludes: ["git-state"]) with { Labels = ["git-state"] };

        var refusal = Assert.Throws<HarnessException>(() => service.Check(Config(), request with { InCopy = true }));

        Assert.Equal(HarnessExit.UsageError, refusal.ExitCode);
        Assert.StartsWith(
            "The label 'git-state', given with -L, chooses only tests carrying a label that matches it, and the exclusion "
            + "'git-state', given with -LE, leaves every one of them out, so ctest would choose no test",
            refusal.Message,
            StringComparison.Ordinal);
        Assert.EndsWith(
            $"It is refused over the test settings' remoteExcludes - git-state - which leg '{Leg}' is given beside what "
            + "--exclude gives, as every leg a host runs is.",
            refusal.Message,
            StringComparison.Ordinal);
        service.Check(Config(), request);
    }

    /// <summary>
    /// fvm hands what it is given to cmd.exe on Windows, which reads a '|' as its own: several filter units joined for the
    /// Flutter tests it starts are refused there before the build, naming the argument and what to start instead, as no
    /// test runner is started with what cmd would read again; one unit, or a leg on Linux, where no cmd.exe reads them,
    /// passes.
    /// </summary>
    [Fact]
    public void SeveralUnitsJoinedForWhatFvmStartsOnWindows_AreRefusedBeforeTheBuild_AndPassWhereNoCmdReadsThem()
    {
        using var temp = new TempDirectory();
        var service = Service(new HarnessFactory());
        var fvm = new TestInvocation { Runner = "fvm", Args = ["flutter", "test"], SuccessPattern = "All tests passed" };
        var request = Request(temp, fvm, filterArg: "--name") with { Filters = ["parser", "lexer"] };

        var refusal = Assert.Throws<HarnessException>(() => service.Check(Config(), request));

        Assert.Equal(
            (HarnessExit.UsageError,
                "cmd.exe reads again what 'fvm' is given, and one argument of it - 'parser|lexer' - holds what cmd reads as its own: "
                + $"one of {BatchFiles.Said}. No test was run. Start the program that 'fvm' starts instead."),
            (refusal.ExitCode, refusal.Message));
        service.Check(Config(), request with { Filters = ["parser"] });
        service.Check(Config(), request with { PlatformKey = PlatformNames.Linux });
    }

    /// <summary>
    /// A test invocation naming one of the leg's compilers passes the check made before the build - the build is what
    /// identifies the compiler, so the name stands until then - and is filled in once the leg is built, with what its
    /// build identified. Where the build identified none, the leg is refused before its runner starts, saying why; and
    /// where no build of the leg ever identifies one - it builds nothing, or another tool than CMake builds its project
    /// - at the check, before the build that would have cost.
    /// </summary>
    [Fact]
    public async Task ATestInvocationNamingTheLegsCompiler_PassesTheCheckBeforeTheBuild_AndIsFilledInOnceTheLegIsBuilt()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var service = Service(factory);
        var token = TestContext.Current.CancellationToken;
        var gcc = Path.Combine(temp.Path, "toolchain", "bin", "gcc");
        var engine = new ProjectConfig { Name = "engine", Type = "cmake" };

        temp.WriteFile(Fixture, "fixture");

        var request = Request(temp, Child("--cc", "{compiler_C}", "tests passed")) with
        {
            Project = engine,
            Compilers = LegCompilers.Of(new Dictionary<string, LegCompiler> { ["C"] = LegCompiler.Of(gcc) }),
        };

        service.Check(Config(), request);

        var result = await service.RunAsync(Config(), request, token);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Contains($"[{gcc}]", await File.ReadAllLinesAsync(result.LogFile, token));

        // What the build identified is the build's to say: none for the language named is refused once it is built.
        var none = request with { Compilers = LegCompilers.Of(new Dictionary<string, LegCompiler> { ["CXX"] = LegCompiler.Of(gcc) }) };

        service.Check(Config(), none);

        var unidentified = await Assert.ThrowsAsync<HarnessException>(() => service.RunAsync(Config(), none, token));

        Assert.Equal(HarnessExit.ConfigInvalid, unidentified.ExitCode);
        Assert.Equal("test.args names '{compiler_C}', and the leg's build identified no C compiler.", unidentified.Message);

        // Nothing given to read it by is refused once built too, and not before: the check has nothing to say of it yet.
        service.Check(Config(), request with { Compilers = null });

        Assert.Contains(
            "and nothing here reads which compiler the leg's build identified",
            (await Assert.ThrowsAsync<HarnessException>(() => service.RunAsync(Config(), request with { Compilers = null }, token))).Message,
            StringComparison.Ordinal);

        // No build of these ever identifies one, which the configuration says: refused at the check.
        var managed = Assert.Throws<HarnessException>(() => service.Check(Config(), request with { Project = new ProjectConfig { Name = "app", Type = "dotnet" } }));
        var nothing = Assert.Throws<HarnessException>(() => service.Check(Config(), request with { Project = null }));

        Assert.Equal(HarnessExit.ConfigInvalid, managed.ExitCode);
        Assert.Equal(
            "test.args names '{compiler_C}', and project 'app' is built by dotnet, which identifies no compiler: only a build CMake configures records one.",
            managed.Message);
        Assert.Equal("test.args names '{compiler_C}', and its leg builds nothing, so no build identifies a compiler.", nothing.Message);
    }

    /// <summary>
    /// ctest that found no test to run says so in the detail of a leg that did not pass, whichever way it ended:
    /// exiting 8 under --no-tests=error, or 0 with its success pattern unmatched, as measured with ctest 4.3.2 - and
    /// 0 too where it was given no option at all and found no test configuration. Another runner printing the same
    /// line is not read as ctest, a leg whose success pattern matched passed as it declared, and a ctest that failed
    /// without the line, or printed it beside the summary of tests that ran - a test running ctest itself - is not
    /// read as one that found none.
    /// </summary>
    [Theory]
    [InlineData("ctest", 8, "tests passed", "No tests were found!!!", LegVerdict.Failed, "test exited 8: " + NoTestFound)]
    [InlineData("CTEST.EXE", 0, "tests passed", "No tests were found!!!", LegVerdict.Unwitnessed, "test exited 0 and its success pattern never matched its output: " + NoTestFound)]
    [InlineData("ctest", 0, "tests passed", "No test configuration file found!", LegVerdict.Unwitnessed, "test exited 0 and its success pattern never matched its output: " + NoTestFound)]
    [InlineData("tools/run-tests", 8, "tests passed", "No tests were found!!!", LegVerdict.Failed, "test exited 8")]
    [InlineData("ctest", 0, "were found", "No tests were found!!!", LegVerdict.Passed, "")]
    [InlineData("ctest", 8, "tests passed", "The following tests FAILED", LegVerdict.Failed, "test exited 8")]
    [InlineData("ctest", 8, "All tests passed", "No tests were found!!!\n50% tests passed, 1 tests failed out of 2", LegVerdict.Failed, "test exited 8")]
    public async Task CtestThatFoundNoTest_SaysSoInTheLegsDetail(
        string program,
        int exitCode,
        string successPattern,
        string output,
        LegVerdict verdict,
        string detail)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");

        var result = await Service(factory, new ScriptedRunner(() => Task.CompletedTask, exitCode, output)).RunAsync(
            Config(),
            Request(temp, new TestInvocation { Runner = program, Args = [], SuccessPattern = successPattern }),
            TestContext.Current.CancellationToken);

        Assert.Equal((verdict, detail), (result.Verdict.Verdict, result.Verdict.Detail));
    }

    /// <summary>
    /// A dart test that passed in the words of a reporter it chose by where it ran says so in the detail of the unwitnessed
    /// leg, with the option that names one; no other end does: a red run, one its pattern read, one that said nothing of it.
    /// </summary>
    /// <param name="exitCode">What the run exits with.</param>
    /// <param name="output">What it printed.</param>
    /// <param name="verdict">The leg's verdict.</param>
    /// <param name="said">The line its detail names; none where it names none.</param>
    [Theory]
    [InlineData(0, "::group::✅ Passing tests\n✅ b\n::endgroup::\n\n🎉 1 test passed, 1 skipped.", LegVerdict.Unwitnessed, "🎉 1 test passed, 1 skipped.")]
    [InlineData(0, "::warning::3 tests passed, 1 flaky.", LegVerdict.Unwitnessed, "::warning::3 tests passed, 1 flaky.")]
    [InlineData(0, "+2 ~1: All other tests passed!", LegVerdict.Unwitnessed, "+2 ~1: All other tests passed!")]
    [InlineData(0, "nothing was said", LegVerdict.Unwitnessed, null)]
    [InlineData(0, "00:00 +1 ~1: All tests passed!", LegVerdict.Passed, null)]
    [InlineData(1, "::error::2 tests passed, 2 failed, 2 skipped.", LegVerdict.Failed, null)]
    public async Task ADartTestThatChoseItsReporter_SaysSoInTheUnwitnessedLegsDetail(int exitCode, string output, LegVerdict verdict, string? said)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");

        var result = await Service(factory, new ScriptedRunner(() => Task.CompletedTask, exitCode, output.Split('\n'))).RunAsync(
            Config(),
            Request(temp, new TestInvocation { Runner = "dart", Args = ["test"], SuccessPattern = "All tests passed!" }),
            TestContext.Current.CancellationToken);

        var ended = verdict switch
        {
            LegVerdict.Passed => string.Empty,
            LegVerdict.Failed => "test exited 1",
            _ => "test exited 0 and its success pattern never matched its output",
        };

        Assert.Equal(
            (verdict, said is null
                ? ended
                : $"{ended}: it ended '{said}', in the words of a reporter dart test and flutter test choose by themselves where they run - "
                    + "'github' where GITHUB_ACTIONS is true, 'failures-only' under a coding agent - so its args name the one the "
                    + "pattern reads: '--reporter=expanded'"),
            (result.Verdict.Verdict, result.Verdict.Detail));
    }

    [Fact]
    public async Task ACountPatternThatIsNotARegularExpression_IsRefusedBeforeAnythingRuns()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(factory).RunAsync(
            Config(),
            Request(temp, Child("All 1 tests passed"), countPattern: "All (?<total>"),
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.ConfigInvalid, refusal.ExitCode);
        Assert.False(Directory.Exists(Path.Combine(RunDirectory(temp), Leg)), "the leg ran before its configuration was read");
    }

    /// <summary>
    /// The check a leg makes before it builds refuses what the run itself would, as the run refuses it -
    /// tests that cannot be given as asked, a leg with no tests to run, and a count or success pattern
    /// that is not a regular expression - and starts nothing to learn it; tests that can be given pass it.
    /// </summary>
    [Fact]
    public async Task TheCheckBeforeABuild_RefusesWhatTheRunWould_AndStartsNothing()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");

        var runner = new ScriptedRunner(() => Task.CompletedTask, 0, "tests passed");
        var service = Service(factory, runner);
        var given = Request(temp, Child("All 1 tests passed"), excludeArg: "-LE") with { Excludes = ["slow"] };

        service.Check(Config(), given);

        var untested = new LegConfig { Os = PlatformNames.Windows, Processor = PlatformNames.X64, Config = "release" };

        var refusals = new[]
        {
            given with { Excludes = [""] },
            given with { LegSettings = untested },
            Request(temp, Child("All 1 tests passed"), countPattern: "All (?<total>"),
            Request(temp, Child("All 1 tests passed"), successPattern: "tests (passed"),
        };

        foreach (var refused in refusals)
        {
            var check = Assert.Throws<HarnessException>(() => service.Check(Config(), refused));
            var run = await Assert.ThrowsAsync<HarnessException>(() => service.RunAsync(Config(), refused, TestContext.Current.CancellationToken));

            Assert.Equal(run.ExitCode, check.ExitCode);
            Assert.Equal(run.Message, check.Message);
        }

        Assert.Null(runner.Started);
    }

    [Fact]
    public void ACountPatternWithNoNamedGroup_FallsBackToItsFirstCapture()
    {
        var pattern = TestService.CompileCountPattern(@"Ran (\d+) cases");

        Assert.Equal(17, TestService.CountFrom(pattern, PhaseOutput.Of("Ran 17 cases\n")));
        Assert.Null(TestService.CountFrom(pattern, PhaseOutput.Of("nothing to count")));
        Assert.Null(TestService.CountFrom(null, PhaseOutput.Of("Ran 17 cases")));
    }

    /// <summary>
    /// A count pattern is matched against each line as the log keeps it, as every pattern read from a phase's output is:
    /// the first line it matches says the count, whatever ended it, and nothing after it is read; and a pattern that only
    /// matches across a line break counts nothing.
    /// </summary>
    [Fact]
    public void ACountPattern_IsMatchedAgainstEachLine_AndTheFirstItMatchesSaysTheCount()
    {
        var pattern = TestService.CompileCountPattern(@"^(?<total>\d+) tests? ran$");

        Assert.Equal(12, TestService.CountFrom(pattern, PhaseOutput.Of("setting up\r\n12 tests ran\r\n3 tests ran\r\n")));
        Assert.Equal(
            12,
            TestService.CountFrom(
                pattern,
                new PhaseOutputTests.ReadUpTo(line => line.EndsWith(" ran", StringComparison.Ordinal), "setting up", "12 tests ran", "3 tests ran")));
        Assert.Null(TestService.CountFrom(TestService.CompileCountPattern(@"ran\n(\d+)"), PhaseOutput.Of("ran\n12\n")));
    }

    /// <summary>
    /// A count pattern that captures a part counts each time it matches, added up, as VSTest counts each project's tests
    /// apart, and on one line where two end at once, as <c>dotnet test</c> wrote: nothing where it matches nothing, and
    /// nothing where one of the parts is no count, or they are too many to hold.
    /// </summary>
    [Theory]
    [InlineData("Passed!  - Failed: 0, Total:     2, Duration: 6 msPassed!  - Failed: 0, Total:     1, Duration: 6 ms - T.dll\n - U.dll\n", 3)]
    [InlineData("Passed! Total:  12\nnoise\r\nFailed! Total:  3\nPassed! Total: 0", 15)]
    [InlineData("Total: 0", 0)]
    [InlineData("nothing ran", null)]
    [InlineData("Total: 12\nTotal: 99999999999", null)]
    [InlineData("Total: 2147483647\nTotal: 1", null)]
    [InlineData("Total: 2147483646\nTotal: 1", int.MaxValue)]
    public void ACountPatternsParts_AreAddedUp(string output, int? count)
        => Assert.Equal(count, TestService.CountFrom(TestService.CompileCountPattern(@"Total:\s+(?<part>\d+)"), PhaseOutput.Of(output)));

    /// <summary>A count pattern that says which group is the total has that one be it, whatever else it captures under any name.</summary>
    [Theory]
    [InlineData("Ran 7 of 12\nRan 4 of 12\n", 12)]
    [InlineData("nothing ran", null)]
    public void ACountPatternThatNamesItsTotal_HasItBeTheCount_ThoughItNamesAPartToo(string output, int? count)
        => Assert.Equal(count, TestService.CountFrom(TestService.CompileCountPattern(@"Ran (?<part>\d+) of (?<total>\d+)"), PhaseOutput.Of(output)));

    /// <summary>
    /// A count never changes a verdict: output that could not be read back leaves the count unknown, and the leg it was
    /// only ever measuring with the verdict it reached.
    /// </summary>
    [Fact]
    public void ACountOfOutputThatCouldNotBeReadBack_IsUnknown()
        => Assert.Null(TestService.CountFrom(TestService.CompileCountPattern(@"(?<total>\d+) tests? ran"), new PhaseOutputTests.Unread()));

    /// <summary>
    /// A runner named by a relative path is the tree's own, read from the tree root as every other
    /// relative path in the test settings is - never from wherever this process began, which for a
    /// leg on a worktree is the main checkout and its copy of the script.
    /// </summary>
    [Fact]
    public async Task ARunnerNamedByARelativePath_IsReadFromTheLegsOwnTree()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");

        var runner = new ScriptedRunner(() => Task.CompletedTask, 0, "tests passed");

        var result = await Service(factory, runner).RunAsync(
            Config(),
            Request(temp, new TestInvocation { Runner = "tools/run-tests", Args = [], SuccessPattern = "tests passed" }),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Equal(Path.Combine(temp.Path, "tools", "run-tests"), runner.Started?.FileName);
    }

    /// <summary>
    /// And from the directory the runner starts in, where it names one: './run-tests' started in
    /// 'tests/integration' is that directory's script, as the shell somebody types it in reads it.
    /// </summary>
    [Fact]
    public async Task ARunnerNamedByARelativePath_IsReadFromTheDirectoryItStartsIn()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");
        Directory.CreateDirectory(temp.Combine("tests", "integration"));

        var runner = new ScriptedRunner(() => Task.CompletedTask, 0, "tests passed");

        var result = await Service(factory, runner).RunAsync(
            Config(),
            Request(temp, new TestInvocation
            {
                Runner = "./run-tests",
                Args = [],
                WorkingDirectory = "tests/integration",
                SuccessPattern = "tests passed",
            }),
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Equal(Path.Combine(temp.Path, "tests", "integration", "run-tests"), runner.Started?.FileName);
    }

    /// <summary>
    /// A working directory rooted but not whole - '\tests' on Windows, the root of the current drive -
    /// is made whole against the tree's own drive, so a relative runner is read from a directory
    /// every part of the run agrees on, instead of the start refusing to anchor it to anything.
    /// </summary>
    [Fact]
    public async Task AWorkingDirectoryRootedButNotWhole_IsReadAgainstTheTreesOwnDrive()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has a path rooted at no drive.");

        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");

        var runner = new ScriptedRunner(() => Task.CompletedTask, 0, "tests passed");

        var result = await Service(factory, runner).RunAsync(
            Config(),
            Request(temp, new TestInvocation
            {
                Runner = "./run-tests",
                Args = [],
                WorkingDirectory = @"\integration",
                SuccessPattern = "tests passed",
            }),
            TestContext.Current.CancellationToken);

        var drive = Path.GetPathRoot(temp.Path)!;

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Equal(Path.Combine(drive, "integration", "run-tests"), runner.Started?.FileName);
    }

    /// <summary>
    /// The tests' sampling knows the repository's other trees on the machine, as a build's does: a shared tool working in
    /// another tree's build directory of this leg's variant while the tests run is named as that tree's leg's, never
    /// warned of as one no declared leg accounts for.
    /// </summary>
    [Fact]
    public async Task ASharedToolWorkingInAnotherTreesBuildDirectory_IsNamedAsThatTreesLeg_WhileTheTestsRun()
    {
        using var temp = new TempDirectory();
        using var other = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");
        var config = Config();
        config.BuildConfigs["release"] = new BuildConfiguration();
        config.Legs[Leg] = new LegConfig { Os = PlatformNames.Windows, Processor = PlatformNames.X64, Config = "release" };
        config.Contention.SharedResourceTools.Add("toolcc");
        var theirs = VariantKey.For(config, config.Legs[Leg], PlatformNames.Windows).DirectoryUnder(other.Path);
        var table = new QuietProcessTable(new SampledProcess(7001, 9999, "toolcc", DateTimeOffset.UnixEpoch, $"toolcc \"{Path.Combine(theirs, "a.o")}\""));

        var result = await Service(factory, processTable: table).RunAsync(
            config,
            Request(temp, Child("tests passed"), successPattern: "tests passed") with
            {
                Beside = new RepositoryTreesFound([new RepositoryTree(other.Path, "worktree o1/xa")]),
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Contains($"working in the build directory of worktree o1/xa's leg '{Leg}'", factory.StandardError.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A dotnet test whose args name what its leg's build is given starts with it, in the environment the leg is built in,
    /// below the invocation's own, and passes where MSBuild says it ran what that build made. One whose args do not is
    /// given none of it, and runs as it is written - said where its leg has such a build, and not where it has none.
    /// </summary>
    [Theory]
    [InlineData(new[] { "test", "{buildProject}", "--no-build", "{buildArgs}" }, true, new[] { "test", "/tree/App.slnx", "--no-build", "-p:ArtifactsPath=out", "-p:Marked=yes" }, "built", false)]
    [InlineData(new[] { "test", "{buildProject}" }, true, new[] { "test", "/tree/App.slnx" }, null, true)]
    [InlineData(new[] { "test" }, false, new[] { "test" }, null, false)]
    public async Task ADotnetTest_StartsWithWhatItsLegsBuildIsGiven_WhereItsArgsNameIt(string[] args, bool builds, string[] started, string? made, bool warned)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        temp.WriteFile(Fixture, "fixture");

        var tested = Says(temp, factory, made: ["T.dll"]);
        var runner = new ScriptedRunner(
            () =>
            {
                MSBuildWords.Say(tested, Path.GetFullPath("/tree/App.csproj"), Output(temp, "T.dll"));

                return Task.CompletedTask;
            },
            0,
            "tests passed");
        var invocation = new TestInvocation
        {
            Runner = "dotnet",
            Args = [.. args],
            Env = new EnvironmentVariables { ["Flavor"] = "its own" },
            SuccessPattern = "tests passed",
        };

        var result = await Service(factory, runner).RunAsync(
            Config(),
            Request(temp, invocation) with { Build = builds ? Built : null },
            TestContext.Current.CancellationToken);

        Assert.Equal((LegVerdict.Passed, string.Empty), (result.Verdict.Verdict, result.Verdict.Detail));
        Assert.Equal(made is null ? started : [.. started, MSBuildWitness.TestedArgument(Built.Project, "test")], runner.Started!.Arguments);
        Assert.Equal("its own", Assert.Single(runner.Started.Environment, variable => string.Equals(variable.Key, "Flavor", StringComparison.OrdinalIgnoreCase)).Value);
        Assert.Equal(made, runner.Started.Environment.GetValueOrDefault("Made"));
        Assert.Equal(made is null ? null : MSBuildWords.In(temp.Combine("build", "x86_64-msvc-release"), "=witness.targets"), runner.Started.Environment.GetValueOrDefault(MSBuildWitness.Imports));
        Assert.DoesNotContain("DssHarnessLegsBuilds", runner.Started.Environment.Keys);
        Assert.Equal(
            warned,
            factory.StandardError.ToString().Contains(
                $"{Leg}: nothing holds its dotnet test to the build this leg made: its args do not name '{{buildArgs}}', so what "
                + "it tests may be built again, or be what another build left; to test the leg's own build - every test of the "
                + "file it builds, fewer by a filter - its args after 'test' name '{buildProject}', '--no-build', "
                + "'{buildArgs}' - on Microsoft.Testing.Platform, '--solution' or '--project' ahead of them and "
                + "'--no-launch-profile' after ('dssharness help config')",
                StringComparison.Ordinal));
    }

    /// <summary>
    /// A dotnet test on Microsoft.Testing.Platform whose test applications write xUnit v3's own report - asked for before
    /// <c>--</c> or after it - is started to run them one at a time, last of its own arguments, as each of its shards is:
    /// xUnit v3 names that report by the microsecond each application started in, in the one results directory the run gives
    /// them all, so two started together write one file and one report is lost. Microsoft's TRX extension's report is no
    /// such report, a dotnet test on VSTest is given no option it does not take, and a command that gives one at a time
    /// already keeps its own words. What is started is what the leg's result says was.
    /// </summary>
    /// <param name="platform">Whether global.json puts dotnet test on Microsoft.Testing.Platform.</param>
    /// <param name="args">The invocation's args.</param>
    /// <param name="started">What dotnet test is started with.</param>
    [Theory]
    [InlineData(true, new[] { "test", "--report-xunit-trx" }, new[] { "test", "--report-xunit-trx", "--max-parallel-test-modules", "1" })]
    [InlineData(true, new[] { "test", "--", "--report-xunit-trx" }, new[] { "test", "--max-parallel-test-modules", "1", "--", "--report-xunit-trx" })]
    [InlineData(true, new[] { "test", "--report-trx" }, new[] { "test", "--report-trx" })]
    [InlineData(true, new[] { "test", "--max-parallel-test-modules", "1", "--report-xunit-trx" }, new[] { "test", "--max-parallel-test-modules", "1", "--report-xunit-trx" })]
    [InlineData(false, new[] { "test", "--report-xunit-trx" }, new[] { "test", "--report-xunit-trx" })]
    public async Task ADotnetTestWhoseApplicationsWriteXunitsReport_RunsThemOneAtATime_OnThePlatform(bool platform, string[] args, string[] started)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        temp.WriteFile(Fixture, "fixture");
        temp.WriteFile("global.json", platform ? """{ "test": { "runner": "Microsoft.Testing.Platform" } }""" : """{ "sdk": {} }""");

        var runner = new ScriptedRunner(() => Task.CompletedTask, 0, "tests passed");
        var result = await Service(factory, runner).RunAsync(
            Config(),
            Request(temp, new TestInvocation { Runner = "dotnet", Args = [.. args], SuccessPattern = "tests passed" }),
            TestContext.Current.CancellationToken);

        Assert.Equal((LegVerdict.Passed, string.Empty), (result.Verdict.Verdict, result.Verdict.Detail));
        Assert.Equal(started, runner.Started!.Arguments);
        Assert.Equal(started, result.Command.Arguments);
    }

    /// <summary>
    /// A dotnet test on Microsoft.Testing.Platform whose test applications write xUnit v3's own report, and whose args give
    /// another number of them at once, is refused before anything is built for it, naming what they give: the number is
    /// never put aside unsaid.
    /// </summary>
    [Fact]
    public void ADotnetTestWhoseApplicationsWriteXunitsReport_GivenAnotherNumberAtOnce_IsRefusedBeforeTheBuild()
    {
        using var temp = new TempDirectory();

        temp.WriteFile("global.json", """{ "test": { "runner": "Microsoft.Testing.Platform" } }""");

        var refused = Assert.Throws<HarnessException>(() => Service(new HarnessFactory()).Check(
            Config(),
            Request(temp, new TestInvocation { Runner = "dotnet", Args = ["test", "--max-parallel-test-modules", "4", "--", "--report-xunit-trx"], SuccessPattern = "ok" })));

        Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
        Assert.Equal(
            "The leg's dotnet test gives --max-parallel-test-modules '4' while its test applications write xUnit v3's own report "
                + "('--report-xunit-trx'), which xUnit v3 names by the microsecond each application started in, in the one results "
                + "directory they share: two started together write one file, and the report of one of them is lost. No test was "
                + "run; give it 1, or leave it out, and each report is kept.",
            refused.Message);
    }

    /// <summary>
    /// Where a response file the args name asks for xUnit v3's own report - before <c>--</c>, as dotnet reads one, or after
    /// it, as each application does: a line each, trimmed, none that is blank or starts with a <c>#</c> - the test applications
    /// run one at a time too, and a file that gives one at a time already keeps its own words. A file that is not there
    /// gives nothing: dotnet refuses it before any test runs. Before dotnet's own arguments end, a file is read as dotnet
    /// reads one, a file a line names in turn, and a -- among its lines ends its own there, so the one at a time lands before
    /// the file; after them, as each application reads one - the words of each line, a double quote holding white space in
    /// one and left out, the option in any spelling it reads, a file a word names in turn - and a file it refuses, one that
    /// names itself or holds a quote it does not close, asks nothing.
    /// </summary>
    /// <param name="args">The invocation's args.</param>
    /// <param name="held">What <c>a.rsp</c>, at the tree's root, holds.</param>
    /// <param name="started">What dotnet test is started with.</param>
    [Theory]
    [InlineData(new[] { "test", "@a.rsp" }, "--report-xunit-trx\n", new[] { "test", "@a.rsp", "--max-parallel-test-modules", "1" })]
    [InlineData(new[] { "test", "--", "@a.rsp" }, "# a line of its own\r\n   --report-xunit-junit   \r\n", new[] { "test", "--max-parallel-test-modules", "1", "--", "@a.rsp" })]
    [InlineData(new[] { "test", "@a.rsp" }, "--max-parallel-test-modules\n1\n--report-xunit-trx\n", new[] { "test", "@a.rsp" })]
    [InlineData(new[] { "test", "@a.rsp" }, "--max-parallel-test-modules\n# 4\n1\n--report-xunit-trx\n", new[] { "test", "@a.rsp" })]
    [InlineData(new[] { "test", "@b.rsp" }, "--report-xunit-trx\n", new[] { "test", "@b.rsp" })]
    [InlineData(new[] { "test", "--", "@a.rsp" }, "--no-progress --report-xunit-trx\n", new[] { "test", "--max-parallel-test-modules", "1", "--", "@a.rsp" })]
    [InlineData(new[] { "test", "--", "@a.rsp" }, "\"--report-xunit-trx\"\n", new[] { "test", "--max-parallel-test-modules", "1", "--", "@a.rsp" })]
    [InlineData(new[] { "test", "--", "@a.rsp" }, "-Report-Xunit-Trx\n", new[] { "test", "--max-parallel-test-modules", "1", "--", "@a.rsp" })]
    [InlineData(new[] { "test", "--", "@a.rsp" }, "--no-progress @c.rsp\n", new[] { "test", "--max-parallel-test-modules", "1", "--", "@a.rsp" })]
    [InlineData(new[] { "test", "@a.rsp" }, "@c.rsp\n", new[] { "test", "@a.rsp", "--max-parallel-test-modules", "1" })]
    [InlineData(new[] { "test", "@a.rsp" }, "--\n--report-xunit-trx\n", new[] { "test", "--max-parallel-test-modules", "1", "@a.rsp" })]
    [InlineData(new[] { "test", "--", "@a.rsp" }, "@a.rsp\n--report-xunit-trx\n", new[] { "test", "--", "@a.rsp" })]
    [InlineData(new[] { "test", "--", "@a.rsp" }, "\"--report-xunit-trx\n", new[] { "test", "--", "@a.rsp" })]
    public async Task ADotnetTestWhoseResponseFileAsksForXunitsReport_RunsItsApplicationsOneAtATime(string[] args, string held, string[] started)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        temp.WriteFile(Fixture, "fixture");
        temp.WriteFile("global.json", """{ "test": { "runner": "Microsoft.Testing.Platform" } }""");
        temp.WriteFile("a.rsp", held);
        temp.WriteFile("c.rsp", "--report-xunit-trx\n");

        var runner = new ScriptedRunner(() => Task.CompletedTask, 0, "tests passed");
        var result = await Service(factory, runner).RunAsync(
            Config(),
            Request(temp, new TestInvocation { Runner = "dotnet", Args = [.. args], SuccessPattern = "tests passed" }),
            TestContext.Current.CancellationToken);

        Assert.Equal(started, runner.Started!.Arguments);
        Assert.Equal(started, result.Command.Arguments);
    }

    /// <summary>
    /// A response file that asks for xUnit v3's own report and gives another number of applications at once is refused
    /// before anything is built, naming the report and the file it is in.
    /// </summary>
    [Fact]
    public void ADotnetTestWhoseResponseFileAsksForXunitsReport_GivenAnotherNumberAtOnce_IsRefusedBeforeTheBuild()
    {
        using var temp = new TempDirectory();

        temp.WriteFile("global.json", """{ "test": { "runner": "Microsoft.Testing.Platform" } }""");
        temp.WriteFile("a.rsp", "--max-parallel-test-modules\n4\n--report-xunit-trx\n");

        var refused = Assert.Throws<HarnessException>(() => Service(new HarnessFactory()).Check(
            Config(),
            Request(temp, new TestInvocation { Runner = "dotnet", Args = ["test", "@a.rsp"], SuccessPattern = "ok" })));

        Assert.Equal(
            (HarnessExit.UsageError,
                "The leg's dotnet test gives --max-parallel-test-modules '4' while its test applications write xUnit v3's own report "
                    + "('--report-xunit-trx' in 'a.rsp'), which xUnit v3 names by the microsecond each application started in, in the "
                    + "one results directory they share: two started together write one file, and the report of one of them is lost. "
                    + "No test was run; give it 1, or leave it out, and each report is kept."),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// Where a variable the test applications start with turns xUnit v3's own report on - by its name in any case, each
    /// <c>__</c> a <c>:</c>, as the platform reads its variables as its configuration: the invocation's, what its host gives
    /// the leg, or what the process that starts them inherits from the harness's own, as a shell's or a CI job's - they run
    /// one at a time too; one that turns it off, or names no option of that configuration, asks nothing.
    /// </summary>
    /// <param name="name">The variable's name.</param>
    /// <param name="value">What it holds.</param>
    /// <param name="from">What gives it: the invocation, the leg's host, or what the process inherits.</param>
    /// <param name="oneAtATime">Whether the applications run one at a time.</param>
    [Theory]
    [InlineData("commandLineOptions__report-xunit-trx", "true", "invocation", true)]
    [InlineData("CommandLineOptions__Report-Xunit-Html", "on", "host", true)]
    [InlineData("commandLineOptions__report-xunit-trx-filename__0", "r.trx", "invocation", true)]
    [InlineData("commandLineOptions__report-xunit-trx", "false", "invocation", false)]
    [InlineData("commandLineOptions_report-xunit-trx", "true", "invocation", false)]
    [InlineData("xunit__report-xunit-trx", "true", "host", false)]
    [InlineData("commandLineOptions__report-xunit-trx", "true", "inherited", true)]
    [InlineData("commandLineOptions__report-xunit-trx", "false", "inherited", false)]
    public async Task ADotnetTestWhoseVariablesAskForXunitsReport_RunsItsApplicationsOneAtATime(string name, string value, string from, bool oneAtATime)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        temp.WriteFile(Fixture, "fixture");
        temp.WriteFile("global.json", """{ "test": { "runner": "Microsoft.Testing.Platform" } }""");

        var runner = new ScriptedRunner(() => Task.CompletedTask, 0, "tests passed")
        {
            Inherited = from == "inherited" ? new Dictionary<string, string?> { [name] = value } : null,
        };
        var request = Request(
            temp,
            new TestInvocation { Runner = "dotnet", Args = ["test"], Env = from == "invocation" ? new() { [name] = value } : null, SuccessPattern = "tests passed" });
        var result = await Service(factory, runner).RunAsync(
            Config(),
            from == "host" ? request with { LegEnvironment = new LegEnvironment(new Dictionary<string, string> { [name] = value }, []) } : request,
            TestContext.Current.CancellationToken);

        Assert.Equal(oneAtATime ? ["test", "--max-parallel-test-modules", "1"] : ["test"], runner.Started!.Arguments);
        Assert.Equal(runner.Started.Arguments, result.Command.Arguments);
    }

    /// <summary>
    /// What dotnet test's own arguments give before any test starts is read before the build, as the rest of them is: a
    /// property they give MSBuild that hands the applications their arguments - TestingPlatformCommandLineArguments,
    /// StartArguments or RunArguments, in any spelling the SDK gives the option and any case of the property, beside others - word by
    /// word, a quote around one left out; and a variable they give the applications with -e, over the leg's own. Where one
    /// asks for xUnit v3's own report, they run one at a time - first, so the targets file, which reads MSBuild's final
    /// values as each project's tests start, finds them so and refuses nothing; where none does, as they are.
    /// </summary>
    /// <param name="given">What the args give after <c>test</c>.</param>
    /// <param name="environmentAsks">Whether the invocation's own variables ask for the report.</param>
    /// <param name="oneAtATime">Whether the applications run one at a time.</param>
    [Theory]
    [InlineData(new[] { "-p:TestingPlatformCommandLineArguments=--report-xunit-trx" }, false, true)]
    [InlineData(new[] { "--property", "Other=x;startarguments=\"--no-progress --report-xunit-html\"" }, false, true)]
    [InlineData(new[] { "/p:RunArguments=--report-xunit-trx-filename r.trx" }, false, true)]
    [InlineData(new[] { "-p:RunArguments=--report-trx" }, false, false)]
    [InlineData(new[] { "-p:Other=--report-xunit-trx" }, false, false)]
    [InlineData(new[] { "-e", "commandLineOptions__report-xunit-trx=true" }, false, true)]
    [InlineData(new[] { "-e:commandLineOptions__report-xunit-trx=false" }, true, false)]
    [InlineData(new[] { "--p:TestingPlatformCommandLineArguments=--report-xunit-trx" }, false, true)]
    [InlineData(new[] { "-p:TestingPlatformCommandLineArguments=-Report-Xunit-Trx" }, false, true)]
    [InlineData(new[] { "-p:TestingPlatformCommandLineArguments=---report-xunit-trx" }, false, false)]
    public async Task WhatDotnetTestsOwnArgumentsHandTheApplications_AskingForXunitsReport_RunsThemOneAtATime(string[] given, bool environmentAsks, bool oneAtATime)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        temp.WriteFile(Fixture, "fixture");
        temp.WriteFile("global.json", """{ "test": { "runner": "Microsoft.Testing.Platform" } }""");

        var runner = new ScriptedRunner(() => Task.CompletedTask, 0, "tests passed");
        var result = await Service(factory, runner).RunAsync(
            Config(),
            Request(
                temp,
                new TestInvocation
                {
                    Runner = "dotnet",
                    Args = ["test", .. given],
                    Env = environmentAsks ? new() { ["commandLineOptions__report-xunit-trx"] = "true" } : null,
                    SuccessPattern = "tests passed",
                }),
            TestContext.Current.CancellationToken);

        Assert.Equal(oneAtATime ? ["test", .. given, "--max-parallel-test-modules", "1"] : ["test", .. given], runner.Started!.Arguments);
        Assert.Equal(runner.Started.Arguments, result.Command.Arguments);
    }

    /// <summary>
    /// A variable that asks for xUnit v3's own report beside another number of applications at once - one the leg's host
    /// gives it - is refused before anything is built, naming the report and the variable that asks it.
    /// </summary>
    [Fact]
    public void ADotnetTestWhoseVariableAsksForXunitsReport_GivenAnotherNumberAtOnce_IsRefusedBeforeTheBuild()
    {
        using var temp = new TempDirectory();

        temp.WriteFile("global.json", """{ "test": { "runner": "Microsoft.Testing.Platform" } }""");

        var refused = Assert.Throws<HarnessException>(() => Service(new HarnessFactory()).Check(
            Config(),
            Request(temp, new TestInvocation { Runner = "dotnet", Args = ["test", "--max-parallel-test-modules", "4"], SuccessPattern = "ok" }) with
            {
                LegEnvironment = new LegEnvironment(new Dictionary<string, string> { ["commandLineOptions__report-xunit-trx"] = "true" }, []),
            }));

        Assert.Equal(
            (HarnessExit.UsageError,
                "The leg's dotnet test gives --max-parallel-test-modules '4' while its test applications write xUnit v3's own report "
                    + "('--report-xunit-trx' in 'commandLineOptions__report-xunit-trx'), which xUnit v3 names by the microsecond each "
                    + "application started in, in the one results directory they share: two started together write one file, and the "
                    + "report of one of them is lost. No test was run; give it 1, or leave it out, and each report is kept."),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// Where the configuration file of a test application the leg's build made turns xUnit v3's own report on - the one
    /// beside it, by its options' names in any case, or the one the args name in its place, by its option in any spelling the
    /// platform reads - a run of them whole runs them one at a time: MSBuild said which applications the build made, and what
    /// each reads beside it is read as the tests are started. One that turns the report off asks nothing, nor does one beside
    /// no application the build made.
    /// </summary>
    /// <param name="named">The configuration file the args name, at the tree's root; <see langword="null"/> for the one beside <c>U.dll</c>.</param>
    /// <param name="beside">What it is called where it is beside an application, of what the build made.</param>
    /// <param name="held">What it holds.</param>
    /// <param name="oneAtATime">Whether the applications run one at a time.</param>
    /// <param name="option">How the args spell the option that names the file.</param>
    [Theory]
    [InlineData(null, "U.testconfig.json", """{ "commandLineOptions": { "report-xunit-trx": true } }""", true)]
    [InlineData(null, "U.testconfig.json", """{ "commandLineOptions": { "Report-Xunit-Html": "on" } }""", true)]
    [InlineData(null, "U.testconfig.json", """{ "commandLineOptions": { "report-xunit-trx": false } }""", false)]
    [InlineData(null, "V.testconfig.json", """{ "commandLineOptions": { "report-xunit-trx": true } }""", false)]
    [InlineData("c.json", null, """{ "commandLineOptions": { "report-xunit-trx": true } }""", true)]
    [InlineData("c.json", null, """{ "commandLineOptions": { "report-xunit-trx": true } }""", true, "-Config-File")]
    public async Task ADotnetTestWhoseApplicationsConfigurationAsksForXunitsReport_RunsThemOneAtATime_Whole(
        string? named, string? beside, string held, bool oneAtATime, string option = "--config-file")
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        temp.WriteFile(Fixture, "fixture");
        temp.WriteFile("global.json", """{ "test": { "runner": "Microsoft.Testing.Platform" } }""");
        _ = Says(temp, factory, made: ["T.dll", "U.dll"]);

        if (named is null)
        {
            File.WriteAllText(Output(temp, beside!), held);
        }
        else
        {
            temp.WriteFile(named, held);
        }

        var runner = new ScriptedRunner(() => Task.CompletedTask, 0, "tests passed");
        var result = await Service(factory, runner).RunAsync(
            Config(),
            Request(
                temp,
                new TestInvocation
                {
                    Runner = "dotnet",
                    Args = ["test", "{buildProject}", "--no-build", "{buildArgs}", .. named is null ? Array.Empty<string>() : ["--", option, named]],
                    SuccessPattern = "tests passed",
                }) with
            {
                Build = Built,
            },
            TestContext.Current.CancellationToken);

        var given = DotnetOptions.Values(DotnetOptions.Parts(runner.Started!.Arguments).Own, DotnetTest.ParallelApplicationsOption);

        Assert.Equal(oneAtATime ? ["1"] : [], given);
        Assert.Equal(runner.Started.Arguments, result.Command.Arguments);
    }

    /// <summary>
    /// A run whose args give another number of applications at once, where the configuration file beside one the build made
    /// turns xUnit v3's own report on, is refused before any test runs, naming the report and the file: the number is never
    /// put aside unsaid. One that cannot be read is refused too, for nothing could say what it asks.
    /// </summary>
    /// <param name="held">What the file beside <c>U.dll</c> holds.</param>
    /// <param name="why">What the refusal says, the file's place said as <c>{file}</c>.</param>
    [Theory]
    [InlineData(
        """{ "commandLineOptions": { "report-xunit-trx": true } }""",
        "The leg's dotnet test gives --max-parallel-test-modules '2' while its test applications write xUnit v3's own report "
            + "('--report-xunit-trx' in '{file}'), which xUnit v3 names by the microsecond each application started in, in the one "
            + "results directory they share: two started together write one file, and the report of one of them is lost. No test "
            + "was run; give it 1, or leave it out, and each report is kept.")]
    [InlineData("[]", "'{file}', the configuration of the leg's test applications, could not be read: a test application's configuration is no object. No test was run: nothing could say what it has them write.")]
    public async Task ADotnetTestWhoseApplicationsConfigurationAsksForXunitsReport_GivenAnotherNumberAtOnce_IsRefusedBeforeItsTestsRun(string held, string why)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        temp.WriteFile(Fixture, "fixture");
        temp.WriteFile("global.json", """{ "test": { "runner": "Microsoft.Testing.Platform" } }""");
        _ = Says(temp, factory, made: ["T.dll", "U.dll"]);
        File.WriteAllText(Output(temp, "U.testconfig.json"), held);

        var runner = new ScriptedRunner(() => Task.CompletedTask, 0, "tests passed");
        var refused = await Assert.ThrowsAsync<HarnessException>(() => Service(factory, runner).RunAsync(
            Config(),
            Request(
                temp,
                new TestInvocation
                {
                    Runner = "dotnet",
                    Args = ["test", "{buildProject}", "--no-build", "{buildArgs}", "--max-parallel-test-modules", "2"],
                    SuccessPattern = "tests passed",
                }) with
            {
                Build = Built,
            },
            TestContext.Current.CancellationToken));

        Assert.Equal((HarnessExit.CommandFailed, why.Replace("{file}", Output(temp, "U.testconfig.json"), StringComparison.Ordinal)), (refused.ExitCode, refused.Message));
        Assert.Null(runner.Started);
    }

    /// <summary>
    /// A configuration file of the leg's test applications the disk would not give - denied to this user - is a file failure
    /// the harness met, never the work failing: the run ends before any test runs in a file failure's own code
    /// (<see cref="HarnessExit.FileFailed"/>), naming the file and why; one that is none the platform reads stays the work's
    /// failing (above). Red where the file's failure is refused in the code its caller gives every refusal.
    /// </summary>
    [Fact]
    public async Task ADotnetTestWhoseApplicationsConfigurationTheDiskWouldNotGive_EndsInTheCodeOfAFileFailure()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        temp.WriteFile(Fixture, "fixture");
        temp.WriteFile("global.json", """{ "test": { "runner": "Microsoft.Testing.Platform" } }""");
        _ = Says(temp, factory, made: ["T.dll", "U.dll"]);
        var file = Path.GetFullPath(Output(temp, "U.testconfig.json"));
        File.WriteAllText(file, """{ "commandLineOptions": { } }""");

        var runner = new ScriptedRunner(() => Task.CompletedTask, 0, "tests passed");
        var refused = await Assert.ThrowsAsync<HarnessException>(() => Service(factory, runner, fileSystem: new RefusingReads(factory.FileSystem, file)).RunAsync(
            Config(),
            Request(
                temp,
                new TestInvocation
                {
                    Runner = "dotnet",
                    Args = ["test", "{buildProject}", "--no-build", "{buildArgs}", "--max-parallel-test-modules", "2"],
                    SuccessPattern = "tests passed",
                }) with
            {
                Build = Built,
            },
            TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.FileFailed, $"'{file}', the configuration of the leg's test applications, could not be read: '{file}' is held. No test was run: nothing could say what it has them write."),
            (refused.ExitCode, refused.Message));
        Assert.Null(runner.Started);
    }

    /// <summary>
    /// A configuration file of the leg's test applications reached through a link in the leg's tree - one its own work may
    /// have put there, which the harness never follows - is the leg's own work, never a file failure the harness met: the run
    /// fails before any test runs (<see cref="HarnessExit.CommandFailed"/>), naming the file and the link, as a test
    /// application's listing and a step's directory reached through one do (<see cref="KnownCauses.InALegsPlace"/>). Red where
    /// the link is answered as any file the disk would not give.
    /// </summary>
    [Fact]
    public async Task ADotnetTestWhoseApplicationsConfigurationIsReachedThroughALink_FailsAsTheLegsOwnWork()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        temp.WriteFile(Fixture, "fixture");
        temp.WriteFile("global.json", """{ "test": { "runner": "Microsoft.Testing.Platform" } }""");
        _ = Says(temp, factory, made: ["T.dll", "U.dll"]);
        var elsewhere = temp.WriteFile(Path.Combine("elsewhere", "c.json"), """{ "commandLineOptions": { } }""");
        var linked = temp.Combine("linked");
        var file = Path.Combine(linked, "c.json");

        TestLinks.DirectoryLink(linked, Path.GetDirectoryName(elsewhere)!);

        var runner = new ScriptedRunner(() => Task.CompletedTask, 0, "tests passed");
        var refused = await Assert.ThrowsAsync<HarnessException>(() => Service(factory, runner).RunAsync(
            Config(),
            Request(
                temp,
                new TestInvocation
                {
                    Runner = "dotnet",
                    Args = ["test", "{buildProject}", "--no-build", "{buildArgs}", "--max-parallel-test-modules", "2", "--", "--config-file", Path.Combine("linked", "c.json")],
                    SuccessPattern = "tests passed",
                }) with
            {
                Build = Built,
            },
            TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.CommandFailed,
                $"'{file}', the configuration of the leg's test applications, could not be read: '{file}' is reached through the link '{linked}', which the tool "
                + "never follows in a place an isolated process writes. No test was run: nothing could say what it has them write."),
            (refused.ExitCode, refused.Message));
        Assert.Null(runner.Started);
    }

    /// <summary>
    /// A report the leg's tests name one file for, in the results directory every test application its build made is given
    /// - xUnit v3's or the TRX extension's on Microsoft.Testing.Platform, in any spelling the platform reads, a logger's
    /// LogFileName on VSTest, wherever it is asked - which each application writes over the one before it: refused before any test runs where the run's results
    /// are read from that file, naming the option, for they would say one application's tests alone - every report judged,
    /// a read one after one that is not; the results directory the applications read wherever they read it, after -- and in
    /// any spelling; a file named in another case where the file system finds names so, asked before the results directory
    /// is made - and said on the leg's line where nothing of the harness reads it. Nothing is said where one application
    /// runs, or where they are given no results directory to share, as each then writes beside its own.
    /// </summary>
    /// <param name="platform">Whether global.json puts dotnet test on Microsoft.Testing.Platform.</param>
    /// <param name="args">What the invocation's args give after what names the leg's build.</param>
    /// <param name="results">What its results are read from; none where <see langword="null"/>.</param>
    /// <param name="made">The test applications the leg's build made.</param>
    /// <param name="said">How the option is named: refused where the results read the file, said on the leg's line where they do not; nothing where empty.</param>
    [Theory]
    [InlineData(true, new[] { "--results-directory", "{resultsDir}", "--", "--report-xunit-trx", "--report-xunit-trx-filename", "r.trx" }, "{resultsDir}/*.trx", new[] { "T.dll", "U.dll" }, "'--report-xunit-trx-filename'")]
    [InlineData(true, new[] { "--results-directory", "{resultsDir}", "--", "--report-trx", "--report-trx-filename=r.trx" }, null, new[] { "T.dll", "U.dll" }, "'--report-trx-filename'")]
    [InlineData(true, new[] { "--results-directory", "{resultsDir}", "@a.rsp" }, "{resultsDir}/r.html", new[] { "T.dll", "U.dll" }, "'--report-xunit-html-filename' in 'a.rsp'")]
    [InlineData(false, new[] { "--logger", "trx;LogFileName=r.trx", "--results-directory", "{resultsDir}" }, "{resultsDir}/*.trx", new[] { "T.dll", "U.dll" }, "the LogFileName of '--logger'")]
    [InlineData(false, new[] { "--logger", "trx;LogFileName=r.trx", "--results-directory", "{resultsDir}" }, "{resultsDir}/other.xml", new[] { "T.dll", "U.dll" }, "the LogFileName of '--logger'")]
    [InlineData(false, new[] { "--logger", "trx;LogFileName=r.trx" }, "{resultsDir}/*.trx", new[] { "T.dll", "U.dll" }, "")]
    [InlineData(true, new[] { "--results-directory", "{resultsDir}", "--", "--report-xunit-trx", "--report-xunit-trx-filename", "r.trx" }, "{resultsDir}/*.trx", new[] { "T.dll" }, "")]
    [InlineData(true, new[] { "--results-directory", "{resultsDir}", "--", "--report-xunit-trx", "-Report-Xunit-Trx-Filename", "r.trx" }, "{resultsDir}/*.trx", new[] { "T.dll", "U.dll" }, "'-Report-Xunit-Trx-Filename'")]
    [InlineData(true, new[] { "--results-directory", "{resultsDir}", "--", "--report-xunit-trx", "--report-xunit-trx-filename", "x.trx", "--report-trx", "--report-trx-filename", "r.trx" }, "{resultsDir}/r.trx", new[] { "T.dll", "U.dll" }, "'--report-trx-filename'")]
    [InlineData(true, new[] { "--", "--results-directory", "{resultsDir}", "--report-trx", "--report-trx-filename", "r.trx" }, "{resultsDir}/r.trx", new[] { "T.dll", "U.dll" }, "'--report-trx-filename'")]
    [InlineData(true, new[] { "--", "-Results-Directory:{resultsDir}", "--report-trx", "--report-trx-filename", "r.trx" }, "{resultsDir}/*.trx", new[] { "T.dll", "U.dll" }, "'--report-trx-filename'")]
    [InlineData(true, new[] { "--results-directory", "{resultsDir}", "--", "--report-trx", "--report-trx-filename", "r.trx" }, "{resultsDir}/R.trx", new[] { "T.dll", "U.dll" }, "'--report-trx-filename'")]
    public async Task AReportOfOneFileEachApplicationWritesOver_IsRefusedWhereTheResultsReadIt_AndSaidOnTheLegsLineElsewhere(
        bool platform, string[] args, string? results, string[] made, string said)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        temp.WriteFile(Fixture, "fixture");
        temp.WriteFile("global.json", platform ? """{ "test": { "runner": "Microsoft.Testing.Platform" } }""" : """{ "sdk": {} }""");
        temp.WriteFile("a.rsp", "--\n--report-xunit-html\n--report-xunit-html-filename\nr.html\n");
        _ = Says(temp, factory, made: made);

        var runner = new ScriptedRunner(() => Task.CompletedTask, 0, "tests passed");
        var file = args.Contains("@a.rsp") ? "r.html" : "r.trx";
        var request = Request(
            temp,
            new TestInvocation { Runner = "dotnet", Args = ["test", "{buildProject}", "--no-build", "{buildArgs}", .. args], SuccessPattern = "tests passed" },
            results: results is null ? null : [results]) with
        {
            Build = Built,
        };

        var refused = await Record.ExceptionAsync(() => Service(factory, runner).RunAsync(Config(), request, TestContext.Current.CancellationToken));
        // Read where the results name it - in another case, where the file system it is made on finds names in any case,
        // asked before the results directory is made.
        var read = said.Length > 0 && results is not null && results != "{resultsDir}/other.xml"
            && (results != "{resultsDir}/R.trx" || PathCase.In(factory.FileSystem, temp.Path).Equals("a", "A"));
        var written = $"2 test applications each write their report to '{file}', as {said} names it, over the one before it";

        Assert.Equal(
            read
                ? ((int, string)?)(HarnessExit.CommandFailed, $"The leg's {written}, and its results are read from that file, which would say one application's tests alone. "
                    + "No test was run. Leave the file's name out, and each writes one of its own.")
                : null,
            refused is HarnessException harness ? (harness.ExitCode, harness.Message) : ((int, string)?)null);
        Assert.Equal(read, runner.Started is null);

        // Said on the leg's line where it is not refused, and only there.
        var noted = factory.StandardError.ToString();

        Assert.Equal(said.Length > 0 && !read, noted.Contains("test applications each write their report to", StringComparison.Ordinal));

        if (said.Length > 0 && !read)
        {
            Assert.Contains($"{Leg}: its {written}: one of them is left there. Leave the file's name out, and each writes one of its own.", noted, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A dotnet test on Microsoft.Testing.Platform whose test applications run side by side, of a project whose application
    /// MSBuild's final values ask for xUnit v3's own report, which nothing reads before the tests start: the targets file is
    /// told to refuse it where the leg's results are read, and the leg fails saying MSBuild refused it, naming the project
    /// and the property - as one SDK's dotnet test does not; what the targets file cannot read - a response file a property
    /// names - lets the tests run, and they prove nothing, naming what asked. Where nothing reads the results, it is said on
    /// the leg's line. Nothing is said, nor the targets file told, where one application runs or they run one at a time;
    /// told and nothing said where no project asks.
    /// </summary>
    /// <param name="args">What the invocation's args give after what names the leg's build.</param>
    /// <param name="results">What its results are read from; none where <see langword="null"/>.</param>
    /// <param name="made">How many test applications the leg's build made, each of a project of its own.</param>
    /// <param name="reports">The property the first project's record says asks for the report; a response file it names after @.</param>
    /// <param name="exit">What dotnet test exits with: 1 where MSBuild refused the project.</param>
    /// <param name="meets">How the run meets it: refused, said, told alone, or nothing where empty.</param>
    [Theory]
    [InlineData(new string[0], "{resultsDir}/*.trx", 2, "TestingPlatformCommandLineArguments", 1, "refused")]
    [InlineData(new string[0], "{resultsDir}/*.trx", 2, "@a.rsp", 0, "refused")]
    [InlineData(new string[0], null, 2, "StartArguments", 0, "said")]
    [InlineData(new[] { "--max-parallel-test-modules", "1" }, "{resultsDir}/*.trx", 2, "TestingPlatformCommandLineArguments", 0, "")]
    [InlineData(new string[0], "{resultsDir}/*.trx", 1, "TestingPlatformCommandLineArguments", 0, "")]
    [InlineData(new string[0], "{resultsDir}/*.trx", 2, "", 0, "told")]
    public async Task AProjectAskingForXunitsReport_InWhatMSBuildHandsItsApplication_IsRefusedWhereTheResultsAreRead_AndSaidElsewhere(
        string[] args, string? results, int made, string reports, int exit, string meets)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var applications = new[] { "T", "U" }.Take(made).ToList();
        var directory = Output(temp);
        var witness = new MSBuildWitness(factory.FileSystem, temp.Path, directory, Built.Project);

        temp.WriteFile(Fixture, "fixture");
        temp.WriteFile("global.json", """{ "test": { "runner": "Microsoft.Testing.Platform" } }""");

        string Project(string name) => Path.GetFullPath($"/tree/{name}.csproj");

        witness.BeginBuild();

        foreach (var name in applications)
        {
            MSBuildWords.Say(MSBuildWords.In(directory, witness.MadeArgument), Project(name), Output(temp, $"{name}.dll"));
        }

        witness.EndBuild();

        var tested = MSBuildWords.In(directory, MSBuildWitness.TestedArgument(Built.Project, "test"));
        var response = temp.WriteFile("a.rsp", "--report-xunit-trx\n");
        var named = reports.StartsWith('@');
        var runner = new ScriptedRunner(
            () =>
            {
                foreach (var name in applications)
                {
                    MSBuildWords.Say(
                        tested,
                        Project(name),
                        Output(temp, $"{name}.dll"),
                        platform: "true",
                        options: name == "T" && named ? reports : string.Empty,
                        @base: temp.Path,
                        named: name == "T" && named ? FileContentHash.Of(File.ReadAllBytes(response)).ToUpperInvariant() + response : string.Empty,
                        reports: name == "T" && !named ? reports : string.Empty);
                }

                return Task.CompletedTask;
            },
            exit,
            "tests passed");
        var request = Request(
            temp,
            new TestInvocation { Runner = "dotnet", Args = ["test", "{buildProject}", "--no-build", "{buildArgs}", .. args], SuccessPattern = "tests passed" },
            results: results is null ? null : [results]) with
        {
            Build = Built,
        };

        var result = await Service(factory, runner).RunAsync(Config(), request, TestContext.Current.CancellationToken);
        var asked = (named ? $"'--report-xunit-trx' in '{response}', which the TestingPlatformCommandLineArguments of '{Project("T")}' names" : $"the {reports} of '{Project("T")}'")
            + $" asks the test applications for xUnit v3's own report, {DotnetTest.ReportsLost}; ";

        Assert.Equal(meets is "refused" or "told" ? "true" : null, runner.Started!.Environment.GetValueOrDefault(MSBuildWitness.RefusesReports));
        Assert.Equal(
            (meets, named) switch
            {
                ("refused", false) => (LegVerdict.Failed, $"test exited 1; and {asked}MSBuild refused it before any test started, as dotnet test runs them side by side: {DotnetTest.EachKept}"),
                ("refused", true) => (LegVerdict.Unwitnessed, $"its tests passed, and prove nothing of this leg: {asked}dotnet test ran them side by side, so the results the leg reads may lack one; {DotnetTest.EachKept}"),
                _ => (LegVerdict.Passed, string.Empty),
            },
            (result.Verdict.Verdict, result.Verdict.Detail));
        Assert.Equal(
            meets == "said",
            factory.StandardError.ToString().Contains($"{Leg}: {asked}dotnet test ran them side by side, so one of them may be lost. Ask for it in the leg's args", StringComparison.Ordinal));
    }

    /// <summary>
    /// A report the projects of a leg's tests name one file for in what MSBuild hands their test applications - what a
    /// property gives, a response file one names - which several of them write, each over the one before it: held after the
    /// run to the rule a file the leg's args name is held to before it. Where the leg's results are read from that file, the
    /// tests prove nothing, naming each project, the property and the file; where they are not, it is said on the leg's
    /// line. The file is placed under the results directory the leg's args give, or else the one each project's own
    /// arguments give, from where its application starts, or at a whole name - each option in any spelling the platform
    /// reads; nothing is said where no directory is given,
    /// nor of one application - each framework a project is built for being one - nor where each names a file of its own.
    /// What the leg's args give, which the projects leave as they gave it, is said before the run, and never again after it.
    /// </summary>
    /// <param name="args">What the invocation's args give after what names the leg's build.</param>
    /// <param name="results">What its results are read from; none where <see langword="null"/>.</param>
    /// <param name="handed">Each test application: its project, the file its build made, and what TestingPlatformCommandLineArguments gives it, a '|' between.</param>
    /// <param name="file">The file several of them write, whole; nothing is said where it is empty.</param>
    /// <param name="read">Whether the leg's results are read from it: the tests prove nothing; else it is said on the leg's line.</param>
    [Theory]
    [InlineData(new[] { "--results-directory", "{resultsDir}" }, "{resultsDir}/*.trx", new[] { "T|T.dll|--report-trx --report-trx-filename=r.trx", "U|U.dll|--report-trx --report-trx-filename=r.trx" }, "{resultsDir}/r.trx", true)]
    [InlineData(new[] { "--results-directory", "{resultsDir}" }, null, new[] { "T|T.dll|--report-trx --report-trx-filename=r.trx", "U|U.dll|--report-trx --report-trx-filename=r.trx" }, "{resultsDir}/r.trx", false)]
    [InlineData(new string[0], "{resultsDir}/*.trx", new[] { "T|T.dll|--report-trx --report-trx-filename=r.trx", "U|U.dll|--report-trx --report-trx-filename=r.trx" }, "", false)]
    [InlineData(new string[0], "{resultsDir}/*.trx", new[] { "T|T.dll|--results-directory=shared --report-trx-filename=r.trx", "U|U.dll|--report-trx-filename=r.trx --results-directory=shared" }, "{tree}/shared/r.trx", false)]
    [InlineData(new string[0], null, new[] { "T|T.dll|--report-trx-filename={tree}/r.trx", "U|U.dll|--report-trx-filename={tree}/r.trx" }, "{tree}/r.trx", false)]
    [InlineData(new[] { "--results-directory", "{resultsDir}" }, "{resultsDir}/*.trx", new[] { "T|net8.0/T.dll|--report-trx-filename=r.trx", "T|net10.0/T.dll|--report-trx-filename=r.trx" }, "{resultsDir}/r.trx", true)]
    [InlineData(new[] { "--results-directory", "{resultsDir}" }, "{resultsDir}/r.trx", new[] { "T|T.dll|@a.rsp", "U|U.dll|--report-trx-filename=r.trx" }, "{resultsDir}/r.trx", true)]
    [InlineData(new[] { "--results-directory", "{resultsDir}" }, "{resultsDir}/*.trx", new[] { "T|T.dll|--report-trx-filename=t.trx", "U|U.dll|--report-trx-filename=u.trx" }, "", false)]
    [InlineData(new[] { "--results-directory", "{resultsDir}" }, "{resultsDir}/*.trx", new[] { "T|T.dll|--report-trx-filename=r.trx" }, "", false)]
    [InlineData(new[] { "--results-directory", "{resultsDir}" }, "{resultsDir}/*.trx", new[] { "T|T.dll|-Report-Trx-Filename=r.trx", "U|U.dll|--report-trx-filename=r.trx" }, "{resultsDir}/r.trx", true)]
    [InlineData(new string[0], "{resultsDir}/*.trx", new[] { "T|T.dll|-Results-Directory=shared --report-trx-filename=r.trx", "U|U.dll|--report-trx-filename=r.trx --RESULTS-DIRECTORY=shared" }, "{tree}/shared/r.trx", false)]
    [InlineData(
        new[] { "--results-directory", "{resultsDir}", "-p:TestingPlatformCommandLineArguments=--report-trx --report-trx-filename r.trx" },
        null,
        new[] { "T|T.dll|--report-trx --report-trx-filename=r.trx", "U|U.dll|--report-trx --report-trx-filename=r.trx" },
        "",
        false)]
    public async Task AReportFileTheProjectsHandSeveralApplications_IsHeldAfterTheRun_AsOneTheArgsName(
        string[] args, string? results, string[] handed, string file, bool read)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var directory = Output(temp);
        var witness = new MSBuildWitness(factory.FileSystem, temp.Path, directory, Built.Project);
        var applications = handed
            .Select(one => one.Split('|'))
            .Select(one => (Name: one[0], Made: one[1], Options: one[2].Replace("{tree}", temp.Path, StringComparison.Ordinal)))
            .ToList();

        temp.WriteFile(Fixture, "fixture");
        temp.WriteFile("global.json", """{ "test": { "runner": "Microsoft.Testing.Platform" } }""");

        var response = temp.WriteFile("a.rsp", "--report-trx-filename\nr.trx\n");

        static string Project(string name) => Path.GetFullPath($"/tree/{name}.csproj");

        static string Framework(string made) => made.StartsWith("net", StringComparison.Ordinal) ? made[..made.IndexOf('/', StringComparison.Ordinal)] : "net10.0";

        // The option a project's arguments name the file by, as they spell it.
        static string Named(string options) => options.Split(' ').First(word => word.Contains("-filename", StringComparison.OrdinalIgnoreCase)).Split('=')[0];

        witness.BeginBuild();

        foreach (var (name, made, _) in applications)
        {
            MSBuildWords.Say(MSBuildWords.In(directory, witness.MadeArgument), Project(name), Output(temp, made), framework: Framework(made));
        }

        witness.EndBuild();

        var tested = MSBuildWords.In(directory, MSBuildWitness.TestedArgument(Built.Project, "test"));
        var runner = new ScriptedRunner(
            () =>
            {
                foreach (var (name, made, options) in applications)
                {
                    MSBuildWords.Say(
                        tested,
                        Project(name),
                        Output(temp, made),
                        framework: Framework(made),
                        platform: "true",
                        options: options,
                        @base: temp.Path,
                        named: options.StartsWith('@') ? FileContentHash.Of(File.ReadAllBytes(response)).ToUpperInvariant() + response : string.Empty);
                }

                return Task.CompletedTask;
            },
            0,
            "tests passed");
        var request = Request(
            temp,
            new TestInvocation { Runner = "dotnet", Args = ["test", "{buildProject}", "--no-build", "{buildArgs}", .. args], SuccessPattern = "tests passed" },
            results: results is null ? null : [results]) with
        {
            Build = Built,
        };

        var result = await Service(factory, runner).RunAsync(Config(), request, TestContext.Current.CancellationToken);
        var whole = file.Length == 0
            ? string.Empty
            : Path.GetFullPath(file.Replace("{resultsDir}", ResultsDirectory(temp), StringComparison.Ordinal).Replace("{tree}", temp.Path, StringComparison.Ordinal));
        IReadOnlyList<string> said =
        [
            .. applications
                .Select(one => one.Options.StartsWith('@')
                    ? $"'--report-trx-filename' in '{response}', which the TestingPlatformCommandLineArguments of '{Project(one.Name)}' names"
                    : $"'{Named(one.Options)}' in the TestingPlatformCommandLineArguments of '{Project(one.Name)}'")
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal),
        ];
        var each = $"{applications.Count} test applications each wrote their report to '{whole}', as {string.Join(", ", said)} "
            + $"{(said.Count == 1 ? "names" : "name")} it, over the one before it";
        var noted = factory.StandardError.ToString();

        Assert.Equal(
            file.Length > 0 && read
                ? (LegVerdict.Unwitnessed, $"its tests passed, and prove nothing of this leg: {each}, and the leg's results are read from that file, which says one "
                    + $"application's tests alone; {DotnetTest.OwnReportFiles}")
                : (LegVerdict.Passed, string.Empty),
            (result.Verdict.Verdict, result.Verdict.Detail));
        Assert.Equal(file.Length > 0 && !read ? 1 : 0, Regex.Count(noted, "each wrote their report to"));

        if (file.Length > 0 && !read)
        {
            Assert.Contains($"{Leg}: its {each}: one of them is left there. Leave the file's name out, and each writes one of its own.", noted, StringComparison.Ordinal);
        }

        // What the leg's args give is said before the run, once.
        Assert.Equal(args.Any(arg => arg.StartsWith("-p:", StringComparison.Ordinal)) ? 1 : 0, Regex.Count(noted, "each write their report to"));
    }

    /// <summary>
    /// What asked test applications side by side for xUnit v3's own report is said of each record as it was met: of a
    /// record MSBuild refused, what the targets file read, why the leg failed, and nothing of what it could not read, as that
    /// process ran no test; of a record it refused nothing of, all that asked, the results the leg reads lacking a report.
    /// </summary>
    [Fact]
    public void WhatARecordMSBuildRefusedAsked_IsSaidAsRefusedAlone()
    {
        Assert.Equal(
            $"'alpha' asks the test applications for xUnit v3's own report, {DotnetTest.ReportsLost}; MSBuild refused it before any "
                + $"test started, as dotnet test runs them side by side: {DotnetTest.EachKept}; and 'gamma' asks the test "
                + $"applications for xUnit v3's own report, {DotnetTest.ReportsLost}; dotnet test ran them side by side, so the "
                + $"results the leg reads may lack one; {DotnetTest.EachKept}",
            DotnetTest.Lost([[("'alpha'", true), ("'beta'", false)], [("'gamma'", false)]], ReportsAtOnce.Refused));
    }

    /// <summary>
    /// What a test application of Microsoft.Testing.Platform reads of a response file is the words of each line, as 2.5.1's
    /// ResponseFileHelper parts them: each line trimmed, none that is blank or starts with a #, white space parting two words
    /// but where a double quote holds it - a quote that starts a word ending it where it closes, one inside a word only
    /// keeping white space in it - each quote left out; a line that holds a quote it does not close is refused.
    /// </summary>
    /// <param name="held">What the file holds.</param>
    /// <param name="words">The words it reads; none where <see langword="null"/>: refused.</param>
    [Theory]
    [InlineData("  --a  b\t c  \r\n# --d e\n\n--f", new[] { "--a", "b", "c", "--f" })]
    [InlineData("--name \"a b\" x\"y z\"w", new[] { "--name", "a b", "xy zw" })]
    [InlineData("\"\" \"a\"b", new[] { "", "a", "b" })]
    [InlineData("\"--report-xunit-trx\"\r--x", new[] { "--report-xunit-trx", "--x" })]
    [InlineData("a \"b", null)]
    public void WhatAnApplicationReadsOfAResponseFile_IsTheWordsOfItsLines(string held, string[]? words)
    {
        if (words is null)
        {
            Assert.Throws<FormatException>(() => TestingPlatformConfiguration.ResponseFileWords(held));
        }
        else
        {
            Assert.Equal(words, TestingPlatformConfiguration.ResponseFileWords(held));
        }
    }

    /// <summary>
    /// What a test's results would read of a file to be written there is what they find of it once it is: a plain entry, or
    /// a directory that holds it, in a case other than the file's names it where the directory's file system finds names in
    /// any case, and does not where it tells cases apart - one comparison, the file system's, on both sides.
    /// </summary>
    /// <param name="entry">What the results name, below the results directory.</param>
    [Theory]
    [InlineData("TestResults/Report.trx")]
    [InlineData("testresults")]
    [InlineData("TestResults/report.trx")]
    [InlineData("TestResults/*.trx")]
    [InlineData("Other/report.trx")]
    public void WhatResultsWouldRead_IsWhatTheyFindOnceItIsWritten(string entry)
    {
        using var temp = new TempDirectory();
        var fileSystem = new HarnessFactory().FileSystem;
        var paths = new LegPaths(temp.Path, temp.Combine("build"));
        var file = temp.WriteFile(Path.Combine("TestResults", "report.trx"), "<TestRun />");

        Assert.Equal(
            DeclaredFiles.Find(fileSystem, [entry], paths, temp.Path, temp.Path, "test.results").Files.Count > 0,
            DeclaredFiles.Names(PathCase.Nearest(fileSystem, temp.Path), [entry], paths, temp.Path, file, "test.results"));
    }

    /// <summary>
    /// On Linux and macOS a file a run wrote as <c>a\b.trx</c> is one file of that name, and whether the results would read
    /// it is what they find once it is written: it, by a pattern of one name; not by an entry naming <c>b.trx</c> in a
    /// directory <c>a</c>, written with either slash. Red where the file asked of was read by the configuration's reading,
    /// its backslash a separator: then <c>a/b.trx</c> said it was named, and <c>*.trx</c> said it was not.
    /// </summary>
    /// <param name="entry">What the results name, below the results directory.</param>
    /// <param name="found">Whether they find it, and so would read it.</param>
    [Theory]
    [InlineData("*.trx", true)]
    [InlineData("**", true)]
    [InlineData("a/b.trx", false)]
    [InlineData(@"a\b.trx", false)]
    public void OnLinuxAndMacOs_AFileWithABackslashInItsName_IsReadAsItIsFound(string entry, bool found)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "On Windows a backslash parts the names of every path.");

        using var temp = new TempDirectory();
        var fileSystem = new HarnessFactory().FileSystem;
        var paths = new LegPaths(temp.Path, temp.Combine("build"));
        var file = temp.WriteFile(@"a\b.trx", "<TestRun />");

        Assert.Equal(
            (found, found),
            (DeclaredFiles.Find(fileSystem, [entry], paths, temp.Path, temp.Path, "test.results").Files.Count > 0,
                DeclaredFiles.Names(PathCase.Nearest(fileSystem, temp.Path), [entry], paths, temp.Path, file, "test.results")));
    }

    /// <summary>
    /// On Windows a file on another root than the results directory - here the directory's own place by a device's prefix,
    /// <c>\\?\</c>, as a share is another root too - is named by no entry of the results, as <see cref="DeclaredFiles.Find"/>
    /// finds nothing there: a run whole that hands a report such a place is told its results never read it. Red where its
    /// root was asked only after the path was put in the form a found file is named in, which drops the separators it
    /// begins with and read <c>?/C:/.../r.trx</c> as a path below the directory, matched by <c>**/*.trx</c>.
    /// </summary>
    /// <param name="entry">What the results name, below the results directory.</param>
    [Theory]
    [InlineData("**/*.trx")]
    [InlineData("**")]
    public void OnWindows_AFileOnAnotherRoot_IsNamedByNoEntryOfTheResults(string entry)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows spells a place by a device's prefix.");

        using var temp = new TempDirectory();
        var fileSystem = new HarnessFactory().FileSystem;
        var paths = new LegPaths(temp.Path, temp.Combine("build"));

        Assert.False(DeclaredFiles.Names(PathCase.Nearest(fileSystem, temp.Path), [entry], paths, temp.Path, @"\\?\" + temp.Combine("r.trx"), "test.results"));
    }

    /// <summary>
    /// What a walk of a declared directory finds is named as this system names a path: on Linux and macOS a file a run wrote
    /// as <c>a\b.trx</c> is one file of that name, never <c>a/b.trx</c>, a file that is not there. Red where a found file was
    /// named by the configuration's reading, either slash parting names.
    /// </summary>
    [Fact]
    public void OnLinuxAndMacOs_AFileAWalkFindsWithABackslash_IsNamedAsTheOneFileItIs()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows reads a backslash as a separator, so no file there is named with one.");

        using var temp = new TempDirectory();
        var paths = new LegPaths(temp.Path, temp.Combine("build"));

        temp.WriteFile(Path.Combine("TestResults", "a\\b.trx"), "<TestRun />");

        Assert.Equal(["TestResults/a\\b.trx"], DeclaredFiles.Find(new HarnessFactory().FileSystem, ["TestResults"], paths, temp.Path, temp.Path, "test.results").Files);
    }

    /// <summary>
    /// The directory a pattern of test.inputs lists is the one it names, this system's separators written '/': on Linux
    /// and macOS a backslash is a character of a name, so <c>a\b/*.c</c> lists the directory <c>a\b</c>, which a
    /// backslash turned to '/' on every system refused as not a directory of the tree; on Windows it parts names.
    /// </summary>
    [Fact]
    public void TheDirectoryAPatternOfTheInputsLists_IsTheOneItNames_AsThisSystemReadsIt()
    {
        Assert.Equal(PathContainment.IsSeparator('\\') ? "a/b" : "a\\b", TestService.PatternsDirectory("a\\b/*.c"));
        Assert.Equal("src/deep", TestService.PatternsDirectory("src/deep/*.c"));
        Assert.Equal(string.Empty, TestService.PatternsDirectory("*.c"));
    }

    /// <summary>
    /// A file the results name by its path, and that is not there, is found in work linear in how deep its path goes: the
    /// look for a link on the way to it, which no result is read through, is one walk down, a step a level. Red where each
    /// level is asked by its whole path again.
    /// </summary>
    [Fact]
    public void AFileTheResultsNameByItsPath_IsLookedForInWorkLinearInHowDeepItGoes()
    {
        using var temp = new TempDirectory();
        var fileSystem = new HarnessFactory().FileSystem;

        LinearWork.Holds(
            depth =>
            {
                var root = Directory.CreateDirectory(temp.Combine($"r{depth}")).FullName;
                var names = Enumerable.Repeat("d", depth).ToList();
                var paths = new LegPaths(root, Path.Combine(root, "build"));

                Directory.CreateDirectory(Path.Combine([root, .. names]));

                var entry = string.Join('/', [.. names, "report.trx"]);

                return () => Assert.Empty(DeclaredFiles.Find(fileSystem, [entry], paths, root, root, "test.results").Files);
            },
            10);
    }

    /// <summary>
    /// A file to be written by a path no pattern reads - a name of white space alone in it, a no-break space, which every
    /// system keeps in a name - is named by no pattern of the results, as what they find of it once it is: never a failure
    /// of the question.
    /// </summary>
    [Fact]
    public void AFileByAPathNoPatternReads_IsNamedByNoPatternOfTheResults_AsTheyFindIt()
    {
        using var temp = new TempDirectory();
        var fileSystem = new HarnessFactory().FileSystem;
        var paths = new LegPaths(temp.Path, temp.Combine("build"));
        var file = temp.WriteFile(Path.Combine("TestResults", "\u00A0", "report.trx"), "<TestRun />");

        Assert.Equal(
            (0, false),
            (DeclaredFiles.Find(fileSystem, ["TestResults/**"], paths, temp.Path, temp.Path, "test.results").Files.Count,
                DeclaredFiles.Names(PathCase.Nearest(fileSystem, temp.Path), ["TestResults/**"], paths, temp.Path, file, "test.results")));
    }

    /// <summary>
    /// How names compare in a results directory that is not made yet - before a run whole, where a report file is judged -
    /// is how its file system compares them: asked of the nearest directory of it that is, so a file to be written there in
    /// another case than the results name is read by them where that file system finds names in any case.
    /// </summary>
    [Fact]
    public void HowNamesCompareInAResultsDirectoryNotMadeYet_IsAskedOfTheNearestThatIs()
    {
        using var temp = new TempDirectory();
        var fileSystem = new HarnessFactory().FileSystem;
        var paths = new LegPaths(temp.Path, temp.Combine("build"));
        var results = temp.Combine("build", "results", "test");

        temp.WriteFile("Held.txt", "held");

        var names = PathCase.In(fileSystem, temp.Path);

        Assert.False(fileSystem.DirectoryExists(results));
        Assert.Same(names, PathCase.Nearest(fileSystem, results));
        Assert.Equal(
            names.Equals("a", "A"),
            DeclaredFiles.Names(PathCase.Nearest(fileSystem, results), ["TestResults/Report.trx"], paths, results, Path.Combine(results, "TestResults", "report.trx"), "test.results"));
    }

    /// <summary>
    /// Where a process of dotnet test has the test applications it starts write their reports is what they read: the last
    /// results directory a property hands them or dotnet test hands them on - after --, in any spelling, in a response file
    /// there or one a property names - or else the last of dotnet test's own, a response file's among them; whole from where
    /// it starts; nowhere where they give none, or none but an empty one; and a process that lists tests writes no report of a run.
    /// </summary>
    /// <param name="arguments">What the process is started with.</param>
    /// <param name="directory">The directory, from where it starts; none where <see langword="null"/>; no reports at all where '-'.</param>
    [Theory]
    [InlineData(new[] { "test", "--results-directory", "r", "--", "--results-directory", "x" }, "x")]
    [InlineData(new[] { "test", "--results-directory", "r", "--", "-Results-Directory:y" }, "y")]
    [InlineData(new[] { "test", "--results-directory", "r", "--", "@b.rsp" }, "g")]
    [InlineData(new[] { "test", "-p:TestingPlatformCommandLineArguments=@b.rsp" }, "g")]
    [InlineData(new[] { "test", "--property:TestingPlatformCommandLineArguments=--results-directory=h", "--", "--results-directory", "x" }, "x")]
    [InlineData(new[] { "test", "--results-directory=r", "--results-directory:s" }, "s")]
    [InlineData(new[] { "test", "@a.rsp" }, "f")]
    [InlineData(new[] { "test", "--results-directory=" }, null)]
    [InlineData(new[] { "test" }, null)]
    [InlineData(new[] { "test", "--list-tests", "--results-directory", "r" }, "-")]
    public void WhereAProcessHasItsApplicationsWriteTheirReports_IsWhatItsOwnArgumentsSay(string[] arguments, string? directory)
    {
        using var temp = new TempDirectory();

        temp.WriteFile("a.rsp", "--results-directory\nf\n");
        temp.WriteFile("b.rsp", "--results-directory g\n");

        Assert.Equal(
            directory == "-" ? null : new TestReports(directory is null ? null : Path.GetFullPath(directory, temp.Path)),
            DotnetTest.ReportsOf(new TestCommand("dotnet", arguments, new EnvironmentVariables()), new HarnessFactory().FileSystem, temp.Path, temp.Path));
    }

    /// <summary>
    /// What dotnet test hands its test applications is read from where it starts them - each project's RunWorkingDirectory,
    /// as the leg's build said it (MSBuildWitness.ApplicationsStart) - never from where dotnet test starts: a response file
    /// they are handed after '--' or by a property, and the results directory they are given, are read from there, and its
    /// own results directory, and a response file of its own, from where it starts. Where where they start is not known,
    /// nothing of theirs is read from anywhere: a results directory of theirs that is not whole names none, and a response
    /// file stands as it is named (the leg is then unproved for it: DotnetTest.Unplaced).
    /// </summary>
    /// <param name="arguments">What the process is started with.</param>
    /// <param name="applications">Where the applications start, of the tree; <see langword="null"/> where that is not known.</param>
    /// <param name="directory">The directory, of the tree; none where <see langword="null"/>.</param>
    [Theory]
    [InlineData(new[] { "test", "--results-directory", "r", "--", "@b.rsp" }, "run", "run/k")]
    [InlineData(new[] { "test", "--results-directory", "r", "--", "--results-directory", "x" }, "run", "run/x")]
    [InlineData(new[] { "test", "-p:TestingPlatformCommandLineArguments=@b.rsp" }, "run", "run/k")]
    [InlineData(new[] { "test", "--results-directory", "r" }, "run", "r")]
    [InlineData(new[] { "test", "@a.rsp" }, "run", "f")]
    [InlineData(new[] { "test", "--results-directory", "r", "--", "@b.rsp" }, null, "r")]
    [InlineData(new[] { "test", "--", "--results-directory", "x" }, null, null)]
    public void WhatTheApplicationsAreHanded_IsReadFromWhereTheyStart(string[] arguments, string? applications, string? directory)
    {
        using var temp = new TempDirectory();

        temp.WriteFile("a.rsp", "--results-directory\nf\n");
        temp.WriteFile("b.rsp", "--results-directory g\n");
        temp.WriteFile("run/b.rsp", "--results-directory k\n");

        Assert.Equal(
            new TestReports(directory is null ? null : Path.GetFullPath(directory, temp.Path)),
            DotnetTest.ReportsOf(
                new TestCommand("dotnet", arguments, new EnvironmentVariables()),
                new HarnessFactory().FileSystem,
                temp.Path,
                applications is null ? null : temp.Combine(applications)));
    }

    /// <summary>
    /// Where where dotnet test starts its test applications is not known - the leg's build said more directories than one
    /// for them, or a record did not say - what they are handed that each reads from there proves nothing of what they read:
    /// each response file, after '--' or by a property, and each results directory, configuration file and run settings
    /// that is not whole, named. So too where it is known, and the run's own records say the applications started
    /// elsewhere - a property only the tests are given moved them - naming where, once each, or that a record does not say:
    /// what they were held to before the run was read where they did not start. Nothing where it is known and they started
    /// there, where what they are handed names no such file, or where the command is not on Microsoft.Testing.Platform.
    /// </summary>
    /// <param name="arguments">What the command is given.</param>
    /// <param name="platform">Whether global.json puts dotnet test on Microsoft.Testing.Platform.</param>
    /// <param name="known">Whether where the applications start is known.</param>
    /// <param name="ran">
    /// Where the run's records say its two applications started, of the tree, where that is not where the build said: <c>-</c>
    /// where a record does not say; none where <see langword="null"/>.
    /// </param>
    /// <param name="named">What the clause names; none where <see langword="null"/>.</param>
    [Theory]
    [InlineData(new[] { "test", "--", "@b.rsp", "--config-file", "c.json" }, true, false, null, "'@b.rsp' and 'c.json'")]
    [InlineData(new[] { "test", "-p:TestingPlatformCommandLineArguments=@b.rsp", "--", "-Results-Directory:x", "--settings", "s.runsettings" }, true, false, null, "'@b.rsp', 'x' and 's.runsettings'")]
    [InlineData(new[] { "test", "--", "@b.rsp" }, true, true, null, null)]
    [InlineData(new[] { "test", "--results-directory", "r", "--", "--report-trx" }, true, false, null, null)]
    [InlineData(new[] { "test", "--", "@b.rsp" }, false, false, null, null)]
    [InlineData(new[] { "test", "--", "@b.rsp" }, true, true, "run", "'@b.rsp'")]
    [InlineData(new[] { "test", "--", "@b.rsp" }, true, true, "-", "'@b.rsp'")]
    [InlineData(new[] { "test", "--", "@b.rsp" }, true, false, "run", "'@b.rsp'")]
    [InlineData(new[] { "test", "--results-directory", "r", "--", "--report-trx" }, true, true, "run", null)]
    [InlineData(new[] { "test", "--", "@b.rsp" }, false, true, "run", null)]
    public void WhatTheApplicationsReadFromWhereTheyStart_ProvesNothingWhereThatIsNotKnown(string[] arguments, bool platform, bool known, string? ran, string? named)
    {
        using var temp = new TempDirectory();

        temp.WriteFile("global.json", platform ? """{ "test": { "runner": "Microsoft.Testing.Platform" } }""" : """{ "sdk": {} }""");

        var invocation = new ResolvedTestInvocation("dotnet", arguments, null, null, null, null, null, [], [], new EnvironmentVariables(), string.Empty, null, temp.Path);
        var where = ran is null or "-" ? null : temp.Combine(ran);
        IReadOnlyList<(string, string?)> elsewhere = ran is null ? [] : [(temp.Combine("A.dll"), where), (temp.Combine("B.dll"), where)];
        var why = !known
            ? "the leg's build said no one such directory for them all"
            : where is null ? "the run started them where a record does not say, not where the leg's build said" : $"the run started them in '{where}', not where the leg's build said";

        Assert.Equal(
            named is null
                ? null
                : $"what its test applications are handed names {named}, which each reads from where dotnet test starts it - its "
                    + $"project's RunWorkingDirectory - and {why}, so what they read is not known",
            DotnetTest.Unplaced(arguments, invocation, new HarnessFactory().FileSystem, temp.Path, known ? temp.Path : null, elsewhere));
    }

    /// <summary>
    /// Where the run's records say its test applications started in more places than one, each place is named once, as one
    /// list - its last apart behind "and", never a run of commas - with that a record does not say where one did its last
    /// item where one does not.
    /// </summary>
    /// <param name="unsaid">Whether a third application's record does not say where it started.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhereTheApplicationsStartedInSeveralPlaces_EachIsNamedOnce_AsOneList(bool unsaid)
    {
        using var temp = new TempDirectory();

        temp.WriteFile("global.json", """{ "test": { "runner": "Microsoft.Testing.Platform" } }""");

        string[] arguments = ["test", "--", "@b.rsp"];
        var invocation = new ResolvedTestInvocation("dotnet", arguments, null, null, null, null, null, [], [], new EnvironmentVariables(), string.Empty, null, temp.Path);
        var run = temp.Combine("run");
        var other = temp.Combine("other");
        List<(string, string?)> elsewhere = [(temp.Combine("A.dll"), run), (temp.Combine("B.dll"), other), (temp.Combine("C.dll"), run)];

        if (unsaid)
        {
            elsewhere.Add((temp.Combine("D.dll"), null));
        }

        var where = unsaid ? $"in '{run}', '{other}' and where a record does not say" : $"in '{run}' and '{other}'";

        Assert.Equal(
            $"what its test applications are handed names '@b.rsp', which each reads from where dotnet test starts it - its project's "
                + $"RunWorkingDirectory - and the run started them {where}, not where the leg's build said, so what they read is not known",
            DotnetTest.Unplaced(arguments, invocation, new HarnessFactory().FileSystem, temp.Path, temp.Path, elsewhere));
    }

    /// <summary>
    /// What dotnet test hands its applications of its command line leaves out each option it keeps, in every spelling it
    /// takes one and its value given after it or joined to it - its property option and its variable option among them,
    /// each from the one list of its spellings - and hands on each other option with what follows it.
    /// </summary>
    [Fact]
    public void WhatDotnetTestHandsItsApplications_LeavesOutEveryOptionItKeeps_InEverySpelling()
    {
        using var temp = new TempDirectory();

        Assert.Equal(
            ["--report-trx", "--filter-class", "Y", "--timeout-x", "1"],
            DotnetTest.HandedOn(
                ["test", "--p:A=B", "--report-trx", "/property:C=D", "--filter-class", "Y", "-e:X=1", "--environment", "Z=2", "-property:E=F", "--timeout-x", "1", "--no-build"],
                new HarnessFactory().FileSystem,
                temp.Path));
    }

    /// <summary>
    /// A digest is SHA-256 of the witness's key and the form a path is asked by, as UTF-8, in lower-case hexadecimal - as
    /// MSBuild's StableStringHash makes it - and a value said as one is read only as one: a mark, its kind, the digest of the
    /// form as it is and of it in upper case.
    /// </summary>
    [Fact]
    public void ADigestOfWhereAReportIsWritten_IsSha256OfTheKeyAndThePath_ReadOnlyAsOne()
    {
        var exact = ReportDigest.Hash("", "abc");
        var upper = ReportDigest.Hash("k", "ABC");

        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", exact);
        Assert.Equal(ReportDigest.Hash("", "kABC"), upper);
        Assert.Equal((true, false), (ReportDigest.Of($"#w{exact}.{upper}")!.Whole, ReportDigest.Of($"#w{exact}.{upper}")!.Legacy));
        Assert.Equal(new ReportDigest(ReportDigest.WholeKind, exact, upper), ReportDigest.Of($"#w{exact}.{upper}"));
        Assert.Equal(new ReportDigest(ReportDigest.PartKind, exact, upper), ReportDigest.Of($"#r{exact}.{upper}"));
        Assert.Equal(new ReportDigest(ReportDigest.LegacyKind, exact, upper), ReportDigest.Of($"#l{exact}.{upper}"));
        Assert.Equal((true, true), (ReportDigest.Of($"#l{exact}.{upper}")!.Whole, ReportDigest.Of($"#l{exact}.{upper}")!.Legacy));
        Assert.Null(ReportDigest.Of($"#x{exact}.{upper}"));
        Assert.Null(ReportDigest.Of($"#r{exact}.{upper.ToUpperInvariant()}"));
        Assert.Null(ReportDigest.Of($"#r{exact}{upper}"));
        Assert.Null(ReportDigest.Of("_"));
        Assert.Null(ReportDigest.Of("r.trx"));
    }

    /// <summary>
    /// A report file the projects of several test applications name, said by the targets file as a digest of where it puts
    /// it and never as its value, is placed by asking whether each file the leg's results read is the one it names - under
    /// the directory the process gave them, or the one their projects give, said as a digest too - and two that name one
    /// such file prove nothing, naming it; two digests alike that no file read is are one file, said on the leg's line
    /// without its name; a value the targets file did not say tells nothing of where they wrote, and proves nothing where
    /// the results read anything, saying each reason MSBuild said no digest of it that is believed once; a file a note
    /// before the run named is not said again; and a file system that compares names in any case is asked in any case.
    /// </summary>
    [Fact]
    public void AReportFileTheProjectsName_IsPlacedByItsDigest_NeverByItsValue()
    {
        using var temp = new TempDirectory();
        var digests = new ReportDigests("k3y", temp.Combine("witness"));
        var results = temp.Combine("results");
        var read = Path.Combine(results, "sub", "r.trx");
        var (a, b) = (temp.Combine("A.dll"), temp.Combine("B.dll"));

        string Said(string form) => $"{ReportDigest.Hash(digests.Key, form)}{ReportDigest.Apart}{ReportDigest.Hash(digests.Key, form.ToUpperInvariant())}";
        string Name(string value) => $"--report-trx-filename={ReportDigest.Mark}{ReportDigest.PartKind}{Said(Path.GetFullPath(value, ReportDigest.DirectoryForm(digests.StandIn)))}";
        string Under(string value) => $"--results-directory={ReportDigest.Mark}{ReportDigest.PartKind}{Said(ReportDigest.DirectoryForm(Path.GetFullPath(value, temp.Path)))}";

        HandedApplication Application(string application, string? directory, params string[] words)
            => new(application, directory, temp.Path, [($"the TestingPlatformCommandLineArguments of '{Path.GetFileName(application)}'", [.. words.Select(word => new AskedArgument(word, null, Own: false))])], digests);

        static HandedApplication Undigested(HandedApplication application, string why) => application with { Undigested = why };

        static (string?, string?) Verdict(string? unproved, string? note) => (unproved, note);

        (string?, string?) Judged(IReadOnlyList<HandedApplication> run, IReadOnlyList<string> found, StringComparer paths, params string[] said)
            => DotnetTest.OneReportFileHanded([run], file => found.Contains(file, paths), found, said, paths);

        var by = "'--report-trx-filename' in the TestingPlatformCommandLineArguments of 'A.dll', '--report-trx-filename' in the TestingPlatformCommandLineArguments of 'B.dll'";
        var lost = $"2 test applications each wrote their report to '{read}', as {by} name it, over the one before it, and the leg's results are read from that file, which says one application's tests alone; {DotnetTest.OwnReportFiles}";
        var left = $"its 2 test applications each wrote their report to one file, as {by} name it, over the one before it: one of them is left there. {DotnetTest.Sentence(DotnetTest.OwnReportFiles)}";

        // Under the directory the process gave them, and under the one their projects give, said as a digest.
        Assert.Equal(Verdict(lost, null), Judged([Application(a, results, Name("sub/r.trx")), Application(b, results, Name("sub/./r.trx"))], [read], StringComparer.Ordinal));
        Assert.Equal(Verdict(lost, null), Judged([Application(a, null, Under("results"), Name("sub/r.trx")), Application(b, null, Under("./results/"), Name("sub/r.trx"))], [read], StringComparer.Ordinal));

        // Two files, one read: nothing; alike and read by nothing: said without its name.
        Assert.Equal(Verdict(null, null), Judged([Application(a, results, Name("sub/r.trx")), Application(b, results, Name("sub/q.trx"))], [read], StringComparer.Ordinal));
        Assert.Equal(Verdict(null, left), Judged([Application(a, results, Name("sub/r.trx")), Application(b, results, Name("sub/r.trx"))], [], StringComparer.Ordinal));
        Assert.Equal(Verdict(null, null), Judged([Application(a, results, Name("sub/r.trx")), Application(b, results, Name("sub/q.trx"))], [], StringComparer.Ordinal));

        // In any case where the file system compares names so, and in its own case where it does not.
        var other = Path.Combine(results, "Sub", "R.trx");

        Assert.Equal(
            Verdict(lost.Replace(read, other, StringComparison.Ordinal), null),
            Judged([Application(a, results, Name("sub/r.trx")), Application(b, results, Name("sub/r.trx"))], [other], StringComparer.OrdinalIgnoreCase));
        Assert.Equal(Verdict(null, left), Judged([Application(a, results, Name("sub/r.trx")), Application(b, results, Name("sub/r.trx"))], [other], StringComparer.Ordinal));

        // A value the targets file did not say, with each reason MSBuild said no digest of it that is believed, once.
        string Unknown(string? why)
            => $"2 test applications were each given one file for a report by {by}, whose value the targets file did not say"
                + $"{(why is null ? string.Empty : $" ({why})")}, so nothing says whether they wrote one file";

        const string None = "MSBuild 18.0.37 made no digest of the harness's calibration text, and none of its digests is believed";
        const string Otherwise = "MSBuild 18.0.37 made its digest of the harness's calibration text otherwise than the harness does, and none of its digests is believed";
        var (first, second) = (Application(a, results, "--report-trx-filename=_"), Application(b, results, "--report-trx-filename", "_"));

        Assert.Equal(
            Verdict($"{Unknown(null)}, and the leg's results may hold one application's report of it alone; {DotnetTest.OwnReportFiles}", null),
            Judged([first, second], [read], StringComparer.Ordinal));
        Assert.Equal(Verdict(null, $"its {Unknown(null)}. {DotnetTest.Sentence(DotnetTest.OwnReportFiles)}"), Judged([first, second], [], StringComparer.Ordinal));
        Assert.Equal(
            Verdict($"{Unknown($"{Otherwise}; {None}")}, and the leg's results may hold one application's report of it alone; {DotnetTest.OwnReportFiles}", null),
            Judged([Undigested(first, Otherwise), Undigested(second, None)], [read], StringComparer.Ordinal));
        Assert.Equal(
            Verdict(null, $"its {Unknown(None)}. {DotnetTest.Sentence(DotnetTest.OwnReportFiles)}"),
            Judged([first, Undigested(second, None)], [], StringComparer.Ordinal));
        Assert.Equal(
            Verdict(null, $"its {Unknown(None)}. {DotnetTest.Sentence(DotnetTest.OwnReportFiles)}"),
            Judged([Undigested(first, None), Undigested(second, None)], [], StringComparer.Ordinal));

        // A file a note before the run named, said as it is or as a digest, whether the results read it or not: said once.
        Assert.Equal(
            Verdict(null, null),
            Judged([Application(a, results, "--report-trx-filename", "sub/r.trx"), Application(b, results, "--report-trx-filename=sub/r.trx")], [], StringComparer.Ordinal, read));
        Assert.Equal(Verdict(null, null), Judged([Application(a, results, Name("sub/r.trx")), Application(b, results, Name("sub/r.trx"))], [], StringComparer.Ordinal, read));
        Assert.Equal(Verdict(null, null), Judged([Application(a, results, Name("sub/r.trx")), Application(b, results, Name("sub/r.trx"))], [read], StringComparer.Ordinal, read));
        Assert.Equal(Verdict(null, null), Judged([Application(a, null, Under("results"), Name("sub/r.trx")), Application(b, null, Under("results"), Name("sub/r.trx"))], [], StringComparer.Ordinal, read));
    }

    /// <summary>
    /// What placing a run's reports costs grows with its places and with the files and how deep they are, never with their
    /// product: each file the results read is hashed once, whatever the number of places, and the places no file is are
    /// grouped by a key of each, never compared one with another - fewer comparisons of paths more than places more.
    /// </summary>
    [Fact]
    public void PlacingARunsReports_CostsItsPlacesAndItsFiles_NeverTheirProduct()
    {
        using var temp = new TempDirectory();
        var hashed = 0;
        var digests = new ReportDigests("k3y", temp.Combine("witness")) { Hashing = (key, form) => { hashed++; return ReportDigest.Hash(key, form); } };
        var results = temp.Combine("results");
        IReadOnlyList<string> found = [.. Enumerable.Range(0, 20).Select(at => Path.Combine(results, "sub", $"f{at}.trx"))];

        string Name(string value)
        {
            var form = Path.GetFullPath(value, ReportDigest.DirectoryForm(digests.StandIn));

            return $"--report-trx-filename={ReportDigest.Mark}{ReportDigest.PartKind}{ReportDigest.Hash(digests.Key, form)}{ReportDigest.Apart}{ReportDigest.Hash(digests.Key, form.ToUpperInvariant())}";
        }

        (int Hashed, int Compared) Work(int places)
        {
            var paths = new CountingPaths(StringComparer.Ordinal);

            hashed = 0;
            _ = DotnetTest.OneReportFileHanded(
                [[
                    .. Enumerable.Range(0, places).Select(at => new HandedApplication(
                        temp.Combine($"A{at}.dll"),
                        results,
                        temp.Path,
                        [($"the TestingPlatformCommandLineArguments of 'A{at}.dll'", [new AskedArgument(Name($"sub/n{at}.trx"), null, Own: false)])],
                        digests)),
                ]],
                _ => true,
                found,
                [],
                paths);

            return (hashed, paths.Compared);
        }

        var (few, many) = (Work(10), Work(300));

        Assert.True(few.Hashed > 0);
        Assert.Equal(few.Hashed, many.Hashed);
        Assert.InRange(many.Compared - few.Compared, 0, 290);
    }

    /// <summary>
    /// A file several applications wrote is asked whether a note before the run named it by one lookup, never held to each
    /// file noted: what placing a run's reports costs never grows with the files written and the files noted together - at
    /// most two comparisons of paths for each file written more, however many were noted.
    /// </summary>
    [Fact]
    public void AFileSeveralApplicationsWrote_IsAskedOfTheNotedFilesByOneLookup_NeverHeldToEach()
    {
        using var temp = new TempDirectory();
        var digests = new ReportDigests("k3y", temp.Combine("witness"));
        var results = temp.Combine("results");
        IReadOnlyList<string> noted = [.. Enumerable.Range(0, 100).Select(at => Path.Combine(results, $"n{at}.trx"))];

        // Each file written by two applications, by a name each gives as it is, under the directory their process gave them.
        int Compared(int written)
        {
            var paths = new CountingPaths(StringComparer.Ordinal);

            _ = DotnetTest.OneReportFileHanded(
                [[
                    .. Enumerable.Range(0, 2 * written).Select(at => new HandedApplication(
                        temp.Combine($"A{at}.dll"),
                        results,
                        temp.Path,
                        [($"the TestingPlatformCommandLineArguments of 'A{at}.dll'", [new AskedArgument($"--report-trx-filename=w{at / 2}.trx", null, Own: false)])],
                        digests)),
                ]],
                _ => true,
                [],
                noted,
                paths);

            return paths.Compared;
        }

        var (few, many) = (Compared(10), Compared(300));

        Assert.True(few > 0);
        Assert.InRange(many - few, 0, 2 * 290);
    }

    /// <summary>A comparer of paths that counts how many times two are compared.</summary>
    private sealed class CountingPaths(StringComparer inner) : StringComparer
    {
        public int Compared { get; private set; }

        public override int Compare(string? x, string? y) => inner.Compare(x, y);

        public override bool Equals(string? x, string? y)
        {
            Compared++;

            return inner.Equals(x, y);
        }

        public override int GetHashCode(string obj) => inner.GetHashCode(obj);
    }

    /// <summary>
    /// Tests that pass and prove nothing of the leg's tree come out unwitnessed, saying each reason there is: what MSBuild
    /// said they ran is not what it said their build made, and what the build they ran on leaves unproved. Tests that fail
    /// fail, and say it beside their own reason; those that were stopped say only that. What an earlier run of them was
    /// said to run is none of this one's, and where the args name no build, nothing MSBuild said is asked.
    /// </summary>
    [Theory]
    [InlineData(true, null, 0, false, LegVerdict.Unwitnessed, "its tests passed, and prove nothing of this leg: dotnet test ran nothing of ")]
    [InlineData(false, "the build is old", 0, false, LegVerdict.Unwitnessed, "its tests passed, and prove nothing of this leg: the build is old")]
    [InlineData(true, "the build is old", 0, false, LegVerdict.Unwitnessed, "its tests passed, and prove nothing of this leg: the build is old; and dotnet test ran nothing of ")]
    [InlineData(true, "the build is old", 3, false, LegVerdict.Failed, "test exited 3; and the build is old; and dotnet test ran nothing of ")]
    [InlineData(true, "the build is old", 3, true, LegVerdict.Failed, "test hung: no output for 1s")]
    public async Task TestsThatProveNothingOfTheLegsTree_AreUnwitnessed_SayingWhy(bool named, string? unproved, int exitCode, bool hung, LegVerdict verdict, string detail)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        temp.WriteFile(Fixture, "fixture");

        // Its build made two test projects. An earlier run was said to run both, and this one runs one of them.
        var tested = Says(temp, factory, made: ["T.dll", "U.dll"]);

        MSBuildWords.Say(tested, Path.GetFullPath("/tree/App.csproj"), Output(temp, "U.dll"));

        var runner = new ScriptedRunner(
            () =>
            {
                MSBuildWords.Say(tested, Path.GetFullPath("/tree/App.csproj"), Output(temp, "T.dll"));

                return Task.CompletedTask;
            },
            exitCode,
            "tests passed")
        {
            Stalled = hung,
        };
        var invocation = new TestInvocation { Runner = "dotnet", Args = ["test", .. named ? ["{buildProject}", "--no-build", "{buildArgs}"] : Array.Empty<string>()], SuccessPattern = "tests passed" };

        var result = await Service(factory, runner).RunAsync(
            new HarnessConfig { Defaults = new HarnessDefaults { StallSeconds = 1, ProcessSampleSeconds = 0, TestCores = 6 } },
            Request(temp, invocation) with { Build = Built, Unproved = unproved },
            TestContext.Current.CancellationToken);

        Assert.Equal(verdict, result.Verdict.Verdict);
        Assert.StartsWith(detail, result.Verdict.Detail, StringComparison.Ordinal);
        Assert.Equal(named && !hung, result.Verdict.Detail!.Contains($"dotnet test ran nothing of {Output(temp, "U.dll")}, which the leg's build made", StringComparison.Ordinal));
    }

    /// <summary>
    /// A dotnet test that ended red before it came to any test project refused to run, and its leg says its own reason: the
    /// first error of its log, else what the log opens with, to the first blank line. Only one that said nothing is told by
    /// what the build made and it left out. Red where the leg blames options that left tests out.
    /// </summary>
    [Theory]
    [InlineData(
        "\nglobal.json defines test runner to be Microsoft.Testing.Platform. All projects must use that test runner.\nThe following test projects are using VSTest test runner:\nT.csproj\n\nSee https://aka.ms/dotnet-test/mtp for more information.",
        "test exited 1; and dotnet test ran no test project, and its log says why: global.json defines test runner to be Microsoft.Testing.Platform. "
            + "All projects must use that test runner. The following test projects are using VSTest test runner: T.csproj")]
    [InlineData("  Determining projects to restore...\nMSBUILD : error MSB1009: Project file does not exist.\n", "test exited 1; and dotnet test ran no test project, and its log says why: msbuild MSB1009")]
    [InlineData("", "test exited 1; and dotnet test ran nothing of ")]
    public async Task ADotnetTestThatRefusedToRun_IsToldByItsOwnReason(string log, string detail)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        _ = Says(temp, factory, made: ["T.dll"]);

        var result = await Service(factory, new ScriptedRunner(() => Task.CompletedTask, 1, log.Split('\n'))).RunAsync(
            new HarnessConfig { Defaults = new HarnessDefaults { StallSeconds = 1, ProcessSampleSeconds = 0, TestCores = 6 } },
            Request(temp, new TestInvocation { Runner = "dotnet", Args = ["test", "{buildProject}", "--no-build", "{buildArgs}"], SuccessPattern = "tests passed" }) with { Build = Built },
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Failed, result.Verdict.Verdict);
        Assert.StartsWith(detail, result.Verdict.Detail, StringComparison.Ordinal);
        Assert.Equal(log.Length == 0, result.Verdict.Detail!.Contains("one of its options", StringComparison.Ordinal));
        Assert.DoesNotContain("See https", result.Verdict.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// What MSBuild said dotnet test ran is held to the environment it was started in too, the leg's build's or the
    /// invocation's: a variable there that can have tests of Microsoft.Testing.Platform pass that failed leaves them
    /// unwitnessed, naming it and never what it holds.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AVariableTheTestsStartWith_IsHeldToo(bool ofTheBuild)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        temp.WriteFile(Fixture, "fixture");

        var tested = Says(temp, factory, made: ["T.dll"]);
        var runner = new ScriptedRunner(
            () =>
            {
                MSBuildWords.Say(tested, Path.GetFullPath("/tree/App.csproj"), Output(temp, "T.dll"), platform: "true");

                return Task.CompletedTask;
            },
            0,
            "tests passed");
        var ignoring = new EnvironmentVariables { ["TESTINGPLATFORM_EXITCODE_IGNORE"] = "2" };
        var invocation = new TestInvocation
        {
            Runner = "dotnet",
            Args = ["test", "{buildProject}", "--no-build", "{buildArgs}"],
            Env = ofTheBuild ? new EnvironmentVariables() : ignoring,
            SuccessPattern = "tests passed",
        };

        var result = await Service(factory, runner).RunAsync(
            Config(),
            Request(temp, invocation) with { Build = ofTheBuild ? Built with { Environment = ignoring } : Built },
            TestContext.Current.CancellationToken);

        Assert.Equal(
            (
                LegVerdict.Unwitnessed,
                "its tests passed, and prove nothing of this leg: dotnet test gives its tests the value of "
                    + "TESTINGPLATFORM_EXITCODE_IGNORE, which can leave tests out or pass tests that failed, and the leg's args "
                    + "do not say it: a project, a file it imports or that stands beside the tests, a variable or a response "
                    + "file does; remove it there, and say it with the leg's args"),
            (result.Verdict.Verdict, result.Verdict.Detail));
    }

    /// <summary>What the leg's build is given, where it has one its tests are to run on.</summary>
    private static Core.Execution.LegBuild Built { get; } = new(
        "/tree/App.slnx",
        ["-p:ArtifactsPath=out", "-p:Marked=yes"],
        new Dictionary<string, string> { ["FLAVOR"] = "built", ["Made"] = "built" });

    /// <summary>
    /// Has the leg's build say it made each of <paramref name="made"/>, every one a test project's; and where its tests are
    /// to say what they run.
    /// </summary>
    private static string Says(TempDirectory temp, HarnessFactory factory, params string[] made) => BuildSays(temp, factory, null, made);

    /// <summary>
    /// Has the leg's build say it made each of <paramref name="made"/>, every one a test project's, each saying
    /// <paramref name="built"/> as its build ended - what it registers, its variables and its options, a <c>|</c> between
    /// two (<see cref="MSBuildWords.Say"/>), nothing where <see langword="null"/>; and where its tests are to say what they run.
    /// </summary>
    private static string BuildSays(TempDirectory temp, HarnessFactory factory, string? built, params string[] made)
    {
        var directory = Output(temp);
        var witness = new MSBuildWitness(factory.FileSystem, temp.Path, directory, Built.Project);

        witness.BeginBuild();

        foreach (var output in made)
        {
            // The lines a record says before what its build said as it ended, as every one this harness writes says them.
            MSBuildWords.Say(
                MSBuildWords.In(directory, witness.MadeArgument),
                Path.GetFullPath("/tree/App.csproj"),
                Output(temp, output),
                calibration: built is null ? null : string.Empty,
                shown: built is null ? null : string.Empty,
                hooks: built is null ? null : string.Empty,
                built: built);
        }

        witness.EndBuild();

        return MSBuildWords.In(directory, MSBuildWitness.TestedArgument(Built.Project, "test"));
    }

    /// <summary>A file in the directory the leg is built in, or that directory.</summary>
    private static string Output(TempDirectory temp, string name = "") => Path.Combine(temp.Combine("build", "x86_64-msvc-release"), name);

    /// <summary>
    /// Args that name what a leg's build is given, on a leg whose tests are given none, are refused as everything else the
    /// run could not start with is: before the leg is built.
    /// </summary>
    [Fact]
    public void ArgsThatNameABuildTheLegsTestsAreNotGiven_AreRefusedBeforeTheBuild()
    {
        using var temp = new TempDirectory();

        var refused = Assert.Throws<HarnessException>(() => Service(new HarnessFactory()).Check(
            Config(),
            Request(temp, new TestInvocation { Runner = "dotnet", Args = ["test", "{buildArgs}"], SuccessPattern = "ok" }) with { BuildProblem = "leg 'a' builds nothing" }));

        Assert.Equal((HarnessExit.ConfigInvalid, "test.args names '{buildArgs}', and leg 'a' builds nothing."), (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// What a leg's build is given is named by the settings' args alone, which were held to what naming it needs: a filter
    /// that spells one is refused as any other name nothing fills in is, beside args that name it or not.
    /// </summary>
    [Theory]
    [InlineData("{buildArgs}", "test")]
    [InlineData("{buildProject}", "test", "{buildProject}", "--no-build", "{buildArgs}")]
    public void AFilter_NamesNothingALegsBuildIsGiven(string filter, params string[] args)
    {
        using var temp = new TempDirectory();

        var refused = Assert.Throws<HarnessException>(() => Service(new HarnessFactory()).Check(
            Config(),
            Request(temp, new TestInvocation { Runner = "dotnet", Args = [.. args], SuccessPattern = "ok" }, filterArg: "--filter") with
            {
                Build = new Core.Execution.LegBuild("/tree/App.slnx", ["-p:ArtifactsPath=out"], new Dictionary<string, string>()),
                Filters = [filter],
            }));

        Assert.StartsWith($"test.args names '{filter}', which nothing", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Tests dotnet runs start with MSBuild's terminal logger off, whatever the shell the harness runs in says: through
    /// VSTest, that logger says neither <c>Passed!</c> nor <c>Total:</c>, which a leg's patterns read, and tests that all
    /// passed were unwitnessed. Variables the leg or the invocation sets go over that, in any case; another runner is given
    /// nothing. Red where the variable is not set, or set over theirs.
    /// </summary>
    [Theory]
    [InlineData("dotnet", null, false, "off")]
    [InlineData("dotnet", "MsBuildTerminalLogger", false, "on")]
    [InlineData("dotnet", "MSBUILDTERMINALLOGGER", true, "on")]
    [InlineData("/opt/sdk/dotnet", null, false, "off")]
    [InlineData("dotnet.exe", null, false, "off")]
    [InlineData("pytest", null, false, null)]
    public async Task TestsDotnetRuns_StartWithTheTerminalLoggerOff_UnlessTheirOwnVariablesSayOfIt(string runner, string? named, bool byTheInvocation, string? started)
    {
        using var temp = new TempDirectory();
        temp.WriteFile(Fixture, "fixture");
        var phase = new ScriptedRunner(() => Task.CompletedTask, 0, "tests passed");
        var env = new EnvironmentVariables();
        var legs = new Dictionary<string, string>();

        if (named is not null)
        {
            ((IDictionary<string, string>)(byTheInvocation ? env : legs))[named] = "on";
        }

        await Service(new HarnessFactory(), phase).RunAsync(
            Config(),
            Request(temp, new TestInvocation { Runner = runner, Args = ["test"], Env = env, SuccessPattern = "tests passed" }) with { LegEnvironment = new LegEnvironment(legs, []) },
            TestContext.Current.CancellationToken);

        Assert.Equal(
            started is null ? [] : [(named ?? "MSBUILDTERMINALLOGGER", started)],
            phase.Started!.Environment.Where(pair => pair.Key.Equals("MSBUILDTERMINALLOGGER", StringComparison.OrdinalIgnoreCase)).Select(pair => (pair.Key, pair.Value!)));
    }

    /// <summary>
    /// A leg tool's run of a leg's tests in the tree (TestRequest.Committed) starts its runner, in the directory it starts
    /// in, with each word of its line and each value of its own env and of its host's beneath it, read from the commit the
    /// tree's HEAD named as a leg tool's call began, before its check, as a runner's step is: a runner, a word begun by
    /// {harnessDir} or naming the directory from where a runner started in the tree starts, an env value naming it so -
    /// its own over its host's of the same name - and
    /// a directory in it, each the commit's, in the call's own copy of it, never the copy every call reads; a word naming
    /// nothing there, and a place the tool keeps there - the leg's results directory - as it is; a filter given as it is
    /// given, whatever it names; and every relative word of a runner started in the commit's copy - in the call's own copy
    /// of it - as written, which it reads there by itself, one climbing out of it among them. Red where
    /// a filter is read as a path (LineWord.AsGiven, by TestInvocationResolver.CommandFor), where the commit is not carried
    /// into the leg's paths
    /// (TestService.Command), where the runner, its words, its env and its host's are not read by it
    /// (TestInvocationResolver.CommandFor's CommittedHarness.Started, CommittedHarness.Handed and
    /// CommittedHarness.HandedVariables), where its host's stands over its own, where they are read at the copy every call reads
    /// (CommittedHarness.Refusing), where a word from the commit's copy is read as a path (CommittedHarness.Handed), or where
    /// the directory it starts in is the tree's, or the copy every call reads (CommittedHarness.StartsIn).
    /// </summary>
    [Fact]
    public async Task ALegToolsRunInTheTree_StartsItsTestsRunnerWhereAndWithWhatTheCommitHolds()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");
        var root = temp.Combine("records", "committed");
        var held = Path.Combine(root, ".harness-config");
        var own = temp.Combine("records", "own");
        var committed = CommittedHarness.Of(
            temp.Path,
            "c0",
            root,
            new HarnessConfig(),
            new HarnessConfig().Worktrees.Root,
            PathCase.Compared,
            directories: CommittedHarness.DirectoriesOf([".harness-config/tools/run-tests", ".harness-config/data/b.txt"]),
            own: own);
        var results = TestResults.DirectoryFor(RunDirectory(temp), Leg, TestService.DefaultPhaseName) + "/r.xml";
        var mine = Path.Combine(own, ".harness-config");
        Directory.CreateDirectory(Path.Combine(held, "tools"));
        Directory.CreateDirectory(Path.Combine(mine, "tools"));

        var fromTheTop = new ScriptedRunner(() => Task.CompletedTask, 0, "tests passed");
        var hosts = new Dictionary<string, string> { ["HOSTS"] = ".harness-config/data/a.txt", ["DATA"] = "the host's" };
        await Service(factory, fromTheTop).RunAsync(
            Config(),
            Request(temp, new TestInvocation
            {
                Runner = ".harness-config/tools/run-tests",
                Args = ["{harnessDir}/data/a.txt", ".harness-config/data/b.txt", "--x", "src/c.txt", "{resultsDir}/r.xml"],
                Env = new EnvironmentVariables { ["DATA"] = ".harness-config/data/b.txt", ["PLAIN"] = "src/c.txt" },
                SuccessPattern = "tests passed",
            }, filterArg: "--filter") with { Committed = committed, Filters = [".harness-config/data/b.txt"], LegEnvironment = new LegEnvironment(hosts, []) },
            TestContext.Current.CancellationToken);

        Assert.Equal(
            (Path.Combine(mine, "tools", "run-tests"), temp.Path),
            (fromTheTop.Started!.FileName, fromTheTop.Started.WorkingDirectory));
        Assert.Equal(
            [Path.Combine(mine, "data", "a.txt"), Path.Combine(mine, "data", "b.txt"), "--x", "src/c.txt", results, "--filter", ".harness-config/data/b.txt"],
            fromTheTop.Started.Arguments);
        Assert.Equal(
            (Path.Combine(mine, "data", "b.txt"), "src/c.txt", Path.Combine(mine, "data", "a.txt")),
            (fromTheTop.Started.Environment["DATA"], fromTheTop.Started.Environment["PLAIN"], fromTheTop.Started.Environment["HOSTS"]));

        var inside = new ScriptedRunner(() => Task.CompletedTask, 0, "tests passed");
        await Service(factory, inside).RunAsync(
            Config(),
            Request(temp, new TestInvocation { Runner = "./run-tests", Args = ["../data/b.txt", "../../src/c.txt", "--x"], WorkingDirectory = ".harness-config/tools", SuccessPattern = "tests passed" }) with { Committed = committed },
            TestContext.Current.CancellationToken);

        Assert.Equal(
            (Path.Combine(mine, "tools", "run-tests"), Path.Combine(mine, "tools")),
            (inside.Started!.FileName, inside.Started.WorkingDirectory));
        Assert.Equal(["../data/b.txt", "../../src/c.txt", "--x"], inside.Started.Arguments);
    }

    /// <summary>
    /// A leg tool's run of a leg's tests whose runner, a word of its line, the directory it starts in, or a value of its own
    /// env or its host's, reaches a name of the commit that is refused - a link the commit holds outside the actions
    /// directory, never followed, at which nothing was written - is refused in that name's own words before its runner
    /// starts, never started on a path that is not there, the refusal naming the leg's test command and which of them
    /// reached it: a word as its line writes it, a variable by its name. Red where the refusal of any is dropped
    /// (TestInvocationResolver.CommandFor, by CommittedHarness.Started, CommittedHarness.StartsIn and
    /// CommittedHarness.HandedVariables), or names the name alone (CommittedHarness.Refusing).
    /// </summary>
    /// <param name="way">What reaches the refused name: the runner, a word, its start, a value of its env or its host's.</param>
    /// <param name="by">What the refusal names as reaching it.</param>
    [Theory]
    [InlineData("runner", "its program")]
    [InlineData("word", "its word '{harnessDir}/tools/out/data.txt'")]
    [InlineData("start", "the directory it starts in")]
    [InlineData("env", "the variable 'DATA' of its own env")]
    [InlineData("host", "the variable 'DATA' of its host's env")]
    public async Task ALegToolsTestRunnerOrEnvReachingARefusedNameOfTheCommit_IsRefusedInItsWords_NothingStarted(string way, string by)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        const string Refusal = "the link '.harness-config/tools/out' leads out of the commit's .harness-config, and is never followed";
        temp.WriteFile(Fixture, "fixture");
        var committed = CommittedHarness.Of(
            temp.Path,
            "c0",
            temp.Combine("records", "committed"),
            new HarnessConfig(),
            new HarnessConfig().Worktrees.Root,
            PathCase.Compared,
            refused: new Dictionary<string, string>(StringComparer.Ordinal) { [".harness-config/tools/out"] = Refusal },
            own: temp.Combine("records", "own"));
        var invocation = way switch
        {
            "runner" => new TestInvocation { Runner = ".harness-config/tools/out/run-tests", SuccessPattern = "tests passed" },
            "word" => new TestInvocation { Runner = ".harness-config/tools/run-tests", Args = ["--data", "{harnessDir}/tools/out/data.txt"], SuccessPattern = "tests passed" },
            "start" => new TestInvocation { Runner = ".harness-config/tools/run-tests", WorkingDirectory = ".harness-config/tools/out", SuccessPattern = "tests passed" },
            "env" => new TestInvocation
            {
                Runner = ".harness-config/tools/run-tests",
                Env = new EnvironmentVariables { ["DATA"] = ".harness-config/tools/out/data.txt" },
                SuccessPattern = "tests passed",
            },
            _ => new TestInvocation { Runner = ".harness-config/tools/run-tests", SuccessPattern = "tests passed" },
        };
        var hosts = new Dictionary<string, string>();

        if (way == "host")
        {
            hosts["DATA"] = ".harness-config/tools/out/data.txt";
        }

        Directory.CreateDirectory(temp.Combine(".harness-config", "tools", "out"));
        var runner = new ScriptedRunner(() => Task.CompletedTask, 0, "tests passed");

        var refused = await Assert.ThrowsAsync<HarnessException>(() => Service(factory, runner).RunAsync(
            Config(),
            Request(temp, invocation) with { Committed = committed, LegEnvironment = new LegEnvironment(hosts, []) },
            TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.ConfigInvalid, $"The leg's test command reaches a refused name of the commit by {by}: {Refusal}"),
            (refused.ExitCode, refused.Message));
        Assert.Null(runner.Started);
    }

    /// <summary>
    /// A leg tool's run of a leg's tests in the tree hands each word of its runner's line and each value of its own env
    /// naming no place in the tree's .harness-config exactly as written - an option and an address ending in a separator,
    /// a directory of the tree ending in one - and a word naming a directory there with a separator at its end as the
    /// commit's, in the call's own copy, the separator kept; and a runner whose start directory is written with a separator
    /// at its end starts there, in the tree, a word climbing from there into the directory read from the commit, in the
    /// call's own copy. Red where a word or a value ending
    /// in a separator is read as a path of the tree (CommittedHarness.Handed, by the walk's CommittedHarness.Reach), where
    /// the separator is dropped (CommittedHarness.Spelt), or where a start written so is taken as one in the commit's copy,
    /// its relative words handed as written (CommittedHarness.Handed).
    /// </summary>
    [Fact]
    public async Task ALegToolsRunInTheTree_HandsEveryWordNamingNoPlaceOfTheCommitExactlyAsWritten()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        temp.WriteFile(Fixture, "fixture");
        var own = temp.Combine("records", "own");
        var held = Path.Combine(own, ".harness-config");
        var committed = CommittedHarness.Of(temp.Path, "c0", temp.Combine("records", "committed"), new HarnessConfig(), new HarnessConfig().Worktrees.Root, PathCase.Compared, own: own);
        Directory.CreateDirectory(temp.Combine("scripts"));

        var fromTheTop = new ScriptedRunner(() => Task.CompletedTask, 0, "tests passed");
        await Service(factory, fromTheTop).RunAsync(
            Config(),
            Request(temp, new TestInvocation
            {
                Runner = "./run-tests",
                Args = ["--output=out/", "http://localhost:5000/", "src/", ".harness-config/data/"],
                Env = new EnvironmentVariables { ["BASE_URL"] = "http://localhost:5000/" },
                SuccessPattern = "tests passed",
            }) with { Committed = committed },
            TestContext.Current.CancellationToken);

        Assert.Equal(
            ["--output=out/", "http://localhost:5000/", "src/", Path.Combine(held, "data") + Path.DirectorySeparatorChar],
            fromTheTop.Started!.Arguments);
        Assert.Equal("http://localhost:5000/", fromTheTop.Started.Environment["BASE_URL"]);

        var fromScripts = new ScriptedRunner(() => Task.CompletedTask, 0, "tests passed");
        await Service(factory, fromScripts).RunAsync(
            Config(),
            Request(temp, new TestInvocation { Runner = "./run-tests", Args = ["../.harness-config/data/b.txt"], WorkingDirectory = "scripts/", SuccessPattern = "tests passed" }) with { Committed = committed },
            TestContext.Current.CancellationToken);

        Assert.Equal(
            (temp.Combine("scripts") + Path.DirectorySeparatorChar, Path.Combine(held, "data", "b.txt")),
            (fromScripts.Started!.WorkingDirectory, Assert.Single(fromScripts.Started.Arguments)));
    }

    private static TestService Service(
        HarnessFactory factory,
        IProcessRunner? phaseRunner = null,
        IProcessTable? processTable = null,
        IWatchKind? watch = null,
        IFileSystem? fileSystem = null,
        IReadOnlyList<ITestShardStrategy>? strategies = null)
        => new(
            new PhaseRunner(phaseRunner ?? factory.ProcessRunner, fileSystem ?? factory.FileSystem, factory.Output),

            // This machine's own watcher, unless a test says what watches: one that will not start, say.
            watch is null
                ? new InputFingerprint(fileSystem ?? factory.FileSystem, factory.Platform, factory.Output)
                : new InputFingerprint(fileSystem ?? factory.FileSystem, factory.Platform, watch),

            // A table that answers, rather than the platform's own source: that one is a program on
            // Windows, and these tests are about the verdict rather than about a reading of the machine. It has
            // to answer, though — a reading that failed is reported as unmeasured, so a double that
            // quietly failed would make every one of these legs unmeasured and hide what they pin.
            new ProcessSampler(processTable ?? new QuietProcessTable(), factory.Platform, factory.Output),
            fileSystem ?? factory.FileSystem,
            factory.GitClient,
            factory.Output,
            strategies);

    /// <summary>The configuration a row runs under: no process sampled, and the silence bound given, none where 0.</summary>
    /// <param name="stallSeconds">How long a phase may say nothing before it is stopped; 0 for no bound.</param>
    private static HarnessConfig Config(int stallSeconds = 0) => new()
    {
        Defaults = new HarnessDefaults { StallSeconds = stallSeconds, ProcessSampleSeconds = 0, TestCores = 6 },
    };

    private static string RunDirectory(TempDirectory temp)
        => temp.Combine(".harness-config", "runs", "20260916-100000-0a1b2c3d");

    /// <summary>
    /// A child that prints each of <paramref name="printed"/> on its own line, or exits zero having
    /// printed nothing when there is nothing to print. This assembly is the child, exactly as the
    /// process tests use it, so what the runner says is what the test decided it says.
    /// </summary>
    private static TestInvocation Child(params string[] printed)
    {
        var quiet = printed.Length == 0;

        return new TestInvocation
        {
            Runner = TestHost.DotnetExecutable,
            Args = quiet ? ["exec", TestHost.AssemblyPath, "0"] : ["exec", TestHost.AssemblyPath, .. printed],
            Env = new EnvironmentVariables
            {
                [TestHost.ChildModeVariable] = quiet ? "exit" : "echo-args",
            },
            SuccessPattern = "tests passed",
        };
    }

    private static TestRequest Request(
        TempDirectory temp,
        TestInvocation child,
        string? successPattern = null,
        string? countPattern = null,
        string? filterArg = null,
        string? excludeArg = null,
        TestInvocation? windows = null,
        string? labelArg = null,
        List<string>? remoteExcludes = null,
        List<string>? ownIsolation = null,
        List<string>? keepOnFailure = null,
        long? keepOnFailureCapBytes = null,
        List<string>? results = null)
    {
        var all = new TestInvocation
        {
            Runner = child.Runner,
            Args = child.Args,
            Env = child.Env,
            WorkingDirectory = child.WorkingDirectory,
            SuccessPattern = successPattern ?? child.SuccessPattern,
            CountPattern = countPattern,
            FilterArg = filterArg,
            ExcludeArg = excludeArg,
            LabelArg = labelArg,
            RemoteExcludes = remoteExcludes,
            OwnIsolation = ownIsolation,
            KeepOnFailure = keepOnFailure,
            KeepOnFailureCapBytes = keepOnFailureCapBytes,
            Results = results,
        };

        return new TestRequest
        {
            Leg = Leg,
            TreeRoot = temp.Path,
            BuildDirectory = temp.Combine("build", "x86_64-msvc-release"),
            RunDirectory = RunDirectory(temp),
            LegSettings = new LegConfig
            {
                Os = PlatformNames.Windows,
                Processor = PlatformNames.X64,
                Config = "release",
                Test = new TestConfig { All = all, Windows = windows },
            },
            PlatformKey = PlatformNames.Windows,
            Inputs = [Fixture],
        };
    }

    /// <summary>
    /// A runner that does something to the tree while the phase is running, then reports what the
    /// suite said. The edit is what a real suite cannot be made to make at a known moment.
    /// </summary>
    private sealed class ScriptedRunner(Func<Task> duringRun, int exitCode, params string[] lines) : IProcessRunner
    {
        /// <summary>What the phase asked to start.</summary>
        public ProcessRequest? Started { get; private set; }

        /// <summary>
        /// Whether it says nothing more once it has done what it does and said its first line, so the silence bound stops it:
        /// it reports that stop at once - stopped, what it wrote kept - as a runner does once the bound's own source has
        /// fired, so no row waits the bound out; the bound's own wait is
        /// <see cref="PhaseRunnerTests.AStallBound_StopsAPhaseThatGoesQuiet"/>'s.
        /// </summary>
        public bool Stalled { get; init; }

        /// <summary>
        /// What a process it starts inherits beside what it is given, standing in for this process's own variables, which a
        /// test never sets; nothing more where <see langword="null"/>.
        /// </summary>
        public IReadOnlyDictionary<string, string?>? Inherited { get; init; }

        /// <summary>What it writes to stderr before what it prints, each a line.</summary>
        public IReadOnlyList<string> Errors { get; init; } = [];

        /// <summary>How many processes of the leg's tests it started, the question of the SDK aside.</summary>
        public int Began { get; private set; }

        /// <summary>How many of them have not ended.</summary>
        public int Running { get; private set; }

        /// <summary>The version its <c>dotnet --version</c> names.</summary>
        public string Sdk { get; init; } = "10.0.116";

        /// <summary>What each process it starts ends with, asked as it ends; the one code of every process where <see langword="null"/>.</summary>
        public Func<int>? Exits { get; init; }

        public IReadOnlyDictionary<string, string?> Sees(IReadOnlyDictionary<string, string?> environment)
        {
            var given = new Dictionary<string, string?>(Inherited ?? new Dictionary<string, string?>());

            foreach (var (name, value) in environment)
            {
                given[name] = value;
            }

            return ProcessRunner.Sees(given).AsReadOnly();
        }

        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);

            if (request.Arguments is ["--version"])
            {
                return SaidSdk(request, Sdk);
            }

            Started = request;
            Began++;
            Running++;

            try
            {
                await duringRun().ConfigureAwait(false);

                if (Stalled)
                {
                    // Quiet after its first line until the silence bound, whose own source alone says it fired, stops it.
                    request.OnOutputLine?.Invoke("starting");
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                }
            }
            finally
            {
                Running--;
            }

            foreach (var line in Errors)
            {
                request.OnErrorLine?.Invoke(line);
            }

            foreach (var line in lines)
            {
                request.OnOutputLine?.Invoke(line);
            }

            return new ProcessResult(Exits?.Invoke() ?? exitCode, string.Concat(lines.Select(line => line + "\n")), string.Concat(Errors.Select(line => line + "\n")), TimeSpan.FromMilliseconds(5), TimedOut: false);
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }
}
