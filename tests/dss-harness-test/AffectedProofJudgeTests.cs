using System.Text.Json;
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
            new ReportedTest("Ran", "Shop.Outer.Inner", 0.1) { Red = true },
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

        var (outside, unplaced) = AffectedProof.RedOutside(whole, selected, new JestShards().ListedAs);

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

        var (outside, unplaced) = AffectedProof.RedOutside(whole, [new ReportedTest("cart adds", null, 0.1) { Red = true }], new MochaShards().ListedAs);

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
                (ProofVerdicts.Unjudged, "the leg's whole run says 'cart \"before all\" hook in 'b.spec.js'' did not pass, and names no unit mocha lists it by - a hook's failure, or a test no listing holds - so which tests the arm reddens is not wholly known"),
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

    /// <summary>The names a runner keyed by a test's whole name alone lists a reported test by.</summary>
    private static IEnumerable<string> ByName(ReportedTest test) => [test.Full];

    /// <summary>What <paramref name="runner"/> chose of the leg: <paramref name="units"/> of its three, for the changes.</summary>
    private static AffectedLeg Chose(string runner, params string[] units)
        => new("native", 3, [.. units.Select(unit => new AffectedUnit(unit, AffectedSources.Changes, [], [], []))], [], Whole: false) { Runner = runner };

    /// <summary>The leg's line of a run that came to <paramref name="verdict"/>.</summary>
    private static LegEntry Line(LegVerdict verdict, string detail = "", ResultDigest? digest = null)
        => new() { Leg = "native", Verdict = verdict, Detail = detail, Digest = digest, TestCount = 2, CommandTime = TimeSpan.FromSeconds(3) };

    /// <summary>The judge's word on an arm of no C row, its selected run read whole.</summary>
    private static ProofEntry Judged(AffectedLeg chose, LegEntry? whole, IReadOnlyList<ReportedTest> ran, IReadOnlyList<ReportedTest> reported, string? wholeUnread = null)
        => AffectedProof.Judged(Arm, [], Ask, chose, Line(LegVerdict.Failed, "exited 1"), whole, ran, null, reported, wholeUnread);
}
