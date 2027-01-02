using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Execution;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// Older failures that block work items, met by several items of one run side by side: each is reported by the engine from its
/// own proof, fixed once for all who meet it, and every item is tested again on its own after that. The items, what is broken, who
/// meets it and the order in which everything at work ends are drawn from a seed, or set by a row.
/// </summary>
public sealed class FlowOlderFailuresTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// Runs drawn from seeds, each driven by one engine and by one that ends at a write and is taken up: every run ends done, no item is
    /// folded on a tree its older failures are still in, no agent is asked to mend what is not its item's, and each failure is triaged
    /// and fixed as often as it takes, never once for each item that meets it, nor twice at a time.
    /// </summary>
    /// <param name="from">The first of the seeds.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(20)]
    [InlineData(40)]
    [InlineData(60)]
    public Task OlderFailuresDrawnFromASeed_AreEachFixedOnceForEveryItemThatMeetsThem(int from) => HoldAsync(from, 20);

    /// <summary>
    /// The same, drawn wider: remedies tested in a tree of their own before they are folded, some of which break something of their own,
    /// failures a tree shows one behind the other, and items whose own work conflicts with a fix.
    /// </summary>
    /// <param name="from">The first of the seeds.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(20)]
    [InlineData(40)]
    [InlineData(60)]
    public Task OlderFailuresDrawnWider_AreEachFixedOnceForEveryItemThatMeetsThem(int from) => HoldAsync(from, 20, wide: true);

    /// <summary>
    /// The seeds found red among thousands on another machine: a failure whose first fix did not hold is one failure still, and its next fix
    /// is made once for all who wait - never by each of them - and a run whose process ends as it asks a person is taken up before the answer.
    /// </summary>
    /// <param name="seed">The seed.</param>
    [Theory]
    [InlineData(1026)]
    [InlineData(1182)]
    [InlineData(2055)]
    [InlineData(1405)]
    [InlineData(1056)]
    [InlineData(1226)]
    [InlineData(1532)]
    [InlineData(1598)]
    [InlineData(1606)]
    [InlineData(1620)]
    [InlineData(2074)]
    [InlineData(2084)]
    public Task ASeedFoundRed_HoldsStill(int seed) => HoldAsync(seed, 1);

    /// <summary>
    /// The seeds found red of those drawn wider: a remedy whose own failure is gone, and that shows others red before it, is folded however the
    /// fixes of those stand - at work, done since its tree was made, or failed - so no two fixes wait for each other and nobody is asked for it.
    /// </summary>
    /// <param name="seed">The seed.</param>
    [Theory]
    [InlineData(1033)]
    [InlineData(1043)]
    [InlineData(1256)]
    [InlineData(1284)]
    [InlineData(2009)]
    [InlineData(2015)]
    [InlineData(2266)]
    [InlineData(2267)]
    [InlineData(1138)]
    [InlineData(1289)]
    [InlineData(1306)]
    [InlineData(1357)]
    [InlineData(2011)]
    [InlineData(2087)]
    [InlineData(2102)]
    [InlineData(2201)]
    [InlineData(2296)]
    [InlineData(2364)]
    [InlineData(2368)]
    [InlineData(2453)]
    [InlineData(2454)]
    public Task ASeedFoundRedOfTheWider_HoldsStill(int seed) => HoldAsync(seed, 1, wide: true);

    /// <summary>
    /// The same of as many seeds as the environment names, from the first it names - <c>OLDER_FAILURE_SEED</c> and
    /// <c>OLDER_FAILURE_SEEDS</c>, a thousand from 1,000 on where it names none: asked for by name alone (<c>--explicit on</c>).
    /// </summary>
    [Fact(Explicit = true)]
    public Task TheSeedsTheEnvironmentNames_AreEachFixedOnceForEveryItemThatMeetsThem() => HoldAsync(Told("OLDER_FAILURE_SEED") ?? 1000, Told("OLDER_FAILURE_SEEDS") ?? 1000);

    /// <summary>As <see cref="TheSeedsTheEnvironmentNames_AreEachFixedOnceForEveryItemThatMeetsThem"/>, drawn wider.</summary>
    [Fact(Explicit = true)]
    public Task TheWiderSeedsTheEnvironmentNames_AreEachFixedOnceForEveryItemThatMeetsThem() => HoldAsync(Told("OLDER_FAILURE_SEED") ?? 1000, Told("OLDER_FAILURE_SEEDS") ?? 1000, wide: true);

    /// <summary>
    /// The same, drawn wider, where each item's builder that meets a failure as it builds tells of it in words of its own, before any test shows it: an agent triages each. The
    /// first has the failure fixed; every later one finds its issue among the run's, and answers that it is that one, or shares its cause - with no solution, for that one's fix
    /// settles it, as models answer. Nobody is asked for it.
    /// </summary>
    /// <param name="from">The first seed.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(20)]
    [InlineData(40)]
    [InlineData(60)]
    public Task OlderFailuresTheBuildersTellAsTheyBuild_AreEachFixedOnce_AndNobodyIsAsked(int from) => HoldAsync(from, 20, wide: true, words: true);

    /// <summary>
    /// The seeds of that kind found red: two fixes that wait for each other - as a tree that lacks only a fix that is done waits for a second one of the same failure (76), or
    /// as a session that takes the run up asks too early what a remedy may go on without (1070) - and an agent asked of a remedy that shows nothing red (2173).
    /// </summary>
    /// <param name="seed">The seed.</param>
    [Theory]
    [InlineData(76)]
    [InlineData(1070)]
    [InlineData(2173)]
    public Task ASeedFoundRedOfBuildersThatTell_HoldsStill(int seed) => HoldAsync(seed, 1, wide: true, words: true);

    /// <summary>
    /// Two builders tell of one failure as they build, each in words of its own: the second's triage answers what a model did, a repeat or a join without a solution, and
    /// both items go on by the one fix. Red where the engine asks a person for that solution.
    /// </summary>
    /// <param name="join">Whether it answers that its issue shares the cause, not that it is the same.</param>
    /// <param name="cut">Whether the engine's process ends as that triage ends, and another takes the run up.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task TwoBuildersThatTellOneFailureInTheirOwnWords_GoOnByItsOneFix(bool join, bool cut)
    {
        var world = new World(1, items: 2, [new(Build: true, Needs: 1)])
        {
            Meets = (_, _) => true,
            BuildersTellAsTheyBuild = true,
            Joins = (_, _) => join,
            EndsLast = step => step == "recover.repair",
            CutsAs = (step, to) => step == "triage+2" && to == nameof(FlowInstanceState.Done),
        };

        await world.DriveAsync(cut);

        Assert.Equal((0, 1, 1), (world.PersonAsked, world.TriagesAsked, world.Repeats));
    }

    /// <summary>
    /// A builder that begins once an older failure's fix is done, in a tree made before it, meets the failure all the same: that fix held, and only its tree lacks it. So it is
    /// mended once, the builder's tree takes it in, nobody is asked, and both items are folded. Red where a fix is taken not to have held by when the builder began.
    /// </summary>
    /// <param name="build">Whether the failure is a build, or a test each item names.</param>
    /// <param name="cut">Whether the engine's process ends as the later triage ends, and another takes the run up.</param>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task ABuilderThatBeginsAfterTheFix_InATreeMadeBeforeIt_HasItMendedOnce(bool build, bool cut)
    {
        var world = new World(1, items: 2, [new(build, Needs: 1)])
        {
            Meets = (_, _) => true,
            BuildersTellAsTheyBuild = true,
            BeginsLast = item => item == 1,
            CutsAs = (step, to) => step == "triage+2" && to == nameof(FlowInstanceState.Done),
        };

        await world.DriveAsync(cut);

        Assert.True(world.Ran.IndexOf("build1") > world.Ran.IndexOf("recover.take-in"), string.Join(", ", world.Ran));
        Assert.Equal((0, 1, 1), (world.PersonAsked, world.TriagesAsked, world.Repeats));
    }

    /// <summary>
    /// A failure the engine proves whose fix never reaches the item's own tree - the recovery declares no take-in, or each fails, as by a full disk - never has the item's
    /// tests run round: red by it a second time since the fix, with nothing taken in between, the item's builder is asked, told that its tree was not brought up to date and
    /// why. It mends its tree and goes on; or, where it cannot, its own bound counts each time it is asked, and past it a person is asked of the tests that stay red. Red where the engine answers each red itself.
    /// </summary>
    /// <param name="fails">Whether take-ins are declared, and fail; none is declared otherwise.</param>
    /// <param name="mends">Whether the builder can put its tree right.</param>
    /// <param name="stop">How the process that holds the run stops as the tests are red again, another taking the run up: paused by a person, or killed; null where it does not.</param>
    [Theory]
    [InlineData(false, true, null)]
    [InlineData(true, true, null)]
    [InlineData(false, false, null)]
    [InlineData(true, false, null)]
    [InlineData(false, false, "paused")]
    [InlineData(true, false, "paused")]
    [InlineData(false, false, "killed")]
    [InlineData(true, false, "killed")]
    public async Task AProvedFailureWhoseFixNeverReachesTheTree_IsItsBuildersToMend_UpToItsBound(bool fails, bool mends, string? stop)
    {
        var world = new World(1, items: 1, [new(Build: true, Needs: 1)])
        {
            Meets = (_, _) => true,
            NoTakeIn = !fails,
            TakeInsFail = fails,
            NeverMerges = !mends,
            EndsAsked = !mends,
            MostMends = 8,
            CutsAs = (step, to) => stop == "killed" && step == "verify0+2" && to == nameof(FlowInstanceState.Failed),
        };
        var paused = false;
        world.Seen = engine =>
        {
            if (stop == "paused" && !paused && engine.Instances.TryGetValue("verify0+2", out var again) && again.State == FlowInstanceState.Failed)
            {
                paused = true;
                engine.RequestPause("interrupt");
            }
        };

        await world.DriveAsync(cut: stop is not null);

        Assert.True((stop == "paused") == paused && world.Asked == (mends ? null : "failure"), $"{paused} {world.Asked}: {world.AskedWhat}; {string.Join(", ", world.Ran)}");
        Assert.Contains("all that the main tree gained since, for the worktree was not brought up to date", world.LeftOut, StringComparison.Ordinal);
        Assert.Equal(fails, world.LeftOut.Contains("no space is left on the device", StringComparison.Ordinal));
        Assert.Single(world.Ran, step => step.EndsWith(".repair", StringComparison.Ordinal));
        Assert.True(world.Ran.Count(step => step.StartsWith("verify", StringComparison.Ordinal)) <= 10, string.Join(", ", world.Ran));
    }

    /// <summary>
    /// One seed whose builders tell, cut at each write of its run in turn, made and not: which write a seed is cut at is drawn, and moves with every write the
    /// engine makes more or less, so a cut found red is held at all of them. The seed is <c>OLDER_FAILURE_SEED</c>'s: asked for by name alone (<c>--explicit on</c>).
    /// </summary>
    [Fact(Explicit = true)]
    public async Task ASeedCutAtEachOfItsWrites_HoldsStill()
    {
        var wrong = new System.Collections.Concurrent.ConcurrentBag<string>();
        await Parallel.ForEachAsync(
            Enumerable.Range(1, Told("OLDER_FAILURE_WRITES") ?? 160).SelectMany(write => new[] { (write, true), (write, false) }),
            new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = Token },
            async (at, _) =>
            {
                var world = World.Drawn(Told("OLDER_FAILURE_SEED") ?? 1070, wide: true, words: true);
                world.CutsAt = at;

                try
                {
                    await world.DriveAsync(cut: true);
                }
                catch (Exception failed) when (!Token.IsCancellationRequested)
                {
                    wrong.Add($"write {World.Number(at.Item1)}{(at.Item2 ? string.Empty : ", not made")}: {failed.Message}");
                }
            });

        Assert.True(wrong.IsEmpty, $"{World.Number(wrong.Count)} of the cuts went wrong:\n{string.Join("\n\n", wrong)}");
    }

    private static int? Told(string name) => int.TryParse(Environment.GetEnvironmentVariable(name), NumberStyles.None, CultureInfo.InvariantCulture, out var told) ? told : null;

    /// <summary>
    /// Drawn wider still: every remedy is tested, one in four has no test chosen on a leg that showed a failure, and one report in eight does not name the test. No
    /// remedy is folded beside another failure unless the very test, or build, that showed its own was seen to run and pass; and none waits round for another.
    /// </summary>
    /// <param name="from">The first seed.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(20)]
    [InlineData(40)]
    [InlineData(60)]
    public Task ARemedyWhoseChangesDoNotChooseWhatShowedItsFailure_IsFoldedOnlyWhereThatRanAndPassed(int from) => HoldAsync(from, 20, wide: true, unchosen: true);

    /// <summary>
    /// The same of as many seeds as the environment names, asked for by name alone (<c>--explicit on</c>).
    /// </summary>
    [Fact(Explicit = true)]
    public Task TheUnchosenSeedsTheEnvironmentNames_AreEachFixedOnceForEveryItemThatMeetsThem() => HoldAsync(Told("OLDER_FAILURE_SEED") ?? 1000, Told("OLDER_FAILURE_SEEDS") ?? 1000, wide: true, unchosen: true);

    /// <summary>
    /// A seed drives the same run every time, however its machine is loaded: so a seed that is red once is red whenever it is driven again.
    /// Red where a timer of its clock, or what a triage looked up, comes in the order threads get to it.
    /// </summary>
    /// <param name="first">The first of the seeds driven, eight in a row.</param>
    /// <param name="words">Whether builders tell as they build.</param>
    [Theory]
    [InlineData(1016, true)]
    [InlineData(1040, true)]
    [InlineData(1072, true)]
    [InlineData(1120, true)]
    [InlineData(1128, true)]
    [InlineData(1152, true)]
    [InlineData(1, false)]
    public async Task ASeed_DrivesTheSameRun_EveryTime(int first, bool words)
    {
        const int Times = 16;
        var driven = await Task.WhenAll(Enumerable.Range(0, 8 * Times).Select(at => Task.Run(
            async () =>
            {
                var world = World.Drawn(first + (at % 8), wide: true, words);
                await world.DriveAsync(cut: false);
                return world.Ran;
            },
            Token)));

        for (var seed = 0; seed < 8; seed++)
        {
            for (var time = 1; time < Times; time++)
            {
                Assert.Equal(driven[seed], driven[(time * 8) + seed]);
            }
        }
    }

    private static async Task HoldAsync(int from, int count, bool wide = false, bool words = false, bool unchosen = false)
    {
        List<string> wrong = [];

        foreach (var seed in Enumerable.Range(from, count).TakeWhile(_ => wrong.Count < 4))
        {
            foreach (var cut in new[] { false, true })
            {
                try
                {
                    await World.Drawn(seed, wide, words, unchosen).DriveAsync(cut);
                }
                catch (Exception failed) when (!Token.IsCancellationRequested)
                {
                    wrong.Add($"seed {World.Number(seed)}{(cut ? ", cut at a write" : string.Empty)}: {failed.Message}");
                }
            }
        }

        Assert.True(wrong.Count == 0, $"{World.Number(wrong.Count)} of the runs went wrong:\n{string.Join("\n\n", wrong.Take(4))}");
    }

    /// <summary>
    /// Three items meet one failure at the same moment - a build that does not build, or a test each names: one triage asks an agent and one
    /// visit fixes it, no builder is asked, each item that waits says which triage holds the failure, and each is tested again and folded.
    /// </summary>
    /// <param name="build">Whether it is a build.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ThreeItemsThatMeetOneFailureAtOnce_HaveItTriagedAndFixedOnce_AndSayWhomTheyWaitFor(bool build)
    {
        var world = new World(1, items: 3, [new(build, Needs: 1)]) { Meets = (_, _) => true, EndsLast = step => step == "recover.repair" };
        var waited = new HashSet<string>(StringComparer.Ordinal);
        var repeated = new Dictionary<string, string>(StringComparer.Ordinal);
        world.Seen = engine =>
        {
            waited.UnionWith(engine.Instances.Values.Where(step => step.Step.Name.StartsWith("mend", StringComparison.Ordinal)).Select(step => $"{step.Step.Name}: {step.WaitsForIssues}"));

            foreach (var triage in engine.Instances.Values.Where(step => step.Output?["duplicates"] is not null))
            {
                repeated[triage.Spelling] = triage.Output!["duplicates"]!.GetValue<string>();
            }
        };

        await world.DriveAsync(cut: false);

        Assert.Equal(1, world.TriagesAsked);

        // The engine proved it: the one triage's agent is told so as it answers otherwise, before it ends.
        Assert.Contains("the engine's own runs proved the issue", Assert.Single(await world.ToldOfUnproven!), StringComparison.Ordinal);
        Assert.Empty(await world.ToldOfAFix!);
        Assert.Equal(["recover.repair"], world.Ran.Where(step => step.EndsWith(".repair", StringComparison.Ordinal)));
        Assert.DoesNotContain(world.Ran, step => step.StartsWith("mend", StringComparison.Ordinal));
        Assert.All(Enumerable.Range(0, 3), item => Assert.Equal(2, world.Ran.Count(step => step == $"verify{item}" || step.StartsWith($"verify{item}+", StringComparison.Ordinal))));

        // Each names the one the fix is taken for, never another that repeats it.
        Assert.Equal([("triage+2", "triage"), ("triage+3", "triage")], repeated.Where(told => told.Value.Length > 0).OrderBy(told => told.Key, StringComparer.Ordinal).Select(told => (told.Key, told.Value)));
        Assert.True(2 == waited.Count(said => said.EndsWith("and which 'mend0' met first (triage)", StringComparison.Ordinal)), string.Join("\n", waited));
    }

    /// <summary>
    /// A red test the item's own step does not name - its changes alone chose it - and that was red before them blocks nothing: the item
    /// goes on, and nothing is reported. Red where whatever is red before an item stops it.
    /// </summary>
    [Fact]
    public async Task ATestTheChangesAloneChose_RedBefore_BlocksNothing()
    {
        var world = new World(1, items: 2, [new(Build: false, Needs: 1)]) { Meets = (_, _) => false, Beside = _ => true };

        await world.DriveAsync(cut: false);

        Assert.Equal(0, world.TriagesAsked);
        Assert.Equal(["fold0", "fold1", "verify0", "verify1"], world.Ran.Where(step => step.StartsWith("fold", StringComparison.Ordinal) || step.StartsWith("verify", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The visit that fixes a failure three items wait for fails: the person is asked once, not once for each, and all go on by the answer.
    /// </summary>
    [Fact]
    public async Task AFixThatFails_AsksAPersonOnce_HoweverManyItemsWaitForIt()
    {
        var world = new World(1, items: 3, [new(Build: true, Needs: 1)]) { Meets = (_, _) => true, RepairFails = visit => visit == 1 };

        await world.DriveAsync(cut: false);

        Assert.Equal(1, world.PersonAsked);
        Assert.Equal(1, world.TriagesAsked);
    }

    /// <summary>
    /// A failure that only looked fixed - each item's tests are red the same way after the fix - is its own older failure then: triaged
    /// and fixed once more, once for all, and no item waits for ever on the first fix.
    /// </summary>
    [Fact]
    public async Task AFailureStillThereAfterItsFix_IsTriagedAndFixedOnceMore_ForAllAtOnce()
    {
        var world = new World(1, items: 3, [new(Build: true, Needs: 2)]) { Meets = (_, _) => true };

        await world.DriveAsync(cut: false);

        Assert.Equal((2, 2), (world.TriagesAsked, world.Ran.Count(step => step.EndsWith(".repair", StringComparison.Ordinal))));
    }

    /// <summary>
    /// A leg whose run may have failed beyond the tests it names, as every red one of jest by that runner's own words: where an older
    /// failure is all it names, no builder is asked, by either of the items that meet it. It is one issue, triaged once and fixed once, and
    /// the tests, run again after that, say whether anything else failed. Red where each item's builder is asked, and tells of it again.
    /// </summary>
    /// <param name="build">Whether the failure is a build, or a test each item names.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALegThatMayHaveFailedBeyondItsTests_AsksNoBuilder_WhileAnOlderFailureIsAllItNames(bool build)
    {
        var world = new World(1, items: 2, [new(build, Needs: 1)]) { Meets = (_, _) => true, Beyond = new Core.Testing.Shards.JestShards().Untold };
        Assert.NotNull(world.Beyond);

        await world.DriveAsync(cut: false);

        Assert.DoesNotContain(world.Ran, step => step.StartsWith("mend", StringComparison.Ordinal));
        Assert.Equal((1, 1), (world.TriagesAsked, world.Ran.Count(step => step.EndsWith(".repair", StringComparison.Ordinal))));
    }

    /// <summary>
    /// Such a leg that names nothing which blocks - a test the changes alone chose, red before them - has the item's builder asked, for
    /// there is nothing to wait for that would say what else failed.
    /// </summary>
    [Fact]
    public async Task ALegThatMayHaveFailedBeyondItsTests_AsksTheBuilder_WhereNothingItNamesBlocks()
    {
        var world = new World(1, items: 1, []) { Beside = _ => true, Beyond = "it may have failed beyond them" };

        await world.DriveAsync(cut: false);

        _ = Assert.Single(world.Ran, step => step.StartsWith("mend", StringComparison.Ordinal));
    }

    /// <summary>
    /// Each item's builder, asked to mend a red of its item's own, tells in words of its own of the older failure beside it, which the engine
    /// reports: it is one issue all the same, triaged once and fixed once, and each builder's step waits for one triage of it.
    /// </summary>
    /// <param name="build">Whether the failure is a build, or a test each item names.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnOlderFailureTheBuildersTellOfToo_IsOneIssue_TriagedAndFixedOnce(bool build)
    {
        var world = new World(1, items: 2, [new(build, Needs: 1)]) { Meets = (_, _) => true, OwnRed = _ => true, BuildersTell = _ => FlowPreExistingTests.Issue($"{World.ToldAs}0", blocks: true) with { Where = build ? "src/0.cs:7" : "T0.Holds", Description = build ? "The compiler stops at E0 there." : "It fails." } };
        var raised = new Dictionary<string, int>(StringComparer.Ordinal);
        world.Seen = engine => raised = engine.Instances.Values.Where(step => step.Step.Name == "triage").GroupBy(step => step.RaisedBy!.Spelling, StringComparer.Ordinal).ToDictionary(by => by.Key, by => by.Count(), StringComparer.Ordinal);

        await world.DriveAsync(cut: false);

        Assert.Equal(["mend0", "mend1"], world.Ran.Where(step => step.StartsWith("mend", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        Assert.Equal((1, 1), (world.TriagesAsked, world.Ran.Count(step => step.EndsWith(".repair", StringComparison.Ordinal))));
        Assert.Equal([("mend0", 1), ("mend1", 1)], raised.OrderBy(by => by.Key, StringComparer.Ordinal).Select(by => (by.Key, by.Value)));
    }

    /// <summary>
    /// What a builder tells of another fault at the place of a failure the engine reports, which another item's triage holds already, is an
    /// issue of its own, triaged by an agent: one at the broken build's file that names no error of it, and one at the red test that blocks nothing.
    /// </summary>
    /// <param name="build">Whether the failure is a build, or a test each item names.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnotherFaultABuilderTellsOfAtTheSamePlace_IsAnIssueOfItsOwn(bool build)
    {
        var world = new World(1, items: 2, [new(build, Needs: 1)])
        {
            Meets = (_, _) => true,
            OwnRed = item => item == 1,
            BuildersTell = _ => FlowPreExistingTests.Issue(World.AnotherFault, blocks: build) with { Where = build ? "src/0.cs:200" : "T0.Holds" },
        };

        await world.DriveAsync(cut: false);

        Assert.Equal((1, 1), (world.OthersTriaged, world.TriagesAsked));
    }

    /// <summary>
    /// An item with a red of its own beside an older failure has its builder asked to mend its own, and waits for the fix of the other all the same.
    /// </summary>
    [Fact]
    public async Task ARedOfTheItemsOwnBesideAnOlderFailure_IsMendedByItsBuilder_AndTheItemWaitsForTheOther()
    {
        var world = new World(1, items: 1, [new(Build: true, Needs: 1)]) { Meets = (_, _) => true, OwnRed = _ => true };

        await world.DriveAsync(cut: false);

        Assert.Contains("mend0", world.Ran);
        Assert.Equal(1, world.TriagesAsked);
    }

    /// <summary>
    /// The same error on two legs whose causes differ is one failure as it is met, both legs in its evidence: the first fix puts one of
    /// them right, each item's tests run on both again, and the leg still red is reported anew and fixed once more - never closed with the other.
    /// </summary>
    [Fact]
    public async Task TheSameErrorOnTwoLegsOfDifferentCauses_IsReportedAnew_WhereTheFixPutsOneRight()
    {
        var world = new World(1, items: 2, [new(Build: true, Needs: 2, LegByLeg: true)]) { Meets = (_, _) => true };
        var evidence = new List<string>();
        world.Seen = engine => evidence = [.. engine.Instances.Values.Where(step => step is { Issue: not null, Step.Name: "triage", Verdict: null }).OrderBy(step => step.MadeAt).Select(step => step.Issue!.Evidence)];

        await world.DriveAsync(cut: false);

        Assert.Equal((2, 2), (world.TriagesAsked, world.Ran.Count(step => step.EndsWith(".repair", StringComparison.Ordinal))));
        Assert.Equal([(true, true), (false, true)], evidence.Select(said => (said.Contains("leg 'leg0'", StringComparison.Ordinal), said.Contains("leg 'leg0b'", StringComparison.Ordinal))));
    }

    /// <summary>
    /// Several builds broken before every item, each fixed by a remedy whose own tests meet the others too: no remedy waits for another's
    /// fix, nobody is asked, each is fixed once, and every item is folded, tested on a tree that holds all the fixes. Two, and three; and
    /// where an agent told some of them, or all, in words of its own: a failure being fixed is held, whatever words it was taken for.
    /// </summary>
    /// <param name="failures">How many.</param>
    /// <param name="told">How many of them an agent told.</param>
    [Theory]
    [InlineData(2, 0)]
    [InlineData(3, 0)]
    [InlineData(2, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 2)]
    [InlineData(3, 3)]
    public async Task RemediesThatMeetEachOthersFailure_NeverWaitForEachOther_AndNobodyIsAsked(int failures, int told)
    {
        var world = new World(1, items: 2, [.. Enumerable.Range(0, failures).Select(_ => new Broken(Build: true, Needs: 1))]) { Meets = (_, _) => true, RemediesTest = true, Told = told };
        var why = new HashSet<string>(StringComparer.Ordinal);
        world.Seen = engine => why.UnionWith(engine.Instances.Values.Where(step => step.Step.Name == "triage").Select(step => step.Output?["why"]?.GetValue<string>()).OfType<string>());

        await world.DriveAsync(cut: false);

        // Each repeat says what is known: that the engine's own runs met the same failure, or that an issue told at its place is being fixed.
        Assert.Equal(told > 0, why.Any(said => said.Contains("was told at the same place", StringComparison.Ordinal)));
        Assert.Equal(told < failures, why.Any(said => said.StartsWith("The engine's own runs met the failure", StringComparison.Ordinal)));

        Assert.Equal((0, failures, failures), (world.PersonAsked, world.TriagesAsked, world.Ran.Count(step => step.EndsWith(".land", StringComparison.Ordinal))));
        Assert.True(world.LandedBesideRed > 0, string.Join(", ", world.Ran));
        Assert.DoesNotContain(world.Ran, step => step.Contains("remend", StringComparison.Ordinal));
    }

    /// <summary>
    /// Two builds broken on one leg, the second behind the first, each met by an item of its own at the same time: the first one's remedy
    /// shows the second in its place, which is held already, so no builder is asked of it and that remedy is folded; the second's own remedy
    /// sees nothing of what it fixed till then, waits for the first, and is tested again. Nobody is asked, and each is fixed once.
    /// </summary>
    [Fact]
    public async Task TwoErrorsOneBehindTheOtherOnOneLeg_AreEachFixedOnce_AndTheirFixesNeverWaitForEachOther()
    {
        var world = new World(1, items: 2, [new(Build: true, Needs: 1), new(Build: true, Needs: 1)]) { Meets = (item, at) => item == at, RemediesTest = true, OneBehindTheOther = true };

        await world.DriveAsync(cut: false);

        Assert.Equal((0, 2, 2), (world.PersonAsked, world.TriagesAsked, world.Ran.Count(step => step.EndsWith(".land", StringComparison.Ordinal))));
        Assert.Equal(1, world.LandedBesideRed);
        Assert.DoesNotContain(world.Ran, step => step.Contains("remend", StringComparison.Ordinal));
    }

    /// <summary>
    /// A remedy that breaks something itself is not folded for another failure's being red beside it: its builder is asked to mend what is its own.
    /// </summary>
    [Fact]
    public async Task ARemedyThatBreaksSomethingItself_IsNotFolded_ThoughWhatElseIsRedIsBeingFixed()
    {
        var world = new World(1, items: 2, [new(Build: true, Needs: 1), new(Build: true, Needs: 1)]) { Meets = (_, _) => true, RemediesTest = true, RemedyBreaks = at => at == 0 };

        await world.DriveAsync(cut: false);

        Assert.Equal((0, 2), (world.PersonAsked, world.TriagesAsked));
        _ = Assert.Single(world.Ran, step => step.Contains("remend", StringComparison.Ordinal));
    }

    /// <summary>
    /// The second of two fixes fails once the first was folded beside its red: the person is asked of that fix, once, and no item is folded till it is made.
    /// </summary>
    [Fact]
    public async Task ASecondFixThatFails_AfterTheFirstWasFoldedBesideIt_KeepsTheItemsBlocked_TillItIsMade()
    {
        var world = new World(1, items: 2, [new(Build: true, Needs: 1), new(Build: true, Needs: 1)]) { Meets = (_, _) => true, RemediesTest = true, LandFails = land => land == 2 };

        await world.DriveAsync(cut: false);

        Assert.Equal((1, 2), (world.PersonAsked, world.TriagesAsked));
        Assert.True(world.Ran.FindIndex(step => step.StartsWith("fold", StringComparison.Ordinal)) > world.Ran.FindLastIndex(step => step.EndsWith(".land", StringComparison.Ordinal)), string.Join(", ", world.Ran));
    }

    /// <summary>
    /// A remedy whose own failure is gone is folded though the fix of the other failure its tests show has failed, and before the person asked of that one
    /// has answered: a fix waits for another only where that one hides whether its own failure is gone. Red where it waits for the other to be at work.
    /// </summary>
    [Fact]
    public async Task ARemedy_IsFoldedBesideAFailureWhoseFixFailed_BeforeAPersonAnswers()
    {
        var world = new World(1, items: 2, [new(Build: true, Needs: 1), new(Build: true, Needs: 1)]) { Meets = (_, _) => true, RemediesTest = true, RepairFails = repair => repair == 1, EndsLast = step => step.EndsWith(".check", StringComparison.Ordinal) };

        await world.DriveAsync(cut: false);

        var landed = world.Ran.FindIndex(step => step.EndsWith(".land", StringComparison.Ordinal));
        Assert.Equal((1, 2), (world.PersonAsked, world.TriagesAsked));
        Assert.True(landed >= 0 && landed < world.Ran.IndexOf("recover+3.tree"), string.Join(", ", world.Ran));
        Assert.DoesNotContain(world.Ran, step => step.Contains("remend", StringComparison.Ordinal));
    }

    /// <summary>
    /// A remedy whose tests are the first to show another failure, on a leg of its own, reports it and is folded before the fix of that one is made - also
    /// where another process takes the run up just after those tests ended: which legs ran is read from the step's record. Red there where it is known
    /// to the process alone that ran them, for then no leg is one its own failure is gone from, and it waits for a fix that may wait for it.
    /// </summary>
    /// <param name="cut">Whether the engine's process ends as the remedy's tests ended.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARemedyThatMeetsAnotherFailureFirst_IsFoldedBeforeThatOnesFix_AlsoByAProcessThatNeverRanItsTests(bool cut)
    {
        var world = new World(1, items: 1, [new(Build: true, Needs: 1), new(Build: true, Needs: 1)])
        {
            Meets = (_, at) => at == 0,
            RemediesTest = true,
            EndsLast = step => step.StartsWith("recover+2.", StringComparison.Ordinal),
            CutsAs = (step, to) => step == "recover.check" && to == nameof(FlowInstanceState.Failed),
        };

        await world.DriveAsync(cut);

        Assert.Equal((0, 2, 0), (world.PersonAsked, world.TriagesAsked, world.StillBroken));
        Assert.Equal(["recover.land", "recover+2.land"], world.Ran.Where(step => step.EndsWith(".land", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A leg none of whose tests a remedy's changes chose hides nothing, for no other fix has them run: the remedy is folded before the fix of the other failure
    /// its tests show, though its own was shown on that leg. Red where such a leg counts as one that did not run.
    /// </summary>
    [Fact]
    public async Task ALegARemedysChangesChoseNoTestOf_HasItWaitForNoOtherFix()
    {
        var world = new World(1, items: 1, [new(Build: true, Needs: 1), new(Build: true, Needs: 1)])
        {
            Meets = (_, at) => at == 0,
            RemediesTest = true,
            Unselected = (_, leg) => leg == "leg0",
            EndsLast = step => step.StartsWith("recover+2.", StringComparison.Ordinal),
        };

        await world.DriveAsync(cut: false);

        Assert.Equal((0, 2, 0), (world.PersonAsked, world.TriagesAsked, world.StillBroken));
        Assert.Equal(["recover.land", "recover+2.land"], world.Ran.Where(step => step.EndsWith(".land", StringComparison.Ordinal)));
    }

    /// <summary>
    /// Two remedies whose changes each choose no test on the leg that shows their own failure, and whose tests each show the other's: neither sees its own gone,
    /// and neither waits for the other, for that would never end. Nobody is asked, and each is folded once. Red where such a leg counts as one that did not run.
    /// </summary>
    [Fact]
    public async Task TwoRemediesThatEachSeeOnlyTheOthersFailure_NeverWaitForEachOther()
    {
        var world = new World(1, items: 2, [new(Build: true, Needs: 1), new(Build: true, Needs: 1)])
        {
            Meets = (item, at) => item == at,
            RemediesTest = true,
            Unselected = (of, leg) => leg == $"leg{World.Number(of)}",
        };

        await world.DriveAsync(cut: false);

        Assert.Equal((0, 2, 0), (world.PersonAsked, world.TriagesAsked, world.StillBroken));
        Assert.Equal(2, world.Ran.Count(step => step.EndsWith(".land", StringComparison.Ordinal)));
    }

    /// <summary>
    /// Two items of one diagnosis, of which the second alone turns the red test green: the first is held to its own work, folded though that test is red in its tree,
    /// and no agent is asked of it; the second runs the test, whatever its changes choose. Red where each is held to the test: the first's builder is asked for what is not its part.
    /// </summary>
    /// <param name="chosen">Whether the remedies' changes choose the test.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OfTwoRemedies_OnlyTheOneThatMendsTheRedTest_IsHeldToIt(bool chosen)
    {
        var world = new World(1, items: 1, [new(Build: false, Needs: 1)]) { Gate = true, Meets = (_, _) => false, RemediesTest = true, Split = true, Unselected = (_, leg) => !chosen && leg == "tests0" };

        await world.DriveAsync(cut: false);

        Assert.Equal((0, 0, 0), (world.PersonAsked, world.TriagesAsked, world.StillBroken));
        Assert.Equal("""[{"leg":"tests0","test":"T0.Holds","unit":"T0","build":false}]""", world.ToName);
        Assert.Equal([("closing", "tests0/T0.Holds")], world.AskedToSee);
        Assert.Equal(2, world.Ran.Count(step => step.EndsWith(".land", StringComparison.Ordinal)));
        Assert.DoesNotContain(world.Ran, step => step.Contains("remend", StringComparison.Ordinal));
    }

    /// <summary>
    /// The tests of a remedy are asked for the red test it is there to mend by the unit that holds it, beside what its changes or its item choose: a runner that lists files lists no
    /// test by its name, so by the test's own name nothing would run. Red where the test's name is handed on.
    /// </summary>
    /// <param name="from">What chooses the remedy's tests.</param>
    [Theory]
    [InlineData("both")]
    [InlineData("changes")]
    [InlineData("named")]
    public async Task ARemedysTests_AreAskedForTheRedTest_ByTheUnitThatHoldsIt(string from)
    {
        var world = new World(1, items: 1, [new(Build: false, Needs: 1)]) { Gate = true, Meets = (_, _) => false, RemediesTest = true, Split = true, From = from };

        await world.DriveAsync(cut: false);

        Assert.Equal((0, 0, 0), (world.PersonAsked, world.TriagesAsked, world.StillBroken));
        Assert.Equal(from == "named" ? ["Own", "T0"] : ["T0"], world.Handed["closing"].Order(StringComparer.Ordinal));
        Assert.DoesNotContain("T0", world.Handed["beside"]);

        // The listing of a runner of files holds the unit, and not the test.
        var listing = new TestListing([new TestUnit("src/cart.test.ts", []) { Given = "src/cart.test.ts" }]);
        var red = new FlowRedToMend("web", "src/cart.test.ts: adds", "src/cart.test.ts");
        Assert.Equal(["src/cart.test.ts"], AffectedTests.Kept("web", AffectedTogether.Given([red.Named!], []), new JestShards(), listing).Names);
        Assert.Empty(AffectedTests.Kept("web", AffectedTogether.Given([red.Test!], []), new JestShards(), listing).Names);
    }

    /// <summary>
    /// The tests of a remedy that run what the run's work items kept run though these kept nothing, for the red test the remedy is there to mend; those of another item of the same
    /// diagnosis, which mends nothing of it, are skipped. Red where a step the items kept nothing for is skipped: nobody runs the test.
    /// </summary>
    [Fact]
    public async Task ARemedysTestsOfTheRunsWorkItems_RunForWhatItMends_ThoughTheyKeptNothing()
    {
        var world = new World(1, items: 1, [new(Build: false, Needs: 1)]) { Gate = true, Meets = (_, _) => false, RemediesTest = true, Split = true, From = "items" };

        await world.DriveAsync(cut: false);

        Assert.Equal((0, 0, 0), (world.PersonAsked, world.TriagesAsked, world.StillBroken));
        Assert.Equal([("closing", "tests0/T0.Holds")], world.AskedToSee);
        Assert.Equal("closing", Assert.Single(world.Handed).Key);
    }

    /// <summary>
    /// What an agent told in its own words is shown red by another step's tests only while the tests of its remedy run, whose changes do not choose it: those all pass, and nobody
    /// saw that test. The remedy's tests run again, asked for it, before the remedy is folded - also by a process that takes the run up between - and where it is red still its own
    /// builder mends it there: one fix, folded once. Red where the remedy is folded on its first green tests.
    /// </summary>
    /// <param name="needs">How often the failure is to be mended till it is gone.</param>
    /// <param name="cut">Whether the engine's process ends as the remedy's first tests ended.</param>
    [Theory]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public async Task WhatAnotherStepShowsWhileARemedysTestsRun_IsSeenBeforeItIsFolded(int needs, bool cut)
    {
        var world = new World(1, items: 1, [new(Build: false, Needs: needs)])
        {
            Meets = (_, _) => true,
            Told = 1,
            RemediesTest = true,
            Unselected = (_, _) => true,

            // The item's tests begin and end while the remedy's run.
            TestsAtOnce = 2,
            Held = (at, step) => (step == "build0" && !at.Ran.Contains("recover.check")) || (step == "recover.check" && !at.SawTheEndOf("verify0")),
            CutsAs = (step, to) => step == "recover.check" && to == nameof(FlowInstanceState.Done),
        };

        await world.DriveAsync(cut);

        var ran = string.Join(", ", world.Ran);
        Assert.Equal((0, 0), (world.PersonAsked, world.StillBroken));
        Assert.True(world.Ran.IndexOf("recover.check") is >= 0 and var first && first < world.Ran.IndexOf("verify0") && world.Ran.IndexOf("verify0") < world.Ran.IndexOf("recover.check+2"), ran);
        // The fold drawn before the run went back never began: the next one is the only one.
        Assert.Equal(["recover.land+2"], world.Ran.Where(step => step.Contains(".land", StringComparison.Ordinal)));
        Assert.True(world.Ran.IndexOf("recover.check+2") < world.Ran.IndexOf("recover.land+2"), ran);
        Assert.Equal(needs == 2, world.Ran.Any(step => step.StartsWith("recover.remend", StringComparison.Ordinal)));
    }

    /// <summary>
    /// Where going back to a remedy's tests would leave an agent made since open, a person is asked, once: a <c>no</c> has the remedy folded as it stands, and a session that takes the
    /// run up then knows it too. Red where nothing keeps the answer: the same is asked for ever.
    /// </summary>
    /// <param name="cut">Whether the engine's process ends as the fold begins.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ANoToGoingBackToARemedysTests_HasItFolded_AndIsAskedOnce(bool cut)
    {
        var world = new World(1, items: 1, [new(Build: false, Needs: 1)])
        {
            Meets = (_, _) => true,
            Told = 1,
            RemediesTest = true,
            LeavesAnAgent = true,
            GoesBack = false,
            TestsAtOnce = 2,
            Held = (at, step) => (step == "build0" && !at.Ran.Contains("recover.check")) || (step == "recover.check" && !at.SawTheEndOf("verify0")),
            CutsAs = (step, to) => step == "recover.land" && to == nameof(FlowInstanceState.Running),
        };

        await world.DriveAsync(cut);

        Assert.Equal((1, 0), (world.PersonAsked, world.StillBroken));
        Assert.Contains("would go back to 'check'", Assert.Single(world.Questions), StringComparison.Ordinal);
        Assert.Equal(["recover.check"], world.Ran.Where(step => step.Contains(".check", StringComparison.Ordinal)));
        Assert.Equal(["recover.land"], world.Ran.Where(step => step.Contains(".land", StringComparison.Ordinal)).Distinct());
    }

    /// <summary>
    /// A remedy whose tests cannot say whether its own test ran, for a report may leave it out, is not folded beside another red: not known is hidden, and never gone. It is folded
    /// once they say the test ran and passed. Red where not known counts as passed: it is folded at once.
    /// </summary>
    [Fact]
    public async Task ARemedyWhoseReportMayLeaveItsOwnTestOut_IsNotFoldedBesideAnotherRed_TillTheTestIsSeen()
    {
        var world = new World(1, items: 1, [new(Build: false, Needs: 1), new(Build: true, Needs: 1)])
        {
            Meets = (_, _) => true,
            RemediesTest = true,
            Unreported = (of, _, visit) => of == 0 && !visit.Contains(".check+", StringComparison.Ordinal),
        };

        await world.DriveAsync(cut: false);

        // The second is the red test's: the broken build is met first.
        var ran = string.Join(", ", world.Ran);
        Assert.Equal((0, 2, 0), (world.PersonAsked, world.TriagesAsked, world.StillBroken));
        Assert.True(world.Ran.IndexOf("recover+2.check+2") is > 0 and var seen && seen < world.Ran.IndexOf("recover+2.land"), ran);
    }

    /// <summary>
    /// A remedy whose tests all pass, and did not run the very test it is there to mend, is not folded: its agent is told which test, and whether it is no more listed, was skipped or
    /// did not run, and the remedy is folded once the test is seen to pass. Nobody is asked. Red where green tests are enough.
    /// </summary>
    /// <param name="came">What the tests say of it.</param>
    /// <param name="told">The words its agent and a person read.</param>
    [Theory]
    [InlineData("absent", "is not listed there any more")]
    [InlineData("skipped", "was skipped")]
    [InlineData("notRun", "did not run")]
    public async Task ARemedyWhoseGreenTestsDidNotRunItsOwn_IsNotFolded_TillTheTestIsSeen(string came, string told)
    {
        string? error = null;
        var world = new World(1, items: 1, [new(Build: false, Needs: 1)])
        {
            Meets = (_, _) => true,
            RemediesTest = true,
            NotSeen = check => check == "recover.check" ? came : null,
            Seen = engine => error ??= engine.Instances.GetValueOrDefault("recover.check")?.Error,
        };

        await world.DriveAsync(cut: false);

        Assert.Equal((0, 1, 0), (world.PersonAsked, world.TriagesAsked, world.StillBroken));
        Assert.Equal($"what this work is there to mend was not seen to pass: 'T0.Holds' on the leg 'tests0' {told}", error);
        Assert.Equal(["recover.check", "recover.remend", "recover.check+2", "recover.land"], world.Ran.Where(step => step.StartsWith("recover.", StringComparison.Ordinal) && step.Split('.')[1][0] is 'c' or 'l' || step.Contains("remend", StringComparison.Ordinal)));
    }

    /// <summary>
    /// Where the test is never seen, for the fix renamed or removed it rightly, a person is asked once its agent's visits are spent, told so, and one answer settles it: the fix is
    /// folded as it is, and nobody is asked again.
    /// </summary>
    [Fact]
    public async Task AFixThatRemovedTheTestItMends_IsAPersonsToTake_AndOneAnswerSettlesIt()
    {
        var world = new World(1, items: 1, [new(Build: false, Needs: 1)]) { Meets = (_, _) => true, RemediesTest = true, NotSeen = _ => "absent", Accepts = true };

        await world.DriveAsync(cut: false);

        Assert.Equal((1, 1, 0), (world.PersonAsked, world.TriagesAsked, world.StillBroken));
        Assert.EndsWith(": what this work is there to mend was not seen to pass: 'T0.Holds' on the leg 'tests0' is not listed there any more. The fix may have renamed or removed it: accept takes the fix as it is", Assert.Single(world.Questions), StringComparison.Ordinal);
        Assert.Equal(3, world.Ran.Count(step => step.StartsWith("recover.remend", StringComparison.Ordinal)));
        _ = Assert.Single(world.Ran, step => step.EndsWith(".land", StringComparison.Ordinal));
    }

    /// <summary>
    /// What a person took a fix without having seen is asked for no more: the tests that run again after a review's rework of that remedy pass without it, no agent is asked to mend it and
    /// no person again, also in a session that takes the run up. Red where the answer settles only the step it was asked of.
    /// </summary>
    /// <param name="cut">Whether the engine's process ends as the rework is done.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatAPersonTookAFixWithout_IsAskedForByNoLaterTestsOfThatRemedy(bool cut)
    {
        var world = new World(1, items: 1, [new(Build: false, Needs: 1)])
        {
            Meets = (_, _) => true,
            RemediesTest = true,
            Reworks = true,
            NotSeen = _ => "absent",
            Accepts = true,
            CutsAs = (step, to) => step == "recover.rework" && to == nameof(FlowInstanceState.Done),
        };

        await world.DriveAsync(cut);

        Assert.Equal((1, 1, 0), (world.PersonAsked, world.TriagesAsked, world.StillBroken));
        Assert.Contains("recover.recheck", world.Ran);
        Assert.DoesNotContain(world.Ran, step => step.Contains("reremend", StringComparison.Ordinal));
        _ = Assert.Single(world.Ran, step => step.EndsWith(".land", StringComparison.Ordinal));
    }

    /// <summary>
    /// A remedy whose item names no test still has its tests see whether the build it is there to mend is right: its test step is not skipped. Red where a step that names no test is.
    /// </summary>
    [Fact]
    public async Task ARemedyThatNamesNoTest_StillHasItsBuildSeen()
    {
        var world = new World(1, items: 1, [new(Build: true, Needs: 1)]) { Gate = true, Meets = (_, _) => false, RemediesTest = true, Split = true, From = "named", NamesNothing = true };

        await world.DriveAsync(cut: false);

        Assert.Equal((0, 0, 0), (world.PersonAsked, world.TriagesAsked, world.StillBroken));
        Assert.Equal([("closing", "leg0/")], world.AskedToSee);
    }

    /// <summary>
    /// A leg whose build failed is mended once it was built, also where none of its tests was chosen; one whose run failed and named no test only once its tests ran.
    /// </summary>
    /// <param name="verdict">How the leg ended.</param>
    /// <param name="named">Whether it is red by a test it names; null where it is not red.</param>
    /// <param name="build">How the leg whose build failed came out.</param>
    /// <param name="run">How the leg whose run failed came out.</param>
    [Theory]
    [InlineData(LegVerdict.Passed, null, "passed", "passed")]
    [InlineData(LegVerdict.Failed, true, "passed", "passed")]
    [InlineData(LegVerdict.Failed, false, "red", "red")]
    [InlineData(LegVerdict.SkippedNotSelected, null, "passed", "notRun")]
    [InlineData(LegVerdict.Stopped, null, "notRun", "notRun")]
    public void ALegARemedyIsToMend_IsGoneOnlyWhereItsBuildOrItsRunWasSeen(LegVerdict verdict, bool? named, string build, string run)
    {
        var line = new LedgerLine("linux", verdict, TimeSpan.Zero, string.Empty, false, [], TimeSpan.Zero, TimeSpan.Zero, null, [])
        {
            Red = named is null ? null : named == true ? new LegRed([new LegRedTest("T9.Holds")]) : new LegRed([], LegRed.NoReport),
        };

        Assert.Equal((build, run), (new FlowRedToMend("linux", null, null, Build: true).CameIn(line), new FlowRedToMend("linux", null, null).CameIn(line)));
    }

    /// <summary>
    /// What a leg's line says of a test a remedy is there to mend: gone only where the reports name it as one that ran and it is not red; not known where they may not name every test.
    /// </summary>
    /// <param name="verdict">How the leg ended.</param>
    /// <param name="reported">The tests its reports name; null where it kept none.</param>
    /// <param name="skipped">Whether they say it did not run.</param>
    /// <param name="unknown">Whether they may not name every test.</param>
    /// <param name="came">How it came out.</param>
    /// <param name="unlisted">Whether the leg's listing no more holds its unit.</param>
    [Theory]
    [InlineData(LegVerdict.Passed, "T1.Holds", false, false, "passed")]
    [InlineData(LegVerdict.Passed, "T1.Holds", true, false, "skipped")]
    [InlineData(LegVerdict.Passed, "Other", false, false, "notRun")]
    [InlineData(LegVerdict.Passed, "Other", false, true, "unknown")]
    [InlineData(LegVerdict.Passed, null, false, false, "unknown")]
    [InlineData(LegVerdict.SkippedNotSelected, null, false, false, "notRun")]
    [InlineData(LegVerdict.Stopped, "T1.Holds", false, false, "notRun")]
    [InlineData(LegVerdict.Passed, "Other", false, false, "absent", true)]
    [InlineData(LegVerdict.SkippedNotSelected, null, false, false, "absent", true)]
    public void ATestARemedyIsToMend_IsGoneOnlyWhereItRanAndPassed(LegVerdict verdict, string? reported, bool skipped, bool unknown, string came, bool unlisted = false)
    {
        var line = new LedgerLine("linux", verdict, TimeSpan.Zero, string.Empty, false, [], TimeSpan.Zero, TimeSpan.Zero, null, [])
        {
            Affected = unlisted ? new AffectedLeg("linux", 1, [], [], Whole: false) { Unlisted = ["T1"] } : null,
            Reported = reported is null ? null : new LegReported([reported], unknown ? "a report was cut" : null, skipped ? [reported] : null),
        };

        Assert.Equal(came, new FlowRedToMend("linux", "T1.Holds", "T1").CameIn(line));
        Assert.Equal("notRun", new FlowRedToMend("mac", "T1.Holds", "T1").CameIn(null));
    }

    /// <summary>
    /// A failure is seen gone from a leg only where that leg's tests ran: never from one that was stopped, skipped or shows nothing it ran, nor from one whose build failed.
    /// </summary>
    /// <param name="verdict">How the leg ended.</param>
    /// <param name="named">What its one red test is named; null where it is not red.</param>
    /// <param name="seen">Whether its tests were seen to run; null where none was chosen, which hides nothing.</param>
    [Theory]
    [InlineData(LegVerdict.Passed, null, true)]
    [InlineData(LegVerdict.Failed, "T1.Holds", true)]
    [InlineData(LegVerdict.Failed, "leg", false)]
    [InlineData(LegVerdict.Stopped, null, false)]
    [InlineData(LegVerdict.SkippedUnavailable, null, false)]
    [InlineData(LegVerdict.SkippedNotSelected, null, null)]
    [InlineData(LegVerdict.NotAdmitted, null, false)]
    [InlineData(LegVerdict.Unwitnessed, null, false)]
    public void ALegThatDidNotRunItsTests_HidesWhetherAFailureIsGone(LegVerdict verdict, string? named, bool? seen)
    {
        var output = new JsonObject
        {
            ["verdicts"] = new JsonArray(new JsonObject { ["leg"] = "leg", ["verdict"] = Verdicts.Display(verdict) }),
            ["red"] = named is null ? new JsonArray() : new JsonArray(new JsonObject { ["leg"] = "leg", ["tests"] = new JsonArray(new JsonObject { ["test"] = named }) }),
        };

        Assert.Equal([new("leg", seen)], FlowOlderFailure.LegsSeen(output));
        Assert.Empty(FlowOlderFailure.LegsSeen(new JsonObject()));
    }

    /// <summary>
    /// A failure an agent alone told, which no test showed as its remedy is tested, stands on one leg with a build an item meets: neither fix waits for the
    /// other round, and nobody is asked, whether one process drives the run or another takes it up.
    /// </summary>
    /// <param name="cut">Whether the engine's process ends at one of its writes.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFailureAnAgentAloneTold_BesideABuildAnItemMeets_NeverHasTheTwoFixesWaitForEachOther(bool cut)
    {
        var world = new World(1, items: 2, [new(Build: true, Needs: 1), new(Build: true, Needs: 1)]) { Meets = (_, at) => at == 1, RemediesTest = true, OneBehindTheOther = true, Told = 1 };

        await world.DriveAsync(cut);

        Assert.Equal((0, 0), (world.PersonAsked, world.StillBroken));
    }

    /// <summary>
    /// What a remedy itself breaks where another failure's build hides it is folded unseen, and is nobody's loss: the fix of that other build shows it, or the next
    /// item tested does; it is an older failure then, triaged and fixed as any, and no item is folded before. Red where the run ends with it.
    /// </summary>
    [Fact]
    public async Task WhatARemedyBreaksBehindAnothersBuild_IsReportedByWhoSeesItNext_AndMended()
    {
        var world = new World(1, items: 2, [new(Build: true, Needs: 1), new(Build: true, Needs: 1), new(Build: true, Needs: 1)]) { Meets = (_, _) => true, RemediesTest = true, Brings = (By: 0, What: 2, Behind: 1) };

        await world.DriveAsync(cut: false);

        Assert.True(world.Brought, "the remedy was never folded with what it broke");
        Assert.Equal((0, 0), (world.PersonAsked, world.StillBroken));
    }

    /// <summary>
    /// A failure that only a remedy's tests show, and no work item meets, keeps the run from its end as any does: its fix failed, a person is asked, and only
    /// once it is folded is the run done. Red where the run ends done with it open and nobody asked.
    /// </summary>
    [Fact]
    public async Task AnOlderFailureOnlyARemedyMeets_KeepsTheRunFromItsEnd_TillItIsFixedOrDecided()
    {
        var world = new World(1, items: 2, [new(Build: true, Needs: 1), new(Build: true, Needs: 1)]) { Meets = (_, at) => at == 0, RemediesTest = true, LandFails = land => land == 2 };

        await world.DriveAsync(cut: false);

        Assert.Equal((1, 2, 0), (world.PersonAsked, world.TriagesAsked, world.StillBroken));
    }

    /// <summary>
    /// A remedy that leaves the failure it is there to fix red has its own builder asked, whatever the recovery was taken for - a check of
    /// the run that failed, an issue an agent told in its own words, or one the engine reported: never a second triage, nor a second visit.
    /// </summary>
    /// <param name="taken">What the recovery is taken for.</param>
    /// <param name="build">Whether what is red is a build, or a test the remedy names.</param>
    [Theory]
    [InlineData("gate", true)]
    [InlineData("gate", false)]
    [InlineData("agent", true)]
    [InlineData("agent", false)]
    [InlineData("engine", true)]
    [InlineData("engine", false)]
    public async Task ARemedyThatLeavesItsOwnFailureRed_MendsItItself_WhateverTheRecoveryWasTakenFor(string taken, bool build)
    {
        var world = new World(1, items: taken == "engine" ? 1 : 0, [new(build, Needs: 2)]) { Meets = (_, _) => true, RemediesTest = true, Gate = taken == "gate", Told = taken == "agent" ? 1 : 0 };

        await world.DriveAsync(cut: false);

        Assert.Equal((0, taken == "gate" ? 0 : 1), (world.PersonAsked, world.TriagesAsked));
        Assert.Equal((1, 1), (world.Ran.Count(step => step.EndsWith(".repair", StringComparison.Ordinal)), world.Ran.Count(step => step.Contains(".remend", StringComparison.Ordinal))));
    }

    /// <summary>
    /// A fix the item's own tree cannot take in, for both changed the same path: the item's builder is asked, told the path and both sides,
    /// and nothing is triaged or fixed again.
    /// </summary>
    [Fact]
    public async Task AFixTheItemsTreeCannotTakeIn_IsPutToItsBuilder_WithBothSides_AndIsFixedNoSecondTime()
    {
        var world = new World(1, items: 2, [new(Build: true, Needs: 1)]) { Meets = (_, _) => true, Conflicts = item => item == 0 };

        await world.DriveAsync(cut: false);

        Assert.Equal((0, 1), (world.PersonAsked, world.TriagesAsked));
        Assert.StartsWith("mend0", Assert.Single(world.Ran, step => step.StartsWith("mend", StringComparison.Ordinal)), StringComparison.Ordinal);
        Assert.Contains("src/0.cs", world.LeftOut, StringComparison.Ordinal);
    }

    /// <summary>
    /// A visit whose answer the engine gave, no agent asked, is none of the visits its handler may make: three broken builds met one behind
    /// the other leave the item's builder all its tries, and nobody is asked. What ends it is the fixes: each such visit follows one.
    /// </summary>
    [Fact]
    public async Task AVisitTheEngineAnswers_IsNoneOfItsHandlersBound()
    {
        var world = new World(1, items: 1, [new(Build: true, Needs: 1), new(Build: true, Needs: 1), new(Build: true, Needs: 1)]) { Meets = (_, _) => true, OneBehindTheOther = true, OwnRed = _ => true, MostMends = 1 };

        await world.DriveAsync(cut: false);

        Assert.Equal((0, 3), (world.PersonAsked, world.TriagesAsked));
        _ = Assert.Single(world.Ran, step => step.StartsWith("mend", StringComparison.Ordinal));
    }

    /// <summary>
    /// What an item's own changes broke that shows only once two broken builds before it are fixed is its builder's to mend, though its bound is
    /// one visit and the engine answered two before: those count for nothing in it. Red where they do, and a person is asked in place of the builder.
    /// </summary>
    [Fact]
    public async Task ARedOfTheItemsOwnBehindBrokenBuilds_IsItsBuildersStill_AfterVisitsTheEngineAnswered()
    {
        var world = new World(1, items: 1, [new(Build: true, Needs: 1), new(Build: true, Needs: 1)]) { Meets = (_, _) => true, OneBehindTheOther = true, OwnRed = _ => true, OwnBehind = true, MostMends = 1 };

        await world.DriveAsync(cut: false);

        Assert.Equal((0, 2), (world.PersonAsked, world.TriagesAsked));
        Assert.Equal("mend0+5", Assert.Single(world.Ran, step => step.StartsWith("mend", StringComparison.Ordinal)));
    }

    /// <summary>
    /// The person skips the fix of an older failure at its bound: that excuses no item. The skip ends that triage alone; the failure is
    /// triaged and fixed anew, once for both who still meet it, the person is asked nothing more, and only then is each folded.
    /// </summary>
    [Fact]
    public async Task AFixThePersonSkips_ExcusesNoItem_AndIsMadeAnewOnce_ForAllWhoStillMeetTheFailure()
    {
        var world = new World(1, items: 2, [new(Build: true, Needs: 1)]) { Meets = (_, _) => true, RepairFails = visit => visit == 1, Skips = true };

        await world.DriveAsync(cut: false);

        // The visit's failure, tried no more, then the bound of its triage, skipped.
        Assert.Equal((2, 2), (world.PersonAsked, world.TriagesAsked));
        Assert.Equal(["recover.repair", "recover+2.repair"], world.Ran.Where(step => step.EndsWith(".repair", StringComparison.Ordinal)));
        Assert.Equal(["fold0", "fold1"], world.Ran.Where(step => step.StartsWith("fold", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Whose fix an item's red waits for is found by the newest triage that holds the failure, never by a walk of all of them: the work
    /// of a run whose every item meets one broken build grows evenly with its items - also where the handler that answers an item's red has a
    /// handler of its own, which its <c>then</c> waits for. Red where each item's red has every triage of the failure looked at.
    /// </summary>
    /// <param name="takesIn">Whether the end of what mends an item's red raises a handler of its own.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OneFailureManyItemsMeet_TakesWorkLinearInThem(bool takesIn)
    {
        var steps = new Dictionary<int, long>();

        // Each number told in the run's names - an item's, a triage's visit's - past the first nine has two digits, at every size, and none of the run's own order comes to four.
        foreach (var items in new[] { 20, 40, 60 })
        {
            var world = new World(1, items, [new(Build: true, Needs: 1)]) { Meets = (_, _) => true, InTurn = true, MendsTakeIn = takesIn };
            steps[items] = await DssHarness.Core.Work.CountedAsync(() => world.DriveAsync(cut: false), operations: true);
            Assert.Equal(takesIn ? items : 0, world.Ran.Count(step => step.StartsWith("mended", StringComparison.Ordinal)));
        }

        _ = LinearWork.Grows(items => steps[items], 20, "one broken build every item meets");
    }

    /// <summary>One thing broken before every item.</summary>
    /// <param name="Build">Whether it is a build, or a test.</param>
    /// <param name="Needs">How many fixes put it right.</param>
    /// <param name="LegByLeg">Whether it is met on two legs, the first of which its first fix puts right.</param>
    private sealed record Broken(bool Build, int Needs, bool LegByLeg = false);

    /// <summary>A run of work items over a tree that holds failures older than all of them: its workflow, what each step of it does to that tree, and the rules it is held to.</summary>
    private sealed class World : IFlowStepRunner, IFlowRunnerFacts
    {
        private const int Sessions = 60;
        private const int Idle = 2000;

        /// <summary>More steps than any of these runs starts: one that goes round starts them for ever.</summary>
        private const int MostRuns = 1200;

        private readonly int _seed;
        private readonly int _items;
        private readonly IReadOnlyList<Broken> _broken;
        private WorkflowDefinition? _read;
        private readonly TimerClock _clock = new() { OnItsMover = true };
        private readonly List<(FlowStepRun Run, FlowStepResult Result, TaskCompletionSource<FlowStepResult> Ending)> _asked = [];
        private readonly int[] _fixed;
        private readonly Dictionary<int, int> _landed = [];
        private readonly Dictionary<string, string> _remedies = new(StringComparer.Ordinal);
        private readonly HashSet<string> _breaking = new(StringComparer.Ordinal);

        /// <summary>What each remedy's tree held before the remedy's own work.</summary>
        private readonly Dictionary<string, int[]> _without = new(StringComparer.Ordinal);

        /// <summary>The failures each test step's tests showed, by its spelling.</summary>
        private readonly Dictionary<string, HashSet<int>> _shows = new(StringComparer.Ordinal);

        /// <summary>How many remedies of each failure were folded though nobody could tell whether it is gone (<see cref="_blind"/>): what is left of it is shown later, and fixed by one more.</summary>
        private readonly Dictionary<int, int> _foldedBlind = [];

        /// <summary>The remedies whose last tests did not show whether their own failure, which a leg had shown before them, is gone.</summary>
        private readonly Dictionary<string, string> _unseen = new(StringComparer.Ordinal);

        /// <summary>The remedies whose last tests ran nothing on the leg of their own failure, which no leg had shown before them: nobody could tell whether it is gone.</summary>
        private readonly HashSet<string> _blind = new(StringComparer.Ordinal);

        /// <summary>The remedies whose last tests did not run the very test they are there to mend (<see cref="NotSeen"/>).</summary>
        private readonly HashSet<string> _untested = new(StringComparer.Ordinal);

        /// <summary>The build each remedy's tests met last in the place of the one they met without it.</summary>
        private readonly Dictionary<string, int> _behind = new(StringComparer.Ordinal);

        private const string MainTree = "";

        /// <summary>The trees that hold what a remedy brought, the main tree by <see cref="MainTree"/>.</summary>
        private readonly HashSet<string> _bringing = new(StringComparer.Ordinal);

        /// <summary>The failures another's remedy put right beside its own, which came to light by it and which nobody held.</summary>
        private readonly HashSet<int> _mendedBeside = [];

        /// <summary>The failures the tests of an item, a remedy or the gate showed.</summary>
        private readonly HashSet<int> _shown = [];
        private readonly HashSet<int> _toldAsBuilt = [];
        private readonly Dictionary<int, int> _joined = [];
        private readonly Dictionary<int, int> _toldAgain = [];
        private readonly HashSet<string> _conflicting = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int[]> _trees = new(StringComparer.Ordinal);
        private readonly Dictionary<int, string> _agents = [];
        private readonly HashSet<int> _mended = [];
        private readonly Dictionary<int, bool> _green = [];
        private readonly Dictionary<int, int> _triaged = [];
        private readonly List<string> _wrong = [];
        private FlowCoordinator? _engine;
        private CrashingRecords? _crashing;
        private CancellationTokenSource? _process;
        private int _writes;
        private int _idle;
        private int _passes;
        private int _repairs;
        private int _landings;
        private int _waitedLast;
        private int _held;

        /// <summary>More passes than any step held back waits for (<see cref="Held"/>).</summary>
        private const int MostHeld = 200;
        private bool _inSession;

        /// <summary>Whether a process's end may lose that a step was done, so another has it done again.</summary>
        private bool _mayRunAgain;
        private (TaskCompletionSource<FlowStepResult>? Asking, Task<IReadOnlyList<string>>? Found, Task? Pass, int Passes) _looks;

        /// <summary>The passes made for each look: more than the engine takes to read all it was told before, so what it does of that is done before the look ends, however long that took.</summary>
        private const int PassesForALook = 25;

        public World(int seed, int items, IReadOnlyList<Broken> broken)
        {
            (_seed, _items, _broken, _fixed) = (seed, items, broken, new int[broken.Count]);
        }

        /// <summary>The workflow, as what the world was given says it.</summary>
        private WorkflowDefinition Definition => _read ??= WorkflowFileParser.Parse("workflows/flow/flow.yml", Text());

        /// <summary>Whether an item's tests meet a failure: its leg is one the failure's build is of, or its step names the failure's test.</summary>
        public Func<int, int, bool> Meets { get; init; } = (_, _) => false;

        /// <summary>Whether an item's changes alone choose a test that was red before it.</summary>
        public Func<int, bool> Beside { get; init; } = _ => false;

        /// <summary>Whether an item's first tests are red by its own changes too.</summary>
        public Func<int, bool> OwnRed { get; init; } = _ => false;

        /// <summary>Whether what an item's own changes broke shows only once no build of its tree is broken.</summary>
        public bool OwnBehind { get; init; }

        /// <summary>Whether a visit that fixes fails, by its number among them all.</summary>
        public Func<int, bool> RepairFails { get; init; } = _ => false;

        /// <summary>Whether each remedy is built in a tree of its own, and tested there on every leg, before it is folded.</summary>
        public bool RemediesTest { get; init; }

        /// <summary>Whether the first try of a failure's remedy breaks something of its own, by the failure.</summary>
        public Func<int, bool> RemedyBreaks { get; init; } = _ => false;

        /// <summary>The failure whose remedy brings another, which one, and the one whose build hides it; null where none does.</summary>
        public (int By, int What, int Behind)? Brings { get; init; }

        /// <summary>Whether the remedy that brings a failure was folded.</summary>
        public bool Brought => _bringing.Contains(MainTree);

        /// <summary>How many failures the main tree still holds.</summary>
        public int StillBroken => _broken.Index().Count(one => Stands(MainTree, _fixed, one.Index));

        /// <summary>Whether a remedy's fold fails, by its number among them all.</summary>
        public Func<int, bool> LandFails { get; init; } = _ => false;

        /// <summary>What a remedy's green tests say of the very test it is there to mend, by the test step's spelling, where they did not run it: its outcome; null where they did.</summary>
        public Func<string, string?> NotSeen { get; init; } = _ => null;

        /// <summary>Whether the person takes an ending as it stands, where that is asked.</summary>
        public bool Accepts { get; init; }

        /// <summary>The questions the person was asked, in their words.</summary>
        public List<string> Questions { get; } = [];

        /// <summary>Whether a check of the run, of no work item, meets the first failure, and the recovery is taken for it.</summary>
        public bool Gate { get; init; }

        /// <summary>How many of the failures, from the first, an agent tells of in words of its own.</summary>
        public int Told { get; init; }

        /// <summary>Whether what an item changed conflicts with the fix its tree is to take in.</summary>
        public Func<int, bool> Conflicts { get; init; } = _ => false;

        /// <summary>Whether a tree shows each failure only once the ones before it are fixed, all of them on one leg.</summary>
        public bool OneBehindTheOther { get; init; }

        /// <summary>Why each red leg of an item may have failed beyond the tests it names; null where none may. Its builder, asked for that, finds nothing, and the leg fails no more by it.</summary>
        public string? Beyond { get; init; }

        /// <summary>What an item's builder, mending its own red, tells of in words of its own; null for nothing.</summary>
        public Func<int, FlowPreExistingReport?> BuildersTell { get; init; } = _ => null;

        /// <summary>Whether the recovery declares no take-in, so no tree made before a fix ever has it.</summary>
        public bool NoTakeIn { get; init; }

        /// <summary>Whether each take-in fails by something other than a conflict.</summary>
        public bool TakeInsFail { get; init; }

        /// <summary>Whether a builder asked of a red its tree has for want of a fix changes nothing of it.</summary>
        public bool NeverMerges { get; init; }

        /// <summary>Whether the run is left where it asks a person, unanswered.</summary>
        public bool EndsAsked { get; init; }

        /// <summary>The one question the run was left at (<see cref="EndsAsked"/>), by its kind.</summary>
        public string? Asked { get; private set; }

        /// <summary>That question, as the person reads it.</summary>
        public string? AskedWhat { get; private set; }

        /// <summary>Whether each item's builder tells, in words of its own, of every failure it meets as it builds, before any test shows one.</summary>
        public bool BuildersTellAsTheyBuild { get; init; }

        /// <summary>Which item's builder begins only once nothing else is at work, its tree made at the run's start.</summary>
        public Func<int, bool> BeginsLast { get; init; } = _ => false;

        /// <summary>Whether what an item's builder told of a failure told of before is found to share its cause, not to be the same: by the item and the failure.</summary>
        public Func<int, int, bool> Joins { get; init; } = (_, _) => false;

        /// <summary>How many triages answered that their issue is one taken before, or shares its cause.</summary>
        public int Repeats { get; private set; }

        /// <summary>How many issues of another fault than its failures a triage was asked of.</summary>
        public int OthersTriaged { get; private set; }

        /// <summary>How many visits an item's repair may make.</summary>
        public int MostMends { get; init; } = 20;

        /// <summary>How many remedies were folded with another failure red in their tree.</summary>
        public int LandedBesideRed { get; private set; }

        /// <summary>What the last item's builder asked was told its tree's take-in left out.</summary>
        public string LeftOut { get; private set; } = string.Empty;

        /// <summary>Whether a fix may make one visit alone, and the person skips it at that bound: it is triaged once more then.</summary>
        public bool Skips { get; init; }

        /// <summary>Which step ends only once nothing else is at work.</summary>
        public Func<string, bool> EndsLast { get; init; } = _ => false;

        /// <summary>Whether the changes of a failure's remedy choose none of the tests of a leg, which shows nothing then.</summary>
        public Func<int, string, bool> Unselected { get; init; } = (_, _) => false;

        /// <summary>Whether the report of a leg, of a failure's remedy's tests, does not name the test that showed the failure, by the failure, the leg and the test step's spelling.</summary>
        public Func<int, string, string, bool> Unreported { get; init; } = (_, _, _) => false;

        /// <summary>What the last check of a diagnosis was handed as what its items must name; null for nothing.</summary>
        public string? ToName { get; private set; }

        /// <summary>What the tests of a remedy of several were asked to show again, by its item.</summary>
        public List<(string Item, string Red)> AskedToSee { get; } = [];

        /// <summary>Whether a diagnosis gives two items, of which the second alone turns its failure green.</summary>
        public bool Split { get; init; }

        /// <summary>What chooses the tests of each of those items' remedies; null for all of them.</summary>
        public string? From { get; init; }

        /// <summary>Whether those items name no test.</summary>
        public bool NamesNothing { get; init; }

        /// <summary>The tests each of those items' test step was handed by name, by the item.</summary>
        public Dictionary<string, IReadOnlyList<string>> Handed { get; } = new(StringComparer.Ordinal);

        /// <summary>Which change of a step the engine's process ends at once it is written, by the step's spelling and the state it turned to; null for a write the seed names.</summary>
        public Func<string?, string?, bool>? CutsAs { get; init; }

        /// <summary>The write of the run its process ends at, and whether that write is made; null where the seed draws both.</summary>
        public (int Write, bool Lands)? CutsAt { get; set; }

        /// <summary>
        /// Whether what is at work ends in the order it was asked for, not as the seed says, each only once the engine did all that follows from the
        /// end before it (<see cref="TheWaitTurns"/>), one agent at a time and none waiting for another's place: so what a run takes is the same for each item.
        /// </summary>
        public bool InTurn { get; init; }

        /// <summary>How many processes the steps that run legs may have at once; null for what a run has where its file says nothing.</summary>
        public int? TestsAtOnce { get; init; }

        /// <summary>Whether a remedy has a group between its tests and its fold that makes an agent nobody folds.</summary>
        public bool LeavesAnAgent { get; init; }

        /// <summary>Whether a remedy is worked on once more after its tests, as after a review, and tested again.</summary>
        public bool Reworks { get; init; }

        /// <summary>Whether the person has the run go back over an agent still open.</summary>
        public bool GoesBack { get; init; } = true;

        /// <summary>Whether a step at work may not end yet, as the world stands: for a row that says which step ends before which.</summary>
        public Func<World, string, bool> Held { get; init; } = (_, _) => false;

        /// <summary>Whether the engine has seen a step end.</summary>
        public bool SawTheEndOf(string step) => _engine!.Instances.TryGetValue(step, out var seen) && seen.State is FlowInstanceState.Failed or FlowInstanceState.Done;

        /// <summary>Whether what mends an item's red has a handler of its own, raised as it ends done.</summary>
        public bool MendsTakeIn { get; init; }

        /// <summary>The items, by their numbers: two digits each where what the run takes is counted, for the characters of a name are counted too.</summary>
        private IEnumerable<int> Items => Enumerable.Range(InTurn ? 10 : 0, _items);

        /// <summary>Told of the engine as each of its passes ends.</summary>
        public Action<FlowCoordinator>? Seen { get; set; }

        /// <summary>Each step the run asked of its runner, by its spelling, in order.</summary>
        public List<string> Ran { get; } = [];

        /// <summary>What the agent of the last triage that asked one is told of an answer that says its issue unproven.</summary>
        public Task<IReadOnlyList<string>>? ToldOfUnproven { get; private set; }

        /// <summary>What it is told of an answer that has its issue fixed.</summary>
        public Task<IReadOnlyList<string>>? ToldOfAFix { get; private set; }

        /// <summary>How many triages asked an agent.</summary>
        public int TriagesAsked => _triaged.Values.Sum();

        /// <summary>How many questions a person was asked.</summary>
        public int PersonAsked { get; private set; }

        /// <summary>The visits of the recovery these workflows allow, of one issue and of one behind the other alike: what the workflows the harness ships allow.</summary>
        private const int Bound = 5;

        /// <summary>How many fixes stood one behind the other at most, in a run that ended.</summary>
        public int MostBehind { get; private set; }

        /// <summary>What the person was asked, of what, and what they answered.</summary>
        private readonly List<string> _askedOf = [];

        /// <summary>A world drawn from <paramref name="seed"/>, with what a remedy, a tree and a take-in may do beside where <paramref name="wide"/>.</summary>
        /// <param name="seed">The seed.</param>
        /// <param name="wide">Whether it is drawn wider.</param>
        /// <param name="words">Whether the builders tell of the failures they meet as they build, in words of their own.</param>
        /// <param name="unchosen">Whether every remedy is tested, and its changes may leave the leg that showed its failure out, or that leg's report may not name it.</param>
        public static World Drawn(int seed, bool wide, bool words = false, bool unchosen = false)
        {
            var broken = Enumerable.Range(0, 1 + Of(seed, "failures", 3)).Select(at => new Broken(Of(seed, $"build {at}", 2) == 0, Needs: Of(seed, $"needs {at}", 4) == 0 ? 2 : 1)).ToList();

            return new World(seed, 2 + Of(seed, "items", 4), broken)
            {
                Meets = (item, at) => Of(seed, $"{item} meets {at}", 3) != 0,
                Beside = item => Of(seed, $"{item} beside", 3) == 0,
                OwnRed = item => Of(seed, $"{item} own", 4) == 0,
                RepairFails = visit => Of(seed, $"repair {visit}", 6) == 0,
                RemediesTest = unchosen || (wide && Of(seed, "remedies test", 2) == 0),
                Unselected = (of, leg) => unchosen && leg is not ("all" or "own" or "beside") && Of(seed, $"{Number(of)} unchosen on {leg}", 4) == 0,
                Unreported = (of, leg, visit) => unchosen && Of(seed, $"{Number(of)} unreported on {leg} in {visit}", 8) == 0,
                RemedyBreaks = at => wide && Of(seed, $"remedy {at} breaks", 4) == 0,
                Conflicts = item => wide && Of(seed, $"{item} conflicts", 5) == 0,
                OneBehindTheOther = wide && Of(seed, "one behind the other", 3) == 0,
                BuildersTellAsTheyBuild = words,
                BeginsLast = item => words && Of(seed, $"{item} begins last", 5) == 0,
                Joins = (item, at) => words && Of(seed, $"{item} joins {at}", 3) == 0,
                Told = wide ? Math.Min(broken.Count, Math.Max(0, Of(seed, "told", 5) - 2)) : 0,
            };
        }

        public static string Number(int number) => number.ToString(CultureInfo.InvariantCulture);

        /// <summary>A number from 0 below <paramref name="below"/>, drawn from the seed and <paramref name="what"/>.</summary>
        private static int Of(int seed, string what, int below)
        {
            var mixed = 2_166_136_261u;

            foreach (var letter in $"{Number(seed)}|{what}")
            {
                mixed = unchecked((mixed ^ letter) * 16_777_619u);
            }

            mixed ^= mixed >> 15;
            mixed = unchecked(mixed * 2_246_822_519u);
            return (int)((mixed ^ (mixed >> 13)) % (uint)below);
        }

        private string Text()
            => $"name: flow\n{(TestsAtOnce is { } atOnce ? $"maxParallelProcesses: {Number(atOnce)}\n" : string.Empty)}maxOpenAgents: {Number(InTurn ? 200 : 12)}\nmaxReasoningAgents: {Number(InTurn ? 1 : 1 + Of(_seed, "seats", 3))}\n"
                + $"recover:\n  onSuccess: failed-step\n  onFailure: pause\n  maxVisits: {(Skips ? 1 : Bound)}\n  steps:\n"
                + (Split ? SplitRemedy.Replace("name: check\n          type: test\n", $"name: check\n          type: test\n{(From is null ? string.Empty : $"          filterFrom: {From}\n{(From == "named" ? "          filter: 'item.tests'\n" : string.Empty)}")}", StringComparison.Ordinal) : RemediesTest ? Tested() : "    - name: repair\n      type: orient\n")
                + (NoTakeIn ? string.Empty : "    - name: take-in\n      type: refresh\n      of: source\n      all: true\n      answers:\n        foldConflicts: fail\n      onFailure: continue\n") + "steps:\n"
                + (Gate ? "  - name: gate\n    type: test\n    onFailure: recover\n" : string.Empty)
                + string.Concat(Enumerable.Range(0, Told).Select(at => $"  - name: look{Number(at)}\n    type: reason\n    prompt: work.md\n    outputs: work.json\n    onPreExisting: triage\n"))
                + string.Concat(Items.Select(item => $$"""
                      - name: own{{item}}
                        type: create-agent
                        agent: worker.md
                    {{(BeginsLast(item) ? $"  - name: late{Number(item)}\n    type: orient\n    dependsOn: [own{Number(item)}]\n" : string.Empty)}}  - name: build{{item}}
                        type: reason
                        in: own{{item}}
                        dependsOn: [{{(BeginsLast(item) ? "late" : "own")}}{{item}}]
                        prompt: work.md
                        outputs: work.json
                        onPreExisting: triage
                      - name: verify{{item}}
                        type: test
                        in: own{{item}}
                        dependsOn: [build{{item}}]
                      - name: mend{{item}}
                        type: reason
                        resume: build{{item}}
                        on:
                          step: verify{{item}}
                          outcome: failure
                          codes: [20]
                        then: verify{{item}}
                        maxVisits: {{MostMends}}
                        prompt: work.md
                        outputs: work.json
                        onPreExisting: triage
                      - name: fold{{item}}
                        type: fold
                        of: own{{item}}
                        dependsOn: [verify{{item}}, mend{{item}}]

                    """.ReplaceLineEndings("\n")
                    + (MendsTakeIn ? $"  - name: mended{Number(item)}\n    type: refresh\n    of: own{Number(item)}\n    all: true\n    on:\n      step: mend{Number(item)}\n      outcome: success\n    answers:\n      foldConflicts: fail\n    onFailure: continue\n" : string.Empty)))
                + "  - name: triage\n    type: reason\n    prompt: triage.md\n    outputs: pre-existing.json\n    raised: preExisting\n    onAddress: recover\n" + (Skips ? "    skippable: true\n" : string.Empty);

        /// <summary>The steps of a remedy that is tested in a tree of its own before it is folded.</summary>
        private static readonly string TestedRemedy
            = """
                    - name: tree
                      type: create-agent
                      agent: worker.md
                    - name: repair
                      type: reason
                      in: tree
                      dependsOn: [tree]
                      prompt: work.md
                      outputs: work.json
                      onPreExisting: triage
                    - name: check
                      type: test
                      in: tree
                      dependsOn: [repair]
                    - name: remend
                      type: reason
                      resume: repair
                      on:
                        step: check
                        outcome: failure
                        codes: [20]
                      then: check
                      maxVisits: 3
                      prompt: work.md
                      outputs: work.json
                      onPreExisting: triage
                    - name: land
                      type: fold
                      of: tree
                      dependsOn: [check, remend]

                """.ReplaceLineEndings("\n");

        /// <summary>A group that makes an agent nobody folds.</summary>
        private static readonly string Aside
            = """
                    - name: aside
                      dependsOn: [check]
                      steps:
                        - name: other
                          type: create-agent
                          agent: worker.md

                """.ReplaceLineEndings("\n");

        /// <summary>What a review has done of a remedy once its tests passed, and its tests after that.</summary>
        private static readonly string Rework
            = """
                    - name: rework
                      type: reason
                      resume: repair
                      dependsOn: [check, remend]
                      prompt: work.md
                      outputs: work.json
                    - name: recheck
                      type: test
                      in: tree
                      dependsOn: [rework]
                    - name: reremend
                      type: reason
                      resume: repair
                      on:
                        step: recheck
                        outcome: failure
                        codes: [20]
                      then: recheck
                      maxVisits: 3
                      prompt: work.md
                      outputs: work.json
                      onPreExisting: triage

                """.ReplaceLineEndings("\n");

        /// <summary>The steps of a remedy that is tested before it is folded, with what the world was given beside them.</summary>
        private string Tested()
            => LeavesAnAgent ? TestedRemedy.Replace("    - name: land\n", $"{Aside}    - name: land\n", StringComparison.Ordinal).Replace("dependsOn: [check, remend]", "dependsOn: [check, remend, aside]", StringComparison.Ordinal)
                : Reworks ? TestedRemedy.Replace("    - name: land\n", $"{Rework}    - name: land\n", StringComparison.Ordinal).Replace("of: tree\n      dependsOn: [check, remend]", "of: tree\n      dependsOn: [recheck, reremend]", StringComparison.Ordinal)
                : TestedRemedy;

        /// <summary>The same of each item a diagnosis gives.</summary>
        private static readonly string SplitRemedy
            = "    - name: items\n      type: validate-plan\n      items: 'source.step'\n    - name: remedies\n      dependsOn: [items]\n      forEach: 'items.items'\n      steps:\n"
                + string.Concat(TestedRemedy.TrimEnd('\n').Split('\n').Select(line => $"    {line}\n"));

        /// <summary>Drives the run to its end, held to the rules.</summary>
        /// <param name="cut">Whether the engine's process ends at one of its writes, and another takes the run up.</param>
        public async Task DriveAsync(bool cut)
        {
            // A run no process of which ends keeps nothing on the disk: it is never taken up.
            _mayRunAgain = cut;
            using var temp = cut ? new TempDirectory() : null;
            var harness = cut ? new HarnessFactory() : null;
            var layout = temp is null ? null : OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
            var records = Kept();

            try
            {
                _engine = Engine(records, resume: null, cut);

                for (var session = 1; ; session++)
                {
                    Assert.True(session <= Sessions, $"the run goes round, a person was asked {PersonAsked} times ({string.Join(", ", _askedOf)}), and last [{string.Join("; ", _engine.Instances.Values.Where(step => step.Error is not null).Select(step => $"{step.Spelling}: {step.Error}"))}]: {OlderIssueRules.Standing(_engine)}");
                    FlowRunStatus ended;

                    try
                    {
                        ended = await SessionAsync(_engine);
                    }
                    catch (HarnessException refused) when (session > 1 && cut && refused.ExitCode == HarnessExit.Refused && _engine.OpenQuestions.Count > 0)
                    {
                        // All that is left waits for the question the process that ended had asked: the session is refused, and the run taken up with its answer.
                        (_crashing, ended) = (null, FlowRunStatus.Paused);
                        _engine = TakenUp();
                    }

                    var wasCut = _crashing is { Ended: true };

                    if (ended == FlowRunStatus.Done && !wasCut)
                    {
                        Assert.True(_engine.OpenQuestions.Count == 0, $"the run is done, and [{string.Join(", ", _engine.OpenQuestions.Select(left => $"{left.Id} {left.Kind} of {left.AskedBy(_engine)}"))}] stand open");
                        break;
                    }

                    Assert.True(wasCut || ended == FlowRunStatus.Paused, $"the run ended {ended}: {OlderIssueRules.Standing(_engine)}");

                    if (wasCut)
                    {
                        _engine = TakenUp();
                    }

                    if (EndsAsked && !wasCut && _engine.OpenQuestions.Count > 0)
                    {
                        Asked = Assert.Single(_engine.OpenQuestions).Kind; AskedWhat = _engine.OpenQuestions[0].Problem;
                        return;
                    }

                    if (ended == FlowRunStatus.Paused && !wasCut && _engine.OpenQuestions.Count == 0 && harness is not null)
                    {
                        // A person's pause: another process takes the run up.
                        _engine = TakenUp();
                    }

                    // Each question a person sees has a step that waits for its answer: one whose step is gone past, ended or runs anew was to be withdrawn.
                    var waited = DssHarness.Core.Work.Uncounted(() => _engine.Instances.Values.Where(step => step.WaitingQuestion is not null).Select(step => step.WaitingQuestion!).ToHashSet(StringComparer.Ordinal));
                    Assert.True(wasCut || _engine.OpenQuestions.All(asked => waited.Contains(asked.Id)), $"[{string.Join(", ", _engine.OpenQuestions.Where(asked => !waited.Contains(asked.Id)).Select(left => $"{left.Id} {left.Kind} of {left.AskedBy(_engine)}"))}] stand open, and no step waits for them");

                    // A run a process's end cut is taken up before a person answers: a question may still owe its recommendation, which a session seeks.
                    if (_engine.OpenQuestions.Count > 0 && !wasCut)
                    {
                        var open = _engine.OpenQuestions[0];
                        var answer = open.Held.FirstOrDefault(option => (Skips && option.Answer == "skip") || (Accepts && option.Answer == "accept") || (!GoesBack && option.Answer == "no")) ?? open.Held.First(option => option.Answer is not ("abort" or "idea" or "stop" or "continue" or "fail" or "skip" or "ignore"));
                        PersonAsked++;
                        Questions.Add(open.Problem);
                        _askedOf.Add($"{open.Kind} of {open.AskedBy(_engine)}: {answer.Answer}");
                        Assert.True(_engine.TryAnswer(open.Id, answer.Answer, answer.Text && !answer.TextOptional ? "as it says" : null, out var problem), problem);
                    }
                }
            }
            finally
            {
                records?.Dispose();
            }

            Assert.True(_wrong.Count == 0, DssHarness.Core.Work.Uncounted(() => $"{string.Join("; ", _wrong)}\n{string.Join(", ", Ran)}\n{OlderIssueRules.Standing(_engine)}"));
            var steps = DssHarness.Core.Work.Uncounted(() => _engine.Instances);
            Assert.All(Items, item => Assert.Equal(FlowInstanceState.Done, steps[$"fold{item}"].State));

            // No fix stands behind more of them than the recovery's bound, unless a person answered for it: what would go round for ever is red by its
            // number, not by the time it takes. The most of any run that went right is kept, for the bound a workflow is to be given.
            var behind = steps.Values.Select(step => step.Behind?.Count ?? 0).DefaultIfEmpty().Max();
            Assert.True(behind <= Bound + PersonAsked, DssHarness.Core.Work.Uncounted(() => $"{behind} fixes stand one behind the other\n{string.Join(", ", Ran)}\n{OlderIssueRules.Standing(_engine)}"));
            MostBehind = behind;

            // Each circle of fixes lets itself go: no answer of an agent has one stand till a person cuts it.
            Assert.All(steps.Values, step => Assert.True(step.WaitsCut.Count == 0, DssHarness.Core.Work.Uncounted(() => $"{step.Spelling} was failed for a circle\n{string.Join(", ", Ran)}\n{OlderIssueRules.Standing(_engine)}")));

            for (var at = 0; at < _broken.Count; at++)
            {
                // A fix whose record a process's end lost is made again: one more, at most. What an agent alone told, and no test shows, takes one: nothing says that it did not hold.
                var met = _shown.Contains(at) || at < Told || _toldAsBuilt.Contains(at);
                var most = (met ? _broken[at].Needs : 0) + (met && cut ? 1 : 0);
                var said = DssHarness.Core.Work.Uncounted(() => $"\n{string.Join(", ", Ran)}\n{OlderIssueRules.Standing(_engine)}");
                var least = met && !_mendedBeside.Contains(at) ? RemediesTest || !_shown.Contains(at) ? 1 : _broken[at].Needs : 0;
                most = RemediesTest ? (met ? 1 : 0) + (met && cut ? 1 : 0) : most;
                // A join late for the fix it joined is given one of its own; and what a builder tells again after the fix is taken for that fix not holding.
                most += _joined.GetValueOrDefault(at) + _toldAgain.GetValueOrDefault(at) + _foldedBlind.GetValueOrDefault(at);
                var fixes = _landed.GetValueOrDefault(at);
                Assert.True(fixes <= most && fixes >= least, $"failure {Number(at)}, which takes {Number(least)}, was fixed {Number(fixes)} times{said}");
                Assert.True(_triaged.GetValueOrDefault(at) <= most + (Skips ? 1 : 0), $"failure {Number(at)} was triaged by {Number(_triaged.GetValueOrDefault(at))} agents{said}");
            }

            // The run as its records hold it, in another process's engine.
            FlowCoordinator TakenUp()
            {
                _asked.Clear();
                _looks = default;
                records!.Dispose();
                records = Kept();
                return Engine(records, new FlowResume(harness!.OrchestrationStore, layout!, harness.FileSystem).Load(Definition, harness.OrchestrationStore.ReadDefinition(layout!)!), cut: false);
            }

            FlowRunRecords? Kept() => harness is null ? null : new(harness.FileSystem, harness.OrchestrationStore, layout!, FlowRunContext.Of("r1", Definition));
        }

        private FlowCoordinator Engine(FlowRunRecords? records, FlowResumeState? resume, bool cut)
        {
            IFlowRecords? kept = records;
            _crashing = null;

            if (cut)
            {
                var at = CutsAt?.Write ?? 1 + Of(_seed, "cut at", 40 * _items);
                kept = _crashing = new CrashingRecords(records!, _ => false, lands: CutsAt?.Lands ?? (CutsAs is not null || Of(_seed, "the cut lands", 2) == 0), picksStep: CutsAs ?? ((_, _) => ++_writes == at), picksQuestions: _ => CutsAs is null && ++_writes == at);
            }

            return TestAdvice.Coordinator(Definition, this, this, _clock, records: new PassEnds(kept, APassEnds), resume: resume, runName: "r1", deleteAgent: (_, _, _) => Task.FromResult(new CommandOutcome(HarnessExit.Success, string.Empty)), startAsking: asking => asking(), asTheLoopsWaitTurns: InTurn ? TheWaitTurns : null);
        }

        private async Task<FlowRunStatus> SessionAsync(FlowCoordinator engine)
        {
            using var process = CancellationTokenSource.CreateLinkedTokenSource(Token);
            (_process, _idle, _inSession) = (process, 0, true);

            try
            {
                var session = Task.Run(() => engine.RunAsync(process.Token), Token);

                // A session goes on for as long as its passes end; one that ends none waits on nothing the world holds.
                for (var (passes, since) = (-1, TimeProvider.System.GetTimestamp()); await Task.WhenAny(session, Task.Delay(TimeSpan.FromSeconds(1), Token)) != session;)
                {
                    Token.ThrowIfCancellationRequested();

                    if (passes != Volatile.Read(ref _passes))
                    {
                        (passes, since) = (Volatile.Read(ref _passes), TimeProvider.System.GetTimestamp());
                    }
                    else if (TimeProvider.System.GetElapsedTime(since) > TestBound.Hang.Span)
                    {
                        throw new InvalidOperationException($"no pass of the run ends, and the world runs [{string.Join(", ", _asked.Select(asked => asked.Run.Spelling))}]{(_crashing is { Ended: true } ? ", its process having ended" : string.Empty)}: {string.Join(", ", Ran)}\n{OlderIssueRules.Standing(engine)}");
                    }
                }

                return (await session).Status;
            }
            catch (Exception) when (_crashing is { Ended: true } && process.IsCancellationRequested && !Token.IsCancellationRequested)
            {
                return FlowRunStatus.Stopped;
            }
            catch (OperationCanceledException) when (!Token.IsCancellationRequested)
            {
                throw new InvalidOperationException($"the run stands still, or goes round: {string.Join(", ", Ran.Take(120))}\n{OlderIssueRules.Standing(engine)}");
            }
            finally
            {
                _inSession = false;
            }
        }

        /// <summary>As a pass of the engine ends, one step at work ends: which is the seed's to say. In turn, none does before the engine waits (<see cref="TheWaitTurns"/>).</summary>
        private void APassEnds()
        {
            Volatile.Write(ref _passes, _passes + 1);

            if (!InTurn)
            {
                OneEnds();
            }
        }

        /// <summary>
        /// In turn, the step asked for first ends once the engine has read all it was told and waits on the steps at work alone: so all that
        /// follows from one step's end is done before another ends. A step that ended with each pass would end faster than the engine, which
        /// reads one message a pass, reads what follows from it - more than one message - and the messages left over then stand between those
        /// of other items in an order that is another for each item, though the work is no more: a count of it is a few steps off even.
        /// </summary>
        private void TheWaitTurns()
        {
            lock (_asked)
            {
                if (_engine?.LoopWaitsOn() is { } waits && waits.Calls == _asked.Count)
                {
                    OneEnds();
                }
            }
        }

        /// <summary>Whether a step ends only once nothing else is at work.</summary>
        private bool IsLast(string step) => EndsLast(step) || step.StartsWith("late", StringComparison.Ordinal);

        /// <summary>Ends one step at work, or, where none is, has the clock go on.</summary>
        private void OneEnds()
        {
            if (!_inSession)
            {
                return;
            }

            if (_crashing is { Ended: true } || (_asked.Count == 0 && ++_idle > Idle) || Ran.Count > MostRuns)
            {
                _ = _process!.CancelAsync();
                return;
            }

            Seen?.Invoke(_engine!);

            if (_asked.Count == 0)
            {
                _clock.Advance(TimeSpan.FromHours(1));
                return;
            }

            _idle = 0;

            // What it answers itself the engine reads after the pass that asked: a step to end last waits a few passes more, each made by an answer to no question.
            if (!InTurn && _asked.All(asked => IsLast(asked.Run.Spelling)) && ++_waitedLast <= 25)
            {
                _ = _engine!.OfferAnswerAsync("q0", "retry", null);
                return;
            }

            // Read only as far as it is asked: in turn the first alone, for a row that counts the engine's work would else count a name spelt for every step at work each time one ends.
            var free = _asked.Where(asked => !Held(this, asked.Run.Spelling));

            if (_looks.Asking is null && !free.Any())
            {
                // All at work waits for what the engine has yet to read: it makes another pass.
                if (++_held > MostHeld)
                {
                    Wrong(true, $"what may not end yet waits for ever: {string.Join(", ", _asked.Select(asked => asked.Run.Spelling))} of {string.Join(", ", Ran)}; {OlderIssueRules.Standing(_engine!)}");
                    _ = _process!.CancelAsync();
                    return;
                }

                _ = _engine!.OfferAnswerAsync("q0", "retry", null);
                return;
            }

            // A triage of what builders tell has looked the run's issues up before it answers: the loop gives it the lines in a pass of its own, and nothing else ends till it has.
            var next = _looks.Asking is { } asking ? _asked.Single(asked => ReferenceEquals(asked.Ending, asking)) : InTurn ? free.First() : free.OrderBy(asked => IsLast(asked.Run.Spelling)).ThenBy(asked => Of(_seed, $"ends {asked.Run.Spelling}", 1000)).ThenBy(asked => asked.Run.Spelling, StringComparer.Ordinal).First();

            if (BuildersTellAsTheyBuild && next.Run.Step.Name == "triage")
            {
                if (_looks.Asking is null)
                {
                    // The loop answers it off its own thread: passes are made for it, each by an answer to no question, till it is here and the
                    // engine has read all it was told before. It is taken in the pass the last of them makes, so none is left over to end another step by.
                    _looks = (next.Ending, next.Run.Issues!(null, Token), _engine!.OfferAnswerAsync("q0", "retry", null), 1);
                    return;
                }

                if (!_looks.Pass!.IsCompleted)
                {
                    return;
                }

                if (!_looks.Found!.IsCompleted || _looks.Passes < PassesForALook)
                {
                    (_looks.Pass, _looks.Passes) = (_engine!.OfferAnswerAsync("q0", "retry", null), _looks.Passes + 1);
                    return;
                }

                (var found, _looks) = (_looks.Found!, default);
                _ = _asked.RemoveAll(asked => ReferenceEquals(asked.Ending, next.Ending));
                next.Ending.SetResult(ResultOf(next.Run, found.GetAwaiter().GetResult()));
                return;
            }

            _ = _asked.Remove(next);

            if (next.Result.Passed && next.Run.Step.Name == (RemediesTest ? "land" : "repair") && Closes(next.Run))
            {
                var at = FailureOf(next.Run);
                _landed[at] = _landed.GetValueOrDefault(at) + 1;
                _foldedBlind[at] = _foldedBlind.GetValueOrDefault(at) + (RemediesTest && _blind.Contains(_remedies[RemedyOf(next.Run)]) ? 1 : 0);

                if (RemediesTest)
                {
                    _trees[_remedies[RemedyOf(next.Run)]].Zip(_fixed, Math.Max).ToArray().CopyTo(_fixed, 0);
                    Carry(_remedies[RemedyOf(next.Run)], MainTree);
                }
                else
                {
                    _fixed[at]++;
                }
            }
            else if (next.Result.Passed && next.Run.Step.Name.StartsWith("fold", StringComparison.Ordinal))
            {
                var item = int.Parse(next.Run.Step.Name.AsSpan("fold".Length), CultureInfo.InvariantCulture);
                _trees[_agents[item]].Zip(_fixed, Math.Max).ToArray().CopyTo(_fixed, 0);
            }
            else if (next.Run.Step.Name == "take-in" && next.Run.Target is { } agent && next.Result.DryRun is null && !TakeInsFail)
            {
                // What is done there stays, beside what the main tree holds.
                _trees[agent] = [.. _trees[agent].Zip(_fixed, Math.Max)];
                Carry(MainTree, agent);

                if (_without.TryGetValue(agent, out var without))
                {
                    _without[agent] = [.. without.Zip(_fixed, Math.Max)];
                }
            }

            next.Ending.SetResult(next.Result);
        }

        /// <inheritdoc/>
        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            var ending = new TaskCompletionSource<FlowStepResult>();
            _ = cancellationToken.Register(() => ending.TrySetCanceled(cancellationToken));

            if (_crashing is not { Ended: true })
            {
                Ran.Add(run.Spelling);
                _asked.Add((run, BuildersTellAsTheyBuild && run.Step.Name == "triage" ? FlowStepResult.Ended(passed: true, HarnessExit.Success) : ResultOf(run), ending));
            }

            return ending.Task;
        }

        /// <inheritdoc/>
        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        /// <inheritdoc/>
        public bool WritesTree(string runner) => false;

        private FlowStepResult ResultOf(FlowStepRun run, IReadOnlyList<string>? looked = null)
        {
            var name = run.Step.Name.TrimEnd("0123456789".ToCharArray());
            var item = name.Length == run.Step.Name.Length ? -1 : int.Parse(run.Step.Name.AsSpan(name.Length), CultureInfo.InvariantCulture);

            switch (name)
            {
                case "own":
                    _agents[item] = run.Made!.Name;
                    Carry(MainTree, run.Made.Name);
                    _trees[run.Made.Name] = [.. _fixed];
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["agent"] = run.Made.Name });
                case "verify":
                    return Tested(run, item);
                case "gate":
                    return Tested(run, -1);
                case "look":
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["summary"] = "looked" }, preExisting: run.Visit > 1 || _fixed[item] >= _broken[item].Needs ? null
                        : [FlowPreExistingTests.Issue($"{ToldAs}{Number(item)}", blocks: true) with { Where = _broken[item].Build ? $"src/{Number(item)}.cs:7" : $"T{Number(item)}.Holds" }]);
                case "items":
                    var closed = FailureOf(run);
                    ToName = run.Read?.GetValueOrDefault("mend").ToNode()?.ToJsonString();
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
                    {
                        ["ok"] = true,
                        ["problems"] = new JsonArray(),
                        ["items"] = new JsonArray(new JsonObject { ["name"] = "beside", ["tests"] = Names() }, new JsonObject { ["name"] = "closing", ["tests"] = Names(), ["mends"] = new JsonArray(_broken[closed].Build ? LegOf(closed) : $"T{Number(closed)}.Holds") }),
                    });
                case "other":
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["agent"] = run.Made!.Name });
                case "tree":
                    _remedies[RemedyOf(run)] = run.Made!.Name;
                    Carry(MainTree, run.Made.Name);
                    _trees[run.Made.Name] = [.. _fixed];
                    _without[run.Made.Name] = [.. _fixed];
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["agent"] = run.Made.Name });
                case "rework":
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["summary"] = "reworked" });
                case "check" or "recheck":
                    if (Split)
                    {
                        Handed[run.Item.ToNode()!["name"]!.GetValue<string>()] = [.. run.Names, .. run.Named.Select(one => one.Unit)];
                    }

                    AskedToSee.AddRange(Split ? run.ToMend.Select(red => (run.Item.ToNode()!["name"]!.GetValue<string>(), $"{red.Leg}/{red.Test}")) : []);
                    return Tested(run, -1);
                case "remend" or "reremend":
                    var tree = _remedies[RemedyOf(run)];
                    var own = FailureOf(run);
                    var behind = _behind.TryGetValue(tree, out var met) && !IsBeingFixed(met) ? met : -1;
                    Wrong(!_mayRunAgain && !_breaking.Contains(tree) && !_untested.Contains(tree) && _trees[tree][own] >= _broken[own].Needs && behind < 0, $"{run.Spelling} was asked of an agent, and nothing of its remedy is red");

                    if (!_breaking.Remove(tree) && !_untested.Contains(tree))
                    {
                        // A build that came to light by its work, and that nobody holds, it puts right too.
                        var mending = _trees[tree][own] < _broken[own].Needs || behind < 0 ? own : behind;
                        _trees[tree][mending]++;
                        _ = mending == own || _mendedBeside.Add(mending);
                    }

                    return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["summary"] = "mended" });
                case "land":
                    var landing = _trees[_remedies[RemedyOf(run)]];
                    var mended = FailureOf(run);
                    Wrong((Closes(run) && !_blind.Contains(_remedies[RemedyOf(run)]) && landing[mended] < _broken[mended].Needs) || _breaking.Contains(_remedies[RemedyOf(run)]), $"{run.Spelling} began, and its own tests are red");
                    Wrong(Closes(run) && _unseen.ContainsKey(_remedies[RemedyOf(run)]), $"{run.Spelling} began, and the test or build that showed its failure was not seen to run and pass ({_unseen.GetValueOrDefault(_remedies[RemedyOf(run)])})");
                    Wrong(Closes(run) && _blind.Contains(_remedies[RemedyOf(run)]) && Showed(mended), $"{run.Spelling} began, and another step showed its failure since its tests ran, which never ran it");
                    LandedBesideRed += _broken.Index().Any(other => other.Item.Build && Stands(_remedies[RemedyOf(run)], landing, other.Index)) ? 1 : 0;
                    return LandFails(++_landings) ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the fold was refused") : FlowStepResult.Ended(passed: true, HarnessExit.Success);
                case "take-in" when TakeInsFail:
                    return FlowStepResult.Ended(passed: false, HarnessExit.FileFailed, "no space is left on the device");
                case "take-in":
                    var into = _agents.FirstOrDefault(held => held.Value == run.Target, new(-1, string.Empty)).Key;

                    if (into < 0 || !Conflicts(into) || !_conflicting.Add(run.Target!))
                    {
                        return FlowStepResult.Ended(passed: true, HarnessExit.Success);
                    }

                    return FlowStepResult.Standing(new FlowDryRun(RequestStanding.Refused, [], [], [RefusalKind.Conflict], "src/0.cs conflicts") { Conflicting = ["src/0.cs"], Agent = run.Target, Target = run.Target });
                case "mend" when Beyond is not null:
                    _ = _mended.Add(item);
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["summary"] = "looked" });
                case "mend" when !_mended.Contains(item) && BuildersTell(item) is { } tells:
                    _ = _mended.Add(item);
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["summary"] = "mended" }, preExisting: [tells]);
                case "mend":
                    var kept = (NoTakeIn || TakeInsFail || _conflicting.Contains(_agents[item])) && _trees[_agents[item]].Zip(_fixed).Any(held => held.First < held.Second);


                    // A path was left out once: what is red still may be its merge, which its builder alone can put right.
                    var merged = _conflicting.Contains(_agents[item]) ? _broken.Index().Where(one => Meets(item, one.Index) && _trees[_agents[item]][one.Index] < one.Item.Needs).Select(one => one.Index).FirstOrDefault(-1) : -1;

                    // One that told of a fault of its own finding is told what became of it; one whose end a process's end lost is asked a second time, by the same name.
                    Wrong(Ran.Count(ran => ran == run.Spelling) == 1 && !kept && merged < 0 && BuildersTell(item) is null && (!OwnRed(item) || (!_mayRunAgain && _mended.Contains(item))), $"{run.Spelling} was asked of an agent, and nothing of its item is red");
                    LeftOut = _engine!.LeftOutFor(run.Instance);

                    if (kept && NeverMerges)
                    {
                        return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["summary"] = "looked" });
                    }

                    if (kept)
                    {
                        // It carries the main tree's change into its own.
                        _trees[_agents[item]] = [.. _fixed];
                        return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["summary"] = "merged" });
                    }

                    if (merged >= 0 && (!OwnRed(item) || _mended.Contains(item)))
                    {
                        _trees[_agents[item]][merged]++;
                        _ = _mendedBeside.Add(merged);
                    }

                    _ = _mended.Add(item);
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["summary"] = "mended" });
                case "fold":
                    Wrong(!_green.GetValueOrDefault(item), $"{run.Spelling} began, and its tests are red");
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success);
                case "triage" when run.Issue!.Title == AnotherFault:
                    OthersTriaged++;
                    return FlowPreExistingTests.Course("unproven", run.Issue.Title, run.Issue.Where);
                case "triage":
                    var at = FailureNamed(run.Issue!.Title);
                    ToldOfUnproven = run.AnswerRefused!(new JsonObject { ["course"] = "unproven" }, CancellationToken.None);
                    ToldOfAFix = run.AnswerRefused(new JsonObject { ["course"] = "fix" }, CancellationToken.None);

                    // As an agent that looks the run's issues up does: one of the same failure that is to be fixed still is the one it repeats.
                    if (Told > 0 && !BuildersTellAsTheyBuild && _engine!.Instances.Values.Where(other => other is { Step.Name: "triage", Issue: { } issue, State: FlowInstanceState.Running or FlowInstanceState.Done } && other.MadeAt < _engine.Instances[run.Spelling].MadeAt && FailureNamed(issue.Title) == at && CourseOf(other) is null or "fix"
                            && !_engine.Instances.Values.Any(visit => ReferenceEquals(visit.RaisedBy, other) && visit.State == FlowInstanceState.Done)).MaxBy(other => other.MadeAt) is { } first)
                    {
                        var repeats = FlowPreExistingTests.Course("duplicate", run.Issue!.Title, run.Issue.Where);
                        repeats.Output!["duplicates"] = first.Spelling;
                        return repeats;
                    }

                    if (looked is not null && Repeat(run.Issue, at, looked) is { } repeat)
                    {
                        _joined[at] = _joined.GetValueOrDefault(at) + (repeat.Output!["course"]!.GetValue<string>() == "join" ? 1 : 0);
                        Repeats++;
                        return repeat;
                    }

                    _triaged[at] = _triaged.GetValueOrDefault(at) + 1;
                    var fix = FlowPreExistingTests.Course("fix", run.Issue!.Title, run.Issue.Where);
                    (fix.Output!["blocks"], fix.Output["solution"], fix.Output["days"]) = (run.Issue.Blocks, $"Mend src/{Number(at)}.cs", 1);

                    // Where its look marks one of the same failure as fixed before, that fix did not hold: it says which.
                    if (looked?.LastOrDefault(line => TitleIn(line) is { } title && FailureNamed(title) == at) is { } marked)
                    {
                        fix.Output["duplicates"] = marked[..marked.IndexOf(": ", StringComparison.Ordinal)];
                    }

                    return fix;
                case "repair":
                    var of = FailureOf(run);
                    Wrong(!Split && _asked.Any(other => other.Run.Step.Name == "repair" && FailureOf(other.Run) == of), $"{run.Spelling} fixes what another visit is fixing");

                    if (RepairFails(++_repairs))
                    {
                        return FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the remedy stayed red");
                    }

                    if (RemediesTest)
                    {
                        _trees[_remedies[RemedyOf(run)]][of] += Closes(run) ? 1 : 0;

                        if (Brings?.By == of)
                        {
                            _ = _bringing.Add(_remedies[RemedyOf(run)]);
                        }

                        if (RemedyBreaks(of))
                        {
                            _ = _breaking.Add(_remedies[RemedyOf(run)]);
                        }
                    }

                    return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["summary"] = "repaired" });
                case "build":
                    // Sent back, it is told what its tree left out for a conflict, and puts it together - or does not yet, and tells of the failure once more.
                    if (BuildersTellAsTheyBuild && run.Visit > 1 && _conflicting.Contains(_agents[item]) && Enumerable.Range(0, _broken.Count).Where(met => Meets(item, met) && _trees[_agents[item]][met] < _fixed[met]).ToList() is { Count: > 0 } lacks)
                    {
                        if (run.Visit > 2 || Of(_seed, $"{Number(item)} merges", 3) != 0)
                        {
                            _trees[_agents[item]] = [.. _trees[_agents[item]].Zip(_fixed, Math.Max)];
                        }
                        else
                        {
                            lacks.ForEach(met => _toldAgain[met] = _toldAgain.GetValueOrDefault(met) + 1);
                        }
                    }

                    List<FlowPreExistingReport> tellsOf = [.. !BuildersTellAsTheyBuild ? [] : Enumerable.Range(0, _broken.Count).Where(met => Meets(item, met) && Stands(_agents[item], _trees[_agents[item]], met))
                        .Select(met => FlowPreExistingTests.Issue($"{ToldAs}{Number(met)}, as the builder of {Number(item)}{(run.Visit > 1 ? $" at visit {Number(run.Visit)}" : string.Empty)} says", blocks: true) with { Where = _broken[met].Build ? $"src/{Number(met)}.cs:7" : $"T{Number(met)}.Holds" })];
                    _toldAsBuilt.UnionWith(tellsOf.Select(issue => FailureNamed(issue.Title)));
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["summary"] = "built" }, preExisting: tellsOf.Count > 0 ? tellsOf : null);
                default:
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            }
        }

        /// <summary>
        /// What a triage answers that goes by its prompt, of an issue a builder told: the last of <paramref name="looked"/>, the lines <c>search_issues</c> gave it, whose title is
        /// of the same failure is the one it repeats, whatever became of it, or joins where the line says it may - save one the line marks as fixed before its own was met. It gives
        /// no solution, as models do not: that one's fix settles it. Null where it finds none. It knows of the run what those lines and its issue say, and nothing else.
        /// </summary>
        private FlowStepResult? Repeat(FlowPreExistingReport issue, int at, IReadOnlyList<string> looked)
        {
            if (looked.LastOrDefault(line => TitleIn(line) is { } title && FailureNamed(title) == at && !line.Contains("[fixed before yours was met]", StringComparison.Ordinal)) is not { } line)
            {
                return null;
            }

            var teller = issue.Title.EndsWith(" says", StringComparison.Ordinal) ? int.Parse(issue.Title.Split("as the builder of ")[1].Split(' ')[0], CultureInfo.InvariantCulture) : -1;
            var joins = teller >= 0 && Joins(teller, at) && line.Contains("[may join]", StringComparison.Ordinal);
            var repeats = FlowPreExistingTests.Course(joins ? "join" : "duplicate", issue.Title, issue.Where);
            repeats.Output![joins ? "joins" : "duplicates"] = line[..line.IndexOf(": ", StringComparison.Ordinal)];
            (repeats.Output["blocks"], repeats.Output["solution"], repeats.Output["days"]) = (issue.Blocks, string.Empty, 0);
            return repeats;
        }

        /// <summary>The title of the failure a line of <c>search_issues</c> is of; null where it is of none.</summary>
        private string? TitleIn(string line)
            => Enumerable.Range(0, _broken.Count).Select(TitleOf).FirstOrDefault(title => line.Contains($" - {title} (", StringComparison.Ordinal))
                ?? (line.IndexOf($" - {ToldAs}", StringComparison.Ordinal) is >= 0 and var from ? line[(from + 3)..line.IndexOf(" (", from, StringComparison.Ordinal)] : null);

        /// <summary>Whether a visit of the recovery is at work on a failure.</summary>
        private bool IsBeingFixed(int at)
            => _engine!.Instances.Values.Any(visit => visit is { State: FlowInstanceState.Running, Step.Name: "recover", RaisedBy.Issue: { } issue } && FailureNamed(issue.Title) == at);

        private void Wrong(bool wrong, string what)
        {
            if (wrong)
            {
                _wrong.Add(what);
            }
        }

        /// <summary>Which failure the visit of the recovery <paramref name="run"/> is a step of fixes, by the triage that sent it.</summary>
        private int FailureOf(FlowStepRun run)
        {
            var visit = _engine!.Instances[run.Spelling[..run.Spelling.IndexOf('.', StringComparison.Ordinal)]];
            return visit.RaisedBy!.Issue is { } issue ? FailureNamed(issue.Title) : 0;
        }

        /// <summary>The words an agent tells a failure in, before its number.</summary>
        public const string ToldAs = "Something is wrong at ";

        /// <summary>The title of a fault that is none of its failures.</summary>
        public const string AnotherFault = "Amounts are rounded down";

        private static string? CourseOf(FlowInstance triage) => triage.Output?["course"]?.GetValue<string>();

        /// <summary>Which failure an issue is of, by its title.</summary>
        private int FailureNamed(string title) => title.StartsWith(ToldAs, StringComparison.Ordinal) ? int.Parse(title.AsSpan(ToldAs.Length).ToString().Split(',')[0], CultureInfo.InvariantCulture) : Enumerable.Range(0, _broken.Count).Single(at => TitleOf(at) == title);

        /// <summary>The leg a failure is met on: its own, or the one of them all, which shows none behind another.</summary>
        private string LegOf(int at) => OneBehindTheOther ? "leg" : $"{(_broken[at].Build ? "leg" : "tests")}{Number(at)}";

        /// <summary>The remedy a step is of: its visit of the recovery, or, where the diagnosis gives several items, the one it builds.</summary>
        private static string RemedyOf(FlowStepRun run) => run.Spelling[..run.Spelling.LastIndexOf('.')];

        /// <summary>Whether a step's remedy is the one that turns its failure green, of the several a diagnosis gave.</summary>
        private JsonArray Names() => NamesNothing ? [] : ["Own"];

        private bool Closes(FlowStepRun run) => !Split || run.Item.ToNode()?["name"]?.GetValue<string>() == "closing";

        private string TitleOf(int at) => _broken[at].Build ? $"The build is broken: E{Number(at)} in src/{Number(at)}.cs" : $"The test 'T{Number(at)}.Holds' is red";

        /// <summary>Whether a tree holds a failure: it is not fixed there, and where a remedy brings it, that one's work is in the tree.</summary>
        private bool Stands(string named, int[] tree, int at) => tree[at] < _broken[at].Needs && (Brings is not { } brings || at != brings.What || _bringing.Contains(named));

        /// <summary>What <paramref name="from"/>'s tree holds of what a remedy brought is in <paramref name="into"/>'s too.</summary>
        private void Carry(string from, string into)
        {
            if (_bringing.Contains(from))
            {
                _ = _bringing.Add(into);
            }
        }

        /// <summary>Whether a test step the engine has seen end showed a failure.</summary>
        private bool Showed(int of)
            => _shows.Any(step => step.Value.Contains(of) && _engine!.Instances.TryGetValue(step.Key, out var tested) && tested.State is FlowInstanceState.Failed or FlowInstanceState.Done);

        /// <summary>The item's tests on its tree as it stands: red by each failure they meet and the tree still has, each proved red before the item.</summary>
        private FlowStepResult Tested(FlowStepRun run, int item)
        {
            var named = item >= 0 ? _agents[item] : run.Step.Name is "check" or "recheck" ? _remedies[RemedyOf(run)] : MainTree;
            var remedy = run.Step.Name is "check" or "recheck";
            var tree = item >= 0 ? _trees[_agents[item]] : remedy ? _trees[_remedies[RemedyOf(run)]] : _fixed;
            List<FlowProofLeg> red = [];
            var of = remedy ? FailureOf(run) : -1;

            // What the engine knows of as it starts these tests: only what a test step showed that it has seen end.
            var showed = remedy && Showed(of);

            // What the engine asks a remedy's tests to show again runs whatever its changes choose.
            bool Runs(string leg) => !remedy || !Unselected(of, leg) || run.ToMend.Any(each => each.Leg == leg);
            var older = run.Step.Name == "gate" ? FlowProofVerdicts.Red : FlowProofVerdicts.Before;

            // On one leg a build that fails hides each test, and what is broken behind it.
            var order = Enumerable.Range(0, _broken.Count).OrderBy(at => OneBehindTheOther && !_broken[at].Build).ToList();
            var without = remedy && OneBehindTheOther ? order.FirstOrDefault(at => _broken[at].Build && _without[_remedies[RemedyOf(run)]][at] < _broken[at].Needs, -1) : -1;

            if (remedy)
            {
                _ = NotSeen(run.Spelling) is null ? _untested.Remove(named) : _untested.Add(named);
                _ = _behind.Remove(_remedies[RemedyOf(run)]);
            }

            foreach (var at in order)
            {
                // A remedy is tested on every leg, and names no test but the one of its own failure.
                if ((item >= 0 ? Meets(item, at) : _broken[at].Build || !remedy || at == FailureOf(run)) && Stands(named, tree, at) && Runs(LegOf(at)) && (!OneBehindTheOther || red.Count == 0) && !(Brings is { } brings && at == brings.What && Stands(named, tree, brings.Behind)))
                {
                    _ = _shown.Add(at);
                    (_shows.TryGetValue(run.Spelling, out var shows) ? shows : _shows[run.Spelling] = []).Add(at);

                    // Without the remedy's changes the build stopped at the error that hid this one.
                    var hiding = remedy && Brings is { } brought && at == brought.What && Stands(named, _without[named], brought.Behind) ? brought.Behind : without;

                    if (hiding >= 0 && hiding != at && _broken[at].Build)
                    {
                        _behind[_remedies[RemedyOf(run)]] = at;
                        red.Add(Leg(LegOf(at), new(LegOf(at), null, FlowProofVerdicts.Untold, null, "without its changes its build shows another error", new FlowProofRuns("red", "notRun", "red", "notRun")) { Error = ErrorOf(at), ErrorWithout = ErrorOf(hiding) }));
                        continue;
                    }

                    if (_broken[at].LegByLeg)
                    {
                        red.AddRange(new[] { $"leg{Number(at)}", $"leg{Number(at)}b" }.Skip(tree[at]).Select(leg => Unbuilt(leg, at)));
                        continue;
                    }

                    red.Add(_broken[at].Build
                        ? Unbuilt(LegOf(at), at)
                        : Leg(LegOf(at), new($"T{Number(at)}.Holds", $"T{Number(at)}", older, null, "it was red without them, twice", new FlowProofRuns("red", "red", "red", "red")) { Named = true }));
                }
            }

            if (item >= 0 && Beside(item))
            {
                red.Add(Leg("beside", new("Old.Holds", "Old", FlowProofVerdicts.Before, null, "it was red without them, twice", new FlowProofRuns("red", "red", "red", "red"))));
            }

            if (item >= 0 ? OwnRed(item) && !_mended.Contains(item) && !(OwnBehind && red.Count > 0) : remedy && _breaking.Contains(_remedies[RemedyOf(run)]))
            {
                red.Add(Leg("own", new("Own.Holds", "Own", FlowProofVerdicts.Own, null, "it passed without them, twice", new FlowProofRuns("red", "red", "passed", "passed"))));
            }

            if (remedy)
            {
                // Seen gone: its leg ran, showed it no more, and no build hides it - or, where another failure is red, the report does not leave it out.
                var on = LegOf(of);
                var hides = _broken[of].Build ? _behind.ContainsKey(named) && without != of : red.Any(leg => leg.Leg == on && leg.Tests[0].Test == on);
                _ = _unseen.Remove(named);
                _ = !showed && !Runs(on) ? _blind.Add(named) : _blind.Remove(named);

                if (showed && (!Runs(on) || hides || (red.Count > 0 && !_broken[of].Build && Unreported(of, on, run.Spelling))))
                {
                    _unseen[named] = $"{on}: ran {Runs(on)}, hidden {hides}, asked [{string.Join(", ", run.ToMend.Select(asked => $"{asked.Leg}/{asked.Test}"))}]";
                }
            }

            _green[item] = red.All(leg => leg is { Leg: "beside", Beyond: null });
            var legs = new[] { "all", "own", "beside" }.Concat(_broken.Index().SelectMany(one => new[] { LegOf(one.Index), $"leg{Number(one.Index)}b" })).Distinct(StringComparer.Ordinal).ToList();

            if (red.Count == 0)
            {
                return new() { Asked = null, Passed = true, Exit = HarnessExit.Success, Legs = [.. legs.Select(leg => new FlowLeg(leg, VerdictOf(leg)))], Output = new JsonObject { ["passed"] = true, ["verdicts"] = VerdictsOf(legs), [FlowOlderFailure.Mended] = Mended() } };
            }

            var proof = new FlowProof(FlowProof.CurrentSchema, run.Spelling, run.Attempt, $"i{Number(item)}", red) { Ended = true, ItemSaid = $"work item '{Number(item)}'" };
            var output = new JsonObject { ["verdicts"] = VerdictsOf(legs), [FlowOlderFailure.Mended] = Mended(), ["red"] = new JsonArray([.. red.Select(leg => (JsonNode)new JsonObject { ["leg"] = leg.Leg })]) };
            RedProof.Tell(output, proof, "proof.json", new FlowInstanceTree(keyed: false));
            return new() { Asked = null, Passed = false, Exit = HarnessExit.CommandFailed, Legs = [.. legs.Select(leg => new FlowLeg(leg, VerdictOf(leg)))], Proof = proof, Output = output };

            LegVerdict VerdictOf(string leg) => red.Any(each => each.Leg == leg) ? LegVerdict.Failed : !Runs(leg) ? LegVerdict.SkippedNotSelected : LegVerdict.Passed;

            // As the runner says of what it was asked to show again.
            JsonArray Mended() => FlowRedToMend.Told(run.ToMend, asked =>
                red.Count == 0 && NotSeen(run.Spelling) is { } how ? how
                    : red.Find(leg => leg.Leg == asked.Leg) is not { } leg ? asked.Test is not null && Unreported(of, asked.Leg, run.Spelling) ? FlowProofOutcomes.Unknown : AgainOutcomes.Passed
                    : asked.Test is null || leg.Tests.Any(test => test.Test == asked.Test) ? AgainOutcomes.Red
                    : leg.Tests[0].Test == leg.Leg ? FlowProofOutcomes.NotRun : Unreported(of, asked.Leg, run.Spelling) ? FlowProofOutcomes.Unknown : AgainOutcomes.Passed);

            // As the runner of the legs says how each ended.
            JsonArray VerdictsOf(IEnumerable<string> ran)
                => new([.. ran.Select(leg => (JsonNode)new JsonObject { ["leg"] = leg, ["verdict"] = Verdicts.Display(VerdictOf(leg)) })]);

            FlowProofLeg Unbuilt(string leg, int at)
                => Leg(leg, new(leg, null, older, null, "its build failed without them too", new FlowProofRuns("red", "notRun", "red", "notRun")) { Error = ErrorOf(at) });

            FlowProofError ErrorOf(int at) => new($"E{Number(at)}", $"src/{Number(at)}.cs", $"broken, as item {Number(item)} saw it");

            FlowProofLeg Leg(string leg, FlowProofTest test) => new(leg, [test], null) { Told = true, Beyond = item >= 0 && !_mended.Contains(item) ? Beyond : null };
        }
    }
}
