using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.Runs;

namespace DssHarness.Tests;

public sealed partial class RunnerRunServiceTests
{
    /// <summary>
    /// A runner's step whose program builds or runs tests holds one of its machine's process slots for exactly its run,
    /// asked of the leg's work under the step's name and given back as it ends; a step whose program does neither asks
    /// for none.
    /// </summary>
    [Fact]
    public async Task ARunnersHeavyStep_HoldsAProcessSlotForItsRun_ALightOneNone()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var asked = new List<UnitAdmission>();
        var held = 0;
        var steps = new StepsSeen(() => held);
        var runner = new RunnerConfig
        {
            Phases =
            [
                new RunnerPhase { Name = "compile", Command = [TestHost.DotnetExecutable, "build"] },
                new RunnerPhase { Name = "describe", Command = [TestHost.DotnetExecutable, "--info"] },
            ],
        };

        var result = await Service(factory, steps).RunAsync(
            Config(),
            Request(temp, runner) with
            {
                AdmitUnit = (unit, _) =>
                {
                    asked.Add(unit);
                    held++;
                    return Task.FromResult<Admission?>(Admission.Lent(new AdmissionFact(true, 0), () => held--));
                },
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Equal([UnitAdmission.HeavyProgram("compile")], asked);
        Assert.Equal([("build", 1), ("--info", 0)], steps.Seen);
        Assert.Equal(0, held);
    }

    /// <summary>
    /// A runner's step whose program runs what the table cannot tell - a shell handed a script - holds one of its machine's
    /// process slots all the same, by its program's name: a wait at most, the safe side.
    /// </summary>
    [Fact]
    public async Task ARunnersStepTheReadingCannotTell_HoldsAProcessSlot()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var asked = new List<UnitAdmission>();
        var held = 0;
        var steps = new StepsSeen(() => held);
        var runner = new RunnerConfig
        {
            Phases = [new RunnerPhase { Name = "configured", Command = ["sh", "-c", "${CMAKE:-cmake} --build build"] }],
        };

        var result = await Service(factory, steps).RunAsync(
            Config(),
            Request(temp, runner) with
            {
                AdmitUnit = (unit, _) =>
                {
                    asked.Add(unit);
                    held++;
                    return Task.FromResult<Admission?>(Admission.Lent(new AdmissionFact(true, 0), () => held--));
                },
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Equal([UnitAdmission.HeavyProgram("configured")], asked);
        Assert.Equal([("-c", 1)], steps.Seen);
        Assert.Equal(0, held);
    }

    /// <summary>
    /// A variable a runner's env or its step's own assigns that chooses what runs and hands code (GIT_SSH_COMMAND naming
    /// ssh) makes the step's program heavy by its name, so it holds a process slot for its run; the step's own value over
    /// the runner's is what it is given, one that hands none (PAGER naming less, GIT_SSH_COMMAND naming plink) leaves a
    /// light program light, and the leg's environment is the machine's, never read so. Red where the runner's env or the
    /// step's is passed over, or the leg's read as the step's own (RunnerRunService.Place, CommandPlace.Assigned).
    /// </summary>
    [Fact]
    public async Task ARunnersStepGivenAVariableThatHandsCode_HoldsAProcessSlot()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var asked = new List<UnitAdmission>();
        var held = 0;
        var steps = new StepsSeen(() => held);
        var runner = new RunnerConfig
        {
            Env = new EnvironmentVariables { ["GIT_SSH_COMMAND"] = "ssh -i key", ["PAGER"] = "less" },
            Phases =
            [
                new RunnerPhase { Name = "fetch", Command = ["git", "fetch"] },
                new RunnerPhase
                {
                    Name = "status",
                    Command = ["git", "status"],
                    Env = new EnvironmentVariables { ["GIT_SSH_COMMAND"] = "plink" },
                },
            ],
        };

        var result = await Service(factory, steps).RunAsync(
            Config(),
            Request(temp, runner) with
            {
                LegEnvironment = new LegEnvironment(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["GIT_EXTERNAL_DIFF"] = "bash -c x" }, []),
                AdmitUnit = (unit, _) =>
                {
                    asked.Add(unit);
                    held++;
                    return Task.FromResult<Admission?>(Admission.Lent(new AdmissionFact(true, 0), () => held--));
                },
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Equal([UnitAdmission.HeavyProgram("fetch")], asked);
        Assert.Equal([("fetch", 1), ("status", 0)], steps.Seen);
        Assert.Equal(0, held);
    }

    /// <summary>
    /// A variable a step's own env assigns is read as heavy as the step starts with it, never as configured: a leg tool's
    /// run in the tree hands a SHELL naming the shell in the tree's .harness-config as that place in the call's own copy,
    /// whose path holds a blank as a copy in a tree whose path holds one does - a shell's name of more than one word hands
    /// code - so the step's light program holds a process slot for its run, and a step running this tool beside it is
    /// refused before any step runs. Red where the slot or the check before the first step reads the step's env as
    /// configured, not as handed (RunnerRunService.Place, by what RunnerRunService.Starting answers).
    /// </summary>
    /// <param name="beside">Whether the step runs this tool beside the light program, as a project's scripts its package manager runs.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARunnersStepHandedAShellAtAPathHoldingABlankThroughTheCommit_IsReadHeavyAsItStartsWithIt(bool beside)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var asked = new List<UnitAdmission>();
        var held = 0;
        var steps = new StepsSeen(() => held);
        temp.WriteFile("package.json", """{ "scripts": { "prebuild": "dssharness help", "build": "git status" } }""");
        var config = Config();
        var committed = CommittedHarness.Of(
            temp.Path,
            "c0",
            temp.Combine("committed"),
            config,
            config.Worktrees.Root,
            PathCase.Compared,
            own: temp.Combine("records of the call", "own"));
        var runner = new RunnerConfig
        {
            Phases =
            [
                new RunnerPhase
                {
                    Name = "status",
                    Command = beside ? ["npm", "run", "build"] : ["git", "status"],
                    Env = new EnvironmentVariables { ["SHELL"] = ".harness-config/tools/sh" },
                },
            ],
        };
        var request = Request(temp, runner) with
        {
            Committed = committed,
            AdmitUnit = (unit, _) =>
            {
                asked.Add(unit);
                held++;
                return Task.FromResult<Admission?>(Admission.Lent(new AdmissionFact(true, 0), () => held--));
            },
        };

        if (beside)
        {
            var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(factory, steps).RunAsync(config, request, TestContext.Current.CancellationToken));

            Assert.Equal(
                (HarnessExit.Refused, "Step 'status' of runner 'corpus' runs 'dssharness', which takes its own slots and is never run in one, beside "
                    + "'git', which runs in one of this machine's process slots: run each as a step of its own."),
                (refusal.ExitCode, refusal.Message));
            Assert.Equal((0, 0), (asked.Count, steps.Seen.Count));

            return;
        }

        var result = await Service(factory, steps).RunAsync(config, request, TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Equal([UnitAdmission.HeavyProgram("status")], asked);
        Assert.Equal([("status", 1)], steps.Seen);
        Assert.Equal(0, held);
    }

    /// <summary>
    /// A runner's heavy step its machine gives no process slot in the time its rule allows never starts: the refusal is
    /// raised, naming the step and why, for the leg to end not admitted - and no later step starts either.
    /// </summary>
    [Fact]
    public async Task ARunnersHeavyStepGivenNoSlot_StartsNothing_AndSaysWhy()
    {
        const string Refusal = "not admitted after 1h0m00s waiting for one of this machine's 1 process slot(s), held by another command";

        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var steps = new StepsSeen(() => 0);
        var runner = new RunnerConfig
        {
            Phases =
            [
                new RunnerPhase { Name = "compile", Command = [TestHost.DotnetExecutable, "build"] },
                new RunnerPhase { Name = "describe", Command = [TestHost.DotnetExecutable, "--info"] },
            ],
        };

        var refused = await Assert.ThrowsAsync<ProcessSlotRefusedException>(() => Service(factory, steps).RunAsync(
            Config(),
            Request(temp, runner) with { AdmitUnit = (_, _) => Task.FromResult<Admission?>(Admission.Refused(new AdmissionFact(false, 3600), Refusal)) },
            TestContext.Current.CancellationToken));

        Assert.Equal((Leg, "compile", $"its compile phase was not let start: {Refusal}"), (refused.Leg, refused.Phase, refused.Message));
        Assert.Equal((LegVerdict.NotAdmitted, refused.Message), Verdicts.ForFailure(refused) is { } verdict ? (verdict.Verdict, verdict.Detail) : default);
        Assert.Empty(steps.Seen);
    }

    /// <summary>
    /// A step that runs this tool beside a program that builds or runs tests - a project's scripts its package manager runs,
    /// one each - is refused before any step runs, naming both: the one takes its own slots and is never run in one, the
    /// other runs only in one.
    /// </summary>
    [Fact]
    public async Task ARunnersStepRunningThisToolBesideAHeavyProgram_IsRefused_BeforeAnyStepRuns()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var steps = new StepsSeen(() => 0);
        temp.WriteFile("package.json", """{ "scripts": { "prebuild": "dssharness help", "build": "dotnet build" } }""");
        var runner = new RunnerConfig
        {
            Phases =
            [
                new RunnerPhase { Name = "describe", Command = [TestHost.DotnetExecutable, "--info"] },
                new RunnerPhase { Name = "both", Command = ["npm", "run", "build"] },
            ],
        };

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Service(factory, steps).RunAsync(Config(), Request(temp, runner), TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.Refused, "Step 'both' of runner 'corpus' runs 'dssharness', which takes its own slots and is never run in one, beside 'dotnet', "
                + "which runs in one of this machine's process slots: run each as a step of its own."),
            (refusal.ExitCode, refusal.Message));
        Assert.Empty(steps.Seen);
    }

    /// <summary>
    /// A step that runs this tool by a project's script past a wrapper whose place or environment nobody can tell - sudo,
    /// time, pkexec - runs, asking for no process slot: what is heavy for that alone is no program beside this tool. Red
    /// where it is read as one (CommandRead.Heaviest), the step refused.
    /// </summary>
    [Theory]
    [InlineData("sudo")]
    [InlineData("time")]
    [InlineData("pkexec")]
    public async Task ARunnersStepRunningThisToolPastAWrapperNobodyCanTell_RunsWithoutAProcessSlot(string wrapper)
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var asked = new List<UnitAdmission>();
        var steps = new StepsSeen(() => 0);
        temp.WriteFile("package.json", """{ "scripts": { "legs": "dssharness test" } }""");
        var runner = new RunnerConfig { Phases = [new RunnerPhase { Name = "legs", Command = [wrapper, "npm", "run", "legs"] }] };

        var result = await Service(factory, steps).RunAsync(
            Config(),
            Request(temp, runner) with
            {
                AdmitUnit = (unit, _) =>
                {
                    asked.Add(unit);
                    return Task.FromResult<Admission?>(Admission.Lent(new AdmissionFact(true, 0), () => { }));
                },
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(LegVerdict.Passed, result.Verdict.Verdict);
        Assert.Empty(asked);
        Assert.Equal([("npm", 0)], steps.Seen);
    }

    /// <summary>
    /// A process runner that starts nothing: each step it is asked to start is seen - its first argument, and how many
    /// process slots its work held as it would have started - and passes.
    /// </summary>
    private sealed class StepsSeen(Func<int> held) : IProcessRunner
    {
        private readonly List<(string Argument, int Held)> _seen = [];

        /// <summary>Each step asked to start, in order.</summary>
        public IReadOnlyList<(string Argument, int Held)> Seen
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
                _seen.Add((request.Arguments[0], held()));
            }

            return Task.FromResult(new ProcessResult(0, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false));
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }
}
