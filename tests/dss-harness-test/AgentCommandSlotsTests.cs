using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Processes;
using DssHarness.Core.Web;

namespace DssHarness.Tests;

/// <summary>
/// A command an agent runs whose program builds or runs tests holds one of this machine's process slots for exactly its run,
/// as a shard of a leg's tests does - read as the policy reads the command, through the shells and wrappers it goes into -
/// while this tool's own command is never held so, and one that runs both is refused.
/// </summary>
public sealed class AgentCommandSlotsTests : IDisposable
{
    /// <summary>The leg of another command's shard that holds the machine's one process slot as a test begins.</summary>
    private const string Other = "other/s1of1";

    private readonly TempDirectory _temp = new();
    private readonly HarnessFactory _harness = new();
    private readonly RecordedEvents _events = new();
    private readonly List<IDisposable> _opened = [];
    private readonly ManualClock _clock = new(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
    private readonly string _worktree;
    private readonly string _step;
    private readonly string _record;
    private readonly MachineDispatchQueue _queue;

    /// <summary>How many times an admission waited before it looked again.</summary>
    private int _waits;

    public AgentCommandSlotsTests()
    {
        // By their real paths, so a temporary root reached through a link (macOS's /var) says nothing of the links here.
        string Real(string name) => _harness.FileSystem.ResolveLinks(Directory.CreateDirectory(_temp.Combine(name)).FullName);

        _worktree = Real("worktree");
        _step = Path.Combine(Real("run"), "step");
        _record = _temp.Combine("state", "admission.json");

        // A machine that runs one heavy process at once, whose one slot another command's shard holds.
        _queue = new MachineDispatchQueue(_harness.FileSystem, _harness.Output, _harness.Identity, _record, () => 1, clock: _clock, machineProcesses: () => 1);
        Held = _queue.Ask("run-other", "test", Other, "local", "/src/other", null, 1, null, "/src/other", @class: DispatchClassName.Process);
        _queue.Look(Held);

        // dotnet test runs on VSTest here, whatever a directory above the test's says.
        File.WriteAllText(Path.Combine(_worktree, "global.json"), "{}");
    }

    /// <summary>The other command's shard, holding the slot until a test gives it back.</summary>
    private SlotPlace Held { get; }

    /// <summary>The process slot's record, where each unit holding one of them stands.</summary>
    private string Processes => MachineDispatchQueue.ProcessPathFor(_record);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A command whose program builds or runs tests - however a shell or a wrapper hides it - waits for one of the machine's
    /// process slots while every one is held, runs holding it, named for what it runs and told its record, and gives it
    /// back as it ends; its answer says how long it waited, and so does the run's stream.
    /// </summary>
    [Theory]
    [InlineData("dotnet", new[] { "build" }, "dotnet")]
    [InlineData("dotnet", new[] { "test" }, "dotnet test on VSTest")]
    [InlineData("sh", new[] { "-c", "cd . && dotnet build" }, "dotnet")]
    [InlineData("pwsh", new[] { "-c", "dotnet build" }, "dotnet")]
    [InlineData("env", new[] { "X=1", "timeout", "600", "ninja", "-C", "build" }, "cmake")]
    public async Task AnAgentsHeavyCommand_WaitsForAProcessSlot_AndHoldsItForExactlyItsRun(string program, string[] arguments, string heavy)
    {
        var processes = new Recording(this);
        var runtime = Open(processes, Admission(release: true));

        var ran = await RunAsync(runtime, program, arguments);
        var waited = _clock.Moved.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture);

        Assert.Equal(
            (true, true, $"exit 0, after 0.0 s; it waited {waited} s for one of this machine's process slots first; it printed nothing"),
            (ran.Ok, ran.Ran, ran.Text));
        Assert.Equal(1, _waits);
        Assert.Equal([($"agent/{heavy}", _queue.LocationOf(DispatchClassName.Process))], processes.Seen);
        Assert.Equal(
            [$"{AgentTools.RunCommand} waited {waited} s for one of this machine's process slots for {AgentTools.RunCommand} '{heavy}'"],
            _events.All.OfType<Notice>().Select(notice => notice.Text));
        Assert.Empty(AdmissionKit.Read(Processes));
    }

    /// <summary>A command that neither builds nor runs tests takes no slot, and is told none: it starts at once, every slot held.</summary>
    [Theory]
    [InlineData("git", new[] { "status" })]
    [InlineData("echo", new[] { "dotnet", "build" })]
    [InlineData("dotnet", new[] { "--info" })]
    [InlineData("cmake", new[] { "-E", "copy", "a", "b" })]
    public async Task ACommandThatIsNotHeavy_TakesNoSlot(string program, string[] arguments)
    {
        var processes = new Recording(this);
        var runtime = Open(processes, Admission(release: true));

        var ran = await RunAsync(runtime, program, arguments);

        Assert.Equal((true, "exit 0, after 0.0 s; it printed nothing"), (ran.Ok, ran.Text));
        Assert.Equal(0, _waits);
        Assert.Equal([(Other, (string?)null)], processes.Seen);
    }

    /// <summary>
    /// This tool's own command is never held in a slot - it takes its own, and under one its legs would wait on it - by any
    /// path or case it is named by.
    /// </summary>
    [Theory]
    [InlineData("dssharness")]
    [InlineData("DssHarness.exe")]
    public async Task ThisToolsOwnCommand_IsNeverHeldInASlot(string program)
    {
        var processes = new Recording(this);
        var runtime = Open(processes, Admission(release: true));

        var ran = await RunAsync(runtime, program, ["help"]);

        Assert.True(ran.Ok, ran.Text);
        Assert.Equal(0, _waits);
        Assert.Equal([(Other, (string?)null)], processes.Seen);
    }

    /// <summary>
    /// A command that runs this tool beside a heavy program is refused, naming both, recorded as every denial is: one slot
    /// would hold the tool, which takes its own, and none would leave the heavy program unheld. Nothing is started.
    /// </summary>
    [Fact]
    public async Task ACommandRunningThisToolBesideAHeavyProgram_IsRefused_NamingBoth()
    {
        var processes = new Recording(this);
        var runtime = Open(processes, Admission(release: true));

        var ran = await RunAsync(runtime, "sh", ["-c", "dssharness help && dotnet build"]);

        Assert.Equal(
            (false, false, "the command runs 'dssharness', which takes its own slots and is never run in one, beside 'dotnet', which runs in one of this machine's process slots: run each as a command of its own"),
            (ran.Ok, ran.Ran, ran.Text));
        Assert.Equal(CommandSlots.Rule, Assert.Single(_events.All.OfType<PermissionDenied>()).Rule);
        Assert.Empty(processes.Seen);
        Assert.Equal(0, _waits);
    }

    /// <summary>
    /// The slot is given back however the program ends: a failure, a start that failed, the run's stop - never held past the
    /// program's run.
    /// </summary>
    [Theory]
    [InlineData("exit 1")]
    [InlineData("not started")]
    [InlineData("stopped")]
    public async Task TheSlot_IsGivenBack_HoweverTheProgramEnds(string ending)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var processes = new Recording(this)
        {
            Ends = ending switch
            {
                "exit 1" => () => Task.FromResult(new ProcessResult(1, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false)),
                "not started" => () => throw new ProgramStartException("dotnet", "no such program."),
                _ => async () =>
                {
                    await stop.CancelAsync();
                    throw new OperationCanceledException(stop.Token);
                },
            },
        };
        var runtime = Open(processes, Admission(release: true));

        if (ending == "stopped")
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runtime.RunAsync(Request("dotnet", ["build"]), stop.Token));
        }
        else
        {
            var ran = await RunAsync(runtime, "dotnet", ["build"]);
            var waited = _clock.Moved.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture);

            Assert.Equal(
                ending == "exit 1"
                    ? (false, true, $"exit 1, after 0.0 s; it waited {waited} s for one of this machine's process slots first; it printed nothing")
                    : (false, false, "'dotnet' could not be started: no such program"),
                (ran.Ok, ran.Ran, ran.Text));
        }

        Assert.Equal([("agent/dotnet", _queue.LocationOf(DispatchClassName.Process))], processes.Seen);
        Assert.Empty(AdmissionKit.Read(Processes));
    }

    /// <summary>
    /// The slot is the phase runner's to give back from the moment it is taken: a wait the run's stream cannot be told of as
    /// the program is about to start - a stream that cannot be written, a run stopped while its stream is full - starts
    /// nothing, and keeps no slot.
    /// </summary>
    [Theory]
    [InlineData("unwritten")]
    [InlineData("stopped")]
    public async Task TheSlot_IsGivenBack_WhereTheWaitCannotBeSaid(string how)
    {
        var processes = new Recording(this);
        var runtime = Open(processes, Admission(release: true), events: new RefusingNotices(how == "stopped"));

        if (how == "stopped")
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RunAsync(runtime, "dotnet", ["build"]));
        }
        else
        {
            var ran = await RunAsync(runtime, "dotnet", ["build"]);

            Assert.Equal((false, $"{AgentTools.RunCommand} failed: the run's stream could not be written"), (ran.Ok, ran.Text));
        }

        Assert.Equal(1, _waits);
        Assert.Empty(processes.Seen);
        Assert.Empty(AdmissionKit.Read(Processes));
    }

    /// <summary>
    /// A command given no slot in the time its machine allows is not run, its answer saying why as a not-admitted leg's line
    /// does, and nothing of it started; the slot it waited for is still the other command's.
    /// </summary>
    [Fact]
    public async Task ACommandGivenNoSlot_IsNotRun_SayingWhy()
    {
        var processes = new Recording(this);
        var runtime = Open(processes, Admission(release: false), AdmissionKit.Rule(maxWaitMinutes: 1));

        var ran = await RunAsync(runtime, "dotnet", ["build"]);

        Assert.Equal((false, false), (ran.Ok, ran.Ran));
        Assert.StartsWith("'dotnet' was not run: not admitted after ", ran.Text, StringComparison.Ordinal);
        Assert.Contains("waiting for one of this machine's 1 process slot(s), held by ", ran.Text, StringComparison.Ordinal);
        Assert.Contains($"(leg '{Other}', test, ", ran.Text, StringComparison.Ordinal);
        Assert.Empty(processes.Seen);
        Assert.Equal([Other], AdmissionKit.Read(Processes).Select(entry => entry.Leg));
    }

    /// <summary>
    /// A process already under a process slot - a test a shard started, which started the agent - takes none for its
    /// agents' commands: they run inside the unit that holds it, and asking would wait on that unit.
    /// </summary>
    [Fact]
    public async Task UnderAProcessSlot_AnAgentsHeavyCommand_TakesNone()
    {
        var processes = new Recording(this);
        var runtime = Open(processes, Admission(release: true, under: _queue.LocationOf(DispatchClassName.Process)));

        var ran = await RunAsync(runtime, "dotnet", ["build"]);

        Assert.Equal((true, "exit 0, after 0.0 s; it printed nothing"), (ran.Ok, ran.Text));
        Assert.Equal(0, _waits);
        Assert.Equal([(Other, (string?)null)], processes.Seen);
    }

    public void Dispose()
    {
        foreach (var opened in _opened)
        {
            opened.Dispose();
        }

        Held.Dispose();
        _temp.Dispose();
    }

    /// <summary>
    /// This machine's admission, every wait of which moves the clock and is counted - and, where <paramref name="release"/>
    /// says, gives the other command's slot back, so the next look finds it free.
    /// </summary>
    private LegAdmission Admission(bool release, string? under = null)
        => AdmissionKit.Admission(_queue, new ScriptedGauge(10), _clock, onWait: () =>
        {
            _waits++;

            if (release)
            {
                Held.Dispose();
            }
        }, under: under);

    private AgentToolRuntime Open(Recording processes, LegAdmission admission, AdmissionRule? rule = null, IAgentEventSink? events = null)
    {
        var ground = PolicyGrounds.Of(_worktree, [_worktree], [_worktree], [], [], []);
        var fetch = new HarnessFetch(new RunningToolDouble("1.2.3"), WebNamesDouble.AllPublic, new WebEndpoint(_ => WebEndpoint.Page("page", "text/plain")));
        var host = new AgentToolHost(_harness.FileSystem, _harness.Platform, _harness.GitClient, new PhaseRunner(processes, _harness.FileSystem, _harness.Output), _harness.ChildSessions, fetch, new RunningToolDouble("1.2.3"), TimeProvider.System)
        {
            CommandSlots = new CommandSlots(admission, (_, _) => Task.FromResult((rule ?? AdmissionKit.Rule(), (string?)"/src/mine")), _harness.FileSystem),
        };
        var runtime = host.Open(AgentRuns.Of(_step, _worktree, ground: ground), events ?? _events);

        _opened.Add(fetch);
        _opened.Add(runtime);

        return runtime;
    }

    private static Task<AgentToolCallResult> RunAsync(AgentToolRuntime runtime, string program, string[] arguments)
        => runtime.RunAsync(Request(program, arguments), Token);

    private static AgentToolCallRequest Request(string program, string[] arguments)
        => new("call_1", AgentTools.RunCommand, new JsonObject { ["program"] = program, ["args"] = JsonSerializer.SerializeToNode(arguments) }.ToJsonString());

    /// <summary>
    /// A run's stream that takes every event but a notice, on which it throws: as a stream that cannot be written does, or -
    /// where <paramref name="stopped"/> - as a run stopped while its stream is full does.
    /// </summary>
    private sealed class RefusingNotices(bool stopped) : IAgentEventSink
    {
        public ValueTask EmitAsync(AgentEvent @event)
        {
            if (@event is not Notice)
            {
                return ValueTask.CompletedTask;
            }

            if (stopped)
            {
                throw new OperationCanceledException("the run was stopped while its stream was full");
            }

            throw new IOException("the run's stream could not be written");
        }
    }

    /// <summary>
    /// A process runner that starts nothing: each command is seen as it would start - who holds the machine's process slots
    /// then, and the slot's record it is told, if any - and ends as <see cref="Ends"/> says, at once by default.
    /// </summary>
    private sealed class Recording(AgentCommandSlotsTests test) : IProcessRunner
    {
        public List<(string Holders, string? Slot)> Seen { get; } = [];

        public Func<Task<ProcessResult>> Ends { get; init; } = () => Task.FromResult(new ProcessResult(0, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false));

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            Seen.Add((
                string.Join(',', AdmissionKit.Read(test.Processes).Select(entry => entry.Leg)),
                request.Environment.TryGetValue(LegAdmission.ProcessSlotVariable, out var slot) ? slot : null));

            return Ends();
        }

        public string? FindExecutable(string command) => command;
    }
}
