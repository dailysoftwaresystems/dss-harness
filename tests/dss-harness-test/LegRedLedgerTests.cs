using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Execution;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;

namespace DssHarness.Tests;

/// <summary>
/// Every test a red leg's run reported red, in its records: the block below the ledger's table names each, however many,
/// with the unit that holds it and the shard that ran it; the document holds them whole, and what reads it back - as the
/// machine that placed the leg reads its host's - gives them; a line an earlier release wrote, which names none, reads as
/// one that named none, and one that names red tests and does not say it was told whether its run failed beyond them reads
/// as one that may have.
/// </summary>
public sealed class LegRedLedgerTests
{
    private const string Unknown = "s2of2 did not report 1 unit(s) it was dealt whole: Shop.SlowTests";

    private static readonly LegRed Red = new(
        [
            new LegRedTest("Shop.CartTests.Adds", "Shop.CartTests", 1),
            new LegRedTest("Shop.Gone", null, 2),
            new LegRedTest("Shop.BoxTests.Fills", "Shop.BoxTests"),
            new LegRedTest("whole.test"),
        ],
        Unknown);

    private static readonly JsonSerializerOptions Plain = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// Below the ledger's table, each red leg says how many of its tests its run reported red, and why which are red is not
    /// known whole where it is not; then each test by its name, with its unit and its shard where it has them.
    /// </summary>
    [Fact]
    public void TheLedger_NamesEveryRedTestOfALeg_BelowItsTable()
    {
        var rows = Report(Entry(Red)).Render().ToList();
        var at = rows.IndexOf($"linux: 4 test(s) reported red; {Unknown}");

        Assert.True(at > 0, "the block stands below the table");
        Assert.Equal(string.Empty, rows[at - 1]);
        Assert.Equal(
            ["  Shop.CartTests.Adds (unit 'Shop.CartTests', shard 1)", "  Shop.Gone (shard 2)", "  Shop.BoxTests.Fills (unit 'Shop.BoxTests')", "  whole.test"],
            rows.Skip(at + 1).Take(4));
    }

    /// <summary>
    /// A red test the digest's block has named, with why it failed, is counted below it and not named a second time - one of
    /// several cases by its name without their values - and that the run may have failed beyond such tests is its line's few
    /// words, why being <c>--json</c>'s; one the digest does not name is listed, and every one is where the list says a unit, a shard or which of
    /// several projects ran it. Red where the list is the leg's whole beside a digest that names them.
    /// </summary>
    [Fact]
    public void ARedTestItsDigestHasNamed_IsCounted_AndNotNamedAgain()
    {
        LegRedTest cart = new("Shop.CartTests.Adds") { Class = "Shop.CartTests", Project = "shop-test" };
        LegRedTest box = new("Shop.BoxTests.Fills") { Class = "Shop.BoxTests", Project = "shop-test" };
        var beyond = new LegRedBeyond(null, "its runner says nothing of it");

        Assert.Empty(Block(new LegRed([cart, box]) { Beyond = beyond }));
        Assert.Contains(Report(Entry(new LegRed([cart, box]) { Beyond = beyond })).Render(), row => row.EndsWith("test.s1of2 exited 1; 2 test(s) red, maybe more", StringComparison.Ordinal));
        Assert.Equal([$"linux: {beyond.Describe()}"], Block(new LegRed([cart, box]) { Beyond = beyond with { Shown = true } }));
        Assert.Equal(
            [$"linux: 3 test(s) reported red, 2 of them named above; {Unknown}", "  whole.test"],
            Block(new LegRed([cart, box, new LegRedTest("whole.test") { Project = "shop-test" }], Unknown)));
        Assert.Equal([$"linux: {Unknown}"], Block(new LegRed([], Unknown)));
        Assert.Empty(Block(new LegRed([])));
        Assert.Equal(["linux: 1 test(s) reported red", "  Shop.CartTests.Adds (project 'shop-test', shard 1)"], Block(new LegRed([cart with { Shard = 1 }])));
        Assert.Equal(
            ["linux: 2 test(s) reported red", "  Shop.CartTests.Adds (project 'shop-test')", "  Shop.CartTests.Adds (project 'other-test')"],
            Block(new LegRed([cart, cart with { Project = "other-test" }])));

        static IReadOnlyList<string> Block(LegRed red)
        {
            var digest = new ResultDigest.Gathering();
            digest.Add(new TestFailure("trx", "Shop.CartTests.Adds(price: 3)", Message: "3 is not 4"));
            digest.Add(new TestFailure("trx", "Shop.BoxTests.Fills", Message: "it is empty"));

            var rows = Report(Entry(red) with { Digest = digest.Digest() }).Render().ToList();
            var at = rows.FindIndex(row => row.StartsWith("linux: ", StringComparison.Ordinal));

            return at < 0 ? [] : [.. rows.Skip(at).TakeWhile(row => row.Length > 0)];
        }
    }

    /// <summary>
    /// However many tests a leg's run reported red, its line and its document name every one: a run of 120 red tests is not
    /// cut where the digest beside it keeps the first 50 for a reader.
    /// </summary>
    [Fact]
    public void EveryRedTest_IsNamed_HoweverMany()
    {
        var many = new LegRed([.. Enumerable.Range(1, 120).Select(at => new LegRedTest($"Suite.t{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}"))]);
        var rows = Report(Entry(many)).Render();

        Assert.Contains("linux: 120 test(s) reported red", rows);
        Assert.Equal(many.Tests.Select(test => $"  {test.Name}"), rows.Where(row => row.StartsWith("  Suite.t", StringComparison.Ordinal)));
        Assert.Equal(many.Tests, LedgerDocument.Read(Report(Entry(many)).ToJson(cancelled: false, unfinished: []))!.Legs!.Single().Entry(text => text).Red!.Tests);
    }

    /// <summary>
    /// The document holds every red test whole under the leg, why which are red is not known as this machine shows a text;
    /// read back it gives the tests it was written from, and that why as any text another machine wrote is read.
    /// </summary>
    [Fact]
    public void TheDocument_HoldsEveryRedTestWhole_AndIsReadBackWithThem()
    {
        var document = Report(Entry(Red)).ToJson(cancelled: false, unfinished: [], shown: text => text.Replace("dealt", "given", StringComparison.Ordinal));

        using (var json = JsonDocument.Parse(document))
        {
            Assert.Equal(
                """{"tests":[{"name":"Shop.CartTests.Adds","unit":"Shop.CartTests","shard":1},{"name":"Shop.Gone","shard":2},{"name":"Shop.BoxTests.Fills","unit":"Shop.BoxTests"},{"name":"whole.test"}],"unknown":"s2of2 did not report 1 unit(s) it was given whole: Shop.SlowTests","told":true}""",
                JsonSerializer.Serialize(json.RootElement.GetProperty("legs")[0].GetProperty("red"), Plain));
        }

        var read = LedgerDocument.Read(Report(Entry(Red)).ToJson(cancelled: false, unfinished: []))!.Legs!.Single();

        Assert.Equal(Red.Tests, read.Entry(text => text).Red!.Tests);
        Assert.Equal(Unknown, read.Entry(text => text).Red!.Unknown);
        Assert.Null(read.Entry(text => text).Red!.Beyond);
        Assert.Equal("SAID", read.Entry(_ => "SAID").Red!.Unknown);
    }

    /// <summary>
    /// A leg whose run reported no red tests - it passed, or something other than its tests decided it - says nothing of
    /// them: not below the table, not in the document. A line an earlier release wrote of a red leg, which names none, reads
    /// back as one that named none, the rest of it as it was.
    /// </summary>
    [Fact]
    public void ALegOfNoRedTests_AndALineAnEarlierReleaseWrote_NameNone()
    {
        var none = Report(Entry(null));

        Assert.DoesNotContain(none.Render(), row => row.Contains("reported red", StringComparison.Ordinal));

        using (var json = JsonDocument.Parse(none.ToJson(cancelled: false, unfinished: [])))
        {
            Assert.False(json.RootElement.GetProperty("legs")[0].TryGetProperty("red", out _));
        }

        var earlier = JsonNode.Parse(Report(Entry(Red)).ToJson(cancelled: false, unfinished: []))!.AsObject();

        Assert.True(earlier["legs"]![0]!.AsObject().Remove("red"), "the line named its red tests before they were taken out");

        var read = LedgerDocument.Read(earlier.ToJsonString())!.Legs!.Single().Entry(text => text);

        Assert.Equal((LegVerdict.Failed, "test.s1of2 exited 1", (LegRed?)null), (read.Verdict, read.Detail, read.Red));
    }

    /// <summary>
    /// A part of a run that failed, its reports naming red tests, may have failed beyond them, unless the strategy serving its
    /// runner says by what it ended with that its failure is theirs alone; one that passed, or named no red test, says nothing
    /// of it, and one whose runner no one strategy serves reads nothing. The leg's red keeps the first part's, and its line
    /// says it after the count.
    /// </summary>
    [Fact]
    public async Task APartThatFailedAndNamedRedTests_MayHaveFailedBeyondThem_UnlessItsRunnerSaysOtherwise()
    {
        var pytest = new Core.Testing.Shards.PytestShards();
        const string Interrupted = "pytest ended 2, which it ends with where its run was interrupted";
        var cancellationToken = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var given = Shards.Tests(temp.Path, "pytest", _ => ["tests/test_cart.py::test_adds"], new Answers((_, _) => throw new InvalidOperationException("Nothing is asked.")));

        Assert.Null(await LegRed.BeyondOfAsync("s1of2", failed: false, namesRed: true, pytest, () => Shards.Ended(2, Shards.PytestRan), cancellationToken));
        Assert.Null(await LegRed.BeyondOfAsync("s1of2", failed: true, namesRed: false, pytest, () => Shards.Ended(2, Shards.PytestRan), cancellationToken));
        Assert.Null(await LegRed.BeyondOfAsync("s1of2", failed: true, namesRed: true, pytest, () => Shards.Ended(1, Shards.RootedIn(Shards.PytestRan, temp.Path), given) with { Reported = true }, cancellationToken));
        Assert.Equal(new LegRedBeyond("s1of2", Interrupted) { Shown = true }, await LegRed.BeyondOfAsync("s1of2", failed: true, namesRed: true, pytest, () => Shards.Ended(2, Shards.PytestRan), cancellationToken));
        Assert.Equal(new LegRedBeyond(null, LegRed.NoStrategy), await LegRed.BeyondOfAsync(null, failed: true, namesRed: true, strategy: null, () => Shards.Ended(1, Shards.PytestRan), cancellationToken));
        Assert.Equal(
            $"1 test(s) reported red; s1of2 may have failed beyond the tests its reports name red: {Interrupted}",
            new LegRed([new LegRedTest("t")]) { Beyond = new LegRedBeyond("s1of2", Interrupted) }.Describe());
        Assert.Equal(
            "1 test(s) reported red; its run may have failed beyond the tests its reports name red: no one strategy of this build serves its runner, so nothing it defines is read to say its failure is those tests' alone",
            new LegRed([new LegRedTest("t")]) { Beyond = new LegRedBeyond(null, LegRed.NoStrategy) }.Describe());
        Assert.Equal(
            new LegRedBeyond("s2of2", "second"),
            LegRed.Of([([new LegRedTest("a")], null, null), ([new LegRedTest("b")], null, new LegRedBeyond("s2of2", "second")), ([], null, new LegRedBeyond("whole", "third"))]).Beyond);
    }

    /// <summary>
    /// Why a leg's run may have failed beyond its red tests is carried in the document under red as beyond - its part and
    /// why, why shown as every other text is - and read back with the tests, why as any text another machine wrote is read.
    /// </summary>
    [Fact]
    public void WhyARunMayHaveFailedBeyondItsRedTests_IsCarriedInTheDocument_AndReadBack()
    {
        var red = new LegRed([new LegRedTest("Shop.CartTests.Adds")]) { Beyond = new LegRedBeyond("s1of2", "it was dealt more") };
        var document = Report(Entry(red)).ToJson(cancelled: false, unfinished: [], shown: text => text.Replace("dealt", "given", StringComparison.Ordinal));

        using (var json = JsonDocument.Parse(document))
        {
            Assert.Equal(
                """{"tests":[{"name":"Shop.CartTests.Adds"}],"beyond":{"part":"s1of2","why":"it was given more"},"told":true}""",
                JsonSerializer.Serialize(json.RootElement.GetProperty("legs")[0].GetProperty("red"), Plain));
        }

        var read = LedgerDocument.Read(Report(Entry(red)).ToJson(cancelled: false, unfinished: []))!.Legs!.Single();

        Assert.Equal(red.Beyond, read.Entry(text => text).Red!.Beyond);
        Assert.Equal(new LegRedBeyond("s1of2", "SAID"), read.Entry(_ => "SAID").Red!.Beyond);
        Assert.Contains("linux: 1 test(s) reported red", Report(Entry(red)).Render());
        Assert.Contains("linux: 1 test(s) reported red; s1of2 may have failed beyond the tests its reports name red: it was dealt more", Report(Entry(red with { Beyond = red.Beyond with { Shown = true } })).Render());
    }

    /// <summary>
    /// Every line this build writes of a red leg says it was told whether its run failed beyond its red tests, so a line that
    /// names red tests and does not say so - an earlier release's, which never asked - reads back as one whose run may have,
    /// saying why; one that names none reads as one that named none, as it did.
    /// </summary>
    [Fact]
    public void ALineThatNamesRedTests_AndDoesNotSayItWasTold_ReadsAsOneWhoseRunMayHaveFailedBeyondThem()
    {
        var earlier = JsonNode.Parse(Report(Entry(Red)).ToJson(cancelled: false, unfinished: []))!.AsObject();

        Assert.True(earlier["legs"]![0]!["red"]!.AsObject().Remove("told"), "the line said it was told before that was taken out");

        var read = LedgerDocument.Read(earlier.ToJsonString())!.Legs!.Single().Entry(text => text).Red!;

        Assert.Equal(Red.Tests, read.Tests);
        Assert.Equal(new LegRedBeyond(null, LegRed.Unsaid), read.Beyond);
        Assert.Equal(
            "4 test(s) reported red; s2of2 did not report 1 unit(s) it was dealt whole: Shop.SlowTests; its run may have failed beyond the tests its reports name red: what wrote its red, an earlier release, did not say whether its run's failure is those tests' alone",
            read.Describe());

        var none = JsonNode.Parse(Report(Entry(new LegRed([], Unknown))).ToJson(cancelled: false, unfinished: []))!.AsObject();

        Assert.True(none["legs"]![0]!["red"]!.AsObject().Remove("told"), "the line said it was told before that was taken out");
        Assert.Null(LedgerDocument.Read(none.ToJsonString())!.Legs!.Single().Entry(text => text).Red!.Beyond);
    }

    /// <summary>
    /// A leg whose tests ran under a filter given their runner as written keeps every test its reports named, and why they
    /// may not be every test that filter selected: the document holds them whole under the leg, those its run skipped apart
    /// where any is, that why as this machine shows a text, and reads them back - that why as any text another machine wrote
    /// is read; a line that keeps none apart reads as one where none was skipped, and a line an earlier release wrote, which
    /// keeps none, reads as one that kept none.
    /// </summary>
    [Fact]
    public void TheTestsARunUnderAFilterReported_AreCarriedInTheDocument_AndReadBack()
    {
        var reported = new LegReported(["Shop.CartTests.Adds", "Shop.CartTests.Holds"], LegReported.NoReport, ["Shop.CartTests.Holds"]);
        var noneSkipped = new LegReported(reported.Tests, reported.Unknown);
        var entry = Entry(null) with { Reported = reported };
        var document = Report(entry).ToJson(cancelled: false, unfinished: [], shown: text => text.Replace("harness", "HARNESS", StringComparison.Ordinal));

        using (var json = JsonDocument.Parse(document))
        {
            Assert.Equal(
                """{"tests":["Shop.CartTests.Adds","Shop.CartTests.Holds"],"skipped":["Shop.CartTests.Holds"],"unknown":"its tests write no report of each test that the HARNESS reads, so which of them it ran is not known"}""",
                JsonSerializer.Serialize(json.RootElement.GetProperty("legs")[0].GetProperty("reported"), Plain));
        }

        // None skipped, none is written apart.
        using (var json = JsonDocument.Parse(Report(entry with { Reported = noneSkipped }).ToJson(cancelled: false, unfinished: [])))
        {
            Assert.Equal(
                """{"tests":["Shop.CartTests.Adds","Shop.CartTests.Holds"],"unknown":"its tests write no report of each test that the harness reads, so which of them it ran is not known"}""",
                JsonSerializer.Serialize(json.RootElement.GetProperty("legs")[0].GetProperty("reported"), Plain));
        }

        var read = LedgerDocument.Read(Report(entry).ToJson(cancelled: false, unfinished: []))!.Legs!.Single();

        Assert.NotEqual(noneSkipped, reported);
        Assert.Equal(reported, read.Entry(text => text).Reported);
        Assert.Equal("SAID", read.Entry(_ => "SAID").Reported!.Unknown);

        var unskipped = JsonNode.Parse(Report(entry).ToJson(cancelled: false, unfinished: []))!.AsObject();

        Assert.True(unskipped["legs"]![0]!["reported"]!.AsObject().Remove("skipped"), "the line kept the tests its run skipped before they were taken out");
        Assert.Equal(noneSkipped, LedgerDocument.Read(unskipped.ToJsonString())!.Legs!.Single().Entry(text => text).Reported);

        var earlier = JsonNode.Parse(Report(entry).ToJson(cancelled: false, unfinished: []))!.AsObject();

        Assert.True(earlier["legs"]![0]!.AsObject().Remove("reported"), "the line kept what its run reported before it was taken out");
        Assert.Null(LedgerDocument.Read(earlier.ToJsonString())!.Legs!.Single().Entry(text => text).Reported);

        using var none = JsonDocument.Parse(Report(Entry(null)).ToJson(cancelled: false, unfinished: []));

        Assert.False(none.RootElement.GetProperty("legs")[0].TryGetProperty("reported", out _));
    }

    /// <summary>
    /// The record of what a run's reports said is written whole and read back whole, each member it has: one form, the record
    /// itself, so none can be left out of a ledger. Red where a member is kept in memory and written nowhere.
    /// </summary>
    [Fact]
    public void EachMemberOfWhatARunReported_IsWrittenToTheLedger_AndReadBack()
    {
        var reported = new LegReported(["Shop.CartTests.Adds", "Shop.CartTests.Holds"], "it may not be all", ["Shop.CartTests.Holds"])
        {
            Listed = [new("tests/test_cart.py::test_adds", "passed"), new("tests/test_cart.py::test_holds", "skipped")],
            Filtered = true,
        };
        var document = Report(Entry(null) with { Reported = reported }).ToJson(cancelled: false, unfinished: []);

        using var json = JsonDocument.Parse(document);

        Assert.Equal(
            typeof(LegReported).GetProperties().Select(property => JsonNamingPolicy.CamelCase.ConvertName(property.Name)).Order(StringComparer.Ordinal),
            json.RootElement.GetProperty("legs")[0].GetProperty("reported").EnumerateObject().Select(member => member.Name).Order(StringComparer.Ordinal));
        Assert.Equal(reported, LedgerDocument.Read(document)!.Legs!.Single().Entry(text => text).Reported);
    }

    private static LegEntry Entry(LegRed? red) => new()
    {
        Leg = "linux",
        Verdict = red is null ? LegVerdict.Passed : LegVerdict.Failed,
        Detail = red is null ? string.Empty : "test.s1of2 exited 1",
        Duration = TimeSpan.FromSeconds(70),
        Red = red,
    };

    private static LedgerReport Report(LegEntry entry) => LedgerReport.From([entry], durationWarningFactor: 0);
}
