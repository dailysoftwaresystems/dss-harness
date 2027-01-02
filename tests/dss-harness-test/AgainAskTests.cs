using System.Text.Json;
using DssHarness.Core.Application.Legs;
using DssHarness.Core.Execution;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// A run again of a leg's red tests: the ask that carries them to a host, how each is found in the leg's listing by the one
/// rule a test a report named is, how each came out, and the leg's line that keeps it - read back as a host's line is.
/// </summary>
public sealed class AgainAskTests
{
    private static readonly AgainAsk Asked = new(
    [
        new LegRedTest("Shop.CartTests.Adds", "Shop.CartTests", 1) { Class = "Shop.CartTests" },
        new LegRedTest("Shop.BoxTests.Fills") { Class = "Shop.BoxTests", Source = "tests/Box.cs" },
    ]);

    /// <summary>
    /// The ask crosses to a host as the bytes it is kept as and is read back whole; what is no ask this build reads is
    /// refused, saying why, and nothing runs.
    /// </summary>
    [Fact]
    public void TheAsk_CrossesToAHostWhole_AndWhatIsNoAskIsRefused()
    {
        var read = AgainAsk.OfCarried(Convert.ToBase64String(Asked.Carried()));

        Assert.Equal(Asked.Tests, read.Tests);
        Assert.Equal(AgainAsk.CurrentSchema, read.Schema);

        var garbled = Assert.Throws<HarnessException>(() => AgainAsk.OfCarried("not base64!"));
        var later = Assert.Throws<HarnessException>(() => AgainAsk.OfCarried(Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(new { schema = 2, tests = Array.Empty<object>() }))));
        var unnamed = Assert.Throws<HarnessException>(() => AgainAsk.OfCarried(Convert.ToBase64String(new AgainAsk([new LegRedTest(" ")]).Carried())));

        Assert.Equal(HarnessExit.UsageError, garbled.ExitCode);
        Assert.StartsWith("--again carries no red tests to run again this build reads, so no test was run: ", garbled.Message, StringComparison.Ordinal);
        Assert.Equal("--again carries no red tests to run again this build reads, so no test was run: its schema is 2, and this build reads 1.", later.Message);
        Assert.Equal("--again carries no red tests to run again this build reads, so no test was run: it names a red test by nothing.", unnamed.Message);
    }

    /// <summary>
    /// A leg whose one red test is the leg itself is asked again as the run that found it red ran it: the units it chose -
    /// those named for its item given again by the names they were named by, whatever each listed, and those listed under a
    /// filter as a person wrote it by that filter, given again as written, never looked up by their names - or, where it
    /// chose none, the filter it was given; none where it ran whole for its item. The ask crosses to a host whole, and one
    /// that says what that run ran beside red tests, or both its units and a filter, or a filter or a unit that is empty, is
    /// refused; so is a choice that says units listed under a filter and no filter.
    /// </summary>
    [Fact]
    public void AWholeAsk_IsWhatItsRunRan_ItsChosenUnitsOrItsFilter_AndNothingElse()
    {
        var chose = new AffectedLeg(
            "linux",
            4,
            [new AffectedUnit("U1", AffectedSources.Changes, [], [], []), new AffectedUnit("U2", AffectedSources.Named, [], [], []), new AffectedUnit("U3", AffectedSources.Filter, [], [], [])],
            [],
            false)
        {
            NamedUnits = [new AffectedNamedUnits("n1", ["U2"])],
            Untold = [new AffectedUntold("n2", "not known")],
            Unlisted = ["n3"],
            Filters = ["Smoke*"],
        };
        var whole = new AffectedLeg("linux", 0, [], [], true) { WholeBecause = "a doubt" };

        var unchosen = AgainAsk.AsRan(null, ["F"]);
        var ran = AgainAsk.AsRan(chose, ["F"]);

        var all = AgainAsk.AsRan(whole, ["F"]);

        Assert.Null(unchosen.Ran);
        Assert.Equal(["F"], unchosen.Filters);
        Assert.Null(all.Ran);
        Assert.Empty(all.Filters);
        Assert.Equal(["U1"], ran.Ran!.Units);
        Assert.Equal(["n1", "n2", "n3"], ran.Ran.Named);
        Assert.Equal(["Smoke*"], ran.Ran.Filters);
        Assert.Empty(ran.Filters);
        Assert.True(ran.Whole);
        Assert.Null(chose.Problem());
        Assert.Equal("leg 'linux' chose units its runner listed under a filter as a person wrote it, and says no such filter", (chose with { Filters = [] }).Problem());
        Assert.Equal("leg 'linux' says it listed under a filter as a person wrote it that is empty", (chose with { Filters = [" "] }).Problem());

        var read = AgainAsk.OfCarried(Convert.ToBase64String(ran.Carried()));
        var filtered = AgainAsk.OfCarried(Convert.ToBase64String(unchosen.Carried()));

        Assert.Equal(ran.Ran.Units, read.Ran!.Units);
        Assert.Equal(ran.Ran.Named, read.Ran.Named);
        Assert.Equal(["Smoke*"], read.Ran.Filters);
        Assert.Equal(["F"], filtered.Filters);

        static string Refused(AgainAsk ask) => Assert.Throws<HarnessException>(() => AgainAsk.OfCarried(Convert.ToBase64String(ask.Carried()))).Message;

        const string Head = "--again carries no red tests to run again this build reads, so no test was run: ";
        Assert.Equal(
            $"{Head}it names red tests, and what the run that found the leg red ran of it beside them, which is asked only where the leg itself is the one red test.",
            Refused(Asked with { Ran = ran.Ran }));
        Assert.Equal(
            $"{Head}it names red tests, and what the run that found the leg red ran of it beside them, which is asked only where the leg itself is the one red test.",
            Refused(Asked with { Filters = ["F"] }));
        Assert.Equal(
            $"{Head}it says both the units the run that found the leg red chose and a filter it was given, and that run was given a filter only where it chose nothing.",
            Refused(ran with { Filters = ["F"] }));
        Assert.Equal($"{Head}it says the filter the run that found the leg red was given, and not all of it.", Refused(unchosen with { Filters = [" "] }));
        Assert.Equal(
            $"{Head}what the run that found the leg red chose of it: it gives a unit that is empty, or spaces alone.",
            Refused(ran with { Ran = new AffectedTogether([" "], []) }));
    }

    /// <summary>
    /// A host that runs a leg is given that leg's red tests as the hidden option and the bytes they are kept as; a leg the
    /// request gives none is given nothing more, and a work item's ask goes as ever.
    /// </summary>
    [Fact]
    public void AHostsLeg_IsGivenItsOwnRedTestsToRunAgain()
    {
        var request = new TestLegsRequest { Directory = ".", Again = leg => leg == "linux" ? Asked : null };

        Assert.Equal([AgainAsk.Option, Convert.ToBase64String(Asked.Carried())], TestLegs.HostArgumentsFor(request, "linux").Select(argument => argument.Text));
        Assert.Empty(TestLegs.HostArgumentsFor(request, "mac"));
    }

    /// <summary>
    /// A leg run on this machine is given its own red tests to run again, and what the run's work items kept on it, as a
    /// host is carried them; a leg the request gives no red tests is given none.
    /// </summary>
    [Fact]
    public void ALegRunHere_IsGivenItsOwnRedTestsToRunAgain_AndWhatTheItemsKeptOnIt()
    {
        var kept = new AffectedTogether(["Shop.CartTests"], [], null);
        var asked = new TestLegsRequest { Directory = ".", Again = leg => leg == "linux" ? Asked : null, Together = _ => kept };
        var request = new TestRequest { Leg = "linux", TreeRoot = ".", BuildDirectory = "build", RunDirectory = "run", LegSettings = new DssHarness.Core.Configuration.LegConfig { Os = "linux", Processor = "x64", Config = "release" }, PlatformKey = "linux" };

        var linux = DssHarness.Core.Runs.LegTestRun.Asked(request, asked, "linux");
        var mac = DssHarness.Core.Runs.LegTestRun.Asked(request with { Leg = "mac" }, asked, "mac");

        Assert.Same(Asked, linux.Again);
        Assert.Same(kept, linux.Together);
        Assert.Null(mac.Again);
        Assert.Same(kept, mac.Together);
    }

    /// <summary>
    /// Each red test is found in the listing by the names its runner lists it by, as its report named it - its class, its
    /// source - and each unit that holds one is chosen once, in the listing's order, with the red tests it holds and every
    /// unit it runs in one process with; a red test no unit holds is absent, once, however often it was asked.
    /// </summary>
    [Fact]
    public void EachRedTest_IsFoundInTheListing_ByTheRuleAReportedTestIs()
    {
        var listing = new TestListing(
        [
            new TestUnit("Shop.AlphaTests", [new ListedTest("Shop.AlphaTests.One", "1")]) { Together = "g" },
            new TestUnit("Shop.BoxTests", [new ListedTest("Shop.BoxTests.Fills", "1")]),
            new TestUnit("Shop.CartTests", [new ListedTest("Shop.CartTests.Adds", "1")]) { Together = "g" },
            new TestUnit("Shop.DeskTests", [new ListedTest("Shop.DeskTests.Holds", "1")]),
        ]);
        var again = new AgainAsk(
        [
            new LegRedTest("Shop.CartTests.Adds") { Class = "Shop.CartTests" },
            new LegRedTest("Shop.BoxTests.Fills") { Class = "Shop.BoxTests" },
            new LegRedTest("Shop.GoneTests.Lost") { Class = "Shop.GoneTests" },
            new LegRedTest("Shop.GoneTests.Lost") { Class = "Shop.GoneTests" },
        ]);

        var chosen = AffectedTests.Again("linux", again, new XunitShards(), listing);

        Assert.Equal(
            [("Shop.AlphaTests", ""), ("Shop.BoxTests", "Shop.BoxTests.Fills"), ("Shop.CartTests", "Shop.CartTests.Adds")],
            chosen.Units.Select(unit => (unit.Name, string.Join('|', unit.Tests))));
        Assert.All(chosen.Units, unit => Assert.Equal(AffectedSources.Again, unit.Source));
        Assert.Equal(["Shop.GoneTests.Lost"], chosen.Absent);
        Assert.Equal((4, true, false), (chosen.Listed, chosen.Again, chosen.Whole));
        Assert.Null(chosen.Problem());
    }

    /// <summary>A red test as its report named it is the test its runner's strategy reads again: its name, its class, its source and its project.</summary>
    [Fact]
    public void ARedTest_IsReadAgainAsItsReportNamedIt()
    {
        var reported = new ReportedTest("Adds", "Shop.CartTests", 0.5) { Source = "tests/Cart.cs", Project = "web", Red = true };
        var red = LegRedTest.Of(reported, "Shop.CartTests", 2);

        Assert.Equal(new LegRedTest("Shop.CartTests.Adds", "Shop.CartTests", 2) { Class = "Shop.CartTests", Source = "tests/Cart.cs", Project = "web" }, red);
        Assert.Equal(reported with { Seconds = null }, red.Reported());
        Assert.Equal(new ReportedTest("whole.name", null, null) { Red = true }, new LegRedTest("whole.name").Reported());
    }

    /// <summary>
    /// How a name came out is red where any report says it red, else passed where any says it ran, else skipped; a name no
    /// run asked of is not told; and over parts of a run alike.
    /// </summary>
    [Fact]
    public void HowANameCameOut_IsRedOverPassedOverSkipped()
    {
        var asked = AskedTests.Reported(new HashSet<string>(["a", "b", "c", "d"], StringComparer.Ordinal));
        var came = new Dictionary<string, string>(StringComparer.Ordinal);

        AgainOutcomes.Tell(came, asked, new ReportedTest("a", null, null, Ran: false));
        AgainOutcomes.Tell(came, asked, new ReportedTest("a", null, null) { Red = true });
        AgainOutcomes.Tell(came, asked, new ReportedTest("a", null, null));
        AgainOutcomes.Tell(came, asked, new ReportedTest("b", null, null, Ran: false));
        AgainOutcomes.Tell(came, asked, new ReportedTest("b", null, null));
        AgainOutcomes.Tell(came, asked, new ReportedTest("c", null, null, Ran: false));
        AgainOutcomes.Tell(came, asked, new ReportedTest("e", null, null) { Red = true });
        AgainOutcomes.Tell(came, null, new ReportedTest("d", null, null) { Red = true });

        Assert.Equal(
            [("a", AgainOutcomes.Red), ("b", AgainOutcomes.Passed), ("c", AgainOutcomes.Skipped)],
            came.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => (pair.Key, pair.Value)));
        Assert.Equal(
            [("a", AgainOutcomes.Red), ("b", AgainOutcomes.Passed), ("c", AgainOutcomes.Passed)],
            AgainOutcomes.Together([came, new Dictionary<string, string> { ["c"] = AgainOutcomes.Passed, ["b"] = AgainOutcomes.Skipped }])
                .OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => (pair.Key, pair.Value)));
    }

    /// <summary>
    /// Tests named to run are told as the leg's listing names them: a test a report names by the name its runner lists it by,
    /// and its unit's, where that was named - a source file's word that it loaded tells nothing of the file unless it is red,
    /// for a file that loaded ran none of its tests by that word - and a test no unit of the listing holds tells nothing.
    /// </summary>
    [Fact]
    public void TestsNamedToRun_AreToldAsTheListingNamesThem_AFileThatOnlyLoadedTellingNothing()
    {
        IReadOnlyList<string> names = ["src/cart.test.js", "src/order.test.js", "src/box.test.js"];
        var listing = new TestListing([.. names.Select(name => new TestUnit(name, []))]);
        var asked = AskedTests.Listed(new JestShards(), listing, names);
        var came = new Dictionary<string, string>(StringComparer.Ordinal);

        AgainOutcomes.Tell(came, asked, new ReportedTest("adds", "Cart", null) { Source = "src/cart.test.js" });
        AgainOutcomes.Tell(came, asked, new ReportedTest("src/order.test.js", null, null) { Source = "src/order.test.js", Loaded = true });
        AgainOutcomes.Tell(came, asked, new ReportedTest("src/box.test.js", null, null) { Source = "src/box.test.js", Loaded = true, Red = true });
        AgainOutcomes.Tell(came, asked, new ReportedTest("elsewhere", null, null) { Source = "src/gone.test.js", Red = true });

        Assert.Equal(
            [new LegAgainTest("src/cart.test.js", null, AgainOutcomes.Passed), new LegAgainTest("src/order.test.js", null, AgainOutcomes.Unreported), new LegAgainTest("src/box.test.js", null, AgainOutcomes.Red)],
            LegAgainTest.Of(names, null, came));
    }

    /// <summary>
    /// A test a report names is found among the tests named to run by the one rule a red test is found by: the first name its
    /// runner lists it by that a unit lists - here its class and method, before its method alone, which another unit lists -
    /// so how it came out is told of the name and the unit that rule finds, as a red test of it is kept under that unit, and
    /// never of the unit that lists its later name.
    /// </summary>
    [Fact]
    public void ATestNamedToRun_IsFoundByTheRuleARedTestIs_ItsFirstListedNameAUnitLists()
    {
        IReadOnlyList<string> names = ["Shop.CartTests.Adds", "Shop.CartTests", "Adds", "Loose"];
        var listing = new TestListing([new TestUnit("Shop.CartTests", [new ListedTest("Shop.CartTests.Adds", "1")]), new TestUnit("Loose", [new ListedTest("Adds", "2")])]);
        var strategy = new XunitShards();
        var reported = new ReportedTest("Adds", "Shop.CartTests", null) { Red = true };
        var asked = AskedTests.Listed(strategy, listing, names);
        var came = new Dictionary<string, string>(StringComparer.Ordinal);

        AgainOutcomes.Tell(came, asked, reported);

        Assert.Equal<(string Name, string Unit)?>(("Shop.CartTests.Adds", "Shop.CartTests"), ShardedTests.UnitOf(strategy, ShardedTests.UnitsOf(listing), reported));
        Assert.Equal(
            [new LegAgainTest("Shop.CartTests.Adds", null, AgainOutcomes.Red), new LegAgainTest("Shop.CartTests", null, AgainOutcomes.Red), new LegAgainTest("Adds", null, AgainOutcomes.Unreported), new LegAgainTest("Loose", null, AgainOutcomes.Unreported)],
            LegAgainTest.Of(names, null, came));
    }

    /// <summary>
    /// Tests named to run are found in the listing once for the listing - a step for each unit - however many units it holds,
    /// and each test a report names is told in one look: linear in the units and the tests reported.
    /// </summary>
    [Fact]
    public void TestsNamedToRun_AreFoundInTheListing_Linearly()
        => LinearWork.Holds(
            count =>
            {
                var listing = new TestListing([.. Enumerable.Range(0, count).Select(at => new TestUnit($"src/u{at}.test.js", []))]);
                IReadOnlyList<string> names = [.. listing.Units.Select(unit => unit.Name)];

                return () =>
                {
                    var asked = AskedTests.Listed(new JestShards(), listing, names);
                    var came = new Dictionary<string, string>(StringComparer.Ordinal);

                    foreach (var name in names)
                    {
                        AgainOutcomes.Tell(came, asked, new ReportedTest("adds", null, null) { Source = name });
                    }

                    Assert.Equal(count, came.Count);
                };
            },
            16,
            "tests named found in a listing");

    /// <summary>
    /// Each red test asked of is told on the leg's line in the order it was asked, with the unit that held it: absent where
    /// none did, what the reports said of it, or unreported where none said anything.
    /// </summary>
    [Fact]
    public void EachRedTestAsked_IsToldInTheOrderAsked()
    {
        var again = new AgainAsk([new LegRedTest("a"), new LegRedTest("b"), new LegRedTest("c")]);
        var choice = new AffectedLeg("linux", 3, [new AffectedUnit("U", AffectedSources.Again, ["a", "b"], [], [])], [], false) { Again = true, Absent = ["c"] };

        Assert.Equal(
            [new LegAgainTest("a", "U", AgainOutcomes.Red), new LegAgainTest("b", "U", AgainOutcomes.Unreported), new LegAgainTest("c", null, AgainOutcomes.Absent)],
            LegAgainTest.Of(again, choice, new Dictionary<string, string> { ["a"] = AgainOutcomes.Red }));
    }

    /// <summary>
    /// A choice that says red tests absent, or units holding red tests run again, and is no run again cannot be, nor one
    /// that ran again as the red run ran it and is no run again, or was given what the run's work items kept, nor one that
    /// says units kept on it are listed no more and was given none kept: read from another machine's ledger, or a record
    /// edited by hand, it is said so - while each as the harness makes it reads back as it is.
    /// </summary>
    [Fact]
    public void AChoiceOfRedTestsThatIsNoRunAgain_CannotBe()
    {
        var absent = new AffectedLeg("linux", 1, [], [], false) { Absent = ["a"] };
        var held = new AffectedLeg("linux", 1, [new AffectedUnit("U", AffectedSources.Again, ["a"], [], [])], [], false);
        var asRan = new AffectedLeg("linux", 1, [], [], false) { Again = true, AsRan = true, Gone = ["U"] };
        var kept = new AffectedLeg("linux", 1, [], [], false) { ByItems = true, Gone = ["U"] };

        Assert.Equal("leg 'linux' says red tests absent from its listing, and is no run of them again", absent.Problem());
        Assert.Equal("leg 'linux' says a unit holds red tests it runs again, and is no run of them again, or the reverse", held.Problem());
        Assert.Equal("leg 'linux' says it ran again as the run that found it red ran it, and is no run again", (asRan with { Again = false }).Problem());
        Assert.Equal("leg 'linux' says it ran again as the run that found it red ran it, and that it was given what the run's work items kept", (asRan with { ByItems = true }).Problem());
        Assert.Equal("leg 'linux' says units kept on it are listed no more, and was given none kept: it chose for its work item's changes", (kept with { ByItems = false }).Problem());
        Assert.Null(asRan.Problem());
        Assert.Null(kept.Problem());
    }

    /// <summary>
    /// The leg's line keeps how each red test run again came out, and how each test named to run came out: each listed
    /// beneath the ledger's table, carried in the document as again and asked, and read back as a host's line is; a line an
    /// earlier release wrote, which ran nothing again and said nothing of tests named, reads as none.
    /// </summary>
    [Fact]
    public void TheLegsLine_KeepsHowEachCameOut_AndIsReadBackWithIt()
    {
        IReadOnlyList<LegAgainTest> came = [new LegAgainTest("Shop.CartTests.Adds", "Shop.CartTests", AgainOutcomes.Passed), new LegAgainTest("Gone", null, AgainOutcomes.Absent)];
        IReadOnlyList<LegAgainTest> named = [new LegAgainTest("Shop.BoxTests", "Shop.BoxTests", AgainOutcomes.Skipped)];
        var entry = new LegEntry { Leg = "linux", Verdict = LegVerdict.Passed, Detail = string.Empty, Duration = TimeSpan.FromSeconds(9), Again = came, Asked = named };
        var report = LedgerReport.From([entry], durationWarningFactor: 0);
        var rows = report.Render().ToList();
        var at = rows.IndexOf("linux: 2 red test(s) run again");
        var asked = rows.IndexOf("linux: 1 test(s) named to run");

        Assert.True(at > 0, "the block stands below the table");
        Assert.Equal(["  Shop.CartTests.Adds (unit 'Shop.CartTests'): passed", "  Gone: absent", string.Empty], rows.Skip(at + 1).Take(3));
        Assert.Equal((at + 4, "  Shop.BoxTests (unit 'Shop.BoxTests'): skipped"), (asked, rows[asked + 1]));

        var document = report.ToJson(cancelled: false, unfinished: []);

        using (var json = JsonDocument.Parse(document))
        {
            Assert.Equal(
                """[{"name":"Shop.CartTests.Adds","unit":"Shop.CartTests","came":"passed"},{"name":"Gone","came":"absent"}]""",
                JsonSerializer.Serialize(json.RootElement.GetProperty("legs")[0].GetProperty("again")));
            Assert.Equal(
                """[{"name":"Shop.BoxTests","unit":"Shop.BoxTests","came":"skipped"}]""",
                JsonSerializer.Serialize(json.RootElement.GetProperty("legs")[0].GetProperty("asked")));
        }

        var line = LedgerDocument.Read(document)!.Legs!.Single().Entry(text => text);

        Assert.Equal(came, line.Again);
        Assert.Equal(named, line.Asked);

        var earlier = System.Text.Json.Nodes.JsonNode.Parse(document)!.AsObject();

        Assert.True(earlier["legs"]![0]!.AsObject().Remove("again"), "the line said what it ran again before that was taken out");
        Assert.True(earlier["legs"]![0]!.AsObject().Remove("asked"), "the line said how each test named came out before that was taken out");

        var older = LedgerDocument.Read(earlier.ToJsonString())!.Legs!.Single().Entry(text => text);

        Assert.Equal(((IReadOnlyList<LegAgainTest>?)null, (IReadOnlyList<LegAgainTest>?)null), (older.Again, older.Asked));
    }

    /// <summary>
    /// A title is told alone only where one file of a whole run gives it; where two do, or tests were chosen, it is told only red,
    /// for another file may hold the same. Red where a title one file's test passed under shows another file's.
    /// </summary>
    /// <param name="tests">Each test reported, <c>file title outcome</c>, a part of the run each, by a <c>|</c>.</param>
    /// <param name="whole">Whether they are every test of the leg.</param>
    /// <param name="came">What the title comes to; null where it is not told.</param>
    [Theory]
    [InlineData("a.js +|a.js -", true, "passed")]
    [InlineData("a.js +|b.js -", true, null)]
    [InlineData("a.js +|b.js +", true, null)]
    [InlineData("a.js +|b.js !", true, "red")]
    [InlineData("a.js +", false, null)]
    [InlineData("a.js !", false, "red")]
    public void ATitleAlone_IsToldOnlyWhereOneFileOfAWholeRunGivesIt(string tests, bool whole, string? came)
    {
        List<NamesCame> parts = [];

        foreach (var test in tests.Split('|').Select(test => test.Split(' ')))
        {
            var part = new NamesCame(new JestShards(), unitOf: null, filtered: false, parts: new HashSet<string>());
            part.Tell(new ReportedTest("rounds", null, null, Ran: test[1] != "-") { Source = test[0], Red = test[1] == "!" });
            parts.Add(part);
        }

        var told = NamesCame.Together(parts, whole);

        Assert.Equal(came, told.GetValueOrDefault("rounds"));
        Assert.Equal(tests.Contains("a.js !", StringComparison.Ordinal) ? "red" : "passed", told["a.js"]);
    }
}
