using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Repository;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// The run's records on disk: the strict records and what they refuse, the event log's sequence and its torn last
/// line, each step's directory where the rule puts it, the handoff written in the stopped step's directory and removed
/// once the next attempt is given it, and the state files written before the events that tell of them.
/// </summary>
public sealed class FlowRecordsTests
{
    /// <summary>
    /// A numbered id is its kind's letter and a place from 1, written plainly - no sign, no leading zero, nothing a number
    /// would not be written back as - so each id is written one way only.
    /// </summary>
    [Theory]
    [InlineData("c1", true)]
    [InlineData("c12", true)]
    [InlineData("f1", false)]
    [InlineData("c", false)]
    [InlineData("c0", false)]
    [InlineData("c01", false)]
    [InlineData("c+1", false)]
    [InlineData("c-1", false)]
    [InlineData("c 1", false)]
    [InlineData("C1", false)]
    [InlineData("c99999999999", false)]
    [InlineData(null, false)]
    public void ANumberedId_IsItsLetterAndAPlaceWrittenPlainly(string? id, bool numbered)
    {
        Assert.Equal(numbered, OrchestrationRules.IsNumbered(id, "c"));

        if (numbered)
        {
            Assert.Equal(id, OrchestrationRules.Numbered("c", int.Parse(id![1..], System.Globalization.CultureInfo.InvariantCulture)));
        }
    }

    private static WorkflowDefinition Parse(string text)
        => WorkflowFileParser.Parse("workflows/flow/flow.yml", text);

    /// <summary>The run's records, made whole in <paramref name="directory"/> under run <paramref name="run"/>, watched in the order they are written.</summary>
    private static (HarnessFactory Harness, OrchestratorLayout Layout, WatchedFileSystem Watched, FlowRunRecords Records) Records(
        string run,
        string directory,
        WorkflowDefinition definition,
        ManualClock clock)
    {
        var harness = new HarnessFactory();
        var watched = new WatchedFileSystem(harness.FileSystem);
        var store = new OrchestrationStore(watched, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(directory, directory), run);
        return (harness, layout, watched, new FlowRunRecords(watched, store, layout, FlowRunContext.Of(run, definition, startedAt: clock.GetUtcNow()), clock));
    }

    /// <summary>The file system of these tests' own.</summary>
    private static DssHarness.Core.FileSystem.IFileSystem Files()
    {
        var harness = new HarnessFactory();
        return harness.FileSystem;
    }

    /// <summary>A record that is not one is refused, named with why - a record is never guessed at.</summary>
    [Fact]
    public void ARecordThatIsNotOneIsRefused()
    {
        var step = new FlowStepRecord("not an id", "one", false, "Done", 1, 1, [], []);
        Assert.Contains("is not an instance id", step.Problem(), StringComparison.Ordinal);

        var badState = step with { Instance = "one", State = "Finished" };
        Assert.Contains("is not an instance state", badState.Problem(), StringComparison.Ordinal);

        var badFailure = step with { Instance = "one", State = "Failed", Failure = "ignored" };
        Assert.Contains("is not where a failure leaves the run", badFailure.Problem(), StringComparison.Ordinal);

        Assert.Equal("'None' is not a cause an ending is recorded with", (step with { Instance = "one", Cause = "None" }).Problem());
        Assert.Equal("'lockHeld' is not a cause an ending is recorded with", (step with { Instance = "one", Cause = "lockHeld" }).Problem());
        Assert.Null((step with { Instance = "one", State = "Failed", Cause = "LockHeld" }).Problem());

        // A declared step is named by its number in the run's definition, from 0, beside its own name.
        Assert.Equal("its step's place is -1, and the first of a definition is 0", (step with { Instance = "one", Place = -1 }).Problem());
        Assert.Null((step with { Instance = "one", Place = 0 }).Problem());

        // A step not started the admission walk did not decide names the queue it waits in, from 0, and says no words of its own.
        var loose = step with { Instance = "one", State = "NotStarted", Queue = 0 };
        Assert.Null(loose.Problem());
        Assert.Null((loose with { Queue = 3 }).Problem());
        Assert.Equal("it waits in queue -1, and the queues count from 0", (loose with { Queue = -1 }).Problem());
        Assert.Equal(
            Enumerable.Repeat("it names the queue it waits in, and only a step not started that says no words of its own does", 3),
            [(loose with { State = "Done" }).Problem(), (loose with { Group = true }).Problem(), (loose with { WaitsOn = [FlowWaits.Claim] }).Problem()]);

        // In a queue told per step it names beside it the tree of its own it claims there, by a name and a claim - write, run
        // or read -, and a step that names no queue names none: what the place of that tree in the run's waits tells it by.
        var y = FlowStepOwnTree.Of("y", FlowClaimKind.Write);
        Assert.Null((loose with { Queue = 3, OwnTree = y }).Problem());
        Assert.Equal(
            [
                "it names the tree of its own it claims in its queue, and only a step that names the queue it waits in does",
                "its tree of its own: it claims 'steal' of its own tree, and a claim is write, run or read",
                "its tree of its own: it names no tree of its own",
            ],
            [(loose with { Queue = null, OwnTree = y }).Problem(), (loose with { OwnTree = new("y", "steal") }).Problem(), (loose with { OwnTree = new(" ", "write") }).Problem()]);

        var happened = new FlowEvent(1, DateTimeOffset.UnixEpoch, FlowEvent.KindOf(FlowChangeKind.Step), "one", "one", Session: 1, Place: 0);
        Assert.Null(happened.Problem());
        Assert.Equal("it names no session of the run, as only a release older than 0.7.2 wrote it", (happened with { Session = null }).Problem());
        Assert.Equal("its step's place is -1, and the first of a definition is 0", (happened with { Place = -1 }).Problem());
        Assert.Equal("it holds the place of a step it does not name", (happened with { Step = null }).Problem());

        var itemWithoutIndex = step with { Instance = "one", Item = JsonNode.Parse("""{"a": 1}""") };
        Assert.Contains("an item without its index", itemWithoutIndex.Problem(), StringComparison.Ordinal);

        // The agent a step works in and the one it makes each name a directory of the run: held to the one name rule.
        Assert.Null((step with { Instance = "one", Agent = "a1", Made = "a2" }).Problem());

        foreach (var name in new[] { "../a1", "a/b", "a b", " " })
        {
            Assert.Equal($"its agent: {OrchestrationRules.NameProblem(name)}", (step with { Instance = "one", Agent = name }).Problem());
            Assert.Equal($"the agent it makes: {OrchestrationRules.NameProblem(name)}", (step with { Instance = "one", Made = name }).Problem());
        }

        var owner = new RunOwner(string.Empty, 0, DateTimeOffset.UtcNow);
        Assert.NotNull(owner.Problem());

        var file = new FlowFile(3, "r1", "flow", "digest", new Dictionary<string, string>(), "Running", new FlowBudgetRecord(0, 0, 0), 0, [], ["nope"], DateTimeOffset.UnixEpoch);
        Assert.Equal("its schema is 3, and this build reads 1 and 2", file.Problem());
        Assert.Contains("next names an instance the file does not hold", (file with { Schema = 1 }).Problem(), StringComparison.Ordinal);

        // This build's state names the log its steps are kept in, and how much of it is the run's; an earlier release's, which
        // holds its steps itself, names none.
        var log = new FlowStepsAt("steps.jsonl", 1);
        var facts = (file with { Schema = 2, Next = [] }).Facts();
        Assert.Equal("it names no log of the run's steps", facts.Problem());
        Assert.Null((facts with { Log = log }).Problem());
        Assert.Equal("the log of the run's steps it names: it is 'other.jsonl', and this build reads 'steps.jsonl'", (facts with { Log = log with { File = "other.jsonl" } }).Problem());
        Assert.Equal("the log of the run's steps it names: it is said to end at byte 0, and its first line says the run's inputs", (facts with { Log = log with { Through = 0 } }).Problem());
        Assert.Equal("its schema is 1, whose state holds the run's steps itself, and it names a log of them", (file with { Schema = 1, Next = [], Log = log }).Problem());
    }

    /// <summary>The event log's events are numbered from 1, each whole on the disk before the next, and a reopened log goes on from its last whole line's seq.</summary>
    [Fact]
    public void EventsAreNumberedFrom1_WholeOnTheDisk_AndAReopenedLogGoesOn()
    {
        using var temp = new TempDirectory();
        var file = temp.Combine("events.jsonl");

        using (var log = FlowEventLog.Open(Files(), file, FlowEventLog.Read(Files(), file)))
        {
            Assert.Equal(1, log.Append(DateTimeOffset.UtcNow, FlowChangeKind.SessionBegan, 1).Seq);
            Assert.Equal(2, log.Append(DateTimeOffset.UtcNow, FlowChangeKind.Step, 1, "one", "one", "NotStarted", "Running", 1).Seq);
        }

        using (var again = FlowEventLog.Open(Files(), file, FlowEventLog.Read(Files(), file)))
        {
            Assert.Equal(3, again.Append(DateTimeOffset.UtcNow, FlowChangeKind.SessionEnded, 1, to: "Done").Seq);
        }

        var (events, torn) = FlowEventLog.Read(Files(), file);

        Assert.Null(torn);
        Assert.Equal([1, 2, 3], events.Select(read => read.Seq));
        Assert.Equal(["sessionBegan", "step", "sessionEnded"], events.Select(read => read.Kind));
        Assert.Equal("one", events[1].Instance);
        Assert.Equal("NotStarted", events[1].From);
        Assert.Equal("Running", events[1].To);
    }

    /// <summary>
    /// The sessions a run's log tells of as it is opened are the highest session an event names - one whose engine wrote
    /// events and never recorded its beginning among them - and no fewer than the beginnings it records, as an older build's
    /// events, which name none, tell of theirs: what the next engine's sessions are counted on from, so no two sessions of a
    /// run name one number, and a session named reads back as written.
    /// </summary>
    [Fact]
    public void AReopenedLog_TellsOfTheSessionsItsEventsName()
    {
        using var temp = new TempDirectory();
        var file = temp.Combine("events.jsonl");

        using (var log = FlowEventLog.Open(Files(), file, FlowEventLog.Read(Files(), file)))
        {
            Assert.Equal(0, log.Sessions);

            // Two sessions, each with its beginning.
            _ = log.Append(DateTimeOffset.UtcNow, FlowChangeKind.SessionBegan, 1);
            _ = log.Append(DateTimeOffset.UtcNow, FlowChangeKind.SessionEnded, 1, to: "Paused");
            _ = log.Append(DateTimeOffset.UtcNow, FlowChangeKind.Resumed, 2);
        }

        using (var log = FlowEventLog.Open(Files(), file, FlowEventLog.Read(Files(), file)))
        {
            Assert.Equal(2, log.Sessions);

            // A third, which wrote what it took up and never recorded its beginning.
            _ = log.Append(DateTimeOffset.UtcNow, FlowChangeKind.Step, 3, "one", "one", "Stopped", "NotStarted", 2);
        }

        using (var log = FlowEventLog.Open(Files(), file, FlowEventLog.Read(Files(), file)))
        {
            Assert.Equal(3, log.Sessions);
        }

        var (events, _) = FlowEventLog.Read(Files(), file);
        Assert.Equal(new int?[] { 1, 1, 2, 3 }, events.Select(read => read.Session));
        Assert.Equal("it names no session of the run, as only a release older than 0.7.2 wrote it", (events[3] with { Session = null }).Problem());
        Assert.Equal("its session is 0, and a run's first session is 1", (events[3] with { Session = 0 }).Problem());
    }

    /// <summary>
    /// The event log's lines are the system's as each is written - a reader beside the writer sees every one, so an end of
    /// the engine's process loses none - and on the disk at the flush the engine asks as a pass ends, all of them at once:
    /// no line is put on the disk alone, a flush with nothing written since the last costs nothing, and the log's close
    /// flushes what is left, as a session left by a failure closes it.
    /// </summary>
    [Fact]
    public void EventsAreTheSystemsAsWritten_AndOnTheDiskAtTheFlushOrTheClose_AllAtOnce()
    {
        using var temp = new TempDirectory();
        var files = new CountingAppends(Files());
        var file = temp.Combine("events.jsonl");

        using (var log = FlowEventLog.Open(files, file, FlowEventLog.Read(files, file)))
        {
            _ = log.Append(DateTimeOffset.UtcNow, FlowChangeKind.SessionBegan, 1);
            _ = log.Append(DateTimeOffset.UtcNow, FlowChangeKind.Step, 1, "one", "one", "NotStarted", "Running", 1);
            _ = log.Append(DateTimeOffset.UtcNow, FlowChangeKind.Step, 1, "one", "one", "Running", "Done", 1);

            Assert.Equal((3, 0, 0), (files.Appended, files.AppendedFlushed, files.Flushed));
            Assert.Equal([1, 2, 3], FlowEventLog.Read(Files(), file).Events.Select(read => read.Seq));

            log.Flush();
            log.Flush();

            Assert.Equal((3, 0, 1), (files.Appended, files.AppendedFlushed, files.Flushed));

            _ = log.Append(DateTimeOffset.UtcNow, FlowChangeKind.SessionEnded, 1, to: "Done");
        }

        Assert.Equal((4, 0, 2), (files.Appended, files.AppendedFlushed, files.Flushed));
        Assert.Equal([1, 2, 3, 4], FlowEventLog.Read(Files(), file).Events.Select(read => read.Seq));
    }

    /// <summary>A disk whose files of lines count how each line is written - put on the disk with it, or handed to the system - and each flush.</summary>
    private sealed class CountingAppends(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public int Appended;
        public int AppendedFlushed;
        public int Flushed;

        public override IAppendFile OpenForAppend(string path) => new Counted(base.OpenForAppend(path), this);

        private sealed class Counted(IAppendFile file, CountingAppends counts) : IAppendFile
        {
            public long Length => file.Length;

            public void ReadExactlyAt(long position, Span<byte> buffer) => file.ReadExactlyAt(position, buffer);

            public void TruncateTo(long length) => file.TruncateTo(length);

            public void AppendFlushed(ReadOnlySpan<byte> bytes)
            {
                counts.AppendedFlushed++;
                file.AppendFlushed(bytes);
            }

            public void Append(ReadOnlySpan<byte> bytes)
            {
                counts.Appended++;
                file.Append(bytes);
            }

            public void Flush()
            {
                counts.Flushed++;
                file.Flush();
            }

            public void Dispose() => file.Dispose();
        }
    }

    /// <summary>
    /// A last line with no newline is the crash's own: the reader ignores it and says so, and the next writer takes it back
    /// and says, in the reader's own words, what it took back.
    /// </summary>
    [Fact]
    public void ATornLastLineIsIgnoredAndSaid_AndTakenBackByTheNextWriter()
    {
        using var temp = new TempDirectory();
        var files = Files();
        var file = temp.Combine("events.jsonl");

        using (var log = FlowEventLog.Open(files, file, FlowEventLog.Read(files, file)))
        {
            _ = log.Append(DateTimeOffset.UtcNow, FlowChangeKind.SessionBegan, 1);
        }

        files.WriteAllTextAtomic(file, files.ReadAllText(file) + """{"seq": 2, "at": "2026-10-19 12""", TestContext.Current.CancellationToken);

        var (events, torn) = FlowEventLog.Read(files, file);

        Assert.Single(events);
        Assert.Equal("""the log's last line has no newline and was set aside: '{"seq": 2, "at": "2026-10-19 12'""", torn);

        using (var again = FlowEventLog.Open(files, file, FlowEventLog.Read(files, file)))
        {
            Assert.Equal(torn, again.SetAside);
            Assert.Equal(2, again.Append(DateTimeOffset.UtcNow, FlowChangeKind.Resumed, 1).Seq);
        }

        using (var mended = FlowEventLog.Open(files, file, FlowEventLog.Read(files, file)))
        {
            Assert.Null(mended.SetAside);
        }

        var (whole, _) = FlowEventLog.Read(files, file);

        Assert.Equal([1, 2], whole.Select(read => read.Seq));
    }

    /// <summary>
    /// What a power loss left of a pass never put on the disk - NULs where an earlier page of the pass never landed, the
    /// end of one of its lines and its later lines whole after them - is never refused: the reader sets aside the first line
    /// that holds a NUL with every line after it, and says so, and the next writer takes them back, says so in the same
    /// words, and goes on from the last event before them, so a resume of the run goes on.
    /// </summary>
    [Fact]
    public void WhatAPowerLossLeftOfAPass_FromItsFirstNul_IsSetAsideAndTakenBack_NeverRefused()
    {
        using var temp = new TempDirectory();
        var files = Files();
        var file = temp.Combine("events.jsonl");
        var pass = temp.Combine("pass.jsonl");

        using (var log = FlowEventLog.Open(files, file, FlowEventLog.Read(files, file)))
        {
            _ = log.Append(DateTimeOffset.UtcNow, FlowChangeKind.SessionBegan, 1);
            _ = log.Append(DateTimeOffset.UtcNow, FlowChangeKind.Step, 1, "one", "one", "NotStarted", "Running", 1);
        }

        using (var log = FlowEventLog.Open(files, pass, FlowEventLog.Read(files, pass)))
        {
            for (var seq = 1; seq <= 5; seq++)
            {
                _ = log.Append(DateTimeOffset.UtcNow, FlowChangeKind.Resumed, 1);
            }
        }

        // The pass after the two: events 3 to 5, of which the end of 3 and the whole of 4 and 5 landed, after the NULs
        // where the page holding 3's start never did.
        var lines = File.ReadAllLines(pass);
        File.WriteAllBytes(file, [.. File.ReadAllBytes(file), .. new byte[37], .. System.Text.Encoding.UTF8.GetBytes($"{lines[2][9..]}\n{lines[3]}\n{lines[4]}\n")]);

        var (events, torn) = FlowEventLog.Read(files, file);

        Assert.Equal([1, 2], events.Select(read => read.Seq));
        Assert.Equal("the log's lines from the one after event 2 on hold a NUL, what a power loss left of a pass never put on the disk, and were set aside: ''", torn);

        using (var again = FlowEventLog.Open(files, file, FlowEventLog.Read(files, file)))
        {
            Assert.Equal(torn, again.SetAside);
            Assert.Equal(3, again.Append(DateTimeOffset.UtcNow, FlowChangeKind.Resumed, 1).Seq);
        }

        var (whole, none) = FlowEventLog.Read(files, file);

        Assert.Equal([1, 2, 3], whole.Select(read => read.Seq));
        Assert.Null(none);
        Assert.DoesNotContain((byte)0, File.ReadAllBytes(file));
    }

    /// <summary>
    /// A session that opens a run's log not whole says what it took back as a warning, in the reader's words, before it
    /// appends - never cutting the run's history silently; a log that is whole says nothing.
    /// </summary>
    [Fact]
    public void ARunsRecords_OpeningALogNotWhole_WarnWhatTheyTookBack()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", "name: flow\nsteps:\n  - name: one\n    type: orient\n");
        var warned = new List<string>();

        using (new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition), warn: warned.Add))
        {
        }

        Assert.Empty(warned);

        File.WriteAllBytes(layout.EventsFile, [.. File.ReadAllBytes(layout.EventsFile), .. new byte[3], .. System.Text.Encoding.UTF8.GetBytes("{}\n")]);
        var (events, setAside) = SpeltRun.ReadEvents(layout);

        using (new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition), warn: warned.Add))
        {
        }

        Assert.Equal(
            [$"'{layout.EventsFile}' was not whole as the session opened it: the log's lines from the one after event {events.Count} on hold a NUL, what a power loss left of a pass never put on the disk, and were set aside: ''; the run's events go on after the last whole one"],
            warned);
        Assert.NotNull(setAside);
    }

    /// <summary>
    /// A line holding a NUL is never written to a log written a batch at a time, whose opening takes back from its first
    /// NUL: refused, nothing written - a guard against its writer's defect, for the event log's own lines are JSON, which
    /// writes a NUL of a value escaped.
    /// </summary>
    [Fact]
    public void ALineHoldingANul_IsNeverWrittenToALogWrittenABatchAtATime()
    {
        using var temp = new TempDirectory();
        var file = temp.Combine("events.jsonl");

        using (var log = DssHarness.Core.Agents.AppendLog.Open(Files(), file, batched: true))
        {
            var refused = Assert.Throws<ArgumentOutOfRangeException>(() => log.Write("a\0b"));

            Assert.StartsWith($"A line of '{file}' holds a NUL, and would be read back as one a power loss left unwritten; nothing was written.", refused.Message, StringComparison.Ordinal);
        }

        // An event whose words hold a NUL is written escaped, read back whole, and never taken for a power loss's.
        using (var events = FlowEventLog.Open(Files(), file, FlowEventLog.Read(Files(), file)))
        {
            _ = events.Append(DateTimeOffset.UtcNow, FlowChangeKind.Resumed, 1, detail: "a\0b");
        }

        var (read, torn) = FlowEventLog.Read(Files(), file);

        Assert.Equal(("a\0b", (string?)null), (Assert.Single(read).Detail, torn));
        Assert.DoesNotContain((byte)0, File.ReadAllBytes(file));
    }

    /// <summary>
    /// The log's close never throws a flush's failure over the failure a session leaves by: the failure in flight - here the
    /// session's last pass's own flush that failed, and beside it that of its last record, as a session that went on flushes
    /// with it however it ends - is the one the session ends with, in its own code, and the close's failed flush is said as a
    /// warning by the run's records.
    /// </summary>
    [Fact]
    public async Task AFlushThatFailsAtTheClose_NeverReplacesTheFailureLeaving_AndTheRecordsSayIt()
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
            """);
        var harness = new HarnessFactory();
        var files = new UnflushableAppends(harness.FileSystem);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var said = new List<string>();

        var leaving = await Assert.ThrowsAsync<HarnessException>(async () =>
        {
            using var records = new FlowRunRecords(files, new OrchestrationStore(files, harness.Output), layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock, said.Add);
            await TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), clock, records: records).EndsAsync(TestContext.Current.CancellationToken);
        });

        Assert.Equal((HarnessExit.FileFailed, "flush 1 failed. Then, met beside it: flush 2 failed."), (leaving.ExitCode, leaving.Message));
        Assert.Equal(["the run's events written since its last pass could not be put on the disk as its records closed: flush 3 failed; they are written, and only a power loss before they reach the disk would lose them"], said);

        // And a log closed as a defect leaves never throws its own flush's failure over it.
        var defect = Assert.Throws<InvalidOperationException>(new Action(() =>
        {
            using var log = FlowEventLog.Open(files, temp.Combine("other.jsonl"), FlowEventLog.Read(files, temp.Combine("other.jsonl")));
            _ = log.Append(DateTimeOffset.UtcNow, FlowChangeKind.Resumed, 1);
            throw new InvalidOperationException("the defect leaving");
        }));

        Assert.Equal("the defect leaving", defect.Message);
    }

    /// <summary>A disk whose files of lines fail every flush, each said by its count.</summary>
    private sealed class UnflushableAppends(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        private int _flushes;

        public override IAppendFile OpenForAppend(string path) => new Unflushable(base.OpenForAppend(path), this);

        private sealed class Unflushable(IAppendFile file, UnflushableAppends disk) : IAppendFile
        {
            public long Length => file.Length;

            public void ReadExactlyAt(long position, Span<byte> buffer) => file.ReadExactlyAt(position, buffer);

            public void TruncateTo(long length) => file.TruncateTo(length);

            public void AppendFlushed(ReadOnlySpan<byte> bytes) => file.AppendFlushed(bytes);

            public void Append(ReadOnlySpan<byte> bytes) => file.Append(bytes);

            public void Flush() => throw new IOException($"flush {Interlocked.Increment(ref disk._flushes)} failed");

            public void Dispose() => file.Dispose();
        }
    }

    /// <summary>
    /// The engine's own values are held to the engine's own names, exactly: a number, two names joined and a name the
    /// engine does not have are each refused - which a parse of the enumeration would let through - and a question's id
    /// is held to the one rule of its shape.
    /// </summary>
    [Theory]
    [InlineData("7")]
    [InlineData("99")]
    [InlineData("Done, Failed")]
    [InlineData("done")]
    public void ANameTheEngineDoesNotHaveIsRefused_NeverParsed(string name)
    {
        var step = new FlowStepRecord("one", "one", false, name, 1, 1, [], []);
        var file = new FlowFile(1, "r1", "flow", "digest", new Dictionary<string, string>(), name, new FlowBudgetRecord(0, 0, 0), 0, [], [], DateTimeOffset.UnixEpoch);

        Assert.Equal($"'{name}' is not an instance state", step.Problem());
        Assert.Equal($"'{name}' is not a run status", file.Problem());
        Assert.False(FlowRecordNames.Is<FlowInstanceState>(name));
        Assert.Throws<InvalidOperationException>(() => FlowRecordNames.Of<FlowInstanceState>(name));
    }

    /// <summary>A question's id a record names is held to the one rule of its shape, not to its first letter.</summary>
    [Fact]
    public void AQuestionsIdIsHeldToItsOneRule()
    {
        var step = new FlowStepRecord("one", "one", false, "Paused", 1, 1, [], []);

        Assert.Equal("'qx' is not a question's id", (step with { Question = "qx" }).Problem());
        Assert.Equal("'not an id' names neither an instance nor a question", (step with { HandledBy = "not an id" }).Problem());
        Assert.Null((step with { Question = "q12", HandledBy = "q3" }).Problem());
    }

    /// <summary>
    /// The thread a visit of an issue is taken in is the issue's by its one reading of identity
    /// (<see cref="FlowPreExistingReport.Key"/>): two reports of one title at one place are one thread however else their
    /// words differ, and a report of the title at another place is another.
    /// </summary>
    [Fact]
    public void AnIssuesThread_IsTheIssueByItsKey_HoweverElseItsReportsWordsDiffer()
    {
        var first = new FlowPreExistingReport("a hole in the parser", "what it is", "src/Parser.cs", "read it", Blocks: false);
        var again = new FlowPreExistingReport("a hole in the parser", "what it is, said again", "src/Parser.cs", "run it", Blocks: true);
        var elsewhere = first with { Where = "src/Lexer.cs" };

        Assert.Equal(first.Key(), again.Key());
        Assert.Equal(FlowRecoveryThread.OfIssue("plan[0]", first), FlowRecoveryThread.OfIssue("plan[0]", again));
        Assert.Equal(FlowRecoveryThread.OfIssue("plan[0]", first).Taken(), FlowRecoveryThread.OfIssue("plan[0]", again).Taken());
        Assert.NotEqual(FlowRecoveryThread.OfIssue("plan[0]", first).Taken(), FlowRecoveryThread.OfIssue("plan[0]", elsewhere).Taken());
    }

    /// <summary>
    /// A thread's name, which the claims and the run's records name the tree of its diagnostician's agent by, is a digest: one
    /// length however long its issue's words or deep its scope, the same for the same thread, and another's for another scope,
    /// another issue, or another failed step - so neither the issue's words nor a step's key stands within a record's text.
    /// </summary>
    [Fact]
    public void AThreadsName_IsOneLength_TheSameForTheSameThread_AndAnothersForAnother()
    {
        var issue = new FlowPreExistingReport("a hole in the parser", "what it is", "src/Parser.cs", "read it", Blocks: false);
        var threads = new[]
        {
            FlowRecoveryThread.OfIssue(string.Empty, issue),
            FlowRecoveryThread.OfIssue("plan[0]", issue),
            FlowRecoveryThread.OfIssue("plan[0]", issue with { Where = "src/Lexer.cs" }),
            FlowRecoveryThread.OfIssue("plan[0]", issue with { Title = new string('t', 5_000) }),
            new FlowRecoveryThread("plan[0]") { Place = 1 },
            new FlowRecoveryThread("plan[0]") { Place = 11 },
            new FlowRecoveryThread(FlowInstanceTree.KeyUnder(null, "plan")) { Place = 11 },
        };

        Assert.All(threads, thread => Assert.Matches("^[0-9a-f]{64}$", thread.Name()));
        Assert.Equal(threads.Length, threads.Select(thread => thread.Name()).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(threads[1].Name(), FlowRecoveryThread.OfIssue("plan[0]", issue with { Description = "said again", Blocks = true }).Name());
    }

    /// <summary>
    /// What a visit of the recovery puts right, as its own record keeps it, names a failed step or an issue's title and
    /// where it is - one of the two, whole - and only a visit's own record, a group's, keeps one: a record that says
    /// otherwise is refused, naming what is wrong, rather than read as a thread no visit was made in.
    /// </summary>
    [Fact]
    public void AVisitsThread_NamesAFailureOrAnIssue_AndOnlyAGroupsOwnRecordKeepsOne()
    {
        var visit = new FlowStepRecord("recover", "recover", true, "Running", 1, 1, [], []);
        var issue = FlowRecoveryThread.OfIssue(string.Empty, new FlowPreExistingReport("a hole in the parser", "what it is", "src/Parser.cs", "read it", Blocks: false));

        Assert.Null((visit with { Thread = issue }).Problem());
        Assert.Null((visit with { Thread = FlowRecoveryThread.OfFailure("plan[0]", DeclaredSteps.Alone("build", "build")) }).Problem());
        Assert.Null((visit with { Thread = new FlowRecoveryThread("plan[0]", "plan.build") }).Problem());
        Assert.Equal(
            [
                "what it puts right: it names both a step and an issue",
                "what it puts right: it names both a step and an issue",
                "what it puts right: it names its step twice, by its path and by its place",
                "what it puts right: its step's place is -1, and the first of a definition is 0",
                "what it puts right: it names no step",
                "what it puts right: it names neither a step nor an issue's title and where it is",
                "what it puts right: it names neither a step nor an issue's title and where it is",
                "it holds what a visit of the recovery puts right, and only a visit's own record does",
            ],
            new[]
            {
                visit with { Thread = issue with { Step = "build" } },
                visit with { Thread = issue with { Place = 0 } },
                visit with { Thread = new FlowRecoveryThread(string.Empty, "build") { Place = 0 } },
                visit with { Thread = new FlowRecoveryThread(string.Empty) { Place = -1 } },
                visit with { Thread = new FlowRecoveryThread(string.Empty, " ") },
                visit with { Thread = issue with { Where = null } },
                visit with { Thread = new FlowRecoveryThread(string.Empty) },
                visit with { Group = false, Thread = issue },
            }.Select(record => record.Problem()));
    }

    /// <summary>Every kind of event is the engine's own kind of change, by its camelCase name - one list, and a kind that is not one is never written.</summary>
    [Fact]
    public void EveryKindOfEventIsAKindOfChange_ByItsName()
    {
        Assert.Equal(["sessionBegan", "resumed", "step", "pauseBegan", "handoff", "pauseCompleted", "stopApplied", "sessionEnded", "answer", "advised", "iterationAdded", "startEnded"], FlowEvent.Kinds);
        Assert.Throws<ArgumentOutOfRangeException>(() => FlowEvent.KindOf((FlowChangeKind)99));
    }

    /// <summary>The records nested in a record are checked with it: a pause asked by nobody the engine knows, a redirect to nowhere or sending back what is no step, and an engine's handoff that says no why are refused.</summary>
    [Fact]
    public void TheRecordsNestedInARecordAreCheckedWithIt()
    {
        var file = new FlowFile(1, "r1", "flow", "digest", new Dictionary<string, string>(), "Paused", new FlowBudgetRecord(0, 0, 0), 0, [], [], DateTimeOffset.UnixEpoch);
        var step = new FlowStepRecord("one", "one", false, "Stopped", 1, 1, [], []);

        Assert.Equal("its pause: 'someone' is not who asks for a pause", (file with { Pause = new FlowPauseRecord("someone", false, DateTimeOffset.UnixEpoch, []) }).Problem());
        Assert.Equal("its redirects: it names no step to go to", (file with { Redirects = [new FlowRedirectRecord("one", "two", ["one"]), new FlowRedirectRecord("one", " ", [])] }).Problem());
        Assert.Equal("its redirects: ' ', the step it sends back, is not an instance id", (file with { Redirects = [new FlowRedirectRecord("one", "two", ["one"], SentBack: " ")] }).Problem());
        Assert.Null((file with { Redirects = [new FlowRedirectRecord("one", "two", ["one"], SentBack: "one")] }).Problem());
        Assert.Equal("its handoff: a handoff the engine wrote says why", (step with { Handoff = new FlowHandoffRecord("engine") }).Problem());
        Assert.Null((step with { Handoff = new FlowHandoffRecord("agent") }).Problem());
    }

    /// <summary>
    /// In a run this build began, whose instances are keys, a redirect the run owes links each step it resets that has no
    /// record yet, and the run's state is read with it: the step is spelt from that link, under the scope the step records
    /// hold. One that names an instance neither its links nor the step records hold - the step it resets, its handler, the
    /// step it sends back - is refused by name with the state, as is a link that is no link, for a resume would make the
    /// redirect from it.
    /// </summary>
    [Fact]
    public void AKeyedRunsRedirect_LinksEachStepNotDrawnYet_AndOneThatNamesWhatTheRunDoesNotHold_IsRefused()
    {
        var ids = new FlowInstanceTree(keyed: true);
        var item = ids.ItemAt(ids.Member(null, "items", 1), 2);
        var build = ids.Member(item, "build", 1);
        var undrawn = ids.Member(item, "verify", 1);
        FlowStepRecord Linked(string id, string step, bool group) => new(id, step, group, "Failed", 1, ids.VisitOf(id), [], []) { Parent = ids.LinkOf(id).Parent, Mark = ids.LinkOf(id).Mark };
        var redirect = new FlowRedirectRecord(build, "build", [build, undrawn], SentBack: build) { Links = [new FlowInstanceLink(undrawn, item, "verify")] };
        var file = new FlowFile(
            1,
            "r1",
            "flow",
            "digest",
            new Dictionary<string, string>(),
            "Paused",
            new FlowBudgetRecord(0, 0, 0),
            0,
            [Linked(ids.Member(null, "items", 1), "items", true), Linked(item, "items", true), Linked(build, "items.build", false)],
            [],
            DateTimeOffset.UnixEpoch,
            Redirects: [redirect]);

        Assert.Null(file.Problem());
        Assert.Equal("items[2].verify", FlowInstanceTree.Of(file).Spelt(undrawn));
        Assert.Equal((item, "verify", 1), FlowInstanceTree.Of(file).MemberOf(undrawn));

        var stray = ids.Member(null, "stray", 1);

        Assert.Equal(
            [
                $"its redirects: it resets '{undrawn}', which names no instance its run holds",
                $"its redirects: it resets '{undrawn}', which names no instance its run holds",
                $"its redirects: its handler '{stray}' names no instance its run holds",
                $"its redirects: it sends back '{stray}', which names no instance its run holds",
                $"its redirects: its link of '{undrawn}': it stands in 'items', which is not an instance's key",
            ],
            new[]
            {
                redirect with { Links = null },
                redirect with { Links = [new FlowInstanceLink(undrawn, item, "build")] },
                redirect with { Handler = stray },
                redirect with { SentBack = stray },
                redirect with { Links = [new FlowInstanceLink(undrawn, "items", "verify")] },
            }.Select(owed => (file with { Redirects = [owed] }).Problem()));
    }

    /// <summary>
    /// A request the run's state holds handed on, acted on or closed is checked with it, each clause of its own: what it
    /// asks, the owner it was handed to, the copy stop.json may hold and what of it the session's start stands on - each the
    /// same request, told by its identity within the record, never by its kind or its time - and an acted-on mark that names
    /// no copy - each refused naming where in the state it stands. A closed request is the run's history, carried beside any
    /// status: never refused for it.
    /// </summary>
    [Fact]
    public void ARequestTheStateHoldsHandedOrClosed_IsCheckedWithIt()
    {
        var file = new FlowFile(1, "r1", "flow", "digest", new Dictionary<string, string>(), "Paused", new FlowBudgetRecord(0, 0, 0), 0, [], [], DateTimeOffset.UnixEpoch);
        var stop = new FlowStopFile(1, Stop: new FlowStopStop(DateTimeOffset.UnixEpoch));
        var owner = new RunOwner("here", 7, DateTimeOffset.UnixEpoch);
        var handed = new FlowHanded(stop, owner, Polled: true);

        Assert.Equal("its handed request: what it asks: it asks for nothing", (file with { Handed = handed with { Asked = new FlowStopFile(1) } }).Problem());
        Assert.Equal("its handed request: its owner: its process id is 0", (file with { Handed = handed with { To = owner with { ProcessId = 0 } } }).Problem());
        Assert.Equal("its handed request: its owner: it names no machine", (file with { Handed = handed with { To = owner with { Machine = " " } } }).Problem());
        Assert.Equal("its handed request: what stop.json may hold of it: its schema is 2, and this build reads 1", (file with { Handed = handed with { Unremoved = stop with { Schema = 2 } } }).Problem());
        Assert.Equal("its handed request: what stop.json may hold of it is no request it holds", (file with { Handed = handed with { Unremoved = stop with { Parts = [stop.Asks[0] with { Id = "another" }] } } }).Problem());
        Assert.Equal("its handed request: what its session's start stands on: its schema is 2, and this build reads 1", (file with { Handed = handed with { StoodOn = stop with { Schema = 2 } } }).Problem());
        Assert.Equal("its handed request: what its session's start stands on is no request it holds", (file with { Handed = handed with { StoodOn = stop with { Parts = [stop.Asks[0] with { Id = "another" }] } } }).Problem());
        Assert.Null((file with { Handed = handed with { StoodOn = stop } }).Problem());
        Assert.Equal("its acted-on request: its copy: its schema is 2, and this build reads 1", (file with { Acted = new FlowActed(stop with { Schema = 2 }) }).Problem());
        Assert.Equal("its closed request: it asks for a pause and a stop at once", (file with { Closed = stop with { Pause = new FlowStopPause(false, DateTimeOffset.UnixEpoch) } }).Problem());
        Assert.Null((file with { Closed = stop }).Problem());
        Assert.Null((file with { Status = "Done", Acted = new FlowActed(stop), Closed = stop }).Problem());
    }

    /// <summary>
    /// The one rule of two requests: the stronger kept - a stop over a pause, whichever came first - two pauses one, the
    /// first's, stopping the machine steps where either said so; every join marked joined, holding every identity of the two,
    /// so each request asked stays told apart within it by its identity, never by its kind or its time. A join keeps a
    /// request asked within it by that rule - a stop any, a pause only a pause - and a request no join holds is kept by
    /// nothing. A stop
    /// serves every request, a pause a pause that stops no machine step it does not stop itself.
    /// </summary>
    [Fact]
    public void TwoRequests_JoinKeepAndServeByTheOneRule()
    {
        var pause = new FlowStopFile(1, new FlowStopPause(false, DateTimeOffset.UnixEpoch));
        var all = new FlowStopFile(1, new FlowStopPause(true, DateTimeOffset.UnixEpoch.AddSeconds(1)));
        var stop = new FlowStopFile(1, Stop: new FlowStopStop(DateTimeOffset.UnixEpoch.AddSeconds(2)));

        var later = pause with { Pause = pause.Pause! with { RequestedAt = DateTimeOffset.UnixEpoch.AddSeconds(3) } };

        Assert.Equal(new FlowStopFile(1, Stop: stop.Stop, Parts: [.. pause.Asks, .. stop.Asks]), pause.With(stop));
        Assert.Equal(new FlowStopFile(1, Stop: stop.Stop, Parts: [.. stop.Asks, .. pause.Asks]), stop.With(pause));
        Assert.Equal(new FlowStopFile(1, pause.Pause! with { All = true }, Parts: [.. pause.Asks, .. all.Asks]), pause.With(all));
        Assert.Equal(new FlowStopFile(1, all.Pause, Parts: [.. all.Asks, .. pause.Asks]), all.With(pause));
        Assert.Equal(new FlowStopFile(1, pause.Pause, Parts: [.. pause.Asks, .. later.Asks]), pause.With(later));
        Assert.Equal((true, false, true), (pause.With(stop).Joined, pause.With(pause).Joined, pause.With(later).Joined));

        Assert.Equal((true, true, true, false), (pause.With(stop).Keeps(pause), pause.With(stop).Keeps(stop), pause.With(all).Keeps(pause), pause.With(all).Keeps(stop)));
        Assert.Equal((false, false), (pause.Keeps(pause), stop.Keeps(pause)));
        Assert.Equal((true, true, false), (pause.HeldBy(pause), pause.HeldBy(pause.With(pause)), pause.HeldBy(pause.With(later))));

        Assert.Equal((true, true, true), (stop.ServedBy(stop: true, null), pause.ServedBy(stop: true, null), all.ServedBy(stop: true, null)));
        Assert.Equal((true, true, false, false), (pause.ServedBy(stop: false, false), pause.ServedBy(stop: false, true), all.ServedBy(stop: false, false), stop.ServedBy(stop: false, true)));
        Assert.Equal((true, false), (all.ServedBy(stop: false, true), pause.ServedBy(stop: false, null)));
    }

    /// <summary>
    /// Which request is which is told by identity alone: a request a command asks has one of its own, a join holds every
    /// one it joined, once, and a record holds a request where every identity of it is within the record - never by its kind
    /// or its time. A file an earlier release wrote, which names none, reads as one request, its identity made of what it
    /// holds, never one a command gives; a record that names none, or one twice, is refused.
    /// </summary>
    [Fact]
    public void ARequestsIdentity_TellsWhichRequestARecordHolds()
    {
        var mine = FlowStopFile.Asked(new FlowStopPause(false, DateTimeOffset.UnixEpoch), stop: null);
        var twin = FlowStopFile.Asked(new FlowStopPause(false, DateTimeOffset.UnixEpoch), stop: null);
        var earlier = new FlowStopFile(1, Stop: new FlowStopStop(DateTimeOffset.UnixEpoch));
        var joined = mine.With(earlier);

        Assert.Equal((1, 32, false), (mine.Identities.Count, mine.Identities[0].Length, mine.Identities[0] == twin.Identities[0]));
        Assert.Equal(["stop 1970-01-01 00:00:00"], earlier.Identities);
        Assert.Equal([.. mine.Identities, .. earlier.Identities], joined.Identities);
        Assert.Equal((true, true, false, false), (mine.Within(joined), earlier.Within(joined), twin.Within(joined), joined.Within(mine)));
        Assert.Equal((false, true, false), (mine.HeldBy(twin), mine.HeldBy(mine with { }), mine.HeldBy(joined)));
        Assert.Equal((true, false), (joined.Keeps(mine), joined.Keeps(twin)));
        Assert.NotEqual(mine, twin);
        Assert.Equal(joined, joined.With(mine));
        Assert.Equal("it names no request it holds", (mine with { Parts = [] }).Problem());
        Assert.Equal("it names one request it holds twice", (mine with { Parts = [mine.Asks[0], mine.Asks[0]] }).Problem());
        Assert.Equal("it names a request it holds by no identity", (mine with { Parts = [mine.Asks[0] with { Id = " " }] }).Problem());
        Assert.Null(earlier.Problem());
    }

    /// <summary>
    /// A join keeps each asker's part as that asker asked it, so what is left once one asker's part is taken out is exactly
    /// what the others asked: a pause joined under a stop stands as the pause asked once the stop's part is out, the stop
    /// once the pause's is - a pause that stops the machine steps only where a part left says so - and nothing where every
    /// part is out. A file an earlier release wrote reads as one part of its own kind. The parts are written and read back
    /// whole; a file whose parts ask nothing or both, or whose request is not the join of its parts, is refused.
    /// </summary>
    [Fact]
    public void AJoinKeepsEachAskersPart_SoWhatIsLeftOnceOneIsTakenOut_IsWhatTheOthersAsked()
    {
        var pause = FlowStopFile.Asked(new FlowStopPause(false, DateTimeOffset.UnixEpoch), stop: null);
        var all = FlowStopFile.Asked(new FlowStopPause(true, DateTimeOffset.UnixEpoch.AddSeconds(1)), stop: null);
        var stop = FlowStopFile.Asked(pause: null, new FlowStopStop(DateTimeOffset.UnixEpoch.AddSeconds(2)));
        var joined = pause.With(stop);

        Assert.Equal((pause, stop, (FlowStopFile?)null), (joined.Without(stop), joined.Without(pause), joined.Without(joined)));
        Assert.Equal((stop, pause), (stop.With(pause).Without(pause), stop.With(pause).Without(stop)));
        Assert.Equal((pause.With(all), pause), (joined.With(all).Without(stop), pause.With(all).Without(all)));
        Assert.Equal((true, false), (pause.With(all).Pause!.All, pause.With(all).Without(all)!.Pause!.All));
        Assert.Equal(joined, joined.Without(FlowStopFile.Asked(new FlowStopPause(false, DateTimeOffset.UnixEpoch), stop: null)));

        // An earlier release's file: one part of its own kind, its identity made of what it holds.
        var earlier = new FlowStopFile(1, new FlowStopPause(true, DateTimeOffset.UnixEpoch));
        Assert.Equal([new FlowStopPart("pause all 1970-01-01 00:00:00", earlier.Pause)], earlier.Asks);
        Assert.Equal((earlier, stop), (earlier.With(stop).Without(stop), earlier.With(stop).Without(earlier)));

        var written = JsonSerializer.Serialize(joined.With(all), JsonStateFile.Options);
        Assert.Equal(joined.With(all), JsonSerializer.Deserialize<FlowStopFile>(written, JsonStateFile.Options));
        Assert.Equal(earlier, JsonSerializer.Deserialize<FlowStopFile>(JsonSerializer.Serialize(earlier, JsonStateFile.Options), JsonStateFile.Options));

        Assert.Equal($"its request '{stop.Identities[0]}' asks for nothing", (joined with { Parts = [pause.Asks[0], stop.Asks[0] with { Stop = null }] }).Problem());
        Assert.Equal($"its request '{stop.Identities[0]}' asks for a pause and a stop at once", (joined with { Parts = [pause.Asks[0], stop.Asks[0] with { Pause = pause.Pause }] }).Problem());
        Assert.Equal("what it asks is not the join of the requests it holds", (joined with { Stop = null, Pause = pause.Pause }).Problem());
        Assert.Equal("what it asks is not the join of the requests it holds", (pause.With(all) with { Pause = pause.Pause }).Problem());
        Assert.Null(joined.With(all).Problem());

    }

    /// <summary>
    /// Over a run that holds no state, its engine gone, what stays in <c>stop.json</c> asks nothing of any session: said so,
    /// with the file's failure where a command could not take it back, or the file does not read - never that a session or a
    /// wait on it takes it, nor that mending the file lets the run be claimed. A live engine takes it at its poll, whatever
    /// the run holds yet. Why - the run holds no state - is left to the answer, which a look's line says itself only for one
    /// that says nothing else of it.
    /// </summary>
    [Fact]
    public void WhatStaysAskedOfARunThatHoldsNoState_AsksNothingOfAnySession()
    {
        Assert.Equal(
            ("the pause stays asked, and the engine takes it at its poll",
                "the pause stays in 'stop.json', and asks nothing of any session",
                "the pause stays asked, and the engine takes it at its poll; where it has left, it asks nothing of any session"),
            (FlowStopAsked.Stays("the pause", "stop.json", live: true, untaken: null, stateless: true),
                FlowStopAsked.Stays("the pause", "stop.json", live: false, untaken: null, stateless: true),
                FlowStopAsked.Stays("the pause", "stop.json", live: null, untaken: null, stateless: true)));
        Assert.Equal(
            ("the pause stays in 'stop.json', and asks nothing of any session: it is held by another process.",
                "the pause stays in 'stop.json', which does not read, and asks nothing of any session: it is not a request."),
            (FlowStopAsked.Stays("the pause", "stop.json", live: false, untaken: "it is held by another process", stateless: true),
                FlowStopAsked.Unread("the pause", "stop.json", "it is not a request", asksNoSession: true)));
        Assert.Equal(
            (false, true, true, false, false, false),
            (FlowStopAsked.AsksNoSession(live: true, stateless: true), FlowStopAsked.AsksNoSession(live: false, stateless: true), FlowStopAsked.AsksNoSession(live: null, stateless: true),
                FlowStopAsked.AsksNoSession(live: true, stateless: false), FlowStopAsked.AsksNoSession(live: false, stateless: false), FlowStopAsked.AsksNoSession(live: null, stateless: false)));

        var line = FlowStopAsked.Stays("the pause", "stop.json", live: false, untaken: null, stateless: true);
        Assert.Equal(
            ($"{line}; {FlowStopAsked.NoSessionGoesOn}", "the pause stays asked"),
            (new FlowStopLook(line, FlowAskedFate.Stays, AsksNoSession: true).Explained, new FlowStopLook("the pause stays asked", FlowAskedFate.Stays).Explained));
    }

    /// <summary>
    /// What the run's state holds of the requests asked of its engine decides by identity what <c>stop.json</c> holds: a
    /// copy of the request handed on, of ones acted on, or of ones closed is held - never asked anew - and the copy of ones
    /// acted on asks nothing; a record of a copy the file holds no more is dropped, and closing joins what is closed once.
    /// </summary>
    [Fact]
    public void WhatTheStateHolds_DecidesByIdentity_WhatStopJsonHolds()
    {
        var file = new FlowFile(1, "r1", "flow", "digest", new Dictionary<string, string>(), "Paused", new FlowBudgetRecord(0, 0, 0), 0, [], [], DateTimeOffset.UnixEpoch);
        var owner = new RunOwner("here", 7, DateTimeOffset.UnixEpoch);
        var handed = FlowStopFile.Asked(new FlowStopPause(false, DateTimeOffset.UnixEpoch), stop: null);
        var acted = FlowStopFile.Asked(pause: null, new FlowStopStop(DateTimeOffset.UnixEpoch));
        var anew = FlowStopFile.Asked(pause: null, new FlowStopStop(DateTimeOffset.UnixEpoch));
        var state = file with { Handed = new FlowHanded(handed, owner, Polled: true, Unremoved: handed), Acted = new FlowActed(acted) };

        Assert.Equal((true, true, false), (state.Holds(handed), state.Holds(acted), state.Holds(anew)));
        Assert.Equal((false, true, false), (state.AsksNothing(handed), state.AsksNothing(acted), state.AsksNothing(anew)));
        Assert.Equal((false, false), (state.Holds(handed.With(anew)), state.AsksNothing(acted.With(anew))));
        Assert.Equal(((FlowActed?)null, (FlowStopFile?)null), (state.Seen(anew).Acted, state.Seen(anew).Handed?.Unremoved));
        Assert.Equal(((FlowActed?)null, handed), (state.Seen(handed).Acted, state.Seen(handed).Handed?.Unremoved));
        Assert.Same(file, file.Seen(null));
        Assert.Equal(new FlowActed(acted), state.Seen(acted).Acted);
        Assert.Equal(acted.With(anew), (file with { Status = "Done" }).Closing(acted).Closing(anew).Closing(acted).Closed);
        Assert.Equal(new FlowActed(acted.With(anew)), FlowActed.Join(new FlowActed(acted), new FlowActed(anew)));
    }

    /// <summary>
    /// What became of the request a command asked is decided by one owner, by its identity, from one look at
    /// <c>stop.json</c> and the run's state - never by its kind: closed, acted on, handed on, taken back, kept, staying asked,
    /// or taken; and a request handed on is worded to the command without an order of the asks.
    /// </summary>
    [Fact]
    public void WhatBecameOfACommandsRequest_IsDecidedByItsIdentity()
    {
        var file = new FlowFile(1, "r1", "flow", "digest", new Dictionary<string, string>(), "Running", new FlowBudgetRecord(0, 0, 0), 0, [], [], DateTimeOffset.UnixEpoch);
        var owner = new RunOwner("here", 7, DateTimeOffset.UnixEpoch);
        var mine = FlowStopFile.Asked(pause: null, new FlowStopStop(DateTimeOffset.UnixEpoch));
        var other = FlowStopFile.Asked(pause: null, new FlowStopStop(DateTimeOffset.UnixEpoch));
        var pause = FlowStopFile.Asked(new FlowStopPause(false, DateTimeOffset.UnixEpoch), stop: null);

        Assert.Equal(
            [FlowAskedFate.Closed, FlowAskedFate.Closed, FlowAskedFate.Acted, FlowAskedFate.Acted, FlowAskedFate.Handed, FlowAskedFate.Handed],
            new[]
            {
                FlowStopAsked.Fate(mine, null, file with { Status = "Done", Closed = mine }),
                FlowStopAsked.Fate(mine, mine, file with { Status = "Done" }),
                FlowStopAsked.Fate(mine, mine, file with { Acted = new FlowActed(mine) }),
                FlowStopAsked.Fate(mine, null, file with { Acted = new FlowActed(mine) }),
                FlowStopAsked.Fate(mine, mine, file with { Handed = new FlowHanded(mine, owner, Unremoved: mine) }),
                FlowStopAsked.Fate(mine, other, file with { Handed = new FlowHanded(pause.With(mine), owner) }),
            });
        Assert.Equal(
            [FlowAskedFate.TakenBack, FlowAskedFate.Kept, FlowAskedFate.Stays, FlowAskedFate.Taken, FlowAskedFate.Taken],
            new[]
            {
                FlowStopAsked.Fate(mine, mine, file, takenBack: true),
                FlowStopAsked.Fate(mine, other.With(mine), file),
                FlowStopAsked.Fate(mine, mine, null),
                FlowStopAsked.Fate(mine, other, file with { Acted = new FlowActed(other) }),
                FlowStopAsked.Fate(mine, null, file with { Handed = new FlowHanded(other, owner) }),
            });
        Assert.Equal(
            ["the stop", "the stop, joined by another asked beside it,", "the stop joined with the pause, which ends with it,", "the stop"],
            new[] { FlowStopAsked.JoinedAs(mine, mine), FlowStopAsked.JoinedAs(mine.With(other), mine), FlowStopAsked.JoinedAs(pause.With(mine), pause), FlowStopAsked.JoinedAs(mine.With(other), null) });
    }

    /// <summary>
    /// Whether <c>stop.json</c> holds a copy is told by the records alone, never by the run's done end: over a run that ended
    /// done a request asked anew is one that end closes (FlowRequestsHeld.Weigh), yet a copy of no record
    /// (FlowRequestsHeld.Holds) - so a later ask joins it, never writes over it, and a poll closes it, never removes it as a
    /// copy taken before.
    /// </summary>
    [Fact]
    public void ARequestAskedAnewOfADoneRun_IsClosedByItsEnd_YetACopyOfNoRecord()
    {
        var done = new FlowFile(1, "r1", "flow", "digest", new Dictionary<string, string>(), "Done", new FlowBudgetRecord(0, 0, 0), 0, [], [], DateTimeOffset.UnixEpoch);
        var anew = FlowStopFile.Asked(pause: null, new FlowStopStop(DateTimeOffset.UnixEpoch));

        Assert.Equal((FlowAskedFate.Closed, false, true), (done.Weigh(anew), done.Requests.Holds(anew), done.Closing(anew).Requests.Holds(anew)));
    }

    /// <summary>
    /// What else <c>stop.json</c> holds beside the request a command asked is decided by one owner each, by identity: another
    /// asker's request the run's state holds nothing of is one asked since, which stays asked (FlowStopAsked.Since); another's
    /// copy the state records as asking nothing - acted on, closed by the done end, or taken back by <c>--now</c> - is never
    /// said asked since, but a copy said for what it is (FlowStopAsked.OthersCopy); and a file holding the command's own
    /// request, or one the command took back, is neither.
    /// </summary>
    [Fact]
    public void WhatElseStopJsonHolds_BesideACommandsRequest_IsAskedSinceOrAnothersCopy_ByIdentity()
    {
        var file = new FlowFile(1, "r1", "flow", "digest", new Dictionary<string, string>(), "Running", new FlowBudgetRecord(0, 0, 0), 0, [], [], DateTimeOffset.UnixEpoch);
        var mine = FlowStopFile.Asked(new FlowStopPause(false, DateTimeOffset.UnixEpoch), stop: null);
        var other = FlowStopFile.Asked(pause: null, new FlowStopStop(DateTimeOffset.UnixEpoch));
        FlowFile[] asksNothing = [file with { Acted = new FlowActed(other) }, file with { Status = "Done", Closed = other }, file with { TakenBack = other }];

        FlowStopFile?[] since =
        [
            FlowStopAsked.Since(mine, other, file),
            FlowStopAsked.Since(mine, other, file, takenBack: true),
            FlowStopAsked.Since(mine, other.With(mine), file),
            .. asksNothing.Select(state => FlowStopAsked.Since(mine, other, state)),
        ];
        FlowAskedFate?[] copies =
        [
            FlowStopAsked.OthersCopy(mine, other, file),
            .. asksNothing.Select(state => FlowStopAsked.OthersCopy(mine, other, state)),
            FlowStopAsked.OthersCopy(mine, other.With(mine), file with { Acted = new FlowActed(other.With(mine)) }),
        ];

        Assert.Equal([other, null, null, null, null, null], since);
        Assert.Equal([null, FlowAskedFate.Acted, FlowAskedFate.Closed, FlowAskedFate.EndedNow, null], copies);
    }

    /// <summary>
    /// What the run's state holds of the requests is decided by one owner (FlowRequestsHeld), by identity: what
    /// stop-orchestrator --now takes back - the request handed on, joined with one asked anew - is recorded taken back, so a
    /// copy of either asks nothing and a command's request within it was taken back by --now; a done end closes the two as one,
    /// the request handed on taken out as one acted on. One identity both handed on and acted on, taken back or closed - one
    /// of the requests a joined record holds among them - and a request handed on over a run that ended done, are refused; a
    /// closed request is carried beside any status.
    /// </summary>
    [Fact]
    public void WhatTheStateHolds_IsDecidedByItsOneOwner_ByIdentity()
    {
        var file = new FlowFile(1, "r1", "flow", "digest", new Dictionary<string, string>(), "Running", new FlowBudgetRecord(0, 0, 0), 0, [], [], DateTimeOffset.UnixEpoch);
        var owner = new RunOwner("here", 7, DateTimeOffset.UnixEpoch);
        var handed = FlowStopFile.Asked(new FlowStopPause(false, DateTimeOffset.UnixEpoch), stop: null);
        var anew = FlowStopFile.Asked(pause: null, new FlowStopStop(DateTimeOffset.UnixEpoch));
        var held = new FlowRequestsHeld(new FlowHanded(handed, owner, Polled: true, Unremoved: handed));

        var back = held.TakingBack(anew);
        Assert.Equal(((FlowHanded?)null, handed.With(anew)), (back.Handed, back.TakenBack));
        Assert.Equal((FlowAskedFate.EndedNow, FlowAskedFate.EndedNow, true, false), (back.Weigh(handed), back.Weigh(anew), back.Holds(anew), FlowRequestsHeld.AsksNothing(FlowAskedFate.Handed)));
        Assert.Equal((FlowAskedFate.EndedNow, FlowAskedFate.EndedNow), (FlowStopAsked.Fate(anew, null, file.With(back)), FlowStopAsked.Fate(handed, handed, file.With(back))));
        Assert.Equal(
            "the pause was taken back by stop-orchestrator --now, with the engine it ended; 'stop.json' still holds its copy, which the next poll, claim or take-back removes, never taking it a second time",
            FlowStopAsked.Copied(handed, FlowAskedFate.EndedNow, "stop.json", untaken: null));
        Assert.Same(back, back.TakingBack(anew: null));

        var ended = held.EndedDone(anew);
        Assert.Equal(((FlowHanded?)null, handed.With(anew), new FlowActed(handed)), (ended.Handed, ended.Closed, ended.Acted));
        Assert.Equal(handed.With(anew), held.Closes(anew));

        Assert.Equal(
            [
                "it holds one request both handed on and acted on",
                "it holds one request both handed on and taken back",
                "it holds one request both handed on and closed",
                "it hands a request on, and the run is done, which closes every request asked of it",
            ],
            new[]
            {
                file.With(held with { Acted = new FlowActed(handed) }).Problem(),
                file.With(held with { TakenBack = handed }).Problem(),
                file.With(new FlowRequestsHeld(new FlowHanded(handed.With(anew), owner, Polled: true), Closed: anew)).Problem(),
                (file with { Status = "Done" }).With(held).Problem(),
            });
        Assert.Equal(((string?)null, (string?)null), (file.With(ended).Problem(), (file with { Status = "Done" }).With(ended).Problem()));
    }

    /// <summary>
    /// What a command finds of the request it asked where stop.json keeps it joined is said without an order of the asks -
    /// one of its kind beside it, or a stop that ends its pause; where the file keeps it no more, what the file holds is said
    /// as asked since; a request the file does not keep is never worded as kept.
    /// </summary>
    [Fact]
    public void ARequestKeptInStopJson_IsSaidWithoutAnOrderOfTheAsks()
    {
        var pause = new FlowStopFile(1, new FlowStopPause(false, DateTimeOffset.UnixEpoch));
        var stop = new FlowStopFile(1, Stop: new FlowStopStop(DateTimeOffset.UnixEpoch));

        Assert.Equal("the stop joined with the pause, which ends with it, stays asked, and the engine takes it at its poll", FlowStopAsked.Kept(pause, pause.With(stop), "stop.json", live: true));
        Assert.Equal("the stop joined with the pause, which ends with it, stays asked, and the run's next session takes it as it begins", FlowStopAsked.Kept(pause, stop.With(pause), "stop.json", live: false));
        Assert.Equal("the pause, joined by another asked beside it, stays asked, and the engine takes it at its poll, or the run's next session as it begins", FlowStopAsked.Kept(pause, pause.With(pause with { Parts = [pause.Asks[0] with { Id = "beside" }] }), "stop.json", live: null));
        Assert.Equal("the pause asked since stays asked, and the run's next session takes it as it begins", FlowStopAsked.AskedSince(pause, "stop.json", live: false));
        Assert.Equal("found", Assert.Throws<ArgumentException>(() => FlowStopAsked.Kept(stop, pause.With(pause with { Parts = [pause.Asks[0] with { Id = "beside" }] }), "stop.json", live: true)).ParamName);
    }

    /// <summary>
    /// What a request asked over another in stop.json is told of the one asked before it, in the one wording of each pair:
    /// a stop over a stop joins it; a stop over a pause ends it with it; a pause over a stop keeps no pause beside it; a
    /// pause over a pause joins it, saying where it stops the machine steps the other did not - never where the other did.
    /// </summary>
    [Fact]
    public void ARequestAskedOverAnother_IsToldWhatBecameOfIt_InOneWordingEach()
    {
        var stop = new FlowStopFile(1, Stop: new FlowStopStop(DateTimeOffset.UnixEpoch));
        var pause = new FlowStopFile(1, new FlowStopPause(false, DateTimeOffset.UnixEpoch));
        var all = new FlowStopFile(1, new FlowStopPause(true, DateTimeOffset.UnixEpoch));

        Assert.Equal(
            [
                "a stop asked before stays asked, and this one joins it",
                "it is asked over the pause asked before, which ends with it",
                "a stop asked before stays asked, and the engine stops where it stands: no pause is kept beside it",
                "the pause asked before stays asked, and this one joins it",
                "the pause asked before stays asked, and this one joins it, stopping the machine steps too",
                "the pause asked before stays asked, and this one joins it",
            ],
            new[]
            {
                FlowStopAsked.Joined(stop, stop),
                FlowStopAsked.Joined(stop, pause),
                FlowStopAsked.Joined(pause, stop),
                FlowStopAsked.Joined(pause, pause),
                FlowStopAsked.Joined(all, pause),
                FlowStopAsked.Joined(pause, all),
            });
    }

    /// <summary>
    /// What a plan update did to an instance is held to its own rules in the instance's record: it was ended for an
    /// update by that update's id, and only an instance of the work-item group carries an update's piece or visits
    /// another again, for a piece, by that instance's id. Only an item's own record says whose work item it carries on:
    /// an item's, with a piece or with none, and that of the instance it visits again, where it visits one.
    /// </summary>
    [Fact]
    public void WhatAPlanUpdateDidToAnInstance_IsHeldToItsOwnRules()
    {
        var group = new FlowStepRecord("rounds.items[1]", "rounds.items", true, "Running", 1, 1, [], [], PieceOf: "u1", AgainOf: "rounds.items[0]");
        var step = new FlowStepRecord("rounds.items[0].build", "rounds.items.build", false, "Stopped", 1, 1, [], [], EndedFor: "u1");

        Assert.Null(group.Problem(Ids));
        Assert.Null(step.Problem(Ids));
        Assert.Equal("it was ended for 'later', which is not an update's id", (step with { EndedFor = "later" }).Problem(Ids));
        Assert.Equal("it carries a piece of 'x1', which is not an update's id", (group with { PieceOf = "x1" }).Problem(Ids));
        Assert.Equal("it carries a piece of a plan update, and only an instance of the work-item group does", (step with { PieceOf = "u1" }).Problem(Ids));
        Assert.Equal("it visits 'nowhere!' again, which is not an instance id", (group with { AgainOf = "nowhere!" }).Problem(Ids));
        Assert.Equal("it visits itself again", (group with { AgainOf = group.Instance }).Problem(Ids));
        Assert.Equal("it visits an instance again for no piece of a plan update", (group with { PieceOf = null }).Problem(Ids));

        var carries = group with { AgainOf = null, CarriesOn = "rounds.items[1]" };

        Assert.Null(carries.Problem(Ids));
        Assert.Null((carries with { CarriesOn = "rounds.items[0]" }).Problem(Ids));
        Assert.Null((carries with { CarriesOn = "rounds.items[0]", PieceOf = null }).Problem(Ids));
        Assert.Null((group with { CarriesOn = "rounds.items[0]" }).Problem(Ids));
        Assert.Equal("it visits 'rounds.items[0]' again, and says it carries on the work item of 'rounds.items[1]'", (group with { CarriesOn = "rounds.items[1]" }).Problem(Ids));

        foreach (var other in new[] { step, carries with { Instance = "rounds.items" }, carries with { Instance = "rounds#1" }, carries with { Instance = "rounds.items[1].part" } })
        {
            Assert.Equal(
                "it says whose work item it carries on, and only an item's own record does",
                (other with { PieceOf = null, CarriesOn = "rounds.items[0]" }).Problem(Ids));
        }

        foreach (var other in new[] { "nowhere!", "rounds.items", "rounds#1", "rounds.items[0].build" })
        {
            Assert.Equal($"it carries on the work item of '{other}', which is no item's instance", (carries with { CarriesOn = other }).Problem(Ids));
        }
    }

    /// <summary>
    /// Which work items an item may carry on, where which one it carries on cannot be told, is held to its own rules in
    /// the item's record: only an item's own record says it, never beside one it says it carries on, naming at least one,
    /// each an item's own instance, never its own and each once; and it says it alone may carry on the one it names only
    /// where it names one.
    /// </summary>
    [Fact]
    public void WhichWorkItemsAnItemMayCarryOn_IsHeldToItsOwnRules()
    {
        var may = new FlowStepRecord("rounds.items[1]", "rounds.items", true, "Running", 1, 1, [], [], MayCarryOn: ["rounds.items[0]", "rounds#1.items[0]"]);
        var step = new FlowStepRecord("rounds.items[0].build", "rounds.items.build", false, "Stopped", 1, 1, [], []);

        Assert.Null(may.Problem(Ids));
        Assert.Null((may with { MayCarryOn = ["rounds.items[0]"], MayCarryOnAlone = true }).Problem(Ids));
        Assert.Null((may with { MayCarryOn = ["rounds.items[0]"], MayCarryOnAlone = false }).Problem(Ids));

        foreach (var other in new[] { step, may with { Instance = "rounds.items" }, may with { Instance = "rounds#1" }, may with { Instance = "rounds.items[1].part" } })
        {
            Assert.Equal(
                "it says whose work items it may carry on, and only an item's own record does",
                (other with { MayCarryOn = ["rounds.items[0]"] }).Problem(Ids));
        }

        Assert.Equal(
            "it says it carries on the work item of 'rounds.items[0]', and that which one it carries on cannot be told",
            (may with { CarriesOn = "rounds.items[0]" }).Problem(Ids));
        Assert.Equal("it names no work item it may carry on", (may with { MayCarryOn = [] }).Problem(Ids));

        foreach (var other in new[] { "nowhere!", "rounds.items", "rounds#1", "rounds.items[0].build" })
        {
            Assert.Equal($"it may carry on the work item of '{other}', which is no item's instance", (may with { MayCarryOn = ["rounds.items[0]", other] }).Problem(Ids));
        }

        Assert.Equal("it names its own work item among those it may carry on", (may with { MayCarryOn = ["rounds.items[0]", "rounds.items[1]"] }).Problem(Ids));
        Assert.Equal(
            "it names 'rounds.items[0]' twice among the work items it may carry on",
            (may with { MayCarryOn = ["rounds.items[0]", "rounds#1.items[0]", "rounds.items[0]"] }).Problem(Ids));

        foreach (var alone in new[] { true, false })
        {
            Assert.Equal(
                "it says whether it alone may carry on a work item, and names no one work item it may carry on",
                (may with { MayCarryOnAlone = alone }).Problem(Ids));
            Assert.Equal(
                "it says whether it alone may carry on a work item, and names no one work item it may carry on",
                (may with { MayCarryOn = null, MayCarryOnAlone = alone }).Problem(Ids));
        }
    }

    /// <summary>
    /// Only a group's own visit says whose place it took: an earlier visit's of the same member of the same scope, or
    /// itself, where it took none - read among the run's instances, as the run's record reads its steps.
    /// </summary>
    [Fact]
    public void WhosePlaceAGroupsVisitTook_IsAnEarlierVisitsOfIt_OrItself()
    {
        var visit = new FlowStepRecord("rounds#1.items+3", "rounds.items", true, "Running", 1, 3, [], []);

        foreach (var place in new[] { "rounds#1.items", "rounds#1.items+2", "rounds#1.items+3" })
        {
            Assert.Null((visit with { InPlaceOf = place }).Problem(Ids));
        }

        foreach (var other in new[] { visit with { Group = false }, visit with { Instance = "rounds#1.items+3[0]" }, visit with { Instance = "rounds#2" } })
        {
            Assert.Equal("it says whose place it took, and only a group's visit does", (other with { InPlaceOf = "rounds#1.items" }).Problem(Ids));
        }

        Assert.Equal("it took the place of 'nowhere!', which is not an instance id", (visit with { InPlaceOf = "nowhere!" }).Problem(Ids));

        foreach (var other in new[] { "rounds#1.items+4", "rounds#1.other", "rounds#2.items", "items", "rounds#1.items[0]" })
        {
            Assert.Equal($"it took the place of '{other}', which is no earlier visit of it", (visit with { InPlaceOf = other }).Problem(Ids));
        }

        // The run's record holds each of its steps where it stands among the run's instances, as it reads them itself.
        var flow = new FlowFile(1, "r1", "flow", "digest", new Dictionary<string, string>(), "Running", new FlowBudgetRecord(0, 0, 0), 0, [visit with { InPlaceOf = "rounds#1.items" }], [], DateTimeOffset.UnixEpoch);

        Assert.Null(flow.Problem());
        Assert.Equal(
            "its steps hold one that is not a record: it took the place of 'rounds#2.items', which is no earlier visit of it",
            (flow with { Steps = [visit with { InPlaceOf = "rounds#2.items" }] }).Problem());
    }

    /// <summary>
    /// A record whose id is a key keeps its link - the key it stands in, its own mark - and a spelt one keeps none: each
    /// held to its shape. The run's record holds each key where its link makes it, and one whose link reaches no record of
    /// the run is none of it.
    /// </summary>
    [Fact]
    public void AKeysRecord_KeepsItsLink_AndASpeltOneNone()
    {
        var tree = new FlowInstanceTree(keyed: true);
        var rounds = tree.Member(null, "rounds", 1);
        var first = tree.IterationAt(rounds, 1);
        var fix = tree.Member(first, "fix", 2);
        FlowStepRecord Linked(string id, string step, bool group) => new FlowStepRecord(id, step, group, "Running", 1, tree.VisitOf(id), [], []) { Parent = tree.LinkOf(id).Parent, Mark = tree.LinkOf(id).Mark };
        var keyed = Linked(fix, "rounds.fix", false);
        var spelt = new FlowStepRecord("rounds#1.fix+2", "rounds.fix", false, "Running", 1, 2, [], []);

        Assert.Null(keyed.Problem());
        Assert.Null(spelt.Problem());
        Assert.Equal("its id is a key, and it keeps no link to the instance it stands in", (keyed with { Mark = null }).Problem());
        Assert.Equal("it keeps a link to the instance it stands in, and only a key's record does", (spelt with { Mark = "fix+2" }).Problem());
        Assert.Equal("it stands in 'rounds#1', which is not an instance's key", (keyed with { Parent = "rounds#1" }).Problem());

        foreach (var mark in new[] { string.Empty, "rounds.fix", "fix+", "#x", "[", "fix#2", "fix+2[0]", "#1[0]", "#2+3" })
        {
            Assert.Equal($"'{mark}' is not an instance's own mark", (keyed with { Mark = mark }).Problem());
        }

        var flow = new FlowFile(1, "r1", "flow", "digest", new Dictionary<string, string>(), "Running", new FlowBudgetRecord(0, 0, 0), 0, [Linked(rounds, "rounds", true), Linked(first, "rounds", true), keyed], [], DateTimeOffset.UnixEpoch);

        Assert.Null(flow.Problem());
        Assert.Equal("rounds#1.fix+2", FlowInstanceTree.Of(flow).Spelt(fix));
        Assert.Equal(
            $"its steps hold one that is not a record: '{fix}' names no instance its run holds",
            (flow with { Steps = [flow.Steps[0], keyed] }).Problem());
    }

    /// <summary>
    /// The run's records of a run this build began, whose instances are keys, link each step in the run's record of every
    /// step and in its own, and spell it in neither: a reader holds the run's instances again from the run's record and
    /// spells each where it says it, and a step's own record, kept under the instance's key itself, keeps its link alone -
    /// one length at any depth. Red where a record copies its whole spelling (FlowRunRecords.WriteStepFiles).
    /// </summary>
    [Fact]
    public void AKeyedRunsRecords_LinkEachStep_AndSpellItInNone()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: rounds
                repeat:
                  until: 'false'
                  maxIterations: 2
                steps:
                  - name: fix
                    type: orient
            """);
        var (harness, layout, _, records) = Records("r1", temp.Path, definition, new ManualClock());
        var ids = new FlowInstanceTree(keyed: true);
        var rounds = ids.Member(null, "rounds", 1);
        var first = ids.IterationAt(rounds, 1);
        var fix = ids.Member(first, "fix", 2);
        FlowSnapshotStep Step(string id, string step, bool group)
            => new(id, definition.PlaceOf(step), group ? null : "orient", group, FlowInstanceState.Running, 1, ids.VisitOf(id), null, null, null, null, null, null, null, null, null, null, null, null, null, FlowValue.Missing, null, null, [], []);

        using (records)
        {
            ((IFlowRecords)records).Write(
                FlowChangeKind.Step,
                new FlowSnapshot(FlowRunStatus.Running, null, new FlowBudgetRecord(0, 0, 0), 0, null, [Step(rounds, "rounds", true), Step(first, "rounds", true), Step(fix, "rounds.fix", false)], []) { Ids = ids },
                fix);
        }

        var flow = harness.OrchestrationStore.ReadFlow(layout)!;

        Assert.Equal<(string?, string?)>([(null, "rounds"), (rounds, "#1"), (first, "fix+2")], flow.Steps.Select(step => (step.Parent, step.Mark)));
        Assert.Equal("rounds#1.fix+2", FlowInstanceTree.Of(flow).Spelt(fix));

        var own = harness.OrchestrationStore.ReadStepRecord(layout.StepRecordFile(fix))!;

        Assert.Equal((first, "fix+2"), (own.Parent, own.Mark));
        Assert.DoesNotContain("rounds#1", File.ReadAllText(layout.StepRecordFile(fix)), StringComparison.Ordinal);
        Assert.Equal(fix, OrchestratorLayout.StepDirectoryName(fix));
    }

    /// <summary>
    /// The state of a run of keys written to the disk and read back, however deep its steps nest: each record's id, the one
    /// it stands in and its own mark take one length, so what names its instances grows as many records as there are, and
    /// the deepest is spelt whole again from the links alone. What names the declared step beside them is as long at any
    /// depth too (<see cref="WhatNamesADeclaredStep_IsAsLongAtAnyDepth_InARecordAnEventAndAThread"/>).
    /// </summary>
    [Fact]
    public void AKeyedRunsState_NamesItsInstancesInTextLinearInTheirDepth_AndSpellsTheDeepestAgain() => LinearWork.AtAnySize(depth =>
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");

        harness.FileSystem.CreateDirectory(layout.Directory);

        // Every record is the same but for its links, so the text one more step takes is one record's.
        Assert.Equal(Written(depth + 2) - Written(depth + 1), Written(depth + 1) - Written(depth));

        var flow = harness.OrchestrationStore.ReadFlow(layout)!;

        Assert.Equal(depth, flow.Steps.Count);
        Assert.Equal(string.Join('.', Enumerable.Repeat("g", depth)), FlowInstanceTree.Of(flow).Spelt(flow.Steps[^1].Instance));

        long Written(int deep)
        {
            var ids = new FlowInstanceTree(keyed: true);
            var steps = new List<FlowStepRecord>(deep);

            for (string? at = null; steps.Count < deep;)
            {
                var scope = at;
                at = ids.Member(scope, "g", 1);
                steps.Add(new FlowStepRecord(at, "g", steps.Count < deep - 1, "Running", 1, 1, [], []) { Parent = scope, Mark = "g" });
            }

            // A run of its own each time: over one that stands, the log would say what differs alone.
            File.Delete(layout.FlowFile);
            harness.OrchestrationStore.WriteFlow(layout, new FlowFile(1, "r1", "flow", "digest", new Dictionary<string, string>(), "Running", new FlowBudgetRecord(0, 0, 0), 0, steps, [], DateTimeOffset.UnixEpoch));
            return new FileInfo(layout.StepsFile).Length;
        }
    });

    /// <summary>
    /// A declared step is named in a run's records by its own name and its number in the definition, never by its dotted path:
    /// the record of a step, the event that tells of it and the thread of its failure are as long for a step 100,000 groups
    /// deep as for one a single group deep, but for the digits of its number.
    /// </summary>
    [Fact]
    public void WhatNamesADeclaredStep_IsAsLongAtAnyDepth_InARecordAnEventAndAThread()
    {
        var shallow = Written(1);

        LinearWork.AtAnySize(depth => Assert.Equal(shallow, Written(depth)));

        static (int Record, int Event, int Thread) Written(int depth)
        {
            var tree = FlowScope.Of(DeepFlow.Read(DeepFlow.Nest(
                depth,
                (level, inner) => [DeepFlow.Map(("name", DeepFlow.Text(DeepFlow.Name("g", level))), ("steps", inner))],
                DeepFlow.Step("leaf", "orient"))));
            var leaf = tree.All[^1];
            var ids = new FlowInstanceTree(keyed: true);
            string? scope = null;

            foreach (var group in tree.All.SkipLast(1))
            {
                scope = ids.Member(scope, group.Name, 1);
            }

            var instance = ids.Member(scope, leaf.Name, 1);
            var record = FlowRunRecords.StepRecordOf(WorkflowStatusTests.SnapshotStep(instance, leaf, "orient", group: false, FlowInstanceState.Running, DateTimeOffset.UnixEpoch, null), ids);
            var happened = new FlowEvent(1, DateTimeOffset.UnixEpoch, FlowEvent.KindOf(FlowChangeKind.Step), instance, record.Step, Place: record.Place);
            var digits = leaf.Index.ToString(System.Globalization.CultureInfo.InvariantCulture).Length;

            Assert.Equal((depth, "leaf", depth), (leaf.Index, record.Step, record.Place));
            return (Length(record) - digits, Length(happened) - digits, Length(FlowRecoveryThread.OfFailure(scope!, leaf)) - digits);
        }

        static int Length<T>(T record) => JsonSerializer.Serialize(record, JsonStateFile.LineOptions).Length;
    }

    /// <summary>
    /// The state of a run is read against its steps held once, however many it holds and however many of them are next: work
    /// linear in both. Red where each of <c>next</c> is looked for through every step.
    /// </summary>
    [Fact]
    public void WhatIsNext_IsHeldToTheStepsTheFileHolds_InWorkLinearInThem()
        => LinearWork.Holds(
            size =>
            {
                var ids = new FlowInstanceTree(keyed: true);
                var steps = Enumerable.Range(1, size)
                    .Select(at => DeepFlow.Name("s", at))
                    .Select(name => new FlowStepRecord(ids.Member(null, name, 1), name, false, nameof(FlowInstanceState.NotStarted), 1, 1, [], []) { Mark = name })
                    .ToList();
                var flow = new FlowFile(1, "r1", "flow", "digest", new Dictionary<string, string>(), nameof(FlowRunStatus.Running), new FlowBudgetRecord(0, 0, 0), 0, steps, [.. steps.Select(step => step.Instance)], DateTimeOffset.UnixEpoch);

                return () => Assert.Null(flow.Problem());
            },
            100,
            "a run's state with every step next");

    /// <summary>
    /// A run this build begins names every instance by its key in each record it writes: the run's state, each linked to the
    /// one it stands in and said by its own mark; each step's own record, in a directory of that name, which alone spells it
    /// whole; and the events. Red where the engine makes its instances in any other form.
    /// </summary>
    [Fact]
    public async Task ARunThisBuildBegins_NamesItsInstancesByKeys_AndSaysWhereEachStands()
    {
        using var temp = new TempDirectory();
        var cancel = TestContext.Current.CancellationToken;
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: items
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: build
                    type: orient
            """);
        var runner = new Runner().On("plan", _ => FlowStepResult.Ended(passed: true, 0, output: JsonNode.Parse("""{"list": ["a", "b"]}""")));
        var (harness, layout, _, records) = Records("r1", temp.Path, definition, new ManualClock());

        using (records)
        {
            Assert.Equal(FlowRunStatus.Done, (await TestAdvice.Coordinator(definition, runner, new RunnerFacts(), records: records).EndsAsync(cancel)).Status);
        }

        var flow = harness.OrchestrationStore.ReadFlow(layout)!;
        var ids = FlowInstanceTree.Of(flow);
        var spelt = flow.Steps.ToDictionary(step => ids.Spelt(step.Instance), step => step, StringComparer.Ordinal);

        Assert.Equal(["items", "items[0]", "items[0].build", "items[1]", "items[1].build", "plan"], spelt.Keys.Order(StringComparer.Ordinal));
        Assert.All(flow.Steps, step => Assert.True(FlowInstanceId.IsKey(step.Instance), step.Instance));
        Assert.Equal<(string?, string?)>((null, "items"), (spelt["items"].Parent, spelt["items"].Mark));
        Assert.Equal<(string?, string?)>((spelt["items"].Instance, "[1]"), (spelt["items[1]"].Parent, spelt["items[1]"].Mark));
        Assert.Equal<(string?, string?)>((spelt["items[1]"].Instance, "build"), (spelt["items[1].build"].Parent, spelt["items[1].build"].Mark));

        var build = spelt["items[1].build"].Instance;
        var file = Assert.Single(
            Directory.EnumerateFiles(layout.Directory, OrchestratorLayout.StepRecordFileName, SearchOption.AllDirectories),
            file => Path.GetFileName(Path.GetDirectoryName(file)) == build);
        var own = harness.OrchestrationStore.ReadStepRecord(file)!;

        Assert.Equal<(string, string?, string?)>((build, spelt["items[1]"].Instance, "build"), (own.Instance, own.Parent, own.Mark));

        var said = FlowEventLog.Read(harness.FileSystem, layout.EventsFile).Events.Select(read => read.Instance).OfType<string>().ToHashSet(StringComparer.Ordinal);

        Assert.Subset(flow.Steps.Select(step => step.Instance).ToHashSet(StringComparer.Ordinal), said);
        Assert.Contains(build, said);
    }

    /// <summary>
    /// The run's instances, as a run an earlier release made spells them: where a record says its instance stands among
    /// the run's is read by the reader that holds them (<see cref="FlowStepRecord.Problem(FlowInstanceTree)"/>).
    /// </summary>
    private static FlowInstanceTree Ids { get; } = new(keyed: false);

    /// <summary>
    /// Only a visit that failed says a next visit is owed in its place - a group's retried, and an always step's
    /// whose failure is left to the always phase alike - and the store writes and reads it back as it is; one of any other
    /// state is refused, saying so, by the store's write and by its read.
    /// </summary>
    [Fact]
    public void ARetriedVisit_IsOneThatFailed_AGroupsOrAStepsAlike()
    {
        using var temp = new TempDirectory();
        var store = new HarnessFactory().OrchestrationStore;
        var file = Path.Combine(temp.Path, OrchestratorLayout.StepRecordFileName);
        var always = new FlowStepRecord("report", "report", false, nameof(FlowInstanceState.Failed), 1, 1, [], [], Retried: true);
        const string Refused = "it says a next visit is owed in its place, and only a visit that failed does";

        foreach (var failed in new[] { always, always with { Instance = "rounds", Step = "rounds", Group = true } })
        {
            Assert.Null(failed.Problem());
            store.WriteStepRecord(file, failed);
            var read = store.ReadStepRecord(file)!;
            Assert.Equal((failed.Instance, failed.Group, failed.State, (bool?)true), (read.Instance, read.Group, read.State, read.Retried));
        }

        foreach (var state in Enum.GetNames<FlowInstanceState>().Where(state => state != nameof(FlowInstanceState.Failed)))
        {
            Assert.Equal(Refused, (always with { State = state }).Problem());
            Assert.Null((always with { State = state, Retried = null }).Problem());
            Assert.Contains(Refused, Assert.Throws<InvalidOperationException>(() => store.WriteStepRecord(file, always with { State = state })).Message, StringComparison.Ordinal);
        }

        // A record on the disk that says it of a visit done is refused as it is read, never taken for one retried.
        store.WriteStepRecord(file, always);
        var text = File.ReadAllText(file);
        Assert.Contains("\"Failed\"", text, StringComparison.Ordinal);
        File.WriteAllText(file, text.Replace("\"Failed\"", "\"Done\"", StringComparison.Ordinal));
        Assert.Contains(Refused, Assert.Throws<DssHarness.Core.Results.HarnessException>(() => store.ReadStepRecord(file)).Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Only a group's own record says what failed it by itself, and the store writes and reads it back as it is; a step's
    /// is refused, saying so, by the store's write. A record without it - as 0.7.2 and the builds before this member wrote
    /// every record - reads as one that says none.
    /// </summary>
    [Fact]
    public void WhatFailedAGroupByItself_IsAGroupsOwnRecords_AndARecordWithoutItSaysNone()
    {
        using var temp = new TempDirectory();
        var store = new HarnessFactory().OrchestrationStore;
        var file = Path.Combine(temp.Path, OrchestratorLayout.StepRecordFileName);
        var round = new FlowStepRecord("rounds", "rounds", true, nameof(FlowInstanceState.Running), 1, 1, [], []) { Failing = new FlowGroupFailing(DssHarness.Core.Results.HarnessExit.Refused, "one more work item of 'rounds' would pass the cap") };
        const string Refused = "it says what failed a group by itself, and only a group's own record does";

        Assert.Null(round.Problem());
        store.WriteStepRecord(file, round);
        Assert.Equal(round.Failing, store.ReadStepRecord(file)!.Failing);

        var step = round with { Group = false };
        Assert.Equal(Refused, step.Problem());
        Assert.Contains(Refused, Assert.Throws<InvalidOperationException>(() => store.WriteStepRecord(file, step)).Message, StringComparison.Ordinal);

        // The record as an earlier build wrote it: no such member at all.
        store.WriteStepRecord(file, round with { Failing = null });
        Assert.DoesNotContain("\"failing\"", File.ReadAllText(file), StringComparison.Ordinal);
        Assert.Null(store.ReadStepRecord(file)!.Failing);
    }

    /// <summary>
    /// A making past a cap on the run's instances, and a new attempt's admission owed, are said by true alone: the store
    /// writes and reads true back as it is, refuses false, saying a record says it by saying nothing, and reads a record
    /// without either - as 0.7.2 and the builds before these members wrote every record - as one that says none; an
    /// admission owed is said only by a record not started. Red where false is taken, or the member is not read back.
    /// </summary>
    [Fact]
    public void AMakingPastTheCap_AndAnAdmissionOwed_AreSaidByTrueAlone_AndARecordWithoutThemSaysNone()
    {
        using var temp = new TempDirectory();
        var store = new HarnessFactory().OrchestrationStore;
        var file = Path.Combine(temp.Path, OrchestratorLayout.StepRecordFileName);
        var made = new FlowStepRecord("two", "two", false, nameof(FlowInstanceState.NotStarted), 1, 1, [], []) { PastTheCap = true, AdmissionOwed = true };

        Assert.Null(made.Problem());
        store.WriteStepRecord(file, made);
        var text = File.ReadAllText(file);
        Assert.Contains("\"pastTheCap\"", text, StringComparison.Ordinal);
        Assert.Contains("\"admissionOwed\"", text, StringComparison.Ordinal);
        var read = store.ReadStepRecord(file)!;
        Assert.Equal(((bool?)true, (bool?)true), (read.PastTheCap, read.AdmissionOwed));

        foreach (var (refused, said) in new[]
        {
            (made with { PastTheCap = false }, "it says its making was not past a cap, which a record says by saying nothing"),
            (made with { AdmissionOwed = false }, "it says no admission is owed, which a record says by saying nothing"),
            (made with { State = nameof(FlowInstanceState.Running) }, "it says a new attempt owes its admission, and only one not started does"),
        })
        {
            Assert.Equal(said, refused.Problem());
            Assert.Contains(said, Assert.Throws<InvalidOperationException>(() => store.WriteStepRecord(file, refused)).Message, StringComparison.Ordinal);
        }

        // The record as an earlier build wrote it: no such members at all.
        store.WriteStepRecord(file, made with { PastTheCap = null, AdmissionOwed = null });
        text = File.ReadAllText(file);
        Assert.DoesNotContain("\"pastTheCap\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\"admissionOwed\"", text, StringComparison.Ordinal);
        read = store.ReadStepRecord(file)!;
        Assert.Equal(((bool?)null, (bool?)null), (read.PastTheCap, read.AdmissionOwed));
    }

    /// <summary>
    /// What the session owes is written again by what each write rests on: the record of a step that says a question the
    /// disk does not hold yet before the run's questions, and the record that carries out an answer after them - so a process
    /// ended between two of them leaves the answer on the disk, which the resume carries out once, and never a record that
    /// carried it out beside a question the disk still holds open, which would be asked, and its step run, again. And while
    /// the questions' write that holds the answer fails - live, and again as what is owed is written - the record that
    /// carries it out is not written at all: owed with them and raised with what they met, both written at the next whole
    /// write. Red where every owed record is written before the questions (FlowRunRecords.WriteOwed), and where a record
    /// carrying out an answer no whole write of the questions holds is written (FlowRunRecords.CarriesOutAnUnwrittenAnswer).
    /// </summary>
    [Fact]
    public void WhatIsOwed_IsWrittenAgainByWhatEachWriteRestsOn_AnAnswerBeforeTheRecordThatCarriesItOut()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var full = new IOException("There is not enough space on the disk.");
        var failing = new WriteFailsOnce(new WriteFailsOnce(harness.FileSystem, OrchestratorLayout.QuestionsFileName, "\"answered\"", full, times: 2), OrchestratorLayout.StepRecordFileName, "\"q2\"", full);
        var seen = new WritesSeen(failing);
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
              - name: two
                type: orient
            """);
        var at = new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);
        FlowQuestionEntry Open(string id, string step) => new(
            id,
            "open",
            "pause",
            at,
            [],
            [new FlowQuestionOption("answer", "goes on with it", Text: true), new FlowQuestionOption("abort", "ends the run")],
            [],
            RaisedBy: new FlowQuestionRaisedBy("step", step));
        var answered = Open("q1", "one") with { State = "answered", Answers = [new FlowAnswerRecord("answer", at, "go on", new FlowAnswerBy("person"))] };

        using var records = new FlowRunRecords(seen, new OrchestrationStore(seen, harness.Output), layout, FlowRunContext.Of("r1", definition));
        IFlowRecords told = records;

        // q1 on the disk open, one paused on it; then its answer's write is refused, and so is the record of two, paused on q2,
        // which the refused write of the questions held too; the record of one that carries the answer out waits for it, owed.
        told.Question([Open("q1", "one")], null);
        told.Write(FlowChangeKind.Step, Snapshot([StepOf("one", FlowInstanceState.Paused) with { Question = "q1" }, StepOf("two", FlowInstanceState.Running)]), "one", "Running", "Paused");
        Assert.Same(full, Assert.Throws<IOException>(() => told.Question([answered, Open("q2", "two")], null)));
        var after = Snapshot([StepOf("one", FlowInstanceState.Done), StepOf("two", FlowInstanceState.Paused) with { Question = "q2" }]);
        Assert.Same(full, Assert.Throws<IOException>(() => told.Write(FlowChangeKind.Step, after, "two", "Running", "Paused")));
        Assert.Same(full, Assert.Throws<IOException>(() => told.Write(FlowChangeKind.Step, after, "one", "Paused", "Done")));
        var oneRecord = Path.Combine(records.StepDirectoryOf(after.StepOf("one")!), OrchestratorLayout.StepRecordFileName);
        Assert.Equal(nameof(FlowInstanceState.Paused), harness.OrchestrationStore.ReadStepRecord(oneRecord)!.State);

        // The questions' write made again fails once more: the record of two, which says q2, is written before it, and the
        // record of one stays owed with them, raised with what they met.
        seen.Done.Clear();
        Assert.Contains(full, KnownCauses.EachKept(Assert.ThrowsAny<Exception>(told.WriteOwed)));
        Assert.Equal(["two"], seen.Done.Where(path => Path.GetFileName(path) is OrchestratorLayout.QuestionsFileName or OrchestratorLayout.StepRecordFileName).Select(Said).Distinct());
        Assert.Equal((nameof(FlowInstanceState.Paused), "open"), (harness.OrchestrationStore.ReadStepRecord(oneRecord)!.State, harness.OrchestrationStore.ReadFlowQuestions(layout)!.Questions.Single(question => question.Id == "q1").State));
        Assert.True(told.Owes("one"));

        seen.Done.Clear();
        told.WriteOwed();

        Assert.Equal(["questions", "one"], seen.Done.Where(path => Path.GetFileName(path) is OrchestratorLayout.QuestionsFileName or OrchestratorLayout.StepRecordFileName).Select(Said).Distinct());
        Assert.Equal((nameof(FlowInstanceState.Done), "answered"), (harness.OrchestrationStore.ReadStepRecord(oneRecord)!.State, harness.OrchestrationStore.ReadFlowQuestions(layout)!.Questions.Single(question => question.Id == "q1").State));
        Assert.False(told.Owes("one"));

        string Said(string path) => Path.GetFileName(path) == OrchestratorLayout.QuestionsFileName ? "questions" : harness.OrchestrationStore.ReadStepRecord(path)!.Step;
    }

    /// <summary>
    /// A visit a plan update raised is on no disk before the update's entry: where the entry's write fails, neither the
    /// visit's own record nor the run's log of steps says it, and both do once the updates are whole. Red where the visit is
    /// written all the same (FlowRunRecords.CarriesOutAnUnwrittenAnswer): the next update taken gets the id of the one lost,
    /// and that visit is read as its planning.
    /// </summary>
    [Fact]
    public void AVisitAnUpdateRaised_IsWrittenOnlyOnceTheUpdatesEntryIs()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var full = new IOException("There is not enough space on the disk.");
        var files = new WriteFailsOnce(harness.FileSystem, OrchestratorLayout.UpdatesFileName, "build it too", full);
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
            """);
        var at = new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);

        using var records = new FlowRunRecords(files, new OrchestrationStore(files, harness.Output), layout, FlowRunContext.Of("r1", definition));
        IFlowRecords told = records;
        told.Write(FlowChangeKind.SessionBegan, Snapshot([]));

        Assert.Same(full, Assert.Throws<IOException>(() => told.Updates(new FlowUpdatesFile(1, "r1", at, [new FlowUpdateEntry("u1", FlowUpdateCauses.Amendment, FlowUpdateStates.UnderWay, at, Amendment: "build it too", Through: "front-end")]))));
        var raised = Snapshot([StepOf("one", FlowInstanceState.NotStarted) with { RaisedByUpdate = "u1" }]);
        Assert.Same(full, Assert.Throws<IOException>(() => told.Write(FlowChangeKind.Step, raised, "one", null, "NotStarted")));
        told.Write(FlowChangeKind.Answer, raised);
        Assert.Empty(harness.OrchestrationStore.ReadFlow(layout)!.Steps);
        Assert.Empty(Directory.EnumerateFiles(layout.Directory, OrchestratorLayout.StepRecordFileName, SearchOption.AllDirectories));

        told.WriteOwed();
        told.Write(FlowChangeKind.Answer, raised);
        Assert.Equal("u1", Assert.Single(harness.OrchestrationStore.ReadFlow(layout)!.Steps).RaisedByUpdate);
        Assert.Single(Directory.EnumerateFiles(layout.Directory, OrchestratorLayout.StepRecordFileName, SearchOption.AllDirectories));
    }

    /// <summary>
    /// The state never says a redirect asking nothing beside a question the disk holds open: where the write of the questions
    /// that answers it fails, the redirect that asks no more by that answer is said asking it still, and asking none once
    /// they are whole. Red where the state says it as the engine has it (FlowRunRecords.RedirectsOf): the take-up would refuse
    /// the run as one a release older than 0.7.0 left.
    /// </summary>
    [Fact]
    public void ARedirectThatAsksNoMore_IsSaidAskingStill_UntilTheAnswerIsOnTheDisk()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var full = new IOException("There is not enough space on the disk.");
        var files = new WriteFailsOnce(harness.FileSystem, OrchestratorLayout.QuestionsFileName, "\"answered\"", full);
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
            """);
        var at = new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);
        var open = new FlowQuestionEntry(
            "q1",
            "open",
            "openAgents",
            at,
            [],
            [new FlowQuestionOption("yes", "goes back"), new FlowQuestionOption("no", "stays")],
            [],
            RaisedBy: new FlowQuestionRaisedBy("step", "one"));
        var answered = open with { State = "answered", Answers = [new FlowAnswerRecord("yes", at, null, new FlowAnswerBy("person"))] };
        var owed = new FlowRedirectRecord("one", "one", ["one"], "q1");

        using var records = new FlowRunRecords(files, new OrchestrationStore(files, harness.Output), layout, FlowRunContext.Of("r1", definition));
        IFlowRecords told = records;

        told.Question([open], null);
        told.Write(FlowChangeKind.Step, Snapshot([StepOf("one", FlowInstanceState.Done)]) with { Redirects = [owed] }, "one", "Running", "Done");
        Assert.Same(full, Assert.Throws<IOException>(() => told.Question([answered], null)));

        var asksNoMore = Snapshot([StepOf("one", FlowInstanceState.Done)]) with { Redirects = [owed with { Question = null }] };
        told.Write(FlowChangeKind.Answer, asksNoMore);
        Assert.Equal("q1", Assert.Single(harness.OrchestrationStore.ReadFlow(layout)!.Redirects!).Question);

        told.WriteOwed();
        told.Write(FlowChangeKind.Answer, asksNoMore);
        Assert.Null(Assert.Single(harness.OrchestrationStore.ReadFlow(layout)!.Redirects!).Question);
    }

    /// <summary>
    /// A record that both says a question the disk does not hold and carries out an answer no whole write of the questions
    /// holds waits on the questions, whatever else it says: written again as what is owed is written, it goes after them -
    /// the question it says is in the same write - never before, where it would meet only what their failed write met. So
    /// on a disk with room both are written, nothing is raised, and the disk holds the answer and the record that moved on
    /// from it, which a resume carries out no more. Red where such a record is put before the questions
    /// (FlowRunRecords.GoesBeforeTheQuestions).
    /// </summary>
    [Fact]
    public void ARecordThatSaysAQuestionAndCarriesOutAnUnwrittenAnswer_IsWrittenAfterTheQuestions_OnceWhatIsOwedIsWritten()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var full = new IOException("There is not enough space on the disk.");
        var seen = new WritesSeen(new WriteFailsOnce(harness.FileSystem, OrchestratorLayout.QuestionsFileName, "\"answered\"", full));
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
            """);
        var at = new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);
        FlowQuestionEntry Open(string id) => new(
            id,
            "open",
            "pause",
            at,
            [],
            [new FlowQuestionOption("answer", "goes on with it", Text: true), new FlowQuestionOption("abort", "ends the run")],
            [],
            RaisedBy: new FlowQuestionRaisedBy("step", "one"));
        var answered = Open("q1") with { State = "answered", Answers = [new FlowAnswerRecord("answer", at, "go on", new FlowAnswerBy("person"))] };

        using var records = new FlowRunRecords(seen, new OrchestrationStore(seen, harness.Output), layout, FlowRunContext.Of("r1", definition));
        IFlowRecords told = records;

        // q1 on the disk open, one paused on it; then the write that answers q1 and raises q3 fails, and the record of one,
        // gone on from q1 to wait on q3, waits for it: it says q3, which the disk holds nowhere, and carries out q1's answer.
        told.Question([Open("q1")], null);
        told.Write(FlowChangeKind.Step, Snapshot([StepOf("one", FlowInstanceState.Paused) with { Question = "q1" }]), "one", "Running", "Paused");
        Assert.Same(full, Assert.Throws<IOException>(() => told.Question([answered, Open("q3")], null)));
        Assert.Same(full, Assert.Throws<IOException>(() => told.Write(FlowChangeKind.Step, Snapshot([StepOf("one", FlowInstanceState.Paused) with { Question = "q3" }]), "one", "Paused", "Paused")));
        Assert.True(told.Owes("one"));

        seen.Done.Clear();
        told.WriteOwed();

        Assert.Equal(["questions", "one"], seen.Done.Where(path => Path.GetFileName(path) is OrchestratorLayout.QuestionsFileName or OrchestratorLayout.StepRecordFileName).Select(Said).Distinct());
        Assert.False(told.Owes("one"));
        var record = harness.OrchestrationStore.ReadStepRecord(Directory.EnumerateFiles(layout.Directory, OrchestratorLayout.StepRecordFileName, SearchOption.AllDirectories).Single())!;
        Assert.Equal<(string?, string?)>(("q3", null), (record.Question, record.Asking?.Id));
        Assert.Equal(
            [("q1", "answered"), ("q3", "open")],
            harness.OrchestrationStore.ReadFlowQuestions(layout)!.Questions.Select(question => (question.Id, question.State)));

        string Said(string path) => Path.GetFileName(path) == OrchestratorLayout.QuestionsFileName ? "questions" : harness.OrchestrationStore.ReadStepRecord(path)!.Step;
    }

    /// <summary>
    /// While a step's own record waits on the run's questions - it carries out an answer whose write failed - the run's log of
    /// steps says the step as the last write said it, never ahead of its record: a write of another step's change that lands
    /// then leaves it paused there, and so does a second, which changes nothing of it, and the first line once the questions
    /// and the record are written puts it whole, though nothing of it changed since. Red where the log puts every step changed
    /// since the last write (FlowRunRecords.LineOf), where a line forgets a step an earlier one left behind, and where a step
    /// said behind is not put once it waits no more.
    /// </summary>
    [Fact]
    public void AStepWhoseRecordWaitsOnTheQuestions_IsSaidByTheLogAsTheLastWriteSaidIt_UntilItsRecordIsWritten()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var full = new IOException("There is not enough space on the disk.");
        var files = new WriteFailsOnce(harness.FileSystem, OrchestratorLayout.QuestionsFileName, "\"answered\"", full);
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
              - name: two
                type: orient
            """);
        var at = new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);
        var open = new FlowQuestionEntry(
            "q1",
            "open",
            "pause",
            at,
            [],
            [new FlowQuestionOption("answer", "goes on with it", Text: true), new FlowQuestionOption("abort", "ends the run")],
            [],
            RaisedBy: new FlowQuestionRaisedBy("step", "one"));

        using var records = WriteFailsOnce.Records(files, harness, layout, definition);
        IFlowRecords told = records;

        told.Question([open], null);
        told.Write(FlowChangeKind.Step, Snapshot([StepOf("one", FlowInstanceState.Paused) with { Question = "q1" }, StepOf("two", FlowInstanceState.Running)]), "one", "Running", "Paused");
        Assert.Same(full, Assert.Throws<IOException>(() => told.Question([open with { State = "answered", Answers = [new FlowAnswerRecord("answer", at, "go on", new FlowAnswerBy("person"))] }], null)));
        Assert.Same(full, Assert.Throws<IOException>(() => told.Write(FlowChangeKind.Step, Snapshot([StepOf("one", FlowInstanceState.Done), StepOf("two", FlowInstanceState.Running)]), "one", "Paused", "Done")));

        // Another step's change lands while one's record waits: the log says one paused still, as its record on the disk does.
        var one = StepOf("one", FlowInstanceState.Done);
        told.Write(FlowChangeKind.Step, Snapshot([one, StepOf("two", FlowInstanceState.Running) with { Attempt = 2 }]), "two", "Running", "Running");
        Assert.Equal([("one", nameof(FlowInstanceState.Paused)), ("two", nameof(FlowInstanceState.Running))], Said());

        // And a second, one's record waiting still and nothing of it changed since.
        var after = Snapshot([one, StepOf("two", FlowInstanceState.Done) with { Attempt = 2 }]);
        told.Write(FlowChangeKind.Step, after, "two", "Running", "Done");
        Assert.Equal([("one", nameof(FlowInstanceState.Paused)), ("two", nameof(FlowInstanceState.Done))], Said());

        // The questions and the record written, the next line puts one whole, though the run's snapshot is the very one.
        told.WriteOwed();
        told.Write(FlowChangeKind.Step, after, "two", "Done", "Done");
        Assert.Equal([("one", nameof(FlowInstanceState.Done)), ("two", nameof(FlowInstanceState.Done))], Said());

        IEnumerable<(string, string)> Said() => harness.OrchestrationStore.ReadFlow(layout)!.Steps.Select(step => (step.Step, step.State));
    }

    /// <summary>
    /// Records opened anew over a run's log - a session that takes the run up - hold their first line to that log: a step
    /// whose own record waits on the questions is said as the log holds it, though the line is made of the run whole, and put
    /// whole once the questions and the record are written. Red where that line takes the step as it stands
    /// (FlowRunRecords.OwnOf), and where it leaves no word that the step is said behind.
    /// </summary>
    [Fact]
    public void TheFirstLineOfRecordsOpenedOverALog_SaysAStepWhoseRecordWaitsOnTheQuestionsAsTheLogHoldsIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var full = new IOException("There is not enough space on the disk.");
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
              - name: two
                type: orient
            """);
        var at = new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);
        var open = new FlowQuestionEntry(
            "q1",
            "open",
            "pause",
            at,
            [],
            [new FlowQuestionOption("answer", "goes on with it", Text: true), new FlowQuestionOption("abort", "ends the run")],
            [],
            RaisedBy: new FlowQuestionRaisedBy("step", "one"));

        using (var before = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            IFlowRecords first = before;
            first.Question([open], null);
            first.Write(FlowChangeKind.Step, Snapshot([StepOf("one", FlowInstanceState.Paused) with { Question = "q1" }, StepOf("two", FlowInstanceState.Running)]), "one", "Running", "Paused");
        }

        using var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.QuestionsFileName, "\"answered\"", full);
        IFlowRecords told = records;
        var after = Snapshot([StepOf("one", FlowInstanceState.Done), StepOf("two", FlowInstanceState.Done)]);

        Assert.Same(full, Assert.Throws<IOException>(() => told.Question([open with { State = "answered", Answers = [new FlowAnswerRecord("answer", at, "go on", new FlowAnswerBy("person"))] }], null)));
        told.Write(FlowChangeKind.Step, after, "two", "Running", "Done");
        Assert.Equal([("one", nameof(FlowInstanceState.Paused)), ("two", nameof(FlowInstanceState.Done))], Said());

        // The run's status counts it so too, though these records wrote no line that says it: as the log's own record does.
        told.Flush();
        Assert.Equal((1, 1, "1 open question"), Counted());

        told.WriteOwed();
        told.Write(FlowChangeKind.Step, after, "one", "Paused", "Done");
        Assert.Equal([("one", nameof(FlowInstanceState.Done)), ("two", nameof(FlowInstanceState.Done))], Said());
        told.Flush();
        Assert.Equal((0, 2, null), Counted());

        (int Paused, int Done, string? WaitingOn) Counted()
        {
            var status = harness.OrchestrationStore.ReadWorkflowStatus(layout)!;
            return (status.Progress.Paused, status.Progress.Done, status.WaitingOn is { } on ? Assert.Single(on) : null);
        }

        IEnumerable<(string, string)> Said() => harness.OrchestrationStore.ReadFlow(layout)!.Steps.Select(step => (step.Step, step.State));
    }

    /// <summary>
    /// A session's first write of the run's questions that fails reads what the session before left, and a place that read could
    /// not see past is raised beside the write's failure, neither hiding the other: refused, naming the place. Red where the
    /// place is dropped for the write's failure (FlowRunRecords.WriteQuestions).
    /// </summary>
    [Fact]
    public void AFirstWriteOfTheQuestionsThatFails_WhoseReadOfThoseLeftMeetsAPlace_RaisesThePlaceBesideIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var full = new IOException("There is not enough space on the disk.");
        var untold = new UntoldPathException(layout.QuestionsFile, layout.Directory, "is a directory this process may not look in");
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
            """);
        var at = new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);
        var open = new FlowQuestionEntry(
            "q1",
            "open",
            "pause",
            at,
            [],
            [new FlowQuestionOption("answer", "goes on with it", Text: true), new FlowQuestionOption("abort", "ends the run")],
            [],
            RaisedBy: new FlowQuestionRaisedBy("step", "one"));

        using (var before = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            ((IFlowRecords)before).Question([open], null);
        }

        var files = new WriteFailsOnce(new UntoldOnceAppended(harness.FileSystem, layout.QuestionsFile, untold), OrchestratorLayout.QuestionsFileName, "\"answered\"", full);
        using var records = WriteFailsOnce.Records(files, harness, layout, definition);
        IFlowRecords told = records;

        var raised = Assert.Throws<HarnessException>(() => told.Question([open with { State = "answered", Answers = [new FlowAnswerRecord("answer", at, "go on", new FlowAnswerBy("person"))] }], null));

        Assert.Equal(
            (HarnessExit.Refused, $"{full.Message} Then, met beside it: {KnownCauses.Refusal(untold).Message}", untold),
            (raised.ExitCode, raised.Message, raised.Untold));
    }

    /// <summary>The machine's file system, where a look at <c>path</c> meets <c>untold</c> once the file was opened to be appended to, and every look before does not.</summary>
    private sealed class UntoldOnceAppended(IFileSystem inner, string path, UntoldPathException untold) : PassThroughFileSystem(inner)
    {
        private bool _appended;

        public override PathKind KindOf(string asked) => _appended && string.Equals(asked, path, StringComparison.Ordinal) ? throw untold : base.KindOf(asked);

        public override IAppendFile OpenForAppend(string open)
        {
            var file = base.OpenForAppend(open);
            _appended |= string.Equals(open, path, StringComparison.Ordinal);
            return file;
        }
    }

    /// <summary>
    /// A step the log says behind that changes again once the questions and its record are written, before the next line, is
    /// put once by that line, as it stands then: the log reads, and says it at its new attempt. Red where a line puts the step
    /// for its change and again for being behind (FlowRunRecords.LineOf), which no reader takes.
    /// </summary>
    [Fact]
    public void AStepLeftBehind_ThatChangesAgainBeforeTheNextLine_IsPutOnceByIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var full = new IOException("There is not enough space on the disk.");
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
              - name: two
                type: orient
            """);
        var at = new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);
        var open = new FlowQuestionEntry(
            "q1",
            "open",
            "pause",
            at,
            [],
            [new FlowQuestionOption("answer", "goes on with it", Text: true), new FlowQuestionOption("abort", "ends the run")],
            [],
            RaisedBy: new FlowQuestionRaisedBy("step", "one"));

        using var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.QuestionsFileName, "\"answered\"", full);
        IFlowRecords told = records;

        told.Question([open], null);
        told.Write(FlowChangeKind.Step, Snapshot([StepOf("one", FlowInstanceState.Paused) with { Question = "q1" }, StepOf("two", FlowInstanceState.Running)]), "one", "Running", "Paused");
        Assert.Same(full, Assert.Throws<IOException>(() => told.Question([open with { State = "answered", Answers = [new FlowAnswerRecord("answer", at, "go on", new FlowAnswerBy("person"))] }], null)));

        var two = StepOf("two", FlowInstanceState.Done);
        told.Write(FlowChangeKind.Step, Snapshot([StepOf("one", FlowInstanceState.Running), two]), "two", "Running", "Done");
        Assert.Equal([("one", nameof(FlowInstanceState.Paused), 1), ("two", nameof(FlowInstanceState.Done), 1)], Said());

        told.WriteOwed();
        told.Write(FlowChangeKind.Step, Snapshot([StepOf("one", FlowInstanceState.Running) with { Attempt = 2 }, two]), "one", "Running", "Running");
        Assert.Equal([("one", nameof(FlowInstanceState.Running), 2), ("two", nameof(FlowInstanceState.Done), 1)], Said());

        IEnumerable<(string, string, int)> Said() => harness.OrchestrationStore.ReadFlow(layout)!.Steps.Select(step => (step.Step, step.State, step.Attempt));
    }

    /// <summary>
    /// While the run's questions refuse their write, a line of the log costs the steps it puts, never those that wait on the
    /// questions: past the line that leaves them behind, 50 lines of another step take the same steps with 10 waiting or with
    /// 1,010, each waiting step said paused throughout; the run's status, written once a pass however many lines it made,
    /// costs the same for each waiting step; and the first line once the questions are written looks at each once, the line after
    /// at none. Red where a line looks at every step an answer is held unwritten of, or said behind (FlowRunRecords.LineOf).
    /// </summary>
    [Fact]
    public void WhileTheQuestionsRefuseTheirWrite_ALineOfTheLogCostsWhatItPuts_HoweverManyStepsWaitOnThem()
    {
        var at = new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);
        var definition = Parse("""
            name: flow
            steps:
              - name: other
                type: orient
            """);
        var few = Steps(10);
        var more = Steps(510);
        var most = Steps(1010);

        Assert.Equal((few.Lines, few.After), (more.Lines, more.After));
        Assert.Equal((few.Lines, few.After), (most.Lines, most.After));

        // The one line that puts them costs the same for each step put, whatever their number: 500 more cost what 500 more did.
        Assert.True(more.Put > few.Put, $"the line that puts 510 steps took {more.Put} steps, and the one that puts 10 took {few.Put}");
        Assert.Equal(more.Put - few.Put, most.Put - more.Put);

        // And the status counts each waiting step at the same cost, whatever their number.
        Assert.True(more.Counting > few.Counting, $"the status took {more.Counting} steps over 510 waiting, and {few.Counting} over 10");
        Assert.Equal(more.Counting - few.Counting, most.Counting - more.Counting);

        (long Lines, long Counting, long Put, long After) Steps(int waiting)
        {
            using var temp = new TempDirectory();
            var harness = new HarnessFactory();
            var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
            var full = new IOException("There is not enough space on the disk.");
            using var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.QuestionsFileName, "\"answered\"", full);
            IFlowRecords told = records;
            string[] names = [.. Enumerable.Range(1, waiting).Select(n => $"s{n}")];
            FlowQuestionEntry[] open = [.. names.Select((name, n) => new FlowQuestionEntry($"q{n + 1}", "open", "pause", at, [], [new FlowQuestionOption("no", "stay here"), new FlowQuestionOption("go", "go on")], [], RaisedBy: new FlowQuestionRaisedBy("step", name)))];
            var steps = RecordEntries<FlowSnapshotStep>.None().With([], [StepOf("other", FlowInstanceState.Running), .. names.Select((name, n) => StepOf(name, FlowInstanceState.Paused) with { Question = $"q{n + 1}" })]);

            told.Question(open, null);
            Other(1);
            Assert.Same(full, Assert.Throws<IOException>(() => told.Question([.. open.Select(question => question with { State = "answered", Answers = [new FlowAnswerRecord("go", at, null, new FlowAnswerBy("person"))] })], null)));
            steps = steps.With([], names.Select(name => StepOf(name, FlowInstanceState.Done)));
            Other(2);
            told.Flush();

            var lines = DssHarness.Core.Work.Counted(() =>
            {
                for (var attempt = 3; attempt <= 52; attempt++)
                {
                    Other(attempt);
                }
            });

            Assert.Equal([nameof(FlowInstanceState.Paused)], Waiting());
            var counting = DssHarness.Core.Work.Counted(told.Flush);
            Assert.Equal(waiting, harness.OrchestrationStore.ReadWorkflowStatus(layout)!.Progress.Paused);
            told.WriteOwed();
            var put = DssHarness.Core.Work.Counted(() => Other(53));
            Assert.Equal([nameof(FlowInstanceState.Done)], Waiting());

            return (lines, counting, put, DssHarness.Core.Work.Counted(() => Other(54)));

            void Other(int attempt)
            {
                steps = steps.Put(StepOf("other", FlowInstanceState.Running) with { Attempt = attempt });
                told.Write(FlowChangeKind.Step, Snapshot(steps), "other", "Running", "Running");
            }

            IEnumerable<string> Waiting() => harness.OrchestrationStore.ReadFlow(layout)!.Steps.Where(step => step.Step != "other").Select(step => step.State).Distinct();
        }
    }

    /// <summary>A file system that keeps, in order, every file written whole and every log a line is appended to, by its full path.</summary>
    private sealed class WritesSeen(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        /// <summary>Every file written whole, or appended to, in order: never one whose write was refused.</summary>
        public List<string> Done { get; } = [];

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            base.WriteAtomic(path, write, cancellationToken);
            Done.Add(Path.GetFullPath(path));
        }

        public override IAppendFile OpenForAppend(string path) => new LinesSeen(base.OpenForAppend(path), _ => { }, made: _ => Done.Add(Path.GetFullPath(path)));
    }

    /// <summary>
    /// A question a step waits on whose write of the run's questions failed is said by the step's records only until a write
    /// of them is whole: the record written while the disk holds it nowhere says it, and the first written after the write
    /// made again in the same session lands says none, for the disk holds it then. Red where a whole write of the run's
    /// questions lets go of none held unwritten (FlowRunRecords.WriteQuestions).
    /// </summary>
    [Fact]
    public void AQuestionAStepWaitsOn_IsSaidByItsRecordsOnlyUntilAWriteOfTheQuestionsIsWhole()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var full = new IOException("There is not enough space on the disk.");
        var files = new WriteFailsOnce(harness.FileSystem, OrchestratorLayout.QuestionsFileName, "\"q1\"", full);
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
            """);
        var question = new FlowQuestionEntry(
            "q1",
            "open",
            "pause",
            new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero),
            [],
            [new FlowQuestionOption("answer", "goes on with it", Text: true), new FlowQuestionOption("abort", "ends the run")],
            [],
            RaisedBy: new FlowQuestionRaisedBy("step", "one"));
        var paused = Snapshot([StepOf("one", FlowInstanceState.Paused) with { Question = "q1" }]);

        using var records = WriteFailsOnce.Records(files, harness, layout, definition);
        IFlowRecords told = records;

        Assert.Same(full, Assert.Throws<IOException>(() => told.Question([question], null)));
        told.Write(FlowChangeKind.Step, paused, "one", "Running", "Paused");
        var heldNowhere = Record().Asking?.Id;

        told.Question([question], null);
        told.Write(FlowChangeKind.Step, paused, "one", "Paused", "Paused");

        Assert.Equal<(string?, string?, string?)>(("q1", "q1", null), (heldNowhere, Record().Question, Record().Asking?.Id));

        FlowStepRecord Record() => harness.OrchestrationStore.ReadStepRecord(Directory.EnumerateFiles(layout.Directory, OrchestratorLayout.StepRecordFileName, SearchOption.AllDirectories).Single())!;
    }

    /// <summary>
    /// The question a running step's attempt asks, held in the step's own record before it is on the disk, is written and
    /// read back whole, and so is it in the record of a step waiting on that very question - paused on it, or ended by it
    /// where it asks of an ending, a handler's at its bound, the step failed - which holds it while the run's log of questions
    /// does not; it is refused of a step that neither
    /// runs nor waits on it, where it is no question that reads, where it stands other than open, and where another step
    /// raised it; and a record without it - as 0.7.2 and the builds before this member wrote every record - says none. Red
    /// where any of these is taken, or the member is not read back.
    /// </summary>
    [Fact]
    public void TheQuestionAStepsAttemptAsks_IsHeldOnlyOpenAndOfItsOwnStepRunningOrWaitingOnIt_AndARecordWithoutItSaysNone()
    {
        using var temp = new TempDirectory();
        var store = new HarnessFactory().OrchestrationStore;
        var file = Path.Combine(temp.Path, OrchestratorLayout.StepRecordFileName);
        var question = new FlowQuestionEntry(
            "q1",
            "open",
            "ask",
            new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero),
            [],
            [new FlowQuestionOption("answer", "goes on with it", Text: true), new FlowQuestionOption("abort", "ends the run")],
            [],
            RaisedBy: new FlowQuestionRaisedBy("step", "think", "watcher"));
        var asking = new FlowStepRecord("think", "think", false, nameof(FlowInstanceState.Running), 1, 1, [], []) { Asking = question };

        Assert.Null(asking.Problem());
        store.WriteStepRecord(file, asking);
        Assert.Contains("\"asking\"", File.ReadAllText(file), StringComparison.Ordinal);
        Assert.Equal(JsonSerializer.Serialize(question, JsonStateFile.Options), JsonSerializer.Serialize(store.ReadStepRecord(file)!.Asking, JsonStateFile.Options));

        // The step paused on that very question, its write not yet whole: its record holds it still.
        var paused = asking with { State = nameof(FlowInstanceState.Paused), Question = "q1" };
        Assert.Null(paused.Problem());
        store.WriteStepRecord(file, paused);
        Assert.Equal(("q1", JsonSerializer.Serialize(question, JsonStateFile.Options)), (store.ReadStepRecord(file)!.Question, JsonSerializer.Serialize(store.ReadStepRecord(file)!.Asking, JsonStateFile.Options)));

        // The step a question of an ending waits on - a handler's at its bound - ended failed, its write not yet whole: its
        // record holds it too.
        var failed = paused with { State = nameof(FlowInstanceState.Failed) };
        Assert.Null(failed.Problem());
        store.WriteStepRecord(file, failed);
        Assert.Equal((nameof(FlowInstanceState.Failed), "q1", JsonSerializer.Serialize(question, JsonStateFile.Options)), (store.ReadStepRecord(file)!.State, store.ReadStepRecord(file)!.Question, JsonSerializer.Serialize(store.ReadStepRecord(file)!.Asking, JsonStateFile.Options)));

        foreach (var (refused, said) in new[]
        {
            (asking with { State = nameof(FlowInstanceState.Paused) }, "it holds the question its attempt asks, and only a running step's record, or one waiting on that very question, does"),
            (paused with { Question = "q2" }, "it holds the question its attempt asks, and only a running step's record, or one waiting on that very question, does"),
            (failed with { Question = null }, "it holds the question its attempt asks, and only a running step's record, or one waiting on that very question, does"),
            (asking with { Asking = question with { Id = "one" } }, "the question its attempt asks: 'one' is not a question's id"),
            (asking with { Asking = question with { State = "answered" } }, "the question its attempt asks stands answered, and one asked and not yet on the disk is open"),
            (asking with { Asking = question with { RaisedBy = new FlowQuestionRaisedBy("step", "after") } }, "the question its attempt asks is not one its own step raised"),
            (asking with { Asking = question with { RaisedBy = null } }, "the question its attempt asks is not one its own step raised"),
        })
        {
            Assert.Equal(said, refused.Problem());
            Assert.Contains(said, Assert.Throws<InvalidOperationException>(() => store.WriteStepRecord(file, refused)).Message, StringComparison.Ordinal);
        }

        // The record as an earlier build wrote it: no such member at all.
        store.WriteStepRecord(file, asking with { Asking = null });
        Assert.DoesNotContain("\"asking\"", File.ReadAllText(file), StringComparison.Ordinal);
        Assert.Null(store.ReadStepRecord(file)!.Asking);
    }

    /// <summary>
    /// The record of a check that opens a round says the owed work it was handed, each name once with the update that owed it:
    /// the store writes it and reads it back as it is, and refuses one that says none, names an item twice, names no item or no
    /// update, or is a group's; a check handed none has no such member. Red where the member is not read back or a refusal is
    /// left out.
    /// </summary>
    [Fact]
    public void ACheckThatOpensARound_SaysTheOwedWorkItWasHanded_EachNameOnce()
    {
        using var temp = new TempDirectory();
        var store = new HarnessFactory().OrchestrationStore;
        var file = Path.Combine(temp.Path, OrchestratorLayout.StepRecordFileName);
        var check = new FlowStepRecord("check", "check", false, nameof(FlowInstanceState.Done), 1, 1, [], []) { Joined = [new FlowJoined("one", "u1"), new FlowJoined("two", "u2")] };

        Assert.Null(check.Problem());
        store.WriteStepRecord(file, check);
        Assert.Equal([new FlowJoined("one", "u1"), new FlowJoined("two", "u2")], store.ReadStepRecord(file)!.Joined!);

        foreach (var (refused, said) in new[]
        {
            (check with { Joined = [] }, "it says the owed work it was handed, and only a check handed some does"),
            (check with { Group = true }, "it says the owed work it was handed, and only a check handed some does"),
            (check with { Joined = [new FlowJoined(" ", "u1")] }, "the owed work it was handed: a work item of it has no name"),
            (check with { Joined = [new FlowJoined("one", "first")] }, "the owed work it was handed: 'first' is not an update's id"),
            (check with { Joined = [new FlowJoined("one", "u1"), new FlowJoined("one", "u2")] }, "it was handed the owed work item 'one' twice"),
        })
        {
            Assert.Equal(said, refused.Problem());
            Assert.Contains(said, Assert.Throws<InvalidOperationException>(() => store.WriteStepRecord(file, refused)).Message, StringComparison.Ordinal);
        }

        store.WriteStepRecord(file, check with { Joined = null });
        Assert.DoesNotContain("\"joined\"", File.ReadAllText(file), StringComparison.Ordinal);
        Assert.Null(store.ReadStepRecord(file)!.Joined);
    }

    /// <summary>
    /// That the agent a create-agent step made counts in a use's own <c>maxOpenAgents</c> is said by true alone, of a step that made
    /// one; a record without it says none. Red where false or another step is taken, or the member is not read back.
    /// </summary>
    [Fact]
    public void AnAgentOfAUsesOwnPool_IsSaidByTrueAlone_OfAStepThatMadeOne()
    {
        using var temp = new TempDirectory();
        var store = new HarnessFactory().OrchestrationStore;
        var file = Path.Combine(temp.Path, OrchestratorLayout.StepRecordFileName);
        var maker = new FlowStepRecord("one", "one", false, nameof(FlowInstanceState.Done), 1, 1, [], [], "create-agent") { Made = "a1", OwnPool = true };

        Assert.Null(maker.Problem());
        store.WriteStepRecord(file, maker);
        Assert.Contains("\"ownPool\"", File.ReadAllText(file), StringComparison.Ordinal);
        Assert.Equal((bool?)true, store.ReadStepRecord(file)!.OwnPool);
        Assert.Equal("it says its agent counts in no use's own pool, which a record says by saying nothing", (maker with { OwnPool = false }).Problem());
        Assert.Equal("it says its agent counts in a use's own pool, and only a create-agent step that made one does", (maker with { Made = null }).Problem());
        Assert.Equal("it says its agent counts in a use's own pool, and only a create-agent step that made one does", (maker with { Type = "orient", Made = null }).Problem());
        Assert.Null((maker with { OwnPool = null }).Problem());
    }

    /// <summary>
    /// A skip a person's answer to the visit's failure made is said by true alone, and only by a skipped visit's record: the
    /// store writes and reads true back as it is, refuses false, saying a record says it by saying nothing, and refuses it of
    /// a visit in any other state; a record without it - as 0.7.2 and the builds before this member wrote every record -
    /// reads as one that says none, a skip no answer made. Red where false or another state is taken, or the member is not
    /// read back.
    /// </summary>
    [Fact]
    public void ASkipOverAFailure_IsSaidByTrueAlone_OfASkippedVisit_AndARecordWithoutItSaysNone()
    {
        using var temp = new TempDirectory();
        var store = new HarnessFactory().OrchestrationStore;
        var file = Path.Combine(temp.Path, OrchestratorLayout.StepRecordFileName);
        var skipped = new FlowStepRecord("rounds", "rounds", true, nameof(FlowInstanceState.Skipped), 1, 1, [], [], SkippedBecause: "skipped by the answer to its failure") { SkippedOverItsFailure = true };

        Assert.Null(skipped.Problem());
        store.WriteStepRecord(file, skipped);
        Assert.Contains("\"skippedOverItsFailure\"", File.ReadAllText(file), StringComparison.Ordinal);
        Assert.Equal((bool?)true, store.ReadStepRecord(file)!.SkippedOverItsFailure);

        foreach (var (refused, said) in new[]
        {
            (skipped with { SkippedOverItsFailure = false }, "it says no answer to its failure skipped it, which a record says by saying nothing"),
            (skipped with { State = nameof(FlowInstanceState.Running) }, "it says a person's answer to its failure skipped it, and only a skipped visit does"),
            (skipped with { State = nameof(FlowInstanceState.Failed) }, "it says a person's answer to its failure skipped it, and only a skipped visit does"),
        })
        {
            Assert.Equal(said, refused.Problem());
            Assert.Contains(said, Assert.Throws<InvalidOperationException>(() => store.WriteStepRecord(file, refused)).Message, StringComparison.Ordinal);
        }

        // The record as an earlier build wrote it: no such member at all.
        store.WriteStepRecord(file, skipped with { SkippedOverItsFailure = null });
        Assert.DoesNotContain("\"skippedOverItsFailure\"", File.ReadAllText(file), StringComparison.Ordinal);
        Assert.Null(store.ReadStepRecord(file)!.SkippedOverItsFailure);
    }

    /// <summary>
    /// Where a visit's first attempt began is said only once a later attempt began since, before its latest: the store
    /// writes and reads it back as it is, refuses one that says the latest's place, which a record says by saying nothing,
    /// one after the latest's or before the order's first place, and one beside no attempt begun; a record without it - as
    /// 0.7.2 and the builds before this member wrote every record - reads as one whose latest attempt is its first. Red
    /// where any of these is taken, or the member is not read back.
    /// </summary>
    [Fact]
    public void AVisitsFirstAttempt_IsSaidOnlyBeforeItsLatest_AndARecordWithoutItSaysItsLatestIsItsFirst()
    {
        using var temp = new TempDirectory();
        var store = new HarnessFactory().OrchestrationStore;
        var file = Path.Combine(temp.Path, OrchestratorLayout.StepRecordFileName);
        var retried = new FlowStepRecord("diagnose", "diagnose", false, nameof(FlowInstanceState.Running), 2, 1, [], [], AttemptBegan: 20) { FirstAttemptBegan = 10 };

        Assert.Null(retried.Problem());
        store.WriteStepRecord(file, retried);
        Assert.Contains("\"firstAttemptBegan\": 10", File.ReadAllText(file), StringComparison.Ordinal);
        Assert.Equal(((long?)10, (long?)20), (store.ReadStepRecord(file)!.FirstAttemptBegan, store.ReadStepRecord(file)!.AttemptBegan));

        foreach (var (refused, said) in new[]
        {
            (retried with { AttemptBegan = null }, "it says where its first attempt began, and says no attempt began"),
            (retried with { FirstAttemptBegan = 20 }, "it says its first attempt began where its latest did, which a record says by saying nothing"),
            (retried with { FirstAttemptBegan = 21 }, "it says its first attempt began at 21, after its latest began, or before the run's order counts from 1"),
            (retried with { FirstAttemptBegan = 0 }, "it says its first attempt began at 0, after its latest began, or before the run's order counts from 1"),
        })
        {
            Assert.Equal(said, refused.Problem());
            Assert.Contains(said, Assert.Throws<InvalidOperationException>(() => store.WriteStepRecord(file, refused)).Message, StringComparison.Ordinal);
        }

        // The record as an earlier build wrote it: no such member at all.
        store.WriteStepRecord(file, retried with { FirstAttemptBegan = null });
        Assert.DoesNotContain("\"firstAttemptBegan\"", File.ReadAllText(file), StringComparison.Ordinal);
        Assert.Null(store.ReadStepRecord(file)!.FirstAttemptBegan);
    }

    /// <summary>
    /// Every time a run's records hold is written in the one form, and one that has not come yet is written null, never
    /// left out: a step's record, the run's state and its pause have the same members whatever has happened.
    /// </summary>
    [Fact]
    public void EveryTimeIsWrittenInTheOneForm_AndOneNotYetComeIsWrittenNull()
    {
        var at = new DateTimeOffset(2026, 10, 19, 12, 30, 45, TimeSpan.Zero);
        var step = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(new FlowStepRecord("one", "one", false, "NotStarted", 1, 1, [], []), JsonStateFile.Options))!.AsObject();
        var file = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(
            new FlowFile(1, "r1", "flow", "digest", new Dictionary<string, string>(), "Paused", new FlowBudgetRecord(0, 0, 0), 0, [], [], at, Pause: new FlowPauseRecord("command", false, at, [])),
            JsonStateFile.Options))!.AsObject();

        Assert.Contains("startedAt", step.Select(member => member.Key));
        Assert.Contains("finishedAt", step.Select(member => member.Key));
        Assert.Null(step["startedAt"]);
        Assert.Null(step["finishedAt"]);
        Assert.Equal("2026-10-19 12:30:45", file["startedAt"]!.GetValue<string>());
        Assert.Equal("2026-10-19 12:30:45", file["pause"]!["at"]!.GetValue<string>());
        Assert.Contains("completedAt", file["pause"]!.AsObject().Select(member => member.Key));
        Assert.Null(file["pause"]!["completedAt"]);
        Assert.Equal("2026-10-19 12:30:45", FlowTimeConverter.Written(at.ToOffset(TimeSpan.FromHours(-3))));
    }

    /// <summary>A whole line of the log that is not an event is refused by its number, never skipped: history is never guessed at.</summary>
    [Fact]
    public void ACorruptWholeLineIsRefusedByItsNumber_NeverSkipped()
    {
        using var temp = new TempDirectory();
        var files = Files();
        var file = temp.Combine("events.jsonl");

        using (var log = FlowEventLog.Open(files, file, FlowEventLog.Read(files, file)))
        {
            _ = log.Append(DateTimeOffset.UtcNow, FlowChangeKind.SessionBegan, 1);
        }

        files.WriteAllTextAtomic(file, files.ReadAllText(file) + "not an event\n" + """{"seq": 3, "at": "2026-10-19 12:00:00", "kind": "resumed"}""" + "\n", TestContext.Current.CancellationToken);

        var corrupt = Assert.Throws<DssHarness.Core.Results.HarnessException>(() => FlowEventLog.Read(files, file));

        Assert.Equal(DssHarness.Core.Results.HarnessExit.Refused, corrupt.ExitCode);
        Assert.StartsWith($"line 2 of '{file}', the run's events, does not read as its next event: ", corrupt.Message, StringComparison.Ordinal);
        Assert.Throws<DssHarness.Core.Results.HarnessException>(() => FlowEventLog.Open(files, file, FlowEventLog.Read(files, file)));
    }

    /// <summary>A whole line that reads as JSON but is no event a run writes is refused by its number.</summary>
    [Fact]
    public void AWholeLineThatIsNoEvent_IsRefusedByItsNumber()
    {
        using var temp = new TempDirectory();
        var files = Files();
        var file = temp.Combine("events.jsonl");

        files.WriteAllTextAtomic(file, """{"seq": 1, "at": "2026-10-19 12:00:00", "kind": "nonsense"}""" + "\n", TestContext.Current.CancellationToken);

        var refused = Assert.Throws<DssHarness.Core.Results.HarnessException>(() => FlowEventLog.Read(files, file));

        Assert.StartsWith($"line 1 of '{file}', the run's events, does not read as its next event: 'nonsense' is not an event a run writes. ", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>A whole line whose seq is not the one after the line before it is refused by its number: a reopened log never numbers from an earlier event.</summary>
    [Fact]
    public void ALineNotNumberedOneAfterTheLastIsRefused()
    {
        using var temp = new TempDirectory();
        var files = Files();
        var file = temp.Combine("events.jsonl");

        files.WriteAllTextAtomic(file, """{"seq": 1, "at": "2026-10-19 12:00:00", "kind": "sessionBegan", "session": 1}""" + "\n" + """{"seq": 3, "at": "2026-10-19 12:00:01", "kind": "resumed", "session": 1}""" + "\n", TestContext.Current.CancellationToken);

        var refused = Assert.Throws<DssHarness.Core.Results.HarnessException>(() => FlowEventLog.Read(files, file));

        Assert.Equal(
            $"line 2 of '{file}', the run's events, does not read as its next event: its seq is 3, and the event before it was 1. Nothing was changed: an event is never guessed at, "
            + "and the run's state files - not its events - are what a resume reads; move the file aside to go on with a log of its own.",
            refused.Message);
    }

    /// <summary>A last line with no newline is set aside even where it holds a whole event: it was never durable, so its seq is never taken, and the next writer numbers from the last whole line.</summary>
    [Fact]
    public void ATornLastLineThatIsWholeJson_IsSetAside_AndItsSeqNeverTaken()
    {
        using var temp = new TempDirectory();
        var files = Files();
        var file = temp.Combine("events.jsonl");

        using (var log = FlowEventLog.Open(files, file, FlowEventLog.Read(files, file)))
        {
            _ = log.Append(DateTimeOffset.UtcNow, FlowChangeKind.SessionBegan, 1);
        }

        files.WriteAllTextAtomic(file, files.ReadAllText(file) + """{"seq": 7, "at": "2026-10-19 12:00:00", "kind": "resumed"}""", TestContext.Current.CancellationToken);

        var (events, torn) = FlowEventLog.Read(files, file);

        Assert.Equal([1], events.Select(read => read.Seq));
        Assert.Equal("""the log's last line has no newline and was set aside: '{"seq": 7, "at": "2026-10-19 12:00:00", "kind": "resumed"}'""", torn);

        using (var again = FlowEventLog.Open(files, file, FlowEventLog.Read(files, file)))
        {
            Assert.Equal(2, again.Append(DateTimeOffset.UtcNow, FlowChangeKind.Resumed, 1).Seq);
        }
    }

    /// <summary>Each step's directory is where the rule puts it: a step that names an agent with in or of inside that agent's, the create-agent that made it under the run, and every step that names none under the run.</summary>
    [Fact]
    public async Task EachStepsDirectoryIsWhereTheRulePutsIt()
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var definition = Parse("""
            name: flow
            steps:
              - name: make
                type: create-agent
                agent: worker.md
              - name: work
                type: build
                in: make
                dependsOn: [make]
              - name: plain
                type: orient
                dependsOn: [work]
            """);
        var runner = new Runner().On("make", run => FlowStepResult.Ended(passed: true, 0, output: JsonNode.Parse("""{"agent": "a1"}""")));
        var (harness, layout, _, records) = Records("r1", temp.Path, definition, clock);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);
            await coordinator.EndsAsync(TestContext.Current.CancellationToken);
        }

        Assert.True(harness.FileSystem.KindOf(layout.StepRecordFile("make")) == PathKind.File);
        Assert.True(harness.FileSystem.KindOf(layout.AgentStepRecordFile("a1", "work")) == PathKind.File);
        Assert.True(harness.FileSystem.KindOf(layout.StepRecordFile("plain")) == PathKind.File);

        var made = harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.StepRecordFile("make"));
        var work = harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.AgentStepRecordFile("a1", "work"));

        Assert.NotNull(made);
        Assert.NotNull(work);
        Assert.Equal("a1", made.Made);
        Assert.Equal("a1", work.Agent);
    }

    /// <summary>
    /// The records name the next agent one past the highest a&lt;N&gt; the run's agent directories hold and every name its
    /// steps hold - a directory of another shape counting for none. The directories are listed for the session's first name
    /// alone, so a run of many agents never lists them all for each: after it, a directory a person's own agent took since is
    /// found by its name, and gone past.
    /// </summary>
    [Fact]
    public void TheRecords_NameTheNextAgent_OverTheRunsAgentDirectories()
    {
        using var temp = new TempDirectory();
        var (harness, layout, _, records) = Records("r1", temp.Path, Parse("""
            name: flow
            steps:
              - name: one
                type: orient
            """), new ManualClock());

        using (records)
        {
            harness.FileSystem.CreateDirectory(layout.AgentDirectory("a8"));
            harness.FileSystem.CreateDirectory(layout.AgentDirectory("notes"));
            harness.FileSystem.CreateDirectory(layout.AgentDirectory("a099"));
            IFlowRecords named = records;
            var names = new OrchestrationRules.AgentNames("r1");
            names.Take("a3");

            Assert.Equal("a9", named.NameAgent(names));
            names.Take("a12");
            Assert.Equal("a13", named.NameAgent(names));

            harness.FileSystem.CreateDirectory(layout.AgentDirectory("a14"));
            harness.FileSystem.CreateDirectory(layout.AgentDirectory("a15"));
            harness.FileSystem.CreateDirectory(layout.AgentDirectory("a40"));
            Assert.Equal("a16", named.NameAgent(names));
        }
    }

    /// <summary>
    /// The records never name an agent through a link, nor take a link's name for a free one: a link at an agent's name among
    /// the run's agents holds its name, as a directory does; one put at the next name since the listing, and one at the agents'
    /// directory itself, refuses the naming (13), naming the link and where it leads - nothing made through it, what it leads to
    /// as it was. Red where the names are taken past the one owner of an agent's place (FlowRunRecords.NameAgent through
    /// OrchestratorLayout.AgentPlacesIn and OrchestratorLayout.AgentPlaceAt).
    /// </summary>
    /// <param name="whole">Whether the link stands at the agents' directory, rather than at an agent's in it.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheRecords_NameNoAgentThroughALink_AndALinksNameIsHeld(bool whole)
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var (harness, layout, _, records) = Records("r1", temp.Path, Parse("""
            name: flow
            steps:
              - name: one
                type: orient
            """), new ManualClock());
        var kept = elsewhere.Combine("kept");
        Directory.CreateDirectory(Path.Combine(kept, "a5"));

        using (records)
        {
            IFlowRecords named = records;
            var names = new OrchestrationRules.AgentNames("r1");
            string link;

            if (whole)
            {
                link = layout.AgentsDirectory;
                Directory.CreateDirectory(Path.GetDirectoryName(link)!);
                TestLinks.DirectoryLink(link, kept);
            }
            else
            {
                Directory.CreateDirectory(layout.AgentsDirectory);
                TestLinks.DirectoryLink(layout.AgentDirectory("a1"), kept);

                Assert.Equal("a2", named.NameAgent(names));

                link = layout.AgentDirectory("a3");
                TestLinks.DirectoryLink(link, kept);
            }

            var refused = Assert.Throws<HarnessException>(() => named.NameAgent(names));

            Assert.Equal((HarnessExit.Refused, $"No agent of '{layout.Name}' is reached through a link: '{link}' is a link to '{harness.FileSystem.ResolveLinks(link)}'. Nothing was read, written or run through it; remove the link, or put the agent's directory back in its place."), (refused.ExitCode, refused.Message));
            Assert.Equal([Path.Combine(kept, "a5")], Directory.EnumerateFileSystemEntries(kept));
            TestLinks.RemoveDirectoryLink(link);

            if (!whole)
            {
                TestLinks.RemoveDirectoryLink(layout.AgentDirectory("a1"));
            }
        }
    }

    /// <summary>
    /// A link to nothing at an agent's name among a run's agents is one of them, on every system, where a listing of
    /// directories alone gives it on Windows only: the run's listing names it as a link, and the records never name an agent
    /// by its name, nor make one through it. Red where the listing lists directories alone (OrchestratorLayout.AgentPlacesIn).
    /// </summary>
    [Fact]
    public void ALinkToNothingAmongTheRunsAgents_IsListed_AndItsNameIsHeld()
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var (harness, layout, _, records) = Records("r1", temp.Path, Parse("""
            name: flow
            steps:
              - name: one
                type: orient
            """), new ManualClock());
        var gone = elsewhere.Combine("gone");
        Directory.CreateDirectory(gone);
        Directory.CreateDirectory(layout.AgentsDirectory);
        var link = layout.AgentDirectory("a1");
        TestLinks.DirectoryLink(link, gone);
        Directory.Delete(gone);

        using (records)
        {
            var places = layout.AgentPlacesIn(harness.FileSystem);

            Assert.Equal((layout.AgentsDirectory, 0, link), (places.Directory, places.Agents.Count, Assert.Single(places.Links)));
            Assert.Equal("a2", ((IFlowRecords)records).NameAgent(new OrchestrationRules.AgentNames("r1")));
            Assert.False(Path.Exists(gone), $"{gone} was made through the link");
            Assert.Contains(
                Prose.Words(
                    "by the one listing of a run's agents, of every entry there, a link that leads to nothing among them on every system "
                    + $"(`{nameof(OrchestratorLayout)}.{nameof(OrchestratorLayout.AgentPlacesIn)}`,"),
                Prose.Document("docs", "architecture.md"),
                StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A link put at an agent's place while its step runs stops the run's records there: the step's records are refused (13),
    /// naming the link, and every byte of what it leads to - another run's agent - stays as it was. Red where a step's own
    /// directory is spelt without the ask of its agent's place (OrchestratorLayout.InstanceDirectory).
    /// </summary>
    [Fact]
    public async Task AStepsRecords_AreNeverWrittenThroughALinkPutAtItsAgentsPlace()
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var clock = new ManualClock();
        var definition = Parse("""
            name: flow
            steps:
              - name: make
                type: create-agent
                agent: worker.md
              - name: work
                type: build
                in: make
                dependsOn: [make]
            """);
        var runner = new Runner().On("make", run => FlowStepResult.Ended(passed: true, 0, output: JsonNode.Parse("""{"agent": "a1"}"""))).Hold("work");
        var (harness, layout, _, records) = Records("r1", temp.Path, definition, clock);
        var link = layout.AgentDirectory("a1");
        var theirs = elsewhere.Combine("a1");
        HarnessException refused;

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);
            var session = coordinator.RunAsync(TestContext.Current.CancellationToken);
            await runner.StartedAsync("work");

            Directory.Move(link, theirs);
            TestLinks.DirectoryLink(link, theirs);
            var before = Files(theirs);

            runner.Complete("work");
            refused = await Assert.ThrowsAsync<HarnessException>(async () => await coordinator.Ends(session));
            Assert.Equal(before, Files(theirs));
        }

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains($"No agent of 'r1' is reached through a link: '{link}' is a link to '{harness.FileSystem.ResolveLinks(link)}'.", refused.Message, StringComparison.Ordinal);
        TestLinks.RemoveDirectoryLink(link);

        static string[] Files(string directory)
            => [.. Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(file => $"{file}: {File.ReadAllText(file)}")];
    }

    /// <summary>
    /// A step that works in an agent names no agent while its create-agent step runs - the agent is named, not yet made -
    /// and names it once it is made, while it runs still and once it has ended. Here the step does not wait for the making,
    /// as the definition's check would refuse, so the two run at once; a third step that waits for the making starts once the
    /// change that says it made is written, and the running step's record is read then.
    /// </summary>
    [Fact]
    public async Task AStepWorkingInAnAgent_NamesItOnlyOnceItIsMade()
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var definition = Parse("""
            name: flow
            steps:
              - name: make
                type: create-agent
                agent: worker.md
              - name: work
                type: build
                in: make
              - name: after
                type: orient
                dependsOn: [make]
            """);
        var runner = new Runner().Hold("make").Hold("work");
        var (harness, layout, _, records) = Records("r1", temp.Path, definition, clock);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);
            var session = coordinator.RunAsync(TestContext.Current.CancellationToken);
            await runner.StartedAsync("make");
            await runner.StartedAsync("work");

            var running = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps;
            Assert.Equal("a1", running.Single(step => step.Instance == "make").Made);
            Assert.Null(running.Single(step => step.Instance == "work").Agent);

            runner.Complete("make");
            await runner.StartedAsync("after");

            var named = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "work");
            Assert.Equal((nameof(FlowInstanceState.Running), "a1"), (named.State, named.Agent));

            runner.Complete("work");
            await coordinator.Ends(session);
        }

        Assert.Equal("a1", harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "work").Agent);
    }

    /// <summary>The handoff a safe pause writes is a file in the stopped step's own directory, and it is removed once the next attempt is given it.</summary>
    [Fact]
    public async Task TheHandoffIsAFileInTheStoppedStepsDirectory_RemovedOnceGiven()
    {
        using var temp = new TempDirectory();
        var cancel = TestContext.Current.CancellationToken;
        var bound = TimeSpan.FromSeconds(30);

        // A clock whose timers fire only when the test moves it: the handoff turn's bound passes when the test says, at
        // once, never after the real seconds it names.
        var clock = new TimerClock();
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var runner = new Runner().Hold("think");
        var (harness, layout, _, records) = Records("r1", temp.Path, definition, clock);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);
            runner.HandsOff("think", "what the agent said it was doing");
            var session = coordinator.RunAsync(cancel);
            await runner.StartedAsync("think");
            var armed = clock.Waiting;
            coordinator.RequestPause("interrupt");

            // The held runner answers no turn: once the turn's bound is armed, the clock is moved past it - the 180 s a
            // step that declares no handoffSeconds is given - and the attempt is ended, its handoff asked.
            await clock.WaitingAsync(armed + 1).WaitAsync(bound, cancel);
            clock.Advance(TimeSpan.FromSeconds(180));
            var end = await session.WaitAsync(bound, cancel);

            Assert.Equal(FlowRunStatus.Paused, end.Status);

            var handoff = layout.HandoffFile("a1", "think");

            Assert.True(harness.FileSystem.KindOf(handoff) == PathKind.File);
            Assert.Equal("what the agent said it was doing\n", harness.FileSystem.ReadAllText(handoff));

            // The attempt the resume gives the handoff to may complete what the step was doing.
            runner.Complete("think");

            var again = await coordinator.RunAsync(cancel).WaitAsync(bound, cancel);

            Assert.Equal(FlowRunStatus.Done, again.Status);
            Assert.Equal("what the agent said it was doing", runner.Given[2]);
            Assert.Null(runner.Given[1]);
            Assert.True(harness.FileSystem.KindOf(handoff) == PathKind.None);
        }
    }

    /// <summary>
    /// A run a release up to 0.7.2 began kept each step under its dotted instance id: its resume reads the stopped step's
    /// handoff there, and the attempt it gives it to goes on there - its record written, its handoff spent - with no
    /// directory under the step's key begun beside it. Red where the run's layout looks under the key alone: the resume is
    /// refused, the handoff not there.
    /// </summary>
    [Fact]
    public async Task ARunAnEarlierReleaseBegan_IsReadAndGoesOnWhereItKeptItsSteps()
    {
        using var temp = new TempDirectory();
        var cancel = TestContext.Current.CancellationToken;
        var bound = TimeSpan.FromSeconds(30);
        var clock = new TimerClock();
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var runner = new Runner().Hold("think");
        var (harness, layout, _, records) = Records("r1", temp.Path, definition, clock);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);
            runner.HandsOff("think", "what the agent said it was doing");
            var session = coordinator.RunAsync(cancel);
            await runner.StartedAsync("think");
            var armed = clock.Waiting;
            coordinator.RequestPause("interrupt");
            await clock.WaitingAsync(armed + 1).WaitAsync(bound, cancel);
            clock.Advance(TimeSpan.FromSeconds(180));

            Assert.Equal(FlowRunStatus.Paused, (await session.WaitAsync(bound, cancel)).Status);
        }

        // As that release kept it: the step under its dotted id, its handoff beside its record - and, under the run, the first
        // record it was made with, before its agent was named.
        Assert.Equal(2, EarlierRelease.NamesOf072(layout));

        var dotted = Path.Combine(layout.AgentStepsDirectory("a1"), "think");
        var left = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);

        Assert.Equal("what the agent said it was doing", left.Handoffs["think"]);

        var (_, _, _, resumedRecords) = Records("r1", temp.Path, definition, clock);

        using (resumedRecords)
        {
            runner.Complete("think");
            var again = await TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: resumedRecords, resume: left).EndsAsync(cancel);

            Assert.Equal(FlowRunStatus.Done, again.Status);
            Assert.Equal("what the agent said it was doing", runner.Given[2]);
            Assert.Equal([dotted], Directory.GetDirectories(layout.AgentStepsDirectory("a1")));
            Assert.Equal(nameof(FlowInstanceState.Done), harness.OrchestrationStore.ReadSpeltStepRecord(layout, Path.Combine(dotted, OrchestratorLayout.StepRecordFileName))!.State);
            Assert.False(File.Exists(Path.Combine(dotted, OrchestratorLayout.HandoffFileName)), "the handoff the attempt was given is still there");
        }
    }

    /// <summary>
    /// The state files are written before the events that tell of them: each event's step record, the line the run's steps
    /// changed by and the run's facts, which name that line, are on the disk by the time the event is; the run's status after
    /// them, as the pass ends.
    /// </summary>
    [Fact]
    public async Task TheStateFilesAreWrittenBeforeTheEventsThatTellOfThem()
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
            """);
        var runner = new Runner();
        var (harness, layout, watched, records) = Records("r1", temp.Path, definition, clock);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);
            await coordinator.EndsAsync(TestContext.Current.CancellationToken);
        }

        // The step's own record, the line of its steps and the run's facts each precede the event log's lines, and the status
        // follows them as the pass ends; the log is held open by its one writer, so the order is watched at the write of each
        // state file beside the event's seq.
        var steps = watched.Writes.FindIndex(path => Path.GetFileName(path) == "steps.jsonl");
        var flow = watched.Writes.FindIndex(path => Path.GetFileName(path) == "flow.json");
        var status = watched.Writes.FindIndex(path => Path.GetFileName(path) == "workflow.json");

        Assert.True(steps >= 0, "steps.jsonl was written");
        Assert.True(flow > steps, "flow.json is written after the line it names");
        Assert.True(status > flow, "workflow.json is written after flow.json");
        Assert.True(watched.Writes.Any(path => Path.GetFileName(path) == "step.json"), "the step's own record was written");
        Assert.True(harness.FileSystem.KindOf(layout.EventsFile) == PathKind.File);

        var (events, _) = SpeltRun.ReadEvents(layout);

        Assert.Equal("sessionBegan", events[0].Kind);
        Assert.Equal("Done", events[^1].To);
        Assert.Equal("one", events.First(read => read.Kind == "step" && read.To == "Done").Instance);
    }

    /// <summary>
    /// A handoff's file is written before the record that names it, so a record never says a step holds a handoff its
    /// directory does not - and a crash between the two leaves the file for the next resume to read back.
    /// </summary>
    [Fact]
    public void AHandoffsFileIsWrittenBeforeTheRecordThatNamesIt()
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var (_, layout, watched, records) = Records("r1", temp.Path, definition, clock);

        using (records)
        {
            IFlowRecords writer = records;
            writer.Write(FlowChangeKind.Handoff, Snapshot([StepOf("think", FlowInstanceState.Stopped, new FlowHandoff("what it was doing", "agent", null))]), "think");
        }

        var handoff = watched.Writes.IndexOf(layout.StepHandoffFile("think"));
        var record = watched.Writes.IndexOf(layout.StepRecordFile("think"));
        var flow = watched.Writes.LastIndexOf(layout.FlowFile);

        Assert.NotEqual(-1, handoff);
        Assert.Equal(handoff + 1, record);
        Assert.True(flow > record, "the run's state is written after the step's own files");
    }

    /// <summary>
    /// Each file of the run whose write met a full disk once is written as that write had it when the session asks for what
    /// is owed, before its last record: a step's handoff, whose record is written only after it, the plan updates and the
    /// affected tests. Red where such a write is forgotten (FlowRunRecords.Keep), or where a step written again leaves out
    /// the handoff it was to write (FlowRunRecords.WriteStepFiles).
    /// </summary>
    /// <param name="file">The file whose write fails once.</param>
    /// <param name="words">What that write puts in it.</param>
    [Theory]
    [InlineData(OrchestratorLayout.HandoffFileName, "what it was doing")]
    [InlineData(OrchestratorLayout.UpdatesFileName, "build it too")]
    [InlineData(OrchestratorLayout.AffectedTestsFileName, "Named.1")]
    public void AFileWhoseWriteMetAFullDisk_IsWrittenAsItWasToBe_OnceWhatIsOwedIsWritten(string file, string words)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var definition = Parse(OneStep);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var full = new IOException("There is not enough space on the disk.");
        var at = DateTimeOffset.UnixEpoch;

        using (var records = WriteFailsOnce.Records(harness, layout, definition, file, words, full))
        {
            IFlowRecords writer = records;
            Action[] writes =
            [
                () => writer.Write(FlowChangeKind.Handoff, Snapshot([StepOf("one", FlowInstanceState.Stopped, new FlowHandoff("what it was doing", "agent", null))]), "one"),
                () => writer.Updates(FlowUpdatesFile.Begun("r1").Put([new FlowUpdateEntry("u1", FlowUpdateCauses.Amendment, FlowUpdateStates.Queued, at, Amendment: "build it too")], OrchestrationKit.Spelt)),
                () => writer.AffectedTests(OrchestrationKit.Spelt, [new FlowAffectedTests("kept", ["Named.1"], "one", at)], beganSchema1: false, []),
            ];

            Assert.Same(full, DssHarness.Core.Results.EachPart.Met(null, writes));
            writer.WriteOwed();
        }

        Assert.Equal("what it was doing\n", File.ReadAllText(layout.StepHandoffFile("one")));
        Assert.True(File.Exists(layout.StepRecordFile("one")));
        Assert.Equal("build it too", harness.OrchestrationStore.ReadFlowUpdates(layout)!.Of("u1")!.Amendment);
        Assert.Equal(["Named.1"], File.ReadAllLines(layout.AffectedTestsFile).Where(line => line.Contains("Named.1", StringComparison.Ordinal)).Select(_ => "Named.1"));
    }

    /// <summary>
    /// The facts of a run written by a command that reads no step of it - a claim's mark, a stop asked of its start, a request
    /// taken back - keep its inputs, its steps and what starts next: over a state that names the log of them, as this build
    /// writes it, and over one that holds all three beside the facts, as every release up to 0.7.2 wrote it, which stays in
    /// that release's form. What changes the facts never writes a step out of the run.
    /// </summary>
    /// <param name="earlier">Whether an earlier release wrote the state last.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheFactsWrittenAlone_KeepEveryStep_OverAStateThatNamesItsLog_AndOverOneThatHoldsThem(bool earlier)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var store = harness.OrchestrationStore;
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");

        harness.FileSystem.CreateDirectory(layout.Directory);
        store.WriteFlow(layout, new FlowFile(
            1, "r1", "flow", "digest", new Dictionary<string, string> { ["request"] = "do it" }, "Running", new FlowBudgetRecord(0, 0, 0), 0,
            [new FlowStepRecord("one", "one", false, "Done", 1, 1, [], [], "orient"), new FlowStepRecord("two", "two", false, "NotStarted", 1, 1, [], [], "orient")],
            ["two"],
            DateTimeOffset.UnixEpoch));

        if (earlier)
        {
            EarlierRelease.Flow(layout);
        }

        Assert.Null(store.ReadFlowState(layout)!.Starting);
        Assert.Null(store.Rewrite(layout, flow => flow with { Starting = true })!.Starting);
        Assert.True(store.ReadFlowState(layout)!.Starting);
        Holds(starting: true);

        Assert.True(store.Unmark(layout)!.Starting);
        Holds(starting: null);

        store.WriteFlowState(layout, store.ReadFlowState(layout)! with { StoppingSince = DateTimeOffset.UnixEpoch });
        Holds(starting: null);
        Assert.Equal(DateTimeOffset.UnixEpoch, store.ReadFlowState(layout)!.StoppingSince);

        void Holds(bool? starting)
        {
            var flow = store.ReadFlow(layout)!;

            Assert.Equal(starting, flow.Starting);
            Assert.Equal("do it", Assert.Single(flow.Inputs, input => input.Key == "request").Value);
            Assert.Equal([("one", "Done"), ("two", "NotStarted")], flow.Steps.Select(step => (step.Instance, step.State)));
            Assert.Equal(["two"], flow.Next);
            Assert.Equal((earlier ? 1 : 2, !earlier), (flow.Schema, File.Exists(layout.StepsFile)));
        }
    }

    /// <summary>
    /// The machine steps a run's state holds running are its steps running that are no group's own record and no agent's - one
    /// that had answered as a pause was taken stands running until its answer is read: the one rule every command reads.
    /// </summary>
    [Fact]
    public void TheMachineStepsAStateHoldsRunning_AreItsRunningStepsThatAreNoGroupAndNoAgents()
    {
        var flow = new FlowFile(
            1, "r1", "flow", "digest", new Dictionary<string, string>(), "Paused", new FlowBudgetRecord(0, 0, 0), 0,
            [
                new FlowStepRecord("round", "round", true, "Running", 1, 1, [], []),
                new FlowStepRecord("round.build", "round.build", false, "Running", 1, 1, [], [], "build"),
                new FlowStepRecord("think", "think", false, "Stopped", 1, 1, [], [], "reason"),
                new FlowStepRecord("answered", "answered", false, "Running", 1, 1, [], [], "reason"),
                new FlowStepRecord("test", "test", false, "Running", 1, 1, [], [], "test"),
            ],
            [],
            DateTimeOffset.UnixEpoch);

        Assert.Equal(["round.build", "test"], flow.MachineStepsRunning());
    }

    /// <summary>
    /// A handoff the engine writes says so and why in its first line, and what its text reads back as is the record it
    /// was written with - why whole, whatever breaks or closing stop it was given with, and what it holds after.
    /// </summary>
    [Theory]
    [InlineData("the run was stopped", "Attempt 1 was cut off.", "Written by the engine: the run was stopped.\nAttempt 1 was cut off.", "the run was stopped")]
    [InlineData("the agent's handoff turn failed: the client ended.\r\nexit 3.", null, "Written by the engine: the agent's handoff turn failed: the client ended. exit 3.", "the agent's handoff turn failed: the client ended. exit 3")]
    public void AHandoffTheEngineWrites_ReadsBackAsTheRecordItWasWrittenWith(string why, string? body, string text, string said)
    {
        var handoff = FlowHandoff.ByEngine(why, body);

        Assert.Equal(new FlowHandoff(text, "engine", said), handoff);
        Assert.Equal(new FlowHandoffRecord("engine", said), FlowHandoffRecord.Of(handoff.Text));
        Assert.Equal(new FlowHandoffRecord("agent"), FlowHandoffRecord.Of("Written by the agent: what it did"));
    }

    /// <summary>The issues a change lists are written after the run's state and before the event that tells of it, and its status as the pass ends: the order of every change of a run.</summary>
    [Fact]
    public void TheIssuesAChangeListsAreWrittenAfterTheState_BeforeTheEvent_AndTheStatusAsThePassEnds()
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var definition = Parse("""
            name: flow
            steps:
              - name: triage
                type: orient
            """);
        var (harness, layout, watched, records) = Records("r1", temp.Path, definition, clock);
        var issue = new PreExistingIssue("pe-1", "a broken test", "it fails on the base commit", ["tests/a.c"], new PreExistingProof("ran", "abc123", Command: "make test", Output: "1 failed"), "in no step's way", "triage", clock.GetUtcNow());

        using (records)
        {
            IFlowRecords writer = records;
            var before = watched.Writes.Count;
            writer.Write(FlowChangeKind.Step, Snapshot([StepOf("triage", FlowInstanceState.Done)]) with { Issues = [issue] }, "triage", "Running", "Done");

            var written = watched.Writes.Skip(before).Select(Path.GetFileName).ToList();

            Assert.Equal(["step.json", "steps.jsonl", "flow.json", "pre-existing-issues.jsonl"], written);

            writer.Flush();

            Assert.Equal(["workflow-plan.jsonl", "workflow.json"], watched.Writes.Skip(before + written.Count).Select(Path.GetFileName));
        }

        var (events, _) = SpeltRun.ReadEvents(layout);

        Assert.Equal("triage", Assert.Single(events).Instance);
        Assert.Equal(["pe-1"], harness.OrchestrationStore.ReadSpeltPreExistingIssues(layout)!.Issues.Select(listed => listed.Id));
    }

    /// <summary>
    /// A change no pass's end wrote the status of - a session a failure ended before its pass did - has it and the plan written
    /// as the run's records close, so they say the run's newest change however its session ended.
    /// </summary>
    [Fact]
    public void AChangeNoPassEndWroteTheStatusOf_HasItWrittenAsTheRecordsClose()
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var definition = Parse("""
            name: flow
            steps:
              - name: triage
                type: orient
            """);
        var (harness, layout, _, records) = Records("r1", temp.Path, definition, clock);

        using (records)
        {
            IFlowRecords writer = records;
            writer.Write(FlowChangeKind.Step, Snapshot([StepOf("triage", FlowInstanceState.Failed)]), "triage", "Running", "Failed");
        }

        var status = harness.OrchestrationStore.ReadWorkflowStatus(layout);
        var plan = harness.OrchestrationStore.ReadWorkflowPlan(layout);

        Assert.NotNull(status);
        Assert.NotNull(plan);
        Assert.Equal(("Running", "Failed", new WorkflowInstances(Failed: 1)), (status.Status, plan.Steps[0].Status, plan.Steps[0].Instances));
    }

    /// <summary>
    /// A defect the close meets writing the status a change owes - the store refusing a status that would not read back -
    /// never keeps a log open nor takes the place of the failure the session leaves by: both logs are closed and the
    /// events flushed all the same, and the defect is handed to whoever is told of the close, whose way out raises it beside
    /// what leaves, neither hiding the other (<see cref="FlowRunLeaving.Closing"/>); told to no one, the close raises it
    /// itself, once every log is closed.
    /// </summary>
    [Fact]
    public void ADefectTheCloseMeetsWritingTheStatus_ClosesEveryLogStill_AndIsRaisedBesideWhatLeaves()
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var definition = Parse(OneStep);
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var defect = new InvalidOperationException("the status would not read back");
        var files = new StatusRefused(harness.FileSystem, layout.WorkflowStatusFile, defect);
        var store = new OrchestrationStore(files, harness.Output);
        var leaving = new FlowRunLeaving(new FlowRunOwner(store, harness.Identity), layout);
        var told = new List<Exception?>();
        var said = new List<string>();

        using (var records = new FlowRunRecords(files, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock, said.Add, closing: (held, met) =>
        {
            told.Add(met);
            leaving.Closing(held, met);
        }))
        {
            IFlowRecords writer = records;
            writer.Write(FlowChangeKind.Step, Snapshot([StepOf("one", FlowInstanceState.Failed)]), "one", "Running", "Failed");
        }

        // Told once, after the logs closed; the events of the change are on the disk; no warning, for no file failed.
        Assert.Equal([defect], told);
        Assert.Equal((0, true), (files.Open, files.EverOpened > 0));
        Assert.Equal("step", Assert.Single(FlowEventLog.Read(harness.FileSystem, layout.EventsFile).Events).Kind);
        Assert.Empty(said);

        // The session's own failure leaves with the close's defect beside it, its own first.
        var inFlight = new InvalidOperationException("the session's own defect");
        var raised = Assert.IsType<AggregateException>(leaving.Beside(inFlight));

        Assert.Equal([inFlight, defect], raised.InnerExceptions);

        // Told to no one, the close raises it itself, once every log is closed.
        using var other = new TempDirectory();
        var alone = OrchestratorLayout.Of(new HarnessLayout(other.Path, other.Path), "r1");
        var unheard = new StatusRefused(harness.FileSystem, alone.WorkflowStatusFile, defect);
        var thrown = Assert.Throws<InvalidOperationException>(new Action(() =>
        {
            using var records = new FlowRunRecords(unheard, new OrchestrationStore(unheard, harness.Output), alone, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock, said.Add);
            ((IFlowRecords)records).Write(FlowChangeKind.Step, Snapshot([StepOf("one", FlowInstanceState.Failed)]), "one", "Running", "Failed");
        }));

        Assert.Same(defect, thrown);
        Assert.Equal((0, true), (unheard.Open, unheard.EverOpened > 0));
        Assert.Empty(said);
    }

    /// <summary>
    /// The close of the run's step log meets a defect - the log's file raising one as it is let go - and the records hand it
    /// beside what leaves, never in its place: both logs are closed all the same, and where the status the close writes met a
    /// defect first, the two are handed together, in the order they were met.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADefectTheStepLogsCloseMeets_IsHandedBesideWhatLeaves_AfterWhatTheCloseMetFirst(bool statusToo)
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var status = new InvalidOperationException("the status would not read back");
        var closing = new InvalidOperationException("the step log's file would not let go");
        var files = new StatusRefused(harness.FileSystem, layout.WorkflowStatusFile, statusToo ? status : null) { CloseRefusedOn = layout.StepsFile, CloseRefusal = closing };
        var store = new OrchestrationStore(files, harness.Output);
        var leaving = new FlowRunLeaving(new FlowRunOwner(store, harness.Identity), layout);
        var told = new List<Exception?>();
        var said = new List<string>();

        using (var records = new FlowRunRecords(files, store, layout, FlowRunContext.Of("r1", Parse(OneStep), startedAt: clock.GetUtcNow()), clock, said.Add, closing: (held, met) =>
        {
            told.Add(met);
            leaving.Closing(held, met);
        }))
        {
            ((IFlowRecords)records).Write(FlowChangeKind.Step, Snapshot([StepOf("one", FlowInstanceState.Failed)]), "one", "Running", "Failed");
        }

        var met = Assert.Single(told);
        Exception[] metInOrder = statusToo ? [status, closing] : [closing];

        Assert.Equal(metInOrder, met is AggregateException together ? [.. together.InnerExceptions] : new[] { met! });
        Assert.Equal((0, true), (files.Open, files.EverOpened > 0));
        Assert.Empty(said);

        var inFlight = new InvalidOperationException("the session's own defect");
        var raised = Assert.IsType<AggregateException>(leaving.Beside(inFlight));

        Assert.Equal([inFlight, .. metInOrder], raised.Flatten().InnerExceptions);
    }

    /// <summary>
    /// A failure the run's event log meets as the records close - its close, or the flush of the events written since the
    /// last pass - goes as the step log's does: a file failure said as a warning, a defect handed beside what leaves, never in
    /// its place, and both logs closed all the same.
    /// </summary>
    /// <param name="flush">Whether the flush meets it; else the close.</param>
    /// <param name="fileFailure">Whether it is the file system's own failure; else a defect.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AFailureTheEventLogMeetsAsTheRecordsClose_IsSaidOrHandedBeside_NeverInPlaceOfWhatLeaves(bool flush, bool fileFailure)
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        Exception met = fileFailure ? new IOException("the disk would not take it") : new InvalidOperationException("the event log's file would not let go");
        var files = new StatusRefused(harness.FileSystem, layout.WorkflowStatusFile, refusal: null) { CloseRefusedOn = layout.EventsFile, CloseRefusal = flush ? null : met, FlushRefusal = flush ? met : null };
        var store = new OrchestrationStore(files, harness.Output);
        var told = new List<Exception?>();
        var said = new List<string>();

        using (var records = new FlowRunRecords(files, store, layout, FlowRunContext.Of("r1", Parse(OneStep), startedAt: clock.GetUtcNow()), clock, said.Add, closing: (_, closed) => told.Add(closed)))
        {
            ((IFlowRecords)records).Write(FlowChangeKind.Step, Snapshot([StepOf("one", FlowInstanceState.Failed)]), "one", "Running", "Failed");
        }

        var handed = Assert.Single(told);
        string[] warned = (flush, fileFailure) switch
        {
            (_, false) => [],
            (true, true) => ["the run's events written since its last pass could not be put on the disk as its records closed: the disk would not take it; they are written, and only a power loss before they reach the disk would lose them"],
            (false, true) => [$"the run's event log, {layout.EventsFile}, could not be closed as the run's records closed: the disk would not take it; every line of it is written, and only a power loss before they reach the disk would lose them"],
        };

        Assert.Equal((fileFailure ? null : met, 0, true), (handed, files.Open, files.EverOpened > 0));
        Assert.Equal(warned, said);
    }

    /// <summary>
    /// Memory that runs out as the run's records close - as the status owed is written, as the event log is flushed, as either
    /// log is closed - is handed beside what leaves, never thrown over it: every log is closed all the same, nothing of it is
    /// said as a warning, and the end that was leaving keeps its code. Red where a catch of the close takes only a place or a
    /// defect (FlowRunRecords.Dispose).
    /// </summary>
    /// <param name="at">Where the close meets it.</param>
    [Theory]
    [InlineData("the status")]
    [InlineData("the flush")]
    [InlineData("the event log")]
    [InlineData("the step log")]
    public void MemoryThatRunsOutAsTheRecordsClose_IsHandedBesideWhatLeaves_WhichKeepsItsCode(string at)
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var ranOut = new OutOfMemoryException();
        var files = new StatusRefused(harness.FileSystem, layout.WorkflowStatusFile, at == "the status" ? ranOut : null)
        {
            CloseRefusedOn = at switch { "the status" => null, "the step log" => layout.StepsFile, _ => layout.EventsFile },
            CloseRefusal = at == "the flush" ? null : ranOut,
            FlushRefusal = at == "the flush" ? ranOut : null,
        };
        var store = new OrchestrationStore(files, harness.Output);
        var leaving = new FlowRunLeaving(new FlowRunOwner(store, harness.Identity), layout);
        var said = new List<string>();
        var refusal = new HarnessException(HarnessExit.Refused, "the run is another session's.");

        var left = Assert.Throws<HarnessException>(new Action(() =>
        {
            using var records = new FlowRunRecords(files, store, layout, FlowRunContext.Of("r1", Parse(OneStep), startedAt: clock.GetUtcNow()), clock, said.Add, closing: leaving.Closing);
            ((IFlowRecords)records).Write(FlowChangeKind.Step, Snapshot([StepOf("one", FlowInstanceState.Failed)]), "one", "Running", "Failed");

            throw refusal;
        }));
        var raised = leaving.Beside(left);

        Assert.Same(refusal, left);
        Assert.Equal([refusal, ranOut], KnownCauses.EachKept(raised!));
        Assert.Equal(HarnessExit.Refused, KnownCauses.MeaningAmong(raised!).ExitCode);
        Assert.Equal((0, true), (files.Open, files.EverOpened > 0));
        Assert.Empty(said);
    }

    /// <summary>
    /// Memory that runs out as a run is let go is raised beside the end that leaves the command, which keeps its code. Red where
    /// the letting go takes only a defect or a failure no place made (FlowRunLeaving.Go).
    /// </summary>
    [Fact]
    public void MemoryThatRunsOutAsTheRunIsLetGo_IsRaisedBesideWhatLeaves_WhichKeepsItsCode()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var ranOut = new OutOfMemoryException();
        var files = new NothingRemoved(harness.FileSystem, ranOut);
        var owner = new FlowRunOwner(new OrchestrationStore(files, harness.Output), harness.Identity);
        _ = Directory.CreateDirectory(layout.Directory);
        _ = owner.Claim(layout);
        var leaving = new FlowRunLeaving(owner, layout);
        files.Armed = true;
        var refusal = new HarnessException(HarnessExit.Refused, "the answer is not the run's to take.");

        var raised = leaving.Beside(refusal);

        Assert.True(files.Met);
        Assert.Equal([refusal, ranOut], KnownCauses.EachKept(raised!));
        Assert.Equal(HarnessExit.Refused, KnownCauses.MeaningAmong(raised!).ExitCode);
    }

    /// <summary>A file system that, once armed, removes no file: each removal raises <paramref name="failure"/>.</summary>
    private sealed class NothingRemoved(IFileSystem inner, Exception failure) : PassThroughFileSystem(inner)
    {
        /// <summary>Whether removals raise from here on.</summary>
        public bool Armed { get; set; }

        /// <summary>Whether one did.</summary>
        public bool Met { get; private set; }

        public override void DeleteFile(string path)
        {
            if (Armed)
            {
                Met = true;
                throw failure;
            }

            base.DeleteFile(path);
        }
    }

    /// <summary>
    /// The run's plan written as the records close meets a log of it this process could not read at all - which the store
    /// refuses, never a file's failure of the write's own - while the session leaves by a failure of its own: that failure
    /// leaves as it came, the close says the plan and the status it could not write in a warning that names them, every log is
    /// closed all the same, and nothing is handed beside what leaves, for a failure no place made is no place or defect.
    /// </summary>
    [Fact]
    public void APlanTheRecordsCloseCannotRead_IsSaidAsAWarning_AndTheFailureTheSessionLeavesByLeavesAsItCame()
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var files = new PlanUnread(harness.FileSystem, layout.WorkflowPlanFile);
        var store = new OrchestrationStore(files, harness.Output);
        var told = new List<Exception?>();
        var said = new List<string>();
        var own = new HarnessException(HarnessExit.CommandFailed, "the session's own failure.");

        var left = Assert.Throws<HarnessException>(Session);

        Assert.Same(own, left);
        Assert.Equal([$"the run's plan and status, {layout.WorkflowPlanFile} and {layout.WorkflowStatusFile}, could not be written as its records closed: '{layout.WorkflowPlanFile}', the run's plan, could not be read: the disk would not read it. Nothing was changed; the run's state holds every change, and the next session writes them"], said);
        Assert.Equal([null], told);

        // The session: a pass that writes the plan's log, then a change it owes and a failure of its own as the records close.
        void Session()
        {
            using var records = new FlowRunRecords(files, store, layout, FlowRunContext.Of("r1", Parse(OneStep), startedAt: clock.GetUtcNow()), clock, said.Add, closing: (_, met) => told.Add(met));

            ((IFlowRecords)records).Write(FlowChangeKind.Step, Snapshot([StepOf("one", FlowInstanceState.Running)]), "one", "NotStarted", "Running");
            records.Flush();

            // The plan's log stands, written by the pass; from here on this process cannot read it, and the next change owes it.
            files.Unread = true;
            ((IFlowRecords)records).Write(FlowChangeKind.Step, Snapshot([StepOf("one", FlowInstanceState.Failed)]), "one", "Running", "Failed");
            throw own;
        }
    }

    /// <summary>
    /// The run's plan written as the records close meets a place the walk could not see past, reading its log, while the
    /// session leaves by a failure of its own: that failure leaves as it came, nothing is warned of, every log is closed all
    /// the same, and the place is handed to whoever is told of the close, whose way out raises it beside what leaves, the
    /// session's own first and the place carried on (<see cref="FlowRunLeaving.Closing"/>). Red where the close hands on a
    /// defect alone (FlowRunRecords.Dispose): the place escapes the close in the place of the failure in flight.
    /// </summary>
    [Fact]
    public void APlaceTheRecordsCloseMeetsReadingThePlan_IsHandedBesideTheFailureTheSessionLeavesBy_WhichLeavesAsItCame()
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var untold = new UntoldPathException(layout.WorkflowPlanFile, layout.Directory, "is a directory this process may not look in");
        var files = new PlanUnread(harness.FileSystem, layout.WorkflowPlanFile) { Failure = untold };
        var store = new OrchestrationStore(files, harness.Output);
        var leaving = new FlowRunLeaving(new FlowRunOwner(store, harness.Identity), layout);
        var told = new List<Exception?>();
        var said = new List<string>();
        var own = new HarnessException(HarnessExit.CommandFailed, "the session's own failure.");

        var left = Assert.Throws<HarnessException>(Session);

        // The session's failure leaves as it came; the close warned of nothing, and told the place once.
        Assert.Same(own, left);
        Assert.Empty(said);
        var met = Assert.Single(told);
        Assert.Same(untold, KnownCauses.Meaning(met!).Untold);

        // The way out raises the place beside the session's own failure, that one first, the place carried on.
        var raised = leaving.Beside(own);

        Assert.Same(untold, KnownCauses.Meaning(raised!).Untold);
        Assert.Equal([own, met!], Assert.IsType<AggregateException>(raised!.InnerException).InnerExceptions);

        // The session: a pass that writes the plan's log, then a change it owes and a failure of its own as the records close.
        void Session()
        {
            using var records = new FlowRunRecords(files, store, layout, FlowRunContext.Of("r1", Parse(OneStep), startedAt: clock.GetUtcNow()), clock, said.Add, closing: (held, closed) =>
            {
                told.Add(closed);
                leaving.Closing(held, closed);
            });

            ((IFlowRecords)records).Write(FlowChangeKind.Step, Snapshot([StepOf("one", FlowInstanceState.Running)]), "one", "NotStarted", "Running");
            records.Flush();

            // The plan's log stands, written by the pass; from here on reading it meets the place, and the next change owes it.
            files.Unread = true;
            ((IFlowRecords)records).Write(FlowChangeKind.Step, Snapshot([StepOf("one", FlowInstanceState.Failed)]), "one", "Running", "Failed");
            throw own;
        }
    }

    /// <summary>A disk that cannot read the run's plan once it is told to, as one whose rights to it were taken away.</summary>
    private sealed class PlanUnread(IFileSystem inner, string plan) : PassThroughFileSystem(inner)
    {
        /// <summary>Whether the plan can no longer be read.</summary>
        public bool Unread { get; set; }

        /// <summary>What reading the plan raises once it can no longer be read: the disk's own failure, unless another is given.</summary>
        public Exception Failure { get; init; } = new IOException("the disk would not read it");

        public override Stream OpenRead(string path)
            => Unread && string.Equals(Path.GetFullPath(path), Path.GetFullPath(plan), StringComparison.Ordinal)
                ? throw Failure
                : base.OpenRead(path);
    }

    /// <summary>A disk that raises a given failure writing the run's status, and counts the files of lines it opens and closes.</summary>
    private sealed class StatusRefused(IFileSystem inner, string status, Exception? refusal) : PassThroughFileSystem(inner)
    {
        private int _opened;
        private int _closed;

        /// <summary>The file of lines whose closing raises <see cref="CloseRefusal"/>, once it is closed; none where null.</summary>
        public string? CloseRefusedOn { get; init; }

        /// <summary>What closing <see cref="CloseRefusedOn"/> raises.</summary>
        public Exception? CloseRefusal { get; init; }

        /// <summary>What flushing <see cref="CloseRefusedOn"/> raises; none where null.</summary>
        public Exception? FlushRefusal { get; init; }

        /// <summary>How many files of lines were opened.</summary>
        public int EverOpened => Volatile.Read(ref _opened);

        /// <summary>How many files of lines are open still.</summary>
        public int Open => Volatile.Read(ref _opened) - Volatile.Read(ref _closed);

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (refusal is not null && string.Equals(Path.GetFullPath(path), Path.GetFullPath(status), StringComparison.Ordinal))
            {
                throw refusal;
            }

            base.WriteAtomic(path, write, cancellationToken);
        }

        public override IAppendFile OpenForAppend(string path)
        {
            var file = base.OpenForAppend(path);
            _ = Interlocked.Increment(ref _opened);
            var refusedHere = CloseRefusedOn is { } refused && string.Equals(Path.GetFullPath(path), Path.GetFullPath(refused), StringComparison.Ordinal);
            return new Counted(file, this, refusedHere ? CloseRefusal : null, refusedHere ? FlushRefusal : null);
        }

        private sealed class Counted(IAppendFile file, StatusRefused disk, Exception? closeRefusal, Exception? flushRefusal) : IAppendFile
        {
            public long Length => file.Length;

            public void ReadExactlyAt(long position, Span<byte> buffer) => file.ReadExactlyAt(position, buffer);

            public void TruncateTo(long length) => file.TruncateTo(length);

            public void AppendFlushed(ReadOnlySpan<byte> bytes) => file.AppendFlushed(bytes);

            public void Append(ReadOnlySpan<byte> bytes) => file.Append(bytes);

            public void Flush()
            {
                if (flushRefusal is not null)
                {
                    throw flushRefusal;
                }

                file.Flush();
            }

            public void Dispose()
            {
                file.Dispose();
                _ = Interlocked.Increment(ref disk._closed);

                if (closeRefusal is not null)
                {
                    throw closeRefusal;
                }
            }
        }
    }

    /// <summary>
    /// A request another command closed in the run's state while a session runs - a pause's take-back over the done run its
    /// state read - is kept by the session's next writes, its start's standing and its records' own, joined with what the
    /// session closed itself: the run's history of its
    /// requests only grows, so its asker is told it was closed, never that an engine took it. The records carry it from then
    /// on, so a later write over a state that does not read keeps it too, and says what it could not keep.
    /// </summary>
    [Fact]
    public void ASessionsWrite_OverAStateAnotherCommandClosedARequestIn_KeepsBoth_AndCarriesThemOn()
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
            """);
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        harness.RunStands(layout);
        var mine = FlowStopFile.Asked(new FlowStopPause(false, DateTimeOffset.UnixEpoch), stop: null);
        var other = FlowStopFile.Asked(new FlowStopPause(false, DateTimeOffset.UnixEpoch.AddSeconds(1)), stop: null);
        var warned = new List<string>();
        var done = Snapshot([]) with { Status = FlowRunStatus.Done };

        using (var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock, warned.Add, held: new FlowRequestsHeld(Closed: mine)))
        {
            IFlowRecords writer = records;
            writer.Write(FlowChangeKind.Step, done);

            // Another command's request over the done run, taken back by its asker's wait and closed by the take-back, in
            // the run's own section - between two writes of the session.
            Assert.Null(store.AskStopFile(layout, other));
            Assert.True(store.TakeBackStopFile(layout, other)!.TakenBack);

            // The session's start standing on a stop asked of it changes part of the state as it stands, keeping it.
            writer.Stand(new FlowStartsStanding(clock.GetUtcNow(), Pause: null), []);
            Assert.Equal([.. mine.Identities, .. other.Identities], store.ReadSpeltFlow(layout)!.Closed!.Identities);

            writer.Write(FlowChangeKind.Step, done);
            var kept = store.ReadSpeltFlow(layout)!;

            Assert.Equal([.. mine.Identities, .. other.Identities], kept.Closed!.Identities);
            Assert.Equal((FlowAskedFate.Closed, FlowAskedFate.Closed), (FlowStopAsked.Fate(other, null, kept), FlowStopAsked.Fate(mine, null, kept)));
            Assert.Empty(warned);

            // The state no longer reads: the session's write stands, written as its records hold the state - the request
            // the other command closed among it - and says what it could not keep.
            File.WriteAllText(layout.FlowFile, File.ReadAllText(layout.FlowFile).Replace("\"schema\": 2", "\"schema\": 3", StringComparison.Ordinal));
            writer.Write(FlowChangeKind.Step, done);

            Assert.Equal([.. mine.Identities, .. other.Identities], store.ReadSpeltFlow(layout)!.Closed!.Identities);
            Assert.Equal(
                [$"'{layout.FlowFile}' was written as the session holds the run's state, for it does not read as one: its schema is 3, and this build reads 1 and 2; a request another command closed or took back there since the session last wrote it is not kept"],
                warned);
        }
    }

    /// <summary>
    /// A session's write over a state that is there and could not be read - a moment's failure, the file reading as it is
    /// again - stands, written as the session's records hold the run's state, and says so in the failure's own words, never
    /// as a state that does not read as one: what another command recorded there since is not kept.
    /// </summary>
    [Fact]
    public void ASessionsWrite_OverAStateThatCouldNotBeRead_Stands_AndSaysWhy()
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
            """);
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");

        // The first write finds no state there and reads nothing; the second's read of it - the first - fails, once.
        var files = new AgentFoldMergeTests.MeanwhileFileSystem(harness.FileSystem, layout.FlowFile, 1, () => throw new IOException(Held.Why));
        var store = new OrchestrationStore(files, harness.Output);
        var warned = new List<string>();

        using (var records = new FlowRunRecords(files, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock, warned.Add))
        {
            IFlowRecords writer = records;
            writer.Write(FlowChangeKind.Step, Snapshot([]));
            writer.Write(FlowChangeKind.Step, Snapshot([]) with { Status = FlowRunStatus.Done });
        }

        Assert.Equal(nameof(FlowRunStatus.Done), store.ReadSpeltFlow(layout)!.Status);
        Assert.Equal(
            [$"'{layout.FlowFile}' was written as the session holds the run's state, for it could not be read: {Held.Why}; a request another command closed or took back there since the session last wrote it is not kept"],
            warned);
    }

    /// <summary>
    /// A write of the run's state while another program holds <c>flow.json</c> waits to read what stands there, each wait
    /// said, and is made over it: a session's, which so keeps what another command recorded meanwhile and warns of nothing;
    /// a part of it another command rewrites; and the state a resume made.
    /// </summary>
    [Fact]
    public void AWriteOfAStateAnotherProgramHolds_WaitsToReadWhatItIsMadeOver()
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
            """);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var files = new HeldReads(new HarnessFactory().FileSystem, layout.FlowFile);
        var output = Substitute.For<IHarnessOutput>();
        var store = new OrchestrationStore(files, output);
        var warned = new List<string>();

        using (var records = new FlowRunRecords(files, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock, warned.Add))
        {
            IFlowRecords writer = records;
            writer.Write(FlowChangeKind.Step, Snapshot([]));
            Held(() => writer.Write(FlowChangeKind.Step, Snapshot([]) with { Status = FlowRunStatus.Done }));
        }

        Assert.Empty(warned);
        Assert.Equal(nameof(FlowRunStatus.Done), store.ReadSpeltFlow(layout)!.Status);

        Held(() => Assert.NotNull(store.Rewrite(layout, flow => flow with { Starting = true })));
        Assert.True(store.ReadSpeltFlow(layout)!.Starting);

        var made = store.ReadSpeltFlow(layout)! with { Starting = null };
        Held(() => store.WriteFlowOver(layout, made));
        Assert.Null(store.ReadSpeltFlow(layout)!.Starting);

        void Held(Action write)
        {
            files.Refusals = 2;
            output.ClearReceivedCalls();
            write();

            Assert.Equal(0, files.Refusals);
            output.Received(2).Info(Core.Hosts.ToolPackage.Id, Arg.Is<string>(line => line.Contains($" for '{layout.FlowFile}' to be read for a change of it: another program holds it ({HeldReads.Why})", StringComparison.Ordinal)));
        }
    }

    /// <summary>
    /// What a disk has a record's write do again is no step of a count (<see cref="Core.Work"/>): the same changes of a run's records
    /// take the same steps on a disk that refuses nothing and on one that refuses every other opening, removal and put in place
    /// for a program that holds the file, and the first read of the state each is made over. So a row counts a run over its
    /// records as it stands, and a count that differs from one run to the next has another cause. Red where a refused try
    /// counts a step.
    /// </summary>
    [Fact]
    public void WhatADiskHasAWriteDoAgain_IsNoStepOfTheWork()
    {
        var (once, none) = Steps(repeats: false);
        var (again, repeated) = Steps(repeats: true);

        Assert.Equal(0, none);
        Assert.True(repeated >= 10, $"the disk had {repeated} acts done again, too few to tell");
        Assert.True(once > 0);
        Assert.Equal(once, again);

        static (long Steps, int Repeated) Steps(bool repeats)
        {
            using var temp = new TempDirectory();
            var clock = new ManualClock();
            var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
            new HarnessFactory().RunStands(layout);
            var disk = new RepeatingDisk();
            var files = new HeldReads(disk, layout.FlowFile);
            var store = new OrchestrationStore(files, Substitute.For<IHarnessOutput>());
            using var records = new FlowRunRecords(files, store, layout, FlowRunContext.Of("r1", Parse(OneStep), startedAt: clock.GetUtcNow()), clock);
            IFlowRecords writer = records;
            writer.Write(FlowChangeKind.SessionBegan, Snapshot([]));
            disk.Repeats = repeats;

            var steps = Core.Work.Counted(() =>
            {
                for (var at = 1; at <= 10; at++)
                {
                    files.Refusals = repeats ? 1 : 0;
                    writer.Write(FlowChangeKind.Step, Snapshot([StepOf("one", FlowInstanceState.Done) with { Attempt = at }]), "one", "Running", "Done");
                    Assert.Equal(0, files.Refusals);
                    _ = store.AskStopFile(layout, FlowStopFile.Asked(new FlowStopPause(false, DateTimeOffset.UnixEpoch.AddSeconds(at)), stop: null));
                    store.RemoveStopFile(layout);
                }
            });

            return (steps, disk.Repeated);
        }
    }

    /// <summary>
    /// Every change made inside the run's own section reads through one door that waits for a program holding what it reads
    /// - <c>flow.json</c> or <c>stop.json</c> - each wait said: a pause asked, a stop taken back, <c>stop-orchestrator
    /// --now</c>, the engine's poll and a claim alike, never refused over a scanner that looked at the file; and a resume's
    /// write of the state waits for a program holding the run's step log, which it reads the steps that stand from.
    /// </summary>
    /// <param name="name">The file another program holds as each change reads it.</param>
    [Theory]
    [InlineData(OrchestratorLayout.FlowFileName)]
    [InlineData(OrchestratorLayout.StopFileName)]
    public void EveryChangeInsideTheRunsSection_WaitsForAProgramThatHoldsWhatItReads(string name)
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        harness.RunStands(layout);
        var held = Path.Combine(layout.Directory, name);
        var files = new HeldReads(harness.FileSystem, held);
        var output = Substitute.For<IHarnessOutput>();
        var store = new OrchestrationStore(files, output);
        var engine = new RunOwner("here", 7, DateTimeOffset.UnixEpoch);

        using (var records = new FlowRunRecords(files, store, layout, FlowRunContext.Of("r1", Parse(OneStep), startedAt: clock.GetUtcNow()), clock))
        {
            IFlowRecords writer = records;
            writer.Write(FlowChangeKind.SessionBegan, Snapshot([]));
            writer.Write(FlowChangeKind.Step, Snapshot([StepOf("one", FlowInstanceState.Done)]), "one", "Running", "Done");

            // Each change finds stop.json there, so it reads both files.
            _ = store.AskStopFile(layout, Pause(1));
            Held(files, held, () => store.AskStopFile(layout, Pause(2)));
            Held(files, held, () => store.TakeBackStopFile(layout, Pause(2)));
            _ = store.AskStopFile(layout, Pause(3));
            Held(files, held, () => writer.Hand(engine));
            _ = store.AskStopFile(layout, Pause(4));
            Held(files, held, () => store.TakeBackNow(layout));
            _ = store.AskStopFile(layout, Pause(5));
            Held(files, held, () => new FlowRunOwner(store, harness.Identity).Claim(layout));
        }

        var steps = new HeldReads(harness.FileSystem, layout.StepsFile);
        var over = new OrchestrationStore(steps, output);
        var made = over.ReadSpeltFlow(layout)!;

        Held(steps, layout.StepsFile, () => over.WriteFlowOver(layout, made));

        static FlowStopFile Pause(int second) => FlowStopFile.Asked(new FlowStopPause(false, DateTimeOffset.UnixEpoch.AddSeconds(second)), stop: null);

        void Held(HeldReads disk, string path, Func<object?> change)
        {
            disk.Refusals = 2;
            output.ClearReceivedCalls();
            _ = change();

            Assert.Equal(0, disk.Refusals);
            output.Received(2).Info(Core.Hosts.ToolPackage.Id, Arg.Is<string>(line => line.Contains($" for '{path}' to be read for a change of it: another program holds it ({HeldReads.Why})", StringComparison.Ordinal)));
        }
    }

    /// <summary>
    /// Every write of the run's state a session makes - its records' every write, the mark of its start taken back as it is
    /// let go, the stop or the pause its start stands on, what a start that never went on puts back, and a resume's
    /// reconciled state - is made inside the run's own section, where every other command that writes it writes, over the
    /// state read in the same entry of it: none reads the state outside it, or in an entry before, and writes it back over
    /// what another command wrote between.
    /// </summary>
    [Fact]
    public void EveryWriteOfTheRunsStateASessionMakes_IsMadeInsideTheRunsOwnSection()
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
            """);
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var sections = new HeldSections(harness.Output);
        var files = new SectionWatchedFiles(harness.FileSystem, layout.FlowFile, () => sections.EntryOf(layout.RecordFile));
        var store = new OrchestrationStore(files, harness.Output, sections);

        using (var records = new FlowRunRecords(files, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            IFlowRecords writer = records;
            writer.Write(FlowChangeKind.Step, Snapshot([]) with { Starting = true });
            Assert.NotNull(store.Unmark(layout));
            writer.Stand(new FlowStartsStanding(clock.GetUtcNow(), Pause: null), []);
            writer.Unstand();
        }

        _ = new FlowResume(store, layout, files).Load(definition, store.ReadDefinition(layout)!);

        // The records' write, the mark taken back, the standing, what was put back, the resume's reconciled state: each
        // inside the section, after a read of the state in the same entry of it.
        Assert.Equal(
            [(true, true), (true, true), (true, true), (true, true), (true, true)],
            files.FlowTouches
                .Select((touch, at) => (touch, at))
                .Where(each => each.touch.Write)
                .Select(each => (each.touch.Entry is not null, files.FlowTouches.Take(each.at).Any(read => !read.Write && read.Entry == each.touch.Entry && read.Entry is not null))));
    }

    /// <summary>
    /// What <c>stop-orchestrator --now</c> took back is read from what it read - <c>stop.json</c> and the run's state - by the
    /// one owner of the rule, never kept beside it to disagree: what the file asked anew, taken back or, over a run that ended
    /// done, closed; the copy of one closed it held, which asks nothing; nothing where no state was read; and what the file
    /// holds is to the state as the take-back wrote it.
    /// </summary>
    [Fact]
    public void WhatStopNowTookBack_IsReadFromWhatItRead_NeverKeptBesideIt()
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
            """);
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var closed = FlowStopFile.Asked(new FlowStopPause(false, DateTimeOffset.UnixEpoch), stop: null);
        var anew = FlowStopFile.Asked(pause: null, new FlowStopStop(DateTimeOffset.UnixEpoch.AddSeconds(1)));

        using var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock, held: new FlowRequestsHeld(Closed: closed));
        IFlowRecords writer = records;
        writer.Write(FlowChangeKind.Step, Snapshot([]));
        var running = store.ReadSpeltFlow(layout)!;
        writer.Write(FlowChangeKind.SessionEnded, Snapshot([]) with { Status = FlowRunStatus.Done });
        var done = store.ReadSpeltFlow(layout)!;

        Assert.Equal(((FlowStopFile?)anew, (FlowStopFile?)null, (FlowAskedFate?)null), Of(new FlowEndedNow(anew, running, null)));
        Assert.Equal(((FlowStopFile?)anew, (FlowStopFile?)anew, (FlowAskedFate?)null), Of(new FlowEndedNow(anew, done, null)));
        Assert.Equal(((FlowStopFile?)null, (FlowStopFile?)null, (FlowAskedFate?)FlowAskedFate.Closed), Of(new FlowEndedNow(closed, running, null)));
        Assert.Equal(((FlowStopFile?)null, (FlowStopFile?)null, (FlowAskedFate?)FlowAskedFate.Closed), Of(new FlowEndedNow(closed, done, null)));
        Assert.Equal(((FlowStopFile?)null, (FlowStopFile?)null, (FlowAskedFate?)null), Of(new FlowEndedNow(anew, null, null)));
        Assert.Equal(
            ((FlowAskedFate?)FlowAskedFate.EndedNow, (FlowAskedFate?)FlowAskedFate.Stays),
            (new FlowEndedNow(anew, running, running.With(running.Requests.TakenNow(anew))).Left, new FlowEndedNow(anew, running, null).Left));

        static (FlowStopFile? Anew, FlowStopFile? Closes, FlowAskedFate? Copy) Of(FlowEndedNow back) => (back.Anew, back.Closes, back.Copy);
    }

    /// <summary>
    /// A request handed to a session is acted on only once its session's start went on: what the start stands on
    /// (<see cref="FlowHanded.StoodOn"/>) stays handed on through every write made before the start's own end - one that says
    /// the engine stopping among them, for that start may never go on - and is taken out by the write that ends it, or that
    /// ends its session; a stop the engine's poll joined to it since, which no standing served, stays handed on past it, as
    /// its own request, until a write says the stop applied - naming the copy <c>stop.json</c> could not lose of it, which is
    /// then the copy of one acted on, never a request asked anew. A session that ended is followed by one whose own start may
    /// not go on either: what that one stands on is acted on only once it, too, went on.
    /// </summary>
    /// <param name="ending">The write that ends the start: its own end, or its session's.</param>
    /// <param name="kept">Whether <c>stop.json</c> cannot be removed as the poll takes the stop.</param>
    [Theory]
    [InlineData(FlowChangeKind.StartEnded, false)]
    [InlineData(FlowChangeKind.StartEnded, true)]
    [InlineData(FlowChangeKind.SessionEnded, false)]
    [InlineData(FlowChangeKind.SessionEnded, true)]
    public void WhatAStartStandsOn_IsActedOnOnceTheStartWentOn_NeverBefore(FlowChangeKind ending, bool kept)
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
            """);
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        harness.RunStands(layout);
        var files = kept ? new KeepsOneFile(harness.FileSystem, layout.StopFile) : harness.FileSystem;
        var store = new OrchestrationStore(files, harness.Output);
        var pause = FlowStopFile.Asked(new FlowStopPause(false, DateTimeOffset.UnixEpoch), stop: null);
        var stop = FlowStopFile.Asked(pause: null, new FlowStopStop(DateTimeOffset.UnixEpoch.AddSeconds(1)));
        var engine = new RunOwner("here", 7, DateTimeOffset.UnixEpoch);
        var paused = Snapshot([]) with { Pause = new FlowPauseRecord("command", false, DateTimeOffset.UnixEpoch, []) };
        var stopping = paused with { StoppingSince = DateTimeOffset.UnixEpoch };

        using var records = new FlowRunRecords(files, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock, held: new FlowRequestsHeld(new FlowHanded(pause, engine)));
        IFlowRecords writer = records;
        writer.Write(FlowChangeKind.SessionBegan, Snapshot([]) with { Starting = true });
        writer.Stand(new FlowStartsStanding(DateTimeOffset.UnixEpoch, new FlowPauseRequest("command", All: false)), []);

        Assert.Equal(new FlowHanded(pause, engine, StoodOn: pause), store.ReadFlow(layout)!.Handed);

        // A write the start held, made as it goes on and before it ends, says what the engine does already: nothing is acted
        // on by it.
        writer.Write(FlowChangeKind.Step, stopping);

        Assert.Equal((new FlowHanded(pause, engine, StoodOn: pause), (FlowActed?)null), (store.ReadFlow(layout)!.Handed, store.ReadFlow(layout)!.Acted));

        Assert.Null(store.AskStopFile(layout, stop));
        var (taken, unremoved) = writer.Hand(engine);
        Assert.Equal((new FlowTake(stop, FlowTaken.Handed), kept), (taken, unremoved is not null));
        // The poll's removal of the copy writes the state as it leaves it: a copy stop.json no longer holds is never named.
        Assert.Equal(new FlowHanded(pause.With(stop), engine, Polled: true, Unremoved: kept ? stop : null, StoodOn: pause), store.ReadFlow(layout)!.Handed);

        writer.Write(ending, paused);

        var since = new FlowHanded(stop, engine, Polled: true, Unremoved: kept ? stop : null);
        Assert.Equal((since, (FlowActed?)null), (store.ReadFlow(layout)!.Handed, store.ReadFlow(layout)!.Acted));

        if (ending == FlowChangeKind.SessionEnded)
        {
            // The next session: its start stands on the stop, and a write it held says what the engine does already.
            writer.Write(FlowChangeKind.Resumed, Snapshot([]) with { Starting = true });
            writer.Stand(new FlowStartsStanding(DateTimeOffset.UnixEpoch.AddSeconds(1), Pause: null), []);
            writer.Write(FlowChangeKind.Step, stopping);

            Assert.Equal((since with { StoodOn = stop }, (FlowActed?)null), (store.ReadFlow(layout)!.Handed, store.ReadFlow(layout)!.Acted));
        }

        // The loop's write that says the stop applied - or, past a session's end, the end of the next session's start.
        writer.Write(FlowChangeKind.StartEnded, stopping);

        Assert.Equal(((FlowHanded?)null, kept ? new FlowActed(stop) : null, kept), (store.ReadFlow(layout)!.Handed, store.ReadFlow(layout)!.Acted, File.Exists(layout.StopFile)));
    }

    /// <summary>
    /// A standing the run's state could not be told, its write failing once, is said - and a request the engine's poll joins
    /// to what the start stands on is then written marked as stood on: where that start never goes on, the mark is taken off
    /// all the same, though the standing itself wrote nothing there is to put back, and nothing more is said.
    /// </summary>
    [Fact]
    public void AStartThatNeverWentOn_WhoseStandingTheStateWasNeverTold_TakesOffTheMarkItsPollWrote()
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        harness.RunStands(layout);
        var files = new RefusesOneWrite(harness.FileSystem, layout.FlowFile);
        var store = new OrchestrationStore(files, harness.Output);
        var pause = FlowStopFile.Asked(new FlowStopPause(false, DateTimeOffset.UnixEpoch), stop: null);
        var after = FlowStopFile.Asked(new FlowStopPause(false, DateTimeOffset.UnixEpoch.AddSeconds(1)), stop: null);
        var joined = pause.With(after);
        var engine = new RunOwner("here", 7, DateTimeOffset.UnixEpoch);
        var warned = new List<string>();

        using var records = new FlowRunRecords(files, store, layout, FlowRunContext.Of("r1", Parse(OneStep), startedAt: clock.GetUtcNow()), clock, warn: warned.Add, held: new FlowRequestsHeld(new FlowHanded(pause, engine)));
        IFlowRecords writer = records;
        writer.Write(FlowChangeKind.SessionBegan, Snapshot([]) with { Starting = true });

        files.Refusing = true;
        writer.Stand(new FlowStartsStanding(DateTimeOffset.UnixEpoch, new FlowPauseRequest("command", All: false)), []);

        Assert.Equal(new FlowHanded(pause, engine), store.ReadFlow(layout)!.Handed);

        Assert.Null(store.AskStopFile(layout, after));
        Assert.Equal(((FlowTake?)new FlowTake(after, FlowTaken.Handed), (Exception?)null), writer.Hand(engine));
        Assert.Equal(new FlowHanded(joined, engine, Polled: true, StoodOn: joined), store.ReadFlow(layout)!.Handed);

        writer.Unstand();

        Assert.Equal(new FlowHanded(joined, engine, Polled: true), store.ReadFlow(layout)!.Handed);
        Assert.Equal(
            [$"'{layout.FlowFile}' could not be told the pause asked of the engine's start: The process cannot access the file '{layout.FlowFile}' because it is being used by another process; the session's next write tells it"],
            warned);
    }

    /// <summary>
    /// The write that ends a start, where the run's state could not take it - a file another process holds for a moment, a
    /// full disk - leaves the records as the state on disk is: the pause the start stood on handed on and marked still, so
    /// what the engine's poll takes after it is joined to that pause in the state - stood on by the same standing where it
    /// serves it - never written in its place, the pause then lost; and no write but one that ends the start says any of it
    /// acted on.
    /// </summary>
    /// <param name="stop">Whether the poll after it takes a stop, which the pause's standing serves nothing of; else another pause.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AStartsEndTheStateCouldNotBeTold_LeavesWhatItStoodOnHandedOn_AndThePollAfterItJoinsToIt(bool stop)
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        harness.RunStands(layout);
        var files = new RefusesOneWrite(harness.FileSystem, layout.FlowFile);
        var store = new OrchestrationStore(files, harness.Output);
        var pause = FlowStopFile.Asked(new FlowStopPause(false, DateTimeOffset.UnixEpoch), stop: null);
        var after = stop
            ? FlowStopFile.Asked(pause: null, new FlowStopStop(DateTimeOffset.UnixEpoch.AddSeconds(1)))
            : FlowStopFile.Asked(new FlowStopPause(false, DateTimeOffset.UnixEpoch.AddSeconds(1)), stop: null);
        var engine = new RunOwner("here", 7, DateTimeOffset.UnixEpoch);
        var paused = Snapshot([]) with { Pause = new FlowPauseRecord("command", false, DateTimeOffset.UnixEpoch, []) };
        var closed = new List<(FlowRequestsHeld Held, Exception? Met)>();

        using (var records = new FlowRunRecords(files, store, layout, FlowRunContext.Of("r1", Parse(OneStep), startedAt: clock.GetUtcNow()), clock, held: new FlowRequestsHeld(new FlowHanded(pause, engine)), closing: (held, met) => closed.Add((held, met))))
        {
            IFlowRecords writer = records;
            writer.Write(FlowChangeKind.SessionBegan, Snapshot([]) with { Starting = true });
            writer.Stand(new FlowStartsStanding(DateTimeOffset.UnixEpoch, new FlowPauseRequest("command", All: false)), []);

            files.Refusing = true;
            _ = Assert.Throws<IOException>(() => writer.Write(FlowChangeKind.StartEnded, paused));

            Assert.Equal(new FlowHanded(pause, engine, StoodOn: pause), records.Handed);

            Assert.Null(store.AskStopFile(layout, after));
            Assert.Equal(((FlowTake?)new FlowTake(after, FlowTaken.Handed), (Exception?)null), writer.Hand(engine));

            // The poll's removal of the copy writes the state as it leaves it, and the write after it keeps it so.
            var joined = new FlowHanded(pause.With(after), engine, Polled: true, StoodOn: stop ? pause : pause.With(after));
            Assert.Equal((joined, (FlowActed?)null), (store.ReadFlow(layout)!.Handed, store.ReadFlow(layout)!.Acted));

            writer.Write(FlowChangeKind.Step, paused);

            Assert.Equal((joined, (FlowActed?)null), (store.ReadFlow(layout)!.Handed, store.ReadFlow(layout)!.Acted));
        }

        Assert.Equal((pause.With(after), (FlowStopFile?)null, (Exception?)null), (Assert.Single(closed).Held.Handed?.Asked, closed[0].Held.Closed, closed[0].Met));
    }

    /// <summary>
    /// A session's end the run's state could not be told serves no request: what the engine's poll takes after it is handed
    /// on in the state, for the run's next session, never counted served by a pause or a stop no file says the run ended in
    /// and removed from <c>stop.json</c>.
    /// </summary>
    /// <param name="stop">Whether the session ended stopped; else paused.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASessionsEndTheStateCouldNotBeTold_ServesNoRequestThePollAfterItTakes(bool stop)
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        harness.RunStands(layout);
        var files = new RefusesOneWrite(harness.FileSystem, layout.FlowFile);
        var store = new OrchestrationStore(files, harness.Output);
        var asked = stop
            ? FlowStopFile.Asked(pause: null, new FlowStopStop(DateTimeOffset.UnixEpoch))
            : FlowStopFile.Asked(new FlowStopPause(false, DateTimeOffset.UnixEpoch), stop: null);
        var engine = new RunOwner("here", 7, DateTimeOffset.UnixEpoch);
        var ended = stop
            ? Snapshot([]) with { Status = FlowRunStatus.Stopped, StoppingSince = DateTimeOffset.UnixEpoch }
            : Snapshot([]) with { Status = FlowRunStatus.Paused, Pause = new FlowPauseRecord("command", false, DateTimeOffset.UnixEpoch, []) };

        using var records = new FlowRunRecords(files, store, layout, FlowRunContext.Of("r1", Parse(OneStep), startedAt: clock.GetUtcNow()), clock);
        IFlowRecords writer = records;
        writer.Write(FlowChangeKind.StartEnded, Snapshot([]));

        files.Refusing = true;
        _ = Assert.Throws<IOException>(() => writer.Write(FlowChangeKind.SessionEnded, ended));
        _ = store.AskStopFile(layout, asked);

        Assert.Equal(((FlowTake?)new FlowTake(asked, FlowTaken.Handed), (Exception?)null), writer.Hand(engine));
        Assert.Equal((new FlowHanded(asked, engine, Polled: true), (FlowStopFile?)null), (store.ReadFlow(layout)!.Handed, store.ReadStopFile(layout)));

        // Told, it serves one asked of it since.
        writer.Write(FlowChangeKind.SessionEnded, ended);
        var since = stop
            ? FlowStopFile.Asked(pause: null, new FlowStopStop(DateTimeOffset.UnixEpoch.AddSeconds(1)))
            : FlowStopFile.Asked(new FlowStopPause(false, DateTimeOffset.UnixEpoch.AddSeconds(1)), stop: null);
        _ = store.AskStopFile(layout, since);

        Assert.Equal(FlowTaken.Served, writer.Hand(engine).Taken?.How);
    }

    /// <summary>A run's one step, as little as a run needs.</summary>
    private const string OneStep = """
        name: flow
        steps:
          - name: one
            type: orient
        """;

    /// <summary>A disk that refuses one write of one file, as one another process holds for a moment does, once it is told to.</summary>
    private sealed class RefusesOneWrite(IFileSystem inner, string file) : PassThroughFileSystem(inner)
    {
        /// <summary>Whether the next write of the file is refused.</summary>
        public bool Refusing { get; set; }

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (Refusing && string.Equals(Path.GetFullPath(path), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase))
            {
                Refusing = false;
                throw new IOException($"The process cannot access the file '{path}' because it is being used by another process.");
            }

            base.WriteAtomic(path, write, cancellationToken);
        }
    }

    /// <summary>A file system that cannot delete <paramref name="file"/>, as one another process holds cannot be.</summary>
    private sealed class KeepsOneFile(IFileSystem inner, string file) : PassThroughFileSystem(inner)
    {
        public override void DeleteFile(string path)
        {
            if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException($"The process cannot access the file '{path}' because it is being used by another process.");
            }

            base.DeleteFile(path);
        }
    }

    /// <summary>
    /// Which fates the first words of an answer whose engine left say is one fact of the fate, and of whether anything was
    /// there to take back (<see cref="FlowStopAsked.WordsOf"/>), which those words read: a fate said alone never carries the
    /// look's line, one said by the look's line carries it once - none given, it is this tool's own error - and one said not at
    /// all is the line that leaves the look to say where the request stands - every fate, and one that could not be told, which
    /// the look's line says where nothing was there to take back, and is said not taken back where something was. The fates no
    /// engine took are the ones a stop's answer says over the run's status.
    /// </summary>
    [Fact]
    public void WhatAnAnswersFirstWordsSay_IsOneFactOfTheFate_WhichTheyRead()
    {
        var mine = FlowStopFile.Asked(new FlowStopPause(false, DateTimeOffset.UnixEpoch), stop: null);
        const string Said = "the line that says where it stands";
        var untold = $"its engine left with {mine.What} asked, which could not be taken back";
        FlowAskedFate?[] fates = [.. Enum.GetValues<FlowAskedFate>().Select(fate => (FlowAskedFate?)fate), null];

        FlowFateWords[] told =
        [
            FlowFateWords.Untaken, FlowFateWords.ByItsLine, FlowFateWords.Alone, FlowFateWords.ByItsLine, FlowFateWords.Alone,
            FlowFateWords.Alone, FlowFateWords.Alone, FlowFateWords.Alone,
        ];

        Assert.Equal([.. told, FlowFateWords.Untaken], fates.Select(fate => FlowStopAsked.WordsOf(fate)));
        Assert.Equal([.. told, FlowFateWords.ByItsLine], fates.Select(fate => FlowStopAsked.WordsOf(fate, unheld: true)));
        Assert.Equal(
            [FlowAskedFate.Stays, FlowAskedFate.Kept, FlowAskedFate.TakenBack, FlowAskedFate.Handed, FlowAskedFate.EndedNow],
            fates.Where(FlowStopAsked.TakenByNoEngine).Select(fate => fate!.Value));

        foreach (var (fate, unheld) in fates.SelectMany(fate => new[] { (fate, false), (fate, true) }))
        {
            var gone = FlowStopAsked.Gone(fate, mine, Said, live: false, unheld);
            var words = FlowStopAsked.WordsOf(fate, unheld);

            Assert.Equal(
                (fate, unheld, words == FlowFateWords.ByItsLine ? 1 : 0, words == FlowFateWords.Untaken),
                (fate, unheld, gone.Split(Said).Length - 1, gone == untold));
        }

        Assert.Equal($"its engine left; {Said}", FlowStopAsked.Gone(null, mine, Said, live: false, unheld: true));
        Assert.Throws<ArgumentNullException>("said", () => FlowStopAsked.Gone(null, mine, said: null, live: false, unheld: true));
    }

    /// <summary>
    /// What became of a request handed to a session as its run is let go is one of four fates, each a value its one maker
    /// makes whole - none left, staying in the run's state, staying in <c>stop.json</c> alone, lost - and nothing else makes
    /// or changes one, so no request is said to stay and said lost, or said to stay where none was left.
    /// </summary>
    [Fact]
    public void TheFateOfARequestHandedToASession_IsOneOfFour_EachMadeWholeByItsOneMaker()
    {
        var left = new FlowHanded(
            FlowStopFile.Asked(new FlowStopPause(false, DateTimeOffset.UnixEpoch), stop: null),
            new RunOwner("here", 7, DateTimeOffset.UnixEpoch, "its start"));
        FlowHandedFate[] fates = [FlowHandedFate.None, FlowHandedFate.InState(left), FlowHandedFate.InStopFile(left), FlowHandedFate.Lost("it is lost")];

        Assert.Equal(
            [((FlowHanded?)null, false, (string?)null), (left, false, null), (left, true, null), (null, false, "it is lost")],
            fates.Select(fate => (fate.Stays, fate.Stateless, fate.LostAs)));
        Assert.Empty(typeof(FlowHandedFate).GetConstructors());
        Assert.All(typeof(FlowHandedFate).GetProperties(), property => Assert.Null(property.SetMethod));
    }

    /// <summary>
    /// Whether an answer has a failure still to say is read from the failure the look whose words it says met
    /// (<see cref="FlowStopLook.Says"/>), compared with it whole: said already, it is not said again; said by none of those
    /// words, it is - even where they hold its text, as another failure's, longer, does.
    /// </summary>
    [Fact]
    public void AFailureAnAnswerMet_IsSaidOnce_ReadFromWhatTheLookSays_NeverFromItsWords()
    {
        const string Failure = "'stop.json' could not be read: it is held by process 1";
        var says = new FlowStopLook($"the pause stays asked: {Failure}.", FlowAskedFate.Stays, Says: Failure);
        var another = new FlowStopLook($"the pause stays asked: {Failure}2.", FlowAskedFate.Stays, Says: $"{Failure}2");
        var none = new FlowStopLook("the pause was taken by the run's engine", FlowAskedFate.Taken);

        Assert.Equal(["beneath"], FlowStopAsked.SaidOnce(["beneath"], Failure, says));
        Assert.Equal(["beneath", $"{Failure}."], FlowStopAsked.SaidOnce(["beneath"], Failure, another));
        Assert.Equal(["beneath", $"{Failure}."], FlowStopAsked.SaidOnce(["beneath"], Failure, none));
        Assert.Equal(["beneath"], FlowStopAsked.SaidOnce(["beneath"], untaken: null, none));

        const string Untaken = "what was asked of the engine as its session ended could not be taken";
        Assert.Equal($"{Untaken}: {says.Line}", FlowStopAsked.UntakenAsTheSessionEnded(Failure, says));
        Assert.Equal($"{Untaken}: {Failure}; {another.Line}", FlowStopAsked.UntakenAsTheSessionEnded(Failure, another));

        // A look that found nothing asked has nothing to say: the failure alone, whole.
        Assert.Equal([$"{Failure}."], FlowStopAsked.SaidOnce([], Failure, FlowStopLook.OfNothing));
        Assert.Equal($"{Untaken}: {Failure}.", FlowStopAsked.UntakenAsTheSessionEnded(Failure, FlowStopLook.OfNothing));
        Assert.Equal((true, false), (FlowStopLook.OfNothing.Nothing, none.Nothing));
        Assert.StartsWith($"{Untaken} - a place the walk could not see past stopped it", FlowStopAsked.UntakenAsTheSessionEnded(why: null, look: null), StringComparison.Ordinal);
    }

    /// <summary>
    /// A run whose state says it done, driven on by a session whose start stands on a stop or a pause, is said going on while
    /// the start stands on it - by the standing's own write, and by every change written over the standing - for the engine
    /// has still to carry it out, and a done run closes what is asked of it: so a request the engine's poll takes meanwhile is
    /// handed on, never closed under it. A start that then never goes on gives the run back done, as it was, and that closes
    /// what the poll took, as it closes one asked of a done run, and says it closed, once.
    /// </summary>
    /// <param name="stop">Whether the start stands on a stop; else on a pause.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADoneRunWhoseStartStandsOnAnAsk_IsSaidGoingOn_AndGivenBackDone_ClosesWhatThePollTook(bool stop)
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
            """);
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        harness.RunStands(layout);
        var asked = FlowStopFile.Asked(new FlowStopPause(true, DateTimeOffset.UnixEpoch), stop: null);
        var engine = new RunOwner("here", 7, DateTimeOffset.UnixEpoch);
        var standing = new FlowStartsStanding(DateTimeOffset.UnixEpoch, stop ? null : new FlowPauseRequest("command", All: false));
        var warned = new List<string>();

        using (var before = Records())
        {
            ((IFlowRecords)before).Write(FlowChangeKind.SessionEnded, Snapshot([]) with { Status = FlowRunStatus.Done });
        }

        using var records = Records();
        IFlowRecords writer = records;
        writer.Stand(standing, []);

        Assert.Equal(
            (nameof(FlowRunStatus.Running), stop, stop ? null : "command"),
            (store.ReadFlow(layout)!.Status, store.ReadFlow(layout)!.StoppingSince is not null, store.ReadFlow(layout)!.Pause?.Cause));
        Assert.Equal(
            [FlowRunStatus.Running, FlowRunStatus.Running, FlowRunStatus.Paused],
            new[] { FlowRunStatus.Done, FlowRunStatus.Running, FlowRunStatus.Paused }.Select(status => standing.On(Snapshot([]) with { Status = status }).Status));

        Assert.Null(store.AskStopFile(layout, asked));
        Assert.Equal(((FlowTake?)new FlowTake(asked, FlowTaken.Handed), (Exception?)null), writer.Hand(engine));
        Assert.Equal((asked, (FlowStopFile?)null), (store.ReadFlow(layout)!.Handed?.Asked, store.ReadFlow(layout)!.Closed));

        writer.Unstand();

        var flow = store.ReadFlow(layout)!;
        Assert.Equal(
            (nameof(FlowRunStatus.Done), (DateTimeOffset?)null, (FlowPauseRecord?)null, (FlowHanded?)null, asked),
            (flow.Status, flow.StoppingSince, flow.Pause, flow.Handed, flow.Closed));
        Assert.Null(records.Handed);
        Assert.Equal([FlowStopAsked.Closed(asked)], warned);

        FlowRunRecords Records() => new(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock, warn: warned.Add);
    }

    /// <summary>
    /// Whether a session's write closes what the session still holds is decided by the requests of the state that write
    /// makes (<see cref="FlowRequestsHeld.Ended"/>): a session that drives a done run on - its claim over the done run left
    /// its records saying done - closes nothing while the run runs, the request handed to it standing; its done end closes
    /// it, handed to no session after.
    /// </summary>
    [Fact]
    public void ASessionsWrite_ClosesWhatItHolds_OnlyWhereTheStateItMakesIsDone()
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
            """);
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var asked = FlowStopFile.Asked(new FlowStopPause(false, DateTimeOffset.UnixEpoch), stop: null);
        var handed = new FlowHanded(asked, new RunOwner("here", 7, DateTimeOffset.UnixEpoch));
        var claimed = new FlowRequestsHeld(handed) { Done = true };

        Assert.Equal((claimed.EndedDone(), new FlowRequestsHeld(handed)), (claimed.Ended(), new FlowRequestsHeld(handed).Ended()));

        using var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock, held: claimed);
        IFlowRecords writer = records;

        writer.Write(FlowChangeKind.Step, Snapshot([]));
        var running = store.ReadSpeltFlow(layout)!;

        writer.Write(FlowChangeKind.SessionEnded, Snapshot([]) with { Status = FlowRunStatus.Done });
        var done = store.ReadSpeltFlow(layout)!;

        Assert.Equal(
            ((FlowStopFile?)asked, (FlowStopFile?)null, (FlowStopFile?)null, (FlowStopFile?)asked),
            (running.Handed?.Asked, running.Closed, done.Handed?.Asked, done.Closed));
    }

    /// <summary>
    /// The records carry the run's history every write of theirs joins from the state, whole or in part, so they and the disk
    /// read one history: a request another command closed while a session runs - a take-back over the done run whose
    /// removal of stop.json failed - is kept by a later write over a state that no longer reads, where the records met it
    /// at their start's standing or at their poll's read of the state; and the poll that finds its copy still in stop.json
    /// only removes it, never taking it a second time as a closure of its own - whether the records met the closure before
    /// or meet it only at the poll's own read of the state.
    /// </summary>
    /// <param name="stood">Whether the session's start stood on a stop after the closure, before its poll; else the poll meets it first.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARequestAnotherCommandClosed_IsCarriedByEveryWriteOfTheRecords_AndNeverTakenASecondTime(bool stood)
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
            """);
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        harness.RunStands(layout);
        var mine = FlowStopFile.Asked(new FlowStopPause(false, DateTimeOffset.UnixEpoch), stop: null);
        var other = FlowStopFile.Asked(new FlowStopPause(false, DateTimeOffset.UnixEpoch.AddSeconds(1)), stop: null);
        var engine = new RunOwner("here", 7, DateTimeOffset.UnixEpoch);
        var warned = new List<string>();
        var done = Snapshot([]) with { Status = FlowRunStatus.Done };

        using var records = new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock, warned.Add, held: new FlowRequestsHeld(Closed: mine));
        IFlowRecords writer = records;
        writer.Write(FlowChangeKind.Step, done);

        // Another command's request over the done run, closed in the run's state by its take-back, whose removal of
        // stop.json failed: the copy stays there.
        Assert.Null(store.AskStopFile(layout, other));
        _ = store.Rewrite(layout, flow => flow.With(flow.Requests.Closing(other)));

        if (stood)
        {
            writer.Stand(new FlowStartsStanding(clock.GetUtcNow(), Pause: null), []);
        }
        else
        {
            Assert.Equal(((FlowTake?)null, (Exception?)null), writer.Hand(engine));
            Assert.False(File.Exists(layout.StopFile));
        }

        // The state no longer reads: the session's write, as its records hold the state, keeps the closure they met.
        File.WriteAllText(layout.FlowFile, File.ReadAllText(layout.FlowFile).Replace("\"schema\": 2", "\"schema\": 3", StringComparison.Ordinal));
        writer.Write(FlowChangeKind.Step, done);

        Assert.Equal([.. mine.Identities, .. other.Identities], store.ReadSpeltFlow(layout)!.Closed!.Identities);
        Assert.Equal(
            [$"'{layout.FlowFile}' was written as the session holds the run's state, for it does not read as one: its schema is 3, and this build reads 1 and 2; a request another command closed or took back there since the session last wrote it is not kept"],
            warned);

        if (stood)
        {
            // The poll over the copy the records met at the standing: only removed.
            Assert.Equal(((FlowTake?)null, (Exception?)null), writer.Hand(engine));
            Assert.False(File.Exists(layout.StopFile));
        }

        Assert.Null(store.ReadSpeltFlow(layout)!.Acted);
    }

    /// <summary>A snapshot of a run holding <paramref name="steps"/>, as the coordinator hands one to its records.</summary>
    private static FlowSnapshot Snapshot(IReadOnlyList<FlowSnapshotStep> steps)
        => new(FlowRunStatus.Running, null, new FlowBudgetRecord(0, 0, 0), 0, null, steps, []) { Ids = OrchestrationKit.Spelt };

    /// <summary>One step of a snapshot, as little as a record of it needs.</summary>
    private static FlowSnapshotStep StepOf(string instance, FlowInstanceState state, FlowHandoff? handoff = null)
        => new(instance, DeclaredSteps.Alone(instance), "orient", false, state, 1, 1, null, null, null, null, null, null, null, null, null, null, null, handoff, null, FlowValue.Missing, null, null, [], []);

    /// <summary>What a run is, is frozen: the definition as it ran is written once, read back whole, and the digest of it names it.</summary>
    [Fact]
    public async Task TheDefinitionIsFrozenAsItRan()
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
            """);
        var (harness, layout, _, records) = Records("r1", temp.Path, definition, clock);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), clock, records: records);
            await coordinator.EndsAsync(TestContext.Current.CancellationToken);
        }

        var frozen = harness.OrchestrationStore.ReadDefinition(layout);

        Assert.NotNull(frozen);
        Assert.Equal("flow", frozen.Name);
        Assert.Equal(FlowRunContext.Of("r1", definition).DefinitionDigest, FlowRunContext.DigestOf(frozen));
    }

    /// <summary>
    /// A definition's digest is of what it says, never of where its file was read from: the same entry read at another
    /// path - the checkout moved, or the command typed in another tree - digests the same, and a change of a word does not.
    /// </summary>
    [Fact]
    public void TheDigest_IsOfWhatTheDefinitionSays_NeverOfWhereItWasRead()
    {
        const string Text = """
            name: flow
            steps:
              - name: one
                type: orient
            """;

        var here = Parse(Text);
        var moved = WorkflowFileParser.Parse(Path.Combine("elsewhere", "workflows", "flow", "flow.yml"), Text);
        var changed = Parse(Text.Replace("name: one", "name: two", StringComparison.Ordinal));

        Assert.Equal(FlowRunContext.DigestOf(here), FlowRunContext.DigestOf(moved));
        Assert.NotEqual(FlowRunContext.DigestOf(here), FlowRunContext.DigestOf(changed));
    }

    /// <summary>
    /// A definition of many inputs and params is digested in work linear in them, counted at 1,000, 2,000 and 3,000 of each:
    /// what it says is written once into the digest, its inputs and its params by name - made of them, saying nothing more -
    /// not at all. Red where the digest writes anything of them again for each.
    /// </summary>
    [Fact]
    public void ADefinitionOfManyInputsAndParams_IsDigestedInWorkLinearInThem()
        => LinearWork.Holds(
            size =>
            {
                var definition = Parse(string.Concat([
                    "name: flow\ninputs:\n",
                    .. Enumerable.Range(1, size).Select(at => $"  - name: {DeepFlow.Name("i", at)}\n"),
                    "params:\n",
                    .. Enumerable.Range(1, size).Select(at => $"  - name: {DeepFlow.Name("p", at)}\n    default: plain\n"),
                    "steps:\n  - name: one\n    type: orient\n",
                ]));

                return () => Assert.Equal(64, FlowRunContext.DigestOf(definition).Length);
            },
            1000,
            "a definition's inputs and params digested");

    /// <summary>
    /// A definition's inputs and params by name are made once for each list and kept beside it: each of 1,000, 2,000 and
    /// 3,000 inputs and as many params looked up by its name, one ask each, takes work linear in them. Red where each ask
    /// makes them whole again (WorkflowDefinition.InputsByName, WorkflowDefinition.ParamsByName).
    /// </summary>
    [Fact]
    public void ADefinitionsInputsAndParamsByName_AreMadeOnceForEveryAsk_InWorkLinearInThem()
        => LinearWork.Holds(
            size =>
            {
                var definition = Parse(string.Concat([
                    "name: flow\ninputs:\n",
                    .. Enumerable.Range(1, size).Select(at => $"  - name: {DeepFlow.Name("i", at)}\n"),
                    "params:\n",
                    .. Enumerable.Range(1, size).Select(at => $"  - name: {DeepFlow.Name("p", at)}\n    default: plain\n"),
                    "steps:\n  - name: one\n    type: orient\n",
                ]));

                return () =>
                {
                    foreach (var input in definition.Inputs)
                    {
                        Must.Hold(ReferenceEquals(input, definition.InputsByName[input.Name]), $"input '{input.Name}' is found by its name");
                    }

                    foreach (var param in definition.Params)
                    {
                        Must.Hold(ReferenceEquals(param, definition.ParamsByName[param.Name]), $"param '{param.Name}' is found by its name");
                    }
                };
            },
            1000,
            "a definition's inputs and params asked by name");

    /// <summary>
    /// A run's codebase graph is frozen - and digested - as the file says it, never with the shape this build's defaults
    /// make of it: a key the file leaves out stays out, so a build whose defaults moved reads the same definition.
    /// </summary>
    [Fact]
    public void AFrozenCodebaseGraph_HoldsWhatTheFileSays_NeverThisBuildsDefaults()
    {
        var definition = Parse("""
            name: flow
            codebaseGraph:
              include: ['src/**']
            steps:
              - name: one
                type: orient
            """);

        var frozen = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(definition with { Path = string.Empty }, JsonStateFile.Options))!;

        Assert.Equal("""{"include":["src/**"]}""", frozen["codebaseGraph"]!.ToJsonString());
    }

    /// <summary>A runner that answers each step as its test scripted it, holding open the steps the test wants to time and recording the handoffs its attempts are given.</summary>
    private sealed class Runner : IFlowStepRunner, IHoldsStepStarts
    {
        private readonly Dictionary<string, StepStarts.Gate<FlowStepResult>> _gates = new(StringComparer.Ordinal);
        private readonly StepStarts _starts = new();
        private readonly Dictionary<string, string?> _handoffs = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Func<FlowStepRun, FlowStepResult>> _scripts = new(StringComparer.Ordinal);

        /// <summary>Every instance asked, in the order the coordinator started it.</summary>
        public List<string> Started { get; } = [];

        /// <summary>The handoff each attempt was given, by attempt number from 1.</summary>
        public Dictionary<int, string?> Given { get; } = new();

        /// <summary>Answers <paramref name="step"/> by its script, which sees the whole run.</summary>
        public Runner On(string step, Func<FlowStepRun, FlowStepResult> script)
        {
            _scripts[step] = script;
            return this;
        }

        /// <summary>Waits until the coordinator has asked for <paramref name="instance"/> once, failing as soon as the session it waits in ended without it (<see cref="StepStarts"/>).</summary>
        public RunWait<string> StartedAsync(string instance)
            => _starts.WaitAsync(instance);

        /// <summary>Waits until the coordinator has asked for <paramref name="instance"/> once in <paramref name="session"/>, driven on another thread, failing as soon as it ended without it (<see cref="StepStarts"/>).</summary>
        public RunWait<string> StartedAsync(string instance, Task session)
            => _starts.WaitAsync(instance, session);

        /// <inheritdoc/>
        public StepStarts Starts => _starts;

        private StepStarts.Gate<FlowStepResult> Gate(string instance)
        {
            lock (_gates)
            {
                if (!_gates.TryGetValue(instance, out var gate))
                {
                    gate = new StepStarts.Gate<FlowStepResult>(_starts);
                    _gates.Add(instance, gate);
                }

                return gate;
            }
        }

        /// <summary>The gate a run is held on, of its instance or else of its step, as it stands; null where neither is held.</summary>
        private StepStarts.Gate<FlowStepResult>? HeldOn(FlowStepRun run)
        {
            lock (_gates)
            {
                return _gates.GetValueOrDefault(run.Spelling) ?? _gates.GetValueOrDefault(run.Step.Name);
            }
        }

        public Runner Hold(string step)
        {
            _ = Gate(step);
            return this;
        }

        public void Complete(string instance)
            => Gate(instance).TrySetResult(FlowStepResult.Ended(passed: true, 0));

        public Runner HandsOff(string step, string? account)
        {
            lock (_handoffs)
            {
                _handoffs[step] = account;
            }

            return this;
        }

        public async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            var script = _scripts.GetValueOrDefault(run.Step.Name);
            var gate = HeldOn(run);

            lock (_starts)
            {
                Started.Add(run.Spelling);
                Given[run.Attempt] = run.Handoff;
                _starts.Made(run.Spelling);
            }

            if (script is not null)
            {
                return script(run);
            }

            if (gate is not null)
            {
                return await gate.Hand(cancellationToken).ConfigureAwait(false);
            }

            return FlowStepResult.Ended(passed: true, 0);
        }

        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            lock (_handoffs)
            {
                return Task.FromResult(_handoffs.TryGetValue(run.Step.Name, out var account) ? account : null);
            }
        }
    }

    /// <summary>The facts every run of these tests asks of its runners.</summary>
    private sealed class RunnerFacts : IFlowRunnerFacts
    {
        public bool WritesTree(string runner) => false;
    }

    /// <summary>
    /// The sections of the run's records as the machine holds them, saying which entry of them the work running now is
    /// inside - each entry numbered as it is made, the outermost of one file the one that holds it.
    /// </summary>
    /// <param name="output">Told where a wait for another process's section stands.</param>
    private sealed class HeldSections(DssHarness.Core.Output.IHarnessOutput output) : IRecordSections
    {
        private readonly MachineWideSections _machine = new(TestFiles.Here, output);
        private readonly List<(string File, int Entry)> _inside = [];
        private int _entries;

        /// <summary>The entry of the section of <paramref name="file"/> the work running now runs inside; null where it runs outside it.</summary>
        public int? EntryOf(string file)
            => _inside.FindIndex(held => string.Equals(held.File, Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase)) is var at and >= 0 ? _inside[at].Entry : null;

        public T Within<T>(string file, Func<T> work, CancellationToken cancellationToken)
            => _machine.Within(
                file,
                () =>
                {
                    _inside.Add((Path.GetFullPath(file), ++_entries));

                    try
                    {
                        return work();
                    }
                    finally
                    {
                        _inside.RemoveAt(_inside.Count - 1);
                    }
                },
                cancellationToken);
    }

    /// <summary>
    /// Says, of each read of the run's state - a look at what is there, or its content - and each write of it, which entry
    /// of the run's own section it was made in.
    /// </summary>
    /// <param name="inner">The file system written through.</param>
    /// <param name="flowFile">The run's state.</param>
    /// <param name="entry">The entry of the run's own section the work running now is inside; null where outside it.</param>
    private sealed class SectionWatchedFiles(IFileSystem inner, string flowFile, Func<int?> entry) : PassThroughFileSystem(inner)
    {
        /// <summary>Each read and write of the run's state, in the order made, with the entry of the run's own section it was made in.</summary>
        public List<(bool Write, int? Entry)> FlowTouches { get; } = [];

        public override bool FileExists(string path)
        {
            Touched(path, write: false);
            return base.FileExists(path);
        }

        public override PathKind KindOf(string path)
        {
            Touched(path, write: false);
            return base.KindOf(path);
        }

        public override PathKind KindOf(string path, bool linkKind)
        {
            Touched(path, write: false);
            return base.KindOf(path, linkKind);
        }

        public override Stream OpenRead(string path)
        {
            Touched(path, write: false);
            return base.OpenRead(path);
        }

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            Touched(path, write: true);
            base.WriteAtomic(path, write, cancellationToken);
        }

        private void Touched(string path, bool write)
        {
            if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(flowFile), StringComparison.OrdinalIgnoreCase))
            {
                FlowTouches.Add((write, entry()));
            }
        }
    }

    /// <summary>Watches the order the run's files are written in, as the law of the records is pinned by it.</summary>
    private sealed class WatchedFileSystem(DssHarness.Core.FileSystem.IFileSystem inner) : PassThroughFileSystem(inner)
    {
        /// <summary>Each file written atomically, and each log of the run's changes at each line it took, in the order they were written; the run's events, which are put on the disk a pass at a time, left out.</summary>
        public List<string> Writes { get; } = [];

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            base.WriteAtomic(path, write, cancellationToken);
            Writes.Add(path);
        }

        public override DssHarness.Core.FileSystem.IAppendFile OpenForAppend(string path)
            => Path.GetFileName(path) == OrchestratorLayout.EventsFileName ? base.OpenForAppend(path) : new AppendsSeen(base.OpenForAppend(path), () => Writes.Add(path));
    }

    /// <summary>
    /// The real disk, every other opening for append, removal and whole write of a file that stands meeting another program's
    /// hold of it once: a write's a real one on Windows, let go as its wait is told; elsewhere no rename is refused for one.
    /// </summary>
    private sealed class RepeatingDisk : PassThroughFileSystem
    {
        private readonly Holder _holder;
        private int _asked;

        public RepeatingDisk()
            : this(new Holder())
        {
        }

        private RepeatingDisk(Holder holder)
            : base(new PhysicalFileSystem(DssHarness.Core.Platform.FilePermissionsFactory.Create(), _ => holder.LetGo()))
            => _holder = holder;

        /// <summary>Whether it refuses any.</summary>
        public bool Repeats { get; set; }

        /// <summary>How many acts it had done again.</summary>
        public int Repeated { get; private set; }

        public override IAppendFile OpenForAppend(string path) => Again() ? throw HeldReads.Refusal() : base.OpenForAppend(path);

        public override void DeleteFile(string path)
        {
            if (Again())
            {
                throw HeldReads.Refusal();
            }

            base.DeleteFile(path);
        }

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (OperatingSystem.IsWindows() && File.Exists(path) && Again())
            {
                _holder.Hold(path);
            }

            base.WriteAtomic(path, write, cancellationToken);
        }

        private bool Again()
        {
            if (!Repeats || ++_asked % 2 == 0)
            {
                return false;
            }

            Repeated++;
            return true;
        }

        /// <summary>Another program's open of a file, which shares no deletion.</summary>
        private sealed class Holder
        {
            private FileStream? _open;

            public void Hold(string path) => _open = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

            public void LetGo() => _open?.Dispose();
        }
    }
}
