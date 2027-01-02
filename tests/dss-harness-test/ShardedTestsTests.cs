using System.Text.Json.Nodes;
using DssHarness.Core.Build;
using DssHarness.Core.Codebase;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Testing.Shards;
using ChangeAsked = DssHarness.Core.Testing.Affected.AffectedChange;

namespace DssHarness.Tests;

/// <summary>
/// A leg's tests run in shards as one run: each shard is a process of its own over the units it was dealt, what it
/// reported is held to them, and the leg has one verdict, one count, one digest and one line that keeps each shard.
/// </summary>
public sealed class ShardedTestsTests
{
    private const string Leg = "win-msvc-release";
    private const string Fixture = "corpus/sample.txt";

    /// <summary>
    /// Why a pass would prove nothing of the leg's tree - its build is one an earlier run left - is said of a split leg as
    /// of any other, once for all its shards: their pass is unwitnessed.
    /// </summary>
    [Fact]
    public async Task ASplitLegsPass_ThatProvesNothingOfItsTree_IsUnwitnessed()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1))) { Unproved = "the build is old" };

        var result = await kit.RunAsync(new ShardSplit(2));

        Assert.Equal((LegVerdict.Unwitnessed, "its tests passed, and prove nothing of this leg: the build is old"), (result.Entry.Verdict, result.Entry.Detail));
    }

    /// <summary>
    /// Every unit runs in exactly one shard, each shard a process of its own with its own results directory and log, and
    /// the leg passes with the tests of all of them counted together. Its line keeps the split, what its units were dealt
    /// from and what each shard was dealt, and its one test phase took as long as its shards, beside each other, did.
    /// </summary>
    [Fact]
    public async Task EachUnitRunsInOneShard_AndTheLegIsOneRunOfThemAll()
    {
        using var kit = new Kit(Units(("A", 3), ("B", 2), ("C", 2), ("D", 1)));

        kit.Takes = shard => TimeSpan.FromSeconds(shard == "s2of3" ? 9 : 4);

        var result = await kit.RunAsync(new ShardSplit(3));

        Assert.Equal((LegVerdict.Passed, string.Empty), (result.Entry.Verdict, result.Entry.Detail));
        Assert.Equal(8, result.Entry.TestCount);
        Assert.Equal(
            ["s1of3: A.1 A.2 A.3", "s2of3: B.1 B.2 D.1", "s3of3: C.1 C.2"],
            kit.Ran.Order(StringComparer.Ordinal));
        Assert.Equal(
            new LegShards(3, null, 4, [new(1, 3, 1, 3, 4, "passed"), new(2, 3, 2, 3, 9, "passed"), new(3, 3, 1, 2, 4, "passed")], "94631fb7167375ad"),
            result.Entry.Shards);
        Assert.Equal([new PhaseRecord("test", TimeSpan.FromSeconds(9), false)], result.Entry.Phases);
        Assert.Equal(TimeSpan.FromSeconds(9), result.Entry.CommandTime);
        Assert.Equal(
            ["test.list.log", "test.s1of3.log", "test.s2of3.log", "test.s3of3.log"],
            Directory.GetFiles(Path.Combine(kit.Records, Leg), "*.log").Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal(
            ["list", "s1of3", "s2of3", "s3of3"],
            Directory.GetDirectories(Path.Combine(kit.Records, Leg, "results", "test")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Null(result.Entry.TailPhase);
        Assert.Null(result.Entry.Red);
    }

    /// <summary>
    /// The leg's test phase took as long as at least one of its shards ran: neither the slowest's time alone, where another
    /// ran on after it, nor the time of all of them added up, nor any of the time when none ran. Here one runs for ten
    /// seconds, another from the sixth - past the first's end, or within it - and a unit that must run alone for five from
    /// the thirtieth.
    /// </summary>
    [Theory]
    [InlineData(10, 21)]
    [InlineData(2, 15)]
    public async Task TheLegsPhase_TookAsLongAsAtLeastOneOfItsShardsRan(int second, int phase)
    {
        TestUnit serial = new("Serial", [new("Serial.1", "1")]) { Alone = true };
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var kit = new Kit([.. Units(("A", 1), ("B", 1)), serial]);

        kit.During = process =>
        {
            if (process == "s1of2")
            {
                started.TrySetResult();
            }
        };
        kit.Takes = process => TimeSpan.FromSeconds(process switch { "s1of2.2" => 5, "s2of2" => second, _ => 10 });
        kit.Admit = async (unit, token) =>
        {
            if (unit.Unit == "s2of2")
            {
                await started.Task.WaitAsync(token);
                kit.Clock.Advance(TimeSpan.FromSeconds(6));
            }
            else if (kit.Beside.Count == 2)
            {
                kit.Clock.Advance(TimeSpan.FromSeconds(24));
            }

            return await kit.Admitted(unit, token);
        };

        var result = await kit.RunAsync(new ShardSplit(2));

        Assert.Equal([15d, second], result.Entry.Shards!.Ran.Select(shard => shard.Seconds));
        Assert.Equal([new PhaseRecord("test", TimeSpan.FromSeconds(phase), false)], result.Entry.Phases);
        Assert.Equal(TimeSpan.FromSeconds(phase), result.Entry.CommandTime);
    }

    /// <summary>
    /// A leg whose units make fewer shards than were asked for runs one for each, named for how many there are, and its
    /// line says so: a count of shards is a bound, not a promise.
    /// </summary>
    [Fact]
    public async Task FewerUnitsThanShards_RunInOneShardEach_AndTheLineSaysSo()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1)));

        var result = await kit.RunAsync(new ShardSplit(8));

        Assert.Equal(["s1of2: A.1", "s2of2: B.1"], kit.Ran.Order(StringComparer.Ordinal));
        Assert.Equal("2 shard(s) of the 8 asked for: its 2 unit(s) can be dealt to no more", result.Entry.Shards!.Describe());
    }

    /// <summary>
    /// A shard's results that lack a test it was dealt are red, though its runner exited 0: the unit is named, whole in the
    /// line's list and the shard's own, and so is each unit a theory reported too few rows of.
    /// </summary>
    [Fact]
    public async Task AShardThatReportedFewerTestsThanItWasDealt_IsRed_ItsUnitsNamed()
    {
        TestUnit theory = new("T", [new("T.rows", "1"), new("T.rows", "2"), new("T.rows", "3")]);
        using var kit = new Kit([.. Units(("A", 2), ("B", 2)), theory]);

        kit.Reports = (_, tests) => tests.Except(["B.2"]).Where((test, at) => test != "T.rows" || at != tests.ToList().LastIndexOf("T.rows"));

        var result = await kit.RunAsync(new ShardSplit(2));
        var shard = Assert.Single(result.Entry.Shards!.Ran, shard => shard.Verdict == "failed" && shard.Index == 2);

        Assert.Equal(
            (LegVerdict.Failed, "test.s1of2 exited 0: it did not report 1 of the 2 unit(s) it was dealt whole: T"),
            (result.Entry.Verdict, result.Entry.Detail));
        Assert.Equal(["T"], result.Entry.Named);
        Assert.Equal("test.s2of2 exited 0: it did not report 1 of the 1 unit(s) it was dealt whole: B", shard.Detail);
        Assert.Equal(["B"], shard.Unreported);
        Assert.Equal("test.s1of2", result.Entry.TailPhase);
        Assert.Equal(["test.s1of2", "test.s2of2"], result.Entry.Shards!.Ran.Select(ran => ran.Phase));
        Assert.NotEmpty(result.Entry.LogTail);
    }

    /// <summary>
    /// What its strategy knows may have kept a listed test from its shard's report follows the units it did not report.
    /// </summary>
    [Fact]
    public async Task WhatMayHaveKeptATestFromTheReport_IsSaidOfTheUnitsNotReported()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1)));

        kit.Strategy.MayBeGone = "its data may have changed";
        kit.Reports = (_, tests) => tests.Except(["B.1"]);

        Assert.Equal(
            "test.s2of2 exited 0: it did not report 1 of the 1 unit(s) it was dealt whole: B (its data may have changed)",
            (await kit.RunAsync(new ShardSplit(2))).Entry.Detail);
    }

    /// <summary>
    /// A shard whose reports hold a test another was dealt, or that was never listed, is red though its runner exited 0 and
    /// it reported all it was dealt: it ran more than it was given. Each is named with the shard it was dealt to, whole in
    /// the line's list and the shard's own - of one shard run alone, whose others run elsewhere, as of all of them.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData(1)]
    public async Task AShardThatReportedATestItWasNotDealt_IsRed_EachNamedWithTheShardItWasDealtTo(int? only)
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1)));

        kit.Reports = (process, tests) => process == "s1of2" ? [.. tests, "B.1", "Z.1", "B.1"] : tests;

        var result = await kit.RunAsync(new ShardSplit(2, only));
        var shard = result.Entry.Shards!.Ran[0];

        Assert.Equal(
            (LegVerdict.Failed, "test.s1of2 exited 0: it reported 2 test(s) it was not dealt: B.1 (dealt to s2of2), Z.1 (never listed)"),
            (result.Entry.Verdict, result.Entry.Detail));
        Assert.Equal(["B.1 (dealt to s2of2)", "Z.1 (never listed)"], result.Entry.Named);
        Assert.Equal([new UndealtTest("B.1", "s2of2"), new UndealtTest("Z.1")], shard.Undealt!);
        Assert.Null(shard.Unreported);
        Assert.Equal("test.s1of2", result.Entry.TailPhase);
        Assert.All(result.Entry.Shards.Ran.Skip(1), other => Assert.Equal("passed", other.Verdict));
    }

    /// <summary>
    /// A name listed more than once - each row of a theory, or a batch that held one - may be reported more often than it
    /// was listed: how many rows it has when it runs is its own, and none of them is a test the shard was not dealt.
    /// </summary>
    [Fact]
    public async Task ANameReportedMoreOftenThanItWasListed_IsWhole()
    {
        TestUnit theory = new("T", [new("T.rows", "1"), new("T.rows", "2")]);
        using var kit = new Kit([.. Units(("A", 1)), theory]);

        kit.Reports = (_, tests) => tests.Contains("T.rows") ? [.. tests, "T.rows"] : tests;

        var result = await kit.RunAsync(new ShardSplit(2));

        Assert.Equal((LegVerdict.Passed, string.Empty), (result.Entry.Verdict, result.Entry.Detail));
    }

    /// <summary>
    /// A process whose reports say none of its tests ran - each skipped, or disabled - need not print what only tests that
    /// ran print, as the leg's whole run need not for each of its tests: it passes where another process of the leg did
    /// print it, and where one shard alone is run, whose others run elsewhere. Where a test of it ran, where no process
    /// printed it, and where it exited as nothing that passes does, it is red as any run of the leg's tests is.
    /// </summary>
    [Theory]
    [InlineData(null, "s1of2", "B.1", 0, LegVerdict.Passed, "")]
    [InlineData(2, "", "B.1", 0, LegVerdict.Passed, "")]
    [InlineData(null, "s1of2", "", 0, LegVerdict.Unwitnessed, "test.s2of2 exited 0 and its success pattern never matched its output")]
    [InlineData(2, "", "", 0, LegVerdict.Unwitnessed, "test.s2of2 exited 0 and its success pattern never matched its output")]
    [InlineData(null, "", "A.1 B.1", 0, LegVerdict.Unwitnessed, "test.s1of2 exited 0 and its success pattern never matched its output")]
    [InlineData(null, "s1of2", "B.1", 3, LegVerdict.Failed, "test.s2of2 exited 3")]
    public async Task AProcessNoneOfWhoseTestsRan_IsAskedForNoMatch_WhereTheLegHasOne(
        int? only,
        string says,
        string skipped,
        int exit,
        LegVerdict verdict,
        string detail)
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1)));

        kit.Says = process => says.Split(' ').Contains(process);
        kit.Skips = test => skipped.Split(' ').Contains(test);
        kit.Exits = process => process == "s2of2" ? exit : 0;

        var result = await kit.RunAsync(new ShardSplit(2, only));
        var shard = result.Entry.Shards!.Ran[^1];

        Assert.Equal((verdict, detail), (result.Entry.Verdict, result.Entry.Detail));
        Assert.Equal((2, only is null && says.Length == 0 ? "unwitnessed" : Verdicts.Display(verdict)), (shard.Index, shard.Verdict));
    }

    /// <summary>
    /// A red shard of a runner whose report takes the place of what it prints names its failed tests in the leg's digest,
    /// read from that report by the one reader of results files though the invocation declares none; one whose console says
    /// them is read from its console alone.
    /// </summary>
    [Theory]
    [InlineData(false, "B.1")]
    [InlineData(true, "")]
    public async Task ARedShardsOwnReport_NamesItsFailedTests_WhereItTakesTheConsolesPlace(bool prints, string failed)
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1)));

        kit.Strategy.PrintsItsSummary = prints;
        kit.Strategy.Made = run => run with { Report = Path.Combine(run.Results, "report.xml") };
        kit.Exits = _ => 1;
        kit.Times = _ => null;
        kit.Written = report => report.Replace("<testcase name=\"B.1\"/>", "<testcase name=\"B.1\"><failure message=\"broke\"/></testcase>", StringComparison.Ordinal);

        var result = await kit.RunAsync(new ShardSplit(2));

        Assert.Equal(LegVerdict.Failed, result.Entry.Verdict);
        Assert.Equal(failed.Length == 0 ? Array.Empty<string>() : [failed], (result.Entry.Digest?.Failures ?? []).Select(failure => failure.Id));
    }

    /// <summary>
    /// A process of a runner whose report takes the place of the summary its console would print - which the success pattern
    /// is read from - is held to its report in its place: where it ended well and its report, read whole, names every test it
    /// was dealt, it passes though nothing printed the pattern, a shard run alone too. One that names fewer, or ended
    /// otherwise, is what it is; and a runner whose console says its summary is held to the pattern as ever.
    /// </summary>
    [Theory]
    [InlineData(false, null, "", "", 0, LegVerdict.Passed, "")]
    [InlineData(false, 2, "", "", 0, LegVerdict.Passed, "")]
    [InlineData(false, null, "", "B.1", 0, LegVerdict.Passed, "")]
    [InlineData(false, null, "", "", 3, LegVerdict.Failed, "test.s2of2 exited 3")]
    [InlineData(true, null, "", "", 0, LegVerdict.Unwitnessed, "test.s1of2 exited 0 and its success pattern never matched its output")]
    public async Task AProcessWhoseReportTakesTheSummarysPlace_IsHeldToItsReport(
        bool prints,
        int? only,
        string says,
        string skipped,
        int exit,
        LegVerdict verdict,
        string detail)
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1)));

        kit.Strategy.PrintsItsSummary = prints;
        kit.Says = process => says.Split(' ').Contains(process);
        kit.Skips = test => skipped.Split(' ').Contains(test);
        kit.Exits = process => process == "s2of2" ? exit : 0;

        var result = await kit.RunAsync(new ShardSplit(2, only));

        Assert.Equal((verdict, detail), (result.Entry.Verdict, result.Entry.Detail));
    }

    /// <summary>
    /// A process whose runner ends with the code it has for no test found passes, where its whole report names what it was
    /// dealt and none that ran, and another process of the run here did find some: the leg's whole run ends as one that
    /// passed. Any other code is what it is, and so is that one where a test of it ran, where no other process here found
    /// any, where one shard is run alone, whose others show nothing here, and for a runner that has no such code.
    /// </summary>
    [Theory]
    [InlineData(null, "s1of2", "B.1", 79, 79, LegVerdict.Passed, "")]
    [InlineData(null, "s1of2", "B.1", 79, 80, LegVerdict.Failed, "test.s2of2 exited 80")]
    [InlineData(null, "s1of2", "", 79, 79, LegVerdict.Failed, "test.s2of2 exited 79")]
    [InlineData(null, "", "B.1", 79, 79, LegVerdict.Failed, "test.s2of2 exited 79")]
    [InlineData(2, "", "B.1", 79, 79, LegVerdict.Failed, "test.s2of2 exited 79")]
    [InlineData(null, "s1of2", "B.1", null, 79, LegVerdict.Failed, "test.s2of2 exited 79")]
    public async Task AProcessThatFoundNoTest_PassesWhereAnotherHereFoundSome(
        int? only,
        string says,
        string skipped,
        int? noTests,
        int exit,
        LegVerdict verdict,
        string detail)
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1)));

        kit.Strategy.NoTests = noTests;
        kit.Says = process => says.Split(' ').Contains(process);
        kit.Skips = test => skipped.Split(' ').Contains(test);
        kit.Exits = process => process == "s2of2" ? exit : 0;

        var result = await kit.RunAsync(new ShardSplit(2, only));
        var shard = result.Entry.Shards!.Ran[^1];

        Assert.Equal((verdict, detail), (result.Entry.Verdict, result.Entry.Detail));
        Assert.Equal((2, Verdicts.Display(verdict)), (shard.Index, shard.Verdict));
    }

    /// <summary>
    /// What a runner runs of its own accord in each run that needs it is neither a test a shard was dealt nor one it was
    /// not, whichever of them reports it: it makes none red, and shows nothing of what one was dealt.
    /// </summary>
    [Theory]
    [InlineData(true, LegVerdict.Passed, "")]
    [InlineData(false, LegVerdict.Failed, "test.s2of2 exited 0: it did not report 1 of the 1 unit(s) it was dealt whole: B")]
    public async Task WhatTheRunnerRunsOfItsOwnAccord_IsNoTestAShardWasDealt_NorOneItWasNot(bool itsOwn, LegVerdict verdict, string detail)
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1)));

        kit.Strategy.Needed = new HashSet<string> { "SetUp.1" };
        kit.Reports = (process, tests) => itsOwn || process == "s1of2" ? ["SetUp.1", .. tests] : ["SetUp.1"];

        var result = await kit.RunAsync(new ShardSplit(2));

        Assert.Equal((verdict, detail), (result.Entry.Verdict, result.Entry.Detail));
    }

    /// <summary>
    /// A process that its strategy says did otherwise than the leg's whole run would is red, though it exited 0 and its
    /// report holds all it was dealt; where the report itself cannot be read, that is what is said.
    /// </summary>
    [Theory]
    [InlineData(true, "test.s2of2 exited 0: of test.s2of2, it skipped what another shard's tests let run")]
    [InlineData(false, "test.s2of2 exited 0: of test.s2of2, it wrote no report of the tests it ran; it did not report 1 of the 1 unit(s) it was dealt whole: B")]
    public async Task AProcessThatDidOtherwiseThanTheWholeRun_IsRed(bool reported, string detail)
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1)));

        kit.Strategy.Did = run => Path.GetFileName(run.Results) == "s2of2" ? "it skipped what another shard's tests let run" : null;
        kit.Written = report => reported || !report.Contains("B.1", StringComparison.Ordinal) ? report : null;

        var result = await kit.RunAsync(new ShardSplit(2));

        Assert.Equal((LegVerdict.Failed, detail), (result.Entry.Verdict, result.Entry.Detail));
        Assert.Equal(["passed", "failed"], result.Entry.Shards!.Ran.Select(shard => shard.Verdict));
    }

    /// <summary>
    /// What no line cmd.exe is handed carries to a batch file as it is is refused before any shard starts or asks for its
    /// slot, whichever shard it is of; anything else runs, what cmd reads as its own quoted for it.
    /// </summary>
    [Theory]
    [InlineData("plain", false)]
    [InlineData("a&b", false)]
    [InlineData("^a$", false)]
    [InlineData("a(b)", false)]
    [InlineData("50%", true)]
    [InlineData("a\"b", true)]
    public async Task ABatchFilesArguments_ThatNoLineCarries_AreRefusedBeforeAnyShard(string argument, bool refused)
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1)));

        kit.Admit = kit.Admitted;
        kit.Strategy.Made = run => Path.GetFileName(run.Results) == "s2of2"
            ? run with { Command = run.Command with { Program = "run.cmd", Arguments = [run.Command.Arguments[0], argument, .. run.Command.Arguments.Skip(1)] } }
            : run;

        if (!refused)
        {
            Assert.Equal(LegVerdict.Passed, (await kit.RunAsync(new ShardSplit(2))).Entry.Verdict);
            return;
        }

        var thrown = await Assert.ThrowsAsync<HarnessException>(() => kit.RunAsync(new ShardSplit(2)));

        Assert.Equal(
            (HarnessExit.CommandFailed,
                $"cmd.exe reads again what 'run.cmd' is given, and one argument of it - '{argument}' - holds {BatchFiles.UnsaidSaid}, "
                + "which no line carries to it as it is. No test was run. Start the program that 'run.cmd' starts instead."),
            (thrown.ExitCode, thrown.Message));
        Assert.Empty(kit.Ran);
        Assert.Empty(kit.Asked);
    }

    /// <summary>
    /// Whatever strategy gives a shard its command, a dotnet test on Microsoft.Testing.Platform whose applications write xUnit
    /// v3's own report runs them one at a time, last of its own arguments - as the whole command its shards are held to does:
    /// xUnit v3 names that report by the microsecond each application started in, in the one results directory a shard's
    /// applications share, so two started together would write one file. Microsoft's TRX extension's report is no such
    /// report, and VSTest's dotnet test takes no such option.
    /// </summary>
    /// <param name="platform">Whether global.json puts dotnet test on Microsoft.Testing.Platform.</param>
    /// <param name="report">The report each command asks its applications for.</param>
    /// <param name="oneAtATime">Whether they run one at a time.</param>
    [Theory]
    [InlineData(true, "--report-xunit-trx", true)]
    [InlineData(true, "--report-trx", false)]
    [InlineData(false, "--report-xunit-trx", false)]
    public async Task AShardOfAPlatformDotnetTestWritingXunitsReport_RunsItsApplicationsOneAtATime_WhateverGaveIt(bool platform, string report, bool oneAtATime)
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1)));

        File.WriteAllText(Path.Combine(kit.Tree, "global.json"), platform ? """{ "test": { "runner": "Microsoft.Testing.Platform" } }""" : """{ "sdk": {} }""");
        kit.Program = "dotnet";
        kit.Args = ["test", "{resultsDir}"];
        kit.Strategy.Made = run => run with { Command = run.Command with { Arguments = [run.Results, "--", report, run.Given] } };
        kit.Strategy.WholeMade = run => run with { Command = run.Command with { Arguments = [run.Results, "--", report] } };

        var result = await kit.RunAsync(new ShardSplit(2, null, Proves: true));
        IReadOnlyList<string> own = oneAtATime ? [DotnetTest.ParallelApplicationsOption, "1"] : [];

        Assert.Equal(LegVerdict.Passed, result.Entry.Verdict);
        Assert.Equal(
            [("s1of2", own), ("s2of2", own), ("whole", own)],
            kit.Commands.Select(started => (started.Process, (IReadOnlyList<string>)[.. started.Arguments.Skip(1).TakeWhile(argument => argument != "--")])).OrderBy(started => started.Process, StringComparer.Ordinal),
            (expected, actual) => expected.Item1 == actual.Item1 && expected.Item2.SequenceEqual(actual.Item2));
    }

    /// <summary>
    /// A shard's command that gives a dotnet test on Microsoft.Testing.Platform another number of applications at once, where
    /// they write xUnit v3's own report, is refused after the listing and before any shard starts, naming what it gives:
    /// the number is never put aside unsaid.
    /// </summary>
    [Fact]
    public async Task AShardOfAPlatformDotnetTestGivenAnotherNumberOfApplicationsAtOnce_IsRefusedBeforeAnyShard()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1)));

        File.WriteAllText(Path.Combine(kit.Tree, "global.json"), """{ "test": { "runner": "Microsoft.Testing.Platform" } }""");
        kit.Program = "dotnet";
        kit.Args = ["test", "{resultsDir}"];
        kit.Strategy.Made = run => run with { Command = run.Command with { Arguments = [run.Results, "--max-parallel-test-modules", "4", "--", "--report-xunit-trx", run.Given] } };

        var thrown = await Assert.ThrowsAsync<HarnessException>(() => kit.RunAsync(new ShardSplit(2)));

        Assert.Equal(
            (HarnessExit.CommandFailed,
                "The leg's dotnet test gives --max-parallel-test-modules '4' while its test applications write xUnit v3's own report "
                    + "('--report-xunit-trx'), which xUnit v3 names by the microsecond each application started in, in the one results "
                    + "directory they share: two started together write one file, and the report of one of them is lost. No test was "
                    + "run; give it 1, or leave it out, and each report is kept."),
            (thrown.ExitCode, thrown.Message));
        Assert.Empty(kit.Ran);
    }

    /// <summary>A listing is never started with what cmd.exe would read again either: it is refused as a shard would be.</summary>
    [Fact]
    public async Task AListing_ThatCmdWouldReadAgain_IsNeverStarted()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1)));

        kit.Strategy.Lists = command => command with { Program = "run.cmd", Arguments = ["50%"] };

        var thrown = await Assert.ThrowsAsync<HarnessException>(() => kit.RunAsync(new ShardSplit(2)));

        Assert.StartsWith("cmd.exe reads again what 'run.cmd' is given, and one argument of it - '50%' - holds", thrown.Message, StringComparison.Ordinal);
        Assert.Null(kit.ListedIn);
    }

    /// <summary>
    /// One of a shard's processes none of whose tests ran passes beside another of it that did print what the success
    /// pattern matches, and one whose report cannot be read whole says nothing of what ran.
    /// </summary>
    [Theory]
    [InlineData(false, LegVerdict.Passed, "")]
    [InlineData(true, LegVerdict.Failed, "test.s1of1.2 exited 0 and its success pattern never matched its output; of test.s1of1.2, its report 'report.xml' could not be read whole: ")]
    public async Task AProcessNoneOfWhoseTestsRan_IsToldByItsWholeReport(bool torn, LegVerdict verdict, string detail)
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1)));

        kit.Strategy.Together = "one";
        kit.Strategy.Most = 1;
        kit.Says = process => process == "s1of1";
        kit.Skips = test => test == "B.1";
        kit.Written = report => torn && report.Contains("B.1", StringComparison.Ordinal) ? report[..report.IndexOf("</testsuite>", StringComparison.Ordinal)] : report;

        var result = await kit.RunAsync(new ShardSplit(2));

        Assert.Equal(verdict, result.Entry.Verdict);
        Assert.StartsWith(detail, result.Entry.Detail, StringComparison.Ordinal);
        Assert.Equal(detail.Length == 0, result.Entry.Detail is "");
        Assert.Equal(torn ? "test.s1of1.2" : null, result.Entry.TailPhase);
    }

    /// <summary>
    /// The tests of a process that says no count and whose tests none ran add nothing to the leg's count, as they add
    /// nothing to the whole run's; one whose tests ran and that says none leaves no count at all.
    /// </summary>
    [Theory]
    [InlineData("B.1", 1)]
    [InlineData("", null)]
    [InlineData("A.1 B.1", 1)]
    public async Task AProcessThatSaysNoCount_AddsNothing_WhereNoneOfItsTestsRan(string skipped, int? count)
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1)));

        kit.Counts = process => process == "s1of2";
        kit.Skips = test => skipped.Split(' ').Contains(test);

        Assert.Equal(count, (await kit.RunAsync(new ShardSplit(2))).Entry.TestCount);
    }

    /// <summary>
    /// A leg's count is the sum of its processes', and each process's the sum of its parts: a runner that says a total for
    /// each of several projects - as VSTest does, two of which can end at once and print theirs on one line - is counted
    /// whole, in a shard's process and so in the leg, as a run that is not split is.
    /// </summary>
    /// <param name="shards">How many shards the units are dealt to: one process, or two.</param>
    /// <param name="count">What the leg counts.</param>
    [Theory]
    [InlineData(1, 10)]
    [InlineData(2, 20)]
    public async Task EachProcessesCount_IsTheSumOfItsParts_AndTheLegs_OfItsProcesses(int shards, int count)
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1)));

        kit.CountPattern = @"ran (?<part>\d+) tests";
        kit.Counts = _ => false;
        kit.Lines = process => process == "s1of2"
            ? new[] { "ran 2 tests", "ran 3 tests", "ran 1 tests and ran 4 tests" }
            : new[] { "ran 4 tests", "ran 6 tests" };

        Assert.Equal(count, (await kit.RunAsync(new ShardSplit(shards))).Entry.TestCount);
    }

    /// <summary>
    /// A shard that crashed part-way says both how it ended and every unit it never reported, and one that wrote no report,
    /// or one that cannot be read, is red for that too: what it ran cannot be told.
    /// </summary>
    [Theory]
    [InlineData("crash", 139, "test.s1of1 exited 139; it did not report 2 of the 3 unit(s) it was dealt whole: B, C")]
    [InlineData("none", 0, "test.s1of1 exited 0: of test.s1of1, it wrote no report of the tests it ran; it did not report 3 of the 3 unit(s) it was dealt whole: A, B, C")]
    [InlineData("torn", 0, "test.s1of1 exited 0: of test.s1of1, its report 'report.xml' could not be read whole: ")]
    public async Task AShardThatCrashed_OrWroteNoWholeReport_IsRed_SayingWhatItNeverReported(string how, int exit, string detail)
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1), ("C", 1)));

        // Three units that run as one, so one shard holds them all whatever was asked for.
        kit.Strategy.Together = "one";
        kit.Exits = _ => exit;
        kit.Reports = (_, tests) => how == "crash" ? tests.Take(1) : tests;
        kit.Written = report => how switch
        {
            "none" => null,
            "torn" => report[..report.IndexOf("</testsuite>", StringComparison.Ordinal)],
            _ => report,
        };

        var result = await kit.RunAsync(new ShardSplit(2));

        Assert.Equal(LegVerdict.Failed, result.Entry.Verdict);
        Assert.StartsWith(detail, result.Entry.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// The leg is as its worst shard, and among those that failed, as the first a bound stopped: that one is why the rest
    /// of the story is missing. Its own log stands for the leg.
    /// </summary>
    [Fact]
    public async Task AShardABoundStopped_NamesTheLegsVerdict_AheadOfOneThatMerelyFailed()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1), ("C", 1)));

        kit.Exits = shard => shard == "s1of3" ? 1 : 0;
        kit.Stalls = shard => shard is "s2of3" or "s3of3";

        var result = await kit.RunAsync(new ShardSplit(3));

        Assert.Equal((LegVerdict.Failed, "test.s2of3 hung: no output for 1s"), (result.Entry.Verdict, result.Entry.Detail));
        Assert.Equal("test.s2of3", result.Entry.TailPhase);
        Assert.Equal(["failed", "failed", "failed"], result.Entry.Shards!.Ran.Select(shard => shard.Verdict));
    }

    /// <summary>
    /// The red shards' findings are one digest, each failure with the shard that ran it, over the whole of each - its
    /// declared results read from its own directory. Ranges of the log stay only where the log is the one that stands for
    /// the leg: a range of another shard's lines would be read in it. A count no shard said is no count.
    /// </summary>
    [Fact]
    public async Task TheShardsDigests_AreOneDigest_EachFailureKeepingItsShard()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1), ("C", 1)));

        kit.Exits = shard => shard == "s2of3" ? 0 : 1;
        kit.Lines = shard => [$"1/1 Test #7: in_{shard} ...***Failed  0.03 sec"];
        kit.Program = "ctest";

        var result = await kit.RunAsync(new ShardSplit(3));

        Assert.Equal(
            [("in_s1of3", (1, 3), true), ("in_s3of3", (3, 3), false)],
            result.Entry.Digest!.Failures.Select(failure => (failure.Id, failure.Shard!.Value, failure.Log is not null)));
        Assert.Equal((2, "test.s1of3"), (result.Entry.Digest.Failed, result.Entry.TailPhase));
        Assert.Null(result.Entry.TestCount);

        // The third shard's failure is in no line of the first's log, the one the leg's entry names, so a model is handed
        // both by their ids however little that log costs, and never that log in their place. Red where the digest did not
        // say it holds what its log does not (ResultDigest.Gathering.Join).
        var handed = ResultDigest.Handed(result.Entry.Digest, [], PhaseParsers.AsRead, WholeLog.OfText("1/1 Test #7: in_s1of3 ...***Failed  0.03 sec", (_, line) => line));

        Assert.True(result.Entry.Digest.BeyondItsLog);
        Assert.Empty(handed.Lines);
        Assert.Equal("f1", handed.Digest!["first"]!["item"]!.GetValue<string>());
        Assert.Equal(["f2"], handed.Digest["items"]!.AsArray().Select(row => row!["id"]!.GetValue<string>()));
    }

    /// <summary>
    /// A leg whose one red shard's own log says every failure of it is read from that log alone, its shards that passed
    /// adding nothing: its digest says nothing of another source, so the whole log may stand for it where it costs less.
    /// </summary>
    [Fact]
    public async Task OneRedShardsDigest_IsReadFromItsLogAlone()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1), ("C", 1)));

        kit.Exits = shard => shard == "s2of3" ? 1 : 0;
        kit.Lines = shard => [$"1/1 Test #7: in_{shard} ...***Failed  0.03 sec"];
        kit.Program = "ctest";

        var digest = (await kit.RunAsync(new ShardSplit(3))).Entry.Digest!;

        Assert.Equal((1, false), (digest.Failed, digest.BeyondItsLog));
    }

    /// <summary>
    /// Every test a red leg's shards report red is kept on its line, however many - by its name, with the unit of the listing
    /// that holds it and the shard that ran it, a shard's after the one before it; one no unit lists is kept with no unit.
    /// </summary>
    [Fact]
    public async Task EveryTestTheShardsReportRed_IsKept_WithItsUnitAndItsShard()
    {
        using var kit = new Kit(Units(("A", 2), ("B", 1)));

        kit.Exits = _ => 1;
        kit.Fails = test => test is "A.2" or "B.1" or "Z.1";
        kit.Reports = (process, tests) => process == "s1of2" ? [.. tests, "Z.1"] : tests;

        var result = await kit.RunAsync(new ShardSplit(2));

        Assert.Equal(LegVerdict.Failed, result.Entry.Verdict);
        Assert.Equal([new LegRedTest("A.2", "A", 1), new LegRedTest("Z.1", null, 1), new LegRedTest("B.1", "B", 2)], result.Entry.Red!.Tests);
        Assert.Null(result.Entry.Red.Unknown);
    }

    /// <summary>
    /// A leg whose shards ran under a filter given its runner as written keeps every test their reports named, each once -
    /// what that filter selected, known from its own run - every one where each shard reported, whole, what it was dealt;
    /// where one did not, came to neither a pass nor a failure - its output never matched its success pattern - or was stopped
    /// by a bound, why they may not be every one; those their reports say did not run apart, as skipped. A leg with no filter
    /// keeps none.
    /// </summary>
    [Fact]
    public async Task ALegsShardsRunUnderAFilterAsWritten_KeepEveryTestTheirReportsNamed()
    {
        using var kit = new Kit(Units(("A", 3), ("B", 2))) { Filters = ["A", "B"] };
        using var part = new Kit(Units(("A", 3), ("B", 2))) { Filters = ["A", "B"] };
        using var unwitnessed = new Kit(Units(("A", 3), ("B", 2))) { Filters = ["A", "B"], Says = process => process != "s2of2" };
        using var plain = new Kit(Units(("A", 3), ("B", 2)));

        part.Reports = (process, tests) => process == "s2of2" ? tests.Except(["B.2"]) : tests;

        Assert.Equal(new LegReported(["A.1", "A.2", "A.3", "B.1", "B.2"]) { Filtered = true }, (await kit.RunAsync(new ShardSplit(2))).Entry.Reported);

        // A test each shard's reports say did not run is kept apart, whichever shard ran it.
        using var skips = new Kit(Units(("A", 3), ("B", 2))) { Filters = ["A", "B"], Skips = test => test is "A.2" or "B.1" };

        Assert.Equal(new LegReported(["A.1", "A.2", "A.3", "B.1", "B.2"], skipped: ["A.2", "B.1"]) { Filtered = true }, (await skips.RunAsync(new ShardSplit(2))).Entry.Reported);
        Assert.Equal(new LegReported(["A.1", "A.2", "A.3", "B.1"], "s2of2 did not report 1 unit(s) it was dealt whole: B") { Filtered = true }, (await part.RunAsync(new ShardSplit(2))).Entry.Reported);
        Assert.Null((await plain.RunAsync(new ShardSplit(2))).Entry.Reported);

        // Every shard reported whole what it was dealt, and one of them came to neither a pass nor a failure.
        var neither = (await unwitnessed.RunAsync(new ShardSplit(2))).Entry;

        Assert.Equal(LegVerdict.Unwitnessed, neither.Verdict);
        Assert.Equal(new LegReported(["A.1", "A.2", "A.3", "B.1", "B.2"], "s2of2 came to unwitnessed, so its reports may not name every test it was to run") { Filtered = true }, neither.Reported);

        // Every shard reported whole what it was dealt, and a bound stopped one of them: what it had still to run may have gone
        // unreported, whatever its reports name, and that bound is said ahead of any other reason.
        using var stopped = new Kit(Units(("A", 3), ("B", 2))) { Filters = ["A", "B"], Stalls = process => process == "s2of2" };
        var bound = (await stopped.RunAsync(new ShardSplit(2))).Entry;

        Assert.Equal(LegVerdict.Failed, bound.Verdict);
        Assert.Equal(new LegReported(["A.1", "A.2", "A.3", "B.1", "B.2"], "test.s2of2 hung: no output for 1s, so its reports may not name every test it was to run") { Filtered = true }, bound.Reported);
    }

    /// <summary>
    /// A leg given a filter as written tells nothing of a unit as a whole, for none knows which tests of it the filter left - only
    /// that a test of it is red - and says it was filtered, in shards and in one process alike; run whole, each unit is told. Red
    /// where one path tells what the other does not.
    /// </summary>
    /// <param name="shards">How many shards it is split into; none for one process.</param>
    /// <param name="filtered">Whether it is given a filter.</param>
    /// <param name="fails">The test that fails; none where empty.</param>
    /// <param name="told">What its line tells of its units, by a <c>|</c>.</param>
    [Theory]
    [InlineData(0, true, "", "")]
    [InlineData(2, true, "", "")]
    [InlineData(0, true, "A.2", "A:red")]
    [InlineData(2, true, "A.2", "A:red")]
    [InlineData(0, false, "A.2", "A:red|B:passed")]
    [InlineData(2, false, "A.2", "A:red|B:passed")]
    public async Task AUnit_IsToldAsAWhole_OnlyWhereNoFilterAsWrittenChose(int shards, bool filtered, string fails, string told)
    {
        using var kit = new Kit(Units(("A", 2), ("B", 1)))
        {
            Filters = filtered ? ["A", "B"] : [],
            Fails = test => test == fails,
            Exits = _ => fails.Length > 0 ? 1 : 0,
            EachTest = true,
            Results = shards == 0 ? ["{resultsDir}/report.xml"] : null,
        };

        var reported = (await kit.RunAsync(shards == 0 ? null : new ShardSplit(shards))).Entry.Reported!;

        Assert.Equal((filtered, told), (reported.Filtered, string.Join('|', reported.Listed!.Select(name => $"{name.Name}:{name.Came}"))));
        Assert.Equal(["A.1", "A.2", "B.1"], reported.Tests);
    }

    /// <summary>
    /// A class of which a part ran is told by its line only where a test of it is red: a part that passed is no class that did,
    /// so a cell that cites the class is not shown by one of its tests, while the test that ran is. A class that ran whole is told
    /// as before. In one shard and in several alike. Red where the passed part tells of the class.
    /// </summary>
    /// <param name="shards">How many shards it is split into; none for one process.</param>
    /// <param name="fails">The test that fails; none where empty.</param>
    /// <param name="told">What its line tells of its units, by a <c>|</c>.</param>
    /// <param name="shown">What a class's closure reads of the class run in part, and of the test of it that ran.</param>
    [Theory]
    [InlineData(0, "", "A:passed", " passed")]
    [InlineData(2, "", "A:passed", " passed")]
    [InlineData(0, "B.1", "A:passed|B:red", "red red")]
    [InlineData(2, "B.1", "A:passed|B:red", "red red")]
    public async Task AClassOfWhichAPartRan_IsNeverToldAsPassed(int shards, string fails, string told, string shown)
    {
        using var kit = new Kit(Units(("A", 1), ("B", 3)))
        {
            Affected = Ask(Reached("A"), Reached("B.1")),
            Fails = test => test == fails,
            Exits = _ => fails.Length > 0 ? 1 : 0,
            EachTest = true,
        };

        var entry = (await kit.RunAsync(shards == 0 ? null : new ShardSplit(shards))).Entry;

        Assert.Equal(["A.1", "B.1"], entry.Reported!.Tests);
        Assert.Equal(told, string.Join('|', entry.Reported.Listed!.Select(name => $"{name.Name}:{name.Came}")));

        var line = ClassClosureReported.Of(LedgerDocument.Read(CheckStepRunnerTests.Ledger(entry))!.Legs!.Single(), measured: true);

        Assert.Equal(shown, $"{line.Came.GetValueOrDefault("B")} {line.Came.GetValueOrDefault("B.1")}");
    }

    /// <summary>
    /// How long a part of a class took is not kept as how long the class takes, by which a later run of it whole is dealt:
    /// what was kept of the class stays, and what ran whole is kept anew.
    /// </summary>
    [Fact]
    public async Task WhatAPartOfAClassTook_IsNotKeptAsTheClasss()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 3))) { Affected = Ask(Reached("A"), Reached("B.1")) };
        var costs = new TestCosts(kit.Harness.FileSystem, kit.Harness.Output, TestCosts.PathFor(kit.Records));

        costs.Keep(Leg, new Dictionary<string, double> { ["A"] = 30, ["B"] = 90 });
        await kit.RunAsync(new ShardSplit(2));

        Assert.Equal([("A", 0.5), ("B", 90d)], costs.Of(Leg).OrderBy(unit => unit.Key, StringComparer.Ordinal).Select(unit => (unit.Key, unit.Value)));
    }

    /// <summary>
    /// A leg given a work item's choice of its tests, in that item's own run - which asks its line to keep how each test came
    /// out - keeps every test its reports named, each once, those they say did not run apart: how each test of the units it
    /// chose came out, which a unit that passed does not say of a test of it its run skipped - what the gate judges that
    /// item's own run of a test by - and how the unit it chose came out, by its own name. The same choice nobody asked it of
    /// keeps none: the choice alone asks nothing of its line.
    /// </summary>
    [Fact]
    public async Task ALegGivenAWorkItemsChoice_KeepsEveryTestItsReportsNamed_TheSkippedApart()
    {
        using var kit = new Kit(Units(("A", 2), ("B", 1))) { Affected = Ask(Reached("A")), Skips = test => test == "A.2", EachTest = true };
        using var unasked = new Kit(Units(("A", 2), ("B", 1))) { Affected = Ask(Reached("A")), Skips = test => test == "A.2" };

        var entry = (await kit.RunAsync(split: null)).Entry;
        var plain = (await unasked.RunAsync(split: null)).Entry;

        Assert.Equal(LegVerdict.Passed, entry.Verdict);
        Assert.Equal(["A.1", "A.2"], entry.Reported!.Tests);
        Assert.Equal((null, "A.2"), (entry.Reported.Unknown, Assert.Single(entry.Reported.Skipped)));
        Assert.Equal([new LegListedCame("A", AgainOutcomes.Passed)], entry.Reported.Listed);
        Assert.Equal((LegVerdict.Passed, (LegReported?)null), (plain.Verdict, plain.Reported));
    }

    /// <summary>
    /// However many tests the shards report red, the leg's line names every one: 120, where the digest beside them keeps
    /// the first 50 for a reader.
    /// </summary>
    [Fact]
    public async Task EveryTestTheShardsReportRed_IsKept_HoweverMany()
    {
        using var kit = new Kit(Units(("A", 60), ("B", 60)));

        kit.Exits = _ => 1;
        kit.Fails = _ => true;

        var result = await kit.RunAsync(new ShardSplit(2));

        Assert.Equal(
            kit.Strategy.Everything.Select(test => test[..test.IndexOf('.', StringComparison.Ordinal)]).Order(StringComparer.Ordinal),
            result.Entry.Red!.Tests.Select(test => test.Unit!).Order(StringComparer.Ordinal));
        Assert.Equal(kit.Strategy.Everything.Order(StringComparer.Ordinal), result.Entry.Red.Tests.Select(test => test.Name).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A shard that did not report a unit it was dealt whole may hold a red test no report names: which of the leg's tests
    /// are red is said not to be known whole, naming the shard and the unit, beside those its reports did name.
    /// </summary>
    [Fact]
    public async Task AShardThatDidNotReportAUnitItWasDealt_SaysWhichTestsAreRedIsNotKnownWhole()
    {
        using var kit = new Kit(Units(("A", 3), ("B", 2)));

        kit.Exits = _ => 1;
        kit.Fails = test => test == "A.1";
        kit.Reports = (process, tests) => process == "s2of2" ? tests.Except(["B.2"]) : tests;

        var result = await kit.RunAsync(new ShardSplit(2));

        Assert.Equal([new LegRedTest("A.1", "A", 1)], result.Entry.Red!.Tests);
        Assert.Equal("s2of2 did not report 1 unit(s) it was dealt whole: B", result.Entry.Red.Unknown);
    }

    /// <summary>
    /// A part of the leg's run that failed though its reports, read whole, name no red test - a shard beside one that named
    /// its red test, or the whole command its shards are held to - failed for what none of its tests' reports name: which of
    /// the leg's tests are red is said not to be known whole, naming the part, beside those another part did name.
    /// </summary>
    /// <param name="whole">Whether the part is the whole command, its shards passed, rather than a shard.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APartThatFailedThoughItsReportsNameNoRedTest_SaysWhichTestsAreRedIsNotKnownWhole(bool whole)
    {
        using var kit = new Kit(Units(("A", 3), ("B", 2)));

        kit.Exits = process => whole ? process == "whole" ? 1 : 0 : 1;
        kit.Fails = test => !whole && test == "A.1";

        var result = await kit.RunAsync(new ShardSplit(2, null, Proves: whole));

        Assert.Equal(LegVerdict.Failed, result.Entry.Verdict);
        Assert.Equal(whole ? Array.Empty<LegRedTest>() : [new LegRedTest("A.1", "A", 1)], result.Entry.Red!.Tests);
        Assert.Equal(
            $"{(whole ? "the leg's whole command" : "s2of2")} failed, yet no report of it names a red test, so which of its tests are red, if any, is not known",
            result.Entry.Red.Unknown);
    }

    /// <summary>
    /// A part of the leg's run that failed, its reports naming red tests, may have failed beyond them unless its runner says
    /// by what it ended with that its failure is theirs alone: a shard by the code its own process ended with, and the whole
    /// command its shards are held to alike.
    /// </summary>
    /// <param name="proved">Whether the part is the whole command, its shards passed, rather than a shard.</param>
    /// <param name="aloneBy">The code its runner ends with only where its red tests alone failed it; none where nothing says so.</param>
    /// <param name="beyond">The part and why it may have failed beyond them, by a <c>|</c>; empty where its failure is theirs alone.</param>
    [Theory]
    [InlineData(false, null, "s1of2|it ended 1")]
    [InlineData(false, 2, "s1of2|it ended 1")]
    [InlineData(false, 1, "")]
    [InlineData(true, null, "the leg's whole command|it ended 1")]
    [InlineData(true, 1, "")]
    public async Task APartThatFailedAndNamedRedTests_MayHaveFailedBeyondThem_UnlessItsRunnerSaysOtherwise(bool proved, int? aloneBy, string beyond)
    {
        using var kit = new Kit(Units(("A", 3), ("B", 2)));
        var whole = false;

        kit.Strategy.AloneBy = aloneBy;
        kit.During = process => whole = process == "whole";
        kit.Exits = process => (proved ? process == "whole" : process == "s1of2") ? 1 : 0;
        kit.Fails = test => (!proved || whole) && test == "A.1";

        var result = await kit.RunAsync(new ShardSplit(2, null, Proves: proved));

        Assert.Equal(LegVerdict.Failed, result.Entry.Verdict);
        Assert.Equal(["A.1"], result.Entry.Red!.Tests.Select(test => test.Name));
        Assert.Null(result.Entry.Red.Unknown);
        Assert.Equal(beyond.Length == 0 ? null : new LegRedBeyond(beyond.Split('|')[0], beyond.Split('|')[1]), result.Entry.Red.Beyond);
    }

    /// <summary>
    /// A part that reported otherwise than it is held to, beside red tests it named, failed by that too: its run may have
    /// failed beyond them, though its process ended with the code its runner says its red tests alone end it with - a shard
    /// that reported a test it was not dealt, and the whole command that ran a test its shards did not.
    /// </summary>
    /// <param name="proved">Whether the part is the whole command, its shards passed, rather than a shard.</param>
    /// <param name="part">The part, as the leg's red names it.</param>
    /// <param name="why">Why it may have failed beyond its red tests.</param>
    [Theory]
    [InlineData(false, "s1of2", "it reported 1 test(s) it was not dealt: Z.1 (never listed)")]
    [InlineData(true, "the leg's whole command", "the shards did not run 1 test(s) as it did: Z.1")]
    public async Task APartThatReportedOtherwise_BesideItsRedTests_MayHaveFailedBeyondThem(bool proved, string part, string why)
    {
        using var kit = new Kit(Units(("A", 3), ("B", 2)));
        var whole = false;

        kit.Strategy.AloneBy = 1;
        kit.During = process => whole = process == "whole";
        kit.Exits = process => (proved ? process == "whole" : process == "s1of2") ? 1 : 0;
        kit.Fails = test => (!proved || whole) && test == "A.1";
        kit.Reports = (process, tests) => process == (proved ? "whole" : "s1of2") ? [.. tests, "Z.1"] : tests;

        var result = await kit.RunAsync(new ShardSplit(2, null, Proves: proved));

        Assert.Equal(["A.1"], result.Entry.Red!.Tests.Select(test => test.Name));
        Assert.Equal(new LegRedBeyond(part, why) { Shown = true }, result.Entry.Red.Beyond);
    }

    /// <summary>
    /// The strategy that serves the runner is told how a part that failed, its reports naming red tests, ended: whether each
    /// test it was dealt reported an outcome - a shard that left one of them unreported did not, nor one whose reports were
    /// not read whole, nor the whole command that reported otherwise than its shards between them or whose report was not
    /// read whole - and the command it was started as.
    /// </summary>
    /// <param name="proved">Whether the part is the whole command, its shards passed, rather than a shard.</param>
    /// <param name="how">How it reported: <c>all</c> its tests, it <c>drops</c> one, or its reports are <c>unread</c>.</param>
    /// <param name="reported">What its strategy is told.</param>
    [Theory]
    [InlineData(false, "all", true)]
    [InlineData(false, "drops", false)]
    [InlineData(false, "unread", false)]
    [InlineData(true, "all", true)]
    [InlineData(true, "drops", false)]
    [InlineData(true, "unread", false)]
    public async Task ItsRunnersStrategy_IsToldWhetherEachTestAPartWasDealt_ReportedAnOutcome(bool proved, string how, bool? reported)
    {
        using var kit = new Kit(Units(("A", 3), ("B", 2)));
        var part = proved ? "whole" : "s1of2";
        var whole = false;

        kit.Strategy.AloneBy = 1;
        kit.During = process => whole = process == "whole";
        kit.Exits = process => process == part ? 1 : 0;
        kit.Fails = test => (!proved || whole) && test == "A.1";
        kit.Reports = (process, tests) => how == "drops" && process == part ? [.. tests.Where(test => test != "A.2")] : tests;
        kit.Strategy.Did = run => how == "unread" && !proved && Path.GetFileName(run.Results) == part ? "its report says it ran otherwise" : null;
        kit.Written = report => how == "unread" && proved && report.Contains("A.1", StringComparison.Ordinal) && report.Contains("B.1", StringComparison.Ordinal)
            ? report[..report.IndexOf("</testsuite>", StringComparison.Ordinal)]
            : report;

        await kit.RunAsync(new ShardSplit(2, null, Proves: proved));

        Assert.Equal([(reported, part)], kit.Strategy.Ended.Select(ended => (ended.Reported, Path.GetFileName(ended.Command.Arguments[0]))));
    }

    /// <summary>
    /// A shard is judged by each of its processes: one that failed though its reports name no red test leaves which of the
    /// leg's tests are red not known whole, beside another process of it that named its red test - and that one, ending with
    /// the code its runner says its red tests alone end it with, failed beyond nothing.
    /// </summary>
    [Fact]
    public async Task AShardsProcessThatFailedNamingNoRedTest_BesideOneThatNamedIt_LeavesWhichAreRedNotKnownWhole()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1), ("C", 1)));

        kit.Strategy.Most = 2;
        kit.Strategy.Together = "one";
        kit.Strategy.AloneBy = 1;
        kit.Exits = process => process == "s1of1.2" ? 2 : 1;
        kit.Fails = test => test == "A.1";

        var result = await kit.RunAsync(new ShardSplit(2));

        Assert.Equal(["s1of1: A.1 B.1", "s1of1.2: C.1"], kit.Ran);
        Assert.Equal(["A.1"], result.Entry.Red!.Tests.Select(test => test.Name));
        Assert.Equal("s1of1.2 failed, yet no report of it names a red test, so which of its tests are red, if any, is not known", result.Entry.Red.Unknown);
        Assert.Null(result.Entry.Red.Beyond);
    }

    /// <summary>
    /// A test the leg's whole command reports red, its shards held to it, is kept with the unit that holds it and no shard:
    /// the command ran every unit.
    /// </summary>
    [Fact]
    public async Task ATestTheWholeCommandReportsRed_IsKeptWithItsUnit_AndNoShard()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1)));
        var whole = false;

        kit.During = process => whole = process == "whole";
        kit.Exits = process => process == "whole" ? 3 : 0;
        kit.Fails = test => whole && test == "B.1";

        var result = await kit.RunAsync(new ShardSplit(2, null, Proves: true));

        Assert.Equal((LegVerdict.Failed, "test.whole exited 3"), (result.Entry.Verdict, result.Entry.Detail));
        Assert.Equal([new LegRedTest("B.1", "B")], result.Entry.Red!.Tests);
        Assert.Null(result.Entry.Red.Unknown);
    }

    /// <summary>
    /// A failure a report names by no test - a source file that failed of itself, none of its tests red - is a red test by
    /// that file where its runner lists it so, as jest's is; where its runner lists it by no name, as Mocha's hook's, it is
    /// no red test, for nothing can run it again by its name, and it leaves which tests are red not known: run whole, in
    /// shards, or by the whole command its shards are held to alike.
    /// </summary>
    /// <param name="byNoName">Whether its runner lists the failed file by no name.</param>
    /// <param name="how">How the leg runs: whole, in two shards, or in two shards that pass, held to its whole command (proved), which alone fails.</param>
    /// <param name="red">The red tests its line keeps, each by its name and the shard that ran it, by a <c>|</c>.</param>
    [Theory]
    [InlineData(false, "whole", "suite.test.js@")]
    [InlineData(false, "shards", "suite.test.js@1|suite.test.js@2")]
    [InlineData(false, "proved", "suite.test.js@")]
    [InlineData(true, "whole", "")]
    [InlineData(true, "shards", "")]
    [InlineData(true, "proved", "")]
    public async Task AFailureAReportNamesByNoTest_IsARedTestOnlyWhereItsRunnerListsItByAName(bool byNoName, string how, string red)
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1))) { JestSource = "suite.test.js", JestFileFails = how != "proved", Results = how == "whole" ? ["{resultsDir}/report.json"] : null };

        kit.Strategy.Reports = "*.json";
        kit.Strategy.ListsLoadedByNoName = byNoName;

        if (how == "proved")
        {
            kit.During = process => kit.JestFileFails = process == "whole";
            kit.Exits = process => process == "whole" ? 1 : 0;
        }
        else
        {
            kit.Exits = _ => 1;
        }

        var result = await kit.RunAsync(how switch { "whole" => null, "shards" => new ShardSplit(2), _ => new ShardSplit(2, null, Proves: true) });

        Assert.Equal(LegVerdict.Failed, result.Entry.Verdict);
        Assert.Equal(
            red.Split('|', StringSplitOptions.RemoveEmptyEntries),
            result.Entry.Red!.Tests.Select(test => $"{test.Name}@{test.Shard?.ToString(System.Globalization.CultureInfo.InvariantCulture)}"));
        Assert.Equal(
            byNoName ? "its report names a failure by no test its runner can be given, 'suite.test.js' of 'suite.test.js', so which of its tests are red is not known" : null,
            result.Entry.Red.Unknown);
    }

    /// <summary>
    /// Run alone, a shard is the one every machine that runs one of them deals it as: by counts, whatever this machine once
    /// timed, and named of as many as were asked for. It is one process, whatever else the leg's tests are.
    /// </summary>
    [Fact]
    public async Task OneShardAlone_IsDealtByCountsAlone_AndRunsNothingElse()
    {
        using var kit = new Kit(Units(("A", 3), ("B", 2), ("C", 1)));

        // Timed, C would be a shard of its own; by counts, it is dealt to the lighter of two.
        new TestCosts(kit.Harness.FileSystem, kit.Harness.Output, TestCosts.PathFor(kit.Records)).Keep(Leg, new Dictionary<string, double> { ["A"] = 1, ["B"] = 1, ["C"] = 90 });
        kit.Times = _ => null;

        var alone = await kit.RunAsync(new ShardSplit(2, 2));
        var listing = ShardDealer.FingerprintOf(Units(("A", 3), ("B", 2), ("C", 1)));

        Assert.Equal(["s2of2: B.1 B.2 C.1"], kit.Ran);
        Assert.Equal(new LegShards(2, 2, 3, [new(2, 2, 2, 3, 4, "passed")], listing), alone.Entry.Shards);

        // What the other machines' lines must say too, for the jobs to have run every test between them.
        Assert.Equal($"shard 2 of 2, 2 unit(s) of its 3 (listing {listing})", alone.Entry.Shards!.Describe());

        kit.Ran.Clear();

        var every = await kit.RunAsync(new ShardSplit(2));

        Assert.Equal(["s1of2: C.1", "s2of2: A.1 A.2 A.3 B.1 B.2"], kit.Ran.Order(StringComparer.Ordinal));
        Assert.Equal(("2 shard(s) of 3 unit(s)", listing), (every.Entry.Shards!.Describe(), every.Entry.Shards.Listing));
    }

    /// <summary>
    /// Tests whose listing says that none of them would run - each disabled, or skipped - fail the leg before any is dealt,
    /// as the whole run would: no job of a matrix passes over them, each thinking that another's ran. One that may run is
    /// enough for each job to run its own, which then passes though its tests were all skipped.
    /// </summary>
    [Theory]
    [InlineData(null, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(null, true)]
    [InlineData(2, true)]
    public async Task TestsNoneOfWhichWouldRun_FailTheLeg_HoweverTheyAreSplit(int? only, bool oneMay)
    {
        using var kit = new Kit([.. Units(("A", 1), ("B", 2)).Select(unit => unit with { Tests = [.. unit.Tests.Select(test => test with { Off = !oneMay || test.Name != "B.2" })] })]);

        kit.Admit = kit.Admitted;
        kit.Skips = test => test != "B.2";
        kit.Says = process => process == "s1of2";

        if (oneMay)
        {
            Assert.Equal(LegVerdict.Passed, (await kit.RunAsync(new ShardSplit(2, only))).Entry.Verdict);
            return;
        }

        var refused = await Assert.ThrowsAsync<HarnessException>(() => kit.RunAsync(new ShardSplit(2, only)));

        Assert.Equal(
            (HarnessExit.CommandFailed,
                "a runner of the test's own lists 3 test(s) of the leg's build that its command chooses, and says it would run none of them: "
                + "each is skipped or disabled, or runs only where that is asked for. No test was run."),
            (refused.ExitCode, refused.Message));
        Assert.Empty(kit.Ran);
        Assert.Empty(kit.Asked);
    }

    /// <summary>
    /// A shard that would hold no unit, and tests that make none, run nothing and fail the leg saying so: green would say
    /// its tests passed.
    /// </summary>
    [Theory]
    [InlineData(2, 4, 3, "shard 3 of 4 holds none of the leg's 2 unit(s), which are dealt to 2 shard(s) at most. No test was run: give --shards 2 or fewer.")]
    [InlineData(0, 4, null, "a runner of the test's own listed no test of the leg's build that its command chooses, so no shard has any. No test was run.")]
    public async Task AnEmptyShard_OrNoUnitAtAll_RunsNothing_AndFailsTheLeg(int units, int shards, int? shard, string refusal)
    {
        using var kit = new Kit([.. Units(("A", 1), ("B", 1)).Take(units)]);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => kit.RunAsync(new ShardSplit(shards, shard)));

        Assert.Equal((HarnessExit.CommandFailed, refusal), (refused.ExitCode, refused.Message));
        Assert.Empty(kit.Ran);
    }

    /// <summary>
    /// What each unit took is kept beside the runs, from what its shard reported of its tests, and deals the next run: never
    /// of a unit that was not reported whole or is not timed, whose last time stands, and never in the place of another
    /// leg's. The record is no run's, so a run directory's removal leaves it.
    /// </summary>
    [Fact]
    public async Task EachUnitsTime_IsKept_AndDealsTheNextRun()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 2), ("C", 1), ("D", 1)));
        var path = TestCosts.PathFor(kit.Records);
        var costs = new TestCosts(kit.Harness.FileSystem, kit.Harness.Output, path);

        costs.Keep("other-leg", new Dictionary<string, double> { ["A"] = 5 });
        costs.Keep(Leg, new Dictionary<string, double> { ["C"] = 33 });
        kit.Times = test => test switch { "A.1" => "60", "B.1" => "2", "B.2" => "3", "D.1" => null, _ => "1" };
        kit.Reports = (_, tests) => tests.Except(["C.1"]);

        await kit.RunAsync(new ShardSplit(2));

        Assert.Equal(Path.Combine(Path.GetDirectoryName(kit.Records)!, "test-costs.json"), path);
        Assert.Equal(new Dictionary<string, double> { ["A"] = 60, ["B"] = 5, ["C"] = 33 }, costs.Of(Leg));
        Assert.Equal(new Dictionary<string, double> { ["A"] = 5 }, costs.Of("other-leg"));

        kit.Ran.Clear();
        kit.Reports = (_, tests) => tests;

        await kit.RunAsync(new ShardSplit(2));

        // D, never timed, weighs its test and itself at what the others took for each of theirs: 28 seconds.
        Assert.Equal(["s1of2: A.1 B.1 B.2", "s2of2: C.1 D.1"], kit.Ran.Order(StringComparer.Ordinal));
    }

    /// <summary>A record of times that cannot be read, or kept, is said and fails nothing: the shards are dealt by counts.</summary>
    [Fact]
    public async Task CostsThatCannotBeReadOrKept_AreSaid_AndFailNothing()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1)));
        var path = TestCosts.PathFor(kit.Records);

        Directory.CreateDirectory(path);

        var result = await kit.RunAsync(new ShardSplit(2));

        Assert.Equal(LegVerdict.Passed, result.Entry.Verdict);
        Assert.Contains($"how long its tests' units took, '{path}', could not be read: ", kit.Harness.StandardError.ToString(), StringComparison.Ordinal);
        Assert.Contains($"How long the units of a leg's tests took, '{path}',", kit.Harness.StandardError.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A shard is asked for no match of the success pattern where its report names tests and says none ran. One whose
    /// report names no test says nothing of any, and is asked for it, whatever another shard showed.
    /// </summary>
    [Theory]
    [InlineData(true, LegVerdict.Passed, null)]
    [InlineData(
        false,
        LegVerdict.Failed,
        "test.s2of2 exited 0 and its success pattern never matched its output; it did not report 1 of the 1 unit(s) it was dealt whole: B")]
    public async Task AShardThatReportsNoTest_IsStillAskedForTheMatch(bool reported, LegVerdict verdict, string? detail)
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1)));

        kit.Says = process => process == "s1of2";
        kit.Skips = test => test == "B.1";
        kit.Reports = (process, tests) => process == "s1of2" || reported ? tests : [];

        var result = await kit.RunAsync(new ShardSplit(2));

        Assert.Equal((verdict, detail), (result.Entry.Verdict, result.Entry.Shards!.Ran[1].Detail));
    }

    /// <summary>
    /// A unit its runner lists no tests of - a file - is reported by any one test its report says is that unit's, and is
    /// named where none is.
    /// </summary>
    [Fact]
    public async Task AUnitOfNoListedTests_IsReportedByAnyTestOfIt()
    {
        using var kit = new Kit([new("a.spec", []), new("b.spec", [])]);

        kit.Strategy.UnitOf = test => test.Split('>')[0];
        kit.Reports = (_, units) => units.Contains("a.spec") ? ["a.spec>first", "a.spec>second"] : ["elsewhere>other"];

        var result = await kit.RunAsync(new ShardSplit(2));

        Assert.Equal(
            "test.s2of2 exited 0: it did not report 1 of the 1 unit(s) it was dealt whole: b.spec; it reported 1 test(s) it was not dealt: elsewhere>other (never listed)",
            result.Entry.Detail);
        Assert.Equal(new LegShard(1, 2, 1, null, 4, "passed"), result.Entry.Shards!.Ran[0]);
    }

    /// <summary>
    /// A shard whose units one process could not be given runs as many, in turn, each with its own results directory and
    /// log: none of the units is left out, its time is all of theirs, and a process that failed makes it red.
    /// </summary>
    [Fact]
    public async Task AShardOfSeveralProcesses_RunsEveryUnit_OneProcessAfterAnother()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1), ("C", 1), ("D", 1), ("E", 1)));

        kit.Strategy.Most = 2;
        kit.Strategy.Together = "one";
        kit.Exits = process => process == "s1of1.2" ? 3 : 0;

        var result = await kit.RunAsync(new ShardSplit(2));

        Assert.Equal(["s1of1: A.1 B.1", "s1of1.2: C.1 D.1", "s1of1.3: E.1"], kit.Ran);
        Assert.Equal(1, kit.Peak);
        Assert.Equal((5, 12d, "failed"), (result.Entry.TestCount ?? -1, result.Entry.Shards!.Ran[0].Seconds, result.Entry.Shards.Ran[0].Verdict));
        Assert.Equal(("test.s1of1.2 exited 3", "test.s1of1.2"), (result.Entry.Detail, result.Entry.TailPhase));
        Assert.True(File.Exists(Path.Combine(kit.Records, Leg, "test.s1of1.3.log")));
    }

    /// <summary>
    /// Where each unit must run alone, however many shards were asked for run one after another, and the leg's line says why
    /// they were no faster; one that may run beside another leaves the reason out.
    /// </summary>
    /// <param name="last">Whether the last unit must run alone too.</param>
    /// <param name="said">What the line says of it.</param>
    [Theory]
    [InlineData(true, "2 shard(s) of 2 unit(s), one at a time: each of its units is marked to run with nothing beside it")]
    [InlineData(false, "2 shard(s) of 2 unit(s)")]
    public async Task ALegWhoseEveryUnitMustRunAlone_SaysWhyItsShardsRunOneAtATime(bool last, string said)
    {
        using var kit = new Kit([new("A", [new("A.1", "1")]) { Alone = true }, new("B", [new("B.1", "1")]) { Alone = last }]);

        var result = await kit.RunAsync(new ShardSplit(2));

        Assert.Equal((LegVerdict.Passed, said, 1), (result.Entry.Verdict, result.Entry.Shards!.Describe(), kit.Peak));
    }

    /// <summary>
    /// A unit that must run alone runs once every other unit of every shard has ended, with no other process of the leg's
    /// tests beside it and no slot held while it waits; where only one shard is run here, its own runner keeps it apart.
    /// </summary>
    [Fact]
    public async Task AUnitThatMustRunAlone_RunsOnceEveryOtherShardsUnitsEnded()
    {
        TestUnit serial = new("Serial", [new("Serial.1", "1")]) { Alone = true };
        TestUnit second = new("Zerial", [new("Zerial.1", "1")]) { Alone = true };
        using var kit = new Kit([.. Units(("A", 2), ("B", 2)), serial, second]);

        kit.Meet(2);
        kit.Admit = kit.Admitted;

        var result = await kit.RunAsync(new ShardSplit(2));

        Assert.Equal(LegVerdict.Passed, result.Entry.Verdict);
        Assert.Equal(["s1of2: A.1 A.2", "s2of2: B.1 B.2"], kit.Ran.Take(2).Order(StringComparer.Ordinal));
        Assert.Equal(["s1of2.2: Serial.1", "s2of2.2: Zerial.1"], kit.Ran.Skip(2));
        Assert.Equal([1, 1], kit.Beside.Skip(2));
        Assert.Equal([2, 2, 1, 1], kit.SlotsBeside.OrderByDescending(held => held));

        kit.Ran.Clear();

        await kit.RunAsync(new ShardSplit(2, 1));

        Assert.Equal(["s1of2: A.1 A.2 Serial.1"], kit.Ran);
    }

    /// <summary>
    /// Where no two of its runner's runs may run at once, the shards run one after another, each on every core its leg has,
    /// and the machine that dispatched the leg is asked to let one run, however many it would. The leg's line says why. A
    /// shard run alone here has none beside it, and says nothing of it.
    /// </summary>
    [Fact]
    public async Task ShardsThatMayNotRunAtOnce_RunOneAfterAnother_AndTheLegsLineSaysWhy()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1), ("C", 1)));
        var asked = new List<int>();

        kit.Strategy.OneAtATime = "its runs share a cache";
        kit.Grant = (shards, _) =>
        {
            asked.Add(shards);
            return Task.FromResult(ShardGrant.Of(3, () => { }));
        };

        var result = await kit.RunAsync(new ShardSplit(3));

        Assert.Equal((LegVerdict.Passed, 1), (result.Entry.Verdict, kit.Peak));
        Assert.Equal(["s1of3: A.1", "s2of3: B.1", "s3of3: C.1"], kit.Ran);
        Assert.Equal([1], asked);
        Assert.Equal([6], kit.Cores.Distinct());
        Assert.Equal("3 shard(s) of 3 unit(s), one at a time: its runs share a cache", result.Entry.Shards!.Describe());
        Assert.Null((await kit.RunAsync(new ShardSplit(3, 2))).Entry.Shards!.OneAtATime);
    }

    /// <summary>
    /// Shards asked to be held to it are followed by the leg's whole command, once each has ended and passed: one process,
    /// on every core the leg has, its machine asked for it as for a shard, with a log and a results directory of its own.
    /// Where both reported the same tests the leg passes and its line says so. What the command ran is not counted again,
    /// and the time it took is the tests' too.
    /// </summary>
    [Fact]
    public async Task ShardsThatRanWhatTheWholeCommandDoes_PassAndSaySo()
    {
        using var kit = new Kit(Units(("A", 2), ("B", 1), ("C", 1)));

        kit.Takes = process => TimeSpan.FromSeconds(process == "whole" ? 11 : 4);
        kit.Admit = (unit, token) =>
        {
            if (unit.Unit == "whole")
            {
                kit.Clock.Advance(TimeSpan.FromSeconds(30));
            }

            return kit.Admitted(unit, token);
        };

        var phases = new PhasesAsked();
        using var watching = PhaseWatch.Enter(phases);
        var result = await kit.RunAsync(new ShardSplit(3, null, Proves: true));

        Assert.Equal((LegVerdict.Passed, string.Empty, 4), (result.Entry.Verdict, result.Entry.Detail, result.Entry.TestCount));
        Assert.Equal(new LegWhole(4, 11, "passed"), result.Entry.Shards!.Whole);

        Assert.Equal([3, 3, 3], phases.Begun.Where(phase => phase.Tests?.Which == LegTestsRun.Shard).Select(phase => phase.Tests!.Dealt));

        // Each phase says which of the leg's tests it runs, for whoever counts them as they run: a listing none, the whole command every one again.
        Assert.Equal(
            ["test.list: none", "test.s1of3: Shard report.xml", "test.s2of3: Shard report.xml", "test.s3of3: Shard report.xml", "test.whole: Again report.xml"],
            phases.Said.Select(said => said.Split(';')).Select(parts => $"{parts[0].Split(':')[0]}:{parts[1]}{(parts[1] == " none" ? string.Empty : parts[2])}").Order(StringComparer.Ordinal));
        Assert.Equal("3 shard(s) of 3 unit(s), shown to run the 4 test(s) the whole command does", result.Entry.Shards.Describe());
        Assert.Equal(("whole: A.1 A.2 B.1 C.1", 4, 1, 6), (kit.Ran[^1], kit.Ran.Count, kit.Beside[^1], kit.Cores[^1]));
        Assert.Equal(("whole", DispatchClassName.Process, true), (kit.Asked[^1].Unit, kit.Asked[^1].Class, kit.Asked[^1].Waits));
        Assert.Equal((1, 0, "the record of its slot"), (kit.SlotsBeside[^1], kit.Slots, kit.Under[^1]));
        Assert.Equal(TimeSpan.FromSeconds(15), result.Entry.CommandTime);
        Assert.True(File.Exists(Path.Combine(kit.Records, Leg, "test.whole.log")));
        Assert.True(File.Exists(Path.Combine(kit.Records, Leg, "results", "test", "whole", "report.xml")));
    }

    /// <summary>
    /// The leg is red where its whole command reported a test its shards did not, or not as often, or not as one that ran,
    /// and where they reported one it did not so, each test named both ways; where what it reported cannot be read; and
    /// where the command did not pass itself. Its log stands for the leg.
    /// </summary>
    [Theory]
    [InlineData("more", "test.whole ran the leg's whole command and exited 0: the shards did not run 1 test(s) as it did: D.1", "D.1", null)]
    [InlineData("fewer", "test.whole ran the leg's whole command and exited 0: the shards ran 1 test(s) as it did not: B.1", null, "B.1")]
    [InlineData("twice", "test.whole ran the leg's whole command and exited 0: the shards did not run 1 test(s) as it did: B.1 (twice, not once)", "B.1 (twice, not once)", null)]
    [InlineData(
        "skipped",
        "test.whole ran the leg's whole command and exited 0: the shards did not run 1 test(s) as it did: B.1 (reported, not run); the shards ran 1 test(s) as it did not: B.1",
        "B.1 (reported, not run)",
        "B.1")]
    [InlineData(
        "unreported",
        "test.whole ran the leg's whole command and exited 0: it wrote no report of the tests it ran; the shards ran 2 test(s) as it did not: A.1, B.1",
        null,
        "A.1|B.1")]
    [InlineData("failed", "test.whole exited 3", null, null)]
    [InlineData("failed and more", "test.whole exited 3; the shards did not run 1 test(s) as it did: D.1", "D.1", null)]
    public async Task ShardsThatDidNotRunWhatTheWholeCommandDoes_AreRed_EachTestNamed(string how, string detail, string? missed, string? added)
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1)));
        var whole = false;

        kit.During = process => whole = process == "whole";
        kit.Exits = process => process == "whole" && how.StartsWith("failed", StringComparison.Ordinal) ? 3 : 0;
        kit.Skips = test => whole && how == "skipped" && test == "B.1";
        kit.Written = report => whole && how == "unreported" ? null : report;
        kit.Reports = (process, tests) => (process, how) switch
        {
            ("whole", "more" or "failed and more") => [.. tests, "D.1"],
            ("whole", "fewer") => ["A.1"],
            ("whole", "twice") => [.. tests, "B.1"],
            _ => tests,
        };

        var result = await kit.RunAsync(new ShardSplit(2, null, Proves: true));
        var fact = result.Entry.Shards!.Whole!;

        Assert.Equal((LegVerdict.Failed, detail, "test.whole"), (result.Entry.Verdict, result.Entry.Detail, result.Entry.TailPhase));
        Assert.Equal(("failed", detail, "test.whole", false), (fact.Verdict, fact.Detail, fact.Phase, fact.Holds));
        Assert.Equal(missed?.Split('|'), fact.Missed);
        Assert.Equal(added?.Split('|'), fact.Added);
        Assert.Equal(["passed", "passed"], result.Entry.Shards.Ran.Select(shard => shard.Verdict));
        Assert.Equal("2 shard(s) of 2 unit(s)", result.Entry.Shards.Describe());
    }

    /// <summary>
    /// Shards are held to as many as were asked for: a list whose units make fewer, of more tests, is one that names them
    /// too coarsely. Where there are no more tests than shards, there is nothing to make smaller.
    /// </summary>
    [Theory]
    [InlineData(2, "test.whole ran the leg's whole command and exited 0: its 3 test(s) are in 2 unit(s), which make no more than 2 shard(s) of the 3 asked for, so its list must name smaller units")]
    [InlineData(1, "")]
    public async Task ShardsFewerThanWereAskedFor_OfMoreTests_AreRed(int ofA, string detail)
    {
        using var kit = new Kit(Units(("A", ofA), ("B", 1)));

        var result = await kit.RunAsync(new ShardSplit(3, null, Proves: true));

        Assert.Equal((detail.Length == 0 ? LegVerdict.Passed : LegVerdict.Failed, detail), (result.Entry.Verdict, result.Entry.Detail));
    }

    /// <summary>
    /// A runner that says of each source file it loaded that it was - jest's family, Dart - says so in every shard that runs
    /// a test of the file. That word is no test: where it names no unit of the listing, as where a list names tests, no shard
    /// is held to it as a test it was not dealt, and the shards are held to the whole command by the tests alone, so a file
    /// three shards each ran a test of is no test they ran three times to its once.
    /// </summary>
    [Fact]
    public async Task ASourceFileEachShardSaysItLoaded_IsNoTestTheyRanMoreOftenThanTheWholeCommand()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1), ("C", 1))) { JestSource = "suite.test.js" };

        kit.Strategy.Reports = "*.json";

        var result = await kit.RunAsync(new ShardSplit(3, null, Proves: true));

        Assert.Equal((LegVerdict.Passed, string.Empty, 3), (result.Entry.Verdict, result.Entry.Detail, result.Entry.TestCount));
        Assert.Equal(new LegWhole(3, 4, "passed"), result.Entry.Shards!.Whole);
        Assert.Equal("3 shard(s) of 3 unit(s), shown to run the 3 test(s) the whole command does", result.Entry.Shards.Describe());
        Assert.True(File.Exists(Path.Combine(kit.Records, Leg, "results", "test", "whole", "report.json")));
    }

    /// <summary>
    /// What its runner merges a process's reports into repeats every test among them. Where the strategy names that
    /// folder, no test is told twice, in a shard or in the whole command the shards are held to; where it names none, the
    /// reader cannot tell a merge from the reports it repeats, and is told twice alike.
    /// </summary>
    /// <param name="named">Whether the strategy names the folder its runner merges into.</param>
    /// <param name="told">How many tests the whole command's reports then tell, over three it ran.</param>
    [Theory]
    [InlineData(true, 3)]
    [InlineData(false, 6)]
    public async Task AMergeItsRunnerMakesOfItsReports_IsNoTestTwice(bool named, int told)
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1), ("C", 1))) { Merges = true };

        kit.Strategy.MergedReports = named ? "merged" : null;

        var result = await kit.RunAsync(new ShardSplit(3, null, Proves: true));

        Assert.Equal((LegVerdict.Passed, new LegWhole(told, 4, "passed")), (result.Entry.Verdict, result.Entry.Shards!.Whole));
        Assert.True(File.Exists(Path.Combine(kit.Records, Leg, "results", "test", "whole", "merged", "merged-report.xml")));
    }

    /// <summary>What a red shard ran shows nothing of what they all do: the whole command is not run after one.</summary>
    [Fact]
    public async Task AfterARedShard_TheWholeCommandIsNotRun()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1)));

        kit.Exits = process => process == "s2of2" ? 1 : 0;

        var result = await kit.RunAsync(new ShardSplit(2, null, Proves: true));

        Assert.Equal(["s1of2: A.1", "s2of2: B.1"], kit.Ran.Order(StringComparer.Ordinal));
        Assert.Equal((LegVerdict.Failed, "test.s2of2 exited 1"), (result.Entry.Verdict, result.Entry.Detail));
        Assert.Null(result.Entry.Shards!.Whole);
    }

    /// <summary>A whole command its machine did not take shows nothing either, and its leg says so: it never passes for want of it.</summary>
    [Fact]
    public async Task AWholeCommandTheMachineDidNotTake_LeavesTheLegNotAdmitted()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1)));

        kit.Admit = (unit, token) => unit.Unit == "whole" ? Kit.Refused("no slot came free") : kit.Admitted(unit, token);

        var result = await kit.RunAsync(new ShardSplit(2, null, Proves: true));

        Assert.Equal((LegVerdict.NotAdmitted, "whole: no slot came free"), (result.Entry.Verdict, result.Entry.Detail));
        Assert.Equal(new LegWhole(0, 0, "not-admitted", "whole: no slot came free"), result.Entry.Shards!.Whole);
        Assert.Equal(2, kit.Ran.Count);
    }

    /// <summary>What its runner runs of its own accord, once in each process that needs it, is held to nothing: neither its shards nor its whole command were given it.</summary>
    [Fact]
    public async Task WhatTheRunnerRunsOfItsOwnAccord_IsHeldToNothing()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1)));

        kit.Strategy.Needed = new HashSet<string>(["Setup.1"]);
        kit.Reports = (process, tests) => process == "whole" ? ["Setup.1", .. tests] : process == "s1of2" ? tests : ["Setup.1", "Setup.1", .. tests];

        var result = await kit.RunAsync(new ShardSplit(2, null, Proves: true));

        Assert.Equal((LegVerdict.Passed, new LegWhole(2, 4, "passed")), (result.Entry.Verdict, result.Entry.Shards!.Whole));
    }

    /// <summary>Shards not asked to be held to anything run nothing more, whatever splits them.</summary>
    [Fact]
    public async Task ShardsNotHeldToTheWholeCommand_RunNothingMore()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1)));

        var result = await kit.RunAsync(new ShardSplit(2));

        Assert.Equal(2, kit.Ran.Count);
        Assert.Null(result.Entry.Shards!.Whole);
    }

    /// <summary>
    /// Each shard asks its machine for a process unit of its own, named for it, before its first process starts, and gives
    /// it back as its last ends - never held over the listing, the reading of what it reported, or another shard.
    /// </summary>
    [Fact]
    public async Task EachShardHoldsAProcessSlot_OnlyWhileItsProcessesWork()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1), ("C", 1)));

        kit.Admit = kit.Admitted;
        kit.Meet(3);

        await kit.RunAsync(new ShardSplit(3));

        Assert.Equal(
            [("s1of3", DispatchClassName.Process, true), ("s2of3", DispatchClassName.Process, true), ("s3of3", DispatchClassName.Process, true)],
            kit.Asked.OrderBy(unit => unit.Unit, StringComparer.Ordinal).Select(unit => (unit.Unit, unit.Class, unit.Waits)));
        Assert.Equal((0, 0), (kit.SlotsAtListing, kit.Slots));
        Assert.Equal([3, 3, 3], kit.SlotsBeside);
    }

    /// <summary>
    /// Each process of a shard is told the record its shard's slot is in, so a command of this tool one of its tests starts
    /// knows it runs under one. The listing, which runs under none, is told nothing, and neither is a shard that holds none.
    /// </summary>
    [Theory]
    [InlineData(true, "the record of its slot")]
    [InlineData(false, "none")]
    public async Task EachProcessOfAShard_IsToldTheSlotItRunsUnder(bool admits, string told)
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1)));

        if (admits)
        {
            kit.Admit = kit.Admitted;
        }

        await kit.RunAsync(new ShardSplit(2));

        Assert.Equal([told, told], kit.Under);
        Assert.False(kit.ListedIn!.Environment.ContainsKey(LegAdmission.ProcessSlotVariable));
    }

    /// <summary>
    /// A shard its machine did not take never starts, and its line says why: it is not-admitted with every unit it was
    /// dealt, while the others run, and the leg is red by it.
    /// </summary>
    [Fact]
    public async Task AShardTheMachineDidNotTake_NeverStarts_AndTheOthersRun()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1)));

        kit.Admit = (unit, token) => unit.Unit == "s2of2" ? Kit.Refused("no slot came free") : kit.Admitted(unit, token);

        var result = await kit.RunAsync(new ShardSplit(2));

        Assert.Equal(["s1of2: A.1"], kit.Ran);
        Assert.Equal((LegVerdict.NotAdmitted, "s2of2: no slot came free"), (result.Entry.Verdict, result.Entry.Detail));
        Assert.Equal(["passed", "not-admitted"], result.Entry.Shards!.Ran.Select(shard => shard.Verdict));
        Assert.Equal(["B"], result.Entry.Shards.Ran[1].Unreported);

        kit.Admit = (_, _) => Kit.Refused("none did");

        var none = await kit.RunAsync(new ShardSplit(2));

        Assert.Equal((LegVerdict.NotAdmitted, "s1of2: none did"), (none.Entry.Verdict, none.Entry.Detail));
        Assert.Null(none.Phase);
        Assert.Empty(none.Entry.Phases);
    }

    /// <summary>
    /// A red shard is never hidden by others the machine did not take, which say nothing of the code: the leg is red, with
    /// that shard's digest and its log, and its line says the others too. What its guards saw still comes before both.
    /// </summary>
    [Theory]
    [InlineData(false, LegVerdict.Failed)]
    [InlineData(true, LegVerdict.InputsMoved)]
    public async Task ARedShard_IsNeverHiddenByOneTheMachineDidNotTake(bool moved, LegVerdict verdict)
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1), ("C", 1)));

        kit.Program = "ctest";
        kit.Exits = _ => 1;
        kit.Lines = shard => [$"1/1 Test #7: in_{shard} ...***Failed  0.03 sec"];
        kit.Admit = (unit, token) => unit.Unit == "s1of3" ? kit.Admitted(unit, token) : Kit.Refused("no slot came free");
        kit.During = process =>
        {
            if (moved && process == "s1of3")
            {
                File.WriteAllText(Path.Combine(kit.Tree, Fixture), "changed as it ran");
            }
        };

        var result = await kit.RunAsync(new ShardSplit(3));

        Assert.Equal(verdict, result.Entry.Verdict);
        Assert.Equal(["failed", "not-admitted", "not-admitted"], result.Entry.Shards!.Ran.Select(shard => shard.Verdict));

        if (!moved)
        {
            Assert.Equal("test.s1of3 exited 1; s2of3: no slot came free - and 1 shard(s) more not admitted", result.Entry.Detail);
            Assert.Equal(["in_s1of3"], result.Entry.Digest!.Failures.Select(failure => failure.Id));
            Assert.Equal("test.s1of3", result.Entry.TailPhase);
        }
    }

    /// <summary>
    /// A shard some of whose tests ran, and whose machine then did not take it for those that must run alone, is
    /// not-admitted, naming them, where what ran passed, and red, saying both, where it did not.
    /// </summary>
    [Theory]
    [InlineData(0, LegVerdict.NotAdmitted, "s1of2: no slot came free")]
    [InlineData(1, LegVerdict.Failed, "test.s1of2 exited 1; s1of2: no slot came free")]
    public async Task AShardTakenForPartOfItsTestsAlone_IsWhatThatPartCameTo_AndNotAdmitted(int exit, LegVerdict verdict, string detail)
    {
        TestUnit serial = new("Serial", [new("Serial.1", "1")]) { Alone = true };
        using var kit = new Kit([.. Units(("A", 1), ("B", 1)), serial]);

        kit.Exits = process => process == "s1of2" ? exit : 0;
        kit.Admit = (unit, token) => kit.Beside.Count == 2 ? Kit.Refused("no slot came free") : kit.Admitted(unit, token);

        var result = await kit.RunAsync(new ShardSplit(2));

        Assert.Equal((verdict, detail), (result.Entry.Verdict, result.Entry.Detail));
        Assert.Equal([Verdicts.Display(verdict), "passed"], result.Entry.Shards!.Ran.Select(shard => shard.Verdict));
        Assert.Equal(["Serial"], result.Entry.Shards.Ran[0].Unreported!);
    }

    /// <summary>
    /// While its machine's memory is high, a leg's shards run one at a time, each holding the one process slot the leg
    /// holds: none waits for the memory holding one, and the leg gets on all the same.
    /// </summary>
    [Fact]
    public async Task WhileTheMemoryIsHigh_NoShardRunsBesideAnother()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1), ("C", 1)));
        var said = new List<string>();
        var bothWait = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        kit.Admit = async (unit, token) =>
        {
            // Past the memory, and not yet let start, until the others wait for it: so neither is ever the leg's first.
            if (unit.Unit == "s1of3")
            {
                await bothWait.Task.WaitAsync(token);
            }

            return await kit.Admitted(unit, token);
        };
        kit.Memory = new UnitMemory(
            new ScriptedGauge(99),
            kit.Clock,
            (_, stopped) => Task.Delay(Timeout.Infinite, stopped),
            AdmissionKit.Rule(maxMemoryPercent: 76),
            unit => (line => Says(unit, line), null));

        void Says(string unit, string line)
        {
            said.Add($"{unit}: {line}");

            if (said.Count == 2)
            {
                bothWait.TrySetResult();
            }
        }

        // The waits end as the shard that runs does alone, so one that never did fails here rather than hang the suite.
        var result = await kit.RunAsync(new ShardSplit(3)).WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken);

        Assert.Equal((LegVerdict.Passed, 3, 1), (result.Entry.Verdict, kit.Ran.Count, kit.Peak));
        Assert.Equal([1, 1, 1], kit.SlotsBeside);
        Assert.Equal(
            ["s2of3", "s3of3"],
            said.Select(line => line.Split(": waits for the memory 99.0% in use (99 of 100 by the test) to fall below 76%")[0]));
    }

    /// <summary>
    /// No more shards run beside each other than the run allows, whatever the machine would take, and the leg's cores are
    /// shared out between those that may: four processes each on every core would be four times what the leg was given.
    /// </summary>
    [Theory]
    [InlineData(null, 4, 1)]
    [InlineData(2, 2, 3)]
    [InlineData(1, 1, 6)]
    public async Task NoMoreShardsRunAtOnceThanTheRunAllows_AndTheyShareItsCores(int? allowed, int peak, int cores)
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1), ("C", 1), ("D", 1)));
        bool? another = null;

        kit.Turns = allowed is { } most ? new ShardTurns(most) : null;
        kit.Meet(peak);

        // As the last of them arrives, the others still running: no turn is left for a shard that waits, however slow it was.
        kit.AsTheyMeet = () => another = kit.Turns is { } turns ? ShardTurnsTests.AnyLeft(turns) : null;

        await kit.RunAsync(new ShardSplit(4));

        Assert.Equal((peak, allowed is null ? null : false), (kit.Peak, another));
        Assert.Equal([cores], kit.Cores.Distinct());
        Assert.True(kit.Turns is null || ShardTurnsTests.AnyLeft(kit.Turns));
    }

    /// <summary>
    /// Where the machine that dispatched the leg says how many of its shards may run, it is asked once, before any starts,
    /// for as many as the run would let, which share the leg's cores. No more run beside each other than it lets, and it is
    /// told that none does any more once the last process has ended, what must run alone among them.
    /// </summary>
    [Fact]
    public async Task WhereWhoDispatchedTheLegLetsItsShardsRun_NoMoreDo_AndItIsToldOnceTheLastHasEnded()
    {
        using var kit = new Kit([.. Units(("A", 1), ("B", 1), ("C", 1), ("D", 1), ("E", 1)).Select(unit => unit with { Alone = unit.Name == "E" })]);
        var asked = new List<(int Shards, int Ran)>();
        var ended = new List<int>();

        kit.Turns = new ShardTurns(3);
        kit.Meet(2);
        kit.Grant = (shards, _) =>
        {
            asked.Add((shards, kit.Ran.Count));
            return Task.FromResult(ShardGrant.Of(2, () => ended.Add(kit.Beside.Count)));
        };

        var result = await kit.RunAsync(new ShardSplit(4));

        Assert.Equal((LegVerdict.Passed, 5, 2), (result.Entry.Verdict, kit.Ran.Count, kit.Peak));
        Assert.Equal([(3, 0)], asked);
        Assert.Equal([5], ended);
        Assert.Equal([2], kit.Cores.Distinct());
    }

    /// <summary>Where that machine lets none of them run, none starts or is asked for a slot, and each says why.</summary>
    [Fact]
    public async Task WhereWhoDispatchedTheLegLetsNoShardRun_NoneStarts_AndEachSaysWhy()
    {
        using var kit = new Kit([.. Units(("A", 1), ("B", 1)).Select(unit => unit with { Alone = unit.Name == "B" })]);

        kit.Admit = kit.Admitted;
        kit.Grant = (_, _) => Task.FromResult(ShardGrant.Refused("none of its slots is free"));

        var result = await kit.RunAsync(new ShardSplit(2));

        Assert.Equal((LegVerdict.NotAdmitted, 0, 0), (result.Entry.Verdict, kit.Ran.Count, kit.Asked.Count));
        Assert.Equal(
            [("not-admitted", "s1of2: none of its slots is free"), ("not-admitted", "s2of2: none of its slots is free")],
            result.Entry.Shards!.Ran.Select(shard => (shard.Verdict, shard.Detail!)));
    }

    /// <summary>
    /// That machine is told that none of them runs any more however they end - one could not start, or the run was stopped -
    /// and never before the last process has ended.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HoweverTheShardsEnd_WhoDispatchedTheLegIsToldOnceTheyHave(bool stopped)
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1)));
        using var stopping = new CancellationTokenSource();
        var ended = new List<int>();

        kit.Meet(2);
        kit.Throws = shard => !stopped && shard == "s2of2" ? new ProgramStartException("suite", "it would not start") : null;
        kit.WaitsForItsEnd = _ => true;
        kit.Together = stopped ? stopping.Cancel : () => { };
        kit.Grant = (shards, _) => Task.FromResult(ShardGrant.Of(shards, () => ended.Add(kit.Beside.Count)));

        // They wait for their own end alone, so a stop that never reached them fails here rather than hang the suite.
        var failed = await Assert.ThrowsAnyAsync<Exception>(
            () => kit.RunAsync(new ShardSplit(2), stopping.Token).WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken));

        Assert.Equal(stopped, failed is OperationCanceledException);
        Assert.Equal([2], ended);
    }

    /// <summary>
    /// What an earlier run of the phase left is gone before its tests are listed - a report one of its shards wrote, and the
    /// shards of another split - so nothing of it stands in for what this run's did not report.
    /// </summary>
    [Fact]
    public async Task WhatAnEarlierRunOfThePhaseLeft_IsNeverRead()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1)));
        var results = Path.Combine(kit.Records, Leg, "results", "test");

        foreach (var left in (string[])["s1of2", "s2of2", "s3of3"])
        {
            Directory.CreateDirectory(Path.Combine(results, left));
            await File.WriteAllTextAsync(
                Path.Combine(results, left, "old.xml"),
                "<testsuite><testcase name=\"A.1\"/><testcase name=\"B.1\"/></testsuite>",
                TestContext.Current.CancellationToken);
        }

        kit.Reports = (_, _) => [];

        var result = await kit.RunAsync(new ShardSplit(2));

        Assert.Equal(["A", "B"], result.Entry.Shards!.Ran.SelectMany(shard => shard.Unreported!));
        Assert.Equal(["list", "s1of2", "s2of2"], Directory.GetDirectories(results).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The tree is held to one reading from before the tests are listed until the last shard ends: a file they read that
    /// moves as they are listed, or as the last shard runs, moved under the leg.
    /// </summary>
    [Theory]
    [InlineData("list")]
    [InlineData("s3of3")]
    public async Task AFileThatMovesWhileAnyShardOrTheListingRuns_MovesUnderTheLeg(string during)
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1), ("C", 1)));

        kit.Turns = new ShardTurns(1);
        kit.During = name =>
        {
            if (name == during)
            {
                File.WriteAllText(Path.Combine(kit.Tree, Fixture), $"changed during {name}");
            }
        };

        var result = await kit.RunAsync(new ShardSplit(3));

        Assert.Equal(LegVerdict.InputsMoved, result.Entry.Verdict);
        Assert.Equal(3, kit.Ran.Count);
        Assert.Equal(["passed", "passed", "passed"], result.Entry.Shards!.Ran.Select(shard => shard.Verdict));
    }

    /// <summary>
    /// What every shard is given is made ready before any of them starts, what must run alone among it: a runner that
    /// cannot be given one shard's units runs no test of any, and no slot is asked for.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARunnerThatCannotBeGivenOneShardsUnits_RunsNoTestOfAny(bool alone)
    {
        using var kit = new Kit([.. Units(("A", 1), ("B", 1), ("C", 1)).Select(unit => unit with { Alone = alone && unit.Name == "C" })]);

        kit.Admit = kit.Admitted;
        kit.Grant = (_, _) => throw new InvalidOperationException("Nothing was to be asked for.");
        kit.Strategy.CannotGive = "C";

        var refused = await Assert.ThrowsAsync<HarnessException>(() => kit.RunAsync(new ShardSplit(3)));

        Assert.Equal((HarnessExit.CommandFailed, "C cannot be given"), (refused.ExitCode, refused.Message));
        Assert.Empty(kit.Ran);
        Assert.Empty(kit.Asked);
    }

    /// <summary>
    /// A shard the system had no room to start is its own unmeasured end, as one its machine did not take is: the others run
    /// to their ends, and a red among them is the leg's, whichever comes first, why the other did not run said beside it.
    /// Where none is red the leg is unmeasured, never passed. Red where the start's failure ends the leg, its red lost.
    /// </summary>
    [Theory]
    [InlineData("s2of2", 1, LegVerdict.Failed, "test.s1of2 exited 1; s2of2: 'suite' could not be started: no process is left.")]
    [InlineData("s1of2", 1, LegVerdict.Failed, "test.s2of2 exited 1; s1of2: 'suite' could not be started: no process is left.")]
    [InlineData("s2of2", 0, LegVerdict.Unmeasured, "s2of2: 'suite' could not be started: no process is left.")]
    public async Task AShardTheSystemHadNoRoomToStart_IsItsOwnUnmeasuredEnd_NeverHidingAnothersRed(string unstarted, int exit, LegVerdict verdict, string detail)
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1)));

        kit.Admit = kit.Admitted;
        kit.Exits = _ => exit;
        kit.Throws = shard => shard == unstarted ? NoRoom.For("suite") : null;

        var result = await kit.RunAsync(new ShardSplit(2));

        Assert.Equal((verdict, detail), (result.Entry.Verdict, result.Entry.Detail));
        Assert.Equal(
            new[] { "s1of2", "s2of2" }.Select(shard => shard == unstarted ? "unmeasured" : exit == 0 ? "passed" : "failed"),
            result.Entry.Shards!.Ran.Select(shard => shard.Verdict));
        Assert.Equal(0, kit.Slots);
    }

    /// <summary>
    /// A shard that cannot go on - its program would not start - ends the others and is what the leg fails with, every slot
    /// given back: a failure of the tool is never the cancellation it caused elsewhere.
    /// </summary>
    [Fact]
    public async Task AShardThatCannotStart_StopsTheOthers_AndEverySlotIsGivenBack()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1), ("C", 1)));

        kit.Admit = kit.Admitted;
        kit.Meet(3);
        kit.Throws = shard => shard == "s3of3" ? new ProgramStartException("suite", "it would not start") : null;
        kit.WaitsForItsEnd = shard => shard != "s3of3";

        // The others wait for their own end alone, so a stop that never reached them fails here rather than hang the suite.
        var failed = await Assert.ThrowsAsync<ProgramStartException>(
            () => kit.RunAsync(new ShardSplit(3)).WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken));

        Assert.Contains("it would not start", failed.Message, StringComparison.Ordinal);
        Assert.Equal((0, 3), (kit.Slots, kit.SlotsBeside.Max()));
    }

    /// <summary>A run stopped as its shards work ends each of them, and gives every slot back.</summary>
    [Fact]
    public async Task ARunStoppedAsItsShardsWork_GivesEverySlotBack()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1)));
        using var stopping = new CancellationTokenSource();

        kit.Admit = kit.Admitted;
        kit.Meet(2);
        kit.WaitsForItsEnd = _ => true;
        kit.Together = stopping.Cancel;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => kit.RunAsync(new ShardSplit(2), stopping.Token));

        Assert.Equal((0, 2), (kit.Slots, kit.SlotsBeside.Max()));
    }

    /// <summary>
    /// Tests no strategy serves, and tests whose strategy says they cannot be split as their command runs them, are refused
    /// before the leg is built, saying why and what shards are for, with nothing asked of the runner.
    /// </summary>
    [Fact]
    public void TestsNoStrategySplits_AreRefusedBeforeTheBuild()
    {
        using var kit = new Kit(Units(("A", 1)));
        using var elsewhere = new Kit(Units(("A", 1))) { Program = "rspec" };

        kit.Strategy.Cannot = "its args choose them again";

        var cannot = Assert.Throws<HarnessException>(() => kit.Check(new ShardSplit(2)));
        var unserved = Assert.Throws<HarnessException>(() => elsewhere.Check(new ShardSplit(2)));
        var shipped = Assert.Throws<HarnessException>(() => elsewhere.Check(new ShardSplit(2), strategies: null));

        Assert.Equal(
            (HarnessExit.UsageError,
                $"Leg '{Leg}' cannot run its tests in shards, so nothing was run: its args choose them again. Change its test settings, or run its tests without --shards."),
            (cannot.ExitCode, cannot.Message));
        Assert.Equal(
            (HarnessExit.UsageError,
                $"Leg '{Leg}' runs its tests with 'rspec', whose tests no shard strategy of this build can split, so nothing was run. "
                + "Shards are for a runner of the test's own. "
                + "To build a way, declare the workflow 'shard-tests' in config.json's workflows and have 'dssharness init' write its files, unless both are done, "
                + $"then run 'dssharness run-orchestrator shard-tests --input leg={Leg} --input shards=2'. Or run its tests without --shards."),
            (unserved.ExitCode, unserved.Message));
        Assert.Contains(
            "Shards are for Boost.Test, Catch2, Cypress, GoogleTest, PHPUnit, Pest, Playwright, ctest, dart test, doctest, "
            + "dotnet test on Microsoft.Testing.Platform, dotnet test on VSTest, flutter test, jasmine, jest, mocha, node --test, pytest, "
            + "the invocation's shard form, unittest, vitest, xUnit v3's own executable. To build a way, ",
            shipped.Message,
            StringComparison.Ordinal);

        elsewhere.Check(split: null);
        Assert.Empty(kit.Ran.Concat(elsewhere.Ran));
        Assert.Equal((0, 0), (kit.Started, elsewhere.Started));
    }

    /// <summary>
    /// What a strategy asks its runner is run as the tests are - their environment, their directory - with each stream kept
    /// whole and apart, and logged beside the shards; one a bound stops fails the leg with no test run.
    /// </summary>
    [Fact]
    public async Task TheListing_IsAskedAsTheTestsStart_ItsStreamsApart_AndABoundThatStopsItFailsTheLeg()
    {
        using var kit = new Kit(Units(("A", 1)));

        kit.Listed = ["on output", new string('x', 70_000)];
        kit.ListedErrors = ["on error"];

        await kit.RunAsync(new ShardSplit(2));

        var answer = Assert.IsType<ShardAnswer>(kit.Strategy.Answer);

        Assert.Equal((0, $"on output\n{new string('x', 70_000)}\n", "on error\n"), (answer.ExitCode, answer.Output, answer.Error));
        Assert.Equal(("the leg", kit.Tree, true), (kit.ListedIn!.Environment["FROM"], kit.ListedIn.WorkingDirectory, kit.ListedIn.Utf8Console));

        kit.Ran.Clear();
        kit.Stalls = name => name == "list";

        var stopped = await Assert.ThrowsAsync<HarnessException>(() => kit.RunAsync(new ShardSplit(2)));

        Assert.Equal(
            (HarnessExit.CommandFailed, "test.list hung: no output for 1s, as it listed the leg's tests. No test was run."),
            (stopped.ExitCode, stopped.Message));
        Assert.Empty(kit.Ran);
    }

    /// <summary>
    /// A strategy reads a variable as its runner's processes find it: as the invocation sets it, else as its host does,
    /// else as this process has it, by the names its system tells apart - each by its name, and all of them together.
    /// </summary>
    [Fact]
    public async Task AStrategy_ReadsAVariableAsItsRunnerFindsIt()
    {
        using var kit = new Kit(Units(("A", 1)));

        await kit.RunAsync(new ShardSplit(2));

        var asked = kit.Strategy.Asked!;
        var all = asked.Variables().ToList();

        Assert.Equal(
            ["the leg", "the host", Environment.GetEnvironmentVariable("PATH"), null],
            ((string[])["FROM", "OF_THE_HOST", "PATH", $"NOT_SET_{Guid.NewGuid():N}"]).Select(asked.Variable));
        Assert.Equal(
            ["the leg", "the host", Environment.GetEnvironmentVariable("PATH")],
            ((string[])["FROM", "OF_THE_HOST", "PATH"]).Select(name => all.Single(variable => string.Equals(variable.Key, name, EnvironmentVariables.NamesOn(new HostPlatform().Current))).Value));
        Assert.False(string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PATH")));
    }

    /// <summary>What may be asked: from 1 to 64 shards, one of them alone only as one of them, and no set-ups of their own yet.</summary>
    [Theory]
    [InlineData(0, null, false, "--shards must be an integer from 1 to 64, found 0.")]
    [InlineData(65, null, false, "--shards must be an integer from 1 to 64, found 65.")]
    [InlineData(null, 1, false, "--shard says which of --shards is run, so give --shards with it.")]
    [InlineData(4, 0, false, "--shard must be one of the 4 shard(s) --shards gives, from 1 to 4, found 0: no unit is ever in another.")]
    [InlineData(4, 5, false, "--shard must be one of the 4 shard(s) --shards gives, from 1 to 4, found 5: no unit is ever in another.")]
    [InlineData(null, null, true, "--isolated-shards says how --shards share their leg's set-ups, so it is given only with --shards.")]
    [InlineData(4, null, true, "--isolated-shards is not supported yet: every shard of a leg runs over the one instance of each of its set-ups, so leave it out.")]
    public void WhatIsNoSplit_IsRefused_SayingWhy(int? shards, int? shard, bool isolated, string refusal)
    {
        var refused = Assert.Throws<HarnessException>(() => ShardSplit.Of(shards, shard, isolated));

        Assert.Equal((HarnessExit.UsageError, refusal), (refused.ExitCode, refused.Message));
    }

    /// <summary>Shards are held to what the whole command runs only where there are some, and every one of them is run here.</summary>
    [Theory]
    [InlineData(null, null, "--prove-shards holds a leg's shards to what its whole command runs, so it is given only with --shards, of 2 or more.")]
    [InlineData(1, null, "--prove-shards holds a leg's shards to what its whole command runs, so it is given only with --shards, of 2 or more.")]
    [InlineData(1, 1, "--prove-shards holds a leg's shards to what its whole command runs, so it is given only with --shards, of 2 or more.")]
    [InlineData(4, 2, "--prove-shards needs every shard, so it is not given with --shard, which runs one alone.")]
    [InlineData(0, null, "--shards must be an integer from 1 to 64, found 0.")]
    [InlineData(2, null, null)]
    public void ShardsAreHeldToTheWholeCommand_OnlyWhereEveryOneRuns(int? shards, int? shard, string? refusal)
    {
        if (refusal is null)
        {
            Assert.Equal(new ShardSplit(2, null, Proves: true), ShardSplit.Of(shards, shard, isolated: false, proves: true));

            return;
        }

        var refused = Assert.Throws<HarnessException>(() => ShardSplit.Of(shards, shard, isolated: false, proves: true));

        Assert.Equal((HarnessExit.UsageError, refusal), (refused.ExitCode, refused.Message));
    }

    /// <summary>One shard, and none asked for, is no split: the leg's tests run as they do without it.</summary>
    [Fact]
    public void OneShard_IsNoSplit()
    {
        Assert.Equal([null, null, null], new[] { ShardSplit.Of(null, null, false), ShardSplit.Of(1, null, false), ShardSplit.Of(1, 1, false) });
        Assert.Equal((new ShardSplit(2), new ShardSplit(64, 64)), (ShardSplit.Of(2, null, false)!, ShardSplit.Of(64, 64, false)!));
    }

    /// <summary>
    /// A host that runs the leg is asked for the same split: its count, the shard alone where one was, and that they are
    /// held to the whole command where they are.
    /// </summary>
    [Fact]
    public void AHost_IsGivenTheSplit()
    {
        Assert.Equal(["--time", "--shards=8"], TestService.RemoteArguments([], [], [], skipBuild: false, time: true, new ShardSplit(8)));
        Assert.Equal(["--no-build", "--shards=8", "--shard=3"], TestService.RemoteArguments([], [], [], skipBuild: true, time: false, new ShardSplit(8, 3)));
        Assert.Equal(["--shards=8", "--prove-shards"], TestService.RemoteArguments([], [], [], skipBuild: false, time: false, new ShardSplit(8, null, Proves: true)));
        Assert.Empty(TestService.RemoteArguments([], [], [], skipBuild: false, time: false, split: null));
    }

    /// <summary>
    /// The listing a work item's changes choose from is the selection's, which a runner whose units start other runners'
    /// programs lists those for (<see cref="SplitTests.ForSelection"/>); a shards run's listing is not.
    /// </summary>
    [Fact]
    public async Task TheListingTheChangesChooseFrom_IsTheSelections()
    {
        using var chosen = new Kit(Units(("A", 1), ("B", 1))) { Affected = Ask(Reached("A")) };
        using var dealt = new Kit(Units(("A", 1), ("B", 1)));

        await chosen.RunAsync(new ShardSplit(2));
        await dealt.RunAsync(new ShardSplit(2));

        Assert.Equal((true, false), (chosen.Strategy.Asked!.ForSelection, dealt.Strategy.Asked!.ForSelection));
    }

    /// <summary>
    /// Of a unit that holds several tests a leg runs those its changes reach alone: its processes are given no other, its
    /// report is held to them, and its line counts them. A listed test of the unit that runs all the same was given to
    /// nothing, which is said.
    /// </summary>
    [Fact]
    public async Task AWorkItemsChanges_RunOfAUnitTheTestsTheyReach()
    {
        using var kit = new Kit(Units(("A", 2), ("B", 3), ("C", 1))) { Affected = Ask(Reached("B.1"), Reached("B.3"), Reached("A")) };

        var result = await kit.RunAsync(split: null);

        Assert.Equal((LegVerdict.Passed, string.Empty), (result.Entry.Verdict, result.Entry.Detail));
        Assert.Equal(["s1of1: A.1 A.2 B.1 B.3"], kit.Ran);
        Assert.Equal(4, result.Entry.TestCount);
        Assert.Equal([null, "B.1 B.3"], result.Entry.Affected!.Units.Select(unit => unit.Only is null ? null : string.Join(' ', unit.Only)));
        Assert.Equal("its changes chose 2 of its 3 unit(s), running 4 of its 6 test(s)", result.Entry.Affected.Describe());
    }

    /// <summary>
    /// A leg given a work item's ask runs the units its changes choose, and no other: dealt to one process as a split leg's
    /// units are to its shards, its line keeping the choice and how many of the units listed were chosen.
    /// </summary>
    [Fact]
    public async Task AWorkItemsChanges_RunTheUnitsTheyChoose_AsOneShardOfThem()
    {
        using var kit = new Kit(Units(("A", 2), ("B", 2), ("C", 1))) { Affected = Ask(Reached("B")) };

        var result = await kit.RunAsync(split: null);

        Assert.Equal((LegVerdict.Passed, string.Empty), (result.Entry.Verdict, result.Entry.Detail));
        Assert.Equal(["s1of1: B.1 B.2"], kit.Ran);
        Assert.Equal(2, result.Entry.TestCount);
        Assert.Equal(["B"], result.Entry.Affected!.Names);
        Assert.Equal("its changes chose 1 of its 3 unit(s), running 2 of its 5 test(s)", result.Entry.Affected.Describe());

        // Kept by a run till it ends, once an item and a leg: it holds nothing of the leg's listing.
        Assert.Null(result.Entry.Affected.Found);
        Assert.Equal("1 shard(s) of 1 unit(s) chosen of 3", result.Entry.Shards!.Describe());
        Assert.Equal(
            ["list", "s1of1"],
            Directory.GetDirectories(Path.Combine(kit.Records, Leg, "results", "test")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The choice is dealt to the shards a step asks for as every unit is otherwise; what they were dealt from is the
    /// leg's whole listing, so jobs that run the same leg compare, chosen or not.
    /// </summary>
    [Fact]
    public async Task AChoice_IsDealtToTheShardsAsked_FromTheLegsWholeListing()
    {
        using var chosen = new Kit(Units(("A", 1), ("B", 1), ("C", 1), ("D", 1))) { Affected = Ask(Reached("A"), Reached("B"), Reached("C")) };
        using var every = new Kit(Units(("A", 1), ("B", 1), ("C", 1), ("D", 1)));

        var result = await chosen.RunAsync(new ShardSplit(2));
        var whole = await every.RunAsync(new ShardSplit(2));

        Assert.Equal(["A.1", "B.1", "C.1"], chosen.Ran.SelectMany(ran => ran[(ran.IndexOf(' ') + 1)..].Split(' ')).Order(StringComparer.Ordinal));
        Assert.Equal((4, 3, 3), (result.Entry.Shards!.Units, result.Entry.Shards.Chosen, result.Entry.Shards.Ran.Sum(shard => shard.Units)));
        Assert.Equal("2 shard(s) of 3 unit(s) chosen of 4", result.Entry.Shards.Describe());
        Assert.Equal(whole.Entry.Shards!.Listing, result.Entry.Shards.Listing);
    }

    /// <summary>
    /// A leg its changes choose nothing of - every test they reach is another runner's - runs no test and is
    /// skipped-not-selected, saying so; so is one whose chosen units its runner says it runs none of.
    /// </summary>
    [Fact]
    public async Task ALegItsChangesChooseNothingOf_RunsNoTest_AndIsNotSelected()
    {
        using var other = new Kit(Units(("A", 1))) { Affected = Ask(Reached("Z", CodeTestFrameworks.Jest)) };
        using var off = new Kit([new TestUnit("A", [new ListedTest("A.1", "1") { Off = true }])]) { Affected = Ask(Reached("A")) };

        var elsewhere = await other.RunAsync(split: null);
        var none = await off.RunAsync(split: null);

        Assert.Equal((LegVerdict.SkippedNotSelected, "none of its tests is chosen for the changes"), (elsewhere.Entry.Verdict, elsewhere.Entry.Detail));
        Assert.Equal(["t:Z"], elsewhere.Entry.Affected!.Elsewhere);
        Assert.Equal(
            (LegVerdict.SkippedNotSelected, "its runner says it runs none of the tests chosen for the changes: each is skipped or disabled, or runs only where that is asked for"),
            (none.Entry.Verdict, none.Entry.Detail));
        Assert.Equal((0, 0), (other.Ran.Count, off.Ran.Count));
        Assert.Null(elsewhere.Entry.Shards);
        Assert.Null(none.Entry.Shards);
        Assert.Empty(elsewhere.Entry.Phases);
    }

    /// <summary>
    /// A leg its changes leave whole runs its command as written, saying why, and lists nothing to choose: what leaves it
    /// whole is the ask's alone. So does one no strategy of the build serves, which is not refused before the build, as a
    /// split leg's is: more tests, never fewer.
    /// </summary>
    [Fact]
    public async Task ALegLeftWhole_OrThatNoStrategyServes_RunsItsCommandAsWritten_SayingWhy()
    {
        using var doubted = new Kit(Units(("A", 1), ("B", 1))) { Affected = AffectedAsk.NoGraph("item-1", "cart", [], "the run graphs no codebase") };
        using var unserved = new Kit(Units(("A", 1))) { Affected = Ask(Reached("A")), Served = false };

        unserved.Check(null, []);

        var whole = await doubted.RunAsync(split: null);
        var unread = await unserved.RunAsync(split: null);

        Assert.Equal(["test: A.1 B.1"], doubted.Ran);
        Assert.Equal("ran whole for its changes: noGraph: the run graphs no codebase", whole.Entry.Affected!.Describe());
        Assert.Null(whole.Entry.Shards);
        Assert.Empty(doubted.Listings);
        Assert.Equal(["test: A.1"], unserved.Ran);
        Assert.True(unread.Entry.Affected!.Whole);
        Assert.Equal("runner: no shard strategy of this build lists what 'suite' runs, so nothing says which of its tests the changes reach", unread.Entry.Affected.WholeBecause);
        Assert.Null(unserved.ListedIn);
        Assert.Equal((LegVerdict.Passed, LegVerdict.Passed), (whole.Entry.Verdict, unread.Entry.Verdict));
    }

    /// <summary>
    /// A leg whose runner cannot be given a choice of its tests, or could not list them, or that two strategies of the build
    /// might serve, runs whole as written, saying why - never refused, never fewer - and lists nothing more.
    /// </summary>
    [Fact]
    public async Task ALegGivenNoChoice_ByItsRunnerOrItsListingOrTwoStrategies_RunsWhole_SayingWhy()
    {
        using var cannot = new Kit(Units(("A", 1), ("B", 1))) { Affected = Ask(Reached("A")) };
        using var unlisted = new Kit(Units(("A", 1), ("B", 1))) { Affected = Ask(Reached("A")), Stalls = name => name == "list" };
        using var two = new Kit(Units(("A", 1), ("B", 1))) { Affected = Ask(Reached("A")) };

        cannot.Strategy.Cannot = "it takes no list of its tests";
        two.Others = [new Splitting(Units(("A", 1), ("B", 1))) { Runner = "another runner" }];

        var refused = await cannot.RunAsync(split: null);
        var failed = await unlisted.RunAsync(split: null);
        var both = await two.RunAsync(split: null);

        Assert.Equal(
            [
                "runner: a runner of the test's own cannot be given a choice of its tests: it takes no list of its tests",
                "runner: a runner of the test's own could not list its tests to choose among them: test.list hung: no output for 1s, as it listed the leg's tests. No test was run.",
                "runner: what it is given says that 'suite' is each of a runner of the test's own, another runner, so nothing says which of its tests the changes reach",
            ],
            new[] { refused, failed, both }.Select(result => result.Entry.Affected!.WholeBecause));
        Assert.Equal([LegVerdict.Passed, LegVerdict.Passed, LegVerdict.Passed], new[] { refused, failed, both }.Select(result => result.Entry.Verdict));
        Assert.Equal(["test: A.1 B.1", "test: A.1 B.1", "test: A.1 B.1"], cannot.Ran.Concat(unlisted.Ran).Concat(two.Ran));
        Assert.Equal((0, 1, 0), (cannot.Listings.Count, unlisted.Listings.Count, two.Listings.Count));
    }

    /// <summary>
    /// A leg whose command its strategy reports has its runner collect by what the graph does not read is listed under it,
    /// and runs the units its changes choose alone, its line naming each option.
    /// </summary>
    [Fact]
    public async Task ALegWhoseRunnerCollectsByWhatTheGraphDoesNotRead_RunsWhatItsChangesChoseAlone_NamingEachOption()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1), ("C", 1))) { Affected = Knowing(Ask(Reached("A")), "C") };

        kit.Strategy.Collects = ["-c other.ini"];

        var result = await kit.RunAsync(split: null);

        Assert.Equal(["s1of1: A.1"], kit.Ran);
        Assert.Single(kit.Listings);
        Assert.Equal((false, "its changes chose 1 of its 3 unit(s), running 1 of its 3 test(s)"), (result.Entry.Affected!.Whole, result.Entry.Affected.Describe()));
        Assert.Equal(
            "runner: a runner of the test's own is given '-c other.ini', which change what it collects as a test in a way the codebase graph does not read, so a test it collects by them alone is chosen for no change",
            result.Entry.Affected.Doubts[0].Said);
    }

    /// <summary>
    /// A unit the leg lists that no test the changes reach is held by never runs beside what they choose, whatever the graph knows of it.
    /// </summary>
    [Fact]
    public async Task AUnitNoReachedTestIsHeldBy_NeverRuns()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1), ("C", 1))) { Affected = Ask(Reached("A")) };

        var result = await kit.RunAsync(split: null);

        Assert.Equal(["s1of1: A.1"], kit.Ran);
        Assert.Equal(["A"], result.Entry.Affected!.Names);
        Assert.Equal("its changes chose 1 of its 3 unit(s), running 1 of its 3 test(s)", result.Entry.Affected.Describe());
        Assert.Empty(result.Entry.Affected.Doubts);
    }

    /// <summary>
    /// The units named for the item are found as they are written in the leg's own listing, made once: the unit each is found
    /// in joins the choice and runs once with it; a name the listing holds no unit and no test of is said, and runs nowhere.
    /// The names are never given to the runner - no listing of them, no filter - for they are an agent's text.
    /// </summary>
    [Fact]
    public async Task TheUnitsNamedForTheItem_AreFoundInTheLegsOwnListing_NeverGivenToItsRunner()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1), ("C", 1)))
        {
            Affected = Ask(Reached("A")) with { Named = [new AffectedNamed("C", AffectedNamers.Plan), new AffectedNamed("Q", AffectedNamers.Review)] },
        };

        var result = await kit.RunAsync(split: null);

        Assert.Equal(["s1of1: A.1 C.1"], kit.Ran);
        Assert.Equal([("A", AffectedSources.Changes), ("C", AffectedSources.Named)], result.Entry.Affected!.Units.Select(unit => (unit.Name, unit.Source)));
        Assert.Equal(["Q"], result.Entry.Affected.Unlisted);
        Assert.Empty(result.Entry.Affected.Untold);
        Assert.Equal(
            "its changes chose 2 of its 3 unit(s), 1 of them named for it, running 2 of its 3 test(s); it lists no unit and no test named 'Q', named for it, and a name is taken only as its listing names it",
            result.Entry.Affected.Describe());
        Assert.Empty(Assert.Single(kit.Listings).Skip(1).SkipLast(1));
        Assert.All(kit.Commands, command => Assert.DoesNotContain("--only", command.Arguments));
        Assert.Equal(
            ["list", "s1of1"],
            Directory.GetDirectories(Path.Combine(kit.Records, Leg, "results", "test")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A leg its ask leaves whole is listed once, to find the units named for the item in what its whole run runs, and runs
    /// whole; a name it holds no unit and no test of is said.
    /// </summary>
    [Fact]
    public async Task ALegItsAskLeavesWhole_IsListedOnce_ToFindTheUnitsNamedForTheItem()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1)))
        {
            Affected = AffectedAsk.NoGraph("item-1", "cart", [new AffectedNamed("B", AffectedNamers.Plan), new AffectedNamed("R", AffectedNamers.Review)], "the run graphs no codebase"),
        };

        var result = await kit.RunAsync(split: null);

        Assert.Equal(["test: A.1 B.1"], kit.Ran);
        Assert.Single(kit.Listings);
        Assert.Equal(["R"], result.Entry.Affected!.Unlisted);
        Assert.Equal(
            "ran whole for its changes: noGraph: the run graphs no codebase; it lists no unit and no test named 'R', named for it, and a name is taken only as its listing names it",
            result.Entry.Affected.Describe());
    }

    /// <summary>
    /// A unit its runner lists only where it is named - a case disabled by default, which naming enables - is no unit of
    /// the leg's own listing: a name of it is said to be one the listing does not hold, and runs nowhere, chosen or run whole,
    /// for a name is never given to the runner.
    /// </summary>
    [Fact]
    public async Task AUnitItsRunnerListsOnlyWhereItIsNamed_IsNoUnitOfTheLegsListing_AndANameOfItRunsNowhere()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1), ("H", 1)))
        {
            Affected = Ask(Reached("A")) with { Named = [new AffectedNamed("H", AffectedNamers.Plan), new AffectedNamed("B", AffectedNamers.Plan)] },
        };
        using var whole = new Kit(Units(("A", 1), ("B", 1), ("H", 1)))
        {
            Affected = AffectedAsk.NoGraph("item-1", "cart", [new AffectedNamed("H", AffectedNamers.Plan)], "the run graphs no codebase"),
        };

        kit.Strategy.OnlyNamed = new HashSet<string>(["H"], StringComparer.Ordinal);
        whole.Strategy.OnlyNamed = kit.Strategy.OnlyNamed;

        var chosen = await kit.RunAsync(split: null);
        var ran = await whole.RunAsync(split: null);

        Assert.Equal(["s1of1: A.1 B.1"], kit.Ran);
        Assert.Equal([("A", AffectedSources.Changes), ("B", AffectedSources.Named)], chosen.Entry.Affected!.Units.Select(unit => (unit.Name, unit.Source)));
        Assert.Equal(["H"], chosen.Entry.Affected.Unlisted);
        Assert.Equal(["test: A.1 B.1"], whole.Ran);
        Assert.Equal(["H"], ran.Entry.Affected!.Unlisted);
        Assert.Empty(ran.Entry.Affected.Untold);
        Assert.Single(whole.Listings);
    }

    /// <summary>
    /// A leg whose runner takes no filter - its settings declare no filterArg - is chosen for the units named for its work
    /// item all the same: they are found in its listing and given as a shard of them is, never as a filter.
    /// </summary>
    [Fact]
    public async Task ALegWhoseRunnerTakesNoFilter_IsChosenForTheUnitsNamedForItsItem_AllTheSame()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1), ("C", 1))) { FilterArg = null, Affected = Ask(Reached("A")) with { Named = [new AffectedNamed("B", AffectedNamers.Review)] } };

        var result = await kit.RunAsync(split: null);

        Assert.Equal(["s1of1: A.1 B.1"], kit.Ran);
        Assert.Single(kit.Listings);
        Assert.False(result.Entry.Affected!.Whole);
        Assert.Equal([("A", AffectedSources.Changes), ("B", AffectedSources.Named)], result.Entry.Affected.Units.Select(unit => (unit.Name, unit.Source)));
    }

    /// <summary>
    /// What a leg's choice is matched against is its command as it runs: a test the changes reach that its settings leave
    /// out is held by no unit of it, and the leg runs what else is chosen, saying which test, its settings kept.
    /// </summary>
    [Fact]
    public async Task ATestTheChangesReachThatTheLegsSettingsLeaveOut_IsSaid_ItsSettingsKept()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1), ("C", 1))) { Excludes = ["B"], Affected = Knowing(Ask(Reached("A"), Reached("B")), "C") };

        var result = await kit.RunAsync(split: null);

        Assert.Equal(["s1of1: A.1"], kit.Ran);
        Assert.False(result.Entry.Affected!.Whole);
        Assert.Equal("match at 'tests/B.cs': no unit a runner of the test's own listed holds the test 'B' - the leg's excludes, labels, a host's remoteExcludes or, inside an isolation, its ownIsolation may leave it out of what its command runs", Assert.Single(result.Entry.Affected.Doubts).Said);
        Assert.Equal(["--skip", "B"], kit.Listings.Single().Skip(1).Take(2));
    }

    /// <summary>
    /// A leg inside an isolation names the tests it did not run for it by their own names, as its runner lists them, and no other: of a leg run whole each, a unit left out in
    /// part by its tests, and none for a name of the settings that fits no test. Red where what the settings name is said in their place.
    /// </summary>
    [Fact]
    public async Task ALegInsideAnIsolation_NamesEachTestItDidNotRun_AndNoneForANameThatFitsNone()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 2), ("C", 1))) { OwnIsolation = ["B.2", "C", "Gone"] };
        using var none = new Kit(Units(("A", 1))) { OwnIsolation = ["Gone"] };
        using var held = PhaseIsolation.Enter(new ProcessIsolation(new PassThroughMechanism(), IsolationProfile.Nothing), WindowsDouble.Disks());

        var result = await kit.RunAsync(split: null);
        var ran = await none.RunAsync(split: null);

        Assert.Equal((LegVerdict.Passed, string.Empty), (result.Entry.Verdict, result.Entry.Detail));
        Assert.Equal(["B.2", "C"], result.Entry.NotRunIsolated);
        Assert.Empty(ran.Entry.NotRunIsolated);
    }

    /// <summary>
    /// A leg that runs what its item's changes choose names the tests they reach that its isolation keeps from running - one the work itself added to a group the settings
    /// name among them - and no other test the settings name; where they reach nothing else, none runs, and the leg does not pass. Red where a new test placed under a name
    /// of the settings is said by nobody, or the leg passes without it.
    /// </summary>
    [Fact]
    public async Task ATestTheWorkAddedUnderOwnIsolation_IsNamedAsNotRun_AndALegWithNothingElseToRunPassesNothing()
    {
        using var kit = new Kit(Units(("A", 1), ("New", 1), ("Old", 1))) { OwnIsolation = ["New", "Old"], Affected = Ask(Reached("A"), Reached("New")) };
        using var alone = new Kit(Units(("A", 1), ("New", 1), ("Old", 1))) { OwnIsolation = ["New", "Old"], Affected = Ask(Reached("New")) };
        using var held = PhaseIsolation.Enter(new ProcessIsolation(new PassThroughMechanism(), IsolationProfile.Nothing), WindowsDouble.Disks());

        var result = await kit.RunAsync(split: null);
        var nothing = await alone.RunAsync(split: null);

        Assert.Equal(["s1of1: A.1"], kit.Ran);
        Assert.Equal(["New"], result.Entry.NotRunIsolated);
        Assert.Empty(alone.Ran);
        Assert.Equal((LegVerdict.SkippedNotSelected, "New"), (nothing.Entry.Verdict, Assert.Single(nothing.Entry.NotRunIsolated)));
        Assert.Equal(FlowProofOutcomes.NotRun, new FlowRedToMend(nothing.Entry.Leg, "New", "New", Build: false).CameIn(LedgerReport.From([nothing.Entry], durationWarningFactor: 0).Lines.Single()));
    }

    /// <summary>
    /// A unit the leg's settings narrow - some of its tests left out - is listed, given and held as they give it: its shard
    /// is held to the tests that run, and passes.
    /// </summary>
    [Fact]
    public async Task AUnitTheLegsSettingsNarrow_IsListedGivenAndHeldAsTheyGiveIt()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 2), ("C", 1))) { Excludes = ["B.2"], Affected = Ask(Reached("B")) };

        var result = await kit.RunAsync(split: null);

        Assert.Equal((LegVerdict.Passed, string.Empty), (result.Entry.Verdict, result.Entry.Detail));
        Assert.Equal(["s1of1: B.1"], kit.Ran);
        Assert.Equal(1, result.Entry.Shards!.Ran.Single().Tests);
    }

    /// <summary>
    /// A leg its changes leave whole, whose shards were asked for, is dealt every unit its command runs - with what a host
    /// leaves out of its copy, as it is of a leg given no ask - and its shards pass.
    /// </summary>
    [Fact]
    public async Task ALegLeftWholeWithShards_IsDealtWhatItsCommandRuns_WhatItsHostLeavesOutLeftOut()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1), ("C", 1), ("D", 1)))
        {
            InCopy = true,
            RemoteExcludes = ["C"],
            Affected = AffectedAsk.NoGraph("item-1", "cart", [], "the run graphs no codebase"),
        };

        var result = await kit.RunAsync(new ShardSplit(2));

        Assert.Equal((LegVerdict.Passed, string.Empty), (result.Entry.Verdict, result.Entry.Detail));
        Assert.Equal(["A.1", "B.1", "D.1"], kit.Ran.SelectMany(ran => ran[(ran.IndexOf(' ') + 1)..].Split(' ')).Order(StringComparer.Ordinal));
        Assert.Equal((3, null), (result.Entry.Shards!.Units, result.Entry.Shards.Chosen));
        Assert.True(result.Entry.Affected!.Whole);
    }

    /// <summary>
    /// The one shard a job asks for alone, that what a work item's changes chose does not reach, runs no test and is
    /// skipped-not-selected, saying so: how many units are chosen differs from one item to the next. Its line says the split
    /// as another job's does, what it was dealt from among it, with no shard run: the jobs of a matrix are held to one listing.
    /// </summary>
    [Fact]
    public async Task AShardAJobAsksForAlone_ThatTheChoiceDoesNotReach_IsNotSelected()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1), ("C", 1))) { Affected = Ask(Reached("A")) };

        var past = await kit.RunAsync(new ShardSplit(2, 2));

        Assert.Equal(
            (LegVerdict.SkippedNotSelected, "shard 2 of 2 holds none of the 1 unit(s) the changes chose, which are dealt to 1 shard(s) at most"),
            (past.Entry.Verdict, past.Entry.Detail));
        Assert.Empty(kit.Ran);

        var first = await kit.RunAsync(new ShardSplit(2, 1));

        Assert.Equal(LegVerdict.Passed, first.Entry.Verdict);
        Assert.Equal(["s1of2: A.1"], kit.Ran);
        Assert.Equal(new LegShards(2, 2, 3, [], first.Entry.Shards!.Listing, Chosen: 1), past.Entry.Shards);
    }

    /// <summary>
    /// What a work item's changes chose of a leg's tests is kept as it is chosen, before any of them runs - in the leg's
    /// records and for its line - so a leg whose tests then throw still shows it.
    /// </summary>
    [Fact]
    public async Task AChoice_IsKeptBeforeAnyTestRuns_SoALegThatThenThrowsStillShowsIt()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1))) { Affected = Ask(Reached("A")) };

        kit.Strategy.CannotGive = "A";

        var thrown = await Assert.ThrowsAsync<HarnessException>(() => kit.RunAsync(split: null));
        var chosen = Assert.Single(kit.Chosen);

        Assert.Equal("A cannot be given", thrown.Message);
        Assert.Equal(["A"], chosen.Names);
        Assert.Empty(kit.Ran);
        Assert.Equivalent(chosen, JsonStateFile.Read<AffectedLeg>(kit.Harness.FileSystem, new LegRecords(kit.Records, Leg).Affected), strict: true);
    }

    /// <summary>
    /// A test a shard reports of a unit its runner listed and the changes did not choose is said as one: listed, not chosen
    /// - never as one never listed.
    /// </summary>
    [Fact]
    public async Task ATestAShardReportsOfAUnitNotChosen_IsSaidToBeListedAndNotChosen()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1))) { Affected = Ask(Reached("A")) };

        kit.Reports = (_, tests) => [.. tests, "B.1"];

        var result = await kit.RunAsync(split: null);

        Assert.Equal(
            (LegVerdict.Failed, "test.s1of1 exited 0: it reported 1 test(s) it was not dealt: B.1 (listed, not chosen)"),
            (result.Entry.Verdict, result.Entry.Detail));
    }

    /// <summary>
    /// A filter beside a work item's ask is refused before the build, for the units named for the item are the ask's; so is
    /// a proof of shards, which holds them to the whole command where the ask runs what its changes choose.
    /// </summary>
    [Fact]
    public void AnAsk_IsRefusedBesideAFilterOrAProofOfShards()
    {
        using var kit = new Kit(Units(("A", 1))) { Affected = Ask(Reached("A")), Filters = ["A"] };

        var filtered = Assert.Throws<HarnessException>(() => kit.Check(null));

        kit.Filters = [];

        var proved = Assert.Throws<HarnessException>(() => kit.Check(new ShardSplit(2, Proves: true)));

        Assert.Equal(
            (HarnessExit.UsageError, "Leg 'win-msvc-release' is given a work item's ask and --filter beside it, so nothing was run: the units named for the item are in the ask (--affected-ask), and its changes choose the rest. Give no --filter beside it."),
            (filtered.ExitCode, filtered.Message));
        Assert.Equal(
            (HarnessExit.UsageError, "Leg 'win-msvc-release' is given a work item's ask and --prove-shards, so nothing was run: --prove-shards holds a leg's shards to what its whole command runs, and a leg given an ask runs what its changes choose. Give one or the other."),
            (proved.ExitCode, proved.Message));
    }

    /// <summary>
    /// A run again of a leg's red tests lists the leg on its own build, finds each red test in the listing, and runs only the
    /// units that hold them - each whole, as every unit runs - in one shard; its line says it ran its red tests again, and how
    /// each came out: one its report says red, red, and one it says ran, passed.
    /// </summary>
    [Fact]
    public async Task ARunAgain_RunsOnlyTheUnitsHoldingItsRedTests_AndSaysHowEachCameOut()
    {
        using var kit = new Kit(Units(("A", 2), ("B", 2), ("C", 1))) { Again = Again("B.2", "C.1") };

        kit.Exits = _ => 1;
        kit.Fails = test => test == "C.1";

        var result = await kit.RunAsync(split: null);

        Assert.Equal(["s1of1: B.1 B.2 C.1"], kit.Ran);
        Assert.Single(kit.Listings);
        Assert.Equal(
            [("B", AffectedSources.Again, "B.2"), ("C", AffectedSources.Again, "C.1")],
            result.Entry.Affected!.Units.Select(unit => (unit.Name, unit.Source, string.Join('|', unit.Tests))));
        Assert.Equal("ran its red tests again in 2 of its 3 unit(s)", result.Entry.Affected.Describe());
        Assert.Equal([new LegAgainTest("B.2", "B", AgainOutcomes.Passed), new LegAgainTest("C.1", "C", AgainOutcomes.Red)], result.Entry.Again);
        Assert.Equal(["C.1"], result.Entry.Red!.Tests.Select(test => test.Name));
    }

    /// <summary>
    /// A red test no unit of the leg's listing holds is absent: nothing runs it and nothing names it to the runner, and the
    /// leg's line says so; where no unit holds any of them, no test runs and the leg is not selected.
    /// </summary>
    [Fact]
    public async Task ARedTestNoUnitHolds_IsAbsent_NeverGivenToTheRunner()
    {
        using var some = new Kit(Units(("A", 1), ("B", 1))) { Again = Again("B.1", "Z.9") };
        using var none = new Kit(Units(("A", 1))) { Again = Again("Z.9") };

        var ran = await some.RunAsync(split: null);
        var skipped = await none.RunAsync(split: null);

        Assert.Equal(["s1of1: B.1"], some.Ran);
        Assert.Equal(["Z.9"], ran.Entry.Affected!.Absent);
        Assert.Equal("ran its red tests again in 1 of its 2 unit(s); no unit it lists holds 'Z.9', so it did not run", ran.Entry.Affected.Describe());
        Assert.Equal([new LegAgainTest("B.1", "B", AgainOutcomes.Passed), new LegAgainTest("Z.9", null, AgainOutcomes.Absent)], ran.Entry.Again);
        Assert.Empty(none.Ran);
        Assert.Equal((LegVerdict.SkippedNotSelected, "no unit it lists holds a red test it was asked to run again"), (skipped.Entry.Verdict, skipped.Entry.Detail));
        Assert.Equal([new LegAgainTest("Z.9", null, AgainOutcomes.Absent)], skipped.Entry.Again);
    }

    /// <summary>
    /// A leg whose red is the leg itself - no test of it was named red - runs whole, and so does one no strategy serves,
    /// saying why; how each red test came out is then what the reports its results name say of it.
    /// </summary>
    [Fact]
    public async Task ALegWhoseRedIsItself_OrThatNoStrategyServes_RunsWhole_ItsReportsSayingHowEachCameOut()
    {
        using var itself = new Kit(Units(("A", 1), ("B", 1))) { Again = new AgainAsk([]) };
        using var unserved = new Kit(Units(("A", 1), ("B", 1))) { Again = Again("A.1", "B.1"), Served = false, Results = ["{resultsDir}/report.xml"] };

        unserved.Exits = _ => 1;
        unserved.Fails = test => test == "A.1";
        unserved.Check(null, []);

        var whole = await itself.RunAsync(split: null);
        var unread = await unserved.RunAsync(split: null);

        Assert.Equal(["test: A.1 B.1"], itself.Ran);
        Assert.Equal($"ran whole to run its red tests again: {AgainAsk.ItsLeg}", whole.Entry.Affected!.Describe());
        Assert.Empty(whole.Entry.Again!);
        Assert.Empty(itself.Listings);
        Assert.Equal(["test: A.1 B.1"], unserved.Ran);
        Assert.Equal(
            "ran whole to run its red tests again: no shard strategy of this build lists what 'suite' runs, so nothing says which unit holds each red test",
            unread.Entry.Affected!.Describe());
        Assert.Equal([new LegAgainTest("A.1", null, AgainOutcomes.Red), new LegAgainTest("B.1", null, AgainOutcomes.Passed)], unread.Entry.Again);
    }

    /// <summary>
    /// A leg whose one red test is the leg itself runs again as the run that found it red ran it, never more: the units that
    /// run chose, each found by its name in what its runner lists now and dealt as a shard of them is - one it lists no more
    /// ran nowhere, which its line says - or, where it chose none, under the filter it was given. Where none of those units
    /// is listed, or they cannot be chosen so, none of its tests runs, saying why: it never runs whole for them.
    /// </summary>
    [Fact]
    public async Task ALegWhoseRedIsItself_RunsAgainAsItsRunRanIt_ItsChosenUnitsByName_OrUnderItsFilter_NeverWhole()
    {
        using var chose = new Kit(Units(("A", 1), ("B", 2), ("C", 1))) { Again = new AgainAsk([]) { Ran = new AffectedTogether(["B", "Z"], []) } };
        using var gone = new Kit(Units(("A", 1))) { Again = new AgainAsk([]) { Ran = new AffectedTogether(["Z"], []) } };
        using var cannot = new Kit(Units(("A", 1), ("B", 1))) { Again = new AgainAsk([]) { Ran = new AffectedTogether(["B"], []) } };
        using var filtered = new Kit(Units(("A", 1), ("B", 1))) { Again = new AgainAsk([]) { Filters = ["B"] } };

        cannot.Strategy.Cannot = "it takes no list of its tests";

        var ran = await chose.RunAsync(split: null);
        var none = await gone.RunAsync(split: null);
        var unchosen = await cannot.RunAsync(split: null);
        var under = await filtered.RunAsync(split: null);

        Assert.Equal(["s1of1: B.1 B.2"], chose.Ran);
        Assert.DoesNotContain("--only", chose.Commands.Single(command => command.Process == "s1of1").Arguments);
        Assert.Equal([("B", AffectedSources.Kept)], ran.Entry.Affected!.Units.Select(unit => (unit.Name, unit.Source)));
        Assert.Equal((true, true, false, (string?)null), (ran.Entry.Affected.Again, ran.Entry.Affected.AsRan, ran.Entry.Affected.ByItems, ran.Entry.Affected.Problem()));
        Assert.Equal(
            "ran 1 of its 3 unit(s) again, those the run that found it red chose, to run its one red test - the leg itself - as that run ran it; that run ran 'Z', which its runner lists no more: it ran nowhere here",
            ran.Entry.Affected.Describe());

        Assert.Empty(gone.Ran);
        Assert.Equal(
            (LegVerdict.SkippedNotSelected, "its runner lists none of the units the run that found it red chose now, nor any named for its work item", "ran none of its 1 unit(s) again, those the run that found it red chose, to run its one red test - the leg itself - as that run ran it; that run ran 'Z', which its runner lists no more: it ran nowhere here"),
            (none.Entry.Verdict, none.Entry.Detail, none.Entry.Affected!.Describe()));

        const string Cannot = "runner: a runner of the test's own cannot be given a choice of its tests: it takes no list of its tests";
        Assert.Empty(cannot.Ran);
        Assert.Equal(
            (LegVerdict.SkippedNotSelected, $"the units the run that found it red chose cannot be chosen so now, and it is never run whole for them: {Cannot}", $"ran none of its tests again: the run that found it red chose units of it, which cannot be chosen so now: {Cannot}"),
            (unchosen.Entry.Verdict, unchosen.Entry.Detail, unchosen.Entry.Affected!.Describe()));

        Assert.Equal(["test: A.1 B.1"], filtered.Ran);
        Assert.Equal(["--only", "B"], filtered.Commands.Single(command => command.Process == "test").Arguments.SkipWhile(argument => argument != "--only").Take(2));
        Assert.Equal($"ran whole to run its red tests again: {AgainAsk.ItsLeg}, run under the filter the run that found it red was given: B", under.Entry.Affected!.Describe());
    }

    /// <summary>
    /// A leg that listed under a filter as a person wrote it keeps the filter with what it chose, and run again as that run
    /// ran it - its one red test the leg itself - lists under the filter again, as written, and runs what its runner lists
    /// so beside the units found by their names: a unit listed only under the filter is found again, never said gone.
    /// </summary>
    [Fact]
    public async Task ALegRunAgainAsItsRedRunRanIt_ListsUnderThePersonsFilterAgain_AndAUnitListedOnlySoIsNeverGone()
    {
        using var first = new Kit(Units(("A", 1), ("B", 1), ("H", 1))) { Kept = new AffectedTogether(["A"], [], null) { Filters = ["H"] } };

        first.Strategy.OnlyNamed = new HashSet<string>(["H"], StringComparer.Ordinal);

        var red = await first.RunAsync(split: null);

        Assert.Equal(["H"], red.Entry.Affected!.Filters);

        using var again = new Kit(Units(("A", 1), ("B", 1), ("H", 1))) { Again = AgainAsk.AsRan(red.Entry.Affected, []) };

        again.Strategy.OnlyNamed = first.Strategy.OnlyNamed;

        var ran = await again.RunAsync(split: null);

        Assert.Equal(["s1of1: A.1 H.1"], again.Ran);
        Assert.Equal([("A", AffectedSources.Kept), ("H", AffectedSources.Filter)], ran.Entry.Affected!.Units.Select(unit => (unit.Name, unit.Source)));
        Assert.Empty(ran.Entry.Affected.Gone);
        Assert.Equal(["H"], ran.Entry.Affected.Filters);
        Assert.Equal((true, true, (string?)null), (ran.Entry.Affected.Again, ran.Entry.Affected.AsRan, ran.Entry.Affected.Problem()));
        Assert.Equal(["--only", "H"], again.Listings[1].Skip(1).SkipLast(1));
        Assert.DoesNotContain("--only", again.Commands.Single(command => command.Process == "s1of1").Arguments);
    }

    /// <summary>
    /// Red tests to run again are refused before the build beside a filter, for the units that hold them are the run's to
    /// find; beside a work item's ask, which chooses by its changes; beside what the run's work items kept, which runs what
    /// they kept; and beside a proof of shards.
    /// </summary>
    [Fact]
    public void ARunAgain_IsRefusedBesideAFilterAWorkItemsAskWhatTheItemsKeptOrAProofOfShards()
    {
        using var kit = new Kit(Units(("A", 1))) { Again = Again("A.1"), Filters = ["A"] };

        var filtered = Assert.Throws<HarnessException>(() => kit.Check(null));

        kit.Filters = [];
        kit.Affected = Ask(Reached("A"));

        var asked = Assert.Throws<HarnessException>(() => kit.Check(null));

        kit.Affected = null;
        kit.Kept = new AffectedTogether(["A"], [], null);

        var kept = Assert.Throws<HarnessException>(() => kit.Check(null));

        kit.Kept = null;

        var proved = Assert.Throws<HarnessException>(() => kit.Check(new ShardSplit(2, Proves: true)));

        Assert.Equal(
            (HarnessExit.UsageError, "Leg 'win-msvc-release' is given red tests to run again and --filter beside them, so nothing was run: the units that hold them are found in its listing (--again). Give no --filter beside it."),
            (filtered.ExitCode, filtered.Message));
        Assert.Equal(
            (HarnessExit.UsageError, "Leg 'win-msvc-release' is given red tests to run again and a work item's ask beside them, so nothing was run: --again runs the units that hold its red tests, and --affected-ask those its changes choose. Give one or the other."),
            (asked.ExitCode, asked.Message));
        Assert.Equal(
            (HarnessExit.UsageError, "Leg 'win-msvc-release' is given red tests to run again and what the run's work items kept on it beside them, so nothing was run: --again runs the units that hold its red tests, and --together what they kept. Give one or the other."),
            (kept.ExitCode, kept.Message));
        Assert.Equal(
            (HarnessExit.UsageError, "Leg 'win-msvc-release' is given red tests to run again and --prove-shards, so nothing was run: --prove-shards holds a leg's shards to what its whole command runs, and a run again runs the units that hold its red tests. Give one or the other."),
            (proved.ExitCode, proved.Message));
    }

    /// <summary>
    /// Tests a call names run only the units that hold them, and of a unit a test of which is named that test alone: the leg lists its tests once, on its own build, each name is
    /// matched as it is written against a unit's own name or a name its tests are listed by - each unit chosen once, however
    /// often it is named - and only those units are given its runner, as a shard of them is, never as its filter.
    /// </summary>
    [Fact]
    public async Task TestsNamed_RunOnlyTheUnitsThatHoldThem_EachNameMatchedAsWritten()
    {
        using var kit = new Kit(Units(("A", 2), ("B", 2), ("C", 1))) { Named = new NamedTestsAsk(["B.2", "C", "B.2"]) };

        kit.Check(null);

        var result = await kit.RunAsync(split: null);

        Assert.Equal((LegVerdict.Passed, string.Empty), (result.Entry.Verdict, result.Entry.Detail));
        Assert.Equal(["s1of1: B.2 C.1"], kit.Ran);
        Assert.Single(kit.Listings);
        Assert.DoesNotContain("--only", kit.Commands.Single(command => command.Process == "s1of1").Arguments);
        Assert.Equal(
            [("B", AffectedSources.Asked, "B.2"), ("C", AffectedSources.Asked, "C")],
            result.Entry.Affected!.Units.Select(unit => (unit.Name, unit.Source, string.Join('|', unit.Tests))));
        Assert.Equal("ran the 2 of its 3 unit(s) that hold the tests it was asked to run, running 2 of its 5 test(s)", result.Entry.Affected.Describe());
        Assert.Equal((true, false, (string?)null), (result.Entry.Affected.Asked, result.Entry.Affected.Again, result.Entry.Affected.Problem()));
        Assert.Null(result.Entry.Again);
        Assert.Equal([new LegAgainTest("B.2", "B", AgainOutcomes.Passed), new LegAgainTest("C", "C", AgainOutcomes.Passed)], result.Entry.Asked);
    }

    /// <summary>
    /// Each name a call gave is told on the leg's line as the run's reports say it came out, in the order named, each once:
    /// a test's name by the report of that test - skipped where its report says it was skipped, though its unit passed, red
    /// where it says it red - and a unit's name by its tests' reports, red over passed over skipped. The run whose test is red
    /// fails, as its runner does.
    /// </summary>
    [Fact]
    public async Task TestsNamed_EachIsToldAsItsReportsSayItCameOut_ASkippedOneSkippedThoughItsUnitPassed()
    {
        using var skipped = new Kit(Units(("A", 2), ("B", 2), ("C", 1))) { Named = new NamedTestsAsk(["B.2", "A", "B.1", "B.2"]), Skips = test => test == "B.2" };
        using var red = new Kit(Units(("A", 2), ("B", 1))) { Named = new NamedTestsAsk(["A.2", "A.1", "A"]), Fails = test => test == "A.1", Exits = _ => 1 };

        var passed = await skipped.RunAsync(split: null);
        var failed = await red.RunAsync(split: null);

        Assert.Equal(LegVerdict.Passed, passed.Entry.Verdict);
        Assert.Equal(
            [new LegAgainTest("B.2", "B", AgainOutcomes.Skipped), new LegAgainTest("A", "A", AgainOutcomes.Passed), new LegAgainTest("B.1", "B", AgainOutcomes.Passed)],
            passed.Entry.Asked);
        Assert.Equal(LegVerdict.Failed, failed.Entry.Verdict);
        Assert.Equal(
            [new LegAgainTest("A.2", "A", AgainOutcomes.Passed), new LegAgainTest("A.1", "A", AgainOutcomes.Red), new LegAgainTest("A", "A", AgainOutcomes.Red)],
            failed.Entry.Asked);
    }

    /// <summary>
    /// A runner that names each test by its source file, as jest's family does, writes that file in its report whole, as it
    /// reached it: a test named to run - the file, as the leg's listing names it - run in one process is told as its report
    /// says it came out, the file named from where the leg's tests start before it is asked of, so it is never unreported for
    /// the path its runner wrote; a file whose every test was skipped is told skipped.
    /// </summary>
    /// <param name="skips">Whether its report says each of its tests was skipped.</param>
    /// <param name="came">How the file named is told.</param>
    [Theory]
    [InlineData(false, AgainOutcomes.Passed)]
    [InlineData(true, AgainOutcomes.Skipped)]
    public async Task ATestNamedByItsSourceFile_IsToldAsItsReportSaysItCameOut_ItsFileNamedFromWhereTheTestsStart(bool skips, string came)
    {
        using var kit = new Kit([new TestUnit("suite.test.js", [])]) { Named = new NamedTestsAsk(["suite.test.js"]), Reports = (_, _) => ["cart adds", "cart holds"], Skips = _ => skips };

        kit.JestSource = Path.Combine(kit.Tree, "suite.test.js");
        kit.Strategy.Reports = "*.json";
        kit.Strategy.ListsBySource = true;

        var result = await kit.RunAsync(split: null);

        Assert.Equal([new LegAgainTest("suite.test.js", "suite.test.js", came)], result.Entry.Asked);
    }

    /// <summary>
    /// A name whose tests the leg's listing says its runner runs none of - a test skipped, disabled or run only where that is
    /// asked for, or a unit every test of which is - names nothing that would run: none of the leg's tests runs, the leg fails,
    /// for it was asked and could not do what it was asked, and its line says each such name, once, in the order named. Its
    /// listing, asked for, says each name its runner runs none of.
    /// </summary>
    [Fact]
    public async Task ANameTheListingSaysItsRunnerRunsNoneOf_RunsNothing_AndItsListingSaysSo()
    {
        List<TestUnit> units = [new TestUnit("A", [new ListedTest("A.1", "1") { Off = true }, new ListedTest("A.2", "2")]), new TestUnit("B", [new ListedTest("B.1", "1") { Off = true }])];
        using var kit = new Kit(units) { Named = new NamedTestsAsk(["A.2", "A.1", "B", "A.1"]) };
        using var listing = new Kit(units) { ListTests = true };

        var result = await kit.RunAsync(split: null);
        var listed = await listing.RunAsync(split: null);

        const string Said = "ran none of its tests: its listing says its runner runs none of the tests of 'A.1', 'B': each is skipped or disabled, or runs only where that is asked for";
        Assert.Empty(kit.Ran);
        Assert.Equal((LegVerdict.Failed, Said, Said), (result.Entry.Verdict, result.Entry.Detail, result.Entry.Affected!.Describe()));
        Assert.Null(result.Entry.Red);
        Assert.Equal(["A.1", "B"], result.Entry.Affected.Off);
        Assert.Empty(result.Entry.Affected.Absent);
        Assert.Empty(result.Entry.Affected.Units);
        Assert.Null(result.Entry.Affected.Problem());
        Assert.Null(result.Entry.Asked);
        Assert.Equal([("A", "A.1|A.2", "A.1"), ("B", "B.1", "B.1")], listed.Entry.Listed!.Select(unit => (unit.Name, string.Join('|', unit.Tests), string.Join('|', unit.Off))));
    }

    /// <summary>
    /// A name the leg's listing holds neither as a unit's nor as a test's - one its runner would read as an option or a file
    /// of its arguments, one that differs from a test's only in case, one its runner would read as a pattern - names
    /// nothing: none of the leg's tests runs, no name reaches its runner, the leg fails - it was asked, and could not do what
    /// it was asked, which is no leg nobody chose - and its line says each such name, once.
    /// </summary>
    [Fact]
    public async Task ANameTheListingDoesNotHold_NamesNothing_AndNoneOfTheLegsTestsRuns()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1))) { Named = new NamedTestsAsk(["B.1", "-x", "@y", "b.1", "B*", "-x"]) };

        var result = await kit.RunAsync(split: null);

        const string Said = "ran none of its tests: its 2 unit(s) hold no unit and no test named '-x', '@y', 'b.1', 'B*', and a name is taken only as its listing names it";
        Assert.Empty(kit.Ran);
        Assert.Equal((LegVerdict.Failed, Said, Said), (result.Entry.Verdict, result.Entry.Detail, result.Entry.Affected!.Describe()));
        Assert.Equal((HarnessExit.CommandFailed, true), (Verdicts.Describe(result.Entry.Verdict).ExitCode, Verdicts.Describe(result.Entry.Verdict).IsFailure));
        Assert.Equal(["-x", "@y", "b.1", "B*"], result.Entry.Affected.Absent);
        Assert.Empty(result.Entry.Affected.Units);
        Assert.Null(result.Entry.Affected.Problem());
        Assert.DoesNotContain(kit.Listings.Single(), argument => argument is "-x" or "@y" or "b.1" or "B*" or "B.1");
    }

    /// <summary>
    /// A leg no one strategy serves takes no tests by name, nor one whose runner cannot be given a choice of its tests: each
    /// is refused before the build and, where that was not asked, runs none of its tests after it and fails, saying why -
    /// never whole, for what was asked is those tests alone, and never skipped as a leg nobody chose.
    /// </summary>
    [Fact]
    public async Task TestsNamed_ForALegNoStrategyServes_OrThatCannotBeGivenAChoice_AreRefused_AndNeverRunWhole()
    {
        using var unserved = new Kit(Units(("A", 1))) { Named = new NamedTestsAsk(["A.1"]), Served = false };
        using var cannot = new Kit(Units(("A", 1))) { Named = new NamedTestsAsk(["A.1"]) };

        cannot.Strategy.Cannot = "it takes no list of its tests";

        var refused = Assert.Throws<HarnessException>(() => unserved.Check(null, []));
        var unchoosable = Assert.Throws<HarnessException>(() => cannot.Check(null));
        var none = await unserved.RunAsync(split: null);
        var unchosen = await cannot.RunAsync(split: null);

        const string Unserved = "no shard strategy of this build lists what 'suite' runs, so nothing finds a test by its name";
        const string Cannot = "a runner of the test's own cannot be given a choice of its tests: it takes no list of its tests";
        Assert.Equal(
            (HarnessExit.UsageError, $"Leg 'win-msvc-release' is given tests to run by name (--tests), so nothing was run: {Unserved}; it takes no tests by name, and runs whole where none is named."),
            (refused.ExitCode, refused.Message));
        Assert.Equal(
            (HarnessExit.UsageError, $"Leg 'win-msvc-release' is given tests to run by name (--tests), so nothing was run: {Cannot}; it takes no tests by name, and runs whole where none is named."),
            (unchoosable.ExitCode, unchoosable.Message));
        Assert.Empty(unserved.Ran);
        Assert.Empty(cannot.Ran);
        Assert.Empty(cannot.Listings);
        Assert.Equal((LegVerdict.Failed, $"{Unserved}: it takes no tests by name"), (none.Entry.Verdict, none.Entry.Detail));
        Assert.Equal((LegVerdict.Failed, $"{Cannot}: it takes no tests by name"), (unchosen.Entry.Verdict, unchosen.Entry.Detail));
        Assert.Equal("ran none of its tests: nothing found which of its units hold those it was asked to run", unchosen.Entry.Affected!.Describe());
    }

    /// <summary>
    /// Tests named are refused before the build beside a filter, a work item's ask, red tests to run again, what the run's
    /// work items kept or a proof of shards - each of which chooses otherwise - and so are names this build cannot read.
    /// </summary>
    [Fact]
    public void TestsNamed_AreRefusedBesideWhatElseChooses_AndWhereTheyCannotBeRead()
    {
        using var kit = new Kit(Units(("A", 1))) { Named = new NamedTestsAsk(["A.1"]), Filters = ["A"] };

        string Refused(ShardSplit? split = null) => Assert.Throws<HarnessException>(() => kit.Check(split)).Message;

        var filtered = Refused();

        kit.Filters = [];
        kit.Affected = Ask(Reached("A"));

        var asked = Refused();

        kit.Affected = null;
        kit.Again = Again("A.1");

        var again = Refused();

        kit.Again = null;
        kit.Kept = new AffectedTogether(["A"], [], null);

        var kept = Refused();

        kit.Kept = null;

        var proved = Refused(new ShardSplit(2, Proves: true));

        kit.Named = new NamedTestsAsk([" "]);

        var blank = Refused();

        kit.Named = new NamedTestsAsk([]);

        var empty = Refused();

        kit.Named = new NamedTestsAsk(["A.1"]) { Schema = 2 };

        var later = Refused();

        static string Beside(string option)
            => $"Leg 'win-msvc-release' is given tests to run by name (--tests) and {option} beside them, so nothing was run: the leg runs the units that hold the tests named, and nothing else chooses among them. Give one or the other.";
        const string Unread = "Leg 'win-msvc-release' is given tests to run by name this build cannot read, so nothing was run: ";
        Assert.Equal(
            [Beside("--filter"), Beside("--affected-ask"), Beside("--again"), Beside("--together"), Beside("--prove-shards"), $"{Unread}it names a test by nothing.", $"{Unread}it names no test.", $"{Unread}its schema is 2, and this build reads 1."],
            [filtered, asked, again, kept, proved, blank, empty, later]);
    }

    /// <summary>
    /// A leg asked for its listing lists its tests once, on its own build, as its command runs them, runs none, and keeps
    /// each unit listed on its line with the names its tests are listed by - what a call may name to run.
    /// </summary>
    [Fact]
    public async Task ALegAskedForItsListing_ListsItsTestsOnItsOwnBuild_AndRunsNone()
    {
        using var kit = new Kit(Units(("A", 2), ("B", 1))) { ListTests = true };

        kit.Check(null);

        var result = await kit.RunAsync(split: null);

        Assert.Empty(kit.Ran);
        Assert.Single(kit.Listings);
        Assert.Equal(
            (LegVerdict.SkippedNotSelected, "it was asked for its listing, and ran none of its tests: its runner lists 2 unit(s)"),
            (result.Entry.Verdict, result.Entry.Detail));
        Assert.Equal([("A", "A.1|A.2"), ("B", "B.1")], result.Entry.Listed!.Select(unit => (unit.Name, string.Join('|', unit.Tests))));
        Assert.Null(result.Entry.Affected);
    }

    /// <summary>
    /// The one shard a job asks for alone, that holds none of the units holding the tests a call named or the red tests it
    /// runs again, runs no test and is skipped-not-selected, saying what chose the units: a job of a matrix whose shard got
    /// none of them was asked nothing, and fails nothing.
    /// </summary>
    [Fact]
    public async Task AShardAJobAsksForAlone_ThatHoldsNoneOfTheTestsNamedOrRunAgain_IsNotSelected()
    {
        using var named = new Kit(Units(("A", 1), ("B", 1), ("C", 1))) { Named = new NamedTestsAsk(["A.1"]) };
        using var again = new Kit(Units(("A", 1), ("B", 1), ("C", 1))) { Again = Again("A.1") };

        var past = await named.RunAsync(new ShardSplit(2, 2));
        var pastAgain = await again.RunAsync(new ShardSplit(2, 2));

        Assert.Equal(
            (LegVerdict.SkippedNotSelected, "shard 2 of 2 holds none of the 1 unit(s) that hold the tests it was asked to run, which are dealt to 1 shard(s) at most"),
            (past.Entry.Verdict, past.Entry.Detail));
        Assert.Equal(
            (LegVerdict.SkippedNotSelected, "shard 2 of 2 holds none of the 1 unit(s) that hold the red tests it was asked to run again, which are dealt to 1 shard(s) at most"),
            (pastAgain.Entry.Verdict, pastAgain.Entry.Detail));
        Assert.Empty(named.Ran);
        Assert.Empty(again.Ran);
    }

    /// <summary>
    /// A leg asked for tests by name, or for its listing, whose listing failed - its runner stopped as it listed - ran none of
    /// what it was asked, and fails, saying why: never skipped as a leg nobody chose, never a success; its line keeps no red
    /// test, for none ran, and no listing.
    /// </summary>
    [Fact]
    public async Task TestsNamedOrAListing_WhereTheListingFailed_FailTheLeg_RunningNone()
    {
        using var named = new Kit(Units(("A", 1), ("B", 1))) { Named = new NamedTestsAsk(["A.1"]), Stalls = name => name == "list" };
        using var listing = new Kit(Units(("A", 1), ("B", 1))) { ListTests = true, Stalls = name => name == "list" };

        var ran = await named.RunAsync(split: null);
        var listed = await listing.RunAsync(split: null);

        const string Stopped = "test.list hung: no output for 1s, as it listed the leg's tests. No test was run.";
        Assert.Empty(named.Ran);
        Assert.Empty(listing.Ran);
        Assert.Equal(
            (LegVerdict.Failed, $"a runner of the test's own could not list its tests to find those it was asked to run: {Stopped}"),
            (ran.Entry.Verdict, ran.Entry.Detail));
        Assert.Equal(
            (LegVerdict.Failed, $"a runner of the test's own could not list its tests: {Stopped}"),
            (listed.Entry.Verdict, listed.Entry.Detail));
        Assert.Equal((true, 0, (LegRed?)null, (IReadOnlyList<LegAgainTest>?)null), (ran.Entry.Affected!.Asked, ran.Entry.Affected.Units.Count, ran.Entry.Red, ran.Entry.Asked));
        Assert.Equal(((IReadOnlyList<LegListedUnit>?)null, (LegRed?)null), (listed.Entry.Listed, listed.Entry.Red));
        Assert.Equal(
            [(HarnessExit.CommandFailed, true), (HarnessExit.CommandFailed, true)],
            new[] { ran, listed }.Select(result => (Verdicts.Describe(result.Entry.Verdict).ExitCode, Verdicts.Describe(result.Entry.Verdict).IsFailure)));
    }

    /// <summary>
    /// A leg no one strategy serves has no listing to give, nor one whose runner cannot be given a choice of its tests: each is
    /// refused before the build, and, where that was not asked, lists nothing after it and fails, saying why. A listing is
    /// refused beside anything that chooses among the leg's tests or splits them.
    /// </summary>
    [Fact]
    public async Task ALegWithNoListingToGive_IsRefused_AndAListingBesideAChoiceOrShards()
    {
        using var unserved = new Kit(Units(("A", 1))) { ListTests = true, Served = false };
        using var kit = new Kit(Units(("A", 1))) { ListTests = true, Filters = ["A"] };

        var refused = Assert.Throws<HarnessException>(() => unserved.Check(null, []));
        var none = await unserved.RunAsync(split: null);

        string Refused(ShardSplit? split = null) => Assert.Throws<HarnessException>(() => kit.Check(split)).Message;

        var filtered = Refused();

        kit.Filters = [];
        kit.Affected = Ask(Reached("A"));

        var asked = Refused();

        kit.Affected = null;
        kit.Again = Again("A.1");

        var again = Refused();

        kit.Again = null;
        kit.Named = new NamedTestsAsk(["A.1"]);

        var named = Refused();

        kit.Named = null;
        kit.Kept = new AffectedTogether(["A"], [], null);

        var kept = Refused();

        kit.Kept = null;

        var split = Refused(new ShardSplit(2));

        const string Unserved = "no shard strategy of this build lists what 'suite' runs, so nothing finds a test by its name";
        Assert.Equal(
            (HarnessExit.UsageError, $"Leg 'win-msvc-release' is asked to list its tests (--list-tests), so nothing was run: {Unserved}; it has no listing to give, takes no tests by name, and runs whole."),
            (refused.ExitCode, refused.Message));
        Assert.Empty(unserved.Ran);
        Assert.Equal((LegVerdict.Failed, $"{Unserved}: it has no listing to give", (object?)null), (none.Entry.Verdict, none.Entry.Detail, (object?)none.Entry.Listed));

        static string Beside(string option)
            => $"Leg 'win-msvc-release' is asked to list its tests (--list-tests) and {option} beside it, so nothing was run: a listing runs none of its tests, and nothing chooses among them or splits them. Give one or the other.";
        Assert.Equal(
            [Beside("--filter"), Beside("--affected-ask"), Beside("--again"), Beside("--tests"), Beside("--together"), Beside("--shards")],
            [filtered, asked, again, named, kept, split]);
    }

    /// <summary>The red tests of the names given, as a run of a leg of the kit's reports them: by their names alone.</summary>
    private static AgainAsk Again(params string[] names) => new([.. names.Select(name => new LegRedTest(name))]);

    /// <summary>
    /// A work item's ask that selects nothing - its changes reach no test, and no unit is named for it -
    /// lists nothing and runs none of the leg's tests, wherever the test service is asked: its line says so, and the leg is
    /// not selected.
    /// </summary>
    [Fact]
    public async Task AnAskThatSelectsNothing_ListsNothing_AndRunsNoneOfTheLegsTests()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1))) { Affected = Ask() };

        var result = await kit.RunAsync(split: null);

        Assert.Equal((LegVerdict.SkippedNotSelected, AffectedAsk.SelectsNone), (result.Entry.Verdict, result.Entry.Detail));
        Assert.Empty(kit.Listings);
        Assert.Empty(kit.Ran);
        Assert.True(result.Entry.Affected!.ReachedNothing);
        Assert.Equal($"{AffectedAsk.SelectsNone}: nothing of it was listed, and none of its tests runs", result.Entry.Affected.Describe());
    }

    /// <summary>
    /// A leg given what the run's work items kept on it runs each unit kept, found by its name in what its runner lists of
    /// its build, and each name given every leg found in that same listing as it is written - all dealt as a shard of them
    /// is, never given as the runner's filter; a unit kept that its runner lists no more ran nowhere, and so did a name
    /// given every leg that the listing holds no unit and no test of, which its line says. A leg whose kept units its runner
    /// lists none of, and that is given no name, runs no test and is not selected.
    /// </summary>
    [Fact]
    public async Task ALegGivenWhatTheItemsKept_RunsEachUnitFoundByItsName_AsAShardOfThem_NeverAsItsFilter()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 2), ("C", 1))) { Kept = new AffectedTogether(["B", "Z"], ["C", "C*"], null) };
        using var none = new Kit(Units(("A", 1))) { Kept = new AffectedTogether(["Z"], [], null) };

        var result = await kit.RunAsync(split: null);
        var gone = await none.RunAsync(split: null);

        Assert.Equal((LegVerdict.Passed, string.Empty), (result.Entry.Verdict, result.Entry.Detail));
        Assert.Equal(["s1of1: B.1 B.2 C.1"], kit.Ran);
        Assert.DoesNotContain("--only", kit.Commands.Single(command => command.Process == "s1of1").Arguments);
        Assert.Equal([("B", AffectedSources.Kept), ("C", AffectedSources.Named)], result.Entry.Affected!.Units.Select(unit => (unit.Name, unit.Source)));
        Assert.Equal(["Z"], result.Entry.Affected.Gone);
        Assert.True(result.Entry.Affected.ByItems);
        Assert.Equal(
            "the run's work items kept 2 of its 3 unit(s), 1 of them named for it, running 3 of its 4 test(s); it lists no unit and no test named 'C*', named for it, and a name is taken only as its listing names it; "
                + "the run's work items kept 'Z', which its runner lists no more: it ran nowhere here",
            result.Entry.Affected.Describe());
        Assert.Empty(Assert.Single(kit.Listings).Skip(1).SkipLast(1));

        Assert.Equal(
            (LegVerdict.SkippedNotSelected, "its runner lists none of the units the run's work items kept on it now, nor any of the names every leg is given"),
            (gone.Entry.Verdict, gone.Entry.Detail));
        Assert.Empty(none.Ran);
    }

    /// <summary>
    /// A leg given filters as a person wrote them in the flow configuration - beside what the run's work items kept on it,
    /// or beside what the changes chose - lists its tests a second time under them, given to its runner as
    /// written, and runs every unit its runner lists so beside the rest, as a shard of them is, never under the filter: one
    /// its runner lists only where a filter names it is joined to its listing so, and its line says how many units the
    /// filters chose, keeping the filters with what it chose, as the choice made them.
    /// </summary>
    [Fact]
    public async Task ALegGivenAPersonsFilter_ListsUnderItAsWritten_AndRunsWhatItsRunnerListsSo_BesideTheRest()
    {
        using var kept = new Kit(Units(("A", 1), ("B", 1), ("H", 1))) { Kept = new AffectedTogether(["A"], [], null) { Filters = ["H"] } };
        using var changed = new Kit(Units(("A", 1), ("B", 1), ("H", 1))) { Affected = Ask(Reached("A")) with { Filters = ["H"] } };

        kept.Strategy.OnlyNamed = new HashSet<string>(["H"], StringComparer.Ordinal);
        changed.Strategy.OnlyNamed = kept.Strategy.OnlyNamed;

        var together = await kept.RunAsync(split: null);
        var chosen = await changed.RunAsync(split: null);

        Assert.Equal((LegVerdict.Passed, string.Empty), (together.Entry.Verdict, together.Entry.Detail));
        Assert.Equal(["s1of1: A.1 H.1"], kept.Ran);
        Assert.Equal([("A", AffectedSources.Kept), ("H", AffectedSources.Filter)], together.Entry.Affected!.Units.Select(unit => (unit.Name, unit.Source)));
        Assert.Equal("the run's work items kept 2 of its 3 unit(s), 1 of them listed under a filter as a person wrote it, running 2 of its 3 test(s)", together.Entry.Affected.Describe());
        Assert.Equal(["H"], together.Entry.Affected.Filters);
        Assert.Null(together.Entry.Affected.Problem());
        Assert.Equal(2, kept.Listings.Count);
        Assert.Empty(kept.Listings[0].Skip(1).SkipLast(1));
        Assert.Equal(["--only", "H"], kept.Listings[1].Skip(1).SkipLast(1));
        Assert.DoesNotContain("--only", kept.Commands.Single(command => command.Process == "s1of1").Arguments);

        Assert.Equal((LegVerdict.Passed, string.Empty), (chosen.Entry.Verdict, chosen.Entry.Detail));
        Assert.Equal(["s1of1: A.1 H.1"], changed.Ran);
        Assert.Equal([("A", AffectedSources.Changes), ("H", AffectedSources.Filter)], chosen.Entry.Affected!.Units.Select(unit => (unit.Name, unit.Source)));
        Assert.Equal("its changes chose 2 of its 3 unit(s), 1 of them listed under a filter as a person wrote it, running 2 of its 3 test(s)", chosen.Entry.Affected.Describe());
        Assert.Equal(["H"], chosen.Entry.Affected.Filters);
        Assert.Null(chosen.Entry.Affected.Problem());
        Assert.Equal(["--only", "H"], changed.Listings[1].Skip(1).SkipLast(1));
        Assert.DoesNotContain("--only", changed.Commands.Single(command => command.Process == "s1of1").Arguments);
    }

    /// <summary>
    /// A leg given the names its test step's expression read - an agent's - finds each in what its runner lists after its
    /// build and runs what it holds as a shard of them, never under a filter; its line says they are its step's, and a leg
    /// whose listing holds none of them runs no test and is not selected, saying so.
    /// </summary>
    [Fact]
    public async Task ALegGivenTheNamesItsStepRead_FindsEachInItsListing_AndOneHoldingNoneIsNotSelected()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1))) { Kept = AffectedTogether.Given(["B", "Z"], []) };
        using var none = new Kit(Units(("A", 1))) { Kept = AffectedTogether.Given(["Z"], []) };

        var result = await kit.RunAsync(split: null);
        var gone = await none.RunAsync(split: null);

        Assert.Equal((LegVerdict.Passed, string.Empty), (result.Entry.Verdict, result.Entry.Detail));
        Assert.Equal(["s1of1: B.1"], kit.Ran);
        Assert.DoesNotContain("--only", kit.Commands.Single(command => command.Process == "s1of1").Arguments);
        Assert.Equal((true, false), (result.Entry.Affected!.Given, result.Entry.Affected.ByItems));
        Assert.Equal(
            "the names its step gave chose 1 of its 2 unit(s), running 1 of its 2 test(s); it lists no unit and no test named 'Z', named for it, and a name is taken only as its listing names it",
            result.Entry.Affected.Describe());
        Assert.Single(kit.Listings);
        Assert.Equal((LegVerdict.SkippedNotSelected, "its runner lists none of the names its step gave"), (gone.Entry.Verdict, gone.Entry.Detail));
        Assert.Empty(none.Ran);
    }

    /// <summary>
    /// A leg given what the run's work items kept on it whose runner has no exact way to be given a choice of its tests runs
    /// whole as written, saying why, and lists nothing: what was kept is never given it as its filter.
    /// </summary>
    [Fact]
    public async Task ALegGivenWhatTheItemsKept_WhoseRunnerCannotBeGivenAChoice_RunsWhole_SayingWhy()
    {
        using var kit = new Kit(Units(("A", 1), ("B", 1))) { Kept = new AffectedTogether(["B"], [], null) };

        kit.Strategy.Cannot = "it takes no list of its tests";

        var result = await kit.RunAsync(split: null);

        Assert.Equal(LegVerdict.Passed, result.Entry.Verdict);
        Assert.Equal(["test: A.1 B.1"], kit.Ran);
        Assert.Empty(kit.Listings);
        Assert.Equal(
            "ran whole for the run's work items: runner: a runner of the test's own cannot be given a choice of its tests: it takes no list of its tests",
            result.Entry.Affected!.Describe());
    }

    /// <summary>
    /// What the run's work items kept on a leg is refused beside a filter or an ask, for the units every leg is given are
    /// in it, and beside a proof of shards, which holds them to the whole command: nothing is run.
    /// </summary>
    [Fact]
    public void WhatTheItemsKept_IsRefusedBesideAFilterAnAskOrAProofOfShards()
    {
        using var kit = new Kit(Units(("A", 1))) { Kept = new AffectedTogether(["A"], [], null), Filters = ["A"] };

        var filtered = Assert.Throws<HarnessException>(() => kit.Check(null));

        kit.Filters = [];
        kit.Affected = Ask(Reached("A"));

        var asked = Assert.Throws<HarnessException>(() => kit.Check(null));

        kit.Affected = null;

        var proved = Assert.Throws<HarnessException>(() => kit.Check(new ShardSplit(2, Proves: true)));

        Assert.Equal(
            (HarnessExit.UsageError, "Leg 'win-msvc-release' is given what the run's work items kept on it (--together) and --filter beside it, so nothing was run: the leg runs what they kept, and the units every leg is given are in it. Give one or the other."),
            (filtered.ExitCode, filtered.Message));
        Assert.Equal(
            (HarnessExit.UsageError, "Leg 'win-msvc-release' is given what the run's work items kept on it (--together) and --affected-ask beside it, so nothing was run: the leg runs what they kept, and the units every leg is given are in it. Give one or the other."),
            (asked.ExitCode, asked.Message));
        Assert.Equal(
            (HarnessExit.UsageError, "Leg 'win-msvc-release' is given what the run's work items kept on it and --prove-shards, so nothing was run: --prove-shards holds a leg's shards to what its whole command runs, and the leg runs what they kept. Give one or the other."),
            (proved.ExitCode, proved.Message));
    }

    /// <summary>An item's ask of the tests named, each of the leg's runner's framework unless another is given.</summary>
    private static AffectedAsk Ask(params AffectedReach[] reached) => new("item-1", "cart", [], AffectedAnswer.None with { Tests = [.. reached] });

    /// <summary><paramref name="ask"/>, its graph knowing besides a test of each unit <paramref name="units"/> names, which no change reaches.</summary>
    private static AffectedAsk Knowing(AffectedAsk ask, params string[] units)
        => ask with { Answer = ask.Answer with { Known = [.. units.Select(unit => Reached(unit).Test)] } };

    /// <summary>A test of the name given, which a unit of that name holds, as a change reaches it.</summary>
    private static AffectedReach Reached(string name, string framework = CodeTestFrameworks.XUnit)
        => new(new AffectedTest($"t:{name}", name, $"tests/{name}.cs", 1, 1, [framework]) { Name = name }, [new ChangeAsked("src/One.cs")], []);

    private static List<TestUnit> Units(params (string Name, int Tests)[] units)
        => [.. units.Select(unit => new TestUnit(unit.Name, [.. Enumerable.Range(1, unit.Tests).Select(test => new ListedTest($"{unit.Name}.{test}", $"{test}") { Alone = $"{test}" })]))];

    /// <summary>
    /// A leg whose runner is a double: it is asked for its listing and given units by a strategy of the test's own, and each
    /// of its processes writes the report the test says.
    /// </summary>
    private sealed class Kit : IProcessRunner, IDisposable
    {
        private readonly TempDirectory _temp = new();
        private readonly Lock _gate = new();
        private int _running;
        private int _meeting;
        private TaskCompletionSource? _met;

        /// <summary>The slots held as the processes <see cref="Meet"/> waits for met, read in the one moment they all run.</summary>
        private int _slotsMet;

        /// <summary>How many of the processes that met have gone past the meeting.</summary>
        private int _pastTheMeeting;

        public Kit(IReadOnlyList<TestUnit> units)
        {
            Strategy = new Splitting(units);
            Lists = units;
            _temp.WriteFile(Fixture, "fixture");
        }

        /// <summary>The units its runner lists.</summary>
        public IReadOnlyList<TestUnit> Lists { get; }

        public Splitting Strategy { get; }

        public HarnessFactory Harness { get; } = new();

        public string Tree => _temp.Path;

        public string Records => _temp.Combine(".harness-config", "runs", "20260916-100000-0a1b2c3d");

        public string Program { get; set; } = Splitting.Program;

        /// <summary>What a leg inside an isolation is given to leave out.</summary>
        public IReadOnlyList<string> OwnIsolation { get; init; } = [];

        /// <summary>Its invocation's args.</summary>
        public IReadOnlyList<string> Args { get; set; } = ["{resultsDir}"];

        /// <summary>Each process of the tests, as it started: its name, and the arguments it was started with.</summary>
        public List<(string Process, IReadOnlyList<string> Arguments)> Commands { get; } = [];

        /// <summary>The turns its shards take; none where any number may run at once.</summary>
        public ShardTurns? Turns { get; set; }

        /// <summary>How its machine's memory holds back a shard beside another; it holds none back where none is given.</summary>
        public UnitMemory? Memory { get; set; }

        /// <summary>What says when each process starts: it moves only as the test moves it.</summary>
        public ManualClock Clock { get; } = new();

        public Func<string, int> Exits { get; set; } = _ => 0;

        /// <summary>
        /// Which process says nothing more once it has said its lines - the listing as <c>list</c> - so the silence bound stops
        /// it, the one bound a phase of tests is held to, which the Kit's configuration then sets at one second, and which
        /// stops it once it has been quiet that long (<see cref="StallAsync"/>); none, and no bound, where null.
        /// </summary>
        public Func<string, bool>? Stalls { get; set; }

        public Func<string, TimeSpan> Takes { get; set; } = _ => TimeSpan.FromSeconds(4);

        public Func<string, IReadOnlyList<string>> Lines { get; set; } = _ => [];

        public Func<string, IReadOnlyList<string>, IEnumerable<string>> Reports { get; set; } = (_, tests) => tests;

        public Func<string, string?> Times { get; set; } = _ => "0.5";

        /// <summary>Which tests its reports say were skipped.</summary>
        public Func<string, bool> Skips { get; set; } = _ => false;

        /// <summary>Which tests its reports say failed.</summary>
        public Func<string, bool> Fails { get; set; } = _ => false;

        /// <summary>Which processes say how many tests they ran.</summary>
        public Func<string, bool> Counts { get; set; } = _ => true;

        /// <summary>What says how many tests a process ran: the leg's count pattern, by default the line its runner prints.</summary>
        public string CountPattern { get; set; } = @"ran (\d+) tests";

        /// <summary>Which processes print what the success pattern matches.</summary>
        public Func<string, bool> Says { get; set; } = _ => true;

        public Func<string, string?> Written { get; set; } = report => report;

        /// <summary>
        /// The source file every test is in, where its processes write jest's report of them, which says the file was
        /// loaded beside its tests, in place of a JUnit one; none where they write JUnit's.
        /// </summary>
        public string? JestSource { get; set; }

        /// <summary>Whether jest's report says its one source file failed of itself, none of its tests failing: it could not load, or a hook threw.</summary>
        public bool JestFileFails { get; set; }

        /// <summary>
        /// Whether its runner also merges each process's report into <c>merged</c> under its results directory, as
        /// <c>dotnet test</c> does where two or more applications left one (the 11.0.100 SDK): the merge repeats them.
        /// </summary>
        public bool Merges { get; set; }

        /// <summary>Why a pass of the leg's tests would prove nothing of its tree, as its build says; none where it would.</summary>
        public string? Unproved { get; set; }

        /// <summary>What a work item's changes affect, where its leg is given their ask; none where it runs what its filters choose.</summary>
        public AffectedAsk? Affected { get; set; }

        /// <summary>The red tests its leg runs again; none where it runs what its filters choose.</summary>
        public AgainAsk? Again { get; set; }

        /// <summary>The tests its leg is given to run by name; none where it runs what its filters choose.</summary>
        public NamedTestsAsk? Named { get; set; }

        /// <summary>Whether its leg is asked for its listing, running none of its tests.</summary>
        public bool ListTests { get; set; }

        /// <summary>Whether its run asks its line to keep how each test came out, as a work item's own run does.</summary>
        public bool EachTest { get; set; }

        /// <summary>What its invocation names as its results; none where it names none.</summary>
        public List<string>? Results { get; set; }

        /// <summary>What the run's work items kept on its leg, where a step that runs them together gives it that; none otherwise.</summary>
        public AffectedTogether? Kept { get; set; }

        /// <summary>The filter units its leg is given.</summary>
        public IReadOnlyList<string> Filters { get; set; } = [];

        /// <summary>The option its runner is given a filter by; none where its settings declare none.</summary>
        public string? FilterArg { get; set; } = "--only";

        /// <summary>The tests its leg leaves out.</summary>
        public IReadOnlyList<string> Excludes { get; set; } = [];

        /// <summary>Whether its leg runs in a host's copy of its tree, which leaves out what its settings' remoteExcludes say.</summary>
        public bool InCopy { get; set; }

        /// <summary>What its settings leave out of a host's copy.</summary>
        public IReadOnlyList<string> RemoteExcludes { get; set; } = [];

        /// <summary>Whether its strategy is one of the build's; none serves its runner where it is not.</summary>
        public bool Served { get; set; } = true;

        /// <summary>The build's other strategies, beside its own.</summary>
        public IReadOnlyList<ITestShardStrategy> Others { get; set; } = [];

        /// <summary>What a work item's changes chose of its leg's tests, as each was kept before any of them ran.</summary>
        public List<AffectedLeg> Chosen { get; } = [];

        /// <summary>The arguments each listing of its tests was started with, in order.</summary>
        public List<IReadOnlyList<string>> Listings { get; } = [];

        public Func<string, Exception?> Throws { get; set; } = _ => null;

        public Func<string, bool> WaitsForItsEnd { get; set; } = _ => false;

        /// <summary>Done as each process starts, and as the listing does.</summary>
        public Action<string> During { get; set; } = _ => { };

        /// <summary>Done as the last of as many processes as <see cref="Meet"/> says arrives, every other of them running.</summary>
        public Action AsTheyMeet { get; set; } = () => { };

        /// <summary>Done once as many processes run beside each other as <see cref="Meet"/> says.</summary>
        public Action Together { get; set; } = () => { };

        public Func<UnitAdmission, CancellationToken, Task<Admission?>> Admit { get; set; } = (_, _) => Task.FromResult<Admission?>(null);

        /// <summary>How the machine that dispatched it lets its shards run; it is not asked where none is given.</summary>
        public Func<int, CancellationToken, Task<ShardGrant>>? Grant { get; set; }

        public IReadOnlyList<string> Listed { get; set; } = [];

        public IReadOnlyList<string> ListedErrors { get; set; } = [];

        public ProcessRequest? ListedIn { get; private set; }

        public int Started { get; private set; }

        /// <summary>Each process of the tests, in the order they started: its name, and what it was given.</summary>
        public List<string> Ran { get; } = [];

        /// <summary>How many of them ran, itself among them, as each ended.</summary>
        public List<int> Beside { get; } = [];

        /// <summary>The cores each was given.</summary>
        public List<int> Cores { get; } = [];

        /// <summary>The record of the slot each was told it runs under; <c>none</c> where it was told nothing.</summary>
        public List<string?> Under { get; } = [];

        public int Peak { get; private set; }

        public List<UnitAdmission> Asked { get; } = [];

        public int Slots { get; private set; }

        public int SlotsAtListing { get; private set; }

        /// <summary>
        /// How many slots were held as each process ran with as many beside it as it waits for: for those that met, as they met,
        /// read once under the kit's lock as the last of them arrives - no one of them yet past the meeting, so none has given
        /// its slot back; for one that met none, as it started.
        /// </summary>
        public List<int> SlotsBeside { get; } = [];

        /// <summary>Has each process wait for <paramref name="together"/> of them to run, so how many do is no accident of timing.</summary>
        public void Meet(int together)
        {
            _meeting = together;
            _met = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public Task<TestLegResult> RunAsync(ShardSplit? split, CancellationToken? cancellationToken = null)
            => Service(Served ? [Strategy, .. Others] : []).RunAsync(Config, Request(split), cancellationToken ?? TestContext.Current.CancellationToken);

        public void Check(ShardSplit? split) => Service([Strategy]).Check(Config, Request(split));

        public void Check(ShardSplit? split, IReadOnlyList<ITestShardStrategy>? strategies) => Service(strategies).Check(Config, Request(split));

        /// <summary>Takes a unit, counting the slot it holds until it is given back.</summary>
        public Task<Admission?> Admitted(UnitAdmission unit, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                Asked.Add(unit);
                Slots++;
            }

            var queue = new MachineDispatchQueue(Harness.FileSystem, Harness.Output, Harness.Identity, _temp.Combine("queue", $"{Guid.NewGuid():N}.json"));
            var place = queue.Ask("run", "test", unit.Unit, "local", Tree, null, 1, @class: unit.Class);

            return Task.FromResult<Admission?>(Admission.Taken(place, new AdmissionFact(true, 0, Record: "the record of its slot"), TimeProvider.System, () =>
            {
                lock (_gate)
                {
                    Slots--;
                }
            }));
        }

        public static Task<Admission?> Refused(string why) => Task.FromResult<Admission?>(Admission.Refused(new AdmissionFact(false, 0), why));

        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            Started++;

            if (request.Arguments[^1] == Splitting.ListOption)
            {
                Listings.Add(request.Arguments);
                (ListedIn, SlotsAtListing) = (request, Slots);
                During("list");

                foreach (var line in Listed)
                {
                    request.OnOutputLine?.Invoke(line);
                }

                foreach (var line in ListedErrors)
                {
                    request.OnErrorLine?.Invoke(line);
                }

                await StallAsync("list", cancellationToken);

                return new ProcessResult(0, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false);
            }

            var results = request.Arguments[0];
            var process = Path.GetFileName(results);
            var skipped = Splitting.Skipped(request.Arguments);

            // The whole command, and the leg's tests as written, run every test; a shard, those of the file it is given: but
            // those its --skip names, by a test's name or its unit's, inside a unit given as anywhere else.
            IReadOnlyList<string> tests =
            [
                .. (process is "whole" or "test" ? Strategy.Everything : await File.ReadAllLinesAsync(request.Arguments[^1], cancellationToken))
                    .Where(test => !Splitting.Skips(skipped, test)),
            ];

            bool meets;

            lock (_gate)
            {
                Ran.Add($"{process}: {string.Join(' ', tests)}");
                Commands.Add((process, request.Arguments));
                Cores.Add(int.Parse(request.Environment["CORES"]!, System.Globalization.CultureInfo.InvariantCulture));
                Under.Add(request.Environment.TryGetValue(LegAdmission.ProcessSlotVariable, out var slot) ? slot : "none");
                Peak = Math.Max(Peak, ++_running);
                meets = _met is { Task.IsCompleted: false };

                if (!meets)
                {
                    SlotsBeside.Add(Slots);
                }
                else if (_running == _meeting)
                {
                    AsTheyMeet();
                    _slotsMet = Slots;
                    _met!.TrySetResult();
                }
            }

            try
            {
                // Those that run beside others wait until as many as should are here; one that runs after they met waits for
                // none. One stopped as it waits ran beside them too, and is counted as it ends, as every other is.
                if (meets)
                {
                    await _met!.Task.WaitAsync(cancellationToken);

                    bool together;

                    lock (_gate)
                    {
                        SlotsBeside.Add(_slotsMet);
                        together = ++_pastTheMeeting == _meeting;
                    }

                    if (together)
                    {
                        Together();
                    }
                }

                During(process);

                if (Throws(process) is { } thrown)
                {
                    throw thrown;
                }

                if (WaitsForItsEnd(process))
                {
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                }

                foreach (var line in (IEnumerable<string>)[Says(process) ? "suite output" : "nothing the pattern matches", .. Lines(process)])
                {
                    request.OnOutputLine?.Invoke(line);
                }

                var reported = Reports(process, tests).ToList();

                if (Program == Splitting.Program && Counts(process))
                {
                    request.OnOutputLine?.Invoke($"ran {reported.Count} tests");
                }

                var cases = reported.Select(test => $"<testcase name=\"{System.Security.SecurityElement.Escape(test)}\"{(Times(test) is { } time ? $" time=\"{time}\"" : string.Empty)}{(Skips(test) ? "><skipped/></testcase>" : Fails(test) ? "><failure message=\"broke\"/></testcase>" : "/>")}\n");

                var written = JestSource is { } source
                    ? new JsonObject { ["testResults"] = new JsonArray(JestFile(source, reported)) }.ToJsonString()
                    : $"<testsuites>\n<testsuite name=\"all\">\n{string.Concat(cases)}</testsuite>\n</testsuites>\n";

                if (Written(written) is { } report)
                {
                    var name = JestSource is null ? "report.xml" : "report.json";

                    await File.WriteAllTextAsync(Path.Combine(results, name), report, cancellationToken);

                    if (Merges)
                    {
                        Directory.CreateDirectory(Path.Combine(results, "merged"));
                        await File.WriteAllTextAsync(Path.Combine(results, "merged", $"merged-{name}"), report, cancellationToken);
                    }
                }

                await StallAsync(process, cancellationToken);

                return new ProcessResult(Exits(process), string.Empty, string.Empty, Takes(process), TimedOut: false);
            }
            finally
            {
                lock (_gate)
                {
                    Beside.Add(_running);
                    _running--;
                }
            }
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);

        /// <summary>
        /// Where <paramref name="process"/> stalls (<see cref="Stalls"/>), says nothing more until the silence bound stops it -
        /// what it wrote kept - as a child that goes quiet does: the bound is read as fired only where its own source is
        /// cancelled, never of a cancellation nobody gave, so a stall is made by the bound itself (a second at most, the
        /// least it can be), as in <see cref="PhaseRunnerTests.AStallBound_StopsAPhaseThatGoesQuiet"/>.
        /// </summary>
        private async Task StallAsync(string process, CancellationToken cancellationToken)
        {
            if (Stalls?.Invoke(process) == true)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
        }

        /// <summary>The one source file of jest's report its processes write, holding <paramref name="reported"/>: failed of itself where <see cref="JestFileFails"/> says so.</summary>
        private JsonObject JestFile(string source, IReadOnlyList<string> reported)
        {
            var file = new JsonObject
            {
                ["name"] = source,
                ["startTime"] = 0,
                ["endTime"] = 1000,
                ["assertionResults"] = new JsonArray([.. reported.Select(test => (JsonNode)new JsonObject { ["fullName"] = test, ["status"] = Skips(test) ? "pending" : "passed", ["duration"] = 100 })]),
            };

            if (JestFileFails)
            {
                file["status"] = "failed";
            }

            return file;
        }

        public void Dispose() => _temp.Dispose();

        /// <summary>The configuration its runs are under: no process sampled, and a silence bound of one second where a process stalls.</summary>
        private HarnessConfig Config => new()
        {
            Defaults = new HarnessDefaults { StallSeconds = Stalls is null ? 0 : 1, ProcessSampleSeconds = 0, TestCores = 6 },
        };

        private TestService Service(IReadOnlyList<ITestShardStrategy>? strategies)
            => new(
                new PhaseRunner(this, Harness.FileSystem, Harness.Output),
                new InputFingerprint(Harness.FileSystem, Harness.Platform, Harness.Output),
                new ProcessSampler(new QuietProcessTable(), Harness.Platform, Harness.Output),
                Harness.FileSystem,
                Harness.GitClient,
                Harness.Output,
                strategies,
                Clock);

        private TestRequest Request(ShardSplit? split) => new()
        {
            Leg = Leg,
            TreeRoot = Tree,
            BuildDirectory = _temp.Combine("build", "x86_64-msvc-release"),
            RunDirectory = Records,
            LegSettings = new LegConfig
            {
                Os = PlatformNames.Windows,
                Processor = PlatformNames.X64,
                Config = "release",
                Test = new TestConfig
                {
                    All = new TestInvocation
                    {
                        Runner = Program,
                        FilterArg = FilterArg,
                        ExcludeArg = "--skip",
                        Args = [.. Args],
                        CoresEnv = ["CORES"],
                        Env = new EnvironmentVariables { ["FROM"] = "the leg" },
                        SuccessPattern = "suite output",
                        CountPattern = CountPattern,
                        RemoteExcludes = [.. RemoteExcludes],
                        OwnIsolation = [.. OwnIsolation],
                        Results = Results,
                    },
                },
            },
            PlatformKey = PlatformNames.Windows,
            Inputs = [Fixture],
            LegEnvironment = new LegEnvironment(new Dictionary<string, string> { ["FROM"] = "from the host", ["OF_THE_HOST"] = "the host" }, []),
            Split = split,
            Affected = Affected,
            Again = Again,
            Tests = Named,
            ListTests = ListTests,
            EachTest = EachTest,
            Together = Kept,
            Filters = Filters,
            Excludes = Excludes,
            InCopy = InCopy,
            Chose = Chosen.Add,
            Turns = Turns,
            GrantShards = Grant,
            AdmitUnit = Admit,
            Memory = Memory,
            Unproved = Unproved,
        };
    }

    /// <summary>A strategy of the test's own: units it is given, listed once its runner has answered, and given back in a file.</summary>
    private sealed class Splitting(IReadOnlyList<TestUnit> units) : ITestShardStrategy
    {
        public const string Program = "suite";
        public const string ListOption = "--list";

        public string Runner { get; init; } = "a runner of the test's own";

        public string? TakesWhole => null;

        public string Reports { get; set; } = "*.xml";

        /// <summary>The folder under a run's results directory that holds its runner's merge of its reports; none where it makes none.</summary>
        public string? MergedReports { get; set; }

        public string? Cannot { get; set; }

        /// <summary>What it reports the leg's command has its runner collect by that the graph does not read.</summary>
        public IReadOnlyList<string> Collects { get; set; } = [];

        public IReadOnlyList<string> CollectsBy(SplitTests tests) => Collects;

        /// <summary>How many units one process is given at most.</summary>
        public int Most { get; set; } = int.MaxValue;

        /// <summary>The unit no process can be given; none where empty.</summary>
        public string CannotGive { get; set; } = string.Empty;

        /// <summary>What every unit must run together by, where the test says.</summary>
        public string? Together { get; set; }

        /// <summary>What its listing says may have kept a test from its shard's report.</summary>
        public string? MayBeGone { get; set; }

        /// <summary>What its runner runs of its own accord.</summary>
        public IReadOnlySet<string> Needed { get; set; } = new HashSet<string>();

        /// <summary>What a process that ended did otherwise than the whole run.</summary>
        public Func<ShardRun, string?> Did { get; set; } = _ => null;

        /// <summary>What becomes of each run it makes.</summary>
        public Func<ShardRun, ShardRun> Made { get; set; } = run => run;

        public int? NoTests { get; set; }

        /// <summary>The code its runner ends with only where its red tests alone failed it; none where nothing it defines says so.</summary>
        public int? AloneBy { get; set; }

        public string? Tells => AloneBy is null ? null : "its exit code";

        /// <summary>How each part it was asked of ended, in the order it was asked.</summary>
        public System.Collections.Concurrent.ConcurrentQueue<RedRunEnded> Ended { get; } = new();

        Task<string?> ITestShardStrategy.BeyondAsync(RedRunEnded ended, CancellationToken cancellationToken)
        {
            Ended.Enqueue(ended);

            return Task.FromResult(AloneBy is { } alone && ended.ExitCode == alone ? null : $"it ended {ended.ExitCode?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "otherwise"}");
        }

        /// <summary>Whether its runner's console says its summary, which a success pattern is read from.</summary>
        public bool PrintsItsSummary { get; set; } = true;

        /// <summary>Why no two of its runs may run at once.</summary>
        public string? OneAtATime { get; set; }

        /// <summary>What becomes of the command that lists its tests.</summary>
        public Func<TestCommand, TestCommand> Lists { get; set; } = command => command;

        public Func<string, string> UnitOf { get; set; } = test => test;

        public ShardAnswer? Answer { get; private set; }

        /// <summary>The tests as it was asked to list them.</summary>
        public SplitTests? Asked { get; private set; }

        /// <summary>The units its runner runs only where an --only names them - a case disabled by default - which a listing of no name leaves out.</summary>
        public IReadOnlySet<string> OnlyNamed { get; set; } = new HashSet<string>();

        /// <summary>What its runner runs where it is given no units: every unit but those it runs only where they are named.</summary>
        public IReadOnlyList<string> Everything => [.. units.Where(unit => !OnlyNamed.Contains(unit.Name)).SelectMany(TestsOf)];

        public bool Matches(SplitTests tests) => tests.Invocation.Runner is Program or "ctest" or "dotnet";

        public bool Reads(string program) => false;

        public string? Problem(SplitTests tests) => Cannot;

        public IReadOnlyList<string> Frameworks => [CodeTestFrameworks.XUnit];

        /// <summary>A unit of a test's name holds it, and one that lists a test of that name.</summary>
        public IEnumerable<TestUnit> Holding(TestListing listing, AffectedTest test) => listing.Units.Where(unit => unit.Name == test.Name || unit.Names.Contains(test.Name));

        public string? NameIn(TestUnit unit, AffectedTest test) => test.Name;

        public async Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken)
        {
            Asked = tests;
            Answer = await tests.Ask(Lists(tests.Command with { Arguments = [.. tests.Command.Arguments, ListOption] }), cancellationToken);

            // The units its command chooses: those an --only names, where one does, but those a --skip names - each with its
            // tests but those a --skip names, one whose every test it names left out.
            var arguments = tests.Command.Arguments;
            var only = arguments.Index().Where(at => at.Item == "--only").Select(at => arguments[at.Index + 1]).ToHashSet(StringComparer.Ordinal);
            var skip = Skipped(arguments);
            var chosen = units
                .Where(unit => (only.Count == 0 ? !OnlyNamed.Contains(unit.Name) : only.Contains(unit.Name)) && !skip.Contains(unit.Name))
                .Select(unit => (Whole: unit, Kept: unit with { Tests = [.. unit.Tests.Where(test => !skip.Contains(test.Name))] }))
                .Where(unit => unit.Whole.Tests.Count == 0 || unit.Kept.Tests.Count > 0)
                .Select(unit => unit.Whole.Tests.Count == unit.Kept.Tests.Count ? unit.Whole : unit.Kept);

            return new TestListing([.. chosen.Select(unit => Together is null ? unit : unit with { Together = Together })])
            {
                MayBeGone = MayBeGone,
                Needed = Needed,
                OneAtATime = OneAtATime,
            };
        }

        public IReadOnlyList<ShardRun> Give(SplitTests tests, TestListing listing, IReadOnlyList<TestUnit> chosen, Func<ShardRun> next)
            => [.. chosen.Chunk(Most).Select(chunk =>
            {
                if (chunk.Any(unit => unit.Name == CannotGive))
                {
                    throw new HarnessException(HarnessExit.CommandFailed, $"{CannotGive} cannot be given");
                }

                var run = next();

                File.WriteAllLines(run.Given, chunk.SelectMany(TestsOf));

                return Made(run.With(run.Given));
            })];

        /// <summary>What becomes of the whole command its shards are held to.</summary>
        public Func<ShardRun, ShardRun> WholeMade { get; set; } = run => run;

        public ShardRun? Whole(SplitTests tests, ShardRun run) => WholeMade(run);

        public IEnumerable<string> ListedAs(ReportedTest test)
            => test.Loaded && ListsLoadedByNoName ? [] : ListsBySource ? SourceFiles.ListedAs(test) : [UnitOf(test.Joined)];

        /// <summary>Whether its runner lists a report's word that a file was loaded by no name, as Mocha lists a hook's failure: no test it can be given.</summary>
        public bool ListsLoadedByNoName { get; set; }

        /// <summary>Whether its runner lists each test by the source file that holds it, as jest's family does.</summary>
        public bool ListsBySource { get; set; }

        public string? Otherwise(SplitTests tests, TestListing listing, ShardRun run) => Did(run);

        /// <summary>What the arguments given leave out by <c>--skip</c>: a unit by its name, a test by its own.</summary>
        public static IReadOnlySet<string> Skipped(IReadOnlyList<string> arguments)
            => arguments.Index().Where(at => at.Item == "--skip" && at.Index + 1 < arguments.Count).Select(at => arguments[at.Index + 1]).ToHashSet(StringComparer.Ordinal);

        /// <summary>Whether <paramref name="skipped"/> leaves <paramref name="test"/> out: by its name, or its unit's, the name before its dot.</summary>
        public static bool Skips(IReadOnlySet<string> skipped, string test)
            => skipped.Contains(test) || (test.IndexOf('.', StringComparison.Ordinal) is var dot and > 0 && skipped.Contains(test[..dot]));

        private static IEnumerable<string> TestsOf(TestUnit unit) => unit.Tests.Count == 0 ? [unit.Name] : unit.Tests.Select(test => test.Name);
    }
}
