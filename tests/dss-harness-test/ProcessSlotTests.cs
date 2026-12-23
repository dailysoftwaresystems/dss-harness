using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Runs;
using DssHarness.Core.Testing;

namespace DssHarness.Tests;

/// <summary>
/// A heavy program a leg runs whole holds one of its machine's process slots for exactly its run, by the one owner of
/// running a program (<see cref="PhaseRequest.ProcessSlot"/>): taken before anything of it is written, told to it, given back
/// however it ends - each phase of a leg's build, and its tests where they are not split.
/// </summary>
public sealed class ProcessSlotTests : IDisposable
{
    /// <summary>Why a test's machine does not let a phase start.</summary>
    private const string Refusal = "not admitted after 1m00s waiting for one of this machine's 1 process slot(s), held by another command";

    private const string Fixture = "corpus/sample.txt";

    private readonly TempDirectory _temp = new();
    private readonly HarnessFactory _harness = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// The phase's slot is taken before its program starts, its record told to the program beside the phase's own
    /// environment, and given back once - whether the program passed, failed, could not be started or was stopped.
    /// </summary>
    [Theory]
    [InlineData("exit 0")]
    [InlineData("exit 1")]
    [InlineData("not started")]
    [InlineData("stopped")]
    public async Task APhasesProcessSlot_IsHeldForExactlyItsProgramsRun_HoweverItEnds(string ending)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var (held, given) = (0, 0);
        var seen = new List<(int Held, string? Slot, string? From)>();
        var phases = new PhaseRunner(
            new Starting(async request =>
            {
                seen.Add((held, Variable(request, LegAdmission.ProcessSlotVariable), Variable(request, "FROM")));

                switch (ending)
                {
                    case "not started":
                        throw new ProgramStartException("cmake", "no such program.");
                    case "stopped":
                        await stop.CancelAsync();
                        throw new OperationCanceledException(stop.Token);
                    default:
                        return new ProcessResult(ending == "exit 0" ? 0 : 1, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false);
                }
            }),
            _harness.FileSystem,
            _harness.Output);
        var phase = Phase() with
        {
            ProcessSlot = _ =>
            {
                held++;
                return Task.FromResult<Admission?>(Taken("linux/build", () => (held, given) = (held - 1, given + 1)));
            },
        };

        switch (ending)
        {
            case "not started":
                await Assert.ThrowsAsync<ProgramStartException>(() => phases.RunAsync(phase, stop.Token));
                break;
            case "stopped":
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => phases.RunAsync(phase, stop.Token));
                break;
            default:
                Assert.Equal(ending == "exit 0" ? 0 : 1, (await phases.RunAsync(phase, stop.Token)).ExitCode);
                break;
        }

        Assert.Equal([(1, "the record of its slot", "the leg")], seen);
        Assert.Equal((0, 1), (held, given));
    }

    /// <summary>A phase its machine does not let start starts nothing and writes no log: the refusal is raised, saying why.</summary>
    [Fact]
    public async Task APhaseNotGivenItsSlot_StartsNothing_WritesNoLog_AndSaysWhy()
    {
        var started = 0;
        var phases = new PhaseRunner(
            new Starting(_ =>
            {
                started++;
                return Task.FromResult(Passed());
            }),
            _harness.FileSystem,
            _harness.Output);
        var phase = Phase() with { ProcessSlot = _ => Task.FromResult<Admission?>(Admission.Refused(new AdmissionFact(false, 0), Refusal)) };

        var refused = await Assert.ThrowsAsync<ProcessSlotRefusedException>(() => phases.RunAsync(phase, Token));

        Assert.Equal(("linux", "build", Refusal, $"its build phase was not let start: {Refusal}"), (refused.Leg, refused.Phase, refused.Refusal, refused.Message));
        Assert.Equal(0, started);
        Assert.False(File.Exists(phase.LogFile));
    }

    /// <summary>
    /// What a phase tells as its program is about to start is told once its slot is held - given that slot - and never
    /// while it waits; whatever it throws ends the phase there: its program never started, and its slot given back, once.
    /// </summary>
    [Fact]
    public async Task APhasesStart_IsToldOnceItsSlotIsHeld_AndWhatItThrowsGivesTheSlotBack()
    {
        var (held, given, started) = (0, 0, 0);
        Admission? taken = null;
        (int Held, Admission? Slot)? told = null;
        var phases = new PhaseRunner(
            new Starting(_ =>
            {
                started++;
                return Task.FromResult(Passed());
            }),
            _harness.FileSystem,
            _harness.Output);
        var phase = Phase() with
        {
            ProcessSlot = _ =>
            {
                held++;
                taken = Taken("linux/build", () => (held, given) = (held - 1, given + 1));
                return Task.FromResult<Admission?>(taken);
            },
            Starting = (slot, _) =>
            {
                told = (held, slot);
                throw new IOException("the run's stream could not be written");
            },
        };

        var thrown = await Assert.ThrowsAsync<IOException>(() => phases.RunAsync(phase, Token));

        Assert.Equal("the run's stream could not be written", thrown.Message);
        Assert.Equal((1, taken), told!.Value);
        Assert.Equal((0, 1, 0), (held, given, started));
    }

    /// <summary>A phase whose slot is none - asked of no machine - runs as every phase always has, told no record.</summary>
    [Fact]
    public async Task APhaseGivenNoSlot_IsToldNone()
    {
        var seen = new List<(string? Slot, string? From)>();
        var phases = new PhaseRunner(
            new Starting(request =>
            {
                seen.Add((Variable(request, LegAdmission.ProcessSlotVariable), Variable(request, "FROM")));
                return Task.FromResult(Passed());
            }),
            _harness.FileSystem,
            _harness.Output);

        await phases.RunAsync(Phase() with { ProcessSlot = _ => Task.FromResult<Admission?>(null) }, Token);

        Assert.Equal([((string?)null, "the leg")], seen);
    }

    /// <summary>
    /// Every command that builds a leg makes its build through its work, which asks its machine for a process slot for each
    /// phase, by the phase's name - of the process class, saying nothing of one taken without a wait.
    /// </summary>
    [Fact]
    public async Task ALegsBuild_AsksItsWorkForAProcessSlot_ForEachPhase()
    {
        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Legs = { ["native"] = new LegConfig { Os = _harness.Platform.PlatformKey, Processor = _harness.Platform.Processor, Config = "debug" } },
        };
        var variant = new VariantKey("x86_64", "gcc", "debug", null);
        var host = new HostReport { Host = HostId.Local, Os = _harness.Platform.PlatformKey, Processor = _harness.Platform.Processor };
        var asked = new List<UnitAdmission>();
        var work = new LegWork(
            new PlacedLeg("native", config.Legs["native"], host, new ProjectConfig { Name = "app", Type = "cmake", Path = "." }, variant, _temp.Path, _temp.Path, variant.DirectoryUnder(_temp.Path), new LocalHostConfig(), Emulated: false),
            new HarnessContext(new HarnessLayout(_temp.Path, _temp.Path), config),
            RunId.New(),
            _temp.Combine("runs", "r1"),
            Time: false)
        {
            AdmitUnit = (unit, _) =>
            {
                asked.Add(unit);
                return Task.FromResult<Admission?>(null);
            },
        };

        var slotOf = work.BuildRequest().ProcessSlot!;

        Assert.Null(await slotOf(CMakeAdapter.ConfigurePhase, Token));
        Assert.Null(await slotOf(CMakeAdapter.BuildPhase, Token));
        Assert.Equal([UnitAdmission.HeavyProgram(CMakeAdapter.ConfigurePhase), UnitAdmission.HeavyProgram(CMakeAdapter.BuildPhase)], asked);
        Assert.Equal((DispatchClassName.Process, false), (asked[0].Class, asked[0].SaysAdmittedAtOnce));
    }

    /// <summary>
    /// A leg's tests that are not split wait for one of their machine's process slots while every one is held, run holding
    /// it - named for their phase, its record told to their runner - and give it back as they end; the leg's line says the
    /// wait and nothing of a slot taken at once.
    /// </summary>
    [Fact]
    public async Task ALegsTestsNotSplit_WaitForAProcessSlot_AndHoldItWhileTheyRun()
    {
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        var record = _temp.Combine("state", "admission.json");
        var queue = new MachineDispatchQueue(_harness.FileSystem, _harness.Output, _harness.Identity, record, () => 1, clock: clock, machineProcesses: () => 1);
        var other = queue.Ask("run-other", "test", "other/s1of1", "local", "/src/other", null, 1, null, "/src/other", @class: DispatchClassName.Process);
        var waits = 0;
        var said = new List<string>();
        var asked = new List<UnitAdmission>();

        queue.Look(other);

        var admission = AdmissionKit.Admission(queue, new ScriptedGauge(10), clock, onWait: () =>
        {
            waits++;
            other.Dispose();
            AdmissionKit.Dated(MachineDispatchQueue.ProcessPathFor(record));
        });
        var tests = new Tests(this, () => [.. AdmissionKit.Read(MachineDispatchQueue.ProcessPathFor(record)).Select(entry => entry.Leg)]);

        var result = await tests.RunAsync(
            async (unit, token) =>
            {
                asked.Add(unit);

                return await admission.AdmitAsync(
                    new AdmissionRequest(AdmissionKit.Rule(), "run-mine", "test", $"{Leg}/{unit.Unit}", "local", _temp.Path, null, said.Add, Repository: "/src/mine")
                    {
                        Class = unit.Class,
                        SaysAdmittedAtOnce = unit.SaysAdmittedAtOnce,
                    },
                    token);
            });

        Assert.Equal((LegVerdict.Passed, (int?)3), (result.Verdict.Verdict, result.Entry.TestCount));
        Assert.Equal([UnitAdmission.HeavyProgram(TestService.DefaultPhaseName)], asked);
        Assert.Equal(1, waits);
        Assert.Equal([($"{Leg}/{TestService.DefaultPhaseName}", queue.LocationOf(DispatchClassName.Process))], tests.Seen);
        Assert.Equal($"admitted after {LedgerReport.FormatDuration(clock.Moved)}", said[^1]);
        Assert.Empty(AdmissionKit.Read(MachineDispatchQueue.ProcessPathFor(record)));
    }

    /// <summary>
    /// A leg's tests not given a process slot in the time their machine's rule allows never start: the leg is not admitted,
    /// saying why, with no count and nothing kept of a failure.
    /// </summary>
    [Fact]
    public async Task ALegsTestsGivenNoSlot_AreNotAdmitted_NothingStarted()
    {
        var tests = new Tests(this, () => []);

        var result = await tests.RunAsync((_, _) => Task.FromResult<Admission?>(Admission.Refused(new AdmissionFact(false, 0), Refusal)));

        Assert.Equal(
            (LegVerdict.NotAdmitted, $"its {TestService.DefaultPhaseName} phase was not let start: {Refusal}", (int?)null),
            (result.Verdict.Verdict, result.Verdict.Detail, result.Entry.TestCount));
        Assert.Null(result.Entry.KeptOnFailure);
        Assert.Empty(tests.Seen);
    }

    /// <summary>
    /// A heavy program's process slot taken without a wait is said nowhere - a leg's line would otherwise carry an
    /// "admitted at once" for each of its phases - while a unit that says its admission, as a shard does, still says it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AProcessSlotTakenWithoutAWait_IsSaidOnlyWhereItsUnitSaysItsAdmission(bool says)
    {
        var admission = AdmissionKit.Admission(_harness, _temp.Combine("state", "admission.json"), new ScriptedGauge(10), new ManualClock(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero)));
        var said = new List<string>();
        string[] expected = says ? ["admitted at once"] : [];

        using var taken = await admission.AdmitAsync(
            new AdmissionRequest(AdmissionKit.Rule(), "run-mine", "test", $"{Leg}/{TestService.DefaultPhaseName}", "local", _temp.Path, null, said.Add, Repository: "/src/mine")
            {
                Class = DispatchClassName.Process,
                SaysAdmittedAtOnce = says,
            },
            Token);

        Assert.Equal((true, 0d), (taken.Fact.Admitted, taken.Fact.WaitedSeconds));
        Assert.Equal(expected, said);
    }

    /// <summary>
    /// A leg's process on another machine asks for a heavy program's slot by a note of the shards' kind naming the program -
    /// one slot, never more, saying why the program is heavy where it says - and the note says the ask has ended as a shards'
    /// ask's does; any other shape is no note. Red where why is not written or not read (ShardsNote).
    /// </summary>
    [Fact]
    public void AProgramsAsk_IsANoteOfOneSlotNamingIt()
    {
        var asking = new ShardsNote("ask", 1, new HostProcess(7), "build");
        var atOnce = asking with { AtOnce = true };
        var saying = atOnce with { Why = "'npm' is heavy by its name, for its package.json does not read" };

        Assert.Equal(asking, ShardsNote.Read(asking.Write()));
        Assert.Equal(atOnce, ShardsNote.Read(atOnce.Write()));
        Assert.Equal(saying, ShardsNote.Read(saying.Write()));
        Assert.DoesNotContain("atOnce", asking.Write(), StringComparison.Ordinal);
        Assert.DoesNotContain("why", atOnce.Write(), StringComparison.OrdinalIgnoreCase);
        Assert.Null(ShardsNote.Read((asking with { Why = string.Empty }).Write()));
        Assert.Null(ShardsNote.Read(new ShardsNote("ask", 1, new HostProcess(7)) { Why = "why" }.Write()));
        Assert.Null(ShardsNote.Read(new ShardsNote("ask") { Why = "why" }.Write()));
        Assert.Null(ShardsNote.Read(new ShardsNote("ask", 1, new HostProcess(7)) { AtOnce = true }.Write()));
        Assert.Null(ShardsNote.Read((asking with { AtOnce = false }).Write()));
        Assert.Equal(new ShardsNote("ask"), ShardsNote.Read(new ShardsNote("ask").Write()));
        Assert.Null(ShardsNote.Read(new ShardsNote("ask", 2, new HostProcess(7), "build").Write()));
        Assert.Null(ShardsNote.Read(new ShardsNote("ask", 1, new HostProcess(7), string.Empty).Write()));
        Assert.Null(ShardsNote.Read(new ShardsNote("ask", null, null, "build").Write()));
    }

    /// <summary>
    /// A heavy program's ask of a leg a WSL distribution runs is served by what holds this machine's process slot for it -
    /// named for the program, waited for, or taken free at once or not at all where the ask says so, saying why the program
    /// is heavy where the ask says - answered with the one slot; and the slot is held until the ask ends, then given back
    /// once. Red where the ask's why is not handed on (DispatchedShards).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AProgramsAsk_IsServedByItsOwnHold_UntilItEnds(bool atOnce)
    {
        var asked = new List<UnitAdmission>();
        var given = 0;
        var answered = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var shards = new DispatchedShards((_, _) => throw new InvalidOperationException("no shard is asked for"), agentEnded: null, Token)
        {
            ForShards = false,
            Programs = (unit, _) =>
            {
                var held = new ShardsHeld(1);

                asked.Add(unit);
                Assert.True(held.Took(Admission.Lent(new AdmissionFact(true, 0), () => given++)));
                return Task.FromResult(held);
            },
        };

        var asking = new ShardsNote("ask", 1, new HostProcess(7), "build", atOnce ? true : null, "'npm' is heavy by its name").Write();

        // A note taken as an ask is answered whatever comes of it - with what was held, or why nothing was - so its answer
        // is waited for only once the note is known to be one.
        Assert.NotNull(ShardsNote.Read(asking));
        shards.Told(asking, (_, said) => answered.TrySetResult(said));

        Assert.Equal(new ShardsLet(1).Write(), await answered.Task);
        Assert.Equal([UnitAdmission.HeavyProgram("build", waits: !atOnce, why: "'npm' is heavy by its name")], asked);
        Assert.Equal(["'npm' is heavy by its name"], asked.Select(unit => unit.Why));
        Assert.Equal(0, given);

        shards.Told(new ShardsNote("ask").Write(), (_, _) => { });
        await shards.EndedAsync();

        Assert.Equal(1, given);
        shards.ThrowIfFailed();
    }

    /// <summary>A phase given no process slot comes to not-admitted, wherever its work's failure is read, saying which phase and why.</summary>
    [Fact]
    public void APhaseGivenNoSlot_ComesToNotAdmitted()
        => Assert.Equal(
            (LegVerdict.NotAdmitted, $"its build phase was not let start: {Refusal}"),
            Verdicts.ForFailure(new ProcessSlotRefusedException("linux", "build", Refusal)) is { } reached ? (reached.Verdict, reached.Detail) : default);

    public void Dispose() => _temp.Dispose();

    private const string Leg = "win-msvc-release";

    /// <summary>A build phase of the leg <c>linux</c>, its log in the test's directory, its own environment one variable.</summary>
    private PhaseRequest Phase() => new()
    {
        Leg = "linux",
        Phase = "build",
        FileName = "cmake",
        Arguments = ["--build", "build"],
        LogFile = _temp.Combine("logs", "build.log"),
        Environment = new Dictionary<string, string?>(StringComparer.Ordinal) { ["FROM"] = "the leg" },
    };

    /// <summary>A process slot taken in a queue of the test's own, its record named for the test, telling <paramref name="givenBack"/> as it is given back.</summary>
    private Admission Taken(string unit, Action givenBack)
    {
        var queue = new MachineDispatchQueue(_harness.FileSystem, _harness.Output, _harness.Identity, _temp.Combine("queue", $"{Guid.NewGuid():N}.json"));

        return Admission.Taken(
            queue.Ask("run", "build", unit, "local", _temp.Path, null, 1, @class: DispatchClassName.Process),
            new AdmissionFact(true, 0, Record: "the record of its slot"),
            TimeProvider.System,
            givenBack);
    }

    private static ProcessResult Passed() => new(0, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false);

    private static string? Variable(ProcessRequest request, string name) => request.Environment.TryGetValue(name, out var value) ? value : null;

    /// <summary>A process runner that starts nothing: each command is handed to <paramref name="start"/>, which answers for it.</summary>
    private sealed class Starting(Func<ProcessRequest, Task<ProcessResult>> start) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default) => start(request);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }

    /// <summary>
    /// A leg's tests not split into shards, whose runner is a double: each process is seen as it would start - who holds the
    /// machine's process slots then, and the slot's record it is told - and passes, saying it ran three tests.
    /// </summary>
    private sealed class Tests(ProcessSlotTests test, Func<IReadOnlyList<string>> holders) : IProcessRunner
    {
        public List<(string Holders, string? Slot)> Seen { get; } = [];

        public Task<TestLegResult> RunAsync(Func<UnitAdmission, CancellationToken, Task<Admission?>> admit)
        {
            var harness = test._harness;

            test._temp.WriteFile(Fixture, "fixture");

            return new TestService(
                    new PhaseRunner(this, harness.FileSystem, harness.Output),
                    new InputFingerprint(harness.FileSystem, harness.Platform, harness.Output),
                    new ProcessSampler(new QuietProcessTable(), harness.Platform, harness.Output),
                    harness.FileSystem,
                    harness.GitClient,
                    harness.Output,
                    null,
                    new ManualClock())
                .RunAsync(
                    new HarnessConfig { Defaults = new HarnessDefaults { StallSeconds = 0, ProcessSampleSeconds = 0, TestCores = 6 } },
                    new TestRequest
                    {
                        Leg = Leg,
                        TreeRoot = test._temp.Path,
                        BuildDirectory = test._temp.Combine("build", "x86_64-msvc-release"),
                        RunDirectory = test._temp.Combine(".harness-config", "runs", "20261202-120000-0a1b2c3d"),
                        LegSettings = new LegConfig
                        {
                            Os = PlatformNames.Windows,
                            Processor = PlatformNames.X64,
                            Config = "release",
                            Test = new TestConfig
                            {
                                All = new TestInvocation
                                {
                                    Runner = "suite",
                                    Args = ["{resultsDir}"],
                                    SuccessPattern = "suite output",
                                    CountPattern = @"ran (\d+) tests",
                                },
                            },
                        },
                        PlatformKey = PlatformNames.Windows,
                        Inputs = [Fixture],
                        LegEnvironment = LegEnvironment.None,
                        AdmitUnit = admit,
                    },
                    Token);
        }

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            Seen.Add((string.Join(',', holders()), Variable(request, LegAdmission.ProcessSlotVariable)));
            request.OnOutputLine?.Invoke("suite output");
            request.OnOutputLine?.Invoke("ran 3 tests");

            return Task.FromResult(new ProcessResult(0, string.Empty, string.Empty, TimeSpan.FromSeconds(4), TimedOut: false));
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }
}
