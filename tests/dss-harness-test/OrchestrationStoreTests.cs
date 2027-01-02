using System.Collections.Concurrent;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Execution;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// The records orchestrators and agents keep, read strictly: one that does not read as exactly what it must be is refused,
/// named with why and where, and never guessed at.
/// </summary>
public sealed class OrchestrationStoreTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A record removed between the look and the read - a run's owner released by its engine as a stop watches for it - is
    /// a record that is not there, as one never written: never one that could not be read.
    /// </summary>
    [Fact]
    public void ARecordGoneBetweenTheLookAndTheRead_IsNotThere()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "run");

        harness.OrchestrationStore.WriteOwner(layout, new RunOwner("this-machine", 42, DateTimeOffset.UtcNow, "its start"));

        var store = new OrchestrationStore(new GoneAtOpen(harness.FileSystem, layout.OwnerFile), harness.Output);

        Assert.Null(store.ReadOwner(layout));
        Assert.False(File.Exists(layout.OwnerFile));
    }

    /// <summary>
    /// The wait to enter a section of the store ends where the work's stop says, as every wait for a holder inside one does:
    /// a section entered with no stop of its own is waited for by the stop of the work it is made for
    /// (<see cref="DssHarness.Core.FileSystem.FileHolds.StopOf"/>), and one entered inside another by the stop of the
    /// section around it - so an amend that waits on another process's section ends at its stop, never waiting past it.
    /// </summary>
    [Fact]
    public void TheWaitToEnterASection_EndsByTheWorksStop_OrByTheStopOfTheSectionAroundIt()
    {
        using var temp = new TempDirectory();
        using var work = new CancellationTokenSource();
        using var around = new CancellationTokenSource();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "run");
        var sections = new StopsGiven();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output, sections);

        using (DssHarness.Core.FileSystem.FileHolds.StoppedBy(work.Token))
        {
            _ = store.Exclusively(layout, () => 0, CancellationToken.None);
            _ = store.Exclusively(layout, () => store.AcrossRuns(layout, () => 0, CancellationToken.None), around.Token);
        }

        // The first is entered by the work's stop; the second by its own, and the section entered inside it by that one.
        Assert.Equal([work.Token, around.Token, around.Token], sections.Given);
    }

    /// <summary>
    /// An append to an orchestrator's log given no stop of its own, that waits on another process's append to the same log,
    /// ends at the stop of the work it is made for (<see cref="DssHarness.Core.FileSystem.FileHolds.StopOf"/>), as the wait
    /// to enter the orchestrator's section does, and writes nothing: never waiting past that stop for as long as the other
    /// holds the log - here until the holder gives up after a minute, then writing the line the work no longer wanted.
    /// </summary>
    [Fact]
    public void AnAppendWaitingOnAnotherAppendToTheLog_EndsByTheWorksStop_WritingNothing()
    {
        using var temp = new TempDirectory();
        using var work = new CancellationTokenSource();
        using var holding = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "run");
        var log = new OrchestrationLog(harness.FileSystem, TimeProvider.System, harness.Output, new OrchestrationStore(harness.FileSystem, harness.Output, new StopsGiven()));
        var path = layout.LogFile("run");

        // The orchestrator stands: its record is there, as the log's door asks.
        Directory.CreateDirectory(layout.Directory);
        File.WriteAllText(layout.RecordFile, "{}");
        work.Cancel();

        var holder = TestThread.Start(() => MachineWideFile.Update(TestFiles.Here, path, MachineWideFile.Window, () =>
        {
            holding.Set();
            release.Wait(TestBound.Hang.Span);
            return 0;
        }));

        Assert.True(holding.Wait(TestBound.Hang.Span, Token), "the holder never took the log");

        try
        {
            using (DssHarness.Core.FileSystem.FileHolds.StoppedBy(work.Token))
            {
                _ = Assert.ThrowsAny<OperationCanceledException>(() => log.Append(layout, "run", "a command", CommandOutcome.Ok("it ran"), CancellationToken.None));
            }

            Assert.False(File.Exists(path));
        }
        finally
        {
            release.Set();
            Assert.True(holder.Join(TestBound.Hang.Span), "the holder never ended");
        }
    }

    /// <summary>
    /// A command's line in an orchestrator's log, written with no stop of its own, whose wait for the orchestrator's section
    /// or for the log's lock - another process's, held - the work's stop ends, is a line the log could not take, said so
    /// after the command's own words: what the command did stands, never replaced by a bare stop, and nothing is written.
    /// </summary>
    /// <param name="held">What another process holds: the orchestrator's section, or the log's lock.</param>
    [Theory]
    [InlineData("section")]
    [InlineData("log")]
    public void ACommandsLineWhoseWaitTheWorksStopEnds_IsALineTheLogCouldNotTake_AndTheAnswerStands(string held)
    {
        using var temp = new TempDirectory();
        using var work = new CancellationTokenSource();
        using var holding = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "run");
        var log = new OrchestrationLog(harness.FileSystem, TimeProvider.System, harness.Output, new OrchestrationStore(harness.FileSystem, harness.Output));
        var path = layout.LogFile("run");

        // The orchestrator stands: its record is there, as the log's door asks.
        Directory.CreateDirectory(layout.Directory);
        File.WriteAllText(layout.RecordFile, "{}");
        work.Cancel();

        var holder = TestThread.Start(() => MachineWideFile.Update(TestFiles.Here, held == "section" ? layout.RecordFile : path, MachineWideFile.Window, () =>
        {
            holding.Set();
            release.Wait(TestBound.Hang.Span);
            return 0;
        }));

        Assert.True(holding.Wait(TestBound.Hang.Span, Token), "the holder never took what it holds");

        try
        {
            CommandOutcome recorded;

            using (DssHarness.Core.FileSystem.FileHolds.StoppedBy(work.Token))
            {
                recorded = log.Record(layout, "run", "a command", CommandOutcome.Ok("it ran", ["a line of its own"]));
            }

            Assert.Equal(
                (HarnessExit.Success, "it ran"),
                (recorded.ExitCode, recorded.Message));
            Assert.Equal(
                ["a line of its own", $"its log '{path}' could not take this line: the stop came as it waited to write it"],
                recorded.Details);
            Assert.False(File.Exists(path));
        }
        finally
        {
            release.Set();
            Assert.True(holder.Join(TestBound.Hang.Span), "the holder never ended");
        }
    }

    /// <summary>
    /// A command's line written with no stop of its own by work inside one of the store's sections, entered with a stop,
    /// whose wait for the orchestrator's section - another process's, held - that section's stop ends while the work's
    /// never comes, is a line the log could not take, said so after the command's own words, as one whose wait the work's
    /// stop ends is: the stop its waits ran under is the store's to say, the section's around the line among it. Red where
    /// the line reads its stop as the work's alone, and the stop escapes in place of the answer.
    /// </summary>
    [Fact]
    public void ACommandsLineInsideASectionWhoseWaitThatSectionsStopEnds_IsALineTheLogCouldNotTake_AndTheAnswerStands()
    {
        using var temp = new TempDirectory();
        using var stop = new CancellationTokenSource();
        using var holding = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "run");
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var log = new OrchestrationLog(harness.FileSystem, TimeProvider.System, harness.Output, store);
        var path = layout.LogFile("run");

        // The orchestrator stands: its record is there, as the log's door asks; another process holds its section.
        Directory.CreateDirectory(layout.Directory);
        File.WriteAllText(layout.RecordFile, "{}");

        var holder = TestThread.Start(() => MachineWideFile.Update(TestFiles.Here, layout.RecordFile, MachineWideFile.Window, () =>
        {
            holding.Set();
            release.Wait(TestBound.Hang.Span);
            return 0;
        }));

        Assert.True(holding.Wait(TestBound.Hang.Span, Token), "the holder never took what it holds");

        try
        {
            // The stop of the section around the line comes inside it; the work's own never does.
            var recorded = store.AcrossRuns(
                layout,
                () =>
                {
                    stop.Cancel();
                    return log.Record(layout, "run", "a command", CommandOutcome.Ok("it ran", ["a line of its own"]));
                },
                stop.Token);

            Assert.Equal(
                (HarnessExit.Success, "it ran"),
                (recorded.ExitCode, recorded.Message));
            Assert.Equal(
                ["a line of its own", $"its log '{path}' could not take this line: the stop came as it waited to write it"],
                recorded.Details);
            Assert.False(File.Exists(path));
        }
        finally
        {
            release.Set();
            Assert.True(holder.Join(TestBound.Hang.Span), "the holder never ended");
        }
    }

    /// <summary>
    /// A record the store puts whole inside one of its sections takes the section's stop for its wait on a program that
    /// holds the file - the stop the section was entered with, or, for a section entered inside another with none of its
    /// own, the stop of the one around it - and that stop ends the wait, nothing put: never a put handed none, which would
    /// wait past it for as long as the holder held the file. So does the file put beside it first, its owner's system.
    /// </summary>
    /// <param name="nested">Whether the put is made in a section entered with no stop inside the one given the stop.</param>
    /// <param name="beside">Whether the put held is the file beside the record, rather than the record's own.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ARecordPutWholeInsideASection_EndsItsWaitForAHolderByTheSectionsStop(bool nested, bool beside)
    {
        using var temp = new TempDirectory();
        using var stop = new CancellationTokenSource();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "run");
        var put = beside ? RecordedSystems.FileOf(layout.OwnerFile) : layout.OwnerFile;
        var held = new StoppedWhileHeld(harness.FileSystem, nameof(DssHarness.Core.FileSystem.IFileSystem.WriteAtomic), stop, at: put);
        var store = new OrchestrationStore(held, harness.Output, new StopsGiven());
        var owner = new RunOwner("this-machine", 42, DateTimeOffset.UnixEpoch, "its start");

        int Put()
        {
            store.WriteOwner(layout, owner);
            return 0;
        }

        _ = Assert.Throws<StoppedLeavingException>(() => store.Exclusively(layout, () => nested ? store.AcrossRuns(layout, Put, CancellationToken.None) : Put(), stop.Token));

        // That put was the one held, and the section's stop, handed to it, ended its wait.
        Assert.Equal((put, true), (held.Held, held.Stopped));
        Assert.False(File.Exists(layout.OwnerFile));
    }

    /// <summary>
    /// The run's repository map, made inside the map's own section with no stop of its own, puts each of its files - what it
    /// was made from first - under the section's stop: the stop of the work it is made for, or, inside a section entered with
    /// a stop, that one; and that stop ends a put's wait for a program that holds the file, nothing more put - never a put
    /// handed none, which would wait past it for as long as the holder held the file.
    /// </summary>
    /// <param name="nested">Whether the map is made inside a section entered with the stop, rather than under the work's stop.</param>
    /// <param name="put">The put a holder holds: <c>meta</c>, what the map was made from, put first; <c>page</c>, its second page; <c>map</c>, its first page, put last.</param>
    [Theory]
    [InlineData(false, "meta")]
    [InlineData(true, "meta")]
    [InlineData(false, "page")]
    [InlineData(true, "page")]
    [InlineData(false, "map")]
    [InlineData(true, "map")]
    public void AMapMadeWithNoStopOfItsOwn_EndsItsPutsWaitForAHolderByTheSectionsStop(bool nested, string put)
    {
        using var temp = new TempDirectory();
        using var stop = new CancellationTokenSource();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "run");
        string[] puts = [layout.GraphMapMetaFileOf(reads: null), layout.GraphMapPagesFileOf(reads: null), layout.GraphMapFileOf(reads: null)];
        string[] named = ["meta", "page", "map"];
        var at = Array.IndexOf(named, put);
        var held = new StoppedWhileHeld(harness.FileSystem, nameof(DssHarness.Core.FileSystem.IFileSystem.WriteAtomic), stop, puts[at]);
        var store = new OrchestrationStore(held, harness.Output, new StopsGiven());

        (string? Map, int Pages) Make()
            => store.MapOnce(layout, reads: null, () => ([FirstMapPage, "the second page"], new System.Text.Json.Nodes.JsonObject()), CancellationToken.None);

        using (DssHarness.Core.FileSystem.FileHolds.StoppedBy(nested ? CancellationToken.None : stop.Token))
        {
            _ = Assert.Throws<StoppedLeavingException>(() => nested ? store.Exclusively(layout, Make, stop.Token) : Make());
        }

        // The put held was handed the section's stop, which ended its wait: the puts before it stand, and nothing was put
        // from it on.
        Assert.Equal((puts[at], true), (held.Held, held.Stopped));
        Assert.Equal(puts.Select((file, index) => index < at), puts.Select(File.Exists));
    }

    /// <summary>Sections that run their work at once, keeping the stop each wait to enter was given.</summary>
    private sealed class StopsGiven : IRecordSections
    {
        /// <summary>The stop each wait to enter was given, in the order they were asked.</summary>
        public List<CancellationToken> Given { get; } = [];

        public T Within<T>(string file, Func<T> work, CancellationToken cancellationToken)
        {
            Given.Add(cancellationToken);
            return work();
        }
    }

    /// <summary>
    /// A read of the store whose path leads past a place the walk could not see past - looking for a record, reading one,
    /// reading a log, reading a page of the map - raises that place: never a record that could not be read, a failure, nor
    /// a page the disk would not give back, said and gone on from. A command it ends is refused, naming the place.
    /// </summary>
    [Theory]
    [InlineData("kind")]
    [InlineData("record")]
    [InlineData("log")]
    [InlineData("map")]
    public void AStoreReadPastAnUntoldPlace_IsRaised_AndRefusesTheCommandNamingThePlace(string read)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "run");
        var step = temp.Combine("step");

        var stream = Path.Combine(step, DssHarness.Core.Agents.StoredStream.FileName);

        harness.OrchestrationStore.WriteOwner(layout, new RunOwner("this-machine", 42, DateTimeOffset.UtcNow, "its start"));
        _ = harness.OrchestrationStore.MapOnce(layout, reads: null, () => ([FirstMapPage, "the second page", "the third page"], new System.Text.Json.Nodes.JsonObject()), Token);
        Directory.CreateDirectory(step);
        File.WriteAllText(stream, string.Empty);

        var path = read switch
        {
            "log" => stream,
            "map" => layout.GraphMapPagesFileOf(reads: null),
            _ => layout.OwnerFile,
        };
        var untold = new DssHarness.Core.FileSystem.UntoldPathException(path, temp.Path, "is a directory this process may not look in");
        var store = new OrchestrationStore(new UntoldAt(harness.FileSystem, path, looked: read is "kind" or "log", untold), harness.Output);
        Func<object?> reading = read switch
        {
            "log" => () => store.ReadStepStream(step),
            "map" => () => store.MapPage(layout, reads: null, pages: 3, page: 2),
            _ => () => store.ReadOwner(layout),
        };

        var raised = Assert.Throws<DssHarness.Core.FileSystem.UntoldPathException>(reading);
        var meaning = KnownCauses.Meaning(raised);

        Assert.Same(untold, raised);
        Assert.Equal((HarnessExit.Refused, KnownCauses.Refusal(untold).Message, false), (meaning.ExitCode, meaning.Message, meaning.Defect));
    }

    /// <summary>
    /// A record whose path's standing the disk will not give is one this process could not read at all: its read fails with
    /// the exit every such read answers (<see cref="OrchestrationStore.ExitOf"/>), unmarked as one that does not read, and
    /// says where and why. Red where its exit is written apart from the one rule, or it is said as one that does not read.
    /// </summary>
    [Fact]
    public void ARecordWhoseStandingTheDiskWillNotGive_FailsAsOneThatCouldNotBeReadAtAll()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "run");
        harness.OrchestrationStore.WriteOwner(layout, new RunOwner("this-machine", 42, DateTimeOffset.UtcNow, "its start"));
        var store = new OrchestrationStore(new KindFailsAt(harness.FileSystem, layout.OwnerFile, new IOException("The device is not ready.")), harness.Output);

        var failed = Assert.Throws<HarnessException>(() => store.ReadOwner(layout));

        Assert.Equal(
            (OrchestrationStore.ExitOf(asOne: false), false, $"'{layout.OwnerFile}', {OrchestrationStore.OwnerKind}, could not be read: The device is not ready. Nothing was changed."),
            (failed.ExitCode, failed.Unreadable, failed.Message));
        Assert.Equal("could not be read", OrchestrationStore.HowUnread(failed));
    }

    /// <summary>
    /// Every file failure the store itself meets - a record it could not read at all (<see cref="OrchestrationStore.ExitOf"/>,
    /// and a reader that answers anyway by it, <see cref="StoreUnread.Exit"/>), a request it could not write into
    /// <c>stop.json</c> or take out of it - ends in the code of a file failure of the harness's own
    /// (<see cref="HarnessExit.FileFailed"/>), in the store's words, the failure kept as its cause: never the code of a program
    /// the harness ran failing (20). Red where any of them is coded 20 again.
    /// </summary>
    [Fact]
    public void EveryFileFailureTheStoreMeets_EndsInTheCodeOfAFileFailure_NeverAProgramsFailing()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "run");
        Directory.CreateDirectory(layout.Directory);
        File.WriteAllText(layout.RecordFile, "{}");
        var full = new IOException("There is not enough space on the disk.");
        var asked = new FlowStopFile(1, Pause: new FlowStopPause(All: false, DateTimeOffset.UtcNow));

        var unwritten = Assert.Throws<HarnessException>(() => new OrchestrationStore(new LogWritesMeet(harness.FileSystem, layout.StopFile, full), harness.Output).AskStopFile(layout, asked));
        _ = harness.OrchestrationStore.AskStopFile(layout, asked);
        var unremoved = Assert.Throws<HarnessException>(() => new OrchestrationStore(new DeletesFail(harness.FileSystem, layout.StopFile, full), harness.Output).RemoveStopFile(layout));

        Assert.Equal(
            (HarnessExit.Refused, HarnessExit.FileFailed, HarnessExit.FileFailed),
            (OrchestrationStore.ExitOf(asOne: true), OrchestrationStore.ExitOf(asOne: false), new StoreUnread("the disk is unreadable", AsOne: false).Exit));
        Assert.Equal(
            (HarnessExit.FileFailed, $"'{layout.StopFile}', {OrchestrationStore.StopFileKind}, could not be written: There is not enough space on the disk"),
            (unwritten.ExitCode, unwritten.Message));
        Assert.Equal(
            (HarnessExit.FileFailed, $"'{layout.StopFile}', {OrchestrationStore.StopFileKind}, was read but could not be removed: There is not enough space on the disk"),
            (unremoved.ExitCode, unremoved.Message));
        Assert.Same(full, unwritten.InnerException);
        Assert.Same(full, unremoved.InnerException);
        Assert.True(File.Exists(layout.StopFile));
    }

    /// <summary>
    /// A record whose standing the disk will not give is answered by each reader that answers anyway as one this process
    /// could not read at all, why in the disk's words - as one whose bytes it could not read is - never raised: the report
    /// of a run gives a note for it and goes on. Red where the look's failure is raised.
    /// </summary>
    [Fact]
    public void ARecordWhoseStandingTheDiskWillNotGive_IsAnsweredAsOneThatCouldNotBeReadAtAll_ByEachReaderThatAnswersAnyway()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "run");
        var proof = temp.Combine("step", "proof.json");
        OrchestrationStore At(string path) => new(new KindFailsAt(harness.FileSystem, path, new IOException($"The device is not ready: '{path}'.")), harness.Output);
        StoreUnread Unread(string path) => new($"The device is not ready: '{path}'", AsOne: false);

        Assert.Equal<(FlowProof?, StoreUnread?)>((null, Unread(proof)), At(proof).ReadProofOrWhy(proof));
        Assert.Equal<(FlowAffectedTestsFile?, (string, StoreUnread)?)>(
            (null, (layout.AffectedTestsFile, Unread(layout.AffectedTestsFile))),
            At(layout.AffectedTestsFile).ReadAffectedTestsOrWhy(layout, SpeltRun.ItemsOf(null, OrchestrationKit.Spelt)));
        Assert.Equal<(WorkflowDefinition?, StoreUnread?)>((null, Unread(layout.DefinitionFile)), At(layout.DefinitionFile).ReadDefinitionOrWhy(layout));
    }

    /// <summary>
    /// Every record an orchestrator and its agents keep, and every line of their logs, is told to a front end as it is
    /// written - what it is, and its own path - so one following a run reads the files it is handed and puts no path
    /// together, and nothing else is told it.
    /// </summary>
    [Fact]
    public async Task EveryRecordWritten_IsToldToAFrontEnd_WhatItIsAndWhere()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        var sink = new RecordingSink();

        using (var output = new EventHarnessOutput(sink, OperationId.New()))
        {
            var store = new OrchestrationStore(kit.Harness.FileSystem, output);
            var log = new OrchestrationLog(kit.Harness.FileSystem, TimeProvider.System, output, kit.Harness.OrchestrationStore);

            store.WriteOrchestrator(kit.Layout, kit.Harness.OrchestrationStore.ReadOrchestrator(kit.Layout)!);
            store.WriteAgent(kit.Layout, kit.Record("ag"));
            store.WriteSeed(kit.Layout, "ag", kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag")!);
            store.WriteAppliedRows(kit.Layout, "ag", new AppliedRowsRecord { Rows = [] });
            store.SayOfIssue(kit.Layout, "ag", "D-A-B-C", new() { Closed = new("done", "a test") });
            log.Append(kit.Layout, "ag", "test", CommandOutcome.Ok("done"), Token);
        }

        Assert.Equal(
            [
                new RecordWritten("an orchestrator's record", kit.Layout.RecordFile),
                new RecordWritten("an agent's record", kit.Layout.AgentRecordFile("ag")),
                new RecordWritten("an agent's seed", kit.Layout.SeedFile("ag")),
                new RecordWritten("the record of an agent's applied rows", kit.Layout.AppliedRowsFile("ag")),
                new RecordWritten("the record of an agent's issues", kit.Layout.IssuesFile("ag")),
                new RecordWritten("an orchestrator's log", kit.Layout.LogFile("ag")),
            ],
            sink.Seen.Select(@event => @event with { Operation = null, Sequence = 0, At = default }));
    }

    /// <summary>
    /// An append to an orchestrator's log another update of the file holds - as another process's would - waits for as long
    /// as the holder holds it, never giving up at a window of its own: a quarter of an hour on its clock, told at five, ten
    /// and fifteen minutes as the command's own line naming the file, and the line is written once the holder lets go.
    /// </summary>
    [Fact]
    public async Task AWrite_WaitsWhileTheHolderLives()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var clock = new TimerClock();
        var told = new ConcurrentQueue<string>();
        var output = Substitute.For<IHarnessOutput>();
        output.When(said => said.Info("test", Arg.Any<string>())).Do(call => told.Enqueue(call.ArgAt<string>(1)));
        var log = new OrchestrationLog(kit.Harness.FileSystem, clock, output, kit.Harness.OrchestrationStore);
        var file = kit.Layout.LogFile("ag");
        using var holding = new ManualResetEventSlim();
        using var letGo = new ManualResetEventSlim();

        // Another update of the log holds it, on a thread of its own, until it is let go.
        var holder = Task.Factory.StartNew(
            () => MachineWideFile.Update(TestFiles.Here, file, TimeSpan.FromSeconds(5), () =>
            {
                holding.Set();
                letGo.Wait(Token);
                return true;
            }),
            Token,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
        holding.Wait(Token);

        var append = Task.Run(() => log.Append(kit.Layout, "ag", "test", CommandOutcome.Ok("done")), Token);

        for (var tellings = 0; tellings < 3; tellings++)
        {
            await clock.WaitingAsync().WaitAsync(ClockDrive.Within, Token);
            clock.Advance(Waits.SaidEvery);
        }

        await clock.WaitingAsync().WaitAsync(ClockDrive.Within, Token);
        Assert.False(append.IsCompleted, "the append waits while the holder holds the log");

        letGo.Set();
        Assert.True(await holder.WaitAsync(ClockDrive.Within, Token));

        Assert.Equal(file, await append.WaitAsync(ClockDrive.Within, Token));
        Assert.Equal(["test"], log.Read(file).Select(entry => entry.Command));
        Assert.Equal(
            [
                $"has waited 5m00s for another process's change of '{file}'",
                $"has waited 10m00s for another process's change of '{file}'",
                $"has waited 15m00s for another process's change of '{file}'",
            ],
            told);
    }

    /// <summary>
    /// A log keeps every line appended to it, in order: each append writes its line after the lines before it, and a read
    /// takes them a line at a time.
    /// </summary>
    [Fact]
    public async Task ALog_KeepsEveryLineAppendedToIt_InOrder()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var log = new OrchestrationLog(kit.Harness.FileSystem, TimeProvider.System, kit.Harness.Output, kit.Harness.OrchestrationStore);
        var file = kit.Layout.LogFile("ag");

        foreach (var at in Enumerable.Range(1, 3))
        {
            log.Append(kit.Layout, "ag", $"command {at}", CommandOutcome.Ok($"done {at}"), Token);
        }

        Assert.Equal(["command 1", "command 2", "command 3"], log.Read(file).Select(entry => entry.Command));
        Assert.Equal(["done 1", "done 2", "done 3"], log.Read(file).Select(entry => entry.Message));
    }

    /// <summary>
    /// A log over many commands writes of itself what each line adds alone: the line is appended after the lines before it,
    /// which are neither read nor written again, so the bytes its appends write grow with its lines, never with its lines
    /// times its length. Red where an append writes the log whole again.
    /// </summary>
    [Fact]
    public async Task ALogOverManyCommands_WritesOfItselfWhatEachLineAddsAlone()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var files = new CountedFiles(kit.Harness.FileSystem);

        // A clock that stands still: every line is the same, so the bytes one adds are the same at any length.
        var log = new OrchestrationLog(files, new ManualClock(), kit.Harness.Output, kit.Harness.OrchestrationStore);
        var file = kit.Layout.LogFile("ag");
        var appended = 0;

        _ = LinearWork.Grows(
            lines =>
            {
                for (; appended < lines; appended++)
                {
                    _ = log.Append(kit.Layout, "ag", "test", CommandOutcome.Ok("done"), Token);
                }

                return files.WrittenTo(Path.GetFileName(file));
            },
            10,
            "the bytes a log's appends write");

        Assert.Equal(Enumerable.Repeat("test", 30), log.Read(file).Select(entry => entry.Command));
    }

    /// <summary>
    /// What an append cut off as it wrote left after a log's last whole line is set aside by a read and cut by the next
    /// append, whose line follows the whole ones; a whole line that does not read is refused by its number. Red where the
    /// log is read or appended to as a document written whole, which reads the torn tail as a line or writes the next line
    /// onto it.
    /// </summary>
    [Fact]
    public async Task ALogWhoseLastAppendWasCutOff_IsReadToItsLastWholeLine_AndTheNextAppendCutsWhatWasLeft()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var log = new OrchestrationLog(kit.Harness.FileSystem, TimeProvider.System, kit.Harness.Output, kit.Harness.OrchestrationStore);
        var file = kit.Layout.LogFile("ag");

        _ = log.Append(kit.Layout, "ag", "first", CommandOutcome.Ok("done"), Token);
        var whole = File.ReadAllText(file);

        // Half a line, as an append cut off as it wrote leaves it.
        File.AppendAllText(file, "{\"at\":\"2026-");

        Assert.Equal(["first"], log.Read(file).Select(entry => entry.Command));

        _ = log.Append(kit.Layout, "ag", "second", CommandOutcome.Ok("done"), Token);
        var after = File.ReadAllText(file);

        Assert.Equal(["first", "second"], log.Read(file).Select(entry => entry.Command));
        Assert.Equal((true, 2), (after.StartsWith(whole, StringComparison.Ordinal), after.Count(character => character == '\n')));

        File.AppendAllText(file, "null\n");

        var refused = Assert.Throws<HarnessException>(() => log.Read(file));

        Assert.Equal((HarnessExit.Refused, $"'{file}' line 3 does not read as a log's line: it holds null."), (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// A log that could not take a line for a failure no place made says so in a line of the answer, which stands; one whose
    /// write meets a place the walk could not see past - bare, or carried by a refusal - raises it, for the caller to say as a
    /// place is: never a line that drops the place.
    /// </summary>
    [Theory]
    [InlineData("file")]
    [InlineData("place")]
    [InlineData("carried")]
    public async Task ALogThatCannotTakeALine_SaysSo_SaveAPlace_WhichItRaises(string meeting)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var file = kit.Layout.LogFile("ag");
        var untold = new DssHarness.Core.FileSystem.UntoldPathException(file, kit.Layout.Directory, UntoldPast.Why);
        Exception met = meeting switch
        {
            "file" => new UnauthorizedAccessException("Access to the path is denied."),
            "place" => untold,
            _ => KnownCauses.Refusal(untold),
        };
        var log = new OrchestrationLog(new LogWritesMeet(kit.Harness.FileSystem, file, met), TimeProvider.System, kit.Harness.Output, kit.Harness.OrchestrationStore);
        var outcome = CommandOutcome.Ok("done");

        if (meeting == "file")
        {
            var said = log.Record(kit.Layout, "ag", "test", outcome);

            Assert.Equal((HarnessExit.Success, "done"), (said.ExitCode, said.Message));
            Assert.Equal([$"its log '{file}' could not take this line: Access to the path is denied"], said.Details ?? []);
            return;
        }

        Assert.Same(met, Assert.ThrowsAny<Exception>(() => log.Record(kit.Layout, "ag", "test", outcome)));
    }

    /// <summary>
    /// A log whose write meets the stop its line is written under raised together with a defect of this tool's raises the
    /// defect as it is - the stop beside it - never says the line was one the log could not take, the defect dropped with the
    /// stop, for a defect is never hidden behind a stop (KnownCauses.StoppedWithoutDefect). Red where the log's stop catch
    /// reads a stop beside a defect as a stop (OrchestrationLog.Recorded).
    /// </summary>
    [Fact]
    public async Task ALogWhoseWriteMeetsAStopBesideADefect_RaisesTheDefect_NeverALineItCouldNotTake()
    {
        using var temp = new TempDirectory();
        using var work = new CancellationTokenSource();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var file = kit.Layout.LogFile("ag");
        await work.CancelAsync();
        var met = KnownCauses.BesideFailure(new OperationCanceledException(work.Token), new InvalidOperationException("the line's table is broken."));
        var log = new OrchestrationLog(new LogWritesMeet(kit.Harness.FileSystem, file, met), TimeProvider.System, kit.Harness.Output, kit.Harness.OrchestrationStore);

        Assert.Same(met, Assert.ThrowsAny<Exception>(() => log.Recorded(kit.Layout, "ag", "test", CommandOutcome.Ok("done"), work.Token)));
        Assert.True(KnownCauses.MeaningAmong(met).Defect);
        Assert.False(File.Exists(file));
    }

    /// <summary>
    /// A log whose write meets the stop its line is written under raised together with something else keeps what was met
    /// beside the stop: a place the walk could not see past - bare, or carried by a refusal - passes, for the caller to say as
    /// a place is, never a line the log could not take with the place dropped; a failure of a file's is said after the stop's
    /// words in the line the log could not take, the answer standing (KnownCauses.StopWords). A command that writes its line
    /// through Record - agent create, create-orchestrator - then ends as the two mean together: the stop's code, the place
    /// carried and said after its words (KnownCauses.MeaningAmong, as CommandSession reads what a command raised). Red where
    /// the log's stop catch takes a stop beside a place, or says the stop's words alone (OrchestrationLog.Recorded), or where a
    /// stop beside a place ends such a command refused.
    /// </summary>
    [Theory]
    [InlineData("file")]
    [InlineData("place")]
    [InlineData("carried")]
    public async Task ALogWhoseWriteMeetsAStopBesideSomethingElse_KeepsWhatWasMetBesideIt(string meeting)
    {
        using var temp = new TempDirectory();
        using var work = new CancellationTokenSource();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var file = kit.Layout.LogFile("ag");
        var untold = new DssHarness.Core.FileSystem.UntoldPathException(file, kit.Layout.Directory, UntoldPast.Why);
        await work.CancelAsync();
        Exception beside = meeting switch
        {
            "file" => new UnauthorizedAccessException("Access to the path is denied."),
            "place" => untold,
            _ => KnownCauses.Refusal(untold),
        };
        var met = KnownCauses.BesideFailure(new OperationCanceledException(work.Token), beside);
        var log = new OrchestrationLog(new LogWritesMeet(kit.Harness.FileSystem, file, met), TimeProvider.System, kit.Harness.Output, kit.Harness.OrchestrationStore);

        if (meeting == "file")
        {
            var (said, taken) = log.Recorded(kit.Layout, "ag", "test", CommandOutcome.Ok("done"), work.Token);
            var line = Assert.Single(said.Details ?? []);

            Assert.Equal((HarnessExit.Success, "done", false), (said.ExitCode, said.Message, taken));
            Assert.StartsWith($"its log '{file}' could not take this line: the stop came as it waited to write it", line, StringComparison.Ordinal);
            Assert.Contains("Access to the path is denied", line, StringComparison.Ordinal);
            return;
        }

        Assert.Same(met, Assert.ThrowsAny<Exception>(() => log.Recorded(kit.Layout, "ag", "test", CommandOutcome.Ok("done"), work.Token)));
        Assert.Same(untold, KnownCauses.PlaceAmong(met));

        var ended = KnownCauses.MeaningAmong(Assert.ThrowsAny<Exception>(() => log.Record(kit.Layout, "ag", "test", CommandOutcome.Ok("done"))));

        Assert.Equal((HarnessExit.Cancelled, false, untold), (ended.ExitCode, ended.Defect, ended.Untold));
    }

    /// <summary>
    /// A run whose record this process cannot look at is among the repository's, for it may be one, and the read of it says
    /// what the look met. Red where that look ends the listing of every other (OrchestrationStore.Orchestrators).
    /// </summary>
    [Fact]
    public async Task ARunWhoseRecordCannotBeLookedAt_IsAmongTheRepositorys_AndItsReadSaysWhy()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var other = await kit.Harness.OrchestratorService.CreateAsync(kit.Main, "o2", "model-a", null, session: null, Token);
        Assert.True(other.Succeeded, OrchestrationKit.Describe(other));
        var store = new OrchestrationStore(new LookMeets(kit.Harness.FileSystem, kit.Layout.RecordFile, new UnauthorizedAccessException("Access to the path is denied.")), kit.Harness.Output);

        var listed = store.Orchestrators(new HarnessLayout(kit.Main, kit.Main));

        Assert.Equal(["o1", "o2"], listed.Select(run => run.Name));
        Assert.Equal(HarnessExit.FileFailed, Assert.Throws<HarnessException>(() => store.Gone(listed[0])).ExitCode);
    }

    /// <summary>
    /// A held read of a run's record that found none looks whether the run went through the one owner of that
    /// (OrchestrationStore.Gone), and what the look meets is raised, never read as a run that stands with nothing gone: a
    /// place it could not see past as it came, a failure no place made as a file failure naming the record (16). Red where
    /// the look takes either as "cannot tell" and answers the run as standing (OrchestrationStore.HeldAsync's look).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AHeldReadWhoseLookAtTheRunMeetsSomething_RaisesIt_NeverAStandingRun(bool place)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var record = kit.Layout.RecordFile;
        var untold = new DssHarness.Core.FileSystem.UntoldPathException(record, kit.Layout.Directory, UntoldPast.Why);
        Exception met = place ? untold : new UnauthorizedAccessException("Access to the path is denied.");
        var store = new OrchestrationStore(new LookMeets(kit.Harness.FileSystem, record, met), kit.Harness.Output);

        var raised = Assert.ThrowsAny<Exception>(() => store.OfTheRun<string>(kit.Layout, () => null));

        if (place)
        {
            Assert.Same(untold, raised);
            return;
        }

        var failed = Assert.IsType<HarnessException>(raised);
        Assert.Equal(
            (HarnessExit.FileFailed, $"'{record}', {OrchestrationStore.OrchestratorRecordKind}, could not be read: Access to the path is denied. Nothing was changed."),
            (failed.ExitCode, failed.Message));
    }

    /// <summary>
    /// A held read of a run's records that fails, whose look at whether the run went meets something too - a place it could
    /// not see past - raises both, the read's failure first and the look's beside it (OrchestrationStore.Beside), neither
    /// hiding the other. Red where the look's raise replaces the read's failure, or the read's is raised as it came alone.
    /// </summary>
    [Fact]
    public async Task AHeldReadThatFails_WhoseLookAtTheRunMeetsAPlace_RaisesBoth()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var record = kit.Layout.RecordFile;
        var untold = new DssHarness.Core.FileSystem.UntoldPathException(record, kit.Layout.Directory, UntoldPast.Why);
        var store = new OrchestrationStore(new LookMeets(kit.Harness.FileSystem, record, untold), kit.Harness.Output);
        var failed = new HarnessException(HarnessExit.FileFailed, "the run's state could not be read.");

        var raised = Assert.ThrowsAny<Exception>(() => store.OfTheRun<string>(kit.Layout, () => throw failed));

        Assert.Equal(new Exception[] { failed, untold }, KnownCauses.EachKept(raised));
    }

    /// <summary>
    /// Each door that reads what its write goes over - a stop asked, an answer and an amendment handed, an update recorded
    /// - runs what its caller takes there (a run verb's sweep) once that read has passed and before it writes: a file that
    /// does not read refuses the write in the read's own words, and what was to be taken is never run. Red where a door
    /// takes it before its read (OrchestrationStore.AskStopFile, AddToInbox, AddAmendmentToInbox, AddUpdate).
    /// </summary>
    /// <param name="writer">The door, by the name <see cref="WriteAs"/> gives it.</param>
    [Theory]
    [InlineData("stop")]
    [InlineData("answer")]
    [InlineData("amendment")]
    [InlineData("update")]
    public async Task ADoorRefusedByItsOwnRead_TakesNothing_AndATakingDoorTakesOnce(string writer)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var store = kit.Harness.OrchestrationStore;
        var run = kit.Layout;
        var at = DateTimeOffset.UnixEpoch;
        var taken = 0;
        var file = writer switch
        {
            "stop" => run.StopFile,
            "update" => run.UpdatesFile,
            _ => run.InboxFile,
        };

        void Write() => _ = writer switch
        {
            "stop" => store.AskStopFile(run, FlowStopFile.Asked(new FlowStopPause(All: false, at), stop: null), () => taken++),
            "answer" => Done(() => store.AddToInbox(run, new FlowInboxAnswer("first", "q1", "go", at), () => taken++)),
            "amendment" => Done(() => store.AddAmendmentToInbox(run, new FlowInboxAmendment("first", "narrow it", at, FlowService.AmendCommand), () => taken++)),
            _ => (object)store.AddUpdate(run, at, id => new FlowUpdateEntry(id, FlowUpdateCauses.Amendment, FlowUpdateStates.Queued, at, Amendment: "narrow it", Through: FlowService.AmendCommand), () => taken++),
        };

        Write();
        Assert.Equal(1, taken);

        File.WriteAllText(file, "{ not one");
        var unread = writer switch
        {
            "stop" => Assert.Throws<HarnessException>(() => store.ReadStopFile(run)),
            "update" => Assert.Throws<HarnessException>(() => store.ReadFlowUpdates(run)),
            _ => Assert.Throws<HarnessException>(() => store.ReadInbox(run)),
        };

        var refused = Assert.Throws<HarnessException>(Write);

        Assert.Equal((unread.ExitCode, unread.Message, 1), (refused.ExitCode, refused.Message, taken));
        Assert.Equal("{ not one", File.ReadAllText(file));
    }

    /// <summary>Runs <paramref name="write"/>, for a door that answers nothing, as a value a switch can give.</summary>
    /// <param name="write">The write.</param>
    private static object? Done(Action write)
    {
        write();
        return null;
    }

    /// <summary>What a command writes of a run with no live engine holding it, by the name a row gives it.</summary>
    /// <param name="writer">The writer.</param>
    /// <param name="kit">The run.</param>
    /// <param name="run">The run's layout, as the command read it.</param>
    private static void WriteAs(string writer, OrchestrationKit kit, OrchestratorLayout run)
    {
        var store = kit.Harness.OrchestrationStore;
        var at = DateTimeOffset.UnixEpoch;

        switch (writer)
        {
            case "stop":
                _ = store.AskStopFile(run, FlowStopFile.Asked(new FlowStopPause(All: false, at), stop: null));
                break;
            case "answer":
                store.AddToInbox(run, new FlowInboxAnswer("first", "q1", "go", at));
                break;
            case "amendment":
                store.AddAmendmentToInbox(run, new FlowInboxAmendment("first", "narrow it", at, FlowService.AmendCommand));
                break;
            case "graph":
                store.BeginGraphSyncs(run).Dispose();
                break;
            case "update":
                _ = store.AddUpdate(run, at, id => new FlowUpdateEntry(id, FlowUpdateCauses.Amendment, FlowUpdateStates.Queued, at, Amendment: "narrow it", Through: FlowService.AmendCommand));
                break;
            default:
                _ = kit.Harness.OrchestrationLog.Append(run, "ag", "test", CommandOutcome.Ok("done"), Token);
                break;
        }
    }

    /// <summary>
    /// Every write of a run made with no live engine holding it goes through one door: over a run deleted since the command
    /// read it - by its deletion, or its folder removed by hand - it is refused in the words of one that is not there, and
    /// brings no folder of the run back.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="byHand">Whether the folder is removed by hand; else by the run's deletion.</param>
    [Theory]
    [InlineData("stop", false)]
    [InlineData("stop", true)]
    [InlineData("answer", false)]
    [InlineData("answer", true)]
    [InlineData("amendment", false)]
    [InlineData("amendment", true)]
    [InlineData("update", false)]
    [InlineData("update", true)]
    [InlineData("log", false)]
    [InlineData("log", true)]
    [InlineData("graph", false)]
    [InlineData("graph", true)]
    public async Task AWriteOfARunThatIsGone_IsRefused_AndBringsNoFolderBack(string writer, bool byHand)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var run = kit.Layout.ReadAs(kit.Harness.OrchestrationStore.ReadOrchestrator(kit.Layout)!);

        if (byHand)
        {
            Directory.Delete(run.Directory, recursive: true);
        }
        else
        {
            Assert.Equal(HarnessExit.Success, (await kit.Harness.OrchestratorService.DeleteAsync(kit.Main, run.Name, deleteEvidence: true, Token)).ExitCode);
        }

        var refused = Assert.Throws<HarnessException>(() => WriteAs(writer, kit, run));

        Assert.Equal((HarnessExit.Refused, OrchestrationReports.NoOrchestrator(run.Name)), (refused.ExitCode, refused.Message));
        Assert.True(OrchestratorGoneException.Is(refused));
        Assert.False(Directory.Exists(run.Directory));
    }

    /// <summary>
    /// A record there that does not read is no run gone: what is written of the run is written, whether or not the command
    /// read the record whole before.
    /// </summary>
    /// <param name="read">Whether the command read the record before it broke.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWriteOfARunWhoseRecordDoesNotRead_IsMade(bool read)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var run = read ? kit.Layout.ReadAs(kit.Harness.OrchestrationStore.ReadOrchestrator(kit.Layout)!) : kit.Layout;
        File.WriteAllText(run.RecordFile, "not a record");

        WriteAs("answer", kit, run);

        Assert.Equal("first", Assert.Single(kit.Harness.OrchestrationStore.ReadInbox(run)!.Answers).Id);
    }

    /// <summary>
    /// A run made again by the name of the one a command read is another: what was meant for the one before is refused, saying
    /// so, and written to neither; a command that read no record takes the one that stands.
    /// </summary>
    [Fact]
    public async Task AWriteOfARunMadeAgainByItsName_IsRefused_WhereTheCommandReadTheOneBefore()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var store = kit.Harness.OrchestrationStore;
        var before = store.ReadOrchestrator(kit.Layout)!;
        var run = kit.Layout.ReadAs(before);

        Directory.Delete(run.Directory, recursive: true);
        kit.Harness.RunStands(kit.Layout, before.CreatedAt.AddTicks(1));

        var refused = Assert.Throws<HarnessException>(() => WriteAs("answer", kit, run));

        Assert.Equal((HarnessExit.Refused, OrchestrationReports.AnotherMade(run.Name)), (refused.ExitCode, refused.Message));
        Assert.True(OrchestratorGoneException.Is(refused));
        Assert.False(File.Exists(run.InboxFile));

        WriteAs("answer", kit, kit.Layout);

        Assert.Equal("first", Assert.Single(store.ReadInbox(run)!.Answers).Id);
    }

    /// <summary>
    /// A command's log line over an orchestrator deleted as the command ended leaves its answer and code as they stand: one
    /// line says the log could not take it and why, and the log is said not taken, so no answer names it among its records.
    /// </summary>
    [Fact]
    public async Task ALogLineOfAnOrchestratorThatIsGone_LeavesTheAnswerStanding_TheLogSaidUntaken()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        Directory.Delete(kit.Layout.Directory, recursive: true);

        var (said, taken) = kit.Harness.OrchestrationLog.Recorded(kit.Layout, "ag", "test", CommandOutcome.Ok("done"), CancellationToken.None);

        Assert.Equal((HarnessExit.Success, "done", false), (said.ExitCode, said.Message, taken));
        Assert.Equal(
            [$"its log '{kit.Layout.LogFile("ag")}' could not take this line: {OrchestrationReports.NoOrchestrator(kit.Layout.Name).TrimEnd('.')}"],
            said.Details ?? []);
        Assert.False(Directory.Exists(kit.Layout.Directory));
    }

    /// <summary>The file system, but for a look at what is at <paramref name="path"/>, which meets <paramref name="met"/>.</summary>
    private sealed class LookMeets(DssHarness.Core.FileSystem.IFileSystem inner, string path, Exception met) : PassThroughFileSystem(inner)
    {
        public override DssHarness.Core.FileSystem.PathKind KindOf(string looked)
            => string.Equals(looked, path, StringComparison.Ordinal) ? throw met : base.KindOf(looked);
    }

    /// <summary>
    /// A file system whose every write of one file meets what a test gives: a whole write as it is asked, and a line
    /// appended as it is written - the file opened to append to holding nothing, and never made on the disk.
    /// </summary>
    private sealed class LogWritesMeet(DssHarness.Core.FileSystem.IFileSystem inner, string path, Exception met) : PassThroughFileSystem(inner)
    {
        public override void WriteAtomic(string written, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (string.Equals(written, path, StringComparison.Ordinal))
            {
                throw met;
            }

            base.WriteAtomic(written, write, cancellationToken);
        }

        public override DssHarness.Core.FileSystem.IAppendFile OpenForAppend(string opened)
            => string.Equals(opened, path, StringComparison.Ordinal) ? new Meeting(met) : base.OpenForAppend(opened);

        /// <summary>An empty file to append to, whose every line written meets <paramref name="met"/>.</summary>
        private sealed class Meeting(Exception met) : DssHarness.Core.FileSystem.IAppendFile
        {
            public long Length => 0;

            public void ReadExactlyAt(long position, Span<byte> buffer) => throw new EndOfStreamException("the file holds nothing.");

            public void TruncateTo(long length)
            {
            }

            public void AppendFlushed(ReadOnlySpan<byte> bytes) => throw met;

            public void Dispose()
            {
            }
        }
    }

    /// <summary>An agent's record that does not read as one - in any of the ways a hand or a crash leaves it - is refused, naming its file.</summary>
    [Theory]
    [InlineData("not JSON")]
    [InlineData("a member no record has")]
    [InlineData("a member missing")]
    [InlineData("null where a value is declared")]
    [InlineData("a member written twice")]
    [InlineData("another kind")]
    [InlineData("closed with no closing")]
    [InlineData("a session ending in a line break")]
    [InlineData("a closing whose evidence is null")]
    [InlineData("a move of its base to that very base")]
    [InlineData("a move of its base to no commit")]
    [InlineData("what a move of its base was told, and no move")]
    [InlineData("what a move of its base was told, with an empty word")]
    [InlineData("what a move of its base removed, and no move")]
    [InlineData("what a move of its base removed, with an empty name")]
    [InlineData("its own changes said in it")]
    public async Task AnAgentRecordThatDoesNotRead_IsRefused_NamingItsFile(string how)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag", session: "sess1");
        var file = kit.Layout.AgentRecordFile("ag");
        var text = File.ReadAllText(file);
        var based = kit.Record("ag").Base;

        File.WriteAllText(file, how switch
        {
            "not JSON" => "{",
            "a member no record has" => text.Replace("{", "{\n  \"extra\": 1,", StringComparison.Ordinal),
            "a member missing" => text.Replace("  \"model\": \"model-b\",\n", string.Empty, StringComparison.Ordinal),
            "null where a value is declared" => text.Replace("\"model\": \"model-b\"", "\"model\": null", StringComparison.Ordinal),
            "a member written twice" => text.Replace("{", "{\n  \"model\": \"model-c\",", StringComparison.Ordinal),
            "another kind" => text.Replace("\"kind\": \"agent\"", "\"kind\": \"orchestrator\"", StringComparison.Ordinal),
            "closed with no closing" => text.Replace("\"state\": \"live\"", "\"state\": \"closed\"", StringComparison.Ordinal),
            "a closing whose evidence is null" => text.Replace(
                "\"state\": \"live\"",
                "\"state\": \"closed\",\n  \"abandoned\": false,\n  \"closing\": { \"at\": \"2026-09-29T00:00:00+00:00\", \"evidence\": null, \"stamp\": \"1:1\", \"held\": {} }",
                StringComparison.Ordinal),
            "a move of its base to that very base" => text.Replace("\"state\": \"live\"", $"\"state\": \"live\",\n  \"moving\": \"{based}\"", StringComparison.Ordinal),
            "a move of its base to no commit" => text.Replace("\"state\": \"live\"", "\"state\": \"live\",\n  \"moving\": \"somewhere\"", StringComparison.Ordinal),
            "what a move of its base was told, and no move" => text.Replace(
                "\"state\": \"live\"",
                "\"state\": \"live\",\n  \"movingWith\": [ \"--merge\", \"a.txt\" ]",
                StringComparison.Ordinal),
            "what a move of its base was told, with an empty word" => text.Replace(
                "\"state\": \"live\"",
                "\"state\": \"live\",\n  \"moving\": \"0123456789abcdef0123456789abcdef01234567\",\n  \"movingWith\": [ \"--merge\", \"\" ]",
                StringComparison.Ordinal),
            "what a move of its base removed, and no move" => text.Replace(
                "\"state\": \"live\"",
                "\"state\": \"live\",\n  \"movingRemoved\": [ \"a.txt\" ]",
                StringComparison.Ordinal),
            "what a move of its base removed, with an empty name" => text.Replace(
                "\"state\": \"live\"",
                "\"state\": \"live\",\n  \"moving\": \"0123456789abcdef0123456789abcdef01234567\",\n  \"movingRemoved\": [ \"\" ]",
                StringComparison.Ordinal),
            "its own changes said in it" => text.Replace("{", "{\n  \"changesKept\": true,", StringComparison.Ordinal),
            _ => text.Replace("\"session\": \"sess1\"", "\"session\": \"sess1\\n\"", StringComparison.Ordinal),
        });

        Assert.NotEqual(text, File.ReadAllText(file));

        var refused = Assert.Throws<HarnessException>(() => kit.Harness.OrchestrationStore.ReadAgent(kit.Layout, "ag"));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains(file, refused.Message);
    }

    /// <summary>
    /// A record that says it only reads names its tree - a repository of its own at its address, the worktrees root it was
    /// made under - with the three together, or, written by an older tool before such an agent had a tree, none of them nor
    /// a base; it never records a move of a base, nor a session, nor that changes of its own are kept, and the step its
    /// tree was last brought for is a step's attempt, counted from 1. A record that says nothing - which is every record an
    /// older tool wrote of an agent whose work is folded - holds all of its worktree's members. Each is refused where it is
    /// not so. An <c>access</c> that names no kind of agent is refused on any record, never read as the default kind.
    /// </summary>
    [Theory]
    [InlineData("no worktrees root", "it only reads, and records a worktree and no worktrees root it was made under")]
    [InlineData("a linked worktree", "a release before v0.6.19 made this agent, its worktree one of git's linked worktrees")]
    [InlineData("a root and no worktree", "it only reads, records no worktree, and records the worktrees root '")]
    [InlineData("a base and no tree", "it only reads, records no worktree, and records the base '")]
    [InlineData("a move of its base", "it only reads, and records a move of a base to")]
    [InlineData("what a move of its base was told", "it only reads, and records what a move of a base was told")]
    [InlineData("what a move of its base removed", "it only reads, and records what a move of a base removed")]
    [InlineData("a session", "it only reads, and records the session 'sess1'")]
    [InlineData("its own changes kept", "it only reads, and says its own changes are kept")]
    [InlineData("an access no agent has", "its access is 'banana', and an agent's is 'read' or 'write'")]
    [InlineData("closed with no closing", "it is closed, and records no closing, or records a deletion")]
    [InlineData("a tree brought for no attempt", "the step its tree was last brought for: its attempt is 0, and an attempt counts from 1")]
    [InlineData("a tree brought for no step", "the step its tree was last brought for: it names no step")]
    public async Task ARecordThatReads_HoldingWhatSuchAnAgentNeverHolds_IsRefused(string what, string why)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateReadingAgentAsync("ag");
        var file = kit.Layout.AgentRecordFile("ag");
        var text = File.ReadAllText(file);

        var beside = DssHarness.Core.Execution.BesideRecord.FileOf(file, OrchestrationStore.ChangesKeptKind);

        // Its own changes said kept, as this build says it: beside the record, naming it and its seed as they are written.
        string KeptBeside(string record)
        {
            var digest = DssHarness.Core.FileSystem.FileContentHash.Of(stream => DssHarness.Core.FileSystem.JsonStateFile.Encode(stream, kit.Harness.OrchestrationStore.ReadAgent(kit.Layout, "ag")!));
            var seed = File.Exists(kit.Layout.SeedFile("ag")) ? DssHarness.Core.FileSystem.FileContentHash.Of(File.ReadAllBytes(kit.Layout.SeedFile("ag"))) : null;
            File.WriteAllText(beside, System.Text.Json.JsonSerializer.Serialize(new[] { new { record = digest, seed } }));
            return record;
        }

        static string Without(string text, params string[] keys)
            => keys.Aggregate(text, (left, key) => System.Text.RegularExpressions.Regex.Replace(left, $"\n  \"{key}\": [^\n]*,", string.Empty));

        File.WriteAllText(file, what switch
        {
            "no worktrees root" => Without(text, "worktreesRoot"),
            "a linked worktree" => Without(text, "tree"),
            "a root and no worktree" => Without(text, "worktree"),
            "a base and no tree" => Without(text, "worktree", "tree", "worktreesRoot"),
            "a move of its base" => text.Replace("{", "{\n  \"moving\": \"0123456789abcdef0123456789abcdef01234567\",", StringComparison.Ordinal),
            "what a move of its base was told" => text.Replace("{", "{\n  \"movingWith\": [ \"--merge\", \"a.txt\" ],", StringComparison.Ordinal),
            "what a move of its base removed" => text.Replace("{", "{\n  \"movingRemoved\": [ \"a.txt\" ],", StringComparison.Ordinal),
            "a session" => text.Replace("{", "{\n  \"session\": \"sess1\",", StringComparison.Ordinal),
            "its own changes kept" => KeptBeside(text),
            "closed with no closing" => text.Replace("\"state\": \"live\"", "\"state\": \"closed\"", StringComparison.Ordinal),
            "a tree brought for no attempt" => text.Replace("{", "{\n  \"readiedFor\": { \"instance\": \"think\", \"attempt\": 0 },", StringComparison.Ordinal),
            "a tree brought for no step" => text.Replace("{", "{\n  \"readiedFor\": { \"instance\": \" \", \"attempt\": 1 },", StringComparison.Ordinal),
            _ => text.Replace("\"access\": \"read\"", "\"access\": \"banana\"", StringComparison.Ordinal),
        });

        // Each case changed the record, or wrote beside it.
        Assert.True(File.Exists(beside) || !string.Equals(text, File.ReadAllText(file), StringComparison.Ordinal));

        var refused = Assert.Throws<HarnessException>(() => kit.Harness.OrchestrationStore.ReadAgent(kit.Layout, "ag"));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains(why, refused.Message);
    }

    /// <summary>
    /// A record an older tool wrote of an agent that only reads - <c>"access": "read"</c> and nothing of a tree, from
    /// before such an agent had one - still reads, as an agent that only reads whose tree is not there: no worktree path,
    /// for its next step's start makes the tree and records it.
    /// </summary>
    [Fact]
    public async Task ARecordAnOlderToolWroteOfAnAgentThatOnlyReads_StillReads_NamingNoTree()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        Directory.CreateDirectory(kit.Layout.AgentDirectory("ag"));
        File.WriteAllText(
            kit.Layout.AgentRecordFile("ag"),
            "{\n  \"kind\": \"agent\",\n  \"name\": \"ag\",\n  \"orchestrator\": \"o1\",\n  \"model\": \"model-b\",\n  \"createdAt\": \"2026-11-01T00:00:00+00:00\",\n"
                + "  \"access\": \"read\",\n  \"state\": \"live\"\n}\n");

        var record = kit.Harness.OrchestrationStore.ReadAgent(kit.Layout, "ag")!;

        Assert.True(record.Reads);
        Assert.Equal((null, null, null, null), (record.Worktree, record.Tree, record.WorktreesRoot, record.Base));
        Assert.Null(record.WorktreePath(new DssHarness.Core.Repository.HarnessLayout(kit.Main, kit.Main)));
    }

    /// <summary>
    /// A record that does not say it only reads names its worktree and the root it was made under, which were
    /// members of the type before there was another kind and are now its own to require; and it names no step its tree
    /// was brought for, for only the tree of an agent that only reads is ever brought anywhere.
    /// </summary>
    [Theory]
    [InlineData("worktree", "it records no worktree, and an agent whose work is folded has one of its own")]
    [InlineData("worktrees root", "it records no worktrees root, and an agent whose work is folded was made under one")]
    [InlineData("a tree brought for a step", "its work is folded, and it records its tree as brought for 'think'")]
    public async Task ARecordThatWrites_MissingItsWorktreeOrItsRoot_OrNamingAStepItsTreeWasBroughtFor_IsRefused(string what, string why)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        var file = kit.Layout.AgentRecordFile("ag");
        var record = kit.Record("ag");
        var text = File.ReadAllText(file);

        File.WriteAllText(file, what switch
        {
            "worktree" => text.Replace($"  \"worktree\": \"{record.Worktree}\",\n", string.Empty, StringComparison.Ordinal),
            "a tree brought for a step" => text.Replace("{", "{\n  \"readiedFor\": { \"instance\": \"think\", \"attempt\": 1 },", StringComparison.Ordinal),
            _ => text.Replace($"  \"worktreesRoot\": \"{record.WorktreesRoot}\",\n", string.Empty, StringComparison.Ordinal),
        });

        Assert.NotEqual(text, File.ReadAllText(file));

        var refused = Assert.Throws<HarnessException>(() => kit.Harness.OrchestrationStore.ReadAgent(kit.Layout, "ag"));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains(why, refused.Message);
    }

    /// <summary>
    /// A record copied from another agent's directory names that agent, and is refused where it is kept: every command
    /// on it acts on the name its record gives, and would act on the other agent.
    /// </summary>
    [Fact]
    public async Task ARecordCopiedFromAnotherAgent_IsRefused_AndNothingActsOnIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("a1");
        OrchestrationKit.Write(kit.Layout.AgentDirectory("a2"), "agent.json", File.ReadAllText(kit.Layout.AgentRecordFile("a1")));

        var refused = await Assert.ThrowsAsync<HarnessException>(() => kit.DeleteAsync("a2", apply: true, discard: true));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains("it names agent 'a1' of 'o1', and it is kept as 'a2' of 'o1'", refused.Message);
        Assert.Equal(AgentStates.Live, kit.Record("a1").State);
    }

    /// <summary>A seed naming a path with no digest, or an item that is null, is refused: a fold subtracting a seed read as best it can be subtracts the wrong set.</summary>
    [Theory]
    [InlineData("{\n  \"seededAt\": \"2026-09-29T00:00:00+00:00\",\n  \"empty\": false,\n  \"paths\": { \"a.txt\": null }\n}\n")]
    [InlineData("{\n  \"seededAt\": \"2026-09-29T00:00:00+00:00\",\n  \"empty\": false,\n  \"paths\": {},\n  \"absent\": [ null ]\n}\n")]
    [InlineData("{\n  \"seededAt\": \"2026-09-29T00:00:00+00:00\",\n  \"empty\": false,\n  \"paths\": {},\n  \"absent\": [ \"../outside\" ]\n}\n")]
    public async Task ASeedThatDoesNotRead_IsRefused(string seed)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        File.WriteAllText(kit.Layout.SeedFile("ag"), seed);

        var refused = Assert.Throws<HarnessException>(() => kit.Harness.OrchestrationStore.ReadSeed(kit.Layout, "ag"));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains(kit.Layout.SeedFile("ag"), refused.Message);
    }

    /// <summary>
    /// A record of the rows an agent's folds applied that names a row twice says so by the count's word
    /// (<see cref="ReportText.Times"/>), as every message that counts says it. Red where it says the count in digits.
    /// </summary>
    [Fact]
    public void AnAppliedRowsRecordNamingARowTwice_SaysItTwice()
    {
        var row = new DssHarness.Core.Anchors.AnchorRowDeclaration("D-AREA-TOPIC-ONE", "open", "t", "c", "r") { Priority = "P2" };

        Assert.Equal("it names row 'D-AREA-TOPIC-ONE' twice", new AppliedRowsRecord { Rows = [row, row] }.Problem());
    }

    /// <summary>
    /// A record of the rows an agent's folds applied that names a row twice, or declares one with a status or a priority
    /// that does not read, is refused naming its file: every row it records was one the registries took.
    /// </summary>
    [Theory]
    [InlineData("bogus", "P2", "D-AREA-TOPIC-TWO")]
    [InlineData("open", "P9", "D-AREA-TOPIC-TWO")]
    [InlineData("open", "P2", "D-AREA-TOPIC-ONE")]
    public async Task AnAppliedRowsRecordThatDoesNotRead_IsRefused_NamingItsFile(string status, string priority, string second)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        var file = kit.Layout.AppliedRowsFile("ag");

        string Record(string status, string priority, string second)
            => "{\n  \"rows\": [\n"
                + "    { \"id\": \"D-AREA-TOPIC-ONE\", \"status\": \"open\", \"trigger\": \"t\", \"closingWork\": \"c\", \"crossRefs\": \"r\", \"priority\": \"P2\" },\n"
                + $"    {{ \"id\": \"{second}\", \"status\": \"{status}\", \"trigger\": \"t\", \"closingWork\": \"c\", \"crossRefs\": \"r\", \"priority\": \"{priority}\" }}\n"
                + "  ]\n}\n";

        File.WriteAllText(file, Record("closed", "P3", "D-AREA-TOPIC-TWO"));
        Assert.Equal(2, kit.Harness.OrchestrationStore.ReadAppliedRows(kit.Layout, "ag")!.Rows.Count);

        File.WriteAllText(file, Record(status, priority, second));

        var refused = Assert.Throws<HarnessException>(() => kit.Harness.OrchestrationStore.ReadAppliedRows(kit.Layout, "ag"));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains(file, refused.Message);
    }

    /// <summary>
    /// The run's repository map is made once: two steps that start together and both find none take the map's section in
    /// turn, and the second reads the map the first kept rather than make one of its own - so both are given the same
    /// bytes, the prefix a client caches. What it was made from is kept before it, so a map is never kept without it.
    /// </summary>
    [Fact]
    public void TwoStepsThatFindNoMap_KeepOne_TheSecondReadingTheFirsts()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = CodebaseGraphTree.RecordLess(new HarnessLayout(temp.Path, temp.Path), "run");
        Exception? whileMaking = null;
        var secondMade = 0;

        // While the first makes its map, the map's section is held: another's take of it - another process's, here
        // another thread's - is refused at once, so no second map is made beside it.
        var first = harness.OrchestrationStore.MapOnce(layout, reads: null, () =>
        {
            // A thread of its own, never this one: a machine-wide section is the thread's that took it, taken again freely.
            TestThread.Start(() => whileMaking = Record.Exception(() => MachineWideFile.Update(TestFiles.Here, layout.GraphMapFile, TimeSpan.Zero, () => 0))).Join();
            return (["the first map"], new System.Text.Json.Nodes.JsonObject { ["by"] = "first" });
        }, Token);

        // The second, under the section after it, reads the map the first kept and makes none.
        var second = harness.OrchestrationStore.MapOnce(layout, reads: null, () =>
        {
            secondMade++;
            return (["the second map"], new System.Text.Json.Nodes.JsonObject { ["by"] = "second" });
        }, Token);

        Assert.Equal(HarnessExit.Refused, Assert.IsType<HarnessException>(whileMaking).ExitCode);
        Assert.Equal(("the first map", "the first map", 1, 0), (first.Map, second.Map, first.Pages, secondMade));
        Assert.Equal("the first map", File.ReadAllText(layout.GraphMapFile));
        Assert.Equal("""{"by":"first"}""", System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(layout.GraphMapMetaFileOf(reads: null)))!.ToJsonString());

        // Steps whose read rules differ keep a map each, beside the run's.
        Assert.Equal("a narrowed map", harness.OrchestrationStore.MapOnce(layout, "0123456789abcdef", () => (["a narrowed map"], new System.Text.Json.Nodes.JsonObject()), Token).Map);
        Assert.Equal("a narrowed map", File.ReadAllText(Path.Combine(layout.GraphDirectory, "map-0123456789abcdef.md")));
        Assert.Null(harness.OrchestrationStore.MapOnce(layout, "fedcba9876543210", () => null, Token).Map);
    }

    /// <summary>
    /// A map of several pages is kept with every one of them, its first page last: what it was made from first, as the
    /// maker made it, then the pages after the first, then the first - so a map.md that is there says its pages are, and
    /// no step reads a map whose rest is missing. The count comes back with it, read from the first page's own last line
    /// where the map was kept.
    /// </summary>
    [Fact]
    public void AMapOfSeveralPages_IsKeptWithItsPages_TheFirstPageLast()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = CodebaseGraphTree.RecordLess(new HarnessLayout(temp.Path, temp.Path), "run");
        var written = new List<string>();
        var store = new OrchestrationStore(new WritingFileSystem(harness.FileSystem, written), harness.Output);

        var made = store.MapOnce(layout, reads: null, () => ([FirstMapPage, "the second page", "the third page"], new System.Text.Json.Nodes.JsonObject { ["by"] = "one" }), Token);

        Assert.Equal((FirstMapPage, 3), (made.Map, made.Pages));
        Assert.Equal(
            [layout.GraphMapMetaFileOf(reads: null), layout.GraphMapPagesFileOf(reads: null), layout.GraphMapFileOf(reads: null)],
            written);
        Assert.Equal("                  42\n                  60\n\"the second page\"\n\"the third page\"\n", File.ReadAllText(layout.GraphMapPagesFileOf(reads: null)));
        Assert.Equal("""{"by":"one"}""", System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(layout.GraphMapMetaFileOf(reads: null)))!.ToJsonString());

        // A step after reads the first page as it is, and its count from that page.
        var again = store.MapOnce(layout, reads: null, () => throw new InvalidOperationException("the map was made again"), Token);

        Assert.Equal((FirstMapPage, 3), (again.Map, again.Pages));
    }

    /// <summary>
    /// A kept map's count is the one its first page tells every step, never another record's: what the map was made
    /// from, damaged or gone, leaves a step offered every page it is told there is - where a count read from that record
    /// would offer one page to a step told of three, which then asks for the rest and is refused.
    /// </summary>
    [Fact]
    public void AKeptMapsCount_IsTheOneItsFirstPageTells_WhateverBecameOfWhatItWasMadeFrom()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = CodebaseGraphTree.RecordLess(new HarnessLayout(temp.Path, temp.Path), "run");

        _ = harness.OrchestrationStore.MapOnce(layout, reads: null, () => ([FirstMapPage, "the second page", "the third page"], new System.Text.Json.Nodes.JsonObject()), Token);
        File.WriteAllText(layout.GraphMapMetaFileOf(reads: null), "{ not a record");

        var damaged = harness.OrchestrationStore.MapOnce(layout, reads: null, () => throw new InvalidOperationException("the map was made again"), Token);
        File.Delete(layout.GraphMapMetaFileOf(reads: null));
        var gone = harness.OrchestrationStore.MapOnce(layout, reads: null, () => throw new InvalidOperationException("the map was made again"), Token);

        Assert.Equal((FirstMapPage, 3), (damaged.Map, damaged.Pages));
        Assert.Equal((FirstMapPage, 3), (gone.Map, gone.Pages));
    }

    /// <summary>
    /// A page of a kept map is read by the one reader beside its writer, for the run's steps and a side-task's alike: a
    /// page from where it is kept, with the map's count; one past the last with no text, which the tool refuses with the
    /// range; and one the disk will not give back said with why, never thrown, for the map is a cache.
    /// </summary>
    [Fact]
    public void AKeptMapsPage_IsReadWhereItIsKept_APagePastTheLastHasNone_AndOneTheDiskWillNotGiveIsSaid()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = CodebaseGraphTree.RecordLess(new HarnessLayout(temp.Path, temp.Path), "run");
        var store = harness.OrchestrationStore;
        var (_, pages) = store.MapOnce(layout, "0123456789abcdef", () => ([FirstMapPage, "the second page", "the third page"], new System.Text.Json.Nodes.JsonObject()), Token);

        File.WriteAllText(layout.GraphMapPagesFileOf("0123456789abcdef"), "                  42\n                  60\n\"the second page\"\n");
        var lost = store.MapPage(layout, "0123456789abcdef", pages, 3);

        Assert.Equal(new GraphMapPage(3, FirstMapPage), store.MapPage(layout, "0123456789abcdef", pages, 1));
        Assert.Equal(new GraphMapPage(3, "the second page"), store.MapPage(layout, "0123456789abcdef", pages, 2));
        Assert.Equal(new GraphMapPage(3, null), store.MapPage(layout, "0123456789abcdef", pages, 4));
        Assert.Equal((0, (string?)null), (lost.Pages, lost.Text));
        Assert.False(string.IsNullOrWhiteSpace(lost.Why), "a page the disk would not give back was not said");
        Assert.False(lost.Why!.EndsWith('.'), lost.Why);

        // One whose own line does not read is said so too, and the page before it is given.
        File.WriteAllText(layout.GraphMapPagesFileOf("0123456789abcdef"), "                  42\n                  60\n\"the second page\"\n\"the third");

        Assert.Equal(new GraphMapPage(3, "the second page"), store.MapPage(layout, "0123456789abcdef", pages, 2));
        Assert.Equal(new GraphMapPage(0, null, $"its line of '{layout.GraphMapPagesFileOf("0123456789abcdef")}' does not read"), store.MapPage(layout, "0123456789abcdef", pages, 3));
    }

    /// <summary>
    /// A bind's wait for another process's bind of its place (<see cref="OrchestrationStore.HoldGraphResolvedAsync"/>) is told
    /// after <see cref="Waits.SaidSoon"/> of the store's clock and then each <see cref="Waits.SaidEvery"/>, naming the place, and lasts until the other
    /// lets go, then holding it - never refused for how long it took. Red where the wait is told of nothing, or by no place.
    /// </summary>
    [Fact]
    public async Task ABindsWaitForAnotherHoldOfItsPlace_IsToldNamingThePlace_UntilTheOtherLetsGo()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var place = temp.Combine("resolved", "csharp");
        var clock = new TimerClock();
        var told = new ConcurrentQueue<string>();
        var output = Substitute.For<IHarnessOutput>();
        output.When(said => said.Info(Arg.Any<string>(), Arg.Any<string>())).Do(call => told.Enqueue($"{call.ArgAt<string>(0)}: {call.ArgAt<string>(1)}"));
        var store = new OrchestrationStore(harness.FileSystem, output, clock);
        var other = await new OrchestrationStore(harness.FileSystem, harness.Output).HoldGraphResolvedAsync(place, TestContext.Current.CancellationToken);
        Task<IDisposable> holding;

        try
        {
            holding = store.HoldGraphResolvedAsync(place, TestContext.Current.CancellationToken);

            // Two of the wait's turns pass on its clock while the other holds the place, each told.
            foreach (var turn in new[] { Waits.SaidSoon, Waits.SaidEvery })
            {
                await clock.WaitingAsync().WaitAsync(ClockDrive.Within, TestContext.Current.CancellationToken);
                await clock.AdvanceAsync(turn);
            }

            await clock.WaitingAsync().WaitAsync(ClockDrive.Within, TestContext.Current.CancellationToken);
            Assert.False(holding.IsCompleted);
        }
        finally
        {
            other.Dispose();
        }

        using var held = await holding.WaitAsync(ClockDrive.Within, TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                $"{DssHarness.Core.Hosts.ToolPackage.Id}: has waited 5s for another process's bind of '{place}'",
                $"{DssHarness.Core.Hosts.ToolPackage.Id}: has waited 5m05s for another process's bind of '{place}'",
            ],
            told);
    }

    /// <summary>
    /// The store's wait for another process's section of a record it writes is measured on the store's clock, as every wait of
    /// its is (<see cref="OrchestrationStore.Clock"/>): told after <see cref="Waits.SaidSoon"/> of it and then each <see cref="Waits.SaidEvery"/>, naming the file, and
    /// lasting until the other lets go, then writing. Red where the store's sections wait on the system's clock.
    /// </summary>
    [Fact]
    public async Task AStoresWaitForAnotherProcesssSectionOfARecord_IsToldOnTheStoresClock_UntilTheOtherLetsGo()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (record, journal) = (temp.Combine("index.json"), temp.Combine("index.journal.jsonl"));
        var clock = new TimerClock();
        var told = new ConcurrentQueue<string>();
        var output = Substitute.For<IHarnessOutput>();
        output.When(said => said.Info(Arg.Any<string>(), Arg.Any<string>())).Do(call => told.Enqueue($"{call.ArgAt<string>(0)}: {call.ArgAt<string>(1)}"));
        var store = new OrchestrationStore(harness.FileSystem, output, clock);
        var index = new DssHarness.Core.Codebase.Languages.CSharpTreeIndex(DssHarness.Core.Codebase.Languages.CSharpTreeIndex.CurrentSchema, 1, [], new Dictionary<string, string>(StringComparer.Ordinal), new Dictionary<string, string>(StringComparer.Ordinal));
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();

        // Another process holds the journal's section until it is let go.
        var other = TestThread.Start(() => _ = MachineWideFile.Update(TestFiles.Here, journal, MachineWideFile.Window, _ => { }, TimeProvider.System, () =>
        {
            entered.Set();
            release.Wait(TestContext.Current.CancellationToken);
            return 0;
        }, TestContext.Current.CancellationToken));
        Task writing;

        try
        {
            entered.Wait(TestContext.Current.CancellationToken);
            writing = Task.Run(() => store.WriteGraphResolvedJournaled<DssHarness.Core.Codebase.Languages.CSharpTreeIndex, DssHarness.Core.Codebase.Languages.CSharpTreeIndexChange>(record, journal, DssHarness.Core.Codebase.Languages.CSharpTreeIndex.What, 10, null, name => index with { Journal = name }), TestContext.Current.CancellationToken);

            // Two of the wait's turns pass on the store's clock while the other holds the section, each told.
            foreach (var turn in new[] { Waits.SaidSoon, Waits.SaidEvery })
            {
                await clock.WaitingAsync().WaitAsync(ClockDrive.Within, TestContext.Current.CancellationToken);
                await clock.AdvanceAsync(turn);
            }

            await clock.WaitingAsync().WaitAsync(ClockDrive.Within, TestContext.Current.CancellationToken);
            Assert.False(writing.IsCompleted);
            Assert.False(File.Exists(record));
        }
        finally
        {
            release.Set();
            other.Join();
        }

        await writing.WaitAsync(ClockDrive.Within, TestContext.Current.CancellationToken);

        Assert.True(File.Exists(record));
        Assert.Equal(
            [
                $"{DssHarness.Core.Hosts.ToolPackage.Id}: has waited 5s for another process's change of '{journal}'",
                $"{DssHarness.Core.Hosts.ToolPackage.Id}: has waited 5m05s for another process's change of '{journal}'",
            ],
            told);
    }

    /// <summary>
    /// A bind's wait for another process's bind of its place ends with its token, holding nothing: the wait is said as
    /// cancelled, and once the other lets go the place is free for any. Red where the token does not end the wait.
    /// </summary>
    [Fact]
    public async Task ABindsWaitForAnotherHoldOfItsPlace_EndsWithItsToken_HoldingNothing()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var place = temp.Combine("resolved", "csharp");
        var name = OrchestrationStore.GraphResolvedLock(place);
        var other = await new OrchestrationStore(harness.FileSystem, harness.Output).HoldGraphResolvedAsync(place, TestContext.Current.CancellationToken);
        var waits = DssHarness.Core.Platform.MachineWideHold.WaitBegins(name);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Task<IDisposable> holding;

        try
        {
            holding = new OrchestrationStore(harness.FileSystem, harness.Output).HoldGraphResolvedAsync(place, stop.Token);
            await waits.WaitAsync(ClockDrive.Within, TestContext.Current.CancellationToken);
            await stop.CancelAsync();

            await Assert.ThrowsAsync<OperationCanceledException>(() => holding.WaitAsync(ClockDrive.Within, TestContext.Current.CancellationToken));
        }
        finally
        {
            other.Dispose();
        }

        using var free = DssHarness.Core.Platform.MachineWideMutex.TryHold(name, "the place after the wait ended");
        Assert.NotNull(free);
    }

    /// <summary>A map's first page of three, as the map writes it: its lines, then its last line naming the pages.</summary>
    private const string FirstMapPage = "at commit abc, 3 files and 9 declarations: the graph tool answers for the tree as it is now\n"
        + "map page 1 of 3 · the rest is on the pages after it, which a step whose graph is tools asks the graph for";

    /// <summary>A file system that notes each atomic write's path as it lands, around the real one.</summary>
    private sealed class WritingFileSystem(DssHarness.Core.FileSystem.IFileSystem inner, List<string> written) : PassThroughFileSystem(inner)
    {
        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            written.Add(path);
            base.WriteAtomic(path, write, cancellationToken);
        }
    }

    /// <summary>
    /// The real file system, except that <paramref name="path"/> leads past a place the walk could not see past: raised
    /// where what is there is looked at, where <paramref name="looked"/>, else where it is opened to be read.
    /// </summary>
    private sealed class UntoldAt(DssHarness.Core.FileSystem.IFileSystem inner, string path, bool looked, DssHarness.Core.FileSystem.UntoldPathException untold)
        : PassThroughFileSystem(inner)
    {
        public override DssHarness.Core.FileSystem.PathKind KindOf(string asked) => looked && Is(asked) ? throw untold : base.KindOf(asked);

        public override Stream OpenRead(string asked) => !looked && Is(asked) ? throw untold : base.OpenRead(asked);

        private bool Is(string asked) => string.Equals(Path.GetFullPath(asked), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The real file system, except that the file at <paramref name="path"/> cannot be deleted: <paramref name="failure"/> is thrown.</summary>
    private sealed class DeletesFail(DssHarness.Core.FileSystem.IFileSystem inner, string path, Exception failure) : PassThroughFileSystem(inner)
    {
        public override void DeleteFile(string asked)
        {
            if (string.Equals(Path.GetFullPath(asked), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
            {
                throw failure;
            }

            base.DeleteFile(asked);
        }
    }

    /// <summary>
    /// Every reader and writer of one agent by its name - its record, its seed, the rows its folds applied, its item's closure
    /// ledger, its steps' directories - reaches the agent's files only through the ask of its place
    /// (OrchestratorLayout.AgentPlaceAt, whose answer, AgentPlace, alone spells them): a link at the agents' directory or at
    /// the agent's own - another run's agent where it leads - is refused (13), naming the link and where it leads, and nothing
    /// there is read or written, its files' bytes as they were. Red where any of them spells a path of the agent past the ask:
    /// the other run's file is read as this run's, or written over.
    /// </summary>
    /// <param name="member">The reader or writer asked.</param>
    /// <param name="whole">Whether the link stands at the agents' directory, rather than at the agent's in it.</param>
    [Theory]
    [InlineData("ReadAgent", false)]
    [InlineData("ReadAgent", true)]
    [InlineData("WriteAgent", false)]
    [InlineData("WriteAgent", true)]
    [InlineData("ReadSeed", false)]
    [InlineData("ReadSeed", true)]
    [InlineData("WriteSeed", false)]
    [InlineData("WriteSeed", true)]
    [InlineData("ReadAppliedRows", false)]
    [InlineData("ReadAppliedRows", true)]
    [InlineData("WriteAppliedRows", false)]
    [InlineData("WriteAppliedRows", true)]
    [InlineData("ReadAgentIssues", false)]
    [InlineData("ReadAgentIssues", true)]
    [InlineData("SayOfIssue", false)]
    [InlineData("SayOfIssue", true)]
    [InlineData("TakeIssues", false)]
    [InlineData("TakeIssues", true)]
    [InlineData("ReadClosureLedger", false)]
    [InlineData("ReadClosureLedger", true)]
    [InlineData("WriteClosureLedger", false)]
    [InlineData("WriteClosureLedger", true)]
    [InlineData("InstanceDirectory", false)]
    [InlineData("InstanceDirectory", true)]
    public void EveryReaderAndWriterOfOneAgent_RefusesALinkAtItsPlace_AndLeavesWhatItLeadsToAsItWas(string member, bool whole)
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var harness = new HarnessFactory();
        var store = harness.OrchestrationStore;
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "run");

        // Another run's agent, whole: what a read through the link would take as this run's, and a write would change.
        var theirs = elsewhere.Combine("agents");
        var files = new[]
        {
            OrchestratorLayout.RecordFileName,
            OrchestratorLayout.SeedFileName,
            OrchestratorLayout.AppliedRowsFileName,
            OrchestratorLayout.IssuesFileName,
            OrchestratorLayout.ClosureLedgerFileName,
            Path.Combine(OrchestratorLayout.StepsDirectoryName, OrchestratorLayout.StepDirectoryName("think"), OrchestratorLayout.StepRecordFileName),
        };

        foreach (var file in files)
        {
            var path = Path.Combine(theirs, "a1", file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, $"the other run's {file}");
        }

        string link;
        Directory.CreateDirectory(layout.Directory);

        if (whole)
        {
            link = layout.AgentsDirectory;
            TestLinks.DirectoryLink(link, theirs);
        }
        else
        {
            Directory.CreateDirectory(layout.AgentsDirectory);
            link = layout.AgentDirectory("a1");
            TestLinks.DirectoryLink(link, Path.Combine(theirs, "a1"));
        }

        try
        {
            Action asked = member switch
            {
                "ReadAgent" => () => store.ReadAgent(layout, "a1"),
                "WriteAgent" => () => store.WriteAgent(layout, new AgentRecord { Kind = AgentRecord.KindName, Name = "a1", Orchestrator = "run", Model = "m", CreatedAt = DateTimeOffset.UnixEpoch, Access = AgentRecord.AccessRead, State = AgentStates.Live }),
                "ReadSeed" => () => store.ReadSeed(layout, "a1"),
                "WriteSeed" => () => store.WriteSeed(layout, "a1", new SeedRecord { SeededAt = DateTimeOffset.UnixEpoch, Empty = true, Paths = [] }),
                "ReadAppliedRows" => () => store.ReadAppliedRows(layout, "a1"),
                "WriteAppliedRows" => () => store.WriteAppliedRows(layout, "a1", new AppliedRowsRecord { Rows = [] }),
                "ReadAgentIssues" => () => store.ReadAgentIssues(layout, "a1"),
                "SayOfIssue" => () => store.SayOfIssue(layout, "a1", "D-A-B-C", new() { Closed = new("done", "a test") }),
                "TakeIssues" => () => store.TakeIssues(layout, "a1", 1),
                "ReadClosureLedger" => () => store.ReadClosureLedger(layout, "a1"),
                "WriteClosureLedger" => () => store.WriteClosureLedger(layout, "a1", new FlowClosureLedgerFile(1, "a1", [])),
                _ => () => layout.InstanceDirectory(harness.FileSystem, "think", "a1"),
            };

            var refused = Assert.Throws<HarnessException>(asked);

            Assert.Equal(
                (HarnessExit.Refused, $"No agent of 'run' is reached through a link: '{link}' is a link to '{harness.FileSystem.ResolveLinks(link)}'. Nothing was read, written or run through it; remove the link, or put the agent's directory back in its place."),
                (refused.ExitCode, refused.Message));
            Assert.Equal(
                files.Select(file => (Path: Path.Combine(theirs, "a1", file), Text: $"the other run's {file}")).OrderBy(file => file.Path, StringComparer.Ordinal).ToArray(),
                Directory.EnumerateFiles(theirs, "*", SearchOption.AllDirectories).Select(path => (Path: path, Text: File.ReadAllText(path))).OrderBy(file => file.Path, StringComparer.Ordinal).ToArray());
        }
        finally
        {
            TestLinks.RemoveDirectoryLink(link);
        }
    }

    /// <summary>The real file system, except that what is at <paramref name="path"/> cannot be looked at: <paramref name="failure"/> is thrown.</summary>
    private sealed class KindFailsAt(DssHarness.Core.FileSystem.IFileSystem inner, string path, Exception failure) : PassThroughFileSystem(inner)
    {
        public override DssHarness.Core.FileSystem.PathKind KindOf(string asked)
            => string.Equals(Path.GetFullPath(asked), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase) ? throw failure : base.KindOf(asked);
    }

    /// <summary>A front end's sink of events, keeping each as it is given.</summary>
    private sealed class RecordingSink : IRunEvents
    {
        public List<RunEvent> Seen { get; } = [];

        public void Emit(RunEvent @event) => Seen.Add(@event);
    }
}

/// <summary>
/// The store's sections, the machine's, but that the section of <see cref="Held"/>, once a test names it, is another
/// process's: a wait to enter it given a stop that has come ends by that stop, nothing entered, as the real wait does once
/// tried; one given a stop that has not come, or none, is let in, as a wait no stop ends is once the holder lets go. An
/// entry this thread asks from inside the section it holds already is let in at once, whatever stop it was given, as the
/// machine's section lets its own holder in again.
/// </summary>
/// <param name="output">Told where a wait for another process's section stands.</param>
internal sealed class HeldTillItsStop(IHarnessOutput output) : IRecordSections
{
    /// <summary>The sections this thread is inside, through this double, each as many times as it entered it.</summary>
    [ThreadStatic]
    private static Dictionary<string, int>? _inside;

    private readonly MachineWideSections _sections = new(TestFiles.Here, output);

    /// <summary>The file whose section another process holds; none until a test names one.</summary>
    public string? Held { get; set; }

    /// <summary>The stop each wait to enter the held section was given, in the order they were asked.</summary>
    public List<CancellationToken> Given { get; } = [];

    public T Within<T>(string file, Func<T> work, CancellationToken cancellationToken)
    {
        var inside = _inside ??= new(StringComparer.Ordinal);

        if (string.Equals(file, Held, StringComparison.Ordinal) && !inside.ContainsKey(file))
        {
            Given.Add(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
        }

        inside[file] = inside.GetValueOrDefault(file) + 1;

        try
        {
            return _sections.Within(file, work, cancellationToken);
        }
        finally
        {
            if (--inside[file] == 0)
            {
                _ = inside.Remove(file);
            }
        }
    }
}

/// <summary>
/// The store's sections, the machine's, but that <see cref="Before"/> runs once, as the next entry of the section of
/// <see cref="Of"/> is asked and before it is entered - as another process acting just before a command's door - and that
/// each entry of that section is counted (<see cref="Entered"/>).
/// </summary>
/// <param name="output">Told where a wait for another process's section stands.</param>
internal sealed class BeforeTheSection(IHarnessOutput output) : IRecordSections
{
    private readonly MachineWideSections _sections = new(TestFiles.Here, output);
    private int _entered;

    /// <summary>The file whose section's entries are counted, and whose next entry runs <see cref="Before"/>; none until a test names one.</summary>
    public string? Of { get; set; }

    /// <summary>What runs once before the next entry of that section; null once it has run.</summary>
    public Action? Before { get; set; }

    /// <summary>How many times the section of <see cref="Of"/> was asked to be entered since a test named it.</summary>
    public int Entered => Volatile.Read(ref _entered);

    public T Within<T>(string file, Func<T> work, CancellationToken cancellationToken)
    {
        if (string.Equals(file, Of, StringComparison.Ordinal))
        {
            _ = Interlocked.Increment(ref _entered);

            if (Before is { } before)
            {
                Before = null;
                before();
            }
        }

        return _sections.Within(file, work, cancellationToken);
    }
}
