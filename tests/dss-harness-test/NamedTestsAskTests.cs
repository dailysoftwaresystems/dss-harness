using System.Text.Json;
using DssHarness.Core.Application.Legs;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// Tests a call names to run on a leg: the ask that carries them to a host, how each name is matched as it is written
/// against the leg's own listing, and the leg's choice that keeps them - read back as a host's is.
/// </summary>
public sealed class NamedTestsAskTests
{
    private static readonly NamedTestsAsk Named = new(["Shop.CartTests.Adds", "Shop.BoxTests"]);

    private static readonly ITestShardStrategy Xunit = new XunitShards();

    private static readonly TestListing Listing = new(
    [
        new TestUnit("Shop.AlphaTests", [new ListedTest("Shop.AlphaTests.One", "1")]) { Together = "g" },
        new TestUnit("Shop.BoxTests", [new ListedTest("Shop.BoxTests.Fills", "1")]),
        new TestUnit("Shop.CartTests", [new ListedTest("Shop.CartTests.Adds", "1")]) { Together = "g" },
        new TestUnit("Shop.DeskTests", [new ListedTest("Shop.DeskTests.Holds", "1")]),
    ]);

    /// <summary>
    /// The ask crosses to a host as the bytes it is kept as and is read back whole; what is no ask this build reads is
    /// refused, saying why, and nothing runs.
    /// </summary>
    [Fact]
    public void TheAsk_CrossesToAHostWhole_AndWhatIsNoAskIsRefused()
    {
        var read = NamedTestsAsk.OfCarried(Convert.ToBase64String(Named.Carried()));

        Assert.Equal(Named.Tests, read.Tests);
        Assert.Equal(NamedTestsAsk.CurrentSchema, read.Schema);

        static HarnessException Refused(string carried) => Assert.Throws<HarnessException>(() => NamedTestsAsk.OfCarried(carried));

        var garbled = Refused("not base64!");
        var nothing = Refused(Convert.ToBase64String("null"u8.ToArray()));
        var later = Refused(Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(new { schema = 2, tests = new[] { "a" } })));
        var none = Refused(Convert.ToBase64String(new NamedTestsAsk([]).Carried()));
        var blank = Refused(Convert.ToBase64String(new NamedTestsAsk(["a", " "]).Carried()));

        const string Head = "--tests carries no tests named to run this build reads, so no test was run: ";
        Assert.Equal(HarnessExit.UsageError, garbled.ExitCode);
        Assert.StartsWith(Head, garbled.Message, StringComparison.Ordinal);
        Assert.Equal(
            [$"{Head}it holds nothing.", $"{Head}its schema is 2, and this build reads 1.", $"{Head}it names no test.", $"{Head}it names a test by nothing."],
            [nothing.Message, later.Message, none.Message, blank.Message]);
    }

    /// <summary>
    /// A host that runs a leg is given the tests named as the hidden option and the bytes they are kept as; a request that
    /// names none gives a host nothing more.
    /// </summary>
    [Fact]
    public void AHostsLeg_IsGivenTheTestsNamed()
    {
        var request = new TestLegsRequest { Directory = ".", Tests = Named };

        Assert.Equal([NamedTestsAsk.Option, Convert.ToBase64String(Named.Carried())], TestLegs.HostArgumentsFor(request, "linux").Select(argument => argument.Text));
        Assert.Empty(TestLegs.HostArgumentsFor(request with { Tests = null }, "linux"));
    }

    /// <summary>A leg run on this machine is given the tests named, as a host is carried them; one the request names none for is given none.</summary>
    [Fact]
    public void ALegRunHere_IsGivenTheTestsNamed()
    {
        var request = new TestRequest { Leg = "linux", TreeRoot = ".", BuildDirectory = "build", RunDirectory = "run", LegSettings = new DssHarness.Core.Configuration.LegConfig { Os = "linux", Processor = "x64", Config = "release" }, PlatformKey = "linux" };

        Assert.Same(Named, DssHarness.Core.Runs.LegTestRun.Asked(request, new TestLegsRequest { Directory = ".", Tests = Named }, "linux").Tests);
        Assert.Null(DssHarness.Core.Runs.LegTestRun.Asked(request, new TestLegsRequest { Directory = "." }, "linux").Tests);
    }

    /// <summary>
    /// A host that runs a leg asked for its listing is given the hidden option alone, and a leg run here is asked as a host
    /// is; a request that asks no listing asks it of neither.
    /// </summary>
    [Fact]
    public void ALegsListing_IsAskedOfAHostAndOfALegRunHereAlike()
    {
        var listing = new TestLegsRequest { Directory = ".", ListTests = true };
        var request = new TestRequest { Leg = "linux", TreeRoot = ".", BuildDirectory = "build", RunDirectory = "run", LegSettings = new DssHarness.Core.Configuration.LegConfig { Os = "linux", Processor = "x64", Config = "release" }, PlatformKey = "linux" };

        Assert.Equal([LegListedUnit.Option], TestLegs.HostArgumentsFor(listing, "linux").Select(argument => argument.Text));
        Assert.Empty(TestLegs.HostArgumentsFor(listing with { ListTests = false }, "linux"));
        Assert.True(DssHarness.Core.Runs.LegTestRun.Asked(request, listing, "linux").ListTests);
        Assert.False(DssHarness.Core.Runs.LegTestRun.Asked(request, listing with { ListTests = false }, "linux").ListTests);
    }

    /// <summary>
    /// A leg's listing keeps each unit in its order with the names its tests are listed by, each once, and those of them its
    /// runner runs none of, always written; the leg's line carries it in the document as listed and reads it back as a host's
    /// line is, and a line an earlier release wrote reads as none.
    /// </summary>
    [Fact]
    public void ALegsListing_IsEachUnitWithItsTestsNames_AndItsLineCarriesIt()
    {
        var listed = LegListedUnit.Of(new TestListing(
        [
            new TestUnit("Shop.CartTests", [new ListedTest("Shop.CartTests.Adds", "1"), new ListedTest("Shop.CartTests.Adds", "2")]),
            new TestUnit("Shop.BoxTests", []),
        ]));

        Assert.Equal([("Shop.CartTests", "Shop.CartTests.Adds"), ("Shop.BoxTests", "")], listed.Select(unit => (unit.Name, string.Join('|', unit.Tests))));

        var entry = new LegEntry { Leg = "linux", Verdict = LegVerdict.SkippedNotSelected, Detail = "listed", Duration = TimeSpan.FromSeconds(1), Listed = listed };
        var document = LedgerReport.From([entry], durationWarningFactor: 0).ToJson(cancelled: false, unfinished: []);

        using (var json = JsonDocument.Parse(document))
        {
            Assert.Equal(
                """[{"name":"Shop.CartTests","tests":["Shop.CartTests.Adds"],"off":[]},{"name":"Shop.BoxTests","tests":[],"off":[]}]""",
                JsonSerializer.Serialize(json.RootElement.GetProperty("legs")[0].GetProperty("listed")));
        }

        Assert.Equal(
            listed.Select(unit => (unit.Name, string.Join('|', unit.Tests))),
            LedgerDocument.Read(document)!.Legs!.Single().Entry(text => text).Listed!.Select(unit => (unit.Name, string.Join('|', unit.Tests))));

        var earlier = System.Text.Json.Nodes.JsonNode.Parse(document)!.AsObject();

        Assert.True(earlier["legs"]![0]!.AsObject().Remove("listed"), "the line said its listing before that was taken out");
        Assert.Null(LedgerDocument.Read(earlier.ToJsonString())!.Legs!.Single().Entry(text => text).Listed);
    }

    /// <summary>
    /// Which of a unit's names its runner runs no test of has one owner, so what list_tests says of the unit and what a call
    /// naming one is refused for agree: a name two tests share runs where either does - one that runs before one disabled,
    /// or after it - and is never off; a name every test of which is off is, each once, in the listing's order; the unit's
    /// own name runs where any of its tests does. A call naming a shared name, or the unit, chooses the unit; one naming an
    /// off name is refused, naming each in the order named.
    /// </summary>
    [Fact]
    public void WhichNamesRunNoTest_HasOneOwner_WhichTheListingAndACallNamingThemRead()
    {
        var unit = new TestUnit(
            "Shop.CartTests",
            [
                new ListedTest("Shop.CartTests.Adds", "1"),
                new ListedTest("Shop.CartTests.Waits", "2") { Off = true },
                new ListedTest("Shop.CartTests.Adds", "3") { Off = true },
                new ListedTest("Shop.CartTests.Holds", "4") { Off = true },
                new ListedTest("Shop.CartTests.Holds", "5"),
                new ListedTest("Shop.CartTests.Ends", "6") { Off = true },
                new ListedTest("Shop.CartTests.Waits", "7") { Off = true },
            ]);
        var listing = new TestListing([unit]);
        var listed = Assert.Single(LegListedUnit.Of(listing));

        Assert.Equal(["Shop.CartTests.Waits", "Shop.CartTests.Ends"], unit.NamesOff());
        Assert.Equal(["Shop.CartTests.Adds", "Shop.CartTests.Waits", "Shop.CartTests.Holds", "Shop.CartTests.Ends"], listed.Tests);
        Assert.Equal(["Shop.CartTests.Waits", "Shop.CartTests.Ends"], listed.Off);

        var runs = AffectedTests.Asked("linux", new NamedTestsAsk(["Shop.CartTests.Adds", "Shop.CartTests.Holds", "Shop.CartTests"]), Xunit, listing);

        Assert.Equal([("Shop.CartTests", "Shop.CartTests.Adds|Shop.CartTests.Holds|Shop.CartTests")], runs.Units.Select(chosen => (chosen.Name, string.Join('|', chosen.Tests))));
        Assert.Empty(runs.Off);

        var refused = AffectedTests.Asked("linux", new NamedTestsAsk(["Shop.CartTests.Ends", "Shop.CartTests.Holds", "Shop.CartTests.Waits"]), Xunit, listing);

        Assert.Empty(refused.Units);
        Assert.Equal(["Shop.CartTests.Ends", "Shop.CartTests.Waits"], refused.Off);
    }

    /// <summary>
    /// Each name is matched as it is written against a unit's own name or a name its tests are listed by, and each unit that
    /// holds one is chosen once, in the listing's order, with the names it holds and every unit it runs in one process with.
    /// </summary>
    [Fact]
    public void EachName_IsMatchedAsWritten_AgainstAUnitsNameOrItsTests()
    {
        var chosen = AffectedTests.Asked("linux", new NamedTestsAsk(["Shop.CartTests.Adds", "Shop.BoxTests", "Shop.CartTests.Adds"]), Xunit, Listing);

        Assert.Equal(
            [("Shop.AlphaTests", ""), ("Shop.BoxTests", "Shop.BoxTests"), ("Shop.CartTests", "Shop.CartTests.Adds")],
            chosen.Units.Select(unit => (unit.Name, string.Join('|', unit.Tests))));
        Assert.All(chosen.Units, unit => Assert.Equal(AffectedSources.Asked, unit.Source));
        Assert.Empty(chosen.Absent);
        Assert.Equal((4, true, false, false), (chosen.Listed, chosen.Asked, chosen.Again, chosen.Whole));
        Assert.Equal("ran the 3 of its 4 unit(s) that hold the tests it was asked to run, running 3 of its 4 test(s)", chosen.Describe());
        Assert.Null(chosen.Problem());
    }

    /// <summary>
    /// A test named runs alone where its runner can be given one, with each other named of its unit; all of the unit where the
    /// unit is named too, which is what was asked, or where the runner is given no less, which is said.
    /// </summary>
    [Theory]
    [InlineData("Shop.CartTests.Adds", true, false, "Shop.CartTests.Adds", ", running 1 of its 4 test(s)")]
    [InlineData("Shop.CartTests.Adds|Shop.CartTests.Drops", true, false, "Shop.CartTests.Adds|Shop.CartTests.Drops", ", running 2 of its 4 test(s)")]
    [InlineData("Shop.CartTests.Adds|Shop.CartTests", true, false, null, ", running 3 of its 4 test(s)")]
    [InlineData("Shop.CartTests", true, false, null, ", running 3 of its 4 test(s)")]
    [InlineData("Shop.CartTests.Adds", false, false, null, ", running 3 of its 4 test(s); 1 unit(s) whole, for some of the tests alone: its runner cannot be given that test alone by a name it reads as written")]
    [InlineData("Shop.CartTests.Adds", true, true, null, ", running 3 of its 4 test(s); 1 unit(s) whole, for some of the tests alone: jest is given files, never one test of one")]
    public void ATestNamed_RunsAlone_AndAllOfItsUnitOnlyWhereThatIsSaid(string named, bool alone, bool files, string? only, string said)
    {
        ListedTest Test(string name) => new($"Shop.CartTests.{name}", name) { Alone = alone ? $"Shop.CartTests.{name}" : null };
        var listing = new TestListing([new TestUnit("Shop.CartTests", [Test("Adds"), Test("Drops"), Test("Holds")]), new TestUnit("Shop.BoxTests", [new ListedTest("Shop.BoxTests.Fills", "1")])]);
        ITestShardStrategy strategy = files ? new JestShards() : Xunit;

        var chosen = AffectedTests.Asked("linux", new NamedTestsAsk(named.Split('|')), strategy, listing);
        var unit = Assert.Single(chosen.Units);

        Assert.Equal((only, named), (unit.Only is { } part ? string.Join('|', part) : null, string.Join('|', unit.Tests)));
        Assert.Equal("ran the 1 of its 2 unit(s) that hold the tests it was asked to run" + (files ? said.Replace("jest is given files, never one test of one", strategy.TakesWhole, StringComparison.Ordinal) : said), chosen.Describe());
        Assert.Equal((only ?? "Shop.CartTests.Adds|Shop.CartTests.Drops|Shop.CartTests.Holds").Split('|'), Assert.Single(AffectedTests.Dealt(chosen, listing)).Names);
        Assert.Null(chosen.Problem());
    }

    /// <summary>
    /// A name the listing holds neither as a unit's nor as a test's chooses nothing, and neither does any other name beside
    /// it: one its runner would read as an option or a file of its arguments, one that differs only in case, one its runner
    /// would read as a pattern, and the start of a name, each said once, in the order asked.
    /// </summary>
    [Fact]
    public void ANameTheListingDoesNotHold_ChoosesNothing()
    {
        var chosen = AffectedTests.Asked(
            "linux",
            new NamedTestsAsk(["Shop.BoxTests.Fills", "-Shop.BoxTests", "@tests.rsp", "shop.boxtests", "Shop.*", "Shop.Box", "-Shop.BoxTests"]),
            Xunit,
            Listing);

        Assert.Empty(chosen.Units);
        Assert.Equal(["-Shop.BoxTests", "@tests.rsp", "shop.boxtests", "Shop.*", "Shop.Box"], chosen.Absent);
        Assert.Equal(
            "ran none of its tests: its 4 unit(s) hold no unit and no test named '-Shop.BoxTests', '@tests.rsp', 'shop.boxtests', 'Shop.*', 'Shop.Box', and a name is taken only as its listing names it",
            chosen.Describe());
        Assert.Null(chosen.Problem());
    }

    /// <summary>Matching names is linear in the units listed and the names asked, a unit's group pulled in once.</summary>
    [Fact]
    public void MatchingNames_IsLinear()
        => LinearWork.Holds(
            count =>
            {
                var listing = new TestListing(
                [
                    .. Enumerable.Range(0, count).Select(at => new TestUnit($"U{at}", [new ListedTest($"U{at}.t", "1")]) { Together = $"g{at / 2}" }),
                ]);
                var asked = new NamedTestsAsk([.. Enumerable.Range(0, count).SelectMany(at => new[] { at % 2 == 0 ? $"U{at}" : $"U{at}.t", $"U{at}" })]);

                return () => Assert.Equal(count, AffectedTests.Asked("linux", asked, Xunit, listing).Units.Count);
            },
            16,
            "names matched against a listing");

    /// <summary>
    /// Matching names among one unit's many tests is linear in its tests and the names asked: which of its names run no test
    /// is told once for the unit (<see cref="TestUnit.NamesOff"/>), however many names are found in it, never again for each;
    /// and the unit's listing, as list_tests gives it, reads each of its tests once.
    /// </summary>
    [Fact]
    public void NamesInOneUnitOfManyTests_AreMatchedAndListed_Linearly()
    {
        static TestListing OneUnit(int count)
            => new([new TestUnit("U", [.. Enumerable.Range(0, count).Select(at => new ListedTest($"U.t{at}", $"{at}") { Off = at % 3 == 0 })])]);

        LinearWork.Holds(
            count =>
            {
                var listing = OneUnit(count);
                var asked = new NamedTestsAsk([.. Enumerable.Range(0, count).Where(at => at % 3 != 0).Select(at => $"U.t{at}")]);

                return () => Assert.Equal(count - ((count + 2) / 3), Assert.Single(AffectedTests.Asked("linux", asked, Xunit, listing).Units).Tests.Count);
            },
            16,
            "names matched in one unit of many tests");
        LinearWork.Holds(
            count =>
            {
                var listing = OneUnit(count);

                return () => Assert.Equal((count + 2) / 3, Assert.Single(LegListedUnit.Of(listing)).Off.Count);
            },
            16,
            "a unit of many tests listed");
    }

    /// <summary>
    /// A choice of tests named that says it ran again, ran what the run's work items kept or ran whole cannot be, nor one
    /// that says names its listing does not hold, or whose tests its runner runs none of, and units it chose beside them -
    /// in the words the choice's own rule says it (<see cref="AffectedLeg.Problem"/>) - nor one whose units say they hold a test a
    /// call named where it is no such choice, or the reverse, nor one that says names whose tests its runner runs none of
    /// where it is no run of tests named, or such a name that is empty, or says nothing of them at all: read from another
    /// machine's ledger, or a record edited by hand, it is said so - while each as the harness makes it reads back as it is.
    /// </summary>
    [Fact]
    public void AChoiceOfTestsNamed_ThatCannotBe_IsSaidSo_AndOneMadeReadsBack()
    {
        var chosen = AffectedTests.Asked("linux", Named, Xunit, Listing);
        var unit = new AffectedUnit("Shop.BoxTests", AffectedSources.Asked, ["Shop.BoxTests"], [], []);

        Assert.Equal(
            "leg 'linux' says it ran the tests a call named, and that it ran again, ran what the run's work items kept, or ran whole",
            (chosen with { Again = true }).Problem());
        Assert.Equal(
            "leg 'linux' says it ran the tests a call named, and that it ran again, ran what the run's work items kept, or ran whole",
            (chosen with { ByItems = true }).Problem());
        Assert.Equal(
            "leg 'linux' says it ran the tests a call named, and that it ran again, ran what the run's work items kept, or ran whole",
            new AffectedLeg("linux", 4, [], [], true) { WholeBecause = "a doubt", Asked = true }.Problem());
        Assert.Equal(
            "leg 'linux' says names its listing does not hold, or whose tests its runner runs none of, and units it chose for the rest",
            (chosen with { Absent = ["Gone"] }).Problem());
        Assert.Equal(
            "leg 'linux' says names its listing does not hold, or whose tests its runner runs none of, and units it chose for the rest",
            (chosen with { Off = ["Shop.CartTests.Adds"] }).Problem());
        Assert.Equal(
            "leg 'linux' says a unit holds a test a call named, and is no run of tests named, or the reverse",
            new AffectedLeg("linux", 4, [unit], [], false).Problem());
        Assert.Equal(
            "leg 'linux' says a unit holds a test a call named, and is no run of tests named, or the reverse",
            new AffectedLeg("linux", 4, [unit with { Source = AffectedSources.Changes }], [], false) { Asked = true }.Problem());
        Assert.Equal("leg 'linux' says red tests absent from its listing, and is no run of them again", (chosen with { Asked = false, Units = [], Absent = ["Gone"] }).Problem());
        Assert.Equal(
            "leg 'linux' says names whose tests its runner runs none of, and is no run of tests named",
            (chosen with { Asked = false, Units = [], Off = ["Shop.CartTests.Adds"] }).Problem());
        Assert.Equal("leg 'linux' says a name whose tests its runner runs none of that is empty", (chosen with { Units = [], Off = [" "] }).Problem());
        Assert.Equal("leg 'linux' says its selection and not every list it is made of", (chosen with { Off = null! }).Problem());

        var read = JsonSerializer.Deserialize<AffectedLeg>(JsonSerializer.SerializeToUtf8Bytes(chosen, JsonStateFile.Options), JsonStateFile.Options)!;

        Assert.Equal((true, (string?)null), (read.Asked, read.Problem()));
        Assert.Equal(chosen.Units.Select(one => (one.Name, one.Source)), read.Units.Select(one => (one.Name, one.Source)));
    }
}
