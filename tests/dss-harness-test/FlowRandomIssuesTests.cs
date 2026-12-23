namespace DssHarness.Tests;

/// <summary>
/// Older issues met in runs drawn from a seed (<see cref="RandomIssues"/>), held to the rules a person would state of them
/// (<see cref="OlderIssueRules"/>): the pairs and triples of triages, decisions, fixes and answers no row was written for.
/// </summary>
public sealed class FlowRandomIssuesTests
{
    /// <summary>
    /// Every run drawn ends, with no issue that stops a step left unfixed and undecided, nobody asked twice of one issue, nor of
    /// one decided or being fixed, and nothing fixed twice; it ends the same whether one engine drives it or another takes it up
    /// at every pause, and holds to the same rules where it is stopped as triages end. These seeds are the ones found red where
    /// what a triage follows was decided once and kept, for what it followed goes on; the seed is in what a failure says.
    /// </summary>
    /// <param name="seed">The seed the run is drawn from.</param>
    [Theory]
    // A join of a fix given up kept its older decision, and the run went round.
    [InlineData(2335)]
    [InlineData(2895)]

    // An asked issue followed a join that waited on it, and was lost.
    [InlineData(1509)]

    // One a person had decided on was asked again after a fix that did not hold.
    [InlineData(1675)]

    // One was asked while the fix of a repeat of it was at work.
    [InlineData(1323)]
    [InlineData(1461)]

    // A repeat that stops its step ended at a fix done before it was met, or at one never made.
    [InlineData(1148)]
    [InlineData(1168)]
    [InlineData(1305)]
    [InlineData(1700)]
    [InlineData(1802)]
    [InlineData(2607)]

    // A step stopped by a repeat did not run again once its issue was fixed.
    [InlineData(1052)]
    [InlineData(1783)]

    // Each of these went wrong in a first mend of the others.
    [InlineData(13)]
    [InlineData(61)]
    [InlineData(140)]
    [InlineData(159)]
    [InlineData(184)]
    public Task IssuesDrawnFromASeed_AreEachFixedAskedOrDecidedOnce_AndTheRunEnds(int seed) => HoldAsync([seed], takenUp: _ => true);

    /// <summary>
    /// The same of a thousand seeds each, one in ten of them taken up by other engines too: asked for by name alone
    /// (<c>--explicit on</c>), for a look at many at once after a rule of these issues changed; each thousand by its trait
    /// (<c>--filter-trait thousand=7</c>), so that many processes share them.
    /// </summary>
    /// <param name="thousand">Which thousand of the seeds.</param>
    [Theory(Explicit = true)]
    [InlineData(0, Traits = ["thousand", "0"])]
    [InlineData(1, Traits = ["thousand", "1"])]
    [InlineData(2, Traits = ["thousand", "2"])]
    [InlineData(3, Traits = ["thousand", "3"])]
    [InlineData(4, Traits = ["thousand", "4"])]
    [InlineData(5, Traits = ["thousand", "5"])]
    [InlineData(6, Traits = ["thousand", "6"])]
    [InlineData(7, Traits = ["thousand", "7"])]
    [InlineData(8, Traits = ["thousand", "8"])]
    [InlineData(9, Traits = ["thousand", "9"])]
    [InlineData(10, Traits = ["thousand", "10"])]
    [InlineData(11, Traits = ["thousand", "11"])]
    [InlineData(12, Traits = ["thousand", "12"])]
    [InlineData(13, Traits = ["thousand", "13"])]
    [InlineData(14, Traits = ["thousand", "14"])]
    [InlineData(15, Traits = ["thousand", "15"])]
    [InlineData(16, Traits = ["thousand", "16"])]
    [InlineData(17, Traits = ["thousand", "17"])]
    [InlineData(18, Traits = ["thousand", "18"])]
    [InlineData(19, Traits = ["thousand", "19"])]
    public Task ThousandsOfIssuesDrawnFromSeeds_AreEachFixedAskedOrDecidedOnce(int thousand)
        => HoldAsync(Enumerable.Range(thousand * 1000, 1000), takenUp: seed => seed % 10 == thousand % 10);

    private static async Task HoldAsync(IEnumerable<int> seeds, Func<int, bool> takenUp)
    {
        List<string> wrong = [];

        foreach (var seed in seeds)
        {
            try
            {
                var one = await RandomIssues.DriveAsync(seed, RandomIssues.Driven.ByOne);

                if (takenUp(seed))
                {
                    var resumed = await RandomIssues.DriveAsync(seed, RandomIssues.Driven.ResumedAtEachPause);
                    Assert.True(string.Equals(one, resumed, StringComparison.Ordinal), $"the issues of seed {seed} end otherwise where another engine takes the run up at every pause\n\nOne engine:\n{one}\n\nAnother at every pause:\n{resumed}");
                    _ = await RandomIssues.DriveAsync(seed, RandomIssues.Driven.StoppedAfterTriages);
                }
            }
            catch (Exception failed) when (!TestContext.Current.CancellationToken.IsCancellationRequested)
            {
                wrong.Add(failed.Message);
            }
        }

        Assert.True(wrong.Count == 0, $"{wrong.Count} of the runs went wrong:\n{string.Join('\n', wrong.Select(said => said.Split('\n')[0]))}\n\n{string.Join("\n\n", wrong.Take(40))}");
    }
}
