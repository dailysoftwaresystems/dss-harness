using System.Collections.Concurrent;
using DssHarness.Core.Build;
using DssHarness.Core.Execution;
using DssHarness.Core.Mutations;
using DssHarness.Core.Runs;

namespace DssHarness.Tests;

public sealed partial class MutationLegRunnerTests
{
    /// <summary>
    /// Each build a sweep makes - a worker's of the unmutated tree, an arm's and its paired control's, a binary's control -
    /// and each run of a binary holds one of the machine's process slots for each phase, asked of the leg's work as every
    /// unit of the sweep is, under what it builds or runs below the leg.
    /// </summary>
    [Fact]
    public async Task EachBuildAndRunOfASweep_AsksItsMachineForAProcessSlot_UnderWhatItBuildsOrRuns()
    {
        using var sweep = new Sweep { Workers = 1 };
        var slots = new ConcurrentQueue<string>();

        sweep.Builder.Before = async (build, token) =>
        {
            Assert.Null(await build.ProcessSlot!(CMakeAdapter.BuildPhase, token));
            slots.Enqueue($"{build.Leg[(LegName.Length + 1)..]}/{CMakeAdapter.BuildPhase}");
        };
        sweep.Tests.Before = async (run, token) =>
        {
            Assert.Null(await run.ProcessSlot!(token));
            slots.Enqueue($"{run.Leg[(LegName.Length + 1)..]}/{ArmTestRunner.PhaseName}");
        };

        var entry = await sweep.RunAsync([ChargeBound, DepthType]);

        Assert.Equal(LegVerdict.Passed, entry.Verdict);
        Assert.Equal([.. slots.Select(slot => UnitAdmission.HeavyProgram(slot))], sweep.Admissions.Where(unit => unit.Class == DispatchClassName.Process));
        Assert.Subset(
            new HashSet<string>(slots, StringComparer.Ordinal),
            new HashSet<string>(StringComparer.Ordinal)
            {
                $"{MutationRecords.WorkersDirectory}/1/{CMakeAdapter.BuildPhase}",
                $"{MutationRecords.ArmsDirectory}/charge-bound/{CMakeAdapter.BuildPhase}",
                $"{MutationRecords.ArmsDirectory}/charge-bound/{ArmTestRunner.PhaseName}",
                $"{MutationRecords.ArmsDirectory}/depth-type/{CMakeAdapter.BuildPhase}",
                $"{MutationRecords.ArmsDirectory}/depth-type/{MutationRecords.PairedControlDirectory}/{CMakeAdapter.BuildPhase}",
                $"{MutationRecords.ControlsDirectory}/{ChargeBound.Runner}/{CMakeAdapter.BuildPhase}",
                $"{MutationRecords.ControlsDirectory}/{ChargeBound.Runner}/{ArmTestRunner.PhaseName}",
            });
    }

    /// <summary>
    /// An arm's build its machine does not let start in the time its rule allows ends the arm not admitted - never judged on
    /// a build that never ran, nor run, and what the record holds of it stands - and stops the sweep asking, as an arm
    /// refused its own unit does: every arm left is not admitted, naming it.
    /// </summary>
    [Fact]
    public async Task AnArmsBuildNotLetStart_EndsItNotAdmitted_AndTheSweepAsksNoMore()
    {
        const string Refusal = "not admitted after 1h0m00s waiting for one of this machine's 1 process slot(s), held by another command";

        var kept = new Kept();

        using var sweep = new Sweep
        {
            Workers = 1,
            Sink = kept,
            Admit = unit => unit.Unit == $"{MutationRecords.ArmsDirectory}/charge-bound/{CMakeAdapter.BuildPhase}"
                ? Admission.Refused(new AdmissionFact(false, 3600), Refusal)
                : null,
        };

        sweep.Builder.AsksForSlots = true;

        var entry = await sweep.RunAsync([ChargeBound, ChargeFloor]);

        Assert.Equal(LegVerdict.NotAdmitted, entry.Verdict);
        Assert.Equal(
            [
                ("charge-bound", LegVerdict.NotAdmitted, $"its {CMakeAdapter.BuildPhase} phase was not let start: {Refusal}"),
                ("charge-floor", LegVerdict.NotAdmitted, $"the sweep stopped asking its machine once arm 'charge-bound' was not admitted: {Refusal}"),
            ],
            entry.Arms.Select(arm => (arm.Arm, arm.Verdict, arm.Detail)).OrderBy(arm => arm.Arm, StringComparer.Ordinal));
        Assert.DoesNotContain(sweep.Tests.Runs, run => run.Leg.StartsWith($"{LegName}/{MutationRecords.ArmsDirectory}/", StringComparison.Ordinal));
        Assert.DoesNotContain(sweep.Builder.Builds, build => build.Leg == $"{LegName}/{MutationRecords.ArmsDirectory}/charge-floor");
        Assert.All(
            new[] { "charge-bound", "charge-floor" },
            arm => Assert.True(File.Exists(Path.Combine(sweep.Records(arm), MutationRecords.ArmRecordFileName))));
        Assert.Empty(kept.Judgements);
    }
}
