using System.Collections.Concurrent;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Mutations;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.SetUps;
using DssHarness.Core.Runs;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// A leg placed on another machine runs there. These pin the part that makes that true: the request
/// the host is sent, and how its answer becomes this run's ledger line.
/// </summary>
public sealed class RemoteLegRunnerTests
{
    /// <summary>
    /// What the end of a leg's command on its host could not reach or end is said under the command running the leg, on
    /// the leg's own line, once (<see cref="UnreachedSaying"/>).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatTheEndOfALegsCommandCouldNotReachOrEnd_IsSaidOnTheLegsOwnLine(bool stopped)
    {
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            Answer(command, Ledger("passed", "412 tests", 2.5, 2.1, 412));
            return HostResults.Finished(command, 0);
        });
        var harness = new HarnessFactory();

        var (said, _) = await UnreachedSaid.ByAsync(
            harness,
            stopped,
            (stop, token) => new RemoteLegRunner(new UnreachingHostCommands(hosts, stop), harness.Output).RunAsync("test", Leg(), [], cancellationToken: token));

        Assert.Equal([UnreachedSaid.Warned("test", Leg().Name)], said);
    }

    [Fact]
    public async Task TheHostIsAskedToRunTheSameCommand_ForThatLegAlone_AndOnItself()
    {
        HostCommand? sent = null;

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            sent = command;
            Answer(command, Ledger("passed", "412 tests", 2.5, 2.1, 412));

            return HostResults.Finished(command, 0);
        });

        var entry = await Runner(hosts).RunAsync(
            "test",
            Leg(),
            ["--filter", "auth"],
            cancellationToken: TestContext.Current.CancellationToken);

        var request = Request(sent);

        Assert.Equal(HostAgentRequestKind.Run, request.Kind);
        Assert.Equal("/home/dev/repo", request.Directory);

        // Its input is held open, with the beat the request says written on it: a host that hears neither its end nor
        // its beat cancels the leg, so no leg outlives the command that dispatched it, whatever carries the input.
        Assert.True(sent!.HoldStandardInputOpen);
        Assert.Equal(HostAgentProtocol.BeatSeconds, request.BeatSeconds);
        Assert.Equal(new InputBeat(TimeSpan.FromSeconds(HostAgentProtocol.BeatSeconds), HostAgentProtocol.BeatLine), sent.StandardInputBeat);

        // What reaches the host is bound as a local leg's phase is: on Windows it ends with this process, and under a
        // run's machine step it is apart from the engine's terminal and recorded while it runs.
        Assert.True(sent.Bound);

        // The command this machine was asked to run, for this leg only, answered as data, and with
        // the host told to run it on itself: a host free to dispatch onward would put the verdict one
        // further hop from the reader, and could not terminate by construction.
        Assert.Equal(
            ["test", "--legs", "wsl-debug", "--json", RemoteLegRunner.HereOption, "wsl Example-Linux", "--filter", "auth"],
            request.Arguments);

        Assert.Equal(LegVerdict.Passed, entry.Verdict);
        Assert.Equal("412 tests", entry.Detail);
        Assert.Equal(412, entry.TestCount);
        Assert.Equal(TimeSpan.FromSeconds(2.5), entry.Duration);
        Assert.Equal(TimeSpan.FromSeconds(2.1), entry.CommandTime);
    }

    /// <summary>
    /// A leg whose process there asks how many of its shards may run is told to, and is answered on the input held open for
    /// it. What it asks by is no other note's, each of which is told on as ever, and neither is relayed. Once its command
    /// has finished, what its shards ran by is given back, though it never said that they had ended.
    /// </summary>
    [Fact]
    public async Task ALegsShards_AreLetRunAsItAsks_AndWhatTheyRunByIsGivenBackOnceItsCommandHasFinished()
    {
        var harness = new HarnessFactory();
        var turns = new ShardTurns(2);
        var noted = new List<(string Kind, string Text)>();
        (string Ask, ShardsLet Let)? answered = null;
        HostAgentRequest? sent = null;
        bool? left = null;
        var shards = new DispatchedShards(
            async (asked, stopped) => new ShardsHeld(asked) { Turns = await turns.TakeAsync(asked, null, stopped) },
            _ => throw new InvalidOperationException("No process was to be waited for."),
            TestContext.Current.CancellationToken);
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            Answer(command, Ledger("passed", "412 tests", 2.5, 2.1, 412));
            return HostResults.Finished(command, 0);
        })
        {
            AtWork = async command =>
            {
                var host = new AskingHost(command);

                sent = host.Request;
                command.OnErrorLine!(HostAgentProtocol.NoteLine(host.Request.Nonce!, "another", last: true, Convert.ToBase64String("its text"u8)));
                host.Ask(2, "first");
                answered = await host.AnswerAsync(TestContext.Current.CancellationToken);
                left = ShardTurnsTests.AnyLeft(turns);
            },
        };

        var entry = await Runner(hosts, harness).RunAsync(
            "test",
            Leg() with { ShardsAtOnce = 2 },
            [],
            onNote: (kind, text) => noted.Add((kind, text)),
            shards: shards,
            cancellationToken: TestContext.Current.CancellationToken).WaitAsync(ClockDrive.Within, TestContext.Current.CancellationToken);

        await shards.EndedAsync().WaitAsync(ClockDrive.Within, TestContext.Current.CancellationToken);

        Assert.Equal((LegVerdict.Passed, true, (int?)2), (entry.Verdict, sent!.AsksForShards, sent.ShardsAtOnce));
        Assert.Equal((("first", new ShardsLet(2)), false), (answered!.Value, left!.Value));
        Assert.Equal([("another", "its text")], noted);
        Assert.True(ShardTurnsTests.AnyLeft(turns));
        Assert.DoesNotContain("note", harness.StandardError.ToString(), StringComparison.Ordinal);
        shards.ThrowIfFailed();
    }

    /// <summary>
    /// A leg's command that is started once more, its first start having failed before anything ran there, is answered as it
    /// asks: the first one's end is not the leg's.
    /// </summary>
    [Fact]
    public async Task ACommandStartedOnceMore_IsStillLetRunItsShards()
    {
        var harness = new HarnessFactory();
        ShardsLet? let = null;
        var starts = 0;
        var shards = new DispatchedShards((asked, _) => Task.FromResult(new ShardsHeld(asked)), agentEnded: null, TestContext.Current.CancellationToken);
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            if (starts == 1)
            {
                command.OnErrorLine?.Invoke(FailureLine.For("test", CouldNotLoad));
                return HostResults.Finished(command, HarnessExit.InternalError);
            }

            Answer(command, Ledger("passed", "412 tests", 2.5, 2.1, 412));
            return HostResults.Finished(command, 0);
        })
        {
            AtWork = async command =>
            {
                if (++starts == 2)
                {
                    let = await new AskingHost(command).AskAsync(2, TestContext.Current.CancellationToken);
                }
            },
        };

        var entry = await Runner(hosts, harness).RunAsync("test", Leg(), [], shards: shards, cancellationToken: TestContext.Current.CancellationToken)
            .WaitAsync(ClockDrive.Within, TestContext.Current.CancellationToken);

        Assert.Equal((LegVerdict.Passed, 2, new ShardsLet(2)), (entry.Verdict, starts, let!));
    }

    /// <summary>
    /// What served a leg's command in a distribution is waited for until it is known to have ended, however often it is not
    /// yet, or cannot be told. Where the first look does not say so, what is waited for is said as the wait begins and every
    /// five minutes after, with why it cannot be told where it cannot; where it does, nothing is said.
    /// </summary>
    [Fact]
    public async Task WhatServedALegsCommand_IsWaitedForUntilItIsKnownToHaveEnded()
    {
        const string Boot = "0f3c5a1e-7d2b-4c6f-9a8e-1b2d3c4e5f60";
        const string Subject = "what it started in wsl Example-Linux to end, since nothing said that it has";
        const string Busy = "wsl Example-Linux did not say whether process 4242 runs there (exit 1): it is busy";
        var agent = new HostProcess(4242, $"{Boot}:17");
        var gone = HostResults.Ok($"{Boot}\ngone\n");
        var looks = new Queue<ProcessResult>(
        [
            HostResults.Ok($"{Boot}\n4242 (dssharness) S {string.Join(' ', Enumerable.Repeat(1, 18))} 17 0 0\n"),
            HostResults.Failed(1, "it is busy"),
            HostResults.Failed(1, "it is busy"),
            gone,
        ]);
        var said = new ConcurrentQueue<string>();
        var clock = new TimerClock();
        var hosts = new ScriptedHostCommands((_, _) => looks.Dequeue()) { RunningWslDistributions = () => HostResults.Ok("Example-Linux\n") };
        var runner = new RemoteLegRunner(hosts, new HarnessFactory().Output, clock: clock);
        var waiting = runner.UntilAgentEndsAsync(Leg(), agent, said.Enqueue);

        // Both the pause before the next look and the wait's own before it is said again stand, each time, before either passes.
        async Task LookedAsync(int looked)
        {
            await clock.WaitingAsync(2).WaitAsync(ClockDrive.Within, TestContext.Current.CancellationToken);
            Assert.Equal(looked, hosts.Calls.Count);
        }

        await LookedAsync(1);
        Assert.Equal([$"waits for {Subject}"], said);

        clock.Advance(TimeSpan.FromSeconds(1));
        await LookedAsync(2);
        Assert.Single(said);

        clock.Advance(TimeSpan.FromMinutes(5));
        await LookedAsync(3);
        Assert.Equal([$"waits for {Subject}", $"has waited 5m01s for {Subject}: {Busy}"], said);

        clock.Advance(TimeSpan.FromSeconds(1));
        await waiting.WaitAsync(ClockDrive.Within, TestContext.Current.CancellationToken);
        Assert.Equal((4, 2), (hosts.Calls.Count, said.Count));

        looks.Enqueue(gone);
        await runner.UntilAgentEndsAsync(Leg(), agent, said.Enqueue).WaitAsync(ClockDrive.Within, TestContext.Current.CancellationToken);
        Assert.Equal((5, 2), (hosts.Calls.Count, said.Count));
    }

    /// <summary>
    /// A command run with -v has the host run the leg's command with it too, so the leg's step output reaches the reader
    /// as a leg run here shows it, relayed from the host's standard error: with the host's agent alone verbose, a leg on a
    /// host printed its verdict and nothing of its steps. Without -v, neither is.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AVerboseCommand_HasTheHostRunTheLegsCommandVerboseToo(bool verbose)
    {
        HostCommand? sent = null;

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            sent = command;
            Answer(command, Ledger("passed", "412 tests", 2.5, 2.1, 412));

            // What the leg's command writes of its steps where it is verbose, to its standard error under --json.
            var steps = Request(command).Arguments.Contains(HostAgentProtocol.VerboseOption) ? "test: step 'compile': cc -c a.c\n" : string.Empty;

            return HostResults.Finished(command, 0, steps);
        });

        var error = new StringWriter();
        var output = new ConsoleHarnessOutput(new StringWriter(), error, verbose);

        await new RemoteLegRunner(hosts, output).RunAsync("test", Leg(), [], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(
            verbose
                ? ["test", "--legs", "wsl-debug", "--json", RemoteLegRunner.HereOption, "wsl Example-Linux", HostAgentProtocol.VerboseOption]
                : ["test", "--legs", "wsl-debug", "--json", RemoteLegRunner.HereOption, "wsl Example-Linux"],
            Request(sent).Arguments);
        Assert.Equal(verbose, sent!.Arguments.Contains(HostAgentProtocol.VerboseOption));
        Assert.Equal(verbose, error.ToString().Contains("test: step 'compile': cc -c a.c", StringComparison.Ordinal));
    }

    /// <summary>
    /// What a leg is given of its own follows the command's options, and an argument that carries bytes is sent as one,
    /// which the host's command reads as their base64 text, as it reads every argument as text.
    /// </summary>
    [Fact]
    public async Task ALegsOwnArguments_FollowTheCommands_AndOneCarryingBytesIsReadAsItsBase64Text()
    {
        HostCommand? sent = null;
        byte[] carried = [0, 1, 2, 250, 251, 252, 253, 254, 255];

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            sent = command;
            Answer(command, Ledger("passed", "412 tests", 2.5, 2.1, 412));

            return HostResults.Finished(command, 0);
        });

        await Runner(hosts).RunAsync(
            "test",
            Leg(),
            ["--filter", "auth", "--held", HostArgument.Carrying(carried)],
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(
            ["test", "--legs", "wsl-debug", "--json", RemoteLegRunner.HereOption, "wsl Example-Linux", "--filter", "auth", "--held", Convert.ToBase64String(carried)],
            Request(sent).Arguments.Select(argument => argument.Text));
    }

    /// <summary>
    /// A note the host's command writes while it runs is read whole, however many lines its pieces take, and never
    /// relayed: what its standard error carries beside it is relayed as it came. A piece no base64 holds loses the note
    /// it belonged to and no other - the record the notes feed then lacks that arm, which is pending, never a wrong
    /// verdict - and a note told whole by one line is read after it.
    /// </summary>
    [Fact]
    public async Task ANote_IsReadWholeHoweverManyLinesItTakes_AndNeverRelayed()
    {
        var harness = new HarnessFactory();
        var noted = new List<(string Kind, string Text)>();

        // Longer than one piece, so its crossing takes three lines.
        var whole = new string('t', HostAgentProtocol.CarriedPiece * 2 + 3);

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            var nonce = Request(command).Nonce!;

            // The note as the host's command writes it: whole, in pieces of at most CarriedPiece bytes.
            var written = new StringWriter();
            var notes = new HostNotes(
                CommandOrigin.Served(Dispatch.Of(new HostAgentRequest { Kind = HostAgentRequestKind.Run, Arguments = [MutationService.CommandName], Nonce = nonce })),
                new ConsoleHarnessOutput(new StringWriter(), written, verbose: false));

            command.OnErrorLine?.Invoke("check-mutations: wsl-debug: driving arm 'charge'");
            notes.Write(NoteSink.ArmKind, whole);

            foreach (var line in written.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                command.OnErrorLine?.Invoke(line.TrimEnd('\r'));
            }

            // A note whose first piece arrives damaged, then one told whole by a line: the first is lost, the second read.
            command.OnErrorLine?.Invoke(HostAgentProtocol.NoteLine(nonce, NoteSink.TableKind, last: false, "***"));
            command.OnErrorLine?.Invoke(HostAgentProtocol.NoteLine(nonce, NoteSink.TableKind, last: true, Convert.ToBase64String("a table"u8)));
            command.OnErrorLine?.Invoke("check-mutations: wsl-debug: 2 arm(s) swept");

            Answer(command, Ledger("passed", "2 arm(s) swept", 2.5, 2.1, 412));

            return HostResults.Finished(command, 0);
        });

        await Runner(hosts, harness).RunAsync(
            MutationService.CommandName,
            Leg(),
            [],
            onNote: (kind, text) => noted.Add((kind, text)),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal([(NoteSink.ArmKind, whole), (NoteSink.TableKind, "a table")], noted);

        var shown = harness.StandardError.ToString();

        Assert.Contains("check-mutations: wsl-debug: driving arm 'charge'", shown, StringComparison.Ordinal);
        Assert.Contains("check-mutations: wsl-debug: 2 arm(s) swept", shown, StringComparison.Ordinal);
        Assert.DoesNotContain(HostAgentProtocol.CommandName + ": note", shown, StringComparison.Ordinal);
    }

    /// <summary>
    /// A leg of a run is sent with that run and its priority beside its command, never in its arguments: a leg on the host
    /// asking its heavy-leg slots is recorded under the run, so the legs of one command wait for each other's slots without
    /// that wait counting, and asks the host's dispatch queue at the run's priority. A command that runs no leg of a run
    /// sends neither.
    /// </summary>
    [Fact]
    public async Task ALegOfARun_IsSentWithItsRunAndItsPriority_BesideItsCommand()
    {
        var sent = new List<HostCommand>();
        var run = RunId.New();

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            sent.Add(command);
            Answer(command, Ledger("passed", "412 tests", 2.5, 2.1, 412));
            return HostResults.Finished(command, 0);
        });

        await Runner(hosts).RunAsync("build", Leg(), [], run, priority: 8, onNote: null, cancellationToken: TestContext.Current.CancellationToken);
        await Runner(hosts).RunAsync("clean", Leg(), [], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal([(run.Value, 8), (null, null)], sent.Select(command => (Request(command).RunId, Request(command).Priority)));
        Assert.DoesNotContain(run.Value, Request(sent[0]).Arguments);
    }

    /// <summary>
    /// The host's own run line - which it names once, as it begins - is never relayed: the dispatcher says it as this
    /// leg's, its leg before it and its host after it. A later line of the same shape is a program's own output - a
    /// suite that runs this tool prints one - and is relayed as it came. The leg's entry carries the run the host named,
    /// as its document says.
    /// </summary>
    [Fact]
    public async Task TheHostsOwnRunLine_IsSaidAsTheLegs_NeverRelayed_AndLaterOnesAre()
    {
        const string HostRun = "20261012-150240-9f8e7d6c";

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            Answer(
                command,
                $$"""{"runId": "{{HostRun}}", "legs": [{"leg": "wsl-debug", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1}]}""");

            return HostResults.Finished(
                command,
                0,
                $"test: run {HostRun}\n"
                + "test: step 'compile': cc -c a.c\n"
                + "test: run 20261012-151200-deadbeef\n");
        });

        var shown = new StringWriter();
        var relayed = new StringWriter();
        var output = new ConsoleHarnessOutput(shown, relayed, verbose: false);

        var entry = await new RemoteLegRunner(hosts, output)
            .RunAsync("test", Leg(), [], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(
            $"test: wsl-debug: run {HostRun} on wsl Example-Linux" + Environment.NewLine,
            shown.ToString());
        Assert.DoesNotContain($"test: run {HostRun}", relayed.ToString(), StringComparison.Ordinal);
        Assert.Contains("test: step 'compile': cc -c a.c", relayed.ToString(), StringComparison.Ordinal);
        Assert.Contains("test: run 20261012-151200-deadbeef", relayed.ToString(), StringComparison.Ordinal);

        Assert.Equal(HostRun, entry.HostRunId?.Value);
    }

    /// <summary>
    /// A WSL distribution's leg is sent with the drive its disk grows on, as this machine measured it - its build fills that
    /// drive, which the distribution's own room does not show - beside its command; a leg of any other host, and one whose
    /// drive this machine could not measure, is sent none.
    /// </summary>
    [Fact]
    public async Task AWslLeg_IsSentWithTheDriveItsDiskGrowsOn_AndNoOtherLegIs()
    {
        var sent = new List<HostCommand>();
        var drive = new DiskSpace(476L << 30, 1862L << 30, "C:\\");
        var wsl = Leg();
        var ssh = wsl with
        {
            Host = wsl.Host with
            {
                Host = HostId.Ssh("pi"),
                DiskImageSpace = drive,
                Session = new HostSession(new HostConnection { Host = HostId.Ssh("pi"), Address = "192.0.2.10" }, ".dotnet/tools/dssharness"),
            },
        };

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            sent.Add(command);
            Answer(command, Ledger("passed", "412 tests", 2.5, 2.1, 412));
            return HostResults.Finished(command, 0);
        });

        await Runner(hosts).RunAsync("build", wsl with { Host = wsl.Host with { DiskImageSpace = drive } }, [], cancellationToken: TestContext.Current.CancellationToken);
        await Runner(hosts).RunAsync("build", ssh, [], cancellationToken: TestContext.Current.CancellationToken);
        await Runner(hosts).RunAsync("build", wsl, [], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(["C:\\", null, null], sent.Select(command => Request(command).DiskImageDrive));
        Assert.DoesNotContain("C:\\", Request(sent[0]).Arguments);
    }

    /// <summary>
    /// A WSL distribution's leg is sent with the admission this machine's settings file declared as the leg's work began -
    /// the distribution runs on this machine, and holds its build to the floor this machine keeps, by the one reading its
    /// slot was admitted by, never the survey's - beside its command; an ssh host's leg is sent none, a host reading its own
    /// file, and a WSL leg whose machine declares nothing is sent nothing.
    /// </summary>
    [Fact]
    public async Task AWslLeg_IsSentWithThisMachinesSettingsFileAdmission_AndNoOtherLegIs()
    {
        var sent = new List<HostCommand>();
        var settings = new MachineSettingsAnswer("C:\\Users\\u\\AppData\\Local\\dssharness\\settings-m.json", new AdmissionSettings { MinFreeGiB = 6, ReclaimIdleBuilds = true });
        var surveyed = new MachineSettingsAnswer(settings.Path, new AdmissionSettings { MinFreeGiB = 1 });
        var wsl = Leg() with { Host = Leg().Host with { MachineSettings = surveyed } };
        var ssh = wsl with
        {
            Host = wsl.Host with
            {
                Host = HostId.Ssh("pi"),
                MachineSettings = settings,
                Session = new HostSession(new HostConnection { Host = HostId.Ssh("pi"), Address = "192.0.2.10" }, ".dotnet/tools/dssharness"),
            },
        };

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            sent.Add(command);
            Answer(command, Ledger("passed", "412 tests", 2.5, 2.1, 412));
            return HostResults.Finished(command, 0);
        });

        await Runner(hosts).RunAsync("build", wsl with { AdmittedBy = new AdmissionReading(null, settings.Admission, null) }, [], cancellationToken: TestContext.Current.CancellationToken);
        await Runner(hosts).RunAsync("build", ssh with { AdmittedBy = new AdmissionReading(null, settings.Admission, null) }, [], cancellationToken: TestContext.Current.CancellationToken);
        await Runner(hosts).RunAsync("build", wsl, [], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal<(double?, bool?)?>(
            [(6.0, true), null, null],
            sent.Select(command => Request(command).MachineAdmission is { } carried ? (carried.MinFreeGiB, carried.ReclaimIdleBuilds) : ((double?, bool?)?)null));
    }

    /// <summary>
    /// A host runs the leg under a run of its own, and says where that run keeps its records: the
    /// leg's line carries it, so the caller is told where its records are as for a leg run here. A
    /// host that says nothing about it names nothing.
    /// </summary>
    [Theory]
    [InlineData("/home/dev/repo/.harness-config/runs/20260919-101500-0a1b2c3d")]
    [InlineData(null)]
    public async Task TheHostsOwnRunDirectory_IsCarriedOnTheLegsLine(string? runDirectory)
    {
        var ledger = Ledger("passed", "412 tests", 2.5, 2.1, 412);

        if (runDirectory is not null)
        {
            ledger = ledger.Replace("\"exitCode\": 0,", $"\"exitCode\": 0,\n  \"runDirectory\": \"{runDirectory}\",", StringComparison.Ordinal);
        }

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            Answer(command, ledger);

            return HostResults.Finished(command, 0);
        });

        var entry = await Runner(hosts).RunAsync("test", Leg(), [], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(runDirectory, entry.RunDirectory);
    }

    /// <summary>
    /// The steps the host's operating system left out travel on the leg's line, read from the very
    /// document a host writes, so the two ends cannot disagree about where they are kept; a host
    /// that ran every step names none.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheStepsTheHostsSystemLeftOut_AreCarriedOnTheLegsLine(bool leftOut)
    {
        IReadOnlyList<string> skipped = leftOut ? ["msvc", "sign"] : [];

        var written = LedgerReport
            .From([new LegEntry { Leg = "wsl-debug", Verdict = LegVerdict.Passed, SkippedSteps = skipped }], durationWarningFactor: 0)
            .ToJson(cancelled: false, unfinished: []);

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            Answer(command, written);

            return HostResults.Finished(command, 0);
        });

        var entry = await Runner(hosts).RunAsync("run", Leg(), [], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(skipped, entry.SkippedSteps);
    }

    /// <summary>
    /// The manual steps a host ran, and the steps its run did not select, travel on the leg's line read
    /// from the document the host writes: a leg run there is no less marked than one run here.
    /// </summary>
    [Fact]
    public async Task TheManualStepsAHostRan_AndTheStepsItLeftOut_AreCarriedOnTheLegsLine()
    {
        var written = LedgerReport
            .From([new LegEntry { Leg = "wsl-debug", Verdict = LegVerdict.Passed, RanSteps = ["prepare", "bench"], ManualSteps = ["bench"], UnselectedSteps = ["build"] }], durationWarningFactor: 0)
            .ToJson(cancelled: false, unfinished: []);

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            Answer(command, written);

            return HostResults.Finished(command, 0);
        });

        var entry = await Runner(hosts).RunAsync("run", Leg(), [], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(["prepare", "bench"], entry.RanSteps);
        Assert.Equal(["bench"], entry.ManualSteps);
        Assert.Equal(["build"], entry.UnselectedSteps);
    }

    /// <summary>
    /// What a leg's steps kept on a host travels on its line, each relative to the tree: the same path in this
    /// machine's tree, which sync --pull takes to bring it back.
    /// </summary>
    [Fact]
    public async Task WhatALegKeptOnAHost_IsNamedOnItsLine_AsSyncPullTakesIt()
    {
        const string Kept = ".harness-config/runner/actions/corpus/artifacts/run-1/wsl-debug/pack/payload.txt";

        var written = LedgerReport
            .From([new LegEntry { Leg = "wsl-debug", Verdict = LegVerdict.Passed, KeptOutputs = [Kept] }], durationWarningFactor: 0)
            .ToJson(cancelled: false, unfinished: []);

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            Answer(command, written);

            return HostResults.Finished(command, 0);
        });

        var entry = await Runner(hosts).RunAsync("run", Leg(), [], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal([Kept], entry.KeptOutputs);
    }

    /// <summary>
    /// What a host's test invocation kept as failure evidence travels on its leg's line, read from the very document
    /// the host writes: its directory spelled as that host spells it, and each file it names - kept, refused over the
    /// cap, unreadable, or a path that named nothing. The evidence itself stays beside that host's own log, and
    /// crosses back over the host's transport.
    /// </summary>
    [Fact]
    public async Task WhatALegKeptOnFailureOnAHost_IsCarriedOnItsLine()
    {
        var written = LedgerReport
            .From(
                [
                    new LegEntry
                    {
                        Leg = "wsl-debug",
                        Verdict = LegVerdict.Failed,
                        KeptOnFailure = new DssHarness.Core.Testing.KeptOnFailure(
                            "~/.harness-config/runs/r1/wsl-debug/kept-on-failure",
                            Bytes: 2048,
                            Kept: ["corpus-out/report-N2-r0.json"],
                            RefusedOverCap: ["corpus-out/huge.bin"],
                            Unreadable: [],
                            NamedNothing: ["absent"]),
                    },
                ],
                durationWarningFactor: 0)
            .ToJson(cancelled: false, unfinished: []);

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            Answer(command, written);

            return HostResults.Finished(command, 0);
        });

        var entry = await Runner(hosts).RunAsync("test", Leg(), [], cancellationToken: TestContext.Current.CancellationToken);

        var carried = entry.KeptOnFailure;

        Assert.NotNull(carried);
        Assert.Equal("~/.harness-config/runs/r1/wsl-debug/kept-on-failure", carried.Directory);
        Assert.Equal(2048, carried.Bytes);
        Assert.Equal(["corpus-out/report-N2-r0.json"], carried.Kept);
        Assert.Equal(["corpus-out/huge.bin"], carried.RefusedOverCap);
        Assert.Empty(carried.Unreadable);
        Assert.Equal(["absent"], carried.NamedNothing);
    }

    /// <summary>
    /// The units a host's build failed to build travel on its leg's line, read from the very document the host writes:
    /// each by its source where the build named one and by its step always, whether it was kept going, and how far its
    /// tool got - so this machine's line says them, and that a unit the tool never reached was not built, as the host's
    /// said them. Where which units failed was not read there, the reason travels instead, never as none failing.
    /// </summary>
    [Fact]
    public async Task TheUnitsAHostsBuildFailed_AreCarriedOnItsLine()
    {
        FailedUnits[] sent =
        [
            new("ninja", [new FailedUnit("src/a.c", "CMakeFiles/app.dir/src/a.c.o"), new FailedUnit(null, "app")], null, KeptGoing: false, StopsAtFirst: true, 22, 1093),
            FailedUnits.NotRead("MSBuild", keptGoing: true, stopsAtFirst: false),
        ];

        foreach (var failed in sent)
        {
            var written = LedgerReport
                .From([new LegEntry { Leg = "wsl-debug", Verdict = LegVerdict.Failed, Detail = "build exited 1", FailedUnits = failed }], durationWarningFactor: 0)
                .ToJson(cancelled: false, unfinished: []);

            var hosts = new ScriptedHostCommands((_, command) =>
            {
                Answer(command, written);

                return HostResults.Finished(command, 0);
            });

            var carried = (await Runner(hosts).RunAsync("build", Leg(), [], cancellationToken: TestContext.Current.CancellationToken)).FailedUnits;

            Assert.NotNull(carried);
            Assert.Equal(failed.Units, carried.Units);
            Assert.Equal(
                (failed.Tool, failed.Unread, failed.KeptGoing, failed.StopsAtFirst, failed.StepsRun, failed.StepsPlanned),
                (carried.Tool, carried.Unread, carried.KeptGoing, carried.StopsAtFirst, carried.StepsRun, carried.StepsPlanned));
            Assert.Equal(failed.Describe(), carried.Describe());
        }
    }

    /// <summary>
    /// Each arm a host's sweep was asked about travels on its leg's line as the host judged it, read from the very
    /// document the host writes: what its run measured beside what it declares, the key of what it was judged on, why
    /// --pending swept it or which passed held it, and its records as the host names them, which stay on that host - its
    /// detail and why it was swept naming the host as declared, never by an address its name resolved to, and a verdict
    /// this build does not know read as poisoned rather than as any it does. How many of the leg's arms held and how many
    /// were swept travels with it.
    /// </summary>
    [Fact]
    public async Task EachArmAHostsSweepJudged_IsCarriedOnItsLegsLine()
    {
        var written = LedgerReport
            .From(
                [
                    new LegEntry
                    {
                        Leg = "wsl-debug",
                        Verdict = LegVerdict.Survived,
                        Arms =
                        [
                            new ArmEntry
                            {
                                Arm = "charge-bound",
                                Verdict = LegVerdict.Survived,
                                Detail = "ran 3 case(s) beside 192.0.2.10, and none failed",
                                Duration = TimeSpan.FromSeconds(12.5),
                                Worker = 2,
                                Cases = 3,
                                DeclaredCases = 3,
                                Reds = [],
                                DeclaredReds = ["Fixture.Charge"],
                                Records = "/home/dev/repo/.harness-config/runs/r1/wsl-debug/arms/charge-bound",
                                Key = "9f2c0e",
                                Pending = new ArmPending("host-changed", "it was judged on ssh:192.0.2.10, and this leg runs on ssh:mac"),
                            },
                            new ArmEntry { Arm = "floor", Verdict = LegVerdict.Passed, Detail = "a verdict of a later build", DeclaredCases = 3, DeclaredReds = ["Fixture.Floor"] },
                            new ArmEntry
                            {
                                Arm = "depth",
                                Verdict = LegVerdict.SkippedNotSelected,
                                Detail = "--pending left it out: its passed of run 20261012-145059-ba433418 (2026-10-12 14:58Z) holds",
                                Key = "77a0",
                                Held = new ArmHeld("20261012-145059-ba433418", new DateTimeOffset(2026, 10, 12, 14, 58, 11, TimeSpan.Zero)),
                            },
                        ],
                        PendingSweep = new PendingSweep(1, 2),
                    },
                ],
                durationWarningFactor: 0)
            .ToJson(cancelled: false, unfinished: [])
            .Replace("\"verdict\": \"passed\"", "\"verdict\": \"exploded\"", StringComparison.Ordinal);

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            Answer(command, written);

            return HostResults.Finished(command, 0);
        });

        var mac = HostId.Ssh("mac");
        var connection = new HostConnection
        {
            Host = mac,
            Address = "mac.invalid",
            Resolved = new ResolvedAddresses(new AddressResolution("mac.invalid", Attempts: 1, ["192.0.2.10"]), NSubstitute.Substitute.For<IHostAddressResolver>()),
        };
        var leg = Leg() with { Host = Leg().Host with { Host = mac, Session = new HostSession(connection, ".dotnet/tools/dssharness") } };

        var entry = await Runner(hosts).RunAsync(MutationService.CommandName, leg, [], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(["charge-bound", "floor", "depth"], entry.Arms.Select(arm => arm.Arm));
        Assert.Equal(new PendingSweep(1, 2), entry.PendingSweep);
        Assert.Equal(new ArmPending("host-changed", "it was judged on ssh:mac.invalid, and this leg runs on ssh:mac"), entry.Arms[0].Pending);
        Assert.Equal(
            (new ArmHeld("20261012-145059-ba433418", new DateTimeOffset(2026, 10, 12, 14, 58, 11, TimeSpan.Zero)), "77a0", (ArmPending?)null),
            (entry.Arms[2].Held, entry.Arms[2].Key, entry.Arms[2].Pending));

        var charge = entry.Arms[0];

        Assert.Equal((LegVerdict.Survived, "ran 3 case(s) beside mac.invalid, and none failed"), (charge.Verdict, charge.Detail));
        Assert.Equal(TimeSpan.FromSeconds(12.5), charge.Duration);
        Assert.Equal((2, 3, 3), (charge.Worker, charge.Cases, charge.DeclaredCases));
        Assert.NotNull(charge.Reds);
        Assert.Empty(charge.Reds);
        Assert.Equal(["Fixture.Charge"], charge.DeclaredReds);
        Assert.Equal("/home/dev/repo/.harness-config/runs/r1/wsl-debug/arms/charge-bound", charge.Records);
        Assert.Equal("9f2c0e", charge.Key);

        var floor = entry.Arms[1];

        Assert.Equal(LegVerdict.Poisoned, floor.Verdict);
        Assert.Equal((null, null, null, null, null), (floor.Worker, floor.Cases, floor.Reds, floor.Records, floor.Key));
        Assert.Equal(["Fixture.Floor"], floor.DeclaredReds);
    }

    /// <summary>
    /// Each control a host's sweep stopped is carried on its leg's line as the host judged it, read from the very
    /// document a host writes: its detail named by the host this machine knows, its records named as the host names them,
    /// which stay on that host, and what ctest registered for its red cases carried whole - the match, the tests, and
    /// what of each a sweep does not apply.
    /// </summary>
    [Fact]
    public async Task EachControlAHostsSweepStopped_IsCarriedOnItsLegsLine_WithWhatCtestRegistered()
    {
        var written = LedgerReport
            .From(
                [
                    new LegEntry
                    {
                        Leg = "wsl-debug",
                        Verdict = LegVerdict.Failed,
                        Detail = "the unmutated fixture_tests has 1 red: Fixture.Depth",
                        Controls =
                        [
                            new ControlEntry(
                                "fixture_tests",
                                "failed",
                                "the unmutated fixture_tests has 1 red: Fixture.Depth; ctest registers 'Fixture.Depth' as test 'lex.depth', whose TIMEOUT (120) a sweep does not apply",
                                ["Fixture.Depth"],
                                "/home/dev/repo/.harness-config/runs/r/wsl-debug/controls/fixture_tests",
                                new CtestControl(
                                    Matched: "by-name",
                                    Unread: null,
                                    Tests: [new CtestTestLine("lex.depth", ["Fixture.Depth"], [new NotApplied("TIMEOUT", ["120"])])])),
                        ],
                    },
                ],
                durationWarningFactor: 0)
            .ToJson(cancelled: false, unfinished: []);

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            Answer(command, written);

            return HostResults.Finished(command, 0);
        });

        var entry = await Runner(hosts).RunAsync(MutationService.CommandName, Leg(), [], cancellationToken: TestContext.Current.CancellationToken);

        var control = Assert.Single(entry.Controls);

        Assert.Equal(
            ("fixture_tests", "failed", "the unmutated fixture_tests has 1 red: Fixture.Depth; ctest registers 'Fixture.Depth' as test 'lex.depth', whose TIMEOUT (120) a sweep does not apply", "Fixture.Depth", "/home/dev/repo/.harness-config/runs/r/wsl-debug/controls/fixture_tests"),
            (control.Runner, control.Verdict, control.Detail, Assert.Single(control.Reds), control.Records));

        var ctest = control.Ctest!;

        Assert.Equal("by-name", ctest.Matched);
        Assert.Null(ctest.Unread);
        Assert.Equal([("lex.depth", "Fixture.Depth", "TIMEOUT", "120")], ctest.Tests.Select(test => (test.Test, string.Join(", ", test.Cases), test.NotApplied[0].Name, test.NotApplied[0].Value[0])));
    }

    /// <summary>
    /// Why ctest on a host could not say what it registered for a control's red cases travels on its leg's line too,
    /// read from the very document a host writes and named by the host this machine knows, as the leg's own detail is:
    /// a control ctest answered nothing for carries the reason beside no match, in the host's words as the
    /// configuration declares them, never by an address its name resolved to.
    /// </summary>
    [Fact]
    public async Task WhyCtestOnAHostCouldNotSay_IsCarriedOnItsLegsLine_NamedByTheHostThisMachineKnows()
    {
        var written = LedgerReport
            .From(
                [
                    new LegEntry
                    {
                        Leg = "wsl-debug",
                        Verdict = LegVerdict.Failed,
                        Detail = "the unmutated fixture_tests has 1 red: Fixture.Depth",
                        Controls =
                        [
                            new ControlEntry(
                                "fixture_tests",
                                "failed",
                                "the unmutated fixture_tests has 1 red: Fixture.Depth",
                                ["Fixture.Depth"],
                                "/home/dev/repo/.harness-config/runs/r/wsl-debug/controls/fixture_tests",
                                new CtestControl(
                                    Matched: null,
                                    Unread: "ctest exited 2: no route to 192.0.2.10",
                                    Tests: [])),
                        ],
                    },
                ],
                durationWarningFactor: 0)
            .ToJson(cancelled: false, unfinished: []);

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            Answer(command, written);

            return HostResults.Finished(command, 0);
        });

        var mac = HostId.Ssh("mac");
        var connection = new HostConnection
        {
            Host = mac,
            Address = "mac.invalid",
            Resolved = new ResolvedAddresses(new AddressResolution("mac.invalid", Attempts: 1, ["192.0.2.10"]), NSubstitute.Substitute.For<IHostAddressResolver>()),
        };
        var leg = Leg() with { Host = Leg().Host with { Host = mac, Session = new HostSession(connection, ".dotnet/tools/dssharness") } };

        var entry = await Runner(hosts).RunAsync(MutationService.CommandName, leg, [], cancellationToken: TestContext.Current.CancellationToken);

        var ctest = Assert.Single(entry.Controls).Ctest!;

        Assert.Null(ctest.Matched);
        Assert.Equal("ctest exited 2: no route to mac.invalid", ctest.Unread);
        Assert.Empty(ctest.Tests);
    }

    /// <summary>
    /// The last lines the phase that failed on a host printed travel on the leg's line, with that phase's name, read from
    /// the very document the host writes: what a reader here has of them, even where the log of that phase cannot be
    /// brought back.
    /// </summary>
    [Fact]
    public async Task TheLastLinesAPhaseThatFailedTherePrinted_AreCarriedOnTheLegsLine()
    {
        IReadOnlyList<string> tail = ["[ 99%] Linking CXX executable app", "ld: symbol(s) not found for architecture arm64"];

        var written = LedgerReport
            .From([new LegEntry { Leg = "wsl-debug", Verdict = LegVerdict.Failed, Detail = "build exited 2", LogTail = tail, TailPhase = "build" }], durationWarningFactor: 0)
            .ToJson(cancelled: false, unfinished: []);

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            Answer(command, written);

            return HostResults.Finished(command, 0);
        });

        var entry = await Runner(hosts).RunAsync("build", Leg(), [], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(tail, entry.LogTail);
        Assert.Equal("build", entry.TailPhase);
    }

    /// <summary>
    /// What a host's leg printed is carried under the name the configuration declares, never by an address the
    /// host's name resolved to: the reason it gave, and the last lines its failed phase printed - the lines its
    /// standard error carried here already say it so.
    /// </summary>
    [Theory]
    [InlineData("skipped-unavailable", "ssh mac: no route to mac.invalid")]
    [InlineData("failed", "no route to mac.invalid")]
    public async Task WhatAHostsLegPrinted_NamesTheHostAsDeclared_NeverByAnAddressItsNameResolvedTo(string verdict, string detail)
    {
        var written = LedgerReport
            .From(
                [new LegEntry { Leg = "wsl-debug", Verdict = Verdicts.Parse(verdict)!.Value, Detail = "no route to 192.0.2.10", LogTail = ["connect 192.0.2.10: refused"] }],
                durationWarningFactor: 0)
            .ToJson(cancelled: false, unfinished: []);

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            Answer(command, written);

            return HostResults.Finished(command, 0);
        });

        var mac = HostId.Ssh("mac");
        var connection = new HostConnection
        {
            Host = mac,
            Address = "mac.invalid",
            Resolved = new ResolvedAddresses(new AddressResolution("mac.invalid", Attempts: 1, ["192.0.2.10"]), NSubstitute.Substitute.For<IHostAddressResolver>()),
        };
        var leg = Leg() with { Host = Leg().Host with { Host = mac, Session = new HostSession(connection, ".dotnet/tools/dssharness") } };

        var entry = await Runner(hosts).RunAsync("build", leg, [], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(detail, entry.Detail);
        Assert.Equal(["connect mac.invalid: refused"], entry.LogTail);
    }

    /// <summary>
    /// What a host's failing phase printed, digested there, travels on its leg's line, read from the very document the
    /// host writes - every diagnostic, failure, frame and count, each file named as the host named it relative to its
    /// copy of the tree - each text naming the host as declared, never by an address its name resolved to, as its tail
    /// does; so this machine's ledger, its --json, a red entry and a continuation record say the host's first error.
    /// A digest this build cannot read is refused as a ledger it cannot read is, never read as none.
    /// </summary>
    [Fact]
    public async Task WhatAHostsFailingPhaseDigestedTo_IsCarriedOnItsLine_NamingTheHostAsDeclared()
    {
        var digest = ResultDigest.Of(
            [new Diagnostic("msbuild", "error", "CS0103", "no route to 192.0.2.10", "src/Program.cs", 12, 35, Stack: [new StackFrame("at Main() in src/Program.cs:line 12", "src/Program.cs", 12, InTree: true)], Log: (14, 14))],
            [new TestFailure("xunit", "App.Tests.Holds", Message: "refused by 192.0.2.10", File: "tests/A.cs", Line: 4)],
            ["connect 192.0.2.10: refused"]);
        var written = LedgerReport
            .From([new LegEntry { Leg = "wsl-debug", Verdict = LegVerdict.Failed, Detail = "build exited 1", Digest = digest }], durationWarningFactor: 0)
            .ToJson(cancelled: false, unfinished: []);

        var mac = HostId.Ssh("mac");
        var connection = new HostConnection
        {
            Host = mac,
            Address = "mac.invalid",
            Resolved = new ResolvedAddresses(new AddressResolution("mac.invalid", Attempts: 1, ["192.0.2.10"]), NSubstitute.Substitute.For<IHostAddressResolver>()),
        };
        var leg = Leg() with { Host = Leg().Host with { Host = mac, Session = new HostSession(connection, ".dotnet/tools/dssharness") } };

        var carried = (await Runner(new ScriptedHostCommands((_, command) =>
        {
            Answer(command, written);

            return HostResults.Finished(command, 0);
        })).RunAsync("build", leg, [], cancellationToken: TestContext.Current.CancellationToken)).Digest;

        Assert.Equal(digest.Document().ToJsonString().Replace("192.0.2.10", "mac.invalid", StringComparison.Ordinal), carried!.Document().ToJsonString());

        // A digest of no shape this build writes is no digest read: the host's answer is refused, saying which leg's.
        var unreadable = System.Text.Json.Nodes.JsonNode.Parse(written)!;
        unreadable["legs"]![0]!["digest"] = System.Text.Json.Nodes.JsonNode.Parse("""{"diagnostics":[{"tool":"msbuild","severity":"error"}]}""");

        var refused = await Assert.ThrowsAsync<HarnessException>(() => Runner(new ScriptedHostCommands((_, command) =>
        {
            Answer(command, unreadable.ToJsonString());

            return HostResults.Finished(command, 0);
        })).RunAsync("build", leg, [], cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.HostUnavailable, "ssh mac answered 'build' with a ledger this build cannot read: its digest of leg 'wsl-debug': 'message' is missing"),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// A host's line whose choice of tests cannot be is this leg failed by the harness, saying what and what the host said:
    /// never a host that could not be reached - a skip a gate that takes an incomplete run passes - and never its verdict,
    /// a pass among them, standing on a choice that cannot be.
    /// </summary>
    [Fact]
    public async Task AHostsLineWhoseChoiceCannotBe_IsTheLegPoisoned_NeverASkip()
    {
        var unit = new DssHarness.Core.Testing.Affected.AffectedUnit("App.Tests.Cart", DssHarness.Core.Testing.Affected.AffectedSources.Changes, ["csharp:App.Tests.Cart.Adds()"], [], []);
        var written = LedgerReport
            .From([new LegEntry { Leg = "wsl-debug", Verdict = LegVerdict.Passed, Detail = "ran 2 test(s)", Affected = new("wsl-debug", 2, [unit, unit], [], false, []) }], durationWarningFactor: 0)
            .ToJson(cancelled: false, unfinished: []);

        var line = await Runner(new ScriptedHostCommands((_, command) =>
        {
            Answer(command, written);

            return HostResults.Finished(command, 0);
        })).RunAsync("build", Leg(), [], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(
            (LegVerdict.Poisoned, "its line says a choice of its tests that cannot be (leg 'wsl-debug' chooses the unit 'App.Tests.Cart' twice), so its verdict stands on nothing; it said: ran 2 test(s)", false),
            (line.Verdict, line.Detail, line.Affected is not null));
    }

    /// <summary>
    /// The project and test set a host's count belongs to travel with the count, read from the very
    /// document the host writes: the host ran what it had, and this machine compares the count with
    /// its siblings as it was counted there, never as its own configuration would name it now.
    /// </summary>
    [Fact]
    public async Task TheProjectAndTestSetAHostCountedFor_AreCarriedWithTheCount()
    {
        var written = LedgerReport
            .From([new LegEntry { Leg = "wsl-debug", Verdict = LegVerdict.Passed, TestCount = 2238, Project = "app", TestSet = "windows" }], durationWarningFactor: 0)
            .ToJson(cancelled: false, unfinished: []);

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            Answer(command, written);

            return HostResults.Finished(command, 0);
        });

        var entry = await Runner(hosts).RunAsync("test", Leg(), [], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(2238, entry.TestCount);
        Assert.Equal("app", entry.Project);
        Assert.Equal("windows", entry.TestSet);
    }

    /// <summary>
    /// The compilers a host's build was configured with travel on the leg's line, read from the very
    /// document the host writes, and are named once on this machine's line - not once per machine
    /// the answer passed through.
    /// </summary>
    [Fact]
    public async Task TheCompilersTheHostBuiltWith_AreCarried_AndNamedOnce()
    {
        IReadOnlyList<DssHarness.Core.Build.CompilerFact> gnu = [new("C", "GNU", "13.2.0"), new("CXX", "GNU", "13.2.0")];

        var written = LedgerReport
            .From([new LegEntry { Leg = "wsl-debug", Verdict = LegVerdict.Failed, Detail = "2 tests failed", Compilers = gnu }], durationWarningFactor: 0)
            .ToJson(cancelled: false, unfinished: []);

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            Answer(command, written);

            return HostResults.Finished(command, HarnessExit.CommandFailed);
        });

        var entry = await Runner(hosts).RunAsync("test", Leg(), [], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(gnu, entry.Compilers);

        var row = LedgerReport.From([entry], durationWarningFactor: 0).Render()[1];

        Assert.Single(System.Text.RegularExpressions.Regex.Matches(row, "compiler:"));
        Assert.EndsWith("2 tests failed; compiler: GNU 13.2.0 (C, CXX)", row, StringComparison.Ordinal);
    }

    /// <summary>
    /// The developer environment a host set up for the leg travels on the leg's line, read from the
    /// very document the host writes, and is named once on this machine's line.
    /// </summary>
    [Fact]
    public async Task TheDeveloperEnvironmentTheHostSetUp_IsCarried_AndNamedOnce()
    {
        var visualStudio = new DeveloperEnvironmentFact("vs", @"C:\VS", "18.0.1", "14.50.35717", "amd64");

        var written = LedgerReport
            .From([new LegEntry { Leg = "wsl-debug", Verdict = LegVerdict.Passed, DeveloperEnvironment = visualStudio }], durationWarningFactor: 0)
            .ToJson(cancelled: false, unfinished: []);

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            Answer(command, written);

            return HostResults.Finished(command, HarnessExit.Success);
        });

        var entry = await Runner(hosts).RunAsync("build", Leg(), [], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(visualStudio, entry.DeveloperEnvironment);

        var row = LedgerReport.From([entry], durationWarningFactor: 0).Render()[1];

        Assert.Single(System.Text.RegularExpressions.Regex.Matches(row, "developer environment:"));
        Assert.EndsWith("developer environment: vs (Visual Studio 18.0.1, MSVC 14.50.35717, amd64)", row, StringComparison.Ordinal);
    }

    /// <summary>
    /// What a host's leg did with its set-ups travels on the leg's line, read from the very document the host writes -
    /// one it left running among them, the host exiting 21 for it - so this machine's run is incomplete for it too, and
    /// its line names it once.
    /// </summary>
    [Fact]
    public async Task TheSetUpsAHostsLegBroughtUp_AreCarried_OneLeftRunningAmongThem()
    {
        IReadOnlyList<SetUpFact> setUps =
        [
            new("db", SetUpFact.BroughtUp, SetUpFact.BroughtDown),
            new("e2e", SetUpFact.BroughtUp, SetUpFact.Failed, "'./down.sh' exited 3"),
        ];

        var written = LedgerReport
            .From([new LegEntry { Leg = "wsl-debug", Verdict = LegVerdict.Passed, SetUps = setUps }], durationWarningFactor: 0)
            .ToJson(cancelled: false, unfinished: []);

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            Answer(command, written);

            return HostResults.Finished(command, HarnessExit.Incomplete);
        });

        var entry = await Runner(hosts).RunAsync("test", Leg(), [], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, entry.Verdict);
        Assert.Equal(setUps, entry.SetUps);

        var report = LedgerReport.From([entry], durationWarningFactor: 0);

        Assert.Equal(HarnessExit.Incomplete, report.ExitCode);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(report.Render()[1], "set-up 'e2e'"));
    }

    /// <summary>
    /// A leg a host did not admit is not-admitted here, named by the host this machine knows, carrying what held the
    /// host's slots, why it could not read its memory, and where it keeps its record - nothing of it ran there.
    /// </summary>
    [Fact]
    public async Task ALegAHostDidNotAdmit_IsNotAdmittedHere_NamedByThatHost()
    {
        var fact = new AdmissionFact(
            false,
            3600,
            Unmeasured: "the host gave no reading",
            Holders: ["'/srv/other' on local (leg 'other', build, pid 7, run r, since 2026-09-30 16:29:42Z)"],
            Record: "/var/lib/dssharness/admission-x.json");

        var written = LedgerReport
            .From([new LegEntry { Leg = "wsl-debug", Verdict = LegVerdict.NotAdmitted, Detail = "not admitted after 1h00m waiting for one of this machine's 1 heavy-leg slot(s)", Admission = fact }], durationWarningFactor: 0)
            .ToJson(cancelled: false, unfinished: []);

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            Answer(command, written);

            return HostResults.Finished(command, LegExit.NotAdmitted);
        });

        var entry = await Runner(hosts).RunAsync("build", Leg(), [], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.NotAdmitted, entry.Verdict);
        Assert.Equal("wsl Example-Linux: not admitted after 1h00m waiting for one of this machine's 1 heavy-leg slot(s)", entry.Detail);
        Assert.False(entry.Admission!.Admitted);
        Assert.Equal(fact.Holders, entry.Admission.Holders);
        Assert.Equal("the host gave no reading", entry.Admission.Unmeasured);
        Assert.Equal("/var/lib/dssharness/admission-x.json", entry.Admission.Record);
    }

    /// <summary>
    /// A host whose leg failed ends its command on its own failure line, summing up its one leg: this machine says how
    /// the leg ended itself, by the leg's line, so that line is never shown - shown, it was said twice, and read as this
    /// run's closing line - while everything the host said before it is.
    /// </summary>
    [Fact]
    public async Task AFailedLegsHostConclusion_IsLeftToThisMachine_AndNeverShown()
    {
        var harness = new HarnessFactory();
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            command.OnErrorLine?.Invoke("build: wsl-debug: build: cmake --build");
            command.OnErrorLine?.Invoke(FailureLine.For("build", "failed: 1 of 1 leg(s)"));
            Answer(command, Ledger("failed", "build exited 1", 1, 1, null));

            return HostResults.Finished(command, HarnessExit.CommandFailed);
        });

        var entry = await Runner(hosts, harness).RunAsync("build", Leg(), [], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal((LegVerdict.Failed, "build exited 1"), (entry.Verdict, entry.Detail));
        Assert.Contains("build: wsl-debug: build: cmake --build", harness.StandardError.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("failed: 1 of 1 leg(s)", harness.StandardError.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A line shaped as a failure line that the command's own work printed - a run of this tool inside a test suite
    /// prints one - is no conclusion of the host's where the command ended well, and is shown, with everything after
    /// it, in the order it came.
    /// </summary>
    [Fact]
    public async Task AFailureLineTheCommandsOwnWorkPrinted_IsShown_WhereTheCommandEndedWell()
    {
        var harness = new HarnessFactory();
        var inner = FailureLine.For("build", "an inner run's own failure, printed by a step");
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            command.OnErrorLine?.Invoke(inner);
            command.OnErrorLine?.Invoke("the step's output goes on");
            Answer(command, Ledger("passed", string.Empty, 1, 1, null));

            return HostResults.Finished(command, HarnessExit.Success);
        });

        var entry = await Runner(hosts, harness).RunAsync("build", Leg(), [], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, entry.Verdict);
        Assert.Contains(inner + Environment.NewLine + "the step's output goes on", harness.StandardError.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheVerdictTheHostReached_IsTheVerdictThisRunReports()
    {
        // Including the ones a local run could not produce: the host is the only machine that could
        // have seen its own tree move or its own build directory contended.
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            Answer(command, Ledger("inputs-moved", "2 inputs changed", 1, 1, null));

            return HostResults.Finished(command, LegExit.InputsMoved);
        });

        var entry = await Runner(hosts).RunAsync(
            "test", Leg(), [], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.InputsMoved, entry.Verdict);
        Assert.Equal("2 inputs changed", entry.Detail);
    }

    /// <summary>
    /// Why a pass of a leg's tests proved nothing of its tree is said where the tests ran, by the host's own witness of its
    /// build and of what dotnet test ran in each of its shards' processes: it travels on the leg's line as the host wrote
    /// it, with the shards and the count it made there, and is this run's verdict - never a pass here, where nothing of
    /// that host's build can be seen.
    /// </summary>
    [Fact]
    public async Task WhyAHostsTestsProvedNothing_IsCarriedOnTheLegsLine_WithItsShards_AndIsThisRunsVerdict()
    {
        const string detail =
            "its tests passed, and prove nothing of this leg: dotnet test ran nothing of /home/dev/repo/build/T.dll, which the leg's build made "
            + "as a test project: one of its options, or a variable or a response file that only one of the two reads, leaves it out; to run "
            + "fewer tests, filter them, name one --framework, or have the leg build a solution filter or a project that holds no others";
        var shards = new LegShards(3, null, 6, [new(1, 3, 2, 2, 4, "passed"), new(2, 3, 2, 2, 9, "passed"), new(3, 3, 2, 6, 4, "passed")], "94631fb7167375ad");

        var written = LedgerReport
            .From([new LegEntry { Leg = "wsl-debug", Verdict = LegVerdict.Unwitnessed, Detail = detail, TestCount = 10, Shards = shards }], durationWarningFactor: 0)
            .ToJson(cancelled: false, unfinished: []);

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            Answer(command, written);

            return HostResults.Finished(command, LegExit.Unwitnessed);
        });

        var entry = await Runner(hosts).RunAsync("test", Leg(), [], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Unwitnessed, entry.Verdict);
        Assert.Equal(detail, entry.Detail);
        Assert.Equal(10, entry.TestCount);
        Assert.Equal(shards, entry.Shards);
    }

    [Fact]
    public async Task AHostThatNeverSaidHowItFinished_IsNeverReportedAsAFailedLeg()
    {
        // The command may not have run, or run only in part. A red verdict would blame the code for
        // a connection, which is the one thing a leg's verdict must never do.
        var hosts = new ScriptedHostCommands((_, _) => HostResults.Failed(255, "ssh: connection closed"));

        var failure = await Assert.ThrowsAsync<HarnessException>(() => Runner(hosts).RunAsync(
            "test", Leg(), [], cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.HostUnavailable, failure.ExitCode);
        Assert.Contains("never reported how it finished", failure.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A leg on a host ssh never connected to is said as that host not reached, in ssh's words, rather
    /// than as a command that may have run in part: nothing of the leg ran, and nothing there needs looking at.
    /// </summary>
    [Fact]
    public async Task ALegOnAHostSshNeverConnectedTo_IsSaidAsThatHostNotReached()
    {
        var hosts = new ScriptedHostCommands((_, _) => HostResults.Failed(255, "ssh: Could not resolve hostname mac.local: No such host is known.\n"));
        var mac = HostId.Ssh("mac");
        var leg = Leg() with
        {
            Host = Leg().Host with { Host = mac, Session = new HostSession(new HostConnection { Host = mac }, ".dotnet/tools/dssharness") },
        };

        var failure = await Assert.ThrowsAsync<HarnessException>(() => Runner(hosts).RunAsync(
            "test", leg, [], cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.HostUnavailable, failure.ExitCode);
        Assert.Equal("ssh mac: the host could not be reached: ssh said ssh: Could not resolve hostname mac.local: No such host is known.", failure.Message);
    }

    [Fact]
    public async Task AnAnswerWithNoLedger_IsNotReadAsAPass()
    {
        var hosts = new ScriptedHostCommands((_, command) => HostResults.Finished(command, 0));

        var failure = await Assert.ThrowsAsync<HarnessException>(() => Runner(hosts).RunAsync(
            "build", Leg(), [], cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.HostUnavailable, failure.ExitCode);
        Assert.Contains("without a ledger entry", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnAnswerWithNoLedger_NamesTheCodeTheHostExitedWith()
    {
        // The only thing the host did say. A copy with no configuration, a leg that cannot be
        // placed there and a tool that refused before it began all end this way, and without the
        // code every one of them reads as the same shrug about a host that answered fine.
        var hosts = new ScriptedHostCommands((_, command) => HostResults.Finished(command, 11));

        var failure = await Assert.ThrowsAsync<HarnessException>(() => Runner(hosts).RunAsync(
            "build", Leg(), [], cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("exited 11", failure.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A host that refused the whole run - a configuration, a command line or a policy its copy cannot
    /// satisfy - refused this run: the same refusal on this machine stops the run, and read as a host
    /// that could not be reached it became a skipped leg, with its reason and fix left on the host.
    /// </summary>
    [Theory]
    [InlineData(HarnessExit.Refused)]
    [InlineData(HarnessExit.ConfigInvalid)]
    [InlineData(HarnessExit.UsageError)]
    public async Task AHostsRefusalOfTheRun_IsThisRunsRefusal_InTheHostsOwnWords(int code)
    {
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            command.OnErrorLine?.Invoke(FailureLine.For("run", "git does not ignore this action's 'artifacts/'. Nothing has run."));

            return HostResults.Finished(command, code);
        });

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Runner(hosts).RunAsync(
            "run", Leg(), ["corpus"], cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(code, refusal.ExitCode);
        Assert.Equal(
            "wsl Example-Linux refused 'run' for leg 'wsl-debug': git does not ignore this action's 'artifacts/'. Nothing has run.",
            refusal.Message);
    }

    /// <summary>
    /// A host asked to check a leg before this machine admits it is sent the leg's own command, for that leg alone and on
    /// itself, in its copy of the tree, with what has it check and run nothing after the command's own options - and no
    /// --json, for the check keeps no ledger: it is answered by how it finished. One that refused nothing returns.
    /// </summary>
    [Fact]
    public async Task AHostAskedToCheckALeg_IsSentTheLegsOwnCommand_WithWhatHasItRunNothing()
    {
        HostCommand? sent = null;
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            sent = command;

            return HostResults.Finished(command, HarnessExit.Success);
        });

        var leg = Leg() with
        {
            Distributions = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["Ubuntu-24"] = "Example-Linux", ["Alpine"] = null },
        };

        var check = await Runner(hosts).CheckAsync(
            "run", leg, ["corpus", "--input", "sources=a b", "--check-before-admission"], TestContext.Current.CancellationToken);

        var request = Request(sent);

        Assert.Null(check.Poisoned);
        Assert.Empty(check.Restarts.Said);
        Assert.Equal(HostAgentRequestKind.Run, request.Kind);
        Assert.Equal("/home/dev/repo", request.Directory);
        Assert.Null(request.RunId);
        Assert.Equal(
            ["run", "--legs", "wsl-debug", RemoteLegRunner.HereOption, "wsl Example-Linux", "corpus", "--input", "sources=a b", "--check-before-admission"],
            request.Arguments);

        // Told beside its command line what the leg's run there would be: a run line naming a distribution is checked as
        // that run would read it, where the host's copy holds no item to read it from.
        Assert.Equal(new Dictionary<string, string> { ["Ubuntu-24"] = "Example-Linux" }, request.Distributions);
    }

    /// <summary>
    /// What a host's check refused is this run's refusal, in the host's own words and with its code - a value the leg's
    /// input refuses by the host's own values among it - as it was once the leg ran there, only before this machine took
    /// the leg's slot rather than after.
    /// </summary>
    [Theory]
    [InlineData(HarnessExit.Refused)]
    [InlineData(HarnessExit.ConfigInvalid)]
    [InlineData(HarnessExit.UsageError)]
    public async Task AHostsRefusalOfACheck_IsThisRunsRefusal_InTheHostsOwnWords(int code)
    {
        const string Said = "'actions/corpus.yml' declares what its inputs take, and this run's are not that: input 'sources', "
            + "from the runner's .env, holds 43 item(s) parted by ' ', and it takes at most 32. Nothing was run.";

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            command.OnErrorLine?.Invoke(FailureLine.For("run", Said));

            return HostResults.Finished(command, code);
        });

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Runner(hosts).CheckAsync(
            "run", Leg(), ["corpus", "--check-before-admission"], TestContext.Current.CancellationToken));

        Assert.Equal(code, refusal.ExitCode);
        Assert.Equal($"wsl Example-Linux refused 'run' for leg 'wsl-debug': {Said}", refusal.Message);
    }

    /// <summary>
    /// A check a host ended any other way than by passing, refusing or failing as a defect of its own - one it could not
    /// finish - is no verdict about the code and no refusal: the host is unavailable, with the code it ended with and what
    /// it said, and it is asked no more.
    /// </summary>
    [Fact]
    public async Task ACheckAHostEndedAnyOtherWay_IsTheHostUnavailable_NamingTheCodeAndWhatItSaid()
    {
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            command.OnErrorLine?.Invoke(FailureLine.For("run", "something went wrong"));

            return HostResults.Finished(command, HarnessExit.CommandFailed);
        });

        var failure = await Assert.ThrowsAsync<HarnessException>(() => Runner(hosts).CheckAsync(
            "run", Leg(), ["corpus", "--check-before-admission"], TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.HostUnavailable, failure.ExitCode);
        Assert.Equal(
            $"wsl Example-Linux checked 'run' for leg 'wsl-debug' and exited {HarnessExit.CommandFailed}, saying: something went wrong",
            failure.Message);
        Assert.Single(hosts.Calls);
    }

    /// <summary>
    /// A check whose host's DssHarness failed as a defect as it started is asked once more, as a run of the leg is - a
    /// check runs nothing, so every start of one is before anything ran there - and one that then refuses nothing lets the
    /// leg go on to wait for its slot, a warning saying what the first start said, and answers what that start said, which
    /// the leg's line says whatever it then reaches.
    /// </summary>
    [Fact]
    public async Task ACheckWhoseHostsDssHarnessFailedAsItStarted_IsAskedOnceMore_AndOneThatThenPassesRefusesNothing()
    {
        var harness = new HarnessFactory();
        var starts = 0;
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            if (++starts == 1)
            {
                command.OnErrorLine?.Invoke(FailureLine.For("run", CouldNotLoad));
                return HostResults.Finished(command, HarnessExit.InternalError);
            }

            return HostResults.Finished(command, HarnessExit.Success);
        });

        var check = await Runner(hosts, harness).CheckAsync("run", Leg(), ["corpus", "--check-before-admission"], TestContext.Current.CancellationToken);

        Assert.Null(check.Poisoned);
        Assert.Equal([SaidAsItStarted], check.Restarts.Said);
        Assert.Equal(2, hosts.Calls.Count);
        Assert.Contains(
            $"run: WARN - wsl-debug: waits for its check there once more: {SaidAsItStarted}; tries again in 1s",
            harness.StandardError.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A check whose host's DssHarness fails as it starts again is the leg's poisoned line, as the leg's run there would
    /// have ended - the harness failing, never a host that could not be reached - naming the host, the code and what each
    /// start said, so no slot is waited for to learn it again; it is asked no more than once more.
    /// </summary>
    [Fact]
    public async Task ACheckWhoseHostsDssHarnessFailsAsItStartsAgain_IsTheLegsPoisonedLine()
    {
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            command.OnErrorLine?.Invoke(FailureLine.For("run", CouldNotLoad));
            return HostResults.Finished(command, HarnessExit.InternalError);
        });

        var check = await Runner(hosts).CheckAsync("run", Leg(), ["corpus", "--check-before-admission"], TestContext.Current.CancellationToken);
        var poisoned = check.Poisoned;

        Assert.Equal(2, hosts.Calls.Count);
        Assert.NotNull(poisoned);
        Assert.Equal(LegVerdict.Poisoned, poisoned.Verdict);
        Assert.Equal(
            "wsl Example-Linux ran 'run' for leg 'wsl-debug', and its DssHarness failed as it started, before anything ran there: "
            + $"it exited 70, saying: {CouldNotLoad}",
            poisoned.Detail);
        Assert.Equal([SaidAsItStarted], poisoned.Retried);
        Assert.Equal([SaidAsItStarted], check.Restarts.Said);
    }

    /// <summary>
    /// A check whose host's DssHarness failed as it started and that then ends any way but passing or failing so again -
    /// refusing the run, with no line, or ending it some other way - says what the first start said in what it raises, as
    /// a run of the leg does: what ended the later start never leaves behind that the host's DssHarness failed the first.
    /// </summary>
    [Theory]
    [InlineData(HarnessExit.UsageError)]
    [InlineData(HarnessExit.CommandFailed)]
    public async Task ACheckStartedOnceMore_ThatThenRefusesOrEndsAnotherWay_SaysWhatTheFirstStartSaid(int code)
    {
        var starts = 0;
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            if (++starts == 1)
            {
                command.OnErrorLine?.Invoke(FailureLine.For("run", CouldNotLoad));
                return HostResults.Finished(command, HarnessExit.InternalError);
            }

            command.OnErrorLine?.Invoke(FailureLine.For("run", "it would not"));
            return HostResults.Finished(command, code);
        });

        var failure = await Assert.ThrowsAsync<HarnessException>(() => Runner(hosts).CheckAsync(
            "run", Leg(), ["corpus", "--check-before-admission"], TestContext.Current.CancellationToken));

        Assert.Equal(code == HarnessExit.UsageError ? code : HarnessExit.HostUnavailable, failure.ExitCode);
        Assert.Equal(
            (code == HarnessExit.UsageError
                ? "wsl Example-Linux refused 'run' for leg 'wsl-debug': it would not"
                : $"wsl Example-Linux checked 'run' for leg 'wsl-debug' and exited {code}, saying: it would not")
            + $" (retried once: {SaidAsItStarted})",
            failure.Message);
    }

    /// <summary>
    /// A set-up the leg left running on the host, where the host's run ended with no line for the leg, is told to this run
    /// as the host's ledger names it, so this run says it too, whatever else it makes of the host's answer.
    /// </summary>
    [Fact]
    public async Task ASetUpALegLeftRunningOnAHost_WithNoLine_IsToldToThisRun()
    {
        IReadOnlyList<SetUpFact>? told = null;
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            Answer(
                command,
                """{"exitCode":13,"summary":"refused","legs":[],"setUpsLeftRunning":[{"leg":"wsl-debug","setUp":"db","up":"joined","inputs":{"profile":"ci"},"detail":"'down' exited 1","remedy":"r"}]}""");
            return HostResults.Finished(command, HarnessExit.Refused);
        });

        await Assert.ThrowsAsync<HarnessException>(() => Runner(hosts).RunAsync(
            "run", Leg(), [], setUpsLeftRunning: facts => told = facts, cancellationToken: TestContext.Current.CancellationToken));

        var fact = Assert.Single(told!);

        Assert.Equal(("db", SetUpFact.Joined, SetUpFact.Failed, "'down' exited 1"), (fact.Name, fact.Up, fact.Down, fact.Detail));
        Assert.Equal("ci", fact.Inputs!["profile"]);
    }

    [Fact]
    public async Task AHostsRefusalThatSaidNothing_StillRefuses_NamingTheCode()
    {
        var hosts = new ScriptedHostCommands((_, command) => HostResults.Finished(command, HarnessExit.Refused));

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Runner(hosts).RunAsync(
            "run", Leg(), [], cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.EndsWith($"it exited {HarnessExit.Refused} and said nothing more", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A host's refusal of the run that came with the leg's line - a sweep whose arms were judged before something there
    /// refused the run - is this run's refusal too: the line is carried, with every arm on it, and ends the run with the
    /// host's code and words, as the same sweep on this machine does. A run the host ended with any other code ends none.
    /// </summary>
    [Theory]
    [InlineData(HarnessExit.Refused, true)]
    [InlineData(HarnessExit.ConfigInvalid, true)]
    [InlineData(HarnessExit.UsageError, true)]
    [InlineData(HarnessExit.Incomplete, false)]
    [InlineData(1, false)]
    [InlineData(HarnessExit.CommandFailed, false)]
    public async Task AHostsRefusalWithTheLegsLine_CarriesTheLine_AndEndsThisRunAsTheHostsDid(int code, bool refuses)
    {
        const string Said = "The mutation worker's claim file '/home/dev/repo/.m/357e24cw-2.claim.json' could not be written.";

        var written = LedgerReport
            .From(
                [
                    new LegEntry
                    {
                        Leg = "wsl-debug",
                        Verdict = LegVerdict.Stopped,
                        Detail = "2 arm(s): 1 passed, 1 stopped",
                        Arms =
                        [
                            new ArmEntry { Arm = "charge-bound", Verdict = LegVerdict.Passed, Worker = 1 },
                            new ArmEntry { Arm = "floor", Verdict = LegVerdict.Stopped, Detail = "the sweep was stopped before a worker drove it" },
                        ],
                    },
                ],
                durationWarningFactor: 0)
            .ToJson(code, Said);

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            command.OnErrorLine?.Invoke(FailureLine.For(MutationService.CommandName, Said));
            Answer(command, written);

            return HostResults.Finished(command, code);
        });

        var entry = await Runner(hosts).RunAsync(MutationService.CommandName, Leg(), [], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal((LegVerdict.Stopped, "2 arm(s): 1 passed, 1 stopped"), (entry.Verdict, entry.Detail));
        Assert.Equal([("charge-bound", LegVerdict.Passed), ("floor", LegVerdict.Stopped)], entry.Arms.Select(arm => (arm.Arm, arm.Verdict)));
        Assert.Equal(refuses ? code : null, entry.EndsTheRun?.ExitCode);
        Assert.Equal(
            refuses ? $"wsl Example-Linux refused '{MutationService.CommandName}' for leg 'wsl-debug': {Said}" : null,
            entry.EndsTheRun?.Message);
    }

    /// <summary>
    /// A leg its host could not run for a lock held there is that leg's verdict, though the code the host ends with is
    /// a refusal's: the host reported on its legs as any run does, nothing ended its run, and nothing ends this one.
    /// </summary>
    [Fact]
    public async Task AHostsLegRefusedForALock_IsThatLegsVerdict_AndEndsNoRun()
    {
        const string Why = "a sweep still running holds its mutation workers: pid 4242, run 20261007-101500-abcd";

        var report = LedgerReport.From([new LegEntry { Leg = "wsl-debug", Verdict = LegVerdict.RefusedLocked, Detail = Why }], durationWarningFactor: 0);
        var code = report.ExitCodeGiven(cancelled: false, unfinished: []);

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            command.OnErrorLine?.Invoke(FailureLine.For(CleanService.CommandName, report.Summarize(cancelled: false, unfinished: [])));
            Answer(command, report.ToJson(cancelled: false, unfinished: []));

            return HostResults.Finished(command, code);
        });

        var entry = await Runner(hosts).RunAsync(CleanService.CommandName, Leg(), [], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.Refused, code);
        Assert.Equal((LegVerdict.RefusedLocked, "wsl Example-Linux: " + Why), (entry.Verdict, entry.Detail));
        Assert.Null(entry.EndsTheRun);
    }

    /// <summary>
    /// Any other end without a ledger is still no verdict about the code, and now says what the host
    /// said about it rather than only the code it exited with.
    /// </summary>
    [Fact]
    public async Task AnAnswerWithNoLedger_QuotesWhatTheHostSaid()
    {
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            command.OnErrorLine?.Invoke(FailureLine.For("build", "no selected leg can run"));

            return HostResults.Finished(command, 1);
        });

        var failure = await Assert.ThrowsAsync<HarnessException>(() => Runner(hosts).RunAsync(
            "build", Leg(), [], cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.HostUnavailable, failure.ExitCode);
        Assert.EndsWith("exited 1 without a ledger entry for it, saying: no selected leg can run", failure.Message, StringComparison.Ordinal);
    }

    /// <summary>What a host's DssHarness says as it fails to start: a defect, read by the one table every defect is read by.</summary>
    private const string CouldNotLoad = "Unexpected FileNotFoundException: Could not load file or assembly 'System.Runtime.Intrinsics'.";

    /// <summary>What the leg's line and the warning before the next start say of a start whose DssHarness failed so.</summary>
    private const string SaidAsItStarted = $"wsl Example-Linux's DssHarness exited 70 as it started, before anything ran there, saying: {CouldNotLoad}";

    /// <summary>
    /// A host whose own DssHarness failed as a defect before anything ran there - exit 70, no run named, no note, no
    /// ledger - is started once more, which is safe since nothing ran: a consumer's WSL leg met one that could not load an
    /// assembly of the runtime's own, once, as the runtime or the tool there was replaced while it started, and the next
    /// run was fine. The start that then answers is the leg's line, and that line says what the first start said, so a
    /// failure the second did not meet is never hidden; so does a warning as the leg is started again.
    /// </summary>
    [Fact]
    public async Task AHostWhoseDssHarnessFailedAsItStarted_IsStartedOnceMore_AndTheLegsLineSaysSo()
    {
        var harness = new HarnessFactory();
        var starts = 0;
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            if (++starts == 1)
            {
                command.OnErrorLine?.Invoke(FailureLine.For("build", CouldNotLoad));
                return HostResults.Finished(command, HarnessExit.InternalError);
            }

            Answer(command, Ledger("passed", "412 tests", 2.5, 2.1, 412));
            return HostResults.Finished(command, HarnessExit.Success);
        });

        var entry = await Runner(hosts, harness).RunAsync("build", Leg(), [], cancellationToken: TestContext.Current.CancellationToken);

        const string Said = $"wsl Example-Linux's DssHarness exited 70 as it started, before anything ran there, saying: {CouldNotLoad}";

        Assert.Equal(2, hosts.Calls.Count);
        Assert.Equal((LegVerdict.Passed, "412 tests"), (entry.Verdict, entry.Detail));
        Assert.Equal([Said], entry.Retried);
        Assert.Contains($"build: WARN - wsl-debug: waits for its start there once more: {Said}; tries again in 1s", harness.StandardError.ToString(), StringComparison.Ordinal);

        // On the leg's line, beside what it reached, and in the ledger's data.
        var report = LedgerReport.From([entry], durationWarningFactor: 0);

        Assert.EndsWith($"412 tests; retried once: {Said}", report.Render()[1], StringComparison.Ordinal);

        using var document = System.Text.Json.JsonDocument.Parse(report.ToJson(cancelled: false, unfinished: []));

        Assert.Equal([Said], document.RootElement.GetProperty("legs")[0].GetProperty("retried").EnumerateArray().Select(said => said.GetString()));
    }

    /// <summary>
    /// A host whose DssHarness fails as it starts of one cause, then of another, is started once more for each - a runtime
    /// replaced while it started, then a tool - and one that fails of a cause already met stops there, poisoned: the same
    /// cause twice is the harness failing, which a further start only meets a third time. Each pause before a start once
    /// more is said as it begins, and the leg's line says what each failed start said. Started once at most, a host whose
    /// second start met a second cause was poisoned with it, though a third start would have run the leg.
    /// </summary>
    [Fact]
    public async Task TwoDifferentCauses_RestartTwice_TheSameCauseTwiceStops()
    {
        const string NoTool = "Unexpected FileNotFoundException: Could not find file '/home/dev/.dotnet/tools/dssharness.dll'.";
        string[] causes = [CouldNotLoad, NoTool, NoTool];

        var harness = new HarnessFactory();
        var clock = new TimerClock();
        var starts = 0;
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            command.OnErrorLine?.Invoke(FailureLine.For("build", causes[Math.Min(starts++, causes.Length - 1)]));
            return HostResults.Finished(command, HarnessExit.InternalError);
        });

        var running = new RemoteLegRunner(hosts, harness.Output, harness.FileSystem, clock)
            .RunAsync("build", Leg(), [], cancellationToken: TestContext.Current.CancellationToken);

        // The first pause, of a second, then the second, doubled: each before a start for a cause not met before.
        foreach (var pause in new[] { TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2) })
        {
            await clock.WaitingAsync().WaitAsync(ClockDrive.Within, TestContext.Current.CancellationToken);
            clock.Advance(pause);
        }

        var entry = await running.WaitAsync(ClockDrive.Within, TestContext.Current.CancellationToken);
        const string SaidOfNoTool = $"wsl Example-Linux's DssHarness exited 70 as it started, before anything ran there, saying: {NoTool}";

        Assert.Equal(3, hosts.Calls.Count);
        Assert.Equal(LegVerdict.Poisoned, entry.Verdict);
        Assert.Equal(
            "wsl Example-Linux ran 'build' for leg 'wsl-debug', and its DssHarness failed as it started, before anything ran there: "
            + $"it exited 70, saying: {NoTool}",
            entry.Detail);
        Assert.Equal([SaidAsItStarted, SaidOfNoTool], entry.Retried);

        var warned = harness.StandardError.ToString();

        Assert.Contains($"build: WARN - wsl-debug: waits for its start there once more: {SaidAsItStarted}; tries again in 1s", warned, StringComparison.Ordinal);
        Assert.Contains($"build: WARN - wsl-debug: has waited 1s for its start there once more: {SaidOfNoTool}; tries again in 2s", warned, StringComparison.Ordinal);
    }

    /// <summary>
    /// A host whose DssHarness fails the same way again is the harness failing, which is what poisoned means: never a host
    /// that could not be reached, which a gate accepting an incomplete run passes. Its line names the host, the code and
    /// what the host said, and says the leg was started once more; it is started no more than that.
    /// </summary>
    [Fact]
    public async Task AHostWhoseDssHarnessFailsAsItStartsAgain_IsPoisoned_NamingTheHostTheCodeAndWhatItSaid()
    {
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            command.OnErrorLine?.Invoke(FailureLine.For("build", CouldNotLoad));
            return HostResults.Finished(command, HarnessExit.InternalError);
        });

        var entry = await Runner(hosts).RunAsync("build", Leg(), [], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(2, hosts.Calls.Count);
        Assert.Equal(LegVerdict.Poisoned, entry.Verdict);
        Assert.Equal(
            "wsl Example-Linux ran 'build' for leg 'wsl-debug', and its DssHarness failed as it started, before anything ran there: "
            + $"it exited 70, saying: {CouldNotLoad}",
            entry.Detail);
        Assert.Equal([$"wsl Example-Linux's DssHarness exited 70 as it started, before anything ran there, saying: {CouldNotLoad}"], entry.Retried);
    }

    /// <summary>
    /// A host whose DssHarness failed as a defect once anything had run there - its run named, a note of its work written,
    /// or a ledger naming its run - is never started again, which would run that work twice: the leg is poisoned, saying
    /// its work had begun. One that wrote the leg's line is that line, whatever code it ended with.
    /// </summary>
    [Theory]
    [InlineData("run")]
    [InlineData("note")]
    [InlineData("ledger")]
    [InlineData("line")]
    public async Task AHostWhoseDssHarnessFailedOnceAnythingRan_IsNeverStartedAgain(string said)
    {
        const string HostRun = "20261118-101500-abcd1234";

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            switch (said)
            {
                case "run":
                    command.OnErrorLine?.Invoke($"build: run {HostRun}");
                    break;

                case "note":
                    command.OnErrorLine?.Invoke(HostAgentProtocol.NoteLine(Request(command).Nonce!, NoteSink.TableKind, last: true, Convert.ToBase64String("a table"u8)));
                    break;

                case "ledger":
                    Answer(command, $$"""{"runId": "{{HostRun}}", "legs": []}""");
                    break;

                default:
                    Answer(command, Ledger("poisoned", "IOException: the disk went away", 1, 1, null));
                    break;
            }

            command.OnErrorLine?.Invoke(FailureLine.For("build", CouldNotLoad));
            return HostResults.Finished(command, HarnessExit.InternalError);
        });

        var entry = await Runner(hosts).RunAsync("build", Leg(), [], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Single(hosts.Calls);
        Assert.Empty(entry.Retried);
        Assert.Equal(LegVerdict.Poisoned, entry.Verdict);
        Assert.Equal(
            said == "line"
                ? "IOException: the disk went away"
                : "wsl Example-Linux ran 'build' for leg 'wsl-debug', and its DssHarness failed once its work there had begun: "
                    + $"it exited 70 without a ledger entry for it, saying: {CouldNotLoad}",
            entry.Detail);
    }

    /// <summary>
    /// A host that ended with no line for the leg and any code but a refusal of the run or a defect of its own is what it
    /// was: no verdict about the code, said as a host that said nothing about the leg, and never started again.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(HarnessExit.NotInitialized)]
    [InlineData(HarnessExit.HostUnavailable)]
    [InlineData(HarnessExit.CommandFailed)]
    public async Task AHostEndingWithNoLineAndNoDefect_IsNeverStartedAgain(int code)
    {
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            command.OnErrorLine?.Invoke(FailureLine.For("build", "it could not"));
            return HostResults.Finished(command, code);
        });

        var failure = await Assert.ThrowsAsync<HarnessException>(() => Runner(hosts).RunAsync(
            "build", Leg(), [], cancellationToken: TestContext.Current.CancellationToken));

        Assert.Single(hosts.Calls);
        Assert.Equal(HarnessExit.HostUnavailable, failure.ExitCode);
        Assert.Equal($"wsl Example-Linux ran 'build' for leg 'wsl-debug' and exited {code} without a ledger entry for it, saying: it could not", failure.Message);
    }

    /// <summary>
    /// A host started once more that then could not be reached is a host not reached, as it would have been the first
    /// time - and what its DssHarness said as it failed the first is said with it, not left behind.
    /// </summary>
    [Fact]
    public async Task AHostStartedOnceMore_ThatIsThenNotReached_StillSaysWhatTheFirstStartSaid()
    {
        var starts = 0;
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            if (++starts == 1)
            {
                command.OnErrorLine?.Invoke(FailureLine.For("build", CouldNotLoad));
                return HostResults.Finished(command, HarnessExit.InternalError);
            }

            return HostResults.Failed(255, "ssh: connection closed");
        });

        var failure = await Assert.ThrowsAsync<HarnessException>(() => Runner(hosts).RunAsync(
            "build", Leg(), [], cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.HostUnavailable, failure.ExitCode);
        Assert.EndsWith(
            $"(retried once: wsl Example-Linux's DssHarness exited 70 as it started, before anything ran there, saying: {CouldNotLoad})",
            failure.Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A host started once more whose second start then ends with no line for the leg - refusing the run, or with a code
    /// that is neither a refusal nor a defect, which leaves the leg skipped - says what the first start said in what it
    /// raises, as one not reached does: a leg whose host's DssHarness failed is never read as a refusal or a skip alone.
    /// </summary>
    [Theory]
    [InlineData(HarnessExit.UsageError)]
    [InlineData(HarnessExit.HostUnavailable)]
    public async Task AHostStartedOnceMore_WhoseSecondStartEndsWithNoLine_StillSaysWhatTheFirstStartSaid(int code)
    {
        var starts = 0;
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            if (++starts == 1)
            {
                command.OnErrorLine?.Invoke(FailureLine.For("build", CouldNotLoad));
                return HostResults.Finished(command, HarnessExit.InternalError);
            }

            command.OnErrorLine?.Invoke(FailureLine.For("build", "it could not"));
            return HostResults.Finished(command, code);
        });

        var failure = await Assert.ThrowsAsync<HarnessException>(() => Runner(hosts).RunAsync(
            "build", Leg(), [], cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(2, hosts.Calls.Count);
        Assert.Equal(code, failure.ExitCode);
        Assert.Equal(
            (code == HarnessExit.UsageError
                ? "wsl Example-Linux refused 'build' for leg 'wsl-debug': it could not"
                : $"wsl Example-Linux ran 'build' for leg 'wsl-debug' and exited {code} without a ledger entry for it, saying: it could not")
            + $" (retried once: {SaidAsItStarted})",
            failure.Message);
    }

    /// <summary>
    /// What earlier starts of the leg's work there said as they failed - its check's before this machine took its slot -
    /// is said before what this command's own starts said, on the leg's line and in what ends it with none; and it costs
    /// this command none of its own starts once more.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatEarlierStartsOfALegsWorkSaid_IsSaidFirst_OnItsLineAndInWhatEndsItWithNone(bool answers)
    {
        const string Checked = "wsl Example-Linux's DssHarness exited 70 as it started, before anything ran there, saying: the check's own";
        var starts = 0;
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            if (++starts == 1)
            {
                command.OnErrorLine?.Invoke(FailureLine.For("build", CouldNotLoad));
                return HostResults.Finished(command, HarnessExit.InternalError);
            }

            if (!answers)
            {
                return HostResults.Failed(255, "ssh: connection closed");
            }

            Answer(command, Ledger("passed", "412 tests", 2.5, 2.1, 412));
            return HostResults.Finished(command, HarnessExit.Success);
        });

        var earlier = HostRestarts.None.Then(Checked);
        var running = Runner(hosts).RunAsync("build", Leg(), [], earlier: earlier, cancellationToken: TestContext.Current.CancellationToken);

        if (answers)
        {
            var entry = await running;

            Assert.Equal(2, hosts.Calls.Count);
            Assert.Equal((LegVerdict.Passed, "412 tests"), (entry.Verdict, entry.Detail));
            Assert.Equal([Checked, SaidAsItStarted], entry.Retried);
            return;
        }

        var failure = await Assert.ThrowsAsync<HarnessException>(() => running);

        Assert.Equal(HarnessExit.HostUnavailable, failure.ExitCode);
        Assert.EndsWith($"(retried 2 times: {Checked}; {SaidAsItStarted})", failure.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A refusal runs over several lines - one for each program an action may not start - and the
    /// whole of it travels, from the failure line to the end, rather than the first line alone; said by this machine's
    /// refusal, none of it is shown as the host said it, while what the host said before it is.
    /// </summary>
    [Fact]
    public async Task AHostsRefusalOverSeveralLines_TravelsWhole()
    {
        const string First = "  - line 4: 'gcc' is not declared under 'tools' and is not a path inside the repository (declared: 'dotnet').";
        const string Second = "  - line 5: 'ninja' is not declared under 'tools' and is not a path inside the repository (declared: 'dotnet').";

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            command.OnErrorLine?.Invoke("run: corpus: resolving the action");
            command.OnErrorLine?.Invoke(FailureLine.For("run", "'actions/corpus/corpus.yml' names 2 program(s) that may not run:"));
            command.OnErrorLine?.Invoke(First);
            command.OnErrorLine?.Invoke(Second);

            return HostResults.Finished(command, HarnessExit.Refused);
        });

        var harness = new HarnessFactory();
        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Runner(hosts, harness).RunAsync(
            "run", Leg(), ["corpus"], cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(
            "wsl Example-Linux refused 'run' for leg 'wsl-debug': 'actions/corpus/corpus.yml' names 2 program(s) that may not run:"
            + Environment.NewLine + First
            + Environment.NewLine + Second,
            refusal.Message);

        var shown = harness.StandardError.ToString();
        Assert.Contains("run: corpus: resolving the action", shown, StringComparison.Ordinal);
        Assert.DoesNotContain("may not run", shown, StringComparison.Ordinal);
        Assert.DoesNotContain(First, shown, StringComparison.Ordinal);
    }

    /// <summary>
    /// What a host's command prints is relayed as it comes, and only its end is kept, while its ledger arrives whole. A
    /// failure line is held with every line after it, however many - a million, a run's whole output under --verbose -
    /// on a file of the command's own rather than in memory, until the command ends: where it ended badly that is how it
    /// ended, said whole in this machine's refusal and never shown as the host said it; where it ended well, every line is
    /// shown then, in order. Held to two hundred lines, a refusal followed by more was shown and its words lost, the run
    /// said to have refused saying nothing more.
    /// </summary>
    [Theory]
    [InlineData(HarnessExit.Refused)]
    [InlineData(HarnessExit.Success)]
    public async Task AMillionLinesAfterTheFailureLine_AreHeldByReference(int code)
    {
        const int Lines = 1_000_000;
        var harness = new HarnessFactory();
        var failureLine = FailureLine.For("run", "'actions/corpus/corpus.yml' names a million programs that may not run:");
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            command.OnErrorLine?.Invoke("run: corpus: resolving the action");
            command.OnErrorLine?.Invoke(failureLine);

            for (var line = 0; line < Lines; line++)
            {
                command.OnErrorLine?.Invoke(line.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            if (code == HarnessExit.Success)
            {
                Answer(command, Ledger("passed", "412 tests", 2.5, 2.1, 412));
            }

            return HostResults.Finished(command, code);
        });

        var following = new System.Text.StringBuilder();

        for (var line = 0; line < Lines; line++)
        {
            following.Append(Environment.NewLine).Append(line.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        var running = Runner(hosts, harness).RunAsync("run", Leg(), ["corpus"], cancellationToken: TestContext.Current.CancellationToken);
        var shown = harness.StandardError;

        if (code == HarnessExit.Success)
        {
            Assert.Equal(LegVerdict.Passed, (await running).Verdict);
            Assert.Contains(failureLine + following, shown.ToString(), StringComparison.Ordinal);
        }
        else
        {
            var refusal = await Assert.ThrowsAsync<HarnessException>(() => running);

            Assert.True(
                refusal.Message == "wsl Example-Linux refused 'run' for leg 'wsl-debug': 'actions/corpus/corpus.yml' names a million programs that may not run:" + following,
                "the refusal says the host's failure whole, every line after it among it");
            Assert.Contains("run: corpus: resolving the action", shown.ToString(), StringComparison.Ordinal);
            Assert.DoesNotContain("may not run", shown.ToString(), StringComparison.Ordinal);
        }

        var (_, command) = Assert.Single(hosts.Calls);
        Assert.Equal((StreamKept.Whole, StreamKept.Tail), (command.OutputKept, command.ErrorKept));
    }

    /// <summary>
    /// A failure line the command's own output carried - a run of this tool inside a test suite
    /// prints one - is not the command's failure: the last one is, with what follows it. The earlier one is shown, with
    /// what followed it, and the command's own is not.
    /// </summary>
    [Fact]
    public async Task TheLastFailureLine_IsTheCommandsOwn()
    {
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            command.OnErrorLine?.Invoke(FailureLine.For("run", "an inner run's own failure, printed by a step"));
            command.OnErrorLine?.Invoke("the step's output goes on");
            command.OnErrorLine?.Invoke(FailureLine.For("run", "git does not ignore this action's 'artifacts/'. Nothing has run."));

            return HostResults.Finished(command, HarnessExit.Refused);
        });

        var harness = new HarnessFactory();
        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Runner(hosts, harness).RunAsync(
            "run", Leg(), ["corpus"], cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(
            "wsl Example-Linux refused 'run' for leg 'wsl-debug': git does not ignore this action's 'artifacts/'. Nothing has run.",
            refusal.Message);

        var shown = harness.StandardError.ToString();
        Assert.Contains(
            FailureLine.For("run", "an inner run's own failure, printed by a step") + Environment.NewLine + "the step's output goes on",
            shown,
            StringComparison.Ordinal);
        Assert.DoesNotContain("Nothing has run.", shown, StringComparison.Ordinal);
    }

    /// <summary>
    /// The host's agent fails under its own name when it could not start the command at all, and
    /// what it said travels as the command's own failure would.
    /// </summary>
    [Fact]
    public async Task AFailureTheHostsAgentReported_IsQuoted()
    {
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            command.OnErrorLine?.Invoke(FailureLine.For(HostAgentProtocol.CommandName, "the directory '/home/dev/repo' does not exist"));

            return HostResults.Finished(command, HarnessExit.HostUnavailable);
        });

        var failure = await Assert.ThrowsAsync<HarnessException>(() => Runner(hosts).RunAsync(
            "build", Leg(), [], cancellationToken: TestContext.Current.CancellationToken));

        Assert.EndsWith("saying: the directory '/home/dev/repo' does not exist", failure.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Why a host did not run a leg is that host's reason, named by the host this machine knows: the
    /// host places the leg on itself, and has no name for itself but "this machine".
    /// </summary>
    [Fact]
    public async Task WhyAHostDidNotRunALeg_IsNamedByTheHostThisMachineKnows()
    {
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            Answer(command, Ledger("skipped-tool-missing", "'cmake' is not installed there", 0, 0, tests: null));

            return HostResults.Finished(command, HarnessExit.Incomplete);
        });

        var entry = await Runner(hosts).RunAsync("test", Leg(), [], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.SkippedToolMissing, entry.Verdict);
        Assert.Equal("wsl Example-Linux: 'cmake' is not installed there", entry.Detail);

        // A host that gave no reason is not given an empty one after its name.
        var silent = new ScriptedHostCommands((_, command) =>
        {
            Answer(command, Ledger("skipped-unavailable", string.Empty, 0, 0, tests: null));

            return HostResults.Finished(command, HarnessExit.Incomplete);
        });

        var unexplained = await Runner(silent).RunAsync("test", Leg(), [], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(string.Empty, unexplained.Detail);
    }

    [Fact]
    public async Task ProgressPrecedingTheLedger_IsNotReadAsPartOfIt()
    {
        // The host writes its progress to standard error under --json, so this end parses the whole
        // of standard output. Measured: a leg whose detail held a brace was reported as a host that
        // could not be reached, turning a real verdict into a connection failure.
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            Answer(command, Ledger("failed", "error: expected '}' before 'x'", 1.5, 1.0, tests: null));

            return HostResults.Finished(command, HarnessExit.CommandFailed);
        });

        var entry = await Runner(hosts).RunAsync(
            "test", Leg(), [], cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Failed, entry.Verdict);
        Assert.Contains("expected '}'", entry.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AHostThatWasNeverReached_IsRefusedBeforeAnythingIsSent()
    {
        var hosts = new ScriptedHostCommands((_, _) =>
            throw new InvalidOperationException("Nothing should have been sent."));

        var unreachable = Leg() with
        {
            Host = new HostReport { Host = HostId.Wsl("Example-Linux"), Reason = "it did not answer" },
        };

        var failure = await Assert.ThrowsAsync<HarnessException>(() => Runner(hosts).RunAsync(
            "test", unreachable, [], cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.HostUnavailable, failure.ExitCode);
        Assert.Contains("it did not answer", failure.Message, StringComparison.Ordinal);
    }

    private static RemoteLegRunner Runner(ScriptedHostCommands hosts)
        => Runner(hosts, new HarnessFactory());

    /// <summary>A runner over <paramref name="hosts"/> whose lines <paramref name="harness"/> keeps.</summary>
    private static RemoteLegRunner Runner(ScriptedHostCommands hosts, HarnessFactory harness)
        => new(hosts, harness.Output);

    private static void Answer(HostCommand command, string ledger) => ScriptedHostCommands.Answer(command, ledger);

    private static HostAgentRequest Request(HostCommand? sent)
    {
        Assert.NotNull(sent);

        return System.Text.Json.JsonSerializer.Deserialize<HostAgentRequest>(
            sent.StandardInput.Read(),
            HostAgentProtocol.JsonOptions)!;
    }

    /// <summary>
    /// A leg placed on a host names the tree its sync writes as a reader names it - the host's copy, then the
    /// host - never by the key its sync is shared by, whose parts a NUL joins. A consumer found that NUL in the
    /// progress line of every leg on a host, over ssh as over WSL.
    /// </summary>
    [Theory]
    [InlineData(false, "'/home/dev/repo' on wsl Example-Linux")]
    [InlineData(true, "'/home/dev/repo' on ssh example-mac")]
    public void ALegOnAHost_NamesTheTreeItsSyncWrites_AsAReaderNamesIt(bool overSsh, string tree)
    {
        var leg = Leg();

        if (overSsh)
        {
            var mac = HostId.Ssh("example-mac");

            leg = leg with
            {
                Host = leg.Host with { Host = mac, Session = new HostSession(new HostConnection { Host = mac }, ".dotnet/tools/dssharness") },
                HostSettings = new SshHostConfig { RepositoryPath = "/home/dev/repo" },
            };
        }

        var plan = leg.ToPlan();

        Assert.Equal(tree, plan.Tree);
        Assert.Contains('\0', plan.TreeKey);
    }

    private static PlacedLeg Leg()
    {
        var host = new HostReport
        {
            Host = HostId.Wsl("Example-Linux"),
            Os = "linux",
            Processor = "x86_64",
            Session = new HostSession(
                new HostConnection { Host = HostId.Wsl("Example-Linux"), Distribution = "Example-Linux" },
                ".dotnet/tools/dssharness"),
        };

        return new PlacedLeg(
            "wsl-debug",
            new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug" },
            host,
            Project: null,
            new DssHarness.Core.Build.VariantKey("x86_64", "gcc", "debug", null),
            TreeRoot: @"C:\src\repo",
            HostTreeRoot: "/home/dev/repo",
            "/home/dev/repo/build/x86_64-gcc-debug",
            new WslHostConfig { RepositoryPath = "/home/dev/repo" },
            Emulated: false);
    }

    private static string Ledger(string verdict, string detail, double duration, double command, int? tests)
        => $$"""
            {
              "verdict": "{{verdict}}",
              "exitCode": 0,
              "passed": true,
              "legs": [
                {
                  "leg": "wsl-debug",
                  "verdict": "{{verdict}}",
                  "failure": false,
                  "durationSeconds": {{duration}},
                  "commandSeconds": {{command}},
                  "overheadSeconds": 0,
                  "detail": "{{detail}}",
                  "timingsSuspect": false,
                  "timingNotes": [],
                  "testCount": {{(tests?.ToString() ?? "null")}}
                }
              ]
            }
            """;
}
