using System.Text.Json;
using DssHarness.Core.Execution;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// What a leg's shards are in its records: the leg's line, the block below the table, the document and what reads it
/// back, and the measure of a workflow step. A leg whose tests were not split has none of it.
/// </summary>
public sealed class ShardLedgerTests
{
    private static readonly LegShards Split = new(
        Asked: 4,
        Shard: null,
        Units: 3,
        [
            new LegShard(1, 3, Units: 1, Tests: 5, Seconds: 61.25, "passed"),
            new LegShard(
                2,
                3,
                Units: 1,
                Tests: 2,
                Seconds: 3,
                "failed",
                "test exited 1; 1 unit(s) were not reported whole: 'Parsing'",
                ["Parsing"],
                "test.s2of3",
                Undealt: [new UndealtTest("Numbers.Round", "s1of3"), new UndealtTest("Numbers.Late")]),
            new LegShard(3, 3, Units: 1, Tests: null, Seconds: 0, "not-admitted", "no process slot within 1h"),
        ],
        Listing: "94631fb7167375ad");

    private static readonly LegWhole Otherwise = new(
        Tests: 12,
        Seconds: 2,
        "failed",
        "the shards did not run 1 test(s) as it did: Late",
        Missed: ["Late"],
        Added: ["Early", "Other"],
        Phase: "test.whole");

    private static readonly JsonSerializerOptions Plain = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// The leg's line says how many shards its units were dealt to, beside why it did not pass; and so does the line said
    /// as it ends.
    /// </summary>
    [Fact]
    public void TheLegsLine_SaysHowItsTestsWereSplit_AndSoDoesTheLineSaidAsItEnds()
    {
        const string Said = "test exited 1; 3 shard(s) of the 4 asked for: its 3 unit(s) can be dealt to no more";

        Assert.Contains(Report(Entry()).Render(), row => row.EndsWith(Said, StringComparison.Ordinal));
        Assert.Equal($"linux: failed ({Said})", Assert.Single(new LegFinished("test", Entry()).TextForms()).Text);
    }

    /// <summary>
    /// Below the table, under the leg and how its tests were split, each shard has a line: which it is, its verdict, its
    /// time, what it was dealt, and why it did not pass.
    /// </summary>
    [Fact]
    public void EachShard_HasItsLineBelowTheTable()
    {
        var rows = Report(Entry()).Render();
        var at = Assert.Single(rows.Index(), row => row.Item == "linux: 3 shard(s) of the 4 asked for: its 3 unit(s) can be dealt to no more").Index;

        Assert.Equal(
            [
                string.Empty,
                "linux: 3 shard(s) of the 4 asked for: its 3 unit(s) can be dealt to no more",
                "  s1of3  passed in 1m01s, 1 unit(s) holding 5 test(s)",
                "  s2of3  failed in 3s, 1 unit(s) holding 2 test(s): test exited 1; 1 unit(s) were not reported whole: 'Parsing'",
                "  s3of3  not-admitted in 0s, 1 unit(s): no process slot within 1h",
            ],
            rows.Skip(at - 1).Take(5));
    }

    /// <summary>
    /// The document holds the split whole under the leg: the shards asked for, the units they were dealt and what those
    /// were dealt from, and each shard with its time, its verdict, why it did not pass as this machine shows a text, every
    /// unit it did not report, and every test it reported and was not dealt, with the shard it was dealt to where there
    /// is one.
    /// </summary>
    [Fact]
    public void TheDocument_HoldsEachShardWhole()
    {
        var document = Report(Entry()).ToJson(cancelled: false, unfinished: [], shown: text => text.Replace("test exited", "it exited", StringComparison.Ordinal));

        using var json = JsonDocument.Parse(document);

        Assert.Equal(
            """{"asked":4,"units":3,"listing":"94631fb7167375ad","ran":[{"index":1,"count":3,"units":1,"tests":5,"seconds":61.25,"verdict":"passed"},{"index":2,"count":3,"units":1,"tests":2,"seconds":3,"verdict":"failed","detail":"it exited 1; 1 unit(s) were not reported whole: 'Parsing'","unreported":["Parsing"],"undealt":[{"name":"Numbers.Round","shard":"s1of3"},{"name":"Numbers.Late"}],"phase":"test.s2of3"},{"index":3,"count":3,"units":1,"seconds":0,"verdict":"not-admitted","detail":"no process slot within 1h"}]}""",
            JsonSerializer.Serialize(json.RootElement.GetProperty("legs")[0].GetProperty("shards"), Plain));
    }

    /// <summary>
    /// Read back - as the machine that placed the leg reads its host's, and a resumed run its own - the document gives the
    /// split it was written from, each shard's reason read as any text another machine wrote is.
    /// </summary>
    [Fact]
    public void ReadBack_TheDocumentGivesTheSplitItWasWrittenFrom()
    {
        var read = LedgerDocument.Read(Report(Entry()).ToJson(cancelled: false, unfinished: []))!.Legs!.Single();

        Assert.Equal(Split, read.Entry(text => text).Shards);
        Assert.Equal([null, "SAID", "SAID"], read.Entry(_ => "SAID").Shards!.Ran.Select(shard => shard.Detail));
    }

    /// <summary>
    /// The log of each shard that did not pass is the leg's as its own failing phase's is: from the leg's records where
    /// this machine ran it, and the one brought back where another did. The one that stands for the leg comes first and
    /// once; each shard's is said on its line below the table, and the one brought back is in the document as this machine
    /// shows a path.
    /// </summary>
    [Fact]
    public void EachShardsLog_IsOneOfTheLegsFailingLogs()
    {
        LegShard Red(int shard, string? phase, string? brought = null) => new(shard, 4, 1, 1, 1, "failed", "it exited 1", Phase: phase, LogBroughtBack: brought);
        var here = Entry() with
        {
            TailPhase = "test.s2of4",
            Logs = [new("test.s1of4", "run/s1"), new("test.s2of4", "run/s2"), new("test.s3of4", "run/s3")],
            Shards = new(4, null, 4, [Red(1, "test.s1of4"), Red(2, "test.s2of4"), Red(3, null), new LegShard(4, 4, 1, 1, 1, "passed")], "94631fb7167375ad"),
        };
        var elsewhere = here with
        {
            HostRunId = RunId.New(),
            LogBroughtBack = "home/s2",
            Shards = here.Shards with { Ran = [Red(1, "test.s1of4", "home/s1"), Red(2, "test.s2of4", "home/s2"), Red(3, "test.s3of4")] },
        };

        Assert.Equal<PhaseLogFile>([new("test.s2of4", "run/s2"), new("test.s1of4", "run/s1")], Report(here).Lines.Single().FailingLogs);
        Assert.Equal<PhaseLogFile>([new("test.s2of4", "home/s2"), new("test.s1of4", "home/s1")], Report(elsewhere).Lines.Single().FailingLogs);
        Assert.Equal<PhaseLogFile>([new("test.s1of4", "run/s1")], Report(here with { TailPhase = null }).Lines.Single().FailingLogs.Take(1));
        Assert.Equal(
            [
                "  s1of4  failed in 1s, 1 unit(s) holding 1 test(s): it exited 1, the whole in 'home/s1'",
                "  s2of4  failed in 1s, 1 unit(s) holding 1 test(s): it exited 1, the whole in 'home/s2'",
                "  s3of4  failed in 1s, 1 unit(s) holding 1 test(s): it exited 1",
            ],
            Report(elsewhere).Render().Where(row => row.StartsWith("  s", StringComparison.Ordinal)));

        using var json = JsonDocument.Parse(Report(elsewhere).ToJson(cancelled: false, unfinished: [], shown: text => text.Replace("home", "~", StringComparison.Ordinal)));

        Assert.Equal("~/s1", json.RootElement.GetProperty("legs")[0].GetProperty("shards").GetProperty("ran")[0].GetProperty("logBroughtBack").GetString());
    }

    /// <summary>
    /// One shard run alone is in the document as the one it was, of those asked for; and its leg's line says what its units
    /// were dealt from, which the line of each other one says too wherever they were dealt alike.
    /// </summary>
    [Fact]
    public void AShardRunAlone_IsSaidAsTheOneItWas_WithWhatItsUnitsWereDealtFrom()
    {
        var alone = new LegShards(4, 2, 9, [new LegShard(2, 4, 3, 12, 1, "passed")], "94631fb7167375ad");
        var report = Report(Entry() with { Shards = alone });
        var document = report.ToJson(cancelled: false, unfinished: []);

        using var json = JsonDocument.Parse(document);
        var shards = json.RootElement.GetProperty("legs")[0].GetProperty("shards");

        Assert.Equal((4, 2, 9), (shards.GetProperty("asked").GetInt32(), shards.GetProperty("shard").GetInt32(), shards.GetProperty("units").GetInt32()));
        Assert.Equal("94631fb7167375ad", shards.GetProperty("listing").GetString());
        Assert.Contains(report.Render(), row => row.EndsWith("test exited 1; shard 2 of 4, 3 unit(s) of its 9 (listing 94631fb7167375ad)", StringComparison.Ordinal));
        Assert.Equal(alone, LedgerDocument.Read(document)!.Legs!.Single().Entry(text => text).Shards);
        Assert.NotEqual(alone, alone with { Listing = "a77a30f87849f711" });
        Assert.NotEqual(Split.Ran[1], Split.Ran[1] with { Undealt = null });
    }

    /// <summary>Shards that ran one at a time say so, and why, on their leg's line and in the document, which is read back with it; others say nothing of it.</summary>
    [Fact]
    public void ShardsThatRanOneAtATime_SayWhy()
    {
        var one = Split with { OneAtATime = "its runs share a cache" };
        var report = Report(Entry() with { Shards = one });
        var document = report.ToJson(cancelled: false, unfinished: []);

        using var json = JsonDocument.Parse(document);

        Assert.Contains(
            report.Render(),
            row => row.EndsWith("test exited 1; 3 shard(s) of the 4 asked for: its 3 unit(s) can be dealt to no more, one at a time: its runs share a cache", StringComparison.Ordinal));
        Assert.Equal("its runs share a cache", json.RootElement.GetProperty("legs")[0].GetProperty("shards").GetProperty("oneAtATime").GetString());
        Assert.Equal(one, LedgerDocument.Read(document)!.Legs!.Single().Entry(text => text).Shards);
        Assert.NotEqual(Split, one);
        Assert.Equal("3 shard(s) of 3 unit(s)", (Split with { Asked = 3 }).Describe());
    }

    /// <summary>
    /// Shards held to their whole command have a line of it after theirs, with what it came to, its time, how many tests it
    /// reported and why it did not pass; and their leg's line says that they ran what it does where that was shown, and
    /// nothing of it where it was not.
    /// </summary>
    [Fact]
    public void TheWholeCommand_HasItsLineAfterTheShards()
    {
        static IEnumerable<string> Rows(LegWhole whole)
            => Report(Entry() with { Shards = Split with { Whole = whole } }).Render().SkipWhile(row => !row.StartsWith("linux: ", StringComparison.Ordinal)).Where((_, at) => at is 0 or 4);

        Assert.Equal(
            [
                "linux: 3 shard(s) of the 4 asked for: its 3 unit(s) can be dealt to no more, shown to run the 12 test(s) the whole command does",
                "  whole  passed in 1m01s, 12 test(s)",
            ],
            Rows(new LegWhole(12, 61.25, "passed")));
        Assert.Equal(
            [
                "linux: 3 shard(s) of the 4 asked for: its 3 unit(s) can be dealt to no more",
                "  whole  failed in 2s, 12 test(s): the shards did not run 1 test(s) as it did: Late",
            ],
            Rows(Otherwise));
    }

    /// <summary>
    /// The document holds the whole command under its leg's shards - every test each side ran that the other did not among
    /// it, and why it did not pass as this machine shows a text - and is read back with it, its reason as any text another
    /// machine wrote is. Shards held to nothing have no member of it, and are not those that were.
    /// </summary>
    [Fact]
    public void TheDocument_HoldsTheWholeCommand_AndIsReadBackWithIt()
    {
        var held = Split with { Whole = Otherwise with { LogBroughtBack = "home/whole" } };
        var document = Report(Entry() with { Shards = held }).ToJson(
            cancelled: false,
            unfinished: [],
            shown: text => text.Replace("home", "~", StringComparison.Ordinal).Replace("the shards", "they", StringComparison.Ordinal));

        using var json = JsonDocument.Parse(document);

        Assert.Equal(
            """{"tests":12,"seconds":2,"verdict":"failed","detail":"they did not run 1 test(s) as it did: Late","missed":["Late"],"added":["Early","Other"],"phase":"test.whole","logBroughtBack":"~/whole"}""",
            JsonSerializer.Serialize(json.RootElement.GetProperty("legs")[0].GetProperty("shards").GetProperty("whole"), Plain));

        var read = LedgerDocument.Read(Report(Entry() with { Shards = held }).ToJson(cancelled: false, unfinished: []))!.Legs!.Single();

        Assert.Equal(held, read.Entry(text => text).Shards);
        Assert.Equal("SAID", read.Entry(_ => "SAID").Shards!.Whole!.Detail);
        Assert.NotEqual(Split, held);
        Assert.NotEqual(Otherwise, Otherwise with { Missed = null });
        Assert.NotEqual(Otherwise, Otherwise with { Added = ["Early"] });
    }

    /// <summary>
    /// The whole command's log is one of its leg's failing logs where it did not pass, after its shards', and is said on
    /// its line: the leg's own where this machine ran it, and the one brought back where another did.
    /// </summary>
    [Fact]
    public void TheWholeCommandsLog_IsOneOfTheLegsFailingLogs()
    {
        var passed = new LegShard(1, 2, 1, 1, 1, "passed");
        var here = Entry() with
        {
            TailPhase = "build",
            Logs = [new("build", "run/build"), new("test.whole", "run/whole")],
            Shards = new(2, null, 2, [passed, passed with { Index = 2 }], "94631fb7167375ad", Whole: Otherwise),
        };
        var elsewhere = here with { HostRunId = RunId.New(), LogBroughtBack = "home/build", Shards = here.Shards with { Whole = Otherwise with { LogBroughtBack = "home/whole" } } };

        Assert.Equal<PhaseLogFile>([new("build", "run/build"), new("test.whole", "run/whole")], Report(here).Lines.Single().FailingLogs);
        Assert.Equal<PhaseLogFile>([new("test.whole", "run/whole")], Report(here with { TailPhase = "test.whole" }).Lines.Single().FailingLogs);
        Assert.Equal<PhaseLogFile>([new("build", "home/build"), new("test.whole", "home/whole")], Report(elsewhere).Lines.Single().FailingLogs);
        Assert.Contains("  whole  failed in 2s, 12 test(s): the shards did not run 1 test(s) as it did: Late, the whole in 'home/whole'", Report(elsewhere).Render());
    }

    /// <summary>
    /// A leg whose tests were not split says nothing of shards: not on its line, below the table, in the document or in a
    /// step's measure.
    /// </summary>
    [Fact]
    public void ALegWhoseTestsWereNotSplit_SaysNothingOfShards()
    {
        var entry = Entry() with { Shards = null };
        var report = Report(entry);

        Assert.DoesNotContain(report.Render(), row => row.Contains("shard", StringComparison.Ordinal));
        Assert.DoesNotContain("shards", report.ToJson(cancelled: false, unfinished: []), StringComparison.Ordinal);
        Assert.Equal("linux: failed (test exited 1)", Assert.Single(new LegFinished("test", entry).TextForms()).Text);
        Assert.Null(FlowStepLeg.Of(report.Lines.Single()).Shards);
    }

    /// <summary>
    /// A workflow step's measure keeps each shard of the leg with its time and verdict, in order, as its ledger did; two
    /// legs' records are the same only where their shards are.
    /// </summary>
    [Fact]
    public void AStepsMeasure_KeepsEachShardsTimeAndVerdict()
    {
        var measured = FlowStepLeg.Of(Report(Entry()).Lines.Single());
        var again = FlowStepLeg.Of(Report(Entry()).Lines.Single());

        Assert.Equal(
            [
                new FlowStepShard(1, 3, 61.25, "passed", 1),
                new FlowStepShard(2, 3, 3, "failed", 1),
                new FlowStepShard(3, 3, 0, "not-admitted", 1),
            ],
            measured.Shards!);
        Assert.Equal(measured, again);
        Assert.Equal(measured.GetHashCode(), again.GetHashCode());
        Assert.NotEqual(measured, again with { Shards = [.. again.Shards!.Skip(1)] });
        Assert.NotEqual(measured, again with { Shards = null });
        Assert.NotEqual(again with { Shards = null }, measured);
        Assert.Null(measured.Problem());
        Assert.Equal("the leg 'linux' holds a negative time", (measured with { Shards = [new FlowStepShard(1, 1, -1, "passed", 1)] }).Problem());
    }

    private static LegEntry Entry() => new()
    {
        Leg = "linux",
        Verdict = LegVerdict.Failed,
        Detail = "test exited 1",
        Duration = TimeSpan.FromSeconds(70),
        Shards = Split,
    };

    private static LedgerReport Report(LegEntry entry) => LedgerReport.From([entry], durationWarningFactor: 0);
}
