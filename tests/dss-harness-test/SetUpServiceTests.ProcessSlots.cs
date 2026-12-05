using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.SetUps;

namespace DssHarness.Tests;

public sealed partial class SetUpServiceTests
{
    /// <summary>
    /// A typed up whose line builds or runs tests waits for one of the machine's process slots while every one is held, runs
    /// holding it - queued as the set-up and its direction, told the slot's record - and gives it back as the line ends; a
    /// typed down whose line does neither takes none, and is told none.
    /// </summary>
    [Fact]
    public async Task ATypedHeavyLine_WaitsForAProcessSlot_AndHoldsItForItsRun_ALightOneNone()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (queue, record, other, clock) = HeldByAnother(harness, temp);
        var waits = 0;
        var lines = new LinesSeen(() => string.Join(',', AdmissionKit.Read(MachineDispatchQueue.ProcessPathFor(record)).Select(entry => entry.Leg)));
        var admission = AdmissionKit.Admission(queue, new ScriptedGauge(10), clock, onWait: () =>
        {
            waits++;
            other.Dispose();
        });
        var service = Typed(harness, temp, "dotnet build", lines, admission);

        var up = await service.RunAsync(temp.Path, SetUpDirection.Up, "a", NoInputs, Token);
        var down = await service.RunAsync(temp.Path, SetUpDirection.Down, "a", NoInputs, Token);

        Assert.Equal((0, 0, 1), (up.Ran.ExitCode, down.Ran.ExitCode, waits));
        Assert.Equal(
            [("dotnet build", "set-up a up", queue.LocationOf(DispatchClassName.Process)), ("dotnet --info", string.Empty, (string?)null)],
            lines.Seen);
        Assert.Empty(AdmissionKit.Read(MachineDispatchQueue.ProcessPathFor(record)));
    }

    /// <summary>
    /// A typed up whose line builds or runs tests and is given no process slot in the time its rule allows never starts the
    /// line: the command is not-admitted, 7, saying which line and why, and the slot it waited for stays its holder's.
    /// </summary>
    [Fact]
    public async Task ATypedHeavyLineGivenNoSlot_IsNotAdmitted_NothingRun()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (queue, record, _, clock) = HeldByAnother(harness, temp);
        var lines = new LinesSeen(() => string.Empty);
        var service = Typed(harness, temp, "dotnet build", lines, AdmissionKit.Admission(queue, new ScriptedGauge(10), clock), AdmissionKit.Rule(maxWaitMinutes: 1));

        var refused = await Assert.ThrowsAsync<HarnessException>(() => service.RunAsync(temp.Path, SetUpDirection.Up, "a", NoInputs, Token));

        Assert.Equal(LegExit.NotAdmitted, refused.ExitCode);
        Assert.StartsWith("set-up 'a' up line 'dotnet build' was not let start: not admitted after ", refused.Message, StringComparison.Ordinal);
        Assert.Contains("waiting for one of this machine's 1 process slot(s), held by ", refused.Message, StringComparison.Ordinal);
        Assert.EndsWith(". Nothing was run.", refused.Message, StringComparison.Ordinal);
        Assert.Empty(lines.Seen);
        Assert.Equal(["other/s1of1"], AdmissionKit.Read(MachineDispatchQueue.ProcessPathFor(record)).Select(entry => entry.Leg));
    }

    /// <summary>
    /// A typed down whose line builds or runs tests never waits for one of the machine's process slots, nor is refused one: it
    /// takes one free at once and runs holding it, or - every one held - runs without one, saying so.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ATypedHeavyDownLine_NeverWaits_TakingAFreeSlotOrNone(bool held)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (queue, record, other, clock) = HeldByAnother(harness, temp);
        var processes = MachineDispatchQueue.ProcessPathFor(record);
        var waits = 0;
        var lines = new LinesSeen(() => string.Join(',', AdmissionKit.Read(processes).Select(entry => entry.Leg)));
        var service = Typed(harness, temp, "dotnet --info", lines, AdmissionKit.Admission(queue, new ScriptedGauge(10), clock, onWait: () => waits++), down: "dotnet build");

        if (!held)
        {
            other.Dispose();
        }

        var down = await service.RunAsync(temp.Path, SetUpDirection.Down, "a", NoInputs, Token);
        var said = harness.StandardOutput.ToString() + harness.StandardError.ToString();

        Assert.Equal((0, 0), (down.Ran.ExitCode, waits));
        Assert.Equal(
            [held ? ("dotnet build", "other/s1of1", (string?)null) : ("dotnet build", "set-up a down", queue.LocationOf(DispatchClassName.Process))],
            lines.Seen);
        Assert.Equal(
            held,
            said.Contains(
                "'dotnet build' runs without one of this machine's process slots: not admitted without a wait for one of this machine's 1 process slot(s), held by ",
                StringComparison.Ordinal));
        Assert.Equal(held ? new[] { "other/s1of1" } : Array.Empty<string>(), AdmissionKit.Read(processes).Select(entry => entry.Leg));
    }

    /// <summary>
    /// A typed up whose line runs this tool beside a program that builds or runs tests is refused before anything runs, naming
    /// both: the one takes its own slots and is never run in one, the other runs only in one.
    /// </summary>
    [Fact]
    public async Task ATypedLineRunningThisToolBesideAHeavyProgram_IsRefused_NothingRun()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var lines = new LinesSeen(() => string.Empty);
        var service = Typed(
            harness,
            temp,
            "sh -c \"dssharness help && dotnet build\"",
            lines,
            AdmissionKit.Admission(harness, temp.Combine(".state", "admission.json"), new ScriptedGauge(10), new ManualClock()));

        var refused = await Assert.ThrowsAsync<HarnessException>(() => service.RunAsync(temp.Path, SetUpDirection.Up, "a", NoInputs, Token));

        Assert.Equal(
            (HarnessExit.Refused, "set-up 'a' up line 'sh -c \"dssharness help && dotnet build\"' runs 'dssharness', which takes its own slots and is "
                + "never run in one, beside 'dotnet', which runs in one of this machine's process slots: run each as a line of its own. Nothing was run."),
            (refused.ExitCode, refused.Message));
        Assert.Empty(lines.Seen);
    }

    /// <summary>
    /// This machine's one process slot, kept in a record of the test's own and held by another command, and the queue's clock:
    /// one the test's admission moves, each wait passing at once.
    /// </summary>
    private static (MachineDispatchQueue Queue, string Record, SlotPlace Other, ManualClock Clock) HeldByAnother(HarnessFactory harness, TempDirectory temp)
    {
        var record = temp.Combine(".state", "admission.json");
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        var queue = new MachineDispatchQueue(harness.FileSystem, harness.Output, harness.Identity, record, () => 1, clock: clock, machineProcesses: () => 1);
        var other = queue.Ask("run-other", "test", "other/s1of1", "local", "/src/other", null, 1, null, "/src/other", @class: DispatchClassName.Process);

        queue.Look(other);
        return (queue, record, other, clock);
    }

    /// <summary>
    /// The service a person's up and down run by, for the set-up <c>a</c> - brought up by <paramref name="up"/>, down by
    /// <paramref name="down"/>, dotnet and sh declared - its lines started by <paramref name="lines"/>, its slots taken
    /// through <paramref name="admission"/> by <paramref name="rule"/>, or the built-in values.
    /// </summary>
    private static SetUpService Typed(HarnessFactory harness, TempDirectory temp, string up, IProcessRunner lines, LegAdmission admission, AdmissionRule? rule = null, string down = "dotnet --info")
    {
        var config = new HarnessConfig
        {
            Tools = { new ToolConfig { Name = "dotnet" }, new ToolConfig { Name = "sh" } },
            SetUp = { ["a"] = new SetUpConfig { Up = up, Down = down } },
        };

        return new SetUpService(
            HostDoubles.Loader(config, temp.Path, temp.Path),
            lines,
            harness.Platform,
            new ActionToolPolicy(harness.Platform),
            HostDoubles.Floors(harness.Platform, harness.ProcessRunner),
            Holds(harness, temp),
            harness.Output,
            new CommandSlots(admission, (_, _) => Task.FromResult((rule ?? AdmissionKit.Rule(), (string?)"/src/mine")), harness.FileSystem));
    }

    /// <summary>
    /// A process runner that starts nothing: each line it is asked to start is seen - its words as one line, who held the
    /// machine's process slots as it would have started, and the slot's record it is told - and passes.
    /// </summary>
    private sealed class LinesSeen(Func<string> holders) : IProcessRunner
    {
        private readonly List<(string Line, string Holders, string? Slot)> _seen = [];

        /// <summary>Each line asked to start, in order.</summary>
        public IReadOnlyList<(string Line, string Holders, string? Slot)> Seen
        {
            get
            {
                lock (_seen)
                {
                    return [.. _seen];
                }
            }
        }

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            lock (_seen)
            {
                _seen.Add((
                    $"{CommandAnalysis.Name(request.FileName)} {string.Join(' ', request.Arguments)}",
                    holders(),
                    request.Environment.GetValueOrDefault(LegAdmission.ProcessSlotVariable)));
            }

            return Task.FromResult(new ProcessResult(0, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false));
        }

        public string? FindExecutable(string command) => command;
    }
}
