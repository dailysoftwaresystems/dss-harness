using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// The log a run's inputs and steps are kept in, <c>steps.jsonl</c>, and the facts that name how much of it is the run's,
/// <c>flow.json</c>: a change costs what it changed, however many steps the run has; a write that failed, or a process that
/// died at any moment of one, leaves the run as it stood before the change or after it, and the next write says what it left
/// unsaid; a reader reads one state whole, whatever a session writes meanwhile; a command that names no step reads none; and
/// what an earlier release wrote as one document is read for ever, and turned by the run's next session. That every engine's
/// run is read back as the engine holds it, after every write of every row, is <see cref="StepsLogHeld"/>'s.
/// </summary>
public sealed class FlowStepsLogTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 12, 12, 0, 0, 123, TimeSpan.Zero);

    /// <summary>When a step was told, in whole seconds, as a telling's time is written and read back.</summary>
    private static readonly DateTimeOffset ToldAt = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

    private static readonly WorkflowDefinition Definition = WorkflowFileParser.Parse(
        "workflows/flow/flow.yml",
        """
        name: flow
        steps:
          - name: one
            type: orient
        """);

    /// <summary>The declared step every instance of these runs is of: what a record says of it is as long for each.</summary>
    private static readonly FlowScope.Placed One = FlowScope.Of(Definition).Top[0];

    private static readonly Dictionary<string, string> Inputs = new(StringComparer.Ordinal) { ["request"] = "do it" };

    private static OrchestratorLayout Run(TempDirectory temp)
    {
        var run = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        Directory.CreateDirectory(run.Directory);
        return run;
    }

    private static OrchestrationStore Store(IFileSystem? files = null, IHarnessOutput? output = null) => new(files ?? new HarnessFactory().FileSystem, output ?? new HarnessFactory().Output);

    /// <summary>One session's records of the run.</summary>
    private static FlowRunRecords Session(OrchestratorLayout run, IFileSystem? files = null, Action<string>? warned = null, IHarnessOutput? output = null)
    {
        files ??= new HarnessFactory().FileSystem;
        return new(files, Store(files, output), run, FlowRunContext.Of("r1", Definition, Inputs, startedAt: At), new ManualClock(), warned);
    }

    private static FlowSnapshotStep Step(string instance, FlowInstanceState state)
        => WorkflowStatusTests.SnapshotStep(instance, One, "orient", group: false, state, At, null);

    /// <summary>The id of the <paramref name="n"/>-th step of a run of many, each as long as every other.</summary>
    private static string Name(int n) => string.Create(CultureInfo.InvariantCulture, $"s{n:D5}");

    /// <summary>A run's steps as its engine holds them.</summary>
    private static RecordEntries<FlowSnapshotStep> Steps(params IEnumerable<(string Instance, FlowInstanceState State)> steps)
        => RecordEntries<FlowSnapshotStep>.Over(steps.Select(step => Step(step.Instance, step.State)));

    private static FlowSnapshot Snapshot(RecordEntries<FlowSnapshotStep> steps)
        => new(FlowRunStatus.Running, null, new FlowBudgetRecord(0, 0, 0), 0, null, steps, []) { Ids = OrchestrationKit.Spelt, At = At };

    private static void Write(FlowRunRecords records, FlowSnapshot snapshot, string? instance = null)
        => ((IFlowRecords)records).Write(instance is null ? FlowChangeKind.SessionBegan : FlowChangeKind.Step, snapshot, instance);

    /// <summary>Writes one change of the run, and ends the pass it is the last of: the run's status written as the engine writes it.</summary>
    private static void WriteAndEndThePass(FlowRunRecords records, FlowSnapshot snapshot, string instance)
    {
        Write(records, snapshot, instance);
        records.Flush();
    }

    /// <summary>The run's state, as another process reads it, its inputs and steps as text.</summary>
    private static string Read(OrchestratorLayout run) => Said(Store().ReadFlow(run)!);

    /// <summary>The inputs and the steps of a state, as text: what starts next is worked out of the steps, and is no part of what is written.</summary>
    private static string Said(FlowFile state) => StepsLogHeld.TextOf(state with { Next = [] });

    /// <summary>
    /// A file of the run as another process reads it beside the session that holds the log open: through the file system's own
    /// reader, which shares the file with the writer that holds it, as every reader of a run's state does - a reader that
    /// shares it with no writer is refused it on Windows while a session stands.
    /// </summary>
    private static string Beside(string file) => new HarnessFactory().FileSystem.ReadAllText(file);

    private static string[] Lines(OrchestratorLayout run)
    {
        var text = Beside(run.StepsFile);

        Assert.EndsWith("\n", text, StringComparison.Ordinal);
        return text[..^1].Split('\n');
    }

    /// <summary>How many bytes of the log are the run's, which are all of it once a write has been made.</summary>
    private static long Through(OrchestratorLayout run)
    {
        var through = Store().ReadFlowState(run)!.Log!.Through;

        Assert.Equal(through, new FileInfo(run.StepsFile).Length);
        return through;
    }

    private static int Digits(long number) => number.ToString(CultureInfo.InvariantCulture).Length;

    private static List<string> Put(string line) => [.. JsonNode.Parse(line)!["put"]!.AsArray().Select(step => step!["instance"]!.GetValue<string>())];

    private static List<string> Members(string line) => [.. JsonNode.Parse(line)!.AsObject().Select(member => member.Key)];

    /// <summary>
    /// The log begins with whose it is, what the run was started with and every step of it; each change after is one line of
    /// the steps it made or changed, whole, and of those it took back; a change of the run's facts alone is no line; and a step
    /// taken back and made again is said to have been both, and is read after every other.
    /// </summary>
    [Fact]
    public void EachChangeOfTheSteps_IsOneLineOfWhatChanged()
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var first = Steps(("one", FlowInstanceState.Done), ("two", FlowInstanceState.NotStarted), ("three", FlowInstanceState.NotStarted));

        using var records = Session(run);
        Write(records, Snapshot(first));

        var begun = JsonNode.Parse(Assert.Single(Lines(run)))!;
        Assert.Equal(["schema", "run", "at", "inputs", "put"], begun.AsObject().Select(member => member.Key));
        Assert.Equal(
            (FlowStepsLog.Schema, "r1", "2026-12-12 12:00:00.123", "do it"),
            (begun["schema"]!.GetValue<int>(), begun["run"]!.GetValue<string>(), begun["at"]!.GetValue<string>(), begun["inputs"]!["request"]!.GetValue<string>()));
        Assert.Equal(["one", "two", "three"], Put(Lines(run)[0]));

        var second = first.Put(Step("two", FlowInstanceState.Running));
        Write(records, Snapshot(second), "two");

        Assert.Equal(["at", "put"], Members(Lines(run)[1]));
        Assert.Equal(["two"], Put(Lines(run)[1]));

        Write(records, Snapshot(second) with { BudgetGranted = 1 });

        Assert.Equal(2, Lines(run).Length);
        Assert.Equal(1, Store().ReadFlowState(run)!.BudgetGranted);

        var third = Snapshot(second.Without("two").Put(Step("two", FlowInstanceState.Running)));
        Write(records, third, "two");

        Assert.Equal(["at", "drop", "put"], Members(Lines(run)[2]));
        Assert.Equal(["two"], Put(Lines(run)[2]));
        Assert.Equal(["one", "three", "two"], Store().ReadFlow(run)!.Steps.Select(step => step.Instance));
        Assert.Equal(Said(records.FlowOf(third)), Read(run));
        _ = Through(run);
    }

    /// <summary>
    /// A reader that follows a run (<see cref="SpeltRun.Follower"/>) reads what the log says past its last reading alone, and
    /// says of the run what a reader of the whole log says: a first line damaged since is not read again by it, and fails the
    /// whole reading, which is why a run held to its records is read whole as its session's drive ends
    /// (<see cref="StepsLogHeld.HoldWhole"/>). A log made anew is read from its start: a shorter one, and one a line of which ends
    /// where the last reading did.
    /// </summary>
    [Fact]
    public void AFollowerOfARun_ReadsEachLineOnce_AndSaysWhatAWholeReadingSays()
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var follower = new SpeltRun.Follower(run);
        var steps = Steps(("one", FlowInstanceState.Done), ("two", FlowInstanceState.NotStarted));

        Assert.Null(follower.Now());

        using (var records = Session(run))
        {
            Write(records, Snapshot(steps));
            Assert.Equal(Read(run), Said(follower.Now()!));

            steps = steps.Put(Step("two", FlowInstanceState.Running)).Put(Step("three", FlowInstanceState.NotStarted));
            Write(records, Snapshot(steps), "two");
            Write(records, Snapshot(steps.Without("two")), "two");
        }

        var whole = Read(run);
        Assert.Equal(whole, Said(follower.Now()!));

        // Damaged before the line that ended its last reading, which is the one line it looks at again.
        var bytes = File.ReadAllBytes(run.StepsFile);
        bytes[0] = (byte)'x';
        File.WriteAllBytes(run.StepsFile, bytes);

        Assert.Equal(whole, Said(follower.Now()!));
        Assert.Null(SpeltRun.StateOf(run));

        File.Delete(run.StepsFile);
        File.Delete(run.FlowFile);

        using (var anew = Session(run))
        {
            Write(anew, Snapshot(Steps(("four", FlowInstanceState.NotStarted))));
        }

        Assert.Equal(Read(run), Said(follower.Now()!));
        Assert.Equal(["four"], follower.Now()!.Steps.Select(step => step.Instance));

        // Made anew again, its first line another of the same length, so a line ends where the last reading did, and one more.
        var ended = new FileInfo(run.StepsFile).Length;
        File.Delete(run.StepsFile);
        File.Delete(run.FlowFile);

        using (var again = Session(run))
        {
            var five = Steps(("five", FlowInstanceState.NotStarted));
            Write(again, Snapshot(five));
            Assert.Equal(ended, new FileInfo(run.StepsFile).Length);
            Write(again, Snapshot(five.Put(Step("six", FlowInstanceState.NotStarted))), "six");
        }

        Assert.Equal(["five", "six"], follower.Now()!.Steps.Select(step => step.Instance));
        Assert.Equal(Read(run), Said(follower.Now()!));
    }

    /// <summary>
    /// A session a row cuts off writes no last record, and its run is read whole as its drive ends all the same: a line of the log
    /// damaged since it was written fails it. Red where the log is read whole at a session's last record alone.
    /// </summary>
    /// <param name="damaged">Whether the log's first line is damaged as the process ends.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASessionCutOff_HasItsRunReadWholeAsItsDriveEnds(bool damaged)
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var records = Session(run);
        var crashing = new CrashingRecords(records, _ => false, lands: false, picksStep: (instance, to) =>
        {
            if (instance != "one" || to != nameof(FlowInstanceState.Done))
            {
                return false;
            }

            // The process ends here, and lets its log go.
            records.Dispose();

            if (damaged)
            {
                var bytes = File.ReadAllBytes(run.StepsFile);
                bytes[0] = (byte)'x';
                File.WriteAllBytes(run.StepsFile, bytes);
            }

            return true;
        });
        var runner = Substitute.For<IFlowStepRunner>();
        _ = runner.RunAsync(default!, TestContext.Current.CancellationToken).ReturnsForAnyArgs(Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)));
        var engine = TestAdvice.Coordinator(Definition, runner, Substitute.For<IFlowRunnerFacts>(), records: crashing);

        var failed = await Record.ExceptionAsync(async () => _ = await engine.RunAsync(TestContext.Current.CancellationToken));

        Assert.True(crashing.Ended);
        Assert.Equal(damaged, failed?.Message.StartsWith("as the session ended the run's records read whole say\nno state that reads\n", StringComparison.Ordinal) ?? false);
        Assert.Equal(damaged, failed is not null);
    }

    /// <summary>
    /// What one change of a run writes, and what is read to write it, is the same at ten steps, at a thousand and at ten
    /// thousand, to the byte: the line of the step that changed, the step's own record, and the run's facts, where the number of
    /// the log's bytes alone is longer; and none of the log is read for it.
    /// </summary>
    [Fact]
    public void WhatAChangeOfARunCosts_IsTheSame_HoweverManyStepsItHas()
    {
        var costs = new List<(long Line, long Facts, long Own)>();

        foreach (var held in new[] { 10, 1_000, 10_000 })
        {
            using var temp = new TempDirectory();
            var run = Run(temp);
            var files = new CountedFiles(new HarnessFactory().FileSystem);
            var steps = Steps(Enumerable.Range(1, held).Select(n => (Name(n), FlowInstanceState.NotStarted)));

            using var records = Session(run, files);
            Write(records, Snapshot(steps));

            var stood = new FileInfo(run.FlowFile).Length;
            files.Forget();
            Write(records, Snapshot(steps.Put(Step(Name(7), FlowInstanceState.Running))), Name(7));

            costs.Add((files.WrittenTo("steps.jsonl"), files.WrittenTo("flow.json") - Digits(Through(run)), files.WrittenTo("step.json")));
            Assert.Equal(System.Text.Encoding.UTF8.GetByteCount(Lines(run)[^1]) + 1, files.WrittenTo("steps.jsonl"));

            // The facts that stand are read for what another command recorded: their schema first, and then they.
            Assert.Equal((0, 2 * stood), (files.ReadFrom("steps.jsonl"), files.ReadFrom("flow.json")));
        }

        Assert.Single(costs.Distinct());
    }

    /// <summary>
    /// A step told by a plan update once more writes that telling once - a line of the step's own log of its tellings - and
    /// its record, and the line of the run's log of its steps that changes it, name only how far that log reads: the same
    /// bytes, the numbers that say how far set aside, at ten tellings before it, at a thousand and at ten thousand, never every
    /// telling again at each write of its record. Read back, the log holds every telling up to where the record names. Red
    /// where the record holds the tellings themselves (<c>FlowRunRecords.StepRecordOf</c>), or the log is made whole again
    /// at each telling (<c>FlowRunRecords.KeepTheTellings</c>).
    /// </summary>
    [Fact]
    public void ATellingOfAStep_WritesItselfOnce_HoweverManyTheStepWasToldBefore()
    {
        var costs = new List<(long Told, long Own, long Line)>();

        foreach (var held in new[] { 10, 1_000, 10_000 })
        {
            using var temp = new TempDirectory();
            var run = Run(temp);
            var files = new CountedFiles(new HarnessFactory().FileSystem);
            var told = Enumerable.Range(0, held + 1).Select(_ => new FlowStepToldLine(FlowUpdateIds.Of(1), At, FlowStepTold.ByMessage)).ToArray();
            var steps = Steps(Enumerable.Range(1, 9).Select(n => (Name(n), FlowInstanceState.NotStarted)));

            using var records = Session(run, files);
            Write(records, Snapshot(steps));
            Write(records, Snapshot(steps.Put(Step(Name(7), FlowInstanceState.Running) with { Told = told[..held] })), Name(7));

            files.Forget();
            Write(records, Snapshot(steps.Put(Step(Name(7), FlowInstanceState.Running) with { Told = told })), Name(7));

            var record = Store().ReadFlow(run)!.Steps.Single(step => step.Instance == Name(7));
            var kept = record.ToldKept!;
            var digits = Digits(kept.Lines) + Digits(kept.Bytes);
            costs.Add((files.WrittenTo(OrchestratorLayout.StepToldFileName), files.WrittenTo(OrchestratorLayout.StepRecordFileName) - digits, files.WrittenTo("steps.jsonl") - digits));

            // The one line added is all the log was written, and the record names every line, which reads back whole.
            Assert.Equal(System.Text.Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(told[^1], JsonStateFile.LineOptions)) + 1, files.WrittenTo(OrchestratorLayout.StepToldFileName));
            Assert.Equal(held + 1, kept.Lines);
            Assert.Null(record.Told);
            Assert.Equal(held + 1, Store().ReadStepTold(run, record, OrchestrationKit.Spelt).Told.Count);
        }

        Assert.Single(costs.Distinct());
    }

    /// <summary>
    /// A step's record an earlier build wrote, its tellings inside it, is read with them for ever, and the session that
    /// writes it next makes its log whole of every line it holds: the record then names the log and holds no telling of its
    /// own. A record that names its log and holds tellings of its own does not read as one.
    /// </summary>
    [Fact]
    public void ARecordAnEarlierBuildKeptItsTellingsIn_IsReadWithThem_AndItsNextWriteMakesItsLogWhole()
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var earlier = new FlowStepTold(FlowUpdateIds.Of(1), ToldAt, FlowStepTold.ByMessage);
        var later = new FlowStepTold(FlowUpdateIds.Of(2), ToldAt, FlowStepTold.InAPrompt);
        var written = FlowRunRecords.StepRecordOf(Step(Name(1), FlowInstanceState.Running), OrchestrationKit.Spelt) with { Told = [earlier] };

        var (lines, told) = Store().ReadStepTold(run, written, OrchestrationKit.Spelt);
        Assert.Equal([earlier.Line()], lines);
        Assert.Equal([earlier], told);
        Assert.Equal("it names its log of tellings and holds tellings of its own", (written with { ToldKept = new FlowStepToldKept(1, 1) }).Problem());

        using var records = Session(run);
        var steps = Steps((Name(1), FlowInstanceState.Running));
        Write(records, Snapshot(steps));
        Write(records, Snapshot(steps.Put(Step(Name(1), FlowInstanceState.Running) with { Told = [earlier.Line(), later.Line()] })), Name(1));

        var record = Store().ReadFlow(run)!.Steps.Single(step => step.Instance == Name(1));
        Assert.Null(record.Told);
        Assert.Equal(2, record.ToldKept!.Lines);
        Assert.Equal([earlier, later], Store().ReadStepTold(run, record, OrchestrationKit.Spelt).Told);
    }

    /// <summary>
    /// A line of a step's log of tellings past where its record names - one a crash between the log's write and the record's
    /// left - is none of the step's tellings, and the next write of the log cuts it before it appends.
    /// </summary>
    [Fact]
    public void ALinePastWhereAStepsRecordNamesItsTellings_IsNoneOfThem_AndTheNextWriteCutsIt()
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var first = new FlowStepTold(FlowUpdateIds.Of(1), ToldAt, FlowStepTold.ByMessage);
        var stray = new FlowStepTold(FlowUpdateIds.Of(2), ToldAt, FlowStepTold.ByMessage);
        var next = new FlowStepTold(FlowUpdateIds.Of(3), ToldAt, FlowStepTold.InAPrompt);

        using var records = Session(run);
        var steps = Steps((Name(1), FlowInstanceState.Running));
        Write(records, Snapshot(steps));
        Write(records, Snapshot(steps.Put(Step(Name(1), FlowInstanceState.Running) with { Told = [first.Line()] })), Name(1));

        var told = Path.Combine(run.InstanceDirectory(new HarnessFactory().FileSystem, Name(1), null), OrchestratorLayout.StepToldFileName);
        File.AppendAllText(told, JsonSerializer.Serialize(stray.Line(), JsonStateFile.LineOptions) + "\n");

        Assert.Equal([first], Store().ReadStepTold(run, Store().ReadFlow(run)!.Steps.Single(), OrchestrationKit.Spelt).Told);

        Write(records, Snapshot(steps.Put(Step(Name(1), FlowInstanceState.Running) with { Told = [first.Line(), next.Line()] })), Name(1));

        Assert.Equal([first, next], Store().ReadStepTold(run, Store().ReadFlow(run)!.Steps.Single(), OrchestrationKit.Spelt).Told);
        Assert.Equal(2, File.ReadAllLines(told).Length);
    }

    /// <summary>
    /// A step's log of tellings removed, or cut short, under the session that writes it is refused (13) as the step is told
    /// again, in the words a resume refuses it in - never a file failure - and a log removed is never made again in its
    /// place: nothing is created. Red where the write opens the log where its record says it ends whatever stands there
    /// (<c>FlowRunRecords.KeepTheTellings</c>).
    /// </summary>
    /// <param name="removed">Whether the log is removed; else it is cut short.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AStepsLogOfTellingsRemovedOrCutUnderItsSession_IsRefusedAsTheStepIsToldAgain_NothingMade(bool removed)
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var first = new FlowStepTold(FlowUpdateIds.Of(1), ToldAt, FlowStepTold.ByMessage);
        var next = new FlowStepTold(FlowUpdateIds.Of(2), ToldAt, FlowStepTold.InAPrompt);

        using var records = Session(run);
        var steps = Steps((Name(1), FlowInstanceState.Running));
        Write(records, Snapshot(steps));
        Write(records, Snapshot(steps.Put(Step(Name(1), FlowInstanceState.Running) with { Told = [first.Line()] })), Name(1));

        var directory = run.InstanceDirectory(new HarnessFactory().FileSystem, Name(1), null);
        var told = Path.Combine(directory, OrchestratorLayout.StepToldFileName);
        var bytes = new FileInfo(told).Length;

        if (removed)
        {
            File.Delete(told);
        }
        else
        {
            File.WriteAllText(told, "{");
        }

        var refused = Assert.Throws<HarnessException>(() => Write(records, Snapshot(steps.Put(Step(Name(1), FlowInstanceState.Running) with { Told = [first.Line(), next.Line()] })), Name(1)));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal($"'{told}' does not read as the tellings of step '{Name(1)}': {(removed ? $"it is not there, and the step's record names {bytes} byte(s) of it" : $"it does not hold the {bytes} byte(s) the step's record names")}; nothing was changed, and a telling is never guessed at", refused.Message);
        if (removed)
        {
            Assert.Empty(Directory.EnumerateFiles(directory, OrchestratorLayout.StepToldFileName + "*"));
        }
        else
        {
            Assert.Equal("{", File.ReadAllText(told));
        }
    }

    /// <summary>
    /// A step's log of tellings removed under the session refuses a change that would also write the step's output, or its
    /// handoff, with nothing of the change written: the log is looked at and cut before any file of the change is, so the
    /// refusal's "nothing was changed" holds. Red where the step's output or handoff is written before its log of tellings is
    /// opened (FlowRunRecords.WriteStepFiles, ToldLogOf).
    /// </summary>
    /// <param name="writes">What else the change writes: the step's <c>output</c>, or its <c>handoff</c>.</param>
    [Theory]
    [InlineData("output")]
    [InlineData("handoff")]
    public void AStepsLogOfTellingsRemovedUnderItsSession_RefusesAChangeThatAlsoWritesItsOutputOrHandoff_NothingOfItWritten(string writes)
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var first = new FlowStepTold(FlowUpdateIds.Of(1), ToldAt, FlowStepTold.ByMessage);
        var next = new FlowStepTold(FlowUpdateIds.Of(2), ToldAt, FlowStepTold.InAPrompt);

        using var records = Session(run);
        var steps = Steps((Name(1), FlowInstanceState.Running));
        Write(records, Snapshot(steps));
        Write(records, Snapshot(steps.Put(Step(Name(1), FlowInstanceState.Running) with { Told = [first.Line()] })), Name(1));

        var directory = run.InstanceDirectory(new HarnessFactory().FileSystem, Name(1), null);
        var told = Path.Combine(directory, OrchestratorLayout.StepToldFileName);
        var record = File.ReadAllText(Path.Combine(directory, OrchestratorLayout.StepRecordFileName));
        File.Delete(told);

        var changed = Step(Name(1), FlowInstanceState.Running) with { Told = [first.Line(), next.Line()] };
        var (kind, snapshot) = writes == "output"
            ? (FlowChangeKind.Step, Snapshot(steps.Put(changed with { Output = new JsonObject { ["said"] = "done" } })))
            : (FlowChangeKind.Handoff, Snapshot(steps.Put(changed with { Handoff = new FlowHandoff("carry on from here", "the reviewer") })));

        var refused = Assert.Throws<HarnessException>(() => ((IFlowRecords)records).Write(kind, snapshot, Name(1)));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal(
            [OrchestratorLayout.StepRecordFileName],
            Directory.EnumerateFiles(directory).Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal));
        Assert.Equal(record, File.ReadAllText(Path.Combine(directory, OrchestratorLayout.StepRecordFileName)));
    }

    /// <summary>
    /// A pause turning every class's word, and a plan update's hold over every step outside what it covers, over steps that
    /// each wait on a dependency of their own, are said once each way - one entry of the line's <c>waits</c> for each class and
    /// one for the hold, as they hold and as they are lifted - and no step's record: the same bytes at ten steps, at a thousand
    /// and at ten thousand.
    /// </summary>
    [Fact]
    public void AClassesWordAndAnUpdatesHold_OverStepsThatWaitOnTheirOwn_AreOneEntryEachWay_HoweverManyStepsTheyHold()
    {
        var costs = new List<(long Held, long Lifted)>();
        var hold = new FlowWaitHold("s00000", null, FlowWaits.Hold("plan"));

        foreach (var held in new[] { 10, 1_000, 10_000 })
        {
            using var temp = new TempDirectory();
            var run = Run(temp);
            var files = new CountedFiles(new HarnessFactory().FileSystem);
            var steps = RecordEntries<FlowSnapshotStep>.Over(Enumerable.Range(1, held).Select(n => Step(Name(n), FlowInstanceState.NotStarted) with { WaitsOn = [Name(n - 1)] }));
            var standing = FlowWaitsStanding.None;

            using var records = Session(run, files);
            Write(records, Snapshot(steps));

            files.Forget();
            standing = standing.At(At, new FlowClassHolds(false, true, false, false, false), hold);
            Write(records, Snapshot(steps) with { Waits = standing });
            var holding = files.WrittenTo("steps.jsonl");

            Assert.Equal(["at", "waits"], Members(Lines(run)[^1]));
            Assert.Equal(4, JsonNode.Parse(Lines(run)[^1])!["waits"]!.AsArray().Count);

            files.Forget();
            standing = standing.At(At, new FlowClassHolds(false, false, true, false, false), null);
            Write(records, Snapshot(steps) with { Waits = standing });

            Assert.Equal(["at", "waits"], Members(Lines(run)[^1]));
            Assert.Equal(4, JsonNode.Parse(Lines(run)[^1])!["waits"]!.AsArray().Count);
            costs.Add((holding, files.WrittenTo("steps.jsonl")));
            Assert.Equal(0, files.WrittenTo("step.json"));
        }

        Assert.Single(costs.Distinct());
    }

    /// <summary>
    /// What the steps the admission walk did not decide wait on - their queue's word, a claim past the step that opened it
    /// again, the quiet - is one entry each way however many steps stand in the queue: a turn of it writes the same bytes over
    /// 10 steps as over 10,000, touches no step's record, and is read back in each step's words by its place.
    /// </summary>
    [Fact]
    public void AQueuesWordAndTheQuiet_OverTheStepsTheWalkDidNotDecide_AreOneEntryEachWay_HoweverManyStepsTheyHold()
    {
        var costs = new List<(long Word, long Reopened, long Quiet)>();

        foreach (var held in new[] { 10, 1_000, 10_000 })
        {
            using var temp = new TempDirectory();
            var run = Run(temp);
            var files = new CountedFiles(new HarnessFactory().FileSystem);
            var steps = RecordEntries<FlowSnapshotStep>.Over(Enumerable.Range(1, held).Select(n => Step(Name(n), FlowInstanceState.NotStarted) with { WaitsOn = [], Queue = 1 }));
            var standing = FlowWaitsStanding.None;

            using var records = Session(run, files);
            Write(records, Snapshot(steps));

            // Nothing said of the queue yet: each step waits on a claim.
            Assert.All(Store().ReadFlow(run)!.Steps, step => Assert.Equal([FlowWaits.Claim], step.WaitsOn));

            long Turn(Func<FlowWaitsStanding, FlowWaitsStanding> walked)
            {
                files.Forget();
                standing = walked(standing);
                Write(records, Snapshot(steps) with { Waits = standing });

                Assert.Equal(["at", "waits"], Members(Lines(run)[^1]));
                Assert.Single(JsonNode.Parse(Lines(run)[^1])!["waits"]!.AsArray());
                Assert.Equal(0, files.WrittenTo("step.json"));
                return files.WrittenTo("steps.jsonl");
            }

            var word = Turn(waits => waits.Walked(At, [(1, "open agents", null)], false, null));
            Assert.All(Store().ReadFlow(run)!.Steps, step => Assert.Equal(["open agents"], step.WaitsOn));

            var reopened = Turn(waits => waits.Walked(At, [(1, "open agents", Name(5))], false, null));
            Assert.Equal(
                [.. Enumerable.Repeat("open agents", 5), .. Enumerable.Repeat(FlowWaits.Claim, held - 5)],
                Store().ReadFlow(run)!.Steps.Select(step => step.WaitsOn.Single()));

            var quiet = Turn(waits => waits.Walked(At, [(1, "open agents", Name(5))], false, Name(3)));
            Assert.Equal(
                [.. Enumerable.Repeat("open agents", 2), .. Enumerable.Repeat(FlowWaits.Quiet, held - 2)],
                Store().ReadFlow(run)!.Steps.Select(step => step.WaitsOn.Single()));
            Assert.Equal(Said(records.FlowOf(Snapshot(steps) with { Waits = standing })), Read(run));
            costs.Add((word, reopened, quiet));
        }

        Assert.Single(costs.Distinct());
    }

    /// <summary>
    /// A step in a queue that waited across a turn of its queue's word up to another step, which the run then took back - as
    /// a session that takes the run up takes back what a stop left, and draws it again under its id, or not at all - is told
    /// the part of its wait that turn held by where the step taken back stood: by the engine as it settles the step's wait at
    /// its start, and by a reader of the records before it, alike - never by the step drawn under that id after (here one a
    /// plan update raised, which stands before it), nor as one the run holds none of. The take-back is said once in the
    /// records, as a turn, where the step stood with it.
    /// </summary>
    /// <param name="drawnAgain">Whether the session draws the step taken back again under its id.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AStepTakenBack_IsReadByWhereItStood_ByEveryTurnBeforeItThatNamedIt_OnBothSides(bool drawnAgain)
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var opened = new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
        var (waiting, takenBack) = (Name(1), Name(2));
        var measure = new FlowStepMeasure(ReadyAt: opened).Waiting([FlowWaits.Claim], opened);
        var first = Step(waiting, FlowInstanceState.NotStarted) with { WaitsOn = [], Queue = 1, Measure = measure };
        var gone = Step(takenBack, FlowInstanceState.NotStarted) with { WaitsOn = [], Queue = 1 };

        // The first session: both wait in queue 1, then its word holds the steps up to the one taken back after.
        var turned = FlowWaitsStanding.None.Walked(opened.AddSeconds(10), [(1, "open agents", takenBack)], false, null);

        using (var records = Session(run))
        {
            Write(records, Snapshot(RecordEntries<FlowSnapshotStep>.Over([first, gone])) with { At = opened });
            Write(records, Snapshot(RecordEntries<FlowSnapshotStep>.Over([first, gone])) with { At = opened.AddSeconds(10), Waits = turned }, waiting);
        }

        // The next session takes the run up as its records say it, takes the step back, then its queue's word turns.
        var standing = Store().ReadFlowAsWritten(run).Waits
            .TookBack(opened.AddSeconds(20), takenBack, FlowAdmissionOrder.Of(gone), 1)
            .Walked(opened.AddSeconds(30), [(1, "room", null)], false, null);
        var held = first with { Recorded = 0 };
        var steps = RecordEntries<FlowSnapshotStep>.Over(drawnAgain ? [held, gone with { RaisedByUpdate = "u1", Queue = 1 }] : [held]);
        var now = Snapshot(steps) with { At = opened.AddSeconds(30), Waits = standing };

        using (var records = Session(run))
        {
            Write(records, now);
            Assert.Equal(Said(records.FlowOf(now)), Read(run));
        }

        Assert.Contains(
            """{"tookBack":"s00002","place":0,"made":1,"at":"2026-12-12 12:00:20.000"}""",
            JsonNode.Parse(Lines(run)[^1])!["waits"]!.AsArray().Select(entry => entry!.ToJsonString()));

        // A reader before the step starts, and the engine as it starts, split the turn's part alike: the step stood before
        // the one taken back, so the queue's word held it.
        var read = Store().ReadFlow(run)!.Steps.Single(step => step.Instance == waiting).Measure!;
        var against = FlowAdmissionOrder.Among([.. steps.Select(step => (step.Instance, FlowAdmissionOrder.Of(step)))]);
        var started = standing.Settled(
            measure,
            FlowWaitClass.Ordinary,
            _ => false,
            [],
            opened.AddSeconds(40),
            new FlowLooseStep(1, other => against(waiting, other), FlowAdmissionOrder.Of(held), held.Recorded, held.Instance));

        Assert.Equal(
            ("a claim 10, open agents 20", "room", opened.AddSeconds(30), "a claim 10, open agents 20, room 10"),
            (Waited(read), string.Join(", ", read.WaitingOn!), read.WaitingSince, Waited(started)));
    }

    /// <summary>
    /// A session that takes a run up, takes back a step a turn of a queue's word named, draws it again and opens the queue
    /// at it again with the same word says that turn in its first write, after the take-back: the turn names the step drawn
    /// again, which stands elsewhere in admission's order than the one taken back did (here before the step that waits,
    /// for a plan update raised it), so a reader of the records tells the step that waits as the engine does - a claim, past
    /// the step the queue's word holds up to - never the queue's word, as the turn before the take-back would hold it. Red
    /// where a session's first write passes over a turn whose word and step's id stand as the log has them, the step taken
    /// back since.
    /// </summary>
    [Fact]
    public void ATurnNamingAStepDrawnAgain_IsSaidInTheSessionsFirstWrite_AndReadAsTheEngineTellsIt()
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var opened = new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
        var (waiting, takenBack) = (Name(1), Name(2));
        var first = Step(waiting, FlowInstanceState.NotStarted) with { WaitsOn = [], Queue = 1 };
        var gone = Step(takenBack, FlowInstanceState.NotStarted) with { WaitsOn = [], Queue = 1 };

        using (var records = Session(run))
        {
            Write(records, Snapshot(RecordEntries<FlowSnapshotStep>.Over([first, gone])) with { At = opened });
            Write(records, Snapshot(RecordEntries<FlowSnapshotStep>.Over([first, gone])) with { At = opened.AddSeconds(10), Waits = FlowWaitsStanding.None.Walked(opened.AddSeconds(10), [(1, "open agents", takenBack)], false, null) }, waiting);
        }

        Assert.Equal(["open agents", "open agents"], Store().ReadFlow(run)!.Steps.Select(step => step.WaitsOn.Single()));

        // The next session takes the step back, draws it again, and its walk opens the queue at it again, with the same word.
        var standing = Store().ReadFlowAsWritten(run).Waits
            .TookBack(opened.AddSeconds(20), takenBack, FlowAdmissionOrder.Of(gone), 1)
            .Walked(opened.AddSeconds(30), [(1, "open agents", takenBack)], false, null);
        var now = Snapshot(RecordEntries<FlowSnapshotStep>.Over([first with { Recorded = 0 }, gone with { RaisedByUpdate = "u1", Queue = 1 }])) with { At = opened.AddSeconds(30), Waits = standing };

        using (var records = Session(run))
        {
            Write(records, now);
            Assert.Equal(Said(records.FlowOf(now)), Read(run));
        }

        Assert.Equal(
            [
                """{"tookBack":"s00002","place":0,"made":1,"at":"2026-12-12 12:00:20.000"}""",
                """{"queue":1,"on":["open agents"],"from":"s00002"}""",
            ],
            JsonNode.Parse(Lines(run)[^1])!["waits"]!.AsArray().Select(entry => entry!.ToJsonString()));
        Assert.Equal([FlowWaits.Claim], Store().ReadFlow(run)!.Steps.Single(step => step.Instance == waiting).WaitsOn);
    }

    /// <summary>What a measure waited, by cause, to the microsecond.</summary>
    private static string Waited(FlowStepMeasure measure)
        => string.Join(", ", measure.Waited!.Select(wait => string.Create(CultureInfo.InvariantCulture, $"{wait.Cause} {Math.Round(wait.Seconds, 6)}")));

    /// <summary>What a whole run writes of its state grows as its steps do: each step begun and ended writes as many bytes in a run of many as in one of few.</summary>
    /// <param name="file">The file, its name.</param>
    [Theory]
    [InlineData("steps.jsonl")]
    [InlineData("flow.json")]
    public void WhatAWholeRunWritesOfItsState_GrowsEvenlyWithItsSteps(string file)
        => LinearWork.Grows(
            size =>
            {
                using var temp = new TempDirectory();
                var run = Run(temp);
                var files = new CountedFiles(new HarnessFactory().FileSystem);
                var steps = Steps(Enumerable.Range(1, size).Select(n => (Name(n), FlowInstanceState.NotStarted)));
                var digits = 0L;

                using var records = Session(run, files);
                Told(null);

                for (var n = 1; n <= size; n++)
                {
                    foreach (var state in new[] { FlowInstanceState.Running, FlowInstanceState.Done })
                    {
                        steps = steps.Put(Step(Name(n), state));
                        Told(Name(n));
                    }
                }

                // Each write of the facts says how long the log is, and a longer log takes a digit more to say.
                return files.WrittenTo(file) - (file == "flow.json" ? digits : 0);

                void Told(string? instance)
                {
                    Write(records, Snapshot(steps), instance);
                    digits += Digits(Through(run));
                }
            },
            40,
            file);

    /// <summary>
    /// A write that failed leaves the run as it stood - or, where its facts reached the disk though it was told they had not,
    /// as it was to be - and the session's next write says what it left unsaid beside its own change, whatever the failed one
    /// left after the run's own lines.
    /// </summary>
    /// <param name="moment">Where the write fails.</param>
    /// <param name="stands">Whether the change is the run's all the same.</param>
    [Theory]
    [InlineData(nameof(Moment.BeforeTheLine), false)]
    [InlineData(nameof(Moment.InTheLine), false)]
    [InlineData(nameof(Moment.AfterTheLine), false)]
    [InlineData(nameof(Moment.BeforeTheFacts), false)]
    [InlineData(nameof(Moment.AfterTheFacts), true)]
    [InlineData(nameof(Moment.AtThePlan), true)]
    [InlineData(nameof(Moment.AtTheStatus), true)]
    public void WhatAFailedWriteLeftUnsaid_TheSessionsNextWriteSays(string moment, bool stands)
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var files = new Steered(new HarnessFactory().FileSystem);
        var (before, failed, next) = ThreeStates();

        using var records = Session(run, files);
        Write(records, before);
        files.Fails = Enum.Parse<Moment>(moment);

        Assert.Equal("the disk is full", Assert.Throws<IOException>(() => WriteAndEndThePass(records, failed, "two")).Message);
        Assert.Equal(Said(records.FlowOf(stands ? failed : before)), Read(run));

        files.Fails = null;
        Write(records, next, "three");

        Assert.Equal(Said(records.FlowOf(next)), Read(run));
        Assert.Equal(Owed(stands), Put(Lines(run)[^1]));
        Assert.Equal(stands ? 3 : 2, Lines(run).Length);
        _ = Through(run);
    }

    /// <summary>
    /// A process that ends at any moment of a change - before the line, in the middle of it, after it, before the facts that
    /// name it or after them - leaves the run as it stood before the change or after it, and never between: no reader looks past
    /// the run's own lines, and the next session's first write cuts whatever stands there, so the log is the run's whole again.
    /// </summary>
    /// <param name="moment">Where the process ends.</param>
    /// <param name="stands">Whether the change is the run's.</param>
    [Theory]
    [InlineData(nameof(Moment.BeforeTheLine), false)]
    [InlineData(nameof(Moment.InTheLine), false)]
    [InlineData(nameof(Moment.AfterTheLine), false)]
    [InlineData(nameof(Moment.BeforeTheFacts), false)]
    [InlineData(nameof(Moment.AfterTheFacts), true)]
    [InlineData(nameof(Moment.AtThePlan), true)]
    [InlineData(nameof(Moment.AtTheStatus), true)]
    public void AProcessThatEndsAtAnyMomentOfAChange_LeavesTheRunBeforeItOrAfterIt(string moment, bool stands)
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var files = new Steered(new HarnessFactory().FileSystem);
        var (before, cut, next) = ThreeStates();
        string expected;

        using (var records = Session(run, files))
        {
            Write(records, before);
            files.Fails = Enum.Parse<Moment>(moment);
            _ = Assert.Throws<IOException>(() => WriteAndEndThePass(records, cut, "two"));
            expected = Said(records.FlowOf(stands ? cut : before));
        }

        Assert.Equal(expected, Read(run));

        using (var records = Session(run))
        {
            Write(records, next, "three");
            Assert.Equal(Said(records.FlowOf(next)), Read(run));
        }

        Assert.Equal(Owed(stands), Put(Lines(run)[^1]));
        Assert.Equal(stands ? 3 : 2, Lines(run).Length);
        _ = Through(run);
    }

    /// <summary>
    /// The line a change says of the run's steps is on the disk before the facts that name it take the place of those that
    /// stood: after a power loss the facts never name bytes the disk does not hold.
    /// </summary>
    [Fact]
    public void TheLineIsOnTheDisk_BeforeTheFactsNameIt()
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var files = new Steered(new HarnessFactory().FileSystem);
        var (before, after, _) = ThreeStates();

        using var records = Session(run, files);
        Write(records, before);
        files.Seen.Clear();
        Write(records, after, "two");

        Assert.Equal(["the line, on the disk", "the facts"], files.Seen);
    }

    /// <summary>
    /// A reader reads one state of the run whole while its session writes: each read beside two hundred changes is one of the
    /// states written, and never an earlier one than the read before it.
    /// </summary>
    [Fact]
    public async Task AReaderBesideASession_ReadsOneOfTheStatesWritten()
    {
        using var temp = new TempDirectory();
        var cancel = TestContext.Current.CancellationToken;
        var run = Run(temp);
        var written = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        var names = Enumerable.Range(1, 5).Select(Name).ToList();
        var steps = Steps(names.Select(name => (name, FlowInstanceState.Running)));

        using var records = Session(run);
        Told(null, 0);

        using var done = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var reading = Task.Run(
            () =>
            {
                var last = 0;
                var reads = 0;

                do
                {
                    var read = Read(run);
                    Assert.True(written.TryGetValue(read, out var number), $"no state written reads as\n{read}");
                    Assert.True(number >= last, $"change {number} was read after change {last}");
                    (last, reads) = (number, reads + 1);
                }
                while (!done.IsCancellationRequested);

                return reads;
            },
            cancel);

        for (var change = 1; change <= 200; change++)
        {
            var name = names[change % names.Count];
            steps = steps.Put(Step(name, FlowInstanceState.Running) with { Attempt = change + 1 });
            Told(name, change);
        }

        await done.CancelAsync();

        Assert.True(await reading > 0);
        Assert.Equal((200, 201), (written[Read(run)], Lines(run).Length));

        // Said to have been written before it is, for a reader may read it the moment its facts stand.
        void Told(string? instance, int change)
        {
            Assert.True(written.TryAdd(Said(records.FlowOf(Snapshot(steps))), change));
            Write(records, Snapshot(steps), instance);
        }
    }

    /// <summary>
    /// A session's write over facts that do not read, or are gone, stands, and loses no step: how much of the log is the run's
    /// the session knows, for it wrote it. Facts that do not read are said.
    /// </summary>
    /// <param name="gone">Whether the facts are gone; else a later release's.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASessionsWriteOverFactsThatDoNotRead_LosesNoStep(bool gone)
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var warned = new List<string>();
        var (before, after, _) = ThreeStates();

        using var records = Session(run, warned: warned.Add);
        Write(records, before);
        Spoil(run, gone);
        Write(records, after, "two");

        Assert.Equal(Said(records.FlowOf(after)), Read(run));
        Assert.Equal(2, Lines(run).Length);
        _ = Through(run);

        if (gone)
        {
            Assert.Empty(warned);
            return;
        }

        Assert.Equal(
            $"'{run.FlowFile}' was written as the session holds the run's state, for it does not read as one: its schema is 3, and this build reads 1 and 2; a request another command closed or took back there since the session last wrote it is not kept",
            Assert.Single(warned));
    }

    /// <summary>
    /// A session's first write over facts that do not read is refused, and nothing is written: it could not tell how much of
    /// the log is the run's, and would write over what it cannot read.
    /// </summary>
    [Fact]
    public void ASessionsFirstWrite_OverFactsThatDoNotRead_IsRefused()
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var (before, after, _) = ThreeStates();

        using (var records = Session(run))
        {
            Write(records, before);
        }

        Spoil(run, gone: false);
        var (facts, log) = (File.ReadAllText(run.FlowFile), File.ReadAllText(run.StepsFile));

        using (var records = Session(run))
        {
            Assert.Equal((HarnessExit.Refused, LaterSchema(run)), Refusal(() => Write(records, after)));
        }

        Assert.Equal((facts, log), (File.ReadAllText(run.FlowFile), File.ReadAllText(run.StepsFile)));
    }

    /// <summary>
    /// A state of a later schema is refused by its number, whatever else it holds that this build does not know, by a reader of
    /// the facts and by one of the whole alike.
    /// </summary>
    [Fact]
    public void AStateOfALaterSchema_IsRefusedByItsNumber()
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        File.WriteAllText(run.FlowFile, """{"schema": 3, "run": "r1", "kept": "otherwise"}""");

        Assert.Equal((HarnessExit.Refused, LaterSchema(run)), Refusal(() => Store().ReadFlowState(run)));
        Assert.Equal((HarnessExit.Refused, LaterSchema(run)), Refusal(() => Store().ReadFlow(run)));
    }

    /// <summary>
    /// A log that does not hold what the run's facts say is the run's is refused by a reader of the steps, and by the first
    /// write of a session, in words that say what became of it - the two files left as they stood, and a log that is gone
    /// never begun anew; the facts read as they are, for what names no step of the run is no more kept from it.
    /// </summary>
    /// <param name="spoilt">What became of the log.</param>
    /// <param name="said">The refusal.</param>
    [Theory]
    [InlineData("gone", "'{log}', the log of the run's steps, is not there, and the run's state names it.")]
    [InlineData("cut", "'{log}', the log of the run's steps, holds {first} bytes, and the run's state says {whole} are its own: something cut it.")]
    [InlineData("ends in a line", "No line of '{log}', the log of the run's steps, ends at byte {less}, where the run's state says its own end: something other than its engine wrote it.")]
    public void ALogThatHoldsNotWhatTheFactsName_IsRefused(string spoilt, string said)
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var lines = TwoLines(run);
        var whole = Through(run);

        switch (spoilt)
        {
            case "gone":
                File.Delete(run.StepsFile);
                break;
            case "cut":
                File.WriteAllText(run.StepsFile, lines[0] + "\n");
                break;
            default:
                Named(run, whole - 1);
                break;
        }

        var refused = (HarnessExit.Refused, said
            .Replace("{log}", run.StepsFile, StringComparison.Ordinal)
            .Replace("{first}", (lines[0].Length + 1).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{whole}", whole.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{less}", (whole - 1).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));
        var stood = Files(run);

        Assert.Equal(refused, Refusal(() => Store().ReadFlow(run)));
        Assert.Equal("r1", Store().ReadFlowState(run)!.Run);

        // A state that does not read, marked as every one is: a reader that goes on without it tells it by that alone.
        var marked = Assert.Throws<HarnessException>(() => Store().ReadFlow(run));
        Assert.True(marked.Unreadable);
        Assert.Equal(marked.Message, marked.Cause);

        using (var records = Session(run))
        {
            Assert.Equal(refused, Refusal(() => Write(records, ThreeStates().Third, "three")));
        }

        Assert.Equal(stood, Files(run));
    }

    /// <summary>
    /// A log the facts name that is deleted between the look for it and its read is refused as one the look found gone, in
    /// the same words, the facts left as they stood: told by what the read's opening found. Red where the read answers its
    /// not-there as a log that holds nothing - a record of null, refused in other words.
    /// </summary>
    [Fact]
    public void ALogDeletedBetweenTheLookAndTheRead_IsRefusedAsGone()
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        _ = TwoLines(run);
        var facts = File.ReadAllText(run.FlowFile);
        var files = new GoneAsRead(new HarnessFactory().FileSystem);

        Assert.Equal(
            (HarnessExit.Refused, $"'{run.StepsFile}', the log of the run's steps, is not there, and the run's state names it."),
            Refusal(() => Store(files).ReadFlow(run)));
        Assert.True(files.Gone, "the log was not read past the look");
        Assert.Equal((facts, (string?)null), Files(run));
    }

    /// <summary>
    /// A log the facts name that goes between any look a writer takes at it and its opening is refused by the session's first
    /// write as one gone, in the words a reader's refusal says it in, nothing made in its place: the opening decides it, never
    /// a look before it. Red where the writer's own look is what says the log is gone, and the opening's word for it is read as
    /// a log cut (FlowStepsLog.Opened, LogCutException.Missing).
    /// </summary>
    [Fact]
    public void ALogGoneBetweenAWritersLookAndItsOpening_IsRefusedAsGone_NothingMade()
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        _ = TwoLines(run);
        File.Delete(run.StepsFile);
        var claims = Directory.EnumerateFiles(Path.GetDirectoryName(run.StepsFile)!).Order(StringComparer.Ordinal).ToList();
        var stood = Files(run);

        using (var records = Session(run, new StillSeen(new HarnessFactory().FileSystem)))
        {
            Assert.Equal(
                (HarnessExit.Refused, $"'{run.StepsFile}', the log of the run's steps, is not there, and the run's state names it."),
                Refusal(() => Write(records, ThreeStates().Third, "three")));
        }

        Assert.Equal(stood, Files(run));
        Assert.Equal(claims, Directory.EnumerateFiles(Path.GetDirectoryName(run.StepsFile)!).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A log something cut under the session that holds it open takes no line more: the session's next write is refused in the
    /// words a reader's is, and the two files are left as they stood.
    /// </summary>
    [Fact]
    public void ALogCutUnderItsSession_TakesNoLineMore()
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var files = new Steered(new HarnessFactory().FileSystem);
        var (before, after, _) = ThreeStates();

        using var records = Session(run, files);
        Write(records, before);
        var whole = Through(run);
        files.Steps!.TruncateTo(10);
        var stood = Files(run);

        Assert.Equal(
            (HarnessExit.Refused, $"'{run.StepsFile}', the log of the run's steps, holds 10 bytes, and the run's state says {whole.ToString(CultureInfo.InvariantCulture)} are its own: something cut it."),
            Refusal(() => Write(records, after, "two")));
        Assert.Equal(stood, Files(run));
    }

    /// <summary>
    /// The log of a run's steps held by another program is waited for, each wait told, and the change is written once it is
    /// let go: at a session's first write, and where a resume writes the state it reconciled.
    /// </summary>
    /// <param name="session">Whether a session writes; else a resume, the state whole.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALogAnotherProgramHolds_IsWaitedFor_AndTheChangeWritten(bool session)
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        _ = TwoLines(run);

        var harness = new HarnessFactory();
        var files = new EntryLogTests.HeldLog(harness.FileSystem, () => new AppendFileHeldException("another writer holds its claim.", new IOException("held")), run.StepsFile) { Refusals = 2 };

        if (session)
        {
            using var records = Session(run, files, output: harness.Output);
            Write(records, ThreeStates().Third, "three");
        }
        else
        {
            var state = Store().ReadFlow(run)!;
            _ = Store(files, harness.Output).WriteFlowOver(run, state with { Steps = [.. state.Steps.Select(step => step.Instance == "three" ? step with { State = "Running" } : step)] });
        }

        var waits = (harness.StandardOutput.ToString() + harness.StandardError).Split('\n').Where(line => line.Contains("to be opened for writing", StringComparison.Ordinal)).ToList();

        Assert.Equal((3, 2), (files.Openings, waits.Count));
        Assert.Contains($"waits for '{run.StepsFile}' to be opened for writing: another program holds it (another writer holds its claim)", waits[0], StringComparison.Ordinal);
        Assert.Equal((3, "three"), (Lines(run).Length, Assert.Single(Put(Lines(run)[^1]))));
        Assert.Equal("Running", Store().ReadFlow(run)!.Steps.Single(step => step.Instance == "three").State);
        _ = Through(run);
    }

    /// <summary>
    /// The wait for a program that holds the run's step log - a session's change, and a state written whole - is measured and
    /// told on the store's clock, as every wait of the store's is (<see cref="OrchestrationStore.Clock"/>): the change waits
    /// until that clock moves past each try's wait, each told, and is then written. Red where the step log waits on the
    /// system's clock.
    /// </summary>
    /// <param name="session">Whether a session's change waits; else a state written whole (<see cref="OrchestrationStore.WriteFlowOver"/>).</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AWaitForAProgramHoldingTheStepLog_IsToldOnTheStoresClock_UntilItLetsGo(bool session)
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        _ = TwoLines(run);

        var harness = new HarnessFactory();
        var files = new EntryLogTests.HeldLog(harness.FileSystem, () => new AppendFileHeldException("another writer holds its claim.", new IOException("held")), run.StepsFile) { Refusals = 2 };

        // The run's section, which nobody holds, is entered on the store's clock too: the clock holds the log's waits alone.
        var clock = EntryLogTests.HeldLog.ClockOfItsWaits(files.Refusals);
        var told = new ConcurrentQueue<string>();
        var output = Substitute.For<IHarnessOutput>();
        output.When(said => said.Info(Arg.Any<string>(), Arg.Any<string>())).Do(call => told.Enqueue($"{call.ArgAt<string>(0)}: {call.ArgAt<string>(1)}"));
        var store = new OrchestrationStore(files, output, clock);
        var state = Store().ReadFlow(run)!;

        var writing = Task.Run(
            () =>
            {
                if (session)
                {
                    using var records = new FlowRunRecords(files, store, run, FlowRunContext.Of("r1", Definition, Inputs, startedAt: At), new ManualClock(), null);
                    Write(records, ThreeStates().Third, "three");
                }
                else
                {
                    _ = store.WriteFlowOver(run, state with { Steps = [.. state.Steps.Select(step => step.Instance == "three" ? step with { State = "Running" } : step)] });
                }
            },
            TestContext.Current.CancellationToken);

        // Each of the two holds' waits passes on the store's clock alone.
        foreach (var _ in new[] { 1, 2 })
        {
            await clock.WaitingAsync().WaitAsync(ClockDrive.Within, TestContext.Current.CancellationToken);
            Assert.False(writing.IsCompleted);
            await clock.AdvanceAsync(DssHarness.Core.Waiting.Waits.SaidEvery);
        }

        await writing.WaitAsync(ClockDrive.Within, TestContext.Current.CancellationToken);

        var subject = $"'{run.StepsFile}' to be opened for writing: another program holds it (another writer holds its claim); tries again now";
        Assert.Equal(
            [$"{DssHarness.Core.Hosts.ToolPackage.Id}: waits for {subject}", $"{DssHarness.Core.Hosts.ToolPackage.Id}: has waited 5m00s for {subject}"],
            told.Where(line => line.Contains("to be opened for writing", StringComparison.Ordinal)));
        Assert.Equal((3, 3, "three"), (files.Openings, Lines(run).Length, Assert.Single(Put(Lines(run)[^1]))));
    }

    /// <summary>
    /// A run's state written inside a section entered with a stop of its own - whole, as a resume writes it, or as a session's
    /// change - takes that section's stop for its wait on a program that holds the file, and the stop ends the wait with the
    /// two files as they stood: never a put handed none, which would wait past the section's stop for as long as the holder
    /// held the file.
    /// </summary>
    /// <param name="whole">Whether the state is written whole (<see cref="OrchestrationStore.WriteFlowOver"/>); else as a session's change (<see cref="OrchestrationStore.WriteFlowChange"/>).</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARunsStateWrittenInsideASection_EndsItsWaitForAHolderByTheSectionsStop(bool whole)
    {
        using var temp = new TempDirectory();
        using var stop = new CancellationTokenSource();
        var run = Run(temp);
        _ = TwoLines(run);

        var harness = new HarnessFactory();
        var held = new StoppedWhileHeld(harness.FileSystem, nameof(IFileSystem.WriteAtomic), stop);
        var store = Store(held, harness.Output);
        var stood = Files(run);
        var state = Store().ReadFlow(run)!;

        _ = Assert.Throws<StoppedLeavingException>(() => store.Exclusively(run, () => whole ? Over() : Changed(), stop.Token));

        // The put of the run's facts was the one held, and the section's stop, handed to it, ended its wait.
        Assert.Equal((run.FlowFile, true), (held.Held, held.Stopped));
        Assert.Equal(stood, Files(run));

        int Over()
        {
            _ = store.WriteFlowOver(run, state with { Starting = true });
            return 0;
        }

        int Changed()
        {
            using var steps = store.FlowSteps(run);
            _ = store.WriteFlowChange(run, store.ReadFlowState(run)! with { Starting = true }, _ => null, steps, FlowInstanceTree.Of(state));
            return 0;
        }
    }

    /// <summary>
    /// A run of keys names in neither of its files an instance it does not hold: a line that says a redirect that resets one is
    /// refused, and one that puts a step of none - by a session's write, and by a state written whole - with the
    /// two files left as they stood. A log that names one all the same is refused by its reader.
    /// </summary>
    [Fact]
    public void AnInstanceTheRunDoesNotHold_IsNamedInNeitherFile()
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var store = Store();
        var keys = new FlowInstanceTree(keyed: true);
        var (one, stray) = (keys.Member(null, "one", 1), keys.Member(null, "stray", 1));
        var made = new FlowFile(1, "r1", "flow", "digest", Inputs, "Running", new FlowBudgetRecord(0, 0, 0), 0, [Of(one, "one")], [], At);
        var ids = FlowInstanceTree.Of(made);
        var owed = new List<FlowRedirectRecord> { new(one, "one", [stray]) { N = 1 } };
        var said = $"its redirects: it resets '{stray}', which names no instance its run holds";

        store.WriteFlow(run, made);
        var stood = Files(run);
        var facts = store.ReadFlowState(run)!;

        using (var steps = store.FlowSteps(run))
        {
            Assert.Equal(Unwritten(run.StepsFile, said), NotWritten(() => store.WriteFlowChange(run, facts, _ => FlowStepsLine.Of([], [], At, redirects: new FlowRedirectsTurn(Decided: owed)), steps, ids)));
            Assert.Equal(
                Unwritten(run.StepsFile, $"its steps hold one that is not a record: '{stray}' names no instance its run holds"),
                NotWritten(() => store.WriteFlowChange(run, facts, _ => FlowStepsLine.Of([], [Of(stray, "stray")], At), steps, ids)));
        }

        Assert.Equal(Unwritten(run.FlowFile, said), NotWritten(() => store.WriteFlow(run, made with { Redirects = owed })));
        Assert.Equal(stood, Files(run));

        using (var log = new FlowStepsLog(new HarnessFactory().FileSystem, run.StepsFile, null, TimeProvider.System))
        {
            _ = log.Write(
                facts.Log!.Through,
                _ => FlowStepsLine.Of([], [], At, redirects: new FlowRedirectsTurn(Decided: owed)),
                through => store.WriteFlowState(run, facts with { Log = facts.Log with { Through = through } }),
                TestContext.Current.CancellationToken);
        }

        var (exit, refused) = Refusal(() => store.ReadFlow(run));
        Assert.Equal(HarnessExit.Refused, exit);
        Assert.Contains($"'{run.StepsFile}'", refused, StringComparison.Ordinal);
        Assert.Contains(said, refused, StringComparison.Ordinal);

        FlowStepRecord Of(string id, string step)
            => new(id, step, false, "Running", 1, 1, [], []) { Parent = keys.LinkOf(id).Parent, Mark = keys.LinkOf(id).Mark };

        static string Unwritten(string file, string why) => $"Refusing to write '{file}', which would not read back: {why}.";

        static string NotWritten(Action write) => Assert.Throws<InvalidOperationException>(write).Message;
    }

    /// <summary>
    /// The question a step's attempt asks is the step's own record's alone: neither a line of the run's log of steps nor its
    /// state written whole says it - each refused naming the step, the files left as they stood - so no write of the run
    /// carries it past the one record that may. Red where either is not held to it (FlowStepRecord.AskingAmong, read by
    /// FlowFile.StepsProblem and FlowStepsLine.Problem).
    /// </summary>
    [Fact]
    public void TheQuestionAStepsAttemptAsks_IsSaidByNeitherTheRunsLogOfStepsNorItsState()
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var store = Store();
        var keys = new FlowInstanceTree(keyed: true);
        var think = keys.Member(null, "think", 1);
        var running = new FlowStepRecord(think, "think", false, "Running", 1, 1, [], []) { Parent = keys.LinkOf(think).Parent, Mark = keys.LinkOf(think).Mark };
        var asking = running with
        {
            Asking = new FlowQuestionEntry(
                "q1",
                "open",
                "ask",
                At,
                [],
                [new FlowQuestionOption("answer", "goes on with it", Text: true), new FlowQuestionOption("abort", "ends the run")],
                [],
                RaisedBy: new FlowQuestionRaisedBy("step", think, "watcher")),
        };
        var made = new FlowFile(1, "r1", "flow", "digest", Inputs, "Running", new FlowBudgetRecord(0, 0, 0), 0, [running], [], At);
        var ids = FlowInstanceTree.Of(made);
        var said = $"its steps hold '{think}' saying the question its attempt asks, which only the step's own record says";

        // The record itself may say it: the step's own file holds it.
        Assert.Null(asking.Problem());

        store.WriteFlow(run, made);
        var stood = Files(run);
        var facts = store.ReadFlowState(run)!;

        using (var steps = store.FlowSteps(run))
        {
            Assert.Equal(Unwritten(run.StepsFile, said), NotWritten(() => store.WriteFlowChange(run, facts, _ => FlowStepsLine.Of([], [asking], At), steps, ids)));
        }

        Assert.Equal(Unwritten(run.FlowFile, said), NotWritten(() => store.WriteFlow(run, made with { Steps = [asking] })));
        Assert.Equal(stood, Files(run));

        static string Unwritten(string file, string why) => $"Refusing to write '{file}', which would not read back: {why}.";

        static string NotWritten(Action write) => Assert.Throws<InvalidOperationException>(write).Message;
    }

    /// <summary>
    /// A machine's hold of a step is said alone only after the very record of the step the records last wrote: where the line
    /// of a hold said alone was not written - the disk full for that moment - the step's next hold, all that changed of it
    /// since the one before, puts the step whole, for the log's record of it counts neither, and a hold said alone after it
    /// would follow no record the log holds. The log reads back with both holds counted and the wait the first opened and the
    /// second closed. Red where a hold is said alone after the step said before it whether the records wrote that one or not
    /// (FlowRunRecords.HeldAlone): every reader then refuses the run's log.
    /// </summary>
    [Fact]
    public void AHoldAfterOneWhoseLineWasNotWritten_PutsItsStepWhole()
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var full = new IOException("There is not enough space on the disk.");
        var files = new WriteFailsOnce(new HarnessFactory().FileSystem, OrchestratorLayout.StepsFileName, "\"holds\":[", full);
        var before = Steps(("one", FlowInstanceState.Done), ("two", FlowInstanceState.NotStarted));
        var running = Step("two", FlowInstanceState.Running) with { Measure = new FlowStepMeasure(ReadyAt: At).Running(1, At) };
        var (first, held) = FlowStepHold.Of("two", running.Measure, 1, [FlowWaits.MachineQueue], [], At.AddSeconds(1));
        var heldOnce = running with { WaitsOn = [FlowWaits.MachineQueue], Measure = held, Hold = first, HeldOver = new(running) };
        var (second, letGo) = FlowStepHold.Of("two", held, 1, [], [], At.AddSeconds(4));
        var heldTwice = heldOnce with { WaitsOn = [], Measure = letGo, Hold = second, HeldOver = new(heldOnce) };

        using (var records = Session(run, files))
        {
            Write(records, Snapshot(before));
            Write(records, Snapshot(before.Put(running)), "two");

            Assert.Same(full, Assert.Throws<IOException>(() => Write(records, Snapshot(before.Put(heldOnce)), "two")));
            Write(records, Snapshot(before.Put(heldTwice)), "two");
        }

        // The step said before the second hold is alive to the last write, as the engine's snapshot keeps it.
        GC.KeepAlive(heldOnce);
        var lines = Lines(run);

        Assert.Equal(3, lines.Length);
        Assert.Equal(["two"], Put(lines[^1]));
        Assert.DoesNotContain("holds", Members(lines[^1]));

        var two = Store().ReadFlow(run)!.Steps.Single(step => step.Instance == "two").Measure!;

        Assert.Equal(2, two.Holds);
        Assert.Equal([new FlowStepWait(FlowWaits.MachineQueue, 3.0)], two.Waited);
    }

    /// <summary>
    /// A log the disk would not give fails the read as every record of the store does: what failed kept apart from what
    /// became of the command, and not marked as a state that does not read, for nothing was read of it.
    /// </summary>
    [Fact]
    public void ALogThatCannotBeRead_FailsTheRead_AndIsNoStateThatDoesNotRead()
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        _ = TwoLines(run);
        var (files, watch) = CodebaseGraphServiceTests.Watched.Over(new HarnessFactory().FileSystem);
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(IFileSystem.OpenRead) && arguments?[0] is string path && path == run.StepsFile)
            {
                throw new IOException("the disk is unreadable");
            }
        };

        var failed = Assert.Throws<HarnessException>(() => Store(files).ReadFlow(run));

        var cause = $"'{run.StepsFile}', the log of the run's steps, could not be read: the disk is unreadable.";
        Assert.Equal((HarnessExit.FileFailed, $"{cause} Nothing was changed.", cause, false), (failed.ExitCode, failed.Message, failed.Cause, failed.Unreadable));
    }

    /// <summary>
    /// A line of the run's own that is no change of its steps where it stands is refused by a reader of them, named by its
    /// number, and never repaired - a hold it says alone that is none - of no step, numbered or of an attempt below 1, held on
    /// no cause or on one that says nothing, closing a wait or a run below zero (FlowStepHold.Problem) - one of a step it holds
    /// twice, or one that follows no record of a step running its attempt and counting the hold before it, among them
    /// (FlowStepsLine.HoldsProblem), a record counting holds below zero (FlowStepMeasure.Problem), and a hold that is null, or a
    /// hold or a record whose wait names an entry of
    /// who stands ahead in the machine's queue that holds nothing, refused as it is read where it stands, as every list of a
    /// record's that holds null is (NonNullLists), so no reader joins a standing that is none; and so is a log whose lines are another run's, or
    /// come to a step that is no record, and one of another form than this build writes - a later one, or the earlier one that
    /// said a step's word by its id - named by its schema.
    /// </summary>
    /// <param name="line">Which line is another, from 0.</param>
    /// <param name="spoilt">What it says otherwise.</param>
    /// <param name="why">Why the log is refused.</param>
    [Theory]
    [InlineData(1, "puts a step twice", "line 2: it puts 'two' twice")]
    [InlineData(1, "says its run", "line 2: it says whose log it is, which the first line alone does")]
    [InlineData(0, "names no run", "line 1: it names no run")]
    [InlineData(0, "says no inputs", "line 1: it says not what the run was started with")]
    [InlineData(0, "is a later form's", "line 1: its schema is 4, and this build reads 3")]
    [InlineData(0, "is an earlier form's", "line 1: its schema is 2, and this build reads 3")]
    [InlineData(1, "says a redirect of no number", "line 2: its redirects: it says no number of its own")]
    [InlineData(1, "says one redirect twice", "line 2: it says redirect 1 twice")]
    [InlineData(1, "says what a redirect nobody owes asks", "line 2: it says what redirect 7 asks, which no line says is owed")]
    [InlineData(1, "says a redirect asks what is no question", "line 2: its redirects: ' ' is not a question's id")]
    [InlineData(0, "is another run's", "it says it is run 'r2''s, and the state that names it is run 'r1''s")]
    [InlineData(1, "holds no state", "its steps hold one that is not a record: {state}")]
    [InlineData(1, "holds a step no line puts", "line 2: it holds 'nine', which no line puts")]
    [InlineData(1, "holds a hold numbered 0", "line 2: a hold of 'two' is numbered 0, and the first is 1")]
    [InlineData(1, "holds a step that does not run", "line 2: it holds attempt 1 of 'three', whose record says {held}")]
    [InlineData(1, "holds a hold the record does not count before it", "line 2: it holds 'two' as its hold 2, and its record counts 0")]
    [InlineData(1, "holds a step twice", "line 2: it holds 'two' twice")]
    [InlineData(1, "holds a hold that is none", "line 2: Item 0 of a list is null; a list in this file cannot contain null, at $.holds[0]")]
    [InlineData(1, "holds a hold of no step", "line 2: a hold names no step")]
    [InlineData(1, "holds a hold of attempt 0", "line 2: a hold of 'two' is of attempt 0, and the first is 1")]
    [InlineData(1, "holds a hold on nothing", "line 2: a hold of 'two' holds it on nothing, which a let-go says by naming no cause")]
    [InlineData(1, "holds a hold on a cause that says nothing", "line 2: a hold of 'two' names a cause that says nothing")]
    [InlineData(1, "holds a hold that closed a wait below zero", "line 2: a hold of 'two' closed a wait of -1 seconds")]
    [InlineData(1, "holds a hold that closed a run below zero", "line 2: a hold of 'two' closed a run of -1 seconds")]
    [InlineData(1, "puts a step counting holds below zero", "its steps hold one that is not a record: its measure: it counts -1 holds")]
    [InlineData(1, "holds a hold naming nothing ahead of it","line 2: Item 0 of a list is null; a list in this file cannot contain null, at $.holds[0].ahead[0]")]
    [InlineData(1, "puts a step waiting behind nothing", "line 2: Item 0 of a list is null; a list in this file cannot contain null, at $.put[0].measure.waitingAhead[0]")]
    [InlineData(1, "puts a step that waited behind nothing", "line 2: Item 0 of a list is null; a list in this file cannot contain null, at $.put[0].measure.waited[0].ahead[0]")]
    public void ALineThatIsNoChangeOfTheRunsSteps_IsRefused(int line, string spoilt, string why)
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var lines = TwoLines(run);
        var read = JsonNode.Parse(lines[line])!.AsObject();
        var two = JsonNode.Parse(lines[1])!["put"]![0]!;
        var three = JsonNode.Parse(lines[0])!["put"]!.AsArray().Single(step => (string?)step!["instance"] == "three")!;

        switch (spoilt)
        {
            case "puts a step twice":
                read["put"]!.AsArray().Add(read["put"]![0]!.DeepClone());
                break;
            case "says its run":
                read["run"] = "r1";
                break;
            case "names no run":
                _ = read.Remove("run");
                break;
            case "says no inputs":
                _ = read.Remove("inputs");
                break;
            case "is a later form's":
                read["schema"] = 4;
                read["kept"] = "otherwise";
                break;
            case "is an earlier form's":
                // The form beside which the run's facts held the redirects it owes, which no release wrote: nothing reads it, so
                // its schema is said, whatever its lines hold.
                read["schema"] = 2;
                break;
            case "says a redirect of no number":
                read["redirects"] = new JsonObject { ["decided"] = new JsonArray(Redirect(null)) };
                break;
            case "says one redirect twice":
                read["redirects"] = new JsonObject { ["decided"] = new JsonArray(Redirect(1)), ["asks"] = new JsonArray(new JsonObject { ["n"] = 1, ["question"] = "q1" }) };
                break;
            case "says what a redirect nobody owes asks":
                read["redirects"] = new JsonObject { ["asks"] = new JsonArray(new JsonObject { ["n"] = 7, ["question"] = "q1" }) };
                break;
            case "says a redirect asks what is no question":
                read["redirects"] = new JsonObject { ["decided"] = new JsonArray(Redirect(1, " ")) };
                break;
            case "is another run's":
                read["run"] = "r2";
                break;
            case "holds a step no line puts":
                read["holds"] = HoldOf("nine", 1, 1);
                break;
            case "holds a hold numbered 0":
                read["holds"] = HoldOf("two", 0, (int)two["attempt"]!);
                break;
            case "holds a step that does not run":
                read["holds"] = HoldOf("three", 1, 1);
                break;
            case "holds a hold the record does not count before it":
                read["holds"] = HoldOf("two", 2, (int)two["attempt"]!);
                break;
            case "holds a step twice":
                read["holds"] = new JsonArray(HoldOf("two", 1, (int)two["attempt"]!)[0]!.DeepClone(), HoldOf("two", 2, (int)two["attempt"]!)[0]!.DeepClone());
                break;
            case "holds a hold that is none":
                read["holds"] = new JsonArray((JsonNode?)null);
                break;
            case "holds a hold of no step":
                read["holds"] = HoldOf(string.Empty, 1, (int)two["attempt"]!);
                break;
            case "holds a hold of attempt 0":
                read["holds"] = HoldOf("two", 1, 0);
                break;
            case "holds a hold on nothing":
                read["holds"] = Saying(HoldOf("two", 1, (int)two["attempt"]!), "on", new JsonArray());
                break;
            case "holds a hold on a cause that says nothing":
                read["holds"] = Saying(HoldOf("two", 1, (int)two["attempt"]!), "on", new JsonArray(" "));
                break;
            case "holds a hold that closed a wait below zero":
                read["holds"] = Saying(HoldOf("two", 1, (int)two["attempt"]!), "waited", -1);
                break;
            case "holds a hold that closed a run below zero":
                read["holds"] = Saying(HoldOf("two", 1, (int)two["attempt"]!), "ran", -1);
                break;
            case "puts a step counting holds below zero":
                read["put"]![0]!["measure"] = JsonNode.Parse("""{"holds":-1}""");
                break;
            case "holds a hold naming nothing ahead of it":
                var hold = HoldOf("two", 1, (int)two["attempt"]!);
                hold[0]!["ahead"] = new JsonArray((JsonNode?)null);
                read["holds"] = hold;
                break;
            case "puts a step waiting behind nothing":
                read["put"]![0]!["measure"] = JsonNode.Parse("""{"waitingAhead":[null]}""");
                break;
            case "puts a step that waited behind nothing":
                read["put"]![0]!["measure"] = JsonNode.Parse("""{"waited":[{"cause":"machineQueue","seconds":1,"ahead":[null]}]}""");
                break;
            default:
                read["put"]![0]!["state"] = "Finished";
                break;
        }

        static JsonNode Redirect(int? n, string? question = null)
            => new JsonObject { ["handler"] = "one", ["target"] = "one", ["steps"] = new JsonArray("one"), ["n"] = n, ["question"] = question };

        lines[line] = read.ToJsonString(JsonStateFile.LineOptions);
        File.WriteAllText(run.StepsFile, string.Concat(lines.Select(each => each + "\n")));
        Named(run, new FileInfo(run.StepsFile).Length);

        var said = why.Replace("{state}", new FlowStepRecord("two", "one", false, "Finished", 1, 1, [], []).Problem(), StringComparison.Ordinal)
            .Replace("{held}", $"{(string?)three["state"]} on attempt {three["attempt"]!.ToJsonString()}", StringComparison.Ordinal);

        Assert.Equal(
            (HarnessExit.Refused, $"'{run.StepsFile}' is the log of the run's steps, and does not read as one: {said}. Nothing was changed: a record is never guessed at."),
            Refusal(() => Store().ReadFlow(run)));
    }

    /// <summary>
    /// An origin that is none of its kind's shape, one said twice, and a number no line says - an origin's or a record's - are
    /// refused as every line that is no change of the steps is, naming it: what a step would be told by it is no defect of the
    /// engine's - what the run's loops left read as nothing, or as one value whole, among them, which a step told it would end the
    /// run as a defect. Red where a kind's shape is not held (FlowOriginKept.Problem), or a number is taken as it stands
    /// (FlowStepsLine.OriginsProblem).
    /// </summary>
    /// <param name="origins">What the second line says of origins.</param>
    /// <param name="why">Why it is refused.</param>
    [Theory]
    [InlineData("""{"number":0,"kind":"Lost","written":"","reads":[]}""", "origin 0 is numbered below 1")]
    [InlineData("""{"number":1,"kind":"Guess","written":"","reads":[]}""", "origin 1 was made as 'Guess', which is no way a value is made")]
    [InlineData("""{"number":1,"kind":"Part","written":"","reads":[]}""", "origin 1 is an item that says not its value and the logs it was read of")]
    [InlineData("""{"number":1,"kind":"Logs","written":"","reads":[]}""", "origin 1 is no list of logs")]
    [InlineData("""{"number":1,"kind":"Value","written":"a.b","reads":[]}""", "origin 1 says not what 'a.b' read")]
    [InlineData("""{"number":1,"kind":"Text","written":"so {a.b ?? c}","reads":[{"path":"a.b","value":null,"missing":true,"walked":0,"unread":null,"from":null}]}""", "origin 1 says not what 'c' read")]
    [InlineData("""{"number":1,"kind":"Value","written":"a[0]","reads":[{"path":"a[0]","value":"x","missing":null,"walked":2,"unread":null,"from":null}]}""", "origin 1 says not what 'a[0]' read")]
    [InlineData("""{"number":1,"kind":"Joined","written":"a","reads":[]}""", "origin 1 joins lists by an expression")]
    [InlineData("""{"number":1,"kind":"Text","written":"{run.leftover}","reads":[{"path":"run.leftover","value":{},"missing":true,"walked":1,"unread":null,"from":null,"left":true}]}""", "origin 1 reads what the run's loops left, and says not what each loop left")]
    [InlineData("""{"number":2,"kind":"Text","written":"{run.leftover}","reads":[{"path":"run.leftover","value":{},"missing":null,"walked":1,"unread":null,"from":[{"member":"","number":1}],"left":true}]}""", "origin 2 reads what the run's loops left, and says not what each loop left")]
    [InlineData("""{"number":1,"kind":"Lost","written":"","reads":[{"path":"a","value":"x","missing":null,"walked":0,"unread":null,"from":null}]}""", "origin 1 is lost, and says what it read")]
    [InlineData("""{"number":1,"kind":"Value","written":"a","reads":[{"path":"a","value":"x","missing":null,"walked":0,"unread":null,"from":[{"member":"","number":1}]}]}""", "origin 1 read origin 1, which was made no sooner")]
    [InlineData("""{"number":2,"kind":"Value","written":"a","reads":[{"path":"a","value":"x","missing":null,"walked":0,"unread":null,"from":[{"member":"","number":1}]}]}""", "origin 2 read origin 1, which no line says")]
    [InlineData("""{"number":1,"kind":"Lost","written":"","reads":[]},{"number":1,"kind":"Lost","written":"","reads":[]}""", "it says origin 1, which is said already")]
    [InlineData("", "'two' names origin 7, which no line says")]
    public void AnOriginThatIsNone_IsRefused_NamingIt(string origins, string why)
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var lines = TwoLines(run);
        var read = JsonNode.Parse(lines[1])!.AsObject();

        if (origins.Length > 0)
        {
            read["origins"] = JsonNode.Parse($"[{origins}]");
        }
        else
        {
            read["put"]![0]!["origins"] = JsonNode.Parse("""[{"name":"leftover","number":7}]""");
        }

        lines[1] = read.ToJsonString(JsonStateFile.LineOptions);
        File.WriteAllText(run.StepsFile, string.Concat(lines.Select(each => each + "\n")));
        Named(run, new FileInfo(run.StepsFile).Length);

        Assert.Equal(
            (HarnessExit.Refused, $"'{run.StepsFile}' is the log of the run's steps, and does not read as one: line 2: {why}. Nothing was changed: a record is never guessed at."),
            Refusal(() => Store().ReadFlow(run)));
    }

    /// <summary>What a group's record names an origin for is a value it holds: an input its use was filled with, an item's, an output, what a loop left; and for a pause step's its question alone. An earlier build's record, which said each origin whole, does not read.</summary>
    [Fact]
    public void ARecordThatNamesAnOriginForAValueItDoesNotHold_IsNone()
    {
        var inputs = new JsonObject { ["said"] = "x" };

        Assert.Equal(
            [
                null,
                null,
                null,
                null,
                "it says where 'input.other' came from, and it holds no such input",
                "it says where its work item came from, and it is no item",
                "it says where 'else' came from, which is no input, output, item or leftover",
                "it says where 'leftover' came from by the number 0, and they go from 1",
                null,
                "it says where its question came from, and only a pause step's own record does",
                "it says where a value it carries on came from, and only a group's own record does",
            ],
            new[]
            {
                new FlowOriginNamed("input.said", 1).Problem(true, false, inputs, null),
                new FlowOriginNamed("item", 1).Problem(true, false, null, 0),
                new FlowOriginNamed("output.x", 1).Problem(true, false, null, null),
                new FlowOriginNamed("leftover", 1).Problem(true, false, null, null),
                new FlowOriginNamed("input.other", 1).Problem(true, false, inputs, null),
                new FlowOriginNamed("item", 1).Problem(true, false, null, null),
                new FlowOriginNamed("else", 1).Problem(true, false, inputs, 0),
                new FlowOriginNamed("leftover", 0).Problem(true, false, null, null),
                new FlowOriginNamed("question", 1).Problem(false, true, null, null),
                new FlowOriginNamed("question", 1).Problem(true, false, null, null),
                new FlowOriginNamed("output.x", 1).Problem(false, true, null, null),
            });

        _ = Assert.ThrowsAny<JsonException>(() => JsonSerializer.Deserialize<FlowOriginNamed>("""{"name":"item","kind":"Part","written":"","reads":[]}""", JsonStateFile.LineOptions));
    }

    /// <summary>
    /// A group that ends again with another output - in progress again for work a plan update owed, or a block that gathers anew -
    /// leaves what its first was carried into where that came from: each has a number of its own, said whole by the one line that
    /// first has a record name it and named by it from then on, however often a record of it is written. A state written whole
    /// holds those its records reach and lets every other go. Red where a line says again what one before it said
    /// (FlowRunRecords.LineOf), or a whole state says what no record names (FlowStepsLine.First).
    /// </summary>
    /// <param name="gathered">Whether the group gathers its output of a member's; else it declares it.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AGroupThatEndsAgain_LeavesWhatItsFirstOutputWasCarriedInto_WhereThatCameFrom(bool gathered)
    {
        using var temp = new TempDirectory();
        using var other = new TempDirectory();
        using var another = new TempDirectory();
        var run = Run(temp);
        var number = 0L;
        FlowOrigin Made(string written, Func<FlowExpression.Path, FlowExpression.PathRead> read)
        {
            var reads = new FlowReads(read);
            _ = FlowExpression.Parse(written).Evaluate(reads.Read);
            return new FlowOrigin(FlowOriginKind.Value, written, ++number) { Reads = reads.Close([written]) };
        }

        FlowOrigin Printed(string log)
        {
            var lines = Made("red.tail", _ => new(FlowValue.Of(new JsonObject { ["log"] = log, ["tail"] = new JsonArray("x") }), 0));
            return gathered ? FlowOrigin.JoinedOf([(new JsonArray("x"), lines)], ++number) : lines;
        }

        static FlowSnapshotStep Group(string instance, FlowInstanceState state, params IReadOnlyList<FlowOriginHeld> origins)
            => Step(instance, state) with { Group = true, Type = null, Inputs = new JsonObject { ["said"] = new JsonArray("x") }, Origins = origins };

        var first = Printed("a.log");
        var carried = Made("group.lines ?? group.more", _ => new(FlowValue.Of(new JsonObject { ["lines"] = new JsonArray("x") }), 0) { From = new Dictionary<string, FlowOrigin>(StringComparer.Ordinal) { ["lines"] = first } });
        var second = Printed("b.log");
        var ended = RecordEntries<FlowSnapshotStep>.Over([Group("one", FlowInstanceState.Done, new FlowOriginHeld("output.lines", first))]);
        var took = ended.Put(Group("two", FlowInstanceState.Running, new FlowOriginHeld("input.said", carried)));
        var again = took.Put(Group("one", FlowInstanceState.Running, new FlowOriginHeld("output.lines", first)));
        var anew = again.Put(Group("one", FlowInstanceState.Done, new FlowOriginHeld("output.lines", second)));

        using (var records = Session(run))
        {
            Write(records, Snapshot(ended));
            Write(records, Snapshot(took), "two");
            Write(records, Snapshot(again), "one");
            Write(records, Snapshot(anew), "one");
        }

        static long[] Said(string line) => [.. (JsonNode.Parse(line)!["origins"]?.AsArray() ?? []).Select(origin => origin!["number"]!.GetValue<long>()).Order()];

        Assert.Equal(gathered ? [[1L, 2L], [3L], [], [4L, 5L]] : (long[][])[[1L], [2L], [], [3L]], Lines(run).Select(Said));

        var read = Store().ReadFlow(run)!;
        var linked = FlowOrigin.Linked(FlowStepsLine.NamedIn(read.Steps), read.Origins);
        string Told(FlowStepRecord step)
        {
            var fill = new FlowPromptFill("{said}", _ => new(FlowValue.Of(new JsonArray("x")), 0) { From = new Dictionary<string, FlowOrigin>(StringComparer.Ordinal) { [string.Empty] = linked[Assert.Single(step.Origins!).Number] } }, _ => null);
            _ = fill.Fill([], out _);
            return FlowTemplate.Joined(fill.Close([]).Over(value => value.Member("log") is { IsMissing: false } log ? FlowValue.Of(new JsonObject { ["tail"] = new JsonArray(log.AsTemplateText()) }) : value).Pieces);
        }

        Assert.Equal([("one", "[\"b.log\"]"), ("two", "[\"a.log\"]")], read.Steps.Select(step => (step.Instance, Told(step))));

        // Whole: every origin its records reach, in the one line of a log made anew, and the first let go with the record that led to it.
        var whole = Run(other);
        Store().WriteFlow(whole, read);
        Assert.Equal(gathered ? [1, 2, 3, 4, 5] : [1, 2, 3], Said(Assert.Single(Lines(whole))));
        Assert.Equal(Said(Assert.Single(Lines(whole))), Store().ReadFlow(whole)!.Origins.Keys.Order());

        var left = Run(another);
        Store().WriteFlow(left, read with { Steps = [read.Steps[0]] });
        Assert.Equal(gathered ? [4, 5] : [3], Said(Assert.Single(Lines(left))));
    }

    /// <summary>
    /// Every command that names no step of a run reads none: the facts read, a part of them written again, the engine's claim
    /// of the run and its letting go, a stop asked, taken back and taken back by <c>stop-orchestrator --now</c> read no byte of
    /// the step log and leave it as it stands.
    /// </summary>
    [Fact]
    public void ACommandThatNamesNoStep_ReadsNoByteOfTheStepsLog()
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var asked = FlowStopFile.Asked(new FlowStopPause(false, DateTimeOffset.UnixEpoch), stop: null);

        using (var records = Session(run))
        {
            Write(records, ThreeStates().Before);
        }

        new HarnessFactory().RunStands(run);
        var log = File.ReadAllText(run.StepsFile);
        var files = new CountedFiles(new HarnessFactory().FileSystem);
        var store = Store(files);
        var owner = new FlowRunOwner(store, new HarnessFactory().Identity);

        Assert.Equal("Running", store.ReadFlowState(run)!.Status);
        Assert.NotNull(store.Rewrite(run, facts => facts with { StoppingSince = At }));
        Assert.Null(store.AskStopFile(run, asked));
        Assert.NotNull(store.TakeBackStopFile(run, asked));
        Assert.Null(store.AskStopFile(run, asked));
        Assert.NotNull(store.TakeBackNow(run).After);
        Assert.NotNull(owner.Claim(run).Held);
        Assert.True(store.ReadFlowState(run)!.Starting);
        Assert.Null(owner.Release(run).Met);
        Assert.Null(store.ReadFlowState(run)!.Starting);

        Assert.True(files.ReadFrom("flow.json") > 0);
        Assert.Equal((0, 0, log), (files.ReadFrom("steps.jsonl"), files.WrittenTo("steps.jsonl"), File.ReadAllText(run.StepsFile)));
    }

    /// <summary>
    /// A state written whole says what differs from the one that stands: of its steps one line, of its inputs the same line,
    /// and of neither none, the log left its writer's - which alone may write steps, so a state whose steps differ is refused
    /// while a session holds the log, with nothing written.
    /// </summary>
    [Fact]
    public void AStateWrittenWhole_SaysWhatDiffers_AndIsRefusedBesideASessionWhereItsStepsDo()
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var store = Store();

        using (var records = Session(run))
        {
            Write(records, ThreeStates().Before);

            var state = store.ReadFlow(run)!;
            store.WriteFlow(run, state with { BudgetGranted = 1 });

            Assert.Equal((1, 1), (store.ReadFlowState(run)!.BudgetGranted, Lines(run).Length));

            _ = Assert.Throws<AppendFileHeldException>(() => store.WriteFlow(run, WithTwoDone(state with { BudgetGranted = 2 })));

            Assert.Equal((1, 1), (store.ReadFlowState(run)!.BudgetGranted, Lines(run).Length));
        }

        store.WriteFlow(run, WithTwoDone(store.ReadFlow(run)!));

        Assert.Equal(["two"], Put(Lines(run)[1]));
        Assert.Equal("Done", store.ReadFlow(run)!.Steps.Single(step => step.Instance == "two").State);

        store.WriteFlow(run, store.ReadFlow(run)! with { Inputs = new Dictionary<string, string> { ["request"] = "do another" } });

        Assert.Equal(["at", "inputs"], Members(Lines(run)[2]));
        Assert.Equal("do another", Assert.Single(store.ReadFlow(run)!.Inputs).Value);

        static FlowFile WithTwoDone(FlowFile state)
            => state with { Steps = [.. state.Steps.Select(step => step.Instance == "two" ? step with { State = "Done" } : step)] };
    }

    /// <summary>
    /// A run release 0.7.2 wrote as one document is read as it stands, its ids the spellings that release gave them; the next
    /// session's resume turns it, its log made first of every step and its facts then naming it - and one cut between the two
    /// leaves that release's document the run's state, which the next turns again, from nothing of what the first left. The
    /// file said to hold the run's steps is the one its facts name all along: that document until a turn stands, though a log
    /// is there already, and the log from then on.
    /// </summary>
    [Fact]
    public void ARunAnEarlierReleaseWrote_IsRead_AndTurnedWhole_AgainWhereATurnWasCutOff()
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var made = new FlowFile(
            1, "r1", "flow", "digest", Inputs, "Running", new FlowBudgetRecord(0, 0, 0), 0,
            [
                new FlowStepRecord("round", "round", true, "Running", 1, 1, [], []),
                new FlowStepRecord("round.plan", "round.plan", false, "Done", 1, 1, [], [], "orient"),
                new FlowStepRecord("round.build", "round.build", false, "NotStarted", 1, 1, [], [], "orient"),
            ],
            ["round.build"],
            At);

        Store().WriteFlow(run, made);
        EarlierRelease.Flow(run);

        var earlier = File.ReadAllText(run.FlowFile);

        Assert.Equal((1, StepsLogHeld.TextOf(made)), (Store().ReadFlowState(run)!.Schema, StepsLogHeld.TextOf(Store().ReadFlow(run))));
        Assert.False(File.Exists(run.StepsFile));
        Assert.Equal(run.FlowFile, FlowState.StepsIn(run, Store().ReadFlowState(run)));

        var files = new Steered(new HarnessFactory().FileSystem) { Fails = Moment.BeforeTheFacts };
        _ = Assert.Throws<IOException>(() => Store(files).WriteFlowOver(run, Store().ReadFlow(run)!));

        Assert.True(new FileInfo(run.StepsFile).Length > 0);
        Assert.Equal(run.FlowFile, FlowState.StepsIn(run, Store().ReadFlowState(run)));
        Assert.Equal((earlier, StepsLogHeld.TextOf(made)), (File.ReadAllText(run.FlowFile), StepsLogHeld.TextOf(Store().ReadFlow(run))));

        var turned = Store().WriteFlowOver(run, Store().ReadFlow(run)! with { Starting = true }).File;

        Assert.Equal((2, true, Through(run)), (turned.Schema, turned.Starting, turned.Log!.Through));
        Assert.Equal(["round", "round.plan", "round.build"], Put(Assert.Single(Lines(run))));
        Assert.Equal(StepsLogHeld.TextOf(made), StepsLogHeld.TextOf(Store().ReadFlow(run)));
        Assert.Equal((2, true), (Store().ReadFlowState(run)!.Schema, Store().ReadFlowState(run)!.Starting));
        Assert.Equal((run.StepsFile, run.StepsFile), (FlowState.StepsIn(run, Store().ReadFlowState(run)), FlowState.StepsIn(run, state: null)));
    }

    /// <summary>
    /// An engine the kit makes over a run's own records is held, at each write that reaches them, to what a reader then reads
    /// of the run - whatever a row stands over the records, one double or one over another: a run whose records read otherwise
    /// than its engine holds it ends the row there.
    /// </summary>
    /// <param name="doubles">How many doubles stand over the records.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ARunsRecords_AreHeldToWhatIsReadOfThem_WhateverARowStandsOverThem(int doubles)
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var runner = Substitute.For<IFlowStepRunner>();
        _ = runner.RunAsync(null!, TestContext.Current.CancellationToken).ReturnsForAnyArgs(Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)));

        using var kept = Session(run, new Spoilt(new HarnessFactory().FileSystem));
        IFlowRecords records = kept;

        for (var made = 0; made < doubles; made++)
        {
            records = made == 0 ? new PassEnds(records, () => { }) : new CrashingRecords(records, _ => false);
        }

        var engine = TestAdvice.Coordinator(Definition, runner, new ConfiguredRunnerFacts(new HarnessConfig()), inputs: Inputs, records: records, runName: "r1");
        var raised = await Assert.ThrowsAnyAsync<Exception>(() => engine.RunAsync(TestContext.Current.CancellationToken));

        Assert.Contains("the run's records are read as\nno state that reads\nand its engine holds\n{\"request\":\"do it\"}\n", raised.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A double of the tests that passes a run's writes on is made over the one type that holds a run's own records beneath it
    /// (<see cref="RecordsOver"/>), so none is written that lets an engine's writes go by unread.
    /// </summary>
    [Fact]
    public void EveryDoubleThatPassesARunsWritesOn_IsMadeOverTheOneThatHoldsThem()
    {
        var passing = typeof(RecordsOver).Assembly.GetTypes()
            .Where(type => type != typeof(RecordsOver) && typeof(IFlowRecords).IsAssignableFrom(type))
            .Where(type => type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Any(made => made.GetParameters().Any(given => given.ParameterType == typeof(IFlowRecords))))
            .ToList();

        Assert.Contains(typeof(PassEnds), passing);
        Assert.Empty(passing.Where(type => !type.IsSubclassOf(typeof(RecordsOver))).Select(type => type.FullName));
    }

    /// <summary>
    /// What this build writes of a run's state release 0.7.2 never misreads: the form that release read a state by refuses it,
    /// for the log it names - as it reads the one document that release wrote itself.
    /// </summary>
    [Fact]
    public void AStateThisBuildWrites_IsRefusedByRelease072()
    {
        using var temp = new TempDirectory();
        var run = Run(temp);

        using (var records = Session(run))
        {
            Write(records, ThreeStates().Before);
        }

        Assert.StartsWith(
            $"The JSON property 'log' could not be mapped to any .NET member contained in type '{typeof(EarlierRelease.FlowOf072)}'.",
            Assert.Throws<JsonException>(() => EarlierRelease.ReadBy072(run)).Message,
            StringComparison.Ordinal);

        EarlierRelease.Flow(run);

        var read = EarlierRelease.ReadBy072(run);
        Assert.Equal((1, "r1", "do it", 3), (read.Schema, read.Run, read.Inputs["request"], read.Steps.Count));
    }

    /// <summary>
    /// The state whole and its facts carry the same of the run: every member of the facts is made one with the steps, and
    /// taken apart from them again, as it was - a member added to the facts among them.
    /// </summary>
    [Fact]
    public void EveryFactOfARun_IsCarriedIntoItsWholeState_AndOutOfIt()
    {
        var made = Assert.Single(typeof(FlowState).GetConstructors());
        var facts = (FlowState)made.Invoke([.. made.GetParameters().Select(Something)]);
        var members = typeof(FlowState).GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly).Where(member => member.CanWrite).ToList();

        // What the constructor takes is all a state holds: a member set beside it would be carried by neither.
        Assert.Equal(made.GetParameters().Select(parameter => parameter.Name), members.Select(member => member.Name));
        Assert.All(members, member => Assert.False(Equals(member.GetValue(facts), member.PropertyType.IsValueType ? Activator.CreateInstance(member.PropertyType) : null), $"nothing is said of {member.Name}"));

        var whole = FlowFile.Of(facts, Inputs, [], [], null);
        var again = whole.Facts();

        Assert.Equal(typeof(FlowState), again.GetType());
        Assert.All(members, member => Assert.True(Equals(member.GetValue(facts), member.GetValue(whole)), $"{member.Name} is not carried into the whole"));
        Assert.All(members, member => Assert.True(Equals(member.GetValue(facts), member.GetValue(again)), $"{member.Name} is not carried out of it"));

        static object Something(ParameterInfo parameter)
        {
            var type = Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType;

            return type == typeof(string) ? parameter.Name!
                : type == typeof(int) ? parameter.Position + 1
                : type == typeof(bool) ? true
                : type == typeof(DateTimeOffset) ? At.AddDays(parameter.Position)
                : type.IsInterface ? Array.CreateInstance(type.GetGenericArguments()[0], 0)
                : RuntimeHelpers.GetUninitializedObject(type);
        }
    }

    /// <summary>
    /// What starts next is told of the steps alone: each that has not started, is no group and waits on nothing, the visit a
    /// plan update raised first, then by the pass that drew it, then by its place, then in the order the run made them.
    /// </summary>
    [Fact]
    public void WhatStartsNext_IsToldOfTheSteps()
    {
        var ready = new FlowStepRecord("a", "one", false, nameof(FlowInstanceState.NotStarted), 1, 1, [], []) { Place = 5 };

        Assert.Equal(
            ["raised", "early", "late", "placed", "alike", "alike2", "undrawn", "unplaced"],
            FlowAdmissionOrder.Next(
            [
                ready with { Instance = "unplaced", Place = null },
                ready with { Instance = "undrawn", Place = 1 },
                ready with { Instance = "alike", DrawnIn = 3, Place = 4 },
                ready with { Instance = "running", State = nameof(FlowInstanceState.Running) },
                ready with { Instance = "late", DrawnIn = 2 },
                ready with { Instance = "group", Group = true },
                ready with { Instance = "alike2", DrawnIn = 3, Place = 4 },
                ready with { Instance = "placed", DrawnIn = 3, Place = 2 },
                ready with { Instance = "waits", WaitsOn = ["one"] },
                ready with { Instance = "early", DrawnIn = 1, Place = 9 },
                ready with { Instance = "raised", RaisedByUpdate = "u1", Place = 9 },
            ]));
    }

    /// <summary>A run of three steps, and it after a change of its second and then of its third, each made of the one before as its engine makes it.</summary>
    private static (FlowSnapshot Before, FlowSnapshot Second, FlowSnapshot Third) ThreeStates()
    {
        var before = Steps(("one", FlowInstanceState.Done), ("two", FlowInstanceState.NotStarted), ("three", FlowInstanceState.NotStarted));
        var second = before.Put(Step("two", FlowInstanceState.Running));

        return (Snapshot(before), Snapshot(second), Snapshot(second.Put(Step("three", FlowInstanceState.Running))));
    }

    /// <summary>What the write of the third of <see cref="ThreeStates"/> puts, after one of the second that <paramref name="stands"/> or does not.</summary>
    private static string[] Owed(bool stands) => stands ? ["three"] : ["two", "three"];

    /// <summary>Leaves the first two of <see cref="ThreeStates"/> written, no session of the run at work; its log's two lines.</summary>
    private static string[] TwoLines(OrchestratorLayout run)
    {
        var (before, after, _) = ThreeStates();

        using (var records = Session(run))
        {
            Write(records, before);
            Write(records, after, "two");
        }

        var lines = Lines(run);

        Assert.Equal(2, lines.Length);
        return lines;
    }

    /// <summary><paramref name="holds"/>, a line's holds, with the first one's <paramref name="member"/> saying <paramref name="value"/>.</summary>
    private static JsonNode Saying(JsonNode holds, string member, JsonNode value)
    {
        holds[0]![member] = value;
        return holds;
    }

    /// <summary>A line's holds: one, of attempt <paramref name="attempt"/> of step <paramref name="instance"/>, numbered <paramref name="n"/>, holding it on the machine's queue.</summary>
    private static JsonNode HoldOf(string instance, int n, int attempt)
        => new JsonArray(new JsonObject
        {
            ["instance"] = instance,
            ["n"] = n,
            ["attempt"] = attempt,
            ["at"] = "2026-11-22 09:00:00.000",
            ["on"] = new JsonArray(FlowWaits.MachineQueue),
        });

    /// <summary>Leaves the facts of <paramref name="run"/> naming the first <paramref name="through"/> bytes of its log.</summary>
    private static void Named(OrchestratorLayout run, long through)
    {
        var store = Store();
        store.WriteFlowState(run, store.ReadFlowState(run)! with { Log = new FlowStepsAt(OrchestratorLayout.StepsFileName, through) });
    }

    /// <summary>Leaves the facts of <paramref name="run"/> gone, or as a later release's.</summary>
    private static void Spoil(OrchestratorLayout run, bool gone)
    {
        if (gone)
        {
            File.Delete(run.FlowFile);
            return;
        }

        var facts = File.ReadAllText(run.FlowFile);
        var later = facts.Replace("\"schema\": 2", "\"schema\": 3", StringComparison.Ordinal);

        Assert.NotEqual(facts, later);
        File.WriteAllText(run.FlowFile, later);
    }

    /// <summary>The two files of the run's state, each as it stands; null where it is not there.</summary>
    private static (string? Facts, string? Log) Files(OrchestratorLayout run)
    {
        return (TextOf(run.FlowFile), TextOf(run.StepsFile));

        static string? TextOf(string file) => File.Exists(file) ? Beside(file) : null;
    }

    /// <summary>The refusal of facts of a later schema.</summary>
    private static string LaterSchema(OrchestratorLayout run)
        => $"'{run.FlowFile}' is the run's state in one file, and does not read as one: its schema is 3, and this build reads 1 and 2. Nothing was changed: a record is never guessed at.";

    private static (int Exit, string Message) Refusal(Action asked)
    {
        var refused = Assert.Throws<HarnessException>(asked);
        return (refused.ExitCode, refused.Message);
    }

    /// <summary>A moment of the write of one change of a run's state.</summary>
    private enum Moment
    {
        /// <summary>Nothing of the line is written.</summary>
        BeforeTheLine,

        /// <summary>Half of it is.</summary>
        InTheLine,

        /// <summary>All of it is, and its writer is told it is not.</summary>
        AfterTheLine,

        /// <summary>The line is written, and the facts that name it are not.</summary>
        BeforeTheFacts,

        /// <summary>The facts are written, and their writer is told they are not.</summary>
        AfterTheFacts,

        /// <summary>The facts are written, and the plan the pass ends with - written before its status - is not.</summary>
        AtThePlan,

        /// <summary>The facts are written, and the status the pass ends with is not.</summary>
        AtTheStatus,
    }

    /// <summary>The disk, on which a run's step log is deleted as its first read opens it: after the look that found it there.</summary>
    private sealed class GoneAsRead(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        /// <summary>Whether it was deleted.</summary>
        public bool Gone { get; private set; }

        public override Stream OpenRead(string path)
        {
            if (!Gone && Path.GetFileName(path) == OrchestratorLayout.StepsFileName)
            {
                File.Delete(path);
                Gone = true;
            }

            return base.OpenRead(path);
        }
    }

    /// <summary>The disk, on which every look at a run's step log says a file stands there, as one that went just after the look was.</summary>
    private sealed class StillSeen(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public override bool FileExists(string path) => IsTheLog(path) || base.FileExists(path);

        public override PathKind KindOf(string path) => IsTheLog(path) ? PathKind.File : base.KindOf(path);

        private static bool IsTheLog(string path) => Path.GetFileName(path) == OrchestratorLayout.StepsFileName;
    }

    /// <summary>The disk, on which a run's facts are no longer as they were written once they are.</summary>
    private sealed class Spoilt(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            base.WriteAtomic(path, write, cancellationToken);

            if (Path.GetFileName(path) == OrchestratorLayout.FlowFileName)
            {
                File.WriteAllText(path, "{}");
            }
        }
    }

    /// <summary>The disk, which fails the write of a change at a moment a row names, and says in what order the line and the facts reach it.</summary>
    private sealed class Steered(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        /// <summary>Where the next write fails; null where none does.</summary>
        public Moment? Fails { get; set; }

        /// <summary>What reached the disk, in order.</summary>
        public List<string> Seen { get; } = [];

        /// <summary>The log of the run's steps as its writer holds it open, beneath it: what a row cuts under its writer; null until it is opened.</summary>
        public IAppendFile? Steps { get; private set; }

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            var name = Path.GetFileName(path);

            Fail(name switch
            {
                OrchestratorLayout.FlowFileName => Moment.BeforeTheFacts,
                OrchestratorLayout.WorkflowPlanFileName => Moment.AtThePlan,
                OrchestratorLayout.WorkflowStatusFileName => Moment.AtTheStatus,
                _ => null,
            });

            base.WriteAtomic(path, write, cancellationToken);

            if (name == OrchestratorLayout.FlowFileName)
            {
                Seen.Add("the facts");
                Fail(Moment.AfterTheFacts);
            }
        }

        public override IAppendFile OpenForAppend(string path)
        {
            if (Path.GetFileName(path) == OrchestratorLayout.WorkflowPlanFileName)
            {
                Fail(Moment.AtThePlan);
            }

            var opened = base.OpenForAppend(path);

            if (Path.GetFileName(path) != OrchestratorLayout.StepsFileName)
            {
                return opened;
            }

            Steps = opened;
            return new Log(opened, this);
        }

        private void Fail(Moment? moment)
        {
            if (moment is not null && moment == Fails)
            {
                throw new IOException("the disk is full");
            }
        }

        /// <summary>The log of the run's steps, open for its writer.</summary>
        private sealed class Log(IAppendFile inner, Steered disk) : IAppendFile
        {
            public long Length => inner.Length;

            public void ReadExactlyAt(long position, Span<byte> buffer) => inner.ReadExactlyAt(position, buffer);

            public void TruncateTo(long length) => inner.TruncateTo(length);

            public void AppendFlushed(ReadOnlySpan<byte> bytes)
            {
                disk.Fail(Moment.BeforeTheLine);

                if (disk.Fails == Moment.InTheLine)
                {
                    inner.AppendFlushed(bytes[..(bytes.Length / 2)]);
                    disk.Fail(Moment.InTheLine);
                }

                inner.AppendFlushed(bytes);
                disk.Seen.Add("the line, on the disk");
                disk.Fail(Moment.AfterTheLine);
            }

            public void Append(ReadOnlySpan<byte> bytes)
            {
                inner.Append(bytes);
                disk.Seen.Add("the line, handed to the system");
            }

            public void Flush() => inner.Flush();

            public void Dispose() => inner.Dispose();
        }
    }
}
