using DssHarness.Core.Build;
using DssHarness.Core.Execution;

namespace DssHarness.Tests;

public sealed partial class BuildServiceTests
{
    /// <summary>Why a test's machine does not let a phase start.</summary>
    private const string NoSlot = "not admitted after 1m00s waiting for one of this machine's 1 process slot(s), held by another command";

    /// <summary>
    /// Each phase of a build holds one of its machine's process slots for exactly its run, asked by the phase's name as it is
    /// about to start, told to it, and given back as it ends.
    /// </summary>
    [Fact]
    public async Task EachPhaseOfABuild_HoldsAProcessSlot_ForExactlyItsRun()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var request = Request(temp, outputs: ["bin/app.dll"]);
        var (_, factory) = await TrackedWithFactoryAsync(temp, token);
        var queue = new MachineDispatchQueue(factory.FileSystem, factory.Output, factory.Identity, temp.Combine("state", "admission.json"));
        var asked = new List<string>();
        var held = 0;
        var seen = new List<(int Held, string? Slot)>();
        var phases = new Seeing(started => seen.Add((held, started.Environment.TryGetValue(LegAdmission.ProcessSlotVariable, out var slot) ? slot : null)));

        var built = await Service(factory, exitCode: 0, phases: phases, leaves: [Path.Combine("bin", "app.dll")]).BuildAsync(
            Config(),
            request with
            {
                ProcessSlot = (phase, _) =>
                {
                    asked.Add(phase);
                    held++;

                    return Task.FromResult<Admission?>(Admission.Taken(
                        queue.Ask("run", "build", $"{Leg}/{phase}", "local", temp.Path, null, 1, @class: DispatchClassName.Process),
                        new AdmissionFact(true, 0, Record: "the record of its slot"),
                        TimeProvider.System,
                        () => held--));
                },
            },
            token);

        Assert.Equal(LegVerdict.Passed, built.Verdict.Verdict);
        Assert.Equal([BuildAdapters.BuildPhase], asked);
        Assert.Equal([(1, "the record of its slot")], seen);
        Assert.Equal(0, held);
    }

    /// <summary>
    /// A phase its machine gives no process slot in the time its rule allows never runs, and the build ends not admitted,
    /// saying which phase and why - and carrying the refusal, for what judges a build not to judge one that never ran.
    /// </summary>
    [Fact]
    public async Task APhaseGivenNoProcessSlot_EndsTheBuildNotAdmitted_ThePhaseNeverRun()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var request = Request(temp, outputs: ["bin/app.dll"]);
        var (_, factory) = await TrackedWithFactoryAsync(temp, token);
        var phases = new Seeing(_ => { });

        var built = await Service(factory, exitCode: 0, phases: phases, leaves: [Path.Combine("bin", "app.dll")]).BuildAsync(
            Config(),
            request with { ProcessSlot = (_, _) => Task.FromResult<Admission?>(Admission.Refused(new AdmissionFact(false, 0), NoSlot)) },
            token);

        Assert.Equal(
            (LegVerdict.NotAdmitted, $"its {BuildAdapters.BuildPhase} phase was not let start: {NoSlot}"),
            (built.Verdict.Verdict, built.Verdict.Detail));
        Assert.Equal((BuildAdapters.BuildPhase, NoSlot), (built.NotLetStart?.Phase, built.NotLetStart?.Refusal));
        Assert.Empty(phases.Started);
    }
}
