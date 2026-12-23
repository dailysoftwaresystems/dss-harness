using System.Text;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// A run's own record of its legs, <c>run.jsonl</c>: one line appended for each thing the run tells, whole whichever thread
/// tells it, read back strictly, and never a reason to lose the run.
/// </summary>
public sealed class RunLogTests
{
    private static readonly RunId Run = RunId.Parse("20260930-163214-0a1b2c3d");

    /// <summary>
    /// Each thing the run tells its watch is one line of the record, in the order told, with how long after the run began by
    /// the monotonic clock - what was told before the run had its directory after the line that says it began - and the
    /// caller's own watch is told each as well.
    /// </summary>
    [Fact]
    public void EachThingTheRunTells_IsOneLineAppended_InTheOrderTold()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new ManualClock();
        var watch = new Heard();
        using var log = new RunLog(harness.FileSystem, harness.Output, clock, "test", watch);

        log.Ended(new LegEntry { Leg = "win", Verdict = LegVerdict.SkippedUnavailable, Detail = "no host" });
        Assert.False(File.Exists(RunLog.FileOf(temp.Path)));

        clock.Advance(TimeSpan.FromSeconds(1.5));
        log.Began(Run, temp.Path);
        log.Placed([new LegPlace("native", InACopy: true), new LegPlace("arm", InACopy: true) { Host = "ssh pi" }]);
        clock.Advance(TimeSpan.FromSeconds(1));
        log.CopyMade("native");
        log.Admitting("native", "native/1of2", new AdmissionTold(AdmissionStage.Queue, new QueueAhead(DispatchClassName.Heavy, ["local/them"])));
        log.HostRunNamed("arm", HostId.Ssh("pi"), Run, "~/repo");
        log.OutagesKept("arm", "/runs/arm/outages.jsonl");
        log.End(HarnessExit.Cancelled, "Interrupted.", unfinished: ["native", "arm"]);
        log.CopyMade("arm");

        var lines = File.ReadAllLines(RunLog.FileOf(temp.Path));

        Assert.Equal(
            [
                """{"kind":"Began","seconds":0,"schema":1,"run":"20260930-163214-0a1b2c3d","command":"test","at":"2026-09-30T16:32:15.5+00:00","stamp":0}""",
                """{"kind":"Placed","seconds":1.5,"legs":[{"leg":"native","inACopy":true},{"leg":"arm","inACopy":true,"host":"ssh pi"}]}""",
                """{"kind":"CopyMade","seconds":2.5,"leg":"native"}""",
                """{"kind":"Admitting","seconds":2.5,"leg":"native","asking":"native/1of2","told":{"stage":"Queue","ahead":{"class":"Heavy","tenants":["local/them"]}}}""",
                """{"kind":"HostRun","seconds":2.5,"run":"20260930-163214-0a1b2c3d","leg":"arm","host":"ssh pi","tree":"~/repo"}""",
                """{"kind":"Outages","seconds":2.5,"leg":"arm","record":"/runs/arm/outages.jsonl"}""",
                """{"kind":"End","seconds":2.5,"exitCode":130,"summary":"Interrupted.","unfinished":["native","arm"]}""",
            ],
            [lines[0], .. lines[2..]]);
        Assert.StartsWith("""{"kind":"Ended","seconds":0,"leg":"win","line":{"leg":"win","verdict":"skipped-unavailable",""", lines[1], StringComparison.Ordinal);
        Assert.Equal(["ended win", "began", "placed native arm", "copy native", "admitting native/1of2", "host run arm", "outages arm", "copy arm"], watch.Said);
    }

    /// <summary>
    /// A leg's line in the record is the line the ledger writes of it, and the ledger's one reader reads it back: its verdict,
    /// its words, its count, each phase and its log.
    /// </summary>
    [Fact]
    public void ALegsLine_IsTheLedgersOwn_ReadBackByItsOneReader()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var entry = new LegEntry
        {
            Leg = "native",
            Verdict = LegVerdict.Failed,
            Detail = "2 of 9 tests failed",
            TestCount = 9,
            Phases = [new PhaseRecord("test", TimeSpan.FromSeconds(3.25), false)],
            Records = "/runs/native",
            Logs = [new PhaseLogFile("test", "/runs/native/test.log")],
        };

        using (var log = new RunLog(harness.FileSystem, harness.Output, new ManualClock(), "test", watch: null))
        {
            log.Began(Run, temp.Path);
            log.Ended(entry);
            log.End(HarnessExit.CommandFailed, "1 leg failed", LegVerdict.Failed);
        }

        var (lines, torn) = RunLog.Read(harness.FileSystem, temp.Path);
        var read = LedgerDocument.ReadLeg(lines[1].Line!).Entry(text => text);

        Assert.Null(torn);
        Assert.Equal([RunLogKind.Began, RunLogKind.Ended, RunLogKind.End], lines.Select(line => line.Kind));
        Assert.Equal((entry.Leg, entry.Verdict, entry.Detail, entry.TestCount, entry.Records), (read.Leg, read.Verdict, read.Detail, read.TestCount, read.Records));
        Assert.Equal(entry.Phases, read.Phases);
        Assert.Equal(entry.Logs, read.Logs);
        Assert.Equal((HarnessExit.CommandFailed, "failed", "1 leg failed"), (lines[2].ExitCode, lines[2].Verdict, lines[2].Summary));
    }

    /// <summary>
    /// Each phase of a leg's work is a line of the record as it begins - its log, in the run's directory, and whether the stamps
    /// beside it are its own - and one as it ends: the code its program ended in, the bound that stopped it, or that it was cut.
    /// One of a part kept apart - an arm - is the leg's all the same, and says whose it is.
    /// </summary>
    [Fact]
    public void ALegsPhases_AreLinesAsEachBeginsAndEnds_UnderTheLegsName()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        using var log = new RunLog(harness.FileSystem, harness.Output, new ManualClock(), "test", watch: null);
        var records = new LegRecords(temp.Path, "native");
        var build = new PhaseRequest { Leg = "native", Phase = "build", FileName = "make", LogFile = records.PhaseLog("build") };
        var test = build with
        {
            Phase = "test",
            LogFile = records.PhaseLog("test"),
            Reads = [ResultParsers.Of("ctest")!],
            Tests = new PhaseTests(LegTestsRun.Whole, () => [Path.Combine(records.Directory, "results", "junit.xml")]),
        };
        var arm = new PhaseRequest { Leg = records.Named("arms", "a1"), Phase = "test", FileName = "make", LogFile = PhaseLogs.In(records.Under("arms", "a1"), "test") };

        log.Began(Run, temp.Path);

        var phases = log.PhasesOf("native");

        phases.Began(build, logged: true, stamped: true, from: 90);
        phases.Ended(build, 2, PhaseStop.None, TimeSpan.FromSeconds(1.25));
        phases.Began(arm, logged: false, stamped: false, from: 0);
        phases.Ended(arm, null, PhaseStop.Silence, TimeSpan.FromSeconds(9));
        phases.Began(arm, logged: true, stamped: false, from: 91);
        phases.Cut(arm);
        phases.Began(test, logged: true, stamped: true, from: 92);
        phases.Began(test with { Tests = new PhaseTests(LegTestsRun.Shard, () => [], Dealt: 4) }, logged: false, stamped: true, from: 0);
        phases.Ended(test, 0, PhaseStop.None, TimeSpan.FromSeconds(1));
        phases.Ended(test with { Tests = new PhaseTests(LegTestsRun.Whole, () => throw new HarnessException(HarnessExit.FileFailed, "no")) }, 0, PhaseStop.None, TimeSpan.FromSeconds(1));

        Assert.Equal(
            [
                """{"kind":"Phase","seconds":0,"leg":"native","phase":"build","log":"native/build.log","from":90,"stamped":true}""",
                """{"kind":"PhaseEnded","seconds":0,"leg":"native","phase":"build","took":1.25,"exitCode":2}""",
                """{"kind":"Phase","seconds":0,"leg":"native","of":"native/arms/a1","phase":"test","stamped":false}""",
                """{"kind":"PhaseEnded","seconds":0,"leg":"native","of":"native/arms/a1","phase":"test","stop":"Silence","took":9}""",
                """{"kind":"Phase","seconds":0,"leg":"native","of":"native/arms/a1","phase":"test","log":"native/arms/a1/test.log","from":91,"stamped":false}""",
                """{"kind":"PhaseEnded","seconds":0,"leg":"native","of":"native/arms/a1","phase":"test","stop":"Cut"}""",
                """{"kind":"Phase","seconds":0,"leg":"native","phase":"test","log":"native/test.log","from":92,"stamped":true,"reads":["ctest"],"tests":"Whole"}""",
                """{"kind":"Phase","seconds":0,"leg":"native","phase":"test","stamped":true,"reads":["ctest"],"tests":"Shard","dealt":4}""",
                """{"kind":"PhaseEnded","seconds":0,"leg":"native","phase":"test","reports":["native/results/junit.xml"],"took":1,"exitCode":0}""",
                """{"kind":"PhaseEnded","seconds":0,"leg":"native","phase":"test","took":1,"exitCode":0}""",
            ],
            LinesBeside(harness, RunLog.FileOf(temp.Path))[1..]);
        Assert.Equal(arm.LogFile, RunLog.LogIn(temp.Path, RunLog.Read(harness.FileSystem, temp.Path).Lines[^6].Log!));
    }

    /// <summary>
    /// The lines of a record its writer still holds open, read as every reader of the tool's reads one beside its writer: by
    /// an open that lets the writer go on writing, which one of the runtime's own <c>File.ReadAllLines</c> does not, and
    /// Windows refuses it.
    /// </summary>
    private static string[] LinesBeside(HarnessFactory harness, string file)
    {
        using var read = new StreamReader(harness.FileSystem.OpenRead(file));

        return read.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>Legs that tell the run at once leave every line whole, each once: the record has one writer at a time.</summary>
    [Fact]
    public void LegsTellingAtOnce_LeaveEveryLineWhole()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        using (var log = new RunLog(harness.FileSystem, harness.Output, TimeProvider.System, "test", watch: null))
        {
            log.Began(Run, temp.Path);

            var legs = Enumerable.Range(0, 8)
                .Select(leg => TestThread.Start(() =>
                {
                    for (var unit = 0; unit < 50; unit++)
                    {
                        log.Admitting($"leg{leg}", $"leg{leg}/{unit}", new AdmissionTold(AdmissionStage.Taken));
                    }
                }))
                .ToList();

            legs.ForEach(leg => leg.Join());
        }

        var (lines, torn) = RunLog.Read(harness.FileSystem, temp.Path);

        Assert.Null(torn);
        Assert.Equal(
            Enumerable.Range(0, 8).SelectMany(leg => Enumerable.Range(0, 50).Select(unit => $"leg{leg}/{unit}")),
            lines.Skip(1).GroupBy(line => line.Leg, StringComparer.Ordinal).OrderBy(leg => leg.Key, StringComparer.Ordinal).SelectMany(leg => leg.Select(line => line.Asking!)));
        Assert.Equal(lines.Select(line => line.Seconds).Order(), lines.Select(line => line.Seconds));
    }

    /// <summary>What the record costs is the sum of its lines: each is appended once, and none before it is written again.</summary>
    [Theory]
    [InlineData(10)]
    [InlineData(200)]
    public void WhatIsWritten_IsTheSumOfItsLines(int told)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var files = new Counted(harness.FileSystem);

        using (var log = new RunLog(files, harness.Output, new ManualClock(), "test", watch: null))
        {
            log.Began(Run, temp.Path);

            for (var at = 0; at < told; at++)
            {
                log.CopyMade("native");
            }
        }

        Assert.Equal(told + 1, files.Lines);
        Assert.Equal(new FileInfo(RunLog.FileOf(temp.Path)).Length, files.Bytes);
    }

    /// <summary>
    /// A line the file system refuses loses nothing of the run: it is said once however many are refused, and written with the
    /// next that is taken, in its place - so the record is never missing a line between two.
    /// </summary>
    [Fact]
    public void ALineRefused_IsSaidOnce_AndWrittenBeforeTheNextOneTaken()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var files = new WriteFailsOnce(harness.FileSystem, RunLog.FileName, "CopyMade", new IOException("There is not enough space on the disk."), times: 2);
        var file = RunLog.FileOf(temp.Path);

        using (var log = new RunLog(files, harness.Output, new ManualClock(), "test", watch: null))
        {
            log.Began(Run, temp.Path);
            log.CopyMade("one");
            log.CopyMade("two");
            Assert.Single(LinesBeside(harness, file));
            log.CopyMade("three");
        }

        Assert.Equal([null, "one", "two", "three"], RunLog.Read(harness.FileSystem, temp.Path).Lines.Select(line => line.Leg));
        Assert.Equal(
            $"test: WARN - the run's own record '{file}' could not take a line: There is not enough space on the disk. The run works on, and each line it "
                + "tells is tried again with the next; until one is taken, whoever reads the run's state there finds it as it last stood." + Environment.NewLine,
            harness.StandardError.ToString());
    }

    /// <summary>
    /// The record is read as strictly as any of a run's: a line that is none of its kinds, stands where it cannot, or lacks what
    /// its kind is told by is refused by its number.
    /// </summary>
    [Theory]
    [InlineData("""{"kind":"CopyMade","seconds":0,"leg":"native"}""", 1, "it tells CopyMade, and a run's record says first that the run began")]
    [InlineData("""{"kind":"Began","seconds":0,"schema":2,"run":"r","command":"test","at":"2026-09-30T16:32:14+00:00","stamp":0}""", 1, "its schema is 2, and this build reads 1")]
    [InlineData("""{"kind":"Began","seconds":0,"schema":1,"run":"r","command":"test","at":"2026-09-30T16:32:14+00:00"}""", 1, "it tells Began and holds no 'stamp'")]
    [InlineData(First + "\n" + First, 2, "the run began before it")]
    [InlineData(First + "\n" + """{"kind":"Ended","seconds":0,"leg":"native"}""", 2, "it tells Ended and holds no 'line'")]
    [InlineData(First + "\n" + """{"kind":"PhaseEnded","seconds":0,"leg":"native","phase":"test"}""", 2, "it tells PhaseEnded and holds no 'stop'")]
    [InlineData(First + "\n" + """{"kind":"PhaseEnded","seconds":0,"leg":"native","phase":"test","stop":"9"}""", 2, "its phase was ended by '9', which ends none")]
    [InlineData(First + "\n" + """{"kind":"Phase","seconds":0,"leg":"native","phase":"test","stamped":true,"tests":"9"}""", 2, "its phase runs '9' of its leg's tests, which says none")]
    [InlineData(First + "\n" + """{"kind":"Phase","seconds":0,"leg":"native","phase":"test","stamped":true,"tests":"Shard"}""", 2, "it tells Phase and holds no 'dealt'")]
    [InlineData(First + "\n" + """{"kind":"Phase","seconds":0,"leg":"native","phase":"test","stamped":true,"reads":["nunit"]}""", 2, "a phase's log is read by 'nunit', a parser this build has none of")]
    [InlineData(First + "\n" + Last + "\n" + """{"kind":"CopyMade","seconds":0,"leg":"native"}""", 3, "it tells CopyMade, and the run had ended")]
    [InlineData(First + "\n" + """{"kind":"99","seconds":0,"leg":"native"}""", 2, "it tells '99', which no run's record holds")]
    public void ALineThatDoesNotRead_IsRefusedByItsNumber(string text, int line, string why)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var file = temp.WriteFile(RunLog.FileName, text + "\n");

        var refused = Assert.Throws<HarnessException>(() => RunLog.Read(harness.FileSystem, temp.Path));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal($"line {line} of '{RunLog.FileOf(temp.Path)}', the run's own record, does not read: {why}. Nothing was changed.", refused.Message);
        Assert.True(File.Exists(file));
    }

    /// <summary>The half of a line a killed run left at the record's end is set aside and given back, never read as a line; a run that kept no record has none.</summary>
    [Fact]
    public void ATornLastLine_IsSetAside_AndARunWithNoRecordHasNoLine()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        Assert.Empty(RunLog.Read(harness.FileSystem, temp.Path).Lines);

        temp.WriteFile(RunLog.FileName, First + "\n" + """{"kind":"CopyM""");

        var (lines, torn) = RunLog.Read(harness.FileSystem, temp.Path);

        Assert.Equal(RunLogKind.Began, Assert.Single(lines).Kind);
        Assert.Equal("""{"kind":"CopyM""", torn);
    }

    private const string First = """{"kind":"Began","seconds":0,"schema":1,"run":"r","command":"test","at":"2026-09-30T16:32:14+00:00","stamp":0}""";

    private const string Last = """{"kind":"End","seconds":0,"exitCode":0,"summary":"done","unfinished":[]}""";

    /// <summary>The file system, counting what is appended to its logs, and holding that nothing of the record is written any other way.</summary>
    private sealed class Counted(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public int Lines { get; private set; }

        public long Bytes { get; private set; }

        public override IAppendFile OpenForAppend(string path)
            => new LinesSeen(base.OpenForAppend(path), line =>
            {
                Lines++;
                Bytes += Encoding.UTF8.GetByteCount(line);
            });

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
            => throw new InvalidOperationException($"'{path}' was written whole");
    }

    /// <summary>The caller's watch, saying what it is told, in order.</summary>
    private sealed class Heard : ILegRunWatch
    {
        public List<string> Said { get; } = [];

        public void Began(RunId run, string runDirectory) => Said.Add("began");

        public void Placed(IReadOnlyList<LegPlace> legs) => Said.Add($"placed {string.Join(' ', legs.Select(leg => leg.Leg))}");

        public void CopyMade(string leg) => Said.Add($"copy {leg}");

        public void HostRunNamed(string leg, HostId host, RunId run, string tree) => Said.Add($"host run {leg}");

        public void Ended(LegEntry line) => Said.Add($"ended {line.Leg}");

        public void OutagesKept(string leg, string record) => Said.Add($"outages {leg}");

        public void Admitting(string leg, string asking, AdmissionTold told) => Said.Add($"admitting {asking}");
    }
}
