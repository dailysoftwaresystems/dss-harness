using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// Runs drawn from a seed, each held in every pass to the rules of the schedule written plainly (<see cref="RandomRun"/>,
/// <see cref="NothingOutOfTurn"/>) and to the run read from nothing (<see cref="NothingUnsaid"/>): what no row written for
/// one case would have thought of.
/// </summary>
public sealed class FlowRandomRunTests
{
    /// <summary>The first five hundred runs of the 2,000 <see cref="DrawnAsync"/> holds to their schedules' rules.</summary>
    /// <param name="hundred">Which hundred of the seeds.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public Task TheFirstFiveHundredRunsDrawnFromASeed_DoWhatTheirSchedulesRulesSay_InEveryPass(int hundred) => DrawnAsync(hundred);

    /// <summary>The second five hundred runs of the 2,000 <see cref="DrawnAsync"/> holds to their schedules' rules.</summary>
    /// <param name="hundred">Which hundred of the seeds.</param>
    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    public Task TheSecondFiveHundredRunsDrawnFromASeed_DoWhatTheirSchedulesRulesSay_InEveryPass(int hundred) => DrawnAsync(hundred);

    /// <summary>The third five hundred runs of the 2,000 <see cref="DrawnAsync"/> holds to their schedules' rules.</summary>
    /// <param name="hundred">Which hundred of the seeds.</param>
    [Theory]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(13)]
    [InlineData(14)]
    public Task TheThirdFiveHundredRunsDrawnFromASeed_DoWhatTheirSchedulesRulesSay_InEveryPass(int hundred) => DrawnAsync(hundred);

    /// <summary>The last five hundred runs of the 2,000 <see cref="DrawnAsync"/> holds to their schedules' rules.</summary>
    /// <param name="hundred">Which hundred of the seeds.</param>
    [Theory]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(18)]
    [InlineData(19)]
    public Task TheLastFiveHundredRunsDrawnFromASeed_DoWhatTheirSchedulesRulesSay_InEveryPass(int hundred) => DrawnAsync(hundred);

    /// <summary>
    /// A seed drives the same run every time, to the last thing its schedule did, however many threads the machine gives it
    /// and whatever else runs beside: so a seed that is red once is red whenever it is driven again. Red where anything of a
    /// run - a timer of its clock, a handoff - comes in the order threads get to it.
    /// </summary>
    /// <param name="first">The first of the seeds driven, eight in a row.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(93)]
    [InlineData(704)]
    [InlineData(1500)]
    public async Task ASeed_DrivesTheSameRun_EveryTime(int first)
    {
        const int Times = 12;
        var token = TestContext.Current.CancellationToken;
        var driven = await Task.WhenAll(Enumerable.Range(0, 8 * Times).Select(at => Task.Run(() => RandomRun.DriveAsync(first + (at % 8), new RandomRun.Met()), token)));

        for (var seed = 0; seed < 8; seed++)
        {
            var one = driven[seed].Split('\n');

            for (var time = 1; time < Times; time++)
            {
                var other = driven[(time * 8) + seed].Split('\n');
                var parts = one.Zip(other).TakeWhile(lines => lines.First == lines.Second).Count();
                Assert.True(
                    parts == one.Length && parts == other.Length,
                    $"seed {first + seed} was driven two ways, which part at line {parts}, after\n{string.Join('\n', one.Take(parts).TakeLast(6))}\none went on\n{string.Join('\n', one.Skip(parts).Take(3))}\nand the other\n{string.Join('\n', other.Skip(parts).Take(3))}");
            }
        }
    }

    /// <summary>
    /// Each of 2,000 runs drawn from a seed does, in every pass, what the rules of its schedule say: the same step drawn, the
    /// same group ended, the same redirect made and the same step started next, with as many processes, and each step that
    /// waits waiting on the same. A hundred of them start a step of every type there is, meet everything a schedule does - a
    /// round's check drawn again among it, for an update done while that check was at work withdrew an item of its list
    /// (<see cref="RandomFlow.WithdrawnAtItsCheck"/>) -, wait on everything admission may say (<see cref="RandomRun.Met.EveryWait"/>),
    /// and end in every way a session ends - so none of it goes untried; one in nine is taken up by another engine from its records, and one in five takes an update of
    /// its plan; and some walk of theirs begins with the main tree held for writing while steps reasoning in two agents' trees
    /// wait on it. Red where a round draws what was opened in it, where a group ends out of its order or twice, where a step
    /// starts beside one it meets, over a limit or with processes the limit does not leave, or before the one that waits to run
    /// alone, where a step on an agent's tree starts that a step reasoning there bars by waiting on the main tree, and where a
    /// redirect is made while a step it runs again still runs. Its tests are four, so a runner's shards can share them: each hundred is
    /// a minute and more on the slowest.
    /// </summary>
    /// <param name="hundred">Which hundred of the seeds.</param>
    private static async Task DrawnAsync(int hundred)
    {
        var met = new RandomRun.Met();

        for (var seed = hundred * 100; seed < (hundred + 1) * 100; seed++)
        {
            await RandomRun.DriveAsync(seed, met);
        }

        Assert.Equal(WorkflowStepTypes.All.Select(type => type.Type).Order(StringComparer.Ordinal), met.Types);

        Assert.Equal(Enum.GetValues<FlowTurnKind>(), met.Turns);
        Assert.Equal(RandomRun.Met.EveryWait, RandomRun.Met.EveryWait.Where(met.Waits.Contains));
        Assert.Equal([FlowRunStatus.Done, FlowRunStatus.Failed, FlowRunStatus.Paused, FlowRunStatus.Stopped], met.Ends);
        Assert.NotEqual(0, met.TakenUp);
        Assert.NotEqual(0, met.Updates);
        Assert.NotEqual(0, met.WrittenAsAWalkBegan);
        Assert.Equal(["cut", "git", "pause", "stop"], met.WentOn);
    }
}
