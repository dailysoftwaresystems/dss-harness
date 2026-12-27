using System.Text.Json;
using NSubstitute;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// A host that sleeps is held awake between commands, until a command's own keepAwake takes over: each command, finishing with it,
/// leaves it a hold, which the host runs on its own once the connection has ended, and which the next command's
/// own keepAwake ends there.
/// </summary>
public sealed class HoldAwakeTests
{
    private static readonly string[] Caffeinate = ["caffeinate", "-dimsu", "-w", "{pid}"];

    /// <summary>
    /// What the end of a hold's command could not reach or end is said under the command leaving the hold, naming the
    /// host, once (<see cref="UnreachedSaying"/>).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatTheEndOfAHoldCouldNotReachOrEnd_IsSaidNamingTheHost(bool stopped)
    {
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            var request = JsonSerializer.Deserialize<HostAgentRequest>(command.StandardInput.Read(), HostAgentProtocol.JsonOptions)!;

            command.OnErrorLine?.Invoke(HostAgentProtocol.CompletionLine(request.Nonce!, HarnessExit.Success));
            return HostResults.Ok(string.Empty);
        });
        var error = new StringWriter();

        var (said, _) = await UnreachedSaid.ByAsync(
            () => error.ToString(),
            stopped,
            (stop, token) =>
            {
                var registry = new HoldAwakeRegistry(new UnreachingHostCommands(hosts, stop), new ConsoleHarnessOutput(new StringWriter(), error, verbose: false));

                registry.Reached(Reached(HostId.Ssh("mac"), hold: 600));
                return registry.LeaveHoldsAsync("test", token);
            });

        Assert.Equal([UnreachedSaid.Warned("test", "ssh mac: the hold")], said);
    }

    /// <summary>A hold is read back as written; one that is not there, or cannot be read, is no hold; ending one removes it.</summary>
    [Fact]
    public void AHold_IsReadBackAsWritten_AndEndingItRemovesIt()
    {
        using var temp = new TempDirectory();
        var store = Store(temp);
        var state = State("abc", TimeSpan.FromMinutes(10));

        Assert.Null(store.Read());
        store.End();

        store.Write(state);

        var read = store.Read()!;
        Assert.Equal(state.Generation, read.Generation);
        Assert.Equal(state.Until, read.Until);
        Assert.Equal(Caffeinate, read.KeepAwake);
        Assert.Equal("mac", read.Environment["RH_HOST"]);

        store.End();
        Assert.Null(store.Read());

        File.WriteAllText(store.Location, "not a hold");
        Assert.Null(store.Read());
    }

    /// <summary>
    /// A command that starts its own keepAwake ends the hold standing on the machine: a hold exists between
    /// commands, until a command's own takes over. One that holds nothing leaves it standing, and so does the hold's own.
    /// </summary>
    [Fact]
    public async Task AKeepAwakeStarting_EndsTheHold_AndOneThatHoldsNothingLeavesIt()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var store = Store(temp);
        var keepAwake = new KeepAwake(new HeldProcesses(), factory.Output, store);
        var host = new LocalHostConfig { KeepAwake = [.. Caffeinate] };

        store.Write(State("abc", TimeSpan.FromMinutes(10)));

        await using (keepAwake.Hold("test", "mac", new LocalHostConfig(), [], TestContext.Current.CancellationToken))
        {
            Assert.NotNull(store.Read());
        }

        await using (keepAwake.Hold("host-hold", "between commands", host, [], TestContext.Current.CancellationToken, endsHold: false))
        {
            Assert.NotNull(store.Read());
        }

        await using (keepAwake.Hold("test", "mac", host, [], TestContext.Current.CancellationToken))
        {
            Assert.Null(store.Read());
        }
    }

    /// <summary>
    /// Asked for a hold, a host makes it the hold that stands - for the seconds asked, with the command, the
    /// environment and the directories it was sent - starts the process that holds it, detached, lets go of it at once,
    /// reading nothing of it, and answers at once that it has.
    /// </summary>
    [Fact]
    public async Task AHoldRequest_IsMadeTheHoldThatStands_AndItsProcessStarted()
    {
        using var temp = new TempDirectory();
        var store = Store(temp);
        var launcher = new RecordingLauncher();
        using var error = new StringWriter();
        var before = DateTimeOffset.UtcNow;

        var exitCode = await Agent(store, launcher).ServeAsync(
            new StringReader(HoldRequest(seconds: 600)),
            new StringWriter(),
            error,
            (_, _, _, _) => throw new InvalidOperationException("A hold runs no command."),
            TestContext.Current.CancellationToken);

        var state = store.Read()!;

        Assert.Equal(HarnessExit.Success, exitCode);
        Assert.Contains(HostAgentProtocol.CompletionLine(Nonce, HarnessExit.Success), error.ToString(), StringComparison.Ordinal);
        Assert.Equal(Caffeinate, state.KeepAwake);
        Assert.Equal("mac", state.Environment["RH_HOST"]);
        Assert.Equal(["/opt/homebrew/bin"], state.ProgramDirectories);
        Assert.InRange(state.Until, before.AddSeconds(600), DateTimeOffset.UtcNow.AddSeconds(600));
        Assert.Equal([HoldAwakeService.CommandName, state.Generation], Assert.Single(launcher.Started));
        Assert.Equal(1, launcher.LetGo);
    }

    /// <summary>
    /// A hold for less than no time is refused, and nothing is started; one whose process would not start is
    /// refused, and leaves no hold standing for a process that never ran.
    /// </summary>
    [Fact]
    public async Task AHoldThatCannotBeKept_IsRefused_AndLeavesNoHoldStanding()
    {
        using var temp = new TempDirectory();
        var store = Store(temp);
        var launcher = new RecordingLauncher();

        var empty = await Agent(store, launcher).ServeAsync(
            new StringReader(HoldRequest(seconds: -1)), new StringWriter(), new StringWriter(), (_, _, _, _) => Task.FromResult(0), TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.UsageError, empty);
        Assert.Empty(launcher.Started);
        Assert.Null(store.Read());

        var failing = new RecordingLauncher { Raises = new ProgramStartException("dssharness", "'dssharness' could not be started: gone") };
        using var error = new StringWriter();

        var unstarted = await Agent(store, failing).ServeAsync(
            new StringReader(HoldRequest(seconds: 600)), new StringWriter(), error, (_, _, _, _) => Task.FromResult(0), TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.HostUnavailable, unstarted);
        Assert.Contains("this host could not be held awake: 'dssharness' could not be started: gone", error.ToString(), StringComparison.Ordinal);
        Assert.Null(store.Read());
    }

    /// <summary>
    /// A hold of no seconds ends the hold that stands, and starts nothing: how a host whose DssHarness is to be
    /// updated is rid of a hold, which would otherwise keep the update off until its seconds ran out.
    /// </summary>
    [Fact]
    public async Task AHoldOfNoSeconds_EndsTheHoldThatStands_AndStartsNothing()
    {
        using var temp = new TempDirectory();
        var store = Store(temp);
        var launcher = new RecordingLauncher();

        await Agent(store, launcher).ServeAsync(
            new StringReader(HoldRequest(seconds: 600)), new StringWriter(), new StringWriter(), (_, _, _, _) => Task.FromResult(0), TestContext.Current.CancellationToken);
        Assert.NotNull(store.Read());

        var ended = await Agent(store, launcher).ServeAsync(
            new StringReader(HoldRequest(seconds: 0)), new StringWriter(), new StringWriter(), (_, _, _, _) => Task.FromResult(0), TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.Success, ended);
        Assert.Null(store.Read());
        Assert.Single(launcher.Started);
    }

    /// <summary>
    /// The hold's process holds the machine with its keepAwake, filled in with itself, for as long as its hold
    /// stands, and stops once it does not: ended by a command's own keepAwake, or replaced by a newer hold. A
    /// process started for a hold that no longer stands holds nothing.
    /// </summary>
    [Theory]
    [InlineData("ended")]
    [InlineData("replaced")]
    public async Task TheHoldsProcess_HoldsTheMachine_UntilItsHoldNoLongerStands(string how)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var store = Store(temp);
        var processes = new HeldProcesses();
        var service = new HoldAwakeService(store, new KeepAwake(processes, factory.Output, store), TimeProvider.System, TimeSpan.FromMilliseconds(20));

        store.Write(State("abc", TimeSpan.FromMinutes(10)));
        // A process started for a hold that no longer stands - a newer one replaced it before it began - ends at once.
        await service.RunAsync("other", TestContext.Current.CancellationToken).WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken);
        Assert.Empty(processes.Started);

        var holding = service.RunAsync("abc", TestContext.Current.CancellationToken);
        await Until(() => processes.Started.Count == 1);

        var (request, stopping) = Assert.Single(processes.Started);
        Assert.Equal(["-dimsu", "-w", Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture)], request.Arguments);
        Assert.False(holding.IsCompleted);

        if (how == "ended")
        {
            store.End();
        }
        else
        {
            store.Write(State("newer", TimeSpan.FromMinutes(10)));
        }

        await holding.WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken);
        Assert.True(stopping.IsCancellationRequested);
    }

    /// <summary>A hold ends by itself when its time is up.</summary>
    [Fact]
    public async Task AHold_EndsByItselfWhenItsTimeIsUp()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var store = Store(temp);
        var processes = new HeldProcesses();
        var service = new HoldAwakeService(store, new KeepAwake(processes, factory.Output, store), TimeProvider.System, TimeSpan.FromMilliseconds(20));

        store.Write(State("abc", TimeSpan.FromMilliseconds(200)));

        await service.RunAsync("abc", TestContext.Current.CancellationToken).WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken);

        Assert.True(Assert.Single(processes.Started).Stopping.IsCancellationRequested);
    }

    /// <summary>
    /// A command leaves a hold only with the ssh hosts it reached that ask for one - never a host of another kind,
    /// one that declares no hold or no keepAwake, or one it never reached - and asks each with what that host
    /// declares, saying so only when asked to be verbose.
    /// </summary>
    [Fact]
    public async Task ACommand_LeavesAHoldWithEachSshHostItReachedThatAsksForOne()
    {
        var sent = new List<HostAgentRequest>();
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            var request = JsonSerializer.Deserialize<HostAgentRequest>(command.StandardInput.Read(), HostAgentProtocol.JsonOptions)!;

            lock (sent)
            {
                sent.Add(request);
            }

            command.OnErrorLine?.Invoke(HostAgentProtocol.CompletionLine(request.Nonce!, HarnessExit.Success));
            return HostResults.Ok(string.Empty);
        });

        var output = new StringWriter();
        var registry = new HoldAwakeRegistry(hosts, new ConsoleHarnessOutput(output, output, verbose: true));

        registry.Reached(Reached(HostId.Ssh("mac"), hold: 600));
        registry.Reached(Reached(HostId.Ssh("vps"), hold: 0));
        registry.Reached(Reached(HostId.Wsl("Ubuntu"), hold: 600));
        registry.Reached(Reached(HostId.Ssh("mini"), hold: 600) with { KeepAwake = [] });
        registry.Reached(Reached(HostId.Ssh("off"), hold: 600) with { Session = null, Reason = "it did not answer" });

        await registry.LeaveHoldsAsync("test", TestContext.Current.CancellationToken);

        var request = Assert.Single(sent);
        Assert.Equal(HostAgentRequestKind.Hold, request.Kind);
        Assert.Equal(600, request.HoldAwakeSeconds);

        // Its standard error is read line by line for the hold's refusal, and only its end is kept.
        Assert.All(hosts.Calls, call => Assert.Equal(StreamKept.Tail, call.Command.ErrorKept));
        Assert.Equal(Caffeinate, request.KeepAwake);
        Assert.Equal("mac", request.KeepAwakeEnvironment["RH_HOST"]);
        Assert.Equal(["/opt/homebrew/bin"], request.KeepAwakeDirectories);
        Assert.Contains("ssh mac: held awake for up to 600 seconds", output.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// As a command ends, it leaves a hold on each host it reached that asks for one, and says once that a synced
    /// copy could not reach a host: what runs every command asks this of it, whatever the command was.
    /// </summary>
    [Fact]
    public async Task AsACommandEnds_ItLeavesItsHolds_AndSaysTheCopyNoticeOnce()
    {
        var sent = new List<HostAgentRequest>();

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            var request = JsonSerializer.Deserialize<HostAgentRequest>(command.StandardInput.Read(), HostAgentProtocol.JsonOptions)!;

            lock (sent)
            {
                sent.Add(request);
            }

            command.OnErrorLine?.Invoke(HostAgentProtocol.CompletionLine(request.Nonce!, HarnessExit.Success));
            return HostResults.Ok(string.Empty);
        });

        var said = new StringWriter();
        var output = new ConsoleHarnessOutput(said, said, verbose: false);
        var holds = new HoldAwakeRegistry(hosts, output);
        var refusals = new SyncedCopyRefusals(output);

        holds.Reached(Reached(HostId.Ssh("mac"), hold: 600));
        refusals.Refused();
        refusals.Refused();

        await new CommandEnd(refusals, holds).EndAsync("test");

        Assert.Equal(600, Assert.Single(sent).HoldAwakeSeconds);
        Assert.Single(said.ToString().Split(HostConnector.SyncedCopyNotice)[1..]);
    }

    /// <summary>A hold a host refused, or never answered, is said, and fails nothing: the command's own work is done.</summary>
    [Fact]
    public async Task AHoldAHostRefused_IsSaid_AndFailsNothing()
    {
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            var request = JsonSerializer.Deserialize<HostAgentRequest>(command.StandardInput.Read(), HostAgentProtocol.JsonOptions)!;

            command.OnErrorLine?.Invoke(FailureLine.For(HostAgentProtocol.CommandName, "this host could not be held awake: the disk is full"));
            command.OnErrorLine?.Invoke(HostAgentProtocol.CompletionLine(request.Nonce!, HarnessExit.HostUnavailable));
            return HostResults.Ok(string.Empty);
        });

        var error = new StringWriter();
        var registry = new HoldAwakeRegistry(hosts, new ConsoleHarnessOutput(new StringWriter(), error, verbose: false));

        registry.Reached(Reached(HostId.Ssh("mac"), hold: 600));
        await registry.LeaveHoldsAsync("test", TestContext.Current.CancellationToken);

        Assert.Contains("ssh mac: could not be held awake until the next command: this host could not be held awake: the disk is full", error.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A hold a host refused is said under the name the configuration declares, never by an address the host's name
    /// resolved to, as everything the host says is.
    /// </summary>
    [Fact]
    public async Task AHoldAHostRefused_NamesTheHostAsDeclared_NeverByAnAddressItsNameResolvedTo()
    {
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            var request = JsonSerializer.Deserialize<HostAgentRequest>(command.StandardInput.Read(), HostAgentProtocol.JsonOptions)!;

            command.OnErrorLine?.Invoke(FailureLine.For(HostAgentProtocol.CommandName, "this host could not be held awake: 192.0.2.10 is busy"));
            command.OnErrorLine?.Invoke(HostAgentProtocol.CompletionLine(request.Nonce!, HarnessExit.HostUnavailable));
            return HostResults.Ok(string.Empty);
        });

        var error = new StringWriter();
        var registry = new HoldAwakeRegistry(hosts, new ConsoleHarnessOutput(new StringWriter(), error, verbose: false));
        var mac = HostId.Ssh("mac");
        var connection = new HostConnection
        {
            Host = mac,
            Address = "mac.invalid",
            Resolved = new ResolvedAddresses(new AddressResolution("mac.invalid", Attempts: 1, ["192.0.2.10"]), Substitute.For<IHostAddressResolver>()),
        };

        registry.Reached(Reached(mac, hold: 600) with { Session = new HostSession(connection, ".dotnet/tools/dssharness") });
        await registry.LeaveHoldsAsync("test", TestContext.Current.CancellationToken);

        Assert.Contains("ssh mac: could not be held awake until the next command: this host could not be held awake: mac.invalid is busy", error.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("192.0.2.10", error.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// The end of a hold is one line no version refuses: no protocol, and the two members every version that keeps holds
    /// reads, exactly as they read it. Measured on the released 0.6.12, 0.6.18 and 0.7.3, each of which serves this line and
    /// refuses the same one naming another protocol than its own. This build serves it too, and ends the hold that stands.
    /// </summary>
    [Fact]
    public async Task TheEndOfAHold_IsOneLineEveryVersionServes()
    {
        using var temp = new TempDirectory();
        var store = Store(temp);
        store.Write(State("0a", TimeSpan.FromHours(1)));

        var line = HostAgentProtocol.EndOfHold(Nonce).Read();
        var error = new StringWriter();

        Assert.Equal($$"""{"kind":"hold","nonce":"{{Nonce}}"}""" + "\n", line);
        Assert.Equal(
            HarnessExit.Success,
            await Agent(store, new RecordingLauncher()).ServeAsync(new StringReader(line), new StringWriter(), error, (_, _, _, _) => throw new InvalidOperationException("nothing is run"), TestContext.Current.CancellationToken));
        Assert.Contains(HostAgentProtocol.CompletionLine(Nonce, HarnessExit.Success), error.ToString(), StringComparison.Ordinal);
        Assert.Null(store.Read());
        Assert.False(File.Exists(store.Location));
    }

    /// <summary>A hold whose state cannot be removed still stands: the host that was asked to end it refuses, saying why, and never answers it ended.</summary>
    [Fact]
    public async Task AHoldWhoseStateCannotBeRemoved_IsNeverSaidEnded()
    {
        var fileSystem = Substitute.For<IFileSystem>();
        fileSystem.When(files => files.DeleteFile("hold-awake.json")).Do(_ => throw new UnauthorizedAccessException("access is denied."));
        var store = new HoldAwakeStore(fileSystem, "hold-awake.json");

        var error = new StringWriter();
        var code = await Agent(store, new RecordingLauncher()).ServeAsync(
            new StringReader(HostAgentProtocol.EndOfHold(Nonce).Read()), new StringWriter(), error, (_, _, _, _) => throw new InvalidOperationException("nothing is run"), TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.HostUnavailable, code);
        Assert.Contains("host-agent: FAIL - the hold here could not be ended: access is denied", error.ToString(), StringComparison.Ordinal);
    }

    /// <summary>A hold's process is told by the end of its line, whatever the path of its program holds, and no other command is one.</summary>
    [Theory]
    [InlineData("dssharness host-hold 0123", "0123")]
    [InlineData("\"C:\\Users\\a b\\dssharness.exe\" host-hold 0123", "0123")]
    [InlineData("/Volumes/My Disk/dssharness host-hold 0123", "0123")]
    [InlineData("dssharness host-hold", null)]
    [InlineData("host-hold 0123", null)]
    [InlineData("dssharness host-agent", null)]
    [InlineData(null, null)]
    public void AHoldsProcess_IsToldByTheEndOfItsLine(string? line, string? generation)
        => Assert.Equal(generation, HoldAwakeService.GenerationOf(line));

    /// <summary>
    /// Every host a hold could not be asked of is said by its own name, each of them: one whose stream went is no more
    /// the first host's failure than the last's, and an await of them all would have thrown the first alone, out of the
    /// command's end, saying nothing of the rest.
    /// </summary>
    [Fact]
    public async Task EveryHostAHoldCouldNotBeAskedOf_IsSaidByItsName_NotTheFirstAlone()
    {
        var hosts = new ScriptedHostCommands((connection, _) => throw new IOException($"the connection to {connection.Host.Name} went"));
        var error = new StringWriter();
        var registry = new HoldAwakeRegistry(hosts, new ConsoleHarnessOutput(new StringWriter(), error, verbose: false));

        registry.Reached(Reached(HostId.Ssh("mac"), hold: 600));
        registry.Reached(Reached(HostId.Ssh("mini"), hold: 600));
        await registry.LeaveHoldsAsync("test", TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                "test: WARN - ssh mac: could not be held awake until the next command: the connection to mac went",
                "test: WARN - ssh mini: could not be held awake until the next command: the connection to mini went",
            ],
            error.ToString().Split(error.NewLine, StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A defect of this tool met holding several hosts is thrown for each of them, every one, for the command's end to
    /// say: an await of them all would have thrown the first alone and lost the rest. They are raised together by the one
    /// maker of several raised together, so every reader of what was raised together reads each part back; red where they
    /// are raised as a bare AggregateException, which reads back as one.
    /// </summary>
    [Fact]
    public async Task ADefectMetHoldingSeveralHosts_IsThrownForEachOfThem()
    {
        var hosts = new ScriptedHostCommands((connection, _) => throw new InvalidOperationException($"{connection.Host.Name} broke"));
        var registry = new HoldAwakeRegistry(hosts, new ConsoleHarnessOutput(new StringWriter(), new StringWriter(), verbose: false));

        registry.Reached(Reached(HostId.Ssh("mac"), hold: 600));
        registry.Reached(Reached(HostId.Ssh("mini"), hold: 600));

        var thrown = await Assert.ThrowsAsync<AggregateException>(() => registry.LeaveHoldsAsync("test", TestContext.Current.CancellationToken));

        Assert.Equal(["mac broke", "mini broke"], thrown.InnerExceptions.Select(inner => Assert.IsType<InvalidOperationException>(inner).Message).Order(StringComparer.Ordinal));
        Assert.Equal<Exception>(thrown.InnerExceptions, KnownCauses.EachKept(thrown));
    }

    private const string Nonce = "0123456789abcdef0123456789abcdef";

    private static HoldAwakeStore Store(TempDirectory temp)
        => new(new PhysicalFileSystem(FilePermissionsFactory.Create()), temp.Combine(Path.Combine("state", "hold-awake.json")));

    private static HoldAwakeState State(string generation, TimeSpan lasting)
        => new(generation, DateTimeOffset.UtcNow + lasting, [.. Caffeinate], new() { ["RH_HOST"] = "mac" }, ["/opt/homebrew/bin"]);

    private static string HoldRequest(int seconds)
        => JsonSerializer.Serialize(
            new HostAgentRequest
            {
                Kind = HostAgentRequestKind.Hold,
                HoldAwakeSeconds = seconds,
                KeepAwake = [.. Caffeinate],
                KeepAwakeEnvironment = new() { ["RH_HOST"] = "mac" },
                KeepAwakeDirectories = ["/opt/homebrew/bin"],
                Nonce = Nonce,
            },
            HostAgentProtocol.JsonOptions);

    private static HostReport Reached(HostId host, int hold) => new()
    {
        Host = host,
        Os = "macos",
        Processor = "arm64",
        HoldAwakeSeconds = hold,
        KeepAwake = [.. Caffeinate],
        KeepAwakeEnvironment = new EnvironmentVariables { ["RH_HOST"] = "mac" },
        ProgramDirectories = ProgramDirectories.After(["/opt/homebrew/bin"]),
        Session = new HostSession(new HostConnection { Host = host, Address = "192.0.2.10" }, ".dotnet/tools/dssharness"),
    };

    private static HostAgentService Agent(HoldAwakeStore store, IDetachedProcessLauncher launcher)
    {
        var platform = HostDoubles.Platform(PlatformId.Linux, "arm64");
        var identity = Substitute.For<IToolIdentityProvider>();
        identity.Current.Returns(new ToolIdentity("1.2.3", "abc123"));

        var fileSystem = new PhysicalFileSystem(FilePermissionsFactory.Create());
        var processRunner = new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create(), CliRunner.CliProgram);

        return new HostAgentService(
            platform,
            identity,
            new EmulatorProbe(platform, processRunner, fileSystem),
            new DeveloperEnvironmentProbe(platform, processRunner, fileSystem),
            new DeveloperEnvironmentProvider(platform, processRunner, fileSystem, new ConsoleHarnessOutput(new StringWriter(), new StringWriter(), verbose: false)),
            fileSystem,
            HostDoubles.Floors(platform, processRunner),
            new KeepAwake(new HeldProcesses(), new ConsoleHarnessOutput(new StringWriter(), new StringWriter(), verbose: false), store),
            store,
            launcher,
            HomeShorthand.Of(platform, fileSystem), new RecordingLastResort(), HostDoubles.MachineSettings(fileSystem));
    }

    private static async Task Until(Func<bool> done)
    {
        for (var waited = System.Diagnostics.Stopwatch.StartNew(); waited.Elapsed < TestBound.Hang && !done();)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        Assert.True(done(), "what was waited for did not happen");
    }
}
