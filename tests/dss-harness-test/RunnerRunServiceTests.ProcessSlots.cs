using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Processes;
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
    /// A runner's step whose words the reading cannot tell - a script whose program the shell names by what it fills in -
    /// holds one of its machine's process slots all the same, by its program's name: a wait at most, the safe side.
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
    /// A step that runs this tool beside a program that builds or runs tests is refused before any step runs, naming both:
    /// the one takes its own slots and is never run in one, the other runs only in one.
    /// </summary>
    [Fact]
    public async Task ARunnersStepRunningThisToolBesideAHeavyProgram_IsRefused_BeforeAnyStepRuns()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var steps = new StepsSeen(() => 0);
        var runner = new RunnerConfig
        {
            Phases =
            [
                new RunnerPhase { Name = "describe", Command = [TestHost.DotnetExecutable, "--info"] },
                new RunnerPhase { Name = "both", Command = ["sh", "-c", "dssharness help && dotnet build"] },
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

        public string? FindExecutable(string command) => command;
    }
}
