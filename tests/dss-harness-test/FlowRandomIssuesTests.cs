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
    /// They are asked by four tests, which a runner's shards can share, for each seed is four whole runs.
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

    // An ask was taken in by a join that waited on an issue nothing fixed after, and nobody was asked.
    [InlineData(21162)]
    [InlineData(21254)]

    // A question was withdrawn for a fix that nothing had been sent to.
    [InlineData(21011)]
    [InlineData(21066)]

    // What a person had ignored was fixed, for the title of an issue a triage alone had listed.
    [InlineData(21097)]
    [InlineData(21209)]

    // Two titles were one issue for the session that heard it said, and two for the next.
    [InlineData(21012)]
    [InlineData(21403)]
    [InlineData(21421)]

    // A step two issues stopped was left as it ended, the one fixed and a plan made of the other after.
    [InlineData(23298)]

    // The same, the fix of the other given up by a person.
    [InlineData(25553)]
    [InlineData(25855)]

    // What a person had ignored was fixed for a join that came after the fix it joined.
    [InlineData(24163)]

    // One is asked of while a join of it waits for a triage that is answering still.
    [InlineData(24050)]

    // An ask followed a join whose issue, triaged again after its fix was given up, could not be proved.
    [InlineData(34411)]

    // A question stood beside the fix of its cause, which a later join of it named.
    [InlineData(36083)]
    [InlineData(37320)]

    // A join of a join is of the cause that one's fix mended.
    [InlineData(37780)]

    // Six more of these kinds, each found on another machine.
    [InlineData(28598)]
    [InlineData(28675)]
    [InlineData(29039)]
    [InlineData(29152)]
    [InlineData(30032)]
    [InlineData(31331)]

    // Found among thirty thousand on a third machine: an ask whose cause a person had a workaround built of, one that came to
    // follow what was only put off, a fix that waited started past what a person had ignored, a fix a person gave one visit more.
    [InlineData(41186)]
    [InlineData(58610)]
    [InlineData(58624)]
    [InlineData(60513)]
    [InlineData(63790)]
    [InlineData(67766)]
    [InlineData(41092)]
    [InlineData(59729)]
    [InlineData(67504)]

    // A step whose issue a person had planned was told to go on, and stays so where that issue is fixed under another title later.
    [InlineData(50182)]
    [InlineData(53218)]

    // A repeat of an issue whose own triage was answering still.
    [InlineData(23171)]
    [InlineData(23648)]
    public Task TheFirstIssuesDrawnFromASeed_AreEachFixedAskedOrDecidedOnce_AndTheRunEnds(int seed) => HoldAsync([seed], takenUp: _ => true);

    /// <summary>The same of the second of the seeds found red (<see cref="TheFirstIssuesDrawnFromASeed_AreEachFixedAskedOrDecidedOnce_AndTheRunEnds"/>).</summary>
    /// <param name="seed">The seed the run is drawn from.</param>
    [Theory]
    // Found among a hundred thousand on a third machine, in the code before the mends of those above.
    [InlineData(110817)]
    [InlineData(116473)]
    [InlineData(117557)]
    [InlineData(121018)]
    [InlineData(136450)]
    [InlineData(139834)]
    [InlineData(73078)]
    [InlineData(76018)]
    [InlineData(87434)]
    [InlineData(88401)]
    [InlineData(93790)]
    [InlineData(95054)]
    [InlineData(102388)]
    [InlineData(124654)]
    [InlineData(112867)]
    [InlineData(123101)]
    [InlineData(115556)]
    [InlineData(133188)]
    [InlineData(91331)]

    // The same, on a fourth: one step not run again after a cut among the run's writes, and five more.
    [InlineData(200650)]
    [InlineData(203866)]
    [InlineData(209245)]
    [InlineData(210398)]
    [InlineData(210950)]
    [InlineData(214744)]

    // A join of a join that was given a fix of its own goes with that fix; and a question of one once joined to another stands
    // while that other is fixed again.
    [InlineData(301283)]
    [InlineData(310400)]
    [InlineData(315164)]
    [InlineData(323083)]
    [InlineData(372387)]
    [InlineData(306858)]
    [InlineData(327972)]
    [InlineData(391198)]
    [InlineData(395698)]
    [InlineData(394024)]

    // What the run tells and counts of a join whose own fix was given up went on with the issue it had joined.
    [InlineData(34817)]

    // What a run tells of its issues at a pause is what the next session tells: one repeats an issue whose bound was answered and
    // whose visit waits for its turn, and one's workaround was built as its solution was to follow.
    [InlineData(101051)]
    [InlineData(105875)]
    [InlineData(331371)]
    [InlineData(1001331)]
    [InlineData(1003323)]
    [InlineData(1008418)]
    [InlineData(1011371)]
    [InlineData(1021651)]
    [InlineData(1023673)]
    [InlineData(1025945)]
    [InlineData(1023883)]

    // Two engines had each another idea of which fix an issue went with, joined to one that was owed a fix of its own.
    [InlineData(1019279)]

    // The workflow gives a fix up at its bound, with nobody asked.
    [InlineData(1000007)]
    [InlineData(1000031)]
    [InlineData(1000047)]
    [InlineData(1000119)]

    // A step of the planning was to run again under the hold of a plan update, and each waited for the other.
    [InlineData(2500179)]
    [InlineData(2500360)]

    // One ignored in an earlier run was fixed beside the fix that an urgent join of its issue had.
    [InlineData(2500663)]

    // A plan a person asked for was raised as another step's failure ended the run, and no session made it; and a step waited still
    // for an issue a person had planned, once another's fix took it over.
    [InlineData(2500010)]
    [InlineData(2000160)]
    public Task TheSecondIssuesDrawnFromASeed_AreEachFixedAskedOrDecidedOnce_AndTheRunEnds(int seed) => HoldAsync([seed], takenUp: _ => true);

    /// <summary>The same of the third of the seeds found red (<see cref="TheFirstIssuesDrawnFromASeed_AreEachFixedAskedOrDecidedOnce_AndTheRunEnds"/>).</summary>
    /// <param name="seed">The seed the run is drawn from.</param>
    [Theory]
    // An issue fixed for another once the work item it had stopped was over; and one whose triage took the place of another's.
    [InlineData(2000349)]
    [InlineData(2500409)]

    // A decided issue that an urgent repeat had fixed was given a second visit of its own.
    [InlineData(2000239)]
    [InlineData(2000307)]
    [InlineData(2000371)]
    [InlineData(2500167)]

    // A person was asked, or told, of an issue whose fix, or triage, had ended the run and is taken up by the next session.
    [InlineData(2000057)]

    // What was given up and is there still was told to nobody, or what is fixed was told as there still; one whose triage gave a refused answer among them.
    [InlineData(2000490)]
    [InlineData(2000500)]
    [InlineData(2000510)]
    [InlineData(2000520)]
    [InlineData(2000119)]
    [InlineData(2000127)]
    [InlineData(2000149)]
    [InlineData(2500008)]
    [InlineData(2500015)]
    [InlineData(2500046)]
    [InlineData(2500091)]
    [InlineData(2500188)]
    [InlineData(2500225)]
    [InlineData(2500262)]
    [InlineData(2500277)]
    [InlineData(2500306)]
    [InlineData(2500309)]
    [InlineData(2500326)]
    [InlineData(2500480)]

    // The run went on past a step an issue stopped, or left it as it ended.
    [InlineData(2000004)]
    [InlineData(2000018)]
    [InlineData(2000019)]
    [InlineData(2000027)]
    [InlineData(2000059)]
    [InlineData(2000101)]
    [InlineData(2000122)]
    [InlineData(2000335)]
    [InlineData(2000339)]
    [InlineData(2000344)]
    [InlineData(2000350)]
    [InlineData(2000355)]
    [InlineData(2500002)]
    [InlineData(2500041)]
    [InlineData(2500069)]
    [InlineData(2500089)]
    [InlineData(2500173)]
    [InlineData(2500205)]
    [InlineData(2500219)]
    [InlineData(2500244)]

    // The fix a stopped step waits for did not have the seat that was free first, or more agents held one than the run has.
    [InlineData(2000021)]
    [InlineData(2000031)]
    [InlineData(2000075)]
    [InlineData(2000078)]
    [InlineData(2000086)]
    [InlineData(2000155)]
    [InlineData(2000382)]
    [InlineData(2000393)]
    [InlineData(2000396)]
    [InlineData(2000399)]
    [InlineData(2500004)]
    [InlineData(2500070)]
    [InlineData(2500130)]
    [InlineData(2500193)]
    [InlineData(2500233)]
    [InlineData(2500251)]
    [InlineData(2500353)]
    [InlineData(2500431)]
    [InlineData(2500500)]
    [InlineData(2500570)]
    [InlineData(2500597)]
    [InlineData(2500751)]
    public Task TheThirdIssuesDrawnFromASeed_AreEachFixedAskedOrDecidedOnce_AndTheRunEnds(int seed) => HoldAsync([seed], takenUp: _ => true);

    /// <summary>The same of the last of the seeds found red (<see cref="TheFirstIssuesDrawnFromASeed_AreEachFixedAskedOrDecidedOnce_AndTheRunEnds"/>).</summary>
    /// <param name="seed">The seed the run is drawn from.</param>
    [Theory]
    // A step of a fix whose wait closed a circle: failed where none stands, or sent back by the fix of another issue it met.
    [InlineData(2500020)]
    [InlineData(2500063)]
    [InlineData(2500137)]
    [InlineData(2500156)]
    [InlineData(3000195)]

    // A step told to go on for what a person decided was stopped again; an urgent repeat of one only listed was triaged once more;
    // a triage the end of the run caught before it started was taken for settled; a step the run took back was taken up again.
    [InlineData(3000011)]
    [InlineData(3000082)]
    [InlineData(3000270)]
    [InlineData(3000271)]
    [InlineData(3000272)]

    // A repeat triaged again on its own counted again once what it had named was being triaged anew: its step waited for that.
    [InlineData(3000546)]

    // A workaround was built, and its solution was still to come: the search took the issue for settled.
    [InlineData(3000635)]

    // A repeat of one that was triaged again on its own was led past that triage, to what could not be proved, and settled by it.
    [InlineData(2001958)]

    // A join given a fix of its own, which waited, went with the issue it had joined once another engine took the run up.
    [InlineData(3001881)]

    // A join of a join, both owed a fix of their own, went with the other's once another engine took the run up.
    [InlineData(2502655)]

    // What depends on a step that ended done began beside a handler of its success an issue stopped: the search took it for gone past.
    [InlineData(3002247)]

    // A workaround that waited for its visit was built, though its solution was owed since as another urgent issue proved to be of it: one fix too many, by the engine that went on alone.
    [InlineData(3002722)]

    // A group failed as the run was ending: what the end had left of it was taken back by the session after, into a group that starts nothing more, and never ended.
    [InlineData(3500018)]
    [InlineData(3500172)]

    // A join too late for the visit it named waits for a fix of its own: the search took it for gone with a visit of what it named.
    [InlineData(2003332)]
    [InlineData(3003032)]

    // A question beside a fix stands till the run is taken up, where a failure ends the session.
    [InlineData(2003560)]

    // The random issues' driver ended a step the engine had just asked for its handoff.
    [InlineData(2003480)]
    [InlineData(2503580)]

    // Visits that wait for one another, and a first question a stopped run cannot take yet.
    [InlineData(2503659)]
    [InlineData(2503862)]

    // What takes the run's issues was held a pass too long by a failed step the recovery had.
    [InlineData(3500165)]
    [InlineData(3500290)]

    // A handler over with its ending holds its group open no more, though its issue is fixed for another since.
    [InlineData(3500769)]

    // A handler raised by an ending that came after its group had failed was taken for one the group left, by the engine that takes the run up.
    [InlineData(3500113)]

    // A failed step the recovery had, or one whose own failure waits for an answer, was read as an issue not decided: admission held what takes the run's issues.
    [InlineData(3500597)]

    // A step freed as its agent takes a seat has its own place in the run's order.
    [InlineData(2003389)]

    // A handler raised again in a group that fails was not counted as raised since that failure, by the engine that takes the run up.
    [InlineData(3501572)]

    // A step that went on for an issue ignored in an earlier run was held to wait for it, for a fix of the same issue, made for another, was done since the step met it.
    [InlineData(3003867)]

    // A step that waits for a handler the run's end had left unstarted was left out, by the session that took the run up.
    [InlineData(3502197)]
    [InlineData(3501773)]

    // The handler of a handler the run's end had left was never decided once the first was put back: its group stood still, or ended done over a step never run.
    [InlineData(4000006)]
    [InlineData(4000013)]

    // The agent of a fix that was over kept its seat for a deletion that waited for the next fix, which waited for the seat: nothing went on.
    [InlineData(3504429)]

    // A step that went on, one issue of it ignored and the other not proved, was held to be owed a rerun, for the unproved one was fixed for another step since.
    [InlineData(3004431)]

    // A fix given up of an issue that a join of it, given a fix of its own, had fixed: a person was told that it is still there.
    [InlineData(3004997)]

    // An issue given up that the solution of what it was joined to fixed since, a workaround of that one built before it was met.
    [InlineData(3004627)]
    public Task TheLastIssuesDrawnFromASeed_AreEachFixedAskedOrDecidedOnce_AndTheRunEnds(int seed) => HoldAsync([seed], takenUp: _ => true);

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
    [InlineData(20, Traits = ["thousand", "20"])]
    [InlineData(21, Traits = ["thousand", "21"])]
    [InlineData(22, Traits = ["thousand", "22"])]
    [InlineData(23, Traits = ["thousand", "23"])]
    [InlineData(24, Traits = ["thousand", "24"])]
    [InlineData(25, Traits = ["thousand", "25"])]
    [InlineData(26, Traits = ["thousand", "26"])]
    [InlineData(27, Traits = ["thousand", "27"])]
    [InlineData(28, Traits = ["thousand", "28"])]
    [InlineData(29, Traits = ["thousand", "29"])]
    [InlineData(30, Traits = ["thousand", "30"])]
    [InlineData(31, Traits = ["thousand", "31"])]
    [InlineData(32, Traits = ["thousand", "32"])]
    [InlineData(33, Traits = ["thousand", "33"])]
    [InlineData(34, Traits = ["thousand", "34"])]
    [InlineData(35, Traits = ["thousand", "35"])]
    [InlineData(36, Traits = ["thousand", "36"])]
    [InlineData(37, Traits = ["thousand", "37"])]
    [InlineData(38, Traits = ["thousand", "38"])]
    [InlineData(39, Traits = ["thousand", "39"])]
    public Task ThousandsOfIssuesDrawnFromSeeds_AreEachFixedAskedOrDecidedOnce(int thousand)
        => HoldAsync(Enumerable.Range(thousand * 1000, 1000), takenUp: seed => seed % 10 == thousand % 10);

    /// <summary>
    /// The same of as many seeds as the environment names, from the first it names: <c>OLDER_ISSUE_SEED</c> and
    /// <c>OLDER_ISSUE_SEEDS</c>, a thousand from 40,000 on where it names none; asked for by name alone, for a machine that looks at
    /// more than the thousands above. Every seed is taken up by other engines too where <c>OLDER_ISSUE_TAKEN_UP</c> is 1; and those <c>OLDER_ISSUE_ONLY</c> names, a comma between, are driven in their place.
    /// </summary>
    [Fact(Explicit = true)]
    public Task TheSeedsTheEnvironmentNames_AreEachFixedAskedOrDecidedOnce()
        => HoldAsync(Environment.GetEnvironmentVariable("OLDER_ISSUE_ONLY") is { Length: > 0 } only ? only.Split(',').Select(seed => int.Parse(seed, System.Globalization.CultureInfo.InvariantCulture)) : Enumerable.Range(Told("OLDER_ISSUE_SEED") ?? 40_000, Told("OLDER_ISSUE_SEEDS") ?? 1000), takenUp: seed => Told("OLDER_ISSUE_TAKEN_UP") == 1 || seed % 10 == seed / 1000 % 10);

    private static int? Told(string name) => int.TryParse(Environment.GetEnvironmentVariable(name), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var told) ? told : null;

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
                    Assert.True(string.Equals(one.Ended, resumed.Ended, StringComparison.Ordinal), $"the issues of seed {seed} end otherwise where another engine takes the run up at every pause\n\nOne engine:\n{one.Ended}\n\nAnother at every pause:\n{resumed.Ended}\n\nWhat was done by one engine:\n{one.Done}\n\nWhat was done by another at every pause:\n{resumed.Done}");
                    _ = await RandomIssues.DriveAsync(seed, RandomIssues.Driven.StoppedAfterTriages);
                    _ = await RandomIssues.DriveAsync(seed, RandomIssues.Driven.CutAmongItsWrites);
                }
            }
            catch (Exception failed) when (!TestContext.Current.CancellationToken.IsCancellationRequested)
            {
                wrong.Add(failed.Message);
            }
        }

        Assert.True(wrong.Count == 0, $"{wrong.Count} of the runs went wrong:\n{string.Join('\n', wrong.Select(said => said.Split('\n')[0]))}\n\n{string.Join("\n\n", wrong.GroupBy(Kind).SelectMany(kind => kind.Take(3)))}");

        // What went wrong, without the seed and the steps it names: three of each kind are told whole.
        static string Kind(string said) => System.Text.RegularExpressions.Regex.Replace(said.Split('\n')[0], @"\d+|\+\d*|'[^']*'|\([^)]*\)|(the lexer|the parser|the writer)[^,(]*", string.Empty);
    }
}
