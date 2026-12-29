using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using DssHarness.Core.Execution;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Tests;

/// <summary>
/// The process runner is exercised against this test assembly started as a child, whose
/// output, timing and descendants each test controls exactly. No shell or other tool is
/// involved, so every test means the same thing on every platform.
/// </summary>
public sealed class ProcessRunnerTests
{
    private static ProcessRunner CreateRunner() => new(new HostPlatform(), FilePermissionsFactory.Create());

    /// <summary>
    /// The channel a start is said on is opened in the first temporary directory whose file system takes a socket: one that
    /// takes none - a Windows drive under WSL - or whose path no socket's address holds is passed over for the system's own.
    /// Where none takes it the run is refused (13), each directory named with why and the variable that says the first. Red
    /// where the first refusal ended the start as a defect of this tool's.
    /// </summary>
    [Fact]
    public void AStartsChannel_IsOpenedInTheFirstDirectoryThatTakesASocket_AndRefusedNamingEachWhereNoneDoes()
    {
        static string Named(string place) => place + "/s";

        static string Opened(string name) => name switch
        {
            "/drive/s" => throw new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.OperationNotSupported),
            "/deep/s" => throw new ArgumentOutOfRangeException("path", "The path is too long."),
            "/denied/s" => throw new UnauthorizedAccessException("Access is denied."),
            _ => "open",
        };

        Assert.Equal(("/tmp/s", "open"), ProcessRunner.InTheFirstThatTakesIt(["/drive", "/deep", "/denied", "/tmp"], Named, Opened, "/usr/bin/cc"));
        Assert.Equal(("/tmp/s", "open"), ProcessRunner.InTheFirstThatTakesIt(["/tmp", "/drive"], Named, Opened, "/usr/bin/cc"));

        var refused = Assert.Throws<HarnessException>(() => ProcessRunner.InTheFirstThatTakesIt(["/drive", "/denied"], Named, Opened, "/usr/bin/cc"));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith("'/usr/bin/cc' could not be started: the socket its start is said on can be made in no temporary directory: '/drive' (", refused.Message, StringComparison.Ordinal);
        Assert.EndsWith(", '/denied' (Access is denied). Set TMPDIR to a directory on a disk of this system's own, with a short path.", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// On Linux and macOS a directory whose path no socket's address holds is passed over for one that takes it, by the
    /// system's own answer: what the runtime raises for such a path is one of those the choice reads.
    /// </summary>
    [Fact]
    public void ADirectoryTooDeepForASocket_IsPassedOver_BySystemsOwnAnswer()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A pipe is in no directory on Windows.");

        using var temp = new TempDirectory();
        var deep = Directory.CreateDirectory(temp.Combine(new string('d', 120))).FullName;
        var (name, status) = ProcessRunner.InTheFirstThatTakesIt(
            [deep, "/tmp"],
            place => Path.Combine(place, $"dh-{Guid.NewGuid():N}"[..12]),
            name => new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly),
            "/usr/bin/cc");

        using (status)
        {
            Assert.StartsWith("/tmp/", name, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The wait for a child's output held open once it has ended is told every five minutes naming what holds it: what the
    /// child left running, or - where its end could not reach or end a process it was to - such a process or one the child
    /// left running, never the child's leftover alone.
    /// </summary>
    [Theory]
    [InlineData(false, "has waited 5m00s for the output of 'tool' to end, held open by what it left running")]
    [InlineData(true, "has waited 5m00s for the output of 'tool' to end, held open by a process its end could not reach or end, or one it left running")]
    public async Task TheWaitForAnOutputHeldOpen_IsToldNamingWhatHoldsIt(bool unreached, string told)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new TimerClock();
        var runner = new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create()) { Clock = clock };
        var gate = new Lock();
        using var held = new UnendedRead();
        var output = new ProcessRunner.StreamCapture(held, pipe: null, ProcessRunner.AsDotNetReadsIt, gate, onLine: null, StreamKept.Whole, cut: null, pieced: null, log: null);
        var error = new ProcessRunner.StreamCapture(new MemoryStream(), pipe: null, ProcessRunner.AsDotNetReadsIt, gate, onLine: null, StreamKept.Whole, cut: null, pieced: null, log: null);
        var lines = new System.Collections.Concurrent.ConcurrentQueue<string>();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task<string?> drained;

        using (DssHarness.Core.Waiting.Waits.TellingTo(wait => lines.Enqueue(wait.Line())))
        {
            drained = runner.DrainedAsync("tool", output, error, unreached, stop.Token);
        }

        try
        {
            await clock.WaitingAsync().WaitAsync(ClockDrive.Within, cancellationToken);
            clock.Advance(DssHarness.Core.Waiting.Waits.SaidEvery);

            await TestWaits.UntilAsync(() => !lines.IsEmpty, cancellationToken, seen: () => "the wait for the output held open was never told");

            Assert.Equal([told], lines);
        }
        finally
        {
            await stop.CancelAsync();
            held.End();
        }

        Assert.Null(await drained.WaitAsync(TestBound.Hang, cancellationToken));
    }

    /// <summary>
    /// A stream read for a request that drops a last line with no line feed after it - a held run's, whose connection may
    /// be lost part way through a line - hands on its whole lines alone, so the piece is never counted, and the next
    /// connection relays it whole; what was read is kept as it came. A stream read for any other request hands it on as
    /// the line it is.
    /// </summary>
    [Theory]
    [InlineData(false, new[] { "a whole line", "a line cut sh" })]
    [InlineData(true, new[] { "a whole line" })]
    public async Task ALastLineWithNoLineFeed_IsDroppedOnlyWhereTheRequestSaysSo(bool drops, string[] handed)
    {
        var lines = new List<string>();
        var capture = new ProcessRunner.StreamCapture(
            new MemoryStream("a whole line\na line cut sh"u8.ToArray()),
            pipe: null,
            ProcessRunner.AsDotNetReadsIt,
            new Lock(),
            onLine: lines.Add,
            StreamKept.Whole,
            cut: null,
            pieced: null,
            log: null,
            dropsUnended: drops);

        await capture.Reading;

        Assert.Equal(handed, lines);
        Assert.Equal("a whole line\na line cut sh", capture.Taken().Text);
    }

    [Fact]
    public async Task RunAsync_PassesEveryArgumentThroughUnchanged()
    {
        // Each of these is mangled by at least one way of building a command line by hand.
        string[] arguments = ["plain", "with space", "", "quote\"inside", "trailing\\", "tab\there", "a'b"];

        var result = await CreateRunner().RunAsync(
            TestHost.ChildRequest("echo-args", arguments),
            TestContext.Current.CancellationToken);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(arguments.Select(argument => "[" + argument + "]"), Lines(result.StandardOutput));
    }

    [Fact]
    public async Task RunAsync_DecodesOutputAsUtf8_OnEveryPlatform()
    {
        // git writes paths as UTF-8. Decoded with the Windows console code page instead, a
        // repository under C:\Users\João would be reported at a path that does not exist.
        string[] arguments = ["João", "ação", "日本語"];

        var result = await CreateRunner().RunAsync(
            TestHost.ChildRequest("echo-args", arguments),
            TestContext.Current.CancellationToken);

        Assert.Equal(arguments.Select(argument => "[" + argument + "]"), Lines(result.StandardOutput));
    }

    /// <summary>
    /// A request whose caller has already given up starts nothing: started only to be stopped, a short program can finish
    /// first - a set-up's down script did, on Linux - and be reported as having run after its time had passed.
    /// </summary>
    [Fact]
    public async Task RunAsync_StartsNothing_ForACallerThatHasAlreadyGivenUp()
    {
        using var temp = new TempDirectory();
        var written = temp.Combine("written");
        var started = false;
        using var given = new CancellationTokenSource();
        await given.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CreateRunner().RunAsync(
            TestHost.ChildRequest("write-file", written, "ran") with { OnStarted = () => started = true },
            given.Token));

        Assert.False(started);
        Assert.False(File.Exists(written));
    }

    [Fact]
    public async Task RunAsync_ReportsAFailingExitCode_WithoutThrowing()
    {
        var result = await CreateRunner().RunAsync(
            TestHost.ChildRequest("exit", "3"),
            TestContext.Current.CancellationToken);

        Assert.Equal(3, result.ExitCode);
        Assert.False(result.Succeeded);
        Assert.False(result.TimedOut);
    }

    [Fact]
    public async Task RunAsync_DeliversEachLineWhileTheProcessIsStillRunning()
    {
        using var temp = new TempDirectory();
        var signal = temp.Combine("signal");
        var errorLines = new List<string>();

        var request = TestHost.ChildRequest("stream", signal) with
        {
            // The child finishes only after this file appears, so it can succeed only if
            // "first" reached this callback while the child was still running.
            OnOutputLine = line =>
            {
                if (line == "first")
                {
                    File.WriteAllText(signal, "received");
                }
            },
            OnErrorLine = line =>
            {
                lock (errorLines)
                {
                    errorLines.Add(line);
                }
            },
        };

        var result = await CreateRunner().RunAsync(request, TestContext.Current.CancellationToken);

        Assert.True(result.ExitCode == 0, "Output arrived only after the child exited (exit code 3 means it gave up waiting).");
        Assert.Equal(["first", "second"], Lines(result.StandardOutput));
        Assert.Equal(["problem"], Lines(result.StandardError));
        Assert.Equal(["problem"], errorLines);
    }

    /// <summary>
    /// The lines one read of a stream returned - what the child wrote to it at once - are handed on together, never parted
    /// by a line of its other stream: a .NET program's error heading and the frame it wrote with it, parted by an empty
    /// line of its error stream, are read as no error at all, and a red step's digest would hold nothing of the error it
    /// died of. The error stream's line is written while the output's first line is being handed on, and waits for the
    /// rest of the output's read.
    /// </summary>
    [Fact]
    public async Task TheLinesOfOneRead_AreHandedOnTogether_NeverPartedByALineOfTheOtherStream()
    {
        using var temp = new TempDirectory();
        var written = temp.Combine("written");
        var handed = new List<string>();
        using var errorHanded = new ManualResetEventSlim(false);
        var heldOff = false;

        var request = TestHost.ChildRequest("say-wait-say", "first\nsecond", written, "between") with
        {
            OnOutputLine = line =>
            {
                lock (handed)
                {
                    handed.Add(line);
                }

                if (line == "first")
                {
                    // The child writes its error stream's line now, while this read is still being handed on, and it is
                    // held off for as long as this read is.
                    File.WriteAllText(written, string.Empty);
                    heldOff = !errorHanded.Wait(TimeSpan.FromMilliseconds(500));
                }
            },
            OnErrorLine = line =>
            {
                lock (handed)
                {
                    handed.Add(line);
                }

                errorHanded.Set();
            },
        };

        var result = await CreateRunner().RunAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(0, result.ExitCode);
        Assert.True(heldOff, "the error stream's line was handed on while the output's read still was");
        Assert.Equal(["first", "second", "between"], handed);
    }

    /// <summary>
    /// A stream kept as a tail is kept as its last characters and no more, however much the child prints, while every line
    /// of it still reaches the caller as it comes; one kept whole - what git's answers and a probe's need - is kept whole.
    /// Each stream is kept as asked for it: standard error a tail beside standard output whole, as a relay of a host's
    /// command keeps them.
    /// </summary>
    [Fact]
    public async Task RunAsync_KeepsOnlyTheEndOfAStreamKeptAsATail_WhileEveryLineArrives()
    {
        const int Count = 1000;
        const int Length = 200;

        var printed = string.Concat(Enumerable.Range(0, Count).Select(index => TestChild.FloodLine(index, Length) + "\n"));
        var arrived = new List<string>();

        var tail = await CreateRunner().RunAsync(
            TestHost.ChildRequest("flood", $"{Count}", $"{Length}") with
            {
                OnOutputLine = arrived.Add,
                OutputKept = StreamKept.Tail,
            },
            TestContext.Current.CancellationToken);

        Assert.True(printed.Length > ProcessRunner.TailLength, "the child printed no more than the end that is kept");
        Assert.Equal(printed[^ProcessRunner.TailLength..], tail.StandardOutput);
        Assert.Equal(Enumerable.Range(0, Count).Select(index => TestChild.FloodLine(index, Length)), arrived);

        var whole = await CreateRunner().RunAsync(
            TestHost.ChildRequest("flood", $"{Count}", $"{Length}") with { OnOutputLine = _ => { } },
            TestContext.Current.CancellationToken);

        Assert.Equal(printed, whole.StandardOutput);

        var errorArrived = new List<string>();

        var errorTail = await CreateRunner().RunAsync(
            TestHost.ChildRequest("flood-error", $"{Count}", $"{Length}") with
            {
                OnErrorLine = errorArrived.Add,
                ErrorKept = StreamKept.Tail,
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(printed[^ProcessRunner.TailLength..], errorTail.StandardError);
        Assert.Equal(Enumerable.Range(0, Count).Select(index => TestChild.FloodLine(index, Length)), errorArrived);
    }

    /// <summary>
    /// A stream kept as a tail whose request names its log is written there whole, every character as the child wrote
    /// it, and the result names the log beside the tail it quotes: the tail is quoted by reference to the whole, never
    /// all there is of a stream two megabytes long.
    /// </summary>
    [Fact]
    public async Task AStreamsWholeOutput_IsQuotedByReference()
    {
        const int Count = 20_000;
        const int Length = 100;
        using var temp = new TempDirectory();
        var log = temp.Combine("output.log");
        var printed = string.Concat(Enumerable.Range(0, Count).Select(index => TestChild.FloodLine(index, Length) + "\n"));

        var result = await CreateRunner().RunAsync(
            TestHost.ChildRequest("flood", $"{Count}", $"{Length}") with
            {
                OnOutputLine = _ => { },
                OutputKept = StreamKept.Tail,
                OutputLog = log,
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(log, result.OutputLog);
        Assert.Equal(printed, await File.ReadAllTextAsync(log, TestContext.Current.CancellationToken));
        Assert.Equal(printed[^ProcessRunner.TailLength..], result.StandardOutput);
    }

    /// <summary>
    /// A line thirty megabytes long - a test printing a whole JSON document on one line - is handed on whole, as one line,
    /// on a stream kept as a tail, and the request is told of no line in pieces: lines are cut only past the longest string
    /// .NET makes, never at 32K characters of the code's own, as once.
    /// </summary>
    [Fact]
    public async Task AThirtyMegabyteLine_IsKeptWholeAndMatched()
    {
        const int Giant = 30_000_000;
        var lines = new List<string>();
        var pieced = 0;

        await CreateRunner().RunAsync(
            TestHost.ChildRequest("flood", "0", "200", $"{Giant}") with
            {
                OnOutputLine = lines.Add,
                OutputKept = StreamKept.Tail,
                OnLineInPieces = () => Interlocked.Increment(ref pieced),
            },
            TestContext.Current.CancellationToken);

        var line = Assert.Single(lines);

        Assert.Equal(Giant, line.Length);
        Assert.Matches("^g+$", line);
        Assert.Equal(0, pieced);
    }

    /// <summary>
    /// A line handler that fails - of the output or of the error output - is handed no more lines, and its stream is still
    /// read to the end: a child writing more than a pipe holds would otherwise block on a pipe nobody reads, and one whose
    /// input is held open, as a host's agent's is, would never end. What the handler raised is raised once the child has
    /// gone, and a handler of the other stream is handed every line of it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RunAsync_ALineHandlerThatFails_IsRaisedOnceTheChildHasGone_NeverLeavingItBlockedOnItsPipe(bool ofErrors)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        stop.CancelAfter(TestBound.Hang.Span);
        var handed = 0;
        var other = 0;

        void Failing(string line)
        {
            handed++;
            throw new InvalidOperationException("a line this caller cannot read");
        }

        void Counting(string line) => Interlocked.Increment(ref other);

        var raised = await Assert.ThrowsAsync<InvalidOperationException>(() => CreateRunner().RunAsync(
            TestHost.ChildRequest("flood-both", "20000", "200") with
            {
                StandardInput = string.Empty,
                HoldStandardInputOpen = true,
                OnOutputLine = ofErrors ? Counting : Failing,
                OnErrorLine = ofErrors ? Failing : Counting,
            },
            stop.Token));

        Assert.False(stop.IsCancellationRequested, "the child blocked on a pipe nobody read, until the run was stopped");
        Assert.Equal("a line this caller cannot read", raised.Message);
        Assert.Equal(1, handed);
        Assert.Equal(20000, other);
    }

    /// <summary>
    /// Handlers of both streams that fail are both raised: together where they failed differently - saying another thing,
    /// or the same thing as another kind of failure; one said and the other lost would send whoever read it after half
    /// the trouble - and once where they raised the same, one reason met on each.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task RunAsync_HandlersOfBothStreamsThatFail_AreBothRaised(bool sayingAnotherThing, bool ofAnotherKind)
    {
        const string Output = "an output line this caller cannot read";
        const string Error = "an error line this caller cannot read";
        var differently = sayingAnotherThing || ofAnotherKind;
        var said = sayingAnotherThing ? Error : Output;

        Exception Failure() => ofAnotherKind ? new FormatException(said) : new InvalidOperationException(said);

        var raised = await Assert.ThrowsAnyAsync<Exception>(() => CreateRunner().RunAsync(
            TestHost.ChildRequest("flood-both", "100", "20") with
            {
                OnOutputLine = _ => throw new InvalidOperationException(Output),
                OnErrorLine = _ => throw Failure(),
            },
            TestContext.Current.CancellationToken));

        Assert.Equal(differently, raised is AggregateException);
        Assert.Equal(
            differently ? [Output, said] : [Output],
            raised is AggregateException both ? both.InnerExceptions.Select(inner => inner.Message) : [raised.Message]);
    }

    /// <summary>
    /// Handlers of both streams that each fail on a file - the disk full under the output's, the pipe closed under the
    /// error's - end in a file failure's code, both said, the output's first: raised together by the one maker of several
    /// raised together, read as every end met beside another is, never a bare pair read as a defect of this tool. Red where
    /// the two are raised as a bare AggregateException.
    /// </summary>
    [Fact]
    public async Task RunAsync_HandlersOfBothStreamsThatFailOnAFile_EndAsAFileFailure_BothSaid()
    {
        const string Full = "There is not enough space on the disk.";
        const string Closed = "The pipe has been ended.";

        var raised = await Assert.ThrowsAnyAsync<Exception>(() => CreateRunner().RunAsync(
            TestHost.ChildRequest("flood-both", "100", "20") with
            {
                OnOutputLine = _ => throw new IOException(Full),
                OnErrorLine = _ => throw new IOException(Closed),
            },
            TestContext.Current.CancellationToken));

        var meaning = KnownCauses.Meaning(raised);

        Assert.Equal((HarnessExit.FileFailed, false), (meaning.ExitCode, meaning.Defect));
        Assert.True(meaning.Message.IndexOf(Full, StringComparison.Ordinal) is >= 0 and var full && meaning.Message.IndexOf(Closed, StringComparison.Ordinal) > full, meaning.Message);
        Assert.Equal([Full, Closed], KnownCauses.EachKept(raised).Select(part => Assert.IsType<IOException>(part).Message));
    }

    /// <summary>
    /// A run its caller stopped is the stop first, whatever a line handler met: it ends as a stop does, 130, what the
    /// handler raised - a full disk under the output - said after it, raised together with it, the stop read back as the end
    /// it began as, never the handler's failure in its place. Red where the handlers' failures are raised before the stop is
    /// asked about.
    /// </summary>
    [Fact]
    public async Task RunAsync_ACallerStoppedRunWhoseHandlerFailed_EndsAsTheStop_TheFailureSaidAfter()
    {
        const string Full = "There is not enough space on the disk.";

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var raised = await Assert.ThrowsAnyAsync<Exception>(() => CreateRunner().RunAsync(
            TestHost.ChildRequest("say-pid-and-sleep", "20000") with
            {
                OnOutputLine = _ =>
                {
                    stop.Cancel();
                    throw new IOException(Full);
                },
            },
            stop.Token));

        var meaning = KnownCauses.MeaningAmong(raised);

        Assert.IsType<ProcessStoppedException>(KnownCauses.FirstEnd(raised));
        Assert.Equal((HarnessExit.Cancelled, false), (meaning.ExitCode, meaning.Defect));
        Assert.True(meaning.Message.IndexOf(Full, StringComparison.Ordinal) > 0, meaning.Message);
        Assert.Equal(Full, Assert.IsType<IOException>(KnownCauses.EachKept(raised).Last()).Message);
    }

    /// <summary>
    /// A line that never ends, on a stream kept as a tail, arrives in pieces of at most the longest line handed on - cut
    /// where the caller says, where it says - each as soon as it is complete; on a stream kept whole it arrives whole, as
    /// an answer written on one line has to.
    /// </summary>
    [Fact]
    public async Task RunAsync_HandsOnALineThatNeverEnds_InPieces_OnAStreamKeptAsATail()
    {
        const int Giant = 100_000;
        const int Piece = 32 * 1024;
        using var cut = ProcessRunner.LinesHandedOnIn(Piece);
        var pieces = new List<string>();
        var pieced = 0;

        var result = await CreateRunner().RunAsync(
            TestHost.ChildRequest("flood", "0", "200", $"{Giant}") with
            {
                OnOutputLine = pieces.Add,
                OutputKept = StreamKept.Tail,
                OnLineInPieces = () => Interlocked.Increment(ref pieced),
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(1, pieced);

        Assert.Equal(
            [Piece, Piece, Piece, Giant - (3 * Piece)],
            pieces.Select(piece => piece.Length));
        Assert.Equal(TestChild.GiantLine(Giant), string.Concat(pieces));
        Assert.Equal(TestChild.GiantLine(ProcessRunner.TailLength), result.StandardOutput);

        var cutShort = new List<string>();

        await CreateRunner().RunAsync(
            TestHost.ChildRequest("flood", "0", "200", $"{Giant}") with
            {
                OnOutputLine = cutShort.Add,
                OutputKept = StreamKept.Tail,
                CutLine = full => full.Length - 100,
            },
            TestContext.Current.CancellationToken);

        Assert.All(cutShort.SkipLast(1), piece => Assert.Equal(Piece - 100, piece.Length));
        Assert.Equal(TestChild.GiantLine(Giant), string.Concat(cutShort));

        var whole = new List<string>();

        await CreateRunner().RunAsync(
            TestHost.ChildRequest("flood", "0", "200", $"{Giant}") with { OnOutputLine = whole.Add },
            TestContext.Current.CancellationToken);

        Assert.Equal([TestChild.GiantLine(Giant)], whole);
    }

    [Fact]
    public async Task RunAsync_StopsAProcessThatExceedsItsBudget()
    {
        var result = await CreateRunner().RunAsync(
            TestHost.ChildRequest("sleep", "600000") with { Timeout = TimeSpan.FromMilliseconds(500) },
            TestContext.Current.CancellationToken).WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken);

        Assert.True(result.TimedOut);
        Assert.False(result.Succeeded);
    }

    /// <summary>A child's time limit stands still while its run is held, and ends the child once the hold is over. Red where the limit counts the hold.</summary>
    [Fact]
    public async Task AChildsTimeLimit_StandsStill_WhileItsRunIsHeld()
    {
        var held = new HeldTime(TimeProvider.System);
        var holding = held.Begin();
        var stopwatch = Stopwatch.StartNew();
        var over = Task.Run(
            async () =>
            {
                await Task.Delay(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
                holding.Dispose();
            },
            TestContext.Current.CancellationToken);

        var result = await CreateRunner().RunAsync(
            TestHost.ChildRequest("sleep", "120000") with { Timeout = TimeSpan.FromMilliseconds(100), Held = held },
            TestContext.Current.CancellationToken);

        // Taken before the hold's own end is waited for, which would make up any time the child was ended early.
        var ended = stopwatch.Elapsed;
        await over;
        Assert.True(result.TimedOut);
        Assert.True(ended >= TimeSpan.FromSeconds(3), $"The child was ended after {ended}, its run held.");
    }

    /// <summary>
    /// A process id is read of a file whose renaming still holds it, as its name first shows it: here a handle that may remove it,
    /// which a renaming's is. Red where it is read sharing no removal, which Windows refuses while that handle stands.
    /// </summary>
    [Fact]
    public void AnIdWrittenBesideAndRenamed_IsReadWhileItsRenamingStillHoldsIt()
    {
        using var temp = new TempDirectory();
        var file = temp.Combine("grandchild.pid");
        Assert.Null(TestFiles.IdWritten(file));
        File.WriteAllText(file, "4242");

        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.DeleteOnClose))
        {
            if (OperatingSystem.IsWindows())
            {
                _ = Assert.Throws<IOException>(() => File.ReadAllText(file));
            }

            Assert.Equal(4242, TestFiles.IdWritten(file));
        }
    }

    [Fact]
    public async Task RunAsync_WhenCancelled_StopsTheWholeProcessTree()
    {
        using var temp = new TempDirectory();
        var processIdFile = temp.Combine("grandchild.pid");
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        var run = CreateRunner().RunAsync(
            TestHost.ChildRequest("spawn-grandchild", processIdFile, "600000"),
            cancellation.Token);

        var grandchildId = await WaitForProcessIdAsync(processIdFile, TestContext.Current.CancellationToken);
        using var grandchild = Process.GetProcessById(grandchildId);

        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);

        // A grandchild left running keeps what it inherited busy, a build tree or the very
        // output pipe the run was reading, long after the run was abandoned.
        Assert.True(
            grandchild.WaitForExit(TestBound.Hang.Span),
            $"Grandchild process {grandchildId} was still running after the run was cancelled.");
    }

    /// <summary>
    /// A child either of whose streams can be read no more - the system fails, denies or aborts a read of it - is stopped
    /// there, and what it wrote is no result: it is raised, saying why, as the machine's failure - the work it ends is
    /// unmeasured, run again, never poisoned. Waited for with its pipe unread, a child with more to write than a pipe holds
    /// never ends, and one with no time limit kept its run for ever. The stream still read is read to its end, and one that
    /// ends while the child goes on ends no wait.
    /// </summary>
    [Theory]
    [InlineData("failed")]
    [InlineData("denied")]
    [InlineData("aborted")]
    public async Task AChildWhoseOutputCanBeReadNoMore_IsStopped_NeverWaitedForUnread(string how)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var learned = new TaskCompletionSource<LearnedProcess>(TaskCreationOptions.RunContinuationsAsynchronously);
        var raised = RaisingStream.Raised(how);
        var request = TestHost.ChildRequest("say-pid-and-sleep", "20000") with
        {
            OnOutputLine = line =>
            {
                if (LearnedProcess.In(line, "pid=") is { } found)
                {
                    learned.TrySetResult(found);
                }
            },
        };
        var streams = 0;

        // The error output's reading fails once the child has said which it is, as its output is read.
        var runner = new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create()) { Reads = stream => ++streams == 2 ? new EndedReading(learned.Task, raised) : stream };
        var unread = await Assert.ThrowsAsync<ChildOutputUnreadException>(() => runner.RunAsync(request, cancellationToken));
        var said = $"what '{runner.Locate(request.FileName).Path}' wrote could be read no more, so it was stopped: {raised.Message}";

        Assert.Equal(said, unread.Message);
        Assert.Same(raised, unread.InnerException);
        Assert.Equal(ReachedVerdict.Of(LegVerdict.Unmeasured, said), Verdicts.ForFailure(unread));
        Assert.False((await learned.Task).Running, "a child whose output nobody could read was left running");

        // Its error output ended, while it goes on: its end is waited for, and its result is its own.
        streams = 0;
        runner = new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create()) { Reads = stream => ++streams == 2 ? Stream.Null : stream };

        var result = await runner.RunAsync(TestHost.ChildRequest("say-pid-and-sleep", "500"), cancellationToken);

        Assert.Equal((0, false), (result.ExitCode, result.TimedOut));
    }

    /// <summary>A child's stream whose reading the system ends as <paramref name="raised"/> says, once <paramref name="after"/> has come.</summary>
    private sealed class EndedReading(Task after, Exception raised) : MemoryStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await after;
            throw raised;
        }
    }

    /// <summary>
    /// A child stopped at its time limit whose descendant - holding the output it inherited - is still ending when the stop
    /// has killed it, as a killed process is on every system, the kill answered before its end has run, is read to the end
    /// of its output: the stop waits until every process it ended has gone before the output's end is looked for, so a
    /// process the stop itself ended is never taken for one the child left running, and the run says nothing holds its
    /// output. The descendant's slow end is stood in for: it ends only once the stop first asks whether what it ended has
    /// gone. The clock the limit is measured by is moved past it once the descendant runs, so the stop finds it there.
    /// </summary>
    [Fact]
    public async Task AChildStoppedWhileADescendantItsStopKilledIsStillEnding_IsReadToTheEndOfItsOutput()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new TimerClock();
        var ends = new SlowEnds();
        var learned = new TaskCompletionSource<LearnedProcess>(TaskCreationOptions.RunContinuationsAsynchronously);
        var holder = LearnedProcess.None;
        var limit = TimeSpan.FromMinutes(1);

        try
        {
            var run = new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create()) { Clock = clock, Ends = ends }.RunAsync(
                TestHost.ChildRequest("spawn-holder", "sleep", "300000", "sleep", "300000") with
                {
                    Timeout = limit,
                    OnOutputLine = line =>
                    {
                        if (LearnedProcess.In(line, "holder=") is { } found)
                        {
                            learned.TrySetResult(found);
                        }
                    },
                },
                cancellationToken);

            holder = await learned.Task.WaitAsync(TestBound.Hang, cancellationToken);
            ends.Slow(holder.Id);
            clock.Advance(limit);

            var result = await run.WaitAsync(TestBound.Hang, cancellationToken);

            Assert.Equal((true, $"holder={holder}\n", (string?)null), (result.TimedOut, result.StandardOutput, result.OutputHeld));

            // The stop found the descendant and its end was held back: what this test is about happened.
            Assert.Equal(1, ends.HeldBack);
            Assert.False(holder.Running, $"the descendant {holder} outlived the stop that ended it");
        }
        finally
        {
            holder.TryEnding();
        }
    }

    /// <summary>
    /// A child stopped at its time limit whose descendant, as the stop ends it, makes another process that holds the output
    /// it inherited - once the walk of the child's tree has last read Windows' list of every process - has that one ended
    /// too, and gone before the end of the output is looked for: once every process the stop ended has gone, the tree is
    /// walked again, and what that finds is ended and waited for in turn, so the run says nothing holds its output. A
    /// killed process's thread already inside a process's creation completes it; the descendant's slow end is stood in
    /// for, and it makes the late process at the stop's first ask whether what it ended has gone, before its end is made.
    /// </summary>
    [Fact]
    public async Task AChildStopped_WhileADescendantItsStopEndsMakesAnother_HasThatOneEndedToo_BeforeTheEndOfItsOutputIsLookedFor()
    {
        Assert.SkipUnless(
            OperatingSystem.IsWindows(),
            "a stopped tree is walked again once what its walk ended has gone on Windows alone; on Linux and macOS each process is held still before its children are taken, and a held one starts no other (AChildStoppedWhileADescendantItsStopKilledIsStillEnding_IsReadToTheEndOfItsOutput).");

        var cancellationToken = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var (asked, up) = (temp.Combine("asked.txt"), temp.Combine("up.txt"));
        var clock = new TimerClock();
        var ends = new SlowEnds();
        var learnedHolder = new TaskCompletionSource<LearnedProcess>(TaskCreationOptions.RunContinuationsAsynchronously);
        var learnedLate = new TaskCompletionSource<LearnedProcess>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (holder, late) = (LearnedProcess.None, LearnedProcess.None);
        var limit = TimeSpan.FromMinutes(1);

        ends.AtFirstAsk(_ =>
        {
            File.WriteAllText(asked, "asked");
            late = learnedLate.Task.WaitAsync(TestBound.Hang, cancellationToken).GetAwaiter().GetResult();
        });

        try
        {
            var run = new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create()) { Clock = clock, Ends = ends }.RunAsync(
                TestHost.ChildRequest("spawn-holder", "sleep", "300000", "spawn-late-holder", asked, up, "300000") with
                {
                    Timeout = limit,
                    OnOutputLine = line =>
                    {
                        if (LearnedProcess.In(line, "holder=") is { } found)
                        {
                            learnedHolder.TrySetResult(found);
                        }

                        if (LearnedProcess.In(line, "late=") is { } made)
                        {
                            learnedLate.TrySetResult(made);
                        }
                    },
                },
                cancellationToken);

            holder = await learnedHolder.Task.WaitAsync(TestBound.Hang, cancellationToken);
            ends.Slow(holder.Id);
            clock.Advance(limit);

            var result = await run.WaitAsync(TestBound.Hang, cancellationToken);

            Assert.Equal((true, $"holder={holder}\nlate={late}\n", (string?)null), (result.TimedOut, result.StandardOutput, result.OutputHeld));

            // The descendant's end was held back, and it made the late process while it was: what this test is about happened.
            Assert.Equal((1, true), (ends.HeldBack, late.Id != 0));
            Assert.False(late.Running, $"the late process {late} outlived the stop");
        }
        finally
        {
            late.TryEnding();
            holder.TryEnding();
        }
    }

    /// <summary>
    /// A stop's look again at the child's tree is the stop's too: a process a kept descendant makes while the stop ends it,
    /// and that refuses its end, is found once every process kept has gone, passed over, and said in what the stop could
    /// not end (<see cref="ProcessResult.Uncontained"/>) with the first walk's refusals - never taken for a process the child
    /// left running where it holds the output. The descendant's slow end is stood in for, and it makes the refusing process
    /// at the first ask; the run is made from a child of the suite whose token holds no debug privilege
    /// (<see cref="ChildRun.UnprivilegedAsync"/>), which lifts the late process's refusal and ends it on every path.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task AChildStopped_WhileADescendantItsStopEndsMakesAnotherThatRefusesItsEnd_SaysSo_NeverAsAProcessTheChildLeftRunning()
    {
        Assert.SkipUnless(
            OperatingSystem.IsWindows(),
            "a stopped tree is walked again once what its walk ended has gone on Windows alone, and a process's own security is Windows'.");

        Assert.Equal(
            new ChildRunAnswer(
                0,
                $"timed out True, held back 1, refused True, unended not every process of the tree of pid {{child}} could be ended: pid {{late}} could not be ended: {new Win32Exception(5).Message.TrimEnd('.')}, "
                    + "output held the output of '{program}' is held by a process its end could not reach or end, or one it left running: every character it wrote was read, and what that process writes from now on is its own, and is not read, "
                    + "late stands True",
                ""),
            await ChildRun.UnprivilegedAsync(typeof(ProcessRunnerTests), nameof(ALateRefusingProcessOfAStoppedTreeAsync), TestContext.Current.CancellationToken));
    }

    /// <summary>The child's side of <see cref="AChildStopped_WhileADescendantItsStopEndsMakesAnotherThatRefusesItsEnd_SaysSo_NeverAsAProcessTheChildLeftRunning"/>.</summary>
    [SupportedOSPlatform("windows")]
    private static async Task<string> ALateRefusingProcessOfAStoppedTreeAsync()
    {
        using var temp = new TempDirectory();
        var (asked, up, go, refused) = (temp.Combine("asked.txt"), temp.Combine("up.txt"), temp.Combine("go.txt"), temp.Combine("refused.txt"));
        var clock = new TimerClock();
        var ends = new SlowEnds();
        var learnedHolder = new TaskCompletionSource<LearnedProcess>(TaskCreationOptions.RunContinuationsAsynchronously);
        var learnedLate = new TaskCompletionSource<LearnedProcess>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (holder, late) = (LearnedProcess.None, LearnedProcess.None);
        var limit = TimeSpan.FromMinutes(1);

        // The late process needs no handle of this process's got before it refuses: its refusal is lifted by its owner's right.
        File.WriteAllText(go, "go");

        ends.AtFirstAsk(_ =>
        {
            File.WriteAllText(asked, "asked");
            late = learnedLate.Task.WaitAsync(TestBound.Hang).GetAwaiter().GetResult();

            // Its refusal stands before the end of what made it is made, and the tree looked at again.
            TestWaits.Until(() => File.Exists(refused), () => $"the late process {late} never refused its end");
        });

        try
        {
            var run = new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create()) { Clock = clock, Ends = ends }.RunAsync(
                TestHost.ChildRequest("spawn-holder", "sleep", "300000", "spawn-late-holder", asked, up, "300000", "deny-terminate", go, refused, "sleep", "300000") with
                {
                    Timeout = limit,
                    OnOutputLine = line =>
                    {
                        if (LearnedProcess.In(line, "holder=") is { } found)
                        {
                            learnedHolder.TrySetResult(found);
                        }

                        if (LearnedProcess.In(line, "late=") is { } made)
                        {
                            learnedLate.TrySetResult(made);
                        }
                    },
                },
                CancellationToken.None);

            holder = await learnedHolder.Task.WaitAsync(TestBound.Hang);
            ends.Slow(holder.Id);
            clock.Advance(limit);

            var result = await run.WaitAsync(TestBound.Hang);
            var unended = result.Uncontained is null
                ? "nothing"
                : System.Text.RegularExpressions.Regex.Replace(result.Uncontained, @"tree of pid \d+", "tree of pid {child}").Replace($"pid {late} could", "pid {late} could", StringComparison.Ordinal);
            var outputHeld = result.OutputHeld is null ? "by nothing" : System.Text.RegularExpressions.Regex.Replace(result.OutputHeld, "'[^']*'", "'{program}'");

            return $"timed out {result.TimedOut}, held back {ends.HeldBack}, refused {!RefusedEnd.MayEnd(late.Id)}, unended {unended}, output held {outputHeld}, late stands {RefusedEnd.Stands(late)}";
        }
        finally
        {
            RefusedEnd.End(late);
            holder.TryEnding();
        }
    }

    /// <summary>
    /// A child whose own security refuses its end to everyone, its owner included - as a program that guards itself against
    /// being ended by other software of the same user does - is ended at its time limit all the same, on Windows, and has
    /// gone when the run answers: the stop keeps it by a copy of the handle the runtime got as it created the child, granted
    /// before the child could refuse anything, never by one opened by its id, which its security refuses - opened so,
    /// nothing would be ended, and the run would wait for the child for as long as it ran. The run is made from a child of
    /// the suite whose token holds no debug privilege (<see cref="ChildRun.UnprivilegedAsync"/>), so the refusal holds
    /// against it on an administrator's elevated run as on any other; that child holds the stopped child by a handle of its
    /// own, got before it refuses, which ends it on every path.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task AChildWhoseOwnSecurityRefusesItsEnd_IsEndedAtItsLimit_ByTheHandleItWasCreatedWith()
    {
        Assert.SkipUnless(
            OperatingSystem.IsWindows(),
            "a process's own security is Windows'; on Linux and macOS a process of the user's is signalled by the user's, and a stop at a child's limit is held by AChildStoppedWhileADescendantItsStopKilledIsStillEnding_IsReadToTheEndOfItsOutput.");

        Assert.Equal(
            new ChildRunAnswer(0, "refused True, timed out True, output its id, gone True", ""),
            await ChildRun.UnprivilegedAsync(typeof(ProcessRunnerTests), nameof(ARefusingChildStoppedAtItsLimitAsync), TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// A stop that cannot end a process of the child's tree - a holder of the child's output whose own security refuses its
    /// end - says so in its result, on Windows: what of the tree it could not end, and why (<see cref="ProcessResult.Uncontained"/>),
    /// and that what holds the output is a process its end could not reach or end, or one the child left running - never
    /// that the child left it running, which a refusal it dropped would read as. The holder is passed over, every other
    /// process ended, the child among them; the run is made from a child of the suite whose token holds no debug privilege
    /// (<see cref="ChildRun.UnprivilegedAsync"/>), which lifts the holder's refusal and ends it on every path.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task AStopThatCannotEndAProcessOfTheChildsTree_SaysSoInItsResult_NeverAsAProcessTheChildLeftRunning()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "a process's own security is Windows'; on Linux and macOS a process of the user's is signalled by the user's.");

        Assert.Equal(
            new ChildRunAnswer(
                0,
                $"refused True, timed out True, unended not every process of the tree of pid {{child}} could be ended: pid {{holder}} could not be ended: {new Win32Exception(5).Message.TrimEnd('.')}, its ids the holder's alone True, "
                    + "output held the output of '{program}' is held by a process its end could not reach or end, or one it left running: every character it wrote was read, and what that process writes from now on is its own, and is not read, "
                    + "holder stands True",
                ""),
            await ChildRun.UnprivilegedAsync(typeof(ProcessRunnerTests), nameof(AStopPassingAHolderOverAsync), TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// A privilege a child of the suite removes from its own token is gone from it, read back: what a test of a process's
    /// own security counts on of the child it runs in (<see cref="ChildRun.UnprivilegedAsync"/>), shown on a privilege every
    /// user's token holds - the debug privilege only an administrator's does.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task APrivilegeAChildOfTheSuiteRemoves_IsGoneFromItsToken()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "a token's privileges are Windows'.");

        Assert.Equal(
            new ChildRunAnswer(0, "held True, removed nothing left, held after False, debug privilege False", ""),
            await ChildRun.UnprivilegedAsync(typeof(ProcessRunnerTests), nameof(RemovedFromTheToken), TestContext.Current.CancellationToken));
    }

    /// <summary>The child's side of <see cref="APrivilegeAChildOfTheSuiteRemoves_IsGoneFromItsToken"/>.</summary>
    [SupportedOSPlatform("windows")]
    private static string RemovedFromTheToken()
    {
        const string WorkingSet = "SeIncreaseWorkingSetPrivilege";

        var held = RefusedEnd.Holds(WorkingSet);
        var removed = RefusedEnd.Removed(WorkingSet);

        return $"held {held}, removed {removed ?? "nothing left"}, held after {RefusedEnd.Holds(WorkingSet)}, debug privilege {RefusedEnd.Holds(RefusedEnd.DebugPrivilege)}";
    }

    /// <summary>The child's side of <see cref="AChildWhoseOwnSecurityRefusesItsEnd_IsEndedAtItsLimit_ByTheHandleItWasCreatedWith"/>.</summary>
    [SupportedOSPlatform("windows")]
    private static async Task<string> ARefusingChildStoppedAtItsLimitAsync()
    {
        using var temp = new TempDirectory();
        var (held, refused) = (temp.Combine("held.txt"), temp.Combine("refused.txt"));
        var clock = new TimerClock();
        var learned = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var limit = TimeSpan.FromMinutes(1);
        Process? child = null;

        try
        {
            var run = new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create()) { Clock = clock }.RunAsync(
                TestHost.ChildRequest("say-pid-then", "deny-terminate", held, refused, "sleep", "300000") with
                {
                    Timeout = limit,
                    OnOutputLine = line =>
                    {
                        if (line.StartsWith("pid=", StringComparison.Ordinal) && int.TryParse(line[4..], NumberStyles.None, CultureInfo.InvariantCulture, out var id))
                        {
                            learned.TrySetResult(id);
                        }
                    },
                },
                CancellationToken.None);

            var id = await learned.Task.WaitAsync(TestBound.Hang);

            // Opened before the child refuses its end, a handle keeps every right it was granted.
            child = Process.GetProcessById(id);
            _ = child.SafeHandle;
            File.WriteAllText(held, "held");

            await TestWaits.UntilAsync(() => File.Exists(refused), CancellationToken.None, seen: () => $"the child {id} never refused its end");

            var refusing = !RefusedEnd.MayEnd(id);

            clock.Advance(limit);

            var result = await run.WaitAsync(TestBound.Hang);

            return $"refused {refusing}, timed out {result.TimedOut}, output {(result.StandardOutput == $"pid={id}\n" ? "its id" : result.StandardOutput)}, gone {child.HasExited}";
        }
        finally
        {
            if (child is { HasExited: false })
            {
                child.Kill();
            }

            child?.Dispose();
        }
    }

    /// <summary>The child's side of <see cref="AStopThatCannotEndAProcessOfTheChildsTree_SaysSoInItsResult_NeverAsAProcessTheChildLeftRunning"/>.</summary>
    [SupportedOSPlatform("windows")]
    private static async Task<string> AStopPassingAHolderOverAsync()
    {
        using var temp = new TempDirectory();
        var (go, refused) = (temp.Combine("go.txt"), temp.Combine("refused.txt"));
        var clock = new TimerClock();
        var learned = new TaskCompletionSource<LearnedProcess>(TaskCreationOptions.RunContinuationsAsynchronously);
        var limit = TimeSpan.FromMinutes(1);
        var holder = LearnedProcess.None;

        // The holder needs no handle of this process's got before it refuses: its refusal is lifted by its owner's right.
        File.WriteAllText(go, "go");

        try
        {
            var run = new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create()) { Clock = clock }.RunAsync(
                TestHost.ChildRequest("spawn-holder", "sleep", "300000", "deny-terminate", go, refused, "sleep", "300000") with
                {
                    Timeout = limit,
                    OnOutputLine = line =>
                    {
                        if (LearnedProcess.In(line, "holder=") is { } made)
                        {
                            learned.TrySetResult(made);
                        }
                    },
                },
                CancellationToken.None);

            // Named once it has refused its end.
            holder = await learned.Task.WaitAsync(TestBound.Hang);

            var refusing = !RefusedEnd.MayEnd(holder.Id);

            clock.Advance(limit);

            var result = await run.WaitAsync(TestBound.Hang);
            var unended = result.Uncontained is null
                ? "nothing"
                : System.Text.RegularExpressions.Regex.Replace(result.Uncontained, @"tree of pid \d+", "tree of pid {child}").Replace($"pid {holder} could", "pid {holder} could", StringComparison.Ordinal);

            var outputHeld = result.OutputHeld is null ? "by nothing" : System.Text.RegularExpressions.Regex.Replace(result.OutputHeld, "'[^']*'", "'{program}'");

            return $"refused {refusing}, timed out {result.TimedOut}, unended {unended}, its ids the holder's alone {result.Unended.SequenceEqual([holder.Id])}, output held {outputHeld}, holder stands {RefusedEnd.Stands(holder)}";
        }
        finally
        {
            RefusedEnd.End(holder);
        }
    }

    [Fact]
    public async Task RunAsync_AppliesEnvironmentOverrides()
    {
        const string Name = "DSSHARNESS_TEST_APPLIED";
        var request = TestHost.ChildRequest("print-env", Name);

        var result = await CreateRunner().RunAsync(
            request with { Environment = WithVariable(request, Name, "applied") },
            TestContext.Current.CancellationToken);

        Assert.Equal("applied", result.TrimmedOutput);
    }

    /// <summary>
    /// What a session of Windows' ssh server left this process to tell its streams by reaches no child: Windows' own ssh would take it for its own there, and never
    /// end. The value is one such a session left.
    /// </summary>
    [Fact]
    public async Task WhatAnSshSessionLeftOfItsStreams_ReachesNoChild_AndSshEndsThere()
    {
        Environment.SetEnvironmentVariable(ProcessRunner.HandedStreamsVariable, "AAAAAAICAgA=");

        try
        {
            var child = await CreateRunner().RunAsync(TestHost.ChildRequest("print-env", ProcessRunner.HandedStreamsVariable), TestContext.Current.CancellationToken);
            Assert.Equal("<unset>", child.TrimmedOutput);
            Assert.DoesNotContain(ProcessRunner.HandedStreamsVariable, ProcessRunner.Sees(new Dictionary<string, string?>()).Keys);

            var ssh = Path.Combine(Environment.SystemDirectory, "OpenSSH", "ssh.exe");

            if (File.Exists(ssh))
            {
                // It reads no configuration, looks no name up and connects to nothing. One that took what was left for its own would never end: it is ended then, and the row red.
                using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
                stop.CancelAfter(TestBound.Hang.Span);
                var said = await CreateRunner().RunAsync(new ProcessRequest { FileName = ssh, Arguments = ["-F", "none", "-G", "--", "forge.example"], StandardInput = string.Empty }, stop.Token);
                Assert.Equal(0, said.ExitCode);
                Assert.Contains("hostname forge.example", said.StandardOutput, StringComparison.Ordinal);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(ProcessRunner.HandedStreamsVariable, null);
        }
    }

    [Fact]
    public async Task RunAsync_RemovesAnInheritedVariable_WhenGivenNull()
    {
        // A name no other test uses, so setting it on this process cannot affect them.
        const string Name = "DSSHARNESS_TEST_REMOVED";
        Environment.SetEnvironmentVariable(Name, "inherited");

        try
        {
            var request = TestHost.ChildRequest("print-env", Name);

            var result = await CreateRunner().RunAsync(
                request with { Environment = WithVariable(request, Name, null) },
                TestContext.Current.CancellationToken);

            Assert.Equal("<unset>", result.TrimmedOutput);
        }
        finally
        {
            Environment.SetEnvironmentVariable(Name, null);
        }
    }

    [Fact]
    public async Task RunAsync_WritesStandardInput_AndClosesIt()
    {
        // The child reads its input to the end, so it can finish only once the input is closed.
        // The text carries what a request to another host carries: spaces, quotes, non-ASCII; and
        // nothing before it, a byte order mark included, which a child reading bytes takes for text.
        const string Input = "{\"arguments\":[\"with space\",\"quote\\\"inside\",\"João\"]}\nsecond line";

        var result = await CreateRunner().RunAsync(
            TestHost.ChildRequest("echo-stdin") with { StandardInput = Input, Timeout = TestBound.Hang.Span },
            TestContext.Current.CancellationToken);

        Assert.False(result.TimedOut, "The child never saw the end of its input.");
        Assert.Equal(0, result.ExitCode);
        Assert.Equal("[" + Input + "]", result.StandardOutput.TrimEnd('\n'));
    }

    /// <summary>
    /// Output a caller reads under an encoding it names is decoded exactly so, from its first byte: bytes that begin as a
    /// byte order mark does are bytes like any other there, and are neither dropped nor taken to say how the rest is
    /// written. A file's bytes read back through git begin so wherever the file does.
    /// </summary>
    [Theory]
    [InlineData(new byte[] { 0xEF, 0xBB, 0xBF })]
    [InlineData(new byte[] { 0xFF, 0xFE })]
    [InlineData(new byte[] { 0xFE, 0xFF })]
    [InlineData(new byte[] { 0xFF, 0xFE, 0x00, 0x00 })]
    public async Task RunAsync_ReadsOutputUnderTheEncodingTheCallerNames_ByteForByte_AByteOrderMarkIncluded(byte[] mark)
    {
        using var temp = new TempDirectory();
        byte[] bytes = [.. mark, .. Encoding.UTF8.GetBytes("João été\r\nline\n"), 0x00, 0x80, 0xFF];
        var file = temp.Combine("printed.bin");
        File.WriteAllBytes(file, bytes);

        var result = await CreateRunner().RunAsync(
            TestHost.ChildRequest("print-bytes", file) with { StandardOutputEncoding = Encoding.Latin1, Timeout = TestBound.Hang.Span },
            TestContext.Current.CancellationToken);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(bytes, Encoding.Latin1.GetBytes(result.StandardOutput));
    }

    /// <summary>
    /// UTF-8 named without a mark of its own reads a leading mark as the character it is, U+FEFF, and keeps it: the output
    /// is decoded from its first byte under the encoding named.
    /// </summary>
    [Fact]
    public async Task RunAsync_ReadsOutputUnderUtf8NamedWithoutAMark_KeepingALeadingMarkAsACharacter()
    {
        using var temp = new TempDirectory();
        var file = temp.Combine("marked.txt");
        File.WriteAllBytes(file, [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("João")]);

        var result = await CreateRunner().RunAsync(
            TestHost.ChildRequest("print-bytes", file) with { StandardOutputEncoding = new UTF8Encoding(false), Timeout = TestBound.Hang.Span },
            TestContext.Current.CancellationToken);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal("\uFEFFJoão", result.StandardOutput);
    }

    /// <summary>
    /// An encoding with a byte order mark of its own is refused before the child starts: a reader drops that mark from the
    /// start of what it reads whatever it is told, and the output read under it would lose bytes the caller counts.
    /// </summary>
    [Theory]
    [InlineData("utf-8")]
    [InlineData("utf-16")]
    [InlineData("utf-32")]
    public async Task RunAsync_RefusesAnEncodingWithAMarkOfItsOwn_BeforeStartingTheChild(string name)
    {
        using var temp = new TempDirectory();
        var file = temp.Combine("printed.bin");
        File.WriteAllBytes(file, [0xEF, 0xBB, 0xBF]);
        var encoding = Encoding.GetEncoding(name);

        var refused = await Assert.ThrowsAsync<ArgumentException>(
            () => CreateRunner().RunAsync(
                TestHost.ChildRequest("print-bytes", file) with { StandardOutputEncoding = encoding, Timeout = TestBound.Hang.Span },
                TestContext.Current.CancellationToken));

        Assert.Contains($"{encoding.WebName} as named has a byte order mark of its own", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Output a caller names a stream for is written on to it byte for byte as it arrives, none read as text: bytes that
    /// are no UTF-8, a byte order mark, a NUL and line ends of either kind reach it as the child wrote them, and the result
    /// holds no text of them - how a pack git writes reaches its file, held nowhere whole. Red where the output is read as
    /// text and the stream is handed nothing (ProcessRequest.StandardOutputTo, StreamCapture.CarryAsync).
    /// </summary>
    [Fact]
    public async Task RunAsync_WritesOutputOnToAStreamTheCallerNames_ByteForByte_NoneReadAsText()
    {
        using var temp = new TempDirectory();
        byte[] bytes = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("João\r\nline\n"), 0x00, 0x80, 0xFF, 0xFE];
        var file = temp.Combine("printed.bin");
        File.WriteAllBytes(file, bytes);
        using var written = new MemoryStream();

        var result = await CreateRunner().RunAsync(
            TestHost.ChildRequest("print-bytes", file) with { StandardOutputTo = written, Timeout = TestBound.Hang.Span },
            TestContext.Current.CancellationToken);

        Assert.Equal((0, false, string.Empty), (result.ExitCode, result.TimedOut, result.StandardOutput));
        Assert.Equal(bytes, written.ToArray());
    }

    /// <summary>
    /// A stream that refuses a write - a full disk - is written to no more, and what it raised is raised once the child has
    /// gone, the child's output read to its end all the same: a child writing far more than a pipe holds, then its error
    /// output, is never held on its full output pipe, so every line of its error output is read. Red where the refused
    /// write ends the reading, the child then held until its limit stops it, its error output never written
    /// (StreamCapture.CarryAsync).
    /// </summary>
    [Fact]
    public async Task RunAsync_AStreamThatRefusesAWrite_IsRaisedOnceTheChildHasGone_ItsOutputReadToItsEnd()
    {
        var full = new DiskFull();
        var errorLines = 0;

        var refused = await Assert.ThrowsAsync<IOException>(
            () => CreateRunner().RunAsync(
                TestHost.ChildRequest("flood-both", "2000", "1000") with
                {
                    StandardOutputTo = full,
                    OnErrorLine = _ => Interlocked.Increment(ref errorLines),
                    Timeout = TimeSpan.FromMinutes(5),
                },
                TestContext.Current.CancellationToken));

        Assert.Equal((DiskFull.Said, 1, 2000), (refused.Message, full.Writes, errorLines));
    }

    /// <summary>
    /// A reader of the output as text - a line handler, a log, an encoding - named beside a stream its bytes are written on
    /// to is refused before the child starts: it would be handed nothing, and its caller would read that as a child that said
    /// nothing. Red where the runner starts the child and passes over the reader (ProcessRunner.RunAsync).
    /// </summary>
    /// <param name="named">What reads the output as text: its lines, a log of it, or an encoding.</param>
    [Theory]
    [InlineData("lines")]
    [InlineData("log")]
    [InlineData("encoding")]
    public async Task RunAsync_RefusesAReaderOfTextBesideAStreamOfBytes_BeforeStartingTheChild(string named)
    {
        using var temp = new TempDirectory();
        var made = temp.Combine("made.txt");
        var request = TestHost.ChildRequest("stdin-to-file", made) with { StandardOutputTo = new MemoryStream(), Timeout = TestBound.Hang.Span };
        request = named switch
        {
            "lines" => request with { OnOutputLine = _ => { } },
            "log" => request with { OutputLog = temp.Combine("output.log") },
            _ => request with { StandardOutputEncoding = Encoding.Latin1 },
        };

        var refused = await Assert.ThrowsAsync<ArgumentException>(() => CreateRunner().RunAsync(request, TestContext.Current.CancellationToken));

        Assert.Equal(
            "A child's output written on as bytes is read as no text: no line handler, log or encoding is named beside it. (Parameter 'request')",
            refused.Message);
        Assert.False(File.Exists(made));
        Assert.False(File.Exists(temp.Combine("output.log")));
    }

    /// <summary>A stream a disk with no room left stands behind: each write refused, as a full disk refuses it.</summary>
    internal sealed class DiskFull : Stream
    {
        /// <summary>What the system says of each refused write.</summary>
        public const string Said = "There is not enough space on the disk.";

        private int _writes;

        /// <summary>How many writes were tried.</summary>
        public int Writes => Volatile.Read(ref _writes);

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            Interlocked.Increment(ref _writes);
            throw new IOException(Said);
        }
    }

    /// <summary>
    /// On Windows a batch file is refused before it starts where an argument holds what no line cmd.exe is handed carries to
    /// it as it is - a '%', which cmd expands inside quotes too, or a '"', which turns its quoting: the child would run
    /// another command than the one asked. A refusal (13) naming the file and the argument, never an ArgumentException,
    /// which reads as this tool's defect. A batch file with plain arguments starts. Red where the runner leaves the
    /// argument to the line's own guard (ProcessRunner.RunAsync, BatchFiles.Unsaid).
    /// </summary>
    [Fact]
    public async Task RunAsync_RefusesABatchFileWhoseArgumentsNoLineCarries()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows starts a batch file through cmd.exe.");

        using var temp = new TempDirectory();
        var made = temp.Combine("made.txt");
        var batch = temp.WriteFile("echo.cmd", "@echo [%~1]\r\n");

        foreach (var argument in new[] { $"%PATH%&echo made>{made}", $"a\" & echo made>\"{made}" })
        {
            var refused = await Assert.ThrowsAsync<HarnessException>(() => CreateRunner().RunAsync(
                new ProcessRequest { FileName = batch, Arguments = ["plain", argument], Timeout = TestBound.Hang.Span },
                TestContext.Current.CancellationToken));

            Assert.Equal(
                (HarnessExit.Refused,
                    $"'{batch}' is the batch file '{batch}', which cmd.exe starts, reading the line it is handed as its own, and the argument "
                    + $"'{argument}' holds a '%', which cmd.exe expands inside quotes too, a '\"' or a control character, which no line carries "
                    + "to it as it is: no batch file is started with one."),
                (refused.ExitCode, refused.Message));
        }

        Assert.False(File.Exists(made));

        var ran = await CreateRunner().RunAsync(
            new ProcessRequest { FileName = batch, Arguments = ["plain words"], Timeout = TestBound.Hang.Span },
            TestContext.Current.CancellationToken);

        Assert.Equal("[plain words]", ran.StandardOutput.Trim());
    }

    /// <summary>
    /// On Windows a batch file is started by the system's own cmd.exe given the line the one owner of it writes: one under a
    /// directory whose name holds parentheses and a space starts, and is handed each argument as it was passed - a
    /// parenthesis, an '&amp;' between spaces, a '^'. One whose path holds a '%' is said as a program that could not be
    /// started, which it was not, naming the file.
    /// </summary>
    [Fact]
    public async Task RunAsync_StartsABatchFileWhereverItIs_HandingItEachArgumentAsPassed()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows starts a batch file through cmd.exe.");

        using var temp = new TempDirectory();
        var batch = temp.WriteFile(
            Path.Combine("x (y)", "args.cmd"),
            "@echo off\r\nsetlocal EnableDelayedExpansion\r\nset \"v=%~1\"\r\necho [!v!]\r\nset \"v=%~2\"\r\necho [!v!]\r\nset \"v=%~3\"\r\necho [!v!]\r\n");

        var ran = await CreateRunner().RunAsync(
            new ProcessRequest { FileName = batch, Arguments = ["a(b)", "a & b", "^x"], Timeout = TestBound.Hang.Span },
            TestContext.Current.CancellationToken);

        Assert.Equal((0, "[a(b)]\n[a & b]\n[^x]"), (ran.ExitCode, ran.StandardOutput.ReplaceLineEndings("\n").Trim()));

        var made = temp.Combine("made.txt");
        var percent = temp.WriteFile(Path.Combine("50%", "mark.cmd"), $"@echo made>\"{made}\"\r\n");
        var refused = await Assert.ThrowsAsync<ProgramStartException>(() => CreateRunner().RunAsync(
            new ProcessRequest { FileName = percent, Timeout = TestBound.Hang.Span },
            TestContext.Current.CancellationToken));

        Assert.Equal(
            $"'{percent}' could not be started: it is the batch file '{percent}', whose path holds {BatchFiles.UnsaidSaid}, which no line "
            + "cmd.exe is handed carries as it is: move it where its path holds none.",
            refused.Message);
        Assert.False(File.Exists(made));
    }

    /// <summary>
    /// The line a batch file is started by, on every system as on Windows: the system's own cmd.exe by its whole path, no
    /// AutoRun, '!' read as written, the rest run with its outer quotes taken off - the file's path quoted, and each argument
    /// that is empty or holds a space, what cmd reads as its own or what parts a batch file's arguments quoted. What no line
    /// carries as it is - a '%', a '"', a control character - is refused, in the path as in an argument; any other program's
    /// line is its path quoted and its arguments as the C runtime reads them back.
    /// </summary>
    [Fact]
    public void ABatchFilesLine_IsWrittenExactly_AndWhatNoLineCarriesIsRefused()
    {
        Assert.Equal(
            "/d /s /v:off /c \"\"C:\\x (y)\\run.cmd\" \"a(b)\" \"a & b\" \"^x\" plain \"\" \"a=b\" \"a,b\" \"!x\" \"a|b\" \"a<b>c\" \"a;b\"\"",
            BatchFiles.Line(@"C:\x (y)\run.cmd", ["a(b)", "a & b", "^x", "plain", "", "a=b", "a,b", "!x", "a|b", "a<b>c", "a;b"]));
        Assert.Equal("a '%', which cmd.exe expands inside quotes too, a '\"' or a control character", BatchFiles.UnsaidSaid);
        Assert.Equal(Path.Combine(Environment.SystemDirectory, "cmd.exe"), BatchFiles.Cmd);
        Assert.Equal($"\"{BatchFiles.Cmd}\" /d /s /v:off /c \"\"C:\\b.bat\"\"", BatchFiles.CommandLine(@"C:\b.bat", []));
        Assert.Equal("\"C:\\p.exe\" a \"b c\"", BatchFiles.CommandLine(@"C:\p.exe", ["a", "b c"]));
        Assert.Equal("\"C:\\p.exe\"", BatchFiles.CommandLine(@"C:\p.exe", []));

        foreach (var (path, argument) in new[] { (@"C:\run.cmd", "50%"), (@"C:\run.cmd", "a\"b"), (@"C:\run.cmd", "a\nb"), (@"C:\run.cmd", "a\tb\u0001"), (@"C:\100%\run.cmd", "x") })
        {
            Assert.Throws<ArgumentException>(() => BatchFiles.Line(path, [argument]));
        }

        Assert.Equal("a\tb", BatchFiles.Unsaid(["plain", "a\tb"]));
        Assert.Null(BatchFiles.Unsaid(["a(b)", "a & b", "^x", "!x"]));
    }

    /// <summary>The architecture says how a batch file is started, on every system, as the runner does it on Windows.</summary>
    [Fact]
    public void TheArchitecture_SaysHowABatchFileIsStarted()
    {
        Assert.Contains(
            "A batch file is started by the system's own cmd.exe, by its whole path, given a line of the one owner of it "
            + "(`BatchFiles.Line`): `/d /s /v:off /c \"\"<path>\" <arguments>\"`, its path and each argument holding a space or what cmd "
            + "reads as its own quoted, so the file is handed each as it was passed - one under `C:\\Program Files (x86)` too, given "
            + "`a(b)` or `a & b`. Every start on Windows writes its line there (`BatchFiles.CommandLine`): the runner's own, the step "
            + "that places a child, the container that isolates one and a detached start. What no line carries as it is - a `%`, "
            + "which cmd expands inside quotes too, a `\"` or a control character - is refused, the file the name starts found first: "
            + "in an argument before the start, as a refusal (13) naming the argument and the file, in the file's path as a program "
            + "that could not be started, naming the file. One set says what no line carries (`BatchFiles.Unsaid`) and is what help "
            + "says of it (`BatchFiles.UnsaidSaid`); what is quoted is what cmd reads as its own and what parts a batch file's "
            + "arguments (`BatchFiles.Quoted`).",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A program or an argument that holds a NUL is refused before the child starts: the system would hand the child the
    /// word cut there, another command than the one asked.
    /// </summary>
    [Fact]
    public async Task RunAsync_RefusesANul_BeforeStartingTheChild()
    {
        var request = TestHost.ChildRequest("echo-args", ["a"]);

        foreach (var cut in new[] { request with { FileName = request.FileName + "\0x" }, request with { Arguments = [.. request.Arguments, "b\0c"] } })
        {
            var refused = await Assert.ThrowsAsync<ArgumentException>(() => CreateRunner().RunAsync(cut, TestContext.Current.CancellationToken));

            Assert.Contains("holds a NUL, where the system would cut it", refused.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// An input a writer writes as it makes it reaches the child whole and in order, and is closed once written, as text
    /// is: the child, reading to the end, finishes only once it is.
    /// </summary>
    [Fact]
    public async Task RunAsync_WritesAWrittenInputWhole_AndClosesIt()
    {
        var pieces = Enumerable.Range(0, 64).Select(index => $"piece {index} of João's input;").ToList();

        var result = await CreateRunner().RunAsync(
            TestHost.ChildRequest("echo-stdin") with
            {
                StandardInput = ChildInput.WrittenBy(stream =>
                {
                    foreach (var piece in pieces)
                    {
                        stream.Write(Encoding.UTF8.GetBytes(piece));
                    }
                }),
                Timeout = TestBound.Hang.Span,
            },
            TestContext.Current.CancellationToken);

        Assert.False(result.TimedOut, "The child never saw the end of its input.");
        Assert.Equal("[" + string.Concat(pieces) + "]", result.StandardOutput.TrimEnd('\n'));
    }

    /// <summary>
    /// A writer that waits for what to write - a conversation's next line - is told when the child has gone, so a child
    /// that ends on its own is not held up by a writer waiting for a line it will never read, and the run ends with it.
    /// </summary>
    [Fact]
    public async Task RunAsync_TellsAWriterThatWaitsWhenTheChildHasGone()
    {
        var told = false;

        var result = await CreateRunner().RunAsync(
            TestHost.ChildRequest("exit", "3") with
            {
                StandardInput = ChildInput.WrittenBy((_, exited) =>
                {
                    told = exited.WaitHandle.WaitOne(TestBound.Hang.Span);
                }),
                Timeout = TestBound.Hang.Span,
            },
            TestContext.Current.CancellationToken);

        Assert.True(told, "The writer was never told the child had gone.");
        Assert.False(result.TimedOut);
        Assert.Equal(3, result.ExitCode);
    }

    /// <summary>
    /// A writer that fails part way has the input closed though it was to be held open - the child would wait for the
    /// rest, which never comes - and its failure raised once the child has gone, never taken for a child that stopped
    /// reading.
    /// </summary>
    [Fact]
    public async Task RunAsync_ClosesAnInputItsWriterCouldNotFinish_AndRaisesWhyOnceTheChildHasGone()
    {
        using var temp = new TempDirectory();
        var read = temp.Combine("read.txt");

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => CreateRunner().RunAsync(
            TestHost.ChildRequest("stdin-to-file", read) with
            {
                StandardInput = ChildInput.WrittenBy(stream =>
                {
                    stream.Write("request"u8);
                    throw new InvalidOperationException("the writer stopped");
                }),
                HoldStandardInputOpen = true,
                Timeout = TestBound.Hang.Span,
            },
            TestContext.Current.CancellationToken));

        Assert.Equal("the writer stopped", failure.Message);

        // Written only by a child that saw the end of its input, and ended on its own rather than by the budget.
        Assert.Equal("request", await File.ReadAllTextAsync(read, TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// Text is written as UTF-8 a piece at a time, so a character whose two halves fall either side of where one piece
    /// ends and the next begins still reaches the child whole.
    /// </summary>
    [Fact]
    public async Task RunAsync_WritesTextAPieceAtATime_WithACharacterAcrossTwoPiecesWhole()
    {
        var input = new string('a', (16 * 1024) - 1) + "\U0001F600" + new string('b', 40 * 1024);

        var result = await CreateRunner().RunAsync(
            TestHost.ChildRequest("echo-stdin") with { StandardInput = input, Timeout = TestBound.Hang.Span },
            TestContext.Current.CancellationToken);

        Assert.Equal("[" + input + "]", result.StandardOutput.TrimEnd('\n'));
    }

    [Fact]
    public async Task RunAsync_GivesAChildAnInputThatEndsAtOnce_WhenTheRequestHasNone()
    {
        // Never this process's own input: a child reading it would take what was meant for the harness, and on
        // Windows a child inheriting an input this process is reading at that moment can hang as it starts.
        var result = await CreateRunner().RunAsync(
            TestHost.ChildRequest("echo-stdin") with { Timeout = TestBound.Hang.Span },
            TestContext.Current.CancellationToken);

        Assert.False(result.TimedOut, "The child was left reading an input that never ended.");
        Assert.Equal("[]", result.StandardOutput.TrimEnd('\n'));
    }

    [Theory]
    [InlineData(false, "ended")]
    [InlineData(true, "held")]
    public async Task RunAsync_ClosesStandardInputOnceWritten_UnlessAskedToHoldItOpen(bool hold, string expected)
    {
        // A child that watches for the end of its input learns from it that this process has gone, which
        // only means something if the input stays open while this process is still there.
        var result = await CreateRunner().RunAsync(
            // The end that is to come is waited for however late this process closes the input: only what is to stay open is
            // watched for a time.
            TestHost.ChildRequest("read-line-then-watch", hold ? "1500" : "-1") with
            {
                StandardInput = "request\n",
                HoldStandardInputOpen = hold,
                Timeout = TestBound.Hang.Span,
            },
            TestContext.Current.CancellationToken);

        Assert.False(result.TimedOut);
        Assert.Equal(["[request]", expected], Lines(result.StandardOutput));
    }

    /// <summary>
    /// A beat is written on an input held open, a line each time its interval passes, for as long as the child runs, so
    /// that a child counting on it knows this process is still there; an input that is not held open is written none.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RunAsync_WritesABeatOnAnInputHeldOpen_UntilTheChildExits_AndNoneOnOneThatIsNot(bool hold)
    {
        var result = await CreateRunner().RunAsync(
            TestHost.ChildRequest("read-lines-for", ["1500", hold ? "still here" : "request"]) with
            {
                StandardInput = "request\n",
                HoldStandardInputOpen = hold,
                StandardInputBeat = new InputBeat(TimeSpan.FromMilliseconds(100), "still here"),
                Timeout = TestBound.Hang.Span,
            },
            TestContext.Current.CancellationToken);

        var lines = Lines(result.StandardOutput);

        Assert.False(result.TimedOut);
        Assert.Null(result.BeatLost);
        Assert.Equal("[request]", lines[0]);

        if (hold)
        {
            // One to an interval for as long as the child ran, however long a busy machine took to start it: never
            // none, and never more than the intervals that passed.
            Assert.InRange(lines.Count - 1, 1, (int)(result.Duration / TimeSpan.FromMilliseconds(100)) + 1);
            Assert.All(lines.Skip(1), line => Assert.Equal("[still here]", line));
        }
        else
        {
            Assert.Single(lines);
        }
    }

    /// <summary>
    /// Further lines are written on an input held open as they come, each whole and in order, with a beat between them or
    /// with none; and none is written on one that is not held open, which is closed once it is.
    /// </summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task RunAsync_WritesFurtherLinesOnAnInputHeldOpen_AsTheyCome(bool hold, bool beats)
    {
        var written = new ChildLines();

        written.Write("one");
        written.Write("two");

        var result = await CreateRunner().RunAsync(
            // The child goes on until the last of what is to come has: a busy machine may write it after any time given.
            TestHost.ChildRequest("read-lines-for", ["1500", hold ? "three" : "request", .. hold && beats ? ["still here"] : Array.Empty<string>()]) with
            {
                StandardInput = "request\n",
                HoldStandardInputOpen = hold,
                StandardInputBeat = beats ? new InputBeat(TimeSpan.FromMilliseconds(100), "still here") : null,
                StandardInputLines = written,

                // Come as it runs, where those before it were there as it started.
                OnStarted = () => written.Write("three"),
                Timeout = TestBound.Hang.Span,
            },
            TestContext.Current.CancellationToken);

        var lines = Lines(result.StandardOutput);

        Assert.Null(result.BeatLost);
        Assert.Equal(
            hold ? ["[request]", "[one]", "[two]", "[three]"] : ["[request]"],
            lines.Where(line => line != "[still here]"));
        Assert.Equal(hold && beats, lines.Contains("[still here]"));
    }

    /// <summary>
    /// An input held open is closed once its further lines end, after the last of them - its beat with it, however long its
    /// interval - so the child reads its end while it runs: a stop, and nothing after it. A line come once they ended is
    /// written to nobody.
    /// </summary>
    [Fact]
    public async Task AnInputHeldOpen_IsClosedOnceItsLinesEnd_AfterTheLastOfThem()
    {
        var lines = new ChildLines();
        lines.Write("stop");
        lines.End();
        lines.Write("after");
        using var child = new ChildsInput();
        using var writer = new StreamWriter(child);
        using var running = new CancellationTokenSource();

        var lost = await ProcessRunner.WriteInputAsync(
            writer,
            "request\n",
            close: false,
            new InputBeat(TimeSpan.FromHours(1), "still here"),
            lines,
            going: () => false,
            running.Token);

        await running.CancelAsync();

        Assert.Null(lost);
        Assert.True(child.Closed);
        Assert.Equal("request\nstop\n", child.Written);
    }

    /// <summary>
    /// A line whose write the system aborts or denies is lost to a child still running, and said, with why - and the next are
    /// written as they come, after what the input took of the lost one is ended as a line no reader takes for it: the abort
    /// says nothing of the child. To a child ended, or in its exit, none is lost. And an input whose closing the system ends
    /// is closed all the same, the run's answer kept.
    /// </summary>
    [Theory]
    [InlineData("aborted", false, "the system ended the call.", "request\none\ntw \nthree\n")]
    [InlineData("denied", false, "Access to the path is denied.", "request\none\ntw \nthree\n")]
    [InlineData("aborted", true, null, "request\none\ntw")]
    public async Task ALineTheSystemEndsTheWriteOf_IsSaidLostToAChildStillRunning_AndTheNextGoOn(string how, bool going, string? said, string written)
    {
        var lines = new ChildLines();
        lines.Write("one");
        lines.Write("two");
        lines.Write("three");
        lines.End();
        using var child = new RaisingStream(write: n => n == 3 ? RaisingStream.Raised(how) : null) { TakenOfARaised = 2, Closing = RaisingStream.Raised(how) };
        var writer = new StreamWriter(child);

        var lost = await ProcessRunner.WriteInputAsync(writer, "request\n", close: false, beat: null, lines, () => going, TestContext.Current.CancellationToken);

        Assert.Equal(said is null ? null : new BeatLoss(said, Ended: false), lost);
        Assert.Equal(written, child.Written);
        Assert.Equal(!going, child.Closed);
    }

    /// <summary>
    /// The first line lost is the one said, whatever ends the input after: here the child then stops taking its input, which
    /// is said with it.
    /// </summary>
    [Fact]
    public async Task TheFirstLineLost_IsTheOneSaid_WhateverEndsTheInputAfter()
    {
        var lines = new ChildLines();
        lines.Write("one");
        lines.Write("two");
        using var child = new RaisingStream(write: n => n switch { 2 => RaisingStream.Raised("aborted"), 3 => RaisingStream.Raised("failed"), _ => null });
        var writer = new StreamWriter(child);

        var lost = await ProcessRunner.WriteInputAsync(writer, "request\n", close: false, beat: null, lines, () => false, TestContext.Current.CancellationToken);

        Assert.Equal(new BeatLoss("the system ended the call.", Ended: true), lost);
        Assert.Equal("request\n", child.Written);
        Assert.True(child.Closed);
    }

    /// <summary>
    /// A line lost to a child that then runs to its own end is said all the same, the wait for a line more ended with the
    /// child: its input took the next ones, so nothing says it had stopped taking any.
    /// </summary>
    [Fact]
    public async Task ALineLost_IsSaidOfAChildThatRanToItsEnd()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var exited = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var child = new RaisingStream(write: n => n == 2 ? RaisingStream.Raised("aborted") : null);
        var lines = new ChildLines();
        lines.Write("one");
        lines.Write("two");
        var asked = 0;

        // Asked whether the child is going as the first line is lost; the child ends once the second has been taken.
        var writing = ProcessRunner.WriteInputAsync(new StreamWriter(child), "request\n", close: false, beat: null, lines, () => asked++ > 0, exited.Token);
        await child.Takes("request\n \ntwo\n").WaitAsync(cancellationToken);
        await exited.CancelAsync();

        Assert.Equal(new BeatLoss("the system ended the call.", Ended: false), await writing);
        Assert.Equal(1, asked);
    }

    /// <summary>
    /// An input the system's abort, or a denial, cut short is closed and raised once the child has gone, where the child was
    /// still running: it was given less than it was to be. A child already ended, or in its exit, keeps its result, as one
    /// that ceased to read does whatever it was doing.
    /// </summary>
    [Theory]
    [InlineData("aborted", false, true)]
    [InlineData("denied", false, true)]
    [InlineData("aborted", true, false)]
    [InlineData("denied", true, false)]
    [InlineData("failed", false, false)]
    public async Task AnInputTheSystemCutsShort_IsRaisedOfAChildStillRunning_AndAnEndedOnesResultIsKept(string how, bool going, bool raises)
    {
        var raised = RaisingStream.Raised(how);
        using var child = new RaisingStream(write: _ => raised);
        var writer = new StreamWriter(child);

        var met = await Record.ExceptionAsync(async () => Assert.Null(await ProcessRunner.WriteInputAsync(
            writer, "request\n", close: false, beat: null, lines: null, () => going, TestContext.Current.CancellationToken)));

        Assert.Same(raises ? raised : null, met);
        Assert.True(child.Closed);
    }

    /// <summary>
    /// A beat stops when the child has gone, however long its interval: a run is never held for a beat still to be
    /// written, and a child that exited took no beat that was lost.
    /// </summary>
    [Fact]
    public async Task RunAsync_StopsBeating_OnceTheChildHasGone_HoweverLongTheBeatsInterval()
    {
        var result = await CreateRunner().RunAsync(
            TestHost.ChildRequest("sleep", "200") with
            {
                StandardInput = "request\n",
                HoldStandardInputOpen = true,
                StandardInputBeat = new InputBeat(TimeSpan.FromMinutes(10), "still here"),
                Timeout = TestBound.Hang.Span,
            },
            TestContext.Current.CancellationToken);

        Assert.False(result.TimedOut);
        Assert.Equal(0, result.ExitCode);
        Assert.Null(result.BeatLost);
    }

    /// <summary>
    /// A beat that can no longer be written to a child still running is said, with why, and the input is closed: the
    /// child - a carrier to another machine - has stopped hearing this process and goes on, and whatever counts on the
    /// beat at its far end will give this process up. Passed over, as the child ceasing to read its input always was,
    /// that left whoever started it with a run stopped for a machine that had gone, and nothing here to say why.
    /// However soon the child ends after: the system is asked, as the beat fails, whether the child is in its exit - a
    /// child that ends as soon as that was asked, long before the two seconds once given to be "found exiting", stopped
    /// hearing this process all the same. The child goes on until it was asked, so no row hangs on how soon a beat comes. A child that takes its input with it as it exits has lost no beat
    /// (<see cref="RunAsync_WritesABeatOnAnInputHeldOpen_UntilTheChildExits_AndNoneOnOneThatIsNot"/>).
    /// </summary>
    [Theory]
    [InlineData("4000")]
    [InlineData("0")]
    public async Task RunAsync_SaysABeatWasLost_WhereAChildStillRunningStoppedTakingIt(string runsFor)
    {
        // A child that takes its request, closes its own end of its input and goes on: this build's own on Windows, and
        // a shell elsewhere, where the runtime keeps a second descriptor of its input that closing the first does not
        // close. It takes the request first because one it closed its input on is the child ceasing to read, not a beat.
        using var temp = new TempDirectory();
        var asked = temp.Combine("asked");
        var seconds = (int.Parse(runsFor, CultureInfo.InvariantCulture) / 1000.0).ToString("0.###", CultureInfo.InvariantCulture);
        var child = OperatingSystem.IsWindows()
            ? TestHost.ChildRequest("close-input-then-sleep", runsFor, asked)
            : new ProcessRequest { FileName = "sh", Arguments = ["-c", $"read request; exec <&-; while [ ! -e \"$1\" ]; do sleep 0.02; done; sleep {seconds}", "sh", asked] };
        var runner = new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create())
        {
            Going = process =>
            {
                var going = ProcessGoing.IsGoing(process);
                File.WriteAllText(asked, string.Empty);
                return going;
            },
        };

        var result = await runner.RunAsync(
            child with
            {
                StandardInput = "request\n",
                HoldStandardInputOpen = true,
                StandardInputBeat = new InputBeat(TimeSpan.FromMilliseconds(100), "still here"),
                Timeout = TimeSpan.FromMinutes(5),
            },
            TestContext.Current.CancellationToken);

        Assert.False(result.TimedOut);
        Assert.Equal(0, result.ExitCode);
        Assert.False(string.IsNullOrWhiteSpace(result.BeatLost?.Why), "a child that closed its input and ran on was said to have lost no beat");
        Assert.True(result.BeatLost!.Ended, "a child that closed its input and ran on was said to have lost one beat alone");
    }

    /// <summary>
    /// A child is going once the system marks it as in its exit or it has ended, and not while it runs: what tells a
    /// child whose input closed with its exit from one that closed it and runs on, asked the moment the beat fails
    /// rather than waited on for a guess at how long an exit takes.
    /// </summary>
    [Fact]
    public async Task AChild_IsGoingOnceItHasEnded_AndNotWhileItRuns()
    {
        using var process = Process.Start(TestHost.StartOf(TestHost.ChildRequest("sleep", "300000")))!;

        try
        {
            Assert.False(ProcessGoing.IsGoing(process), "a child sleeping was said to be going");
        }
        finally
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        }

        Assert.True(ProcessGoing.IsGoing(process), "a child that has ended was not said to be going");
    }

    /// <summary>
    /// A thread's <c>stat</c> line says it is exiting where it is a zombie or dead, or its flags hold <c>PF_EXITING</c>,
    /// read after the last parenthesis of its name - which may hold spaces and parentheses of its own - and not otherwise.
    /// </summary>
    [Theory]
    [InlineData("41 (sleep) S 40 41 41 0 -1 4194304 120 0 0 0", false)]
    [InlineData("41 (sleep) S 40 41 41 0 -1 4194308 120 0 0 0", true)]
    [InlineData("41 (a (b) c) R 40 41 41 0 -1 4194304 120 0 0 0", false)]
    [InlineData("41 (a (b) c) Z 40 41 41 0 -1 4194304 120 0 0 0", true)]
    [InlineData("41 (x) X 40 41 41 0 -1 0 1 0 0 0", true)]
    public void AThreadsStatLine_SaysWhetherItIsExiting(string stat, bool exiting)
        => Assert.Equal(exiting, ProcessGoing.ThreadExiting(stat));

    /// <summary>
    /// A thread's <c>stat</c> line says it has ended only where it is a zombie or dead - never where its flags say only
    /// that it is exiting, its process's files maybe still open, which is what a stop's wait for what it ended waits out -
    /// read after the last parenthesis of its name.
    /// </summary>
    [Theory]
    [InlineData("41 (sleep) S 40 41 41 0 -1 4194304 120 0 0 0", false)]
    [InlineData("41 (sleep) S 40 41 41 0 -1 4194308 120 0 0 0", false)]
    [InlineData("41 (a (b) c) Z 40 41 41 0 -1 4194304 120 0 0 0", true)]
    [InlineData("41 (x) X 40 41 41 0 -1 0 1 0 0 0", true)]
    public void AThreadsStatLine_SaysWhetherItHasEnded(string stat, bool ended)
        => Assert.Equal(ended, ProcessGoing.ThreadEnded(stat));

    /// <summary>
    /// A process a stop ended that is a zombie nobody reaps - its parent alive and never asking - has gone, as a stop's wait
    /// asks it, on Linux and macOS: its descriptors are closed, so it holds nothing the wait waits out, and a wait held for
    /// it would never end. It is still the very process kept, its start read as it was - read past its last reference, as
    /// macOS reads one still in its exit, which nothing can take a reference to either; this test process, its parent,
    /// never reaps it until the end - and that live parent has not gone.
    /// </summary>
    [Fact]
    public async Task AZombieNobodyReaps_HasGone_AsAStopsWaitAsksIt()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows keeps no zombie: a process's handle is signalled once it has run down.");

        var identity = new DssHarness.Core.Execution.ProcessIdentity(new HostPlatform());
        var zombie = Unreaped.Spawn("/bin/sh", group: null, "sh", "-c", "exit 0");

        try
        {
            var stamp = identity.StampOf(zombie);

            Assert.NotNull(stamp);

            using var kept = new KeptProcess(zombie, stamp);
            using var parent = new KeptProcess(Environment.ProcessId, identity.Current!);
            await TestWaits.UntilAsync(() => ProcessEnds.Machine.Gone(kept), TestContext.Current.CancellationToken, seen: () => $"the zombie {zombie} was never taken for gone");

            Assert.True(identity.IsSame(zombie, stamp), $"pid {zombie} was reaped, so it was never a zombie nobody reaps");
            Assert.False(ProcessEnds.Machine.Gone(parent), "a live process was taken for gone");
        }
        finally
        {
            Unreaped.Reap(zombie);
        }
    }

    /// <summary>
    /// A start that fails as a program being written does is made again until it succeeds, where the system refuses to
    /// start one held so: a process forked while the program was written holds it for a moment, and a program written
    /// and closed a line earlier then failed to start.
    /// </summary>
    [Fact]
    public async Task AStartThatFailsAsAProgramBeingWrittenDoes_IsMadeAgain_UntilItSucceeds()
    {
        var tries = 0;

        await ProcessRunner.StartAsync(
            () =>
            {
                if (++tries < 3)
                {
                    throw new System.ComponentModel.Win32Exception(ProcessRunner.TextFileBusy);
                }
            },
            busyPasses: true,
            TestContext.Current.CancellationToken);

        Assert.Equal(3, tries);
    }

    /// <summary>
    /// A start the system refuses as a program being written is made again for as long as the system says so - here past
    /// the two seconds it was once given before the start failed - and then starts.
    /// </summary>
    [Fact]
    public async Task ETxtBusy_IsRetriedWhileTheOsSaysIt()
    {
        var busyFor = Stopwatch.StartNew();
        var tries = 0;

        await ProcessRunner.StartAsync(
            () =>
            {
                tries++;

                if (busyFor.Elapsed < TimeSpan.FromSeconds(3))
                {
                    throw new System.ComponentModel.Win32Exception(ProcessRunner.TextFileBusy);
                }
            },
            busyPasses: true,
            TestContext.Current.CancellationToken);

        Assert.True(busyFor.Elapsed >= TimeSpan.FromSeconds(3), $"the start succeeded after {busyFor.Elapsed}, before the system stopped saying busy");
        Assert.InRange(tries, 2, int.MaxValue);
    }

    /// <summary>
    /// Any other failure is the start's own at once, as is a busy one where the system gives the number another meaning;
    /// and the waiting between two tries stops when the run is cancelled.
    /// </summary>
    [Fact]
    public async Task AStartFailingAnotherWay_IsItsOwnFailure_AndTheWaitsEndWithTheRun()
    {
        var token = TestContext.Current.CancellationToken;
        var tries = 0;

        void Busy()
        {
            tries++;
            throw new System.ComponentModel.Win32Exception(ProcessRunner.TextFileBusy);
        }

        await Assert.ThrowsAsync<System.ComponentModel.Win32Exception>(
            () => ProcessRunner.StartAsync(Busy, busyPasses: false, token));
        Assert.Equal(1, tries);

        tries = 0;
        await Assert.ThrowsAsync<System.ComponentModel.Win32Exception>(
            () => ProcessRunner.StartAsync(
                () =>
                {
                    tries++;
                    throw new System.ComponentModel.Win32Exception(2);
                },
                busyPasses: true,
                token));
        Assert.Equal(1, tries);

        using var cancelled = new CancellationTokenSource();
        tries = 0;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => ProcessRunner.StartAsync(
                () =>
                {
                    cancelled.Cancel();
                    Busy();
                },
                busyPasses: true,
                cancelled.Token));
        Assert.Equal(1, tries);
    }

    /// <summary>
    /// On a system that starts no program held open for writing, one still held is started once it is let go, by the
    /// runner itself: the whole of it, with a real program and a real hold.
    /// </summary>
    [Fact]
    public async Task RunAsync_StartsAProgramStillHeldForWriting_OnceItIsLetGo()
    {
        if (!OperatingSystem.IsLinux())
        {
            Assert.Skip("Only Linux refuses to start a program something holds open for writing.");
        }

        using var temp = new TempDirectory();
        var program = TestHost.StartableProgram(temp.Path, "held");
        Task<ProcessResult> running;

        using (new FileStream(program, FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
        {
            running = CreateRunner().RunAsync(
                new ProcessRequest { FileName = program, Timeout = TestBound.Hang.Span },
                TestContext.Current.CancellationToken);

            await Task.WhenAny(running, Task.Delay(300, TestContext.Current.CancellationToken));
        }

        // Started while it was held, on a kernel that refuses none: there is then nothing here to see.
        Assert.Equal(0, (await running).ExitCode);
    }

    [Fact]
    public async Task RunAsync_ReportsAMissingExecutable_AsNotFound()
    {
        await Assert.ThrowsAsync<ExecutableNotFoundException>(() => CreateRunner().RunAsync(
            new ProcessRequest { FileName = "definitely-not-a-real-tool-xyzzy" },
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RunAsync_ReportsAFileThatIsNotAProgram_AsUnableToStart_RatherThanAsMissing()
    {
        using var temp = new TempDirectory();
        var file = temp.WriteFile(OperatingSystem.IsWindows() ? "not-a-program.exe" : "not-a-program", "plain text\n");
        MakeExecutable(file);

        // Exactly this type: "not found" would send the reader after a file that is there.
        var exception = await Assert.ThrowsAsync<ProgramStartException>(() => CreateRunner().RunAsync(
            new ProcessRequest { FileName = file },
            TestContext.Current.CancellationToken));

        Assert.Contains("could not be started", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task RunAsync_ReportsAScriptWhoseInterpreterIsMissing_AsUnableToStart_OnLinuxAndMacOs()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows starts no script through the line naming its interpreter.");

        using var temp = new TempDirectory();
        var script = temp.WriteFile("script", "#!/definitely/not/an/interpreter\n");
        MakeExecutable(script);

        // Exactly this type, never the not-found one: the script is there, and "not found" would send the
        // reader after a file that is.
        var exception = await Assert.ThrowsAsync<ProgramStartException>(() => CreateRunner().RunAsync(
            new ProcessRequest { FileName = script },
            TestContext.Current.CancellationToken));

        // Which error a system gives for an interpreter that is not there is its own to choose, and they do
        // not all choose alike: most report the file missing, with the same error as for a missing program,
        // and that reading is explained rather than passed on as it stands, because the script itself is
        // there; one that reports anything else has its own words passed on. Either way the script is named
        // and said not to have started, and a failure here says what the system reported, since only the
        // system can say why it chose it.
        const int fileMissing = 2;
        var reported = (exception.InnerException as Win32Exception)?.NativeErrorCode;

        Assert.Contains(script, exception.Message, StringComparison.Ordinal);
        Assert.True(
            exception.Message.Contains(
                reported == fileMissing ? "interpreter or loader" : "could not be started: ",
                StringComparison.Ordinal),
            $"The system reported error {reported}, and the script's failure reads: {exception.Message}");
    }

    [Fact]
    public async Task RunAsync_NeverStartsAProgram_FromBesideTheRunningExecutable()
    {
        // Left to the runtime, a name is looked for beside the running executable, and then in the current
        // directory, before PATH. This test's own executable is beside it and on no PATH, so a runner that
        // looked there would start it. The current directory is not changed to exercise that lookup too:
        // every test in the run shares it.
        var name = Path.GetFileNameWithoutExtension(Environment.ProcessPath) ?? string.Empty;
        Assert.SkipWhen(name.Length == 0 || CreateRunner().Locate(name).Path is not null, $"'{name}' is on PATH in this run.");

        await Assert.ThrowsAsync<ExecutableNotFoundException>(() => CreateRunner().RunAsync(
            new ProcessRequest { FileName = name, Arguments = ["--help"], Timeout = TestBound.Hang.Span },
            TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// A name is one variable whatever case it is spelled in, as the configuration's rule says. On
    /// Linux and macOS, where the system tells spellings apart, a request that sets 'Path' sets the
    /// PATH this machine already has, rather than a second variable beside it that no program reads.
    /// </summary>
    [Fact]
    public async Task ANameSpelledInAnotherCase_SetsTheVariableThisMachineAlreadyHas()
    {
        // Ahead of the PATH this process has, so the child can still be started by name.
        var configured = Path.Combine(Path.GetTempPath(), "dh-configured-bin") + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
        var child = TestHost.ChildRequest("print-env", "PATH");
        var request = child with
        {
            Environment = new Dictionary<string, string?>(child.Environment, StringComparer.Ordinal) { ["Path"] = configured },
        };

        var result = await CreateRunner().RunAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(configured, result.StandardOutput.Trim());
    }

    /// <summary>
    /// A value reaches every spelling of its name this machine has, and the one written: on Linux
    /// and macOS programs differ in which they read - curl reads http_proxy, others HTTP_PROXY - so
    /// folded into one, the other lost it. A name removed is removed in every spelling.
    /// </summary>
    [Fact]
    public async Task AValue_ReachesEverySpellingOfItsName_AndARemovedNameGoesFromAll()
    {
        var inherited = "RH_SPELLING_" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var written = inherited.ToLowerInvariant();

        Environment.SetEnvironmentVariable(inherited, "inherited");

        try
        {
            async Task<string> SeenAs(string name, string? value)
            {
                var child = TestHost.ChildRequest("print-env", name);
                var request = child with
                {
                    Environment = new Dictionary<string, string?>(child.Environment, StringComparer.Ordinal) { [written] = value },
                };

                return (await CreateRunner().RunAsync(request, TestContext.Current.CancellationToken)).StandardOutput.Trim();
            }

            Assert.Equal("configured", await SeenAs(inherited, "configured"));
            Assert.Equal("configured", await SeenAs(written, "configured"));
            Assert.Equal("<unset>", await SeenAs(inherited, null));
        }
        finally
        {
            Environment.SetEnvironmentVariable(inherited, null);
        }
    }

    /// <summary>
    /// A value given as Path to a process started without the PATH it would inherit reaches PATH, as every program spells
    /// it: on Linux and macOS, which tell the two apart, none is left to take it ignoring case, and written as Path alone no
    /// program finds it; on Windows they are one.
    /// </summary>
    [Fact]
    public void APathGivenAProcessStartedWithoutPath_ReachesPath_AsEveryProgramSpellsIt()
    {
        var sees = ProcessRunner.Sees(new Dictionary<string, string?>(StringComparer.Ordinal) { ["PATH"] = null, ["Path"] = "/opt/arm/bin" });

        Assert.Equal("/opt/arm/bin", sees.TryGetValue("PATH", out var path) ? path : "<unset>");
    }

    [Fact]
    public async Task RunAsync_ReportsAMissingWorkingDirectory_AsThat_RatherThanAsAMissingExecutable()
    {
        // On Linux and macOS the operating system reports both with the same error number.
        using var temp = new TempDirectory();
        var missing = temp.Combine("gone");

        // The program could not start, which every reader names: a leg already running fails, and
        // a command ends as one whose program never ran - and never as a missing executable.
        var exception = await Assert.ThrowsAsync<ProgramStartException>(() => CreateRunner().RunAsync(
            TestHost.ChildRequest("exit", "0") with { WorkingDirectory = missing },
            TestContext.Current.CancellationToken));

        Assert.Contains(missing, exception.Message, StringComparison.Ordinal);
        Assert.Contains("working directory", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A start that fails as a file missing once its working directory is gone - one a deletion took away after the look
    /// before the start, which Linux and macOS fail with the error a missing program gives - is said as the working
    /// directory gone, in the words the look before the start says it in, never as an interpreter or loader the program
    /// needs being missing. With the directory there, the same failure is still the program's.
    /// </summary>
    /// <param name="windows">Whether the failure is read as Windows reads it.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AStartFailingAsAFileMissing_OnceItsWorkingDirectoryIsGone_IsSaidAsTheDirectoryGone(bool windows)
    {
        using var temp = new TempDirectory();
        var gone = temp.Combine("gone");
        var program = Environment.ProcessPath!;
        const string Requested = "git";

        var failed = ProcessRunner.StartFailure(Requested, program, new Win32Exception(2), gone, windows);
        var there = ProcessRunner.StartFailure(Requested, program, new Win32Exception(2), temp.Path, windows);

        Assert.IsNotType<ExecutableNotFoundException>(failed);
        Assert.Equal(Requested, failed.FileName);
        Assert.Equal($"'{Requested}' could not be started: the working directory '{gone}' does not exist.", failed.Message);
        Assert.Equal(
            $"'{program}' exists but could not be started: the system reports a file missing, which happens when the interpreter or loader it needs is missing.",
            there.Message);
    }

    [Fact]
    public void Locate_FindsGit()
    {
        // git is a hard prerequisite of the harness, so its absence would be a
        // meaningful failure rather than a flaky test.
        Assert.NotNull(CreateRunner().Locate("git").Path);
    }

    [Fact]
    public void Locate_FindsNothing_ForAnUnknownCommand()
    {
        Assert.Null(CreateRunner().Locate("definitely-not-a-real-tool-xyzzy").Path);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Locate_RequiresAnExecuteBit_OnLinuxAndMacOs()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no execute bit; the extension decides.");

        using var temp = new TempDirectory();
        var tool = temp.WriteFile("tool", "#!/bin/sh\n");

        File.SetUnixFileMode(tool, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        Assert.Null(CreateRunner().Locate(tool).Path);

        File.SetUnixFileMode(tool, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var found = CreateRunner().Locate(tool).Path;

        Assert.NotNull(found);
        PathAssert.Same(tool, found);
    }

    [Fact]
    public void Locate_OnWindows_FindsOnlyTheProgramThatWouldStart()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows decides by extension what a name starts.");

        using var temp = new TempDirectory();
        temp.WriteFile("tool.cmd", "@echo off\r\n");

        // Starting "tool" never runs tool.cmd: Windows adds .exe to a name without an extension, and
        // nothing else.
        Assert.Null(CreateRunner().Locate(temp.Combine("tool")).Path);

        var program = temp.WriteFile("tool.exe", string.Empty);
        var found = CreateRunner().Locate(temp.Combine("tool")).Path;

        Assert.NotNull(found);
        PathAssert.Same(program, found);
    }

    [Fact]
    public void ProgramOnPath_TakesTheFirstPathDirectoryThatHasTheProgram()
    {
        var first = Path.Combine(TestHost.TemporaryRoot, "first");
        var second = Path.Combine(TestHost.TemporaryRoot, "second");
        var third = Path.Combine(TestHost.TemporaryRoot, "third");
        string[] present = [Path.Combine(second, "tool"), Path.Combine(third, "tool")];

        var found = ProcessRunner.ProgramOnPath(
            ["tool"],
            string.Join(Path.PathSeparator, first, second, third),
            windows: false,
            path => present.Contains(path),
            startsIn: null);

        Assert.Equal(Path.Combine(second, "tool"), found);
    }

    [Fact]
    public void ProgramOnPath_NeverLooksInTheCurrentDirectory_OrBesideTheRunningExecutable()
    {
        // Both are where the runtime would look before PATH; the current directory is usually the
        // repository, so a file committed there under a tool's name would run instead of the tool.
        string[] present = [Path.Combine(Environment.CurrentDirectory, "tool"), Path.Combine(AppContext.BaseDirectory, "tool")];

        Assert.Null(ProcessRunner.ProgramOnPath(["tool"], Path.Combine(TestHost.TemporaryRoot, "bin"), windows: false, path => present.Contains(path), startsIn: null));
        Assert.Null(ProcessRunner.ProgramOnPath(["tool"], pathVariable: null, windows: false, path => present.Contains(path), startsIn: null));
    }

    /// <summary>
    /// A PATH entry that is no whole path - an empty one, which Linux and macOS read as the current directory and Windows
    /// passes by, and a relative one - is read from the directory the program found starts in, and passed by where that is
    /// not known, never read from where this process stands; an unset PATH lists none. Red where either is read from this
    /// process's directory, or an unset PATH as an empty one (ProcessRunner.ProgramsOnPath, ProgramInDirectory).
    /// </summary>
    [Fact]
    public void APathEntryThatIsNoWholePath_IsReadFromWhereTheProgramStarts()
    {
        var start = Path.Combine(TestHost.TemporaryRoot, "start");
        string[] present = [Path.Combine(start, "tool"), Path.Combine(start, "bin", "tool"), Path.Combine(Environment.CurrentDirectory, "tool"), Path.Combine(Environment.CurrentDirectory, "bin", "tool")];

        Assert.Equal(OperatingSystem.IsWindows() ? null : Path.Combine(start, "tool"), ProcessRunner.ProgramOnPath(["tool"], string.Empty, windows: false, path => present.Contains(path), () => start));
        Assert.Equal(Path.Combine(start, "bin", "tool"), ProcessRunner.ProgramOnPath(["tool"], "bin", windows: false, path => present.Contains(path), () => start));
        Assert.Null(ProcessRunner.ProgramOnPath(["tool"], pathVariable: null, windows: false, path => present.Contains(path), () => start));
        Assert.Null(ProcessRunner.ProgramOnPath(["tool"], string.Empty, windows: false, path => present.Contains(path), startsIn: null));
        Assert.Null(ProcessRunner.ProgramOnPath(["tool"], "bin", windows: false, path => present.Contains(path), startsIn: null));
    }

    /// <summary>
    /// A program the runner starts by its name on a PATH entry that is no whole path is looked for where the child starts -
    /// its working directory - as the child's own lookups read that entry. Red where the runner reads the entry from this
    /// process's directory, or passes it by (ProcessRunner.RunAsync, ResolveProgram).
    /// </summary>
    [Fact]
    public async Task RunAsync_LooksForAProgramOnARelativePathEntry_WhereTheChildStarts()
    {
        using var temp = new TempDirectory();
        var program = temp.WriteProgram(Path.Combine("start", "bin"), "dh-relative-entry-tool");
        var request = new ProcessRequest
        {
            FileName = "dh-relative-entry-tool",
            WorkingDirectory = temp.Combine("start"),
            Environment = new Dictionary<string, string?>(StringComparer.Ordinal) { [ProcessRunner.PathVariable] = "bin" },
        };

        if (OperatingSystem.IsWindows())
        {
            // The file found there is no program for this machine: started, and said so, naming it - never not found.
            var failed = await Assert.ThrowsAsync<ProgramStartException>(() => CreateRunner().RunAsync(request, TestContext.Current.CancellationToken));

            Assert.Contains($"'{program}'", failed.Message, StringComparison.Ordinal);
            return;
        }

        Assert.Equal(0, (await CreateRunner().RunAsync(request, TestContext.Current.CancellationToken)).ExitCode);
    }

    /// <summary>
    /// The file Windows starts for a name is the one Windows reaches by it - its trailing dots and spaces gone - with .exe
    /// added where it has no extension: cmake.exe. is cmake.exe, as the allow-list reads the step that names it, never
    /// cmake.exe..exe; of a path, the program's own name alone is read so, each directory before it as written, and a path
    /// behind \\?\ or \??\ (by backslashes), which Windows reads as written, is taken whole as it is - never a drive after
    /// the prefix read as a stream's suffix (\\?\C\...), nor a directory's trailing space dropped. Red where the name is
    /// read as written, or a whole path is read segment by segment (ProcessRunner.WithWindowsExtension,
    /// PlatformPaths.IsWindowsVerbatim).
    /// </summary>
    [Theory]
    [InlineData("cmake", "cmake.exe")]
    [InlineData("cmake.exe.", "cmake.exe")]
    [InlineData("cmake.exe. ", "cmake.exe")]
    [InlineData("cmake.", "cmake.exe")]
    [InlineData("tool.cmd", "tool.cmd")]
    [InlineData(@"C:\tools \cmake.exe", @"C:\tools \cmake.exe")]
    [InlineData(@"C:\tools.\cmake.exe. ", @"C:\tools.\cmake.exe")]
    [InlineData(@"C:\tools\cmake", @"C:\tools\cmake.exe")]
    [InlineData(@"C:\tools.d\cmake", @"C:\tools.d\cmake.exe")]
    [InlineData(@"\\?\C:\tools\cmake.exe", @"\\?\C:\tools\cmake.exe")]
    [InlineData(@"\\?\C:\tools\cmake", @"\\?\C:\tools\cmake.exe")]
    [InlineData(@"\\?\C:\tools\cmake.exe ", @"\\?\C:\tools\cmake.exe ")]
    [InlineData(@"\??\C:\tools\cmake.exe ", @"\??\C:\tools\cmake.exe ")]
    [InlineData("//?/C:/tools/cmake.exe ", "//?/C:/tools/cmake.exe")]
    [InlineData(@"\\.\C:\tools\cmake.exe ", @"\\.\C:\tools\cmake.exe")]
    public void AWindowsName_IsTheFileWindowsReachesByIt(string name, string file)
        => Assert.Equal(file, ProcessRunner.WithWindowsExtension(name));

    /// <summary>
    /// A look for whether a program is there at all, whose start is not known, passes by a PATH entry that is no whole path:
    /// a program found in none of the others is not established, each such entry said once in the PATH's order, and missing
    /// only where the PATH lists none - never read from where this process stands, where every file outside the test's own
    /// directory would start - saying what to do: make each a whole path or remove it. Red where such a program is said
    /// missing or found there, or the reason says nothing to do (ProcessRunner.Located, PassedBy).
    /// </summary>
    [Fact]
    public void AProgramALookCannotPlace_IsNotEstablished_AndMissingOnlyWhereThePathIsWhole()
    {
        using var temp = new TempDirectory();
        var empty = Path.Combine(temp.Path, "empty");
        Func<string, bool> anyOutside = file => !file.StartsWith(temp.Path, StringComparison.Ordinal);

        var whole = ProcessRunner.Located("tool", ["tool"], empty, windows: false, anyOutside);
        var passed = ProcessRunner.Located("tool", ["tool"], string.Join(Path.PathSeparator, "bin", empty, "bin", "lib"), windows: false, anyOutside);

        Assert.Equal(new DssHarness.Core.Hosts.ProgramLocation("tool", DssHarness.Core.Hosts.ProgramFound.Nowhere), whole);
        Assert.Equal(
            new DssHarness.Core.Hosts.ProgramLocation(
                "tool",
                DssHarness.Core.Hosts.ProgramFound.Unreadable,
                Reason: "the PATH's entries 'bin', 'lib' are no whole path, which a command reads from the directory it starts in, not known here: "
                    + "make each a whole path or remove it from the PATH"),
            passed);
    }

    /// <summary>
    /// A look given where the child starts reads a PATH entry that is no whole path from there, as that child's start does: a
    /// copy there, ahead of a whole entry's, is the one found - the file that start would start, which a look not given it
    /// passes by for the whole entry's copy - and a program in none is missing, no entry passed by. Red where such an entry
    /// is passed by although where the child starts is given (ProcessRunner.Located, PassedBy; Locate given where the child
    /// starts).
    /// </summary>
    [Fact]
    public void ALookGivenWhereTheChildStarts_FindsTheFileItsStartWould()
    {
        using var temp = new TempDirectory();
        var repository = Path.Combine(temp.Path, "repo");
        var whole = Path.Combine(temp.Path, "usr");
        var path = string.Join(Path.PathSeparator, Path.Combine("tools", "openssh"), whole);
        var ahead = Path.Combine(repository, "tools", "openssh", "ssh");
        var behind = Path.Combine(whole, "ssh");
        Func<string, bool> held = file => file == ahead || file == behind;

        var started = ProcessRunner.Located("ssh", ["ssh"], path, windows: false, held, () => repository);
        var looked = ProcessRunner.Located("ssh", ["ssh"], path, windows: false, held);
        var none = ProcessRunner.Located("scp", ["scp"], path, windows: false, held, () => repository);

        Assert.Equal(
            [
                new DssHarness.Core.Hosts.ProgramLocation("ssh", DssHarness.Core.Hosts.ProgramFound.OnPath, ahead),
                new DssHarness.Core.Hosts.ProgramLocation("ssh", DssHarness.Core.Hosts.ProgramFound.OnPath, behind),
                new DssHarness.Core.Hosts.ProgramLocation("scp", DssHarness.Core.Hosts.ProgramFound.Nowhere),
            ],
            [started, looked, none]);
    }

    /// <summary>
    /// A child given no working directory starts where this process stands, which the runner reads only where an entry of
    /// its PATH that is no whole path needs it: a program on a whole entry is started while this process's directory is
    /// gone, one on an entry that is no whole path is read from this process's directory, and - that directory gone - such an
    /// entry is passed by, the program not found there. Red where the directory is read for every start, which fails one
    /// that needs none as a defect, or a gone directory fails the walk (ProcessRunner.RunAsync, ThisDirectory,
    /// WholeDirectories).
    /// </summary>
    [Fact]
    public async Task AChildGivenNoWorkingDirectory_ReadsThisProcesssDirectory_OnlyWhereAPathEntryNeedsIt()
    {
        using var temp = new TempDirectory();
        var program = temp.WriteProgram("bin", "dh-no-directory-tool");
        var gone = new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create()) { Context = new UnreadableProcessContext() };
        var here = new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create()) { Context = new FixedProcessContext { Fixed = temp.Path } };

        await Started(gone, temp.Combine("bin"));
        await Started(here, "bin");

        var missing = await Assert.ThrowsAsync<ExecutableNotFoundException>(() => gone.RunAsync(Request("bin"), TestContext.Current.CancellationToken));

        Assert.Equal("dh-no-directory-tool", missing.FileName);

        // Started from the PATH given: on Windows the file found there is no program for this machine, said so naming it.
        async Task Started(ProcessRunner runner, string path)
        {
            if (OperatingSystem.IsWindows())
            {
                var failed = await Assert.ThrowsAsync<ProgramStartException>(() => runner.RunAsync(Request(path), TestContext.Current.CancellationToken));

                Assert.Contains($"'{program}'", failed.Message, StringComparison.Ordinal);
                return;
            }

            Assert.Equal(0, (await runner.RunAsync(Request(path), TestContext.Current.CancellationToken)).ExitCode);
        }

        static ProcessRequest Request(string path) => new()
        {
            FileName = "dh-no-directory-tool",
            Environment = new Dictionary<string, string?>(StringComparer.Ordinal) { [ProcessRunner.PathVariable] = path },
        };
    }

    [Theory]
    [InlineData("tool", "tool.exe")]
    [InlineData("tool.exe", "tool.exe")]
    [InlineData("tool.cmd", "tool.cmd")]
    public void ProgramOnPath_OnWindows_AddsOnlyExe_ToANameWithoutAnExtension(string name, string expected)
    {
        var directory = Path.Combine(TestHost.TemporaryRoot, "bin");
        string[] present = [Path.Combine(directory, "tool.bat"), Path.Combine(directory, "tool.cmd"), Path.Combine(directory, "tool.exe")];

        Assert.Equal(Path.Combine(directory, expected), ProcessRunner.ProgramOnPath([name], directory, windows: true, path => present.Contains(path), startsIn: null));
    }

    [Fact]
    public void ProgramOnPath_OnWindows_NeverFindsABatchFile_ForABareName()
    {
        // cmd.exe parses a batch file's arguments a second time, so arguments passed one by one would not
        // arrive as they were passed.
        var directory = Path.Combine(TestHost.TemporaryRoot, "bin");
        string[] present = [Path.Combine(directory, "tool.bat"), Path.Combine(directory, "tool.cmd")];

        Assert.Null(ProcessRunner.ProgramOnPath(["tool"], directory, windows: true, path => present.Contains(path), startsIn: null));
    }

    /// <summary>
    /// Asked several names, the walk takes the earliest directory holding any of them and, within it, the names in the
    /// order asked - the one walk for a finder that tells a program from the batch file beside it, read by the same rule
    /// as a walk for one name: entries split at the separator and, on Windows, unquoted, a later directory never ahead of
    /// an earlier one.
    /// </summary>
    [Fact]
    public void ProgramOnPath_ForSeveralNames_TakesTheEarliestDirectory_ThenTheNamesInOrder()
    {
        var first = Path.Combine(TestHost.TemporaryRoot, "first");
        var second = Path.Combine(TestHost.TemporaryRoot, "second");
        var third = Path.Combine(TestHost.TemporaryRoot, "third");
        string[] present = [Path.Combine(second, "npm.cmd"), Path.Combine(second, "npm.exe"), Path.Combine(third, "npm.exe")];
        var path = string.Join(Path.PathSeparator, first, OperatingSystem.IsWindows() ? $"\"{second}\"" : second, third);

        Assert.Equal(Path.Combine(second, "npm.exe"), ProcessRunner.ProgramOnPath(["npm.exe", "npm.cmd"], path, windows: true, candidate => present.Contains(candidate), startsIn: null));
        Assert.Equal(Path.Combine(second, "npm.cmd"), ProcessRunner.ProgramOnPath(["npm.cmd", "npm.exe"], path, windows: true, candidate => present.Contains(candidate), startsIn: null));
        Assert.Equal(
            [Path.Combine(second, "npm.exe"), Path.Combine(second, "npm.cmd"), Path.Combine(third, "npm.exe")],
            ProcessRunner.ProgramsOnPath(["npm.exe", "npm.cmd"], path, windows: true, candidate => present.Contains(candidate), startsIn: null));
    }

    /// <summary>
    /// A PATH entry that is no whole path is answered from the directory the program found starts in, through the look the
    /// walk is given alone - no directory this process stands in read, so a row needs none (ProcessRunner.ProgramsOnPath,
    /// WholeDirectories): bin under the start, its npm found there; where the start is not known, the entry passed by and
    /// the look never asked of it. Red where a relative entry is read from where this process stands, or skipped though
    /// the start is known.
    /// </summary>
    [Fact]
    public void ARelativePathEntry_IsAnsweredFromWhereTheProgramStarts_ThroughTheLookAlone()
    {
        var start = Path.Combine(TestHost.TemporaryRoot, "start");
        var there = Path.Combine(start, "bin", "npm");
        var asked = new List<string>();

        Assert.Equal([there], ProcessRunner.ProgramsOnPath(["npm"], "bin", windows: false, candidate => Asked(candidate) == there, startsIn: () => start));
        Assert.Empty(ProcessRunner.ProgramsOnPath(["npm"], "bin", windows: false, candidate => Asked(candidate).Length > 0, startsIn: null));
        Assert.Equal([there], asked);

        string Asked(string candidate)
        {
            asked.Add(candidate);
            return candidate;
        }
    }

    /// <summary>
    /// A PATH's directories are read one way by everything that reads them, through where each entry leads
    /// (<see cref="ProcessRunner.WholeDirectories"/>): split at this system's separator, in their order, each kept as the
    /// PATH holds it; on Windows a quoted one's quotes taken off; an entry naming nothing - empty, or there a pair of quotes
    /// alone - read as the directory it means, the current one on Linux and macOS, as a program walking a PATH there reads
    /// it, which a walk not told where the program starts passes by, and none on Windows; on Linux and macOS a quote kept as
    /// part of the directory's name, as execvp reads it, so a quoted entry is no whole path there. Red where an empty entry
    /// is skipped on Linux and macOS, or read on Windows, or where a quote is taken off but on Windows.
    /// </summary>
    [Fact]
    public void PathDirectories_AreReadInOrder_EmptyEntriesTheCurrentDirectoryOffWindows_QuotesTakenOffOnWindows()
    {
        var first = Path.Combine(TestHost.TemporaryRoot, "first");
        var second = Path.Combine(TestHost.TemporaryRoot, "second");
        IReadOnlyList<DssHarness.Core.Processes.PathEntry> read = OperatingSystem.IsWindows()
            ? [new(first, first, PassedBy: false), new($"\"{second}\"", second, PassedBy: false), new("bin", null, PassedBy: true)]
            :
            [
                new(first, first, PassedBy: false),
                new(string.Empty, null, PassedBy: true),
                new($"\"{second}\"", null, PassedBy: true),
                new("\"\"", null, PassedBy: true),
                new("bin", null, PassedBy: true),
                new(string.Empty, null, PassedBy: true),
            ];

        Assert.Equal(
            read,
            ProcessRunner.WholeDirectories(string.Join(Path.PathSeparator, first, string.Empty, $"\"{second}\"", "\"\"", "bin", string.Empty), startsIn: null));
        Assert.Empty(ProcessRunner.WholeDirectories(null, startsIn: null));
    }

    /// <summary>
    /// A look at a child's output that ends a read still waiting to be made - the child's answer in the pipe, the read not
    /// yet run, as on Windows a read of a child's pipe waits for a pool thread to make it - reads the answer and keeps it,
    /// whole: the read took nothing, and the pipe, asked, holds the answer. A look that took a waiting read for a quiet
    /// pipe would give git's whole answer up with it, and a command asking git to name its repository would fail. Once the
    /// answer is read, a look finds the pipe holding nothing while a writer still holds it, and the stream is the
    /// leftover's from there, held open.
    /// </summary>
    [Fact]
    public async Task ALookAtAReadNotYetMade_ReadsTheChildsAnswerInThePipe_AndKeepsItWhole()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var pipe = new ChildPipe();

        // The child's answer, in the pipe before any read has taken it; the writer stays, as a process the child left would.
        pipe.Write("the child's answer\n");

        using var read = new UnmadeFirstRead(pipe.Read);
        var capture = new ProcessRunner.StreamCapture(read, pipe.Handle, ProcessRunner.AsDotNetReadsIt, new Lock(), onLine: null, StreamKept.Whole, cut: null, pieced: null, log: null);

        await LookUntilItEndsAsync(capture, cancellationToken);

        Assert.Equal(1, read.Ended);
        Assert.Equal("the child's answer\n", capture.Taken().Text);
        Assert.True(capture.HeldOpen, "a pipe a writer still held, holding nothing once the answer was read, was not taken as held open");
    }

    /// <summary>
    /// A look at a child's output that ends a read still waiting to be made, once every writer has let the pipe go - the
    /// child ended, and nothing it left holds its output, as git's answer stands - reads on to the stream's end: the answer
    /// in the pipe is kept whole, and the stream ended by itself, never taken as held open by a leftover.
    /// </summary>
    [Fact]
    public async Task ALookAtAReadNotYetMade_WhoseWritersAreGone_ReadsTheAnswerToTheStreamsEnd()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var pipe = new ChildPipe();

        pipe.Write("the child's answer\n");
        pipe.CloseWriter();

        using var read = new UnmadeFirstRead(pipe.Read);
        var capture = new ProcessRunner.StreamCapture(read, pipe.Handle, ProcessRunner.AsDotNetReadsIt, new Lock(), onLine: null, StreamKept.Whole, cut: null, pieced: null, log: null);

        await LookUntilItEndsAsync(capture, cancellationToken);

        Assert.Equal(1, read.Ended);
        Assert.Equal("the child's answer\n", capture.Taken().Text);
        Assert.False(capture.HeldOpen, "a stream whose every writer had gone was taken as held open by a leftover");
    }

    /// <summary>
    /// Once the child has ended, a look ends the system's own read waiting on an empty pipe a process the child left still
    /// holds open - on Windows the read of a synchronous pipe, made by a pool thread, and on Linux and macOS the runtime's -
    /// and the stream's reading ends there, everything before it kept and its last line handed on: so a leftover holding
    /// the output holds the run only until every character the child wrote has been read.
    /// </summary>
    [Fact]
    public async Task ALookAtAReadWaitingOnAnEmptyPipeALeftoverHolds_EndsTheReading_EverythingBeforeItKept()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var pipe = new ChildPipe();
        var lines = new List<string>();
        var answered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var capture = new ProcessRunner.StreamCapture(
            pipe.AsTheProcessGivesIt(),
            ProcessRunner.AsDotNetReadsIt,
            new Lock(),
            onLine: line =>
            {
                lines.Add(line);
                answered.TrySetResult();
            },
            StreamKept.Whole,
            cut: null,
            pieced: null,
            log: null);

        pipe.Write("the child's answer\nand its last line, with no break");
        await answered.Task.WaitAsync(TestBound.Hang, cancellationToken);

        await LookUntilItEndsAsync(capture, cancellationToken);

        Assert.Equal("the child's answer\nand its last line, with no break", capture.Taken().Text);
        Assert.Equal(["the child's answer", "and its last line, with no break"], lines);
        Assert.True(capture.HeldOpen, "a read waiting on an empty pipe a leftover held was not ended by a look");
    }

    /// <summary>Looks at <paramref name="capture"/> at a runner's pace until its reading ends, as a runner does once the child has ended.</summary>
    private static async Task LookUntilItEndsAsync(ProcessRunner.StreamCapture capture, CancellationToken cancellationToken)
    {
        await TestWaits.UntilAsync(
            () =>
            {
                capture.Look();
                return capture.Reading.IsCompleted;
            },
            cancellationToken,
            seen: () => "the capture's reading never ended, however often it was looked at");
        await capture.Reading;
    }

    private static List<string> Lines(string text)
        => [.. text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r'))];

    /// <summary>Gives a file every execute bit on Linux and macOS; Windows decides by extension alone.</summary>
    private static void MakeExecutable(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, File.GetUnixFileMode(path) | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
        }
    }

    private static Dictionary<string, string?> WithVariable(ProcessRequest request, string name, string? value)
        => new(request.Environment, StringComparer.Ordinal) { [name] = value };

    private static async Task<int> WaitForProcessIdAsync(string path, CancellationToken cancellationToken)
    {
        int? id = null;
        await TestWaits.UntilAsync(() => (id = TestFiles.IdWritten(path)) is not null, cancellationToken, seen: () => $"The child never recorded its grandchild's process id in '{path}'.");
        return id!.Value;
    }

    /// <summary>
    /// A pipe as a child's output reaches the runner: its read end as the process gives it - on Windows a synchronous file
    /// over the pipe's handle, on Linux and macOS the pipe's own stream - and its write end, the child's, which the test
    /// writes and lets go of.
    /// </summary>
    private sealed class ChildPipe : IDisposable
    {
        private readonly AnonymousPipeServerStream _server = new(PipeDirection.In);
        private readonly AnonymousPipeClientStream _writer;
        private readonly List<Stream> _given = [];

        public ChildPipe() => _writer = new AnonymousPipeClientStream(PipeDirection.Out, _server.ClientSafePipeHandle);

        /// <summary>The pipe's read end, which a look asks.</summary>
        public SafeHandle Handle => _server.SafePipeHandle;

        /// <summary>The read end read through as a capture reads it: no byte kept between reads.</summary>
        public Stream Read => Given(bufferSize: 0);

        /// <summary>The read end as the process gives a child's output: on Windows a file that buffers what it reads.</summary>
        public Stream AsTheProcessGivesIt() => Given(bufferSize: 4096);

        /// <summary>Writes <paramref name="text"/> as the child would, at once.</summary>
        public void Write(string text)
        {
            _writer.Write(Encoding.UTF8.GetBytes(text));
            _writer.Flush();
        }

        /// <summary>Lets go of the write end, as a child that ends and leaves nothing holding its output does.</summary>
        public void CloseWriter()
        {
            _writer.Dispose();
            _server.DisposeLocalCopyOfClientHandle();
        }

        public void Dispose()
        {
            CloseWriter();

            foreach (var given in _given)
            {
                given.Dispose();
            }

            _server.Dispose();
        }

        private Stream Given(int bufferSize)
        {
            if (!OperatingSystem.IsWindows())
            {
                return _server;
            }

            // Over the pipe's own handle, never owning it: the server stream closes it.
            var file = new FileStream(new SafeFileHandle(_server.SafePipeHandle.DangerousGetHandle(), ownsHandle: false), FileAccess.Read, bufferSize, isAsync: false);
            _given.Add(file);
            return file;
        }
    }

    /// <summary>
    /// The read a capture makes through <paramref name="pipe"/>: its first waits to be made until its token ends it,
    /// taking nothing - as the runtime ends a read of a child's pipe no pool thread has run yet - and every later one is
    /// the pipe's own.
    /// </summary>
    private sealed class UnmadeFirstRead(Stream pipe) : Stream
    {
        private int _reads;
        private int _ended;

        /// <summary>How many reads were ended before they were made.</summary>
        public int Ended => Volatile.Read(ref _ended);

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _reads) == 1)
            {
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    Interlocked.Increment(ref _ended);
                    throw;
                }
            }

            return await pipe.ReadAsync(buffer, cancellationToken);
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>
    /// A child's stream held open with nothing in it, under no pipe a look can ask: every read waits until the test ends
    /// it, as an output a process the child left holds open waits - read to its end, for a look ends nothing here.
    /// </summary>
    private sealed class UnendedRead : Stream
    {
        private readonly TaskCompletionSource<int> _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        /// <summary>Ends every read: the stream is at its end.</summary>
        public void End() => _ended.TrySetResult(0);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => new(_ended.Task.WaitAsync(cancellationToken));

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>
    /// A child's input, as the child reads it: what was written to it, and whether it was closed. It takes 64 KiB at most -
    /// past them it refuses, as a child that stopped reading does - so a writer that never ends ends here.
    /// </summary>
    private sealed class ChildsInput : Stream
    {
        private const int Takes = 64 * 1024;
        private readonly List<byte> _written = [];

        /// <summary>Whether the input was closed: its child reads its end.</summary>
        public bool Closed { get; private set; }

        /// <summary>What was written to it, as text.</summary>
        public string Written => Encoding.UTF8.GetString([.. _written]);

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => !Closed;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            ObjectDisposedException.ThrowIf(Closed, this);

            if (_written.Count + count > Takes)
            {
                throw new IOException("The pipe is being closed.");
            }

            _written.AddRange(new ArraySegment<byte>(buffer, offset, count));
        }

        protected override void Dispose(bool disposing)
        {
            Closed = true;
            base.Dispose(disposing);
        }
    }
}
