using System.Text.Json.Nodes;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;

namespace DssHarness.Tests;

/// <summary>A run that aborts mid-way is resumed, and the union across its segments is reported.</summary>
public sealed class RunSegmentsTests
{
    private const string RunId = "20260916-100000-0a1b2c3d";
    private const string Leg = "win-msvc-release";

    /// <summary>The record as 0.7.2 writes it: whole, indented, a null for what is not there, and each outcome's lines beside its message.</summary>
    private const string RecordOf072 = """
        {
          "runId": "20260916-100000-0a1b2c3d",
          "leg": "win-msvc-release",
          "segments": [
            {
              "segmentId": "s1",
              "startedAt": "2026-09-16T10:00:00+00:00",
              "endedAt": "2026-09-16T10:00:03+00:00",
              "completed": [
                {
                  "unit": "case-1",
                  "outcome": {
                    "success": true,
                    "warning": false,
                    "resultCode": 0,
                    "message": "passed",
                    "texts": [
                      "passed",
                      "a line it printed"
                    ]
                  },
                  "completedAt": "2026-09-16T10:00:01+00:00"
                },
                {
                  "unit": "case-2",
                  "outcome": {
                    "success": false,
                    "warning": false,
                    "resultCode": 20,
                    "message": "failed",
                    "texts": [
                      "failed"
                    ]
                  },
                  "completedAt": "2026-09-16T10:00:02+00:00"
                }
              ]
            },
            {
              "segmentId": "s2",
              "startedAt": "2026-09-16T10:00:04+00:00",
              "endedAt": null,
              "completed": []
            }
          ]
        }
        """;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void ASecondInvocationSkipsWhatIsDone_AndReportsTheUnionAcrossSegments()
    {
        using var temp = new TempDirectory();
        var runs = Runs(temp);
        var segments = Create();

        // The first attempt finishes two of four units and is interrupted before it ends.
        var first = segments.Begin(runs, RunId, Leg, "s1", At(0), Token);
        first.Completed("case-1", RunOutcome.Ok("passed"), At(1), Token);
        first.Completed("case-2", RunOutcome.Failed(20, "failed"), At(2), Token);

        string[] units = ["case-1", "case-2", "case-3", "case-4"];

        var resumed = segments.Begin(runs, RunId, Leg, "s2", At(10), Token);

        Assert.Equal(["case-3", "case-4"], resumed.Record.Remaining(units));

        resumed.Completed("case-3", RunOutcome.Ok("passed"), At(11), Token);
        resumed.Completed("case-4", RunOutcome.Ok("passed"), At(12), Token);
        resumed.End(At(13), Token);

        var record = segments.Load(runs, RunId, Leg);

        Assert.Equal([("s1", At(0), (DateTimeOffset?)null), ("s2", At(10), At(13))], record.Segments.Select(segment => (segment.SegmentId, segment.StartedAt, segment.EndedAt)));
        Assert.Equal([("case-3", At(11)), ("case-4", At(12))], record.Segments[1].Completed.Select(unit => (unit.Unit, unit.CompletedAt)));

        Assert.Equal(units, record.Union.Keys.Order(StringComparer.Ordinal).ToArray());
        Assert.Empty(record.Remaining(units));

        // The union keeps what each segment measured, failures included: a resumed run reports the
        // whole suite, not only the part the last invocation happened to run.
        Assert.Equal(20, record.Union["case-2"].ResultCode);
        Assert.True(record.Union["case-4"].Success);
    }

    /// <summary>
    /// The record is a log: its first line says the run, and each thing that comes to it - an attempt begun, a unit
    /// completed, the attempt ended - is one line more, those before it as they were; an outcome's line holds the four
    /// things it reported and no line its step printed.
    /// </summary>
    [Fact]
    public void EachUnit_IsOneLineAppended()
    {
        using var temp = new TempDirectory();
        var runs = Runs(temp);
        var written = new List<string>();

        var segment = Create().Begin(runs, RunId, Leg, "s1", At(0), Token);
        written.Add(Text(runs));
        segment.Completed("case-1", RunOutcome.Failed(20, "failed"), At(1), Token);
        written.Add(Text(runs));
        segment.End(At(2), Token);
        written.Add(Text(runs));

        Assert.All(written.Zip(written.Skip(1)), pair => Assert.StartsWith(pair.First, pair.Second, StringComparison.Ordinal));

        var lines = written[^1].Split('\n');
        var head = JsonNode.Parse(lines[0])!;

        Assert.Equal((1, RunId), (head["schema"]!.GetValue<int>(), head["run"]!.GetValue<string>()));
        Assert.Equal(
            [
                """{"segments":[{"segmentId":"s1","startedAt":"2026-09-16T10:00:00+00:00"}]}""",
                """{"segments":[{"segmentId":"s1","completed":[{"unit":"case-1","outcome":{"success":false,"warning":false,"resultCode":20,"message":"failed"},"completedAt":"2026-09-16T10:00:01+00:00"}]}]}""",
                """{"segments":[{"segmentId":"s1","endedAt":"2026-09-16T10:00:02+00:00"}]}""",
                string.Empty,
            ],
            lines[1..]);
    }

    /// <summary>
    /// What a unit's end writes and reads of the record is the same after ten units as after a thousand, so a run's records
    /// cost what its units are, never their square.
    /// </summary>
    [Fact]
    public void WhatAUnitsEndCosts_IsTheSame_HoweverManyEndedBeforeIt()
    {
        var costs = new List<(long Written, long Read)>();

        foreach (var before in new[] { 10, 1_000 })
        {
            using var temp = new TempDirectory();
            var runs = Runs(temp);
            var files = new CountedFiles(new PhysicalFileSystem(FilePermissionsFactory.Create()));
            var segment = Create(files).Begin(runs, RunId, Leg, "s1", At(0), Token);

            for (var unit = 0; unit < before; unit++)
            {
                segment.Completed($"case-{unit}", RunOutcome.Ok("passed"), At(1), Token);
            }

            files.Forget();
            segment.Completed("the last", RunOutcome.Ok("passed"), At(1), Token);

            var name = Path.GetFileName(RunSegments.RecordPath(runs, Leg));
            costs.Add((files.WrittenTo(name), files.ReadFrom(name)));
            Assert.Equal(before + 1, segment.Record.Union.Count);
        }

        Assert.True(costs[0].Written > 0);
        Assert.Equal(costs[0], costs[1]);
    }

    /// <summary>A line a crash tore is no unit completed: the run resumes with every whole line, and its first line takes the torn one's place.</summary>
    [Fact]
    public void ALineACrashTore_IsSetAside_AndTheNextAttemptWritesOverIt()
    {
        using var temp = new TempDirectory();
        var runs = Runs(temp);
        var first = Create().Begin(runs, RunId, Leg, "s1", At(0), Token);

        first.Completed("case-1", RunOutcome.Ok("passed"), At(1), Token);
        var whole = Text(runs);
        File.AppendAllText(RunSegments.RecordPath(runs, Leg), """{"segments":[{"segmentId":"s1","comp""");

        Assert.Equal(["case-2"], Create().Load(runs, RunId, Leg).Remaining(["case-1", "case-2"]));

        _ = Create().Begin(runs, RunId, Leg, "s2", At(2), Token);

        Assert.Equal(whole + """{"segments":[{"segmentId":"s2","startedAt":"2026-09-16T10:00:02+00:00"}]}""" + "\n", Text(runs));
    }

    /// <summary>
    /// The record a release up to 0.7.2 wrote whole is read as it wrote it - an outcome's lines, which it kept beside the
    /// message, passed over - and is left as it stands by a read; the next attempt turns it into the log, holding all it
    /// held, and takes it away.
    /// </summary>
    [Fact]
    public void ARecordOf072_IsStillRead_AndTurnedByTheNextAttempt()
    {
        using var temp = new TempDirectory();
        var runs = Runs(temp);
        var document = Path.Combine(runs, $"segments-{Leg}.json");

        Directory.CreateDirectory(runs);
        File.WriteAllText(document, RecordOf072);

        var read = Create().Load(runs, RunId, Leg);

        Assert.Equal(RunId, read.Run);
        Assert.Equal([("s1", At(0), (DateTimeOffset?)At(3)), ("s2", At(4), null)], read.Segments.Select(segment => (segment.SegmentId, segment.StartedAt, segment.EndedAt)));
        Assert.Equal(["case-3"], read.Remaining(["case-1", "case-2", "case-3"]));
        Assert.Equal(new RunOutcome(false, false, 20, "failed"), read.Union["case-2"]);
        Assert.Equal(RecordOf072, File.ReadAllText(document));
        Assert.False(File.Exists(RunSegments.RecordPath(runs, Leg)));

        var next = Create().Begin(runs, RunId, Leg, "s3", At(10), Token);

        Assert.Equal(["case-3"], next.Record.Remaining(["case-1", "case-2", "case-3"]));
        Assert.False(File.Exists(document));

        var turned = Create().Load(runs, RunId, Leg);

        Assert.Equal(["s1", "s2", "s3"], turned.Segments.Select(segment => segment.SegmentId));
        Assert.Equal(new RunOutcome(false, false, 20, "failed"), turned.Union["case-2"]);
    }

    /// <summary>A line that could not have followed those before it is no record of the run: refused by its number, never read as far as it goes.</summary>
    [Theory]
    [InlineData("""{"segments":[]}""", "it changes nothing")]
    [InlineData("""{"segments":[{"segmentId":" "}]}""", "it names no segment")]
    [InlineData("""{"segments":[{"segmentId":"s1","startedAt":"2026-09-16T10:00:00+00:00"}]}""", "it begins the segment 's1' twice")]
    [InlineData("""{"segments":[{"segmentId":"s2","endedAt":"2026-09-16T10:00:00+00:00"}]}""", "it goes on with the segment 's2', which never began")]
    [InlineData("""{"segments":[{"segmentId":"s1","endedAt":"2026-09-16T10:00:00+00:00"},{"segmentId":"s1","endedAt":"2026-09-16T10:00:00+00:00"}]}""", "it goes on with the segment 's1', which had ended")]
    [InlineData("""{"segments":[{"segmentId":"s1"}]}""", "it says nothing of the segment 's1'")]
    [InlineData("""{"segments":[{"segmentId":"s1","completed":[{"unit":"","outcome":{"success":true,"warning":false,"resultCode":0,"message":"m"},"completedAt":"2026-09-16T10:00:00+00:00"}]}]}""", "a unit the segment 's1' completed has no name")]
    public void ALineThatCouldNotFollow_IsRefusedByItsNumber(string line, string why)
    {
        using var temp = new TempDirectory();
        var runs = Runs(temp);

        _ = Create().Begin(runs, RunId, Leg, "s1", At(0), Token);
        File.AppendAllText(RunSegments.RecordPath(runs, Leg), line + "\n");

        var refused = Assert.Throws<HarnessException>(() => Create().Load(runs, RunId, Leg));

        Assert.Equal(
            (HarnessExit.ConfigInvalid, $"'{RunSegments.RecordPath(runs, Leg)}' could not be read (line 3: {why}). Delete it to run the whole suite again."),
            (refused.ExitCode, refused.Message));
    }

    [Fact]
    public void Load_ReturnsAnEmptyRecord_WhenTheRunHasNoSegmentsYet()
    {
        using var temp = new TempDirectory();

        var record = Create().Load(Runs(temp), RunId, Leg);

        Assert.Equal(RunId, record.Run);
        Assert.Empty(record.Segments);
        Assert.Equal(["case-1"], record.Remaining(["case-1"]));
    }

    /// <param name="earlier">Whether the record is the document a release up to 0.7.2 kept, and not the log.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Load_Refuses_ARecordItCannotRead_RatherThanTreatingItAsEmpty(bool earlier)
    {
        // Read as empty it would silently repeat work already measured, and hide that the evidence
        // of the first attempt is damaged.
        using var temp = new TempDirectory();
        var runs = Runs(temp);

        Directory.CreateDirectory(runs);
        var record = earlier ? Path.Combine(runs, $"segments-{Leg}.json") : RunSegments.RecordPath(runs, Leg);
        File.WriteAllText(record, "{ this is not json\n");

        var exception = Assert.Throws<HarnessException>(() => Create().Load(runs, RunId, Leg));

        Assert.Equal(HarnessExit.ConfigInvalid, exception.ExitCode);
        Assert.StartsWith($"'{record}' could not be read (", exception.Message, StringComparison.Ordinal);
        Assert.EndsWith("). Delete it to run the whole suite again.", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Begin_Refuses_ASegmentIdTheRunAlreadyHas()
    {
        using var temp = new TempDirectory();
        var runs = Runs(temp);
        var segments = Create();

        _ = segments.Begin(runs, RunId, Leg, "s1", At(0), Token);

        var exception = Assert.Throws<HarnessException>(() => segments.Begin(runs, RunId, Leg, "s1", At(1), Token));

        Assert.Equal(HarnessExit.Refused, exception.ExitCode);
        Assert.Equal($"run '{RunId}' already has a segment 's1'. Two attempts sharing one id would record their work into each other.", exception.Message);
    }

    [Fact]
    public void OneRunsLegs_KeepSeparateRecords_SoNoLegSkipsAnothersWork()
    {
        // One run gives every leg the same run id, and every leg of a runner walks the same step
        // names. Sharing a record, the second leg finds each step already done, skips all of them,
        // and reports that it passed work another machine did — green on nothing at all.
        using var temp = new TempDirectory();
        var runs = Runs(temp);
        var segments = Create();

        segments.Begin(runs, RunId, "win-msvc-release", "s1", At(0), Token).Completed("case-1", RunOutcome.Ok("passed"), At(1), Token);

        var other = segments.Begin(runs, RunId, "linux-gcc-debug", "s1", At(2), Token).Record;

        Assert.Equal(["case-1"], other.Remaining(["case-1"]));
        Assert.Empty(other.Union);

        // And each leg's record is its own file, as its logs already are.
        Assert.NotEqual(
            RunSegments.RecordPath(runs, "win-msvc-release"),
            RunSegments.RecordPath(runs, "linux-gcc-debug"));
    }

    [Fact]
    public void RecordPath_SitsBesideTheRunsLogs()
    {
        using var temp = new TempDirectory();
        var runs = Runs(temp);

        PathAssert.Same(
            Path.Combine(runs, "segments-win-msvc-release.jsonl"),
            RunSegments.RecordPath(runs, Leg));
    }

    private static DateTimeOffset At(int second)
        => new DateTimeOffset(2026, 9, 16, 10, 0, 0, TimeSpan.Zero).AddSeconds(second);

    /// <summary>The run's own directory in <paramref name="temp"/>, as a layout places it.</summary>
    private static string Runs(TempDirectory temp) => new HarnessLayout(temp.Path, temp.Path).RunDirectory(RunId);

    private static string Text(string runs) => File.ReadAllText(RunSegments.RecordPath(runs, Leg));

    private static RunSegments Create(IFileSystem? files = null)
        => new(
            files ?? new PhysicalFileSystem(FilePermissionsFactory.Create()),
            new ConsoleHarnessOutput(new StringWriter(), new StringWriter(), verbose: false));
}
