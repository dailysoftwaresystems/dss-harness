using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using DssHarness.Core.Execution;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// Containment: what an agent starts is ended whole, and a signal to the parent does not reach it.
/// The child is placed before it runs a line of its own, through the tool's own
/// <c>contain-exec</c> step, on every system the suite runs on.
/// </summary>
public sealed class ContainExecTests
{
    /// <summary>The longest any run here is let take: a bound on a hang, never a measure of one.</summary>
    private static readonly TestBound LongBound = TestBound.Hang;

    /// <summary>
    /// How long a test here waits for a chain of processes to say it is ready: the five processes such a chain
    /// starts have taken close to two minutes to come up where the suite's own shards ran beside it, so this is a
    /// guard against a hang far above that - the suite's own notices name a test still running every two minutes,
    /// and a hang is named long before this ends it.
    /// </summary>
    private static readonly TestBound ReadyBound = TestBound.Of(TimeSpan.FromMinutes(5));

    /// <summary>
    /// A contained child on Linux and macOS is a session and group of its own: the terminal's
    /// signals go to a foreground group of the session the terminal belongs to, and a session of
    /// one's own is not it - which is what keeps a contained agent alive to be asked for its
    /// handoff when a first Ctrl+C is typed.
    /// </summary>
    [Fact]
    public async Task AContainedChild_OnLinuxAndMacOS_IsASessionAndGroupOfItsOwn()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the session and group are the C library's; Windows has the job object, which the job tests here hold.");

        var (ids, result) = await RunChild("print-ids", contained: true);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal((ids["pid"], ids["pid"]), (ids["pgid"], ids["sid"]));
    }

    /// <summary>
    /// A child apart from the terminal is in a group of its own, within the session it was started
    /// in: an interruption typed at the terminal goes to a group, and that group is not this
    /// child's - while the session, and what outlives a stopped run, stay where they were.
    /// </summary>
    [Fact]
    public async Task AChildApartFromTheTerminal_IsAGroupOfItsOwn_InTheSessionItWasStartedIn()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "on Windows a child apart from the terminal starts as any other, which AChildApartFromTheTerminal_IsStartedByThisProcessItself holds.");

        var (ids, result) = await RunChild("print-ids", apart: true);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(ids["pid"], ids["pgid"]);
        Assert.Equal(GetSidOfThisProcess(), ids["sid"]);
    }

    /// <summary>
    /// A program started through the step, contained or apart from the terminal, begins with the signals ignored and held back
    /// that one started directly does, and every other whole at its default: no flag and no mask of a handler that is gone. macOS'
    /// <c>execv</c> keeps the flags of a signal the step's own runtime caught, and a .NET runtime before 10.0.13 ends of them.
    /// Read by a program with no runtime of its own that would set an action first. A direct start hands on what this test's
    /// process was itself started with, so its defaults are held to whole ones too.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AProgramStartedThroughTheStep_BeginsWithEverySignalItDoesNotIgnore_WholeAtItsDefault(bool contained)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "signals and their actions are the C library's; Windows starts no program with any.");
        Assert.SkipUnless(File.Exists("/usr/bin/perl"), "no /usr/bin/perl is here to read the actions a program begins with.");

        const string Read = """
            use POSIX ();

            my $held = POSIX::SigSet->new;
            POSIX::sigprocmask(POSIX::SIG_BLOCK(), POSIX::SigSet->new, $held);

            for my $signal (1 .. $ARGV[0]) {
                my $action = POSIX::SigAction->new;
                next unless defined POSIX::sigaction($signal, undef, $action);
                my @masked = $action->mask ? grep { $action->mask->ismember($_) } 1 .. $ARGV[0] : ();
                printf "%d %s flags %d masks %s held %d\n", $signal, $action->handler, $action->flags, join(',', @masked), $held->ismember($signal);
            }
            """;
        var signals = OperatingSystem.IsMacOS() ? 31 : 64;
        var asked = new ProcessRequest { FileName = "/usr/bin/perl", Arguments = ["-e", Read, signals.ToString(CultureInfo.InvariantCulture)] };

        var direct = await ContainingRunner().RunAsync(asked, TestContext.Current.CancellationToken).WaitAsync(LongBound, TestContext.Current.CancellationToken);
        var through = await ContainingRunner().RunAsync(
            asked with { Contained = contained, ApartFromTerminal = !contained },
            TestContext.Current.CancellationToken).WaitAsync(LongBound, TestContext.Current.CancellationToken);

        Assert.Equal((0, string.Empty), (direct.ExitCode, direct.StandardError));

        var whole = direct.StandardOutput.Split('\n').Select(line => line.Split(' ') is [var signal, "DEFAULT", .., var held]
            ? $"{signal} DEFAULT flags 0 masks  held {held}"
            : line).ToArray();

        Assert.Contains($"{(OperatingSystem.IsMacOS() ? 30 : 10)} DEFAULT flags 0 masks  held 0", whole);
        Assert.Equal((0, string.Empty), (through.ExitCode, through.StandardError));
        Assert.Equal(whole, through.StandardOutput.Split('\n'));
    }

    /// <summary>
    /// However many programs are started through the step, contained or apart from the terminal, none finds or leaves in its
    /// temporary folder a file of the .NET process that became it.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ManyProgramsStartedThroughTheStep_LeaveNothingInTheirTemporaryFolder(bool contained)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "on Windows .NET listens for a debugger on no file, and the step starts the program and ends by itself.");

        using var temporary = new TempDirectory();
        var asked = new ProcessRequest
        {
            FileName = "/bin/sh",
            Arguments = ["-c", "printf %s \"$TMPDIR\"; ls -A \"$TMPDIR\""],
            Environment = new Dictionary<string, string?>(StringComparer.Ordinal) { ["TMPDIR"] = temporary.Path },
            Contained = contained,
            ApartFromTerminal = !contained,
        };

        for (var started = 0; started < 12; started++)
        {
            var result = await ContainingRunner().RunAsync(asked, TestContext.Current.CancellationToken).WaitAsync(LongBound, TestContext.Current.CancellationToken);
            Assert.Equal((0, temporary.Path, string.Empty), (result.ExitCode, result.StandardOutput, result.StandardError));
        }

        Assert.Empty(Directory.EnumerateFileSystemEntries(temporary.Path));
    }

    /// <summary>
    /// The step listens for no debugger, and its program is not started so: it has the value its caller gave
    /// <c>DOTNET_EnableDiagnostics</c>, one that holds nothing among them, and none where it gave none.
    /// </summary>
    [Theory]
    [InlineData(null, true)]
    [InlineData(null, false)]
    [InlineData("", true)]
    [InlineData("0", true)]
    [InlineData("1", true)]
    [InlineData("1", false)]
    public async Task AProgramStartedThroughTheStep_HasItsCallersOwnDiagnosticsSetting(string? value, bool contained)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "on Windows .NET listens for a debugger on no file, and the step's environment is the program's as it is.");

        var result = await ContainingRunner().RunAsync(
            new ProcessRequest
            {
                FileName = "/bin/sh",
                Arguments = ["-c", "printf %s \"${DOTNET_EnableDiagnostics-none}\""],
                Environment = new Dictionary<string, string?>(StringComparer.Ordinal) { ["DOTNET_EnableDiagnostics"] = value },
                Contained = contained,
                ApartFromTerminal = !contained,
            },
            TestContext.Current.CancellationToken).WaitAsync(LongBound, TestContext.Current.CancellationToken);

        Assert.Equal((0, value ?? "none", string.Empty), (result.ExitCode, result.StandardOutput, result.StandardError));
    }

    /// <summary>
    /// A .NET program started through the step goes on where another process sends it the signal its runtime stops its
    /// threads with, as it does where a child of its own ends while a collection begins: on macOS a runtime before 10.0.13
    /// ended there, signal 11, where the step had left that signal's default flagged as a handler.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADotNetProgramStartedThroughTheStep_GoesOn_WhereAnotherProcessSignalsItsRuntime(bool contained)
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "the runtime takes SIGUSR1 as its own on macOS alone; elsewhere it is at its default, which ends a process.");

        var result = await ContainingRunner().RunAsync(
            Child("signalled-by-another") with { Contained = contained, ApartFromTerminal = !contained },
            TestContext.Current.CancellationToken).WaitAsync(LongBound, TestContext.Current.CancellationToken);

        Assert.Equal(
            (0, string.Concat(Enumerable.Range(1, 5).Select(sent => $"went on after {sent.ToString(CultureInfo.InvariantCulture)}\n"))),
            (result.ExitCode, result.StandardOutput));
    }

    /// <summary>
    /// A child started as children always were is in the group and session of the one that started
    /// it: containment is asked for, never imposed, and a leg typed by hand runs as it always ran.
    /// </summary>
    [Fact]
    public async Task AChildStartedAsChildrenAlwaysWere_IsInThisProcessGroupAndSession()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "groups and sessions are the C library's; on Windows an ordinary child's leftovers are held by AnOrdinaryChildsLeftovers_AreLeftAsTheyAlwaysWere.");

        var (ids, result) = await RunChild("print-ids");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(GetGroupOfThisProcess(), ids["pgid"]);
        Assert.Equal(GetSidOfThisProcess(), ids["sid"]);
    }

    /// <summary>
    /// A contained child on Windows cannot outlive the job that holds it: the run ends, the job ends
    /// with it, and what the child left behind - a sleeper whose parent is gone, reachable by no
    /// tree - ends with the job. The engine's own end closes the same handle.
    /// </summary>
    [Fact]
    public async Task AContainedChild_OnWindows_CannotOutliveTheJobThatHoldsIt()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the job object is Windows' own container; on Linux and macOS a contained child's leftovers end with its session.");

        var (result, orphan) = await RunWithOrphan(contained: true);

        try
        {
            Assert.Equal(0, result.ExitCode);
            Assert.True(orphan.AwaitGone(), $"the sleeper {orphan} outlived the job that held it");
        }
        finally
        {
            orphan.TryEnding();
        }
    }

    /// <summary>
    /// And an ordinary child's leftovers are left: nothing ends them but the one that started them,
    /// which is what containment is asked for and never imposed.
    /// </summary>
    [Fact]
    public async Task AnOrdinaryChildsLeftovers_AreLeftAsTheyAlwaysWere()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the sleeper is started out of every tree by Windows' own call; on Linux and macOS AChildStartedAsChildrenAlwaysWere_IsInThisProcessGroupAndSession holds an ordinary child.");

        var (result, orphan) = await RunWithOrphan();

        try
        {
            Assert.Equal(0, result.ExitCode);
            Assert.True(orphan.Running, $"the sleeper {orphan} was ended by nothing that was asked to");
        }
        finally
        {
            orphan.TryEnding();
        }
    }

    /// <summary>
    /// A bound child on Windows ends with the process that started it, killed where it stood - a hard kill, which runs
    /// nothing of that process's own - while a child started as children always were outlives it: what a dispatcher killed
    /// by a consumer left running for minutes, its legs' test runners each holding a heavy leg's room.
    /// </summary>
    [Fact]
    public async Task ABoundChild_OnWindows_EndsWithTheProcessThatStartedIt_KilledWhereItStood()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the job a bound child joins is Windows' own; on Linux and macOS a bound child starts as any other, which ABoundChild_OnLinuxAndMacOS_StartsAsAnyOther holds.");

        var ids = new TaskCompletionSource<Dictionary<string, int>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create()).RunAsync(
            Child("bind-and-wait", CliRunner.CliProgram, "300000") with
            {
                OnOutputLine = line =>
                {
                    if (line.StartsWith("parent=", StringComparison.Ordinal))
                    {
                        ids.TrySetResult(Ids(line));
                    }
                },
            },
            TestContext.Current.CancellationToken);

        var said = await TestHost.SaidAsync(ids.Task, running, LongBound.Span, TestContext.Current.CancellationToken);
        var bound = LearnedProcess.Of(said["bound"]);
        var ordinary = LearnedProcess.Of(said["ordinary"]);

        try
        {
            using (var parent = Process.GetProcessById(said["parent"]))
            {
                parent.Kill(entireProcessTree: false);
            }

            Assert.True(bound.AwaitGone(), $"the bound sleeper {bound} outlived the process that started it");
            Assert.True(ordinary.Running, $"the ordinary sleeper {ordinary} was ended by nothing that was asked to");
        }
        finally
        {
            bound.TryEnding();
            ordinary.TryEnding();
        }

        // Only now: the ordinary sleeper holds the output its parent inherited, which this run reads to its end.
        await running.WaitAsync(LongBound, TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// A bound child's end, unlike a contained one's, ends nothing: what it left running lives on until the process that
    /// started it ends - a server its build started stays for the next phase - and so does what a stopped one left.
    /// </summary>
    [Fact]
    public async Task ABoundChildsLeftovers_OnWindows_OutliveItsOwnEnd()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the sleeper is started out of every tree by Windows' own call; on Linux and macOS a bound child starts as any other.");

        var result = await ContainingRunner().RunAsync(
            Child("spawn-orphan", "300000") with { Bound = true },
            TestContext.Current.CancellationToken).WaitAsync(LongBound, TestContext.Current.CancellationToken);
        var orphan = LearnedProcess.In(result.StandardOutput.Trim(), "orphan=") ?? LearnedProcess.None;

        try
        {
            Assert.Equal(0, result.ExitCode);
            Assert.True(orphan.Running, $"the sleeper {orphan} was ended by its bound parent's own end");
        }
        finally
        {
            orphan.TryEnding();
        }
    }

    /// <summary>
    /// A bound child stopped is stopped as any other child is - by its tree - and what it left outside its tree lives on
    /// until the process that started it ends: its job is ended by nothing but that.
    /// </summary>
    [Fact]
    public async Task ABoundChildStopped_OnWindows_LeavesWhatItLeftOutsideItsTreeToItsJob()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the sleeper is started out of every tree by Windows' own call; on Linux and macOS a bound child starts as any other.");

        var orphan = LearnedProcess.None;

        try
        {
            var (raised, _) = await RunAndStopOn(
                Child("spawn-orphan-and-sleep", "300000", "300000") with { Bound = true },
                line => (orphan = LearnedProcess.In(line, "orphan=") ?? orphan).Id != 0);

            Assert.IsType<ProcessStoppedException>(raised);
            Assert.True(orphan.Running, $"the sleeper {orphan} was ended by its bound parent's stop");
        }
        finally
        {
            orphan.TryEnding();
        }
    }

    /// <summary>
    /// What a bound child leaves running that holds its output holds the run no longer than it takes to read every
    /// character the child wrote, on every system, and lives on: it outlives the child by design - a server its build
    /// started, kept for the next phase - and the run says that what it writes from then on is its own, never waiting on
    /// it for as long as it lives.
    /// </summary>
    [Fact]
    public async Task ABoundChildsLeftoverHoldingItsOutput_HoldsTheRunOnlyUntilTheChildsOutputIsRead()
    {
        var holder = LearnedProcess.None;

        try
        {
            var result = await ContainingRunner().RunAsync(
                Child("spawn-holder", "exit", "0", "sleep", "300000") with
                {
                    Bound = true,
                    OnOutputLine = line => holder = LearnedProcess.In(line, "holder=") ?? holder,
                },
                TestContext.Current.CancellationToken).WaitAsync(LongBound, TestContext.Current.CancellationToken);

            Assert.Equal((0, false), (result.ExitCode, result.TimedOut));
            Assert.Equal($"holder={holder}\n", result.StandardOutput);
            Assert.NotNull(result.OutputHeld);
            Assert.True(holder.Running, $"the leftover {holder} was ended by its bound parent's end");
        }
        finally
        {
            holder.TryEnding();
        }
    }

    /// <summary>
    /// A bound child's own last line, with no line break after it, is handed on as every line is - to the phase's log and
    /// its witnesses - though a leftover holding its output is why the stream never ended.
    /// </summary>
    [Fact]
    public async Task ABoundChildsLastLineWithNoBreak_IsHandedOn_ThoughALeftoverHoldsItsOutput()
    {
        var lines = new List<string>();
        var holder = LearnedProcess.None;

        try
        {
            var result = await ContainingRunner().RunAsync(
                Child("spawn-holder", "exit-unended", "0", "sleep", "300000") with
                {
                    Bound = true,
                    OnOutputLine = line =>
                    {
                        lock (lines)
                        {
                            lines.Add(line);
                        }
                    },
                },
                TestContext.Current.CancellationToken).WaitAsync(LongBound, TestContext.Current.CancellationToken);

            holder = LearnedProcess.In(result.StandardOutput, "holder=") ?? holder;

            Assert.Equal(0, result.ExitCode);
            Assert.Equal([$"holder={holder}"], lines);
        }
        finally
        {
            holder.TryEnding();
        }
    }

    /// <summary>
    /// A bound child stopped is not held by what it left outside its tree holding its output: the stop ends its tree, the
    /// leftover lives on, and the run ends within the bound once the child has gone - never once the leftover has.
    /// </summary>
    [Fact]
    public async Task ABoundChildStopped_IsNotHeldByALeftoverOutsideItsTreeHoldingItsOutput()
    {
        var holder = LearnedProcess.None;

        try
        {
            var (raised, since) = await RunAndStopOn(
                Child("spawn-orphan-holder", "300000") with
                {
                    Bound = true,
                    OnOutputLine = line => holder = LearnedProcess.In(line, "holder=") ?? holder,
                },
                line => string.Equals(line, "orphaned", StringComparison.Ordinal));

            Assert.IsType<ProcessStoppedException>(raised);
            Assert.True(since < TimeSpan.FromMinutes(1), $"the stopped run waited {since} for the leftover's end");
            Assert.True(holder.Running, $"the leftover {holder} outside the stopped child's tree was ended by the stop");
        }
        finally
        {
            holder.TryEnding();
        }
    }

    /// <summary>
    /// On Linux and macOS a bound child starts as any other, in the group and session of the one that started it: nothing
    /// there ends a child with the process that started it, and an interrupt typed at the terminal still reaches it.
    /// </summary>
    [Fact]
    public async Task ABoundChild_OnLinuxAndMacOS_StartsAsAnyOther()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "on Windows a bound child joins the job the process holds, which ABoundChild_OnWindows_EndsWithTheProcessThatStartedIt_KilledWhereItStood holds.");

        var result = await ContainingRunner().RunAsync(
            Child("print-ids") with { Bound = true },
            TestContext.Current.CancellationToken).WaitAsync(LongBound, TestContext.Current.CancellationToken);
        var ids = Ids(result.StandardOutput);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal((GetGroupOfThisProcess(), GetSidOfThisProcess()), (ids["pgid"], ids["sid"]));
    }

    /// <summary>
    /// A bound child is read as any other: its own streams and exit code, and said to have started before its first line.
    /// </summary>
    [Fact]
    public async Task ABoundChild_HandsOnItsOwnStreamsAndExitCode()
    {
        var heard = new List<string>();

        var result = await ContainingRunner().RunAsync(
            Child("say-and-exit", "said out", "said err", "17") with
            {
                Bound = true,
                OnStarted = () => Heard(heard, "started"),
                OnOutputLine = line => Heard(heard, line),
            },
            TestContext.Current.CancellationToken).WaitAsync(LongBound, TestContext.Current.CancellationToken);

        Assert.Equal((17, false), (result.ExitCode, result.TimedOut));
        Assert.Equal(("said out\n", "said err\n"), (result.StandardOutput, result.StandardError));
        Assert.Equal(["started", "said out"], heard);
    }

    /// <summary>
    /// A child held in a job is given build servers of its own where its environment names none - the compiler's
    /// program-database server at an endpoint named for the job, and no node of the build engine kept for a later build -
    /// and keeps those its environment names, in whatever case.
    /// </summary>
    [Fact]
    public void AChildHeldInAJob_IsGivenBuildServersOfItsOwn_WhereItsEnvironmentNamesNone()
    {
        var bare = new Dictionary<string, string?>(StringComparer.Ordinal);
        ProcessRunner.OwnServers(bare, "dssharness-contain-x");

        Assert.Equal(
            ["MSBUILDDISABLENODEREUSE=1", "_MSPDBSRV_ENDPOINT_=dssharness-contain-x"],
            bare.Select(pair => $"{pair.Key}={pair.Value}").Order(StringComparer.Ordinal));

        var named = new Dictionary<string, string?>(StringComparer.Ordinal) { ["_mspdbsrv_endpoint_"] = "mine", ["MSBuildDisableNodeReuse"] = "0" };
        ProcessRunner.OwnServers(named, "dssharness-contain-x");

        Assert.Equal(["MSBuildDisableNodeReuse=0", "_mspdbsrv_endpoint_=mine"], named.Select(pair => $"{pair.Key}={pair.Value}").Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// What the step says of a start is read as it said it: placed - with the start of the process that becomes the
    /// program, where it said one, and the handle it created the program with, on Windows, where it said that - and what
    /// failed after, the start kept; a line that is neither says nothing.
    /// </summary>
    [Fact]
    public void WhatTheStepSays_IsReadWithTheStartItSaid()
    {
        Assert.Equal(new ContainExec.StartHeard(true, null, 0, "boot-1:42"), ContainExec.Heard("placed boot-1:42\n"));
        Assert.Equal(new ContainExec.StartHeard(true, null, 0), ContainExec.Heard("placed\n"));
        Assert.Equal(new ContainExec.StartHeard(true, ContainExec.Stage.Start, 2, "boot-1:42"), ContainExec.Heard("placed boot-1:42\nfailed start 2\n"));
        Assert.Equal(new ContainExec.StartHeard(false, null, 0), ContainExec.Heard("placed two words\n"));
        Assert.Equal(new ContainExec.StartHeard(true, null, 0) { Program = 1234 }, ContainExec.Heard("program 1234\nplaced\n"));
        Assert.Equal(new ContainExec.StartHeard(true, null, 0), ContainExec.Heard("program -1\nprogram twelve\nprogram 12 34\nplaced\n"));
    }

    /// <summary>
    /// A run its caller stops once its child has started is thrown as the runner's own stop, contained or not - a
    /// cancellation every catch of one still takes, carrying what the container could not reach as data: nothing, where
    /// it reached all it holds or there was none, said as any cancellation is.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AStoppedRun_IsThrownAsAStop_CarryingWhatItsContainerCouldNotReach(bool contained)
    {
        var (raised, _) = await RunAndStopOn(
            Child("say-pid-and-sleep", "300000") with { Contained = contained },
            line => LearnedProcess.In(line, "pid=") is not null);

        var stopped = Assert.IsType<ProcessStoppedException>(raised);

        Assert.Equal((null, new OperationCanceledException().Message), (stopped.Uncontained, stopped.Message));
        Assert.True(stopped.CancellationToken.IsCancellationRequested);
    }

    /// <summary>
    /// An endpoint named for a job of this tool's own - inherited by a harness a bound phase of another started - is
    /// replaced by the child's own job's, in whatever case it is named: a server started there under the inner job would
    /// end with that job while the outer run's builds still used it. The build engine's switch it inherits stands.
    /// </summary>
    [Fact]
    public void AnEndpointOfAnotherJobOfThisTool_IsReplacedByTheChildsOwnJobs()
    {
        var inherited = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["_mspdbsrv_endpoint_"] = $"{ProcessRunner.JobPrefix}outer",
            ["MSBUILDDISABLENODEREUSE"] = "1",
        };

        ProcessRunner.OwnServers(inherited, $"{ProcessRunner.JobPrefix}inner");

        Assert.Equal(
            ["MSBUILDDISABLENODEREUSE=1", $"_mspdbsrv_endpoint_={ProcessRunner.JobPrefix}inner"],
            inherited.Select(pair => $"{pair.Key}={pair.Value}").Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// On Windows the job a bound child is held in is the process's, never the runner's that started it: each operation is
    /// given a runner of its own, and the bound children of every runner the container builds share the one job the
    /// process holds for its whole life - one job and one handle, however many operations ran, and never one closed with
    /// an operation's runner, ending what its children left for the next.
    /// </summary>
    [Fact]
    public async Task BoundChildrenOfEveryOperationsRunner_OnWindows_ShareTheOneJobTheProcessHolds()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the job a bound child joins is Windows' own; on Linux and macOS a bound child starts as any other.");

        var token = TestContext.Current.CancellationToken;
        var endpoints = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => ContainingRunner().RunAsync(Child("print-env", ProcessRunner.ProgramDatabaseEndpoint) with { Bound = true }, token)))
            .WaitAsync(LongBound, token);
        var scanned = await ContainingRunner(new QuietProcessTable()).RunAsync(Child("print-env", ProcessRunner.ProgramDatabaseEndpoint) with { Bound = true }, token)
            .WaitAsync(LongBound, token);

        Assert.StartsWith(ProcessRunner.JobPrefix, endpoints[0].StandardOutput, StringComparison.Ordinal);
        Assert.Equal([endpoints[0].StandardOutput, endpoints[0].StandardOutput], [endpoints[1].StandardOutput, scanned.StandardOutput]);
    }

    /// <summary>
    /// On Windows the bound children of a runner given a job maker of its own share the one job it makes at the first of
    /// them, whichever start together - each given the compiler's server named for that job and no build node kept - while
    /// a contained child is given a job of its own; and the job is held apart from any child's start, so a collection ends
    /// none of them.
    /// </summary>
    [Fact]
    public async Task BoundChildren_OnWindows_ShareTheOneJobTheirRunnerMakes_AndHoldsAcrossACollection()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the job a bound child joins is Windows' own; on Linux and macOS a bound child starts as any other.");

        var made = 0;
        var runner = new ProcessRunner(
            new HostPlatform(),
            FilePermissionsFactory.Create(),
            CliRunner.CliProgram,
            processTable: null,
            makeJob: name =>
            {
                _ = Interlocked.Increment(ref made);
                return Containment.CreateJob(name);
            });
        var token = TestContext.Current.CancellationToken;

        var endpoints = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => runner.RunAsync(Child("print-env", ProcessRunner.ProgramDatabaseEndpoint) with { Bound = true }, token)));
        var nodes = await runner.RunAsync(Child("print-env", ProcessRunner.NodeReuseOff) with { Bound = true }, token).WaitAsync(LongBound, token);
        var contained = await runner.RunAsync(Child("print-env", ProcessRunner.ProgramDatabaseEndpoint) with { Contained = true }, token).WaitAsync(LongBound, token);

        // The runner's one job for every bound child, and the contained child's own.
        Assert.Equal(2, made);
        Assert.Single(endpoints.Select(result => result.StandardOutput).Distinct(StringComparer.Ordinal));
        Assert.StartsWith("dssharness-contain-", endpoints[0].StandardOutput, StringComparison.Ordinal);
        Assert.Equal("1\n", nodes.StandardOutput);
        Assert.NotEqual(endpoints[0].StandardOutput, contained.StandardOutput);

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var said = new TaskCompletionSource<LearnedProcess>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sleeping = runner.RunAsync(
            Child("say-pid-and-sleep", "300000") with { Bound = true, OnOutputLine = line => _ = LearnedProcess.In(line, "pid=") is { } id && said.TrySetResult(id) },
            stop.Token);
        var sleeper = await said.Task.WaitAsync(LongBound, token);

        try
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            Assert.True(sleeper.Running, $"the bound sleeper {sleeper} was ended by a collection: its job was held by nothing");
            Assert.Equal(2, made);
        }
        finally
        {
            await stop.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sleeping.WaitAsync(LongBound, token));
            sleeper.TryEnding();
        }
    }

    /// <summary>
    /// On Windows a bound child whose job cannot be made never runs, saying why as any start's failure does, and
    /// the next bound child asks for the job again: a job that could not be made is never kept as one.
    /// </summary>
    [Fact]
    public async Task ABoundChildWhoseJobCannotBeMade_OnWindows_NeverRuns_AndTheNextAsksForItAgain()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the job a bound child joins is Windows' own; on Linux and macOS a bound child starts as any other.");

        var asked = 0;
        var runner = new ProcessRunner(
            new HostPlatform(),
            FilePermissionsFactory.Create(),
            CliRunner.CliProgram,
            processTable: null,
            makeJob: name => Interlocked.Increment(ref asked) == 1 ? throw new Win32Exception(5) : Containment.CreateJob(name));
        var token = TestContext.Current.CancellationToken;

        var raised = await Assert.ThrowsAsync<ProgramStartException>(
            () => runner.RunAsync(ByItsPath("say-and-exit", "said out", "said err", "0") with { Bound = true }, token).WaitAsync(LongBound, token));
        var ran = await runner.RunAsync(ByItsPath("say-and-exit", "said out", "said err", "0") with { Bound = true }, token).WaitAsync(LongBound, token);

        Assert.Equal(
            $"'{TestHost.AssemblyProgram}' could not be started: the job object that would contain it could not be made: {new Win32Exception(5).Message}",
            raised.Message);
        Assert.Equal((0, "said out\n"), (ran.ExitCode, ran.StandardOutput));
        Assert.Equal(2, asked);
    }

    /// <summary>
    /// A child started through the step is read as any other: its own output on each stream and its
    /// own exit code come through, never the step's, and it is said to have started before the first
    /// line it wrote is handed on - contained or apart from the terminal, on every system.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AChildStartedThroughTheStep_HandsOnItsOwnStreamsAndExitCode(bool contained)
    {
        var heard = new List<string>();

        var result = await ContainingRunner().RunAsync(
            Child("say-and-exit", "said out", "said err", "17") with
            {
                Contained = contained,
                ApartFromTerminal = !contained,
                OnStarted = () => Heard(heard, "started"),
                OnOutputLine = line => Heard(heard, line),
            },
            TestContext.Current.CancellationToken).WaitAsync(LongBound, TestContext.Current.CancellationToken);

        Assert.Equal((17, false), (result.ExitCode, result.TimedOut));
        Assert.Equal(("said out\n", "said err\n"), (result.StandardOutput, result.StandardError));
        Assert.Equal(["started", "said out"], heard);
    }

    /// <summary>
    /// A program named by a path where there is none, started through the step, is one that never
    /// ran - said as any start says it, never as the step's own end - and is never said to have
    /// started.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AProgramThatIsNotThere_StartedThroughTheStep_IsOneThatNeverRan(bool contained)
    {
        using var temp = new TempDirectory();
        var program = temp.Combine("not-there");
        var started = false;

        var raised = await Assert.ThrowsAsync<ExecutableNotFoundException>(() => ContainingRunner().RunAsync(
            new ProcessRequest { FileName = program, Contained = contained, ApartFromTerminal = !contained, OnStarted = () => started = true },
            TestContext.Current.CancellationToken).WaitAsync(LongBound, TestContext.Current.CancellationToken));

        Assert.Equal($"Executable '{program}' does not exist.", raised.Message);
        Assert.False(started, "a program that never ran was said to have started");
    }

    /// <summary>
    /// A program that is there but cannot be started is one that never ran, the system's own reason
    /// said as any start says it - never the step's exit code, which a program could end with too -
    /// and is never said to have started.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AProgramThatCannotStart_StartedThroughTheStep_IsOneThatNeverRan_ForTheSystemsReason(bool contained)
    {
        Assert.SkipWhen(!contained && OperatingSystem.IsWindows(), "on Windows a child apart from the terminal starts as any other, whose failures to start ProcessRunnerTests hold.");

        using var temp = new TempDirectory();

        await NeverRunsAsADirectStartDoesNot(NotAProgram(temp), contained);
    }

    /// <summary>
    /// An executable file with no interpreter line started through the step fails as a start made
    /// directly fails, for the system's reason, on Linux and macOS: the step becomes the program by
    /// its whole path and nothing else, where the C library's PATH-searching call would have run the
    /// file under <c>/bin/sh</c> and so started, contained, what no other start starts.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnExecutableWithNoInterpreterLine_StartedThroughTheStep_IsOneThatNeverRan_AsADirectStartIs(bool contained)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "an interpreter line, and a shell run in its place, are Linux's and macOS's.");

        using var temp = new TempDirectory();
        var program = temp.Combine("no-interpreter-line");
        File.WriteAllText(program, "exit 0\n");

        // Always so past the skip above, which the platform analyser does not read.
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        await NeverRunsAsADirectStartDoesNot(program, contained);
    }

    /// <summary>
    /// A program still held open for writing as the step becomes it is tried again, as any start
    /// is: Linux refuses a moment's "busy" start, and the step's start is no less a start for being
    /// made inside the child.
    /// </summary>
    [Fact]
    public async Task AProgramBeingWritten_StartedThroughTheStep_IsStartedOnceItIsNot()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux is the system that refuses to start a program held open for writing.");

        using var temp = new TempDirectory();
        var program = TestHost.StartableProgram(temp.Path, "busy");
        var writer = new FileStream(program, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);

        // Released while the step is still trying, which it goes on doing for as long as the system says the program is
        // being written. A step that comes to it only once it is let go starts it at once.
        var released = Task.Run(
            async () =>
            {
                await Task.Delay(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
                await writer.DisposeAsync();
            },
            TestContext.Current.CancellationToken);

        try
        {
            var result = await ContainingRunner().RunAsync(
                new ProcessRequest { FileName = program, Contained = true },
                TestContext.Current.CancellationToken).WaitAsync(LongBound, TestContext.Current.CancellationToken);

            Assert.Equal(0, result.ExitCode);
        }
        finally
        {
            await released;
        }
    }

    /// <summary>
    /// What a contained child leaves holding its output when it ends of itself ends with it, at
    /// once, on every system: the job goes as the child does on Windows, and its session on Linux
    /// and macOS. Left for the run's own end, a server started in the background kept the reading
    /// of the output waiting for its own end.
    /// </summary>
    [Fact]
    public async Task AContainedChildsLeftover_EndsWithIt_AndTheOutputItHeldEnds()
    {
        var holder = LearnedProcess.None;

        try
        {
            var result = await ContainingRunner().RunAsync(
                Child("spawn-holder", "exit", "0", "sleep", "300000") with
                {
                    Contained = true,
                    OnOutputLine = line =>
                    {
                        if (LearnedProcess.In(line, "holder=") is { } id)
                        {
                            holder = id;
                        }
                    },
                },
                TestContext.Current.CancellationToken).WaitAsync(LongBound, TestContext.Current.CancellationToken);

            Assert.Equal(0, result.ExitCode);
            Assert.NotEqual(0, holder.Id);
            Assert.True(holder.AwaitGone(), $"the holder {holder} outlived the contained child that left it");
        }
        finally
        {
            holder.TryEnding();
        }
    }

    /// <summary>
    /// What a contained child's job holds when the child ends of itself has gone before the end of the child's output is
    /// looked for, on Windows: a job is ended as asynchronously as any process, and a member still ending then - still
    /// holding the output it inherited - was taken for a process the child left running. The job's slow end is stood in
    /// for: it ends only once the runner first asks whether what it ended has gone.
    /// </summary>
    [Fact]
    public async Task AContainedChildsJob_OnWindows_HasGoneBeforeTheEndOfItsOutputIsLookedFor()
    {
        Assert.SkipUnless(
            OperatingSystem.IsWindows(),
            "a job is Windows' alone; on Linux and macOS a contained child's session is asked to end and made to (AContainedChildsSessionMadeToEndAtItsBound_HasGoneBeforeTheEndOfItsOutputIsLookedFor).");

        var cancellationToken = TestContext.Current.CancellationToken;
        var ends = new SlowEnds();
        var holder = LearnedProcess.None;

        ends.SlowJobs();

        try
        {
            var result = await new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create(), CliRunner.CliProgram) { Ends = ends }.RunAsync(
                Child("spawn-holder", "exit", "0", "sleep", "300000") with
                {
                    Contained = true,
                    OnOutputLine = line => holder = LearnedProcess.In(line, "holder=") ?? holder,
                },
                cancellationToken).WaitAsync(LongBound, cancellationToken);

            Assert.Equal((0, false, $"holder={holder}\n", (string?)null), (result.ExitCode, result.TimedOut, result.StandardOutput, result.OutputHeld));

            // The job's end was held back: what this test is about happened.
            Assert.Equal(1, ends.HeldBack);
            Assert.False(holder.Running, $"the holder {holder} outlived the job that held it");
        }
        finally
        {
            holder.TryEnding();
        }
    }

    /// <summary>
    /// A member of a contained child's job that, as the job is ended, makes another process holding the output it
    /// inherited - once the job's members were first listed - has that one ended too when the child ends of itself, on
    /// Windows, and gone before the end of the child's output is looked for: once every member kept has gone the job is
    /// listed again, ended again for what that finds, and what it found waited for in turn. TerminateJobObject is as
    /// asynchronous as any end, and a member's thread already inside a process's creation completes it, which the job's end
    /// may miss; that end is stood in for - each job's end, held back until the runner first asks whether what it ended has
    /// gone, ends the members the job held as it was asked, each alone - and the member makes the late process at the first
    /// ask, before the end is made.
    /// </summary>
    [Fact]
    public async Task AContainedChildsJob_WhoseMemberMakesAnotherAsTheJobIsEnded_HasThatOneEndedToo_BeforeTheEndOfItsOutputIsLookedFor()
    {
        Assert.SkipUnless(
            OperatingSystem.IsWindows(),
            "a job is Windows' alone; on Linux and macOS a contained child's session is held still as one before it is killed, and a held process starts no other.");

        var cancellationToken = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var (asked, up) = (temp.Combine("asked.txt"), temp.Combine("up.txt"));
        var ends = new SlowEnds();
        var learnedLate = new TaskCompletionSource<LearnedProcess>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (holder, late) = (LearnedProcess.None, LearnedProcess.None);

        ends.SlowJobsByTheirListing();
        ends.AtFirstAsk(_ =>
        {
            File.WriteAllText(asked, "asked");
            late = learnedLate.Task.WaitAsync(LongBound, cancellationToken).GetAwaiter().GetResult();
        });

        try
        {
            var result = await new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create(), CliRunner.CliProgram) { Ends = ends }.RunAsync(
                Child("spawn-holder", "exit", "0", "spawn-late-holder", asked, up, "300000") with
                {
                    Contained = true,
                    OnOutputLine = line =>
                    {
                        holder = LearnedProcess.In(line, "holder=") ?? holder;

                        if (LearnedProcess.In(line, "late=") is { } made)
                        {
                            learnedLate.TrySetResult(made);
                        }
                    },
                },
                cancellationToken).WaitAsync(LongBound, cancellationToken);

            Assert.Equal(
                (0, false, $"holder={holder}\nlate={late}\n", (string?)null),
                (result.ExitCode, result.TimedOut, result.StandardOutput, result.OutputHeld));

            // Both of the job's ends were held back, the late process made before the first was: what this test is about happened.
            Assert.Equal((2, true), (ends.HeldBack, late.Id != 0));
            Assert.False(late.Running, $"the late process {late} outlived the job that held it");
        }
        finally
        {
            late.TryEnding();
            holder.TryEnding();
        }
    }

    /// <summary>
    /// A member of a contained child's job whose own security refuses its end to everyone - as a program that guards itself
    /// against being ended by other software of the same user does - is waited for all the same when the child ends of
    /// itself, on Windows, and has gone before the end of the child's output is looked for: the job's own end asks nothing
    /// of it, and it is kept by a handle that only waits for its end and asks when it was created, which its security
    /// grants. Opened to be ended as well, it would not be kept, nor its end waited for, and it would be taken for a process
    /// the child left running. The job's slow end is stood in for: it ends only once the runner first asks whether what it
    /// ended has gone. The run is made from a child of the suite whose token holds no debug privilege
    /// (<see cref="ChildRun.UnprivilegedAsync"/>), so the refusal holds against it on an administrator's elevated run as on
    /// any other.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task AContainedChildsJobMember_WhoseOwnSecurityRefusesItsEnd_IsWaitedForAllTheSame()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "a job, and a process's own security, are Windows'.");

        Assert.Equal(
            new ChildRunAnswer(0, "exit 0, timed out False, output its holder, output held by nothing, refused True, held back 1, holder gone True", ""),
            await ChildRun.UnprivilegedAsync(typeof(ContainExecTests), nameof(AJobMemberRefusingItsEndAsync), TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// A tree whose processes' own security refuses them every right - its root's, and a grandchild's that has a child of
    /// its own - still has every other process of it ended, on Windows, as the walk of a process known by its id alone
    /// meets it: one that cannot be opened is passed over, its refusal said once - though the list of every process is read
    /// again, and names it again, once the walk has ended more - and its children taken all the same, from the reading that
    /// found it, by its listed id and creation time alone, since it refuses even the asking of when it was created. The walk
    /// is made from a child of the suite whose token holds no debug privilege (<see cref="ChildRun.UnprivilegedAsync"/>),
    /// which starts the root itself and ends it by the handle it was created with; the refusing grandchild is ended, its
    /// refusal lifted by its owner's right, there too.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task ATreeWhoseProcessesRefuseTheirEnd_HasEveryOtherProcessOfItEnded_EachRefusalSaidOnce()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "a process's own security is Windows'; on Linux and macOS a process of the user's is signalled by the user's.");

        var refused = new Win32Exception(5).Message;

        Assert.Equal(
            new ChildRunAnswer(0, $"refused True, said pid {{root}} could not be ended: {refused} | pid {{middle}} could not be ended: {refused}, kept False False True, holder gone True", ""),
            await ChildRun.UnprivilegedAsync(typeof(ContainExecTests), nameof(ATreeRefusingEveryRightAsync), TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// The program a bound child's step created, whose own security refuses its end to everyone, is ended at the child's
    /// time limit all the same, on Windows, and has gone when the run answers - nothing holding the child's output, and
    /// nothing said unended: the stop keeps it by a copy of the handle <c>contain-exec</c> got as it created it, copied out
    /// of <c>contain-exec</c> as the start was said, granted before the program could refuse anything - never by one opened
    /// by its id, which its security refuses, and which would leave the program running and taken for one the child left.
    /// The run is made from a child of the suite whose token holds no debug privilege
    /// (<see cref="ChildRun.UnprivilegedAsync"/>), which holds the program by a handle of its own, got before it refuses,
    /// that ends it on every path.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task ABoundChildsProgram_WhoseOwnSecurityRefusesItsEnd_IsEndedAtItsLimit_ByTheHandleItsStepCreatedItWith()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "a process's own security is Windows'; on Linux and macOS the step becomes the program, which the runner created.");

        Assert.Equal(
            new ChildRunAnswer(0, "refused True, timed out True, output its id, output held by nothing, unended nothing, program gone True", ""),
            await ChildRun.UnprivilegedAsync(typeof(ContainExecTests), nameof(ABoundProgramRefusingItsEndAsync), TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// A child of the tree that Windows' list dates before the process that made it - a clock stepped back between their
    /// creations - is kept and ended by the walk all the same, as their sequence numbers order them: the walk reads the
    /// list, and each process's order, as the machine gives them (<see cref="ProcessEnds.Listed"/>,
    /// <see cref="ProcessEnds.Made"/>), and the step of the clock is stood in for there (<see cref="ClockStepped"/>).
    /// Ordered by creation time, the child would be taken for an earlier holder's of its creator's id, and left running.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task AChildListedAsMadeBeforeItsCreator_ByAClockThatStepped_IsKeptAndEndedByTheWalk_AsTheirSequenceNumbersOrderThem()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the list of every process the walk reads, and a process's sequence number, are Windows'; on Linux and macOS the walk follows the parent the system names now, with no start compared.");

        var cancellationToken = TestContext.Current.CancellationToken;
        var start = TestHost.StartOf(Child("spawn-holder", "sleep", "300000", "sleep", "300000"));
        start.RedirectStandardOutput = true;

        using var root = Process.Start(start)!;
        var holder = LearnedProcess.None;

        try
        {
            holder = LearnedProcess.In(await root.StandardOutput.ReadLineAsync(cancellationToken).AsTask().WaitAsync(LongBound, cancellationToken) ?? string.Empty, "holder=")
                ?? throw new InvalidOperationException($"the root {root.Id} never named its child");

            var listed = SystemProcessList.Every() ?? throw new InvalidOperationException("Windows' list of every process could not be read");
            var (made, maker) = (listed.First(process => process.Id == holder.Id).Created, listed.First(process => process.Id == root.Id).Created);

            using var ended = new EndedProcesses(new ClockStepped(holder.Id, made - maker + TimeSpan.TicksPerHour));

            Containment.EndTree(root, group: false, ended, [root.SafeHandle]);
            await ended.GoneAsync("what the walk ended to go", _ => { }, TimeProvider.System).WaitAsync(LongBound, cancellationToken);

            Assert.Equal((true, false), (ended.Kept(holder.Id) is not null, holder.Running));
        }
        finally
        {
            holder.TryEnding();

            if (!root.HasExited)
            {
                root.Kill(entireProcessTree: true);
            }
        }
    }

    /// <summary>
    /// A walk asked from inside the tree it would end is refused though a clock stepped back between this process's
    /// creation and its parent's dates this process before it: the chain of this process's parents orders each child and
    /// its parent as the walk does, by their sequence numbers, reading the list and each order through the walk's own
    /// (<see cref="ProcessEnds.Listed"/>, <see cref="ProcessEnds.Made"/>), the step stood in for there
    /// (<see cref="ClockStepped"/>). The root is a child of the suite, and the walk is asked from a child of its own: ordered
    /// by creation time, the chain would end at the step, and the walk would end the root and the very process asking.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task AWalkAskedFromInsideItsOwnTree_IsRefused_ThoughAClockThatSteppedDatesTheAskerBeforeItsParent()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the list of every process the chain reads, and a process's sequence number, are Windows'; on Linux and macOS the chain follows the parent the system names now, with no start compared.");

        using var bound = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        bound.CancelAfter(LongBound.Span * 2);

        Assert.Equal(new ChildRunAnswer(0, "refused", ""), await ChildRun.MethodAsync(typeof(ContainExecTests), nameof(AWalkAskedFromAChildAsync), bound.Token));
    }

    /// <summary>The root's side of <see cref="AWalkAskedFromInsideItsOwnTree_IsRefused_ThoughAClockThatSteppedDatesTheAskerBeforeItsParent"/>: a child of its own asks the walk.</summary>
    [SupportedOSPlatform("windows")]
    private static async Task<string> AWalkAskedFromAChildAsync()
    {
        using var bound = new CancellationTokenSource(LongBound.Span);
        var answer = await ChildRun.MethodAsync(typeof(ContainExecTests), nameof(TheTreeOfItsParentEnded), bound.Token);

        return answer is { Exit: 0, Error.Length: 0 } ? answer.Output : $"exit {answer.Exit}: {answer.Output} {answer.Error}";
    }

    /// <summary>The asker's side: the walk of its own parent's tree, this process dated an hour before that parent.</summary>
    [SupportedOSPlatform("windows")]
    private static string TheTreeOfItsParentEnded()
    {
        var listed = SystemProcessList.Every() ?? throw new InvalidOperationException("Windows' list of every process could not be read");
        var self = listed.First(process => process.Id == Environment.ProcessId);
        var parent = listed.First(process => process.Id == self.ParentId);

        using var root = Process.GetProcessById(parent.Id);
        using var ended = new EndedProcesses(new ClockStepped(self.Id, self.Created - parent.Created + TimeSpan.TicksPerHour));

        try
        {
            Containment.EndTree(root, group: false, ended);
            return "ended";
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("holds this very process", StringComparison.Ordinal))
        {
            return "refused";
        }
    }

    /// <summary>
    /// A creator and the child Windows names as made by it are ordered by their sequence numbers where both were read, so a
    /// step of the clock between their creations - a child's creation time set before its creator's - never makes a child
    /// of the tree look made by an earlier holder of its creator's id; and by their creation times where either sequence
    /// number was not.
    /// </summary>
    [Fact]
    public void ACreatorAndItsChild_AreOrderedByTheirSequenceNumbers_ByTheirCreationTimesWhereEitherIsUnread()
    {
        var creator = new CreationOrder(Created: 200, Sequence: 7);

        Assert.Equal(
            (false, true, true, false, true, false),
            (new CreationOrder(Created: 100, Sequence: 8).MadeBefore(creator),
                new CreationOrder(Created: 300, Sequence: 6).MadeBefore(creator),
                new CreationOrder(Created: 100, Sequence: null).MadeBefore(creator),
                new CreationOrder(Created: 300, Sequence: null).MadeBefore(creator),
                new CreationOrder(Created: 100, Sequence: 8).MadeBefore(creator with { Sequence = null }),
                creator.MadeBefore(creator)));
    }

    /// <summary>
    /// Windows gives every process a sequence number as it creates it, read from a handle that asks when the process was
    /// created: this process's, and a higher one for a child it starts after it - what the walk of a tree and the chain of
    /// a process's parents order a creator and its child by (<see cref="CreationOrder"/>), on every Windows the suite runs.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void EveryProcess_HoldsASequenceNumber_AChildAHigherOneThanTheProcessThatMadeIt()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "a process's sequence number is Windows'.");

        using var self = Process.GetCurrentProcess();
        using var child = Process.Start(TestHost.StartOf(Child("sleep", "300000")))!;

        try
        {
            var (parent, made) = (Containment.OrderOf(self.SafeHandle), Containment.OrderOf(child.SafeHandle));

            Assert.True(parent.Sequence is not null && made.Sequence is not null, $"a sequence number went unread: {parent}, {made}");
            Assert.True(parent.MadeBefore(made) && !made.MadeBefore(parent), $"the child {made} was not made after this process {parent}");
        }
        finally
        {
            child.Kill();
        }
    }

    /// <summary>The child's side of <see cref="AContainedChildsJobMember_WhoseOwnSecurityRefusesItsEnd_IsWaitedForAllTheSame"/>.</summary>
    [SupportedOSPlatform("windows")]
    private static async Task<string> AJobMemberRefusingItsEndAsync()
    {
        using var temp = new TempDirectory();
        var go = temp.Combine("go.txt");
        var ends = new SlowEnds();
        var holder = LearnedProcess.None;
        bool? mayEnd = null;

        // The holder needs no handle of this process's got before it refuses: its job ends it whatever this process does.
        File.WriteAllText(go, "go");
        ends.SlowJobs();
        ends.AtFirstAsk(asked => mayEnd = RefusedEnd.MayEnd(asked.Id));

        try
        {
            var result = await new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create(), CliRunner.CliProgram) { Ends = ends }.RunAsync(
                Child("spawn-holder", "exit", "0", "deny-terminate", go, temp.Combine("refused.txt"), "sleep", "300000") with
                {
                    Contained = true,
                    OnOutputLine = line => holder = LearnedProcess.In(line, "holder=") ?? holder,
                },
                CancellationToken.None).WaitAsync(LongBound);

            // The member refused its end while it was kept, and the job's end was held back: what this test is about happened.
            return $"exit {result.ExitCode}, timed out {result.TimedOut}, output {(result.StandardOutput == $"holder={holder}\n" ? "its holder" : result.StandardOutput)}, "
                + $"output held {result.OutputHeld ?? "by nothing"}, refused {mayEnd == false}, held back {ends.HeldBack}, holder gone {!RefusedEnd.Stands(holder)}";
        }
        finally
        {
            RefusedEnd.End(holder);
        }
    }

    /// <summary>The child's side of <see cref="ATreeWhoseProcessesRefuseTheirEnd_HasEveryOtherProcessOfItEnded_EachRefusalSaidOnce"/>.</summary>
    [SupportedOSPlatform("windows")]
    private static async Task<string> ATreeRefusingEveryRightAsync()
    {
        using var temp = new TempDirectory();
        var (go, rootRefused, middleRefused, last) = (temp.Combine("go.txt"), temp.Combine("root.txt"), temp.Combine("middle.txt"), temp.Combine("last.txt"));

        File.WriteAllText(go, "go");

        // The root refuses every right, its child does not; that child's child refuses every right, and has a child of its own.
        var start = TestHost.StartOf(
            Child("deny-everything", go, rootRefused, "spawn-holder", "sleep", "300000", "spawn-holder", "sleep", "300000", "deny-everything", go, middleRefused, "spawn-grandchild", last, "300000"));
        start.RedirectStandardOutput = true;

        using var root = Process.Start(start)!;
        var (middle, holder) = (LearnedProcess.None, LearnedProcess.None);

        try
        {
            var (middleId, holderId) = ((int?)null, (int?)null);
            TestWaits.Until(() => (middleId = TestFiles.IdWritten(middleRefused)) is not null && (holderId = TestFiles.IdWritten(last)) is not null, () => $"the tree of {root.Id} never stood");

            middle = LearnedProcess.Of(middleId!.Value);
            holder = LearnedProcess.Of(holderId!.Value);

            var refusing = !RefusedEnd.MayEnd(root.Id) && !RefusedEnd.MayEnd(middle.Id);

            using var byItsId = Process.GetProcessById(root.Id);
            using var ended = new EndedProcesses(ProcessEnds.Machine);

            var raised = Assert.Throws<AggregateException>(() => Containment.EndTree(byItsId, group: false, ended));
            var said = string.Join(" | ", raised.InnerExceptions.Select(failure => failure.Message))
                .Replace($"pid {root.Id} could", "pid {root} could", StringComparison.Ordinal)
                .Replace($"pid {middle.Id} could", "pid {middle} could", StringComparison.Ordinal);
            var kept = $"{ended.Kept(root.Id) is not null} {ended.Kept(middle.Id) is not null} {ended.Kept(holder.Id) is not null}";

            await ended.GoneAsync("what of the tree could be ended to go", _ => { }, TimeProvider.System).WaitAsync(LongBound);

            return $"refused {refusing}, said {said}, kept {kept}, holder gone {!holder.Running}";
        }
        finally
        {
            holder.TryEnding();
            RefusedEnd.End(middle);

            try
            {
                root.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is InvalidOperationException or AggregateException)
            {
                // Gone already, or a process of its tree going.
            }
        }
    }

    /// <summary>The child's side of <see cref="ABoundChildsProgram_WhoseOwnSecurityRefusesItsEnd_IsEndedAtItsLimit_ByTheHandleItsStepCreatedItWith"/>.</summary>
    [SupportedOSPlatform("windows")]
    private static async Task<string> ABoundProgramRefusingItsEndAsync()
    {
        using var temp = new TempDirectory();
        var (held, refused) = (temp.Combine("held.txt"), temp.Combine("refused.txt"));
        var clock = new TimerClock();
        var learned = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var limit = TimeSpan.FromMinutes(1);
        Process? program = null;

        try
        {
            var run = new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create(), CliRunner.CliProgram) { Clock = clock }.RunAsync(
                Child("say-pid-then", "deny-terminate", held, refused, "sleep", "300000") with
                {
                    Bound = true,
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

            var id = await learned.Task.WaitAsync(LongBound);

            // Opened before the program refuses its end, a handle keeps every right it was granted.
            program = Process.GetProcessById(id);
            _ = program.SafeHandle;
            File.WriteAllText(held, "held");

            TestWaits.Until(() => File.Exists(refused), () => $"the program {id} never refused its end");

            var refusing = !RefusedEnd.MayEnd(id);

            clock.Advance(limit);

            var result = await run.WaitAsync(LongBound);

            return $"refused {refusing}, timed out {result.TimedOut}, output {(result.StandardOutput == $"pid={id}\n" ? "its id" : result.StandardOutput)}, "
                + $"output held {result.OutputHeld ?? "by nothing"}, unended {result.Uncontained ?? "nothing"}, program gone {program.HasExited}";
        }
        finally
        {
            if (program is { HasExited: false })
            {
                program.Kill();
            }

            program?.Dispose();
        }
    }

    /// <summary>
    /// What a contained child's session holds that refuses to be asked to end, made to once what is left of the child's
    /// time limit has passed at the child's own end, has gone before the end of the child's output is looked for, on Linux
    /// and macOS: a killed process's end runs after the kill is answered, and a member still ending then - still holding
    /// the output it inherited - was taken for a process the child left running. The slow end of the group the member is
    /// killed with is stood in for: it ends only once the runner first asks whether what the session's end killed has
    /// gone. The clock the bound is measured by is moved past it once the session's wait for what it asked to end has
    /// begun.
    /// </summary>
    [Fact]
    public async Task AContainedChildsSessionMadeToEndAtItsBound_HasGoneBeforeTheEndOfItsOutputIsLookedFor()
    {
        Assert.SkipWhen(
            OperatingSystem.IsWindows(),
            "a session is the C library's; on Windows a contained child's job is ended at once (AContainedChildsJob_OnWindows_HasGoneBeforeTheEndOfItsOutputIsLookedFor).");

        var cancellationToken = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var clock = new TimerClock();
        var ends = new SlowEnds();
        var learned = new TaskCompletionSource<LearnedProcess>(TaskCreationOptions.RunContinuationsAsynchronously);
        var holder = LearnedProcess.None;
        var limit = TimeSpan.FromHours(1);

        ends.SlowGroups();

        try
        {
            // A table that reads nothing of the child's: what the session holds is found by its group, which needs none,
            // and no program is started on the clock the test moves.
            var run = new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create(), CliRunner.CliProgram, new QuietProcessTable()) { Clock = clock, Ends = ends }.RunAsync(
                Child("spawn-holder", "exit", "0", "ignore-term-and-sleep", "300000", temp.Combine("ready.txt")) with
                {
                    Contained = true,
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

            holder = await learned.Task.WaitAsync(LongBound, cancellationToken);

            // The child's limit, and the session's wait for what it asked to end, which refuses.
            await clock.WaitingAsync(2).WaitAsync(LongBound, cancellationToken);
            clock.Advance(limit);

            var result = await run.WaitAsync(LongBound, cancellationToken);

            Assert.Equal(
                (0, false, $"holder={holder}\n", (string?)null, (string?)null),
                (result.ExitCode, result.TimedOut, result.StandardOutput, result.OutputHeld, result.Uncontained));

            // The group's end was held back: what this test is about happened.
            Assert.Equal(1, ends.HeldBack);
            Assert.False(holder.Running, $"the holder {holder} outlived the session's end that killed it");
        }
        finally
        {
            holder.TryEnding();
        }
    }

    /// <summary>
    /// A member of a group that is ended which the group's listing does not show - one <c>/proc</c> hides, or whose reading
    /// failed - is killed with the group, on Linux and macOS, never left held still: the group is held still as one before
    /// it is listed, and killed as one once what it is listed to hold is kept. The member here is no descendant of the
    /// group's leader - the walk of its tree never meets it - and the listing is stood in for, leaving it out.
    /// </summary>
    [Fact]
    public async Task AGroupsMemberItsListingMisses_IsKilledWithTheGroup_NeverLeftHeldStill()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a process group is the C library's; on Windows a tree is ended by its handles and a job by itself.");

        var cancellationToken = TestContext.Current.CancellationToken;
        using var leader = Process.Start(TestHost.StartOf(Child("own-group-and-sleep", "300000")))!;
        var missed = 0;

        try
        {
            TestWaits.Until(() => GroupOf(leader.Id) == leader.Id, () => $"the process {leader.Id} never led a group of its own");

            missed = Unreaped.Spawn("/bin/sleep", leader.Id, "sleep", "300");

            Assert.Equal(leader.Id, GroupOf(missed));

            using (var ended = new EndedProcesses(new ListingMisses(missed)))
            {
                Containment.EndTree(leader, group: true, ended);
                await ended.GoneAsync("the group's leader to go", _ => { }, TimeProvider.System).WaitAsync(LongBound, cancellationToken);
            }

            // Its parent is this process, which has not reaped it: killed, it is a zombie; held still, it would be stopped.
            TestWaits.Until(() => ProcessGoing.HasEnded(missed), () => $"the member {missed} the listing missed was left held still");
        }
        finally
        {
            if (missed != 0)
            {
                Unreaped.Reap(missed);
            }

            if (!leader.HasExited)
            {
                leader.Kill();
            }
        }
    }

    /// <summary>
    /// A zombie nobody reaps in a group asked to end never holds the wait for it, on Linux and macOS: once its leader has
    /// gone the zombie is all the group holds, and a zombie has ended - its descriptors closed - whether or not anything
    /// ever reaps it, so the end goes on to its kill long before the bound, which the clock it is measured by never reaches.
    /// The zombie is this process's child, never reaped until the test ends, in the leader's group.
    /// </summary>
    [Fact]
    public async Task AZombieNobodyReapsInAGroupAskedToEnd_NeverHoldsTheWaitForIt()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a process group is the C library's, and Windows keeps no zombie.");

        var cancellationToken = TestContext.Current.CancellationToken;
        using var leader = Process.Start(TestHost.StartOf(Child("own-group-and-sleep", "300000")))!;
        var zombie = 0;

        try
        {
            TestWaits.Until(() => GroupOf(leader.Id) == leader.Id, () => $"the process {leader.Id} never led a group of its own");

            zombie = Unreaped.Spawn("/bin/sh", leader.Id, "sh", "-c", "exit 0");

            TestWaits.Until(() => ProcessGoing.HasEnded(zombie), () => $"the process {zombie} never ended");

            var table = ProcessTableFactory.Create(new HostPlatform(), ContainingRunner());
            var ending = await Containment.EndSessionAsync(leader.Id, table.ReadAsync, TimeSpan.FromHours(1), _ => { }, new TimerClock(), ProcessEnds.Machine, group: true)
                .WaitAsync(LongBound, cancellationToken);

            Assert.Equal(new HeldEnding(Found: true, null), ending);
            Assert.True(leader.WaitForExit(LongBound.Span), $"the leader {leader.Id} outlived its group's end");
        }
        finally
        {
            if (zombie != 0)
            {
                Unreaped.Reap(zombie);
            }

            if (!leader.HasExited)
            {
                leader.Kill();
            }
        }
    }

    /// <summary>
    /// Whether a group asked to end has ended is the system's own word on each member it lists - gone, or a zombie - and on
    /// macOS that word alone: a group whose member is still in its exit, which macOS's signal to a group passes over, has
    /// not ended though nothing in it can be signalled, and an empty listing there is its end, the listing hiding none,
    /// the signal deciding only where nothing could be listed. On Linux a group nothing in it can be signalled has ended,
    /// and an empty listing of one that can be is no end, since <c>/proc</c> may hide a member. Asked of the rule itself,
    /// the system named and each member's end stood in for - 1 still in its exit, 2 a zombie - since no process can be made
    /// to stay in its exit on demand.
    /// </summary>
    [Theory]
    [InlineData(PlatformId.MacOs, "1", false, false)]
    [InlineData(PlatformId.MacOs, "1,2", true, false)]
    [InlineData(PlatformId.MacOs, "2", false, true)]
    [InlineData(PlatformId.MacOs, "", true, true)]
    [InlineData(PlatformId.MacOs, null, false, true)]
    [InlineData(PlatformId.MacOs, null, true, false)]
    [InlineData(PlatformId.Linux, "", true, false)]
    [InlineData(PlatformId.Linux, "1", true, false)]
    [InlineData(PlatformId.Linux, "2", true, true)]
    [InlineData(PlatformId.Linux, "1", false, true)]
    [InlineData(PlatformId.Linux, null, true, false)]
    public void AGroupAskedToEnd_HasEnded_AsTheSystemSaysEachMemberItListsHas(PlatformId system, string? listed, bool signalled, bool ended)
    {
        IReadOnlyList<int>? members = listed is null ? null : [.. listed.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(id => int.Parse(id, CultureInfo.InvariantCulture))];

        Assert.Equal(ended, ProcessGoing.GroupHasEnded(system, () => members, () => signalled, member => member == 2));
    }

    /// <summary>
    /// A process of a tree the system lists past its last reference - a zombie here, as on macOS is one still in its exit,
    /// which nothing can take a reference to while it closes what it held - is held and kept as what the stop ended, on
    /// Linux and macOS: its start is read all the same, so it is waited for until it has gone, never passed over as one
    /// whose start cannot be read. The zombie is the child of the tree's root, which never reaps it.
    /// </summary>
    [Fact]
    public async Task AProcessOfATreeTheSystemListsPastItsLastReference_IsKeptAsWhatTheStopEnded()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows keeps no zombie: a process's handle is signalled once it has run down.");

        var cancellationToken = TestContext.Current.CancellationToken;
        var start = TestHost.StartOf(Child("spawn-zombie-and-sleep", "300000"));

        start.RedirectStandardOutput = true;

        using var root = Process.Start(start)!;

        try
        {
            var said = await root.StandardOutput.ReadLineAsync(cancellationToken).AsTask().WaitAsync(LongBound, cancellationToken);

            Assert.StartsWith("zombie=", said, StringComparison.Ordinal);

            var zombie = int.Parse(said!["zombie=".Length..], CultureInfo.InvariantCulture);

            using (var ended = new EndedProcesses(ProcessEnds.Machine))
            {
                Containment.EndTree(root, group: false, ended);

                Assert.Equal(zombie, ended.Kept(zombie)?.Id);

                await ended.GoneAsync("the tree to go", _ => { }, TimeProvider.System).WaitAsync(LongBound, cancellationToken);
            }

            Assert.True(root.WaitForExit(LongBound.Span), $"the root {root.Id} outlived the end of its tree");
        }
        finally
        {
            if (!root.HasExited)
            {
                root.Kill(entireProcessTree: true);
            }
        }
    }

    /// <summary>
    /// The chain of what this process descends from, where a process of it is handed on while it is read - this one's
    /// parent ends after it was read, this process is handed to the process above it, and the parent's id is given to a
    /// process under another tree before that id's own parent is read - is read again from this process, never through the
    /// id given out since: what the reading names then is the chain this process stands in. No system can be made to hand
    /// a process on between two reads on demand, so the reading is stood in for.
    /// </summary>
    [Fact]
    public void TheChainThisProcessStandsIn_WhereAProcessOfItIsHandedOnAsItIsRead_IsReadAgain_NeverThroughAnIdGivenOutSince()
    {
        var parents = new Parents(
            new() { [10] = 20, [20] = 30, [30] = 1, [1] = 0 },
            afterFirst: now =>
            {
                now[10] = 30;
                now[20] = 99;
                now[99] = 98;
                now[98] = 1;
            });

        var chain = Containment.TheCallersChain(10, parents.Of);

        Assert.Equal([10, 30, 1], chain);
        Assert.DoesNotContain(99, chain);
    }

    /// <summary>
    /// The chain of what this process descends from, where nothing of it changes as it is read, is read to its top - the
    /// process whose parent is none - each parent as the reading names it; and where a parent's own parent cannot be read,
    /// it ends at that parent, read once.
    /// </summary>
    [Fact]
    public void TheChainThisProcessStandsIn_WhereNothingOfItChanges_IsReadToItsTop_OrToAParentThatCannotBeRead()
    {
        var stable = new Parents(new() { [10] = 20, [20] = 30, [30] = 1, [1] = 0 });
        var unreadable = new Parents(new() { [10] = 20, [20] = null });

        Assert.Equal([10, 20, 30, 1], Containment.TheCallersChain(10, stable.Of));
        Assert.Equal([10, 20], Containment.TheCallersChain(10, unreadable.Of));
        Assert.Equal(3, unreadable.Reads);
    }

    /// <summary>
    /// A reading of each process's parent that stands in for the system's: <c>now</c> answers each, and <c>afterFirst</c>
    /// changes it once the first reading has been answered - a process of the chain handed on between two reads.
    /// </summary>
    private sealed class Parents(Dictionary<int, int?> now, Action<Dictionary<int, int?>>? afterFirst = null)
    {
        /// <summary>How many parents were read.</summary>
        public int Reads { get; private set; }

        /// <summary>The parent <paramref name="id"/> stands under now; <see langword="null"/> where it cannot be read.</summary>
        public int? Of(int id)
        {
            var parent = now.GetValueOrDefault(id);

            if (Reads++ == 0)
            {
                afterFirst?.Invoke(now);
            }

            return parent;
        }
    }

    /// <summary>
    /// A zombie a test learned of is not running, on Linux and macOS: it has ended as the harness counts an end
    /// (<see cref="ProcessGoing.HasEnded"/>), whatever its id still answers - so no assertion after a stop races the system's
    /// reaping of what the stop killed. The zombie is the child of a process that never reaps it.
    /// </summary>
    [Fact]
    public async Task AZombieATestLearnedOf_IsNotRunning_AsTheHarnessCountsAnEnd()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows keeps no zombie: a process's handle is signalled once it has run down.");

        var cancellationToken = TestContext.Current.CancellationToken;
        var start = TestHost.StartOf(Child("spawn-zombie-and-sleep", "300000"));

        start.RedirectStandardOutput = true;

        using var root = Process.Start(start)!;

        try
        {
            var said = await root.StandardOutput.ReadLineAsync(cancellationToken).AsTask().WaitAsync(LongBound, cancellationToken);
            var zombie = LearnedProcess.In(said ?? string.Empty, "zombie=");

            Assert.True(zombie is { Stamp: not null }, $"the root never named a zombie whose start could be read: '{said}'");
            Assert.False(zombie.Value.Running, $"the zombie {zombie} was taken for a process that runs");
        }
        finally
        {
            if (!root.HasExited)
            {
                root.Kill(entireProcessTree: true);
            }
        }
    }

    /// <summary>
    /// A session's end asked from inside what it would end - by a process in the session, or in the group where a group is
    /// ended, or by one that made a session or a group of its own and still descends from the leader - signals nothing and
    /// holds nothing still, on Linux and macOS: it answers that it holds this very process, nothing of it reached, and the
    /// caller and the leader run on after - the caller to say so, the leader to say the caller's end and stand. Every process
    /// here is the test's own - the leader a child it starts, in a session or a group of its own, the caller that leader's -
    /// so an end that acted on its caller could stop or end those two alone; the wait is bounded, and both are ended on every
    /// path.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ASessionsEnd_FromInsideWhatItWouldEnd_SignalsNothing_AndSaysItHoldsThisVeryProcess(bool group, bool apart)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a session's or a group's end is Linux's and macOS's: a child there is held in a job.");

        var kind = group ? "group" : "session";
        var held = group ? "the process group a child apart from the terminal led" : "the contained child's session";
        var (lines, leader, caller) = await FromInsideAsync(Child("lead-then", kind, "spawn-holder", "outlive", "300000", "end-own-leader", kind, apart ? "apart" : "inside"));

        Assert.Equal(
            [
                "after=0",
                $"caller={caller}",
                $"ending=Found=True HoldsThisProcess=True: {held} ({leader}) holds this very process (pid {caller}), in it or in its leader's tree, "
                    + "and no process ends what it runs in: nothing in it was signalled",
                $"holder={caller}",
            ],
            lines);
    }

    /// <summary>
    /// Runs <paramref name="request"/> - a leader, which starts a caller inside what it leads and outlives it, saying
    /// <c>holder=</c>, then <c>after=</c> once the caller has ended - until the leader says <c>after=</c>, within the long
    /// bound: every line said, in order of the text, the leader's id, and the caller's. The leader is asserted still standing;
    /// the caller and the leader are both ended, whatever happened, on every path.
    /// </summary>
    internal static async Task<(string[] Lines, int Leader, LearnedProcess Caller)> FromInsideAsync(ProcessRequest request)
    {
        var start = TestHost.StartOf(request);
        var lines = new List<string>();
        var caller = LearnedProcess.None;
        var told = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;

        using var leader = Process.Start(start)!;

        try
        {
            leader.OutputDataReceived += (_, line) =>
            {
                lock (lines)
                {
                    if (line.Data is not { } said)
                    {
                        _ = told.TrySetResult(false);
                        return;
                    }

                    lines.Add(said);
                    caller = LearnedProcess.In(said, "caller=") ?? LearnedProcess.In(said, "holder=") ?? caller;

                    if (said.StartsWith("after=", StringComparison.Ordinal))
                    {
                        _ = told.TrySetResult(true);
                    }
                }
            };

            leader.ErrorDataReceived += (_, line) =>
            {
                lock (lines)
                {
                    if (line.Data is { } said)
                    {
                        lines.Add($"error: {said}");
                    }
                }
            };

            leader.BeginOutputReadLine();
            leader.BeginErrorReadLine();

            var after = await told.Task.WaitAsync(LongBound, TestContext.Current.CancellationToken);

            lock (lines)
            {
                Assert.True(after, $"the leader ended before it said the caller's end: {string.Join(" | ", lines)}");
                Assert.False(leader.HasExited, $"the leader {leader.Id} was ended by an end asked from inside what it leads");

                return ([.. lines.Order(StringComparer.Ordinal)], leader.Id, caller);
            }
        }
        finally
        {
            lock (lines)
            {
                caller.TryEnding();
            }

            if (!leader.HasExited)
            {
                leader.Kill(entireProcessTree: true);
                leader.WaitForExit(LongBound.Span);
            }
        }
    }

    /// <summary>
    /// A child the system lists that no process answers the hold for yet - one being created, or one in its exit, can be
    /// listed while nothing answers to its id - is asked again, never dropped as gone on that answer alone, on Linux and
    /// macOS: it is held, and ended with its tree. No real child can be made to answer so on demand: the hold of the child is
    /// stood in for, answering three times that no process carries its id before it holds it.
    /// </summary>
    [Fact]
    public async Task AChildTheSystemListsThatNoHoldAnswersYet_IsAskedAgain_UntilItIsHeldAndEnded()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a hold is SIGSTOP; on Windows each process is ended as it is found, by its handle.");

        var cancellationToken = TestContext.Current.CancellationToken;
        var start = TestHost.StartOf(Child("spawn-holder", "sleep", "300000", "sleep", "300000"));
        var holder = LearnedProcess.None;

        start.RedirectStandardOutput = true;

        using var parent = Process.Start(start)!;

        try
        {
            var said = await parent.StandardOutput.ReadLineAsync(cancellationToken).AsTask().WaitAsync(LongBound, cancellationToken);

            holder = LearnedProcess.In(said ?? string.Empty, "holder=") ?? LearnedProcess.None;

            Assert.True(holder.Running, $"the child never named its holder: '{said}'");

            var ends = new UnansweredAtFirst(holder.Id, times: 3);

            using (var ended = new EndedProcesses(ends))
            {
                Containment.EndTree(parent, group: false, ended);
                await ended.GoneAsync("the tree to go", _ => { }, TimeProvider.System).WaitAsync(LongBound, cancellationToken);
            }

            Assert.Equal(3, ends.Unanswered);
            Assert.False(holder.Running, $"the child {holder} no hold answered at first was left running");
            Assert.True(parent.WaitForExit(LongBound.Span), $"the parent {parent.Id} outlived the end of its tree");
        }
        finally
        {
            holder.TryEnding();

            if (!parent.HasExited)
            {
                parent.Kill(entireProcessTree: true);
            }
        }
    }

    /// <summary>
    /// The machine's ends, but for the hold of the process <c>unanswered</c> names, which answers that no process carries
    /// its id the first <c>times</c> it is asked, and holds it after: a child the system lists that cannot be signalled yet.
    /// </summary>
    private sealed class UnansweredAtFirst(int unanswered, int times) : ProcessEnds
    {
        /// <summary>ESRCH: what a hold answers where no process carries the id.</summary>
        private const int NoSuchProcess = 3;

        /// <summary>How many holds of it were answered so.</summary>
        public int Unanswered { get; private set; }

        public override int Hold(int id)
        {
            if (id == unanswered && Unanswered < times)
            {
                Unanswered++;
                return NoSuchProcess;
            }

            return base.Hold(id);
        }
    }

    /// <summary>The machine's ends, but for a listing of a group that leaves out the process <c>missed</c> names: a member <c>/proc</c> hides, or whose reading failed.</summary>
    private sealed class ListingMisses(int missed) : ProcessEnds
    {
        public override IReadOnlyList<int>? Members(int group) => base.Members(group)?.Where(member => member != missed).ToList();
    }

    /// <summary>
    /// A contained child that is stopped takes with it what it left outside its tree, at once, on
    /// every system: a holder of the output whose parent has gone, which no walk of the child's tree
    /// reaches, is ended by the job on Windows and by the session on Linux and macOS - and the run
    /// does not wait for it.
    /// </summary>
    [Fact]
    public async Task AContainedChild_Stopped_EndsWhatItLeftOutsideItsTree_AndTheOutputItHeldEnds()
    {
        var holder = LearnedProcess.None;

        try
        {
            var (raised, since) = await RunAndStopOn(
                Child("spawn-orphan-holder", "300000") with
                {
                    Contained = true,
                    OnOutputLine = line => holder = LearnedProcess.In(line, "holder=") ?? holder,
                },
                line => string.Equals(line, "orphaned", StringComparison.Ordinal));

            Assert.IsType<ProcessStoppedException>(raised);
            Assert.NotEqual(0, holder.Id);
            Assert.True(holder.AwaitGone(), $"the holder {holder} outlived the stopped child's container");
            Assert.True(since < TimeSpan.FromMinutes(1), $"the stopped run waited {since} for the holder's end");
        }
        finally
        {
            holder.TryEnding();
        }
    }

    /// <summary>
    /// A contained child stopped on Linux and macOS is ended through its session, which reaches what
    /// a tree-walk cannot: the sleeper this child started through a middle that has gone is no one's
    /// child, and ends with the session when the run is stopped.
    /// </summary>
    [Fact]
    public async Task AContainedChild_StoppedOnLinuxAndMacOS_EndsItsWholeSession()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the session's end by signal is the C library's; on Windows the job ends, which AContainedChild_Stopped_EndsWhatItLeftOutsideItsTree_AndTheOutputItHeldEnds holds.");

        var orphan = LearnedProcess.None;

        try
        {
            var (raised, _) = await RunAndStopOn(
                Child("spawn-orphan-and-sleep", "300000", "300000") with { Contained = true },
                line => (orphan = LearnedProcess.In(line, "orphan=") ?? orphan).Id != 0);

            Assert.IsType<ProcessStoppedException>(raised);
            Assert.True(orphan.AwaitGone(), $"the sleeper {orphan} outlived the session that held it");
        }
        finally
        {
            orphan.TryEnding();
        }
    }

    /// <summary>
    /// A contained child's descendant that moved to a group of its own - as <c>timeout</c> does - is
    /// ended with it at a stop on Linux and macOS: the session holds it, read before anything is
    /// signalled. Signalled first, the child's group ended the child, the descendant was handed to
    /// another parent, and a walk of the tree afterwards found nothing to end while the descendant
    /// held the output.
    /// </summary>
    [Fact]
    public async Task AContainedChildsDescendantInAGroupOfItsOwn_IsEndedWithItAtAStop_OnLinuxAndMacOS()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "groups are the C library's; on Windows every descendant is born in the job, which AContainedChild_Stopped_EndsWhatItLeftOutsideItsTree_AndTheOutputItHeldEnds holds.");

        var holder = LearnedProcess.None;

        try
        {
            var (raised, since) = await RunAndStopOn(
                Child("spawn-holder", "sleep", "300000", "own-group-and-sleep", "300000") with { Contained = true },
                line => (holder = LearnedProcess.In(line, "holder=") ?? holder).Id != 0);

            Assert.IsType<ProcessStoppedException>(raised);
            Assert.True(holder.AwaitGone(), $"the descendant {holder} in a group of its own outlived the stop");
            Assert.True(since < TimeSpan.FromMinutes(1), $"the stopped run waited {since} for the descendant's end");
        }
        finally
        {
            holder.TryEnding();
        }
    }

    /// <summary>
    /// A contained child's descendant that made a session of its own while its parent stands - a daemonizing helper - is
    /// ended with the child's session at a stop on Linux and macOS, through the child's tree as the process table names
    /// each parent (<see cref="SampledProcess.ParentId"/>), whatever a clock says of their starts: the table here dates
    /// every process in the reverse of the order it started in, as a clock stepped back between their starts - macOS's
    /// are the wall clock's - or the second pass of a fall-back hour would. Cut by a start that reads earlier than its
    /// parent's, the link left the descendant out of what the session's end reached, the child's end handed it on out of
    /// the tree, and it held the output for as long as it lived.
    /// </summary>
    [Fact]
    public async Task AContainedChildsDescendantInASessionOfItsOwn_IsEndedThroughItsTreeAtAStop_WhateverAClockSaysOfTheirStarts()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "sessions are the C library's; on Windows every descendant is born in the job, which AContainedChild_Stopped_EndsWhatItLeftOutsideItsTree_AndTheOutputItHeldEnds holds.");

        var holder = LearnedProcess.None;

        try
        {
            var (raised, _) = await RunAndStopOn(
                Child("spawn-holder", "sleep", "300000", "own-session-and-sleep", "300000") with { Contained = true },
                line => (holder = LearnedProcess.In(line, "holder=") ?? holder).Id != 0,
                ContainingRunner(new StartsReversed(ProcessTableFactory.Create(new HostPlatform(), ContainingRunner()))));

            Assert.IsType<ProcessStoppedException>(raised);
            Assert.True(holder.AwaitGone(), $"the descendant {holder} in a session of its own outlived the stop");
        }
        finally
        {
            holder.TryEnding();
        }
    }

    /// <summary>
    /// A contained child stopped on Linux and macOS is asked to end before it is made to: the signal
    /// that asks comes first, so a program that tidies up on it is given the chance.
    /// </summary>
    [Fact]
    public async Task AContainedChild_StoppedOnLinuxAndMacOS_IsAskedToEndBeforeItIsMade()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the signal that asks is the C library's; Windows ends a job's members at once.");

        using var temp = new TempDirectory();
        var noted = temp.Combine("asked.txt");

        var (raised, _) = await RunAndStopOn(
            Child("note-term-and-sleep", noted, "300000") with { Contained = true },
            line => string.Equals(line, "ready", StringComparison.Ordinal));

        Assert.IsType<ProcessStoppedException>(raised);
        Assert.Equal("asked", File.ReadAllText(noted));
    }

    /// <summary>
    /// What a contained child left that refuses to be asked to end is waited for, told every five minutes, until the run's
    /// own bound - its time limit, an hour here - and killed there, on Linux and macOS: never at five seconds of the code's
    /// own, as once, and never left running. The clock the wait is measured by stands in for the hour.
    /// </summary>
    [Fact]
    public async Task AChildIgnoringSigterm_IsWaitedAndToldUntilTheRunsBound()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the signal that asks is the C library's; Windows ends a job's members at once.");

        var cancellationToken = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var ready = temp.Combine("ready.txt");
        var orphan = LearnedProcess.None;
        var clock = new TimerClock();
        var told = new System.Collections.Concurrent.ConcurrentQueue<string>();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task<ProcessResult> run;

        using (DssHarness.Core.Waiting.Waits.TellingTo(wait => told.Enqueue(wait.Line())))
        {
            run = new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create(), CliRunner.CliProgram) { Clock = clock }.RunAsync(
                Child("spawn-orphan-and-sleep", "300000", "300000", "ignore-term-and-sleep", ready) with
                {
                    Contained = true,
                    Timeout = TimeSpan.FromHours(1),
                    OnOutputLine = line => orphan = LearnedProcess.In(line, "orphan=") ?? orphan,
                },
                stop.Token);
        }

        try
        {
            TestWaits.Until(() => orphan.Id != 0 && File.Exists(ready), () => "the leftover never said it refuses to be asked");
            await stop.CancelAsync();

            // Asked, and waited for: past the five seconds it was once given, and told at five minutes. The clock serves
            // every wait the run makes - the drain of the output the leftover holds among them - so the telling of the
            // session's own wait is waited for, not assumed to be whatever wait the clock's first moves reached: on a
            // busy runner the session's wait can arm its timer only after them, its five minutes unpassed by the moves
            // that came before it armed.
            var toldAt = DateTime.UtcNow + TestBound.Hang.Span;

            while (!told.Any(line => line.StartsWith("has waited 5m00s for the contained child's session", StringComparison.Ordinal)))
            {
                Assert.True(DateTime.UtcNow < toldAt, "the wait for the contained child's session was never told");
                await clock.WaitingAsync().WaitAsync(ClockDrive.Within, cancellationToken);
                clock.Advance(DssHarness.Core.Waiting.Waits.SaidEvery);
            }

            // The clock its waits are counted by is minutes past the five seconds, and the run waits on it again.
            await clock.WaitingAsync().WaitAsync(ClockDrive.Within, cancellationToken);
            Assert.False(run.IsCompleted, "the stop gave up on the leftover before the run's bound");
            Assert.True(orphan.Running, $"the leftover {orphan} was killed before the run's bound");

            // The run's bound reached: made to end.
            clock.Advance(TimeSpan.FromHours(1));

            Assert.IsType<ProcessStoppedException>(await Record.ExceptionAsync(() => run.WaitAsync(LongBound, cancellationToken)));
            Assert.True(orphan.AwaitGone(), $"the leftover {orphan}, refusing to be asked, outlived the run's bound");
        }
        finally
        {
            orphan.TryEnding();
        }
    }

    /// <summary>
    /// What a bound child wrote just before it ended is read to its last character however long the reading takes - here
    /// a line handler slow enough that reading what the pipe held at the child's end takes ten seconds, past the five the
    /// run once read for before it let go of the rest - while what it left running holds the output open.
    /// </summary>
    [Fact]
    public async Task OutputAfterTheChildEnds_IsReadToEof()
    {
        var holder = LearnedProcess.None;
        var lines = new List<string>();

        try
        {
            var result = await ContainingRunner().RunAsync(
                Child("spawn-holder", "flood", "200", "sleep", "300000") with
                {
                    Bound = true,
                    OnOutputLine = line =>
                    {
                        holder = LearnedProcess.In(line, "holder=") ?? holder;
                        Thread.Sleep(TimeSpan.FromMilliseconds(50));

                        lock (lines)
                        {
                            lines.Add(line);
                        }
                    },
                },
                TestContext.Current.CancellationToken).WaitAsync(LongBound, TestContext.Current.CancellationToken);

            Assert.Equal(0, result.ExitCode);
            Assert.Equal(201, lines.Count);
            Assert.Equal(TestChild.FloodLine(199, 100), lines[^1]);
            Assert.NotNull(result.OutputHeld);
        }
        finally
        {
            holder.TryEnding();
        }
    }

    /// <summary>
    /// A child apart from the terminal is stopped as any other child is, by its tree and at once:
    /// it is no contained child, and no grace is given to a program that refuses to be asked - a
    /// leg's build is cancelled as it always was.
    /// </summary>
    [Fact]
    public async Task AChildApartFromTheTerminal_IsStoppedByItsTree_AtOnce()
    {
        using var temp = new TempDirectory();
        var ready = temp.Combine("ready.txt");
        var child = LearnedProcess.None;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        try
        {
            // On a clock that never moves, a grace given to it would never end.
            var run = new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create(), CliRunner.CliProgram) { Clock = new TimerClock() }.RunAsync(
                Child("say-pid-then", "ignore-term-and-sleep", "300000", ready) with
                {
                    ApartFromTerminal = true,
                    Timeout = LongBound.Span,
                    OnOutputLine = line => child = LearnedProcess.In(line, "pid=") ?? child,
                },
                stop.Token);

            TestWaits.Until(() => child.Id != 0 && File.Exists(ready), () => "the child never said it refuses to be asked");

            await stop.CancelAsync();

            Assert.IsType<ProcessStoppedException>(await Record.ExceptionAsync(() => run.WaitAsync(LongBound, TestContext.Current.CancellationToken)));
            Assert.True(child.AwaitGone(), $"the child {child} outlived its stop");
        }
        finally
        {
            child.TryEnding();
        }
    }

    /// <summary>
    /// A session's end reads the process table once, before anything is signalled or held, and reads the system again
    /// once it holds the session's group in place - the system's own listing of every process - never through the table,
    /// on Linux and macOS: on macOS, while a child of a process stands stopped, that process's runtime spins over reaping
    /// its children and holds the lock every start of a program takes, so a table read through <c>ps</c> with the group -
    /// here this process's own child - held never began, the group stood held for good, and every start of every other
    /// test of the suite waited behind it. The leader is this process's child, leading a session of its own and refusing to
    /// be asked to end, so the group is held as the system is read again; it is ended, and the system read once more, in
    /// place, once it has gone.
    /// </summary>
    [Fact]
    public async Task ASessionsEnd_ReadsTheTableOnceBeforeItHoldsAnything_AndTheSystemAgainInPlace()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a session is Linux's and macOS's; Windows ends a job, which needs no table.");

        using var temp = new TempDirectory();
        var ready = temp.Combine("ready");
        using var leader = Process.Start(TestHost.StartOf(Child("lead-then", "session", "ignore-term-and-sleep", "300000", ready)))!;

        try
        {
            TestWaits.Until(() => getsid(leader.Id) == leader.Id && File.Exists(ready), () => $"the process {leader.Id} never led a session of its own refusing to be asked to end");

            var ends = new CountedEnds(ProcessTableFactory.Create(new HostPlatform(), ContainingRunner()));
            var ending = await Containment.EndSessionAsync(leader.Id, ends.Table.ReadAsync, TimeSpan.Zero, _ => { }, TimeProvider.System, ends)
                .WaitAsync(LongBound, TestContext.Current.CancellationToken);

            Assert.Equal(new HeldEnding(Found: true, null), ending);
            Assert.Equal([0], ends.HeldAtEachReading);
            Assert.Equal([1, 1], ends.HeldAtEachListing);
            Assert.True(leader.WaitForExit(LongBound.Span), $"the leader {leader.Id} outlived its session's end");
        }
        finally
        {
            if (!leader.HasExited)
            {
                leader.Kill();
            }
        }
    }

    /// <summary>
    /// A process of a group's tree that left the group - here into a group of its own - and refuses to be asked to end is
    /// still ended by the group's end, on Linux and macOS: the first reading finds it in the standing leader's tree, and once
    /// the group is held it is told from a later process given its id by its start, read in place as that reading was
    /// taken. No listing of every process read after the first names it here - none could tell it, below a leader that may
    /// have gone, from a later holder of its id - so its start alone reaches it.
    /// </summary>
    [Fact]
    public async Task AProcessOfAGroupsTreeThatLeftTheGroupAndRefusesToEnd_IsEndedByItsStart()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a group is Linux's and macOS's; Windows ends a job.");

        var cancellationToken = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var ready = temp.Combine("ready");
        var start = TestHost.StartOf(Child("lead-then", "group", "spawn-holder", "sleep", "300000", "lead-then", "group", "ignore-term-and-sleep", "300000", ready));
        var holder = LearnedProcess.None;

        start.RedirectStandardOutput = true;

        using var leader = Process.Start(start)!;

        try
        {
            var said = await leader.StandardOutput.ReadLineAsync(cancellationToken).AsTask().WaitAsync(LongBound, cancellationToken);

            holder = LearnedProcess.In(said ?? string.Empty, "holder=") ?? LearnedProcess.None;

            TestWaits.Until(
                () => GroupOf(leader.Id) == leader.Id && GroupOf(holder.Id) == holder.Id && File.Exists(ready),
                () => $"the leader {leader.Id} never led a group with its holder {holder} in a group of its own refusing to be asked to end: '{said}'");

            var ending = await Containment.EndSessionAsync(
                leader.Id,
                ProcessTableFactory.Create(new HostPlatform(), ContainingRunner()).ReadAsync,
                TimeSpan.Zero,
                _ => { },
                TimeProvider.System,
                new Hiding(holder.Id),
                group: true).WaitAsync(LongBound, cancellationToken);

            Assert.Equal(new HeldEnding(Found: true, null), ending);
            Assert.True(holder.AwaitGone(), $"the holder {holder}, in the group's tree, outlived the group's end");
            Assert.True(leader.WaitForExit(LongBound.Span), $"the leader {leader.Id} outlived its group's end");
        }
        finally
        {
            holder.TryEnding();

            if (!leader.HasExited)
            {
                leader.Kill();
            }
        }
    }

    /// <summary>
    /// A group's end holds what a member started before its own hold, on Linux and macOS: the system is read again round by
    /// round until a round takes none. Here the leader, refusing to be asked to end, leads a group, and its child leads one
    /// of its own with a child of its own in it - both outside the group; the process table is read as before either
    /// started, and the first listing of every process lacks the grandchild - as one the child started after that listing
    /// was read would. The round that holds the child is followed by one that finds the grandchild below it, held and ended
    /// with the rest; read once, the grandchild was left running, outside the group, where nothing read after the kill finds
    /// it.
    /// </summary>
    [Fact]
    public async Task AGroupsEnd_HoldsWhatAMemberStartedBeforeItsOwnHold_ReadingTheSystemUntilARoundTakesNone()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a group is Linux's and macOS's; Windows ends a job.");

        var cancellationToken = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var ready = temp.Combine("ready");
        var start = TestHost.StartOf(Child(
            "lead-then", "group", "spawn-holder", "ignore-term", "300000", "lead-then", "group", "spawn-holder", "sleep", "300000", "ignore-hup-and-sleep", "300000", ready));
        var (child, grandchild) = (LearnedProcess.None, LearnedProcess.None);

        start.RedirectStandardOutput = true;

        using var leader = Process.Start(start)!;

        try
        {
            (child, grandchild) = await TwoHoldersAsync(leader, cancellationToken);

            var ending = await Containment.EndSessionAsync(
                leader.Id,
                new Unseen(ProcessTableFactory.Create(new HostPlatform(), ContainingRunner()), [child.Id, grandchild.Id]).ReadAsync,
                TimeSpan.Zero,
                _ => { },
                TimeProvider.System,
                new ListedLate(grandchild.Id),
                group: true).WaitAsync(LongBound, cancellationToken);

            Assert.Equal(new HeldEnding(Found: true, null), ending);
            Assert.True(child.AwaitGone(), $"the child {child}, leading a group of its own, outlived the group's end");
            Assert.True(grandchild.AwaitGone(), $"the grandchild {grandchild}, missing from the first listing of every process, outlived the group's end");
            Assert.True(leader.WaitForExit(LongBound.Span), $"the leader {leader.Id} outlived its group's end");
        }
        finally
        {
            grandchild.TryEnding();
            child.TryEnding();

            if (!leader.HasExited)
            {
                leader.Kill();
            }
        }
    }

    /// <summary>
    /// A group's end holds what a process of the leader's tree outside the group started after the first reading, on Linux
    /// and macOS: each round holds every child of what is held. Here the leader, refusing to be asked to end, leads a group,
    /// and its child leads one of its own with a child of its own in it; the process table is read as before either
    /// started, so neither is in the first reading - nor in the group - and both are found below the held leader and ended.
    /// </summary>
    [Fact]
    public async Task AGroupsEnd_HoldsWhatItsTreeStartedOutsideTheGroupAfterTheFirstReading()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a group is Linux's and macOS's; Windows ends a job.");

        var cancellationToken = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var ready = temp.Combine("ready");
        var start = TestHost.StartOf(Child(
            "lead-then", "group", "spawn-holder", "ignore-term", "300000", "lead-then", "group", "spawn-holder", "sleep", "300000", "ignore-hup-and-sleep", "300000", ready));
        var (child, grandchild) = (LearnedProcess.None, LearnedProcess.None);

        start.RedirectStandardOutput = true;

        using var leader = Process.Start(start)!;

        try
        {
            (child, grandchild) = await TwoHoldersAsync(leader, cancellationToken);

            var ending = await Containment.EndSessionAsync(
                leader.Id,
                new Unseen(ProcessTableFactory.Create(new HostPlatform(), ContainingRunner()), [child.Id, grandchild.Id]).ReadAsync,
                TimeSpan.Zero,
                _ => { },
                TimeProvider.System,
                ProcessEnds.Machine,
                group: true).WaitAsync(LongBound, cancellationToken);

            Assert.Equal(new HeldEnding(Found: true, null), ending);
            Assert.True(child.AwaitGone(), $"the child {child}, leading a group of its own, outlived the group's end");
            Assert.True(grandchild.AwaitGone(), $"the grandchild {grandchild}, in its parent's group, outlived the group's end");
            Assert.True(leader.WaitForExit(LongBound.Span), $"the leader {leader.Id} outlived its group's end");
        }
        finally
        {
            grandchild.TryEnding();
            child.TryEnding();

            if (!leader.HasExited)
            {
                leader.Kill();
            }
        }
    }

    /// <summary>
    /// A session's end reads the system again once all it killed has gone, and ends what still stands in the session, on
    /// Linux and macOS: a process stops only once a call it is inside has returned, so a child whose creation was under way
    /// as its parent was held joins the listing only after the last round. Here the leader, refusing to be asked to end - so
    /// its group stands to be held and killed as one - has a child leading a group of its own with a child of its own in
    /// it; the process table is read as before either started, and every listing read before
    /// the kill lacks the grandchild - as such a child would be - so the child is held and killed, and the grandchild,
    /// handed on to another parent, is found in the session and ended once the rest has gone.
    /// </summary>
    [Fact]
    public async Task ASessionsEnd_LooksAgainOnceAllItKilledHasGone_ForAChildBornAsItsParentWasHeld()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a session is Linux's and macOS's; Windows ends a job.");

        var cancellationToken = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var ready = temp.Combine("ready");
        var start = TestHost.StartOf(Child(
            "lead-then", "session", "spawn-holder", "ignore-term", "300000", "lead-then", "group", "spawn-holder", "sleep", "300000", "ignore-hup-and-sleep", "300000", ready));
        var (child, grandchild) = (LearnedProcess.None, LearnedProcess.None);

        start.RedirectStandardOutput = true;

        using var leader = Process.Start(start)!;

        try
        {
            (child, grandchild) = await TwoHoldersAsync(leader, cancellationToken);

            TestWaits.Until(() => getsid(leader.Id) == leader.Id, () => $"the leader {leader.Id} never led a session of its own");

            var ending = await Containment.EndSessionAsync(
                leader.Id,
                new Unseen(ProcessTableFactory.Create(new HostPlatform(), ContainingRunner()), [child.Id, grandchild.Id]).ReadAsync,
                TimeSpan.Zero,
                _ => { },
                TimeProvider.System,
                new ListedOnceKilled(grandchild.Id)).WaitAsync(LongBound, cancellationToken);

            Assert.Equal(new HeldEnding(Found: true, null), ending);
            Assert.True(child.AwaitGone(), $"the child {child}, in the session, outlived the session's end");
            Assert.True(grandchild.AwaitGone(), $"the grandchild {grandchild}, listed only once its parent was killed, outlived the session's end");
            Assert.True(leader.WaitForExit(LongBound.Span), $"the leader {leader.Id} outlived its session's end");
        }
        finally
        {
            grandchild.TryEnding();
            child.TryEnding();

            if (!leader.HasExited)
            {
                leader.Kill();
            }
        }
    }

    /// <summary>
    /// The two holders <paramref name="leader"/> says - its child, which leads a group of its own, and that child's child,
    /// in its parent's group, refusing a hangup - whichever line came first, once both stand where they put themselves. The
    /// grandchild refuses a hangup: the system hangs up a group orphaned while a member of it is stopped, and the child is
    /// held still as its own parent is killed, which would end the grandchild with nothing of the harness's reaching it.
    /// </summary>
    private static async Task<(LearnedProcess Child, LearnedProcess Grandchild)> TwoHoldersAsync(Process leader, CancellationToken cancellationToken)
    {
        var first = await leader.StandardOutput.ReadLineAsync(cancellationToken).AsTask().WaitAsync(LongBound, cancellationToken);
        var second = await leader.StandardOutput.ReadLineAsync(cancellationToken).AsTask().WaitAsync(LongBound, cancellationToken);
        var one = LearnedProcess.In(first ?? string.Empty, "holder=") ?? LearnedProcess.None;
        var other = LearnedProcess.In(second ?? string.Empty, "holder=") ?? LearnedProcess.None;

        TestWaits.Until(
            () => (GroupOf(one.Id) == one.Id && GroupOf(other.Id) == one.Id) || (GroupOf(other.Id) == other.Id && GroupOf(one.Id) == other.Id),
            () => $"the leader {leader.Id} never held a child leading a group of its own with its own child in it: '{first}', '{second}'");

        return GroupOf(one.Id) == one.Id ? (one, other) : (other, one);
    }

    /// <summary>
    /// A process group a sweep ends where the process table cannot be read is ended by its id, which needs no table, and
    /// says what was not reached as a group's: where the table cannot be read at all, and where it reads but the system's
    /// own listing of every process cannot be read again once the group was asked to end and held. One already ended, its
    /// table unread, is said as one that could not be told to have nothing left - never taken for one that held nothing.
    /// </summary>
    [Theory]
    [InlineData("never")]
    [InlineData("once")]
    [InlineData("ended")]
    public async Task AGroupLeftRunning_IsEndedByItsId_WhereTheTableCannotBeRead_SayingWhatWasNotReached(string read)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a group is read from the process table on Linux and macOS; Windows records none to end.");

        // Read once, the group's leader has a child of its tree in a group of its own refusing to be asked to end, which the
        // first reading finds and the end holds whether or not the system can be listed again.
        using var temp = new TempDirectory();
        var ready = temp.Combine("ready");
        var start = TestHost.StartOf(read == "once"
            ? Child("lead-then", "group", "spawn-holder", "sleep", "300000", "lead-then", "group", "ignore-term-and-sleep", "300000", ready)
            : Child("own-group-and-sleep", "300000"));
        var holder = LearnedProcess.None;

        start.RedirectStandardOutput = read == "once";

        using var group = Process.Start(start)!;

        try
        {
            if (read == "once")
            {
                var said = await group.StandardOutput.ReadLineAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(LongBound, TestContext.Current.CancellationToken);

                holder = LearnedProcess.In(said ?? string.Empty, "holder=") ?? LearnedProcess.None;
            }

            TestWaits.Until(
                () => GroupOf(group.Id) == group.Id && (read != "once" || (GroupOf(holder.Id) == holder.Id && File.Exists(ready))),
                () => $"the process {group.Id} never led a group of its own, with its holder {holder} in one of its own where asked");

            if (read == "ended")
            {
                group.Kill();
                await group.WaitForExitAsync(TestContext.Current.CancellationToken);
            }

            var platform = new HostPlatform();
            var ending = read == "once"
                ? await Containment.EndSessionAsync(
                    group.Id,
                    ProcessTableFactory.Create(platform, ContainingRunner()).ReadAsync,
                    TimeSpan.Zero,
                    _ => { },
                    TimeProvider.System,
                    new Unlisted(),
                    group: true).WaitAsync(LongBound, TestContext.Current.CancellationToken)
                : await new LeftSessions(platform, UnreadableTable.Raising).EndAsync(group.Id, group: true).WaitAsync(LongBound, TestContext.Current.CancellationToken);

            Assert.Equal(
                new HeldEnding(
                    Found: true,
                    read switch
                    {
                        "never" => UnreadableTable.Unreached("its group was ended", group: true),
                        "ended" => UnreadableTable.Unreached("its group had already ended", group: true),
                        _ => "the system's table of every process could not be read again once the process group a child apart from the terminal led had been asked "
                            + "to end: its group and what the first reading found of its tree were ended, and not all that was started meanwhile outside the group was reached",
                    }),
                ending);
            Assert.True(group.WaitForExit(LongBound.Span), $"the group {group.Id} outlived its end");
            Assert.True(read != "once" || holder.AwaitGone(), $"the holder {holder}, of the group's tree outside it, outlived the group's end");
        }
        finally
        {
            holder.TryEnding();

            if (!group.HasExited)
            {
                group.Kill();
            }
        }
    }

    /// <summary>
    /// A contained child that ends of itself on Linux or macOS where the process table cannot be
    /// read - on macOS it is read through <c>ps</c>, which a session that has used up its processes
    /// leaves unable to start - still has its group ended, which needs no table, and the run ends
    /// as the child did, saying what was not reached: never in the table's failure.
    /// </summary>
    [Fact]
    public async Task AContainedChildsGroup_IsEndedAtItsOwnEnd_WhereTheTableCannotBeRead_AndTheRunSaysWhatWasNotReached()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the session is read from the process table on Linux and macOS; Windows ends the job, which needs none.");

        var holder = LearnedProcess.None;

        try
        {
            var result = await ContainingRunner(UnreadableTable.Raising).RunAsync(
                Child("spawn-holder", "exit", "0", "sleep", "300000") with
                {
                    Contained = true,
                    OnOutputLine = line => holder = LearnedProcess.In(line, "holder=") ?? holder,
                },
                TestContext.Current.CancellationToken).WaitAsync(LongBound, TestContext.Current.CancellationToken);

            Assert.Equal((0, false), (result.ExitCode, result.TimedOut));
            Assert.Equal(UnreadableTable.Unreached("its group was ended"), result.Uncontained);
            Assert.True(holder.AwaitGone(), $"the holder {holder} in the child's group outlived the child's end");
        }
        finally
        {
            holder.TryEnding();
        }
    }

    /// <summary>
    /// A contained child stopped on Linux or macOS where the process table cannot be read is stopped
    /// all the same: its group - an orphan in it among them - is asked to end and then made to, and
    /// the stop carries what was not reached, and says it, instead of failing with the table.
    /// </summary>
    [Fact]
    public async Task AContainedChild_StoppedWhereTheTableCannotBeRead_IsStoppedWithItsGroup_AndTheStopSaysWhatWasNotReached()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the session is read from the process table on Linux and macOS; Windows ends the job, which needs none.");

        var orphan = LearnedProcess.None;

        try
        {
            var (raised, _) = await RunAndStopOn(
                Child("spawn-orphan-and-sleep", "300000", "300000") with { Contained = true },
                line => (orphan = LearnedProcess.In(line, "orphan=") ?? orphan).Id != 0,
                ContainingRunner(UnreadableTable.Raising));

            var stopped = Assert.IsType<ProcessStoppedException>(raised);

            Assert.Equal(
                (UnreadableTable.Unreached("its group was ended"), $"The run was stopped, and {UnreadableTable.Unreached("its group was ended")}."),
                (stopped.Uncontained, stopped.Message));
            Assert.True(orphan.AwaitGone(), $"the orphan {orphan} in the stopped child's group outlived the stop");
        }
        finally
        {
            orphan.TryEnding();
        }
    }

    /// <summary>
    /// A stop ends the child by its tree whatever ending its container met: a container whose end
    /// fails in a way nothing foresaw still leaves the child itself ended, so the wait for it ends.
    /// </summary>
    [Fact]
    public async Task AContainedChild_IsEndedByItsTree_WhereEndingItsContainerFails()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the session is read from the process table on Linux and macOS; Windows ends the job, which needs none.");

        var child = LearnedProcess.None;

        try
        {
            var (raised, _) = await RunAndStopOn(
                Child("say-pid-and-sleep", "300000") with { Contained = true },
                line => (child = LearnedProcess.In(line, "pid=") ?? child).Id != 0,
                ContainingRunner(new UnreadableTable(new InvalidOperationException("nothing foresaw this"))));

            Assert.Equal("nothing foresaw this", Assert.IsType<InvalidOperationException>(raised).Message);
            Assert.True(child.AwaitGone(), $"the child {child} outlived a stop whose container's end failed");
        }
        finally
        {
            child.TryEnding();
        }
    }

    /// <summary>
    /// What left both a contained child's session and its tree - a daemon that made a session of
    /// its own and whose parent has gone - is reached by nothing, and holds the run's output no
    /// longer than it takes to read every character the child wrote: the run ends then, saying so.
    /// </summary>
    [Fact]
    public async Task WhatLeftAContainedChildsSessionAndTree_HoldsItsOutputOnlyUntilTheChildsOutputIsRead()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "sessions are the C library's; on Windows nothing born in the job leaves it.");

        var holder = LearnedProcess.None;

        try
        {
            var result = await ContainingRunner().RunAsync(
                Child("spawn-holder", "exit", "0", "own-session-and-sleep", "300000") with
                {
                    Contained = true,
                    OnOutputLine = line => holder = LearnedProcess.In(line, "holder=") ?? holder,
                },
                TestContext.Current.CancellationToken).WaitAsync(LongBound, TestContext.Current.CancellationToken);

            Assert.Equal(0, result.ExitCode);
            Assert.Equal($"holder={holder}\n", result.StandardOutput);
            Assert.NotNull(result.OutputHeld);
            Assert.True(holder.Running, $"the daemon {holder} was reached by what reaches nothing outside the session and the tree");
        }
        finally
        {
            holder.TryEnding();
        }
    }

    /// <summary>
    /// A signal to the parent's whole group does not reach its contained child on Linux and macOS:
    /// the parent, started apart from the terminal, starts one child contained and one as children
    /// always were, and a SIGINT to the parent's group - what a terminal sends at Ctrl+C - ends the
    /// parent and the child in its group, and leaves the contained one running.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The signal must reach the parent as a terminal's would, so the interruption is taken back for this process's
    /// children first: a shard run of the suite is a script's background job, started with the interruption ignored,
    /// and a chain that inherits it ignored is ended by no SIGINT at all.
    /// </para>
    /// <para>
    /// The chain this waits to say its ids - the parent, the container and both children, five processes, each
    /// waiting on the last - has taken close to two minutes to come up where the suite's own shards ran beside it, so
    /// the child is asked for within <see cref="ReadyBound"/> and given no time limit of its own: a limit as long as
    /// the wait would stop the child, by its whole tree, while the test still believed in it, and end the contained
    /// child the test asks about. The child ends itself where the test never learns its ids, and the
    /// <c>finally</c> ends it where the test lets go of a run still going.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task ASignalToTheParentsGroup_DoesNotReachItsContainedChild_OnLinuxAndMacOS()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "groups and their signals are the C library's; AContainedChild_OnWindows_IsInAGroupOfItsOwn_ThatTheConsolesInterruptDoesNotReach holds Windows.");

        TestHost.InterruptionTakenBack();

        var ids = new TaskCompletionSource<(int Parent, LearnedProcess Contained, LearnedProcess Ordinary)>(TaskCreationOptions.RunContinuationsAsynchronously);
        (int Parent, LearnedProcess Contained, LearnedProcess Ordinary) said = default;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var run = ContainingRunner().RunAsync(
            Child("contain-and-wait", CliRunner.CliProgram, "300000") with
            {
                ApartFromTerminal = true,
                OnOutputLine = line =>
                {
                    var words = line.Split(' ').Select(word => word.Split('=')).ToDictionary(pair => pair[0], pair => int.Parse(pair[1], CultureInfo.InvariantCulture));
                    ids.TrySetResult((words["parent"], LearnedProcess.Of(words["contained"]), LearnedProcess.Of(words["ordinary"])));
                },
            },
            stop.Token);

        try
        {
            said = await TestHost.SaidAsync(ids.Task, run, ReadyBound.Span, TestContext.Current.CancellationToken);

            Assert.Equal(0, kill(-said.Parent, Interrupt));

            await run.WaitAsync(LongBound, TestContext.Current.CancellationToken);

            Assert.True(said.Ordinary.AwaitGone(), $"the child {said.Ordinary} in its parent's group outlived the signal to the group");
            Assert.True(said.Contained.Running, $"the contained child {said.Contained} was reached by the signal to its parent's group");
        }
        finally
        {
            // The chain ends with the test however it ends: the child stopped by its tree, as a stop stops it, and what
            // it started ended by its id. The run is waited for, for where the test never came to: a run stopped here
            // answers the stop by raising, and the raising is the finally's own to take.
            await stop.CancelAsync();

            try
            {
                await run;
            }
            catch (Exception ex) when (ex is ProcessStoppedException or OperationCanceledException)
            {
                // The stop above ended it, not the child anything went wrong with.
            }

            said.Contained.TryEnding();
            said.Ordinary.TryEnding();
        }
    }

    /// <summary>
    /// A contained child on Windows is in a process group of its own, which the console's
    /// interruption does not reach: the child sends Ctrl+C to every process of the console it shares
    /// with the step, and is not interrupted. The same child started as any other is interrupted by
    /// its own, which says this process lets the interruption through at all - a process started
    /// with it turned off hands that on to every child, and then no group shows anything.
    /// </summary>
    [Fact]
    public async Task AContainedChild_OnWindows_IsInAGroupOfItsOwn_ThatTheConsolesInterruptDoesNotReach()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the console's interruption is Windows'; ASignalToTheParentsGroup_DoesNotReachItsContainedChild_OnLinuxAndMacOS holds Linux and macOS.");

        var runner = ContainingRunner();
        var ordinary = await runner.RunAsync(Child("interrupt-own-console"), TestContext.Current.CancellationToken)
            .WaitAsync(LongBound, TestContext.Current.CancellationToken);

        Assert.SkipUnless(
            ordinary is { ExitCode: 0, StandardOutput: "interrupted\n" },
            $"this process was started with the console's interruption turned off, which its children inherit: '{ordinary.StandardOutput.Trim()}'.");

        var contained = await runner.RunAsync(Child("interrupt-own-console") with { Contained = true }, TestContext.Current.CancellationToken)
            .WaitAsync(LongBound, TestContext.Current.CancellationToken);

        Assert.Equal((0, "not interrupted\n"), (contained.ExitCode, contained.StandardOutput));
    }

    /// <summary>
    /// A child apart from the terminal is this process's own child, on every system: on Windows it
    /// starts as any other, with no step between, and on Linux and macOS the step it starts through
    /// becomes it under the same process id.
    /// </summary>
    [Fact]
    public async Task AChildApartFromTheTerminal_IsStartedByThisProcessItself()
    {
        var result = await ContainingRunner().RunAsync(
            Child("print-parent") with { ApartFromTerminal = true },
            TestContext.Current.CancellationToken).WaitAsync(LongBound, TestContext.Current.CancellationToken);

        Assert.Equal((0, $"parent={Environment.ProcessId}\n"), (result.ExitCode, result.StandardOutput));
    }

    /// <summary>
    /// The step leaves the console as it found it: on Windows the program it starts shares its
    /// console, and a contained child writes its output in the code page an ordinary child writes
    /// it in, as on every other system.
    /// </summary>
    [Fact]
    public async Task TheStep_LeavesTheConsoleAsItFoundIt()
    {
        var runner = ContainingRunner();
        var ordinary = await runner.RunAsync(Child("print-code-page"), TestContext.Current.CancellationToken)
            .WaitAsync(LongBound, TestContext.Current.CancellationToken);
        var contained = await runner.RunAsync(Child("print-code-page") with { Contained = true }, TestContext.Current.CancellationToken)
            .WaitAsync(LongBound, TestContext.Current.CancellationToken);

        Assert.Equal((0, ordinary.StandardOutput), (contained.ExitCode, contained.StandardOutput));
    }

    /// <summary>
    /// A child asked for it writes its output in UTF-8 however it is started - contained, bound or neither - where its
    /// console's own code page would not hold every character: what it prints is read whole, as the one that writes it
    /// means it.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task AChildAskedForIt_WritesItsOutputInUtf8(bool contained, bool bound)
    {
        var result = await ContainingRunner()
            .RunAsync(
                Child("print-code-page") with { Contained = contained, Bound = bound, Utf8Console = true },
                TestContext.Current.CancellationToken)
            .WaitAsync(LongBound, TestContext.Current.CancellationToken);

        Assert.Equal((0, "65001\n"), (result.ExitCode, result.StandardOutput));
    }

    /// <summary>
    /// What isolates a child may give it a console of its own, so one asked to write in UTF-8 has its console made so
    /// inside: on Windows the step that does it is what the mechanism starts, and starts the program in its turn, whose
    /// words, output and exit code are its own. Elsewhere, and where it is not asked for, the mechanism starts the program.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnIsolatedChildAskedForIt_HasItsConsoleMadeUtf8Inside(bool asked)
    {
        var mechanism = new PassThroughMechanism();
        var child = ByItsPath("print-code-page");
        var result = await ContainingRunner()
            .RunAsync(
                child with { Contained = true, Utf8Console = asked, Isolation = new ProcessIsolation(mechanism, IsolationProfile.Nothing) },
                TestContext.Current.CancellationToken)
            .WaitAsync(LongBound, TestContext.Current.CancellationToken);
        var started = Assert.Single(mechanism.Commands);

        string[] step = asked && OperatingSystem.IsWindows() ? [CliRunner.CliProgram, ContainExec.CommandName, ContainExec.Utf8Option, ContainExec.Separator] : [];

        Assert.Equal([.. step, child.FileName, .. child.Arguments], started);
        Assert.Equal(0, result.ExitCode);

        if (asked)
        {
            Assert.Equal("65001\n", result.StandardOutput);
        }
    }

    /// <summary>
    /// The step asked for a UTF-8 console alone has no channel: it ends with the program's own code, and what it refuses,
    /// or cannot do, it says whole on its error stream, with its own.
    /// </summary>
    [Fact]
    public async Task TheStepForTheConsoleAlone_EndsAsTheProgram_OrSaysWhyItDidNotStartIt()
    {
        string[] step = [ContainExec.CommandName, ContainExec.Utf8Option, ContainExec.Separator];
        var named = await CliRunner.RunAsync([.. step, "dotnet", "--version"], TestContext.Current.CancellationToken);

        Assert.Equal(
            (ContainExec.Failed, $"contain-exec was given 'dotnet', which is no whole path; the process runner names every program by its whole path.{Environment.NewLine}"),
            (named.ExitCode, named.StandardError));

        using var temp = new TempDirectory();
        var missing = temp.Combine("missing.exe");
        var unstarted = await CliRunner.RunAsync([.. step, missing], TestContext.Current.CancellationToken);

        Assert.Equal(ContainExec.Failed, unstarted.ExitCode);
        Assert.StartsWith(
            OperatingSystem.IsWindows() ? $"contain-exec could not start '{missing}': " : "contain-exec was asked for a UTF-8 console alone, which only Windows' programs need.",
            unstarted.StandardError,
            StringComparison.Ordinal);

        if (OperatingSystem.IsWindows())
        {
            var ran = await CliRunner.RunAsync([.. step, Environment.GetEnvironmentVariable("ComSpec")!, "/d", "/c", "exit 7"], TestContext.Current.CancellationToken);

            Assert.Equal((7, string.Empty), (ran.ExitCode, ran.StandardError));
        }
    }

    /// <summary>
    /// The step itself refuses a command line it cannot run, each refusal said whole on its error
    /// stream: no program after '--' is a usage error, and both levels at once, a job with no name,
    /// no channel to say the start on or no starter that listens on it end with the step's own code. The root help does not list
    /// it - nobody types it.
    /// </summary>
    [Fact]
    public async Task TheStepItself_IsRefused_WhereItsCommandLineCannotBeRun()
    {
        var empty = await CliRunner.RunAsync([ContainExec.CommandName], TestContext.Current.CancellationToken);

        Assert.Equal((HarnessExit.UsageError, $"contain-exec was given no program after '--'.{Environment.NewLine}"), (empty.ExitCode, empty.StandardError));

        var both = await CliRunner.RunAsync(
            [ContainExec.CommandName, ContainExec.JobOption, "a-name", ContainExec.GroupOption, ContainExec.StatusOption, "a-channel", ContainExec.Separator, TestHost.DotnetExecutable, "--version"],
            TestContext.Current.CancellationToken);

        Assert.Equal((ContainExec.Failed, $"contain-exec was asked for both '--job' and '--group'; it takes one.{Environment.NewLine}"), (both.ExitCode, both.StandardError));

        var unnamed = await CliRunner.RunAsync(
            [ContainExec.CommandName, ContainExec.JobOption, string.Empty, ContainExec.StatusOption, "a-channel", ContainExec.Separator, TestHost.DotnetExecutable, "--version"],
            TestContext.Current.CancellationToken);

        Assert.Equal(
            (ContainExec.Failed, $"contain-exec was asked for a job with no name; '--job' takes the name the process runner gave it.{Environment.NewLine}"),
            (unnamed.ExitCode, unnamed.StandardError));

        var unsaid = await CliRunner.RunAsync(
            [ContainExec.CommandName, ContainExec.GroupOption, ContainExec.Separator, TestHost.DotnetExecutable, "--version"],
            TestContext.Current.CancellationToken);

        Assert.Equal(
            (ContainExec.Failed, $"contain-exec was given no '--status'; it takes the channel the process runner reads the start from.{Environment.NewLine}"),
            (unsaid.ExitCode, unsaid.StandardError));
        Assert.Equal(string.Empty, unsaid.StandardOutput);

        var named = await CliRunner.RunAsync(
            [ContainExec.CommandName, ContainExec.GroupOption, ContainExec.StatusOption, "a-channel", ContainExec.Separator, "dotnet", "--version"],
            TestContext.Current.CancellationToken);

        Assert.Equal(
            (ContainExec.Failed, "contain-exec was given 'dotnet', which is no whole path; the process runner names every program by its whole path."
                + Environment.NewLine),
            (named.ExitCode, named.StandardError));

        var unstarted = await CliRunner.RunAsync(
            [ContainExec.CommandName, ContainExec.GroupOption, ContainExec.StatusOption, "a-channel", ContainExec.Separator, Environment.ProcessPath!, "--version"],
            TestContext.Current.CancellationToken);

        Assert.Equal(
            (ContainExec.Failed, $"contain-exec was given no '--starter'; it takes the id of the process runner that started it.{Environment.NewLine}"),
            (unstarted.ExitCode, unstarted.StandardError));
        Assert.Equal(string.Empty, unstarted.StandardOutput);

        var help = await CliRunner.RunAsync(["--help"], TestContext.Current.CancellationToken);

        Assert.DoesNotContain(ContainExec.CommandName, help.StandardOutput, StringComparison.Ordinal);
    }

    /// <summary>
    /// On Windows the step refuses full containment with no job named: that is a job object, which
    /// the process runner makes and names. Linux and macOS refuse the other way round
    /// (<see cref="TheStepOnLinuxAndMacOS_RefusesAJobObject"/>).
    /// </summary>
    [Fact]
    public async Task TheStepOnWindows_RefusesFullContainmentWithNoJob()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "full containment is the job object on Windows alone; TheStepOnLinuxAndMacOS_RefusesAJobObject holds the other systems.");

        var refused = await CliRunner.RunAsync(
            [ContainExec.CommandName, ContainExec.StatusOption, "a-channel", ContainExec.Separator, TestHost.DotnetExecutable, "--version"],
            TestContext.Current.CancellationToken);

        Assert.Equal(
            (ContainExec.Failed, "contain-exec was asked for full containment with no '--job': on Windows that is a job object, named by the process runner that made it."
                + Environment.NewLine),
            (refused.ExitCode, refused.StandardError));
    }

    /// <summary>
    /// On Linux and macOS the step refuses a job object, which only Windows has, rather than pass it
    /// over: full containment there is a session of its own, asked for with no option. Windows
    /// refuses the other way round (<see cref="TheStepOnWindows_RefusesFullContainmentWithNoJob"/>).
    /// </summary>
    [Fact]
    public async Task TheStepOnLinuxAndMacOS_RefusesAJobObject()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a job object is Windows' own; TheStepOnWindows_RefusesFullContainmentWithNoJob holds Windows.");

        var refused = await CliRunner.RunAsync(
            [ContainExec.CommandName, ContainExec.JobOption, "a-name", ContainExec.StatusOption, "a-channel", ContainExec.Separator, TestHost.DotnetExecutable, "--version"],
            TestContext.Current.CancellationToken);

        Assert.Equal(
            (ContainExec.Failed, "contain-exec was asked for the job object 'a-name', which only Windows has: on Linux and macOS full containment is a session of its own, "
                + $"asked for with no option.{Environment.NewLine}"),
            (refused.ExitCode, refused.StandardError));
    }

    /// <summary>
    /// On Windows a contained child whose job object cannot be made is a program that never ran, the system's reason said
    /// as any start's failure is: nothing is started outside the container it was to have. The job is made to fail as the
    /// system fails it, by an object of another kind holding the job's name.
    /// </summary>
    [Fact]
    public async Task AContainedChildWhoseJobCannotBeMade_OnWindows_NeverRuns_SayingWhy()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "a job object is Windows' own; on Linux and macOS the step makes the child's session itself, and AProgramThatCannotStart_StartedThroughTheStep_IsOneThatNeverRan_ForTheSystemsReason holds what fails there.");

        // ERROR_INVALID_HANDLE: what the system answers a job asked for under a name an object of another kind holds.
        const int NameHeldByAnotherKind = 6;

        using var temp = new TempDirectory();
        var written = temp.Combine("written");
        var started = false;
        var runner = new ProcessRunner(
            new HostPlatform(),
            FilePermissionsFactory.Create(),
            CliRunner.CliProgram,
            processTable: null,
            makeJob: name =>
            {
                using var holder = new Mutex(initiallyOwned: false, name);
                return Containment.CreateJob(name);
            });

        var raised = await Assert.ThrowsAsync<ProgramStartException>(() => runner.RunAsync(
            ByItsPath("write-file", written, "ran") with { Contained = true, OnStarted = () => started = true },
            TestContext.Current.CancellationToken).WaitAsync(LongBound, TestContext.Current.CancellationToken));

        Assert.Equal(TestHost.AssemblyProgram, raised.FileName);
        Assert.Equal(
            $"'{TestHost.AssemblyProgram}' could not be started: the job object that would contain it could not be made: {new Win32Exception(NameHeldByAnotherKind).Message}",
            raised.Message);
        Assert.Equal(NameHeldByAnotherKind, Assert.IsType<Win32Exception>(raised.InnerException).NativeErrorCode);
        Assert.False(started, "a program whose container could not be made was said to have started");
        Assert.False(File.Exists(written), "a program whose container could not be made ran");
    }

    /// <summary>
    /// The step gives up a channel it cannot reach once the process that started it - which listens on it - has ended:
    /// nobody can listen on it any more, and the step ends with its own code, saying so on its error stream, at the first
    /// look after, never at a number of seconds of its own.
    /// </summary>
    [Fact]
    public void TheStep_GivesUpAChannelItCannotReach_OnceItsStarterHasEnded()
    {
        var channel = ProcessRunner.StatusName(OperatingSystem.IsWindows());
        using var error = new StringWriter();

        // No process carries this id, on any system: past Linux's and macOS's highest, and no multiple of four on Windows.
        var code = ContainExec.Run(job: null, counted: null, group: true, ignoring: false, scope: false, utf8: false, diagnostics: null, status: channel, starter: int.MaxValue, CliRunner.CliProgram, ["--version"], error);

        Assert.Equal((ContainExec.Failed, ContainExec.StarterEndedLine(channel, int.MaxValue) + Environment.NewLine), (code, error.ToString()));
    }

    /// <summary>
    /// A thread gone since it was listed is no thread still going; one whose reading the system aborted or denied is not
    /// known to have gone, so a process is never called ended, or in its exit, for it.
    /// </summary>
    [Theory]
    [InlineData("failed", true)]
    [InlineData("aborted", false)]
    [InlineData("denied", false)]
    public void AThreadThatCouldNotBeRead_IsCalledGone_OnlyWhereItIs(string how, bool ended)
    {
        using var temp = new TempDirectory();
        Directory.CreateDirectory(temp.Combine("1"));
        Directory.CreateDirectory(temp.Combine("2"));
        var unread = temp.Combine("2", "stat");

        Assert.Equal(ended, ProcessGoing.EveryThread(temp.Path, file => file == unread ? throw RaisingStream.Raised(how) : "Z", stat => stat == "Z"));
        Assert.False(ProcessGoing.EveryThread(temp.Path, file => file == unread ? throw RaisingStream.Raised(how) : "R", stat => stat == "Z"));
    }

    /// <summary>
    /// A line the step could not say while the process runner still reads its channel - the system aborted the write, or
    /// denied it - gives the start up, saying which line and why: passed over, the program would run as one the process
    /// runner says never started. A channel the process runner let go of takes nothing, and the step goes on.
    /// </summary>
    [Theory]
    [InlineData("aborted", "'placed 12' could not be said to the process runner: the system ended the call.")]
    [InlineData("denied", "'placed 12' could not be said to the process runner: Access to the path is denied.")]
    [InlineData("failed", null)]
    public void ALineTheStepCouldNotSay_GivesTheStartUp_ButWhereNobodyReadsItsChannel(string how, string? said)
    {
        using var status = new ContainExec.StartStatus(new RaisingStream(write: _ => RaisingStream.Raised(how)));

        var gaveUp = Record.Exception(() => status.Placed("12"));

        Assert.Equal(said, gaveUp?.Message);
        Assert.True(gaveUp is null or ContainExec.StartUnsaidException, $"{gaveUp?.GetType().Name} was raised");
    }

    /// <summary>
    /// A start given up for a line that could not be said is the step's own failure, said on its error stream with which
    /// line and why, and its channel is closed: raised out of the step, it would end it as a defect of the tool's. A start
    /// said whole is the code its placing answers, with nothing said.
    /// </summary>
    [Theory]
    [InlineData("aborted", "contain-exec gave up the start of 'C:/tools/cc': 'placed 12' could not be said to the process runner: the system ended the call.")]
    [InlineData("denied", "contain-exec gave up the start of 'C:/tools/cc': 'placed 12' could not be said to the process runner: Access to the path is denied.")]
    [InlineData(null, null)]
    public void AStartThatCouldNotBeSaid_IsTheStepsOwnFailure_SaidOnItsErrorStream(string? how, string? said)
    {
        using var channel = new RaisingStream(write: _ => how is null ? null : RaisingStream.Raised(how));
        var error = new StringWriter();

        var code = ContainExec.PlacedOn(
            new ContainExec.StartStatus(channel),
            "C:/tools/cc",
            status =>
            {
                status.Placed("12");
                return 3;
            },
            error);

        Assert.Equal(
            (how is null ? 3 : ContainExec.Failed, said is null ? string.Empty : said + Environment.NewLine, true),
            (code, error.ToString(), channel.Closed));
    }

    /// <summary>
    /// On Windows, where the program is started before its start is said, one whose start could not be said is ended at once:
    /// the process runner takes it for one that was not started, so it is never left running untold.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void AProgramWhoseStartCouldNotBeSaid_IsEndedAtOnce()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only on Windows is the program a process of its own the step starts; elsewhere the step becomes it, after its start is said.");

        RaisingStream channel = null!;
        Process? program = null;

        channel = new RaisingStream(write: n =>
        {
            if (n == 1)
            {
                return null;
            }

            // The line before names the handle the program was created with, by its value in this process.
            var handle = nint.Parse(channel.Written.Split([' ', '\n'], StringSplitOptions.RemoveEmptyEntries)[^1], CultureInfo.InvariantCulture);

            program = Process.GetProcessById(GetProcessId(handle));
            _ = program.SafeHandle;
            return RaisingStream.Raised("aborted");
        });

        using var status = new ContainExec.StartStatus(channel);

        // It waits a minute for a signal nobody gives, says nothing until then, and ends with a code of its own.
        var gaveUp = Assert.Throws<ContainExec.StartUnsaidException>(() => Containment.Place(
            job: null,
            counted: null,
            group: false,
            ignoring: false,
            scope: false,
            utf8: false,
            diagnostics: null,
            Path.Combine(Environment.SystemDirectory, "waitfor.exe"),
            ["/T", "60", "DssHarnessNeverGiven"],
            status,
            TextWriter.Null));

        using (program)
        {
            Assert.Equal("'placed' could not be said to the process runner: the system ended the call.", gaveUp.Message);
            Assert.NotNull(program);
            Assert.True(program.WaitForExit(LongBound.Span), "a program whose start could not be said was left running");
            Assert.Equal(-1, program.ExitCode);
        }
    }

    /// <summary>
    /// The step waits to reach its channel for as long as its starter lives - here ten minutes on, past the thirty seconds once given
    /// before it gave up, a machine too busy to let the step through standing in for the moment the channel is listened
    /// on - looking again every second and told every five minutes, and reaches it once it is listened on.
    /// </summary>
    [Fact]
    public async Task TheStatusChannel_IsWaitedAndTold()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var channel = ProcessRunner.StatusName(OperatingSystem.IsWindows());
        var clock = new TimerClock();
        var told = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var reaching = Task.Run(() => ContainExec.StartStatus.Reach(channel, () => true, wait => told.Enqueue(wait.Line()), clock), cancellationToken);

        for (var tellings = 0; tellings < 2; tellings++)
        {
            await clock.WaitingAsync().WaitAsync(ClockDrive.Within, cancellationToken);
            clock.Advance(DssHarness.Core.Waiting.Waits.SaidEvery);
        }

        // Ten minutes on by the clock the wait is counted by, and it waits on it again.
        await clock.WaitingAsync().WaitAsync(ClockDrive.Within, cancellationToken);
        Assert.False(reaching.IsCompleted, "the step stopped waiting for a channel its starter still lives to listen on");

        using var listening = Listening(channel);

        await listening.WaitForConnectionAsync(cancellationToken).WaitAsync(LongBound, cancellationToken);
        await TakenAsync(listening, cancellationToken);
        using var reached = await reaching.WaitAsync(LongBound, cancellationToken);

        Assert.NotNull(reached);
        Assert.Equal(
            [$"has waited 5m00s for the channel '{channel}' it says the start on", $"has waited 10m00s for the channel '{channel}' it says the start on"],
            told);
    }

    /// <summary>
    /// The step says nothing on its channel until it hears its connection taken: what makes a step seen to end with its
    /// connection not taken one that said nothing, so the process runner allows no time for a connection to come. Gone
    /// on as soon as it connected, a step that said its start and ended at once was heard only where the system handed
    /// its connection over within the second once allowed.
    /// </summary>
    [Fact]
    public async Task TheStep_SaysNothingOnItsChannel_UntilItHearsItsConnectionTaken()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var channel = ProcessRunner.StatusName(OperatingSystem.IsWindows());
        using var listening = Listening(channel);
        var connected = listening.WaitForConnectionAsync(cancellationToken);
        var reaching = Task.Run(() => ContainExec.StartStatus.Reach(channel, () => true, _ => { }, TimeProvider.System), cancellationToken);

        await connected.WaitAsync(LongBound, cancellationToken);
        await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken);
        Assert.False(reaching.IsCompleted, "the step went on before it heard its connection taken");

        await TakenAsync(listening, cancellationToken);

        // The read is posted from the moment the connection was said taken, as the process runner posts
        // it: a pipe holds nothing for a writer whose reader has not posted, so a step asked to speak
        // before that would wait for its write, and the read that follows for the step's end.
        using var reader = new StreamReader(listening);
        var heard = reader.ReadToEndAsync(cancellationToken);

        var reached = await reaching.WaitAsync(LongBound, cancellationToken);

        Assert.NotNull(reached);
        reached.Placed();
        reached.Dispose();

        Assert.Equal("placed\n", await heard.WaitAsync(LongBound, cancellationToken));
    }

    /// <summary>
    /// A step seen to end with its connection to its channel not taken is given up at once - it said nothing, never having
    /// heard its connection taken - with no second allowed for a connection to come, as once was.
    /// </summary>
    [Fact]
    public async Task AStepSeenToEndWithItsConnectionNotTaken_IsGivenUpAtOnce()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var least = TimeSpan.MaxValue;

        // Under the second once allowed: a wait for a connection is given up in a moment. The least of ten is held to it, for
        // a machine that stands still during one passes a second itself, where a second allowed is in every one.
        for (var time = 0; time < 10 && least >= TimeSpan.FromSeconds(1); time++)
        {
            using var listening = Listening(ProcessRunner.StatusName(OperatingSystem.IsWindows()));
            using var reaching = new CancellationTokenSource();
            var reached = listening.WaitForConnectionAsync(reaching.Token);
            var since = Stopwatch.GetTimestamp();

            var heard = await ProcessRunner.HeardAsync(listening, reached, reaching, Task.CompletedTask, cancellationToken).WaitAsync(LongBound, cancellationToken);

            var took = Stopwatch.GetElapsedTime(since);
            least = took < least ? took : least;
            Assert.Null(heard);
            Assert.True(reached.IsCanceled, "the wait for a connection was not given up");
        }

        Assert.True(least < TimeSpan.FromSeconds(1), $"the wait for a connection was given up only after {least}");
    }

    /// <summary>A channel listened on as the process runner listens on one.</summary>
    private static System.IO.Pipes.NamedPipeServerStream Listening(string channel)
        => new(
            channel,
            System.IO.Pipes.PipeDirection.InOut,
            1,
            System.IO.Pipes.PipeTransmissionMode.Byte,
            System.IO.Pipes.PipeOptions.Asynchronous | System.IO.Pipes.PipeOptions.CurrentUserOnly);

    /// <summary>Says the step's connection was taken, as the process runner says it.</summary>
    private static async Task TakenAsync(System.IO.Pipes.NamedPipeServerStream listening, CancellationToken cancellationToken)
    {
        await listening.WriteAsync(new[] { ContainExec.Taken }, cancellationToken);
        await listening.FlushAsync(cancellationToken);
    }

    /// <summary>
    /// A step that dies for want of memory before it says anything is a start the system had no room for, told by the code
    /// Windows ends such a process with and by what the runtime writes on every system; any other death is not. A start
    /// Windows refused for want of quota (1816) found no room either.
    /// </summary>
    [Theory]
    [InlineData(unchecked((int)0xC0000017), "", true, false)]
    [InlineData(unchecked((int)0xC000012D), "", true, false)]
    [InlineData(unchecked((int)0xC0000044), "", true, false)]
    [InlineData(1, "Failed to create CoreCLR, HRESULT: 0x8007000E", true, true)]
    [InlineData(134, "Out of memory.", true, true)]
    [InlineData(unchecked((int)0xC0000005), "", false, false)]
    [InlineData(70, "contain-exec was given no program after '--'.", false, false)]
    public void AStepThatDiesForWantOfMemory_IsAStartWithNoRoom(int exit, string said, bool onWindows, bool elsewhere)
    {
        var cause = ContainExec.NoMemory(exit, said);

        Assert.Equal(OperatingSystem.IsWindows() ? onWindows : elsewhere, new ProgramStartException("cc", "'cc' could not be started", cause).NoRoom);
        Assert.Equal(OperatingSystem.IsWindows(), new ProgramStartException("cc", "'cc' could not be started", new Win32Exception(1816)).NoRoom);
    }

    /// <summary>
    /// A step that ends without reaching its channel said nothing of the start: the run is a program that never ran,
    /// said with the step's own code and the first line of its error stream - never read as the program's end, and never
    /// said to have started.
    /// </summary>
    [Fact]
    public async Task AStepThatEndsWithoutReachingItsChannel_IsAStartThatFailed_SayingWhatTheStepSaid()
    {
        var started = false;

        // This assembly's program stands in for the step, and the environment the step hands on selects what it does.
        var runner = new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create(), TestHost.AssemblyProgram);

        var raised = await Assert.ThrowsAsync<ProgramStartException>(() => runner.RunAsync(
            ByItsPath("step-reaching-nothing") with { Contained = true, OnStarted = () => started = true },
            TestContext.Current.CancellationToken).WaitAsync(LongBound, TestContext.Current.CancellationToken));

        Assert.Equal(TestHost.AssemblyProgram, raised.FileName);
        Assert.Equal(
            $"'{TestHost.AssemblyProgram}' could not be started: contain-exec ended with {ContainExec.Failed} before it started it: {TestChild.ReachedNothing}",
            raised.Message);
        Assert.Null(raised.InnerException);
        Assert.False(started, "a program whose step reached no channel was said to have started");
    }

    /// <summary>
    /// A child that ignores an interruption goes on through one, and so does what it starts, on Linux and macOS, and it is in
    /// this process's own group and session - at its terminal, where it may still ask; one started as any other ends of it.
    /// Red where the step puts it in a group of its own, or leaves the signal as it was.
    /// </summary>
    /// <param name="ignores">Whether it is to ignore one.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AChildThatIgnoresAnInterruption_GoesOnThroughOne_AtTheTerminalOfItsStarter(bool ignores)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "On Windows a child has a console of its own, which no interruption typed at another reaches.");

        const string Script = "echo group=$(ps -o pgid= -p $$); kill -INT $$; echo itself=1; sh -c 'kill -INT $$; echo child=1'";
        var result = await ContainingRunner().RunAsync(
            new ProcessRequest { FileName = "/bin/sh", Arguments = ["-c", Script], IgnoresInterruption = ignores },
            TestContext.Current.CancellationToken).WaitAsync(LongBound, TestContext.Current.CancellationToken);
        var said = Ids(result.StandardOutput.Replace("= ", "=", StringComparison.Ordinal));

        Assert.Equal(getpgid(0), said["group"]);
        Assert.Equal(ignores ? (0, 1, 1) : (128 + Interrupt, 0, 0), (result.ExitCode, said.GetValueOrDefault("itself"), said.GetValueOrDefault("child")));
    }

    /// <summary>Runs one child behaviour, contained or apart, and reads the ids it printed.</summary>
    private static async Task<(Dictionary<string, int> Ids, ProcessResult Result)> RunChild(string mode, bool contained = false, bool apart = false)
    {
        var result = await ContainingRunner().RunAsync(
            Child(mode) with { Contained = contained, ApartFromTerminal = apart },
            TestContext.Current.CancellationToken).WaitAsync(LongBound, TestContext.Current.CancellationToken);

        return (Ids(result.StandardOutput), result);
    }

    /// <summary>The ids a child behaviour printed, each as <c>name=id</c>.</summary>
    private static Dictionary<string, int> Ids(string printed)
        => printed
            .Split((char[]?)[], StringSplitOptions.RemoveEmptyEntries)
            .Where(token => token.Contains('=', StringComparison.Ordinal))
            .Select(token => token.Split('='))
            .ToDictionary(parts => parts[0], parts => int.Parse(parts[1], CultureInfo.InvariantCulture));

    /// <summary>Runs one child behaviour that starts a sleeper out of every tree and exits, and reads the sleeper's id.</summary>
    private static async Task<(ProcessResult Result, LearnedProcess Orphan)> RunWithOrphan(bool contained = false)
    {
        var result = await ContainingRunner().RunAsync(
            Child("spawn-orphan", "300000") with { Contained = contained },
            TestContext.Current.CancellationToken).WaitAsync(LongBound, TestContext.Current.CancellationToken);

        return (result, LearnedProcess.In(result.StandardOutput.Trim(), "orphan=") ?? LearnedProcess.None);
    }

    /// <summary>
    /// Runs <paramref name="request"/> and stops it - as a caller that gives up does, through the same stop a bound
    /// makes - once a line <paramref name="stopOn"/> picks has arrived: a run held to a short bound instead would have
    /// it cover the starts before that line, which a slow machine spends more than any short bound on.
    /// </summary>
    /// <returns>What the run raised, and how long it took to end once it was stopped.</returns>
    private static async Task<(Exception? Raised, TimeSpan SinceStop)> RunAndStopOn(ProcessRequest request, Func<string, bool> stopOn, ProcessRunner? runner = null)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var since = new Stopwatch();

        var raised = await Record.ExceptionAsync(() => (runner ?? ContainingRunner()).RunAsync(
            request with
            {
                Timeout = LongBound.Span,
                OnOutputLine = line =>
                {
                    request.OnOutputLine?.Invoke(line);

                    if (!since.IsRunning && stopOn(line))
                    {
                        since.Start();
                        _ = stop.CancelAsync();
                    }
                },
            },
            stop.Token).WaitAsync(LongBound, TestContext.Current.CancellationToken));

        return (raised, since.Elapsed);
    }

    /// <summary>
    /// The process runner, starting contained children through the tool the build makes, and reading the machine's own
    /// process table unless <paramref name="table"/> is given in its place.
    /// </summary>
    private static ProcessRunner ContainingRunner(IProcessTable? table = null)
        => table is null
            ? new(new HostPlatform(), FilePermissionsFactory.Create(), CliRunner.CliProgram)
            : new(new HostPlatform(), FilePermissionsFactory.Create(), CliRunner.CliProgram, table);
    /// <summary>
    /// Starts <paramref name="program"/> directly and then through the step, contained or apart from the terminal, and
    /// holds the second to the first: a program that never ran either way, for the same reason the system gave, said as
    /// any start says it - never the step's own exit code, which a program could end with too - and never said to have
    /// started.
    /// </summary>
    private static async Task NeverRunsAsADirectStartDoesNot(string program, bool contained)
    {
        var started = false;

        // The number the system refuses this file with, as a start made here directly hears it.
        var direct = await Assert.ThrowsAsync<ProgramStartException>(() => ContainingRunner().RunAsync(
            new ProcessRequest { FileName = program },
            TestContext.Current.CancellationToken).WaitAsync(LongBound, TestContext.Current.CancellationToken));
        var refused = Assert.IsType<Win32Exception>(direct.InnerException).NativeErrorCode;

        var raised = await Assert.ThrowsAsync<ProgramStartException>(() => ContainingRunner().RunAsync(
            new ProcessRequest { FileName = program, Contained = contained, ApartFromTerminal = !contained, OnStarted = () => started = true },
            TestContext.Current.CancellationToken).WaitAsync(LongBound, TestContext.Current.CancellationToken));

        Assert.Equal(program, raised.FileName);
        Assert.Equal($"'{program}' could not be started: {new Win32Exception(refused).Message.TrimEnd('.')}.", raised.Message);
        Assert.Equal(refused, Assert.IsType<Win32Exception>(raised.InnerException).NativeErrorCode);
        Assert.False(started, "a program that never ran was said to have started");
    }

    /// <summary>A request that runs this assembly as a child, as the process tests do.</summary>
    private static ProcessRequest Child(string mode, params string[] arguments)
        => TestHost.ChildRequest(mode, arguments);

    /// <summary>
    /// A request that runs this assembly as a child through the program the build makes beside it, named by its whole
    /// path: what a refusal says of the program is then the path the request gave, with no lookup between.
    /// </summary>
    private static ProcessRequest ByItsPath(string mode, params string[] arguments)
        => TestHost.ChildRequest(mode, arguments) with { FileName = TestHost.AssemblyProgram, Arguments = arguments };

    /// <summary>
    /// A file that is there and is no program this system starts: on Windows text under a program's extension, which is
    /// no program for this machine, and elsewhere a script that may not be run.
    /// </summary>
    private static string NotAProgram(TempDirectory temp)
    {
        if (OperatingSystem.IsWindows())
        {
            var text = temp.Combine("not-a-program.exe");
            File.WriteAllText(text, "not a program");
            return text;
        }

        var script = temp.Combine("not-runnable");
        File.WriteAllText(script, "#!/bin/sh\nexit 0\n");
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        return script;
    }

    /// <summary>Notes <paramref name="what"/> in <paramref name="heard"/>, which two threads note into.</summary>
    private static void Heard(List<string> heard, string what)
    {
        lock (heard)
        {
            heard.Add(what);
        }
    }

    /// <summary>The terminal's interruption, SIGINT, as Linux and macOS number it.</summary>
    private const int Interrupt = 2;

    /// <summary>Signals a process, or a whole group by its negated id, on Linux and macOS.</summary>
    [System.Runtime.InteropServices.DllImport("libc")]
    private static extern int kill(int process, int signal);

    /// <summary>This process's own group, on Linux and macOS.</summary>
    [System.Runtime.InteropServices.DllImport("libc")]
    private static extern int getpgid(int process);

    /// <summary>This process's own session, on Linux and macOS.</summary>
    [System.Runtime.InteropServices.DllImport("libc")]
    private static extern int getsid(int process);

    /// <summary>A process table that cannot be read, raising what it is given on every reading.</summary>
    private sealed class UnreadableTable(Exception raised) : IProcessTable
    {
        /// <summary>What a table read through a <c>ps</c> that cannot start raises, as the process runner words it.</summary>
        public const string PsNotStarted = "'ps' could not be started: Resource temporarily unavailable";

        /// <summary>A table whose program could not start, as macOS's does in a session that has used up its processes.</summary>
        public static UnreadableTable Raising => new(new ProgramStartException("ps", PsNotStarted));

        /// <summary>What a session - or a group - ended without this table says it did not reach, <paramref name="ended"/> said of its group.</summary>
        public static string Unreached(string ended, bool group = false)
            => $"the process table could not be read to end {(group ? "the process group a child apart from the terminal led" : "the contained child's session")} ({PsNotStarted}): {ended}, "
                + "and what it started outside the group was not reached";

        public Task<ProcessTableReading> ReadAsync(CancellationToken cancellationToken = default)
            => Task.FromException<ProcessTableReading>(raised);
    }

    private static int GetGroupOfThisProcess() => getpgid(0);

    private static int GroupOf(int process) => getpgid(process);

    /// <summary>
    /// The machine's process table as <paramref name="inner"/> reads it, every start dated in the reverse of the order the
    /// processes started in - each child before its parent - as a clock stepped back between their starts would date them:
    /// one start to each process, the same in every reading, so a tree read through it still joins each child to its
    /// parent by the parent the system names.
    /// </summary>
    private sealed class StartsReversed(IProcessTable inner) : IProcessTable
    {
        public async Task<ProcessTableReading> ReadAsync(CancellationToken cancellationToken = default)
        {
            var reading = await inner.ReadAsync(cancellationToken);

            return reading with
            {
                Processes = [.. reading.Processes.Select(process => process with
                {
                    StartedUtc = process.StartedUtc is { } started ? new DateTimeOffset(DateTimeOffset.MaxValue.UtcTicks - started.UtcTicks, TimeSpan.Zero) : null,
                })],
            };
        }
    }

    /// <summary>
    /// The machine's process table as <paramref name="inner"/> reads it, without the processes <paramref name="unseen"/>
    /// names - as a reading taken before they started would be.
    /// </summary>
    private sealed class Unseen(IProcessTable inner, IReadOnlyList<int> unseen) : IProcessTable
    {
        public async Task<ProcessTableReading> ReadAsync(CancellationToken cancellationToken = default)
        {
            var reading = await inner.ReadAsync(cancellationToken);

            return reading with { Processes = [.. reading.Processes.Where(process => !unseen.Contains(process.Id))] };
        }
    }

    /// <summary>
    /// The machine's ends, but for the first listing of every process, which lacks the process <paramref name="late"/>
    /// names - as one started after that listing was read would be.
    /// </summary>
    private sealed class ListedLate(int late) : ProcessEnds
    {
        private int _listings;

        public override IReadOnlyList<(int Id, int Parent)>? Parents()
        {
            var listed = base.Parents();

            return Interlocked.Increment(ref _listings) == 1 ? listed?.Where(process => process.Id != late).ToList() : listed;
        }
    }

    /// <summary>
    /// The machine's ends, but for every listing of every process read before anything is killed, which lacks the process
    /// <paramref name="late"/> names - as one whose creation was under way as its parent was held, joining the listing only
    /// after the last round, would.
    /// </summary>
    private sealed class ListedOnceKilled(int late) : ProcessEnds
    {
        private int _killed;

        public override void End(KeptProcess process)
        {
            Volatile.Write(ref _killed, 1);
            base.End(process);
        }

        public override void EndGroup(int group)
        {
            Volatile.Write(ref _killed, 1);
            base.EndGroup(group);
        }

        public override IReadOnlyList<(int Id, int Parent)>? Parents()
        {
            var listed = base.Parents();

            return Volatile.Read(ref _killed) == 0 ? listed?.Where(process => process.Id != late).ToList() : listed;
        }
    }

    /// <summary>The machine's ends, but for every listing of every process, which lacks the process <paramref name="hidden"/> names.</summary>
    private sealed class Hiding(int hidden) : ProcessEnds
    {
        public override IReadOnlyList<(int Id, int Parent)>? Parents() => base.Parents()?.Where(process => process.Id != hidden).ToList();
    }

    /// <summary>The machine's ends, but for the system's listing of every process, which cannot be read.</summary>
    private sealed class Unlisted : ProcessEnds
    {
        public override IReadOnlyList<(int Id, int Parent)>? Parents() => null;
    }

    /// <summary>
    /// The machine's ends, counting each process held, and saying how many had been held as each listing of every process
    /// was asked - and as each reading of the process table <see cref="Table"/> reads was.
    /// </summary>
    private sealed class CountedEnds(IProcessTable inner) : ProcessEnds
    {
        private int _held;
        private readonly List<int> _heldAtEachReading = [];
        private readonly List<int> _heldAtEachListing = [];

        /// <summary>How many processes had been held as each reading of <see cref="Table"/> was asked, in order.</summary>
        public IReadOnlyList<int> HeldAtEachReading
        {
            get
            {
                lock (_heldAtEachReading)
                {
                    return [.. _heldAtEachReading];
                }
            }
        }

        /// <summary>How many processes had been held as each listing of every process was asked, in order.</summary>
        public IReadOnlyList<int> HeldAtEachListing
        {
            get
            {
                lock (_heldAtEachReading)
                {
                    return [.. _heldAtEachListing];
                }
            }
        }

        /// <summary>The process table, as <c>inner</c> reads it.</summary>
        public IProcessTable Table => new Counting(this, inner);

        public override int Hold(int id)
        {
            Interlocked.Increment(ref _held);
            return base.Hold(id);
        }

        public override IReadOnlyList<(int Id, int Parent)>? Parents()
        {
            lock (_heldAtEachReading)
            {
                _heldAtEachListing.Add(Volatile.Read(ref _held));
            }

            return base.Parents();
        }

        private sealed class Counting(CountedEnds ends, IProcessTable inner) : IProcessTable
        {
            public Task<ProcessTableReading> ReadAsync(CancellationToken cancellationToken = default)
            {
                lock (ends._heldAtEachReading)
                {
                    ends._heldAtEachReading.Add(Volatile.Read(ref ends._held));
                }

                return inner.ReadAsync(cancellationToken);
            }
        }
    }

    private static int GetSidOfThisProcess() => getsid(0);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern int GetProcessId(nint process);
}
