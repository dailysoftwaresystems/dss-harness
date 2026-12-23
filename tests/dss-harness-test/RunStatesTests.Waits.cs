using DssHarness.Core.Execution;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;

namespace DssHarness.Tests;

public sealed partial class RunStatesTests
{
    /// <summary>
    /// How long each leg was held back by its machine is told by what it waited on, once the wait ended: a wait whose cause
    /// changes is told of each; a unit's wait counts while nothing else of its leg runs, whatever slot the leg itself holds, and
    /// not beside a unit that runs; one still going on is told as waiting alone; and what a leg waited before it was turned
    /// away is told with its line. Red where a unit's wait beside a running one is counted (LegHold.Held), where the leg's own
    /// slot hides its units' waits, or where a wait is lost as its cause changes.
    /// </summary>
    [Fact]
    public async Task WhatEachLegWaitedToBeLetStart_IsToldByCause()
    {
        using var kept = new Kept();

        await kept.ClaimAsync();
        kept.Log.Placed([new("native", false), new("wsl", true)]);

        Told("native", "native", AdmissionStage.Memory, then: 0);
        Told("wsl", "wsl", AdmissionStage.Queue, then: 30);
        Told("wsl", "wsl", AdmissionStage.Memory, then: 19);
        Told("native", "native", AdmissionStage.Taken, then: 5);

        // The leg holds its own slot meanwhile, which runs nothing while its units ask.
        Told("native", "native/a", AdmissionStage.Queue, then: 4);
        Told("native", "native/a", AdmissionStage.Taken, then: 6);
        Told("native", "native/b", AdmissionStage.Queue, then: 3);
        Told("native", "native/a", AdmissionStage.Ended, then: 2);
        Told("native", "native/b", AdmissionStage.Taken, then: 1);

        var running = kept.States.Read(kept.Directory);

        Assert.Equal(
            [("native", AdmissionStage.Memory, 49d), ("native", AdmissionStage.Queue, 6d), ("wsl", AdmissionStage.Queue, 30d)],
            running.Legs.SelectMany(leg => leg.Waited).Select(wait => (wait.Leg, wait.Stage, wait.Seconds)));
        Assert.Contains("  waited to be let start: 49s for memory, 6s in the queue", RunStateReports.Lines(running, path => path));
        Assert.Equal(
            """[{"for":"memory","seconds":49},{"for":"queue","seconds":6}]""",
            RunStateReports.Node(running, path => path)["legs"]![0]!["waited"]!.ToJsonString());

        kept.Log.Ended(new LegEntry { Leg = "wsl", Verdict = LegVerdict.NotAdmitted, Detail = "no memory" });

        Assert.Equal(
            [(AdmissionStage.Queue, 30d), (AdmissionStage.Memory, 40d)],
            kept.States.Read(kept.Directory).Legs[1].Waited.Select(wait => (wait.Stage, wait.Seconds)));

        // What is told of it after it ended counts no more, as it holds no step back (LegHold.Tell).
        Told("wsl", "wsl", AdmissionStage.Queue, then: 7);
        Told("wsl", "wsl", AdmissionStage.Taken, then: 0);
        Assert.Equal([30d, 40d], kept.States.Read(kept.Directory).Legs[1].Waited.Select(wait => wait.Seconds));

        void Told(string leg, string asking, AdmissionStage stage, int then)
        {
            kept.Log.Admitting(leg, asking, new AdmissionTold(stage));
            kept.Clock.Advance(TimeSpan.FromSeconds(then));
        }
    }

    /// <summary>
    /// What the legs of a run waited is read in work linear in its record: 10, 1,000 and 100,000 units of one leg that wait at
    /// once. Red where what holds the leg back is looked for among all that asks at each line.
    /// </summary>
    [Fact]
    public void WhatALegWaited_IsRead_InWorkLinearInTheRecord()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                RunLogLine[] lines =
                [
                    .. Enumerable.Range(0, size).Select(unit => Line(unit, AdmissionStage.Queue, at: 1)),
                    .. Enumerable.Range(0, size).Select(unit => Line(unit, AdmissionStage.Taken, at: 3)),
                ];

                return () => Assert.Equal([new LegWait("native", AdmissionStage.Queue, 2)], LegWaits.Summed(LegWaits.Of(lines)));
            },
            "what a leg waited");

    private static RunLogLine Line(int unit, AdmissionStage stage, double at)
        => new() { Kind = RunLogKind.Admitting, Seconds = at, Leg = "native", Asking = $"native/{unit}", Told = new AdmissionTold(stage) };
}
