using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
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
/// A record of a run kept as a log of its changes, held through the one the run keeps of its folds: one change is one
/// line, at the same cost however much the record holds; whole or not at all; read on from where it was read to; and what
/// an earlier release wrote whole read for ever, and turned by the first change of it.
/// </summary>
public sealed class EntryLogTests
{
    private static readonly DateTimeOffset At = new(2026, 10, 22, 12, 0, 0, TimeSpan.Zero);

    private static readonly string Left = new('a', 64);

    private static readonly string Head = new('1', 40);

    private static readonly string Made = new('2', 40);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static OrchestratorLayout Run(TempDirectory temp)
    {
        var run = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        Directory.CreateDirectory(run.Directory);
        return run;
    }

    /// <summary>A store of its own over the run's files: another process's, for what it remembers.</summary>
    private static OrchestrationStore Store(IFileSystem? files = null) => new(files ?? new HarnessFactory().FileSystem, new HarnessFactory().Output);

    private static FoldLedger Ledger(OrchestrationStore store) => new(store, new HarnessFactory().FileSystem, new ManualClock(At));

    /// <summary>The <paramref name="n"/>-th fold of a run: applied, its one path changed and owed to a commit.</summary>
    private static FlowFoldEntry Fold(int n, string agent = "a1")
        => new(FlowFoldEntry.IdOf(n), "fold", 1, "fold", agent, FlowFoldEntry.Applied, At, [new FlowFoldPath(Of(n), "written", null, Left, Changed: true)], [], SettledAt: At);

    private static string Of(int n) => string.Create(CultureInfo.InvariantCulture, $"src/{n}.txt");

    private static List<FlowFoldEntry> Folds(int count) => [.. Enumerable.Range(1, count).Select(n => Fold(n))];

    private static string[] Lines(OrchestratorLayout run)
    {
        var text = File.ReadAllText(run.FoldsFile);

        Assert.EndsWith("\n", text, StringComparison.Ordinal);
        return text[..^1].Split('\n');
    }

    private static string Unreadable(string path, string why)
        => $"'{path}' is {OrchestrationStore.FoldsKind}, and does not read as one: {why}. Nothing was changed: a record is never guessed at.";

    /// <summary>
    /// The log's first line says its schema, whose it is and which log it is; each change after it is one line, which holds
    /// the entries it makes or changes alone, whole; the changes are told where they were written; and another process
    /// reads what they come to.
    /// </summary>
    [Fact]
    public void AChangeOfTheRecord_IsOneLineOfItsLog()
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var output = Substitute.For<IHarnessOutput>();
        var store = new OrchestrationStore(new HarnessFactory().FileSystem, output);

        _ = store.UpdateFolds(run, _ => new FlowFoldChange(Folds: Folds(3)));
        Ledger(store).Graphed(run, ["f2"]);
        _ = Ledger(store).Move(run, instance: null, "a1", ["b.txt"], told: null);

        var lines = Lines(run).Select(line => JsonNode.Parse(line)!.AsObject()).ToList();

        Assert.Equal(4, lines.Count);
        Assert.Equal(["schema", "run", "log"], lines[0].Select(member => member.Key));
        Assert.Equal((2, "r1", 32), (lines[0]["schema"]!.GetValue<int>(), lines[0]["run"]!.GetValue<string>(), lines[0]["log"]!.GetValue<string>().Length));
        Assert.Equal(["folds"], lines[1].Select(member => member.Key));
        Assert.Equal(["f1", "f2", "f3"], lines[1]["folds"]!.AsArray().Select(fold => fold!["id"]!.GetValue<string>()));
        Assert.Equal(["folds"], lines[2].Select(member => member.Key));
        Assert.Equal(("f2", true), (Assert.Single(lines[2]["folds"]!.AsArray())!["id"]!.GetValue<string>(), lines[2]["folds"]![0]!["graphed"]!.GetValue<bool>()));
        Assert.Equal(["moves"], lines[3].Select(member => member.Key));
        Assert.Equal("m1", Assert.Single(lines[3]["moves"]!.AsArray())!["id"]!.GetValue<string>());
        output.Received(3).Publish(new RecordWritten(OrchestrationStore.FoldsKind, run.FoldsFile));

        var read = Store().ReadFolds(run)!;

        Assert.Equal(("r1", 3, 0, 1), (read.Run, read.Folds.Count, read.Commits.Count, read.Moves.Count));
        Assert.Null(read.Problem());
        Assert.Equal([null, true, null], read.Folds.Select(fold => fold.Graphed));
        Assert.Equal("f3", read.Moves[0].After);
    }

    /// <summary>A change that changes nothing writes nothing: no line, and no log where there was none.</summary>
    [Fact]
    public void AChangeOfNothing_WritesNothing()
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var store = Store();

        Assert.Empty(store.UpdateFolds(run, _ => null).Folds);
        Assert.False(File.Exists(run.FoldsFile));
        Assert.Null(store.ReadFolds(run));

        _ = store.UpdateFolds(run, _ => new FlowFoldChange(Folds: Folds(2)));
        Ledger(store).Graphed(run, ["f1"]);
        var written = File.ReadAllText(run.FoldsFile);

        Ledger(store).Graphed(run, ["f1"]);
        Ledger(store).Ignored(run, [Of(1), Of(2)], new HashSet<string>());

        Assert.Equal(written, File.ReadAllText(run.FoldsFile));
    }

    /// <summary>
    /// What one change of the record writes, and what it and the next reader read of the log, is the same at ten folds, at a
    /// thousand and at ten thousand, to the byte: the change's own line, and the log's first, which says it is the same log.
    /// </summary>
    [Fact]
    public void WhatAChangeCosts_IsTheSame_HoweverMuchTheRecordHolds()
    {
        var costs = new List<(long Written, long ReadToWrite, long ReadByTheNext)>();

        foreach (var held in new[] { 10, 1_000, 10_000 })
        {
            using var temp = new TempDirectory();
            var run = Run(temp);
            var files = new CountedFiles(new HarnessFactory().FileSystem);
            var store = Store(files);

            _ = store.UpdateFolds(run, _ => new FlowFoldChange(Folds: Folds(held)));
            files.Forget();

            Ledger(store).Graphed(run, ["f1"]);
            var (written, read) = (files.WrittenTo(OrchestratorLayout.FoldsFileName), files.ReadFrom(OrchestratorLayout.FoldsFileName));
            files.Forget();

            Assert.True(store.ReadFolds(run)!.Of("f1")!.Graphed);
            Assert.Equal(held, store.ReadFolds(run)!.Folds.Count);
            costs.Add((written, read, files.ReadFrom(OrchestratorLayout.FoldsFileName)));
            Assert.Equal(Encoding.UTF8.GetByteCount(Lines(run)[^1]) + 1, written);
        }

        Assert.Single(costs.Distinct());
        Assert.True(costs[0].ReadToWrite > 0 && costs[0].ReadByTheNext > 0);
    }

    /// <summary>
    /// Two processes of one run - its engine, and a person's command - each write over what the other wrote: each change is
    /// made from the record as the log says it then, so no id is given twice and nothing either wrote is lost.
    /// </summary>
    [Fact]
    public async Task TwoWritersOfOneRun_KeepEachOthersChanges()
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var (engine, command) = (Store(), Store());

        _ = engine.UpdateFolds(run, _ => new FlowFoldChange(Folds: Folds(1)));
        Assert.Equal("m1", Ledger(command).Move(run, null, "a1", ["b.txt"], told: null));
        Assert.Equal("m2", Ledger(engine).Move(run, null, "a1", ["c.txt"], told: null));
        Assert.Equal(["m1", "m2"], command.ReadFolds(run)!.Moves.Select(move => move.Id));

        var given = await Task.WhenAll(Enumerable.Range(0, 40).Select(n => Task.Run(() => Ledger(n % 2 == 0 ? engine : command).Move(run, null, "a1", ["d.txt"], told: null), Token)));

        Assert.Equal(Enumerable.Range(3, 40).Select(FlowOwnMove.IdOf), given.OrderBy(id => int.Parse(id[1..], CultureInfo.InvariantCulture)));
        Assert.All(new[] { engine, command, Store() }, store => Assert.Equal(Enumerable.Range(1, 42).Select(FlowOwnMove.IdOf), store.ReadFolds(run)!.Moves.Select(move => move.Id)));
    }

    /// <summary>
    /// A commit made and each path of each fold it took are one line, so a crash that cuts it off leaves the commit staged
    /// and every path owed, wherever in the line it came, and never some of them.
    /// </summary>
    [Fact]
    public void ACommitAndTheFoldsItTook_AreThereWhole_OrNotAtAll()
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var store = Store();
        var ledger = Ledger(store);

        _ = store.UpdateFolds(run, _ => new FlowFoldChange(Folds: Folds(1_000)));
        var commit = ledger.Staging(run, "commit", 1, Head, [.. Enumerable.Range(1, 1_000).Select(n => new FlowCommitPath(Of(n), Left))], [.. Enumerable.Range(1, 1_000).Select(FlowFoldEntry.IdOf)]);
        var before = new FileInfo(run.FoldsFile).Length;
        var lines = Lines(run).Length;

        ledger.Committed(run, commit, Made);
        var written = File.ReadAllBytes(run.FoldsFile);

        Assert.Equal(lines + 1, Lines(run).Length);

        foreach (var cut in new[] { before + 1, before + ((written.Length - before) / 2), written.Length - 1 })
        {
            File.WriteAllBytes(run.FoldsFile, written[..(int)cut]);
            var left = Store().ReadFolds(run)!;

            Assert.Equal((FlowCommitEntry.Staged, (string?)null), (left.CommitOf(commit)!.State, left.CommitOf(commit)!.Sha));
            Assert.Equal(1_000, FoldLedger.OwedPaths(left).Count);
        }

        File.WriteAllBytes(run.FoldsFile, written);
        var whole = Store().ReadFolds(run)!;

        Assert.Equal((FlowCommitEntry.Committed, Made), (whole.CommitOf(commit)!.State, whole.CommitOf(commit)!.Sha));
        Assert.Empty(FoldLedger.OwedPaths(whole));
        Assert.All(whole.Folds, fold => Assert.Equal(commit, fold.Paths[0].Committed));
    }

    /// <summary>
    /// A torn last line - what a crash left, or what another process is writing now - is set aside by a reader that has read
    /// the log before and by one that has not, and changes nothing on the disk; the next change cuts it, and is read by both.
    /// So is the line a power loss came back with whole but for a page of it that never reached the disk, which holds NULs.
    /// </summary>
    [Theory]
    [InlineData("{\"folds\":[{\"id\":\"f2\",")]
    [InlineData("{\"folds\":[{\"id\":\"f2\",\0\0\0\0")]
    [InlineData("{\"folds\":[{\"id\":\"f2\",\0\0\0\0}]}\n")]
    [InlineData("\0\0\0\0\0\0\0\0\n")]
    public void ATornLine_IsSetAside_AndCutByTheNextChange(string left)
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var store = Store();

        _ = store.UpdateFolds(run, _ => new FlowFoldChange(Folds: Folds(1)));
        var whole = File.ReadAllText(run.FoldsFile);
        File.AppendAllText(run.FoldsFile, left);

        Assert.Equal(["f1"], store.ReadFolds(run)!.Folds.Select(fold => fold.Id));
        Assert.Equal(["f1"], Store().ReadFolds(run)!.Folds.Select(fold => fold.Id));
        Assert.Equal(whole + left, File.ReadAllText(run.FoldsFile));

        _ = Ledger(store).Move(run, null, "a1", ["b.txt"], told: null);

        Assert.StartsWith(whole + "{\"moves\":[{", File.ReadAllText(run.FoldsFile), StringComparison.Ordinal);
        Assert.Equal(3, Lines(run).Length);
        Assert.Equal((1, 1), (Store().ReadFolds(run)!.Folds.Count, Store().ReadFolds(run)!.Moves.Count));
    }

    /// <summary>
    /// A run deleted and begun again under its name keeps another log at the same path: what was read of the first is never
    /// taken for the second's, however alike the two are, for the log's first line says which it is.
    /// </summary>
    [Fact]
    public void ALogMadeAgainUnderItsName_IsReadAnew()
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var store = Store();

        _ = store.UpdateFolds(run, _ => new FlowFoldChange(Folds: [Fold(1, "a1")]));
        var first = new FileInfo(run.FoldsFile).Length;

        File.Delete(run.FoldsFile);
        _ = Store().UpdateFolds(run, _ => new FlowFoldChange(Folds: [Fold(1, "a2")]));

        Assert.Equal(first, new FileInfo(run.FoldsFile).Length);
        Assert.Equal("a2", store.ReadFolds(run)!.Folds[0].Agent);

        File.Delete(run.FoldsFile);

        Assert.Null(store.ReadFolds(run));
    }

    /// <summary>
    /// A log its owner makes again, once the one before is taken away - a run deleted and begun again under its name - is a
    /// new log: its first line names an id of its own, never the one before's, so a reader that read the first tells it by
    /// that id (<c>EntryLog.Newest</c>) whatever its lines. Red where a make keeps the id the log before it had.
    /// </summary>
    [Fact]
    public void ALogItsOwnerMakesAgain_IsANewLog_UnderAnIdOfItsOwn()
    {
        using var temp = new TempDirectory();
        var run = Run(temp);

        _ = Store().UpdateFolds(run, _ => new FlowFoldChange(Folds: [Fold(1, "a1")]));
        var first = File.ReadAllText(run.FoldsFile);

        File.Delete(run.FoldsFile);
        _ = Store().UpdateFolds(run, _ => new FlowFoldChange(Folds: [Fold(1, "a2")]));

        var made = File.ReadAllText(run.FoldsFile);
        Assert.Equal(first.Length, made.Length);
        Assert.NotEqual(LogOf(first), LogOf(made));
        Assert.Equal(32, LogOf(made).Length);
    }

    /// <summary>
    /// A log made again between a reader's look at its first line and its reading of the lines appended since - the new one
    /// with a line ending where the old one was read to, and more after it - is never read on from as the old one: the
    /// reader asks the id again after the lines, at the same constant cost, and reads the log from its start. Red where the
    /// id is asked before the lines alone, and the new log's later lines are folded into what was read of the old one.
    /// </summary>
    [Fact]
    public void ALogMadeAgainWhileItsNewLinesAreRead_IsToldByItsIdAfterThem_AndReadAnew()
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var files = new MadeAgainAt(new HarnessFactory().FileSystem, run.FoldsFile);
        var store = Store(files);

        _ = store.UpdateFolds(run, _ => new FlowFoldChange(Folds: [Fold(1, "a1")]));
        var read = new FileInfo(run.FoldsFile).Length;
        Assert.Equal("a1", store.ReadFolds(run)!.Folds[0].Agent);

        // The log made again by its owner as the reader opens it for the lines after its place: its first two lines as long
        // as the old one's, so a line ends where the old one was read to, and another change after it.
        files.Arm(3, () =>
        {
            File.Delete(run.FoldsFile);
            _ = Store().UpdateFolds(run, _ => new FlowFoldChange(Folds: [Fold(1, "a2")]));
            Assert.Equal(read, new FileInfo(run.FoldsFile).Length);
            _ = Store().UpdateFolds(run, _ => new FlowFoldChange(Folds: [Fold(2, "a2")]));
        });

        var folds = store.ReadFolds(run)!.Folds;

        Assert.True(files.Acted);
        Assert.Equal([("f1", "a2"), ("f2", "a2")], folds.Select(fold => (fold.Id, fold.Agent)));
    }

    /// <summary>
    /// A log read from its start by a store that kept nothing of it, and made again as its id is asked after the lines -
    /// the last open of a reading from its start - is read again under the id it says now: the look after the lines holds
    /// a reading from the start as it holds one from a kept place. The look after the lines is placed by what a reading
    /// from the start is - two looks at the id, each its schema alone and then its head, around the head read again and its
    /// lines - never by a count the reading under test makes. Red where a reading from the start asks the log's id before
    /// its lines alone (EntryLog.Newest through LogId.Steady).
    /// </summary>
    [Fact]
    public void ALogMadeAgainAsItsIdIsAskedAfterItsLinesReadFromItsStart_IsReadAnew()
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        _ = Store().UpdateFolds(run, _ => new FlowFoldChange(Folds: [Fold(1, "a1")]));

        // A reading from the start opens the log seven times: the look before (its schema alone, its head), the head read
        // again and the lines, and the look after (its schema alone, its head) - the sixth open the first of the look after.
        const int lookAfter = 6;
        var counted = new MadeAgainAt(new HarnessFactory().FileSystem, run.FoldsFile);
        Assert.Equal("a1", Store(counted).ReadFolds(run)!.Folds[0].Agent);
        Assert.Equal(lookAfter + 1, counted.Opens);

        var files = new MadeAgainAt(new HarnessFactory().FileSystem, run.FoldsFile);
        files.Arm(lookAfter, () =>
        {
            File.Delete(run.FoldsFile);
            _ = Store().UpdateFolds(run, _ => new FlowFoldChange(Folds: [Fold(1, "a2"), Fold(2, "a2")]));
        });

        var folds = Store(files).ReadFolds(run)!.Folds;

        Assert.True(files.Acted);
        Assert.Equal([("f1", "a2"), ("f2", "a2")], folds.Select(fold => (fold.Id, fold.Agent)));
    }

    /// <summary>
    /// A log the rows write again as an earlier release would have written it (<c>EarlierRelease.WrittenAgain</c>, which
    /// names a run's records as a release up to 0.7.2 named them) is a new log, as one the harness makes again is: a store
    /// that read the old one tells it by its id and reads it from its start, and a step's stream stands with no id beside
    /// it, as that release kept none. Red where the rows write a log in place under the id a store read it by.
    /// </summary>
    [Fact]
    public void ALogTheRowsWriteAgainAsAnEarlierReleaseWould_IsANewLog_ToAStoreThatReadItBefore()
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var store = Store();

        _ = store.UpdateFolds(run, _ => new FlowFoldChange(Folds: [Fold(1, "a1")]));
        Assert.Equal("a1", store.ReadFolds(run)!.Folds[0].Agent);
        var before = File.ReadAllText(run.FoldsFile);

        EarlierRelease.WrittenAgain(run.FoldsFile, before.Replace("\"a1\"", "\"a2\"", StringComparison.Ordinal));

        var after = File.ReadAllText(run.FoldsFile);
        Assert.NotEqual(LogOf(before), LogOf(after));
        Assert.Equal("a2", store.ReadFolds(run)!.Folds[0].Agent);

        var step = Path.Combine(temp.Path, "step");
        StoredStream.Open(new HarnessFactory().FileSystem, step, new Masking()).Dispose();
        Assert.True(File.Exists(Path.Combine(step, StoredStream.LogIdFileName)));

        EarlierRelease.WrittenAgain(Path.Combine(step, StoredStream.FileName), string.Empty);

        Assert.False(File.Exists(Path.Combine(step, StoredStream.LogIdFileName)));
    }

    /// <summary>The id the first line of a log's text names.</summary>
    private static string LogOf(string text) => JsonNode.Parse(text[..text.IndexOf('\n', StringComparison.Ordinal)])!["log"]!.GetValue<string>();

    /// <summary>
    /// A record is read as it stands where it changes between two looks at it: turned by its first write, which puts the log
    /// in its place and takes an earlier release's document away, after the reader looked for the one and before it looks for
    /// the other - the log is looked for again; and a log taken away with its run between the look and the read, or at any
    /// open the reading makes of it - its first line's, its changes', the look at its id after them - is no record, and no
    /// failure to read one, for a reader that read it before as for one that did not. Red where the log gone between its
    /// first line and its changes is a log cut short (EntryLog.Read).
    /// </summary>
    [Fact]
    public void ARecordTurned_OrTakenAway_BetweenTwoLooksAtIt_IsReadAsItStands()
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var document = EarlierRelease.KeepWhole(run.FoldsFile, new FlowFoldLedgerFile(1, "r1", Folds(1)));
        var turned = Store(new BetweenLooks(new HarnessFactory().FileSystem, document, () => Store().UpdateFolds(run, _ => new FlowFoldChange(Folds: [Fold(2)]))));

        Assert.Equal(["f1", "f2"], turned.ReadFolds(run)!.Folds.Select(fold => fold.Id));
        Assert.False(File.Exists(document));

        Assert.Null(Store(new BetweenLooks(new HarnessFactory().FileSystem, run.FoldsFile, () => File.Delete(run.FoldsFile))).ReadFolds(run));
        Assert.False(File.Exists(run.FoldsFile));

        foreach (var readBefore in new[] { false, true })
        {
            var opens = ReadWithTheLogGoneAt(open: 0, readBefore).Opens;
            Assert.True(opens > 2, $"{opens} opens");

            foreach (var open in Enumerable.Range(1, opens))
            {
                var (read, acted, _) = ReadWithTheLogGoneAt(open, readBefore);
                Assert.Equal((null, true), (read, acted));
            }
        }

        // What a store reads of a log of one change, taken away as the reading opens it for the given time - never, where 0.
        (string? Read, bool Acted, int Opens) ReadWithTheLogGoneAt(int open, bool readBefore)
        {
            _ = Store().UpdateFolds(run, _ => new FlowFoldChange(Folds: Folds(1)));
            var gone = new MadeAgainAt(new HarnessFactory().FileSystem, run.FoldsFile);
            var store = Store(gone);

            if (readBefore)
            {
                _ = store.ReadFolds(run);
            }

            var before = gone.Opens;

            if (open > 0)
            {
                gone.Arm(open, () => File.Delete(run.FoldsFile));
            }

            var read = store.ReadFolds(run) is { } ledger ? string.Join(", ", ledger.Folds.Select(fold => fold.Id)) : null;
            File.Delete(run.FoldsFile);
            return (read, gone.Acted, gone.Opens - before);
        }
    }

    /// <summary>
    /// A log that holds less than was read of it, or other lines at the place the reading stopped, is read from its start:
    /// what is remembered is never held against what the log says.
    /// </summary>
    [Fact]
    public void ALogThatHoldsLessThanWasReadOfIt_IsReadFromItsStart()
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var store = Store();

        _ = store.UpdateFolds(run, _ => new FlowFoldChange(Folds: Folds(1)));
        var one = File.ReadAllText(run.FoldsFile);
        _ = store.UpdateFolds(run, _ => new FlowFoldChange(Folds: [Fold(2)]));

        File.WriteAllText(run.FoldsFile, one);

        Assert.Equal(["f1"], store.ReadFolds(run)!.Folds.Select(fold => fold.Id));
        Assert.Equal("m1", Ledger(store).Move(run, null, "a1", ["b.txt"], told: null));
        Assert.Equal(("f1", 1), (Store().ReadFolds(run)!.Moves[0].After, Store().ReadFolds(run)!.Folds.Count));
    }

    /// <summary>
    /// What an earlier release wrote whole is read as it stands, and no read of it writes anything; the first change turns
    /// it - the log made, every entry of the document one line, the change the next - and takes the document away; and the
    /// record is named where it stands, before and after.
    /// </summary>
    [Fact]
    public void WhatAnEarlierReleaseWroteWhole_IsRead_AndTurnedByTheFirstChange()
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var document = EarlierRelease.KeepWhole(run.FoldsFile, new FlowFoldLedgerFile(1, "r1", Folds(3)));
        var written = File.ReadAllText(document);
        var store = Store();

        Assert.Equal(Path.Combine(run.Directory, "folds.json"), document);
        Assert.Equal(["f1", "f2", "f3"], store.ReadFolds(run)!.Folds.Select(fold => fold.Id));
        Assert.Equal(document, store.StandsIn(run.FoldsFile));
        Assert.Equal([document], Directory.GetFiles(run.Directory));
        Assert.Equal(written, File.ReadAllText(document));

        Assert.Equal("m1", Ledger(store).Move(run, null, "a1", ["b.txt"], told: null));

        Assert.False(File.Exists(document));
        Assert.Equal(run.FoldsFile, store.StandsIn(run.FoldsFile));
        var lines = Lines(run).Select(line => JsonNode.Parse(line)!.AsObject()).ToList();
        Assert.Equal(3, lines.Count);
        Assert.Equal(["folds"], lines[1].Select(member => member.Key));
        Assert.Equal(3, lines[1]["folds"]!.AsArray().Count);
        Assert.Equal(["moves"], lines[2].Select(member => member.Key));
        Assert.Equal((3, "f3"), (Store().ReadFolds(run)!.Folds.Count, Store().ReadFolds(run)!.Moves[0].After));
    }

    /// <summary>
    /// A log made of what an earlier release wrote whole is on the disk, every byte of it, before it stands, and it stands
    /// before the document goes - by the change of one who reads the record anew as by the write of one who holds it whole -
    /// so no power loss leaves neither, nor a log without its lines that the document beside it is never read for.
    /// </summary>
    [Fact]
    public void TheLogMadeOfAnEarlierReleasesDocument_IsOnTheDisk_BeforeItStands_AndBeforeTheDocumentGoes()
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var files = new PutsSeen(new HarnessFactory().FileSystem);
        var store = Store(files);

        _ = EarlierRelease.KeepWhole(run.FoldsFile, new FlowFoldLedgerFile(1, "r1", Folds(2)));
        _ = EarlierRelease.KeepWhole(run.QuestionsFile, FlowQuestionsFile.Begun("r1"));

        _ = Ledger(store).Move(run, null, "a1", ["b.txt"], told: null);
        var made = Encoding.UTF8.GetByteCount(string.Join('\n', Lines(run)[..2]) + "\n");

        Assert.Equal([$"folds.jsonl on the disk, {made.ToString(CultureInfo.InvariantCulture)} bytes", "folds.jsonl put", "folds.json removed"], files.Done);

        files.Done.Clear();
        store.WriteFlowQuestions(run, FlowQuestionsFile.Begun("r1"));

        Assert.Equal(
            [$"questions.jsonl on the disk, {new FileInfo(run.QuestionsFile).Length.ToString(CultureInfo.InvariantCulture)} bytes", "questions.jsonl put", "questions.json removed"],
            files.Done);
    }

    /// <summary>A document an earlier release wrote that does not read as one is refused in its own name, and no change is written over it.</summary>
    [Fact]
    public void ADocumentOfAnEarlierReleaseThatDoesNotRead_IsRefusedInItsName_AndNothingIsWrittenOverIt()
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var document = EarlierRelease.KeepWhole(run.FoldsFile, new FlowFoldLedgerFile(1, "r1", [Fold(1), Fold(3)]));
        var why = Unreadable(document, "its fold 'f3' is out of order: ids are f<n>, in the order intended");

        Assert.Equal(why, Assert.Throws<HarnessException>(() => Store().ReadFolds(run)).Message);
        Assert.Equal(why, Assert.Throws<HarnessException>(() => Ledger(Store()).Move(run, null, "a1", ["b.txt"], told: null)).Message);
        Assert.False(File.Exists(run.FoldsFile));
    }

    /// <summary>
    /// The turn of what an earlier release wrote, cut off at each thing it does: before the log stands the document is the
    /// record; from then on the log is, whatever stands beside it - the change made exactly where its line is there - and
    /// the next change goes on from it and takes the document away.
    /// </summary>
    [Theory]
    [InlineData(Act.Put, false, 0)]
    [InlineData(Act.Append, true, 0)]
    [InlineData(Act.Delete, true, 1)]
    public void ATurnCutOff_LeavesTheRecordWhole_AndTheNextChangeGoesOn(Act at, bool stands, int made)
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var document = EarlierRelease.KeepWhole(run.FoldsFile, new FlowFoldLedgerFile(1, "r1", Folds(2)));

        _ = Assert.Throws<CutOffException>(() => Ledger(Store(new CutAt(new HarnessFactory().FileSystem, at))).Move(run, null, "a1", ["b.txt"], told: null));

        Assert.True(File.Exists(document));
        Assert.Equal(stands, File.Exists(run.FoldsFile));

        // What the document says once the log stands is nobody's record: the log is, and is never read beside it.
        if (stands)
        {
            File.WriteAllText(document, "{");
        }

        Assert.Equal((2, made), (Store().ReadFolds(run)!.Folds.Count, Store().ReadFolds(run)!.Moves.Count));
        Assert.Equal(FlowOwnMove.IdOf(made + 1), Ledger(Store()).Move(run, null, "a1", ["c.txt"], told: null));
        Assert.False(File.Exists(document));
        Assert.Equal((2, made + 1), (Store().ReadFolds(run)!.Folds.Count, Store().ReadFolds(run)!.Moves.Count));
    }

    /// <summary>
    /// A document another program holds as the log is made stays beside it, the change made and read all the same, and the
    /// next change of that process takes it away.
    /// </summary>
    [Fact]
    public void ADocumentThatCannotBeTakenAwayYet_IsTakenAwayByTheNextChange()
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var document = EarlierRelease.KeepWhole(run.FoldsFile, new FlowFoldLedgerFile(1, "r1", Folds(2)));
        var files = new HeldDocument(new HarnessFactory().FileSystem) { Held = true };
        var store = Store(files);

        Assert.Equal("m1", Ledger(store).Move(run, null, "a1", ["b.txt"], told: null));
        Assert.True(File.Exists(document));
        Assert.Single(store.ReadFolds(run)!.Moves);

        files.Held = false;

        Assert.Equal("m2", Ledger(store).Move(run, null, "a1", ["c.txt"], told: null));
        Assert.False(File.Exists(document));
    }

    /// <summary>
    /// A line that may not follow what the log holds before it is refused by its number, in the words the check of the
    /// record has for it, and nothing after it is read; a schema a later release writes is said as that, before anything of
    /// the log this build may not know is met.
    /// </summary>
    [Theory]
    [InlineData("misnumbered", "line 4: its fold 'f4' is out of order: ids are f<n>, in the order intended")]
    [InlineData("twice", "line 4: its fold 'f3' is out of order: ids are f<n>, in the order intended")]
    [InlineData("another's", "line 4: its fold 'f1' says no more whose it is, or that its write began")]
    [InlineData("begun no more", "line 4: its fold 'f1' says no more whose it is, or that its write began")]
    [InlineData("made", "line 4: its commit 'c1' was made, and nothing changes it after")]
    [InlineData("taken", "line 4: its fold 'f2' says 'src/2.txt' was committed by 'c2', which it holds as no commit made")]
    [InlineData("unknown", "line 4: its commit 'c2' names the fold 'f9', which it holds none of")]
    [InlineData("after", "line 4: a move of it comes after the fold 'f9', which it holds none of")]
    [InlineData("nothing", "line 4: it makes and changes nothing")]
    [InlineData("holed", "line 4: it holds a NUL, which no line of a log holds")]
    [InlineData("none", "it holds no first line, which says whose it is")]
    [InlineData("later", "its schema is 3, and this build reads 2")]
    [InlineData("nobody's", "line 1: it names no run")]
    [InlineData("unnamed", "line 1: it says not which log it is")]
    public void ALineThatMayNotFollow_IsRefusedByItsNumber(string wrong, string why)
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var store = Store();
        var ledger = Ledger(store);

        _ = store.UpdateFolds(run, _ => new FlowFoldChange(Folds: Folds(2)));
        _ = store.UpdateFolds(run, _ => new FlowFoldChange(
            Folds: [Fold(1) with { RecordsWrite = true, Told = true, Began = true, Paths = [Fold(1).Paths[0] with { Committed = "c1" }] }],
            Commits: [Committed(1, "f1")]));
        var lines = Lines(run);

        string? next = wrong switch
        {
            "misnumbered" => Line(new(Folds: [Fold(4)])),
            "twice" => Line(new(Folds: [Fold(3), Fold(3)])),
            "another's" => Line(new(Folds: [Fold(1, "a2")])),
            "begun no more" => Line(new(Folds: [Fold(1)])),
            "made" => Line(new(Commits: [Committed(1, "f2")])),
            "taken" => Line(new(Folds: [Fold(2) with { Paths = [Fold(2).Paths[0] with { Committed = "c2" }] }])),
            "unknown" => Line(new(Commits: [Committed(2, "f9")])),
            "after" => Line(new(Moves: [new FlowOwnMove("m1", null, "a1", At, "f9", ["b.txt"])])),
            "nothing" => "{}",
            "holed" => "{\"moves\":[\0\0\0\0]}",
            _ => null,
        };

        File.WriteAllText(run.FoldsFile, wrong switch
        {
            "none" => string.Empty,
            "later" => "{\"schema\":3,\"run\":\"r1\",\"log\":\"x\",\"sealed\":true}\n{\"steps\":[]}\n",
            "nobody's" => "{\"schema\":2,\"run\":\"\",\"log\":\"x\"}\n",
            "unnamed" => "{\"schema\":2,\"run\":\"r1\",\"log\":\"\"}\n",
            _ => string.Join('\n', [.. lines, next, "not read"]) + "\n",
        });

        Assert.All(new[] { store, Store() }, reader =>
        {
            var refused = Assert.Throws<HarnessException>(() => reader.ReadFolds(run));

            Assert.Equal((HarnessExit.Refused, Unreadable(run.FoldsFile, why)), (refused.ExitCode, refused.Message));
        });
    }

    /// <summary>A change that would not read back is the engine's fault, said before anything is written.</summary>
    [Fact]
    public void AChangeThatWouldNotReadBack_IsNeverWritten()
    {
        using var temp = new TempDirectory();
        var run = Run(temp);
        var store = Store();

        Assert.Equal(
            $"Refusing to write '{run.FoldsFile}', which would not read back: its fold 'f2' is out of order: ids are f<n>, in the order intended.",
            Assert.Throws<InvalidOperationException>(() => store.UpdateFolds(run, _ => new FlowFoldChange(Folds: [Fold(2)]))).Message);
        Assert.Empty(Directory.GetFiles(run.Directory, "folds*"));

        _ = store.UpdateFolds(run, _ => new FlowFoldChange(Folds: Folds(1)));
        var written = File.ReadAllText(run.FoldsFile);

        _ = Assert.Throws<InvalidOperationException>(() => store.UpdateFolds(run, _ => new FlowFoldChange()));
        Assert.Equal(written, File.ReadAllText(run.FoldsFile));
    }

    /// <summary>
    /// A change of the run's folds, of a person's inbox or of an agent's record reads the record it is made from in the run's
    /// section, and waits there for as long as another program holds it, each wait said, and is then made.
    /// </summary>
    [Fact]
    public async Task AChangeOfARecordAnotherProgramHolds_WaitsToReadIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        var run = kit.Layout;
        _ = Store().UpdateFolds(run, _ => new FlowFoldChange(Folds: Folds(1)));
        Store().AddToInbox(run, new FlowInboxAnswer("one", "q1", "go", At));

        void Held(string file, Action<OrchestrationStore> change)
        {
            var files = new HeldReads(new HarnessFactory().FileSystem, file) { Refusals = 2 };
            var output = Substitute.For<IHarnessOutput>();

            change(new OrchestrationStore(files, output));

            Assert.Equal(0, files.Refusals);
            output.Received(2).Info(ToolPackage.Id, Arg.Is<string>(line => line.Contains($" for '{file}' to be read for a change of it: another program holds it ({HeldReads.Why})", StringComparison.Ordinal)));
        }

        Held(run.FoldsFile, store => Ledger(store).Graphed(run, ["f1"]));
        Held(run.InboxFile, store => store.AddToInbox(run, new FlowInboxAnswer("two", "q2", "go", At)));
        Held(run.InboxFile, store => store.AddAmendmentToInbox(run, new FlowInboxAmendment("three", "also this", At)));
        Held(run.InboxFile, store => Assert.True(store.RemoveFromInbox(run, "one")));
        Held(run.AgentRecordFile("ag"), store => store.UpdateAgent(run, "ag", record => record with { Base = null }));

        Assert.True(Store().ReadFolds(run)!.Of("f1")!.Graphed);
        Assert.Equal(["two"], Store().ReadInbox(run)!.Answers.Select(answer => answer.Id));
        Assert.Equal(["three"], Store().ReadInbox(run)!.Amendments!.Select(amendment => amendment.Id));
        Assert.Null(kit.Record("ag").Base);
    }

    /// <summary>
    /// A record the store reads by its look at one file - a log of a fold's writes, as the graph's records and journals are
    /// read - goes through the one door every record does: inside a section it waits for as long as another program holds
    /// it, each wait said, and is then read; outside every section it is read once, held or not, and a hold fails the read
    /// in the code of a file failure the harness met.
    /// </summary>
    [Fact]
    public async Task ARecordReadByItsOwnLook_WaitsInsideASectionForAProgramThatHoldsIt_AsEveryRecordDoes()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var run = kit.Layout;
        var log = run.FoldWritesFile("f1");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(log)!);
        File.WriteAllText(log, string.Empty);
        var files = new HeldReads(new HarnessFactory().FileSystem, log) { Refusals = 2 };
        var output = Substitute.For<IHarnessOutput>();
        var store = new OrchestrationStore(files, output);

        Assert.Empty(store.Exclusively(run, () => store.ReadFoldWrites(run, "f1"), TestContext.Current.CancellationToken));
        Assert.Equal(0, files.Refusals);
        output.Received(2).Info(ToolPackage.Id, Arg.Is<string>(line => line.Contains($" for '{log}' to be read for a change of it: another program holds it ({HeldReads.Why})", StringComparison.Ordinal)));

        files.Refusals = 1;

        Assert.Equal(HarnessExit.FileFailed, Assert.Throws<HarnessException>(() => store.ReadFoldWrites(run, "f1")).ExitCode);
        Assert.Equal(0, files.Refusals);
    }

    /// <summary>
    /// A change of a record an earlier release kept whole, which a program holds, goes through one door: each wait for the
    /// holder is the change's own, said once, and made outside the log's gate - never a second wait for the earlier document
    /// inside the first, holding the log from every other reader of it as it waits.
    /// </summary>
    [Fact]
    public async Task AChangeOfARecordAnEarlierReleaseKeptWhole_HeldByAProgram_WaitsAtOneDoor()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var run = kit.Layout;
        _ = Store().UpdateFolds(run, _ => new FlowFoldChange(Folds: Folds(1)));
        var earlier = OrchestratorLayout.EarlierFileOf(run.FoldsFile)!;
        _ = EarlierRelease.KeepWhole(run.FoldsFile, Store().ReadFolds(run)!);
        var files = new HeldReads(new HarnessFactory().FileSystem, earlier) { Refusals = 2 };
        var output = Substitute.For<IHarnessOutput>();
        var lines = new List<string>();
        output.Info(ToolPackage.Id, Arg.Do<string>(lines.Add));

        Ledger(new OrchestrationStore(files, output)).Graphed(run, ["f1"]);

        Assert.Equal(0, files.Refusals);
        Assert.Equal(
            [false, false],
            lines.Where(line => line.Contains("to be read for a change of it", StringComparison.Ordinal)).Select(line => line.Contains($"'{earlier}'", StringComparison.Ordinal)));
        Assert.Equal(2, lines.Count(line => line.Contains($" for '{run.FoldsFile}' to be read for a change of it: another program holds it ({HeldReads.Why})", StringComparison.Ordinal)));
        Assert.True(Store().ReadFolds(run)!.Of("f1")!.Graphed);
    }

    /// <summary>
    /// A log another open holds - a writer's claim, or a program that shares no writing of it - is waited for, each wait told,
    /// and opened once it is let go; and what is no hold is raised as it came, at once.
    /// </summary>
    [Fact]
    public void ALogAnotherOpenHolds_IsWaitedFor_AndOpenedOnceItIsLetGo()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("lines.jsonl");
        var files = new HeldLog(new HarnessFactory().FileSystem, () => new AppendFileHeldException("another writer holds its claim.", new IOException("held"))) { Refusals = 2 };
        var told = new List<string>();

        using (var log = AppendLog.OpenOnceFree(files, path, 0, wait => told.Add(wait.Line()), TimeProvider.System, TestContext.Current.CancellationToken))
        {
            log.Append("one");
        }

        Assert.Equal("one\n", File.ReadAllText(path));
        Assert.Equal((3, 2), (files.Openings, told.Count));
        Assert.StartsWith($"waits for '{path}' to be opened for writing: another program holds it (another writer holds its claim)", told[0], StringComparison.Ordinal);

        // A program that has the log itself open, which the system refuses the opening for by its own number.
        var opened = new HeldLog(new HarnessFactory().FileSystem, HeldReads.Refusal) { Refusals = 2 };

        AppendLog.OpenOnceFree(opened, path, 4, wait => told.Add(wait.Line()), TimeProvider.System, TestContext.Current.CancellationToken).Dispose();

        Assert.Equal((3, 4), (opened.Openings, told.Count));
        Assert.StartsWith($"waits for '{path}' to be opened for writing: another program holds it ({HeldReads.Why})", told[2], StringComparison.Ordinal);
        told.RemoveRange(2, 2);

        var failing = new HeldLog(new HarnessFactory().FileSystem, () => new IOException("the disk failed")) { Refusals = 1 };

        Assert.Equal("the disk failed", Assert.Throws<IOException>(() => AppendLog.OpenOnceFree(failing, path, 4, wait => told.Add(wait.Line()), TimeProvider.System, TestContext.Current.CancellationToken)).Message);
        Assert.Equal((1, 2), (failing.Openings, told.Count));
    }

    /// <summary>
    /// A change's wait for a program that holds its record's log is measured and told on the store's clock, as every wait of
    /// the store's is (<see cref="OrchestrationStore.Clock"/>): the change waits until that clock moves past each try's wait,
    /// each told, and is then made. Red where a record's log waits on the system's clock.
    /// </summary>
    [Fact]
    public async Task AChangeWaitingForAProgramHoldingItsLog_IsToldOnTheStoresClock_UntilItLetsGo()
    {
        using var temp = new TempDirectory();
        var run = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        Directory.CreateDirectory(run.Directory);
        _ = Store().UpdateFolds(run, _ => new FlowFoldChange(Folds: Folds(1)));

        var files = new HeldLog(new HarnessFactory().FileSystem, () => new AppendFileHeldException("another writer holds its claim.", new IOException("held")), run.FoldsFile) { Refusals = 2 };

        // The run's section, which nobody holds, is entered on the store's clock too: the clock holds the log's waits alone.
        var clock = HeldLog.ClockOfItsWaits(files.Refusals);
        var told = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var output = Substitute.For<IHarnessOutput>();
        output.When(said => said.Info(Arg.Any<string>(), Arg.Any<string>())).Do(call => told.Enqueue($"{call.ArgAt<string>(0)}: {call.ArgAt<string>(1)}"));
        var store = new OrchestrationStore(files, output, clock);

        var changing = Task.Run(() => store.UpdateFolds(run, ledger => new FlowFoldChange(Folds: [.. ledger.Folds, Fold(2)])), Token);

        // Each of the two holds' waits passes on the store's clock alone.
        foreach (var _ in new[] { 1, 2 })
        {
            await clock.WaitingAsync().WaitAsync(ClockDrive.Within, Token);
            Assert.False(changing.IsCompleted);
            await clock.AdvanceAsync(DssHarness.Core.Waiting.Waits.SaidEvery);
        }

        _ = await changing.WaitAsync(ClockDrive.Within, Token);

        var subject = $"'{run.FoldsFile}' to be opened for writing: another program holds it (another writer holds its claim); tries again now";
        Assert.Equal(
            [$"{ToolPackage.Id}: waits for {subject}", $"{ToolPackage.Id}: has waited 5m00s for {subject}"],
            told.Where(line => line.Contains("to be opened for writing", StringComparison.Ordinal)));
        Assert.Equal(3, files.Openings);
        Assert.Equal(["f1", "f2"], Store().ReadFolds(run)!.Folds.Select(fold => fold.Id));
    }

    /// <summary>
    /// A stop ends a wait for a holder that never lets go, as a stop: the log's opening, after the one try a stop never
    /// keeps from being made, and a change's read inside the run's section, at the stop its caller's work runs under
    /// (<see cref="FileHolds.StoppedBy"/>) - so neither a session nor a command waits past its stop.
    /// </summary>
    [Fact]
    public async Task AStopWhileAHolderNeverLetsGo_EndsTheWait_AsAStop()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("lines.jsonl");
        var files = new HeldLog(new HarnessFactory().FileSystem, () => new AppendFileHeldException("another writer holds its claim.", new IOException("held"))) { Refusals = 3 };
        var told = new List<string>();
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();

        var stopped = Assert.Throws<StoppedLeavingException>(() => AppendLog.OpenOnceFree(files, path, 0, wait => told.Add(wait.Line()), TimeProvider.System, stop.Token));

        // The stop says what it left undone and the holder it waited on, for whoever says it to say them.
        Assert.Equal((stop.Token, 1), (stopped.CancellationToken, files.Openings));
        Assert.Equal(
            (null, $"the wait for '{path}' to be opened for writing was stopped, so it was not done: another program holds it (another writer holds its claim)"),
            (stopped.Left, stopped.Undone));
        Assert.Equal($"The work was stopped, and the wait for '{path}' to be opened for writing was stopped, so it was not done: another program holds it (another writer holds its claim).", stopped.Message);

        // A pause asked inside the run's section, over a stop.json a program holds for ever, ends at the command's stop.
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var run = kit.Layout;
        _ = Store().AskStopFile(run, FlowStopFile.Asked(new FlowStopPause(false, At), stop: null));
        var held = new HeldReads(new HarnessFactory().FileSystem, run.StopFile) { Refusals = 3 };
        var store = new OrchestrationStore(held, Substitute.For<IHarnessOutput>());

        using (FileHolds.StoppedBy(stop.Token))
        {
            var asked = Assert.Throws<StoppedLeavingException>(() => store.AskStopFile(run, FlowStopFile.Asked(new FlowStopPause(true, At), stop: null)));

            Assert.Equal(stop.Token, asked.CancellationToken);
        }

        Assert.Equal(2, held.Refusals);
    }

    /// <summary>
    /// A change that waits for a program holding its record's log waits outside the gate a read of this process takes: a read
    /// of the record outside every section, made from another thread while the change waits, is answered at once, never kept
    /// waiting for the holder the change waits on. Red on revert once the read has waited a minute.
    /// </summary>
    [Fact]
    public void AReadWhileAChangeWaitsForItsLogsHolder_IsAnsweredAtOnce()
    {
        using var temp = new TempDirectory();
        var run = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        Directory.CreateDirectory(run.Directory);
        _ = Store().UpdateFolds(run, _ => new FlowFoldChange(Folds: [Fold(1)]));

        using var answered = new ManualResetEventSlim();
        OrchestrationStore? store = null;
        bool? atOnce = null;
        var files = new HeldLog(
            new HarnessFactory().FileSystem,
            () =>
            {
                // The first opening the change makes is refused, and a read is made from another thread as it waits.
                if (atOnce is null)
                {
                    _ = TestThread.Start(() =>
                    {
                        _ = store!.ReadFolds(run);
                        answered.Set();
                    });
                    atOnce = answered.Wait(TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken);
                }

                return new AppendFileHeldException("another writer holds its claim.", new IOException("held"));
            },
            run.FoldsFile) { Refusals = 1 };
        store = Store(files);

        _ = store.UpdateFolds(run, ledger => new FlowFoldChange(Folds: [.. ledger.Folds, Fold(2)]));

        Assert.Equal((true, 2), (atOnce, files.Openings));
        Assert.Equal(["f1", "f2"], Store().ReadFolds(run)!.Folds.Select(fold => fold.Id));

        static FlowFoldEntry Fold(int n)
            => new(string.Create(CultureInfo.InvariantCulture, $"f{n}"), string.Create(CultureInfo.InvariantCulture, $"rounds#1.items[{n}].fold"), 1, "fold", "builder", FlowFoldEntry.Intended, At, [new FlowFoldPath("src/Home.cs", "written", null)], []);
    }

    private static FlowCommitEntry Committed(int n, string fold)
        => new(FlowCommitEntry.IdOf(n), "commit", 1, FlowCommitEntry.Committed, Head, [new FlowCommitPath(Of(n), Left)], [fold], At, At, Made);

    private static string Line(FlowFoldChange change) => System.Text.Json.JsonSerializer.Serialize(change, JsonStateFile.LineOptions);

    /// <summary>What the first change of a record an earlier release wrote does, in order.</summary>
    public enum Act
    {
        /// <summary>The log is moved into its place, made of the document.</summary>
        Put,

        /// <summary>The change is appended.</summary>
        Append,

        /// <summary>The document is taken away.</summary>
        Delete,
    }

    /// <summary>
    /// A file system another process does one thing on once, at the worst moment for who reads <paramref name="path"/>: as it
    /// is looked for, where it is there and is to be gone, and as it is opened, where the look before found it.
    /// </summary>
    private sealed class BetweenLooks(IFileSystem inner, string path, Action act) : PassThroughFileSystem(inner)
    {
        private Action? _act = act;

        public override PathKind KindOf(string other)
        {
            if (Path.GetExtension(path) == ".json" && other == path)
            {
                Interlocked.Exchange(ref _act, null)?.Invoke();
            }

            return base.KindOf(other);
        }

        public override Stream OpenRead(string other)
        {
            if (other == path)
            {
                Interlocked.Exchange(ref _act, null)?.Invoke();
            }

            return base.OpenRead(other);
        }
    }

    /// <summary>
    /// A file system on which the log at <paramref name="path"/> is made again once, at the worst moment for its reader: as
    /// the reader opens it for the given time after it is armed.
    /// </summary>
    private sealed class MadeAgainAt(IFileSystem inner, string path) : PassThroughFileSystem(inner)
    {
        private int _opens;
        private Action? _act;

        /// <summary>Whether the log was made again.</summary>
        public bool Acted { get; private set; }

        /// <summary>How many times the log was opened to read.</summary>
        public int Opens { get; private set; }

        /// <summary>Makes the log again by <paramref name="act"/> as it is opened for the <paramref name="open"/>-th time from now.</summary>
        public void Arm(int open, Action act) => (_opens, _act) = (open, act);

        public override Stream OpenRead(string other)
        {
            Opens += other == path ? 1 : 0;

            if (other == path && _act is { } act && --_opens == 0)
            {
                _act = null;
                act();
                Acted = true;
            }

            return base.OpenRead(other);
        }
    }

    /// <summary>The process cut off: caught by nothing of it.</summary>
    internal sealed class CutOffException : Exception;

    /// <summary>The file system of a process cut off as it comes to one act on a record of the run, which is never made.</summary>
    internal sealed class CutAt(IFileSystem inner, Act at) : PassThroughFileSystem(inner)
    {
        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            CutOff(Act.Put);
            base.WriteAtomic(path, write, cancellationToken);
        }

        public override IAppendFile OpenForAppend(string path)
        {
            CutOff(Act.Append);
            return base.OpenForAppend(path);
        }

        public override void DeleteFile(string path)
        {
            CutOff(Act.Delete);
            base.DeleteFile(path);
        }

        private void CutOff(Act act)
        {
            if (act == at)
            {
                throw new CutOffException();
            }
        }
    }

    /// <summary>A file system whose deletion of a file is refused while another program holds it.</summary>
    private sealed class HeldDocument(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public bool Held { get; set; }

        public override void DeleteFile(string path)
        {
            if (Held)
            {
                throw new IOException($"'{path}' is held by another program.");
            }

            base.DeleteFile(path);
        }
    }

    /// <summary>A file system whose opening of a log is refused a number of times, then made: of <paramref name="log"/> alone where it is named, every other opening made at once and counted nowhere.</summary>
    internal sealed class HeldLog(IFileSystem inner, Func<IOException> refusal, string? log = null) : PassThroughFileSystem(inner)
    {
        /// <summary>How many openings are refused yet.</summary>
        public int Refusals { get; set; }

        /// <summary>How many times it was asked to open.</summary>
        public int Openings { get; private set; }

        /// <summary>
        /// A clock that holds the waits for a log refused <paramref name="refusals"/> times alone - the first wait for a hold
        /// (<see cref="FileHolds.FirstWait"/>), doubled after each (<see cref="DssHarness.Core.Waiting.Retrying.Doubled"/>) -
        /// and runs every other wait on the system's own timer. A section entered on the same clock that nobody holds still
        /// waits its told pause while its take, on a thread of its own, is under way
        /// (<see cref="DssHarness.Core.Waiting.Waits.ForAsync{T}"/>): a clock that held that pause would let a test pass it in
        /// place of the log's.
        /// </summary>
        /// <param name="refusals">How many openings are refused, each followed by one wait.</param>
        public static TimerClock ClockOfItsWaits(int refusals)
        {
            var waits = new List<TimeSpan>(refusals);
            TimeSpan? last = null;

            for (var refused = 0; refused < refusals; refused++)
            {
                last = DssHarness.Core.Waiting.Retrying.Doubled(last, FileHolds.FirstWait);
                waits.Add(last.Value);
            }

            return new TimerClock(waits);
        }

        public override IAppendFile OpenForAppend(string path)
        {
            if (log is not null && path != log)
            {
                return base.OpenForAppend(path);
            }

            Openings++;
            return Refusals-- > 0 ? throw refusal() : base.OpenForAppend(path);
        }
    }
}
