using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// The records of a run its engine holds whole and hands on at each change, each kept as a log of its changes: what a
/// change writes is what changed, at the same cost however much the record holds; what a failed write left unsaid, or
/// another process wrote, the next write puts right; and what an earlier release wrote whole is read for ever, and turned
/// by the first write.
/// </summary>
public sealed class OwnedRecordTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Each such record, by its log's name.</summary>
    private static readonly Dictionary<string, Kept> Records = new Kept[]
    {
        new Kept<PreExistingIssuesFile>(
            OrchestrationStore.PreExistingIssuesKind,
            run => run.PreExistingIssuesFile,
            (count, at) => new(1, "r1", at, RecordEntries<PreExistingIssue>.Over(Enumerable.Range(1, count).Select(Issue))),
            (file, n, said, at) => file with { UpdatedAt = at, Issues = RecordEntries<PreExistingIssue>.Over(file.Issues).Put(Issue(n) with { Title = said }) },
            (store, run) => store.ReadPreExistingIssues(run),
            (store, run, file) => store.WritePreExistingIssues(run, file)),
        new Kept<FlowNextRoundFile>(
            OrchestrationStore.NextRoundKind,
            run => run.NextRoundFile,
            (count, at) => new(1, "r1", at, RecordEntries<FlowNextIssue>.Over(Enumerable.Range(1, count).Select(Next))),
            (file, n, said, at) => file with { UpdatedAt = at, Issues = RecordEntries<FlowNextIssue>.Over(file.Issues).Put(Next(n) with { Title = said, SettledBy = "items[1]" }) },
            (store, run) => store.ReadNextRound(run),
            (store, run, file) => store.WriteNextRound(run, file)),
        new Kept<FlowQuestionsFile>(
            OrchestrationStore.QuestionsKind,
            run => run.QuestionsFile,
            (count, at) => new(1, "r1", at, RecordEntries<FlowQuestionEntry>.Over(Enumerable.Range(1, count).Select(Question))),
            (file, n, said, at) => file with { UpdatedAt = at, Questions = RecordEntries<FlowQuestionEntry>.Over(file.Questions).Put(Question(n) with { Recommendation = new FlowRecommendation("given", "go", Why: said) }) },
            (store, run) => store.ReadFlowQuestions(run),
            (store, run, file) => store.WriteFlowQuestions(run, file),
            EarlierRelease.QuestionsOf072),
        new Kept<FlowUpdatesFile>(
            OrchestrationStore.UpdatesKind,
            run => run.UpdatesFile,
            (count, at) => new(1, "r1", at, RecordEntries<FlowUpdateEntry>.Over(Enumerable.Range(1, count).Select(Update))),
            (file, n, said, at) => file.With(new FlowUpdatesChange(at, [Update(n) with { Why = said }])),
            (store, run) => store.ReadFlowUpdates(run),
            (store, run, file) => store.WriteFlowUpdates(run, file)),
        new Kept<FlowAffectedTestsFile>(
            OrchestrationStore.AffectedTestsKind,
            run => run.AffectedTestsFile,
            (count, at) => new(FlowAffectedTestsFile.CurrentSchema, "r1", at, RecordEntries<FlowAffectedTests>.Over(Enumerable.Range(1, count).Select(Affected))),
            (file, n, said, at) => file with { UpdatedAt = at, Entries = RecordEntries<FlowAffectedTests>.Over(file.Entries).Put(Affected(n) with { Units = [said] }) },
            (store, run) => store.ReadAffectedTests(run, SpeltRun.ItemsOf(null, OrchestrationKit.Spelt)),
            (store, run, file) => store.WriteAffectedTests(run, file, FlowInstanceTree.Of(null))),
    }.ToDictionary(kept => Path.GetFileName(kept.Log(Run("."))), StringComparer.Ordinal);

    /// <summary>Each such record's log's name.</summary>
    public static TheoryData<string> Names() => [.. Records.Keys];

    private static PreExistingIssue Issue(int n)
        => new(PreExistingIssue.IdOf(n), "one", "What it is.", ["src/A.cs"], new PreExistingProof("ran", "c", Command: "make test", Output: "failed"), "why", "one", At);

    private static FlowNextIssue Next(int n) => new(FlowNextIssue.IdOf(n), "one", "What it is.", ["src/A.cs"], ["src/A.cs"], string.Empty, [], "one", At);

    private static FlowQuestionEntry Question(int n)
        => new(
            FlowQuestionIds.Of(n),
            "open",
            "pause",
            At,
            [],
            FlowQuestions.WithAnIdea([new FlowQuestionOption("go", "go on"), new FlowQuestionOption("stay", "stay here")]),
            [],
            RaisedBy: new FlowQuestionRaisedBy("step", "one"),
            ProblemShown: new FlowQuestionProblem("What it is."),
            Recommendation: FlowRecommendation.NotSought,
            Type: FlowQuestions.How);

    private static FlowUpdateEntry Update(int n)
        => new(FlowUpdateIds.Of(n), FlowUpdateCauses.Amendment, FlowUpdateStates.Done, At, Amendment: "What it is.");

    private static FlowAffectedTests Affected(int n) => new(string.Create(CultureInfo.InvariantCulture, $"k{n}"), ["A.1"], "one", At);

    private static OrchestratorLayout Run(string directory) => OrchestratorLayout.Of(new HarnessLayout(directory, directory), "r1");

    private static OrchestratorLayout Begun(TempDirectory temp)
    {
        var run = Run(temp.Path);
        Directory.CreateDirectory(run.Directory);
        return run;
    }

    private static OrchestrationStore Store(IFileSystem? files = null) => new(files ?? new HarnessFactory().FileSystem, new HarnessFactory().Output);

    private static string[] Lines(string log)
    {
        var text = File.ReadAllText(log);

        Assert.EndsWith("\n", text, StringComparison.Ordinal);
        return text[..^1].Split('\n');
    }

    /// <summary>Every file the run's directory holds by the name of <paramref name="log"/>, whatever its extension.</summary>
    private static string[] FilesOf(string log) => Directory.GetFiles(Path.GetDirectoryName(log)!, Path.GetFileNameWithoutExtension(log) + ".*");

    /// <summary>The ids a line puts, one change of any of the records.</summary>
    private static List<string> Put(string line)
    {
        var change = JsonNode.Parse(line)!.AsObject();

        Assert.Equal(["at", "put"], change.Select(member => member.Key));
        return [.. change["put"]!.AsArray().Select(entry => entry!.AsObject().First(member => member.Key is "id" or "key").Value!.GetValue<string>())];
    }

    /// <summary>
    /// A record a run owns, written inside a section entered with a stop of its own as its log is made, takes that section's
    /// stop for its wait on a program that holds the log's place, and the stop ends the wait with nothing made: never a
    /// make handed none, which would wait past the section's stop for as long as the holder held it. So does a change of the
    /// ledger of folds, the record a change is made of where it is read (<see cref="OrchestrationStore.UpdateFolds"/>).
    /// </summary>
    /// <param name="name">The record's log's name; empty for the ledger of folds.</param>
    [Theory]
    [MemberData(nameof(Names))]
    [InlineData("")]
    public void ARecordMadeInsideASection_EndsItsWaitForAHolderOfItsLogByTheSectionsStop(string name)
    {
        using var temp = new TempDirectory();
        using var stop = new CancellationTokenSource();
        var run = Begun(temp);
        var held = new StoppedWhileHeld(new HarnessFactory().FileSystem, nameof(IFileSystem.WriteAtomic), stop);
        var store = Store(held);
        var log = name.Length == 0 ? run.FoldsFile : Records[name].Log(run);

        _ = Assert.Throws<StoppedLeavingException>(() => store.Exclusively(run, Write, stop.Token));

        // The make of the record's log was the one held, and the section's stop, handed to it, ended its wait.
        Assert.Equal((log, true), (held.Held, held.Stopped));
        Assert.Empty(FilesOf(log));

        int Write()
        {
            if (name.Length == 0)
            {
                _ = store.UpdateFolds(run, _ => new FlowFoldChange(Folds: [new FlowFoldEntry("f1", "rounds#1.items[0].fold", 1, "fold", "builder", FlowFoldEntry.Intended, At, [new FlowFoldPath("src/Home.cs", "written", null)], [])]));
            }
            else
            {
                Records[name].Write(store, run, Records[name].Holding(1, At));
            }

            return 0;
        }
    }

    /// <summary>
    /// The record begins as a log that holds its first line alone; each write of it after is one line, of the entries added
    /// or changed since the one before alone, whole; one that changes nothing writes nothing, and tells of nothing; and
    /// another process reads the record whole.
    /// </summary>
    [Theory]
    [MemberData(nameof(Names))]
    public void AWriteOfTheRecord_IsOneLineOfWhatChanged(string name)
    {
        using var temp = new TempDirectory();
        var run = Begun(temp);
        var kept = Records[name];
        var output = Substitute.For<IHarnessOutput>();
        var store = new OrchestrationStore(new HarnessFactory().FileSystem, output);

        kept.Write(store, run, kept.Holding(0, At));

        Assert.Equal(["schema", "run", "log"], JsonNode.Parse(Assert.Single(Lines(kept.Log(run))))!.AsObject().Select(member => member.Key));
        Assert.Equal(kept.Holding(0, default), kept.Read(Store(), run));

        var three = kept.Holding(3, At.AddMinutes(1));
        var changed = kept.Changed(three, 2, "two", At.AddMinutes(2));
        kept.Write(store, run, three);
        kept.Write(store, run, changed);
        kept.Write(store, run, changed);
        kept.Write(store, run, kept.Changed(three, 2, "two", At.AddMinutes(2)));

        var lines = Lines(kept.Log(run));
        var entries = Put(lines[1]);

        Assert.Equal((3, 3), (lines.Length, entries.Count));
        Assert.Equal([entries[1]], Put(lines[2]));
        Assert.Equal(changed, kept.Read(store, run));
        Assert.Equal(changed, kept.Read(Store(), run));
        output.Received(3).Publish(new RecordWritten(kept.Kind, kept.Log(run)));
    }

    /// <summary>
    /// What one change of the record writes, and what is read of its log to write it, is the same at ten entries, at a
    /// thousand and at ten thousand, to the byte: the change's own line, and the log's first, which says it is the same log -
    /// and the steps taken to tell what changed are as many.
    /// </summary>
    [Theory]
    [MemberData(nameof(Names))]
    public void WhatAChangeCosts_IsTheSame_HoweverMuchTheRecordHolds(string name)
    {
        var costs = new List<(long Written, long Read, long Steps)>();

        foreach (var held in new[] { 10, 1_000, 10_000 })
        {
            using var temp = new TempDirectory();
            var run = Begun(temp);
            var kept = Records[name];
            var files = new CountedFiles(new HarnessFactory().FileSystem);
            var store = Store(files);
            var whole = kept.Held(held, At);

            whole.Write(store, run);
            files.Forget();

            var steps = DssHarness.Core.Work.Counted(() => whole.Changed(7, "two", At).Write(store, run));

            costs.Add((files.WrittenTo(name), files.ReadFrom(name), steps));
            Assert.Equal(System.Text.Encoding.UTF8.GetByteCount(Lines(kept.Log(run))[^1]) + 1, files.WrittenTo(name));
        }

        Assert.Single(costs.Distinct());
        Assert.True(costs[0].Read > 0 && costs[0].Steps > 0);
    }

    /// <summary>
    /// A write that failed - as late as at putting its line on the disk, which a write is said to be made only after - leaves
    /// the record as it stood, and the next one writes all that changed since, the change that
    /// failed and its own; so does one after another process wrote the record, which no write takes for its own last.
    /// </summary>
    [Theory]
    [MemberData(nameof(Names))]
    public void WhatAFailedWriteLeftUnsaid_OrAnotherProcessWrote_TheNextWritePutsRight(string name)
    {
        using var temp = new TempDirectory();
        var run = Begun(temp);
        var kept = Records[name];
        var files = new FailingFlushes(new HarnessFactory().FileSystem);
        var store = Store(files);
        var first = kept.Holding(3, At);
        var second = kept.Changed(first, 1, "two", At.AddMinutes(1));
        var third = kept.Changed(second, 2, "three", At.AddMinutes(2));

        kept.Write(store, run, first);
        files.Failing = true;

        Assert.Equal(FailingFlushes.Why, Assert.Throws<IOException>(() => kept.Write(store, run, second)).Message);
        Assert.Equal(first, kept.Read(store, run));

        files.Failing = false;
        kept.Write(store, run, third);

        Assert.Equal(third, kept.Read(Store(), run));
        Assert.Equal(2, Put(Lines(kept.Log(run))[^1]).Count);

        kept.Write(Store(), run, kept.Changed(third, 3, "another's", At.AddMinutes(3)));
        kept.Write(store, run, kept.Changed(third, 1, "four", At.AddMinutes(4)));

        Assert.Equal(kept.Changed(third, 1, "four", At.AddMinutes(4)), kept.Read(Store(), run));
    }

    /// <summary>
    /// A write of a record another program holds for a moment, so that it may not be read, waits until it is let go, each wait
    /// said, and is made: never refused over a program that looks at the file, for the change would be lost with it. One that
    /// only reads the record is answered at once, that it could not be - the log, and an earlier release's document, alike.
    /// </summary>
    [Theory]
    [MemberData(nameof(Names))]
    public void AWriteOfARecordAnotherProgramHolds_WaitsToReadIt_WhereAReaderIsAnsweredAtOnce(string name)
    {
        foreach (var earlier in new[] { false, true })
        {
            using var temp = new TempDirectory();
            var run = Begun(temp);
            var kept = Records[name];
            var (log, first) = (kept.Log(run), kept.Holding(2, At));
            var second = kept.Changed(first, 1, "two", At.AddMinutes(1));

            if (!earlier)
            {
                kept.Write(Store(), run, first);
            }

            var file = earlier ? kept.KeepWhole(log, first) : log;
            var files = new HeldReads(new HarnessFactory().FileSystem, file) { Refusals = 1 };
            var output = Substitute.For<IHarnessOutput>();
            var store = new OrchestrationStore(files, output);

            var refused = Assert.Throws<HarnessException>(() => kept.Read(store, run));

            Assert.Equal(
                (HarnessExit.FileFailed, $"'{file}', {kept.Kind}, could not be read: {HeldReads.Why}. Nothing was changed."),
                (refused.ExitCode, refused.Message));
            output.DidNotReceiveWithAnyArgs().Info(default!, default!);

            files.Refusals = 2;
            kept.Write(store, run, second);

            Assert.Equal(0, files.Refusals);
            output.Received(2).Info(ToolPackage.Id, Arg.Is<string>(line => line.Contains($" for '{log}' to be read for a change of it: another program holds it ({HeldReads.Why})", StringComparison.Ordinal)));
            Assert.Equal(second, kept.Read(Store(), run));
        }
    }

    /// <summary>
    /// A record's log made where none stands is made outside the gate a read of this process takes: a read of the record
    /// outside every section, made from another thread while the make waits - for a program that holds the log's place, as a
    /// scanner would - is answered at once, never kept waiting on what the make waits on, and answers what stands then: no
    /// record, for the log is not there yet. Red on revert once the read has waited a minute.
    /// </summary>
    [Theory]
    [MemberData(nameof(Names))]
    public void AReadWhileTheRecordsLogIsMade_IsAnsweredAtOnce(string name)
    {
        using var temp = new TempDirectory();
        using var answered = new ManualResetEventSlim();
        var run = Begun(temp);
        var kept = Records[name];
        var first = kept.Holding(2, At);
        OrchestrationStore? store = null;
        TestThread? reader = null;
        bool? atOnce = null;
        Value? found = null;
        var files = new FirstPutWaits(
            new HarnessFactory().FileSystem,
            kept.Log(run),
            () =>
            {
                // The make's put waits, and a read is made from another thread meanwhile.
                reader = TestThread.Start(() =>
                {
                    found = kept.Found(store!, run);
                    answered.Set();
                });
                atOnce = answered.Wait(TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken);
            });
        store = Store(files);

        kept.Write(store, run, first);

        Assert.True(reader!.Join(TimeSpan.FromMinutes(1)), "the read never ended");
        Assert.True(atOnce, "the read waited for the make");
        // The make's put had not been made when the read was: the run held no record of it yet.
        Assert.Null(found);
        Assert.Equal(first, kept.Read(Store(), run));
    }

    /// <summary>The real file system, but that the first whole write of <paramref name="path"/> runs <paramref name="first"/> before it is made: what is done while the write waits.</summary>
    /// <param name="inner">The file system every member passes through to.</param>
    /// <param name="path">The file whose first whole write waits.</param>
    /// <param name="first">What is done as it waits.</param>
    private sealed class FirstPutWaits(IFileSystem inner, string path, Action first) : PassThroughFileSystem(inner)
    {
        private Action? _first = first;

        public override void WriteAtomic(string other, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (string.Equals(other, path, StringComparison.Ordinal))
            {
                Interlocked.Exchange(ref _first, null)?.Invoke();
            }

            base.WriteAtomic(other, write, cancellationToken);
        }
    }

    /// <summary>A log taken away under the engine is made again by its next write, whole: a record its owner holds is never lost by its file.</summary>
    [Theory]
    [MemberData(nameof(Names))]
    public void ALogTakenAway_IsMadeAgainWhole(string name)
    {
        using var temp = new TempDirectory();
        var run = Begun(temp);
        var kept = Records[name];
        var store = Store();
        var first = kept.Holding(3, At);
        var second = kept.Changed(first, 2, "two", At.AddMinutes(1));

        kept.Write(store, run, first);
        File.Delete(kept.Log(run));
        kept.Write(store, run, second);

        Assert.Equal(second, kept.Read(Store(), run));
        Assert.Equal(2, Lines(kept.Log(run)).Length);
    }

    /// <summary>
    /// What an earlier release wrote whole, in that release's words, is read as this one says it, and no read of it writes anything; the first write turns it,
    /// in one file made whole - the record with the change in it - and takes the document away; and the record is named
    /// where it stands, before and after. One cut off before the log stands leaves the document the record; one cut off
    /// after it leaves both, and the log the record, the document taken away by the next write.
    /// </summary>
    [Theory]
    [MemberData(nameof(Names))]
    public void WhatAnEarlierReleaseWroteWhole_IsRead_AndTurnedByTheFirstWrite(string name)
    {
        using var temp = new TempDirectory();
        var run = Begun(temp);
        var kept = Records[name];
        var log = kept.Log(run);
        var first = kept.Holding(3, At);
        var second = kept.Changed(first, 2, "two", At.AddMinutes(1));
        var document = kept.KeepWhole(log, first);
        var written = File.ReadAllText(document);

        Assert.Equal(Path.ChangeExtension(log, ".json"), document);
        Assert.Equal(first, kept.Read(Store(), run));
        Assert.Equal(document, Store().StandsIn(log));
        Assert.Equal([document], FilesOf(log));

        _ = Assert.Throws<EntryLogTests.CutOffException>(() => kept.Write(Store(new EntryLogTests.CutAt(new HarnessFactory().FileSystem, EntryLogTests.Act.Put)), run, second));

        Assert.Equal([document], FilesOf(log));
        Assert.Equal(written, File.ReadAllText(document));

        _ = Assert.Throws<EntryLogTests.CutOffException>(() => kept.Write(Store(new EntryLogTests.CutAt(new HarnessFactory().FileSystem, EntryLogTests.Act.Delete)), run, second));

        Assert.Equal(2, Lines(log).Length);
        Assert.Equal(3, Put(Lines(log)[1]).Count);
        Assert.True(File.Exists(document));
        Assert.Equal(log, Store().StandsIn(log));
        Assert.Equal(second, kept.Read(Store(), run));

        var third = kept.Changed(second, 1, "three", At.AddMinutes(2));
        kept.Write(Store(), run, third);

        Assert.False(File.Exists(document));
        Assert.Equal(3, Lines(log).Length);
        Assert.Equal(third, kept.Read(Store(), run));
    }

    /// <summary>The first write over what an earlier release wrote whole leaves no document beside the log it makes.</summary>
    [Theory]
    [MemberData(nameof(Names))]
    public void ATurnedRecord_LeavesNoDocumentBesideItsLog(string name)
    {
        using var temp = new TempDirectory();
        var run = Begun(temp);
        var kept = Records[name];
        var first = kept.Holding(3, At);

        _ = kept.KeepWhole(kept.Log(run), first);
        kept.Write(Store(), run, first);

        Assert.Equal([kept.Log(run)], FilesOf(kept.Log(run)));
        Assert.Equal(first, kept.Read(Store(), run));
    }

    /// <summary>A record that would not read back is the engine's fault, said before any log is made of it.</summary>
    [Fact]
    public void ARecordThatWouldNotReadBack_IsNeverMade()
    {
        using var temp = new TempDirectory();
        var run = Begun(temp);

        Assert.Equal(
            $"Refusing to write '{run.PreExistingIssuesFile}', which would not read back: ids are pe-<n>, in the order added.",
            Assert.Throws<InvalidOperationException>(() => Store().WritePreExistingIssues(run, new PreExistingIssuesFile(1, "r1", At, [Issue(2)]))).Message);
        Assert.Empty(FilesOf(run.PreExistingIssuesFile));

        Assert.Equal(
            $"Refusing to write '{run.NextRoundFile}', which would not read back: ids are nx-<n>, in the order added.",
            Assert.Throws<InvalidOperationException>(() => Store().WriteNextRound(run, new FlowNextRoundFile(1, "r1", At, [Next(2)]))).Message);
        Assert.Empty(FilesOf(run.NextRoundFile));
    }

    /// <summary>
    /// A line of the issues a run found and left, or of those it owes its next round, puts one or more, each right by itself
    /// and held already or the next by its id; any other is refused, as it is written and as it is read.
    /// </summary>
    [Fact]
    public void ALineOfTheRunsIssues_PutsSome_EachRightAndInItsPlace()
    {
        var left = new PreExistingIssuesFile(1, "r1", At, [Issue(1)]);
        var owed = new FlowNextRoundFile(1, "r1", At, [Next(1)]);
        var wrong = (Left: Issue(2) with { Title = " " }, Owed: Next(2) with { Title = " " });

        Assert.NotNull(wrong.Left.Problem());
        Assert.NotNull(wrong.Owed.Problem());

        Assert.Equal(
            ["it makes and changes nothing", wrong.Left.Problem(), "ids are pe-<n>, in the order added", "ids are pe-<n>, in the order added", null],
            new PreExistingIssue[][] { [], [wrong.Left], [Issue(3)], [Issue(2), Issue(2)], [Issue(1), Issue(2)] }.Select(put => new PreExistingIssuesChange(At, put).Problem(left)));
        Assert.Equal(
            ["it makes and changes nothing", wrong.Owed.Problem(), "ids are nx-<n>, in the order added", "ids are nx-<n>, in the order added", null],
            new FlowNextIssue[][] { [], [wrong.Owed], [Next(3)], [Next(2), Next(2)], [Next(1), Next(2)] }.Select(put => new FlowNextRoundChange(At, put).Problem(owed)));
    }

    /// <summary>One value of a record, held as its engine holds it, to be changed and written.</summary>
    private interface IHeld
    {
        /// <summary>The value with its <paramref name="n"/>-th entry saying <paramref name="said"/>, changed at <paramref name="at"/>.</summary>
        IHeld Changed(int n, string said, DateTimeOffset at);

        /// <summary>Writes the value.</summary>
        void Write(OrchestrationStore store, OrchestratorLayout run);
    }

    /// <summary>One record of a run, its values told by the text of them, which holds every member each has.</summary>
    private abstract class Kept(string kind, Func<OrchestratorLayout, string> log)
    {
        /// <summary>What the record is, as what is told of its writes names it.</summary>
        public string Kind { get; } = kind;

        /// <summary>Where a run keeps the record's log.</summary>
        public string Log(OrchestratorLayout run) => log(run);

        /// <summary>The record of <paramref name="count"/> entries.</summary>
        public abstract Value Holding(int count, DateTimeOffset at);

        /// <summary><see cref="Holding"/>, to be written, its text never made.</summary>
        public abstract IHeld Held(int count, DateTimeOffset at);

        /// <summary><paramref name="value"/> with its <paramref name="n"/>-th entry changed.</summary>
        public abstract Value Changed(Value value, int n, string said, DateTimeOffset at);

        /// <summary>The record as the run's file says it.</summary>
        public Value Read(OrchestrationStore store, OrchestratorLayout run)
            => Found(store, run) ?? throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"no record stands at '{Log(run)}'"));

        /// <summary>The record as the run's file says it, or null where the run holds none.</summary>
        public abstract Value? Found(OrchestrationStore store, OrchestratorLayout run);

        /// <summary>Writes <paramref name="value"/>.</summary>
        public void Write(OrchestrationStore store, OrchestratorLayout run, Value value) => value.Held.Write(store, run);

        /// <summary><paramref name="value"/> as every release up to 0.7.2 kept it; answers the document.</summary>
        public abstract string KeepWhole(string log, Value value);
    }

    /// <summary>One value of a record, equal to another of the same text.</summary>
    private sealed class Value(IHeld held, string text) : IEquatable<Value>
    {
        public IHeld Held { get; } = held;

        public bool Equals(Value? other) => other is not null && string.Equals(ToString(), other.ToString(), StringComparison.Ordinal);

        public override bool Equals(object? obj) => Equals(obj as Value);

        public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(ToString());

        public override string ToString() => text;
    }

    /// <summary><see cref="Kept"/> of one record.</summary>
    private sealed class Kept<T>(
        string kind,
        Func<OrchestratorLayout, string> log,
        Func<int, DateTimeOffset, T> holding,
        Func<T, int, string, DateTimeOffset, T> changed,
        Func<OrchestrationStore, OrchestratorLayout, T?> read,
        Action<OrchestrationStore, OrchestratorLayout, T> write,
        Func<string, T, string>? keepWhole = null) : Kept(kind, log)
        where T : class
    {
        public override Value Holding(int count, DateTimeOffset at) => Of(holding(count, at));

        public override IHeld Held(int count, DateTimeOffset at) => new Holds(this, holding(count, at));

        public override Value Changed(Value value, int n, string said, DateTimeOffset at) => Of(changed(((Holds)value.Held).File, n, said, at));

        public override Value? Found(OrchestrationStore store, OrchestratorLayout run) => read(store, run) is { } file ? Of(file) : null;

        public override string KeepWhole(string log, Value value) => keepWhole?.Invoke(log, ((Holds)value.Held).File) ?? EarlierRelease.KeepWhole(log, ((Holds)value.Held).File);

        private Value Of(T file) => new(new Holds(this, file), JsonSerializer.Serialize(file, JsonStateFile.LineOptions));

        private sealed record Holds(Kept<T> Record, T File) : IHeld
        {
            public IHeld Changed(int n, string said, DateTimeOffset at) => this with { File = Record.ChangedOf(File, n, said, at) };

            public void Write(OrchestrationStore store, OrchestratorLayout run) => Record.Write(store, run, File);
        }

        private T ChangedOf(T file, int n, string said, DateTimeOffset at) => changed(file, n, said, at);

        private void Write(OrchestrationStore store, OrchestratorLayout run, T file) => write(store, run, file);
    }
}
