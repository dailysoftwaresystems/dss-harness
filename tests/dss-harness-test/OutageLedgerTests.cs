using System.Text.Json;
using DssHarness.Core.Execution;
using DssHarness.Core.Hosts;
using DssHarness.Core.Waiting;

namespace DssHarness.Tests;

/// <summary>
/// Each try a leg's work made of an ssh host lost under it, in its records: kept in the leg's records and for its line as
/// it is made, put on that line whatever made it, and told - on the line, in the ledger's data, and where it is kept.
/// </summary>
public sealed class OutageLedgerTests
{
    private const string Cause = "the connection to ssh pi ended while the work ran (exit 255): Connection to 192.0.2.10 closed by remote host";

    private static readonly HostOutage[] Spent =
    [
        new(HostOutageStage.Sync, 1, null, Cause, HostOutageCame.Lost),
        new(HostOutageStage.Sync, 2, 5, Cause, HostOutageCame.LostAgain),
        new(HostOutageStage.Sync, 3, 10, Cause, HostOutageCame.LostAgain),
        new(HostOutageStage.Sync, 4, 30, Cause, HostOutageCame.LostAgain),
        new(HostOutageStage.Sync, 4, null, null, HostOutageCame.Spent),
    ];

    /// <summary>
    /// The tries kept for a leg as they are made go on its line, after any the line carried itself, however that line was
    /// made - by the executor, for a sync spent before the leg's work began - and each leg keeps only its own.
    /// </summary>
    [Fact]
    public void TriesKeptAsTheyAreMade_GoOnTheLegsLine_HoweverThatLineIsMade()
    {
        var ledger = new LegLedger(new HarnessFactory().Output, "test");
        var carried = new HostOutage(HostOutageStage.Run, 1, null, Cause, HostOutageCame.Lost);

        foreach (var tried in Spent)
        {
            ledger.Outage("arm", tried);
        }

        ledger.Outage("pi", new HostOutage(HostOutageStage.BringBack, 1, null, Cause, HostOutageCame.Lost));
        ledger.Record(new LegEntry { Leg = "arm", Verdict = LegVerdict.SkippedUnavailable, Detail = "ssh pi: the host was lost 4 times", Outages = [carried] });
        ledger.Record(new LegEntry { Leg = "native", Verdict = LegVerdict.Passed });

        Assert.Equal([carried, .. Spent], ledger.Entries.Single(entry => entry.Leg == "arm").Outages);
        Assert.Empty(ledger.Entries.Single(entry => entry.Leg == "native").Outages);
    }

    /// <summary>
    /// A leg whose host had begun a run of it, and never handed its line back, says on its own line which command asks that host
    /// how far the run there had come; one no host began, and one that has its line, say nothing of it. Red where what the lost
    /// host still holds is left for the reader to look for.
    /// </summary>
    [Fact]
    public void ALineMadeForALostHost_NamesTheCommandThatAsksItHowFarItHadCome()
    {
        var ledger = new LegLedger(new HarnessFactory().Output, "test");
        var run = RunId.New();

        ledger.BegunThere("arm", run);
        ledger.BegunThere("done", run);
        ledger.Record(new LegEntry { Leg = "arm", Verdict = LegVerdict.SkippedUnavailable, Detail = "ssh pi: the host was lost 4 times." });
        ledger.Record(new LegEntry { Leg = "done", Verdict = LegVerdict.Passed, Detail = "12 tests passed", HostRunId = RunId.New() });
        ledger.Record(new LegEntry { Leg = "never", Verdict = LegVerdict.SkippedUnavailable, Detail = "ssh pi did not answer" });

        Assert.Equal(
            [
                $"ssh pi: the host was lost 4 times; how far its run there had come, 'dssharness read-run-state {run.Value} --hosts' tells once the host answers",
                "12 tests passed",
                "ssh pi did not answer",
            ],
            ledger.Entries.Select(entry => entry.Detail));
    }

    /// <summary>
    /// Each try is kept in its leg's records as it is made - on the disk before the next is made, one line to a try, in the
    /// shape the ledger's data gives it - and where it is kept goes on the leg's line and among the records the run tells
    /// of, a leg stopped with no line among them, in the order the first of each was kept.
    /// </summary>
    [Fact]
    public void EachTry_IsKeptInItsLegsRecordsAsItIsMade_AndWhereIsTold_LineOrNot()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var ledger = new LegLedger(harness.Output, "test", outageRecords: new OutageRecords(harness.FileSystem, temp.Path, harness.Output, "test"));
        var arm = new LegRecords(temp.Path, "arm").Outages;
        var pi = new LegRecords(temp.Path, "pi").Outages;
        string[] lines =
        [
            $$"""{"stage":"sync","try":1,"cause":"{{Cause}}","came":"lost"}""",
            $$"""{"stage":"sync","try":2,"waitedSeconds":5,"cause":"{{Cause}}","came":"lost-again"}""",
            $$"""{"stage":"sync","try":3,"waitedSeconds":10,"cause":"{{Cause}}","came":"lost-again"}""",
            $$"""{"stage":"sync","try":4,"waitedSeconds":30,"cause":"{{Cause}}","came":"lost-again"}""",
            """{"stage":"sync","try":4,"came":"spent"}""",
        ];

        ledger.Outage("pi", new HostOutage(HostOutageStage.BringBack, 1, null, Cause, HostOutageCame.Lost));

        for (var tried = 0; tried < Spent.Length; tried++)
        {
            ledger.Outage("arm", Spent[tried]);
            Assert.Equal(lines[..(tried + 1)], File.ReadAllLines(arm));
        }

        ledger.Record(new LegEntry { Leg = "arm", Verdict = LegVerdict.SkippedUnavailable });

        Assert.Equal(arm, Assert.Single(ledger.Entries).OutagesRecord);
        Assert.Equal([("pi", pi), ("arm", arm)], ledger.Build(0).OutageRecords);
        Assert.Equal([$$"""{"stage":"bring-back","try":1,"cause":"{{Cause}}","came":"lost"}"""], File.ReadAllLines(pi));
    }

    /// <summary>
    /// The run's watch is told where a leg's tries are kept once, as the first of them is kept, before any line of the leg's
    /// is recorded - so a record of the run kept as it goes names each file as the run's end does - and never of a leg none
    /// of whose tries could be kept.
    /// </summary>
    [Fact]
    public void WhereALegsTriesAreKept_IsToldTheWatchOnce_AsTheFirstIsKept()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var watch = new OutagesWatch();
        var ledger = new LegLedger(harness.Output, "test", watch: watch, outageRecords: new OutageRecords(harness.FileSystem, temp.Path, harness.Output, "test"));
        var unkept = new LegRecords(temp.Path, "pi");

        File.WriteAllText(unkept.Directory, "a file where the leg's records go");

        ledger.Outage("arm", Spent[0]);

        Assert.Equal([("arm", new LegRecords(temp.Path, "arm").Outages)], watch.Kept);

        ledger.Outage("arm", Spent[1]);
        ledger.Outage("pi", Spent[0]);

        Assert.Equal([("arm", new LegRecords(temp.Path, "arm").Outages)], watch.Kept);
    }

    /// <summary>
    /// A try that cannot be written to its leg's records - a file where the leg's directory of records goes - is said,
    /// naming the file and why, and stays on the leg's line; no file is told for a leg none of whose tries was kept.
    /// </summary>
    [Fact]
    public void ATryThatCannotBeKept_IsSaid_AndStaysOnTheLegsLine_NoFileTold()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var ledger = new LegLedger(harness.Output, "test", outageRecords: new OutageRecords(harness.FileSystem, temp.Path, harness.Output, "test"));
        var records = new LegRecords(temp.Path, "arm");

        File.WriteAllText(records.Directory, "a file where the leg's records go");

        var refused = Assert.ThrowsAny<IOException>(() => harness.FileSystem.CreateDirectory(records.Directory));

        ledger.Outage("arm", Spent[0]);
        ledger.Record(new LegEntry { Leg = "arm", Verdict = LegVerdict.Passed });

        var entry = Assert.Single(ledger.Entries);

        Assert.Equal([Spent[0]], entry.Outages);
        Assert.Null(entry.OutagesRecord);
        Assert.Empty(ledger.Build(0).OutageRecords);
        Assert.Contains(
            $"test: WARN - arm: try 1 of its sync on a lost host could not be kept in '{records.Outages}': {refused.Message.TrimEnd().TrimEnd('.')}.",
            Said(harness));
    }

    /// <summary>
    /// A leg's tries are said on its line - how many times the host was lost, what each stage's last try came to, and where
    /// every try is kept - and in the ledger's data: beneath the leg in its file's shape, and where each leg's tries are kept
    /// beside the legs, a leg with no line among them, each cause and file told as the data tells a text of the harness's
    /// own. Read back, the line holds them as they were, each cause read as another machine's text is, and the report names
    /// where each leg's tries are kept as the run that wrote it named them, on the leg's line and beside the legs.
    /// </summary>
    [Fact]
    public void ALegsTries_AreSaidOnItsLine_AndInTheLedgersData_AndReadBackAsTheyWere()
    {
        const string Record = "/runs/r1/arm/outages.jsonl";
        HostOutage[] tries =
        [
            new(HostOutageStage.Sync, 1, null, Cause, HostOutageCame.Lost),
            new(HostOutageStage.Sync, 2, 5, null, HostOutageCame.StartedAgain),
            new(HostOutageStage.Run, 1, null, Cause, HostOutageCame.Lost),
            new(HostOutageStage.Run, 2, 5, null, HostOutageCame.Reattached),
        ];

        var kept = new LegOutageRecords();
        kept.Keep("arm", Record);
        kept.Keep("pi", "/runs/r1/pi/outages.jsonl");

        var report = LedgerReport.From(
            [new LegEntry { Leg = "arm", Verdict = LegVerdict.Passed, Detail = "412 tests", Outages = tries, OutagesRecord = Record }],
            durationWarningFactor: 0,
            outageRecords: kept);

        Assert.EndsWith(
            $"412 tests; lost the host twice (sync started-again, run reattached), its tries in '{Record}'",
            report.Render()[1],
            StringComparison.Ordinal);

        var json = report.ToJson(
            cancelled: false,
            unfinished: [],
            shown: text => text.Replace("192.0.2.10", "host-a", StringComparison.Ordinal).Replace("/runs/", "~/runs/", StringComparison.Ordinal));

        using var document = JsonDocument.Parse(json);

        Assert.Equal(
            ["stage: run", "try: 2", "waitedSeconds: 5", "came: reattached"],
            document.RootElement.GetProperty("legs")[0].GetProperty("outages")[3].EnumerateObject().Select(member => $"{member.Name}: {member.Value}"));
        Assert.Equal(
            ["arm: ~/runs/r1/arm/outages.jsonl", "pi: ~/runs/r1/pi/outages.jsonl"],
            document.RootElement.GetProperty("outageRecords").EnumerateArray().Select(kept => $"{kept.GetProperty("leg").GetString()}: {kept.GetProperty("record").GetString()}"));

        var back = LedgerDocument.Read(json)!.Report(said => said.Replace("host-a", "host-b", StringComparison.Ordinal), durationWarningFactor: 0);
        var read = Assert.Single(back.Lines);
        var readCause = Cause.Replace("192.0.2.10", "host-b", StringComparison.Ordinal);

        Assert.Equal([.. tries.Select(tried => tried with { Cause = tried.Cause is null ? null : readCause })], read.Outages);
        Assert.Equal("~/runs/r1/arm/outages.jsonl", read.OutagesRecord);
        Assert.Equal([("arm", "~/runs/r1/arm/outages.jsonl"), ("pi", "~/runs/r1/pi/outages.jsonl")], back.OutageRecords);
        Assert.EndsWith(
            "412 tests; lost the host twice (sync started-again, run reattached), its tries in '~/runs/r1/arm/outages.jsonl'",
            back.Render()[1],
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Every kind of try a stage's tries record - each way they record one, with every end a try that reached the host comes
    /// to, the one a stage made again whole comes to among them - is read back as it was written, from the leg's line in the
    /// ledger and from each line of its records alike: no record this build writes is one its reader refuses, and every end a
    /// try can come to is among them.
    /// </summary>
    [Fact]
    public void EveryKindOfTryRecorded_IsReadBackAsItWasWritten_FromTheLedgerAndFromItsRecords()
    {
        var made = new List<HostOutage>();
        var clock = new ManualClock();
        var tries = HostOutageTries.Of(new HostStage(HostOutageStage.Run, HostId.Ssh("pi"), new HostWork("its run on ssh pi"), _ => { }, made.Add), clock);

        tries.Lost(1, null, Cause, came: null);
        tries.Lost(2, 5, Cause, came: null);

        foreach (var reached in Enum.GetValues<HostRunState>().Select(HostOutages.Came).OfType<HostOutageCame>())
        {
            tries.Lost(3, 10, Cause, reached);
            tries.Came(3, 10, reached);
        }

        tries.Final(4, 30, "the key ssh pi showed is not the one known for it, so ssh refused it (exit 255): Host key verification failed");
        _ = tries.GoneAgain(4, 5);
        clock.Advance(TimeSpan.FromSeconds(3));
        Assert.True(tries.Stopped(5));
        _ = tries.Unanswered(new RetryEnd<bool>(RetryEndKind.Spent, false, 5, Cause), CancellationToken.None);

        Assert.Equal(Enum.GetValues<HostOutageCame>(), made.Select(tried => tried.Came).Distinct().Order());

        var report = LedgerReport.From(
            [new LegEntry { Leg = "arm", Verdict = LegVerdict.Passed, Detail = "412 tests", Outages = made }],
            durationWarningFactor: 0);
        var ledger = LedgerDocument.Read(report.ToJson(cancelled: false, unfinished: []))!.Report(said => said, durationWarningFactor: 0);
        var lines = made.Select(tried => Assert.Single(
            Assert.Single(
                LedgerDocument.Read($$"""{"legs":[{"leg":"arm","verdict":"passed","outages":[{{LedgerReport.OutageJson(tried)}}]}]}""")!
                    .Report(said => said, durationWarningFactor: 0).Lines).Outages!));

        Assert.Equal(made, Assert.Single(ledger.Lines).Outages);
        Assert.Equal(made, lines);
    }

    /// <summary>
    /// A ledger read back whose line names a try that is no kind of try a stage makes - one that came to <c>lost</c> with no
    /// cause - is refused, naming the leg, before anything counts it.
    /// </summary>
    [Fact]
    public void ALedgerReadBack_RefusesATryThatIsNoKindOfTry_NamingTheLeg()
    {
        var document = LedgerDocument.Read("""{"legs":[{"leg":"arm","verdict":"passed","outages":[{"stage":"run","try":1,"came":"lost"}]}]}""")!;

        var refused = Assert.Throws<JsonException>(() => document.Report(said => said, durationWarningFactor: 0));

        Assert.Equal("its tries of a lost host of leg 'arm': try 1 of its run came to 'lost' with no cause", refused.Message);
    }

    /// <summary>
    /// A ledger read back whose record lacks a member it must have - a try's stage, number or end, a kept record's leg, a
    /// set-up's name, a phase's name - is refused, saying where in the document it was wanted: never read as the first
    /// stage or end there is, nor as nothing for something to fail on later.
    /// </summary>
    [Theory]
    [InlineData("""{"legs":[{"leg":"arm","outages":[{"try":1,"cause":"c","came":"lost"}]}]}""", "stage", "$.legs[0].outages[0]")]
    [InlineData("""{"legs":[{"leg":"arm","outages":[{"stage":"run","cause":"c","came":"lost"}]}]}""", "try", "$.legs[0].outages[0]")]
    [InlineData("""{"legs":[{"leg":"arm","outages":[{"stage":"run","try":1,"cause":"c"}]}]}""", "came", "$.legs[0].outages[0]")]
    [InlineData("""{"legs":[],"outageRecords":[{"record":"/runs/r1/arm/outages.jsonl"}]}""", "leg", "$.outageRecords[0]")]
    [InlineData("""{"legs":[],"outageRecords":[{"leg":"arm"}]}""", "record", "$.outageRecords[0]")]
    [InlineData("""{"legs":[],"setUpsLeftRunning":[{"setUp":"db"}]}""", "leg", "$.setUpsLeftRunning[0]")]
    [InlineData("""{"legs":[],"setUpsLeftRunning":[{"leg":"arm"}]}""", "setUp", "$.setUpsLeftRunning[0]")]
    [InlineData("""{"legs":[{"leg":"arm","phases":[{"durationSeconds":1.5}]}]}""", "phase", "$.legs[0].phases[0]")]
    public void ALedgerReadBackWhoseRecordLacksAMemberItMustHave_IsRefused_SayingWhere(string document, string member, string where)
    {
        var refused = Assert.Throws<JsonException>(() => LedgerDocument.Read(document));

        Assert.Equal($"what must be given is missing: '{member}', at {where}", refused.Message);
    }

    /// <summary>
    /// A ledger read back that holds null where a record declares a member never null - a kept record's leg - is refused
    /// where the null stands, the line and the byte after it, never read as a leg with no name for something to fail on later.
    /// </summary>
    [Fact]
    public void ALedgerReadBackHoldingNullWhereNoneMayBe_IsRefused_WhereItStands()
    {
        var refused = Assert.Throws<JsonException>(() => LedgerDocument.Read("""{"legs":[],"outageRecords":[{"leg":null,"record":"/runs/r1/arm/outages.jsonl"}]}"""));

        Assert.Equal(
            ("'leg' is null; give it a value or remove it, at $.outageRecords[0].leg",
                "$.outageRecords[0].leg",
                (long?)0,
                (long?)39),
            (refused.Message, refused.Path, refused.LineNumber, refused.BytePositionInLine));
    }

    /// <summary>
    /// A ledger read back that holds a null item in a list - a kept record that is none - is refused where the item stands,
    /// never read as a record for whatever reads it to fail on later.
    /// </summary>
    [Fact]
    public void ALedgerReadBackHoldingANullItem_IsRefused_WhereItStands()
    {
        var refused = Assert.Throws<JsonException>(() => LedgerDocument.Read("""{"legs":[],"outageRecords":[null]}"""));

        Assert.Equal("Item 0 of a list is null; a list in this file cannot contain null, at $.outageRecords[0]", refused.Message);
    }

    /// <summary>
    /// Where a leg's tries were kept is kept once a leg - the first named for it standing, its name compared as a ledger
    /// compares legs' names - in the order each leg was first named, so no report names a leg's tries twice.
    /// </summary>
    [Fact]
    public void ALegsOutageRecord_IsKeptOnce_TheFirstStanding_InTheOrderFirstNamed()
    {
        var kept = new LegOutageRecords();

        Assert.True(kept.Keep("arm", "/runs/r1/arm/outages.jsonl"));
        Assert.True(kept.Keep("pi", "/runs/r1/pi/outages.jsonl"));
        Assert.False(kept.Keep("ARM", "/runs/r2/arm/outages.jsonl"));

        Assert.Equal([("arm", "/runs/r1/arm/outages.jsonl"), ("pi", "/runs/r1/pi/outages.jsonl")], kept.Kept);
        Assert.Equal("/runs/r1/arm/outages.jsonl", kept.Of("Arm"));
        Assert.Null(kept.Of("x86"));
    }

    /// <summary>A watch that keeps where each leg's tries were told kept, in order, and nothing else.</summary>
    private sealed class OutagesWatch : ILegRunWatch
    {
        /// <summary>Each leg and its file, as told.</summary>
        public List<(string Leg, string Record)> Kept { get; } = [];

        public void Began(RunId run, string runDirectory)
        {
        }

        public void Placed(IReadOnlyList<LegPlace> legs)
        {
        }

        public void CopyMade(string leg)
        {
        }

        public void Ended(LegEntry line)
        {
        }

        public void OutagesKept(string leg, string record) => Kept.Add((leg, record));

        public void Admitting(string leg, string asking, AdmissionTold told)
        {
        }
    }

    /// <summary>Each line the run said, on either stream, in order.</summary>
    private static List<string> Said(HarnessFactory harness)
        => [.. (harness.StandardOutput.ToString() + harness.StandardError.ToString()).Split('\n').Select(line => line.TrimEnd('\r'))];
}
