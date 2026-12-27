using System.Text.Json;
using System.Xml.Linq;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Mutations;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// The judge of an arm (<see cref="AffectedProof.Judged"/>, <see cref="AffectedProof.RedOutside"/>): only a selection of
/// what the changes choose is judged, and only where every red the whole run had is seen; then every test the whole run
/// says reddened must have run in the selected run - held to what ran through the names its runner lists it by, never its
/// name alone - each red one that did not named once, in the order the whole run named them.
/// </summary>
public sealed class AffectedProofJudgeTests
{
    private const string Arm = "arm-1";

    private static readonly AffectedAsk Ask = new("item-1", "cart", [], AffectedAnswer.None);

    /// <summary>
    /// What each runner really reported of a whole run is judged by the listing its strategy makes of the same project:
    /// reddened one at a time, each test is outside a selection that ran every unit's tests but those found by its name, alone;
    /// outside none that ran them too; and placed nowhere, never outside, where the report's form writes it otherwise than the
    /// runner lists it. Red where a strategy reads its runner's report by a name its listing does not hold, or a form's own
    /// name of a part of a test - a section, a subcase - is taken for a test that did not run.
    /// </summary>
    /// <param name="strategy">The strategy, by its type's name.</param>
    /// <param name="report">The report, below <c>fixtures/shards</c>.</param>
    /// <param name="found">How many names of the listing the report's tests are found by.</param>
    /// <param name="nowhere">Each test of the report the listing holds by no name.</param>
    [Theory]
    [InlineData(nameof(BoostTestShards), "boost/whole-report.xml", 28)]
    [InlineData(nameof(BoostTestShards), "boost/whole-junit.xml", 26, "shop.cart.sells", "adds_two", "a__b___c___d___e___f___g__h")]
    [InlineData(nameof(Catch2Shards), "catch2/report.xml", 22, "over two lines")]
    [InlineData(nameof(Catch2Shards), "catch2/whole-junit.xml", 21, "units.exe.global.over two lines")]
    [InlineData(nameof(CtestShards), "ctest/results.xml", 5)]
    [InlineData(nameof(DartShards), "dart/report.jsonl", 4)]
    [InlineData(nameof(DoctestShards), "doctest/whole-report.xml", 24)]
    [InlineData(nameof(DoctestShards), "doctest/whole-junit.xml", 24)]
    [InlineData(nameof(FlutterShards), "flutter/report.jsonl", 4)]
    [InlineData(nameof(GoogleTestShards), "googletest/report.xml", 21)]
    [InlineData(nameof(JestShards), "jest/report.json", 5)]
    [InlineData(nameof(MochaShards), "mocha/whole.json", 18)]
    [InlineData(
        nameof(NodeTestShards),
        "node/junit.xml",
        0,
        "cart > adds",
        "cart > removes",
        "cart > when empty > counts nothing",
        "cart > when empty > is pending by option",
        "cart > when empty > is a todo",
        "cart > waits",
        "cart > fails",
        "cart > skips itself",
        "special (chars) [here] + * ? ^ $ | \\ / > a.b|c (d) [e] f+ g* h? i$ j^ k\\l /m",
        "special (chars) [here] + * ? ^ $ | \\ / > adds",
        "special (chars) [here] + * ? ^ $ | \\ / > café ✓",
        "counts",
        "test\\helper.js",
        "order > holds rows > a|b",
        "order > holds rows > c & d",
        "order > multiplies")]
    [InlineData(nameof(PestShards), "pest/whole-junit.xml", 5)]
    [InlineData(nameof(PhpUnitShards), "phpunit/report.xml", 5)]
    [InlineData(nameof(PlaywrightShards), "playwright/report.json", 11)]
    [InlineData(nameof(PytestShards), "pytest/whole-junit.xml", 35)]
    [InlineData(nameof(PytestShards), "pytest/whole-xunit2.xml", 35)]
    [InlineData(nameof(TestingPlatformShards), "testing-platform/T.trx", 15)]
    [InlineData(nameof(VitestShards), "vitest/report.json", 5)]
    [InlineData(nameof(VstestShards), "vstest/T.trx", 15)]
    [InlineData(nameof(XunitShards), "xunit-v3/T.trx", 15)]
    public async Task EachRunnersOwnReport_IsJudgedByTheListingOfItsProject(string strategy, string report, int found, params string[] nowhere)
    {
        const string Root = @"D:\a\app\app";
        var serving = TestShardStrategies.All.Single(one => one.GetType().Name == strategy);
        var place = ShardedTests.FoundIn(await ListedAsync(serving), serving, new SourceFiles(new HarnessFactory().FileSystem, Root));
        var tests = new List<ReportedTest>();

        Assert.Null(ResultFiles.ReadTests(() => File.OpenRead(ShardFixtures.PathOf(report)), test => tests.Add(test with { Red = false, Ran = true })));
        tests.RemoveAll(test => test.Loaded);

        var told = tests.ToLookup(place, StringComparer.Ordinal);

        foreach (var name in told)
        {
            var red = name.First() with { Red = true };
            List<ReportedTest> whole = [.. tests.Where(test => test != name.First()), red];
            var (outside, unplaced) = AffectedProof.RedOutside(whole, tests.Except(name), place);

            Assert.Equal(name.Key is null ? [] : [red], outside);
            Assert.Equal(name.Key is null ? [red] : [], unplaced);
            Assert.Empty(AffectedProof.RedOutside(whole, tests, place).Outside);
        }

        Assert.Equal((found, string.Join('\n', nowhere)), (told.Count(name => name.Key is not null), string.Join('\n', told[null!].Select(test => test.Joined).Distinct())));
    }

    /// <summary>
    /// What <paramref name="strategy"/> lists of the project its captured reports are of: its fixture's, but where that is of
    /// another project than the captures, what was captured of its listing.
    /// </summary>
    private static async Task<TestListing> ListedAsync(ITestShardStrategy strategy)
    {
        if (strategy is CtestShards)
        {
            using var listed = JsonDocument.Parse(ShardFixtures.Text("ctest", "show-only.json"));

            return new TestListing([.. listed.RootElement.GetProperty("tests").EnumerateArray().Select(test => new TestUnit(test.GetProperty("name").GetString()!, []))]);
        }

        if (strategy is Catch2Shards)
        {
            // It refuses to list this program, which has a name of two lines, and an attribute, as its reports write it in, holds no line break.
            return new TestListing([.. XDocument.Parse(ShardFixtures.Text("catch2", "list.xml")).Descendants("Name").Select(name => new TestUnit(name.Value, []))]);
        }

        if (strategy is VitestShards)
        {
            using var captures = new ShardCaptures();

            return await captures.ListedAsync("vitest", TestContext.Current.CancellationToken);
        }

        var lister = typeof(AffectedProofJudgeTests).Assembly.GetTypes().Single(type => !type.IsAbstract && type.IsAssignableTo(typeof(IListsItsFixture<>).MakeGenericType(strategy.GetType())));
        var fixture = (IListsItsFixture)Activator.CreateInstance(lister)!;

        using (fixture as IDisposable)
        {
            return await fixture.ListedAsync(TestContext.Current.CancellationToken);
        }
    }

    /// <summary>A test's place where every name <paramref name="strategy"/> lists one by is a unit's.</summary>
    private static Func<ReportedTest, string?> Placing(ITestShardStrategy strategy) => test => strategy.ListedAs(test).FirstOrDefault();

    /// <summary>
    /// A report of a run that the system ends the reading of - fails, denies or aborts - is a report that could not be read,
    /// said by its file with why, and every test the others name is still told.
    /// </summary>
    [Theory]
    [InlineData("failed", "The device is not ready.")]
    [InlineData("denied", "Access to the path is denied.")]
    [InlineData("aborted", "the system ended the call.")]
    public void AReportTheSystemEndsTheReadingOf_IsSaidUnread_AndTheOthersAreTold(string how, string said)
    {
        using var temp = new TempDirectory();
        var reports = new LegRecords(temp.Path, "linux").Under(TestResults.DirectoryName);
        var unread = Path.Combine(reports, "a.xml");

        Directory.CreateDirectory(reports);
        File.WriteAllText(unread, "<testsuite/>");
        File.WriteAllText(Path.Combine(reports, "b.xml"), "<testsuite><testcase name=\"adds\" classname=\"cart\" time=\"0.1\"/></testsuite>");

        var (tests, why) = AffectedProof.Reported(new UnreadFile(new HarnessFactory().FileSystem, unread, RaisingStream.Raised(how)), temp.Path, "linux");

        Assert.Equal($"'{unread}': {said}", why);
        Assert.Equal(new ReportedTest("adds", "cart", 0.1), Assert.Single(tests));
    }

    /// <summary>The file system, but the system ends the opening of <paramref name="file"/> as <paramref name="raised"/> says.</summary>
    private sealed class UnreadFile(IFileSystem inner, string file, Exception raised) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path) => string.Equals(path, file, StringComparison.Ordinal) ? throw raised : base.OpenRead(path);
    }

    /// <summary>A red test the selection ran, by either spelling of a nested class, is caught; one it did not run, one it named but
    /// did not run, and a red loading of a file it never loaded are each outside, once; a file whose loading is red, which
    /// the selection loaded too, is caught as its tests are; and a test that stayed green is never outside.
    /// </summary>
    [Fact]
    public void EachRedTestTheSelectionDidNotRun_IsOutside_Once_AndARedLoadingCountsWhereItWasLoaded()
    {
        IReadOnlyList<ReportedTest> whole =
        [
            new ReportedTest("Ran", "Shop.Cart", 0.1) { Red = true },
            new ReportedTest("Ran", "Shop.Outer+Inner", 0.1) { Red = true },
            new ReportedTest("Missed", "Shop.Tax", 0.1) { Red = true },
            new ReportedTest("Missed", "Shop.Tax", 0.1) { Red = true },
            new ReportedTest("Skipped", "Shop.Price", 0.1) { Red = true },
            new ReportedTest("Green", "Shop.Report", 0.1),
            new ReportedTest("test/a_test.dart", null, 0, Ran: false) { Loaded = true, Red = true },
            new ReportedTest("test/b_test.dart", null, 0, Ran: false) { Loaded = true, Red = true },
        ];
        IReadOnlyList<ReportedTest> selected =
        [
            new ReportedTest("Ran", "Shop.Cart", 0.1) { Red = true },
            new ReportedTest("Ran", "Shop.Outer+Inner", 0.1) { Red = true },
            new ReportedTest("Skipped", "Shop.Price", 0, Ran: false),
            new ReportedTest("test/a_test.dart", null, 0, Ran: false) { Loaded = true, Red = true },
        ];

        var (outside, unplaced) = AffectedProof.RedOutside(whole, selected, ByName);

        Assert.Equal(["Shop.Tax.Missed", "Shop.Price.Skipped", "test/b_test.dart"], outside.Select(test => test.Full));
        Assert.Empty(unplaced);
        Assert.Empty(AffectedProof.RedOutside(whole, whole.Select(test => test with { Ran = true }), ByName).Outside);
    }

    /// <summary>
    /// A red test is held to what ran by the names its runner lists it by: jest's unit is its file, so a red test the
    /// selection ran in one file never stands for a test of the same name in another file it did not run.
    /// </summary>
    [Fact]
    public void ARedTest_IsHeldToWhatRanByItsRunnersNames_NeverByItsNameAlone()
    {
        IReadOnlyList<ReportedTest> whole =
        [
            new ReportedTest("adds", "cart", 0.1) { Source = "src/a.test.js", Red = true },
            new ReportedTest("adds", "cart", 0.1) { Source = "src/b.test.js", Red = true },
        ];
        IReadOnlyList<ReportedTest> selected = [new ReportedTest("adds", "cart", 0.1) { Source = "src/a.test.js", Red = true }];

        var (outside, unplaced) = AffectedProof.RedOutside(whole, selected, Placing(new JestShards()));

        Assert.Equal(["cart.adds in 'src/b.test.js'"], outside.Select(test => AffectedProof.Said(test)));
        Assert.Empty(unplaced);
    }

    /// <summary>A red failure its runner lists by no unit - a Mocha hook's - is placed nowhere, never outside nor caught.</summary>
    [Fact]
    public void ARedFailureItsRunnerListsByNoUnit_IsPlacedNowhere()
    {
        IReadOnlyList<ReportedTest> whole =
        [
            new ReportedTest("cart \"before all\" hook", null, null, Ran: false) { Source = "b.spec.js", Loaded = true, Red = true },
            new ReportedTest("cart adds", null, 0.1) { Red = true },
        ];

        var (outside, unplaced) = AffectedProof.RedOutside(whole, [new ReportedTest("cart adds", null, 0.1) { Red = true }], Placing(new MochaShards()));

        Assert.Empty(outside);
        Assert.Equal(["cart \"before all\" hook in 'b.spec.js'"], unplaced.Select(test => AffectedProof.Said(test)));
    }

    /// <summary>
    /// An arm is judged only where its selection chose and every red of the whole run is seen: a selection that ran the
    /// leg whole, a report of the whole run not read whole, a whole run that came to no pass or failure, one a process of
    /// which crashed, one that failed with no red test read, and a red its runner lists by no unit each leave it unjudged,
    /// saying why - never caught.
    /// </summary>
    [Fact]
    public void AnArmIsUnjudged_WhereItsSelectionRanWhole_OrNotEveryRedOfTheWholeRunIsSeen()
    {
        IReadOnlyList<ReportedTest> red = [new ReportedTest("adds", "cart", 0.1) { Source = "src/a.test.js", Red = true }];
        var chose = Chose("jest", "src/a.test.js");

        var whole = Judged(chose with { Whole = true, WholeBecause = "runner: it cannot be given a choice" }, Line(LegVerdict.Failed, "exited 1"), red, red);
        var unrun = Judged(chose with { Whole = true, WholeBecause = "runner: it cannot be given a choice" }, null, [], []);
        var torn = Judged(chose, Line(LegVerdict.Failed), red, red, wholeUnread: "jest.json: it ends inside a value");
        var unwitnessed = Judged(chose, Line(LegVerdict.Unwitnessed, "its build proves nothing"), red, red);
        var crashed = Judged(chose, Line(LegVerdict.Failed, "exited 1", ResultDigest.Of([], [new TestFailure("jest", "cart adds", Outcome: "crashed")], [])), red, red);
        var unread = Judged(chose, Line(LegVerdict.Failed, "exited 1"), red, [new ReportedTest("adds", "cart", 0.1) { Source = "src/a.test.js" }]);
        var hook = Judged(
            Chose("mocha", "cart adds"),
            Line(LegVerdict.Failed, "exited 1"),
            [new ReportedTest("cart adds", null, 0.1) { Red = true }],
            [new ReportedTest("cart \"before all\" hook", null, null, Ran: false) { Source = "b.spec.js", Loaded = true, Red = true }, new ReportedTest("cart adds", null, 0.1) { Red = true }]);

        Assert.Equal(
            [
                (ProofVerdicts.Unjudged, "the selection ran the leg whole, so it proves nothing of what the changes choose"),
                (ProofVerdicts.Unjudged, "the selection ran the leg whole, so it proves nothing of what the changes choose"),
                (ProofVerdicts.Unjudged, "a report of the leg's whole run could not be read whole, so a test it reddened may be on none: jest.json: it ends inside a value"),
                (ProofVerdicts.Unjudged, $"the leg's whole run came to {Verdicts.Display(LegVerdict.Unwitnessed)}, not to a pass or a failure its reports say whole: its build proves nothing"),
                (ProofVerdicts.Unjudged, "1 test(s) of the leg's whole run crashed, and what a crashed process ran may be on no report"),
                (ProofVerdicts.Unjudged, "the leg's whole run failed, and its reports name no test that did not pass, so what reddened is on none of them: exited 1"),
                (ProofVerdicts.Unjudged, "the leg's whole run says 'cart \"before all\" hook in 'b.spec.js'' did not pass, and names no unit mocha lists it by - a hook's failure, a test no listing holds, or a name its report's form writes otherwise - so which tests the arm reddens is not wholly known"),
            ],
            new[] { whole, unrun, torn, unwitnessed, crashed, unread, hook }.Select(entry => (entry.Verdict, entry.Detail)));
    }

    /// <summary>
    /// A judged arm is caught where every red test ran in the selection, held by its runner's names; missed where one in
    /// another file of the same name did not, named with its file; and missed whole where the changes selected nothing, so
    /// nothing ran - the proof selecting as the flow selects.
    /// </summary>
    [Fact]
    public void AJudgedArm_IsCaughtOrMissed_ByItsRunnersNames_AndASelectionOfNothingMissesEveryRed()
    {
        IReadOnlyList<ReportedTest> reds =
        [
            new ReportedTest("adds", "cart", 0.1) { Source = "src/a.test.js", Red = true },
            new ReportedTest("pays", "order", 0.1) { Source = "src/b.test.js", Red = true },
        ];
        IReadOnlyList<ReportedTest> sameName =
        [
            new ReportedTest("adds", "cart", 0.1) { Source = "src/a.test.js", Red = true },
            new ReportedTest("adds", "cart", 0.1) { Source = "src/b.test.js", Red = true },
        ];

        var caught = Judged(Chose("jest", "src/a.test.js", "src/b.test.js"), Line(LegVerdict.Failed, "exited 1"), reds, reds);
        var missed = Judged(Chose("jest", "src/a.test.js"), Line(LegVerdict.Failed, "exited 1"), [sameName[0]], sameName);
        var nothing = Judged(AffectedTests.Nothing("native", Ask), Line(LegVerdict.Failed, "exited 1"), [], reds);

        Assert.Equal((ProofVerdicts.Caught, "2 test(s) reddened, each run by the selection"), (caught.Verdict, caught.Detail));
        Assert.Equal((ProofVerdicts.Missed, "1 red test(s) the selection did not run"), (missed.Verdict, missed.Detail));
        Assert.Equal(["cart.adds in 'src/b.test.js'"], missed.Missed.Select(miss => miss.Test));
        Assert.Equal((ProofVerdicts.Missed, $"2 red test(s) the selection did not run: {AffectedAsk.SelectsNone}, so it ran none"), (nothing.Verdict, nothing.Detail));
        Assert.Equal(["cart.adds in 'src/a.test.js'", "order.pays in 'src/b.test.js'"], nothing.Missed.Select(miss => miss.Test));
    }

    /// <summary>The name a runner keyed by a test's whole name alone lists a reported test by.</summary>
    private static string? ByName(ReportedTest test) => test.Full;

    /// <summary>What <paramref name="runner"/> chose of the leg: <paramref name="units"/> of its three, for the changes.</summary>
    private static AffectedLeg Chose(string runner, params string[] units)
        => new("native", 3, [.. units.Select(unit => new AffectedUnit(unit, AffectedSources.Changes, [], [], []))], [], Whole: false) { Runner = runner, Found = TestShardStrategies.All.SingleOrDefault(one => one.Runner == runner) is { } strategy ? Placing(strategy) : null };

    /// <summary>The leg's line of a run that came to <paramref name="verdict"/>.</summary>
    private static LegEntry Line(LegVerdict verdict, string detail = "", ResultDigest? digest = null)
        => new() { Leg = "native", Verdict = verdict, Detail = detail, Digest = digest, TestCount = 2, CommandTime = TimeSpan.FromSeconds(3) };

    /// <summary>The judge's word on an arm of no C row, its selected run read whole.</summary>
    private static ProofEntry Judged(AffectedLeg chose, LegEntry? whole, IReadOnlyList<ReportedTest> ran, IReadOnlyList<ReportedTest> reported, string? wholeUnread = null)
        => AffectedProof.Judged(Arm, [], Ask, chose, Line(LegVerdict.Failed, "exited 1"), whole, ran, null, reported, wholeUnread);
}
