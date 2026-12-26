using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// The progress of a tool call while it runs (<see cref="CallProgress"/>): the newest state to whoever shows it, however slow,
/// the work never held, and nothing once the call has ended.
/// </summary>
public sealed class CallProgressTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A reader that holds one state is given the newest as it comes back, never those between, and the work tells on
    /// meanwhile without waiting; each state says how many changes were told by then, so it grows. Red where states queue, or
    /// a tell waits for the reader.
    /// </summary>
    [Fact]
    public async Task ASlowReader_IsGivenTheNewestState_AndNeverHoldsTheWork()
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var shown = new Shown { Hold = held.Task };
        var progress = shown.Of();

        var part = progress.Begin(new WorkUnderWay("test", "win-x64", "test", 0, 4));
        await shown.SeenAsync("win-x64 test: 0 of 4 tests");

        for (var done = 1; done <= 4; done++)
        {
            part.One();
        }

        held.SetResult();
        await shown.SeenAsync("win-x64 test: 4 of 4 tests");
        await progress.EndAsync();

        Assert.Equal(["win-x64 test: 0 of 4 tests", "win-x64 test: 4 of 4 tests"], shown.Said);
        Assert.Equal([1L, 5L], shown.States.Select(state => state.Seq));
        Assert.All(shown.States, state => Assert.Equal(("c1", "measure"), (state.Id, state.Tool)));
    }

    /// <summary>
    /// Nothing is given once the call's end returned, a state being given awaited first; and nothing told after it is. Red
    /// where the end does not wait for the state on its way, so a notification could follow the call's answer.
    /// </summary>
    [Fact]
    public async Task TheEnd_WaitsForTheStateOnItsWay_AndNothingFollowsIt()
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var shown = new Shown { Hold = held.Task };
        var progress = shown.Of();
        var part = progress.Begin(new WorkUnderWay("searching", Unit: "file", Done: 0));
        await shown.SeenAsync("searching: 0 files");
        part.One();

        var ending = progress.EndAsync();
        Assert.False(ending.IsCompleted);
        held.SetResult();
        await ending;

        part.One();
        progress.Begin(new WorkUnderWay("late")).Dispose();
        await progress.EndAsync();

        Assert.Equal(["searching: 0 files"], shown.Said);
    }

    /// <summary>
    /// Work that has ended is told no more while its call goes on: the state that follows holds none, said as the call going on, and
    /// its file reads as no progress. Red where the last state of what ended stays.
    /// </summary>
    [Fact]
    public async Task WorkThatEnded_IsToldNoMore_WhileItsCallGoesOn()
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var shown = new Shown();
        var progress = shown.Of();

        var part = progress.Begin(new WorkUnderWay("reading the codebase", Unit: "file", Done: 2, Total: 2));
        await shown.SeenAsync("reading the codebase: 2 of 2 files");
        CallProgressFile.Write(files, temp.Path, shown.States[^1], Token);
        Assert.Equal("reading the codebase: 2 of 2 files", CallProgressFile.Read(files, temp.Path, "c1")?.Said());

        part.Dispose();
        await shown.SeenAsync("goes on");
        CallProgressFile.Write(files, temp.Path, shown.States[^1], Token);
        Assert.Null(CallProgressFile.Read(files, temp.Path, "c1"));

        await progress.EndAsync();
        Assert.Equal([1L, 2L], shown.States.Select(state => state.Seq));
    }

    /// <summary>A state whose place another program holds waits for it alone: the work tells on, and the call's end lets the wait go.</summary>
    [Fact]
    public async Task AStateWaitingForItsPlace_EndsWithTheCall()
    {
        var waits = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var given = 0;
        var progress = new CallProgress("c1", "measure", mask: null, new ManualClock(), async (_, ending) =>
        {
            given++;
            waits.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ending);
        });

        using var part = progress.Begin(new WorkUnderWay("begins"));
        await waits.Task.WaitAsync(Token);
        part.Now("works");
        await progress.EndAsync().WaitAsync(Token);

        Assert.Equal(1, given);
    }

    /// <summary>A progress file that is not there, holds no event, or cannot be read for another program's hold is passed over; let go, it is read.</summary>
    [Fact]
    public void AProgressFileThatDoesNotRead_IsPassedOver()
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var told = new ToolCallProgressed("c1", "measure", [new WorkUnderWay("test", "one", "test", 1, 2)]) { Seq = 3 };

        Assert.Null(CallProgressFile.Read(files, temp.Path, "c1"));
        CallProgressFile.Write(files, temp.Path, told, Token);
        Assert.Null(CallProgressFile.Read(new Held(files), temp.Path, "c1"));
        Assert.Equal("one test: 1 of 2 tests", CallProgressFile.Read(files, temp.Path, "c1")?.Said());
        File.WriteAllText(CallProgressFile.Of(temp.Path, "c1"), "no event");
        Assert.Null(CallProgressFile.Read(files, temp.Path, "c1"));
    }

    /// <summary>A file system none of whose files reads: another program holds each.</summary>
    private sealed class Held(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path) => throw new IOException("The process cannot access the file because it is being used by another process.");
    }

    /// <summary>What the giving raises that is no file's or pipe's failure is no reader gone: it is raised as it came once the call ends.</summary>
    [Fact]
    public async Task WhatNoReaderGoneExplains_IsRaisedAsTheCallEnds()
    {
        var raised = new InvalidOperationException("a mistake of the tool's own");
        var given = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var progress = new CallProgress("c1", "measure", mask: null, new ManualClock(), (_, _) =>
        {
            given.TrySetResult();
            throw raised;
        });

        progress.Begin(new WorkUnderWay("begins")).Now("works");
        await given.Task.WaitAsync(Token);

        Assert.Same(raised, await Assert.ThrowsAsync<InvalidOperationException>(progress.EndAsync));
    }

    /// <summary>A reader that fails is given no more, and neither the work nor the call's end hears of it.</summary>
    [Fact]
    public async Task AReaderThatFails_IsGivenNoMore_AndTheWorkGoesOn()
    {
        var given = 0;
        var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var progress = new CallProgress("c1", "measure", mask: null, new ManualClock(), (_, _) =>
        {
            given++;
            failed.TrySetResult();
            throw new IOException("the pipe is closed");
        });

        using var part = progress.Begin(new WorkUnderWay("begins"));
        await failed.Task.WaitAsync(Token);
        part.Now("works");
        await progress.EndAsync();

        Assert.Equal(1, given);
    }

    /// <summary>
    /// A count is told each time it moved by a hundredth of its total - of itself where no total is known - and as it ends, so
    /// a thousand files are a hundred changes and no more; the state given holds the exact count. Red where every one is a change.
    /// </summary>
    [Theory]
    [InlineData(1000L, 1000, 101L, "searching: 1000 of 1000 files")]
    [InlineData(3L, 3, 4L, "searching: 3 of 3 files")]
    [InlineData(null, 199, 200L, "searching: 199 files")]
    [InlineData(null, 300, 250L, "searching: 300 files")]
    [InlineData(1L, 1, 2L, "searching: 1 of 1 file")]
    public async Task ACount_IsToldByTheHundredth(long? total, int done, long changes, string said)
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var shown = new Shown { Hold = held.Task };
        var progress = shown.Of();
        var part = progress.Begin(new WorkUnderWay("searching", Unit: "file", Done: 0, Total: total));
        await shown.SeenAsync(new WorkUnderWay("searching", Unit: "file", Done: 0, Total: total).Said());

        for (var one = 0; one < done; one++)
        {
            part.One();
        }

        held.SetResult();
        await shown.SeenAsync(said);
        await progress.EndAsync();

        Assert.Equal(changes, shown.States[^1].Seq);
    }

    /// <summary>The words are masked before anyone is given them, and a call nobody watches counts nothing.</summary>
    [Fact]
    public async Task TheWordsAreMasked_AndACallNobodyWatchesHasNoProgress()
    {
        Assert.Null(CallProgress.Current);
        Assert.Null(LegsProgress.OfCall());
        Assert.Null(PhaseProgress.Of(Phase("build")));

        var shown = new Shown();
        var progress = shown.Of(new Masking("s3cret"));

        using (progress.Enter())
        {
            Assert.Same(progress, CallProgress.Current);
            using var part = CallProgress.Current!.Begin(new WorkUnderWay("build s3cret", "leg-s3cret"));
            await shown.SeenAsync("leg-*** build ***");
        }

        Assert.Null(CallProgress.Current);
        await progress.EndAsync();
    }

    /// <summary>
    /// The legs of a call say how many ended of those placed, and where each stands: its copy, what it waits for, its host -
    /// and, while a phase of it runs, that phase alone. A leg turned away before any was placed is not counted.
    /// </summary>
    [Fact]
    public async Task TheLegsOfACall_SayHowManyEnded_AndWhereEachStands()
    {
        var shown = new Shown();
        var progress = shown.Of();
        using var entered = progress.Enter();
        var legs = LegsProgress.OfCall()!;

        legs.Ended(new LegEntry { Leg = "off", Verdict = LegVerdict.SkippedUnavailable });
        legs.Placed([new LegPlace("one", InACopy: true), new LegPlace("two", InACopy: false)]);
        await shown.SeenAsync("ended: 0 of 2 legs; one waits for its copy of the tree; two begins");
        legs.CopyMade("one");
        await shown.SeenAsync("ended: 0 of 2 legs; one begins, its copy of the tree made; two begins");
        legs.Admitting("one", "one", new AdmissionTold(AdmissionStage.Memory));
        await shown.SeenAsync("ended: 0 of 2 legs; one waits for its machine's memory; two begins");
        legs.HostRunNamed("two", HostId.Ssh("box"), RunId.New(), "/tree");
        await shown.SeenAsync("ended: 0 of 2 legs; one waits for its machine's memory; two runs on its host");
        legs.Admitting("one", "one", new AdmissionTold(AdmissionStage.Taken));
        await shown.SeenAsync("ended: 0 of 2 legs; one works; two runs on its host");

        using (PhaseProgress.Of(Phase("build")))
        {
            await shown.SeenAsync("ended: 0 of 2 legs; two runs on its host; one build");
        }

        await shown.SeenAsync("ended: 0 of 2 legs; one works; two runs on its host");
        legs.Ended(new LegEntry { Leg = "two", Verdict = LegVerdict.Passed });
        await shown.SeenAsync("ended: 1 of 2 legs; one works");
        legs.Ended(new LegEntry { Leg = "one", Verdict = LegVerdict.Passed });
        await shown.SeenAsync("ended: 2 of 2 legs");
        await progress.EndAsync();
    }

    /// <summary>
    /// A phase run for a call is told from the lines its program prints: the build tool's own count of its steps, and the
    /// tests its runner printed, of how many it announced - each as its line is kept. Red where the phase runner hands the
    /// lines on to nobody, or a line that only looks like a count is taken for one.
    /// </summary>
    [Fact]
    public async Task APhase_SaysItsBuildToolsSteps_AndItsTestsDone()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var shown = new Shown();
        var progress = shown.Of();

        async Task RunAsync(PhaseRequest request, params (string Line, string Said)[] lines)
            => _ = await new PhaseRunner(new Watched(shown, lines), factory.FileSystem, factory.Output).RunAsync(request with { LogFile = temp.Combine($"{request.Phase}.log") }, Token);

        using (progress.Enter())
        {
            await RunAsync(
                Phase("build"),
                ("-- Configuring done", "one build"),
                ("[3/7 no count", "one build"),
                ("[12/400] Building CXX object a.o", "one build: 12 of 400 steps"),
                ("[401/400] no count of Ninja's", "one build: 12 of 400 steps"),
                ("[400/400] Linking CXX executable a", "one build: 400 of 400 steps"));
            await RunAsync(
                Phase("test") with { Tests = new PhaseTests(LegTestsRun.Whole, () => []), Reads = PhaseParsers.ForTests(new DssHarness.Core.Configuration.HarnessConfig(), "store_tests", null) },
                ("[==========] Running 2 tests from 1 test suite.", "one test"),
                ("[ RUN      ] Store.Opens", "one test"),
                ("[       OK ] Store.Opens (0 ms)", "one test: 1 of 2 tests"),
                ("[ RUN      ] Store.Shuts", "one test: 1 of 2 tests"),
                ("[  FAILED  ] Store.Shuts (0 ms)", "one test: 2 of 2 tests"));
        }

        await progress.EndAsync();
    }

    private static PhaseRequest Phase(string phase) => new() { Leg = "one", Phase = phase, FileName = "program", LogFile = "phase.log" };

    /// <summary>Whoever is shown a call's progress: each state it was given, each held until <see cref="Hold"/> ends.</summary>
    private sealed class Shown
    {
        private readonly Lock _gate = new();
        private readonly List<ToolCallProgressed> _states = [];
        private TaskCompletionSource _next = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Hold { get; init; } = Task.CompletedTask;

        public IReadOnlyList<ToolCallProgressed> States
        {
            get
            {
                lock (_gate)
                {
                    return [.. _states];
                }
            }
        }

        public IReadOnlyList<string> Said => [.. States.Select(state => state.Said())];

        public CallProgress Of(ILineMask? mask = null)
            => new("c1", "measure", mask, new ManualClock(), async (state, _) =>
            {
                lock (_gate)
                {
                    _states.Add(state);
                    _next.TrySetResult();
                    _next = new(TaskCreationOptions.RunContinuationsAsynchronously);
                }

                await Hold;
            });

        /// <summary>Waits until the newest state given says <paramref name="said"/>.</summary>
        public async Task SeenAsync(string said)
        {
            while (true)
            {
                Task next;

                lock (_gate)
                {
                    if (_states.Count > 0 && _states[^1].Said() == said)
                    {
                        return;
                    }

                    next = _next.Task;
                }

                await next.WaitAsync(Token);
            }
        }
    }

    /// <summary>A program that prints each line once what the one before it is shown as was seen.</summary>
    private sealed class Watched(Shown shown, (string Line, string Said)[] lines) : IProcessRunner
    {
        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            foreach (var (line, said) in lines)
            {
                request.OnOutputLine!(line);
                await shown.SeenAsync(said);
            }

            return new ProcessResult(0, string.Empty, string.Empty, TimeSpan.FromMilliseconds(5), TimedOut: false);
        }

        public ProgramLocation Locate(string command) => new(command, ProgramFound.OnPath, command);

        public ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }
}
