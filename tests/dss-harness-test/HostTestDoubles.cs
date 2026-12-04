using System.Text;
using System.Text.Json;
using NSubstitute;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Sync;
using DssHarness.Core.Worktrees;

namespace DssHarness.Tests;

/// <summary>
/// Answers every command a host would receive from a script, and records what was asked. A real
/// WSL distribution or ssh host would make each rule depend on what one machine has installed.
/// </summary>
internal sealed class ScriptedHostCommands(Func<HostConnection, HostCommand, ProcessResult> respond) : IHostCommandRunner
{
    private readonly List<(HostConnection Connection, HostCommand Command)> _calls = [];
    private readonly List<HostConnection> _shellProbes = [];
    private readonly List<HostConnection> _settingsReads = [];

    /// <summary>
    /// What <c>ssh -G</c> prints for a connection; by default what ssh with no configuration of the user's
    /// prints, as <see cref="PrintedSettings"/> writes it.
    /// </summary>
    public Func<HostConnection, ProcessResult> SettingsPrinted { get; set; } = connection => HostResults.Ok(PrintedSettings(connection));

    /// <summary>
    /// What <c>ssh -G</c> prints for <paramref name="connection"/>, as the clients measured print it: the
    /// address it is given as its hostname - or a holding pin's address, with the pin's alias - on the
    /// connection's port, with <paramref name="configured"/>, what the user's own configuration adds, after.
    /// </summary>
    public static string PrintedSettings(HostConnection connection, string configured = "")
    {
        var pin = connection.Pin is { Holds: true } holding ? holding : null;

        return $"user {connection.User}\nhostname {pin?.Address ?? connection.Address}\nport {connection.Port}\n"
            + (pin is null ? string.Empty : $"hostkeyalias {pin.KeyAlias}\n")
            + "checkhostip no\nforwardagent no\n"
            + configured;
    }

    /// <summary>Every connection ssh was asked what it would do over, in order.</summary>
    public IReadOnlyList<HostConnection> SettingsReads
    {
        get
        {
            lock (_calls)
            {
                return [.. _settingsReads];
            }
        }
    }

    /// <summary>
    /// What the host's login shell prints on both streams before its agent runs, or <see langword="null"/>
    /// for a host whose profile is quiet.
    /// </summary>
    /// <remarks>
    /// A shell startup writes to the same streams the command does, and does it first: one consumer's Mac
    /// sources emsdk's environment script on every session, which prints the account's home layout.
    /// </remarks>
    public Func<HostCommand, string>? LoginShellPrints { get; set; }

    /// <summary>
    /// Whether the agent marks where its own output begins. A host that refuses a request before it can read
    /// one - an empty request, a protocol it does not speak - writes its refusal and no marker at all, so the
    /// machine that asked must still hear it.
    /// </summary>
    public bool Marks { get; set; } = true;

    /// <summary>
    /// Whether the host's login shell ends its last write without a newline, so that what it printed is glued
    /// onto the first line the agent writes - the marker.
    /// </summary>
    public bool LoginShellLeavesALineOpen { get; set; }

    /// <summary>What a command waits for before it answers, as one still at work on its host does; by default, nothing.</summary>
    public Func<HostCommand, Task> AtWork { get; init; } = _ => Task.CompletedTask;

    /// <summary>What the ssh shell probe answers; by default a shell that is not cmd.</summary>
    public ProcessResult ShellProbe { get; set; } = HostResults.Ok("%COMSPEC% %COMSPEC%\n");

    /// <summary>What the shell probe answers first, one per probe, before <see cref="ShellProbe"/>: a host that takes a while to wake.</summary>
    public Queue<ProcessResult> ShellProbesFirst { get; } = new();

    /// <summary>
    /// Writes <paramref name="output"/> where a host writes what a command it ran said: standard
    /// output. Standard error carries the protocol's completion line, so an answer written there would
    /// be read as a transport message.
    /// </summary>
    /// <param name="command">The command being answered.</param>
    /// <param name="output">What it says, line by line.</param>
    public static void Answer(HostCommand command, string output)
    {
        foreach (var line in output.Split('\n'))
        {
            command.OnOutputLine?.Invoke(line.TrimEnd('\r'));
        }
    }

    /// <summary>What the ssh shell probe raises instead of answering, when set: ssh that would not start.</summary>
    public Exception? ShellProbeRaises { get; set; }

    /// <summary>What asking WSL for its default distribution answers; by default, WSL is not expected to be asked.</summary>
    public Func<ProcessResult> DefaultWslDistribution { get; set; }
        = () => throw new InvalidOperationException("WSL was not expected to be asked for its default distribution.");

    /// <summary>What asking WSL which distributions run answers; by default, WSL is not expected to be asked.</summary>
    public Func<ProcessResult> RunningWslDistributions { get; set; }
        = () => throw new InvalidOperationException("WSL was not expected to be asked which distributions run.");

    /// <summary>Every command run, in order.</summary>
    public IReadOnlyList<(HostConnection Connection, HostCommand Command)> Calls
    {
        get
        {
            lock (_calls)
            {
                return [.. _calls];
            }
        }
    }

    /// <summary>Every connection the ssh shell probe ran over: the first thing that reaches an ssh host.</summary>
    public IReadOnlyList<HostConnection> ShellProbes
    {
        get
        {
            lock (_calls)
            {
                return [.. _shellProbes];
            }
        }
    }

    /// <summary>The one command whose arguments start with <paramref name="leadingArguments"/>.</summary>
    public HostCommand Single(params string[] leadingArguments)
        => Assert.Single(Calls, call => call.Command.Arguments.Take(leadingArguments.Length).SequenceEqual(leadingArguments)).Command;

    public async Task<ProcessResult> RunAsync(HostConnection connection, HostCommand command, CancellationToken cancellationToken = default)
    {
        lock (_calls)
        {
            _calls.Add((connection, command));
        }

        // The host's own shell first, as it comes: before the agent has run, and so before its marker. A
        // profile whose last write has no newline glues those bytes onto the marker, which is the next thing
        // written, exactly as a reader splitting on newlines would deliver it.
        var printed = LoginShellPrints?.Invoke(command).Split('\n', StringSplitOptions.RemoveEmptyEntries) ?? [];
        var glued = string.Empty;

        for (var index = 0; index < printed.Length; index++)
        {
            if (LoginShellLeavesALineOpen && index == printed.Length - 1)
            {
                glued = printed[index];
                break;
            }

            command.OnOutputLine?.Invoke(printed[index]);
            command.OnErrorLine?.Invoke(printed[index]);
        }

        // Then the agent marks its own output, as it does before serving: the machine that asked relays
        // nothing until it has seen this, so what a profile said is not taken for the run's output. A host
        // that refused before it could read the request writes no marker at all.
        if (Marks)
        {
            Mark(command, glued);
        }

        await AtWork(command);

        return respond(connection, command);
    }

    /// <summary>Writes the agent's start marker on both streams, where the command carries a request with a nonce.</summary>
    private static void Mark(HostCommand command, string glued = "")
    {
        var input = command.StandardInput.Read();

        if (string.IsNullOrEmpty(input))
        {
            return;
        }

        HostAgentRequest? request;

        try
        {
            request = JsonSerializer.Deserialize<HostAgentRequest>(input, HostAgentProtocol.JsonOptions);
        }
        catch (JsonException)
        {
            return;
        }

        if (request?.Nonce is not { Length: > 0 } nonce)
        {
            return;
        }

        var started = glued + HostAgentProtocol.StartedLine(nonce);
        command.OnOutputLine?.Invoke(started);
        command.OnErrorLine?.Invoke(started);
    }

    public Task<ProcessResult> ProbeShellAsync(HostConnection connection, CancellationToken cancellationToken = default)
    {
        lock (_calls)
        {
            _shellProbes.Add(connection);
        }

        return ShellProbeRaises is { } raised
            ? Task.FromException<ProcessResult>(raised)
            : Task.FromResult(ShellProbesFirst.TryDequeue(out var first) ? first : ShellProbe);
    }

    public Task<ProcessResult> ProbeDefaultWslDistributionAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(DefaultWslDistribution());

    public Task<ProcessResult> ListRunningWslDistributionsAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(RunningWslDistributions());

    public Task<ProcessResult> ReadSshSettingsAsync(HostConnection connection, CancellationToken cancellationToken = default)
    {
        lock (_calls)
        {
            _settingsReads.Add(connection);
        }

        return Task.FromResult(SettingsPrinted(connection));
    }
}

/// <summary>
/// The process on a host that runs a dispatched leg, as the machine that sent it there hears it and answers it: it says
/// what it has to say of the leg's shards in notes, and reads its answers on the input held open for it.
/// </summary>
internal sealed class AskingHost(HostCommand command)
{
    /// <summary>The process that asks.</summary>
    public static readonly HostProcess Agent = new(4242, "boot:17");

    /// <summary>What the host was asked to run.</summary>
    public HostAgentRequest Request { get; } = JsonSerializer.Deserialize<HostAgentRequest>(command.StandardInput.Read(), HostAgentProtocol.JsonOptions)!;

    /// <summary>Asks how many of <paramref name="shards"/> may run at once.</summary>
    public void Ask(int shards, string ask = "ask") => Say(new ShardsNote(ask, shards, Agent).Write());

    /// <summary>The next answer: the ask it answers, and what that let run.</summary>
    public async Task<(string Ask, ShardsLet Let)> AnswerAsync(CancellationToken cancellationToken)
    {
        Assert.NotNull(command.StandardInputLines);

        var line = await command.StandardInputLines.NextAsync(cancellationToken);

        Assert.True(HostAgentProtocol.TryReadAnswerLine(line, Request.Nonce!, out var ask, out var text), line);
        return (ask, ShardsLet.Read(text));
    }

    /// <summary>Asks how many of <paramref name="shards"/> may run at once, and waits for the answer.</summary>
    public async Task<ShardsLet> AskAsync(int shards, CancellationToken cancellationToken)
    {
        Ask(shards);
        return (await AnswerAsync(cancellationToken)).Let;
    }

    /// <summary>Says that none of them runs any more.</summary>
    public void Ended(string ask = "ask") => Say(new ShardsNote(ask).Write());

    /// <summary>Writes a note of the shards' kind that says <paramref name="text"/>.</summary>
    public void Say(string text)
        => command.OnErrorLine!(HostAgentProtocol.NoteLine(Request.Nonce!, ShardsNote.Kind, last: true, Convert.ToBase64String(Encoding.UTF8.GetBytes(text))));
}

/// <summary>Reports a fixed measurement for each host, and records which hosts were measured, and for which emulators.</summary>
internal sealed class RecordingInspector(Func<HostId, HostReport> report) : IHostInspector
{
    private readonly List<(HostId Host, IReadOnlyDictionary<string, EmulatorConfig> Emulators, IReadOnlyDictionary<string, DeveloperEnvironmentConfig> Environments, IReadOnlyList<string> Programs, RoomQuestions Room)> _inspected = [];

    /// <summary>What each measurement was asked about the room on the host, in the order the hosts were measured.</summary>
    public IReadOnlyList<(HostId Host, RoomQuestions Room)> RoomAsked
    {
        get
        {
            lock (_inspected)
            {
                return [.. _inspected.Select(entry => (entry.Host, entry.Room))];
            }
        }
    }

    /// <summary>
    /// What a host answers about each build directory it is asked about, where a test scripts it; unscripted,
    /// a host answers for none.
    /// </summary>
    public Func<HostId, string, BuildDirectoryRoom>? BuildRooms { get; init; }

    /// <summary>Every host measured, in order.</summary>
    public IReadOnlyList<HostId> Inspected
    {
        get
        {
            lock (_inspected)
            {
                return [.. _inspected.Select(entry => entry.Host)];
            }
        }
    }

    /// <summary>The emulators each measurement was asked to check, in the order the hosts were measured.</summary>
    public IReadOnlyList<IReadOnlyDictionary<string, EmulatorConfig>> EmulatorsAsked
    {
        get
        {
            lock (_inspected)
            {
                return [.. _inspected.Select(entry => entry.Emulators)];
            }
        }
    }

    /// <summary>The developer environments each measurement was asked to look for, in the order the hosts were measured.</summary>
    public IReadOnlyList<IReadOnlyDictionary<string, DeveloperEnvironmentConfig>> DeveloperEnvironmentsAsked
    {
        get
        {
            lock (_inspected)
            {
                return [.. _inspected.Select(entry => entry.Environments)];
            }
        }
    }

    /// <summary>The programs each measurement was asked to find, in the order the hosts were measured.</summary>
    public IReadOnlyList<IReadOnlyList<string>> ProgramsAsked
    {
        get
        {
            lock (_inspected)
            {
                return [.. _inspected.Select(entry => entry.Programs)];
            }
        }
    }

    public Task<HostReport> InspectAsync(
        HarnessContext context,
        HostId host,
        IReadOnlyDictionary<string, EmulatorConfig> emulators,
        IReadOnlyDictionary<string, DeveloperEnvironmentConfig> developerEnvironments,
        IReadOnlyList<string> programs,
        RoomQuestions? room = null,
        IReadOnlyList<DeveloperEnvironmentLook>? inDeveloperEnvironments = null,
        CancellationToken cancellationToken = default)
    {
        lock (_inspected)
        {
            _inspected.Add((host, emulators, developerEnvironments, programs, room ?? RoomQuestions.None));
        }

        var answer = report(host);

        if (BuildRooms is { } rooms && answer.Available)
        {
            answer = answer with { Builds = [.. (room ?? RoomQuestions.None).Builds.Select(path => rooms(host, path))] };
        }

        // Likewise a host that says nothing about developer environments can set up every one it was
        // asked about; a test about one missing scripts it.
        if (answer.Available && answer.DeveloperEnvironments.Count == 0 && developerEnvironments.Count > 0)
        {
            answer = answer with
            {
                DeveloperEnvironments = developerEnvironments.Keys.ToDictionary(
                    name => name,
                    _ => DeveloperEnvironmentCheck.Installed(@"C:\Program Files\Microsoft Visual Studio\18\Enterprise", "18.10.12210.168"),
                    StringComparer.OrdinalIgnoreCase),
            };
        }

        // A scripted host that says nothing about programs has every one it was asked about, as a
        // real one answering the same question would say of a machine with everything installed. A
        // test about a missing program scripts the programs itself, and is answered as it wrote.
        return Task.FromResult(!answer.Available || answer.Programs.Count > 0
            ? answer
            : answer with
            {
                Programs = programs.ToDictionary(
                    program => program,
                    program => new ProgramLocation(program, ProgramFound.OnPath, "/usr/bin/" + program),
                    StringComparer.Ordinal),
            });
    }
}

/// <summary>
/// A host reacher that reaches nothing: the question a dry run asks of who holds a copy asks no host, so this stands for
/// the reaching and fails the test where anything else is asked of it.
/// </summary>
internal sealed class NoHosts : IHostInspector, ISyncTransportFactory
{
    public Task<HostReport> InspectAsync(
        HarnessContext context,
        HostId host,
        IReadOnlyDictionary<string, EmulatorConfig> emulators,
        IReadOnlyDictionary<string, DeveloperEnvironmentConfig> developerEnvironments,
        IReadOnlyList<string> programs,
        RoomQuestions? room = null,
        IReadOnlyList<DeveloperEnvironmentLook>? inDeveloperEnvironments = null,
        CancellationToken cancellationToken = default)
        => throw new InvalidOperationException("the test asks no host.");

    public ISyncTransport For(HostReport host)
        => throw new InvalidOperationException("the test reaches no host.");
}

/// <summary>Removes no copy from any host, and records none: a deletion that reaches no host.</summary>
internal sealed class NoHostCopies : IHostCopyRemover
{
    public Task<HostCopyRemoval> RemoveAsync(HarnessContext context, string worktree, string tree, HarnessConfig? treeConfig, CancellationToken cancellationToken = default)
        => Task.FromResult(HostCopyRemoval.None);

    public IReadOnlyList<LockRequest> RemovalLocks(HarnessContext context, string worktree, string tree, RunId runId) => [];

    public IReadOnlyList<string> HostsHoldingGone(HarnessContext context) => [];

    public Task<HostCopyRemoval> RemoveGoneAsync(HarnessContext context, string host, bool measureOnly, CancellationToken cancellationToken = default)
        => Task.FromResult(HostCopyRemoval.None);
}

/// <summary>
/// Input that yields one line and then stays open until <see cref="End"/> is called, as a host's input does
/// while the machine that asked is still there.
/// </summary>
internal sealed class HeldOpenReader(string line) : TextReader
{
    private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _lineRead;

    /// <summary>Ends the input, as the machine that asked going away would.</summary>
    public void End() => _ended.TrySetResult();

    public override ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken)
    {
        if (_lineRead)
        {
            return new ValueTask<string?>(AtEndAsync<string?>(null, cancellationToken));
        }

        _lineRead = true;
        return ValueTask.FromResult<string?>(line);
    }

    public override ValueTask<int> ReadAsync(Memory<char> buffer, CancellationToken cancellationToken = default)
        => new(AtEndAsync(0, cancellationToken));

    private async Task<T> AtEndAsync<T>(T atEnd, CancellationToken cancellationToken)
    {
        await _ended.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        return atEnd;
    }
}

/// <summary>
/// A last resort that ends nothing: it answers what a test says it found, or fails as a test says it does, and records
/// that the agent then asked to end and with what code.
/// </summary>
internal sealed class RecordingLastResort : IHostAgentLastResort
{
    private readonly TaskCompletionSource<int> _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>What ending what the agent started came to, as it says it.</summary>
    public string Found { get; init; } = "2 processes it started were ended, each with what it started (pid 41, pid 42)";

    /// <summary>What ending what the agent started raises instead, where a test says it fails.</summary>
    public Exception? Fails { get; init; }

    /// <summary>Whether the agent asked for what it started to be ended.</summary>
    public bool Asked { get; private set; }

    /// <summary>The code the agent asked to end with, once it has asked.</summary>
    public Task<int> Ended => _ended.Task;

    /// <summary>How many of the agent's looks find something it started still running, before none does.</summary>
    public int RunningLooks { get; init; }

    /// <summary>How many times the agent looked for what it started still running.</summary>
    public int Looks => Volatile.Read(ref _looks);

    /// <summary>Called as the agent asks to end, before that is answered: a test records what stood at that moment.</summary>
    public Action<int>? OnEnd { get; init; }

    /// <summary>Called as the agent asks for what it started to be ended - its last resort taken: a test lets the run answer in that moment.</summary>
    public Action? OnEndStarted { get; init; }

    private int _looks;

    public Task<bool> AnyStartedRunsAsync(CancellationToken cancellationToken)
        => Task.FromResult(Interlocked.Increment(ref _looks) <= RunningLooks);

    public Task<string> EndStartedAsync()
    {
        Asked = true;
        OnEndStarted?.Invoke();
        return Fails is null ? Task.FromResult(Found) : Task.FromException<string>(Fails);
    }

    public void End(int exitCode)
    {
        OnEnd?.Invoke(exitCode);
        _ended.TrySetResult(exitCode);
    }
}

/// <summary>
/// An input that holds one request, then stays open: silent, until it is told to write a beat or anything else, to fail,
/// or to end, as the machine that asked would.
/// </summary>
internal sealed class BeatingReader(string line) : TextReader
{
    private readonly System.Threading.Channels.Channel<object> _events = System.Threading.Channels.Channel.CreateUnbounded<object>();
    private bool _lineRead;

    /// <summary>Released each time the reader comes to read: once more than it has been answered, while it waits.</summary>
    private readonly SemaphoreSlim _asked = new(0);

    /// <summary>What of the last thing written a read did not hold.</summary>
    private ReadOnlyMemory<char> _rest;

    /// <summary>Writes a beat, as the machine that asked does while it is there.</summary>
    public void Beat() => Write(HostAgentProtocol.BeatLine + "\n");

    /// <summary>Writes <paramref name="text"/>, which no read gives together with anything else written.</summary>
    public void Write(string text) => _events.Writer.TryWrite(text);

    /// <summary>
    /// Writes a beat and waits until it has been read and the reader has come back for more: whatever read it has
    /// noted it by then, so nothing a test does next can come before that.
    /// </summary>
    public async Task BeatHeardAsync(CancellationToken cancellationToken)
    {
        await _asked.WaitAsync(cancellationToken).ConfigureAwait(false);
        Beat();
        await _asked.WaitAsync(cancellationToken).ConfigureAwait(false);

        // The reader is waiting again, for the next one.
        _asked.Release();
    }

    /// <summary>Makes the next read fail with <paramref name="failure"/>.</summary>
    public void Fail(Exception failure) => _events.Writer.TryWrite(failure);

    /// <summary>Ends the input.</summary>
    public void End() => _events.Writer.TryComplete();

    public override ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken)
    {
        _lineRead = !_lineRead ? true : throw new InvalidOperationException("The request was read twice.");
        return ValueTask.FromResult<string?>(line);
    }

    public override async ValueTask<int> ReadAsync(Memory<char> buffer, CancellationToken cancellationToken = default)
    {
        _asked.Release();

        if (_rest.IsEmpty)
        {
            if (!await _events.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return 0;
            }

            var next = await _events.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);

            _rest = next is Exception failure ? throw failure : ((string)next).AsMemory();
        }

        var read = Math.Min(_rest.Length, buffer.Length);

        _rest[..read].CopyTo(buffer);
        _rest = _rest[read..];
        return read;
    }
}

/// <summary>
/// A host agent's patience by a clock a test moves: each look the agent takes at the silence on its input waits to be
/// stepped, so what a test says happened between two looks did, however busy the machine is.
/// </summary>
internal sealed class SteppedPatience
{
    private readonly System.Threading.Channels.Channel<(TimeSpan Span, TaskCompletionSource Looks)> _pauses =
        System.Threading.Channels.Channel.CreateUnbounded<(TimeSpan, TaskCompletionSource)>();

    public ManualClock Clock { get; } = new();

    /// <summary>The patience an agent is given.</summary>
    public HostAgentPatience Patience => new() { Clock = Clock, Pause = PauseAsync };

    /// <summary>Whether the agent is waiting out the time between two looks: it watches the silence on its input.</summary>
    public bool Watching => _pauses.Reader.TryPeek(out _);

    /// <summary>
    /// Lets the time the agent is waiting out pass, with <paramref name="meanwhile"/> happening within it, and has the
    /// agent look again.
    /// </summary>
    public async Task StepAsync(Func<Task>? meanwhile, CancellationToken cancellationToken)
    {
        var (span, looks) = await _pauses.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);

        Clock.Advance(span);

        if (meanwhile is not null)
        {
            await meanwhile().ConfigureAwait(false);
        }

        looks.SetResult();
    }

    private async Task PauseAsync(TimeSpan span, CancellationToken cancellationToken)
    {
        var looks = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        _pauses.Writer.TryWrite((span, looks));
        await looks.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>Process results for scripted hosts.</summary>
internal static class HostResults
{
    public static ProcessResult Ok(string output) => new(0, output, string.Empty, TimeSpan.Zero, TimedOut: false);

    public static ProcessResult Failed(int exitCode, string error) => new(exitCode, string.Empty, error, TimeSpan.Zero, TimedOut: false);

    public static InvalidOperationException Unexpected(HostCommand command)
        => new($"The host was not expected to run '{command.Program} {string.Join(' ', command.Arguments)}'.");

    /// <summary>What the runner that starts a host's transport raises when wsl.exe or ssh would not start.</summary>
    public static Core.Results.HarnessException TransportWouldNotStart(HostId host)
    {
        var start = TransportStart(host);

        return new(Core.Results.HarnessExit.HostUnavailable, $"{host} could not be reached: {start.Message}", start);
    }

    /// <summary>Why the transport that reaches <paramref name="host"/> would not start, in the words the system gives.</summary>
    public static ProgramStartException TransportStart(HostId host)
    {
        var transport = host.Kind == HostKind.Wsl ? "wsl" : "ssh";

        return new(transport, $"'{transport}' could not be started: The file cannot be accessed by the system.");
    }

    /// <summary>
    /// What the DssHarness on a host does with a run request: marks where its own output begins, passes on
    /// what the command wrote to standard error, says it finished with <paramref name="exitCode"/>, and
    /// exits with that code.
    /// </summary>
    /// <remarks>
    /// The marker goes on both streams, as the agent writes it, because the machine that asked relays
    /// nothing until it has seen one: a host's login shell writes to the same streams first, and what a
    /// profile says is not the run's output.
    /// </remarks>
    public static ProcessResult Finished(HostCommand command, int exitCode, string error = "")
    {
        var request = JsonSerializer.Deserialize<HostAgentRequest>(command.StandardInput.Read(), HostAgentProtocol.JsonOptions)
            ?? throw new InvalidOperationException("The host was sent no request.");

        var nonce = request.Nonce ?? throw new InvalidOperationException("The request carries no nonce.");
        var started = HostAgentProtocol.StartedLine(nonce);
        var completion = HostAgentProtocol.CompletionLine(nonce, exitCode);

        foreach (var line in error.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            command.OnErrorLine?.Invoke(line);
        }

        command.OnErrorLine?.Invoke(completion);

        return new ProcessResult(exitCode, string.Empty, started + "\n" + error + completion + "\n", TimeSpan.Zero, TimedOut: false);
    }
}

/// <summary>Stand-ins for what host and leg code reads about this machine, the repository, and its legs.</summary>
internal static class HostDoubles
{
    /// <summary>
    /// The search a survey on <paramref name="platform"/> makes, holding declared tools to their minimum versions,
    /// each copy asked through <paramref name="processRunner"/>; files start where <paramref name="permissions"/>
    /// says, and where this machine's own permissions say where it is left out.
    /// </summary>
    public static ProgramFloors Floors(IHostPlatform platform, IProcessRunner processRunner, IFilePermissions? permissions = null)
        => new(new LocalProgramResolver(platform, permissions ?? FilePermissionsFactory.Create()), processRunner, platform);

    /// <summary>
    /// A machine's settings file, read from <paramref name="fileSystem"/> or the real one, at a scratch place of its own -
    /// so no test reads the machine's real one - that holds nothing until a test writes it: a machine declaring nothing.
    /// </summary>
    public static MachineSettingsFile MachineSettings(Core.FileSystem.IFileSystem? fileSystem = null)
        => new(
            fileSystem ?? new Core.FileSystem.PhysicalFileSystem(FilePermissionsFactory.Create()),
            Path.Combine(TestHost.TemporaryRoot, "machine-settings", Guid.NewGuid().ToString("N"), MachineSettingsFile.FileNameFor("tests")));

    /// <summary>
    /// What <see cref="UnnamedState"/> sets <see cref="UserState.Variable"/> to: a path missing its leading separator, as a
    /// job that meant <c>/srv/dss-state</c> sets it.
    /// </summary>
    public const string UnnamedStateValue = "srv/dss-state";

    /// <summary>An environment whose <see cref="UserState.Variable"/> names no directory (<see cref="UnnamedStateValue"/>).</summary>
    public static string? UnnamedState(string name) => name == UserState.Variable ? UnnamedStateValue : null;

    /// <summary>
    /// A machine's settings file named as <see cref="MachineSettingsFile.PathFor"/> names it, in the directory
    /// <see cref="UserState"/> reads from an environment whose variable names none (<see cref="UnnamedState"/>): naming it
    /// meets the variable's own refusal, as a process given that variable does.
    /// </summary>
    public static MachineSettingsFile MachineSettingsUnderAnUnnamedState(Core.FileSystem.IFileSystem? fileSystem = null)
        => new(
            fileSystem ?? new Core.FileSystem.PhysicalFileSystem(FilePermissionsFactory.Create()),
            () => Path.Combine(UserState.DirectoryOf(UnnamedState), MachineSettingsFile.FileNameFor("tests")));

    /// <summary>
    /// A machine that runs <paramref name="current"/> on <paramref name="processor"/>, its home <paramref name="home"/> and
    /// its account's as the system keeps it <paramref name="account"/>, the home where none is given.
    /// </summary>
    public static IHostPlatform Platform(PlatformId current = PlatformId.Linux, string processor = "x86_64", string? home = null, string? account = null)
    {
        var platform = Substitute.For<IHostPlatform>();
        platform.Current.Returns(current);
        platform.PlatformKey.Returns(current switch
        {
            PlatformId.Windows => PlatformNames.Windows,
            PlatformId.Linux => PlatformNames.Linux,
            PlatformId.MacOs => PlatformNames.MacOs,
            _ => throw new ArgumentOutOfRangeException(nameof(current), current, "Only Windows, Linux and macOS stand-ins are needed."),
        });
        platform.Processor.Returns(processor);
        platform.PathComparison.Returns(current == PlatformId.Windows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        platform.HomeDirectory.Returns(home ?? TestHost.TemporaryRoot);
        platform.AccountHome.Returns(account ?? home ?? TestHost.AccountHome);
        return platform;
    }

    /// <summary>
    /// How a host answering another machine writes its home, where its home is <paramref name="home"/> on this
    /// machine's own platform: the paths a test makes are this machine's.
    /// </summary>
    public static HomeShorthand HomeAt(string home) => HomeShorthand.For([home], new HostPlatform().PlatformKey);

    /// <summary>
    /// A loader that hands every command <paramref name="config"/>, for a tree at <paramref name="root"/>:
    /// a worktree of the main checkout at <paramref name="mainCheckoutRoot"/> when one is given.
    /// </summary>
    /// <param name="config">The configuration every load answers with.</param>
    /// <param name="root">The tree the context is for.</param>
    /// <param name="mainCheckoutRoot">The main checkout, where it is not <paramref name="root"/>.</param>
    /// <param name="syncedCopy">Whether the tree is a copy the harness synced to a host.</param>
    /// <param name="items">What the hosts' items declare; nothing, where none is given.</param>
    public static IHarnessContextLoader Loader(
        HarnessConfig config,
        string root,
        string? mainCheckoutRoot = null,
        bool syncedCopy = false,
        Core.Secrets.HostItems? items = null)
    {
        var loader = Substitute.For<IHarnessContextLoader>();
        loader.LoadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new HarnessContext(new HarnessLayout(root, mainCheckoutRoot ?? root), config)
            {
                IsSyncedCopy = syncedCopy,
                HostItems = items ?? Core.Secrets.HostItems.None,
            }));
        loader.RepositoryOfAsync(Arg.Any<HarnessContext>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(Path.TrimEndingDirectorySeparator(Path.GetFullPath(call.Arg<HarnessContext>().Layout.MainCheckoutRoot))));
        return loader;
    }

    /// <summary>A leg that needs <paramref name="os"/> on <paramref name="processor"/>, built in the "debug" configuration.</summary>
    public static LegConfig Leg(string os, string processor) => new() { Os = os, Processor = processor, Config = "debug" };
}

/// <summary>
/// The trees of the repository each machine holds, as a test says them: the main checkout - here, or on a host running legs
/// another machine sent it the copy of it beside the copy it runs in, or another host's copy of it where this machine says
/// the host keeps one - and whatever <see cref="Beside"/> adds on each.
/// </summary>
internal sealed class KnownTrees : IRepositoryTrees
{
    /// <summary>The trees each machine holds beside the main checkout's, where a test says any: none, where it says nothing.</summary>
    public Func<HostId, IReadOnlyList<RepositoryTree>> Beside { get; init; } = _ => [];

    /// <summary>Why the trees beside the main checkout's could not be listed, where a test says so.</summary>
    public string? Unlisted { get; init; }

    public Task<RepositoryTreesFound> HereAsync(HarnessContext context, HostId? here, CancellationToken cancellationToken = default)
        => Task.FromResult(Found(RepositoryTree.MainCheckoutOf(context, here, new HostPlatform().PathComparison), HostId.Local));

    public RepositoryTreesFound On(HarnessContext context, HostId host) => Copies(context, host);

    /// <summary>
    /// The copies <paramref name="host"/> keeps, with the trees the test puts beside them there: none where where it keeps
    /// them is not known, said as the listing says it.
    /// </summary>
    private RepositoryTreesFound Copies(HarnessContext context, HostId host)
    {
        try
        {
            return Found(HostCopies.RepositoryPathOf(context, host), host);
        }
        catch (HarnessException ex)
        {
            return new([], ex.Message.TrimEnd('.'));
        }
    }

    private RepositoryTreesFound Found(string main, HostId host) => new([new RepositoryTree(main, RepositoryTree.MainCheckout), .. Beside(host)], Unlisted);
}

/// <summary>Records what this tool was asked to start detached, and starts nothing.</summary>
internal sealed class RecordingLauncher : IDetachedProcessLauncher
{
    private readonly List<IReadOnlyList<string>> _started = [];

    /// <summary>What was started, in order.</summary>
    public IReadOnlyList<IReadOnlyList<string>> Started
    {
        get
        {
            lock (_started)
            {
                return [.. _started];
            }
        }
    }

    /// <summary>What starting raises, where a test scripts it.</summary>
    public Exception? Raises { get; init; }

    public void StartSelf(IReadOnlyList<string> arguments)
    {
        if (Raises is { } raised)
        {
            throw raised;
        }

        lock (_started)
        {
            _started.Add(arguments);
        }
    }
}

/// <summary>
/// This machine as it is, but for whether this process runs elevated, which it answers as <paramref name="elevated"/>:
/// whatever account runs the suite - an administrator's on a hosted Windows runner - a test of what an elevated tool
/// refuses holds the answer it was given, and every other test runs its agents as a user's. Its account's home is the
/// test process's own (<see cref="TestHost.AccountHome"/>), so no test keeps a place's lock or a launch's record in the
/// machine user's.
/// </summary>
/// <param name="elevated">Whether this process is to be taken as running elevated.</param>
internal sealed class Elevation(bool elevated) : IHostPlatform
{
    /// <summary>This machine, as a user's process on it.</summary>
    public static readonly Elevation User = new(elevated: false);

    private readonly HostPlatform _machine = new();

    public PlatformId Current => _machine.Current;

    public string PlatformKey => _machine.PlatformKey;

    public string Processor => _machine.Processor;

    public string HomeDirectory => _machine.HomeDirectory;

    public string? AccountHome => TestHost.AccountHome;

    public bool IsPrivilegedProcess => elevated;

    public StringComparison PathComparison => _machine.PathComparison;

    public int? MaxPathLength => _machine.MaxPathLength;

    public MachineIdentity MachineId => _machine.MachineId;

    public string ExecutableName(string command) => _machine.ExecutableName(command);
}
